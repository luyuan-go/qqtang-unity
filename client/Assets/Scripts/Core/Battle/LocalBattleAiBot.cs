using System;
using System.Collections.Generic;

namespace Qqtang.Core.Battle
{
    /// <summary>
    /// Tactical local AI bot for Offline Solo Practice mode.
    /// Zero-allocation per tick via reusable scratch grids: handles chained bomb blast prediction, directional terrain
    /// passability, boss hazard evasion, pickup & bun objectives, and safe tactical bomb placement.
    /// </summary>
    public sealed class LocalBattleAiBot
    {
        private enum BfsGoalKind : byte
        {
            SafeCell = 0,
            ExactCell = 1,
            VisiblePickup = 2,
            EnemyOrBreakable = 3,
            BunDeliveryArea = 4
        }

        private readonly ushort _playerId;
        private readonly Random _rng;
        private BattleDirection _cachedDir = BattleDirection.None;
        private uint _nextDecisionMs;

        // Reusable per-instance scratch buffers (eliminates ~120+ heap allocations/sec across offline bots)
        private int _bufH;
        private int _bufW;
        private bool[,] _danger;
        private bool[,] _hypoDanger;
        private bool[,] _visited;
        private bool[] _chainVisited = new bool[32];
        private readonly Queue<(GridCell cell, BattleDirection firstDir, int depth)> _bfsQueue =
            new Queue<(GridCell cell, BattleDirection firstDir, int depth)>(64);
        private readonly Queue<(GridCell origin, int power)> _bombChainQueue =
            new Queue<(GridCell origin, int power)>(16);
        private readonly List<BattleDirection> _safeDirs = new List<BattleDirection>(4);

        private static readonly BattleDirection[] CardinalDirs =
        {
            BattleDirection.Right, BattleDirection.Up, BattleDirection.Left, BattleDirection.Down
        };

        public LocalBattleAiBot(ushort playerId, int seed)
        {
            _playerId = playerId;
            _rng = new Random(seed ^ (playerId * 997));
        }

        public (BattleDirection move, bool placeBomb) Decide(Rule1BattleSimulation sim)
        {
            var me = sim.GetActor(_playerId);
            if (me == null || me.State != ActorLifeState.Active || sim.ElapsedMs < Rule1BattleSimulation.RoundStartClockMs)
                return (BattleDirection.None, false);

            var map = sim.Map;
            EnsureScratchBuffers(map.Height, map.Width);
            BuildDangerGrid(sim);
            GridCell cell = me.CurrentCell;

            // 1. If currently standing in danger (bomb/chain ray, active flame, or boss aura), immediately escape
            if (InBounds(map, cell) && _danger[cell.Row, cell.Col])
            {
                BattleDirection escape = FindBfsDirection(sim, me, cell, BfsGoalKind.SafeCell, default, allowCurrentDanger: true, _danger);
                _cachedDir = escape;
                _nextDecisionMs = sim.ElapsedMs + 120;
                return (escape, false);
            }

            // 2. Throttle strategic replanning so motion stays smooth
            if (sim.ElapsedMs < _nextDecisionMs)
            {
                if (_cachedDir != BattleDirection.None)
                {
                    GridCell next = StepCell(cell, _cachedDir);
                    if (IsWalkableCell(sim, next) && !_danger[next.Row, next.Col])
                        return (_cachedDir, false);
                }
            }
            _nextDecisionMs = sim.ElapsedMs + 220;

            // 3. If adjacent to an enemy, boss, or breakable wall AND we have an escape cell after chain-aware blast, drop bomb!
            if (CanPlaceMoreBombs(sim, me) && !HasBombAt(sim, cell))
            {
                bool targetAdj = HasAdjacentEnemyOrBreakable(sim, me, cell);
                if (targetAdj && HasSafeEscapeAfterBomb(sim, me, cell, me.BombPower))
                {
                    _cachedDir = BattleDirection.None;
                    return (BattleDirection.None, true);
                }
            }

            // 4. Chase trapped enemy to finish, or trapped ally to rescue
            foreach (var other in sim.Actors)
            {
                if (other.PlayerId == me.PlayerId || other.State != ActorLifeState.Trapped) continue;
                var dir = FindBfsDirection(sim, me, cell, BfsGoalKind.ExactCell, other.CurrentCell, allowCurrentDanger: false, _danger);
                if (dir != BattleDirection.None)
                {
                    _cachedDir = dir;
                    return (dir, false);
                }
            }

            // 4b. Offline Bun Capture objective: deliver carried bun home, or pick up unattended bun
            if (sim.IsOfflineSoloMode && sim.OfflineMode == OfflinePracticeMode.BunCapture)
            {
                if (sim.BunCarrierPlayerId == me.PlayerId)
                {
                    GridCell homeBase = me.TeamId == 1 ? new GridCell(0, 0) : new GridCell(map.Height - 1, map.Width - 1);
                    var homeDir = FindBfsDirection(sim, me, cell, BfsGoalKind.BunDeliveryArea, homeBase, allowCurrentDanger: false, _danger, maxDepth: 24);
                    if (homeDir != BattleDirection.None)
                    {
                        _cachedDir = homeDir;
                        return (homeDir, false);
                    }
                }
                else if (sim.BunCarrierPlayerId == 0 && InBounds(map, sim.OfflineBunCell))
                {
                    var bunDir = FindBfsDirection(sim, me, cell, BfsGoalKind.ExactCell, sim.OfflineBunCell, allowCurrentDanger: false, _danger, maxDepth: 20);
                    if (bunDir != BattleDirection.None)
                    {
                        _cachedDir = bunDir;
                        return (bunDir, false);
                    }
                }
            }

            // 5. Seek nearest visible pickup
            var pickupDir = FindBfsDirection(sim, me, cell, BfsGoalKind.VisiblePickup, default, allowCurrentDanger: false, _danger);
            if (pickupDir != BattleDirection.None)
            {
                _cachedDir = pickupDir;
                return (pickupDir, false);
            }

            // 6. Seek nearest cell adjacent to a breakable wall or opponent
            var huntDir = FindBfsDirection(sim, me, cell, BfsGoalKind.EnemyOrBreakable, default, allowCurrentDanger: false, _danger);
            if (huntDir != BattleDirection.None)
            {
                _cachedDir = huntDir;
                return (huntDir, false);
            }

            // 7. Random safe wander
            _safeDirs.Clear();
            foreach (var d in CardinalDirs)
            {
                var n = StepCell(cell, d);
                if (IsWalkableCell(sim, n) && !_danger[n.Row, n.Col]) _safeDirs.Add(d);
            }
            _cachedDir = _safeDirs.Count > 0 ? _safeDirs[_rng.Next(_safeDirs.Count)] : BattleDirection.None;
            if (_cachedDir != BattleDirection.None || sim.FieldObjects.Count == 0) return (_cachedDir, false);

            // 8. A banana peel, glue or a trap in every way out: over it rather than standing here for the rest of the round
            BuildDangerGrid(sim, avoidFieldObjects: false);
            foreach (var d in CardinalDirs)
            {
                var n = StepCell(cell, d);
                if (IsWalkableCell(sim, n) && !_danger[n.Row, n.Col]) return (d, false);
            }
            return (BattleDirection.None, false);
        }

        private void EnsureScratchBuffers(int h, int w)
        {
            if (_bufH == h && _bufW == w && _danger != null) return;
            _bufH = h;
            _bufW = w;
            _danger = new bool[h, w];
            _hypoDanger = new bool[h, w];
            _visited = new bool[h, w];
        }

        private void BuildDangerGrid(Rule1BattleSimulation sim, bool avoidFieldObjects = true)
        {
            var map = sim.Map;
            Array.Clear(_danger, 0, _danger.Length);
            foreach (var f in sim.Flames)
                if (InBounds(map, f.Cell)) _danger[f.Cell.Row, f.Cell.Col] = true;

            if (sim.Bombs.Count > 0)
                MarkBombsWithChain(sim, _danger, extraBombOrigin: null, extraBombPower: 0);

            foreach (var obj in sim.FieldObjects)
                if (avoidFieldObjects && InBounds(map, obj.Cell)) _danger[obj.Cell.Row, obj.Cell.Col] = true;

            foreach (var boss in sim.Bosses)
            {
                if (!boss.Alive) continue;
                GridCell bc = boss.CurrentCell;
                if (InBounds(map, bc)) _danger[bc.Row, bc.Col] = true;
                foreach (var d in CardinalDirs)
                {
                    GridCell adj = StepCell(bc, d);
                    if (InBounds(map, adj)) _danger[adj.Row, adj.Col] = true;
                }
            }
        }

        private void MarkBombsWithChain(Rule1BattleSimulation sim, bool[,] danger, GridCell? extraBombOrigin, int extraBombPower)
        {
            var map = sim.Map;
            int bombCount = sim.Bombs.Count;
            if (_chainVisited.Length < bombCount)
                _chainVisited = new bool[Math.Max(32, bombCount * 2)];
            else if (bombCount > 0)
                Array.Clear(_chainVisited, 0, bombCount);

            _bombChainQueue.Clear();
            if (extraBombOrigin.HasValue)
            {
                _bombChainQueue.Enqueue((extraBombOrigin.Value, extraBombPower));
            }
            else
            {
                for (int i = 0; i < bombCount; i++)
                {
                    _chainVisited[i] = true;
                    _bombChainQueue.Enqueue((sim.Bombs[i].Cell, sim.Bombs[i].Power));
                }
            }

            while (_bombChainQueue.Count > 0)
            {
                var (origin, power) = _bombChainQueue.Dequeue();
                if (!InBounds(map, origin)) continue;
                danger[origin.Row, origin.Col] = true;

                foreach (var dir in CardinalDirs)
                {
                    BattleCell previous = map.GetCell(origin.Row, origin.Col);
                    BattleDirection reverse = BattleCell.OppositeDirection(dir);
                    for (int s = 1; s <= power; s++)
                    {
                        GridCell next = StepOffset(origin, dir, s);
                        if (!map.InBounds(next.Row, next.Col)) break;

                        bool hitRegisteredBomb = false;
                        for (int bi = 0; bi < bombCount; bi++)
                        {
                            if (!sim.Bombs[bi].Cell.Equals(next)) continue;
                            danger[next.Row, next.Col] = true;
                            if (!_chainVisited[bi])
                            {
                                _chainVisited[bi] = true;
                                _bombChainQueue.Enqueue((sim.Bombs[bi].Cell, sim.Bombs[bi].Power));
                            }
                            hitRegisteredBomb = true;
                            break;
                        }
                        if (hitRegisteredBomb) break;

                        var tile = map.GetCell(next.Row, next.Col);
                        if (!previous.FlamePassableIn(reverse)) break;
                        if (!tile.FlamePassableIn(dir))
                        {
                            if (tile.Durability > 0) danger[next.Row, next.Col] = true;
                            break;
                        }
                        if (tile.Collision != CellCollision.Open) break;
                        danger[next.Row, next.Col] = true;
                        previous = tile;
                    }
                }
            }
        }

        private bool HasSafeEscapeAfterBomb(Rule1BattleSimulation sim, BattleActor me, GridCell bombCell, byte power)
        {
            Array.Copy(_danger, _hypoDanger, _danger.Length);
            MarkBombsWithChain(sim, _hypoDanger, bombCell, power);
            var escape = FindBfsDirection(sim, me, bombCell, BfsGoalKind.SafeCell, default, allowCurrentDanger: true, _hypoDanger, maxDepth: 6);
            return escape != BattleDirection.None;
        }

        private BattleDirection FindBfsDirection(
            Rule1BattleSimulation sim, BattleActor me, GridCell start, BfsGoalKind goalKind, GridCell targetCell,
            bool allowCurrentDanger, bool[,] avoidDanger = null, int maxDepth = 14)
        {
            var map = sim.Map;
            if (!InBounds(map, start)) return BattleDirection.None;
            Array.Clear(_visited, 0, _visited.Length);
            _bfsQueue.Clear();
            _visited[start.Row, start.Col] = true;

            foreach (var d in CardinalDirs)
            {
                GridCell n = StepCell(start, d);
                if (!IsWalkableCell(sim, n)) continue;
                if (!allowCurrentDanger && avoidDanger != null && avoidDanger[n.Row, n.Col]) continue;
                _visited[n.Row, n.Col] = true;
                if (IsBfsGoal(sim, me, goalKind, targetCell, n, avoidDanger)) return d;
                _bfsQueue.Enqueue((n, d, 1));
            }

            while (_bfsQueue.Count > 0)
            {
                var (cur, firstDir, depth) = _bfsQueue.Dequeue();
                if (depth >= maxDepth) continue;
                foreach (var d in CardinalDirs)
                {
                    GridCell n = StepCell(cur, d);
                    if (!IsWalkableCell(sim, n) || _visited[n.Row, n.Col]) continue;
                    if (!allowCurrentDanger && avoidDanger != null && avoidDanger[n.Row, n.Col]) continue;
                    _visited[n.Row, n.Col] = true;
                    if (IsBfsGoal(sim, me, goalKind, targetCell, n, avoidDanger)) return firstDir;
                    _bfsQueue.Enqueue((n, firstDir, depth + 1));
                }
            }
            return BattleDirection.None;
        }

        private static bool IsBfsGoal(Rule1BattleSimulation sim, BattleActor me, BfsGoalKind kind, GridCell targetCell, GridCell candidate, bool[,] dangerGrid)
        {
            switch (kind)
            {
                case BfsGoalKind.SafeCell:
                    return dangerGrid != null ? !dangerGrid[candidate.Row, candidate.Col] : true;
                case BfsGoalKind.ExactCell:
                    return candidate.Equals(targetCell);
                case BfsGoalKind.VisiblePickup:
                    return HasVisiblePickupAt(sim, candidate);
                case BfsGoalKind.EnemyOrBreakable:
                    return HasAdjacentEnemyOrBreakable(sim, me, candidate);
                case BfsGoalKind.BunDeliveryArea:
                    return Math.Abs(candidate.Row - targetCell.Row) + Math.Abs(candidate.Col - targetCell.Col) <= 2;
                default:
                    return false;
            }
        }

        private static bool HasAdjacentEnemyOrBreakable(Rule1BattleSimulation sim, BattleActor me, GridCell cell)
        {
            if (sim.Map.GetCell(cell.Row, cell.Col).MapElementOccupied) return false; // a bush: no bubble can be put down here
            foreach (var d in CardinalDirs)
            {
                GridCell n = StepCell(cell, d);
                if (!sim.Map.InBounds(n.Row, n.Col)) continue;
                if (sim.Map.GetCell(n.Row, n.Col).Collision == CellCollision.Breakable) return true;
            }
            int reach = Math.Min(4, (int)me.BombPower);
            foreach (var other in sim.Actors)
            {
                if (other.PlayerId == me.PlayerId || other.TeamId == me.TeamId || other.State == ActorLifeState.Dead) continue;
                int dist = Math.Abs(other.CurrentCell.Row - cell.Row) + Math.Abs(other.CurrentCell.Col - cell.Col);
                if (dist <= Math.Min(3, (int)me.BombPower)) return true;
                if ((other.CurrentCell.Row == cell.Row || other.CurrentCell.Col == cell.Col) && dist <= reach) return true;
            }
            foreach (var boss in sim.Bosses)
            {
                if (!boss.Alive) continue;
                int dist = Math.Abs(boss.CurrentCell.Row - cell.Row) + Math.Abs(boss.CurrentCell.Col - cell.Col);
                if (dist <= reach) return true;
            }
            return false;
        }

        private static bool CanPlaceMoreBombs(Rule1BattleSimulation sim, BattleActor actor)
        {
            int active = 0;
            foreach (var b in sim.Bombs) if (b.OwnerId == actor.PlayerId) active++;
            return active < actor.BombCapacity;
        }

        private static bool HasBombAt(Rule1BattleSimulation sim, GridCell c)
        {
            foreach (var b in sim.Bombs) if (b.Cell.Equals(c)) return true;
            return false;
        }

        private static bool HasVisiblePickupAt(Rule1BattleSimulation sim, GridCell c)
        {
            foreach (var p in sim.Pickups) if (!p.Hidden && !p.Consumed && p.Cell.Equals(c)) return true;
            return false;
        }

        private static bool IsWalkableCell(Rule1BattleSimulation sim, GridCell c)
        {
            if (!sim.Map.InBounds(c.Row, c.Col)) return false;
            if (sim.Map.GetCell(c.Row, c.Col).Collision != CellCollision.Open) return false;
            return !HasBombAt(sim, c);
        }

        private static bool InBounds(LoadedMapData map, GridCell c) => map.InBounds(c.Row, c.Col);

        private static GridCell StepCell(GridCell c, BattleDirection d) => StepOffset(c, d, 1);

        private static GridCell StepOffset(GridCell c, BattleDirection d, int steps)
        {
            switch (d)
            {
                case BattleDirection.Up: return new GridCell(c.Row - steps, c.Col);
                case BattleDirection.Down: return new GridCell(c.Row + steps, c.Col);
                case BattleDirection.Left: return new GridCell(c.Row, c.Col - steps);
                case BattleDirection.Right: return new GridCell(c.Row, c.Col + steps);
                default: return c;
            }
        }
    }
}
