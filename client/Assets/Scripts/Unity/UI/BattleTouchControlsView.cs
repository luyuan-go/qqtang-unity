using System;
using Qqtang.Core.Battle;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Three-platform (Android / iOS / WeChat & Douyin MiniGame / PC touch-preview) battle touch HUD:
    ///   - Bottom-left: Daoist jade-arrow D-Pad / smooth drag thumbpad (uses ui/touch/up,down,left,right)
    ///   - Bottom-right: Tactile Daoist bubble Drop-Bomb medallion + quick Needle / Skill / Prop buttons
    /// </summary>
    public sealed class BattleTouchControlsView
    {
        public readonly RectTransform Root;

        private readonly DaoistTouchPad _pad;
        private bool _bombQueued;
        private int _mode; // 0 = Auto (mobile/touch), 1 = Always On, 2 = Always Off

        public BattleDirection ActiveDirection =>
            Root.gameObject.activeInHierarchy && _pad != null ? _pad.CurrentDirection : BattleDirection.None;

        public bool ConsumeBombPressed()
        {
            bool v = _bombQueued;
            _bombQueued = false;
            return v;
        }

        public BattleTouchControlsView(Transform parent, UiContext ctx)
        {
            Root = UiFactory.CreateEmpty(parent, "MobileTouchControls");
            UiFactory.Stretch(Root);
            Root.gameObject.AddComponent<SafeAreaFitter>();

            // --- Bottom-Left Daoist 4-Direction Touch Pad ---
            var padRoot = new GameObject("TouchDPad", typeof(RectTransform), typeof(Image), typeof(DaoistTouchPad));
            padRoot.transform.SetParent(Root, false);
            var padRt = padRoot.GetComponent<RectTransform>();
            padRt.anchorMin = new Vector2(0f, 0f);
            padRt.anchorMax = new Vector2(0f, 0f);
            padRt.pivot = new Vector2(0f, 0f);
            padRt.anchoredPosition = new Vector2(26f, 74f);
            padRt.sizeDelta = new Vector2(186f, 186f);

            var padBg = padRoot.GetComponent<Image>();
            padBg.sprite = ctx.Art.GetSoftRingSprite();
            padBg.color = new Color(0.14f, 0.42f, 0.34f, 0.46f);

            _pad = padRoot.GetComponent<DaoistTouchPad>();

            // Four jade directional arrow indicators around the pad
            var upImg = CreateArrow(padRt, "Up", ctx.Art.GetUiIconSprite("ui/touch/up"), new Vector2(0f, 56f));
            var downImg = CreateArrow(padRt, "Down", ctx.Art.GetUiIconSprite("ui/touch/down"), new Vector2(0f, -56f));
            var leftImg = CreateArrow(padRt, "Left", ctx.Art.GetUiIconSprite("ui/touch/left"), new Vector2(-56f, 0f));
            var rightImg = CreateArrow(padRt, "Right", ctx.Art.GetUiIconSprite("ui/touch/right"), new Vector2(56f, 0f));

            // Center thumb nub
            var knobGo = new GameObject("Knob", typeof(RectTransform), typeof(Image));
            knobGo.transform.SetParent(padRt, false);
            var knobRt = knobGo.GetComponent<RectTransform>();
            knobRt.anchorMin = knobRt.anchorMax = new Vector2(0.5f, 0.5f);
            knobRt.sizeDelta = new Vector2(52f, 52f);
            var knobImg = knobGo.GetComponent<Image>();
            knobImg.sprite = ctx.Art.GetSoftGlowSprite();
            knobImg.color = new Color(0.95f, 0.84f, 0.42f, 0.72f);
            knobImg.raycastTarget = false;

            _pad.Configure(knobRt, upImg, downImg, leftImg, rightImg);

            // --- Bottom-Right Action Cluster (Big Drop-Bomb Medallion + Satellite Quick Buttons) ---
            var rightRoot = UiFactory.CreateEmpty(Root, "TouchActionCluster");
            rightRoot.anchorMin = new Vector2(1f, 0f);
            rightRoot.anchorMax = new Vector2(1f, 0f);
            rightRoot.pivot = new Vector2(1f, 0f);
            rightRoot.anchoredPosition = new Vector2(-24f, 72f);
            rightRoot.sizeDelta = new Vector2(210f, 196f);

            // Primary Bomb Button (96x96 jade medallion + Daoist Taiji bubble icon)
            CreateTouchActionButton(
                rightRoot,
                "TouchBombBtn",
                new Vector2(-58f, 58f),
                96f,
                ctx.Art.GetAnimatedBubbleSprite(0, 0),
                "放泡",
                new Color(0.14f, 0.50f, 0.42f, 0.86f),
                () => _bombQueued = true);

            // Satellite 1: Needle self-rescue (top-left of bomb)
            CreateTouchActionButton(
                rightRoot,
                "TouchNeedleBtn",
                new Vector2(-148f, 92f),
                60f,
                ctx.Art.GetPickupSprite(63, UiFactory.GoldOnDark),
                "扎针",
                new Color(0.18f, 0.42f, 0.48f, 0.84f),
                () => ctx.App.TriggerBattleWorldItem(63));

            // Satellite 2: Mode Skill / Prepared Prop (above bomb)
            CreateTouchActionButton(
                rightRoot,
                "TouchSkillBtn",
                new Vector2(-92f, 152f),
                60f,
                ctx.Art.GetUiIconSprite("ui/actions/play") ?? ctx.Art.GetSoftGlowSprite(),
                "绝技",
                new Color(0.68f, 0.28f, 0.18f, 0.86f),
                () => ctx.App.TriggerBattleModeSkill());

            // Satellite 3: Projectile / Dart / Axe (left of bomb)
            CreateTouchActionButton(
                rightRoot,
                "TouchProjBtn",
                new Vector2(-152f, 24f),
                56f,
                ctx.Art.GetPickupSprite(44, UiFactory.GoldOnDark),
                "飞镖",
                new Color(0.24f, 0.36f, 0.42f, 0.84f),
                () => ctx.App.TriggerBattleProjectileItem());

            SetMode(0);
        }

        private static Image CreateArrow(RectTransform parent, string name, Sprite sprite, Vector2 pos)
        {
            var go = new GameObject("Arrow_" + name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(54f, 54f);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.preserveAspect = true;
            img.color = new Color(1f, 1f, 1f, 0.82f);
            img.raycastTarget = false;
            return img;
        }

        private static void CreateTouchActionButton(
            RectTransform parent, string name, Vector2 anchoredPos, float size,
            Sprite icon, string label, Color bgTint, Action onPress)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(DaoistTouchButton));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.anchorMin = new Vector2(1f, 0f);
            rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = new Vector2(size, size);

            var bg = go.GetComponent<Image>();
            bg.sprite = UiFactory.Art != null ? UiFactory.Art.GetSoftRingSprite() : null;
            bg.color = bgTint;

            if (icon != null)
            {
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(rt, false);
                var irt = iconGo.GetComponent<RectTransform>();
                irt.anchorMin = irt.anchorMax = new Vector2(0.5f, 0.5f);
                irt.anchoredPosition = new Vector2(0f, 5f);
                irt.sizeDelta = new Vector2(size * 0.58f, size * 0.58f);
                var iImg = iconGo.GetComponent<Image>();
                iImg.sprite = icon;
                iImg.preserveAspect = true;
                iImg.raycastTarget = false;
            }

            var txt = UiFactory.CreateText(rt, label, size >= 80f ? 14 : 11, UiFactory.TextOnDark, TextAnchor.LowerCenter, FontStyle.Bold);
            UiFactory.Stretch(txt.rectTransform, 2f, 4f, 2f, 2f);
            var sh = txt.gameObject.AddComponent<Shadow>();
            sh.effectColor = new Color(0f, 0f, 0f, 0.75f);
            sh.effectDistance = new Vector2(1f, -1f);

            var btn = go.GetComponent<DaoistTouchButton>();
            btn.OnPress = onPress;
        }

        public void SetMode(int mode)
        {
            _mode = Mathf.Clamp(mode, 0, 2);
            RefreshVisibility();
        }

        public void RefreshVisibility()
        {
            bool show;
            if (_mode == 1) show = true;
            else if (_mode == 2) show = false;
            else show = Application.isMobilePlatform || Input.touchSupported;
            Root.gameObject.SetActive(show);
        }

        public void ResetInput()
        {
            _bombQueued = false;
            if (_pad != null) _pad.ResetState();
        }
    }

    /// <summary>
    /// Pointer-driven 4-way D-Pad / thumb joystick supporting multi-touch alongside action buttons.
    /// </summary>
    public sealed class DaoistTouchPad : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        public BattleDirection CurrentDirection { get; private set; } = BattleDirection.None;

        private RectTransform _rt;
        private RectTransform _knob;
        private Image _up, _down, _left, _right;
        private int _activePointerId = int.MinValue;

        public void Configure(RectTransform knob, Image up, Image down, Image left, Image right)
        {
            _rt = GetComponent<RectTransform>();
            _knob = knob;
            _up = up;
            _down = down;
            _left = left;
            _right = right;
            UpdateVisuals(Vector2.zero);
        }

        public void OnPointerDown(PointerEventData eventData)
        {
            if (_activePointerId != int.MinValue) return;
            _activePointerId = eventData.pointerId;
            EvaluatePointer(eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId) return;
            EvaluatePointer(eventData);
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            if (eventData.pointerId != _activePointerId) return;
            ResetState();
        }

        public void ResetState()
        {
            _activePointerId = int.MinValue;
            CurrentDirection = BattleDirection.None;
            UpdateVisuals(Vector2.zero);
        }

        private void EvaluatePointer(PointerEventData eventData)
        {
            if (_rt == null) _rt = GetComponent<RectTransform>();
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_rt, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return;

            const float deadZone = 14f;
            const float maxRadius = 56f;
            if (local.magnitude < deadZone)
            {
                CurrentDirection = BattleDirection.None;
            }
            else if (Mathf.Abs(local.x) >= Mathf.Abs(local.y))
            {
                CurrentDirection = local.x > 0f ? BattleDirection.Right : BattleDirection.Left;
            }
            else
            {
                CurrentDirection = local.y > 0f ? BattleDirection.Up : BattleDirection.Down;
            }
            UpdateVisuals(Vector2.ClampMagnitude(local, maxRadius));
        }

        private void UpdateVisuals(Vector2 knobOffset)
        {
            if (_knob != null) _knob.anchoredPosition = knobOffset;
            Color dim = new Color(1f, 1f, 1f, 0.70f);
            Color lit = new Color(1f, 0.94f, 0.55f, 1f);
            if (_up != null) _up.color = CurrentDirection == BattleDirection.Up ? lit : dim;
            if (_down != null) _down.color = CurrentDirection == BattleDirection.Down ? lit : dim;
            if (_left != null) _left.color = CurrentDirection == BattleDirection.Left ? lit : dim;
            if (_right != null) _right.color = CurrentDirection == BattleDirection.Right ? lit : dim;
        }
    }

    /// <summary>
    /// Low-latency PointerDown tactile trigger (fires immediately on finger touch rather than waiting for finger release).
    /// </summary>
    public sealed class DaoistTouchButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public Action OnPress;

        public void OnPointerDown(PointerEventData eventData)
        {
            transform.localScale = Vector3.one * 0.90f;
            OnPress?.Invoke();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            transform.localScale = Vector3.one;
        }
    }
}
