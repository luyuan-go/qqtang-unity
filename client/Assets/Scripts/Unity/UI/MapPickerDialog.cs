using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>Choosing a map: the kinds on the left, the maps in the middle, the picked one large on the right.</summary>
    public sealed class MapPickerDialog
    {
        private const int MaxCards = 120; // more are found with the kinds or the search field
        private static readonly string[] FamilyOrder = { "town", "water", "snow", "field", "desert", "bun", "box", "bomb", "match", "mine", "machine", "sculpture", "pig", "treasure", "tank" };

        private readonly UiContext _ctx;
        private readonly RectTransform _root, _familyPanel, _familyList, _cardList;
        private readonly Text _title, _nameText, _familyTag, _ruleText;
        private readonly InputField _search;
        private readonly CoverPicture _bigPicture;
        private readonly Image _bigDice;
        private readonly Button _useButton;
        private readonly List<(Button chip, string family)> _chips = new List<(Button, string)>();
        private readonly List<(ushort id, Image card, GameObject check)> _cards = new List<(ushort, Image, GameObject)>();
        private string _family = string.Empty;
        private ushort _picked;
        private List<MapCatalogEntry> _maps;
        private Action<ushort> _soloUse; // set while a map for the solo practice is chosen: there is no room with its rules then

        public MapPickerDialog(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            _root = UiFactory.CreateModal(parent, "MapPicker", "选择地图", 1190f, 640f, out RectTransform body, out _title, big: true);
            UiFactory.Stretch(body, 30f, 28f, 30f, 62f);
            UiFactory.AddHLayout(body.gameObject, 10f, 0, 0).childForceExpandHeight = true;

            _familyPanel = UiFactory.CreateScrollView(body, "Kinds", out _familyList, spacing: 7f);
            UiFactory.SetLayout(_familyPanel.gameObject, prefW: 168f, minW: 124f);

            var middle = UiFactory.CreateEmpty(body, "Maps");
            UiFactory.SetLayout(middle.gameObject, flexW: 1f);
            UiFactory.AddVLayout(middle.gameObject, 8f, 0, 0);
            _search = UiFactory.CreateInputField(middle, "搜索地图", height: 42f, icon: "search");
            _search.onValueChanged.AddListener(_ => Fill());
            var grid = UiFactory.CreateCardGrid(middle, "Cards", out _cardList, 132f, 142f, 9f);
            UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);

            var right = UiFactory.CreateSkinned(body, "Picked", "card", UiFactory.BgSlateLight);
            UiFactory.SetLayout(right.gameObject, prefW: 312f, minW: 248f);
            UiFactory.AddVLayout(right.gameObject, 8f, 16, 16, TextAnchor.UpperCenter);
            _bigPicture = UiFactory.CreateFramedPicture(right, "Big", null);
            var place = _bigPicture.transform.parent;
            UiFactory.SetLayout(place.gameObject, prefH: 240f);
            _bigDice = UiFactory.CreatePicture(place, "Dice", UiFactory.Skin("dice"));
            UiFactory.Stretch(_bigDice.rectTransform, 44f, 40f, 44f, 40f);
            _nameText = UiFactory.CreateLabel(right, string.Empty, 28, UiFactory.AccentCeladon, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_nameText.gameObject, prefH: 40f);
            var tagRow = UiFactory.CreateRow(right, "Kind", 30f, 0f, TextAnchor.MiddleCenter);
            _familyTag = UiFactory.CreateTag(tagRow, string.Empty, UiFactory.TagGreen, 17, 130f, 30f);
            _ruleText = UiFactory.CreateText(right, string.Empty, 17, align: TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_ruleText.gameObject, flexH: 1f);
            _useButton = UiFactory.CreateCta(right, "选用这张图", Use, 25);
            UiFactory.SetLayout(_useButton.gameObject, prefH: 62f);
        }

        public void Open()
        {
            _soloUse = null;
            _maps = new List<MapCatalogEntry>(_ctx.Catalogs.GetMapsForRoomType(_ctx.Store.GameType));
            bool adventure = _ctx.Store.GameType == RoomGameType.Adventure;
            Begin(adventure ? "选择关卡" : "选择地图", !adventure, _ctx.Store.MapId);
        }

        /// <summary>Choosing a map for the solo practice: any map of one kind, or any map at all.</summary>
        public void OpenSolo(string kind, ushort picked, Action<ushort> use)
        {
            _soloUse = use;
            _maps = new List<MapCatalogEntry>();
            foreach (var map in _ctx.Catalogs.Maps)
                if (kind == null || string.Equals(map.Family, kind, StringComparison.OrdinalIgnoreCase)) _maps.Add(map);
            Begin("选择地图", kind == null, picked);
        }

        private void Begin(string title, bool showKinds, ushort picked)
        {
            _title.text = title;
            _family = string.Empty;
            _search.SetTextWithoutNotify(string.Empty);
            _familyPanel.gameObject.SetActive(showKinds);
            BuildFamilies();
            _root.gameObject.SetActive(true);
            _picked = picked;
            Fill();
        }

        public void Close() => _root.gameObject.SetActive(false);

        private void BuildFamilies()
        {
            var present = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var map in _maps) present.Add(map.Family ?? string.Empty);
            UiFactory.ClearChildren(_familyList);
            _chips.Clear();
            AddFamily("全部", string.Empty);
            foreach (string family in FamilyOrder)
                if (present.Contains(family)) AddFamily(StaticCatalogs.GetFamilyLabel(family), family);
        }

        private void AddFamily(string label, string family)
        {
            var chip = UiFactory.CreateChip(_familyList, label, () => { _family = family; Fill(); }, width: -1f, height: 46f, fontSize: 20);
            _chips.Add((chip, family));
        }

        private void Fill()
        {
            var s = _ctx.Store;
            foreach (var (chip, family) in _chips) UiFactory.SetChip(chip, family == _family);
            UiFactory.ClearChildren(_cardList);
            _cards.Clear();

            bool adventure = _soloUse == null && s.GameType == RoomGameType.Adventure;
            string wanted = (_search.text ?? string.Empty).Trim();
            var maps = new List<(MapCatalogEntry map, bool open)>();
            foreach (var map in _maps)
            {
                if (!adventure && _family.Length > 0 && !string.Equals(map.Family, _family, StringComparison.OrdinalIgnoreCase)) continue;
                if (wanted.Length > 0 && !Contains(map.Name, wanted) && !Contains(map.Family, wanted) && !Contains(StaticCatalogs.GetFamilyLabel(map.Family), wanted) && !map.MapId.ToString().Contains(wanted)) continue;
                maps.Add((map, CanUse(map.MapId, out _)));
            }
            maps.Sort((a, b) => a.open != b.open ? (a.open ? -1 : 1) : a.map.MapId.CompareTo(b.map.MapId)); // what can be played comes first

            if (_soloUse == null && wanted.Length == 0 && _family.Length == 0) AddCard(0, "随机地图", "交给手气", true);
            for (int i = 0; i < maps.Count && i < MaxCards; i++)
            {
                var (map, open) = maps[i];
                string note = _soloUse != null ? StaticCatalogs.GetFamilyLabel(map.Family) : adventure ? "最多 4 人" : open ? $"{map.PlayerLimit} 人" : map.PlayerLimit < s.RoomMembers.Count ? $"只能 {map.PlayerLimit} 人" : $"需 {UiFactory.Number(map.MinPoints)} 分";
                AddCard(map.MapId, UiFactory.MapName(_ctx.Catalogs, map.MapId), note, open);
            }
            if (_cards.Count == 0) UiFactory.CreateEmptyNote(_cardList, "没有找到这样的地图");
            Show(_picked);
        }

        private static bool Contains(string text, string part) => text != null && text.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0;

        private bool CanUse(ushort id, out string reason)
        {
            var s = _ctx.Store;
            reason = string.Empty;
            return _soloUse != null || _ctx.Catalogs.ValidateCompetitiveMapSelection(id, s.GameType, Math.Max(1, s.RoomMembers.Count), s.GameInfo?.Point ?? 0u,
                s.OwnsItem(StaticCatalogs.VipCardItemId), out reason);
        }

        private void AddCard(ushort id, string name, string note, bool open)
        {
            var card = UiFactory.CreateSkinned(_cardList, $"Map_{id}", "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.MakeClickable(card, () => Show(id));
            var picture = UiFactory.CreateFramedPicture(card, "Picture", id == 0 ? null : _ctx.Art.GetMapThumbSprite(id));
            var place = (RectTransform)picture.transform.parent;
            UiFactory.Stretch(place, 9f, 47f, 9f, 9f);
            if (id == 0) UiFactory.Stretch(UiFactory.CreatePicture(place, "Dice", UiFactory.Skin("dice")).rectTransform, 10f, 8f, 10f, 8f);
            if (!open)
            {
                picture.color = new Color(0.45f, 0.45f, 0.45f, 1f);
                UiFactory.Place(UiFactory.CreateIcon(place, "lock", 42f), 0.5f, 0.5f, 0f, 0f, 42f, 42f);
            }
            var title = UiFactory.CreateLabel(card, name, 16, align: TextAnchor.MiddleCenter);
            UiFactory.Place(title, 0.5f, 0f, 0f, 27f, 124f, 21f);
            UiFactory.Place(UiFactory.CreateLabel(card, note, 14, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal), 0.5f, 0f, 0f, 9f, 124f, 19f);
            var check = UiFactory.CreatePicture(card, "Check", UiFactory.Skin("disc_check"));
            UiFactory.Place(check, 1f, 1f, 3f, 3f, 30f, 30f);
            _cards.Add((id, card.GetComponent<Image>(), check.gameObject));
        }

        private void Show(ushort id)
        {
            _picked = id;
            foreach (var (mapId, card, check) in _cards)
            {
                bool on = mapId == id;
                UiFactory.SetCard(card, on);
                check.SetActive(on);
            }

            bool adventure = _soloUse == null && _ctx.Store.GameType == RoomGameType.Adventure;
            _ctx.Catalogs.MapsById.TryGetValue(id, out var map);
            _bigPicture.Show(id == 0 ? null : _ctx.Art.GetMapThumbSprite(id, big: true));
            _bigDice.gameObject.SetActive(id == 0);
            _nameText.text = UiFactory.MapName(_ctx.Catalogs, id);
            string family = StaticCatalogs.GetFamilyLabel(map?.Family);
            UiFactory.SetTag(_familyTag, string.IsNullOrEmpty(family) ? "随机" : family, adventure ? UiFactory.TagPurple : UiFactory.TagGreen);

            bool open = CanUse(id, out string reason);
            _useButton.interactable = open;
            _ruleText.color = open ? UiFactory.TextInk : UiFactory.AccentVermilion;
            _ruleText.text = _soloUse != null ? string.Empty
                : !open ? reason
                : id == 0 ? "开局时从能玩的地图里抽一张"
                : map == null ? string.Empty
                : map.MinPoints > 0 ? $"最多 {map.PlayerLimit} 人 · 需要 {UiFactory.Number(map.MinPoints)} 分" : $"最多 {map.PlayerLimit} 人 · 没有积分要求";
        }

        private void Use()
        {
            Close();
            if (_soloUse != null) _soloUse(_picked);
            else _ctx.App.RequestSelectMap(_picked);
        }
    }
}
