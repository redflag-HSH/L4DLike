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

        // 조준 = 오른쪽 어깨 바로 뒤에 붙어 그 너머로 본다 (2026-10-07, 이전 조준 리그는 거리 2.1·어깨 0.85·FOV 50 — 이름을 바꿔 씬에 저장된 옛 값을 버림)
        [Header("Aim Rig (어깨 너머)")]
        [Tooltip("어깨 피벗 → 카메라 거리 (m)")]
        public float otsDistance = 0.8f;
        [Tooltip("머리 높이 앵커 → 오른쪽 (m). 머리를 비켜 어깨 위로 보는 자리")]
        public float otsShoulder = 0.42f;
        [Tooltip("머리 높이 앵커 → 위 (m). 음수 = 어깨 쪽으로 내림")]
        public float otsHeight = -0.08f;
        public float otsFov = 46f;
        public float rigBlendTime = 0.12f;

        [Header("Follow")]
        [Tooltip("수직 추종 스무딩 (계단/앉기 흔들림 흡수)")]
        public float verticalSmoothTime = 0.06f;
        public float crouchDrop = 0.45f;

        [Header("Collision")]
        public float collisionRadius = 0.22f;
        public float collisionPadding = 0.05f;

        [Header("Occluders")]
        [Tooltip("카메라와 플레이어 사이에 낀 캐릭터(좀비/팀원)는 디더 반투명으로 (셰이더 그래프 L4D/CharacterOcclusionFade)")]
        public float occluderRadius = 0.35f;
        [Tooltip("카메라에서 이 거리 안에 들어온 캐릭터도 반투명으로 (바짝 붙어 화면을 덮거나 근평면에 잘리는 팀원)")]
        public float nearFadeRadius = 1.1f;
        [Tooltip("가릴 때 남기는 불투명도: 카메라에 붙을수록 x, 2m 이상 떨어지면 y")]
        public Vector2 occluderAlpha = new Vector2(0.18f, 0.5f);
        [Tooltip("카메라가 내 몸(가슴~머리)에서 이만큼 안으로 붙으면 내 캐릭터도 반투명으로 (벽에 밀린 어깨 너머 카메라)")]
        public float selfFadeDistance = 0.35f;

        [Header("View Distance (안개)")]
        [Tooltip("시야 거리(farClipPlane)를 안개가 거의 다 덮는 거리로 줄인다 — 카메라 배경이 안개 색이라 화면 차이 없이 먼 렌더러를 그리지 않는다. 끄면 카메라 값 그대로")]
        public bool fogFarClip = true;
        [Tooltip("안개를 지나 이 비율만큼만 보이는 거리에서 자른다 (0.01 = 1%)")]
        public float fogFarClipVisibility = 0.01f;
        [Tooltip("안개가 아주 짙어도 이보다 가깝게는 자르지 않는다 (m)")]
        public float minFarClip = 60f;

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
        // 조준경 시점 진행도 (ScopeView 가 매 프레임 넣음, 0 = 어깨 너머, 1 = 조준경 안) + 그때의 눈 위치
        public float ScopeAmount { get; set; }
        // PiP 조준경 시점에서 내 캐릭터를 지울 때 남길 것 (총 모델 — 눈앞의 조준경 몸통·렌즈), ScopeView 가 넣음
        public Transform ScopeKeep { get; set; }
        // 조준경 시점에서 내 캐릭터를 지울지 (PiP 는 머리 뼈만 접고 지우지 않음 — ScopeView)
        public bool ScopeFadeSelf { get; set; } = true;
        public Vector3 ScopeEye { get; set; }
        public float ScopeSensitivity { get; set; } = 1f;
        // 시야각 덮어쓰기 (0 = 없음, 조준 리그 블렌드만큼 — 락픽 견착 줌)
        public float FovOverride { get; set; }
        // 마우스가 정한 조준 광선 (카메라 리그 위치·회전). 조준경 시점에선 카메라가 총을 따라가므로 transform 대신 이것으로 조준점을 잡는다
        public Vector3 LookPosition => _lookPos;
        public Quaternion LookRotation => _lookRot;
        Vector3 _lookPos;
        Quaternion _lookRot = Quaternion.identity;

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
            _lookPos = transform.position;
            _lookRot = transform.rotation;
            if (GetComponent<ScopeView>() == null) gameObject.AddComponent<ScopeView>();
            ApplyFogFarClip();
        }

        // 안개가 visibility 만큼만 남기는 거리 (m, 안개가 없으면 -1). URP 와 같은 식: 지수 = exp(-밀도·z), 지수 제곱 = exp(-(밀도·z)²), 선형 = 끝 거리
        public static float FogCutoffDistance(float visibility)
        {
            if (!RenderSettings.fog) return -1f;
            float d = RenderSettings.fogDensity;
            switch (RenderSettings.fogMode)
            {
                case FogMode.Linear: return RenderSettings.fogEndDistance;
                case FogMode.Exponential: return d > 0f ? -Mathf.Log(visibility) / d : -1f;
                default: return d > 0f ? Mathf.Sqrt(-Mathf.Log(visibility)) / d : -1f;
            }
        }

        // 시야 거리 = 씬 안개가 1% 만 남기는 거리 (최대 = 씬에 저장된 값 300m). 2026-10-10 성능: 오픈 미션 300 → 204m, 챕터 1 300 → 77m
        void ApplyFogFarClip()
        {
            if (!fogFarClip) return;
            float cut = FogCutoffDistance(fogFarClipVisibility);
            if (cut > 0f) Cam.farClipPlane = Mathf.Min(Mathf.Max(cut, minFarClip), Cam.farClipPlane);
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

            if (LookEnabled && !QuickChat.WheelOpen && (Cursor.lockState == CursorLockMode.Locked || GameInput.I.SimActive))
            {
                // 설정: 감도 배율, Y축 반전 (가상 입력은 테스트 재현성을 위해 설정을 무시)
                bool sim = GameInput.I.SimActive;
                float sens = sensitivity * (sim ? 1f : GameSettings.Sensitivity);
                Vector2 look = GameInput.I.LookDelta * sens * Mathf.Lerp(1f, aimSensitivityMultiplier, _blend) * Mathf.Lerp(1f, ScopeSensitivity, ScopeAmount);
                if (!sim && GameSettings.InvertY) look.y = -look.y;
                Yaw += look.x;
                Pitch = Mathf.Clamp(Pitch - look.y, minPitch, maxPitch);
            }

            _blend = Mathf.SmoothDamp(_blend, IsAiming ? 1f : 0f, ref _blendVelocity, rigBlendTime);
            _kick = Vector2.Lerp(_kick, Vector2.zero, 1f - Mathf.Exp(-kickReturnSpeed * dt));
            _shake = Mathf.MoveTowards(_shake, 0f, shakeDecay * dt * Mathf.Max(0.2f, _shake));

            float dist = Mathf.Lerp(distance, otsDistance, _blend);
            float side = Mathf.Lerp(shoulder, otsShoulder, _blend);
            float up = Mathf.Lerp(height, otsHeight, _blend);
            Cam.fieldOfView = Mathf.Lerp(fov, FovOverride > 0f ? FovOverride : otsFov, _blend);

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

            _lookPos = pivot + back * _currentDistance;
            _lookRot = rot;
            transform.SetPositionAndRotation(_lookPos, rot);
            FadeOccluders(transform.position, anchor);
        }

        static readonly Collider[] OccluderBuffer = new Collider[96];
        OcclusionFader _fader;
        // 카메라를 가려 반투명 중인 캐릭터의 불투명도 (1 = 그대로)
        public float OcclusionFade(Transform root) => _fader != null ? _fader.FadeOf(root) : 1f;
        public string OcclusionState => _fader != null ? _fader.Describe() : "none";

        void OnDestroy()
        {
            if (_fader != null) _fader.Clear();
        }

        // 카메라 → 플레이어의 머리/가슴/발 세 줄(캡슐)과 카메라 바로 앞(구)에 있는 캐릭터를 거리에 따라 반투명하게. 빠지면 서서히 원래대로.
        // 캐릭터 콜라이더(CharacterController)가 모델보다 작아 머리 한 줄로는 다리/몸을 가리는 팀원을 놓친다
        void FadeOccluders(Vector3 camPos, Vector3 anchor)
        {
            if (_fader == null) _fader = new OcclusionFader(GameDatabase.I != null ? GameDatabase.I.occlusionFadeShader : null);
            FadeAlong(camPos, anchor);
            if (ignoreRoot != null)
            {
                FadeAlong(camPos, ignoreRoot.position + Vector3.up * 1.0f);
                FadeAlong(camPos, ignoreRoot.position + Vector3.up * 0.3f);
            }
            int m = Physics.OverlapSphereNonAlloc(camPos, nearFadeRadius, OccluderBuffer, Layers.CharacterMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < m; i++) Occlude(OccluderBuffer[i], camPos);
            FadeSelf(camPos, anchor);
            _fader.Tick(Time.deltaTime);
        }

        // 내 캐릭터: 조준경 시점이면 빨리 완전히 지우고(눈이 머리 안을 지나감), 벽에 밀려 카메라가 가슴~머리에 붙으면 반투명
        void FadeSelf(Vector3 camPos, Vector3 anchor)
        {
            if (ignoreRoot == null) return;
            if (ScopeAmount > 0.01f)
            {
                if (ScopeFadeSelf) _fader.Request(ignoreRoot, 1f - Mathf.InverseLerp(0f, 0.5f, ScopeAmount), 4f, ScopeKeep);
                return;
            }
            Vector3 a = ignoreRoot.position + Vector3.up * 0.9f;
            Vector3 ab = anchor - a;
            float t = Mathf.Clamp01(Vector3.Dot(camPos - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
            float d = Vector3.Distance(camPos, a + ab * t) - 0.12f;
            if (d < selfFadeDistance) _fader.Request(ignoreRoot, Mathf.Lerp(0.2f, 1f, Mathf.InverseLerp(0.1f, selfFadeDistance, d)));
        }

        void FadeAlong(Vector3 camPos, Vector3 point)
        {
            Vector3 to = point - camPos;
            float len = to.magnitude;
            if (len <= 0.6f) return;
            Vector3 end = camPos + to * ((len - 0.5f) / len);
            int n = Physics.OverlapCapsuleNonAlloc(camPos, end, occluderRadius, OccluderBuffer, Layers.CharacterMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++) Occlude(OccluderBuffer[i], camPos);
        }

        void Occlude(Collider c, Vector3 camPos)
        {
            // 캐릭터 루트 = 체력 컴포넌트가 있는 오브젝트 (생존자/커먼/특수/표적). 레벨 아래 표적이 레벨 전체를 잡지 않게
            Health h = c.GetComponentInParent<Health>();
            Transform root = h != null ? h.transform : c.attachedRigidbody != null ? c.attachedRigidbody.transform : c.transform;
            if (ignoreRoot != null && root.IsChildOf(ignoreRoot)) return;
            float d = Vector3.Distance(camPos, c.bounds.ClosestPoint(camPos));
            _fader.Request(root, Mathf.Lerp(occluderAlpha.x, occluderAlpha.y, Mathf.InverseLerp(0.25f, 2.2f, d)));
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
        // 마우스 광선(리그 회전) 기준 — 조준경 시점에서도 총은 이 점을 드래그로 따라가고 카메라는 총을 따라간다 (광선 시작은 눈 위치)
        public Vector3 GetAimPoint(float maxDistance, int mask, out RaycastHit hit, out bool hasHit)
        {
            Vector3 origin = ScopeAmount > 0.5f ? ScopeEye : _lookPos;
            Vector3 forward = _lookRot * Vector3.forward;
            float skip = target != null ? Mathf.Max(0f, Vector3.Dot(target.position - origin, forward) - 0.4f) : 0f;
            Vector3 start = origin + forward * skip;
            hasHit = PhysicsUtil.Raycast(start, forward, maxDistance, mask, ignoreRoot, out hit);
            return hasHit ? hit.point : start + forward * maxDistance;
        }
    }
}
