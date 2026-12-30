using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Waiting Room screen: 8 seat cards, role picker, team bar, map picker modal (326 maps), room settings modal, special cards, and room chat.
    /// </summary>
    public sealed class RoomPanelView
    {
        private readonly UiContext _ctx;
        public readonly RectTransform Root;

        private readonly Text _roomTitleText;
        private readonly Text _mapLabelText;
        private readonly Image _mapThumbPreview;
        private readonly Button _selectMapBtn;
        private readonly Button _settingsBtn;
        private readonly Button _modeCycleBtn;
        private readonly Button _bgBtn;
        private readonly Button _primaryActionBtn;
        private readonly Text _primaryActionLabel;

        private readonly RectTransform _seatsGrid;
        private readonly SeatSlotView[] _seatSlots = new SeatSlotView[8];
        private readonly RectTransform _rolesRow;
        private readonly RectTransform _chatContent;
        private readonly InputField _chatInput;
        private readonly Text _cardsStatusText;
        private int _lastRoomChatRevision = -1;

        // Room theme: the room owner's worn background, shown to everyone behind the seat cards
        private readonly RectTransform _theme;
        private readonly Image _themeArt;
        private readonly Text _themeCaption;
        private readonly LayoutElement _seatsLayout;
        private readonly LayoutElement _controlsLayout;

        private sealed class SeatSlotView
        {
            public byte SeatId;
            public RectTransform Card;
            public Image CardBg;
            public Outline CardOutline;
            public Image NameCard;
            public GameObject OccupiedGroup;
            public Text TeamTag;
            public Text StateText;
            public Image Portrait;
            public Text NameText;
            public Text RoleText;
            public Text EmptyText;
            public Button ActionButton;
            public Text ActionLabel;
            public Image ActionBg;

            // Cached action state to avoid delegate/closure allocations on Refresh
            public bool IsKickAction;
            public ushort TargetPlayerId;
            public uint TargetUin;
            public bool NextLockState;
            public byte LastPortraitRoleId = 255;
            public byte LastPortraitTeamId = 255;
        }

        // Map picker modal
        private readonly RectTransform _mapModal;
        private readonly Text _mapModalTitle;
        private readonly InputField _mapSearchInput;
        private readonly RectTransform _mapFilterRow;
        private readonly RectTransform _mapListContent;
        private readonly Image _chatBgBanner;
        private string _mapFamilyFilter = string.Empty;

        // Room settings modal
        private readonly RectTransform _settingsModal;
        private readonly InputField _setNameInput;
        private readonly InputField _setPwdInput;
        private readonly Toggle _setFreeToggle;

        public RoomPanelView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            Root = UiFactory.CreatePanel(parent, "RoomPanel", UiFactory.BgInkDeep);
            UiFactory.Stretch(Root);
            UiFactory.AttachBackdropImage(Root, _ctx.Art.GetLobbyRoomBgSprite(), scrimAlpha: 0.14f);

            var safeWrap = UiFactory.CreateEmpty(Root, "SafeWrap");
            UiFactory.Stretch(safeWrap);
            safeWrap.gameObject.AddComponent<SafeAreaFitter>();
            UiFactory.AddVLayout(safeWrap.gameObject, 10f, 14, 12);

            // Header bar
            var header = UiFactory.CreatePanel(safeWrap, "RoomHeader", UiFactory.BgSlateCard, UiFactory.BorderGold);
            UiFactory.SetLayout(header.gameObject, prefH: 56f);
            UiFactory.AddHLayout(header.gameObject, 8f, 14, 8);

            _roomTitleText = UiFactory.CreateText(header, "房间 #0", 18, UiFactory.AccentGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.SetLayout(_roomTitleText.gameObject, flexW: 1f, prefH: 36f);

            _mapLabelText = UiFactory.CreateText(header, "地图: 中国城01 (201)", 14, UiFactory.TextLight, TextAnchor.MiddleRight);
            UiFactory.SetLayout(_mapLabelText.gameObject, prefW: 170f, prefH: 36f);
            var mtGo = new GameObject("MapThumb", typeof(RectTransform), typeof(Image));
            mtGo.transform.SetParent(header, false);
            _mapThumbPreview = mtGo.GetComponent<Image>();
            _mapThumbPreview.preserveAspect = true;
            UiFactory.SetLayout(mtGo, prefW: 48f, prefH: 38f);
            mtGo.SetActive(false);

            _selectMapBtn = UiFactory.CreateButton(header, "选地图", OpenMapModal, UiFactory.AccentCeladon, fontSize: 13, width: 76f, height: 34f);
            _modeCycleBtn = UiFactory.CreateButton(header, "切模式", CycleRoomMode, UiFactory.AccentMuted, fontSize: 13, width: 76f, height: 34f);
            _bgBtn = UiFactory.CreateButton(header, "换背景", () => _ctx.App.RequestCycleChatBackground(), UiFactory.AccentMuted, fontSize: 13, width: 76f, height: 34f);
            UiFactory.CreateButton(header, "庆典活动", () => ActivityWorkshopModalView.Open(_ctx, inRoom: true), UiFactory.AccentGold, UiFactory.TextInk, fontSize: 13, width: 76f, height: 34f);
            UiFactory.CreateButton(header, "藏宝室", () => _ctx.App.RequestEnterTreasureRoom(), UiFactory.AccentGold, UiFactory.TextInk, fontSize: 13, width: 72f, height: 34f);
            _settingsBtn = UiFactory.CreateButton(header, "设置", OpenSettingsModal, UiFactory.AccentMuted, fontSize: 13, width: 64f, height: 34f);
            UiFactory.CreateButton(header, "离开房间", () => _ctx.App.RequestLeaveRoom(), UiFactory.AccentDanger, fontSize: 13, width: 86f, height: 34f);

            // Middle content (Left = 8 seats + team/role/cards, Right = Room Chat)
            var body = UiFactory.CreateEmpty(safeWrap, "Body");
            UiFactory.SetLayout(body.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.AddHLayout(body.gameObject, 10f, 0, 0);

            var left = UiFactory.CreateEmpty(body, "Left");
            UiFactory.SetLayout(left.gameObject, flexW: 2.1f, flexH: 1f);
            UiFactory.AddVLayout(left.gameObject, 10f, 0, 0);

            // 8 Seats Grid (4 cols x 2 rows)
            var seatsWrap = UiFactory.CreatePanel(left, "SeatsWrap", UiFactory.BgSlateCard, UiFactory.BorderSubtle);
            _seatsLayout = UiFactory.SetLayout(seatsWrap.gameObject, flexW: 1f, prefH: 300f);
            _seatsGrid = seatsWrap;
            var grid = seatsWrap.gameObject.AddComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(182f, 132f);
            grid.spacing = new Vector2(10f, 10f);
            grid.padding = new RectOffset(12, 12, 12, 12);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 4;
            BuildSeatSlotPool();

            // The theme picture fills the seat area inside its paper edge, cropped to fit. Most of what is cropped
            // comes off the bottom: the top strip is the part no seat card covers.
            _theme = UiFactory.CreateEmpty(seatsWrap, "RoomTheme");
            _theme.SetAsFirstSibling();
            _theme.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            _theme.gameObject.AddComponent<RectMask2D>();
            UiFactory.Stretch(_theme, 8f, 8f, 8f, 8f);
            var themeGo = new GameObject("Art", typeof(RectTransform), typeof(Image), typeof(AspectRatioFitter));
            themeGo.transform.SetParent(_theme, false);
            ((RectTransform)themeGo.transform).pivot = new Vector2(0.5f, 0.93f);
            _themeArt = themeGo.GetComponent<Image>();
            _themeArt.raycastTarget = false;
            var themeTag = UiFactory.CreatePanel(_theme, "Caption", UiFactory.BgHudDark);
            themeTag.anchorMin = themeTag.anchorMax = themeTag.pivot = new Vector2(0f, 1f);
            themeTag.anchoredPosition = new Vector2(8f, -8f);
            UiFactory.AddHLayout(themeTag.gameObject, 0f, 10, 3);
            var tagFit = themeTag.gameObject.AddComponent<ContentSizeFitter>();
            tagFit.horizontalFit = tagFit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _themeCaption = UiFactory.CreateText(themeTag, "", 12, UiFactory.TextOnDark);
            _theme.gameObject.SetActive(false);

            // Team + Special Cards bar
            var controlsCard = UiFactory.CreatePanel(left, "ControlsCard", UiFactory.BgSlateCard, UiFactory.BorderSubtle);
            _controlsLayout = UiFactory.SetLayout(controlsCard.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.AddVLayout(controlsCard.gameObject, 8f, 12, 10);

            var teamRow = UiFactory.CreateEmpty(controlsCard, "TeamRow");
            UiFactory.AddHLayout(teamRow.gameObject, 6f, 0, 0);
            UiFactory.SetLayout(teamRow.gameObject, prefH: 32f);
            var tLbl = UiFactory.CreateText(teamRow, "队伍:", 14, UiFactory.AccentGold, FontStyle.Bold);
            UiFactory.SetLayout(tLbl.gameObject, prefW: 48f, prefH: 30f);
            for (byte t = 1; t <= 8; t++)
            {
                byte team = t;
                UiFactory.CreateButton(teamRow, $"队{t}", () => _ctx.App.RequestChangeTeam(team), UiFactory.TeamBadgeColor(team), fontSize: 12, width: 46f, height: 28f);
            }

            // Role selector scroll
            var roleLbl = UiFactory.CreateText(controlsCard, "切换角色:", 13, UiFactory.AccentGold, FontStyle.Bold);
            UiFactory.SetLayout(roleLbl.gameObject, prefH: 20f);
            var roleScrollRoot = UiFactory.CreatePanel(controlsCard, "RoleScroll", new Color(0.92f, 0.88f, 0.78f, 0.82f));
            UiFactory.SetLayout(roleScrollRoot.gameObject, flexW: 1f, prefH: 52f);
            var sr = roleScrollRoot.gameObject.AddComponent<ScrollRect>();
            sr.horizontal = true;
            sr.vertical = false;
            var rViewport = UiFactory.CreatePanel(roleScrollRoot, "VP", new Color(1, 1, 1, 0.01f));
            UiFactory.Stretch(rViewport, 4, 4, 4, 4);
            rViewport.gameObject.AddComponent<RectMask2D>();
            var rContent = UiFactory.CreateEmpty(rViewport, "Roles");
            rContent.anchorMin = new Vector2(0, 0);
            rContent.anchorMax = new Vector2(0, 1);
            rContent.pivot = new Vector2(0, 0.5f);
            UiFactory.AddHLayout(rContent.gameObject, 6f, 4, 4);
            var csf = rContent.gameObject.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.viewport = rViewport;
            sr.content = rContent;
            _rolesRow = rContent;
            BuildRoleButtons();

            // Special cards row
            var cardRow = UiFactory.CreateEmpty(controlsCard, "SpecialCards");
            UiFactory.AddHLayout(cardRow.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(cardRow.gameObject, prefH: 34f);
            _cardsStatusText = UiFactory.CreateText(cardRow, "功能卡:", 13, UiFactory.TextSubtle);
            UiFactory.SetLayout(_cardsStatusText.gameObject, prefW: 110f, prefH: 30f);
            UiFactory.CreateButton(cardRow, "AI对战卡", () => _ctx.App.RequestToggleSpecialCard(SpecialItemIds.CompetitiveAiCard), UiFactory.AccentCeladon, fontSize: 12, width: 94f, height: 30f);
            UiFactory.CreateButton(cardRow, "单人BOSS卡", () => _ctx.App.RequestToggleSpecialCard(SpecialItemIds.SinglePlayerBossCard), UiFactory.AccentCeladon, fontSize: 12, width: 100f, height: 30f);
            UiFactory.CreateButton(cardRow, "单人探险卡", () => _ctx.App.RequestToggleSpecialCard(SpecialItemIds.SinglePlayerAdventureCard), UiFactory.AccentCeladon, fontSize: 12, width: 100f, height: 30f);

            // Right column: Room Chat + Primary Start/Ready button
            var right = UiFactory.CreatePanel(body, "RoomChatCard", UiFactory.BgSlateCard, UiFactory.BorderSubtle);
            UiFactory.SetLayout(right.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.AddVLayout(right.gameObject, 8f, 10, 10);

            var cHdr = UiFactory.CreateText(right, "房间聊天", 15, UiFactory.AccentGold, FontStyle.Bold);
            UiFactory.SetLayout(cHdr.gameObject, prefH: 24f);
            var bgGo = new GameObject("ChatBgBanner", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(right, false);
            _chatBgBanner = bgGo.GetComponent<Image>();
            _chatBgBanner.preserveAspect = true;
            UiFactory.SetLayout(bgGo, flexW: 1f, prefH: 72f);
            bgGo.SetActive(false);
            var cScroll = UiFactory.CreateScrollView(right, "RoomChatScroll", out _chatContent, spacing: 3f);
            UiFactory.SetLayout(cScroll.gameObject, flexW: 1f, flexH: 1f);

            var cInputRow = UiFactory.CreateEmpty(right, "ChatInput");
            UiFactory.AddHLayout(cInputRow.gameObject, 6f, 0, 0);
            UiFactory.SetLayout(cInputRow.gameObject, prefH: 34f);
            _chatInput = UiFactory.CreateInputField(cInputRow, "输入房间聊天...", height: 32f);
            UiFactory.CreateButton(cInputRow, "发送", SendRoomChat, UiFactory.AccentCeladon, fontSize: 13, width: 64f, height: 32f);

            _primaryActionBtn = UiFactory.CreateButton(right, "开始对局", OnPrimaryAction, UiFactory.AccentVermilion, fontSize: 18, height: 48f);
            UiFactory.SetLayout(_primaryActionBtn.gameObject, flexW: 1f, prefH: 48f);
            _primaryActionLabel = _primaryActionBtn.GetComponentInChildren<Text>();

            // Map Picker Modal
            _mapModal = UiFactory.CreatePanel(Root, "MapPickerModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_mapModal);
            var mCard = UiFactory.CreateWindowFrame(_mapModal, "Card");
            mCard.anchorMin = mCard.anchorMax = mCard.pivot = new Vector2(0.5f, 0.5f);
            mCard.sizeDelta = new Vector2(680f, 560f);
            UiFactory.AddVLayout(mCard.gameObject, 8f, 28, 22);
            var mTop = UiFactory.CreateEmpty(mCard, "Top");
            UiFactory.AddHLayout(mTop.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(mTop.gameObject, prefH: 34f);
            _mapModalTitle = UiFactory.CreateText(mTop, "选择地图", 16, UiFactory.AccentGold, FontStyle.Bold);
            UiFactory.SetLayout(_mapModalTitle.gameObject, flexW: 1f, prefH: 32f);
            UiFactory.CreateButton(mTop, "关闭", () => _mapModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 68f, height: 30f);

            _mapSearchInput = UiFactory.CreateInputField(mCard, "按地图名称或ID搜索（如：抢包子、中国城、水面、801）...", "");
            _mapSearchInput.onValueChanged.AddListener(_ => PopulateMapList());

            _mapFilterRow = UiFactory.CreateEmpty(mCard, "MapFilterRow");
            UiFactory.AddHLayout(_mapFilterRow.gameObject, 4f, 0, 0);
            UiFactory.SetLayout(_mapFilterRow.gameObject, prefH: 28f);
            BuildMapFilterButtons();

            var mScroll = UiFactory.CreateScrollView(mCard, "Maps", out _mapListContent, spacing: 4f);
            UiFactory.SetLayout(mScroll.gameObject, flexW: 1f, flexH: 1f);
            _mapModal.gameObject.SetActive(false);

            // Settings Modal
            _settingsModal = UiFactory.CreatePanel(Root, "SettingsModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_settingsModal);
            var sCard = UiFactory.CreateWindowFrame(_settingsModal, "Card");
            sCard.anchorMin = sCard.anchorMax = sCard.pivot = new Vector2(0.5f, 0.5f);
            sCard.sizeDelta = new Vector2(430f, 270f);
            UiFactory.AddVLayout(sCard.gameObject, 10f, 28, 24);
            var sTitle = UiFactory.CreateText(sCard, "修改房间设置", 17, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(sTitle.gameObject, prefH: 26f);
            _setNameInput = UiFactory.CreateInputField(sCard, "房间名", "");
            _setPwdInput = UiFactory.CreateInputField(sCard, "密码（留空则移除密码）", "");
            _setFreeToggle = UiFactory.CreateToggle(sCard, "自由组队 (Free Rule)", false);
            var sBtns = UiFactory.CreateEmpty(sCard, "Btns");
            UiFactory.AddHLayout(sBtns.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(sBtns.gameObject, prefH: 36f);
            UiFactory.CreateButton(sBtns, "取消", () => _settingsModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 100f, height: 34f);
            UiFactory.CreateButton(sBtns, "保存设置", SaveSettings, UiFactory.AccentCeladon, width: 120f, height: 34f);
            _settingsModal.gameObject.SetActive(false);
        }

        private void BuildRoleButtons()
        {
            UiFactory.ClearChildren(_rolesRow);
            UiFactory.CreateButton(_rolesRow, "45英雄全图鉴 ▸", () =>
            {
                var me = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.PlayerId);
                byte curRole = me?.GameInfo != null ? me.GameInfo.RoleId : (byte)1;
                HeroGalleryModalView.Open(_ctx, curRole, (rid, slug) =>
                {
                    _ctx.Art.LocalHeroSkinSlug = slug;
                    _ctx.App.RequestChangeRole(rid);
                    Refresh();
                });
            }, UiFactory.AccentCeladon, UiFactory.TextOnDark, fontSize: 13, width: 136f, height: 38f);

            foreach (var role in StaticCatalogs.Roles)
            {
                byte rid = role.RoleId;
                UiFactory.CreateButton(_rolesRow, $"{role.DaoistName}({rid})", () =>
                {
                    _ctx.Art.LocalHeroSkinSlug = string.Empty;
                    _ctx.App.RequestChangeRole(rid);
                },
                    role.PurpleDiamondOnly ? new Color(0.42f, 0.24f, 0.52f, 1f) : UiFactory.AccentMuted,
                    fontSize: 12, width: 104f, height: 38f);
            }
        }

        public void SetVisible(bool visible) => Root.gameObject.SetActive(visible);

        public void Refresh()
        {
            var s = _ctx.Store;
            bool isOwner = s.IsRoomOwner;
            string modeName = LobbyAndNavView.ModeLabel(s.GameType);
            _roomTitleText.text = $"房间 #{s.RoomId} · {s.RoomName}  [{modeName}]" + (isOwner ? " (房主)" : "");
            _mapLabelText.text = s.MapId == 0 ? "地图: 随机地图" : $"地图: {_ctx.Catalogs.GetMapName(s.MapId)} ({s.MapId})";
            if (_mapThumbPreview != null)
            {
                Sprite thumb = s.MapId > 0 ? _ctx.Art.GetMapThumbSprite(s.MapId) : null;
                _mapThumbPreview.sprite = thumb;
                _mapThumbPreview.gameObject.SetActive(thumb != null);
            }
            _selectMapBtn.interactable = isOwner && s.GameType != RoomGameType.Chat;
            _settingsBtn.interactable = isOwner;
            _modeCycleBtn.interactable = isOwner;
            _bgBtn.gameObject.SetActive(s.GameType == RoomGameType.Chat && isOwner);
            if (_chatBgBanner != null)
            {
                Sprite bgSprite = s.GameType == RoomGameType.Chat ? _ctx.Art.GetChatBgSprite(s.RoomBackgroundId % 10u) : null;
                _chatBgBanner.sprite = bgSprite;
                _chatBgBanner.gameObject.SetActive(bgSprite != null);
            }

            // Cards summary
            string activeCards = string.Empty;
            if (s.HasActiveItem(SpecialItemIds.CompetitiveAiCard)) activeCards += "AI ";
            if (s.HasActiveItem(SpecialItemIds.SinglePlayerBossCard)) activeCards += "BOSS ";
            if (s.HasActiveItem(SpecialItemIds.SinglePlayerAdventureCard)) activeCards += "单人探险 ";
            _cardsStatusText.text = string.IsNullOrEmpty(activeCards) ? "功能卡: 未启用" : $"已启: {activeCards.Trim()}";

            // Primary action button (uses native cinnabar-gold primary_btn_spring for Start Match)
            var primImg = _primaryActionBtn.GetComponent<Image>();
            if (isOwner)
            {
                _primaryActionLabel.text = "开始对局";
                if (primImg != null)
                {
                    Sprite sp = _ctx.Art?.GetPrimarySpringButtonSprite();
                    if (sp != null) { primImg.sprite = sp; primImg.pixelsPerUnitMultiplier = 1.8f; primImg.color = Color.white; }
                    else primImg.color = new Color(1.00f, 0.74f, 0.62f, 1f);
                }
            }
            else
            {
                var me = s.RoomMembers.Find(m => m.PlayerId == s.PlayerId);
                bool ready = me != null && me.Status == 1;
                _primaryActionLabel.text = ready ? "取消准备" : "准备就绪";
                if (primImg != null)
                {
                    Sprite jade = _ctx.Art?.GetSlicedUiSprite("ui/primary_normal", new Vector4(24f, 18f, 24f, 18f));
                    if (jade != null) { primImg.sprite = jade; primImg.pixelsPerUnitMultiplier = 1.8f; }
                    primImg.color = ready ? new Color(0.76f, 0.78f, 0.74f, 1f) : Color.white;
                }
            }

            bool themed = RefreshTheme();

            // 8 Fixed Pooled Seat Cards (ZERO destroy/recreate thrashing on Refresh)
            for (byte seat = 1; seat <= 8; seat++)
            {
                var slot = _seatSlots[seat - 1];
                if (slot == null) continue;
                var member = s.RoomMembers.Find(m => m.SeatId == seat);
                var status = s.SeatStatus[seat - 1];

                bool isSelf = member != null && member.PlayerId == s.PlayerId;
                if (slot.CardBg != null && slot.CardBg.sprite == null)
                    slot.CardBg.color = member != null ? UiFactory.BgSlateLight : new Color(0.90f, 0.86f, 0.77f, 0.78f);
                else if (slot.CardBg != null)
                    slot.CardBg.color = member != null ? (isSelf ? new Color(1.00f, 0.98f, 0.88f, 1f) : Color.white)
                        : themed ? new Color(1f, 1f, 1f, 0.55f) : new Color(0.92f, 0.89f, 0.82f, 0.80f);
                if (slot.CardOutline != null)
                    slot.CardOutline.effectColor = isSelf ? UiFactory.AccentGold : UiFactory.BorderSubtle;

                if (member != null)
                {
                    slot.OccupiedGroup.SetActive(true);
                    slot.EmptyText.gameObject.SetActive(false);
                    ShowArt(slot.NameCard, WornArt(member, "namecard", out _));

                    slot.TeamTag.text = $"队{member.TeamId}";
                    slot.TeamTag.color = UiFactory.TeamBadgeColor(member.TeamId);
                    bool highlight = member.Status == 1 || member.PlayerId == s.RoomOwnerId;
                    slot.StateText.text = member.PlayerId == s.RoomOwnerId ? "房主" : (member.Status == 1 ? "已准备" : "未准备");
                    slot.StateText.color = highlight ? UiFactory.AccentGold : UiFactory.TextSubtle;

                    byte rId = member.GameInfo != null ? member.GameInfo.RoleId : (byte)1;
                    string selfMyth = isSelf ? _ctx.Art.LocalHeroSkinSlug : string.Empty;
                    MythHeroEntry mh = !string.IsNullOrEmpty(selfMyth)
                        ? Array.Find(StaticCatalogs.MythHeroes, m => string.Equals(m.Slug, selfMyth, StringComparison.OrdinalIgnoreCase))
                        : null;
                    if (mh != null)
                    {
                        slot.LastPortraitRoleId = 254;
                        slot.Portrait.sprite = _ctx.Art.GetMythPortraitSprite(mh.Slug, Color.white)
                            ?? _ctx.Art.GetRolePortraitSprite(rId, UiFactory.TeamBadgeColor(member.TeamId));
                        slot.RoleText.text = mh.Name;
                    }
                    else
                    {
                        if (slot.LastPortraitRoleId != rId || slot.LastPortraitTeamId != member.TeamId)
                        {
                            slot.LastPortraitRoleId = rId;
                            slot.LastPortraitTeamId = member.TeamId;
                            slot.Portrait.sprite = _ctx.Art.GetRolePortraitSprite(rId, UiFactory.TeamBadgeColor(member.TeamId));
                        }
                        slot.RoleText.text = StaticCatalogs.GetRole(rId).DaoistName;
                    }
                    slot.NameText.text = member.Nickname;

                    bool showKick = isOwner && member.PlayerId != s.PlayerId;
                    slot.ActionButton.gameObject.SetActive(showKick);
                    if (showKick)
                    {
                        slot.IsKickAction = true;
                        slot.TargetPlayerId = member.PlayerId;
                        slot.TargetUin = member.Uin;
                        slot.ActionLabel.text = "踢出房间";
                        if (slot.ActionBg != null)
                            slot.ActionBg.color = new Color(0.95f, 0.56f, 0.54f, 1f);
                    }
                }
                else
                {
                    slot.OccupiedGroup.SetActive(false);
                    slot.EmptyText.gameObject.SetActive(true);
                    ShowArt(slot.NameCard, null);

                    bool locked = status == EnterRoomSeatStatus.Locked;
                    slot.EmptyText.text = locked ? $"座位 {seat}\n[已锁定]" : $"座位 {seat}\n[空位]";
                    slot.EmptyText.color = locked ? UiFactory.AccentVermilion : themed ? UiFactory.TextLight : UiFactory.TextSubtle;

                    slot.ActionButton.gameObject.SetActive(isOwner);
                    if (isOwner)
                    {
                        slot.IsKickAction = false;
                        slot.NextLockState = !locked;
                        slot.ActionLabel.text = locked ? "解锁座位" : "锁定座位";
                        if (slot.ActionBg != null)
                            slot.ActionBg.color = Color.white;
                    }
                }
            }

            // Room chat (update only when revision changes to avoid GC, scroll reset, and 120-cap freeze)
            if (s.RoomChatRevision != _lastRoomChatRevision)
            {
                _lastRoomChatRevision = s.RoomChatRevision;
                UiFactory.ClearChildren(_chatContent);
                foreach (var msg in s.RoomChat)
                {
                    var line = UiFactory.CreateText(_chatContent,
                        $"[{msg.Timestamp}] {msg.Sender}: {msg.Content}",
                        13, msg.Highlight ? UiFactory.AccentGold : UiFactory.TextLight);
                    UiFactory.SetLayout(line.gameObject, prefH: 20f);
                }
            }
        }

        /// <summary>
        /// Puts the room owner's theme behind the seats, for everyone in the room. The seat area then takes the height
        /// the controls below leave unused, as a strip above the cards; without a theme the layout is the plain one.
        /// </summary>
        private bool RefreshTheme()
        {
            var owner = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.RoomOwnerId);
            Sprite art = WornArt(owner, "background", out ushort itemId);
            bool themed = art != null;
            _theme.gameObject.SetActive(themed);
            _seatsLayout.flexibleHeight = themed ? 1f : 0f;
            _controlsLayout.flexibleHeight = themed ? 0f : 1f;
            _seatsGrid.GetComponent<GridLayoutGroup>().childAlignment = themed ? TextAnchor.LowerCenter : TextAnchor.UpperLeft;
            if (!themed) return false;
            _themeArt.sprite = art;
            var fitter = _themeArt.GetComponent<AspectRatioFitter>();
            fitter.aspectRatio = art.rect.width / art.rect.height;
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            _themeCaption.text = $"房间主题「{_ctx.Catalogs.GetItemName(itemId)}」 · 房主 {owner.Nickname}";
            return true;
        }

        /// <summary>
        /// The art of what a member wears in a waiting-room slot; null when they wear nothing there or it has no art of
        /// ours. The local player is read from the live inventory, everyone else from the snapshot the server sent.
        /// </summary>
        private Sprite WornArt(RoomMemberData member, string slot, out ushort itemId)
        {
            itemId = 0;
            if (member == null) return null;
            var items = member.PlayerId == _ctx.Store.PlayerId ? _ctx.Store.Inventory : member.Items;
            itemId = _ctx.Catalogs.WornRoomItem(items, member.GameInfo != null ? member.GameInfo.RoleId : (byte)1, slot);
            return itemId != 0 ? _ctx.Art.GetCosmeticSprite(slot, itemId) : null;
        }

        private static void ShowArt(Image image, Sprite art)
        {
            image.sprite = art;
            image.gameObject.SetActive(art != null);
        }

        private void BuildSeatSlotPool()
        {
            UiFactory.ClearChildren(_seatsGrid);
            for (byte seat = 1; seat <= 8; seat++)
            {
                var card = UiFactory.CreateSpringSeatCard(_seatsGrid, $"Seat_{seat}");
                UiFactory.AddVLayout(card.gameObject, 3f, 12, 9);

                // Name card: fills the paper inside the seat frame, under everything else on the card
                var ncGo = new GameObject("NameCard", typeof(RectTransform), typeof(Image), typeof(LayoutElement));
                ncGo.transform.SetParent(card, false);
                ncGo.GetComponent<LayoutElement>().ignoreLayout = true;
                ncGo.GetComponent<Image>().raycastTarget = false;
                UiFactory.Stretch((RectTransform)ncGo.transform, 7f, 7f, 7f, 7f);
                ncGo.SetActive(false);

                var occupied = UiFactory.CreateEmpty(card, "Occupied");
                UiFactory.SetLayout(occupied.gameObject, flexW: 1f, flexH: 1f);
                UiFactory.AddVLayout(occupied.gameObject, 4f, 0, 0);

                var top = UiFactory.CreateEmpty(occupied, "Top");
                UiFactory.AddHLayout(top.gameObject, 4f, 0, 0);
                UiFactory.SetLayout(top.gameObject, prefH: 20f);
                var teamTag = UiFactory.CreateText(top, "队1", 11, UiFactory.TeamBadgeColor(1), FontStyle.Bold);
                UiFactory.SetLayout(teamTag.gameObject, prefW: 34f, prefH: 18f);
                var stTxt = UiFactory.CreateText(top, "未准备", 11, UiFactory.TextSubtle, TextAnchor.MiddleRight);
                UiFactory.SetLayout(stTxt.gameObject, flexW: 1f, prefH: 18f);

                var mid = UiFactory.CreateEmpty(occupied, "Mid");
                UiFactory.AddHLayout(mid.gameObject, 6f, 0, 0);
                UiFactory.SetLayout(mid.gameObject, prefH: 52f);
                var pGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                pGo.transform.SetParent(mid, false);
                var pImg = pGo.GetComponent<Image>();
                pImg.preserveAspect = true;
                UiFactory.SetLayout(pGo, prefW: 48f, prefH: 48f);

                var nameCol = UiFactory.CreateEmpty(mid, "Names");
                UiFactory.SetLayout(nameCol.gameObject, flexW: 1f, prefH: 48f);
                UiFactory.AddVLayout(nameCol.gameObject, 2f, 0, 0);
                var nTxt = UiFactory.CreateText(nameCol, "", 13, UiFactory.TextLight, FontStyle.Bold);
                UiFactory.SetLayout(nTxt.gameObject, prefH: 20f);
                var rTxt = UiFactory.CreateText(nameCol, "", 11, UiFactory.TextSubtle);
                UiFactory.SetLayout(rTxt.gameObject, prefH: 18f);

                var emptyTxt = UiFactory.CreateText(card, $"座位 {seat}\n[空位]", 13, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                UiFactory.SetLayout(emptyTxt.gameObject, flexH: 1f);

                var slot = new SeatSlotView
                {
                    SeatId = seat,
                    Card = card,
                    CardBg = card.GetComponent<Image>(),
                    CardOutline = card.GetComponent<Outline>(),
                    NameCard = ncGo.GetComponent<Image>(),
                    OccupiedGroup = occupied.gameObject,
                    TeamTag = teamTag,
                    StateText = stTxt,
                    Portrait = pImg,
                    NameText = nTxt,
                    RoleText = rTxt,
                    EmptyText = emptyTxt
                };

                var actionBtn = UiFactory.CreateButton(card, "锁定座位", () => OnSeatActionClicked(slot), UiFactory.AccentMuted, fontSize: 11, height: 24f);
                slot.ActionButton = actionBtn;
                slot.ActionLabel = actionBtn.GetComponentInChildren<Text>();
                slot.ActionBg = actionBtn.GetComponent<Image>();
                slot.OccupiedGroup.SetActive(false);
                slot.ActionButton.gameObject.SetActive(false);

                _seatSlots[seat - 1] = slot;
            }
        }

        private void OnSeatActionClicked(SeatSlotView slot)
        {
            if (slot == null) return;
            if (slot.IsKickAction)
                _ctx.App.RequestKickPlayer(slot.TargetPlayerId, slot.TargetUin);
            else
                _ctx.App.RequestSetSeatStatus(slot.SeatId, slot.NextLockState);
        }

        private void OnPrimaryAction()
        {
            if (_ctx.Store.IsRoomOwner)
            {
                _ctx.App.RequestStartGame();
            }
            else
            {
                var me = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.PlayerId);
                bool ready = me != null && me.Status == 1;
                _ctx.App.RequestSetReady(!ready);
            }
        }

        private void CycleRoomMode()
        {
            var cur = _ctx.Store.GameType;
            RoomGameType next;
            switch (cur)
            {
                case RoomGameType.CompetitiveNoItem: next = RoomGameType.CompetitiveItem; break;
                case RoomGameType.CompetitiveItem: next = RoomGameType.Adventure; break;
                case RoomGameType.Adventure: next = RoomGameType.Chat; break;
                default: next = RoomGameType.CompetitiveNoItem; break;
            }
            _ctx.App.RequestChangeRoomType(next);
        }

        private void BuildMapFilterButtons()
        {
            if (_mapFilterRow == null) return;
            UiFactory.ClearChildren(_mapFilterRow);
            var quickFilters = new (string label, string family)[]
            {
                ("全部", ""),
                ("抢包子", "bun"),
                ("中国城", "town"),
                ("水面", "water"),
                ("野外", "field"),
                ("沙漠", "desert"),
                ("踢炸弹", "bomb"),
                ("比武", "match"),
                ("雕塑", "sculpture"),
                ("推箱", "box"),
                ("机械", "machine")
            };
            foreach (var qf in quickFilters)
            {
                string capturedFam = qf.family;
                bool active = string.Equals(_mapFamilyFilter, capturedFam, StringComparison.OrdinalIgnoreCase);
                Color bg = active
                    ? UiFactory.AccentCeladon
                    : (qf.family == "bun" ? UiFactory.AccentGold : UiFactory.AccentMuted);
                UiFactory.CreateButton(_mapFilterRow, qf.label, () =>
                {
                    _mapFamilyFilter = capturedFam;
                    BuildMapFilterButtons();
                    PopulateMapList();
                }, bg, fontSize: 11, width: 52f, height: 26f);
            }
        }

        private void OpenMapModal()
        {
            _mapFamilyFilter = string.Empty;
            BuildMapFilterButtons();
            _mapModal.gameObject.SetActive(true);
            PopulateMapList();
        }

        private void PopulateMapList()
        {
            UiFactory.ClearChildren(_mapListContent);
            bool isAdv = _ctx.Store.GameType == RoomGameType.Adventure;
            bool isItemField = _ctx.Store.GameType == RoomGameType.CompetitiveItem;
            uint myPoints = _ctx.Store.GameInfo != null ? _ctx.Store.GameInfo.Point : 0u;
            bool hasVip = _ctx.Store.HasActiveItem(StaticCatalogs.VipCardItemId);
            int memberCount = Math.Max(1, _ctx.Store.RoomMembers.Count);

            if (_mapFilterRow != null)
                _mapFilterRow.gameObject.SetActive(!isAdv);

            var sourceMaps = _ctx.Catalogs.GetMapsForRoomType(_ctx.Store.GameType);
            if (_mapModalTitle != null)
            {
                _mapModalTitle.text = isAdv
                    ? $"选择探险关卡 ({sourceMaps.Count} 关)"
                    : $"选择{(isItemField ? "道具场" : "无道具")}地图 ({sourceMaps.Count} 张 · 我的积分 {myPoints})";
            }

            string q = (_mapSearchInput.text ?? string.Empty).Trim();
            var matching = new List<MapCatalogEntry>(sourceMaps.Count);
            foreach (var m in sourceMaps)
            {
                if (!isAdv && !string.IsNullOrEmpty(_mapFamilyFilter) &&
                    !string.Equals(m.Family, _mapFamilyFilter, StringComparison.OrdinalIgnoreCase))
                    continue;
                string famLabel = StaticCatalogs.GetFamilyLabel(m.Family);
                if (!string.IsNullOrEmpty(q) &&
                    m.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (string.IsNullOrEmpty(m.Family) || m.Family.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                    (string.IsNullOrEmpty(famLabel) || famLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                    !m.MapId.ToString().Contains(q))
                    continue;
                matching.Add(m);
            }

            // Sort unlocked & playable maps ahead of locked maps so valid choices (e.g. 抢包子01~03) always appear first
            matching.Sort((a, b) =>
            {
                bool aOk = isAdv || ((hasVip || myPoints >= a.MinPoints) && memberCount <= a.PlayerLimit);
                bool bOk = isAdv || ((hasVip || myPoints >= b.MinPoints) && memberCount <= b.PlayerLimit);
                if (aOk != bOk) return aOk ? -1 : 1;
                return a.MapId.CompareTo(b.MapId);
            });

            // Optional random map entry at top when not filtering
            if (string.IsNullOrEmpty(q) && string.IsNullOrEmpty(_mapFamilyFilter))
            {
                var randRow = UiFactory.CreatePanel(_mapListContent, "Map_0", UiFactory.BgSlateLight);
                UiFactory.SetLayout(randRow.gameObject, prefH: 38f);
                UiFactory.AddHLayout(randRow.gameObject, 8f, 10, 4);
                var rLbl = UiFactory.CreateText(randRow, "#0  随机地图（由服务端从可用地图中随机抽取）", 13,
                    _ctx.Store.MapId == 0 ? UiFactory.AccentGold : UiFactory.TextLight);
                UiFactory.SetLayout(rLbl.gameObject, flexW: 1f, prefH: 28f);
                UiFactory.CreateButton(randRow, "选用", () =>
                {
                    _mapModal.gameObject.SetActive(false);
                    _ctx.App.RequestSelectMap(0);
                }, UiFactory.AccentCeladon, fontSize: 12, width: 72f, height: 26f);
            }

            int shown = 0;
            foreach (var m in matching)
            {
                ushort id = m.MapId;
                bool unlocked = _ctx.Catalogs.ValidateCompetitiveMapSelection(
                    id, _ctx.Store.GameType, memberCount, myPoints, hasVip, out string lockReason);

                var row = UiFactory.CreatePanel(_mapListContent, $"Map_{id}",
                    unlocked ? UiFactory.BgSlateLight : new Color(0.86f, 0.82f, 0.74f, 0.65f));
                UiFactory.SetLayout(row.gameObject, prefH: 42f);
                UiFactory.AddHLayout(row.gameObject, 8f, 10, 4);
                Sprite thumb = _ctx.Art.GetMapThumbSprite(id);
                if (thumb != null)
                {
                    var tGo = new GameObject("Thumb", typeof(RectTransform), typeof(Image));
                    tGo.transform.SetParent(row, false);
                    var tImg = tGo.GetComponent<Image>();
                    tImg.sprite = thumb;
                    tImg.preserveAspect = true;
                    tImg.color = unlocked ? Color.white : new Color(0.7f, 0.7f, 0.7f, 0.75f);
                    UiFactory.SetLayout(tGo, prefW: 44f, prefH: 34f);
                }

                string ptsTag = !isAdv && m.MinPoints > 0 ? $" · 需{m.MinPoints}分" : string.Empty;
                string limitTag = !isAdv ? $" · {m.PlayerLimit}人" : string.Empty;
                string famZh = StaticCatalogs.GetFamilyLabel(m.Family);
                string famTag = !string.IsNullOrEmpty(famZh) ? $" [{famZh}]" : string.Empty;
                Color textCol = id == _ctx.Store.MapId
                    ? UiFactory.AccentGold
                    : (unlocked ? UiFactory.TextLight : UiFactory.TextSubtle);
                var lbl = UiFactory.CreateText(row, $"#{id}  {m.Name}{famTag}{limitTag}{ptsTag}", 13, textCol);
                UiFactory.SetLayout(lbl.gameObject, flexW: 1f, prefH: 30f);

                if (unlocked)
                {
                    UiFactory.CreateButton(row, id == _ctx.Store.MapId ? "当前" : "选用", () =>
                    {
                        _mapModal.gameObject.SetActive(false);
                        _ctx.App.RequestSelectMap(id);
                    }, id == _ctx.Store.MapId ? UiFactory.AccentGold : UiFactory.AccentCeladon,
                        fontSize: 12, width: 72f, height: 26f);
                }
                else
                {
                    string btnLabel = memberCount > m.PlayerLimit ? "人数超限" : "积分不足";
                    string capturedReason = lockReason;
                    UiFactory.CreateButton(row, btnLabel, () => _ctx.Store.PushToast(capturedReason),
                        UiFactory.AccentMuted, fontSize: 11, width: 72f, height: 26f);
                }

                if (++shown >= 120) break; // Keep scroll smooth; users narrow with category chips or search box
            }
        }

        private void OpenSettingsModal()
        {
            _setNameInput.text = _ctx.Store.RoomName;
            _setPwdInput.text = string.Empty;
            _setFreeToggle.isOn = (_ctx.Store.RoomFlag & (byte)RoomPropertyFlag.FreeRule) != 0;
            _settingsModal.gameObject.SetActive(true);
        }

        private void SaveSettings()
        {
            string name = string.IsNullOrWhiteSpace(_setNameInput.text) ? _ctx.Store.RoomName : _setNameInput.text.Trim();
            string pwd = _setPwdInput.text.Trim();
            RoomPropertyFlag flag = RoomPropertyFlag.Standard;
            if (!string.IsNullOrEmpty(pwd)) flag |= RoomPropertyFlag.Password;
            if (_setFreeToggle.isOn) flag |= RoomPropertyFlag.FreeRule;
            _settingsModal.gameObject.SetActive(false);
            _ctx.App.RequestModifyRoom(name, flag, pwd);
        }

        private void SendRoomChat()
        {
            string text = _chatInput.text.Trim();
            if (string.IsNullOrEmpty(text)) return;
            _chatInput.text = string.Empty;
            _ctx.App.RequestSendRoomChat(text);
        }
    }
}
