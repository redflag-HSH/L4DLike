using UnityEngine;

namespace L4D
{
    // 다운된 생존자에게 붙은 소생 트리거 (E 홀드 5초). 봇도 Interactor 로 같은 경로를 쓴다.
    // 배틀필드식 끌면서 소생: 홀드하는 동안 소생하는 사람은 총을 집어넣고 천천히 움직일 수 있고,
    // 다운된 팀원은 끈처럼 dragDistance 뒤에서 끌려온다 (벽은 CharacterController 가 막는다). E 를 떼면 그 자리에 놓는다.
    // 네트워크: 서버에서만 진행된다. 끄는 속도는 다운된 쪽 모터의 ForcedVelocity(서버 → 그 생존자의 소유자)로,
    // 끄는 사람의 웅크림/속도 제한은 IsDragging 으로 전달된다. 총 집어넣기와 팔 자세는 복제된 홀드 대상으로 각 피어가 계산한다.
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

        // 지금 붙잡고 있는 소생자 (서버)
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
            if (Auth && _reviver != null && Time.time - _lastTick > 0.25f) Release();
        }

        void OnDisable()
        {
            if (Auth) Release();
        }

        // 제압당한 팀원은 소생할 수 없고, 한 번에 한 명만 붙잡는다 (클라이언트는 복제된 DraggedBy 로 판단)
        public override bool CanInteract(Interactor who)
        {
            if (owner == null || !owner.IsIncapacitated || owner.IsDead || owner.IsPinned || who.transform == owner.transform) return false;
            // PVP: 적은 소생할 수 없다 (팀 라운드전 다운)
            if (GameRules.Pvp && GameRules.Enemies(who.GetComponent<Survivor>(), owner.GetComponent<Survivor>())) return false;
            if (Auth) return _reviver == null || _reviver == who;
            Survivor dragger = owner.DraggedBy;
            return dragger == null || dragger.transform == who.transform;
        }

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
            // 두 손으로 붙잡는다 (총은 WeaponHandler.Holstered 가 홀드 대상을 보고 집어넣는다)
            if (s.Items != null && s.Items.Equipped != ItemType.None) s.Items.Holster();
            if (s.Motor != null) s.Motor.IsDragging = true;
        }

        void Release()
        {
            if (_reviver != null)
            {
                var s = _reviver.GetComponent<Survivor>();
                if (s != null && s.Motor != null) s.Motor.IsDragging = false;
            }
            _reviver = null;
            if (owner == null) return;
            owner.DraggedBy = null;
            // 스모커 혀는 자기 속도를 쓰므로 건드리지 않는다
            if (_ownerMotor != null && !owner.IsPinned) _ownerMotor.ForcedVelocity = null;
        }

        // 끈처럼: dragDistance 보다 멀어지면 다운된 쪽을 당긴다 (회전은 끌려가는 쪽 소유자가 SurvivorMotor 에서)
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
                // 끌려가는 쪽이 원격 플레이어면 왕복 지연이 끼므로 보정 게인을 낮춰 출렁이지 않게 한다
                float gain = !owner.IsSpawned || owner.IsOwnedByServer ? 10f : 4f;
                velocity = Vector3.ClampMagnitude(lead + error * gain, maxDragSpeed);
            }
            _ownerMotor.ForcedVelocity = velocity;
        }
    }
}
