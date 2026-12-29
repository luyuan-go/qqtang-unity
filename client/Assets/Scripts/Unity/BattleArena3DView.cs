using System;
using System.Collections.Generic;
using Qqtang.Core.Battle;
using Qqtang.Core.State;
using UnityEngine;

namespace Qqtang.UnityClient
{
    /// <summary>
    /// Crisp Orthographic 2.5D Daoist Battle Renderer (matching QQTang native 40px tile geometry & map-art.js Y-Sort):
    ///   - Exact 3-layer .map ordering: Layer 2 = Ground, Layer 1 = Scene/Obstacles, Layer 0 = Canopy/Hideables
    ///   - Multi-tile footprints (2x1..6x1, 4x2, 5x4, full-map 600x520 backgrounds) & exact mapElem.py pixel offsets
    ///   - Real-time row-depth Y-Sort across buildings, bushes, bombs, flames, pickups, bosses, pets & actors
    ///   - Smooth 60/120fps render interpolation + 4-dir Daoist run cycles + animated jade shield, cloudburst, rescue arcs & shatter FX
    ///   - Zero 3D primitive Cubes/Spheres/Cylinders and zero per-tile material allocations (batched SpriteRenderers for PC/Mobile/MiniGame)
    /// </summary>
    public sealed class BattleArena3DView : MonoBehaviour
    {
        private const float TileSize = 1.0f;
        private const float CellPixels = 40f;
        private const float PxToWorld = TileSize / CellPixels;

        private ArtAssetResolver _art;
        private Transform _arenaRoot;
        private Transform _dynamicRoot;
        private Transform _fxRoot;
        private Camera _camera;

        private int _width;
        private int _height;
        private CellCollision[] _lastCellStates;
        private uint[] _lastCellElementIds;
        private bool[] _lastCellRetiring;
        private SpriteRenderer[] _retiringRenderers;
        private GameObject[] _cellSceneObjects;
        private readonly List<CanopyEntry> _canopies = new List<CanopyEntry>();

        private readonly Dictionary<ushort, ActorVisual> _actorVisuals = new Dictionary<ushort, ActorVisual>();
        private readonly Dictionary<ushort, BossVisual> _bossVisuals = new Dictionary<ushort, BossVisual>();
        private readonly List<BombVisual> _pooledBombs = new List<BombVisual>();
        private readonly List<FlameVisual> _pooledFlames = new List<FlameVisual>();
        private readonly List<PickupVisual> _pooledPickups = new List<PickupVisual>();
        private readonly List<FieldObjVisual> _pooledFieldObjects = new List<FieldObjVisual>();
        private readonly List<FieldObjVisual> _pooledFlyingPickups = new List<FieldObjVisual>();
        private readonly List<SpriteRenderer> _pooledProjectiles = new List<SpriteRenderer>();

        private readonly List<OneShotBurstFx> _activeBursts = new List<OneShotBurstFx>();
        private readonly List<RescueArcFx> _activeRescues = new List<RescueArcFx>();
        private readonly List<SparkParticle> _activeSparks = new List<SparkParticle>();
        private readonly Stack<OneShotBurstFx> _burstPool = new Stack<OneShotBurstFx>(16);
        private readonly Stack<RescueArcFx> _rescuePool = new Stack<RescueArcFx>(8);
        private readonly Stack<SparkParticle> _sparkPool = new Stack<SparkParticle>(32);
        private readonly List<CosmeticStamp> _activeStamps = new List<CosmeticStamp>();
        private readonly Stack<CosmeticStamp> _stampPool = new Stack<CosmeticStamp>(64);
        private readonly List<AmbientMote> _ambientMotes = new List<AmbientMote>(24);
        private readonly HashSet<int> _prevFlameCells = new HashSet<int>();
        private readonly HashSet<int> _currFlameCells = new HashSet<int>();
        private readonly Dictionary<uint, float> _bombSpawnTimes = new Dictionary<uint, float>(32);

        private readonly List<SpriteRenderer> _bunOrbs = new List<SpriteRenderer>();
        private GameObject _adventureDoorwayPortal;
        private SpriteRenderer _portalOuterRing;
        private SpriteRenderer _portalInnerRing;

        // Battle sprite cache. ArtAssetResolver resolves every sprite from an interpolated key string and probes
        // the disk (File.Exists) for assets it has not loaded yet, so calling it per entity per frame allocates
        // garbage and issues file-system calls for the whole battle. Every per-frame lookup goes through this
        // integer-keyed cache instead: each distinct sprite is resolved once. Frame indices are reduced exactly
        // like the resolver reduces them, so the displayed frames are unchanged.
        private readonly Dictionary<long, Sprite> _spriteCache = new Dictionary<long, Sprite>(256);
        private readonly Dictionary<int, int> _runFrameCountCache = new Dictionary<int, int>(32);
        private const long SpriteKindIdle = 1L << 56;
        private const long SpriteKindRun = 2L << 56;
        private const long SpriteKindTrapped = 3L << 56;
        private const long SpriteKindTransform = 4L << 56;
        private const long SpriteKindShield = 5L << 56;
        private const long SpriteKindBubble = 6L << 56;
        private const long SpriteKindFlame = 7L << 56;
        private const long SpriteKindPickup = 8L << 56;
        private const long SpriteKindBurst = 9L << 56;
        private const long SpriteKindCosmetic = 10L << 56;
        private const long SpriteKindBird = 11L << 56;

        // Cosmetic trails and entrances are floor decals: above every ground tile (those sort below -2400), below
        // everything that is Y-sorted (0 and up). They can therefore never cover a bubble, a flame, a block or a player.
        private const int FloorCosmeticOrder = -2000;
        /// <summary>The bird of an air drop flies above everything on the board, but below explosions, HP bars and names.</summary>
        private const int BirdOrder = 9250;
        /// <summary>Height of the bird in tiles, wings up.</summary>
        private const float BirdSize = 2f;
        /// <summary>Pixels a player travels between two trail stamps.</summary>
        private const float TrailStepPx = 16f;
        /// <summary>A longer jump in one frame is a respawn or teleport: the trail restarts there.</summary>
        private const float TrailJumpPx = 60f;

        private enum CosmeticKind { Footprint, Phantom, Entrance }
        private static readonly string[] CosmeticArtNames = { "footprint", "phantom", "entrance" };
        private SpriteRenderer _bird;
        private GameObject _localPetVisual;
        private SpriteRenderer _localPetSr;
        private uint _localPetVisualTypeId;
        private BasePillarVisual _basePillar1;
        private BasePillarVisual _basePillar2;

        public bool HasActivePet { get; set; }
        public uint ActivePetTypeId { get; set; }
        /// <summary>PlayerId → the cosmetics that player shows this match (absent = default look). Fill it before BuildArena.</summary>
        public Dictionary<ushort, BattleCosmetics> CosmeticsByPlayer { get; } = new Dictionary<ushort, BattleCosmetics>();
        public float CameraZoom { get; set; } = 1.0f;

        public bool ReduceShake { get; set; }

        private Vector3 _boardCenter;
        private float _shakeTrauma;
        private float _shakeTimeAccum;
        private float _shakeMaxOffset = 0.20f;
        private float _shakeDecayRate = 2.8f;
        private uint _lastSimElapsedMs = uint.MaxValue;

        private sealed class CanopyEntry
        {
            public SpriteRenderer Renderer;
            public int AnchorRow, AnchorCol, FootW, FootH;
        }

        private sealed class ActorVisual
        {
            public GameObject Root;
            public Transform SpriteTransform;
            public SpriteRenderer Body;
            public SpriteRenderer Shadow;
            public SpriteRenderer TeamRing;
            public SpriteRenderer TrappedOverlay;
            public SpriteRenderer ShieldAura;
            public SpriteRenderer EmoteBadge;
            public SpriteRenderer BunHalo;
            public SpriteRenderer LocalArrow;
            public TextMesh Nameplate;
            public TextMesh NameplateShadow;
            public byte RoleId;
            public bool LastTrapped;
            public float PrevPosX, PrevPosY;
            public float CurrPosX, CurrPosY;
            public bool PosInitialized;
            public float WalkCycleTime;
            public BattleCosmetics Look;
            public float TrailX, TrailY; // where this player's last trail stamp was left, in pixels
            // Zero-GC nameplate: rebuilt only when the displayed HP / local flag actually changes.
            public int NameplateHp = int.MinValue;
            public int NameplateMaxHp = int.MinValue;
        }

        private sealed class BossVisual
        {
            public GameObject Root;
            public SpriteRenderer Body;
            public SpriteRenderer Shadow;
            public Transform HpFill;
            public SpriteRenderer HpBg;
            public SpriteRenderer HpFillSr;
        }

        private sealed class BombVisual
        {
            public GameObject Root;
            public SpriteRenderer Body;
            public SpriteRenderer Shadow;
            public SpriteRenderer Glow;
        }

        private sealed class FlameVisual
        {
            public GameObject Root;
            public SpriteRenderer Body;
            public SpriteRenderer Glow;
        }

        private sealed class PickupVisual
        {
            public GameObject Root;
            public SpriteRenderer Body;
            public SpriteRenderer Shadow;
            public SpriteRenderer Aura;
        }

        private sealed class FieldObjVisual
        {
            public GameObject Root;
            public SpriteRenderer Body;
            public SpriteRenderer Ring;
        }

        private sealed class BasePillarVisual
        {
            public GameObject Root;
            public SpriteRenderer Body;
            public SpriteRenderer Ring;
            public Transform HpFill;
        }

        private sealed class OneShotBurstFx
        {
            public GameObject Go;
            public SpriteRenderer Sr;
            public float Age;
            public float Duration;
        }

        private sealed class RescueArcFx
        {
            public GameObject Root;
            public SpriteRenderer Upper;
            public SpriteRenderer Lower;
            public float Age;
            public float Duration;
        }

        /// <summary>One fading floor decal of a cosmetic: a footprint, an afterimage puff or an entrance ring.</summary>
        private sealed class CosmeticStamp
        {
            public GameObject Go;
            public SpriteRenderer Sr;
            public float Age, Life;
            public float Scale, Grow; // size at birth in tiles, and the factor it reaches at the end
            public Color Tint;        // its alpha is the starting alpha
        }

        private sealed class SparkParticle
        {
            public GameObject Go;
            public SpriteRenderer Sr;
            public Vector3 Vel;
            public float Age;
            public float Life;
            public float StartScale;
            public Color BaseColor;
        }

        private sealed class AmbientMote
        {
            public Transform Tf;
            public SpriteRenderer Sr;
            public float Phase;
            public float SpeedX;
            public float SpeedY;
            public float SwayAmp;
            public float SwayFreq;
            public float RotSpeed;
            public Color BaseColor;
        }

        public void TriggerShake(float intensity = 0.14f, float duration = 0.16f)
        {
            if (ReduceShake) return;
            float addTrauma = Mathf.Clamp01(intensity / 0.22f);
            _shakeTrauma = Mathf.Clamp01(Mathf.Max(_shakeTrauma, addTrauma) + addTrauma * 0.25f);
            _shakeMaxOffset = Mathf.Max(_shakeMaxOffset, Mathf.Clamp(intensity * 1.45f, 0.08f, 0.36f));
            _shakeDecayRate = duration > 0.02f ? Mathf.Clamp(1.0f / duration, 1.5f, 6.0f) : 3.2f;
        }

        public void Initialize(ArtAssetResolver art)
        {
            if (!ReferenceEquals(_art, art))
            {
                _spriteCache.Clear();
                _runFrameCountCache.Clear();
            }
            _art = art;
            EnsureCamera();
        }

        // |frame| mod count, the reduction ArtAssetResolver applies to animation frame indices.
        private static int FrameMod(int frame, int count)
        {
            int r = frame % count;
            return r < 0 ? -r : r;
        }

        private static int FacingIndex(BattleDirection dir)
        {
            switch (dir)
            {
                case BattleDirection.Up: return 1;
                case BattleDirection.Left: return 2;
                case BattleDirection.Right: return 3;
                default: return 0;
            }
        }

        private Sprite CachedIdleSprite(byte roleId, BattleDirection facing, Color teamColor)
        {
            long key = SpriteKindIdle | ((long)roleId << 8) | (long)FacingIndex(facing);
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetCharacterSprite(roleId, DirectionSuffix(facing), teamColor);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private int CachedRunFrameCount(byte roleId, BattleDirection facing)
        {
            int key = (roleId << 2) | FacingIndex(facing);
            if (!_runFrameCountCache.TryGetValue(key, out int count))
            {
                count = _art.GetCharacterRunFrameCount(roleId, DirectionSuffix(facing));
                _runFrameCountCache[key] = count;
            }
            return count;
        }

        private Sprite CachedRunSprite(byte roleId, BattleDirection facing, int frameIndex, int frameCount, Color teamColor)
        {
            int idx = FrameMod(frameIndex, frameCount);
            long key = SpriteKindRun | ((long)roleId << 24) | ((long)FacingIndex(facing) << 16) | (long)idx;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetCharacterRunSprite(roleId, DirectionSuffix(facing), idx, teamColor);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private Sprite CachedTrappedSprite(byte roleId, Color teamColor)
        {
            long key = SpriteKindTrapped | (long)roleId;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetTrappedCharacterSprite(roleId, teamColor);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        /// <summary>Null (cached as such) when the avatar has no transformation art.</summary>
        private Sprite CachedTransformationSprite(ushort avatarRoleId, Color teamColor)
        {
            long key = SpriteKindTransform | (long)avatarRoleId;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetTransformationSprite(avatarRoleId, teamColor);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private Sprite CachedShieldSprite(int frameIndex)
        {
            int idx = FrameMod(frameIndex, 8);
            long key = SpriteKindShield | (long)idx;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetAnimatedShieldSprite(idx);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private Sprite CachedBubbleSprite(uint bubbleStyleId, int frameIndex)
        {
            int idx = FrameMod(frameIndex, 3);
            long key = SpriteKindBubble | ((long)bubbleStyleId << 2) | (long)idx;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetAnimatedBubbleSprite(bubbleStyleId, idx);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private Sprite CachedFlameSprite(uint bubbleStyleId, int frameIndex)
        {
            // The resolver tries a 9-frame cycle first and a legacy 4-frame cycle second: 36 covers both.
            int idx = FrameMod(frameIndex, 36);
            long key = SpriteKindFlame | ((long)bubbleStyleId << 6) | (long)idx;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetAnimatedFlameSprite(bubbleStyleId, idx);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private Sprite CachedPickupSprite(uint sceneId, Color fallbackColor)
        {
            long key = SpriteKindPickup | (long)sceneId;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetPickupSprite(sceneId, fallbackColor);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private Sprite CachedBurstSprite(int frameIndex)
        {
            int idx = Mathf.Clamp(frameIndex, 0, 7);
            long key = SpriteKindBurst | (long)idx;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetAnimatedBurstSprite(idx);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        /// <summary>Null (cached as such) without art.</summary>
        private Sprite CachedBirdSprite(int frameIndex)
        {
            int idx = FrameMod(frameIndex, 4);
            long key = SpriteKindBird | (long)idx;
            if (!_spriteCache.TryGetValue(key, out Sprite sprite))
            {
                sprite = _art.GetAirDropBirdSprite(idx);
                _spriteCache[key] = sprite;
            }
            return sprite;
        }

        private void EnsureCamera()
        {
            _camera = Camera.main;
            if (_camera == null)
            {
                var camObj = new GameObject("Main Camera");
                camObj.tag = "MainCamera";
                _camera = camObj.AddComponent<Camera>();
            }
            _camera.orthographic = true;
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = new Color(0.08f, 0.14f, 0.14f, 1f);
            _camera.nearClipPlane = -20f;
            _camera.farClipPlane = 50f;
            _camera.transform.rotation = Quaternion.identity;
        }

        public void BuildArena(Rule1BattleSimulation sim)
        {
            ClearArena();
            if (sim == null || sim.Map == null) return;
            EnsureCamera();

            _width = sim.Map.Width;
            _height = sim.Map.Height;
            _lastCellStates = new CellCollision[_width * _height];
            _lastCellElementIds = new uint[_width * _height];
            _lastCellRetiring = new bool[_width * _height];
            _retiringRenderers = new SpriteRenderer[_width * _height];
            _cellSceneObjects = new GameObject[_width * _height];
            _lastSimElapsedMs = uint.MaxValue;

            _arenaRoot = new GameObject("BattleArena25D").transform;
            _dynamicRoot = new GameObject("DynamicEntities").transform;
            _dynamicRoot.SetParent(_arenaRoot, false);
            _fxRoot = new GameObject("BattleEffects").transform;
            _fxRoot.SetParent(_arenaRoot, false);

            // Board spans X: [0 .. _width], Y: [-_height .. 0]
            _boardCenter = new Vector3(_width * 0.5f * TileSize, -_height * 0.5f * TileSize, 0f);

            BuildArenaFrameBackdrop();

            for (int i = 0; i < _lastCellStates.Length; i++)
            {
                _lastCellStates[i] = sim.Map.Cells[i].Collision;
                _lastCellElementIds[i] = sim.Map.Cells[i].MapElementId;
            }

            // Track which ground cells are already covered by Layer 2 objects (including full-map 600x520 backgrounds)
            bool[] groundCovered = new bool[_width * _height];

            // Build all visual objects from exact .map layers (Layer 2 = Ground, Layer 1 = Scene, Layer 0 = Overlay/Canopy)
            var visObjects = sim.Map.VisualObjects;
            if (visObjects != null && visObjects.Count > 0)
            {
                for (int i = 0; i < visObjects.Count; i++)
                {
                    var obj = visObjects[i];
                    if (obj.ElementId <= 0) continue;

                    GameObject go = SpawnMapVisualObject(obj, out int coveredW, out int coveredH);
                    if (obj.Layer == 2)
                    {
                        for (int dr = 0; dr < coveredH; dr++)
                        {
                            for (int dc = 0; dc < coveredW; dc++)
                            {
                                int tr = obj.AnchorRow + dr;
                                int tc = obj.AnchorCol + dc;
                                if (tr >= 0 && tr < _height && tc >= 0 && tc < _width)
                                    groundCovered[tr * _width + tc] = true;
                            }
                        }
                    }
                    else if (obj.Layer == 1 && obj.FootprintWidth == 1 && obj.FootprintHeight == 1)
                    {
                        int idx = obj.AnchorRow * _width + obj.AnchorCol;
                        if (idx >= 0 && idx < _cellSceneObjects.Length)
                            _cellSceneObjects[idx] = go;
                    }

                    if (obj.CanHide && go != null)
                    {
                        var sr = go.GetComponent<SpriteRenderer>();
                        if (sr != null)
                        {
                            _canopies.Add(new CanopyEntry
                            {
                                Renderer = sr,
                                AnchorRow = obj.AnchorRow,
                                AnchorCol = obj.AnchorCol,
                                FootW = obj.FootprintWidth,
                                FootH = obj.FootprintHeight
                            });
                        }
                    }
                }
            }

            // Fill any uncovered ground cells with warm Daoist stone tile fallback (e.g. if a map has empty Layer 2 cells)
            for (int r = 0; r < _height; r++)
            {
                for (int c = 0; c < _width; c++)
                {
                    int idx = r * _width + c;
                    if (groundCovered[idx]) continue;
                    int fallbackElem = ((r + c) & 1) == 0 ? 3002 : 3003;
                    var groundObj = new MapVisualObject
                    {
                        Layer = 2,
                        ElementId = fallbackElem,
                        AnchorRow = r,
                        AnchorCol = c
                    };
                    SpawnMapVisualObject(groundObj, out _, out _);
                }
            }

            // Create actor visuals
            foreach (var actor in sim.Actors)
            {
                var vis = CreateActorVisual(actor);
                vis.PrevPosX = vis.CurrPosX = actor.PosX;
                vis.PrevPosY = vis.CurrPosY = actor.PosY;
                vis.PosInitialized = true;
                _actorVisuals[actor.PlayerId] = vis;
                // The entrance plays once, inside the round-start countdown during which nobody can act yet.
                if (vis.Look.Entrance != 0)
                    SpawnCosmeticStamp(CosmeticKind.Entrance, vis.Look.Entrance, PixelToWorld(actor.PosX, actor.PosY));
            }

            PrewarmBattleSprites(sim);
            SpawnAmbientAtmosphere(sim);
            ApplyCameraTransform();
        }

        private void SpawnAmbientAtmosphere(Rule1BattleSimulation sim)
        {
            if (_fxRoot == null) return;
            Sprite petal = _art.GetSoftPetalSprite();
            if (petal == null) return;

            // Detect theme from dominant ground element IDs so each biome gets living atmosphere (zero ParticleSystem bloat -> 100% WebGL/MiniGame safe)
            int theme = 0; // 0=china petals, 1=snow, 2=water glints, 3=embers
            var visObjects = sim.Map?.VisualObjects;
            if (visObjects != null)
            {
                for (int i = 0; i < visObjects.Count; i++)
                {
                    int eid = visObjects[i].ElementId;
                    if (eid >= 2000 && eid < 3000 || (eid >= 16200 && eid < 16300)) { theme = 1; break; }
                    if ((eid >= 5000 && eid < 6000) || (eid >= 15000 && eid < 16000)) { theme = 2; break; }
                    if ((eid >= 4000 && eid < 5000) || (eid >= 10000 && eid < 11000) || (eid >= 16000 && eid < 16100)) { theme = 3; break; }
                }
            }

            const int count = 18;
            float bw = _width * TileSize;
            float bh = _height * TileSize;
            for (int i = 0; i < count; i++)
            {
                var go = new GameObject($"AmbientMote_{i}");
                go.transform.SetParent(_fxRoot, false);
                float rx = (i * 0.618034f % 1f) * bw;
                float ry = -((i * 0.381966f + 0.13f) % 1f) * bh;
                go.transform.position = new Vector3(rx, ry, 0f);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = petal;
                sr.sortingOrder = 9100;

                Color col;
                float sx, sy, vx, vy;
                switch (theme)
                {
                    case 1: // Snow flurries
                        col = new Color(0.96f, 0.99f, 1f, 0.72f);
                        sx = sy = 0.16f + (i % 3) * 0.05f;
                        vx = -0.35f; vy = -0.65f - (i % 4) * 0.14f;
                        break;
                    case 2: // Water light sparkles
                        col = new Color(0.84f, 0.99f, 1f, 0.55f);
                        sx = sy = 0.18f + (i % 3) * 0.04f;
                        vx = 0.12f; vy = 0.08f;
                        break;
                    case 3: // Warm rising embers
                        col = new Color(1f, 0.76f, 0.30f, 0.68f);
                        sx = 0.13f; sy = 0.18f;
                        vx = 0.18f; vy = 0.55f + (i % 3) * 0.16f;
                        break;
                    default: // Sunlit Daoist Spring peach petals & warm dust motes
                        bool isPetal = (i % 3) != 0;
                        col = isPetal
                            ? new Color(1.0f, 0.76f, 0.84f, 0.82f)
                            : new Color(1.0f, 0.94f, 0.72f, 0.55f);
                        sx = isPetal ? 0.22f : 0.14f;
                        sy = isPetal ? 0.14f : 0.14f;
                        vx = 0.42f + (i % 3) * 0.12f;
                        vy = -0.38f - (i % 4) * 0.08f;
                        break;
                }
                go.transform.localScale = new Vector3(sx, sy, 1f);
                sr.color = col;
                _ambientMotes.Add(new AmbientMote
                {
                    Tf = go.transform,
                    Sr = sr,
                    Phase = i * 1.17f,
                    SpeedX = vx,
                    SpeedY = vy,
                    SwayAmp = theme == 2 ? 0.06f : 0.32f,
                    SwayFreq = 1.4f + (i % 4) * 0.35f,
                    RotSpeed = theme == 0 ? (45f + (i % 5) * 18f) : 15f,
                    BaseColor = col
                });
            }
        }

        /// <summary>
        /// Resolves, while the arena is being built, the sprites a battle is certain to show: bubble, flame, burst
        /// and shield frames, every actor's idle and trapped art, and the icons of the pickups on this map.
        /// Reading and decoding a PNG and creating its sprite costs milliseconds each, so leaving that to first use
        /// would stall the very frame of the first explosion (about ten new sprites at once). Run-cycle frames stay
        /// lazy: they are needed one at a time.
        /// </summary>
        private void PrewarmBattleSprites(Rule1BattleSimulation sim)
        {
            for (int i = 0; i < 3; i++)
            {
                CachedBubbleSprite(0u, i);
                foreach (BattleCosmetics look in CosmeticsByPlayer.Values)
                    if (look.Bubble != 0) CachedBubbleSprite(look.Bubble, i);
            }
            for (int i = 0; i < 36; i++) CachedFlameSprite(0u, i);
            foreach (BattleCosmetics look in CosmeticsByPlayer.Values)
            {
                if (look.Bubble == 0) continue;
                for (int i = 0; i < 36; i++) CachedFlameSprite(look.Bubble, i);
            }
            for (int i = 0; i < 8; i++)
            {
                CachedShieldSprite(i);
                CachedBurstSprite(i);
            }
            for (int i = 0; i < 4; i++) CachedBirdSprite(i);
            foreach (var actor in sim.Actors)
            {
                Color teamColor = TeamColor(actor.TeamId);
                CachedIdleSprite(actor.RoleId, BattleDirection.Down, teamColor);
                CachedIdleSprite(actor.RoleId, BattleDirection.Up, teamColor);
                CachedIdleSprite(actor.RoleId, BattleDirection.Left, teamColor);
                CachedIdleSprite(actor.RoleId, BattleDirection.Right, teamColor);
                CachedTrappedSprite(actor.RoleId, teamColor);
            }
            for (int i = 0; i < sim.Pickups.Count; i++)
                CachedPickupSprite(sim.Pickups[i].SceneId, PickupColor(sim.Pickups[i].SceneId));
        }

        private void BuildArenaFrameBackdrop()
        {
            float bw = _width * TileSize;
            float bh = _height * TileSize;
            Sprite sq = _art.GetWhiteSquareSprite();

            // Soft outer dark shadow beneath the arena board
            var shadowGo = new GameObject("BoardShadow");
            shadowGo.transform.SetParent(_arenaRoot, false);
            shadowGo.transform.position = _boardCenter + new Vector3(0.08f, -0.14f, 0f);
            shadowGo.transform.localScale = new Vector3(bw + 0.56f, bh + 0.56f, 1f);
            var shSr = shadowGo.AddComponent<SpriteRenderer>();
            shSr.sprite = sq;
            shSr.color = new Color(0.02f, 0.05f, 0.05f, 0.65f);
            shSr.sortingOrder = -5000;

            // Warm jade-gold frame around the playable board
            var outerGo = new GameObject("BoardGoldBorder");
            outerGo.transform.SetParent(_arenaRoot, false);
            outerGo.transform.position = _boardCenter;
            outerGo.transform.localScale = new Vector3(bw + 0.24f, bh + 0.24f, 1f);
            var oSr = outerGo.AddComponent<SpriteRenderer>();
            oSr.sprite = sq;
            oSr.color = new Color(0.76f, 0.60f, 0.28f, 0.95f);
            oSr.sortingOrder = -4900;

            var innerGo = new GameObject("BoardJadeFrame");
            innerGo.transform.SetParent(_arenaRoot, false);
            innerGo.transform.position = _boardCenter;
            innerGo.transform.localScale = new Vector3(bw + 0.12f, bh + 0.12f, 1f);
            var iSr = innerGo.AddComponent<SpriteRenderer>();
            iSr.sprite = sq;
            iSr.color = new Color(0.16f, 0.34f, 0.29f, 1f);
            iSr.sortingOrder = -4800;

            // Neutral warm stone backing inside board in case any tile has edge alpha
            var baseGo = new GameObject("BoardInnerBacking");
            baseGo.transform.SetParent(_arenaRoot, false);
            baseGo.transform.position = _boardCenter;
            baseGo.transform.localScale = new Vector3(bw, bh, 1f);
            var bSr = baseGo.AddComponent<SpriteRenderer>();
            bSr.sprite = sq;
            bSr.color = new Color(0.92f, 0.88f, 0.78f, 1f);
            bSr.sortingOrder = -4700;

            // Ornate Daoist jade-gold corner ornaments framing the playable arena
            Sprite corner = _art.GetUiIconSprite("ui/arena_corner");
            if (corner != null)
            {
                Vector3[] pos =
                {
                    new Vector3(-0.08f, 0.08f, 0f),
                    new Vector3(bw + 0.08f, 0.08f, 0f),
                    new Vector3(-0.08f, -bh - 0.08f, 0f),
                    new Vector3(bw + 0.08f, -bh - 0.08f, 0f)
                };
                Vector3[] flip =
                {
                    new Vector3(1.15f, 1.15f, 1f),
                    new Vector3(-1.15f, 1.15f, 1f),
                    new Vector3(1.15f, -1.15f, 1f),
                    new Vector3(-1.15f, -1.15f, 1f)
                };
                for (int i = 0; i < 4; i++)
                {
                    var cGo = new GameObject($"BoardCorner_{i}");
                    cGo.transform.SetParent(_arenaRoot, false);
                    cGo.transform.position = pos[i];
                    cGo.transform.localScale = flip[i];
                    var cSr = cGo.AddComponent<SpriteRenderer>();
                    cSr.sprite = corner;
                    cSr.sortingOrder = 9050;
                }
            }
        }

        private GameObject SpawnMapVisualObject(MapVisualObject obj, out int coveredW, out int coveredH)
        {
            Color fallback = obj.Layer == 2
                ? (((obj.AnchorRow + obj.AnchorCol) & 1) == 0 ? new Color(0.80f, 0.78f, 0.70f) : new Color(0.74f, 0.72f, 0.64f))
                : (obj.IsBreakable ? new Color(0.78f, 0.56f, 0.30f) : new Color(0.38f, 0.48f, 0.46f));

            Sprite sprite = null;
            if (obj.Layer == 2 && obj.FootprintWidth <= 1 && obj.FootprintHeight <= 1)
            {
                string slabKey = null;
                if (obj.ElementId == 3001 || obj.ElementId == 3002 || obj.ElementId == 3003 || obj.ElementId == 3053)
                    slabKey = "ground_slab_china";
                else if (obj.ElementId == 5001 || obj.ElementId == 5019)
                    slabKey = "ground_slab_water";
                else if (obj.ElementId == 2001 || obj.ElementId == 2013)
                    slabKey = "ground_slab_snow";
                if (slabKey != null)
                    sprite = _art.GetGroundSlabSubSprite(slabKey, obj.AnchorRow, obj.AnchorCol, 4);
            }
            if (sprite == null)
                sprite = obj.Layer <= 1
                    ? _art.GetMapElementVariantSprite(obj.ElementId, obj.AnchorRow, obj.AnchorCol, fallback)
                    : _art.GetMapElementSprite(obj.ElementId, fallback);

            float worldW = obj.FootprintWidth * CellPixels;
            float worldH = obj.FootprintHeight * CellPixels;
            float ox = obj.OffsetX;
            float oy = obj.OffsetY;
            int footW = obj.FootprintWidth;
            int footH = obj.FootprintHeight;

            if (_art.TryGetMapElementMeta(obj.ElementId, out var meta))
            {
                if (meta.WorldW > 0) worldW = meta.WorldW;
                if (meta.WorldH > 0) worldH = meta.WorldH;
                if (ox == 0 && oy == 0 && (meta.OffsetX != 0 || meta.OffsetY != 0))
                {
                    ox = meta.OffsetX;
                    oy = meta.OffsetY;
                }
                if (footW <= 1 && meta.FootW > 1) footW = meta.FootW;
                if (footH <= 1 && meta.FootH > 1) footH = meta.FootH;
            }
            else if (sprite != null && sprite.texture != null)
            {
                // Preserve natural aspect ratio when element metadata is absent
                float aspect = sprite.texture.height / (float)Mathf.Max(1, sprite.texture.width);
                worldH = Mathf.Max(worldH, worldW * aspect);
            }

            coveredW = Mathf.Max(footW, Mathf.RoundToInt(worldW / CellPixels));
            coveredH = Mathf.Max(footH, Mathf.RoundToInt(worldH / CellPixels));

            // Exact map-art.js placement formula:
            //   x = col * 40 - offsetX, y = row * 40 - offsetY
            float pxLeft = obj.AnchorCol * CellPixels - ox;
            float pxTop = obj.AnchorRow * CellPixels - oy;
            float cx = (pxLeft + worldW * 0.5f) * PxToWorld;
            float cy = -(pxTop + worldH * 0.5f) * PxToWorld;

            var go = new GameObject($"Map_L{obj.Layer}_E{obj.ElementId}_{obj.AnchorRow}_{obj.AnchorCol}");
            go.transform.SetParent(_arenaRoot, false);
            go.transform.position = new Vector3(cx, cy, 0f);

            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;

            // Scale sprite cleanly to exact logical world size regardless of 1x/4x texture resolution
            Vector2 nat = sprite != null ? (Vector2)sprite.bounds.size : Vector2.one;
            float sx = (worldW * PxToWorld) / Mathf.Max(0.0001f, nat.x);
            float sy = (worldH * PxToWorld) / Mathf.Max(0.0001f, nat.y);
            go.transform.localScale = new Vector3(sx, sy, 1f);

            if (obj.Layer == 2)
            {
                bool isFullBackdrop = worldW >= _width * CellPixels * 0.75f;
                sr.sortingOrder = isFullBackdrop
                    ? -3500
                    : -3000 + obj.AnchorRow * 16 + obj.AnchorCol;
            }
            else
            {
                // Exact 2.5D Y-sort by footprint bottom edge (row + footH) * 40
                int sortY = (obj.AnchorRow + footH) * 40;
                sr.sortingOrder = sortY * 10 + (obj.Layer == 0 ? 7 : 2);

                // Soft grounded directional cast drop-shadow beneath every Layer-1 obstacle/building/drum/crate/bush
                // (reuses single shared shadow sprite -> zero extra materials, 100% Steam & WebGL/MiniGame safe!)
                if (obj.Layer == 1 && worldH >= 38f)
                {
                    var shGo = new GameObject("CastShadow");
                    shGo.transform.SetParent(go.transform, false);
                    float footCenterX = (obj.AnchorCol + footW * 0.5f) * TileSize;
                    float footBottomY = -(obj.AnchorRow + footH) * TileSize;
                    // Place slightly south-east of base footprint to match warm top-left sunlight
                    shGo.transform.position = new Vector3(footCenterX + 0.08f, footBottomY + 0.16f, 0f);
                    shGo.transform.localScale = new Vector3(
                        (footW * 1.12f) / Mathf.Max(0.0001f, sx),
                        (Mathf.Min(footH, 1.4f) * 0.62f) / Mathf.Max(0.0001f, sy),
                        1f);
                    var shSr = shGo.AddComponent<SpriteRenderer>();
                    shSr.sprite = _art.GetSoftShadowSprite();
                    shSr.color = new Color(0.18f, 0.12f, 0.06f, 0.34f);
                    shSr.sortingOrder = -2300;
                }
            }

            return go;
        }

        private ActorVisual CreateActorVisual(BattleActor actor)
        {
            var root = new GameObject($"Actor_{actor.PlayerId}_T{actor.TeamId}");
            root.transform.SetParent(_dynamicRoot, false);
            Color teamColor = TeamColor(actor.TeamId);

            // Soft grounded shadow under feet
            var shGo = new GameObject("Shadow");
            shGo.transform.SetParent(root.transform, false);
            shGo.transform.localPosition = new Vector3(0f, -0.22f, 0f);
            shGo.transform.localScale = new Vector3(0.88f, 0.70f, 1f);
            var shSr = shGo.AddComponent<SpriteRenderer>();
            shSr.sprite = _art.GetSoftShadowSprite();

            // Crisp soft radial team ring on ground
            var ringGo = new GameObject("TeamRing");
            ringGo.transform.SetParent(root.transform, false);
            ringGo.transform.localPosition = new Vector3(0f, -0.22f, 0f);
            ringGo.transform.localScale = new Vector3(0.86f, 0.44f, 1f);
            var ringSr = ringGo.AddComponent<SpriteRenderer>();
            ringSr.sprite = _art.GetSoftRingSprite();
            ringSr.color = actor.IsLocal
                ? new Color(1f, 0.88f, 0.34f, 0.85f)
                : new Color(teamColor.r, teamColor.g, teamColor.b, 0.72f);

            // Character sprite (sole pivot sits cleanly at feet y = -0.22)
            var spriteObj = new GameObject("Sprite");
            spriteObj.transform.SetParent(root.transform, false);
            spriteObj.transform.localPosition = new Vector3(0f, -0.26f, 0f);
            spriteObj.transform.localScale = Vector3.one * 1.62f;
            var sr = spriteObj.AddComponent<SpriteRenderer>();
            sr.sprite = _art.GetCharacterSprite(actor.RoleId, "S", teamColor);

            // Trapped bubble overlay (uses Daoist animated jade water bubble — ZERO 3D Sphere!)
            var trapGo = new GameObject("TrappedOverlay");
            trapGo.transform.SetParent(root.transform, false);
            trapGo.transform.localPosition = new Vector3(0f, 0.24f, 0f);
            trapGo.transform.localScale = Vector3.one * 1.42f;
            var trapSr = trapGo.AddComponent<SpriteRenderer>();
            trapSr.sprite = _art.GetAnimatedShieldSprite(2);
            trapSr.color = new Color(0.55f, 0.92f, 1f, 0.78f);
            trapGo.SetActive(false);

            // Animated Daoist jade protection-bubble shield aura (ZERO 3D Cylinder!)
            var shieldGo = new GameObject("ShieldAura");
            shieldGo.transform.SetParent(root.transform, false);
            shieldGo.transform.localPosition = new Vector3(0f, 0.28f, 0f);
            shieldGo.transform.localScale = Vector3.one * 1.52f;
            var shieldSr = shieldGo.AddComponent<SpriteRenderer>();
            shieldSr.sprite = _art.GetAnimatedShieldSprite(0);
            shieldSr.color = new Color(1f, 1f, 1f, 0.88f);
            shieldGo.SetActive(false);

            // Overhead emote badge
            var emoteGo = new GameObject("EmoteBadge");
            emoteGo.transform.SetParent(root.transform, false);
            emoteGo.transform.localPosition = new Vector3(0f, 1.34f, 0f);
            emoteGo.transform.localScale = Vector3.one * 0.56f;
            var emoteSr = emoteGo.AddComponent<SpriteRenderer>();
            emoteSr.sprite = _art.GetUiIconSprite("ui/icons/chat") ?? _art.GetSprite("effects/emote", new Color(1f, 0.88f, 0.32f), circleMask: true);
            emoteGo.SetActive(false);

            // Bun carrier halo (Daoist bun.png)
            var bunGo = new GameObject("BunHalo");
            bunGo.transform.SetParent(root.transform, false);
            bunGo.transform.localPosition = new Vector3(0f, 1.24f, 0f);
            bunGo.transform.localScale = Vector3.one * 0.72f;
            var bunSr = bunGo.AddComponent<SpriteRenderer>();
            bunSr.sprite = _art.GetSprite("effects/bun", new Color(0.98f, 0.86f, 0.45f, 1f), circleMask: true);
            bunGo.SetActive(false);

            // Local player floating golden indicator chevron
            SpriteRenderer arrowSr = null;
            if (actor.IsLocal)
            {
                var arrowGo = new GameObject("LocalArrow");
                arrowGo.transform.SetParent(root.transform, false);
                arrowGo.transform.localPosition = new Vector3(0f, 1.38f, 0f);
                arrowGo.transform.localScale = Vector3.one * 0.34f;
                arrowSr = arrowGo.AddComponent<SpriteRenderer>();
                arrowSr.sprite = _art.GetUiIconSprite("ui/touch/down") ?? _art.GetSoftGlowSprite();
                arrowSr.color = new Color(1f, 0.92f, 0.45f, 0.95f);
            }

            // Crisp HD floating nameplate using dynamic OS CJK font + dark drop-shadow copy
            Font crispFont = UI.UiFactory.DefaultFont;
            var npShadowGo = new GameObject("NameplateShadow");
            npShadowGo.transform.SetParent(root.transform, false);
            npShadowGo.transform.localPosition = new Vector3(0.025f, 1.14f, 0f);
            npShadowGo.transform.localScale = Vector3.one * 0.026f;
            var tmShadow = npShadowGo.AddComponent<TextMesh>();
            if (crispFont != null)
            {
                tmShadow.font = crispFont;
                var smr0 = npShadowGo.GetComponent<MeshRenderer>();
                if (smr0 != null) smr0.sharedMaterial = crispFont.material;
            }
            tmShadow.text = $"P{actor.PlayerId}";
            tmShadow.fontSize = 80;
            tmShadow.fontStyle = FontStyle.Bold;
            tmShadow.anchor = TextAnchor.MiddleCenter;
            tmShadow.alignment = TextAlignment.Center;
            tmShadow.color = new Color(0.06f, 0.08f, 0.08f, 0.90f);

            var npGo = new GameObject("Nameplate");
            npGo.transform.SetParent(root.transform, false);
            npGo.transform.localPosition = new Vector3(0f, 1.16f, 0f);
            npGo.transform.localScale = Vector3.one * 0.026f;
            var tm = npGo.AddComponent<TextMesh>();
            if (crispFont != null)
            {
                tm.font = crispFont;
                var mr0 = npGo.GetComponent<MeshRenderer>();
                if (mr0 != null) mr0.sharedMaterial = crispFont.material;
            }
            tm.text = $"P{actor.PlayerId}";
            tm.fontSize = 80;
            tm.fontStyle = FontStyle.Bold;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = actor.IsLocal ? new Color(1f, 0.95f, 0.55f) : Color.Lerp(teamColor, Color.white, 0.45f);

            return new ActorVisual
            {
                Root = root,
                SpriteTransform = spriteObj.transform,
                Body = sr,
                Shadow = shSr,
                TeamRing = ringSr,
                TrappedOverlay = trapSr,
                ShieldAura = shieldSr,
                EmoteBadge = emoteSr,
                BunHalo = bunSr,
                LocalArrow = arrowSr,
                Nameplate = tm,
                NameplateShadow = tmShadow,
                RoleId = actor.RoleId,
                Look = CosmeticsByPlayer.TryGetValue(actor.PlayerId, out BattleCosmetics look) ? look : default,
                TrailX = actor.PosX,
                TrailY = actor.PosY
            };
        }

        private BossVisual CreateBossVisual(BattleBossEntity boss)
        {
            var root = new GameObject($"Boss_{boss.BossId}");
            root.transform.SetParent(_dynamicRoot, false);

            var shGo = new GameObject("Shadow");
            shGo.transform.SetParent(root.transform, false);
            shGo.transform.localPosition = new Vector3(0f, -0.26f, 0f);
            shGo.transform.localScale = new Vector3(1.45f, 1.05f, 1f);
            var shSr = shGo.AddComponent<SpriteRenderer>();
            shSr.sprite = _art.GetSoftShadowSprite();

            var spObj = new GameObject("BossSprite");
            spObj.transform.SetParent(root.transform, false);
            spObj.transform.localPosition = new Vector3(0f, -0.26f, 0f);
            spObj.transform.localScale = Vector3.one * 2.05f;
            var sr = spObj.AddComponent<SpriteRenderer>();
            sr.sprite = _art.GetCreatureSprite(boss.BossId, boss.RoleId);

            // Clean 2D Sprite HP bar (ZERO 3D Cubes!)
            Sprite sq = _art.GetWhiteSquareSprite();
            var hpBgGo = new GameObject("HpBg");
            hpBgGo.transform.SetParent(root.transform, false);
            hpBgGo.transform.localPosition = new Vector3(0f, 1.68f, 0f);
            hpBgGo.transform.localScale = new Vector3(1.36f, 0.14f, 1f);
            var bgSr = hpBgGo.AddComponent<SpriteRenderer>();
            bgSr.sprite = sq;
            bgSr.color = new Color(0.10f, 0.14f, 0.14f, 0.90f);

            var hpFillGo = new GameObject("HpFill");
            hpFillGo.transform.SetParent(root.transform, false);
            hpFillGo.transform.localPosition = new Vector3(0f, 1.68f, 0f);
            hpFillGo.transform.localScale = new Vector3(1.30f, 0.09f, 1f);
            var fillSr = hpFillGo.AddComponent<SpriteRenderer>();
            fillSr.sprite = sq;
            fillSr.color = new Color(0.92f, 0.26f, 0.22f, 1f);

            return new BossVisual
            {
                Root = root,
                Body = sr,
                Shadow = shSr,
                HpFill = hpFillGo.transform,
                HpBg = bgSr,
                HpFillSr = fillSr
            };
        }

        private void ApplyCameraTransform()
        {
            if (_camera == null || _width <= 0 || _height <= 0) return;
            _camera.orthographic = true;

            // Auto-fit entire arena cleanly across 16:9 PC, 20:9 mobile, and narrow windows with HUD breathing room
            float aspect = Screen.height > 0 ? (float)Screen.width / Screen.height : (16f / 9f);
            float neededH = (_height + 2.80f) * 0.5f;
            float neededW = (_width + 1.40f) * 0.5f / Mathf.Max(0.5f, aspect);
            float baseSize = Mathf.Max(neededH, neededW);
            _camera.orthographicSize = baseSize / Mathf.Clamp(CameraZoom, 0.72f, 1.38f);

            Vector3 pos = new Vector3(_boardCenter.x, _boardCenter.y, -10f);
            if (_shakeTrauma > 0f && !ReduceShake)
            {
                float udt = Time.unscaledDeltaTime;
                _shakeTimeAccum += udt;
                float shake = _shakeTrauma * _shakeTrauma * _shakeMaxOffset;
                float ox = Mathf.Sin(_shakeTimeAccum * 47.3f) * 0.65f + Mathf.Cos(_shakeTimeAccum * 29.1f) * 0.35f;
                float oy = Mathf.Cos(_shakeTimeAccum * 41.7f) * 0.65f + Mathf.Sin(_shakeTimeAccum * 23.9f) * 0.35f;
                pos.x += ox * shake;
                pos.y += oy * shake;
                _shakeTrauma = Mathf.Max(0f, _shakeTrauma - _shakeDecayRate * udt);
                if (_shakeTrauma <= 0f) _shakeMaxOffset = 0.20f;
            }
            _camera.transform.position = pos;
            _camera.transform.rotation = Quaternion.identity;
        }

        public void SyncView(Rule1BattleSimulation sim, float interpAlpha = 1f)
        {
            if (sim == null || sim.Map == null || _arenaRoot == null) return;

            bool simAdvanced = sim.ElapsedMs != _lastSimElapsedMs;
            _lastSimElapsedMs = sim.ElapsedMs;
            float alpha = Mathf.Clamp01(interpAlpha);

            // 1. Sync destroyed or pushed blocks with shatter particles.
            //    A destroyed element keeps colliding for the native 500 ms CMapElem state-2 countdown: the break
            //    starts visually at once and the sprite fades out until the cell actually retires.
            for (int i = 0; i < _lastCellStates.Length; i++)
            {
                uint retireAt = sim.Map.Cells[i].RetireAtMs;
                bool retiring = retireAt != 0;
                if (retiring && !_lastCellRetiring[i])
                {
                    _lastCellRetiring[i] = true;
                    SpawnShatterSparks(CellCenterWorld(i / _width, i % _width), new Color(0.95f, 0.80f, 0.40f), 7);
                    _retiringRenderers[i] = _cellSceneObjects[i] != null ? _cellSceneObjects[i].GetComponentInChildren<SpriteRenderer>() : null;
                }
                if (retiring && _retiringRenderers[i] != null)
                {
                    float remain = retireAt > sim.ElapsedMs ? (retireAt - sim.ElapsedMs) / (float)Rule1BattleSimulation.MapDestructionMs : 0f;
                    // Brief bright warm hit-flash during the first 120ms of destruction before fading out
                    Color fade = remain > 0.76f ? new Color(1f, 0.96f, 0.78f, 1f) : new Color(1f, 1f, 1f, Mathf.Clamp01(remain * 1.3f));
                    _retiringRenderers[i].color = fade;
                }

                CellCollision curCol = sim.Map.Cells[i].Collision;
                uint curElemId = sim.Map.Cells[i].MapElementId;
                if (_lastCellStates[i] != curCol || _lastCellElementIds[i] != curElemId)
                {
                    int r = i / _width, c = i % _width;
                    bool wasBreakable = _lastCellStates[i] == CellCollision.Breakable;
                    bool alreadyShattered = _lastCellRetiring[i];
                    _lastCellStates[i] = curCol;
                    _lastCellElementIds[i] = curElemId;
                    _lastCellRetiring[i] = retiring;
                    _retiringRenderers[i] = null;

                    if (_cellSceneObjects[i] != null && curCol == CellCollision.Open)
                    {
                        if (wasBreakable && !alreadyShattered)
                            SpawnShatterSparks(CellCenterWorld(r, c), new Color(0.95f, 0.80f, 0.40f), 7);
                        Destroy(_cellSceneObjects[i]);
                        _cellSceneObjects[i] = null;
                    }
                    else if (curCol != CellCollision.Open)
                    {
                        if (_cellSceneObjects[i] != null)
                        {
                            Destroy(_cellSceneObjects[i]);
                            _cellSceneObjects[i] = null;
                        }
                        var cell = sim.Map.Cells[i];
                        int visId = cell.MapElementId > 0 ? (int)cell.MapElementId : (cell.VisualSceneElementId > 0 ? cell.VisualSceneElementId : 3015);
                        var movedObj = new MapVisualObject
                        {
                            Layer = 1,
                            ElementId = visId,
                            AnchorRow = r,
                            AnchorCol = c,
                            IsBreakable = curCol == CellCollision.Breakable,
                            IsPushable = cell.Pushable
                        };
                        _cellSceneObjects[i] = SpawnMapVisualObject(movedObj, out _, out _);
                    }
                }
            }

            // 2. Update characters (smooth interpolation + real 4-dir run cycles + Y-Sort + Daoist state FX)
            int shieldFrame = Mathf.FloorToInt(Time.time * 10f);
            foreach (var actor in sim.Actors)
            {
                if (!_actorVisuals.TryGetValue(actor.PlayerId, out var vis))
                {
                    vis = CreateActorVisual(actor);
                    _actorVisuals[actor.PlayerId] = vis;
                }
                if (actor.State == ActorLifeState.Dead)
                {
                    if (vis.Root.activeSelf)
                        SpawnShatterSparks(PixelToWorld(actor.PosX, actor.PosY), new Color(0.55f, 0.92f, 1f), 10);
                    vis.Root.SetActive(false);
                    vis.PosInitialized = false;
                    continue;
                }
                vis.Root.SetActive(true);

                // Remote actors render their native path position plus the fading correction offset
                // (Core BlendRemoteCorrection); the local actor's offset is always zero.
                float renderX = actor.PosX + actor.VisualOffsetX;
                float renderY = actor.PosY + actor.VisualOffsetY;
                if (!vis.PosInitialized)
                {
                    vis.PrevPosX = vis.CurrPosX = renderX;
                    vis.PrevPosY = vis.CurrPosY = renderY;
                    vis.PosInitialized = true;
                }
                else if (simAdvanced)
                {
                    float dx = renderX - vis.CurrPosX;
                    float dy = renderY - vis.CurrPosY;
                    if (dx * dx + dy * dy > 60f * 60f)
                    {
                        // Snap on respawn/teleport
                        vis.PrevPosX = vis.CurrPosX = renderX;
                        vis.PrevPosY = vis.CurrPosY = renderY;
                    }
                    else
                    {
                        vis.PrevPosX = vis.CurrPosX;
                        vis.PrevPosY = vis.CurrPosY;
                        vis.CurrPosX = renderX;
                        vis.CurrPosY = renderY;
                    }
                }

                float interpX = Mathf.Lerp(vis.PrevPosX, vis.CurrPosX, alpha);
                float interpY = Mathf.Lerp(vis.PrevPosY, vis.CurrPosY, alpha);
                vis.Root.transform.position = PixelToWorld(interpX, interpY);

                // Exact 2.5D Y-sort order by actor's feet pixel Y
                int actorOrder = Mathf.RoundToInt(interpY + 18f) * 10 + 4;
                vis.Shadow.sortingOrder = actorOrder - 3;
                vis.TeamRing.sortingOrder = actorOrder - 2;
                vis.Body.sortingOrder = actorOrder;
                vis.TrappedOverlay.sortingOrder = actorOrder + 1;
                vis.ShieldAura.sortingOrder = actorOrder + 2;
                vis.EmoteBadge.sortingOrder = 9500;
                vis.BunHalo.sortingOrder = actorOrder + 3;
                if (vis.LocalArrow != null)
                {
                    vis.LocalArrow.sortingOrder = 9600;
                    vis.LocalArrow.transform.localPosition = new Vector3(0f, 1.38f + 0.06f * Mathf.Sin(Time.time * 5.5f), 0f);
                }

                bool isTrapped = actor.State == ActorLifeState.Trapped;
                if (vis.LastTrapped && !isTrapped)
                {
                    // Trigger Daoist Rescue Cloud Arc FX when rescued from bubble!
                    SpawnRescueArcFx(vis.Root.transform.position);
                }
                vis.LastTrapped = isTrapped;

                // Trapped water bubble wobble
                vis.TrappedOverlay.gameObject.SetActive(isTrapped);
                if (isTrapped)
                {
                    vis.TrappedOverlay.sprite = CachedShieldSprite(shieldFrame);
                    float w = 1.36f + 0.09f * Mathf.Sin(Time.time * 7.5f);
                    float h = 1.36f - 0.08f * Mathf.Sin(Time.time * 7.5f);
                    vis.TrappedOverlay.transform.localScale = new Vector3(w, h, 1f);
                }

                // Animated 8-frame Daoist Jade Shield Aura
                bool invuln = actor.IsInvulnerable(sim.ElapsedMs);
                vis.ShieldAura.gameObject.SetActive(invuln && !isTrapped);
                if (invuln && !isTrapped)
                {
                    vis.ShieldAura.sprite = CachedShieldSprite(shieldFrame);
                    float pulse = 1.48f + 0.07f * Mathf.Sin(Time.time * 6f);
                    vis.ShieldAura.transform.localScale = Vector3.one * pulse;
                }

                vis.EmoteBadge.gameObject.SetActive(actor.ActiveEmotionId != 0 && sim.ElapsedMs < actor.EmotionExpireAtMs);
                // Every player holding a bun shows it overhead (native rule 3 lets several carry at once),
                // tinted with the colour of the team the bun belongs to.
                bool carryingBun = sim.IsCarryingBun(actor.PlayerId);
                vis.BunHalo.gameObject.SetActive(carryingBun);
                if (carryingBun)
                {
                    vis.BunHalo.transform.localPosition = new Vector3(0f, 1.24f + 0.05f * Mathf.Sin(Time.time * 4.5f), 0f);
                    vis.BunHalo.color = sim.TryGetCarriedBun(actor.PlayerId, out byte carriedColour) ? BunTint(carriedColour) : Color.white;
                }

                // Select crisp sprite: Trapped / Transformation / Real 4-dir Run Frame / Idle
                Color teamColor = TeamColor(actor.TeamId);
                string mythSkin = actor.IsLocal ? _art.LocalHeroSkinSlug : null;
                bool useMyth = !string.IsNullOrEmpty(mythSkin);
                if (isTrapped)
                {
                    vis.Body.sprite = (useMyth ? _art.GetMythTrappedSprite(mythSkin, teamColor) : null)
                        ?? CachedTrappedSprite(vis.RoleId, teamColor);
                    vis.SpriteTransform.localScale = Vector3.one * 1.48f;
                }
                else if (actor.AvatarRoleId != 0)
                {
                    vis.Body.sprite = CachedTransformationSprite(actor.AvatarRoleId, teamColor)
                        ?? (useMyth ? _art.GetMythCharacterSprite(mythSkin, DirectionSuffix(actor.Facing), teamColor) : null)
                        ?? CachedIdleSprite(vis.RoleId, actor.Facing, teamColor);
                    float breathe = 1.72f + (actor.Moving ? 0.06f * Mathf.Sin(Time.time * 12f) : 0.02f * Mathf.Sin(Time.time * 3.5f));
                    vis.SpriteTransform.localScale = Vector3.one * breathe;
                }
                else if (actor.Moving)
                {
                    string dirSuffix = DirectionSuffix(actor.Facing);
                    int frameCount = useMyth ? _art.GetMythRunFrameCount(mythSkin, dirSuffix) : CachedRunFrameCount(vis.RoleId, actor.Facing);
                    if (useMyth && frameCount <= 0)
                    {
                        useMyth = false;
                        frameCount = CachedRunFrameCount(vis.RoleId, actor.Facing);
                    }
                    float fps = frameCount >= 12 ? (12f + actor.SpeedRate * 1.1f)
                        : (frameCount >= 8 ? (11.5f + actor.SpeedRate * 0.95f) : (8f + actor.SpeedRate * 0.7f));
                    vis.WalkCycleTime += Time.deltaTime * fps;
                    if (frameCount > 0)
                    {
                        vis.Body.sprite = useMyth
                            ? _art.GetMythRunSprite(mythSkin, dirSuffix, Mathf.FloorToInt(vis.WalkCycleTime), teamColor)
                            : CachedRunSprite(vis.RoleId, actor.Facing, Mathf.FloorToInt(vis.WalkCycleTime), frameCount, teamColor);
                        vis.SpriteTransform.localScale = Vector3.one * 1.62f;
                    }
                    else
                    {
                        vis.Body.sprite = (useMyth ? _art.GetMythCharacterSprite(mythSkin, dirSuffix, teamColor) : null)
                            ?? CachedIdleSprite(vis.RoleId, actor.Facing, teamColor);
                        float bob = 1f + 0.04f * Mathf.Sin(Time.time * 14f);
                        vis.SpriteTransform.localScale = new Vector3(1.62f / bob, 1.62f * bob, 1f);
                    }
                }
                else
                {
                    vis.WalkCycleTime = 0f;
                    vis.Body.sprite = (useMyth ? _art.GetMythCharacterSprite(mythSkin, DirectionSuffix(actor.Facing), teamColor) : null)
                        ?? CachedIdleSprite(vis.RoleId, actor.Facing, teamColor);
                    float idleBreath = 1f + 0.018f * Mathf.Sin(Time.time * 3.2f + actor.PlayerId);
                    vis.SpriteTransform.localScale = new Vector3(1.62f / idleBreath, 1.62f * idleBreath, 1f);
                }

                // Subtle status tinting
                if (actor.TransformationSceneId == 104) vis.Body.color = new Color(0.75f, 0.96f, 1f, 0.75f);
                else if (actor.TransformationSceneId == 110) vis.Body.color = new Color(0.96f, 0.56f, 0.96f, 1f);
                else if (actor.MovementStatus == MovementStatusKind.Slow) vis.Body.color = new Color(0.62f, 0.88f, 1f, 1f);
                else if (actor.MovementStatus == MovementStatusKind.ForcedSlide) vis.Body.color = new Color(1f, 0.98f, 0.68f, 1f);
                else vis.Body.color = Color.white;

                // Cosmetic trail: one stamp per TrailStepPx of rendered travel. It reads the drawn position only and
                // feeds nothing back, so it cannot touch movement or timing. A trapped player floats and leaves none,
                // and neither does a player under a hide-under tile: a cosmetic must never give a hiding player away.
                if (vis.Look.Footprint != 0 || vis.Look.Phantom != 0)
                {
                    float trailDx = interpX - vis.TrailX, trailDy = interpY - vis.TrailY;
                    float travelled = trailDx * trailDx + trailDy * trailDy;
                    if (travelled >= TrailStepPx * TrailStepPx && IsUnderCanopy(actor.CurrentCell))
                    {
                        vis.TrailX = interpX;
                        vis.TrailY = interpY;
                    }
                    else if (isTrapped || travelled > TrailJumpPx * TrailJumpPx)
                    {
                        vis.TrailX = interpX;
                        vis.TrailY = interpY;
                    }
                    else if (travelled >= TrailStepPx * TrailStepPx)
                    {
                        vis.TrailX = interpX;
                        vis.TrailY = interpY;
                        Vector3 at = vis.Root.transform.position;
                        if (vis.Look.Footprint != 0) SpawnCosmeticStamp(CosmeticKind.Footprint, vis.Look.Footprint, at);
                        if (vis.Look.Phantom != 0) SpawnCosmeticStamp(CosmeticKind.Phantom, vis.Look.Phantom, at);
                    }
                }

                // Nameplate text & ordering
                if (vis.Nameplate != null && (vis.NameplateHp != actor.NativeHitPoints || vis.NameplateMaxHp != actor.MaxNativeHitPoints))
                {
                    // Rebuilt only when the displayed durability changes: no per-frame string allocation.
                    vis.NameplateHp = actor.NativeHitPoints;
                    vis.NameplateMaxHp = actor.MaxNativeHitPoints;
                    string hpStr = actor.MaxNativeHitPoints > 0 ? $" [{actor.NativeHitPoints}/{actor.MaxNativeHitPoints}]" : string.Empty;
                    string tag = actor.IsLocal ? $"★P{actor.PlayerId}{hpStr}" : $"P{actor.PlayerId}{hpStr}";
                    vis.Nameplate.text = tag;
                    if (vis.NameplateShadow != null) vis.NameplateShadow.text = tag;
                    var mr = vis.Nameplate.GetComponent<MeshRenderer>();
                    if (mr != null) mr.sortingOrder = 9550;
                    if (vis.NameplateShadow != null)
                    {
                        var smr = vis.NameplateShadow.GetComponent<MeshRenderer>();
                        if (smr != null) smr.sortingOrder = 9549;
                    }
                }
            }

            // 2b. Canopy / Bush transparency when local player steps under a CanHide tile
            if (_canopies.Count > 0 && sim.LocalActor != null && sim.LocalActor.State != ActorLifeState.Dead)
            {
                var lCell = sim.LocalActor.CurrentCell;
                for (int i = 0; i < _canopies.Count; i++)
                {
                    var ce = _canopies[i];
                    if (ce.Renderer == null) continue;
                    bool inside = lCell.Row >= ce.AnchorRow && lCell.Row < ce.AnchorRow + ce.FootH &&
                                  lCell.Col >= ce.AnchorCol && lCell.Col < ce.AnchorCol + ce.FootW;
                    float targetA = inside ? 0.45f : 1.0f;
                    Color cur = ce.Renderer.color;
                    cur.a = Mathf.MoveTowards(cur.a, targetA, Time.deltaTime * 4.5f);
                    ce.Renderer.color = cur;
                }
            }

            // 2c. Active Pet Companion hovering gently behind local player
            if (HasActivePet && sim.LocalActor != null && sim.LocalActor.State != ActorLifeState.Dead)
            {
                if (_localPetVisual == null)
                {
                    _localPetVisual = new GameObject("ActivePetCompanion");
                    _localPetVisual.transform.SetParent(_dynamicRoot, false);
                    _localPetVisual.transform.localScale = Vector3.one * 0.78f;
                    _localPetSr = _localPetVisual.AddComponent<SpriteRenderer>();
                    _localPetSr.sprite = _art.GetPetSprite(ActivePetTypeId);
                    _localPetVisualTypeId = ActivePetTypeId;
                }
                else if (_localPetVisualTypeId != ActivePetTypeId)
                {
                    _localPetVisualTypeId = ActivePetTypeId;
                    _localPetSr.sprite = _art.GetPetSprite(ActivePetTypeId);
                }
                _localPetVisual.SetActive(true);
                float ang = Time.time * 2.2f;
                Vector3 hostPos = PixelToWorld(sim.LocalActor.PosX, sim.LocalActor.PosY);
                _localPetVisual.transform.position = hostPos + new Vector3(Mathf.Cos(ang) * 0.56f, 0.36f + 0.08f * Mathf.Sin(Time.time * 4.5f), 0f);
                _localPetSr.sortingOrder = Mathf.RoundToInt(sim.LocalActor.PosY + 22f) * 10 + 5;
            }
            else if (_localPetVisual != null)
            {
                _localPetVisual.SetActive(false);
            }

            // 3. Sync bombs (multi-frame animated Daoist Taiji bubble + urgency pulse + soft shadow + Y-Sort)
            int bubbleFrame = Mathf.FloorToInt(Time.time * 6f);
            EnsureBombPool(sim.Bombs.Count);
            for (int i = 0; i < _pooledBombs.Count; i++)
            {
                bool active = i < sim.Bombs.Count;
                _pooledBombs[i].Root.SetActive(active);
                if (!active) continue;

                var b = sim.Bombs[i];
                var bv = _pooledBombs[i];
                bv.Root.transform.position = CellCenterWorld(b.Cell.Row, b.Cell.Col);

                float remainSec = b.ExplodeAtMs > sim.ElapsedMs ? (b.ExplodeAtMs - sim.ElapsedMs) / 1000f : 0f;
                if (!_bombSpawnTimes.TryGetValue(b.BombId, out float bornAt))
                {
                    bornAt = Time.time;
                    _bombSpawnTimes[b.BombId] = bornAt;
                }
                float popT = Mathf.Clamp01((Time.time - bornAt) / 0.16f);
                float popW = Mathf.Lerp(1.28f, 1.0f, popT);
                float popH = Mathf.Lerp(0.74f, 1.0f, popT);
                float freq = remainSec < 0.75f ? 16f : 8.5f;
                float amp = remainSec < 0.75f ? 0.13f : 0.08f;
                float pulse = 1.0f + amp * Mathf.Sin(Time.time * freq + b.BombId);
                bv.Body.transform.localScale = new Vector3(0.96f * pulse * popW, 0.96f / pulse * popH, 1f);
                CosmeticsByPlayer.TryGetValue(b.OwnerId, out BattleCosmetics bombLook);
                bv.Body.sprite = CachedBubbleSprite(bombLook.Bubble, bubbleFrame + (int)(b.BombId % 3));

                var owner = sim.GetActor(b.OwnerId);
                bool hasPassive = owner != null && owner.PassiveEffects != Qqtang.Core.Protocol.PassiveFunctionEffectMask.None;
                if (remainSec < 0.55f)
                    bv.Body.color = Color.Lerp(Color.white, new Color(1f, 0.82f, 0.55f), 0.5f + 0.5f * Mathf.Sin(Time.time * 24f));
                else
                    bv.Body.color = hasPassive ? new Color(1f, 0.93f, 0.62f, 1f) : Color.white;

                bv.Glow.color = remainSec < 0.65f
                    ? new Color(1f, 0.72f, 0.28f, 0.36f)
                    : new Color(0.42f, 0.90f, 0.82f, 0.24f);

                int bOrder = (b.Cell.Row + 1) * 40 * 10 + 1;
                bv.Shadow.sortingOrder = bOrder - 2;
                bv.Glow.sortingOrder = bOrder - 1;
                bv.Body.sortingOrder = bOrder;
            }

            // 4. Sync flames (9-frame Daoist cloud flame10 + warm aura + directional elongation + one-shot Cloudburst FX)
            _currFlameCells.Clear();
            for (int i = 0; i < sim.Flames.Count; i++)
                _currFlameCells.Add(sim.Flames[i].Cell.Row * _width + sim.Flames[i].Cell.Col);

            // Trigger 8-frame Cloudburst Explosion FX on newly ignited blast clusters
            int burstsThisFrame = 0;
            for (int i = 0; i < sim.Flames.Count; i++)
            {
                var f = sim.Flames[i];
                int cellKey = f.Cell.Row * _width + f.Cell.Col;
                if (!_prevFlameCells.Contains(cellKey))
                {
                    bool hasH = _currFlameCells.Contains(f.Cell.Row * _width + Mathf.Max(0, f.Cell.Col - 1)) ||
                                _currFlameCells.Contains(f.Cell.Row * _width + Mathf.Min(_width - 1, f.Cell.Col + 1));
                    bool hasV = _currFlameCells.Contains(Mathf.Max(0, f.Cell.Row - 1) * _width + f.Cell.Col) ||
                                _currFlameCells.Contains(Mathf.Min(_height - 1, f.Cell.Row + 1) * _width + f.Cell.Col);
                    if ((hasH && hasV) || burstsThisFrame == 0)
                    {
                        SpawnCloudburstFx(CellCenterWorld(f.Cell.Row, f.Cell.Col));
                        burstsThisFrame++;
                        if (burstsThisFrame >= 3) break;
                    }
                }
            }
            _prevFlameCells.Clear();
            foreach (int k in _currFlameCells) _prevFlameCells.Add(k);

            int flameFrame = Mathf.FloorToInt(Time.time * 16f);
            EnsureFlamePool(sim.Flames.Count);
            for (int i = 0; i < _pooledFlames.Count; i++)
            {
                bool active = i < sim.Flames.Count;
                _pooledFlames[i].Root.SetActive(active);
                if (!active) continue;

                var f = sim.Flames[i];
                var fv = _pooledFlames[i];
                fv.Root.transform.position = CellCenterWorld(f.Cell.Row, f.Cell.Col);
                CosmeticsByPlayer.TryGetValue(f.OwnerId, out BattleCosmetics flameLook);
                fv.Body.sprite = CachedFlameSprite(flameLook.Bubble, flameFrame + i);

                bool connH = (f.Cell.Col > 0 && _currFlameCells.Contains(f.Cell.Row * _width + f.Cell.Col - 1)) ||
                             (f.Cell.Col + 1 < _width && _currFlameCells.Contains(f.Cell.Row * _width + f.Cell.Col + 1));
                bool connV = (f.Cell.Row > 0 && _currFlameCells.Contains((f.Cell.Row - 1) * _width + f.Cell.Col)) ||
                             (f.Cell.Row + 1 < _height && _currFlameCells.Contains((f.Cell.Row + 1) * _width + f.Cell.Col));

                float sx = connH && !connV ? 1.24f : 1.08f;
                float sy = connV && !connH ? 1.24f : 1.08f;
                float fade = f.ExpireAtMs > sim.ElapsedMs ? Mathf.Clamp01((f.ExpireAtMs - sim.ElapsedMs) / 220f) : 0.4f;
                fv.Body.transform.localScale = new Vector3(sx, sy, 1f);
                fv.Body.color = new Color(1f, 0.98f, 0.90f, Mathf.Lerp(0.35f, 1f, fade));
                fv.Glow.color = new Color(1f, 0.78f, 0.25f, 0.42f * fade);

                int fOrder = (f.Cell.Row + 1) * 40 * 10 + 3;
                fv.Glow.sortingOrder = fOrder - 1;
                fv.Body.sortingOrder = fOrder;
            }

            // 5. Sync visible pickups (all 18 HD Daoist pickup sprites + gentle float + glow)
            int visiblePickups = 0;
            for (int i = 0; i < sim.Pickups.Count; i++)
                if (!sim.Pickups[i].Hidden && !sim.Pickups[i].Consumed) visiblePickups++;
            EnsurePickupPool(visiblePickups);
            int pIdx = 0;
            for (int i = 0; i < sim.Pickups.Count; i++)
            {
                var p = sim.Pickups[i];
                if (p.Hidden || p.Consumed) continue;
                var pv = _pooledPickups[pIdx++];
                pv.Root.SetActive(true);
                Vector3 basePos = CellCenterWorld(p.Cell.Row, p.Cell.Col);
                pv.Root.transform.position = basePos;
                float bob = 0.08f * Mathf.Sin(Time.time * 4.2f + pIdx * 0.7f);
                pv.Body.transform.localPosition = new Vector3(0f, 0.08f + bob, 0f);
                Color pCol = PickupColor(p.SceneId);
                pv.Body.sprite = CachedPickupSprite(p.SceneId, pCol);
                pv.Aura.color = new Color(pCol.r, pCol.g, pCol.b, 0.28f + 0.10f * Mathf.Sin(Time.time * 5f + pIdx));
                int pOrder = (p.Cell.Row + 1) * 40 * 10 + 0;
                pv.Shadow.sortingOrder = pOrder - 2;
                pv.Aura.sortingOrder = pOrder - 1;
                pv.Body.sortingOrder = pOrder;
            }
            for (int i = pIdx; i < _pooledPickups.Count; i++) _pooledPickups[i].Root.SetActive(false);
            SyncAirDrop(sim, alpha);

            // 6. Sync Boss / Exploration Creature entities
            foreach (var boss in sim.Bosses)
            {
                if (!_bossVisuals.TryGetValue(boss.BossId, out var bVis))
                {
                    bVis = CreateBossVisual(boss);
                    _bossVisuals[boss.BossId] = bVis;
                }
                bVis.Root.SetActive(boss.Alive);
                if (!boss.Alive) continue;
                float bob = 0.06f * Mathf.Sin(Time.time * 3.5f + boss.BossId);
                bVis.Root.transform.position = PixelToWorld(boss.PosX, boss.PosY) + new Vector3(0f, bob, 0f);
                float ratio = boss.MaxHp > 0 ? Mathf.Clamp01((float)boss.Hp / boss.MaxHp) : 0f;
                bVis.HpFill.localScale = new Vector3(1.30f * ratio, 0.09f, 1f);
                bVis.HpFill.localPosition = new Vector3(-0.65f * (1f - ratio), 1.68f, 0f);

                int bossOrder = Mathf.RoundToInt(boss.PosY + 24f) * 10 + 4;
                bVis.Shadow.sortingOrder = bossOrder - 2;
                bVis.Body.sortingOrder = bossOrder;
                bVis.HpBg.sortingOrder = 9510;
                bVis.HpFillSr.sortingOrder = 9511;
            }

            // 7. Sync placed Field Objects (41=Trap, 42=Banana, 43=Glue — real Daoist sprites + warning ring)
            EnsureFieldObjPool(_pooledFieldObjects, sim.FieldObjects.Count);
            for (int i = 0; i < _pooledFieldObjects.Count; i++)
            {
                bool active = i < sim.FieldObjects.Count;
                _pooledFieldObjects[i].Root.SetActive(active);
                if (!active) continue;
                var fo = sim.FieldObjects[i];
                var fv = _pooledFieldObjects[i];
                fv.Root.transform.position = CellCenterWorld(fo.Cell.Row, fo.Cell.Col);
                Color ringCol = fo.ActionId == 41 ? new Color(0.92f, 0.24f, 0.22f, 0.78f)
                    : (fo.ActionId == 42 ? new Color(1f, 0.86f, 0.22f, 0.80f) : new Color(0.24f, 0.82f, 0.90f, 0.78f));
                fv.Ring.color = ringCol;
                fv.Body.sprite = CachedPickupSprite(fo.ActionId, ringCol);
                int fOrder = (fo.Cell.Row + 1) * 40 * 10 - 1;
                fv.Ring.sortingOrder = fOrder - 1;
                fv.Body.sortingOrder = fOrder;
            }

            // 8. Sync flying Action Projectiles (44=Dart, 46=Axe — spinning Daoist sprite!)
            EnsureProjectilePool(sim.Projectiles.Count);
            for (int i = 0; i < _pooledProjectiles.Count; i++)
            {
                bool active = i < sim.Projectiles.Count;
                _pooledProjectiles[i].gameObject.SetActive(active);
                if (!active) continue;
                var pr = sim.Projectiles[i];
                float dur = Mathf.Max(1f, pr.ResolveAtMs - pr.CreatedAtMs);
                float t = Mathf.Clamp01((sim.ElapsedMs - pr.CreatedAtMs) / dur);
                Vector3 p0 = CellCenterWorld(pr.StartCell.Row, pr.StartCell.Col) + new Vector3(0f, 0.22f, 0f);
                Vector3 p1 = CellCenterWorld(pr.TargetCell.Row, pr.TargetCell.Col) + new Vector3(0f, 0.22f, 0f);
                var sr = _pooledProjectiles[i];
                sr.transform.position = Vector3.Lerp(p0, p1, t);
                sr.transform.rotation = Quaternion.Euler(0f, 0f, Time.time * 720f);
                sr.sprite = CachedPickupSprite(pr.ActionId, pr.ActionId == 46 ? new Color(0.95f, 0.35f, 0.22f) : Color.white);
                sr.sortingOrder = 9200;
            }

            // 9. Bun Objective & Tank/Sculpture Base pillars
            SyncBunObjective(sim);

            if (sim.TankBaseHpByTeam.Count > 0)
            {
                SyncBasePillar(ref _basePillar1, 1, 1, new Color(0.92f, 0.30f, 0.26f), sim.TankBaseHpByTeam.TryGetValue(1, out int hp1) ? hp1 : 0);
                SyncBasePillar(ref _basePillar2, _height - 2, _width - 2, new Color(0.24f, 0.56f, 0.96f), sim.TankBaseHpByTeam.TryGetValue(2, out int hp2) ? hp2 : 0);
            }

            // 10. Adventure stage-clear golden doorway portal beacon (2D pulsing jade-gold rings!)
            if (sim.AdventureDoorwayActive)
            {
                if (_adventureDoorwayPortal == null)
                {
                    _adventureDoorwayPortal = new GameObject("AdventureDoorwayPortal");
                    _adventureDoorwayPortal.transform.SetParent(_dynamicRoot, false);
                    _portalOuterRing = _adventureDoorwayPortal.AddComponent<SpriteRenderer>();
                    _portalOuterRing.sprite = _art.GetSoftRingSprite();
                    _portalOuterRing.color = new Color(1f, 0.85f, 0.26f, 0.92f);

                    var innerGo = new GameObject("InnerGlow");
                    innerGo.transform.SetParent(_adventureDoorwayPortal.transform, false);
                    innerGo.transform.localScale = Vector3.one * 0.86f;
                    _portalInnerRing = innerGo.AddComponent<SpriteRenderer>();
                    _portalInnerRing.sprite = _art.GetSoftGlowSprite();
                    _portalInnerRing.color = new Color(0.45f, 0.95f, 0.78f, 0.65f);
                }
                _adventureDoorwayPortal.SetActive(true);
                float pulse = 1.05f + 0.14f * Mathf.Sin(Time.time * 5.5f);
                _adventureDoorwayPortal.transform.localScale = new Vector3(pulse, pulse * 0.72f, 1f);
                _adventureDoorwayPortal.transform.position = CellCenterWorld(sim.AdventureDoorwayCell.Row, sim.AdventureDoorwayCell.Col);
                int pOrd = (sim.AdventureDoorwayCell.Row + 1) * 40 * 10 - 1;
                if (_portalOuterRing != null) _portalOuterRing.sortingOrder = pOrd;
                if (_portalInnerRing != null) _portalInnerRing.sortingOrder = pOrd - 1;
            }
            else if (_adventureDoorwayPortal != null)
            {
                _adventureDoorwayPortal.SetActive(false);
            }

            // 11. Step active one-shot effects (Cloudbursts, Rescue Arcs, Shatter Sparks)
            StepTransientEffects(Time.deltaTime);

            ApplyCameraTransform();
        }

        /// <summary>
        /// Air drop: a crane crosses from right to left and lets each item go above its column; the item reaches its cell in
        /// the very step from which it can be picked up. Until then a faint ring on the floor, under everything else, shows
        /// where. Without its art only the crane is missing.
        /// </summary>
        private void SyncAirDrop(Rule1BattleSimulation sim, float alpha)
        {
            uint sentAt = sim.PickupBirdSentAtMs;
            float flown = (int)(sim.ElapsedMs - sentAt) + alpha * Rule1BattleSimulation.MovementProjectionStepMs;
            float fadeIn = Mathf.Clamp01(flown / 300f); // on a wide screen the bird sets off inside the picture

            sim.PickupBirdAt(flown, out float birdX, out float birdY);
            float leftEdge = _boardCenter.x - _camera.orthographicSize * _camera.aspect;
            Sprite bird = sentAt != 0 && flown >= 0f && birdX * PxToWorld > leftEdge - BirdSize * 0.5f ? CachedBirdSprite((int)(flown / 110f)) : null;
            if (_bird == null && bird != null)
            {
                var go = new GameObject("AirDropBird");
                go.transform.SetParent(_dynamicRoot, false);
                go.transform.localScale = Vector3.one * BirdSize;
                _bird = go.AddComponent<SpriteRenderer>();
                _bird.sortingOrder = BirdOrder;
            }
            if (_bird != null) _bird.gameObject.SetActive(bird != null);
            if (bird != null)
            {
                _bird.sprite = bird;
                _bird.color = new Color(1f, 1f, 1f, fadeIn);
                // The path is that of the bag, which hangs a third of the picture below its middle.
                _bird.transform.position = PixelToWorld(birdX, birdY) + new Vector3(0f, BirdSize / 3f, 0f);
            }

            IReadOnlyList<FlyingPickup> items = sim.FlyingPickups;
            EnsureFieldObjPool(_pooledFlyingPickups, items.Count);
            for (int i = 0; i < _pooledFlyingPickups.Count; i++)
            {
                FieldObjVisual fv = _pooledFlyingPickups[i];
                bool active = i < items.Count;
                fv.Root.SetActive(active);
                if (!active) continue;
                FlyingPickup item = items[i];
                fv.Root.transform.position = CellCenterWorld(item.Cell.Row, item.Cell.Col);
                fv.Ring.color = new Color(1f, 0.2f, 0.75f, 0.4f * fadeIn); // stands out on every floor, sand and grass too; no team's colour
                fv.Ring.sortingOrder = FloorCosmeticOrder + 3;

                float drop = (int)(item.DropsAtMs - sentAt);
                fv.Body.enabled = flown >= drop;
                if (!fv.Body.enabled) continue;
                float fall = (flown - drop) / (item.LandsAtMs - item.DropsAtMs);
                sim.PickupBirdAt(drop, out float fromX, out float fromY);
                // It ends as section 5 or 7 will draw it once it lies there.
                bool field = item.SceneId == 42 || item.SceneId == 43;
                fv.Body.transform.position = Vector3.Lerp(PixelToWorld(fromX, fromY), fv.Root.transform.position + new Vector3(0f, field ? 0f : 0.08f, 0f), fall);
                fv.Body.transform.localScale = Vector3.one * Mathf.Lerp(0.5f, field ? 0.72f : 0.88f, fall);
                fv.Body.sprite = CachedPickupSprite(item.SceneId, PickupColor(item.SceneId));
                fv.Body.sortingOrder = BirdOrder - 1;
            }
        }

        /// <summary>
        /// Bun objective markers. Native rule 3 conserves every bun: it is stored in a house, carried (overhead
        /// halo on the actor) or lying loose where its carrier was defeated. One marker per stored bun floats over
        /// the house's delivery cell, tinted with the colour of the team the bun belongs to, so both the remaining
        /// home buns and the captured ones can be read at a glance. Offline practice keeps its single bun.
        /// </summary>
        private void SyncBunObjective(Rule1BattleSimulation sim)
        {
            int used = 0;
            float bob = 0.08f * Mathf.Sin(Time.time * 4f);
            if (sim.UsesNativeBunObjective)
            {
                for (int i = 0; i < sim.BunBases.Count; i++)
                {
                    BunBase house = sim.BunBases[i];
                    int total = house.TotalStored;
                    if (total <= 0) continue;
                    Vector3 centre = CellCenterWorld(house.TriggerCell.Row, house.TriggerCell.Col);
                    int slot = 0;
                    foreach (var stored in house.StoredByColour)
                    {
                        for (int n = 0; n < stored.Value; n++, slot++)
                        {
                            float offsetX = (slot - (total - 1) * 0.5f) * 0.30f;
                            PlaceBunOrb(used++, centre + new Vector3(offsetX, 0.62f + bob, 0f), 0.46f, BunTint(stored.Key), 9450);
                        }
                    }
                }
                for (int i = 0; i < sim.LooseBuns.Count; i++)
                {
                    LooseBun loose = sim.LooseBuns[i];
                    PlaceBunOrb(used++, CellCenterWorld(loose.Cell.Row, loose.Cell.Col) + new Vector3(0f, 0.14f + bob, 0f), 0.84f,
                        BunTint(loose.ColourTeam), (loose.Cell.Row + 1) * 40 * 10 + 3);
                }
            }
            else if ((sim.NativeRule == 3 || (sim.IsOfflineSoloMode && sim.OfflineMode == OfflinePracticeMode.BunCapture)) && sim.BunCarrierPlayerId == 0)
            {
                GridCell bunCell = sim.Map.ObjectiveCells.Count > 0 && !sim.IsOfflineSoloMode ? sim.Map.ObjectiveCells[0] : sim.OfflineBunCell;
                PlaceBunOrb(used++, CellCenterWorld(bunCell.Row, bunCell.Col) + new Vector3(0f, 0.14f + bob, 0f), 0.96f,
                    Color.white, (bunCell.Row + 1) * 40 * 10 + 3);
            }
            for (int i = used; i < _bunOrbs.Count; i++)
                if (_bunOrbs[i].gameObject.activeSelf) _bunOrbs[i].gameObject.SetActive(false);
        }

        private void PlaceBunOrb(int index, Vector3 position, float scale, Color tint, int sortingOrder)
        {
            while (_bunOrbs.Count <= index)
            {
                var go = new GameObject("ObjectiveBun");
                go.transform.SetParent(_dynamicRoot, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sprite = _art.GetSprite("effects/bun", new Color(1f, 0.88f, 0.36f, 0.98f), circleMask: true);
                _bunOrbs.Add(sr);
            }
            SpriteRenderer orb = _bunOrbs[index];
            if (!orb.gameObject.activeSelf) orb.gameObject.SetActive(true);
            orb.transform.position = position;
            orb.transform.localScale = new Vector3(scale, scale, 1f);
            orb.color = tint;
            orb.sortingOrder = sortingOrder;
        }

        private static Color BunTint(byte colourTeam) =>
            colourTeam == 0 ? Color.white : Color.Lerp(Color.white, TeamColor(colourTeam), 0.55f);

        private void SpawnCloudburstFx(Vector3 pos)
        {
            if (_fxRoot == null) return;
            OneShotBurstFx b;
            if (_burstPool.Count > 0)
            {
                b = _burstPool.Pop();
                b.Go.SetActive(true);
            }
            else
            {
                var go = new GameObject("CloudburstFx");
                go.transform.SetParent(_fxRoot, false);
                var sr = go.AddComponent<SpriteRenderer>();
                sr.sortingOrder = 9300;
                b = new OneShotBurstFx { Go = go, Sr = sr };
            }
            b.Go.transform.position = pos;
            b.Go.transform.localScale = Vector3.one * 1.65f;
            b.Sr.sprite = CachedBurstSprite(0);
            b.Sr.color = Color.white;
            b.Age = 0f;
            b.Duration = 0.36f;
            _activeBursts.Add(b);

            // Expanding jade-gold shockwave ring on burst (reuses stamp pool, zero GC)
            CosmeticStamp wave;
            if (_stampPool.Count > 0)
            {
                wave = _stampPool.Pop();
                wave.Go.SetActive(true);
            }
            else
            {
                var wgo = new GameObject("BurstWave");
                wgo.transform.SetParent(_fxRoot, false);
                wave = new CosmeticStamp { Go = wgo, Sr = wgo.AddComponent<SpriteRenderer>() };
            }
            wave.Sr.sprite = _art.GetSoftRingSprite();
            wave.Age = 0f;
            wave.Life = 0.28f;
            wave.Scale = 0.55f;
            wave.Grow = 3.2f;
            wave.Tint = new Color(1f, 0.92f, 0.56f, 0.72f);
            wave.Sr.color = wave.Tint;
            wave.Sr.sortingOrder = 9280;
            wave.Go.transform.position = pos;
            wave.Go.transform.localScale = Vector3.one * wave.Scale;
            _activeStamps.Add(wave);
        }

        private void SpawnRescueArcFx(Vector3 pos)
        {
            if (_fxRoot == null) return;
            Sprite lo = _art.GetRescueLowerSprite();
            Sprite hi = _art.GetRescueUpperSprite();
            if (lo == null || hi == null) return;

            RescueArcFx r;
            if (_rescuePool.Count > 0)
            {
                r = _rescuePool.Pop();
                r.Root.SetActive(true);
            }
            else
            {
                var root = new GameObject("RescueArcFx");
                root.transform.SetParent(_fxRoot, false);

                var upGo = new GameObject("Upper");
                upGo.transform.SetParent(root.transform, false);
                upGo.transform.localPosition = new Vector3(0f, 0.65f, 0f);
                upGo.transform.localScale = Vector3.one * 1.35f;
                var upSr = upGo.AddComponent<SpriteRenderer>();
                upSr.sortingOrder = 9400;

                var loGo = new GameObject("Lower");
                loGo.transform.SetParent(root.transform, false);
                loGo.transform.localPosition = new Vector3(0f, -0.05f, 0f);
                loGo.transform.localScale = Vector3.one * 1.28f;
                var loSr = loGo.AddComponent<SpriteRenderer>();
                loSr.sortingOrder = 9400;

                r = new RescueArcFx { Root = root, Upper = upSr, Lower = loSr };
            }
            r.Root.transform.position = pos;
            r.Root.transform.localScale = Vector3.one * 0.95f;
            r.Upper.sprite = hi;
            r.Lower.sprite = lo;
            r.Upper.color = Color.white;
            r.Lower.color = Color.white;
            r.Age = 0f;
            r.Duration = 0.42f;
            _activeRescues.Add(r);
        }

        private void SpawnShatterSparks(Vector3 pos, Color color, int count)
        {
            if (_fxRoot == null) return;
            Sprite glow = _art.GetSoftGlowSprite();
            for (int i = 0; i < count; i++)
            {
                SparkParticle sp;
                if (_sparkPool.Count > 0)
                {
                    sp = _sparkPool.Pop();
                    sp.Go.SetActive(true);
                }
                else
                {
                    var go = new GameObject("Spark");
                    go.transform.SetParent(_fxRoot, false);
                    var sr = go.AddComponent<SpriteRenderer>();
                    sr.sortingOrder = 9350;
                    sp = new SparkParticle { Go = go, Sr = sr };
                }
                float s = UnityEngine.Random.Range(0.22f, 0.42f);
                sp.Go.transform.position = pos;
                sp.Go.transform.localScale = Vector3.one * s;
                sp.Sr.sprite = glow;
                sp.Sr.color = color;
                float ang = UnityEngine.Random.Range(0f, Mathf.PI * 2f);
                float spd = UnityEngine.Random.Range(1.4f, 3.6f);
                sp.Vel = new Vector3(Mathf.Cos(ang) * spd, Mathf.Sin(ang) * spd + 1.2f, 0f);
                sp.Age = 0f;
                sp.Life = UnityEngine.Random.Range(0.24f, 0.42f);
                sp.StartScale = s;
                sp.BaseColor = color;
                _activeSparks.Add(sp);
            }
        }

        private bool IsUnderCanopy(GridCell cell)
        {
            for (int i = 0; i < _canopies.Count; i++)
            {
                CanopyEntry ce = _canopies[i];
                if (ce.Renderer != null && cell.Row >= ce.AnchorRow && cell.Row < ce.AnchorRow + ce.FootH &&
                    cell.Col >= ce.AnchorCol && cell.Col < ce.AnchorCol + ce.FootW)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// Leaves one cosmetic decal on the floor under a player standing at playerPos. Its art is
        /// ArtCache/daoist/skins/&lt;footprint|phantom|entrance&gt;_&lt;itemId&gt;.png; an item without art yet shows a
        /// soft placeholder in a colour picked from its ID, so every sellable item can be told apart before its art lands.
        /// </summary>
        private void SpawnCosmeticStamp(CosmeticKind kind, ushort itemId, Vector3 playerPos)
        {
            if (_fxRoot == null) return;
            CosmeticStamp stamp;
            if (_stampPool.Count > 0)
            {
                stamp = _stampPool.Pop();
                stamp.Go.SetActive(true);
            }
            else
            {
                var go = new GameObject("CosmeticStamp");
                go.transform.SetParent(_fxRoot, false);
                stamp = new CosmeticStamp { Go = go, Sr = go.AddComponent<SpriteRenderer>() };
            }

            long key = SpriteKindCosmetic | ((long)kind << 16) | itemId;
            if (!_spriteCache.TryGetValue(key, out Sprite art))
            {
                art = _art.GetCosmeticSprite(CosmeticArtNames[(int)kind], itemId);
                _spriteCache[key] = art; // null is cached too: no art yet
            }
            stamp.Sr.sprite = art != null ? art : kind == CosmeticKind.Entrance ? _art.GetSoftRingSprite() : _art.GetSoftGlowSprite();
            Color tint = art != null ? Color.white : Color.HSVToRGB(itemId * 0.618034f % 1f, 0.55f, 1f);

            float feetY, alpha;
            switch (kind)
            {
                case CosmeticKind.Footprint: feetY = -0.22f; stamp.Scale = 0.30f; stamp.Grow = 1f; alpha = 0.55f; stamp.Life = 0.70f; break;
                case CosmeticKind.Phantom: feetY = -0.06f; stamp.Scale = 0.80f; stamp.Grow = 1.25f; alpha = 0.34f; stamp.Life = 0.32f; break;
                default: feetY = -0.22f; stamp.Scale = 0.70f; stamp.Grow = 3.2f; alpha = 0.90f; stamp.Life = 1.20f; break; // entrance ring
            }
            stamp.Age = 0f;
            stamp.Tint = new Color(tint.r, tint.g, tint.b, alpha);
            stamp.Sr.color = stamp.Tint;
            stamp.Sr.sortingOrder = FloorCosmeticOrder + (int)kind;
            stamp.Go.transform.position = playerPos + new Vector3(0f, feetY, 0f);
            stamp.Go.transform.localScale = Vector3.one * stamp.Scale;
            _activeStamps.Add(stamp);
        }

        private void StepTransientEffects(float dt)
        {
            for (int i = _activeStamps.Count - 1; i >= 0; i--)
            {
                var stamp = _activeStamps[i];
                stamp.Age += dt;
                if (stamp.Age >= stamp.Life)
                {
                    stamp.Go.SetActive(false);
                    _stampPool.Push(stamp);
                    _activeStamps.RemoveAt(i);
                    continue;
                }
                float t = stamp.Age / stamp.Life;
                stamp.Go.transform.localScale = Vector3.one * (stamp.Scale * Mathf.Lerp(1f, stamp.Grow, t));
                stamp.Sr.color = new Color(stamp.Tint.r, stamp.Tint.g, stamp.Tint.b, stamp.Tint.a * (1f - t));
            }

            for (int i = _activeBursts.Count - 1; i >= 0; i--)
            {
                var b = _activeBursts[i];
                b.Age += dt;
                if (b.Age >= b.Duration)
                {
                    b.Go.SetActive(false);
                    _burstPool.Push(b);
                    _activeBursts.RemoveAt(i);
                    continue;
                }
                float t = b.Age / b.Duration;
                int fIdx = Mathf.Clamp(Mathf.FloorToInt(t * 8f), 0, 7);
                b.Sr.sprite = CachedBurstSprite(fIdx);
                b.Sr.color = new Color(1f, 1f, 1f, 1f - t * 0.45f);
            }

            for (int i = _activeRescues.Count - 1; i >= 0; i--)
            {
                var r = _activeRescues[i];
                r.Age += dt;
                if (r.Age >= r.Duration)
                {
                    r.Root.SetActive(false);
                    _rescuePool.Push(r);
                    _activeRescues.RemoveAt(i);
                    continue;
                }
                float t = r.Age / r.Duration;
                float a = Mathf.Clamp01(2f * (1f - t));
                r.Upper.color = new Color(1f, 1f, 1f, a);
                r.Lower.color = new Color(1f, 1f, 1f, a);
                r.Root.transform.localScale = Vector3.one * (0.95f + 0.25f * t);
            }

            for (int i = _activeSparks.Count - 1; i >= 0; i--)
            {
                var p = _activeSparks[i];
                p.Age += dt;
                if (p.Age >= p.Life)
                {
                    p.Go.SetActive(false);
                    _sparkPool.Push(p);
                    _activeSparks.RemoveAt(i);
                    continue;
                }
                float t = p.Age / p.Life;
                p.Vel.y -= 5.5f * dt;
                p.Go.transform.position += p.Vel * dt;
                p.Go.transform.localScale = Vector3.one * (p.StartScale * (1f - t * 0.7f));
                p.Sr.color = new Color(p.BaseColor.r, p.BaseColor.g, p.BaseColor.b, 1f - t);
            }

            if (_ambientMotes.Count > 0 && _width > 0 && _height > 0)
            {
                float bw = _width * TileSize;
                float bh = _height * TileSize;
                float now = Time.time;
                for (int i = 0; i < _ambientMotes.Count; i++)
                {
                    var m = _ambientMotes[i];
                    if (m.Tf == null) continue;
                    Vector3 p = m.Tf.position;
                    p.x += (m.SpeedX + Mathf.Sin(now * m.SwayFreq + m.Phase) * m.SwayAmp) * dt;
                    p.y += m.SpeedY * dt;
                    if (p.x > bw + 0.5f) p.x -= bw + 1.0f;
                    else if (p.x < -0.5f) p.x += bw + 1.0f;
                    if (p.y < -bh - 0.5f) p.y += bh + 1.0f;
                    else if (p.y > 0.5f) p.y -= bh + 1.0f;
                    m.Tf.position = p;
                    m.Tf.Rotate(0f, 0f, m.RotSpeed * dt);
                    float pulse = 0.65f + 0.35f * Mathf.Sin(now * 2.1f + m.Phase);
                    m.Sr.color = new Color(m.BaseColor.r, m.BaseColor.g, m.BaseColor.b, m.BaseColor.a * pulse);
                }
            }
        }

        private void SyncBasePillar(ref BasePillarVisual pillar, int row, int col, Color color, int hp)
        {
            if (pillar == null)
            {
                var root = new GameObject($"BasePillar_{row}_{col}");
                root.transform.SetParent(_dynamicRoot, false);

                var ringGo = new GameObject("Ring");
                ringGo.transform.SetParent(root.transform, false);
                ringGo.transform.localPosition = new Vector3(0f, -0.22f, 0f);
                ringGo.transform.localScale = new Vector3(1.15f, 0.65f, 1f);
                var ringSr = ringGo.AddComponent<SpriteRenderer>();
                ringSr.sprite = _art.GetSoftRingSprite();
                ringSr.color = color;

                var bodyGo = new GameObject("Body");
                bodyGo.transform.SetParent(root.transform, false);
                bodyGo.transform.localScale = Vector3.one * 1.15f;
                var bodySr = bodyGo.AddComponent<SpriteRenderer>();
                bodySr.sprite = _art.GetMapElementSprite(3008, color);
                bodySr.color = Color.Lerp(Color.white, color, 0.35f);

                Sprite sq = _art.GetWhiteSquareSprite();
                var hpGo = new GameObject("HpFill");
                hpGo.transform.SetParent(root.transform, false);
                hpGo.transform.localPosition = new Vector3(0f, 0.92f, 0f);
                hpGo.transform.localScale = new Vector3(0.92f, 0.10f, 1f);
                var hpSr = hpGo.AddComponent<SpriteRenderer>();
                hpSr.sprite = sq;
                hpSr.color = color;
                hpSr.sortingOrder = 9505;

                pillar = new BasePillarVisual { Root = root, Body = bodySr, Ring = ringSr, HpFill = hpGo.transform };
            }
            pillar.Root.SetActive(hp > 0);
            pillar.Root.transform.position = CellCenterWorld(row, col);
            int ord = (row + 1) * 40 * 10 + 2;
            pillar.Ring.sortingOrder = ord - 1;
            pillar.Body.sortingOrder = ord;
            float ratio = Mathf.Clamp01(hp / 1000f);
            pillar.HpFill.localScale = new Vector3(0.92f * ratio, 0.10f, 1f);
        }

        private void EnsureBombPool(int needed)
        {
            while (_pooledBombs.Count < needed)
            {
                var root = new GameObject($"Bomb_{_pooledBombs.Count}");
                root.transform.SetParent(_dynamicRoot, false);

                var shGo = new GameObject("Shadow");
                shGo.transform.SetParent(root.transform, false);
                shGo.transform.localPosition = new Vector3(0f, -0.26f, 0f);
                shGo.transform.localScale = new Vector3(0.84f, 0.62f, 1f);
                var shSr = shGo.AddComponent<SpriteRenderer>();
                shSr.sprite = _art.GetSoftShadowSprite();

                var glowGo = new GameObject("Glow");
                glowGo.transform.SetParent(root.transform, false);
                glowGo.transform.localScale = Vector3.one * 1.25f;
                var glowSr = glowGo.AddComponent<SpriteRenderer>();
                glowSr.sprite = _art.GetSoftGlowSprite();

                var bodyGo = new GameObject("Body");
                bodyGo.transform.SetParent(root.transform, false);
                var bodySr = bodyGo.AddComponent<SpriteRenderer>();
                bodySr.sprite = _art.GetAnimatedBubbleSprite(0, 0);

                _pooledBombs.Add(new BombVisual { Root = root, Body = bodySr, Shadow = shSr, Glow = glowSr });
            }
        }

        private void EnsureFlamePool(int needed)
        {
            while (_pooledFlames.Count < needed)
            {
                var root = new GameObject($"Flame_{_pooledFlames.Count}");
                root.transform.SetParent(_dynamicRoot, false);

                var glowGo = new GameObject("Glow");
                glowGo.transform.SetParent(root.transform, false);
                glowGo.transform.localScale = Vector3.one * 1.38f;
                var glowSr = glowGo.AddComponent<SpriteRenderer>();
                glowSr.sprite = _art.GetSoftGlowSprite();

                var bodyGo = new GameObject("Body");
                bodyGo.transform.SetParent(root.transform, false);
                var bodySr = bodyGo.AddComponent<SpriteRenderer>();
                bodySr.sprite = _art.GetAnimatedFlameSprite(0);

                _pooledFlames.Add(new FlameVisual { Root = root, Body = bodySr, Glow = glowSr });
            }
        }

        private void EnsurePickupPool(int needed)
        {
            while (_pooledPickups.Count < needed)
            {
                var root = new GameObject($"Pickup_{_pooledPickups.Count}");
                root.transform.SetParent(_dynamicRoot, false);

                var shGo = new GameObject("Shadow");
                shGo.transform.SetParent(root.transform, false);
                shGo.transform.localPosition = new Vector3(0f, -0.24f, 0f);
                shGo.transform.localScale = new Vector3(0.66f, 0.50f, 1f);
                var shSr = shGo.AddComponent<SpriteRenderer>();
                shSr.sprite = _art.GetSoftShadowSprite();

                var auraGo = new GameObject("Aura");
                auraGo.transform.SetParent(root.transform, false);
                auraGo.transform.localScale = Vector3.one * 1.05f;
                var auraSr = auraGo.AddComponent<SpriteRenderer>();
                auraSr.sprite = _art.GetSoftGlowSprite();

                var bodyGo = new GameObject("Body");
                bodyGo.transform.SetParent(root.transform, false);
                bodyGo.transform.localScale = Vector3.one * 0.88f;
                var bodySr = bodyGo.AddComponent<SpriteRenderer>();

                _pooledPickups.Add(new PickupVisual { Root = root, Body = bodySr, Shadow = shSr, Aura = auraSr });
            }
        }

        private void EnsureFieldObjPool(List<FieldObjVisual> pool, int needed)
        {
            while (pool.Count < needed)
            {
                var root = new GameObject($"FieldObj_{pool.Count}");
                root.transform.SetParent(_dynamicRoot, false);

                var ringGo = new GameObject("Ring");
                ringGo.transform.SetParent(root.transform, false);
                ringGo.transform.localScale = new Vector3(0.85f, 0.56f, 1f);
                var ringSr = ringGo.AddComponent<SpriteRenderer>();
                ringSr.sprite = _art.GetSoftRingSprite();

                var bodyGo = new GameObject("Body");
                bodyGo.transform.SetParent(root.transform, false);
                bodyGo.transform.localScale = Vector3.one * 0.72f;
                var bodySr = bodyGo.AddComponent<SpriteRenderer>();

                pool.Add(new FieldObjVisual { Root = root, Body = bodySr, Ring = ringSr });
            }
        }

        private void EnsureProjectilePool(int needed)
        {
            while (_pooledProjectiles.Count < needed)
            {
                var go = new GameObject($"Proj_{_pooledProjectiles.Count}");
                go.transform.SetParent(_dynamicRoot, false);
                go.transform.localScale = Vector3.one * 0.68f;
                var sr = go.AddComponent<SpriteRenderer>();
                _pooledProjectiles.Add(sr);
            }
        }

        public void ClearArena()
        {
            if (_arenaRoot != null)
            {
                Destroy(_arenaRoot.gameObject);
                _arenaRoot = null;
                _dynamicRoot = null;
                _fxRoot = null;
            }
            _actorVisuals.Clear();
            _bossVisuals.Clear();
            _pooledBombs.Clear();
            _pooledFlames.Clear();
            _pooledPickups.Clear();
            _pooledFieldObjects.Clear();
            _pooledFlyingPickups.Clear();
            _pooledProjectiles.Clear();
            _canopies.Clear();
            _activeBursts.Clear();
            _activeRescues.Clear();
            _activeSparks.Clear();
            _burstPool.Clear();
            _rescuePool.Clear();
            _sparkPool.Clear();
            _activeStamps.Clear();
            _stampPool.Clear();
            _ambientMotes.Clear();
            _bombSpawnTimes.Clear();
            _prevFlameCells.Clear();
            _currFlameCells.Clear();
            _bunOrbs.Clear();
            _adventureDoorwayPortal = null;
            _portalOuterRing = null;
            _portalInnerRing = null;
            _bird = null;
            _localPetVisual = null;
            _localPetSr = null;
            _localPetVisualTypeId = 0;
            _basePillar1 = null;
            _basePillar2 = null;
            _cellSceneObjects = null;
            _lastCellStates = null;
            _lastCellElementIds = null;
            _lastSimElapsedMs = uint.MaxValue;
        }

        private static Vector3 CellCenterWorld(int row, int col) =>
            new Vector3((col + 0.5f) * TileSize, -(row + 0.5f) * TileSize, 0f);

        private static Vector3 PixelToWorld(float px, float py) =>
            new Vector3(px * PxToWorld, -py * PxToWorld, 0f);

        private static string DirectionSuffix(BattleDirection dir)
        {
            switch (dir)
            {
                case BattleDirection.Up: return "N";
                case BattleDirection.Left: return "W";
                case BattleDirection.Right: return "E";
                default: return "S";
            }
        }

        private static Color TeamColor(byte teamId)
        {
            switch (teamId)
            {
                case 1: return new Color(0.95f, 0.30f, 0.28f);
                case 2: return new Color(0.24f, 0.56f, 0.98f);
                case 3: return new Color(0.25f, 0.82f, 0.42f);
                case 4: return new Color(0.96f, 0.78f, 0.20f);
                default: return new Color(0.75f, 0.45f, 0.95f);
            }
        }

        private static Color PickupColor(uint sceneId)
        {
            switch (sceneId)
            {
                case 1: case 6: return new Color(0.25f, 0.78f, 1.0f);
                case 2: case 7: return new Color(1.0f, 0.48f, 0.20f);
                case 3: case 8: case 47: return new Color(0.35f, 0.95f, 0.52f);
                default: return new Color(0.98f, 0.84f, 0.28f);
            }
        }
    }
}
