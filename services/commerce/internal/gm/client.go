// Package gm is the commerce service's client for the game server's GM HTTP API.
//
// It is the only way the commerce service touches game data. The game server
// (server/, read-only for this project) stays the single owner of accounts and
// inventories; every write it accepts goes through its own per-account lock
// and re-reads the account first, so a grant made here cannot be overwritten
// by an online session's older in-memory copy.
package gm

import (
	"bytes"
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"net/url"
	"strings"
)

var (
	ErrNotFound     = errors.New("game account not found")
	ErrExists       = errors.New("game account already exists")
	ErrPlayerOnline = errors.New("player is online; the game server only removes items from offline accounts")
)

type Client struct {
	BaseURL  string // for example http://127.0.0.1:18100
	Username string // GM basic-auth account; empty when the game server runs without GM credentials
	Password string
	HTTP     *http.Client
}

// Account is the part of the GM account view the commerce service reads.
type Account struct {
	UIN     uint32 `json:"uin"`
	Profile struct {
		Nickname  string `json:"nickname"`
		Inventory []struct {
			ID       uint16 `json:"id"`
			Quantity uint32 `json:"quantity"`
		} `json:"inventory"`
		GameInfo struct {
			Wins      uint32 `json:"wins"`
			Losses    uint32 `json:"losses"`
			Draws     uint32 `json:"draws"`
			ExtWins   uint32 `json:"extended_wins"`
			ExtLosses uint32 `json:"extended_losses"`
			ExtDraws  uint32 `json:"extended_draws"`
		} `json:"game_info"`
	} `json:"profile"`
}

// Owns reports whether the account holds at least one of an item.
func (account Account) Owns(itemID uint16) bool {
	for _, item := range account.Profile.Inventory {
		if item.ID == itemID && item.Quantity > 0 {
			return true
		}
	}
	return false
}

// MaxItemKinds is how many different items one account can hold (the game server's game.MaxItemInfoCount).
const MaxItemKinds = 500

// HasRoomFor reports whether the account can hold these items on top of what it
// already has. The game server refuses any grant that would pass MaxItemKinds, so
// an item sold without this check could be paid for and never arrive.
func (account Account) HasRoomFor(itemIDs ...uint16) bool {
	kinds := 0
	for _, item := range account.Profile.Inventory {
		if item.Quantity > 0 {
			kinds++
		}
	}
	for _, itemID := range itemIDs {
		if !account.Owns(itemID) {
			kinds++
		}
	}
	return kinds <= MaxItemKinds
}

// Item is the part of the GM item catalog the commerce service checks its own catalog against.
type Item struct {
	ID        uint32 `json:"id"`
	Name      string `json:"name"`
	Equipment bool   `json:"equipment"`
	Slot      string `json:"slot"`
}

func (c *Client) Account(ctx context.Context, uin uint32) (Account, error) {
	var account Account
	err := c.do(ctx, http.MethodGet, fmt.Sprintf("/gm/api/accounts/%d", uin), nil, &account)
	return account, err
}

// GrantItem sets the item's quantity to 1. The GM call sets rather than adds,
// so repeating it is harmless; the commerce service only sells non-stackable cosmetics.
func (c *Client) GrantItem(ctx context.Context, uin uint32, itemID uint16) error {
	return c.do(ctx, http.MethodPut, fmt.Sprintf("/gm/api/accounts/%d/inventory/%d", uin, itemID), map[string]any{"quantity": 1}, nil)
}

// RevokeItem removes the item. The game server answers 409 while the player is online.
func (c *Client) RevokeItem(ctx context.Context, uin uint32, itemID uint16) error {
	err := c.do(ctx, http.MethodDelete, fmt.Sprintf("/gm/api/accounts/%d/inventory/%d", uin, itemID), nil, nil)
	if isStatus(err, http.StatusConflict) {
		return ErrPlayerOnline
	}
	return err
}

func (c *Client) CreateAccount(ctx context.Context, uin uint32, nickname, password string) error {
	err := c.do(ctx, http.MethodPost, "/gm/api/accounts", map[string]any{"uin": uin, "nickname": nickname, "gender": 0, "password": password}, nil)
	if isStatus(err, http.StatusConflict) {
		return ErrExists
	}
	return err
}

func (c *Client) SetPassword(ctx context.Context, uin uint32, password string) error {
	return c.do(ctx, http.MethodPut, fmt.Sprintf("/gm/api/accounts/%d/password", uin), map[string]any{"password": password}, nil)
}

// Items pages through the whole GM item catalog.
func (c *Client) Items(ctx context.Context) ([]Item, error) {
	var all []Item
	for {
		var page struct {
			Items []Item `json:"items"`
			Total int    `json:"total"`
		}
		query := url.Values{"limit": {"100"}, "offset": {fmt.Sprint(len(all))}}
		if err := c.do(ctx, http.MethodGet, "/gm/api/items?"+query.Encode(), nil, &page); err != nil {
			return nil, err
		}
		all = append(all, page.Items...)
		if len(page.Items) == 0 || len(all) >= page.Total {
			return all, nil
		}
	}
}

type statusError struct {
	code    int
	message string
}

func (e *statusError) Error() string {
	return fmt.Sprintf("game GM API answered %d: %s", e.code, e.message)
}

func isStatus(err error, code int) bool {
	var status *statusError
	return errors.As(err, &status) && status.code == code
}

func (c *Client) do(ctx context.Context, method, path string, body, out any) error {
	var reader io.Reader
	if body != nil {
		encoded, err := json.Marshal(body)
		if err != nil {
			return err
		}
		reader = bytes.NewReader(encoded)
	}
	request, err := http.NewRequestWithContext(ctx, method, strings.TrimRight(c.BaseURL, "/")+path, reader)
	if err != nil {
		return err
	}
	if body != nil {
		request.Header.Set("Content-Type", "application/json")
	}
	if c.Username != "" {
		request.SetBasicAuth(c.Username, c.Password)
	}
	response, err := c.HTTP.Do(request)
	if err != nil {
		return fmt.Errorf("game GM API %s %s: %w", method, path, err)
	}
	defer response.Body.Close()
	data, err := io.ReadAll(io.LimitReader(response.Body, 8<<20))
	if err != nil {
		return fmt.Errorf("read game GM API %s %s: %w", method, path, err)
	}
	switch {
	case response.StatusCode == http.StatusNotFound && method == http.MethodGet:
		return ErrNotFound
	case response.StatusCode < 200 || response.StatusCode > 299:
		return &statusError{code: response.StatusCode, message: strings.TrimSpace(string(data))}
	case out != nil:
		return json.Unmarshal(data, out)
	}
	return nil
}
