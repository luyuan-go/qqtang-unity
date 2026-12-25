package httpapi

import (
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"strings"
	"testing"
	"time"

	"qqtang/commerce/internal/auth"
	"qqtang/commerce/internal/commerce"
	"qqtang/commerce/internal/payment"
)

// These requests are answered before any database access, so no database is needed.
func TestRoutesAuthenticationAndErrorMapping(t *testing.T) {
	secret := []byte("0123456789abcdef0123456789abcdef")
	log := slog.New(slog.NewTextHandler(io.Discard, nil))
	service := commerce.New(commerce.Options{Catalog: &commerce.Catalog{}, TokenSecret: secret, Logger: log})
	handler := Handler(service, secret, []payment.Provider{payment.Dev{Secret: []byte("dev")}}, log) // panics if two routes conflict

	expired := auth.Issue(secret, 1000001, time.Now().Add(-time.Minute))
	cases := []struct {
		method, path, token, body string
		status                    int
		contains                  string
	}{
		{"GET", "/healthz", "", "", http.StatusNoContent, ""},
		{"GET", "/v1/catalog", "", "", http.StatusOK, `"payment_providers":["dev"]`},
		{"GET", "/v1/catalog", "", "", http.StatusOK, `"series_percent":85`},
		{"GET", "/v1/me", "", "", http.StatusUnauthorized, `"error":"unauthorized"`},
		{"GET", "/v1/me", expired, "", http.StatusUnauthorized, `"error":"unauthorized"`},
		{"POST", "/v1/purchases", "not-a-token", `{}`, http.StatusUnauthorized, `"error":"unauthorized"`},
		{"POST", "/v1/auth/login", "", `{"provider":"wechat","credential":"x"}`, http.StatusBadRequest, `unknown sign-in provider`},
		{"POST", "/v1/auth/login", "", `{"provider":"dev","unknown_field":1}`, http.StatusBadRequest, `"error":"invalid_request"`},
		{"POST", "/v1/payments/dev/notify", "", `{"order_id":"o_1"}`, http.StatusUnauthorized, `signature`},
		{"POST", "/v1/payments/nobody/notify", "", `{}`, http.StatusNotFound, `"error":"not_found"`},
		{"DELETE", "/v1/me", "", "", http.StatusMethodNotAllowed, ""},
	}
	for _, c := range cases {
		request := httptest.NewRequest(c.method, c.path, strings.NewReader(c.body))
		if c.token != "" {
			request.Header.Set("Authorization", "Bearer "+c.token)
		}
		response := httptest.NewRecorder()
		handler.ServeHTTP(response, request)
		if response.Code != c.status || !strings.Contains(response.Body.String(), c.contains) {
			t.Errorf("%s %s = %d %s; want %d containing %q", c.method, c.path, response.Code, response.Body.String(), c.status, c.contains)
		}
	}
}
