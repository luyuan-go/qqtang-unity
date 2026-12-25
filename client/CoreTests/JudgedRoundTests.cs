using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Qqtang.Core.Battle;
using Qqtang.Core.Protocol;
using Qqtang.Tools;

namespace Qqtang.Core.Tests
{
    /// <summary>
    /// Whole rounds over a simulated network that loses, delays and reorders datagrams. The server's part is written out
    /// here once more in its smallest form (the real one: server/internal/server/probe/judged_round.go).
    /// </summary>
    internal static class JudgedRoundTests
    {
        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception($"Assertion failed: {message}");
        }

        public static void RunAll(Action<string> pass, string mapsDir)
        {
            pass("Judged rounds over a bad network: " + TestFourPlayers(mapsDir));
            TestPushes();
            pass("Judged round: one box pushed from both sides, two boxes into one cell, a box to where a bubble burst: all end up with the judge's");
            pass("Judged rounds: " + TestNonsenseFromOnePlayer());
            pass("Review of stored rounds: " + TestReviewFindsTheCheater());
        }

        /// <summary>What player 4's client is like; the others are honest.</summary>
        private enum PlayerFour { Honest, SendsNonsense, Cheats }

        internal sealed class Server
        {
            internal sealed class Seat
            {
                public ushort Id;
                public byte[] Key;
                public uint Acked, Taken;
                public bool Repeat;
                public double HeardAt = double.MinValue;
            }

            public readonly List<RoundEntry> Record = new List<RoundEntry>();
            public readonly List<Seat> Seats = new List<Seat>();

            public void OnDatagram(byte[] data, double now)
            {
                var r = new BigEndianReader(data);
                Assert(r.ReadByte() == 'Q' && r.ReadByte() == 'R', "client datagram header");
                byte kind = r.ReadByte();
                Assert(kind == 1 || kind == 3, "client datagram kind");
                byte[] key = r.ReadBytes(JudgedRound.KeyLength);
                var seat = Seats.Single(s => s.Key.SequenceEqual(key));
                seat.HeardAt = now;
                seat.Repeat = kind == 3;
                seat.Acked = Math.Max(seat.Acked, r.ReadUInt32());
                uint number = r.ReadUInt32();
                for (int n = r.ReadByte(); n > 0; n--, number++)
                {
                    ushort schema = r.ReadUInt16();
                    byte[] body = r.ReadBytes(r.ReadUInt16());
                    if (number != seat.Taken + 1) continue;
                    seat.Taken = number;
                    Record.Add(new RoundEntry { Stamp = (uint)now, From = seat.Id, Schema = schema, Body = body });
                }
            }

            /// <summary>One datagram, or after "something is missing" up to four that go on from the last confirmed message.</summary>
            public IEnumerable<byte[]> DatagramsFor(Seat seat, double now)
            {
                int first = (int)seat.Acked;
                if (!seat.Repeat) while (first < Record.Count && Record[first].Stamp + 60 < now) first++;
                for (int n = seat.Repeat ? 4 : 1; n > 0; n--)
                {
                    yield return DatagramFrom(ref first, seat, now);
                    if (first == Record.Count) break;
                }
                seat.Repeat = false;
            }

            private byte[] DatagramFrom(ref int first, Seat seat, double now)
            {
                var entries = new BigEndianBuffer(256);
                int count = 0, start = first;
                uint until = (uint)now;
                for (int i = first; i < Record.Count; i++, first++)
                {
                    if (count == 255 || count > 0 && entries.Length + 10 + Record[i].Body.Length > 1080) { until = Record[i - 1].Stamp; break; }
                    entries.WriteUInt32(Record[i].Stamp);
                    entries.WriteUInt16(Record[i].From);
                    entries.WriteUInt16(Record[i].Schema);
                    entries.WriteUInt16((ushort)Record[i].Body.Length);
                    entries.WriteBytes(Record[i].Body);
                    count++;
                }
                var w = new BigEndianBuffer(32 + entries.Length);
                w.WriteByte((byte)'Q'); w.WriteByte((byte)'R'); w.WriteByte(2);
                w.WriteBytes(seat.Key);
                w.WriteUInt32(until);
                w.WriteUInt32((uint)start + 1);
                w.WriteByte((byte)count);
                w.WriteBytes(entries.ToArray());
                return w.ToArray();
            }
        }

        private sealed class Client
        {
            public ushort Id;
            public int DelayMs;
            public double Start, NextFrame, LastSent;
            public Rule1BattleSimulation Screen = new Rule1BattleSimulation();
            public JudgedRound Round;
            public LocalBattleAiBot Bot;
            public Random Nonsense;
        }

        internal static long Hash(Rule1BattleSimulation s)
        {
            long h = s.ElapsedMs;
            void Add(long v) => h = unchecked((h ^ v) * 1099511628211L + 7);
            foreach (var a in s.Actors)
                foreach (long v in new long[] { a.PlayerId, (long)a.State, a.PosX, a.PosY, a.BombCapacity, a.BombPower, a.SpeedRate, a.KillCount, a.RescueCount, a.NativeHitPoints, a.TreasureScore })
                    Add(v);
            foreach (var p in s.Pickups) { Add(p.SceneId); Add(p.Cell.Row * 100 + p.Cell.Col); Add((p.Hidden ? 1 : 0) + (p.Consumed ? 2 : 0)); }
            foreach (var b in s.Bombs) { Add(b.OwnerId); Add(b.Cell.Row * 100 + b.Cell.Col); Add(b.ExplodeAtMs); Add(b.Power); }
            foreach (var c in s.Map.Cells) { Add((long)c.Collision); Add(c.Durability); Add(c.RetireAtMs); Add(c.MapElementId); }
            return h;
        }

        /// <summary>Empty when the screen shows what the judge knows.</summary>
        /// <param name="atRest">Nobody has moved for a while, so all must also stand in the same places. On the move everybody sees himself first.</param>
        internal static string Compare(Rule1BattleSimulation judge, Rule1BattleSimulation screen, bool atRest)
        {
            foreach (var a in judge.Actors)
            {
                var b = screen.GetActor(a.PlayerId);
                if (a.State != b.State) return $"player {a.PlayerId}: judge {a.State}, screen {b.State}";
                if ((a.BombCapacity, a.BombPower, a.SpeedRate, a.KillCount, a.RescueCount, a.NativeHitPoints, a.TreasureScore) !=
                    (b.BombCapacity, b.BombPower, b.SpeedRate, b.KillCount, b.RescueCount, b.NativeHitPoints, b.TreasureScore)) return $"player {a.PlayerId}: attributes differ";
                if (atRest && a.State is ActorLifeState.Active or ActorLifeState.Trapped && (a.PosX, a.PosY) != (b.PosX, b.PosY)) return $"player {a.PlayerId} stands at {a.PosX},{a.PosY} for the judge, at {b.PosX},{b.PosY} on the screen";
            }
            string Lying(Rule1BattleSimulation s) => string.Join(";", s.Pickups.Where(p => !p.Consumed).Select(p => (p.Cell.Row, p.Cell.Col, p.SceneId, p.Hidden)).OrderBy(x => x));
            if (Lying(judge) != Lying(screen)) return $"items: judge {Lying(judge)}, screen {Lying(screen)}";
            for (int c = 0; c < judge.Map.Cells.Length; c++)
                if (judge.Map.Cells[c].Collision != screen.Map.Cells[c].Collision || judge.Map.Cells[c].MapElementId != screen.Map.Cells[c].MapElementId) return $"map cell {c / judge.Map.Width},{c % judge.Map.Width}";
            return "";
        }

        /// <summary>Pillars, breakable boxes with items in them, a third of the boxes can be pushed.</summary>
        internal static LoadedMapData BoxMap(uint rule, int seed)
        {
            const int w = 15, h = 13;
            var rng = new Random(seed);
            var map = new LoadedMapData { MapId = 1, NativeRule = rule, Width = w, Height = h, Cells = new BattleCell[w * h] };
            foreach (var (row, col) in new[] { (0, 0), (12, 14) }) map.SpawnGroupA.Add(new GridCell(row, col));
            foreach (var (row, col) in new[] { (0, 14), (12, 0) }) map.SpawnGroupB.Add(new GridCell(row, col));
            for (int i = 0; i < map.Cells.Length; i++)
            {
                var cell = new GridCell(i / w, i % w);
                bool corner = (cell.Row < 2 || cell.Row > h - 3) && (cell.Col < 2 || cell.Col > w - 3);
                if (cell.Row % 2 == 1 && cell.Col % 2 == 1)
                    map.Cells[i] = new BattleCell { Collision = CellCollision.Solid };
                else if (!corner && rng.Next(100) < 45)
                {
                    map.Cells[i] = new BattleCell
                    {
                        Collision = CellCollision.Breakable, Durability = 1, MapElementOccupied = true, MapElementId = 2001, ElementWidth = 1, ElementHeight = 1,
                        ElementAnchorRow = (short)cell.Row, ElementAnchorCol = (short)cell.Col, Pushable = rng.Next(3) == 0
                    };
                    map.HiddenItemCells.Add(cell);
                }
                else map.Cells[i] = new BattleCell { Collision = CellCollision.Open, FlamePassable = true };
            }
            if (rule == 3) { map.ObjectiveCells.Add(new GridCell(0, 2)); map.ObjectiveCells.Add(new GridCell(12, 12)); }
            return map;
        }

        internal static GameBeginData Begin(int seed, int players = 4)
        {
            var begin = new GameBeginData { GameId = 7, MapId = 1, SpawnSeed = (uint)(77 + seed), ItemSeed = (uint)(991 + seed), ArbitratorPlayerId = 1, GameTimeMs = 240_000 };
            for (ushort p = 1; p <= players; p++)
                begin.Players.Add(new PlayerGameInfoData { PlayerId = p, RoleId = (byte)p, TeamId = (byte)(1 + (p - 1) % 2) });
            foreach (uint item in new uint[] { 1, 2, 3, 45 }) begin.NewItems.Add(new GameItemTypeData { ItemId = item, Quantity = 12 });
            return begin;
        }

        private sealed class Outcome
        {
            public string Name, Fault = "", Suspected = ""; // an honest player suspected by the review
            public int Messages, Facts, Denied, Corrected; // cells of honest players' screens that their judges had to put right
            public double Bytes;
            public List<Finding> Findings;
        }

        private static Outcome Play(string name, LoadedMapData map, int seed, double endMs, PlayerFour four, bool anyNetwork = false)
        {
            var rng = new Random(1000 + seed);
            var outcome = new Outcome { Name = name };
            var begin = Begin(seed);
            var server = new Server();
            var network = new PriorityQueue<Action, (double, long)>();
            long order = 0;
            int[] delays = { 15, 40, 60, 90 };
            double lost = 0.05, hangAt = 20_000, hangMs = 5_000, lateMs = 1500; // lateMs: takes long to load the map
            int hangs = 1, late = 3;
            if (anyNetwork)
            {
                for (int i = 0; i < 4; i++) delays[i] = rng.Next(5, 151);
                (lost, hangAt, hangMs, lateMs) = (rng.Next(11) / 100.0, rng.Next(5_000, 35_000), rng.Next(8_000), rng.Next(3_000));
                (hangs, late) = (rng.Next(1, 5), rng.Next(1, 5));
            }
            var clients = new List<Client>();
            double t = 0;

            void Send(int delayMs, Action arrive)
            {
                if (rng.NextDouble() < lost) return;
                double at = t + delayMs + rng.Next(11) + (rng.NextDouble() < 0.02 ? 60 : 0); // some are overtaken by later ones
                network.Enqueue(arrive, (at, order++));
            }

            double saidAt = 0;
            bool news = false;
            void ServerSays()
            {
                if (t - saidAt < (news ? 10 : 25)) return; // at most every 10 ms, at least every 25 ms
                saidAt = t;
                news = false;
                foreach (var seat in server.Seats)
                {
                    if (t - seat.HeardAt > 1000) continue;
                    var c = clients[seat.Id - 1];
                    foreach (byte[] data in server.DatagramsFor(seat, t))
                    {
                        outcome.Bytes += data.Length + 28;
                        Send(c.DelayMs, () => c.Round.OnDatagram(data));
                    }
                }
            }

            for (ushort p = 1; p <= 4; p++)
            {
                var c = new Client { Id = p, DelayMs = delays[p - 1], Bot = new LocalBattleAiBot(p, seed), Nonsense = four == PlayerFour.SendsNonsense && p == 4 ? new Random(seed) : null };
                var key = new byte[JudgedRound.KeyLength];
                rng.NextBytes(key);
                server.Seats.Add(new Server.Seat { Id = p, Key = key });
                c.Screen.Initialize(begin, map, p, false, judged: true);
                c.Round = new JudgedRound(begin, map, false, c.Screen, key);
                c.Start = c.DelayMs + (p == late ? lateMs : 0);
                c.NextFrame = c.Start + rng.Next(16);
                clients.Add(c);
            }

            for (; t < endMs; t += 1)
            {
                while (network.TryPeek(out var arrive, out var due) && due.Item1 <= t) { network.Dequeue(); arrive(); }
                ServerSays();
                foreach (var c in clients)
                {
                    if (t < c.NextFrame) continue;
                    c.NextFrame = t + 16;
                    if (c.Id == hangs && t >= hangAt && t < hangAt + hangMs) continue; // this player's machine hangs
                    long clock = (long)(t - c.Start);
                    c.Round.Pump(clock);
                    // Neither the hang nor the late start may let the verdicts run ahead of the picture.
                    long ahead = (long)c.Round.Judge.Sim.ElapsedMs - c.Screen.ElapsedMs;
                    if (ahead > 250) outcome.Fault += $"at {t} ms the judge of {c.Id} is {ahead} ms ahead of the screen; ";
                    int steps = 0;
                    while (c.Screen.ElapsedMs + 25 <= clock + c.Round.ClockLeadMs && steps++ < 8)
                    {
                        var (move, bomb) = t > endMs - 8000 ? (BattleDirection.None, false) : c.Bot.Decide(c.Screen);
                        c.Screen.Step(25, move, bomb);
                        if (four == PlayerFour.Cheats && c.Id == 4) Cheat(c, outcome);
                        foreach (var (schema, body) in c.Screen.OutgoingPeerEvents) c.Round.Say(schema, body);
                        if (c.Nonsense != null && t < endMs - 8000) foreach (var (schema, body) in Nonsense(c.Nonsense, c.Id, c.Screen.ElapsedMs)) c.Round.Say(schema, body);
                        c.Screen.OutgoingPeerEvents.Clear();
                        c.Screen.OutgoingTcpEvents.Clear();
                    }
                    if (!c.Round.HasNews && t - c.LastSent < 33) continue;
                    c.LastSent = t;
                    byte[] data = c.Round.BuildDatagram();
                    Send(c.DelayMs, () =>
                    {
                        int before = server.Record.Count;
                        server.OnDatagram(data, t);
                        news |= server.Record.Count > before || server.Seats[c.Id - 1].Repeat;
                    });
                }
            }

            // Somebody who was not there reads the whole record afterwards and watches it, over the network and from the file.
            var viewer = new Client { Id = 0 };
            viewer.Screen.Initialize(begin, map, 0, false, judged: true);
            viewer.Round = new JudgedRound(begin, map, false, viewer.Screen, new byte[JudgedRound.KeyLength]);
            var last = new Server.Seat { Key = new byte[JudgedRound.KeyLength] };
            server.Seats.Add(last);
            while (viewer.Round.ServerMs < (uint)t)
            {
                server.OnDatagram(viewer.Round.BuildDatagram(), t);
                foreach (byte[] data in server.DatagramsFor(last, t)) viewer.Round.OnDatagram(data);
            }
            for (; viewer.Screen.ElapsedMs + 25 <= t; viewer.Screen.Step(25, BattleDirection.None, false)) viewer.Round.Pump((long)t);
            viewer.Round.Pump((long)t);
            clients.Add(viewer);
            var record = new RoundRecord { Begin = begin, LengthMs = (uint)t, Entries = server.Record };
            outcome.Findings = RoundReview.Of(record, map);
            var replay = new RoundReplay(record, map);
            replay.AdvanceTo((uint)t);
            clients.Add(new Client { Id = 0, Screen = replay.Screen, Round = replay.Round });

            // By now everybody has the whole record and knows the same.
            outcome.Messages = server.Record.Count;
            outcome.Facts = viewer.Round.Facts.Count;
            string Reports(Client c) => string.Join(" ", c.Round.Facts.Select(f => f.schema + ":" + Convert.ToHexString(f.body)));
            foreach (var c in clients)
            {
                c.Round.Judge.AdvanceTo((uint)t);
                if (Hash(c.Round.Judge.Sim) != Hash(viewer.Round.Judge.Sim)) outcome.Fault += $"the judge of {c.Id} differs from the replay; ";
                if (Reports(c) != Reports(viewer)) outcome.Fault += $"{c.Id} reports other facts than the replay; ";
                if (four != PlayerFour.Honest && c.Id == 4) continue;
                outcome.Corrected += c.Round.Corrected;
                if (c.Round.Judge.Sim.IsFinished) continue; // the screens play on until the server ends the round, which this one does not
                string diff = Compare(c.Round.Judge.Sim, c.Screen, atRest: true); // the last 8 seconds
                if (diff != "") outcome.Fault += $"screen of {c.Id}: {diff}; ";
            }
            foreach (var f in outcome.Findings)
                if (!f.MayBeJustLag && !(four != PlayerFour.Honest && f.PlayerId == 4)) outcome.Suspected += $"the review suspects {f.PlayerId} at {f.AtMs}: {f.Text}; ";
            return outcome;
        }

        /// <summary>Faster, stronger and with more bubbles than allowed, never trapped, and every two seconds an item from afar.</summary>
        private static void Cheat(Client c, Outcome outcome)
        {
            var me = c.Screen.LocalActor;
            me.SpeedRate = me.BombPower = 9;
            me.BombCapacity = 8;
            if (me.State == ActorLifeState.Trapped)
            {
                me.State = ActorLifeState.Active;
                c.Screen.OutgoingPeerEvents.RemoveAll(e => e.schemaId == GameEventSchemas.PlayerBeExploded);
                outcome.Denied++;
            }
            var far = c.Screen.Pickups.Find(p => !p.Hidden && !p.Consumed && Math.Abs(p.Cell.Row - me.CurrentCell.Row) + Math.Abs(p.Cell.Col - me.CurrentCell.Col) > 6);
            if (far == null || c.Screen.ElapsedMs % 2000 != 0) return;
            c.Screen.OutgoingPeerEvents.Add((GameEventSchemas.RequestGetItem, new PlayerItemEventMessage
            {
                PlayerId = c.Id, ClientTime = c.Screen.ElapsedMs, ItemId = far.SceneId, PosX = (ushort)(far.Cell.Col * 40 + 20), PosY = (ushort)(far.Cell.Row * 40 + 20)
            }.Marshal()));
        }

        private static string TestReviewFindsTheCheater()
        {
            var maps = new List<(string, LoadedMapData)>();
            foreach (uint rule in new uint[] { 1, 2, 5, 1, 2, 5 }) maps.Add(($"cheater, rule {rule}", BoxMap(rule, 70 + maps.Count)));
            var all = PlayAll(maps, 45_000, PlayerFour.Cheats);
            var kinds = new[] { FindingKind.TooFast, FindingKind.TooFar, FindingKind.TooStrong, FindingKind.TooMany };
            foreach (var round in all)
                foreach (var kind in kinds)
                    Assert(round.Findings.Any(f => f.PlayerId == 4 && f.Kind == kind), $"{round.Name}: the review misses {kind}");
            int denied = all.Sum(o => o.Denied), found = all.Sum(o => o.Findings.Count(f => f.PlayerId == 4 && f.Kind == FindingKind.InFire));
            Assert(found * 3 >= denied && denied > 0, $"the review finds only {found} of {denied} hits the cheater kept quiet about");

            // Rule 7: player 2 loses the last of four layers, which ends the round, and player 1 walks on until the server says so.
            // Rule 4: player 2 runs out of air, the judge puts him back on his start cell, and he hears of it three seconds late.
            foreach (uint rule in new uint[] { 7, 4 })
            {
                var honest = new RoundRecord { Begin = Begin(3, 2), LengthMs = 25_000 };
                for (uint at = 5000; at <= 17_000; at += 4000)
                    if (rule == 7)
                        foreach (var (schema, body) in new[] { (ModeEventSchemas.PlayerBeHarmed, new EntityHarmedEventData { ObjectId = 2, Time = at }.Marshal()), (GameEventSchemas.NotifyPlayerDie, new PlayerDeathMessage { PlayerId = 2, ClientTime = at }.Marshal()) })
                            honest.Entries.Add(new RoundEntry { Stamp = at, From = 2, Schema = schema, Body = body });
                    else if (at == 5000) honest.Entries.Add(new RoundEntry { Stamp = at, From = 2, Schema = GameEventSchemas.PlayerBeExploded, Body = new PlayerExplodedMessage { PlayerId = 2, ClientTime = at }.Marshal() });
                var back = new PlayerReliveEventData { ClientTime = 25_000 };
                var judge = new BattleJudge(honest.Begin, BoxMap(rule, 3), false, (schema, body) => { if (schema == ExtendedGameEventSchemas.NotifyPlayerRelive) back = PlayerReliveEventData.Parse(body); });
                foreach (var hit in honest.Entries) judge.Apply(hit);
                judge.AdvanceTo(25_000);
                Assert(judge.Sim.IsFinished == (rule == 7) && back.ClientTime < 25_000 == (rule == 4), $"rule {rule}: this round was to end early or to bring player 2 back");
                for (uint at = 3000; at < 25_000; at += 150)
                    foreach (var (p, x, y) in new[] { ((ushort)1, 100 + Math.Abs((int)(at / 150 % 20) - 10) * 15, 20), at < back.ClientTime + 3000 ? ((ushort)2, 500, 500) : ((ushort)2, back.Col * 40 + 20, back.Row * 40 + 20) })
                    {
                        var here = new PlayerMoveSequenceData { Sequence = (ushort)(at / 150), TimeStamp = at, CurrentPosX = (ushort)x, CurrentPosY = (ushort)y, CornerPosX = (ushort)x, CornerPosY = (ushort)y, EndPosX = (ushort)x, EndPosY = (ushort)y };
                        honest.Entries.Add(new RoundEntry { Stamp = at + 30, From = p, Schema = GameEventSchemas.PlayerMove, Body = new PlayerMoveMessage { PlayerId = p, Entries = { new PlayerMoveEntryData { PlayerId = p, Move = here } } }.Marshal() });
                    }
                honest.Entries = honest.Entries.OrderBy(e => e.Stamp).ToList();
                var findings = RoundReview.Of(honest, BoxMap(rule, 3));
                Assert(findings.Count == 0, $"rule {rule}: two honest players are suspected {findings.Count} times: {string.Join("; ", findings.Take(3))}");
            }
            return $"in {all.Count} rounds it finds all the one cheater does ({string.Join(", ", kinds.Select(k => $"{k} {all.Average(o => o.Findings.Count(f => f.Kind == k)):F0}"))} times per round, " +
                   $"{found} of {denied} hits he kept quiet about), and nobody else is suspected, in no other round either";
        }

        private static List<Outcome> PlayAll(IReadOnlyList<(string name, LoadedMapData map)> maps, double endMs, PlayerFour four)
        {
            var all = new ConcurrentBag<Outcome>();
            Parallel.For(0, maps.Count, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) },
                i => all.Add(Play(maps[i].name, maps[i].map, i, endMs, four)));
            var bad = all.Where(o => o.Fault + o.Suspected != "").ToList();
            foreach (var o in bad.Take(3)) Console.WriteLine($"   {o.Name}: {o.Fault}{o.Suspected}");
            Assert(bad.Count == 0, $"{bad.Count} of {all.Count} rounds went apart");
            return all.ToList();
        }

        /// <summary>
        /// Any number of rounds, each with another map, other players and another network, in one of eight a client that sends
        /// nonsense. The seed of a round with something in it is printed: "--judged-soak 1 (seed)" plays it again.
        /// </summary>
        public static string Soak(int rounds, int firstSeed, string mapsDir)
        {
            uint[] rules = { 1, 2, 3, 4, 5, 6, 7, 8, 13 };
            var real = RealMaps(mapsDir);
            var parallel = new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) };
            int done = 0, apart = 0, corrected = 0, suspected = 0;
            string Result() => $"{done:N0} rounds of four players, seeds {firstSeed}..{firstSeed + done - 1}: {apart} went apart, " +
                               $"in {corrected} a screen was put right on the way, in {suspected} the review suspects an honest player";
            while (done < rounds)
            {
                int from = firstSeed + done, count = Math.Min(5000, rounds - done);
                Parallel.For(from, from + count, parallel, seed =>
                {
                    var pick = new Random(seed);
                    uint rule = rules[pick.Next(rules.Length)];
                    var (name, map) = real.Count > 0 && pick.Next(2) == 0 ? real[pick.Next(real.Count)] : ($"boxes, rule {rule}", BoxMap(rule, seed));
                    void Note(ref int counter, string what) { if (Interlocked.Increment(ref counter) <= 20) Console.WriteLine($"   seed {seed}, {name}: {what}"); }
                    Outcome o;
                    try { o = Play(name, map, seed, 45_000, pick.Next(8) == 0 ? PlayerFour.SendsNonsense : PlayerFour.Honest, anyNetwork: true); }
                    catch (Exception e) { o = new Outcome { Fault = e.ToString() }; }
                    if (o.Fault != "") Note(ref apart, o.Fault);
                    if (o.Corrected > 0) Note(ref corrected, $"{o.Corrected} cells put right");
                    if (o.Suspected != "") Note(ref suspected, o.Suspected);
                });
                done += count;
                Console.WriteLine($"[{DateTime.Now:MM-dd HH:mm:ss}] {Result()}");
                // Put right: after a hang the screen runs ahead of what it hears. Suspected: a lost datagram showed him a burst too late.
                Assert(apart == 0 && corrected <= done / 200 + 5 && suspected <= done / 500 + 5, $"at most 0, {done / 200 + 5} and {done / 500 + 5} may be: {Result()}");
            }
            return Result();
        }

        private static List<(string, LoadedMapData)> RealMaps(string mapsDir)
        {
            if (mapsDir == null || !Directory.Exists(mapsDir)) return new List<(string, LoadedMapData)>();
            var elements = MapDataLoader.LoadMapElementsPy(Path.Combine(mapsDir, "mapElem.py"));
            return Directory.GetFiles(mapsDir, "*.map").OrderBy(f => f, StringComparer.Ordinal).Select(f =>
            {
                try { return (Path.GetFileName(f), MapDataLoader.ParseMapBytes(1, File.ReadAllBytes(f), elements)); }
                catch { return (null, null); }
            }).Where(m => m.Item2 != null && m.Item2.SpawnGroupA.Count + m.Item2.SpawnGroupB.Count >= 4).ToList();
        }

        private static string TestFourPlayers(string mapsDir)
        {
            var maps = new List<(string, LoadedMapData)>();
            foreach (uint rule in new uint[] { 1, 1, 2, 3, 5, 7, 8 }) maps.Add(($"boxes, rule {rule}", BoxMap(rule, maps.Count)));
            var real = RealMaps(mapsDir);
            for (int i = 0; i < 17 && real.Count > 0; i++) maps.Add(real[i * real.Count / 17]);
            var all = PlayAll(maps, 45_000, PlayerFour.Honest);
            double seconds = all.Count * 4 * 45.0;
            return $"{all.Count} rounds of 4 players (round trip 30-180 ms, 5 % lost, some overtaken, one machine hangs 5 s, one starts late): " +
                   $"all judges, screens, reports and the replay agree; {all.Average(o => o.Messages):F0} messages and {all.Average(o => o.Facts):F0} facts per round, " +
                   $"{all.Sum(o => o.Bytes) / seconds / 1024:F1} KB/s to each client";
        }

        /// <summary>What two players do to one box or one cell at the same moment shows at once and ends as the judge decides.</summary>
        private static void TestPushes()
        {
            var map = BoxMap(1, 1);
            for (int i = 0; i < map.Cells.Length; i++) map.Cells[i] = new BattleCell { Collision = CellCollision.Open, FlamePassable = true };
            map.HiddenItemCells.Clear();
            foreach (var (row, col) in new[] { (4, 7), (6, 5), (6, 7), (10, 7) })
                map.Cells[row * 15 + col] = new BattleCell { Collision = CellCollision.Breakable, Durability = 2, MapElementOccupied = true, MapElementId = 2001, ElementWidth = 1, ElementHeight = 1, Pushable = true };
            var begin = Begin(1, 2);
            var server = new Server();
            var clients = new List<Client>();
            for (ushort p = 1; p <= 2; p++)
            {
                var c = new Client { Id = p };
                c.Screen.Initialize(begin, map, p, false, judged: true);
                var key = new byte[] { 0, 0, 0, 0, 0, 0, 0, (byte)p };
                c.Round = new JudgedRound(begin, map, false, c.Screen, key);
                server.Seats.Add(new Server.Seat { Id = p, Key = key });
                clients.Add(c);
            }
            int now = 0;
            void Collect(Client c)
            {
                foreach (var (schema, body) in c.Screen.OutgoingPeerEvents) c.Round.Say(schema, body);
                c.Screen.OutgoingPeerEvents.Clear();
            }
            void RunUntil(int end, params Client[] connected)
            {
                for (; now <= end; now += 25)
                {
                    foreach (var c in connected) server.OnDatagram(c.Round.BuildDatagram(), now);
                    foreach (var c in connected) foreach (byte[] data in server.DatagramsFor(server.Seats[c.Id - 1], now)) c.Round.OnDatagram(data);
                    foreach (var c in clients)
                    {
                        c.Round.Pump(now);
                        while (c.Screen.ElapsedMs + 25 <= now) { c.Screen.Step(25, BattleDirection.None, false); Collect(c); }
                    }
                }
            }
            void Stand(Client c, int row, int col) { c.Screen.LocalActor.PosX = col * 40 + 20; c.Screen.LocalActor.PosY = row * 40 + 20; }
            void Push(Client c, int row, int col, BattleDirection dir)
            {
                Stand(c, row, col);
                Assert(c.Screen.TryPushAdjacentMapElement(dir), $"player {c.Id} cannot push");
                Collect(c);
            }
            string Boxes(Rule1BattleSimulation sim, int row) => string.Join(",", Enumerable.Range(0, 15).Where(c => sim.Map.GetCell(row, c).MapElementOccupied));
            Client one = clients[0], two = clients[1];

            RunUntil(4000, one, two);
            // One box from both sides, then two boxes into the one cell between them.
            Push(one, 4, 6, BattleDirection.Right);
            Push(two, 4, 8, BattleDirection.Left);
            Push(one, 6, 4, BattleDirection.Right);
            Push(two, 6, 8, BattleDirection.Left);
            Assert(Boxes(one.Screen, 4) == "8" && Boxes(two.Screen, 4) == "6" && Boxes(one.Screen, 6) == "6,7" && Boxes(two.Screen, 6) == "5,6", "everybody sees its own push at once");
            RunUntil(7000, one, two);
            foreach (var sim in new[] { one.Round.Judge.Sim, two.Round.Judge.Sim, one.Screen, two.Screen })
                Assert(Boxes(sim, 4) == "8" && Boxes(sim, 6) == "6,7", $"the first push counts: boxes in {Boxes(sim, 4)} and {Boxes(sim, 6)}");

            // Player 1 puts a bubble beside one that bursts before the server hears of it: it was not hit, on no screen. A wall
            // there takes three hits, which only the judges count: no screen needs putting right because of it.
            foreach (var sim in new[] { one.Round.Judge.Sim, two.Round.Judge.Sim, one.Screen, two.Screen })
                sim.Map.Cells[0 * 15 + 7] = new BattleCell { Collision = CellCollision.Breakable, Durability = 3, MapElementOccupied = true, MapElementId = 2001, ElementWidth = 1, ElementHeight = 1 };
            int corrected = one.Round.Corrected + two.Round.Corrected;
            void Drop(Client c, int row, int col)
            {
                Stand(c, row, col);
                c.Screen.Step(25, BattleDirection.None, true);
                Collect(c);
                Stand(c, 12, c.Id * 5);
            }
            Drop(two, 1, 7);
            RunUntil(9975, one, two);
            Drop(one, 1, 8);
            RunUntil(10300, two);
            RunUntil(10400, one, two);
            foreach (var sim in new[] { one.Round.Judge.Sim, two.Round.Judge.Sim, one.Screen, two.Screen })
                Assert(sim.Bombs.Count == 1 && sim.Bombs[0].OwnerId == 1, $"the bubble that was on its way during the burst: {sim.Bombs.Count} left");
            RunUntil(13200, one, two);
            foreach (var sim in new[] { one.Round.Judge.Sim, two.Round.Judge.Sim, one.Screen, two.Screen })
                Assert(sim.Bombs.Count == 0, "it bursts everywhere when its time is up");
            Assert(one.Round.Judge.Sim.Map.GetCell(0, 7).Durability == 2 && corrected == one.Round.Corrected + two.Round.Corrected, $"a wall was hit once of three times: {one.Round.Corrected + two.Round.Corrected - corrected} cells put right");

            // Player 1 puts three bubbles, and before the server hears of them player 2 kicks what lay in the one cell, throws what
            // lay in the other and pushes a box into the third. None of it touches a bubble that nobody else knew of yet.
            foreach (var sim in new[] { one.Round.Judge.Sim, two.Round.Judge.Sim, one.Screen, two.Screen })
                sim.Map.Cells[2 * 15 + 4] = new BattleCell { Collision = CellCollision.Breakable, Durability = 2, MapElementOccupied = true, MapElementId = 2001, ElementWidth = 1, ElementHeight = 1, Pushable = true };
            one.Screen.LocalActor.BombCapacity = 3;
            Drop(one, 2, 10);
            Drop(one, 2, 8);
            Drop(one, 2, 5);
            two.Round.Say(ExtendedGameEventSchemas.RequestMoveBomb, new MoveBombEventData { PlayerId = 2, ClientTime = (ushort)now, FromRow = 2, FromCol = 10, ToRow = 2, ToCol = 13 }.Marshal());
            two.Round.Say(ModeEventSchemas.PlayerThrowBomb, new KickBombActionData { PlayerId = 2, Time = (uint)now, FromRow = 2, FromCol = 8, DestRow = 2, DestCol = 12 }.Marshal());
            Push(two, 2, 3, BattleDirection.Right);
            RunUntil(now + 100, two);
            RunUntil(now + 400, one, two);
            foreach (var sim in new[] { one.Round.Judge.Sim, two.Round.Judge.Sim, one.Screen, two.Screen })
                Assert(string.Join(" ", sim.Bombs.Select(b => (b.Cell.Row, b.Cell.Col)).OrderBy(c => c)) == "(2, 5) (2, 8) (2, 10)" && Boxes(sim, 2) == "5",
                    $"bubbles at {string.Join(" ", sim.Bombs.Select(b => (b.Cell.Row, b.Cell.Col)).OrderBy(c => c))}, box in column {Boxes(sim, 2)}");

            // Both put a bubble into one cell at the same moment. A kick takes the one that the server heard of first, also on
            // the screen of the player whose own bubble was there before the other's.
            one.Screen.LocalActor.BombCapacity = 4;
            Drop(one, 8, 3);
            Drop(two, 8, 3);
            RunUntil(now + 200, one, two);
            one.Round.Say(ExtendedGameEventSchemas.RequestMoveBomb, new MoveBombEventData { PlayerId = 1, ClientTime = (ushort)now, FromRow = 8, FromCol = 3, ToRow = 8, ToCol = 9 }.Marshal());
            RunUntil(now + 200, one, two);
            foreach (var sim in new[] { one.Round.Judge.Sim, two.Round.Judge.Sim, two.Screen })
                Assert(sim.Bombs.Single(b => b.Cell.Equals(new GridCell(8, 9))).OwnerId == 1 && sim.Bombs.Single(b => b.Cell.Equals(new GridCell(8, 3))).OwnerId == 2, "of two bubbles in one cell the kick takes another than at the judge");

            // A bubble bursts and player 1 pushes a box there. Whoever hears of both at once must see the burst first.
            Stand(one, 10, 6);
            Assert(one.Screen.TryPushAdjacentMapElement(BattleDirection.Right), "player 1 cannot push the last box");
            var push = one.Screen.OutgoingPeerEvents.Single();
            var late = new Client();
            late.Screen.Initialize(begin, map, 0, false, judged: true);
            late.Round = new JudgedRound(begin, map, false, late.Screen, new byte[JudgedRound.KeyLength]);
            while (late.Screen.ElapsedMs < 5100) late.Screen.Step(25, BattleDirection.None, false);
            var both = new Server();
            both.Record.Add(new RoundEntry
            {
                Stamp = 2000, From = 2, Schema = GameEventSchemas.PlayerUseBomb,
                Body = new PlayerUseBombMessage { PlayerId = 2, ClientTime = 1990, BombId = 1, Row = 10, Column = 8, Power = 2 }.Marshal()
            });
            both.Record.Add(new RoundEntry { Stamp = 5050, From = 1, Schema = (ushort)push.schemaId, Body = push.body });
            foreach (byte[] data in both.DatagramsFor(new Server.Seat { Key = new byte[JudgedRound.KeyLength], Repeat = true }, 5100)) late.Round.OnDatagram(data);
            late.Round.Pump(5100);
            Assert(Boxes(late.Screen, 10) == "8" && late.Screen.Bombs.Count == 0, $"the box is in column {Boxes(late.Screen, 10)}: the burst has to come first");

            // Catching up or in a replay the screen takes a message before the same step as the judge: this one before 5025 ms.
            var put = new RoundEntry { Stamp = 5010, From = 2, Schema = GameEventSchemas.PlayerUseBomb, Body = new PlayerUseBombMessage { PlayerId = 2, ClientTime = 5000, BombId = 1, Row = 1, Column = 1, Power = 2 }.Marshal() };
            var replay = new RoundReplay(new RoundRecord { Begin = begin, LengthMs = 9000, Entries = { put } }, map);
            replay.AdvanceTo(5000);
            Assert((replay.Screen.Bombs.Count, replay.Round.Judge.Sim.Bombs.Count) == (1, 1), $"at 5000 ms the replay shows {replay.Screen.Bombs.Count} bubbles, its judge has {replay.Round.Judge.Sim.Bombs.Count}");
        }

        /// <summary>Every kind of message a player may send, in its right length and under its own id, with random contents.</summary>
        private static IEnumerable<(ushort, byte[])> Nonsense(Random rng, ushort me, uint now)
        {
            if (rng.Next(4) != 0) yield break;
            var forms = new (ushort schema, int idAt, int length)[]
            {
                (GameEventSchemas.PlayerUseBomb, 0, 15), (GameEventSchemas.PlayerBeExploded, 0, 11), (GameEventSchemas.RequestKillPlayer, 0, 12),
                (GameEventSchemas.RequestSavePlayer, 0, 12), (GameEventSchemas.RequestGetItem, 0, 14), (ModeEventSchemas.RequestGetBun, 0, 12),
                (ModeEventSchemas.RequestPutBun, 0, 12), (ExtendedGameEventSchemas.RequestMoveBomb, 0, 20), (ExtendedGameEventSchemas.RequestMoveMapElement, 0, 15),
                (ModeEventSchemas.RequestPushMapElement, 0, 16), (ModeEventSchemas.PlayerThrowBomb, 9, 13), (ModeEventSchemas.RequestLaunchMachine, 2, 8),
                (ModeEventSchemas.PlayerBeHarmed, 0, 13), (GameEventSchemas.NotifyPlayerDie, 0, 11), (GameEventSchemas.PlayerMove, 7, 29),
                (GameEventSchemas.NotifyPlayerKilled, 0, 13), (GameEventSchemas.NotifyBombExplode, 0, 30), (GameEventSchemas.NotifyGameOver, 0, 8)
            };
            var (schema, idAt, length) = forms[rng.Next(forms.Length)];
            var body = new byte[rng.Next(20) == 0 ? rng.Next(40) : length];
            rng.NextBytes(body);
            // Half of the bytes small, so that cells and players are often valid ones.
            for (int i = 0; i < body.Length; i++) if (rng.Next(2) == 0) body[i] = (byte)rng.Next(16);
            if (schema == GameEventSchemas.PlayerMove && body.Length == length) { body[2] = 1; }
            if (body.Length > idAt + 1) { body[idAt] = (byte)(me >> 8); body[idAt + 1] = (byte)me; }
            if (body.Length > 6 && rng.Next(2) == 0) { body[2] = 0; body[3] = 0; body[4] = (byte)(now >> 8); body[5] = (byte)now; }
            yield return (schema, body);
        }

        private static string TestNonsenseFromOnePlayer()
        {
            var maps = new List<(string, LoadedMapData)>();
            foreach (uint rule in new uint[] { 1, 2, 3, 4, 5, 6, 7, 8, 13 }) maps.Add(($"nonsense, rule {rule}", BoxMap(rule, 50 + maps.Count)));
            var all = PlayAll(maps, 30_000, PlayerFour.SendsNonsense);
            return $"{all.Count} rounds in which one player's client sends random contents ({all.Average(o => o.Messages):F0} messages each): nobody crashes, everybody else stays in step";
        }
    }
}
