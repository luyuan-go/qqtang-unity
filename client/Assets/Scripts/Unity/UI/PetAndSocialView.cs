using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>The pages about company: 灵宠, and 社交 with its three parts 好友, 家族 and 道侣.</summary>
    public sealed class PetAndSocialView
    {
        private const float FullStamina = 1000f, FullMood = 100f; // PetMaxLoyalty and PetMaxMood on the server
        private const byte InCabinet = 2;
        private const ushort FamilyBook = 1077, FamilyGreatBook = 2235, ProposalGift = 9020;
        private const uint Elder = 10, Disciple = 4; // ranks go down in steps of two: 12 head, 10, 8, 6, 4

        private static readonly (string word, string icon)[] SkillIcons =
        {
            ("糖币", "coin"), ("勇气", "swords"), ("积分", "trophy"), ("声望", "crown"), ("材料", "gourd"), ("亲密", "smile"), ("菜", "flame")
        };

        private static readonly (string icon, string name)[] Badges =
        {
            ("gourd", "葫芦"), ("swords", "双剑"), ("flame", "烈焰"), ("crown", "金冠"), ("shield", "玄盾"), ("trophy", "金杯"), ("spirit", "灵石"), ("speed", "疾风")
        };

        private readonly UiContext _ctx;
        private readonly Action<uint, string> _whisper;
        public readonly RectTransform PetsRoot;
        public readonly RectTransform SocialRoot;

        // Pets
        private readonly RectTransform _petRows, _petState, _petNote, _skills;
        private readonly Text _petName, _petKind;
        private readonly Image _petPicture;
        private readonly (Text value, RectTransform bar) _growth, _stamina, _mood;
        private readonly Button _petButton;
        private uint _petPick;

        // Company
        private readonly string[] _parts = { "好友", "家族", "道侣" }, _titles = { "我的道友", "我的家族", "我的道侣" };
        private readonly List<Button> _partChips = new List<Button>();
        private readonly RectTransform[] _pages = new RectTransform[3], _sides = new RectTransform[3];
        private readonly Text _title, _onlineText;
        private int _part;

        private readonly RectTransform _friends, _found, _requests;

        private readonly RectTransform _noFamily, _family, _invitations, _members, _familyChat, _ranking;
        private readonly Text _familyName, _familyHead, _familyWords, _familyNotice, _memberCount, _honor, _activity, _bookNote;
        private readonly Image _badge;
        private readonly Button _inviteButton, _manageButton, _leaveButton;
        private readonly Text _familySideTitle;
        private int _shownFamilyChat = -1;

        private readonly RectTransform _single, _couple, _proposals;
        private readonly Text _giftNote, _myName, _partnerName, _loveWord, _sweetness, _loveLevel, _loveDays;
        private readonly Image _myFace, _partnerFace;

        private readonly Dictionary<RectTransform, string> _shown = new Dictionary<RectTransform, string>();

        public PetAndSocialView(Transform parent, UiContext ctx, Action<uint, string> whisper)
        {
            _ctx = ctx;
            _whisper = whisper;

            // ---------------- pets
            var page = UiFactory.CreatePage(parent, "PetsView");
            PetsRoot = (RectTransform)page.parent;

            var window = UiFactory.CreateWindow(page, "Pets", "我的灵宠", out RectTransform body);
            UiFactory.SetLayout(window.gameObject, prefW: 356f, minW: 286f);
            UiFactory.AddVLayout(body.gameObject, 8f, 0, 0);
            AddList(body, "List", out _petRows, 6f);
            UiFactory.SetLayout(UiFactory.CreateCta(body, "领养灵宠", Adopt, 25, "cta_jade").gameObject, prefH: 62f);

            var stage = UiFactory.CreateEmpty(page, "Stage");
            UiFactory.SetLayout(stage.gameObject, prefW: 0f, flexW: 1f);
            float size = UiFactory.IsNarrow ? 0.68f : 1f;
            UiFactory.Place(UiFactory.CreatePicture(stage, "Pedestal", UiFactory.Skin("pedestal")), 0.5f, 0f, 0f, 92f, 380f * size, 150f * size);
            _petPicture = UiFactory.CreatePicture(stage, "Pet", null);
            UiFactory.Place(_petPicture, 0.5f, 0f, 0f, 92f + 66f * size, 320f * size, 320f * size);
            var plate = UiFactory.CreateSkinned(stage, "Name", "cta_cream", UiFactory.AccentMuted);
            UiFactory.Place(plate, 0.5f, 1f, 0f, -8f, 270f, 64f);
            _petName = UiFactory.CreateLabel(plate, string.Empty, 29, align: TextAnchor.MiddleCenter);
            UiFactory.Stretch(_petName.rectTransform, 40f, 6f, 40f, 4f);
            plate = UiFactory.CreateSkinned(stage, "Kind", "plaque", UiFactory.AccentCeladon);
            UiFactory.Place(plate, 0.5f, 0f, 0f, 34f, 250f, 50f);
            _petKind = UiFactory.CreateTitle(plate, string.Empty, 23);
            UiFactory.Stretch(_petKind.rectTransform, 36f, 4f, 36f, 4f);

            window = UiFactory.CreateWindow(page, "State", "灵宠状态", out body);
            UiFactory.SetLayout(window.gameObject, prefW: 356f, minW: 286f);
            _petNote = UiFactory.CreateEmpty(body, "Note");
            UiFactory.Stretch(_petNote);
            UiFactory.Stretch(UiFactory.CreateText(_petNote, "还没有灵宠。\n用灵宠卡领养一只，它会陪你上场", 17, UiFactory.TextSubtle, TextAnchor.MiddleCenter).rectTransform);
            _petState = UiFactory.CreateEmpty(body, "Shown");
            UiFactory.Stretch(_petState);
            UiFactory.AddVLayout(_petState.gameObject, 5f, 0, 0);
            _growth = AddGauge("成长", UiFactory.TagGreen);
            _stamina = AddGauge("体力", UiFactory.TagOrange);
            _mood = AddGauge("心情", UiFactory.TagPink);
            UiFactory.SetLayout(UiFactory.CreateLabel(_petState, "天赋技能", 19, UiFactory.AccentCeladon, TextAnchor.MiddleCenter).gameObject, prefH: 30f);
            var skills = UiFactory.CreateCardGrid(_petState, "Skills", out _skills, 82f, 82f, 4f);
            UiFactory.SetLayout(skills.gameObject, flexW: 1f, flexH: 1f);
            var row = UiFactory.CreateRow(_petState, "Care", 44f, 8f);
            AddHalf(row, "喂食", UiFactory.AccentMuted, Feed);
            AddHalf(row, "学技能", UiFactory.AccentMuted, Teach);
            row = UiFactory.CreateRow(_petState, "More", 44f, 8f);
            AddHalf(row, "改名", UiFactory.AccentMuted, Rename);
            AddHalf(row, "放生", UiFactory.AccentDanger, Release);
            _petButton = UiFactory.CreateCta(_petState, "出战", () =>
            {
                if (PickedPet() is PetInfoData pet) _ctx.App.RequestHandlePet(pet.IsActive ? PetEventId.Deactivate : PetEventId.Activate, pet.PetId);
            }, 27);
            UiFactory.SetLayout(_petButton.gameObject, prefH: 64f);

            // ---------------- company
            page = UiFactory.CreatePage(parent, "SocialView");
            SocialRoot = (RectTransform)page.parent;
            window = UiFactory.CreateWindow(page, "Company", _titles[0], out body, out _title, big: true);
            UiFactory.SetLayout(window.gameObject, prefW: 0f, flexW: 1.5f);
            UiFactory.AddVLayout(body.gameObject, 8f, 0, 0);
            var strip = UiFactory.CreateRow(body, "Parts", 44f, 8f);
            for (int i = 0; i < _parts.Length; i++)
            {
                int part = i;
                _partChips.Add(UiFactory.CreateChip(strip, _parts[i], () => ShowPart(part), 120f, 44f, 20));
            }
            _onlineText = UiFactory.OneLine(UiFactory.CreateLabel(strip, string.Empty, 18, UiFactory.AccentCeladon, TextAnchor.MiddleRight));
            UiFactory.SetLayout(_onlineText.gameObject, prefH: 40f, flexW: 1f);
            UiFactory.CreateIconButton(strip, "refresh", () => _ctx.App.RequestRefreshSocial(), 42f);
            var field = UiFactory.CreateEmpty(body, "Field");
            UiFactory.SetLayout(field.gameObject, flexW: 1f, flexH: 1f);
            var side = UiFactory.CreateEmpty(page, "Side");
            UiFactory.SetLayout(side.gameObject, prefW: 0f, flexW: 1f);
            for (int i = 0; i < _parts.Length; i++)
            {
                _pages[i] = AddLayer(field, _parts[i]);
                _sides[i] = AddLayer(side, _parts[i]);
            }

            // Friends
            var grid = UiFactory.CreateCardGrid(_pages[0], "Friends", out _friends, 264f, 92f, 8f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);

            window = UiFactory.CreateWindow(_sides[0], "Search", "添加好友", out body);
            UiFactory.SetLayout(window.gameObject, prefH: 232f);
            UiFactory.AddVLayout(body.gameObject, 8f, 0, 0);
            row = UiFactory.CreateRow(body, "Line", 46f, 8f);
            var input = UiFactory.CreateInputField(row, "输入玩家账号", height: 46f);
            input.contentType = InputField.ContentType.IntegerNumber;
            void Search()
            {
                if (uint.TryParse(input.text.Trim(), out uint uin) && uin > 0) _ctx.App.RequestFindFriend(uin);
            }
            input.onSubmit.AddListener(_ => Search());
            UiFactory.CreateButton(row, "查找", Search, fontSize: 20, width: 104f, height: 46f);
            _found = UiFactory.CreateEmpty(body, "Found");
            UiFactory.AddVLayout(_found.gameObject, 0f, 0, 0);
            UiFactory.SetLayout(_found.gameObject, flexW: 1f, flexH: 1f);
            window = UiFactory.CreateWindow(_sides[0], "Requests", "好友申请", out body);
            UiFactory.SetLayout(window.gameObject, prefH: 200f, flexH: 1f);
            UiFactory.Stretch(UiFactory.CreateScrollView(body, "List", out _requests, spacing: 6f));

            // Family
            _noFamily = UiFactory.CreateEmpty(_pages[1], "None");
            UiFactory.AddVLayout(_noFamily.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(_noFamily.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.SetLayout(UiFactory.CreatePicture(_noFamily, "Flag", UiFactory.Icon("flag")).gameObject, prefH: 84f);
            UiFactory.SetLayout(UiFactory.CreateLabel(_noFamily, "还没有加入家族", 24, align: TextAnchor.MiddleCenter).gameObject, prefH: 32f);
            _bookNote = UiFactory.CreateText(_noFamily, string.Empty, 17, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_bookNote.gameObject, prefH: 50f);
            row = UiFactory.CreateRow(_noFamily, "Create", 66f, 0f, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(UiFactory.CreateCta(row, "创建家族", CreateFamily, 27).gameObject, prefW: 290f, prefH: 66f);
            UiFactory.SetLayout(UiFactory.CreateLabel(_noFamily, "收到的邀请", 19, UiFactory.AccentCeladon, TextAnchor.MiddleCenter).gameObject, prefH: 28f);
            AddList(_noFamily, "Invitations", out _invitations, 6f);

            _family = UiFactory.CreateEmpty(_pages[1], "Family");
            UiFactory.AddVLayout(_family.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(_family.gameObject, flexW: 1f, flexH: 1f);
            var head = UiFactory.CreateSkinned(_family, "Head", "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(head.gameObject, prefH: 138f);
            var emblem = UiFactory.CreatePicture(head, "Emblem", UiFactory.Skin("disc_jade"));
            UiFactory.Place(emblem, 0f, 1f, 16f, -14f, 78f, 78f);
            _badge = UiFactory.CreatePicture(emblem.transform, "Badge", null);
            UiFactory.Stretch(_badge.rectTransform, 15f, 15f, 15f, 15f);
            _familyName = UiFactory.CreateLabel(head, string.Empty, 25);
            Line(_familyName, 106f, 14f, 32f, 0.52f);
            _familyHead = UiFactory.CreateLabel(head, string.Empty, 16, UiFactory.TextSubtle, style: FontStyle.Normal);
            Line(_familyHead, 106f, 47f, 22f, 0.52f);
            var figures = UiFactory.CreateRow(head, "Figures", 50f, 4f);
            figures.anchorMin = new Vector2(0.52f, 1f);
            figures.anchorMax = Vector2.one;
            figures.offsetMin = new Vector2(0f, -66f);
            figures.offsetMax = new Vector2(-14f, -14f);
            _memberCount = UiFactory.CreateFigure(figures, "成员", string.Empty);
            _honor = UiFactory.CreateFigure(figures, "荣誉", string.Empty, UiFactory.AccentGold);
            _activity = UiFactory.CreateFigure(figures, "活跃", string.Empty, UiFactory.AccentCeladon);
            _familyWords = UiFactory.CreateLabel(head, string.Empty, 16, style: FontStyle.Normal);
            Line(_familyWords, 106f, 74f, 24f, 1f);
            _familyNotice = UiFactory.CreateLabel(head, string.Empty, 16, UiFactory.AccentVermilion, style: FontStyle.Normal);
            Line(_familyNotice, 106f, 100f, 24f, 1f);
            grid = UiFactory.CreateCardGrid(_family, "Members", out _members, 264f, 78f, 8f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);
            row = UiFactory.CreateRow(_family, "Buttons", 46f, 10f, TextAnchor.MiddleCenter);
            _inviteButton = UiFactory.CreateButton(row, "邀请好友", InviteToFamily, fontSize: 20, width: 168f, height: 46f);
            _manageButton = UiFactory.CreateButton(row, "管理家族", ManageFamily, UiFactory.AccentMuted, fontSize: 20, width: 168f, height: 46f);
            _leaveButton = UiFactory.CreateButton(row, "退出家族", () => UiDialogs.Confirm(SocialRoot, "退出家族", $"真的要退出「{_ctx.Store.KinBase?.Name}」吗？", "退出",
                () => _ctx.App.RequestExitKin(), danger: true), UiFactory.AccentDanger, fontSize: 20, width: 168f, height: 46f);

            window = UiFactory.CreateWindow(_sides[1], "Talk", "家族聊天", out body, out _familySideTitle);
            UiFactory.SetLayout(window.gameObject, flexH: 1f);
            UiFactory.AddVLayout(body.gameObject, 6f, 0, 0);
            _familyChat = UiFactory.CreateEmpty(body, "Chat");
            UiFactory.AddVLayout(_familyChat.gameObject, 6f, 0, 0);
            UiFactory.SetLayout(_familyChat.gameObject, flexW: 1f, flexH: 1.2f);
            var log = UiFactory.CreateChatLog(_familyChat, "Log", out RectTransform lines);
            UiFactory.SetLayout(log.gameObject, flexW: 1f, flexH: 1f);
            _familyChatLines = lines;
            UiFactory.CreateChatBar(_familyChat, "和家族说点什么…", text => _ctx.App.RequestSendKinChat(text), out _);
            UiFactory.SetLayout(UiFactory.CreateLabel(_familyChat, "家族排行", 19, UiFactory.AccentCeladon, TextAnchor.MiddleCenter).gameObject, prefH: 28f);
            AddList(body, "Ranking", out _ranking, 4f);

            // Partner
            _single = UiFactory.CreateEmpty(_pages[2], "Single");
            UiFactory.AddVLayout(_single.gameObject, 10f, 0, 26);
            UiFactory.SetLayout(_single.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.SetLayout(UiFactory.CreatePicture(_single, "Rings", UiFactory.Icon("rings")).gameObject, prefH: 150f);
            UiFactory.SetLayout(UiFactory.CreateLabel(_single, "还没有道侣", 26, align: TextAnchor.MiddleCenter).gameObject, prefH: 36f);
            _giftNote = UiFactory.CreateText(_single, string.Empty, 17, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_giftNote.gameObject, prefH: 54f);
            row = UiFactory.CreateRow(_single, "Propose", 74f, 0f, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(UiFactory.CreateCta(row, "求婚", Propose, 30).gameObject, prefW: 290f, prefH: 74f);

            _couple = UiFactory.CreateEmpty(_pages[2], "Couple");
            UiFactory.AddVLayout(_couple.gameObject, 10f, 0, 10);
            UiFactory.SetLayout(_couple.gameObject, flexW: 1f, flexH: 1f);
            var pair = UiFactory.CreateEmpty(_couple, "Pair");
            UiFactory.SetLayout(pair.gameObject, prefH: 178f);
            (_myFace, _myName) = AddPartner(pair, -150f);
            (_partnerFace, _partnerName) = AddPartner(pair, 150f);
            UiFactory.Place(UiFactory.CreatePicture(pair, "Rings", UiFactory.Icon("rings")), 0.5f, 1f, 0f, -26f, 88f, 88f);
            _loveWord = UiFactory.CreateText(_couple, string.Empty, 19, UiFactory.AccentVermilion, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_loveWord.gameObject, prefH: 54f);
            figures = UiFactory.CreateRow(_couple, "Figures", 52f, 6f);
            _sweetness = UiFactory.CreateFigure(figures, "甜蜜", string.Empty, UiFactory.AccentVermilion, 22);
            _loveLevel = UiFactory.CreateFigure(figures, "恩爱等级", string.Empty, UiFactory.AccentGold, 22);
            _loveDays = UiFactory.CreateFigure(figures, "结缘天数", string.Empty, UiFactory.AccentCeladon, 22);
            UiFactory.SetLayout(UiFactory.CreateText(_couple, "想办婚礼，就和道侣一起进聊天房，由房主点「举办婚礼」", 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter).gameObject, flexH: 1f);
            row = UiFactory.CreateRow(_couple, "Buttons", 46f, 10f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(row, "写宣言", () => UiDialogs.Prompt(SocialRoot, "爱情宣言", "写一句给彼此的话", "爱情宣言", "保存", word => _ctx.App.RequestModifyLoveWord(word), _ctx.Store.Marriage?.LoveWord ?? string.Empty),
                fontSize: 20, width: 168f, height: 46f);
            UiFactory.CreateButton(row, "解除关系", () => UiDialogs.Confirm(SocialRoot, "解除关系", $"真的要和「{_ctx.Store.Marriage?.SpouseNickname}」分开吗？\n甜蜜和等级都会清空", "解除",
                () => _ctx.App.RequestDivorce(), danger: true), UiFactory.AccentDanger, fontSize: 20, width: 168f, height: 46f);

            window = UiFactory.CreateWindow(_sides[2], "Proposals", "收到的心意", out body);
            UiFactory.SetLayout(window.gameObject, flexH: 1f);
            UiFactory.Stretch(UiFactory.CreateScrollView(body, "List", out _proposals, spacing: 8f));

            ShowPart(0);
            SetActiveView(MainTab.Lobby);
        }

        private readonly RectTransform _familyChatLines;

        // ---------------------------------------------------------------- parts of the pages

        private static void AddList(Transform parent, string name, out RectTransform rows, float spacing)
        {
            var list = UiFactory.CreateScrollView(parent, name, out rows, spacing: spacing);
            UiFactory.SetLayout(list.gameObject, flexW: 1f, flexH: 1f);
        }

        private static RectTransform AddLayer(Transform field, string name)
        {
            var layer = UiFactory.CreateEmpty(field, name);
            UiFactory.Stretch(layer);
            UiFactory.AddVLayout(layer.gameObject, 8f, 0, 0);
            return layer;
        }

        private static void AddHalf(Transform row, string label, Color look, Action onClick) =>
            UiFactory.SetLayout(UiFactory.CreateButton(row, label, onClick, look, fontSize: 19, height: 44f).gameObject, flexW: 1f);

        private (Text, RectTransform) AddGauge(string heading, Color color)
        {
            var row = UiFactory.CreateRow(_petState, heading, 28f, 8f);
            UiFactory.SetLayout(UiFactory.CreateLabel(row, heading, 18).gameObject, prefW: 40f, prefH: 26f);
            var bar = UiFactory.CreateBar(row, "Bar", color, 26f);
            var value = UiFactory.CreateLabel(bar.parent, string.Empty, 16, align: TextAnchor.MiddleCenter);
            UiFactory.Stretch(value.rectTransform, 8f, 1f, 8f, 1f);
            UiFactory.AddTextOutlineAndShadow(value, UiFactory.BgSlateCard, UiFactory.BgSlateCard); // readable on the filled and on the empty part
            return (value, bar);
        }

        private (Image, Text) AddPartner(Transform pair, float x)
        {
            var face = UiFactory.CreateAvatar(pair, (Sprite)null, 124f);
            UiFactory.Place((RectTransform)face.transform.parent, 0.5f, 1f, x, -4f, 124f, 124f);
            var name = UiFactory.CreateLabel(pair, string.Empty, 21, align: TextAnchor.MiddleCenter);
            UiFactory.Place(name, 0.5f, 1f, x, -136f, 190f, 30f);
            return (face, name);
        }

        /// <summary>One line of a card, top down; right is where it ends, as a share of the width.</summary>
        private static void Line(Text text, float left, float top, float height, float right)
        {
            var rt = text.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(right, 1f);
            rt.offsetMin = new Vector2(left, -top - height);
            rt.offsetMax = new Vector2(right < 1f ? -4f : -16f, -top);
        }

        /// <summary>Clears a list when it has to show something else. One that stays the same is left alone: rebuilding it could swallow a tap.</summary>
        private bool Changed(RectTransform list, string print)
        {
            if (_shown.TryGetValue(list, out string old) && old == print) return false;
            _shown[list] = print;
            UiFactory.ClearChildren(list);
            return true;
        }

        public void SetActiveView(MainTab tab)
        {
            PetsRoot.gameObject.SetActive(tab == MainTab.Pets);
            SocialRoot.gameObject.SetActive(tab == MainTab.Social);
            RefreshAllVisible();
        }

        public void RefreshAllVisible()
        {
            if (PetsRoot.gameObject.activeSelf) RefreshPets();
            if (SocialRoot.gameObject.activeSelf) RefreshSocial();
        }

        // ---------------------------------------------------------------- pets

        private PetInfoData PickedPet() => _ctx.Store.Pets.Find(p => p.PetId == _petPick);

        private IEnumerable<ItemInfoData> Owned(string kind) => _ctx.Store.Inventory.Where(i => i.Quantity > 0 && i.Status != InCabinet
            && _ctx.Catalogs.ItemsById.TryGetValue(i.ItemId, out var entry) && entry.Kind == kind);

        private uint Count(ushort id) => _ctx.Store.Inventory.Find(i => i.ItemId == id && i.Status != InCabinet)?.Quantity ?? 0;

        public void RefreshPets()
        {
            var pets = _ctx.Store.Pets;
            var pet = PickedPet() ?? pets.Find(p => p.IsActive) ?? pets.FirstOrDefault();
            _petPick = pet?.PetId ?? 0;

            if (Changed(_petRows, _petPick + "|" + string.Join("|", pets.Select(p => $"{p.PetId},{p.Name},{p.Level},{p.State}"))))
            {
                foreach (var p in pets) AddPetRow(p);
                if (pets.Count == 0) UiFactory.CreateEmptyNote(_petRows, "这里还空着");
            }

            _petNote.gameObject.SetActive(pet == null);
            _petState.gameObject.SetActive(pet != null);
            UiFactory.SetPicture(_petPicture, _ctx.Art.GetPetSprite(pet?.PetTypeId ?? 0, big: true)); // without a pet: the egg
            _petName.text = pet == null ? "灵宠蛋" : pet.Name;
            _petKind.text = pet == null ? "等你领养" : _ctx.Catalogs.GetPetTypeName(pet.PetTypeId);
            if (pet == null) return;

            var steps = _ctx.Catalogs.PetExperience;
            bool grown = pet.Level >= steps.Count;
            _growth.value.text = grown ? "已满级" : $"{pet.Experience} / {steps[pet.Level]}";
            UiFactory.SetBar(_growth.bar, grown ? 1f : pet.Experience / (float)steps[pet.Level]);
            _stamina.value.text = $"{pet.Loyalty} / {FullStamina}";
            UiFactory.SetBar(_stamina.bar, pet.Loyalty / FullStamina);
            _mood.value.text = $"{pet.Mood} / {FullMood}";
            UiFactory.SetBar(_mood.bar, pet.Mood / FullMood);
            _petButton.GetComponentInChildren<Text>().text = pet.IsActive ? "休息" : "出战";

            if (!Changed(_skills, string.Join(",", pet.Skills))) return;
            foreach (byte id in pet.Skills)
            {
                string name = _ctx.Catalogs.PetSkillNames.TryGetValue(id, out string known) ? known : "天赋";
                var cell = UiFactory.CreateEmpty(_skills, "Skill_" + id);
                var slot = UiFactory.CreatePicture(cell, "Slot", UiFactory.Skin("slot"));
                UiFactory.Place(slot, 0.5f, 1f, 0f, 0f, 56f, 56f);
                UiFactory.Stretch(UiFactory.CreatePicture(slot.transform, "Icon", UiFactory.Icon(SkillIcons.FirstOrDefault(s => name.StartsWith(s.word)).icon ?? "rings")).rectTransform, 10f, 10f, 10f, 10f);
                UiFactory.Place(UiFactory.CreateLabel(cell, name, 14, UiFactory.TextSubtle, TextAnchor.MiddleCenter), 0.5f, 0f, 0f, 2f, 92f, 20f);
            }
            if (pet.Skills.Length == 0) UiFactory.CreateText(_skills, "还没有技能", 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
        }

        private void AddPetRow(PetInfoData pet)
        {
            bool picked = pet.PetId == _petPick;
            var row = UiFactory.CreateSkinned(_petRows, $"Pet_{pet.PetId}", picked ? "row_on" : "row", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.SetLayout(row.gameObject, prefH: 70f);
            UiFactory.AddHLayout(row.gameObject, 10f, 12, 5);
            UiFactory.MakeClickable(row, () => { _petPick = pet.PetId; RefreshPets(); });
            UiFactory.CreateAvatar(row, _ctx.Art.GetPetSprite(pet.PetTypeId), 58f);
            var ink = picked ? UiFactory.GoldOnDark : UiFactory.TextInk;
            UiFactory.SetLayout(UiFactory.CreateLabel(row, $"{pet.Name}  Lv.{pet.Level}", 20, ink).gameObject, prefH: 34f, flexW: 1f);
            if (pet.IsActive) UiFactory.CreateTag(row, "出战", UiFactory.TagOrange, 15, 58f, 28f);
        }

        private void Adopt() => UiDialogs.Pick(PetsRoot, "领养灵宠", "背包里没有灵宠卡，\n糖币商城里有售", Owned("pet-card").Where(i => _ctx.Catalogs.PetCards.ContainsKey(i.ItemId)).Select(i =>
        {
            uint type = _ctx.Catalogs.PetCards[i.ItemId];
            bool mine = _ctx.Store.Pets.Exists(p => p.PetTypeId == type); // the server keeps one pet of a kind
            return (_ctx.Art.GetPetSprite(type), _ctx.Catalogs.GetPetTypeName(type), mine ? "已经有一只了" : $"×{i.Quantity}",
                (Action)(() => _ctx.App.RequestHandlePet(PetEventId.Adopt, 0, i.ItemId.ToString())));
        }).ToList());

        private void Feed() => GiveTo("喂点什么？", "背包里没有灵宠粮食，\n糖币商城里有售", "pet-food", PetEventId.Feed);

        private void Teach() => GiveTo("学哪个技能？", "背包里没有灵宠技能书，\n糖币商城里有售", "pet-skill-book", PetEventId.LearnSkill);

        private void GiveTo(string title, string nothing, string kind, PetEventId use)
        {
            uint pet = _petPick;
            UiDialogs.Pick(PetsRoot, title, nothing, Owned(kind).Select(i =>
                (_ctx.Art.GetItemIconSprite(i.ItemId), $"{_ctx.Catalogs.GetItemName(i.ItemId)} ×{i.Quantity}", WhatItGives(i.ItemId),
                (Action)(() => _ctx.App.RequestHandlePet(use, pet, i.ItemId.ToString())))).ToList());
        }

        // 增加所获得的糖币6% -> 糖币+6%; 有3%的概率使得获得的积分翻倍 -> 3% 几率积分翻倍
        private string WhatItGives(ushort id)
        {
            if (!_ctx.Catalogs.PetItemNotes.TryGetValue(id, out string note)) return string.Empty;
            note = Regex.Replace(note, "^.*增加.*所获得的(.+?)([0-9]+%).*$", "$1+$2");
            return Regex.Replace(note, "^.*有([0-9]+%)的概率使得?获得的(.+?)翻倍.*$", "$1 几率$2翻倍");
        }

        private void Rename()
        {
            if (PickedPet() is PetInfoData pet)
                UiDialogs.Prompt(PetsRoot, "灵宠改名", "最多 5 个汉字", "新名字", "改名", name => _ctx.App.RequestHandlePet(PetEventId.Rename, pet.PetId, name), pet.Name);
        }

        private void Release()
        {
            if (PickedPet() is PetInfoData pet)
                UiDialogs.Confirm(PetsRoot, "放生", $"真的要放生「{pet.Name}」吗？\n放生以后就找不回来了", "放生", () => _ctx.App.RequestHandlePet(PetEventId.Release, pet.PetId), danger: true);
        }

        // ---------------------------------------------------------------- company

        private void ShowPart(int part)
        {
            _part = part;
            _title.text = _titles[part];
            for (int i = 0; i < _parts.Length; i++)
            {
                UiFactory.SetChip(_partChips[i], i == part);
                _pages[i].gameObject.SetActive(i == part);
                _sides[i].gameObject.SetActive(i == part);
            }
            if (part == 1 && SocialRoot.gameObject.activeSelf) _ctx.App.RequestRefreshKinTop();
            if (SocialRoot.gameObject.activeSelf) RefreshSocial();
        }

        public void RefreshSocial()
        {
            var s = _ctx.Store;
            _onlineText.text = _part == 0 ? $"在线 {s.FriendUins.Count(IsOnline)} / {s.FriendUins.Count}"
                : _part == 1 && s.KinBase != null ? $"在线 {s.KinMembers.Count(m => m.IsOnline)} / {s.KinMembers.Count}" : string.Empty;
            if (_part == 0) RefreshFriends();
            else if (_part == 1) RefreshFamily();
            else RefreshPartner();
        }

        private bool IsOnline(uint uin) => _ctx.Store.FriendDetails.TryGetValue(uin, out var friend) && friend.Online;

        private byte HeroOf(uint uin) => _ctx.Store.OnlinePlayers.Find(p => p.Uin == uin)?.GameInfo?.RoleId ?? 0;

        /// <summary>The head of another player: their hero while they are in this section, else a boy or a girl.</summary>
        private Sprite Face(uint uin, byte gender = 1)
        {
            byte role = HeroOf(uin);
            return _ctx.Art.GetRoleAvatarSprite(role > 0 ? role : gender == 0 ? (byte)2 : (byte)1);
        }

        /// <summary>A card with a head, a name and a line under it; buttons can be added on the right.</summary>
        private RectTransform AddPerson(Transform parent, Sprite face, string name, string line, Color lineColor, float head, bool faded = false, string skin = "card")
        {
            var card = UiFactory.CreateSkinned(parent, "Person_" + name, skin, UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.AddHLayout(card.gameObject, 9f, 12, 7);
            var picture = UiFactory.CreateAvatar(card, face, head);
            if (faded) picture.color = new Color(0.62f, 0.62f, 0.62f, 0.75f);
            var words = UiFactory.CreateEmpty(card, "Words");
            UiFactory.SetLayout(words.gameObject, prefH: 52f, flexW: 1f);
            UiFactory.Stretch(UiFactory.CreateLabel(words, name, 20, faded ? UiFactory.TextSubtle : UiFactory.TextInk).rectTransform, 0f, 24f, 0f, 2f);
            UiFactory.Stretch(UiFactory.CreateLabel(words, line, 16, lineColor, style: FontStyle.Normal).rectTransform, 0f, 1f, 0f, 29f);
            return card;
        }

        private RectTransform AddAsking(Transform parent, Sprite face, string name, string words, string yes, string no, Action<bool> answer)
        {
            bool narrow = UiFactory.IsNarrow; // no room beside the name there: the answers stand under it
            var row = AddPerson(parent, face, name, words, UiFactory.TextSubtle, 54f, skin: narrow ? "card" : "row");
            UiFactory.SetLayout(row.gameObject, prefH: narrow ? 128f : 74f);
            var buttons = row;
            if (narrow)
            {
                row.GetComponent<LayoutGroup>().padding.bottom = 58;
                buttons = UiFactory.CreateFoot(row, 42f);
                buttons.GetComponent<LayoutElement>().ignoreLayout = true;
            }
            UiFactory.CreateButton(buttons, yes, () => answer(true), fontSize: 18, width: 86f, height: 40f);
            UiFactory.CreateButton(buttons, no, () => answer(false), UiFactory.AccentMuted, fontSize: 18, width: 86f, height: 40f);
            return row;
        }

        private void RefreshFriends()
        {
            var s = _ctx.Store;
            var friends = s.FriendUins.OrderBy(uin => IsOnline(uin) ? 0 : 1).ToList();
            if (Changed(_friends, string.Join("|", friends.Select(uin => $"{uin},{s.NameOf(uin)},{IsOnline(uin)},{HeroOf(uin)}"))))
            {
                foreach (uint uin in friends)
                {
                    bool online = IsOnline(uin);
                    s.FriendDetails.TryGetValue(uin, out var friend);
                    var card = AddPerson(_friends, Face(uin, friend?.Gender ?? 1), s.NameOf(uin), online ? "● 在线" : "● 离线", online ? UiFactory.AccentCeladon : UiFactory.TextSubtle, 68f, faded: !online);
                    UiFactory.MakeClickable(card, () => ShowFriend(uin));
                    if (online) UiFactory.CreateIconButton(card, "chat", () => _whisper(uin, s.NameOf(uin)), 46f, "disc_jade");
                }
                if (friends.Count == 0) UiFactory.CreateText(_friends, "还没有好友。\n在右边输入账号找找看", 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            }

            var f = s.LastFindFriend;
            if (Changed(_found, f == null ? "-" : $"{f.ResultId},{f.FriendUin},{f.PlayerName},{f.Online},{f.RoomId},{s.FriendUins.Contains(f.FriendUin)}"))
            {
                if (f == null || f.ResultId != 0)
                    UiFactory.SetLayout(UiFactory.CreateEmptyNote(_found, f == null ? "找到以后就能加好友" : "没有找到这个账号", 60f).gameObject, flexH: 1f);
                else
                {
                    uint uin = f.FriendUin;
                    bool known = s.FriendUins.Contains(uin), self = uin == s.Uin;
                    var row = AddPerson(_found, Face(uin, f.Gender), f.PlayerName, !f.Online ? "● 离线" : f.RoomId > 0 && f.RoomId != ushort.MaxValue ? $"● 房间 {f.RoomId}" : "● 在线",
                        f.Online ? UiFactory.AccentCeladon : UiFactory.TextSubtle, 58f);
                    UiFactory.SetLayout(row.gameObject, prefH: 82f);
                    if (self || known) UiFactory.CreateTag(row, self ? "这是你" : "已是好友", UiFactory.TagGreen, 15, 84f, 28f);
                    else UiFactory.CreateButton(row, "加好友", () => _ctx.App.RequestAddFriend(uin, "道友同行，请多指教"), UiFactory.AccentVermilion, fontSize: 19, width: 108f, height: 44f);
                }
            }

            if (!Changed(_requests, string.Join("|", s.PendingFriendRequests.Select(r => $"{r.RequesterUin},{s.NameOf(r.RequesterUin)},{r.Word}")))) return;
            foreach (var r in s.PendingFriendRequests)
                AddAsking(_requests, Face(r.RequesterUin), s.NameOf(r.RequesterUin), r.Word, "同意", "拒绝", yes => _ctx.App.RequestAnswerFriend(r.RequesterUin, yes));
            if (s.PendingFriendRequests.Count == 0) UiFactory.CreateEmptyNote(_requests, "没有新的申请");
        }

        private void ShowFriend(uint uin)
        {
            var s = _ctx.Store;
            string name = s.NameOf(uin);
            var choices = new List<(string, bool, Action)>();
            if (IsOnline(uin)) choices.Add(("说悄悄话", false, () => _whisper(uin, name)));
            if (MayInvite()) choices.Add(("邀请进家族", false, () => _ctx.App.RequestInviteKin(uin)));
            choices.Add(("删除好友", true, () => UiDialogs.Confirm(SocialRoot, "删除好友", $"真的要删除好友「{name}」吗？", "删除", () => _ctx.App.RequestRemoveFriend(uin), danger: true)));
            UiDialogs.Menu(SocialRoot, name, $"账号 {uin}", choices);
        }

        // ---------------------------------------------------------------- family

        private bool IsHead => _ctx.Store.KinBase != null && _ctx.Store.KinBase.OwnerUin == _ctx.Store.Uin;

        private bool MayInvite() => _ctx.Store.KinBase != null && (IsHead || (_ctx.Store.KinMembers.Find(m => m.Uin == _ctx.Store.Uin)?.Grade ?? 0) >= Elder);

        /// <summary>The names of the five ranks, from the head down; a family can choose its own.</summary>
        private string[] Ranks()
        {
            string[] own = (_ctx.Store.KinBase?.Title ?? string.Empty).Split('\a');
            return own.Length == 5 ? own : new[] { "族长", "长老", "堂主", "护法", "弟子" };
        }

        private string RankOf(uint grade) => Ranks()[Mathf.Clamp(6 - (int)grade / 2, 0, 4)];

        private void RefreshFamily()
        {
            var s = _ctx.Store;
            var kin = s.KinIndex > 0 ? s.KinBase : null;
            _noFamily.gameObject.SetActive(kin == null);
            _family.gameObject.SetActive(kin != null);
            _familyChat.gameObject.SetActive(kin != null);
            _familySideTitle.text = kin == null ? "家族排行" : "家族聊天";

            if (Changed(_ranking, string.Join("|", s.KinHonorTop.Concat(s.KinActiveTop).Select(k => $"{k.Order},{k.Name},{k.Value}"))))
            {
                AddRanking("荣誉榜", s.KinHonorTop);
                AddRanking("活跃榜", s.KinActiveTop);
                if (s.KinHonorTop.Count + s.KinActiveTop.Count == 0) UiFactory.CreateEmptyNote(_ranking, "还没有家族上榜");
            }

            if (kin == null)
            {
                _bookNote.text = $"创建家族要用 1 份超级盟约书，或 100 份盟约书\n你有超级盟约书 {Count(FamilyGreatBook)} 份，盟约书 {Count(FamilyBook)} 份";
                if (!Changed(_invitations, string.Join("|", s.PendingKinInvites.Select(i => $"{i.KinIndex},{i.InviterUin},{s.NameOf(i.InviterUin)}")))) return;
                foreach (var i in s.PendingKinInvites)
                    AddAsking(_invitations, Face(i.InviterUin), i.Kin?.Name ?? "家族", $"{s.NameOf(i.InviterUin)} 邀请你", "加入", "拒绝", yes => _ctx.App.RequestAnswerKinInvite(i.InviterUin, i.KinIndex, yes));
                if (s.PendingKinInvites.Count == 0) UiFactory.CreateEmptyNote(_invitations, "还没有收到邀请", 60f);
                return;
            }

            UiFactory.SetPicture(_badge, UiFactory.Icon(Badges[(Math.Max(1u, kin.FlagId) - 1) % Badges.Length].icon));
            _familyName.text = kin.Name;
            _familyHead.text = $"{Ranks()[0]} {(IsHead ? s.Nickname : s.NameOf(kin.OwnerUin))}";
            _memberCount.text = kin.MemberCount.ToString();
            _honor.text = UiFactory.Number(kin.Honor);
            _activity.text = UiFactory.Number(kin.ActivePoint);
            _familyWords.text = string.IsNullOrWhiteSpace(kin.Declaration) ? "还没有写宣言" : $"宣言：{kin.Declaration}";
            _familyNotice.text = string.IsNullOrWhiteSpace(kin.Notification) ? string.Empty : $"公告：{kin.Notification}";
            _inviteButton.gameObject.SetActive(MayInvite());
            _manageButton.gameObject.SetActive(IsHead);
            _leaveButton.gameObject.SetActive(!IsHead);

            if (Changed(_members, kin.Title + string.Join("|", s.KinMembers.Select(m => $"{m.Uin},{m.Nickname},{m.Grade},{m.IsOnline},{m.Honor},{HeroOf(m.Uin)}"))))
                foreach (var m in s.KinMembers.OrderByDescending(m => m.Grade).ThenBy(m => m.IsOnline ? 0 : 1))
                {
                    var card = AddPerson(_members, Face(m.Uin), m.Nickname, $"● {(m.IsOnline ? "在线" : "离线")} · 荣誉 {m.Honor}", m.IsOnline ? UiFactory.AccentCeladon : UiFactory.TextSubtle, 56f, faded: !m.IsOnline);
                    string rank = RankOf(m.Grade); // up to five letters, as the family likes
                    UiFactory.CreateTag(card, rank, m.Grade > Elder ? UiFactory.TagRed : m.Grade > Disciple ? UiFactory.TagOrange : UiFactory.TagGreen, 15, Mathf.Max(66f, 28f + 15f * rank.Length), 27f);
                    if (m.Uin != s.Uin) UiFactory.MakeClickable(card, () => ShowMember(m));
                }

            if (s.KinChatRevision == _shownFamilyChat) return;
            _shownFamilyChat = s.KinChatRevision;
            UiFactory.FillChatLog(_familyChatLines, s.KinChat);
        }

        private void AddRanking(string heading, List<KinOrderInfoData> families)
        {
            if (families.Count == 0) return;
            UiFactory.SetLayout(UiFactory.CreateLabel(_ranking, heading, 17, UiFactory.AccentGold).gameObject, prefH: 26f);
            foreach (var k in families)
            {
                var row = UiFactory.CreateSkinned(_ranking, "Rank_" + k.Name, "row", UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 40f);
                UiFactory.AddHLayout(row.gameObject, 8f, 14, 3);
                if (k.Order <= 3) UiFactory.CreatePicture(row, "Medal", UiFactory.Skin("medal_" + Math.Max(1, (int)k.Order)), 30f, 32f);
                else UiFactory.SetLayout(UiFactory.CreateLabel(row, k.Order.ToString(), 17, UiFactory.TextSubtle, TextAnchor.MiddleCenter).gameObject, prefW: 30f, prefH: 30f);
                UiFactory.SetLayout(UiFactory.CreateLabel(row, k.Name, 18).gameObject, prefH: 30f, flexW: 1f);
                UiFactory.SetLayout(UiFactory.CreateLabel(row, UiFactory.Number(k.Value), 17, UiFactory.AccentCeladon, TextAnchor.MiddleRight).gameObject, prefW: 90f, prefH: 30f);
            }
        }

        private void CreateFamily() =>
            UiDialogs.Prompt(SocialRoot, "创建家族", "先起个名字，最多 8 个汉字", "家族名字", "创建", name => _ctx.App.RequestCreateKin(name, "以葫会友，逍遥天下"));

        private void InviteToFamily()
        {
            var s = _ctx.Store;
            UiDialogs.Pick(SocialRoot, "邀请谁？", "没有在线的好友。\n邀请的时候对方要在线", s.FriendUins.Where(uin => IsOnline(uin) && !s.KinMembers.Exists(m => m.Uin == uin))
                .Select(uin => (Face(uin), s.NameOf(uin), $"账号 {uin}", (Action)(() => _ctx.App.RequestInviteKin(uin)))).ToList());
        }

        private void ManageFamily()
        {
            var kin = _ctx.Store.KinBase;
            UiDialogs.Menu(SocialRoot, "管理家族", null, new List<(string, bool, Action)>
            {
                ("改公告", false, () => UiDialogs.Prompt(SocialRoot, "家族公告", null, "公告", "保存", text => _ctx.App.RequestSetKinNotification(text), kin.Notification, mayBeEmpty: true)),
                ("改宣言", false, () => UiDialogs.Prompt(SocialRoot, "家族宣言", null, "宣言", "保存", text => _ctx.App.RequestSetKinDeclaration(text), kin.Declaration, mayBeEmpty: true)),
                ("换族徽", false, () => UiDialogs.Pick(SocialRoot, "选一枚族徽", string.Empty, Badges.Select((b, i) =>
                    (UiFactory.Icon(b.icon), b.name, (Math.Max(1u, kin.FlagId) - 1) % Badges.Length == i ? "正在使用" : string.Empty, (Action)(() => _ctx.App.RequestSetKinBadge((uint)i + 1)))).ToList())),
                ("改职位名称", false, () => UiDialogs.Prompt(SocialRoot, "职位名称", "五个职位从高到低，用逗号隔开，每个最多 5 个字", "族长，长老，堂主，护法，弟子", "保存", text => _ctx.App.RequestUpdateKinTitle(text), string.Join("，", Ranks()))),
                ("解散家族", true, () => UiDialogs.Confirm(SocialRoot, "解散家族", $"真的要解散「{kin.Name}」吗？\n成员和荣誉都会没有，也不能恢复", "解散", () => _ctx.App.RequestDismissKin(), danger: true))
            });
        }

        private void ShowMember(KinMemberData m)
        {
            var choices = new List<(string, bool, Action)>();
            if (m.IsOnline) choices.Add(("说悄悄话", false, () => _whisper(m.Uin, m.Nickname)));
            if (m.IsOnline && !_ctx.Store.FriendUins.Contains(m.Uin)) choices.Add(("加好友", false, () => _ctx.App.RequestAddFriend(m.Uin, "同族道友，请多关照")));
            if (IsHead)
            {
                if (m.Grade < Elder) choices.Add(($"升为{RankOf(m.Grade + 2)}", false, () => _ctx.App.RequestAssignKinAuthority(m.Uin, m.Grade + 2)));
                if (m.Grade > Disciple) choices.Add(($"降为{RankOf(m.Grade - 2)}", false, () => _ctx.App.RequestAssignKinAuthority(m.Uin, m.Grade - 2)));
                choices.Add(("移出家族", true, () => UiDialogs.Confirm(SocialRoot, "移出家族", $"真的要把「{m.Nickname}」移出家族吗？", "移出", () => _ctx.App.RequestKickKinMember(m.Uin), danger: true)));
            }
            if (choices.Count > 0) UiDialogs.Menu(SocialRoot, m.Nickname, $"账号 {m.Uin} · {RankOf(m.Grade)}", choices);
        }

        // ---------------------------------------------------------------- partner

        private void RefreshPartner()
        {
            var s = _ctx.Store;
            bool married = s.Marriage != null && s.Marriage.IsMarried;
            _single.gameObject.SetActive(!married);
            _couple.gameObject.SetActive(married);
            if (married)
            {
                var m = s.Marriage;
                UiFactory.SetPicture(_myFace, UiFactory.MyFace(s.GameInfo?.RoleId ?? 1));
                UiFactory.SetPicture(_partnerFace, Face(m.MarriageUin, s.FriendDetails.TryGetValue(m.MarriageUin, out var f) ? f.Gender : s.Gender == 0 ? (byte)1 : (byte)0));
                _myName.text = s.Nickname;
                _partnerName.text = m.SpouseNickname;
                _loveWord.text = string.IsNullOrWhiteSpace(m.LoveWord) ? "还没有写爱情宣言" : $"「{m.LoveWord}」";
                _sweetness.text = UiFactory.Number(m.Loyalty);
                _loveLevel.text = m.Level.ToString();
                _loveDays.text = UiFactory.Number(m.Age);
            }
            else _giftNote.text = $"求婚要有「水晶之恋」，对方也要在线\n你有 {Count(ProposalGift)} 件，糖币商城里有售";

            if (!Changed(_proposals, string.Join("|", s.PendingSparks.Select(p => $"{p.ProposerUin},{p.Nickname},{p.Word}")))) return;
            foreach (var p in s.PendingSparks)
                AddAsking(_proposals, Face(p.ProposerUin), p.Nickname, p.Word, "答应", "婉拒", yes => _ctx.App.RequestAnswerSpark(p.ProposerUin, yes));
            if (s.PendingSparks.Count == 0) UiFactory.CreateEmptyNote(_proposals, "还没有收到求婚");
        }

        private void Propose()
        {
            var s = _ctx.Store;
            UiDialogs.Pick(SocialRoot, "向谁求婚？", "没有在线的好友。\n求婚的时候对方要在线", s.FriendUins.Where(IsOnline).Select(uin => (Face(uin), s.NameOf(uin), $"账号 {uin}", (Action)(() =>
                UiDialogs.Prompt(SocialRoot, "求婚", $"对「{s.NameOf(uin)}」说点什么", "求婚的话", "送出", word => _ctx.App.RequestSpark(uin, word), "愿与君结为道侣，共游灵葫堂")))).ToList());
        }
    }
}
