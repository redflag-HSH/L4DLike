using Unity.Netcode;
using UnityEngine;
using UnityEngine.Events;

namespace L4D
{
    // 크레센도 장치 (무전기/리프트 버튼 등): E 로 작동 → 패닉 이벤트. 한 번만 쓸 수 있다 (사용 여부는 복제)
    public class PanicTrigger : Interactable
    {
        public override Vector3 GesturePoint => TriggerCenter(); // 손은 장치 가운데로
        public string message = "구조 요청! 버텨라!";
        [Tooltip("연결된 크레센도 셔터 (선택)")]
        public CrescendoGate gate;
        [Tooltip("패닉 웨이브 수 (-1 = 디렉터 기본값)")]
        public int waves = -1;
        public UnityEvent onTriggered;

        readonly NetworkVariable<bool> _used = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        void Reset()
        {
            prompt = "무전기로 구조 요청";
        }

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && !_used.Value;

        public override void Interact(Interactor who)
        {
            if (_used.Value) return;
            _used.Value = true;
            NetFx.Sound(Sfx.Bank.panicButton, transform.position);
            if (AIDirector.I != null) AIDirector.I.TriggerPanic(message, waves);
            if (gate != null) gate.BeginOpening();
            onTriggered?.Invoke();
        }
    }
}
