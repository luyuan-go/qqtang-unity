package commerce

import (
	"context"
	"database/sql"
	"fmt"

	"qqtang/commerce/internal/gm"
	"qqtang/commerce/internal/pass"
)

// PassState is the player's travel pass across all released volumes.
type PassState struct {
	Points  int64         `json:"points"`
	Volumes []VolumeState `json:"volumes"`
}

type VolumeState struct {
	Volume         int   `json:"volume"`
	Progress       int64 `json:"progress"` // 0..120
	TiersReached   int   `json:"tiers_reached"`
	Premium        bool  `json:"premium"`
	ClaimedFree    []int `json:"claimed_free"`
	ClaimedPremium []int `json:"claimed_premium"`
	// Claimable counts rewards that can be claimed right now. The client
	// shows its red dot only when this is above zero.
	Claimable int `json:"claimable"`
}

type claimKey struct {
	volume, tier int
	track        string
}

type reward struct {
	tier   int
	track  string
	itemID uint16
}

// Pass reads progress from the game's settled match record, never from the client.
func (s *Service) Pass(ctx context.Context, uin uint32) (PassState, error) {
	account, err := s.matchRecord(ctx, uin)
	if err != nil {
		return PassState{}, err
	}
	points := passPoints(account)
	state := PassState{Points: points, Volumes: []VolumeState{}}
	err = s.inSnapshot(ctx, func(tx *sql.Tx) error {
		premium, claimed, err := loadPassOwnership(ctx, tx, uin)
		if err != nil {
			return err
		}
		for _, volume := range s.catalog.PassVolumes {
			reached := pass.TiersReached(points, volume.Volume)
			view := VolumeState{
				Volume: volume.Volume, Progress: pass.Progress(points, volume.Volume), TiersReached: reached,
				Premium: premium[volume.Volume], ClaimedFree: []int{}, ClaimedPremium: []int{},
				Claimable: len(rewardsDue(volume, reached, premium[volume.Volume], claimed)),
			}
			for tier := 1; tier <= pass.TiersPerVolume; tier++ {
				if claimed[claimKey{volume.Volume, tier, "free"}] {
					view.ClaimedFree = append(view.ClaimedFree, tier)
				}
				if claimed[claimKey{volume.Volume, tier, "premium"}] {
					view.ClaimedPremium = append(view.ClaimedPremium, tier)
				}
			}
			state.Volumes = append(state.Volumes, view)
		}
		return nil
	})
	return state, err
}

// ClaimPass claims every reward the player has reached in a volume, on both
// tracks at once ("买后一键全领"), and returns the updated pass.
func (s *Service) ClaimPass(ctx context.Context, uin uint32, volumeNumber int) (PassState, error) {
	volume, ok := s.catalog.Volume(volumeNumber)
	if !ok {
		return PassState{}, fail(ErrNotFound, "no pass volume %d", volumeNumber)
	}
	account, err := s.matchRecord(ctx, uin)
	if err != nil {
		return PassState{}, err
	}
	reached := pass.TiersReached(passPoints(account), volumeNumber)
	err = s.inTx(ctx, func(tx *sql.Tx) error {
		if _, err := lockAccount(ctx, tx, uin); err != nil {
			return err
		}
		premium, claimed, err := loadPassOwnership(ctx, tx, uin)
		if err != nil {
			return err
		}
		due := rewardsDue(volume, reached, premium[volumeNumber], claimed)
		items := make([]uint16, len(due))
		for i, r := range due {
			items[i] = r.itemID
		}
		if !account.HasRoomFor(items...) {
			// Nothing is claimed, and nothing is lost: rewards never expire.
			return fail(ErrInventoryFull, "player %d has no room for %d rewards (at most %d kinds of item)", uin, len(due), gm.MaxItemKinds)
		}
		for _, r := range due {
			if _, err := tx.ExecContext(ctx, `INSERT INTO pass_claims (uin, volume, tier, track, item_id) VALUES ($1, $2, $3, $4, $5)`,
				uin, volumeNumber, r.tier, r.track, r.itemID); err != nil {
				return err
			}
			// If the player already has the item (a GM grant, say), the claim is still recorded and nothing is doubled.
			if _, err := grantEntitlement(ctx, tx, uin, r.itemID, fmt.Sprintf("pass:%d:%d:%s", volumeNumber, r.tier, r.track)); err != nil {
				return err
			}
		}
		return nil
	})
	if err != nil {
		return PassState{}, err
	}
	return s.Pass(ctx, uin)
}

func (s *Service) matchRecord(ctx context.Context, uin uint32) (gm.Account, error) {
	account, err := s.game.Account(ctx, uin)
	if err != nil {
		return gm.Account{}, fmt.Errorf("read match record of %d: %w", uin, err)
	}
	return account, nil
}

// passPoints converts the game's settled record (competitive plus adventure) into pass points.
func passPoints(account gm.Account) int64 {
	info := account.Profile.GameInfo
	return pass.Points(pass.Record{
		Wins:   uint64(info.Wins) + uint64(info.ExtWins),
		Losses: uint64(info.Losses) + uint64(info.ExtLosses),
		Draws:  uint64(info.Draws) + uint64(info.ExtDraws),
	})
}

// rewardsDue lists rewards the player has reached in a volume and not claimed yet.
func rewardsDue(volume PassVolume, tiersReached int, premium bool, claimed map[claimKey]bool) []reward {
	var due []reward
	for tier := 1; tier <= tiersReached; tier++ {
		if item := volume.Free[tier-1]; item != 0 && !claimed[claimKey{volume.Volume, tier, "free"}] {
			due = append(due, reward{tier, "free", item})
		}
		if item := volume.Premium[tier-1]; premium && item != 0 && !claimed[claimKey{volume.Volume, tier, "premium"}] {
			due = append(due, reward{tier, "premium", item})
		}
	}
	return due
}

func loadPassOwnership(ctx context.Context, tx *sql.Tx, uin uint32) (map[int]bool, map[claimKey]bool, error) {
	volumes, err := premiumVolumes(ctx, tx, uin)
	if err != nil {
		return nil, nil, err
	}
	premium := make(map[int]bool, len(volumes))
	for _, volume := range volumes {
		premium[volume] = true
	}
	rows, err := tx.QueryContext(ctx, `SELECT volume, tier, track FROM pass_claims WHERE uin = $1`, uin)
	if err != nil {
		return nil, nil, err
	}
	claimed := make(map[claimKey]bool)
	for rows.Next() {
		var key claimKey
		if err := rows.Scan(&key.volume, &key.tier, &key.track); err != nil {
			rows.Close()
			return nil, nil, err
		}
		claimed[key] = true
	}
	return premium, claimed, closeRows(rows)
}
