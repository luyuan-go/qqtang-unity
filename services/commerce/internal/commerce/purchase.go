package commerce

import (
	"context"
	"database/sql"
	"errors"
	"fmt"
	"slices"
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

// Purchase spends 灵石 on a cosmetic, the rest of a series or a premium pass
// track, for the payer or, for a cosmetic, as a gift. A retried request (same
// request_id) returns the first result and charges nothing more.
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
	recipient := request.RecipientUIN
	if recipient == 0 {
		recipient = uin
	}
	gift := recipient != uin
	if gift && sku.ItemID == 0 {
		// What a series costs depends on what the recipient has, and that is not the payer's to know.
		return Purchase{}, fail(ErrInvalid, "only single cosmetics can be gifted")
	}
	var account gm.Account // the recipient's game account; a pass track does not depend on it
	if sku.PassVolume == 0 {
		var err error
		account, err = s.game.Account(ctx, recipient)
		if errors.Is(err, gm.ErrNotFound) {
			return Purchase{}, fail(ErrNotFound, "player %d does not exist", recipient)
		}
		if err != nil {
			return Purchase{}, err
		}
	}
	senderName := ""
	if gift {
		payer, err := s.game.Account(ctx, uin)
		if err != nil {
			return Purchase{}, err
		}
		senderName = payer.Profile.Nickname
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
		owned, err := ownedItems(ctx, tx, recipient)
		if err != nil {
			return err
		}
		// The game may hold an item this service never sold (a GM grant, say), and this service one it has not delivered yet. Never sell either again.
		items, price := sku.offer(func(itemID uint16) bool {
			return account.Owns(itemID) || slices.ContainsFunc(owned, func(item OwnedItem) bool { return item.ItemID == itemID })
		})
		switch {
		case len(items) == 0 && sku.PassVolume == 0:
			return fail(ErrAlreadyOwned, "player %d already has %s", recipient, sku.ID)
		case request.Price != price:
			return fail(ErrPriceChanged, "%s costs %d, not %d", sku.ID, price, request.Price)
		case !account.HasRoomFor(items...):
			return fail(ErrInventoryFull, "player %d has no room for %d more kinds of item (at most %d)", recipient, len(items), gm.MaxItemKinds)
		}
		if gift {
			if err := s.checkGiftAllowed(ctx, tx, uin); err != nil {
				return err
			}
			if err := ensureAccount(ctx, tx, recipient); err != nil {
				return err
			}
		}
		if balance < price {
			return fail(ErrInsufficientFunds, "balance %d is below price %d", balance, price)
		}
		var id int64
		if err := tx.QueryRowContext(ctx, `INSERT INTO purchases (uin, request_id, sku, price, recipient_uin, item_id, pass_volume, sender_name)
			VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id`,
			uin, request.RequestID, sku.ID, price, recipient, sku.ItemID, sku.PassVolume, senderName).Scan(&id); err != nil {
			return err
		}
		granted, err := grantGoods(ctx, tx, items, sku.PassVolume, recipient, id)
		if err != nil {
			return err
		}
		if !granted {
			return fail(ErrAlreadyOwned, "player %d already has %s", recipient, sku.ID)
		}
		if balance, err = addBalance(ctx, tx, uin, -price, "purchase", strconv.FormatInt(id, 10)); err != nil {
			return err
		}
		result = Purchase{ID: id, SKU: sku.ID, Price: price, RecipientUIN: recipient, ItemID: sku.ItemID, PassVolume: sku.PassVolume, Balance: balance}
		return nil
	})
	return result, err
}

// grantGoods hands over what was bought: cosmetics, or a premium track if passVolume is set.
// It returns false if the recipient has any of it by now: a gift can arrive at the same moment.
func grantGoods(ctx context.Context, tx *sql.Tx, items []uint16, passVolume int, recipient uint32, purchaseID int64) (bool, error) {
	for _, itemID := range items {
		if granted, err := grantEntitlement(ctx, tx, recipient, itemID, fmt.Sprintf("purchase:%d", purchaseID)); err != nil || !granted {
			return false, err
		}
	}
	if passVolume == 0 {
		return true, nil
	}
	result, err := tx.ExecContext(ctx, `INSERT INTO pass_premium (uin, volume, purchase_id) VALUES ($1, $2, $3) ON CONFLICT DO NOTHING`,
		recipient, passVolume, purchaseID)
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
