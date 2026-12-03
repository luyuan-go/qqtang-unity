using System;
using Qqtang.Core.Network;
using Qqtang.Core.State;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    public sealed class UiContext
    {
        public QqtangGameApp App;
        public QqtangSessionClient Session;
        public ClientStateStore Store;
        public StaticCatalogs Catalogs;
        public ArtAssetResolver Art;
    }

    /// <summary>
    /// Daoist Xuan-Paper & Imperial Jade 9-Slice UGUI factory.
    /// Automatically applies painted 9-slice sprites from ArtCache/daoist/ui/ (paper_card, window_frame,
    /// title_plaque, primary/secondary buttons, tabs, inputs, checkboxes, sliders) while gracefully falling back
    /// to matching ink-jade colors if local cache hasn't been synced yet.
    /// </summary>
    public static class UiFactory
    {
        public static ArtAssetResolver Art;

        // Daoist Ink-Jade & Warm Xuan-Paper palette (matches qqtang-daoist-remake ui-skin.css)
        public static readonly Color BgInkDeep = new Color(0.08f, 0.17f, 0.16f, 0.98f);        // #142B29 Deep jade atmospheric backdrop
        public static readonly Color BgSlateCard = new Color(0.98f, 0.96f, 0.90f, 0.99f);      // #FAF5E6 Warm Xuan-paper card
        public static readonly Color BgSlateLight = new Color(0.95f, 0.92f, 0.84f, 0.97f);     // #F2EAD6 Subtle inner parchment row
        public static readonly Color BgParchment = new Color(0.99f, 0.96f, 0.90f, 0.99f);      // #FCF6E8 Bright Xuan-paper
        public static readonly Color BgModalBackdrop = new Color(0.04f, 0.09f, 0.09f, 0.74f);
        public static readonly Color BgHudDark = new Color(0.06f, 0.15f, 0.14f, 0.88f);        // Translucent jade glass for in-battle HUD

        public static readonly Color AccentGold = new Color(0.62f, 0.42f, 0.09f, 1f);          // Imperial bronze-gold (high contrast on Xuan-paper)
        public static readonly Color GoldOnDark = new Color(0.99f, 0.85f, 0.42f, 1f);          // Bright gold for dark HUD / banners
        public static readonly Color AccentCeladon = new Color(0.16f, 0.48f, 0.39f, 1f);       // Imperial emerald jade
        public static readonly Color AccentVermilion = new Color(0.76f, 0.25f, 0.17f, 1f);     // Cinnabar seal red
        public static readonly Color AccentDanger = new Color(0.68f, 0.17f, 0.17f, 1f);
        public static readonly Color AccentMuted = new Color(0.84f, 0.79f, 0.68f, 1f);         // Warm parchment secondary

        public static readonly Color TextLight = new Color(0.13f, 0.25f, 0.21f, 1f);           // Deep pine ink (crisp on Xuan-paper)
        public static readonly Color TextSubtle = new Color(0.32f, 0.43f, 0.38f, 1f);          // Soft sage ink (crisp on Xuan-paper)
        public static readonly Color TextInk = new Color(0.13f, 0.25f, 0.21f, 1f);
        public static readonly Color TextOnDark = new Color(1.00f, 0.96f, 0.84f, 1f);          // Warm cream-gold on dark jade/cinnabar buttons & HUD
        public static readonly Color BorderGold = new Color(0.78f, 0.62f, 0.26f, 0.68f);
        public static readonly Color BorderSubtle = new Color(0.68f, 0.58f, 0.36f, 0.35f);

        private static Font _cachedFont;

        public static Font DefaultFont
        {
            get
            {
                if (_cachedFont != null) return _cachedFont;
                try
                {
                    _cachedFont = Font.CreateDynamicFontFromOSFont(
                        new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "SimHei", "Arial" }, 16);
                }
                catch { }
                if (_cachedFont == null)
                    _cachedFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
                if (_cachedFont == null)
                    _cachedFont = Resources.GetBuiltinResource<Font>("Arial.ttf");
                return _cachedFont;
            }
        }

        public static Canvas CreateRootCanvas(string name)
        {
            EnsureEventSystem();
            var go = new GameObject(name);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;

            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1280f, 720f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        private static void EnsureEventSystem()
        {
            if (UnityEngine.Object.FindAnyObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem");
            es.AddComponent<EventSystem>();
            es.AddComponent<StandaloneInputModule>();
        }

        /// <summary>
        /// Adds a full-screen Daoist Spring Festival backdrop behind a root panel with a soft readability veil.
        /// </summary>
        public static void AttachBackdropImage(RectTransform parent, Sprite bgSprite, float scrimAlpha = 0.16f)
        {
            if (parent == null || bgSprite == null) return;
            var rootImg = parent.GetComponent<Image>();
            if (rootImg != null) rootImg.color = new Color(0.08f, 0.17f, 0.16f, 1f);

            var bgGo = new GameObject("SpringBackdrop", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(parent, false);
            bgGo.transform.SetAsFirstSibling();
            var bgRt = bgGo.GetComponent<RectTransform>();
            Stretch(bgRt);
            var bgImg = bgGo.GetComponent<Image>();
            bgImg.sprite = bgSprite;
            bgImg.preserveAspect = false;
            bgImg.color = Color.white;
            bgImg.raycastTarget = false;

            if (scrimAlpha > 0.001f)
            {
                var scrimGo = new GameObject("BackdropScrim", typeof(RectTransform), typeof(Image));
                scrimGo.transform.SetParent(parent, false);
                scrimGo.transform.SetSiblingIndex(1);
                var sRt = scrimGo.GetComponent<RectTransform>();
                Stretch(sRt);
                var sImg = scrimGo.GetComponent<Image>();
                sImg.color = new Color(0.98f, 0.96f, 0.90f, scrimAlpha);
                sImg.raycastTarget = false;
            }
        }

        /// <summary>
        /// Creates a flagship Spring Festival Daoist window shell (gpt-image-2.6-sunburst max window_frame_spring.png)
        /// with a centered jade-gold Taiji plaque header and returns the safe inner content RectTransform.
        /// </summary>
        public static RectTransform CreateSpringShellFrame(Transform parent, string name, Vector2 outerSize, string plaqueTitle, out RectTransform shellRoot)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            shellRoot = go.GetComponent<RectTransform>();
            shellRoot.anchorMin = shellRoot.anchorMax = shellRoot.pivot = new Vector2(0.5f, 0.5f);
            shellRoot.sizeDelta = outerSize;

            var img = go.GetComponent<Image>();
            Sprite springShell = Art?.GetSpringWindowFrameSprite();
            if (springShell != null)
            {
                img.sprite = springShell;
                img.type = Image.Type.Simple;
                img.preserveAspect = false;
                img.color = Color.white;

                if (!string.IsNullOrEmpty(plaqueTitle))
                {
                    var titleText = CreateText(shellRoot, plaqueTitle, 18, GoldOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
                    AddTextShadow(titleText.gameObject, new Color(0.04f, 0.14f, 0.10f, 0.90f));
                    var tRt = titleText.rectTransform;
                    tRt.anchorMin = new Vector2(0.30f, 0.855f);
                    tRt.anchorMax = new Vector2(0.70f, 0.950f);
                    tRt.offsetMin = tRt.offsetMax = Vector2.zero;
                }

                var inner = CreateEmpty(shellRoot, "InnerContent");
                inner.anchorMin = new Vector2(0.085f, 0.085f);
                inner.anchorMax = new Vector2(0.915f, 0.825f);
                inner.offsetMin = inner.offsetMax = Vector2.zero;
                return inner;
            }

            // Fallback to standard 9-slice window frame if spring shell is not cached locally
            Sprite frame = Art?.GetSlicedUiSprite("ui/window_frame", new Vector4(72f, 72f, 72f, 72f));
            if (frame != null)
            {
                img.sprite = frame;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 2.6f;
                img.color = Color.white;
            }
            else
            {
                img.color = BgSlateCard;
                var outline = go.AddComponent<Outline>();
                outline.effectColor = BorderGold;
                outline.effectDistance = new Vector2(2f, -2f);
            }

            var fallbackInner = CreateEmpty(shellRoot, "InnerContent");
            Stretch(fallbackInner, 28f, 24f, 28f, 24f);
            return fallbackInner;
        }

        /// <summary>
        /// Creates a Spring Festival Daoist Xuan-paper seat/role card frame (ui/seat_card_spring.png)
        /// with jade-gold cloud corners, auspicious red silk knots & fortune coins.
        /// </summary>
        public static RectTransform CreateSpringSeatCard(Transform parent, string name)
        {
            Sprite seatSprite = Art?.GetSeatCardSpringSprite();
            if (seatSprite != null)
            {
                var go = new GameObject(name, typeof(RectTransform), typeof(Image));
                go.transform.SetParent(parent, false);
                var img = go.GetComponent<Image>();
                img.sprite = seatSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 3.8f;
                img.color = Color.white;
                return go.GetComponent<RectTransform>();
            }
            return CreatePanel(parent, name, BgSlateLight, BorderSubtle);
        }

        /// <summary>
        /// Skins a Battle HUD bar (TopHudBar / BottomHudBar) with our 9-sliced imperial jade-gold
        /// Spring Festival HUD ribbon (ui/hud_bar_spring.png) while keeping graceful dark-jade fallback.
        /// </summary>
        public static void ApplyHudBarSkin(RectTransform bar)
        {
            if (bar == null || Art == null) return;
            Sprite hudSprite = Art.GetHudBarSpringSprite();
            if (hudSprite == null) return;
            var img = bar.GetComponent<Image>();
            if (img == null) return;
            img.sprite = hudSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 2.8f;
            img.color = Color.white;
            var outline = bar.GetComponent<Outline>();
            if (outline != null) UnityEngine.Object.Destroy(outline);
        }

        /// <summary>
        /// Creates an ornate 9-sliced Daoist jade-and-gold cloud window frame (for modals).
        /// </summary>
        public static RectTransform CreateWindowFrame(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            Sprite frame = Art?.GetSlicedUiSprite("ui/dialog_frame_spring", new Vector4(180f, 180f, 180f, 180f))
                        ?? Art?.GetSlicedUiSprite("ui/window_frame", new Vector4(72f, 72f, 72f, 72f));
            if (frame != null)
            {
                img.sprite = frame;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = frame.texture.width > 1000 ? 4.2f : 2.6f;
                img.color = Color.white;
            }
            else
            {
                img.color = BgSlateCard;
                var outline = go.AddComponent<Outline>();
                outline.effectColor = BorderGold;
                outline.effectDistance = new Vector2(2f, -2f);
            }
            return go.GetComponent<RectTransform>();
        }

        /// <summary>
        /// Creates an ornate imperial jade & gold title plaque header (ui/title_plaque.png).
        /// </summary>
        public static RectTransform CreateTitlePlaque(Transform parent, string title, int fontSize = 18, float height = 40f)
        {
            var go = new GameObject("Plaque_" + title, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            Sprite plaque = Art?.GetSlicedUiSprite("ui/title_plaque", new Vector4(140f, 48f, 140f, 48f));
            if (plaque != null)
            {
                img.sprite = plaque;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 3.2f;
                img.color = Color.white;
            }
            else
            {
                img.color = AccentCeladon;
            }

            var txt = CreateText(go.transform, title, fontSize, TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            Stretch(txt.rectTransform, 28f, 4f, 28f, 4f);
            AddTextShadow(txt.gameObject, new Color(0.06f, 0.18f, 0.14f, 0.85f));
            SetLayout(go, prefH: height);
            return go.GetComponent<RectTransform>();
        }

        public static RectTransform CreatePanel(Transform parent, string name, Color bg, Color? border = null)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();

            bool isMainPaperCard = IsNearly(bg, BgSlateCard) || IsNearly(bg, BgParchment);
            bool isModalGoldCard = isMainPaperCard && border.HasValue && IsNearly(border.Value, AccentGold);
            bool isSubPaperRow = IsNearly(bg, BgSlateLight);

            if (isModalGoldCard && Art != null)
            {
                Sprite win = Art.GetSlicedUiSprite("ui/window_frame", new Vector4(72f, 72f, 72f, 72f));
                if (win != null)
                {
                    img.sprite = win;
                    img.type = Image.Type.Sliced;
                    img.pixelsPerUnitMultiplier = 2.8f;
                    img.color = Color.white;
                    return go.GetComponent<RectTransform>();
                }
            }

            if ((isMainPaperCard || isSubPaperRow) && Art != null)
            {
                Sprite card = Art.GetSlicedUiSprite("ui/paper_card", new Vector4(72f, 72f, 72f, 72f));
                if (card != null)
                {
                    img.sprite = card;
                    img.type = Image.Type.Sliced;
                    img.pixelsPerUnitMultiplier = isSubPaperRow ? 5.2f : 3.6f;
                    img.color = isSubPaperRow ? new Color(0.98f, 0.96f, 0.91f, 1f) : Color.white;
                    return go.GetComponent<RectTransform>();
                }
            }

            img.color = bg;
            if (border.HasValue)
            {
                var outline = go.AddComponent<Outline>();
                outline.effectColor = border.Value;
                outline.effectDistance = new Vector2(1.2f, -1.2f);
            }
            return go.GetComponent<RectTransform>();
        }

        public static RectTransform CreateEmpty(Transform parent, string name)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return go.GetComponent<RectTransform>();
        }

        public static void Stretch(RectTransform rt, float left = 0f, float bottom = 0f, float right = 0f, float top = 0f)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
        }

        public static Text CreateText(Transform parent, string content, int fontSize, Color? color, FontStyle style) =>
            CreateText(parent, content, fontSize, color, TextAnchor.MiddleLeft, style);

        public static Text CreateText(
            Transform parent, string content, int fontSize = 15, Color? color = null,
            TextAnchor align = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var txt = go.GetComponent<Text>();
            txt.font = DefaultFont;
            txt.text = content ?? string.Empty;
            txt.fontSize = fontSize;
            txt.color = color ?? TextLight;
            txt.alignment = align;
            txt.fontStyle = style;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            txt.raycastTarget = false;
            return txt;
        }

        public static Button CreateTabButton(Transform parent, string label, string iconKey, Action onClick, float width = 104f, float height = 38f)
        {
            var go = new GameObject("Tab_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            Sprite tabNorm = Art?.GetSlicedUiSprite("ui/controls/tab_normal", new Vector4(52f, 30f, 52f, 30f));
            if (tabNorm != null)
            {
                img.sprite = tabNorm;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 2.4f;
                img.color = Color.white;
            }
            else
            {
                img.color = AccentMuted;
            }

            var btn = go.GetComponent<Button>();
            if (onClick != null) btn.onClick.AddListener(() => onClick());

            AddHLayout(go, 4f, 10, 4, TextAnchor.MiddleCenter);
            Sprite icon = !string.IsNullOrEmpty(iconKey) ? Art?.GetUiIconSprite(iconKey) : null;
            if (icon != null)
            {
                var iGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iGo.transform.SetParent(go.transform, false);
                var iImg = iGo.GetComponent<Image>();
                iImg.sprite = icon;
                iImg.preserveAspect = true;
                iImg.raycastTarget = false;
                SetLayout(iGo, prefW: 20f, prefH: 20f);
            }

            var txt = CreateText(go.transform, label, 13, TextInk, TextAnchor.MiddleCenter, FontStyle.Bold);
            SetLayout(txt.gameObject, flexW: 1f, prefH: height - 8f);

            var le = go.AddComponent<LayoutElement>();
            if (width > 0f) { le.preferredWidth = width; le.minWidth = width; }
            if (height > 0f) { le.preferredHeight = height; le.minHeight = height; }
            return btn;
        }

        public static void ApplyTabVisual(Button btn, bool active)
        {
            if (btn == null) return;
            var img = btn.GetComponent<Image>();
            if (img != null && Art != null)
            {
                Sprite sp = Art.GetSlicedUiSprite(active ? "ui/controls/tab_active" : "ui/controls/tab_normal", new Vector4(52f, 30f, 52f, 30f));
                if (sp != null)
                {
                    img.sprite = sp;
                    img.type = Image.Type.Sliced;
                    img.pixelsPerUnitMultiplier = 2.4f;
                    img.color = Color.white;
                }
                else
                {
                    img.color = active ? AccentCeladon : AccentMuted;
                }
            }
            var txt = btn.GetComponentInChildren<Text>();
            if (txt != null)
                txt.color = active ? TextOnDark : TextInk;
        }

        public static Button CreateButton(
            Transform parent, string label, Action onClick, Color? bg = null,
            Color? textColor = null, int fontSize = 14, float width = -1f, float height = 34f)
        {
            Color baseColor = bg ?? AccentCeladon;
            bool isSecondary = IsNearly(baseColor, AccentMuted);
            bool isVermilion = IsNearly(baseColor, AccentVermilion);
            bool isDanger = IsNearly(baseColor, AccentDanger);
            bool isGold = IsNearly(baseColor, AccentGold);
            bool isCeladon = IsNearly(baseColor, AccentCeladon);

            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();

            bool skinned = false;
            Color resolvedTextColor = textColor ?? TextOnDark;

            if (Art != null)
            {
                if (isSecondary)
                {
                    Sprite sNorm = Art.GetSlicedUiSprite("ui/controls/secondary_normal", new Vector4(52f, 30f, 52f, 30f));
                    Sprite sHov = Art.GetSlicedUiSprite("ui/controls/secondary_hover", new Vector4(52f, 30f, 52f, 30f));
                    if (sNorm != null)
                    {
                        img.sprite = sNorm;
                        img.type = Image.Type.Sliced;
                        img.pixelsPerUnitMultiplier = height < 30f ? 3.2f : 2.5f;
                        img.color = Color.white;
                        if (sHov != null)
                        {
                            btn.transition = Selectable.Transition.SpriteSwap;
                            btn.spriteState = new SpriteState { highlightedSprite = sHov, pressedSprite = sHov, selectedSprite = sNorm };
                        }
                        resolvedTextColor = textColor ?? TextInk;
                        skinned = true;
                    }
                }
                else if (isVermilion)
                {
                    Sprite spSpring = Art.GetPrimarySpringButtonSprite();
                    if (spSpring != null)
                    {
                        img.sprite = spSpring;
                        img.type = Image.Type.Sliced;
                        img.pixelsPerUnitMultiplier = height < 30f ? 6.2f : (height >= 42f ? 4.4f : 5.4f);
                        img.color = Color.white;
                        btn.transition = Selectable.Transition.ColorTint;
                        var cb = btn.colors;
                        cb.normalColor = Color.white;
                        cb.highlightedColor = new Color(1.00f, 0.94f, 0.88f, 1f);
                        cb.pressedColor = new Color(0.84f, 0.78f, 0.74f, 1f);
                        cb.selectedColor = Color.white;
                        cb.disabledColor = new Color(0.68f, 0.65f, 0.62f, 0.75f);
                        btn.colors = cb;
                        resolvedTextColor = textColor ?? TextOnDark;
                        skinned = true;
                    }
                }

                if (!skinned && (isCeladon || isVermilion || isDanger || isGold))
                {
                    Sprite pNorm = Art.GetSlicedUiSprite("ui/primary_normal", new Vector4(100f, 30f, 100f, 30f));
                    Sprite pHov = Art.GetSlicedUiSprite("ui/primary_hover", new Vector4(100f, 30f, 100f, 30f));
                    Sprite pPre = Art.GetSlicedUiSprite("ui/primary_pressed", new Vector4(100f, 30f, 100f, 30f));
                    if (pNorm != null)
                    {
                        img.sprite = pNorm;
                        img.type = Image.Type.Sliced;
                        img.pixelsPerUnitMultiplier = height < 30f ? 4.0f : (height >= 42f ? 2.6f : 3.2f);
                        if (isCeladon) img.color = Color.white;
                        else if (isVermilion) img.color = new Color(1.00f, 0.72f, 0.62f, 1f);
                        else if (isDanger) img.color = new Color(0.95f, 0.56f, 0.54f, 1f);
                        else img.color = new Color(1.00f, 0.90f, 0.62f, 1f);

                        if (pHov != null && pPre != null)
                        {
                            btn.transition = Selectable.Transition.SpriteSwap;
                            btn.spriteState = new SpriteState { highlightedSprite = pHov, pressedSprite = pPre, selectedSprite = pNorm };
                        }
                        resolvedTextColor = isGold ? TextOnDark : (textColor ?? TextOnDark);
                        skinned = true;
                    }
                }
            }

            if (!skinned)
            {
                img.color = baseColor;
                var outline = go.AddComponent<Outline>();
                outline.effectColor = new Color(1f, 1f, 1f, 0.20f);
                outline.effectDistance = new Vector2(1f, -1f);
                var colors = btn.colors;
                colors.normalColor = Color.white;
                colors.highlightedColor = new Color(1.12f, 1.12f, 1.12f, 1f);
                colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
                colors.disabledColor = new Color(0.55f, 0.55f, 0.55f, 0.65f);
                btn.colors = colors;
                if (isSecondary && !textColor.HasValue) resolvedTextColor = TextInk;
            }

            if (onClick != null) btn.onClick.AddListener(() => onClick());

            var txt = CreateText(go.transform, label, fontSize, resolvedTextColor, TextAnchor.MiddleCenter, FontStyle.Bold);
            Stretch(txt.rectTransform, 8f, 2f, 8f, 2f);
            if (!isSecondary)
                AddTextShadow(txt.gameObject, new Color(0.05f, 0.16f, 0.12f, 0.78f));

            var le = go.AddComponent<LayoutElement>();
            if (width > 0f) { le.preferredWidth = width; le.minWidth = width; }
            if (height > 0f) { le.preferredHeight = height; le.minHeight = height; }
            return btn;
        }

        public static InputField CreateInputField(
            Transform parent, string placeholder, string initialValue = "",
            float width = -1f, float height = 34f, bool password = false)
        {
            var go = new GameObject("Input", typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();

            Sprite inpSprite = Art?.GetSlicedUiSprite("ui/controls/input_normal", new Vector4(40f, 38f, 40f, 38f));
            if (inpSprite != null)
            {
                img.sprite = inpSprite;
                img.type = Image.Type.Sliced;
                img.pixelsPerUnitMultiplier = 2.8f;
                img.color = Color.white;
            }
            else
            {
                img.color = new Color(0.99f, 0.97f, 0.92f, 1f);
                var outline = go.AddComponent<Outline>();
                outline.effectColor = BorderGold;
                outline.effectDistance = new Vector2(1f, -1f);
            }

            var textComp = CreateText(go.transform, initialValue, 14, TextInk, TextAnchor.MiddleLeft);
            textComp.supportRichText = false;
            Stretch(textComp.rectTransform, 10f, 3f, 10f, 3f);

            var phComp = CreateText(go.transform, placeholder, 13, new Color(0.45f, 0.54f, 0.49f, 0.85f), TextAnchor.MiddleLeft, FontStyle.Italic);
            Stretch(phComp.rectTransform, 10f, 3f, 10f, 3f);

            var input = go.GetComponent<InputField>();
            input.textComponent = textComp;
            input.placeholder = phComp;
            input.text = initialValue ?? string.Empty;
            input.caretColor = AccentCeladon;
            input.selectionColor = new Color(0.20f, 0.55f, 0.45f, 0.30f);
            if (password) input.contentType = InputField.ContentType.Password;

            var le = go.AddComponent<LayoutElement>();
            if (width > 0f) { le.preferredWidth = width; le.minWidth = width; }
            else le.flexibleWidth = 1f;
            if (height > 0f) { le.preferredHeight = height; le.minHeight = height; }
            return input;
        }

        public static Toggle CreateToggle(Transform parent, string label, bool initialValue, Action<bool> onChanged = null, float height = 28f)
        {
            var go = new GameObject("Toggle_" + label, typeof(RectTransform), typeof(Toggle), typeof(HorizontalLayoutGroup));
            go.transform.SetParent(parent, false);
            var h = go.GetComponent<HorizontalLayoutGroup>();
            h.spacing = 6f;
            h.childAlignment = TextAnchor.MiddleLeft;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;

            var boxGo = new GameObject("Box", typeof(RectTransform), typeof(Image));
            boxGo.transform.SetParent(go.transform, false);
            var boxImg = boxGo.GetComponent<Image>();
            Sprite cbOff = Art?.GetUiIconSprite("ui/controls/checkbox_off");
            Sprite cbOn = Art?.GetUiIconSprite("ui/controls/checkbox_on");
            if (cbOff != null)
            {
                boxImg.sprite = cbOff;
                boxImg.preserveAspect = true;
                boxImg.color = Color.white;
            }
            else
            {
                boxImg.color = new Color(0.96f, 0.93f, 0.84f, 1f);
                var outline = boxGo.AddComponent<Outline>();
                outline.effectColor = BorderGold;
            }
            var boxLe = boxGo.AddComponent<LayoutElement>();
            boxLe.preferredWidth = 22f;
            boxLe.preferredHeight = 22f;

            var checkGo = new GameObject("Check", typeof(RectTransform), typeof(Image));
            checkGo.transform.SetParent(boxGo.transform, false);
            var checkRt = checkGo.GetComponent<RectTransform>();
            var checkImg = checkGo.GetComponent<Image>();
            if (cbOn != null)
            {
                Stretch(checkRt);
                checkImg.sprite = cbOn;
                checkImg.preserveAspect = true;
                checkImg.color = Color.white;
            }
            else
            {
                Stretch(checkRt, 4f, 4f, 4f, 4f);
                checkImg.color = AccentCeladon;
            }

            var txt = CreateText(go.transform, label, 14, TextLight, TextAnchor.MiddleLeft);
            var txtLe = txt.gameObject.AddComponent<LayoutElement>();
            txtLe.flexibleWidth = 1f;
            txtLe.preferredHeight = height;

            var toggle = go.GetComponent<Toggle>();
            toggle.targetGraphic = boxImg;
            toggle.graphic = checkImg;
            toggle.isOn = initialValue;
            if (onChanged != null) toggle.onValueChanged.AddListener(v => onChanged(v));

            var le = go.AddComponent<LayoutElement>();
            le.preferredHeight = height;
            return toggle;
        }

        public static Slider CreateSlider(
            Transform parent, string label, float min, float max, float initialValue,
            Action<float> onChanged = null, float height = 30f)
        {
            var row = CreateEmpty(parent, "Slider_" + label);
            AddHLayout(row.gameObject, 8f, 0, 0);
            SetLayout(row.gameObject, prefH: height);

            var lbl = CreateText(row, label, 13, TextLight, TextAnchor.MiddleLeft, FontStyle.Bold);
            SetLayout(lbl.gameObject, prefW: 96f, prefH: height);

            var sliderGo = new GameObject("Slider", typeof(RectTransform), typeof(Slider));
            sliderGo.transform.SetParent(row, false);
            SetLayout(sliderGo, flexW: 1f, prefH: 22f);

            var bgGo = new GameObject("Background", typeof(RectTransform), typeof(Image));
            bgGo.transform.SetParent(sliderGo.transform, false);
            var bg = bgGo.GetComponent<RectTransform>();
            bg.anchorMin = new Vector2(0f, 0.28f);
            bg.anchorMax = new Vector2(1f, 0.72f);
            bg.offsetMin = bg.offsetMax = Vector2.zero;
            var bgImg = bgGo.GetComponent<Image>();
            Sprite trackSp = Art?.GetUiIconSprite("ui/controls/slider_track");
            if (trackSp != null) { bgImg.sprite = trackSp; bgImg.color = Color.white; }
            else { bgImg.color = new Color(0.84f, 0.79f, 0.67f, 1f); }

            var fillArea = CreateEmpty(sliderGo.transform, "FillArea");
            Stretch(fillArea, 4f, 0f, 4f, 0f);
            var fill = CreatePanel(fillArea, "Fill", AccentCeladon);
            fill.anchorMin = new Vector2(0f, 0.34f);
            fill.anchorMax = new Vector2(1f, 0.66f);
            fill.offsetMin = fill.offsetMax = Vector2.zero;

            var handleArea = CreateEmpty(sliderGo.transform, "HandleArea");
            Stretch(handleArea, 8f, 0f, 8f, 0f);
            var handleGo = new GameObject("Handle", typeof(RectTransform), typeof(Image));
            handleGo.transform.SetParent(handleArea, false);
            var handle = handleGo.GetComponent<RectTransform>();
            handle.sizeDelta = new Vector2(22f, 22f);
            var hImg = handleGo.GetComponent<Image>();
            Sprite knobSp = Art?.GetUiIconSprite("ui/controls/slider_knob");
            if (knobSp != null) { hImg.sprite = knobSp; hImg.preserveAspect = true; hImg.color = Color.white; }
            else { hImg.color = AccentGold; }

            var valTxt = CreateText(row, $"{Mathf.RoundToInt(initialValue * 100f)}%", 12, AccentGold, TextAnchor.MiddleRight, FontStyle.Bold);
            SetLayout(valTxt.gameObject, prefW: 46f, prefH: height);

            var slider = sliderGo.GetComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle;
            slider.targetGraphic = hImg;
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = Mathf.Clamp(initialValue, min, max);
            slider.onValueChanged.AddListener(v =>
            {
                valTxt.text = $"{Mathf.RoundToInt(v * 100f)}%";
                onChanged?.Invoke(v);
            });
            return slider;
        }

        public static RectTransform CreateScrollView(Transform parent, string name, out RectTransform content, Color? bg = null, float spacing = 6f)
        {
            var root = CreatePanel(parent, name, bg ?? new Color(0.92f, 0.88f, 0.79f, 0.72f), BorderSubtle);
            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.scrollSensitivity = 28f;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = CreatePanel(root, "Viewport", new Color(1f, 1f, 1f, 0.01f));
            Stretch(viewport, 4f, 4f, 4f, 4f);
            viewport.gameObject.AddComponent<RectMask2D>();

            var contentGo = new GameObject("Content", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(viewport, false);
            content = contentGo.GetComponent<RectTransform>();
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = Vector2.zero;
            content.offsetMax = Vector2.zero;

            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = spacing;
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.childControlWidth = true;
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            var fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport;
            scroll.content = content;
            return root;
        }

        public static HorizontalLayoutGroup AddHLayout(GameObject go, float spacing = 8f, int padH = 8, int padV = 6, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var h = go.AddComponent<HorizontalLayoutGroup>();
            h.spacing = spacing;
            h.padding = new RectOffset(padH, padH, padV, padV);
            h.childAlignment = align;
            h.childControlWidth = true;
            h.childControlHeight = true;
            h.childForceExpandWidth = false;
            h.childForceExpandHeight = false;
            return h;
        }

        public static VerticalLayoutGroup AddVLayout(GameObject go, float spacing = 8f, int padH = 10, int padV = 10)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            v.spacing = spacing;
            v.padding = new RectOffset(padH, padH, padV, padV);
            v.childControlWidth = true;
            v.childControlHeight = true;
            v.childForceExpandWidth = true;
            v.childForceExpandHeight = false;
            return v;
        }

        public static LayoutElement SetLayout(GameObject go, float prefW = -1f, float prefH = -1f, float flexW = -1f, float flexH = -1f)
        {
            var le = go.GetComponent<LayoutElement>() ?? go.AddComponent<LayoutElement>();
            if (prefW >= 0f) { le.preferredWidth = prefW; le.minWidth = prefW; }
            if (prefH >= 0f) { le.preferredHeight = prefH; le.minHeight = prefH; }
            if (flexW >= 0f) le.flexibleWidth = flexW;
            if (flexH >= 0f) le.flexibleHeight = flexH;
            return le;
        }

        public static void AddTextShadow(GameObject go, Color color)
        {
            var sh = go.GetComponent<Shadow>() ?? go.AddComponent<Shadow>();
            sh.effectColor = color;
            sh.effectDistance = new Vector2(1f, -1f);
        }

        public static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
                UnityEngine.Object.Destroy(parent.GetChild(i).gameObject);
        }

        public static Color TeamBadgeColor(byte teamId)
        {
            switch (teamId)
            {
                case 1: return new Color(0.82f, 0.24f, 0.22f, 1f);
                case 2: return new Color(0.18f, 0.48f, 0.82f, 1f);
                case 3: return new Color(0.18f, 0.60f, 0.38f, 1f);
                case 4: return new Color(0.80f, 0.58f, 0.12f, 1f);
                case 5: return new Color(0.60f, 0.30f, 0.74f, 1f);
                case 6: return new Color(0.14f, 0.58f, 0.64f, 1f);
                default: return new Color(0.42f, 0.48f, 0.50f, 1f);
            }
        }

        private static bool IsNearly(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.04f && Mathf.Abs(a.g - b.g) < 0.04f && Mathf.Abs(a.b - b.b) < 0.04f;
    }
}
