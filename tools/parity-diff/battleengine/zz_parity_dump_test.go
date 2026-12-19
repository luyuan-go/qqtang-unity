package battleengine

// Differential dump for tools/run-parity-diff.ps1. That script copies server/ to a temp folder and drops this
// file into the copy's internal/game/battleengine; it is never placed in the repository's read-only server/.
// The reference engine runs over seeded random inputs and writes inputs + results as text lines, and
// tools/parity-diff/harness replays the same inputs through the client's C# port, case by case.
// The line formats are described in docs/HANDOFF_CLAUDE_CODE.md ("两端对照工具").

import (
	"bufio"
	"fmt"
	"math/rand"
	"os"
	"sort"
	"strconv"
	"strings"
	"testing"
)

var parityDirLetters = map[Direction]byte{DirectionNone: 'N', DirectionUp: 'U', DirectionRight: 'R', DirectionDown: 'D', DirectionLeft: 'L'}
var parityMoveDirs = []Direction{DirectionUp, DirectionRight, DirectionDown, DirectionLeft}

// parityOpen returns the writer for the vectors and the settings of this batch. The vectors go to standard output,
// which tools/run-parity-diff.ps1 pipes straight into the harness (nothing is written to disk). PARITY_SEED picks
// the random inputs; PARITY_SCALE multiplies how many random walks and packet streams are written (1 = the quick check).
func parityOpen(t *testing.T) (*bufio.Writer, int64, int) {
	seedText := os.Getenv("PARITY_SEED")
	if seedText == "" {
		t.Skip("PARITY_SEED is not set (run tools/run-parity-diff.ps1)")
	}
	seed, err := strconv.ParseInt(seedText, 10, 64)
	if err != nil {
		t.Fatalf("PARITY_SEED=%q is not a whole number", seedText)
	}
	scale := 1
	if text := os.Getenv("PARITY_SCALE"); text != "" {
		if scale, err = strconv.Atoi(text); err != nil || scale < 1 {
			t.Fatalf("PARITY_SCALE=%q is not a whole number of at least 1", text)
		}
	}
	w := bufio.NewWriterSize(os.Stdout, 1<<20)
	t.Cleanup(func() {
		if err := w.Flush(); err != nil {
			t.Error(err)
		}
	})
	return w, seed, scale
}

func b2i(value bool) int {
	if value {
		return 1
	}
	return 0
}

func parityRules(tick uint32) Rules {
	return Rules{
		TickMS: tick, StartClockMS: NativeRoundStartClockMS, RoundDurationMS: StandardRoundTimeMS,
		BombFuseMS: NativeBombFuseMS, FlameDurationMS: NativeFlameDurationMS, ActorHalfSizePixels: NativeActorHalfSizePixels,
		SpeedPixelsPerSecondByRate: nativeSpeedPixelsPerSecondByRate,
	}
}

// parityEngine: player 1 is the controlled actor, player 2 never acts.
func parityEngine(t *testing.T, grid Grid, tick uint32, start, parked Cell, rate, capacity, power byte) *Engine {
	engine, err := New(Config{Grid: grid, Rules: parityRules(tick), Participants: []Participant{
		{PlayerID: 1, TeamID: 1, Spawn: start, SpeedRate: rate, MaxSpeedRate: MaxNativeSpeedRate, BombCapacity: capacity, MaxBombCapacity: 8, BombPower: power, MaxBombPower: 8},
		{PlayerID: 2, TeamID: 2, Spawn: parked, SpeedRate: 1, MaxSpeedRate: MaxNativeSpeedRate, BombCapacity: 1, BombPower: 1},
	}})
	if err != nil {
		t.Fatalf("parity engine: %v", err)
	}
	return engine
}

func parityRandomGrid(rng *rand.Rand, withAttr bool, breakables bool) Grid {
	width, height := 5+rng.Intn(5), 5+rng.Intn(5)
	grid := Grid{Width: uint16(width), Height: uint16(height), Cells: make([]Tile, width*height)}
	for index := range grid.Cells {
		p := rng.Float64()
		tile := Tile{Kind: CellOpen, FlamePassable: true}
		switch {
		case p < 0.62:
		case p < 0.80 || !breakables:
			tile = Tile{Kind: CellSolid}
		default:
			// Most walls break on the first hit; real maps also carry a few that take 2 or 3 (mapElem.py LifeTime).
			tile = Tile{Kind: CellBreakable, Durability: []byte{1, 1, 1, 1, 1, 1, 2, 2, 2, 3}[rng.Intn(10)], MapElementOccupied: true}
		}
		if withAttr && rng.Float64() < 0.35 {
			player := uint32(rng.Intn(16))
			flame := uint32(rng.Intn(16)) << 8
			tile = Tile{NativeGridAttr: player | flame, NativeGridAttrSet: true, MapElementOccupied: true, FlamePassable: flame != 0}
			if player == 0 {
				tile.Kind = CellSolid
			}
			if rng.Float64() < 0.3 {
				tile.NativePlayerExitAttr = uint32(rng.Intn(16))
				tile.NativePlayerExitAttrSet = true
			}
		}
		grid.Cells[index] = tile
	}
	grid.Cells[rng.Intn(len(grid.Cells))] = Tile{Kind: CellOpen, FlamePassable: true}
	return grid
}

func parityGridFromRows(rows []string) Grid {
	grid := Grid{Width: uint16(len(rows[0])), Height: uint16(len(rows))}
	for _, row := range rows {
		for _, c := range row {
			switch c {
			case 's':
				grid.Cells = append(grid.Cells, Tile{Kind: CellSolid})
			case 'b':
				grid.Cells = append(grid.Cells, Tile{Kind: CellBreakable, Durability: 1, MapElementOccupied: true})
			default:
				grid.Cells = append(grid.Cells, Tile{Kind: CellOpen, FlamePassable: true})
			}
		}
	}
	return grid
}

// G W H <cell>...: o open, s solid, b/c/d breakable with 1/2/3 hits left, optionally :gridAttrHex[:exitAttrHex] for
// native attribute cells.
func parityWriteGrid(w *bufio.Writer, grid Grid) {
	fmt.Fprintf(w, "G %d %d", grid.Width, grid.Height)
	for _, tile := range grid.Cells {
		kind := "o"
		if tile.Kind == CellSolid {
			kind = "s"
		} else if tile.Kind == CellBreakable {
			kind = string(rune('a' + tile.Durability))
		}
		switch {
		case tile.NativeGridAttrSet && tile.NativePlayerExitAttrSet:
			fmt.Fprintf(w, " %s:%x:%x", kind, tile.NativeGridAttr, tile.NativePlayerExitAttr)
		case tile.NativeGridAttrSet:
			fmt.Fprintf(w, " %s:%x", kind, tile.NativeGridAttr)
		default:
			fmt.Fprintf(w, " %s", kind)
		}
	}
	w.WriteByte('\n')
}

func parityOpenCells(grid Grid, plainOnly bool) []Cell {
	var cells []Cell
	for row := 0; row < int(grid.Height); row++ {
		for col := 0; col < int(grid.Width); col++ {
			tile := grid.Cells[row*int(grid.Width)+col]
			if tile.Kind == CellOpen && (!plainOnly || !tile.MapElementOccupied) {
				cells = append(cells, Cell{Row: int16(row), Col: int16(col)})
			}
		}
	}
	return cells
}

// ---- M: one movement update (FUN_005cfc10: collision, corner slide, cell-centre stop, bubble entry strip, pass state). ----

func parityLaneOffset(rng *rand.Rand) int32 {
	if rng.Float64() < 0.5 {
		return int32(rng.Intn(17) - 8) // around the 6 px corner tolerance
	}
	return int32(rng.Intn(40) - 20)
}

func parityPass(rng *rand.Rand, near Cell, elapsed uint32) NativePassProbeState {
	pass := NativePassProbeState{}
	if rng.Float64() < 0.5 {
		pass.CollisionValid = true
		pass.CollisionCell = Cell{Row: near.Row + int16(rng.Intn(3)-1), Col: near.Col + int16(rng.Intn(3)-1)}
		pass.CollisionStartedAt = elapsed - uint32(rng.Intn(700))
		pass.CollisionLastAt = elapsed - uint32(rng.Intn(150))
	}
	if rng.Float64() < 0.3 {
		pass.Active = true
		pass.StartedAt = elapsed - uint32(rng.Intn(300))
		pass.DurationMS = uint32(1 + rng.Intn(1000))
	}
	return pass
}

func parityPassString(pass NativePassProbeState) string {
	return fmt.Sprintf("%d %d %d %d %d %d %d %d", b2i(pass.CollisionValid), pass.CollisionCell.Row, pass.CollisionCell.Col,
		pass.CollisionStartedAt, pass.CollisionLastAt, b2i(pass.Active), pass.StartedAt, pass.DurationMS)
}

func parityDumpProbes(t *testing.T, w *bufio.Writer, rng *rand.Rand, grids int) int {
	count := 0
	for g := 0; g < grids; g++ {
		grid := parityRandomGrid(rng, g%3 == 0, true)
		parityWriteGrid(w, grid)
		open := parityOpenCells(grid, false)
		maxX, maxY := int32(grid.Width)*CellSizePixels-1, int32(grid.Height)*CellSizePixels-1
		for set := 0; set < 4; set++ {
			var bombs []Bomb
			if set > 0 {
				for n := 1 + rng.Intn(3); n > 0; n-- {
					bombs = append(bombs, Bomb{ID: uint32(len(bombs) + 1), OwnerID: 2, Cell: open[rng.Intn(len(open))], Power: 1, ExplodeAtMS: 4_000_000_000})
				}
			}
			fmt.Fprintf(w, "B %d", len(bombs))
			for _, bomb := range bombs {
				fmt.Fprintf(w, " %d %d", bomb.Cell.Row, bomb.Cell.Col)
			}
			w.WriteByte('\n')
			for k := 0; k < 40; k++ {
				cell := Cell{Row: int16(rng.Intn(int(grid.Height))), Col: int16(rng.Intn(int(grid.Width)))}
				if len(bombs) > 0 && rng.Float64() < 0.6 {
					cell = bombs[rng.Intn(len(bombs))].Cell
					cell.Row += int16(rng.Intn(3) - 1)
					cell.Col += int16(rng.Intn(3) - 1)
				}
				position := PositionAtCellCenter(cell)
				position.X = min(max(position.X+parityLaneOffset(rng), 0), maxX)
				position.Y = min(max(position.Y+parityLaneOffset(rng), 0), maxY)
				direction := parityMoveDirs[rng.Intn(4)]
				distance := 1 + rng.Intn(45) // beyond the 40 px per-update cap on purpose
				if rng.Float64() < 0.6 {
					distance = 1 + rng.Intn(13)
				}
				elapsed := uint32(3000 + rng.Intn(200000))
				pass := parityPass(rng, position.Cell(), elapsed)
				// TickMS 1000 makes SpeedPixelsPerSecond the distance of this single update.
				result, err := ResolveNativeMovementProbe(NativeMovementProbe{
					Grid: grid, Position: position, Direction: direction, TickMS: 1000, SpeedPixelsPerSecond: uint16(distance),
					ElapsedMS: elapsed, Bombs: bombs, Pass: pass,
				})
				if err != nil {
					t.Fatalf("probe failed: %v", err)
				}
				fmt.Fprintf(w, "M %d %d %c %d %d %s | %d %d %d %s\n", position.X, position.Y, parityDirLetters[direction], distance, elapsed,
					parityPassString(pass), result.Position.X, result.Position.Y, b2i(result.Moved), parityPassString(result.Pass))
				count++
			}
		}
	}
	return count
}

// ---- P: position on a PLAYER_MOVE path (Current -> Corner -> End) at a given time. ----

func parityDumpPaths(w *bufio.Writer, rng *rand.Rand, cases int) {
	for n := 0; n < cases; n++ {
		move := NativeHumanMovement{TimeMS: uint32(3000 + rng.Intn(100000)), Speed: byte(rng.Intn(11)), Moving: rng.Float64() < 0.9}
		if rng.Float64() < 0.65 {
			move.Direction = parityMoveDirs[rng.Intn(4)]
			dx, dy, _ := move.Direction.delta()
			move.Current = Position{X: int32(20 + rng.Intn(360)), Y: int32(20 + rng.Intn(360))}
			if rng.Float64() < 0.5 {
				length := int32(rng.Intn(200))
				move.End = Position{X: move.Current.X + dx*length, Y: move.Current.Y + dy*length}
			} else {
				ahead := int32(rng.Intn(80) - 15) // negative: a heartbeat that is already beyond the corner
				shift := int32(rng.Intn(41) - 20)
				after := int32(rng.Intn(160))
				move.Corner = Position{X: move.Current.X + dx*ahead, Y: move.Current.Y + dy*ahead}
				if dx != 0 {
					move.End = Position{X: move.Corner.X + dx*after, Y: move.Corner.Y + shift}
				} else {
					move.End = Position{X: move.Corner.X + shift, Y: move.Corner.Y + dy*after}
				}
			}
		} else { // arbitrary, not necessarily axis-aligned
			move.Direction = Direction(rng.Intn(5))
			move.Current = Position{X: int32(rng.Intn(400)), Y: int32(rng.Intn(400))}
			move.End = Position{X: int32(rng.Intn(400)), Y: int32(rng.Intn(400))}
			if rng.Float64() < 0.6 {
				move.Corner = Position{X: int32(rng.Intn(400)), Y: int32(rng.Intn(400))}
			}
		}
		for _, p := range []*Position{&move.Current, &move.Corner, &move.End} {
			p.X, p.Y = max(p.X, 0), max(p.Y, 0)
		}
		at := move.TimeMS + uint32(rng.Intn(1500))
		if rng.Float64() < 0.05 {
			at = move.TimeMS - uint32(rng.Intn(50))
		}
		position := nativeHumanPathPosition(move, at)
		fmt.Fprintf(w, "P %d %d %d %d %d %d %d %c %d %d %d | %d %d\n", move.TimeMS, move.Current.X, move.Current.Y, move.Corner.X, move.Corner.Y,
			move.End.X, move.End.Y, parityDirLetters[move.Direction], move.Speed, b2i(move.Moving), at, position.X, position.Y)
	}
}

// ---- D: pixels walked in one update (speed table by rate, remainder carry, slow/slide/fast status). ----

func parityDumpDistances(t *testing.T, w *bufio.Writer, rng *rand.Rand, cases int) {
	grid := parityGridFromRows([]string{"ooo", "ooo", "ooo"})
	statuses := []MovementStatusKind{MovementStatusNone, MovementStatusSlow, MovementStatusForcedSlide, MovementStatusFast}
	for n := 0; n < cases; n++ {
		rate := byte(1 + rng.Intn(10))
		engine := parityEngine(t, grid, 20, Cell{Row: 1, Col: 1}, Cell{Row: 0, Col: 0}, rate, 1, 1)
		actor := &engine.actors[0]
		status := statuses[0]
		if rng.Float64() < 0.3 {
			status = statuses[rng.Intn(4)]
		}
		actor.MovementStatus = status
		remainder := uint32(rng.Intn(1000))
		actor.moveRemainder = remainder
		elapsed := uint32(1 + rng.Intn(300))
		distance := engine.consumeNativeMovementDistance(actor, DirectionRight, elapsed)
		fmt.Fprintf(w, "D %d %d %d %d | %d %d\n", rate, status, elapsed, remainder, distance, actor.moveRemainder)
	}
}

// ---- S: whole engine steps. T <dir> <place> <snapshot> per step, E ends the walk. ----

// Snapshot: "x,y,state;" per actor, then b.<cell>..., f.<cell>..., g<kind per cell> (cell = row*width+col; kind as in G).
func paritySnapshot(engine *Engine) string {
	var b strings.Builder
	for index := range engine.actors {
		actor := &engine.actors[index]
		fmt.Fprintf(&b, "%d,%d,%d;", actor.Position.X, actor.Position.Y, actor.State)
	}
	cells := make([]int, 0, len(engine.bombs))
	for _, bomb := range engine.bombs {
		cells = append(cells, int(bomb.Cell.Row)*int(engine.grid.Width)+int(bomb.Cell.Col))
	}
	sort.Ints(cells)
	b.WriteString("b")
	for _, cell := range cells {
		fmt.Fprintf(&b, ".%d", cell)
	}
	cells = cells[:0]
	for _, flame := range engine.flames {
		cells = append(cells, int(flame.Cell.Row)*int(engine.grid.Width)+int(flame.Cell.Col))
	}
	sort.Ints(cells)
	b.WriteString(";f")
	for _, cell := range cells {
		fmt.Fprintf(&b, ".%d", cell)
	}
	b.WriteString(";g")
	for _, tile := range engine.grid.Cells {
		if tile.Kind == CellBreakable {
			b.WriteByte('a' + tile.Durability)
		} else {
			b.WriteByte("obs"[tile.Kind])
		}
	}
	return b.String()
}

// parityRunWalk steps the engine until the step budget is spent or an actor is no longer active. decide sees the
// engine before each step, so scripted walks can react to the actor's position (closed loop).
func parityRunWalk(t *testing.T, w *bufio.Writer, grid Grid, tick uint32, rate, capacity, power byte, start, parked Cell, steps int,
	decide func(step int, engine *Engine) (Direction, bool)) {
	engine := parityEngine(t, grid, tick, start, parked, rate, capacity, power)
	parityWriteGrid(w, grid)
	fmt.Fprintf(w, "S %d %d %d %d %d %d %d %d\n", tick, rate, capacity, power, start.Row, start.Col, parked.Row, parked.Col)
	for step := 0; step < steps; step++ {
		direction, place := decide(step, engine)
		if _, err := engine.Step([]Action{{PlayerID: 1, Move: direction, PlaceBomb: place}}); err != nil {
			t.Fatalf("walk step: %v", err)
		}
		fmt.Fprintf(w, "T %c %d %s\n", parityDirLetters[direction], b2i(place), paritySnapshot(engine))
		if engine.outcome.Ended || engine.actors[0].State != ActorActive || engine.actors[1].State != ActorActive {
			break
		}
	}
	w.WriteString("E\n")
}

// Random walks: held directions with random turns and stops, bubble placement, fuses, chains, flames, destroyed blocks.
func parityDumpRandomWalks(t *testing.T, w *bufio.Writer, rng *rand.Rand, walks int, breakables bool) {
	for n := 0; n < walks; {
		grid := parityRandomGrid(rng, false, breakables)
		open := parityOpenCells(grid, true)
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
		direction := parityMoveDirs[rng.Intn(4)]
		parityRunWalk(t, w, grid, tick, rate, capacity, power, start, parked, 150+rng.Intn(250), func(int, *Engine) (Direction, bool) {
			if rng.Float64() < 0.07 {
				direction = parityMoveDirs[rng.Intn(4)]
			} else if rng.Float64() < 0.03 {
				direction = DirectionNone
			}
			return direction, rng.Float64() < 0.04
		})
	}
}

func TestZZDumpParityVectors(t *testing.T) {
	w, seed, scale := parityOpen(t)
	rng := rand.New(rand.NewSource(seed))
	// The single-case kinds keep the same amount in every batch; only the walks grow with PARITY_SCALE.
	probes := parityDumpProbes(t, w, rng, 2000)
	parityDumpPaths(w, rng, 200000)
	parityDumpDistances(t, w, rng, 20000)
	w.WriteString("K random walks\n")                  // K names the walks that follow in the harness report
	parityDumpRandomWalks(t, w, rng, 300*scale, false) // open and solid cells only
	parityDumpRandomWalks(t, w, rng, 300*scale, true)  // with breakable blocks
	t.Logf("dumped %d probes, 200000 paths, 20000 distances, %d walks", probes, 600*scale)
}

// ---- Scripted walks: the moments a player feels directly. ----

const parityScriptMS = 7000 // long enough for the 3 s fuse, the 500 ms block retirement and the walk through

// parityHoldLegs holds each direction until the actor has not moved for three updates (blocked), then takes the
// next one. The bubble key is pressed on step placeAt; the first idleSteps steps hold no direction.
func parityHoldLegs(legs []Direction, placeAt int, idleSteps int) func(int, *Engine) (Direction, bool) {
	leg, still := 0, 0
	last := Position{X: -1, Y: -1}
	return func(step int, engine *Engine) (Direction, bool) {
		if step < idleSteps {
			return DirectionNone, step == placeAt
		}
		position := engine.actors[0].Position
		if position == last {
			still++
		} else {
			still = 0
		}
		last = position
		if still >= 3 && leg < len(legs)-1 {
			leg++
			still = 0
		}
		return legs[leg], step == placeAt
	}
}

func TestZZDumpScriptedWalks(t *testing.T) {
	w, _, _ := parityOpen(t)
	w.WriteString("K scripted walks\n") // the same in every batch: they do not depend on the seed
	corridor := parityGridFromRows([]string{"sssssss", "ooooooo", "sssssss", "ossssss"})
	parked := Cell{Row: 3, Col: 0}
	count := 0
	for _, tick := range []uint32{20, 25, 50} {
		steps := int(parityScriptMS / tick)
		for rate := byte(1); rate <= 10; rate++ {
			// A1: bubble at (1,0), walk round the block and push LEFT into it from (1,2) until it is destroyed and opens.
			parityRunWalk(t, w, parityGridFromRows([]string{"ooo", "obo", "sss", "oss"}), tick, rate, 1, 1, Cell{Row: 1, Col: 0}, parked, steps,
				parityHoldLegs([]Direction{DirectionUp, DirectionRight, DirectionDown, DirectionLeft}, 0, 0))
			// A2: same bubble, push DOWN into the block from (0,1).
			parityRunWalk(t, w, parityGridFromRows([]string{"oos", "obo", "sss", "oss"}), tick, rate, 1, 2, Cell{Row: 1, Col: 0}, parked, steps,
				parityHoldLegs([]Direction{DirectionUp, DirectionRight, DirectionDown}, 0, 0))
			// B1: place, run right to the wall, come back and keep pushing LEFT into the own bubble (it never lets go).
			parityRunWalk(t, w, corridor, tick, rate, 1, 1, Cell{Row: 1, Col: 3}, parked, steps,
				parityHoldLegs([]Direction{DirectionRight, DirectionLeft}, 0, 0))
			// B2: place and stand on the bubble for ten updates, walk left to the wall, come back and push RIGHT into it.
			parityRunWalk(t, w, corridor, tick, rate, 1, 1, Cell{Row: 1, Col: 3}, parked, steps,
				parityHoldLegs([]Direction{DirectionLeft, DirectionRight}, 0, 10))
			// B3: place, step 60 px away and turn straight back into the bubble (mid-cell turn, no wall to align on).
			turnX := PositionAtCellCenter(Cell{Row: 1, Col: 1}).X + 60
			turned := false
			parityRunWalk(t, w, corridor, tick, rate, 1, 2, Cell{Row: 1, Col: 1}, parked, steps, func(step int, engine *Engine) (Direction, bool) {
				if engine.actors[0].Position.X >= turnX {
					turned = true
				}
				if turned {
					return DirectionLeft, false
				}
				return DirectionRight, step == 0
			})
			// B4: two bubbles side by side (capacity 2), then push into the pair from the right: chain explosion.
			hold := parityHoldLegs([]Direction{DirectionRight, DirectionLeft}, 0, 0)
			second := false
			parityRunWalk(t, w, corridor, tick, rate, 2, 1, Cell{Row: 1, Col: 2}, parked, steps, func(step int, engine *Engine) (Direction, bool) {
				direction, place := hold(step, engine)
				if !second && engine.actors[0].Position.Cell() == (Cell{Row: 1, Col: 3}) {
					second, place = true, true
				}
				return direction, place
			})
			count += 6
		}
	}
	t.Logf("dumped %d scripted walks", count)
}

// ---- Bubble pass-through: push against a bubble, then a successful placement inside the charge window lets the actor through. ----

// parityPassScript: place at step 0, walk right turnAfter pixels (optionally dropping a second bubble on entering
// extraCell), turn back left into the bubble and press the bubble key when the contact has lasted exactly chargeMS.
func parityPassScript(turnAfter int32, chargeMS uint32, extraCell *Cell) func(int, *Engine) (Direction, bool) {
	startX := int32(-1)
	turned, pressed, extraDone := false, false, false
	return func(step int, engine *Engine) (Direction, bool) {
		actor := &engine.actors[0]
		if startX < 0 {
			startX = actor.Position.X
		}
		if actor.Position.X >= startX+turnAfter {
			turned = true
		}
		place := step == 0
		if extraCell != nil && !extraDone && actor.Position.Cell() == *extraCell && actor.Position.X >= PositionAtCellCenter(*extraCell).X {
			extraDone, place = true, true
		}
		if turned && !pressed && actor.NativePassCollisionValid && engine.elapsedMS-actor.NativePassCollisionStartedAt == chargeMS {
			pressed, place = true, true
		}
		if turned {
			return DirectionLeft, place
		}
		return DirectionRight, place
	}
}

func TestZZDumpPassWalks(t *testing.T) {
	w, _, _ := parityOpen(t)
	w.WriteString("K scripted walks\n")
	corridor := parityGridFromRows([]string{"sssssss", "ooooooo", "sssssss", "ossssss"})
	parked := Cell{Row: 3, Col: 0}
	count := 0
	for _, tick := range []uint32{20, 25, 50} {
		steps := int(parityScriptMS / tick)
		for rate := byte(1); rate <= 10; rate++ {
			// Sweep the contact time across the 500..600 ms window, both edges included.
			for charge := uint32(400) / tick * tick; charge <= 700; charge += tick {
				// "# <case> tick rate chargeMS bubbleCol" is a note for people reading the dump; the harness skips it.
				fmt.Fprintf(w, "# P1 %d %d %d 3\n", tick, rate, charge) // open corridor beyond the bubble
				parityRunWalk(t, w, corridor, tick, rate, 2, 1, Cell{Row: 1, Col: 3}, parked, steps, parityPassScript(45, charge, nil))
				fmt.Fprintf(w, "# P2 %d %d %d 0\n", tick, rate, charge) // the bubble sits against the map edge
				parityRunWalk(t, w, corridor, tick, rate, 2, 1, Cell{Row: 1, Col: 0}, parked, steps, parityPassScript(45, charge, nil))
				fmt.Fprintf(w, "# P3 %d %d %d 3\n", tick, rate, charge) // a second bubble right behind the first one
				parityRunWalk(t, w, corridor, tick, rate, 3, 1, Cell{Row: 1, Col: 2}, parked, steps, parityPassScript(85, charge, &Cell{Row: 1, Col: 3}))
				count += 3
			}
		}
	}
	t.Logf("dumped %d pass walks", count)
}

// ---- R: receiver side. PLAYER_MOVE streams with stale, reordered, duplicated, future and invalid packets. ----
// "m <packet> | result" (0 dropped, 1 accepted, 2 invalid) before the step it arrives in, "t x y" after each step.

func TestZZDumpRemoteStreams(t *testing.T) {
	w, seed, scale := parityOpen(t)
	streams := 500 * scale
	rng := rand.New(rand.NewSource(seed))
	const size = 10
	grid := Grid{Width: size, Height: size, Cells: make([]Tile, size*size)}
	for index := range grid.Cells {
		grid.Cells[index] = Tile{Kind: CellOpen, FlamePassable: true}
	}
	limit := int32(size*CellSizePixels - 1)
	clamp := func(v int32) int32 { return min(max(v, 0), limit) }
	spawn := Cell{Row: 5, Col: 5}
	packets, accepted := 0, 0
	for n := 0; n < streams; n++ {
		tick := []uint32{20, 25, 50}[rng.Intn(3)]
		engine := parityEngine(t, grid, tick, Cell{Row: 0, Col: 0}, spawn, 1, 1, 1)
		runtime := &Runtime{engine: engine}
		parityWriteGrid(w, grid)
		fmt.Fprintf(w, "R %d %d %d\n", tick, spawn.Row, spawn.Col)
		sequence := uint16(rng.Intn(20))
		if n%4 == 0 {
			sequence = uint16(65520 + rng.Intn(16)) // crosses the 16-bit wrap
		}
		var last NativeHumanMovement
		position := PositionAtCellCenter(spawn)
		for step := 0; step < 200; step++ {
			for burst := 0; burst < 2 && rng.Float64() < 0.22; burst++ {
				if rng.Float64() < 0.4 {
					sequence++
				}
				direction := parityMoveDirs[rng.Intn(4)]
				dx, dy, _ := direction.delta()
				move := NativeHumanMovement{Sequence: sequence, TimeMS: engine.elapsedMS - uint32(rng.Intn(120)), Current: position,
					Direction: direction, Speed: byte(1 + rng.Intn(10)), Moving: rng.Float64() < 0.85}
				length := int32(rng.Intn(160))
				if rng.Float64() < 0.4 {
					ahead, shift := int32(rng.Intn(60)), int32(rng.Intn(41)-20)
					move.Corner = Position{X: clamp(position.X + dx*ahead), Y: clamp(position.Y + dy*ahead)}
					if dx != 0 {
						move.End = Position{X: clamp(move.Corner.X + dx*length), Y: clamp(move.Corner.Y + shift)}
					} else {
						move.End = Position{X: clamp(move.Corner.X + shift), Y: clamp(move.Corner.Y + dy*length)}
					}
				} else {
					move.End = Position{X: clamp(position.X + dx*length), Y: clamp(position.Y + dy*length)}
				}
				if !move.Moving {
					move.End = move.Current
					move.Corner = Position{}
				}
				switch p := rng.Float64(); {
				case p < 0.08:
					move.Sequence = sequence - uint16(1+rng.Intn(5)) // older segment
				case p < 0.12:
					move.Sequence = sequence + 40000 // signed 16-bit distance is negative
				case p < 0.17:
					move.TimeMS = last.TimeMS // same clock: only a forced, different checkpoint may replace the path
					move.Forced = rng.Float64() < 0.6
				case p < 0.21:
					move = last // exact duplicate (QQTPPP tail repeat)
				case p < 0.25:
					move.TimeMS = engine.elapsedMS + uint32(1+rng.Intn(200)) // ahead of our clock: queued
				case p < 0.26:
					move.Speed = byte(11 + rng.Intn(200))
				case p < 0.27:
					move.End = Position{X: limit + 1 + int32(rng.Intn(50)), Y: move.End.Y}
				case p < 0.28:
					move.Moving, move.Direction = true, DirectionNone
				case p < 0.31:
					move.Forced = true
				}
				actor := &engine.actors[1]
				hadMotion := actor.nativeHumanMotion != nil
				var before NativeHumanMovement
				if hadMotion {
					before = actor.nativeHumanMotion.last
				}
				result := 0
				if err := runtime.ReconcileHumanMovementPath(2, move); err != nil {
					result = 2
				} else if actor.nativeHumanMotion != nil && (!hadMotion || actor.nativeHumanMotion.last != before) {
					result = 1
					last = move
					position = move.End
					accepted++
				}
				packets++
				fmt.Fprintf(w, "m %d %d %d %d %d %d %d %d %c %d %d %d | %d\n", move.Sequence, move.TimeMS, move.Current.X, move.Current.Y,
					move.Corner.X, move.Corner.Y, move.End.X, move.End.Y, parityDirLetters[move.Direction], move.Speed, b2i(move.Moving), b2i(move.Forced), result)
			}
			if _, err := engine.Step([]Action{{PlayerID: 1}}); err != nil {
				t.Fatalf("remote step: %v", err)
			}
			fmt.Fprintf(w, "t %d %d\n", engine.actors[1].Position.X, engine.actors[1].Position.Y)
		}
		w.WriteString("E\n")
	}
	t.Logf("dumped %d packets (%d accepted)", packets, accepted)
}
