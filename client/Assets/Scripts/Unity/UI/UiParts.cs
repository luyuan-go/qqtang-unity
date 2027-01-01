using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Keeps the two ends of a pill, plaque or capsule in proportion: its picture is always exactly as high as the
    /// control (as wide, for an upright one), and only the plain middle between the ends is stretched.
    /// </summary>
    [ExecuteAlways]
    public sealed class SliceFitter : UIBehaviour
    {
        public bool ByWidth;
        private Image _image;

        protected override void OnEnable()
        {
            base.OnEnable();
            Fit();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            Fit();
        }

        public void Fit()
        {
            if ((_image == null && !TryGetComponent(out _image)) || _image.sprite == null) return;
            Rect box = _image.rectTransform.rect, art = _image.sprite.rect;
            float size = ByWidth ? box.width : box.height;
            if (size > 1f) _image.pixelsPerUnitMultiplier = (ByWidth ? art.width : art.height) / size;
        }
    }

    /// <summary>As many columns as fit at the smallest useful cell width, then the cells grow to fill the row.</summary>
    [ExecuteAlways]
    public sealed class GridFit : UIBehaviour
    {
        public float MinCellWidth = 160f;
        public float CellHeight = 180f;
        /// <summary>Above 0 the height follows the width instead.</summary>
        public float HeightPerWidth;

        protected override void OnEnable()
        {
            base.OnEnable();
            Fit();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            Fit();
        }

        public void Fit()
        {
            if (!TryGetComponent(out GridLayoutGroup grid)) return;
            float width = ((RectTransform)transform).rect.width - grid.padding.horizontal;
            if (width < 1f) return;
            int columns = Mathf.Max(1, Mathf.FloorToInt((width + grid.spacing.x) / (MinCellWidth + grid.spacing.x)));
            float cell = Mathf.Floor((width - grid.spacing.x * (columns - 1)) / columns);
            var size = new Vector2(cell, HeightPerWidth > 0f ? Mathf.Round(cell * HeightPerWidth) : CellHeight);
            if (grid.cellSize != size) grid.cellSize = size;
        }
    }

    /// <summary>Keeps a page from being pulled apart on very wide screens: it stays in the middle, at most so wide.</summary>
    [ExecuteAlways]
    public sealed class PageFit : UIBehaviour
    {
        public RectTransform Page;
        public float MaxWidth = 1440f;
        public float Margin = 10f;

        protected override void OnEnable()
        {
            base.OnEnable();
            Fit();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            Fit();
        }

        public void Fit()
        {
            if (Page == null) return;
            float side = Mathf.Max(Margin, (((RectTransform)transform).rect.width - MaxWidth) * 0.5f);
            Page.offsetMin = new Vector2(side, Page.offsetMin.y);
            Page.offsetMax = new Vector2(-side, Page.offsetMax.y);
        }
    }

    /// <summary>A picture that fills its place: what does not fit is cut off, nothing is squeezed, and no mask is needed.</summary>
    [ExecuteAlways]
    public sealed class CoverPicture : RawImage
    {
        /// <summary>Share of the picture to lose on every side, for pictures with a painted rim.</summary>
        public float Trim;
        /// <summary>Which part stays when it is cut: 0 = foot, 0.5 = middle, 1 = top.</summary>
        public float FocusY = 0.5f;

        public void Show(Sprite sprite)
        {
            texture = sprite != null ? sprite.texture : null;
            enabled = texture != null;
            Fit();
        }

        protected override void OnRectTransformDimensionsChange()
        {
            base.OnRectTransformDimensionsChange();
            Fit();
        }

        private void Fit()
        {
            Rect box = rectTransform.rect;
            if (texture == null || box.width < 1f || box.height < 1f) return;
            float keep = 1f - 2f * Trim, art = (float)texture.width / texture.height, place = box.width / box.height;
            float w = keep * Mathf.Min(1f, place / art), h = keep * Mathf.Min(1f, art / place);
            uvRect = new Rect((1f - w) * 0.5f, Trim + (keep - h) * FocusY, w, h);
        }
    }

    /// <summary>Golden lettering: pale at the top of the line, deep gold at its foot.</summary>
    public sealed class GoldLetters : BaseMeshEffect
    {
        private static readonly Color Top = new Color(1.00f, 0.98f, 0.86f, 1f), Foot = new Color(0.98f, 0.77f, 0.32f, 1f);

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0) return;
            UIVertex v = default;
            float low = float.MaxValue, high = float.MinValue;
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref v, i);
                low = Mathf.Min(low, v.position.y);
                high = Mathf.Max(high, v.position.y);
            }
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref v, i);
                v.color = (Color)v.color * Color.Lerp(Foot, Top, (v.position.y - low) / Mathf.Max(0.01f, high - low));
                vh.SetUIVertex(v, i);
            }
        }
    }

    /// <summary>A control that gives way a little under the finger, the way a real button does.</summary>
    public sealed class PressFeel : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public void OnPointerDown(PointerEventData eventData)
        {
            if (!TryGetComponent(out Button button) || button.interactable) transform.localScale = new Vector3(0.95f, 0.95f, 1f);
        }

        public void OnPointerUp(PointerEventData eventData) => transform.localScale = Vector3.one;

        private void OnDisable() => transform.localScale = Vector3.one;
    }

    /// <summary>Runs one action a moment after start-up, once (dev-only screenshot checks).</summary>
    public sealed class DelayedAction : MonoBehaviour
    {
        [System.NonSerialized] public System.Action Run;
        [System.NonSerialized] public float Delay = 2f;

        public static void After(float seconds, System.Action run)
        {
            var d = new GameObject("DelayedAction").AddComponent<DelayedAction>();
            d.Delay = seconds;
            d.Run = run;
        }

        private void Update()
        {
            Delay -= Time.unscaledDeltaTime;
            if (Delay > 0f) return;
            Run?.Invoke();
            Destroy(gameObject);
        }
    }
}
