using System;
using System.Collections.Generic;
using Qqtang.Core.Battle;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>庆典活动: what is going on, challenge codes to play the same solo round as a friend, and hints for new players that never stop the game.</summary>
    public sealed class ActivityWorkshopModalView
    {
        private const string Base32Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        private const string PrefWorkshopCodeKey = "qqt_workshop_6code";

        // The places are the numbers inside a challenge code: do not reorder them. Rule 1 of old codes is the same round as rule 0.
        private static readonly (string name, string cover, OfflinePracticeMode mode)[] Rules =
        {
            ("混战", "town", OfflinePracticeMode.Classic), ("混战", "town", OfflinePracticeMode.Classic),
            ("抢包山", "bun", OfflinePracticeMode.BunCapture), ("推箱大战", "box", OfflinePracticeMode.BoxPush)
        };
        private static readonly ushort[] Maps = { 201, 1, 501, 1402 };

        private static ActivityWorkshopModalView _instance;

        /// <summary>pickHero opens the heroes the way the calling screen does it. openShop is null where there is no shop, before the login and in a room.</summary>
        public static void Open(UiContext ctx, bool inRoom, Action pickHero, Action openShop = null)
        {
            if (_instance == null || _instance._root == null) _instance = new ActivityWorkshopModalView(ctx);
            _instance.Show(inRoom, pickHero, openShop);
        }

        private readonly UiContext _ctx;
        private readonly RectTransform _root;
        private readonly string[] _pageNames = { "庆典活动", "挑战码", "新手引导" };
        private readonly List<Button> _chips = new List<Button>();
        private readonly List<RectTransform> _pages = new List<RectTransform>();
        private readonly List<GameObject> _shopButtons = new List<GameObject>(), _shopNotes = new List<GameObject>();

        private readonly List<(int place, Image card, GameObject check)> _ruleCards = new List<(int, Image, GameObject)>(), _mapCards = new List<(int, Image, GameObject)>();
        private readonly Text _codeText, _startText;
        private readonly InputField _codeInput;
        private int _ai, _rule, _map;
        private bool _advisor = true; // _ai and _advisor are in the codes, but no round knows them yet

        private bool _inRoom;
        private Action _pickHero, _openShop;

        private RectTransform _hintCard;
        private Image _hintIcon;
        private Text _hintTitle, _hintText, _nextText;
        private int _hint;

        private ActivityWorkshopModalView(UiContext ctx)
        {
            _ctx = ctx;
            if (!TryDecodeShareCode(PlayerPrefs.GetString(PrefWorkshopCodeKey, string.Empty), out _ai, out _rule, out _map, out _advisor)) _advisor = true;

            _root = UiFactory.CreateModal(UiFactory.RootCanvas.transform, "Activity", "庆典活动", 1120f, 600f, out RectTransform body, big: true);
            UiFactory.Stretch(body, 34f, 30f, 34f, 62f);
            UiFactory.AddVLayout(body.gameObject, 12f, 0, 0);
            var strip = UiFactory.CreateRow(body, "Pages", 46f, 12f, TextAnchor.MiddleCenter);
            var field = UiFactory.CreateEmpty(body, "Field");
            UiFactory.SetLayout(field.gameObject, flexW: 1f, flexH: 1f);
            for (int i = 0; i < _pageNames.Length; i++)
            {
                int page = i;
                _chips.Add(UiFactory.CreateChip(strip, _pageNames[i], () => ShowPage(page), 170f, 46f, 21));
                var layer = UiFactory.CreateEmpty(field, _pageNames[i]);
                UiFactory.Stretch(layer);
                _pages.Add(layer);
            }

            // What is going on
            UiFactory.AddHLayout(_pages[0].gameObject, 14f, 0, 0).childForceExpandHeight = true;
            var card = AddNews("英雄随便换", "经典英雄和名著英雄都能用，\n名著英雄只换样子，不加能力", _ctx.Art.GetLoginBgSprite(), out RectTransform picture);
            AddFigure(picture, _ctx.Art.GetMythFigureSprite("guanyu"), -84f);
            AddFigure(picture, _ctx.Art.GetRoleFigureSprite(2), 84f);
            AddFigure(picture, _ctx.Art.GetMythFigureSprite("wukong"), 0f);
            AddNewsButton(card, "去挑英雄", () => _pickHero?.Invoke());
            card = AddNews("游历手记", "打一局就有分，攒够了就升级，\n奖励不会过期", _ctx.Art.GetLobbyBgSprite(), out picture);
            UiFactory.Place(UiFactory.CreatePicture(picture, "Pass", UiFactory.Icon("pass")), 0.5f, 0.5f, 0f, 0f, 150f, 150f);
            AddShopButton(card);
            card = AddNews("房间主题", "房主换上主题以后，\n全房间的人都看得到", _ctx.Art.GetCosmeticSprite("background", 2435), out picture);
            AddFigure(picture, _ctx.Art.GetRoleFigureSprite(4), -84f);
            AddFigure(picture, _ctx.Art.GetRoleFigureSprite(10), 84f);
            AddFigure(picture, _ctx.Art.GetRoleFigureSprite(3), 0f);
            AddShopButton(card);

            // Challenge codes
            UiFactory.AddHLayout(_pages[1].gameObject, 14f, 0, 0).childForceExpandHeight = true;
            var choices = UiFactory.CreateEmpty(_pages[1], "Choices");
            UiFactory.SetLayout(choices.gameObject, flexW: 1f);
            UiFactory.AddVLayout(choices.gameObject, 6f, 0, 0);
            var row = AddChoiceRow(choices, "先选玩法");
            foreach (int place in new[] { 0, 2, 3 })
                _ruleCards.Add(AddChoice(row, place, _ctx.Art.GetMapFamilySprite(Rules[place].cover), Rules[place].name, () => { _rule = place; RefreshCode(); }));
            row = AddChoiceRow(choices, "再选地图");
            for (int i = 0; i < Maps.Length; i++)
            {
                int place = i;
                _mapCards.Add(AddChoice(row, place, _ctx.Art.GetMapThumbSprite(Maps[i], big: true), UiFactory.MapName(_ctx.Catalogs, Maps[i]), () => { _map = place; RefreshCode(); }));
            }
            var side = UiFactory.CreateSkinned(_pages[1], "Code", "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(side.gameObject, prefW: 346f, minW: 270f);
            UiFactory.AddVLayout(side.gameObject, 9f, 18, 16, TextAnchor.UpperCenter);
            UiFactory.SetLayout(UiFactory.CreateLabel(side, "这局的挑战码", 19, UiFactory.TextSubtle, TextAnchor.MiddleCenter).gameObject, prefH: 28f);
            _codeText = UiFactory.CreateLabel(side, string.Empty, 46, UiFactory.AccentVermilion, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_codeText.gameObject, prefH: 56f);
            UiFactory.CreateButton(side, "复制挑战码", () =>
            {
                GUIUtility.systemCopyBuffer = _codeText.text;
                _ctx.App.ShowNotice("挑战码复制好了，发给朋友吧");
            }, UiFactory.AccentMuted, fontSize: 20, height: 46f);
            UiFactory.SetLayout(UiFactory.CreateLabel(side, "用朋友的挑战码", 19, UiFactory.TextSubtle, TextAnchor.LowerCenter).gameObject, prefH: 40f);
            row = UiFactory.CreateRow(side, "Friend", 46f, 8f);
            _codeInput = UiFactory.CreateInputField(row, "6 位挑战码", height: 46f);
            _codeInput.characterLimit = 6;
            UiFactory.CreateButton(row, "使用", UseCode, fontSize: 19, width: 96f, height: 46f);
            UiFactory.SetLayout(UiFactory.CreateEmpty(side, "Space").gameObject, flexH: 1f);
            var start = UiFactory.CreateCta(side, string.Empty, Start, 27);
            UiFactory.SetLayout(start.gameObject, prefH: 64f);
            _startText = start.GetComponentInChildren<Text>();

            // Hints for new players
            UiFactory.AddVLayout(_pages[2].gameObject, 12f, 0, 0);
            row = UiFactory.CreateRow(_pages[2], "Hints", 300f, 12f);
            UiFactory.SetLayout(row.gameObject, flexH: 1f);
            row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;
            foreach (var (icon, title, text) in Hints())
            {
                card = UiFactory.CreateSkinned(row, title, "card", UiFactory.BgSlateLight);
                UiFactory.SetLayout(card.gameObject, prefW: 0f, flexW: 1f);
                UiFactory.AddVLayout(card.gameObject, 8f, 16, 18, TextAnchor.UpperCenter);
                UiFactory.SetLayout(UiFactory.CreatePicture(card, "Icon", UiFactory.Icon(icon)).gameObject, prefH: 124f);
                UiFactory.SetLayout(UiFactory.CreateLabel(card, title, 23, UiFactory.AccentCeladon, TextAnchor.MiddleCenter).gameObject, prefH: 38f);
                var lines = UiFactory.CreateText(card, text, UiFactory.IsNarrow ? 14 : 18, align: TextAnchor.UpperCenter);
                lines.lineSpacing = 1.15f;
                UiFactory.SetLayout(lines.gameObject, flexH: 1f);
            }
            row = UiFactory.CreateRow(_pages[2], "Start", 64f, 0f, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(UiFactory.CreateCta(row, "边玩边看", () =>
            {
                Close();
                if (!_inRoom) StartRound(OfflinePracticeMode.Classic, 1, Maps[0]);
                ShowHint(0);
            }, 27).gameObject, prefW: 300f, prefH: 64f);

            ShowPage(0);
        }

        private static (string icon, string title, string text)[] Hints()
        {
            bool touch = Application.isMobilePlatform;
            return new[]
            {
                ("speed", "走得顺", (touch ? "拖动左边的圆盘走动。" : "方向键或 WASD 走动。") + "\n快到路口就提前" + (touch ? "拐" : "按") + "，\n人会顺着拐进去。"),
                ("bomb", "放糖泡", (touch ? "点右边的大按钮放糖泡，" : "按空格放糖泡，") + "\n3 秒后炸出水柱。\n几个挨着放，\n会一个引爆一个。"),
                ("needle", "捡道具，救队友", "鞋子加速度，药水加威力，\n糖泡加数量。\n队友被困，碰一下就能救；\n自己被困，" + (touch ? "点金针脱身。" : "按 1 用金针。")),
                ("crown", "挑英雄", "经典英雄起步能力不同，\n各有长处。\n名著英雄只换样子，\n挑个顺眼的就行。")
            };
        }

        // ---------------------------------------------------------------- parts of the pages

        private RectTransform AddNews(string title, string note, Sprite sprite, out RectTransform picture)
        {
            var card = UiFactory.CreateSkinned(_pages[0], title, "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(card.gameObject, prefW: 0f, flexW: 1f);
            UiFactory.AddVLayout(card.gameObject, 8f, 14, 14, TextAnchor.UpperCenter);
            picture = (RectTransform)UiFactory.CreateFramedPicture(card, "Picture", sprite).transform.parent;
            UiFactory.SetLayout(picture.gameObject, flexH: 1f);
            UiFactory.SetLayout(UiFactory.CreateLabel(card, title, 24, UiFactory.AccentCeladon, TextAnchor.MiddleCenter).gameObject, prefH: 36f);
            UiFactory.SetLayout(UiFactory.CreateText(card, note, 17, align: TextAnchor.MiddleCenter).gameObject, prefH: 50f);
            return card;
        }

        private static void AddFigure(RectTransform picture, Sprite sprite, float x) =>
            UiFactory.Place(UiFactory.CreatePicture(picture, "Figure", sprite), 0.5f, 0f, x, 8f, 148f, 170f);

        private static GameObject AddNewsButton(RectTransform card, string label, Action onClick)
        {
            var row = UiFactory.CreateRow(card, "Go", 48f, 0f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(row, label, onClick, fontSize: 20, width: 190f, height: 48f);
            return row.gameObject;
        }

        private void AddShopButton(RectTransform card)
        {
            _shopButtons.Add(AddNewsButton(card, "去商城看看", () =>
            {
                Close();
                _openShop?.Invoke();
            }));
            var note = UiFactory.CreateLabel(card, "进大厅以后，在商城里看", 17, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal);
            UiFactory.SetLayout(note.gameObject, prefH: 48f);
            _shopNotes.Add(note.gameObject);
        }

        private static RectTransform AddChoiceRow(Transform column, string heading)
        {
            UiFactory.SetLayout(UiFactory.CreateLabel(column, heading, 20, UiFactory.AccentCeladon).gameObject, prefH: 28f);
            var row = UiFactory.CreateRow(column, heading, 150f, 10f);
            UiFactory.SetLayout(row.gameObject, flexH: 1f);
            row.GetComponent<HorizontalLayoutGroup>().childForceExpandHeight = true;
            return row;
        }

        private static (int, Image, GameObject) AddChoice(Transform row, int place, Sprite sprite, string name, Action onClick)
        {
            var card = UiFactory.CreateSkinned(row, name, "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.SetLayout(card.gameObject, prefW: 0f, flexW: 1f);
            UiFactory.MakeClickable(card, onClick);
            UiFactory.Stretch((RectTransform)UiFactory.CreateFramedPicture(card, "Picture", sprite, trim: 0.03f).transform.parent, 9f, 40f, 9f, 9f);
            UiFactory.Place(UiFactory.CreateLabel(card, name, 19, align: TextAnchor.MiddleCenter), 0.5f, 0f, 0f, 10f, 140f, 28f);
            var check = UiFactory.CreatePicture(card, "Check", UiFactory.Skin("disc_check"));
            UiFactory.Place(check, 1f, 1f, 4f, 4f, 34f, 34f);
            return (place, card.GetComponent<Image>(), check.gameObject);
        }

        // ---------------------------------------------------------------- opening and choosing

        private void Show(bool inRoom, Action pickHero, Action openShop)
        {
            _inRoom = inRoom;
            _pickHero = () => { Close(); pickHero(); };
            _openShop = openShop;
            foreach (var button in _shopButtons) button.SetActive(openShop != null);
            foreach (var note in _shopNotes) note.SetActive(openShop == null);
            RefreshCode();
            _root.SetAsLastSibling();
            _root.gameObject.SetActive(true);
        }

        private void Close() => _root.gameObject.SetActive(false);

        private void ShowPage(int page)
        {
            for (int i = 0; i < _pages.Count; i++)
            {
                UiFactory.SetChip(_chips[i], i == page);
                _pages[i].gameObject.SetActive(i == page);
            }
        }

        private void RefreshCode()
        {
            string code = EncodeShareCode(_ai, _rule, _map, _advisor);
            PlayerPrefs.SetString(PrefWorkshopCodeKey, code);
            PlayerPrefs.Save();
            _codeText.text = code;
            _startText.text = _inRoom ? "发到房间" : "开始挑战";
            Mark(_ruleCards, _rule == 1 ? 0 : _rule);
            Mark(_mapCards, _map);
        }

        private static void Mark(List<(int place, Image card, GameObject check)> cards, int picked)
        {
            foreach (var (place, card, check) in cards)
            {
                UiFactory.SetCard(card, place == picked);
                check.SetActive(place == picked);
            }
        }

        private void UseCode()
        {
            if (TryDecodeShareCode(_codeInput.text, out int ai, out int rule, out int map, out bool advisor))
            {
                (_ai, _rule, _map, _advisor) = (ai, rule, map, advisor);
                _codeInput.text = string.Empty;
                RefreshCode();
            }
            else _ctx.App.ShowNotice("这个挑战码不对，再看看有没有输错");
        }

        private void Start()
        {
            Close();
            if (_inRoom)
            {
                _ctx.App.RequestSendRoomChat($"来试试我的挑战码 {_codeText.text}：{UiFactory.MapName(_ctx.Catalogs, Maps[_map])}，{Rules[_rule].name}");
                return;
            }
            StartRound(Rules[_rule].mode, 3, Maps[_map]);
        }

        private void StartRound(OfflinePracticeMode mode, int rivals, ushort map)
        {
            byte role = (byte)PlayerPrefs.GetInt("qqt_role", 1);
            SoloReplayMemory.Remember(role, rivals, mode, map);
            _ctx.App.StartOfflineSoloMatch(role, rivals, mode, map);
        }

        // ---------------------------------------------------------------- hints while playing

        /// <summary>One hint beside the board. It stays while the player goes on, and only its two buttons take taps.</summary>
        private void ShowHint(int hint)
        {
            var hints = Hints();
            if (_hintCard == null)
            {
                _hintCard = UiFactory.CreateSkinned(UiFactory.RootCanvas.transform, "Hint", "card", UiFactory.BgSlateLight);
                UiFactory.Place(_hintCard, 0f, 1f, 12f, -66f, 284f, 234f);
                UiFactory.AddVLayout(_hintCard.gameObject, 6f, 18, 16);
                var head = UiFactory.CreateRow(_hintCard, "Head", 44f, 8f);
                _hintIcon = UiFactory.CreatePicture(head, "Icon", null, 44f, 44f);
                _hintTitle = UiFactory.CreateLabel(head, string.Empty, 21, UiFactory.AccentCeladon);
                UiFactory.SetLayout(_hintTitle.gameObject, prefH: 44f, flexW: 1f);
                _hintText = UiFactory.CreateText(_hintCard, string.Empty, 18);
                UiFactory.SetLayout(_hintText.gameObject, flexH: 1f);
                var foot = UiFactory.CreateRow(_hintCard, "Foot", 44f, 8f);
                var next = UiFactory.CreateButton(foot, string.Empty, () => ShowHint(_hint + 1), fontSize: 18, width: 118f, height: 44f);
                _nextText = next.GetComponentInChildren<Text>();
                UiFactory.CreateButton(foot, "跳过引导", () => ShowHint(hints.Length), UiFactory.AccentMuted, fontSize: 18, width: 122f, height: 44f);
            }
            _hint = hint;
            _hintCard.gameObject.SetActive(hint < hints.Length);
            _hintCard.SetAsLastSibling();
            if (hint >= hints.Length) return;
            UiFactory.SetPicture(_hintIcon, UiFactory.Icon(hints[hint].icon));
            _hintTitle.text = hints[hint].title;
            _hintText.text = hints[hint].text;
            _nextText.text = hint + 1 < hints.Length ? "下一条" : "学会了";
        }

        public static string EncodeShareCode(int ai, int pace, int map, bool freeLlm)
        {
            int payload = ((ai & 3) << 6) | ((pace & 3) << 4) | ((map & 3) << 2) | (freeLlm ? 1 : 0);
            int c0 = 16; // 'Q'
            int c1 = 7;  // 'H'
            int c2 = (payload >> 5) & 31;
            int c3 = payload & 31;
            int c4 = (payload * 7 + 13) & 31;
            int checksum = (c0 + c1 * 3 + c2 * 5 + c3 * 7 + c4 * 11) & 31;
            return new string(new[]
            {
                Base32Alphabet[c0], Base32Alphabet[c1], Base32Alphabet[c2],
                Base32Alphabet[c3], Base32Alphabet[c4], Base32Alphabet[checksum]
            });
        }

        public static bool TryDecodeShareCode(string raw, out int ai, out int pace, out int map, out bool freeLlm)
        {
            ai = 0; pace = 0; map = 0; freeLlm = true;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            string s = raw.Trim().ToUpperInvariant();
            if (s.Length != 6) return false;
            int[] v = new int[6];
            for (int i = 0; i < 6; i++)
            {
                int idx = Base32Alphabet.IndexOf(s[i]);
                if (idx < 0) return false;
                v[i] = idx;
            }
            int expectedCheck = (v[0] + v[1] * 3 + v[2] * 5 + v[3] * 7 + v[4] * 11) & 31;
            if (v[5] != expectedCheck) return false;
            int payload = ((v[2] & 31) << 5) | (v[3] & 31);
            if (((payload * 7 + 13) & 31) != v[4]) return false;
            ai = (payload >> 6) & 3;
            pace = (payload >> 4) & 3;
            map = (payload >> 2) & 3;
            freeLlm = (payload & 1) == 1;
            return true;
        }
    }
}
