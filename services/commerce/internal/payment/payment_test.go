package payment

import (
	"context"
	"net/http"
	"testing"
)

func TestDevProviderVerifiesSignature(t *testing.T) {
	provider := Dev{Secret: []byte("dev-secret")}
	body := []byte(`{"order_id":"o_1","provider_txn":"t_1","amount_cents":600,"kind":"paid"}`)
	header := http.Header{}
	header.Set(DevSignatureHeader, Sign(provider.Secret, body))

	event, err := provider.Verify(context.Background(), header, body)
	if err != nil || event.OrderID != "o_1" || event.AmountCents != 600 || event.Kind != Paid {
		t.Fatalf("Verify = %+v, %v", event, err)
	}
	tampered := []byte(`{"order_id":"o_1","provider_txn":"t_1","amount_cents":60000,"kind":"paid"}`)
	if _, err := provider.Verify(context.Background(), header, tampered); err == nil {
		t.Fatal("a body that does not match its signature must be rejected")
	}
}
