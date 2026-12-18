// Package httpapi is the commerce service's HTTP interface. Handlers only
// decode, authenticate and map errors to status codes; every rule lives in
// package commerce. The API is described in docs/COMMERCE_SERVICE.md.
package httpapi

import (
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"maps"
	"net/http"
	"slices"
	"strings"
	"time"

	"qqtang/commerce/internal/auth"
	"qqtang/commerce/internal/commerce"
	"qqtang/commerce/internal/payment"
)

const maxBodyBytes = 64 << 10

type server struct {
	svc      *commerce.Service
	secret   []byte
	payments map[string]payment.Provider
	log      *slog.Logger
}

// Handler serves the commerce API. providers are the payment providers whose notifications are accepted.
func Handler(svc *commerce.Service, tokenSecret []byte, providers []payment.Provider, log *slog.Logger) http.Handler {
	s := &server{svc: svc, secret: tokenSecret, payments: map[string]payment.Provider{}, log: log}
	for _, provider := range providers {
		s.payments[provider.Name()] = provider
	}
	mux := http.NewServeMux()
	// healthz: the process is up (restart it if not). readyz: it can reach its database (route to it only then).
	mux.HandleFunc("GET /healthz", func(w http.ResponseWriter, _ *http.Request) { w.WriteHeader(http.StatusNoContent) })
	mux.HandleFunc("GET /readyz", s.ready)
	mux.HandleFunc("POST /v1/auth/login", s.login)
	mux.HandleFunc("GET /v1/catalog", s.catalog)
	mux.HandleFunc("POST /v1/payments/{provider}/notify", s.paymentNotify)
	mux.Handle("GET /v1/me", s.authed(s.me))
	mux.Handle("GET /v1/pass", s.authed(s.pass))
	mux.Handle("POST /v1/pass/claim", s.authed(s.claimPass))
	mux.Handle("POST /v1/orders", s.authed(s.createOrder))
	mux.Handle("GET /v1/orders/{id}", s.authed(s.order))
	mux.Handle("POST /v1/purchases", s.authed(s.purchase))
	mux.Handle("POST /v1/ads/reward", s.authed(s.rewardAd))
	if _, dev := s.payments[payment.DevName]; dev {
		mux.Handle("POST /v1/dev/orders/{id}/pay", s.authed(s.devPay))
	}
	return s.logged(mux)
}

type statusRecorder struct {
	http.ResponseWriter
	status int
}

func (r *statusRecorder) WriteHeader(status int) {
	r.status = status
	r.ResponseWriter.WriteHeader(status)
}

// logged writes one line per request. It logs the path only: tokens travel in headers and bodies are never logged.
func (s *server) logged(next http.Handler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		started := time.Now()
		recorder := &statusRecorder{ResponseWriter: w, status: http.StatusOK}
		next.ServeHTTP(recorder, r)
		if r.URL.Path != "/healthz" && r.URL.Path != "/readyz" {
			s.log.Info("request", "method", r.Method, "path", r.URL.Path, "status", recorder.status, "ms", time.Since(started).Milliseconds())
		}
	})
}

func (s *server) ready(w http.ResponseWriter, r *http.Request) {
	if err := s.svc.Ready(r.Context()); err != nil {
		s.log.Warn("not ready", "error", err)
		w.WriteHeader(http.StatusServiceUnavailable)
		return
	}
	w.WriteHeader(http.StatusNoContent)
}

type authedHandler func(w http.ResponseWriter, r *http.Request, uin uint32)

func (s *server) authed(handler authedHandler) http.Handler {
	return http.HandlerFunc(func(w http.ResponseWriter, r *http.Request) {
		token, bearer := strings.CutPrefix(r.Header.Get("Authorization"), "Bearer ")
		uin, err := auth.Verify(s.secret, token, time.Now())
		if !bearer || err != nil {
			s.writeError(w, fmt.Errorf("%w: sign in again", commerce.ErrUnauthorized))
			return
		}
		handler(w, r, uin)
	})
}

func (s *server) login(w http.ResponseWriter, r *http.Request) {
	var body struct {
		Provider   string `json:"provider"`
		Credential string `json:"credential"`
	}
	if s.decode(w, r, &body) {
		s.reply(w)(s.svc.Login(r.Context(), body.Provider, body.Credential))
	}
}

func (s *server) catalog(w http.ResponseWriter, _ *http.Request) {
	// Sorted, so every replica gives the same answer; never nil, so the JSON is [] rather than null.
	providers := slices.AppendSeq(make([]string, 0, len(s.payments)), maps.Keys(s.payments))
	slices.Sort(providers)
	s.writeJSON(w, http.StatusOK, struct {
		commerce.CatalogView
		PaymentProviders []string `json:"payment_providers"`
	}{s.svc.Catalog(), providers})
}

func (s *server) me(w http.ResponseWriter, r *http.Request, uin uint32) {
	s.reply(w)(s.svc.Me(r.Context(), uin))
}

func (s *server) pass(w http.ResponseWriter, r *http.Request, uin uint32) {
	s.reply(w)(s.svc.Pass(r.Context(), uin))
}

func (s *server) claimPass(w http.ResponseWriter, r *http.Request, uin uint32) {
	var body struct {
		Volume int `json:"volume"`
	}
	if s.decode(w, r, &body) {
		s.reply(w)(s.svc.ClaimPass(r.Context(), uin, body.Volume))
	}
}

func (s *server) createOrder(w http.ResponseWriter, r *http.Request, uin uint32) {
	var body struct {
		ProductID string `json:"product_id"`
		Provider  string `json:"provider"`
	}
	if !s.decode(w, r, &body) {
		return
	}
	if _, ok := s.payments[body.Provider]; !ok {
		s.writeError(w, fmt.Errorf("%w: unknown payment provider %q", commerce.ErrInvalid, body.Provider))
		return
	}
	s.reply(w)(s.svc.CreateOrder(r.Context(), uin, body.ProductID, body.Provider))
}

func (s *server) order(w http.ResponseWriter, r *http.Request, uin uint32) {
	s.reply(w)(s.svc.Order(r.Context(), uin, r.PathValue("id")))
}

func (s *server) purchase(w http.ResponseWriter, r *http.Request, uin uint32) {
	var body commerce.PurchaseRequest
	if s.decode(w, r, &body) {
		s.reply(w)(s.svc.Purchase(r.Context(), uin, body))
	}
}

func (s *server) rewardAd(w http.ResponseWriter, r *http.Request, uin uint32) {
	var body struct {
		RequestID string `json:"request_id"`
		ItemID    uint16 `json:"item_id"`
	}
	if s.decode(w, r, &body) {
		s.reply(w)(s.svc.RewardAd(r.Context(), uin, body.RequestID, body.ItemID))
	}
}

// paymentNotify receives a provider's server-to-server notification. Any
// non-2xx answer makes the provider retry later, which is what an order that
// is not ready for the event (a refund before its payment) needs.
func (s *server) paymentNotify(w http.ResponseWriter, r *http.Request) {
	provider, ok := s.payments[r.PathValue("provider")]
	if !ok {
		s.writeError(w, fmt.Errorf("%w: unknown payment provider", commerce.ErrNotFound))
		return
	}
	body, err := io.ReadAll(http.MaxBytesReader(w, r.Body, maxBodyBytes))
	if err != nil {
		s.writeError(w, fmt.Errorf("%w: %v", commerce.ErrInvalid, err))
		return
	}
	event, err := provider.Verify(r.Context(), r.Header, body)
	if err != nil {
		s.log.Warn("payment notification failed verification", "provider", provider.Name(), "error", err)
		s.writeError(w, fmt.Errorf("%w: %v", commerce.ErrUnauthorized, err))
		return
	}
	if err := s.svc.HandlePayment(r.Context(), provider.Name(), event); err != nil {
		// Money is involved and nobody is watching this caller's screen: say why, with the order but never the body.
		s.log.Warn("payment notification refused", "provider", provider.Name(), "order", event.OrderID, "kind", event.Kind, "error", err)
		s.writeError(w, err)
		return
	}
	w.WriteHeader(http.StatusNoContent)
}

// devPay stands in for a payment provider in local tests: it pays the caller's own dev order.
func (s *server) devPay(w http.ResponseWriter, r *http.Request, uin uint32) {
	order, err := s.svc.Order(r.Context(), uin, r.PathValue("id"))
	if err == nil && order.Provider != payment.DevName {
		err = fmt.Errorf("%w: order %s is not a dev order", commerce.ErrInvalid, order.ID)
	}
	if err == nil {
		err = s.svc.HandlePayment(r.Context(), order.Provider, payment.Event{
			OrderID: order.ID, ProviderTxn: "dev-" + order.ID, AmountCents: order.AmountCents, Kind: payment.Paid,
		})
	}
	if err != nil {
		s.writeError(w, err)
		return
	}
	s.reply(w)(s.svc.Order(r.Context(), uin, order.ID))
}

// decode reads a JSON body, rejecting unknown fields; it answers 400 itself and returns false on failure.
func (s *server) decode(w http.ResponseWriter, r *http.Request, into any) bool {
	decoder := json.NewDecoder(http.MaxBytesReader(w, r.Body, maxBodyBytes))
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(into); err != nil {
		s.writeError(w, fmt.Errorf("%w: %v", commerce.ErrInvalid, err))
		return false
	}
	return true
}

// reply returns a function that writes a service result: reply(w)(svc.Call(...)).
func (s *server) reply(w http.ResponseWriter) func(any, error) {
	return func(result any, err error) {
		if err != nil {
			s.writeError(w, err)
			return
		}
		s.writeJSON(w, http.StatusOK, result)
	}
}

var errorStatus = []struct {
	kind   error
	status int
}{
	{commerce.ErrInvalid, http.StatusBadRequest},
	{commerce.ErrUnauthorized, http.StatusUnauthorized},
	{commerce.ErrInsufficientFunds, http.StatusPaymentRequired},
	{commerce.ErrDisabled, http.StatusForbidden},
	{commerce.ErrNotFound, http.StatusNotFound},
	{commerce.ErrAlreadyOwned, http.StatusConflict},
	{commerce.ErrInventoryFull, http.StatusConflict},
	{commerce.ErrPriceChanged, http.StatusConflict},
	{commerce.ErrConflict, http.StatusConflict},
	{commerce.ErrLimitReached, http.StatusTooManyRequests},
}

// writeError answers {"error": kind, "message": detail}. Unexpected errors are logged and hidden.
func (s *server) writeError(w http.ResponseWriter, err error) {
	for _, mapping := range errorStatus {
		if errors.Is(err, mapping.kind) {
			s.writeJSON(w, mapping.status, map[string]string{"error": mapping.kind.Error(), "message": err.Error()})
			return
		}
	}
	s.log.Error("request failed", "error", err)
	s.writeJSON(w, http.StatusInternalServerError, map[string]string{"error": "internal", "message": "internal error"})
}

func (s *server) writeJSON(w http.ResponseWriter, status int, value any) {
	w.Header().Set("Content-Type", "application/json; charset=utf-8")
	w.WriteHeader(status)
	if err := json.NewEncoder(w).Encode(value); err != nil {
		s.log.Warn("write response", "error", err)
	}
}
