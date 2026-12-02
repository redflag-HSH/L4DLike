using UnityEngine;

namespace L4D
{
    // 상호작용 모션: 잡기(줍기) / 누르기(문·버튼·스위치·시설) / 조작(홀드하는 장치 — 하는 동안 왼손이 만짐)
    public enum InteractMotion : byte { Press, Grab, Work, Pick } // Pick = 두 손으로 자물쇠를 딴다 (락픽, 2026-12-01)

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
        // 손이 닿는 자리와 동작 (Interactor 손짓 → SurvivorModel 팔 IK). 홀드 대상은 홀드하는 동안 늘 Work
        public virtual Vector3 GesturePoint => FocusPoint;
        public virtual InteractMotion Motion => InteractMotion.Press;

        // 트리거 콜라이더 가운데 (원점이 바닥인 장치 — 버튼·무전기·스위치 — 의 손 자리). 콜라이더가 없으면 포커스 점
        protected Vector3 TriggerCenter()
        {
            Collider c = GetComponentInChildren<Collider>();
            return c != null && c.enabled ? c.bounds.center : FocusPoint;
        }
        // 서버에서만 호출된다
        public abstract void Interact(Interactor who);

        // 각 피어에서 바로 쓰는 대상 (로비 시설처럼 내 화면만 바뀌는 것 — 서버를 거치지 않는다). true 면 E 를 누른 소유자가 LocalInteract 를 부른다
        public virtual bool UseLocally => false;
        public virtual void LocalInteract(Interactor who) { }

        // 홀드 중 매 프레임 (소생/치료 등에서 대상 고정용). 서버
        public virtual void OnHoldTick(Interactor who, float progress01) { }
        public virtual void OnHoldCancel(Interactor who) { }

        // 서버: 처음 놓인 상태로 되돌린다 (PVP 라운드전이 라운드마다 — 다 떨어진 줍기를 다시 채우고 떨군 무기는 치운다)
        public virtual void ServerRestock() { }

        // 서버: 씬의 모든 줍기를 처음 상태로 (되돌린 수)
        public static int RestockAll()
        {
            if (!Net.IsAuthority) return 0;
            int n = 0;
            foreach (Interactable i in FindObjectsByType<Interactable>(FindObjectsSortMode.None))
            {
                i.ServerRestock();
                n++;
            }
            return n;
        }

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
