using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Ninequeen.UnityView
{
    public sealed class NinequeenHudPointer : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler,
        IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler, IDropHandler
    {
        public Action Over;
        public Action Out;
        public Action<int> Click;
        public Action<Vector2> Begin;
        public Action<Vector2> Drag;
        public Action End;
        public Action Drop;

        public void OnPointerEnter(PointerEventData eventData) => Over?.Invoke();
        public void OnPointerExit(PointerEventData eventData) => Out?.Invoke();
        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Click?.Invoke(eventData.clickCount);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (eventData.button != PointerEventData.InputButton.Left || Begin == null) return;
            eventData.eligibleForClick = false;
            Begin(eventData.position);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Drag?.Invoke(eventData.position);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) End?.Invoke();
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left) Drop?.Invoke();
        }
    }
}
