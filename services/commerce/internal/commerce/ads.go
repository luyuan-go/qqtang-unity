package commerce

import (
	"context"
	"database/sql"
	"errors"
)

// TryOn lets the player see a shop cosmetic on their own screen until ExpiresAt
// (Unix seconds). Nobody else sees it, and it grants nothing.
type TryOn struct {
	ItemID    uint16 `json:"item_id"`
	ExpiresAt int64  `json:"expires_at"`
}

// RewardAd records a finished rewarded video and returns the try-on it earns.
//
// Mini-game ad SDKs report completion only to the client, so the server cannot
// prove a video was watched. That is acceptable because the reward is worth
// nothing to anyone else; the server's job is the weekly cap and the off switch.
func (s *Service) RewardAd(ctx context.Context, uin uint32, requestID string, itemID uint16) (TryOn, error) {
	if !s.adsEnabled {
		return TryOn{}, fail(ErrDisabled, "rewarded ads are switched off")
	}
	if requestID == "" || len(requestID) > 64 {
		return TryOn{}, fail(ErrInvalid, "request_id must be 1 to 64 characters")
	}
	if !s.catalog.Sells(itemID) {
		return TryOn{}, fail(ErrInvalid, "item %d is not in the shop", itemID)
	}
	var tryOn TryOn
	err := s.inTx(ctx, func(tx *sql.Tx) error {
		if _, err := lockAccount(ctx, tx, uin); err != nil {
			return err
		}
		err := tx.QueryRowContext(ctx, `SELECT item_id, extract(epoch FROM expires_at)::bigint FROM ad_rewards WHERE uin = $1 AND request_id = $2`,
			uin, requestID).Scan(&tryOn.ItemID, &tryOn.ExpiresAt)
		if err == nil || !errors.Is(err, sql.ErrNoRows) {
			return err // a retried request gets the same try-on
		}
		var recent int
		if err := tx.QueryRowContext(ctx, `SELECT count(*) FROM ad_rewards WHERE uin = $1 AND created_at > now() - interval '7 days'`,
			uin).Scan(&recent); err != nil {
			return err
		}
		if recent >= AdWeeklyLimit {
			return fail(ErrLimitReached, "at most %d rewarded videos in 7 days", AdWeeklyLimit)
		}
		return tx.QueryRowContext(ctx, `INSERT INTO ad_rewards (uin, request_id, item_id, expires_at)
			VALUES ($1, $2, $3, now() + make_interval(secs => $4)) RETURNING item_id, extract(epoch FROM expires_at)::bigint`,
			uin, requestID, itemID, AdTryOnDuration.Seconds()).Scan(&tryOn.ItemID, &tryOn.ExpiresAt)
	})
	return tryOn, err
}

func activeTryOns(ctx context.Context, tx *sql.Tx, uin uint32) ([]TryOn, error) {
	rows, err := tx.QueryContext(ctx, `SELECT item_id, extract(epoch FROM expires_at)::bigint FROM ad_rewards WHERE uin = $1 AND expires_at > now() ORDER BY expires_at`, uin)
	if err != nil {
		return nil, err
	}
	tryOns := []TryOn{}
	for rows.Next() {
		var tryOn TryOn
		if err := rows.Scan(&tryOn.ItemID, &tryOn.ExpiresAt); err != nil {
			rows.Close()
			return nil, err
		}
		tryOns = append(tryOns, tryOn)
	}
	return tryOns, closeRows(rows)
}
