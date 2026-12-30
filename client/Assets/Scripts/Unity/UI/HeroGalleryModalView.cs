using System;
using System.Collections.Generic;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Stage C 1:1 Zero-Diff 45-Hero Full Gallery & Selection Modal (xuanming-ui-1to1-fidelity).
    /// Mounted on its own 1920x1080 height-matched CanvasScaler so gallery_shell_empty.png (1680x944)
    /// renders at exact scale = 1.000 with every child placed at exact top-left layout_v6.json coordinates.
    /// </summary>
    public sealed class HeroGalleryModalView
    {
        private static HeroGalleryModalView _instance;

        public static void Open(UiContext ctx, byte currentRoleId, Action<byte, string> onConfirmed)
        {
            if (_instance == null || _instance._canvasGo == null)
                _instance = new HeroGalleryModalView(ctx);
            _instance.Show(currentRoleId, ctx.Art?.LocalHeroSkinSlug ?? string.Empty, onConfirmed);
        }

        private struct HeroOption
        {
            public bool IsMyth;
            public byte RoleId;
            public string MythSlug;
            public string Name;
            public string Title;
            public string Series;
            public string TagText;
            public int Speed;
            public int Bombs;
            public int Power;
        }

        private static readonly (string id, string label, int x, int w)[] TabSpecs =
        {
            ("all",      "全部 45",   140, 213),
            ("classic",  "经典 20",   364, 194),
            ("三国",     "三国 5",    571, 185),
            ("水浒",     "水浒 5",    769, 185),
            ("西游",     "西游 5",    967, 185),
            ("山海经",   "山海经 5", 1165, 191),
            ("封神",     "封神 5",   1368, 185),
        };

        private static readonly Dictionary<string, string> MythTitles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["guanyu"] = "武圣云长 · 关羽", ["zhaoyun"] = "常山赵子龙 · 赵云", ["zhugeliang"] = "卧龙先生 · 诸葛亮",
            ["lvbu"] = "无双飞将 · 吕布", ["diaochan"] = "闭月仙姿 · 貂蝉",
            ["wusong"] = "打虎行者 · 武松", ["luzhishen"] = "花和尚 · 鲁智深", ["linchong"] = "豹子头 · 林冲",
            ["likui"] = "黑旋风 · 李逵", ["husanniang"] = "一丈青 · 扈三娘",
            ["wukong"] = "齐天大圣 · 孙悟空", ["bajie"] = "天蓬元帅 · 猪八戒", ["wujing"] = "卷帘大将 · 沙悟净",
            ["tangseng"] = "圣僧玄奘 · 唐三藏", ["tieshan"] = "芭蕉罗刹 · 铁扇公主",
            ["jiuwei"] = "青丘瑞兽 · 九尾狐", ["baize"] = "通万物情 · 白泽", ["jingwei"] = "沧海灵禽 · 精卫",
            ["xingtian"] = "干戚战神 · 刑天", ["yinglong"] = "云渊神龙 · 应龙",
            ["jiangziya"] = "太公望 · 姜子牙", ["yangjian"] = "清源妙道 · 杨戬", ["lotus_nezha"] = "三坛海会 · 莲花哪吒",
            ["daji"] = "倾城灵狐 · 妲己", ["leizhenzi"] = "风雷双翼 · 雷震子",
        };

        private readonly UiContext _ctx;
        private readonly GameObject _canvasGo;
        private readonly List<HeroOption> _allHeroes = new List<HeroOption>(45);
        private readonly Image[] _tabImages = new Image[TabSpecs.Length];
        private readonly Text[] _tabTexts = new Text[TabSpecs.Length];

        private readonly Text _showcaseTitle;
        private readonly Text _showcaseTag;
        private readonly Image _showcaseFigure;
        private readonly Text _statSpeedText;
        private readonly Text _statBubbleText;
        private readonly Text _statPowerText;
        private readonly Text _confirmBtnText;
        private readonly RectTransform _gridContent;
        private readonly ScrollRect _scrollRect;

        private readonly Sprite _spTabSel;
        private readonly Sprite _spTabNorm;
        private readonly Sprite _spCardSel;
        private readonly Sprite _spCardNorm;
        private readonly Sprite _spCheckBadge;

        private string _activeTab = "all";
        private byte _previewRoleId = 1;
        private string _previewMythSlug = string.Empty;
        private Action<byte, string> _onConfirmed;

        private HeroGalleryModalView(UiContext ctx)
        {
            _ctx = ctx;
            BuildHeroCatalog();

            var art = ctx.Art;
            _spTabSel = art.GetUiIconSprite("ui/v6/gallery_tab_selected");
            _spTabNorm = art.GetUiIconSprite("ui/v6/gallery_tab_normal");
            _spCardSel = art.GetUiIconSprite("ui/v6/gallery_card_selected");
            _spCardNorm = art.GetUiIconSprite("ui/v6/gallery_card_normal");
            _spCheckBadge = art.GetUiIconSprite("ui/v6/gallery_check_badge");

            _canvasGo = new GameObject("HeroGalleryModalCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            var canvas = _canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 60;

            var scaler = _canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;

            // Dim backdrop (alpha = 0.85 per xuanming-ui-1to1-fidelity Stage C)
            var dimGo = new GameObject("DimBackdrop", typeof(RectTransform), typeof(Image), typeof(Button));
            dimGo.transform.SetParent(_canvasGo.transform, false);
            var dimRt = dimGo.GetComponent<RectTransform>();
            UiFactory.Stretch(dimRt);
            dimGo.GetComponent<Image>().color = new Color(0.03f, 0.07f, 0.07f, 0.85f);
            dimGo.GetComponent<Button>().onClick.AddListener(Close);

            var safeWrap = UiFactory.CreateEmpty(_canvasGo.transform, "SafeWrap");
            UiFactory.Stretch(safeWrap);
            safeWrap.gameObject.AddComponent<SafeAreaFitter>();

            // Native 1680x944 shell at scale = 1.000
            var shellGo = new GameObject("GalleryShell", typeof(RectTransform), typeof(Image));
            shellGo.transform.SetParent(safeWrap, false);
            var shellRt = shellGo.GetComponent<RectTransform>();
            shellRt.anchorMin = shellRt.anchorMax = shellRt.pivot = new Vector2(0.5f, 0.5f);
            shellRt.sizeDelta = new Vector2(1680f, 944f);
            shellRt.localScale = Vector3.one;
            var shellImg = shellGo.GetComponent<Image>();
            shellImg.sprite = art.GetUiIconSprite("ui/v6/gallery_shell_empty");
            shellImg.color = shellImg.sprite != null ? Color.white : UiFactory.BgSlateCard;

            // Top-right Close hitbox over baked jade X [1506, 95, 78, 78]
            var closeGo = new GameObject("CloseBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            closeGo.transform.SetParent(shellRt, false);
            PlaceTopLeft(closeGo.GetComponent<RectTransform>(), 1506f, 95f, 78f, 78f);
            closeGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.01f);
            closeGo.GetComponent<Button>().onClick.AddListener(Close);

            // 7 Category Tabs
            for (int i = 0; i < TabSpecs.Length; i++)
            {
                var spec = TabSpecs[i];
                string tabId = spec.id;
                var tabGo = new GameObject($"Tab_{tabId}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
                tabGo.transform.SetParent(shellRt, false);
                PlaceTopLeft(tabGo.GetComponent<RectTransform>(), spec.x, 185f, spec.w, 63f);
                var tImg = tabGo.GetComponent<Image>();
                tImg.sprite = _spTabNorm;
                _tabImages[i] = tImg;

                tabGo.GetComponent<Button>().onClick.AddListener(() => SelectTab(tabId));

                var tLbl = UiFactory.CreateText(tabGo.transform, spec.label, 24, UiFactory.TextInk, TextAnchor.MiddleCenter, FontStyle.Bold);
                tLbl.font = UiFactory.TitleFont;
                UiFactory.Stretch(tLbl.rectTransform, 6f, 2f, 6f, 2f);
                _tabTexts[i] = tLbl;
            }

            // Left Showcase Widgets (exact coordinates from layout_v6.json)
            _showcaseTitle = UiFactory.CreateText(shellRt, "", 32, new Color(0.05f, 0.25f, 0.18f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _showcaseTitle.font = UiFactory.TitleFont;
            PlaceTopLeft(_showcaseTitle.rectTransform, 160f, 276f, 466f, 48f);

            var tagGo = new GameObject("TagPill", typeof(RectTransform), typeof(Image));
            tagGo.transform.SetParent(shellRt, false);
            PlaceTopLeft(tagGo.GetComponent<RectTransform>(), 249f, 329f, 297f, 39f);
            var tagImg = tagGo.GetComponent<Image>();
            tagImg.sprite = art.GetUiIconSprite("ui/v6/gallery_tag_pill");
            tagImg.color = tagImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            _showcaseTag = UiFactory.CreateText(tagGo.transform, "", 18, UiFactory.TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(_showcaseTag.gameObject, new Color(0f, 0f, 0f, 0.65f));
            _showcaseTag.rectTransform.anchorMin = Vector2.zero;
            _showcaseTag.rectTransform.anchorMax = Vector2.one;
            _showcaseTag.rectTransform.offsetMin = new Vector2(14f, 4f);
            _showcaseTag.rectTransform.offsetMax = new Vector2(-14f, 2f);

            var figGo = new GameObject("HeroFigure", typeof(RectTransform), typeof(Image));
            figGo.transform.SetParent(shellRt, false);
            PlaceTopLeft(figGo.GetComponent<RectTransform>(), 236f, 368f, 316f, 332f);
            _showcaseFigure = figGo.GetComponent<Image>();
            _showcaseFigure.preserveAspect = true;
            _showcaseFigure.raycastTarget = false;

            _statSpeedText = CreateShowcaseStatPill(shellRt, art.GetUiIconSprite("ui/v6/gallery_stat_speed"), 169f, 742f, 142f, 41f);
            _statBubbleText = CreateShowcaseStatPill(shellRt, art.GetUiIconSprite("ui/v6/gallery_stat_bubble"), 334f, 742f, 142f, 41f);
            _statPowerText = CreateShowcaseStatPill(shellRt, art.GetUiIconSprite("ui/v6/gallery_stat_power"), 497f, 742f, 142f, 41f);

            var confirmGo = new GameObject("ConfirmBtn", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
            confirmGo.transform.SetParent(shellRt, false);
            PlaceTopLeft(confirmGo.GetComponent<RectTransform>(), 213f, 796f, 362f, 69f);
            var cImg = confirmGo.GetComponent<Image>();
            cImg.sprite = art.GetUiIconSprite("ui/v6/gallery_btn_confirm");
            cImg.color = cImg.sprite != null ? Color.white : UiFactory.AccentCeladon;
            confirmGo.GetComponent<Button>().onClick.AddListener(ConfirmSelection);

            _confirmBtnText = UiFactory.CreateText(confirmGo.transform, "设为出战英雄", 27, new Color(0.99f, 0.93f, 0.72f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
            _confirmBtnText.font = UiFactory.TitleFont;
            UiFactory.AddTextShadow(_confirmBtnText.gameObject, new Color(0.02f, 0.16f, 0.10f, 0.85f));
            UiFactory.Stretch(_confirmBtnText.rectTransform, 28f, 4f, 28f, 4f);

            // Right 4x3 Scrollable Portrait Grid [707, 286, 792, 524] + Scrollbar [1519, 294, 20, 510]
            var viewportGo = new GameObject("GridViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
            viewportGo.transform.SetParent(shellRt, false);
            var vpRt = viewportGo.GetComponent<RectTransform>();
            PlaceTopLeft(vpRt, 705f, 286f, 796f, 524f);
            viewportGo.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.005f);

            var contentGo = new GameObject("GridContent", typeof(RectTransform), typeof(GridLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(vpRt, false);
            _gridContent = contentGo.GetComponent<RectTransform>();
            _gridContent.anchorMin = new Vector2(0f, 1f);
            _gridContent.anchorMax = new Vector2(1f, 1f);
            _gridContent.pivot = new Vector2(0.5f, 1f);
            _gridContent.anchoredPosition = Vector2.zero;
            _gridContent.sizeDelta = Vector2.zero;

            var grid = contentGo.GetComponent<GridLayoutGroup>();
            grid.cellSize = new Vector2(178f, 164f);
            grid.spacing = new Vector2(22f, 12f);
            grid.padding = new RectOffset(4, 4, 2, 6);
            grid.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            grid.constraintCount = 4;

            var fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            // Vertical Scrollbar inside baked gold track [1519, 298, 20, 502]
            var sbGo = new GameObject("GalleryScrollbar", typeof(RectTransform), typeof(Scrollbar));
            sbGo.transform.SetParent(shellRt, false);
            var sbRt = sbGo.GetComponent<RectTransform>();
            PlaceTopLeft(sbRt, 1519f, 298f, 20f, 502f);

            var slideArea = UiFactory.CreateEmpty(sbRt, "SlidingArea");
            UiFactory.Stretch(slideArea);
            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(slideArea, false);
            var handleRt = handleGo.GetComponent<RectTransform>();
            UiFactory.Stretch(handleRt);
            var hImg = handleGo.GetComponent<Image>();
            hImg.sprite = art.GetUiIconSprite("ui/v6/gallery_scroll_thumb");
            hImg.color = hImg.sprite != null ? Color.white : UiFactory.AccentCeladon;

            var sb = sbGo.GetComponent<Scrollbar>();
            sb.direction = Scrollbar.Direction.BottomToTop;
            sb.handleRect = handleRt;
            sb.targetGraphic = hImg;

            _scrollRect = viewportGo.GetComponent<ScrollRect>();
            _scrollRect.viewport = vpRt;
            _scrollRect.content = _gridContent;
            _scrollRect.horizontal = false;
            _scrollRect.vertical = true;
            _scrollRect.scrollSensitivity = 36f;
            _scrollRect.movementType = ScrollRect.MovementType.Clamped;
            _scrollRect.verticalScrollbar = sb;
            _scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.Permanent;
        }

        private static void PlaceTopLeft(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static Text CreateShowcaseStatPill(Transform parent, Sprite bg, float x, float y, float w, float h)
        {
            var go = new GameObject("StatPill", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            PlaceTopLeft(go.GetComponent<RectTransform>(), x, y, w, h);
            var img = go.GetComponent<Image>();
            img.sprite = bg;
            img.color = bg != null ? Color.white : UiFactory.AccentCeladon;

            var txt = UiFactory.CreateText(go.transform, "", 19, UiFactory.TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            UiFactory.AddTextShadow(txt.gameObject, new Color(0f, 0f, 0f, 0.7f));
            txt.rectTransform.anchorMin = Vector2.zero;
            txt.rectTransform.anchorMax = Vector2.one;
            txt.rectTransform.offsetMin = new Vector2(38f, 4f);
            txt.rectTransform.offsetMax = new Vector2(-8f, 2f);
            return txt;
        }

        private void BuildHeroCatalog()
        {
            _allHeroes.Clear();
            // Place first 4 iconic Classic heroes, then Myth heroes & remaining Classic heroes in clean thematic order
            foreach (var r in StaticCatalogs.Roles)
            {
                _allHeroes.Add(new HeroOption
                {
                    IsMyth = false,
                    RoleId = r.RoleId,
                    MythSlug = string.Empty,
                    Name = r.DaoistName,
                    Title = $"经典角色 · {r.DaoistName}",
                    Series = "classic",
                    TagText = "经典QQ堂 · 零数值公平",
                    Speed = r.BaseSpeed,
                    Bombs = r.BaseBombs,
                    Power = r.BasePower,
                });
            }
            foreach (var m in StaticCatalogs.MythHeroes)
            {
                var baseRole = StaticCatalogs.GetRole(m.BaseRoleId);
                string seriesFull = m.Series == "西游" ? "西游记" : (m.Series == "封神" ? "封神演义" : (m.Series == "三国" ? "三国演义" : (m.Series == "水浒" ? "水浒传" : m.Series)));
                _allHeroes.Add(new HeroOption
                {
                    IsMyth = true,
                    RoleId = m.BaseRoleId,
                    MythSlug = m.Slug,
                    Name = m.Name,
                    Title = MythTitles.TryGetValue(m.Slug, out string t) ? t : $"{seriesFull} · {m.Name}",
                    Series = m.Series,
                    TagText = $"{seriesFull} · 纯外观零数值",
                    Speed = baseRole.BaseSpeed,
                    Bombs = baseRole.BaseBombs,
                    Power = baseRole.BasePower,
                });
            }
        }

        private void Show(byte currentRoleId, string currentMythSlug, Action<byte, string> onConfirmed)
        {
            _onConfirmed = onConfirmed;
            _previewRoleId = currentRoleId > 0 ? currentRoleId : (byte)1;
            _previewMythSlug = currentMythSlug ?? string.Empty;
            _canvasGo.SetActive(true);
            SelectTab(_activeTab);
            RefreshShowcase();
        }

        public void Close()
        {
            if (_canvasGo != null) _canvasGo.SetActive(false);
        }

        private void SelectTab(string tabId)
        {
            _activeTab = tabId;
            for (int i = 0; i < TabSpecs.Length; i++)
            {
                bool active = TabSpecs[i].id == tabId;
                if (_tabImages[i] != null && _spTabSel != null && _spTabNorm != null)
                    _tabImages[i].sprite = active ? _spTabSel : _spTabNorm;
                if (_tabTexts[i] != null)
                    _tabTexts[i].color = active ? new Color(1.00f, 0.94f, 0.72f, 1f) : new Color(0.22f, 0.14f, 0.06f, 1f);
            }
            RebuildGrid();
            if (_scrollRect != null) _scrollRect.verticalNormalizedPosition = 1f;
        }

        private void RebuildGrid()
        {
            UiFactory.ClearChildren(_gridContent);
            foreach (var h in _allHeroes)
            {
                if (_activeTab == "classic" && h.IsMyth) continue;
                if (_activeTab != "all" && _activeTab != "classic" && (!h.IsMyth || h.Series != _activeTab)) continue;

                var opt = h;
                bool isSel = opt.IsMyth
                    ? string.Equals(opt.MythSlug, _previewMythSlug, StringComparison.OrdinalIgnoreCase)
                    : (string.IsNullOrEmpty(_previewMythSlug) && opt.RoleId == _previewRoleId);

                var cardGo = new GameObject($"Hero_{opt.Name}", typeof(RectTransform), typeof(Image), typeof(Button), typeof(PressFeel));
                cardGo.transform.SetParent(_gridContent, false);
                var cImg = cardGo.GetComponent<Image>();
                cImg.sprite = isSel ? (_spCardSel ?? _spCardNorm) : _spCardNorm;
                cImg.color = cImg.sprite != null ? Color.white : (isSel ? new Color(0.86f, 0.98f, 0.90f, 1f) : UiFactory.BgSlateLight);

                cardGo.GetComponent<Button>().onClick.AddListener(() =>
                {
                    _previewRoleId = opt.RoleId;
                    _previewMythSlug = opt.IsMyth ? opt.MythSlug : string.Empty;
                    RefreshShowcase();
                    RebuildGrid();
                });

                // Portrait sprite inside upper region of card (7..171, 7..129)
                var pGo = new GameObject("Portrait", typeof(RectTransform), typeof(Image));
                pGo.transform.SetParent(cardGo.transform, false);
                var pRt = pGo.GetComponent<RectTransform>();
                pRt.anchorMin = new Vector2(0f, 0.23f);
                pRt.anchorMax = new Vector2(1f, 0.95f);
                pRt.offsetMin = new Vector2(10f, 2f);
                pRt.offsetMax = new Vector2(-10f, -4f);
                var pImg = pGo.GetComponent<Image>();
                pImg.preserveAspect = true;
                pImg.raycastTarget = false;
                pImg.sprite = opt.IsMyth
                    ? (_ctx.Art.GetMythPortraitSprite(opt.MythSlug, Color.white) ?? _ctx.Art.GetRolePortraitSprite(opt.RoleId, Color.white))
                    : _ctx.Art.GetRolePortraitSprite(opt.RoleId, Color.white);

                // Name label inside lower cream band
                var nTxt = UiFactory.CreateText(cardGo.transform, opt.Name, 21, new Color(0.20f, 0.13f, 0.06f, 1f), TextAnchor.MiddleCenter, FontStyle.Bold);
                nTxt.font = UiFactory.TitleFont;
                nTxt.rectTransform.anchorMin = new Vector2(0f, 0f);
                nTxt.rectTransform.anchorMax = new Vector2(1f, 0.23f);
                nTxt.rectTransform.offsetMin = new Vector2(6f, 3f);
                nTxt.rectTransform.offsetMax = new Vector2(-6f, -1f);

                if (isSel && _spCheckBadge != null)
                {
                    var chkGo = new GameObject("Check", typeof(RectTransform), typeof(Image));
                    chkGo.transform.SetParent(cardGo.transform, false);
                    var chkRt = chkGo.GetComponent<RectTransform>();
                    chkRt.anchorMin = chkRt.anchorMax = chkRt.pivot = new Vector2(1f, 1f);
                    chkRt.anchoredPosition = new Vector2(-4f, -4f);
                    chkRt.sizeDelta = new Vector2(38f, 38f);
                    var chkImg = chkGo.GetComponent<Image>();
                    chkImg.sprite = _spCheckBadge;
                    chkImg.raycastTarget = false;
                }
            }
        }

        private void RefreshShowcase()
        {
            HeroOption cur = _allHeroes[0];
            foreach (var h in _allHeroes)
            {
                if (!string.IsNullOrEmpty(_previewMythSlug))
                {
                    if (h.IsMyth && string.Equals(h.MythSlug, _previewMythSlug, StringComparison.OrdinalIgnoreCase))
                    {
                        cur = h;
                        break;
                    }
                }
                else if (!h.IsMyth && h.RoleId == _previewRoleId)
                {
                    cur = h;
                    break;
                }
            }

            _showcaseTitle.text = cur.Title;
            _showcaseTag.text = cur.TagText;
            _showcaseFigure.sprite = cur.IsMyth
                ? (_ctx.Art.GetMythFigureSprite(cur.MythSlug) ?? _ctx.Art.GetMythPortraitSprite(cur.MythSlug, Color.white))
                : (_ctx.Art.GetRoleFigureSprite(cur.RoleId) ?? _ctx.Art.GetRolePortraitSprite(cur.RoleId, Color.white));
            _statSpeedText.text = $"速度 {cur.Speed}";
            _statBubbleText.text = $"泡泡 {cur.Bombs}";
            _statPowerText.text = $"威力 {cur.Power}";

            string activeSlug = _ctx.Art.LocalHeroSkinSlug ?? string.Empty;
            bool alreadyEquipped = cur.IsMyth && string.Equals(cur.MythSlug, activeSlug, StringComparison.OrdinalIgnoreCase);
            _confirmBtnText.text = alreadyEquipped ? "已设为出战 ✓" : "设为出战英雄";
        }

        private void ConfirmSelection()
        {
            _ctx.Art.LocalHeroSkinSlug = _previewMythSlug ?? string.Empty;
            _onConfirmed?.Invoke(_previewRoleId, _ctx.Art.LocalHeroSkinSlug);
            Close();
        }
    }
}
