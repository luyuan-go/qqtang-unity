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
    /// The one place that turns the interface art into controls. The pictures come from ArtCache/daoist/ui/v7 (painted
    /// as one kit, cut by scripts/export-ui-v7.py in the art repository). Without them every control still works, in flat
    /// matching colours.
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

        public static readonly Color AccentGold = new Color(0.64f, 0.38f, 0.03f, 1f);          // golden writing on paper; as a button colour: pay
        public static readonly Color GoldOnDark = new Color(1.00f, 0.88f, 0.52f, 1f);
        public static readonly Color AccentCeladon = new Color(0.04f, 0.38f, 0.22f, 1f);
        public static readonly Color AccentVermilion = new Color(0.79f, 0.16f, 0.10f, 1f);
        public static readonly Color AccentDanger = new Color(0.62f, 0.14f, 0.20f, 1f);
        public static readonly Color AccentMuted = new Color(0.96f, 0.90f, 0.80f, 1f);

        public static readonly Color TextInk = new Color(0.22f, 0.13f, 0.06f, 1f);
        public static readonly Color TextSubtle = new Color(0.46f, 0.36f, 0.25f, 1f);
        public static readonly Color TextOnDark = new Color(1.00f, 0.95f, 0.80f, 1f);
        public static readonly Color BorderGold = new Color(0.80f, 0.62f, 0.26f, 0.75f);
        public static readonly Color LineSoft = new Color(0.70f, 0.50f, 0.22f, 0.38f);
        public static readonly Color BorderSubtle = LineSoft;
        private static readonly Color RimGreen = new Color(0.01f, 0.16f, 0.09f, 0.90f);
        private static readonly Color RimRed = new Color(0.36f, 0.03f, 0.01f, 0.88f);

        // Labels: one colour per kind of match, the same on every screen.
        public static readonly Color TagRed = new Color(0.88f, 0.31f, 0.24f, 1f);
        public static readonly Color TagBlue = new Color(0.20f, 0.50f, 0.85f, 1f);
        public static readonly Color TagGreen = new Color(0.22f, 0.62f, 0.32f, 1f);
        public static readonly Color TagPurple = new Color(0.56f, 0.35f, 0.80f, 1f);
        public static readonly Color TagOrange = new Color(0.90f, 0.50f, 0.12f, 1f);
        public static readonly Color TagPink = new Color(0.88f, 0.36f, 0.56f, 1f);
        public static readonly Color TagGrey = new Color(0.52f, 0.55f, 0.52f, 1f);

        private static readonly (Color color, string skin)[] TagSkins =
        {
            (TagGreen, "tag_green"), (TagOrange, "tag_orange"), (TagBlue, "tag_blue"), (TagPurple, "tag_purple"),
            (TagRed, "tag_red"), (TagPink, "tag_red"), (TagGrey, "tag_grey"),
        };

        private static Font _bodyFont, _titleFont;

        /// <summary>A bolder LXGW WenKai (free licence), put into Resources/Fonts by tools/prepare-art-cache.py.</summary>
        public static Font DefaultFont => _bodyFont != null ? _bodyFont : _bodyFont = LoadFont("Fonts/LingHuKai-Medium");
        public static Font TitleFont => _titleFont != null ? _titleFont : _titleFont = LoadFont("Fonts/LingHuKai-Heavy");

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

        /// <summary>The canvas of the whole game. Windows that several screens open hang here.</summary>
        public static Canvas RootCanvas { get; private set; }

        /// <summary>A squarer screen, as on a tablet: about 960 units wide instead of 1280 and more.</summary>
        public static bool IsNarrow => RootCanvas != null && ((RectTransform)RootCanvas.transform).rect.width < 1100f;

        /// <summary>Room for the button that WeChat and Douyin draw over the top right corner. Nothing anywhere else.</summary>
        public static float CornerRoom => Application.platform == RuntimePlatform.WebGLPlayer ? 170f : 0f;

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
            scaler.enabled = false; // it scales when it is switched on, else only with the first picture: too late for IsNarrow
            scaler.enabled = true;

            go.AddComponent<GraphicRaycaster>();
            RootCanvas = canvas;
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

        /// <summary>
        /// A page under the navigation bar. Its windows are added to the returned field, stand side by side and fill it; the
        /// page itself, to be switched on and off, is the parent of that field.
        /// </summary>
        public static RectTransform CreatePage(Transform parent, string name, float top = 46f, float spacing = 8f)
        {
            var root = CreateEmpty(parent, name);
            Stretch(root);
            var field = CreateEmpty(root, "Field");
            Stretch(field, 0f, 12f, 0f, top);
            AddHLayout(field.gameObject, spacing, 0, 0).childForceExpandHeight = true;
            var fit = root.gameObject.AddComponent<PageFit>();
            fit.Page = field;
            fit.Fit();
            return field;
        }

        /// <summary>A column of a page; what is put into it shares its height.</summary>
        public static RectTransform CreateColumn(Transform page, string name, float width, float minWidth, float spacing = 10f)
        {
            var column = CreateEmpty(page, name);
            SetLayout(column.gameObject, prefW: width, minW: minWidth);
            AddVLayout(column.gameObject, spacing, 0, 0);
            return column;
        }

        /// <summary>A row of a vertical layout, laid out from left to right.</summary>
        public static RectTransform CreateRow(Transform parent, string name, float height, float spacing = 8f, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var row = CreateEmpty(parent, name);
            AddHLayout(row.gameObject, spacing, 0, 0, align);
            SetLayout(row.gameObject, prefH: height);
            return row;
        }

        /// <summary>minW lets a control of a row give way on narrow screens; without it prefW is fixed.</summary>
        public static LayoutElement SetLayout(GameObject go, float prefW = -1f, float prefH = -1f, float flexW = -1f, float flexH = -1f, float minW = -1f)
        {
            if (!go.TryGetComponent(out LayoutElement le)) le = go.AddComponent<LayoutElement>();
            if (prefW >= 0f) { le.preferredWidth = prefW; le.minWidth = minW >= 0f ? minW : prefW; le.flexibleWidth = 0f; }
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

        /// <summary>Gives an image one of the painted parts of ui/v7, or the flat colour when the art is not there.</summary>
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

        /// <summary>A picture in a golden frame, cut to the shape of its place. Returns the picture; the frame is its parent.</summary>
        public static CoverPicture CreateFramedPicture(Transform parent, string name, Sprite sprite, float trim = 0f)
        {
            var place = CreateEmpty(parent, name);
            var go = new GameObject("Picture", typeof(RectTransform), typeof(CoverPicture));
            go.transform.SetParent(place, false);
            var picture = go.GetComponent<CoverPicture>();
            picture.raycastTarget = false;
            picture.Trim = trim;
            Stretch(picture.rectTransform, 4f, 4f, 4f, 4f);
            picture.Show(sprite);
            Stretch(CreateSkinned(place, "Frame", "thumb_frame", Color.clear));
            return picture;
        }

        /// <summary>A hero as far down as the chest, cut off at the foot of its place. Returns the picture; the place is its parent.</summary>
        public static Image CreateBust(Transform parent, Sprite sprite)
        {
            var place = CreateEmpty(parent, "Bust");
            place.gameObject.AddComponent<RectMask2D>();
            var picture = CreatePicture(place, "Picture", sprite);
            var rt = picture.rectTransform;
            rt.anchorMin = new Vector2(-0.5f, -0.45f);
            rt.anchorMax = new Vector2(1.5f, 1f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return picture;
        }

        /// <summary>The plate with the name across the foot of a card.</summary>
        public static RectTransform CreateNamePlate(Transform card, float height)
        {
            var plate = CreateSkinned(card, "Plate", "row", BgSlateCard);
            FootLine(plate, 4f, height, 5f);
            return plate;
        }

        /// <summary>An image without a picture would be a white box, so it is switched off instead.</summary>
        public static void SetPicture(Image img, Sprite sprite)
        {
            img.sprite = sprite;
            img.enabled = sprite != null;
        }

        /// <summary>For a picture that takes taps: without its art it is a flat shape, not nothing.</summary>
        public static void KeepSolid(Image img, Color fallback)
        {
            if (img.sprite != null) return;
            img.enabled = true;
            img.color = fallback;
        }

        public static Sprite Icon(string name) => Art?.GetUiIconSprite("ui/v3/icons/" + name);

        /// <summary>A part of the kit that is shown as it is: medals, tassels, eggs, round buttons.</summary>
        public static Sprite Skin(string name) => Art != null && Art.TryGetUiSkin(name, out UiSkin look) ? look.Sprite : null;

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
            if (skin != null) return CreateSkinned(parent, name, skin, bg, blocksClicks: true);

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

        /// <summary>
        /// A paper window in the carved frame, its title on a plaque across the upper edge: the big plaque with the
        /// yin-yang sign for the main window of a page, the small one for everything beside it.
        /// </summary>
        public static RectTransform CreateWindow(Transform parent, string name, string title, out RectTransform body, out Text titleText, bool big = false)
        {
            var window = CreateSkinned(parent, name, "window", BgSlateCard, blocksClicks: true);
            Place(CreatePicture(window, "Tassel", Skin("tassel")), 0f, 1f, 3.5f, -58f, 17f, 50f);
            Place(CreatePicture(window, "Tassel", Skin("tassel")), 1f, 1f, -3.5f, -58f, 17f, 50f);
            titleText = CreatePlaque(window, title, big);
            body = CreateEmpty(window, "Body");
            Stretch(body, 32f, 30f, 32f, big ? 56f : 58f);
            return window;
        }

        public static RectTransform CreateWindow(Transform parent, string name, string title, out RectTransform body, bool big = false) =>
            CreateWindow(parent, name, title, out body, out _, big);

        private static Text CreatePlaque(RectTransform window, string title, bool big)
        {
            var plaque = CreateSkinned(window, "Plaque", big ? "plaque_big" : "plaque", AccentCeladon);
            var text = CreateTitle(plaque, title, big ? 30 : 23);
            if (big)
            {
                Place(plaque, 0.5f, 1f, 0f, 36f, 350f, 90f);
                Stretch(text.rectTransform, 48f, 6f, 48f, 32f);
                Place(CreatePicture(plaque, "Tassel", Skin("tassel")), 0f, 1f, 1f, -54f, 14f, 41f);
                Place(CreatePicture(plaque, "Tassel", Skin("tassel")), 1f, 1f, -1f, -54f, 14f, 41f);
            }
            else
            {
                Place(plaque, 0.5f, 1f, 0f, -6f, 216f, 46f);
                Stretch(text.rectTransform, 34f, 4f, 34f, 4f);
            }
            return text;
        }

        /// <summary>A window in the middle of a darkened screen, closed by its round button, narrower where the screen is. Starts hidden.</summary>
        public static RectTransform CreateModal(Transform parent, string name, string title, float width, float height, out RectTransform body, out Text titleText, Action onClose = null, bool big = false)
        {
            var root = CreatePanel(parent, name, BgModalBackdrop);
            Stretch(root);
            var window = CreateWindow(root, "Window", title, out body, out titleText, big);
            window.anchorMin = new Vector2(0f, 0.5f);
            window.anchorMax = new Vector2(1f, 0.5f);
            window.sizeDelta = new Vector2(0f, height);
            window.anchoredPosition = new Vector2(0f, big ? -14f : 0f);
            var fit = root.gameObject.AddComponent<PageFit>();
            fit.Page = window;
            fit.MaxWidth = width;
            fit.Fit();
            Place(CreateDisc(window, "disc_close", onClose ?? (() => root.gameObject.SetActive(false)), 50f), 1f, 1f, -8f, -6f, 50f, 50f);
            root.gameObject.SetActive(false);
            return root;
        }

        public static RectTransform CreateModal(Transform parent, string name, string title, float width, float height, out RectTransform body, Action onClose = null, bool big = false) =>
            CreateModal(parent, name, title, width, height, out body, out _, onClose, big);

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
            txt.supportRichText = false; // most of what is shown was typed by players
            return txt;
        }

        /// <summary>Words of a player inside a text with coloured parts: the brackets are made harmless.</summary>
        public static string Plain(string typed) => (typed ?? string.Empty).Replace('<', '＜');

        /// <summary>A chat window: the newest line is at the foot, older ones are pushed up.</summary>
        public static RectTransform CreateChatLog(Transform parent, string name, out RectTransform content)
        {
            var root = CreateScrollView(parent, name, out content, spacing: 3f);
            content.anchorMin = Vector2.zero;
            content.anchorMax = new Vector2(1f, 0f);
            content.pivot = new Vector2(0.5f, 0f);
            content.anchoredPosition = Vector2.zero;
            return root;
        }

        public static void FillChatLog(RectTransform content, IEnumerable<ChatMessageEntry> lines)
        {
            ClearChildren(content);
            foreach (var line in lines)
            {
                string who = string.IsNullOrEmpty(line.Sender) ? string.Empty : $"<color=#0B6138>{Plain(line.Sender)}：</color>";
                var text = CreateText(content, who + Plain(line.Content), 16, line.Highlight ? AccentGold : TextInk, TextAnchor.UpperLeft);
                text.supportRichText = true;
                text.verticalOverflow = VerticalWrapMode.Overflow;
            }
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

        /// <summary>For a label that could take a second line: that line would need so much room that the writing gets smaller instead.</summary>
        public static Text OneLine(Text label)
        {
            label.lineSpacing = 6f;
            return label;
        }

        /// <summary>Golden lettering with a dark rim, as on plaques and big buttons.</summary>
        public static Text CreateTitle(Transform parent, string content, int fontSize, bool onRed = false)
        {
            var txt = OneLine(CreateLabel(parent, content, fontSize, Color.white, TextAnchor.MiddleCenter));
            txt.gameObject.AddComponent<GoldLetters>();
            AddTextOutlineAndShadow(txt, onRed ? RimRed : RimGreen, onRed ? RimRed : RimGreen);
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

        /// <summary>A small coloured label: kind of match, state of a room, number of pieces.</summary>
        public static Text CreateTag(Transform parent, string label, Color color, int fontSize = 14, float width = 64f, float height = 24f)
        {
            var tag = CreateSkinned(parent, "Tag", TagSkin(color), color);
            SetLayout(tag.gameObject, width, height);
            var text = OneLine(CreateLabel(tag, label, fontSize, TextOnDark, TextAnchor.MiddleCenter));
            Stretch(text.rectTransform, height * 0.42f, 1f, height * 0.42f, 1f);
            return text;
        }

        public static void SetTag(Text tag, string label, Color color)
        {
            tag.text = label;
            Dress(tag.transform.parent.GetComponent<Image>(), TagSkin(color), color);
        }

        private static string TagSkin(Color color)
        {
            string best = "tag_green";
            float nearest = float.MaxValue;
            foreach (var (c, skin) in TagSkins)
            {
                float d = (c.r - color.r) * (c.r - color.r) + (c.g - color.g) * (c.g - color.g) + (c.b - color.b) * (c.b - color.b);
                if (d < nearest) { nearest = d; best = skin; }
            }
            return best;
        }

        // ---------------------------------------------------------------- buttons

        public static Button CreateButton(
            Transform parent, string label, Action onClick, Color? bg = null,
            Color? textColor = null, int fontSize = 18, float width = -1f, float height = 40f)
        {
            Color look = bg ?? AccentCeladon;
            bool red = IsNearly(look, AccentVermilion), jade = IsNearly(look, AccentCeladon), gold = IsNearly(look, AccentGold), danger = IsNearly(look, AccentDanger);
            bool narrow = width > 0f && width < height * 2.2f; // no room for the carved ends
            string skin = red ? "btn_red" : jade ? (narrow ? "capsule_dark" : "btn_jade") : gold ? "btn_gold" : narrow ? "nav_off" : "btn_cream";
            Color ink = textColor ?? (red || jade ? TextOnDark : danger ? AccentVermilion : TextInk);

            var btn = NewButton(parent, "Btn_" + label, skin, danger ? AccentMuted : look, onClick);
            var txt = OneLine(CreateLabel(btn.transform, label, fontSize, ink, TextAnchor.MiddleCenter));
            float inset = height > 0f ? height * (narrow ? 0.2f : 0.42f) : 16f;
            Stretch(txt.rectTransform, inset, 1f, inset, 1f);
            if (red || jade) AddTextOutlineAndShadow(txt, red ? RimRed : RimGreen, red ? RimRed : RimGreen);

            SetLayout(btn.gameObject, width > 0f ? width : -1f, height > 0f ? height : -1f);
            return btn;
        }

        /// <summary>The one big button of a screen: cta_red, or cta_jade and cta_cream beside it.</summary>
        public static Button CreateCta(Transform parent, string label, Action onClick, int fontSize = 30, string skin = "cta_red")
        {
            var btn = NewButton(parent, "Btn_" + label, skin, skin == "cta_red" ? AccentVermilion : skin == "cta_jade" ? AccentCeladon : AccentMuted, onClick);
            var txt = skin == "cta_cream"
                ? CreateLabel(btn.transform, label, fontSize, TextInk, TextAnchor.MiddleCenter)
                : CreateTitle(btn.transform, label, fontSize, onRed: skin == "cta_red");
            Stretch(txt.rectTransform, 40f, 6f, 40f, 4f);
            return btn;
        }

        public static Button CreateIconButton(Transform parent, string icon, Action onClick, float size = 44f, string skin = "disc_cream")
        {
            var btn = CreateDisc(parent, skin, onClick, size);
            var picture = CreatePicture(btn.transform, "Icon", Icon(icon));
            float inset = size * 0.22f;
            Stretch(picture.rectTransform, inset, inset, inset, inset);
            return btn;
        }

        /// <summary>A round button: disc_close, disc_plus, disc_check, disc_send, disc_menu, disc_back, or the plain disc_cream and disc_jade.</summary>
        public static Button CreateDisc(Transform parent, string skin, Action onClick, float size = 44f)
        {
            var btn = NewButton(parent, "Btn_" + skin, skin, AccentCeladon, onClick);
            SetLayout(btn.gameObject, size, size);
            return btn;
        }

        /// <summary>A button on a painted ribbon, as for the teams.</summary>
        public static Button CreateRibbonButton(Transform parent, string label, string skin, Action onClick, int fontSize, float height)
        {
            var btn = NewButton(parent, "Ribbon_" + label, skin, AccentCeladon, onClick);
            var txt = OneLine(CreateLabel(btn.transform, label, fontSize, TextOnDark, TextAnchor.MiddleCenter));
            AddTextShadow(txt.gameObject, new Color(0f, 0f, 0f, 0.55f));
            Stretch(txt.rectTransform, height * 0.3f, 1f, height * 0.3f, 1f);
            SetLayout(btn.gameObject, prefH: height, flexW: 1f);
            return btn;
        }

        private static Button NewButton(Transform parent, string name, string skin, Color fallback, Action onClick)
        {
            var rt = CreateSkinned(parent, name, skin, fallback, blocksClicks: true);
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
        public static Button CreateChip(Transform parent, string label, Action onClick, float width = 100f, float height = 40f, int fontSize = 18)
        {
            var btn = NewButton(parent, "Chip_" + label, "tab_off", AccentMuted, onClick);
            var txt = OneLine(CreateLabel(btn.transform, label, fontSize, TextInk, TextAnchor.MiddleCenter));
            Stretch(txt.rectTransform, height * 0.34f, 1f, height * 0.34f, 1f);
            SetLayout(btn.gameObject, width > 0f ? width : -1f, height);
            return btn;
        }

        public static void SetChip(Button chip, bool on) => SetChoice(chip, on, "tab_on", "tab_off");

        private static void SetChoice(Button button, bool on, string skinOn, string skinOff)
        {
            if (button == null) return;
            Dress(button.GetComponent<Image>(), on ? skinOn : skinOff, on ? AccentCeladon : AccentMuted);
            var label = button.GetComponentInChildren<Text>(true);
            if (label != null) label.color = on ? GoldOnDark : TextInk;
        }

        /// <summary>A card that can be picked: the picked one is green.</summary>
        public static void SetCard(Image card, bool on) => Dress(card, on ? "card_on" : "card", BgSlateLight);

        // ---------------------------------------------------------------- people and numbers

        /// <summary>A round head in a golden ring. Returns the head, so that it can be changed.</summary>
        public static Image CreateAvatar(Transform parent, Sprite head, float size)
        {
            var frame = CreateEmpty(parent, "Avatar");
            SetLayout(frame.gameObject, size, size);
            frame.sizeDelta = new Vector2(size, size);
            var face = CreatePicture(frame, "Face", head);
            float inset = size * 0.05f;
            Stretch(face.rectTransform, inset, inset, inset, inset);
            Stretch(CreatePicture(frame, "Ring", Skin("ring")).rectTransform);
            return face;
        }

        public static Image CreateAvatar(Transform parent, byte roleId, float size) => CreateAvatar(parent, Art?.GetRoleAvatarSprite(roleId), size);

        /// <summary>The head of the local player: the chosen mythology skin, else the role.</summary>
        public static Sprite MyFace(byte roleId)
        {
            if (Art == null) return null;
            Sprite skin = string.IsNullOrEmpty(Art.LocalHeroSkinSlug) ? null : Art.GetMythAvatarSprite(Art.LocalHeroSkinSlug);
            return skin != null ? skin : Art.GetRoleAvatarSprite(roleId > 0 ? roleId : (byte)1);
        }

        /// <summary>The name of a map without the kind of room it is for; that is always shown beside it anyway.</summary>
        public static string MapName(StaticCatalogs catalogs, ushort mapId) => catalogs.GetMapName(mapId).Replace("(道具场)", string.Empty).Replace("（道具场）", string.Empty);

        /// <summary>Rank as shown to players. The words of the old game that are somebody else's brand are replaced here.</summary>
        public static string RankTitle(ushort degree) => StaticCatalogs.GetRankTitle(degree)
            .Replace("QQ堂", "灵葫").Replace("QQ糖", "灵糖").Replace("紫钻", "紫玉").Replace("酷比", "护法");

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
                var plus = CreateDisc(capsule, "disc_plus", onPlus, height - 6f);
                Place(plus, 1f, 0.5f, -3f, 0f, height - 6f, height - 6f);
                right = height + 2f;
            }
            var text = OneLine(CreateLabel(capsule, value, Mathf.RoundToInt(height * 0.5f), TextOnDark, TextAnchor.MiddleCenter));
            Stretch(text.rectTransform, height + 8f, 0f, right, 0f);
            return text;
        }

        /// <summary>A progress bar. Set it with SetBar.</summary>
        public static RectTransform CreateBar(Transform parent, string name, Color color, float height = 20f)
        {
            var track = CreateSkinned(parent, name, "nav_off", AccentMuted);
            SetLayout(track.gameObject, prefH: height, flexW: 1f);
            var area = CreateEmpty(track, "Area");
            float rim = height * 0.16f;
            Stretch(area, rim, rim, rim, rim);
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

        /// <summary>A small heading with a figure under it, for records and balances. Returns the figure.</summary>
        public static Text CreateFigure(Transform parent, string heading, string value, Color? color = null, int size = 20)
        {
            var box = CreateEmpty(parent, "Figure_" + heading);
            SetLayout(box.gameObject, flexW: 1f, prefH: size + 24f);
            var number = CreateLabel(box, value, size, color, TextAnchor.MiddleCenter);
            Stretch(number.rectTransform, 2f, 19f, 2f, 0f);
            var label = CreateLabel(box, heading, 14, TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal);
            Stretch(label.rectTransform, 2f, 0f, 2f, size + 5f);
            return number;
        }

        public static string Number(long value) => value.ToString("#,0", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>
        /// A thing on a card: its picture, its name and one more line. Most item pictures are about 50 pixels, so they are
        /// shown small in a golden slot; only large ones get the whole field. Foot leaves room below for a row from CreateFoot.
        /// </summary>
        public static RectTransform CreateItemCard(Transform parent, Sprite picture, string name, string note, Action onClick, bool picked = false, float foot = 0f)
        {
            var card = CreateSkinned(parent, "Item_" + name, picked ? "card_on" : "card", BgSlateLight, blocksClicks: true);
            if (onClick != null) MakeClickable(card, onClick);
            var place = CreateEmpty(card, "Place");
            Stretch(place, 10f, 58f + foot, 10f, 12f);
            CreateItemPicture(place, picture, 72f);
            var label = CreateLabel(card, name, 16, TextInk, TextAnchor.MiddleCenter);
            FootLine(label, 34f + foot, 22f);
            var line = CreateLabel(card, note, 14, TextSubtle, TextAnchor.MiddleCenter, FontStyle.Normal);
            FootLine(line, 13f + foot, 20f);
            return card;
        }

        /// <summary>The row for price and buttons at the foot of an item card.</summary>
        public static RectTransform CreateFoot(RectTransform card, float height)
        {
            var row = CreateRow(card, "Foot", height, 5f, TextAnchor.MiddleCenter);
            FootLine(row, 12f, height, 12f);
            return row;
        }

        /// <summary>Across the whole width of a card, so many units above its foot.</summary>
        public static void FootLine(Component control, float bottom, float height, float side = 10f)
        {
            var rt = (RectTransform)control.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = new Vector2(1f, 0f);
            rt.offsetMin = new Vector2(side, bottom);
            rt.offsetMax = new Vector2(-side, bottom + height);
        }

        /// <summary>Puts the picture of a thing into the middle of its place.</summary>
        public static void CreateItemPicture(RectTransform place, Sprite picture, float size)
        {
            if (picture != null && Mathf.Max(picture.rect.width, picture.rect.height) >= 96f)
            {
                Stretch(CreatePicture(place, "Picture", picture).rectTransform);
                return;
            }
            Place(CreatePicture(place, "Slot", Skin("slot")), 0.5f, 0.5f, 0f, 0f, size, size);
            Place(CreatePicture(place, "Picture", picture), 0.5f, 0.5f, 0f, 0f, size * 0.70f, size * 0.70f);
        }

        /// <summary>A label on the upper left corner of a card: 已装备, 已拥有.</summary>
        public static Text CreateCornerTag(RectTransform card, string label, Color color, float width = 62f)
        {
            var tag = CreateTag(card, label, color, 13, width, 22f);
            Place((RectTransform)tag.transform.parent, 0f, 1f, 3f, -3f, width, 22f);
            return tag;
        }

        // ---------------------------------------------------------------- input

        public static InputField CreateInputField(
            Transform parent, string placeholder, string initialValue = "",
            float width = -1f, float height = 40f, bool password = false, string icon = null)
        {
            var rt = CreateSkinned(parent, "Input", "well", new Color(0.98f, 0.95f, 0.88f, 1f), blocksClicks: true);

            var textComp = CreateText(rt, initialValue, 16);
            textComp.supportRichText = false;
            float left = string.IsNullOrEmpty(icon) ? 14f : height + 2f;
            if (!string.IsNullOrEmpty(icon)) Place(CreatePicture(rt, "Icon", Icon(icon)), 0f, 0.5f, 10f, 0f, height * 0.62f, height * 0.62f);
            Stretch(textComp.rectTransform, left, 3f, 12f, 3f);
            var phComp = CreateText(rt, placeholder, 16, new Color(0.52f, 0.43f, 0.32f, 0.85f));
            Stretch(phComp.rectTransform, left, 3f, 12f, 3f);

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

        /// <summary>The line to type into under a chat window. Enter and the button both send.</summary>
        public static InputField CreateChatBar(Transform parent, string hint, Action<string> onSend, out RectTransform bar)
        {
            bar = CreateRow(parent, "ChatBar", 44f, 6f);
            var input = CreateInputField(bar, hint, height: 42f);
            void Send()
            {
                string typed = input.text.Trim();
                input.text = string.Empty;
                if (typed.Length > 0) onSend(typed);
            }
            input.onSubmit.AddListener(_ => Send());
            CreateButton(bar, "发送", Send, width: 76f, height: 42f);
            return input;
        }

        public static void SetHint(InputField input, string hint) => ((Text)input.placeholder).text = hint;

        public static Toggle CreateToggle(Transform parent, string label, bool initialValue, Action<bool> onChanged = null, float height = 34f)
        {
            var row = CreateRow(parent, "Toggle_" + label, height, 10f);
            var hit = row.gameObject.AddComponent<Image>();
            hit.color = Color.clear; // the words are part of the switch

            var box = CreatePicture(row, "Box", Skin("check_off"), 28f, 28f);
            KeepSolid(box, AccentMuted);
            var check = CreatePicture(box.transform, "Check", Skin("check_on"));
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
            var track = CreateSkinned(sliderGo, "Track", "nav_off", AccentMuted, blocksClicks: true);
            track.anchorMin = new Vector2(0f, 0.5f);
            track.anchorMax = new Vector2(1f, 0.5f);
            track.sizeDelta = new Vector2(0f, 18f);
            var fillArea = CreateEmpty(track, "FillArea");
            Stretch(fillArea, 3f, 3f, 3f, 3f);
            var fill = CreateSkinned(fillArea, "Fill", "bar_fill", AccentCeladon, AccentCeladon);
            Stretch(fill);

            var handleArea = CreateEmpty(sliderGo, "HandleArea");
            Stretch(handleArea, 14f, 0f, 14f, 0f);
            var handle = CreatePicture(handleArea, "Handle", Skin("knob"));
            handle.raycastTarget = true;
            KeepSolid(handle, AccentGold);
            handle.rectTransform.sizeDelta = new Vector2(30f, 0f);

            var valTxt = CreateText(row, string.Empty, 16, AccentGold, TextAnchor.MiddleRight, FontStyle.Bold);
            SetLayout(valTxt.gameObject, prefW: 56f, prefH: height);

            var slider = sliderGo.gameObject.AddComponent<Slider>();
            slider.fillRect = fill;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.minValue = min;
            slider.maxValue = max;
            slider.value = Mathf.Clamp(initialValue, min, max);
            ShowPercent(slider);
            slider.onValueChanged.AddListener(v =>
            {
                ShowPercent(slider);
                onChanged?.Invoke(v);
            });
            return slider;
        }

        /// <summary>The figure beside a slider, also after it was set from the saved settings.</summary>
        public static void ShowPercent(Slider slider)
        {
            var row = slider.transform.parent;
            row.GetChild(row.childCount - 1).GetComponent<Text>().text = $"{Mathf.RoundToInt(slider.value * 100f)}%";
        }

        /// <summary>The banner for short messages at the top of the screen. Starts hidden; ShowToast gives it words.</summary>
        public static RectTransform CreateToast(Transform parent, out Text text)
        {
            var banner = CreateSkinned(parent, "Toast", "capsule_dark", BgHudDark);
            Place(banner, 0.5f, 1f, 0f, -70f, 300f, 48f);
            text = CreateText(banner, string.Empty, 19, GoldOnDark, TextAnchor.MiddleCenter, FontStyle.Bold);
            Stretch(text.rectTransform, 30f, 4f, 30f, 4f);
            banner.gameObject.SetActive(false);
            return banner;
        }

        /// <summary>The banner is as wide as its words, up to a limit; then it gets a second line.</summary>
        public static void ShowToast(RectTransform banner, Text text, string message)
        {
            text.text = message;
            banner.sizeDelta = new Vector2(Mathf.Clamp(text.preferredWidth + 64f, 220f, 820f), text.preferredWidth > 750f ? 74f : 48f);
            banner.SetAsLastSibling();
            banner.gameObject.SetActive(true);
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
            var root = CreatePanel(parent, name, bg ?? Color.clear);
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

            var track = CreateSkinned(root, "Scrollbar", "scroll_track", AccentMuted, blocksClicks: true);
            track.anchorMin = new Vector2(1f, 0f);
            track.anchorMax = track.pivot = Vector2.one;
            track.sizeDelta = new Vector2(11f, 0f);
            var handle = CreateSkinned(track, "Handle", "scroll_handle", AccentCeladon, blocksClicks: true);
            handle.sizeDelta = Vector2.zero;
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            bar.handleRect = handle;
            bar.targetGraphic = handle.GetComponent<Image>();
            scroll.verticalScrollbar = bar;
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHideAndExpandViewport;
            scroll.verticalScrollbarSpacing = 5f;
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

        private static readonly string[] TeamRibbons = { "ribbon_red", "ribbon_blue", "ribbon_green", "ribbon_gold", "ribbon_purple", "ribbon_cyan", "ribbon_pink", "ribbon_grey" };

        public static string TeamRibbon(byte teamId) => TeamRibbons[teamId >= 1 && teamId <= 8 ? teamId - 1 : 7];

        private static readonly string[] TeamNames = { "红队", "蓝队", "绿队", "金队", "紫队", "青队", "粉队", "灰队" };

        public static string TeamName(byte teamId) => teamId >= 1 && teamId <= 8 ? TeamNames[teamId - 1] : "未分队";

        private static bool IsNearly(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) < 0.02f && Mathf.Abs(a.g - b.g) < 0.02f && Mathf.Abs(a.b - b.b) < 0.02f;

        /// <summary>One entry of the navigation at the top of the screen.</summary>
        public static Button CreateTabButton(Transform parent, string label, Action onClick, float width = 82f, float height = 40f)
        {
            var btn = NewButton(parent, "Tab_" + label, "nav_off", AccentMuted, onClick);
            var txt = OneLine(CreateLabel(btn.transform, label, 20, TextInk, TextAnchor.MiddleCenter));
            Stretch(txt.rectTransform, 8f, 1f, 8f, 1f);
            SetLayout(btn.gameObject, width, height);
            return btn;
        }

        public static void ApplyTabVisual(Button btn, bool active) => SetChoice(btn, active, "nav_on", "nav_off");
    }
}
