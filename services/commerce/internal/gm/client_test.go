package gm

import (
	"encoding/json"
	"fmt"
	"strings"
	"testing"
)

// accountHolding decodes an account the way the GM API sends it: items 1..kinds, one of each.
func accountHolding(t *testing.T, kinds int) Account {
	t.Helper()
	items := make([]string, kinds)
	for i := range items {
		items[i] = fmt.Sprintf(`{"id":%d,"quantity":1}`, i+1)
	}
	var account Account
	if err := json.Unmarshal([]byte(`{"uin":1,"profile":{"inventory":[`+strings.Join(items, ",")+`]}}`), &account); err != nil {
		t.Fatal(err)
	}
	return account
}

func TestHasRoomForStopsAtTheGamesItemLimit(t *testing.T) {
	for _, test := range []struct {
		name  string
		held  int
		items []uint16
		want  bool
	}{
		{"last free slot", MaxItemKinds - 1, []uint16{9001}, true},
		{"one too many", MaxItemKinds - 1, []uint16{9001, 9002}, false},
		{"full", MaxItemKinds, []uint16{9001}, false},
		{"full, but the item is already held", MaxItemKinds, []uint16{1}, true},
		{"full, and nothing to add", MaxItemKinds, nil, true},
	} {
		if got := accountHolding(t, test.held).HasRoomFor(test.items...); got != test.want {
			t.Errorf("%s: HasRoomFor = %v, want %v", test.name, got, test.want)
		}
	}
}
