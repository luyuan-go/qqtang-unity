using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;

namespace Qqtang.Core.Battle
{
    public enum BattleDirection : byte
    {
        None = 0,
        Right = 1,
        Up = 2,
        Left = 3,
        Down = 4
    }

    public enum ActorLifeState : byte
    {
        Active = 0,
        Trapped = 1,
        Dead = 2
    }

    public enum MovementStatusKind : byte
    {
        None = 0,
        Slow = 1,
        ForcedSlide = 2,
        Fast = 3
    }

    public enum OfflinePracticeMode : byte
    {
        Classic = 0,
        BossRaid = 1,
        BunCapture = 2,
        SculptureDefense = 3,
        KickBomb = 4,
        MachineDodge = 5,
        BoxPush = 6
    }

    public enum BattleLifecycleKind : byte
    {
        PermanentElimination = 0,
        TimedRespawn = 1,
        NativeDurability = 2
    }

    public struct ScheduledPickup
    {
        public uint SceneId;
        public uint DueMs;
    }

    [Flags]
    public enum BattleAudioCue : uint
    {
        None = 0,
        BombPlace = 1u << 0,
        BombExplode = 1u << 1,
        Pickup = 1u << 2,
        Trapped = 1u << 3,
        Rescued = 1u << 4,
        Eliminated = 1u << 5,
        WoodBreak = 1u << 6,
        WoodPush = 1u << 7,
        BombKick = 1u << 8,
        BunDelivery = 1u << 9,
        Damage = 1u << 10,
        Respawn = 1u << 11,
        Wave = 1u << 12
    }

    public struct NativeTransformationDef
    {
        public uint SceneId;
        public ushort AvatarRoleId;
        public string DisplayName;
        public uint DurationMs;
        public bool TraverseStaticTerrain;
        public bool CanCollectItems;
        public bool RecoverOnlyOnOpenCell;
        public bool ReverseDirection;
        public bool CanKickBomb;
        public bool CanPushBreakable;
        public byte SpeedRate;
        public byte HorizontalSpeedRate;
        public byte VerticalSpeedRate;
        public byte BombCapacity;
        public byte GrantedActionId;
        public byte GrantedActionCount;
    }

    public sealed class BattleFieldObject
    {
        public uint Id;
        public byte ActionId; // 41=Trap, 42=Banana(ForcedSlide), 43=Glue(Slow)
        public ushort OwnerId;
        public GridCell Cell;
        public HashSet<ushort> PassableBy = new HashSet<ushort>();
    }

    public sealed class BattleProjectile
    {
        public uint Id;
        public byte ActionId; // 44=Dart, 46=Axe
        public ushort OwnerId;
        public uint TargetBombId;
        public GridCell StartCell;
        public GridCell TargetCell;
        public uint CreatedAtMs;
        public uint ResolveAtMs;
    }

    public struct RoleCombatProfile
    {
        public byte BombCapacity, MaxBombCapacity;
        public byte BombPower, MaxBombPower;
        public byte SpeedRate, MaxSpeedRate;

        public RoleCombatProfile(byte cap, byte maxCap, byte pow, byte maxPow, byte spd, byte maxSpd)
        {
            BombCapacity = cap; MaxBombCapacity = maxCap;
            BombPower = pow; MaxBombPower = maxPow;
            SpeedRate = spd; MaxSpeedRate = maxSpd;
        }
    }

    public sealed class BattleActor
    {
        public ushort PlayerId;
        public byte RoleId;
        public byte TeamId;
        public bool IsLocal;
        public int PosX; // Pixel space: cell (r,c) center is (c*40 + 20, r*40 + 20)
        public int PosY;
        public uint MoveRemainder;
        public BattleDirection Facing = BattleDirection.Down;
        public bool Moving;
        public ActorLifeState State = ActorLifeState.Active;
        public uint TrappedElapsedMs;
        public uint OxygenMs = Rule1BattleSimulation.InitialOxygenMs;
        public byte BombCapacity, MaxBombCapacity;
        public byte BombPower, MaxBombPower;
        public byte SpeedRate, MaxSpeedRate;
        public ushort MoveSequence;
        public int KillCount;
        public int RescueCount;
        public int NeedleCount;           // Action 63 (Pickup 24)
        public int TrapCount;             // Action 41 (Pickup 21)
        public int BananaCount;           // Action 42 (Pickup 23)
        public int GlueCount;             // Action 43 (Pickup 25 x3)
        public int DartCount;             // Action 44 (Pickup 27 x2)
        public int AxeCount;              // Action 46 (Transformation 115 x9)
        public int RemoteDetonatorCount;  // Action 64 (Pickup 28)
        public int ShieldCount;           // Optional prepared prop / shield charge
        public bool CanKickBomb;
        public uint ShieldActiveUntilMs;
        public uint ActiveEmotionId;
        public uint EmotionExpireAtMs;

        // Movement status (Banana ForcedSlide / Glue Slow / Scene 47 Fast)
        public MovementStatusKind MovementStatus;
        public uint MovementStatusExpiresAtMs;
        public BattleDirection ForcedSlideDirection = BattleDirection.None;

        // Transformation / Avatar state (30s native duration + 3s post-transform protection)
        public uint TransformationSceneId;
        public ushort AvatarRoleId;
        public uint TransformationExpiresAtMs;
        public uint HiddenPickupReachExpiresAtMs;
        public uint SceneFourEffectExpiresAtMs;

        // Match accumulators & passive cosmetic mask
        public uint MatchSugar;
        public uint TreasureScore;
        public PassiveFunctionEffectMask PassiveEffects;
        public int[] BasicPickupDelta = new int[3]; // [0]=Cap(1), [1]=Pow(2), [2]=Spd(3) for death drops

        // Rule-specific lifecycle (TimedRespawn & NativeDurability Rules 7/8)
        public GridCell SpawnCell;
        public uint RespawnAtMs;
        public byte NativeHitPoints;
        public byte MaxNativeHitPoints;
        public uint ActivePreparedPropId;

        // Remote interpolation target (kept for API compatibility; native path playback drives PosX/PosY)
        public int TargetPosX;
        public int TargetPosY;
        public bool HasRemoteTarget;

        // Native bubble pass state (actor +0x350, FUN_005cc7e4 / FUN_005d335c / FUN_005d33ab)
        public bool NativePassCollisionValid;
        public GridCell NativePassCollisionCell;
        public uint NativePassCollisionStartedAt;
        public uint NativePassCollisionLastAt;
        public bool NativePassActive;
        public uint NativePassStartedAt;
        public uint NativePassDurationMs;

        // Native 005ad322 previous coordinate: DiffGrid handlers (pickup/contact) fire only across a cell boundary.
        public int PreviousPosX;
        public int PreviousPosY;
        public bool CrossedCellThisStep => PreviousPosX / Rule1BattleSimulation.CellSizePixels != PosX / Rule1BattleSimulation.CellSizePixels ||
                                           PreviousPosY / Rule1BattleSimulation.CellSizePixels != PosY / Rule1BattleSimulation.CellSizePixels;

        // Receiver-side PLAYER_MOVE path playback and render-only correction blending (remote actors)
        public NativeRemoteMotion RemoteMotion;
        public float VisualOffsetX;
        public float VisualOffsetY;

        public bool IsInvulnerable(uint nowMs) => nowMs < ShieldActiveUntilMs;
        public bool IsTransformed => TransformationSceneId != 0;

        public int GetHeldActionCount(uint actionId)
        {
            switch (actionId)
            {
                case 41: return TrapCount;
                case 42: return BananaCount;
                case 43: return GlueCount;
                case 44: return DartCount;
                case 46: return AxeCount;
                case 63: return NeedleCount;
                case 64: return RemoteDetonatorCount;
                default: return 0;
            }
        }

        public void GrantHeldAction(uint actionId, int count)
        {
            if (count <= 0) return;
            switch (actionId)
            {
                case 41: TrapCount = Math.Min(9, TrapCount + count); break;
                case 42: BananaCount = Math.Min(9, BananaCount + count); break;
                case 43: GlueCount = Math.Min(9, GlueCount + count); break;
                case 44: DartCount = Math.Min(9, DartCount + count); break;
                case 46: AxeCount = Math.Min(9, AxeCount + count); break;
                case 63: NeedleCount = Math.Min(9, NeedleCount + count); break;
                case 64: RemoteDetonatorCount = Math.Min(9, RemoteDetonatorCount + count); break;
            }
        }

        public bool ConsumeHeldAction(uint actionId)
        {
            if (GetHeldActionCount(actionId) <= 0) return false;
            switch (actionId)
            {
                case 41: TrapCount--; return true;
                case 42: BananaCount--; return true;
                case 43: GlueCount--; return true;
                case 44: DartCount--; return true;
                case 46: AxeCount--; return true;
                case 63: NeedleCount--; return true;
                case 64: RemoteDetonatorCount--; return true;
                default: return false;
            }
        }

        public GridCell CurrentCell => new GridCell(
            Math.Max(0, PosY / Rule1BattleSimulation.CellSizePixels),
            Math.Max(0, PosX / Rule1BattleSimulation.CellSizePixels));
    }

    public sealed class ActiveBomb
    {
        public uint BombId;
        public ushort OwnerId;
        public GridCell Cell;
        public byte Power; // arm reach in cells (PLAYER_USE_BOMB wire value is reach + 1)
        public uint PlacedAtMs;
        public uint ExplodeAtMs;
        // Native state 3 (kick flight): the fuse keeps counting but FUN_005df7d0 detonates only after landing.
        public uint FlightUntilMs;
        public bool RemoteOwned;

        public uint EffectiveExplodeAtMs => FlightUntilMs > ExplodeAtMs ? FlightUntilMs : ExplodeAtMs;
    }

    public sealed class ActiveFlame
    {
        public GridCell Cell;
        public ushort OwnerId;
        public uint ExpireAtMs;
        // The native 0x0FA5 hit path runs once at the explosion instant; the remaining
        // 500 ms is flame-object lifetime, not a repeating damage pulse (server actor_state.go:89).
        public bool Impacting = true;
    }

    public sealed class FieldPickup
    {
        public uint SceneId;
        public GridCell Cell;
        public bool Hidden;
        public bool Consumed;
    }

    public sealed class BattleBossEntity
    {
        public ushort BossId;
        public ushort ReportDeathId; // Exact NPC type ID required by server adventure_death_dispatch.go (g.BossId for PVE, BossId for Competitive)
        public byte RoleId;
        public byte TeamId;
        public uint Label;
        public bool IsPve;
        public int PosX;
        public int PosY;
        public int Hp;
        public int MaxHp;
        public byte Power = 3;
        public bool Alive = true;
        public uint LastDamagedMs;
        public uint NextSkillAtMs;
        public int SkillCursor;
        public string SpeechText = string.Empty;
        public uint SpeechExpireMs;
        public List<uint> DropItemIds = new List<uint>();
        public List<uint> Skills = new List<uint>();

        public GridCell CurrentCell => new GridCell(
            Math.Max(0, PosY / Rule1BattleSimulation.CellSizePixels),
            Math.Max(0, PosX / Rule1BattleSimulation.CellSizePixels));
    }

    /// <summary>
    /// Exact client+0x522F0 3-step LCG from server/internal/game/battleengine/pickup_placement.go.
    /// </summary>
    public struct NativeMapRng
    {
        private uint _state;
        public NativeMapRng(uint seed) { _state = seed; }

        public uint Next()
        {
            unchecked
            {
                uint first = _state * 0x41C64E6Du + 0x3039u;
                uint second = first * 0x41C64E6Du + 0x3039u;
                uint third = second * 0x41C64E6Du + 0x3039u;
                _state = third;
                return ((((first >> 16) % 0x800u) << 10) ^ ((second >> 16) % 0x400u)) << 10 ^ ((third >> 16) % 0x400u);
            }
        }
    }

    /// <summary>
    /// Pure C# Rule-1 battle simulation aligned with server/internal/game/battleengine.
    /// Produces and consumes exact QQTang wire protocol battle events.
    /// </summary>
    public sealed partial class Rule1BattleSimulation
    {
        public const int CellSizePixels = 40;
        public const int ActorHalfSizePixels = 19;
        public const int CornerSlideTolerancePixels = 6;
        public const uint RoundStartClockMs = 3000;
        public const uint BombFuseMs = 3000;
        public const uint FlameDurationMs = 500;
        public const uint InitialOxygenMs = 6000;
        public const uint MovementStatusDurationMs = 10_000;
        public const uint TransformationDurationMs = 30_000;
        public const uint PostTransformProtectionMs = 3_000;
        public const uint ActionProjectileFlightMs = 1_000;

        public static bool TryGetTransformation(uint sceneId, out NativeTransformationDef def)
        {
            def = new NativeTransformationDef { SceneId = sceneId, DurationMs = TransformationDurationMs, CanCollectItems = true };
            switch (sceneId)
            {
                case 101: def.AvatarRoleId = 43; def.DisplayName = "变身·糖果精灵"; return true;
                case 104: def.AvatarRoleId = 41; def.DisplayName = "变身·穿墙飞鸭"; def.TraverseStaticTerrain = true; def.CanCollectItems = false; def.RecoverOnlyOnOpenCell = true; return true;
                case 107: def.AvatarRoleId = 45; def.DisplayName = "变身·疾风幽灵"; def.SpeedRate = 8; return true;
                case 108: def.AvatarRoleId = 46; def.DisplayName = "变身·糖泡大王"; def.BombCapacity = 8; return true;
                case 109: def.AvatarRoleId = 44; def.DisplayName = "变身·神力熊猫"; def.CanKickBomb = true; def.CanPushBreakable = true; return true;
                case 110: def.AvatarRoleId = 42; def.DisplayName = "变身·反向恶魔"; def.SpeedRate = 8; def.BombCapacity = 8; def.ReverseDirection = true; return true;
                case 114: def.AvatarRoleId = 54; def.DisplayName = "变身·横行螃蟹"; def.HorizontalSpeedRate = 5; def.VerticalSpeedRate = 2; return true;
                case 115: def.AvatarRoleId = 55; def.DisplayName = "变身·斧头帮"; def.GrantedActionId = 46; def.GrantedActionCount = 9; return true;
                default: return false;
            }
        }

        public static readonly ushort[] SpeedPixelsPerSecondByRate =
            { 0, 40, 72, 140, 160, 180, 204, 232, 268, 320, 520 };

        private static readonly Dictionary<byte, RoleCombatProfile> CombatProfiles = new Dictionary<byte, RoleCombatProfile>
        {
            [1] = new RoleCombatProfile(2, 6, 2, 8, 4, 7),
            [2] = new RoleCombatProfile(2, 6, 3, 9, 4, 6),
            [3] = new RoleCombatProfile(1, 5, 2, 9, 5, 7),
            [4] = new RoleCombatProfile(1, 7, 3, 9, 4, 7),
            [5] = new RoleCombatProfile(2, 7, 3, 8, 3, 7),
            [6] = new RoleCombatProfile(1, 6, 2, 7, 5, 8),
            [7] = new RoleCombatProfile(1, 8, 3, 9, 3, 8),
            [8] = new RoleCombatProfile(1, 7, 2, 6, 5, 8),
            [9] = new RoleCombatProfile(2, 6, 3, 7, 5, 8),
            [10] = new RoleCombatProfile(3, 8, 4, 9, 5, 8),
            [11] = new RoleCombatProfile(3, 8, 4, 9, 5, 8),
            [13] = new RoleCombatProfile(2, 8, 3, 7, 4, 6),
            [14] = new RoleCombatProfile(1, 7, 2, 6, 5, 8),
            [15] = new RoleCombatProfile(2, 7, 3, 9, 4, 8),
            [16] = new RoleCombatProfile(1, 8, 3, 9, 4, 8),
            [18] = new RoleCombatProfile(1, 6, 1, 6, 5, 8),
            [19] = new RoleCombatProfile(2, 8, 1, 6, 4, 7),
            [20] = new RoleCombatProfile(2, 6, 1, 5, 4, 6),
            [21] = new RoleCombatProfile(2, 8, 1, 5, 3, 6),
            [22] = new RoleCombatProfile(2, 6, 3, 7, 5, 8)
        };

        public uint GameId { get; private set; }
        public uint NativeRule { get; private set; } = 1;
        public BattleLifecycleKind Lifecycle { get; private set; } = BattleLifecycleKind.PermanentElimination;
        public ushort LocalPlayerId { get; private set; }
        public ushort ArbitratorPlayerId { get; private set; }
        public uint ElapsedMs { get; private set; }
        public uint RoundDurationMs { get; private set; }
        public bool IsFinished { get; private set; }
        public LoadedMapData Map { get; private set; }

        public List<BattleActor> Actors { get; } = new List<BattleActor>();
        public List<ActiveBomb> Bombs { get; } = new List<ActiveBomb>();
        public List<ActiveFlame> Flames { get; } = new List<ActiveFlame>();
        public List<FieldPickup> Pickups { get; } = new List<FieldPickup>();
        public List<ScheduledPickup> ScheduledPickups { get; } = new List<ScheduledPickup>();
        public List<BattleFieldObject> FieldObjects { get; } = new List<BattleFieldObject>();
        public List<BattleProjectile> Projectiles { get; } = new List<BattleProjectile>();
        public List<BattleBossEntity> Bosses { get; } = new List<BattleBossEntity>();
        public ushort BunCarrierPlayerId { get; private set; }
        public byte BunTeamId { get; private set; }
        public GridCell OfflineBunCell { get; private set; }
        public Dictionary<byte, int> TeamBunScores { get; } = new Dictionary<byte, int>();
        public Dictionary<byte, int> TankBaseHpByTeam { get; } = new Dictionary<byte, int>();
        public Dictionary<byte, int> SculptureProgressByTeam { get; } = new Dictionary<byte, int>();
        public bool IsOfflineSoloMode { get; set; }
        public OfflinePracticeMode OfflineMode { get; set; } = OfflinePracticeMode.Classic;
        public GameOverData OfflineSettlement { get; private set; }
        public BattleAudioCue StepAudioCues { get; private set; }
        public bool AllBossesDefeated => Bosses.Count > 0 && Bosses.TrueForAll(b => !b.Alive);
        public bool AdventureDoorwayActive { get; private set; }
        public GridCell AdventureDoorwayCell { get; private set; }
        public bool AdventureDoorwayTriggered { get; private set; }

        // Outgoing wire events produced during Step()
        public List<(uint schemaId, byte[] body)> OutgoingPeerEvents { get; } = new List<(uint, byte[])>();
        public List<(ushort schemaId, byte[] body)> OutgoingTcpEvents { get; } = new List<(ushort, byte[])>();

        private uint _nextBombId = 1;
        private uint _nextFieldObjectId = 1;
        private uint _nextProjectileId = 1;
        private uint _offlineBossSkillNextMs = 7000;
        private uint _offlineMachineWaveNextMs = 6000;
        private uint _lastOnlineBaseDamageMs;
        private bool _arbitratorGameOverSent;
        private ulong _deathDropRng = 0x9E3779B97F4A7C15UL;
        private ushort _pushSequence = 1;
        private LocalMoveProducerState _moveProducer;
        private readonly HashSet<(ushort owner, uint placedAt, byte r, byte c)> _seenRemoteBombs = new HashSet<(ushort, uint, byte, byte)>();
        private readonly Dictionary<ushort, float> _peerClockLeadMs = new Dictionary<ushort, float>();
        private readonly List<PlayerMoveEntryData> _moveEntryScratch = new List<PlayerMoveEntryData>(1);

        /// <summary>
        /// Native PLAYER_USE_BOMB "BombID" field is the bubble appearance code, not a running id.
        /// 0xF20C7FFF is the ordinary bubble used by original 5.2 traces (server competitiveAIDefaultBombAppearance).
        /// </summary>
        public uint LocalBombAppearanceId { get; set; } = 0xF20C7FFFu;

        /// <summary>
        /// A non-arbitrator never commits a bubble explosion itself (0x0FA4 is the elected arbitrator's notification).
        /// If that notification is lost, the bubble is detonated locally this long after its native fuse elapsed,
        /// without emitting any wire event, so the scene cannot keep a stuck bubble.
        /// </summary>
        public const uint RemoteExplosionFallbackGraceMs = 1000;

        /// <summary>FUN_005f3695 PLAYER_MOVE producer state (server competitiveAIMovementSampleWithIntent).</summary>
        private struct LocalMoveProducerState
        {
            public bool Initialized;
            public bool Moving;
            public BattleDirection Direction;
            public byte Speed;
            public ushort Sequence;
            public NativeMovementProjection Path;
            public uint LastSentAt;
            public int LastSentX, LastSentY;
        }

        /// <summary>Local actor snapshot at the start of a fixed step (the native input frame origin).</summary>
        private struct LocalStepOrigin
        {
            public bool Valid;
            public uint TimeMs;
            public ActorLifeState State;
            public MovementStatusKind Status;
            public uint TransformationSceneId;
            public int X, Y;
            public NativeMovementProjection Path;
            public byte Speed;
        }

        /// <summary>
        /// Smoothed estimate of how far a peer's battle clock leads ours (PLAYER_MOVE TimeStamp minus our clock at
        /// receipt; includes one-way latency). Read-only telemetry for HUD / diagnostics.
        /// </summary>
        public bool TryGetPeerClockLeadMs(ushort playerId, out float leadMs) => _peerClockLeadMs.TryGetValue(playerId, out leadMs);
        private readonly HashSet<(ushort schema, ushort playerId, uint time)> _seenBunActions = new HashSet<(ushort, ushort, uint)>();
        private readonly Dictionary<uint, ushort> _uinToPlayerId = new Dictionary<uint, ushort>();

        public void RegisterParticipantUin(uint uin, ushort playerId)
        {
            if (uin != 0 && playerId != 0) _uinToPlayerId[uin] = playerId;
        }

        public bool TryUseWorldItem(uint itemId)
        {
            BattleActor local = LocalActor;
            if (local == null || IsFinished || ElapsedMs < RoundStartClockMs) return false;

            if (itemId == 63) // Needle self-rescue while trapped
            {
                if (local.State != ActorLifeState.Trapped || !local.ConsumeHeldAction(63)) return false;
                local.State = ActorLifeState.Active;
                local.TrappedElapsedMs = 0;
                local.ShieldActiveUntilMs = ElapsedMs + 800;
                StepAudioCues |= BattleAudioCue.Rescued;
            }
            else if (itemId == 64) // Remote detonate own active bombs
            {
                if (local.State != ActorLifeState.Active || !local.ConsumeHeldAction(64)) return false;
                foreach (var b in Bombs)
                    if (b.OwnerId == local.PlayerId && b.ExplodeAtMs > ElapsedMs)
                        b.ExplodeAtMs = ElapsedMs;
            }
            else if (itemId == 41 || itemId == 42 || itemId == 43) // Ground Field Object: 41=Trap, 42=Banana, 43=Glue
            {
                if (local.State != ActorLifeState.Active) return false;
                GridCell cell = local.CurrentCell;
                if (!Map.InBounds(cell.Row, cell.Col)) return false;
                var tile = Map.GetCell(cell.Row, cell.Col);
                if (tile.Collision != CellCollision.Open || tile.MapElementOccupied) return false;
                if (!local.ConsumeHeldAction(itemId)) return false;
                PlaceFieldObject((byte)itemId, local.PlayerId, cell);
            }
            else if (itemId == 44 || itemId == 46) // Dart (44) / Axe (46) remote bomb-detonation projectile
            {
                if (local.State != ActorLifeState.Active) return false;
                if (!TryFindProjectileTarget(local, out GridCell targetCell, out uint targetBombId)) return false;
                if (!local.ConsumeHeldAction(itemId)) return false;
                Projectiles.Add(new BattleProjectile
                {
                    Id = _nextProjectileId++,
                    ActionId = (byte)itemId,
                    OwnerId = local.PlayerId,
                    TargetBombId = targetBombId,
                    StartCell = local.CurrentCell,
                    TargetCell = targetCell,
                    CreatedAtMs = ElapsedMs,
                    ResolveAtMs = ElapsedMs + ActionProjectileFlightMs
                });
                StepAudioCues |= BattleAudioCue.Wave;
            }
            else
            {
                return false;
            }

            var ev = new WorldUseItemEventData
            {
                PlayerId = local.PlayerId,
                ClientTime = ElapsedMs,
                ItemId = itemId,
                PosX = (ushort)Math.Max(0, local.PosX),
                PosY = (ushort)Math.Max(0, local.PosY)
            };
            byte[] body = ev.Marshal();
            OutgoingPeerEvents.Add((ExtendedGameEventSchemas.RequestUseItem, body));
            OutgoingTcpEvents.Add((ExtendedGameEventSchemas.RequestUseItem, body));
            return true;
        }

        private void PlaceFieldObject(byte actionId, ushort ownerId, GridCell cell)
        {
            FieldObjects.RemoveAll(f => f.Cell.Equals(cell));
            var obj = new BattleFieldObject
            {
                Id = _nextFieldObjectId++,
                ActionId = actionId,
                OwnerId = ownerId,
                Cell = cell
            };
            foreach (var a in Actors)
                if (a.State != ActorLifeState.Dead && a.CurrentCell.Equals(cell))
                    obj.PassableBy.Add(a.PlayerId);
            FieldObjects.Add(obj);
        }

        private bool TryFindProjectileTarget(BattleActor actor, out GridCell lastCell, out uint targetBombId)
        {
            lastCell = actor.CurrentCell;
            targetBombId = 0;
            BattleDirection dir = actor.Facing == BattleDirection.None ? BattleDirection.Down : actor.Facing;
            var (dr, dc) = DirectionDelta(dir);
            if (dr == 0 && dc == 0) return false;
            int maxDist = Math.Max(Map.Width, Map.Height);
            bool reachable = false;
            GridCell cur = actor.CurrentCell;
            for (int step = 1; step < maxDist; step++)
            {
                cur = new GridCell(cur.Row + dr, cur.Col + dc);
                if (!Map.InBounds(cur.Row, cur.Col)) break;
                var tile = Map.GetCell(cur.Row, cur.Col);
                if (!tile.FlamePassable && tile.Collision != CellCollision.Open) break;
                lastCell = cur;
                reachable = true;
                var bomb = Bombs.Find(b => b.Cell.Equals(cur));
                if (bomb != null)
                {
                    targetBombId = bomb.BombId;
                    return true;
                }
            }
            return reachable;
        }

        public void TriggerLocalEmotion(uint localUin, uint emotionId)
        {
            BattleActor local = LocalActor;
            if (local == null || emotionId == 0) return;
            local.ActiveEmotionId = emotionId;
            local.EmotionExpireAtMs = ElapsedMs + 3000;
            if (localUin != 0)
            {
                var ev = new UseEmotionEventData { Uin = localUin, Time = ElapsedMs, EmotionId = emotionId };
                OutgoingTcpEvents.Add((ExtendedGameEventSchemas.NotifyUseEmotion, ev.Marshal()));
            }
        }

        /// <summary>Native bomb move animation duration (state 3); the bubble cannot detonate before landing.</summary>
        public const uint BombFlightMs = 400;

        public bool TryKickAdjacentBomb(BattleDirection dir)
        {
            BattleActor local = LocalActor;
            bool canKick = local != null && (local.CanKickBomb || (TryGetTransformation(local.TransformationSceneId, out var td) && td.CanKickBomb));
            if (local == null || local.State != ActorLifeState.Active || !canKick || dir == BattleDirection.None)
                return false;
            var (dr, dc) = DirectionDelta(dir);
            GridCell from = new GridCell(local.CurrentCell.Row + dr, local.CurrentCell.Col + dc);
            return TryKickBombAtCell(local, from, dir);
        }

        /// <summary>
        /// movement.go kickBombDestination: probe from eight cells beyond the bubble back toward it and choose the
        /// farthest cell without a static map element. Dynamic actors and bombs do not participate.
        /// </summary>
        private bool TryNativeKickDestination(GridCell source, BattleDirection dir, out GridCell target)
        {
            var (dr, dc) = DirectionDelta(dir);
            target = source;
            if (dr == 0 && dc == 0) return false;
            for (int distance = 8; distance >= 1; distance--)
            {
                var candidate = new GridCell(source.Row + dr * distance, source.Col + dc * distance);
                if (!Map.InBounds(candidate.Row, candidate.Col)) continue;
                var tile = Map.Cells[candidate.Row * Map.Width + candidate.Col];
                if (tile.Collision == CellCollision.Open && !tile.MapElementOccupied && !tile.IsRetiring)
                {
                    target = candidate;
                    return true;
                }
            }
            return false;
        }

        private bool TryKickBombAtCell(BattleActor local, GridCell from, BattleDirection dir)
        {
            ActiveBomb bomb = null;
            for (int i = 0; i < Bombs.Count; i++)
            {
                if (Bombs[i].Cell.Equals(from)) { bomb = Bombs[i]; break; }
            }
            if (bomb == null || !TryNativeKickDestination(from, dir, out GridCell to)) return false;

            bomb.Cell = to;
            bomb.FlightUntilMs = ElapsedMs + BombFlightMs;
            StepAudioCues |= BattleAudioCue.BombKick;
            if (!local.IsLocal) return true;
            if (NativeRule == 2) // KickBomb native rule speaks PlayerThrowBomb (0x1159)
            {
                var kick = new KickBombActionData
                {
                    FromRow = (byte)from.Row,
                    FromCol = (byte)from.Col,
                    DestRow = (byte)to.Row,
                    DestCol = (byte)to.Col,
                    BombProp = 0,
                    Direction = ToNativeDirectionCode(dir),
                    Power = bomb.Power,
                    Time = ElapsedMs,
                    PlayerId = local.PlayerId,
                    BombPower = bomb.Power
                };
                byte[] kickBody = kick.Marshal();
                OutgoingPeerEvents.Add((ModeEventSchemas.PlayerThrowBomb, kickBody));
                OutgoingTcpEvents.Add((ModeEventSchemas.PlayerThrowBomb, kickBody));
                return true;
            }
            var msg = new MoveBombEventData
            {
                PlayerId = local.PlayerId,
                ClientTime = (ushort)(ElapsedMs & 0xFFFF),
                FromRow = (ushort)from.Row,
                FromCol = (ushort)from.Col,
                ToRow = (ushort)to.Row,
                ToCol = (ushort)to.Col,
                Direction = ToNativeDirectionCode(dir),
                BombPlayerId = bomb.OwnerId,
                BombTime = bomb.PlacedAtMs,
                BombPower = bomb.Power
            };
            byte[] body = msg.Marshal();
            OutgoingPeerEvents.Add((ExtendedGameEventSchemas.RequestMoveBomb, body));
            OutgoingTcpEvents.Add((ExtendedGameEventSchemas.RequestMoveBomb, body));
            return true;
        }

        /// <summary>
        /// Contextual special skill for native competitive rules (F key):
        ///   Rule 7 (Machine) -> RequestLaunchMachine (0x10EF)
        ///   Rule 4 (Wrestle) -> RequestWrestle (0x115C)
        ///   Rule 8 (Box)     -> RequestPushMapElement (0x115E) / RequestDestroyBox (0x1163)
        ///   Other            -> RequestPreparedUseProp (0x1174) when preparedPropItemId != 0
        /// </summary>
        public bool TryTriggerModeSkill(uint preparedPropItemId = 0)
        {
            BattleActor local = LocalActor;
            if (local == null || IsFinished || ElapsedMs < RoundStartClockMs) return false;
            if (local.State != ActorLifeState.Active && preparedPropItemId == 0) return false;

            if (NativeRule == 7) // Machine World launch
            {
                var launch = new MachineLaunchEventData
                {
                    FirstTeam = local.TeamId,
                    RoleId = local.RoleId > 0 ? local.RoleId : (byte)1,
                    PlayerId = local.PlayerId,
                    Time = ElapsedMs
                };
                byte[] body = launch.Marshal();
                OutgoingPeerEvents.Add((ModeEventSchemas.RequestLaunchMachine, body));
                OutgoingTcpEvents.Add((ModeEventSchemas.RequestLaunchMachine, body));
                StepAudioCues |= BattleAudioCue.Wave;
                return true;
            }
            if (NativeRule == 4) // Wrestle skill burst
            {
                var wr = new WrestleActionEventData
                {
                    SkillType = 1,
                    FirstTeam = local.TeamId,
                    PlayerPos = (byte)((local.CurrentCell.Row << 4) | (local.CurrentCell.Col & 0x0F)),
                    PlayerId = local.PlayerId,
                    Time = ElapsedMs
                };
                byte[] body = wr.Marshal();
                OutgoingPeerEvents.Add((ModeEventSchemas.RequestWrestle, body));
                OutgoingTcpEvents.Add((ModeEventSchemas.RequestWrestle, body));
                local.MovementStatus = MovementStatusKind.Fast;
                local.MovementStatusExpiresAtMs = ElapsedMs + 2000;
                StepAudioCues |= BattleAudioCue.Wave;
                return true;
            }
            if (NativeRule == 8) // Box-Push: push or destroy adjacent box
            {
                BattleDirection dir = local.Facing == BattleDirection.None ? BattleDirection.Down : local.Facing;
                var (dr, dc) = DirectionDelta(dir);
                GridCell front = new GridCell(local.CurrentCell.Row + dr, local.CurrentCell.Col + dc);
                if (Map.InBounds(front.Row, front.Col) && Map.GetCell(front.Row, front.Col).Collision == CellCollision.Breakable)
                {
                    var tile = Map.GetCell(front.Row, front.Col);
                    byte[] el = new byte[8];
                    el[0] = (byte)front.Row;
                    el[1] = (byte)front.Col;
                    uint eid = tile.MapElementId != 0 ? tile.MapElementId : 1u;
                    el[4] = (byte)(eid >> 24); el[5] = (byte)(eid >> 16); el[6] = (byte)(eid >> 8); el[7] = (byte)eid;
                    GridCell dst = new GridCell(front.Row + dr, front.Col + dc);
                    if (Map.InBounds(dst.Row, dst.Col) && Map.GetCell(dst.Row, dst.Col).Collision == CellCollision.Open && !HasBombAt(dst))
                    {
                        ApplyMapElementSlide(front, dst);
                        var req = new PushMapElementRequestData
                        {
                            PlayerId = local.PlayerId, Direction = ToNativeDirectionCode(dir), Power = local.BombPower, Time = ElapsedMs, Element = el
                        };
                        byte[] body = req.Marshal();
                        OutgoingPeerEvents.Add((ModeEventSchemas.RequestPushMapElement, body));
                        OutgoingTcpEvents.Add((ModeEventSchemas.RequestPushMapElement, body));
                        StepAudioCues |= BattleAudioCue.WoodPush;
                        return true;
                    }
                    var destroy = new DestroyBoxRequestData
                    {
                        PlayerId = local.PlayerId, Time = ElapsedMs,
                        PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY), Element = el
                    };
                    byte[] dBody = destroy.Marshal();
                    OutgoingPeerEvents.Add((ModeEventSchemas.RequestDestroyBox, dBody));
                    OutgoingTcpEvents.Add((ModeEventSchemas.RequestDestroyBox, dBody));
                    StepAudioCues |= BattleAudioCue.WoodBreak;
                    return true;
                }
            }
            if (preparedPropItemId > 0)
            {
                local.ActivePreparedPropId = preparedPropItemId;
                var prep = new PreparedUsePropEventData
                {
                    PlayerId = local.PlayerId, ItemId = preparedPropItemId,
                    PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY)
                };
                byte[] body = prep.Marshal();
                OutgoingPeerEvents.Add((ModeEventSchemas.RequestPreparedUseProp, body));
                OutgoingTcpEvents.Add((ModeEventSchemas.RequestPreparedUseProp, body));
                StepAudioCues |= BattleAudioCue.Pickup;
                return true;
            }
            return false;
        }

        public bool TryCancelPreparedProp()
        {
            BattleActor local = LocalActor;
            if (local == null || local.ActivePreparedPropId == 0) return false;
            uint propId = local.ActivePreparedPropId;
            local.ActivePreparedPropId = 0;
            var cancel = new CancelUsePropEventData { PlayerId = local.PlayerId, PropId = propId, Time = ElapsedMs };
            byte[] body = cancel.Marshal();
            OutgoingPeerEvents.Add((ModeEventSchemas.RequestCancelUseProp, body));
            OutgoingTcpEvents.Add((ModeEventSchemas.RequestCancelUseProp, body));
            return true;
        }

        /// <summary>
        /// Immediate push of the element adjacent to the local actor (explicit API / tests). Ordinary movement
        /// reaches the same push only after the native 22 px contact counter charges (ChargeMapElementPush).
        /// </summary>
        public bool TryPushAdjacentMapElement(BattleDirection dir)
        {
            BattleActor local = LocalActor;
            if (local == null || local.State != ActorLifeState.Active || dir == BattleDirection.None) return false;
            var (dr, dc) = DirectionDelta(dir);
            GridCell src = new GridCell(local.CurrentCell.Row + dr, local.CurrentCell.Col + dc);
            bool panda = TryGetTransformation(local.TransformationSceneId, out var td) && td.CanPushBreakable;
            if (!IsPushableMapElement(src, panda) || !CanRequestMapElementPush(src, dir, panda)) return false;
            return TryPushMapElementFrom(local, src, dir, panda);
        }

        /// <summary>Relocates one pushed element (movement.go relocateMapElement) and emits the native request.</summary>
        private bool TryPushMapElementFrom(BattleActor actor, GridCell src, BattleDirection dir, bool pandaPredicate)
        {
            var (dr, dc) = DirectionDelta(dir);
            GridCell dst = new GridCell(src.Row + dr, src.Col + dc);
            if (!Map.InBounds(src.Row, src.Col) || !Map.InBounds(dst.Row, dst.Col)) return false;
            var srcTile = Map.Cells[src.Row * Map.Width + src.Col];

            ApplyMapElementSlide(src, dst);
            StepAudioCues |= BattleAudioCue.WoodPush;
            if (actor == null || !actor.IsLocal) return true;
            var req = new MoveMapElementEventData
            {
                PlayerId = actor.PlayerId,
                ClientTime = ElapsedMs,
                ElementId = srcTile.MapElementId != 0 ? srcTile.MapElementId : 1u,
                Row = (ushort)src.Row,
                Col = (ushort)src.Col,
                Direction = ToNativeDirectionCode(dir),
                Sequence = _pushSequence++
            };
            byte[] body = req.MarshalRequest();
            OutgoingPeerEvents.Add((ExtendedGameEventSchemas.RequestMoveMapElement, body));
            OutgoingTcpEvents.Add((ExtendedGameEventSchemas.RequestMoveMapElement, body));
            return true;
        }

        /// <summary>
        /// Moves the complete map-element tile one cell (movement.go relocateMapElement): the destination receives
        /// the element's gameplay state with a reset push counter, the source becomes plain open ground.
        /// Ground/overlay visuals stay with their cells.
        /// </summary>
        private void ApplyMapElementSlide(GridCell src, GridCell dst)
        {
            if (!Map.InBounds(src.Row, src.Col) || !Map.InBounds(dst.Row, dst.Col)) return;
            int si = src.Row * Map.Width + src.Col;
            int di = dst.Row * Map.Width + dst.Col;
            var s = Map.Cells[si];
            var d = s;
            d.VisualGroundElementId = Map.Cells[di].VisualGroundElementId;
            d.VisualOverlayElementId = Map.Cells[di].VisualOverlayElementId;
            d.PushCounter = 0;
            d.RetireAtMs = 0;
            d.ElementAnchorRow = dst.Row;
            d.ElementAnchorCol = dst.Col;
            s.ClearToOpenGround();
            Map.Cells[si] = s;
            Map.Cells[di] = d;
            // Visible pickups resting on the moved element travel with it (relocateMapElement).
            for (int i = 0; i < Pickups.Count; i++)
            {
                if (!Pickups[i].Consumed && Pickups[i].Cell.Equals(src))
                    Pickups[i].Cell = dst;
            }
        }

        public static RoleCombatProfile GetRoleProfile(byte roleId) =>
            CombatProfiles.TryGetValue(roleId, out var p) ? p : new RoleCombatProfile(2, 6, 2, 8, 4, 7);

        public static BattleLifecycleKind GetLifecycleForRule(uint nativeRule)
        {
            switch (nativeRule)
            {
                case 3:
                case 4:
                case 5:
                case 6:
                case 13:
                    return BattleLifecycleKind.TimedRespawn;
                case 7:
                case 8:
                    return BattleLifecycleKind.NativeDurability;
                default:
                    return BattleLifecycleKind.PermanentElimination;
            }
        }

        public static uint GetDefaultDurationMsForRule(uint nativeRule) =>
            (nativeRule == 4 || nativeRule == 5) ? 180_000u : 240_000u;

        public void Initialize(GameBeginData beginData, LoadedMapData sourceMap, ushort localPlayerId, bool usesFreeRule)
        {
            GameId = beginData.GameId;
            LocalPlayerId = localPlayerId;
            ArbitratorPlayerId = beginData.ArbitratorPlayerId;
            ElapsedMs = 0;
            IsFinished = false;
            Map = sourceMap.Clone();
            NativeRule = Map.NativeRule > 0 ? Map.NativeRule : 1u;
            Lifecycle = GetLifecycleForRule(NativeRule);
            RoundDurationMs = beginData.GameTimeMs > 0 ? beginData.GameTimeMs : GetDefaultDurationMsForRule(NativeRule);
            Actors.Clear();
            Bombs.Clear();
            Flames.Clear();
            Pickups.Clear();
            ScheduledPickups.Clear();
            FieldObjects.Clear();
            Projectiles.Clear();
            Bosses.Clear();
            BunCarrierPlayerId = 0;
            BunTeamId = 0;
            OfflineBunCell = new GridCell(Map.Height / 2, Map.Width / 2);
            TeamBunScores.Clear();
            TankBaseHpByTeam.Clear();
            SculptureProgressByTeam.Clear();
            OfflineSettlement = null;
            AdventureDoorwayActive = false;
            AdventureDoorwayTriggered = false;
            AdventureDoorwayCell = new GridCell(0, Math.Max(0, Map.Width / 2));
            StepAudioCues = BattleAudioCue.None;
            OutgoingPeerEvents.Clear();
            OutgoingTcpEvents.Clear();
            _seenRemoteBombs.Clear();
            _seenBunActions.Clear();
            _nextBombId = 1;
            _nextFieldObjectId = 1;
            _nextProjectileId = 1;
            _offlineBossSkillNextMs = 7000;
            _offlineMachineWaveNextMs = 6000;
            _lastOnlineBaseDamageMs = 0;
            _arbitratorGameOverSent = false;
            _deathDropRng = (ulong)beginData.SpawnSeed ^ 0x9E3779B97F4A7C15UL;
            _moveProducer = default;
            _peerClockLeadMs.Clear();

            GridCell[] spawns = ComputeNativeSpawns(beginData.SpawnSeed, usesFreeRule, Map.SpawnGroupA, Map.SpawnGroupB, beginData.Players);
            byte initDurability = Lifecycle == BattleLifecycleKind.NativeDurability ? (byte)4 : (byte)0;
            for (int i = 0; i < beginData.Players.Count; i++)
            {
                var p = beginData.Players[i];
                var profile = GetRoleProfile(p.RoleId);
                GridCell spawn = spawns[i];
                int px = spawn.Col * CellSizePixels + CellSizePixels / 2;
                int py = spawn.Row * CellSizePixels + CellSizePixels / 2;
                Actors.Add(new BattleActor
                {
                    PlayerId = p.PlayerId,
                    RoleId = p.RoleId,
                    TeamId = p.TeamId,
                    IsLocal = p.PlayerId == localPlayerId,
                    SpawnCell = spawn,
                    PosX = px,
                    PosY = py,
                    PreviousPosX = px,
                    PreviousPosY = py,
                    TargetPosX = px,
                    TargetPosY = py,
                    BombCapacity = profile.BombCapacity,
                    MaxBombCapacity = profile.MaxBombCapacity,
                    BombPower = profile.BombPower,
                    MaxBombPower = profile.MaxBombPower,
                    SpeedRate = profile.SpeedRate,
                    MaxSpeedRate = profile.MaxSpeedRate,
                    CanKickBomb = NativeRule == 2,
                    NativeHitPoints = initDurability,
                    MaxNativeHitPoints = initDurability
                });
            }

            // Place hidden wall pickups deterministically from ItemSeed + GAME_BEGIN.NewItems (or Items fallback)
            var dropSource = beginData.NewItems.Count > 0 ? beginData.NewItems : beginData.Items;
            PlaceHiddenPickups(beginData.ItemSeed, Map.HiddenItemCells, dropSource);

            // Schedule delayed supply drops (exact battleengine/scheduled_pickup.go: (rng.Next()%10 + 6) * 10000 ms)
            if (beginData.NewItems.Count > 0 && beginData.Items.Count > 0)
            {
                var schedRng = new NativeMapRng(beginData.ItemSeed);
                foreach (var item in beginData.Items)
                {
                    for (int n = 0; n < item.Quantity && ScheduledPickups.Count < 64; n++)
                    {
                        ScheduledPickups.Add(new ScheduledPickup
                        {
                            SceneId = item.ItemId,
                            DueMs = (schedRng.Next() % 10u + 6u) * 10_000u
                        });
                    }
                }
            }
        }

        public void ConfigureOfflineScenario(OfflinePracticeMode mode)
        {
            OfflineMode = mode;
            if (!IsOfflineSoloMode) return;
            if (mode == OfflinePracticeMode.BossRaid)
            {
                Bosses.Clear();
                int cr = Map.Height / 2, cc = Map.Width / 2;
                // Clear center 3x3 so Boss can patrol smoothly
                for (int r = Math.Max(1, cr - 1); r <= Math.Min(Map.Height - 2, cr + 1); r++)
                {
                    for (int c = Math.Max(1, cc - 1); c <= Math.Min(Map.Width - 2, cc + 1); c++)
                    {
                        int idx = r * Map.Width + c;
                        var cell = Map.Cells[idx];
                        cell.Collision = CellCollision.Open;
                        cell.FlamePassable = true;
                        cell.NativeGridAttrSet = false;
                        cell.MapElementOccupied = false;
                        cell.Durability = 0;
                        Map.Cells[idx] = cell;
                    }
                }
                Bosses.Add(new BattleBossEntity
                {
                    BossId = 30001, RoleId = 3, TeamId = 9, Label = 101, IsPve = true,
                    Hp = 2500, MaxHp = 2500, Alive = true,
                    PosX = cc * CellSizePixels + CellSizePixels / 2,
                    PosY = cr * CellSizePixels + CellSizePixels / 2,
                    SpeechText = "何方小道，敢闯灵葫妖阵！", SpeechExpireMs = 6500
                });
            }
            else if (mode == OfflinePracticeMode.BunCapture)
            {
                TeamBunScores[1] = 0;
                TeamBunScores[2] = 0;
                OfflineBunCell = new GridCell(Map.Height / 2, Map.Width / 2);
                int idx = OfflineBunCell.Row * Map.Width + OfflineBunCell.Col;
                var tile = Map.Cells[idx];
                tile.Collision = CellCollision.Open;
                tile.FlamePassable = true;
                tile.NativeGridAttrSet = false;
                tile.MapElementOccupied = false;
                tile.Durability = 0;
                Map.Cells[idx] = tile;
            }
            else if (mode == OfflinePracticeMode.SculptureDefense)
            {
                TankBaseHpByTeam[1] = 1000;
                TankBaseHpByTeam[2] = 1000;
                SculptureProgressByTeam[1] = 0;
                SculptureProgressByTeam[2] = 0;
            }
            else if (mode == OfflinePracticeMode.KickBomb)
            {
                NativeRule = 2;
                foreach (var a in Actors) a.CanKickBomb = true;
            }
            else if (mode == OfflinePracticeMode.MachineDodge)
            {
                NativeRule = 7;
                Lifecycle = BattleLifecycleKind.NativeDurability;
                foreach (var a in Actors) { a.NativeHitPoints = 4; a.MaxNativeHitPoints = 4; }
            }
            else if (mode == OfflinePracticeMode.BoxPush)
            {
                NativeRule = 8;
                Lifecycle = BattleLifecycleKind.NativeDurability;
                foreach (var a in Actors) { a.NativeHitPoints = 4; a.MaxNativeHitPoints = 4; }
                for (int i = 0; i < Map.Cells.Length; i++)
                {
                    if (Map.Cells[i].Collision == CellCollision.Breakable)
                    {
                        var tile = Map.Cells[i];
                        tile.Pushable = true;
                        Map.Cells[i] = tile;
                    }
                }
            }
        }

        public static GridCell[] ComputeNativeSpawns(
            uint spawnSeed,
            bool usesFreeRule,
            List<GridCell> groupA,
            List<GridCell> groupB,
            List<PlayerGameInfoData> players)
        {
            var result = new GridCell[players.Count];
            bool useTeams = !usesFreeRule && groupB.Count > 0 && players.Count % 2 == 0;
            if (useTeams)
            {
                byte teamA = players[0].TeamId;
                byte teamB = 0;
                int countA = 0, countB = 0;
                foreach (var p in players)
                {
                    if (p.TeamId == teamA) countA++;
                    else if (teamB == 0 || p.TeamId == teamB) { teamB = p.TeamId; countB++; }
                    else { useTeams = false; break; }
                }
                if (teamB == 0 || countA != countB || countA > groupA.Count || countB > groupB.Count)
                    useTeams = false;

                if (useTeams)
                {
                    var selA = SampleSpawnPool(spawnSeed, groupA, countA);
                    var selB = SampleSpawnPool(spawnSeed, groupB, countB);
                    int ia = 0, ib = 0;
                    for (int i = 0; i < players.Count; i++)
                        result[i] = players[i].TeamId == teamA ? selA[ia++] : selB[ib++];
                    return result;
                }
            }

            // Free / interleaved pool
            var interleaved = new List<GridCell>(groupA.Count + groupB.Count);
            int shared = Math.Min(groupA.Count, groupB.Count);
            for (int i = 0; i < shared; i++)
            {
                interleaved.Add(groupA[i]);
                interleaved.Add(groupB[i]);
            }
            for (int i = shared; i < groupA.Count; i++) interleaved.Add(groupA[i]);
            for (int i = shared; i < groupB.Count; i++) interleaved.Add(groupB[i]);

            for (int i = 0; i < players.Count; i++)
                result[i] = i < interleaved.Count ? interleaved[i] : new GridCell(0, i);
            return result;
        }

        private static List<GridCell> SampleSpawnPool(uint seed, List<GridCell> source, int count)
        {
            var pool = new List<GridCell>(source);
            var rng = new NativeMapRng(seed);
            var selected = new List<GridCell>(count);
            int remaining = pool.Count;
            while (selected.Count < count && remaining > 0)
            {
                int idx = (int)(rng.Next() % (uint)remaining);
                selected.Add(pool[idx]);
                remaining--;
                pool[idx] = pool[remaining];
            }
            return selected;
        }

        private void PlaceHiddenPickups(uint itemSeed, List<GridCell> candidates, List<GameItemTypeData> newItems)
        {
            if (candidates.Count == 0 || newItems.Count == 0) return;
            var shuffled = new List<GridCell>(candidates);
            var rng = new NativeMapRng(itemSeed);
            uint count = (uint)shuffled.Count;
            for (int i = 0; i < shuffled.Count; i++)
            {
                int a = (int)(rng.Next() % count);
                int b = (int)(rng.Next() % count);
                (shuffled[a], shuffled[b]) = (shuffled[b], shuffled[a]);
            }
            int cursor = 0;
            foreach (var item in newItems)
            {
                for (int q = 0; q < item.Quantity && cursor < shuffled.Count; q++)
                {
                    Pickups.Add(new FieldPickup { SceneId = item.ItemId, Cell = shuffled[cursor++], Hidden = true });
                }
            }
        }

        public BattleActor GetActor(ushort playerId)
        {
            for (int i = 0; i < Actors.Count; i++)
                if (Actors[i].PlayerId == playerId) return Actors[i];
            return null;
        }

        public BattleActor LocalActor => GetActor(LocalPlayerId);

        public void StepOfflineBot(ushort botPlayerId, uint deltaMs, BattleDirection moveInput, bool placeBomb)
        {
            if (IsFinished || ElapsedMs < RoundStartClockMs) return;
            BattleActor bot = GetActor(botPlayerId);
            if (bot == null || bot.IsLocal || bot.State != ActorLifeState.Active) return;

            // step.go order: pass expiry, bubble placement at the pre-movement cell (+pass activation), movement.
            ExpireNativePassState(bot);
            BattleDirection dir = TransformLocalInput(bot, moveInput);
            if (bot.MovementStatus == MovementStatusKind.ForcedSlide) dir = bot.Facing;
            if (dir != BattleDirection.None) bot.Facing = dir;
            if (placeBomb && TryPlaceBombForActor(bot, emitWire: false))
                ActivateNativePassState(bot);

            bot.PreviousPosX = bot.PosX;
            bot.PreviousPosY = bot.PosY;
            bool moving = dir != BattleDirection.None;
            if (moving)
            {
                bool moved = StepNativeActorMovement(bot, dir, deltaMs, allowInteraction: false);
                if (!moved && bot.MovementStatus == MovementStatusKind.ForcedSlide)
                    ClearMovementStatus(bot);
            }
            bot.Moving = moving;
        }

        /// <summary>bomb.go prospectiveBomb: open, element-free cell, empty, within effective capacity.</summary>
        private bool TryPlaceBombForActor(BattleActor actor, bool emitWire)
        {
            GridCell cell = actor.CurrentCell;
            if (!Map.InBounds(cell.Row, cell.Col)) return false;
            var tile = Map.GetCell(cell.Row, cell.Col);
            if (tile.Collision != CellCollision.Open || tile.MapElementOccupied) return false;
            if (HasBombAt(cell)) return false;

            int activeOwned = 0;
            foreach (var b in Bombs) if (b.OwnerId == actor.PlayerId) activeOwned++;
            if (activeOwned >= GetEffectiveBombCapacity(actor)) return false;

            uint bombId = _nextBombId++;
            Bombs.Add(new ActiveBomb
            {
                BombId = bombId,
                OwnerId = actor.PlayerId,
                Cell = cell,
                Power = actor.BombPower,
                PlacedAtMs = ElapsedMs,
                // 005df7d0 requires a negative remaining fuse; zero is still armed.
                ExplodeAtMs = ElapsedMs + BombFuseMs + 1,
                RemoteOwned = false
            });

            if (emitWire)
            {
                var msg = new PlayerUseBombMessage
                {
                    PlayerId = actor.PlayerId,
                    ClientTime = ElapsedMs,
                    BombId = LocalBombAppearanceId,
                    Row = (byte)cell.Row,
                    Column = (byte)cell.Col,
                    // PLAYER_USE_BOMB serializes the internal blast reach plus one (server policy.go:222).
                    Power = (ushort)(actor.BombPower + 1),
                    Property = (byte)(ElapsedMs < actor.SceneFourEffectExpiresAtMs ? 1 : 0)
                };
                OutgoingPeerEvents.Add((GameEventSchemas.PlayerUseBomb, msg.Marshal()));
            }
            return true;
        }

        /// <summary>movement_status.go clearMovementStatus.</summary>
        private static void ClearMovementStatus(BattleActor actor)
        {
            actor.MovementStatus = MovementStatusKind.None;
            actor.MovementStatusExpiresAtMs = 0;
            actor.ForcedSlideDirection = BattleDirection.None;
            actor.MoveRemainder = 0;
        }

        /// <summary>
        /// Returns and clears every audio cue raised since the last call, including cues raised by network messages
        /// applied between fixed steps (Step itself no longer discards them).
        /// </summary>
        public BattleAudioCue ConsumeAudioCues()
        {
            BattleAudioCue cues = StepAudioCues;
            StepAudioCues = BattleAudioCue.None;
            return cues;
        }

        public void Step(uint deltaMs, BattleDirection localMoveInput, bool localPlaceBomb)
        {
            // Callers must drain OutgoingPeerEvents/OutgoingTcpEvents (including relays produced by ApplyRemoteMessage)
            // before stepping: each Step starts a fresh outbox.
            OutgoingPeerEvents.Clear();
            OutgoingTcpEvents.Clear();
            if (IsFinished) return;

            uint stepStartMs = ElapsedMs;
            ElapsedMs += deltaMs;

            // Expire old flames (the impact instant has already been consumed; the tail is visual lifetime)
            for (int i = Flames.Count - 1; i >= 0; i--)
            {
                if (ElapsedMs >= Flames[i].ExpireAtMs) Flames.RemoveAt(i);
            }
            StepMapRetirements();

            // Before RoundStartClockMs (3000ms Ready/Go), actors cannot act
            if (ElapsedMs >= RoundStartClockMs)
            {
                ExpireActorStatusesAndTransformations();
                StepTimedRespawns();
                StepScheduledPickups();
                ResolveActionProjectiles();
                ReleaseFieldObjectPassThrough();

                // 1. Local actor input frame (server step.go order): pass expiry, facing, bubble placement at the
                //    pre-movement cell (successful placement is the sole pass activation gate).
                BattleActor local = LocalActor;
                BattleDirection effectiveInput = BattleDirection.None;
                var origin = default(LocalStepOrigin);
                if (local != null)
                {
                    ExpireNativePassState(local);
                    if (local.State == ActorLifeState.Active)
                    {
                        effectiveInput = TransformLocalInput(local, localMoveInput);
                        if (!IsOfflineSoloMode) origin = CaptureLocalStepOrigin(local, stepStartMs, effectiveInput);
                        if (effectiveInput != BattleDirection.None) local.Facing = effectiveInput;
                        if (localPlaceBomb && TryPlaceLocalBomb(local))
                            ActivateNativePassState(local);
                    }
                }

                // 2. Explosions run before world movement (0060e720) and hit only at their impact instant.
                StepDueBombs();
                if (local != null && local.State == ActorLifeState.Active)
                    CheckLocalFlameHit(local);

                // 3. World movement for the local actor (FUN_0060cac9 contact probe + FUN_005cfc10 displacement)
                if (local != null)
                {
                    local.PreviousPosX = local.PosX;
                    local.PreviousPosY = local.PosY;
                    if (local.State == ActorLifeState.Active)
                        StepLocalMovement(local, deltaMs, effectiveInput);
                    ProduceLocalMovementSample(local, origin, effectiveInput);
                }

                // 4. Remote humans follow their authenticated PLAYER_MOVE paths on our scene clock.
                for (int i = 0; i < Actors.Count; i++)
                {
                    BattleActor actor = Actors[i];
                    if (actor.IsLocal) continue;
                    if (actor.RemoteMotion != null)
                    {
                        actor.PreviousPosX = actor.PosX;
                        actor.PreviousPosY = actor.PosY;
                        if (actor.State != ActorLifeState.Dead) AdvanceRemoteMotion(actor, ElapsedMs);
                    }
                    DecayVisualOffset(actor, deltaMs);
                }

                // 5. Field object contacts (Trap 41 / Banana 42 / Glue 43), pickups, trap/rescue/kill contact, oxygen timers & modes
                ResolveFieldObjectContacts();
                StepCombatAndPickups(deltaMs);

                // Cell-crossing (DiffGrid) evidence of bots/remotes is consumed by this step's handlers.
                for (int i = 0; i < Actors.Count; i++)
                {
                    if (Actors[i].IsLocal) continue;
                    Actors[i].PreviousPosX = Actors[i].PosX;
                    Actors[i].PreviousPosY = Actors[i].PosY;
                }
            }
            else
            {
                for (int i = 0; i < Actors.Count; i++)
                {
                    if (!Actors[i].IsLocal && Actors[i].RemoteMotion != null && Actors[i].State != ActorLifeState.Dead)
                        AdvanceRemoteMotion(Actors[i], ElapsedMs);
                }
            }

            // The native hit path runs once per explosion; flames created before this point are now visual only.
            for (int i = 0; i < Flames.Count; i++) Flames[i].Impacting = false;
        }

        /// <summary>
        /// Destroyed map elements keep blocking movement and flames for the CMapElem state-2 countdown, then retire
        /// into open ground and reveal their hidden contents (server native_scene_lifecycle.go expireMapRetirements).
        /// </summary>
        private void StepMapRetirements()
        {
            if (Map == null) return;
            for (int i = 0; i < Map.Cells.Length; i++)
            {
                uint due = Map.Cells[i].RetireAtMs;
                if (due == 0 || ElapsedMs < due) continue;
                var tile = Map.Cells[i];
                tile.ClearToOpenGround();
                Map.Cells[i] = tile;
                var cell = new GridCell(i / Map.Width, i % Map.Width);
                foreach (var p in Pickups)
                {
                    if (p.Hidden && !p.Consumed && p.Cell.Equals(cell))
                        p.Hidden = false;
                }
            }
        }

        /// <summary>Starts the native destruction countdown of one map element cell (no-op if already retiring).</summary>
        private void BeginMapRetirement(int row, int col)
        {
            if (!Map.InBounds(row, col)) return;
            int idx = row * Map.Width + col;
            var tile = Map.Cells[idx];
            if (tile.IsRetiring || tile.Collision == CellCollision.Open && !tile.MapElementOccupied) return;
            tile.RetireAtMs = Math.Max(1u, ElapsedMs + MapDestructionMs);
            Map.Cells[idx] = tile;
        }

        private LocalStepOrigin CaptureLocalStepOrigin(BattleActor local, uint stepStartMs, BattleDirection direction)
        {
            var origin = new LocalStepOrigin
            {
                Valid = true,
                TimeMs = stepStartMs,
                State = local.State,
                Status = local.MovementStatus,
                TransformationSceneId = local.TransformationSceneId,
                X = local.PosX,
                Y = local.PosY
            };
            bool moving = direction != BattleDirection.None;
            BattleDirection sampleDirection = moving ? direction : local.Facing;
            origin.Speed = GetEffectiveSpeedRate(local, sampleDirection);
            origin.Path = moving
                ? ProjectNativeMovement(local, direction)
                : new NativeMovementProjection { EndX = local.PosX, EndY = local.PosY };
            return origin;
        }

        /// <summary>
        /// FUN_005f3695 PLAYER_MOVE producer (server competitiveAIMovementFrameSamples / SampleWithIntent):
        /// a new inner Sequence on every key/speed boundary, an immediate flush whenever the collision path changes,
        /// otherwise the exact 150 ms heartbeat. Ordinary samples are published at the step origin, where the key
        /// was actually applied, so peers extrapolate the full new path.
        /// </summary>
        private void ProduceLocalMovementSample(BattleActor local, LocalStepOrigin origin, BattleDirection input)
        {
            if (local == null || local.State == ActorLifeState.Dead || IsOfflineSoloMode) return;
            bool moving;
            BattleDirection direction;
            if (local.State != ActorLifeState.Active) { moving = false; direction = local.Facing; }
            else if (local.MovementStatus == MovementStatusKind.ForcedSlide) { moving = true; direction = local.Facing; }
            else if (input == BattleDirection.None) { moving = false; direction = local.Facing; }
            else { moving = true; direction = local.Facing; }

            ref var p = ref _moveProducer;
            byte afterSpeed = GetEffectiveSpeedRate(local, direction);
            bool useOrigin = origin.Valid && (!p.Initialized || p.LastSentAt < origin.TimeMs) &&
                             origin.State == ActorLifeState.Active && local.State == ActorLifeState.Active &&
                             origin.Status == local.MovementStatus && origin.TransformationSceneId == local.TransformationSceneId &&
                             origin.Speed == afterSpeed;

            uint sampleTime;
            int sampleX, sampleY;
            byte speed;
            NativeMovementProjection path;
            if (useOrigin)
            {
                sampleTime = origin.TimeMs;
                sampleX = origin.X;
                sampleY = origin.Y;
                speed = origin.Speed;
                path = moving ? origin.Path : new NativeMovementProjection { EndX = origin.X, EndY = origin.Y };
            }
            else
            {
                sampleTime = ElapsedMs;
                sampleX = local.PosX;
                sampleY = local.PosY;
                speed = afterSpeed;
                path = moving ? ProjectNativeMovement(local, direction) : new NativeMovementProjection { EndX = local.PosX, EndY = local.PosY };
            }

            bool boundary = !p.Initialized || moving != p.Moving || (moving && direction != p.Direction) || speed != p.Speed;
            if (boundary) p.Sequence++;
            // FUN_005f34ee retains the existing corner after the actor has passed it while the endpoint is unchanged.
            if (moving && !boundary && path.EndX == p.Path.EndX && path.EndY == p.Path.EndY && !path.HasCorner)
            {
                path.HasCorner = p.Path.HasCorner;
                path.CornerX = p.Path.CornerX;
                path.CornerY = p.Path.CornerY;
            }
            bool pathChanged = !path.Equals(p.Path);
            bool due = boundary || pathChanged || sampleTime - p.LastSentAt >= MovementHeartbeatMs;
            if (!due || (!boundary && !pathChanged && p.LastSentAt == sampleTime && p.LastSentX == sampleX && p.LastSentY == sampleY))
                return;

            p.Initialized = true;
            p.Moving = moving;
            p.Direction = direction;
            p.Speed = speed;
            p.Path = path;
            p.LastSentAt = sampleTime;
            p.LastSentX = sampleX;
            p.LastSentY = sampleY;
            EmitLocalMoveSample(local, sampleTime, sampleX, sampleY, path, direction, moving, forced: false, speed);
        }

        /// <summary>
        /// Native hit checkpoint (server competitiveAIHitMovementSample): 005acaab stops the actor and faces down,
        /// then a forced (bit 5) stationary sample pins peers to the exact hit coordinate.
        /// </summary>
        private void EmitLocalHitCheckpoint(BattleActor local)
        {
            if (local == null || IsOfflineSoloMode) return;
            ref var p = ref _moveProducer;
            byte speed = GetEffectiveSpeedRate(local, BattleDirection.Down);
            bool boundary = !p.Initialized || p.Moving || speed != p.Speed;
            if (boundary) p.Sequence++;
            p.Initialized = true;
            p.Moving = false;
            p.Direction = BattleDirection.Down;
            p.Speed = speed;
            p.Path = new NativeMovementProjection { EndX = local.PosX, EndY = local.PosY };
            p.LastSentAt = ElapsedMs;
            p.LastSentX = local.PosX;
            p.LastSentY = local.PosY;
            EmitLocalMoveSample(local, ElapsedMs, local.PosX, local.PosY, p.Path, BattleDirection.Down, moving: false, forced: true, speed);
        }

        private void EmitLocalMoveSample(BattleActor local, uint timeMs, int x, int y, NativeMovementProjection path,
            BattleDirection direction, bool moving, bool forced, byte speed)
        {
            int maxX = Map.Width * CellSizePixels - 1, maxY = Map.Height * CellSizePixels - 1;
            byte walk = ToNativeWalkByte(direction, moving, forced);
            _moveEntryScratch.Clear();
            _moveEntryScratch.Add(new PlayerMoveEntryData
            {
                PlayerId = local.PlayerId,
                Move = new PlayerMoveSequenceData
                {
                    Sequence = _moveProducer.Sequence,
                    TimeStamp = timeMs,
                    CurrentPosX = (ushort)Clamp(x, 0, maxX),
                    CurrentPosY = (ushort)Clamp(y, 0, maxY),
                    CornerPosX = path.HasCorner ? (ushort)Clamp(path.CornerX, 0, maxX) : (ushort)0,
                    CornerPosY = path.HasCorner ? (ushort)Clamp(path.CornerY, 0, maxY) : (ushort)0,
                    EndPosX = (ushort)Clamp(path.EndX, 0, maxX),
                    EndPosY = (ushort)Clamp(path.EndY, 0, maxY),
                    WalkAndDirection = walk,
                    Speed = speed
                }
            });
            var moveMsg = new PlayerMoveMessage { PlayerId = local.PlayerId, SeqReply = 0, Entries = _moveEntryScratch };
            OutgoingPeerEvents.Add((GameEventSchemas.PlayerMove, moveMsg.Marshal()));
        }

        private BattleDirection TransformLocalInput(BattleActor actor, BattleDirection raw)
        {
            if (actor.MovementStatus == MovementStatusKind.ForcedSlide && actor.ForcedSlideDirection != BattleDirection.None)
                return actor.ForcedSlideDirection;
            if (TryGetTransformation(actor.TransformationSceneId, out var td) && td.ReverseDirection)
            {
                switch (raw)
                {
                    case BattleDirection.Up: return BattleDirection.Down;
                    case BattleDirection.Down: return BattleDirection.Up;
                    case BattleDirection.Left: return BattleDirection.Right;
                    case BattleDirection.Right: return BattleDirection.Left;
                }
            }
            return raw;
        }

        private byte GetEffectiveSpeedRate(BattleActor actor, BattleDirection dir)
        {
            if (actor.MovementStatus == MovementStatusKind.Slow) return 2;
            if (actor.MovementStatus == MovementStatusKind.ForcedSlide) return 10;
            if (actor.MovementStatus == MovementStatusKind.Fast) return 8;
            if (TryGetTransformation(actor.TransformationSceneId, out var td))
            {
                if ((dir == BattleDirection.Left || dir == BattleDirection.Right) && td.HorizontalSpeedRate > 0)
                    return td.HorizontalSpeedRate;
                if ((dir == BattleDirection.Up || dir == BattleDirection.Down) && td.VerticalSpeedRate > 0)
                    return td.VerticalSpeedRate;
                if (td.SpeedRate > 0) return td.SpeedRate;
            }
            return actor.SpeedRate;
        }

        private byte GetEffectiveBombCapacity(BattleActor actor)
        {
            if (TryGetTransformation(actor.TransformationSceneId, out var td) && td.BombCapacity > 0)
                return td.BombCapacity;
            return actor.BombCapacity;
        }

        private void ExpireActorStatusesAndTransformations()
        {
            foreach (var actor in Actors)
            {
                if (actor.MovementStatus != MovementStatusKind.None &&
                    actor.MovementStatus != MovementStatusKind.ForcedSlide &&
                    actor.MovementStatusExpiresAtMs > 0 && ElapsedMs >= actor.MovementStatusExpiresAtMs)
                {
                    actor.MovementStatus = MovementStatusKind.None;
                    actor.MovementStatusExpiresAtMs = 0;
                    actor.MoveRemainder = 0;
                }
                if (actor.TransformationSceneId != 0 && ElapsedMs >= actor.TransformationExpiresAtMs)
                {
                    bool canRecover = true;
                    if (TryGetTransformation(actor.TransformationSceneId, out var td) && td.RecoverOnlyOnOpenCell)
                    {
                        var c = actor.CurrentCell;
                        canRecover = Map.InBounds(c.Row, c.Col) && Map.GetCell(c.Row, c.Col).Collision == CellCollision.Open;
                    }
                    if (canRecover)
                    {
                        EndTransformation(actor, emitWire: actor.IsLocal || LocalPlayerId == ArbitratorPlayerId);
                    }
                }
            }
        }

        private void EndTransformation(BattleActor actor, bool emitWire)
        {
            if (actor.TransformationSceneId == 0) return;
            if (TryGetTransformation(actor.TransformationSceneId, out var prev) && prev.GrantedActionId == 46)
                actor.AxeCount = 0;
            actor.TransformationSceneId = 0;
            actor.AvatarRoleId = 0;
            actor.TransformationExpiresAtMs = 0;
            actor.ShieldActiveUntilMs = Math.Max(actor.ShieldActiveUntilMs, ElapsedMs + PostTransformProtectionMs);
            if (emitWire)
            {
                var rec = new AvatarRecoveryEventData
                {
                    PlayerId = actor.PlayerId,
                    Time = ElapsedMs,
                    PosX = (ushort)Math.Max(0, actor.PosX),
                    PosY = (ushort)Math.Max(0, actor.PosY)
                };
                byte[] body = rec.Marshal();
                OutgoingPeerEvents.Add((ModeEventSchemas.NotifyRecoverAvatar, body));
                OutgoingTcpEvents.Add((ModeEventSchemas.NotifyRecoverAvatar, body));
            }
        }

        private void StepTimedRespawns()
        {
            if (Lifecycle != BattleLifecycleKind.TimedRespawn) return;
            foreach (var actor in Actors)
            {
                if (actor.State != ActorLifeState.Dead || actor.RespawnAtMs == 0 || ElapsedMs < actor.RespawnAtMs) continue;
                if (!IsOfflineSoloMode && LocalPlayerId != ArbitratorPlayerId && !actor.IsLocal) continue;
                actor.State = ActorLifeState.Active;
                actor.TrappedElapsedMs = 0;
                actor.RespawnAtMs = 0;
                actor.PosX = actor.SpawnCell.Col * CellSizePixels + CellSizePixels / 2;
                actor.PosY = actor.SpawnCell.Row * CellSizePixels + CellSizePixels / 2;
                actor.TargetPosX = actor.PosX;
                actor.TargetPosY = actor.PosY;
                actor.ShieldActiveUntilMs = ElapsedMs + 2000;
                StepAudioCues |= BattleAudioCue.Respawn;
                if (!IsOfflineSoloMode && LocalPlayerId == ArbitratorPlayerId)
                {
                    var rel = new PlayerReliveEventData
                    {
                        PlayerId = actor.PlayerId, ClientTime = ElapsedMs,
                        Row = (byte)actor.SpawnCell.Row, Col = (byte)actor.SpawnCell.Col
                    };
                    byte[] body = rel.Marshal();
                    OutgoingPeerEvents.Add((ExtendedGameEventSchemas.NotifyPlayerRelive, body));
                    OutgoingTcpEvents.Add((ExtendedGameEventSchemas.NotifyPlayerRelive, body));
                }
            }
        }

        private void StepScheduledPickups()
        {
            if (ScheduledPickups.Count == 0) return;
            if (!IsOfflineSoloMode && LocalPlayerId != ArbitratorPlayerId) return;
            var dispatched = new List<DispatchedGameItem>();
            for (int i = ScheduledPickups.Count - 1; i >= 0; i--)
            {
                if (ScheduledPickups[i].DueMs > ElapsedMs) continue;
                uint sceneId = ScheduledPickups[i].SceneId;
                ScheduledPickups.RemoveAt(i);
                var open = new List<GridCell>();
                for (int r = 0; r < Map.Height; r++)
                    for (int c = 0; c < Map.Width; c++)
                    {
                        var gc = new GridCell(r, c);
                        if (Map.GetCell(r, c).Collision == CellCollision.Open && !HasBombAt(gc) && !Pickups.Exists(p => !p.Consumed && p.Cell.Equals(gc)))
                            open.Add(gc);
                    }
                if (open.Count == 0) continue;
                _deathDropRng += 0x9E3779B97F4A7C15UL;
                GridCell cell = open[(int)(_deathDropRng % (ulong)open.Count)];
                Pickups.Add(new FieldPickup { SceneId = sceneId, Cell = cell, Hidden = false });
                dispatched.Add(new DispatchedGameItem { ItemId = sceneId, ItemType = sceneId, Row = (byte)cell.Row, Col = (byte)cell.Col });
            }
            if (dispatched.Count > 0 && !IsOfflineSoloMode && LocalPlayerId == ArbitratorPlayerId)
            {
                var ev = new DispatchItemEventData { Time = ElapsedMs, Items = dispatched };
                byte[] body = ev.Marshal();
                OutgoingPeerEvents.Add((GameEventSchemas.NotifyDispatchItem, body));
                OutgoingTcpEvents.Add((GameEventSchemas.NotifyDispatchItem, body));
            }
        }

        private void ResolveActionProjectiles()
        {
            for (int i = Projectiles.Count - 1; i >= 0; i--)
            {
                var proj = Projectiles[i];
                if (proj.ResolveAtMs > ElapsedMs) continue;
                Projectiles.RemoveAt(i);
                if (proj.TargetBombId != 0)
                {
                    var bomb = Bombs.Find(b => b.BombId == proj.TargetBombId && b.Cell.Equals(proj.TargetCell));
                    if (bomb != null) bomb.ExplodeAtMs = ElapsedMs;
                }
            }
        }

        private void ReleaseFieldObjectPassThrough()
        {
            foreach (var obj in FieldObjects)
            {
                if (obj.PassableBy.Count == 0) continue;
                obj.PassableBy.RemoveWhere(pid =>
                {
                    var a = GetActor(pid);
                    return a == null || a.State == ActorLifeState.Dead || !a.CurrentCell.Equals(obj.Cell);
                });
            }
        }

        private void ResolveFieldObjectContacts()
        {
            for (int i = FieldObjects.Count - 1; i >= 0; i--)
            {
                var obj = FieldObjects[i];
                bool consumed = false;
                foreach (var actor in Actors)
                {
                    if (actor.State != ActorLifeState.Active || actor.IsInvulnerable(ElapsedMs)) continue;
                    if (!actor.CurrentCell.Equals(obj.Cell) || obj.PassableBy.Contains(actor.PlayerId)) continue;
                    if (!IsOfflineSoloMode && !actor.IsLocal) continue;

                    if (obj.ActionId == 41) // Capture Trap
                    {
                        if (actor.IsTransformed)
                        {
                            EndTransformation(actor, emitWire: actor.IsLocal);
                        }
                        else if (actor.IsLocal)
                        {
                            TrapLocalActor(actor);
                        }
                        else
                        {
                            actor.State = ActorLifeState.Trapped;
                            actor.TrappedElapsedMs = 0;
                            actor.Moving = false;
                            ClearMovementStatus(actor);
                            actor.Facing = BattleDirection.Down;
                            StepAudioCues |= BattleAudioCue.Trapped;
                        }
                        consumed = true;
                        break;
                    }
                    else if (obj.ActionId == 42) // Banana Peel -> Forced Slide
                    {
                        actor.MovementStatus = MovementStatusKind.ForcedSlide;
                        actor.ForcedSlideDirection = actor.Facing == BattleDirection.None ? BattleDirection.Down : actor.Facing;
                        actor.MovementStatusExpiresAtMs = 0;
                        actor.MoveRemainder = 0;
                        StepAudioCues |= BattleAudioCue.BombKick;
                        consumed = true;
                        break;
                    }
                    else if (obj.ActionId == 43) // Slow Glue -> 10s SpeedRate 2
                    {
                        actor.MovementStatus = MovementStatusKind.Slow;
                        actor.MovementStatusExpiresAtMs = ElapsedMs + MovementStatusDurationMs;
                        actor.MoveRemainder = 0;
                        StepAudioCues |= BattleAudioCue.Damage;
                        consumed = true;
                        break;
                    }
                }
                if (consumed) FieldObjects.RemoveAt(i);
            }
        }

        private void StepLocalMovement(BattleActor local, uint deltaMs, BattleDirection dir)
        {
            bool moving = dir != BattleDirection.None;
            if (moving)
            {
                bool forcedSlide = local.MovementStatus == MovementStatusKind.ForcedSlide;
                bool moved = StepNativeActorMovement(local, dir, deltaMs, allowInteraction: true);
                // step.go: a forced slide ends on the first update that cannot move.
                if (!moved && forcedSlide && local.MovementStatus == MovementStatusKind.ForcedSlide)
                    ClearMovementStatus(local);
            }
            local.Moving = moving;
        }

        /// <summary>bomb.go prospectiveBomb for the local producer (FUN_005b08e0) + native 0x0FA3 wire fields.</summary>
        private bool TryPlaceLocalBomb(BattleActor local)
        {
            if (!TryPlaceBombForActor(local, emitWire: true)) return false;
            StepAudioCues |= BattleAudioCue.BombPlace;
            return true;
        }

        // ------------------------------------------------------------------
        // Native explosion (bomb.go explodeDueBombsMatching + native_scene_lifecycle.go)
        // ------------------------------------------------------------------

        private readonly Dictionary<uint, (GridCell cell, byte power)> _bombRegistrations = new Dictionary<uint, (GridCell, byte)>();
        private readonly Dictionary<uint, List<uint>> _bombLinks = new Dictionary<uint, List<uint>>();
        private readonly List<uint> _bombIdScratch = new List<uint>();
        private readonly List<ActiveBomb> _explodeQueue = new List<ActiveBomb>();
        private readonly HashSet<uint> _explodeScheduled = new HashSet<uint>();
        private readonly HashSet<uint> _explodeDone = new HashSet<uint>();
        private readonly HashSet<GridCell> _blastCleared = new HashSet<GridCell>();
        private readonly HashSet<GridCell> _blastWallSeen = new HashSet<GridCell>();
        private readonly HashSet<GridCell> _blastObjectSeen = new HashSet<GridCell>();
        private readonly List<GridCell> _blastWalls = new List<GridCell>();
        private readonly List<GridCell> _blastObjects = new List<GridCell>();
        private static readonly BattleDirection[] BlastDirections = { BattleDirection.Up, BattleDirection.Right, BattleDirection.Down, BattleDirection.Left };

        private ActiveBomb FindBombById(uint bombId)
        {
            for (int i = 0; i < Bombs.Count; i++)
                if (Bombs[i].BombId == bombId) return Bombs[i];
            return null;
        }

        /// <summary>
        /// native_scene_lifecycle.go syncNativeBombLinks: every bubble registers its chain relation once (and again
        /// after its cell or power changes). Explosions expand only this saved relation, so a route opened later
        /// never invents a new chain edge.
        /// </summary>
        private void SyncNativeBombLinks()
        {
            if (_bombRegistrations.Count == 0 && Bombs.Count == 0) return;
            _bombIdScratch.Clear();
            foreach (var kv in _bombRegistrations)
            {
                var alive = FindBombById(kv.Key);
                if (alive != null && alive.Cell.Equals(kv.Value.cell) && alive.Power == kv.Value.power) continue;
                _bombIdScratch.Add(kv.Key);
            }
            for (int i = 0; i < _bombIdScratch.Count; i++)
            {
                uint stale = _bombIdScratch[i];
                _bombRegistrations.Remove(stale);
                _bombLinks.Remove(stale);
                foreach (var links in _bombLinks.Values) links.Remove(stale);
            }
            for (int i = 0; i < Bombs.Count; i++)
            {
                ActiveBomb b = Bombs[i];
                if (_bombRegistrations.ContainsKey(b.BombId)) continue;
                _bombIdScratch.Clear();
                foreach (uint id in _bombRegistrations.Keys) _bombIdScratch.Add(id);
                _bombIdScratch.Sort();
                _bombRegistrations[b.BombId] = (b.Cell, b.Power);
                for (int k = 0; k < _bombIdScratch.Count; k++)
                {
                    ActiveBomb other = FindBombById(_bombIdScratch[k]);
                    if (other == null) continue;
                    if (NativeBombCanChain(b, other)) AddBombLink(b.BombId, other.BombId);
                    if (NativeBombCanChain(other, b)) AddBombLink(other.BombId, b.BombId);
                }
            }
        }

        private void AddBombLink(uint root, uint linked)
        {
            if (!_bombLinks.TryGetValue(root, out var list))
            {
                list = new List<uint>(2);
                _bombLinks[root] = list;
            }
            list.Add(linked);
        }

        private bool NativeBombCanChain(ActiveBomb from, ActiveBomb to)
        {
            if (from.Cell.Equals(to.Cell)) return true;
            BattleDirection direction;
            int distance;
            if (from.Cell.Row == to.Cell.Row)
            {
                distance = to.Cell.Col - from.Cell.Col;
                direction = BattleDirection.Right;
                if (distance < 0) { distance = -distance; direction = BattleDirection.Left; }
            }
            else if (from.Cell.Col == to.Cell.Col)
            {
                distance = to.Cell.Row - from.Cell.Row;
                direction = BattleDirection.Down;
                if (distance < 0) { distance = -distance; direction = BattleDirection.Up; }
            }
            else
            {
                return false;
            }
            return distance <= NativeBlastReach(from, direction);
        }

        /// <summary>
        /// 005d476f (server nativeBlastReach): the next cell's registered bubble is checked before the static
        /// exit/entry flame flags; destructible endpoints are included, indestructible ones are not.
        /// </summary>
        private int NativeBlastReach(ActiveBomb bomb, BattleDirection direction)
        {
            var (dr, dc) = DirectionDelta(direction);
            if (dr == 0 && dc == 0) return 0;
            BattleCell previous = Map.GetCell(bomb.Cell.Row, bomb.Cell.Col);
            BattleDirection reverse = BattleCell.OppositeDirection(direction);
            for (int distance = 1; distance <= bomb.Power; distance++)
            {
                int r = bomb.Cell.Row + dr * distance, c = bomb.Cell.Col + dc * distance;
                if (!Map.InBounds(r, c)) return distance - 1;
                var cell = new GridCell(r, c);
                for (int i = 0; i < Bombs.Count; i++)
                {
                    if (Bombs[i].Cell.Equals(cell) && _bombRegistrations.ContainsKey(Bombs[i].BombId))
                        return distance;
                }
                var tile = Map.Cells[r * Map.Width + c];
                if (!previous.FlamePassableIn(reverse)) return distance - 1;
                if (!tile.FlamePassableIn(direction))
                    return tile.Durability > 0 ? distance : distance - 1;
                previous = tile;
            }
            return bomb.Power;
        }

        /// <summary>
        /// Only the elected arbitrator commits explosions and publishes 0x0FA4 (server competitiveAIArbitratorNotification).
        /// Other clients render the arbitrator's notification; a bubble whose notification never arrived is detonated
        /// silently after <see cref="RemoteExplosionFallbackGraceMs"/>.
        /// </summary>
        private void StepDueBombs()
        {
            if (Bombs.Count == 0) return;
            bool authority = IsOfflineSoloMode || LocalPlayerId == ArbitratorPlayerId;
            SyncNativeBombLinks();
            _explodeQueue.Clear();
            _explodeScheduled.Clear();
            for (int i = 0; i < Bombs.Count; i++)
            {
                ActiveBomb b = Bombs[i];
                uint due = b.EffectiveExplodeAtMs;
                if (!authority) due += RemoteExplosionFallbackGraceMs;
                if (due <= ElapsedMs && _explodeScheduled.Add(b.BombId))
                    _explodeQueue.Add(b);
            }
            if (_explodeQueue.Count == 0) return;
            ExplodeQueuedBombs(emitWire: authority);
        }

        /// <summary>Explodes every queued root plus its saved chain links in one native batch.</summary>
        private void ExplodeQueuedBombs(bool emitWire)
        {
            // 005d4937 expands the saved relation before calculating any current blast bounds.
            for (int cursor = 0; cursor < _explodeQueue.Count; cursor++)
            {
                if (!_bombLinks.TryGetValue(_explodeQueue[cursor].BombId, out var links)) continue;
                for (int k = 0; k < links.Count; k++)
                {
                    if (_explodeScheduled.Contains(links[k])) continue;
                    ActiveBomb linked = FindBombById(links[k]);
                    if (linked == null) continue;
                    _explodeScheduled.Add(links[k]);
                    _explodeQueue.Add(linked);
                }
            }

            var explodeMsg = emitWire ? new BombExplodeMessage { PlayerId = LocalPlayerId, ClientTime = ElapsedMs } : null;
            _explodeDone.Clear();
            _blastCleared.Clear();
            _blastWallSeen.Clear();
            _blastObjectSeen.Clear();
            _blastWalls.Clear();
            _blastObjects.Clear();

            for (int q = 0; q < _explodeQueue.Count; q++)
            {
                ActiveBomb bomb = _explodeQueue[q];
                if (!_explodeDone.Add(bomb.BombId)) continue;
                int rMin = bomb.Cell.Row, rMax = bomb.Cell.Row, cMin = bomb.Cell.Col, cMax = bomb.Cell.Col;
                MarkBlastCell(bomb.Cell, bomb.OwnerId, isCenter: true);
                for (int d = 0; d < BlastDirections.Length; d++)
                {
                    BattleDirection direction = BlastDirections[d];
                    var (dr, dc) = DirectionDelta(direction);
                    int reach = NativeBlastReach(bomb, direction);
                    for (int distance = 1; distance <= reach; distance++)
                    {
                        var cell = new GridCell(bomb.Cell.Row + dr * distance, bomb.Cell.Col + dc * distance);
                        MarkBlastCell(cell, bomb.OwnerId, isCenter: false);
                        if (cell.Row < rMin) rMin = cell.Row;
                        if (cell.Row > rMax) rMax = cell.Row;
                        if (cell.Col < cMin) cMin = cell.Col;
                        if (cell.Col > cMax) cMax = cell.Col;
                    }
                }
                if (explodeMsg != null)
                {
                    explodeMsg.Bombs.Add(new ExplodedBombEntry
                    {
                        PlayerId = bomb.OwnerId,
                        ClientTime = bomb.PlacedAtMs,
                        BombId = (byte)Math.Max(1u, bomb.BombId & 0xFFu),
                        Row = (byte)bomb.Cell.Row,
                        Column = (byte)bomb.Cell.Col,
                        RowMin = (byte)rMin,
                        RowMax = (byte)rMax,
                        ColumnMin = (byte)cMin,
                        ColumnMax = (byte)cMax
                    });
                }
            }

            // Native FA4 computes the entire batch against the old static layers, then commits objects and walls.
            ItemsExplodedEventData burnedItems = null;
            for (int i = 0; i < _blastObjects.Count; i++)
            {
                GridCell cell = _blastObjects[i];
                foreach (var p in Pickups)
                {
                    if (p.Hidden || p.Consumed || !p.Cell.Equals(cell)) continue;
                    p.Consumed = true;
                    if (emitWire)
                    {
                        if (burnedItems == null) burnedItems = new ItemsExplodedEventData { PlayerId = LocalPlayerId, Time = ElapsedMs };
                        burnedItems.Items.Add((p.SceneId, (byte)cell.Row, (byte)cell.Col));
                    }
                }
                for (int f = FieldObjects.Count - 1; f >= 0; f--)
                {
                    if (FieldObjects[f].Cell.Equals(cell) && (FieldObjects[f].ActionId == 42 || FieldObjects[f].ActionId == 43))
                        FieldObjects.RemoveAt(f);
                }
            }
            bool brokeWall = false;
            for (int i = 0; i < _blastWalls.Count; i++)
                brokeWall |= BreakWall(_blastWalls[i], explodeMsg);

            for (int i = Bombs.Count - 1; i >= 0; i--)
            {
                if (_explodeDone.Contains(Bombs[i].BombId) || _blastCleared.Contains(Bombs[i].Cell))
                    Bombs.RemoveAt(i);
            }
            SyncNativeBombLinks();
            StepAudioCues |= BattleAudioCue.BombExplode;
            if (brokeWall) StepAudioCues |= BattleAudioCue.WoodBreak;

            if (!emitWire) return;
            if (burnedItems != null && burnedItems.Items.Count > 0)
            {
                byte[] burnBody = burnedItems.Marshal();
                OutgoingPeerEvents.Add((ModeEventSchemas.NotifyItemExploded, burnBody));
                OutgoingTcpEvents.Add((ModeEventSchemas.NotifyItemExploded, burnBody));
            }
            byte[] body = explodeMsg.Marshal();
            OutgoingPeerEvents.Add((GameEventSchemas.NotifyBombExplode, body));
            OutgoingTcpEvents.Add((GameEventSchemas.NotifyBombExplode, body));
        }

        /// <summary>bomb.go blastCells/blastBatch.hit: flame on every blast cell, walls by durability, objects on empty ground.</summary>
        private void MarkBlastCell(GridCell cell, ushort ownerId, bool isCenter)
        {
            _blastCleared.Add(cell);
            AddFlame(cell, ownerId);
            if (!Map.InBounds(cell.Row, cell.Col)) return;
            var tile = Map.Cells[cell.Row * Map.Width + cell.Col];
            if (!isCenter && tile.Durability > 0 && !tile.IsRetiring && _blastWallSeen.Add(cell))
                _blastWalls.Add(cell);
            if (tile.Collision == CellCollision.Open && !tile.MapElementOccupied && _blastObjectSeen.Add(cell))
                _blastObjects.Add(cell);
        }

        /// <summary>
        /// bomb.go commitBlastBatch for one wall cell: decrement durability or start the 500 ms CMapElem retirement.
        /// Returns true when a wall entered its destruction countdown.
        /// </summary>
        private bool BreakWall(GridCell cell, BombExplodeMessage explodeMsg)
        {
            int idx = cell.Row * Map.Width + cell.Col;
            var tile = Map.Cells[idx];
            if (tile.Durability > 1)
            {
                tile.Durability--;
                Map.Cells[idx] = tile;
                return false;
            }
            if (explodeMsg != null)
            {
                ushort elemId = (ushort)(tile.MapElementId != 0 ? tile.MapElementId : 1);
                explodeMsg.MapElems.Add(new ExplodedMapElementEntry
                {
                    MapElementId = elemId,
                    Row = (byte)cell.Row,
                    Column = (byte)cell.Col
                });
            }
            BeginMapRetirement(cell.Row, cell.Col);
            return true;
        }

        /// <summary>
        /// Native hit path for the local actor (FUN_005d3ec1 / 0x0FA5): compares the actor's centre cell with
        /// flames at their impact instant only. The +/-19 body overlapping a flame from the adjacent cell is the
        /// original game's 半身 safe position.
        /// </summary>
        private void CheckLocalFlameHit(BattleActor local)
        {
            if (local == null || local.State != ActorLifeState.Active || local.IsInvulnerable(ElapsedMs)) return;
            if (!HasImpactingFlameAt(local.CurrentCell)) return;
            if (local.IsTransformed)
            {
                EndTransformation(local, emitWire: true);
                StepAudioCues |= BattleAudioCue.Damage;
                return;
            }
            if (Lifecycle == BattleLifecycleKind.NativeDurability && local.NativeHitPoints > 0)
            {
                local.NativeHitPoints--;
                local.ShieldActiveUntilMs = ElapsedMs + 1500;
                StepAudioCues |= BattleAudioCue.Damage;
                var harmed = new EntityHarmedEventData
                {
                    ObjectId = local.PlayerId, Time = ElapsedMs,
                    PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY),
                    IsAvatar = false, LossHp = 0
                };
                byte[] hBody = harmed.Marshal();
                OutgoingPeerEvents.Add((ModeEventSchemas.PlayerBeHarmed, hBody));
                OutgoingTcpEvents.Add((ModeEventSchemas.PlayerBeHarmed, hBody));
                if (local.NativeHitPoints == 0)
                {
                    local.State = ActorLifeState.Dead;
                    StepAudioCues |= BattleAudioCue.Eliminated;
                    var dieMsg = new PlayerDeathMessage
                    {
                        PlayerId = local.PlayerId, ClientTime = ElapsedMs,
                        PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY)
                    };
                    byte[] dBody = dieMsg.Marshal();
                    OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerDie, dBody));
                    OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerDie, dBody));
                }
                return;
            }
            TrapLocalActor(local);
        }

        /// <summary>resetActorOnHit + trap: stop, clear the movement modifier, face down, publish 0x0FA5 and the hit checkpoint.</summary>
        private void TrapLocalActor(BattleActor local)
        {
            local.State = ActorLifeState.Trapped;
            local.TrappedElapsedMs = 0;
            local.Moving = false;
            ClearMovementStatus(local);
            local.Facing = BattleDirection.Down;
            StepAudioCues |= BattleAudioCue.Trapped;
            var hitMsg = new PlayerExplodedMessage
            {
                PlayerId = local.PlayerId,
                ClientTime = ElapsedMs,
                PosX = (ushort)Math.Max(0, local.PosX),
                PosY = (ushort)Math.Max(0, local.PosY),
                IsAvatar = false
            };
            byte[] body = hitMsg.Marshal();
            OutgoingPeerEvents.Add((GameEventSchemas.PlayerBeExploded, body));
            OutgoingTcpEvents.Add((GameEventSchemas.PlayerBeExploded, body));
            EmitLocalHitCheckpoint(local);
        }

        private void StepCombatAndPickups(uint deltaMs)
        {
            BattleActor local = LocalActor;
            if (local == null) return;

            // 1. Flame hits were sampled once at the explosion instant before movement (CheckLocalFlameHit).

            // 2. Local pickup collection (blocked if Duck transformation cannot collect items).
            //    FUN_0060c518 runs from the DiffGrid handler only when the actor centre crosses into a new cell.
            bool localCanCollect = !TryGetTransformation(local.TransformationSceneId, out var localTd) || localTd.CanCollectItems;
            if (local.State == ActorLifeState.Active && localCanCollect && local.CrossedCellThisStep)
            {
                GridCell lc = local.CurrentCell;
                foreach (var pickup in Pickups)
                {
                    if (pickup.Hidden || pickup.Consumed || !pickup.Cell.Equals(lc)) continue;
                    pickup.Consumed = true;
                    ApplyPickupEffect(local, pickup.SceneId, pickup.Cell);
                    StepAudioCues |= BattleAudioCue.Pickup;
                    var itemMsg = new PlayerItemEventMessage
                    {
                        PlayerId = local.PlayerId,
                        ClientTime = ElapsedMs,
                        ItemId = pickup.SceneId,
                        PosX = (ushort)local.PosX,
                        PosY = (ushort)local.PosY
                    };
                    byte[] itemBody = itemMsg.Marshal();
                    if (LocalPlayerId == ArbitratorPlayerId)
                    {
                        OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerGetItem, itemBody));
                        OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerGetItem, itemBody));
                    }
                    else
                    {
                        OutgoingPeerEvents.Add((GameEventSchemas.RequestGetItem, itemBody));
                        OutgoingTcpEvents.Add((GameEventSchemas.RequestGetItem, itemBody));
                    }
                }
            }

            // 3. Contact rescue/kill with trapped actors: rule-1 producer 0060c148 tests both coordinate deltas
            //    strictly against 41.0, and only when the active actor crossed a cell boundary (server actor_state.go).
            if (local.State == ActorLifeState.Active && local.CrossedCellThisStep)
            {
                foreach (var other in Actors)
                {
                    if (other.PlayerId == local.PlayerId || other.State != ActorLifeState.Trapped) continue;
                    if (IsNativeContact(local, other))
                    {
                        var inter = new PlayerInteractionMessage
                        {
                            PlayerId = local.PlayerId,
                            ClientTime = ElapsedMs,
                            DestinationPlayerId = other.PlayerId,
                            PosX = (ushort)other.PosX,
                            PosY = (ushort)other.PosY
                        };
                        if (other.TeamId == local.TeamId)
                        {
                            other.State = ActorLifeState.Active;
                            other.TrappedElapsedMs = 0;
                            local.RescueCount++;
                            StepAudioCues |= BattleAudioCue.Rescued;
                            OutgoingPeerEvents.Add((GameEventSchemas.RequestSavePlayer, inter.Marshal()));
                        }
                        else
                        {
                            other.State = ActorLifeState.Dead;
                            if (Lifecycle == BattleLifecycleKind.TimedRespawn) other.RespawnAtMs = ElapsedMs + 3000;
                            local.KillCount++;
                            StepAudioCues |= BattleAudioCue.Eliminated;
                            if (IsOfflineSoloMode) ScatterDeathDrops(other);
                            OutgoingPeerEvents.Add((GameEventSchemas.RequestKillPlayer, inter.Marshal()));
                            OutgoingTcpEvents.Add((GameEventSchemas.RequestKillPlayer, inter.Marshal()));
                        }
                    }
                }
            }

            // 4. Trapped oxygen countdown -> Death (0x0FA7) + Death Drops
            if (local.State == ActorLifeState.Trapped)
            {
                local.TrappedElapsedMs += deltaMs;
                if (local.TrappedElapsedMs >= local.OxygenMs)
                {
                    local.State = ActorLifeState.Dead;
                    if (Lifecycle == BattleLifecycleKind.TimedRespawn) local.RespawnAtMs = ElapsedMs + 3000;
                    StepAudioCues |= BattleAudioCue.Eliminated;
                    var drops = ScatterDeathDrops(local);
                    var dieMsg = new PlayerDeathMessage
                    {
                        PlayerId = local.PlayerId,
                        ClientTime = ElapsedMs,
                        PosX = (ushort)local.PosX,
                        PosY = (ushort)local.PosY
                    };
                    foreach (var d in drops)
                        dieMsg.Items.Add(new GameItemCell { ItemId = d.SceneId, Row = (byte)d.Cell.Row, Column = (byte)d.Cell.Col });
                    byte[] body = dieMsg.Marshal();
                    OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerDie, body));
                    OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerDie, body));
                }
            }

            // 5. Boss / PVE NPC patrol AI, contact damage, flame hits -> PlayerBeHarmed (0x10F4) & NotifyPlayerDie (0x0FA7)
            StepBossPatrolAndCombat(deltaMs, local);

            // 6. Online mode objectives (Rule 3 Bun / Rule 13 Tank) & Arbitrator Match Conclusion (0x0FBB)
            if (!IsOfflineSoloMode)
            {
                StepOnlineObjectivesAndArbitratorConclusion();
            }
            else
            {
                // 7. Offline Solo Practice: simulate full combat/pickups/modes/settlement for bots & bosses
                StepOfflineBotsCombatAndSettlement(deltaMs);
            }
        }

        private void StepBossPatrolAndCombat(uint deltaMs, BattleActor local)
        {
            if (Bosses.Count == 0) return;
            bool runAi = IsOfflineSoloMode || LocalPlayerId == ArbitratorPlayerId;

            for (int i = 0; i < Bosses.Count; i++)
            {
                var boss = Bosses[i];
                if (!boss.Alive) continue;

                // Patrol toward nearest alive player on open cells
                if (runAi)
                {
                    BattleActor target = null;
                    int bestDist = int.MaxValue;
                    foreach (var a in Actors)
                    {
                        if (a.State == ActorLifeState.Dead) continue;
                        int d = Math.Abs(a.PosX - boss.PosX) + Math.Abs(a.PosY - boss.PosY);
                        if (d < bestDist) { bestDist = d; target = a; }
                    }
                    if (target != null && bestDist > 16)
                    {
                        int stepPx = Math.Max(1, (int)(85u * deltaMs / 1000u));
                        int dx = Math.Sign(target.PosX - boss.PosX);
                        int dy = Math.Sign(target.PosY - boss.PosY);
                        int tryX = boss.PosX + dx * stepPx;
                        int tryY = boss.PosY + dy * stepPx;
                        GridCell cx = new GridCell(boss.PosY / CellSizePixels, tryX / CellSizePixels);
                        GridCell cy = new GridCell(tryY / CellSizePixels, boss.PosX / CellSizePixels);
                        if (dx != 0 && Map.InBounds(cx.Row, cx.Col) && Map.GetCell(cx.Row, cx.Col).Collision == CellCollision.Open)
                            boss.PosX = Clamp(tryX, ActorHalfSizePixels, Map.Width * CellSizePixels - ActorHalfSizePixels);
                        else if (dy != 0 && Map.InBounds(cy.Row, cy.Col) && Map.GetCell(cy.Row, cy.Col).Collision == CellCollision.Open)
                            boss.PosY = Clamp(tryY, ActorHalfSizePixels, Map.Height * CellSizePixels - ActorHalfSizePixels);
                    }
                }

                // Boss contact traps local player if active & not invulnerable
                if (local != null && local.State == ActorLifeState.Active && !local.IsInvulnerable(ElapsedMs) &&
                    Math.Abs(local.PosX - boss.PosX) <= 24 && Math.Abs(local.PosY - boss.PosY) <= 24)
                {
                    if (local.IsTransformed)
                    {
                        EndTransformation(local, emitWire: !IsOfflineSoloMode);
                        StepAudioCues |= BattleAudioCue.Damage;
                    }
                    else
                    {
                        TrapLocalActor(local);
                    }
                }

                // Arbitrator casts server-configured Competitive Boss skills (0x1169: SlowGlue 1/10, Transform 3, Pirate/KickBomb 4..9/11..12)
                if (runAi && !boss.IsPve && boss.Skills.Count > 0 && ElapsedMs >= boss.NextSkillAtMs)
                {
                    boss.NextSkillAtMs = ElapsedMs + 6500;
                    uint rawSkill = boss.Skills[boss.SkillCursor % boss.Skills.Count];
                    boss.SkillCursor++;
                    if (rawSkill > 0)
                    {
                        var skMsg = new NpcUseSkillEventData
                        {
                            ObjectId = boss.BossId,
                            Time = ElapsedMs,
                            PosX = (ushort)Math.Max(0, boss.PosX),
                            PosY = (ushort)Math.Max(0, boss.PosY),
                            SkillId = (ushort)rawSkill
                        };
                        GridCell bc = boss.CurrentCell;
                        if (rawSkill == 1 || rawSkill == 10)
                        {
                            // Slow-glue wave near boss / players
                            foreach (var a in Actors)
                            {
                                if (a.State != ActorLifeState.Active) continue;
                                GridCell ac = a.CurrentCell;
                                if (Map.InBounds(ac.Row, ac.Col) && Map.GetCell(ac.Row, ac.Col).Collision == CellCollision.Open)
                                {
                                    PlaceFieldObject(43, boss.BossId, ac);
                                    skMsg.Items.Add((43u, (byte)ac.Row, (byte)ac.Col));
                                }
                            }
                        }
                        else if (rawSkill == 3)
                        {
                            // Great Nian timed transformation item grant
                            GridCell dropCell = FindOpenCellNear(bc.Row, bc.Col);
                            Pickups.Add(new FieldPickup { SceneId = 101u, Cell = dropCell, Hidden = false });
                            skMsg.Items.Add((101u, (byte)dropCell.Row, (byte)dropCell.Col));
                        }
                        else
                        {
                            // Pirate / KickBomb skill bomb barrage around boss
                            int[] dr = { -1, 1, 0, 0 };
                            int[] dc = { 0, 0, -1, 1 };
                            for (int d = 0; d < 4; d++)
                            {
                                GridCell tc = new GridCell(bc.Row + dr[d], bc.Col + dc[d]);
                                if (Map.InBounds(tc.Row, tc.Col) && Map.GetCell(tc.Row, tc.Col).Collision == CellCollision.Open && !HasBombAt(tc))
                                {
                                    Bombs.Add(new ActiveBomb
                                    {
                                        BombId = _nextBombId++, OwnerId = boss.BossId, Cell = tc,
                                        Power = Math.Max((byte)2, boss.Power), PlacedAtMs = ElapsedMs,
                                        ExplodeAtMs = ElapsedMs + 2200, RemoteOwned = false
                                    });
                                }
                            }
                        }
                        if (!IsOfflineSoloMode)
                        {
                            byte[] skBody = skMsg.Marshal();
                            OutgoingPeerEvents.Add((ModeEventSchemas.NotifyNpcUseSkill, skBody));
                            OutgoingTcpEvents.Add((ModeEventSchemas.NotifyNpcUseSkill, skBody));
                        }
                        StepAudioCues |= BattleAudioCue.BombPlace;
                    }
                }

                // Flame hit check on boss
                if (ElapsedMs - boss.LastDamagedMs < 600 || !HasFlameAt(boss.CurrentCell)) continue;
                boss.LastDamagedMs = ElapsedMs;
                ushort loss = boss.MaxHp <= 100 ? (ushort)1 : (ushort)500;
                boss.Hp = Math.Max(0, boss.Hp - loss);
                StepAudioCues |= BattleAudioCue.Damage;
                bool canReportBoss = IsOfflineSoloMode || boss.IsPve || LocalPlayerId == ArbitratorPlayerId;
                if (!boss.IsPve && !IsOfflineSoloMode && LocalPlayerId == ArbitratorPlayerId)
                {
                    var harmed = new EntityHarmedEventData
                    {
                        ObjectId = boss.BossId, Time = ElapsedMs,
                        PosX = (ushort)Math.Max(0, boss.PosX), PosY = (ushort)Math.Max(0, boss.PosY),
                        IsAvatar = false, LossHp = loss
                    };
                    byte[] hBody = harmed.Marshal();
                    OutgoingPeerEvents.Add((ModeEventSchemas.PlayerBeHarmed, hBody));
                    OutgoingTcpEvents.Add((ModeEventSchemas.PlayerBeHarmed, hBody));

                    // Non-lethal hit: Arbitrator drops a mid-fight Boss item via 0x116B (server RecordBossSceneDrops)
                    if (boss.Hp > 0 && boss.DropItemIds.Count > 1)
                    {
                        uint hitDrop = boss.DropItemIds[0];
                        boss.DropItemIds.RemoveAt(0);
                        GridCell dc = FindOpenCellNear(boss.CurrentCell.Row, boss.CurrentCell.Col);
                        Pickups.Add(new FieldPickup { SceneId = hitDrop, Cell = dc, Hidden = false });
                        var dropMsg = new NpcDropItemEventData
                        {
                            ObjectId = boss.BossId,
                            PosX = (ushort)Math.Max(0, boss.PosX),
                            PosY = (ushort)Math.Max(0, boss.PosY)
                        };
                        dropMsg.Items.Add((hitDrop, (byte)dc.Row, (byte)dc.Col));
                        byte[] dropBody = dropMsg.Marshal();
                        OutgoingPeerEvents.Add((ModeEventSchemas.NotifyNpcDropItem, dropBody));
                        OutgoingTcpEvents.Add((ModeEventSchemas.NotifyNpcDropItem, dropBody));
                    }
                }
                if (boss.Hp <= 0)
                {
                    boss.Alive = false;
                    StepAudioCues |= BattleAudioCue.Eliminated;
                    ushort deathId = boss.ReportDeathId != 0 ? boss.ReportDeathId : boss.BossId;
                    var die = new PlayerDeathMessage
                    {
                        PlayerId = deathId, ClientTime = ElapsedMs,
                        PosX = (ushort)Math.Max(0, boss.PosX), PosY = (ushort)Math.Max(0, boss.PosY)
                    };
                    int scatterCount = Math.Min(4, boss.DropItemIds.Count);
                    for (int k = 0; k < scatterCount; k++)
                    {
                        uint dropId = boss.DropItemIds[k];
                        GridCell dc = FindOpenCellNear(boss.CurrentCell.Row + (k % 2), boss.CurrentCell.Col + (k / 2));
                        Pickups.Add(new FieldPickup { SceneId = dropId, Cell = dc, Hidden = false });
                        die.Items.Add(new GameItemCell { ItemId = dropId, Row = (byte)dc.Row, Column = (byte)dc.Col });
                    }
                    if (!IsOfflineSoloMode && canReportBoss)
                    {
                        byte[] dieBody = die.Marshal();
                        OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerDie, dieBody));
                        OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerDie, dieBody));
                    }
                }
            }

            // Online PVE Adventure Doorway activation & auto-trigger when all stage NPCs are cleared
            if (!IsOfflineSoloMode && Bosses.Count > 0 && Bosses.TrueForAll(b => b.IsPve && !b.Alive))
            {
                if (!AdventureDoorwayActive)
                {
                    AdventureDoorwayActive = true;
                    AdventureDoorwayCell = FindOpenCellNear(0, Map.Width / 2);
                    if (local != null && AdventureDoorwayCell.Equals(local.CurrentCell))
                        AdventureDoorwayCell = FindOpenCellNear(Map.Height - 1, Map.Width / 2);
                }
                if (!AdventureDoorwayTriggered && local != null && local.State == ActorLifeState.Active && local.CurrentCell.Equals(AdventureDoorwayCell))
                {
                    AdventureDoorwayTriggered = true;
                }
            }
        }

        private GridCell FindOpenCellNear(int targetRow, int targetCol)
        {
            int r0 = Clamp(targetRow, 0, Math.Max(0, Map.Height - 1));
            int c0 = Clamp(targetCol, 0, Math.Max(0, Map.Width - 1));
            if (Map.InBounds(r0, c0) && Map.GetCell(r0, c0).Collision == CellCollision.Open)
                return new GridCell(r0, c0);
            int maxDist = Math.Max(Map.Width, Map.Height);
            for (int dist = 1; dist <= maxDist; dist++)
            {
                for (int r = Math.Max(0, r0 - dist); r <= Math.Min(Map.Height - 1, r0 + dist); r++)
                {
                    for (int c = Math.Max(0, c0 - dist); c <= Math.Min(Map.Width - 1, c0 + dist); c++)
                    {
                        if (Math.Abs(r - r0) + Math.Abs(c - c0) == dist && Map.GetCell(r, c).Collision == CellCollision.Open)
                            return new GridCell(r, c);
                    }
                }
            }
            return new GridCell(r0, c0);
        }

        private void StepOnlineObjectivesAndArbitratorConclusion()
        {
            BattleActor local = LocalActor;
            if (local != null && local.State == ActorLifeState.Active)
            {
                // Online Rule 3 (Bun) & Rule 6 (Sculpture): pickup & deposit (Arbitrator emits 0x0FB7/0x0FB9 directly; non-arbitrator sends 0x0FB6/0x0FB8)
                if (NativeRule == 3 || NativeRule == 6)
                {
                    GridCell bunCell = Map.ObjectiveCells.Count > 0 ? Map.ObjectiveCells[0] : OfflineBunCell;
                    bool isArb = LocalPlayerId == ArbitratorPlayerId;
                    if (BunCarrierPlayerId == 0 && local.CurrentCell.Equals(bunCell))
                    {
                        BunCarrierPlayerId = local.PlayerId;
                        BunTeamId = local.TeamId;
                        StepAudioCues |= BattleAudioCue.Pickup;
                        var ev = new BunActionEventData
                        {
                            PlayerId = local.PlayerId, ClientTime = ElapsedMs,
                            PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY),
                            BunId = 1, BunTeamId = local.TeamId
                        };
                        byte[] payload = ev.Marshal();
                        ushort schema = isArb ? ModeEventSchemas.NotifyPlayerGetBun : ModeEventSchemas.RequestGetBun;
                        if (isArb) _seenBunActions.Add((ModeEventSchemas.NotifyPlayerGetBun, local.PlayerId, ElapsedMs));
                        OutgoingPeerEvents.Add((schema, payload));
                        OutgoingTcpEvents.Add((schema, payload));
                    }
                    else if (BunCarrierPlayerId == local.PlayerId)
                    {
                        GridCell home = local.SpawnCell;
                        if (Math.Abs(local.CurrentCell.Row - home.Row) + Math.Abs(local.CurrentCell.Col - home.Col) <= 2)
                        {
                            BunCarrierPlayerId = 0;
                            TeamBunScores.TryGetValue(local.TeamId, out int sc);
                            TeamBunScores[local.TeamId] = sc + 1;
                            StepAudioCues |= BattleAudioCue.BunDelivery;
                            var ev = new BunActionEventData
                            {
                                PlayerId = local.PlayerId, ClientTime = ElapsedMs,
                                PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY),
                                BunId = 1, BunTeamId = local.TeamId
                            };
                            byte[] payload = ev.Marshal();
                            ushort schema = isArb ? ModeEventSchemas.NotifyPlayerPutBun : ModeEventSchemas.RequestPutBun;
                            if (isArb) _seenBunActions.Add((ModeEventSchemas.NotifyPlayerPutBun, local.PlayerId, ElapsedMs));
                            OutgoingPeerEvents.Add((schema, payload));
                            OutgoingTcpEvents.Add((schema, payload));
                        }
                    }
                }

                // Online Rule 13: Tank Base flame hit report (0x15B3)
                if (NativeRule == 13 && ElapsedMs - _lastOnlineBaseDamageMs >= 600)
                {
                    GridCell b1 = Map.ObjectiveCells.Count >= 1 ? Map.ObjectiveCells[0] : new GridCell(1, 1);
                    GridCell b2 = Map.ObjectiveCells.Count >= 2 ? Map.ObjectiveCells[1] : new GridCell(Map.Height - 2, Map.Width - 2);
                    if (HasFlameAt(b1) && local.TeamId != 1)
                    {
                        _lastOnlineBaseDamageMs = ElapsedMs;
                        TankBaseHpByTeam.TryGetValue(1, out int hp);
                        TankBaseHpByTeam[1] = Math.Max(0, (hp == 0 ? 1000 : hp) - 50);
                        var ev = new TankBaseHpEventData { PlayerId = local.PlayerId, Time = ElapsedMs, TeamId = 1, ChangeHp = -50 };
                        OutgoingTcpEvents.Add((ModeEventSchemas.RequestTankBaseHp, ev.Marshal()));
                    }
                    else if (HasFlameAt(b2) && local.TeamId != 2)
                    {
                        _lastOnlineBaseDamageMs = ElapsedMs;
                        TankBaseHpByTeam.TryGetValue(2, out int hp);
                        TankBaseHpByTeam[2] = Math.Max(0, (hp == 0 ? 1000 : hp) - 50);
                        var ev = new TankBaseHpEventData { PlayerId = local.PlayerId, Time = ElapsedMs, TeamId = 2, ChangeHp = -50 };
                        OutgoingTcpEvents.Add((ModeEventSchemas.RequestTankBaseHp, ev.Marshal()));
                    }
                }
            }

            // Arbitrator-owned match conclusion for Rules 3, 4, 5, 6, 7, 8, 13 (server mapdata/catalog.go: CompetitiveConclusionNativeArbitrator)
            bool arbitratorOwned = NativeRule == 3 || NativeRule == 4 || NativeRule == 5 || NativeRule == 6 || NativeRule == 7 || NativeRule == 8 || NativeRule == 13;
            if (!arbitratorOwned || LocalPlayerId != ArbitratorPlayerId || _arbitratorGameOverSent) return;

            byte winTeam = 0;
            bool shouldConclude = ElapsedMs >= RoundDurationMs;

            if (NativeRule == 3)
            {
                foreach (var kv in TeamBunScores)
                    if (kv.Value >= 3) { winTeam = kv.Key; shouldConclude = true; break; }
            }
            else if (NativeRule == 7 || NativeRule == 8)
            {
                var aliveTeams = new HashSet<byte>();
                foreach (var a in Actors) if (a.State != ActorLifeState.Dead) aliveTeams.Add(a.TeamId);
                if (aliveTeams.Count <= 1)
                {
                    shouldConclude = true;
                    if (aliveTeams.Count == 1) foreach (var t in aliveTeams) winTeam = t;
                }
            }
            else if (NativeRule == 6 || NativeRule == 13)
            {
                if (TankBaseHpByTeam.TryGetValue(1, out int h1) && h1 <= 0) { winTeam = 2; shouldConclude = true; }
                else if (TankBaseHpByTeam.TryGetValue(2, out int h2) && h2 <= 0) { winTeam = 1; shouldConclude = true; }
            }

            if (!shouldConclude) return;
            if (winTeam == 0 && ElapsedMs >= RoundDurationMs)
            {
                // Tie-break by Bun score, TreasureScore, or KillCount
                int bestScore = -1;
                bool tied = false;
                var teamScore = new Dictionary<byte, int>();
                foreach (var a in Actors)
                {
                    teamScore.TryGetValue(a.TeamId, out int cur);
                    teamScore[a.TeamId] = cur + (int)a.TreasureScore * 10 + a.KillCount * 5;
                }
                foreach (var kv in TeamBunScores)
                {
                    teamScore.TryGetValue(kv.Key, out int cur);
                    teamScore[kv.Key] = cur + kv.Value * 100;
                }
                foreach (var kv in teamScore)
                {
                    if (kv.Value > bestScore) { bestScore = kv.Value; winTeam = kv.Key; tied = false; }
                    else if (kv.Value == bestScore) tied = true;
                }
                if (tied) winTeam = 0;
            }

            _arbitratorGameOverSent = true;
            var over = new GameOverData { Time = ElapsedMs, GameMode = (byte)NativeRule };
            foreach (var a in Actors)
            {
                GameResultCode res = winTeam == 0 ? GameResultCode.Draw : (a.TeamId == winTeam ? GameResultCode.Win : GameResultCode.Loss);
                var entry = new GameResultEntry { PlayerId = a.PlayerId, Result = res, Point = 0, Remark = (uint)a.KillCount };
                entry.Fields.Add(((uint)a.KillCount, (uint)(a.KillCount * 100)));
                entry.Fields.Add(((uint)a.RescueCount, (uint)(a.RescueCount * 80)));
                entry.Fields.Add((a.MatchSugar + a.TreasureScore, a.MatchSugar + a.TreasureScore));
                over.Results.Add(entry);
            }
            OutgoingTcpEvents.Add((GameEventSchemas.NotifyGameOver, over.Marshal()));
            // The conclusion is final: no further scene update (heartbeat, explosion, ...) may trail GAME_OVER.
            IsFinished = true;
        }

        private List<FieldPickup> ScatterDeathDrops(BattleActor victim)
        {
            var sceneIds = new List<uint>(16);
            for (int i = 0; i < 3; i++)
            {
                int cnt = Clamp(victim.BasicPickupDelta[i], 0, 10);
                for (int k = 0; k < cnt && sceneIds.Count < 16; k++) sceneIds.Add((uint)(i + 1));
                victim.BasicPickupDelta[i] = 0;
            }
            var actionMap = new (uint actionId, uint sceneId)[] { (41, 21), (42, 23), (63, 24), (43, 25), (44, 27), (64, 28) };
            foreach (var (aid, sid) in actionMap)
            {
                int cnt = victim.GetHeldActionCount(aid);
                for (int k = 0; k < cnt && sceneIds.Count < 16; k++) sceneIds.Add(sid);
            }
            victim.TrapCount = victim.BananaCount = victim.GlueCount = victim.DartCount = victim.AxeCount = victim.NeedleCount = victim.RemoteDetonatorCount = 0;
            if (sceneIds.Count == 0) return new List<FieldPickup>();

            var openCells = new List<GridCell>();
            for (int r = 0; r < Map.Height; r++)
            {
                for (int c = 0; c < Map.Width; c++)
                {
                    var gc = new GridCell(r, c);
                    if (Map.GetCell(r, c).Collision != CellCollision.Open) continue;
                    if (HasBombAt(gc) || Pickups.Exists(p => !p.Consumed && p.Cell.Equals(gc))) continue;
                    openCells.Add(gc);
                }
            }
            var drops = new List<FieldPickup>();
            for (int i = 0; i < sceneIds.Count && openCells.Count > 0; i++)
            {
                _deathDropRng += 0x9E3779B97F4A7C15UL;
                ulong z = _deathDropRng;
                z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                int idx = (int)((z ^ (z >> 31)) % (ulong)openCells.Count);
                GridCell cell = openCells[idx];
                openCells.RemoveAt(idx);
                var fp = new FieldPickup { SceneId = sceneIds[i], Cell = cell, Hidden = false };
                Pickups.Add(fp);
                drops.Add(fp);
            }
            return drops;
        }

        private void StepOfflineBotsCombatAndSettlement(uint deltaMs)
        {
            // Offline Bots: also apply NativeDurability (Rules 7/8) for bots!
            foreach (var actor in Actors)
            {
                if (actor.IsLocal || actor.State == ActorLifeState.Dead) continue;
                if (actor.State == ActorLifeState.Active && !actor.IsInvulnerable(ElapsedMs) && HasImpactingFlameAt(actor.CurrentCell))
                {
                    if (Lifecycle == BattleLifecycleKind.NativeDurability && actor.NativeHitPoints > 0)
                    {
                        actor.NativeHitPoints--;
                        actor.ShieldActiveUntilMs = ElapsedMs + 1500;
                        if (actor.NativeHitPoints == 0) { actor.State = ActorLifeState.Dead; ScatterDeathDrops(actor); }
                    }
                    else
                    {
                        actor.State = ActorLifeState.Trapped;
                        actor.TrappedElapsedMs = 0;
                        actor.Moving = false;
                        ClearMovementStatus(actor);
                        actor.Facing = BattleDirection.Down;
                    }
                }
                if (actor.State == ActorLifeState.Active && actor.CrossedCellThisStep)
                {
                    GridCell ac = actor.CurrentCell;
                    bool botCanCollect = !TryGetTransformation(actor.TransformationSceneId, out var botTd) || botTd.CanCollectItems;
                    foreach (var p in Pickups)
                    {
                        if (botCanCollect && !p.Hidden && !p.Consumed && p.Cell.Equals(ac))
                        {
                            p.Consumed = true;
                            ApplyPickupEffect(actor, p.SceneId, p.Cell);
                        }
                    }
                    foreach (var other in Actors)
                    {
                        if (other.PlayerId == actor.PlayerId || other.State != ActorLifeState.Trapped) continue;
                        if (IsNativeContact(actor, other))
                        {
                            if (other.TeamId == actor.TeamId) { other.State = ActorLifeState.Active; other.TrappedElapsedMs = 0; actor.RescueCount++; }
                            else { other.State = ActorLifeState.Dead; actor.KillCount++; ScatterDeathDrops(other); }
                        }
                    }
                }
                else if (actor.State == ActorLifeState.Trapped)
                {
                    actor.TrappedElapsedMs += deltaMs;
                    if (actor.TrappedElapsedMs >= actor.OxygenMs) { actor.State = ActorLifeState.Dead; ScatterDeathDrops(actor); }
                }
            }

            // Offline Boss Raid AI: patrol & cast periodic cross-flame skills
            if (OfflineMode == OfflinePracticeMode.BossRaid)
            {
                if (ElapsedMs >= _offlineBossSkillNextMs)
                {
                    _offlineBossSkillNextMs = ElapsedMs + 5500;
                    foreach (var b in Bosses)
                    {
                        if (!b.Alive) continue;
                        b.SpeechText = "灵焰焚天！";
                        b.SpeechExpireMs = ElapsedMs + 2400;
                        GridCell bc = b.CurrentCell;
                        for (int s = -2; s <= 2; s++)
                        {
                            var hCell = new GridCell(bc.Row, bc.Col + s);
                            var vCell = new GridCell(bc.Row + s, bc.Col);
                            if (Map.InBounds(hCell.Row, hCell.Col) && Map.GetCell(hCell.Row, hCell.Col).Collision == CellCollision.Open) AddFlame(hCell, b.BossId);
                            if (Map.InBounds(vCell.Row, vCell.Col) && Map.GetCell(vCell.Row, vCell.Col).Collision == CellCollision.Open) AddFlame(vCell, b.BossId);
                        }
                        StepAudioCues |= BattleAudioCue.Wave;
                    }
                }
                if (AllBossesDefeated || (LocalActor != null && LocalActor.State == ActorLifeState.Dead) || ElapsedMs >= RoundDurationMs)
                {
                    ConcludeOfflineMatch(AllBossesDefeated ? (byte)1 : (byte)9);
                    return;
                }
                return;
            }

            // Offline Bun Capture mode: grab center bun -> return to corner base to score (first to 3 wins)
            if (OfflineMode == OfflinePracticeMode.BunCapture)
            {
                if (BunCarrierPlayerId != 0)
                {
                    var carrier = GetActor(BunCarrierPlayerId);
                    if (carrier == null || carrier.State != ActorLifeState.Active)
                    {
                        BunCarrierPlayerId = 0;
                    }
                    else
                    {
                        GridCell homeBase = carrier.TeamId == 1 ? new GridCell(0, 0) : new GridCell(Map.Height - 1, Map.Width - 1);
                        if (Math.Abs(carrier.CurrentCell.Row - homeBase.Row) + Math.Abs(carrier.CurrentCell.Col - homeBase.Col) <= 2)
                        {
                            BunCarrierPlayerId = 0;
                            TeamBunScores.TryGetValue(carrier.TeamId, out int sc);
                            TeamBunScores[carrier.TeamId] = sc + 1;
                            StepAudioCues |= BattleAudioCue.BunDelivery;
                            if (sc + 1 >= 3) { ConcludeOfflineMatch(carrier.TeamId); return; }
                        }
                    }
                }
                else
                {
                    foreach (var a in Actors)
                    {
                        if (a.State == ActorLifeState.Active && a.CurrentCell.Equals(OfflineBunCell))
                        {
                            BunCarrierPlayerId = a.PlayerId;
                            BunTeamId = a.TeamId;
                            StepAudioCues |= BattleAudioCue.Pickup;
                            break;
                        }
                    }
                }
            }

            // Offline Sculpture/Base Defense: flames near top-left (Team 1) or bottom-right (Team 2) damage enemy base
            if (OfflineMode == OfflinePracticeMode.SculptureDefense)
            {
                var base1 = new GridCell(1, 1);
                var base2 = new GridCell(Map.Height - 2, Map.Width - 2);
                if (HasFlameAt(base1) && TankBaseHpByTeam.TryGetValue(1, out int hp1) && hp1 > 0)
                {
                    TankBaseHpByTeam[1] = Math.Max(0, hp1 - 10);
                    StepAudioCues |= BattleAudioCue.Damage;
                }
                if (HasFlameAt(base2) && TankBaseHpByTeam.TryGetValue(2, out int hp2) && hp2 > 0)
                {
                    TankBaseHpByTeam[2] = Math.Max(0, hp2 - 10);
                    StepAudioCues |= BattleAudioCue.Damage;
                }
                if (TankBaseHpByTeam.TryGetValue(1, out int c1) && c1 <= 0) { ConcludeOfflineMatch(2); return; }
                if (TankBaseHpByTeam.TryGetValue(2, out int c2) && c2 <= 0) { ConcludeOfflineMatch(1); return; }
            }

            // Offline Machine Dodge: spawn periodic machine bomb barrages
            if (OfflineMode == OfflinePracticeMode.MachineDodge && ElapsedMs >= _offlineMachineWaveNextMs)
            {
                _offlineMachineWaveNextMs = ElapsedMs + 5000;
                int placed = 0;
                for (int tries = 0; tries < 20 && placed < 4; tries++)
                {
                    _deathDropRng += 0x9E3779B97F4A7C15UL;
                    int rr = (int)(_deathDropRng % (ulong)Map.Height);
                    int cc = (int)((_deathDropRng >> 16) % (ulong)Map.Width);
                    var gc = new GridCell(rr, cc);
                    if (Map.GetCell(rr, cc).Collision == CellCollision.Open && !HasBombAt(gc))
                    {
                        Bombs.Add(new ActiveBomb
                        {
                            BombId = _nextBombId++, OwnerId = 999, Cell = gc, Power = 3,
                            PlacedAtMs = ElapsedMs, ExplodeAtMs = ElapsedMs + 2200, RemoteOwned = false
                        });
                        placed++;
                    }
                }
                if (placed > 0) StepAudioCues |= BattleAudioCue.Wave;
            }

            // Determine match end if <= 1 team remains alive or time elapsed
            var aliveTeams = new HashSet<byte>();
            foreach (var a in Actors) if (a.State != ActorLifeState.Dead) aliveTeams.Add(a.TeamId);
            if (aliveTeams.Count <= 1 || ElapsedMs >= RoundDurationMs)
            {
                byte winTeam = 0;
                if (aliveTeams.Count == 1)
                    foreach (var t in aliveTeams) winTeam = t;
                ConcludeOfflineMatch(winTeam);
            }
        }

        private void ConcludeOfflineMatch(byte winTeam)
        {
            IsFinished = true;
            var over = new GameOverData { Time = ElapsedMs, GameMode = (byte)OfflineMode };
            foreach (var a in Actors)
            {
                GameResultCode code = winTeam == 0
                    ? GameResultCode.Draw
                    : (a.TeamId == winTeam ? GameResultCode.Win : GameResultCode.Loss);
                var entry = new GameResultEntry
                {
                    PlayerId = a.PlayerId,
                    Result = code,
                    Point = (uint)(code == GameResultCode.Win ? 200 : (code == GameResultCode.Draw ? 50 : 20)),
                    Remark = (uint)a.KillCount
                };
                entry.Fields.Add(((uint)a.KillCount, (uint)(a.KillCount * 100)));
                entry.Fields.Add(((uint)a.RescueCount, (uint)(a.RescueCount * 80)));
                entry.Fields.Add((a.MatchSugar, a.MatchSugar));
                over.Results.Add(entry);
            }
            OfflineSettlement = over;
        }

        public void ApplyRemoteMessage(ushort senderPlayerId, uint schemaId, byte[] body)
        {
            if (senderPlayerId == LocalPlayerId) return;

            switch (schemaId)
            {
                case GameEventSchemas.PlayerMove:
                    var move = PlayerMoveMessage.Parse(body);
                    foreach (var entry in move.Entries)
                    {
                        BattleActor actor = GetActor(entry.PlayerId);
                        if (actor == null || actor.IsLocal) continue;
                        var m = entry.Move;
                        ObservePeerClock(entry.PlayerId, m.TimeStamp);
                        ReconcileRemoteMovementPath(actor, new NativeRemoteMove
                        {
                            Sequence = m.Sequence,
                            TimeMs = m.TimeStamp,
                            CurrentX = m.CurrentPosX,
                            CurrentY = m.CurrentPosY,
                            CornerX = m.CornerPosX,
                            CornerY = m.CornerPosY,
                            EndX = m.EndPosX,
                            EndY = m.EndPosY,
                            Direction = FromNativeWalkByte(m.WalkAndDirection),
                            Speed = m.Speed,
                            Moving = (m.WalkAndDirection & 0x10) != 0,
                            Forced = (m.WalkAndDirection & 0x20) != 0
                        });
                    }
                    break;

                case GameEventSchemas.PlayerUseBomb:
                case GameEventSchemas.NotifyPlayerUseBomb:
                {
                    var placed = PlayerUseBombMessage.Parse(body);
                    var key = (placed.PlayerId, placed.ClientTime, placed.Row, placed.Column);
                    if (!_seenRemoteBombs.Add(key)) return;
                    if (!Map.InBounds(placed.Row, placed.Column)) return;
                    // The remote 0x0FA3 consumer (FUN_006084bf) does not repeat the occupancy check, and the fuse runs
                    // on the shared scene clock from the producer's ClientTime. Clamp only clearly impossible clocks.
                    uint nativeExplodeAt = placed.ClientTime + BombFuseMs + 1;
                    uint explodeAt = Math.Max(ElapsedMs, Math.Min(nativeExplodeAt, ElapsedMs + BombFuseMs + 1));
                    Bombs.Add(new ActiveBomb
                    {
                        BombId = _nextBombId++,
                        OwnerId = placed.PlayerId,
                        Cell = new GridCell(placed.Row, placed.Column),
                        // PLAYER_USE_BOMB carries the blast reach plus one.
                        Power = (byte)Math.Max(1, Math.Min(255, (int)placed.Power - 1)),
                        PlacedAtMs = placed.ClientTime,
                        ExplodeAtMs = explodeAt,
                        RemoteOwned = true
                    });
                    SyncNativeBombLinks();
                    break;
                }

                case GameEventSchemas.NotifyBombExplode:
                {
                    var exploded = BombExplodeMessage.Parse(body);
                    foreach (var b in exploded.Bombs)
                    {
                        // Every bubble on the exploded cross is cleared (exploded or destroyed) exactly as on the arbitrator.
                        for (int i = Bombs.Count - 1; i >= 0; i--)
                        {
                            var bc = Bombs[i].Cell;
                            bool onColumn = bc.Col == b.Column && bc.Row >= b.RowMin && bc.Row <= b.RowMax;
                            bool onRow = bc.Row == b.Row && bc.Col >= b.ColumnMin && bc.Col <= b.ColumnMax;
                            if (onColumn || onRow) Bombs.RemoveAt(i);
                        }
                        for (int r = b.RowMin; r <= b.RowMax; r++) AddFlame(new GridCell(r, b.Column), b.PlayerId);
                        for (int c = b.ColumnMin; c <= b.ColumnMax; c++)
                            if (c != b.Column) AddFlame(new GridCell(b.Row, c), b.PlayerId);
                    }
                    bool brokeWall = false;
                    foreach (var me in exploded.MapElems)
                    {
                        if (!Map.InBounds(me.Row, me.Column)) continue;
                        BeginMapRetirement(me.Row, me.Column);
                        brokeWall = true;
                    }
                    foreach (var it in exploded.Items)
                    {
                        foreach (var p in Pickups)
                            if (!p.Hidden && !p.Consumed && p.Cell.Row == it.Row && p.Cell.Col == it.Column)
                                p.Consumed = true;
                    }
                    SyncNativeBombLinks();
                    StepAudioCues |= BattleAudioCue.BombExplode;
                    if (brokeWall) StepAudioCues |= BattleAudioCue.WoodBreak;
                    break;
                }

                case GameEventSchemas.PlayerBeExploded:
                case GameEventSchemas.NotifyPlayerExploded:
                    var hit = PlayerExplodedMessage.Parse(body);
                    var hitActor = GetActor(hit.PlayerId);
                    if (hitActor != null && hitActor.State == ActorLifeState.Active)
                    {
                        // resetActorOnHit: stop path playback, clear the movement modifier and face down.
                        StopRemoteMotion(hitActor);
                        hitActor.State = ActorLifeState.Trapped;
                        hitActor.TrappedElapsedMs = 0;
                        hitActor.Moving = false;
                        hitActor.MovementStatus = MovementStatusKind.None;
                        hitActor.MovementStatusExpiresAtMs = 0;
                        hitActor.Facing = BattleDirection.Down;
                        hitActor.PosX = hit.PosX;
                        hitActor.PosY = hit.PosY;
                    }
                    break;

                case GameEventSchemas.NotifyPlayerSaved:
                case GameEventSchemas.RequestSavePlayer:
                    var saved = PlayerInteractionMessage.Parse(body);
                    var savedActor = GetActor(saved.DestinationPlayerId);
                    if (savedActor != null && savedActor.State == ActorLifeState.Trapped)
                    {
                        savedActor.State = ActorLifeState.Active;
                        savedActor.TrappedElapsedMs = 0;
                    }
                    break;

                case GameEventSchemas.RequestKillPlayer:
                case GameEventSchemas.NotifyPlayerKilled:
                    var killed = PlayerInteractionMessage.Parse(body.Length >= 12 ? SubSlice(body, 0, 12) : body);
                    var deadActor = GetActor(killed.DestinationPlayerId);
                    if (deadActor != null) deadActor.State = ActorLifeState.Dead;
                    break;

                case GameEventSchemas.NotifyPlayerDie:
                    var died = PlayerDeathMessage.Parse(body);
                    var dActor = GetActor(died.PlayerId);
                    if (dActor != null) dActor.State = ActorLifeState.Dead;
                    foreach (var drop in died.Items)
                    {
                        var dc = new GridCell(drop.Row, drop.Column);
                        if (Map.InBounds(dc.Row, dc.Col) && drop.ItemId != 0)
                        {
                            Pickups.RemoveAll(p => !p.Consumed && p.Cell.Equals(dc));
                            Pickups.Add(new FieldPickup { SceneId = drop.ItemId, Cell = dc, Hidden = false });
                        }
                    }
                    break;

                case GameEventSchemas.RequestGetItem:
                {
                    var req = PlayerItemEventMessage.Parse(body);
                    if (LocalPlayerId == ArbitratorPlayerId)
                    {
                        GridCell gc = new GridCell(req.PosY / CellSizePixels, req.PosX / CellSizePixels);
                        foreach (var p in Pickups)
                        {
                            if (!p.Consumed && p.Cell.Equals(gc) && p.SceneId == req.ItemId)
                            {
                                p.Consumed = true;
                                break;
                            }
                        }
                        var reqGetter = GetActor(req.PlayerId);
                        if (reqGetter != null) ApplyPickupEffect(reqGetter, req.ItemId, gc);
                        byte[] relay = req.Marshal();
                        OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerGetItem, relay));
                        OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerGetItem, relay));
                    }
                    break;
                }

                case GameEventSchemas.NotifyPlayerGetItem:
                    var got = PlayerItemEventMessage.Parse(body);
                    var getter = GetActor(got.PlayerId);
                    if (getter != null)
                    {
                        GridCell gc = new GridCell(got.PosY / CellSizePixels, got.PosX / CellSizePixels);
                        foreach (var p in Pickups)
                        {
                            if (!p.Consumed && p.Cell.Equals(gc) && p.SceneId == got.ItemId)
                            {
                                p.Consumed = true;
                                break;
                            }
                        }
                        ApplyPickupEffect(getter, got.ItemId, gc);
                    }
                    break;

                case GameEventSchemas.NotifyGameOver:
                    IsFinished = true;
                    break;

                case ExtendedGameEventSchemas.RequestUseItem:
                case ExtendedGameEventSchemas.NotifyPlayerUseItem:
                {
                    var use = WorldUseItemEventData.Parse(body);
                    var uActor = GetActor(use.PlayerId);
                    if (uActor != null)
                    {
                        if (use.ItemId == 63 && uActor.State == ActorLifeState.Trapped)
                        {
                            uActor.State = ActorLifeState.Active;
                            uActor.TrappedElapsedMs = 0;
                            uActor.ShieldActiveUntilMs = ElapsedMs + 800;
                        }
                        else if (use.ItemId == 64)
                        {
                            foreach (var b in Bombs)
                                if (b.OwnerId == uActor.PlayerId && b.ExplodeAtMs > ElapsedMs)
                                    b.ExplodeAtMs = ElapsedMs;
                        }
                        else if (use.ItemId == 41 || use.ItemId == 42 || use.ItemId == 43)
                        {
                            var cell = new GridCell(use.PosY / CellSizePixels, use.PosX / CellSizePixels);
                            if (Map.InBounds(cell.Row, cell.Col))
                                PlaceFieldObject((byte)use.ItemId, uActor.PlayerId, cell);
                        }
                        else if (use.ItemId == 44 || use.ItemId == 46)
                        {
                            if (TryFindProjectileTarget(uActor, out GridCell tCell, out uint tBomb))
                            {
                                Projectiles.Add(new BattleProjectile
                                {
                                    Id = _nextProjectileId++, ActionId = (byte)use.ItemId, OwnerId = uActor.PlayerId,
                                    TargetBombId = tBomb, StartCell = uActor.CurrentCell, TargetCell = tCell,
                                    CreatedAtMs = ElapsedMs, ResolveAtMs = ElapsedMs + ActionProjectileFlightMs
                                });
                            }
                        }
                    }
                    break;
                }

                case ExtendedGameEventSchemas.RequestMoveBomb:
                case ExtendedGameEventSchemas.NotifyPlayerMoveBomb:
                {
                    var mb = MoveBombEventData.Parse(body);
                    var bomb = Bombs.Find(b => b.Cell.Row == mb.FromRow && b.Cell.Col == mb.FromCol);
                    if (bomb != null && Map.InBounds(mb.ToRow, mb.ToCol))
                    {
                        bomb.Cell = new GridCell(mb.ToRow, mb.ToCol);
                        bomb.FlightUntilMs = ElapsedMs + BombFlightMs;
                    }
                    break;
                }

                case ExtendedGameEventSchemas.RequestMoveMapElement:
                {
                    var me = MoveMapElementEventData.ParseRequest(body);
                    var (dr, dc) = DirectionDelta(FromNativeDirectionCode(me.Direction));
                    ApplyMapElementSlide(new GridCell(me.Row, me.Col), new GridCell(me.Row + dr, me.Col + dc));
                    break;
                }

                case ExtendedGameEventSchemas.NotifyMapElementMoved:
                {
                    var me = MoveMapElementEventData.ParseMoved(body);
                    var (dr, dc) = DirectionDelta(FromNativeDirectionCode(me.Direction));
                    ApplyMapElementSlide(new GridCell(me.Row, me.Col), new GridCell(me.Row + dr, me.Col + dc));
                    break;
                }

                case ExtendedGameEventSchemas.NotifyPlayerRelive:
                {
                    var rel = PlayerReliveEventData.Parse(body);
                    var rActor = GetActor(rel.PlayerId);
                    if (rActor != null)
                    {
                        StopRemoteMotion(rActor);
                        rActor.State = ActorLifeState.Active;
                        rActor.TrappedElapsedMs = 0;
                        rActor.PosX = rel.Col * CellSizePixels + CellSizePixels / 2;
                        rActor.PosY = rel.Row * CellSizePixels + CellSizePixels / 2;
                        rActor.PreviousPosX = rActor.PosX;
                        rActor.PreviousPosY = rActor.PosY;
                        rActor.TargetPosX = rActor.PosX;
                        rActor.TargetPosY = rActor.PosY;
                        rActor.NativePassActive = false;
                        rActor.NativePassCollisionValid = false;
                        rActor.ShieldActiveUntilMs = ElapsedMs + 2000;
                    }
                    break;
                }

                case GameEventSchemas.NotifyDispatchItem:
                {
                    var disp = DispatchItemEventData.Parse(body);
                    foreach (var it in disp.Items)
                    {
                        if (Map.InBounds(it.Row, it.Col))
                            Pickups.Add(new FieldPickup { SceneId = it.ItemId != 0 ? it.ItemId : it.ItemType, Cell = new GridCell(it.Row, it.Col), Hidden = false });
                    }
                    foreach (var dl in disp.DelayedItems)
                    {
                        if (dl.ItemId != 0)
                            ScheduledPickups.Add(new ScheduledPickup { SceneId = dl.ItemId, DueMs = dl.DispatchTime });
                    }
                    break;
                }

                case ExtendedGameEventSchemas.NotifyUseEmotion:
                {
                    var emo = UseEmotionEventData.Parse(body);
                    if (_uinToPlayerId.TryGetValue(emo.Uin, out ushort pid))
                    {
                        var eActor = GetActor(pid);
                        if (eActor != null)
                        {
                            eActor.ActiveEmotionId = emo.EmotionId;
                            eActor.EmotionExpireAtMs = ElapsedMs + 3000;
                        }
                    }
                    break;
                }

                case ModeEventSchemas.CreateNpcBoss:
                {
                    var spawned = CreateNpcBossEventData.Parse(body);
                    foreach (var b in spawned.Bosses)
                    {
                        GridCell spawn = FindOpenCellNear(
                            b.Row > 0 && b.Row < Map.Height ? b.Row : Map.Height / 2,
                            b.Col > 0 && b.Col < Map.Width ? b.Col : Map.Width / 2);
                        int maxHp = b.Hp > 0 ? b.Hp : 3000;
                        Bosses.RemoveAll(x => x.BossId == b.BossId);
                        var entity = new BattleBossEntity
                        {
                            BossId = b.BossId, ReportDeathId = b.BossId, RoleId = b.RoleId, TeamId = b.TeamId, Label = b.Label,
                            IsPve = false, Hp = maxHp, MaxHp = maxHp, Power = (byte)Math.Max(2, Math.Min(9, (int)b.Power)),
                            Alive = true, NextSkillAtMs = ElapsedMs + 5500,
                            PosX = spawn.Col * CellSizePixels + CellSizePixels / 2,
                            PosY = spawn.Row * CellSizePixels + CellSizePixels / 2
                        };
                        foreach (var drop in b.NormalItems)
                            if (drop.ItemId > 0) entity.DropItemIds.Add(drop.ItemId);
                        foreach (var sk in b.Skills)
                            if (sk > 0) entity.Skills.Add(sk);
                        Bosses.Add(entity);
                    }
                    break;
                }

                case ModeEventSchemas.CreatePveNpcBoss:
                {
                    var pve = CreatePveNpcBossEventData.Parse(body);
                    ushort nextObj = 30001;
                    int slot = 0;
                    GridCell localCell = LocalActor != null ? LocalActor.CurrentCell : new GridCell(0, 0);
                    foreach (var g in pve.Groups)
                    {
                        for (int k = 0; k < g.BossCount; k++)
                        {
                            int tryR = Math.Min(Map.Height - 2, 2 + (slot * 2) % Math.Max(1, Map.Height - 3));
                            int tryC = Math.Min(Map.Width - 2, 2 + (slot * 3) % Math.Max(1, Map.Width - 3));
                            GridCell spawn = FindOpenCellNear(tryR, tryC);
                            if (Math.Abs(spawn.Row - localCell.Row) + Math.Abs(spawn.Col - localCell.Col) <= 2)
                                spawn = FindOpenCellNear(Map.Height - 1 - localCell.Row, Map.Width - 1 - localCell.Col);
                            slot++;
                            ushort id = nextObj++;
                            var bEntity = new BattleBossEntity
                            {
                                BossId = id, ReportDeathId = g.BossId, RoleId = (byte)(1 + (g.BossId % 4)), TeamId = 9, Label = g.BossId,
                                IsPve = true, Hp = 1500, MaxHp = 1500, Alive = true,
                                PosX = spawn.Col * CellSizePixels + CellSizePixels / 2,
                                PosY = spawn.Row * CellSizePixels + CellSizePixels / 2
                            };
                            foreach (var drop in g.NormalItems)
                                if (drop.ItemId > 0) bEntity.DropItemIds.Add(drop.ItemId);
                            Bosses.Add(bEntity);
                        }
                    }
                    break;
                }

                case ModeEventSchemas.PlayerBeHarmed:
                {
                    var h = EntityHarmedEventData.Parse(body);
                    var boss = Bosses.Find(x => x.BossId == h.ObjectId);
                    if (boss != null && boss.Alive)
                    {
                        int dmg = h.LossHp > 0 ? h.LossHp : (boss.MaxHp <= 100 ? 1 : 500);
                        boss.Hp = Math.Max(0, boss.Hp - dmg);
                        if (boss.Hp <= 0) boss.Alive = false;
                        StepAudioCues |= BattleAudioCue.Damage;
                    }
                    else
                    {
                        var harmedActor = GetActor(h.ObjectId);
                        if (harmedActor != null && harmedActor.State != ActorLifeState.Dead)
                        {
                            if (harmedActor.NativeHitPoints > 0) harmedActor.NativeHitPoints--;
                            harmedActor.ShieldActiveUntilMs = ElapsedMs + 1500;
                            StepAudioCues |= BattleAudioCue.Damage;
                            if (Lifecycle == BattleLifecycleKind.NativeDurability && harmedActor.NativeHitPoints == 0)
                                harmedActor.State = ActorLifeState.Dead;
                        }
                    }
                    break;
                }

                case ModeEventSchemas.NotifyNpcUseSkill:
                {
                    var sk = NpcUseSkillEventData.Parse(body);
                    foreach (var it in sk.Items)
                    {
                        if (Map.InBounds(it.row, it.col))
                            AddFlame(new GridCell(it.row, it.col), sk.ObjectId);
                    }
                    break;
                }

                case ModeEventSchemas.NotifyNpcTalk:
                {
                    var talk = NpcTalkEventData.Parse(body);
                    var boss = Bosses.Find(x => x.BossId == talk.ObjectId);
                    if (boss != null) { boss.SpeechText = talk.Words; boss.SpeechExpireMs = ElapsedMs + 3500; }
                    break;
                }

                case ModeEventSchemas.RequestGetBun:
                {
                    var bun = BunActionEventData.Parse(body);
                    if (LocalPlayerId == ArbitratorPlayerId && BunCarrierPlayerId == 0)
                    {
                        BunCarrierPlayerId = bun.PlayerId;
                        BunTeamId = bun.BunTeamId;
                        byte[] relay = bun.Marshal();
                        OutgoingPeerEvents.Add((ModeEventSchemas.NotifyPlayerGetBun, relay));
                        OutgoingTcpEvents.Add((ModeEventSchemas.NotifyPlayerGetBun, relay));
                    }
                    break;
                }

                case ModeEventSchemas.NotifyPlayerGetBun:
                {
                    var bun = BunActionEventData.Parse(body);
                    if (!_seenBunActions.Add((ModeEventSchemas.NotifyPlayerGetBun, bun.PlayerId, bun.ClientTime))) break;
                    BunCarrierPlayerId = bun.PlayerId;
                    BunTeamId = bun.BunTeamId;
                    break;
                }

                case ModeEventSchemas.RequestPutBun:
                {
                    var bun = BunActionEventData.Parse(body);
                    if (LocalPlayerId == ArbitratorPlayerId && BunCarrierPlayerId == bun.PlayerId)
                    {
                        _seenBunActions.Add((ModeEventSchemas.NotifyPlayerPutBun, bun.PlayerId, bun.ClientTime));
                        BunCarrierPlayerId = 0;
                        var actor = GetActor(bun.PlayerId);
                        if (actor != null)
                        {
                            TeamBunScores.TryGetValue(actor.TeamId, out int cur);
                            TeamBunScores[actor.TeamId] = cur + 1;
                        }
                        byte[] relay = bun.Marshal();
                        OutgoingPeerEvents.Add((ModeEventSchemas.NotifyPlayerPutBun, relay));
                        OutgoingTcpEvents.Add((ModeEventSchemas.NotifyPlayerPutBun, relay));
                    }
                    break;
                }

                case ModeEventSchemas.NotifyPlayerPutBun:
                {
                    var bun = BunActionEventData.Parse(body);
                    if (!_seenBunActions.Add((ModeEventSchemas.NotifyPlayerPutBun, bun.PlayerId, bun.ClientTime))) break;
                    if (BunCarrierPlayerId == bun.PlayerId) BunCarrierPlayerId = 0;
                    var actor = GetActor(bun.PlayerId);
                    if (actor != null)
                    {
                        TeamBunScores.TryGetValue(actor.TeamId, out int cur);
                        TeamBunScores[actor.TeamId] = cur + 1;
                    }
                    break;
                }

                case ModeEventSchemas.NotifyPreparedUseProp:
                {
                    var prop = PreparedUsePropEventData.Parse(body);
                    var pActor = GetActor(prop.PlayerId);
                    if (pActor != null)
                    {
                        if (pActor.State == ActorLifeState.Dead)
                        {
                            pActor.State = ActorLifeState.Active;
                            pActor.ShieldActiveUntilMs = ElapsedMs + 2000;
                            StepAudioCues |= BattleAudioCue.Respawn;
                        }
                        else if (pActor.State == ActorLifeState.Trapped)
                        {
                            pActor.State = ActorLifeState.Active;
                            pActor.TrappedElapsedMs = 0;
                            StepAudioCues |= BattleAudioCue.Rescued;
                        }
                        else
                        {
                            pActor.ShieldActiveUntilMs = ElapsedMs + 2500;
                        }
                    }
                    break;
                }

                case ModeEventSchemas.NotifyChangeArbitrator:
                {
                    var arb = ChangeArbitratorEventData.Parse(body);
                    if (arb.NewArbitratorPlayerId != 0) ArbitratorPlayerId = arb.NewArbitratorPlayerId;
                    break;
                }

                case ModeEventSchemas.NotifyPlayerLeave:
                {
                    var lv = PlayerLeaveBattleEventData.Parse(body);
                    var leaving = GetActor(lv.PlayerId);
                    if (leaving != null) leaving.State = ActorLifeState.Dead;
                    if (BunCarrierPlayerId == lv.PlayerId) BunCarrierPlayerId = 0;
                    break;
                }

                case ModeEventSchemas.NotifyItemExploded:
                {
                    var ie = ItemsExplodedEventData.Parse(body);
                    foreach (var it in ie.Items)
                    {
                        var gc = new GridCell(it.row, it.col);
                        foreach (var p in Pickups)
                            if (!p.Consumed && p.Cell.Equals(gc) && (it.itemId == 0 || p.SceneId == it.itemId))
                                p.Consumed = true;
                    }
                    break;
                }

                case ModeEventSchemas.NotifyRecoverAvatar:
                {
                    var rec = AvatarRecoveryEventData.Parse(body);
                    var rActor = GetActor(rec.PlayerId);
                    if (rActor != null) EndTransformation(rActor, emitWire: false);
                    break;
                }

                case ModeEventSchemas.NotifyDispatchBomb:
                {
                    var db = DispatchBombEventData.Parse(body);
                    foreach (var bm in db.Bombs)
                    {
                        var cell = new GridCell(bm.row, bm.col);
                        if (Map.InBounds(cell.Row, cell.Col) && !HasBombAt(cell))
                        {
                            Bombs.Add(new ActiveBomb
                            {
                                BombId = _nextBombId++, OwnerId = db.PlayerId, Cell = cell, Power = 2,
                                PlacedAtMs = db.Time, ExplodeAtMs = ElapsedMs + BombFuseMs, RemoteOwned = true
                            });
                        }
                    }
                    foreach (var it in db.Items)
                    {
                        var cell = new GridCell(it.row, it.col);
                        if (Map.InBounds(cell.Row, cell.Col) && it.itemId != 0)
                            Pickups.Add(new FieldPickup { SceneId = it.itemId, Cell = cell, Hidden = false });
                    }
                    break;
                }

                case ModeEventSchemas.RequestEatBomb:
                case ModeEventSchemas.NotifyPlayerEatBomb:
                {
                    var eat = EatBombActionData.Parse(body);
                    Bombs.RemoveAll(b => b.Cell.Row == eat.BombRow && b.Cell.Col == eat.BombCol);
                    break;
                }

                case ModeEventSchemas.PlayerThrowBomb:
                {
                    if (PassiveFunctionProjectionData.IsProjectionBody(body))
                    {
                        var proj = PassiveFunctionProjectionData.Parse(body);
                        if (proj.Reset)
                            foreach (var a in Actors) a.PassiveEffects = PassiveFunctionEffectMask.None;
                        var target = GetActor(proj.PlayerId);
                        if (target != null) target.PassiveEffects |= proj.Effects;
                    }
                    else if (body.Length >= 13)
                    {
                        var kick = KickBombActionData.Parse(body);
                        var bomb = Bombs.Find(b => b.Cell.Row == kick.FromRow && b.Cell.Col == kick.FromCol);
                        if (bomb != null && Map.InBounds(kick.DestRow, kick.DestCol))
                        {
                            bomb.Cell = new GridCell(kick.DestRow, kick.DestCol);
                            bomb.FlightUntilMs = ElapsedMs + BombFlightMs;
                            StepAudioCues |= BattleAudioCue.BombKick;
                        }
                    }
                    break;
                }

                case ModeEventSchemas.NotifyProduceItem:
                {
                    var prod = ProduceItemEventData.Parse(body);
                    var cell = new GridCell(prod.Row, prod.Col);
                    if (Map.InBounds(cell.Row, cell.Col) && prod.ItemId != 0)
                        Pickups.Add(new FieldPickup { SceneId = prod.ItemId, Cell = cell, Hidden = false });
                    break;
                }

                case ModeEventSchemas.NotifyNpcDropItem:
                {
                    var drop = NpcDropItemEventData.Parse(body);
                    foreach (var it in drop.Items)
                    {
                        var cell = new GridCell(it.row, it.col);
                        if (Map.InBounds(cell.Row, cell.Col) && it.itemId != 0)
                            Pickups.Add(new FieldPickup { SceneId = it.itemId, Cell = cell, Hidden = false });
                    }
                    break;
                }

                case ModeEventSchemas.RequestTankBaseHp:
                {
                    var hp = TankBaseHpEventData.Parse(body);
                    byte tid = (byte)hp.TeamId;
                    TankBaseHpByTeam.TryGetValue(tid, out int cur);
                    if (cur == 0 && hp.ChangeHp < 0) cur = 1000;
                    TankBaseHpByTeam[tid] = Math.Max(0, cur + hp.ChangeHp);
                    StepAudioCues |= BattleAudioCue.Damage;
                    break;
                }

                case ModeEventSchemas.NotifyPlayerTrapped:
                {
                    var ts = PlayerTimedStateEventData.Parse(body);
                    var ta = GetActor(ts.PlayerId);
                    if (ta != null && ta.State == ActorLifeState.Active)
                    {
                        ta.State = ActorLifeState.Trapped;
                        ta.TrappedElapsedMs = 0;
                    }
                    break;
                }

                case ModeEventSchemas.RequestLaunchMachine:
                {
                    var ml = MachineLaunchEventData.Parse(body);
                    StepAudioCues |= BattleAudioCue.Wave;
                    break;
                }

                case ModeEventSchemas.NotifyMachineFree:
                case ModeEventSchemas.NotifyMachineAngry:
                case ModeEventSchemas.NotifyMachineGrace:
                case ModeEventSchemas.NotifyMachineCool:
                case ModeEventSchemas.NotifyMachineMove:
                {
                    var ms = MachineBombStateEventData.Parse(body);
                    foreach (var bm in ms.Bombs)
                    {
                        var cell = new GridCell(bm.row, bm.col);
                        if (Map.InBounds(cell.Row, cell.Col) && !HasBombAt(cell))
                        {
                            Bombs.Add(new ActiveBomb
                            {
                                BombId = _nextBombId++, OwnerId = ms.PlayerId, Cell = cell, Power = 2,
                                PlacedAtMs = ms.Time, ExplodeAtMs = ElapsedMs + BombFuseMs, RemoteOwned = true
                            });
                        }
                    }
                    StepAudioCues |= BattleAudioCue.Wave;
                    break;
                }

                case ModeEventSchemas.NotifyPushMapElement:
                {
                    var push = PushMapElementNotifyData.Parse(body);
                    if (push.Element != null && push.Element.Length >= 2)
                    {
                        var src = new GridCell(push.Element[0], push.Element[1]);
                        var dst = new GridCell(push.DestinationRow, push.DestinationCol);
                        if (Map.InBounds(src.Row, src.Col) && Map.InBounds(dst.Row, dst.Col))
                        {
                            ApplyMapElementSlide(src, dst);
                            StepAudioCues |= BattleAudioCue.WoodPush;
                        }
                    }
                    break;
                }

                case ModeEventSchemas.NotifyMapElementStop:
                {
                    var stop = MapElementStopEventData.Parse(body);
                    foreach (var bx in stop.Boxes)
                    {
                        var src = new GridCell(bx.Row, bx.Col);
                        var dst = new GridCell(bx.StopRow, bx.StopCol);
                        if (!src.Equals(dst) && Map.InBounds(src.Row, src.Col) && Map.InBounds(dst.Row, dst.Col))
                            ApplyMapElementSlide(src, dst);
                    }
                    break;
                }

                case ModeEventSchemas.NotifyGenerateBox:
                {
                    var gen = GenerateBoxesEventData.Parse(body);
                    foreach (var el in gen.Elements)
                    {
                        if (el == null || el.Length < 8) continue;
                        int r = el[0], c = el[1];
                        if (!Map.InBounds(r, c)) continue;
                        int idx = r * Map.Width + c;
                        var tile = Map.Cells[idx];
                        uint elemId = QqTea.ReadUInt32BE(el, 4);
                        tile.Collision = CellCollision.Breakable;
                        tile.FlamePassable = false;
                        tile.NativeGridAttr = 0;
                        tile.NativeGridAttrSet = false;
                        tile.RetireAtMs = 0;
                        tile.PushCounter = 0;
                        tile.ElementWidth = 1;
                        tile.ElementHeight = 1;
                        tile.ElementAnchorRow = (short)r;
                        tile.ElementAnchorCol = (short)c;
                        tile.MapElementOccupied = true;
                        tile.Pushable = true;
                        tile.Durability = 1;
                        tile.MapElementId = elemId != 0 ? elemId : 2002u;
                        tile.VisualSceneElementId = (int)tile.MapElementId;
                        Map.Cells[idx] = tile;
                    }
                    break;
                }

                case ModeEventSchemas.NotifyMapElementExploded:
                {
                    var exp = MapElementsExplodedEventData.Parse(body);
                    foreach (var el in exp.Elements)
                    {
                        if (el == null || el.Length < 2) continue;
                        BeginMapRetirement(el[0], el[1]);
                    }
                    StepAudioCues |= BattleAudioCue.WoodBreak;
                    break;
                }

                case ModeEventSchemas.NotifyPlayerKnocked:
                {
                    var kn = PlayerKnockedEventData.Parse(body);
                    var ka = GetActor(kn.PlayerId);
                    if (ka != null && ka.State != ActorLifeState.Dead)
                    {
                        StopRemoteMotion(ka);
                        ka.PosX = kn.PosX;
                        ka.PosY = kn.PosY;
                        if (ka.NativeHitPoints > 0) ka.NativeHitPoints--;
                        ka.ShieldActiveUntilMs = ElapsedMs + 1500;
                        StepAudioCues |= BattleAudioCue.Damage;
                        if (Lifecycle == BattleLifecycleKind.NativeDurability && ka.NativeHitPoints == 0)
                            ka.State = ActorLifeState.Dead;
                    }
                    break;
                }

                case ModeEventSchemas.NotifyFire:
                {
                    var fire = PlayerTimedStateEventData.Parse(body);
                    int midR = Map.Height / 2, midC = Map.Width / 2;
                    if ((fire.Value & 1) != 0) for (int c = 0; c < Map.Width; c++) AddFlame(new GridCell(midR, c), fire.PlayerId);
                    if ((fire.Value & 2) != 0) for (int r = 0; r < Map.Height; r++) AddFlame(new GridCell(r, midC), fire.PlayerId);
                    if ((fire.Value & 4) != 0) for (int c = 0; c < Map.Width; c++) AddFlame(new GridCell(Math.Max(0, midR - 2), c), fire.PlayerId);
                    if ((fire.Value & 8) != 0) for (int c = 0; c < Map.Width; c++) AddFlame(new GridCell(Math.Min(Map.Height - 1, midR + 2), c), fire.PlayerId);
                    StepAudioCues |= BattleAudioCue.Wave;
                    break;
                }

                case ModeEventSchemas.NotifyCancelUseProp:
                {
                    var cp = CancelUsePropEventData.Parse(body);
                    var ca = GetActor(cp.PlayerId);
                    if (ca != null && ca.ActivePreparedPropId == cp.PropId) ca.ActivePreparedPropId = 0;
                    break;
                }

                case ModeEventSchemas.NotifyPropTrigger:
                {
                    var pt = PropTriggerEventData.Parse(body);
                    foreach (var aff in pt.AffectedPlayers)
                    {
                        var aa = GetActor(aff.playerId);
                        if (aa != null && aa.State != ActorLifeState.Dead)
                        {
                            StopRemoteMotion(aa);
                            aa.PosX = (int)aff.posX;
                            aa.PosY = (int)aff.posY;
                            aa.TargetPosX = aa.PosX;
                            aa.TargetPosY = aa.PosY;
                            aa.Facing = FromNativeDirectionCode(aff.dir);
                        }
                    }
                    StepAudioCues |= BattleAudioCue.Wave;
                    break;
                }

                case ModeEventSchemas.NotifyWrestleSkill:
                {
                    var wr = WrestleActionEventData.Parse(body);
                    var wa = GetActor(wr.PlayerId);
                    if (wa != null && wa.State == ActorLifeState.Active)
                    {
                        wa.MovementStatus = MovementStatusKind.Fast;
                        wa.MovementStatusExpiresAtMs = ElapsedMs + 2000;
                    }
                    StepAudioCues |= BattleAudioCue.Wave;
                    break;
                }
            }
        }

        private void ApplyPickupEffect(BattleActor actor, uint sceneId, GridCell pickupCell)
        {
            // 1. Native transformations (101, 104, 107, 108, 109, 110, 114, 115)
            if (TryGetTransformation(sceneId, out var td))
            {
                if (TryGetTransformation(actor.TransformationSceneId, out var prev) && prev.GrantedActionId == 46)
                    actor.AxeCount = 0;
                actor.ShieldActiveUntilMs = 0;
                actor.TransformationSceneId = sceneId;
                actor.AvatarRoleId = td.AvatarRoleId;
                actor.TransformationExpiresAtMs = ElapsedMs + td.DurationMs;
                if (td.GrantedActionId != 0)
                    actor.GrantHeldAction(td.GrantedActionId, td.GrantedActionCount);
                return;
            }

            // 2. Native battle action item pickups (21/23/24/25/27/28)
            switch (sceneId)
            {
                case 1:
                    actor.BasicPickupDelta[0]++;
                    actor.BombCapacity = (byte)Math.Min(actor.MaxBombCapacity, actor.BombCapacity + 1);
                    return;
                case 2:
                    actor.BasicPickupDelta[1]++;
                    actor.BombPower = (byte)Math.Min(actor.MaxBombPower, actor.BombPower + 1);
                    return;
                case 3:
                    actor.BasicPickupDelta[2]++;
                    actor.SpeedRate = (byte)Math.Min(actor.MaxSpeedRate, actor.SpeedRate + 1);
                    actor.MoveRemainder = 0; // pickup.go: a speed attribute change restarts the fractional accumulator
                    return;
                case 4: actor.SceneFourEffectExpiresAtMs = Math.Max(actor.SceneFourEffectExpiresAtMs, ElapsedMs + 30_000u); return;
                case 5:
                {
                    // Deterministic client+0x1CD489 random +/-1 attribute
                    var rng = new NativeMapRng((uint)(pickupCell.Row * 15 + pickupCell.Col));
                    uint attr = rng.Next() % 3;
                    int delta = (rng.Next() & 1) == 1 ? 1 : -1;
                    if (attr == 0) { actor.BasicPickupDelta[0] += delta; actor.BombCapacity = (byte)Clamp(actor.BombCapacity + delta, 1, actor.MaxBombCapacity); }
                    else if (attr == 1) { actor.BasicPickupDelta[1] += delta; actor.BombPower = (byte)Clamp(actor.BombPower + delta, 1, actor.MaxBombPower); }
                    else { actor.BasicPickupDelta[2] += delta; actor.SpeedRate = (byte)Clamp(actor.SpeedRate + delta, 1, actor.MaxSpeedRate); }
                    return;
                }
                case 6: actor.BombCapacity = actor.MaxBombCapacity; return;
                case 7: actor.BombPower = actor.MaxBombPower; return;
                case 8: actor.SpeedRate = actor.MaxSpeedRate; return;
                case 21: actor.GrantHeldAction(41, 1); return; // Trap
                case 23: actor.GrantHeldAction(42, 1); return; // Banana Peel
                case 24: actor.GrantHeldAction(63, 1); return; // Needle
                case 25: actor.GrantHeldAction(43, 3); return; // Slow Glue x3
                case 26:
                case 62: actor.OxygenMs += 1000; return;       // Oxygen bottle
                case 27: actor.GrantHeldAction(44, 2); return; // Dart x2
                case 28: actor.GrantHeldAction(64, 1); return; // Remote Detonator
                case 45: actor.CanKickBomb = true; return;     // Kick Shoes
                case 47: actor.MovementStatus = MovementStatusKind.Fast; actor.MovementStatusExpiresAtMs = ElapsedMs + MovementStatusDurationMs; return;
                case 61: actor.HiddenPickupReachExpiresAtMs = Math.Max(actor.HiddenPickupReachExpiresAtMs, ElapsedMs + 10_000u); return;
                case 63: actor.GrantHeldAction(63, 1); return;
                case 64: actor.GrantHeldAction(64, 1); return;
                case 81: actor.MatchSugar += 50; return;
                case 82: actor.MatchSugar += 100; return;
                case 83: actor.MatchSugar += 200; return;
                case 84:
                case 94: actor.MatchSugar += 500; return;
                case 85:
                case 93: actor.MatchSugar += 1000; return;
                case 150: actor.TreasureScore += 1; return;
                case 151: actor.TreasureScore += 2; return;
                case 152: actor.TreasureScore += 3; return;
            }
        }

        private static (int dr, int dc) DirectionDelta(BattleDirection dir)
        {
            switch (dir)
            {
                case BattleDirection.Up: return (-1, 0);
                case BattleDirection.Down: return (1, 0);
                case BattleDirection.Left: return (0, -1);
                case BattleDirection.Right: return (0, 1);
                default: return (0, 0);
            }
        }

        private static byte ToNativeDirectionCode(BattleDirection dir)
        {
            switch (dir)
            {
                case BattleDirection.Right: return 0;
                case BattleDirection.Up: return 1;
                case BattleDirection.Left: return 2;
                default: return 3;
            }
        }

        private static BattleDirection FromNativeDirectionCode(byte code)
        {
            switch (code & 0x03)
            {
                case 0: return BattleDirection.Right;
                case 1: return BattleDirection.Up;
                case 2: return BattleDirection.Left;
                default: return BattleDirection.Down;
            }
        }

        private void AddFlame(GridCell cell, ushort ownerId)
        {
            Flames.Add(new ActiveFlame { Cell = cell, OwnerId = ownerId, ExpireAtMs = ElapsedMs + FlameDurationMs });
        }

        private bool HasBombAt(GridCell cell)
        {
            for (int i = 0; i < Bombs.Count; i++)
                if (Bombs[i].Cell.Equals(cell)) return true;
            return false;
        }

        private bool HasFlameAt(GridCell cell)
        {
            for (int i = 0; i < Flames.Count; i++)
                if (Flames[i].Cell.Equals(cell)) return true;
            return false;
        }

        /// <summary>Flames still at their explosion instant (the only moment the native hit path samples actors).</summary>
        private bool HasImpactingFlameAt(GridCell cell)
        {
            for (int i = 0; i < Flames.Count; i++)
                if (Flames[i].Impacting && Flames[i].Cell.Equals(cell)) return true;
            return false;
        }

        /// <summary>Rule-1 contact producer 0060c148: both coordinate deltas strictly inside 41.0 px.</summary>
        private static bool IsNativeContact(BattleActor actor, BattleActor target)
        {
            int dx = actor.PosX - target.PosX, dy = actor.PosY - target.PosY;
            return dx > -41 && dx < 41 && dy > -41 && dy < 41;
        }

        /// <summary>Smoothed (1/8 EMA) lead of a peer's scene clock over ours, sampled from PLAYER_MOVE TimeStamp.</summary>
        private void ObservePeerClock(ushort playerId, uint peerTimeMs)
        {
            if (playerId == 0 || ElapsedMs == 0) return;
            float sample = (float)((long)peerTimeMs - ElapsedMs);
            if (_peerClockLeadMs.TryGetValue(playerId, out float lead))
                _peerClockLeadMs[playerId] = lead + (sample - lead) * 0.125f;
            else
                _peerClockLeadMs[playerId] = sample;
        }

        public static byte ToNativeWalkByte(BattleDirection dir, bool moving, bool forced)
        {
            byte d;
            switch (dir)
            {
                case BattleDirection.Right: d = 0; break;
                case BattleDirection.Up: d = 1; break;
                case BattleDirection.Left: d = 2; break;
                default: d = 3; break;
            }
            if (moving) d |= 0x10;
            if (forced) d |= 0x20;
            return d;
        }

        public static BattleDirection FromNativeWalkByte(byte walk)
        {
            switch (walk & 0x03)
            {
                case 0: return BattleDirection.Right;
                case 1: return BattleDirection.Up;
                case 2: return BattleDirection.Left;
                default: return BattleDirection.Down;
            }
        }

        private static int Clamp(int v, int min, int max) => v < min ? min : (v > max ? max : v);

        private static byte[] SubSlice(byte[] src, int off, int len)
        {
            byte[] dst = new byte[len];
            Buffer.BlockCopy(src, off, dst, 0, len);
            return dst;
        }
    }
}
