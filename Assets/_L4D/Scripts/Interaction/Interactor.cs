using UnityEngine;

namespace L4D
{
    // 주변 Interactable 중 시선에 가장 가까운 것을 포커스하고, E 로 사용한다 (홀드 지원).
    public class Interactor : MonoBehaviour
    {
        public float range = 2.3f;
        [Tooltip("플레이어: 시선 기준. 비우면 몸 방향 기준")]
        public ThirdPersonCamera viewCamera;
        [Tooltip("로컬 플레이어면 E 입력을 읽는다. 봇은 false 로 두고 코드로 호출")]
        public bool readInput = true;

        public Interactable Focus { get; private set; }
        public float HoldProgress { get; private set; }
        public WeaponHandler Weapons { get; private set; }
        public bool IsHolding => _holdTarget != null;
        public Interactable HoldTarget => _holdTarget;
        // 사망/다운/제압 중엔 아무것도 사용할 수 없다 (소생·줍기·문·버튼 모두)
        public bool CanAct => _health == null || (!_health.IsDead && !_health.IsIncapacitated && !_health.IsPinned);

        Interactable _holdTarget;
        SurvivorHealth _health;
        static readonly Collider[] Buffer = new Collider[24];

        void Awake()
        {
            Weapons = GetComponent<WeaponHandler>();
            _health = GetComponent<SurvivorHealth>();
        }

        void Update()
        {
            if (!readInput) return;
            if (!CanAct)
            {
                Focus = null;
                CancelHold();
                return;
            }
            Focus = FindFocus();

            var input = GameInput.I;
            if (_holdTarget != null)
            {
                if (!input.Held(input.Interact) || !_holdTarget.CanInteract(this) || !InRange(_holdTarget))
                    CancelHold();
                else TickHold(Time.deltaTime);
                return;
            }

            if (Focus == null || !input.Pressed(input.Interact)) return;
            BeginUse(Focus);
        }

        // 봇/코드에서: 즉시 사용하거나 홀드 시작
        public void BeginUse(Interactable target)
        {
            if (target == null || !CanAct || !target.CanInteract(this)) return;
            if (target.holdDuration <= 0f)
            {
                target.Interact(this);
                return;
            }
            _holdTarget = target;
            HoldProgress = 0f;
        }

        // 봇은 매 프레임 호출해서 홀드를 진행
        public void TickHold(float dt)
        {
            if (_holdTarget == null) return;
            if (!CanAct)
            {
                CancelHold();
                return;
            }
            HoldProgress += dt / _holdTarget.holdDuration;
            _holdTarget.OnHoldTick(this, HoldProgress);
            if (HoldProgress >= 1f)
            {
                Interactable t = _holdTarget;
                _holdTarget = null;
                HoldProgress = 0f;
                t.Interact(this);
            }
        }

        public void CancelHold()
        {
            if (_holdTarget != null) _holdTarget.OnHoldCancel(this);
            _holdTarget = null;
            HoldProgress = 0f;
        }

        bool InRange(Interactable i) => (i.FocusPoint - transform.position).sqrMagnitude <= (range + 0.5f) * (range + 0.5f);

        Interactable FindFocus()
        {
            Vector3 eye = transform.position + Vector3.up * 1.2f;
            Vector3 forward = viewCamera != null ? viewCamera.transform.forward : transform.forward;
            int n = Physics.OverlapSphereNonAlloc(eye, range, Buffer, 1 << Layers.Interactable, QueryTriggerInteraction.Collide);

            Interactable best = null;
            float bestScore = float.MinValue;
            for (int i = 0; i < n; i++)
            {
                var it = Buffer[i].GetComponentInParent<Interactable>();
                if (it == null || it.transform.IsChildOf(transform) || !it.CanInteract(this)) continue;
                Vector3 to = it.FocusPoint - eye;
                float dist = to.magnitude;
                float dot = dist > 0.01f ? Vector3.Dot(forward, to / dist) : 1f;
                if (dot < 0.3f && dist > 1.2f) continue;
                float score = dot * 2f - dist * 0.35f;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = it;
                }
            }
            return best;
        }
    }
}
