// Package pass computes the never-expiring travel pass (游历手记) from a
// player's server-settled match record.
//
// It is pure arithmetic. Progress is derived on every read from the game
// server's own win/loss/draw counters, so there is no second progress counter
// that could drift from the game's record or be inflated by a client.
package pass

const (
	WinPoints       = 3 // a settled win
	OtherPoints     = 2 // a settled loss or draw: losing still moves the pass forward
	PointsPerTier   = 12
	TiersPerVolume  = 10
	PointsPerVolume = PointsPerTier * TiersPerVolume
)

// Record is a player's settled match counts, competitive and adventure added together.
type Record struct {
	Wins, Losses, Draws uint64
}

// Points converts settled matches into pass points.
func Points(r Record) int64 {
	return int64(WinPoints*r.Wins + OtherPoints*(r.Losses+r.Draws))
}

// Progress is how many points have flowed into a volume (numbered from 1).
//
// Volumes fill strictly in order: volume n receives points only after volume
// n-1 holds PointsPerVolume, so only one volume takes progress at a time.
// Points earned past the last released volume are banked and fill the next
// volume when it is released: nothing a player earns is ever lost.
func Progress(points int64, volume int) int64 {
	p := points - int64(volume-1)*PointsPerVolume
	return min(max(p, 0), PointsPerVolume)
}

// TiersReached is how many tiers (0..TiersPerVolume) a volume has unlocked.
func TiersReached(points int64, volume int) int {
	return int(Progress(points, volume) / PointsPerTier)
}
