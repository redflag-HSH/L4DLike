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
        // 마지막 즉시 사용의 손짓 (서버가 사용한 순간 씀 → 모든 피어가 같은 동작)
        readonly NetworkVariable<GestureNet> _gesture = new NetworkVariable<GestureNet>(default, Everyone, ServerWrite);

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
        SurvivorMotor _motor;
        SurvivorInventory _inventory;
        static readonly Collider[] Buffer = new Collider[24];

        void Awake()
        {
            Weapons = GetComponent<WeaponHandler>();
            _health = GetComponent<SurvivorHealth>();
            _inventory = GetComponent<SurvivorInventory>();
            _motor = GetComponent<SurvivorMotor>();
        }

        // 손짓하는 동안 몸을 대상 쪽으로 돌린다 (옆에 있는 물건에 왼손이 가슴을 가로질러 뻗지 않게).
        // 몸 방향은 소유자(플레이어 = 그 클라이언트, 봇 = 서버)가 정하고 NetworkTransform 으로 퍼진다. 움직이는 중·파쿠르·엎드림엔 안 돌린다
        void LateUpdate()
        {
            if (!Owner || !CanAct || !GetGesture(out Vector3 p, out _, out float w, out _) || w < 0.05f) return;
            if (_motor != null && (_motor.IsParkouring || _motor.InDive || new Vector2(_motor.Velocity.x, _motor.Velocity.z).sqrMagnitude > 1f)) return;
            Vector3 to = p - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.04f) return;
            float cur = transform.eulerAngles.y, target = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            if (Mathf.Abs(Mathf.DeltaAngle(cur, target)) < 8f) return;
            transform.rotation = Quaternion.Euler(0f, Mathf.MoveTowardsAngle(cur, target, 300f * w * Time.deltaTime), 0f);
        }

        void Update()
        {
            if (readInput) UpdateInput();
            else Focus = null;

            UpdateGesture();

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
            // 거치 무기를 잡은 동안 E 는 내리기 (PlayerController) — 방금 내린 E 로 다시 붙잡지 않게 잠깐 더
            if (Weapons != null && (Weapons.Mounted || Weapons.JustDismounted))
            {
                Focus = null;
                if (IsHolding || _sentBegin) RequestCancel();
                return;
            }
            if (!CanAct || PauseMenu.BlocksInput || LockpickGame.Active)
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
            if (Focus.UseLocally)
            {
                Focus.LocalInteract(this);
                Predict(Focus);
                if (IsSpawned) GestureRpc(Focus.GesturePoint, (byte)Focus.Motion); // 다른 사람 화면에도 누르는 손
                return;
            }
            if (Focus.holdDuration <= 0f) Predict(Focus); // 즉시 사용: 서버 답을 기다리지 않고 손을 뻗는다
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

        // 각 피어에서 바로 쓴 대상(로비 시설)의 손짓만 서버로 (모습만, 게임 규칙 없음)
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void GestureRpc(Vector3 point, byte kind) => ServerGesture(point, (InteractMotion)kind);

        // ---------------- Server ----------------

        // 봇/서버에서: 즉시 사용하거나 홀드 시작
        public void BeginUse(Interactable target)
        {
            if (!Auth || target == null || !CanAct || !target.CanInteract(this)) return;
            if (target.holdDuration <= 0f)
            {
                Vector3 point = target.GesturePoint; // 줍기는 Interact 뒤에 숨거나 사라질 수 있어 먼저
                InteractMotion motion = target.Motion;
                target.Interact(this);
                ServerGesture(point, motion);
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

        // ---------------- 손짓 (상호작용 모션) ----------------
        // 즉시 사용 = 짧은 손짓 한 번(잡기 0.62초 · 누르기 0.5초), 홀드(장치·무전기 — 소생 빼고) = 하는 동안 왼손이 장치를 만진다(Work).
        // 서버가 _gesture 를 쓰면 모든 피어가 재생하고, 조종하는 플레이어는 E 를 누른 순간 미리 재생한다(그 뒤 오는 서버 값은 건너뜀).
        // 그리는 쪽은 SurvivorModel(왼손 IK·상체 숙임·무릎 굽힘), 총 내리기는 WeaponHandler
        public const float GrabTime = 0.62f, PressTime = 0.5f;
        float _gStart = -10f, _predictedAt = -10f, _lastGestureStart = -1f, _work;
        Vector3 _gPoint, _workPoint;
        InteractMotion _gKind, _workKind = InteractMotion.Work;

        void ServerGesture(Vector3 point, InteractMotion kind)
        {
            if (!Auth) return;
            if (IsSpawned) _gesture.Value = new GestureNet { point = point, start = Net.Now, kind = (byte)kind };
            else StartGesture(point, kind, 0f); // 오프라인
        }

        void Predict(Interactable target)
        {
            _predictedAt = Time.time;
            StartGesture(target.GesturePoint, target.Motion, 0f);
        }

        void StartGesture(Vector3 point, InteractMotion kind, float age)
        {
            _gPoint = point;
            _gKind = kind;
            _gStart = Time.time - Mathf.Max(0f, age);
        }

        void UpdateGesture()
        {
            if (IsSpawned)
            {
                GestureNet g = _gesture.Value;
                if (g.start != _lastGestureStart)
                {
                    _lastGestureStart = g.start;
                    float age = Net.Now - g.start;
                    bool predicted = readInput && Time.time - _predictedAt < 0.8f;
                    if (!predicted && g.start > 0f && age < 0.5f) StartGesture(g.point, (InteractMotion)g.kind, age);
                }
            }
            // 장치 홀드: 붙잡는 동안 왼손을 장치에 (소생은 두 손으로 어깨 — SurvivorModel 이 따로)
            // 락픽: 따는 동안 두 손을 자물쇠에 (Pick — 복제된 SurvivorInventory.PickTarget)
            Interactable hold = HoldTarget;
            Interactable pick = _inventory != null ? _inventory.PickTarget : null;
            bool working = pick != null || (hold != null && !(hold is ReviveTarget));
            if (pick != null)
            {
                _workPoint = pick is ILockpickable l ? l.LockPoint : pick.GesturePoint;
                _workKind = InteractMotion.Pick;
            }
            else if (working)
            {
                _workPoint = hold.GesturePoint;
                _workKind = InteractMotion.Work;
            }
            _work = Mathf.MoveTowards(_work, working ? 1f : 0f, Time.deltaTime * 4f);
        }

        // 지금 손짓 (없으면 false). weight = 손이 대상까지 간 정도 0~1, phase = 한 번짜리 손짓의 진행도(조작은 시각)
        public bool GetGesture(out Vector3 point, out InteractMotion kind, out float weight, out float phase)
        {
            float duration = _gKind == InteractMotion.Grab ? GrabTime : PressTime;
            float t = (Time.time - _gStart) / duration;
            if (t >= 0f && t < 1f)
            {
                point = _gPoint;
                kind = _gKind;
                phase = t;
                // 뻗기 0~38% → 닿아 있음 → 60~100% 거둬들임
                weight = t < 0.38f ? Mathf.SmoothStep(0f, 1f, t / 0.38f) : t < 0.6f ? 1f : Mathf.SmoothStep(1f, 0f, (t - 0.6f) / 0.4f);
                return true;
            }
            point = _workPoint;
            kind = _workKind;
            phase = Time.time;
            weight = Mathf.SmoothStep(0f, 1f, _work);
            return weight > 0.001f;
        }

        // 손짓 동안 총구를 내린다 (WeaponHandler)
        public bool GestureLowers => GetGesture(out _, out _, out float w, out _) && w > 0.02f;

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
