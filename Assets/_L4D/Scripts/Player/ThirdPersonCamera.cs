using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 커스텀 숄더 카메라 (Cinemachine 없이). 기본/조준 두 리그를 블렌드하고, 벽 충돌을 처리한다.
    // 크로스헤어(화면 중앙)가 가리키는 월드 지점을 GetAimPoint 로 제공 → 무기가 이 점을 "끌려오듯" 추종한다.
    // 씬에 하나 있는 로컬 전용 오브젝트 (네트워크 동기화 없음). 대상은 PlayerController 가 조종을 넘겨받을 때 연결한다.
    [DefaultExecutionOrder(50)]
    [RequireComponent(typeof(Camera))]
    public class ThirdPersonCamera : MonoBehaviour
    {
        [Header("Target")]
        public Transform target;      // 플레이어의 CameraAnchor (머리 높이)
        public Transform ignoreRoot;  // 조준 레이에서 무시할 플레이어 루트
        public SurvivorMotor motor;   // 앉기 높이 보정용 (선택)

        [Header("Look")]
        public float sensitivity = 0.1f;
        public float aimSensitivityMultiplier = 0.6f;
        public float minPitch = -70f;
        public float maxPitch = 75f;

        [Header("Normal Rig")]
        public float distance = 3.4f;
        public float shoulder = 0.75f;
        public float height = 0.3f;
        public float fov = 65f;

        [Header("Aim Rig")]
        public float aimDistance = 2.1f;
        public float aimShoulder = 0.85f;
        public float aimHeight = 0.15f;
        public float aimFov = 50f;
        public float rigBlendTime = 0.12f;

        [Header("Follow")]
        [Tooltip("수직 추종 스무딩 (계단/앉기 흔들림 흡수)")]
        public float verticalSmoothTime = 0.06f;
        public float crouchDrop = 0.45f;

        [Header("Collision")]
        public float collisionRadius = 0.22f;
        public float collisionPadding = 0.05f;

        [Header("Occluders")]
        [Tooltip("카메라와 플레이어 사이에 낀 캐릭터(좀비/팀원)는 그 프레임 동안 렌더링을 끈다")]
        public float occluderRadius = 0.35f;

        [Header("Kick / Shake")]
        public float kickReturnSpeed = 12f;
        public float shakeDecay = 6f;

        public Camera Cam { get; private set; }
        public float Yaw { get; set; }
        public float Pitch { get; set; }
        public bool IsAiming { get; private set; }
        public float AimBlend => _blend;
        public bool LookEnabled { get; set; } = true;
        // 다운 등으로 카메라 앵커를 추가로 낮춘다 (m)
        public float ExtraDrop { get; set; }
        float _extraDrop;

        public Quaternion YawRotation => Quaternion.Euler(0f, Yaw, 0f);
        public Vector3 PlanarForward => YawRotation * Vector3.forward;
        public Vector3 PlanarRight => YawRotation * Vector3.right;

        float _blend, _blendVelocity;
        float _smoothedY, _yVelocity;
        float _currentDistance;
        Vector2 _kick;      // 화면 반동 (pitch, yaw) - 무기 반동과 별개로 아주 작게
        float _shake;

        void Awake()
        {
            Cam = GetComponent<Camera>();
            Yaw = transform.eulerAngles.y;
            _currentDistance = distance;
        }

        void Start()
        {
            if (target != null) _smoothedY = target.position.y;
        }

        public void SetAiming(bool aiming) => IsAiming = aiming;

        // 따라갈 생존자 (조종하는 생존자 / 사망 후 관전 대상). 네트워크에서는 런타임에 정해진다
        public void SetTarget(Survivor s)
        {
            if (s == null) return;
            target = s.transform.Find("CameraAnchor");
            if (target == null) target = s.transform;
            ignoreRoot = s.transform;
            motor = s.Motor;
            _smoothedY = target.position.y;
            _yVelocity = 0f;
        }

        public void AddKick(float pitch, float yaw) => _kick += new Vector2(pitch, yaw);

        public void AddShake(float amount) => _shake = Mathf.Max(_shake, amount);

        void LateUpdate()
        {
            if (target == null) return;
            float dt = Time.deltaTime;

            if (LookEnabled && (Cursor.lockState == CursorLockMode.Locked || GameInput.I.SimActive))
            {
                Vector2 look = GameInput.I.LookDelta * sensitivity * Mathf.Lerp(1f, aimSensitivityMultiplier, _blend);
                Yaw += look.x;
                Pitch = Mathf.Clamp(Pitch - look.y, minPitch, maxPitch);
            }

            _blend = Mathf.SmoothDamp(_blend, IsAiming ? 1f : 0f, ref _blendVelocity, rigBlendTime);
            _kick = Vector2.Lerp(_kick, Vector2.zero, 1f - Mathf.Exp(-kickReturnSpeed * dt));
            _shake = Mathf.MoveTowards(_shake, 0f, shakeDecay * dt * Mathf.Max(0.2f, _shake));

            float dist = Mathf.Lerp(distance, aimDistance, _blend);
            float side = Mathf.Lerp(shoulder, aimShoulder, _blend);
            float up = Mathf.Lerp(height, aimHeight, _blend);
            Cam.fieldOfView = Mathf.Lerp(fov, aimFov, _blend);

            // 앵커: 수평은 즉시, 수직은 약간 스무딩
            Vector3 anchor = target.position;
            if (motor != null) anchor.y -= motor.CrouchAmount * crouchDrop;
            _extraDrop = Mathf.MoveTowards(_extraDrop, ExtraDrop, dt * 2f);
            anchor.y -= _extraDrop;
            _smoothedY = Mathf.SmoothDamp(_smoothedY, anchor.y, ref _yVelocity, verticalSmoothTime);
            anchor.y = _smoothedY;

            Vector2 shake = _shake > 0.001f ? (Random.insideUnitCircle * _shake) : Vector2.zero;
            Quaternion rot = Quaternion.Euler(Pitch + _kick.x + shake.y, Yaw + _kick.y + shake.x, 0f);

            // 어깨 피벗 (앵커 → 옆으로). 옆 벽에 막히면 당겨온다.
            Vector3 sideOffset = YawRotation * new Vector3(side, up, 0f);
            Vector3 pivot = CastClamp(anchor, sideOffset);

            // 피벗 → 뒤로. 벽에 막히면 당겨온다 (당길 때는 즉시, 돌아갈 때는 부드럽게)
            Vector3 back = rot * Vector3.back;
            float allowed = dist;
            if (Physics.SphereCast(pivot, collisionRadius, back, out RaycastHit hit, dist, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                allowed = Mathf.Max(0.2f, hit.distance - collisionPadding);
            _currentDistance = allowed < _currentDistance ? allowed : Mathf.Lerp(_currentDistance, allowed, 1f - Mathf.Exp(-8f * dt));

            transform.SetPositionAndRotation(pivot + back * _currentDistance, rot);
            HideOccluders(transform.position, anchor);
        }

        readonly HashSet<Renderer> _hidden = new HashSet<Renderer>();
        readonly HashSet<Renderer> _hideNow = new HashSet<Renderer>();
        readonly Dictionary<Transform, Renderer[]> _rendererCache = new Dictionary<Transform, Renderer[]>();
        static readonly Collider[] OccluderBuffer = new Collider[32];

        void HideOccluders(Vector3 camPos, Vector3 anchor)
        {
            _hideNow.Clear();
            Vector3 toAnchor = anchor - camPos;
            float len = toAnchor.magnitude;
            if (len > 0.6f)
            {
                Vector3 end = camPos + toAnchor * ((len - 0.5f) / len);
                int n = Physics.OverlapCapsuleNonAlloc(camPos, end, occluderRadius, OccluderBuffer, Layers.CharacterMask, QueryTriggerInteraction.Ignore);
                for (int i = 0; i < n; i++)
                {
                    Collider c = OccluderBuffer[i];
                    Transform root = c.attachedRigidbody != null ? c.attachedRigidbody.transform : c.transform;
                    if (ignoreRoot != null && root.IsChildOf(ignoreRoot)) continue;
                    // 무기 교체 등으로 렌더러가 파괴됐으면 다시 수집
                    if (!_rendererCache.TryGetValue(root, out Renderer[] rs) || System.Array.Exists(rs, r => r == null))
                    {
                        rs = root.GetComponentsInChildren<Renderer>();
                        _rendererCache[root] = rs;
                    }
                    foreach (Renderer r in rs) _hideNow.Add(r);
                }
            }

            foreach (Renderer r in _hidden)
                if (r != null && !_hideNow.Contains(r)) r.forceRenderingOff = false;
            foreach (Renderer r in _hideNow)
                if (r != null) r.forceRenderingOff = true;
            _hidden.Clear();
            _hidden.UnionWith(_hideNow);
            if (_rendererCache.Count > 256) _rendererCache.Clear();
        }

        Vector3 CastClamp(Vector3 from, Vector3 offset)
        {
            float len = offset.magnitude;
            if (len < 0.001f) return from;
            Vector3 dir = offset / len;
            if (Physics.SphereCast(from, collisionRadius, dir, out RaycastHit hit, len, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                return from + dir * Mathf.Max(0f, hit.distance - collisionPadding);
            return from + offset;
        }

        // 크로스헤어가 가리키는 월드 지점. 카메라와 플레이어 사이의 물체는 무시한다.
        public Vector3 GetAimPoint(float maxDistance, int mask, out RaycastHit hit, out bool hasHit)
        {
            Vector3 origin = transform.position;
            Vector3 forward = transform.forward;
            float skip = target != null ? Mathf.Max(0f, Vector3.Dot(target.position - origin, forward) - 0.4f) : 0f;
            Vector3 start = origin + forward * skip;
            hasHit = PhysicsUtil.Raycast(start, forward, maxDistance, mask, ignoreRoot, out hit);
            return hasHit ? hit.point : start + forward * maxDistance;
        }
    }
}
