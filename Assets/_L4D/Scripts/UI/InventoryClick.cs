using System;
using UnityEngine;
using UnityEngine.EventSystems;

namespace L4D
{
    // 인벤토리 화면(InventoryView)의 누를 수 있는 칸: 좌클릭·우클릭을 구분해 넘기고, 마우스가 올라와 있는지 알려 준다
    public class InventoryClick : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
    {
        public Action<PointerEventData.InputButton> onClick;
        public bool Hover { get; private set; }

        public void OnPointerClick(PointerEventData e) => onClick?.Invoke(e.button);
        public void OnPointerEnter(PointerEventData e) => Hover = true;
        public void OnPointerExit(PointerEventData e) => Hover = false;
        void OnDisable() => Hover = false;
    }
}
