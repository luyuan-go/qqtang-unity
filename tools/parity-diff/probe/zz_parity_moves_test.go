package probe

// Differential dump for tools/run-parity-diff.ps1 (see tools/parity-diff/battleengine/zz_parity_dump_test.go).
// The script drops this file into a temp copy of server/internal/server/probe; it is never placed in the
// repository's read-only server/. It writes the PLAYER_MOVE samples that the server's native-style producer
// (FUN_005f3695 model) emits for random walks, so the client's own producer can be compared packet by packet.

import (
	"bufio"
	"fmt"
	"math/rand"
	"os"
	"strconv"
	"testing"

	"qqtang/internal/game/battleengine"
)

// V header, then per step "t <dir> <place> <n> [sequence time currentX currentY cornerX cornerY endX endY walk speed]*n".
// n = -1 on the step the player is hit (that checkpoint comes from another server path and is not compared).
func TestZZDumpMoveSamples(t *testing.T) {
	// Same settings as the battleengine dump: PARITY_SEED picks the inputs, PARITY_SCALE multiplies the number of walks.
	seedText := os.Getenv("PARITY_SEED")
	if seedText == "" {
		t.Skip("PARITY_SEED is not set (run tools/run-parity-diff.ps1)")
	}
	seed, err := strconv.ParseInt(seedText, 10, 64)
	if err != nil {
		t.Fatalf("PARITY_SEED=%q is not a whole number", seedText)
	}
	walks := 600
	if text := os.Getenv("PARITY_SCALE"); text != "" {
		scale, err := strconv.Atoi(text)
		if err != nil || scale < 1 {
			t.Fatalf("PARITY_SCALE=%q is not a whole number of at least 1", text)
		}
		walks *= scale
	}
	w := bufio.NewWriterSize(os.Stdout, 1<<20)
	t.Cleanup(func() {
		if err := w.Flush(); err != nil {
			t.Error(err)
		}
	})
	rng := rand.New(rand.NewSource(seed))
	var table [battleengine.MaxNativeSpeedRate + 1]uint16
	for rate := range table {
		table[rate], _ = battleengine.NativeSpeedPixelsPerSecond(byte(rate))
	}
	letters := map[battleengine.Direction]byte{battleengine.DirectionNone: 'N', battleengine.DirectionUp: 'U', battleengine.DirectionRight: 'R',
		battleengine.DirectionDown: 'D', battleengine.DirectionLeft: 'L'}
	dirs := []battleengine.Direction{battleengine.DirectionUp, battleengine.DirectionRight, battleengine.DirectionDown, battleengine.DirectionLeft}
	samples, steps, aligned := 0, 0, 0
	for n := 0; n < walks; {
		width, height := 5+rng.Intn(5), 5+rng.Intn(5)
		grid := battleengine.Grid{Width: uint16(width), Height: uint16(height), Cells: make([]battleengine.Tile, width*height)}
		var open []battleengine.Cell
		line := fmt.Sprintf("G %d %d", width, height)
		for index := range grid.Cells {
			p := rng.Float64()
			switch {
			case p < 0.68:
				grid.Cells[index] = battleengine.Tile{Kind: battleengine.CellOpen, FlamePassable: true}
				open = append(open, battleengine.Cell{Row: int16(index / width), Col: int16(index % width)})
				line += " o"
			case p < 0.86 || n%2 == 0:
				grid.Cells[index] = battleengine.Tile{Kind: battleengine.CellSolid}
				line += " s"
			default:
				grid.Cells[index] = battleengine.Tile{Kind: battleengine.CellBreakable, Durability: 1, MapElementOccupied: true}
				line += " b"
			}
		}
		if len(open) < 2 {
			continue
		}
		start, parked := open[rng.Intn(len(open))], open[rng.Intn(len(open))]
		if parked == start {
			continue
		}
		n++
		tick := []uint32{20, 25, 50}[rng.Intn(3)]
		rate, capacity, power := byte(1+rng.Intn(10)), byte(1+rng.Intn(4)), byte(1+rng.Intn(4))
		engine, err := battleengine.New(battleengine.Config{Grid: grid, Rules: battleengine.Rules{
			TickMS: tick, StartClockMS: battleengine.NativeRoundStartClockMS, RoundDurationMS: battleengine.StandardRoundTimeMS,
			BombFuseMS: battleengine.NativeBombFuseMS, FlameDurationMS: battleengine.NativeFlameDurationMS,
			ActorHalfSizePixels: battleengine.NativeActorHalfSizePixels, SpeedPixelsPerSecondByRate: table,
		}, Participants: []battleengine.Participant{
			{PlayerID: 1, TeamID: 1, Spawn: start, SpeedRate: rate, MaxSpeedRate: battleengine.MaxNativeSpeedRate, BombCapacity: capacity, MaxBombCapacity: 8, BombPower: power, MaxBombPower: 8},
			{PlayerID: 2, TeamID: 2, Spawn: parked, SpeedRate: 1, MaxSpeedRate: battleengine.MaxNativeSpeedRate, BombCapacity: 1, BombPower: 1},
		}})
		if err != nil {
			t.Fatalf("engine: %v", err)
		}
		fmt.Fprintln(w, line)
		fmt.Fprintf(w, "V %d %d %d %d %d %d %d %d\n", tick, rate, capacity, power, start.Row, start.Col, parked.Row, parked.Col)
		var projection liveCompetitiveAIMovementProjection
		direction := dirs[rng.Intn(4)]
		for step, total := 0, 150+rng.Intn(250); step < total; step++ {
			if rng.Float64() < 0.07 {
				direction = dirs[rng.Intn(4)]
			} else if rng.Float64() < 0.03 {
				direction = battleengine.DirectionNone
			}
			place := rng.Float64() < 0.04
			placed := 0
			if place {
				placed = 1
			}
			before := engine.Clone()
			// Frame-start state as the native producer sees it (see zz_parity_export.go). "X" marks such a step so
			// that the harness can count how often this alignment mattered.
			if before.ParityExpirePassStates() {
				fmt.Fprintln(w, "X")
				aligned++
			}
			action := battleengine.Action{PlayerID: 1, Move: direction, PlaceBomb: place}
			if _, err := engine.Step([]battleengine.Action{action}); err != nil {
				t.Fatalf("step: %v", err)
			}
			one, _ := actorByID(engine.Actors(), 1)
			two, _ := actorByID(engine.Actors(), 2)
			if one.State != battleengine.ActorActive || two.State != battleengine.ActorActive {
				// The hit checkpoint comes from a different server path (competitiveAIHitMovementSample); -1 = not compared.
				fmt.Fprintf(w, "t %c %d -1\n", letters[direction], placed)
				break
			}
			next, moves, err := competitiveAIMovementFrameSamples(before, engine, 1, action, projection, false)
			if err != nil {
				t.Fatalf("samples: %v", err)
			}
			projection = next
			fmt.Fprintf(w, "t %c %d %d", letters[direction], placed, len(moves))
			for _, m := range moves {
				fmt.Fprintf(w, " %d %d %d %d %d %d %d %d %d %d", m.Sequence, m.TimeStamp, m.CurrentPosX, m.CurrentPosY, m.CornerPosX, m.CornerPosY,
					m.EndPosX, m.EndPosY, m.WalkAndDirection, m.Speed)
			}
			fmt.Fprintln(w)
			samples += len(moves)
			steps++
		}
		fmt.Fprintln(w, "E")
	}
	t.Logf("dumped %d samples over %d steps (%d steps with the pass-expiry alignment)", samples, steps, aligned)
}
