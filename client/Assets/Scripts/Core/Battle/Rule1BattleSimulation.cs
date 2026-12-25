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

    /// <summary>An item a bird is bringing. It cannot be touched before it has landed.</summary>
    public struct FlyingPickup
    {
        public uint SceneId;
        public GridCell Cell;
        /// <summary>The bird is above the item's column and lets it go.</summary>
        public uint DropsAtMs;
        public uint LandsAtMs;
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
        /// <summary>Rule 5 carried value: TreasureGems[0] + 2 * TreasureGems[1] + 3 * TreasureGems[2]. Lost on death.</summary>
        public uint TreasureScore;
        /// <summary>Rule 5 carried gems by scene id 150 / 151 / 152 (server match/competitive_treasure.go).</summary>
        public int[] TreasureGems = new int[3];
        public PassiveFunctionEffectMask PassiveEffects;
        public int[] BasicPickupDelta = new int[3]; // [0]=Cap(1), [1]=Pow(2), [2]=Spd(3) for death drops

        // Rule-specific lifecycle (TimedRespawn & NativeDurability Rules 7/8)
        public GridCell SpawnCell;
        public uint RespawnAtMs;
        /// <summary>The participant left the battle (0x10EA): it stays out and is never revived (server RecordRespawn).</summary>
        public bool Departed;
        public byte NativeHitPoints;
        public byte MaxNativeHitPoints;
        /// <summary>
        /// Rules 7/8 receive ledger (server match/competitive_durability.go pendingReports): 0x10F4 body hits whose
        /// paired 0x0FA7 has not been consumed yet. Bookkeeping only, not a display value.
        /// </summary>
        internal byte PendingDurabilityReports;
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

        /// <summary>held_action.go: a held action stacks in its slot up to the native uint8 counter.</summary>
        public const int MaxHeldActionStack = 255;

        public void GrantHeldAction(uint actionId, int count)
        {
            if (count <= 0) return;
            switch (actionId)
            {
                case 41: TrapCount = Math.Min(MaxHeldActionStack, TrapCount + count); break;
                case 42: BananaCount = Math.Min(MaxHeldActionStack, BananaCount + count); break;
                case 43: GlueCount = Math.Min(MaxHeldActionStack, GlueCount + count); break;
                case 44: DartCount = Math.Min(MaxHeldActionStack, DartCount + count); break;
                case 46: AxeCount = Math.Min(MaxHeldActionStack, AxeCount + count); break;
                case 63: NeedleCount = Math.Min(MaxHeldActionStack, NeedleCount + count); break;
                case 64: RemoteDetonatorCount = Math.Min(MaxHeldActionStack, RemoteDetonatorCount + count); break;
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
        /// <summary>Judged round: put down on this screen, but the judge has not come to it yet.</summary>
        public bool OnItsWay;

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

        // Timed-respawn values. The native rule object owns "the rule-specific respawn delay" and the destination cell
        // (server protocol/game/player_relive.go) and neither is present in the read-only reference, so these are
        // UNVERIFIED approximations. They only take effect while this client is the elected arbitrator (or offline):
        // every other client simply follows the arbitrator's NOTIFY_PLAYER_RELIVE.
        public const uint TimedRespawnDelayMs = 3_000;
        public const uint RespawnProtectionMs = 2_000;
        /// <summary>Rules 7/8 protection after a spent layer. UNVERIFIED: the native rule object's value is not in the reference.</summary>
        public const uint DurabilityHitProtectionMs = 1_500;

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

        /// <summary>
        /// Not a player: the id of the copy of this class that decides a judged round (BattleJudge). While it is the
        /// arbitrator no player is the host, on any client.
        /// </summary>
        public const ushort JudgePlayerId = 0xFFF0;

        public uint GameId { get; private set; }
        public uint NativeRule { get; private set; } = 1;
        public BattleLifecycleKind Lifecycle { get; private set; } = BattleLifecycleKind.PermanentElimination;
        public ushort LocalPlayerId { get; private set; }
        public ushort ArbitratorPlayerId { get; private set; }
        public uint ElapsedMs { get; private set; }
        /// <summary>How far ElapsedMs is behind the real round clock while a stall is being caught up; set before messages are applied.</summary>
        public uint ClockBehindMs { get; set; }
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

        // For the screen: the last bird that brought items (0 = none yet, see PickupBirdAt) and what of them is still in the air.
        public uint PickupBirdSentAtMs => _lastPickupDispatchMs;
        public IReadOnlyList<FlyingPickup> FlyingPickups => _flyingPickups;

        private readonly List<FlyingPickup> _flyingPickups = new List<FlyingPickup>();
        private readonly List<uint> _burntPickups = new List<uint>();
        private uint _lastPickupDispatchMs;
        private uint _nextBombId = 1;
        private uint _nextFieldObjectId = 1;
        private uint _nextProjectileId = 1;
        private uint _offlineBossSkillNextMs = 7000;
        private uint _offlineMachineWaveNextMs = 6000;
        private bool _arbitratorGameOverSent;
        private ulong _deathDropRng = 0x9E3779B97F4A7C15UL;
        private ushort _pushSequence = 1;
        private LocalMoveProducerState _moveProducer;
        private readonly HashSet<(ushort owner, uint placedAt, byte r, byte c)> _seenRemoteBombs = new HashSet<(ushort, uint, byte, byte)>();
        // Rules 7/8 receive ledger, ported from server match/competitive_durability.go (seen / seenDeaths / deathsBeforeHarm).
        private readonly HashSet<(ushort player, uint time, ushort x, ushort y, bool avatar, ushort lossHp)> _durabilitySeenHarms =
            new HashSet<(ushort, uint, ushort, ushort, bool, ushort)>();
        private readonly HashSet<(ushort player, uint time, ushort x, ushort y)> _durabilitySeenDeaths = new HashSet<(ushort, uint, ushort, ushort)>();
        private readonly HashSet<(ushort player, uint time, ushort x, ushort y)> _durabilityDeathsBeforeHarm = new HashSet<(ushort, uint, ushort, ushort)>();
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
        // One NOTIFY_PLAYER_USE_ITEM is one state transition (server liveCompetitiveAIHumanActionKey: player, time, item).
        private readonly HashSet<(ushort playerId, uint time, uint itemId)> _seenItemUses = new HashSet<(ushort, uint, uint)>();
        private readonly Dictionary<uint, ushort> _uinToPlayerId = new Dictionary<uint, ushort>();

        public void RegisterParticipantUin(uint uin, ushort playerId)
        {
            if (uin != 0 && playerId != 0) _uinToPlayerId[uin] = playerId;
        }

        /// <summary>
        /// Local held-action input (active_item.go useHeldAction, native handler 006102d9). Online this only produces
        /// REQUEST_USE_ITEM: the request/notify pair is server-owned, so inventory consumption and the scene mutation
        /// wait for NOTIFY_PLAYER_USE_ITEM (0x0FB0), which every client - this one included - applies exactly once.
        /// Offline practice has no server and applies the action immediately. Returns true when a use was accepted.
        /// </summary>
        public bool TryUseWorldItem(uint itemId)
        {
            BattleActor local = LocalActor;
            if (local == null || IsFinished || ElapsedMs < RoundStartClockMs) return false;
            if (!CanUseHeldAction(local, itemId)) return false;

            // 006102d9 rejects any static map object under the actor, even a walkable one, for every held action.
            GridCell cell = local.CurrentCell;
            if (!Map.InBounds(cell.Row, cell.Col)) return false;
            var tile = Map.GetCell(cell.Row, cell.Col);
            if (tile.Collision != CellCollision.Open || tile.MapElementOccupied) return false;

            var use = new WorldUseItemEventData
            {
                PlayerId = local.PlayerId,
                ClientTime = ElapsedMs,
                ItemId = itemId,
                PosX = (ushort)Math.Max(0, local.PosX),
                PosY = (ushort)Math.Max(0, local.PosY)
            };
            if (itemId == 44 || itemId == 46) // Dart (44) / Axe (46) bubble-detonating projectile
            {
                // FUN_00610631 produces no request when even the adjacent cell is blocked.
                if (!TryFindProjectileTarget(local, out GridCell targetCell, out uint targetBombId)) return false;
                EncodeProjectileTarget(use, local.Facing, targetCell, targetBombId);
            }

            if (IsOfflineSoloMode)
            {
                ApplyWorldItemUse(local, use);
                return true;
            }
            byte[] body = use.Marshal();
            OutgoingPeerEvents.Add((ExtendedGameEventSchemas.RequestUseItem, body));
            OutgoingTcpEvents.Add((ExtendedGameEventSchemas.RequestUseItem, body));
            return true;
        }

        /// <summary>active_item.go canUseHeldAction: a trapped actor may only use the needle, an active one never does.</summary>
        private static bool CanUseHeldAction(BattleActor actor, uint actionId)
        {
            return actor.GetHeldActionCount(actionId) > 0 && IsHeldActionUsableInState(actor, actionId);
        }

        private static bool IsHeldActionUsableInState(BattleActor actor, uint actionId)
        {
            if (actor.State == ActorLifeState.Trapped) return actionId == 63;
            if (actor.State != ActorLifeState.Active) return false;
            return actionId == 41 || actionId == 42 || actionId == 43 || actionId == 44 || actionId == 46 || actionId == 64;
        }

        /// <summary>
        /// FUN_00610631 packs the dart/axe flight into the four trailing words of REQUEST_USE_ITEM even on a miss
        /// (server competitive_ai_runtime.go battleActionSample): Flag1 = direction&lt;&lt;24 | wire power&lt;&lt;16 | row&lt;&lt;8 |
        /// column of the flight endpoint; with a target bubble Flag2 = its owner, Flag3 = its PLAYER_USE_BOMB time and
        /// Flag4 = 1, otherwise Flag2 = 0xFFFFFFFF.
        /// </summary>
        private void EncodeProjectileTarget(WorldUseItemEventData use, BattleDirection facing, GridCell targetCell, uint targetBombId)
        {
            use.Flag1 = (uint)ToNativeDirectionCode(facing) << 24 | (uint)(targetCell.Row & 0xFF) << 8 | (uint)(targetCell.Col & 0xFF);
            use.Flag2 = 0xFFFFFFFFu;
            ActiveBomb target = targetBombId != 0 ? Bombs.Find(b => b.BombId == targetBombId) : null;
            if (target == null) return;
            use.Flag1 |= (uint)Math.Min(255, target.Power + 1) << 16;
            use.Flag2 = target.OwnerId;
            use.Flag3 = target.PlacedAtMs;
            use.Flag4 = 1;
        }

        /// <summary>
        /// Commits one held action (active_item.go useHeldActionAt): the single place where the inventory count is
        /// consumed and the scene mutates, reached from NOTIFY_PLAYER_USE_ITEM online and directly offline.
        /// </summary>
        private void ApplyWorldItemUse(BattleActor actor, WorldUseItemEventData use)
        {
            if (actor == null) return;
            // canUseHeldAction: nothing is consumed unless the action is usable in the actor's current state. The
            // local inventory is authoritative for the local actor; our copy of a peer's count can be short (a
            // pickup notification we never saw), so a peer's server-validated notification is applied regardless.
            if (!IsHeldActionUsableInState(actor, use.ItemId)) return;
            if (actor.IsLocal && actor.GetHeldActionCount(use.ItemId) <= 0) return;

            switch (use.ItemId)
            {
                case 63: // Needle: leaves the syrup; the native path grants no harm protection.
                    actor.State = ActorLifeState.Active;
                    actor.TrappedElapsedMs = 0;
                    if (actor.IsLocal) StepAudioCues |= BattleAudioCue.Rescued;
                    break;
                case 64: // Remote detonator: every own armed bubble is due now.
                    foreach (var b in Bombs)
                        if (b.OwnerId == actor.PlayerId && b.ExplodeAtMs > ElapsedMs)
                            b.ExplodeAtMs = ElapsedMs;
                    break;
                case 41:
                case 42:
                case 43: // Placed field: 41 capture trap, 42 banana peel, 43 slow glue, at the notified coordinate.
                {
                    var cell = new GridCell(use.PosY / CellSizePixels, use.PosX / CellSizePixels);
                    if (!Map.InBounds(cell.Row, cell.Col)) return;
                    PlaceFieldObject((byte)use.ItemId, actor.PlayerId, cell, replaceCellContents: false);
                    break;
                }
                case 44:
                case 46: // Dart / axe: FUN_006047a0 flies to the endpoint in the low two bytes of Flag1.
                {
                    var targetCell = new GridCell((int)((use.Flag1 >> 8) & 0xFF), (int)(use.Flag1 & 0xFF));
                    if (!Map.InBounds(targetCell.Row, targetCell.Col)) return;
                    uint targetBombId = 0;
                    if (use.Flag4 != 0 && use.Flag2 <= 0xFFFF)
                    {
                        ActiveBomb target = Bombs.Find(b => b.OwnerId == (ushort)use.Flag2 && b.PlacedAtMs == use.Flag3 && b.Cell.Equals(targetCell))
                                            ?? Bombs.Find(b => b.Cell.Equals(targetCell));
                        if (target != null) targetBombId = target.BombId;
                    }
                    Projectiles.Add(new BattleProjectile
                    {
                        Id = _nextProjectileId++,
                        ActionId = (byte)use.ItemId,
                        OwnerId = actor.PlayerId,
                        TargetBombId = targetBombId,
                        StartCell = new GridCell(use.PosY / CellSizePixels, use.PosX / CellSizePixels),
                        TargetCell = targetCell,
                        CreatedAtMs = ElapsedMs,
                        ResolveAtMs = ElapsedMs + ActionProjectileFlightMs
                    });
                    StepAudioCues |= BattleAudioCue.Wave;
                    break;
                }
            }
            actor.ConsumeHeldAction(use.ItemId);
        }

        /// <summary>
        /// True when this client owns the shared scene registry: the elected arbitrator online, or the only client of
        /// an offline practice match. Everyone else sends requests and applies the arbitrator's notifications.
        /// </summary>
        private bool IsSceneAuthority => IsOfflineSoloMode || LocalPlayerId == ArbitratorPlayerId;

        /// <summary>movement.go positionOverlapsCell: the +/-19 px actor footprint against one 40 px cell.</summary>
        private static bool FootprintOverlapsCell(int posX, int posY, GridCell cell)
        {
            int cellLeft = cell.Col * CellSizePixels, cellTop = cell.Row * CellSizePixels;
            return posX + ActorHalfSizePixels >= cellLeft && posX - ActorHalfSizePixels < cellLeft + CellSizePixels &&
                   posY + ActorHalfSizePixels >= cellTop && posY - ActorHalfSizePixels < cellTop + CellSizePixels;
        }

        /// <summary>
        /// Receiver side of the 0x0FA4 item vector and of 0x0FBF (replay_checkpoint.go ApplyVerifiedItemDestruction):
        /// row/column is the scene-object identity, so every collectible and every placed field object in that cell is
        /// retired, whatever item id our copy holds, and also while a box that opens later here still hides it.
        /// </summary>
        private void RetireSceneObjectsAtCell(GridCell cell, uint burnt = 0)
        {
            RetireFlyingAtCell(cell, burnt);
            foreach (var p in Pickups)
                if (!p.Consumed && p.Cell.Equals(cell))
                    p.Consumed = true;
            FieldObjects.RemoveAll(f => f.Cell.Equals(cell));
        }

        /// <summary>
        /// The reference drops what is in the air to a cell when it hears that something there burnt or was picked up. The
        /// judge's word is about one item: if that one lies here, the one in the air still lands, as it does at the judge.
        /// </summary>
        private void RetireFlyingAtCell(GridCell cell, uint gone)
        {
            if (gone != 0 && ArbitratorPlayerId == JudgePlayerId &&
                (Pickups.Exists(p => !p.Consumed && p.SceneId == gone && p.Cell.Equals(cell)) || FieldObjects.Exists(f => f.ActionId == gone && f.Cell.Equals(cell)))) return;
            _flyingPickups.RemoveAll(f => f.Cell.Equals(cell));
        }

        /// <summary>
        /// A player's 0x0FB0 placement stacks on whatever the cell already holds (active_item.go useHeldActionAt only
        /// appends, one object per use); a scene-installed field replaces the fields already in that cell.
        /// </summary>
        private void PlaceFieldObject(byte actionId, ushort ownerId, GridCell cell, bool replaceCellContents)
        {
            if (replaceCellContents) FieldObjects.RemoveAll(f => f.Cell.Equals(cell));
            var obj = new BattleFieldObject
            {
                Id = _nextFieldObjectId++,
                ActionId = actionId,
                OwnerId = ownerId,
                Cell = cell
            };
            // active_item.go overlappingActiveActorIDs: every living actor whose footprint overlaps the cell at
            // placement may walk off it; the leave-only pass ends once the whole footprint has left the cell.
            foreach (var a in Actors)
                if (a.State != ActorLifeState.Dead && FootprintOverlapsCell(a.PosX, a.PosY, cell))
                    obj.PassableBy.Add(a.PlayerId);
            FieldObjects.Add(obj);
        }

        /// <summary>movement_status.go installMovementStatus for the placed movement fields: 42 forced slide, 43 slow.</summary>
        private void InstallFieldMovementStatus(BattleActor actor, byte actionId)
        {
            if (actionId == 42)
            {
                actor.MovementStatus = MovementStatusKind.ForcedSlide;
                actor.ForcedSlideDirection = actor.Facing == BattleDirection.None ? BattleDirection.Down : actor.Facing;
                actor.MovementStatusExpiresAtMs = 0;
                StepAudioCues |= BattleAudioCue.BombKick;
            }
            else
            {
                actor.MovementStatus = MovementStatusKind.Slow;
                actor.MovementStatusExpiresAtMs = ElapsedMs + MovementStatusDurationMs;
                StepAudioCues |= BattleAudioCue.Damage;
            }
            actor.MoveRemainder = 0;
        }

        /// <summary>
        /// Commits one confirmed 42/43 contact (active_item.go ApplyVerifiedFieldObjectContact): the field in that cell
        /// is consumed and the actor receives its movement status. The arbitrator validating a peer's 0x0FAC requires
        /// the field to exist; an arbitrator-authored 0x0FAD is applied even if our copy of the field is missing.
        /// </summary>
        private bool ApplyMovementFieldContact(BattleActor actor, byte actionId, GridCell cell, bool requireField)
        {
            if (actor == null || actor.State != ActorLifeState.Active) return false;
            int index = FieldObjects.FindIndex(f => f.ActionId == actionId && f.Cell.Equals(cell));
            if (index < 0 && requireField) return false;
            if (index >= 0) FieldObjects.RemoveAt(index);
            InstallFieldMovementStatus(actor, actionId);
            return true;
        }

        /// <summary>
        /// active_item.go nativeActionProjectileTarget (FUN_00610631): scans along the facing up to max(map width,
        /// height), stopping at the first transition whose flame traversal (CMapElem+0x30) is blocked on either side
        /// or at the first bubble. Returns false when not even the adjacent cell is reachable.
        /// </summary>
        private bool TryFindProjectileTarget(BattleActor actor, out GridCell lastCell, out uint targetBombId)
        {
            lastCell = actor.CurrentCell;
            targetBombId = 0;
            BattleDirection dir = actor.Facing;
            var (dr, dc) = DirectionDelta(dir);
            if (dr == 0 && dc == 0) return false;
            GridCell cur = actor.CurrentCell;
            if (!Map.InBounds(cur.Row, cur.Col)) return false;
            BattleDirection reverse = BattleCell.OppositeDirection(dir);
            BattleCell previous = Map.GetCell(cur.Row, cur.Col);
            int maxDist = Math.Max(Map.Width, Map.Height);
            bool reachable = false;
            for (int step = 1; step < maxDist; step++)
            {
                cur = new GridCell(cur.Row + dr, cur.Col + dc);
                if (!Map.InBounds(cur.Row, cur.Col)) break;
                var tile = Map.GetCell(cur.Row, cur.Col);
                if (!previous.FlamePassableIn(reverse) || !tile.FlamePassableIn(dir)) break;
                previous = tile;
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
        /// A push reported by another player. In a judged round everybody drops one that came too late: the box is gone, or
        /// something stands in its way. The player who pushed it gets the box back through <see cref="FollowJudge"/>.
        /// </summary>
        private void ApplyReportedPush(GridCell src, BattleDirection dir)
        {
            var (dr, dc) = DirectionDelta(dir);
            var dst = new GridCell(src.Row + dr, src.Col + dc);
            if (ArbitratorPlayerId == JudgePlayerId)
            {
                if (!Map.InBounds(src.Row, src.Col) || !Map.InBounds(dst.Row, dst.Col) || Bombs.Exists(b => !b.OnItsWay && b.Cell.Equals(dst))) return;
                var box = Map.GetCell(src.Row, src.Col);
                var way = Map.GetCell(dst.Row, dst.Col);
                if (!(box.Pushable || box.PandaPushable) || way.Collision != CellCollision.Open || way.MapElementOccupied) return;
            }
            ApplyMapElementSlide(src, dst);
        }

        private long[] _seenHere, _seenByJudge;

        /// <summary>
        /// Judged round, about once a second. This player's own pushes and kicks show at once; if somebody else's came
        /// first, the judge has the box or the bubble elsewhere. A cell with the same difference twice in a row (not just a
        /// message still on its way) is taken over from the judge.
        /// </summary>
        /// <returns>The number of cells taken over.</returns>
        public int FollowJudge(Rule1BattleSimulation judge)
        {
            long[] here = CellStates(), right = judge.CellStates();
            int takenOver = 0;
            for (int i = 0; _seenHere != null && i < here.Length; i++)
            {
                if (here[i] == right[i] || here[i] != _seenHere[i] || right[i] != _seenByJudge[i]) continue;
                var cell = new GridCell(i / Map.Width, i % Map.Width);
                if (Bombs.Exists(b => b.OnItsWay && b.Cell.Equals(cell))) continue;
                takenOver++;
                Map.Cells[i] = judge.Map.Cells[i];
                Pickups.RemoveAll(p => p.Cell.Equals(cell));
                foreach (var p in judge.Pickups)
                    if (!p.Consumed && p.Cell.Equals(cell)) Pickups.Add(new FieldPickup { SceneId = p.SceneId, Cell = cell, Hidden = p.Hidden });
                FieldObjects.RemoveAll(f => f.Cell.Equals(cell));
                foreach (var f in judge.FieldObjects)
                    if (f.Cell.Equals(cell))
                        FieldObjects.Add(new BattleFieldObject
                        {
                            Id = _nextFieldObjectId++, ActionId = f.ActionId, OwnerId = f.OwnerId, Cell = cell,
                            PassableBy = new HashSet<ushort>(f.PassableBy)
                        });
                Bombs.RemoveAll(b => b.Cell.Equals(cell));
                foreach (var b in judge.Bombs)
                    if (b.Cell.Equals(cell))
                        Bombs.Add(new ActiveBomb
                        {
                            BombId = _nextBombId++, OwnerId = b.OwnerId, Cell = cell, Power = b.Power, PlacedAtMs = b.PlacedAtMs,
                            ExplodeAtMs = b.ExplodeAtMs, FlightUntilMs = b.FlightUntilMs, RemoteOwned = b.OwnerId != LocalPlayerId
                        });
            }
            _seenHere = here;
            _seenByJudge = right;
            return takenOver;
        }

        /// <summary>One number per cell for its map element and everything lying in it, whatever the order of the lists.</summary>
        private long[] CellStates()
        {
            var states = new long[Map.Cells.Length];
            void Add(GridCell cell, long what)
            {
                if (!Map.InBounds(cell.Row, cell.Col)) return;
                long mixed = unchecked((what + 1) * -7046029254386353131L);
                states[cell.Row * Map.Width + cell.Col] += mixed ^ (long)((ulong)mixed >> 29);
            }
            for (int i = 0; i < states.Length; i++)
            {
                var c = Map.Cells[i];
                // How many more hits a wall takes only the judge counts.
                states[i] = ((long)c.MapElementId << 16) + (c.Durability > 0 ? 256 : 0) + ((int)c.Collision << 1) + (c.MapElementOccupied ? 1 : 0);
            }
            foreach (var p in Pickups) if (!p.Consumed) Add(p.Cell, p.SceneId * 2L + (p.Hidden ? 1 : 0));
            foreach (var f in FieldObjects) Add(f.Cell, (1L << 40) + f.ActionId);
            foreach (var b in Bombs) Add(b.Cell, (2L << 56) + ((long)b.OwnerId << 32) + b.PlacedAtMs);
            return states;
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

        /// <summary>GAME_OVER settlement mode byte (server protocol/game/enums.go): 0 competitive, 2 adventure.</summary>
        public const byte SettlementGameModeCompetitive = 0;

        /// <summary>
        /// Set before <see cref="Initialize"/> for an adventure (PVE) room. Adventure keeps the GAME_BEGIN.GameTime
        /// scalar; competitive rooms take their deadline from the native rule object instead.
        /// </summary>
        public bool IsAdventureMatch { get; set; }

        /// <summary>
        /// Round deadline of the native rule object (vtable slot 9, server mapdata/catalog.go RoundDurationMS):
        /// 180 s for wrestle (4) and treasure (5), 240 s for every other competitive rule.
        /// </summary>
        public static uint GetDefaultDurationMsForRule(uint nativeRule) =>
            (nativeRule == 4 || nativeRule == 5) ? 180_000u : 240_000u;

        /// <summary>Rule 5 victory target per team member (server match/competitive_treasure.go TreasureTargetPerTeamMember).</summary>
        public const uint TreasureTargetPerTeamMember = 22;

        /// <summary>Rule 5: the carried gem value of one team, the figure the server compares with the target.</summary>
        public uint GetTeamTreasureScore(byte teamId)
        {
            uint total = 0;
            foreach (var a in Actors)
                if (a.TeamId == teamId) total += a.TreasureScore;
            return total;
        }

        /// <summary>
        /// Rule 5: 22 points per member the team started with. The server ends the round when a gem pickup (0x0FAD)
        /// takes a team to its target, and otherwise at the 180 s deadline; this client never concludes rule 5 itself.
        /// </summary>
        public uint GetTeamTreasureTarget(byte teamId)
        {
            uint members = 0;
            foreach (var a in Actors)
                if (a.TeamId == teamId) members++;
            return members * TreasureTargetPerTeamMember;
        }

        public void Initialize(GameBeginData beginData, LoadedMapData sourceMap, ushort localPlayerId, bool usesFreeRule, bool judged = false)
        {
            GameId = beginData.GameId;
            LocalPlayerId = localPlayerId;
            ArbitratorPlayerId = judged ? JudgePlayerId : beginData.ArbitratorPlayerId;
            ElapsedMs = 0;
            IsFinished = false;
            Map = sourceMap.Clone();
            NativeRule = Map.NativeRule > 0 ? Map.NativeRule : 1u;
            Lifecycle = GetLifecycleForRule(NativeRule);
            // Client.exe renders the competitive countdown from the rule object; GAME_BEGIN.GameTime is a legacy scalar
            // (always 240000 for competitive rooms) and not the per-rule deadline (server protocol/game/game_begin.go).
            bool nativeRuleClock = !IsOfflineSoloMode && !IsAdventureMatch;
            RoundDurationMs = nativeRuleClock || beginData.GameTimeMs == 0 ? GetDefaultDurationMsForRule(NativeRule) : beginData.GameTimeMs;
            Actors.Clear();
            Bombs.Clear();
            Flames.Clear();
            Pickups.Clear();
            ScheduledPickups.Clear();
            _flyingPickups.Clear();
            _burntPickups.Clear();
            _lastPickupDispatchMs = 0;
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
            _seenHere = _seenByJudge = null;
            _seenRemoteBombs.Clear();
            _seenBunActions.Clear();
            _seenItemUses.Clear();
            _durabilitySeenHarms.Clear();
            _durabilitySeenDeaths.Clear();
            _durabilityDeathsBeforeHarm.Clear();
            _nextBombId = 1;
            _nextFieldObjectId = 1;
            _nextProjectileId = 1;
            _offlineBossSkillNextMs = 7000;
            _offlineMachineWaveNextMs = 6000;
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

            // Native rule 3: one bun house per spawn side, one home bun per team member.
            InitializeBunObjective();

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
                RemoteOwned = false,
                OnItsWay = emitWire && ArbitratorPlayerId == JudgePlayerId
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
                ExpireActorStatusesAndTransformations(stepStartMs);
                StepTimedRespawns();
                LandFlyingPickups();
                ResolveActionProjectiles(stepStartMs);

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
                DispatchPickups();
                if (local != null && local.State == ActorLifeState.Active && CheckLocalFlameHit(local))
                    effectiveInput = BattleDirection.None;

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

                // 5. DiffGrid handlers in native order: pickups, placed fields (Trap 41 / Banana 42 / Glue 43), then
                //    trap/rescue/kill contact, oxygen timers & modes. step.go releases the leave-only field passes
                //    after movement and again right before these handlers, i.e. against the post-movement positions.
                ReleaseFieldObjectPassThrough();
                ResolveLocalPickupContacts();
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

        /// <summary>
        /// When an element hit at this time is gone. The native client counts the 500 ms from when it hears of it; in a judged
        /// round all screens have the judge's clock, so it is gone everywhere at the same moment.
        /// </summary>
        private uint MapRetirementEnd(uint hitAtMs) =>
            (ArbitratorPlayerId == JudgePlayerId ? hitAtMs : ElapsedMs) + MapDestructionMs;

        /// <summary>Starts the native destruction countdown of one map element cell (no-op if already retiring).</summary>
        private void BeginMapRetirement(int row, int col, uint hitAtMs)
        {
            if (!Map.InBounds(row, col)) return;
            int idx = row * Map.Width + col;
            var tile = Map.Cells[idx];
            if (tile.IsRetiring || tile.Collision == CellCollision.Open && !tile.MapElementOccupied) return;
            tile.RetireAtMs = MapRetirementEnd(hitAtMs);
            tile.RetireHitMs = hitAtMs;
            Map.Cells[idx] = tile;
        }

        /// <summary>
        /// native_scene_lifecycle.go beginMapRetirement: an element hit again during its countdown keeps the later retirement
        /// time, so the 500 ms restart from this hit.
        /// </summary>
        private void RestartMapRetirement(int row, int col, uint hitAtMs)
        {
            if (!Map.InBounds(row, col)) return;
            int idx = row * Map.Width + col;
            // Once the countdown has run out on the arbitrator an explosion no longer hits the element, even if a late notice
            // keeps it standing here a little longer. (An older notice wraps to a huge difference and is ignored too.)
            if (!Map.Cells[idx].IsRetiring || hitAtMs - Map.Cells[idx].RetireHitMs >= MapDestructionMs) return;
            Map.Cells[idx].RetireAtMs = MapRetirementEnd(hitAtMs);
            Map.Cells[idx].RetireHitMs = hitAtMs;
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

        internal byte GetEffectiveSpeedRate(BattleActor actor, BattleDirection dir)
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

        internal byte GetEffectiveBombCapacity(BattleActor actor)
        {
            if (TryGetTransformation(actor.TransformationSceneId, out var td) && td.BombCapacity > 0)
                return td.BombCapacity;
            return actor.BombCapacity;
        }

        /// <summary>
        /// Timed movement statuses and avatar forms end strictly after their expiry on the pre-movement clock
        /// (movement_status.go expireMovementStatuses, actor_state.go expireTransformations): the update that starts
        /// exactly at the expiry instant still moves with the effect.
        /// </summary>
        private void ExpireActorStatusesAndTransformations(uint stepStartMs)
        {
            foreach (var actor in Actors)
            {
                if (actor.MovementStatus != MovementStatusKind.None &&
                    actor.MovementStatus != MovementStatusKind.ForcedSlide &&
                    actor.MovementStatusExpiresAtMs > 0 && stepStartMs > actor.MovementStatusExpiresAtMs)
                {
                    actor.MovementStatus = MovementStatusKind.None;
                    actor.MovementStatusExpiresAtMs = 0;
                    actor.MoveRemainder = 0;
                }
                if (actor.TransformationSceneId != 0 && actor.TransformationExpiresAtMs != 0 && stepStartMs > actor.TransformationExpiresAtMs)
                {
                    bool canRecover = true;
                    if (TryGetTransformation(actor.TransformationSceneId, out var td) && td.RecoverOnlyOnOpenCell)
                    {
                        // actor_state.go expireTransformations: recovery waits while the centre is over any static map
                        // object, including a walkable one.
                        var c = actor.CurrentCell;
                        if (!Map.InBounds(c.Row, c.Col)) canRecover = false;
                        else
                        {
                            var recoverTile = Map.GetCell(c.Row, c.Col);
                            canRecover = recoverTile.Collision == CellCollision.Open && !recoverTile.MapElementOccupied;
                        }
                    }
                    if (canRecover)
                    {
                        // NOTIFY_RECOVER_PLAYER_AVATAR is the arbitrator's decision (server requireAvatarRecoveryAuthority);
                        // other clients only predict the same shared-clock expiry locally.
                        EndTransformation(actor, emitWire: !IsOfflineSoloMode && LocalPlayerId == ArbitratorPlayerId);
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

        /// <summary>
        /// NOTIFY_PLAYER_RELIVE (0x0FBA) is authored by the elected arbitrator alone (server requireMatchArbitrator +
        /// match RecordRespawn): it times every defeated participant and publishes the destination cell. Every other
        /// client, the defeated player's own included, stays down until that notification arrives.
        /// </summary>
        private void StepTimedRespawns()
        {
            if (Lifecycle != BattleLifecycleKind.TimedRespawn || !IsSceneAuthority) return;
            foreach (var actor in Actors)
            {
                if (actor.State != ActorLifeState.Dead || actor.Departed) continue;
                if (actor.RespawnAtMs == 0)
                {
                    // A defeat learned from the wire, or inherited together with the arbitrator role, starts its delay here.
                    actor.RespawnAtMs = ElapsedMs + TimedRespawnDelayMs;
                    continue;
                }
                if (ElapsedMs < actor.RespawnAtMs) continue;
                ReviveActorAt(actor, actor.SpawnCell);
                if (!IsOfflineSoloMode)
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

        /// <summary>Restores a defeated (or still trapped) actor at the centre of the cell selected by the rule object.</summary>
        private void ReviveActorAt(BattleActor actor, GridCell cell)
        {
            if (!actor.IsLocal) StopRemoteMotion(actor);
            actor.State = ActorLifeState.Active;
            actor.TrappedElapsedMs = 0;
            actor.RespawnAtMs = 0;
            actor.Moving = false;
            actor.MoveRemainder = 0;
            actor.PosX = cell.Col * CellSizePixels + CellSizePixels / 2;
            actor.PosY = cell.Row * CellSizePixels + CellSizePixels / 2;
            actor.PreviousPosX = actor.PosX;
            actor.PreviousPosY = actor.PosY;
            actor.TargetPosX = actor.PosX;
            actor.TargetPosY = actor.PosY;
            actor.NativePassActive = false;
            actor.NativePassCollisionValid = false;
            actor.ShieldActiveUntilMs = ElapsedMs + RespawnProtectionMs;
            StepAudioCues |= BattleAudioCue.Respawn;
        }

        /// <summary>pickup_dispatch.go activatePendingPickupDispatches: a dropped item can be touched once it has landed.</summary>
        private void LandFlyingPickups()
        {
            for (int i = 0; i < _flyingPickups.Count; i++)
            {
                FlyingPickup landed = _flyingPickups[i];
                if (landed.LandsAtMs > ElapsedMs) continue;
                _flyingPickups.RemoveAt(i--);
                RetireSceneObjectsAtCell(landed.Cell);
                if (landed.SceneId == 42 || landed.SceneId == 43)
                    PlaceFieldObject((byte)landed.SceneId, 0, landed.Cell, replaceCellContents: false);
                else
                    Pickups.Add(new FieldPickup { SceneId = landed.SceneId, Cell = landed.Cell, Hidden = false });
            }
        }

        /// <summary>
        /// pickup_dispatch.go dispatchRecycledPickups (005e280c / 0060e288): at most once in 30 s one bird brings back
        /// everything burnt since the last one, together with the timed supply that has come due, onto free cells.
        /// Burnt items that find no cell are lost; timed ones wait for the next bird.
        /// </summary>
        private void DispatchPickups()
        {
            if (!IsSceneAuthority || ElapsedMs < _lastPickupDispatchMs + PickupDispatchIntervalMs) return;
            List<ScheduledPickup> due = ScheduledPickups.FindAll(s => s.DueMs <= ElapsedMs);
            int burnt = _burntPickups.Count;
            if (burnt == 0 && due.Count == 0) return;
            List<GridCell> cells = PickFreeCells(burnt + due.Count);
            int timed = Math.Min(Math.Min(Math.Max(0, cells.Count - burnt), due.Count), 32);
            burnt = Math.Min(Math.Min(burnt, cells.Count), NativePickupListMaximum);
            var bird = new DispatchItemEventData { Time = ElapsedMs };
            for (int i = 0; i < burnt; i++)
                bird.Items.Add(new DispatchedGameItem { ItemId = _burntPickups[i], Row = (byte)cells[i].Row, Col = (byte)cells[i].Col });
            for (int i = 0; i < timed; i++)
                bird.DelayedItems.Add(new DispatchedGameItem
                {
                    ItemId = due[i].SceneId, DispatchTime = due[i].DueMs,
                    Row = (byte)cells[burnt + i].Row, Col = (byte)cells[burnt + i].Col
                });
            ApplyPickupDispatch(bird);
            if (IsOfflineSoloMode) return;
            byte[] body = bird.Marshal();
            OutgoingPeerEvents.Add((GameEventSchemas.NotifyDispatchItem, body));
            OutgoingTcpEvents.Add((GameEventSchemas.NotifyDispatchItem, body));
        }

        /// <summary>
        /// Both sides of 0x0FAE (replay_checkpoint.go ApplyVerifiedPickupDispatch). Everybody also keeps the two waiting
        /// lists in step, so whoever becomes the host later does not send the same items again.
        /// </summary>
        private void ApplyPickupDispatch(DispatchItemEventData bird)
        {
            _lastPickupDispatchMs = bird.Time;
            _burntPickups.Clear();
            foreach (var sent in bird.DelayedItems)
            {
                // 005e2771 removes one matching record by moving the last one into its place.
                int at = ScheduledPickups.FindIndex(s => s.SceneId == sent.ItemId && s.DueMs == sent.DispatchTime);
                if (at < 0) continue;
                ScheduledPickups[at] = ScheduledPickups[ScheduledPickups.Count - 1];
                ScheduledPickups.RemoveAt(ScheduledPickups.Count - 1);
            }
            int count = Math.Min(bird.Items.Count + bird.DelayedItems.Count, NativePickupListMaximum);
            for (int i = 0; i < count; i++)
            {
                var item = i < bird.Items.Count ? bird.Items[i] : bird.DelayedItems[i - bird.Items.Count];
                var cell = new GridCell(item.Row, item.Col);
                if (item.ItemId == 0 || !Map.InBounds(cell.Row, cell.Col)) continue;
                RetireSceneObjectsAtCell(cell);
                _flyingPickups.Add(new FlyingPickup
                {
                    SceneId = item.ItemId, Cell = cell,
                    DropsAtMs = bird.Time + PickupDropMs(cell), LandsAtMs = bird.Time + PickupFlightMs(bird.Time, cell)
                });
            }
        }

        /// <summary>
        /// pickup_dispatch.go nativePickupDispatchDelayMS: the bird enters at x = 800, crosses 1 px in 5 ms and drops an
        /// item in its column, which then slides to its row at 400 px/s. The message does not carry the bird's random
        /// path: whoever decides draws it from the dispatch time, so that a judged round's clients agree on the moment;
        /// behind another host only the reference's 200 ms guard is known.
        /// </summary>
        private uint PickupFlightMs(uint dispatchTimeMs, GridCell cell)
        {
            uint flight = PickupDropMs(cell);
            if (!IsSceneAuthority && ArbitratorPlayerId != JudgePlayerId) return flight + 200u;
            PickupBirdPath(dispatchTimeMs, out int startY, out int slope);
            uint cross = (flight / MovementProjectionStepMs + 1) * MovementProjectionStepMs; // the first step past the column
            int row = (startY * 5000 + (int)cross * slope) / 5000 / CellSizePixels;
            return cross + (uint)Math.Abs(row - cell.Row) * 100u;
        }

        private static uint PickupDropMs(GridCell cell) => (uint)Math.Max(0, 800 - (cell.Col + 1) * CellSizePixels) * 5u;

        private static void PickupBirdPath(uint dispatchTimeMs, out int startY, out int slope)
        {
            ulong random = dispatchTimeMs;
            startY = 200 + (int)(NextRandom(ref random) % 200u);
            slope = (int)(NextRandom(ref random) % 250u) - 125; // thousandths of a pixel down per pixel across
        }

        /// <summary>
        /// For the screen: where the last bird is, in map pixels, this long after it set off. Behind another host it is the
        /// path our own host would take, because the message does not tell the real one.
        /// </summary>
        public void PickupBirdAt(float flownMs, out float x, out float y)
        {
            PickupBirdPath(_lastPickupDispatchMs, out int startY, out int slope);
            x = 800f - flownMs / 5f;
            y = startY + flownMs * slope / 5000f;
        }

        /// <summary>
        /// active_item.go resolveActionProjectiles runs after the previous update's clock advance, so a dart/axe lands
        /// on the pre-movement clock of this update; the target bubble then detonates in this update's explosion pass.
        /// </summary>
        private void ResolveActionProjectiles(uint stepStartMs)
        {
            for (int i = Projectiles.Count - 1; i >= 0; i--)
            {
                var proj = Projectiles[i];
                if (proj.ResolveAtMs > stepStartMs) continue;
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
                    return a == null || a.State == ActorLifeState.Dead || !FootprintOverlapsCell(a.PosX, a.PosY, obj.Cell);
                });
            }
        }

        /// <summary>
        /// active_item.go resolveFieldObjectContacts: a field triggers when an active, unprotected actor's centre
        /// crosses into its cell (DiffGrid) and that actor holds no leave-only pass. Online every client reports only
        /// its own contact: a capture trap (41) goes through the 0x0FA5 hit path, the movement fields (42/43) through
        /// the 0x0FAC request / 0x0FAD confirmation pair.
        /// </summary>
        private void ResolveFieldObjectContacts()
        {
            // Oldest object first, as the engine's append-ordered list: stacked fields trigger in placement order.
            for (int i = 0; i < FieldObjects.Count; i++)
            {
                var obj = FieldObjects[i];
                bool consumed = false;
                foreach (var actor in Actors)
                {
                    if (actor.State != ActorLifeState.Active || actor.IsInvulnerable(ElapsedMs)) continue;
                    if (!actor.CrossedCellThisStep || !actor.CurrentCell.Equals(obj.Cell) || obj.PassableBy.Contains(actor.PlayerId)) continue;
                    if (!IsOfflineSoloMode && !actor.IsLocal) continue;

                    if (obj.ActionId == 41) // Capture Trap
                    {
                        if (actor.IsLocal)
                        {
                            if (actor.IsTransformed) HitLocalAvatar(actor);
                            else TrapLocalActor(actor);
                        }
                        else if (actor.IsTransformed)
                        {
                            ApplyAvatarHit(actor);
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
                    if (obj.ActionId != 42 && obj.ActionId != 43) continue;

                    if (IsSceneAuthority)
                    {
                        // 42 Banana Peel -> forced slide, 43 Slow Glue -> 10 s speed rate 2.
                        InstallFieldMovementStatus(actor, obj.ActionId);
                        consumed = true;
                    }
                    if (!IsOfflineSoloMode)
                    {
                        var fieldMsg = new PlayerItemEventMessage
                        {
                            PlayerId = actor.PlayerId,
                            ClientTime = ElapsedMs,
                            ItemId = obj.ActionId,
                            PosX = (ushort)Math.Max(0, actor.PosX),
                            PosY = (ushort)Math.Max(0, actor.PosY)
                        };
                        byte[] fieldBody = fieldMsg.Marshal();
                        ushort schema = consumed ? GameEventSchemas.NotifyPlayerGetItem : GameEventSchemas.RequestGetItem;
                        OutgoingPeerEvents.Add((schema, fieldBody));
                        OutgoingTcpEvents.Add((schema, fieldBody));
                    }
                    break;
                }
                if (consumed) FieldObjects.RemoveAt(i--);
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
        /// silently after <see cref="RemoteExplosionFallbackGraceMs"/>. Not in a judged round: the judge runs on this very
        /// machine, so its word cannot get lost, and a bubble that reached it late bursts later there than its fuse says.
        /// </summary>
        private void StepDueBombs()
        {
            if (Bombs.Count == 0) return;
            bool authority = IsOfflineSoloMode || LocalPlayerId == ArbitratorPlayerId;
            SyncNativeBombLinks();
            if (!authority && ArbitratorPlayerId == JudgePlayerId) return;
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
                        _burntPickups.Add(p.SceneId);
                    }
                }
                // pickup_dispatch.go destroyBlastObjectsAtCell: movement fields 42/43 enter the same 0x0FBF list under
                // their own scene ids, and every field object in the cell (a capture trap included) is retired.
                for (int f = FieldObjects.Count - 1; f >= 0; f--)
                {
                    var field = FieldObjects[f];
                    if (!field.Cell.Equals(cell)) continue;
                    if (emitWire && (field.ActionId == 42 || field.ActionId == 43))
                    {
                        if (burnedItems == null) burnedItems = new ItemsExplodedEventData { PlayerId = LocalPlayerId, Time = ElapsedMs };
                        burnedItems.Items.Add((field.ActionId, (byte)cell.Row, (byte)cell.Col));
                        _burntPickups.Add(field.ActionId);
                    }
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
            if (!isCenter && tile.Durability > 0 && _blastWallSeen.Add(cell))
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
            if (tile.IsRetiring)
            {
                RestartMapRetirement(cell.Row, cell.Col, ElapsedMs);
                return false; // no second destroyed event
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
            BeginMapRetirement(cell.Row, cell.Col, ElapsedMs);
            return true;
        }

        /// <summary>
        /// Native hit path for the local actor (FUN_005d3ec1 / 0x0FA5): compares the actor's centre cell with
        /// flames at their impact instant only. The +/-19 body overlapping a flame from the adjacent cell is the
        /// original game's 半身 safe position.
        /// </summary>
        /// <returns>True when the hit consumed an avatar form, which also cancels this frame's movement (step.go).</returns>
        private bool CheckLocalFlameHit(BattleActor local)
        {
            if (local == null || local.State != ActorLifeState.Active || local.IsInvulnerable(ElapsedMs)) return false;
            if (!HasImpactingFlameAt(local.CurrentCell)) return false;
            if (local.IsTransformed)
            {
                HitLocalAvatar(local);
                return true;
            }
            if (Lifecycle == BattleLifecycleKind.NativeDurability && local.NativeHitPoints > 0)
            {
                HitLocalDurabilityLayer(local);
                return false;
            }
            TrapLocalActor(local);
            return false;
        }

        /// <summary>
        /// Rules 7/8 body hit on the local actor: one of the four layers is spent and reported as the 0x10F4 marker
        /// (LossHP = 0). The native client follows every such record with 0x0FA7 carrying the same Time/PosX/PosY and
        /// applies the death itself only once the last layer is gone. The Type-2 relay is byte-transparent, so peers
        /// receive both records for every layer and pair them as one hit exactly like the server's mirror does
        /// (server match/competitive_durability.go; receive side: ApplyDurabilityHarmReport / ApplyDurabilityDeathReport).
        /// </summary>
        private void HitLocalDurabilityLayer(BattleActor local)
        {
            local.NativeHitPoints--;
            local.ShieldActiveUntilMs = ElapsedMs + DurabilityHitProtectionMs;
            StepAudioCues |= BattleAudioCue.Damage;
            var harmed = EmitLocalHarm(local, isAvatar: false);
            if (local.NativeHitPoints == 0)
            {
                MarkActorDefeated(local);
                StepAudioCues |= BattleAudioCue.Eliminated;
            }
            var dieMsg = new PlayerDeathMessage
            {
                PlayerId = local.PlayerId, ClientTime = harmed.Time, PosX = harmed.PosX, PosY = harmed.PosY
            };
            byte[] dBody = dieMsg.Marshal();
            OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerDie, dBody));
            OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerDie, dBody));
        }

        private EntityHarmedEventData EmitLocalHarm(BattleActor local, bool isAvatar)
        {
            var harmed = new EntityHarmedEventData
            {
                ObjectId = local.PlayerId, Time = ElapsedMs,
                PosX = (ushort)Math.Max(0, local.PosX), PosY = (ushort)Math.Max(0, local.PosY),
                IsAvatar = isAvatar, LossHp = 0
            };
            byte[] hBody = harmed.Marshal();
            OutgoingPeerEvents.Add((ModeEventSchemas.PlayerBeHarmed, hBody));
            OutgoingTcpEvents.Add((ModeEventSchemas.PlayerBeHarmed, hBody));
            return harmed;
        }

        /// <summary>
        /// Rules 7/8 receive side of 0x10F4, ported from server match/competitive_durability.go RecordNativeHarm. A
        /// real-client room is a byte-transparent Type-2 relay (probe/room_peer_udp.go handleLegacyUDPMulticast), so
        /// the producer's records arrive unfiltered: each body hit spends one layer and announces the 0x0FA7 that
        /// follows it; IsAvatar spends only the transformed shell and announces nothing.
        /// </summary>
        private void ApplyDurabilityHarmReport(BattleActor actor, EntityHarmedEventData h)
        {
            if (actor.Departed || !_durabilitySeenHarms.Add((actor.PlayerId, h.Time, h.PosX, h.PosY, h.IsAvatar, h.LossHp))) return;
            StepAudioCues |= BattleAudioCue.Damage;
            if (h.IsAvatar)
            {
                if (actor.IsTransformed)
                {
                    if (!actor.IsLocal) StopRemoteMotion(actor);
                    ApplyAvatarHit(actor);
                }
                return;
            }
            // Its death record overtook this harm record: that hit already spent its layer.
            if (_durabilityDeathsBeforeHarm.Remove((actor.PlayerId, h.Time, h.PosX, h.PosY))) return;
            if (actor.PendingDurabilityReports < byte.MaxValue) actor.PendingDurabilityReports++;
            SpendDurabilityLayer(actor);
        }

        /// <summary>
        /// Rules 7/8 receive side of 0x0FA7, ported from server match/competitive_durability.go
        /// RecordNativeDurabilityDeath: the record follows every body hit ("the client reports 0x0FA7 after every
        /// non-avatar harm, but only applies it locally when its four-drop durability reached zero"). It pairs with the
        /// 0x10F4 before it and spends a layer itself only when no harm record announced it (a roaming rule NPC's hit).
        /// </summary>
        /// <returns>True once the last layer is gone, i.e. this record is the actor's death.</returns>
        private bool ApplyDurabilityDeathReport(BattleActor actor, PlayerDeathMessage died)
        {
            var key = (actor.PlayerId, died.ClientTime, died.PosX, died.PosY);
            if (!_durabilitySeenDeaths.Add(key)) return false;
            if (actor.PendingDurabilityReports > 0)
            {
                actor.PendingDurabilityReports--;
            }
            else if (actor.NativeHitPoints > 0)
            {
                SpendDurabilityLayer(actor);
                _durabilityDeathsBeforeHarm.Add(key);
                StepAudioCues |= BattleAudioCue.Damage;
            }
            return actor.NativeHitPoints == 0;
        }

        private void SpendDurabilityLayer(BattleActor actor)
        {
            if (actor.NativeHitPoints > 0) actor.NativeHitPoints--;
            actor.ShieldActiveUntilMs = ElapsedMs + DurabilityHitProtectionMs;
        }

        /// <summary>
        /// Avatar hit (actor_state.go resetActorOnHit + endTransformation): the expendable form is consumed instead of
        /// trapping the actor; the movement modifier is cleared, the actor faces down and gains the 3 s protection.
        /// </summary>
        private void ApplyAvatarHit(BattleActor actor)
        {
            actor.Moving = false;
            ClearMovementStatus(actor);
            actor.Facing = BattleDirection.Down;
            EndTransformation(actor, emitWire: false);
        }

        /// <summary>
        /// Local avatar hit: the owning client reports it as 0x0FA5 with IsAvatar=1 plus the forced hit checkpoint.
        /// NOTIFY_RECOVER_PLAYER_AVATAR (0x10E0) is reserved for the arbitrator's timed recovery. In the durability
        /// rules 7/8 the same hit travels through the shared 0x10F4 record instead: IsAvatar=1 spends only the shell,
        /// keeps every layer and is not followed by 0x0FA7 (server match RecordNativeHarm).
        /// </summary>
        private void HitLocalAvatar(BattleActor local)
        {
            ApplyAvatarHit(local);
            StepAudioCues |= BattleAudioCue.Damage;
            if (Lifecycle == BattleLifecycleKind.NativeDurability)
            {
                EmitLocalHarm(local, isAvatar: true);
            }
            else
            {
                var hitMsg = new PlayerExplodedMessage
                {
                    PlayerId = local.PlayerId,
                    ClientTime = ElapsedMs,
                    PosX = (ushort)Math.Max(0, local.PosX),
                    PosY = (ushort)Math.Max(0, local.PosY),
                    IsAvatar = true
                };
                byte[] body = hitMsg.Marshal();
                OutgoingPeerEvents.Add((GameEventSchemas.PlayerBeExploded, body));
                OutgoingTcpEvents.Add((GameEventSchemas.PlayerBeExploded, body));
            }
            EmitLocalHitCheckpoint(local);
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

        /// <summary>
        /// Local pickup collection (pickup.go resolvePickupContacts; blocked if the duck form cannot collect items).
        /// FUN_0060c518 runs from the DiffGrid handler only when the actor centre crosses into a new cell, and before
        /// the placed-field and actor contact handlers of the same frame (step.go).
        /// </summary>
        private void ResolveLocalPickupContacts()
        {
            BattleActor local = LocalActor;
            if (local == null) return;
            bool localCanCollect = !TryGetTransformation(local.TransformationSceneId, out var localTd) || localTd.CanCollectItems;
            if (local.State == ActorLifeState.Active && localCanCollect && local.CrossedCellThisStep)
            {
                GridCell lc = local.CurrentCell;
                foreach (var pickup in Pickups)
                {
                    if (pickup.Hidden || pickup.Consumed || !pickup.Cell.Equals(lc)) continue;
                    var itemMsg = new PlayerItemEventMessage
                    {
                        PlayerId = local.PlayerId,
                        ClientTime = ElapsedMs,
                        ItemId = pickup.SceneId,
                        PosX = (ushort)local.PosX,
                        PosY = (ushort)local.PosY
                    };
                    byte[] itemBody = itemMsg.Marshal();
                    if (IsSceneAuthority)
                    {
                        // The elected rule object owns the scene registry: it consumes the item and publishes 0x0FAD.
                        pickup.Consumed = true;
                        ApplyPickupEffect(local, pickup.SceneId, pickup.Cell);
                        StepAudioCues |= BattleAudioCue.Pickup;
                        OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerGetItem, itemBody));
                        OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerGetItem, itemBody));
                    }
                    else
                    {
                        // 0x0FAC is contact intent only (pickup.go resolvePickupContacts): the object stays in the scene
                        // and its attribute is applied exactly once, by the arbitrator's 0x0FAD.
                        OutgoingPeerEvents.Add((GameEventSchemas.RequestGetItem, itemBody));
                        OutgoingTcpEvents.Add((GameEventSchemas.RequestGetItem, itemBody));
                    }
                }
            }
        }

        private void StepCombatAndPickups(uint deltaMs)
        {
            BattleActor local = LocalActor;
            bool isJudge = LocalPlayerId == JudgePlayerId;
            if (local == null && !isJudge) return;

            // 1. Flame hits were sampled once at the explosion instant before movement (CheckLocalFlameHit).
            // 2. Pickups and placed fields were resolved by ResolveLocalPickupContacts / ResolveFieldObjectContacts.

            // 3. Contact rescue/kill with trapped actors: rule-1 producer 0060c148 tests both coordinate deltas
            //    strictly against 41.0, and only when the active actor crossed a cell boundary (server actor_state.go).
            if (local != null && local.State == ActorLifeState.Active && local.CrossedCellThisStep)
            {
                foreach (var other in Actors)
                {
                    if (other.PlayerId == local.PlayerId || other.State != ActorLifeState.Trapped) continue;
                    if (IsNativeContact(local, other))
                    {
                        bool rescue = other.TeamId == local.TeamId;
                        // The request carries the contacting actor's own coordinates (server projectInteractionRequest).
                        var inter = new PlayerInteractionMessage
                        {
                            PlayerId = local.PlayerId,
                            ClientTime = ElapsedMs,
                            DestinationPlayerId = other.PlayerId,
                            PosX = (ushort)Math.Max(0, local.PosX),
                            PosY = (ushort)Math.Max(0, local.PosY)
                        };
                        if (IsSceneAuthority)
                        {
                            // The elected rule object resolves its own contact and publishes the outcome directly.
                            if (rescue) ResolveRescueAsAuthority(inter);
                            else ResolveKillAsAuthority(inter);
                        }
                        else
                        {
                            // Contact is intent only (actor_state.go resolveActorContacts under NativeOutcomeAuthority):
                            // the trapped actor changes state exactly once, on the arbitrator's 0x0FAB / 0x0FA9.
                            ushort schema = rescue ? GameEventSchemas.RequestSavePlayer : GameEventSchemas.RequestKillPlayer;
                            byte[] interBody = inter.Marshal();
                            OutgoingPeerEvents.Add((schema, interBody));
                            OutgoingTcpEvents.Add((schema, interBody));
                        }
                    }
                }
            }

            // 4. Trapped oxygen countdown -> Death (0x0FA7) + Death Drops. Each player counts its own; in a judged round
            //    only the judge's word counts, or "I ran out of air" and "I was finished off" could both be true.
            foreach (var trapped in Actors)
            {
                if (trapped.State != ActorLifeState.Trapped || !(trapped.IsLocal || isJudge)) continue;
                trapped.TrappedElapsedMs += deltaMs;
                if (trapped.TrappedElapsedMs < trapped.OxygenMs || (ArbitratorPlayerId == JudgePlayerId && !isJudge)) continue;
                var drops = ScatterDeathDrops(trapped);
                if (!trapped.IsLocal) StopRemoteMotion(trapped);
                MarkActorDefeated(trapped);
                StepAudioCues |= BattleAudioCue.Eliminated;
                var dieMsg = new PlayerDeathMessage
                {
                    PlayerId = trapped.PlayerId,
                    ClientTime = ElapsedMs,
                    PosX = (ushort)trapped.PosX,
                    PosY = (ushort)trapped.PosY
                };
                foreach (var d in drops)
                    dieMsg.Items.Add(new GameItemCell { ItemId = d.SceneId, Row = (byte)d.Cell.Row, Column = (byte)d.Cell.Col });
                byte[] body = dieMsg.Marshal();
                OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerDie, body));
                OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerDie, body));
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
                    // 0x10E0 belongs to the arbitrator's timed recovery (server requireAvatarRecoveryAuthority); a hit on
                    // the local avatar is reported by its owner exactly like a flame hit.
                    if (local.IsTransformed) HitLocalAvatar(local);
                    else TrapLocalActor(local);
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
                                    PlaceFieldObject(43, boss.BossId, ac, replaceCellContents: true);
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
                // A competitive Boss is owned by the elected arbitrator: every other client learns its damage from the
                // arbitrator's 0x10F4 and must not spend the same hit a second time from its own flame view.
                bool canReportBoss = IsOfflineSoloMode || boss.IsPve || LocalPlayerId == ArbitratorPlayerId;
                if (!canReportBoss) continue;
                if (ElapsedMs - boss.LastDamagedMs < 600 || !HasFlameAt(boss.CurrentCell)) continue;
                boss.LastDamagedMs = ElapsedMs;
                ushort loss = boss.MaxHp <= 100 ? (ushort)1 : (ushort)500;
                boss.Hp = Math.Max(0, boss.Hp - loss);
                StepAudioCues |= BattleAudioCue.Damage;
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
            if (UsesNativeBunObjective) DropBunsOfDefeatedCarriers();
            if (local != null && local.State == ActorLifeState.Active)
            {
                // Online Rule 3 (抢包子): native bun houses (Rule1BattleSimulation.BunObjective.cs).
                // Rule 6 (sculpture) shares the 0x0FB6..0x0FB9 packet family with different semantics (fragment
                // material types 12..16, server competitive_sculpture.go) and is not simulated here; it must not
                // borrow the bun flow.
                StepLocalBunObjective(local);

                // Rule 13 (tank base) is not simulated online: the native base accepts exactly +30 (own repair),
                // -10 and armoured -5 (server match/competitive.go RecordTankBaseHPChange) from producers this
                // client does not reproduce, so no 0x15B3 report is authored here.
            }

            // Native-arbitrator conclusion (server mapdata/catalog.go CompetitiveConclusionNativeArbitrator). This client
            // authors GAME_OVER only for the rules whose objective it tracks exactly: 3 (bun houses) and 7/8 (last team
            // with a durability layer left). Rules 4/5/6/13 keep their kill / treasure / sculpture / base records on the
            // server, which closes the round itself at the native deadline (match/competitive.go ConcludeTimeout).
            bool nativeBun = UsesNativeBunObjective;
            bool durabilityRule = NativeRule == 7 || NativeRule == 8;
            if ((!nativeBun && !durabilityRule) || LocalPlayerId != ArbitratorPlayerId || _arbitratorGameOverSent) return;

            byte winTeam = 0;
            bool shouldConclude = ElapsedMs >= RoundDurationMs;
            if (nativeBun)
            {
                byte captureWinner = NativeBunCaptureWinner();
                if (captureWinner != 0) { winTeam = captureWinner; shouldConclude = true; }
                else if (shouldConclude) winTeam = NativeBunTimeoutWinner();
            }
            else
            {
                // An opposed durability round that reaches its deadline is a draw (ConcludeTimeout).
                byte aliveTeam = 0;
                int aliveTeams = 0;
                foreach (var a in Actors)
                {
                    if (a.State == ActorLifeState.Dead) continue;
                    if (aliveTeams == 0) { aliveTeam = a.TeamId; aliveTeams = 1; }
                    else if (a.TeamId != aliveTeam) { aliveTeams = 2; break; }
                }
                if (aliveTeams <= 1)
                {
                    shouldConclude = true;
                    winTeam = aliveTeams == 1 ? aliveTeam : (byte)0;
                }
            }
            if (!shouldConclude) return;

            _arbitratorGameOverSent = true;
            var over = new GameOverData { Time = ElapsedMs, GameMode = SettlementGameModeCompetitive };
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

        private static bool IsValidContactRequest(BattleActor source, BattleActor target, bool sameTeam)
        {
            return source != null && target != null && source.PlayerId != target.PlayerId &&
                   source.State == ActorLifeState.Active && target.State == ActorLifeState.Trapped &&
                   (source.TeamId == target.TeamId) == sameTeam;
        }

        /// <summary>
        /// Arbitrator outcome of REQUEST_SAVE_PLAYER (0x0FAA), or of the arbitrator's own rescue contact: frees the
        /// trapped team-mate and publishes NOTIFY_PLAYER_BE_SAVED (0x0FAB) with the requester's body unchanged.
        /// A request that lost its race (the target is no longer trapped) is not answered.
        /// </summary>
        private void ResolveRescueAsAuthority(PlayerInteractionMessage request)
        {
            var source = GetActor(request.PlayerId);
            var target = GetActor(request.DestinationPlayerId);
            if (!IsValidContactRequest(source, target, sameTeam: true)) return;
            ApplyRescue(source, target);
            if (IsOfflineSoloMode) return;
            byte[] body = request.Marshal();
            OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerSaved, body));
            OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerSaved, body));
        }

        /// <summary>
        /// Arbitrator outcome of REQUEST_KILL_PLAYER (0x0FA8), or of the arbitrator's own finishing contact: scatters
        /// the victim's carried items and publishes NOTIFY_PLAYER_BE_KILLED (0x0FA9) with exactly those drops.
        /// </summary>
        private void ResolveKillAsAuthority(PlayerInteractionMessage request)
        {
            var source = GetActor(request.PlayerId);
            var target = GetActor(request.DestinationPlayerId);
            if (!IsValidContactRequest(source, target, sameTeam: false)) return;
            var drops = ScatterDeathDrops(target);
            ApplyKill(source, target);
            if (IsOfflineSoloMode) return;
            var killed = new PlayerKilledMessage { Interaction = request };
            foreach (var d in drops)
                killed.Items.Add(new GameItemCell { ItemId = d.SceneId, Row = (byte)d.Cell.Row, Column = (byte)d.Cell.Col });
            byte[] body = killed.Marshal();
            OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerKilled, body));
            OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerKilled, body));
        }

        /// <summary>actor_state.go ApplyVerifiedRescue: only a trapped actor is freed, in place; the rescuer is credited once.</summary>
        private void ApplyRescue(BattleActor source, BattleActor target)
        {
            if (target == null || target.State != ActorLifeState.Trapped) return;
            target.State = ActorLifeState.Active;
            target.TrappedElapsedMs = 0;
            if (source != null) source.RescueCount++;
            StepAudioCues |= BattleAudioCue.Rescued;
        }

        /// <summary>A finishing contact: the victim is defeated and the participant that touched it is credited once.</summary>
        private void ApplyKill(BattleActor source, BattleActor victim)
        {
            if (victim == null || victim.State == ActorLifeState.Dead) return;
            if (!victim.IsLocal) StopRemoteMotion(victim);
            MarkActorDefeated(victim);
            if (source != null && source.PlayerId != victim.PlayerId) source.KillCount++;
            StepAudioCues |= BattleAudioCue.Eliminated;
        }

        /// <summary>
        /// actor_state.go eliminateActorWithDrops: the temporary form with its granted action, every held action, the
        /// basic-pickup deltas, the movement modifier and any protection end together with the actor. In timed-respawn
        /// rules the elected arbitrator starts the revive delay here.
        /// </summary>
        private void MarkActorDefeated(BattleActor actor)
        {
            actor.State = ActorLifeState.Dead;
            actor.TrappedElapsedMs = 0;
            actor.Moving = false;
            actor.TransformationSceneId = 0;
            actor.AvatarRoleId = 0;
            actor.TransformationExpiresAtMs = 0;
            actor.ShieldActiveUntilMs = 0;
            ClearMovementStatus(actor);
            actor.TrapCount = actor.BananaCount = actor.GlueCount = actor.DartCount = actor.AxeCount = actor.NeedleCount = actor.RemoteDetonatorCount = 0;
            for (int i = 0; i < actor.BasicPickupDelta.Length; i++) actor.BasicPickupDelta[i] = 0;
            // Rule 5: 0x0FA7 / 0x0FA9 is the carried-slot reset (server RecordTreasureScatter), whatever the drop list says.
            for (int i = 0; i < actor.TreasureGems.Length; i++) actor.TreasureGems[i] = 0;
            actor.TreasureScore = 0;
            actor.RespawnAtMs = Lifecycle == BattleLifecycleKind.TimedRespawn && IsSceneAuthority && !actor.Departed
                ? ElapsedMs + TimedRespawnDelayMs
                : 0;
        }

        /// <summary>
        /// death_drop.go installDeathDrops: the death message already names unique live cells, so a stale object at one
        /// of them is replaced instead of stacking a second pickup the arbitrator never registered.
        /// </summary>
        private void InstallDeathDrops(List<GameItemCell> items)
        {
            foreach (var drop in items)
            {
                var dc = new GridCell(drop.Row, drop.Column);
                if (drop.ItemId == 0 || !Map.InBounds(dc.Row, dc.Col)) continue;
                foreach (var p in Pickups)
                    if (!p.Consumed && p.Cell.Equals(dc)) p.Consumed = true;
                Pickups.Add(new FieldPickup { SceneId = drop.ItemId, Cell = dc, Hidden = false });
            }
        }

        /// <summary>death_drop.go nativeDeathDropMaximum and pickup_dispatch.go NativePickupDispatchMaximum (the QQT_GAME_ITEM array bound).</summary>
        public const int NativePickupListMaximum = 64;

        /// <summary>pickup_dispatch.go nativePickupDispatchIntervalMS.</summary>
        public const uint PickupDispatchIntervalMs = 30_000;

        private readonly List<GridCell> _freeCells = new List<GridCell>();

        /// <summary>
        /// death_drop.go scatterNativeDeathDrops: up to ten of each basic pickup gained this round plus every held action
        /// as its scene pickup, 64 at most, scattered over the free cells of the whole map (pickup_dispatch.go
        /// nativeWholeMapDropCells: open ground without a map object, bubble, live actor footprint, pickup or placed
        /// field). Call it before the victim is marked defeated: its own footprint is still excluded.
        /// Rule 5 adds the carried gems: the native rule object returns them to the scene through this same list and
        /// the server clears its carried mirror on it (match/competitive_treasure.go RecordTreasureScatter). Their
        /// position inside the list is UNVERIFIED; they lead it here so the 64-entry bound never discards the objective.
        /// </summary>
        private List<FieldPickup> ScatterDeathDrops(BattleActor victim)
        {
            var sceneIds = new List<uint>(16);
            for (int g = 0; g < victim.TreasureGems.Length; g++)
            {
                for (int k = 0; k < victim.TreasureGems[g] && sceneIds.Count < NativePickupListMaximum; k++) sceneIds.Add((uint)(150 + g));
                victim.TreasureGems[g] = 0;
            }
            victim.TreasureScore = 0;
            for (int i = 0; i < 3; i++)
            {
                int cnt = Clamp(victim.BasicPickupDelta[i], 0, 10);
                for (int k = 0; k < cnt && sceneIds.Count < NativePickupListMaximum; k++) sceneIds.Add((uint)(i + 1));
                victim.BasicPickupDelta[i] = 0;
            }
            var actionMap = new (uint actionId, uint sceneId)[] { (41, 21), (42, 23), (63, 24), (43, 25), (44, 27), (64, 28) };
            foreach (var (aid, sid) in actionMap)
            {
                int cnt = victim.GetHeldActionCount(aid);
                for (int k = 0; k < cnt && sceneIds.Count < NativePickupListMaximum; k++) sceneIds.Add(sid);
            }
            victim.TrapCount = victim.BananaCount = victim.GlueCount = victim.DartCount = victim.AxeCount = victim.NeedleCount = victim.RemoteDetonatorCount = 0;
            var drops = new List<FieldPickup>();
            if (sceneIds.Count == 0) return drops;

            List<GridCell> cells = PickFreeCells(sceneIds.Count);
            for (int i = 0; i < cells.Count; i++)
            {
                var fp = new FieldPickup { SceneId = sceneIds[i], Cell = cells[i], Hidden = false };
                Pickups.Add(fp);
                drops.Add(fp);
            }
            return drops;
        }

        /// <summary>
        /// pickup_dispatch.go nativeWholeMapDropCells: the free cells of the whole map in row-major order; random ones are
        /// discarded until <paramref name="count"/> are left. Valid until the next call.
        /// </summary>
        private List<GridCell> PickFreeCells(int count)
        {
            _freeCells.Clear();
            for (int r = 0; r < Map.Height; r++)
            {
                for (int c = 0; c < Map.Width; c++)
                {
                    var gc = new GridCell(r, c);
                    var tile = Map.GetCell(r, c);
                    if (tile.Collision != CellCollision.Open || tile.MapElementOccupied) continue;
                    if (HasBombAt(gc) || IsDeathDropCellOccupied(gc)) continue;
                    _freeCells.Add(gc);
                }
            }
            while (_freeCells.Count > count)
                _freeCells.RemoveAt((int)(NextRandom(ref _deathDropRng) % (ulong)_freeCells.Count));
            return _freeCells;
        }

        /// <summary>SplitMix64, the reference's simulation random.</summary>
        private static ulong NextRandom(ref ulong state)
        {
            state += 0x9E3779B97F4A7C15UL;
            ulong z = state;
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>death_drop.go deathDropCellOccupied: a live actor's +/-19 footprint, any uncollected pickup or a placed field.</summary>
        private bool IsDeathDropCellOccupied(GridCell cell)
        {
            int cellLeft = cell.Col * CellSizePixels;
            int cellTop = cell.Row * CellSizePixels;
            foreach (var actor in Actors)
            {
                if (actor.State == ActorLifeState.Dead) continue;
                if (actor.PosX + ActorHalfSizePixels >= cellLeft && actor.PosX - ActorHalfSizePixels < cellLeft + CellSizePixels &&
                    actor.PosY + ActorHalfSizePixels >= cellTop && actor.PosY - ActorHalfSizePixels < cellTop + CellSizePixels)
                    return true;
            }
            foreach (var p in Pickups)
                if (!p.Consumed && p.Cell.Equals(cell)) return true;
            foreach (var f in FieldObjects)
                if (f.Cell.Equals(cell)) return true;
            return false;
        }

        private void StepOfflineBotsCombatAndSettlement(uint deltaMs)
        {
            // Offline Bots: also apply NativeDurability (Rules 7/8) for bots!
            foreach (var actor in Actors)
            {
                if (actor.IsLocal || actor.State == ActorLifeState.Dead) continue;
                if (actor.State == ActorLifeState.Active && !actor.IsInvulnerable(ElapsedMs) && HasImpactingFlameAt(actor.CurrentCell))
                {
                    if (actor.IsTransformed)
                    {
                        // actor_state.go applyFlameHazardsMatching: a hit on an avatar form only consumes that form.
                        ApplyAvatarHit(actor);
                    }
                    else if (Lifecycle == BattleLifecycleKind.NativeDurability && actor.NativeHitPoints > 0)
                    {
                        SpendDurabilityLayer(actor);
                        // The drops avoid the victim's own footprint, so they are scattered before it is marked defeated.
                        if (actor.NativeHitPoints == 0) { ScatterDeathDrops(actor); MarkActorDefeated(actor); }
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
                            if (other.TeamId == actor.TeamId) ApplyRescue(actor, other);
                            else { ScatterDeathDrops(other); ApplyKill(actor, other); }
                        }
                    }
                }
                else if (actor.State == ActorLifeState.Trapped)
                {
                    actor.TrappedElapsedMs += deltaMs;
                    // Offline bots pop a held needle (63) after a natural ~650 ms reaction delay, matching Web AI parity.
                    if (actor.TrappedElapsedMs >= 650 && CanUseHeldAction(actor, 63))
                    {
                        GridCell ac = actor.CurrentCell;
                        if (Map.InBounds(ac.Row, ac.Col))
                        {
                            var tile = Map.GetCell(ac.Row, ac.Col);
                            if (tile.Collision == CellCollision.Open && !tile.MapElementOccupied)
                            {
                                ApplyWorldItemUse(actor, new WorldUseItemEventData
                                {
                                    PlayerId = actor.PlayerId,
                                    ClientTime = ElapsedMs,
                                    ItemId = 63,
                                    PosX = (ushort)Math.Max(0, actor.PosX),
                                    PosY = (ushort)Math.Max(0, actor.PosY)
                                });
                                StepAudioCues |= BattleAudioCue.Rescued;
                                continue;
                            }
                        }
                    }
                    if (actor.TrappedElapsedMs >= actor.OxygenMs)
                    {
                        ScatterDeathDrops(actor);
                        MarkActorDefeated(actor);
                        StepAudioCues |= BattleAudioCue.Eliminated;
                    }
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

            if (Lifecycle == BattleLifecycleKind.TimedRespawn)
            {
                if (ElapsedMs >= RoundDurationMs)
                    ConcludeOfflineMatch(DetermineOfflineTimedWinner());
                return;
            }

            // Determine match end if <= 1 team remains alive or time elapsed (bitmask avoids per-tick HashSet alloc)
            uint aliveTeamMask = 0;
            int aliveTeamCount = 0;
            byte lastAliveTeam = 0;
            foreach (var a in Actors)
            {
                if (a.State == ActorLifeState.Dead) continue;
                uint bit = 1u << (a.TeamId & 31);
                if ((aliveTeamMask & bit) == 0)
                {
                    aliveTeamMask |= bit;
                    aliveTeamCount++;
                    lastAliveTeam = a.TeamId;
                }
            }
            if (aliveTeamCount <= 1 || ElapsedMs >= RoundDurationMs)
            {
                byte winTeam = aliveTeamCount == 1 ? lastAliveTeam : (byte)0;
                ConcludeOfflineMatch(winTeam);
            }
        }

        private byte DetermineOfflineTimedWinner()
        {
            if (TeamBunScores.Count > 0)
            {
                byte bestTeam = 0;
                int bestVal = -1;
                bool tied = false;
                foreach (var kv in TeamBunScores)
                {
                    if (kv.Value > bestVal) { bestVal = kv.Value; bestTeam = kv.Key; tied = false; }
                    else if (kv.Value == bestVal) tied = true;
                }
                if (bestVal > 0 && !tied) return bestTeam;
            }
            if (NativeRule == 5)
                return FindBestTeamByMetric(team => (int)GetTeamTreasureScore(team));
            if (TankBaseHpByTeam.Count > 0)
            {
                byte bestTeam = 0;
                int bestVal = -1;
                bool tied = false;
                foreach (var kv in TankBaseHpByTeam)
                {
                    if (kv.Value > bestVal) { bestVal = kv.Value; bestTeam = kv.Key; tied = false; }
                    else if (kv.Value == bestVal) tied = true;
                }
                if (!tied) return bestTeam;
            }
            return FindBestTeamByMetric(team =>
            {
                int k = 0;
                foreach (var a in Actors) if (a.TeamId == team) k += a.KillCount;
                return k;
            });
        }

        private byte FindBestTeamByMetric(Func<byte, int> teamMetric)
        {
            uint seenMask = 0;
            byte bestTeam = 0;
            int bestScore = -1;
            bool tied = false;
            foreach (var a in Actors)
            {
                uint bit = 1u << (a.TeamId & 31);
                if ((seenMask & bit) != 0) continue;
                seenMask |= bit;
                int score = teamMetric(a.TeamId);
                if (score > bestScore) { bestScore = score; bestTeam = a.TeamId; tied = false; }
                else if (score == bestScore) tied = true;
            }
            return tied ? (byte)0 : bestTeam;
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
                    uint explodeAt = Math.Max(ElapsedMs, Math.Min(nativeExplodeAt, ElapsedMs + ClockBehindMs + BombFuseMs + 1));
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
                        // Its placement may still be on the way (lost and repeated); it must not be put down after this.
                        _seenRemoteBombs.Add((b.PlayerId, b.ClientTime, b.Row, b.Column));
                        // Every bubble on the exploded cross is cleared (exploded or destroyed) exactly as on the arbitrator:
                        // not one that the judge gets to know only later, for that one stays there as well.
                        for (int i = Bombs.Count - 1; i >= 0; i--)
                        {
                            var bc = Bombs[i].Cell;
                            bool onColumn = bc.Col == b.Column && bc.Row >= b.RowMin && bc.Row <= b.RowMax;
                            bool onRow = bc.Row == b.Row && bc.Col >= b.ColumnMin && bc.Col <= b.ColumnMax;
                            if ((onColumn || onRow) && !Bombs[i].OnItsWay) Bombs.RemoveAt(i);
                        }
                        // The arbitrator retires every placed field object under its flames; only 42/43 are listed
                        // on the wire (0x0FBF), so mirror the same cross here to keep a capture trap (41) in step.
                        for (int i = FieldObjects.Count - 1; i >= 0; i--)
                        {
                            var fc = FieldObjects[i].Cell;
                            bool onColumn = fc.Col == b.Column && fc.Row >= b.RowMin && fc.Row <= b.RowMax;
                            bool onRow = fc.Row == b.Row && fc.Col >= b.ColumnMin && fc.Col <= b.ColumnMax;
                            if (onColumn || onRow) FieldObjects.RemoveAt(i);
                        }
                        for (int r = b.RowMin; r <= b.RowMax; r++) AddFlame(new GridCell(r, b.Column), b.PlayerId);
                        for (int c = b.ColumnMin; c <= b.ColumnMax; c++)
                            if (c != b.Column) AddFlame(new GridCell(b.Row, c), b.PlayerId);
                        // The arbitrator lists a destroyed element once. Its second hit shows only as an arm covering it again.
                        for (int r = b.RowMin; r <= b.RowMax; r++) RestartMapRetirement(r, b.Column, exploded.ClientTime);
                        for (int c = b.ColumnMin; c <= b.ColumnMax; c++) RestartMapRetirement(b.Row, c, exploded.ClientTime);
                    }
                    bool brokeWall = false;
                    foreach (var me in exploded.MapElems)
                    {
                        if (!Map.InBounds(me.Row, me.Column)) continue;
                        BeginMapRetirement(me.Row, me.Column, exploded.ClientTime);
                        brokeWall = true;
                    }
                    foreach (var it in exploded.Items)
                        RetireSceneObjectsAtCell(new GridCell(it.Row, it.Column));
                    SyncNativeBombLinks();
                    StepAudioCues |= BattleAudioCue.BombExplode;
                    if (brokeWall) StepAudioCues |= BattleAudioCue.WoodBreak;
                    break;
                }

                case GameEventSchemas.PlayerBeExploded:
                case GameEventSchemas.NotifyPlayerExploded:
                    var hit = PlayerExplodedMessage.Parse(body);
                    var hitActor = GetActor(hit.PlayerId);
                    // A capture trap (41) is consumed on its toucher's own client and reaches everyone else only as
                    // this 0x0FA5, so the trap this actor could trigger in the reported cell is gone as well.
                    if (hitActor != null && !hitActor.IsLocal && FieldObjects.Count > 0)
                    {
                        var hitCell = new GridCell(hit.PosY / CellSizePixels, hit.PosX / CellSizePixels);
                        for (int i = FieldObjects.Count - 1; i >= 0; i--)
                        {
                            var field = FieldObjects[i];
                            if (field.ActionId == 41 && field.Cell.Equals(hitCell) && !field.PassableBy.Contains(hitActor.PlayerId))
                                FieldObjects.RemoveAt(i);
                        }
                    }
                    if (hitActor != null && hit.IsAvatar)
                    {
                        // applyVerifiedActorHit: an avatar hit only consumes the temporary form (no-op without one).
                        if (hitActor.State != ActorLifeState.Dead && hitActor.IsTransformed)
                        {
                            StopRemoteMotion(hitActor);
                            ApplyAvatarHit(hitActor);
                            hitActor.PosX = hit.PosX;
                            hitActor.PosY = hit.PosY;
                        }
                    }
                    else if (hitActor != null && hitActor.State == ActorLifeState.Active)
                    {
                        // resetActorOnHit: stop path playback, clear the movement modifier and face down.
                        StopRemoteMotion(hitActor);
                        hitActor.State = ActorLifeState.Trapped;
                        // The judge counts the air from the hit itself, not from when it heard of it.
                        hitActor.TrappedElapsedMs = LocalPlayerId == JudgePlayerId && ElapsedMs > hit.ClientTime ? ElapsedMs - hit.ClientTime : 0;
                        hitActor.Moving = false;
                        hitActor.MovementStatus = MovementStatusKind.None;
                        hitActor.MovementStatusExpiresAtMs = 0;
                        hitActor.Facing = BattleDirection.Down;
                        hitActor.PosX = hit.PosX;
                        hitActor.PosY = hit.PosY;
                    }
                    break;

                case GameEventSchemas.RequestSavePlayer:
                case GameEventSchemas.RequestKillPlayer:
                {
                    // A contact request is addressed to the elected rule object; every other client ignores it and
                    // waits for the outcome (server competitiveAIArbitratorRequest).
                    if (LocalPlayerId != ArbitratorPlayerId) break;
                    var request = PlayerInteractionMessage.Parse(body);
                    var requester = GetActor(request.PlayerId);
                    if (requester == null || requester.IsLocal) break;
                    if (schemaId == GameEventSchemas.RequestSavePlayer) ResolveRescueAsAuthority(request);
                    else ResolveKillAsAuthority(request);
                    break;
                }

                case GameEventSchemas.NotifyPlayerSaved:
                {
                    // actor_state.go ApplyVerifiedRescue: idempotent, and the coordinates belong to the rescuer, so
                    // the freed actor keeps its own position.
                    var saved = PlayerInteractionMessage.Parse(body);
                    ApplyRescue(GetActor(saved.PlayerId), GetActor(saved.DestinationPlayerId));
                    break;
                }

                case GameEventSchemas.NotifyPlayerKilled:
                {
                    // actor_state.go ApplyVerifiedElimination: the arbitrator already selected the death drops and their
                    // cells; a repeated notification must not count a second kill or stack a second set of drops.
                    var killed = PlayerKilledMessage.Parse(body);
                    var victim = GetActor(killed.Interaction.DestinationPlayerId);
                    if (victim == null || victim.State == ActorLifeState.Dead) break;
                    ApplyKill(GetActor(killed.Interaction.PlayerId), victim);
                    InstallDeathDrops(killed.Items);
                    break;
                }

                case GameEventSchemas.NotifyPlayerDie:
                {
                    var died = PlayerDeathMessage.Parse(body);
                    var dActor = GetActor(died.PlayerId);
                    if (dActor != null)
                    {
                        // A repeated report must not stack a second set of drops.
                        if (dActor.State == ActorLifeState.Dead) break;
                        // Rules 7/8: the record follows every body hit and is the death only once the last layer is gone.
                        // The judge says it only when a trapped player's air is out.
                        if (Lifecycle == BattleLifecycleKind.NativeDurability && senderPlayerId != JudgePlayerId && !ApplyDurabilityDeathReport(dActor, died)) break;
                        if (!dActor.IsLocal) StopRemoteMotion(dActor);
                        MarkActorDefeated(dActor);
                    }
                    else
                    {
                        // A competitive Boss reports its death under its own object id (PVE groups share one id and are
                        // closed by each client's own stage simulation).
                        foreach (var deadBoss in Bosses)
                        {
                            if (deadBoss.IsPve || !deadBoss.Alive || deadBoss.BossId != died.PlayerId) continue;
                            deadBoss.Hp = 0;
                            deadBoss.Alive = false;
                            break;
                        }
                    }
                    InstallDeathDrops(died.Items);
                    break;
                }

                case GameEventSchemas.RequestGetItem:
                {
                    // Only the elected rule object resolves 0x0FAC, and only against its own scene registry: an object
                    // that is no longer there (a lost same-cell race) is not confirmed a second time.
                    if (LocalPlayerId != ArbitratorPlayerId) break;
                    var req = PlayerItemEventMessage.Parse(body);
                    var reqGetter = GetActor(req.PlayerId);
                    if (reqGetter == null || reqGetter.IsLocal || reqGetter.State != ActorLifeState.Active) break;
                    GridCell gc = new GridCell(req.PosY / CellSizePixels, req.PosX / CellSizePixels);
                    bool confirmed;
                    if (req.ItemId == 42 || req.ItemId == 43)
                    {
                        confirmed = ApplyMovementFieldContact(reqGetter, (byte)req.ItemId, gc, requireField: true);
                    }
                    else
                    {
                        confirmed = false;
                        bool canCollect = !TryGetTransformation(reqGetter.TransformationSceneId, out var reqTd) || reqTd.CanCollectItems;
                        if (canCollect)
                        {
                            foreach (var p in Pickups)
                            {
                                if (p.Consumed || !p.Cell.Equals(gc) || p.SceneId != req.ItemId) continue;
                                p.Consumed = true;
                                ApplyPickupEffect(reqGetter, req.ItemId, gc);
                                confirmed = true;
                                break;
                            }
                        }
                    }
                    if (!confirmed) break;
                    byte[] relay = req.Marshal();
                    OutgoingPeerEvents.Add((GameEventSchemas.NotifyPlayerGetItem, relay));
                    OutgoingTcpEvents.Add((GameEventSchemas.NotifyPlayerGetItem, relay));
                    break;
                }

                case GameEventSchemas.NotifyPlayerGetItem:
                {
                    // 0x0FAD is the sole proof of a collection, including the local player's own (pickup.go
                    // ApplyVerifiedPickupAt) and placed movement fields 42/43 (ApplyVerifiedFieldObjectContact).
                    var got = PlayerItemEventMessage.Parse(body);
                    var getter = GetActor(got.PlayerId);
                    if (getter == null) break;
                    GridCell gc = new GridCell(got.PosY / CellSizePixels, got.PosX / CellSizePixels);
                    RetireFlyingAtCell(gc, got.ItemId);
                    if (got.ItemId == 42 || got.ItemId == 43)
                    {
                        ApplyMovementFieldContact(getter, (byte)got.ItemId, gc, requireField: false);
                        break;
                    }
                    foreach (var p in Pickups)
                    {
                        if (!p.Consumed && p.Cell.Equals(gc) && p.SceneId == got.ItemId)
                        {
                            p.Consumed = true;
                            break;
                        }
                    }
                    ApplyPickupEffect(getter, got.ItemId, gc);
                    if (getter.IsLocal) StepAudioCues |= BattleAudioCue.Pickup;
                    break;
                }

                case GameEventSchemas.NotifyGameOver:
                    IsFinished = true;
                    break;

                case ExtendedGameEventSchemas.RequestUseItem:
                    // A peer-authored request is neither an authority source nor a state transition: the centre
                    // server answers reliable 0x0FAF with 0x0FB0 for every client (server game_event_dispatch.go).
                    break;

                case ExtendedGameEventSchemas.NotifyPlayerUseItem:
                {
                    var use = WorldUseItemEventData.Parse(body);
                    var useKey = (use.PlayerId, use.ClientTime, use.ItemId);
                    if (!_seenItemUses.Add(useKey)) break;
                    ApplyWorldItemUse(GetActor(use.PlayerId), use);
                    break;
                }

                case ExtendedGameEventSchemas.RequestMoveBomb:
                case ExtendedGameEventSchemas.NotifyPlayerMoveBomb:
                {
                    var mb = MoveBombEventData.Parse(body);
                    var bomb = Bombs.Find(b => !b.OnItsWay && b.Cell.Row == mb.FromRow && b.Cell.Col == mb.FromCol);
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
                    ApplyReportedPush(new GridCell(me.Row, me.Col), FromNativeDirectionCode(me.Direction));
                    break;
                }

                case ModeEventSchemas.RequestPushMapElement:
                {
                    // Rule 8. With a player as host this request is his to answer; in a judged round it counts by itself.
                    if (ArbitratorPlayerId != JudgePlayerId) break;
                    var push = PushMapElementRequestData.Parse(body);
                    ApplyReportedPush(new GridCell(push.Element[0], push.Element[1]), FromNativeDirectionCode(push.Direction));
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
                    // The receiver takes Row/Col as sent (server protocol/game/player_relive.go): this is how every client,
                    // the revived player's own included, learns the arbitrator's respawn.
                    var rel = PlayerReliveEventData.Parse(body);
                    var rActor = GetActor(rel.PlayerId);
                    if (rActor != null && !rActor.Departed)
                        ReviveActorAt(rActor, new GridCell(rel.Row, rel.Col));
                    break;
                }

                case GameEventSchemas.NotifyDispatchItem:
                {
                    ApplyPickupDispatch(DispatchItemEventData.Parse(body));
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
                            if (Lifecycle == BattleLifecycleKind.NativeDurability)
                            {
                                // The layer is spent here; the death itself is applied by the 0x0FA7 that follows.
                                ApplyDurabilityHarmReport(harmedActor, h);
                            }
                            else
                            {
                                StepAudioCues |= BattleAudioCue.Damage;
                                if (h.IsAvatar)
                                {
                                    // IsAvatar spends the transformed shell only (server match RecordNativeHarm).
                                    if (harmedActor.IsTransformed)
                                    {
                                        if (!harmedActor.IsLocal) StopRemoteMotion(harmedActor);
                                        ApplyAvatarHit(harmedActor);
                                    }
                                }
                                else
                                {
                                    SpendDurabilityLayer(harmedActor);
                                }
                            }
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
                    if (UsesNativeBunObjective) { HandleBunRequest(pickup: true, bun); break; }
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
                    if (UsesNativeBunObjective) { ApplyBunPickup(bun); break; }
                    BunCarrierPlayerId = bun.PlayerId;
                    BunTeamId = bun.BunTeamId;
                    break;
                }

                case ModeEventSchemas.RequestPutBun:
                {
                    var bun = BunActionEventData.Parse(body);
                    if (UsesNativeBunObjective) { HandleBunRequest(pickup: false, bun); break; }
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
                    if (UsesNativeBunObjective) { ApplyBunDeposit(bun); break; }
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
                    // In a judged round this only names the player who reports to the server.
                    if (arb.NewArbitratorPlayerId != 0 && ArbitratorPlayerId != JudgePlayerId) ArbitratorPlayerId = arb.NewArbitratorPlayerId;
                    break;
                }

                case ModeEventSchemas.NotifyPlayerLeave:
                {
                    var lv = PlayerLeaveBattleEventData.Parse(body);
                    var leaving = GetActor(lv.PlayerId);
                    if (leaving != null)
                    {
                        if (!leaving.IsLocal) StopRemoteMotion(leaving);
                        leaving.Departed = true;
                        leaving.State = ActorLifeState.Dead;
                        leaving.RespawnAtMs = 0;
                    }
                    if (BunCarrierPlayerId == lv.PlayerId && !UsesNativeBunObjective) BunCarrierPlayerId = 0;
                    break;
                }

                case ModeEventSchemas.NotifyItemExploded:
                {
                    var ie = ItemsExplodedEventData.Parse(body);
                    foreach (var it in ie.Items)
                    {
                        RetireSceneObjectsAtCell(new GridCell(it.row, it.col), it.itemId);
                        _burntPickups.Add(it.itemId);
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
                        var bomb = Bombs.Find(b => !b.OnItsWay && b.Cell.Row == kick.FromRow && b.Cell.Col == kick.FromCol);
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
                        BeginMapRetirement(el[0], el[1], ElapsedMs);
                    }
                    StepAudioCues |= BattleAudioCue.WoodBreak;
                    break;
                }

                case ModeEventSchemas.NotifyPlayerKnocked:
                {
                    // 0x1162 is a rule-8 box-physics observation its observer has already applied (server
                    // game_event_dispatch.go). Life layers are counted only through 0x10F4 / 0x0FA7, so the knock itself
                    // re-seats the actor and never spends a layer a second time.
                    var kn = PlayerKnockedEventData.Parse(body);
                    var ka = GetActor(kn.PlayerId);
                    if (ka != null && ka.State != ActorLifeState.Dead)
                    {
                        StopRemoteMotion(ka);
                        ka.PosX = kn.PosX;
                        ka.PosY = kn.PosY;
                        StepAudioCues |= BattleAudioCue.Damage;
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
                    // pickup.go changeAttributeBounded: a decrement stops at zero (not one), an increment at the role cap.
                    if (attr == 0) { actor.BasicPickupDelta[0] += delta; actor.BombCapacity = (byte)Clamp(actor.BombCapacity + delta, 0, actor.MaxBombCapacity); }
                    else if (attr == 1) { actor.BasicPickupDelta[1] += delta; actor.BombPower = (byte)Clamp(actor.BombPower + delta, 0, actor.MaxBombPower); }
                    else
                    {
                        actor.BasicPickupDelta[2] += delta;
                        actor.SpeedRate = (byte)Clamp(actor.SpeedRate + delta, 0, actor.MaxSpeedRate);
                        actor.MoveRemainder = 0; // a speed attribute change restarts the fractional accumulator
                    }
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
                case 150:
                case 151:
                case 152:
                    // Rule 5 gems are worth 1 / 2 / 3 and stay with the carrier until it dies (competitive_treasure.go).
                    actor.TreasureGems[sceneId - 150]++;
                    actor.TreasureScore += sceneId - 149;
                    return;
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
