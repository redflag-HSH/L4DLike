using System.Collections.Generic;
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
        [Tooltip("내리막/계단 끝에서 바닥에 붙이는 최대 거리 (CharacterController 는 내려가는 경사에서 떠서 공중 판정이 된다)")]
        public float groundSnapDistance = 0.5f;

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

        [Header("Parkour (Space = 뛰어넘기/올라서기, 스프린트 중 앉기 = 슬라이딩)")]
        [Tooltip("이 높이 이상 장애물부터 (낮은 턱은 스텝으로 넘는다)")]
        public float vaultMinHeight = 0.45f;
        [Tooltip("뛰어넘기 최대 높이. 윗면이 maxVaultDepth 안에서 끝나면 넘고, 아니면 올라선다")]
        public float vaultMaxHeight = 1.35f;
        public float maxVaultDepth = 1.9f;
        [Tooltip("올라서기 최대 높이 (손이 닿는 턱). 공중에서 붙잡으면 +0.4m")]
        public float mantleMaxHeight = 2.25f;
        public float vaultDuration = 0.55f;
        public float mantleDuration = 0.45f;
        public float mantleDurationPerMeter = 0.22f;
        [Tooltip("이 속도 이상 스프린트 중 앉기 → 슬라이딩")]
        public float slideMinSpeed = 5.6f;
        public float slideDuration = 0.85f;
        public float slideBoost = 1.12f;
        [Tooltip("슬라이딩 캡슐 높이 (1.1m 틈 밑을 지난다)")]
        public float slideHeight = 0.85f;
        public float parkourCooldown = 0.25f;

        [Header("Dive (Space 두 번 = 그 방향으로 뛰어들기, Helldivers 2 식)")]
        [Tooltip("뛰어드는 수평 속도 (지금 그 방향 속도가 더 빠르면 그대로)")]
        public float diveSpeed = 7.2f;
        [Tooltip("뛰어들 때 위로 붙는 속도 (점프 중이면 더 큰 쪽)")]
        public float diveUpSpeed = 4.2f;
        [Tooltip("점프 후 이 시간 안이면 공중에서도 뛰어든다")]
        public float diveAirWindow = 0.6f;
        [Tooltip("뛰어드는 동안 캡슐 높이 (몸을 눕힌다)")]
        public float diveHeight = 0.9f;
        [Tooltip("착지 후 배로 미끄러지며 줄어드는 속도 (m/s²)")]
        public float proneSlideDecel = 10f;
        [Tooltip("엎드린 뒤 이 시간이 지나야 점프로 일어선다 (착지 직후 두 번째 Space 로 바로 서지 않게)")]
        public float proneMinTime = 0.35f;
        public float getUpDuration = 0.45f;
        public float diveCooldown = 0.5f;
        [Tooltip("엎드린 채 WASD 로 기어가는 속도 (m/s) — 일어서기는 점프(Space)로만")]
        public float proneCrawlSpeed = 1.0f;
        public float proneCrawlTurn = 140f;

        [Header("Body Block (좀비)")]
        public float bodyBlockRadius = 0.75f;
        [Range(0f, 1f)] public float bodyBlockStrength = 0.8f;
        static readonly Collider[] BlockBuffer = new Collider[64];
        static readonly HashSet<Rigidbody> BlockSeen = new HashSet<Rigidbody>();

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
        // 거치 무기를 붙잡은 동안 서 있을 자리 (소유자 로컬, PlayerController 가 매 프레임). 총이 돌면 함께 돈다 — 그 자리로 걸어가 머문다
        [System.NonSerialized] public Vector3? MountAnchor;
        // 누운 자세 (캡슐을 낮춘다)
        public bool Prone { get; set; }
        float _prone, _slide;
        // Space 를 누르고 있음 (공중에서 턱을 붙잡는다)
        public bool JumpHeld { get; set; }

        // 파쿠르: 소유자는 로컬 값, 다른 피어는 복제된 값
        public ParkourNet Parkour => Owner ? _pk : _parkourNet.Value;
        public ParkourKind ParkourKind => Parkour.kind;
        public bool IsParkouring => Parkour.kind != ParkourKind.None && Parkour.kind < ParkourKind.Dive;
        // 뛰어들기 계열 (공중 / 엎드림 / 일어서는 중)
        public bool InDive => Parkour.kind >= ParkourKind.Dive;
        public bool IsDiving => Parkour.kind == ParkourKind.Dive;
        public bool IsProne => Parkour.kind == ParkourKind.Prone || Parkour.kind == ParkourKind.GetUp;
        // 낮은 틈 밑에 엎드려 있어 기어가는 중 (일어설 공간이 없을 때)
        public bool IsCrawling => _crawl && Parkour.kind == ParkourKind.Prone;
        // 엎드려 있는데 머리 위가 낮아 앉은 키로도 못 일어선다 (낮은 틈 밑 — 이때만 기어갈 수 있다, 소유자)
        public bool UnderLowCeiling => _lowCeiling && Parkour.kind == ParkourKind.Prone;
        bool _crawl, _lowCeiling;
        public bool IsGettingUp => Parkour.kind == ParkourKind.GetUp;
        // 몸을 눕힌 정도 0~1 (다운 자세 포함, 카메라 낮춤용)
        public float LieAmount => _prone;
        // 0~1. 소유자는 스케일된 시간(위치와 같은 시계), 다른 피어는 서버 시각에서 보간 지연만큼 늦게
        public float ParkourProgress
        {
            get
            {
                ParkourNet p = Parkour;
                if (p.kind == ParkourKind.None) return 0f;
                float elapsed = Owner ? _pkElapsed : Net.Now - p.start - RemotePoseDelay;
                return Mathf.Clamp01(elapsed / Mathf.Max(0.05f, p.duration));
            }
        }
        const float RemotePoseDelay = 0.1f;

        // --- 소유자 → 모두: 표시용 상태 ---
        readonly NetworkVariable<MotorNet> _state = new NetworkVariable<MotorNet>(new MotorNet { grounded = true }, Everyone, OwnerWrite);
        // --- 서버 → 소유자: 서버가 정하는 이동 ---
        readonly NetworkVariable<bool> _forcedOn = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<Vector3> _forced = new NetworkVariable<Vector3>(Vector3.zero, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _dragging = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<ParkourNet> _parkourNet = new NetworkVariable<ParkourNet>(default, Everyone, OwnerWrite);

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
        bool _wantSprint, _wantCrouch, _jumpRequested, _prevWantCrouch;
        // 뛰어들기 (소유자)
        bool _diveRequested, _getUpCrouch;
        Vector3 _diveDir;
        float _lastJumpTime = -10f, _nextDive;
        // 파쿠르 (소유자)
        ParkourNet _pk;
        float _pkElapsed, _nextParkour, _nextAirProbe, _pkSpeedAfter, _slideStartSpeed;
        Vector3 _pkFrom, _pkC1, _pkC2, _pkC3, _pkTo;
        bool _pkCrouchAfter;
        float _baseStepOffset;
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
            _baseStepOffset = Controller.stepOffset;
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

        // 뛰어들기 요청 (PlayerController: Space 를 빠르게 두 번). direction = 수평 방향(크기 무시), 0 이면 몸이 보는 쪽
        public void Dive(Vector3 direction)
        {
            direction.y = 0f;
            _diveDir = direction.sqrMagnitude > 0.01f ? direction.normalized : transform.forward;
            _diveRequested = true;
        }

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
            if (_pk.kind != ParkourKind.None) EndParkour(false);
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

        // 순간이동 + 그 방향을 본다 (데스매치 부활). 조종하는 플레이어면 카메라도 그쪽으로
        public void Teleport(Vector3 position, float yaw)
        {
            if (!Owner)
            {
                if (IsSpawned && Auth) TeleportYawRpc(position, yaw);
                return;
            }
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Teleport(position);
            var pc = GetComponent<PlayerController>();
            if (pc != null && pc.enabled && pc.cam != null)
            {
                pc.cam.Yaw = yaw;
                pc.cam.Pitch = 0f;
            }
        }

        [Rpc(SendTo.Owner)]
        void TeleportYawRpc(Vector3 position, float yaw) => Teleport(position, yaw);

        void Update()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (!Owner)
            {
                UpdateProxy(dt);
                return;
            }

            // 파쿠르: 뛰어넘기/올라서기는 경로를 따라가고(캐릭터 컨트롤러 끔), 슬라이딩은 아래 이동에서 속도를 덮어쓴다
            if (_pk.kind == ParkourKind.Vault || _pk.kind == ParkourKind.Mantle)
            {
                _jumpRequested = false;
                UpdateTraversal(dt);
                PublishState();
                return;
            }
            bool canParkour = CanParkour();
            if (canParkour && _pk.kind == ParkourKind.None)
            {
                // 스프린트 중 앉기 → 슬라이딩
                if (IsGrounded && IsSprinting && _wantCrouch && !_prevWantCrouch && _planar.magnitude >= slideMinSpeed) StartSlide();
                // Space: 앞 장애물을 넘거나 올라선다. 누르고 있으면 달리다 닿는 장애물을 알아서 넘고, 공중에서는 턱을 붙잡는다
                else if ((_jumpRequested && IsGrounded) ||
                         ((JumpHeld || _jumpRequested) && Time.time >= _nextAirProbe && (!IsGrounded || _desiredDirection.sqrMagnitude > 0.25f)))
                {
                    _nextAirProbe = Time.time + 0.05f;
                    if (TryParkour(!IsGrounded))
                    {
                        _jumpRequested = false;
                        _prevWantCrouch = _wantCrouch;
                        PublishState();
                        return;
                    }
                }
            }
            if (_diveRequested)
            {
                _diveRequested = false;
                if (CanDive()) StartDive();
            }
            bool diving = _pk.kind == ParkourKind.Dive, prone = _pk.kind == ParkourKind.Prone || _pk.kind == ParkourKind.GetUp;
            if (diving || prone)
            {
                // 다운/제압/스모커 혀 등이 끼어들면 그 자리에서 끝낸다 (자세는 그쪽 규칙)
                if (InputLocked || ForcedVelocity != null || (_health != null && (_health.IsIncapacitated || _health.IsDead || _health.IsPinned)))
                {
                    SetParkour(default);
                    diving = prone = false;
                }
                else if (prone) UpdateProne(dt);
            }
            _prevWantCrouch = _wantCrouch;
            UpdateCrouch(dt);

            Vector3 dir = InputLocked || prone ? Vector3.zero : _desiredDirection;
            IsSprinting = _wantSprint && !IsCrouching && !IsDragging && IsGrounded && dir.sqrMagnitude > 0.1f && !diving && !prone;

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
            if (diving) { } // 공중에서는 뛰어든 속도 그대로 (방향 조종 없음)
            else if (prone && IsCrawling)
            {
                // 기기: 입력 방향으로 천천히. 앞쪽으로 기면 몸(다리)도 그쪽으로 돌고, 옆·뒤로는 몸 방향 그대로 (뒤로 기면 돌아눕지 않는다)
                Vector3 cd = _desiredDirection.normalized;
                _planar = Vector3.MoveTowards(_planar, cd * proneCrawlSpeed, groundAcceleration * dt);
                if (cd.sqrMagnitude > 0.01f && Vector3.Dot(cd, transform.forward) > 0.3f)
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(cd), proneCrawlTurn * dt);
            }
            else if (prone) _planar = Vector3.MoveTowards(_planar, Vector3.zero, proneSlideDecel * dt);
            else _planar = Vector3.MoveTowards(_planar, target, accel * dt);
            if (_pk.kind == ParkourKind.Slide) UpdateSlide(dt);
            _planar = ApplyBodyBlock(_planar);
            Vector3? forced = ForcedVelocity;
            if (forced.HasValue) _planar = new Vector3(forced.Value.x, 0f, forced.Value.z);
            else if (MountAnchor.HasValue)
            {
                Vector3 to = MountAnchor.Value - transform.position;
                to.y = 0f;
                _planar = Vector3.ClampMagnitude(to / Mathf.Max(dt, 0.001f) * 0.6f, 6f);
            }

            // 수직
            if (IsGrounded && _verticalSpeed < 0f) _verticalSpeed = -2f;
            if (_jumpRequested && IsGrounded && !IsCrouching && !InputLocked && !IsDragging && !diving && !prone)
            {
                _verticalSpeed = Mathf.Sqrt(2f * jumpHeight * -gravity);
                _lastJumpTime = Time.time;
            }
            _jumpRequested = false;
            _verticalSpeed += gravity * dt;

            // 외부 임펄스 감쇠
            _external = Vector3.MoveTowards(_external, Vector3.zero, _external.magnitude * impulseDamping * dt + (IsGrounded ? 2f * dt : 0f));

            Vector3 motion = (_planar + _external + Vector3.up * _verticalSpeed) * dt;
            Vector3 before = transform.position;
            bool wasGrounded = IsGrounded;
            _onCharacter = false;
            LimitStepOffset(motion);
            Controller.Move(motion);
            bool grounded = Controller.isGrounded && !_onCharacter;
            // 직전에 서 있었고 올라가는 중(점프/넉백)이 아니면 짧게 아래로 붙인다 → 내리막을 달려도 공중 판정이 나지 않는다
            if (!grounded && wasGrounded && _verticalSpeed <= 0f && !_onCharacter) grounded = SnapToGround();
            IsGrounded = grounded;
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
            if (diving)
            {
                _pkElapsed += dt;
                // 땅에 닿으면 배로 착지 → 엎드림 (미끄러지는 속도는 위 감속이 줄인다)
                if (IsGrounded && _pkElapsed > 0.08f) Land();
            }

            FaceAwayFromDragger(dt);
            PublishState();
        }

        // 캐릭터 컨트롤러는 옆으로 가기 전에 stepOffset 만큼 위로 올려 보는데, 낮은 틈(슬라이딩/앉아서 지나는 곳)에서는
        // 그만큼 올라간 캡슐 머리가 천장 모서리에 걸려 막힌다 → 머리 위와 가는 쪽 바로 앞의 빈 공간만큼만 올린다
        void LimitStepOffset(Vector3 motion)
        {
            CharacterController cc = Controller;
            Vector3 top = transform.position + Vector3.up * (cc.height - cc.radius);
            float step = Mathf.Min(_baseStepOffset, Headroom(top));
            Vector3 flat = new Vector3(motion.x, 0f, motion.z);
            if (flat.sqrMagnitude > 1e-8f)
                step = Mathf.Min(step, Headroom(top + flat.normalized * (cc.radius + flat.magnitude + 0.05f)));
            if (!Mathf.Approximately(cc.stepOffset, step)) cc.stepOffset = step;
        }

        float Headroom(Vector3 topSphere)
        {
            CharacterController cc = Controller;
            float margin = cc.skinWidth + 0.05f;
            return Physics.SphereCast(topSphere, cc.radius * 0.95f, Vector3.up, out RaycastHit hit, _baseStepOffset + margin, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)
                ? Mathf.Max(0f, hit.distance - margin)
                : _baseStepOffset;
        }

        // 캡슐 아래 구를 groundSnapDistance 만큼 내려 환경에 닿으면 그만큼 내린다 (걸을 수 있는 경사일 때만)
        bool SnapToGround()
        {
            CharacterController cc = Controller;
            float radius = cc.radius * 0.95f;
            Vector3 bottom = transform.TransformPoint(cc.center) - Vector3.up * (cc.height * 0.5f - cc.radius);
            if (!Physics.SphereCast(bottom, radius, Vector3.down, out RaycastHit hit, groundSnapDistance + cc.skinWidth,
                    Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) return false;
            if (Vector3.Angle(hit.normal, Vector3.up) > cc.slopeLimit) return false;
            cc.Move(Vector3.down * Mathf.Max(0f, hit.distance - cc.skinWidth * 0.5f));
            return true;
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
            var s = new MotorNet { grounded = IsGrounded && (_pk.kind == ParkourKind.None || _pk.kind == ParkourKind.Slide || _pk.kind == ParkourKind.Prone || _pk.kind == ParkourKind.GetUp), crouching = IsCrouching, sprinting = IsSprinting };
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
            // 원격에서 넘겨받으면 관성은 0 부터 (진행 중이던 파쿠르는 버림)
            if (!Controller.enabled) Controller.enabled = true;
            SetParkour(default);
            _planar = Vector3.zero;
            _external = Vector3.zero;
            _verticalSpeed = 0f;
        }

        public override void OnLostOwnership()
        {
            _proxyInit = false;
            _pk = default;
            if (!Controller.enabled) Controller.enabled = true;
        }

        // 좀비와는 물리 충돌하지 않고(밀림 방지), 좀비 쪽으로 파고드는 속도만 깎아 길을 막게 한다
        Vector3 ApplyBodyBlock(Vector3 velocity)
        {
            if (velocity.sqrMagnitude < 0.0001f) return velocity;
            int n = Physics.OverlapSphereNonAlloc(transform.position + Vector3.up * 0.9f, bodyBlockRadius, BlockBuffer, 1 << Layers.Infected, QueryTriggerInteraction.Ignore);
            BlockSeen.Clear();
            for (int i = 0; i < n; i++)
            {
                Collider c = BlockBuffer[i];
                // 좀비는 팔다리마다 콜라이더가 있다 → 몸(리지드바디) 하나당 한 번만
                if (c.attachedRigidbody != null && !BlockSeen.Add(c.attachedRigidbody)) continue;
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
            // 팀원을 붙잡고 끌 때는 허리를 숙인다 / 슬라이딩 중엔 낮게
            if (_pk.kind == ParkourKind.Prone || _pk.kind == ParkourKind.GetUp) IsCrouching = false;
            else if (_wantCrouch || IsDragging || _pk.kind == ParkourKind.Slide) IsCrouching = true;
            else if (IsCrouching && CanStandUp()) IsCrouching = false;
            UpdateCrouchAmount(dt);
        }

        void UpdateCrouchAmount(float dt)
        {
            CrouchAmount = Mathf.MoveTowards(CrouchAmount, IsCrouching ? 1f : 0f, crouchTransitionSpeed * dt);
            // 눕힌 정도: 다운 자세 / 엎드림 = 1, 뛰어드는 중 = 캡슐 diveHeight 만큼, 일어서는 중 = 진행도만큼 풀림
            ParkourKind k = ParkourKind;
            float lie = Prone || k == ParkourKind.Prone ? 1f
                : k == ParkourKind.Dive ? Mathf.InverseLerp(standHeight, proneHeight, diveHeight)
                : k == ParkourKind.GetUp ? 1f - ParkourProgress : 0f;
            _prone = Mathf.MoveTowards(_prone, lie, crouchTransitionSpeed * 1.5f * dt);
            _slide = Mathf.MoveTowards(_slide, k == ParkourKind.Slide ? 1f : 0f, crouchTransitionSpeed * 1.5f * dt);
            float h = Mathf.Lerp(Mathf.Lerp(Mathf.Lerp(standHeight, crouchHeight, CrouchAmount), slideHeight, _slide), proneHeight, _prone);
            Controller.height = h;
            Controller.center = new Vector3(0f, h * 0.5f, 0f);
        }

        // ---------------- Parkour (소유자) ----------------

        // 마지막으로 파쿠르를 못 한 이유 (DevTools.Report)
        public string ParkourFail { get; private set; } = "-";

        bool Fail(string why)
        {
            ParkourFail = why;
            return false;
        }

        bool CanParkour() =>
            !InputLocked && !IsDragging && ForcedVelocity == null && MountAnchor == null && !Prone && Time.time >= _nextParkour &&
            (_health == null || (!_health.IsIncapacitated && !_health.IsDead && !_health.IsPinned));

        static Vector3 Flat(Vector3 v)
        {
            v.y = 0f;
            return v.sqrMagnitude > 1e-6f ? v.normalized : Vector3.forward;
        }

        // 발 위치에 그 높이의 캡슐이 들어갈 자리가 있는가 (바닥 접촉은 빼고)
        bool CapsuleFree(Vector3 feet, float height)
        {
            float r = Controller.radius;
            Vector3 a = feet + Vector3.up * (r + 0.06f), b = feet + Vector3.up * Mathf.Max(r + 0.07f, height - r);
            return !Physics.CheckCapsule(a, b, r * 0.95f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
        }

        // 앞 벽면 → 윗면 높이 → 윗면이 끝나는 깊이 → 뛰어넘기(낮고 얇음) 아니면 올라서기
        static readonly float[] GroundRayHeights = { 0.3f, 0.45f, 0.6f, 0.75f, 0.9f, 1.1f };
        static readonly float[] AirRayHeights = { 0.5f, 0.7f, 0.85f, 1.0f, 1.15f, 1.3f };
        static readonly float[] TopInsets = { 0.04f, 0.1f };

        bool TryParkour(bool air)
        {
            const int mask = Layers.EnvironmentMask;
            const QueryTriggerInteraction qt = QueryTriggerInteraction.Ignore;
            Vector3 dir = _desiredDirection.sqrMagnitude > 0.09f ? Flat(_desiredDirection) : Flat(transform.forward);
            float r = Controller.radius;
            Vector3 feet = transform.position;
            float reach = r + 0.75f + _planar.magnitude * 0.1f;
            RaycastHit face;
            // 정강이~가슴 높이 여러 줄 (가장 낮게 맞은 것): 두 줄(무릎·허리)이던 때는 그 사이에 뜬 얇은 난간·울타리 가로대
            // (예: 오픈 미션 마을 울타리 0.70~0.80m)를 놓쳐 "no wall" 이 났다. 공중이면 한 칸 위로
            bool hitAny = false;
            face = default;
            float[] heights = air ? AirRayHeights : GroundRayHeights;
            for (int i = 0; i < heights.Length && !hitAny; i++)
                hitAny = Physics.Raycast(feet + Vector3.up * heights[i], dir, out face, reach, mask, qt);
            if (!hitAny) return Fail("no wall");
            if (Mathf.Abs(face.normal.y) > 0.3f) return Fail("slope");            // 경사면/계단 윗면
            Vector3 wallIn = Flat(-face.normal);
            if (Vector3.Dot(wallIn, dir) < 0.5f) return Fail("glancing");            // 비스듬히 스치는 벽

            float maxH = mantleMaxHeight + (air ? 0.4f : 0f);
            // 윗면: 벽면에서 4cm(얇은 가로대 — 8cm 울타리 가로대는 10cm 안쪽이면 이미 지나친다) → 10cm 순서로 아래로
            RaycastHit top = default;
            bool gotTop = false;
            foreach (float inset in TopInsets)
            {
                Vector3 probe = face.point + wallIn * inset;
                probe.y = feet.y + maxH + 0.3f;
                if (Physics.CheckSphere(probe, 0.05f, mask, qt)) return Fail("too high"); // 손이 닿지 않는 높은 벽
                if (Physics.Raycast(probe, Vector3.down, out top, maxH + 0.3f - 0.1f, mask, qt)) { gotTop = true; break; }
            }
            if (!gotTop) return Fail("no top");
            float h = top.point.y - feet.y;
            if (top.normal.y < 0.7f || h < (air ? 0.35f : vaultMinHeight) || h > maxH) return Fail($"height {h:F2}");

            // 윗면이 어디서 끝나는지 (그 위가 다시 막히면 넘을 수 없음 → 올라서기)
            float depth = -1f;
            for (float d = 0.3f; d <= maxVaultDepth + 0.2f; d += 0.15f)
            {
                Vector3 p = face.point + wallIn * d;
                p.y = top.point.y + 0.3f;
                if (Physics.CheckSphere(p, 0.05f, mask, qt)) { depth = -2f; break; }
                if (!Physics.Raycast(p, Vector3.down, 0.55f, mask, qt)) { depth = d; break; }
            }
            Vector3 hand = new Vector3(face.point.x, top.point.y, face.point.z) + wallIn * 0.08f;
            string vaultWhy = null;
            if (!air && h <= vaultMaxHeight && depth > 0f)
            {
                if (TryVault(feet, wallIn, face.point, top.point.y, depth, hand)) return true;
                vaultWhy = ParkourFail;
            }
            if (TryMantle(feet, wallIn, face.point, top.point.y, hand)) return true;
            if (vaultWhy != null) ParkourFail = $"{vaultWhy} / {ParkourFail} (h {h:F2} d {depth:F2})"; // 둘 다 실패면 이유를 모두
            return false;
        }

        bool TryVault(Vector3 feet, Vector3 dir, Vector3 facePoint, float topY, float depth, Vector3 hand)
        {
            const int mask = Layers.EnvironmentMask;
            float r = Controller.radius;
            Vector3 edge = new Vector3(facePoint.x, feet.y, facePoint.z);
            // 착지: 먼 쪽 모서리 + 반지름 + 여유 (최대 3m 아래까지)
            Vector3 landProbe = edge + dir * (depth + r + 0.3f);
            landProbe.y = topY + 0.3f;
            if (!Physics.SphereCast(landProbe, r * 0.8f, Vector3.down, out RaycastHit ground, topY - feet.y + 3.3f, mask, QueryTriggerInteraction.Ignore)) return Fail("vault: no landing");
            // 구 캐스트가 상자 모서리를 스치면 법선이 기운다 → 바로 아래로 쏜 레이의 실제 면 법선으로 다시 본다
            if (ground.normal.y < 0.7f &&
                !(Physics.Raycast(new Vector3(landProbe.x, landProbe.y, landProbe.z), Vector3.down, out RaycastHit flat, topY - feet.y + 3.3f, mask, QueryTriggerInteraction.Ignore) && flat.normal.y >= 0.7f))
                return Fail("vault: steep landing");
            Vector3 land = new Vector3(landProbe.x, ground.point.y, landProbe.z);
            // 넘어가는 몸이 지나갈 틈 (윗면 위 0.35~1.05m)
            Vector3 mid = edge + dir * (depth * 0.5f);
            Vector3 a = new Vector3(mid.x, topY + 0.35f, mid.z);
            if (Physics.CheckCapsule(a, a + Vector3.up * 0.7f, r * 0.8f, mask, QueryTriggerInteraction.Ignore)) return Fail("vault: no gap");
            if (!CapsuleFree(land, standHeight)) return Fail("vault: landing blocked");

            // 경로: 시작 → 벽 앞 위 → 먼 모서리 위 → 착지. 넘는 동안 발 기준점은 윗면보다 조금 아래(다리를 접어 넘긴다)
            float apex = topY + 0.05f;
            _pkFrom = feet;
            _pkC1 = new Vector3(edge.x, apex, edge.z) - dir * 0.1f;
            _pkC2 = new Vector3(edge.x, apex, edge.z) + dir * depth;
            _pkTo = land;
            _pkSpeedAfter = Mathf.Max(_planar.magnitude, runSpeed * 0.85f);
            _pkCrouchAfter = false;
            // 들어온 속도를 살린다: 경로 길이 / 속도 (서서 넘으면 vaultDuration 안팎, 스프린트로 넘으면 짧게)
            float pathLength = Vector3.Distance(_pkFrom, _pkC1) + Vector3.Distance(_pkC1, _pkC2) + Vector3.Distance(_pkC2, _pkTo);
            float travel = Mathf.Max(_planar.magnitude * 0.9f, pathLength / vaultDuration);
            float duration = Mathf.Clamp(pathLength / travel, 0.4f, vaultDuration * 1.4f);
            StartTraversal(ParkourKind.Vault, duration, hand, dir, topY);
            return true;
        }

        bool TryMantle(Vector3 feet, Vector3 dir, Vector3 facePoint, float topY, Vector3 hand)
        {
            const int mask = Layers.EnvironmentMask;
            float r = Controller.radius;
            Vector3 edge = new Vector3(facePoint.x, topY, facePoint.z);
            Vector3 stand = edge + dir * (r + 0.25f);
            if (!Physics.Raycast(stand + Vector3.up * 0.3f, Vector3.down, out RaycastHit floor, 0.6f, mask, QueryTriggerInteraction.Ignore) || floor.normal.y < 0.7f)
                return Fail("mantle: no floor");
            stand.y = floor.point.y;
            bool crouch = false;
            if (!CapsuleFree(stand, standHeight))
            {
                if (!CapsuleFree(stand, crouchHeight)) return Fail("mantle: no room");
                crouch = true; // 천장이 낮으면 웅크린 채 올라선다
            }
            // 경로 두 토막: 벽 앞에 붙어 턱 높이까지 올라간 뒤(몸은 벽 바깥) → 윗면으로 들어선다
            Vector3 wallFront = edge - dir * (r + 0.05f);
            float h = Mathf.Max(0f, topY - feet.y);
            _pkFrom = feet;
            _pkC1 = new Vector3(wallFront.x, feet.y + h * 0.35f, wallFront.z);
            _pkC2 = new Vector3(wallFront.x, topY + 0.05f, wallFront.z);
            _pkC3 = new Vector3(edge.x, topY + 0.15f, edge.z) + dir * 0.1f;
            _pkTo = stand;
            _pkSpeedAfter = 1.2f;
            _pkCrouchAfter = crouch;
            StartTraversal(ParkourKind.Mantle, mantleDuration + mantleDurationPerMeter * h, hand, dir, topY);
            return true;
        }

        void StartTraversal(ParkourKind kind, float duration, Vector3 hand, Vector3 dir, float topY)
        {
            ParkourFail = "-";
            Controller.enabled = false;
            transform.rotation = Quaternion.LookRotation(dir);
            _pkElapsed = 0f;
            SetParkour(new ParkourNet { kind = kind, start = Net.Now, duration = duration, hand = hand, dir = dir, top = topY });
            IsGrounded = false;
            IsSprinting = false;
            _verticalSpeed = 0f;
        }

        void UpdateTraversal(float dt)
        {
            // 스모커 혀/다운/잡힘 등이 끼어들면 그 자리에서 취소
            if (InputLocked || ForcedVelocity != null || (_health != null && (_health.IsIncapacitated || _health.IsDead || _health.IsPinned)))
            {
                EndParkour(false);
                return;
            }
            _pkElapsed += dt;
            float t = Mathf.Clamp01(_pkElapsed / Mathf.Max(0.05f, _pk.duration));
            Vector3 p;
            if (_pk.kind == ParkourKind.Vault)
            {
                // 한 번의 곡선 (3차 베지어), 거의 일정한 속도로
                float u = Mathf.Lerp(t, Mathf.SmoothStep(0f, 1f, t), 0.2f), v = 1f - u;
                p = v * v * v * _pkFrom + 3f * v * v * u * _pkC1 + 3f * v * u * u * _pkC2 + u * u * u * _pkTo;
            }
            else
            {
                // 올라가기(60%) → 들어서기(40%), 각각 2차 베지어
                const float split = 0.6f;
                if (t < split) p = Quad(_pkFrom, _pkC1, _pkC2, Mathf.SmoothStep(0f, 1f, t / split) * 0.85f + t / split * 0.15f);
                else p = Quad(_pkC2, _pkC3, _pkTo, Mathf.SmoothStep(0f, 1f, (t - split) / (1f - split)));
            }
            Velocity = (p - transform.position) / dt;
            transform.position = p;
            if (t >= 1f) EndParkour(true);
        }

        static Vector3 Quad(Vector3 a, Vector3 b, Vector3 c, float u)
        {
            float v = 1f - u;
            return v * v * a + 2f * v * u * b + u * u * c;
        }

        // completed = 경로 끝까지 감 (착지 속도 이어받기) / false = 취소
        void EndParkour(bool completed)
        {
            ParkourKind kind = _pk.kind;
            if (kind == ParkourKind.Vault || kind == ParkourKind.Mantle)
            {
                if (completed) transform.position = _pkTo;
                Controller.enabled = true;
                _planar = completed ? _pk.dir * _pkSpeedAfter : Vector3.zero;
                _verticalSpeed = -2f;
                IsGrounded = completed;
                if (_pkCrouchAfter) IsCrouching = true;
            }
            SetParkour(default);
            _nextParkour = Time.time + parkourCooldown;
        }

        void StartSlide()
        {
            Vector3 dir = Flat(_planar);
            transform.rotation = Quaternion.LookRotation(dir);
            _slideStartSpeed = _planar.magnitude * slideBoost;
            _pkElapsed = 0f;
            SetParkour(new ParkourNet { kind = ParkourKind.Slide, start = Net.Now, duration = slideDuration, dir = dir, hand = transform.position, top = transform.position.y });
            IsCrouching = true;
            IsSprinting = false;
        }

        // 슬라이딩: 부스트 속도에서 앉기 속도로 감속, 방향은 조금만 튼다. 점프하면 그 속도 그대로 뛴다
        void UpdateSlide(float dt)
        {
            _pkElapsed += dt;
            float t = _pkElapsed / Mathf.Max(0.05f, _pk.duration);
            Vector3 want = _desiredDirection.sqrMagnitude > 0.09f ? Flat(_desiredDirection) : _pk.dir;
            _pk.dir = Vector3.RotateTowards(_pk.dir, want, 50f * Mathf.Deg2Rad * dt, 0f);
            float speed = Mathf.Lerp(_slideStartSpeed, crouchSpeed, Mathf.SmoothStep(0f, 1f, t));
            _planar = _pk.dir * speed;
            transform.rotation = Quaternion.LookRotation(_pk.dir);
            bool blocked = _pkElapsed > 0.15f && PlanarVelocity.magnitude < crouchSpeed * 0.6f;
            // 낮은 틈 밑에서는 앉은 키(crouchHeight)가 들어갈 때까지 계속 미끄러진다 (앉기 속도로)
            if (!HasHeadroom(crouchHeight))
            {
                _jumpRequested = false;
                if (!blocked) return;
            }
            // 점프로 끊으면 일어서서 미끄러지던 속도 그대로 뛴다
            bool jump = _jumpRequested && CanStandUp();
            if (jump) IsCrouching = false;
            else _jumpRequested = false;
            if (t >= 1f || blocked || jump || !IsGrounded) EndParkour(true);
        }

        // ---------------- Dive (소유자) ----------------

        // 땅에 있거나, 점프한 지 얼마 안 됐으면(첫 번째 Space 의 점프 중) 뛰어든다. 뛰어넘기/올라서기 중엔 안 됨, 슬라이딩에서는 됨
        bool CanDive() =>
            (_pk.kind == ParkourKind.None || _pk.kind == ParkourKind.Slide) && !InputLocked && !IsDragging && ForcedVelocity == null && !Prone &&
            Time.time >= _nextDive && (IsGrounded || Time.time - _lastJumpTime < diveAirWindow) &&
            (_health == null || (!_health.IsIncapacitated && !_health.IsDead && !_health.IsPinned));

        void StartDive()
        {
            Vector3 dir = _diveDir;
            transform.rotation = Quaternion.LookRotation(dir);
            float along = Mathf.Max(0f, Vector3.Dot(_planar, dir));
            _planar = dir * Mathf.Max(diveSpeed, along);
            _external = Vector3.zero;
            _verticalSpeed = Mathf.Max(_verticalSpeed, diveUpSpeed);
            _pkElapsed = 0f;
            IsCrouching = false;
            IsSprinting = false;
            IsGrounded = false;
            SetParkour(new ParkourNet { kind = ParkourKind.Dive, start = Net.Now, duration = 2f * diveUpSpeed / -gravity, dir = dir, hand = transform.position, top = transform.position.y });
        }

        void Land()
        {
            _pkElapsed = 0f;
            SetParkour(new ParkourNet { kind = ParkourKind.Prone, start = Net.Now, duration = 0.3f, dir = _pk.dir, hand = transform.position, top = transform.position.y });
        }

        // 엎드림: 입력(이동·Space·스프린트·앉기)이 있을 때까지 엎드려 있고(사격 가능), 일어서는 데 getUpDuration. 머리 위가 막혀 있으면 계속 엎드림
        void UpdateProne(float dt)
        {
            _pkElapsed += dt;
            bool jump = _jumpRequested;
            _jumpRequested = false;
            if (_pk.kind == ParkourKind.Prone)
            {
                // 일어서기는 점프(Space)로만 (2026-10-11 사용자 요청 — 예전엔 이동·스프린트·앉기 입력으로도 일어섰다).
                // 기어가기는 낮은 틈 밑(앉은 키로도 못 일어섬)에서만 — 빠져나갈 길 (같은 날 사용자 요청: 평소엔 엎드린 채 움직이지 않는다).
                // 배로 미끄러지는 속도가 기는 속도 근처까지 줄었거나 엎드린 지 1.2초가 지나면
                _lowCeiling = !HasHeadroom(crouchHeight);
                bool move = _desiredDirection.sqrMagnitude > 0.25f;
                _crawl = move && _lowCeiling && (_planar.magnitude <= proneCrawlSpeed * 1.5f || _pkElapsed >= 1.2f);
                if (!jump || _pkElapsed < proneMinTime) return;
                // 설 공간이 없으면 앉은 채로 일어서고, 앉을 틈도 없으면(낮은 틈 밑) 엎드린 채 — 기어서 빠져나간다
                bool standOk = HasHeadroom(standHeight);
                _getUpCrouch = _wantCrouch || !standOk;
                if (!HasHeadroom(_getUpCrouch ? crouchHeight : standHeight)) return;
                _crawl = false;
                _pkElapsed = 0f;
                SetParkour(new ParkourNet { kind = ParkourKind.GetUp, start = Net.Now, duration = getUpDuration, dir = _pk.dir, hand = _pk.hand, top = _pk.top });
            }
            else if (_pkElapsed >= _pk.duration)
            {
                SetParkour(default);
                if (_getUpCrouch) IsCrouching = true;
                _nextDive = Time.time + diveCooldown;
            }
        }

#if UNITY_EDITOR || DEBUG
        // 테스트/클립 굽기용: 그 자리에서 엎드린 상태로 (입력이 없으면 그대로 엎드려 있다) / 해제
        public void DevForceProne(bool on)
        {
            if (!Owner) return;
            _pkElapsed = 0f;
            SetParkour(on ? new ParkourNet { kind = ParkourKind.Prone, start = Net.Now, duration = 0.3f, dir = transform.forward, hand = transform.position, top = transform.position.y } : default);
        }
#endif

        void SetParkour(ParkourNet p)
        {
            _pk = p;
            // 실제 소유자만 쓴다 (서버에서도 소유권이 바뀔 때 OnGainedOwnership 이 불릴 수 있다), 같은 값은 다시 보내지 않음
            ParkourNet cur = _parkourNet.Value;
            if (IsSpawned && IsOwner && (cur.kind != p.kind || cur.start != p.start)) _parkourNet.Value = p;
        }

        bool CanStandUp() => HasHeadroom(standHeight);

        // 지금 캡슐 위로 height 키만큼 빈 공간이 있는가
        bool HasHeadroom(float height)
        {
            float r = Controller.radius * 0.95f;
            Vector3 bottom = transform.position + Vector3.up * (Controller.height - r);
            float castDistance = height - Controller.height;
            return castDistance <= 0.01f ||
                   !Physics.SphereCast(bottom, r, Vector3.up, out _, castDistance, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
        }
    }
}
