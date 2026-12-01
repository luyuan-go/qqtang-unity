using System;
using System.Collections.Generic;
using System.Linq;
using Qqtang.Core.Battle;
using Qqtang.Core.Network;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Tests
{
    /// <summary>
    /// Pixel-level parity checks against the read-only reverse-engineered reference engine
    /// (server/internal/game/battleengine/*_test.go). Expected values are copied from those tests.
    /// </summary>
    internal static class NativeParityTests
    {
        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception($"Assertion failed: {message}");
        }

        private static Rule1BattleSimulation CreateSim(int width, int height, byte speedRate, ushort localId = 1, ushort arbitratorId = 1, bool offline = true)
        {
            var map = new LoadedMapData { MapId = 1, NativeRule = 1, Width = (ushort)width, Height = (ushort)height, Cells = new BattleCell[width * height] };
            for (int i = 0; i < map.Cells.Length; i++)
                map.Cells[i] = new BattleCell { Collision = CellCollision.Open, FlamePassable = true };
            var begin = new GameBeginData { GameId = 9, MapId = 1, ArbitratorPlayerId = arbitratorId, GameTimeMs = 240_000 };
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 });
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 });
            var sim = new Rule1BattleSimulation { IsOfflineSoloMode = offline };
            sim.Initialize(begin, map, localId, false);
            sim.SetElapsedMsForTest(3000);
            foreach (var a in sim.Actors)
            {
                a.SpeedRate = speedRate;
                a.MoveRemainder = 0;
            }
            // Park the non-local actor in the far corner so it never contacts the probe actor.
            var other = sim.Actors.First(a => a.PlayerId != localId);
            other.PosX = other.PreviousPosX = (width - 1) * 40 + 20;
            other.PosY = other.PreviousPosY = (height - 1) * 40 + 20;
            return sim;
        }

        private static void SetWall(Rule1BattleSimulation sim, int row, int col)
        {
            int i = row * sim.Map.Width + col;
            var c = sim.Map.Cells[i];
            c.Collision = CellCollision.Solid;
            c.FlamePassable = false;
            sim.Map.Cells[i] = c;
        }

        private static void Place(BattleActor a, int x, int y)
        {
            a.PosX = a.PreviousPosX = x;
            a.PosY = a.PreviousPosY = y;
        }

        private static int Distance(int speedPxPerSec, uint tickMs) => Math.Min(40, (int)(speedPxPerSec * tickMs / 1000));

        public static void RunAll(Action<string> pass)
        {
            TestMovementProbe();
            pass("Native FUN_005cfc10 probe: open/blocked, 6px corner threshold, centre clamp (20/25ms), whole-endpoint wall exit");
            TestPassMixedWallCornersAllRotations();
            pass("Native FUN_005b7999 pass/wall corner order (8 x86 cases x 4 rotations)");
            TestDirectionalTerrain();
            pass("Native GridAttr directional terrain (water 5010 / 17108 / corner 17112 / actor-only / flame-only)");
            TestBubbleEntryStripAndPassCharge();
            pass("Native 3px bubble entry strip + 500..600ms pass charge activated only by placement");
            TestPushCounterCharge();
            pass("Native 22px contact probe + CMapElem push counter (7 x 2-point pulses before the push)");
            TestRemotePathPlaybackAndSequenceGuard();
            pass("PLAYER_MOVE Current->Corner->End playback + int16 Sequence / TimeMS stale filter");
            TestLocalMoveProducerCadence();
            pass("PLAYER_MOVE producer: corridor End/Corner, boundary Sequence, 150ms heartbeat, immediate path-change flush");
            TestTwoClientRemoteSmoothness();
            pass("Two-client sync: remote actor follows the native path with 50ms latency (no 10Hz teleport)");
            TestFlameImpactInstantAndContact();
            pass("Native hit at explosion instant only + 41px contact on cell crossing");
            TestBlastReachChainAndAuthority();
            pass("Native blast reach stops at registered bubbles, saved chain links, arbitrator-only 0x0FA4 + silent fallback");
            TestWirePowerAndPassabilityBits();
            pass("PLAYER_USE_BOMB power = reach+1 both ways, appearance id, native GridAttr bit order");
            TestPeerDeduplicatorAndRedundancy();
            pass("QQTPPP redundancy window: per-sender message dedupe incl. reordering and uint wrap");
        }

        // ------------------------------------------------------------------
        // movement_probe_test.go / native_wall_pass_test.go
        // ------------------------------------------------------------------

        private static void TestMovementProbe()
        {
            // TestResolveNativeMovementProbeUsesProductionCollisionPath: 40 px/s, 50 ms -> 2 px.
            var sim = CreateSim(3, 3, 1);
            var a = sim.LocalActor;
            Place(a, 60, 60);
            Assert(sim.ProbeResolveNativeDisplacement(a, BattleDirection.Right, Distance(40, 50), true) && a.PosX == 62 && a.PosY == 60,
                $"open probe expected (62,60), got ({a.PosX},{a.PosY})");
            sim = CreateSim(3, 3, 1);
            a = sim.LocalActor;
            SetWall(sim, 1, 2);
            Place(a, 60, 60);
            Assert(!sim.ProbeResolveNativeDisplacement(a, BattleDirection.Right, Distance(40, 50), true) && a.PosX == 60 && a.PosY == 60,
                $"blocked probe expected (60,60), got ({a.PosX},{a.PosY})");

            // TestResolveNativeMovementProbeCoversCornerThreshold: six corrects, seven stays.
            foreach (var (y, want) in new[] { (46, 44), (47, 47) })
            {
                sim = CreateSim(5, 5, 1);
                a = sim.LocalActor;
                SetWall(sim, 1, 2);
                Place(a, 60, y);
                sim.ProbeResolveNativeDisplacement(a, BattleDirection.Right, Distance(40, 50), true);
                Assert(a.PosX == 60 && a.PosY == want, $"corner threshold y={y}: expected (60,{want}), got ({a.PosX},{a.PosY})");
            }

            // TestNativeMovementClampsPrimaryAndCornerAtCellCenter at 180 px/s for 20 and 25 ms updates.
            var cases = new (string name, int sx, int sy, BattleDirection dir, int wr, int wc, int wx, int wy)[]
            {
                ("right wall", 98, 100, BattleDirection.Right, 2, 3, 100, 100),
                ("left wall", 101, 100, BattleDirection.Left, 2, 1, 100, 100),
                ("up wall", 100, 101, BattleDirection.Up, 1, 2, 100, 100),
                ("down wall", 100, 98, BattleDirection.Down, 3, 2, 100, 100),
                ("right corner down", 60, 98, BattleDirection.Right, 1, 2, 60, 100),
                ("right corner up", 60, 102, BattleDirection.Right, 3, 2, 60, 100),
                ("down corner right", 98, 60, BattleDirection.Down, 2, 1, 100, 60),
                ("down corner left", 102, 60, BattleDirection.Down, 2, 3, 100, 60),
            };
            foreach (var c in cases)
            {
                foreach (uint tick in new uint[] { 20, 25 })
                {
                    sim = CreateSim(5, 5, 5);
                    a = sim.LocalActor;
                    SetWall(sim, c.wr, c.wc);
                    Place(a, c.sx, c.sy);
                    bool moved = sim.ProbeResolveNativeDisplacement(a, c.dir, Distance(180, tick), true);
                    Assert(moved && a.PosX == c.wx && a.PosY == c.wy, $"{c.name} @{tick}ms expected ({c.wx},{c.wy}), got ({a.PosX},{a.PosY}) moved={moved}");
                }
            }

            // TestNativeStaticWallExitUsesWholeMovementEndpoint: (420,20) inside wall (0,10) moves left to (418,20).
            sim = CreateSim(15, 13, 1);
            a = sim.LocalActor;
            SetWall(sim, 0, 10);
            Place(a, 420, 20);
            Assert(sim.ProbeResolveNativeDisplacement(a, BattleDirection.Left, Distance(40, 50), true) && a.PosX == 418 && a.PosY == 20,
                $"wall exit expected (418,20), got ({a.PosX},{a.PosY})");
        }

        private static void TestPassMixedWallCornersAllRotations()
        {
            var tests = new (string name, (int r, int c)[] walls, (int r, int c)[] bombs, int x, int y, bool active, bool allowed)[]
            {
                ("bubble-before-wall", new[] { (0, 1) }, new[] { (1, 1) }, 21, 40, true, true),
                ("wall-before-bubble", new[] { (1, 1) }, new[] { (0, 1) }, 21, 40, true, false),
                ("inactive-mixed-corners", new[] { (0, 1) }, new[] { (1, 1) }, 21, 40, false, false),
                ("bubble-on-static-cell", new[] { (1, 1) }, new[] { (1, 1) }, 21, 60, true, true),
                ("other-forward-corner-blocked", new[] { (0, 2) }, new[] { (1, 1) }, 21, 40, true, false),
                ("one-bubble-open-exit", new (int, int)[0], new[] { (1, 1) }, 21, 60, true, true),
                ("two-bubbles", new (int, int)[0], new[] { (1, 1), (1, 2) }, 21, 60, true, false),
                ("static-only", new[] { (1, 1) }, new (int, int)[0], 21, 60, true, false),
            };
            var directions = new[] { BattleDirection.Right, BattleDirection.Up, BattleDirection.Left, BattleDirection.Down };
            for (int rotation = 0; rotation < directions.Length; rotation++)
            {
                foreach (var t in tests)
                {
                    (int r, int c) Rotate((int r, int c) cell)
                    {
                        for (int k = 0; k < rotation; k++) cell = (9 - cell.c, cell.r);
                        return cell;
                    }
                    var sim = CreateSim(10, 10, 4);
                    var a = sim.LocalActor;
                    Place(a, 220, 220);
                    foreach (var w in t.walls)
                    {
                        var rc = Rotate(w);
                        SetWall(sim, rc.r, rc.c);
                    }
                    uint id = 1;
                    foreach (var b in t.bombs)
                    {
                        var rc = Rotate(b);
                        sim.Bombs.Add(new ActiveBomb { BombId = id++, OwnerId = 2, Cell = new GridCell(rc.r, rc.c), Power = 1, ExplodeAtMs = 100_000 });
                    }
                    int x = t.x, y = t.y;
                    for (int k = 0; k < rotation; k++) { int nx = y; int ny = 399 - x; x = nx; y = ny; }
                    a.NativePassActive = t.active;
                    bool got = sim.ProbeNativePositionWalkable(a, x, y, directions[rotation]);
                    Assert(got == t.allowed, $"{t.name}/rot{rotation}: position=({x},{y}) allowed={got}, original x86={t.allowed}");
                }
            }
        }

        private static BattleCell NativeTerrain(uint attr) => new BattleCell
        {
            Collision = (attr & 15u) == 0 ? CellCollision.Solid : CellCollision.Open,
            FlamePassable = (attr & 0xF00u) != 0,
            MapElementOccupied = true,
            NativeGridAttrSet = true,
            NativeGridAttr = attr
        };

        private static void TestDirectionalTerrain()
        {
            var cases = new (string name, uint attr, bool[] move)[]
            {
                ("vertical_5010", 5397, new[] { true, false, true, false }),
                ("horizontal_17108", 6682, new[] { false, true, false, true }),
                ("corner_17112", 7196, new[] { true, true, false, false }),
                ("actor_only", 5, new[] { true, false, true, false }),
                ("flame_only", 3840, new[] { false, false, false, false }),
            };
            var directions = new[] { BattleDirection.Up, BattleDirection.Right, BattleDirection.Down, BattleDirection.Left };
            foreach (var c in cases)
            {
                for (int i = 0; i < directions.Length; i++)
                {
                    var sim = CreateSim(7, 7, 4);
                    var a = sim.LocalActor;
                    sim.Map.Cells[3 * 7 + 3] = NativeTerrain(c.attr);
                    Rule1BattleSimulation.PixelDelta(directions[i], out int dx, out int dy);
                    int originRow = 3 - dy, originCol = 3 - dx;
                    Place(a, originCol * 40 + 20, originRow * 40 + 20);
                    // server testConfig: 80 px/s over a 100 ms tick = 8 px.
                    sim.ProbeResolveNativeDisplacement(a, directions[i], 8, true);
                    bool moved = a.PosX != originCol * 40 + 20 || a.PosY != originRow * 40 + 20;
                    Assert(moved == c.move[i], $"{c.name} dir={directions[i]} moved={moved} want {c.move[i]}");
                }
            }

            // TestNativeCornerSourceExitUsesReverseDirection (native 19 px leading edge): 7196 masks Right+Up entry.
            var s2 = CreateSim(5, 5, 4);
            var b = s2.LocalActor;
            s2.Map.Cells[12] = NativeTerrain(7196);
            var exitCell = s2.Map.Cells[12];
            exitCell.NativePlayerExitAttr = 7196;
            exitCell.NativePlayerExitAttrSet = true;
            s2.Map.Cells[12] = exitCell;
            Place(b, 100 + 18, 100);
            Assert(!s2.ProbeResolveNativeDisplacement(b, BattleDirection.Right, 5, false) && b.PosX == 118, "corner's closed exit (reverse Left mask) must block leaving right");
            Place(b, 100 - 18, 100);
            Assert(s2.ProbeResolveNativeDisplacement(b, BattleDirection.Left, 5, false), "corner's open exit (reverse Right mask) must allow leaving left");
        }

        private static void TestBubbleEntryStripAndPassCharge()
        {
            // An actor already deeper than 3 px inside its own fresh bubble leaves it; nobody enters from outside.
            var sim = CreateSim(7, 3, 4);
            var a = sim.LocalActor;
            Place(a, 60, 60);
            sim.Step(25, BattleDirection.None, true);
            Assert(sim.Bombs.Count == 1 && sim.Bombs[0].Cell.Equals(new GridCell(1, 1)), "local bubble placed under the actor");
            for (int i = 0; i < 12; i++) sim.Step(25, BattleDirection.Right, false);
            Assert(a.PosX > 80, $"actor must leave its own bubble cell, x={a.PosX}");
            int stopX = 0;
            for (int i = 0; i < 20; i++) { sim.Step(25, BattleDirection.Left, false); stopX = a.PosX; }
            // Left edge (x-19) may not enter the bubble's 3 px boundary strip at x in [77, 80).
            Assert(stopX >= 99 && stopX - 19 >= 80, $"re-entry must stop at the bubble boundary strip, x={stopX}");

            // Pass charge: continuous aligned contact for 500..600 ms, then a successful placement activates the pass.
            foreach (int pressStep in new[] { 26, 32 })
            {
                var s = CreateSim(9, 3, 4);
                var p = s.LocalActor;
                Place(p, 100, 60);
                s.Bombs.Add(new ActiveBomb { BombId = 50, OwnerId = 2, Cell = new GridCell(1, 3), Power = 1, ExplodeAtMs = 100_000, RemoteOwned = true });
                for (int k = 0; k < 60; k++)
                {
                    bool press = k == pressStep;
                    s.Step(20, BattleDirection.Right, press);
                    if (k < pressStep) Assert(p.PosX <= 100, $"actor must be held by the bubble before the pass (k={k}, x={p.PosX})");
                }
                bool expectedPass = pressStep == 26; // 520 ms charged: inside the strict (500, 600) window
                bool passed = p.PosX > 160;
                Assert(passed == expectedPass, $"press after {pressStep * 20}ms: passed={passed} expected={expectedPass} x={p.PosX}");
            }
        }

        private static void TestPushCounterCharge()
        {
            var sim = CreateSim(7, 3, 4, offline: true);
            var a = sim.LocalActor;
            int boxIndex = 1 * 7 + 3;
            sim.Map.Cells[boxIndex] = new BattleCell
            {
                Collision = CellCollision.Breakable, FlamePassable = false, MapElementOccupied = true, Pushable = true,
                Durability = 1, MapElementId = 2002, ElementWidth = 1, ElementHeight = 1, ElementAnchorRow = 1, ElementAnchorCol = 3
            };
            Place(a, 100, 60); // 22 px probe at x=122 already inside the box cell
            int stepsUntilPush = -1;
            for (int k = 0; k < 40; k++)
            {
                sim.Step(25, BattleDirection.Right, false);
                if (sim.Map.Cells[boxIndex].Collision == CellCollision.Open)
                {
                    stepsUntilPush = k + 1;
                    break;
                }
            }
            Assert(stepsUntilPush > 0, "held contact must eventually push the box");
            int heldMs = stepsUntilPush * 25;
            Assert(heldMs >= 325 && heldMs <= 375, $"native push needs seven 50ms pulses (~350ms), pushed after {heldMs}ms");
            Assert(sim.Map.Cells[1 * 7 + 4].Collision == CellCollision.Breakable && sim.Map.Cells[1 * 7 + 4].PushCounter == 0, "box relocated one cell with a reset counter");
        }

        // ------------------------------------------------------------------
        // human_movement.go + competitive_ai_runtime.go movement producer
        // ------------------------------------------------------------------

        private static void TestRemotePathPlaybackAndSequenceGuard()
        {
            var straight = new NativeRemoteMove { Sequence = 1, TimeMs = 3000, CurrentX = 60, CurrentY = 60, EndX = 300, EndY = 60, Direction = BattleDirection.Right, Speed = 4, Moving = true };
            Rule1BattleSimulation.NativeHumanPathPosition(straight, 3500, out int x, out int y);
            Assert(x == 140 && y == 60, $"straight path at +500ms expected (140,60), got ({x},{y})");
            Rule1BattleSimulation.NativeHumanPathPosition(straight, 6000, out x, out y);
            Assert(x == 300 && y == 60, $"path must stop at End, got ({x},{y})");
            Rule1BattleSimulation.NativeHumanPathPosition(straight, 2900, out x, out y);
            Assert(x == 60 && y == 60, "samples are not extrapolated backwards");

            var corner = new NativeRemoteMove { Sequence = 2, TimeMs = 3000, CurrentX = 100, CurrentY = 46, CornerX = 100, CornerY = 46, EndX = 300, EndY = 60, Direction = BattleDirection.Right, Speed = 4, Moving = true };
            Rule1BattleSimulation.NativeHumanPathPosition(corner, 3100, out x, out y);
            Assert(x == 102 && y == 60, $"corner path at +100ms expected (102,60), got ({x},{y})");
            var beyond = corner;
            beyond.CurrentX = 140; beyond.CurrentY = 60;
            Rule1BattleSimulation.NativeHumanPathPosition(beyond, 3100, out x, out y);
            Assert(x == 156 && y == 60, $"heartbeat beyond its corner must not walk back, got ({x},{y})");

            var sim = CreateSim(9, 5, 4, localId: 1, arbitratorId: 1, offline: false);
            var remote = sim.GetActor(2);
            var m1 = new NativeRemoteMove { Sequence = 10, TimeMs = 3000, CurrentX = 60, CurrentY = 60, EndX = 300, EndY = 60, Direction = BattleDirection.Right, Speed = 4, Moving = true };
            Assert(sim.ReconcileRemoteMovementPath(remote, m1), "first sample accepted");
            var older = m1; older.Sequence = 9; older.TimeMs = 3050;
            Assert(!sim.ReconcileRemoteMovementPath(remote, older), "int16(seq-last) < 0 must be dropped");
            var earlier = m1; earlier.Sequence = 11; earlier.TimeMs = 2990;
            Assert(!sim.ReconcileRemoteMovementPath(remote, earlier), "older TimeMS must be dropped");
            var sameClock = m1; sameClock.Sequence = 11; sameClock.EndX = 200;
            Assert(!sim.ReconcileRemoteMovementPath(remote, sameClock), "same-clock unforced path must be dropped");
            sameClock.Forced = true;
            Assert(sim.ReconcileRemoteMovementPath(remote, sameClock), "same-clock forced checkpoint may replace the path");
            var wrap = sameClock; wrap.Forced = false; wrap.TimeMs = 3200;
            remote.RemoteMotion.Last.Sequence = 65535;
            wrap.Sequence = 0;
            Assert(sim.ReconcileRemoteMovementPath(remote, wrap), "Sequence wrap 65535 -> 0 is newer");
        }

        private static List<PlayerMoveSequenceData> DrainMoves(Rule1BattleSimulation sim)
        {
            var list = new List<PlayerMoveSequenceData>();
            foreach (var ev in sim.OutgoingPeerEvents)
            {
                if (ev.schemaId != GameEventSchemas.PlayerMove) continue;
                var msg = PlayerMoveMessage.Parse(ev.body);
                foreach (var e in msg.Entries) list.Add(e.Move);
            }
            return list;
        }

        private static void TestLocalMoveProducerCadence()
        {
            var sim = CreateSim(11, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            var a = sim.LocalActor;
            Place(a, 60, 60);
            sim.Step(25, BattleDirection.None, false);
            DrainMoves(sim);

            sim.Step(25, BattleDirection.Right, false);
            var first = DrainMoves(sim);
            Assert(first.Count == 1, $"key boundary must flush one sample, got {first.Count}");
            var s0 = first[0];
            Assert((s0.WalkAndDirection & 0x10) != 0 && (s0.WalkAndDirection & 0x03) == 0, "sample must be moving right");
            Assert(s0.CurrentPosX == 60 && s0.TimeStamp == sim.ElapsedMs - 25, $"ordinary sample is published at the step origin (x={s0.CurrentPosX}, t={s0.TimeStamp})");
            Assert(s0.EndPosX == 420 && s0.EndPosY == 60 && s0.CornerPosX == 0, $"corridor End must be the collision endpoint x=420, got ({s0.EndPosX},{s0.EndPosY})");
            ushort seq = s0.Sequence;

            int silentSteps = 0;
            PlayerMoveSequenceData? beat = null;
            for (int k = 0; k < 10 && beat == null; k++)
            {
                sim.Step(25, BattleDirection.Right, false);
                var moves = DrainMoves(sim);
                if (moves.Count == 0) silentSteps++;
                else beat = moves[0];
            }
            Assert(beat.HasValue && silentSteps == 5 && beat.Value.Sequence == seq, $"same-segment heartbeat after exactly 150 ms (silent={silentSteps})");
            Assert(beat.Value.TimeStamp - s0.TimeStamp == 150, $"heartbeat interval {beat.Value.TimeStamp - s0.TimeStamp}ms");

            // A remote bubble appearing on the corridor changes the collision endpoint: flush immediately.
            var placed = new PlayerUseBombMessage { PlayerId = 2, ClientTime = sim.ElapsedMs, BombId = 0xF20C7FFF, Row = 1, Column = 7, Power = 2, Property = 0 };
            sim.ApplyRemoteMessage(2, GameEventSchemas.PlayerUseBomb, placed.Marshal());
            sim.Step(25, BattleDirection.Right, false);
            var flushed = DrainMoves(sim);
            Assert(flushed.Count == 1 && flushed[0].Sequence == seq && flushed[0].EndPosX < 280, $"path change must flush at once (count={flushed.Count}, end={flushed.FirstOrDefault().EndPosX})");

            sim.Step(25, BattleDirection.None, false);
            var stop = DrainMoves(sim);
            Assert(stop.Count == 1 && (stop[0].WalkAndDirection & 0x10) == 0 && stop[0].Sequence == (ushort)(seq + 1), "release is a new inner Sequence with Moving cleared");
        }

        private static void TestTwoClientRemoteSmoothness()
        {
            var simA = CreateSim(15, 13, 4, localId: 1, arbitratorId: 1, offline: false);
            var simB = CreateSim(15, 13, 4, localId: 1, arbitratorId: 1, offline: false);
            // simB observes player 1 as a remote actor: re-initialize it with local id 2.
            simB = CreateSim(15, 13, 4, localId: 2, arbitratorId: 1, offline: false);
            var a = simA.LocalActor;
            Place(a, 60, 60);
            var remoteOnB = simB.GetActor(1);
            Place(remoteOnB, 60, 60);

            const int latencySteps = 2; // 50 ms one-way
            var inFlight = new Queue<(int dueStep, uint schema, byte[] body)>();
            BattleDirection[] script = Enumerable.Repeat(BattleDirection.Right, 40)
                .Concat(Enumerable.Repeat(BattleDirection.Down, 12))
                .Concat(Enumerable.Repeat(BattleDirection.None, 10))
                .Concat(Enumerable.Repeat(BattleDirection.Left, 30)).ToArray();
            double sumError = 0;
            int maxError = 0;
            double maxRenderJump = 0;
            double prevX = remoteOnB.PosX, prevY = remoteOnB.PosY;
            for (int step = 0; step < script.Length; step++)
            {
                simA.Step(25, script[step], false);
                foreach (var ev in simA.OutgoingPeerEvents) inFlight.Enqueue((step + latencySteps, ev.schemaId, ev.body));
                while (inFlight.Count > 0 && inFlight.Peek().dueStep <= step)
                {
                    var m = inFlight.Dequeue();
                    simB.ApplyRemoteMessage(1, m.schema, m.body);
                }
                simB.Step(25, BattleDirection.None, false);
                int err = Math.Abs(remoteOnB.PosX - a.PosX) + Math.Abs(remoteOnB.PosY - a.PosY);
                sumError += err;
                maxError = Math.Max(maxError, err);
                double rx = remoteOnB.PosX + remoteOnB.VisualOffsetX, ry = remoteOnB.PosY + remoteOnB.VisualOffsetY;
                maxRenderJump = Math.Max(maxRenderJump, Math.Abs(rx - prevX) + Math.Abs(ry - prevY));
                prevX = rx;
                prevY = ry;
            }
            double meanError = sumError / script.Length;
            // 160 px/s: 4 px per 25 ms step. At a turn the native receiver keeps extrapolating the old corridor for
            // the 50 ms latency (8 px) before the new sample re-anchors it; that logical correction is blended on screen.
            Assert(maxRenderJump <= 10.5, $"rendered remote actor must not teleport between steps (max jump {maxRenderJump:F1}px)");
            Assert(meanError <= 3.0 && maxError <= 18, $"remote path must track the sender (mean {meanError:F2}px, max {maxError}px)");
        }

        // ------------------------------------------------------------------
        // actor_state.go / bomb.go / native_scene_lifecycle.go
        // ------------------------------------------------------------------

        private static void TestFlameImpactInstantAndContact()
        {
            // Walking into the 500 ms flame tail after the impact instant is harmless.
            var sim = CreateSim(9, 3, 4, offline: false);
            var a = sim.LocalActor;
            Place(a, 60, 60);
            sim.Bombs.Add(new ActiveBomb { BombId = 7, OwnerId = 2, Cell = new GridCell(1, 4), Power = 2, PlacedAtMs = 0, ExplodeAtMs = sim.ElapsedMs + 25, RemoteOwned = true });
            sim.Step(25, BattleDirection.None, false);
            Assert(sim.Flames.Any(f => f.Cell.Equals(new GridCell(1, 2))), "blast reaches (1,2)");
            for (int i = 0; i < 6; i++) sim.Step(25, BattleDirection.Right, false);
            Assert(a.CurrentCell.Col == 2 && a.State == ActorLifeState.Active, $"entering a flame tail must not trap (cell {a.CurrentCell}, {a.State})");

            // Being in the blast cell at the impact instant traps (and publishes 0x0FA5 + forced checkpoint).
            sim.Bombs.Add(new ActiveBomb { BombId = 8, OwnerId = 2, Cell = new GridCell(1, 3), Power = 1, PlacedAtMs = 0, ExplodeAtMs = sim.ElapsedMs + 25, RemoteOwned = true });
            sim.Step(25, BattleDirection.None, false);
            Assert(a.State == ActorLifeState.Trapped && a.Facing == BattleDirection.Down, "impact instant traps and faces down");
            Assert(sim.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.PlayerBeExploded), "0x0FA5 published");
            var checkpoint = DrainMoves(sim);
            Assert(checkpoint.Count == 1 && (checkpoint[0].WalkAndDirection & 0x20) != 0 && (checkpoint[0].WalkAndDirection & 0x13) == 0x03,
                "forced stationary face-down hit checkpoint");

            // Contact: strict 41 px box, evaluated only when the active actor crosses a cell boundary.
            var c = CreateSim(9, 3, 4, offline: false);
            var me = c.LocalActor;
            var enemy = c.GetActor(2);
            Place(enemy, 140, 60);
            enemy.State = ActorLifeState.Trapped;
            Place(me, 60, 60);
            bool killedEarly = false;
            for (int i = 0; i < 30 && enemy.State == ActorLifeState.Trapped; i++)
            {
                c.Step(25, BattleDirection.Right, false);
                if (enemy.State == ActorLifeState.Dead && me.PosX < 120) killedEarly = true;
            }
            Assert(!killedEarly && enemy.State == ActorLifeState.Dead && me.PosX >= 120 && me.PosX < 124,
                $"kill must happen on crossing into x>=120 within 41px (x={me.PosX}, state={enemy.State})");
            Assert(c.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.RequestKillPlayer), "kill request published");
        }

        private static void TestBlastReachChainAndAuthority()
        {
            var sim = CreateSim(11, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            sim.Bombs.Add(new ActiveBomb { BombId = 1, OwnerId = 1, Cell = new GridCell(1, 1), Power = 5, ExplodeAtMs = sim.ElapsedMs + 25 });
            sim.Bombs.Add(new ActiveBomb { BombId = 2, OwnerId = 2, Cell = new GridCell(1, 3), Power = 1, ExplodeAtMs = 100_000, RemoteOwned = true });
            sim.Step(25, BattleDirection.None, false);
            Assert(sim.Bombs.Count == 0, "linked bubble explodes in the same native batch");
            Assert(sim.Flames.Any(f => f.Cell.Equals(new GridCell(1, 4))) && !sim.Flames.Any(f => f.Cell.Equals(new GridCell(1, 5))),
                "the long arm stops at the registered bubble; only its own power continues");
            var fa4 = sim.OutgoingPeerEvents.Where(e => e.schemaId == GameEventSchemas.NotifyBombExplode).ToList();
            Assert(fa4.Count == 1 && BombExplodeMessage.Parse(fa4[0].body).Bombs.Count == 2, "one 0x0FA4 lists the whole chain");

            // Non-arbitrator: never publishes 0x0FA4, applies the arbitrator's bounds, and walls retire after 500 ms.
            var peer = CreateSim(11, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            int wallIdx = 1 * 11 + 6;
            var wall = peer.Map.Cells[wallIdx];
            wall.Collision = CellCollision.Breakable; wall.FlamePassable = false; wall.MapElementOccupied = true; wall.Durability = 1; wall.MapElementId = 3015;
            peer.Map.Cells[wallIdx] = wall;
            peer.Bombs.Add(new ActiveBomb { BombId = 3, OwnerId = 2, Cell = new GridCell(1, 4), Power = 2, ExplodeAtMs = peer.ElapsedMs + 25 });
            peer.Step(25, BattleDirection.None, false);
            Assert(peer.Bombs.Count == 1 && !peer.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.NotifyBombExplode),
                "a non-arbitrator waits for the arbitrator's explosion");
            var notify = new BombExplodeMessage { PlayerId = 1, ClientTime = peer.ElapsedMs };
            notify.Bombs.Add(new ExplodedBombEntry { PlayerId = 2, ClientTime = 3000, BombId = 1, Row = 1, Column = 4, RowMin = 0, RowMax = 2, ColumnMin = 2, ColumnMax = 6 });
            notify.MapElems.Add(new ExplodedMapElementEntry { MapElementId = 3015, Row = 1, Column = 6 });
            peer.ConsumeAudioCues();
            peer.ApplyRemoteMessage(1, GameEventSchemas.NotifyBombExplode, notify.Marshal());
            Assert(peer.Bombs.Count == 0 && peer.Flames.Any(f => f.Cell.Equals(new GridCell(1, 6))), "arbitrator bounds applied");
            peer.Step(25, BattleDirection.None, false);
            Assert((peer.ConsumeAudioCues() & BattleAudioCue.BombExplode) != 0, "explosion cue raised between steps must survive the next Step");
            Assert(peer.Map.Cells[wallIdx].IsRetiring && peer.Map.Cells[wallIdx].Collision == CellCollision.Breakable, "destroyed wall keeps blocking during CMapElem state 2");
            for (int i = 0; i < 20; i++) peer.Step(25, BattleDirection.None, false);
            Assert(peer.Map.Cells[wallIdx].Collision == CellCollision.Open && !peer.Map.Cells[wallIdx].IsRetiring, "wall retires into open ground after 500 ms");

            // Lost notification: silent local fallback after the native fuse plus the grace window.
            var lost = CreateSim(11, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            var use = new PlayerUseBombMessage { PlayerId = 1, ClientTime = lost.ElapsedMs, BombId = 0xF20C7FFF, Row = 1, Column = 8, Power = 3, Property = 0 };
            lost.ApplyRemoteMessage(1, GameEventSchemas.PlayerUseBomb, use.Marshal());
            Assert(lost.Bombs.Count == 1 && lost.Bombs[0].Power == 2, "wire power 3 = reach 2");
            uint fuseEnd = lost.Bombs[0].ExplodeAtMs;
            while (lost.ElapsedMs < fuseEnd + Rule1BattleSimulation.RemoteExplosionFallbackGraceMs - 25)
            {
                lost.Step(25, BattleDirection.None, false);
                Assert(lost.Bombs.Count == 1, "remote bubble must wait for the arbitrator during the grace window");
            }
            lost.Step(25, BattleDirection.None, false);
            lost.Step(25, BattleDirection.None, false);
            Assert(lost.Bombs.Count == 0 && !lost.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.NotifyBombExplode), "fallback detonation is silent");
        }

        private static void TestWirePowerAndPassabilityBits()
        {
            var sim = CreateSim(5, 3, 4, offline: false);
            var a = sim.LocalActor;
            Place(a, 60, 60);
            a.BombPower = 3;
            sim.Step(25, BattleDirection.None, true);
            var use = sim.OutgoingPeerEvents.First(e => e.schemaId == GameEventSchemas.PlayerUseBomb);
            var parsed = PlayerUseBombMessage.Parse(use.body);
            Assert(parsed.Power == 4 && parsed.BombId == 0xF20C7FFFu && parsed.Row == 1 && parsed.Column == 1, $"0x0FA3 wire power {parsed.Power} (reach 3 + 1), appearance {parsed.BombId:X8}");

            var water = new BattleCell { Collision = CellCollision.Open, NativeGridAttr = 0x1515, NativeGridAttrSet = true, NativePlayerExitAttr = 0x1515, NativePlayerExitAttrSet = true };
            Assert(water.PlayerPassable(BattleDirection.Up) && water.PlayerPassable(BattleDirection.Down) &&
                   !water.PlayerPassable(BattleDirection.Left) && !water.PlayerPassable(BattleDirection.Right), "vertical gate entry mask");
            Assert(water.PlayerExitPassable(BattleDirection.Up) && !water.PlayerExitPassable(BattleDirection.Right), "exit uses the reverse direction mask");
            Assert(water.FlamePassableIn(BattleDirection.Up) && !water.FlamePassableIn(BattleDirection.Left), "flame mask in bits 8..11");
        }

        private static void TestPeerDeduplicatorAndRedundancy()
        {
            var d = new PeerMessageDeduplicator();
            Assert(d.TryAccept(5, 1) && d.TryAccept(5, 2) && !d.TryAccept(5, 2), "duplicate sequence rejected");
            Assert(d.TryAccept(5, 4) && d.TryAccept(5, 3) && !d.TryAccept(5, 3), "late out-of-order message accepted once");
            Assert(d.TryAccept(6, 2), "senders are independent");
            Assert(d.TryAccept(5, 0) && d.TryAccept(5, 0), "unsequenced (0) messages bypass the window");
            for (uint s = 5; s < 400; s++) d.TryAccept(5, s);
            Assert(!d.TryAccept(5, 100), "sequence far behind the window is stale");
            var w = new PeerMessageDeduplicator();
            Assert(w.TryAccept(1, uint.MaxValue) && w.TryAccept(1, 1) && !w.TryAccept(1, uint.MaxValue), "uint wrap stays ordered");
            w.Reset();
            Assert(w.TryAccept(1, uint.MaxValue), "reset clears history for a new match");
        }
    }
}
