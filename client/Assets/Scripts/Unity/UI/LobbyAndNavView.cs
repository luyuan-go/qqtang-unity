using System;
using System.Collections.Generic;
using System.Text;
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
    /// The navigation bar over every page, and the lobby itself: rooms, people online and the public chat, with the
    /// dialogs that belong to them (new room, password, record, settings).
    /// </summary>
    public sealed class LobbyAndNavView
    {
        private const float NavHeight = 56f;

        private readonly UiContext _ctx;
        public readonly RectTransform ShellRoot;
        public readonly RectTransform ContentArea;
        public Action<MainTab> OnTabSelected;

        // Navigation bar
        private readonly Dictionary<MainTab, Button> _tabButtons = new Dictionary<MainTab, Button>();
        private Image _myFace;
        private Text _nameText, _moneyText, _pingText;
        private GameObject _shopDot;
        private int _shownPingMs = int.MinValue;

        // Lobby
        private readonly GameObject _lobbyRoot;
        private readonly List<(Button chip, int filter)> _filters = new List<(Button, int)>();
        private RectTransform _roomList, _playerList, _chatLog, _whisperBar;
        private Text _roomCountText, _playerCountText, _whisperText;
        private InputField _chatInput;
        private Image _bugleDisc;
        private int _modeFilter = -1; // -1 = all
        private string _shownRooms, _shownPlayers;
        private int _shownChatRevision = -1;
        private uint _whisperUin;
        private bool _bugle;

        // Dialogs
        private RectTransform _createModal, _settingsModal, _profileModal;
        private InputField _createName, _createPassword;
        private Toggle _createFree;
        private readonly List<(Image card, RoomGameType type)> _createModes = new List<(Image, RoomGameType)>();
        private RoomGameType _createType = RoomGameType.CompetitiveNoItem;
        private Slider _masterSlider, _bgmSlider, _sfxSlider, _zoomSlider;
        private Toggle _muteToggle, _touchToggle;

        public LobbyAndNavView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            ShellRoot = UiFactory.CreatePanel(parent, "MainShell", UiFactory.BgInkDeep);
            UiFactory.Stretch(ShellRoot);
            UiFactory.AttachBackdropImage(ShellRoot, _ctx.Art.GetLobbyRoomBgSprite());

            var safeRoot = UiFactory.CreateEmpty(ShellRoot, "SafeRoot");
            UiFactory.Stretch(safeRoot);
            safeRoot.gameObject.AddComponent<SafeAreaFitter>();

            ContentArea = UiFactory.CreateEmpty(safeRoot, "ContentArea");
            UiFactory.Stretch(ContentArea, 0f, 0f, 0f, NavHeight);
            var page = UiFactory.CreatePage(ContentArea, "LobbyRoot");
            _lobbyRoot = page.parent.gameObject;
            BuildHall(page);
            var side = UiFactory.CreateColumn(page, "Side", 356f, 300f);
            BuildPlayers(side);
            BuildChat(side);
            BuildNavBar(safeRoot);

            BuildCreateDialog();
            BuildSettingsDialog();
#if UNITY_EDITOR || UNITY_STANDALONE
            // Dev-only screenshot check of the lobby with sample rooms: -preview-lobby
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-preview-lobby") >= 0)
                DelayedAction.After(2f, () =>
                {
                    var login = GameObject.Find("LoginPanel");
                    if (login != null) login.SetActive(false);
                    ShowPreviewSamples();
                });
#endif
        }

        // ---------------------------------------------------------------- navigation bar

        private void BuildNavBar(Transform parent)
        {
            var strip = UiFactory.CreateSkinned(parent, "NavBar", "top_bar", UiFactory.BgHudDark, blocksClicks: true);
            strip.anchorMin = new Vector2(0f, 1f);
            strip.anchorMax = Vector2.one;
            strip.pivot = new Vector2(0.5f, 1f);
            strip.offsetMin = new Vector2(-170f, -NavHeight); // the clouds at its ends stay outside the screen
            strip.offsetMax = new Vector2(170f, 5f);

            var bar = UiFactory.CreateEmpty(parent, "NavItems");
            bar.anchorMin = new Vector2(0f, 1f);
            bar.anchorMax = Vector2.one;
            bar.pivot = new Vector2(0.5f, 1f);
            bar.sizeDelta = new Vector2(0f, NavHeight - 4f);
            UiFactory.AddHLayout(bar.gameObject, 5f, 12, 2).padding.right += (int)UiFactory.CornerRoom;

            var brand = UiFactory.CreatePicture(bar, "Brand", UiFactory.Skin("brand"));
            UiFactory.SetLayout(brand.gameObject, prefW: 152f, prefH: 48f, minW: 112f);
            var brandText = UiFactory.CreateTitle(brand.transform, "灵葫堂", 23);
            brandText.rectTransform.anchorMin = new Vector2(0.31f, 0.20f);
            brandText.rectTransform.anchorMax = new Vector2(0.83f, 0.82f);
            brandText.rectTransform.offsetMin = brandText.rectTransform.offsetMax = Vector2.zero;

            AddTab(bar, MainTab.Lobby, "大厅");
            AddTab(bar, MainTab.Inventory, "背包");
            _shopDot = AddTab(bar, MainTab.Shop, "商城");
            AddTab(bar, MainTab.ForgeEgg, "锻造");
            AddTab(bar, MainTab.Pets, "灵宠");
            AddTab(bar, MainTab.Social, "社交");

            UiFactory.SetLayout(UiFactory.CreateEmpty(bar, "Spacer").gameObject, flexW: 1f);

            var me = UiFactory.CreateEmpty(bar, "Me");
            UiFactory.SetLayout(me.gameObject, prefW: 172f, prefH: 46f, minW: 112f);
            var capsule = UiFactory.CreateSkinned(me, "NameCapsule", "capsule_dark", UiFactory.BgHudDark, blocksClicks: true);
            UiFactory.Stretch(capsule, 20f, 6f, 0f, 6f);
            UiFactory.MakeClickable(capsule, OpenProfile);
            _nameText = UiFactory.CreateLabel(capsule, string.Empty, 17, UiFactory.TextOnDark);
            UiFactory.Stretch(_nameText.rectTransform, 30f, 1f, 12f, 1f);
            _myFace = UiFactory.CreateAvatar(me, UiFactory.MyFace(1), 46f);
            UiFactory.Place(_myFace.transform.parent, 0f, 0.5f, 0f, 0f, 46f, 46f);

            _moneyText = UiFactory.CreateCapsule(bar, "coin", "0", 126f, 34f);
            _moneyText.transform.parent.GetComponent<LayoutElement>().minWidth = 126f; // never so narrow that a digit goes missing
            _pingText = UiFactory.CreateLabel(bar, string.Empty, 14, UiFactory.TextOnDark, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_pingText.gameObject, prefW: 50f, prefH: 34f, minW: 0f);

            AddMenuButton(bar, "活动", () => ActivityWorkshopModalView.Open(_ctx, inRoom: false, PickHero, openShop: () => OnTabSelected?.Invoke(MainTab.Shop)), UiFactory.AccentGold);
            if (!UiFactory.IsNarrow) AddMenuButton(bar, "战绩", OpenProfile, UiFactory.AccentCeladon); // else a tap on the own name
            AddMenuButton(bar, "设置", () => _settingsModal.gameObject.SetActive(true), UiFactory.AccentCeladon);
            AddMenuButton(bar, "退出", () => UiDialogs.Confirm(ShellRoot, "退出登录", "要退出登录，回到标题画面吗？", "退出", _ctx.App.RequestLogout), UiFactory.AccentCeladon);
        }

        private GameObject AddTab(Transform bar, MainTab tab, string label)
        {
            var btn = UiFactory.CreateTabButton(bar, label, () => OnTabSelected?.Invoke(tab), 78f, 42f);
            btn.GetComponent<LayoutElement>().minWidth = 56f;
            _tabButtons[tab] = btn;
            var dot = UiFactory.CreatePicture(btn.transform, "Dot", UiFactory.Skin("dot"));
            UiFactory.Place(dot, 1f, 1f, 2f, 4f, 16f, 16f);
            dot.gameObject.SetActive(false);
            return dot.gameObject;
        }

        private static void AddMenuButton(Transform bar, string label, Action onClick, Color look)
        {
            var btn = UiFactory.CreateButton(bar, label, onClick, look, fontSize: 17, width: look == UiFactory.AccentGold ? 80f : 60f, height: 36f);
            btn.GetComponent<LayoutElement>().minWidth = look == UiFactory.AccentGold ? 68f : 46f;
        }

        public void SetActiveTabHighlight(MainTab active)
        {
            foreach (var kv in _tabButtons) UiFactory.ApplyTabVisual(kv.Value, kv.Key == active);
            _lobbyRoot.SetActive(active == MainTab.Lobby);
        }

        public void SetShellVisible(bool visible) => ShellRoot.gameObject.SetActive(visible);

        public void RefreshTopBar()
        {
            var s = _ctx.Store;
            _nameText.text = s.Nickname;
            UiFactory.SetPicture(_myFace, UiFactory.MyFace(s.GameInfo?.RoleId ?? 1));
            _moneyText.text = UiFactory.Number(s.GameInfo?.Money ?? 0);
            _shopDot.SetActive(CommerceView.HasClaimableReward(s));

            int rtt = _ctx.Session != null ? _ctx.Session.LastHelloRttMs : -1;
            if (rtt == _shownPingMs) return;
            _shownPingMs = rtt;
            _pingText.text = rtt < 0 ? string.Empty : rtt + "ms";
            _pingText.color = rtt <= 60 ? new Color(0.62f, 0.95f, 0.66f, 1f) : rtt <= 140 ? UiFactory.GoldOnDark : new Color(1f, 0.56f, 0.46f, 1f);
        }

        // ---------------------------------------------------------------- the lobby page

        private void BuildHall(Transform page)
        {
            var hall = UiFactory.CreateWindow(page, "Hall", "灵葫堂 · 对战大厅", out RectTransform body, big: true);
            UiFactory.SetLayout(hall.gameObject, flexW: 1f);
            UiFactory.AddVLayout(body.gameObject, 9f, 0, 0);

            var row = UiFactory.CreateRow(body, "Filters", 42f, 7f);
            foreach (var (label, filter) in new[] { ("全部", -1), ("竞技", 0), ("道具", 1), ("探险", 2), ("聊天", 4) })
            {
                var chip = UiFactory.CreateChip(row, label, () => { _modeFilter = filter; Refresh(); }, 102f, 40f, 19);
                chip.GetComponent<LayoutElement>().minWidth = 72f;
                _filters.Add((chip, filter));
            }
            _roomCountText = UiFactory.CreateLabel(row, string.Empty, 18, UiFactory.AccentCeladon, TextAnchor.MiddleRight);
            UiFactory.SetLayout(_roomCountText.gameObject, prefH: 40f, flexW: 1f);
            UiFactory.CreateIconButton(row, "refresh", _ctx.App.RequestRefreshLobby, 42f);

            var grid = UiFactory.CreateCardGrid(body, "Rooms", out _roomList, 272f, 128f, 9f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);

            var main = UiFactory.CreateRow(body, "Main", 62f, 10f);
            AddMain(main, "快速加入", "cta_red", () => _ctx.App.RequestQuickJoin(RoomGameType.CompetitiveNoItem));
            AddMain(main, "创建房间", "cta_jade", () => _createModal.gameObject.SetActive(true));
            AddMain(main, "英雄图鉴", "cta_cream", PickHero);
        }

        private void PickHero() => HeroGalleryModalView.Open(_ctx, _ctx.Store.GameInfo?.RoleId ?? 1, (role, slug) =>
        {
            _ctx.App.ChooseHero(role);
            RefreshTopBar();
        });

        private static void AddMain(Transform row, string label, string skin, Action onClick) =>
            UiFactory.SetLayout(UiFactory.CreateCta(row, label, onClick, 27, skin).gameObject, prefH: 62f, flexW: 1f);

        private void BuildPlayers(Transform side)
        {
            var window = UiFactory.CreateWindow(side, "Players", "在线道友", out RectTransform body, out _playerCountText);
            UiFactory.SetLayout(window.gameObject, prefH: 200f, flexH: 1f);
            UiFactory.Stretch(body, 24f, 26f, 24f, 54f);
            UiFactory.Stretch(UiFactory.CreateScrollView(body, "List", out _playerList, spacing: 3f));
        }

        private void BuildChat(Transform side)
        {
            var window = UiFactory.CreateWindow(side, "Chat", "大厅聊天", out RectTransform body);
            UiFactory.SetLayout(window.gameObject, prefH: 200f, flexH: 1f);
            UiFactory.Stretch(body, 28f, 26f, 28f, 54f);
            UiFactory.AddVLayout(body.gameObject, 6f, 0, 0);
            var log = UiFactory.CreateChatLog(body, "Log", out _chatLog);
            UiFactory.SetLayout(log.gameObject, flexW: 1f, flexH: 1f);

            _whisperBar = UiFactory.CreateRow(body, "Whisper", 30f);
            _whisperText = UiFactory.CreateLabel(_whisperBar, string.Empty, 15, UiFactory.AccentVermilion);
            UiFactory.SetLayout(_whisperText.gameObject, prefH: 30f, flexW: 1f);
            UiFactory.CreateButton(_whisperBar, "回公屏", () => SetWhisper(0, null), UiFactory.AccentMuted, fontSize: 15, width: 84f, height: 30f);
            _whisperBar.gameObject.SetActive(false);

            _chatInput = UiFactory.CreateChatBar(body, "说点什么…", SendChat, out RectTransform bar);
            var bugle = UiFactory.CreateIconButton(bar, "bugle", ToggleBugle, 42f);
            bugle.transform.SetAsFirstSibling();
            _bugleDisc = bugle.GetComponent<Image>();
        }

        private void ToggleBugle()
        {
            _bugle = !_bugle;
            UiFactory.Dress(_bugleDisc, _bugle ? "disc_jade" : "disc_cream", UiFactory.AccentMuted);
            UiFactory.SetHint(_chatInput, _bugle ? "小喇叭：全区都能看到" : "说点什么…");
        }

        /// <summary>What is typed next goes to this player only. 0: to everybody again.</summary>
        public void SetWhisper(uint uin, string name)
        {
            _whisperUin = uin;
            _whisperText.text = $"悄悄对 {name} 说";
            _whisperBar.gameObject.SetActive(uin > 0);
        }

        private void SendChat(string text)
        {
            if (_whisperUin > 0) _ctx.App.RequestSendAcrossSectionChat(_whisperUin, text);
            else _ctx.App.RequestSendLobbyChat(text, _bugle);
        }

        public void Refresh()
        {
            RefreshTopBar();
            var s = _ctx.Store;
            foreach (var (chip, filter) in _filters) UiFactory.SetChip(chip, filter == _modeFilter);

            // The lobby is polled every few seconds. Lists that did not change stay as they are, so a click is never lost.
            var print = new StringBuilder().Append(_modeFilter);
            foreach (var r in s.Rooms)
                print.Append('|').Append(r.RoomId).Append(r.Name).Append(',').Append(r.MapId).Append(',').Append(r.CurrentPlayers).Append(',').Append(r.Capacity).Append(',').Append((int)r.GameType).Append(',').Append((int)r.RoomFlag);
            if (print.ToString() != _shownRooms)
            {
                _shownRooms = print.ToString();
                RebuildRooms();
            }

            print.Clear().Append(s.Uin);
            foreach (var p in s.OnlinePlayers) print.Append('|').Append(p.Uin).Append(p.Nickname).Append(p.GameInfo?.RoleId ?? 0).Append(',').Append(p.GameInfo?.Degree ?? 0);
            if (print.ToString() != _shownPlayers)
            {
                _shownPlayers = print.ToString();
                RebuildPlayers();
            }

            if (s.LobbyChatRevision != _shownChatRevision)
            {
                _shownChatRevision = s.LobbyChatRevision;
                UiFactory.FillChatLog(_chatLog, s.LobbyChat);
            }
        }

        private void RebuildRooms()
        {
            UiFactory.ClearChildren(_roomList);
            int shown = 0;
            foreach (var room in _ctx.Store.Rooms)
            {
                if (_modeFilter >= 0 && (int)room.GameType != _modeFilter) continue;
                shown++;
                AddRoomCard(room);
            }
            if (shown == 0) UiFactory.CreateEmptyNote(_roomList, "这里还没有房间，点「创建房间」当房主吧");
            _roomCountText.text = UiFactory.IsNarrow ? string.Empty : $"在线房间 {shown}";
        }

        private void AddRoomCard(RoomListEntryData room)
        {
            bool waiting = (room.RoomFlag & RoomListFlag.Preparing) != 0;
            var card = UiFactory.CreateSkinned(_roomList, $"Room_{room.RoomId}", "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.MakeClickable(card, () => ClickRoom(room, waiting));

            var picture = UiFactory.CreateFramedPicture(card, "Map", RoomPicture(room), 0.03f);
            var place = (RectTransform)picture.transform.parent;
            place.anchorMin = Vector2.zero;
            place.anchorMax = new Vector2(0.47f, 1f);
            place.offsetMin = new Vector2(11f, 11f);
            place.offsetMax = new Vector2(0f, -11f);
            if (room.MapId != 0)
            {
                var caption = UiFactory.CreatePanel(picture.transform, "Caption", new Color(0.03f, 0.10f, 0.08f, 0.62f));
                caption.anchorMin = Vector2.zero;
                caption.anchorMax = new Vector2(1f, 0f);
                caption.offsetMin = Vector2.zero;
                caption.offsetMax = new Vector2(0f, 23f);
                caption.GetComponent<Image>().raycastTarget = false;
                UiFactory.Stretch(UiFactory.CreateLabel(caption, UiFactory.MapName(_ctx.Catalogs, room.MapId), 14, UiFactory.TextOnDark, TextAnchor.MiddleCenter).rectTransform, 12f, 3f, 12f, 0f);
            }
            if ((room.RoomFlag & RoomListFlag.Password) != 0)
                UiFactory.Place(UiFactory.CreateIcon(place, "lock", 30f), 1f, 1f, -6f, -6f, 30f, 30f);

            var info = UiFactory.CreateEmpty(card, "Info");
            info.anchorMin = new Vector2(0.47f, 0f);
            info.anchorMax = Vector2.one;
            info.offsetMin = new Vector2(11f, 13f);
            info.offsetMax = new Vector2(-13f, -13f);
            UiFactory.AddVLayout(info.gameObject, 5f, 0, 0, TextAnchor.MiddleLeft);
            var title = UiFactory.CreateText(info, $"#{room.RoomId}\u00A0{room.Name}", 18, style: FontStyle.Bold); // no line break after the number
            title.lineSpacing = 0.9f;
            UiFactory.SetLayout(title.gameObject, prefH: 42f);

            var tags = UiFactory.CreateRow(info, "Tags", 25f, 5f);
            UiFactory.CreateTag(tags, ModeLabel(room.GameType), ModeColor(room.GameType), 15, 72f, 25f);
            if ((room.RoomFlag & RoomListFlag.FreeRule) != 0) UiFactory.CreateTag(tags, "自由", UiFactory.TagGrey, 15, 62f, 25f);

            var state = UiFactory.CreateRow(info, "State", 24f, 5f);
            UiFactory.CreateIcon(state, "friends", 23f);
            var people = UiFactory.CreateLabel(state, $"{room.CurrentPlayers}/{room.Capacity}", 17);
            UiFactory.SetLayout(people.gameObject, prefW: 36f, prefH: 24f);
            var now = UiFactory.CreateLabel(state, waiting ? "等待中" : "对战中", 17, waiting ? new Color(0.05f, 0.46f, 0.20f, 1f) : new Color(0.10f, 0.32f, 0.72f, 1f));
            UiFactory.SetLayout(now.gameObject, prefH: 24f, flexW: 1f);
        }

        private Sprite RoomPicture(RoomListEntryData room)
        {
            string family = room.GameType == RoomGameType.Adventure ? "pve" : _ctx.Catalogs.MapsById.TryGetValue(room.MapId, out var map) ? map.Family : null;
            Sprite cover = string.IsNullOrEmpty(family) ? null : _ctx.Art.GetMapFamilySprite(family);
            return cover != null ? cover : _ctx.Art.GetMapFamilySprite("town");
        }

        private void ClickRoom(RoomListEntryData room, bool waiting)
        {
            if (!waiting) _ctx.Store.PushToast("这个房间正在对战，等这一局结束再进吧");
            else if ((room.RoomFlag & RoomListFlag.Password) != 0)
                UiDialogs.Prompt(ShellRoot, "输入密码", $"「{room.Name}」设了密码", "房间密码", "进入房间", typed => _ctx.App.RequestEnterRoom(room.RoomId, room.Name, typed), password: true);
            else _ctx.App.RequestEnterRoom(room.RoomId, room.Name, string.Empty);
        }

        private void RebuildPlayers()
        {
            var s = _ctx.Store;
            UiFactory.ClearChildren(_playerList);
            _playerCountText.text = $"在线道友 · {s.OnlinePlayers.Count}";
            foreach (var p in s.OnlinePlayers)
            {
                bool me = p.Uin == s.Uin;
                var row = UiFactory.CreateSkinned(_playerList, $"Player_{p.Uin}", "row", UiFactory.BgSlateLight);
                UiFactory.AddHLayout(row.gameObject, 7f, 8, 3);
                UiFactory.SetLayout(row.gameObject, prefH: 52f);
                byte role = p.GameInfo?.RoleId ?? 1;
                UiFactory.CreateAvatar(row, me ? UiFactory.MyFace(role) : _ctx.Art.GetRoleAvatarSprite(role), 44f);
                var words = UiFactory.CreateEmpty(row, "Words");
                UiFactory.SetLayout(words.gameObject, prefH: 46f, flexW: 1f);
                var name = UiFactory.CreateLabel(words, p.Nickname, 18, me ? UiFactory.AccentCeladon : UiFactory.TextInk);
                UiFactory.Stretch(name.rectTransform, 0f, 19f, 0f, 2f);
                var rank = UiFactory.CreateLabel(words, UiFactory.RankTitle(p.GameInfo?.Degree ?? 1), 14, UiFactory.TextSubtle, style: FontStyle.Normal);
                UiFactory.Stretch(rank.rectTransform, 0f, 1f, 0f, 27f);
                if (me) continue;
                UiFactory.CreateIconButton(row, "chat", () => SetWhisper(p.Uin, p.Nickname), 40f);
                UiFactory.CreateDisc(row, "disc_plus", () => _ctx.App.RequestAddFriend(p.Uin, "大厅结交道友"), 40f);
            }
        }

        // ---------------------------------------------------------------- new room

        private void BuildCreateDialog()
        {
            _createModal = UiFactory.CreateModal(ShellRoot, "CreateRoomModal", "创建房间", 640f, 470f, out RectTransform body);
            UiFactory.AddVLayout(body.gameObject, 12f, 4, 4);

            var modes = UiFactory.CreateRow(body, "Modes", 138f, 10f);
            foreach (var (type, cover) in new[] { (RoomGameType.CompetitiveNoItem, "town"), (RoomGameType.CompetitiveItem, "bomb"), (RoomGameType.Adventure, "pve"), (RoomGameType.Chat, "water") })
            {
                var card = UiFactory.CreateSkinned(modes, "Mode_" + type, "card", UiFactory.BgSlateLight, blocksClicks: true);
                UiFactory.SetLayout(card.gameObject, prefH: 138f, flexW: 1f);
                UiFactory.MakeClickable(card, () => SetCreateType(type));
                UiFactory.Stretch((RectTransform)UiFactory.CreateFramedPicture(card, "Cover", _ctx.Art.GetMapFamilySprite(cover), 0.03f).transform.parent, 10f, 42f, 10f, 10f);
                var label = UiFactory.CreateLabel(card, ModeLabel(type), 20, align: TextAnchor.MiddleCenter);
                UiFactory.Stretch(label.rectTransform, 8f, 12f, 8f, 98f);
                _createModes.Add((card.GetComponent<Image>(), type));
            }

            _createName = AddField(body, "房间名", "给房间起个名字", "灵葫演武场");
            _createPassword = AddField(body, "密码", "不填就是公开房间", string.Empty);
            _createFree = UiFactory.CreateToggle(body, "自由组队：大家可以自己选队伍", false);
            var foot = UiFactory.CreateRow(body, "Foot", 60f, 0f, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(UiFactory.CreateCta(foot, "创建房间", ConfirmCreate, 26).gameObject, prefW: 300f, prefH: 60f);
            SetCreateType(_createType);
        }

        private static InputField AddField(Transform body, string label, string hint, string value)
        {
            var row = UiFactory.CreateRow(body, "Field_" + label, 44f, 10f);
            UiFactory.SetLayout(UiFactory.CreateLabel(row, label, 18).gameObject, prefW: 66f, prefH: 44f);
            return UiFactory.CreateInputField(row, hint, value, height: 44f);
        }

        private void SetCreateType(RoomGameType type)
        {
            _createType = type;
            foreach (var (card, kind) in _createModes)
            {
                UiFactory.SetCard(card, kind == type);
            }
        }

        private void ConfirmCreate()
        {
            string name = string.IsNullOrWhiteSpace(_createName.text) ? "灵葫演武场" : _createName.text.Trim();
            string password = _createPassword.text.Trim();
            RoomPropertyFlag flag = RoomPropertyFlag.Standard;
            if (!string.IsNullOrEmpty(password)) flag |= RoomPropertyFlag.Password;
            if (_createFree.isOn) flag |= RoomPropertyFlag.FreeRule;
            _createModal.gameObject.SetActive(false);
            _ctx.App.RequestCreateRoom(name, flag, _createType, password);
        }

        // ---------------------------------------------------------------- settings

        private void BuildSettingsDialog()
        {
            bool keys = !Application.isMobilePlatform;
            _settingsModal = UiFactory.CreateModal(ShellRoot, "SettingsModal", "设置", 560f, keys ? 516f : 440f, out RectTransform body);
            UiFactory.AddVLayout(body.gameObject, 6f, 6, 2);
            _masterSlider = UiFactory.CreateSlider(body, "总音量", 0f, 1f, 0.85f, _ => PushSettings());
            _bgmSlider = UiFactory.CreateSlider(body, "音乐", 0f, 1f, 0.38f, _ => PushSettings());
            _sfxSlider = UiFactory.CreateSlider(body, "音效", 0f, 1f, 0.72f, _ => PushSettings());
            _zoomSlider = UiFactory.CreateSlider(body, "镜头远近", 0.75f, 1.30f, 1.0f, _ => PushSettings());
            UiFactory.CreateLine(body);
            _muteToggle = UiFactory.CreateToggle(body, "静音", false, _ => PushSettings());
            _touchToggle = UiFactory.CreateToggle(body, "对局里总是显示触屏摇杆和按键", false, _ => PushSettings());
            UiFactory.CreateToggle(body, "经典显示：对局里大家都用默认外观（下一局生效）", _ctx.App.ClassicDisplay, _ctx.App.SetClassicDisplay);
            if (keys)
            {
                UiFactory.CreateLine(body);
                var guide = UiFactory.CreateText(body, "移动 WASD 或方向键 · 放糖泡 空格或 J · 道具 1 到 6\n绝技 F · 取消 C · 表情 E · 聊天 回车 · 菜单 Esc", 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                guide.lineSpacing = 1.15f;
                UiFactory.SetLayout(guide.gameObject, prefH: 52f);
            }
            var foot = UiFactory.CreateRow(body, "Foot", 46f, 0f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(foot, "完成", () => _settingsModal.gameObject.SetActive(false), width: 180f, height: 46f, fontSize: 20);
        }

        public void ApplySavedSettings(float master, float bgm, float sfx, bool muted, float zoom, bool forceTouch = false)
        {
            _masterSlider.SetValueWithoutNotify(master);
            _bgmSlider.SetValueWithoutNotify(bgm);
            _sfxSlider.SetValueWithoutNotify(sfx);
            _zoomSlider.SetValueWithoutNotify(zoom);
            foreach (var slider in new[] { _masterSlider, _bgmSlider, _sfxSlider, _zoomSlider }) UiFactory.ShowPercent(slider);
            _muteToggle.SetIsOnWithoutNotify(muted);
            _touchToggle.SetIsOnWithoutNotify(forceTouch);
        }

        private void PushSettings() =>
            _ctx.App.ApplySettings(_masterSlider.value, _bgmSlider.value, _sfxSlider.value, _muteToggle.isOn, _zoomSlider.value, _touchToggle.isOn);

        // ---------------------------------------------------------------- record

        private void OpenProfile()
        {
            if (_profileModal != null) UnityEngine.Object.Destroy(_profileModal.gameObject);
            var s = _ctx.Store;
            var g = s.GameInfo ?? new GameInfoData();
            var rank = StaticCatalogs.GetCompetitiveRankInfo(g.Point);
            var adventure = StaticCatalogs.GetAdventureRankInfo(g.ExtPoint);
            uint games = g.WinNum + g.LossNum + g.EqualNum;

            _profileModal = UiFactory.CreateModal(ShellRoot, "ProfileModal", "我的战绩", 800f, 490f, out RectTransform body);
            UiFactory.AddHLayout(body.gameObject, 18f, 2, 2).childForceExpandHeight = true;

            var portrait = UiFactory.CreateSkinned(body, "Portrait", "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(portrait.gameObject, prefW: 226f);
            UiFactory.Place(UiFactory.CreatePicture(portrait, "Pedestal", UiFactory.Skin("pedestal")), 0.5f, 0f, 0f, 84f, 176f, 68f);
            string slug = _ctx.Art.LocalHeroSkinSlug;
            Sprite figure = string.IsNullOrEmpty(slug) ? null : _ctx.Art.GetMythFigureSprite(slug);
            UiFactory.Place(UiFactory.CreatePicture(portrait, "Figure", figure != null ? figure : _ctx.Art.GetRoleFigureSprite(g.RoleId > 0 ? g.RoleId : (byte)1)), 0.5f, 0f, 0f, 112f, 216f, 270f);
            var name = UiFactory.CreateLabel(portrait, s.Nickname, 24, align: TextAnchor.MiddleCenter);
            UiFactory.Place(name, 0.5f, 0f, 0f, 42f, 196f, 34f);
            UiFactory.Place(UiFactory.CreateLabel(portrait, $"账号 {s.Uin}", 15, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal), 0.5f, 0f, 0f, 20f, 196f, 22f);

            var right = UiFactory.CreateEmpty(body, "Record");
            UiFactory.SetLayout(right.gameObject, flexW: 1f);
            UiFactory.AddVLayout(right.gameObject, 14f, 0, 6);
            AddRankHead(right, "竞技", UiFactory.TagGreen, UiFactory.RankTitle(rank.degree), $"{UiFactory.Number(g.Point)} / {UiFactory.Number(rank.nextPoints)} 分");
            UiFactory.SetBar(UiFactory.CreateBar(right, "RankBar", new Color(0.95f, 0.66f, 0.12f, 1f)), rank.progress);
            var row = UiFactory.CreateRow(right, "Games", 46f, 4f);
            UiFactory.CreateFigure(row, "胜", UiFactory.Number(g.WinNum));
            UiFactory.CreateFigure(row, "负", UiFactory.Number(g.LossNum));
            UiFactory.CreateFigure(row, "平", UiFactory.Number(g.EqualNum));
            UiFactory.CreateFigure(row, "胜率", games > 0 ? $"{g.WinNum * 100f / games:F0}%" : "--", UiFactory.AccentVermilion);
            UiFactory.CreateLine(right);
            AddRankHead(right, "探险", UiFactory.TagPurple, $"{adventure.level} 级", $"{UiFactory.Number(g.ExtPoint)} / {UiFactory.Number(adventure.nextPoints)} 经验");
            UiFactory.SetBar(UiFactory.CreateBar(right, "AdventureBar", new Color(0.20f, 0.66f, 0.34f, 1f)), adventure.progress);
            row = UiFactory.CreateRow(right, "Adventures", 46f, 4f);
            UiFactory.CreateFigure(row, "过关", UiFactory.Number(g.ExtWinNum));
            UiFactory.CreateFigure(row, "失败", UiFactory.Number(g.ExtLossNum));
            UiFactory.CreateFigure(row, "平", UiFactory.Number(g.ExtEqualNum));
            UiFactory.CreateFigure(row, "荣誉", UiFactory.Number(s.Honor), UiFactory.AccentGold);
            UiFactory.CreateLine(right);
            row = UiFactory.CreateRow(right, "Ties", 46f, 4f);
            UiFactory.CreateFigure(row, "家族", s.KinBase != null ? s.KinBase.Name : "未加入");
            UiFactory.CreateFigure(row, "道侣", s.Marriage != null && s.Marriage.IsMarried ? s.Marriage.SpouseNickname : "暂无");
            UiFactory.CreateFigure(row, "背包物品", UiFactory.Number(s.Inventory.Count));
            _profileModal.gameObject.SetActive(true);
        }

        private static void AddRankHead(Transform parent, string kind, Color color, string rank, string points)
        {
            var row = UiFactory.CreateRow(parent, "Head_" + kind, 32f, 10f);
            UiFactory.CreateTag(row, kind, color, 16, 72f, 28f);
            UiFactory.SetLayout(UiFactory.CreateLabel(row, rank, 22).gameObject, prefH: 32f, flexW: 1f);
            UiFactory.SetLayout(UiFactory.CreateLabel(row, points, 16, UiFactory.TextSubtle, TextAnchor.MiddleRight, FontStyle.Normal).gameObject, prefW: 210f, prefH: 32f);
        }

        // ---------------------------------------------------------------- kinds of match, the same words and colours everywhere

        public static string ModeLabel(RoomGameType t)
        {
            switch (t)
            {
                case RoomGameType.CompetitiveItem: return "道具";
                case RoomGameType.Adventure: return "探险";
                case RoomGameType.CompetitiveLoot: return "夺宝";
                case RoomGameType.Chat: return "聊天";
                default: return "竞技";
            }
        }

        public static Color ModeColor(RoomGameType t)
        {
            switch (t)
            {
                case RoomGameType.CompetitiveItem: return UiFactory.TagOrange;
                case RoomGameType.Adventure: return UiFactory.TagPurple;
                case RoomGameType.CompetitiveLoot: return UiFactory.TagRed;
                case RoomGameType.Chat: return UiFactory.TagBlue;
                default: return UiFactory.TagGreen;
            }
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
                (106, "秘境寻宝组队", 1101, 3, 4, RoomGameType.Adventure, true),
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
    }
}
