using System;
using Qqtang.Core.Battle;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Stage C 1:1 Commercial Title & Quick Hero-Select Screen matching `preview-01-title-screen-1080p.png`:
    ///   - Full-bleed sunlit Daoist-Spring courtyard + calligraphy logo (`ui/login_bg_spring`)
    ///   - Top-left carved jade Account & Server pill (`ui/v6/title_account_pill`), leaving top-right 190x72px clear for WeChat/Douyin capsule
    ///   - Bottom carved gold-and-ivory showcase dock (`ui/v6/title_dock_shell`) with "45英雄全图鉴 ▸", 4 quick hero cards (毛毛 / 阿莎 / 孙悟空 / 关羽 + custom pick), and embossed Online / Solo Practice CTAs
    /// </summary>
    public sealed class LoginPanelView
    {
        private struct QuickSlotSpec
        {
            public byte RoleId;
            public string MythSlug;
            public string Name;
            public string Subtitle;
        }

        private readonly UiContext _ctx;
        public readonly RectTransform Root;

        private readonly InputField _hostInput;
        private readonly InputField _portInput;
        private readonly InputField _uinInput;
        private readonly InputField _pwdInput;
        private readonly Text _accountPillText;
        private readonly Text _statusText;
        private readonly Button _loginBtn;

        private readonly QuickSlotSpec[] _slots = new QuickSlotSpec[4];
        private readonly Image[] _cardBgs = new Image[4];
        private readonly Image[] _cardPortraits = new Image[4];
        private readonly Text[] _cardNames = new Text[4];
        private readonly Text[] _cardSubs = new Text[4];
        private readonly GameObject[] _cardChecks = new GameObject[4];
        private readonly Sprite _spCardSel;
        private readonly Sprite _spCardNorm;

        private byte _selectedRoleId = 1;
        private ushort _selectedOfflineMapId = 201;
        private readonly Text _offlineMapLabel;

        private readonly RectTransform _accountModal;
        private readonly RectTransform _soloModal;
        private readonly InputField _offlineMapSearch;
        private readonly RectTransform _offlineMapListContent;

        // 1920x1080 -> 1280x720 root canvas exact ratio (2/3)
        private const float S = 2f / 3f;

        public LoginPanelView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            Root = UiFactory.CreatePanel(parent, "LoginPanel", UiFactory.BgInkDeep);
            UiFactory.Stretch(Root);
            UiFactory.AttachBackdropImage(Root, _ctx.Art.GetLoginBgSprite(), scrimAlpha: 0f);

            var safeWrap = UiFactory.CreateEmpty(Root, "SafeWrap");
            UiFactory.Stretch(safeWrap);
            safeWrap.gameObject.AddComponent<SafeAreaFitter>();

            _spCardSel = _ctx.Art.GetUiIconSprite("ui/v6/title_card_selected");
            _spCardNorm = _ctx.Art.GetUiIconSprite("ui/v6/title_card_normal");
            Sprite spCheck = _ctx.Art.GetUiIconSprite("ui/v6/gallery_check_badge");

            // --- TOP-LEFT: Carved Jade Account & Server Pill (keeps top-right clear for WeChat/Douyin capsule!) ---
            var accGo = new GameObject("AccountServerPill", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            accGo.transform.SetParent(safeWrap, false);
            var accRt = accGo.GetComponent<RectTransform>();
            accRt.anchorMin = accRt.anchorMax = accRt.pivot = new Vector2(0f, 1f);
            accRt.anchoredPosition = new Vector2(22f * S, -22f * S);
            accRt.sizeDelta = new Vector2(401f * S, 58f * S);
            var accImg = accGo.GetComponent<Image>();
            accImg.sprite = _ctx.Art.GetUiIconSprite("ui/v6/title_account_pill");
            accImg.color = accImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            accGo.GetComponent<Button>().onClick.AddListener(() => _accountModal.gameObject.SetActive(true));

            _accountPillText = UiFactory.CreateText(accGo.transform, "道友 1000001 · 官服一区", 15, new Color(1.00f, 0.95f, 0.78f, 1f), TextAnchor.MiddleLeft, FontStyle.Bold);
            _accountPillText.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(_accountPillText.gameObject, new Color(0f, 0f, 0f, 0.75f));
            UiFactory.Stretch(_accountPillText.rectTransform, 18f, 0f, 36f, 0f);

            // --- BOTTOM-CENTER: 1:1 Same-Source Carved Gold-and-Ivory Hero Showcase Dock (1284x488 @ 1080p) ---
            var dockGo = new GameObject("CommercialPlayDock", typeof(RectTransform), typeof(Image));
            dockGo.transform.SetParent(safeWrap, false);
            var dock = dockGo.GetComponent<RectTransform>();
            dock.anchorMin = dock.anchorMax = new Vector2(0.5f, 0f);
            dock.pivot = new Vector2(0.5f, 0f);
            dock.sizeDelta = new Vector2(1284f * S, 488f * S);
            dock.anchoredPosition = new Vector2(0f, 6f * S);
            var dockImg = dockGo.GetComponent<Image>();
            dockImg.sprite = _ctx.Art.GetUiIconSprite("ui/v6/title_dock_shell");
            dockImg.color = dockImg.sprite != null ? Color.white : UiFactory.BgSlateCard;

            // "庆典活动" emerald-gold pill button beside "45英雄全图鉴 ▸" inside dock [672, 42, 256, 56]
            var actGo = new GameObject("OpenActivityBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            actGo.transform.SetParent(dock, false);
            PlaceDockChild(actGo.GetComponent<RectTransform>(), 672f, 42f, 256f, 56f);
            var actImg = actGo.GetComponent<Image>();
            actImg.sprite = _ctx.Art.GetUiIconSprite("ui/v6/title_btn_gallery");
            actImg.color = actImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            actGo.GetComponent<Button>().onClick.AddListener(() => ActivityWorkshopModalView.Open(_ctx, inRoom: false));
            var actTxt = UiFactory.CreateText(actGo.transform, "庆典活动 · 工坊 ▸", 15, new Color(1.00f, 0.94f, 0.74f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            actTxt.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(actTxt.gameObject, new Color(0f, 0f, 0f, 0.7f));
            UiFactory.Stretch(actTxt.rectTransform, 10f, 0f, 10f, 0f);

            // "45英雄全图鉴 ▸" emerald-gold pill button inside dock [942, 42, 276, 56]
            var galGo = new GameObject("OpenHeroGalleryBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            galGo.transform.SetParent(dock, false);
            PlaceDockChild(galGo.GetComponent<RectTransform>(), 942f, 42f, 276f, 56f);
            var galImg = galGo.GetComponent<Image>();
            galImg.sprite = _ctx.Art.GetUiIconSprite("ui/v6/title_btn_gallery");
            galImg.color = galImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            galGo.GetComponent<Button>().onClick.AddListener(OpenHeroGallery);

            var galTxt = UiFactory.CreateText(galGo.transform, "45英雄全图鉴 ▸", 15, new Color(1.00f, 0.94f, 0.74f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            galTxt.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(galTxt.gameObject, new Color(0f, 0f, 0f, 0.7f));
            UiFactory.Stretch(galTxt.rectTransform, 10f, 0f, 10f, 0f);

            // 4 Quick-Select Hero Cards symmetrically framed inside dock (58 .. 1226 inside 1284px dock)
            InitDefaultQuickSlots();
            float[] cardXs = { 58f, 355f, 652f, 949f };
            float[] cardWs = { 277f, 277f, 277f, 277f };

            for (int i = 0; i < 4; i++)
            {
                int slotIdx = i;
                var cGo = new GameObject($"QuickHeroCard_{i}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
                cGo.transform.SetParent(dock, false);
                PlaceDockChild(cGo.GetComponent<RectTransform>(), cardXs[i], 104f, cardWs[i], 284f);
                var cBg = cGo.GetComponent<Image>();
                cBg.sprite = _spCardNorm;
                _cardBgs[i] = cBg;
                cGo.GetComponent<Button>().onClick.AddListener(() => SelectQuickSlot(slotIdx));

                var pGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                pGo.transform.SetParent(cGo.transform, false);
                var pRt = pGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(0f, 0.28f);
                pRt.anchorMax = new Vector2(1f, 0.96f);
                pRt.offsetMin = new Vector2(10f, 0f);
                pRt.offsetMax = new Vector2(-10f, -4f);
                var pImg = pGo.GetComponent<Image>();
                pImg.preserveAspect = true;
                pImg.raycastTarget = false;
                _cardPortraits[i] = pImg;

                var nTxt = UiFactory.CreateText(cGo.transform, "", 19, new Color(0.08f, 0.20f, 0.14f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
                nTxt.font = UiFactory.TitleFont;
                nTxt.rectTransform.anchorMin = new Vector2(0f, 0.13f);
                nTxt.rectTransform.anchorMax = new Vector2(1f, 0.29f);
                nTxt.rectTransform.offsetMin = new Vector2(6f, 0f);
                nTxt.rectTransform.offsetMax = new Vector2(-6f, 0f);
                _cardNames[i] = nTxt;

                var sTxt = UiFactory.CreateText(cGo.transform, "", 12, new Color(0.32f, 0.24f, 0.12f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
                sTxt.rectTransform.anchorMin = new Vector2(0f, 0.03f);
                sTxt.rectTransform.anchorMax = new Vector2(1f, 0.14f);
                sTxt.rectTransform.offsetMin = new Vector2(6f, 0f);
                sTxt.rectTransform.offsetMax = new Vector2(-6f, 0f);
                _cardSubs[i] = sTxt;

                var chkGo = new GameObject("SelectedCheck", typeof(RectTransform), typeof(Image));
                chkGo.transform.SetParent(cGo.transform, false);
                var chkRt = chkGo.GetComponent<RectTransform>();
                chkRt.anchorMin = chkRt.anchorMax = chkRt.pivot = new Vector2(1f, 1f);
                chkRt.anchoredPosition = new Vector2(-8f, -8f);
                chkRt.sizeDelta = new Vector2(30f, 30f);
                var chkImg = chkGo.GetComponent<Image>();
                chkImg.sprite = spCheck;
                chkImg.color = spCheck != null ? Color.white : new Color(0.14f, 0.66f, 0.36f, 1f);
                chkImg.raycastTarget = false;
                _cardChecks[i] = chkGo;
            }

            // Bottom Primary CTA Buttons: Online [62, 396, 562, 72] & Solo Practice [656, 396, 564, 72]
            _loginBtn = CreateDockCtaButton(dock, "OnlinePlayBtn", "ui/v6/title_btn_online", UiFactory.AccentVermilion,
                "开始联机 · 进入大厅", 62f, 396f, 562f, 72f, TriggerLogin);

            CreateDockCtaButton(dock, "SoloPlayBtn", "ui/v6/title_btn_solo", UiFactory.AccentCeladon,
                "单人演武 · 8 大玩法", 656f, 396f, 564f, 72f, OpenSoloModal);

            // Subtle floating status line right above dock when connecting or showing validation tips
            _statusText = UiFactory.CreateText(safeWrap, "", 14, new Color(1.00f, 0.92f, 0.62f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(_statusText.gameObject, new Color(0f, 0f, 0f, 0.85f));
            _statusText.rectTransform.anchorMin = _statusText.rectTransform.anchorMax = new Vector2(0.5f, 0f);
            _statusText.rectTransform.pivot = new Vector2(0.5f, 0f);
            _statusText.rectTransform.anchoredPosition = new Vector2(0f, 502f * S);
            _statusText.rectTransform.sizeDelta = new Vector2(760f, 26f);

            SyncActiveHeroSelection(1, _ctx.Art.LocalHeroSkinSlug);

            // --- MODAL 1: Account & Server Configuration ---
            _accountModal = UiFactory.CreatePanel(Root, "AccountServerModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_accountModal);
            var aCard = UiFactory.CreateWindowFrame(_accountModal, "Card");
            aCard.anchorMin = aCard.anchorMax = aCard.pivot = new Vector2(0.5f, 0.5f);
            aCard.sizeDelta = new Vector2(540f, 340f);
            UiFactory.AddVLayout(aCard.gameObject, 12f, 32, 28);

            var aTop = UiFactory.CreateEmpty(aCard, "Top");
            UiFactory.AddHLayout(aTop.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(aTop.gameObject, prefH: 36f);
            var aTitle = UiFactory.CreateText(aTop, "账号与联机服务器设置", 18, UiFactory.AccentGold, FontStyle.Bold);
            UiFactory.SetLayout(aTitle.gameObject, flexW: 1f, prefH: 34f);
            UiFactory.CreateButton(aTop, "关闭", () => _accountModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 72f, height: 32f);

            var srvRow = UiFactory.CreateEmpty(aCard, "ServerRow");
            UiFactory.AddHLayout(srvRow.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(srvRow.gameObject, prefH: 38f);
            var hLbl = UiFactory.CreateText(srvRow, "服务器", 14, UiFactory.TextLight, FontStyle.Bold);
            UiFactory.SetLayout(hLbl.gameObject, prefW: 60f, prefH: 36f);
            _hostInput = UiFactory.CreateInputField(srvRow, "127.0.0.1", "127.0.0.1");
            var pLbl = UiFactory.CreateText(srvRow, "端口", 14, UiFactory.TextLight, TextAnchor.MiddleRight, FontStyle.Bold);
            UiFactory.SetLayout(pLbl.gameObject, prefW: 44f, prefH: 36f);
            _portInput = UiFactory.CreateInputField(srvRow, "18000", "18000", width: 104f);

            var accRow = UiFactory.CreateEmpty(aCard, "AccountRow");
            UiFactory.AddHLayout(accRow.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(accRow.gameObject, prefH: 38f);
            var uLbl = UiFactory.CreateText(accRow, "账号UIN", 14, UiFactory.TextLight, FontStyle.Bold);
            UiFactory.SetLayout(uLbl.gameObject, prefW: 60f, prefH: 36f);
            _uinInput = UiFactory.CreateInputField(accRow, "1000001", "1000001");
            var pwLbl = UiFactory.CreateText(accRow, "密码", 14, UiFactory.TextLight, TextAnchor.MiddleRight, FontStyle.Bold);
            UiFactory.SetLayout(pwLbl.gameObject, prefW: 44f, prefH: 36f);
            _pwdInput = UiFactory.CreateInputField(accRow, "123456", "123456", width: 150f, password: true);

            var quickRow = UiFactory.CreateEmpty(aCard, "QuickAccounts");
            UiFactory.AddHLayout(quickRow.gameObject, 10f, 0, 0);
            UiFactory.SetLayout(quickRow.gameObject, prefH: 34f);
            var qLbl = UiFactory.CreateText(quickRow, "快捷测试号:", 13, UiFactory.TextSubtle);
            UiFactory.SetLayout(qLbl.gameObject, prefW: 84f, prefH: 32f);
            UiFactory.CreateButton(quickRow, "道友一号 (1000001)", () => { _uinInput.text = "1000001"; _pwdInput.text = "123456"; SelectQuickSlot(0); UpdateAccountPill(); }, UiFactory.AccentMuted, fontSize: 13, width: 168f, height: 32f);
            UiFactory.CreateButton(quickRow, "道友二号 (1000002)", () => { _uinInput.text = "1000002"; _pwdInput.text = "123456"; SelectQuickSlot(1); UpdateAccountPill(); }, UiFactory.AccentMuted, fontSize: 13, width: 168f, height: 32f);

            var saveRow = UiFactory.CreateEmpty(aCard, "SaveRow");
            UiFactory.AddHLayout(saveRow.gameObject, 12f, 0, 0);
            UiFactory.SetLayout(saveRow.gameObject, prefH: 42f);
            var saveBtn = UiFactory.CreateButton(saveRow, "保存并返回", () => { UpdateAccountPill(); _accountModal.gameObject.SetActive(false); }, UiFactory.AccentCeladon, fontSize: 15, height: 40f);
            UiFactory.SetLayout(saveBtn.gameObject, flexW: 1f, prefH: 40f);
            var loginNowBtn = UiFactory.CreateButton(saveRow, "立即联机登录", () => { UpdateAccountPill(); _accountModal.gameObject.SetActive(false); TriggerLogin(); }, UiFactory.AccentVermilion, fontSize: 15, height: 40f);
            UiFactory.SetLayout(loginNowBtn.gameObject, flexW: 1f, prefH: 40f);
            _accountModal.gameObject.SetActive(false);

            // --- MODAL 2: Solo Practice Modes & Full 380-Map Browser ---
            _soloModal = UiFactory.CreatePanel(Root, "SoloPracticeModal", UiFactory.BgModalBackdrop);
            UiFactory.Stretch(_soloModal);
            var mCard = UiFactory.CreateWindowFrame(_soloModal, "Card");
            mCard.anchorMin = mCard.anchorMax = mCard.pivot = new Vector2(0.5f, 0.5f);
            mCard.sizeDelta = new Vector2(720f, 590f);
            UiFactory.AddVLayout(mCard.gameObject, 8f, 30, 26);

            var mTop = UiFactory.CreateEmpty(mCard, "Top");
            UiFactory.AddHLayout(mTop.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(mTop.gameObject, prefH: 36f);
            var mTitle = UiFactory.CreateText(mTop, "单人演武 · 玩法与地图精选", 18, UiFactory.AccentGold, FontStyle.Bold);
            UiFactory.SetLayout(mTitle.gameObject, flexW: 1f, prefH: 34f);
            UiFactory.CreateButton(mTop, "关闭", () => _soloModal.gameObject.SetActive(false), UiFactory.AccentMuted, width: 72f, height: 32f);

            var modeRow1 = UiFactory.CreateEmpty(mCard, "SoloModesRow1");
            UiFactory.AddHLayout(modeRow1.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(modeRow1.gameObject, prefH: 40f);
            AddModeButton(modeRow1, "经典 1v1", UiFactory.AccentCeladon, UiFactory.TextOnDark, () => StartSolo(OfflinePracticeMode.Classic, 1));
            AddModeButton(modeRow1, "经典 1v3 混战", UiFactory.AccentVermilion, UiFactory.TextOnDark, () => StartSolo(OfflinePracticeMode.Classic, 3));
            AddModeButton(modeRow1, "单人 BOSS 讨伐", UiFactory.AccentVermilion, UiFactory.TextOnDark, () => StartSolo(OfflinePracticeMode.BossRaid, 0));
            AddModeButton(modeRow1, "抢包山", UiFactory.AccentGold, UiFactory.TextInk, () => LaunchOfflineMode(OfflinePracticeMode.BunCapture, 1, "bun", 801, "抢包子01"));

            var modeRow2 = UiFactory.CreateEmpty(mCard, "SoloModesRow2");
            UiFactory.AddHLayout(modeRow2.gameObject, 8f, 0, 0);
            UiFactory.SetLayout(modeRow2.gameObject, prefH: 38f);
            AddModeButton(modeRow2, "雕塑攻防", UiFactory.AccentMuted, UiFactory.TextInk, () => LaunchOfflineMode(OfflinePracticeMode.SculptureDefense, 1, "sculpture", 1201, "英雄传说01"));
            AddModeButton(modeRow2, "踢泡大战", UiFactory.AccentCeladon, UiFactory.TextOnDark, () => LaunchOfflineMode(OfflinePracticeMode.KickBomb, 1, "bomb", 701, "踢炸弹01"));
            AddModeButton(modeRow2, "机械世界", UiFactory.AccentMuted, UiFactory.TextInk, () => LaunchOfflineMode(OfflinePracticeMode.MachineDodge, 1, "machine", 1301, "机器01"));
            AddModeButton(modeRow2, "推箱大战", UiFactory.AccentMuted, UiFactory.TextInk, () => LaunchOfflineMode(OfflinePracticeMode.BoxPush, 1, "box", 1402, "箱路"));

            var quickMapRow = UiFactory.CreateEmpty(mCard, "QuickMaps");
            UiFactory.AddHLayout(quickMapRow.gameObject, 6f, 0, 0);
            UiFactory.SetLayout(quickMapRow.gameObject, prefH: 30f);
            _offlineMapLabel = UiFactory.CreateText(quickMapRow, "当前地图: 中国城01 (201)", 14, UiFactory.AccentGold, FontStyle.Bold);
            UiFactory.SetLayout(_offlineMapLabel.gameObject, flexW: 1f, prefH: 28f);
            UiFactory.CreateButton(quickMapRow, "中国城01", () => SelectOfflineMap(201, "中国城01"), UiFactory.AccentMuted, fontSize: 12, width: 72f, height: 28f);
            UiFactory.CreateButton(quickMapRow, "水面01", () => SelectOfflineMap(1, "水面01"), UiFactory.AccentMuted, fontSize: 12, width: 64f, height: 28f);
            UiFactory.CreateButton(quickMapRow, "雪地01", () => SelectOfflineMap(501, "雪地01"), UiFactory.AccentMuted, fontSize: 12, width: 64f, height: 28f);
            UiFactory.CreateButton(quickMapRow, "机器01", () => SelectOfflineMap(1301, "机器01"), UiFactory.AccentMuted, fontSize: 12, width: 64f, height: 28f);

            _offlineMapSearch = UiFactory.CreateInputField(mCard, "搜索全部 380 张地图（如：中国城、水面、雪地、抢包子、201）...", "");
            _offlineMapSearch.onValueChanged.AddListener(_ => PopulateOfflineMaps());

            var mScroll = UiFactory.CreateScrollView(mCard, "Maps", out _offlineMapListContent, spacing: 6f);
            UiFactory.SetLayout(mScroll.gameObject, flexW: 1f, flexH: 1f);
            _soloModal.gameObject.SetActive(false);
#if UNITY_EDITOR || UNITY_STANDALONE
            // Dev-only 1:1 screenshot check of the 45-hero gallery: -open-gallery
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "-open-gallery") >= 0)
                DelayedAction.After(2f, OpenHeroGallery);
#endif
        }

        private static void PlaceDockChild(RectTransform rt, float x1080, float y1080, float w1080, float h1080)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x1080 * S, -y1080 * S);
            rt.sizeDelta = new Vector2(w1080 * S, h1080 * S);
        }

        private Button CreateDockCtaButton(Transform dock, string name, string spriteKey, Color fallbackCol, string label, float x, float y, float w, float h, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            go.transform.SetParent(dock, false);
            PlaceDockChild(go.GetComponent<RectTransform>(), x, y, w, h);
            var img = go.GetComponent<Image>();
            img.sprite = _ctx.Art.GetUiIconSprite(spriteKey);
            img.color = img.sprite != null ? Color.white : fallbackCol;
            var btn = go.GetComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            var txt = UiFactory.CreateText(go.transform, label, 22, new Color(1.00f, 0.96f, 0.86f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            txt.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(txt.gameObject, new Color(0f, 0f, 0f, 0.72f));
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(14f, 4f);
            txt.rectTransform.offsetMax = new Vector2(-14f, 2f);
            return btn;
        }

        private void InitDefaultQuickSlots()
        {
            var r1 = StaticCatalogs.GetRole(1);
            var r2 = StaticCatalogs.GetRole(2);
            _slots[0] = new QuickSlotSpec { RoleId = 1, MythSlug = string.Empty, Name = r1.DaoistName, Subtitle = $"经典 · 速{r1.BaseSpeed} 泡{r1.BaseBombs} 威{r1.BasePower}" };
            _slots[1] = new QuickSlotSpec { RoleId = 2, MythSlug = string.Empty, Name = r2.DaoistName, Subtitle = $"经典 · 速{r2.BaseSpeed} 泡{r2.BaseBombs} 威{r2.BasePower}" };
            _slots[2] = new QuickSlotSpec { RoleId = 15, MythSlug = "wukong", Name = "孙悟空", Subtitle = "西游 · 纯外观" };
            _slots[3] = new QuickSlotSpec { RoleId = 1, MythSlug = "guanyu", Name = "关羽", Subtitle = "三国 · 纯外观" };
        }

        public void OpenHeroGallery()
        {
            HeroGalleryModalView.Open(_ctx, _selectedRoleId, (roleId, mythSlug) =>
            {
                SyncActiveHeroSelection(roleId, mythSlug);
            });
        }

        private void SelectQuickSlot(int slotIdx)
        {
            if (slotIdx < 0 || slotIdx >= 4) return;
            _selectedRoleId = _slots[slotIdx].RoleId;
            _ctx.Art.LocalHeroSkinSlug = _slots[slotIdx].MythSlug ?? string.Empty;
            RefreshQuickCards(slotIdx);
        }

        private void SyncActiveHeroSelection(byte roleId, string mythSlug)
        {
            _selectedRoleId = roleId > 0 ? roleId : (byte)1;
            string slug = mythSlug ?? string.Empty;

            // Check if one of the 4 quick slots already represents this exact hero
            int matchSlot = -1;
            for (int i = 0; i < 4; i++)
            {
                if (!string.IsNullOrEmpty(slug))
                {
                    if (string.Equals(_slots[i].MythSlug, slug, StringComparison.OrdinalIgnoreCase)) { matchSlot = i; break; }
                }
                else if (string.IsNullOrEmpty(_slots[i].MythSlug) && _slots[i].RoleId == _selectedRoleId)
                {
                    matchSlot = i;
                    break;
                }
            }

            if (matchSlot < 0)
            {
                // Showcase the newly picked hero from the 45-hero gallery right in Slot 0!
                if (!string.IsNullOrEmpty(slug))
                {
                    MythHeroEntry mh = Array.Find(StaticCatalogs.MythHeroes, m => string.Equals(m.Slug, slug, StringComparison.OrdinalIgnoreCase));
                    if (mh != null)
                    {
                        _selectedRoleId = mh.BaseRoleId;
                        _slots[0] = new QuickSlotSpec { RoleId = mh.BaseRoleId, MythSlug = mh.Slug, Name = mh.Name, Subtitle = $"{mh.Series} · 纯外观" };
                    }
                }
                else
                {
                    var r = StaticCatalogs.GetRole(_selectedRoleId);
                    _slots[0] = new QuickSlotSpec { RoleId = r.RoleId, MythSlug = string.Empty, Name = r.DaoistName, Subtitle = $"经典 · 速{r.BaseSpeed} 泡{r.BaseBombs} 威{r.BasePower}" };
                }
                matchSlot = 0;
            }

            RefreshQuickCards(matchSlot);
        }

        private void RefreshQuickCards(int activeSlot)
        {
            for (int i = 0; i < 4; i++)
            {
                bool sel = i == activeSlot;
                var sp = _slots[i];
                if (_cardBgs[i] != null)
                {
                    _cardBgs[i].sprite = sel ? (_spCardSel ?? _spCardNorm) : _spCardNorm;
                    _cardBgs[i].color = _cardBgs[i].sprite != null ? Color.white : (sel ? new Color(0.86f, 0.99f, 0.90f, 1f) : UiFactory.BgSlateLight);
                }
                if (_cardPortraits[i] != null)
                {
                    _cardPortraits[i].sprite = !string.IsNullOrEmpty(sp.MythSlug)
                        ? (_ctx.Art.GetMythPortraitSprite(sp.MythSlug, Color.white) ?? _ctx.Art.GetRolePortraitSprite(sp.RoleId, Color.white))
                        : _ctx.Art.GetRolePortraitSprite(sp.RoleId, Color.white);
                }
                if (_cardNames[i] != null)
                {
                    _cardNames[i].text = sp.Name;
                    _cardNames[i].color = sel ? new Color(0.05f, 0.28f, 0.18f, 1f) : new Color(0.14f, 0.12f, 0.08f, 1f);
                }
                if (_cardSubs[i] != null)
                    _cardSubs[i].text = sp.Subtitle;
                if (_cardChecks[i] != null)
                    _cardChecks[i].SetActive(sel);
            }
        }

        private static void AddModeButton(Transform parent, string label, Color bg, Color fg, Action onClick)
        {
            var btn = UiFactory.CreateButton(parent, label, onClick, bg, fg, fontSize: 14, height: 38f);
            UiFactory.SetLayout(btn.gameObject, flexW: 1f, prefH: 38f);
        }

        private void StartSolo(OfflinePracticeMode mode, int bots)
        {
            _soloModal.gameObject.SetActive(false);
            SoloReplayMemory.Remember(_selectedRoleId, bots, mode, _selectedOfflineMapId);
            _ctx.App.StartOfflineSoloMatch(_selectedRoleId, bots, mode, _selectedOfflineMapId);
        }

        public void ApplySavedDefaults(string host, int port, uint uin, byte roleId)
        {
            if (!string.IsNullOrEmpty(host)) _hostInput.text = host;
            if (port > 0) _portInput.text = port.ToString();
            if (uin > 0) _uinInput.text = uin.ToString();
            if (roleId >= 1) SyncActiveHeroSelection(roleId, _ctx.Art.LocalHeroSkinSlug);
            UpdateAccountPill();
        }

        private void UpdateAccountPill()
        {
            if (_accountPillText == null) return;
            string uin = string.IsNullOrWhiteSpace(_uinInput.text) ? "1000001" : _uinInput.text.Trim();
            string host = (_hostInput != null ? _hostInput.text : string.Empty)?.Trim() ?? string.Empty;
            string zone = (string.IsNullOrEmpty(host) || host == "127.0.0.1" || host == "localhost") ? "官服一区" : host;
            _accountPillText.text = $"道友 {uin} · {zone}";
        }

        private void OpenSoloModal()
        {
            _soloModal.gameObject.SetActive(true);
            PopulateOfflineMaps();
        }

        private void PopulateOfflineMaps()
        {
            UiFactory.ClearChildren(_offlineMapListContent);
            string q = (_offlineMapSearch.text ?? string.Empty).Trim();
            int shown = 0;
            foreach (var m in _ctx.Catalogs.Maps)
            {
                string famZh = StaticCatalogs.GetFamilyLabel(m.Family);
                if (!string.IsNullOrEmpty(q) &&
                    m.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 &&
                    (string.IsNullOrEmpty(m.Family) || m.Family.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                    (string.IsNullOrEmpty(famZh) || famZh.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                    !m.MapId.ToString().Contains(q))
                    continue;
                ushort id = m.MapId;
                string mName = m.Name;
                var row = UiFactory.CreatePanel(_offlineMapListContent, $"OMap_{id}", UiFactory.BgSlateLight);
                UiFactory.SetLayout(row.gameObject, prefH: 48f);
                UiFactory.AddHLayout(row.gameObject, 10f, 10, 4);
                Sprite thumb = _ctx.Art.GetMapThumbSprite(id);
                if (thumb != null)
                {
                    var tGo = new GameObject("Thumb", typeof(RectTransform), typeof(Image));
                    tGo.transform.SetParent(row, false);
                    var tImg = tGo.GetComponent<Image>();
                    tImg.sprite = thumb;
                    tImg.preserveAspect = true;
                    UiFactory.SetLayout(tGo, prefW: 54f, prefH: 40f);
                }
                string fam = !string.IsNullOrEmpty(famZh) ? $" [{famZh}]" : string.Empty;
                var lbl = UiFactory.CreateText(row, $"#{id} {mName}{fam}", 14, id == _selectedOfflineMapId ? UiFactory.AccentGold : UiFactory.TextLight, FontStyle.Bold);
                UiFactory.SetLayout(lbl.gameObject, flexW: 1f, prefH: 36f);
                UiFactory.CreateButton(row, "选用", () => SelectOfflineMap(id, mName), UiFactory.AccentCeladon, fontSize: 13, width: 68f, height: 32f);
                UiFactory.CreateButton(row, "开战", () =>
                {
                    SelectOfflineMap(id, mName);
                    StartSolo(OfflinePracticeMode.Classic, 3);
                }, UiFactory.AccentVermilion, fontSize: 13, width: 68f, height: 32f);
                if (++shown >= 90) break;
            }
        }

        private void SelectOfflineMap(ushort mapId, string name)
        {
            _selectedOfflineMapId = mapId;
            if (_offlineMapLabel != null)
                _offlineMapLabel.text = $"当前地图: {name} ({mapId})";
        }

        private void LaunchOfflineMode(OfflinePracticeMode mode, int bots, string preferredFamily, ushort defaultMapId, string defaultMapName)
        {
            bool matchesFamily = _ctx.Catalogs.MapsById.TryGetValue(_selectedOfflineMapId, out var cur) &&
                                 string.Equals(cur.Family, preferredFamily, StringComparison.OrdinalIgnoreCase);
            if (!matchesFamily)
                SelectOfflineMap(defaultMapId, defaultMapName);
            StartSolo(mode, bots);
        }

        private void TriggerLogin()
        {
            if (!int.TryParse(_portInput.text.Trim(), out int port)) port = 18000;
            if (!uint.TryParse(_uinInput.text.Trim(), out uint uin))
            {
                SetStatus("请在左上角「账号与服务器」中输入有效的数字账号 UIN。");
                return;
            }
            UpdateAccountPill();
            _ctx.App.RequestLogin(_hostInput.text.Trim(), port, uin, _pwdInput.text, _selectedRoleId);
        }

        public void SetStatus(string msg, bool busy = false)
        {
            _statusText.text = msg ?? string.Empty;
            _loginBtn.interactable = !busy;
        }

        public void SetVisible(bool visible) => Root.gameObject.SetActive(visible);
    }

    /// <summary>The last offline practice started from a menu, so the result screen can offer "one more round" with the same setup.</summary>
    public static class SoloReplayMemory
    {
        private static bool _has;
        private static byte _role = 1;
        private static int _bots = 3;
        private static OfflinePracticeMode _mode = OfflinePracticeMode.Classic;
        private static ushort _map = 201;

        public static void Remember(byte role, int bots, OfflinePracticeMode mode, ushort map)
        {
            _has = true; _role = role; _bots = bots; _mode = mode; _map = map;
        }

        public static void Replay(UiContext ctx)
        {
            if (_has) ctx.App.StartOfflineSoloMatch(_role, _bots, _mode, _map);
        }
    }
}
