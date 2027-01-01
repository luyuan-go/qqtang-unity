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
