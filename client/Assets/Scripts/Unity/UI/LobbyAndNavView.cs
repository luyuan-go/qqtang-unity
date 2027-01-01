using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    public enum MainTab
    {
        Lobby,
        Inventory,
        Shop,
        ForgeEgg,
        Pets,
        Social
    }

    /// <summary>
    /// Top persistent Daoist navigation bar + Lobby screen (rooms, filters, create/password modals, online players, lobby chat).
    /// </summary>
    public sealed class LobbyAndNavView
    {
        private readonly UiContext _ctx;
        public readonly RectTransform ShellRoot;
        public readonly RectTransform ContentArea;
        private readonly RectTransform _lobbyRoot;
        private readonly Image[] _filterImages = new Image[5];
        private readonly Text[] _filterTexts = new Text[5];
        private readonly int[] _filterValues = new int[5];
        private readonly Sprite _spFilterOn;
        private readonly Sprite _spFilterOff;
        private readonly Sprite _spTabOn;
        private readonly Sprite _spTabOff;
        private readonly Sprite _spNavPill;

        // Top nav controls
        private readonly Text _profileText;
        private readonly Text _moneyText;
        private readonly Text _pingText;
        private int _lastLobbyPingMs = int.MinValue;
        private readonly Dictionary<MainTab, Button> _tabButtons = new Dictionary<MainTab, Button>();

        // Lobby controls
        private readonly RectTransform _roomListContent;
        private readonly RectTransform _playerListContent;
        private readonly RectTransform _chatContent;
        private int _lastLobbyChatRevision = -1;
        private readonly InputField _chatInput;
        private readonly Toggle _bugleToggle;
        private readonly Text _whisperTargetText;
        private uint _whisperTargetUin;
        private readonly Text _roomCountText;
        private readonly Text _playerCountText;
        private int _modeFilter = -1; // -1 = all

        // Modals
        private readonly RectTransform _profileModal;
        private readonly Text _profileBodyText;
        private readonly RectTransform _compProgFill;
        private readonly RectTransform _advProgFill;
        private readonly RectTransform _createModal;
        private readonly InputField _createNameInput;
        private readonly InputField _createPwdInput;
        private readonly Toggle _createFreeToggle;
        private RoomGameType _createGameType = RoomGameType.CompetitiveNoItem;
        private readonly Text _createTypeLabel;

        private readonly RectTransform _pwdModal;
        private readonly InputField _enterPwdInput;
        private ushort _pendingPasswordRoomId;
        private string _pendingPasswordRoomName;

        private readonly RectTransform _settingsModal;
        private readonly Slider _masterSlider;
        private readonly Slider _bgmSlider;
        private readonly Slider _sfxSlider;
        private readonly Slider _zoomSlider;
        private readonly Toggle _muteToggle;
        private readonly Toggle _touchToggle;
        private readonly Text _artStatsText;

        public Action<MainTab> OnTabSelected;

        public LobbyAndNavView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            ShellRoot = UiFactory.CreatePanel(parent, "MainShell", UiFactory.BgInkDeep);
            UiFactory.Stretch(ShellRoot);
            UiFactory.AttachBackdropImage(ShellRoot, _ctx.Art.GetLobbyRoomBgSprite(), scrimAlpha: 0.14f);

            var safeRoot = UiFactory.CreateEmpty(ShellRoot, "SafeRoot");
            UiFactory.Stretch(safeRoot);
            safeRoot.gameObject.AddComponent<SafeAreaFitter>();

            // Top bar (64px height, Daoist Xuan-paper & jade navigation strip)
            var topBar = UiFactory.CreatePanel(safeRoot, "TopNavBar", UiFactory.BgSlateCard, UiFactory.BorderGold);
            topBar.anchorMin = new Vector2(0f, 1f);
            topBar.anchorMax = new Vector2(1f, 1f);
            topBar.pivot = new Vector2(0.5f, 1f);
            topBar.sizeDelta = new Vector2(0f, 64f);
            UiFactory.AddHLayout(topBar.gameObject, 6f, 16, 8);

            // 1:1 preview-04 nav strip: brand plaque on the left, plain jade stretched to the right
            Sprite navSp = _ctx.Art.GetSlicedUiSprite("ui/v6/lobby_navbar", new Vector4(212f, 4f, 12f, 4f));
            if (navSp != null)
            {
                var navImg = topBar.GetComponent<Image>();
                navImg.sprite = navSp;
                navImg.type = Image.Type.Sliced;
                navImg.pixelsPerUnitMultiplier = 72f / 64f;
                navImg.color = Color.white;
                var navOutline = topBar.GetComponent<Outline>();
                if (navOutline != null) navOutline.enabled = false;
            }
            _spTabOn = _ctx.Art.GetUiIconSprite("ui/v6/lobby_tab_on");
            _spTabOff = _ctx.Art.GetUiIconSprite("ui/v6/lobby_tab_off");
            _spNavPill = _ctx.Art.GetUiIconSprite("ui/v6/lobby_nav_pill");

            var brandPlaque = UiFactory.CreateEmpty(topBar, "BrandSpace");
            UiFactory.SetLayout(brandPlaque.gameObject, prefW: navSp != null ? 176f : 92f, prefH: 38f);
            if (navSp == null) UiFactory.CreateTitlePlaque(brandPlaque, "灵葫堂", 15, 38f);

            AddTabButton(topBar, MainTab.Lobby, "大厅", "ui/icons/rooms", 76f);
            AddTabButton(topBar, MainTab.Inventory, "背包", "ui/semantic/backpack", 76f);
            AddTabButton(topBar, MainTab.Shop, "商城", "ui/icons/shop", 76f);
            AddTabButton(topBar, MainTab.ForgeEgg, "锻造", "ui/semantic/forge", 76f);
            AddTabButton(topBar, MainTab.Pets, "灵宠", "ui/semantic/pet_card", 76f);
            AddTabButton(topBar, MainTab.Social, "社交", "ui/semantic/friends", 76f);

            var spacer = UiFactory.CreateEmpty(topBar, "Spacer");
            UiFactory.SetLayout(spacer.gameObject, flexW: 1f);

            _profileText = UiFactory.CreateText(topBar, "未登录", 12, UiFactory.TextLight, TextAnchor.MiddleRight, FontStyle.Bold);
            UiFactory.SetLayout(_profileText.gameObject, prefW: 132f, prefH: 40f);

            Sprite coinIcon = _ctx.Art?.GetUiIconSprite("ui/icons/sugar_coin");
            if (coinIcon != null)
            {
                var cGo = new GameObject("SugarCoinIcon", typeof(RectTransform), typeof(Image));
                cGo.transform.SetParent(topBar, false);
                var cImg = cGo.GetComponent<Image>();
                cImg.sprite = coinIcon;
                cImg.preserveAspect = true;
                cImg.raycastTarget = false;
                UiFactory.SetLayout(cGo, prefW: 20f, prefH: 20f);
            }
            _moneyText = UiFactory.CreateText(topBar, "糖币: 0", 13, UiFactory.AccentGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.SetLayout(_moneyText.gameObject, prefW: 84f, prefH: 40f);

            _pingText = UiFactory.CreateText(topBar, "延迟 --", 11, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(_pingText.gameObject, prefW: 58f, prefH: 32f);

            UiFactory.CreateButton(topBar, "庆典活动", () => ActivityWorkshopModalView.Open(_ctx, inRoom: false, onOpenShopPass: () => OnTabSelected?.Invoke(MainTab.Shop)), UiFactory.AccentGold, UiFactory.TextInk, fontSize: 12, width: 72f, height: 32f);
            SkinNavPill(UiFactory.CreateButton(topBar, "战绩", OpenProfileModal, UiFactory.AccentCeladon, fontSize: 12, width: 52f, height: 32f));
            SkinNavPill(UiFactory.CreateButton(topBar, "设置", OpenSettingsModal, UiFactory.AccentMuted, fontSize: 12, width: 52f, height: 32f));
            SkinNavPill(UiFactory.CreateButton(topBar, "注销", () => _ctx.App.RequestLogout(), UiFactory.AccentDanger, fontSize: 12, width: 52f, height: 32f));
            if (navSp != null)
            {
                _profileText.color = UiFactory.TextOnDark;
                _moneyText.color = UiFactory.GoldOnDark;
                _pingText.color = new Color(0.72f, 0.92f, 0.80f, 1f);
            }

            // Content area below top bar
            ContentArea = UiFactory.CreateEmpty(safeRoot, "ContentArea");
            UiFactory.Stretch(ContentArea, 10f, 10f, 10f, 70f);

            // Lobby page: 1:1 same-source stage of preview-04 (rows 72..944), fit inside the content area at 1680:872
            _lobbyRoot = UiFactory.CreateEmpty(ContentArea, "LobbyRoot");
            UiFactory.Stretch(_lobbyRoot, -10f, -10f, -10f, -6f);
            var stage = UiFactory.CreateEmpty(_lobbyRoot, "LobbyStage");
            stage.anchorMin = stage.anchorMax = stage.pivot = new Vector2(0.5f, 0.5f);
            var fitter = stage.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.FitInParent;
            fitter.aspectRatio = 1680f / 872f;
            var shellImg = stage.gameObject.AddComponent<Image>();
            shellImg.sprite = _ctx.Art.GetUiIconSprite("ui/v6/lobby_shell");
            shellImg.color = shellImg.sprite != null ? Color.white : UiFactory.BgSlateCard;
            shellImg.raycastTarget = false;

            _spFilterOn = _ctx.Art.GetUiIconSprite("ui/v6/lobby_filter_on");
            _spFilterOff = _ctx.Art.GetUiIconSprite("ui/v6/lobby_filter_off");
            (string label, int filter)[] filters = { ("全部", -1), ("竞技场", 0), ("道具场", 1), ("探险", 2), ("聊天室", 4) };
            for (int i = 0; i < filters.Length; i++)
            {
                int f = filters[i].filter;
                var fb = StageButton(stage, $"Filter_{f}", _spFilterOff, UiFactory.AccentMuted, () => { _modeFilter = f; Refresh(); });
                StageRect(fb, 98f + i * 148f, 212f, 140f, 51f);
                _filterImages[i] = fb.GetComponent<Image>();
                _filterTexts[i] = StageLabel(fb, filters[i].label, 17, UiFactory.TextInk);
                _filterValues[i] = f;
            }

            _roomCountText = UiFactory.CreateText(stage, "在线房间 0", 20, new Color(0.10f, 0.24f, 0.16f, 1f), TextAnchor.MiddleRight, FontStyle.Bold);
            _roomCountText.font = UiFactory.TitleFont;
            StageRect(_roomCountText.rectTransform, 840f, 212f, 210f, 51f);
            var refreshBtn = StageButton(stage, "Refresh", _ctx.Art.GetUiIconSprite("ui/v6/lobby_nav_pill"), UiFactory.AccentCeladon, () => _ctx.App.RequestRefreshLobby());
            StageRect(refreshBtn, 1058f, 218f, 70f, 40f);
            StageLabel(refreshBtn, "刷新", 13, UiFactory.TextOnDark);

            var roomVp = StageScroll(stage, "RoomScroll", 92f, 278f, 1036f, 540f, out _roomListContent, vertical: false);
            var grid = _roomListContent.gameObject.AddComponent<GridLayoutGroup>();
            grid.spacing = new Vector2(8f, 7f);
            grid.padding = new RectOffset(4, 4, 4, 4);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 2;
            var gf = _roomListContent.gameObject.AddComponent<GridFit>();
            gf.MinCellWidth = 300f;
            gf.HeightPerWidth = 174f / 507f;

            var quick = StageButton(stage, "QuickJoin", _ctx.Art.GetUiIconSprite("ui/v6/lobby_btn_quick"), UiFactory.AccentVermilion,
                () => _ctx.App.RequestQuickJoin(RoomGameType.CompetitiveNoItem));
            StageRect(quick, 102f, 826f, 340f, 78f);
            StageLabel(quick, "快速加入", 26, new Color(1.00f, 0.95f, 0.80f, 1f), shadow: true);
            var create = StageButton(stage, "CreateRoom", _ctx.Art.GetUiIconSprite("ui/v6/lobby_btn_create"), UiFactory.AccentCeladon, OpenCreateModal);
            StageRect(create, 452f, 826f, 330f, 78f);
            StageLabel(create, "创建房间", 26, new Color(1.00f, 0.95f, 0.80f, 1f), shadow: true);
            var gallery = StageButton(stage, "HeroGallery", _ctx.Art.GetUiIconSprite("ui/v6/lobby_btn_gallery"), UiFactory.BgSlateCard,
                () => HeroGalleryModalView.Open(_ctx, _ctx.Store.GameInfo?.RoleId ?? 1, (rid, slug) => _ctx.Art.LocalHeroSkinSlug = slug));
            StageRect(gallery, 795f, 826f, 327f, 78f);
            StageLabel(gallery, "45英雄图鉴", 26, new Color(0.28f, 0.17f, 0.05f, 1f));

            _playerCountText = UiFactory.CreateText(stage, "在线道友 · 0", 22, new Color(1.00f, 0.94f, 0.72f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _playerCountText.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(_playerCountText.gameObject, new Color(0f, 0f, 0f, 0.7f));
            StageRect(_playerCountText.rectTransform, 1290f, 150f, 225f, 48f);
            StageScroll(stage, "PlayerScroll", 1196f, 198f, 408f, 307f, out _playerListContent, vertical: true, spacing: 2f);

            StageScroll(stage, "ChatScroll", 1205f, 592f, 393f, 200f, out _chatContent, vertical: true, spacing: 3f);
            var chatHdr = UiFactory.CreateEmpty(stage, "ChatHdr");
            StageRect(chatHdr, 1205f, 796f, 393f, 34f);
            UiFactory.AddHLayout(chatHdr.gameObject, 6f, 0, 0);
            _whisperTargetText = UiFactory.CreateText(chatHdr, "公屏", 11, UiFactory.AccentCeladon, TextAnchor.MiddleLeft);
            UiFactory.SetLayout(_whisperTargetText.gameObject, flexW: 1f, prefH: 22f);
            UiFactory.CreateButton(chatHdr, "公屏", () => SetWhisperTarget(0, null), UiFactory.AccentMuted, fontSize: 10, width: 38f, height: 20f);
            _bugleToggle = UiFactory.CreateToggle(chatHdr, "小喇叭", false, height: 22f);
            UiFactory.SetLayout(_bugleToggle.gameObject, prefW: 72f, prefH: 22f);

            var inputBg = StageImage(stage, "ChatInputBg", _ctx.Art.GetUiIconSprite("ui/v6/lobby_chat_input"), UiFactory.BgSlateLight);
            StageRect(inputBg, 1203f, 836f, 287f, 52f);
            _chatInput = UiFactory.CreateInputField(inputBg, "输入大厅消息...", height: 32f);
            var inputRt = (RectTransform)_chatInput.transform;
            UiFactory.Stretch(inputRt, 8f, 6f, 8f, 6f);
            var inputBgImg = _chatInput.GetComponent<Image>();
            if (inputBgImg != null) inputBgImg.color = new Color(1f, 1f, 1f, 0f);
            var send = StageButton(stage, "Send", _ctx.Art.GetUiIconSprite("ui/v6/lobby_send_btn"), UiFactory.AccentCeladon, SendLobbyChat);
            StageRect(send, 1495f, 833f, 102f, 55f);
            StageLabel(send, "发送", 18, new Color(1.00f, 0.95f, 0.80f, 1f), shadow: true);

            // Create Room Modal
            _createModal = UiFactory.CreatePanel(ShellRoot, "CreateRoomModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_createModal);
            var cCard = UiFactory.CreatePanel(_createModal, "Card", UiFactory.BgSlateCard, UiFactory.AccentGold);
            cCard.anchorMin = cCard.anchorMax = cCard.pivot = new Vector2(0.5f, 0.5f);
            cCard.sizeDelta = new Vector2(440f, 310f);
            UiFactory.AddVLayout(cCard.gameObject, 10f, 20, 18);

            var cmTitle = UiFactory.CreateText(cCard, "创建新房间", 18, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(cmTitle.gameObject, prefH: 28f);
            _createNameInput = UiFactory.CreateInputField(cCard, "房间名称", "灵葫演武场");
            _createPwdInput = UiFactory.CreateInputField(cCard, "房间密码（留空则无密码）", "");
            _createFreeToggle = UiFactory.CreateToggle(cCard, "开启自由组队模式 (Free Rule)", false);

            var typeRow = UiFactory.CreateEmpty(cCard, "TypeRow");
            UiFactory.AddHLayout(typeRow.gameObject, 6f, 0, 0);
            UiFactory.SetLayout(typeRow.gameObject, prefH: 32f);
            _createTypeLabel = UiFactory.CreateText(typeRow, "模式: 竞技场", 14, UiFactory.TextLight);
            UiFactory.SetLayout(_createTypeLabel.gameObject, flexW: 1f, prefH: 30f);
            UiFactory.CreateButton(typeRow, "竞技", () => SetCreateType(RoomGameType.CompetitiveNoItem, "竞技场"), UiFactory.AccentMuted, fontSize: 12, width: 52f, height: 28f);
            UiFactory.CreateButton(typeRow, "道具", () => SetCreateType(RoomGameType.CompetitiveItem, "道具场"), UiFactory.AccentMuted, fontSize: 12, width: 52f, height: 28f);
            UiFactory.CreateButton(typeRow, "探险", () => SetCreateType(RoomGameType.Adventure, "探险场"), UiFactory.AccentMuted, fontSize: 12, width: 52f, height: 28f);
            UiFactory.CreateButton(typeRow, "聊天", () => SetCreateType(RoomGameType.Chat, "聊天室"), UiFactory.AccentMuted, fontSize: 12, width: 52f, height: 28f);

            var cmBtns = UiFactory.CreateEmpty(cCard, "Btns");
            UiFactory.AddHLayout(cmBtns.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(cmBtns.gameObject, prefH: 38f);
            UiFactory.CreateButton(cmBtns, "取消", () => _createModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 110f, height: 36f);
            UiFactory.CreateButton(cmBtns, "创建并进入", ConfirmCreateRoom, UiFactory.AccentVermilion, width: 140f, height: 36f);
            _createModal.gameObject.SetActive(false);

            // Password Prompt Modal
            _pwdModal = UiFactory.CreatePanel(ShellRoot, "PasswordModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_pwdModal);
            var pCard = UiFactory.CreatePanel(_pwdModal, "Card", UiFactory.BgSlateCard, UiFactory.AccentGold);
            pCard.anchorMin = pCard.anchorMax = pCard.pivot = new Vector2(0.5f, 0.5f);
            pCard.sizeDelta = new Vector2(360f, 180f);
            UiFactory.AddVLayout(pCard.gameObject, 12f, 20, 18);
            var pmTitle = UiFactory.CreateText(pCard, "请输入房间密码", 17, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(pmTitle.gameObject, prefH: 26f);
            _enterPwdInput = UiFactory.CreateInputField(pCard, "密码", "", password: true);
            var pmBtns = UiFactory.CreateEmpty(pCard, "Btns");
            UiFactory.AddHLayout(pmBtns.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(pmBtns.gameObject, prefH: 36f);
            UiFactory.CreateButton(pmBtns, "取消", () => _pwdModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 100f, height: 34f);
            UiFactory.CreateButton(pmBtns, "进入", ConfirmPasswordEnter, UiFactory.AccentCeladon, width: 120f, height: 34f);
            _pwdModal.gameObject.SetActive(false);

            // Settings / Audio / Camera / Touch / Art Stats / Controls Modal
            _settingsModal = UiFactory.CreatePanel(ShellRoot, "SettingsModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_settingsModal);
            var sCard = UiFactory.CreateWindowFrame(_settingsModal, "Card");
            sCard.anchorMin = sCard.anchorMax = sCard.pivot = new Vector2(0.5f, 0.5f);
            sCard.sizeDelta = new Vector2(520f, 478f);
            UiFactory.AddVLayout(sCard.gameObject, 9f, 30, 24);

            UiFactory.CreateTitlePlaque(sCard, "客户端设置 · 音画与三端操作", 16, 38f);

            _masterSlider = UiFactory.CreateSlider(sCard, "主音量", 0f, 1f, 0.85f, _ => PushSettings());
            _bgmSlider = UiFactory.CreateSlider(sCard, "背景音乐", 0f, 1f, 0.38f, _ => PushSettings());
            _sfxSlider = UiFactory.CreateSlider(sCard, "音效音量", 0f, 1f, 0.72f, _ => PushSettings());
            _zoomSlider = UiFactory.CreateSlider(sCard, "镜头缩放", 0.75f, 1.30f, 1.0f, _ => PushSettings());
            _muteToggle = UiFactory.CreateToggle(sCard, "全局静音 (Mute)", false, _ => PushSettings());
            _touchToggle = UiFactory.CreateToggle(sCard, "始终显示移动端触控摇杆与放泡键（PC 也可预览）", false, _ => PushSettings());
            UiFactory.CreateToggle(sCard, "经典显示：对局里所有人都用默认外观（下一局生效）", _ctx.App.ClassicDisplay, _ctx.App.SetClassicDisplay);

            _artStatsText = UiFactory.CreateText(sCard, "美术资源统计: 统计中...", 12, UiFactory.AccentCeladon);
            UiFactory.SetLayout(_artStatsText.gameObject, prefH: 22f);

            var guide = UiFactory.CreateText(sCard,
                "操作键位：WASD/方向键 移动 | Space/J 放泡 | 1 扎针 | 2 陷阱 | 3 香蕉 | 4 胶水 | 5 飞镖/斧 | 6 遥控 | F 绝技/战备 | C 取消 | E 表情 | Enter 聊天 | Esc 菜单",
                12, UiFactory.TextSubtle);
            UiFactory.SetLayout(guide.gameObject, prefH: 38f);

            var smBtns = UiFactory.CreateEmpty(sCard, "Btns");
            UiFactory.AddHLayout(smBtns.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(smBtns.gameObject, prefH: 36f);
            UiFactory.CreateButton(smBtns, "完成并关闭", () => _settingsModal.gameObject.SetActive(false), UiFactory.AccentCeladon, width: 140f, height: 34f);
            _settingsModal.gameObject.SetActive(false);

            // Career / Rank Progression Profile Modal
            _profileModal = UiFactory.CreatePanel(ShellRoot, "ProfileModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_profileModal);
            var profCard = UiFactory.CreatePanel(_profileModal, "Card", UiFactory.BgSlateCard, UiFactory.AccentGold);
            profCard.anchorMin = profCard.anchorMax = profCard.pivot = new Vector2(0.5f, 0.5f);
            profCard.sizeDelta = new Vector2(520f, 400f);
            UiFactory.AddVLayout(profCard.gameObject, 10f, 22, 18);

            var pHdr = UiFactory.CreateText(profCard, "道友生涯与段位档案", 20, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(pHdr.gameObject, prefH: 30f);

            _profileBodyText = UiFactory.CreateText(profCard, "", 14, UiFactory.TextLight, TextAnchor.UpperLeft);
            UiFactory.SetLayout(_profileBodyText.gameObject, flexH: 1f);

            var cBarBg = UiFactory.CreatePanel(profCard, "CompBarBg", new Color(0.06f, 0.10f, 0.14f, 1f), UiFactory.BorderGold);
            UiFactory.SetLayout(cBarBg.gameObject, prefH: 16f);
            _compProgFill = UiFactory.CreatePanel(cBarBg, "Fill", UiFactory.AccentGold);
            _compProgFill.anchorMin = Vector2.zero;
            _compProgFill.anchorMax = new Vector2(0.5f, 1f);
            _compProgFill.offsetMin = _compProgFill.offsetMax = Vector2.zero;

            var aBarBg = UiFactory.CreatePanel(profCard, "AdvBarBg", new Color(0.06f, 0.10f, 0.14f, 1f), UiFactory.BorderSubtle);
            UiFactory.SetLayout(aBarBg.gameObject, prefH: 14f);
            _advProgFill = UiFactory.CreatePanel(aBarBg, "Fill", UiFactory.AccentCeladon);
            _advProgFill.anchorMin = Vector2.zero;
            _advProgFill.anchorMax = new Vector2(0.2f, 1f);
            _advProgFill.offsetMin = _advProgFill.offsetMax = Vector2.zero;

            var pBtns = UiFactory.CreateEmpty(profCard, "Btns");
            UiFactory.AddHLayout(pBtns.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(pBtns.gameObject, prefH: 36f);
            UiFactory.CreateButton(pBtns, "关闭档案", () => _profileModal.gameObject.SetActive(false), UiFactory.AccentCeladon, width: 130f, height: 34f);
            _profileModal.gameObject.SetActive(false);
#if UNITY_EDITOR || UNITY_STANDALONE
            // Dev-only 1:1 screenshot check of the lobby with sample rooms: -preview-lobby
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-preview-lobby") >= 0)
                new GameObject("LobbyPreviewHook").AddComponent<LobbyPreviewHook>().View = this;
#endif
        }

        internal void ShowPreviewSamples()
        {
            var s = _ctx.Store;
            (ushort id, string name, ushort map, byte cur, byte cap, RoomGameType type, bool waiting)[] rooms =
            {
                (101, "春日中国城开黑", 201, 5, 8, RoomGameType.CompetitiveNoItem, true),
                (102, "水乡荷塘速战", 1, 3, 8, RoomGameType.CompetitiveItem, true),
                (103, "大圣归来娱乐房", 501, 6, 8, RoomGameType.CompetitiveItem, true),
                (104, "三国群英乱斗", 1402, 4, 8, RoomGameType.CompetitiveNoItem, false),
                (105, "新手友好随时停", 101, 2, 8, RoomGameType.CompetitiveNoItem, true),
                (106, "秘境夹宝组队", 1101, 3, 4, RoomGameType.Adventure, true),
            };
            s.Rooms.Clear();
            foreach (var r in rooms)
                s.Rooms.Add(new RoomListEntryData { RoomId = r.id, Name = r.name, MapId = r.map, CurrentPlayers = r.cur, Capacity = r.cap, GameType = r.type, RoomFlag = r.waiting ? RoomListFlag.Preparing : 0 });
            s.OnlinePlayers.Clear();
            (uint uin, string nick, byte role)[] players = { (1000001, "毛毛", 1), (1000002, "阿莎", 2), (1000003, "小悟空", 15), (1000004, "哪吒", 10) };
            foreach (var p in players)
                s.OnlinePlayers.Add(new PlayerListEntryData { Uin = p.uin, Nickname = p.nick, GameInfo = new GameInfoData { RoleId = p.role, Degree = 12 } });
            SetShellVisible(true);
            SetActiveTabHighlight(MainTab.Lobby);
            Refresh();
        }

        private sealed class LobbyPreviewHook : MonoBehaviour
        {
            [NonSerialized] public LobbyAndNavView View;
            private float _t;

            private void Update()
            {
                _t += Time.unscaledDeltaTime;
                if (_t < 2f || View == null) return;
                var login = GameObject.Find("LoginPanel");
                if (login != null) login.SetActive(false);
                View.ShowPreviewSamples();
                Destroy(gameObject);
            }
        }

        private void OpenProfileModal()
        {
            var s = _ctx.Store;
            var g = s.GameInfo ?? new GameInfoData();
            var comp = StaticCatalogs.GetCompetitiveRankInfo(g.Point);
            var adv = StaticCatalogs.GetAdventureRankInfo(g.ExtPoint);
            uint total = g.WinNum + g.LossNum + g.EqualNum;
            float winRate = total > 0 ? (g.WinNum * 100f / total) : 0f;
            string kinStr = s.KinBase != null ? $"{s.KinBase.Name} (族徽#{s.KinBase.FlagId})" : "未加入家族";
            string spouseStr = s.Marriage != null && s.Marriage.IsMarried ? $"{s.Marriage.SpouseNickname} (甜蜜度 {s.Marriage.Loyalty})" : "单身逍遥";

            _profileBodyText.text =
                $"昵称：{s.Nickname}    账号 UIN：{s.Uin}\n" +
                $"竞技段位：{comp.title} (Lv.{comp.degree}/180)\n" +
                $"竞技积分：{g.Point} / {comp.nextPoints}  ({Mathf.RoundToInt(comp.progress * 100f)}%)\n" +
                $"探险等级：Lv.{adv.level}/30  (探险经验 {g.ExtPoint} / {adv.nextPoints})\n" +
                $"竞技战绩：{g.WinNum} 胜 / {g.LossNum} 负 / {g.EqualNum} 平  (胜率 {winRate:F1}%)\n" +
                $"探险战绩：{g.ExtWinNum} 胜 / {g.ExtLossNum} 负 / {g.ExtEqualNum} 平\n" +
                $"糖币余额：{g.Money}    荣誉点：{s.Honor}    背包物品：{s.Inventory.Count} 件\n" +
                $"所属仙门：{kinStr}    结缘道侣：{spouseStr}\n" +
                $"下方双进度条：金条=竞技段位进度，青条=探险等级进度";

            _compProgFill.anchorMax = new Vector2(Mathf.Clamp01(comp.progress), 1f);
            _advProgFill.anchorMax = new Vector2(Mathf.Clamp01(adv.progress), 1f);
            _profileModal.gameObject.SetActive(true);
        }

        private void OpenSettingsModal()
        {
            var stats = _ctx.Art.GetLoadedSourceStats();
            _artStatsText.text = $"已加载美术源：道风重制 {stats.daoist} | 原版兜底 {stats.original} | 程序渲染 {stats.procedural}";
            _settingsModal.gameObject.SetActive(true);
        }

        public void ApplySavedSettings(float master, float bgm, float sfx, bool muted, float zoom, bool forceTouch = false)
        {
            if (_masterSlider != null) _masterSlider.SetValueWithoutNotify(master);
            if (_bgmSlider != null) _bgmSlider.SetValueWithoutNotify(bgm);
            if (_sfxSlider != null) _sfxSlider.SetValueWithoutNotify(sfx);
            if (_zoomSlider != null) _zoomSlider.SetValueWithoutNotify(zoom);
            if (_muteToggle != null) _muteToggle.SetIsOnWithoutNotify(muted);
            if (_touchToggle != null) _touchToggle.SetIsOnWithoutNotify(forceTouch);
        }

        private void PushSettings()
        {
            if (_masterSlider == null || _bgmSlider == null || _sfxSlider == null || _zoomSlider == null || _muteToggle == null) return;
            bool forceTouch = _touchToggle != null && _touchToggle.isOn;
            _ctx.App.ApplySettings(_masterSlider.value, _bgmSlider.value, _sfxSlider.value, _muteToggle.isOn, _zoomSlider.value, forceTouch);
        }

        private void AddTabButton(Transform parent, MainTab tab, string label, string iconKey, float width)
        {
            var btn = UiFactory.CreateTabButton(parent, label, iconKey, () => OnTabSelected?.Invoke(tab), width, 38f);
            _tabButtons[tab] = btn;
        }

        public void SetActiveTabHighlight(MainTab active)
        {
            foreach (var kv in _tabButtons)
            {
                UiFactory.ApplyTabVisual(kv.Value, kv.Key == active);
                if (_spTabOn == null || _spTabOff == null) continue;
                var img = kv.Value.GetComponent<Image>();
                img.sprite = kv.Key == active ? _spTabOn : _spTabOff;
                img.type = Image.Type.Simple;
                img.color = Color.white;
                var lbl = kv.Value.GetComponentInChildren<Text>(true);
                if (lbl != null) lbl.color = kv.Key == active ? new Color(1.00f, 0.94f, 0.72f, 1f) : new Color(0.24f, 0.14f, 0.05f, 1f);
            }
            _lobbyRoot.gameObject.SetActive(active == MainTab.Lobby);
        }

        private void SkinNavPill(Button b)
        {
            if (_spNavPill == null || b == null) return;
            var img = b.GetComponent<Image>();
            img.sprite = _spNavPill;
            img.type = Image.Type.Simple;
            img.color = Color.white;
            var lbl = b.GetComponentInChildren<Text>(true);
            if (lbl != null) lbl.color = new Color(1.00f, 0.94f, 0.76f, 1f);
        }

        public void SetShellVisible(bool visible) => ShellRoot.gameObject.SetActive(visible);

        public void RefreshTopBar()
        {
            var s = _ctx.Store;
            string rank = StaticCatalogs.GetRankTitle(s.GameInfo?.Degree ?? 1);
            _profileText.text = $"{s.Nickname} ({s.Uin}) | {rank}";
            _moneyText.text = $"糖币: {s.GameInfo?.Money ?? 0}";
            _tabButtons[MainTab.Shop].GetComponentInChildren<Text>(true).text = "商城" + CommerceView.PassDot(s);
            int rtt = _ctx.Session != null ? _ctx.Session.LastHelloRttMs : -1;
            if (rtt != _lastLobbyPingMs && _pingText != null)
            {
                _lastLobbyPingMs = rtt;
                if (rtt < 0)
                {
                    _pingText.text = "延迟 --";
                    _pingText.color = UiFactory.TextSubtle;
                }
                else
                {
                    _pingText.text = $"{rtt}ms";
                    _pingText.color = rtt <= 60 ? UiFactory.AccentCeladon : (rtt <= 140 ? UiFactory.AccentGold : UiFactory.AccentDanger);
                }
            }
        }

        public void Refresh()
        {
            RefreshTopBar();
            var s = _ctx.Store;

            // Rooms: 2-column cards (1:1 preview-04 lobby_card / lobby_tag / map thumbnail)
            for (int i = 0; i < _filterImages.Length; i++)
            {
                bool on = _filterValues[i] == _modeFilter;
                if (_filterImages[i] != null && _spFilterOn != null) _filterImages[i].sprite = on ? _spFilterOn : _spFilterOff;
                if (_filterTexts[i] != null) _filterTexts[i].color = on ? new Color(1.00f, 0.94f, 0.72f, 1f) : UiFactory.TextInk;
            }
            UiFactory.ClearChildren(_roomListContent);
            int shownRooms = 0;
            Sprite cardSp = _ctx.Art.GetUiIconSprite("ui/v6/lobby_card");
            Sprite tagSp = _ctx.Art.GetUiIconSprite("ui/v6/lobby_tag");
            Sprite peopleSp = _ctx.Art.GetUiIconSprite("ui/v6/lobby_people_icon");
            Sprite lockSp = _ctx.Art.GetUiIconSprite("ui/v3/icons/lock");
            foreach (var room in s.Rooms)
            {
                if (_modeFilter >= 0 && (int)room.GameType != _modeFilter) continue;
                shownRooms++;
                bool preparing = (room.RoomFlag & RoomListFlag.Preparing) != 0;
                bool hasPwd = (room.RoomFlag & RoomListFlag.Password) != 0;
                bool freeRule = (room.RoomFlag & RoomListFlag.FreeRule) != 0;
                var capturedRoom = room;

                var card = StageButton(_roomListContent, $"Room_{room.RoomId}", cardSp, UiFactory.BgSlateLight, () => OnClickRoom(capturedRoom));
                card.GetComponent<Button>().interactable = preparing;

                var thumb = StageImage(card, "Thumb", _ctx.Art.GetMapThumbSprite(room.MapId), new Color(0.82f, 0.86f, 0.78f, 1f));
                LocalRect(thumb, 507f, 174f, 20f, 20f, 248f, 134f);
                if (hasPwd && lockSp != null)
                {
                    var lk = StageImage(card, "Lock", lockSp, Color.white);
                    LocalRect(lk, 507f, 174f, 232f, 24f, 32f, 32f);
                }

                var title = UiFactory.CreateText(card, $"#{room.RoomId} {room.Name}", 16, new Color(0.16f, 0.10f, 0.04f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
                title.font = UiFactory.TitleFont;
                title.horizontalOverflow = HorizontalWrapMode.Overflow;
                LocalRect(title.rectTransform, 507f, 174f, 284f, 14f, 216f, 42f);

                var tag = StageImage(card, "Tag", tagSp, UiFactory.AccentCeladon);
                LocalRect(tag, 507f, 174f, 289f, 65f, 138f, 38f);
                var tagTxt = UiFactory.CreateText(tag, ModeLabel(room.GameType) + (freeRule ? "·自由" : ""), 12, new Color(1.00f, 0.95f, 0.80f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
                UiFactory.Stretch(tagTxt.rectTransform, 6f, 0f, 6f, 0f);

                var ppl = StageImage(card, "People", peopleSp, UiFactory.TextSubtle);
                LocalRect(ppl, 507f, 174f, 290f, 117f, 38f, 32f);
                var popTxt = UiFactory.CreateText(card, $"{room.CurrentPlayers}/{room.Capacity}  {(preparing ? "等待中" : "对战中")}", 15,
                    preparing ? new Color(0.08f, 0.44f, 0.26f, 1f) : new Color(0.10f, 0.30f, 0.70f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
                popTxt.font = UiFactory.TitleFont;
                LocalRect(popTxt.rectTransform, 507f, 174f, 334f, 112f, 168f, 42f);
            }
            if (shownRooms == 0)
            {
                var empty = UiFactory.CreateText(_roomListContent, "暂无符合条件的房间，点「创建房间」立刻开局！", 14, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                UiFactory.SetLayout(empty.gameObject, prefH: 48f);
            }
            _roomCountText.text = $"在线房间 {shownRooms}";

            // Online players: avatar ring + name + rank, whisper / add-friend
            UiFactory.ClearChildren(_playerListContent);
            _playerCountText.text = $"在线道友 · {s.OnlinePlayers.Count}";
            Sprite rowSp = _ctx.Art.GetUiIconSprite("ui/v6/lobby_player_row");
            Sprite ringSp = _ctx.Art.GetUiIconSprite("ui/v6/lobby_avatar_ring");
            foreach (var p in s.OnlinePlayers)
            {
                var row = StageImage(_playerListContent, $"Pl_{p.Uin}", rowSp, UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 52f);
                byte rid = p.GameInfo != null && p.GameInfo.RoleId > 0 ? p.GameInfo.RoleId : (byte)1;
                var av = StageImage(row, "Avatar", _ctx.Art.GetRoleAvatarSprite(rid), Color.white);
                av.GetComponent<Image>().preserveAspect = true;
                LocalRect(av, 400f, 75f, 16f, 6f, 62f, 62f);
                var ring = StageImage(row, "Ring", ringSp, new Color(0, 0, 0, 0));
                LocalRect(ring, 400f, 75f, 8f, -2f, 78f, 78f);

                var nameTxt = UiFactory.CreateText(row, p.Nickname, 15, p.Uin == s.Uin ? UiFactory.AccentGold : new Color(0.14f, 0.10f, 0.05f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
                nameTxt.font = UiFactory.TitleFont;
                LocalRect(nameTxt.rectTransform, 400f, 75f, 96f, 6f, 170f, 36f);
                var rankTxt = UiFactory.CreateText(row, StaticCatalogs.GetRankTitle(p.GameInfo?.Degree ?? 1), 11, UiFactory.TextSubtle, TextAnchor.MiddleLeft);
                LocalRect(rankTxt.rectTransform, 400f, 75f, 96f, 40f, 170f, 28f);

                if (p.Uin != s.Uin)
                {
                    uint target = p.Uin;
                    string tName = p.Nickname;
                    var w = UiFactory.CreateButton(row, "私聊", () => SetWhisperTarget(target, tName), UiFactory.AccentGold, UiFactory.TextInk, fontSize: 11, width: 42f, height: 24f);
                    LocalRect((RectTransform)w.transform, 400f, 75f, 268f, 20f, 60f, 34f);
                    var f = UiFactory.CreateButton(row, "+好友", () => _ctx.App.RequestAddFriend(target, "大厅结交道友"), UiFactory.AccentCeladon, fontSize: 11, width: 50f, height: 24f);
                    LocalRect((RectTransform)f.transform, 400f, 75f, 332f, 20f, 60f, 34f);
                }
            }

            // Lobby chat (revision-checked to avoid unnecessary ClearChildren on 6s lobby poll & fix 120-cap stall)
            if (s.LobbyChatRevision != _lastLobbyChatRevision)
            {
                _lastLobbyChatRevision = s.LobbyChatRevision;
                UiFactory.ClearChildren(_chatContent);
                foreach (var msg in s.LobbyChat)
                {
                    var line = UiFactory.CreateText(_chatContent, $"{msg.Sender}: {msg.Content}", 14,
                        msg.Highlight ? UiFactory.AccentGold : new Color(0.10f, 0.30f, 0.18f, 1f));
                    line.font = UiFactory.TitleFont;
                    line.horizontalOverflow = HorizontalWrapMode.Wrap;
                    UiFactory.SetLayout(line.gameObject, prefH: 22f);
                }
            }
        }

        // ---- 1:1 lobby stage helpers: rectangles are preview-04 pixels (page rows start at y = 72, page is 1680 x 872) ----

        private static void StageRect(RectTransform rt, float x, float y, float w, float h)
        {
            const float W = 1680f, H = 872f, top = 72f;
            rt.anchorMin = new Vector2(x / W, 1f - (y - top + h) / H);
            rt.anchorMax = new Vector2((x + w) / W, 1f - (y - top) / H);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private static void LocalRect(RectTransform rt, float pw, float ph, float x, float y, float w, float h)
        {
            rt.anchorMin = new Vector2(x / pw, 1f - (y + h) / ph);
            rt.anchorMax = new Vector2((x + w) / pw, 1f - y / ph);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private static RectTransform StageImage(Transform parent, string name, Sprite sprite, Color fallback)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.color = sprite != null ? Color.white : fallback;
            img.raycastTarget = false;
            return go.GetComponent<RectTransform>();
        }

        private static RectTransform StageButton(Transform parent, string name, Sprite sprite, Color fallback, Action onClick)
        {
            var rt = StageImage(parent, name, sprite, fallback);
            rt.GetComponent<Image>().raycastTarget = true;
            rt.gameObject.AddComponent<Button>().onClick.AddListener(() => onClick?.Invoke());
            rt.gameObject.AddComponent<PressFeel>();
            return rt;
        }

        private static Text StageLabel(RectTransform parent, string label, int size, Color color, bool shadow = false)
        {
            var t = UiFactory.CreateText(parent, label, size, color, TextAnchor.MiddleCenter, FontStyle.Bold);
            t.font = UiFactory.TitleFont;
            if (shadow) UiFactory.AddTextShadow(t.gameObject, new Color(0f, 0f, 0f, 0.7f));
            UiFactory.Stretch(t.rectTransform, 6f, 2f, 6f, 0f);
            return t;
        }

        private static RectTransform StageScroll(Transform stage, string name, float x, float y, float w, float h, out RectTransform content, bool vertical, float spacing = 4f)
        {
            var vp = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            vp.transform.SetParent(stage, false);
            var vpRt = vp.GetComponent<RectTransform>();
            StageRect(vpRt, x, y, w, h);
            vp.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.004f);
            var c = new GameObject("Content", typeof(RectTransform), typeof(ContentSizeFitter));
            c.transform.SetParent(vpRt, false);
            content = c.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.sizeDelta = Vector2.zero;
            if (vertical)
            {
                var v = c.AddComponent<VerticalLayoutGroup>();
                v.spacing = spacing;
                v.padding = new RectOffset(2, 2, 2, 2);
                v.childControlWidth = true;
                v.childControlHeight = true;
                v.childForceExpandWidth = true;
                v.childForceExpandHeight = false;
            }
            c.GetComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var sr = vp.GetComponent<ScrollRect>();
            sr.viewport = vpRt;
            sr.content = content;
            sr.horizontal = false;
            sr.movementType = ScrollRect.MovementType.Clamped;
            sr.scrollSensitivity = 24f;
            return vpRt;
        }

        private void OnClickRoom(RoomListEntryData room)
        {
            if ((room.RoomFlag & RoomListFlag.Password) != 0)
            {
                _pendingPasswordRoomId = room.RoomId;
                _pendingPasswordRoomName = room.Name;
                _enterPwdInput.text = string.Empty;
                _pwdModal.gameObject.SetActive(true);
            }
            else
            {
                _ctx.App.RequestEnterRoom(room.RoomId, room.Name, string.Empty);
            }
        }

        private void ConfirmPasswordEnter()
        {
            _pwdModal.gameObject.SetActive(false);
            _ctx.App.RequestEnterRoom(_pendingPasswordRoomId, _pendingPasswordRoomName, _enterPwdInput.text);
        }

        private void OpenCreateModal()
        {
            _createModal.gameObject.SetActive(true);
        }

        private void SetCreateType(RoomGameType type, string label)
        {
            _createGameType = type;
            _createTypeLabel.text = "模式: " + label;
        }

        private void ConfirmCreateRoom()
        {
            string name = string.IsNullOrWhiteSpace(_createNameInput.text) ? "灵葫演武场" : _createNameInput.text.Trim();
            string pwd = _createPwdInput.text.Trim();
            RoomPropertyFlag flag = RoomPropertyFlag.Standard;
            if (!string.IsNullOrEmpty(pwd)) flag |= RoomPropertyFlag.Password;
            if (_createFreeToggle.isOn) flag |= RoomPropertyFlag.FreeRule;
            _createModal.gameObject.SetActive(false);
            _ctx.App.RequestCreateRoom(name, flag, _createGameType, pwd);
        }

        private void SetWhisperTarget(uint targetUin, string name)
        {
            _whisperTargetUin = targetUin;
            if (_whisperTargetText != null)
                _whisperTargetText.text = targetUin > 0 ? $"私聊->{name}({targetUin})" : "公屏";
        }

        private void SendLobbyChat()
        {
            string text = _chatInput.text.Trim();
            if (string.IsNullOrEmpty(text)) return;
            _chatInput.text = string.Empty;
            if (_whisperTargetUin > 0)
                _ctx.App.RequestSendAcrossSectionChat(_whisperTargetUin, text);
            else
                _ctx.App.RequestSendLobbyChat(text, _bugleToggle.isOn);
        }

        public static string ModeLabel(RoomGameType t)
        {
            switch (t)
            {
                case RoomGameType.CompetitiveNoItem: return "竞技";
                case RoomGameType.CompetitiveItem: return "道具";
                case RoomGameType.Adventure: return "探险";
                case RoomGameType.CompetitiveLoot: return "夺宝";
                case RoomGameType.Chat: return "聊天";
                default: return "竞技";
            }
        }
    }
}
