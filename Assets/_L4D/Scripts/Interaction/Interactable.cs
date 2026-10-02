using UnityEngine;

namespace L4D
{
    // E 키 상호작용 대상. Interactable 레이어의 트리거 콜라이더가 필요하다.
    public abstract class Interactable : MonoBehaviour
    {
        public string prompt = "사용";
        [Tooltip("0 = 즉시, >0 = E 를 누르고 있어야 하는 시간")]
        public float holdDuration = 0f;

        public virtual bool CanInteract(Interactor who) => isActiveAndEnabled;
        public virtual string GetPrompt(Interactor who) => prompt;
        public virtual Vector3 FocusPoint => transform.position;
        public abstract void Interact(Interactor who);

        // 홀드 중 매 프레임 (소생/치료 등에서 대상 고정용)
        public virtual void OnHoldTick(Interactor who, float progress01) { }
        public virtual void OnHoldCancel(Interactor who) { }

        // 줍기 소리 (플레이어면 가깝게)
        protected static void PickupSound(Interactor who, SoundDef def)
        {
            var s = who.GetComponent<Survivor>();
            Sfx.PlayAttached(def, who.transform, Vector3.up * 1f, 1f, 1f, 0f, s != null && s.isPlayer);
        }
    }
}
