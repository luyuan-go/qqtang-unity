using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Qqtang.UnityClient
{
    public struct MapElementMeta
    {
        public int WorldW;
        public int WorldH;
        public int OffsetX;
        public int OffsetY;
        public int FootW;
        public int FootH;
    }

    /// <summary>One stretchable interface part of ui/v3 and how it is stretched (ui/v3/slices.txt).</summary>
    public struct UiSkin
    {
        public Sprite Sprite;
        /// <summary>The picture is as high as the control (pills, plaques) or as wide (the upright rail); only the middle stretches.</summary>
        public bool FitHeight, FitWidth;
        /// <summary>For panels: picture pixels per interface unit, which sets how big the corners look.</summary>
        public float PixelsPerUnit;
    }

    /// <summary>
    /// Three-tier runtime texture/sprite loader (ZERO images stored in Git):
    ///   1. StreamingAssets/ArtCache/daoist/<key>.png   (Daoist-chibi replacement art, 9-slice UI skins, animations, FX)
    ///   2. StreamingAssets/ArtCache/original/<key>.png (Decoded original QQTang fallback)
    ///   3. Procedural runtime Texture2D fallback       (Always playable on a fresh clone)
    /// </summary>
    public sealed class ArtAssetResolver
    {
        private readonly string _cacheRoot;
        private readonly Dictionary<string, Texture2D> _textures = new Dictionary<string, Texture2D>();
        private readonly Dictionary<string, Sprite> _sprites = new Dictionary<string, Sprite>();
        private readonly Dictionary<string, Sprite> _slicedSprites = new Dictionary<string, Sprite>();
        private readonly Dictionary<string, string> _resolvedSources = new Dictionary<string, string>();
        private readonly Dictionary<int, MapElementMeta> _mapElemMeta = new Dictionary<int, MapElementMeta>();
        private readonly Dictionary<string, int> _motionFrameCounts = new Dictionary<string, int>();
        private readonly HashSet<string> _missingAssets = new HashSet<string>();
        private readonly Dictionary<string, bool> _daoistSkinExists = new Dictionary<string, bool>();
        private readonly List<int> _creatureIds = new List<int>();
        private readonly Dictionary<string, (Vector4 border, char fit, float pixelsPerUnit)> _uiSlices = new Dictionary<string, (Vector4, char, float)>();

        private Sprite _softShadowSprite;
        private Sprite _softRingSprite;
        private Sprite _softGlowSprite;
        private Sprite _softPetalSprite;
        private Sprite _whiteSquareSprite;
        private readonly Dictionary<string, Sprite[]> _groundSlabs = new Dictionary<string, Sprite[]>();
        private readonly Dictionary<int, Sprite[]> _mapElemVariants = new Dictionary<int, Sprite[]>();

        public ArtAssetResolver(string cacheRoot = null)
        {
            _cacheRoot = string.IsNullOrEmpty(cacheRoot)
                ? Path.Combine(Application.streamingAssetsPath, "ArtCache")
                : cacheRoot;
            LoadMetadataFiles();
            LoadUiSlices();
        }

        private void LoadMetadataFiles()
        {
            try
            {
                string metaPath = Path.Combine(_cacheRoot, "map_elem_meta.txt");
                if (File.Exists(metaPath))
                {
                    foreach (string raw in File.ReadAllLines(metaPath))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == '#') continue;
                        string[] parts = line.Split(',');
                        if (parts.Length >= 7 &&
                            int.TryParse(parts[0], out int eid) &&
                            int.TryParse(parts[1], out int w) &&
                            int.TryParse(parts[2], out int h) &&
                            int.TryParse(parts[3], out int ox) &&
                            int.TryParse(parts[4], out int oy) &&
                            int.TryParse(parts[5], out int fw) &&
                            int.TryParse(parts[6], out int fh))
                        {
                            _mapElemMeta[eid] = new MapElementMeta
                            {
                                WorldW = w,
                                WorldH = h,
                                OffsetX = ox,
                                OffsetY = oy,
                                FootW = Math.Max(1, fw),
                                FootH = Math.Max(1, fh)
                            };
                        }
                    }
                }
            }
            catch { }

            try
            {
                string motionPath = Path.Combine(_cacheRoot, "motion_meta.txt");
                if (File.Exists(motionPath))
                {
                    foreach (string raw in File.ReadAllLines(motionPath))
                    {
                        string line = raw.Trim();
                        if (line.Length == 0 || line[0] == '#') continue;
                        string[] parts = line.Split(',');
                        if (parts.Length >= 2 && int.TryParse(parts[1], out int val))
                        {
                            if (parts[0] == "creature")
                                _creatureIds.Add(val);
                            else
                                _motionFrameCounts[parts[0]] = val;
                        }
                    }
                }
            }
            catch { }
        }

        /// <summary>slices.txt: name,h|w|f,left,bottom,right,top,pixels per unit. Written next to the pictures by the script that cuts them.</summary>
        private void LoadUiSlices()
        {
            string path = Path.Combine(_cacheRoot, "daoist", "ui", "v3", "slices.txt");
            if (!File.Exists(path)) return;
            var number = System.Globalization.CultureInfo.InvariantCulture;
            foreach (string raw in File.ReadAllLines(path))
            {
                string[] p = raw.Trim().Split(',');
                if (p.Length < 7 || p[0].StartsWith("#")) continue;
                if (float.TryParse(p[2], System.Globalization.NumberStyles.Float, number, out float l) &&
                    float.TryParse(p[3], System.Globalization.NumberStyles.Float, number, out float b) &&
                    float.TryParse(p[4], System.Globalization.NumberStyles.Float, number, out float r) &&
                    float.TryParse(p[5], System.Globalization.NumberStyles.Float, number, out float t) &&
                    float.TryParse(p[6], System.Globalization.NumberStyles.Float, number, out float ppu))
                    _uiSlices[p[0]] = (new Vector4(l, b, r, t), p[1].Length > 0 ? p[1][0] : 'f', Mathf.Max(0.1f, ppu));
            }
        }

        public bool TryGetUiSkin(string name, out UiSkin skin)
        {
            skin = default;
            if (!_uiSlices.TryGetValue(name, out var cut)) return false;
            Sprite sprite = GetSlicedUiSprite("ui/v3/" + name, cut.border);
            if (sprite == null) return false;
            skin = new UiSkin { Sprite = sprite, FitHeight = cut.fit == 'h', FitWidth = cut.fit == 'w', PixelsPerUnit = cut.pixelsPerUnit };
            return true;
        }

        public bool TryGetMapElementMeta(int elementId, out MapElementMeta meta) =>
            _mapElemMeta.TryGetValue(elementId, out meta);

        public string GetResolvedSource(string key) =>
            _resolvedSources.TryGetValue(key, out var src) ? src : "procedural";

        public (int daoist, int original, int procedural) GetLoadedSourceStats()
        {
            int d = 0, o = 0, p = 0;
            foreach (var v in _resolvedSources.Values)
            {
                if (v == "daoist") d++;
                else if (v == "original") o++;
                else p++;
            }
            return (d, o, p);
        }

        // --- UI Skins, 9-Slice Sprites & Painted Icons ---

        public Sprite GetLogoSprite() => GetOptionalUiSprite("ui/logo");
        public Sprite GetUiIconSprite(string key) => GetOptionalUiSprite(key);
        public Sprite GetLoginBgSprite() => GetOptionalUiSprite("ui/login_bg_spring");
        public Sprite GetBattleArenaBgSprite() => GetOptionalUiSprite("ui/battle_arena_bg_spring");
        public Sprite GetLobbyBgSprite() => GetOptionalUiSprite("ui/v3/bg_lobby") ?? GetOptionalUiSprite("ui/lobby_room_bg_spring");
        public Sprite GetRoomBgSprite() => GetOptionalUiSprite("ui/v3/bg_room") ?? GetOptionalUiSprite("ui/lobby_room_bg_spring");
        public Sprite GetLobbyRoomBgSprite() => GetLobbyBgSprite();
        public Sprite GetResultBannerSprite(string kind) => GetOptionalUiSprite($"ui/v3/result_{kind}"); // win | draw | lose
        public Sprite GetResultCrestSprite(string kind) =>
            GetResultBannerSprite(kind == "victory" ? "win" : (kind == "defeat" ? "lose" : kind))
            ?? GetOptionalUiSprite($"ui/{kind}");
        public Sprite GetSpringWindowFrameSprite() => GetOptionalUiSprite("ui/window_frame_spring");
        public Sprite GetHudBarSpringSprite() => GetSlicedUiSprite("ui/hud_bar_spring", new Vector4(42f, 14f, 42f, 14f));
        public Sprite GetPrimarySpringButtonSprite() => GetSlicedUiSprite("ui/primary_btn_spring", new Vector4(26f, 18f, 26f, 18f));
        public Sprite GetSeatCardSpringSprite() => GetSlicedUiSprite("ui/seat_card_spring", new Vector4(108f, 108f, 108f, 108f));

        /// <summary>A painted scene for each family of maps (town, water, snow ...).</summary>
        public Sprite GetMapFamilySprite(string family) =>
            string.IsNullOrEmpty(family) ? null : GetOptionalUiSprite("ui/v3/family/" + family.ToLowerInvariant());

        /// <summary>The head of a hero, already cut round.</summary>
        public Sprite GetRoleAvatarSprite(byte roleId) => GetOptionalUiSprite($"portraits/avatar_{roleId}") ?? GetOptionalUiSprite("portraits/avatar_1");

        /// <summary>The whole figure for the lobby and the result screen, else the bust.</summary>
        public Sprite GetRoleFigureSprite(byte roleId) => GetOptionalUiSprite($"portraits/figure_{roleId}") ?? GetRolePortraitSprite(roleId, Color.white);

        public Sprite GetSlicedUiSprite(string key, Vector4 borderPx)
        {
            string cacheKey = $"{key}#{borderPx.x:0}_{borderPx.y:0}_{borderPx.z:0}_{borderPx.w:0}";
            if (_slicedSprites.TryGetValue(cacheKey, out var cached)) return cached;

            Texture2D tex = LoadOptionalDaoistTexture(key);
            if (tex == null) return null;

            Vector4 clamped = new Vector4(
                Mathf.Min(borderPx.x, tex.width * 0.45f),
                Mathf.Min(borderPx.y, tex.height * 0.45f),
                Mathf.Min(borderPx.z, tex.width * 0.45f),
                Mathf.Min(borderPx.w, tex.height * 0.45f));

            Sprite sp = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                new Vector2(0.5f, 0.5f),
                100f,
                0,
                SpriteMeshType.FullRect,
                clamped);
            _slicedSprites[cacheKey] = sp;
            return sp;
        }

        private Texture2D LoadOptionalDaoistTexture(string key)
        {
            if (_textures.TryGetValue(key, out var existing))
                return _resolvedSources.TryGetValue(key, out var src) && src != "procedural" ? existing : null;

            string daoistPath = Path.Combine(_cacheRoot, "daoist", key.Replace('/', Path.DirectorySeparatorChar) + ".png");
            if (!TryLoadPng(daoistPath, out var tex)) return null;
            _textures[key] = tex;
            _resolvedSources[key] = "daoist";
            return tex;
        }

        private Sprite GetOptionalUiSprite(string key)
        {
            if (_sprites.TryGetValue(key, out var cached)) return cached;
            Texture2D tex = LoadOptionalDaoistTexture(key);
            if (tex == null) return null;
            Sprite sp = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
            _sprites[key] = sp;
            return sp;
        }

        // --- Portraits, Characters, 4-Dir Run Animations, Trapped, Transformations, Creatures ---

        public Sprite GetRolePortraitSprite(byte roleId, Color fallbackTint)
        {
            string key = $"portraits/role_{roleId}";
            if (HasCachedAsset(key))
                return GetCenteredSprite(key, fallbackTint, circleMask: false);
            return GetCharacterSprite(roleId, "S", fallbackTint);
        }

        public Sprite GetCharacterSprite(byte roleId, string dirSuffix, Color teamTint)
        {
            string directKey = $"characters/roleid_{roleId}_{dirSuffix}";
            if (HasCachedAsset(directKey))
                return GetPivotedSprite(directKey, teamTint, new Vector2(0.5f, 0.09375f), circleMask: true);
            int slot = Math.Abs((roleId - 1) % 4);
            string key = $"characters/role_{slot}_{dirSuffix}";
            // Exact sole anchor: y=464 on 512x512 -> pivotY = 48/512 = 0.09375
            return GetPivotedSprite(key, teamTint, new Vector2(0.5f, 0.09375f), circleMask: true);
        }

        public int GetCharacterRunFrameCount(byte roleId, string dirSuffix)
        {
            string directClip = $"roleid_{roleId}_{dirSuffix}";
            if (_motionFrameCounts.TryGetValue(directClip, out int directCount) && directCount > 0)
                return directCount;
            int slot = Math.Abs((roleId - 1) % 4);
            string clipKey = $"role_{slot}_{dirSuffix}";
            return _motionFrameCounts.TryGetValue(clipKey, out int count) ? count : 0;
        }

        public Sprite GetCharacterRunSprite(byte roleId, string dirSuffix, int frameIndex, Color teamTint)
        {
            string directClip = $"roleid_{roleId}_{dirSuffix}";
            if (_motionFrameCounts.TryGetValue(directClip, out int directCount) && directCount > 0)
            {
                int idx = Math.Abs(frameIndex) % directCount;
                string directKey = $"characters/run_id_{roleId}_{dirSuffix}_{idx}";
                if (HasCachedAsset(directKey))
                    return GetPivotedSprite(directKey, teamTint, new Vector2(0.5f, 0.09375f), circleMask: true);
            }
            int slot = Math.Abs((roleId - 1) % 4);
            string clipKey = $"role_{slot}_{dirSuffix}";
            if (_motionFrameCounts.TryGetValue(clipKey, out int count) && count > 0)
            {
                int idx = Math.Abs(frameIndex) % count;
                string key = $"characters/run_{slot}_{dirSuffix}_{idx}";
                if (HasCachedAsset(key))
                    return GetPivotedSprite(key, teamTint, new Vector2(0.5f, 0.09375f), circleMask: true);
            }
            return GetCharacterSprite(roleId, dirSuffix, teamTint);
        }

        public Sprite GetTrappedCharacterSprite(byte roleId, Color fallbackTint)
        {
            string directKey = $"characters/trapped_id_{roleId}";
            if (HasCachedAsset(directKey))
                return GetPivotedSprite(directKey, fallbackTint, new Vector2(0.5f, 0.14f), circleMask: true);
            int slot = Math.Abs((roleId - 1) % 4);
            string key = $"characters/trapped_{slot}";
            if (HasCachedAsset(key))
                return GetPivotedSprite(key, fallbackTint, new Vector2(0.5f, 0.14f), circleMask: true);
            return GetCharacterSprite(roleId, "S", fallbackTint);
        }

        // --- Zero-P2W Pure-Cosmetic Chinese Classics & Mythology Hero Skins (25 heroes, 512px HD) ---

        private const string LocalMythSkinPrefKey = "qqt_local_myth_skin";
        private string _localHeroSkinSlug;
        private bool _localHeroSkinLoaded;

        public string LocalHeroSkinSlug
        {
            get
            {
                if (!_localHeroSkinLoaded)
                {
                    _localHeroSkinLoaded = true;
                    _localHeroSkinSlug = PlayerPrefs.GetString(LocalMythSkinPrefKey, string.Empty) ?? string.Empty;
                }
                return _localHeroSkinSlug;
            }
            set
            {
                _localHeroSkinLoaded = true;
                _localHeroSkinSlug = value ?? string.Empty;
                PlayerPrefs.SetString(LocalMythSkinPrefKey, _localHeroSkinSlug);
                PlayerPrefs.Save();
            }
        }

        public Sprite GetMythPortraitSprite(string slug, Color fallbackTint) =>
            !string.IsNullOrEmpty(slug) && HasCachedAsset($"portraits/myth_{slug}")
                ? GetCenteredSprite($"portraits/myth_{slug}", fallbackTint, circleMask: false)
                : null;

        public Sprite GetMythAvatarSprite(string slug) =>
            !string.IsNullOrEmpty(slug) ? GetOptionalUiSprite($"portraits/myth_avatar_{slug}") : null;

        public Sprite GetMythFigureSprite(string slug) =>
            !string.IsNullOrEmpty(slug) ? GetOptionalUiSprite($"portraits/myth_figure_{slug}") : null;

        public Sprite GetMythCharacterSprite(string slug, string dirSuffix, Color teamTint)
        {
            if (string.IsNullOrEmpty(slug)) return null;
            string key = $"characters/myth_{slug}_{dirSuffix}";
            return HasCachedAsset(key) ? GetPivotedSprite(key, teamTint, new Vector2(0.5f, 0.09375f), circleMask: true) : null;
        }

        public int GetMythRunFrameCount(string slug, string dirSuffix)
        {
            if (string.IsNullOrEmpty(slug)) return 0;
            return _motionFrameCounts.TryGetValue($"myth_{slug}_{dirSuffix}", out int count) ? count : 0;
        }

        public Sprite GetMythRunSprite(string slug, string dirSuffix, int frameIndex, Color teamTint)
        {
            int count = GetMythRunFrameCount(slug, dirSuffix);
            if (count > 0)
            {
                int idx = Math.Abs(frameIndex) % count;
                string key = $"characters/myth_run_{slug}_{dirSuffix}_{idx}";
                if (HasCachedAsset(key))
                    return GetPivotedSprite(key, teamTint, new Vector2(0.5f, 0.09375f), circleMask: true);
            }
            return GetMythCharacterSprite(slug, dirSuffix, teamTint);
        }

        public Sprite GetMythTrappedSprite(string slug, Color fallbackTint)
        {
            if (string.IsNullOrEmpty(slug)) return null;
            string key = $"characters/myth_trapped_{slug}";
            return HasCachedAsset(key) ? GetPivotedSprite(key, fallbackTint, new Vector2(0.5f, 0.14f), circleMask: true) : null;
        }

        public Sprite GetTransformationSprite(ushort avatarRoleId, Color fallbackTint)
        {
            string key = $"transforms/avatar_{avatarRoleId}";
            if (HasCachedAsset(key))
                return GetPivotedSprite(key, fallbackTint, new Vector2(0.5f, 0.12f), circleMask: true);
            return null;
        }

        public Sprite GetCreatureSprite(ushort bossId, byte roleId)
        {
            if (_creatureIds.Count > 0)
            {
                int cid = _creatureIds[Math.Abs(bossId * 7 + roleId * 3) % _creatureIds.Count];
                string key = $"creatures/boss_{cid}";
                if (HasCachedAsset(key))
                    return GetPivotedSprite(key, new Color(0.92f, 0.28f, 0.24f), new Vector2(0.5f, 0.12f), circleMask: true);
            }
            return GetCharacterSprite(roleId, "S", new Color(0.92f, 0.28f, 0.24f));
        }

        // --- Animated Effects (Bubbles, Flames, Shield, Cloudburst, Rescue Arcs) ---

        public Sprite GetAnimatedBubbleSprite(uint bubbleStyleId, int frameIndex)
        {
            int frame = Math.Abs(frameIndex) % 3;
            string frameKey = $"effects/bubble_f{frame}";
            if (bubbleStyleId > 0 && HasCachedAsset(frameKey) && IsSameSizeDaoistSkin($"skins/bubble_{bubbleStyleId}_f{frame}", frameKey))
                return GetCenteredSprite($"skins/bubble_{bubbleStyleId}_f{frame}", new Color(0.18f, 0.68f, 1f), circleMask: true);
            if (HasCachedAsset(frameKey))
                return GetCenteredSprite(frameKey, new Color(0.18f, 0.68f, 1f), circleMask: true);
            return GetCenteredSprite("effects/bubble", new Color(0.18f, 0.68f, 1f), circleMask: true);
        }

        /// <summary>
        /// True when a skin frame exists as Daoist art (skins never fall back to the original client's art) and has
        /// exactly the standard frame's pixel size. Sprites are scaled by their longest side, so equal size means
        /// equal footprint on the board: a skin can change how a bubble or its explosion looks, never how big it reads.
        /// </summary>
        private bool IsSameSizeDaoistSkin(string skinKey, string standardKey)
        {
            if (!_daoistSkinExists.TryGetValue(skinKey, out bool usable))
            {
                usable = File.Exists(Path.Combine(_cacheRoot, "daoist", skinKey.Replace('/', Path.DirectorySeparatorChar) + ".png"));
                if (usable)
                {
                    Texture2D skin = GetTexture(skinKey, Color.clear), standard = GetTexture(standardKey, Color.clear);
                    usable = skin.width == standard.width && skin.height == standard.height;
                    if (!usable)
                        Debug.LogWarning($"Skin {skinKey} is {skin.width}x{skin.height}, default frame is {standard.width}x{standard.height}: showing the default art.");
                }
                _daoistSkinExists[skinKey] = usable;
            }
            return usable;
        }

        /// <summary>
        /// Art of a cosmetic that has no default to match (kind is its equipment slot: "phantom", "footprint",
        /// "entrance", "background" or "namecard"): ArtCache/daoist/skins/&lt;kind&gt;_&lt;itemId&gt;.png, or null when
        /// that item has no art yet. The battle view then draws a tinted placeholder, the waiting room its plain look.
        /// </summary>
        public Sprite GetCosmeticSprite(string kind, ushort itemId)
        {
            string key = $"skins/{kind}_{itemId}";
            if (!_daoistSkinExists.TryGetValue(key, out bool present))
            {
                present = File.Exists(Path.Combine(_cacheRoot, "daoist", "skins", $"{kind}_{itemId}.png"));
                _daoistSkinExists[key] = present;
            }
            return present ? GetCenteredSprite(key, Color.white) : null;
        }

        /// <summary>
        /// How an item really looks in the game, for shelves and lists; its inventory icon when it has no art of ours.
        /// The icons of the original client show other things: 1189 is an ice-blue bubble there, a red lantern here.
        /// </summary>
        /// <param name="slot">The item's equipment slot, or null when it has none.</param>
        public Sprite GetItemLookSprite(string slot, ushort itemId)
        {
            Sprite art = slot == null ? null
                : slot != "bubble" ? GetCosmeticSprite(slot, itemId)
                : HasCachedAsset($"skins/bubble_{itemId}_f0") ? GetBubbleSprite(itemId) : null;
            return art != null ? art : GetItemIconSprite(itemId);
        }

        /// <summary>Whether a bubble skin brings its own explosion.</summary>
        public bool HasOwnFlame(ushort bubbleItemId) => HasCachedAsset($"skins/flame_{bubbleItemId}_f0");

        /// <summary>The explosion of a bubble skin: skins/flame_&lt;skinId&gt;_f0..f8 when the skin brings its own, else the default flame.</summary>
        public Sprite GetAnimatedFlameSprite(uint bubbleStyleId, int frameIndex)
        {
            int frame = Math.Abs(frameIndex) % 9;
            if (bubbleStyleId > 0 && HasCachedAsset($"effects/flame_f{frame}") && IsSameSizeDaoistSkin($"skins/flame_{bubbleStyleId}_f{frame}", $"effects/flame_f{frame}"))
                return GetCenteredSprite($"skins/flame_{bubbleStyleId}_f{frame}", new Color(1f, 0.65f, 0.18f), circleMask: true);
            return GetAnimatedFlameSprite(frameIndex);
        }

        public Sprite GetAnimatedFlameSprite(int frameIndex)
        {
            string frameKey = $"effects/flame_f{Math.Abs(frameIndex) % 9}";
            if (HasCachedAsset(frameKey))
                return GetCenteredSprite(frameKey, new Color(1f, 0.65f, 0.18f), circleMask: true);
            string legacyKey = $"effects/flame_f{Math.Abs(frameIndex) % 4}";
            if (HasCachedAsset(legacyKey))
                return GetCenteredSprite(legacyKey, new Color(1f, 0.65f, 0.18f), circleMask: true);
            return GetCenteredSprite("effects/flame", new Color(1f, 0.65f, 0.18f), circleMask: true);
        }

        public Sprite GetAnimatedShieldSprite(int frameIndex)
        {
            string frameKey = $"effects/shield_f{Math.Abs(frameIndex) % 8}";
            if (HasCachedAsset(frameKey))
                return GetCenteredSprite(frameKey, new Color(0.45f, 0.92f, 0.78f, 0.75f), circleMask: true);
            if (HasCachedAsset("effects/shield"))
                return GetCenteredSprite("effects/shield", new Color(0.45f, 0.92f, 0.78f, 0.75f), circleMask: true);
            return GetSoftRingSprite();
        }

        public Sprite GetAnimatedBurstSprite(int frameIndex)
        {
            int idx = Mathf.Clamp(frameIndex, 0, 7);
            string frameKey = $"effects/burst_f{idx}";
            if (HasCachedAsset(frameKey))
                return GetCenteredSprite(frameKey, new Color(1f, 0.82f, 0.35f), circleMask: true);
            return GetAnimatedFlameSprite(frameIndex);
        }

        public Sprite GetRescueLowerSprite() => GetOptionalUiSprite("effects/rescue_lower");
        public Sprite GetRescueUpperSprite() => GetOptionalUiSprite("effects/rescue_upper");

        /// <summary>One of the four wing-beat frames of the crane that brings air drops, or null without art.</summary>
        public Sprite GetAirDropBirdSprite(int frameIndex)
        {
            string key = $"effects/airdrop_bird_f{frameIndex}";
            return HasCachedAsset(key) ? GetCenteredSprite(key, Color.white) : null;
        }

        // --- Maps, Items, Pickups, Pets, ChatBg ---

        public Sprite GetMapElementSprite(int elementId, Color fallbackColor)
        {
            if (elementId <= 0)
                return GetCenteredSprite($"procedural/cell_{fallbackColor}", fallbackColor, circleMask: false);
            return GetCenteredSprite($"maps/elem_{elementId}", fallbackColor, circleMask: false);
        }

        public Sprite GetMapThumbSprite(ushort mapId)
        {
            string key = $"maps/thumb_{mapId}";
            if (!HasCachedAsset(key)) return null;
            return GetCenteredSprite(key, new Color(0.22f, 0.30f, 0.36f), circleMask: false);
        }

        public Sprite GetItemIconSprite(ushort itemId)
        {
            Color fallback = Color.HSVToRGB((itemId * 0.137f) % 1f, 0.45f, 0.78f);
            return GetCenteredSprite($"items/item_{itemId}", fallback, circleMask: false);
        }

        public Sprite GetPickupSprite(uint sceneId, Color fallbackColor)
        {
            string key = $"pickups/scene_{sceneId}";
            if (HasCachedAsset(key))
                return GetCenteredSprite(key, fallbackColor, circleMask: true);
            // Friendly mappings for battle actions / special props
            if (sceneId == 41 && HasCachedAsset("pickups/scene_21"))
                return GetCenteredSprite("pickups/scene_21", fallbackColor, circleMask: true);
            if (sceneId == 42 && HasCachedAsset("pickups/scene_23"))
                return GetCenteredSprite("pickups/scene_23", fallbackColor, circleMask: true);
            if (sceneId == 43 && HasCachedAsset("pickups/scene_25"))
                return GetCenteredSprite("pickups/scene_25", fallbackColor, circleMask: true);
            if ((sceneId == 44 || sceneId == 46) && HasCachedAsset("pickups/scene_27"))
                return GetCenteredSprite("pickups/scene_27", fallbackColor, circleMask: true);
            if (sceneId == 64 && HasCachedAsset("pickups/scene_28"))
                return GetCenteredSprite("pickups/scene_28", fallbackColor, circleMask: true);
            return GetCenteredSprite(key, fallbackColor, circleMask: true);
        }

        public Sprite GetBubbleSprite(uint bubbleStyleId) => GetAnimatedBubbleSprite(bubbleStyleId, 0);

        public Sprite GetPetSprite(uint petTypeId)
        {
            if (petTypeId > 0)
            {
                string petKey = $"pets/pet_{petTypeId}";
                if (HasCachedAsset(petKey))
                    return GetCenteredSprite(petKey, new Color(0.45f, 0.95f, 0.82f), circleMask: true);
            }
            return GetCenteredSprite("pets/pet_100", new Color(0.45f, 0.95f, 0.82f), circleMask: true);
        }

        public Sprite GetChatBgSprite(uint bgId)
        {
            string key = $"chatbg/chat_{bgId}";
            if (!HasCachedAsset(key)) return null;
            return GetCenteredSprite(key, new Color(0.14f, 0.22f, 0.28f), circleMask: false);
        }

        // --- Soft Procedural Helper Sprites (Shadows, Rings, Glows, Bars — ZERO 3D Primitives) ---

        public Sprite GetSoftShadowSprite()
        {
            if (_softShadowSprite != null) return _softShadowSprite;
            const int w = 64, h = 32;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var px = new Color[w * h];
            for (int y = 0; y < h; y++)
            {
                float ny = (y - (h - 1) * 0.5f) / ((h - 1) * 0.5f);
                for (int x = 0; x < w; x++)
                {
                    float nx = (x - (w - 1) * 0.5f) / ((w - 1) * 0.5f);
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * 0.42f;
                    px[y * w + x] = new Color(0.05f, 0.09f, 0.08f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            _softShadowSprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), 64f);
            return _softShadowSprite;
        }

        public Sprite GetSoftRingSprite()
        {
            if (_softRingSprite != null) return _softRingSprite;
            const int s = 64;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color[s * s];
            float half = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - half) / half;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float ring = Mathf.Exp(-Mathf.Pow((d - 0.78f) / 0.13f, 2f));
                    float fill = d < 0.78f ? 0.16f * (1f - d / 0.78f) : 0f;
                    px[y * s + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(ring * 0.92f + fill));
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            _softRingSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 64f);
            return _softRingSprite;
        }

        public Sprite GetSoftGlowSprite()
        {
            if (_softGlowSprite != null) return _softGlowSprite;
            const int s = 64;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color[s * s];
            float half = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
            {
                float ny = (y - half) / half;
                for (int x = 0; x < s; x++)
                {
                    float nx = (x - half) / half;
                    float d = Mathf.Sqrt(nx * nx + ny * ny);
                    float a = Mathf.Clamp01(1f - d);
                    a = a * a * a;
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            _softGlowSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 64f);
            return _softGlowSprite;
        }

        public Sprite GetSoftPetalSprite()
        {
            if (_softPetalSprite != null) return _softPetalSprite;
            const int s = 24;
            var tex = new Texture2D(s, s, TextureFormat.RGBA32, false);
            var px = new Color[s * s];
            float half = (s - 1) * 0.5f;
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float dx = (x - half) / (half * 0.72f);
                    float dy = (y - half) / half;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a = Mathf.SmoothStep(0f, 1f, a);
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            }
            tex.SetPixels(px);
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            _softPetalSprite = Sprite.Create(tex, new Rect(0, 0, s, s), new Vector2(0.5f, 0.5f), 24f);
            return _softPetalSprite;
        }

        /// <summary>
        /// Returns one sub-tile from a seamless NxN hand-painted ground slab (e.g. maps/ground_slab_china.png)
        /// so large courtyards read as continuous sunlit masonry instead of a repeated 1x1 stamp grid.
        /// Uses a single shared Texture2D (WebGL/MiniGame memory friendly).
        /// </summary>
        public Sprite GetGroundSlabSubSprite(string slabKey, int row, int col, int gridSize = 4)
        {
            if (gridSize <= 1) return null;
            string cacheKey = $"{slabKey}#{gridSize}";
            if (!_groundSlabs.TryGetValue(cacheKey, out Sprite[] tiles))
            {
                Texture2D tex = LoadOptionalDaoistTexture($"maps/{slabKey}");
                if (tex == null)
                {
                    _groundSlabs[cacheKey] = null;
                    return null;
                }
                // Wrap Repeat + small UV inset prevents bilinear seam bleeding between sub-tiles
                tex.wrapMode = TextureWrapMode.Repeat;
                tiles = new Sprite[gridSize * gridSize];
                float cellW = tex.width / (float)gridSize;
                float cellH = tex.height / (float)gridSize;
                for (int r = 0; r < gridSize; r++)
                {
                    for (int c = 0; c < gridSize; c++)
                    {
                        // Unity texture Y=0 is bottom; map row 0 to top of slab
                        float ry = (gridSize - 1 - r) * cellH;
                        float rx = c * cellW;
                        tiles[r * gridSize + c] = Sprite.Create(
                            tex,
                            new Rect(rx, ry, cellW, cellH),
                            new Vector2(0.5f, 0.5f),
                            Mathf.Max(cellW, cellH),
                            0,
                            SpriteMeshType.FullRect);
                    }
                }
                _groundSlabs[cacheKey] = tiles;
            }
            if (tiles == null) return null;
            int rr = ((row % gridSize) + gridSize) % gridSize;
            int cc = ((col % gridSize) + gridSize) % gridSize;
            return tiles[rr * gridSize + cc];
        }

        public Sprite GetWhiteSquareSprite()
        {
            if (_whiteSquareSprite != null) return _whiteSquareSprite;
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = Color.white;
            tex.SetPixels(px);
            tex.Apply();
            tex.filterMode = FilterMode.Point;
            _whiteSquareSprite = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4f);
            return _whiteSquareSprite;
        }

        // --- Core Cache Resolution ---

        public bool HasCachedAsset(string key)
        {
            if (_textures.ContainsKey(key)) return true;
            if (_missingAssets.Contains(key)) return false;
            string rel = key.Replace('/', Path.DirectorySeparatorChar) + ".png";
            bool exists = File.Exists(Path.Combine(_cacheRoot, "daoist", rel)) ||
                          File.Exists(Path.Combine(_cacheRoot, "original", rel));
            if (!exists) _missingAssets.Add(key);
            return exists;
        }

        public Texture2D GetTexture(string key, Color fallbackColor, bool circleMask = false)
        {
            if (_textures.TryGetValue(key, out var cached)) return cached;

            if (!_missingAssets.Contains(key))
            {
                string daoistPath = Path.Combine(_cacheRoot, "daoist", key.Replace('/', Path.DirectorySeparatorChar) + ".png");
                if (TryLoadPng(daoistPath, out var tex))
                {
                    _textures[key] = tex;
                    _resolvedSources[key] = "daoist";
                    return tex;
                }

                string origPath = Path.Combine(_cacheRoot, "original", key.Replace('/', Path.DirectorySeparatorChar) + ".png");
                if (TryLoadPng(origPath, out tex))
                {
                    _textures[key] = tex;
                    _resolvedSources[key] = "original";
                    return tex;
                }
                _missingAssets.Add(key);
            }

            var procTex = CreateProceduralTexture(fallbackColor, circleMask);
            _textures[key] = procTex;
            _resolvedSources[key] = "procedural";
            return procTex;
        }

        public Sprite GetSprite(string key, Color fallbackColor, bool circleMask = false) =>
            GetCenteredSprite(key, fallbackColor, circleMask);

        public Sprite GetCenteredSprite(string key, Color fallbackColor, bool circleMask = false) =>
            GetPivotedSprite(key, fallbackColor, new Vector2(0.5f, 0.5f), circleMask);

        public Sprite GetPivotedSprite(string key, Color fallbackColor, Vector2 pivot, bool circleMask = false)
        {
            string skey = $"{key}@{pivot.x:F2},{pivot.y:F3}";
            if (_sprites.TryGetValue(skey, out var cached)) return cached;
            Texture2D tex = GetTexture(key, fallbackColor, circleMask);
            Sprite sp = Sprite.Create(
                tex,
                new Rect(0, 0, tex.width, tex.height),
                pivot,
                Mathf.Max(1f, Mathf.Max(tex.width, tex.height)));
            _sprites[skey] = sp;
            return sp;
        }

        public Sprite GetMapElementVariantSprite(int elementId, int row, int col, Color fallbackColor)
        {
            if (elementId <= 0) return GetMapElementSprite(elementId, fallbackColor);
            if (!_mapElemVariants.TryGetValue(elementId, out Sprite[] variants))
            {
                var list = new List<Sprite>(5) { GetMapElementSprite(elementId, fallbackColor) };
                for (int v = 1; v <= 4; v++)
                {
                    string vkey = $"maps/elem_{elementId}_v{v}";
                    if (HasCachedAsset(vkey))
                        list.Add(GetCenteredSprite(vkey, fallbackColor));
                }
                variants = list.Count > 1 ? list.ToArray() : null;
                _mapElemVariants[elementId] = variants;
            }
            if (variants == null) return GetMapElementSprite(elementId, fallbackColor);
            // Deterministic pure-visual hash (never affects collision/gameplay) so repeated tiles look hand-placed
            int idx;
            if (variants.Length == 2)
            {
                idx = col >= 7 ? 1 : 0;
            }
            else
            {
                uint h = (uint)((row * 73856093) ^ (col * 19349663) ^ (elementId * 83492791));
                h ^= h >> 16;
                h *= 0x45d9f3bu;
                h ^= h >> 16;
                idx = (int)(h % (uint)variants.Length);
            }
            return variants[idx];
        }

        public Texture2D GetMapElementTexture(int elementId, Color fallbackColor)
        {
            if (elementId <= 0) return GetTexture($"procedural/cell_{fallbackColor}", fallbackColor);
            return GetTexture($"maps/elem_{elementId}", fallbackColor);
        }

        private static bool TryLoadPng(string path, out Texture2D texture)
        {
            texture = null;
            if (!File.Exists(path)) return false;
            try
            {
                byte[] bytes = File.ReadAllBytes(path);
                // Generate full mipmap chain + Trilinear filtering so 512-1024px HD art downscales razor-sharp
                // without shimmering or jagged stair-stepping on Steam 1080p/2K/4K and Retina/WebGL displays.
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true);
                if (!tex.LoadImage(bytes))
                {
                    UnityEngine.Object.Destroy(tex);
                    return false;
                }
                tex.filterMode = FilterMode.Trilinear;
                tex.mipMapBias = -0.35f;
#if UNITY_WEBGL
                tex.anisoLevel = 2;
#else
                tex.anisoLevel = 4;
#endif
                tex.wrapMode = TextureWrapMode.Clamp;
                texture = tex;
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static Texture2D CreateProceduralTexture(Color baseColor, bool circleMask)
        {
            const int size = 32;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = (size - 1) * 0.5f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    if (circleMask)
                    {
                        float dx = (x - half) / half;
                        float dy = (y - half) / half;
                        float dist = Mathf.Sqrt(dx * dx + dy * dy);
                        if (dist > 0.95f)
                        {
                            pixels[y * size + x] = Color.clear;
                        }
                        else
                        {
                            float shade = Mathf.Lerp(1.15f, 0.72f, dist);
                            pixels[y * size + x] = new Color(
                                Mathf.Clamp01(baseColor.r * shade),
                                Mathf.Clamp01(baseColor.g * shade),
                                Mathf.Clamp01(baseColor.b * shade),
                                baseColor.a);
                        }
                    }
                    else
                    {
                        bool border = x <= 1 || y <= 1 || x >= size - 2 || y >= size - 2;
                        pixels[y * size + x] = border ? baseColor * 0.78f : baseColor;
                        pixels[y * size + x].a = baseColor.a;
                    }
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            tex.filterMode = FilterMode.Bilinear;
            return tex;
        }
    }
}
