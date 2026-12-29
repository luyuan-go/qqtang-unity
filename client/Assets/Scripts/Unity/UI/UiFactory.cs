using System;
using System.Collections.Generic;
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
    /// The one place that turns the interface art into controls. The pictures come from ArtCache/daoist/ui/v3 (painted
    /// from one set of key pictures, cut by scripts/export-ui-v3.py in the art repository). Without them every control
    /// still works, in flat matching colours.
    /// One rule for buttons on every screen: red = the main action (one per screen), jade = the second one, cream = the
    /// rest, gold = pay, red writing on cream = something that cannot be undone.
    /// </summary>
    public static class UiFactory
    {
        public static ArtAssetResolver Art;

        public static readonly Color BgInkDeep = new Color(0.08f, 0.17f, 0.16f, 0.98f);
        public static readonly Color BgSlateCard = new Color(1.00f, 0.97f, 0.91f, 0.99f);      // big paper window
        public static readonly Color BgSlateLight = new Color(0.97f, 0.93f, 0.84f, 0.97f);     // card inside a window
        public static readonly Color BgModalBackdrop = new Color(0.03f, 0.08f, 0.08f, 0.66f);
        public static readonly Color BgHudDark = new Color(0.05f, 0.24f, 0.19f, 0.94f);

        public static readonly Color AccentGold = new Color(0.60f, 0.40f, 0.05f, 1f);          // golden writing on paper; as a button colour: pay
        public static readonly Color GoldOnDark = new Color(1.00f, 0.88f, 0.52f, 1f);
        public static readonly Color AccentCeladon = new Color(0.07f, 0.47f, 0.35f, 1f);
        public static readonly Color AccentVermilion = new Color(0.79f, 0.20f, 0.13f, 1f);
        public static readonly Color AccentDanger = new Color(0.62f, 0.14f, 0.20f, 1f);
        public static readonly Color AccentMuted = new Color(0.90f, 0.85f, 0.74f, 1f);

        public static readonly Color TextInk = new Color(0.12f, 0.26f, 0.21f, 1f);
        public static readonly Color TextLight = TextInk;
        public static readonly Color TextSubtle = new Color(0.36f, 0.42f, 0.36f, 1f);
        public static readonly Color TextOnDark = new Color(1.00f, 0.97f, 0.88f, 1f);
        public static readonly Color BorderGold = new Color(0.80f, 0.62f, 0.26f, 0.75f);
        public static readonly Color LineSoft = new Color(0.62f, 0.50f, 0.26f, 0.26f);
        public static readonly Color BorderSubtle = LineSoft;

        // Labels: one colour per kind of match, the same on every screen.
        public static readonly Color TagRed = new Color(0.88f, 0.31f, 0.24f, 1f);
        public static readonly Color TagBlue = new Color(0.20f, 0.50f, 0.85f, 1f);
        public static readonly Color TagGreen = new Color(0.22f, 0.62f, 0.32f, 1f);
        public static readonly Color TagPurple = new Color(0.56f, 0.35f, 0.80f, 1f);
        public static readonly Color TagOrange = new Color(0.90f, 0.50f, 0.12f, 1f);
        public static readonly Color TagPink = new Color(0.88f, 0.36f, 0.56f, 1f);
        public static readonly Color TagGrey = new Color(0.52f, 0.55f, 0.52f, 1f);

        private static Font _bodyFont, _titleFont;

        /// <summary>Rounded Noto Sans SC (free licence), put into Resources/Fonts by tools/prepare-art-cache.py.</summary>
        public static Font DefaultFont => _bodyFont != null ? _bodyFont : _bodyFont = LoadFont("Fonts/LingHuRound-Medium");
        public static Font TitleFont => _titleFont != null ? _titleFont : _titleFont = LoadFont("Fonts/LingHuRound-Heavy");

        private static Font LoadFont(string resource)
        {
            var font = Resources.Load<Font>(resource);
            if (font != null) return font;
            try
            {
                font = Font.CreateDynamicFontFromOSFont(
                    new[] { "Microsoft YaHei", "PingFang SC", "Noto Sans CJK SC", "SimHei", "Arial" }, 16);
            }
            catch (Exception)
            {
                // No system fonts on this platform.
            }
            return font != null ? font : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        }

        // ---------------------------------------------------------------- canvas, layout, placing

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
            scaler.matchWidthOrHeight = 1f;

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

        /// <summary>Fixes a control of a given size to one point of its parent; (0,1) is the top left corner.</summary>
        public static RectTransform Place(RectTransform rt, float anchorX, float anchorY, float x, float y, float width, float height)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(anchorX, anchorY);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(width, height);
            return rt;
        }

        public static RectTransform Place(Component control, float anchorX, float anchorY, float x, float y, float width, float height) =>
            Place((RectTransform)control.transform, anchorX, anchorY, x, y, width, height);

        public static HorizontalLayoutGroup AddHLayout(GameObject go, float spacing = 8f, int padH = 8, int padV = 6, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var h = go.AddComponent<HorizontalLayoutGroup>();
            SetUp(h, spacing, padH, padV, align);
            h.childForceExpandWidth = false;
            return h;
        }

        public static VerticalLayoutGroup AddVLayout(GameObject go, float spacing = 8f, int padH = 10, int padV = 10, TextAnchor align = TextAnchor.UpperLeft)
        {
            var v = go.AddComponent<VerticalLayoutGroup>();
            SetUp(v, spacing, padH, padV, align);
            v.childForceExpandWidth = true;
            return v;
        }

        private static void SetUp(HorizontalOrVerticalLayoutGroup group, float spacing, int padH, int padV, TextAnchor align)
        {
            group.spacing = spacing;
            group.padding = new RectOffset(padH, padH, padV, padV);
            group.childAlignment = align;
            group.childControlWidth = true;
            group.childControlHeight = true;
            group.childForceExpandHeight = false;
        }

        /// <summary>A row of a vertical layout, laid out from left to right.</summary>
        public static RectTransform CreateRow(Transform parent, string name, float height, float spacing = 8f, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var row = CreateEmpty(parent, name);
            AddHLayout(row.gameObject, spacing, 0, 0, align);
            SetLayout(row.gameObject, prefH: height);
            return row;
        }

        public static LayoutElement SetLayout(GameObject go, float prefW = -1f, float prefH = -1f, float flexW = -1f, float flexH = -1f)
        {
            if (!go.TryGetComponent(out LayoutElement le)) le = go.AddComponent<LayoutElement>();
            if (prefW >= 0f) { le.preferredWidth = prefW; le.minWidth = prefW; }
            if (prefH >= 0f) { le.preferredHeight = prefH; le.minHeight = prefH; }
            if (flexW >= 0f) le.flexibleWidth = flexW;
            if (flexH >= 0f) le.flexibleHeight = flexH;
            return le;
        }

        public static void ClearChildren(Transform parent)
        {
            for (int i = parent.childCount - 1; i >= 0; i--)
            {
                var child = parent.GetChild(i).gameObject;
                child.SetActive(false); // Destroy waits for the end of the frame; until then the old rows must not take up room
                UnityEngine.Object.Destroy(child);
            }
        }

        // ---------------------------------------------------------------- pictures

        /// <summary>Gives an image one of the painted parts of ui/v3, or the flat colour when the art is not there.</summary>
        public static Image Dress(Image img, string skin, Color fallback, Color? tint = null)
        {
            if (Art == null || !Art.TryGetUiSkin(skin, out UiSkin look))
            {
                img.sprite = null;
                img.color = tint ?? fallback;
                return img;
            }
            img.sprite = look.Sprite;
            bool hasBorder = look.Sprite != null && look.Sprite.border.sqrMagnitude > 0f;
            img.type = hasBorder ? Image.Type.Sliced : Image.Type.Simple;
            img.color = tint ?? Color.white;
            if (look.FitHeight || look.FitWidth)
            {
                if (!img.TryGetComponent(out SliceFitter fitter)) fitter = img.gameObject.AddComponent<SliceFitter>();
                fitter.ByWidth = look.FitWidth;
                fitter.Fit();
            }
            else
            {
                img.pixelsPerUnitMultiplier = look.PixelsPerUnit;
            }
            return img;
        }

        public static RectTransform CreateSkinned(Transform parent, string name, string skin, Color fallback, Color? tint = null, bool blocksClicks = false)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            img.raycastTarget = blocksClicks;
            Dress(img, skin, fallback, tint);
            return go.GetComponent<RectTransform>();
        }

        public static Image CreatePicture(Transform parent, string name, Sprite sprite, float width = -1f, float height = -1f)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            SetPicture(img, sprite);
            img.preserveAspect = true;
            img.raycastTarget = false;
            if (width >= 0f || height >= 0f) SetLayout(go, width, height);
            return img;
        }

        /// <summary>An image without a picture would be a white box, so it is switched off instead.</summary>
        public static void SetPicture(Image img, Sprite sprite)
        {
            img.sprite = sprite;
            img.enabled = sprite != null;
        }

        public static Sprite Icon(string name) => Art?.GetUiIconSprite("ui/v3/icons/" + name);

        public static Image CreateIcon(Transform parent, string icon, float size) => CreatePicture(parent, "Icon_" + icon, Icon(icon), size, size);

        /// <summary>A full-screen picture that is cropped, never squeezed, whatever the shape of the screen.</summary>
        public static void AttachBackdropImage(RectTransform parent, Sprite bgSprite, float scrimAlpha = 0f)
        {
            if (parent == null || bgSprite == null) return;
            if (parent.TryGetComponent(out Image rootImg)) rootImg.color = BgInkDeep;

            var img = CreatePicture(parent, "Backdrop", bgSprite);
            img.transform.SetAsFirstSibling();
            img.preserveAspect = false;
            img.color = Color.Lerp(Color.white, Color.black, scrimAlpha);
            var fit = img.gameObject.AddComponent<AspectRatioFitter>();
            fit.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fit.aspectRatio = bgSprite.rect.width / Mathf.Max(1f, bgSprite.rect.height);
        }

        // ---------------------------------------------------------------- panels

        /// <summary>BgSlateCard is the big paper window with cloud corners, BgSlateLight the card inside one; any other colour stays flat.</summary>
        public static RectTransform CreatePanel(Transform parent, string name, Color bg, Color? border = null)
        {
            string skin = IsNearly(bg, BgSlateCard) ? "window" : IsNearly(bg, BgSlateLight) ? "card" : IsNearly(bg, BgHudDark) ? "capsule_dark" : null;
            if (skin != null)
            {
                var skinned = CreateSkinned(parent, name, skin, bg, blocksClicks: true);
                if (skin == "window" || skin == "card")
                    AttachContactShadow(skinned.GetComponent<Image>(), skin == "window" ? -4.5f : -2.2f, skin == "window" ? 0.22f : 0.14f, jadeShadow: skin == "window");
                return skinned;
            }

            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            go.GetComponent<Image>().color = bg;
            if (border.HasValue)
            {
                var outline = go.AddComponent<Outline>();
                outline.effectColor = border.Value;
                outline.effectDistance = new Vector2(1.2f, -1.2f);
            }
            return go.GetComponent<RectTransform>();
        }

        /// <summary>A paper window with its title on a jade plaque across the upper edge. The body starts below the plaque.</summary>
        public static RectTransform CreateWindow(Transform parent, string name, string title, out RectTransform body, out Text titleText)
        {
            var window = CreatePanel(parent, name, BgSlateCard);
            var well = CreateSkinned(window, "InnerChamberWell", "card", new Color(0.945f, 0.914f, 0.848f, 0.52f), new Color(0.955f, 0.925f, 0.862f, 0.52f), blocksClicks: false);
            Stretch(well, 18f, 16f, 18f, 30f);
            var plaque = CreateSkinned(window, "Plaque", "plaque", AccentCeladon);
            Place(plaque, 0.5f, 1f, 0f, 22f, 260f, 50f);
            plaque.pivot = new Vector2(0.5f, 1f);
            AttachContactShadow(plaque.GetComponent<Image>(), -3f, 0.24f, jadeShadow: true);
            titleText = CreateText(plaque, title, 21, TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            Stretch(titleText.rectTransform, 44f, 2f, 44f, 0f);
            AddTextOutlineAndShadow(titleText, new Color(0.02f, 0.15f, 0.10f, 0.88f), new Color(0.01f, 0.10f, 0.06f, 0.82f));
            body = CreateEmpty(window, "Body");
            Stretch(body, 22f, 20f, 22f, 36f);
            return window;
        }

        public static RectTransform CreateWindow(Transform parent, string name, string title, out RectTransform body) =>
            CreateWindow(parent, name, title, out body, out _);

        /// <summary>A window in the middle of a darkened screen, closed by its round button. Starts hidden.</summary>
        public static RectTransform CreateModal(Transform parent, string name, string title, float width, float height, out RectTransform body, out Text titleText, Action onClose = null)
        {
            var root = CreatePanel(parent, name, BgModalBackdrop);
            Stretch(root);
            var window = CreateWindow(root, "Window", title, out body, out titleText);
            Place(window, 0.5f, 0.5f, 0f, -8f, width, height);
            var close = CreateIconButton(window, "close", onClose ?? (() => root.gameObject.SetActive(false)), 44f, "disc_red");
            Place(close, 1f, 1f, 12f, 12f, 44f, 44f);
            root.gameObject.SetActive(false);
            return root;
        }

        public static RectTransform CreateModal(Transform parent, string name, string title, float width, float height, out RectTransform body, Action onClose = null) =>
            CreateModal(parent, name, title, width, height, out body, out _, onClose);

        /// <summary>A thin line between rows.</summary>
        public static void CreateLine(Transform parent)
        {
            var line = CreatePanel(parent, "Line", LineSoft);
            line.GetComponent<Image>().raycastTarget = false;
            SetLayout(line.gameObject, prefH: 1.2f);
        }

        // ---------------------------------------------------------------- writing

        public static Text CreateText(Transform parent, string content, int fontSize, Color? color, FontStyle style) =>
            CreateText(parent, content, fontSize, color, TextAnchor.MiddleLeft, style);

        public static Text CreateText(
            Transform parent, string content, int fontSize = 16, Color? color = null,
            TextAnchor align = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Normal)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var txt = go.GetComponent<Text>();
            txt.font = style == FontStyle.Bold ? TitleFont : DefaultFont; // a real heavy cut, not a smeared one
            txt.text = content ?? string.Empty;
            txt.fontSize = fontSize;
            txt.color = color ?? TextInk;
            txt.alignment = align;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            txt.raycastTarget = false;
            return txt;
        }

        /// <summary>One line that gets smaller rather than being cut off: names, titles and numbers of any length.</summary>
        public static Text CreateLabel(Transform parent, string content, int fontSize, Color? color = null, TextAnchor align = TextAnchor.MiddleLeft, FontStyle style = FontStyle.Bold)
        {
            var txt = CreateText(parent, content, fontSize, color, align, style);
            txt.resizeTextForBestFit = true;
            txt.resizeTextMaxSize = fontSize;
            txt.resizeTextMinSize = Mathf.Min(fontSize, 11);
            return txt;
        }

        public static void AddTextShadow(GameObject go, Color color)
        {
            if (!go.TryGetComponent(out Shadow sh)) sh = go.AddComponent<Shadow>();
            sh.effectColor = color;
            sh.effectDistance = new Vector2(1f, -1f);
        }

        private static void Shade(Text text, Color color)
        {
            AddTextShadow(text.gameObject, color);
            text.GetComponent<Shadow>().effectDistance = new Vector2(0f, -1.6f);
        }

        public static void AddTextOutlineAndShadow(Text text, Color outlineColor, Color shadowColor)
        {
            if (text == null) return;
            if (!text.TryGetComponent(out Outline ol)) ol = text.gameObject.AddComponent<Outline>();
            ol.effectColor = outlineColor;
            ol.effectDistance = new Vector2(1.1f, -1.1f);
            ol.useGraphicAlpha = true;
            Shade(text, shadowColor);
        }

        public static Shadow AttachContactShadow(Graphic graphic, float offsetY = -2.2f, float alpha = 0.15f, bool jadeShadow = false)
        {
            if (graphic == null) return null;
            if (!graphic.TryGetComponent(out Shadow sh)) sh = graphic.gameObject.AddComponent<Shadow>();
            sh.effectColor = jadeShadow
                ? new Color(0.03f, 0.14f, 0.09f, alpha)
                : new Color(0.24f, 0.16f, 0.07f, alpha);
            sh.effectDistance = new Vector2(0f, offsetY);
            sh.useGraphicAlpha = true;
            return sh;
        }

        /// <summary>A small coloured label: kind of match, state of a room, number of pieces.</summary>
        public static Text CreateTag(Transform parent, string label, Color color, int fontSize = 13, float width = 52f, float height = 22f)
        {
            var tag = CreateSkinned(parent, "Tag", "tag", color, color);
            SetLayout(tag.gameObject, width, height);
            var text = CreateLabel(tag, label, fontSize, Color.white, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, 6f, 1f, 6f, 1f);
            return text;
        }

        public static void SetTag(Text tag, string label, Color color)
        {
            tag.text = label;
            tag.transform.parent.GetComponent<Image>().color = color;
        }

        // ---------------------------------------------------------------- buttons

        public static Button CreateButton(
            Transform parent, string label, Action onClick, Color? bg = null,
            Color? textColor = null, int fontSize = 16, float width = -1f, float height = 38f)
        {
            Color look = bg ?? AccentCeladon;
            bool red = IsNearly(look, AccentVermilion), jade = IsNearly(look, AccentCeladon), gold = IsNearly(look, AccentGold), danger = IsNearly(look, AccentDanger);
            string skin = red ? "btn_red" : jade ? "btn_jade" : gold ? "btn_gold" : "btn_cream";
            Color ink = textColor ?? (red || jade ? TextOnDark : gold ? new Color(0.42f, 0.20f, 0.02f, 1f) : danger ? AccentVermilion : TextInk);

            var btn = NewButton(parent, "Btn_" + label, skin, danger ? AccentMuted : look, onClick);
            var txt = CreateLabel(btn.transform, label, fontSize, ink, TextAnchor.MiddleCenter);
            Stretch(txt.rectTransform, height * 0.34f, 1f, height * 0.34f, 1f);
            if (red) AddTextOutlineAndShadow(txt, new Color(0.45f, 0.05f, 0.02f, 0.82f), new Color(0.32f, 0.04f, 0.02f, 0.78f));
            else if (jade) AddTextOutlineAndShadow(txt, new Color(0.02f, 0.18f, 0.12f, 0.84f), new Color(0.01f, 0.12f, 0.07f, 0.78f));

            SetLayout(btn.gameObject, width > 0f ? width : -1f, height > 0f ? height : -1f);
            return btn;
        }

        /// <summary>The one big button of a screen.</summary>
        public static Button CreateCta(Transform parent, string label, Action onClick, int fontSize = 32)
        {
            var btn = NewButton(parent, "Btn_" + label, "btn_cta", AccentVermilion, onClick);
            var txt = CreateLabel(btn.transform, label, fontSize, TextOnDark, TextAnchor.MiddleCenter);
            Stretch(txt.rectTransform, 40f, 6f, 40f, 2f);
            var rim = txt.gameObject.AddComponent<Outline>();
            rim.effectColor = new Color(0.55f, 0.08f, 0.03f, 0.85f);
            rim.effectDistance = new Vector2(1.6f, -1.6f);
            return btn;
        }

        public static Button CreateIconButton(Transform parent, string icon, Action onClick, float size = 44f, string skin = "disc_cream")
        {
            var btn = NewButton(parent, "Btn_" + icon, skin, AccentMuted, onClick);
            var picture = CreatePicture(btn.transform, "Icon", Icon(icon));
            float inset = size * 0.2f;
            Stretch(picture.rectTransform, inset, inset, inset, inset);
            SetLayout(btn.gameObject, size, size);
            return btn;
        }

        private static Button NewButton(Transform parent, string name, string skin, Color fallback, Action onClick)
        {
            var rt = CreateSkinned(parent, name, skin, fallback, blocksClicks: true);
            bool jadeOrRed = skin == "btn_jade" || skin == "btn_red" || skin == "btn_cta";
            AttachContactShadow(rt.GetComponent<Image>(), -2.2f, jadeOrRed ? 0.22f : 0.14f, jadeShadow: jadeOrRed);
            var btn = rt.gameObject.AddComponent<Button>();
            Tint(btn);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            rt.gameObject.AddComponent<PressFeel>();
            return btn;
        }

        /// <summary>Turns any picture or card into something to click.</summary>
        public static Button MakeClickable(RectTransform card, Action onClick)
        {
            var img = card.GetComponent<Image>();
            img.raycastTarget = true;
            var btn = card.gameObject.AddComponent<Button>();
            Tint(btn);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            return btn;
        }

        private static void Tint(Button btn)
        {
            var c = btn.colors;
            c.normalColor = c.selectedColor = Color.white;
            c.highlightedColor = new Color(0.93f, 0.93f, 0.90f, 1f);
            c.pressedColor = new Color(0.80f, 0.79f, 0.76f, 1f);
            c.disabledColor = new Color(0.72f, 0.72f, 0.70f, 0.70f);
            c.fadeDuration = 0.06f;
            btn.colors = c;
        }

        /// <summary>One of several choices in a row: filters and pages. SetChip shows which one is on.</summary>
        public static Button CreateChip(Transform parent, string label, Action onClick, float width = 84f, float height = 34f, int fontSize = 16)
        {
            var btn = CreateButton(parent, label, onClick, AccentMuted, fontSize: fontSize, width: width, height: height);
            btn.name = "Chip_" + label;
            return btn;
        }

        public static void SetChip(Button chip, bool on)
        {
            Dress(chip.GetComponent<Image>(), on ? "btn_red" : "btn_cream", on ? AccentVermilion : AccentMuted);
            chip.GetComponentInChildren<Text>().color = on ? TextOnDark : TextInk;
        }

        // ---------------------------------------------------------------- people and numbers

        /// <summary>A round head of one of the sixteen heroes in a coloured ring.</summary>
        public static Image CreateAvatar(Transform parent, byte roleId, float size, Color ring, out Image ringImage)
        {
            var frame = CreateEmpty(parent, "Avatar");
            SetLayout(frame.gameObject, size, size);
            frame.sizeDelta = new Vector2(size, size);
            var face = CreatePicture(frame, "Face", Art?.GetRoleAvatarSprite(roleId));
            float inset = size * 0.06f;
            Stretch(face.rectTransform, inset, inset, inset, inset);
            ringImage = CreatePicture(frame, "Ring", Art?.GetUiIconSprite("ui/v3/ring"));
            ringImage.color = ring;
            Stretch(ringImage.rectTransform);
            return face;
        }

        public static Image CreateAvatar(Transform parent, byte roleId, float size, Color? ring = null) =>
            CreateAvatar(parent, roleId, size, ring ?? new Color(0.93f, 0.74f, 0.34f, 1f), out _);

        /// <summary>Dark capsule with an icon and a number, as for money. Returns the number.</summary>
        public static Text CreateCapsule(Transform parent, string icon, string value, float width, float height, Action onPlus = null)
        {
            var capsule = CreateSkinned(parent, "Capsule_" + icon, "capsule_dark", BgHudDark);
            SetLayout(capsule.gameObject, width, height);
            var picture = CreatePicture(capsule, "Icon", Icon(icon));
            Place(picture, 0f, 0.5f, -4f, 0f, height + 8f, height + 8f);
            float right = height * 0.4f;
            if (onPlus != null)
            {
                var plus = CreateIconButton(capsule, "plus", onPlus, height - 6f, "disc_jade");
                Place(plus, 1f, 0.5f, -3f, 0f, height - 6f, height - 6f);
                right = height + 2f;
            }
            var text = CreateLabel(capsule, value, Mathf.RoundToInt(height * 0.5f), TextOnDark, TextAnchor.MiddleCenter);
            Stretch(text.rectTransform, height + 8f, 0f, right, 0f);
            return text;
        }

        /// <summary>A progress bar. Set it with SetBar.</summary>
        public static RectTransform CreateBar(Transform parent, string name, Color color, float height = 14f)
        {
            var track = CreateSkinned(parent, name, "bar_track", new Color(0.24f, 0.33f, 0.28f, 0.55f));
            SetLayout(track.gameObject, prefH: height, flexW: 1f);
            var area = CreateEmpty(track, "Area");
            Stretch(area, 2f, 2f, 2f, 2f);
            var fill = CreateSkinned(area, "Fill", "bar_fill", color, color);
            Stretch(fill);
            return fill;
        }

        public static void SetBar(RectTransform fill, float share)
        {
            share = Mathf.Clamp01(share);
            fill.gameObject.SetActive(share > 0.001f);
            fill.anchorMax = new Vector2(Mathf.Max(share, 0.04f), 1f);
            fill.offsetMax = Vector2.zero;
        }

        // ---------------------------------------------------------------- input

        public static InputField CreateInputField(
            Transform parent, string placeholder, string initialValue = "",
            float width = -1f, float height = 38f, bool password = false)
        {
            var rt = CreateSkinned(parent, "Input", "well", new Color(0.98f, 0.95f, 0.88f, 1f), blocksClicks: true);

            var textComp = CreateText(rt, initialValue, 16);
            textComp.supportRichText = false;
            Stretch(textComp.rectTransform, 14f, 3f, 12f, 3f);
            var phComp = CreateText(rt, placeholder, 15, new Color(0.46f, 0.50f, 0.44f, 0.90f));
            Stretch(phComp.rectTransform, 14f, 3f, 12f, 3f);

            var input = rt.gameObject.AddComponent<InputField>();
            input.targetGraphic = rt.GetComponent<Image>();
            input.textComponent = textComp;
            input.placeholder = phComp;
            input.text = initialValue ?? string.Empty;
            input.customCaretColor = true;
            input.caretColor = AccentCeladon;
            input.caretWidth = 2;
            input.selectionColor = new Color(0.20f, 0.55f, 0.45f, 0.30f);
            if (password) input.contentType = InputField.ContentType.Password;

            SetLayout(rt.gameObject, width > 0f ? width : -1f, height > 0f ? height : -1f, flexW: width > 0f ? -1f : 1f);
            return input;
        }

        public static Toggle CreateToggle(Transform parent, string label, bool initialValue, Action<bool> onChanged = null, float height = 34f)
        {
            var row = CreateRow(parent, "Toggle_" + label, height, 10f);
            var hit = row.gameObject.AddComponent<Image>();
            hit.color = Color.clear; // the words are part of the switch

            var box = CreatePicture(row, "Box", Art?.GetUiIconSprite("ui/v3/check_off"), 28f, 28f);
            if (box.sprite == null) { box.enabled = true; box.color = AccentMuted; }
            var check = CreatePicture(box.transform, "Check", Art?.GetUiIconSprite("ui/v3/check_on"));
            if (check.sprite == null) { check.enabled = true; check.color = AccentCeladon; }
            Stretch(check.rectTransform);

            var txt = CreateText(row, label, 16);
            SetLayout(txt.gameObject, flexW: 1f, prefH: height);

            var toggle = row.gameObject.AddComponent<Toggle>();
            toggle.targetGraphic = box;
            toggle.graphic = check;
            toggle.isOn = initialValue;
            if (onChanged != null) toggle.onValueChanged.AddListener(v => onChanged(v));
            return toggle;
        }

        public static Slider CreateSlider(
            Transform parent, string label, float min, float max, float initialValue,
            Action<float> onChanged = null, float height = 38f)
        {
            var row = CreateRow(parent, "Slider_" + label, height, 12f);
            var lbl = CreateText(row, label, 16, TextInk, FontStyle.Bold);
            SetLayout(lbl.gameObject, prefW: 84f, prefH: height);

            var sliderGo = CreateEmpty(row, "Slider");
            SetLayout(sliderGo.gameObject, flexW: 1f, prefH: 30f);
            var track = CreateSkinned(sliderGo, "Track", "bar_track", new Color(0.24f, 0.33f, 0.28f, 0.55f), blocksClicks: true);
            track.anchorMin = new Vector2(0f, 0.5f);
            track.anchorMax = new Vector2(1f, 0.5f);
            track.sizeDelta = new Vector2(0f, 14f);
            var fillArea = CreateEmpty(track, "FillArea");
            Stretch(fillArea, 2f, 2f, 2f, 2f);
            var fill = CreateSkinned(fillArea, "Fill", "bar_fill", AccentCeladon, AccentCeladon);
            Stretch(fill);

            var handleArea = CreateEmpty(sliderGo, "HandleArea");
            Stretch(handleArea, 14f, 0f, 14f, 0f);
            var handle = CreatePicture(handleArea, "Handle", Art?.GetUiIconSprite("ui/v3/knob"));
            handle.raycastTarget = true;
            if (handle.sprite == null) { handle.enabled = true; handle.color = AccentGold; }
            handle.rectTransform.sizeDelta = new Vector2(30f, 0f);

            var valTxt = CreateText(row, $"{Mathf.RoundToInt(initialValue * 100f)}%", 15, AccentGold, TextAnchor.MiddleRight, FontStyle.Bold);
            SetLayout(valTxt.gameObject, prefW: 52f, prefH: height);

            var slider = sliderGo.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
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

        // ---------------------------------------------------------------- lists

        /// <summary>A list that scrolls up and down. It has no box of its own unless it gets a colour.</summary>
        public static RectTransform CreateScrollView(Transform parent, string name, out RectTransform content, Color? bg = null, float spacing = 8f)
        {
            var root = CreateScrollRoot(parent, name, bg, out content);
            var vlg = AddVLayout(content.gameObject, spacing, 4, 4);
            vlg.childForceExpandWidth = true;
            return root;
        }

        /// <summary>A scrolling field of cards; the number of columns follows the width.</summary>
        public static RectTransform CreateCardGrid(Transform parent, string name, out RectTransform content, float minCellWidth, float cellHeight, float spacing = 12f)
        {
            var root = CreateScrollRoot(parent, name, null, out content);
            var grid = content.gameObject.AddComponent<GridLayoutGroup>();
            grid.spacing = new Vector2(spacing, spacing);
            grid.padding = new RectOffset(4, 4, 4, 4);
            var fit = content.gameObject.AddComponent<GridFit>();
            fit.MinCellWidth = minCellWidth;
            fit.CellHeight = cellHeight;
            fit.Fit();
            return root;
        }

        private static RectTransform CreateScrollRoot(Transform parent, string name, Color? bg, out RectTransform content)
        {
            var root = bg.HasValue ? CreatePanel(parent, name, bg.Value) : CreatePanel(parent, name, Color.clear);
            var scroll = root.gameObject.AddComponent<ScrollRect>();
            scroll.horizontal = false;
            scroll.scrollSensitivity = 32f;
            scroll.movementType = ScrollRect.MovementType.Clamped;

            var viewport = CreateEmpty(root, "Viewport");
            Stretch(viewport, 2f, 2f, 2f, 2f);
            viewport.gameObject.AddComponent<RectMask2D>();

            content = CreateEmpty(viewport, "Content");
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = content.offsetMax = Vector2.zero;
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            scroll.viewport = viewport;
            scroll.content = content;
            return root;
        }

        /// <summary>What a list says while there is nothing in it.</summary>
        public static Text CreateEmptyNote(Transform parent, string note, float height = 90f)
        {
            var text = CreateText(parent, note, 16, TextSubtle, TextAnchor.MiddleCenter);
            SetLayout(text.gameObject, prefH: height, flexW: 1f);
            return text;
        }

        // ---------------------------------------------------------------- colours and names used on several screens

        public static Color TeamBadgeColor(byte teamId)
        {
            switch (teamId)
            {
                case 1: return new Color(0.86f, 0.25f, 0.21f, 1f);
                case 2: return new Color(0.16f, 0.47f, 0.85f, 1f);
                case 3: return new Color(0.15f, 0.60f, 0.36f, 1f);
                case 4: return new Color(0.85f, 0.58f, 0.10f, 1f);
                case 5: return new Color(0.58f, 0.32f, 0.78f, 1f);
                case 6: return new Color(0.10f, 0.60f, 0.68f, 1f);
                case 7: return new Color(0.88f, 0.42f, 0.62f, 1f);
                default: return new Color(0.42f, 0.48f, 0.52f, 1f);
            }
        }

        private static readonly string[] TeamNames = { "红队", "蓝队", "绿队", "金队", "紫队", "青队", "粉队", "灰队" };

        public static string TeamName(byte teamId) => teamId >= 1 && teamId <= 8 ? TeamNames[teamId - 1] : "未分队";

        private static bool IsNearly(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.02f && Mathf.Abs(a.g - b.g) < 0.02f && Mathf.Abs(a.b - b.b) < 0.02f;

        // ---------------------------------------------------------------- compatibility helpers for existing screens

        public static RectTransform CreateSpringShellFrame(Transform parent, string name, Vector2 outerSize, string plaqueTitle, out RectTransform shellRoot)
        {
            if (Art != null && Art.TryGetUiSkin("window", out _))
            {
                shellRoot = CreateWindow(parent, name, plaqueTitle ?? string.Empty, out var body);
                shellRoot.anchorMin = shellRoot.anchorMax = shellRoot.pivot = new Vector2(0.5f, 0.5f);
                shellRoot.sizeDelta = outerSize;
                return body;
            }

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

            Dress(img, "window", BgSlateCard);
            var fallbackInner = CreateEmpty(shellRoot, "InnerContent");
            Stretch(fallbackInner, 24f, 20f, 24f, 24f);
            return fallbackInner;
        }

        public static RectTransform CreateSpringSeatCard(Transform parent, string name)
        {
            if (Art != null && Art.TryGetUiSkin("seat", out _))
            {
                var rt = CreateSkinned(parent, name, "seat", BgSlateLight, blocksClicks: true);
                AttachContactShadow(rt.GetComponent<Image>(), -2.2f, 0.15f);
                return rt;
            }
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

        public static void ApplyHudBarSkin(RectTransform bar)
        {
            if (bar == null || Art == null || !bar.TryGetComponent(out Image img)) return;
            if (Art.TryGetUiSkin("capsule_dark", out _))
            {
                Dress(img, "capsule_dark", BgHudDark);
                if (bar.TryGetComponent(out Outline ol)) UnityEngine.Object.Destroy(ol);
                return;
            }
            Sprite hudSprite = Art.GetHudBarSpringSprite();
            if (hudSprite == null) return;
            img.sprite = hudSprite;
            img.type = Image.Type.Sliced;
            img.pixelsPerUnitMultiplier = 1.6f;
            img.color = Color.white;
            if (bar.TryGetComponent(out Outline outline)) UnityEngine.Object.Destroy(outline);
        }

        public static RectTransform CreateWindowFrame(Transform parent, string name)
        {
            if (Art != null && Art.TryGetUiSkin("window", out _))
                return CreatePanel(parent, name, BgSlateCard);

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

        public static RectTransform CreateTitlePlaque(Transform parent, string title, int fontSize = 18, float height = 40f)
        {
            RectTransform rt;
            if (Art != null && Art.TryGetUiSkin("plaque", out _))
            {
                rt = CreateSkinned(parent, "Plaque_" + title, "plaque", AccentCeladon);
                AttachContactShadow(rt.GetComponent<Image>(), -2.6f, 0.22f, jadeShadow: true);
            }
            else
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
                rt = go.GetComponent<RectTransform>();
            }

            var txt = CreateText(rt, title, fontSize, TextOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            Stretch(txt.rectTransform, 28f, 4f, 28f, 4f);
            AddTextOutlineAndShadow(txt, new Color(0.02f, 0.15f, 0.10f, 0.88f), new Color(0.01f, 0.10f, 0.06f, 0.82f));
            SetLayout(rt.gameObject, prefH: height);
            return rt;
        }

        public static Button CreateTabButton(Transform parent, string label, string iconKey, Action onClick, float width = 104f, float height = 38f)
        {
            var btn = NewButton(parent, "Tab_" + label, "btn_cream", AccentMuted, onClick);
            AddHLayout(btn.gameObject, 4f, 10, 4, TextAnchor.MiddleCenter);
            Sprite icon = !string.IsNullOrEmpty(iconKey) ? (Art?.GetUiIconSprite(iconKey) ?? Icon(iconKey)) : null;
            if (icon != null)
            {
                var iImg = CreatePicture(btn.transform, "Icon", icon, 20f, 20f);
                iImg.raycastTarget = false;
            }
            var txt = CreateLabel(btn.transform, label, 14, TextInk, TextAnchor.MiddleCenter);
            SetLayout(txt.gameObject, flexW: 1f, prefH: height - 8f);
            SetLayout(btn.gameObject, width > 0f ? width : -1f, height > 0f ? height : -1f);
            ApplyTabVisual(btn, false);
            return btn;
        }

        public static void ApplyTabVisual(Button btn, bool active)
        {
            if (btn == null) return;
            var img = btn.GetComponent<Image>();
            if (img != null)
            {
                if (Art != null && Art.TryGetUiSkin(active ? "btn_jade" : "btn_cream", out _))
                {
                    Dress(img, active ? "btn_jade" : "btn_cream", active ? AccentCeladon : AccentMuted);
                }
                else
                {
                    Sprite sp = Art?.GetSlicedUiSprite(active ? "ui/controls/tab_active" : "ui/controls/tab_normal", new Vector4(24f, 18f, 24f, 22f));
                    if (sp != null)
                    {
                        img.sprite = sp;
                        img.type = Image.Type.Sliced;
                        img.pixelsPerUnitMultiplier = 2.2f;
                        img.color = Color.white;
                    }
                    else
                    {
                        img.color = active ? AccentCeladon : AccentMuted;
                    }
                }
            }
            var txt = btn.GetComponentInChildren<Text>();
            if (txt != null)
                txt.color = active ? TextOnDark : TextInk;
        }
    }
}
