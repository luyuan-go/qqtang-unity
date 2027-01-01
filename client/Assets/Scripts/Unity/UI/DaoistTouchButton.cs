using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Qqtang.UnityClient.UI
{
    /// <summary>
    /// Low-latency PointerDown tactile trigger (fires immediately on finger touch rather than waiting for finger release).
    /// </summary>
    public sealed class DaoistTouchButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler
    {
        public Action OnPress;
        private Vector3 _rest;
        private bool _pressed;

        public void OnPointerDown(PointerEventData eventData)
        {
            if (!_pressed) _rest = transform.localScale;
            _pressed = true;
            transform.localScale = _rest * 0.90f;
            OnPress?.Invoke();
        }

        public void OnPointerUp(PointerEventData eventData)
        {
            _pressed = false;
            transform.localScale = _rest;
        }
    }
}
