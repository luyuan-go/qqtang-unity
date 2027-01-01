using System;
using System.Collections.Generic;
using System.Text;
using Qqtang.Core.Battle;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Stage C 1:1 Commercial Battle HUD matching `preview-02-battle-gameplay-1080p.png`:
    ///   - Top bar (`ui/v6/hud_top_bar`): 4 circular hero portrait badges + 3 team orb pips, ornate gold timer plaque (`02:45`),
    ///     warm ivory-gold map scroll plaque (`中国城01 · 经典竞技`), and round jade Menu button (with right safe margin for mini-game capsule)
    ///   - Bottom bar (`ui/v6/hud_bottom_bar`): 4 cream-gold stat pills (泡泡 / 威力 / 速度 / 击倒·救援),
    ///     6 beveled ivory-gold square item slots (`1..6` with HD icons & `×N` counts), and embossed `绝技 F` + `放泡 空格` buttons
    ///   - 1920x1080 native koi-pond courtyard backdrop (`BattleBackdropSync`), Esc Pause Menu, Hidden Treasure Room, and Settlement overlay
    /// </summary>
    public sealed class BattleHudAndSettlementView
    {
        private struct TopPlayerBadge
        {
            public GameObject Root;
            public Image Avatar;
            public Image Frame;
            public Image[] Pips;
            public ushort LastPid;
            public byte LastRoleId;
            public byte LastTeamId;
            public string LastSkin;
        }

        private struct BottomItemSlot
        {
            public Image Icon;
            public Text CountText;
            public CanvasGroup Group;
            public int LastCount;
            public bool LastAlt;
        }

        private readonly UiContext _ctx;
        public readonly RectTransform HudRoot;
        public readonly BattleTouchControlsView TouchControls;
        public readonly RectTransform PauseModal;
        public readonly RectTransform SettlementRoot;
        public readonly RectTransform TreasureModal;

        private readonly Text _timerText;
        private readonly Text _pingText;
        private readonly Text _mapAndArtText;
        private readonly Text _modeObjectiveText;
        private readonly TopPlayerBadge[] _playerBadges = new TopPlayerBadge[4];

        private readonly Text _pillBubbleText;
        private readonly Text _pillPowerText;
        private readonly Text _pillSpeedText;
        private readonly Text _pillScoreText;
        private readonly BottomItemSlot[] _itemSlots = new BottomItemSlot[6];
        private readonly Sprite _spDartIcon;
        private readonly Sprite _spAxeIcon;

        private readonly Text _readyBannerText;
        private readonly Text _bossTalkBanner;
        private readonly Button _nextStageBtn;

        // Zero-GC dirty-tracking state for UpdateHud
        private readonly StringBuilder _hudSb = new StringBuilder(256);
        private uint _lastTotalSec = uint.MaxValue;
        private ushort _lastMapId = ushort.MaxValue;
        private uint _lastNativeRule = uint.MaxValue;
        private bool _lastOfflineFlag;
        private int _lastReadyPhase = int.MinValue;
        private bool _lastAdvCleared;
        private string _lastBossSpeech;
        private long _lastParticipantsHash = long.MinValue;
        private long _lastLocalStatsHash = long.MinValue;
        private long _lastHotbarHash = long.MinValue;
        private int _lastPingKey = int.MinValue;

        // In-battle mini chat
        private readonly RectTransform _miniChatFeed;
        private readonly RectTransform _miniChatInputRow;
        private readonly InputField _miniChatInput;
        private int _lastMiniChatRevision = -1;

        // Hidden Treasure Room overlay
        private readonly Text _treasureTitle;
        private readonly RectTransform _treasureContent;

        // Settlement modal (1:1 same-source preview-06, ui/v6/settle_*)
        private readonly Text _settleTitle;
        private readonly Text _settlePillText;
        private readonly Text _settleHeroName;
        private readonly Image _settleFigure;
        private readonly Text _settleCoinText;
        private readonly Text _settleAgainLabel;
        private readonly Text _settleReturnLabel;
        private readonly RectTransform _settleRows;
        private bool _settleOffline;
        private readonly Dictionary<ushort, byte> _lastRoleByPid = new Dictionary<ushort, byte>();
        private readonly RectTransform _pauseCard;
        private readonly RectTransform _pauseReportBox;
        private readonly HashSet<ushort> _reportedPids = new HashSet<ushort>();

        // 1920x1080 -> 1280x720 root canvas exact ratio (2/3)
        private const float S = 2f / 3f;

        public bool IsPauseOpen => PauseModal.gameObject.activeSelf;
        public bool IsChatInputFocused => _miniChatInputRow.gameObject.activeSelf && _miniChatInput != null && _miniChatInput.isFocused;

        public BattleHudAndSettlementView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            var art = ctx.Art;

            HudRoot = UiFactory.CreateEmpty(parent, "BattleHud");
            UiFactory.Stretch(HudRoot);

            Sprite arenaBg = art?.GetBattleArenaBgSprite();
            if (arenaBg != null)
            {
                var bgSync = HudRoot.gameObject.AddComponent<BattleBackdropSync>();
                bgSync.Initialize(arenaBg);
            }

            var hudSafe = UiFactory.CreateEmpty(HudRoot, "HudSafeArea");
            UiFactory.Stretch(hudSafe);
            hudSafe.gameObject.AddComponent<SafeAreaFitter>();

            // =========================================================================
            // 1. COMMERCIAL TOP HUD BAR (matching preview-02-battle-gameplay-1080p.png)
            // =========================================================================
            var topBarGo = new GameObject("TopHudBar", typeof(RectTransform), typeof(Image));
            topBarGo.transform.SetParent(hudSafe, false);
            var topBar = topBarGo.GetComponent<RectTransform>();
            topBar.anchorMin = new Vector2(0f, 1f);
            topBar.anchorMax = new Vector2(1f, 1f);
            topBar.pivot = new Vector2(0.5f, 1f);
            topBar.sizeDelta = new Vector2(0f, 74f * S);
            var topImg = topBarGo.GetComponent<Image>();
            topImg.sprite = art.GetUiIconSprite("ui/v6/hud_top_bar");
            topImg.color = topImg.sprite != null ? Color.white : UiFactory.BgHudDark;

            // 4 circular hero status badges: P1 & P2 on left, P3 & P4 on right
            _playerBadges[0] = CreateTopPlayerBadge(topBar, "PBadge_0", 90f, 4f);
            _playerBadges[1] = CreateTopPlayerBadge(topBar, "PBadge_1", 326f, 4f);
            _playerBadges[2] = CreateTopPlayerBadge(topBar, "PBadge_2", 1310f, 4f);
            _playerBadges[3] = CreateTopPlayerBadge(topBar, "PBadge_3", 1506f, 4f);

            // Center ornate golden countdown plaque [558, 0, 274, 70]
            var timerGo = new GameObject("TimerPlaque", typeof(RectTransform), typeof(Image));
            timerGo.transform.SetParent(topBar, false);
            Place1080(timerGo.GetComponent<RectTransform>(), 558f, 1f, 274f, 70f);
            var timerImg = timerGo.GetComponent<Image>();
            timerImg.sprite = art.GetUiIconSprite("ui/v6/hud_timer_plaque");
            timerImg.color = timerImg.sprite != null ? Color.white : UiFactory.BgHudDark;

            _timerText = UiFactory.CreateText(timerGo.transform, "04:00", 23, new Color(1.00f, 0.96f, 0.80f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _timerText.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(_timerText.gameObject, new Color(0f, 0f, 0f, 0.85f));
            UiFactory.Stretch(_timerText.rectTransform, 14f, 0f, 14f, 2f);

            // Warm ivory-gold map scroll plaque [865, 7, 400, 56]
            var mapGo = new GameObject("MapPlaque", typeof(RectTransform), typeof(Image));
            mapGo.transform.SetParent(topBar, false);
            Place1080(mapGo.GetComponent<RectTransform>(), 865f, 9f, 400f, 56f);
            var mapImg = mapGo.GetComponent<Image>();
            mapImg.sprite = art.GetUiIconSprite("ui/v6/hud_map_plaque");
            mapImg.color = mapImg.sprite != null ? Color.white : UiFactory.BgSlateCard;

            _mapAndArtText = UiFactory.CreateText(mapGo.transform, "中国城01 · 经典竞技", 15, new Color(0.10f, 0.22f, 0.16f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _mapAndArtText.font = UiFactory.TitleFont;
            UiFactory.Stretch(_mapAndArtText.rectTransform, 16f, 0f, 16f, 0f);

            // Round jade Menu button [1693, 11, 56, 54] (leaves right 170px clear for mini-game capsule!)
            var menuGo = new GameObject("MenuDiscBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            menuGo.transform.SetParent(topBar, false);
            Place1080(menuGo.GetComponent<RectTransform>(), 1693f, 10f, 56f, 54f);
            var menuImg = menuGo.GetComponent<Image>();
            menuImg.sprite = art.GetUiIconSprite("ui/v6/hud_menu_disc");
            menuImg.color = menuImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            menuGo.GetComponent<Button>().onClick.AddListener(TogglePause);
            var menuTxt = UiFactory.CreateText(menuGo.transform, "菜单", 11, new Color(1.00f, 0.96f, 0.84f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(menuTxt.gameObject, new Color(0f, 0f, 0f, 0.7f));
            UiFactory.Stretch(menuTxt.rectTransform, 2f, 0f, 2f, 0f);

            // Subtle ping readout & mode objective banner right below top bar
            _pingText = UiFactory.CreateText(topBar, "", 10, new Color(0.74f, 0.94f, 0.82f, 0.92f), TextAnchor.MiddleRight, FontStyle.Bold);
            Place1080(_pingText.rectTransform, 1756f, 18f, 140f, 38f);

            _modeObjectiveText = UiFactory.CreateText(hudSafe, "", 13, new Color(1.00f, 0.94f, 0.72f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(_modeObjectiveText.gameObject, new Color(0f, 0f, 0f, 0.88f));
            _modeObjectiveText.rectTransform.anchorMin = _modeObjectiveText.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _modeObjectiveText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _modeObjectiveText.rectTransform.anchoredPosition = new Vector2(0f, -52f);
            _modeObjectiveText.rectTransform.sizeDelta = new Vector2(640f, 22f);
            _modeObjectiveText.gameObject.SetActive(false);

            // Center Ready/Go banner & Boss Speech banner
            _readyBannerText = UiFactory.CreateText(hudSafe, "", 48, UiFactory.GoldOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            _readyBannerText.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(_readyBannerText.gameObject, new Color(0.05f, 0.14f, 0.12f, 0.92f));
            _readyBannerText.rectTransform.anchorMin = _readyBannerText.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            _readyBannerText.rectTransform.sizeDelta = new Vector2(460f, 80f);

            _bossTalkBanner = UiFactory.CreateText(hudSafe, "", 16, UiFactory.GoldOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(_bossTalkBanner.gameObject, new Color(0f, 0f, 0f, 0.85f));
            _bossTalkBanner.rectTransform.anchorMin = _bossTalkBanner.rectTransform.anchorMax = new Vector2(0.5f, 1f);
            _bossTalkBanner.rectTransform.anchoredPosition = new Vector2(0f, -74f);
            _bossTalkBanner.rectTransform.sizeDelta = new Vector2(620f, 28f);
            _bossTalkBanner.gameObject.SetActive(false);

            _nextStageBtn = UiFactory.CreateButton(hudSafe, "进入下一关 (探险传送门)", () => _ctx.App.RequestAdventureNextMap(), UiFactory.AccentVermilion, fontSize: 15, width: 220f, height: 40f);
            var nsRt = _nextStageBtn.GetComponent<RectTransform>();
            nsRt.anchorMin = nsRt.anchorMax = new Vector2(0.5f, 1f);
            nsRt.anchoredPosition = new Vector2(0f, -108f);
            _nextStageBtn.gameObject.SetActive(false);

            // =========================================================================
            // 2. COMMERCIAL BOTTOM HUD BAR (matching preview-02-battle-gameplay-1080p.png)
            // =========================================================================
            var botBarGo = new GameObject("BottomHudBar", typeof(RectTransform), typeof(Image));
            botBarGo.transform.SetParent(hudSafe, false);
            var botBar = botBarGo.GetComponent<RectTransform>();
            botBar.anchorMin = new Vector2(0f, 0f);
            botBar.anchorMax = new Vector2(1f, 0f);
            botBar.pivot = new Vector2(0.5f, 0f);
            botBar.sizeDelta = new Vector2(0f, 73f * S);
            var botImg = botBarGo.GetComponent<Image>();
            botImg.sprite = art.GetUiIconSprite("ui/v6/hud_bottom_bar");
            botImg.color = botImg.sprite != null ? Color.white : UiFactory.BgHudDark;

            Sprite spStatPill = art.GetUiIconSprite("ui/v6/hud_stat_pill");
            _pillBubbleText = CreateBottomStatPill(botBar, spStatPill, art.GetUiIconSprite("ui/v6/icons/bubble") ?? art.GetUiIconSprite("ui/v3/icons/bubble"), "泡泡 1/6", 54f, 10f, 198f, 54f);
            _pillPowerText = CreateBottomStatPill(botBar, spStatPill, art.GetUiIconSprite("ui/v6/icons/flame") ?? art.GetUiIconSprite("ui/v3/icons/flame"), "威力 2", 264f, 10f, 174f, 54f);
            _pillSpeedText = CreateBottomStatPill(botBar, spStatPill, art.GetUiIconSprite("ui/v6/icons/speed") ?? art.GetUiIconSprite("ui/v3/icons/speed"), "速度 4", 450f, 10f, 174f, 54f);
            _pillScoreText = CreateBottomStatPill(botBar, spStatPill, null, "击倒 0 · 救援 0", 636f, 10f, 252f, 54f);

            // 6 beveled ivory-gold square item slots (`1..6`, start x=936, step=92)
            Sprite spSlot = art.GetUiIconSprite("ui/v6/hud_item_slot");
            _spDartIcon = art.GetUiIconSprite("ui/v6/icons/dart") ?? art.GetPickupSprite(44, Color.white);
            _spAxeIcon = art.GetPickupSprite(46, Color.white) ?? _spDartIcon;

            (string key, Sprite icon, Action act)[] slotDefs =
            {
                ("1", art.GetUiIconSprite("ui/v6/icons/needle") ?? art.GetPickupSprite(63, Color.white), () => _ctx.App.TriggerBattleWorldItem(63)),
                ("2", art.GetUiIconSprite("ui/v6/icons/trap")   ?? art.GetPickupSprite(41, Color.white), () => _ctx.App.TriggerBattleWorldItem(41)),
                ("3", art.GetUiIconSprite("ui/v6/icons/banana") ?? art.GetPickupSprite(42, Color.white), () => _ctx.App.TriggerBattleWorldItem(42)),
                ("4", art.GetUiIconSprite("ui/v6/icons/glue")   ?? art.GetPickupSprite(43, Color.white), () => _ctx.App.TriggerBattleWorldItem(43)),
                ("5", _spDartIcon,                                                                        () => _ctx.App.TriggerBattleProjectileItem()),
                ("6", art.GetUiIconSprite("ui/v6/icons/remote") ?? art.GetPickupSprite(64, Color.white), () => _ctx.App.TriggerBattleWorldItem(64)),
            };
            for (int i = 0; i < 6; i++)
            {
                _itemSlots[i] = CreateBottomItemSlot(botBar, spSlot, slotDefs[i].key, slotDefs[i].icon, 932f + i * 92f, 6f, 62f, 62f, slotDefs[i].act);
            }

            // Right embossed action buttons: "绝技 F" [1515, 9, 159, 55] & "放泡 空格" [1686, 9, 177, 55]
            TouchControls = new BattleTouchControlsView(HudRoot, ctx);

            CreateBottomActionBtn(botBar, "SkillBtn", art.GetUiIconSprite("ui/v6/hud_btn_skill"), UiFactory.AccentVermilion,
                "绝技 F", 1515f, 9f, 159f, 55f, () => _ctx.App.TriggerBattleModeSkill());
            CreateBottomActionBtn(botBar, "BombBtn", art.GetUiIconSprite("ui/v6/hud_btn_bomb"), UiFactory.AccentCeladon,
                "表情 E", 1686f, 9f, 177f, 55f, () => _ctx.App.TriggerBattleEmotion(1));

            // In-battle Mini Chat (bottom-left above bottom bar)
            var miniChatBox = UiFactory.CreateEmpty(hudSafe, "BattleMiniChat");
            miniChatBox.anchorMin = miniChatBox.anchorMax = miniChatBox.pivot = new Vector2(0f, 0f);
            miniChatBox.anchoredPosition = new Vector2(14f, 54f);
            miniChatBox.sizeDelta = new Vector2(360f, 146f);
            UiFactory.AddVLayout(miniChatBox.gameObject, 4f, 0, 0);

            _miniChatFeed = UiFactory.CreatePanel(miniChatBox, "Feed", new Color(0.05f, 0.11f, 0.10f, 0.64f));
            UiFactory.SetLayout(_miniChatFeed.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.AddVLayout(_miniChatFeed.gameObject, 2f, 8, 4);

            _miniChatInputRow = UiFactory.CreatePanel(miniChatBox, "InputRow", UiFactory.BgSlateCard, UiFactory.BorderGold);
            UiFactory.SetLayout(_miniChatInputRow.gameObject, flexW: 1f, prefH: 36f);
            UiFactory.AddHLayout(_miniChatInputRow.gameObject, 6f, 6, 3);
            _miniChatInput = UiFactory.CreateInputField(_miniChatInputRow, "按 Enter 发送局内聊天...", "", height: 28f);
            UiFactory.CreateButton(_miniChatInputRow, "发", SendMiniChat, UiFactory.AccentCeladon, fontSize: 12, width: 46f, height: 28f);
            _miniChatInputRow.gameObject.SetActive(false);

            // --- ESC PAUSE MODAL ---
            PauseModal = UiFactory.CreatePanel(parent, "BattlePauseModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(PauseModal);
            _pauseCard = UiFactory.CreateWindowFrame(PauseModal, "PauseCard");
            _pauseCard.anchorMin = _pauseCard.anchorMax = _pauseCard.pivot = new Vector2(0.5f, 0.5f);
            _pauseCard.sizeDelta = new Vector2(360f, 270f);
            UiFactory.AddVLayout(_pauseCard.gameObject, 12f, 30, 24);
            UiFactory.CreateTitlePlaque(_pauseCard, "对 局 菜 单", 18, 40f);
            UiFactory.CreateButton(_pauseCard, "继续对局", () => PauseModal.gameObject.SetActive(false), UiFactory.AccentCeladon, fontSize: 15, height: 42f);
            UiFactory.CreateButton(_pauseCard, "切换移动端触控摇杆", () => _ctx.App.ToggleTouchControlsPreview(), UiFactory.AccentMuted, fontSize: 13, height: 36f);
            _pauseReportBox = UiFactory.CreateEmpty(_pauseCard, "PauseReportBox");
            UiFactory.AddVLayout(_pauseReportBox.gameObject, 6f, 0, 0);
            _pauseReportBox.gameObject.SetActive(false);
            UiFactory.CreateButton(_pauseCard, "放弃本局并返回", () =>
            {
                PauseModal.gameObject.SetActive(false);
                _ctx.App.RequestLeaveRoom();
            }, UiFactory.AccentDanger, fontSize: 14, height: 42f);
            PauseModal.gameObject.SetActive(false);

            // --- SETTLEMENT MODAL (1:1 preview-06: 1680x944 shell at native pixels on 1080p) ---
            SettlementRoot = UiFactory.CreatePanel(parent, "SettlementOverlay", new Color(0.03f, 0.07f, 0.07f, 0.85f));
            UiFactory.Stretch(SettlementRoot);
            var sShell = MakeImage(SettlementRoot, "SettleShell", art.GetUiIconSprite("ui/v6/settle_shell_empty"), UiFactory.BgSlateCard);
            sShell.anchorMin = sShell.anchorMax = sShell.pivot = new Vector2(0.5f, 0.5f);
            sShell.sizeDelta = new Vector2(1680f * S, 944f * S);

            _settleTitle = UiFactory.CreateText(sShell, "大 获 全 胜", 50, new Color(1.00f, 0.86f, 0.42f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _settleTitle.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(_settleTitle.gameObject, new Color(0.30f, 0.04f, 0.02f, 0.9f));
            Place1080(_settleTitle.rectTransform, 600f, 120f, 490f, 90f);

            var pill = MakeImage(sShell, "MvpPill", art.GetUiIconSprite("ui/v6/settle_mvp_pill"), UiFactory.GoldOnDark);
            Place1080(pill, 228f, 250f, 378f, 56f);
            _settlePillText = UiFactory.CreateText(pill, "", 20, new Color(0.30f, 0.16f, 0.04f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _settlePillText.font = UiFactory.TitleFont;
            UiFactory.Stretch(_settlePillText.rectTransform, 40f, 0f, 40f, 0f);

            _settleHeroName = UiFactory.CreateText(sShell, "", 26, new Color(0.06f, 0.24f, 0.16f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _settleHeroName.font = UiFactory.TitleFont;
            Place1080(_settleHeroName.rectTransform, 190f, 310f, 450f, 52f);

            _settleFigure = MakeImage(sShell, "HeroFigure", null, Color.white).GetComponent<Image>();
            _settleFigure.preserveAspect = true;
            _settleFigure.raycastTarget = false;
            Place1080(_settleFigure.rectTransform, 250f, 364f, 350f, 340f);

            var coin = MakeImage(sShell, "CoinPill", art.GetUiIconSprite("ui/v6/settle_coin_pill"), UiFactory.AccentCeladon);
            Place1080(coin, 238f, 724f, 357f, 49f);
            _settleCoinText = UiFactory.CreateText(coin, "", 17, new Color(1.00f, 0.94f, 0.74f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _settleCoinText.font = UiFactory.TitleFont;
            UiFactory.Stretch(_settleCoinText.rectTransform, 64f, 0f, 14f, 0f);

            var note = MakeImage(sShell, "NotePill", art.GetUiIconSprite("ui/v6/settle_note_pill"), UiFactory.BgSlateCard);
            Place1080(note, 208f, 781f, 417f, 47f);
            var noteTxt = UiFactory.CreateText(note, "零数值公平竞技 · 随时开黑", 15, new Color(0.30f, 0.20f, 0.08f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            noteTxt.font = UiFactory.TitleFont;
            UiFactory.Stretch(noteTxt.rectTransform, 12f, 0f, 12f, 0f);

            var rowsVp = new GameObject("RowsViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            rowsVp.transform.SetParent(sShell, false);
            var rowsVpRt = rowsVp.GetComponent<RectTransform>();
            Place1080(rowsVpRt, 678f, 250f, 816f, 478f);
            rowsVp.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.004f);
            var rowsGo = new GameObject("Rows", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            rowsGo.transform.SetParent(rowsVpRt, false);
            _settleRows = rowsGo.GetComponent<RectTransform>();
            _settleRows.anchorMin = new Vector2(0f, 1f);
            _settleRows.anchorMax = new Vector2(1f, 1f);
            _settleRows.pivot = new Vector2(0.5f, 1f);
            _settleRows.sizeDelta = Vector2.zero;
            var vl = rowsGo.GetComponent<VerticalLayoutGroup>();
            vl.spacing = 4f * S;
            vl.padding = new RectOffset(2, 2, 2, 2);
            vl.childControlWidth = true;
            vl.childControlHeight = true;
            vl.childForceExpandWidth = true;
            vl.childForceExpandHeight = false;
            rowsGo.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var rowsScroll = rowsVp.GetComponent<ScrollRect>();
            rowsScroll.viewport = rowsVpRt;
            rowsScroll.content = _settleRows;
            rowsScroll.horizontal = false;
            rowsScroll.movementType = ScrollRect.MovementType.Clamped;
            rowsScroll.scrollSensitivity = 24f;

            var againBtn = MakeButton(sShell, "AgainBtn", art.GetUiIconSprite("ui/v6/settle_btn_again"), UiFactory.AccentCeladon, OnSettleAgain);
            Place1080(againBtn, 697f, 744f, 380f, 82f);
            _settleAgainLabel = MakeButtonLabel(againBtn, "再来一局", 26);
            var returnBtn = MakeButton(sShell, "ReturnBtn", art.GetUiIconSprite("ui/v6/settle_btn_return"), UiFactory.AccentVermilion, () => _ctx.App.ReturnToRoomAfterSettlement());
            Place1080(returnBtn, 1098f, 744f, 394f, 82f);
            _settleReturnLabel = MakeButtonLabel(returnBtn, "返回等待房间", 26);

            // --- HIDDEN TREASURE ROOM MODAL ---
            TreasureModal = UiFactory.CreatePanel(parent, "TreasureRoomModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(TreasureModal);
            var tCard = UiFactory.CreateWindowFrame(TreasureModal, "TreasureCard");
            tCard.anchorMin = tCard.anchorMax = tCard.pivot = new Vector2(0.5f, 0.5f);
            tCard.sizeDelta = new Vector2(540f, 440f);
            UiFactory.AddVLayout(tCard.gameObject, 10f, 30, 24);

            _treasureTitle = UiFactory.CreateText(tCard, "隐藏藏宝室", 22, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(_treasureTitle.gameObject, prefH: 34f);

            var tScroll = UiFactory.CreateScrollView(tCard, "TreasureScroll", out _treasureContent, spacing: 6f);
            UiFactory.SetLayout(tScroll.gameObject, flexW: 1f, flexH: 1f);

            UiFactory.CreateButton(tCard, "离开藏宝室", () => _ctx.App.RequestLeaveTreasureRoom(), UiFactory.AccentMuted, fontSize: 15, height: 40f);
            TreasureModal.gameObject.SetActive(false);

            HudRoot.gameObject.SetActive(false);
            SettlementRoot.gameObject.SetActive(false);
#if UNITY_EDITOR || UNITY_STANDALONE
            // Dev-only 1:1 screenshot check of the result screen: -preview-settlement
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-preview-settlement") >= 0)
                new GameObject("SettlementPreviewHook").AddComponent<SettlementPreviewHook>().View = this;
#endif
        }

        private static RectTransform MakeImage(Transform parent, string name, Sprite sprite, Color fallback)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = sprite != null ? Color.white : fallback;
            img.raycastTarget = false;
            return go.GetComponent<RectTransform>();
        }

        private static RectTransform MakeButton(Transform parent, string name, Sprite sprite, Color fallback, Action onClick)
        {
            var rt = MakeImage(parent, name, sprite, fallback);
            rt.GetComponent<Image>().raycastTarget = true;
            rt.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            rt.gameObject.AddComponent<PressFeel>();
            return rt;
        }

        private static Text MakeButtonLabel(RectTransform btn, string label, int size)
        {
            var t = UiFactory.CreateText(btn, label, size, new Color(1.00f, 0.95f, 0.80f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            t.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(t.gameObject, new Color(0f, 0f, 0f, 0.75f));
            t.rectTransform.anchorMin = Vector2.zero;
            t.rectTransform.anchorMax = Vector2.one;
            t.rectTransform.offsetMin = new Vector2(40f, 4f);
            t.rectTransform.offsetMax = new Vector2(-40f, 0f);
            return t;
        }

        private static void Place1080(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x * S, -y * S);
            rt.sizeDelta = new Vector2(w * S, h * S);
        }

        private TopPlayerBadge CreateTopPlayerBadge(Transform topBar, string name, float x1080, float y1080)
        {
            var root = new GameObject(name, typeof(RectTransform));
            root.transform.SetParent(topBar, false);
            Place1080(root.GetComponent<RectTransform>(), x1080, y1080, 178f, 66f);

            // Round hero avatar (62x62 @ 1080p)
            var avWrap = new GameObject("AvatarRing", typeof(RectTransform), typeof(Image));
            avWrap.transform.SetParent(root.transform, false);
            Place1080(avWrap.GetComponent<RectTransform>(), 0f, 2f, 64f, 64f);
            var ringImg = avWrap.GetComponent<Image>();
            ringImg.sprite = _ctx.Art.GetUiIconSprite("ui/v3/avatar_frame") ?? _ctx.Art.GetSoftRingSprite();
            ringImg.color = new Color(0.95f, 0.78f, 0.34f, 1f);

            var avGo = new GameObject("Avatar", typeof(RectTransform), typeof(Image));
            avGo.transform.SetParent(avWrap.transform, false);
            var avRt = avGo.GetComponent<RectTransform>();
            UiFactory.Stretch(avRt, 4f, 4f, 4f, 4f);
            var avImg = avGo.GetComponent<Image>();
            avImg.preserveAspect = true;
            avImg.raycastTarget = false;

            // Pill track + 3 glossy team orb pips beside avatar
            var pillTrack = new GameObject("PipTrack", typeof(RectTransform), typeof(Image));
            pillTrack.transform.SetParent(root.transform, false);
            Place1080(pillTrack.GetComponent<RectTransform>(), 68f, 18f, 96f, 30f);
            var ptImg = pillTrack.GetComponent<Image>();
            ptImg.sprite = _ctx.Art.GetUiIconSprite("ui/v3/capsule_dark");
            ptImg.color = ptImg.sprite != null ? Color.white : new Color(0.03f, 0.16f, 0.12f, 0.90f);

            Sprite orbSp = _ctx.Art.GetUiIconSprite("ui/v6/hud_pip_pearl") ?? _ctx.Art.GetSoftGlowSprite();
            var pips = new Image[3];
            for (int p = 0; p < 3; p++)
            {
                var pGo = new GameObject($"Pip_{p}", typeof(RectTransform), typeof(Image));
                pGo.transform.SetParent(pillTrack.transform, false);
                Place1080(pGo.GetComponent<RectTransform>(), 10f + p * 27f, 4f, 22f, 22f);
                pips[p] = pGo.GetComponent<Image>();
                pips[p].sprite = orbSp;
                pips[p].raycastTarget = false;
            }

            return new TopPlayerBadge
            {
                Root = root,
                Avatar = avImg,
                Frame = ringImg,
                Pips = pips,
                LastPid = ushort.MaxValue,
                LastRoleId = 255,
                LastTeamId = 255,
                LastSkin = null,
            };
        }

        private static Text CreateBottomStatPill(Transform botBar, Sprite pillBg, Sprite icon, string defaultLabel, float x1080, float y1080, float w1080, float h1080)
        {
            var go = new GameObject("StatPill", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(botBar, false);
            Place1080(go.GetComponent<RectTransform>(), x1080, y1080, w1080, h1080);
            var img = go.GetComponent<Image>();
            img.sprite = pillBg;
            img.color = pillBg != null ? Color.white : UiFactory.BgSlateCard;

            float leftPad = 10f;
            if (icon != null)
            {
                var iGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iGo.transform.SetParent(go.transform, false);
                Place1080(iGo.GetComponent<RectTransform>(), 12f, 7f, 40f, 40f);
                var iImg = iGo.GetComponent<Image>();
                iImg.sprite = icon;
                iImg.preserveAspect = true;
                iImg.raycastTarget = false;
                leftPad = 36f;
            }

            var txt = UiFactory.CreateText(go.transform, defaultLabel, 14, new Color(0.16f, 0.11f, 0.05f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            txt.font = UiFactory.TitleFont;
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(leftPad, 4f);
            txt.rectTransform.offsetMax = new Vector2(-8f, 2f);
            return txt;
        }

        private static BottomItemSlot CreateBottomItemSlot(Transform botBar, Sprite slotBg, string keyNum, Sprite icon, float x1080, float y1080, float w1080, float h1080, Action onClick)
        {
            var go = new GameObject("ItemSlot_" + keyNum, typeof(RectTransform), typeof(Image), typeof(Button), typeof(CanvasGroup), typeof(PressFeel));
            go.transform.SetParent(botBar, false);
            Place1080(go.GetComponent<RectTransform>(), x1080, y1080, w1080, h1080);
            var bg = go.GetComponent<Image>();
            bg.sprite = slotBg;
            bg.color = slotBg != null ? Color.white : UiFactory.BgSlateCard;
            go.GetComponent<Button>().onClick.AddListener(() => onClick?.Invoke());

            var iGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iGo.transform.SetParent(go.transform, false);
            var iRt = iGo.GetComponent<RectTransform>();
            UiFactory.Stretch(iRt, 6f, 6f, 6f, 6f);
            var iImg = iGo.GetComponent<Image>();
            iImg.sprite = icon;
            iImg.preserveAspect = true;
            iImg.raycastTarget = false;

            var kTxt = UiFactory.CreateText(go.transform, keyNum, 10, new Color(0.24f, 0.16f, 0.06f, 1f), TextAnchor.UpperLeft, FontStyle.Bold);
            UiFactory.Stretch(kTxt.rectTransform, 4f, 2f, 2f, 3f);

            var cTxt = UiFactory.CreateText(go.transform, "", 11, new Color(0.14f, 0.09f, 0.04f, 1f), TextAnchor.LowerRight, FontStyle.Bold);
            cTxt.font = UiFactory.TitleFont;
            UiFactory.Stretch(cTxt.rectTransform, 2f, 2f, 4f, 2f);

            return new BottomItemSlot
            {
                Icon = iImg,
                CountText = cTxt,
                Group = go.GetComponent<CanvasGroup>(),
                LastCount = int.MinValue,
                LastAlt = false,
            };
        }

        private static void CreateBottomActionBtn(Transform botBar, string name, Sprite bg, Color fallbackCol, string label, float x1080, float y1080, float w1080, float h1080, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            go.transform.SetParent(botBar, false);
            Place1080(go.GetComponent<RectTransform>(), x1080, y1080, w1080, h1080);
            var img = go.GetComponent<Image>();
            img.sprite = bg;
            img.color = bg != null ? Color.white : fallbackCol;
            go.GetComponent<Button>().onClick.AddListener(() => onClick?.Invoke());

            var txt = UiFactory.CreateText(go.transform, label, 15, new Color(1.00f, 0.96f, 0.86f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            txt.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(txt.gameObject, new Color(0f, 0f, 0f, 0.78f));
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(8f, 4f);
            txt.rectTransform.offsetMax = new Vector2(-8f, 2f);
        }

        public void SetHudVisible(bool visible)
        {
            HudRoot.gameObject.SetActive(visible);
            if (!visible)
            {
                PauseModal.gameObject.SetActive(false);
                _miniChatInputRow.gameObject.SetActive(false);
                TouchControls.ResetInput();
            }
            else
            {
                _lastTotalSec = uint.MaxValue;
                _lastMapId = ushort.MaxValue;
                _lastNativeRule = uint.MaxValue;
                _lastReadyPhase = int.MinValue;
                _lastBossSpeech = null;
                _lastParticipantsHash = long.MinValue;
                _lastLocalStatsHash = long.MinValue;
                _lastHotbarHash = long.MinValue;
                _lastPingKey = int.MinValue;
                for (int i = 0; i < 6; i++) _itemSlots[i].LastCount = int.MinValue;
                _reportedPids.Clear();
                TouchControls.RefreshVisibility();
            }
        }

        public void TogglePause()
        {
            if (!HudRoot.gameObject.activeSelf) return;
            bool next = !PauseModal.gameObject.activeSelf;
            if (next) RefreshPauseReportButtons();
            PauseModal.gameObject.SetActive(next);
            if (next) TouchControls.ResetInput();
        }

        private void RefreshPauseReportButtons()
        {
            UiFactory.ClearChildren(_pauseReportBox);
            int count = 0;
            if (_ctx.App.CanReportPlayers)
            {
                ushort myPid = _ctx.Store.PlayerId;
                foreach (var m in _ctx.Store.RoomMembers)
                {
                    if (m.PlayerId == 0 || m.PlayerId == myPid) continue;
                    ushort pid = m.PlayerId;
                    bool already = _reportedPids.Contains(pid);
                    string nick = string.IsNullOrEmpty(m.Nickname) ? $"玩家 #{pid}" : m.Nickname;
                    Button btn = null;
                    btn = UiFactory.CreateButton(_pauseReportBox, already ? $"已举报 {nick}" : $"举报 {nick}", () =>
                    {
                        if (!_reportedPids.Add(pid)) return;
                        _ctx.App.RequestReportPlayer(pid);
                        if (btn != null)
                        {
                            btn.interactable = false;
                            var lbl = btn.GetComponentInChildren<Text>();
                            if (lbl != null) lbl.text = $"已举报 {nick}";
                        }
                    }, UiFactory.AccentMuted, fontSize: 13, height: 32f);
                    if (already) btn.interactable = false;
                    count++;
                }
            }
            _pauseReportBox.gameObject.SetActive(count > 0);
            _pauseCard.sizeDelta = new Vector2(360f, 270f + (count > 0 ? count * 38f + 6f : 0f));
        }

        public void ToggleBattleChat()
        {
            if (!HudRoot.gameObject.activeSelf || IsPauseOpen) return;
            if (!_miniChatInputRow.gameObject.activeSelf)
            {
                _miniChatInputRow.gameObject.SetActive(true);
                _miniChatInput.text = string.Empty;
                _miniChatInput.ActivateInputField();
                _miniChatInput.Select();
            }
            else
            {
                SendMiniChat();
            }
        }

        private void SendMiniChat()
        {
            string txt = (_miniChatInput.text ?? string.Empty).Trim();
            _miniChatInput.text = string.Empty;
            _miniChatInputRow.gameObject.SetActive(false);
            if (!string.IsNullOrEmpty(txt))
                _ctx.App.RequestSendRoomChat(txt);
        }

        public void ShowTreasureRoom(TreasureRoomResponseData data)
        {
            if (data == null) return;
            TreasureModal.gameObject.SetActive(true);
            _treasureTitle.text = $"隐藏藏宝室 (地图 #{data.MapId} · {data.Items.Count} 件宝物)";
            UiFactory.ClearChildren(_treasureContent);
            if (data.Items.Count == 0)
            {
                var empty = UiFactory.CreateText(_treasureContent, "宝物已全部拾取完毕！", 14, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                UiFactory.SetLayout(empty.gameObject, prefH: 48f);
                return;
            }
            foreach (var it in data.Items)
            {
                var row = UiFactory.CreatePanel(_treasureContent, $"Tr_{it.ItemId}", UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 42f);
                UiFactory.AddHLayout(row.gameObject, 8f, 10, 4);
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(row, false);
                var img = iconGo.GetComponent<Image>();
                img.sprite = _ctx.Art.GetItemIconSprite(it.ItemId);
                img.preserveAspect = true;
                UiFactory.SetLayout(iconGo, prefW: 28f, prefH: 28f);

                var lbl = UiFactory.CreateText(row, $"#{it.ItemId} {_ctx.Catalogs.GetItemName(it.ItemId)} ×{it.Quantity}", 13, UiFactory.AccentGold, FontStyle.Bold);
                UiFactory.SetLayout(lbl.gameObject, flexW: 1f, prefH: 28f);
                uint capturedId = it.ItemId;
                UiFactory.CreateButton(row, "拾取", () => _ctx.App.RequestGetTreasureItem(capturedId), UiFactory.AccentVermilion, fontSize: 12, width: 64f, height: 28f);
            }
        }

        public void HideTreasureRoom() => TreasureModal.gameObject.SetActive(false);

        public void UpdateHud(Rule1BattleSimulation sim, ushort mapId)
        {
            if (sim == null) return;

            // 1. Timer (dirty-checked by integer second -> ZERO per-frame allocation)
            uint remainMs = sim.RoundDurationMs > sim.ElapsedMs ? sim.RoundDurationMs - sim.ElapsedMs : 0;
            uint totalSec = remainMs / 1000;
            if (totalSec != _lastTotalSec)
            {
                _lastTotalSec = totalSec;
                _hudSb.Clear();
                uint mins = totalSec / 60;
                uint secs = totalSec % 60;
                if (mins < 10) _hudSb.Append('0');
                _hudSb.Append(mins).Append(':');
                if (secs < 10) _hudSb.Append('0');
                _hudSb.Append(secs);
                _timerText.text = _hudSb.ToString();
            }

            // 2. Live Network RTT / Peer Clock Lead telemetry
            int rttMs = sim.IsOfflineSoloMode ? -2 : (_ctx.Session != null ? _ctx.Session.LastHelloRttMs : -1);
            int leadRounded = int.MinValue;
            if (!sim.IsOfflineSoloMode)
            {
                for (int i = 0; i < sim.Actors.Count; i++)
                {
                    var a = sim.Actors[i];
                    if (!a.IsLocal && sim.TryGetPeerClockLeadMs(a.PlayerId, out float leadMs))
                    {
                        leadRounded = Mathf.RoundToInt(leadMs);
                        break;
                    }
                }
            }
            int pingKey = (rttMs * 10007) ^ (leadRounded == int.MinValue ? 0x55AA : leadRounded);
            if (pingKey != _lastPingKey && _pingText != null)
            {
                _lastPingKey = pingKey;
                if (sim.IsOfflineSoloMode)
                {
                    _pingText.text = string.Empty;
                }
                else if (rttMs < 0)
                {
                    _pingText.text = leadRounded != int.MinValue ? $"{leadRounded:+#;-#;0}ms" : string.Empty;
                }
                else
                {
                    _hudSb.Clear();
                    _hudSb.Append(rttMs).Append("ms");
                    _pingText.text = _hudSb.ToString();
                    _pingText.color = rttMs <= 60
                        ? new Color(0.48f, 0.96f, 0.68f, 1f)
                        : (rttMs <= 140 ? UiFactory.GoldOnDark : new Color(1.00f, 0.50f, 0.44f, 1f));
                }
            }

            // 3. Map Scroll Plaque (`中国城01 · 经典竞技`)
            if (mapId != _lastMapId || sim.NativeRule != _lastNativeRule || sim.IsOfflineSoloMode != _lastOfflineFlag)
            {
                _lastMapId = mapId;
                _lastNativeRule = sim.NativeRule;
                _lastOfflineFlag = sim.IsOfflineSoloMode;
                string modeName = sim.NativeRule == 1 ? "经典竞技" : $"经典{RuleDisplayName(sim.NativeRule)}";
                _mapAndArtText.text = $"{_ctx.Catalogs.GetMapName(mapId)} · {modeName}";
            }

            // 4. Ready/Go countdown banner
            int readyPhase;
            if (sim.ElapsedMs < Rule1BattleSimulation.RoundStartClockMs)
                readyPhase = (int)((Rule1BattleSimulation.RoundStartClockMs - sim.ElapsedMs + 999) / 1000);
            else if (sim.ElapsedMs < Rule1BattleSimulation.RoundStartClockMs + 800)
                readyPhase = 0;
            else
                readyPhase = -1;

            if (readyPhase != _lastReadyPhase)
            {
                _lastReadyPhase = readyPhase;
                if (readyPhase > 0)
                {
                    _readyBannerText.text = $"准备 {readyPhase}";
                    _readyBannerText.gameObject.SetActive(true);
                }
                else if (readyPhase == 0)
                {
                    _readyBannerText.text = "开 战 !";
                    _readyBannerText.gameObject.SetActive(true);
                }
                else
                {
                    _readyBannerText.gameObject.SetActive(false);
                }
            }

            // 5. Top 4 Player Avatar Badges + Mode Objective Summary
            long partHash = 17L;
            for (int i = 0; i < sim.Actors.Count; i++)
            {
                var a = sim.Actors[i];
                partHash = partHash * 31 + a.TeamId;
                partHash = partHash * 31 + a.PlayerId;
                partHash = partHash * 31 + a.RoleId;
                partHash = partHash * 31 + (int)a.State;
            }
            string bossSpeech = string.Empty;
            for (int i = 0; i < sim.Bosses.Count; i++)
            {
                var boss = sim.Bosses[i];
                partHash = partHash * 31 + (boss.Alive ? 1 : 0);
                if (boss.Alive)
                {
                    partHash = partHash * 31 + boss.Hp;
                    partHash = partHash * 31 + boss.MaxHp;
                    if (!string.IsNullOrEmpty(boss.SpeechText) && sim.ElapsedMs < boss.SpeechExpireMs)
                        bossSpeech = boss.SpeechText;
                }
            }
            partHash = partHash * 31 + sim.BunCarrierPlayerId;
            foreach (var kv in sim.TeamBunScores)
                partHash = partHash * 31 + (kv.Key * 1009 + kv.Value);
            foreach (var kv in sim.TankBaseHpByTeam)
                partHash = partHash * 31 + (kv.Key * 2027 + kv.Value);
            if (sim.NativeRule == 5)
            {
                partHash = partHash * 31 + 5;
                for (int i = 0; i < sim.Actors.Count; i++)
                    partHash = partHash * 31 + (int)sim.Actors[i].TreasureScore;
            }

            bool advCleared = !sim.IsOfflineSoloMode && _ctx.Store.GameType == RoomGameType.Adventure && sim.AllBossesDefeated;
            if (advCleared && string.IsNullOrEmpty(bossSpeech))
                bossSpeech = "【探险清怪完成】走进金色传送门或点击下方按钮进入下一关（尾关将在 10 秒拾取保护后自动结算）";

            if (bossSpeech != _lastBossSpeech || advCleared != _lastAdvCleared)
            {
                _lastBossSpeech = bossSpeech;
                _lastAdvCleared = advCleared;
                bool hasSpeech = !string.IsNullOrEmpty(bossSpeech);
                if (hasSpeech)
                    _bossTalkBanner.text = bossSpeech.StartsWith("【") ? bossSpeech : $"[BOSS] {bossSpeech}";
                _bossTalkBanner.gameObject.SetActive(hasSpeech);
                _nextStageBtn.gameObject.SetActive(advCleared);
            }

            if (partHash != _lastParticipantsHash)
            {
                _lastParticipantsHash = partHash;
                string localMyth = _ctx.Art.LocalHeroSkinSlug ?? string.Empty;

                for (int slot = 0; slot < 4; slot++)
                {
                    ref TopPlayerBadge badge = ref _playerBadges[slot];
                    bool hasActor = slot < sim.Actors.Count;
                    if (badge.Root.activeSelf != hasActor) badge.Root.SetActive(hasActor);
                    if (!hasActor) continue;

                    var a = sim.Actors[slot];
                    _lastRoleByPid[a.PlayerId] = a.RoleId;
                    string skin = a.IsLocal ? localMyth : string.Empty;

                    if (badge.LastPid != a.PlayerId || badge.LastRoleId != a.RoleId || badge.LastTeamId != a.TeamId || badge.LastSkin != skin)
                    {
                        badge.LastPid = a.PlayerId;
                        badge.LastRoleId = a.RoleId;
                        badge.LastTeamId = a.TeamId;
                        badge.LastSkin = skin;
                        badge.Avatar.sprite = !string.IsNullOrEmpty(skin)
                            ? (_ctx.Art.GetMythAvatarSprite(skin) ?? _ctx.Art.GetMythPortraitSprite(skin, Color.white) ?? _ctx.Art.GetRoleAvatarSprite(a.RoleId))
                            : (_ctx.Art.GetRoleAvatarSprite(a.RoleId) ?? _ctx.Art.GetRolePortraitSprite(a.RoleId, Color.white));
                    }

                    Color teamCol = BadgePipColor(a.TeamId, slot);
                    bool alive = a.State == ActorLifeState.Active;
                    bool trapped = a.State == ActorLifeState.Trapped;
                    badge.Avatar.color = alive ? Color.white : (trapped ? new Color(0.55f, 0.88f, 1f, 0.95f) : new Color(0.45f, 0.45f, 0.45f, 0.72f));
                    int litPips = alive ? 3 : (trapped ? 1 : 0);
                    for (int p = 0; p < 3; p++)
                    {
                        badge.Pips[p].color = p < litPips ? teamCol : new Color(0.20f, 0.28f, 0.25f, 0.45f);
                    }
                }

                // Special mode objective readout (Boss HP / Bun / Tank / Treasure) only when active
                _hudSb.Clear();
                for (int i = 0; i < sim.Bosses.Count; i++)
                {
                    var boss = sim.Bosses[i];
                    if (boss.Alive) _hudSb.Append("BOSS ").Append(boss.Hp).Append('/').Append(boss.MaxHp).Append("  ");
                }
                if (sim.BunCarrierPlayerId > 0)
                {
                    _hudSb.Append("包子携带: P").Append(sim.BunCarrierPlayerId).Append("  ");
                }
                else if (sim.TeamBunScores.Count > 0)
                {
                    _hudSb.Append("抢包得分: ");
                    foreach (var kv in sim.TeamBunScores) _hudSb.Append('队').Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
                }
                if (sim.TankBaseHpByTeam.Count > 0)
                {
                    _hudSb.Append("基地HP: ");
                    foreach (var kv in sim.TankBaseHpByTeam) _hudSb.Append('队').Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
                }
                if (sim.NativeRule == 5)
                {
                    _hudSb.Append("夺宝积分: ");
                    uint seenTeamMask = 0;
                    for (int i = 0; i < sim.Actors.Count; i++)
                    {
                        byte tid = sim.Actors[i].TeamId;
                        uint bit = 1u << (tid & 31);
                        if ((seenTeamMask & bit) != 0) continue;
                        seenTeamMask |= bit;
                        _hudSb.Append('队').Append(tid).Append('=').Append(sim.GetTeamTreasureScore(tid)).Append('/').Append(sim.GetTeamTreasureTarget(tid)).Append(' ');
                    }
                }
                bool hasObj = _hudSb.Length > 0;
                if (hasObj) _modeObjectiveText.text = _hudSb.ToString();
                if (_modeObjectiveText.gameObject.activeSelf != hasObj)
                    _modeObjectiveText.gameObject.SetActive(hasObj);
            }

            // 6. Bottom 4 Stat Pills & 6 Square Item Slots (dirty-hash checked -> ZERO per-frame allocation)
            var local = sim.LocalActor;
            if (local != null)
            {
                bool invuln = local.IsInvulnerable(sim.ElapsedMs);
                uint transRemS = local.TransformationSceneId != 0 && local.TransformationExpiresAtMs > sim.ElapsedMs
                    ? (local.TransformationExpiresAtMs - sim.ElapsedMs + 999) / 1000
                    : 0u;
                long statsHash = 17L;
                statsHash = statsHash * 31 + local.BombCapacity;
                statsHash = statsHash * 31 + local.MaxBombCapacity;
                statsHash = statsHash * 31 + local.BombPower;
                statsHash = statsHash * 31 + local.SpeedRate;
                statsHash = statsHash * 31 + local.KillCount;
                statsHash = statsHash * 31 + local.RescueCount;
                statsHash = statsHash * 31 + local.NativeHitPoints;
                statsHash = statsHash * 31 + local.MaxNativeHitPoints;
                statsHash = statsHash * 31 + (invuln ? 1 : 0);
                statsHash = statsHash * 31 + (long)local.TransformationSceneId;
                statsHash = statsHash * 31 + transRemS;

                if (statsHash != _lastLocalStatsHash)
                {
                    _lastLocalStatsHash = statsHash;
                    _hudSb.Clear();
                    _hudSb.Append("泡泡 ").Append(local.BombCapacity).Append('/').Append(local.MaxBombCapacity);
                    _pillBubbleText.text = _hudSb.ToString();

                    _hudSb.Clear();
                    _hudSb.Append("威力 ").Append(local.BombPower);
                    _pillPowerText.text = _hudSb.ToString();

                    _hudSb.Clear();
                    _hudSb.Append("速度 ").Append(local.SpeedRate);
                    _pillSpeedText.text = _hudSb.ToString();

                    _hudSb.Clear();
                    if (Rule1BattleSimulation.TryGetTransformation(local.TransformationSceneId, out var td))
                        _hudSb.Append(td.DisplayName).Append(' ').Append(transRemS).Append('s');
                    else if (local.MaxNativeHitPoints > 0)
                        _hudSb.Append("生命 ").Append(local.NativeHitPoints).Append('/').Append(local.MaxNativeHitPoints).Append(" · 击倒 ").Append(local.KillCount);
                    else
                        _hudSb.Append("击倒 ").Append(local.KillCount).Append(" · 救援 ").Append(local.RescueCount);
                    _pillScoreText.text = _hudSb.ToString();
                }

                int projCount = local.AxeCount > 0 ? local.AxeCount : local.DartCount;
                bool isAxe = local.AxeCount > 0;
                long hotbarHash = 17L;
                hotbarHash = hotbarHash * 31 + local.NeedleCount;
                hotbarHash = hotbarHash * 31 + local.TrapCount;
                hotbarHash = hotbarHash * 31 + local.BananaCount;
                hotbarHash = hotbarHash * 31 + local.GlueCount;
                hotbarHash = hotbarHash * 31 + projCount;
                hotbarHash = hotbarHash * 31 + (isAxe ? 1 : 0);
                hotbarHash = hotbarHash * 31 + local.RemoteDetonatorCount;

                if (hotbarHash != _lastHotbarHash)
                {
                    _lastHotbarHash = hotbarHash;
                    UpdateItemSlot(0, local.NeedleCount, false);
                    UpdateItemSlot(1, local.TrapCount, false);
                    UpdateItemSlot(2, local.BananaCount, false);
                    UpdateItemSlot(3, local.GlueCount, false);
                    UpdateItemSlot(4, projCount, isAxe);
                    UpdateItemSlot(5, local.RemoteDetonatorCount, false);
                }
            }

            // 7. Refresh mini chat feed only when revision changes
            var chat = _ctx.Store.RoomChat;
            int chatRev = _ctx.Store.RoomChatRevision;
            if (!sim.IsOfflineSoloMode && chatRev != _lastMiniChatRevision)
            {
                _lastMiniChatRevision = chatRev;
                UiFactory.ClearChildren(_miniChatFeed);
                int start = Math.Max(0, chat.Count - 5);
                for (int i = start; i < chat.Count; i++)
                {
                    var m = chat[i];
                    var t = UiFactory.CreateText(_miniChatFeed, $"{m.Sender}: {m.Content}", 12, m.Highlight ? UiFactory.GoldOnDark : UiFactory.TextOnDark);
                    UiFactory.SetLayout(t.gameObject, prefH: 18f);
                }
            }
            bool showMiniChat = !sim.IsOfflineSoloMode && chat.Count > 0;
            if (_miniChatFeed.gameObject.activeSelf != showMiniChat)
                _miniChatFeed.gameObject.SetActive(showMiniChat);
        }

        private void UpdateItemSlot(int idx, int count, bool isAxe)
        {
            ref BottomItemSlot s = ref _itemSlots[idx];
            if (idx == 4 && s.LastAlt != isAxe)
            {
                s.LastAlt = isAxe;
                s.Icon.sprite = isAxe ? _spAxeIcon : _spDartIcon;
            }
            if (s.LastCount == count) return;
            s.LastCount = count;
            if (count > 0)
            {
                _hudSb.Clear();
                _hudSb.Append('×').Append(count);
                s.CountText.text = _hudSb.ToString();
                s.Group.alpha = 1f;
            }
            else
            {
                s.CountText.text = string.Empty;
                s.Group.alpha = 0.58f;
            }
        }

        private static Color BadgePipColor(byte teamId, int fallbackSlot)
        {
            switch (teamId > 0 ? teamId : (byte)(fallbackSlot + 1))
            {
                case 1: return new Color(0.18f, 0.72f, 1.00f, 1f); // blue
                case 2: return new Color(0.96f, 0.30f, 0.26f, 1f); // red
                case 3: return new Color(0.24f, 0.88f, 0.48f, 1f); // green
                default: return new Color(0.96f, 0.44f, 0.78f, 1f); // pink/gold
            }
        }

        public void ShowSettlement(GameOverData over, bool isOfflineSolo = false)
        {
            SetHudVisible(false);
            SettlementRoot.gameObject.SetActive(true);
            _settleOffline = isOfflineSolo;
            _settleReturnLabel.text = isOfflineSolo ? "返回主界面" : "返回等待房间";
            _settleAgainLabel.text = isOfflineSolo ? "再来一局" : "回房并准备";
            UiFactory.ClearChildren(_settleRows);

            ushort myPid = isOfflineSolo ? (ushort)1 : _ctx.Store.PlayerId;
            var results = over != null ? new List<GameResultEntry>(over.Results) : new List<GameResultEntry>();
            GameResultEntry myRes = results.Find(r => r.PlayerId == myPid);

            // MVP: the winner with most knock-outs, then most points (pure display, no reward attached)
            GameResultEntry mvp = null;
            foreach (var r in results)
            {
                if (r.Result != GameResultCode.Win) continue;
                if (mvp == null || Kills(r) > Kills(mvp) || (Kills(r) == Kills(mvp) && r.Point > mvp.Point)) mvp = r;
            }
            results.Sort((x, y) =>
            {
                if (x == mvp) return -1;
                if (y == mvp) return 1;
                int rx = x.Result == GameResultCode.Win ? 0 : (x.Result == GameResultCode.Draw ? 1 : 2);
                int ry = y.Result == GameResultCode.Win ? 0 : (y.Result == GameResultCode.Draw ? 1 : 2);
                return rx != ry ? rx.CompareTo(ry) : y.Point.CompareTo(x.Point);
            });

            _settleTitle.text = myRes == null ? "对 局 结 算"
                : myRes.Result == GameResultCode.Win ? "大 获 全 胜"
                : myRes.Result == GameResultCode.Draw ? "平 分 秋 色" : "再 接 再 厉";
            _settlePillText.text = myRes != null && myRes == mvp ? "全场最佳 MVP"
                : myRes != null && myRes.Result == GameResultCode.Win ? "本局胜利"
                : myRes != null && myRes.Result == GameResultCode.Draw ? "势均力敌" : "本局出战英雄";
            _settleCoinText.text = myRes != null ? $"本局积分 +{myRes.Point}" : "本局积分 +0";

            // Left: the local player's own hero (myth cosmetic if worn)
            byte myRole = RoleOf(myPid, isOfflineSolo);
            string mySkin = _ctx.Art.LocalHeroSkinSlug ?? string.Empty;
            MythHeroEntry myth = string.IsNullOrEmpty(mySkin) ? null : StaticCatalogs.GetMythHero(mySkin);
            _settleHeroName.text = myth != null ? $"{myth.Series} · {myth.Name}" : $"经典 · {StaticCatalogs.GetRole(myRole).DaoistName}";
            _settleFigure.sprite = myth != null
                ? (_ctx.Art.GetMythFigureSprite(myth.Slug) ?? _ctx.Art.GetMythPortraitSprite(myth.Slug, Color.white))
                : (_ctx.Art.GetRoleFigureSprite(myRole) ?? _ctx.Art.GetRolePortraitSprite(myRole, Color.white));
            _settleFigure.gameObject.SetActive(_settleFigure.sprite != null);

            var art = _ctx.Art;
            foreach (var r in results)
            {
                bool isMvp = r == mvp;
                bool isMe = r.PlayerId == myPid;
                float h = isMvp ? 121f : 114f;
                var row = MakeImage(_settleRows, $"Res_{r.PlayerId}", art.GetUiIconSprite(isMvp ? "ui/v6/settle_row_mvp" : "ui/v6/settle_row"), isMvp ? UiFactory.BgHudDark : UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: h * S);

                float cy = isMvp ? 60f : 56f;
                var av = MakeImage(row, "Avatar", AvatarOf(r.PlayerId, isMe, isOfflineSolo, mySkin), Color.white);
                av.GetComponent<Image>().preserveAspect = true;
                Place1080(av, 46f, cy - 48f, 96f, 96f);
                var ring = MakeImage(row, "Ring", art.GetUiIconSprite("ui/v6/settle_avatar_ring"), new Color(0, 0, 0, 0));
                Place1080(ring, 32f, cy - 62f, 124f, 124f);

                Color nameCol = isMvp ? new Color(1.00f, 0.95f, 0.80f, 1f) : new Color(0.14f, 0.10f, 0.05f, 1f);
                Color detCol = isMvp ? new Color(0.98f, 0.90f, 0.66f, 1f) : new Color(0.30f, 0.22f, 0.10f, 1f);
                var nTxt = UiFactory.CreateText(row, $"{NameOf(r.PlayerId, isMe, isOfflineSolo)}{(isMe ? " (你)" : $" (P{r.PlayerId})")}", 22, nameCol, TextAnchor.MiddleLeft, FontStyle.Bold);
                nTxt.font = UiFactory.TitleFont;
                Place1080(nTxt.rectTransform, 178f, cy - 48f, 360f, 46f);
                string detail = r.Fields.Count >= 2
                    ? $"击倒 {r.Fields[0].count} · 救援 {r.Fields[1].count} · 积分 +{r.Point}"
                    : $"积分 +{r.Point}";
                var dTxt = UiFactory.CreateText(row, detail, 18, detCol, TextAnchor.MiddleLeft, FontStyle.Bold);
                dTxt.font = UiFactory.TitleFont;
                Place1080(dTxt.rectTransform, 178f, cy + 2f, 520f, 42f);

                string badgeKey = isMvp ? "ui/v6/settle_badge_mvp" : (r.Result == GameResultCode.Win ? "ui/v6/settle_badge_win" : "ui/v6/settle_badge_lose");
                string badgeLbl = isMvp ? "胜利 · MVP" : (r.Result == GameResultCode.Win ? "胜利" : (r.Result == GameResultCode.Draw ? "平局" : "惜败"));
                var badge = MakeImage(row, "Badge", art.GetUiIconSprite(badgeKey), UiFactory.AccentCeladon);
                if (isMvp) Place1080(badge, 525f, 10f, 257f, 50f); else Place1080(badge, 532f, 14f, 136f, 38f);
                var bTxt = UiFactory.CreateText(badge, badgeLbl, isMvp ? 18 : 17, isMvp ? new Color(0.34f, 0.18f, 0.03f, 1f) : new Color(1.00f, 0.96f, 0.86f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
                bTxt.font = UiFactory.TitleFont;
                UiFactory.Stretch(bTxt.rectTransform, isMvp ? 30f : 6f, 0f, isMvp ? 30f : 6f, 0f);

                if (!isOfflineSolo && _ctx.App.CanReportPlayers && !isMe)
                {
                    ushort pid = r.PlayerId;
                    bool already = _reportedPids.Contains(pid);
                    Button rptBtn = null;
                    rptBtn = UiFactory.CreateButton(row, already ? "已举报" : "举报", () =>
                    {
                        if (!_reportedPids.Add(pid)) return;
                        _ctx.App.RequestReportPlayer(pid);
                        if (rptBtn != null)
                        {
                            rptBtn.interactable = false;
                            var lbl = rptBtn.GetComponentInChildren<Text>();
                            if (lbl != null) lbl.text = "已举报";
                        }
                    }, UiFactory.AccentMuted, fontSize: 12, width: 64f, height: 26f);
                    Place1080((RectTransform)rptBtn.transform, 692f, cy + 8f, 96f, 38f);
                    if (already) rptBtn.interactable = false;
                }
            }
        }

        private static uint Kills(GameResultEntry r) => r.Fields.Count > 0 ? r.Fields[0].count : 0u;

        private byte RoleOf(ushort pid, bool offline)
        {
            if (!offline)
            {
                var m = _ctx.Store.RoomMembers.Find(x => x.PlayerId == pid);
                if (m?.GameInfo != null) return m.GameInfo.RoleId;
            }
            return _lastRoleByPid.TryGetValue(pid, out byte rid) && rid > 0 ? rid : (byte)1;
        }

        private string NameOf(ushort pid, bool isMe, bool offline)
        {
            if (offline) return isMe ? "道友" : $"演武对手 {pid - 1}";
            var m = _ctx.Store.RoomMembers.Find(x => x.PlayerId == pid);
            return m != null && !string.IsNullOrEmpty(m.Nickname) ? m.Nickname : $"玩家 {pid}";
        }

        private Sprite AvatarOf(ushort pid, bool isMe, bool offline, string mySkin)
        {
            if (isMe && !string.IsNullOrEmpty(mySkin))
            {
                Sprite s = _ctx.Art.GetMythAvatarSprite(mySkin) ?? _ctx.Art.GetMythPortraitSprite(mySkin, Color.white);
                if (s != null) return s;
            }
            byte rid = RoleOf(pid, offline);
            return _ctx.Art.GetRoleAvatarSprite(rid) ?? _ctx.Art.GetRolePortraitSprite(rid, Color.white);
        }

        private void OnSettleAgain()
        {
            if (_settleOffline)
            {
                _ctx.App.ReturnToRoomAfterSettlement();
                SoloReplayMemory.Replay(_ctx);
                return;
            }
            _ctx.App.ReturnToRoomAfterSettlement();
            if (_ctx.Store.InRoom && !_ctx.Store.IsRoomOwner)
            {
                var me = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.PlayerId);
                if (me == null || me.Status != 1) _ctx.App.RequestSetReady(true);
            }
        }

        public void HideSettlement() => SettlementRoot.gameObject.SetActive(false);

        private static string RuleDisplayName(uint rule)
        {
            switch (rule)
            {
                case 2: return "踢泡";
                case 3: return "抢包山";
                case 4: return "比武";
                case 5: return "夺宝";
                case 6: return "雕像";
                case 7: return "机械";
                case 8: return "推箱";
                case 13: return "坦克";
                default: return "竞技";
            }
        }
    }

    /// <summary>Dev-only: shows the result screen with sample results a moment after start-up, for 1:1 screenshot checks.</summary>
    internal sealed class SettlementPreviewHook : MonoBehaviour
    {
        [NonSerialized] public BattleHudAndSettlementView View;
        private float _t;

        private void Update()
        {
            _t += Time.unscaledDeltaTime;
            if (_t < 2f || View == null) return;
            var over = new GameOverData();
            (ushort pid, GameResultCode res, uint k, uint r, uint pt)[] rows =
            {
                (1, GameResultCode.Win, 4, 1, 120), (2, GameResultCode.Win, 2, 2, 95),
                (3, GameResultCode.Loss, 1, 1, 40), (4, GameResultCode.Loss, 0, 1, 30),
            };
            foreach (var row in rows)
            {
                var e = new GameResultEntry { PlayerId = row.pid, Result = row.res, Point = row.pt };
                e.Fields.Add((row.k, 0u));
                e.Fields.Add((row.r, 0u));
                over.Results.Add(e);
            }
            View.ShowSettlement(over, isOfflineSolo: true);
            Destroy(gameObject);
        }
    }

    /// <summary>
    /// Renders the 1920x1080 koi-pond courtyard margin art (`ui/battle_arena_bg_spring`) behind the 2.5D BattleArena3DView board.
    /// </summary>
    internal sealed class BattleBackdropSync : MonoBehaviour
    {
        private Canvas _canvas;
        private GameObject _backdropGo;

        public void Initialize(Sprite bgSprite)
        {
            if (bgSprite == null) return;
            _backdropGo = new GameObject("BattleArenaBackdropCanvas", typeof(Canvas), typeof(CanvasScaler));
            _canvas = _backdropGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceCamera;
            _canvas.worldCamera = Camera.main;
            _canvas.planeDistance = 20f;
            _canvas.sortingOrder = -10000;

            var scaler = _backdropGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            var imgGo = new GameObject("BgImage", typeof(RectTransform), typeof(Image));
            imgGo.transform.SetParent(_backdropGo.transform, false);
            var rt = imgGo.GetComponent<RectTransform>();
            UiFactory.Stretch(rt);
            var img = imgGo.GetComponent<Image>();
            img.sprite = bgSprite;
            img.preserveAspect = false;
            img.color = Color.white;
            img.raycastTarget = false;

            _backdropGo.SetActive(gameObject.activeInHierarchy);
        }

        private void OnEnable()
        {
            if (_backdropGo == null) return;
            if (_canvas != null && _canvas.worldCamera == null)
                _canvas.worldCamera = Camera.main;
            _backdropGo.SetActive(true);
        }

        private void LateUpdate()
        {
            if (_canvas != null && _canvas.worldCamera == null)
            {
                var cam = Camera.main;
                if (cam != null) _canvas.worldCamera = cam;
            }
        }

        private void OnDisable()
        {
            if (_backdropGo != null) _backdropGo.SetActive(false);
        }

        private void OnDestroy()
        {
            if (_backdropGo != null) Destroy(_backdropGo);
        }
    }
}
