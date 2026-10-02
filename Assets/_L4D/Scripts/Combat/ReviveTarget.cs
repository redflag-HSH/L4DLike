using UnityEngine;

namespace L4D
{
    // 다운된 생존자에게 붙은 소생 트리거 (E 홀드 5초). 봇도 Interactor 로 같은 경로를 쓴다.
    public class ReviveTarget : Interactable
    {
        public SurvivorHealth owner;
        Collider _trigger;

        void Awake()
        {
            if (owner == null) owner = GetComponentInParent<SurvivorHealth>();
            _trigger = GetComponent<Collider>();
            holdDuration = 5f;
        }

        void Update()
        {
            if (_trigger != null) _trigger.enabled = owner != null && owner.IsIncapacitated;
        }

        public override bool CanInteract(Interactor who) =>
            owner != null && owner.IsIncapacitated && !owner.IsDead && who.transform != owner.transform;

        public override string GetPrompt(Interactor who)
        {
            var s = owner.GetComponent<Survivor>();
            return $"{(s != null ? s.displayName : "생존자")} 소생시키기";
        }

        public override Vector3 FocusPoint => owner.transform.position + Vector3.up * 0.5f;

        public override void OnHoldTick(Interactor who, float progress01) => owner.BeingRevivedProgress = progress01;
        public override void OnHoldCancel(Interactor who) => owner.BeingRevivedProgress = 0f;

        public override void Interact(Interactor who) => owner.Revive();
    }
}
