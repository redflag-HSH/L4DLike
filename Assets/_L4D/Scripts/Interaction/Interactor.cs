using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 주변 Interactable 중 시선에 가장 가까운 것을 포커스하고, E 로 사용한다 (홀드 지원).
    // 네트워크: 포커스와 E 입력은 소유자(플레이어)가, 사용/홀드 진행은 서버가 처리한다.
    //   플레이어가 E 를 누르면 BeginRpc → 서버가 검사 후 즉시 사용하거나 홀드를 시작하고, 떼면 CancelRpc.
    //   홀드 대상/시작 시각은 복제되어 진행 바·팔 자세(소생 끌기)·무기 집어넣기를 모든 피어가 같은 상태로 그린다.
    //   봇은 서버에서 BeginUse/TickHold 를 직접 부른다.
    public class Interactor : NetBehaviour
    {
        public float range = 2.3f;
        [Tooltip("플레이어: 시선 기준 (로컬 플레이어에 런타임 연결). 비우면 몸 방향 기준")]
        public ThirdPersonCamera viewCamera;
        // 이 클라이언트가 조종하는 플레이어면 E 입력을 읽는다 (Survivor 가 설정)
        [NonSerialized] public bool readInput;

        readonly NetworkVariable<NetworkBehaviourReference> _hold = new NetworkVariable<NetworkBehaviourReference>(default, Everyone, ServerWrite);
        readonly NetworkVariable<float> _holdStart = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _holdDuration = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        public Interactable Focus { get; private set; }
        public WeaponHandler Weapons { get; private set; }
        public bool IsHolding => HoldTarget != null;
        public Interactable HoldTarget => Auth ? _holdTarget : _hold.Value.TryGet(out Interactable t) ? t : null;
        public float HoldProgress
        {
            get
            {
                if (Auth) return _holdTarget != null ? _progress : 0f;
                return IsHolding && _holdDuration.Value > 0f ? Mathf.Clamp01((Net.Now - _holdStart.Value) / _holdDuration.Value) : 0f;
            }
        }
        // 사망/다운/제압 중엔 아무것도 사용할 수 없다 (소생·줍기·문·버튼 모두)
        public bool CanAct => _health == null || (!_health.IsDead && !_health.IsIncapacitated && !_health.IsPinned);

        Interactable _holdTarget;
        float _progress;
        // 서버: 입력으로 붙잡은 홀드 (서버가 매 프레임 진행). 봇은 false 로 두고 TickHold 를 직접 부른다
        bool _inputHold;
        // 소유자 클라이언트: 시작 요청을 보냈다
        bool _sentBegin;
        SurvivorHealth _health;
        static readonly Collider[] Buffer = new Collider[24];

        void Awake()
        {
            Weapons = GetComponent<WeaponHandler>();
            _health = GetComponent<SurvivorHealth>();
        }

        void Update()
        {
            if (readInput) UpdateInput();
            else Focus = null;

            // 서버: 플레이어 입력으로 시작한 홀드 진행
            if (Auth && _holdTarget != null && _inputHold)
            {
                if (!_holdTarget.CanInteract(this) || !InRange(_holdTarget)) CancelHold();
                else TickHold(Time.deltaTime);
            }
        }

        void UpdateInput()
        {
            InteractHighlight.Ensure(); // 내 생존자의 포커스/주변 물건 하이라이트 (로컬)
            if (!CanAct || PauseMenu.BlocksInput)
            {
                Focus = null;
                if (IsHolding || _sentBegin) RequestCancel();
                return;
            }
            Focus = FindFocus();

            var input = GameInput.I;
            if (IsHolding || _sentBegin)
            {
                if (!input.Held(input.Interact)) RequestCancel();
                return;
            }
            if (Focus == null || !input.Pressed(input.Interact)) return;
            RequestBegin(Focus);
        }

        void RequestBegin(Interactable target)
        {
            if (Auth)
            {
                BeginUse(target);
                _inputHold = _holdTarget != null;
                return;
            }
            if (!IsSpawned || !target.IsSpawned) return;
            _sentBegin = target.holdDuration > 0f;
            BeginRpc(new NetworkBehaviourReference(target));
        }

        void RequestCancel()
        {
            _sentBegin = false;
            if (Auth) CancelHold();
            else if (IsSpawned) CancelRpc();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void BeginRpc(NetworkBehaviourReference reference)
        {
            if (!reference.TryGet(out Interactable target))
            {
                Debug.LogWarning($"[Net] {name}: 상호작용 대상을 찾지 못함");
                return;
            }
            // 포커스는 콜라이더 기준(가장자리)이고 서버가 보는 위치는 조금 늦으므로 중심 거리에 여유를 둔다
            if (!InRange(target, 1.5f))
            {
                Debug.LogWarning($"[Net] {name}: {target.name} 사용 거부 (서버 기준 거리 {Vector3.Distance(target.FocusPoint, transform.position):F1}m)");
                return;
            }
            BeginUse(target);
            _inputHold = _holdTarget != null;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void CancelRpc() => CancelHold();

        // ---------------- Server ----------------

        // 봇/서버에서: 즉시 사용하거나 홀드 시작
        public void BeginUse(Interactable target)
        {
            if (!Auth || target == null || !CanAct || !target.CanInteract(this)) return;
            if (target.holdDuration <= 0f)
            {
                target.Interact(this);
                return;
            }
            CancelHold();
            _holdTarget = target;
            _progress = 0f;
            _inputHold = false;
            if (IsSpawned && target.IsSpawned)
            {
                _hold.Value = new NetworkBehaviourReference(target);
                _holdStart.Value = Net.Now;
                _holdDuration.Value = target.holdDuration;
            }
        }

        // 봇은 매 프레임 호출해서 홀드를 진행
        public void TickHold(float dt)
        {
            if (!Auth || _holdTarget == null) return;
            if (!CanAct)
            {
                CancelHold();
                return;
            }
            _progress += dt / _holdTarget.holdDuration;
            _holdTarget.OnHoldTick(this, _progress);
            if (_progress >= 1f)
            {
                Interactable t = _holdTarget;
                ClearHold();
                t.Interact(this);
            }
        }

        public void CancelHold()
        {
            if (!Auth)
            {
                if (readInput && (IsHolding || _sentBegin)) RequestCancel();
                return;
            }
            if (_holdTarget != null) _holdTarget.OnHoldCancel(this);
            ClearHold();
        }

        void ClearHold()
        {
            _holdTarget = null;
            _progress = 0f;
            _inputHold = false;
            if (IsSpawned && IsServer) _hold.Value = default;
        }

        bool InRange(Interactable i, float slack = 0.5f) => (i.FocusPoint - transform.position).sqrMagnitude <= (range + slack) * (range + slack);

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
