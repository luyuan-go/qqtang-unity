using System;
using System.Collections.Generic;
using System.Linq;
using Qqtang.Core.Battle;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Tests
{
    /// <summary>Judged rounds: the server only forwards, every client runs the same referee.</summary>
    internal static class BattleJudgeTests
    {
        private const ushort JudgeId = Rule1BattleSimulation.JudgePlayerId;

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception($"Assertion failed: {message}");
        }

        public static void RunAll(Action<string> pass)
        {
            TestJudgeDecidesWithoutAPlayer();
            pass("Judge without a local player: bubbles burst and air runs out by its word alone, rules 7/8 and 3 are closed, a Boss walks, forged verdicts are dropped");
            TestAirDrops();
            pass("Air drops: burnt items return with the due supply, one bird in 30 s, native landing time, 64/32 limits, nothing sent twice, the screen is told the true path and landing");
        }

        private static LoadedMapData OpenMap(int width, int height, uint rule)
        {
            var map = new LoadedMapData { MapId = 1, NativeRule = rule, Width = (ushort)width, Height = (ushort)height, Cells = new BattleCell[width * height] };
            for (int i = 0; i < map.Cells.Length; i++)
                map.Cells[i] = new BattleCell { Collision = CellCollision.Open, FlamePassable = true };
            return map;
        }

        private static GameBeginData Begin(int players = 2)
        {
            var begin = new GameBeginData { GameId = 9, MapId = 1, SpawnSeed = 5, ItemSeed = 6, ArbitratorPlayerId = 1, GameTimeMs = 240_000 };
            for (ushort p = 1; p <= players; p++)
                begin.Players.Add(new PlayerGameInfoData { PlayerId = p, RoleId = (byte)p, TeamId = (byte)(1 + (p - 1) % 2) });
            return begin;
        }

        private static RoundEntry Said(uint stamp, ushort from, ushort schema, byte[] body) =>
            new RoundEntry { Stamp = stamp, From = from, Schema = schema, Body = body };

        private static byte[] Hit(ushort player, uint time, int x = 100, int y = 100) =>
            new PlayerExplodedMessage { PlayerId = player, ClientTime = time, PosX = (ushort)x, PosY = (ushort)y }.Marshal();

        private static void TestJudgeDecidesWithoutAPlayer()
        {
            // 1. Running out of air: the trapped player's own screen waits, the judge counts from the hit itself.
            var said = new List<(ushort schema, byte[] body)>();
            var judge = new BattleJudge(Begin(), OpenMap(15, 13, 1), false, (s, b) => said.Add((s, b)));
            var screen = new Rule1BattleSimulation();
            screen.Initialize(Begin(), OpenMap(15, 13, 1), 1, false, judged: true);
            while (screen.ElapsedMs < 4000) screen.Step(25, BattleDirection.None, false);
            judge.AdvanceTo(4000);
            foreach (var actor in new[] { screen.LocalActor, judge.Sim.GetActor(1) }) actor.BasicPickupDelta[0] = 2;
            screen.ApplyRemoteMessage(2, GameEventSchemas.PlayerUseBomb, new PlayerUseBombMessage
            {
                PlayerId = 2, ClientTime = 1000, BombId = 1, Row = (byte)screen.LocalActor.CurrentCell.Row,
                Column = (byte)screen.LocalActor.CurrentCell.Col, Power = 2
            }.Marshal());
            // The judge runs on this very machine, so no word of it can get lost: until it speaks the bubble stays, however late.
            while (screen.ElapsedMs < 6000) screen.Step(25, BattleDirection.None, false);
            Assert(screen.Bombs.Count == 1 && screen.LocalActor.State == ActorLifeState.Active, "in a judged round a screen must not let a bubble burst by itself");
            var burst = new BombExplodeMessage { PlayerId = JudgeId, ClientTime = 6000 };
            byte row = (byte)screen.LocalActor.CurrentCell.Row, column = (byte)screen.LocalActor.CurrentCell.Col;
            burst.Bombs.Add(new ExplodedBombEntry { PlayerId = 2, ClientTime = 1000, BombId = 1, Row = row, Column = column, RowMin = row, RowMax = row, ColumnMin = column, ColumnMax = column });
            screen.ApplyRemoteMessage(JudgeId, GameEventSchemas.NotifyBombExplode, burst.Marshal());
            screen.Step(25, BattleDirection.None, false);
            var report = screen.OutgoingPeerEvents.Single(e => e.schemaId == GameEventSchemas.PlayerBeExploded);
            uint hitAt = PlayerExplodedMessage.Parse(report.body).ClientTime;
            judge.Apply(Said(hitAt + 100, 1, (ushort)report.schemaId, report.body));
            for (uint t = 0; t < 7000; t += 25)
            {
                screen.Step(25, BattleDirection.None, false);
                Assert(!screen.OutgoingPeerEvents.Concat(screen.OutgoingTcpEvents.Select(e => ((uint)e.schemaId, e.body)))
                    .Any(e => e.Item1 == GameEventSchemas.NotifyPlayerDie), "the trapped player must not declare its own death in a judged round");
            }
            Assert(screen.LocalActor.State == ActorLifeState.Trapped, "the screen waits for the judge");
            judge.AdvanceTo(hitAt + screen.LocalActor.OxygenMs - 25);
            Assert(judge.Sim.GetActor(1).State == ActorLifeState.Trapped, "air ended early");
            judge.AdvanceTo(hitAt + screen.LocalActor.OxygenMs + 25);
            var death = said.Single(v => v.schema == GameEventSchemas.NotifyPlayerDie);
            Assert(PlayerDeathMessage.Parse(death.body).Items.Count == 2, "the judge lists what the victim drops");
            screen.ApplyRemoteMessage(JudgeId, death.schema, death.body);
            Assert(screen.LocalActor.State == ActorLifeState.Dead && screen.Pickups.Count(p => !p.Consumed) == 2, "the verdict closes it on the screen");
            judge.AdvanceTo(hitAt + 30_000);
            Assert(said.Count(v => v.schema == GameEventSchemas.NotifyPlayerDie) == 1, "one death, one verdict");

            // A box opens on every screen when it opens at the judge's, 500 ms after the burst, however late the word of it comes.
            foreach (var (hearsAt, opensAt) in new[] { (5025u, 5500u), (5400u, 5500u), (5800u, 5825u) })
            {
                var map = OpenMap(15, 13, 1);
                map.Cells[5 * 15 + 7] = new BattleCell { Collision = CellCollision.Breakable, Durability = 1, MapElementOccupied = true, MapElementId = 2001, ElementWidth = 1, ElementHeight = 1 };
                var watcher = new Rule1BattleSimulation();
                watcher.Initialize(Begin(), map, 1, false, judged: true);
                while (watcher.ElapsedMs < hearsAt) watcher.Step(25, BattleDirection.None, false);
                var broken = new BombExplodeMessage { PlayerId = JudgeId, ClientTime = 5000 };
                broken.MapElems.Add(new ExplodedMapElementEntry { MapElementId = 2001, Row = 5, Column = 7 });
                watcher.ApplyRemoteMessage(JudgeId, GameEventSchemas.NotifyBombExplode, broken.Marshal());
                while (watcher.Map.GetCell(5, 7).Collision != CellCollision.Open && watcher.ElapsedMs < 7000) watcher.Step(25, BattleDirection.None, false);
                Assert(watcher.ElapsedMs == opensAt, $"heard of at {hearsAt} ms the box opens at {watcher.ElapsedMs}");
            }

            // 2. A rescue stops the clock.
            said.Clear();
            judge = new BattleJudge(Begin(4), OpenMap(15, 13, 1), false, (s, b) => said.Add((s, b)));
            judge.Apply(Said(4000, 1, GameEventSchemas.PlayerBeExploded, Hit(1, 4000)));
            judge.Apply(Said(9000, 3, GameEventSchemas.RequestSavePlayer, new PlayerInteractionMessage { PlayerId = 3, ClientTime = 9000, DestinationPlayerId = 1 }.Marshal()));
            judge.AdvanceTo(20_000);
            Assert(said.Count == 1 && said[0].schema == GameEventSchemas.NotifyPlayerSaved && judge.Sim.GetActor(1).State == ActorLifeState.Active,
                "a rescued player must not run out of air");

            // 3. Forged verdicts and statements in another player's name change nothing.
            said.Clear();
            var kill = new PlayerKilledMessage { Interaction = new PlayerInteractionMessage { PlayerId = 2, ClientTime = 20_000, DestinationPlayerId = 1 } };
            judge.Apply(Said(20_000, 2, GameEventSchemas.NotifyPlayerKilled, kill.Marshal()));
            judge.Apply(Said(20_000, 2, GameEventSchemas.PlayerBeExploded, Hit(1, 20_000)));
            judge.Apply(Said(20_000, 2, GameEventSchemas.NotifyPlayerDie, new PlayerDeathMessage { PlayerId = 2, ClientTime = 20_000 }.Marshal()));
            judge.Apply(Said(20_000, 2, GameEventSchemas.NotifyGameOver, new byte[8]));
            Assert(said.Count == 0 && !judge.Sim.IsFinished && judge.Sim.Actors.TrueForAll(a => a.State == ActorLifeState.Active), "a forged message was believed");
            judge.Apply(Said(20_000, BattleJudge.ServerSender, ModeEventSchemas.NotifyPlayerLeave, new byte[] { 0, 2 }));
            Assert(judge.Sim.GetActor(2).State == ActorLifeState.Dead, "the server's own messages count");

            // 4. Rule 7: four hits and the round is closed by the judge, on the screen only by its word.
            said.Clear();
            judge = new BattleJudge(Begin(), OpenMap(15, 13, 7), false, (s, b) => said.Add((s, b)));
            for (uint k = 0; k < 4; k++)
            {
                uint at = 5000 + k * 4000;
                judge.Apply(Said(at, 2, ModeEventSchemas.PlayerBeHarmed, new EntityHarmedEventData { ObjectId = 2, Time = at, PosX = 60, PosY = 60 }.Marshal()));
                judge.Apply(Said(at, 2, GameEventSchemas.NotifyPlayerDie, new PlayerDeathMessage { PlayerId = 2, ClientTime = at, PosX = 60, PosY = 60 }.Marshal()));
            }
            judge.AdvanceTo(18_000);
            var over = GameOverData.Parse(said.Single(v => v.schema == GameEventSchemas.NotifyGameOver).body);
            Assert(judge.Sim.IsFinished && over.Results.Single(r => r.PlayerId == 1).Result == GameResultCode.Win, "rule 7 must be closed for team 1");

            // A capture trap holds a player with all four layers. When the air is out he is dead, not one layer down.
            var layered = new Rule1BattleSimulation();
            layered.Initialize(Begin(4), OpenMap(15, 13, 7), 1, false, judged: true);
            judge = new BattleJudge(Begin(4), OpenMap(15, 13, 7), false, (s, b) => layered.ApplyRemoteMessage(JudgeId, s, b));
            judge.Apply(Said(5000, 2, GameEventSchemas.PlayerBeExploded, Hit(2, 5000)));
            layered.ApplyRemoteMessage(2, GameEventSchemas.PlayerBeExploded, Hit(2, 5000));
            judge.AdvanceTo(15_000);
            Assert((judge.Sim.GetActor(2).State, layered.GetActor(2).State) == (ActorLifeState.Dead, ActorLifeState.Dead) &&
                   judge.Sim.GetActor(2).NativeHitPoints == layered.GetActor(2).NativeHitPoints, "rule 7: the judge's word about a death is the death itself");

            // 5. Rule 3 at its deadline.
            said.Clear();
            var bunMap = OpenMap(15, 13, 3);
            bunMap.ObjectiveCells.Add(new GridCell(0, 2));
            bunMap.ObjectiveCells.Add(new GridCell(12, 12));
            judge = new BattleJudge(Begin(), bunMap, false, (s, b) => said.Add((s, b)));
            judge.AdvanceTo(judge.Sim.RoundDurationMs + 25);
            Assert(judge.Sim.IsFinished && said.Last().schema == GameEventSchemas.NotifyGameOver, "rule 3 must be closed at its deadline");

            // 6. A Boss is walked by every client's own judge.
            var spawn = new BigEndianBuffer(64);
            spawn.WriteUInt32(1);          // one Boss: label, id, role, team, AI, row, column, HP, rate, bubble, power
            spawn.WriteUInt32(101); spawn.WriteUInt16(30_001); spawn.WriteByte(1); spawn.WriteByte(9); spawn.WriteUInt32(0);
            spawn.WriteUInt16(6); spawn.WriteUInt16(7); spawn.WriteUInt16(50); spawn.WriteUInt32(0); spawn.WriteUInt32(0); spawn.WriteUInt16(2);
            spawn.WriteUInt16(0); spawn.WriteUInt16(0); spawn.WriteUInt16(0); spawn.WriteUInt32(0); // no drops, outfits, skills, extra data
            spawn.WriteUInt32(4000);
            judge = new BattleJudge(Begin(), OpenMap(15, 13, 1), false, (s, b) => { });
            judge.Apply(Said(4000, BattleJudge.ServerSender, ModeEventSchemas.CreateNpcBoss, spawn.ToArray()));
            var boss = judge.Sim.Bosses.Single();
            int x = boss.PosX, y = boss.PosY;
            judge.AdvanceTo(6000);
            Assert(boss.PosX != x || boss.PosY != y, "the Boss stands still");
        }

        private static void TestAirDrops()
        {
            // pickup_dispatch_test.go TestVerifiedPickupDispatch...: 2400 + 200 ms in column 7, 3400 + 200 ms in column 2.
            foreach (var (col, delay) in new[] { (7, 2600u), (2, 3600u) })
            {
                var guest = new Rule1BattleSimulation();
                guest.Initialize(Begin(), OpenMap(15, 13, 1), 2, false);
                guest.SetElapsedMsForTest(30_000);
                var bird = new DispatchItemEventData { Time = 30_000 };
                bird.Items.Add(new DispatchedGameItem { ItemId = 3, Row = 5, Col = (byte)col });
                guest.ApplyRemoteMessage(1, GameEventSchemas.NotifyDispatchItem, bird.Marshal());
                while (guest.ElapsedMs < 30_000 + delay - 25) guest.Step(25, BattleDirection.None, false);
                Assert(guest.Pickups.Count == 0, $"column {col}: the item is still in the air");
                guest.Step(25, BattleDirection.None, false);
                Assert(guest.Pickups.Count(p => !p.Consumed && p.SceneId == 3) == 1, $"column {col}: the item has landed after {delay} ms");
            }

            // What the screen draws (FlyingPickups, PickupBirdAt) is what the rules do, whoever decides: the bird is above the column
            // when an item leaves it, and whoever walks into the cell gets the item from LandsAtMs on and not one step earlier.
            foreach (string who in new[] { "offline", "host", "judged", "guest" })
            {
                bool decides = who == "offline" || who == "host";
                Rule1BattleSimulation Sent(int n)
                {
                    var sim = new Rule1BattleSimulation { IsOfflineSoloMode = who == "offline" };
                    sim.Initialize(Begin(), OpenMap(15, 13, 1), (ushort)(decides ? 1 : 2), false, who == "judged");
                    sim.SetElapsedMsForTest(30_000 + 325 * (uint)n); // another path every time
                    if (decides)
                        for (int k = 0; k < 6; k++) sim.ScheduledPickups.Add(new ScheduledPickup { SceneId = 2, DueMs = 30_000 });
                    sim.Step(25, BattleDirection.None, false);
                    if (decides) return sim;
                    var bird = new DispatchItemEventData { Time = sim.ElapsedMs };
                    foreach (var (row, col) in new[] { (0, 0), (12, 14), (6, 7), (11, 1), (1, 13), (7, 7) })
                        bird.Items.Add(new DispatchedGameItem { ItemId = 2, Row = (byte)row, Col = (byte)col });
                    sim.ApplyRemoteMessage(who == "judged" ? JudgeId : (ushort)1, GameEventSchemas.NotifyDispatchItem, bird.Marshal());
                    return sim;
                }
                for (int i = 0; i < 6; i++)
                {
                    var sim = Sent(i);
                    uint sentAt = sim.PickupBirdSentAtMs;
                    Assert(sentAt == sim.ElapsedMs && sim.FlyingPickups.Count == 6, $"{who}: the bird has just set off with six items");
                    FlyingPickup item = sim.FlyingPickups[i];
                    string what = $"{who}, item {i} to row {item.Cell.Row} column {item.Cell.Col}";
                    sim.PickupBirdAt(item.DropsAtMs - sentAt, out float x, out _);
                    Assert(x == (item.Cell.Col + 1) * 40, $"{what}: the bird lets go of it at x = {x}");
                    sim.PickupBirdAt(item.DropsAtMs + 25 - sentAt, out _, out float y);
                    int rows = Math.Abs((int)((y + 0.001f) / 40) - item.Cell.Row);
                    Assert(item.LandsAtMs - item.DropsAtMs == (who == "guest" ? 200 : 25 + 100 * rows), $"{what}: {item.LandsAtMs - item.DropsAtMs} ms for {rows} rows");
                    uint got = 0;
                    while (got == 0 && sim.ElapsedMs < sentAt + 10_000)
                    {
                        bool fromRight = item.Cell.Col == 0;
                        sim.LocalActor.PosX = item.Cell.Col * 40 + (fromRight ? 40 : -1);
                        sim.LocalActor.PosY = item.Cell.Row * 40 + 20;
                        sim.Step(25, fromRight ? BattleDirection.Left : BattleDirection.Right, false);
                        if (sim.OutgoingPeerEvents.Any(e => e.schemaId == (decides ? GameEventSchemas.NotifyPlayerGetItem : GameEventSchemas.RequestGetItem))) got = sim.ElapsedMs;
                    }
                    Assert(got == item.LandsAtMs, $"{what}: drawn to land at {item.LandsAtMs}, picked up at {got}");
                }
            }

            // While one item is on its way to a cell another there is picked up or burns. In a judged round only that one is gone;
            // if none lies there, it was the one on its way, and this screen is a little behind. Behind another host both go, as in
            // the reference (ApplyVerifiedPickupAt, ApplyVerifiedItemDestruction).
            foreach (bool burns in new[] { false, true })
                foreach (var (judged, lying, left) in new[] { (true, true, 1), (true, false, 0), (false, true, 0) })
                {
                    ushort host1 = judged ? JudgeId : (ushort)1;
                    var guest = new Rule1BattleSimulation();
                    guest.Initialize(Begin(), OpenMap(15, 13, 1), 2, false, judged);
                    guest.SetElapsedMsForTest(30_000);
                    var bird = new DispatchItemEventData { Time = 30_000 };
                    bird.Items.Add(new DispatchedGameItem { ItemId = 3, Row = 5, Col = 7 });
                    guest.ApplyRemoteMessage(host1, GameEventSchemas.NotifyDispatchItem, bird.Marshal());
                    if (lying) guest.Pickups.Add(new FieldPickup { SceneId = 3, Cell = new GridCell(5, 7) });
                    var burnt = new ItemsExplodedEventData { PlayerId = host1, Time = 31_000 };
                    burnt.Items.Add((3, 5, 7));
                    if (burns) guest.ApplyRemoteMessage(host1, ModeEventSchemas.NotifyItemExploded, burnt.Marshal());
                    else guest.ApplyRemoteMessage(host1, GameEventSchemas.NotifyPlayerGetItem, new PlayerItemEventMessage { PlayerId = 1, ClientTime = 31_000, ItemId = 3, PosX = 300, PosY = 220 }.Marshal());
                    while (guest.ElapsedMs < 35_000) guest.Step(25, BattleDirection.None, false);
                    Assert(guest.Pickups.Count(p => !p.Consumed) == left, $"below one in the air an item {(burns ? "burns" : "is picked up")} (judged: {judged}, lying: {lying}): {guest.Pickups.Count(p => !p.Consumed)} left");
                }

            // TestDestroyedVisiblePickupReturnsThroughNativeBirdQueue, and both sides of the message.
            var begin = Begin();
            var host = new Rule1BattleSimulation();
            host.Initialize(begin, OpenMap(15, 13, 1), 1, false);
            var peer = new Rule1BattleSimulation();
            peer.Initialize(begin, OpenMap(15, 13, 1), 2, false);
            foreach (var sim in new[] { host, peer })
            {
                sim.SetElapsedMsForTest(5000);
                sim.Pickups.Add(new FieldPickup { SceneId = 2, Cell = new GridCell(6, 8) });
                sim.FieldObjects.Add(new BattleFieldObject { Id = 90, ActionId = 42, Cell = new GridCell(6, 6) });
                sim.ScheduledPickups.Add(new ScheduledPickup { SceneId = 1, DueMs = 60_000 });
            }
            var bomb = new PlayerUseBombMessage { PlayerId = 2, ClientTime = 5000, BombId = 1, Row = 6, Column = 7, Power = 2 }.Marshal();
            host.ApplyRemoteMessage(2, GameEventSchemas.PlayerUseBomb, bomb);
            var birds = new List<DispatchItemEventData>();
            uint landed = 0;
            while (host.ElapsedMs < 130_000)
            {
                host.Step(25, BattleDirection.None, false);
                foreach (var (schema, body) in host.OutgoingPeerEvents)
                {
                    if (schema == GameEventSchemas.NotifyDispatchItem) birds.Add(DispatchItemEventData.Parse(body));
                    peer.ApplyRemoteMessage(1, schema, body);
                }
                peer.Step(25, BattleDirection.None, false);
                if (landed == 0 && host.ElapsedMs > 20_000 && host.Pickups.Any(p => !p.Consumed)) landed = host.ElapsedMs;
            }
            Assert(birds.Count == 2 && birds[0].Time == 30_000 && birds[1].Time == 60_000, "one bird for the burnt items at 30 s, one for the due supply at 60 s: " + string.Join(",", birds.Select(b => b.Time)));
            Assert(birds[0].Items.Select(i => i.ItemId).OrderBy(i => i).SequenceEqual(new uint[] { 2, 42 }) && birds[0].DelayedItems.Count == 0, "the burnt item and the burnt banana peel come back");
            Assert(birds[1].Items.Count == 0 && birds[1].DelayedItems.Single().ItemId == 1 && birds[1].DelayedItems[0].DispatchTime == 60_000, "timed supply travels in the second list with its due time");
            Assert(landed > 30_000 && landed <= 30_000 + 4000 + 25 + 1200, $"landed at {landed}");
            foreach (var sim in new[] { host, peer })
            {
                Assert(sim.ScheduledPickups.Count == 0, "a sent item leaves the waiting list on every client");
                Assert(sim.Pickups.Count(p => !p.Consumed) == 2 && sim.FieldObjects.Count(f => f.ActionId == 42 && f.OwnerId == 0) == 1, "two items and one ownerless banana peel are on the ground");
            }

            // TestScheduledSupplySharesBatchCapAndRetriesUnsentItems.
            Rule1BattleSimulation Crowded(Func<int, int, bool> open)
            {
                var map = OpenMap(15, 13, 1);
                for (int i = 0; i < map.Cells.Length; i++)
                    if (!open(i / 15, i % 15)) map.Cells[i].Collision = CellCollision.Solid;
                var sim = new Rule1BattleSimulation();
                sim.Initialize(Begin(), map, 1, false);
                foreach (var a in sim.Actors) { a.PosX = 20; a.PosY = 20; }
                for (int n = 0; n < 10; n++) sim.ScheduledPickups.Add(new ScheduledPickup { SceneId = 2, DueMs = 60_000 });
                sim.SetElapsedMsForTest(59_975);
                return sim;
            }
            DispatchItemEventData Next(Rule1BattleSimulation sim)
            {
                sim.Step(25, BattleDirection.None, false);
                var e = sim.OutgoingPeerEvents.FirstOrDefault(x => x.schemaId == GameEventSchemas.NotifyDispatchItem);
                return e.body == null ? null : DispatchItemEventData.Parse(e.body);
            }
            var few = Crowded((r, c) => r == 5 && c >= 1 && c <= 7);
            var first = Next(few);
            Assert(first.DelayedItems.Count == 7 && few.ScheduledPickups.Count == 3, "seven free cells take seven of ten; the other three wait");
            few.SetElapsedMsForTest(89_950);
            Assert(Next(few) == null, "the next bird is not due yet");
            var none = Crowded((r, c) => false);
            Assert(Next(none).DelayedItems.Count == 0 && none.ScheduledPickups.Count == 10, "without a free cell nothing is lost");
        }
    }
}
