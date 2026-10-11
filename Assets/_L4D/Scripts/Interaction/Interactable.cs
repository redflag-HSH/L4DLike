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

        // 씬에 배치된 줍기가 다 떨어졌을 때 모양·트리거를 끈다. 디스폰하지 않는다 —
        // NGO 는 in-scene 오브젝트를 클라이언트에서 디스폰만 하고 숨기지 않아 클라이언트 화면에 남던 버그(2026-10-02 보고).
        // 서버는 바로, 다른 피어는 복제된 남은 수량(0)으로 같은 함수를 부른다 (중간 참가자도 스폰 때 그 값으로)
        protected void ShowDepleted(bool depleted)
        {
            foreach (Renderer r in GetComponentsInChildren<Renderer>(true)) r.enabled = !depleted;
            foreach (Collider c in GetComponentsInChildren<Collider>(true)) c.enabled = !depleted;
        }
    }
}
