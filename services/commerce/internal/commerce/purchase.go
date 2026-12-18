package commerce

import (
	"context"
	"database/sql"
	"errors"
	"fmt"
	"strconv"

	"qqtang/commerce/internal/gm"
)

type PurchaseRequest struct {
	RequestID    string `json:"request_id"` // client-generated idempotency key, reused on retry
	SKU          string `json:"sku"`
	Price        int64  `json:"price"`                   // the price the player was shown and agreed to
	RecipientUIN uint32 `json:"recipient_uin,omitempty"` // another player's UIN to make this a gift
}

type Purchase struct {
	ID           int64  `json:"id"`
	SKU          string `json:"sku"`
	Price        int64  `json:"price"`
	RecipientUIN uint32 `json:"recipient_uin"`
	ItemID       uint16 `json:"item_id,omitempty"`
	PassVolume   int    `json:"pass_volume,omitempty"`
	Balance      int64  `json:"balance"` // the payer's balance afterwards
}

// Purchase spends 灵石 on a cosmetic or a premium pass track, for the payer
// or, for cosmetics, as a gift. A retried request (same request_id) returns
// the first result and charges nothing more.
func (s *Service) Purchase(ctx context.Context, uin uint32, request PurchaseRequest) (Purchase, error) {
	if request.RequestID == "" || len(request.RequestID) > 64 {
		return Purchase{}, fail(ErrInvalid, "request_id must be 1 to 64 characters")
	}
	if done, err := loadPurchase(ctx, s.db, uin, request.RequestID); err == nil {
		return done, nil
	} else if !errors.Is(err, sql.ErrNoRows) {
		return Purchase{}, err
	}
	sku, ok := s.catalog.SKU(request.SKU)
	if !ok {
		return Purchase{}, fail(ErrNotFound, "no sku %q", request.SKU)
	}
	if request.Price != sku.Price {
		return Purchase{}, fail(ErrPriceChanged, "%s costs %d, not %d", sku.ID, sku.Price, request.Price)
	}
	recipient := request.RecipientUIN
	if recipient == 0 {
		recipient = uin
	}
	gift := recipient != uin
	if gift && sku.ItemID == 0 {
		return Purchase{}, fail(ErrInvalid, "pass tracks cannot be gifted")
	}
	if sku.ItemID != 0 {
		// The game may already hold the item (a GM grant, say). Never sell it twice.
		account, err := s.game.Account(ctx, recipient)
		if errors.Is(err, gm.ErrNotFound) {
			return Purchase{}, fail(ErrNotFound, "player %d does not exist", recipient)
		}
		if err != nil {
			return Purchase{}, err
		}
		if account.Owns(sku.ItemID) {
			return Purchase{}, fail(ErrAlreadyOwned, "player %d already has item %d", recipient, sku.ItemID)
		}
		if !account.HasRoomFor(sku.ItemID) {
			return Purchase{}, fail(ErrInventoryFull, "player %d already holds %d kinds of item", recipient, gm.MaxItemKinds)
		}
	}

	var result Purchase
	err := s.inTx(ctx, func(tx *sql.Tx) error {
		balance, err := lockAccount(ctx, tx, uin)
		if err != nil {
			return err
		}
		// A concurrent retry may have finished while this one waited for the lock.
		if done, err := loadPurchase(ctx, tx, uin, request.RequestID); err == nil {
			result = done
			return nil
		} else if !errors.Is(err, sql.ErrNoRows) {
			return err
		}
		if gift {
			if err := s.checkGiftAllowed(ctx, tx, uin); err != nil {
				return err
			}
			if err := ensureAccount(ctx, tx, recipient); err != nil {
				return err
			}
		}
		if balance < sku.Price {
			return fail(ErrInsufficientFunds, "balance %d is below price %d", balance, sku.Price)
		}
		var id int64
		if err := tx.QueryRowContext(ctx, `INSERT INTO purchases (uin, request_id, sku, price, recipient_uin, item_id, pass_volume)
			VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING id`,
			uin, request.RequestID, sku.ID, sku.Price, recipient, sku.ItemID, sku.PassVolume).Scan(&id); err != nil {
			return err
		}
		granted, err := grantGoods(ctx, tx, sku, recipient, id)
		if err != nil {
			return err
		}
		if !granted {
			return fail(ErrAlreadyOwned, "player %d already has %s", recipient, sku.ID)
		}
		if balance, err = addBalance(ctx, tx, uin, -sku.Price, "purchase", strconv.FormatInt(id, 10)); err != nil {
			return err
		}
		result = Purchase{ID: id, SKU: sku.ID, Price: sku.Price, RecipientUIN: recipient, ItemID: sku.ItemID, PassVolume: sku.PassVolume, Balance: balance}
		return nil
	})
	return result, err
}

// grantGoods hands over what a SKU sells. It returns false if the recipient already has it.
func grantGoods(ctx context.Context, tx *sql.Tx, sku SKU, recipient uint32, purchaseID int64) (bool, error) {
	if sku.ItemID != 0 {
		return grantEntitlement(ctx, tx, recipient, sku.ItemID, fmt.Sprintf("purchase:%d", purchaseID))
	}
	result, err := tx.ExecContext(ctx, `INSERT INTO pass_premium (uin, volume, purchase_id) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING`,
		recipient, sku.PassVolume, purchaseID)
	if err != nil {
		return false, err
	}
	inserted, err := result.RowsAffected()
	return inserted == 1, err
}

// checkGiftAllowed applies the gift rules: the payer's account is old enough
// and has sent fewer than GiftWeeklyLimit gifts in the last 7 days. The caller
// holds the payer's lock, so the count cannot change underneath it.
func (s *Service) checkGiftAllowed(ctx context.Context, tx *sql.Tx, uin uint32) error {
	var oldEnough bool
	var sent int
	err := tx.QueryRowContext(ctx, `SELECT created_at <= now() - make_interval(secs => $2),
			(SELECT count(*) FROM purchases p WHERE p.uin = a.uin AND p.recipient_uin <> p.uin AND p.created_at > now() - interval '7 days')
		FROM accounts a WHERE a.uin = $1`, uin, s.giftMinAccountAge.Seconds()).Scan(&oldEnough, &sent)
	switch {
	case err != nil:
		return err
	case !oldEnough:
		return fail(ErrLimitReached, "accounts can send gifts %s after their first sign-in", s.giftMinAccountAge)
	case sent >= GiftWeeklyLimit:
		return fail(ErrLimitReached, "at most %d gifts in 7 days", GiftWeeklyLimit)
	}
	return nil
}

type rowQuerier interface {
	QueryRowContext(ctx context.Context, query string, args ...any) *sql.Row
}

// loadPurchase returns a finished purchase with the payer's current balance.
func loadPurchase(ctx context.Context, db rowQuerier, uin uint32, requestID string) (Purchase, error) {
	var p Purchase
	err := db.QueryRowContext(ctx, `SELECT p.id, p.sku, p.price, p.recipient_uin, p.item_id, p.pass_volume, a.balance
		FROM purchases p JOIN accounts a ON a.uin = p.uin WHERE p.uin = $1 AND p.request_id = $2`, uin, requestID).
		Scan(&p.ID, &p.SKU, &p.Price, &p.RecipientUIN, &p.ItemID, &p.PassVolume, &p.Balance)
	return p, err
}
