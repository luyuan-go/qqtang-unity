using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Qqtang.Core.Commerce;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// The window of the 商城 tab: the sugar coin shop and the 灵石 side of it, which is the wallet with its top-up, the
    /// cosmetic shelf with gifts and try-ons, and the travel pass (docs/COMMERCE_SERVICE.md §8.3). While no commerce service
    /// has answered, the row of pages is hidden and the window is the sugar coin shop alone.
    /// </summary>
    public sealed class CommerceView
    {
        private enum Page { SugarShop, Shelf, Pass }

        private const float PointsPerVolume = 120f; // services/commerce/internal/pass: 10 tiers of 12 points

        private readonly UiContext _ctx;
        private readonly InventoryShopCraftView _things;

        private readonly RectTransform _root, _strip, _shelfRoot, _passRoot;
        private readonly Text _title, _balanceText;
        private readonly Button _sugarTab, _shelfTab, _passTab;
        private readonly GameObject _passDot, _topUpButton;
        private readonly RectTransform _seriesList, _shelfContent;
        private readonly Text _shelfNote;

        private readonly RectTransform _topUpModal, _topUpTiers;

        private readonly RectTransform _buyModal, _buyPicture, _friendList, _friendRows;
        private readonly Text _buyTitle, _buyName, _buyText, _buyHint, _buyConfirmLabel;
        private readonly Button _buyConfirm;
        private string _buySku;
        private long _buyPrice;
        private bool _buyIsGift;
        private bool _buyIsShort;
        private uint _recipient; // the friend a gift goes to, 0 until one is picked
        private string _shownFriends;

        private readonly RectTransform _previewModal, _previewStage;
        private readonly Text _previewTitle, _previewText;
        private readonly Button _tryOnButton;
        private ushort _previewItem;

        private bool _onShopTab;
        private Page _page = Page.SugarShop;
        private int _volume; // the volume of the pass that is open, as an index
        private CommerceMe _shownMe;
        private CommercePass _shownPass;

        public CommerceView(Transform contentArea, Transform modalParent, UiContext ctx, InventoryShopCraftView things)
        {
            _ctx = ctx;
            _things = things;

            var page = UiFactory.CreatePage(contentArea, "ShopPage");
            _root = (RectTransform)page.parent;
            var window = UiFactory.CreateWindow(page, "Shop", "灵葫商城", out RectTransform body, out _title, big: true);
            UiFactory.SetLayout(window.gameObject, flexW: 1f);
            UiFactory.AddVLayout(body.gameObject, 10f, 0, 0);

            _strip = UiFactory.CreateRow(body, "Pages", 44f);
            _sugarTab = UiFactory.CreateChip(_strip, "糖币商城", () => SelectPage(Page.SugarShop), 142f, 44f, 20);
            _shelfTab = UiFactory.CreateChip(_strip, "灵石商城", () => SelectPage(Page.Shelf), 142f, 44f, 20);
            _passTab = UiFactory.CreateChip(_strip, "通行证", () => SelectPage(Page.Pass), 142f, 44f, 20);
            var dot = UiFactory.CreatePicture(_passTab.transform, "Dot", UiFactory.Skin("dot"));
            UiFactory.Place(dot, 1f, 1f, 2f, 4f, 18f, 18f);
            _passDot = dot.gameObject;
            UiFactory.SetLayout(UiFactory.CreateEmpty(_strip, "Spacer").gameObject, flexW: 1f);
            _balanceText = UiFactory.CreateCapsule(_strip, "spirit", "0", 150f, 38f);
            _topUpButton = UiFactory.CreateButton(_strip, "充值", OpenTopUpModal, UiFactory.AccentGold, fontSize: 19, width: 104f, height: 42f).gameObject;

            var field = UiFactory.CreateEmpty(body, "Field");
            UiFactory.SetLayout(field.gameObject, flexW: 1f, flexH: 1f);
            _things.ShopRoot.SetParent(field, false);
            UiFactory.Stretch(_things.ShopRoot);

            _shelfRoot = UiFactory.CreateEmpty(field, "SpiritShelf");
            UiFactory.Stretch(_shelfRoot);
            UiFactory.AddHLayout(_shelfRoot.gameObject, 10f, 0, 0).childForceExpandHeight = true;
            var series = UiFactory.CreateScrollView(_shelfRoot, "Series", out _seriesList, spacing: 10f);
            UiFactory.SetLayout(series.gameObject, prefW: 318f, minW: 250f);
            var right = UiFactory.CreateEmpty(_shelfRoot, "Goods");
            UiFactory.SetLayout(right.gameObject, flexW: 1f);
            UiFactory.AddVLayout(right.gameObject, 6f, 0, 0);
            var shelf = UiFactory.CreateScrollView(right, "Shelf", out _shelfContent, spacing: 10f);
            UiFactory.SetLayout(shelf.gameObject, flexW: 1f, flexH: 1f);
            _shelfNote = AddLabel(right, 16, UiFactory.TextSubtle, TextAnchor.MiddleCenter, 24f);

            _passRoot = UiFactory.CreateEmpty(field, "TravelPass");
            UiFactory.Stretch(_passRoot);
            UiFactory.AddVLayout(_passRoot.gameObject, 6f, 0, 0);

            // ---------------- dialogs
            _topUpModal = UiFactory.CreateModal(modalParent, "TopUpModal", "充值灵石", 760f, 520f, out body);
            var tiers = UiFactory.CreateCardGrid(body, "Tiers", out _topUpTiers, 148f, 196f, 10f);
            UiFactory.Stretch(tiers);

            _buyModal = UiFactory.CreateModal(modalParent, "BuyModal", "确认购买", 580f, 330f, out body, out _buyTitle);
            UiFactory.AddVLayout(body.gameObject, 8f, 4, 0);
            var top = UiFactory.CreateRow(body, "Goods", 148f, 16f);
            _buyPicture = UiFactory.CreateEmpty(top, "Picture");
            UiFactory.SetLayout(_buyPicture.gameObject, prefW: 190f, prefH: 140f);
            var words = UiFactory.CreateEmpty(top, "Words");
            UiFactory.SetLayout(words.gameObject, prefH: 140f, flexW: 1f);
            UiFactory.AddVLayout(words.gameObject, 4f, 0, 0, TextAnchor.MiddleLeft);
            _buyName = UiFactory.CreateText(words, string.Empty, 21, align: TextAnchor.LowerLeft, style: FontStyle.Bold);
            UiFactory.SetLayout(_buyName.gameObject, prefH: 58f);
            _buyText = UiFactory.CreateText(words, string.Empty, 17, align: TextAnchor.UpperLeft);
            UiFactory.SetLayout(_buyText.gameObject, prefH: 76f);
            _friendList = UiFactory.CreateScrollView(body, "Friends", out _friendRows, spacing: 5f);
            UiFactory.SetLayout(_friendList.gameObject, flexW: 1f, flexH: 1f);
            _buyHint = AddLabel(body, 15, UiFactory.TextSubtle, TextAnchor.MiddleCenter, 22f);
            var buttons = UiFactory.CreateRow(body, "Buttons", 48f, 18f, TextAnchor.MiddleCenter);
            UiFactory.CreateButton(buttons, "取消", () => _buyModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 150f, height: 48f);
            _buyConfirm = UiFactory.CreateButton(buttons, "确认购买", ConfirmBuy, UiFactory.AccentVermilion, width: 180f, height: 48f);
            _buyConfirmLabel = _buyConfirm.GetComponentInChildren<Text>(true);

            _previewModal = UiFactory.CreateModal(modalParent, "PreviewModal", string.Empty, 740f, 570f, out body, out _previewTitle);
            UiFactory.AddVLayout(body.gameObject, 8f, 0, 0);
            _previewStage = UiFactory.CreateEmpty(body, "Stage");
            UiFactory.SetLayout(_previewStage.gameObject, flexH: 1f);
            _previewText = AddLabel(body, 18, UiFactory.TextInk, TextAnchor.MiddleCenter, 28f);
            _tryOnButton = UiFactory.CreateButton(UiFactory.CreateRow(body, "TryOn", 44f, 0f, TextAnchor.MiddleCenter), "看视频试穿 1 小时", () =>
            {
                _previewModal.gameObject.SetActive(false);
                _ctx.App.RequestAdTryOn(_previewItem);
            }, UiFactory.AccentCeladon, width: 260f, height: 44f);

            SetActiveView(MainTab.Lobby);
        }

        public void SetActiveView(MainTab tab)
        {
            _onShopTab = tab == MainTab.Shop;
            _buyModal.gameObject.SetActive(false);
            _topUpModal.gameObject.SetActive(false);
            _previewModal.gameObject.SetActive(false);
            if (_onShopTab) _ctx.App.RequestCommerceRefresh();
            ShowPage();
        }

        public void RefreshAllVisible()
        {
            if (!_onShopTab) return;
            ShowPage();
            if (_buyModal.gameObject.activeSelf && _buyIsGift) ShowFriends(); // names and who is online come in one by one
        }

        /// <summary>A dot for a tab label while a pass reward waits to be claimed. Nothing else in the shop ever lights one.</summary>
        public static bool HasClaimableReward(ClientStateStore store) =>
            store.CommercePass != null && store.CommercePass.Volumes.Exists(v => v.Claimable > 0);

        private void SelectPage(Page page)
        {
            _page = page;
            if (page != Page.SugarShop) _ctx.App.RequestCommerceRefresh();
            ShowPage();
        }

        private void ShowPage()
        {
            var s = _ctx.Store;
            bool available = s.CommerceCatalog != null && s.CommerceMe != null && s.CommercePass != null;
            Page page = available ? _page : Page.SugarShop;
            _root.gameObject.SetActive(_onShopTab);
            _strip.gameObject.SetActive(available);
            _shelfRoot.gameObject.SetActive(page == Page.Shelf);
            _passRoot.gameObject.SetActive(page == Page.Pass);
            _things.ShopRoot.gameObject.SetActive(page == Page.SugarShop);
            if (!_onShopTab) return;
            _title.text = page == Page.Pass ? "游历手记 · 通行证" : "灵葫商城";
            if (page == Page.SugarShop) _things.RefreshShop();
            if (!available) return;

            UiFactory.SetChip(_sugarTab, page == Page.SugarShop);
            UiFactory.SetChip(_shelfTab, page == Page.Shelf);
            UiFactory.SetChip(_passTab, page == Page.Pass);
            _topUpButton.SetActive(_ctx.App.CanTopUp);
            _passDot.SetActive(HasClaimableReward(s));

            // Every answer is a new object, and the store changes for many other reasons: rebuilding the cards on
            // each of those would swallow a tap whose press and release fall on either side of it.
            if (s.CommerceMe == _shownMe && s.CommercePass == _shownPass) return;
            _shownMe = s.CommerceMe;
            _shownPass = s.CommercePass;
            _balanceText.text = UiFactory.Number(s.CommerceMe.Balance);
            RebuildShelf();
            RebuildPass();
        }

        // ---------------------------------------------------------------- shelf

        private bool Held(ushort itemId) => _ctx.Store.Inventory.Exists(i => i.ItemId == itemId && i.Quantity > 0);

        private void RebuildShelf()
        {
            CommerceMe me = _ctx.Store.CommerceMe;
            _shelfNote.text = $"只卖外观，不影响输赢 · 一次买断，永不过期 · 本周还能送 {me.GiftsLeftThisWeek} 次礼物";
            UiFactory.ClearChildren(_seriesList);
            _seriesList.parent.parent.gameObject.SetActive(_ctx.Store.CommerceCatalog.Series.Count > 0);
            foreach (var series in _ctx.Store.CommerceCatalog.Series) AddSeriesCard(series);

            UiFactory.ClearChildren(_shelfContent);
            var cards = UiFactory.CreateEmpty(_shelfContent, "Cards");
            cards.gameObject.AddComponent<GridLayoutGroup>().spacing = new Vector2(10f, 10f);
            var fit = cards.gameObject.AddComponent<GridFit>();
            fit.MinCellWidth = 184f;
            fit.CellHeight = 252f;
            fit.Fit();
            foreach (var sku in _ctx.Store.CommerceCatalog.Items) AddGoodsCard(cards, sku.Sku, sku.ItemId, sku.Price);

            if (me.GiftsReceived.Count == 0) return;
            var heading = AddLabel(_shelfContent, 20, UiFactory.AccentCeladon, TextAnchor.MiddleLeft, 30f);
            heading.text = "收到的礼物";
            heading.fontStyle = FontStyle.Bold;
            foreach (var gift in me.GiftsReceived)
            {
                var row = UiFactory.CreateSkinned(_shelfContent, "Gift_" + gift.Id, "row", UiFactory.BgSlateLight, blocksClicks: true);
                UiFactory.SetLayout(row.gameObject, prefH: 56f);
                UiFactory.AddHLayout(row.gameObject, 12f, 16, 5);
                ushort itemId = gift.ItemId;
                UiFactory.MakeClickable(row, () => OpenPreview(itemId));
                var place = UiFactory.CreateEmpty(row, "Picture");
                UiFactory.SetLayout(place.gameObject, prefW: 60f, prefH: 44f);
                UiFactory.CreateItemPicture(place, Look(itemId), 44f);
                UiFactory.SetLayout(UiFactory.CreateLabel(row, $"{gift.FromName} 送的「{_ctx.Catalogs.GetItemName(itemId)}」", 17).gameObject, prefH: 30f, flexW: 1f);
                string day = DateTimeOffset.FromUnixTimeSeconds(gift.SentAtUnix).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                UiFactory.SetLayout(UiFactory.CreateLabel(row, day, 15, UiFactory.TextSubtle, TextAnchor.MiddleRight, FontStyle.Normal).gameObject, prefW: 104f, prefH: 30f);
            }
        }

        private void AddGoodsCard(Transform cards, string sku, ushort itemId, long price)
        {
            CommerceMe me = _ctx.Store.CommerceMe;
            string name = _ctx.Catalogs.GetItemName(itemId), goods = $"{name} · {_things.KindLabel(itemId)}";
            bool held = Held(itemId), delivering = !held && me.Items.Exists(i => i.ItemId == itemId);

            var card = UiFactory.CreateSkinned(cards, "Sku_" + sku, "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.MakeClickable(card, () => OpenPreview(itemId));
            UiFactory.AddVLayout(card.gameObject, 4f, 10, 10);
            UiFactory.SetLayout(AddShowcase(card, itemId).gameObject, flexH: 1f);
            UiFactory.SetLayout(UiFactory.CreateLabel(card, name, 20, align: TextAnchor.MiddleCenter).gameObject, prefH: 28f);
            var line = UiFactory.CreateRow(card, "Price", 26f, 4f);
            UiFactory.SetLayout(UiFactory.CreateLabel(line, _things.KindLabel(itemId), 15, UiFactory.TextSubtle, style: FontStyle.Normal).gameObject, prefH: 24f, flexW: 1f);
            UiFactory.CreateIcon(line, "spirit", 24f);
            UiFactory.SetLayout(UiFactory.CreateLabel(line, price.ToString(), 19, UiFactory.AccentCeladon).gameObject, prefW: 42f, prefH: 26f);
            if (TryingOn(itemId)) UiFactory.CreateCornerTag(card, "试穿中", UiFactory.TagGreen).transform.parent.GetComponent<LayoutElement>().ignoreLayout = true;

            var foot = UiFactory.CreateRow(card, "Buttons", 38f, 8f, TextAnchor.MiddleCenter);
            var gift = AddHalf(foot, "赠送", UiFactory.AccentMuted, () => OpenBuyModal(sku, itemId, goods, price, gift: true));
            gift.interactable = me.GiftsLeftThisWeek > 0;
            var buy = AddHalf(foot, held ? "已拥有" : delivering ? "发放中" : "购买", held || delivering ? UiFactory.AccentMuted : UiFactory.AccentCeladon, () => OpenBuyModal(sku, itemId, goods, price, gift: false));
            buy.interactable = !held && !delivering;
        }

        private static Button AddHalf(Transform row, string label, Color look, Action onClick)
        {
            var btn = UiFactory.CreateButton(row, label, onClick, look, fontSize: 17, height: 38f);
            UiFactory.SetLayout(btn.gameObject, prefW: 0f, flexW: 1f);
            return btn;
        }

        private void AddSeriesCard(CommerceSeries series)
        {
            var s = _ctx.Store;
            List<ushort> missing = s.CommerceCatalog.MissingOf(series,
                itemId => Held(itemId) || s.CommerceMe.Items.Exists(i => i.ItemId == itemId), out long shelfPrice, out long price);
            bool none = missing.Count == series.ItemIds.Count;

            var card = UiFactory.CreateSkinned(_seriesList, "Series_" + series.Sku, "card", UiFactory.BgSlateLight, blocksClicks: true);
            UiFactory.SetLayout(card.gameObject, prefH: 446f);
            UiFactory.AddVLayout(card.gameObject, 5f, 11, 12);

            // The room theme of the series is the scene, everything else of it hangs in the sky above.
            ushort scene = series.ItemIds.Find(id => _ctx.Catalogs.GetEquipmentSlot(id) == "background");
            var show = AddShowcase(card, scene);
            UiFactory.SetLayout(show.gameObject, flexH: 1f);
            if (scene != 0) UiFactory.MakeClickable(AddHitArea(show), () => OpenPreview(scene));
            var others = series.ItemIds.FindAll(id => id != scene);
            for (int i = 0; i < others.Count; i++)
            {
                ushort itemId = others[i];
                var look = UiFactory.CreatePicture(show, "Look", Look(itemId));
                look.rectTransform.anchorMin = new Vector2((i + 0.04f) / others.Count, 0.42f);
                look.rectTransform.anchorMax = new Vector2((i + 0.96f) / others.Count, 0.95f);
                look.rectTransform.offsetMin = look.rectTransform.offsetMax = Vector2.zero;
                UiFactory.MakeClickable(look.rectTransform, () => OpenPreview(itemId));
            }

            UiFactory.SetLayout(UiFactory.CreateLabel(card, $"{series.Name} · {series.ItemIds.Count} 件", 25, align: TextAnchor.MiddleCenter).gameObject, prefH: 34f);
            string line = missing.Count == 0 ? "已集齐" : $"{(none ? "一起买" : $"还差 {missing.Count} 件")} {price} 灵石（单买 {shelfPrice}）";
            UiFactory.SetLayout(UiFactory.CreateLabel(card, line, 17, UiFactory.TextSubtle, TextAnchor.MiddleCenter).gameObject, prefH: 26f);
            if (missing.Count == 0) return;
            string goods = $"{series.Name} · {string.Join("、", missing.Select(itemId => _ctx.Catalogs.GetItemName(itemId)))}";
            var buy = UiFactory.CreateCta(card, none ? "买全套" : "补齐", () => OpenBuyModal(series.Sku, missing[0], goods, price, gift: false), 29);
            UiFactory.SetLayout(buy.gameObject, prefH: 68f);
        }

        private static RectTransform AddHitArea(Transform place)
        {
            var area = UiFactory.CreatePanel(place, "HitArea", Color.clear);
            UiFactory.Stretch(area);
            return area;
        }

        private Sprite Look(ushort itemId) => _ctx.Art.GetItemLookSprite(_ctx.Catalogs.GetEquipmentSlot(itemId), itemId);

        private bool TryingOn(ushort itemId) => _ctx.Store.CommerceMe.TryOns.Exists(t => t.ItemId == itemId && t.ExpiresAtUnix > DateTimeOffset.UtcNow.ToUnixTimeSeconds());

        /// <summary>A thing on show: a room theme fills the frame, everything else floats in front of the spring sky. 0 is the sky alone.</summary>
        private RectTransform AddShowcase(Transform parent, ushort itemId)
        {
            bool scene = itemId != 0 && _ctx.Catalogs.GetEquipmentSlot(itemId) == "background";
            var picture = UiFactory.CreateFramedPicture(parent, "Showcase", scene ? Look(itemId) : _ctx.Art.GetLobbyBgSprite());
            if (!scene) picture.FocusY = 0.86f;
            var place = (RectTransform)picture.transform.parent;
            if (itemId != 0 && !scene) UiFactory.Stretch(UiFactory.CreatePicture(place, "Look", Look(itemId)).rectTransform, 16f, 10f, 16f, 10f);
            return place;
        }

        // ---------------------------------------------------------------- pass

        private void RebuildPass()
        {
            UiFactory.ClearChildren(_passRoot);
            var volumes = _ctx.Store.CommerceCatalog.PassVolumes.FindAll(v => _ctx.Store.CommercePass.Volumes.Exists(p => p.Volume == v.Volume)); // a server may not have a new volume yet
            if (volumes.Count == 0) return;
            _volume = Mathf.Clamp(_volume, 0, volumes.Count - 1);
            var volume = volumes[_volume];
            var state = _ctx.Store.CommercePass.Volumes.Find(v => v.Volume == volume.Volume);

            var head = UiFactory.CreateRow(_passRoot, "Head", 42f);
            for (int i = 0; i < volumes.Count; i++)
            {
                int index = i;
                UiFactory.SetChip(UiFactory.CreateChip(head, $"第 {volumes[i].Volume} 卷", () => { _volume = index; RebuildPass(); }, 112f, 40f), i == _volume);
            }
            var bar = UiFactory.CreateBar(head, "Progress", UiFactory.TagGreen, 28f);
            UiFactory.SetBar(bar, state.Progress / PointsPerVolume);
            UiFactory.SetLayout(UiFactory.CreateLabel(head, $"{state.Progress} / {PointsPerVolume:0} 分", 17, UiFactory.TextSubtle, TextAnchor.MiddleRight).gameObject, prefW: 104f, prefH: 32f);
            UiFactory.SetLayout(UiFactory.CreateLabel(head, $"{state.TiersReached} 级", 27, UiFactory.AccentCeladon, TextAnchor.MiddleRight).gameObject, prefW: 74f, prefH: 40f);

            AddRewards("免费", UiFactory.TagGreen, volume.Free, state.TiersReached, true, state.ClaimedFree);
            var steps = UiFactory.CreateRow(_passRoot, "Steps", 34f, 7f);
            var line = UiFactory.CreatePanel(steps, "Line", UiFactory.BorderGold);
            line.gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            line.anchorMin = new Vector2(0f, 0.5f);
            line.anchorMax = new Vector2(1f, 0.5f);
            line.offsetMin = new Vector2(104f, -1.5f);
            line.offsetMax = new Vector2(-28f, 1.5f);
            UiFactory.SetLayout(UiFactory.CreateEmpty(steps, "Track").gameObject, prefW: 70f);
            for (int tier = 1; tier <= volume.Free.Count; tier++)
            {
                bool reached = tier <= state.TiersReached;
                var cell = UiFactory.CreateEmpty(steps, "Step");
                UiFactory.SetLayout(cell.gameObject, prefW: 0f, prefH: 34f, flexW: 1f);
                var disc = UiFactory.CreatePicture(cell, "Disc", UiFactory.Skin(reached ? "tier_on" : "tier_off"));
                UiFactory.Place(disc, 0.5f, 0.5f, 0f, 0f, 36f, 36f);
                UiFactory.Stretch(UiFactory.CreateLabel(disc.transform, tier.ToString(), 18, reached ? UiFactory.TextOnDark : UiFactory.TextInk, TextAnchor.MiddleCenter).rectTransform, 5f, 5f, 5f, 5f);
            }
            AddRewards("典藏", UiFactory.TagOrange, volume.Premium, state.TiersReached, state.Premium, state.ClaimedPremium);

            var foot = UiFactory.CreateRow(_passRoot, "Foot", 62f, 12f);
            UiFactory.SetLayout(UiFactory.CreateLabel(foot, "胜 3 分，平负 2 分，每 12 分升一级 · 永不过期", 17, UiFactory.TextSubtle, style: FontStyle.Normal).gameObject, prefH: 30f, flexW: 1f);
            if (state.Premium)
                UiFactory.CreateTag(foot, "典藏已解锁", UiFactory.TagOrange, 18, 150f, 36f);
            else
                UiFactory.CreateButton(foot, $"解锁典藏 · {volume.Price} 灵石",
                    () => OpenBuyModal(volume.Sku, 0, $"通行证第 {volume.Volume} 卷 · 典藏奖励", volume.Price, gift: false), UiFactory.AccentGold, fontSize: 19, width: 250f, height: 50f);
            if (state.Claimable == 0) return;
            var claim = UiFactory.CreateCta(foot, $"领取 {state.Claimable} 件", () => _ctx.App.RequestPassClaim(volume.Volume), 25);
            UiFactory.SetLayout(claim.gameObject, prefW: 236f, prefH: 62f);
        }

        private void AddRewards(string track, Color color, List<ushort> items, int reached, bool unlocked, List<int> claimed)
        {
            var row = UiFactory.CreateEmpty(_passRoot, track);
            UiFactory.SetLayout(row.gameObject, flexH: 1f);
            UiFactory.AddHLayout(row.gameObject, 7f, 0, 0).childForceExpandHeight = true;
            var head = UiFactory.CreateEmpty(row, "Track");
            UiFactory.SetLayout(head.gameObject, prefW: 70f);
            UiFactory.Place(UiFactory.CreateTag(head, track, color, 18).transform.parent, 0.5f, 0.5f, 0f, 0f, 70f, 36f);
            for (int tier = 1; tier <= items.Count; tier++)
            {
                ushort itemId = items[tier - 1];
                bool taken = claimed.Contains(tier), open = itemId != 0 && tier <= reached && unlocked && !taken;
                var cell = UiFactory.CreateSkinned(row, "Tier_" + tier, open ? "card_on" : "card", UiFactory.BgSlateLight, blocksClicks: true);
                UiFactory.SetLayout(cell.gameObject, prefW: 0f, flexW: 1f);
                if (itemId == 0)
                {
                    cell.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.45f); // this tier brings nothing on this track
                    continue;
                }
                UiFactory.MakeClickable(cell, () => OpenPreview(itemId));
                var place = UiFactory.CreateEmpty(cell, "Picture");
                UiFactory.Stretch(place, 9f, 34f, 9f, 11f);
                UiFactory.CreateItemPicture(place, Look(itemId), 62f);
                var name = UiFactory.CreateLabel(cell, _ctx.Catalogs.GetItemName(itemId), 15, align: TextAnchor.MiddleCenter);
                UiFactory.FootLine(name, 11f, 20f, 4f);
                Sprite mark = taken ? UiFactory.Skin("disc_check") : unlocked ? null : UiFactory.Icon("lock");
                if (mark != null) UiFactory.Place(UiFactory.CreatePicture(cell, "Mark", mark), 1f, 1f, -3f, -3f, 28f, 28f);
            }
        }

        // ---------------------------------------------------------------- dialogs

        private void OpenPreview(ushort itemId)
        {
            _previewItem = itemId;
            string slot = _ctx.Catalogs.GetEquipmentSlot(itemId);
            _previewTitle.text = _ctx.Catalogs.GetItemName(itemId);
            UiFactory.ClearChildren(_previewStage);
            if (slot == "background") UiFactory.Place(AddShowcase(_previewStage, itemId), 0.5f, 0.5f, 0f, 0f, 576f, 384f); // all of it, not a part
            else
            {
                var show = AddShowcase(_previewStage, 0);
                UiFactory.Stretch(show);
                bool flame = slot == "bubble" && _ctx.Art.HasOwnFlame(itemId); // the matching explosion, which nobody would know of otherwise
                AddLook(show, Look(itemId), 0f, flame ? 0.5f : 1f);
                if (flame) AddLook(show, _ctx.Art.GetAnimatedFlameSprite(itemId, 3), 0.5f, 1f);
            }
            _previewText.text = $"{_things.KindLabel(itemId)} · {_things.UseNote(itemId)} · 到背包里装备后生效";
            // A room theme or a name card is a still picture, and all of it is seen here: only what moves in battle is worth trying on.
            _tryOnButton.transform.parent.gameObject.SetActive(slot != "background" && slot != "namecard" && _ctx.App.CanShowRewardedAd && !Held(itemId) && !TryingOn(itemId)
                && _ctx.Store.CommerceCatalog.Items.Exists(i => i.ItemId == itemId));
            _previewModal.gameObject.SetActive(true);
        }

        private static void AddLook(Transform show, Sprite sprite, float from, float to)
        {
            var look = UiFactory.CreatePicture(show, "Look", sprite).rectTransform;
            look.anchorMin = new Vector2(from, 0f);
            look.anchorMax = new Vector2(to, 1f);
            look.offsetMin = new Vector2(24f, 24f);
            look.offsetMax = new Vector2(-24f, -24f);
        }

        private void OpenBuyModal(string sku, ushort itemId, string goods, long price, bool gift)
        {
            CommerceMe me = _ctx.Store.CommerceMe;
            _buySku = sku;
            _buyPrice = price;
            _buyIsGift = gift;
            _buyIsShort = me.Balance < price;

            _buyTitle.text = gift ? "送给朋友" : "确认购买";
            UiFactory.ClearChildren(_buyPicture);
            UiFactory.Stretch(AddShowcase(_buyPicture, itemId));
            if (itemId == 0) AddLook(_buyPicture, UiFactory.Icon("pass"), 0f, 1f);
            _buyName.text = goods;
            string after = _buyIsShort ? $"还差 {UiFactory.Number(price - me.Balance)}" : $"买后剩 {UiFactory.Number(me.Balance - price)}";
            _buyText.text = $"价格 {UiFactory.Number(price)} 灵石\n余额 {UiFactory.Number(me.Balance)}，{after}\n一次买断，永不过期";
            _friendList.gameObject.SetActive(gift);
            _buyHint.text = $"本周还能送 {me.GiftsLeftThisWeek} 次，送出后不能撤回";
            _buyHint.gameObject.SetActive(gift);
            _buyConfirm.interactable = _buyIsShort ? _ctx.App.CanTopUp : !gift;
            _recipient = 0;
            _shownFriends = null;
            if (gift) ShowFriends();
            _buyConfirmLabel.text = !_buyIsShort ? (gift ? "确认赠送" : "确认购买") : _ctx.App.CanTopUp ? "去充值" : "灵石不足";
            var window = (RectTransform)_buyTitle.transform.parent.parent;
            window.sizeDelta = new Vector2(window.sizeDelta.x, gift ? 560f : 306f);
            _buyModal.gameObject.SetActive(true);
        }

        // The friends a gift can go to, those online first. Tapping one picks them.
        private void ShowFriends()
        {
            var details = _ctx.Store.FriendDetails;
            var friends = _ctx.Store.FriendUins.Select(uin => (uin, info: details.TryGetValue(uin, out var info) ? info : null))
                .OrderBy(f => f.info != null && f.info.Online ? 0 : 1).ToList();
            string shown = _recipient + "\n" + string.Join("\n", friends.Select(f => $"{f.uin} {f.info?.Nickname} {f.info?.Online}"));
            if (shown == _shownFriends) return; // rebuilding rows that are the same could swallow a tap
            _shownFriends = shown;
            UiFactory.ClearChildren(_friendRows);
            if (friends.Count == 0) UiFactory.CreateEmptyNote(_friendRows, "还没有好友。先到「社交」里加好友，再来送礼物");
            foreach (var (uin, info) in friends)
            {
                bool picked = uin == _recipient, online = info != null && info.Online;
                var row = UiFactory.CreateSkinned(_friendRows, "Friend_" + uin, picked ? "row_on" : "row", UiFactory.BgSlateLight, blocksClicks: true);
                UiFactory.SetLayout(row.gameObject, prefH: 46f);
                UiFactory.AddHLayout(row.gameObject, 10f, 18, 5);
                UiFactory.MakeClickable(row, () =>
                {
                    _recipient = uin;
                    if (!_buyIsShort) _buyConfirm.interactable = true;
                    ShowFriends();
                });
                UiFactory.SetLayout(UiFactory.CreateLabel(row, info == null ? "道友" : info.Nickname, 18, picked ? UiFactory.GoldOnDark : UiFactory.TextInk).gameObject, prefH: 30f, flexW: 1f);
                // The number tells two friends of the same name apart: a gift cannot be taken back.
                UiFactory.SetLayout(UiFactory.CreateLabel(row, $"账号 {uin}", 15, picked ? UiFactory.TextOnDark : UiFactory.TextSubtle, TextAnchor.MiddleRight, FontStyle.Normal).gameObject, prefW: 130f, prefH: 30f);
                UiFactory.SetLayout(UiFactory.CreateLabel(row, online ? "在线" : "离线", 16, picked ? UiFactory.TextOnDark : online ? UiFactory.AccentCeladon : UiFactory.TextSubtle, TextAnchor.MiddleRight).gameObject, prefW: 44f, prefH: 30f);
            }
        }

        private void ConfirmBuy()
        {
            if (_buyIsShort)
            {
                _buyModal.gameObject.SetActive(false);
                OpenTopUpModal();
                return;
            }
            if (_buyIsGift && _recipient == 0) return; // without a recipient the service would take it as bought for oneself
            _buyModal.gameObject.SetActive(false); // closed before anything is sent, so a double tap cannot buy twice
            _ctx.App.RequestCommercePurchase(_buySku, _buyPrice, _recipient);
        }

        private void OpenTopUpModal()
        {
            UiFactory.ClearChildren(_topUpTiers);
            foreach (var tier in _ctx.Store.CommerceCatalog.TopUps)
            {
                Action pay = () =>
                {
                    _topUpModal.gameObject.SetActive(false);
                    _ctx.App.RequestTopUp(tier.ProductId);
                };
                string yuan = (tier.AmountCents / 100m).ToString("0.##", CultureInfo.InvariantCulture);
                var card = UiFactory.CreateItemCard(_topUpTiers, UiFactory.Icon("spirit"), $"{UiFactory.Number(tier.Spirit)} 灵石", string.Empty, pay, foot: 30f);
                AddHalf(UiFactory.CreateFoot(card, 40f), $"¥{yuan}", UiFactory.AccentGold, pay);
            }
            _topUpModal.gameObject.SetActive(true);
        }

        private static Text AddLabel(Transform parent, int size, Color color, TextAnchor align, float height)
        {
            var text = UiFactory.CreateLabel(parent, string.Empty, size, color, align, FontStyle.Normal);
            UiFactory.SetLayout(text.gameObject, prefH: height);
            return text;
        }
    }
}
