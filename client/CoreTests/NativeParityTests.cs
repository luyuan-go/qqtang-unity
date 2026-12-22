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
            TestWallRehitRestartsCountdown();
            pass("A wall hit again during its 500 ms countdown retires 500 ms after the last hit on every client, with one destroyed entry");
            TestLateNoticesLeaveNoGhosts();
            pass("A late 0x0FA4 leaves neither a burnt item that cannot be picked up nor a bubble that already exploded");
            TestFuseAfterAStall();
            pass("A bubble received while this client catches up after a stall still burns its full fuse; an impossible clock is cut off");
            TestWirePowerAndPassabilityBits();
            pass("PLAYER_USE_BOMB power = reach+1 both ways, appearance id, native GridAttr bit order");
            TestPeerDeduplicatorAndRedundancy();
            pass("QQTPPP redundancy window: per-sender message dedupe incl. reordering and uint wrap");
            TestPickupAuthority();
            pass("Pickup 0x0FAC is intent only: non-arbitrator waits for 0x0FAD, arbitrator validates once and publishes it");
            TestMovementFieldAuthorityAndPass();
            pass("Banana/glue 0x0FAC -> 0x0FAD pair, +/-19px leave-only pass, stacking, status ends strictly after its expiry");
            TestAvatarHitConsumesOnlyTheForm();
            pass("Avatar hit (0x0FA5 IsAvatar=1) ends only the transformation: no trap, no 0x10E0, no move that frame");
            TestUseItemRequestFlagsAndTileGate();
            pass("REQUEST_USE_ITEM dart/axe flags (direction/power/endpoint/bubble identity), map-object tile gate, 0x0FB0 commit");
            TestBlastRetiresPlacedFields();
            pass("Blast retires every placed field in its cells; 42/43 listed in 0x0FBF; receivers mirror 0x0FA4 cross and 0x0FBF cells");
            TestRandomAttributeFloorAndHeldStack();
            pass("Scene-5 decrement floors at 0 (changeAttributeBounded), held actions stack past 9");
            TestKillRescueArbitration();
            pass("Kill/rescue contact: 0x0FA8/0x0FAA intent only, arbitrator answers 0x0FA9 (with death drops) / 0x0FAB once");
            TestRespawnBelongsToArbitrator();
            pass("Timed respawn: only the arbitrator times and publishes 0x0FBA; the defeated client waits; leavers stay out");
            TestDurabilityWireAccounting();
            pass("Rules 7/8: 0x10F4 + per-layer 0x0FA7 producer, IsAvatar spends only the shell, 0x1162 costs no layer");
            TestRoundClockAndConclusionAuthority();
            pass("Round clock from the native rule (4/5 = 180 s), GAME_OVER mode 0, no client conclusion for rules 4/5/6/13");
            TestTreasureCarriedGems();
            pass("Rule 5 gems 150/151/152 = 1/2/3 points, 22 per member target, carried gems return through 0x0FA9 / 0x0FA7");
        }

        // ------------------------------------------------------------------
        // pickup.go / active_item.go / actor_state.go: scene authority and request/notification pairs
        // ------------------------------------------------------------------

        /// <summary>Walks the local actor until its centre enters <paramref name="col"/>; returns that update's outbox.</summary>
        private static (List<(uint schemaId, byte[] body)> peer, List<(ushort schemaId, byte[] body)> tcp) WalkIntoCol(
            Rule1BattleSimulation sim, BattleDirection dir, int col)
        {
            var a = sim.LocalActor;
            for (int i = 0; i < 200; i++)
            {
                sim.Step(25, dir, false);
                if (a.CurrentCell.Col == col) return (sim.OutgoingPeerEvents.ToList(), sim.OutgoingTcpEvents.ToList());
            }
            throw new Exception($"local actor never reached column {col} (x={a.PosX})");
        }

        private static byte[] LastUseItemRequest(Rule1BattleSimulation sim)
        {
            var tcp = sim.OutgoingTcpEvents.LastOrDefault(e => e.schemaId == ExtendedGameEventSchemas.RequestUseItem);
            Assert(tcp.body != null && sim.OutgoingPeerEvents.Any(e => e.schemaId == ExtendedGameEventSchemas.RequestUseItem),
                "REQUEST_USE_ITEM must be queued on TCP and multicast to peers");
            return tcp.body;
        }

        private static Rule1BattleSimulation CreateRuleSim(uint nativeRule, ushort localId, ushort arbitratorId,
            uint gameTimeMs = 240_000, bool adventure = false, int width = 9, int height = 3)
        {
            var map = new LoadedMapData { MapId = 1, NativeRule = nativeRule, Width = (ushort)width, Height = (ushort)height, Cells = new BattleCell[width * height] };
            for (int i = 0; i < map.Cells.Length; i++)
                map.Cells[i] = new BattleCell { Collision = CellCollision.Open, FlamePassable = true };
            var begin = new GameBeginData { GameId = 9, MapId = 1, ArbitratorPlayerId = arbitratorId, GameTimeMs = gameTimeMs };
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 });
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 });
            var sim = new Rule1BattleSimulation { IsAdventureMatch = adventure };
            sim.Initialize(begin, map, localId, false);
            sim.SetElapsedMsForTest(3000);
            foreach (var a in sim.Actors)
            {
                a.SpeedRate = 4;
                a.MoveRemainder = 0;
            }
            return sim;
        }

        private static void TestKillRescueArbitration()
        {
            // Non-arbitrator contact: only the request leaves, carrying the requester's own coordinates, and the
            // trapped actor keeps its state until the arbitrator answers.
            var peer = CreateSim(9, 3, 4, localId: 1, arbitratorId: 2, offline: false);
            var me = peer.LocalActor;
            var enemy = peer.GetActor(2);
            Place(enemy, 140, 60);
            enemy.State = ActorLifeState.Trapped;
            enemy.GrantHeldAction(63, 2);
            Place(me, 60, 60);
            var crossing = WalkIntoCol(peer, BattleDirection.Right, 3);
            var reqEv = crossing.tcp.FirstOrDefault(e => e.schemaId == GameEventSchemas.RequestKillPlayer);
            Assert(reqEv.body != null && crossing.peer.Any(e => e.schemaId == GameEventSchemas.RequestKillPlayer),
                "REQUEST_KILL_PLAYER must be queued on TCP and multicast");
            var req = PlayerInteractionMessage.Parse(reqEv.body);
            Assert(req.PlayerId == 1 && req.DestinationPlayerId == 2 && req.PosX == me.PosX && req.PosY == me.PosY,
                $"the request carries the requester's position ({req.PosX},{req.PosY}) vs actor ({me.PosX},{me.PosY})");
            Assert(enemy.State == ActorLifeState.Trapped && me.KillCount == 0 &&
                   !crossing.peer.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerKilled),
                "a non-arbitrator must not decide the kill");

            // Arbitrator: validates the request against its own scene, scatters the drops and publishes 0x0FA9 once.
            var arb = CreateSim(9, 3, 4, localId: 2, arbitratorId: 2, offline: false);
            var arbSelf = arb.LocalActor;
            var arbKiller = arb.GetActor(1);
            Place(arbSelf, 140, 60);
            arbSelf.State = ActorLifeState.Trapped;
            arbSelf.GrantHeldAction(63, 2);
            Place(arbKiller, me.PosX, me.PosY);
            arb.ApplyRemoteMessage(1, GameEventSchemas.RequestKillPlayer, reqEv.body);
            var killedEv = arb.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyPlayerKilled);
            Assert(killedEv.body != null && arb.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerKilled),
                "the arbitrator must answer 0x0FA8 with 0x0FA9");
            var killedMsg = PlayerKilledMessage.Parse(killedEv.body);
            Assert(killedMsg.Interaction.PlayerId == 1 && killedMsg.Interaction.DestinationPlayerId == 2 &&
                   killedMsg.Interaction.ClientTime == req.ClientTime && killedMsg.Items.Count == 2 &&
                   killedMsg.Items.All(i => i.ItemId == 24),
                $"0x0FA9 echoes the request and lists the two needle drops (items={killedMsg.Items.Count})");
            Assert(killedEv.body.Length == 12 + 1 + 2 * 6, "0x0FA9 body = 12-byte interaction + count + 6 bytes per QQT_GAME_ITEM");
            // nativeWholeMapDropCells: never under a live actor's +/-19 footprint (victim at col 3, killer over cols 2..3).
            Assert(killedMsg.Items.All(i => !(i.Row == 1 && (i.Column == 2 || i.Column == 3))) &&
                   killedMsg.Items.Select(i => (i.Row, i.Column)).Distinct().Count() == 2,
                "death drops take distinct free cells away from live actors");
            Assert(arbSelf.State == ActorLifeState.Dead && arbSelf.NeedleCount == 0 && arbKiller.KillCount == 1,
                "the arbitrator applies the elimination and credits the killer");
            arb.ApplyRemoteMessage(1, GameEventSchemas.RequestKillPlayer, reqEv.body);
            Assert(arb.OutgoingTcpEvents.Count(e => e.schemaId == GameEventSchemas.NotifyPlayerKilled) == 1 && arbKiller.KillCount == 1,
                "a repeated request for an already defeated target is not answered again");

            // Requester side: the notification is the only state transition, applied once, with the listed drops.
            peer.ApplyRemoteMessage(2, GameEventSchemas.RequestKillPlayer, reqEv.body);
            Assert(enemy.State == ActorLifeState.Trapped, "a relayed request never changes state on a non-arbitrator");
            peer.ApplyRemoteMessage(2, GameEventSchemas.NotifyPlayerKilled, killedEv.body);
            Assert(enemy.State == ActorLifeState.Dead && me.KillCount == 1 && enemy.NeedleCount == 0,
                "0x0FA9 defeats the target and credits the killer");
            int dropsOnPeer = peer.Pickups.Count(p => !p.Consumed && p.SceneId == 24);
            Assert(dropsOnPeer == 2 && killedMsg.Items.All(i => peer.Pickups.Any(p => !p.Consumed && p.Cell.Equals(new GridCell(i.Row, i.Column)))),
                $"the arbitrator's death drops appear at the listed cells (found {dropsOnPeer})");
            peer.ApplyRemoteMessage(2, GameEventSchemas.NotifyPlayerKilled, killedEv.body);
            Assert(me.KillCount == 1 && peer.Pickups.Count(p => !p.Consumed && p.SceneId == 24) == 2,
                "a repeated 0x0FA9 neither counts a second kill nor stacks a second set of drops");

            // Rescue: same pair (0x0FAA -> 0x0FAB); the freed actor keeps its own position.
            var begin = new GameBeginData { GameId = 9, MapId = 1, ArbitratorPlayerId = 2, GameTimeMs = 240_000 };
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 1, RoleId = 1, TeamId = 1 });
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 2, RoleId = 2, TeamId = 2 });
            begin.Players.Add(new PlayerGameInfoData { PlayerId = 3, RoleId = 3, TeamId = 1 });
            var map = new LoadedMapData { MapId = 1, NativeRule = 1, Width = 9, Height = 3, Cells = new BattleCell[27] };
            for (int i = 0; i < map.Cells.Length; i++) map.Cells[i] = new BattleCell { Collision = CellCollision.Open, FlamePassable = true };
            Rule1BattleSimulation NewTeamSim(ushort localId)
            {
                var t = new Rule1BattleSimulation();
                t.Initialize(begin, map, localId, false);
                t.SetElapsedMsForTest(3000);
                foreach (var a in t.Actors) { a.SpeedRate = 4; a.MoveRemainder = 0; }
                Place(t.GetActor(1), 60, 60);
                Place(t.GetActor(2), 340, 100);
                Place(t.GetActor(3), 140, 60);
                t.GetActor(3).State = ActorLifeState.Trapped;
                return t;
            }
            var rescuer = NewTeamSim(1);
            var saveCross = WalkIntoCol(rescuer, BattleDirection.Right, 3);
            var saveReq = saveCross.tcp.FirstOrDefault(e => e.schemaId == GameEventSchemas.RequestSavePlayer);
            Assert(saveReq.body != null && saveCross.peer.Any(e => e.schemaId == GameEventSchemas.RequestSavePlayer) &&
                   rescuer.GetActor(3).State == ActorLifeState.Trapped && rescuer.LocalActor.RescueCount == 0,
                "a non-arbitrator rescue contact is a request on both channels and changes nothing locally");
            var saveArb = NewTeamSim(2);
            Place(saveArb.GetActor(1), rescuer.LocalActor.PosX, rescuer.LocalActor.PosY);
            saveArb.ApplyRemoteMessage(1, GameEventSchemas.RequestSavePlayer, saveReq.body);
            var savedEv = saveArb.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyPlayerSaved);
            Assert(savedEv.body != null && saveArb.GetActor(3).State == ActorLifeState.Active && saveArb.GetActor(1).RescueCount == 1,
                "the arbitrator frees the team-mate and publishes 0x0FAB");
            // An enemy cannot be "rescued": a request with the wrong team relation is dropped.
            var wrongTeam = new PlayerInteractionMessage { PlayerId = 2, ClientTime = 3100, DestinationPlayerId = 3, PosX = 140, PosY = 60 };
            var wrongSim = NewTeamSim(1);
            begin.ArbitratorPlayerId = 1;
            var wrongArb = NewTeamSim(1);
            begin.ArbitratorPlayerId = 2;
            wrongArb.ApplyRemoteMessage(2, GameEventSchemas.RequestSavePlayer, wrongTeam.Marshal());
            Assert(wrongArb.GetActor(3).State == ActorLifeState.Trapped && wrongArb.OutgoingTcpEvents.Count == 0 && wrongSim != null,
                "a rescue request across teams is not answered");
            int trappedX = rescuer.GetActor(3).PosX;
            rescuer.ApplyRemoteMessage(2, GameEventSchemas.NotifyPlayerSaved, savedEv.body);
            Assert(rescuer.GetActor(3).State == ActorLifeState.Active && rescuer.GetActor(3).PosX == trappedX && rescuer.LocalActor.RescueCount == 1,
                "0x0FAB frees the target in place and credits the rescuer");
            rescuer.ApplyRemoteMessage(2, GameEventSchemas.NotifyPlayerSaved, savedEv.body);
            Assert(rescuer.LocalActor.RescueCount == 1, "a repeated 0x0FAB credits the rescue once");
        }

        private static void TestRespawnBelongsToArbitrator()
        {
            // Rule 4 (wrestle) is a timed-respawn rule. The defeated player's own client is not the arbitrator here.
            var victim = CreateRuleSim(4, localId: 1, arbitratorId: 2);
            Assert(victim.Lifecycle == BattleLifecycleKind.TimedRespawn, "rule 4 uses the timed-respawn lifecycle");
            var self = victim.LocalActor;
            Place(self, 60, 60);
            self.State = ActorLifeState.Trapped;
            self.TrappedElapsedMs = self.OxygenMs;
            victim.Step(25, BattleDirection.None, false);
            Assert(self.State == ActorLifeState.Dead && victim.OutgoingTcpEvents.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerDie),
                "oxygen death is reported by its owner (0x0FA7)");
            var sent = new List<(ushort schemaId, byte[] body)>();
            for (int i = 0; i < 400; i++)
            {
                victim.Step(25, BattleDirection.None, false);
                sent.AddRange(victim.OutgoingTcpEvents);
            }
            Assert(self.State == ActorLifeState.Dead && self.RespawnAtMs == 0 &&
                   !sent.Any(e => e.schemaId == ExtendedGameEventSchemas.NotifyPlayerRelive),
                "a non-arbitrator must neither revive itself nor author 0x0FBA (server requireMatchArbitrator)");

            // The arbitrator learns the death from the wire, times it and publishes the destination cell.
            var arb = CreateRuleSim(4, localId: 2, arbitratorId: 2);
            var remote = arb.GetActor(1);
            var die = new PlayerDeathMessage { PlayerId = 1, ClientTime = 3025, PosX = 60, PosY = 60 };
            arb.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerDie, die.Marshal());
            Assert(remote.State == ActorLifeState.Dead, "the arbitrator applies the peer's death");
            (ushort schemaId, byte[] body) relive = default;
            uint deathAt = arb.ElapsedMs;
            for (int i = 0; i < 200 && relive.body == null; i++)
            {
                arb.Step(25, BattleDirection.None, false);
                relive = arb.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == ExtendedGameEventSchemas.NotifyPlayerRelive);
            }
            Assert(relive.body != null && arb.OutgoingPeerEvents.Any(e => e.schemaId == ExtendedGameEventSchemas.NotifyPlayerRelive),
                "the arbitrator publishes 0x0FBA on both channels");
            Assert(arb.ElapsedMs - deathAt == Rule1BattleSimulation.TimedRespawnDelayMs, $"respawn delay {arb.ElapsedMs - deathAt} ms");
            var rel = PlayerReliveEventData.Parse(relive.body);
            Assert(rel.PlayerId == 1 && rel.Row == remote.SpawnCell.Row && rel.Col == remote.SpawnCell.Col && remote.State == ActorLifeState.Active,
                "0x0FBA names the revived participant and its destination cell");

            // The defeated client follows that notification, including the destination it carries.
            victim.ApplyRemoteMessage(2, ExtendedGameEventSchemas.NotifyPlayerRelive, relive.body);
            Assert(self.State == ActorLifeState.Active && self.CurrentCell.Equals(new GridCell(rel.Row, rel.Col)) && self.IsInvulnerable(victim.ElapsedMs),
                "the revived player re-enters at the arbitrator's cell with its protection");

            // A participant that left the battle is never revived.
            var leaver = arb.GetActor(1);
            var leaveBody = new byte[] { 0x00, 0x01 }; // NOTIFY_PLAYER_LEAVE: big-endian player id
            arb.ApplyRemoteMessage(0, ModeEventSchemas.NotifyPlayerLeave, leaveBody);
            bool revivedLeaver = false;
            for (int i = 0; i < 300; i++)
            {
                arb.Step(25, BattleDirection.None, false);
                if (arb.OutgoingTcpEvents.Any(e => e.schemaId == ExtendedGameEventSchemas.NotifyPlayerRelive)) revivedLeaver = true;
            }
            Assert(leaver.Departed && leaver.State == ActorLifeState.Dead && !revivedLeaver, "a departed participant stays out");
        }

        private static void TestDurabilityWireAccounting()
        {
            // Producer: every body hit is a 0x10F4 marker (LossHP 0) followed by 0x0FA7 with the same Time/Pos; the
            // local death itself happens only when the fourth layer is gone.
            // (The probe actor is also the arbitrator so that the test bubbles explode on its own clock.)
            var sim = CreateRuleSim(7, localId: 1, arbitratorId: 1);
            var a = sim.LocalActor;
            Assert(sim.Lifecycle == BattleLifecycleKind.NativeDurability && a.NativeHitPoints == 4, "rule 7 starts with four layers");
            Place(a, 60, 60);
            var producedPairs = new List<(byte[] harm, byte[] die)>();
            for (int layer = 3; layer >= 0; layer--)
            {
                a.ShieldActiveUntilMs = 0;
                sim.Bombs.Add(new ActiveBomb { BombId = (uint)(50 + layer), OwnerId = 2, Cell = new GridCell(1, 1), Power = 1, PlacedAtMs = 0, ExplodeAtMs = sim.ElapsedMs + 25, RemoteOwned = true });
                sim.Step(25, BattleDirection.None, false);
                var harmEv = sim.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == ModeEventSchemas.PlayerBeHarmed);
                var dieEv = sim.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyPlayerDie);
                Assert(harmEv.body != null && dieEv.body != null, $"layer {layer}: 0x10F4 and its 0x0FA7 must both be reported");
                var harm = EntityHarmedEventData.Parse(harmEv.body);
                var death = PlayerDeathMessage.Parse(dieEv.body);
                Assert(harm.ObjectId == 1 && !harm.IsAvatar && harm.LossHp == 0, "0x10F4 is a hit marker (LossHP = 0)");
                Assert(death.PlayerId == 1 && death.ClientTime == harm.Time && death.PosX == harm.PosX && death.PosY == harm.PosY,
                    "0x0FA7 copies Time/PosX/PosY from the harm record");
                Assert(sim.OutgoingTcpEvents.FindIndex(e => e.schemaId == ModeEventSchemas.PlayerBeHarmed) <
                       sim.OutgoingTcpEvents.FindIndex(e => e.schemaId == GameEventSchemas.NotifyPlayerDie), "harm precedes its death report");
                Assert(a.NativeHitPoints == layer && (a.State == ActorLifeState.Dead) == (layer == 0),
                    $"layer {layer}: the local death applies only at zero (hp={a.NativeHitPoints}, {a.State})");
                Assert(sim.OutgoingPeerEvents.Any(e => e.schemaId == ModeEventSchemas.PlayerBeHarmed) &&
                       sim.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerDie),
                    $"layer {layer}: both records are multicast to peers as well");
                producedPairs.Add((harmEv.body, dieEv.body));
            }

            // A hit on the transformed shell is the same record with IsAvatar=1 and no death report.
            var shell = CreateRuleSim(7, localId: 1, arbitratorId: 1);
            var s = shell.LocalActor;
            Place(s, 60, 60);
            s.TransformationSceneId = 101;
            s.TransformationExpiresAtMs = shell.ElapsedMs + 30_000;
            shell.Bombs.Add(new ActiveBomb { BombId = 60, OwnerId = 2, Cell = new GridCell(1, 1), Power = 1, PlacedAtMs = 0, ExplodeAtMs = shell.ElapsedMs + 25, RemoteOwned = true });
            shell.Step(25, BattleDirection.None, false);
            var shellHarm = shell.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == ModeEventSchemas.PlayerBeHarmed);
            Assert(shellHarm.body != null && EntityHarmedEventData.Parse(shellHarm.body).IsAvatar &&
                   !shell.OutgoingTcpEvents.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerDie || e.schemaId == GameEventSchemas.PlayerBeExploded),
                "a shell hit is 0x10F4 IsAvatar=1 without 0x0FA7 / 0x0FA5");
            Assert(!s.IsTransformed && s.NativeHitPoints == 4 && s.State == ActorLifeState.Active, "the shell is spent, every layer is kept");

            // Receiver. A real-client room is a byte-transparent Type-2 relay (server probe/room_peer_udp.go), so a peer
            // receives the 0x10F4 + 0x0FA7 pair of every layer and keeps the server's ledger
            // (match/competitive_durability.go): only the pair that empties the last layer is the death.
            var rx = CreateRuleSim(8, localId: 2, arbitratorId: 2);
            var remote = rx.GetActor(1);
            Place(remote, 60, 60);
            remote.TransformationSceneId = 101;
            remote.TransformationExpiresAtMs = rx.ElapsedMs + 30_000;
            var avatarHarm = new EntityHarmedEventData { ObjectId = 1, Time = 2900, PosX = 60, PosY = 60, IsAvatar = true, LossHp = 0 };
            rx.ApplyRemoteMessage(1, ModeEventSchemas.PlayerBeHarmed, avatarHarm.Marshal());
            Assert(!remote.IsTransformed && remote.NativeHitPoints == 4 && remote.PendingDurabilityReports == 0,
                "IsAvatar harm spends only the remote shell and announces no 0x0FA7");
            var knocked = new PlayerKnockedEventData { PlayerId = 1, Time = 2950, PosX = 100, PosY = 60, IsAvatar = false };
            rx.ApplyRemoteMessage(1, ModeEventSchemas.NotifyPlayerKnocked, knocked.Marshal());
            Assert(remote.NativeHitPoints == 4 && remote.PosX == 100 && remote.State == ActorLifeState.Active,
                "0x1162 re-seats the actor and costs no layer (the layer travels as 0x10F4)");
            // Replay the producer's own wire output, each record twice (a second copy of the same record is inert).
            for (int i = 0; i < producedPairs.Count; i++)
            {
                int left = 3 - i;
                rx.ApplyRemoteMessage(1, ModeEventSchemas.PlayerBeHarmed, producedPairs[i].harm);
                rx.ApplyRemoteMessage(1, ModeEventSchemas.PlayerBeHarmed, producedPairs[i].harm);
                Assert(remote.NativeHitPoints == left && remote.State == ActorLifeState.Active,
                    $"hit {i + 1}: 0x10F4 spends one layer and is never the death by itself (hp={remote.NativeHitPoints}, {remote.State})");
                rx.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerDie, producedPairs[i].die);
                rx.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerDie, producedPairs[i].die);
                Assert(remote.NativeHitPoints == left && (remote.State == ActorLifeState.Dead) == (left == 0),
                    $"hit {i + 1}: the paired 0x0FA7 costs no further layer and is the death only at zero (hp={remote.NativeHitPoints}, {remote.State})");
            }

            // A 0x0FA7 that no 0x10F4 announced (a roaming rule NPC's hit, reported by the arbitrator) spends the layer itself.
            var npcRx = CreateRuleSim(8, localId: 2, arbitratorId: 1);
            var mine = npcRx.LocalActor;
            for (int i = 0; i < 4; i++)
            {
                var npcDeath = new PlayerDeathMessage { PlayerId = 2, ClientTime = (uint)(3100 + i * 100), PosX = 100, PosY = 60 };
                npcRx.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerDie, npcDeath.Marshal());
                Assert(mine.NativeHitPoints == 3 - i && (mine.State == ActorLifeState.Dead) == (i == 3),
                    $"unannounced 0x0FA7 #{i + 1} spends one layer (hp={mine.NativeHitPoints}, {mine.State})");
            }

            // The death record may overtake its harm record: together they still describe one hit.
            var swapped = CreateRuleSim(7, localId: 2, arbitratorId: 2);
            var late = swapped.GetActor(1);
            var earlyDeath = new PlayerDeathMessage { PlayerId = 1, ClientTime = 3500, PosX = 100, PosY = 60 };
            var lateHarm = new EntityHarmedEventData { ObjectId = 1, Time = 3500, PosX = 100, PosY = 60, IsAvatar = false, LossHp = 0 };
            swapped.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerDie, earlyDeath.Marshal());
            swapped.ApplyRemoteMessage(1, ModeEventSchemas.PlayerBeHarmed, lateHarm.Marshal());
            Assert(late.NativeHitPoints == 3 && late.State == ActorLifeState.Active && late.PendingDurabilityReports == 0,
                $"0x0FA7 before its 0x10F4 is still one layer (hp={late.NativeHitPoints}, pending={late.PendingDurabilityReports})");
        }

        private static void TestRoundClockAndConclusionAuthority()
        {
            // Competitive rounds take the native rule deadline, not the legacy GAME_BEGIN.GameTime scalar.
            Assert(CreateRuleSim(4, 1, 1, gameTimeMs: 240_000).RoundDurationMs == 180_000, "wrestle (rule 4) lasts 180 s");
            Assert(CreateRuleSim(5, 1, 1, gameTimeMs: 240_000).RoundDurationMs == 180_000, "treasure (rule 5) lasts 180 s");
            foreach (uint rule in new uint[] { 1, 2, 3, 6, 7, 8, 13 })
                Assert(CreateRuleSim(rule, 1, 1, gameTimeMs: 600_000).RoundDurationMs == 240_000, $"rule {rule} lasts 240 s");
            Assert(CreateRuleSim(1, 1, 1, gameTimeMs: 600_000, adventure: true).RoundDurationMs == 600_000, "adventure keeps GAME_BEGIN.GameTime");

            // Rules whose objective this client does not track exactly are concluded by the server at its own
            // deadline: the client arbitrator must stay silent, and must not invent tank-base reports either.
            foreach (uint rule in new uint[] { 4, 5, 6, 13 })
            {
                var sim = CreateRuleSim(rule, localId: 1, arbitratorId: 1);
                sim.Flames.Add(new ActiveFlame { Cell = new GridCell(1, 3), OwnerId = 1, ExpireAtMs = sim.ElapsedMs + 500 });
                sim.Step(25, BattleDirection.None, false);
                Assert(!sim.OutgoingTcpEvents.Any(e => e.schemaId == ModeEventSchemas.RequestTankBaseHp),
                    $"rule {rule}: no client-authored 0x15B3 (the server accepts only +30 / -10 / -5 from the native producers)");
                sim.SetElapsedMsForTest(sim.RoundDurationMs + 1000);
                sim.Step(25, BattleDirection.None, false);
                Assert(!sim.IsFinished && !sim.OutgoingTcpEvents.Any(e => e.schemaId == GameEventSchemas.NotifyGameOver),
                    $"rule {rule}: the deadline belongs to the server (ConcludeTimeout)");
            }

            // Durability rules: last team standing, or a draw at the deadline, with the competitive mode byte (0).
            var dur = CreateRuleSim(7, localId: 1, arbitratorId: 1);
            dur.Step(25, BattleDirection.None, false);
            Assert(!dur.IsFinished, "two living teams keep the round open");
            // Player 2 reports each of its four layers as 0x10F4 + 0x0FA7; only the last pair removes its team.
            void SpendLayer(Rule1BattleSimulation s, int index)
            {
                var hit = new EntityHarmedEventData { ObjectId = 2, Time = (uint)(3050 + index * 100), PosX = 60, PosY = 60, IsAvatar = false, LossHp = 0 };
                var report = new PlayerDeathMessage { PlayerId = 2, ClientTime = hit.Time, PosX = hit.PosX, PosY = hit.PosY };
                s.ApplyRemoteMessage(2, ModeEventSchemas.PlayerBeHarmed, hit.Marshal());
                s.ApplyRemoteMessage(2, GameEventSchemas.NotifyPlayerDie, report.Marshal());
                s.Step(25, BattleDirection.None, false);
            }
            for (int i = 0; i < 3; i++)
            {
                SpendLayer(dur, i);
                Assert(!dur.IsFinished && dur.GetActor(2).State == ActorLifeState.Active &&
                       !dur.OutgoingTcpEvents.Any(e => e.schemaId == GameEventSchemas.NotifyGameOver),
                    $"a per-layer 0x0FA7 with {3 - i} layer(s) left must not end the round");
            }
            SpendLayer(dur, 3);
            var overEv = dur.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyGameOver);
            Assert(overEv.body != null && dur.IsFinished, "the arbitrator concludes when one team is left");
            var over = GameOverData.Parse(overEv.body);
            Assert(over.GameMode == Rule1BattleSimulation.SettlementGameModeCompetitive && over.Results.Count == 2 &&
                   over.Results.First(r => r.PlayerId == 1).Result == GameResultCode.Win &&
                   over.Results.First(r => r.PlayerId == 2).Result == GameResultCode.Loss,
                $"GAME_OVER carries mode 0 and one row per participant (mode={over.GameMode})");
            var draw = CreateRuleSim(8, localId: 1, arbitratorId: 1);
            draw.SetElapsedMsForTest(draw.RoundDurationMs);
            draw.Step(25, BattleDirection.None, false);
            var drawEv = draw.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyGameOver);
            Assert(drawEv.body != null && GameOverData.Parse(drawEv.body).Results.All(r => r.Result == GameResultCode.Draw),
                "an opposed durability round that reaches its deadline is a draw");
            // A non-arbitrator never authors the conclusion.
            var notArb = CreateRuleSim(7, localId: 1, arbitratorId: 2);
            bool peerConcluded = false;
            for (int i = 0; i < 4; i++)
            {
                SpendLayer(notArb, i);
                peerConcluded |= notArb.OutgoingTcpEvents.Any(e => e.schemaId == GameEventSchemas.NotifyGameOver);
            }
            Assert(notArb.GetActor(2).State == ActorLifeState.Dead && !peerConcluded, "only the arbitrator sends GAME_OVER");
        }

        private static void TestTreasureCarriedGems()
        {
            // Rule 5 (server match/competitive_treasure.go): gems are scene items worth 1/2/3, the target is 22 points
            // per team member, and a death hands the carried gems back to the scene and empties the carried slot.
            var arb = CreateRuleSim(5, localId: 2, arbitratorId: 2);
            var me = arb.LocalActor;
            var enemy = arb.GetActor(1);
            Assert(arb.GetTeamTreasureTarget(1) == 22 && arb.GetTeamTreasureTarget(2) == 22, "the target is 22 points per team member");
            Place(me, 60, 60);
            Place(enemy, 300, 100);
            arb.Pickups.Clear();
            arb.Pickups.Add(new FieldPickup { SceneId = 152, Cell = new GridCell(1, 2) });
            var take = WalkIntoCol(arb, BattleDirection.Right, 2);
            Assert(take.tcp.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) && me.TreasureGems[2] == 1 &&
                   me.TreasureScore == 3 && arb.GetTeamTreasureScore(2) == 3,
                $"a value-3 gem is carried and published as 0x0FAD (score={me.TreasureScore})");

            // The arbitrator's finishing contact: the victim's gems lead the 0x0FA9 drop list.
            Place(enemy, 180, 60);
            enemy.State = ActorLifeState.Trapped;
            enemy.TreasureGems[0] = 2;
            enemy.TreasureGems[1] = 1;
            enemy.TreasureScore = 4;
            enemy.BasicPickupDelta[1] = 1;
            var kill = WalkIntoCol(arb, BattleDirection.Right, 4);
            var killedEv = kill.tcp.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyPlayerKilled);
            Assert(killedEv.body != null, "the arbitrator's finishing contact publishes 0x0FA9");
            var killed = PlayerKilledMessage.Parse(killedEv.body);
            Assert(killed.Items.Count == 4 && killed.Items.Count(i => i.ItemId == 150) == 2 &&
                   killed.Items.Count(i => i.ItemId == 151) == 1 && killed.Items.Count(i => i.ItemId == 2) == 1,
                $"the carried gems travel in the death-drop list with the ordinary drops (items={string.Join(",", killed.Items.Select(i => i.ItemId))})");
            Assert(enemy.State == ActorLifeState.Dead && enemy.TreasureScore == 0 && enemy.TreasureGems.All(g => g == 0) &&
                   arb.GetTeamTreasureScore(1) == 0 && me.TreasureScore == 3,
                "death empties the victim's carried slot and nobody else's");
            Assert(killed.Items.All(i => arb.Pickups.Any(p => !p.Consumed && p.SceneId == i.ItemId && p.Cell.Equals(new GridCell(i.Row, i.Column)))),
                "the gems are back in the arbitrator's scene at the listed cells");

            // Every other client (here the victim's own) follows the notification.
            var victimSim = CreateRuleSim(5, localId: 1, arbitratorId: 2);
            var self = victimSim.LocalActor;
            Place(self, 180, 60);
            self.State = ActorLifeState.Trapped;
            self.TreasureGems[0] = 2;
            self.TreasureGems[1] = 1;
            self.TreasureScore = 4;
            victimSim.Pickups.Clear();
            victimSim.ApplyRemoteMessage(2, GameEventSchemas.NotifyPlayerKilled, killedEv.body);
            Assert(self.State == ActorLifeState.Dead && self.TreasureScore == 0 && self.TreasureGems.All(g => g == 0),
                "0x0FA9 resets the carried slot on the receiving clients too");
            Assert(victimSim.Pickups.Count(p => !p.Consumed && p.SceneId == 150) == 2 && victimSim.Pickups.Count(p => !p.Consumed && p.SceneId == 151) == 1,
                "and re-creates the gems at the arbitrator's cells");
            // A dropped gem is an ordinary scene object again: the arbitrator's 0x0FAD moves it to its new carrier.
            var gemCell = killed.Items.First(i => i.ItemId == 151);
            var regain = new PlayerItemEventMessage
            {
                PlayerId = 2, ClientTime = 4000, ItemId = 151,
                PosX = (ushort)(gemCell.Column * 40 + 20), PosY = (ushort)(gemCell.Row * 40 + 20)
            };
            victimSim.ApplyRemoteMessage(2, GameEventSchemas.NotifyPlayerGetItem, regain.Marshal());
            Assert(victimSim.GetActor(2).TreasureScore == 2 && victimSim.GetTeamTreasureScore(2) == 2 &&
                   !victimSim.Pickups.Any(p => !p.Consumed && p.SceneId == 151),
                "a re-collected gem scores for its new carrier");

            // An oxygen death is reported by its owner (0x0FA7) and returns the gems the same way.
            var oxy = CreateRuleSim(5, localId: 1, arbitratorId: 2);
            var dying = oxy.LocalActor;
            Place(dying, 60, 60);
            dying.TreasureGems[2] = 1;
            dying.TreasureScore = 3;
            dying.State = ActorLifeState.Trapped;
            dying.TrappedElapsedMs = dying.OxygenMs;
            oxy.Step(25, BattleDirection.None, false);
            var dieEv = oxy.OutgoingTcpEvents.FirstOrDefault(e => e.schemaId == GameEventSchemas.NotifyPlayerDie);
            Assert(dieEv.body != null && dying.State == ActorLifeState.Dead, "the oxygen death is published as 0x0FA7");
            var die = PlayerDeathMessage.Parse(dieEv.body);
            Assert(die.Items.Count == 1 && die.Items[0].ItemId == 152 && dying.TreasureScore == 0 && dying.TreasureGems[2] == 0,
                $"0x0FA7 lists the carried gem and the slot is empty (items={die.Items.Count})");
            var observer = CreateRuleSim(5, localId: 2, arbitratorId: 2);
            observer.GetActor(1).TreasureGems[2] = 1;
            observer.GetActor(1).TreasureScore = 3;
            observer.Pickups.Clear();
            observer.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerDie, dieEv.body);
            Assert(observer.GetActor(1).State == ActorLifeState.Dead && observer.GetTeamTreasureScore(1) == 0 &&
                   observer.Pickups.Count(p => !p.Consumed && p.SceneId == 152) == 1,
                "0x0FA7 resets the carried slot and installs the listed gem on its receivers");
        }

        private static void TestPickupAuthority()
        {
            // Non-arbitrator: crossing into an item cell publishes 0x0FAC only. The scene object and the attribute
            // wait for the arbitrator's 0x0FAD (pickup.go: "0x0FAD is the sole proof" of a collection).
            var peer = CreateSim(9, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            var me = peer.LocalActor;
            Place(me, 60, 60);
            me.BombPower = 1; me.MaxBombPower = 8;
            var item = new FieldPickup { SceneId = 2, Cell = new GridCell(1, 2) };
            peer.Pickups.Clear();
            peer.Pickups.Add(item);
            var crossing = WalkIntoCol(peer, BattleDirection.Right, 2);
            Assert(crossing.peer.Count(e => e.schemaId == GameEventSchemas.RequestGetItem) == 1 &&
                   crossing.tcp.Count(e => e.schemaId == GameEventSchemas.RequestGetItem) == 1, "0x0FAC is published once on UDP and TCP");
            Assert(!crossing.peer.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) &&
                   !crossing.tcp.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem), "a non-arbitrator never authors 0x0FAD");
            Assert(!item.Consumed && me.BombPower == 1, "contact intent must neither consume the item nor apply its attribute");
            var request = PlayerItemEventMessage.Parse(crossing.peer.First(e => e.schemaId == GameEventSchemas.RequestGetItem).body);
            Assert(request.PlayerId == 2 && request.ItemId == 2 && request.PosX / 40 == 2 && request.PosY / 40 == 1,
                "0x0FAC carries the requester, the scene item and the actor coordinate");
            for (int i = 0; i < 4; i++) peer.Step(25, BattleDirection.None, false);
            Assert(!item.Consumed && me.BombPower == 1 && !peer.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.RequestGetItem),
                "standing on the item does not repeat the request (DiffGrid fires on the crossing only)");
            peer.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerGetItem, request.Marshal());
            Assert(item.Consumed && me.BombPower == 2, "the arbitrator's 0x0FAD commits the pickup exactly once");

            // Arbitrator: resolves a peer's 0x0FAC against its own scene registry and answers with one 0x0FAD.
            var arb = CreateSim(9, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            var remote = arb.GetActor(2);
            Place(remote, 100, 60);
            remote.BombPower = 1; remote.MaxBombPower = 8;
            var arbItem = new FieldPickup { SceneId = 2, Cell = new GridCell(1, 2) };
            arb.Pickups.Clear();
            arb.Pickups.Add(arbItem);
            arb.Step(25, BattleDirection.None, false);
            byte[] peerRequest = new PlayerItemEventMessage { PlayerId = 2, ClientTime = arb.ElapsedMs, ItemId = 2, PosX = 100, PosY = 60 }.Marshal();
            arb.ApplyRemoteMessage(2, GameEventSchemas.RequestGetItem, peerRequest);
            Assert(arbItem.Consumed && remote.BombPower == 2, "the arbitrator commits a validated request");
            Assert(arb.OutgoingPeerEvents.Count(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) == 1 &&
                   arb.OutgoingTcpEvents.Count(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) == 1, "the arbitrator answers with 0x0FAD on UDP and TCP");
            arb.ApplyRemoteMessage(2, GameEventSchemas.RequestGetItem, peerRequest);
            Assert(remote.BombPower == 2 && arb.OutgoingPeerEvents.Count(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) == 1,
                "an object that is already gone is not confirmed a second time");

            // The arbitrator's own contact is committed at once and published as 0x0FAD, never as a request.
            var arbMe = arb.LocalActor;
            Place(arbMe, 180, 60);
            arbMe.BombPower = 1; arbMe.MaxBombPower = 8;
            var own = new FieldPickup { SceneId = 2, Cell = new GridCell(1, 5) };
            arb.Pickups.Add(own);
            var ownCrossing = WalkIntoCol(arb, BattleDirection.Right, 5);
            Assert(own.Consumed && arbMe.BombPower == 2, "the arbitrator's own pickup applies immediately");
            Assert(ownCrossing.peer.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) &&
                   !ownCrossing.peer.Any(e => e.schemaId == GameEventSchemas.RequestGetItem), "the arbitrator publishes 0x0FAD for itself");
        }

        private static void TestMovementFieldAuthorityAndPass()
        {
            // Arbitrator drops glue under itself: REQUEST_USE_ITEM first, placement on the server's 0x0FB0.
            var arb = CreateSim(9, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            var me = arb.LocalActor;
            Place(me, 60, 60);
            arb.Pickups.Clear();
            me.GrantHeldAction(43, 2);
            Assert(arb.TryUseWorldItem(43) && arb.FieldObjects.Count == 0 && me.GlueCount == 2, "glue waits for NOTIFY_PLAYER_USE_ITEM");
            byte[] glue = LastUseItemRequest(arb);
            arb.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, glue);
            Assert(arb.FieldObjects.Count == 1 && arb.FieldObjects[0].ActionId == 43 && arb.FieldObjects[0].Cell.Equals(new GridCell(1, 1)) && me.GlueCount == 1,
                "0x0FB0 places the field and consumes one held action");
            Assert(arb.FieldObjects[0].PassableBy.Contains(1) && !arb.FieldObjects[0].PassableBy.Contains(2),
                "the leave-only pass goes to every actor whose footprint overlaps the cell at placement");

            // The centre leaves into the next cell while the 19 px footprint still overlaps: the pass is kept.
            while (me.PosX < 84) arb.Step(25, BattleDirection.Right, false);
            Assert(me.CurrentCell.Col == 2 && arb.FieldObjects[0].PassableBy.Contains(1), "pass survives while the footprint overlaps the cell");
            while (me.CurrentCell.Col != 1) arb.Step(25, BattleDirection.Left, false);
            Assert(me.MovementStatus == MovementStatusKind.None && arb.FieldObjects.Count == 1, "re-entering under a live pass must not trigger");
            while (me.PosX < 100) arb.Step(25, BattleDirection.Right, false);
            arb.Step(25, BattleDirection.None, false);
            Assert(!arb.FieldObjects[0].PassableBy.Contains(1), "pass is released once the whole footprint has left the cell");

            // Second glue on the same cell stacks (one scene object per use) instead of replacing the first.
            var stacked = new WorldUseItemEventData { PlayerId = 2, ClientTime = arb.ElapsedMs, ItemId = 43, PosX = 60, PosY = 60 };
            arb.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, stacked.Marshal());
            Assert(arb.FieldObjects.Count == 2 && arb.FieldObjects[1].OwnerId == 2, "a second placement stacks in the cell");
            arb.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, stacked.Marshal());
            Assert(arb.FieldObjects.Count == 2, "a repeated 0x0FB0 is one state transition");

            // Arbitrator contact: committed at once, published as 0x0FAD(43); both stacked fields fire in order.
            var back = WalkIntoCol(arb, BattleDirection.Left, 1);
            Assert(me.MovementStatus == MovementStatusKind.Slow && arb.FieldObjects.Count == 0, "arbitrator contact installs slow and consumes the fields");
            Assert(back.peer.Count(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem && PlayerItemEventMessage.Parse(e.body).ItemId == 43) == 2 &&
                   !back.peer.Any(e => e.schemaId == GameEventSchemas.RequestGetItem), "one 0x0FAD(43) per consumed field");
            uint slowExpiresAt = me.MovementStatusExpiresAtMs;
            Assert(slowExpiresAt == arb.ElapsedMs + 10_000, "slow lasts 10 s from the contact clock");
            while (arb.ElapsedMs < slowExpiresAt + 25) arb.Step(25, BattleDirection.None, false);
            Assert(me.MovementStatus == MovementStatusKind.Slow, "status survives the update that starts exactly at its expiry");
            arb.Step(25, BattleDirection.None, false);
            Assert(me.MovementStatus == MovementStatusKind.None, "status ends on the first update that starts after its expiry");

            // Non-arbitrator: 0x0FAC(42) on contact; field and actor change only on the arbitrator's 0x0FAD(42).
            var peer = CreateSim(9, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            var p = peer.LocalActor;
            Place(p, 60, 60);
            peer.Pickups.Clear();
            var banana = new WorldUseItemEventData { PlayerId = 1, ClientTime = peer.ElapsedMs, ItemId = 42, PosX = 140, PosY = 60 };
            peer.ApplyRemoteMessage(1, ExtendedGameEventSchemas.RequestUseItem, banana.Marshal());
            Assert(peer.FieldObjects.Count == 0, "a peer-relayed 0x0FAF is not a state transition");
            peer.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, banana.Marshal());
            Assert(peer.FieldObjects.Count == 1 && peer.FieldObjects[0].Cell.Equals(new GridCell(1, 3)) && peer.FieldObjects[0].OwnerId == 1,
                "a peer's banana is placed by the server's 0x0FB0 at the notified coordinate");
            var touch = WalkIntoCol(peer, BattleDirection.Right, 3);
            var touchRequests = touch.peer.Where(e => e.schemaId == GameEventSchemas.RequestGetItem).ToList();
            Assert(touchRequests.Count == 1 && touch.tcp.Count(e => e.schemaId == GameEventSchemas.RequestGetItem) == 1 &&
                   PlayerItemEventMessage.Parse(touchRequests[0].body).ItemId == 42, "banana contact publishes 0x0FAC(42)");
            Assert(p.MovementStatus == MovementStatusKind.None && peer.FieldObjects.Count == 1, "the contact waits for the arbitrator");
            peer.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerGetItem, touchRequests[0].body);
            Assert(p.MovementStatus == MovementStatusKind.ForcedSlide && p.ForcedSlideDirection == BattleDirection.Right && peer.FieldObjects.Count == 0,
                "0x0FAD(42) installs the forced slide and consumes the field");

            // The arbitrator confirms a peer's 0x0FAC(42) only while that field exists in its scene.
            var judge = CreateSim(9, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            var walker = judge.GetActor(2);
            Place(walker, 140, 60);
            judge.Step(25, BattleDirection.None, false);
            byte[] fieldRequest = new PlayerItemEventMessage { PlayerId = 2, ClientTime = judge.ElapsedMs, ItemId = 42, PosX = 140, PosY = 60 }.Marshal();
            judge.ApplyRemoteMessage(2, GameEventSchemas.RequestGetItem, fieldRequest);
            Assert(walker.MovementStatus == MovementStatusKind.None && !judge.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem),
                "no field, no confirmation");
            judge.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem,
                new WorldUseItemEventData { PlayerId = 2, ClientTime = judge.ElapsedMs, ItemId = 42, PosX = 140, PosY = 60 }.Marshal());
            judge.ApplyRemoteMessage(2, GameEventSchemas.RequestGetItem, fieldRequest);
            Assert(walker.MovementStatus == MovementStatusKind.ForcedSlide && judge.FieldObjects.Count == 0 &&
                   judge.OutgoingPeerEvents.Count(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) == 1 &&
                   judge.OutgoingTcpEvents.Count(e => e.schemaId == GameEventSchemas.NotifyPlayerGetItem) == 1,
                "the arbitrator commits the contact and answers with 0x0FAD(42)");
        }

        private static void TestAvatarHitConsumesOnlyTheForm()
        {
            // Local: a blast at the impact instant ends the temporary form only (applyVerifiedActorHit isAvatar).
            var sim = CreateSim(9, 3, 4, offline: false);
            var a = sim.LocalActor;
            Place(a, 140, 60);
            a.Facing = BattleDirection.Right;
            a.TransformationSceneId = 101;
            a.AvatarRoleId = 43;
            a.TransformationExpiresAtMs = sim.ElapsedMs + 30_000;
            a.MovementStatus = MovementStatusKind.Fast;
            a.MovementStatusExpiresAtMs = sim.ElapsedMs + 5_000;
            sim.Bombs.Add(new ActiveBomb { BombId = 8, OwnerId = 2, Cell = new GridCell(1, 3), Power = 1, PlacedAtMs = 0, ExplodeAtMs = sim.ElapsedMs + 25, RemoteOwned = true });
            sim.Step(25, BattleDirection.Right, false);
            Assert(a.State == ActorLifeState.Active && !a.IsTransformed, "an avatar hit ends the form without trapping");
            Assert(a.PosX == 140 && a.Facing == BattleDirection.Down && a.MovementStatus == MovementStatusKind.None,
                $"resetActorOnHit: no movement that frame, face down, status cleared (x={a.PosX}, facing={a.Facing})");
            Assert(a.ShieldActiveUntilMs == sim.ElapsedMs + 3_000, "recovery installs the 3 s post-transformation protection");
            var hits = sim.OutgoingPeerEvents.Where(e => e.schemaId == GameEventSchemas.PlayerBeExploded).ToList();
            Assert(hits.Count == 1 && sim.OutgoingTcpEvents.Count(e => e.schemaId == GameEventSchemas.PlayerBeExploded) == 1, "0x0FA5 published on UDP and TCP");
            var hit = PlayerExplodedMessage.Parse(hits[0].body);
            Assert(hit.PlayerId == 1 && hit.IsAvatar && hit.PosX == 140 && hit.PosY == 60, "the hit is reported as 0x0FA5 with IsAvatar=1 at the hit checkpoint");
            Assert(!sim.OutgoingPeerEvents.Any(e => e.schemaId == ModeEventSchemas.NotifyRecoverAvatar), "0x10E0 is reserved for the arbitrator's timed expiry");
            sim.Step(25, BattleDirection.Right, false);
            Assert(a.PosX > 140 && a.State == ActorLifeState.Active, "the actor keeps playing on the next frame, protected");

            // Remote: 0x0FA5 IsAvatar=1 consumes a peer's form, and is a no-op for an actor without one.
            var obs = CreateSim(9, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            var other = obs.GetActor(2);
            Place(other, 100, 60);
            other.TransformationSceneId = 115;
            other.TransformationExpiresAtMs = obs.ElapsedMs + 30_000;
            other.AxeCount = 9;
            byte[] avatarHit = new PlayerExplodedMessage { PlayerId = 2, ClientTime = obs.ElapsedMs, PosX = 104, PosY = 60, IsAvatar = true }.Marshal();
            obs.ApplyRemoteMessage(2, GameEventSchemas.PlayerBeExploded, avatarHit);
            Assert(other.State == ActorLifeState.Active && !other.IsTransformed && other.AxeCount == 0 && other.PosX == 104 && other.Facing == BattleDirection.Down,
                "a remote avatar hit ends the form (and its granted axes) at the reported checkpoint");
            Assert(other.IsInvulnerable(obs.ElapsedMs + 2_999) && !other.IsInvulnerable(obs.ElapsedMs + 3_000), "remote recovery protection is 3 s");
            obs.ApplyRemoteMessage(2, GameEventSchemas.PlayerBeExploded, avatarHit);
            Assert(other.State == ActorLifeState.Active, "an avatar hit without a form is a no-op, never a trap");
            byte[] bodyHit = new PlayerExplodedMessage { PlayerId = 2, ClientTime = obs.ElapsedMs, PosX = 104, PosY = 60, IsAvatar = false }.Marshal();
            obs.ApplyRemoteMessage(2, GameEventSchemas.PlayerBeExploded, bodyHit);
            Assert(other.State == ActorLifeState.Trapped, "an ordinary 0x0FA5 still traps");

            // A capture trap (41) consumed on its toucher's client reaches observers only as that 0x0FA5.
            var watch = CreateSim(9, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            var victim = watch.GetActor(2);
            watch.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem,
                new WorldUseItemEventData { PlayerId = 2, ClientTime = watch.ElapsedMs, ItemId = 41, PosX = 220, PosY = 60 }.Marshal());
            Assert(watch.FieldObjects.Count == 1 && watch.FieldObjects[0].ActionId == 41, "peer trap placed");
            Place(victim, 220, 60);
            watch.ApplyRemoteMessage(2, GameEventSchemas.PlayerBeExploded,
                new PlayerExplodedMessage { PlayerId = 2, ClientTime = watch.ElapsedMs, PosX = 220, PosY = 60, IsAvatar = false }.Marshal());
            Assert(victim.State == ActorLifeState.Trapped && watch.FieldObjects.Count == 0, "the trap that caught a peer is retired on observers too");
        }

        private static void TestUseItemRequestFlagsAndTileGate()
        {
            // FUN_00610631 (server battleActionSample): Flag1 = direction<<24 | wire power<<16 | row<<8 | col of the
            // flight endpoint, Flag2 = bubble owner, Flag3 = its PLAYER_USE_BOMB time, Flag4 = 1.
            var sim = CreateSim(9, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            var a = sim.LocalActor;
            Place(a, 60, 60);
            a.Facing = BattleDirection.Right;
            a.GrantHeldAction(44, 2);
            sim.Bombs.Add(new ActiveBomb { BombId = 77, OwnerId = 1, Cell = new GridCell(1, 4), Power = 3, PlacedAtMs = 1234, ExplodeAtMs = sim.ElapsedMs + 60_000, RemoteOwned = true });
            Assert(sim.TryUseWorldItem(44), "dart request accepted");
            Assert(a.DartCount == 2 && sim.Projectiles.Count == 0, "online the dart is only requested");
            var request = WorldUseItemEventData.Parse(LastUseItemRequest(sim));
            Assert(request.PlayerId == 2 && request.ItemId == 44 && request.PosX == 60 && request.PosY == 60, "request carries the user and coordinate");
            Assert(request.Flag1 == (0u << 24 | 4u << 16 | 1u << 8 | 4u) && request.Flag2 == 1 && request.Flag3 == 1234 && request.Flag4 == 1,
                $"dart flags {request.Flag1:X8}/{request.Flag2:X}/{request.Flag3}/{request.Flag4}");
            sim.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, request.Marshal());
            Assert(a.DartCount == 1 && sim.Projectiles.Count == 1 && sim.Projectiles[0].TargetBombId == 77 && sim.Projectiles[0].TargetCell.Equals(new GridCell(1, 4)),
                "0x0FB0 consumes the dart and resolves the bubble by owner, placement time and cell");
            for (int i = 0; i < 40; i++) sim.Step(25, BattleDirection.None, false);
            Assert(sim.Projectiles.Count == 1 && sim.Bombs[0].ExplodeAtMs > sim.ElapsedMs, "the dart is still flying 1000 ms after the notification");
            sim.Step(25, BattleDirection.None, false);
            Assert(sim.Projectiles.Count == 0 && sim.Bombs.Count == 1 && sim.Bombs[0].ExplodeAtMs <= sim.ElapsedMs,
                "the dart lands on the update that starts 1000 ms later: the bubble is due and the arbitrator commits it");

            // A miss still produces a request: the endpoint is the last flame-reachable cell and there is no bubble.
            var miss = CreateSim(9, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            var m = miss.LocalActor;
            Place(m, 60, 60);
            m.Facing = BattleDirection.Right;
            m.GrantHeldAction(46, 1);
            SetWall(miss, 1, 6);
            Assert(miss.TryUseWorldItem(46), "an axe without a target is still thrown");
            var missRequest = WorldUseItemEventData.Parse(LastUseItemRequest(miss));
            Assert(missRequest.Flag1 == (0u << 24 | 1u << 8 | 5u) && missRequest.Flag2 == 0xFFFFFFFFu && missRequest.Flag3 == 0 && missRequest.Flag4 == 0,
                $"miss flags {missRequest.Flag1:X8}/{missRequest.Flag2:X}/{missRequest.Flag3}/{missRequest.Flag4}");
            miss.Step(25, BattleDirection.None, false);
            m.Facing = BattleDirection.Up;
            Assert(miss.TryUseWorldItem(46), "axe thrown upwards");
            Assert(WorldUseItemEventData.Parse(LastUseItemRequest(miss)).Flag1 == (1u << 24 | 0u << 8 | 1u), "native walk direction: Right 0, Up 1, Left 2, Down 3");
            miss.Step(25, BattleDirection.None, false);
            SetWall(miss, 1, 2);
            m.Facing = BattleDirection.Right;
            Assert(!miss.TryUseWorldItem(46) && m.AxeCount == 1 && !miss.OutgoingTcpEvents.Any(e => e.schemaId == ExtendedGameEventSchemas.RequestUseItem),
                "no request at all when even the adjacent cell is blocked");

            // 006102d9: a static map object under the actor rejects every held action, even a walkable one.
            int under = 1 * miss.Map.Width + 1;
            var tile = miss.Map.Cells[under];
            tile.MapElementOccupied = true;
            miss.Map.Cells[under] = tile;
            m.GrantHeldAction(41, 1);
            m.GrantHeldAction(63, 1);
            Assert(!miss.TryUseWorldItem(41), "a trap cannot be placed on a map-object cell");
            m.State = ActorLifeState.Trapped;
            Assert(!miss.TryUseWorldItem(63), "the needle is rejected on a map-object cell as well");
            tile.MapElementOccupied = false;
            miss.Map.Cells[under] = tile;
            Assert(!miss.TryUseWorldItem(41), "a trapped actor can only use the needle");
            Assert(miss.TryUseWorldItem(63), "the needle is accepted while trapped on open ground");
            m.State = ActorLifeState.Active;
            Assert(!miss.TryUseWorldItem(63), "an active actor never uses the needle");

            // A notification that no longer fits the actor's state consumes nothing (canUseHeldAction).
            var stale = new WorldUseItemEventData { PlayerId = 2, ClientTime = miss.ElapsedMs + 1, ItemId = 63, PosX = 60, PosY = 60 };
            miss.ApplyRemoteMessage(0, ExtendedGameEventSchemas.NotifyPlayerUseItem, stale.Marshal());
            Assert(m.NeedleCount == 1 && m.State == ActorLifeState.Active, "an unusable 0x0FB0 must not consume the held action");
        }

        private static void TestBlastRetiresPlacedFields()
        {
            // Arbitrator: the blast retires every placed field in its cells; only 42/43 enter the 0x0FBF list.
            var arb = CreateSim(11, 3, 4, localId: 1, arbitratorId: 1, offline: false);
            Place(arb.LocalActor, 20, 100);
            arb.FieldObjects.Add(new BattleFieldObject { Id = 901, ActionId = 41, OwnerId = 2, Cell = new GridCell(1, 2) });
            arb.FieldObjects.Add(new BattleFieldObject { Id = 902, ActionId = 42, OwnerId = 2, Cell = new GridCell(1, 3) });
            arb.FieldObjects.Add(new BattleFieldObject { Id = 903, ActionId = 43, OwnerId = 2, Cell = new GridCell(1, 9) });
            arb.Pickups.Clear();
            arb.Bombs.Add(new ActiveBomb { BombId = 1, OwnerId = 1, Cell = new GridCell(1, 1), Power = 3, ExplodeAtMs = arb.ElapsedMs + 25 });
            arb.Step(25, BattleDirection.None, false);
            Assert(arb.FieldObjects.Count == 1 && arb.FieldObjects[0].Id == 903, "trap and banana under the flames are retired, the far glue stays");
            var burned = arb.OutgoingPeerEvents.Where(e => e.schemaId == ModeEventSchemas.NotifyItemExploded).ToList();
            Assert(burned.Count == 1 && arb.OutgoingTcpEvents.Count(e => e.schemaId == ModeEventSchemas.NotifyItemExploded) == 1, "0x0FBF published on UDP and TCP");
            var burnedItems = ItemsExplodedEventData.Parse(burned[0].body).Items;
            Assert(burnedItems.Count == 1 && burnedItems[0].itemId == 42 && burnedItems[0].row == 1 && burnedItems[0].col == 3,
                "0x0FBF lists the banana under its own scene id; a capture trap has no entry");

            // Non-arbitrator: the 0x0FA4 flame cross retires the same fields, 0x0FBF retires whatever sits in its cells.
            var peer = CreateSim(11, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            Place(peer.LocalActor, 20, 100);
            peer.FieldObjects.Add(new BattleFieldObject { Id = 901, ActionId = 41, OwnerId = 1, Cell = new GridCell(1, 2) });
            peer.FieldObjects.Add(new BattleFieldObject { Id = 902, ActionId = 42, OwnerId = 1, Cell = new GridCell(1, 3) });
            peer.FieldObjects.Add(new BattleFieldObject { Id = 903, ActionId = 43, OwnerId = 1, Cell = new GridCell(1, 9) });
            peer.FieldObjects.Add(new BattleFieldObject { Id = 904, ActionId = 41, OwnerId = 1, Cell = new GridCell(0, 9) });
            peer.Pickups.Clear();
            var stalePickup = new FieldPickup { SceneId = 3, Cell = new GridCell(1, 9) };
            peer.Pickups.Add(stalePickup);
            var notify = new BombExplodeMessage { PlayerId = 1, ClientTime = peer.ElapsedMs };
            notify.Bombs.Add(new ExplodedBombEntry { PlayerId = 1, ClientTime = 3000, BombId = 1, Row = 1, Column = 1, RowMin = 0, RowMax = 2, ColumnMin = 0, ColumnMax = 4 });
            peer.ApplyRemoteMessage(1, GameEventSchemas.NotifyBombExplode, notify.Marshal());
            Assert(peer.FieldObjects.Count == 2 && peer.FieldObjects.All(f => f.Cell.Col == 9), "fields on the reported flame cross are retired");
            var destroyed = new ItemsExplodedEventData { PlayerId = 1, Time = peer.ElapsedMs };
            destroyed.Items.Add((43u, 1, 9));
            peer.ApplyRemoteMessage(1, ModeEventSchemas.NotifyItemExploded, destroyed.Marshal());
            Assert(peer.FieldObjects.Count == 1 && peer.FieldObjects[0].Id == 904 && stalePickup.Consumed,
                "0x0FBF retires every scene object in the listed cell, whatever id the local copy holds");
        }

        private static void TestRandomAttributeFloorAndHeldStack()
        {
            // pickup.go changeAttributeBounded: scene 5's -1 stops at zero, never at one and never wraps.
            var sim = CreateSim(15, 13, 4, localId: 2, arbitratorId: 1, offline: false);
            var a = sim.LocalActor;
            int zeroes = 0, raised = 0;
            for (int row = 0; row < 13; row++)
            {
                for (int col = 0; col < 15; col++)
                {
                    a.BombCapacity = 1; a.BombPower = 1; a.SpeedRate = 1;
                    a.MaxBombCapacity = 8; a.MaxBombPower = 8; a.MaxSpeedRate = 8;
                    byte[] got = new PlayerItemEventMessage
                    {
                        PlayerId = 2, ClientTime = sim.ElapsedMs, ItemId = 5,
                        PosX = (ushort)(col * 40 + 20), PosY = (ushort)(row * 40 + 20)
                    }.Marshal();
                    sim.ApplyRemoteMessage(1, GameEventSchemas.NotifyPlayerGetItem, got);
                    int sum = a.BombCapacity + a.BombPower + a.SpeedRate;
                    Assert(sum == 2 || sum == 4, $"scene 5 changes exactly one attribute by one at ({row},{col}): {a.BombCapacity}/{a.BombPower}/{a.SpeedRate}");
                    if (sum == 2) zeroes++; else raised++;
                }
            }
            Assert(zeroes > 0 && raised > 0, $"scene 5 must produce both signs over the board (down={zeroes}, up={raised})");

            // held_action.go: an action stacks in its slot up to the native uint8 counter, not to nine.
            a.GlueCount = 0;
            for (int i = 0; i < 4; i++) a.GrantHeldAction(43, 3);
            Assert(a.GlueCount == 12, "four glue pickups stack to twelve");
            a.GrantHeldAction(43, 250);
            Assert(a.GlueCount == 255, "the stack saturates at 255");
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
            // The probe actor is the elected arbitrator here, so its own contact is resolved and published as 0x0FA9.
            Assert(c.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.NotifyPlayerKilled) &&
                   !c.OutgoingPeerEvents.Any(e => e.schemaId == GameEventSchemas.RequestKillPlayer), "arbitrator publishes the kill outcome");
        }

        /// <summary>
        /// native_scene_lifecycle.go beginMapRetirement keeps the later retirement time (found by tools/run-parity-diff.ps1).
        /// The other clients must follow the arbitrator: 0x0FA4 lists the box once, so they see a second hit only as the
        /// bubble's arm covering the box again.
        /// </summary>
        private static void TestWallRehitRestartsCountdown()
        {
            // One bubble on each side of a box; the box stops both arms, so the two are not chained. Returns when the box opens
            // on the arbitrator and on another client (ms after the first hit) and how often 0x0FA4 listed it.
            (uint host, uint peer, int listed) Run(uint secondHitAfterMs, uint firstNoticeDelayMs, uint secondNoticeDelayMs)
            {
                var host = CreateSim(11, 3, 4, localId: 1, arbitratorId: 1, offline: false);
                var peer = CreateSim(11, 3, 4, localId: 2, arbitratorId: 1, offline: false);
                int wallIdx = 1 * 11 + 6;
                var wall = host.Map.Cells[wallIdx];
                wall.Collision = CellCollision.Breakable; wall.FlamePassable = false; wall.MapElementOccupied = true; wall.Durability = 1; wall.MapElementId = 3015;
                host.Map.Cells[wallIdx] = peer.Map.Cells[wallIdx] = wall;
                uint firstHit = host.ElapsedMs + 25;
                host.Bombs.Add(new ActiveBomb { BombId = 1, OwnerId = 2, Cell = new GridCell(1, 4), Power = 2, ExplodeAtMs = firstHit, RemoteOwned = true });
                host.Bombs.Add(new ActiveBomb { BombId = 2, OwnerId = 2, Cell = new GridCell(1, 8), Power = 2, ExplodeAtMs = firstHit + secondHitAfterMs, RemoteOwned = true });
                var notices = new List<(uint arrivesAt, byte[] body)>();
                uint hostOpen = 0, peerOpen = 0;
                int listed = 0;
                for (int i = 0; i < 60; i++)
                {
                    host.Step(25, BattleDirection.None, false);
                    peer.Step(25, BattleDirection.None, false);
                    foreach (var e in host.OutgoingPeerEvents.Where(e => e.schemaId == GameEventSchemas.NotifyBombExplode))
                    {
                        listed += BombExplodeMessage.Parse(e.body).MapElems.Count;
                        notices.Add((host.ElapsedMs + (notices.Count == 0 ? firstNoticeDelayMs : secondNoticeDelayMs), e.body));
                    }
                    foreach (var n in notices.Where(n => n.arrivesAt == peer.ElapsedMs))
                        peer.ApplyRemoteMessage(1, GameEventSchemas.NotifyBombExplode, n.body);
                    if (hostOpen == 0 && host.Map.Cells[wallIdx].Collision == CellCollision.Open) hostOpen = host.ElapsedMs - firstHit;
                    if (peerOpen == 0 && peer.Map.Cells[wallIdx].Collision == CellCollision.Open) peerOpen = peer.ElapsedMs - firstHit;
                }
                return (hostOpen, peerOpen, listed);
            }

            void Expect(string what, (uint host, uint peer, int listed) want, (uint host, uint peer, int listed) got) =>
                Assert(want == got, $"{what}: want {want}, got {got} (box opens on the arbitrator, on another client, times listed)");

            Expect("second hit 200 ms later", (700, 700, 1), Run(200, 0, 0));
            Expect("second hit 200 ms later, 50 ms network delay", (700, 750, 1), Run(200, 50, 50));
            // The box has just opened on the arbitrator. A late first notice leaves it standing on the other client for another
            // 50 ms, but this arm did not hit a box and must not restart the countdown.
            Expect("next explosion as the box opens, late first notice", (500, 550, 1), Run(500, 50, 25));
        }

        /// <summary>
        /// Notices that arrive late or out of order must not leave something on one screen only
        /// (replay_checkpoint.go ApplyVerifiedItemDestruction / pickup.go retirePickupsAtCell retire hidden items too).
        /// </summary>
        private static void TestLateNoticesLeaveNoGhosts()
        {
            // The box broke at 3000 on the arbitrator and opened at 3500, where the next explosion burnt the item in it. The first
            // notice came 50 ms late, so the box is still closed here when the item is reported burnt: it must never appear.
            var peer = CreateSim(11, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            int wallIdx = 1 * 11 + 6;
            var wall = peer.Map.Cells[wallIdx];
            wall.Collision = CellCollision.Breakable; wall.FlamePassable = false; wall.MapElementOccupied = true; wall.Durability = 1; wall.MapElementId = 3015;
            peer.Map.Cells[wallIdx] = wall;
            peer.Pickups.Add(new FieldPickup { SceneId = 1, Cell = new GridCell(1, 6), Hidden = true });
            void Explosion(uint atMs, uint arrivesAtMs, Action<BombExplodeMessage> list)
            {
                while (peer.ElapsedMs < arrivesAtMs) peer.Step(25, BattleDirection.None, false);
                var notice = new BombExplodeMessage { PlayerId = 1, ClientTime = atMs };
                notice.Bombs.Add(new ExplodedBombEntry { PlayerId = 1, ClientTime = atMs - 3000, BombId = 1, Row = 1, Column = 4, RowMin = 1, RowMax = 1, ColumnMin = 4, ColumnMax = 6 });
                list(notice);
                peer.ApplyRemoteMessage(1, GameEventSchemas.NotifyBombExplode, notice.Marshal());
            }
            Explosion(3000, 3050, n => n.MapElems.Add(new ExplodedMapElementEntry { MapElementId = 3015, Row = 1, Column = 6 }));
            Explosion(3500, 3525, n => n.Items.Add(new GameItemCell { ItemId = 1, Row = 1, Column = 6 }));
            for (int i = 0; i < 4; i++) peer.Step(25, BattleDirection.None, false);
            Assert(peer.Map.Cells[wallIdx].Collision == CellCollision.Open, "the box is open here as well");
            Assert(!peer.Pickups.Any(p => !p.Consumed), "an item burnt on the arbitrator must not appear when the box opens here");

            // A bubble caught by a chain right after it was placed: its explosion overtakes the repeated placement datagram.
            var late = CreateSim(11, 3, 4, localId: 2, arbitratorId: 1, offline: false);
            var exploded = new BombExplodeMessage { PlayerId = 1, ClientTime = 3050 };
            exploded.Bombs.Add(new ExplodedBombEntry { PlayerId = 1, ClientTime = 3000, BombId = 1, Row = 1, Column = 4, RowMin = 0, RowMax = 2, ColumnMin = 3, ColumnMax = 5 });
            late.ApplyRemoteMessage(1, GameEventSchemas.NotifyBombExplode, exploded.Marshal());
            late.ApplyRemoteMessage(1, GameEventSchemas.PlayerUseBomb, new PlayerUseBombMessage { PlayerId = 1, ClientTime = 3000, BombId = 1, Row = 1, Column = 4, Power = 2 }.Marshal());
            Assert(late.Bombs.Count == 0, "a bubble that already exploded must not be placed again");
            late.ApplyRemoteMessage(1, GameEventSchemas.PlayerUseBomb, new PlayerUseBombMessage { PlayerId = 1, ClientTime = 3075, BombId = 2, Row = 1, Column = 4, Power = 2 }.Marshal());
            Assert(late.Bombs.Count == 1, "the next bubble in the same cell is a new one");
        }

        /// <summary>
        /// replay_checkpoint.go ApplyVerifiedBombPlacementAt: the fuse runs from the placement time on the round clock, not from
        /// the moment the packet is applied. After a stall this client's clock is seconds behind while it catches up; as the
        /// arbitrator it used to explode everybody's newest bubbles seconds too early.
        /// </summary>
        private static void TestFuseAfterAStall()
        {
            uint FuseEnd(uint clockBehindMs, uint placedAtMs)
            {
                var sim = CreateSim(11, 3, 4, localId: 1, arbitratorId: 1, offline: false); // its clock shows 3000
                sim.ClockBehindMs = clockBehindMs;
                sim.ApplyRemoteMessage(2, GameEventSchemas.PlayerUseBomb, new PlayerUseBombMessage { PlayerId = 2, ClientTime = placedAtMs, BombId = 1, Row = 1, Column = 4, Power = 2 }.Marshal());
                return sim.Bombs[0].ExplodeAtMs;
            }
            Assert(FuseEnd(0, 2950) == 5951, "normal case: 3001 ms after the placement");
            Assert(FuseEnd(5000, 7900) == 10901, "placed while this client stood still for 5 s: still 3001 ms after the placement");
            Assert(FuseEnd(5000, 60000) == 11001 && FuseEnd(0, 60000) == 6001, "a placement time from the future cannot keep a bubble alive");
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
