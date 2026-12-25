using System;
using Qqtang.Core.Battle;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Steam / WebGL / WeChat & Douyin Mini-Game commercial title screen:
    ///   - Full-bleed sunlit Daoist temple key art with large floating logo (never buried by developer forms)
    ///   - Clean bottom hero showcase + primary Online / Solo Practice CTAs
    ///   - Server IP / Port / UIN / test presets cleanly tucked inside an Account & Server modal
    ///   - All 8 solo modes and 380+ maps cleanly organized inside a Solo Practice modal
    /// </summary>
    public sealed class LoginPanelView
    {
        private readonly UiContext _ctx;
        public readonly RectTransform Root;

        private readonly InputField _hostInput;
        private readonly InputField _portInput;
        private readonly InputField _uinInput;
        private readonly InputField _pwdInput;
        private readonly Text _accountPillText;
        private readonly Text _statusText;
        private readonly Button _loginBtn;
        private readonly Image[] _roleBorders = new Image[4];
        private readonly Text[] _roleNames = new Text[4];
        private byte _selectedRoleId = 1;
        private ushort _selectedOfflineMapId = 201;
        private readonly Text _offlineMapLabel;

        private readonly RectTransform _accountModal;
        private readonly RectTransform _soloModal;
        private readonly InputField _offlineMapSearch;
        private readonly RectTransform _offlineMapListContent;

        public LoginPanelView(Transform parent, UiContext ctx)
        {
            _ctx = ctx;
            Root = UiFactory.CreatePanel(parent, "LoginPanel", UiFactory.BgInkDeep);
            UiFactory.Stretch(Root);
            // Zero dark veil so the full sunlit Daoist Spring Temple key art shines at 100% commercial vibrancy
            UiFactory.AttachBackdropImage(Root, _ctx.Art.GetLoginBgSprite(), scrimAlpha: 0f);

            var safeWrap = UiFactory.CreateEmpty(Root, "SafeWrap");
            UiFactory.Stretch(safeWrap);
            safeWrap.gameObject.AddComponent<SafeAreaFitter>();

            // --- TOP-RIGHT: Compact Account & Server Pill (safe-area aware for Steam + WeChat/Douyin capsule) ---
            var accBtn = UiFactory.CreateButton(
                safeWrap,
                "账号 1000001 · 服务器",
                () => _accountModal.gameObject.SetActive(true),
                UiFactory.AccentCeladon,
                UiFactory.TextOnDark,
                fontSize: 13,
                width: 204f,
                height: 36f);
            var accRt = accBtn.GetComponent<RectTransform>();
            accRt.anchorMin = accRt.anchorMax = accRt.pivot = new Vector2(1f, 1f);
            accRt.sizeDelta = new Vector2(204f, 38f);
            accRt.anchoredPosition = new Vector2(-24f, -18f);
            _accountPillText = accBtn.GetComponentInChildren<Text>();

            // --- TOP-CENTER: Flagship Hero Logo + Clean Commercial Tagline ---
            var heroTop = UiFactory.CreateEmpty(safeWrap, "HeroTitleBlock");
            heroTop.anchorMin = heroTop.anchorMax = new Vector2(0.5f, 1f);
            heroTop.pivot = new Vector2(0.5f, 1f);
            heroTop.sizeDelta = new Vector2(468f, 208f);
            heroTop.anchoredPosition = new Vector2(0f, -14f);
            UiFactory.AddVLayout(heroTop.gameObject, 4f, 0, 0);

            var logoSprite = _ctx.Art.GetLogoSprite();
            if (logoSprite != null)
            {
                var logoGo = new GameObject("DaoistLogo", typeof(RectTransform), typeof(Image));
                logoGo.transform.SetParent(heroTop, false);
                var lImg = logoGo.GetComponent<Image>();
                lImg.sprite = logoSprite;
                lImg.preserveAspect = true;
                lImg.raycastTarget = false;
                UiFactory.SetLayout(logoGo, prefH: 158f);
            }
            else
            {
                UiFactory.CreateTitlePlaque(heroTop, "灵葫大作战", 28, 56f);
            }

            var tagPill = UiFactory.CreatePanel(heroTop, "TaglinePill", new Color(0.06f, 0.19f, 0.16f, 0.90f), UiFactory.BorderGold);
            UiFactory.ApplyHudBarSkin(tagPill);
            UiFactory.SetLayout(tagPill.gameObject, prefW: 468f, prefH: 36f);
            var tagTxt = UiFactory.CreateText(
                tagPill,
                "经典 2.5D 泡泡竞技 · 零数值公平对战 · 随时开黑",
                14,
                UiFactory.GoldOnDark,
                TextAnchor.MiddleCenter,
                FontStyle.Bold);
            UiFactory.AddTextShadow(tagTxt.gameObject, new Color(0f, 0f, 0f, 0.85f));
            UiFactory.Stretch(tagTxt.rectTransform, 28f, 0f, 28f, 0f);

            // --- BOTTOM-CENTER: Spacious Commercial Hero & Play Dock (leaves full temple & bridge unobstructed!) ---
            var dock = UiFactory.CreatePanel(safeWrap, "CommercialPlayDock", UiFactory.BgSlateCard, UiFactory.AccentGold);
            dock.anchorMin = dock.anchorMax = new Vector2(0.5f, 0f);
            dock.pivot = new Vector2(0.5f, 0f);
            dock.sizeDelta = new Vector2(780f, 266f);
            dock.anchoredPosition = new Vector2(0f, 22f);
            UiFactory.AddVLayout(dock.gameObject, 10f, 26, 18);

            // 4 Crisp Daoist Hero Showcase Cards
            var roleRow = UiFactory.CreateEmpty(dock, "RoleCards");
            UiFactory.AddHLayout(roleRow.gameObject, 12f, 0, 0);
            UiFactory.SetLayout(roleRow.gameObject, prefH: 146f);

            for (int i = 0; i < 4; i++)
            {
                byte roleId = (byte)(i + 1);
                var info = StaticCatalogs.GetRole(roleId);
                var rCard = UiFactory.CreateSpringSeatCard(roleRow, $"RoleCard_{roleId}");
                UiFactory.SetLayout(rCard.gameObject, flexW: 1f, prefH: 144f);
                UiFactory.AddVLayout(rCard.gameObject, 2f, 10, 8);
                _roleBorders[i] = rCard.GetComponent<Image>();

                var btn = rCard.gameObject.AddComponent<Button>();
                btn.onClick.AddListener(() => SelectRole(roleId));

                var imgGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                imgGo.transform.SetParent(rCard, false);
                var pImg = imgGo.GetComponent<Image>();
                pImg.preserveAspect = true;
                pImg.sprite = _ctx.Art.GetRolePortraitSprite(roleId, UiFactory.TeamBadgeColor((byte)(i + 1)));
                UiFactory.SetLayout(imgGo, prefH: 88f);

                var nameTxt = UiFactory.CreateText(rCard, info.DaoistName, 15, UiFactory.TextLight, TextAnchor.MiddleCenter, FontStyle.Bold);
                UiFactory.SetLayout(nameTxt.gameObject, prefH: 20f);
                _roleNames[i] = nameTxt;

                var statsTxt = UiFactory.CreateText(rCard, $"速{info.BaseSpeed} · 泡{info.BaseBombs} · 威{info.BasePower}", 12, UiFactory.AccentGold, TextAnchor.MiddleCenter, FontStyle.Bold);
                UiFactory.SetLayout(statsTxt.gameObject, prefH: 16f);
            }
            SelectRole(1);

            // Primary Commercial CTA Row
            var ctaRow = UiFactory.CreateEmpty(dock, "PrimaryCtaRow");
            UiFactory.AddHLayout(ctaRow.gameObject, 14f, 0, 0);
            UiFactory.SetLayout(ctaRow.gameObject, prefH: 50f);

            _loginBtn = UiFactory.CreateButton(ctaRow, "开始联机 · 进入灵葫堂", TriggerLogin, UiFactory.AccentVermilion, UiFactory.TextOnDark, fontSize: 19, height: 48f);
            UiFactory.SetLayout(_loginBtn.gameObject, flexW: 1.25f, prefH: 48f);

            var soloBtn = UiFactory.CreateButton(ctaRow, "单人演武 · 8 大玩法", OpenSoloModal, UiFactory.AccentCeladon, UiFactory.TextOnDark, fontSize: 18, height: 48f);
            UiFactory.SetLayout(soloBtn.gameObject, flexW: 1.0f, prefH: 48f);

            // Clean status line (silent until connecting or reporting an error)
            _statusText = UiFactory.CreateText(dock, "", 13, UiFactory.AccentVermilion, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.SetLayout(_statusText.gameObject, prefH: 20f);

            // --- MODAL 1: Account & Server Configuration (keeps developer/LAN controls accessible without cluttering title screen) ---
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
            UiFactory.CreateButton(quickRow, "道长一号 (1000001)", () => { _uinInput.text = "1000001"; _pwdInput.text = "123456"; SelectRole(1); UpdateAccountPill(); }, UiFactory.AccentMuted, fontSize: 13, width: 168f, height: 32f);
            UiFactory.CreateButton(quickRow, "仙姬二号 (1000002)", () => { _uinInput.text = "1000002"; _pwdInput.text = "123456"; SelectRole(2); UpdateAccountPill(); }, UiFactory.AccentMuted, fontSize: 13, width: 168f, height: 32f);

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

            // 8 Solo Modes cleanly arranged in 2 balanced rows of 4 buttons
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

            // Selected map & quick biome picks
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
        }

        private static void AddModeButton(Transform parent, string label, Color bg, Color fg, Action onClick)
        {
            var btn = UiFactory.CreateButton(parent, label, onClick, bg, fg, fontSize: 14, height: 38f);
            UiFactory.SetLayout(btn.gameObject, flexW: 1f, prefH: 38f);
        }

        private void StartSolo(OfflinePracticeMode mode, int bots)
        {
            _soloModal.gameObject.SetActive(false);
            _ctx.App.StartOfflineSoloMatch(_selectedRoleId, bots, mode, _selectedOfflineMapId);
        }

        public void ApplySavedDefaults(string host, int port, uint uin, byte roleId)
        {
            if (!string.IsNullOrEmpty(host)) _hostInput.text = host;
            if (port > 0) _portInput.text = port.ToString();
            if (uin > 0) _uinInput.text = uin.ToString();
            if (roleId >= 1 && roleId <= 4) SelectRole(roleId);
            UpdateAccountPill();
        }

        private void UpdateAccountPill()
        {
            if (_accountPillText == null) return;
            string uin = string.IsNullOrWhiteSpace(_uinInput.text) ? "1000001" : _uinInput.text.Trim();
            _accountPillText.text = $"账号 {uin} · 服务器";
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

        private void SelectRole(byte roleId)
        {
            _selectedRoleId = roleId;
            for (int i = 0; i < 4; i++)
            {
                bool sel = i + 1 == roleId;
                if (_roleBorders[i] != null)
                    _roleBorders[i].color = sel
                        ? new Color(0.86f, 0.99f, 0.90f, 1f)
                        : new Color(0.96f, 0.94f, 0.90f, 0.92f);
                if (_roleNames[i] != null)
                    _roleNames[i].color = sel ? UiFactory.AccentCeladon : UiFactory.TextLight;
            }
        }

        private void TriggerLogin()
        {
            if (!int.TryParse(_portInput.text.Trim(), out int port)) port = 18000;
            if (!uint.TryParse(_uinInput.text.Trim(), out uint uin))
            {
                SetStatus("请在右上角「账号与服务器」中输入有效的数字账号 UIN。");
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
}
