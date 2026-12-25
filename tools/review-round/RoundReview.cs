using System;
using System.Collections.Generic;
using System.Linq;
using Qqtang.Core.Battle;
using Qqtang.Core.Protocol;

namespace Qqtang.Tools
{
    public enum FindingKind { InFire, TooFast, TooFar, TooStrong, TooMany, FromTheFuture, OnlyHeSaysSo, InFireWhileLagging, LateBubble }

    public readonly record struct Finding(uint AtMs, ushort PlayerId, FindingKind Kind, string Text)
    {
        /// <summary>A bad network does it as well, or a network that somebody cuts on purpose: it counts only if it keeps happening.</summary>
        public bool MayBeJustLag => Kind == FindingKind.InFireWhileLagging || Kind == FindingKind.LateBubble;
    }

    /// <summary>
    /// Goes through a stored round and lists what an honest client does not do. A finding is a reason to watch that moment
    /// of the replay, not a verdict. Kept out of the client on purpose: it tells what is looked for.
    /// </summary>
    public static class RoundReview
    {
        private const uint StepMs = Rule1BattleSimulation.MovementProjectionStepMs;
        private const int Cell = Rule1BattleSimulation.CellSizePixels;

        private sealed class Track
        {
            /// <summary>Where he said he was, by his own clock, and how long the message took to the server.</summary>
            public readonly List<(uint at, int x, int y, uint late)> Moves = new();
            /// <summary>When he said that something hit him, by his own clock, and when the judge heard of it.</summary>
            public readonly List<(uint at, uint heard)> Hits = new();
            /// <summary>When and where the judge put him back into the round.</summary>
            public readonly List<(uint at, int x, int y)> Revived = new();
            /// <summary>By the judge, every 25 ms: how fast he can be (0 = trapped or dead), how far his bubbles reach, how many he may put down.</summary>
            public readonly List<(int speed, int reach, int bubbles)> Limits = new();

            public (int speed, int reach, int bubbles) Best(uint from, uint to)
            {
                var best = (speed: 0, reach: 0, bubbles: 0);
                for (int i = (int)(from / StepMs); i <= to / StepMs && i < Limits.Count; i++)
                    best = (Math.Max(best.speed, Limits[i].speed), Math.Max(best.reach, Limits[i].reach), Math.Max(best.bubbles, Limits[i].bubbles));
                return best;
            }

            public bool CouldWalk(uint from, uint to)
            {
                for (int i = (int)(from / StepMs); i <= to / StepMs && i < Limits.Count; i++)
                    if (Limits[i].speed == 0) return false;
                return true;
            }

            /// <summary>The nearest he was to a place around that time.</summary>
            public int Distance(uint at, int x, int y) => Moves.Where(m => m.at + 600 >= at && m.at <= at + 300)
                .Select(m => Math.Max(Math.Abs(m.x - x), Math.Abs(m.y - y))).DefaultIfEmpty(9999).Min();
        }

        public static List<Finding> Of(RoundRecord record, LoadedMapData map)
        {
            var findings = new List<Finding>();
            var tracks = record.Begin.Players.ToDictionary(p => p.PlayerId, _ => new Track());
            var fires = new List<(uint at, List<ExplodedBombEntry> bubbles, List<ushort> exposed)>();
            var claims = new List<(uint at, ushort player, int x, int y, string what)>();
            BattleJudge judge = null;
            judge = new BattleJudge(record.Begin, map, record.UsesFreeRule, (schema, body) =>
            {
                if (schema == ExtendedGameEventSchemas.NotifyPlayerRelive)
                {
                    var back = PlayerReliveEventData.Parse(body);
                    tracks[back.PlayerId].Revived.Add((back.ClientTime, back.Col * Cell + Cell / 2, back.Row * Cell + Cell / 2));
                }
                if (schema != GameEventSchemas.NotifyBombExplode) return;
                var burst = BombExplodeMessage.Parse(body);
                fires.Add((burst.ClientTime, burst.Bombs, judge.Sim.Actors
                    .Where(a => a.State == ActorLifeState.Active && !a.IsInvulnerable(burst.ClientTime) && !a.IsTransformed).Select(a => a.PlayerId).ToList()));
            });

            void Advance(uint until)
            {
                while (judge.Sim.ElapsedMs + StepMs <= until && !judge.Sim.IsFinished)
                {
                    judge.AdvanceTo(judge.Sim.ElapsedMs + StepMs);
                    foreach (var a in judge.Sim.Actors)
                    {
                        if (!tracks.TryGetValue(a.PlayerId, out var track)) continue;
                        int rate = Math.Max(judge.Sim.GetEffectiveSpeedRate(a, BattleDirection.Right), judge.Sim.GetEffectiveSpeedRate(a, BattleDirection.Down));
                        int speed = a.State == ActorLifeState.Active ? Rule1BattleSimulation.SpeedPixelsPerSecondByRate[Math.Min(rate, 10)] : 0;
                        while (track.Limits.Count <= judge.Sim.ElapsedMs / StepMs) track.Limits.Add((speed, a.BombPower, judge.Sim.GetEffectiveBombCapacity(a)));
                    }
                }
            }

            foreach (var entry in record.Entries)
            {
                Advance(entry.Stamp);
                if (judge.Sim.IsFinished) break; // they play on for a moment until the server ends the round
                if (tracks.TryGetValue(entry.From, out var track) && BattleJudge.IsOwnStatement(entry, judge.Sim.NativeRule))
                    Note(entry, track);
                judge.Apply(entry);
            }
            Advance(record.LengthMs);

            void Note(in RoundEntry entry, Track track)
            {
                ushort who = entry.From;
                uint at = 0;
                switch (entry.Schema)
                {
                    case GameEventSchemas.PlayerMove:
                        foreach (var m in PlayerMoveMessage.Parse(entry.Body).Entries)
                        {
                            at = m.Move.TimeStamp;
                            track.Moves.Add((at, m.Move.CurrentPosX, m.Move.CurrentPosY, entry.Stamp > at ? entry.Stamp - at : 0));
                        }
                        break;
                    case GameEventSchemas.PlayerUseBomb:
                        var bubble = PlayerUseBombMessage.Parse(entry.Body);
                        at = bubble.ClientTime;
                        claims.Add((at, who, bubble.Column * Cell + Cell / 2, bubble.Row * Cell + Cell / 2, "放泡泡"));
                        var best = track.Best(entry.Stamp > 2000 ? entry.Stamp - 2000 : 0, entry.Stamp);
                        var himself = judge.Sim.GetActor(who); // he may have picked up an item since the last step
                        best = (best.speed, Math.Max(best.reach, himself.BombPower), Math.Max(best.bubbles, judge.Sim.GetEffectiveBombCapacity(himself)));
                        if (bubble.Power - 1 > best.reach) findings.Add(new Finding(entry.Stamp, who, FindingKind.TooStrong, $"泡泡威力 {bubble.Power - 1} 格，他最多只有 {best.reach} 格"));
                        int down = judge.Sim.Bombs.Count(b => b.OwnerId == who) + 1;
                        if (down > best.bubbles) findings.Add(new Finding(entry.Stamp, who, FindingKind.TooMany, $"同时放了 {down} 个泡泡，他最多只能放 {best.bubbles} 个"));
                        if (at + 1000 < entry.Stamp) findings.Add(new Finding(entry.Stamp, who, FindingKind.LateBubble, $"放下的泡泡过了 {(entry.Stamp - at) / 1000.0:0.0} 秒才传到，别人来不及躲（可能真卡，也可能是故意断网）"));
                        break;
                    case GameEventSchemas.PlayerBeExploded:
                    case GameEventSchemas.NotifyPlayerDie:
                    case ModeEventSchemas.PlayerBeHarmed:
                        at = new BigEndianReader(entry.Body.AsSpan(2, 4).ToArray()).ReadUInt32();
                        track.Hits.Add((at, entry.Stamp));
                        break;
                    case GameEventSchemas.RequestKillPlayer:
                    case GameEventSchemas.RequestSavePlayer:
                        var touch = PlayerInteractionMessage.Parse(entry.Body);
                        at = touch.ClientTime;
                        var other = judge.Sim.GetActor(touch.DestinationPlayerId);
                        if (other != null && other.State == ActorLifeState.Trapped)
                            claims.Add((at, who, other.PosX, other.PosY, entry.Schema == GameEventSchemas.RequestKillPlayer ? "碰爆被困的对手" : "救队友"));
                        break;
                    case GameEventSchemas.RequestGetItem:
                        var item = PlayerItemEventMessage.Parse(entry.Body);
                        at = item.ClientTime;
                        claims.Add((at, who, item.PosX, item.PosY, "捡道具"));
                        break;
                    case ModeEventSchemas.RequestGetBun:
                    case ModeEventSchemas.RequestPutBun:
                        var bun = BunActionEventData.Parse(entry.Body);
                        at = bun.ClientTime;
                        claims.Add((at, who, bun.PosX, bun.PosY, entry.Schema == ModeEventSchemas.RequestGetBun ? "拿包子" : "放包子"));
                        break;
                }
                if (at > entry.Stamp + 250) findings.Add(new Finding(entry.Stamp, who, FindingKind.FromTheFuture, $"他的时钟比服务器快 {(at - entry.Stamp) / 1000.0:0.0} 秒"));
            }

            foreach (var (id, track) in tracks)
            {
                track.Moves.Sort();
                LookAtSpeed(id, track, findings);
            }
            foreach (var (at, bubbles, exposed) in fires)
                foreach (ushort id in exposed)
                    if (tracks.TryGetValue(id, out var track)) LookAtFire(at, bubbles, id, track, findings);
            foreach (var (at, who, x, y, what) in claims)
            {
                int distance = tracks[who].Distance(at, x, y);
                if (distance > 100) findings.Add(new Finding(at, who, FindingKind.TooFar, distance == 9999 ? $"{what}时没有报告自己在哪" : $"隔着 {distance / Cell} 格{what}"));
            }
            if (tracks.Count > 2)
                foreach (var lonely in record.Disputed.Where(d => d.reporters.Length == 1).GroupBy(d => d.reporters[0]))
                    findings.Add(new Finding(0, lonely.Key, FindingKind.OnlyHeSaysSo, $"有 {lonely.Count()} 条结果只有他一个人这么报"));
            findings.Sort((a, b) => a.AtMs.CompareTo(b.AtMs));
            return findings;
        }

        /// <summary>
        /// A client says where it is every 150 ms, standing or walking, however bad the network. What he walks beyond the
        /// fastest he could be adds up until he stands still; a hole in his reports counts as one such interval.
        /// </summary>
        private static void LookAtSpeed(ushort id, Track track, List<Finding> findings)
        {
            double tooFar = 0;
            for (int i = 1; i < track.Moves.Count; i++)
            {
                var (from, x, y, _) = track.Moves[i - 1];
                var (to, x2, y2, _) = track.Moves[i];
                // Dead or trapped, or put back into the round, which his own screen may learn later.
                if (!track.CouldWalk(from > 100 ? from - 100 : 0, to + 100) ||
                    track.Revived.Exists(r => r.at <= to && r.at + 10_000 > from && Math.Max(Math.Abs(x2 - r.x), Math.Abs(y2 - r.y)) <= Cell)) { tooFar = 0; continue; }
                int speed = track.Best(from > 1000 ? from - 1000 : 0, to + 1000).speed;
                tooFar = Math.Max(0, tooFar + Math.Abs(x2 - x) + Math.Abs(y2 - y) - speed * Math.Min(to - from, 175) / 1000.0);
                if (tooFar <= Cell / 2) continue; // honest players: 1 px at most in 84 real rounds
                findings.Add(new Finding(to, id, FindingKind.TooFast, $"比他最快能走的多走了 {tooFar / Cell:0.0} 格（当时最快每秒 {speed / (double)Cell:0.0} 格）"));
                tooFar = 0;
            }
        }

        /// <summary>
        /// He stood in burning cells before, during and after an explosion and did not say that it hit him. After: 150 ms, for a
        /// lost datagram shows him the explosion that much later. Of 10,000 honest rounds 6 are suspected, with 25 ms it was 15.
        /// </summary>
        private static void LookAtFire(uint at, List<ExplodedBombEntry> bubbles, ushort id, Track track, List<Finding> findings)
        {
            var moves = track.Moves;
            int from = moves.FindLastIndex(m => m.at + 100 <= at), to = moves.FindIndex(m => m.at >= at + 150);
            if (from < 0 || to < 0 || moves[to].at - moves[from].at > 500) return;
            for (int i = from; i <= to; i++)
            {
                int row = moves[i].y / Cell, column = moves[i].x / Cell;
                if (!bubbles.Exists(b => column == b.Column && row >= b.RowMin && row <= b.RowMax || row == b.Row && column >= b.ColumnMin && column <= b.ColumnMax)) return;
            }
            // Reported around that moment, or before it in a message that the judge had not got yet.
            if (track.Hits.Exists(h => h.at <= at + 600 && (h.at + 100 >= at || h.heard >= at))) return;
            uint late = moves.Skip(Math.Max(0, from - 3)).Take(to - from + 7).Max(m => m.late);
            findings.Add(late > 600
                ? new Finding(at, id, FindingKind.InFireWhileLagging, $"站在火里没被炸到，当时他的网络卡了 {late / 1000.0:0.0} 秒（可能真卡，也可能是故意断网）")
                : new Finding(at, id, FindingKind.InFire, "站在火里没被炸到"));
        }
    }
}
