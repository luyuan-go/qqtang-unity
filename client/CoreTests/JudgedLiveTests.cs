using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Qqtang.Core.Battle;
using Qqtang.Core.Network;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using Qqtang.Tools;

namespace Qqtang.Core.Tests
{
    /// <summary>
    /// Whole judged rounds of real clients against the real server, all rooms at once and in real time: the session client,
    /// the state store and JudgedRound put together as QqtangGameApp does it, bots at the keys.
    /// </summary>
    internal static class JudgedLiveTests
    {
        private const uint QuietAtMs = 40_000, EndMs = 48_000;

        private static readonly (ushort map, RoomGameType type, RoomPropertyFlag flag)[] Rooms =
        {
            (201, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard),  // rule 1: these three are played to the end
            (16, RoomGameType.CompetitiveItem, RoomPropertyFlag.Standard),
            (101, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.FreeRule),
            (4004, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard), // rule 2
            (801, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard),  // rule 3
            (1003, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard), // rule 4
            (1101, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard), // rule 5
            (1201, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard), // rule 6
            (1301, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard), // rule 7
            (1402, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard), // rule 8
            (1701, RoomGameType.CompetitiveNoItem, RoomPropertyFlag.Standard)  // rule 13
        };

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception($"Assertion failed: {message}");
        }

        /// <summary>One player's machine in one round.</summary>
        private sealed class Seat
        {
            public readonly List<(uint until, long hash)> Checkpoints = new List<(uint, long)>();
            public readonly List<(ushort schema, byte[] body)> Reported = new List<(ushort, byte[])>();
            public Rule1BattleSimulation Screen;
            public JudgedRound Round;
            public GameBeginData Begin;
            public GameOverData Over;
            public string Diff; // screen and judge compared at the end
            public long LongestPauseMs;
            public int ItemsUsed;
            public bool SawEmotion;
        }

        private sealed class Player : IDisposable
        {
            public readonly QqtangSessionClient Session = new QqtangSessionClient();
            public readonly int Index; // 0: good network, 1: loses every fifth datagram, 2: no UDP at all, 3: hangs for five seconds
            public Seat Seat = new Seat();
            private readonly ClientStateStore _store = new ClientStateStore();
            private readonly Stopwatch _clock = new Stopwatch();
            private readonly Random _dice;
            private readonly LoadedMapData _map;
            private readonly bool _freeRule;
            private LocalBattleAiBot _bot;
            private byte[] _key;
            private uint _keyGameId;
            private long _sentAt, _heardAt;
            private uint _heard;
            private readonly List<(uint schemaId, byte[] body)> _peerOut = new List<(uint, byte[])>();
            private readonly List<(ushort schemaId, byte[] body)> _tcpOut = new List<(ushort, byte[])>();

            public Player(int index, int seed, LoadedMapData map, bool freeRule)
            {
                Index = index;
                _dice = new Random(seed);
                _map = map;
                _freeRule = freeRule;
                _store.OnBattleGameEventReceived += ev =>
                {
                    if (ev.Schema == JudgedRound.StartSchema)
                    {
                        var r = new BigEndianReader(ev.Body);
                        _keyGameId = r.ReadUInt32();
                        _key = r.ReadBytes(JudgedRound.KeyLength);
                    }
                    else if (ev.Schema == JudgedRound.DatagramSchema) Seat.Round?.OnDatagram(ev.Body);
                };
                _store.OnGameBeginReceived += begin =>
                {
                    _clock.Restart();
                    _sentAt = _heardAt = _heard = 0;
                    Assert(_key != null && _keyGameId == begin.GameId, "GAME_BEGIN of a round that is not judged");
                    var screen = new Rule1BattleSimulation();
                    screen.Initialize(begin, _map, Session.PlayerId, _freeRule, judged: true);
                    foreach (var p in begin.Players) screen.RegisterParticipantUin(UinOf[p.PlayerId], p.PlayerId);
                    _bot = new LocalBattleAiBot(Session.PlayerId, _dice.Next());
                    Seat = new Seat { Begin = begin, Screen = screen, Round = new JudgedRound(begin, _map, _freeRule, screen, _key) };
                };
                _store.OnGameOverReceived += over => Seat.Over = over;
            }

            public Dictionary<ushort, uint> UinOf;
            public ushort OwnerId;

            /// <summary>Until the server ends the round or, where nobody can lose by dying, until everybody has stood still for a while.</summary>
            public async Task PlayAsync(ushort roomId, uint endMs, bool givesUp, Func<Task> leaveAt25Seconds)
            {
                for (var waited = Stopwatch.StartNew(); Seat.Over == null; await Task.Delay(12))
                {
                    if (waited.ElapsedMilliseconds > 70_000)
                    {
                        Assert(Seat.Round != null, $"map {_map.MapId}: no GAME_BEGIN for player {Session.PlayerId}");
                        var me = Seat.Screen.LocalActor;
                        Seat.Diff = $"no end of the round; the judge at {Seat.Round.Judge.Sim.ElapsedMs} ms: " +
                            string.Join(", ", Seat.Round.Judge.Sim.Actors.Select(a => $"{a.PlayerId} (team {a.TeamId}) {a.State}")) +
                            $"; its own screen at {Seat.Screen.ElapsedMs} ms: {me.State} at {me.CurrentCell.Row},{me.CurrentCell.Col}, " +
                            $"{Seat.Screen.Bombs.Count(b => b.OwnerId == me.PlayerId)} of {me.BombCapacity} bubbles down";
                        return;
                    }
                    while (Session.TryDequeueTcpPacket(out var packet)) _store.ApplyServerPacket(packet);
                    while (Session.TryDequeueRoundDatagram(out byte[] datagram))
                        if (Index != 1 || _dice.Next(5) != 0) Seat.Round?.OnDatagram(datagram);
                    if (Seat.Round == null) continue;
                    long now = _clock.ElapsedMilliseconds;
                    if (Index == 3 && now >= 15_000 && now < 20_000) continue;
                    Frame(roomId, now, givesUp);
                    if (Seat.Screen.ElapsedMs >= endMs) break;
                    if (leaveAt25Seconds == null || Seat.Screen.ElapsedMs < 25_000) continue;
                    await leaveAt25Seconds();
                    return;
                }
                Seat.Diff ??= CompareAtEnd(atRest: endMs == EndMs && Seat.Screen.ElapsedMs >= EndMs);
            }

            /// <summary>The end can come between the judge's step and the screen's. Both go on up to a second; what really differs stays different.</summary>
            private string CompareAtEnd(bool atRest)
            {
                string diff = JudgedRoundTests.Compare(Seat.Round.Judge.Sim, Seat.Screen, atRest);
                for (int i = 0; diff != "" && i < 40; i++)
                {
                    Seat.Round.Judge.AdvanceTo(Seat.Round.Judge.Sim.ElapsedMs + 25);
                    Seat.Screen.Step(25, BattleDirection.None, false);
                    diff = JudgedRoundTests.Compare(Seat.Round.Judge.Sim, Seat.Screen, atRest);
                }
                return diff;
            }

            private void Frame(ushort roomId, long now, bool givesUp)
            {
                var (seat, screen, round) = (Seat, Seat.Screen, Seat.Round);
                round.Pump(now);
                if (round.ServerMs > _heard)
                {
                    if (now > 4000 && !(Index == 3 && now >= 15_000 && now < 21_000)) seat.LongestPauseMs = Math.Max(seat.LongestPauseMs, now - _heardAt);
                    (_heard, _heardAt) = (round.ServerMs, now);
                }
                if (screen.ClockBehindMs <= 200 && (seat.Checkpoints.Count == 0 || round.ServerMs >= seat.Checkpoints[^1].until + 1000))
                    seat.Checkpoints.Add((round.ServerMs, JudgedRoundTests.Hash(round.Judge.Sim)));
                if (round.Judge.Sim.IsFinished) seat.Diff ??= CompareAtEnd(atRest: false);
                seat.SawEmotion |= screen.GetActor(OwnerId).ActiveEmotionId == 3;
                Collect();

                int steps = 0;
                while (screen.ElapsedMs + 25 <= now + round.ClockLeadMs && steps++ < 8)
                {
                    bool plays = screen.ElapsedMs < QuietAtMs, dies = givesUp && screen.LocalActor.State == ActorLifeState.Active;
                    GridCell at = screen.LocalActor.CurrentCell;
                    bool inBush = screen.Map.GetCell(at.Row, at.Col).MapElementOccupied; // no bubble can be put down there
                    var (move, bomb) = plays || dies && inBush ? _bot.Decide(screen) : (BattleDirection.None, dies);
                    if (plays && _dice.Next(20) == 0)
                        foreach (uint item in new uint[] { 41, 42, 43, 44, 46, 63, 64 })
                            if (screen.TryUseWorldItem(item)) { seat.ItemsUsed++; break; }
                    if (Index == 0 && screen.ElapsedMs == 12_000) screen.TriggerLocalEmotion(Session.Uin, 3);
                    Collect();
                    screen.Step(25, move, bomb);
                    Collect();
                }

                // QqtangGameApp.FlushJudgedRound
                foreach (var (schema, body) in _peerOut) round.Say(schema, body);
                foreach (var (schema, body) in _tcpOut)
                    if (!BattleJudge.IsStatement(schema)) _ = Session.SendGameEventTcpAsync(roomId, schema, body);
                foreach (var (schema, body) in round.Facts) _ = Session.SendGameEventTcpAsync(roomId, schema, body);
                seat.Reported.AddRange(round.Facts);
                _peerOut.Clear();
                _tcpOut.Clear();
                round.Facts.Clear();
                if (!round.HasNews && now - _sentAt < JudgedRound.SendEveryMs) return;
                _sentAt = now;
                byte[] datagram = round.BuildDatagram();
                bool lost = Index == 1 ? _dice.Next(5) == 0 : Index == 2 && !round.UdpIsDead;
                if (!lost) _ = Session.SendRoundDatagramAsync(roomId, datagram, round.UdpIsDead);
            }

            private void Collect()
            {
                _peerOut.AddRange(Seat.Screen.OutgoingPeerEvents);
                _tcpOut.AddRange(Seat.Screen.OutgoingTcpEvents);
                Seat.Screen.OutgoingPeerEvents.Clear();
                Seat.Screen.OutgoingTcpEvents.Clear();
            }

            public void Dispose() => Session.Dispose();
        }

        /// <param name="only">Numbers of rooms in the table above, to look into one; none = all.</param>
        public static async Task RunAsync(Action<string> pass, params int[] only)
        {
            string mapsDir = Path.Combine(LiveServer.RepoRoot, "client", "Assets", "StreamingAssets", "LocalMaps");
            using LiveServer server = await LiveServer.StartAsync(accounts: Rooms.Length * 4, points: 500_000, judgedRounds: true);
            if (server == null || !Directory.Exists(mapsDir))
            {
                Console.WriteLine("[SKIP] Live judged rounds (no data for the server on this PC)");
                return;
            }
            var catalogs = new StaticCatalogs();
            catalogs.LoadFromDirectories(mapsDir, Path.Combine(LiveServer.RepoRoot, "server"));
            var elements = MapDataLoader.LoadMapElementsPy(Path.Combine(mapsDir, "mapElem.py"));
            LoadedMapData Map(uint id) => MapDataLoader.ParseMapBytes(id, File.ReadAllBytes(Path.Combine(mapsDir, catalogs.MapsById[(ushort)id].FileName)), elements);

            var rooms = only.Length > 0 ? only : Enumerable.Range(0, Rooms.Length);
            double serverSeconds = server.Process.TotalProcessorTime.TotalSeconds;
            var rounds = (await Task.WhenAll(rooms.Select(room => PlayRoomAsync(server, room, Map(Rooms[room].map))))).SelectMany(r => r).ToList();

            serverSeconds = server.Process.TotalProcessorTime.TotalSeconds - serverSeconds;
            string records = Path.Combine(server.Folder, "records");
            string[] files = Array.Empty<string>();
            for (int i = 0; i < 50 && files.Length < rounds.Count; i++)
            {
                await Task.Delay(100);
                if (Directory.Exists(records)) files = Directory.GetFiles(records, "*.qrr", SearchOption.AllDirectories);
            }
            var byGame = files.Select(f => RoundRecord.Parse(File.ReadAllBytes(f))).ToDictionary(r => r.Begin.GameId);
            foreach (var (room, seats) in rounds) Assert(byGame.ContainsKey(seats[0].Begin.GameId), $"map {Rooms[room].map}, game {seats[0].Begin.GameId}: the round was not stored");
            var faults = new List<string>();
            int compared = 0, disputed = 0;
            foreach (var (room, seats) in rounds)
            {
                var record = byGame[seats[0].Begin.GameId];
                compared += CheckAgainstRecord(record, Map(record.Begin.MapId), seats, fault => faults.Add($"map {Rooms[room].map}: {fault}"));
                disputed += record.Disputed.Count;
            }
            var reports = File.ReadAllLines(Path.Combine(records, "reports.jsonl")).Select(line => JsonDocument.Parse(line).RootElement).ToList();
            foreach (int room in rounds.Select(r => r.room).Distinct())
            {
                uint suspect = (uint)(1000001 + room * 4);
                var noted = reports.Where(r => r.GetProperty("suspect").GetUInt32() == suspect).ToList();
                if (noted.Count != 1 || noted[0].GetProperty("reporter").GetUInt32() != suspect + 1 || noted[0].GetProperty("at_ms").GetUInt32() != 12_345 ||
                    !File.Exists(Path.Combine(records, noted[0].GetProperty("record").GetString())))
                    faults.Add($"map {Rooms[room].map}: the player's report was not noted");
            }
            var refused = Program.ReadServerRejections(server.LogPath).Select(Program.DescribeRejection).Distinct().ToList();
            faults.AddRange(refused.Select(r => "the server refused " + r));
            foreach (string fault in faults.Take(12)) Console.WriteLine("   " + fault);
            server.KeepFolder |= faults.Count > 0;
            Assert(faults.Count == 0, $"{faults.Count} faults in {rounds.Count} live judged rounds");
            var all = rounds.SelectMany(r => r.seats).ToList();
            pass($"Live judged rounds: {rounds.Count} rounds of 4 real clients on the real server at the same time, all 9 rules (one loses 20 %, one has no UDP, one hangs 5 s, one leaves, one breaks off): " +
                 $"{compared} comparisons of the clients' judges with the stored record, none different; screens, reports and results agree, the review suspects nobody; {all.Sum(s => s.ItemsUsed)} items used, {disputed} disputed facts, " +
                 $"longest pause {all.Max(s => s.LongestPauseMs)} ms, records of {files.Average(f => new FileInfo(f).Length) / 1024:F0} KB, server {serverSeconds:F1} s of processor time");
        }

        private static async Task<List<(int room, Seat[] seats)>> PlayRoomAsync(LiveServer server, int room, LoadedMapData map)
        {
            var (mapId, type, flag) = Rooms[room];
            bool freeRule = flag == RoomPropertyFlag.FreeRule, playedToTheEnd = room < 3;
            var players = Enumerable.Range(0, 4).Select(i => new Player(i, room * 4 + i, map, freeRule)).ToArray();
            try
            {
                for (int i = 0; i < 4; i++)
                    await players[i].Session.ConnectAndLoginAsync("127.0.0.1", server.GamePort, (uint)(1000001 + room * 4 + i), "123456", roleId: (byte)(i + 1));
                var owner = players[0].Session;
                ushort roomId = await owner.CreateRoomAsync("judged" + room, flag, type);
                await owner.SelectMapAsync(roomId, mapId, type);
                for (int i = 1; i < 4; i++)
                {
                    var entered = await players[i].Session.EnterRoomAsync(roomId, roleId: (byte)(i + 1));
                    Assert(entered.ResultId == 0, $"map {mapId}: player {i + 1} cannot enter, 0x{entered.ResultId:X4}");
                    await players[i].Session.ChangeTeamAsync(roomId, (byte)(1 + (freeRule ? i : i % 2)));
                }
                var uins = players.ToDictionary(p => p.Session.PlayerId, p => p.Session.Uin);
                foreach (var p in players) (p.UinOf, p.OwnerId) = (uins, owner.PlayerId);

                async Task StartAsync()
                {
                    ushort result = 0xFFFF;
                    for (int attempt = 0; attempt < 10 && result != 0; attempt++)
                    {
                        if (attempt > 0) await Task.Delay(200);
                        for (int i = 1; i < 4; i++) await players[i].Session.SetReadyAsync(roomId, true);
                        result = await owner.StartGameAsync(roomId);
                    }
                    Assert(result == 0, $"map {mapId}: start refused, 0x{result:X4}");
                }

                await StartAsync();
                await Task.WhenAll(players.Select((p, i) => p.PlayAsync(roomId, playedToTheEnd ? uint.MaxValue : EndMs, playedToTheEnd && (freeRule ? i > 0 : i % 2 == 1),
                    i != 3 ? null : room == 1 ? () => { p.Session.Dispose(); return Task.CompletedTask; } : room == 2 ? () => p.Session.LeaveRoomAsync(roomId) : null)));
                var rounds = new List<(int, Seat[])> { (room, players.Select(p => p.Seat).ToArray()) };
                // In the first three rooms the round is over by now, in the others it goes on.
                await players[1].Session.SendGameEventTcpAsync(roomId, JudgedRound.ReportSchema, JudgedRound.BuildReport(players[1].Seat.Begin.GameId, owner.PlayerId, 12_345));
                if (room == 0)
                {
                    foreach (var p in players) p.Seat = new Seat();
                    await StartAsync(); // the next round in the same room
                    await Task.WhenAll(players.Select(p => p.PlayAsync(roomId, 8000, false, null)));
                    rounds.Add((room, players.Select(p => p.Seat).ToArray()));
                }
                foreach (var p in players)
                    if (p.Index != 3 || room != 1 && room != 2) await p.Session.LeaveRoomAsync(roomId); // that one is gone already
                return rounds;
            }
            finally
            {
                foreach (var p in players) p.Dispose();
            }
        }

        /// <summary>Everybody's judge once a second, all reports, the screens at the end and the server's result, against the stored round.</summary>
        private static int CheckAgainstRecord(RoundRecord record, LoadedMapData map, Seat[] seats, Action<string> fault)
        {
            if (record.RulesVersion != BattleJudge.RulesVersion || record.Players.Count != seats.Length || record.Entries.Count == 0) fault("damaged record");
            var judge = new BattleJudge(record.Begin, map, record.UsesFreeRule, (_, __) => { });
            int next = 0, compared = 0;
            foreach (var (until, hash, who) in seats.SelectMany((s, i) => s.Checkpoints.Select(c => (c.until, c.hash, i + 1))).OrderBy(c => c.until))
            {
                while (next < record.Entries.Count && record.Entries[next].Stamp <= until) judge.Apply(record.Entries[next++]);
                judge.AdvanceTo(until);
                if (record.Entries[next > 0 ? next - 1 : 0].Stamp == until) continue; // this client may not have had that last one yet
                compared++;
                if (JudgedRoundTests.Hash(judge.Sim) == hash) continue;
                fault($"at {until} ms the judge of player {who} differs from the record");
                break;
            }

            var replay = new RoundReplay(record, map);
            replay.AdvanceTo(record.LengthMs);
            string Text((ushort schema, byte[] body) fact) => $"{fact.schema:X4} {Convert.ToHexString(fact.body)}";
            for (int i = 0; i < seats.Length; i++)
            {
                var facts = replay.Round.Facts;
                for (int k = 0; k < seats[i].Reported.Count; k++)
                {
                    string expected = k < facts.Count ? Text(facts[k]) : "nothing", reported = Text(seats[i].Reported[k]);
                    if (reported == expected) continue;
                    fault($"player {i + 1} reported as fact {k} of {seats[i].Reported.Count} {reported}, the replay {expected}");
                    break;
                }
                if (!string.IsNullOrEmpty(seats[i].Diff)) fault($"screen of player {i + 1}: {seats[i].Diff}");
                if (i > 0 && !seats[i].SawEmotion && record.LengthMs > 20_000) fault($"player {i + 1} did not see the emotion of player 1");
                if (seats[i].LongestPauseMs > 700) fault($"player {i + 1} heard nothing for {seats[i].LongestPauseMs} ms");
            }
            foreach (var f in RoundReview.Of(record, map))
                if (!f.MayBeJustLag) fault($"the review suspects player {f.PlayerId} at {f.AtMs} ms: {f.Text}");
            var over = seats[0].Over;
            if (over == null) return compared;
            // Without an objective the server closes the round itself, by the deaths most clients report: one team is left.
            if (!over.Results.Exists(r => r.Result == GameResultCode.Win)) fault("nobody has won");
            foreach (var actor in replay.Round.Judge.Sim.Actors)
                if (actor.State != ActorLifeState.Dead && over.Results.Find(r => r.PlayerId == actor.PlayerId)?.Result != GameResultCode.Win) fault($"player {actor.PlayerId} is alive at the end and has not won");
            return compared;
        }
    }
}
