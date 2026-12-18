using System;
using System.Globalization;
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
        private readonly InputField _recipientInput;
        private readonly Text _buyHint;
        private readonly Button _buyConfirm;
        private readonly Text _buyConfirmLabel;
        private string _buySku;
        private long _buyPrice;
        private bool _buyIsGift;
        private bool _buyIsShort;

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
            _passTabLabel = _passTab.GetComponentInChildren<Text>(true);
            UiFactory.SetLayout(UiFactory.CreateEmpty(_strip, "Spacer").gameObject, flexW: 1f);
            _balanceText = UiFactory.CreateText(_strip, "", 14, UiFactory.AccentGold, TextAnchor.MiddleRight, FontStyle.Bold);
            UiFactory.SetLayout(_balanceText.gameObject, prefW: 160f, prefH: 34f);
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
            _recipientInput = UiFactory.CreateInputField(_buyCard, "对方的 UIN");
            _recipientInput.contentType = InputField.ContentType.IntegerNumber;
            _recipientInput.characterLimit = 10; // a UIN is a 32-bit number
            _buyHint = UiFactory.CreateText(_buyCard, "", 12, UiFactory.TextSubtle, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(_buyHint.gameObject, prefH: 18f);
            var buyButtons = UiFactory.CreateEmpty(_buyCard, "Buttons");
            UiFactory.AddHLayout(buyButtons.gameObject, 10f, 0, 0, TextAnchor.MiddleCenter);
            UiFactory.SetLayout(buyButtons.gameObject, prefH: 36f);
            UiFactory.CreateButton(buyButtons, "取消", () => _buyModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 110f);
            _buyConfirm = UiFactory.CreateButton(buyButtons, "确认", ConfirmBuy, UiFactory.AccentVermilion, width: 140f);
            _buyConfirmLabel = _buyConfirm.GetComponentInChildren<Text>(true);

            SetActiveView(MainTab.Lobby);
        }

        public void SetActiveView(MainTab tab)
        {
            _onShopTab = tab == MainTab.Shop;
            _buyModal.gameObject.SetActive(false);
            _topUpModal.gameObject.SetActive(false);
            if (_onShopTab) _ctx.App.RequestCommerceRefresh();
            ShowPage();
        }

        public void RefreshAllVisible()
        {
            if (_onShopTab) ShowPage();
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
            _shelfNote.text = $"本周还能送 {me.GiftsLeftThisWeek} 次礼物";
            UiFactory.ClearChildren(_shelfContent);
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            foreach (var sku in _ctx.Store.CommerceCatalog.Items)
            {
                ushort itemId = sku.ItemId;
                string goods = $"{_ctx.Catalogs.GetItemName(itemId)} · {KindLabel(itemId)}";
                bool held = _ctx.Store.Inventory.Exists(i => i.ItemId == itemId && i.Quantity > 0);
                bool delivering = !held && me.Items.Exists(i => i.ItemId == itemId);

                var row = UiFactory.CreatePanel(_shelfContent, "Sku_" + sku.Sku, UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 56f);
                UiFactory.AddHLayout(row.gameObject, 8f, 12, 6);
                AddIcon(row, BattleArt(itemId), 42f);
                AddText(row, goods, 14, UiFactory.TextLight, TextAnchor.MiddleLeft);
                AddText(row, $"{sku.Price} 灵石", 14, UiFactory.AccentGold, TextAnchor.MiddleRight, 90f);

                if (!held && !delivering)
                {
                    if (me.TryOns.Exists(t => t.ItemId == itemId && t.ExpiresAtUnix > now))
                        AddText(row, "试穿中", 13, UiFactory.AccentCeladon, TextAnchor.MiddleCenter, 132f);
                    else if (_ctx.App.CanShowRewardedAd)
                        UiFactory.CreateButton(row, "看视频试穿 1 小时", () => _ctx.App.RequestAdTryOn(itemId), UiFactory.AccentMuted, fontSize: 12, width: 132f);
                }

                bool canGift = me.GiftsLeftThisWeek > 0;
                var gift = UiFactory.CreateButton(row, "赠送", () => OpenBuyModal(sku.Sku, goods, sku.Price, gift: true),
                    canGift ? UiFactory.AccentCeladon : UiFactory.AccentMuted, fontSize: 13, width: 68f);
                gift.interactable = canGift;

                if (held || delivering)
                    AddText(row, held ? "已拥有" : "发放中", 13, UiFactory.TextSubtle, TextAnchor.MiddleCenter, 84f);
                else
                    UiFactory.CreateButton(row, "购买", () => OpenBuyModal(sku.Sku, goods, sku.Price, gift: false), UiFactory.AccentVermilion, fontSize: 13, width: 84f);
            }
        }

        // What the item really looks like in battle; its inventory icon when it has no battle art yet.
        private Sprite BattleArt(ushort itemId)
        {
            string slot = _ctx.Catalogs.GetEquipmentSlot(itemId);
            Sprite art = slot == "bubble" ? _ctx.Art.GetBubbleSprite(itemId) : _ctx.Art.GetCosmeticSprite(slot, itemId);
            return art != null ? art : _ctx.Art.GetItemIconSprite(itemId);
        }

        private string KindLabel(ushort itemId)
        {
            switch (_ctx.Catalogs.GetEquipmentSlot(itemId))
            {
                case "bubble": return "泡泡皮肤";
                case "phantom": return "残影";
                case "footprint": return "脚印";
                case "entrance": return "入场特效";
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
            AddIcon(cell, _ctx.Art.GetItemIconSprite(itemId), 28f);
            AddText(cell, $"{track} · {_ctx.Catalogs.GetItemName(itemId)}", 13, UiFactory.TextLight, TextAnchor.MiddleLeft);
            bool claimable = reached && unlocked && !claimed;
            string status = claimed ? "已领取" : claimable ? "可领取" : reached ? "解锁后可领" : string.Empty;
            AddText(cell, status, 12, claimable ? UiFactory.AccentVermilion : UiFactory.TextSubtle, TextAnchor.MiddleRight, 72f);
        }

        // --- Dialogs ---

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
            _recipientInput.text = string.Empty;
            _recipientInput.gameObject.SetActive(gift);
            _buyHint.text = $"本周还能送 {me.GiftsLeftThisWeek} 次，送出后不能撤回";
            _buyHint.color = UiFactory.TextSubtle;
            _buyHint.gameObject.SetActive(gift);
            _buyConfirm.interactable = !_buyIsShort || _ctx.App.CanTopUp;
            _buyConfirmLabel.text = !_buyIsShort ? (gift ? "确认赠送" : "确认购买") : _ctx.App.CanTopUp ? "去充值" : "灵石不足";
            _buyCard.sizeDelta = new Vector2(460f, gift ? 318f : 244f);
            _buyModal.gameObject.SetActive(true);
        }

        private void ConfirmBuy()
        {
            if (_buyIsShort)
            {
                _buyModal.gameObject.SetActive(false);
                OpenTopUpModal();
                return;
            }
            uint recipient = 0;
            if (_buyIsGift && (!uint.TryParse(_recipientInput.text, out recipient) || recipient == 0 || recipient == _ctx.Store.Uin))
            {
                _buyHint.text = "请输入对方的 UIN（数字，不能是自己）";
                _buyHint.color = UiFactory.AccentDanger;
                return;
            }
            _buyModal.gameObject.SetActive(false); // closed before anything is sent, so a double tap cannot buy twice
            _ctx.App.RequestCommercePurchase(_buySku, _buyPrice, recipient);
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
            var scroll = UiFactory.CreateScrollView(root, "Scroll", out content, spacing: 5f);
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

        private static void AddIcon(Transform parent, Sprite sprite, float size)
        {
            var go = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.sprite = sprite;
            image.preserveAspect = true;
            image.raycastTarget = false;
            UiFactory.SetLayout(go, prefW: size, prefH: size);
        }
    }
}
