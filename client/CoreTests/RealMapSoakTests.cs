using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Qqtang.Core.Battle;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Tests
{
    /// <summary>
    /// Robustness soak over every locally cached original .map: runs the native movement/bomb engine with bots and
    /// scripted input in offline and online (PLAYER_MOVE producer -> receiver) mode and checks hard invariants.
    /// Skipped when the gitignored LocalMaps cache is absent.
    /// </summary>
    internal static class RealMapSoakTests
    {
        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception($"Assertion failed: {message}");
        }

        public static void Run(string localMapsDir, Action<string> pass)
        {
            string elemPath = Path.Combine(localMapsDir, "mapElem.py");
            if (!Directory.Exists(localMapsDir) || !File.Exists(elemPath))
            {
                Console.WriteLine("[SKIP] Real-map engine soak (LocalMaps cache not present)");
                return;
            }
            var elements = MapDataLoader.LoadMapElementsPy(elemPath);
            string[] files = Directory.GetFiles(localMapsDir, "*.map").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            int maps = 0, offlineSteps = 0, onlineSteps = 0, moveSamples = 0, blockedSpawns = 0, bunHouses = 0;
            var earlyConclusions = new List<string>();
            var modes = new[]
            {
                OfflinePracticeMode.Classic, OfflinePracticeMode.BunCapture, OfflinePracticeMode.KickBomb,
                OfflinePracticeMode.BoxPush, OfflinePracticeMode.MachineDodge, OfflinePracticeMode.SculptureDefense,
                OfflinePracticeMode.BossRaid
            };
            foreach (string file in files)
            {
                LoadedMapData map;
                try { map = MapDataLoader.ParseMapBytes((uint)(maps + 1), File.ReadAllBytes(file), elements); }
                catch (Exception ex) { throw new Exception($"Map parse failed for {Path.GetFileName(file)}: {ex.Message}", ex); }
                if (map.SpawnGroupA.Count + map.SpawnGroupB.Count == 0) continue;
                string name = Path.GetFileName(file);
                try
                {
                    blockedSpawns += CountBlockedSpawns(map);
                    if (map.NativeRule == 3) bunHouses += CheckBunHouses(map, maps);
                    offlineSteps += RunOffline(map, modes[maps % modes.Length], maps);
                    int ran = RunOnlinePair(map, maps, ref moveSamples, out bool concludedEarly);
                    onlineSteps += ran;
                    if (concludedEarly) earlyConclusions.Add($"{name}@{ran * 25}ms(rule {map.NativeRule})");
                }
                catch (Exception ex)
                {
                    throw new Exception($"Engine soak failed on {name}: {ex.Message}", ex);
                }
                maps++;
            }
            Assert(maps > 0, "no playable maps found in LocalMaps");
            // Nobody dies in a 10 s scripted walk, so an arbitrator must never conclude a match in that window.
            Assert(earlyConclusions.Count == 0,
                $"arbitrator concluded {earlyConclusions.Count} matches within 10 s of scripted walking: {string.Join(", ", earlyConclusions.Take(12))}");
            pass($"Real-map engine soak ({maps} maps, {offlineSteps} offline + {onlineSteps} online steps, {moveSamples} PLAYER_MOVE samples replayed, {blockedSpawns} spawn cells not open, {bunHouses} rule-3 bun houses enterable)");
        }

        private static int CountBlockedSpawns(LoadedMapData map)
        {
            int blocked = 0;
            foreach (var c in map.SpawnGroupA.Concat(map.SpawnGroupB))
                if (map.GetCell(c.Row, c.Col).Collision != CellCollision.Open) blocked++;
            return blocked;
        }

        // Rule 3: every bun house must resolve to a cell a player can enter, inside its anchor's 3x3 shop footprint
        // (on shop maps the objective-table anchor is a solid corner, e.g. bun01_8 (1,2) -> house cell (2,3)).
        private static int CheckBunHouses(LoadedMapData map, int seed)
        {
            if (map.ObjectiveCells.Count < 2) return 0;
            var sim = new Rule1BattleSimulation();
            sim.Initialize(Begin(seed, 2, 1), map, 1, false);
            Assert(sim.UsesNativeBunObjective && sim.BunBases.Count == 2, "rule 3 map did not build two bun houses");
            foreach (var house in sim.BunBases)
            {
                GridCell anchor = house.AnchorCell, cell = house.TriggerCell;
                bool inFootprint = cell.Row >= anchor.Row && cell.Row <= anchor.Row + 2 && cell.Col >= anchor.Col && cell.Col <= anchor.Col + 2;
                Assert(inFootprint && sim.Map.GetCell(cell.Row, cell.Col).PlayerPassable(BattleDirection.None),
                    $"team {house.TeamId} bun house (anchor {anchor.Row},{anchor.Col}) resolved to ({cell.Row},{cell.Col}), which a player cannot enter");
            }
            return sim.BunBases.Count;
        }

        private static GameBeginData Begin(int seed, int players, ushort arbitrator)
        {
            var begin = new GameBeginData
            {
                GameId = (uint)(1000 + seed), MapId = 201, SpawnSeed = (uint)(seed * 7919 + 13), ItemSeed = (uint)(seed * 104729 + 7),
                ArbitratorPlayerId = arbitrator, GameTimeMs = 240_000
            };
            for (int i = 0; i < players; i++)
                begin.Players.Add(new PlayerGameInfoData { PlayerId = (ushort)(i + 1), RoleId = (byte)(i % 4 + 1), TeamId = (byte)(i + 1) });
            begin.NewItems.Add(new GameItemTypeData { ItemId = 1, Quantity = 4 });
            begin.NewItems.Add(new GameItemTypeData { ItemId = 2, Quantity = 4 });
            begin.NewItems.Add(new GameItemTypeData { ItemId = 3, Quantity = 3 });
            begin.NewItems.Add(new GameItemTypeData { ItemId = 109, Quantity = 1 });
            begin.NewItems.Add(new GameItemTypeData { ItemId = 104, Quantity = 1 });
            return begin;
        }

        private static BattleDirection Script(int step, int salt)
        {
            // Deterministic input: hold a direction for 12..35 steps, sometimes release.
            int phase = (step / (12 + (salt % 24))) + salt;
            switch (phase % 6)
            {
                case 0: return BattleDirection.Right;
                case 1: return BattleDirection.Down;
                case 2: return BattleDirection.Left;
                case 3: return BattleDirection.Up;
                case 4: return BattleDirection.None;
                default: return (phase & 1) == 0 ? BattleDirection.Right : BattleDirection.Left;
            }
        }

        private static void CheckInvariants(Rule1BattleSimulation sim, string where)
        {
            int maxX = sim.Map.Width * Rule1BattleSimulation.CellSizePixels, maxY = sim.Map.Height * Rule1BattleSimulation.CellSizePixels;
            foreach (var a in sim.Actors)
            {
                Assert(a.PosX >= 0 && a.PosY >= 0 && a.PosX < maxX && a.PosY < maxY,
                    $"{where}: actor {a.PlayerId} left the map at ({a.PosX},{a.PosY})");
                Assert(!float.IsNaN(a.VisualOffsetX) && !float.IsNaN(a.VisualOffsetY), $"{where}: NaN visual offset");
            }
            foreach (var b in sim.Bombs)
                Assert(sim.Map.InBounds(b.Cell.Row, b.Cell.Col), $"{where}: bomb outside the map at {b.Cell}");
        }

        private static int RunOffline(LoadedMapData map, OfflinePracticeMode mode, int seed)
        {
            var sim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            sim.Initialize(Begin(seed, 4, 1), map, 1, false);
            sim.ConfigureOfflineScenario(mode);
            var bots = new List<LocalBattleAiBot>();
            for (ushort pid = 2; pid <= 4; pid++) bots.Add(new LocalBattleAiBot(pid, seed * 31 + pid));
            sim.Step(3000, BattleDirection.None, false);
            int steps = 0;
            for (int step = 0; step < 600 && !sim.IsFinished; step++, steps++)
            {
                for (int b = 0; b < bots.Count; b++)
                {
                    var (dir, bomb) = bots[b].Decide(sim);
                    sim.StepOfflineBot((ushort)(b + 2), 25, dir, bomb);
                }
                sim.Step(25, Script(step, seed), step % 37 == 5);
                if (step % 16 == 0) CheckInvariants(sim, $"offline {mode} step {step}");
            }
            CheckInvariants(sim, $"offline {mode} end");
            return steps;
        }

        private static int RunOnlinePair(LoadedMapData map, int seed, ref int moveSamples, out bool concludedEarly)
        {
            concludedEarly = false;
            var begin = Begin(seed, 2, 1);
            var a = new Rule1BattleSimulation();
            var b = new Rule1BattleSimulation();
            a.Initialize(begin, map, 1, false);
            b.Initialize(begin, map, 2, false);
            a.Step(3000, BattleDirection.None, false);
            b.Step(3000, BattleDirection.None, false);
            var pending = new Queue<(int due, uint schema, byte[] body)>();
            int steps = 0;
            long errorSum = 0;
            int samples = 0;
            for (int step = 0; step < 400; step++, steps++)
            {
                // Movement-only walk: no bombs, so the scripted actor cannot trap itself and end the comparison.
                a.Step(25, Script(step, seed + 3), false);
                if (a.IsFinished)
                {
                    concludedEarly = true;
                    break;
                }
                foreach (var ev in a.OutgoingPeerEvents)
                {
                    pending.Enqueue((step + 2, ev.schemaId, ev.body));
                    if (ev.schemaId == GameEventSchemas.PlayerMove) moveSamples++;
                }
                while (pending.Count > 0 && pending.Peek().due <= step)
                {
                    var m = pending.Dequeue();
                    b.ApplyRemoteMessage(1, m.schema, m.body);
                }
                b.Step(25, BattleDirection.None, false);
                if (step % 16 == 0)
                {
                    CheckInvariants(a, $"online sender step {step}");
                    CheckInvariants(b, $"online receiver step {step}");
                }
                var local = a.LocalActor;
                var remote = b.GetActor(1);
                if (local.State == ActorLifeState.Active && remote.State == ActorLifeState.Active)
                {
                    errorSum += Math.Abs(local.PosX - remote.PosX) + Math.Abs(local.PosY - remote.PosY);
                    samples++;
                }
            }
            if (samples > 50)
            {
                double mean = (double)errorSum / samples;
                Assert(mean <= 8.0, $"online receiver drifted from the sender on a real map (mean error {mean:F1}px over {samples} steps)");
            }
            return steps;
        }
    }
}
