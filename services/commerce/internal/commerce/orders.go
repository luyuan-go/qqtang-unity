package commerce

import (
	"context"
	"crypto/rand"
	"database/sql"
	"encoding/hex"
	"fmt"
	"strconv"
	"time"

	"qqtang/commerce/internal/payment"
)

// Order is a real-money top-up.
type Order struct {
	ID          string `json:"id"`
	ProductID   string `json:"product_id"`
	AmountCents int64  `json:"amount_cents"`
	Spirit      int64  `json:"spirit"`
	Provider    string `json:"provider"`
	State       string `json:"state"` // created, paid or refunded
}

// CreateOrder opens a top-up order. The player pays it in the provider's
// client SDK, and the provider then reports the payment to HandlePayment.
func (s *Service) CreateOrder(ctx context.Context, uin uint32, productID, provider string) (Order, error) {
	topUp, ok := s.catalog.TopUp(productID)
	if !ok {
		return Order{}, fail(ErrNotFound, "no top-up product %q", productID)
	}
	id := make([]byte, 16)
	if _, err := rand.Read(id); err != nil {
		return Order{}, err
	}
	order := Order{ID: "o_" + hex.EncodeToString(id), ProductID: productID, AmountCents: topUp.AmountCents,
		Spirit: topUp.Spirit, Provider: provider, State: "created"}
	// Selecting from accounts turns a token that outlived its account (a wiped database) into a clean not_found.
	// The casts are needed: PostgreSQL cannot infer parameter types through INSERT ... SELECT.
	result, err := s.db.ExecContext(ctx, `INSERT INTO orders (id, uin, product_id, amount_cents, spirit, provider, state)
		SELECT $1::text, uin, $3::text, $4::bigint, $5::bigint, $6::text, 'created' FROM accounts WHERE uin = $2`,
		order.ID, uin, productID, order.AmountCents, order.Spirit, provider)
	if err != nil {
		return Order{}, err
	}
	inserted, err := result.RowsAffected()
	if err != nil {
		return Order{}, err
	}
	if inserted == 0 {
		return Order{}, fail(ErrNotFound, "account %d has not signed in", uin)
	}
	return order, nil
}

// Order returns one of the player's own orders.
func (s *Service) Order(ctx context.Context, uin uint32, id string) (Order, error) {
	order := Order{ID: id}
	err := s.db.QueryRowContext(ctx, `SELECT product_id, amount_cents, spirit, provider, state FROM orders WHERE id = $1 AND uin = $2`,
		id, uin).Scan(&order.ProductID, &order.AmountCents, &order.Spirit, &order.Provider, &order.State)
	return order, notFoundIfNoRows(err, "no order %s", id)
}

// HandlePayment applies one verified provider event. Providers retry until
// they get a 2xx, so repeated and late events are normal: every step is
// conditional on the order's current state, and a repeat changes nothing.
func (s *Service) HandlePayment(ctx context.Context, provider string, event payment.Event) error {
	return s.inTx(ctx, func(tx *sql.Tx) error {
		var (
			uin                  uint32
			amount, spirit       int64
			orderProvider, state string
			providerTxn          sql.NullString
			paidAt               sql.NullTime
		)
		err := tx.QueryRowContext(ctx, `SELECT uin, amount_cents, spirit, provider, state, provider_txn, paid_at
			FROM orders WHERE id = $1 FOR UPDATE`, event.OrderID).
			Scan(&uin, &amount, &spirit, &orderProvider, &state, &providerTxn, &paidAt)
		if err != nil {
			return notFoundIfNoRows(err, "no order %s", event.OrderID)
		}
		switch {
		case orderProvider != provider:
			return fail(ErrInvalid, "order %s belongs to provider %s, not %s", event.OrderID, orderProvider, provider)
		case amount != event.AmountCents:
			return fail(ErrInvalid, "order %s is %d cents, the event says %d", event.OrderID, amount, event.AmountCents)
		case providerTxn.Valid && providerTxn.String != event.ProviderTxn:
			return fail(ErrConflict, "order %s was paid by transaction %s, not %s", event.OrderID, providerTxn.String, event.ProviderTxn)
		}

		switch event.Kind {
		case payment.Paid:
			if state != "created" {
				return nil // already applied
			}
			if _, err := tx.ExecContext(ctx, `UPDATE orders SET state = 'paid', provider_txn = $2, paid_at = now() WHERE id = $1`,
				event.OrderID, event.ProviderTxn); err != nil {
				return err
			}
			_, err := addBalance(ctx, tx, uin, spirit, "topup", event.OrderID)
			return err
		case payment.Refunded:
			switch state {
			case "refunded":
				return nil
			case "created":
				// The refund overtook its payment notification. Fail so the provider retries it after the payment lands.
				return fail(ErrConflict, "order %s is not paid yet", event.OrderID)
			}
			if _, err := tx.ExecContext(ctx, `UPDATE orders SET state = 'refunded', refunded_at = now() WHERE id = $1`, event.OrderID); err != nil {
				return err
			}
			return refund(ctx, tx, uin, event.OrderID, spirit, paidAt.Time)
		}
		return fail(ErrInvalid, "unknown payment event kind %q", event.Kind)
	})
}

// refund takes refunded 灵石 back. If the player already spent them, the
// balance goes negative and blocks purchases until it is paid back. Gifts the
// player sent since that top-up are then taken back from their recipients,
// newest first, until the debt is covered: a refunded payment must not leave
// free items on someone else's account (the stolen-card-to-gift pattern).
// A taken-back gift is credited to the payer, as if it had not been bought.
func refund(ctx context.Context, tx *sql.Tx, uin uint32, orderID string, spirit int64, paidAt time.Time) error {
	balance, err := addBalance(ctx, tx, uin, -spirit, "topup_refund", orderID)
	if err != nil || balance >= 0 {
		return err
	}
	type gift struct {
		id        int64
		recipient uint32
		itemID    uint16
		price     int64
	}
	rows, err := tx.QueryContext(ctx, `SELECT id, recipient_uin, item_id, price FROM purchases
		WHERE uin = $1 AND recipient_uin <> uin AND item_id <> 0 AND NOT clawed_back AND created_at >= $2
		ORDER BY created_at DESC, id DESC FOR UPDATE`, uin, paidAt)
	if err != nil {
		return err
	}
	var gifts []gift
	for rows.Next() {
		var g gift
		if err := rows.Scan(&g.id, &g.recipient, &g.itemID, &g.price); err != nil {
			rows.Close()
			return err
		}
		gifts = append(gifts, g)
	}
	if err := closeRows(rows); err != nil {
		return err
	}
	for _, g := range gifts {
		if balance >= 0 {
			break
		}
		if _, err := tx.ExecContext(ctx, `UPDATE purchases SET clawed_back = true WHERE id = $1`, g.id); err != nil {
			return err
		}
		if err := revokeEntitlement(ctx, tx, g.recipient, g.itemID, fmt.Sprintf("purchase:%d", g.id)); err != nil {
			return err
		}
		if balance, err = addBalance(ctx, tx, uin, g.price, "gift_clawback", strconv.FormatInt(g.id, 10)); err != nil {
			return err
		}
	}
	return nil
}
