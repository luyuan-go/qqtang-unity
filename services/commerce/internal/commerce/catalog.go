package commerce

import (
	"bytes"
	"encoding/json"
	"fmt"
	"os"
	"slices"

	"qqtang/commerce/internal/gm"
	"qqtang/commerce/internal/pass"
)

// Catalog is everything the service sells. It is a reviewed JSON file that
// every replica loads at startup. Each purchase row copies its price, so
// editing the file never rewrites what players already paid.
type Catalog struct {
	Items       []ItemSKU    `json:"items"`
	Series      []SeriesSKU  `json:"series"`
	TopUps      []TopUp      `json:"topups"`
	PassVolumes []PassVolume `json:"pass_volumes"`

	skus      map[string]SKU
	topUps    map[string]TopUp
	shopItems map[uint16]bool
}

// ItemSKU sells one cosmetic for 灵石.
type ItemSKU struct {
	SKU    string `json:"sku"`
	ItemID uint16 `json:"item_id"`
	Price  int64  `json:"price"`
}

// SeriesSKU sells whatever of a series the player does not have yet, together
// at SeriesPercent of the shelf prices. Its cosmetics are on the shelf one by one as well.
type SeriesSKU struct {
	SKU     string   `json:"sku"`
	Name    string   `json:"name"`
	ItemIDs []uint16 `json:"item_ids"`
}

// TopUp is a real-money product that credits 灵石 (1 灵石 = ¥0.1).
type TopUp struct {
	ProductID   string `json:"product_id"`
	AmountCents int64  `json:"amount_cents"`
	Spirit      int64  `json:"spirit"`
}

// PassVolume is one volume of the travel pass. Free and Premium hold one
// reward item per tier; 0 means that track has no reward on that tier.
type PassVolume struct {
	Volume  int      `json:"volume"`
	SKU     string   `json:"sku"`   // buys the premium track
	Price   int64    `json:"price"` // 灵石
	Free    []uint16 `json:"free"`
	Premium []uint16 `json:"premium"`
}

// SKU is one thing a player can buy with 灵石: a cosmetic, the rest of a series, or a volume's premium track.
type SKU struct {
	ID         string
	Price      int64 // 0 for a series: it depends on what the player still lacks
	ItemID     uint16
	PassVolume int
	Series     []ItemSKU
}

// offer returns the cosmetics the SKU gives a player who may have some of them
// already, and the price. The client shows the price of a series by the same
// sum (CommerceCatalog.MissingOf); if the two ever differ, the purchase is refused.
func (sku SKU) offer(has func(itemID uint16) bool) (items []uint16, price int64) {
	if sku.Series == nil {
		if sku.ItemID != 0 && !has(sku.ItemID) {
			items = []uint16{sku.ItemID}
		}
		return items, sku.Price
	}
	for _, item := range sku.Series {
		if !has(item.ItemID) {
			items = append(items, item.ItemID)
			price += item.Price
		}
	}
	return items, (price*SeriesPercent + 99) / 100
}

// Avatar frames are honours for rank and seasons. Selling them would make the honour worthless.
var slotsNotForSale = map[string]bool{"frame": true}

func LoadCatalog(path string) (*Catalog, error) {
	data, err := os.ReadFile(path)
	if err != nil {
		return nil, fmt.Errorf("read catalog: %w", err)
	}
	var catalog Catalog
	decoder := json.NewDecoder(bytes.NewReader(data))
	decoder.DisallowUnknownFields()
	if err := decoder.Decode(&catalog); err != nil {
		return nil, fmt.Errorf("decode catalog %s: %w", path, err)
	}
	return &catalog, nil
}

// Validate checks the catalog against itself and against the game's item
// catalog, and builds the lookups. Every item sold or awarded must be game
// equipment in a slot other than frame: roles, battle props, points boosters
// and pets are not equipment, so they cannot reach the shop at all. Each
// cosmetic has exactly one source (one SKU or one pass reward), which keeps
// "already owned" unambiguous.
func (c *Catalog) Validate(gameItems []gm.Item) error {
	slots := make(map[uint16]string)
	for _, item := range gameItems {
		if item.Equipment && item.ID <= 0xFFFF {
			slots[uint16(item.ID)] = item.Slot
		}
	}
	c.skus, c.topUps, c.shopItems = map[string]SKU{}, map[string]TopUp{}, map[uint16]bool{}
	sources := make(map[uint16]string)
	addItem := func(itemID uint16, source string) error {
		slot, cosmetic := slots[itemID]
		switch {
		case !cosmetic:
			return fmt.Errorf("%s: item %d is not a cosmetic; only cosmetics may be sold or awarded", source, itemID)
		case slotsNotForSale[slot]:
			return fmt.Errorf("%s: item %d is in slot %s, which is never sold", source, itemID, slot)
		case sources[itemID] != "":
			return fmt.Errorf("%s: item %d is already offered by %s", source, itemID, sources[itemID])
		}
		sources[itemID] = source
		return nil
	}
	addSKU := func(sku SKU) error {
		if sku.ID == "" || sku.Price <= 0 && sku.Series == nil {
			return fmt.Errorf("sku %q needs an id and a positive price", sku.ID)
		}
		if _, duplicate := c.skus[sku.ID]; duplicate {
			return fmt.Errorf("sku %q is listed twice", sku.ID)
		}
		c.skus[sku.ID] = sku
		return nil
	}

	for _, item := range c.Items {
		if err := addItem(item.ItemID, "sku "+item.SKU); err != nil {
			return err
		}
		if err := addSKU(SKU{ID: item.SKU, Price: item.Price, ItemID: item.ItemID}); err != nil {
			return err
		}
		c.shopItems[item.ItemID] = true
	}
	for _, series := range c.Series {
		var items []ItemSKU
		for _, itemID := range series.ItemIDs {
			shelf := slices.IndexFunc(c.Items, func(item ItemSKU) bool { return item.ItemID == itemID })
			if shelf < 0 || slices.Contains(items, c.Items[shelf]) {
				return fmt.Errorf("series %q: item %d must be on the shelf, and in the series once", series.SKU, itemID)
			}
			items = append(items, c.Items[shelf])
		}
		if series.Name == "" || len(items) < 2 {
			return fmt.Errorf("series %q needs a name and at least two items", series.SKU)
		}
		if err := addSKU(SKU{ID: series.SKU, Series: items}); err != nil {
			return err
		}
	}
	for i, volume := range c.PassVolumes {
		if volume.Volume != i+1 {
			return fmt.Errorf("pass volumes must be numbered 1, 2, 3, ... in order; entry %d is volume %d", i+1, volume.Volume)
		}
		if len(volume.Free) != pass.TiersPerVolume || len(volume.Premium) != pass.TiersPerVolume {
			return fmt.Errorf("pass volume %d needs %d free and %d premium rewards", volume.Volume, pass.TiersPerVolume, pass.TiersPerVolume)
		}
		if err := addSKU(SKU{ID: volume.SKU, Price: volume.Price, PassVolume: volume.Volume}); err != nil {
			return err
		}
		for tier := range pass.TiersPerVolume {
			for _, reward := range []struct {
				track  string
				itemID uint16
			}{{"free", volume.Free[tier]}, {"premium", volume.Premium[tier]}} {
				if reward.itemID == 0 {
					continue
				}
				if err := addItem(reward.itemID, fmt.Sprintf("pass volume %d tier %d %s", volume.Volume, tier+1, reward.track)); err != nil {
					return err
				}
			}
		}
	}
	for _, topUp := range c.TopUps {
		if topUp.ProductID == "" || topUp.AmountCents <= 0 || topUp.Spirit <= 0 {
			return fmt.Errorf("top-up %q needs an id, a positive amount and positive 灵石", topUp.ProductID)
		}
		if _, duplicate := c.topUps[topUp.ProductID]; duplicate {
			return fmt.Errorf("top-up %q is listed twice", topUp.ProductID)
		}
		c.topUps[topUp.ProductID] = topUp
	}
	return nil
}

func (c *Catalog) SKU(id string) (SKU, bool) {
	sku, ok := c.skus[id]
	return sku, ok
}

func (c *Catalog) TopUp(productID string) (TopUp, bool) {
	topUp, ok := c.topUps[productID]
	return topUp, ok
}

func (c *Catalog) Volume(number int) (PassVolume, bool) {
	if number < 1 || number > len(c.PassVolumes) {
		return PassVolume{}, false
	}
	return c.PassVolumes[number-1], true
}

// Sells reports whether a cosmetic is on sale; only those can be tried on through an ad.
func (c *Catalog) Sells(itemID uint16) bool { return c.shopItems[itemID] }
