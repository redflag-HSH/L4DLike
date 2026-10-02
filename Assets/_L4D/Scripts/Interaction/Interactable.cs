using UnityEngine;

namespace L4D
{
    // E 키 상호작용 대상. Interactable 레이어의 트리거 콜라이더가 필요하다.
    // 네트워크: 포커스/프롬프트는 각 클라이언트가 복제된 상태로 계산하고, 실제 사용(Interact/홀드 진행)은 서버에서만 일어난다.
    // 상태는 각 하위 클래스의 NetworkVariable 로 복제된다 (씬 오브젝트는 NetworkObject 가 붙은 in-scene 오브젝트).
    public abstract class Interactable : NetBehaviour
    {
        public string prompt = "사용";
        [Tooltip("0 = 즉시, >0 = E 를 누르고 있어야 하는 시간")]
        public float holdDuration = 0f;

        public virtual bool CanInteract(Interactor who) => isActiveAndEnabled;
        public virtual string GetPrompt(Interactor who) => prompt;
        public virtual Vector3 FocusPoint => transform.position;
        // 서버에서만 호출된다
        public abstract void Interact(Interactor who);

        // 홀드 중 매 프레임 (소생/치료 등에서 대상 고정용). 서버
        public virtual void OnHoldTick(Interactor who, float progress01) { }
        public virtual void OnHoldCancel(Interactor who) { }

        // 줍기 소리 (모두에게, 주운 사람에겐 가깝게)
        protected static void PickupSound(Interactor who, SoundDef def) => NetFx.SoundAttached(def, who, Vector3.up * 1f);
    }
}
