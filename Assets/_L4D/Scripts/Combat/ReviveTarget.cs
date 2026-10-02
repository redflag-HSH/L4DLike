using UnityEngine;

namespace L4D
{
    // 다운된 생존자에게 붙은 소생 트리거 (E 홀드 5초). 봇도 Interactor 로 같은 경로를 쓴다.
    // 배틀필드식 끌면서 소생: 홀드하는 동안 소생하는 사람은 총을 집어넣고 천천히 움직일 수 있고,
    // 다운된 팀원은 끈처럼 dragDistance 뒤에서 끌려온다 (벽은 CharacterController 가 막는다). E 를 떼면 그 자리에 놓는다.
    public class ReviveTarget : Interactable
    {
        public SurvivorHealth owner;
        [Tooltip("끌 때 두 사람 사이 거리 (m)")]
        public float dragDistance = 1f;
        [Tooltip("끌려가는 최대 속도 (m/s)")]
        public float maxDragSpeed = 4f;

        Collider _trigger;
        SurvivorMotor _ownerMotor;
        Interactor _reviver;
        float _lastTick;

        // 지금 붙잡고 있는 소생자 (ArmRig 손 위치, HUD)
        public Interactor Reviver => _reviver;

        void Awake()
        {
            if (owner == null) owner = GetComponentInParent<SurvivorHealth>();
            if (owner != null) _ownerMotor = owner.GetComponent<SurvivorMotor>();
            _trigger = GetComponent<Collider>();
            holdDuration = 5f;
        }

        void Update()
        {
            if (_trigger != null) _trigger.enabled = owner != null && owner.IsIncapacitated;
            // 소생자가 취소 없이 홀드를 멈춘 경우 (봇이 다른 일로 넘어감 등) 끌림 상태를 남기지 않는다
            if (_reviver != null && Time.time - _lastTick > 0.25f) Release();
        }

        void OnDisable() => Release();

        // 제압당한 팀원은 소생할 수 없고, 한 번에 한 명만 붙잡는다
        public override bool CanInteract(Interactor who) =>
            owner != null && owner.IsIncapacitated && !owner.IsDead && !owner.IsPinned && who.transform != owner.transform &&
            (_reviver == null || _reviver == who);

        public override string GetPrompt(Interactor who)
        {
            var s = owner.GetComponent<Survivor>();
            return $"{(s != null ? s.displayName : "생존자")} 소생 (홀드 · 끌고 이동 가능)";
        }

        public override Vector3 FocusPoint => owner.transform.position + Vector3.up * 0.5f;

        public override void OnHoldTick(Interactor who, float progress01)
        {
            owner.BeingRevivedProgress = progress01;
            if (_reviver != who) Grab(who);
            _lastTick = Time.time;
            Drag(who);
        }

        public override void OnHoldCancel(Interactor who)
        {
            owner.BeingRevivedProgress = 0f;
            Release();
        }

        public override void Interact(Interactor who)
        {
            Release();
            owner.Revive();
        }

        void Grab(Interactor who)
        {
            Release();
            _reviver = who;
            var s = who.GetComponent<Survivor>();
            owner.DraggedBy = s;
            if (s == null) return;
            if (s.Items != null && s.Items.Equipped != ItemType.None) s.Items.Holster();
            if (s.Weapons != null) s.Weapons.Holstered = true; // 두 손으로 붙잡는다
            if (s.Motor != null) s.Motor.IsDragging = true;
        }

        void Release()
        {
            if (_reviver != null)
            {
                var s = _reviver.GetComponent<Survivor>();
                if (s != null)
                {
                    // 소생 중에 아이템을 꺼냈으면 그대로 둔다
                    if (s.Weapons != null && (s.Items == null || s.Items.Equipped == ItemType.None)) s.Weapons.Holstered = false;
                    if (s.Motor != null) s.Motor.IsDragging = false;
                }
            }
            _reviver = null;
            if (owner == null) return;
            owner.DraggedBy = null;
            // 스모커 혀는 자기 속도를 쓰므로 건드리지 않는다
            if (_ownerMotor != null && !owner.IsPinned) _ownerMotor.ForcedVelocity = null;
        }

        // 끈처럼: dragDistance 보다 멀어지면 다운된 쪽을 당긴다
        void Drag(Interactor who)
        {
            if (_ownerMotor == null) return;
            Vector3 d = owner.transform.position - who.transform.position;
            d.y = 0f;
            float dist = d.magnitude;
            Vector3 velocity = Vector3.zero;
            if (dist > dragDistance + 0.02f)
            {
                // 끄는 사람의 속도를 그대로 따라가고(뒤처짐 방지) 남은 거리만 보정한다
                Vector3 target = who.transform.position + d / dist * dragDistance;
                Vector3 error = target - owner.transform.position;
                error.y = 0f;
                var whoMotor = who.GetComponent<SurvivorMotor>();
                Vector3 lead = whoMotor != null ? whoMotor.PlanarVelocity : Vector3.zero;
                velocity = Vector3.ClampMagnitude(lead + error * 10f, maxDragSpeed);
            }
            _ownerMotor.ForcedVelocity = velocity;
            // 어깨를 잡혀 끌려가는 자세: 끄는 사람 반대쪽을 본다
            if (dist > 0.3f)
                owner.transform.rotation = Quaternion.Slerp(owner.transform.rotation, Quaternion.LookRotation(d / dist),
                    1f - Mathf.Exp(-8f * Time.deltaTime));
        }
    }
}
