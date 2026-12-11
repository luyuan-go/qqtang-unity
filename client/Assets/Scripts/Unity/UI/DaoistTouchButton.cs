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
