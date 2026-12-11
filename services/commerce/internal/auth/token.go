// Package auth issues and checks the session tokens clients send to the
// commerce service.
//
// A token carries the player's UIN and expiry, signed with HMAC-SHA256. It is
// self-contained, so any replica can check it without a shared session store;
// every replica is configured with the same secret.
package auth

import (
	"crypto/hmac"
	"crypto/sha256"
	"encoding/base64"
	"encoding/binary"
	"errors"
	"strings"
	"time"
)

var ErrInvalidToken = errors.New("invalid or expired session token")

const payloadSize = 4 + 8 // UIN, expiry in Unix seconds

// Issue returns a token for uin that stops working at expires.
func Issue(secret []byte, uin uint32, expires time.Time) string {
	payload := make([]byte, payloadSize)
	binary.BigEndian.PutUint32(payload, uin)
	binary.BigEndian.PutUint64(payload[4:], uint64(expires.Unix()))
	return encode(payload) + "." + encode(sign(secret, payload))
}

// Verify returns the UIN a token was issued for, if its signature holds and it has not expired.
func Verify(secret []byte, token string, now time.Time) (uint32, error) {
	encodedPayload, encodedSignature, ok := strings.Cut(token, ".")
	if !ok {
		return 0, ErrInvalidToken
	}
	payload, payloadErr := decode(encodedPayload)
	signature, signatureErr := decode(encodedSignature)
	if payloadErr != nil || signatureErr != nil || len(payload) != payloadSize || !hmac.Equal(signature, sign(secret, payload)) {
		return 0, ErrInvalidToken
	}
	uin := binary.BigEndian.Uint32(payload)
	if uin == 0 || now.Unix() >= int64(binary.BigEndian.Uint64(payload[4:])) {
		return 0, ErrInvalidToken
	}
	return uin, nil
}

func sign(secret, payload []byte) []byte {
	mac := hmac.New(sha256.New, secret)
	mac.Write(payload)
	return mac.Sum(nil)
}

var (
	encode = base64.RawURLEncoding.EncodeToString
	decode = base64.RawURLEncoding.DecodeString
)
