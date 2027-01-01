using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// The waiting room: eight seats with the whole figure of everyone, and beside them the map, the teams, the hero, the
    /// chat and the button that starts the match.
    /// </summary>
    public sealed class RoomPanelView
    {
        private readonly UiContext _ctx;
        public readonly RectTransform Root;

        private sealed class Seat
        {
            public byte Id;
            public Image Card, NameCard, Ribbon, Crown, Ready, Pedestal, Figure, Plate, Padlock;
            public Text RibbonText, NameText, EmptyText;
            public Button Kick, Lock;
            public RoomMemberData Member;
            public bool Closed;
        }

        private readonly Seat[] _seats = new Seat[8];
        private Text _titleText, _modeTag, _mapCaption, _ctaText, _cardsText;
        private Button _backgroundButton, _settingsButton, _mapButton, _modeButton, _cta;
        private WeddingConfirmNotifyData _askedWedding;
        private Image _ctaImage, _mapDice;
        private CoverPicture _mapPicture;
        private RectTransform _ownerRow, _chatLog;
        private readonly Button[] _teamButtons = new Button[8];
        private int _shownChatRevision = -1;

        // Room theme: the background the owner wears, seen by everyone behind the seats
        private RectTransform _seatField;
        private CoverPicture _theme;
        private Text _themeCaption;

        private readonly MapPickerDialog _mapPicker;
        private RectTransform _settingsModal, _cardsModal;
        private InputField _nameInput, _passwordInput;
        private Toggle _freeToggle;
        private readonly List<(ushort item, Button button)> _cardButtons = new List<(ushort, Button)>();

        public RoomPanelView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            Root = UiFactory.CreatePanel(parent, "RoomPanel", UiFactory.BgInkDeep);
            UiFactory.Stretch(Root);
            UiFactory.AttachBackdropImage(Root, _ctx.Art.GetRoomBgSprite());

            var safe = UiFactory.CreateEmpty(Root, "SafeWrap");
            UiFactory.Stretch(safe);
            safe.gameObject.AddComponent<SafeAreaFitter>();

            var page = UiFactory.CreatePage(safe, "Room", top: 74f);
            BuildSeats(page);
            BuildSide(page);
            BuildHeader(safe);

            _mapPicker = new MapPickerDialog(Root, ctx);
            BuildSettingsDialog();
            BuildCardsDialog();
        }

        public void SetVisible(bool visible) => Root.gameObject.SetActive(visible);

        // ---------------------------------------------------------------- header

        private void BuildHeader(Transform safe)
        {
            var wrap = UiFactory.CreateEmpty(safe, "HeaderWrap");
            wrap.anchorMin = new Vector2(0f, 1f);
            wrap.anchorMax = wrap.pivot = Vector2.one;
            wrap.sizeDelta = new Vector2(0f, 70f);
            var header = UiFactory.CreateSkinned(wrap, "Header", "top_bar", UiFactory.BgHudDark, blocksClicks: true);
            UiFactory.Stretch(header, 0f, 4f, 0f, 8f);
            var fit = wrap.gameObject.AddComponent<PageFit>();
            fit.Page = header;
            fit.Fit();
            UiFactory.AddHLayout(header.gameObject, 8f, 52, 6).padding.right += (int)UiFactory.CornerRoom;

            _titleText = UiFactory.CreateTitle(header, string.Empty, 25);
            _titleText.alignment = TextAnchor.MiddleLeft;
            UiFactory.SetLayout(_titleText.gameObject, prefH: 40f, flexW: 1f);
            _modeTag = UiFactory.CreateTag(header, string.Empty, UiFactory.TagGreen, 17, 92f, 32f);
            _backgroundButton = AddHeaderButton(header, "换背景", UiFactory.AccentMuted, _ctx.App.RequestCycleChatBackground);
            AddHeaderButton(header, "活动", UiFactory.AccentGold, () => ActivityWorkshopModalView.Open(_ctx, inRoom: true, PickHero));
            AddHeaderButton(header, "藏宝室", UiFactory.AccentMuted, _ctx.App.RequestEnterTreasureRoom);
            _settingsButton = AddHeaderButton(header, "房间设置", UiFactory.AccentMuted, OpenSettings);
            AddHeaderButton(header, "离开房间", UiFactory.AccentVermilion, _ctx.App.RequestLeaveRoom);
        }

        private static Button AddHeaderButton(Transform header, string label, Color look, Action onClick)
        {
            float width = 52f + label.Length * 18f;
            var btn = UiFactory.CreateButton(header, label, onClick, look, fontSize: 18, width: width, height: 38f);
            btn.GetComponent<LayoutElement>().minWidth = width - 22f;
            return btn;
        }

        // ---------------------------------------------------------------- seats

        private void BuildSeats(Transform page)
        {
            _seatField = UiFactory.CreateEmpty(page, "Seats");
            UiFactory.SetLayout(_seatField.gameObject, flexW: 1f);
            UiFactory.AddVLayout(_seatField.gameObject, 6f, 0, 0);

            // Most of what is cut off a theme picture comes off its foot: its scenery is at the top.
            _theme = UiFactory.CreateFramedPicture(_seatField, "Theme", null);
            _theme.FocusY = 1f;
            var place = (RectTransform)_theme.transform.parent;
            place.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            UiFactory.Stretch(place);
            var strip = UiFactory.CreateSkinned(place, "Caption", "capsule_dark", UiFactory.BgHudDark);
            UiFactory.Place(strip, 0.5f, 1f, 0f, -7f, 430f, 30f);
            _themeCaption = UiFactory.CreateLabel(strip, string.Empty, 16, UiFactory.TextOnDark, TextAnchor.MiddleCenter);
            UiFactory.Stretch(_themeCaption.rectTransform, 18f, 2f, 18f, 2f);

            for (int row = 0; row < 2; row++)
            {
                var line = UiFactory.CreateEmpty(_seatField, "Row");
                UiFactory.SetLayout(line.gameObject, prefH: 100f, flexH: 1f);
                UiFactory.AddHLayout(line.gameObject, 6f, 0, 0).childForceExpandHeight = true;
                for (int i = 0; i < 4; i++) _seats[row * 4 + i] = BuildSeat(line, (byte)(row * 4 + i + 1));
            }
        }

        private Seat BuildSeat(Transform row, byte id)
        {
            var card = UiFactory.CreateSkinned(row, $"Seat_{id}", "seat", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.SetLayout(card.gameObject, prefW: 0f, flexW: 1f);
            var seat = new Seat { Id = id, Card = card.GetComponent<Image>() };

            // The worn name card fills the paper: its drawing keeps its shape at the foot, the plain sky above it is stretched.
            seat.NameCard = UiFactory.CreatePicture(card, "NameCard", null);
            seat.NameCard.preserveAspect = false;
            seat.NameCard.type = Image.Type.Sliced;
            seat.NameCard.gameObject.AddComponent<SliceFitter>().ByWidth = true;
            UiFactory.Stretch(seat.NameCard.rectTransform, 9f, 48f, 9f, 9f);

            seat.Pedestal = UiFactory.CreatePicture(card, "Pedestal", UiFactory.Skin("pedestal"));
            UiFactory.Place(seat.Pedestal, 0.5f, 0f, 0f, 54f, 138f, 54f);
            seat.Figure = UiFactory.CreatePicture(card, "Figure", null);
            UiFactory.Stretch(seat.Figure.rectTransform, 4f, 72f, 4f, 36f);

            var ribbon = UiFactory.CreateSkinned(card, "Ribbon", "ribbon_red", UiFactory.AccentVermilion);
            seat.Ribbon = ribbon.GetComponent<Image>();
            ribbon.anchorMin = new Vector2(0f, 1f);
            ribbon.anchorMax = Vector2.one;
            ribbon.pivot = new Vector2(0.5f, 1f);
            ribbon.offsetMin = new Vector2(7f, -42f);
            ribbon.offsetMax = new Vector2(-7f, -7f);
            seat.RibbonText = UiFactory.CreateLabel(ribbon, string.Empty, 18, UiFactory.TextOnDark, TextAnchor.MiddleCenter);
            UiFactory.AddTextShadow(seat.RibbonText.gameObject, new Color(0f, 0f, 0f, 0.55f));
            UiFactory.Stretch(seat.RibbonText.rectTransform, 26f, 1f, 26f, 1f);
            seat.Crown = UiFactory.CreatePicture(ribbon, "Crown", UiFactory.Skin("crown"));
            UiFactory.Place(seat.Crown, 0f, 0.5f, 2f, 4f, 38f, 34f);
            seat.Ready = UiFactory.CreatePicture(ribbon, "Ready", UiFactory.Skin("disc_check"));
            UiFactory.Place(seat.Ready, 1f, 0.5f, 3f, 0f, 36f, 36f);

            var plate = UiFactory.CreateSkinned(card, "Plate", "nameplate", UiFactory.AccentMuted);
            seat.Plate = plate.GetComponent<Image>();
            plate.anchorMin = Vector2.zero;
            plate.anchorMax = new Vector2(1f, 0f);
            plate.offsetMin = new Vector2(10f, 15f);
            plate.offsetMax = new Vector2(-10f, 53f);
            seat.NameText = UiFactory.CreateLabel(plate, string.Empty, 19, align: TextAnchor.MiddleCenter);
            UiFactory.Stretch(seat.NameText.rectTransform, 22f, 1f, 22f, 1f);

            seat.Kick = UiFactory.CreateDisc(card, "disc_close", () => AskKick(seat), 38f);
            UiFactory.Place(seat.Kick, 1f, 1f, -9f, -48f, 38f, 38f);

            seat.Padlock = UiFactory.CreatePicture(card, "Padlock", UiFactory.Icon("lock"));
            UiFactory.Place(seat.Padlock, 0.5f, 0.5f, 0f, 26f, 84f, 84f);
            seat.EmptyText = UiFactory.CreateLabel(card, string.Empty, 20, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            UiFactory.Place(seat.EmptyText, 0.5f, 0.5f, 0f, -36f, 150f, 30f);
            seat.Lock = UiFactory.CreateButton(card, "关闭席位", () => _ctx.App.RequestSetSeatStatus(seat.Id, !seat.Closed), UiFactory.AccentMuted, fontSize: 17, width: 132f, height: 38f);
            UiFactory.Place(seat.Lock, 0.5f, 0f, 0f, 24f, 132f, 38f);
            return seat;
        }

        private void AskKick(Seat seat)
        {
            var who = seat.Member;
            if (who == null) return;
            UiDialogs.Confirm(Root, "请出房间", $"要把「{who.Nickname}」请出房间吗？", "请出", () => _ctx.App.RequestKickPlayer(who.PlayerId, who.Uin), danger: true);
        }

        private void RefreshSeat(Seat seat, bool themed)
        {
            var s = _ctx.Store;
            var member = s.RoomMembers.Find(m => m.SeatId == seat.Id);
            seat.Member = member;
            seat.Closed = member == null && s.SeatStatus[seat.Id - 1] == EnterRoomSeatStatus.Locked;
            bool taken = member != null, me = taken && member.PlayerId == s.PlayerId, owner = taken && member.PlayerId == s.RoomOwnerId;

            // In front of a theme the figures stand in the scenery itself, the paper behind them is only a veil.
            seat.Card.color = themed ? new Color(1f, 1f, 1f, taken ? 0.34f : 0.55f) : taken ? Color.white : new Color(0.93f, 0.90f, 0.86f, 0.94f);
            foreach (var part in new Component[] { seat.Ribbon, seat.Pedestal, seat.Figure, seat.Plate }) part.gameObject.SetActive(taken);
            seat.Kick.gameObject.SetActive(taken && s.IsRoomOwner && !me);
            seat.Lock.gameObject.SetActive(!taken && s.IsRoomOwner);
            seat.EmptyText.gameObject.SetActive(!taken);
            seat.Padlock.gameObject.SetActive(seat.Closed);
            UiFactory.SetPicture(seat.NameCard, taken ? NameCardArt(member) : null);
            if (!taken)
            {
                seat.EmptyText.text = seat.Closed ? "席位已关闭" : "空席位";
                seat.Lock.GetComponentInChildren<Text>().text = seat.Closed ? "打开席位" : "关闭席位";
                return;
            }

            seat.NameCard.GetComponent<SliceFitter>().Fit();
            bool ready = member.Status == 1;
            UiFactory.Dress(seat.Ribbon, UiFactory.TeamRibbon(member.TeamId), UiFactory.TeamBadgeColor(member.TeamId));
            string team = UiFactory.TeamName(member.TeamId); // on a narrow seat the crown and the check mark say the rest
            seat.RibbonText.text = UiFactory.IsNarrow ? team : $"{team} · {(owner ? "房主" : ready ? "已准备" : "未准备")}";
            seat.Crown.gameObject.SetActive(owner);
            seat.Ready.gameObject.SetActive(ready && !owner);

            byte role = member.GameInfo != null && member.GameInfo.RoleId > 0 ? member.GameInfo.RoleId : (byte)1;
            string slug = me ? _ctx.Art.LocalHeroSkinSlug : null;
            Sprite figure = string.IsNullOrEmpty(slug) ? null : _ctx.Art.GetMythFigureSprite(slug);
            UiFactory.SetPicture(seat.Figure, figure != null ? figure : _ctx.Art.GetRoleFigureSprite(role));

            UiFactory.Dress(seat.Plate, me ? "row_on" : "nameplate", UiFactory.AccentMuted);
            seat.NameText.text = member.Nickname;
            seat.NameText.color = me ? UiFactory.GoldOnDark : UiFactory.TextInk;
        }

        /// <summary>
        /// What a member wears in a waiting-room slot, 0 for nothing. The local player is read from the live inventory,
        /// everyone else from the snapshot the server sent.
        /// </summary>
        private ushort WornItem(RoomMemberData member, string slot)
        {
            if (member == null) return 0;
            var items = member.PlayerId == _ctx.Store.PlayerId ? _ctx.Store.Inventory : member.Items;
            return _ctx.Catalogs.WornRoomItem(items, member.GameInfo != null ? member.GameInfo.RoleId : (byte)1, slot);
        }

        private Sprite NameCardArt(RoomMemberData member)
        {
            ushort item = WornItem(member, "namecard");
            return item == 0 || _ctx.Art.GetCosmeticSprite("namecard", item) == null ? null
                : _ctx.Art.GetSlicedUiSprite($"skins/namecard_{item}", new Vector4(0f, 200f, 0f, 90f));
        }

        private bool RefreshTheme()
        {
            var owner = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.RoomOwnerId);
            ushort item = WornItem(owner, "background");
            Sprite art = item != 0 ? _ctx.Art.GetCosmeticSprite("background", item) : null;
            bool themed = art != null;
            _theme.transform.parent.gameObject.SetActive(themed);
            _seatField.GetComponent<VerticalLayoutGroup>().padding = themed ? new RectOffset(8, 8, 42, 8) : new RectOffset(0, 0, 0, 0);
            if (!themed) return false;
            _theme.Show(art);
            _themeCaption.text = $"房间主题「{_ctx.Catalogs.GetItemName(item)}」 · 房主 {owner.Nickname}";
            return true;
        }

        // ---------------------------------------------------------------- side

        private void BuildSide(Transform page)
        {
            var side = UiFactory.CreateSkinned(page, "Side", "panel", UiFactory.BgSlateCard, blocksClicks: true);
            UiFactory.SetLayout(side.gameObject, prefW: 336f, minW: 300f);
            UiFactory.AddVLayout(side.gameObject, 7f, 15, 15);

            _mapPicture = UiFactory.CreateFramedPicture(side, "Map", null);
            var place = (RectTransform)_mapPicture.transform.parent;
            UiFactory.SetLayout(place.gameObject, prefH: 178f);
            _mapDice = UiFactory.CreatePicture(place, "Dice", UiFactory.Skin("dice"));
            UiFactory.Stretch(_mapDice.rectTransform, 30f, 34f, 30f, 18f);
            _mapCaption = UiFactory.CreateTag(place, string.Empty, UiFactory.TagGreen, 17, 206f, 32f);
            UiFactory.Place(_mapCaption.transform.parent, 0.5f, 0f, 0f, 1f, 206f, 32f);

            _ownerRow = UiFactory.CreateRow(side, "OwnerRow", 42f, 7f);
            _mapButton = AddHalf(_ownerRow, "选择地图", UiFactory.AccentMuted, () => _mapPicker.Open());
            _modeButton = AddHalf(_ownerRow, "切换模式", UiFactory.AccentMuted, PickMode);

            for (int row = 0; row < 2; row++)
            {
                var line = UiFactory.CreateRow(side, "Teams", 36f, 5f);
                for (int i = 0; i < 4; i++)
                {
                    byte team = (byte)(row * 4 + i + 1);
                    _teamButtons[team - 1] = UiFactory.CreateRibbonButton(line, UiFactory.TeamName(team), UiFactory.TeamRibbon(team), () => _ctx.App.RequestChangeTeam(team), 17, 36f);
                    var mark = UiFactory.CreatePicture(_teamButtons[team - 1].transform, "Mark", UiFactory.Skin("disc_check"));
                    UiFactory.Place(mark, 1f, 1f, 3f, 6f, 20f, 20f);
                }
            }

            var mine = UiFactory.CreateRow(side, "Mine", 42f, 7f);
            AddHalf(mine, "更换英雄", UiFactory.AccentCeladon, PickHero);
            _cardsText = AddHalf(mine, "功能卡", UiFactory.AccentMuted, () => { _cardsModal.gameObject.SetActive(true); RefreshCards(); }).GetComponentInChildren<Text>();

            var log = UiFactory.CreateChatLog(side, "Log", out _chatLog);
            UiFactory.Dress(log.GetComponent<Image>(), "well", UiFactory.BgSlateLight);
            UiFactory.Stretch((RectTransform)_chatLog.parent, 9f, 6f, 9f, 6f);
            UiFactory.SetLayout(log.gameObject, prefH: 60f, flexW: 1f, flexH: 1f);
            UiFactory.CreateChatBar(side, "和大家说点什么…", _ctx.App.RequestSendRoomChat, out _);

            _cta = UiFactory.CreateCta(side, "开始对战", OnCta, 31);
            UiFactory.SetLayout(_cta.gameObject, prefH: 68f);
            _ctaImage = _cta.GetComponent<Image>();
            _ctaText = _cta.GetComponentInChildren<Text>();
        }

        private static Button AddHalf(Transform row, string label, Color look, Action onClick)
        {
            var btn = UiFactory.CreateButton(row, label, onClick, look, fontSize: 18, height: 42f);
            UiFactory.SetLayout(btn.gameObject, prefW: 0f, flexW: 1f);
            return btn;
        }

        private void PickMode()
        {
            var choices = new List<(Sprite, string, string, Action)>();
            foreach (var (type, cover, note) in new[]
            {
                (RoomGameType.CompetitiveNoItem, "town", "比走位和放泡"), (RoomGameType.CompetitiveItem, "bomb", "多了道具更热闹"),
                (RoomGameType.Adventure, "pve", "最多 4 人闯关"), (RoomGameType.Chat, "water", "只聊天，不对战")
            })
                choices.Add((_ctx.Art.GetMapFamilySprite(cover), LobbyAndNavView.ModeLabel(type), note, () => _ctx.App.RequestChangeRoomType(type)));
            UiDialogs.Pick(Root, "切换模式", string.Empty, choices);
        }

        private void PickHero()
        {
            var me = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.PlayerId);
            HeroGalleryModalView.Open(_ctx, me?.GameInfo?.RoleId ?? 1, (role, slug) =>
            {
                _ctx.App.ChooseHero(role);
                Refresh();
            });
        }

        private bool AmReady()
        {
            var me = _ctx.Store.RoomMembers.Find(m => m.PlayerId == _ctx.Store.PlayerId);
            return me != null && me.Status == 1;
        }

        private void OnCta()
        {
            if (_ctx.Store.GameType == RoomGameType.Chat) PickWedding();
            else if (_ctx.Store.IsRoomOwner) _ctx.App.RequestStartGame();
            else _ctx.App.RequestSetReady(!AmReady());
        }

        // A wedding is held in a chat room, by its owner, with the partner present.
        private bool MayWed(ClientStateStore s) => s.GameType == RoomGameType.Chat && s.IsRoomOwner && s.Marriage != null && s.Marriage.IsMarried
            && s.RoomMembers.Exists(m => m.Uin == s.Marriage.MarriageUin);

        private void PickWedding() => UiDialogs.Pick(Root, "举办婚礼", string.Empty, new List<(Sprite, string, string, Action)>
        {
            (_ctx.Art.GetMapFamilySprite("town"), "中式婚礼", "在中式礼堂", () => _ctx.App.RequestStartWedding(1)),
            (_ctx.Art.GetMapFamilySprite("water"), "西式婚礼", "在西式教堂", () => _ctx.App.RequestStartWedding(0))
        });

        public void Refresh()
        {
            var s = _ctx.Store;
            bool owner = s.IsRoomOwner, chat = s.GameType == RoomGameType.Chat;
            _titleText.text = $"房间 #{s.RoomId} · {s.RoomName}";
            UiFactory.SetTag(_modeTag, LobbyAndNavView.ModeLabel(s.GameType), LobbyAndNavView.ModeColor(s.GameType));
            _backgroundButton.gameObject.SetActive(chat && owner);
            _settingsButton.gameObject.SetActive(owner);

            _ownerRow.gameObject.SetActive(owner);
            _mapButton.gameObject.SetActive(!chat);
            Sprite picture = chat ? _ctx.Art.GetChatBgSprite(s.RoomBackgroundId % 10u) : s.MapId == 0 ? null : _ctx.Art.GetMapThumbSprite(s.MapId, big: true);
            _mapPicture.Show(picture);
            _mapDice.gameObject.SetActive(!chat && s.MapId == 0);
            _mapCaption.text = chat ? "聊天室" : UiFactory.MapName(_ctx.Catalogs, s.MapId);

            for (byte team = 1; team <= 8; team++)
                _teamButtons[team - 1].transform.Find("Mark").gameObject.SetActive(team == s.LocalTeamId);

            bool themed = RefreshTheme();
            foreach (var seat in _seats) RefreshSeat(seat, themed);

            _cta.gameObject.SetActive(!chat || MayWed(s));
            bool ready = !owner && AmReady();
            UiFactory.Dress(_ctaImage, ready ? "cta_cream" : "cta_red", UiFactory.AccentVermilion);
            _ctaText.text = chat ? "举办婚礼" : owner ? "开始对战" : ready ? "取消准备" : "准备";
            if (s.PendingWeddings.Count > 0 && s.PendingWeddings[0] != _askedWedding)
            {
                var asked = _askedWedding = s.PendingWeddings[0];
                UiDialogs.Confirm(Root, "婚礼邀请", $"{asked.Nickname} 邀请你现在举行婚礼", "同意", () => _ctx.App.RequestAnswerWedding(asked.ProposerUin, true),
                    no: "婉拒", onNo: () => _ctx.App.RequestAnswerWedding(asked.ProposerUin, false));
            }

            int on = 0;
            foreach (var (item, _) in _cardButtons) if (s.HasActiveItem(item)) on++;
            _cardsText.text = on > 0 ? $"功能卡 · {on}" : "功能卡";
            if (_cardsModal.gameObject.activeSelf) RefreshCards();

            if (s.RoomChatRevision != _shownChatRevision)
            {
                _shownChatRevision = s.RoomChatRevision;
                UiFactory.FillChatLog(_chatLog, s.RoomChat);
            }
        }

        // ---------------------------------------------------------------- dialogs

        private void BuildCardsDialog()
        {
            _cardsModal = UiFactory.CreateModal(Root, "CardsModal", "功能卡", 620f, 410f, out RectTransform body);
            UiFactory.AddVLayout(body.gameObject, 9f, 2, 4);
            foreach (var (item, name, note) in new[]
            {
                (SpecialItemIds.CompetitiveAiCard, "AI 对战卡", "人不够的时候，电脑来当对手"),
                (SpecialItemIds.SinglePlayerAdventureCard, "单人探险卡", "一个人也能出发探险"),
                (SpecialItemIds.SinglePlayerBossCard, "单人首领卡", $"一个人也能挑战首领，比如在「{UiFactory.MapName(_ctx.Catalogs, 11)}」")
            })
            {
                var row = UiFactory.CreateSkinned(body, "Card_" + item, "card", UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 88f);
                UiFactory.AddHLayout(row.gameObject, 12f, 16, 10);
                var slot = UiFactory.CreateEmpty(row, "Slot");
                UiFactory.SetLayout(slot.gameObject, prefW: 66f, prefH: 66f);
                UiFactory.CreateItemPicture(slot, _ctx.Art.GetItemIconSprite(item), 66f);
                var words = UiFactory.CreateEmpty(row, "Words");
                UiFactory.SetLayout(words.gameObject, prefH: 62f, flexW: 1f);
                UiFactory.Stretch(UiFactory.CreateLabel(words, name, 21).rectTransform, 0f, 29f, 0f, 2f);
                UiFactory.Stretch(UiFactory.CreateLabel(words, note, 16, UiFactory.TextSubtle, style: FontStyle.Normal).rectTransform, 0f, 3f, 0f, 35f);
                var button = UiFactory.CreateChip(row, string.Empty, () => _ctx.App.RequestToggleSpecialCard(item), 124f, 44f, 18);
                _cardButtons.Add((item, button));
            }
        }

        private void RefreshCards()
        {
            foreach (var (item, button) in _cardButtons)
            {
                bool owned = _ctx.Store.OwnsItem(item), always = item == SpecialItemIds.SinglePlayerAdventureCard; // that one counts even in the cabinet
                bool on = owned && (always || _ctx.Store.HasActiveItem(item));
                UiFactory.SetChip(button, on);
                button.interactable = owned && !always;
                button.GetComponentInChildren<Text>().text = on ? "已启用" : owned ? "启用" : "商城有售";
            }
        }

        private void BuildSettingsDialog()
        {
            _settingsModal = UiFactory.CreateModal(Root, "SettingsModal", "房间设置", 520f, 330f, out RectTransform body);
            UiFactory.AddVLayout(body.gameObject, 12f, 6, 4);
            _nameInput = UiFactory.CreateInputField(body, "房间名", height: 46f);
            _passwordInput = UiFactory.CreateInputField(body, "密码，不填就是公开房间", height: 46f);
            _freeToggle = UiFactory.CreateToggle(body, "自由组队：大家可以自己选队伍", false);
            var foot = UiFactory.CreateRow(body, "Foot", 46f, 18f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(foot, "取消", () => _settingsModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 140f, height: 46f);
            UiFactory.CreateButton(foot, "保存", SaveSettings, width: 160f, height: 46f);
        }

        private void OpenSettings()
        {
            _nameInput.text = _ctx.Store.RoomName;
            _passwordInput.text = string.Empty;
            _freeToggle.isOn = (_ctx.Store.RoomFlag & (byte)RoomPropertyFlag.FreeRule) != 0;
            _settingsModal.gameObject.SetActive(true);
        }

        private void SaveSettings()
        {
            string name = string.IsNullOrWhiteSpace(_nameInput.text) ? _ctx.Store.RoomName : _nameInput.text.Trim();
            string password = _passwordInput.text.Trim();
            RoomPropertyFlag flag = RoomPropertyFlag.Standard;
            if (!string.IsNullOrEmpty(password)) flag |= RoomPropertyFlag.Password;
            if (_freeToggle.isOn) flag |= RoomPropertyFlag.FreeRule;
            _settingsModal.gameObject.SetActive(false);
            _ctx.App.RequestModifyRoom(name, flag, password);
        }
    }
}
