using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Battle
{
    /// <summary>One team's bun house (native rule 3). The map's objective table lists one house per spawn side.</summary>
    public sealed class BunBase
    {
        public byte TeamId;
        /// <summary>Objective cell from the .map table (the anchor of a 3x3 bun-shop element on shop maps).</summary>
        public GridCell AnchorCell;
        /// <summary>Walkable cell where buns are taken from / delivered to this house.</summary>
        public GridCell TriggerCell;
        /// <summary>Buns currently stored in this house, keyed by the bun's colour (its origin team).</summary>
        public readonly Dictionary<byte, int> StoredByColour = new Dictionary<byte, int>();

        public int StoredOf(byte colourTeam) => StoredByColour.TryGetValue(colourTeam, out int n) ? n : 0;

        public int TotalStored
        {
            get
            {
                int total = 0;
                foreach (var kv in StoredByColour) total += kv.Value;
                return total;
            }
        }

        public int CapturedCount => TotalStored - StoredOf(TeamId);
    }

    /// <summary>A bun dropped by a defeated carrier (native pickup form 1).</summary>
    public struct LooseBun
    {
        public GridCell Cell;
        public byte ColourTeam;
    }

    /// <summary>
    /// Native rule 3 (抢包子) objective, following the conserved state the server mirrors from the original
    /// 0x0FB6..0x0FB9 family (server/internal/game/match/competitive_bun.go, read-only reference):
    /// every team starts with one bun of its own colour per member in its house; a player carries at most one bun;
    /// pickup form 0 takes a bun still stored in its colour's home house, form 1 takes a loose bun; a deposit always
    /// goes into the depositor's own house; a defeated or departed carrier drops its bun loose; a team wins once its
    /// house holds every opponent bun, and at the deadline the house holding the most buns wins (tie = draw).
    /// Requests are intent only: the elected arbitrator's notification is the sole state transition.
    /// </summary>
    public sealed partial class Rule1BattleSimulation
    {
        /// <summary>Re-send interval for an unanswered bun request while the actor still stands on the trigger cell.</summary>
        public const uint BunRequestRetryMs = 500;

        public List<BunBase> BunBases { get; } = new List<BunBase>();
        public List<LooseBun> LooseBuns { get; } = new List<LooseBun>();

        private readonly Dictionary<ushort, byte> _bunCarriedBy = new Dictionary<ushort, byte>();
        private readonly Dictionary<byte, int> _bunInitialByTeam = new Dictionary<byte, int>();
        private readonly List<ushort> _bunCarrierScratch = new List<ushort>();
        private uint _bunRequestPendingUntilMs;

        /// <summary>True for an online rule-3 match on a map that provides both bun houses.</summary>
        public bool UsesNativeBunObjective => NativeRule == 3 && !IsOfflineSoloMode && BunBases.Count >= 2;

        public bool TryGetCarriedBun(ushort playerId, out byte colourTeam) => _bunCarriedBy.TryGetValue(playerId, out colourTeam);

        /// <summary>True when the player carries a bun (native online rule 3 or the offline practice bun).</summary>
        public bool IsCarryingBun(ushort playerId) =>
            playerId != 0 && (_bunCarriedBy.ContainsKey(playerId) || (BunCarrierPlayerId == playerId && !UsesNativeBunObjective));

        public BunBase FindBunBase(byte teamId)
        {
            for (int i = 0; i < BunBases.Count; i++)
                if (BunBases[i].TeamId == teamId) return BunBases[i];
            return null;
        }

        private void ResetBunObjective()
        {
            BunBases.Clear();
            LooseBuns.Clear();
            _bunCarriedBy.Clear();
            _bunInitialByTeam.Clear();
            _bunRequestPendingUntilMs = 0;
        }

        /// <summary>Builds the two bun houses from the map objective table and assigns each to the team spawning beside it.</summary>
        private void InitializeBunObjective()
        {
            ResetBunObjective();
            if (NativeRule != 3 || Map == null || Map.ObjectiveCells.Count < 2) return;

            foreach (var actor in Actors)
            {
                _bunInitialByTeam.TryGetValue(actor.TeamId, out int count);
                _bunInitialByTeam[actor.TeamId] = count + 1;
            }
            if (_bunInitialByTeam.Count < 2) return;

            // Rank teams by how strongly their spawn cells prefer one house over the other, then hand out houses.
            var teams = new List<byte>(_bunInitialByTeam.Keys);
            teams.Sort();
            GridCell house0 = Map.ObjectiveCells[0], house1 = Map.ObjectiveCells[1];
            byte team0 = 0, team1 = 0;
            long bestGap = long.MinValue;
            for (int i = 0; i < teams.Count; i++)
            {
                long toHouse0 = SpawnDistanceSum(teams[i], house0), toHouse1 = SpawnDistanceSum(teams[i], house1);
                long gap = Math.Abs(toHouse0 - toHouse1);
                if (gap <= bestGap) continue;
                bestGap = gap;
                bool prefersHouse0 = toHouse0 <= toHouse1;
                byte other = 0;
                for (int k = 0; k < teams.Count; k++)
                    if (teams[k] != teams[i]) { other = teams[k]; break; }
                team0 = prefersHouse0 ? teams[i] : other;
                team1 = prefersHouse0 ? other : teams[i];
            }
            if (team0 == 0 || team1 == 0) return;
            AddBunBase(team0, house0);
            AddBunBase(team1, house1);
            RefreshBunSummary();
        }

        private long SpawnDistanceSum(byte teamId, GridCell house)
        {
            long sum = 0;
            foreach (var actor in Actors)
            {
                if (actor.TeamId != teamId) continue;
                sum += Math.Abs(actor.SpawnCell.Row - house.Row) + Math.Abs(actor.SpawnCell.Col - house.Col);
            }
            return sum;
        }

        private void AddBunBase(byte teamId, GridCell anchor)
        {
            var house = new BunBase { TeamId = teamId, AnchorCell = anchor, TriggerCell = ResolveBunTriggerCell(anchor) };
            house.StoredByColour[teamId] = _bunInitialByTeam.TryGetValue(teamId, out int initial) ? initial : 0;
            BunBases.Add(house);
        }

        /// <summary>
        /// On open-ground maps the objective cell itself is the house. On shop maps it is the top-left anchor of a
        /// 3x3 element whose corner is solid; the enterable house cell is the footprint centre (anchor + 1, + 1).
        /// </summary>
        private GridCell ResolveBunTriggerCell(GridCell anchor)
        {
            if (IsBunCellEnterable(anchor)) return anchor;
            var centre = new GridCell(anchor.Row + 1, anchor.Col + 1);
            if (IsBunCellEnterable(centre)) return centre;
            for (int dr = 0; dr <= 2; dr++)
            {
                for (int dc = 0; dc <= 2; dc++)
                {
                    var cell = new GridCell(anchor.Row + dr, anchor.Col + dc);
                    if (IsBunCellEnterable(cell)) return cell;
                }
            }
            return anchor;
        }

        private bool IsBunCellEnterable(GridCell cell) =>
            Map.InBounds(cell.Row, cell.Col) && Map.Cells[cell.Row * Map.Width + cell.Col].PlayerPassable(BattleDirection.None);

        /// <summary>Local actor intent: evaluated when the actor centre enters a cell, or to retry an unanswered request.</summary>
        private void StepLocalBunObjective(BattleActor local)
        {
            if (!UsesNativeBunObjective || local == null || local.State != ActorLifeState.Active) return;
            bool retryDue = _bunRequestPendingUntilMs != 0 && ElapsedMs >= _bunRequestPendingUntilMs;
            if (!local.CrossedCellThisStep && !retryDue) return;
            _bunRequestPendingUntilMs = 0;

            GridCell cell = local.CurrentCell;
            if (_bunCarriedBy.TryGetValue(local.PlayerId, out byte carried))
            {
                BunBase home = FindBunBase(local.TeamId);
                if (home != null && home.TriggerCell.Equals(cell))
                    EmitLocalBunAction(local, pickup: false, bunId: 0, colourTeam: carried);
                return;
            }
            for (int i = 0; i < LooseBuns.Count; i++)
            {
                if (!LooseBuns[i].Cell.Equals(cell)) continue;
                EmitLocalBunAction(local, pickup: true, bunId: 1, colourTeam: LooseBuns[i].ColourTeam);
                return;
            }
            for (int i = 0; i < BunBases.Count; i++)
            {
                BunBase house = BunBases[i];
                if (house.TeamId == local.TeamId || !house.TriggerCell.Equals(cell) || house.StoredOf(house.TeamId) <= 0) continue;
                EmitLocalBunAction(local, pickup: true, bunId: 0, colourTeam: house.TeamId);
                return;
            }
        }

        private void EmitLocalBunAction(BattleActor local, bool pickup, byte bunId, byte colourTeam)
        {
            var ev = new BunActionEventData
            {
                PlayerId = local.PlayerId, ClientTime = ElapsedMs,
                PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY),
                BunId = bunId, BunTeamId = colourTeam
            };
            byte[] payload = ev.Marshal();
            ushort schema;
            if (LocalPlayerId == ArbitratorPlayerId)
            {
                schema = pickup ? ModeEventSchemas.NotifyPlayerGetBun : ModeEventSchemas.NotifyPlayerPutBun;
                _seenBunActions.Add((schema, local.PlayerId, ElapsedMs));
                if (pickup) ApplyBunPickup(ev); else ApplyBunDeposit(ev);
            }
            else
            {
                schema = pickup ? ModeEventSchemas.RequestGetBun : ModeEventSchemas.RequestPutBun;
                _bunRequestPendingUntilMs = ElapsedMs + BunRequestRetryMs;
            }
            OutgoingPeerEvents.Add((schema, payload));
            OutgoingTcpEvents.Add((schema, payload));
        }

        /// <summary>Arbitrator-side validation of a peer's 0x0FB6 / 0x0FB8 intent; a valid one is confirmed and relayed.</summary>
        private void HandleBunRequest(bool pickup, BunActionEventData request)
        {
            if (!UsesNativeBunObjective || LocalPlayerId != ArbitratorPlayerId) return;
            BattleActor actor = GetActor(request.PlayerId);
            if (actor == null || actor.State != ActorLifeState.Active) return;
            bool carrying = _bunCarriedBy.TryGetValue(request.PlayerId, out byte carried);
            ushort notifySchema;
            if (pickup)
            {
                if (carrying) return;
                if (request.BunId == 0)
                {
                    BunBase house = FindBunBase(request.BunTeamId);
                    if (house == null || house.TeamId == actor.TeamId || house.StoredOf(house.TeamId) <= 0) return;
                }
                else if (request.BunId == 1)
                {
                    if (FindLooseBun(request.BunTeamId, PixelCell(request.PosX, request.PosY), exactCellOnly: true) < 0) return;
                }
                else
                {
                    return;
                }
                notifySchema = ModeEventSchemas.NotifyPlayerGetBun;
            }
            else
            {
                if (!carrying || FindBunBase(actor.TeamId) == null) return;
                request.BunTeamId = carried;
                notifySchema = ModeEventSchemas.NotifyPlayerPutBun;
            }
            if (!_seenBunActions.Add((notifySchema, request.PlayerId, request.ClientTime))) return;
            if (pickup) ApplyBunPickup(request); else ApplyBunDeposit(request);
            byte[] relay = request.Marshal();
            OutgoingPeerEvents.Add((notifySchema, relay));
            OutgoingTcpEvents.Add((notifySchema, relay));
        }

        /// <summary>Applies an arbitrator 0x0FB7 exactly like the server mirror (RecordBunAction pickup branch).</summary>
        private void ApplyBunPickup(BunActionEventData ev)
        {
            BattleActor actor = GetActor(ev.PlayerId);
            GridCell eventCell = PixelCell(ev.PosX, ev.PosY);
            if (_bunCarriedBy.TryGetValue(ev.PlayerId, out byte previous))
            {
                // One native carry slot: a new pickup proves the previous bun became loose first.
                _bunCarriedBy.Remove(ev.PlayerId);
                LooseBuns.Add(new LooseBun { Cell = actor != null ? actor.CurrentCell : eventCell, ColourTeam = previous });
            }
            if (ev.BunId == 0)
            {
                BunBase house = FindBunBase(ev.BunTeamId);
                if (house != null && house.StoredOf(ev.BunTeamId) > 0)
                    house.StoredByColour[ev.BunTeamId] = house.StoredOf(ev.BunTeamId) - 1;
            }
            else
            {
                int loose = FindLooseBun(ev.BunTeamId, eventCell, exactCellOnly: false);
                if (loose >= 0) LooseBuns.RemoveAt(loose);
            }
            _bunCarriedBy[ev.PlayerId] = ev.BunTeamId;
            if (ev.PlayerId == LocalPlayerId) _bunRequestPendingUntilMs = 0;
            StepAudioCues |= BattleAudioCue.Pickup;
            RefreshBunSummary();
        }

        /// <summary>Applies an arbitrator 0x0FB9: the bun always lands in the depositor's own house.</summary>
        private void ApplyBunDeposit(BunActionEventData ev)
        {
            BattleActor actor = GetActor(ev.PlayerId);
            _bunCarriedBy.Remove(ev.PlayerId);
            BunBase home = actor != null ? FindBunBase(actor.TeamId) : null;
            if (home != null)
                home.StoredByColour[ev.BunTeamId] = home.StoredOf(ev.BunTeamId) + 1;
            if (ev.PlayerId == LocalPlayerId) _bunRequestPendingUntilMs = 0;
            StepAudioCues |= BattleAudioCue.BunDelivery;
            RefreshBunSummary();
        }

        private int FindLooseBun(byte colourTeam, GridCell cell, bool exactCellOnly)
        {
            int fallback = -1;
            for (int i = 0; i < LooseBuns.Count; i++)
            {
                if (LooseBuns[i].ColourTeam != colourTeam) continue;
                if (LooseBuns[i].Cell.Equals(cell)) return i;
                if (fallback < 0) fallback = i;
            }
            return exactCellOnly ? -1 : fallback;
        }

        /// <summary>A defeated or departed carrier drops its bun where it stands (server dropCarriedBunLocked).</summary>
        private void DropBunsOfDefeatedCarriers()
        {
            if (_bunCarriedBy.Count == 0) return;
            _bunCarrierScratch.Clear();
            foreach (var kv in _bunCarriedBy)
            {
                BattleActor actor = GetActor(kv.Key);
                if (actor == null || actor.State == ActorLifeState.Dead) _bunCarrierScratch.Add(kv.Key);
            }
            if (_bunCarrierScratch.Count == 0) return;
            for (int i = 0; i < _bunCarrierScratch.Count; i++)
            {
                ushort playerId = _bunCarrierScratch[i];
                byte colour = _bunCarriedBy[playerId];
                _bunCarriedBy.Remove(playerId);
                BattleActor actor = GetActor(playerId);
                GridCell cell = actor != null ? actor.CurrentCell : new GridCell(0, 0);
                LooseBuns.Add(new LooseBun { Cell = cell, ColourTeam = colour });
            }
            RefreshBunSummary();
        }

        /// <summary>Team whose house holds every opponent bun (server hasCapturedEveryOpponent), or 0.</summary>
        private byte NativeBunCaptureWinner()
        {
            for (int i = 0; i < BunBases.Count; i++)
            {
                BunBase house = BunBases[i];
                bool capturedAll = true;
                foreach (var kv in _bunInitialByTeam)
                {
                    if (kv.Key == house.TeamId) continue;
                    if (house.StoredOf(kv.Key) < kv.Value) { capturedAll = false; break; }
                }
                if (capturedAll) return house.TeamId;
            }
            return 0;
        }

        /// <summary>Deadline winner (server timeoutWinner): the house holding the most buns; a tie is a draw (0).</summary>
        private byte NativeBunTimeoutWinner()
        {
            byte winner = 0;
            int highest = -1;
            bool tied = false;
            for (int i = 0; i < BunBases.Count; i++)
            {
                int total = BunBases[i].TotalStored;
                if (total > highest) { winner = BunBases[i].TeamId; highest = total; tied = false; }
                else if (total == highest) tied = true;
            }
            return tied ? (byte)0 : winner;
        }

        /// <summary>Keeps the legacy HUD summary fields (single carrier id, per-team captured count) in step.</summary>
        private void RefreshBunSummary()
        {
            if (NativeRule != 3 || IsOfflineSoloMode) return;
            ushort carrier = 0;
            byte colour = 0;
            if (_bunCarriedBy.TryGetValue(LocalPlayerId, out byte localColour))
            {
                carrier = LocalPlayerId;
                colour = localColour;
            }
            else
            {
                foreach (var kv in _bunCarriedBy)
                {
                    if (carrier == 0 || kv.Key < carrier) { carrier = kv.Key; colour = kv.Value; }
                }
            }
            BunCarrierPlayerId = carrier;
            BunTeamId = colour;
            for (int i = 0; i < BunBases.Count; i++)
                TeamBunScores[BunBases[i].TeamId] = BunBases[i].CapturedCount;
        }
    }
}
