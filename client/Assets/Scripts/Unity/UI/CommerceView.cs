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
    /// The 灵石 side of the 商城 tab: wallet and top-up, the cosmetic shelf with gifts and try-ons, and the travel
    /// pass (docs/COMMERCE_SERVICE.md §8.3). A row of sub-tabs above the sugar-coin shop switches between them.
    /// While no commerce service has answered, the row is hidden and the tab is the sugar-coin shop alone.
    /// </summary>
    public sealed class CommerceView
    {
        private enum Page { SugarShop, Shelf, Pass }

        private const float StripHeight = 46f;
        private const float PageTop = StripHeight + 6f;
        private const float PointsPerVolume = 120f; // services/commerce/internal/pass: 10 tiers of 12 points

        private readonly UiContext _ctx;
        private readonly InventoryShopCraftView _sugarShop;

        private readonly RectTransform _strip;
        private readonly Button _sugarTab;
        private readonly Button _shelfTab;
        private readonly Button _passTab;
        private readonly Text _passTabLabel;
        private readonly Text _balanceText;
        private readonly GameObject _topUpButton;

        private readonly RectTransform _shelfRoot;
        private readonly RectTransform _shelfContent;
        private readonly Text _shelfNote;
        private readonly RectTransform _passRoot;
        private readonly RectTransform _passContent;

        private readonly RectTransform _topUpModal;
        private readonly RectTransform _topUpCard;
        private readonly RectTransform _topUpTiers;

        private readonly RectTransform _buyModal;
        private readonly RectTransform _buyCard;
        private readonly Text _buyTitle;
        private readonly Text _buyText;
        private readonly RectTransform _friendList;
        private readonly RectTransform _friendRows;
        private readonly Text _buyHint;
        private readonly Button _buyConfirm;
        private readonly Text _buyConfirmLabel;
        private string _buySku;
        private long _buyPrice;
        private bool _buyIsGift;
        private bool _buyIsShort;
        private uint _recipient; // the friend a gift goes to, 0 until one is picked
        private string _shownFriends;

        private readonly RectTransform _previewModal;
        private readonly Text _previewTitle;
        private readonly Image _previewArt;
        private readonly Image _previewFlame; // the matching explosion of a bubble skin
        private readonly Text _previewText;

        private bool _onShopTab;
        private Page _page = Page.SugarShop;
        private CommerceMe _shownMe;
        private CommercePass _shownPass;

        public CommerceView(Transform contentArea, Transform modalParent, UiContext ctx, InventoryShopCraftView sugarShop)
        {
            _ctx = ctx;
            _sugarShop = sugarShop;

            _strip = UiFactory.CreatePanel(contentArea, "CommerceStrip", UiFactory.BgSlateCard, UiFactory.BorderSubtle);
            _strip.anchorMin = new Vector2(0f, 1f);
            _strip.anchorMax = new Vector2(1f, 1f);
            _strip.pivot = new Vector2(0.5f, 1f);
            _strip.sizeDelta = new Vector2(0f, StripHeight);
            UiFactory.AddHLayout(_strip.gameObject, 6f, 12, 4);
            _sugarTab = UiFactory.CreateTabButton(_strip, "糖币商城", null, () => SelectPage(Page.SugarShop), 118f);
            _shelfTab = UiFactory.CreateTabButton(_strip, "灵石商城", null, () => SelectPage(Page.Shelf), 118f);
            _passTab = UiFactory.CreateTabButton(_strip, "通行证", null, () => SelectPage(Page.Pass), 118f);
            foreach (var tab in new[] { _sugarTab, _shelfTab, _passTab }) UiFactory.SetLayout(tab.gameObject, flexW: 0f);
            _passTabLabel = _passTab.GetComponentInChildren<Text>(true);
            UiFactory.SetLayout(UiFactory.CreateEmpty(_strip, "Spacer").gameObject, flexW: 1f);
            Sprite spiritIcon = _ctx.Art?.GetUiIconSprite("ui/icons/spirit_stone");
            if (spiritIcon != null)
            {
                var sGo = new GameObject("SpiritStoneIcon", typeof(RectTransform), typeof(Image));
                sGo.transform.SetParent(_strip, false);
                var sImg = sGo.GetComponent<Image>();
                sImg.sprite = spiritIcon;
                sImg.preserveAspect = true;
                sImg.raycastTarget = false;
                UiFactory.SetLayout(sGo, prefW: 22f, prefH: 22f);
            }
            _balanceText = UiFactory.CreateText(_strip, "", 14, UiFactory.AccentGold, TextAnchor.MiddleLeft, FontStyle.Bold);
            UiFactory.SetLayout(_balanceText.gameObject, prefW: 136f, prefH: 34f);
            _topUpButton = UiFactory.CreateButton(_strip, "充值", OpenTopUpModal, fontSize: 13, width: 72f).gameObject;

            _shelfRoot = CreatePage(contentArea, "SpiritShelf", "灵石商城 · 只卖外观，不影响输赢", out _shelfNote, out _shelfContent);
            _passRoot = CreatePage(contentArea, "TravelPass", "通行证 · 游历手记（永不过期）", out Text passNote, out _passContent);
            passNote.text = "胜 3 分，平负 2 分，每 12 分升一级";

            _topUpModal = CreateModal(modalParent, "TopUpModal", "充值灵石", out _topUpCard, out _);
            _topUpTiers = UiFactory.CreateEmpty(_topUpCard, "Tiers");
            UiFactory.AddVLayout(_topUpTiers.gameObject, 6f, 0, 0);
            UiFactory.SetLayout(_topUpTiers.gameObject, flexH: 1f);
            UiFactory.CreateButton(_topUpCard, "取消", () => _topUpModal.gameObject.SetActive(false), UiFactory.AccentMuted);

            _buyModal = CreateModal(modalParent, "BuyModal", "", out _buyCard, out _buyTitle);
            _buyText = UiFactory.CreateText(_buyCard, "", 14, UiFactory.TextLight, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_buyText.gameObject, prefH: 62f, flexH: 1f);
            _friendList = UiFactory.CreateScrollView(_buyCard, "Friends", out _friendRows, spacing: 4f);
            UiFactory.SetLayout(_friendList.gameObject, prefH: 188f);
            _buyHint = UiFactory.CreateText(_buyCard, "", 12, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_buyHint.gameObject, prefH: 18f);
            var buyButtons = UiFactory.CreateEmpty(_buyCard, "Buttons");
            UiFactory.AddHLayout(buyButtons.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(buyButtons.gameObject, prefH: 36f);
            UiFactory.CreateButton(buyButtons, "取消", () => _buyModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 110f);
            _buyConfirm = UiFactory.CreateButton(buyButtons, "确认", ConfirmBuy, UiFactory.AccentVermilion, width: 140f);
            _buyConfirmLabel = _buyConfirm.GetComponentInChildren<Text>(true);

            _previewModal = CreateModal(modalParent, "PreviewModal", "", out RectTransform previewCard, out _previewTitle);
            previewCard.sizeDelta = new Vector2(720f, 580f);
            var pictures = UiFactory.CreateEmpty(previewCard, "Pictures");
            UiFactory.AddHLayout(pictures.gameObject, 12f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(pictures.gameObject, flexH: 1f);
            _previewArt = AddPicture(pictures, null, 0f, () => _previewModal.gameObject.SetActive(false));
            _previewFlame = AddPicture(pictures, null, 0f, () => _previewModal.gameObject.SetActive(false));
            foreach (var picture in new[] { _previewArt, _previewFlame }) UiFactory.SetLayout(picture.gameObject, flexW: 1f, flexH: 1f);
            _previewText = UiFactory.CreateText(previewCard, "", 14, UiFactory.TextLight, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_previewText.gameObject, prefH: 24f);
            UiFactory.CreateButton(previewCard, "关闭", () => _previewModal.gameObject.SetActive(false), UiFactory.AccentMuted);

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
        public static string PassDot(ClientStateStore store) =>
            store.CommercePass != null && store.CommercePass.Volumes.Exists(v => v.Claimable > 0) ? "<color=#C2402B>●</color>" : string.Empty;

        private void SelectPage(Page page)
        {
            _page = page;
            if (page == Page.SugarShop) _sugarShop.RefreshShop();
            else _ctx.App.RequestCommerceRefresh();
            ShowPage();
        }

        private void ShowPage()
        {
            var s = _ctx.Store;
            bool available = s.CommerceCatalog != null && s.CommerceMe != null && s.CommercePass != null;
            Page page = available ? _page : Page.SugarShop;
            _strip.gameObject.SetActive(_onShopTab && available);
            _shelfRoot.gameObject.SetActive(_onShopTab && page == Page.Shelf);
            _passRoot.gameObject.SetActive(_onShopTab && page == Page.Pass);
            _sugarShop.ShopRoot.gameObject.SetActive(_onShopTab && page == Page.SugarShop);
            UiFactory.Stretch(_sugarShop.ShopRoot, top: available ? PageTop : 0f);
            if (!_onShopTab || !available) return;

            UiFactory.ApplyTabVisual(_sugarTab, page == Page.SugarShop);
            UiFactory.ApplyTabVisual(_shelfTab, page == Page.Shelf);
            UiFactory.ApplyTabVisual(_passTab, page == Page.Pass);
            _topUpButton.SetActive(_ctx.App.CanTopUp);

            // Every answer is a new object, and the store changes for many other reasons: rebuilding the rows on
            // each of those would swallow a tap whose press and release fall on either side of it.
            if (s.CommerceMe == _shownMe && s.CommercePass == _shownPass) return;
            _shownMe = s.CommerceMe;
            _shownPass = s.CommercePass;
            _balanceText.text = $"灵石 {s.CommerceMe.Balance}";
            _passTabLabel.text = "通行证" + PassDot(s);
            RebuildShelf();
            RebuildPass();
        }

        // --- Shelf ---

        private void RebuildShelf()
        {
            CommerceMe me = _ctx.Store.CommerceMe;
            _shelfNote.text = $"点图片看大图 · 本周还能送 {me.GiftsLeftThisWeek} 次礼物";
            UiFactory.ClearChildren(_shelfContent);
            var cards = UiFactory.CreateEmpty(_shelfContent, "Cards").gameObject.AddComponent<GridLayoutGroup>();
            cards.cellSize = new Vector2(284f, 300f);
            cards.spacing = new Vector2(12f, 12f);
            cards.childAlignment = TextAnchor.UpperCenter;
            foreach (var series in _ctx.Store.CommerceCatalog.Series) AddSeriesCard(cards.transform, series);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var sku in _ctx.Store.CommerceCatalog.Items)
            {
                ushort itemId = sku.ItemId;
                string name = _ctx.Catalogs.GetItemName(itemId);
                string goods = $"{name} · {KindLabel(itemId)}";
                bool held = _ctx.Store.Inventory.Exists(i => i.ItemId == itemId && i.Quantity > 0);
                bool delivering = !held && me.Items.Exists(i => i.ItemId == itemId);

                var card = UiFactory.CreateSpringSeatCard(cards.transform, "Sku_" + sku.Sku);
                UiFactory.AddVLayout(card.gameObject, 3f, 16, 14);
                UiFactory.SetLayout(AddPicture(card, ItemArt(itemId), 0f, () => OpenPreview(itemId)).gameObject, flexH: 1f);
                AddText(card, name, 16, UiFactory.AccentGold, TextAnchor.MiddleCenter);
                AddText(card, $"{KindLabel(itemId)}    {sku.Price} 灵石", 14, UiFactory.TextLight, TextAnchor.MiddleCenter);

                // A room theme or a name card is a still picture, and the preview shows all of it: only what moves in battle is worth trying on.
                bool inBattle = !IsRoomItem(itemId);
                if (inBattle && !held && !delivering)
                {
                    if (me.TryOns.Exists(t => t.ItemId == itemId && t.ExpiresAtUnix > now))
                        AddText(card, "试穿中", 13, UiFactory.AccentCeladon, TextAnchor.MiddleCenter);
                    else if (_ctx.App.CanShowRewardedAd)
                        UiFactory.CreateButton(card, "看视频试穿 1 小时", () => _ctx.App.RequestAdTryOn(itemId), UiFactory.AccentMuted, fontSize: 12, height: 30f);
                }

                var row = UiFactory.CreateEmpty(card, "Buttons");
                UiFactory.AddHLayout(row.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
                UiFactory.SetLayout(row.gameObject, prefH: 34f);
                bool canGift = me.GiftsLeftThisWeek > 0;
                var gift = UiFactory.CreateButton(row, "赠送", () => OpenBuyModal(sku.Sku, goods, sku.Price, gift: true),
                    canGift ? UiFactory.AccentCeladon : UiFactory.AccentMuted, fontSize: 13, width: 108f);
                gift.interactable = canGift;

                if (held || delivering)
                    AddText(row, held ? "已拥有" : "发放中", 13, UiFactory.TextSubtle, TextAnchor.MiddleCenter, 108f);
                else
                    UiFactory.CreateButton(row, "购买", () => OpenBuyModal(sku.Sku, goods, sku.Price, gift: false), UiFactory.AccentVermilion, fontSize: 13, width: 108f);
            }

            if (me.GiftsReceived.Count > 0) AddText(_shelfContent, "收到的礼物", 15, UiFactory.AccentGold, TextAnchor.MiddleLeft);
            foreach (var gift in me.GiftsReceived)
            {
                var row = UiFactory.CreatePanel(_shelfContent, "Gift_" + gift.Id, UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 38f);
                UiFactory.AddHLayout(row.gameObject, 8f, 12, 4);
                UiFactory.SetLayout(AddPicture(row, ItemArt(gift.ItemId), 28f, () => OpenPreview(gift.ItemId)).gameObject, prefW: 40f);
                AddText(row, $"{gift.FromName} 送的「{_ctx.Catalogs.GetItemName(gift.ItemId)}」", 13, UiFactory.TextLight, TextAnchor.MiddleLeft);
                string day = DateTimeOffset.FromUnixTimeSeconds(gift.SentAtUnix).ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                AddText(row, day, 12, UiFactory.TextSubtle, TextAnchor.MiddleRight, 90f);
            }
        }

        private void AddSeriesCard(Transform cards, CommerceSeries series)
        {
            var s = _ctx.Store;
            List<ushort> missing = s.CommerceCatalog.MissingOf(series,
                itemId => s.Inventory.Exists(i => i.ItemId == itemId && i.Quantity > 0) || s.CommerceMe.Items.Exists(i => i.ItemId == itemId),
                out long shelfPrice, out long price);
            bool none = missing.Count == series.ItemIds.Count;

            var card = UiFactory.CreateSpringSeatCard(cards, "Series_" + series.Sku);
            UiFactory.AddVLayout(card.gameObject, 3f, 16, 14);
            var pictures = UiFactory.CreateEmpty(card, "Pictures");
            UiFactory.AddHLayout(pictures.gameObject, 6f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(pictures.gameObject, flexH: 1f);
            foreach (ushort itemId in series.ItemIds)
                UiFactory.SetLayout(AddPicture(pictures, ItemArt(itemId), 0f, () => OpenPreview(itemId)).gameObject, flexW: 1f, flexH: 1f);
            AddText(card, $"{series.Name} · {series.ItemIds.Count} 件", 16, UiFactory.AccentGold, TextAnchor.MiddleCenter);
            if (missing.Count == 0)
            {
                AddText(card, "已集齐", 14, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
                return;
            }
            AddText(card, $"{(none ? "一起买" : $"还差 {missing.Count} 件")}  {price} 灵石（单买 {shelfPrice}）", 14, UiFactory.TextLight, TextAnchor.MiddleCenter);
            var row = UiFactory.CreateEmpty(card, "Buttons");
            UiFactory.AddHLayout(row.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(row.gameObject, prefH: 34f);
            string goods = $"{series.Name} · {string.Join("、", missing.Select(itemId => _ctx.Catalogs.GetItemName(itemId)))}";
            UiFactory.CreateButton(row, none ? "买全套" : "补齐", () => OpenBuyModal(series.Sku, goods, price, gift: false), UiFactory.AccentVermilion, fontSize: 13, width: 108f);
        }

        private Sprite ItemArt(ushort itemId) => _ctx.Art.GetItemLookSprite(_ctx.Catalogs.GetEquipmentSlot(itemId), itemId);

        private bool IsRoomItem(ushort itemId) => _ctx.Catalogs.GetEquipmentSlot(itemId) is "background" or "namecard";

        private string KindLabel(ushort itemId)
        {
            switch (_ctx.Catalogs.GetEquipmentSlot(itemId))
            {
                case "bubble": return _ctx.Art.HasOwnFlame(itemId) ? "泡泡+同款水柱" : "泡泡皮肤";
                case "phantom": return "残影";
                case "footprint": return "脚印";
                case "entrance": return "入场特效";
                case "background": return "房间主题";
                case "namecard": return "名片";
                default: return "外观";
            }
        }

        // --- Pass ---

        private void RebuildPass()
        {
            UiFactory.ClearChildren(_passContent);
            foreach (var volume in _ctx.Store.CommerceCatalog.PassVolumes)
            {
                var state = _ctx.Store.CommercePass.Volumes.Find(v => v.Volume == volume.Volume);
                if (state == null) continue; // answered by a server that does not have this volume yet
                AddVolumeHeader(volume, state);
                for (int tier = 1; tier <= volume.Free.Count; tier++)
                {
                    bool reached = tier <= state.TiersReached;
                    var row = UiFactory.CreatePanel(_passContent, $"Tier_{volume.Volume}_{tier}", UiFactory.BgSlateLight);
                    UiFactory.SetLayout(row.gameObject, prefH: 38f);
                    UiFactory.AddHLayout(row.gameObject, 12f, 12, 4);
                    AddText(row, $"{tier} 级", 13, reached ? UiFactory.AccentGold : UiFactory.TextSubtle, TextAnchor.MiddleLeft, 44f);
                    AddReward(row, "免费", volume.Free[tier - 1], reached, unlocked: true, claimed: state.ClaimedFree.Contains(tier));
                    AddReward(row, "典藏", volume.Premium[tier - 1], reached, unlocked: state.Premium, claimed: state.ClaimedPremium.Contains(tier));
                }
            }
        }

        private void AddVolumeHeader(CommercePassVolume volume, CommercePassVolumeState state)
        {
            var row = UiFactory.CreatePanel(_passContent, "Volume_" + volume.Volume, UiFactory.BgSlateLight);
            UiFactory.SetLayout(row.gameObject, prefH: 52f);
            UiFactory.AddHLayout(row.gameObject, 10f, 12, 6);
            AddText(row, $"第 {volume.Volume} 卷 · {state.TiersReached}/{volume.Free.Count} 级", 15, UiFactory.AccentGold, TextAnchor.MiddleLeft, 150f);

            var bar = UiFactory.CreatePanel(row, "Progress", new Color(0.84f, 0.79f, 0.67f, 1f));
            UiFactory.SetLayout(bar.gameObject, prefH: 14f, flexW: 1f);
            var fill = UiFactory.CreatePanel(bar, "Fill", UiFactory.AccentCeladon);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(Mathf.Clamp01(state.Progress / PointsPerVolume), 1f);
            fill.offsetMin = fill.offsetMax = Vector2.zero;

            if (state.Claimable > 0)
                UiFactory.CreateButton(row, $"领取 {state.Claimable} 件", () => _ctx.App.RequestPassClaim(volume.Volume), UiFactory.AccentVermilion, fontSize: 13, width: 110f);
            if (state.Premium)
                AddText(row, "典藏轨已解锁", 13, UiFactory.AccentCeladon, TextAnchor.MiddleCenter, 170f);
            else
                UiFactory.CreateButton(row, $"解锁典藏轨 {volume.Price} 灵石",
                    () => OpenBuyModal(volume.Sku, $"通行证第 {volume.Volume} 卷 · 典藏轨", volume.Price, gift: false), fontSize: 13, width: 170f);
        }

        private void AddReward(Transform row, string track, ushort itemId, bool reached, bool unlocked, bool claimed)
        {
            var cell = UiFactory.CreateEmpty(row, track);
            UiFactory.AddHLayout(cell.gameObject, 6f, 0, 0);
            UiFactory.SetLayout(cell.gameObject, prefW: 0f, prefH: 30f, flexW: 1f);
            if (itemId == 0)
            {
                AddText(cell, $"{track} · 无", 13, UiFactory.TextSubtle, TextAnchor.MiddleLeft);
                return;
            }
            UiFactory.SetLayout(AddPicture(cell, ItemArt(itemId), 28f, () => OpenPreview(itemId)).gameObject, prefW: 40f); // a name card is wider than tall
            if (!unlocked)
            {
                Sprite lockSp = _ctx.Art?.GetUiIconSprite("ui/icons/pass_lock");
                if (lockSp != null)
                {
                    var lGo = new GameObject("LockIcon", typeof(RectTransform), typeof(Image));
                    lGo.transform.SetParent(cell, false);
                    var lImg = lGo.GetComponent<Image>();
                    lImg.sprite = lockSp;
                    lImg.preserveAspect = true;
                    lImg.raycastTarget = false;
                    UiFactory.SetLayout(lGo, prefW: 16f, prefH: 16f);
                }
            }
            AddText(cell, $"{track} · {_ctx.Catalogs.GetItemName(itemId)}", 13, UiFactory.TextLight, TextAnchor.MiddleLeft);
            bool claimable = reached && unlocked && !claimed;
            string status = claimed ? "已领取" : claimable ? "可领取" : reached ? "解锁后可领" : string.Empty;
            AddText(cell, status, 12, claimable ? UiFactory.AccentVermilion : UiFactory.TextSubtle, TextAnchor.MiddleRight, 72f);
        }

        // --- Dialogs ---

        private void OpenPreview(ushort itemId)
        {
            _previewTitle.text = $"{_ctx.Catalogs.GetItemName(itemId)} · {KindLabel(itemId)}";
            _previewArt.sprite = ItemArt(itemId);
            bool flame = _ctx.Catalogs.GetEquipmentSlot(itemId) == "bubble" && _ctx.Art.HasOwnFlame(itemId);
            _previewFlame.gameObject.SetActive(flame);
            if (flame) _previewFlame.sprite = _ctx.Art.GetAnimatedFlameSprite(itemId, 3);
            string seen = !IsRoomItem(itemId) ? "对局里所有人都看得到"
                : KindLabel(itemId) == "名片" ? "铺在你的座位卡上，全房间都看得到" : "你当房主时，全房间都看得到";
            _previewText.text = $"{seen} · 到背包里装备后生效";
            _previewModal.gameObject.SetActive(true);
        }

        private void OpenBuyModal(string sku, string goods, long price, bool gift)
        {
            CommerceMe me = _ctx.Store.CommerceMe;
            _buySku = sku;
            _buyPrice = price;
            _buyIsGift = gift;
            _buyIsShort = me.Balance < price;

            _buyTitle.text = gift ? "送给朋友" : "确认购买";
            string after = _buyIsShort ? $"还差 {price - me.Balance}" : $"买后剩 {me.Balance - price}";
            _buyText.text = $"{goods}\n{price} 灵石（余额 {me.Balance}，{after}）\n一次买断，永不过期";
            _friendList.gameObject.SetActive(gift);
            _buyHint.text = $"本周还能送 {me.GiftsLeftThisWeek} 次，送出后不能撤回";
            _buyHint.gameObject.SetActive(gift);
            _buyConfirm.interactable = _buyIsShort ? _ctx.App.CanTopUp : !gift;
            _recipient = 0;
            _shownFriends = null;
            if (gift) ShowFriends();
            _buyConfirmLabel.text = !_buyIsShort ? (gift ? "确认赠送" : "确认购买") : _ctx.App.CanTopUp ? "去充值" : "灵石不足";
            _buyCard.sizeDelta = new Vector2(460f, gift ? 470f : 244f);
            _buyModal.gameObject.SetActive(true);
        }

        // The friends a gift can go to, those online first. Tapping one picks them.
        private void ShowFriends()
        {
            var details = _ctx.Store.FriendDetails;
            var friends = _ctx.Store.FriendUins.Select(uin => (uin, info: details.TryGetValue(uin, out var info) ? info : null))
                .OrderBy(f => f.info != null && f.info.Online ? 0 : 1)
                .Select(f => (f.uin, label: f.info == null ? $"好友 {f.uin}" : $"{(f.info.Online ? "● 在线" : "○ 离线")}  {f.info.Nickname} ({f.uin})")).ToList();
            string shown = _recipient + "\n" + string.Join("\n", friends.Select(f => f.label));
            if (shown == _shownFriends) return; // rebuilding rows that are the same could swallow a tap
            _shownFriends = shown;
            UiFactory.ClearChildren(_friendRows);
            if (friends.Count == 0) AddText(_friendRows, "还没有好友。先到「社交」里加好友，再来送礼物", 13, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            foreach (var (uin, label) in friends)
                UiFactory.CreateButton(_friendRows, label, () =>
                {
                    _recipient = uin;
                    if (!_buyIsShort) _buyConfirm.interactable = true;
                    ShowFriends();
                }, uin == _recipient ? UiFactory.AccentCeladon : UiFactory.AccentMuted, fontSize: 13, height: 34f);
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
            var tiers = _ctx.Store.CommerceCatalog.TopUps;
            foreach (var tier in tiers)
            {
                string yuan = (tier.AmountCents / 100m).ToString("0.##", CultureInfo.InvariantCulture);
                UiFactory.CreateButton(_topUpTiers, $"{tier.Spirit} 灵石    ¥{yuan}", () =>
                {
                    _topUpModal.gameObject.SetActive(false);
                    _ctx.App.RequestTopUp(tier.ProductId);
                }, height: 36f);
            }
            _topUpCard.sizeDelta = new Vector2(420f, 154f + 42f * tiers.Count);
            _topUpModal.gameObject.SetActive(true);
        }

        // --- Building blocks ---

        private static RectTransform CreatePage(Transform parent, string name, string title, out Text note, out RectTransform content)
        {
            var root = UiFactory.CreatePanel(parent, name, UiFactory.BgSlateCard, UiFactory.BorderSubtle);
            UiFactory.Stretch(root, top: PageTop);
            UiFactory.AddVLayout(root.gameObject, 8f, 14, 12);
            var header = UiFactory.CreateEmpty(root, "Header");
            UiFactory.AddHLayout(header.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(header.gameObject, prefH: 30f);
            AddText(header, title, 16, UiFactory.AccentGold, TextAnchor.MiddleLeft);
            note = AddText(header, "", 13, UiFactory.TextSubtle, TextAnchor.MiddleRight, 320f);
            var scroll = UiFactory.CreateScrollView(root, "Scroll", out content, Color.clear, spacing: 5f);
            UiFactory.SetLayout(scroll.gameObject, flexW: 1f, flexH: 1f);
            return root;
        }

        private static RectTransform CreateModal(Transform parent, string name, string title, out RectTransform card, out Text titleText)
        {
            var modal = UiFactory.CreatePanel(parent, name, UiFactory.BgModalBackdrop);
            UiFactory.Stretch(modal);
            card = UiFactory.CreateWindowFrame(modal, "Card");
            card.anchorMin = card.anchorMax = card.pivot = new Vector2(0.5f, 0.5f);
            UiFactory.AddVLayout(card.gameObject, 10f, 34, 30);
            titleText = UiFactory.CreateTitlePlaque(card, title, 16, 38f).GetComponentInChildren<Text>(true);
            return modal;
        }

        // A text in a row: as wide as given, or taking the space that is left when no width is given.
        private static Text AddText(Transform parent, string content, int fontSize, Color color, TextAnchor align, float width = -1f)
        {
            var text = UiFactory.CreateText(parent, content, fontSize, color, align, fontSize >= 14 ? FontStyle.Bold : FontStyle.Normal);
            UiFactory.SetLayout(text.gameObject, prefW: width, prefH: 28f, flexW: width < 0f ? 1f : -1f);
            return text;
        }

        // A picture that does something when tapped. Size 0 leaves its size to the layout around it.
        private static Image AddPicture(Transform parent, Sprite sprite, float size, Action onClick)
        {
            var go = new GameObject("Picture", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            go.GetComponent<Button>().onClick.AddListener(() => onClick());
            UiFactory.SetLayout(go, prefW: size, prefH: size);
            return image;
        }
    }
}
