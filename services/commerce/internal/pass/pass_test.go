package pass

import "testing"

func TestPointsCountLossesAndDraws(t *testing.T) {
	if got := Points(Record{Wins: 2, Losses: 3, Draws: 1}); got != 2*3+4*2 {
		t.Fatalf("Points = %d, want 14", got)
	}
}

func TestVolumesFillInOrder(t *testing.T) {
	cases := []struct {
		points       int64
		volume       int
		progress     int64
		tiersReached int
	}{
		{0, 1, 0, 0},
		{11, 1, 11, 0},
		{12, 1, 12, 1},
		{119, 1, 119, 9},
		{120, 1, 120, 10},
		{120, 2, 0, 0}, // volume 2 starts only once volume 1 is full
		{130, 1, 120, 10},
		{130, 2, 10, 0},
		{500, 3, 120, 10}, // banked points fill a volume released later
		{500, 5, 20, 1},
	}
	for _, c := range cases {
		if got := Progress(c.points, c.volume); got != c.progress {
			t.Errorf("Progress(%d, %d) = %d, want %d", c.points, c.volume, got, c.progress)
		}
		if got := TiersReached(c.points, c.volume); got != c.tiersReached {
			t.Errorf("TiersReached(%d, %d) = %d, want %d", c.points, c.volume, got, c.tiersReached)
		}
	}
}
