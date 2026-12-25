// Package commerce is the commerce service's domain: platform sign-in, the
// 灵石 wallet, top-up orders, purchases and gifts, the travel pass,
// rewarded-ad try-ons, and delivery of cosmetics into the game.
//
// Consistency rules used throughout this package:
//   - PostgreSQL holds all state. Replicas keep nothing in memory, so they
//     can be added or removed at any time.
//   - A change runs in one transaction that first locks the player's accounts
//     row. One player's balance and weekly limits are therefore read and
//     changed by one request at a time, on whichever replica it lands.
//   - Locks are taken in one order everywhere: order row, then the payer's
//     accounts row, then purchases rows, then entitlements rows. No
//     transaction holds one player's accounts lock while waiting for another's.
//   - Every input that can arrive twice carries a key a UNIQUE constraint
//     enforces: the client's request_id, the provider's transaction id, and
//     (uin, reason, reference) in the ledger.
//   - The game inventory is changed only by the sync worker, from the
//     entitlements table, after the deciding transaction has committed.
package commerce

import (
	"context"
	"database/sql"
	_ "embed"
	"errors"
	"fmt"
	"log/slog"
	"time"

	"qqtang/commerce/internal/gm"
)

// Error kinds. Messages wrap one of them; the HTTP layer maps each to a status code.
var (
	ErrInvalid           = errors.New("invalid_request")
	ErrUnauthorized      = errors.New("unauthorized")
	ErrNotFound          = errors.New("not_found")
	ErrAlreadyOwned      = errors.New("already_owned")
	ErrInventoryFull     = errors.New("inventory_full")
	ErrPriceChanged      = errors.New("price_changed")
	ErrInsufficientFunds = errors.New("insufficient_funds")
	ErrLimitReached      = errors.New("limit_reached")
	ErrDisabled          = errors.New("disabled")
	ErrConflict          = errors.New("conflict")
)

func fail(kind error, format string, args ...any) error {
	return fmt.Errorf("%w: %s", kind, fmt.Sprintf(format, args...))
}

// Product rules (docs/MONETIZATION_PLAN.md §1 and §3). Limits count over a
// rolling 7 days; there are no daily limits.
const (
	GiftWeeklyLimit   = 5
	GiftMinAccountAge = 7 * 24 * time.Hour
	AdWeeklyLimit     = 14
	AdTryOnDuration   = time.Hour
	SeriesPercent     = 85 // what is missing of a series costs this much of its shelf prices (§7)
	giftsShown        = 20 // the newest received gifts that Me lists
	SessionTTL        = 12 * time.Hour
)

type Service struct {
	db                *sql.DB
	game              *gm.Client
	catalog           *Catalog
	secret            []byte
	identities        map[string]IdentityProvider
	adsEnabled        bool
	giftMinAccountAge time.Duration
	log               *slog.Logger
}

type Options struct {
	DB                *sql.DB
	Game              *gm.Client
	Catalog           *Catalog // already validated
	TokenSecret       []byte
	Identities        []IdentityProvider
	AdsEnabled        bool
	GiftMinAccountAge time.Duration
	Logger            *slog.Logger
}

func New(options Options) *Service {
	identities := make(map[string]IdentityProvider)
	for _, provider := range options.Identities {
		identities[provider.Name()] = provider
	}
	return &Service{
		db: options.DB, game: options.Game, catalog: options.Catalog, secret: options.TokenSecret,
		identities: identities, adsEnabled: options.AdsEnabled,
		giftMinAccountAge: options.GiftMinAccountAge, log: options.Logger,
	}
}

//go:embed schema.sql
var schema string

// Migrate applies the schema. Replicas that start together take turns under a
// PostgreSQL advisory lock, which belongs to one session: hence one connection.
func Migrate(ctx context.Context, db *sql.DB) error {
	conn, err := db.Conn(ctx)
	if err != nil {
		return err
	}
	defer conn.Close()
	const lockKey = 7271001
	if _, err := conn.ExecContext(ctx, `SELECT pg_advisory_lock($1)`, lockKey); err != nil {
		return fmt.Errorf("lock schema migration: %w", err)
	}
	defer conn.ExecContext(context.Background(), `SELECT pg_advisory_unlock($1)`, lockKey)
	if _, err := conn.ExecContext(ctx, schema); err != nil {
		return fmt.Errorf("apply schema: %w", err)
	}
	return nil
}

// Ready reports whether this replica can reach its database. Load balancers
// use it to stop sending requests to a replica that cannot.
func (s *Service) Ready(ctx context.Context) error {
	return s.db.PingContext(ctx)
}

// CatalogView is what clients see of the shop.
type CatalogView struct {
	*Catalog
	SeriesPercent int  `json:"series_percent"`
	AdsEnabled    bool `json:"ads_enabled"`
}

func (s *Service) Catalog() CatalogView {
	return CatalogView{Catalog: s.catalog, SeriesPercent: SeriesPercent, AdsEnabled: s.adsEnabled}
}

// Me is a player's wallet and commerce state.
type Me struct {
	UIN            uint32      `json:"uin"`
	Balance        int64       `json:"balance"`
	Items          []OwnedItem `json:"items"`
	PremiumVolumes []int       `json:"premium_volumes"`
	GiftsReceived  []Gift      `json:"gifts_received"` // newest first
	GiftsLeft      int         `json:"gifts_left_this_week"`
	AdsLeft        int         `json:"ads_left_this_week"`
	TryOns         []TryOn     `json:"try_ons"`
}

// OwnedItem is a cosmetic this service sold or awarded to the player.
// Delivered turns true once the game inventory holds it.
type OwnedItem struct {
	ItemID    uint16 `json:"item_id"`
	Delivered bool   `json:"delivered"`
}

// Gift is a cosmetic another player bought for this one.
type Gift struct {
	ID       int64  `json:"id"`
	FromUIN  uint32 `json:"from_uin"`
	FromName string `json:"from_name"` // the sender's nickname at the time
	ItemID   uint16 `json:"item_id"`
	SentAt   int64  `json:"sent_at"` // Unix seconds
}

func (s *Service) Me(ctx context.Context, uin uint32) (Me, error) {
	me := Me{UIN: uin}
	err := s.inSnapshot(ctx, func(tx *sql.Tx) error {
		err := tx.QueryRowContext(ctx, `SELECT balance FROM accounts WHERE uin = $1`, uin).Scan(&me.Balance)
		if err != nil {
			return notFoundIfNoRows(err, "account %d has not signed in", uin)
		}
		if me.Items, err = ownedItems(ctx, tx, uin); err != nil {
			return err
		}
		if me.PremiumVolumes, err = premiumVolumes(ctx, tx, uin); err != nil {
			return err
		}
		if me.GiftsReceived, err = giftsReceived(ctx, tx, uin); err != nil {
			return err
		}
		var giftsSent, adsWatched int
		if err := tx.QueryRowContext(ctx, `SELECT
				(SELECT count(*) FROM purchases WHERE uin = $1 AND recipient_uin <> uin AND created_at > now() - interval '7 days'),
				(SELECT count(*) FROM ad_rewards WHERE uin = $1 AND created_at > now() - interval '7 days')`,
			uin).Scan(&giftsSent, &adsWatched); err != nil {
			return err
		}
		me.GiftsLeft = max(GiftWeeklyLimit-giftsSent, 0)
		if s.adsEnabled {
			me.AdsLeft = max(AdWeeklyLimit-adsWatched, 0)
		}
		me.TryOns, err = activeTryOns(ctx, tx, uin)
		return err
	})
	return me, err
}

// inTx runs fn in a read-committed transaction; fn takes the row locks it needs.
func (s *Service) inTx(ctx context.Context, fn func(*sql.Tx) error) error {
	return s.run(ctx, nil, fn)
}

// inSnapshot runs a read-only fn against one consistent snapshot.
func (s *Service) inSnapshot(ctx context.Context, fn func(*sql.Tx) error) error {
	return s.run(ctx, &sql.TxOptions{Isolation: sql.LevelRepeatableRead, ReadOnly: true}, fn)
}

func (s *Service) run(ctx context.Context, options *sql.TxOptions, fn func(*sql.Tx) error) error {
	tx, err := s.db.BeginTx(ctx, options)
	if err != nil {
		return err
	}
	defer tx.Rollback() // does nothing once committed
	if err := fn(tx); err != nil {
		return err
	}
	return tx.Commit()
}

// lockAccount takes the per-player lock and returns the balance under it.
//
// The lock is FOR NO KEY UPDATE, not FOR UPDATE: a row that names this player
// in a foreign key (a gift to them, an item granted to them) only needs a KEY
// SHARE lock, which this mode lets through. With FOR UPDATE, two players
// gifting each other at the same moment would wait on each other's lock and
// PostgreSQL would have to abort one of them as a deadlock.
func lockAccount(ctx context.Context, tx *sql.Tx, uin uint32) (int64, error) {
	var balance int64
	err := tx.QueryRowContext(ctx, `SELECT balance FROM accounts WHERE uin = $1 FOR NO KEY UPDATE`, uin).Scan(&balance)
	return balance, notFoundIfNoRows(err, "account %d has not signed in", uin)
}

// ensureAccount gives a gift recipient an accounts row. Callers have checked
// with the game that the account exists.
func ensureAccount(ctx context.Context, tx *sql.Tx, uin uint32) error {
	_, err := tx.ExecContext(ctx, `INSERT INTO accounts (uin, managed_password) VALUES ($1, false) ON CONFLICT (uin) DO NOTHING`, uin)
	return err
}

// addBalance changes a balance and writes its ledger entry in the same transaction.
func addBalance(ctx context.Context, tx *sql.Tx, uin uint32, delta int64, reason, reference string) (int64, error) {
	var after int64
	if err := tx.QueryRowContext(ctx, `UPDATE accounts SET balance = balance + $2 WHERE uin = $1 RETURNING balance`, uin, delta).Scan(&after); err != nil {
		return 0, notFoundIfNoRows(err, "account %d has not signed in", uin)
	}
	_, err := tx.ExecContext(ctx, `INSERT INTO ledger (uin, delta, balance_after, reason, reference) VALUES ($1, $2, $3, $4, $5)`,
		uin, delta, after, reason, reference)
	return after, err
}

// grantEntitlement records that the player owns a cosmetic and queues it for
// delivery. It returns false when the player already owns it. Concurrent
// grants of one item serialize on the primary key, and the second one sees
// the first as owned.
func grantEntitlement(ctx context.Context, tx *sql.Tx, uin uint32, itemID uint16, source string) (bool, error) {
	var version int64
	err := tx.QueryRowContext(ctx, `INSERT INTO entitlements (uin, item_id, owned, source) VALUES ($1, $2, true, $3)
		ON CONFLICT (uin, item_id) DO UPDATE
			SET owned = true, source = excluded.source, version = entitlements.version + 1,
			    sync_attempts = 0, next_sync_at = now(), last_sync_error = ''
			WHERE NOT entitlements.owned
		RETURNING version`, uin, itemID, source).Scan(&version)
	if errors.Is(err, sql.ErrNoRows) {
		return false, nil
	}
	return err == nil, err
}

// revokeEntitlement takes back a cosmetic, but only if it still comes from source.
func revokeEntitlement(ctx context.Context, tx *sql.Tx, uin uint32, itemID uint16, source string) error {
	_, err := tx.ExecContext(ctx, `UPDATE entitlements
		SET owned = false, version = version + 1, sync_attempts = 0, next_sync_at = now(), last_sync_error = ''
		WHERE uin = $1 AND item_id = $2 AND owned AND source = $3`, uin, itemID, source)
	return err
}

// ownedItems lists every cosmetic this service sold or awarded to the player, delivered or not.
func ownedItems(ctx context.Context, tx *sql.Tx, uin uint32) ([]OwnedItem, error) {
	rows, err := tx.QueryContext(ctx, `SELECT item_id, synced_version >= version FROM entitlements WHERE uin = $1 AND owned ORDER BY item_id`, uin)
	if err != nil {
		return nil, err
	}
	items := []OwnedItem{}
	for rows.Next() {
		var item OwnedItem
		if err := rows.Scan(&item.ItemID, &item.Delivered); err != nil {
			rows.Close()
			return nil, err
		}
		items = append(items, item)
	}
	return items, closeRows(rows)
}

func giftsReceived(ctx context.Context, tx *sql.Tx, uin uint32) ([]Gift, error) {
	rows, err := tx.QueryContext(ctx, `SELECT id, uin, sender_name, item_id, extract(epoch FROM created_at)::bigint FROM purchases
		WHERE recipient_uin = $1 AND recipient_uin <> uin AND NOT clawed_back ORDER BY id DESC LIMIT $2`, uin, giftsShown)
	if err != nil {
		return nil, err
	}
	gifts := []Gift{}
	for rows.Next() {
		var gift Gift
		if err := rows.Scan(&gift.ID, &gift.FromUIN, &gift.FromName, &gift.ItemID, &gift.SentAt); err != nil {
			rows.Close()
			return nil, err
		}
		gifts = append(gifts, gift)
	}
	return gifts, closeRows(rows)
}

func premiumVolumes(ctx context.Context, tx *sql.Tx, uin uint32) ([]int, error) {
	rows, err := tx.QueryContext(ctx, `SELECT volume FROM pass_premium WHERE uin = $1 ORDER BY volume`, uin)
	if err != nil {
		return nil, err
	}
	volumes := []int{}
	for rows.Next() {
		var volume int
		if err := rows.Scan(&volume); err != nil {
			rows.Close()
			return nil, err
		}
		volumes = append(volumes, volume)
	}
	return volumes, closeRows(rows)
}

func closeRows(rows *sql.Rows) error {
	if err := rows.Err(); err != nil {
		rows.Close()
		return err
	}
	return rows.Close()
}

func notFoundIfNoRows(err error, format string, args ...any) error {
	if errors.Is(err, sql.ErrNoRows) {
		return fail(ErrNotFound, format, args...)
	}
	return err
}
