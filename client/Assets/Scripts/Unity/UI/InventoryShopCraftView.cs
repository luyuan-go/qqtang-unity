using System;
using System.Collections.Generic;
using Qqtang.Core.Protocol;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// The pages about things: the bag, the sugar coin shop (CommerceView shows it inside the window of the 商城 tab) and the
    /// forge with its three crafts: eggs, recipes and outfits.
    /// </summary>
    public sealed class InventoryShopCraftView
    {
        private const byte Worn = 1, InCabinet = 2, Learned = 4; // ITEM_INFO status

        private static readonly (string name, string egg, ushort eggId, string hammerName, string hammer, ushort hammerId)[] Eggs =
        {
            ("铁蛋", "egg_iron", 9001, "铁锤", "hammer_iron", 9011), ("银蛋", "egg_silver", 9002, "银锤", "hammer_silver", 9012),
            ("金蛋", "egg_gold", 9003, "金锤", "hammer_gold", 9013), ("彩蛋", "egg_festive", 9004, "金锤", "hammer_gold", 9013)
        };

        private static readonly string[] ForgeColors = { "白", "黑", "蓝", "红", "绿", "紫" };

        private readonly UiContext _ctx;
        public readonly RectTransform InventoryRoot;
        public readonly RectTransform ShopRoot;
        public readonly RectTransform CraftRoot;

        // Bag
        private readonly Shelf _bag;
        private readonly Dictionary<ushort, Image> _bagCards = new Dictionary<ushort, Image>();
        private readonly Detail _bagDetail;
        private readonly Button _mainButton, _cabinetButton;
        private ushort _bagPick;
        private Action _mainAction;

        // Sugar coin shop
        private readonly Shelf _shop;

        // Forge
        private readonly List<Button> _craftChips = new List<Button>();
        private readonly RectTransform[] _craftPages = new RectTransform[3], _craftSides = new RectTransform[3];
        private readonly Text _craftSideTitle;
        private int _craft;

        private readonly List<(Image card, Text counts)> _eggCards = new List<(Image, Text)>();
        private readonly Image _hammer;
        private readonly Button _hitButton;
        private readonly Text _hitHint;
        private readonly RectTransform _finds;
        private int _egg;

        private readonly Shelf _recipes;
        private readonly Dictionary<ushort, Image> _recipeCards = new Dictionary<ushort, Image>();
        private readonly Detail _recipeDetail;
        private readonly RectTransform _materials;
        private readonly Button _combineButton;
        private ushort _recipePick;

        private readonly Shelf _outfits;
        private readonly Dictionary<ushort, Image> _outfitCards = new Dictionary<ushort, Image>();
        private readonly Detail _outfitDetail;
        private readonly List<(ushort id, Image card, Text count)> _crystals = new List<(ushort, Image, Text)>();
        private readonly Button _forgeButton;
        private ushort _outfitPick, _crystal = 20051;

        public InventoryShopCraftView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;

            // ---------------- bag
            var page = UiFactory.CreatePage(parent, "InventoryView");
            InventoryRoot = (RectTransform)page.parent;
            var window = UiFactory.CreateWindow(page, "Bag", "我的背包", out RectTransform body, big: true);
            UiFactory.SetLayout(window.gameObject, flexW: 1f);
            UiFactory.AddVLayout(body.gameObject, 8f, 0, 0);
            _bag = new Shelf(body, "搜索背包", 126f, 152f, RefreshInventory);

            AddSide(page, "道具详情", out body, out _);
            _bagDetail = new Detail(body, "点一件东西看看");
            _mainButton = UiFactory.CreateCta(_bagDetail.Root, "装备", () => _mainAction?.Invoke(), 26);
            UiFactory.SetLayout(_mainButton.gameObject, prefH: 66f);
            _cabinetButton = UiFactory.CreateCta(_bagDetail.Root, "收进收藏柜", ToggleCabinet, 21, "cta_cream");
            UiFactory.SetLayout(_cabinetButton.gameObject, prefH: 56f);

            // ---------------- sugar coin shop
            ShopRoot = UiFactory.CreateEmpty(parent, "SugarShop");
            UiFactory.Stretch(ShopRoot);
            UiFactory.AddVLayout(ShopRoot.gameObject, 8f, 0, 0);
            _shop = new Shelf(ShopRoot, "搜索商品", 150f, 192f, RefreshShop);
            UiFactory.SetLayout(UiFactory.CreateLabel(ShopRoot, "只收糖币，不用花钱 · 装扮买到就永久有效", 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal).gameObject, prefH: 24f);

            // ---------------- forge
            page = UiFactory.CreatePage(parent, "CraftView");
            CraftRoot = (RectTransform)page.parent;
            window = UiFactory.CreateWindow(page, "Forge", "炼器坊", out body, big: true);
            UiFactory.SetLayout(window.gameObject, flexW: 1f);
            UiFactory.AddVLayout(body.gameObject, 10f, 0, 0);
            var tabs = UiFactory.CreateRow(body, "Crafts", 46f, 10f, TextAnchor.MiddleCenter);
            string[] crafts = { "砸彩蛋", "配方合成", "装扮锻造" };
            for (int i = 0; i < crafts.Length; i++)
            {
                int craft = i;
                _craftChips.Add(UiFactory.CreateChip(tabs, crafts[i], () => ShowCraft(craft), 170f, 46f, 21));
            }
            var field = UiFactory.CreateEmpty(body, "Field");
            UiFactory.SetLayout(field.gameObject, flexW: 1f, flexH: 1f);
            AddSide(page, "砸蛋所得", out body, out _craftSideTitle);
            for (int i = 0; i < crafts.Length; i++)
            {
                _craftPages[i] = AddLayer(field, crafts[i]);
                _craftSides[i] = AddLayer(body, crafts[i]);
            }

            // Eggs
            var cards = UiFactory.CreateEmpty(_craftPages[0], "Eggs");
            UiFactory.SetLayout(cards.gameObject, flexH: 1f);
            UiFactory.AddHLayout(cards.gameObject, 10f, 0, 0).childForceExpandHeight = true;
            for (int i = 0; i < Eggs.Length; i++)
            {
                int egg = i;
                var card = UiFactory.CreateSkinned(cards, Eggs[i].name, "card", UiFactory.BgSlateLight, blocksClicks: true);
                UiFactory.SetLayout(card.gameObject, prefW: 0f, flexW: 1f);
                UiFactory.MakeClickable(card, () => { _egg = egg; RefreshEggs(); });
                var stand = UiFactory.CreatePicture(card, "Pedestal", UiFactory.Skin("pedestal"));
                UiFactory.FootLine(stand, 84f, 66f);
                var picture = UiFactory.CreatePicture(card, "Egg", UiFactory.Skin(Eggs[i].egg));
                UiFactory.Stretch(picture.rectTransform, 12f, 112f, 12f, 14f);
                var name = UiFactory.CreateLabel(card, Eggs[i].name, 27, align: TextAnchor.MiddleCenter);
                UiFactory.FootLine(name, 42f, 38f);
                var counts = UiFactory.OneLine(UiFactory.CreateLabel(card, string.Empty, 17, UiFactory.TextSubtle, TextAnchor.MiddleCenter));
                UiFactory.FootLine(counts, 16f, 24f);
                _eggCards.Add((card.GetComponent<Image>(), counts));
            }
            var hit = UiFactory.CreateRow(_craftPages[0], "Hit", 92f, 2f, TextAnchor.MiddleCenter);
            _hammer = UiFactory.CreatePicture(hit, "Hammer", null);
            UiFactory.SetLayout(_hammer.gameObject, prefW: 92f, prefH: 92f);
            _hitButton = UiFactory.CreateCta(hit, "砸一下", OnBreakEgg, 34);
            UiFactory.SetLayout(_hitButton.gameObject, prefW: 330f, prefH: 84f);
            UiFactory.SetLayout(UiFactory.CreateEmpty(hit, "Balance").gameObject, prefW: 92f);
            _hitHint = UiFactory.CreateLabel(_craftPages[0], string.Empty, 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal);
            UiFactory.SetLayout(_hitHint.gameObject, prefH: 22f);

            var finds = UiFactory.CreateScrollView(_craftSides[0], "Finds", out _finds, spacing: 7f);
            UiFactory.SetLayout(finds.gameObject, flexW: 1f, flexH: 1f);
            UiFactory.CreateEmptyNote(_finds, "砸开的东西会放在这里，\n也已经收进背包");
            UiFactory.SetLayout(UiFactory.CreateLabel(_craftSides[0], "彩蛋和锤子在糖币商城有售", 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal).gameObject, prefH: 24f);

            // Recipes
            _recipes = new Shelf(_craftPages[1], null, 132f, 152f, RefreshRecipes);
            _recipeDetail = new Detail(_craftSides[1], "点一张配方看看", 92f);
            _materials = UiFactory.CreateEmpty(_recipeDetail.Root, "Materials");
            UiFactory.AddVLayout(_materials.gameObject, 4f, 0, 0);
            _combineButton = UiFactory.CreateCta(_recipeDetail.Root, "合成", OnCombine, 26);
            UiFactory.SetLayout(_combineButton.gameObject, prefH: 64f);

            // Outfits
            _outfits = new Shelf(_craftPages[2], null, 126f, 152f, RefreshOutfits);
            _outfitDetail = new Detail(_craftSides[2], "点一件装扮，\n再选一颗水晶", 112f);
            var crystals = UiFactory.CreateEmpty(_outfitDetail.Root, "Crystals").gameObject.AddComponent<GridLayoutGroup>();
            crystals.cellSize = new Vector2(58f, 72f);
            crystals.spacing = new Vector2(5f, 5f);
            crystals.childAlignment = TextAnchor.MiddleCenter;
            for (ushort id = 20051; id <= 20057; id++)
            {
                ushort crystal = id;
                var card = UiFactory.CreateSkinned(crystals.transform, "Crystal_" + id, "card", UiFactory.BgSlateLight, blocksClicks: true);
                UiFactory.MakeClickable(card, () => { _crystal = crystal; RefreshOutfits(); });
                UiFactory.Place(UiFactory.CreatePicture(card, "Picture", _ctx.Art.GetItemIconSprite(id)), 0.5f, 1f, 0f, -8f, 38f, 38f);
                var count = UiFactory.CreateLabel(card, string.Empty, 15, align: TextAnchor.MiddleCenter);
                UiFactory.Place(count, 0.5f, 0f, 0f, 6f, 46f, 20f);
                _crystals.Add((id, card.GetComponent<Image>(), count));
            }
            _forgeButton = UiFactory.CreateCta(_outfitDetail.Root, "开始锻造", OnForgeAvatar, 26);
            UiFactory.SetLayout(_forgeButton.gameObject, prefH: 64f);

            ShowCraft(0);
            SetActiveView(MainTab.Lobby);
        }

        private static void AddSide(Transform page, string title, out RectTransform body, out Text titleText)
        {
            var side = UiFactory.CreateWindow(page, "Side", title, out body, out titleText);
            UiFactory.SetLayout(side.gameObject, prefW: 344f, minW: 276f);
        }

        private static RectTransform AddLayer(Transform field, string name)
        {
            var layer = UiFactory.CreateEmpty(field, name);
            UiFactory.Stretch(layer);
            UiFactory.AddVLayout(layer.gameObject, 8f, 0, 0);
            return layer;
        }

        public void SetActiveView(MainTab tab)
        {
            InventoryRoot.gameObject.SetActive(tab == MainTab.Inventory);
            ShopRoot.gameObject.SetActive(tab == MainTab.Shop);
            CraftRoot.gameObject.SetActive(tab == MainTab.ForgeEgg);
            RefreshAllVisible();
        }

        public void RefreshAllVisible()
        {
            if (InventoryRoot.gameObject.activeSelf) RefreshInventory();
            if (ShopRoot.gameObject.activeInHierarchy) RefreshShop();
            if (CraftRoot.gameObject.activeSelf) ShowCraft(_craft);
        }

        // ---------------------------------------------------------------- what is known about a thing

        private ItemInfoData Owned(ushort id) => _ctx.Store.Inventory.Find(i => i.ItemId == id && i.Quantity > 0);

        /// <summary>How many can be used; what lies in the cabinet cannot.</summary>
        private uint Count(uint id) => Owned((ushort)id) is ItemInfoData item && item.Status != InCabinet ? item.Quantity : 0;

        private string KindOf(ushort id) => _ctx.Catalogs.ItemsById.TryGetValue(id, out var item) ? item.Kind : string.Empty;

        private CombineRecipeEntry RecipeOfBook(ushort id) => _ctx.Catalogs.CombineRecipes.Find(r => r.BookItemId == id);

        private Sprite Look(ushort id) => _ctx.Art.GetItemLookSprite(_ctx.Catalogs.GetEquipmentSlot(id), id);

        private int GroupOf(ushort id)
        {
            string slot = _ctx.Catalogs.GetEquipmentSlot(id);
            if (slot == "bubble") return 2;
            if (slot is "phantom" or "footprint" or "entrance") return 3;
            if (!string.IsNullOrEmpty(slot) && slot != "platform_effect") return 1;
            return KindOf(id) is "material" or "forge-gem" ? 5 : 4;
        }

        public string KindLabel(ushort id)
        {
            switch (_ctx.Catalogs.GetEquipmentSlot(id))
            {
                case "bubble": return _ctx.Art.HasOwnFlame(id) ? "糖泡+同款水柱" : "糖泡皮肤";
                case "phantom": return "残影";
                case "footprint": return "脚印";
                case "entrance": return "入场特效";
                case "background": return "房间主题";
                case "namecard": case "namecard_bound": return "名片";
                case "frame": return "相框";
                case "cloth_adornment": return "衣服";
                case "head_front": case "head_top": return "帽子";
                case "mouth": case "face": return "脸饰";
                case "ear": return "护身";
                case "front_pack": case "back_pack": return "背饰";
            }
            if (RecipeOfBook(id) != null) return "配方书";
            switch (KindOf(id))
            {
                case "material": return "合成材料";
                case "forge-gem": return "锻造水晶";
                case "inventory-consumable": return "对局道具";
                case "pet-card": return "灵宠卡";
                case "pet-food": return "灵宠粮食";
                case "pet-skill-book": return "灵宠技能";
                default: return id >= 9001 && id <= 9013 ? "砸彩蛋" : "功能道具";
            }
        }

        /// <summary>What it is good for. Only says what this game really does with it.</summary>
        public string UseNote(ushort id)
        {
            string slot = _ctx.Catalogs.GetEquipmentSlot(id);
            if (slot == "platform_effect" || id == SpecialItemIds.CompetitiveAiCard || id == SpecialItemIds.SinglePlayerBossCard) return "放在背包里就有效，收进收藏柜就停用";
            if (!string.IsNullOrEmpty(slot))
            {
                if (Look(id) == _ctx.Art.GetItemIconSprite(id)) return "收藏品，目前还不会画到角色身上";
                return slot == "background" ? "你当房主时，全房间都看得到" : slot == "namecard" ? "铺在你的席位上，全房间都看得到" : "对局里所有人都看得到";
            }
            if (RecipeOfBook(id) is CombineRecipeEntry recipe) return $"学会后可以在「锻造」里合成「{ProductName(recipe)}」";
            switch (KindOf(id))
            {
                case "material": return "在「锻造」里合成道具";
                case "forge-gem": return "在「锻造」里给装扮加光效";
                case "inventory-consumable": return "带进对局里使用";
                case "pet-card": case "pet-food": case "pet-skill-book": return "在「灵宠」里使用";
            }
            if (id >= 9001 && id <= 9013) return "在「锻造」里砸彩蛋";
            return id == SpecialItemIds.SinglePlayerAdventureCard ? "有了它，一个人也能出发探险" : string.Empty;
        }

        // ---------------------------------------------------------------- bag

        /// <summary>Worn by the hero who is played now: every hero has clothes of their own. Without an own room theme or name card a hero shows another's.</summary>
        private bool IsWorn(ItemInfoData item)
        {
            if (item.Status != Worn) return false;
            byte hero = _ctx.Store.GameInfo?.RoleId ?? 1;
            string slot = _ctx.Catalogs.GetEquipmentSlot(item.ItemId);
            return slot is "background" or "namecard" ? _ctx.Catalogs.WornRoomItem(_ctx.Store.Inventory, hero, slot) == item.ItemId : item.RoleId == 0 || item.RoleId == hero;
        }

        public void RefreshInventory()
        {
            _bag.Fill(_ctx.Store.Inventory, it => (_ctx.Catalogs.GetItemName(it.ItemId), GroupOf(it.ItemId), (it.ItemId, it.Quantity, it.Status, IsWorn(it)).GetHashCode()),
                _bagCards.Clear, AddBagCard, "这里还没有东西，\n去商城看看吧");
            if (Owned(_bagPick) == null) _bagPick = _bag.First is ItemInfoData first ? first.ItemId : (ushort)0;
            ShowBagDetail();
        }

        private void AddBagCard(ItemInfoData item)
        {
            ushort id = item.ItemId;
            var card = UiFactory.CreateItemCard(_bag.Content, Look(id), _ctx.Catalogs.GetItemName(id), $"×{item.Quantity}", () => { _bagPick = id; ShowBagDetail(); });
            _bagCards[id] = card.GetComponent<Image>();
            if (IsWorn(item)) UiFactory.CreateCornerTag(card, "已装备", UiFactory.TagGreen);
            else if (item.Status == InCabinet) UiFactory.CreateCornerTag(card, "收藏柜", UiFactory.TagGrey);
            else if (item.Status == Learned) UiFactory.CreateCornerTag(card, "已学会", UiFactory.TagBlue);
        }

        private void ShowBagDetail()
        {
            foreach (var pair in _bagCards) UiFactory.SetCard(pair.Value, pair.Key == _bagPick);
            var item = Owned(_bagPick);
            _bagDetail.Show(item != null);
            if (item == null) return;

            ushort id = item.ItemId;
            string note = UseNote(id);
            if (item.Effect > 0 && item.Color < ForgeColors.Length) note += $"\n锻造光效：{ForgeColors[item.Color]}色";
            _bagDetail.Set(Look(id), _ctx.Catalogs.GetItemName(id), KindLabel(id), $"{note}\n拥有 {item.Quantity} 件");

            string label = null;
            _mainAction = () => _ctx.App.RequestSetItemStatus(id, IsWorn(item) ? (byte)0 : Worn);
            string slot = _ctx.Catalogs.GetEquipmentSlot(id);
            if (RecipeOfBook(id) != null)
            {
                _mainAction = () => _ctx.App.RequestUseItemInRoom(id);
                if (item.Status != Learned) label = "学会配方";
            }
            else if (!string.IsNullOrEmpty(slot) && slot != "platform_effect") label = IsWorn(item) ? "卸下" : "装备";
            else if (KindOf(id) == "inventory-consumable") label = IsWorn(item) ? "先不带" : "带进对局";
            _mainButton.gameObject.SetActive(label != null && item.Status != InCabinet);
            if (label != null) _mainButton.GetComponentInChildren<Text>().text = label;
            _cabinetButton.gameObject.SetActive(item.Status != Learned);
            _cabinetButton.GetComponentInChildren<Text>().text = item.Status == InCabinet ? "从收藏柜取出" : "收进收藏柜";
        }

        private void ToggleCabinet()
        {
            var item = Owned(_bagPick);
            if (item != null) _ctx.App.RequestSetItemStatus(item.ItemId, item.Status == InCabinet ? (byte)0 : InCabinet);
        }

        // ---------------------------------------------------------------- sugar coin shop

        public void RefreshShop()
        {
            uint money = _ctx.Store.GameInfo?.Money ?? 0;
            HashSet<uint> soldForSpirit = _ctx.Store.CommerceCatalog?.AllItemIds();
            _shop.Fill(_ctx.Catalogs.ShopCommodities.FindAll(c => soldForSpirit == null || !soldForSpirit.Contains(c.ItemId)),
                c => (GoodsName(c), GroupOf(c.ItemId), (c.CommodityId, money >= c.SugarPrice).GetHashCode()), null, AddGoodsCard, "没有找到这样的商品");
        }

        // The old catalog writes the number or the days behind the name, 「小喇叭[4个」. The days do not count here: what is bought stays.
        private static string GoodsName(ShopCommodityEntry goods)
        {
            int cut = goods.Name.IndexOf('[');
            return cut > 0 ? goods.Name.Substring(0, cut) : goods.Name;
        }

        private void AddGoodsCard(ShopCommodityEntry goods)
        {
            string name = GoodsName(goods), many = goods.Quantity > 1 ? $" ×{goods.Quantity}" : string.Empty;
            bool enough = (_ctx.Store.GameInfo?.Money ?? 0) >= goods.SugarPrice;
            var card = UiFactory.CreateItemCard(_shop.Content, Look(goods.ItemId), name, KindLabel(goods.ItemId) + many, null, foot: 42f);
            var foot = UiFactory.CreateFoot(card, 38f);
            var buy = UiFactory.CreateButton(foot, UiFactory.Number(goods.SugarPrice), () => AskBuy(goods, name + many), UiFactory.AccentCeladon, fontSize: 18, width: 124f, height: 38f);
            UiFactory.Place(UiFactory.CreatePicture(buy.transform, "Coin", UiFactory.Icon("coin")), 0f, 0.5f, 14f, 0f, 26f, 26f);
            UiFactory.Stretch(buy.GetComponentInChildren<Text>().rectTransform, 42f, 1f, 14f, 1f);
            buy.interactable = enough;
        }

        private void AskBuy(ShopCommodityEntry goods, string name)
        {
            uint money = _ctx.Store.GameInfo?.Money ?? 0;
            string note = UseNote(goods.ItemId);
            UiDialogs.Confirm(ShopRoot, "确认购买",
                $"「{name}」\n{UiFactory.Number(goods.SugarPrice)} 糖币（余额 {UiFactory.Number(money)}，买后剩 {UiFactory.Number((long)money - goods.SugarPrice)}）" + (note.Length > 0 ? "\n" + note : string.Empty),
                "购买", () => _ctx.App.RequestBuyCommodity(goods.CommodityId, name));
        }

        // ---------------------------------------------------------------- forge

        private void ShowCraft(int craft)
        {
            _craft = craft;
            for (int i = 0; i < _craftPages.Length; i++)
            {
                UiFactory.SetChip(_craftChips[i], i == craft);
                _craftPages[i].gameObject.SetActive(i == craft);
                _craftSides[i].gameObject.SetActive(i == craft);
            }
            _craftSideTitle.text = craft == 0 ? "砸蛋所得" : craft == 1 ? "配方详情" : "装扮锻造";
            if (craft == 0) RefreshEggs();
            else if (craft == 1) RefreshRecipes();
            else RefreshOutfits();
        }

        private void RefreshEggs()
        {
            for (int i = 0; i < Eggs.Length; i++)
            {
                UiFactory.SetCard(_eggCards[i].card, i == _egg);
                _eggCards[i].counts.text = $"{Eggs[i].name} {Count(Eggs[i].eggId)} · {Eggs[i].hammerName} {Count(Eggs[i].hammerId)}";
            }
            var egg = Eggs[_egg];
            bool hasEgg = Count(egg.eggId) > 0, hasHammer = Count(egg.hammerId) > 0;
            UiFactory.SetPicture(_hammer, UiFactory.Skin(egg.hammer));
            _hitButton.interactable = hasEgg && hasHammer;
            _hitHint.text = hasEgg && hasHammer ? $"用掉 1 个{egg.name}和 1 把{egg.hammerName}"
                : $"还缺{(hasEgg ? egg.hammerName : hasHammer ? egg.name : egg.name + "和" + egg.hammerName)}，可以用糖币在商城买到";
        }

        private void OnBreakEgg()
        {
            bool first = _finds.GetComponentInChildren<Image>() == null;
            _hitButton.interactable = false; // until the bag has changed: a second tap must not cost a second egg
            _ctx.App.RequestBreakEgg(Eggs[_egg].hammerId, Eggs[_egg].eggId, res =>
            {
                RefreshEggs();
                if (res.ResultId != 0) return;
                if (first) UiFactory.ClearChildren(_finds);
                var row = UiFactory.CreateSkinned(_finds, "Find", "row", UiFactory.BgSlateLight);
                row.SetAsFirstSibling();
                UiFactory.SetLayout(row.gameObject, prefH: 62f);
                UiFactory.AddHLayout(row.gameObject, 12f, 14, 6);
                ushort id = (ushort)res.ShowItemId;
                AddPicture(row, id, 48f);
                UiFactory.SetLayout(UiFactory.CreateLabel(row, _ctx.Catalogs.GetItemName(id), 19).gameObject, prefH: 34f, flexW: 1f);
            });
        }

        private void AddPicture(Transform row, ushort id, float size)
        {
            var place = UiFactory.CreateEmpty(row, "Picture");
            UiFactory.SetLayout(place.gameObject, prefW: size, prefH: size);
            UiFactory.CreateItemPicture(place, Look(id), size);
        }

        // The recipe list has older names for some of its products than the bag, the shop and the books.
        private string ProductName(CombineRecipeEntry recipe) => _ctx.Catalogs.GetItemName((ushort)recipe.ProductItemId);

        private bool CanCombine(CombineRecipeEntry recipe) => Owned((ushort)recipe.BookItemId)?.Status == Learned && recipe.Materials.TrueForAll(m => Count(m.itemId) >= m.qty);

        private void RefreshRecipes()
        {
            _recipes.Fill(_ctx.Catalogs.CombineRecipes, r => (ProductName(r), 0, (r.ProductItemId, CanCombine(r), Owned((ushort)r.BookItemId)?.Status).GetHashCode()),
                _recipeCards.Clear, recipe =>
                {
                    ushort id = (ushort)recipe.ProductItemId;
                    bool learned = Owned((ushort)recipe.BookItemId)?.Status == Learned;
                    var card = UiFactory.CreateItemCard(_recipes.Content, Look(id), ProductName(recipe), CanCombine(recipe) ? "可以合成" : learned ? "材料不够" : "还没学会", () => { _recipePick = id; RefreshRecipes(); });
                    _recipeCards[id] = card.GetComponent<Image>();
                    if (CanCombine(recipe)) UiFactory.CreateCornerTag(card, "可合成", UiFactory.TagGreen);
                }, "没有找到这样的配方");

            var picked = _ctx.Catalogs.CombineRecipes.Find(r => r.ProductItemId == _recipePick) ?? _recipes.First as CombineRecipeEntry;
            _recipeDetail.Show(picked != null);
            if (picked == null) return;
            _recipePick = (ushort)picked.ProductItemId;
            foreach (var pair in _recipeCards) UiFactory.SetCard(pair.Value, pair.Key == _recipePick);

            _recipeDetail.Set(Look(_recipePick), ProductName(picked), picked.Category, picked.Description);
            UiFactory.ClearChildren(_materials);
            var book = Owned((ushort)picked.BookItemId);
            AddNeed((ushort)picked.BookItemId, _ctx.Catalogs.GetItemName((ushort)picked.BookItemId), book == null ? "还没有" : book.Status == Learned ? "已学会" : "可以学", book != null);
            foreach (var m in picked.Materials)
            {
                uint have = Count(m.itemId);
                AddNeed((ushort)m.itemId, m.name, $"{have} / {m.qty}", have >= m.qty);
            }
            bool canLearn = book != null && book.Status != Learned;
            _combineButton.GetComponentInChildren<Text>().text = canLearn ? "学会配方" : "合成";
            _combineButton.interactable = canLearn || CanCombine(picked);
        }

        private void AddNeed(ushort id, string name, string have, bool enough)
        {
            var row = UiFactory.CreateSkinned(_materials, "Need", "row", UiFactory.BgSlateLight);
            UiFactory.SetLayout(row.gameObject, prefH: 38f);
            UiFactory.AddHLayout(row.gameObject, 8f, 14, 2);
            AddPicture(row, id, 32f);
            UiFactory.SetLayout(UiFactory.CreateLabel(row, name, 16).gameObject, prefH: 28f, flexW: 1f);
            UiFactory.SetLayout(UiFactory.CreateLabel(row, have, 16, enough ? UiFactory.AccentCeladon : UiFactory.AccentVermilion, TextAnchor.MiddleRight).gameObject, prefW: 62f, prefH: 28f);
        }

        private void OnCombine()
        {
            var recipe = _ctx.Catalogs.CombineRecipes.Find(r => r.ProductItemId == _recipePick);
            if (recipe == null) return;
            if (!CanCombine(recipe)) _ctx.App.RequestUseItemInRoom((ushort)recipe.BookItemId); // the button then says 学会配方
            else _ctx.App.RequestCombineForge(recipe.ProductItemId, 0, recipe.Materials.ConvertAll(m => m.itemId));
        }

        // What the forge takes: caps, clothes, wings and bubbles, and these, which the client wears elsewhere (avatarforge.ini).
        private static readonly HashSet<ushort> AlsoForged = new HashSet<ushort>
        {
            115, 136, 195, 241, 300, 1007, 1032, 1033, 1034, 1035, 1240, 1259, 1302, 1320, 1324,
            1425, 1478, 1479, 1480, 1540, 1542, 1543, 1547, 1642, 1711, 1712, 1713, 1717, 1719, 1762
        };

        private bool CanForge(ushort id) => AlsoForged.Contains(id) || _ctx.Catalogs.GetEquipmentSlot(id) is "head_front" or "cloth_adornment" or "front_pack" or "bubble";

        private void RefreshOutfits()
        {
            _outfits.Fill(_ctx.Store.Inventory.FindAll(i => i.Quantity > 0 && i.Status != InCabinet && CanForge(i.ItemId)),
                i => (_ctx.Catalogs.GetItemName(i.ItemId), 0, (i.ItemId, i.Effect, i.Color).GetHashCode()), _outfitCards.Clear, item =>
                {
                    ushort id = item.ItemId;
                    string glow = item.Effect > 0 && item.Color < ForgeColors.Length ? $"{ForgeColors[item.Color]}色光效" : KindLabel(id);
                    var card = UiFactory.CreateItemCard(_outfits.Content, Look(id), _ctx.Catalogs.GetItemName(id), glow, () => { _outfitPick = id; RefreshOutfits(); });
                    _outfitCards[id] = card.GetComponent<Image>();
                }, "还没有可以锻造的装扮：\n帽子、衣服、翅膀和糖泡都可以");

            if (!_outfitCards.ContainsKey(_outfitPick)) _outfitPick = _outfits.First is ItemInfoData first ? first.ItemId : (ushort)0;
            foreach (var pair in _outfitCards) UiFactory.SetCard(pair.Value, pair.Key == _outfitPick);
            _outfitDetail.Show(_outfitPick != 0);
            if (_outfitPick == 0) return;
            _outfitDetail.Set(Look(_outfitPick), _ctx.Catalogs.GetItemName(_outfitPick), KindLabel(_outfitPick), "选一颗水晶，不一定每次都成功，\n水晶会用掉，装扮不会坏");
            foreach (var (id, card, count) in _crystals)
            {
                UiFactory.SetCard(card, id == _crystal);
                count.text = Count(id).ToString();
            }
            _forgeButton.interactable = Count(_crystal) > 0;
        }

        private void OnForgeAvatar()
        {
            _forgeButton.interactable = false; // until the answer: a second tap must not cost a second crystal
            _ctx.App.RequestForgeAvatar(_outfitPick, _crystal, _ => RefreshOutfits());
        }

        // ---------------------------------------------------------------- building blocks

        /// <summary>One thing large in the side window: its picture on the pedestal, its name, what it is, a few words.</summary>
        private sealed class Detail
        {
            public readonly RectTransform Root;
            private readonly RectTransform _place;
            private readonly Text _name, _kind, _note, _nothing;
            private Sprite _shown;

            public Detail(Transform body, string nothing, float size = 150f)
            {
                _nothing = UiFactory.CreateText(body, nothing, 18, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                UiFactory.Stretch(_nothing.rectTransform);
                _nothing.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
                Root = UiFactory.CreateEmpty(body, "Detail");
                UiFactory.Stretch(Root);
                UiFactory.SetLayout(Root.gameObject, flexW: 1f, flexH: 1f);
                UiFactory.AddVLayout(Root.gameObject, 7f, 0, 0);
                var stage = UiFactory.CreateEmpty(Root, "Stage");
                UiFactory.SetLayout(stage.gameObject, prefH: size + 34f);
                UiFactory.Place(UiFactory.CreatePicture(stage, "Pedestal", UiFactory.Skin("pedestal")), 0.5f, 0f, 0f, 0f, size * 1.26f, size * 0.5f);
                _place = UiFactory.CreateEmpty(stage, "Place");
                UiFactory.Place(_place, 0.5f, 0f, 0f, 32f, size * 1.4f, size);
                _name = UiFactory.CreateLabel(Root, string.Empty, 26, align: TextAnchor.MiddleCenter);
                UiFactory.SetLayout(_name.gameObject, prefH: 36f);
                _kind = UiFactory.CreateTag(UiFactory.CreateRow(Root, "Kind", 30f, 0f, TextAnchor.MiddleCenter), string.Empty, UiFactory.TagGreen, 16, 156f, 30f);
                _note = UiFactory.CreateText(Root, string.Empty, 17, align: TextAnchor.MiddleCenter);
                UiFactory.SetLayout(_note.gameObject, flexH: 1f);
            }

            public void Show(bool on)
            {
                Root.gameObject.SetActive(on);
                _nothing.gameObject.SetActive(!on);
            }

            public void Set(Sprite picture, string name, string kind, string note)
            {
                _name.text = name;
                _kind.text = kind;
                _note.text = note;
                if (picture == _shown) return;
                _shown = picture;
                UiFactory.ClearChildren(_place);
                UiFactory.CreateItemPicture(_place, picture, _place.sizeDelta.y * 0.8f);
            }
        }

        /// <summary>A searchable grid of things in six groups. It grows by a page at a time: the catalog holds thousands.</summary>
        private sealed class Shelf
        {
            private const int PageSize = 60;
            private static readonly string[] Groups = { "全部", "装扮", "糖泡", "特效", "道具", "材料" };

            public readonly RectTransform Content;
            /// <summary>The first of the things shown now.</summary>
            public object First { get; private set; }

            private readonly Action _refresh;
            private readonly List<Button> _chips = new List<Button>();
            private readonly InputField _search;
            private readonly Text _nothing;
            private int _group, _print, _limit = PageSize;

            public Shelf(Transform body, string hint, float cellWidth, float cellHeight, Action refresh)
            {
                _refresh = refresh;
                if (hint != null)
                {
                    var bar = UiFactory.CreateRow(body, "Bar", 42f, 6f);
                    for (int i = 0; i < Groups.Length; i++)
                    {
                        int group = i;
                        var chip = UiFactory.CreateChip(bar, Groups[i], () => { _group = group; StartOver(); }, 84f, 42f);
                        chip.GetComponent<LayoutElement>().minWidth = 62f;
                        UiFactory.SetChip(chip, i == 0);
                        _chips.Add(chip);
                    }
                    _search = UiFactory.CreateInputField(bar, UiFactory.IsNarrow ? "搜索" : hint, height: 42f, icon: "search");
                    _search.GetComponent<LayoutElement>().minWidth = 88f;
                    _search.onValueChanged.AddListener(_ => StartOver());
                }
                var grid = UiFactory.CreateCardGrid(body, "Grid", out Content, cellWidth, cellHeight, 9f);
                UiFactory.SetLayout(grid.gameObject, flexW: 1f, flexH: 1f);
                _nothing = UiFactory.CreateText(grid, string.Empty, 18, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                UiFactory.Stretch(_nothing.rectTransform);
            }

            private void StartOver()
            {
                for (int i = 0; i < _chips.Count; i++) UiFactory.SetChip(_chips[i], i == _group);
                _limit = PageSize;
                Content.anchoredPosition = Vector2.zero;
                _refresh();
            }

            /// <summary>Shows what passes the filter. While that is the same as before nothing is touched: new cards would swallow a tap.</summary>
            public void Fill<T>(List<T> things, Func<T, (string name, int group, int state)> look, Action forget, Action<T> addCard, string nothing) where T : class
            {
                string wanted = _search != null ? _search.text.Trim() : string.Empty;
                var shown = new List<T>();
                int print = 17, more = 0;
                foreach (T thing in things)
                {
                    var (name, group, state) = look(thing);
                    if (_group != 0 && group != _group || wanted.Length > 0 && name.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (shown.Count == _limit) { more++; continue; }
                    shown.Add(thing);
                    print = unchecked(print * 31 + state);
                }
                print = unchecked(print * 31 + more);
                if (print == _print) return;
                _print = print;

                First = shown.Count > 0 ? shown[0] : null;
                _nothing.text = shown.Count > 0 ? string.Empty : nothing;
                UiFactory.ClearChildren(Content);
                forget?.Invoke();
                foreach (T thing in shown) addCard(thing);
                if (more > 0) UiFactory.CreateItemCard(Content, UiFactory.Icon("bag"), "看更多", $"还有 {more} 件", () => { _limit += PageSize; _refresh(); });
            }
        }
    }
}
