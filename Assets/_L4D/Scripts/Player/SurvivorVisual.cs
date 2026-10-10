using UnityEngine;

namespace L4D
{
    // 프리미티브 캐릭터용 절차적 애니메이션.
    // 가속도 방향으로 몸이 기울어 이동 관성이 눈에 보이게 하고, 속도에 맞춰 다리를 흔든다.
    public class SurvivorVisual : MonoBehaviour
    {
        public SurvivorMotor motor;
        public SurvivorHealth health;
        public Transform body;   // 기울기/바운스를 적용할 상체 루트
        public Transform legL, legR;
        public Transform model;  // 다운/사망 자세용 전체 루트

        [Header("Lean")]
        [Tooltip("가속도 1 m/s² 당 기울기 (도)")]
        public float leanPerAcceleration = 0.9f;
        [Tooltip("달리는 속도 1 m/s 당 앞으로 숙이는 각 (도)")]
        public float leanPerSpeed = 1.2f;
        public float maxLean = 16f;
        public float leanSmoothing = 10f;

        [Header("Gait")]
        public float strideFrequency = 3.1f;
        public float maxLegSwing = 38f;
        public float bobHeight = 0.05f;
        public float crouchBodyDrop = 0.45f;

        Vector3 _lastVelocity;
        Vector3 _smoothedAccel;
        Quaternion _lean = Quaternion.identity;
        float _phase;
        Vector3 _bodyBase;
        Vector3 _legScale;

        void Awake()
        {
            if (body != null) _bodyBase = body.localPosition;
            if (legL != null) _legScale = legL.localScale;
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_LateUpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.SurvivorVisual.LateUpdate");
        void LateUpdate() { using (s_LateUpdateMarker.Auto()) LateUpdateBody(); }

        void LateUpdateBody()
        {
            if (motor == null || body == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            Vector3 velocity = motor.PlanarVelocity;
            Vector3 accel = (velocity - _lastVelocity) / dt;
            _lastVelocity = velocity;
            _smoothedAccel = Vector3.Lerp(_smoothedAccel, accel, 1f - Mathf.Exp(-leanSmoothing * dt));

            // 로컬 공간 가속/속도 → 앞뒤(pitch)/좌우(roll) 기울기
            Vector3 localAccel = transform.InverseTransformDirection(_smoothedAccel);
            Vector3 localVel = transform.InverseTransformDirection(velocity);
            float pitch = Mathf.Clamp(localAccel.z * leanPerAcceleration + localVel.z * leanPerSpeed, -maxLean, maxLean);
            float roll = Mathf.Clamp(-localAccel.x * leanPerAcceleration - localVel.x * leanPerSpeed * 0.5f, -maxLean, maxLean);
            _lean = Quaternion.Slerp(_lean, Quaternion.Euler(pitch, 0f, roll), 1f - Mathf.Exp(-leanSmoothing * dt));
            body.localRotation = _lean;

            // 걸음
            float speed = velocity.magnitude;
            float speed01 = Mathf.Clamp01(speed / 6f);
            if (motor.IsGrounded) _phase += speed * strideFrequency * dt;
            float swing = Mathf.Sin(_phase) * maxLegSwing * speed01;

            float bob = Mathf.Abs(Mathf.Sin(_phase)) * bobHeight * speed01;
            body.localPosition = _bodyBase + Vector3.up * (bob - motor.CrouchAmount * crouchBodyDrop);

            // 이동 방향에 수직인 축으로 다리를 흔든다 (옆걸음도 자연스럽게)
            Vector3 moveDir = localVel.sqrMagnitude > 0.01f ? localVel.normalized : Vector3.forward;
            Vector3 axis = Vector3.Cross(Vector3.up, moveDir);
            if (!motor.IsGrounded) swing = 25f; // 공중: 다리 앞뒤로 벌림
            SetLeg(legL, axis, swing);
            SetLeg(legR, axis, -swing);

            ApplyDownPose(dt);
        }

        float _down, _dead;

        // 다운: 주저앉아 뒤로 기댐 / 사망: 옆으로 쓰러짐
        void ApplyDownPose(float dt)
        {
            if (health == null || model == null) return;
            bool pounced = health.PinnedBy != null && health.PinnedBy.Type == SpecialType.Hunter;
            _down = Mathf.MoveTowards(_down, health.IsIncapacitated || health.IsDead || pounced ? 1f : 0f, dt * 3f);
            _dead = Mathf.MoveTowards(_dead, health.IsDead ? 1f : 0f, dt * 2f);
            if (_down <= 0f)
            {
                model.localPosition = Vector3.zero;
                model.localRotation = Quaternion.identity;
                return;
            }

            model.localPosition = new Vector3(0f, -0.62f * _down, 0f);
            model.localRotation = Quaternion.Euler(-18f * _down, 0f, 70f * _dead);
            Quaternion legs = Quaternion.Euler(-80f * _down, 0f, 0f);
            if (legL != null) legL.localRotation = legs * Quaternion.Euler(0f, 0f, -8f);
            if (legR != null) legR.localRotation = legs * Quaternion.Euler(0f, 0f, 8f);
        }

        void SetLeg(Transform leg, Vector3 axis, float angle)
        {
            if (leg == null) return;
            leg.localRotation = Quaternion.AngleAxis(angle, axis);
            Vector3 s = _legScale;
            s.y *= Mathf.Lerp(1f, 0.55f, motor.CrouchAmount);
            leg.localScale = s;
        }
    }
}
