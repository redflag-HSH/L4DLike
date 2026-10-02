using Unity.Netcode;
using Unity.Netcode.Components;
using UnityEngine;

namespace L4D
{
    // CharacterController 기반 이동. 플레이어/봇 컨트롤러가 SetMoveInput 으로 목표 방향만 넘기고,
    // 실제 속도는 가속/감속 관성을 거쳐 따라간다.
    // 네트워크: 소유자(그 플레이어의 클라이언트, 봇이면 서버)만 시뮬레이션하고 NetworkTransform(Owner 권한)으로 위치를 보낸다.
    //   다른 피어는 보간된 위치에서 속도를 역산해 애니메이션/발소리에 쓴다.
    //   서버가 정하는 힘(스모커 혀·끌면서 소생의 강제 속도, 넉백, 순간이동)은 NetworkVariable/RPC 로 소유자에게 전달한다.
    [RequireComponent(typeof(CharacterController))]
    public class SurvivorMotor : NetBehaviour
    {
        [Header("Speed (m/s)")]
        public float runSpeed = 5.2f;
        public float sprintSpeed = 7.6f;
        public float crouchSpeed = 2.2f;
        [Range(0.3f, 1f)] public float backpedalMultiplier = 0.8f;

        [Header("Inertia (m/s²)")]
        public float groundAcceleration = 16f;
        public float groundDeceleration = 13f;
        public float airAcceleration = 4f;
        [Tooltip("스프린트 중 방향 전환이 둔해지는 정도 (0 = 그대로)")]
        [Range(0f, 1f)] public float sprintTurnDrag = 0.5f;

        [Header("Jump / Gravity")]
        public float gravity = -22f;
        public float jumpHeight = 1.1f;

        [Header("Crouch")]
        public float standHeight = 1.8f;
        public float crouchHeight = 1.2f;
        public float crouchTransitionSpeed = 8f;
        [Tooltip("다운/헌터에게 깔림 시 캡슐 높이 (그 위로 팀원이 쏠 수 있게)")]
        public float proneHeight = 0.7f;

        [Header("External Impulse")]
        [Tooltip("넉백 속도 감쇠 (1/s)")]
        public float impulseDamping = 5f;

        [Header("Drag Revive")]
        [Tooltip("다운된 팀원을 끌며 소생할 때 속도 (스프린트/점프 불가)")]
        public float dragSpeed = 2.4f;
        [Tooltip("끌려가는 쪽이 끄는 사람 반대쪽으로 도는 속도")]
        public float draggedTurnSharpness = 8f;

        [Tooltip("캐릭터 위에 올라탔을 때 밀려나는 속도")]
        public float characterSlideSpeed = 4f;

        [Header("Body Block (좀비)")]
        public float bodyBlockRadius = 0.75f;
        [Range(0f, 1f)] public float bodyBlockStrength = 0.8f;
        static readonly Collider[] BlockBuffer = new Collider[16];

        public CharacterController Controller { get; private set; }
        public Vector3 Velocity { get; private set; }
        public Vector3 PlanarVelocity => new Vector3(Velocity.x, 0f, Velocity.z);
        public bool IsGrounded { get; private set; } = true;
        public bool IsCrouching { get; private set; }
        public bool IsSprinting { get; private set; }
        // 0 = 서있음, 1 = 완전히 앉음 (카메라/비주얼 보간용)
        public float CrouchAmount { get; private set; }

        // 체력 등 외부 요인에 의한 속도 배율 (절뚝임, 부머 등). 모든 피어에서 복제된 체력으로 계산된다
        public float SpeedMultiplier { get; set; } = 1f;
        // 다운/잡힘 상태 등에서 입력을 무시
        public bool InputLocked { get; set; }
        // 누운 자세 (캡슐을 낮춘다)
        public bool Prone { get; set; }
        float _prone;

        // --- 소유자 → 모두: 표시용 상태 ---
        readonly NetworkVariable<MotorNet> _state = new NetworkVariable<MotorNet>(new MotorNet { grounded = true }, Everyone, OwnerWrite);
        // --- 서버 → 소유자: 서버가 정하는 이동 ---
        readonly NetworkVariable<bool> _forcedOn = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<Vector3> _forced = new NetworkVariable<Vector3>(Vector3.zero, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _dragging = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        // 팀원을 붙잡고 끄는 중 (ReviveTarget 이 서버에서 설정)
        public bool IsDragging
        {
            get => _dragging.Value;
            set
            {
                if (Auth && _dragging.Value != value) _dragging.Value = value;
            }
        }

        // 스모커 혀 등으로 끌려갈 때: 입력/관성 대신 이 속도로 이동 (null = 해제). 서버에서 설정
        public Vector3? ForcedVelocity
        {
            get => _forcedOn.Value ? _forced.Value : (Vector3?)null;
            set
            {
                if (!Auth) return;
                bool on = value.HasValue;
                if (_forcedOn.Value != on) _forcedOn.Value = on;
                if (on && (_forced.Value - value.Value).sqrMagnitude > 0.0004f) _forced.Value = value.Value;
            }
        }

        Vector3 _planar;
        float _verticalSpeed;
        bool _onCharacter;
        Vector3 _slideDirection;
        Vector3 _external;
        Vector3 _desiredDirection;
        bool _wantSprint, _wantCrouch, _jumpRequested;
        NetworkTransform _netTransform;
        SurvivorHealth _health;
        Vector3 _lastProxyPos;
        bool _proxyInit;

        void Awake()
        {
            Controller = GetComponent<CharacterController>();
            Controller.height = standHeight;
            Controller.center = new Vector3(0f, standHeight * 0.5f, 0f);
            _netTransform = GetComponent<NetworkTransform>();
            _health = GetComponent<SurvivorHealth>();
        }

        // worldDirection: 크기 0~1 의 수평 방향
        public void SetMoveInput(Vector3 worldDirection, bool sprint, bool crouch)
        {
            worldDirection.y = 0f;
            _desiredDirection = Vector3.ClampMagnitude(worldDirection, 1f);
            _wantSprint = sprint;
            _wantCrouch = crouch;
        }

        public void Jump() => _jumpRequested = true;

        // 넉백 (탱크 펀치, 부머 폭발). 서버에서 부르면 소유자에게 전달된다
        public void AddImpulse(Vector3 velocity)
        {
            if (Owner) ApplyImpulse(velocity);
            else if (IsSpawned && Auth) ImpulseRpc(velocity);
        }

        [Rpc(SendTo.Owner)]
        void ImpulseRpc(Vector3 velocity) => ApplyImpulse(velocity);

        void ApplyImpulse(Vector3 velocity)
        {
            _external += new Vector3(velocity.x, 0f, velocity.z);
            if (velocity.y > 0f) _verticalSpeed = Mathf.Max(_verticalSpeed, velocity.y);
        }

        // 순간이동 (봇 따라잡기, 디버그). 소유자가 아니면 소유자에게 요청
        public void Teleport(Vector3 position)
        {
            if (!Owner)
            {
                if (IsSpawned && Auth) TeleportRpc(position);
                return;
            }
            Controller.enabled = false;
            transform.position = position;
            Controller.enabled = true;
            _planar = Vector3.zero;
            _external = Vector3.zero;
            _verticalSpeed = 0f;
            // 보간으로 미끄러지지 않게 원격 피어에는 순간이동으로 알린다
            if (IsSpawned && _netTransform != null && _netTransform.CanCommitToTransform)
                _netTransform.Teleport(position, transform.rotation, transform.localScale);
        }

        [Rpc(SendTo.Owner)]
        void TeleportRpc(Vector3 position) => Teleport(position);

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (!Owner)
            {
                UpdateProxy(dt);
                return;
            }

            UpdateCrouch(dt);

            Vector3 dir = InputLocked ? Vector3.zero : _desiredDirection;
            IsSprinting = _wantSprint && !IsCrouching && !IsDragging && IsGrounded && dir.sqrMagnitude > 0.1f;

            float speed = IsCrouching ? crouchSpeed : IsSprinting ? sprintSpeed : runSpeed;
            if (IsDragging) speed = Mathf.Min(speed, dragSpeed);
            // 몸이 보는 방향 기준 뒷걸음질은 느리게
            float back = Vector3.Dot(dir.normalized, transform.forward);
            if (back < -0.3f) speed *= backpedalMultiplier;
            Vector3 target = dir * (speed * SpeedMultiplier);

            // 가속/감속 관성: 목표 속도가 현재보다 빠르면 가속, 아니면 감속 값으로 따라간다
            float accel;
            if (!IsGrounded) accel = airAcceleration;
            else accel = target.sqrMagnitude >= _planar.sqrMagnitude ? groundAcceleration : groundDeceleration;

            // 스프린트 중 급격한 방향 전환은 더 둔하게 (속도 벡터 회전에 드래그)
            if (IsSprinting && _planar.sqrMagnitude > 1f)
            {
                float align = Vector3.Dot(_planar.normalized, target.normalized);
                accel *= Mathf.Lerp(1f - sprintTurnDrag, 1f, (align + 1f) * 0.5f);
            }
            _planar = Vector3.MoveTowards(_planar, target, accel * dt);
            _planar = ApplyBodyBlock(_planar);
            Vector3? forced = ForcedVelocity;
            if (forced.HasValue) _planar = new Vector3(forced.Value.x, 0f, forced.Value.z);

            // 수직
            if (IsGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;
            if (_jumpRequested && IsGrounded && !IsCrouching && !InputLocked && !IsDragging)
                _verticalSpeed = Mathf.Sqrt(2f * jumpHeight * -gravity);
            _jumpRequested = false;
            _verticalSpeed += gravity * dt;

            // 외부 임펄스 감쇠
            _external = Vector3.MoveTowards(_external, Vector3.zero, _external.magnitude * impulseDamping * dt + (IsGrounded ? 2f * dt : 0f));

            Vector3 motion = (_planar + _external + Vector3.up * _verticalSpeed) * dt;
            Vector3 before = transform.position;
            _onCharacter = false;
            Controller.Move(motion);
            IsGrounded = Controller.isGrounded && !_onCharacter;
            // 좀비/팀원 머리 위에 올라서지 못하게 바깥으로 미끄러뜨린다
            if (_onCharacter) _external += _slideDirection * (characterSlideSpeed * dt * 8f);

            // 실제 이동량 기반 속도 (벽에 막히면 관성도 사라지게)
            Vector3 actual = (transform.position - before) / dt;
            Velocity = actual;
            Vector3 actualPlanar = new Vector3(actual.x, 0f, actual.z);
            if (actualPlanar.sqrMagnitude < _planar.sqrMagnitude)
                _planar = Vector3.ClampMagnitude(_planar, actualPlanar.magnitude + 0.5f);
            if ((Controller.collisionFlags & CollisionFlags.Above) != 0 && _verticalSpeed > 0f)
                _verticalSpeed = 0f;

            FaceAwayFromDragger(dt);
            PublishState();
        }

        // 끌려가는 쪽: 어깨를 잡혀 끌려가는 자세 → 끄는 사람 반대쪽을 본다 (소유자가 회전을 정한다)
        void FaceAwayFromDragger(float dt)
        {
            Survivor dragger = _health != null ? _health.DraggedBy : null;
            if (dragger == null) return;
            Vector3 d = transform.position - dragger.Position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.09f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(d), 1f - Mathf.Exp(-draggedTurnSharpness * dt));
        }

        void PublishState()
        {
            if (!IsSpawned) return;
            var s = new MotorNet { grounded = IsGrounded, crouching = IsCrouching, sprinting = IsSprinting };
            if (s.grounded != _state.Value.grounded || s.crouching != _state.Value.crouching || s.sprinting != _state.Value.sprinting)
                _state.Value = s;
        }

        // 원격 피어: 보간된 위치에서 속도를 역산하고, 복제된 앉기/스프린트 상태를 따른다
        void UpdateProxy(float dt)
        {
            MotorNet s = _state.Value;
            IsGrounded = s.grounded;
            IsCrouching = s.crouching;
            IsSprinting = s.sprinting;
            UpdateCrouchAmount(dt);

            Vector3 p = transform.position;
            if (!_proxyInit)
            {
                _proxyInit = true;
                _lastProxyPos = p;
            }
            Vector3 v = (p - _lastProxyPos) / dt;
            _lastProxyPos = p;
            // 순간이동/큰 보정은 속도로 치지 않는다
            if (v.sqrMagnitude > 400f) v = Vector3.zero;
            Velocity = Vector3.Lerp(Velocity, v, 1f - Mathf.Exp(-12f * dt));
        }

        public override void OnGainedOwnership()
        {
            // 원격에서 넘겨받으면 관성은 0 부터
            _planar = Vector3.zero;
            _external = Vector3.zero;
            _verticalSpeed = 0f;
        }

        public override void OnLostOwnership() => _proxyInit = false;

        // 좀비와는 물리 충돌하지 않고(밀림 방지), 좀비 쪽으로 파고드는 속도만 깎아 길을 막게 한다
        Vector3 ApplyBodyBlock(Vector3 velocity)
        {
            if (velocity.sqrMagnitude < 0.0001f) return velocity;
            int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up * 0.9f, bodyBlockRadius, BlockBuffer, 1 << Layers.Infected, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = BlockBuffer[i];
                Vector3 other = c.attachedRigidbody != null ? c.attachedRigidbody.position : c.transform.position;
                Vector3 d = other - transform.position;
                d.y = 0f;
                float dist = d.magnitude;
                if (dist < 0.01f) continue;
                d /= dist;
                float into = Vector3.Dot(velocity, d);
                if (into > 0f) velocity -= d * (into * bodyBlockStrength);
            }
            return velocity;
        }

        void OnControllerColliderHit(ControllerColliderHit hit)
        {
            int layer = hit.collider.gameObject.layer;
            if ((layer != Layers.Infected && layer != Layers.Survivor) || hit.normal.y < 0.4f) return;
            _onCharacter = true;
            Vector3 away = transform.position - hit.collider.bounds.center;
            away.y = 0f;
            _slideDirection = away.sqrMagnitude > 0.0001f ? away.normalized : transform.forward;
        }

        void UpdateCrouch(float dt)
        {
            // 팀원을 붙잡고 끌 때는 허리를 숙인다
            if (_wantCrouch || IsDragging) IsCrouching = true;
            else if (IsCrouching && CanStandUp()) IsCrouching = false;
            UpdateCrouchAmount(dt);
        }

        void UpdateCrouchAmount(float dt)
        {
            CrouchAmount = Mathf.MoveTowards(CrouchAmount, IsCrouching ? 1f : 0f, crouchTransitionSpeed * dt);
            _prone = Mathf.MoveTowards(_prone, Prone ? 1f : 0f, crouchTransitionSpeed * dt);
            float h = Mathf.Lerp(Mathf.Lerp(standHeight, crouchHeight, CrouchAmount), proneHeight, _prone);
            Controller.height = h;
            Controller.center = new Vector3(0f, h * 0.5f, 0f);
        }

        bool CanStandUp()
        {
            float r = Controller.radius * 0.95f;
            Vector3 bottom = transform.position + Vector3.up * (Controller.height - r);
            float castDistance = standHeight - Controller.height;
            return castDistance <= 0.01f ||
                   !Physics.SphereCast(bottom, r, Vector3.up, out _, castDistance, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
        }
    }
}
