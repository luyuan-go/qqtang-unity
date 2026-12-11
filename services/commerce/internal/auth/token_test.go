package auth

import (
	"testing"
	"time"
)

func TestTokenRoundTripAndRejections(t *testing.T) {
	secret := []byte("0123456789abcdef0123456789abcdef")
	now := time.Unix(1_800_000_000, 0)
	token := Issue(secret, 1000001, now.Add(time.Hour))

	if uin, err := Verify(secret, token, now); err != nil || uin != 1000001 {
		t.Fatalf("Verify = %d, %v; want 1000001, nil", uin, err)
	}
	if _, err := Verify(secret, token, now.Add(time.Hour)); err == nil {
		t.Fatal("an expired token must be rejected")
	}
	if _, err := Verify([]byte("another-secret-another-secret-xx"), token, now); err == nil {
		t.Fatal("a token signed with another secret must be rejected")
	}
	forged := Issue(secret, 1000002, now.Add(time.Hour))
	if _, err := Verify(secret, token[:len(token)/2]+forged[len(forged)/2:], now); err == nil {
		t.Fatal("a spliced token must be rejected")
	}
}
