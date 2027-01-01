using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Qqtang.Core.Battle;

namespace Qqtang.UnityClient.UI
{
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
            local -= _rt.rect.center; // the point comes back relative to the pivot, and the pad hangs by its lower left corner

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
            Color dim = new Color(1f, 1f, 1f, 0.95f);
            Color lit = new Color(1f, 0.94f, 0.55f, 1f);
            if (_up != null) _up.color = CurrentDirection == BattleDirection.Up ? lit : dim;
            if (_down != null) _down.color = CurrentDirection == BattleDirection.Down ? lit : dim;
            if (_left != null) _left.color = CurrentDirection == BattleDirection.Left ? lit : dim;
            if (_right != null) _right.color = CurrentDirection == BattleDirection.Right ? lit : dim;
        }
    }
}
