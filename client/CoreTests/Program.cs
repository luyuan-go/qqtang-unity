using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Qqtang.Core.Battle;
using Qqtang.Core.Commerce;
using Qqtang.Core.Network;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;

namespace Qqtang.Core.Tests
{
    internal static class Program
    {
        private static int _passed;

        private static async Task<int> Main(string[] args)
        {
            try
            {
                if (args.Contains("--judged-live")) // this one alone; numbers after it: only these of its rooms
                {
                    await JudgedLiveTests.RunAsync(Pass, args.Where(a => int.TryParse(a, out _)).Select(int.Parse).ToArray());
                    return 0;
                }
                if (args.Contains("--judged-soak")) // how many rounds, from which seed on
                {
                    int[] numbers = args.Where(a => int.TryParse(a, out _)).Select(int.Parse).ToArray();
                    Pass(JudgedRoundTests.Soak(numbers[0], numbers.Length > 1 ? numbers[1] : 1, Path.Combine(LiveServer.RepoRoot, "client", "Assets", "StreamingAssets", "LocalMaps")));
                    return 0;
                }
                if (args.Contains("--live-only"))
                {
                    await RunLiveAsync();
                    return 0;
                }
                TestQqTeaRoundTrip();
                TestUdpChecksumAndRoundTrip();
                TestGameplayBatchRoundTrip();
                TestPhase4CodecsAndProgression();
                TestRule1SimulationMechanics();
                NativeParityTests.RunAll(Pass);
                BattleJudgeTests.RunAll(Pass);
                JudgedRoundTests.RunAll(Pass, Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "client", "Assets", "StreamingAssets", "LocalMaps"));
                TestAuthenticBattleItemsAndTransformations();
                TestOfflineSoloAiAndBossMechanics();
                TestOfflineBotDefeatCleanupAndChainAi();
                TestPhase5NativeModesAndCodecs();
                TestPhase6ArbitratorObjectivesAndBossAi();
                TestStaticCatalogs();
                TestBubbleSkinResolution();
                TestBattleCosmeticsAndTryOns();
                TestWaitingRoomItems();
                await TestCommerceClientAsync();
                TestCommerceStateMerge();
                TestRealMapFileIfPresent();
                RealMapSoakTests.Run(
                    Path.Combine(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "..")), "client", "Assets", "StreamingAssets", "LocalMaps"),
                    Pass);

                if (!args.Contains("--unit-only")) await RunLiveAsync();

                Console.WriteLine($"\nALL {_passed} CHECKS PASSED!");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"\nTEST FAILED: {ex}");
                return 1;
            }
        }

        private static async Task RunLiveAsync()
        {
            int withSwitchOn = 0;
            await Task.WhenAll(TestLiveGoServerEndToEndAsync(false, Pass), TestLiveGoServerEndToEndAsync(true, _ => withSwitchOn++), JudgedLiveTests.RunAsync(Pass));
            if (withSwitchOn > 0) Pass($"Judged rounds switched on in the server, one client that cannot judge: the {withSwitchOn} live checks above pass just the same");
        }

        private static void Assert(bool cond, string message)
        {
            if (!cond) throw new Exception($"Assertion failed: {message}");
        }

        private static void Pass(string name)
        {
            _passed++;
            Console.WriteLine($"[PASS] {name}");
        }

        /// <summary>
        /// Places the local actor on an open neighbour of <paramref name="target"/> and walks it across the cell
        /// boundary. Returns every TCP event produced on the way (each Step clears the simulation's outbox).
        /// </summary>
        private static List<(ushort schemaId, byte[] body)> WalkLocalInto(Rule1BattleSimulation sim, GridCell target)
        {
            var tcp = new List<(ushort schemaId, byte[] body)>();
            var local = sim.LocalActor;
            var options = new (int dr, int dc, BattleDirection dir)[]
            {
                (0, -1, BattleDirection.Right), (0, 1, BattleDirection.Left), (-1, 0, BattleDirection.Down), (1, 0, BattleDirection.Up)
            };
            foreach (var (dr, dc, dir) in options)
            {
                int r = target.Row + dr, c = target.Col + dc;
                if (!sim.Map.InBounds(r, c) || sim.Map.GetCell(r, c).Collision != CellCollision.Open) continue;
                if (sim.Bombs.Any(b => b.Cell.Row == r && b.Cell.Col == c)) continue;
                local.PosX = c * 40 + 20;
                local.PosY = r * 40 + 20;
                for (int i = 0; i < 80 && !local.CurrentCell.Equals(target); i++)
                {
                    sim.Step(25, dir, false);
                    tcp.AddRange(sim.OutgoingTcpEvents);
                }
                if (local.CurrentCell.Equals(target)) return tcp;
            }
            throw new Exception($"Could not walk the local actor into {target}");
        }

        /// <summary>Puts the local actor on an open neighbour of <paramref name="target"/> and returns the direction into it.</summary>
        private static BattleDirection PlaceLocalBeside(Rule1BattleSimulation sim, GridCell target)
        {
            var options = new (int dr, int dc, BattleDirection dir)[]
            {
                (0, -1, BattleDirection.Right), (0, 1, BattleDirection.Left), (-1, 0, BattleDirection.Down), (1, 0, BattleDirection.Up)
            };
            foreach (var (dr, dc, dir) in options)
            {
                int r = target.Row + dr, c = target.Col + dc;
                if (!sim.Map.InBounds(r, c) || sim.Map.GetCell(r, c).Collision != CellCollision.Open) continue;
                if (sim.Bombs.Any(b => b.Cell.Row == r && b.Cell.Col == c)) continue;
                sim.LocalActor.PosX = c * 40 + 20;
                sim.LocalActor.PosY = r * 40 + 20;
                return dir;
            }
            throw new Exception($"No open cell beside {target}");
        }

        /// <summary>
        /// One live client of a two-client match, driven the way QqtangGameApp drives a battle frame: apply every fresh
        /// relayed Type-2 message (DrainNetworkQueues + PeerMessageDeduplicator), collect what that produced (an
        /// arbitrator's answers), run one fixed step, then send the frame's peer events in one QQTPPP datagram (with the
        /// 0x0065 server mirror once it carries more than PLAYER_MOVE) and every reliable event as 0x0083
        /// (FlushOutgoingBattleEvents).
        /// </summary>
        private sealed class LiveMatchClient
        {
            public readonly QqtangSessionClient Client;
            public readonly Rule1BattleSimulation Sim = new Rule1BattleSimulation();
            public readonly List<LegacyUdpMulticastTarget> Peers = new List<LegacyUdpMulticastTarget>();
            public readonly List<uint> Applied = new List<uint>();
            public readonly List<(ushort schemaId, byte[] body)> SentTcp = new List<(ushort, byte[])>();
            public readonly List<uint> SentPeer = new List<uint>();
            private readonly PeerMessageDeduplicator _inbox = new PeerMessageDeduplicator();
            private readonly List<(uint schemaId, byte[] body)> _peerOut = new List<(uint, byte[])>();
            private readonly List<(ushort schemaId, byte[] body)> _tcpOut = new List<(ushort, byte[])>();
            private readonly ushort _roomId;

            public LiveMatchClient(QqtangSessionClient client, ushort roomId, GameBeginData begin, LoadedMapData map)
            {
                Client = client;
                _roomId = roomId;
                Sim.Initialize(begin, map, client.PlayerId, false);
            }

            public void Drain()
            {
                while (Client.TryDequeueUdpBatch(out var batch))
                {
                    if (batch.GameId != Sim.GameId) continue;
                    foreach (var entry in batch.Entries)
                    {
                        if (entry.Package == null || entry.Package.GameId != Sim.GameId) continue;
                        foreach (var msg in entry.Package.Messages)
                        {
                            if (!_inbox.TryAccept(entry.Package.PlayerId, msg.Sequence)) continue;
                            Sim.ApplyRemoteMessage(entry.Package.PlayerId, msg.DataId, msg.Data);
                            Applied.Add(msg.DataId);
                        }
                    }
                }
                Collect();
            }

            private void Collect()
            {
                _peerOut.AddRange(Sim.OutgoingPeerEvents);
                Sim.OutgoingPeerEvents.Clear();
                _tcpOut.AddRange(Sim.OutgoingTcpEvents);
                Sim.OutgoingTcpEvents.Clear();
            }

            public async Task FrameAsync(BattleDirection move = BattleDirection.None, bool bomb = false)
            {
                Drain();
                Sim.Step(25, move, bomb);
                Collect();
                await FlushAsync();
            }

            public async Task FlushAsync()
            {
                if (_peerOut.Count > 0)
                {
                    bool mirror = _peerOut.Any(e => e.schemaId != GameEventSchemas.PlayerMove);
                    await Client.SendPeerGameplayAsync(Sim.GameId, Sim.ElapsedMs, Peers, new List<(uint, byte[])>(_peerOut), mirror);
                    foreach (var e in _peerOut) SentPeer.Add(e.schemaId);
                }
                foreach (var ev in _tcpOut)
                {
                    await Client.SendGameEventTcpAsync(_roomId, ev.schemaId, ev.body);
                    SentTcp.Add(ev);
                }
                _peerOut.Clear();
                _tcpOut.Clear();
            }

            /// <summary>Drains until a relayed message of <paramref name="schema"/> was applied, then sends that frame's answers.</summary>
            public async Task AwaitAppliedAsync(ushort schema, string failure)
            {
                for (int i = 0; i < 60; i++)
                {
                    Drain();
                    if (Applied.Contains(schema)) break;
                    await Task.Delay(50);
                }
                Assert(Applied.Contains(schema), failure);
                await FlushAsync();
            }
        }

        /// <summary>Server log records of a client packet the server refused (reliable 0x0083 or 0x0065 mirror).</summary>
        internal static List<string> ReadServerRejections(string logPath)
        {
            var lines = new List<string>();
            if (!File.Exists(logPath)) return lines;
            using (var fs = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (var reader = new StreamReader(fs, Encoding.UTF8))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Contains("\"event\":\"game_event_rejected\"") || line.Contains("\"event\":\"room_fast_packet_rejected\""))
                        lines.Add(line);
                }
            }
            return lines;
        }

        internal static string DescribeRejection(string line)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(line);
                var root = doc.RootElement;
                string Field(string name) => root.TryGetProperty(name, out var v) ? v.ToString() : "";
                return $"{Field("event")} {Field("message_id")} {Field("result")}: {Field("error_context")}";
            }
            catch
            {
                return line;
            }
        }

        /// <summary>Returns the body of the REQUEST_USE_ITEM (0x0FAF) the local handler queued on the reliable channel.</summary>
        private static byte[] TakeUseItemRequest(Rule1BattleSimulation sim)
        {
            var request = sim.OutgoingTcpEvents.LastOrDefault(e => e.schemaId == ExtendedGameEventSchemas.RequestUseItem);
            Assert(request.body != null, "The local item handler should queue REQUEST_USE_ITEM (0x0FAF) on TCP");
            Assert(sim.OutgoingPeerEvents.Any(e => e.schemaId == ExtendedGameEventSchemas.RequestUseItem),
                "The local item handler should multicast REQUEST_USE_ITEM (0x0FAF) to peers");
            return request.body;
        }

        private static void TestQqTeaRoundTrip()
        {
            byte[] plain = Encoding.UTF8.GetBytes("QQTang-Unity-Protocol-Check-2026!");
            byte[] enc = QqTea.Encrypt(plain, QqTea.LocalKey);
            byte[] dec = QqTea.Decrypt(enc, QqTea.LocalKey);
            Assert(plain.SequenceEqual(dec), "QQ-TEA round-trip mismatch");

            byte[] frame = LocalPacketCodec.EncodeLocalPacket(1, 2, 1000001, GameCommands.Hello, 2, 1, new byte[] { 1, 2, 3, 4 });
            DecodedLocalPacket decoded = LocalPacketCodec.DecodeLocalPacket(frame);
            Assert(decoded.Command == GameCommands.Hello && decoded.EnvelopeUin == 1000001 && decoded.Payload.Length == 4,
                "LocalPacketCodec round-trip mismatch");

            // Pure-C# GBK codec check (Chinese room name + odd-byte slot truncation safety)
            byte[] gbkRoom = LegacyTextEncoding.EncodeSlot("灵葫演武场", 32);
            Assert(gbkRoom.Length == 10 && LegacyTextEncoding.DecodeNullTerminated(gbkRoom) == "灵葫演武场",
                $"GBK round-trip failed: len={gbkRoom.Length}");
            byte[] truncRoom = LegacyTextEncoding.EncodeSlot("灵葫演武场", 5);
            Assert(truncRoom.Length == 4 && LegacyTextEncoding.DecodeNullTerminated(truncRoom) == "灵葫",
                $"GBK odd-byte truncation split character: len={truncRoom.Length}");
            Pass("QQ-TEA, LocalPacketCodec & Pure-C# GBK");
        }

        private static void TestUdpChecksumAndRoundTrip()
        {
            var ep = new LegacyUdpEndpoint { IPv4 = new byte[] { 127, 0, 0, 1 }, Port = 45678 };
            byte[] dgram = QqtPppUdpCodec.EncodePresence(1, 7, 1000001, ep);
            Assert(QqtPppUdpCodec.ComputeChecksum(dgram) == 0, "UDP presence checksum non-zero");
            var pkt = QqtPppUdpCodec.DecodeControlPacket(dgram);
            Assert(pkt.Type == LegacyUdpMessageType.Presence && pkt.PlayerId == 7 && pkt.Presence.Value.Port == 45678,
                "UDP presence decode mismatch");
            Pass("QQTPPP UDP Checksum & Presence");
        }

        private static void TestGameplayBatchRoundTrip()
        {
            var move = new PlayerMoveMessage
            {
                PlayerId = 1,
                Entries = new List<PlayerMoveEntryData>
                {
                    new PlayerMoveEntryData
                    {
                        PlayerId = 1,
                        Move = new PlayerMoveSequenceData
                        {
                            Sequence = 3, TimeStamp = 3100,
                            CurrentPosX = 60, CurrentPosY = 60, EndPosX = 100, EndPosY = 60,
                            WalkAndDirection = Rule1BattleSimulation.ToNativeWalkByte(BattleDirection.Right, true, false),
                            Speed = 4
                        }
                    }
                }
            };
            var pkg = new GameplayDataPackage
            {
                PlayerId = 1, Time = 3100, GameId = 42,
                MessageIndexes = new List<uint> { 1 },
                Messages = new List<BattleMessageData>
                {
                    new BattleMessageData { Time = 3100, DataId = GameEventSchemas.PlayerMove, Sequence = 1, Data = move.Marshal(), GameTime = 3100 }
                }
            };
            var batch = new GameplayBatch
            {
                GameId = 42, FirstIndex = 0,
                Entries = new List<GameplayBatchEntry> { new GameplayBatchEntry { Index = 1, Package = pkg } }
            };
            byte[] enc = batch.EncodeEncrypted();
            var dec = GameplayBatch.DecodeEncrypted(enc);
            Assert(dec.GameId == 42 && dec.Entries.Count == 1 && dec.Entries[0].Package.Messages.Count == 1,
                "GameplayBatch decode mismatch");
            var parsedMove = PlayerMoveMessage.Parse(dec.Entries[0].Package.Messages[0].Data);
            Assert(parsedMove.Entries[0].Move.EndPosX == 100, "PlayerMove decode mismatch");
            Pass("GameplayBatch (0x0FBD) & PlayerMove (0x0FA2)");
        }

        private static void TestRule1SimulationMechanics()
        {
            var map = MapDataLoader.BuildFallbackArena(201);
            var begin = new GameBeginData
            {
                GameId = 1, MapId = 201, SpawnSeed = 12345, ItemSeed = 67890,
                ArbitratorPlayerId = 1, GameTimeMs = 240_000,
                Players = new List<PlayerGameInfoData>
                {
                    new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 },
                    new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 }
                },
                NewItems = new List<GameItemTypeData> { new GameItemTypeData { ItemId = 1, Quantity = 5 } }
            };
            var sim = new Rule1BattleSimulation();
            sim.Initialize(begin, map, 1, false);
            Assert(sim.Actors.Count == 2 && sim.Pickups.Count == 5, "Simulation init mismatch");

            // Advance past 3000ms Ready/Go
            sim.Step(3000, BattleDirection.None, false);
            int startX = sim.LocalActor.PosX;
            BattleDirection moveDir = sim.LocalActor.CurrentCell.Col < map.Width / 2
                ? BattleDirection.Right
                : BattleDirection.Left;
            sim.Step(100, moveDir, true);
            Assert(sim.LocalActor.PosX != startX, $"Local actor at {sim.LocalActor.CurrentCell} should move {moveDir}");
            Assert(sim.Bombs.Count == 1, "Local bomb should be placed");
            Assert(sim.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.PlayerUseBomb), "Should emit PlayerUseBomb");

            // Advance 3050ms to detonate bomb
            sim.Step(3050, BattleDirection.None, false);
            Assert(sim.Bombs.Count == 0 && sim.Flames.Count > 0, "Bomb should detonate into flames");
            Assert(sim.OutgoingTcpEvents.Any(e => e.schemaId == GameEventSchemas.NotifyBombExplode), "Should emit NotifyBombExplode");

            // Test extended mechanics: Needle self-rescue (63), Field Trap (41), Remote Relive (0x0FBA), Emotion (0x1194)
            //   Online the local handler only produces REQUEST_USE_ITEM (0x0FAF); the inventory and the scene change
            //   exactly once, when the server's NOTIFY_PLAYER_USE_ITEM (0x0FB0) comes back.
            sim.LocalActor.State = ActorLifeState.Trapped;
            sim.LocalActor.NeedleCount = 1;
            Assert(sim.TryUseWorldItem(63), "Needle self-rescue should succeed");
            Assert(sim.LocalActor.State == ActorLifeState.Trapped && sim.LocalActor.NeedleCount == 1,
                "An online needle must wait for NOTIFY_PLAYER_USE_ITEM");
            byte[] needleRequest = TakeUseItemRequest(sim);
            sim.ApplyRemoteMessage(2, ExtendedGameEventSchemas.RequestUseItem, needleRequest);
            Assert(sim.LocalActor.State == ActorLifeState.Trapped, "A peer-relayed 0x0FAF must not commit an item use");
            sim.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, needleRequest);
            Assert(sim.LocalActor.State == ActorLifeState.Active && sim.LocalActor.NeedleCount == 0, "Actor should be active after needle");
            Assert(!sim.LocalActor.IsInvulnerable(sim.ElapsedMs), "The native needle grants no harm protection");
            sim.LocalActor.TrapCount = 2;
            Assert(sim.TryUseWorldItem(41), "Capture Trap placement should succeed");
            Assert(sim.FieldObjects.Count == 0 && sim.LocalActor.TrapCount == 2, "An online trap must wait for NOTIFY_PLAYER_USE_ITEM");
            byte[] trapRequest = TakeUseItemRequest(sim);
            sim.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, trapRequest);
            sim.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, trapRequest);
            Assert(sim.FieldObjects.Count == 1 && sim.FieldObjects[0].ActionId == 41, "Field trap 41 should be placed on grid");
            Assert(sim.LocalActor.TrapCount == 1, "A repeated 0x0FB0 must consume the held action only once");
            sim.TriggerLocalEmotion(1000001, 5);
            Assert(sim.LocalActor.ActiveEmotionId == 5, "Emotion ID should be set");
            var reliveBody = new PlayerReliveEventData { PlayerId = 2, ClientTime = sim.ElapsedMs, Row = 1, Col = 1 }.Marshal();
            sim.GetActor(2).State = ActorLifeState.Dead;
            sim.ApplyRemoteMessage(2, ExtendedGameEventSchemas.NotifyPlayerRelive, reliveBody);
            Assert(sim.GetActor(2).State == ActorLifeState.Active, "Remote relive should revive actor");

            Pass("Rule-1 BattleSimulation (move, bomb, fuse, blast, needle, trap, relive, emote)");
        }

        private static void TestPhase4CodecsAndProgression()
        {
            var rec = AvatarRecoveryEventData.Parse(new AvatarRecoveryEventData { PlayerId = 2, Time = 9999, PosX = 140, PosY = 220 }.Marshal());
            Assert(rec.PlayerId == 2 && rec.Time == 9999 && rec.PosX == 140 && rec.PosY == 220, "AvatarRecovery roundtrip mismatch");

            var dbIn = new DispatchBombEventData { PlayerId = 1, Time = 5000 };
            dbIn.Bombs.Add((101u, 2, 3, 4));
            dbIn.Items.Add((24u, 5, 6));
            var dbOut = DispatchBombEventData.Parse(dbIn.Marshal());
            Assert(dbOut.Bombs.Count == 1 && dbOut.Bombs[0].row == 3 && dbOut.Items.Count == 1 && dbOut.Items[0].itemId == 24, "DispatchBomb roundtrip mismatch");

            var ieIn = new ItemsExplodedEventData { PlayerId = 1, Time = 5100 };
            ieIn.Items.Add((1u, 2, 3));
            var ieOut = ItemsExplodedEventData.Parse(ieIn.Marshal());
            Assert(ieOut.Items.Count == 1 && ieOut.Items[0].itemId == 1, "ItemsExploded roundtrip mismatch");

            var eat = EatBombActionData.Parse(new EatBombActionData { PlayerId = 1, Time = 123, BombPlayerId = 2, BombRow = 4, BombCol = 5 }.Marshal());
            Assert(eat.PlayerId == 1 && eat.BombRow == 4 && eat.BombCol == 5, "EatBomb roundtrip mismatch");

            var pfpRaw = new PassiveFunctionProjectionData { Rule = 2, PlayerId = 3, Effects = PassiveFunctionEffectMask.SwordArc | PassiveFunctionEffectMask.KickImpact, Reset = true }.Marshal();
            Assert(PassiveFunctionProjectionData.IsProjectionBody(pfpRaw), "FE Q F magic detection failed");
            var pfp = PassiveFunctionProjectionData.Parse(pfpRaw);
            Assert(pfp.Reset && pfp.PlayerId == 3 && (pfp.Effects & PassiveFunctionEffectMask.SwordArc) != 0, "PassiveFunctionProjection roundtrip mismatch");

            var kick = KickBombActionData.Parse(new KickBombActionData { FromRow = 2, FromCol = 3, DestRow = 2, DestCol = 7, Direction = 0, PlayerId = 1, BombPower = 3 }.Marshal());
            Assert(kick.FromRow == 2 && kick.FromCol == 3 && kick.DestCol == 7 && kick.BombPower == 3, "KickBombAction roundtrip mismatch");

            var prod = ProduceItemEventData.Parse(new ProduceItemEventData { Row = 4, Col = 9, ItemId = 85 }.Marshal());
            Assert(prod.Row == 4 && prod.Col == 9 && prod.ItemId == 85, "ProduceItem roundtrip mismatch");

            var wr = WrestleActionEventData.Parse(new WrestleActionEventData { SkillType = 2, FirstTeam = 1, PlayerPos = 3, PlayerId = 2, Time = 8888 }.Marshal());
            Assert(wr.SkillType == 2 && wr.PlayerId == 2, "WrestleAction roundtrip mismatch");

            var npcDrop = new NpcDropItemEventData { ObjectId = 30001, PosX = 100, PosY = 120 };
            npcDrop.Items.Add((83u, 3, 4));
            var npcDropOut = NpcDropItemEventData.Parse(npcDrop.Marshal());
            Assert(npcDropOut.ObjectId == 30001 && npcDropOut.Items.Count == 1 && npcDropOut.Items[0].itemId == 83, "NpcDropItem roundtrip mismatch");

            var tankHp = TankBaseHpEventData.Parse(new TankBaseHpEventData { PlayerId = 1, Time = 7000, TeamId = 2, ChangeHp = -250 }.Marshal());
            Assert(tankHp.TeamId == 2 && tankHp.ChangeHp == -250, "TankBaseHp roundtrip mismatch");

            // The names a family gives its ranks: how many, then grade, bytes with the blank behind, name
            byte[] ranks = GbkCodec.GetBytes("5 12 5 帮主 10 5 军师 8 8 大 长老 6 5 护法 4 5 弟子 ");
            var kinWire = new List<byte>(new byte[36]) { 0, (byte)ranks.Length };
            kinWire.AddRange(new byte[17]); kinWire.AddRange(ranks); kinWire.AddRange(new byte[22]);
            var kinReader = new BigEndianReader(kinWire.ToArray());
            Assert(KinBaseData.ReadFrom(ref kinReader).Title == "帮主\a军师\a大 长老\a护法\a弟子", "Family rank names mismatch");

            // Exact 180-tier competitive & 31-tier adventure progression math
            var r0 = StaticCatalogs.GetCompetitiveRankInfo(0);
            var r6 = StaticCatalogs.GetCompetitiveRankInfo(10000);
            var a5 = StaticCatalogs.GetAdventureRankInfo(8000);
            Assert(r0.degree == 1 && r6.degree == 7 && a5.level == 5, $"Progression mismatch: r0={r0.degree} r6={r6.degree} a5={a5.level}");

            Pass("Phase 4 Protocol Codecs (0x0FBF/0x10E0-0x10E3/0x1159-0x116B/0x15B3) & 180-Tier/30-Tier Progression");
        }

        private static void TestAuthenticBattleItemsAndTransformations()
        {
            var map = MapDataLoader.BuildFallbackArena(201);
            var begin = new GameBeginData
            {
                GameId = 77, MapId = 201, SpawnSeed = 111, ItemSeed = 222, ArbitratorPlayerId = 1, GameTimeMs = 180_000,
                Players = new List<PlayerGameInfoData>
                {
                    new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 },
                    new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 }
                }
            };
            var sim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            sim.Initialize(begin, map, 1, false);
            sim.Step(3000, BattleDirection.None, false);

            // 1. Place Banana (42) & Glue (43) and verify contacts on actor 2
            var p1 = sim.LocalActor;
            var p2 = sim.GetActor(2);
            p1.GrantHeldAction(42, 1);
            p1.GrantHeldAction(43, 1);
            GridCell bananaCell = p1.CurrentCell;
            Assert(sim.TryUseWorldItem(42), "Banana placement should succeed");
            p2.PosX = bananaCell.Col * 40 + 20;
            p2.PosY = bananaCell.Row * 40 + 20;
            sim.Step(25, BattleDirection.None, false);
            Assert(p2.MovementStatus == MovementStatusKind.ForcedSlide, "Stepping on banana 42 must trigger ForcedSlide");

            // 2. Dart (44) projectile targeting active bomb 2 cells away in facing ray
            p1.Facing = BattleDirection.Right;
            p1.GrantHeldAction(44, 1);
            for (int dc = 1; dc <= 2; dc++)
            {
                int cc = Math.Min(map.Width - 1, p1.CurrentCell.Col + dc);
                var openTile = sim.Map.GetCell(p1.CurrentCell.Row, cc);
                openTile.Collision = CellCollision.Open;
                openTile.FlamePassable = true;
                sim.Map.Cells[p1.CurrentCell.Row * map.Width + cc] = openTile;
            }
            GridCell bombCell = new GridCell(p1.CurrentCell.Row, Math.Min(map.Width - 1, p1.CurrentCell.Col + 2));
            sim.Bombs.Add(new ActiveBomb { BombId = 500, OwnerId = 2, Cell = bombCell, Power = 1, PlacedAtMs = sim.ElapsedMs, ExplodeAtMs = sim.ElapsedMs + 3000 });
            Assert(sim.TryUseWorldItem(44) && sim.Projectiles.Count == 1, "Dart 44 should launch projectile toward bomb");
            Assert(sim.Projectiles[0].TargetBombId == 500 && sim.Projectiles[0].TargetCell.Equals(bombCell) && p1.DartCount == 0,
                "Dart 44 should target the first bubble on its facing ray and consume the held action");
            // FUN_006047a0 flies for 1000 ms: the dart lands on the update that starts at T+1000 (41st 25 ms tick) and
            // its bubble detonates in that same update's explosion pass, not one tick earlier.
            for (int i = 0; i < 40; i++) sim.Step(25, BattleDirection.None, false);
            Assert(sim.Projectiles.Count == 1 && sim.Bombs.Any(b => b.BombId == 500), "Dart projectile must still be flying 1000ms after launch");
            sim.Step(25, BattleDirection.None, false);
            Assert(sim.Projectiles.Count == 0 && sim.Bombs.Count == 0, "Dart projectile should detonate target bomb after 1000ms");

            // 3. Transformation 115 (Axe Gang -> grants 9 axes) & 110 (Demon -> reversed controls) + 30s expiry + 3s protection
            //    Native pickups fire from the DiffGrid handler only when the actor centre enters the item cell.
            GridCell axeCell = p1.CurrentCell;
            sim.Pickups.Add(new FieldPickup { SceneId = 115, Cell = axeCell, Hidden = false });
            sim.Step(25, BattleDirection.None, false);
            Assert(!p1.IsTransformed, "A pickup under a standing actor must wait for a native cell entry");
            WalkLocalInto(sim, axeCell);
            Assert(p1.IsTransformed && p1.TransformationSceneId == 115 && p1.AxeCount == 9, "Transformation 115 must grant 9 axes");
            //    actor_state.go expireTransformations ends the form on the first update whose starting clock is strictly
            //    past the expiry (TransformationExpiresAt >= elapsedMS keeps it), not on the tick that reaches it.
            uint axeExpiresAt = p1.TransformationExpiresAtMs;
            Assert(axeExpiresAt == sim.ElapsedMs + 30_000, "Transformation 115 lasts 30 s from the pickup clock");
            while (sim.ElapsedMs < axeExpiresAt + 25) sim.Step(25, BattleDirection.None, false);
            Assert(p1.IsTransformed && p1.AxeCount == 9, "Transformation must survive the update that starts exactly at its expiry");
            sim.Step(25, BattleDirection.None, false);
            Assert(!p1.IsTransformed && p1.AxeCount == 0 && p1.IsInvulnerable(sim.ElapsedMs), "Transformation expiry must strip axes and grant 3s protection");

            // 4. Arbitrator failover (0x0FB1) + TankBaseHp (0x15B3) + BossRaid / Sculpture offline scenarios
            var arbBuf = new BigEndianBuffer(2); arbBuf.WriteUInt16(2);
            sim.ApplyRemoteMessage(0, ModeEventSchemas.NotifyChangeArbitrator, arbBuf.ToArray());
            Assert(sim.ArbitratorPlayerId == 2, "Arbitrator should update to P2");
            sim.ApplyRemoteMessage(0, ModeEventSchemas.RequestTankBaseHp, new TankBaseHpEventData { PlayerId = 1, Time = sim.ElapsedMs, TeamId = 2, ChangeHp = -250 }.Marshal());
            Assert(sim.TankBaseHpByTeam[2] == 750, $"Expected TankBaseHp 750, got {sim.TankBaseHpByTeam[2]}");

            sim.ConfigureOfflineScenario(OfflinePracticeMode.BossRaid);
            Assert(sim.Bosses.Count == 1 && sim.Bosses[0].Hp == 2500, "BossRaid offline scenario should spawn 2500 HP boss");

            Pass("Authentic Battle Items (Trap/Banana/Glue/Dart/Transformations/Arbitrator/TankBase/OfflineBoss)");
        }

        private static void TestOfflineSoloAiAndBossMechanics()
        {
            var map = MapDataLoader.BuildFallbackArena(201);
            var begin = new GameBeginData
            {
                GameId = 99, MapId = 201, SpawnSeed = 777, ItemSeed = 888,
                ArbitratorPlayerId = 1, GameTimeMs = 120_000,
                Players = new List<PlayerGameInfoData>
                {
                    new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 },
                    new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 }
                },
                NewItems = new List<GameItemTypeData> { new GameItemTypeData { ItemId = 1, Quantity = 4 } }
            };
            var sim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            sim.Initialize(begin, map, 1, false);
            var bot = new LocalBattleAiBot(2, 42);
            int botStartX = sim.GetActor(2).PosX;
            int botStartY = sim.GetActor(2).PosY;
            sim.Step(3000, BattleDirection.None, false);

            bool botPlacedBomb = false;
            for (int tick = 0; tick < 80 && !sim.IsFinished; tick++)
            {
                var (dir, bomb) = bot.Decide(sim);
                if (bomb) botPlacedBomb = true;
                sim.StepOfflineBot(2, 50, dir, bomb);
                sim.Step(50, BattleDirection.None, false);
            }
            var botActor = sim.GetActor(2);
            Assert(botActor.PosX != botStartX || botActor.PosY != botStartY, "Offline AI bot should navigate away from spawn");
            Assert(botPlacedBomb, "Offline AI bot should place at least one tactical bomb");

            // Test PVE Boss creation (0x138A) + Boss damage (0x10F4) + Bun pickup/delivery (0x0FB7/0x0FB9)
            var pveBuf = new BigEndianBuffer(32);
            pveBuf.WriteUInt32(1); // 1 group
            pveBuf.WriteUInt16(101); // BossID
            pveBuf.WriteByte(2); // 2 instances
            pveBuf.WriteUInt16(0); // 0 normal items
            sim.ApplyRemoteMessage(0, ModeEventSchemas.CreatePveNpcBoss, pveBuf.ToArray());
            Assert(sim.Bosses.Count == 2 && sim.Bosses[0].Alive, "PVE Boss group should spawn 2 boss entities");

            var harmBody = new EntityHarmedEventData { ObjectId = sim.Bosses[0].BossId, Time = sim.ElapsedMs, PosX = 100, PosY = 100, LossHp = 500 }.Marshal();
            sim.ApplyRemoteMessage(0, ModeEventSchemas.PlayerBeHarmed, harmBody);
            Assert(sim.Bosses[0].Hp == 1000, $"Expected boss HP 1000 after 500 loss, got {sim.Bosses[0].Hp}");

            var getBun = new BunActionEventData { PlayerId = 1, ClientTime = sim.ElapsedMs, PosX = 60, PosY = 60, BunId = 1, BunTeamId = 2 }.Marshal();
            sim.ApplyRemoteMessage(0, ModeEventSchemas.NotifyPlayerGetBun, getBun);
            Assert(sim.BunCarrierPlayerId == 1, "Bun carrier should be P1");
            sim.ApplyRemoteMessage(0, ModeEventSchemas.NotifyPlayerPutBun, getBun);
            Assert(sim.BunCarrierPlayerId == 0 && sim.TeamBunScores[1] == 1, "Team 1 bun score should increment to 1");

            // Force offline elimination -> verify OfflineSettlement generated
            botActor.State = ActorLifeState.Dead;
            sim.Step(50, BattleDirection.None, false);
            Assert(sim.IsFinished && sim.OfflineSettlement != null && sim.OfflineSettlement.Results.Count == 2,
                "Offline solo mode should generate settlement when only 1 team survives");
            Pass("Offline Solo AI Bot + PVE Boss (0x138A/0x10F4) + Bun Objective (0x0FB7/0x0FB9)");
        }

        private static void TestOfflineBotDefeatCleanupAndChainAi()
        {
            // 1. TimedRespawn offline rule 4: bot needle self-rescue + bot finishing contact invokes MarkActorDefeated
            var map = MapDataLoader.BuildFallbackArena(201);
            map.NativeRule = 4; // TimedRespawn (Duel)
            var begin = new GameBeginData
            {
                GameId = 101, MapId = 201, SpawnSeed = 321, ItemSeed = 654,
                ArbitratorPlayerId = 1, GameTimeMs = 180_000,
                Players = new List<PlayerGameInfoData>
                {
                    new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 },
                    new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 }
                }
            };
            var sim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            sim.Initialize(begin, map, 1, false);
            sim.Step(3000, BattleDirection.None, false); // Start round clock

            var p1 = sim.GetActor(1);
            var bot2 = sim.GetActor(2);
            Assert(sim.Lifecycle == BattleLifecycleKind.TimedRespawn, "NativeRule 4 must configure TimedRespawn");

            // Bot 2 trapped on open cell (0,0) with Needle should self-rescue after >= 650 ms
            bot2.State = ActorLifeState.Trapped;
            bot2.TrappedElapsedMs = 0;
            bot2.GrantHeldAction(63, 1);
            bot2.PosX = 20;
            bot2.PosY = 20;
            for (int i = 0; i < 30 && bot2.State == ActorLifeState.Trapped; i++)
                sim.Step(50, BattleDirection.None, false);
            Assert(bot2.State == ActorLifeState.Active && bot2.NeedleCount == 0,
                $"Trapped offline bot should consume Needle and self-rescue (state={bot2.State}, needles={bot2.NeedleCount})");

            // Active bot2 crossing cell boundary onto trapped local player P1 must run MarkActorDefeated
            p1.State = ActorLifeState.Trapped;
            p1.TrappedElapsedMs = 0;
            p1.TreasureScore = 5;
            p1.GrantHeldAction(41, 1);
            p1.PosX = 60;
            p1.PosY = 20;
            for (int i = 0; i < 16 && p1.State == ActorLifeState.Trapped; i++)
            {
                sim.StepOfflineBot(2, 25, BattleDirection.Right, false);
                sim.Step(25, BattleDirection.None, false);
            }
            Assert(p1.State == ActorLifeState.Dead && p1.RespawnAtMs > sim.ElapsedMs && p1.TreasureScore == 0 && p1.TrapCount == 0,
                $"Bot finishing kill must call MarkActorDefeated (state={p1.State}, respawn={p1.RespawnAtMs}, score={p1.TreasureScore})");

            // 2. Bot trapped with 0 needles expires oxygen and calls MarkActorDefeated (RespawnAtMs > 0)
            bot2.State = ActorLifeState.Trapped;
            bot2.TrappedElapsedMs = bot2.OxygenMs - 25;
            bot2.NeedleCount = 0;
            bot2.TreasureScore = 7;
            sim.Step(50, BattleDirection.None, false);
            Assert(bot2.State == ActorLifeState.Dead && bot2.RespawnAtMs > sim.ElapsedMs && bot2.TreasureScore == 0,
                $"Bot oxygen death must call MarkActorDefeated (state={bot2.State}, respawn={bot2.RespawnAtMs}, score={bot2.TreasureScore})");

            // 3. Bomb-stopped blast ray + chain-aware danger avoidance in LocalBattleAiBot (reusable scratch grids)
            var arena = MapDataLoader.BuildFallbackArena(201);
            for (int r = 1; r < arena.Height - 1; r++)
                for (int c = 1; c < arena.Width - 1; c++)
                    if (arena.GetCell(r, c).Collision == CellCollision.Breakable)
                        arena.Cells[r * arena.Width + c].ClearToOpenGround();
            var chainSim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            chainSim.Initialize(begin, arena, 1, false);
            chainSim.Step(3000, BattleDirection.None, false);
            var cb = chainSim.GetActor(2);
            // Even row 4 has no solid pillars: (4,4) is open, (3,4)/(5,4) are open, (4,5) is still inside bomb (4,3) power=2.
            cb.PosX = 4 * 40 + 20;
            cb.PosY = 4 * 40 + 20;
            chainSim.Bombs.Add(new ActiveBomb { BombId = 9001, OwnerId = 1, Cell = new GridCell(4, 2), Power = 1, PlacedAtMs = chainSim.ElapsedMs, ExplodeAtMs = chainSim.ElapsedMs + 200 });
            chainSim.Bombs.Add(new ActiveBomb { BombId = 9002, OwnerId = 1, Cell = new GridCell(4, 3), Power = 2, PlacedAtMs = chainSim.ElapsedMs, ExplodeAtMs = chainSim.ElapsedMs + 3000 });
            var ai = new LocalBattleAiBot(2, 99);
            var (escDir, placeBomb) = ai.Decide(chainSim);
            Assert(!placeBomb && (escDir == BattleDirection.Up || escDir == BattleDirection.Down),
                $"AI standing in bomb (4,3) power=2 blast at (4,4) must dodge perpendicular, got {escDir}");

            // 4. A bubble cannot be put down in a bush: next to a box the bot walks on instead of trying it for ever.
            chainSim.Bombs.Clear();
            chainSim.Map.Cells[4 * chainSim.Map.Width + 5].Collision = CellCollision.Breakable;
            Assert(new LocalBattleAiBot(2, 99).Decide(chainSim).placeBomb, "AI next to a box must put down a bubble");
            chainSim.Map.Cells[4 * chainSim.Map.Width + 4].MapElementOccupied = true;
            var (outOfBush, inBush) = new LocalBattleAiBot(2, 99).Decide(chainSim);
            Assert(!inBush && outOfBush != BattleDirection.None, "AI in a bush next to a box must leave the bush");

            // 5. A banana peel in the only way out of the bush: over it, but not into a blast.
            foreach (var (r, c) in new[] { (3, 4), (5, 4), (4, 3) }) chainSim.Map.Cells[r * chainSim.Map.Width + c].Collision = CellCollision.Solid;
            chainSim.Map.Cells[4 * chainSim.Map.Width + 5].Collision = CellCollision.Open;
            chainSim.FieldObjects.Add(new BattleFieldObject { Id = 1, ActionId = 42, Cell = new GridCell(4, 5) });
            Assert(new LocalBattleAiBot(2, 99).Decide(chainSim) == (BattleDirection.Right, false), "AI behind a banana peel must not stand there for good");
            chainSim.Bombs.Add(new ActiveBomb { BombId = 9003, OwnerId = 1, Cell = new GridCell(4, 7), Power = 2, PlacedAtMs = chainSim.ElapsedMs, ExplodeAtMs = chainSim.ElapsedMs + 3000 });
            Assert(new LocalBattleAiBot(2, 99).Decide(chainSim) == (BattleDirection.None, false), "AI behind a banana peel must wait for the blast");
            Pass("Offline Bot Needle Self-Rescue + MarkActorDefeated Cleanup + Chain-Bomb AI Evasion");
        }

        private static void TestPhase5NativeModesAndCodecs()
        {
            // 1. Machine World (0x10EF / 0x10F0..0x10F3 / 0x115D) & Box (0x115E..0x1168 / 0x0FBE) & Prop Cancel/Trigger (0x10F5..0x10F7) & DispatchItem (0x0FAE)
            var ml = new MachineLaunchEventData { FirstTeam = 1, RoleId = 2, PlayerId = 7, Time = 4500 };
            var ml2 = MachineLaunchEventData.Parse(ml.Marshal());
            Assert(ml2.PlayerId == 7 && ml2.RoleId == 2 && ml2.Time == 4500, "MachineLaunch round-trip failed");

            var mb = new MachineBombStateEventData { PlayerId = 7, Time = 5000 };
            mb.Bombs.Add((10u, 1, 4, 6));
            var mb2 = MachineBombStateEventData.Parse(mb.Marshal());
            Assert(mb2.Bombs.Count == 1 && mb2.Bombs[0].row == 4 && mb2.Bombs[0].col == 6, "MachineBombState round-trip failed");

            var push = new PushMapElementNotifyData { PlayerId = 7, Direction = 0, Power = 2, DestinationRow = 3, DestinationCol = 5, Time = 6000, Element = new byte[] { 3, 4, 0, 0, 0, 0, 7, 0xD2 } };
            var push2 = PushMapElementNotifyData.Parse(push.Marshal());
            Assert(push2.DestinationRow == 3 && push2.DestinationCol == 5 && push2.Element[1] == 4, "PushMapElementNotify round-trip failed");

            var cancel = new CancelUsePropEventData { PlayerId = 7, PropId = 20050, Time = 6100 };
            var cancel2 = CancelUsePropEventData.Parse(cancel.Marshal());
            Assert(cancel2.PropId == 20050, "CancelUseProp round-trip failed");

            var trig = new PropTriggerEventData { PropGuid = 99, GameTime = 6200, UserId = 7, PosX = 100, PosY = 100, Dir = 1, TypeId = 20050 };
            trig.AffectedPlayers.Add((8, 140, 140, 2));
            var trig2 = PropTriggerEventData.Parse(trig.Marshal());
            Assert(trig2.AffectedPlayers.Count == 1 && trig2.AffectedPlayers[0].playerId == 8 && trig2.TypeId == 20050, "PropTrigger round-trip failed");

            var disp = new DispatchItemEventData { Time = 6300 };
            disp.Items.Add(new DispatchedGameItem { ItemId = 24, Row = 2, Col = 3 });
            disp.DelayedItems.Add(new DispatchedGameItem { ItemId = 109, DispatchTime = 70_000, Row = 4, Col = 5 });
            var disp2 = DispatchItemEventData.Parse(disp.Marshal());
            Assert(disp2.Items.Count == 1 && disp2.Items[0].ItemId == 24 && disp2.DelayedItems.Count == 1 && disp2.DelayedItems[0].DispatchTime == 70_000, "DispatchItemEventData round-trip failed");

            // 2. Native Rule 7 (Machine World) -> 4-hit NativeDurability + MachineLaunch + MachineBombState
            var mMap = MapDataLoader.BuildFallbackArena(701);
            mMap.NativeRule = 7;
            var begin7 = new GameBeginData { GameId = 507, MapId = 701, SpawnSeed = 11, ItemSeed = 22, ArbitratorPlayerId = 1 };
            begin7.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 });
            begin7.Players.Add(new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 });
            var sim7 = new Rule1BattleSimulation();
            sim7.Initialize(begin7, mMap, 1, false);
            Assert(sim7.Lifecycle == BattleLifecycleKind.NativeDurability && sim7.LocalActor.NativeHitPoints == 4, "Rule 7 should start with 4-hit NativeDurability");
            sim7.Step(3000, BattleDirection.None, false);
            Assert(sim7.TryTriggerModeSkill(), "Rule 7 mode skill should emit RequestLaunchMachine");
            Assert(sim7.OutgoingTcpEvents.Any(e => e.schemaId == ModeEventSchemas.RequestLaunchMachine), "Missing 0x10EF RequestLaunchMachine");
            sim7.ApplyRemoteMessage(2, ModeEventSchemas.NotifyMachineFree, mb.Marshal());
            Assert(sim7.Bombs.Count == 1 && sim7.Bombs[0].Cell.Equals(new GridCell(4, 6)), "NotifyMachineFree did not materialize machine bomb");
            sim7.ApplyRemoteMessage(2, ModeEventSchemas.PlayerBeHarmed, new EntityHarmedEventData { ObjectId = 1, Time = 3100, LossHp = 0 }.Marshal());
            Assert(sim7.LocalActor.NativeHitPoints == 3 && sim7.LocalActor.State == ActorLifeState.Active, "Rule 7 durability hit should reduce HP 4->3 without killing");

            // 3. Native Rule 2 (KickBomb) -> CanKickBomb on start + PlayerThrowBomb (0x1159)
            var kMap = MapDataLoader.BuildFallbackArena(202);
            kMap.NativeRule = 2;
            var sim2 = new Rule1BattleSimulation();
            sim2.Initialize(begin7, kMap, 1, false);
            Assert(sim2.LocalActor.CanKickBomb, "Rule 2 should grant CanKickBomb from start");
            sim2.Step(3000, BattleDirection.None, false);
            sim2.LocalActor.PosX = 20; sim2.LocalActor.PosY = 20; // Place deterministically at (0,0)
            sim2.Map.Cells[0 * sim2.Map.Width + 1].Collision = CellCollision.Open;
            sim2.Map.Cells[0 * sim2.Map.Width + 2].Collision = CellCollision.Open;
            sim2.Bombs.Add(new ActiveBomb { BombId = 99, OwnerId = 2, Cell = new GridCell(0, 1), Power = 2, PlacedAtMs = 3000, ExplodeAtMs = 6000 });
            Assert(sim2.TryKickAdjacentBomb(BattleDirection.Right), "Rule 2 kick failed");
            Assert(sim2.OutgoingTcpEvents.Any(e => e.schemaId == ModeEventSchemas.PlayerThrowBomb), "Rule 2 kick must emit 0x1159 PlayerThrowBomb");

            // 4. Native Rule 4 (Wrestle) -> 180s duration + TimedRespawn + Delayed Scheduled Pickups + Directional Exit Block
            var wMap = MapDataLoader.BuildFallbackArena(401);
            wMap.NativeRule = 4;
            var begin4 = new GameBeginData { GameId = 504, MapId = 401, SpawnSeed = 11, ItemSeed = 22, ArbitratorPlayerId = 1 };
            begin4.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 });
            begin4.Players.Add(new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 });
            begin4.NewItems.Add(new GameItemTypeData { ItemId = 1, Quantity = 1 });
            begin4.Items.Add(new GameItemTypeData { ItemId = 24, Quantity = 1 });
            var sim4 = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            sim4.Initialize(begin4, wMap, 1, false);
            Assert(sim4.RoundDurationMs == 180_000u && sim4.Lifecycle == BattleLifecycleKind.TimedRespawn, "Rule 4 should be 180s TimedRespawn");
            Assert(sim4.ScheduledPickups.Count == 1 && sim4.ScheduledPickups[0].DueMs >= 60_000u, "Delayed scheduled pickup not queued");
            sim4.LocalActor.PosX = 20; sim4.LocalActor.PosY = 20; // (0,0)
            // Native source exit (FUN_005cfc10 direction|0x80): leaving Right queries the reverse (Left = 2) mask bit.
            sim4.Map.Cells[0].NativeGridAttr = 0x0F0F;
            sim4.Map.Cells[0].NativeGridAttrSet = true;
            sim4.Map.Cells[0].NativePlayerExitAttr = 15 & ~2u;
            sim4.Map.Cells[0].NativePlayerExitAttrSet = true;
            sim4.Step(3000, BattleDirection.None, false);
            int startX = sim4.LocalActor.PosX;
            for (int i = 0; i < 8; i++) sim4.Step(50, BattleDirection.Right, false);
            Assert(sim4.LocalActor.CurrentCell.Col == 0 && sim4.LocalActor.PosX == startX, "Directional exit attr should block moving right out of (0,0)");
            for (int i = 0; i < 4; i++) sim4.Step(50, BattleDirection.Down, false);
            Assert(sim4.LocalActor.PosY > 20, "Down exit (reverse Up mask set) must stay open");
            sim4.LocalActor.PosX = 20; sim4.LocalActor.PosY = 20;
            sim4.LocalActor.State = ActorLifeState.Dead;
            sim4.LocalActor.RespawnAtMs = sim4.ElapsedMs + 100;
            sim4.Step(120, BattleDirection.None, false);
            Assert(sim4.LocalActor.State == ActorLifeState.Active, "TimedRespawn did not revive dead actor");
            Pass("Phase 5 Native Modes (Machine 0x10EF..0x115D, Box 0x115E..0x1168, Prop Cancel/Trigger, Rule 2 KickBomb, Rule 7 Durability, Rule 4 TimedRespawn, Directional Exit, Scheduled Supply)");
        }

        private static void TestPhase6ArbitratorObjectivesAndBossAi()
        {
            // 1. Online Rule 3 (抢包子), native conserved rules mirrored by server/internal/game/match/competitive_bun.go:
            //    each team owns a house with one home bun per member, steals the opponent bun (0x0FB7 form 0), carries it
            //    home (0x0FB9) and wins once its house holds every opponent bun. Requests are intent only.
            var bunMap = MapDataLoader.BuildFallbackArena(301);
            bunMap.NativeRule = 3;
            bunMap.ObjectiveCells.Add(new GridCell(0, 2));
            bunMap.ObjectiveCells.Add(new GridCell(12, 12));
            bunMap.Cells[0 * bunMap.Width + 2].Collision = CellCollision.Open;
            bunMap.Cells[12 * bunMap.Width + 12].Collision = CellCollision.Open;
            var bunBegin = new GameBeginData { GameId = 603, MapId = 301, SpawnSeed = 5, ItemSeed = 6, ArbitratorPlayerId = 1 };
            bunBegin.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 });
            bunBegin.Players.Add(new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 });
            var bunSim = new Rule1BattleSimulation();
            bunSim.Initialize(bunBegin, bunMap, 1, false);
            bunSim.Step(3000, BattleDirection.None, false);
            Assert(bunSim.UsesNativeBunObjective && bunSim.BunBases.Count == 2, "Rule 3 must build one bun house per spawn side");
            var myHouse = bunSim.FindBunBase(1);
            var enemyHouse = bunSim.FindBunBase(2);
            Assert(myHouse != null && enemyHouse != null && myHouse.StoredOf(1) == 1 && enemyHouse.StoredOf(2) == 1, "each house starts with one home bun per member");
            // Standing in / entering the own house with empty hands does nothing (no invented scoring).
            var idleTcp = WalkLocalInto(bunSim, myHouse.TriggerCell);
            for (int i = 0; i < 40; i++) { bunSim.Step(25, BattleDirection.None, false); idleTcp.AddRange(bunSim.OutgoingTcpEvents); }
            Assert(!bunSim.IsFinished && !idleTcp.Any(e => e.schemaId == ModeEventSchemas.NotifyPlayerGetBun || e.schemaId == GameEventSchemas.NotifyGameOver),
                "own house without a carried bun must not score or conclude");
            var stealTcp = WalkLocalInto(bunSim, enemyHouse.TriggerCell);
            var getEv = stealTcp.FirstOrDefault(e => e.schemaId == ModeEventSchemas.NotifyPlayerGetBun);
            Assert(getEv.body != null, "Arbitrator Rule 3 did not emit 0x0FB7 NotifyPlayerGetBun");
            var getData = BunActionEventData.Parse(getEv.body);
            Assert(getData.BunId == 0 && getData.BunTeamId == 2 && bunSim.TryGetCarriedBun(1, out byte carriedColour) && carriedColour == 2 &&
                   enemyHouse.StoredOf(2) == 0 && bunSim.BunCarrierPlayerId == 1, "stealing takes the opponent's home bun (form 0, colour = opponent team)");
            var homeTcp = WalkLocalInto(bunSim, myHouse.TriggerCell);
            var putEv = homeTcp.FirstOrDefault(e => e.schemaId == ModeEventSchemas.NotifyPlayerPutBun);
            Assert(putEv.body != null && BunActionEventData.Parse(putEv.body).BunTeamId == 2, "Arbitrator Rule 3 did not emit 0x0FB9 NotifyPlayerPutBun for the carried colour");
            Assert(myHouse.StoredOf(2) == 1 && bunSim.TeamBunScores[1] == 1 && !bunSim.IsCarryingBun(1), "the captured bun is stored in the depositor's own house");
            var overEv = homeTcp.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyGameOver);
            Assert(overEv.body != null && bunSim.IsFinished, "capturing every opponent bun concludes the round");
            var overData = GameOverData.Parse(overEv.body);
            Assert(overData.Results.First(r => r.PlayerId == 1).Result == GameResultCode.Win && overData.Results.First(r => r.PlayerId == 2).Result == GameResultCode.Loss,
                "the capturing team wins");

            // Non-arbitrator: 0x0FB6 is intent only, the arbitrator validates and confirms with 0x0FB7.
            var arbSim = new Rule1BattleSimulation();
            arbSim.Initialize(bunBegin, bunMap, 1, false);
            arbSim.Step(3000, BattleDirection.None, false);
            var peerBunSim = new Rule1BattleSimulation();
            peerBunSim.Initialize(bunBegin, bunMap, 2, false);
            peerBunSim.Step(3000, BattleDirection.None, false);
            var peerSteal = WalkLocalInto(peerBunSim, peerBunSim.FindBunBase(1).TriggerCell);
            var reqGet = peerSteal.FirstOrDefault(e => e.schemaId == ModeEventSchemas.RequestGetBun);
            Assert(reqGet.body != null && !peerBunSim.IsCarryingBun(2), "Non-arbitrator Rule 3 must only request (0x0FB6) and wait for the confirmation");
            var arbPeerView = arbSim.GetActor(2);
            arbPeerView.PosX = peerBunSim.LocalActor.PosX; arbPeerView.PosY = peerBunSim.LocalActor.PosY;
            arbSim.ApplyRemoteMessage(2, ModeEventSchemas.RequestGetBun, reqGet.body);
            var relayed = arbSim.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == ModeEventSchemas.NotifyPlayerGetBun);
            Assert(relayed.body != null && arbSim.TryGetCarriedBun(2, out byte peerColour) && peerColour == 1 && arbSim.BunCarrierPlayerId == 2,
                "Arbitrator did not confirm 0x0FB6 -> 0x0FB7");
            arbSim.ApplyRemoteMessage(2, ModeEventSchemas.RequestGetBun, reqGet.body);
            Assert(arbSim.OutgoingTcpEvents.Count(e => e.schemaId == ModeEventSchemas.NotifyPlayerGetBun) == 1, "a repeated request must not be confirmed twice");
            peerBunSim.ApplyRemoteMessage(1, ModeEventSchemas.NotifyPlayerGetBun, relayed.body);
            Assert(peerBunSim.IsCarryingBun(2) && peerBunSim.FindBunBase(1).StoredOf(1) == 0, "the requester applies the arbitrator's confirmation");
            // A defeated carrier drops its bun loose where it stands; the owner can take it back (form 1) and restore it.
            arbPeerView.State = ActorLifeState.Dead;
            arbSim.Step(25, BattleDirection.None, false);
            Assert(arbSim.LooseBuns.Count == 1 && arbSim.LooseBuns[0].ColourTeam == 1 && !arbSim.IsCarryingBun(2), "defeated carrier must drop the bun loose");
            GridCell looseCell = arbSim.LooseBuns[0].Cell;
            var retake = WalkLocalInto(arbSim, looseCell);
            var retakeEv = retake.FirstOrDefault(e => e.schemaId == ModeEventSchemas.NotifyPlayerGetBun);
            Assert(retakeEv.body != null && BunActionEventData.Parse(retakeEv.body).BunId == 1 && arbSim.LooseBuns.Count == 0 && arbSim.IsCarryingBun(1),
                "a loose bun is picked up with form 1");
            WalkLocalInto(arbSim, arbSim.FindBunBase(1).TriggerCell);
            Assert(arbSim.FindBunBase(1).StoredOf(1) == 1 && !arbSim.IsFinished, "returning the own bun restores the house without concluding");

            Assert(overData.GameMode == Rule1BattleSimulation.SettlementGameModeCompetitive && overData.Results.Count == 2,
                $"competitive GAME_OVER must carry settlement mode 0 and one row per participant (mode={overData.GameMode})");

            // 2. Online Rule 13 (Tank): the native base only accepts +30 / -10 / -5 from producers this client does not
            //    reproduce (server match RecordTankBaseHPChange), so a flame on the base must not author 0x15B3.
            var tankMap = MapDataLoader.BuildFallbackArena(1301);
            tankMap.NativeRule = 13;
            tankMap.ObjectiveCells.Add(new GridCell(1, 1));
            tankMap.ObjectiveCells.Add(new GridCell(1, 3));
            var tankSim = new Rule1BattleSimulation();
            tankSim.Initialize(bunBegin, tankMap, 1, false);
            tankSim.Step(3000, BattleDirection.None, false);
            tankSim.Flames.Add(new ActiveFlame { Cell = new GridCell(1, 3), OwnerId = 1, ExpireAtMs = 5000 });
            tankSim.Step(25, BattleDirection.None, false);
            Assert(!tankSim.OutgoingTcpEvents.Any(e => e.schemaId == ModeEventSchemas.RequestTankBaseHp), "Online Rule 13 must not invent 0x15B3 base damage");

            // 3. Boss Patrol AI & Offline MachineDodge / BoxPush / KickBomb setup
            var mSim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            mSim.Initialize(bunBegin, MapDataLoader.BuildFallbackArena(201), 1, false);
            mSim.ConfigureOfflineScenario(OfflinePracticeMode.MachineDodge);
            Assert(mSim.NativeRule == 7 && mSim.Lifecycle == BattleLifecycleKind.NativeDurability && mSim.LocalActor.NativeHitPoints == 4, "Offline MachineDodge init failed");
            mSim.Step(6200, BattleDirection.None, false);
            Assert(mSim.Bombs.Count > 0, "Offline MachineDodge did not spawn machine wave bombs");

            var bSim = new Rule1BattleSimulation { IsOfflineSoloMode = true };
            bSim.Initialize(bunBegin, MapDataLoader.BuildFallbackArena(201), 1, false);
            bSim.ConfigureOfflineScenario(OfflinePracticeMode.BossRaid);
            int bossStartX = bSim.Bosses[0].PosX, bossStartY = bSim.Bosses[0].PosY;
            bSim.Step(3000, BattleDirection.None, false);
            for (int i = 0; i < 10; i++) bSim.Step(50, BattleDirection.None, false);
            Assert(bSim.Bosses[0].PosX != bossStartX || bSim.Bosses[0].PosY != bossStartY, "Boss Patrol AI did not move toward player");
            Pass("Phase 6 Arbitrator GameOver (mode 0) + Online Bun(0x0FB6/0x0FB8) + no invented TankBase(0x15B3) + Boss Patrol AI + Offline MachineDodge");
        }

        private static void TestStaticCatalogs()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string serverDir = Path.Combine(repoRoot, "server");
            string localMapsDir = Path.Combine(repoRoot, "client", "Assets", "StreamingAssets", "LocalMaps");
            var catalogs = new StaticCatalogs();
            catalogs.LoadFromDirectories(localMapsDir, serverDir, ResolveOriginalClientRoot());
            Assert(catalogs.Maps.Count >= 300, $"Expected >=300 maps, got {catalogs.Maps.Count}");
            Assert(catalogs.ItemsById.Count >= 2000, $"Expected >=2000 items, got {catalogs.ItemsById.Count}");
            Assert(catalogs.CombineRecipes.Count >= 10, $"Expected >=10 combine recipes, got {catalogs.CombineRecipes.Count}");
            Assert(catalogs.PetsByTypeId.Count >= 10, $"Expected >=10 pet types, got {catalogs.PetsByTypeId.Count}");
            Assert(StaticCatalogs.GetRankTitle(1).Contains("QQ堂平民"), "Rank title mismatch");
            Assert(catalogs.GetItemCategory(1189) == "bomb", $"bubble skins must keep registry category 'bomb', got '{catalogs.GetItemCategory(1189)}'");
            string skinShopName = catalogs.ShopCommodities.Find(c => c.ItemId == 1445)?.Name;
            Assert(catalogs.GetItemName(1189) == "春雷灯笼糖泡" && skinShopName == "金龙贺岁糖泡",
                $"bubble skins must show their Daoist names after loading, got '{catalogs.GetItemName(1189)}' / '{skinShopName}'");
            string mapDescPath = Path.Combine(localMapsDir, "mapDesc.py");
            if (File.Exists(mapDescPath))
            {
                var fileMap = MapDataLoader.LoadMapFilenamesFromMapDescPy(mapDescPath);
                Assert(fileMap.Count >= 300, $"Expected mapDesc.py filename map >= 300, got {fileMap.Count}");
                Assert(catalogs.AdventureMaps.Count >= 40, $"Expected >=40 PVE adventure maps, got {catalogs.AdventureMaps.Count}");
                Assert(catalogs.MapsById.TryGetValue(801, out var m801) && m801.Family == "bun" && m801.MinPoints == 200 && !m801.RequiresItemField,
                    $"Expected map 801 (抢包子01) to be bun/200pts/no-item, got fam={m801?.Family} pts={m801?.MinPoints} item={m801?.RequiresItemField}");
                Assert(catalogs.MapsById.TryGetValue(806, out var m806) && m806.Family == "bun" && m806.MinPoints == 6000,
                    $"Expected map 806 (抢包子06) to require 6000 pts, got {m806?.MinPoints}");
                Assert(catalogs.MapsById.TryGetValue(820, out var m820) && m820.Family == "bun" && m820.RequiresItemField,
                    "Expected map 820 to require CompetitiveItem field");

                Assert(catalogs.ValidateCompetitiveMapSelection(801, RoomGameType.CompetitiveNoItem, 2, 5020, false, out _),
                    "Map 801 should be selectable at 5020 points in CompetitiveNoItem");
                Assert(!catalogs.ValidateCompetitiveMapSelection(806, RoomGameType.CompetitiveNoItem, 2, 5020, false, out string r806) && r806.Contains("6000"),
                    $"Map 806 should be rejected at 5020 points, got: {r806}");
                Assert(!catalogs.ValidateCompetitiveMapSelection(820, RoomGameType.CompetitiveNoItem, 2, 5020, false, out string r820) && r820.Contains("道具场"),
                    $"Map 820 should require item field, got: {r820}");
                Assert(catalogs.ValidateCompetitiveMapSelection(820, RoomGameType.CompetitiveItem, 2, 5020, false, out _),
                    "Map 820 should be valid in CompetitiveItem");

                var storeCheck = new ClientStateStore();
                storeCheck.ApplyEnterRoom(new EnterRoomResponseData { ResultId = 0, RoomId = 1, MapId = 201, GameType = RoomGameType.CompetitiveNoItem }, "Test");
                int vBefore = storeCheck.StateVersion;
                storeCheck.ApplyLocalMapSelected(801);
                Assert(storeCheck.MapId == 801 && storeCheck.StateVersion > vBefore, "ApplyLocalMapSelected must update MapId and bump StateVersion");
            }

            // Chat lists are capped at 120 lines, so views must dirty-check on the revision counters, never on Count.
            var chatStore = new ClientStateStore();
            for (int i = 0; i < 125; i++) chatStore.AppendLocalLobbyChat("测试", $"line {i}");
            Assert(chatStore.LobbyChat.Count == 120 && chatStore.LobbyChatRevision == 125 && chatStore.LobbyChat[119].Content == "line 124",
                $"a capped chat list must keep advancing its revision (count={chatStore.LobbyChat.Count}, rev={chatStore.LobbyChatRevision})");
            int roomChatRevision = chatStore.RoomChatRevision;
            chatStore.ApplyEnterRoom(new EnterRoomResponseData { ResultId = 0, RoomId = 2, MapId = 201, GameType = RoomGameType.CompetitiveNoItem }, "Test");
            Assert(chatStore.RoomChatRevision == roomChatRevision + 1, "entering a room must advance the room chat revision");
            int kinRevBefore = chatStore.KinChatRevision;
            chatStore.ClearKin();
            Assert(chatStore.KinChatRevision == kinRevBefore + 1, "clearing kin state must advance kin chat revision");
            Pass($"StaticCatalogs (maps={catalogs.Maps.Count}, pve={catalogs.AdventureMaps.Count}, items={catalogs.ItemsById.Count}, recipes={catalogs.CombineRecipes.Count}, pets={catalogs.PetsByTypeId.Count}, shop={catalogs.ShopCommodities.Count})");
        }

        /// <summary>A bubble skin shows only while worn (Status 1) on the role being played, and only for bubble items.</summary>
        private static void TestBubbleSkinResolution()
        {
            var catalogs = new StaticCatalogs(); // built-in seed: 1189 is a bubble skin, 9021 a ring
            ItemInfoData Item(ushort id, byte status, byte role, uint qty = 1) =>
                new ItemInfoData { ItemId = id, Quantity = qty, Status = status, RoleId = role };
            var worn = new List<ItemInfoData> { Item(9021, 1, 2), Item(1189, 1, 2) };
            Assert(catalogs.EquippedBubbleSkin(worn, 2) == 1189, "a bubble skin worn on the played role must be used");
            Assert(catalogs.EquippedBubbleSkin(worn, 1) == 0, "a skin worn on another role must not show");
            Assert(catalogs.EquippedBubbleSkin(new List<ItemInfoData> { Item(1189, 2, 0) }, 2) == 0, "a collection-cabinet (status 2) skin is not worn");
            Assert(catalogs.EquippedBubbleSkin(new List<ItemInfoData> { Item(1189, 1, 2, 0) }, 2) == 0, "a zero-quantity row is not owned");
            Assert(catalogs.EquippedBubbleSkin(new List<ItemInfoData> { Item(9021, 1, 2) }, 2) == 0, "only bubble items are skins");
            Assert(catalogs.GetEquipmentSlot(1189) == "bubble", "bubble skin must resolve to bubble loadout slot");
            Assert(catalogs.GetEquipmentSlot(199) == "platform_effect", "platform effect 199 must resolve to platform_effect slot");
            Assert(catalogs.GetEquipmentSlot(9021) == null, "ring item 9021 should not claim a role loadout slot");
            Pass("Bubble skin resolution (worn + role + category)");
        }

        /// <summary>Battle cosmetics follow the same rule as bubble skins, and a try-on covers a slot only until it expires.</summary>
        private static void TestBattleCosmeticsAndTryOns()
        {
            var catalogs = new StaticCatalogs(); // built-in seed: 1189 is a bubble skin
            catalogs.ItemsById[7001] = new ItemCatalogEntry { Id = 7001, Category = "huanying" };
            catalogs.ItemsById[7002] = new ItemCatalogEntry { Id = 7002, Category = "footprint" };
            catalogs.ItemsById[7003] = new ItemCatalogEntry { Id = 7003, Category = "enter" };
            catalogs.ItemsById[7004] = new ItemCatalogEntry { Id = 7004, Category = "footprint" };
            ItemInfoData Worn(ushort id, byte role) => new ItemInfoData { ItemId = id, Quantity = 1, Status = 1, RoleId = role };
            var items = new List<ItemInfoData> { Worn(1189, 2), Worn(7001, 2), Worn(7002, 2), Worn(7003, 1) };

            BattleCosmetics worn = catalogs.EquippedBattleCosmetics(items, 2);
            Assert(worn.Bubble == 1189 && worn.Phantom == 7001 && worn.Footprint == 7002, "cosmetics worn on the played role must show");
            Assert(worn.Entrance == 0, "an entrance worn on another role must not show");
            BattleCosmetics none = catalogs.EquippedBattleCosmetics(new List<ItemInfoData>(), 2);
            Assert(none.Bubble == 0 && none.Phantom == 0 && none.Footprint == 0 && none.Entrance == 0, "nothing worn = default look");

            var tryOns = new List<CommerceTryOn>
            {
                new CommerceTryOn { ItemId = 7003, ExpiresAtUnix = 100 },  // expired
                new CommerceTryOn { ItemId = 7004, ExpiresAtUnix = 2000 }, // running: covers the worn footprint
            };
            BattleCosmetics tried = catalogs.WithTryOns(worn, tryOns, nowUnix: 1000);
            Assert(tried.Footprint == 7004 && tried.Entrance == 0, "only a running try-on may replace a slot");
            Assert(tried.Bubble == 1189 && tried.Phantom == 7001, "a try-on must leave the other slots alone");
            Pass("Battle cosmetics (worn per role) + try-on overlay");
        }

        /// <summary>A room theme and a name card follow the player when they change role in the room, and every client picks the same one.</summary>
        private static void TestWaitingRoomItems()
        {
            var catalogs = new StaticCatalogs();
            catalogs.ItemsById[7001] = new ItemCatalogEntry { Id = 7001, Category = "bg" };
            catalogs.ItemsById[7002] = new ItemCatalogEntry { Id = 7002, Category = "bg" };
            catalogs.ItemsById[7003] = new ItemCatalogEntry { Id = 7003, Category = "namecard" };
            ItemInfoData Item(ushort id, byte status, byte role, uint qty = 1) =>
                new ItemInfoData { ItemId = id, Quantity = qty, Status = status, RoleId = role };
            var items = new List<ItemInfoData> { Item(7003, 1, 5), Item(7002, 1, 5), Item(7001, 1, 2) };

            Assert(catalogs.WornRoomItem(items, 5, "background") == 7002, "the theme worn on the role being played comes first");
            Assert(catalogs.WornRoomItem(items, 9, "background") == 7001, "a role without a theme keeps the player's theme");
            items.Reverse();
            Assert(catalogs.WornRoomItem(items, 9, "background") == 7001, "the order of the inventory must not change which theme shows");
            Assert(catalogs.WornRoomItem(items, 9, "namecard") == 7003, "the name card is looked up in its own slot");
            Assert(catalogs.WornRoomItem(new List<ItemInfoData> { Item(7001, 0, 0), Item(7001, 2, 0), Item(7002, 1, 1, 0) }, 1, "background") == 0,
                "a theme in the backpack, in the cabinet or no longer owned must not show");
            Assert(catalogs.WornRoomItem(null, 1, "background") == 0, "a member without items has no theme");
            Pass("Waiting room items (theme + name card follow the player)");
        }

        private sealed class FakeCommerceTransport : ICommerceTransport
        {
            public readonly Queue<CommerceHttpResult> Answers = new Queue<CommerceHttpResult>();
            public readonly List<(string method, string url, string body, string token)> Sent = new List<(string, string, string, string)>();

            /// <summary>When set, the next request waits for this answer instead of taking one from the queue.</summary>
            public TaskCompletionSource<CommerceHttpResult> Held;

            public void Answer(int status, string body) => Answers.Enqueue(new CommerceHttpResult { Status = status, Body = body });

            public Task<CommerceHttpResult> SendAsync(string method, string url, string jsonBody, string bearerToken)
            {
                Sent.Add((method, url, jsonBody, bearerToken));
                if (Held == null) return Task.FromResult(Answers.Dequeue());
                Task<CommerceHttpResult> held = Held.Task;
                Held = null;
                return held;
            }
        }

        /// <summary>The commerce client: request shapes, answer parsing, error kinds, and one request id across lost answers.</summary>
        private static async Task TestCommerceClientAsync()
        {
            var http = new FakeCommerceTransport();
            var client = new CommerceClient(http, "http://shop.test/");

            http.Answer(200, "{\"uin\":1000001,\"token\":\"tok\",\"expires_at\":99}");
            CommerceSession session = await client.LoginAsync("dev", "a\"b\\c");
            Assert(session.Uin == 1000001 && session.Token == "tok" && session.GamePassword == "" && client.SignedIn && client.Uin == 1000001, "login must return the session");
            Assert(http.Sent[0].method == "POST" && http.Sent[0].url == "http://shop.test/v1/auth/login" && http.Sent[0].token == null,
                "login is an unauthenticated POST to /v1/auth/login");
            Assert(http.Sent[0].body == "{\"provider\":\"dev\",\"credential\":\"a\\\"b\\\\c\"}", $"request strings must be JSON-escaped, got {http.Sent[0].body}");

            http.Answer(200, "{\"items\":[{\"sku\":\"bubble-1189\",\"item_id\":1189,\"price\":120},{\"sku\":\"bubble-1445\",\"item_id\":1445,\"price\":121}," +
                             "{\"sku\":\"theme-2435\",\"item_id\":2435,\"price\":180}]," +
                             "\"series\":[{\"sku\":\"series-1\",\"name\":\"新春系列\",\"item_ids\":[1189,1445,2435]}],\"series_percent\":85," +
                             "\"topups\":[{\"product_id\":\"spirit-60\",\"amount_cents\":600,\"spirit\":60}]," +
                             "\"pass_volumes\":[{\"volume\":1,\"sku\":\"pass-1\",\"price\":180,\"free\":[0,11],\"premium\":[20,21]}]," +
                             "\"ads_enabled\":true,\"payment_providers\":[\"dev\"]}");
            CommerceCatalog catalog = await client.GetCatalogAsync();
            Assert(catalog.Items.Count == 3 && catalog.Items[0].Sku == "bubble-1189" && catalog.Items[0].ItemId == 1189 && catalog.Items[0].Price == 120, "catalog items");
            Assert(catalog.TopUps[0].ProductId == "spirit-60" && catalog.TopUps[0].AmountCents == 600 && catalog.TopUps[0].Spirit == 60, "catalog top-ups");
            Assert(catalog.PassVolumes[0].Sku == "pass-1" && catalog.PassVolumes[0].Free[1] == 11 && catalog.PassVolumes[0].Premium[0] == 20, "catalog pass volumes");
            Assert(catalog.AdsEnabled && catalog.PaymentProviders.Count == 1 && catalog.PaymentProviders[0] == "dev", "catalog switches");
            // The sums of the service's TestSeriesPriceCoversOnlyWhatIsMissing: a purchase at another price is refused.
            foreach (var (held, missing, shelf, together) in new[] { ("", "1189 1445 2435", 421, 358), ("2435", "1189 1445", 241, 205), ("1189 1445", "2435", 180, 153), ("1189 1445 2435", "", 0, 0) })
            {
                string got = string.Join(" ", catalog.MissingOf(catalog.Series[0], id => Array.IndexOf(held.Split(' '), id.ToString()) >= 0, out long shelfPrice, out long price));
                Assert(got == missing && shelfPrice == shelf && price == together, $"holding '{held}', a series sells '{got}' for {price} instead of {shelfPrice}");
            }
            Assert(catalog.Series[0].Sku == "series-1" && catalog.Series[0].Name == "新春系列", "catalog series");
            Assert(catalog.AllItemIds().SetEquals(new uint[] { 1189, 1445, 2435, 0, 11, 20, 21 }), "goods of the shelf and of both pass tracks are kept out of the sugar-coin shop");

            http.Answer(200, "{\"uin\":1000001,\"balance\":-120,\"items\":[{\"item_id\":1189,\"delivered\":true},{\"item_id\":1445,\"delivered\":false}]," +
                             "\"premium_volumes\":[1],\"gifts_received\":[{\"id\":9,\"from_uin\":1000002,\"from_name\":\"小明\",\"item_id\":1445,\"sent_at\":1700000001}],\"gifts_left_this_week\":4,\"ads_left_this_week\":13,\"try_ons\":[{\"item_id\":1445,\"expires_at\":1700000000}]}");
            CommerceMe me = await client.GetMeAsync();
            Assert(http.Sent[2].method == "GET" && http.Sent[2].body == null && http.Sent[2].token == "tok", "authenticated requests carry the session token");
            Assert(me.Balance == -120 && me.Items.Count == 2 && me.Items[0].Delivered && !me.Items[1].Delivered, "a balance may be negative; delivery flags are per item");
            Assert(me.PremiumVolumes[0] == 1 && me.GiftsLeftThisWeek == 4 && me.AdsLeftThisWeek == 13, "weekly counters");
            Assert(me.GiftsReceived.Count == 1 && me.GiftsReceived[0].Id == 9 && me.GiftsReceived[0].FromUin == 1000002 && me.GiftsReceived[0].FromName == "小明" &&
                   me.GiftsReceived[0].ItemId == 1445 && me.GiftsReceived[0].SentAtUnix == 1700000001, "who sent what");
            Assert(me.TryOns[0].ItemId == 1445 && me.TryOns[0].ExpiresAtUnix == 1700000000, "try-ons");

            http.Answer(200, "{\"points\":30,\"volumes\":[{\"volume\":1,\"progress\":30,\"tiers_reached\":2,\"premium\":true," +
                             "\"claimed_free\":[2],\"claimed_premium\":[],\"claimable\":2}]}");
            CommercePass pass = await client.ClaimPassAsync(1);
            Assert(http.Sent[3].url.EndsWith("/v1/pass/claim") && http.Sent[3].body == "{\"volume\":1}", "claim names the volume");
            Assert(pass.Points == 30 && pass.Volumes[0].TiersReached == 2 && pass.Volumes[0].Premium && pass.Volumes[0].ClaimedFree[0] == 2 &&
                   pass.Volumes[0].ClaimedPremium.Count == 0 && pass.Volumes[0].Claimable == 2, "pass state");

            // Two answers are lost (status 0), the third arrives: the same request id is sent every time, so the service charges once.
            int before = http.Sent.Count;
            http.Answer(0, null);
            http.Answer(0, null);
            http.Answer(200, "{\"id\":7,\"sku\":\"bubble-1189\",\"price\":120,\"recipient_uin\":1000002,\"item_id\":1189,\"balance\":180}");
            CommercePurchase bought = await client.PurchaseAsync("req-1", "bubble-1189", 120, 1000002);
            Assert(http.Sent.Count == before + 3 && http.Sent[before].body == http.Sent[before + 2].body &&
                   http.Sent[before].body == "{\"request_id\":\"req-1\",\"sku\":\"bubble-1189\",\"price\":120,\"recipient_uin\":1000002}",
                "a lost answer must be retried with the identical request");
            Assert(bought.Id == 7 && bought.RecipientUin == 1000002 && bought.ItemId == 1189 && bought.Balance == 180, "purchase result");

            http.Answer(0, null);
            http.Answer(0, null);
            http.Answer(0, null);
            Assert(await CommerceKindAsync(() => client.PurchaseAsync("req-2", "bubble-1189", 120)) == CommerceException.Network, "three lost answers surface as a network error");
            Assert(http.Sent[http.Sent.Count - 1].body == "{\"request_id\":\"req-2\",\"sku\":\"bubble-1189\",\"price\":120}", "a purchase for oneself names no recipient");

            http.Answer(402, "{\"error\":\"insufficient_funds\",\"message\":\"balance 0 is below price 120\"}");
            Assert(await CommerceKindAsync(() => client.PurchaseAsync("req-3", "bubble-1189", 120)) == "insufficient_funds", "the service's error kind must reach the caller");
            http.Answer(502, "<html>bad gateway</html>");
            Assert(await CommerceKindAsync(() => client.GetMeAsync()) == "http_502", "a non-JSON error still becomes a CommerceException");
            http.Answer(200, "<html>sign in to this Wi-Fi</html>");
            Assert(await CommerceKindAsync(() => client.GetMeAsync()) == CommerceException.Network, "a 2xx that is not this API's JSON must not be read as an empty success");
            http.Answer(401, "{\"error\":\"unauthorized\",\"message\":\"sign in again\"}");
            Assert(await CommerceKindAsync(() => client.GetMeAsync()) == CommerceException.Unauthorized && !client.SignedIn, "an expired session signs the client out");
            client.SignOut();
            Assert(client.Uin == 0, "signing out forgets the account");

            // An answer that crosses a sign-out belongs to the previous player: it must not sign anyone in or be delivered.
            var crossing = http.Held = new TaskCompletionSource<CommerceHttpResult>();
            Task<CommerceSession> lateLogin = client.LoginAsync("dev", "1000001");
            client.SignOut();
            crossing.SetResult(new CommerceHttpResult { Status = 200, Body = "{\"uin\":1000001,\"token\":\"old\"}" });
            Assert(await CommerceKindAsync(() => lateLogin) == CommerceException.Unauthorized && !client.SignedIn && client.Uin == 0,
                "a sign-in answered after a sign-out must not be installed");

            // "Expired" for a request sent with an older token must not end the session that replaced it.
            http.Answer(200, "{\"uin\":1000002,\"token\":\"t1\"}");
            await client.LoginAsync("dev", "1000002");
            var stale = http.Held = new TaskCompletionSource<CommerceHttpResult>();
            Task<CommerceMe> sentWithT1 = client.GetMeAsync();
            http.Answer(200, "{\"uin\":1000002,\"token\":\"t2\"}");
            await client.LoginAsync("dev", "1000002");
            stale.SetResult(new CommerceHttpResult { Status = 401, Body = "{\"error\":\"unauthorized\",\"message\":\"expired\"}" });
            Assert(await CommerceKindAsync(() => sentWithT1) == CommerceException.Unauthorized && client.SignedIn, "a newer session survives an older token's expiry");
            http.Answer(200, "{\"balance\":5}");
            await client.GetMeAsync();
            Assert(http.Sent[http.Sent.Count - 1].token == "t2", "requests go on with the newer token");

            // Garbage must end, not spin: the parser reads answers that come off the network.
            StaticCatalogs.MiniJson.Parse("[<garbage");
            StaticCatalogs.MiniJson.Parse("{\"a\":[1,,<");
            Pass("Commerce client (requests, parsing, error kinds, idempotent retry, sign-out drops late answers)");
        }

        private static async Task<string> CommerceKindAsync(Func<Task> call)
        {
            try
            {
                await call();
                return "no error";
            }
            catch (CommerceException e)
            {
                return e.Kind;
            }
        }

        /// <summary>Items the commerce service reports as delivered join the local inventory once; undelivered ones wait.</summary>
        private static void TestCommerceStateMerge()
        {
            var store = new ClientStateStore();
            store.UpsertInventoryItems(new List<ItemInfoData> { new ItemInfoData { ItemId = 1189, Quantity = 1, Status = 1, RoleId = 2 } });
            var me = new CommerceMe { Balance = 60 };
            me.Items.Add(new CommerceOwnedItem { ItemId = 1189, Delivered = true });
            me.Items.Add(new CommerceOwnedItem { ItemId = 1445, Delivered = true });
            me.Items.Add(new CommerceOwnedItem { ItemId = 1500, Delivered = false });
            int version = store.StateVersion;
            store.ApplyCommerceMe(me);
            store.ApplyCommerceMe(me);
            Assert(store.Inventory.Count == 2 && store.StateVersion > version, $"delivered items join the inventory once (count={store.Inventory.Count})");
            Assert(store.Inventory[0].Status == 1 && store.Inventory[0].RoleId == 2, "an item already in the inventory keeps its equip state");
            ItemInfoData added = store.Inventory[1];
            Assert(added.ItemId == 1445 && added.Quantity == 1 && added.Status == 0 && added.AvailPeriod == uint.MaxValue, "a delivered item arrives unworn and permanent");
            Assert(store.CommerceMe.Balance == 60, "the wallet is kept");
            store.ResetAll();
            Assert(store.CommerceMe == null && store.CommerceCatalog == null && store.CommercePass == null, "logout clears the commerce state");
            Pass("Commerce state (delivered items merge into the inventory)");
        }

        /// <summary>$QQTANG_ORIG_CLIENT_DIR, else the ~/Downloads locations tools/prepare-art-cache.py probes.</summary>
        internal static string ResolveOriginalClientRoot()
        {
            string env = Environment.GetEnvironmentVariable("QQTANG_ORIG_CLIENT_DIR");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env)) return env;
            string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            string[] candidates =
            {
                Path.Combine(downloads, "ABDM", "Compressed", "QQTang-Local", "QQTang-Local", "runtime", "client-patched"),
                Path.Combine(downloads, "QQTang-Local", "QQTang-Local", "runtime", "client-patched"),
                Path.Combine(downloads, "QQTang-Local", "runtime", "client-patched")
            };
            foreach (string c in candidates)
                if (Directory.Exists(c)) return c;
            return candidates[0];
        }

        private static void TestRealMapFileIfPresent()
        {
            string repoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
            string localMapsDir = Path.Combine(repoRoot, "client", "Assets", "StreamingAssets", "LocalMaps");
            string mapElemPath = Path.Combine(localMapsDir, "mapElem.py");
            string mapPath = Path.Combine(localMapsDir, "town01_4.map");
            if (!File.Exists(mapElemPath) || !File.Exists(mapPath))
            {
                string clientRoot = ResolveOriginalClientRoot();
                mapElemPath = Path.Combine(clientRoot, "object", "mapElem", "mapElem.py");
                mapPath = Path.Combine(clientRoot, "map", "town01_4.map");
            }
            if (!File.Exists(mapElemPath) || !File.Exists(mapPath))
            {
                Console.WriteLine("[SKIP] Real .map parse (local maps not present)");
                return;
            }
            var elements = MapDataLoader.LoadMapElementsPy(mapElemPath);
            Assert(elements.Count > 500, $"Expected >500 map elements, got {elements.Count}");
            Assert(elements.TryGetValue(3019, out var elem3019) && elem3019.Width == 4 && elem3019.Height == 2 && elem3019.OffsetY == 30,
                "Expected elem 3019 (4x2 Daoist temple) geometry/offset to parse from mapElem.py");

            var parsed = MapDataLoader.ParseMapBytes(201, File.ReadAllBytes(mapPath), elements);
            Assert(parsed.Width == 15 && parsed.Height == 13 && parsed.SpawnGroupA.Count > 0,
                $"Unexpected real .map geometry {parsed.Width}x{parsed.Height}");
            int groundCount = parsed.VisualObjects.Count(v => v.Layer == 2);
            int sceneCount = parsed.VisualObjects.Count(v => v.Layer == 1);
            Assert(groundCount == 195 && sceneCount > 50,
                $"Expected Layer 2 ground=195 and Layer 1 scene>50 in town01_4.map, got ground={groundCount}, scene={sceneCount}");
            Assert(parsed.Cells[0].VisualGroundElementId == 3002 || parsed.Cells[0].VisualGroundElementId == 3003,
                $"Expected cell 0 VisualGroundElementId to be Layer 2 tile (3002/3003), got {parsed.Cells[0].VisualGroundElementId}");

            string bunMapPath = Path.Combine(Path.GetDirectoryName(mapPath), "bun01_8.map");
            if (File.Exists(bunMapPath))
            {
                var bunParsed = MapDataLoader.ParseMapBytes(801, File.ReadAllBytes(bunMapPath), elements);
                int bunGround = bunParsed.VisualObjects.Count(v => v.Layer == 2);
                int bunScene = bunParsed.VisualObjects.Count(v => v.Layer == 1);
                Assert(bunParsed.NativeRule == 3 && bunParsed.Width == 15 && bunParsed.Height == 13 && bunGround > 100 && bunScene > 50,
                    $"Unexpected bun01_8.map parse: rule={bunParsed.NativeRule}, {bunParsed.Width}x{bunParsed.Height}, L2={bunGround}, L1={bunScene}");
            }
            Pass($"Real .map parser ({elements.Count} elements, {parsed.Width}x{parsed.Height}, L2 ground={groundCount}, L1 scene={sceneCount}, 4x2 offset + bun01_8 rule=3 OK)");
        }

        /// <param name="judgedRounds">
        /// Switched on in the server, but the second client cannot judge, like the original one: everything goes the ordinary way.
        /// </param>
        private static async Task TestLiveGoServerEndToEndAsync(bool judgedRounds, Action<string> Pass)
        {
            string deliberateRefusal = null; // the forged 0x0FA9 of the log-scanner self-check (section 7b)

            // 1./2. qqt-server, built from our monorepo's server/, with isolated settings on free ports
            using LiveServer live = await LiveServer.StartAsync(accounts: 2, points: 5000, judgedRounds);
            if (live == null)
            {
                Console.WriteLine("[SKIP] Live Go server E2E (no data for the server: neither QQTang-Local/runtime/client-patched nor enough local copies)");
                return;
            }
            int gamePort = live.GamePort, shopPort = live.ShopPort;
            string logPath = live.LogPath, clientPatchedRoot = live.DataRoot;

            try
            {
                using var c1 = new QqtangSessionClient();
                using var c2 = new QqtangSessionClient();

                // 3. Authenticate & Login both clients via QQTAUTH1 + 0x0064 + UDP Type-1
                var login1 = await c1.ConnectAndLoginAsync("127.0.0.1", gamePort, 1000001, "123456", roleId: 1);
                var login2 = await c2.ConnectAndLoginAsync("127.0.0.1", gamePort, 1000002, "123456", roleId: 2);
                if (judgedRounds) await c2.SendGameEventTcpAsync(0, JudgedRound.AnnounceSchema, new byte[2]); // rules version 0: none
                Assert(login1.PlayerId > 0 && login2.PlayerId > 0 && login1.PlayerId != login2.PlayerId,
                    $"Invalid player IDs {login1.PlayerId}/{login2.PlayerId}");

                // Wait briefly for UDP Type-1 presence reply
                for (int i = 0; i < 20 && (!c1.UdpPresenceConfirmed || !c2.UdpPresenceConfirmed); i++)
                    await Task.Delay(50);
                Assert(c1.UdpPresenceConfirmed && c2.UdpPresenceConfirmed, "UDP Type-1 presence not confirmed");
                Pass($"Live Go Server Login + QQTAUTH1 + UDP Presence (P1={login1.PlayerId}, P2={login2.PlayerId})");

                // 4. Create room, select map 201 (中国城01), join, change team, ready, start
                ushort roomId = await c1.CreateRoomAsync("UnityTestRoom", RoomPropertyFlag.Standard, RoomGameType.CompetitiveNoItem);
                Assert(roomId > 0, "CreateRoom returned roomId=0");
                await c1.SelectMapAsync(roomId, 201, RoomGameType.CompetitiveNoItem);

                var rooms = await c2.RefreshRoomListAsync();
                Assert(rooms.Rooms.Any(r => r.RoomId == roomId), "Room not visible in RoomList");

                var enter2 = await c2.EnterRoomAsync(roomId, roleId: 2);
                Assert(enter2.ResultId == 0 && enter2.RoomId == roomId && enter2.Players.Count == 2,
                    $"EnterRoom failed: res={enter2.ResultId} count={enter2.Players.Count}");

                await c2.ChangeTeamAsync(roomId, 2);
                await c2.SetReadyAsync(roomId, true);
                ushort startRes = await c1.StartGameAsync(roomId);
                Assert(startRes == 0, $"StartGame rejected with 0x{startRes:X4}");

                // 5. Receive GameBeginNotify (0x0089) on both clients
                GameBeginData begin1 = await WaitForCommandAsync(c1, GameCommands.GameBeginNotify, p => GameBeginData.ParseLengthPrefixed(p.Payload));
                GameBeginData begin2 = await WaitForCommandAsync(c2, GameCommands.GameBeginNotify, p => GameBeginData.ParseLengthPrefixed(p.Payload));
                Assert(begin1.GameId == begin2.GameId && begin1.MapId == 201 && begin1.Players.Count == 2,
                    "GameBegin mismatch between clients");
                Pass($"Live Lobby -> Room({roomId}) -> StartGame -> GameBegin(GameID={begin1.GameId}, Map={begin1.MapId})");

                // 6. Exchange realtime QQTPPP Type-2 UDP movement + bomb placement
                var mapElems = MapDataLoader.LoadMapElementsPy(Path.Combine(clientPatchedRoot, "object", "mapElem", "mapElem.py"));
                string townMapFile = Path.Combine(clientPatchedRoot, "map", "town01.map");
                var mapData = File.Exists(townMapFile)
                    ? MapDataLoader.ParseMapBytes(201, File.ReadAllBytes(townMapFile), mapElems)
                    : MapDataLoader.BuildFallbackArena(201);

                var sim1 = new Rule1BattleSimulation();
                var sim2 = new Rule1BattleSimulation();
                sim1.Initialize(begin1, mapData, c1.PlayerId, false);
                sim2.Initialize(begin2, mapData, c2.PlayerId, false);
                sim1.Step(3000, BattleDirection.None, false);
                sim2.Step(3000, BattleDirection.None, false);

                sim1.Step(100, BattleDirection.Right, true);
                var peersForC1 = new List<LegacyUdpMulticastTarget>
                {
                    new LegacyUdpMulticastTarget { PlayerId = c2.PlayerId, Uin = c2.Uin }
                };
                await c1.SendPeerGameplayAsync(begin1.GameId, sim1.ElapsedMs, peersForC1, sim1.OutgoingPeerEvents, mirrorReliableTcp: true);

                // Verify C2 receives C1's movement & bomb over live QQTPPP UDP relay!
                GameplayBatch receivedBatch = null;
                for (int i = 0; i < 40; i++)
                {
                    if (c2.TryDequeueUdpBatch(out receivedBatch)) break;
                    await Task.Delay(50);
                }
                Assert(receivedBatch != null && receivedBatch.GameId == begin1.GameId && receivedBatch.Entries.Count == 1,
                    "C2 did not receive QQTPPP Type-2 UDP batch from C1");
                foreach (var msg in receivedBatch.Entries[0].Package.Messages)
                    sim2.ApplyRemoteMessage(receivedBatch.Entries[0].Package.PlayerId, msg.DataId, msg.Data);
                Assert(sim2.Bombs.Count == 1, "C2 simulation did not materialize C1's relayed bomb");
                Pass("Live QQTPPP Type-2 UDP Relay (PlayerMove + PlayerUseBomb synced C1 -> Go Server -> C2)");

                // 6b. A sender that goes silent (a defeated player sends no heartbeat) still delivers the repeats of its
                // last key package in two datagrams of their own; the receiver's sequence filter drops every copy.
                var liveDedupe = new PeerMessageDeduplicator();
                foreach (var msg in receivedBatch.Entries[0].Package.Messages)
                    liveDedupe.TryAccept(receivedBatch.Entries[0].Package.PlayerId, msg.Sequence);
                Assert(c1.HasPendingGameplayRepeats, "a key package must owe its repeats after the first datagram");
                await c1.FlushGameplayRepeatsAsync(begin1.GameId, peersForC1);
                await c1.FlushGameplayRepeatsAsync(begin1.GameId, peersForC1);
                Assert(!c1.HasPendingGameplayRepeats, "two repeat datagrams settle the redundancy window");
                await c1.FlushGameplayRepeatsAsync(begin1.GameId, peersForC1); // nothing left: must not send a datagram
                int repeatBatches = 0, repeatedMessages = 0, freshMessages = 0;
                for (int i = 0; i < 40 && repeatBatches < 2; i++)
                {
                    if (!c2.TryDequeueUdpBatch(out var repeatBatch)) { await Task.Delay(50); continue; }
                    repeatBatches++;
                    foreach (var repeatEntry in repeatBatch.Entries)
                    {
                        foreach (var msg in repeatEntry.Package.Messages)
                        {
                            repeatedMessages++;
                            if (liveDedupe.TryAccept(repeatEntry.Package.PlayerId, msg.Sequence)) freshMessages++;
                        }
                    }
                }
                await Task.Delay(200);
                Assert(repeatBatches == 2 && repeatedMessages > 0 && freshMessages == 0 && !c2.TryDequeueUdpBatch(out _),
                    $"expected exactly two repeat-only datagrams (batches={repeatBatches}, messages={repeatedMessages}, fresh={freshMessages})");
                Pass("Live QQTPPP tail repeats (silent sender still delivers its last key package twice more; copies are dropped by sequence)");

                // 7. Report C2 death over TCP GameEvent (0x0083) -> verify Go server settles match with NotifyGameOver (0x0FBB)
                var death = new PlayerDeathMessage
                {
                    PlayerId = c2.PlayerId,
                    ClientTime = sim2.ElapsedMs,
                    PosX = (ushort)sim2.LocalActor.PosX,
                    PosY = (ushort)sim2.LocalActor.PosY
                };
                await c2.SendGameEventTcpAsync(roomId, GameEventSchemas.NotifyPlayerDie, death.Marshal());

                GameOverData over1 = await WaitForGameOverAsync(c1);
                GameOverData over2 = await WaitForGameOverAsync(c2);
                Assert(over1 != null && over2 != null && over1.Results.Count == 2, "Missing GameOver settlement");
                var p1Res = over1.Results.First(r => r.PlayerId == c1.PlayerId);
                var p2Res = over1.Results.First(r => r.PlayerId == c2.PlayerId);
                Assert(p1Res.Result == GameResultCode.Win && p2Res.Result == GameResultCode.Loss,
                    $"Unexpected settlement: P1={p1Res.Result} P2={p2Res.Result}");
                Pass($"Live Match Settlement (P1={p1Res.Result}, P2={p2Res.Result})");

                // 7b. Rematch in the same room: a contact kill resolved by the elected rule object. The arbitrator is the
                // victim, so the toucher's REQUEST_KILL_PLAYER (0x0FA8) must cross the live Type-2 relay, the arbitrator
                // must answer NOTIFY_PLAYER_BE_KILLED (0x0FA9) with its death-drop list, the toucher must apply that
                // answer, and the server must accept every reliable copy and credit exactly one kill.
                int rejectionsBefore = ReadServerRejections(logPath).Count;
                ushort rematchRes = 0xFFFF;
                for (int attempt = 0; attempt < 10 && rematchRes != 0; attempt++)
                {
                    if (attempt > 0) await Task.Delay(200);
                    await c2.SetReadyAsync(roomId, true); // CompleteMatch cleared the ready flags
                    rematchRes = await c1.StartGameAsync(roomId);
                }
                Assert(rematchRes == 0, $"Rematch StartGame rejected with 0x{rematchRes:X4}");
                GameBeginData rb1 = await WaitForCommandAsync(c1, GameCommands.GameBeginNotify, p => GameBeginData.ParseLengthPrefixed(p.Payload));
                GameBeginData rb2 = await WaitForCommandAsync(c2, GameCommands.GameBeginNotify, p => GameBeginData.ParseLengthPrefixed(p.Payload));
                Assert(rb1.GameId == rb2.GameId && rb1.GameId != begin1.GameId && rb1.MapId == 201 && rb1.Players.Count == 2,
                    "Rematch GameBegin mismatch between clients");
                Assert(rb1.ArbitratorPlayerId == c1.PlayerId || rb1.ArbitratorPlayerId == c2.PlayerId,
                    $"Rematch arbitrator {rb1.ArbitratorPlayerId} is not a participant");
                bool c1Arbitrates = rb1.ArbitratorPlayerId == c1.PlayerId;
                var victim = new LiveMatchClient(c1Arbitrates ? c1 : c2, roomId, c1Arbitrates ? rb1 : rb2, mapData);
                var toucher = new LiveMatchClient(c1Arbitrates ? c2 : c1, roomId, c1Arbitrates ? rb2 : rb1, mapData);
                ushort victimId = victim.Client.PlayerId, toucherId = toucher.Client.PlayerId;
                victim.Peers.Add(new LegacyUdpMulticastTarget { PlayerId = toucherId, Uin = toucher.Client.Uin });
                toucher.Peers.Add(new LegacyUdpMulticastTarget { PlayerId = victimId, Uin = victim.Client.Uin });
                var victimOnToucher = toucher.Sim.GetActor(victimId);
                Assert(victimOnToucher != null && victimOnToucher.TeamId != toucher.Sim.LocalActor.TeamId, "The rematch needs opposing teams");

                // Log-scanner self-check, so "no refused packet" below means something: the server refuses a
                // NOTIFY_PLAYER_BE_KILLED from anyone but the elected rule object (probe requireMatchArbitrator).
                var forged = new PlayerKilledMessage
                {
                    Interaction = new PlayerInteractionMessage { PlayerId = toucherId, DestinationPlayerId = victimId }
                };
                await toucher.Client.SendGameEventTcpAsync(roomId, GameEventSchemas.NotifyPlayerKilled, forged.Marshal());
                List<string> refusedSoFar = ReadServerRejections(logPath);
                for (int i = 0; i < 40 && refusedSoFar.Count == rejectionsBefore; i++)
                {
                    await Task.Delay(50);
                    refusedSoFar = ReadServerRejections(logPath);
                }
                Assert(refusedSoFar.Count == rejectionsBefore + 1 &&
                       DescribeRejection(refusedSoFar[rejectionsBefore]).Contains("is not the competitive match arbitrator"),
                    "The server must refuse a non-arbitrator's 0x0FA9 and the log scanner must see it: " +
                    string.Join(" | ", refusedSoFar.Skip(rejectionsBefore).Select(DescribeRejection)));
                deliberateRefusal = DescribeRejection(refusedSoFar[rejectionsBefore]);
                rejectionsBefore = refusedSoFar.Count;
                for (int i = 0; i < 120; i++) // Ready/Go
                {
                    await victim.FrameAsync();
                    await toucher.FrameAsync();
                }

                // The arbitrator drops a bubble where it stands and stays on it until its own blast traps it.
                await victim.FrameAsync(bomb: true);
                await toucher.FrameAsync();
                Assert(victim.Sim.Bombs.Count == 1, "The arbitrator's bubble was not placed");
                for (int i = 0; i < 160 && victim.Sim.LocalActor.State == ActorLifeState.Active; i++)
                {
                    await victim.FrameAsync();
                    await toucher.FrameAsync();
                }
                Assert(victim.Sim.LocalActor.State == ActorLifeState.Trapped, "The arbitrator's own blast did not trap it");
                await toucher.AwaitAppliedAsync(GameEventSchemas.PlayerBeExploded, "The relayed 0x0FA5 never reached the toucher");
                Assert(victimOnToucher.State == ActorLifeState.Trapped && toucher.Sim.LocalActor.State == ActorLifeState.Active,
                    "The relayed 0x0FA5 must trap the victim, and only the victim, on the toucher's client");

                // Let the flames die out on both clients (the bubble holds 6 s of oxygen), then walk into the bubble.
                for (int i = 0; i < 24; i++)
                {
                    await victim.FrameAsync();
                    await toucher.FrameAsync();
                }
                GridCell bubbleCell = victimOnToucher.CurrentCell;
                Assert(bubbleCell.Equals(victim.Sim.LocalActor.CurrentCell), "Both clients must place the bubble in the same cell");
                BattleDirection approach = PlaceLocalBeside(toucher.Sim, bubbleCell);
                for (int i = 0; i < 80 && !toucher.SentTcp.Any(e => e.schemaId == GameEventSchemas.RequestKillPlayer); i++)
                    await toucher.FrameAsync(approach);
                Assert(toucher.SentTcp.Any(e => e.schemaId == GameEventSchemas.RequestKillPlayer) &&
                       toucher.SentPeer.Contains(GameEventSchemas.RequestKillPlayer),
                    "The non-arbitrator's contact must author REQUEST_KILL_PLAYER (0x0FA8) on both channels");
                Assert(victimOnToucher.State == ActorLifeState.Trapped && toucher.Sim.LocalActor.KillCount == 0,
                    "A contact request alone must not change the victim");

                // Staged: a no-item room has no basic pickups, so the victim gets three for the arbitrator's 0x0FA9 to
                // carry a real QQT_GAME_ITEM list through the relay and the server's parser.
                victim.Sim.LocalActor.BasicPickupDelta[0] = 1;
                victim.Sim.LocalActor.BasicPickupDelta[2] = 2;
                await victim.AwaitAppliedAsync(GameEventSchemas.RequestKillPlayer, "The relayed 0x0FA8 never reached the arbitrator");
                var killAnswer = victim.SentTcp.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyPlayerKilled);
                Assert(killAnswer.body != null && victim.SentPeer.Contains(GameEventSchemas.NotifyPlayerKilled),
                    "The arbitrator must answer 0x0FA8 with NOTIFY_PLAYER_BE_KILLED (0x0FA9) on both channels in the same frame");
                var killed = PlayerKilledMessage.Parse(killAnswer.body);
                Assert(killed.Interaction.PlayerId == toucherId && killed.Interaction.DestinationPlayerId == victimId && killed.Items.Count == 3,
                    $"0x0FA9 must name {toucherId} -> {victimId} with the 3 staged drops (got {killed.Interaction.PlayerId} -> {killed.Interaction.DestinationPlayerId}, items={killed.Items.Count})");
                Assert(victim.Sim.LocalActor.State == ActorLifeState.Dead && victim.Sim.GetActor(toucherId).KillCount == 1,
                    "The arbitrator must apply its own outcome once");

                await toucher.AwaitAppliedAsync(GameEventSchemas.NotifyPlayerKilled, "The relayed 0x0FA9 never reached the toucher");
                Assert(victimOnToucher.State == ActorLifeState.Dead && toucher.Sim.LocalActor.KillCount == 1,
                    "The toucher must apply the relayed 0x0FA9 exactly once");
                foreach (var drop in killed.Items)
                {
                    Assert(toucher.Sim.Pickups.Any(p => !p.Consumed && p.SceneId == drop.ItemId && p.Cell.Row == drop.Row && p.Cell.Col == drop.Column),
                        $"Death drop {drop.ItemId} at ({drop.Row},{drop.Column}) is missing on the toucher's client");
                }

                GameOverData killOver1 = await WaitForGameOverAsync(c1);
                GameOverData killOver2 = await WaitForGameOverAsync(c2);
                var toucherRow = killOver1.Results.First(r => r.PlayerId == toucherId);
                var victimRow = killOver1.Results.First(r => r.PlayerId == victimId);
                uint toucherKills = toucherRow.Fields.Count > 0 ? toucherRow.Fields[0].count : 0;
                uint victimKills = victimRow.Fields.Count > 0 ? victimRow.Fields[0].count : 0;
                Assert(killOver2.Results.Count == 2 && toucherRow.Result == GameResultCode.Win && victimRow.Result == GameResultCode.Loss &&
                       toucherKills == 1 && victimKills == 0,
                    $"Kill settlement mismatch: toucher={toucherRow.Result}/kills={toucherKills} victim={victimRow.Result}/kills={victimKills}");
                var killRejections = ReadServerRejections(logPath).Skip(rejectionsBefore).Select(DescribeRejection).ToList();
                Assert(killRejections.Count == 0, "The server refused client packets of the kill exchange: " + string.Join(" | ", killRejections));
                Pass($"Live kill arbitration (arbitrator {victimId} trapped -> {toucherId} 0x0FA8 over Type-2 -> 0x0FA9 with {killed.Items.Count} drops on both clients -> server kills=1, Win/Loss, no refused packet; a forged non-arbitrator 0x0FA9 is refused)");

                // 8. Live Room Chat, Seat Lock, ModifyRoom, ChangeRoomType, KickOffPlayer, QuickJoin
                c1.ShopPort = shopPort;
                c2.ShopPort = shopPort;
                var store1 = new ClientStateStore();
                store1.ApplyLogin(login1, c1.Uin, c1.Nickname, c1.Gender);

                ushort chatRes = await c1.SendRoomChatAsync(roomId, "HelloRoom");
                Assert(chatRes == 0, $"RoomChat rejected: {chatRes}");
                var rChat = await WaitForCommandAsync(c2, GameCommands.RoomChatNotify, p => RoomChatNotifyData.Parse(p.Payload));
                Assert(rChat.Content == "HelloRoom", $"RoomChat content mismatch: {rChat.Content}");

                Assert(await c1.SetSeatStatusAsync(roomId, 8, true) == 0, "SetSeatStatus lock failed");
                Assert(await c1.ModifyRoomAsync(roomId, "DaoistArena", RoomPropertyFlag.FreeRule, "", RoomGameType.CompetitiveNoItem, true, false) == 0, "ModifyRoom failed");
                Assert(await c1.ChangeRoomTypeAsync(roomId, RoomGameType.Chat) == 0, "ChangeRoomType to Chat failed");
                var bgs = await c1.GetBackgroundListAsync();
                Assert(bgs.BackgroundIds.Count > 0, "BackgroundList empty in chat room");
                Assert(await c1.UseBackgroundAsync(roomId, bgs.BackgroundIds[1]) == 0, "UseBackground failed");
                Assert(await c1.ChangeRoomTypeAsync(roomId, RoomGameType.CompetitiveNoItem) == 0, "ChangeRoomType restore failed");
                Assert(await c1.KickOffPlayerAsync(roomId, c2.PlayerId, c2.Uin) == 0, "KickOffPlayer failed");
                var kicked = await WaitForCommandAsync(c2, ExtendedGameCommands.KickOffRoomNotify, p => KickOffRoomNotifyData.Parse(p.Payload));
                Assert(kicked.PlayerUin == c2.Uin, "KickOffRoomNotify UIN mismatch");

                var qj = await c2.QuickJoinRoomAsync(RoomGameType.CompetitiveNoItem);
                Assert(qj.ResultId == 0 && qj.RoomId == roomId, $"QuickJoin failed: res={qj.ResultId}");
                await c2.LeaveRoomAsync(roomId);
                await c1.LeaveRoomAsync(roomId);
                Pass($"Live Room Extended (RoomChat, SeatLock, ModifyRoom, ChatRoom+Bg={bgs.BackgroundIds.Count}, Kick, QuickJoin)");

                // 9. Live Lobby PlayerList + SectionChat + AcrossSectionChat (0x006C/0x0095) + ConfigFileCheck (0x0266)
                var pList = await c1.RefreshPlayerListAsync();
                Assert(pList.ResultId == 0 && pList.Players.Count >= 2, $"PlayerList expected >=2, got {pList.Players.Count}");
                Assert(await c1.SendSectionChatAsync("HelloLobby") == 0, "SectionChat failed");
                var sChat = await WaitForCommandAsync(c2, ExtendedGameCommands.SectionChatNotify, p => SectionChatNotifyData.Parse(p.Payload));
                Assert(sChat.Content == "HelloLobby", $"SectionChat mismatch: {sChat.Content}");
                var cfgCount = await c1.CheckConfigFilesAsync();
                Assert(cfgCount == 0, $"ConfigFileCheck expected 0 outdated files, got {cfgCount}");
                var acrossRes = await c1.SendAcrossSectionChatAsync("HelloAcross", c2.Uin);
                Assert(acrossRes.ResultId == 0 && acrossRes.DestinationUin == c2.Uin, $"AcrossSectionChat failed: {acrossRes.ResultId}");
                var acrossPush = await WaitForCommandAsync(c2, ExtendedGameCommands.AcrossSectionChatNotify, p => AcrossSectionChatNotifyData.Parse(p.Payload));
                Assert(acrossPush.Content == "HelloAcross" && acrossPush.SourceUin == c1.Uin, $"AcrossSectionChatNotify mismatch: {acrossPush.Content}");
                Pass($"Live Lobby Extended (PlayerList={pList.Players.Count}, SectionChat, CrossWhisper, ConfigCheck)");

                // 10. Live Economy + Shop (auxiliary port) + BreakEgg + Pets
                var money = await c1.GetGameMoneyAsync();
                Assert(money.ResultId == 0 && money.Money > 0, $"GetGameMoney failed: {money.Money}");
                var shopList = await c1.QueryShopListAsync();
                Assert(shopList.ResultId == 0 && shopList.LatestShopListVersion > 0, $"ShopList failed: res={shopList.ResultId}");
                var bought = await c1.BuyCommodityAsync(294, ShopPaymentMethod.GameMoney, shopList.LatestShopListVersion);
                Assert(bought.ResultId == 0 && bought.ItemIds.Contains(294u), $"ShopBuy failed: res={bought.ResultId} msg={bought.ResultString}");
                var itemPush = await WaitForCommandAsync(c1, ExtendedGameCommands.PlayerItemAddNotify, p => PlayerItemAddNotifyData.Parse(p.Payload));
                store1.ApplyServerPacket(new DecodedLocalPacket { Command = ExtendedGameCommands.PlayerItemAddNotify, Payload = Array.Empty<byte>() });
                store1.UpsertInventoryItems(itemPush.Items);
                Assert(store1.OwnsItem(294), "Purchased item 294 not reflected in ClientStateStore");
                // Verify Inventory Cabinet toggle (Status=2 collected off-switch -> Status=0)
                await c1.SetItemStatusAsync(294, 2);
                await c1.SetItemStatusAsync(294, 0);

                var eggRes = await c1.BreakEggAsync(9011, 9001);
                Assert(eggRes.ResultId == 0 && eggRes.ShowItemId > 0, $"BreakEgg failed: res={eggRes.ResultId}");
                var pets = await c1.RefreshPetsAsync();
                Assert(pets != null, "RefreshPets returned null");
                Pass($"Live Economy/Shop/Egg/Pets (ShopVer={shopList.LatestShopListVersion}, Bought=294, EggReward={eggRes.ShowItemId}, Pets={pets.Pets.Count})");

                // 10b. A bubble skin worn on role 1 reaches the other room member, which is what the arena renders for them.
                var skinBuy = await c1.BuyCommodityAsync(1189, ShopPaymentMethod.GameMoney, shopList.LatestShopListVersion);
                Assert(skinBuy.ResultId == 0 && skinBuy.ItemIds.Contains(1189u), $"Bubble skin purchase failed: res={skinBuy.ResultId} msg={skinBuy.ResultString}");
                await c1.SetItemStatusAsync(1189, 1, 1);
                foreach (ushort roomItem in new ushort[] { 2435, 12004 }) // a room theme and a name card
                {
                    var roomBuy = await c1.BuyCommodityAsync(roomItem, ShopPaymentMethod.GameMoney, shopList.LatestShopListVersion);
                    Assert(roomBuy.ResultId == 0 && roomBuy.ItemIds.Contains(roomItem), $"Buying {roomItem} failed: res={roomBuy.ResultId} msg={roomBuy.ResultString}");
                    await c1.SetItemStatusAsync(roomItem, 1, 1);
                }
                ushort skinRoomId = await c1.CreateRoomAsync("SkinRoom", RoomPropertyFlag.Standard, RoomGameType.CompetitiveNoItem);
                var skinEnter = await c2.EnterRoomAsync(skinRoomId, roleId: 2);
                var wearer = skinEnter.Players.FirstOrDefault(m => m.Uin == c1.Uin);
                var skinCatalog = new StaticCatalogs();
                Assert(skinEnter.ResultId == 0 && wearer != null && skinCatalog.EquippedBubbleSkin(wearer.Items, 1) == 1189 &&
                       skinCatalog.EquippedBubbleSkin(wearer.Items, 2) == 0,
                    $"Room member did not carry the worn bubble skin: res={skinEnter.ResultId} 1189 rows={string.Join(",", wearer?.Items.Where(i => i.ItemId == 1189).Select(i => $"status {i.Status} role {i.RoleId}") ?? Array.Empty<string>())}");
                skinCatalog.LoadFromDirectories(Path.Combine(LiveServer.RepoRoot, "server"));
                Assert(skinEnter.RoomOwnerId == wearer.PlayerId && skinCatalog.WornRoomItem(wearer.Items, 1, "background") == 2435 &&
                       skinCatalog.WornRoomItem(wearer.Items, 2, "namecard") == 12004,
                    "Room member did not see the owner's room theme and name card");
                await c2.LeaveRoomAsync(skinRoomId);
                await c1.LeaveRoomAsync(skinRoomId);
                Pass("Live cosmetics: bought + worn on role 1 -> other member's room snapshot resolves skin 1189, theme 2435, name card 12004");

                // 11. Live Friends (Add -> Notify -> Answer -> FriendUpdate -> FindFriend -> Remove)
                await c1.AddFriendAsync(c2.Uin, "HiFriend");
                var fReq = await WaitForCommandAsync(c2, ExtendedGameCommands.AddFriend, p => AddFriendRequestNotifyData.Parse(p.Payload));
                Assert(fReq.RequesterUin == c1.Uin && fReq.Word == "HiFriend", "AddFriend notification mismatch");
                var fAns = await c2.AnswerFriendAsync(c1.Uin, true);
                Assert(fAns.ResultId == 0, $"AnswerFriend failed: {fAns.ResultId}");
                var fUpd = await WaitForCommandAsync(c1, ExtendedGameCommands.FriendUpdateNotify, p => FriendUpdateNotifyData.Parse(p.Payload));
                Assert(fUpd.FriendUin == c2.Uin && fUpd.Online, "FriendUpdateNotify mismatch");
                var found = await c1.FindFriendAsync(c2.Uin);
                Assert(found.ResultId == 0 && found.FriendUin == c2.Uin, $"FindFriend failed: {found.ResultId}");
                var fList = await c1.RefreshFriendsAsync();
                Assert(fList.FriendUins.Contains(c2.Uin), "FriendList missing C2");
                var rem = await c1.RemoveFriendAsync(c2.Uin);
                Assert(rem.ResultId == 0, $"RemoveFriend failed: {rem.ResultId}");
                Pass("Live Friends (Add, Answer, UpdateNotify, FindFriend, List, Remove)");

                // 12. Live Kin (Create -> FetchBase -> Invite C2 -> C2 Answer -> FetchMembers -> Declaration -> Notification -> Chat -> Top -> Kick C2 -> Dismiss)
                var kinCreate = await c1.CreateKinAsync("DaoistClan", "WayOfTao");
                Assert(kinCreate.ErrorNo == 0 && kinCreate.KinIndex > 0, $"CreateKin failed: err={kinCreate.ErrorNo} reason={kinCreate.Reason}");
                var kinBase = await c1.FetchKinBaseAsync(kinCreate.KinIndex);
                Assert(kinBase.Index == kinCreate.KinIndex && kinBase.Name == "DaoistClan", $"FetchKinBase mismatch: {kinBase.Name}");
                var inviteResp = await c1.InviteToKinAsync(kinCreate.KinIndex, c2.Uin);
                Assert(inviteResp.KinIndex == kinCreate.KinIndex, "InviteToKin response mismatch");
                var kinInvPush = await WaitForCommandAsync(c2, ExtendedGameCommands.ServerOperateKin, p => KinServerOperationData.Parse(p.Payload));
                Assert(kinInvPush.KinIndex == kinCreate.KinIndex && kinInvPush.InviterUin == c1.Uin, "C2 did not receive Kin invite");
                await c2.AnswerKinInviteAsync(c1.Uin, kinCreate.KinIndex, true);
                var kinJoinedEvent = await WaitForCommandAsync(c1, ExtendedGameCommands.KinEventNotify, p => KinEventNotifyData.Parse(p.Payload));
                Assert(kinJoinedEvent.EventType == KinConstants.EventMemberJoined && kinJoinedEvent.Uin == c2.Uin, "C1 did not receive Kin join event");
                var c2KinBase = await c2.FetchKinBaseAsync(kinCreate.KinIndex);
                Assert(c2KinBase.Index == kinCreate.KinIndex && c2KinBase.Name == "DaoistClan", "C2 FetchKinBase mismatch after joining");
                var kinMembers = await c1.FetchKinMembersAsync(kinCreate.KinIndex);
                Assert(kinMembers.Members.Count == 2, $"Expected 2 kin members after invite, got {kinMembers.Members.Count}");
                var declRes = await c1.SetKinDeclarationAsync(kinCreate.KinIndex, "NewDecl");
                Assert(declRes.Result == 0, $"SetKinDeclaration failed: {declRes.Result}");
                var titleRes = await c1.UpdateKinTitleAsync(kinCreate.KinIndex, "ImmortalHall");
                Assert(titleRes.Result == 0, $"UpdateKinTitle failed: {titleRes.Result}");
                var notifRes = await c1.SetKinNotificationAsync(kinCreate.KinIndex, "WelcomeAll");
                Assert(notifRes.Result == 0, $"SetKinNotification failed: {notifRes.Result}");
                var badgeRes = await c1.SetKinBadgeAsync(kinCreate.KinIndex, 7);
                Assert(badgeRes.Result == 0 && badgeRes.BadgeId == 7, $"SetKinBadge failed: res={badgeRes.Result}");
                var authUp = await c1.AssignKinAuthorityAsync(kinCreate.KinIndex, c2.Uin, 6);
                Assert(authUp.Result == 0 && authUp.AuthorityId == 6, $"AssignKinAuthority promote 4->6 failed: res={authUp.Result} {authUp.Reason}");
                var authDown = await c1.AssignKinAuthorityAsync(kinCreate.KinIndex, c2.Uin, 4);
                Assert(authDown.Result == 0 && authDown.AuthorityId == 4, $"AssignKinAuthority demote 6->4 failed: res={authDown.Result} {authDown.Reason}");
                await c1.SendKinChatAsync(kinCreate.KinIndex, "HelloKin");
                var kChat = await WaitForCommandAsync(c2, ExtendedGameCommands.KinChatNotify, p => KinChatNotifyData.Parse(p.Payload));
                Assert(kChat.Message == "HelloKin", $"KinChat peer mismatch: {kChat.Message}");
                var kTop = await c1.FetchKinTopAsync(kinCreate.KinIndex);
                Assert(kTop.Result == 0, $"FetchKinTop failed: {kTop.Result}");
                var kickMember = await c1.KickKinMemberAsync(kinCreate.KinIndex, c2.Uin);
                Assert(kickMember.Result == 0, $"KickKinMember failed: {kickMember.Result}");
                var dismissRes = await c1.DismissKinAsync(kinCreate.KinIndex);
                Assert(dismissRes.Result == 0, $"DismissKin failed: {dismissRes.Result}");
                Pass($"Live Kin Full Flow (Create#{kinCreate.KinIndex}, Invite->Join, 2 Members, Decl, Notif, Badge=7, Auth=4->6->4, PeerChat, Top, Kick, Dismiss)");

                // 13. Live Marriage + Wedding Ceremony (ChatRoom Bg=5 + ChangeWeddingMode + StartWedding + AnswerWedding + Divorce)
                var mInit = await c1.GetMarriageInfoAsync();
                Assert(!mInit.IsMarried, "Should not be married initially");
                var sparkRes = await c1.RequestSparkAsync(c2.Uin, "MarryMe");
                Assert(sparkRes.Result == 0, $"RequestSpark failed: {sparkRes.Result}");
                var sparkPush = await WaitForCommandAsync(c2, ExtendedGameCommands.NotifySpark, p => SparkNotifyData.Parse(p.Payload));
                Assert(sparkPush.ProposerUin == c1.Uin && sparkPush.Word == "MarryMe", "NotifySpark mismatch");
                var ansSpark = await c2.AnswerSparkAsync(c1.Uin, true);
                Assert(ansSpark.Result == 0, $"AnswerSpark failed: {ansSpark.Result}");
                var mAfter = await c1.GetMarriageInfoAsync();
                Assert(mAfter.IsMarried && mAfter.MarriageUin == c2.Uin, "MarriageInfo should show C2 as spouse");
                var lw = await c1.ModifyLoveWordAsync(c2.Uin, "Forever");
                Assert(lw.Result == 0, $"ModifyLoveWord failed: {lw.Result}");
                var div = await c1.DivorceAsync(c2.Uin);
                Assert(div.Result == 0, $"Divorce failed: {div.Result}");
                Pass("Live Marriage (Info, Spark, Answer, LoveWord, Divorce)");

                // 14. Live Solo Adventure Multi-Stage Clear (CreatePVENPCBoss 0x138A -> open-cell spawn -> TCP pickup 0x0FAF -> Doorway auto-trigger -> NextMap 0x1178 -> Stage 2!)
                await c1.SetItemStatusAsync(SpecialItemIds.SinglePlayerAdventureCard, 1);
                ushort advRoomId = await c1.CreateRoomAsync("AdvSoloRoom", RoomPropertyFlag.Standard, RoomGameType.Adventure);
                var advEnter = await c1.EnterRoomAsync(advRoomId, roleId: 1);
                Assert(advEnter.ResultId == 0, $"Adventure EnterRoom failed: {advEnter.ResultId}");
                ushort advStart = await c1.StartGameAsync(advRoomId);
                Assert(advStart == 0, $"Solo Adventure StartGame failed: 0x{advStart:X4}");
                var advBegin = await WaitForCommandAsync(c1, GameCommands.GameBeginNotify, p => GameBeginData.ParseLengthPrefixed(p.Payload));
                Assert(advBegin.GameId > 0 && advBegin.Players.Count == 1, "Adventure GameBegin mismatch");

                byte[] pveBossBody = await WaitForGameEventSchemaAsync(c1, ModeEventSchemas.CreatePveNpcBoss);
                var advSim = new Rule1BattleSimulation();
                advSim.Initialize(advBegin, MapDataLoader.BuildFallbackArena(advBegin.MapId), c1.PlayerId, false);
                advSim.ApplyRemoteMessage(0, ModeEventSchemas.CreatePveNpcBoss, pveBossBody);
                Assert(advSim.Bosses.Count > 0, "CreatePveNpcBoss did not populate stage NPCs");
                Assert(advSim.Bosses.All(b => advSim.Map.GetCell(b.CurrentCell.Row, b.CurrentCell.Col).Collision == CellCollision.Open), "PVE NPC spawned on solid tile");
                advSim.Step(3000, BattleDirection.None, false);
                uint t = 4000;
                uint? sampleDropItem = null;
                foreach (var boss in advSim.Bosses)
                {
                    boss.Alive = false;
                    if (sampleDropItem == null && boss.DropItemIds.Count > 0) sampleDropItem = boss.DropItemIds[0];
                    var die = new PlayerDeathMessage { PlayerId = boss.ReportDeathId, ClientTime = t += 100, PosX = (ushort)boss.PosX, PosY = (ushort)boss.PosY };
                    await c1.SendGameEventTcpAsync(advRoomId, GameEventSchemas.NotifyPlayerDie, die.Marshal());
                }
                // Verify TCP NotifyPlayerGetItem (0x0FAF) pickup crediting & golden doorway auto-trigger
                // Native pickups fire when the actor centre enters the item cell (DiffGrid), so walk onto the loot.
                GridCell lootCell = advSim.LocalActor.CurrentCell;
                advSim.Pickups.Add(new FieldPickup { SceneId = sampleDropItem ?? 1u, Cell = lootCell, Hidden = false });
                var walkTcp = WalkLocalInto(advSim, lootCell);
                var advPickupEv = walkTcp.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem);
                Assert(advPickupEv.body != null, "Adventure Arbitrator did not emit TCP 0x0FAF NotifyPlayerGetItem");
                await c1.SendGameEventTcpAsync(advRoomId, advPickupEv.schemaId, advPickupEv.body);
                Assert(advSim.AdventureDoorwayActive, "Adventure doorway did not activate after clearing all NPCs");
                advSim.LocalActor.PosX = advSim.AdventureDoorwayCell.Col * 40 + 20;
                advSim.LocalActor.PosY = advSim.AdventureDoorwayCell.Row * 40 + 20;
                advSim.Step(25, BattleDirection.None, false);
                Assert(advSim.AdventureDoorwayTriggered, "Walking into Adventure doorway did not auto-trigger NextMap");

                await Task.Delay(120);
                await c1.SendAdventureNextMapAsync(advRoomId, unchecked((uint)advBegin.ContinueId), 0, t + 500);
                byte[] nextMapBody = await WaitForGameEventSchemaAsync(c1, ModeEventSchemas.NotifyGameNextMap);
                var stage2Begin = GameBeginData.Parse(nextMapBody);
                Assert(stage2Begin.MapId != advBegin.MapId && stage2Begin.GameId != advBegin.GameId,
                    $"Adventure NextMap did not advance stage: stage1={advBegin.MapId} stage2={stage2Begin.MapId}");
                await c1.LeaveRoomAsync(advRoomId);
                Pass($"Live Solo Adventure Multi-Stage + Loot TCP + Doorway (Stage1={advBegin.MapId} NPCs={advSim.Bosses.Count} -> Stage2={stage2Begin.MapId} GameID={stage2Begin.GameId})");

                // 15. Live Competitive Boss Dungeon E2E on Map 11 (水手 sailorBoss: CreateNpcBoss 0x1389 -> Skill 0x1169 -> 5x Harm 0x10F4 + Drop 0x116B -> Kill 0x0FA7 -> Loot 0x0FAF)
                ushort bossRoomId = await c1.CreateRoomAsync("BossMap11", RoomPropertyFlag.Standard, RoomGameType.CompetitiveNoItem);
                Assert((await c1.EnterRoomAsync(bossRoomId, roleId: 1)).ResultId == 0, "C1 Enter Boss room failed");
                await c1.SelectMapAsync(bossRoomId, mapId: 11, gameType: RoomGameType.CompetitiveNoItem);
                Assert((await c2.EnterRoomAsync(bossRoomId, roleId: 2)).ResultId == 0, "C2 Enter Boss room failed");
                await c2.SetReadyAsync(bossRoomId, true);
                Assert(await c1.StartGameAsync(bossRoomId) == 0, "Boss Map 11 StartGame failed");
                var bossBegin = await WaitForCommandAsync(c1, GameCommands.GameBeginNotify, p => GameBeginData.ParseLengthPrefixed(p.Payload));
                byte[] createBossBody = await WaitForGameEventSchemaAsync(c1, ModeEventSchemas.CreateNpcBoss);
                var bossSim = new Rule1BattleSimulation();
                bossSim.Initialize(bossBegin, MapDataLoader.BuildFallbackArena(bossBegin.MapId), bossBegin.ArbitratorPlayerId, false);
                bossSim.ApplyRemoteMessage(0, ModeEventSchemas.CreateNpcBoss, createBossBody);
                Assert(bossSim.Bosses.Count == 1 && bossSim.Bosses[0].Hp == 5 && bossSim.Bosses[0].Skills.Count > 0,
                    $"Competitive Boss Map 11 did not spawn Sailor(HP=5, Skills>0): count={bossSim.Bosses.Count}");
                var arbClient = bossBegin.ArbitratorPlayerId == c1.PlayerId ? c1 : c2;
                bossSim.Step(6000, BattleDirection.None, false); // triggers Boss Skill 0x1169
                var skillEv = bossSim.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == ModeEventSchemas.NotifyNpcUseSkill);
                Assert(skillEv.body != null, "Competitive Boss did not cast server skill 0x1169");
                await arbClient.SendGameEventTcpAsync(bossRoomId, skillEv.schemaId, skillEv.body);
                // 5 flame hits -> 4x non-lethal PlayerBeHarmed (0x10F4) + 5th lethal NotifyPlayerDie (0x0FA7)
                int harmCount = 0;
                bool bossDiedSent = false;
                for (int hit = 0; hit < 5; hit++)
                {
                    bossSim.Step(650, BattleDirection.None, false);
                    var bCell = bossSim.Bosses[0].CurrentCell;
                    bossSim.Flames.Add(new ActiveFlame { Cell = bCell, OwnerId = bossBegin.ArbitratorPlayerId, ExpireAtMs = bossSim.ElapsedMs + 500 });
                    bossSim.Step(25, BattleDirection.None, false);
                    foreach (var ev in bossSim.OutgoingTcpEvents)
                    {
                        if (ev.schemaId == ModeEventSchemas.PlayerBeHarmed) harmCount++;
                        if (ev.schemaId == GameEventSchemas.NotifyPlayerDie) bossDiedSent = true;
                        await arbClient.SendGameEventTcpAsync(bossRoomId, ev.schemaId, ev.body);
                    }
                }
                Assert(harmCount == 5 && bossDiedSent && !bossSim.Bosses[0].Alive, $"Sailor Boss should take exactly 5 hits (got harm={harmCount}, died={bossDiedSent})");
                var bossOver = await WaitForGameOverAsync(c1, maxPolls: 280);
                Assert(bossOver.Results.Count == 2 && bossOver.Results.All(r => r.Result == GameResultCode.Win), "Boss Victory GameOver should mark both players Win");
                await c1.LeaveRoomAsync(bossRoomId);
                await c2.LeaveRoomAsync(bossRoomId);
                await c1.LogoutAsync();
                await c2.LogoutAsync();
                Pass($"Live Competitive Boss Dungeon Map 11 (Sailor HP=5, Skill=0x1169, 5x Harm=0x10F4, Kill=0x0FA7 -> Co-op Win GameOver) & Clean Logout");
            }
            finally
            {
                try
                {
                    // Diagnostic: every client packet the real server refused during the whole live run.
                    var refused = ReadServerRejections(logPath).Select(DescribeRejection).ToList();
                    if (deliberateRefusal != null) refused.Remove(deliberateRefusal);
                    if (refused.Count > 0)
                    {
                        Console.WriteLine($"[INFO] The live server refused {refused.Count} client packet(s):");
                        foreach (var group in refused.GroupBy(s => s))
                            Console.WriteLine($"[INFO]   {group.Count()}x {group.Key}");
                    }
                }
                catch { }
            }
        }

        private static async Task<T> WaitForCommandAsync<T>(QqtangSessionClient client, ushort command, Func<DecodedLocalPacket, T> parser)
        {
            for (int i = 0; i < 60; i++)
            {
                while (client.TryDequeueTcpPacket(out var pkt))
                {
                    if (pkt.Command == command) return parser(pkt);
                }
                await Task.Delay(50);
            }
            throw new TimeoutException($"Timed out waiting for command 0x{command:X4}.");
        }

        private static async Task<byte[]> WaitForGameEventSchemaAsync(QqtangSessionClient client, ushort schema)
        {
            for (int i = 0; i < 60; i++)
            {
                while (client.TryDequeueTcpPacket(out var pkt))
                {
                    if (pkt.Command == GameCommands.GameEventNotify)
                    {
                        var ev = NotifyGameEventMessage.Parse(pkt.Payload);
                        if (ev.Schema == schema) return ev.Body;
                    }
                }
                await Task.Delay(50);
            }
            throw new TimeoutException($"Timed out waiting for GameEvent schema 0x{schema:X4}.");
        }

        private static async Task<GameOverData> WaitForGameOverAsync(QqtangSessionClient client, int maxPolls = 60)
        {
            for (int i = 0; i < maxPolls; i++)
            {
                while (client.TryDequeueTcpPacket(out var pkt))
                {
                    if (pkt.Command == GameCommands.GameEventNotify)
                    {
                        var ev = NotifyGameEventMessage.Parse(pkt.Payload);
                        if (ev.Schema == GameEventSchemas.NotifyGameOver)
                            return GameOverData.Parse(ev.Body);
                    }
                }
                await Task.Delay(50);
            }
            throw new TimeoutException("Timed out waiting for NOTIFY_GAME_OVER (0x0FBB).");
        }
    }
}
