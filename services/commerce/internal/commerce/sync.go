package commerce

import (
	"context"
	"database/sql"
	"errors"
	"time"

	"qqtang/commerce/internal/gm"
)

// RunSyncWorker delivers entitlement changes into the game until ctx ends.
//
// Every replica runs workers. FOR UPDATE SKIP LOCKED hands each changed row to
// exactly one worker at a time, so more replicas means more delivery
// throughput, and a crashed worker's row simply becomes available again.
// Delivery is level-triggered: the worker makes the game match the row as it
// is now, so a duplicate or late run is harmless.
func (s *Service) RunSyncWorker(ctx context.Context) {
	for ctx.Err() == nil {
		synced, err := s.syncNext(ctx)
		if err != nil && ctx.Err() == nil {
			s.log.Error("entitlement sync failed", "error", err)
		}
		if synced && err == nil {
			continue
		}
		select {
		case <-ctx.Done():
		case <-time.After(time.Second):
		}
	}
}

// syncNext delivers one changed entitlement, if any is due, and reports whether it found one.
func (s *Service) syncNext(ctx context.Context) (bool, error) {
	found := false
	err := s.inTx(ctx, func(tx *sql.Tx) error {
		var (
			uin      uint32
			itemID   uint16
			owned    bool
			version  int64
			attempts int
		)
		err := tx.QueryRowContext(ctx, `SELECT uin, item_id, owned, version, sync_attempts FROM entitlements
			WHERE synced_version < version AND next_sync_at <= now()
			ORDER BY next_sync_at LIMIT 1 FOR UPDATE SKIP LOCKED`).Scan(&uin, &itemID, &owned, &version, &attempts)
		if errors.Is(err, sql.ErrNoRows) {
			return nil
		}
		if err != nil {
			return err
		}
		found = true
		// The row stays locked during the game call, so a newer change to this
		// item waits, bumps version after we commit, and gets synced again.
		if syncErr := s.applyToGame(ctx, uin, itemID, owned); syncErr != nil {
			if !errors.Is(syncErr, gm.ErrPlayerOnline) {
				s.log.Warn("game delivery failed; will retry", "uin", uin, "item", itemID, "attempts", attempts+1, "error", syncErr)
			}
			_, err := tx.ExecContext(ctx, `UPDATE entitlements
				SET sync_attempts = sync_attempts + 1, last_sync_error = $3, next_sync_at = now() + make_interval(secs => $4)
				WHERE uin = $1 AND item_id = $2`, uin, itemID, syncErr.Error(), retryDelay(attempts).Seconds())
			return err
		}
		_, err = tx.ExecContext(ctx, `UPDATE entitlements SET synced_version = $3, sync_attempts = 0, last_sync_error = ''
			WHERE uin = $1 AND item_id = $2`, uin, itemID, version)
		return err
	})
	return found, err
}

// retryDelay backs off exponentially from 2 seconds up to 10 minutes.
func retryDelay(attempts int) time.Duration {
	return min(2*time.Second<<min(attempts, 9), 10*time.Minute)
}

// applyToGame makes the game inventory hold the item exactly when owned is
// true. Taking an item back is refused while the player is online, so a
// revocation waits (with backoff) until they log out.
func (s *Service) applyToGame(ctx context.Context, uin uint32, itemID uint16, owned bool) error {
	ctx, cancel := context.WithTimeout(ctx, 10*time.Second)
	defer cancel()
	account, err := s.game.Account(ctx, uin)
	if err != nil {
		return err
	}
	switch has := account.Owns(itemID); {
	case owned && !has:
		return s.game.GrantItem(ctx, uin, itemID)
	case !owned && has:
		return s.game.RevokeItem(ctx, uin, itemID)
	}
	return nil
}
