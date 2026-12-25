package commerce

// These tests need a real PostgreSQL: the rules under test (row locks, unique
// constraints, SKIP LOCKED) are the database's own behaviour.
//
//	docker compose up -d && docker compose exec postgres createdb -U commerce commerce_test   (in services/commerce)
//	COMMERCE_TEST_DATABASE_URL=postgres://commerce:commerce@127.0.0.1:5432/commerce_test?sslmode=disable go test ./...
//
// The test database's public schema is dropped and recreated on every run: never name one you want to keep.

import (
	"context"
	"database/sql"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"log/slog"
	"net/http"
	"net/http/httptest"
	"os"
	"slices"
	"strconv"
	"strings"
	"sync"
	"testing"

	_ "github.com/jackc/pgx/v5/stdlib"

	"qqtang/commerce/internal/gm"
	"qqtang/commerce/internal/payment"
)

// fakeGame stands in for the game server's GM API.
type fakeGame struct {
	mu        sync.Mutex
	inventory map[uint32]map[uint16]bool
	wins      map[uint32]uint32
	online    map[uint32]bool
}

func newFakeGame(uins ...uint32) *fakeGame {
	game := &fakeGame{inventory: map[uint32]map[uint16]bool{}, wins: map[uint32]uint32{}, online: map[uint32]bool{}}
	for _, uin := range uins {
		game.inventory[uin] = map[uint16]bool{}
	}
	return game
}

func (g *fakeGame) has(uin uint32, itemID uint16) bool {
	g.mu.Lock()
	defer g.mu.Unlock()
	return g.inventory[uin][itemID]
}

func (g *fakeGame) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	g.mu.Lock()
	defer g.mu.Unlock()
	parts := strings.Split(strings.Trim(strings.TrimPrefix(r.URL.Path, "/gm/api/"), "/"), "/")
	switch {
	case parts[0] == "items":
		// Everything is a bubble skin except 20003 (a battle prop) and 9001 (an avatar frame).
		items := []gm.Item{{ID: 20003, Name: "prop"}, {ID: 9001, Name: "frame", Equipment: true, Slot: "frame"}}
		for id := uint32(1); id <= 30; id++ {
			items = append(items, gm.Item{ID: id, Name: fmt.Sprint("skin ", id), Equipment: true, Slot: "bubble"})
		}
		json.NewEncoder(w).Encode(map[string]any{"items": items, "total": len(items)})
	case parts[0] == "accounts" && len(parts) == 1 && r.Method == http.MethodPost:
		var body struct{ UIN uint32 }
		json.NewDecoder(r.Body).Decode(&body)
		if g.inventory[body.UIN] != nil {
			w.WriteHeader(http.StatusConflict)
			return
		}
		g.inventory[body.UIN] = map[uint16]bool{}
	case parts[0] == "accounts" && len(parts) >= 2:
		uin64, _ := strconv.ParseUint(parts[1], 10, 32)
		uin := uint32(uin64)
		if g.inventory[uin] == nil {
			w.WriteHeader(http.StatusNotFound)
			return
		}
		if len(parts) == 4 && parts[2] == "inventory" {
			item64, _ := strconv.ParseUint(parts[3], 10, 16)
			if r.Method == http.MethodDelete {
				if g.online[uin] {
					w.WriteHeader(http.StatusConflict)
					return
				}
				delete(g.inventory[uin], uint16(item64))
			} else {
				g.inventory[uin][uint16(item64)] = true
			}
		}
		if len(parts) == 3 && parts[2] == "password" {
			io.Copy(io.Discard, r.Body)
		}
		var account gm.Account
		account.UIN = uin
		account.Profile.Nickname = fmt.Sprint("player ", uin)
		account.Profile.GameInfo.Wins = g.wins[uin]
		for id := range g.inventory[uin] {
			account.Profile.Inventory = append(account.Profile.Inventory, struct {
				ID       uint16 `json:"id"`
				Quantity uint32 `json:"quantity"`
			}{id, 1})
		}
		json.NewEncoder(w).Encode(account)
	default:
		w.WriteHeader(http.StatusNotFound)
	}
}

type fixture struct {
	*Service
	db   *sql.DB
	game *fakeGame
	ctx  context.Context
	t    *testing.T
}

func newFixture(t *testing.T) *fixture {
	url := os.Getenv("COMMERCE_TEST_DATABASE_URL")
	if url == "" {
		t.Skip("set COMMERCE_TEST_DATABASE_URL to run the PostgreSQL-backed tests")
	}
	ctx := context.Background()
	db, err := sql.Open("pgx", url)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { db.Close() })
	if _, err := db.ExecContext(ctx, `DROP SCHEMA public CASCADE; CREATE SCHEMA public`); err != nil {
		t.Fatal(err)
	}
	if err := Migrate(ctx, db); err != nil {
		t.Fatal(err)
	}
	game := newFakeGame(1000001, 1000002)
	gameServer := httptest.NewServer(game)
	t.Cleanup(gameServer.Close)
	client := &gm.Client{BaseURL: gameServer.URL, HTTP: gameServer.Client()}

	catalog := &Catalog{
		Items:  []ItemSKU{{SKU: "skin-1", ItemID: 1, Price: 120}, {SKU: "skin-2", ItemID: 2, Price: 120}},
		Series: []SeriesSKU{{SKU: "series-1", Name: "both skins", ItemIDs: []uint16{1, 2}}},
		TopUps: []TopUp{{ProductID: "spirit-300", AmountCents: 3000, Spirit: 300}},
		PassVolumes: []PassVolume{{Volume: 1, SKU: "pass-1", Price: 180,
			Free:    []uint16{0, 11, 0, 12, 0, 13, 0, 14, 0, 15},
			Premium: []uint16{20, 21, 22, 23, 24, 25, 26, 27, 28, 29}}},
	}
	gameItems, err := client.Items(ctx)
	if err != nil {
		t.Fatal(err)
	}
	if err := catalog.Validate(gameItems); err != nil {
		t.Fatal(err)
	}
	service := New(Options{DB: db, Game: client, Catalog: catalog, TokenSecret: []byte("0123456789abcdef0123456789abcdef"),
		Identities: []IdentityProvider{DevIdentity{}}, AdsEnabled: true, Logger: slog.New(slog.NewTextHandler(io.Discard, nil))})
	return &fixture{Service: service, db: db, game: game, ctx: ctx, t: t}
}

func (f *fixture) login(credential string) uint32 {
	f.t.Helper()
	session, err := f.Login(f.ctx, "dev", credential)
	if err != nil {
		f.t.Fatalf("login %s: %v", credential, err)
	}
	return session.UIN
}

// topUp pays a 300 灵石 order and returns its id.
func (f *fixture) topUp(uin uint32) string {
	f.t.Helper()
	order, err := f.CreateOrder(f.ctx, uin, "spirit-300", payment.DevName)
	if err != nil {
		f.t.Fatal(err)
	}
	f.pay(order, payment.Paid)
	return order.ID
}

func (f *fixture) pay(order Order, kind payment.Kind) {
	f.t.Helper()
	event := payment.Event{OrderID: order.ID, ProviderTxn: "txn-" + order.ID, AmountCents: order.AmountCents, Kind: kind}
	if err := f.HandlePayment(f.ctx, payment.DevName, event); err != nil {
		f.t.Fatalf("%s event for %s: %v", kind, order.ID, err)
	}
}

func (f *fixture) balance(uin uint32) int64 {
	f.t.Helper()
	me, err := f.Me(f.ctx, uin)
	if err != nil {
		f.t.Fatal(err)
	}
	return me.Balance
}

// syncAll runs the delivery worker until nothing is due.
func (f *fixture) syncAll() {
	f.t.Helper()
	if _, err := f.db.ExecContext(f.ctx, `UPDATE entitlements SET next_sync_at = now()`); err != nil {
		f.t.Fatal(err)
	}
	for range 100 {
		found, err := f.syncNext(f.ctx)
		if err != nil {
			f.t.Fatal(err)
		}
		if !found {
			return
		}
	}
}

// The example catalog is what local setups run with. Which of its IDs are game equipment only the game server can
// tell, at startup; everything else about the file is checked here.
func TestExampleCatalogIsValid(t *testing.T) {
	catalog, err := LoadCatalog("../../catalog.example.json")
	if err != nil {
		t.Fatal(err)
	}
	var gameItems []gm.Item
	for id := range uint32(0x10000) {
		gameItems = append(gameItems, gm.Item{ID: id, Equipment: true})
	}
	if err := catalog.Validate(gameItems); err != nil {
		t.Fatal(err)
	}
}

func TestSeriesPriceCoversOnlyWhatIsMissing(t *testing.T) {
	series := SKU{ID: "s", Series: []ItemSKU{{ItemID: 1, Price: 120}, {ItemID: 2, Price: 121}, {ItemID: 3, Price: 180}}}
	for _, c := range []struct {
		held, missing string
		price         int64
	}{
		{"", "[1 2 3]", 358}, // 421 × 0.85 = 357.85, rounded up
		{"3", "[1 2]", 205},  // 241 × 0.85 = 204.85, rounded up; the client's test holds the same sum
		{"1 2", "[3]", 153},  // a single missing item gets the series price too
		{"1 2 3 4", "[]", 0},
	} {
		items, price := series.offer(func(itemID uint16) bool { return slices.Contains(strings.Fields(c.held), fmt.Sprint(itemID)) })
		if fmt.Sprint(items) != c.missing || price != c.price {
			t.Errorf("holding %q: offer = %v for %d, want %s for %d", c.held, items, price, c.missing, c.price)
		}
	}
}

func TestCatalogRejectsAnythingButCosmetics(t *testing.T) {
	gameItems := []gm.Item{{ID: 1, Equipment: true, Slot: "bubble"}, {ID: 2, Equipment: true, Slot: "bubble"}, {ID: 9001, Equipment: true, Slot: "frame"}, {ID: 20003}}
	shelf := []ItemSKU{{SKU: "a", ItemID: 1, Price: 10}, {SKU: "b", ItemID: 2, Price: 10}}
	for name, catalog := range map[string]*Catalog{
		"battle prop":  {Items: []ItemSKU{{SKU: "prop", ItemID: 20003, Price: 10}}},
		"avatar frame": {Items: []ItemSKU{{SKU: "frame", ItemID: 9001, Price: 10}}},
		"sold twice":   {Items: []ItemSKU{{SKU: "a", ItemID: 1, Price: 10}, {SKU: "b", ItemID: 1, Price: 10}}},
		"free price":   {Items: []ItemSKU{{SKU: "a", ItemID: 1, Price: 0}}},

		"series of one":             {Items: shelf, Series: []SeriesSKU{{SKU: "s", Name: "s", ItemIDs: []uint16{1}}}},
		"series counting one twice": {Items: shelf, Series: []SeriesSKU{{SKU: "s", Name: "s", ItemIDs: []uint16{1, 1, 2}}}},
		"series beyond the shelf":   {Items: shelf[:1], Series: []SeriesSKU{{SKU: "s", Name: "s", ItemIDs: []uint16{1, 2}}}},
		"series without a name":     {Items: shelf, Series: []SeriesSKU{{SKU: "s", ItemIDs: []uint16{1, 2}}}},
		"series under a used sku":   {Items: shelf, Series: []SeriesSKU{{SKU: "a", Name: "s", ItemIDs: []uint16{1, 2}}}},
	} {
		if err := catalog.Validate(gameItems); err == nil {
			t.Errorf("%s: the catalog must be rejected", name)
		}
	}
}

func TestTopUpIsCreditedOnceHoweverOftenItIsReported(t *testing.T) {
	f := newFixture(t)
	uin := f.login("1000001")
	order, err := f.CreateOrder(f.ctx, uin, "spirit-300", payment.DevName)
	if err != nil {
		t.Fatal(err)
	}
	f.pay(order, payment.Paid)
	f.pay(order, payment.Paid)
	if got := f.balance(uin); got != 300 {
		t.Fatalf("balance = %d after a duplicated payment notification, want 300", got)
	}
	wrongAmount := payment.Event{OrderID: order.ID, ProviderTxn: "txn-" + order.ID, AmountCents: 1, Kind: payment.Paid}
	if err := f.HandlePayment(f.ctx, payment.DevName, wrongAmount); !errors.Is(err, ErrInvalid) {
		t.Fatalf("an event with another amount must be rejected, got %v", err)
	}
}

func TestPurchaseChargesOnceAndDelivers(t *testing.T) {
	f := newFixture(t)
	uin := f.login("1000001")
	f.topUp(uin)

	first, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "r1", SKU: "skin-1", Price: 120})
	if err != nil || first.Balance != 180 {
		t.Fatalf("purchase = %+v, %v; want balance 180", first, err)
	}
	f.syncAll()
	if !f.game.has(uin, 1) {
		t.Fatal("the bought skin must reach the game inventory")
	}
	// The retry arrives after delivery: it must still answer with the first result.
	retry, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "r1", SKU: "skin-1", Price: 120})
	if err != nil || retry.ID != first.ID || f.balance(uin) != 180 {
		t.Fatalf("retry = %+v, %v, balance %d; want the first purchase and no second charge", retry, err, f.balance(uin))
	}
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "r2", SKU: "skin-1", Price: 120}); !errors.Is(err, ErrAlreadyOwned) {
		t.Fatalf("buying an owned skin again must fail with already_owned, got %v", err)
	}
	// The shop changed a price after the client loaded it: the player must not pay a price they never saw.
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "r3", SKU: "pass-1", Price: 100}); !errors.Is(err, ErrPriceChanged) {
		t.Fatalf("a purchase at another price must fail with price_changed, got %v", err)
	}
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "r3", SKU: "pass-1", Price: 180}); err != nil {
		t.Fatal(err)
	}
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "r4", SKU: "skin-2", Price: 120}); !errors.Is(err, ErrInsufficientFunds) {
		t.Fatalf("balance 0 must not buy a 120 skin, got %v", err)
	}
	me, _ := f.Me(f.ctx, uin)
	if me.Balance != 0 || len(me.Items) != 1 || !me.Items[0].Delivered || len(me.PremiumVolumes) != 1 {
		t.Fatalf("me = %+v", me)
	}
}

func TestSeriesChargesOnceForWhatIsMissing(t *testing.T) {
	f := newFixture(t)
	uin, friend := f.login("1000001"), f.login("1000002")
	f.topUp(uin)
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "single", SKU: "skin-1", Price: 120}); err != nil {
		t.Fatal(err)
	}
	// skin-1 has not reached the game yet, and it still counts: the price of both (204) is out of date.
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "old page", SKU: "series-1", Price: 204}); !errors.Is(err, ErrPriceChanged) {
		t.Fatalf("a series at the price of items the player has must fail with price_changed, got %v", err)
	}
	rest := PurchaseRequest{RequestID: "rest", SKU: "series-1", Price: 102}
	first, err := f.Purchase(f.ctx, uin, rest)
	if err != nil || first.Price != 102 || first.Balance != 78 {
		t.Fatalf("the missing half = %+v, %v; want price 102 and balance 78", first, err)
	}
	if retry, err := f.Purchase(f.ctx, uin, rest); err != nil || retry != first || f.balance(uin) != 78 {
		t.Fatalf("retry = %+v, %v; want the first purchase and no second charge", retry, err)
	}
	f.syncAll()
	if !f.game.has(uin, 1) || !f.game.has(uin, 2) {
		t.Fatal("both skins must reach the game inventory")
	}
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "again", SKU: "series-1", Price: 102}); !errors.Is(err, ErrAlreadyOwned) {
		t.Fatalf("a complete series must be refused as already_owned, got %v", err)
	}
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "gift", SKU: "series-1", Price: 204, RecipientUIN: friend}); !errors.Is(err, ErrInvalid) {
		t.Fatalf("a series cannot be a gift, got %v", err)
	}
	// An item the game holds without this service having sold it counts as well.
	f.topUp(friend)
	f.game.inventory[friend][2] = true
	if bought, err := f.Purchase(f.ctx, friend, rest); err != nil || bought.Balance != 198 {
		t.Fatalf("the half next to a GM grant = %+v, %v; want balance 198", bought, err)
	}
}

// A friend's gift can land while the player buys the series it belongs to. Exactly one of the two may be charged for that item.
func TestSeriesAndGiftOfTheSameSkinAtOnce(t *testing.T) {
	f := newFixture(t)
	for round := range 20 {
		buyer, friend := f.login(fmt.Sprint("buyer", round)), f.login(fmt.Sprint("friend", round))
		if _, err := f.db.ExecContext(f.ctx, `UPDATE accounts SET balance = 300 WHERE uin IN ($1, $2)`, buyer, friend); err != nil {
			t.Fatal(err)
		}
		var buyErr, giftErr error
		var wg sync.WaitGroup
		wg.Add(2)
		go func() {
			defer wg.Done()
			_, buyErr = f.Purchase(f.ctx, buyer, PurchaseRequest{RequestID: "series", SKU: "series-1", Price: 204})
		}()
		go func() {
			defer wg.Done()
			_, giftErr = f.Purchase(f.ctx, friend, PurchaseRequest{RequestID: "gift", SKU: "skin-2", Price: 120, RecipientUIN: buyer})
		}()
		wg.Wait()
		switch {
		case buyErr == nil && errors.Is(giftErr, ErrAlreadyOwned) && f.balance(buyer) == 96 && f.balance(friend) == 300:
		case giftErr == nil && (errors.Is(buyErr, ErrPriceChanged) || errors.Is(buyErr, ErrAlreadyOwned)) && f.balance(buyer) == 300 && f.balance(friend) == 180:
		default:
			t.Fatalf("round %d: series %v, gift %v, balances %d and %d", round, buyErr, giftErr, f.balance(buyer), f.balance(friend))
		}
	}
}

func TestConcurrentPurchasesOfOneSkinChargeOnce(t *testing.T) {
	f := newFixture(t)
	uin := f.login("1000001")
	f.topUp(uin)
	var wg sync.WaitGroup
	results := make([]error, 8)
	for i := range results {
		wg.Add(1)
		go func() {
			defer wg.Done()
			_, results[i] = f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: fmt.Sprint("c", i), SKU: "skin-1", Price: 120})
		}()
	}
	wg.Wait()
	succeeded := 0
	for _, err := range results {
		if err == nil {
			succeeded++
		} else if !errors.Is(err, ErrAlreadyOwned) {
			t.Errorf("unexpected error: %v", err)
		}
	}
	if succeeded != 1 || f.balance(uin) != 180 {
		t.Fatalf("%d purchases succeeded, balance %d; want exactly 1 and 180", succeeded, f.balance(uin))
	}
}

// Two purchases at the same moment would both see the full balance if the payer's row were not locked; see lockAccount.
// Each request is sent twice, as by an impatient retry: both copies must get the same answer.
func TestTwoPurchasesAtOnceCannotSpendTheSameBalance(t *testing.T) {
	f := newFixture(t)
	for round := range 20 {
		uin := f.login(fmt.Sprint("buyer", round))
		if _, err := f.db.ExecContext(f.ctx, `UPDATE accounts SET balance = 120 WHERE uin = $1`, uin); err != nil {
			t.Fatal(err)
		}
		skus := []string{"skin-1", "skin-1", "skin-2", "skin-2"}
		bought, errs := make([]Purchase, len(skus)), make([]error, len(skus))
		var wg sync.WaitGroup
		for i, sku := range skus {
			wg.Add(1)
			go func() {
				defer wg.Done()
				bought[i], errs[i] = f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: sku, SKU: sku, Price: 120})
			}()
		}
		wg.Wait()
		paid := 0
		for i := 0; i < len(skus); i += 2 {
			switch {
			case errs[i] == nil && errs[i+1] == nil && bought[i] == bought[i+1]:
				paid++
			case errors.Is(errs[i], ErrInsufficientFunds) && errors.Is(errs[i+1], ErrInsufficientFunds):
			default:
				t.Fatalf("round %d: %s sent twice = %+v, %v and %+v, %v", round, skus[i], bought[i], errs[i], bought[i+1], errs[i+1])
			}
		}
		if paid != 1 || f.balance(uin) != 0 {
			t.Fatalf("round %d: %d of 2 skins paid with the 灵石 for one, balance %d", round, paid, f.balance(uin))
		}
	}
}

func TestRefundTakesBackGiftsUntilTheDebtIsCovered(t *testing.T) {
	f := newFixture(t)
	payer, friend := f.login("1000001"), f.login("1000002")
	order, err := f.CreateOrder(f.ctx, payer, "spirit-300", payment.DevName)
	if err != nil {
		t.Fatal(err)
	}
	f.pay(order, payment.Paid)
	if _, err := f.Purchase(f.ctx, payer, PurchaseRequest{RequestID: "self", SKU: "skin-1", Price: 120}); err != nil {
		t.Fatal(err)
	}
	if _, err := f.Purchase(f.ctx, payer, PurchaseRequest{RequestID: "gift", SKU: "skin-2", Price: 120, RecipientUIN: friend}); err != nil {
		t.Fatal(err)
	}
	f.syncAll()
	if !f.game.has(friend, 2) {
		t.Fatal("the gift must reach the friend's game inventory")
	}
	if me, err := f.Me(f.ctx, friend); err != nil || len(me.GiftsReceived) != 1 || me.GiftsReceived[0].FromUIN != payer ||
		me.GiftsReceived[0].FromName != "player 1000001" || me.GiftsReceived[0].ItemID != 2 || me.GiftsReceived[0].SentAt == 0 {
		t.Fatalf("the friend must see who sent what: %+v, %v", me.GiftsReceived, err)
	}
	if me, _ := f.Me(f.ctx, payer); len(me.GiftsReceived) != 0 {
		t.Fatalf("what the payer bought for themselves is no gift: %+v", me.GiftsReceived)
	}

	f.pay(order, payment.Refunded)
	f.pay(order, payment.Refunded) // a repeated refund notification changes nothing
	// 300 topped up, 240 spent, 300 refunded = -240; the gift (120) is taken back and credited = -120.
	if got := f.balance(payer); got != -120 {
		t.Fatalf("payer balance = %d after the refund, want -120", got)
	}
	if me, _ := f.Me(f.ctx, friend); len(me.GiftsReceived) != 0 {
		t.Fatalf("a gift that was taken back must leave the list: %+v", me.GiftsReceived)
	}
	f.game.online[friend] = true
	f.syncAll()
	if !f.game.has(friend, 2) {
		t.Fatal("the game refuses to remove items from an online player; the item stays until they log out")
	}
	f.game.online[friend] = false
	f.syncAll()
	if f.game.has(friend, 2) || !f.game.has(payer, 1) {
		t.Fatal("after logout the gift is removed; the payer's own skin stays")
	}
	if _, err := f.Purchase(f.ctx, payer, PurchaseRequest{RequestID: "debt", SKU: "skin-2", Price: 120}); !errors.Is(err, ErrInsufficientFunds) {
		t.Fatalf("a negative balance must block purchases, got %v", err)
	}
}

func TestGiftLimitPerWeek(t *testing.T) {
	f := newFixture(t)
	payer, friend := f.login("1000001"), f.login("1000002")
	if _, err := f.db.ExecContext(f.ctx, `UPDATE accounts SET balance = 100000 WHERE uin = $1`, payer); err != nil {
		t.Fatal(err)
	}
	// Five earlier gifts this week (their SKUs do not matter for the count).
	for i := range GiftWeeklyLimit {
		if _, err := f.db.ExecContext(f.ctx, `INSERT INTO purchases (uin, request_id, sku, price, recipient_uin, item_id) VALUES ($1, $2, 'old', 1, $3, $4)`,
			payer, fmt.Sprint("old", i), friend, 100+i); err != nil {
			t.Fatal(err)
		}
	}
	if _, err := f.Purchase(f.ctx, payer, PurchaseRequest{RequestID: "sixth", SKU: "skin-1", Price: 120, RecipientUIN: friend}); !errors.Is(err, ErrLimitReached) {
		t.Fatalf("the sixth gift in 7 days must be refused, got %v", err)
	}
	if _, err := f.Purchase(f.ctx, payer, PurchaseRequest{RequestID: "own", SKU: "skin-1", Price: 120}); err != nil {
		t.Fatalf("the gift limit must not block the payer's own purchases: %v", err)
	}
}

func TestPassClaimsReachedTiersOnce(t *testing.T) {
	f := newFixture(t)
	uin := f.login("1000001")
	f.game.wins[uin] = 10 // 30 points: tiers 1 and 2 of volume 1
	state, err := f.ClaimPass(f.ctx, uin, 1)
	if err != nil {
		t.Fatal(err)
	}
	volume := state.Volumes[0]
	// The free track has a reward on tier 2 only; the premium track is not owned.
	if state.Points != 30 || volume.TiersReached != 2 || len(volume.ClaimedFree) != 1 || volume.ClaimedFree[0] != 2 || volume.Claimable != 0 {
		t.Fatalf("after the first claim: %+v", state)
	}
	// Buying the premium track later unlocks its already-reached tiers at once.
	f.topUp(uin)
	if _, err := f.Purchase(f.ctx, uin, PurchaseRequest{RequestID: "premium", SKU: "pass-1", Price: 180}); err != nil {
		t.Fatal(err)
	}
	if state, _ = f.Pass(f.ctx, uin); state.Volumes[0].Claimable != 2 {
		t.Fatalf("claimable = %d after buying premium, want 2", state.Volumes[0].Claimable)
	}
	if state, err = f.ClaimPass(f.ctx, uin, 1); err != nil || state.Volumes[0].Claimable != 0 || len(state.Volumes[0].ClaimedPremium) != 2 {
		t.Fatalf("after the premium claim: %+v, %v", state, err)
	}
	if _, err := f.ClaimPass(f.ctx, uin, 1); err != nil {
		t.Fatalf("claiming with nothing due must be a no-op: %v", err)
	}
	f.syncAll()
	for _, itemID := range []uint16{11, 20, 21} {
		if !f.game.has(uin, itemID) {
			t.Errorf("pass reward %d must reach the game inventory", itemID)
		}
	}
}

// The game server refuses any item beyond 500 kinds, so a sale to a full backpack could never be delivered.
func TestAFullBackpackIsRefusedBeforeItCostsAnything(t *testing.T) {
	f := newFixture(t)
	payer, friend := f.login("1000001"), f.login("1000002")
	f.topUp(payer)
	f.game.wins[payer] = 10 // tier 2 of volume 1 is reached: its free reward is due
	for uin, held := range map[uint32]int{payer: gm.MaxItemKinds - 1, friend: gm.MaxItemKinds} {
		for i := range held {
			f.game.inventory[uin][uint16(10000+i)] = true
		}
	}
	if _, err := f.Purchase(f.ctx, payer, PurchaseRequest{RequestID: "gift", SKU: "skin-1", Price: 120, RecipientUIN: friend}); !errors.Is(err, ErrInventoryFull) {
		t.Fatalf("a gift to a full backpack must be refused as inventory_full, got %v", err)
	}
	if got := f.balance(payer); got != 300 {
		t.Fatalf("balance = %d after a refused gift, want 300", got)
	}
	if _, err := f.Purchase(f.ctx, payer, PurchaseRequest{RequestID: "last slot", SKU: "skin-1", Price: 120}); err != nil {
		t.Fatalf("the last free slot must still be sold: %v", err)
	}
	f.syncAll()
	if _, err := f.ClaimPass(f.ctx, payer, 1); !errors.Is(err, ErrInventoryFull) {
		t.Fatalf("claiming into a full backpack must be refused as inventory_full, got %v", err)
	}
	if state, err := f.Pass(f.ctx, payer); err != nil || state.Volumes[0].Claimable != 1 {
		t.Fatalf("a refused claim must leave the reward claimable: %+v, %v", state, err)
	}
}

func TestAdTryOnsStopAtTheWeeklyLimit(t *testing.T) {
	f := newFixture(t)
	uin := f.login("1000001")
	first, err := f.RewardAd(f.ctx, uin, "ad0", 1)
	if err != nil {
		t.Fatal(err)
	}
	if again, err := f.RewardAd(f.ctx, uin, "ad0", 1); err != nil || again.ExpiresAt != first.ExpiresAt {
		t.Fatalf("a retried ad report must return the same try-on: %+v, %v", again, err)
	}
	for i := 1; i < AdWeeklyLimit; i++ {
		if _, err := f.RewardAd(f.ctx, uin, fmt.Sprint("ad", i), 1); err != nil {
			t.Fatal(err)
		}
	}
	if _, err := f.RewardAd(f.ctx, uin, "one-too-many", 1); !errors.Is(err, ErrLimitReached) {
		t.Fatalf("the 15th video in 7 days must be refused, got %v", err)
	}
	if _, err := f.RewardAd(f.ctx, uin, "prop", 20003); !errors.Is(err, ErrInvalid) {
		t.Fatalf("only shop cosmetics can be tried on, got %v", err)
	}
}

func TestNewPlayerGetsAManagedGameAccount(t *testing.T) {
	f := newFixture(t)
	first, err := f.Login(f.ctx, "dev", "someone-new")
	if err != nil || first.UIN < 2000000 || len(first.GamePassword) != 16 {
		t.Fatalf("first sign-in = %+v, %v; want a new UIN and a game password", first, err)
	}
	second, err := f.Login(f.ctx, "dev", "someone-new")
	if err != nil || second.UIN != first.UIN || second.GamePassword == first.GamePassword {
		t.Fatalf("second sign-in = %+v, %v; want the same UIN and a fresh password", second, err)
	}
	if adopted, _ := f.Login(f.ctx, "dev", "1000001"); adopted.UIN != 1000001 || adopted.GamePassword != "" {
		t.Fatalf("an existing test account keeps its own password: %+v", adopted)
	}
}

// Each purchase locks its payer and names its recipient. Under a plain FOR
// UPDATE lock two players gifting each other would each wait for the other's
// row; see lockAccount.
func TestPlayersGiftingEachOtherAtOnceDoNotDeadlock(t *testing.T) {
	f := newFixture(t)
	for round := range 20 {
		a, b := f.login(fmt.Sprint("a", round)), f.login(fmt.Sprint("b", round))
		if _, err := f.db.ExecContext(f.ctx, `UPDATE accounts SET balance = 120 WHERE uin IN ($1, $2)`, a, b); err != nil {
			t.Fatal(err)
		}
		gifts := []PurchaseRequest{{RequestID: "gift", SKU: "skin-1", Price: 120, RecipientUIN: b}, {RequestID: "gift", SKU: "skin-2", Price: 120, RecipientUIN: a}}
		payers := []uint32{a, b}
		errs := make([]error, len(gifts))
		var wg sync.WaitGroup
		for i := range gifts {
			wg.Add(1)
			go func() {
				defer wg.Done()
				_, errs[i] = f.Purchase(f.ctx, payers[i], gifts[i])
			}()
		}
		wg.Wait()
		if errs[0] != nil || errs[1] != nil {
			t.Fatalf("round %d: gifts crossing each other must both succeed, got %v and %v", round, errs[0], errs[1])
		}
	}
}

func TestOrderNeedsAnAccountThatHasSignedIn(t *testing.T) {
	f := newFixture(t)
	// A token can outlive its account when the database is wiped: that must be a clean not_found, not a server error.
	if _, err := f.CreateOrder(f.ctx, 4242, "spirit-300", payment.DevName); !errors.Is(err, ErrNotFound) {
		t.Fatalf("an order for an account this service has never seen must be refused as not_found, got %v", err)
	}
}

func TestDevSignInNeverTakesOverAnotherSignInsAccount(t *testing.T) {
	f := newFixture(t)
	// "01000001" is not how the test account's UIN is written, so it is a new player, not account 1000001.
	padded, err := f.Login(f.ctx, "dev", "01000001")
	if err != nil || padded.UIN < 2000000 || padded.GamePassword == "" {
		t.Fatalf("a padded number = %+v, %v; want a new managed account", padded, err)
	}
	owner, err := f.Login(f.ctx, "dev", "someone-new")
	if err != nil {
		t.Fatal(err)
	}
	// The UIN of an account this service made for someone else is not a way in.
	if _, err := f.Login(f.ctx, "dev", strconv.FormatUint(uint64(owner.UIN), 10)); !errors.Is(err, ErrConflict) {
		t.Fatalf("signing in with another sign-in's UIN must be refused as conflict, got %v", err)
	}
	if again, err := f.Login(f.ctx, "dev", "someone-new"); err != nil || again.UIN != owner.UIN || again.GamePassword == "" {
		t.Fatalf("the owner's sign-in must be untouched: %+v, %v", again, err)
	}
}

func TestAccountFirstSeenAsAGiftRecipientIsStillManaged(t *testing.T) {
	f := newFixture(t)
	// A gift can create the recipient's row before their first sign-in finishes. 2000000 is the first UIN the service hands out.
	if _, err := f.db.ExecContext(f.ctx, `INSERT INTO accounts (uin, managed_password) VALUES (2000000, false)`); err != nil {
		t.Fatal(err)
	}
	session, err := f.Login(f.ctx, "dev", "newcomer")
	if err != nil || session.UIN != 2000000 || session.GamePassword == "" {
		t.Fatalf("first sign-in = %+v, %v; want UIN 2000000 with a managed game password", session, err)
	}
}
