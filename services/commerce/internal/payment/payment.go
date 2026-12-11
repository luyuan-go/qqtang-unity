// Package payment turns a payment provider's server-to-server notification
// into a verified Event.
//
// Only a provider adapter knows its provider's signature scheme. The commerce
// service sees nothing but verified events, and applies each one at most once
// (orders are keyed by our order id and by the provider's transaction id).
package payment

import (
	"context"
	"crypto/hmac"
	"crypto/sha256"
	"encoding/hex"
	"encoding/json"
	"errors"
	"fmt"
	"net/http"
)

type Kind string

const (
	Paid     Kind = "paid"
	Refunded Kind = "refunded"
)

// Event is one verified fact reported by a provider about one of our orders.
type Event struct {
	OrderID     string `json:"order_id"`
	ProviderTxn string `json:"provider_txn"` // the provider's id of the payment; a refund event carries the id of the payment it refunds
	AmountCents int64  `json:"amount_cents"`
	Kind        Kind   `json:"kind"`
}

// Provider authenticates notifications from one payment provider.
//
// Real adapters (Steam microtransactions, App Store Server Notifications,
// Google Play RTDN, WeChat mini-game virtual payment) need merchant accounts
// and, in mainland China, a game license; see docs/COMMERCE_SERVICE.md.
type Provider interface {
	Name() string
	Verify(ctx context.Context, header http.Header, body []byte) (Event, error)
}

var ErrBadSignature = errors.New("payment notification signature is invalid")

// DevSignatureHeader carries the hex HMAC-SHA256 of the request body for the Dev provider.
const DevSignatureHeader = "X-Dev-Signature"

// Dev is the local test provider: a notification is the JSON Event itself,
// signed with a shared secret. The service refuses to start with it in production.
type Dev struct {
	Secret []byte
}

// DevName is the Dev provider's name in URLs and order rows.
const DevName = "dev"

func (Dev) Name() string { return DevName }

func (d Dev) Verify(_ context.Context, header http.Header, body []byte) (Event, error) {
	if !hmac.Equal([]byte(header.Get(DevSignatureHeader)), []byte(Sign(d.Secret, body))) {
		return Event{}, ErrBadSignature
	}
	var event Event
	if err := json.Unmarshal(body, &event); err != nil {
		return Event{}, fmt.Errorf("decode dev payment notification: %w", err)
	}
	if event.OrderID == "" || event.ProviderTxn == "" || event.AmountCents <= 0 || (event.Kind != Paid && event.Kind != Refunded) {
		return Event{}, fmt.Errorf("dev payment notification is incomplete: %+v", event)
	}
	return event, nil
}

// Sign returns the Dev provider signature of body.
func Sign(secret, body []byte) string {
	mac := hmac.New(sha256.New, secret)
	mac.Write(body)
	return hex.EncodeToString(mac.Sum(nil))
}
