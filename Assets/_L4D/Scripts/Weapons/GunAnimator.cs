using UnityEngine;

namespace L4D
{
    // 총 자체의 애니메이션 (원본 에셋 클립: 볼트 후퇴 + 탄피 배출, 탄창 분리/삽입, 장전 손잡이).
    // WeaponModel 이 사격/재장전 단계에서 부른다 → 소유자와 원격 피어 모두 같은 시점에 재생 (총성/재장전 소리와 같은 이벤트)
    public class GunAnimator : MonoBehaviour
    {
        public const string Fire = "Fire", MagOut = "MagOut", MagIn = "MagIn", Charge = "Charge";
        static readonly int FireId = Animator.StringToHash(Fire), MagOutId = Animator.StringToHash(MagOut),
                            MagInId = Animator.StringToHash(MagIn), ChargeId = Animator.StringToHash(Charge);

        public Animator animator;
        [Tooltip("한 발에 탄피 하나 (방출량 0, 코드로 Emit)")]
        public ParticleSystem casing;
        [Tooltip("재장전 시작 때 떨어지는 탄창")]
        public ParticleSystem magDrop;

        public void Shot()
        {
            Trigger(FireId);
            if (casing != null && casing.gameObject.activeInHierarchy) casing.Emit(1);
        }

        public void ReloadStart()
        {
            Trigger(MagOutId);
            if (magDrop != null && magDrop.gameObject.activeInHierarchy) magDrop.Emit(1);
        }

        public void ReloadMid() => Trigger(MagInId);
        public void ReloadEnd() => Trigger(ChargeId);

        void Trigger(int id)
        {
            if (animator == null || !animator.isActiveAndEnabled) return;
            animator.ResetTrigger(FireId);
            animator.SetTrigger(id);
        }
    }
}
