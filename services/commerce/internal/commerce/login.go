package commerce

import (
	"context"
	"crypto/rand"
	"database/sql"
	"errors"
	"fmt"
	"strconv"
	"strings"
	"time"

	"qqtang/commerce/internal/auth"
	"qqtang/commerce/internal/gm"
)

// IdentityProvider verifies a platform sign-in credential (a WeChat login
// code, a Steam auth ticket, ...) and returns the player's stable id on that
// platform.
type IdentityProvider interface {
	Name() string
	Verify(ctx context.Context, credential string) (externalID string, err error)
}

// DevIdentity is the local test sign-in; the service refuses it in production.
// A credential that is the UIN of an existing game account signs in as that
// account (the local test accounts 1000001 and 1000002 keep their own
// passwords). Any other credential is a new player and gets a new game
// account, exactly as a first platform sign-in would.
type DevIdentity struct{}

func (DevIdentity) Name() string { return "dev" }

func (DevIdentity) Verify(_ context.Context, credential string) (string, error) {
	credential = strings.TrimSpace(credential)
	if credential == "" || len(credential) > 64 {
		return "", fail(ErrUnauthorized, "dev credential must be 1 to 64 characters")
	}
	return credential, nil
}

// Session is what a client gets from signing in.
type Session struct {
	UIN uint32 `json:"uin"`
	// GamePassword is set when this service manages the account's game
	// password: the client logs in to the game server with UIN and this
	// password. It is a fresh password on every sign-in and is stored nowhere.
	GamePassword string `json:"game_password,omitempty"`
	Token        string `json:"token"`
	ExpiresAt    int64  `json:"expires_at"` // Unix seconds; sign in again after it
}

func (s *Service) Login(ctx context.Context, providerName, credential string) (Session, error) {
	provider, ok := s.identities[providerName]
	if !ok {
		return Session{}, fail(ErrInvalid, "unknown sign-in provider %q", providerName)
	}
	externalID, err := provider.Verify(ctx, credential)
	if err != nil {
		return Session{}, err
	}
	uin, managed, err := s.findIdentity(ctx, providerName, externalID)
	if errors.Is(err, sql.ErrNoRows) {
		uin, managed, err = s.bindIdentity(ctx, providerName, externalID)
	}
	if err != nil {
		return Session{}, err
	}
	expires := time.Now().Add(SessionTTL)
	session := Session{UIN: uin, ExpiresAt: expires.Unix()}
	if managed {
		session.GamePassword = randomPassword()
		if err := s.game.SetPassword(ctx, uin, session.GamePassword); err != nil {
			return Session{}, fmt.Errorf("set game password for %d: %w", uin, err)
		}
	}
	session.Token = auth.Issue(s.secret, uin, expires)
	return session, nil
}

func (s *Service) findIdentity(ctx context.Context, provider, externalID string) (uint32, bool, error) {
	var uin uint32
	var managed bool
	err := s.db.QueryRowContext(ctx, `SELECT a.uin, a.managed_password FROM identities i JOIN accounts a ON a.uin = i.uin
		WHERE i.provider = $1 AND i.external_id = $2`, provider, externalID).Scan(&uin, &managed)
	return uin, managed, err
}

// bindIdentity links a first-time sign-in to a game account. Two first
// sign-ins of one identity may race; the binding stored first wins and the
// loser's fresh game account is simply never used.
func (s *Service) bindIdentity(ctx context.Context, provider, externalID string) (uint32, bool, error) {
	uin, managed, err := s.gameAccountFor(ctx, provider, externalID)
	if err != nil {
		return 0, false, err
	}
	err = s.inTx(ctx, func(tx *sql.Tx) error {
		// The row may already exist as a gift recipient's; an account this service created stays managed.
		if _, err := tx.ExecContext(ctx, `INSERT INTO accounts (uin, managed_password) VALUES ($1, $2)
			ON CONFLICT (uin) DO UPDATE SET managed_password = accounts.managed_password OR excluded.managed_password`, uin, managed); err != nil {
			return err
		}
		// Either unique rule may refuse the row: this identity is bound already, or the account is.
		_, err := tx.ExecContext(ctx, `INSERT INTO identities (provider, external_id, uin) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING`,
			provider, externalID, uin)
		return err
	})
	if err != nil {
		return 0, false, err
	}
	boundUIN, managed, err := s.findIdentity(ctx, provider, externalID)
	if errors.Is(err, sql.ErrNoRows) {
		return 0, false, fail(ErrConflict, "game account %d is already linked to another sign-in", uin)
	}
	return boundUIN, managed, err
}

// gameAccountFor returns the game account a first-time identity signs in to,
// creating it unless the dev provider names an existing one.
func (s *Service) gameAccountFor(ctx context.Context, provider, externalID string) (uint32, bool, error) {
	if _, dev := s.identities[provider].(DevIdentity); dev {
		if existing, err := strconv.ParseUint(externalID, 10, 32); err == nil && existing > 0 && strconv.FormatUint(existing, 10) == externalID {
			_, err := s.game.Account(ctx, uint32(existing))
			if err == nil {
				return uint32(existing), false, nil
			}
			if !errors.Is(err, gm.ErrNotFound) {
				return 0, false, err
			}
		}
	}
	var next int64
	if err := s.db.QueryRowContext(ctx, `SELECT nextval('game_uin_seq')`).Scan(&next); err != nil {
		return 0, false, err
	}
	uin := uint32(next)
	// Login replaces this password straight away, so it is never handed out.
	err := s.game.CreateAccount(ctx, uin, fmt.Sprintf("道友%d", uin), randomPassword())
	if errors.Is(err, gm.ErrExists) {
		// The sequence never repeats a number, so this account was made by someone else. Never bind it.
		return 0, false, fmt.Errorf("game UIN %d already exists outside this service; move game_uin_seq past the UINs in use", uin)
	}
	return uin, true, err
}

// randomPassword returns 16 characters from [A-Za-z0-9], within the game's 6-16 printable ASCII rule.
func randomPassword() string {
	const alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"
	buf := make([]byte, 16)
	if _, err := rand.Read(buf); err != nil {
		panic(err) // crypto/rand does not fail on supported platforms
	}
	for i, b := range buf {
		buf[i] = alphabet[int(b)%len(alphabet)]
	}
	return string(buf)
}
