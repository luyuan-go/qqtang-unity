using System;
using System.Collections.Generic;

namespace Qqtang.Core.Battle
{
    /// <summary>
    /// One authenticated PLAYER_MOVE (0x0FA2) path sample exactly as the native receiver consumes it
    /// (server/internal/game/battleengine/human_movement.go NativeHumanMovement).
    /// </summary>
    public struct NativeRemoteMove : IEquatable<NativeRemoteMove>
    {
        public ushort Sequence;
        public uint TimeMs;
        public int CurrentX, CurrentY;
        public int CornerX, CornerY;
        public int EndX, EndY;
        public BattleDirection Direction;
        public byte Speed;
        public bool Moving;
        public bool Forced;

        public bool Equals(NativeRemoteMove o) =>
            Sequence == o.Sequence && TimeMs == o.TimeMs &&
            CurrentX == o.CurrentX && CurrentY == o.CurrentY &&
            CornerX == o.CornerX && CornerY == o.CornerY &&
            EndX == o.EndX && EndY == o.EndY &&
            Direction == o.Direction && Speed == o.Speed && Moving == o.Moving && Forced == o.Forced;

        public override bool Equals(object obj) => obj is NativeRemoteMove o && Equals(o);
        public override int GetHashCode() => (Sequence << 16) ^ (int)TimeMs ^ (CurrentX << 8) ^ CurrentY;
    }

    /// <summary>Receiver-side native path state per remote human (human_movement.go nativeHumanMotion).</summary>
    public sealed class NativeRemoteMotion
    {
        public NativeRemoteMove Last;
        public bool HasLast;
        public NativeRemoteMove Current;
        public bool Active;
        public readonly List<NativeRemoteMove> Queue = new List<NativeRemoteMove>(4);
    }

    /// <summary>The deterministic path advertised by one PLAYER_MOVE (movement.go NativeMovementProjection).</summary>
    public struct NativeMovementProjection : IEquatable<NativeMovementProjection>
    {
        public bool HasCorner;
        public int CornerX, CornerY;
        public int EndX, EndY;

        public bool Equals(NativeMovementProjection o) =>
            HasCorner == o.HasCorner && CornerX == o.CornerX && CornerY == o.CornerY && EndX == o.EndX && EndY == o.EndY;

        public override bool Equals(object obj) => obj is NativeMovementProjection o && Equals(o);
        public override int GetHashCode() => (EndX << 16) ^ EndY ^ (CornerX << 8) ^ CornerY ^ (HasCorner ? 1 : 0);
    }

    /// <summary>
    /// 1:1 port of the original client movement resolver FUN_005cfc10 and its helpers, the FUN_005cf9b8
    /// PLAYER_MOVE corridor projection, the FUN_005b7999 / FUN_005d335c / FUN_005d33ab bubble pass state,
    /// the FUN_0060cac9 22 px contact probe with its CMapElem push counter, and the receiver path playback.
    /// Reference (read-only): server/internal/game/battleengine/movement.go, human_movement.go, step.go, types.go.
    /// </summary>
    public sealed partial class Rule1BattleSimulation
    {
        /// <summary>FUN_005cfc10 +/-40 px clamp of one elapsed-time update.</summary>
        public const int MaxMovementPixelsPerUpdate = 40;
        /// <summary>FUN_005cf9b8 fixed 0x19 ms projection step.</summary>
        public const uint MovementProjectionStepMs = 25;
        /// <summary>FUN_005b7f5c +/-3 px dynamic (bubble) entry boundary.</summary>
        public const int DynamicEntryBoundaryPixels = 3;
        /// <summary>FUN_005d33ab strict charge window and FUN_005d335c freshness (ms).</summary>
        public const uint NativePassChargeMinMs = 500;
        public const uint NativePassChargeMaxMs = 600;
        public const uint NativePassCollisionFreshMs = 100;
        /// <summary>FUN_0060cac9 contact probe distance from the actor centre.</summary>
        public const int MapElementContactOffsetPixels = 22;
        /// <summary>CMapElem push counter: one 2-point pulse per 50 ms of contact, moves above 12.</summary>
        public const uint MapElementPushPulseMs = 50;
        public const int MapElementPushThreshold = 12;
        /// <summary>FUN_005f3695 0x96 ms PLAYER_MOVE heartbeat accumulator.</summary>
        public const uint MovementHeartbeatMs = 150;
        /// <summary>CMapElem state-2 countdown (005ef2cf) before a destroyed element retires.</summary>
        public const uint MapDestructionMs = 500;

        private enum NativeCollisionKind : byte
        {
            None = 0,
            Static = 1,
            DynamicTypeOne = 2
        }

        private struct NativePointCollision
        {
            public GridCell Cell;
            public NativeCollisionKind Kind;
        }

        private BattleActor _movementScratch;

        // ------------------------------------------------------------------
        // Shared geometry helpers
        // ------------------------------------------------------------------

        public static void PixelDelta(BattleDirection dir, out int dx, out int dy)
        {
            switch (dir)
            {
                case BattleDirection.Right: dx = 1; dy = 0; return;
                case BattleDirection.Left: dx = -1; dy = 0; return;
                case BattleDirection.Down: dx = 0; dy = 1; return;
                case BattleDirection.Up: dx = 0; dy = -1; return;
                default: dx = 0; dy = 0; return;
            }
        }

        private static GridCell PixelCell(int x, int y) => new GridCell(y / CellSizePixels, x / CellSizePixels);

        private static int PositiveRemainder(int value, int modulus)
        {
            int remainder = value % modulus;
            if (remainder < 0) remainder += modulus;
            return remainder;
        }

        private bool TraversesStaticTerrain(BattleActor actor) =>
            actor != null && TryGetTransformation(actor.TransformationSceneId, out var td) && td.TraverseStaticTerrain;

        private ushort EffectiveSpeedPixelsPerSecond(BattleActor actor, BattleDirection dir)
        {
            byte rate = GetEffectiveSpeedRate(actor, dir);
            if (rate == 0 || rate >= SpeedPixelsPerSecondByRate.Length) return 0;
            return SpeedPixelsPerSecondByRate[rate];
        }

        /// <summary>movement.go consumeNativeMovementDistance.</summary>
        private int ConsumeNativeMovementDistance(BattleActor actor, BattleDirection dir, uint elapsedMs)
        {
            if (actor == null || elapsedMs == 0 || dir == BattleDirection.None) return 0;
            uint numerator = (uint)EffectiveSpeedPixelsPerSecond(actor, dir) * elapsedMs + actor.MoveRemainder;
            int distance = (int)(numerator / 1000u);
            actor.MoveRemainder = numerator % 1000u;
            if (distance > MaxMovementPixelsPerUpdate) distance = MaxMovementPixelsPerUpdate;
            return distance;
        }

        /// <summary>movement.go nativeMovementDistanceToCenter.</summary>
        public static int NativeMovementDistanceToCenter(int x, int y, BattleDirection dir, int distance)
        {
            int coordinate = x;
            int sign = 1;
            if (dir == BattleDirection.Up || dir == BattleDirection.Down) coordinate = y;
            if (dir == BattleDirection.Left || dir == BattleDirection.Up) sign = -1;
            int center = coordinate - PositiveRemainder(coordinate, CellSizePixels) + CellSizePixels / 2;
            int remaining = (center - coordinate) * sign;
            if (remaining <= 0) remaining += CellSizePixels;
            return remaining < distance ? remaining : distance;
        }

        // ------------------------------------------------------------------
        // FUN_005cfc10: one whole-update displacement
        // ------------------------------------------------------------------

        /// <summary>
        /// movement.go resolveNativeMovementDisplacement: try the full primary-axis displacement, then the
        /// walkable cell-centre clamp, then the perpendicular corner branch.
        /// </summary>
        private bool ResolveNativeMovementDisplacement(BattleActor actor, BattleDirection dir, int distance, bool allowCorner)
        {
            if (actor == null || distance <= 0 || dir == BattleDirection.None) return false;
            PixelDelta(dir, out int dx, out int dy);
            int startX = actor.PosX, startY = actor.PosY;
            int candidateX = startX + dx * distance;
            int candidateY = startY + dy * distance;

            // Native movement first queries the current centre cell with direction|0x80.
            GridCell source = PixelCell(startX, startY);
            if (Map.InBounds(source.Row, source.Col))
            {
                var tile = Map.Cells[source.Row * Map.Width + source.Col];
                if (tile.NativeGridAttrSet && !TraversesStaticTerrain(actor) && !tile.PlayerExitPassable(dir))
                    return false;
            }

            if (!NativeMovementSegmentCollision(actor, startX, startY, dir, distance, out int blockedX, out int blockedY))
            {
                actor.PosX = candidateX;
                actor.PosY = candidateY;
                return true;
            }

            // FUN_005cfc10 first tests the next centre on the travel axis when the full displacement collides.
            int partial = NativeMovementDistanceToCenter(startX, startY, dir, distance);
            if (partial < distance && !NativeMovementSegmentCollision(actor, startX, startY, dir, partial, out _, out _))
            {
                actor.PosX = startX + dx * partial;
                actor.PosY = startY + dy * partial;
                return true;
            }

            // Corner classification must use the point that actually blocked movement.
            if (allowCorner) ApplyNativeCornerCorrection(actor, blockedX, blockedY, dir, distance);
            return actor.PosX != startX || actor.PosY != startY;
        }

        /// <summary>
        /// movement.go nativeMovementSegmentCollision: whole-endpoint static check plus a per-pixel sweep of
        /// inactive dynamic entry strips so a fast update cannot skip a bubble's 3 px boundary.
        /// </summary>
        private bool NativeMovementSegmentCollision(BattleActor actor, int startX, int startY, BattleDirection dir, int distance, out int blockedX, out int blockedY)
        {
            blockedX = startX;
            blockedY = startY;
            if (actor == null || distance <= 0 || dir == BattleDirection.None) return true;
            PixelDelta(dir, out int dx, out int dy);
            for (int partial = 1; partial <= distance; partial++)
            {
                int cx = startX + dx * partial;
                int cy = startY + dy * partial;
                if (partial != distance)
                {
                    if (actor.NativePassActive || Bombs.Count == 0) continue;
                    NativeLeadingEdgeCollisions(actor, cx, cy, dir, out var c0, out var c1);
                    if (c0.Kind != NativeCollisionKind.DynamicTypeOne && c1.Kind != NativeCollisionKind.DynamicTypeOne) continue;
                }
                if (!NativePositionWalkable(actor, cx, cy, dir))
                {
                    blockedX = cx;
                    blockedY = cy;
                    return true;
                }
            }
            blockedX = 0;
            blockedY = 0;
            return false;
        }

        /// <summary>movement.go positionWalkable (FUN_005b7999 native corner order + pass charge touches).</summary>
        private bool NativePositionWalkable(BattleActor actor, int x, int y, BattleDirection dir)
        {
            if (!NativeLeadingEdgeCollisions(actor, x, y, dir, out var c0, out var c1)) return false;
            // FUN_005b7999 checks both cells for bounds before short-circuiting.
            if (!Map.InBounds(c0.Cell.Row, c0.Cell.Col) || !Map.InBounds(c1.Cell.Row, c1.Cell.Col)) return false;
            bool positiveFirst = dir == BattleDirection.Right || dir == BattleDirection.Up;
            for (int n = 0; n < 2; n++)
            {
                NativePointCollision collision = (n == 0) == positiveFirst ? c1 : c0;
                if (collision.Kind == NativeCollisionKind.None) continue;
                if (collision.Kind != NativeCollisionKind.DynamicTypeOne) return false;
                if (actor.NativePassActive)
                    return NativeCellBeyondPassable(actor, c0.Cell, dir) && NativeCellBeyondPassable(actor, c1.Cell, dir);
                // The inactive branch touches both native leading cells in FUN_005b7d1b order.
                if (positiveFirst)
                {
                    RecordNativePassCollision(actor, c1.Cell);
                    RecordNativePassCollision(actor, c0.Cell);
                }
                else
                {
                    RecordNativePassCollision(actor, c0.Cell);
                    RecordNativePassCollision(actor, c1.Cell);
                }
                return false;
            }
            return true;
        }

        /// <summary>FUN_005b7d1b leading-edge points (+/-0x13) in geometric negative/positive order.</summary>
        private bool NativeLeadingEdgeCollisions(BattleActor actor, int x, int y, BattleDirection dir, out NativePointCollision c0, out NativePointCollision c1)
        {
            int half = ActorHalfSizePixels;
            int x0, y0, x1, y1;
            switch (dir)
            {
                case BattleDirection.Right: x0 = x + half; y0 = y - half; x1 = x + half; y1 = y + half; break;
                case BattleDirection.Up: x0 = x - half; y0 = y - half; x1 = x + half; y1 = y - half; break;
                case BattleDirection.Left: x0 = x - half; y0 = y - half; x1 = x - half; y1 = y + half; break;
                case BattleDirection.Down: x0 = x - half; y0 = y + half; x1 = x + half; y1 = y + half; break;
                default:
                    c0 = default;
                    c1 = default;
                    return false;
            }
            c0 = NativePointCollisionAt(actor, x0, y0, dir);
            c1 = NativePointCollisionAt(actor, x1, y1, dir);
            return true;
        }

        /// <summary>movement.go nativePointCollision (FUN_005b7dc7 classifies type-1 objects before terrain).</summary>
        private NativePointCollision NativePointCollisionAt(BattleActor actor, int px, int py, BattleDirection dir)
        {
            var cell = PixelCell(px, py);
            if (px < 0 || py < 0 || !Map.InBounds(cell.Row, cell.Col))
                return new NativePointCollision { Cell = cell, Kind = NativeCollisionKind.Static };
            if (HasBombAt(cell) && (actor.NativePassActive || NativeDynamicBoundaryBlocks(px, py, dir)))
                return new NativePointCollision { Cell = cell, Kind = NativeCollisionKind.DynamicTypeOne };
            var tile = Map.Cells[cell.Row * Map.Width + cell.Col];
            if (!TraversesStaticTerrain(actor) && !tile.PlayerPassable(dir))
                return new NativePointCollision { Cell = cell, Kind = NativeCollisionKind.Static };
            return new NativePointCollision { Cell = cell, Kind = NativeCollisionKind.None };
        }

        /// <summary>FUN_005b7f5c: an actor already deeper than 3 px may leave a bubble cell, outside actors cannot enter.</summary>
        private static bool NativeDynamicBoundaryBlocks(int px, int py, BattleDirection dir)
        {
            int coordinate;
            switch (dir)
            {
                case BattleDirection.Right:
                case BattleDirection.Left:
                    coordinate = px;
                    break;
                case BattleDirection.Down:
                case BattleDirection.Up:
                    coordinate = py;
                    break;
                default:
                    return false;
            }
            int remainder = PositiveRemainder(coordinate, CellSizePixels);
            if (dir == BattleDirection.Right || dir == BattleDirection.Down)
                return remainder < DynamicEntryBoundaryPixels;
            return remainder >= CellSizePixels - DynamicEntryBoundaryPixels;
        }

        /// <summary>Active pass branch of FUN_005b7999: the whole next cell must be terrain-passable and bubble-free.</summary>
        private bool NativeCellBeyondPassable(BattleActor actor, GridCell collisionCell, BattleDirection dir)
        {
            var (dr, dc) = DirectionDelta(dir);
            if (dr == 0 && dc == 0) return false;
            var beyond = new GridCell(collisionCell.Row + dr, collisionCell.Col + dc);
            if (!Map.InBounds(beyond.Row, beyond.Col)) return false;
            var tile = Map.Cells[beyond.Row * Map.Width + beyond.Col];
            if (!TraversesStaticTerrain(actor) && !tile.PlayerPassable(dir)) return false;
            return !HasBombAt(beyond);
        }

        /// <summary>FUN_005d335c collision-state touch.</summary>
        private void RecordNativePassCollision(BattleActor actor, GridCell cell)
        {
            if (!actor.NativePassCollisionValid || !actor.NativePassCollisionCell.Equals(cell))
            {
                actor.NativePassCollisionValid = true;
                actor.NativePassCollisionCell = cell;
                actor.NativePassCollisionStartedAt = ElapsedMs;
            }
            actor.NativePassCollisionLastAt = ElapsedMs;
        }

        /// <summary>
        /// FUN_005d33ab: reached only after a successful local bubble placement. A strict 500..600 ms aligned
        /// charge with a fresh (&lt;100 ms) contact opens the one-cell traversal window.
        /// </summary>
        private bool ActivateNativePassState(BattleActor actor)
        {
            if (!actor.NativePassCollisionValid) return false;
            uint chargedFor = ElapsedMs - actor.NativePassCollisionStartedAt;
            uint sinceCollision = ElapsedMs - actor.NativePassCollisionLastAt;
            if (chargedFor <= NativePassChargeMinMs || chargedFor >= NativePassChargeMaxMs || sinceCollision >= NativePassCollisionFreshMs)
                return false;
            uint speed = EffectiveSpeedPixelsPerSecond(actor, actor.Facing);
            if (speed == 0) return false;
            actor.NativePassActive = true;
            actor.NativePassStartedAt = ElapsedMs;
            actor.NativePassDurationMs = (uint)CellSizePixels * 1000u / speed;
            if (actor.NativePassDurationMs == 0) actor.NativePassDurationMs = 1;
            return true;
        }

        /// <summary>FUN_005d3422 / FUN_005d341a partial reset at the exact duration boundary.</summary>
        private void ExpireNativePassState(BattleActor actor)
        {
            if (!actor.NativePassActive || ElapsedMs - actor.NativePassStartedAt < actor.NativePassDurationMs) return;
            actor.NativePassActive = false;
            actor.NativePassCollisionStartedAt = 0;
        }

        /// <summary>movement.go applyNativeCornerCorrection (rule virtual +0x2c tolerance = 6 px).</summary>
        private bool ApplyNativeCornerCorrection(BattleActor actor, int blockedX, int blockedY, BattleDirection dir, int distance)
        {
            if (actor == null || distance <= 0) return false;
            if (!NativeLeadingEdgeCollisions(actor, blockedX, blockedY, dir, out var c0, out var c1)) return false;
            bool negativeBlocked = c0.Kind != NativeCollisionKind.None;
            bool positiveBlocked = c1.Kind != NativeCollisionKind.None;
            if (negativeBlocked == positiveBlocked) return false;

            int coordinate = actor.PosY;
            BattleDirection negativeDirection = BattleDirection.Up, positiveDirection = BattleDirection.Down;
            if (dir == BattleDirection.Up || dir == BattleDirection.Down)
            {
                coordinate = actor.PosX;
                negativeDirection = BattleDirection.Left;
                positiveDirection = BattleDirection.Right;
            }
            int remainder = PositiveRemainder(coordinate, CellSizePixels);
            BattleDirection correction;
            if (negativeBlocked && remainder < CellSizePixels / 2)
                correction = positiveDirection;
            else if (negativeBlocked && remainder >= CellSizePixels - CornerSlideTolerancePixels && NativeCornerSideCellPassable(actor, positiveDirection))
                correction = positiveDirection;
            else if (positiveBlocked && remainder >= CellSizePixels / 2)
                correction = negativeDirection;
            else if (positiveBlocked && remainder <= CornerSlideTolerancePixels && NativeCornerSideCellPassable(actor, negativeDirection))
                correction = negativeDirection;
            else
                return false;

            PixelDelta(correction, out int cx, out int cy);
            // The native corner branch stops at its target centre instead of overshooting it.
            int step = NativeMovementDistanceToCenter(actor.PosX, actor.PosY, correction, distance);
            actor.PosX += cx * step;
            actor.PosY += cy * step;
            return true;
        }

        private bool NativeCornerSideCellPassable(BattleActor actor, BattleDirection dir)
        {
            var (dr, dc) = DirectionDelta(dir);
            if (actor == null || (dr == 0 && dc == 0)) return false;
            GridCell source = PixelCell(actor.PosX, actor.PosY);
            var side = new GridCell(source.Row + dr, source.Col + dc);
            if (!Map.InBounds(side.Row, side.Col)) return false;
            return TraversesStaticTerrain(actor) || Map.Cells[side.Row * Map.Width + side.Col].PlayerPassable(dir);
        }

        // ------------------------------------------------------------------
        // FUN_0060cac9: 22 px contact probe, bomb kick and CMapElem push counter
        // ------------------------------------------------------------------

        /// <summary>movement.go nativeWorldInteractionCell: the probe must have entered a different cell.</summary>
        private static bool NativeWorldInteractionCell(int x, int y, BattleDirection dir, out GridCell front)
        {
            int px = x, py = y;
            switch (dir)
            {
                case BattleDirection.Right: px += MapElementContactOffsetPixels; break;
                case BattleDirection.Up: py -= MapElementContactOffsetPixels; break;
                case BattleDirection.Left: px -= MapElementContactOffsetPixels; break;
                case BattleDirection.Down: py += MapElementContactOffsetPixels; break;
                default:
                    front = default;
                    return false;
            }
            front = PixelCell(px, py);
            return !front.Equals(PixelCell(x, y));
        }

        /// <summary>
        /// movement.go tryActorWorldInteraction for the local actor. Returns true when the native interaction
        /// branch ran this update; <paramref name="blocked"/> is true when it consumed the update without an
        /// event (push counter still charging), which suppresses ordinary displacement for this tick.
        /// </summary>
        private bool TryLocalWorldInteraction(BattleActor actor, BattleDirection dir, uint tickMs, out bool blocked)
        {
            blocked = false;
            if (dir == BattleDirection.None) return false;
            if (!NativeWorldInteractionCell(actor.PosX, actor.PosY, dir, out GridCell front)) return false;
            bool canKick = actor.CanKickBomb || (TryGetTransformation(actor.TransformationSceneId, out var td) && td.CanKickBomb);
            if (canKick && HasBombAt(front) && TryKickBombAtCell(actor, front, dir))
                return true;
            bool panda = TryGetTransformation(actor.TransformationSceneId, out var pd) && pd.CanPushBreakable;
            int handled = ChargeMapElementPush(actor, front, dir, panda, tickMs);
            if (handled == 0) return false;
            blocked = handled == 1;
            return true;
        }

        /// <summary>
        /// movement.go chargeMapElementPush. Returns 0 when no pushable element is contacted, 1 while the
        /// contact counter is charging, 2 when the element was pushed this update.
        /// </summary>
        private int ChargeMapElementPush(BattleActor actor, GridCell source, BattleDirection dir, bool pandaPredicate, uint tickMs)
        {
            if (!IsPushableMapElement(source, pandaPredicate) || !CanRequestMapElementPush(source, dir, pandaPredicate)) return 0;
            uint oldPulse = ElapsedMs / MapElementPushPulseMs;
            uint newPulse = (ElapsedMs + tickMs) / MapElementPushPulseMs;
            uint pulses = newPulse - oldPulse;
            if (pulses == 0) return 1;
            int index = source.Row * Map.Width + source.Col;
            uint next = (uint)Map.Cells[index].PushCounter + pulses * 2u;
            if (next <= MapElementPushThreshold)
            {
                Map.Cells[index].PushCounter = (byte)next;
                return 1;
            }
            Map.Cells[index].PushCounter = 0;
            return TryPushMapElementFrom(actor, source, dir, pandaPredicate) ? 2 : 1;
        }

        private bool IsPushableMapElement(GridCell source, bool pandaPredicate)
        {
            if (!Map.InBounds(source.Row, source.Col)) return false;
            var tile = Map.Cells[source.Row * Map.Width + source.Col];
            if (tile.IsRetiring) return false;
            bool eligible = pandaPredicate ? (tile.PandaPushable || tile.Pushable || tile.Collision == CellCollision.Breakable) : tile.Pushable;
            if (!eligible || tile.Collision == CellCollision.Open) return false;
            // FUN_005d8900 rejects any footprint wider or taller than one cell.
            if (tile.ElementWidth > 1 || tile.ElementHeight > 1) return false;
            return true;
        }

        /// <summary>movement.go canRequestMapElementPush: exactly the cell one step beyond must be empty.</summary>
        private bool CanRequestMapElementPush(GridCell source, BattleDirection dir, bool pandaPredicate)
        {
            var (dr, dc) = DirectionDelta(dir);
            if (dr == 0 && dc == 0) return false;
            var target = new GridCell(source.Row + dr, source.Col + dc);
            if (!Map.InBounds(target.Row, target.Col)) return false;
            var targetTile = Map.Cells[target.Row * Map.Width + target.Col];
            if (targetTile.MapElementOccupied || targetTile.MapElementId != 0 || targetTile.Collision != CellCollision.Open || HasBombAt(target))
                return false;
            for (int i = 0; i < FieldObjects.Count; i++)
                if (FieldObjects[i].Cell.Equals(target)) return false;
            for (int i = 0; i < Pickups.Count; i++)
                if (!Pickups[i].Consumed && !Pickups[i].Hidden && Pickups[i].Cell.Equals(target)) return false;
            for (int i = 0; i < Actors.Count; i++)
                if (Actors[i].State != ActorLifeState.Dead && Actors[i].CurrentCell.Equals(target)) return false;
            return true;
        }

        // ------------------------------------------------------------------
        // Local movement update (step.go movement phase for one actor)
        // ------------------------------------------------------------------

        /// <summary>
        /// One native movement update for an input-driven actor: optional world interaction (local actor only),
        /// elapsed-time distance consumption and FUN_005cfc10 displacement. Returns true if the actor moved.
        /// </summary>
        private bool StepNativeActorMovement(BattleActor actor, BattleDirection dir, uint tickMs, bool allowInteraction)
        {
            if (actor == null || dir == BattleDirection.None) return false;
            bool attempted = false;
            bool blocked = false;
            if (allowInteraction)
                attempted = TryLocalWorldInteraction(actor, dir, tickMs, out blocked);
            int distance = ConsumeNativeMovementDistance(actor, dir, tickMs);
            if (blocked || distance == 0) return false;
            int startX = actor.PosX, startY = actor.PosY;
            ResolveNativeMovementDisplacement(actor, dir, distance, !attempted);
            return actor.PosX != startX || actor.PosY != startY;
        }

        // ------------------------------------------------------------------
        // FUN_005cf9b8: PLAYER_MOVE corridor projection (sender)
        // ------------------------------------------------------------------

        /// <summary>
        /// movement.go ProjectNativeMovement: advance a disposable copy of <paramref name="source"/> in fixed
        /// 25 ms increments until FUN_005cfc10 can no longer move it. End is the complete collision endpoint;
        /// Corner is the position before the first perpendicular correction.
        /// </summary>
        public NativeMovementProjection ProjectNativeMovement(BattleActor source, BattleDirection dir)
        {
            var result = new NativeMovementProjection { EndX = source != null ? source.PosX : 0, EndY = source != null ? source.PosY : 0 };
            if (source == null || source.State != ActorLifeState.Active || dir == BattleDirection.None || Map == null) return result;
            BattleActor actor = CopyMovementScratch(source);
            actor.Facing = dir;
            int maxSteps = (Map.Width + Map.Height) * CellSizePixels + 1;
            for (int step = 0; step < maxSteps; step++)
            {
                int beforeX = actor.PosX, beforeY = actor.PosY;
                if (!ProjectNativeMovementStep(actor, dir, MovementProjectionStepMs, out BattleDirection movedDirection)) break;
                if (!result.HasCorner && movedDirection != dir)
                {
                    result.CornerX = beforeX;
                    result.CornerY = beforeY;
                    result.HasCorner = true;
                }
                result.EndX = actor.PosX;
                result.EndY = actor.PosY;
            }
            // FUN_005cf9b8 normalizes only the travel-axis endpoint's trailing 9/1 pixel.
            if (dir == BattleDirection.Left || dir == BattleDirection.Right)
                result.EndX = NormalizeProjectionEndpoint(result.EndX);
            else
                result.EndY = NormalizeProjectionEndpoint(result.EndY);
            return result;
        }

        private static int NormalizeProjectionEndpoint(int coordinate)
        {
            switch (coordinate % 10)
            {
                case 9: return coordinate + 1;
                case 1: return coordinate - 1;
                default: return coordinate;
            }
        }

        private bool ProjectNativeMovementStep(BattleActor actor, BattleDirection dir, uint elapsedMs, out BattleDirection movedDirection)
        {
            movedDirection = BattleDirection.None;
            int distance = ConsumeNativeMovementDistance(actor, dir, elapsedMs);
            if (distance == 0) return false;
            PixelDelta(dir, out int dx, out int dy);
            int startX = actor.PosX, startY = actor.PosY;
            int candidateX = startX + dx * distance, candidateY = startY + dy * distance;
            if (!ResolveNativeMovementDisplacement(actor, dir, distance, true)) return false;
            movedDirection = actor.PosX == candidateX && actor.PosY == candidateY
                ? dir
                : MovementDirectionBetween(startX, startY, actor.PosX, actor.PosY);
            return true;
        }

        private static BattleDirection MovementDirectionBetween(int sx, int sy, int ex, int ey)
        {
            if (ex > sx) return BattleDirection.Right;
            if (ex < sx) return BattleDirection.Left;
            if (ey > sy) return BattleDirection.Down;
            if (ey < sy) return BattleDirection.Up;
            return BattleDirection.None;
        }

        private BattleActor CopyMovementScratch(BattleActor source)
        {
            var s = _movementScratch ?? (_movementScratch = new BattleActor());
            s.PlayerId = source.PlayerId;
            s.PosX = source.PosX;
            s.PosY = source.PosY;
            s.MoveRemainder = source.MoveRemainder;
            s.Facing = source.Facing;
            s.State = source.State;
            s.SpeedRate = source.SpeedRate;
            s.MovementStatus = source.MovementStatus;
            s.TransformationSceneId = source.TransformationSceneId;
            s.AvatarRoleId = source.AvatarRoleId;
            s.CanKickBomb = source.CanKickBomb;
            s.NativePassCollisionValid = source.NativePassCollisionValid;
            s.NativePassCollisionCell = source.NativePassCollisionCell;
            s.NativePassCollisionStartedAt = source.NativePassCollisionStartedAt;
            s.NativePassCollisionLastAt = source.NativePassCollisionLastAt;
            s.NativePassActive = source.NativePassActive;
            s.NativePassStartedAt = source.NativePassStartedAt;
            s.NativePassDurationMs = source.NativePassDurationMs;
            return s;
        }

        // ------------------------------------------------------------------
        // Receiver: PLAYER_MOVE path playback (human_movement.go)
        // ------------------------------------------------------------------

        /// <summary>
        /// human_movement.go nativeHumanPathPosition: travel the held axis to the correction corner, cross to
        /// the endpoint's lane, then continue to the endpoint at the exact native speed.
        /// </summary>
        public static void NativeHumanPathPosition(in NativeRemoteMove move, uint timeMs, out int x, out int y)
        {
            x = move.CurrentX;
            y = move.CurrentY;
            if (!move.Moving || timeMs <= move.TimeMs) return;
            int rate = Math.Min((int)move.Speed, SpeedPixelsPerSecondByRate.Length - 1);
            long distance = (long)SpeedPixelsPerSecondByRate[rate] * (timeMs - move.TimeMs) / 1000L;
            PixelDelta(move.Direction, out int dx, out int dy);

            int count = 0;
            int p0x = 0, p0y = 0, p1x = 0, p1y = 0;
            if (move.CornerX != 0 || move.CornerY != 0)
            {
                // A later heartbeat already beyond the corner must not walk back to it.
                bool beforeCorner = (move.CornerX - x) * dx + (move.CornerY - y) * dy >= 0;
                if (beforeCorner)
                {
                    int cx = x, cy = y;
                    if (dx != 0) cx = move.CornerX; else cy = move.CornerY;
                    p0x = cx; p0y = cy;
                    if (dx != 0) cy = move.EndY; else cx = move.EndX;
                    p1x = cx; p1y = cy;
                    count = 2;
                }
            }
            for (int n = 0; n <= count; n++)
            {
                int tx, ty;
                if (n < count)
                {
                    tx = n == 0 ? p0x : p1x;
                    ty = n == 0 ? p0y : p1y;
                }
                else
                {
                    tx = move.EndX;
                    ty = move.EndY;
                }
                // Wire paths are axis-aligned: correct cross-axis quantization first.
                if (x != tx && y != ty)
                {
                    if (dx != 0) y = ty; else x = tx;
                }
                long ox = tx - x, oy = ty - y;
                long length = (ox < 0 ? -ox : ox) + (oy < 0 ? -oy : oy);
                if (length <= distance)
                {
                    x = tx;
                    y = ty;
                    distance -= length;
                    continue;
                }
                if (ox > 0) x += (int)distance; else if (ox < 0) x -= (int)distance;
                if (oy > 0) y += (int)distance; else if (oy < 0) y -= (int)distance;
                return;
            }
        }

        /// <summary>
        /// human_movement.go ReconcileHumanMovementPath: validate, discard stale samples by TimeMS and the
        /// signed 16-bit Sequence, then queue the path for clock-aligned playback.
        /// </summary>
        public bool ReconcileRemoteMovementPath(BattleActor actor, NativeRemoteMove move)
        {
            if (actor == null || actor.IsLocal || Map == null) return false;
            if (move.Moving && move.Direction == BattleDirection.None) return false;
            if (move.Speed >= SpeedPixelsPerSecondByRate.Length) return false;
            int maxX = Map.Width * CellSizePixels, maxY = Map.Height * CellSizePixels;
            if (!PathPointInside(move.CurrentX, move.CurrentY, maxX, maxY) ||
                !PathPointInside(move.CornerX, move.CornerY, maxX, maxY) ||
                !PathPointInside(move.EndX, move.EndY, maxX, maxY))
                return false;
            if (actor.State == ActorLifeState.Dead) return false;

            var motion = actor.RemoteMotion ?? (actor.RemoteMotion = new NativeRemoteMotion());
            if (motion.HasLast)
            {
                // Same-segment heartbeats remain legal. Only a same-clock forced checkpoint may replace a path.
                if (move.TimeMs < motion.Last.TimeMs ||
                    (short)(move.Sequence - motion.Last.Sequence) < 0 ||
                    (move.TimeMs == motion.Last.TimeMs && (!move.Forced || move.Equals(motion.Last))))
                    return false;
            }
            motion.Last = move;
            motion.HasLast = true;
            motion.Queue.Add(move);
            AdvanceRemoteMotion(actor, ElapsedMs);
            return true;
        }

        private static bool PathPointInside(int x, int y, int maxX, int maxY) => x >= 0 && y >= 0 && x < maxX && y < maxY;

        /// <summary>human_movement.go advanceHumanMovement + render-side correction blending.</summary>
        private void AdvanceRemoteMotion(BattleActor actor, uint timeMs)
        {
            var motion = actor.RemoteMotion;
            if (motion == null) return;
            bool switched = false;
            while (motion.Queue.Count > 0 && motion.Queue[0].TimeMs <= timeMs)
            {
                motion.Current = motion.Queue[0];
                motion.Active = true;
                motion.Queue.RemoveAt(0);
                switched = true;
            }
            if (!motion.Active || actor.State != ActorLifeState.Active) return;
            int oldX = actor.PosX, oldY = actor.PosY;
            NativeHumanPathPosition(motion.Current, timeMs, out int x, out int y);
            actor.PosX = x;
            actor.PosY = y;
            if (motion.Current.Direction != BattleDirection.None) actor.Facing = motion.Current.Direction;
            actor.Moving = motion.Current.Moving;
            // Judged rounds keep to what role and items give: a client that walks faster than that shows up in the review.
            if (ArbitratorPlayerId != JudgePlayerId && motion.Current.Speed > 0 && !actor.IsTransformed && actor.MovementStatus == MovementStatusKind.None)
                actor.SpeedRate = motion.Current.Speed;
            if (switched) BlendRemoteCorrection(actor, oldX, oldY);
        }

        /// <summary>
        /// Visual-only blending of a path correction (005d09d6 / 005d1211 role): the logical position follows the
        /// native path exactly, while the rendered offset keeps the old on-screen position and fades out. Large
        /// discontinuities (respawn/teleport/checkpoint) snap immediately.
        /// </summary>
        private static void BlendRemoteCorrection(BattleActor actor, int previousX, int previousY)
        {
            float offsetX = actor.VisualOffsetX + (previousX - actor.PosX);
            float offsetY = actor.VisualOffsetY + (previousY - actor.PosY);
            if (offsetX * offsetX + offsetY * offsetY > RemoteVisualSnapPixels * RemoteVisualSnapPixels)
            {
                actor.VisualOffsetX = 0f;
                actor.VisualOffsetY = 0f;
                return;
            }
            actor.VisualOffsetX = offsetX;
            actor.VisualOffsetY = offsetY;
        }

        /// <summary>Corrections beyond one cell are treated as teleports and snapped.</summary>
        public const float RemoteVisualSnapPixels = 40f;
        /// <summary>Exponential time constant of the visual correction fade.</summary>
        public const float RemoteVisualBlendTimeConstantMs = 60f;

        private static void DecayVisualOffset(BattleActor actor, uint deltaMs)
        {
            if (actor.VisualOffsetX == 0f && actor.VisualOffsetY == 0f) return;
            float keep = (float)Math.Exp(-(double)deltaMs / RemoteVisualBlendTimeConstantMs);
            actor.VisualOffsetX *= keep;
            actor.VisualOffsetY *= keep;
            if (actor.VisualOffsetX * actor.VisualOffsetX + actor.VisualOffsetY * actor.VisualOffsetY < 0.25f)
            {
                actor.VisualOffsetX = 0f;
                actor.VisualOffsetY = 0f;
            }
        }

        // ------------------------------------------------------------------
        // Deterministic probes for CoreTests (same assembly; mirrors server movement_probe.go)
        // ------------------------------------------------------------------

        internal void SetElapsedMsForTest(uint elapsedMs) => ElapsedMs = elapsedMs;

        internal bool ProbeResolveNativeDisplacement(BattleActor actor, BattleDirection dir, int distance, bool allowCorner) =>
            ResolveNativeMovementDisplacement(actor, dir, distance, allowCorner);

        internal bool ProbeNativePositionWalkable(BattleActor actor, int x, int y, BattleDirection dir) =>
            NativePositionWalkable(actor, x, y, dir);

        internal bool ProbeActivateNativePass(BattleActor actor) => ActivateNativePassState(actor);

        /// <summary>human_movement.go stopNativeHumanMovement (checkpoint/trap/relive).</summary>
        private static void StopRemoteMotion(BattleActor actor)
        {
            if (actor?.RemoteMotion == null) return;
            actor.RemoteMotion.Active = false;
            actor.RemoteMotion.Queue.Clear();
            actor.VisualOffsetX = 0f;
            actor.VisualOffsetY = 0f;
        }
    }
}
