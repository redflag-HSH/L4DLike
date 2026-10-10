using UnityEngine;

namespace L4D
{
    // 특수 감염자 공용 절차적 애니메이션: SpecialInfected 의 Pose* 값과 속도로 몸/팔/다리를 움직인다.
    public class SpecialVisual : MonoBehaviour
    {
        public SpecialInfected ai;
        public Transform body, armL, armR, legL, legR;
        [Tooltip("웅크릴 때 몸통을 낮추는 높이")]
        public float crouchDrop = 0.45f;
        public float strideFrequency = 3f;
        public float maxLegSwing = 40f;

        float _phase;
        Vector3 _bodyBase;
        Quaternion _bodyRot = Quaternion.identity;
        float _armL, _armR;

        void Awake()
        {
            if (body != null) _bodyBase = body.localPosition;
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_LateUpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.SpecialVisual.LateUpdate");
        void LateUpdate() { using (s_LateUpdateMarker.Auto()) LateUpdateBody(); }

        void LateUpdateBody()
        {
            if (ai == null || ai.IsDead || body == null) return;
            float dt = Time.deltaTime;
            Vector3 v = ai.Velocity;
            v.y = 0f;
            float speed01 = Mathf.Clamp01(v.magnitude / 6f);
            _phase += v.magnitude * strideFrequency * dt;

            float crouch = ai.PoseCrouch;
            float pitch = 10f + speed01 * 14f + crouch * 30f - ai.StaggerAmount * 30f;
            _bodyRot = Quaternion.Slerp(_bodyRot, Quaternion.Euler(pitch, 0f, Mathf.Sin(_phase) * 4f * speed01), 1f - Mathf.Exp(-10f * dt));
            body.localRotation = _bodyRot;
            body.localPosition = _bodyBase + Vector3.down * (crouch * crouchDrop);

            // 팔: 앞으로 뻗기(-90) / 머리 위로 들기(-170)
            float forward = Mathf.Lerp(-10f, -95f, ai.PoseArmsForward);
            float target = Mathf.Lerp(forward, -170f, ai.PoseArmsUp);
            float swing = Mathf.Sin(_phase * 0.5f) * 20f * speed01;
            float k = 1f - Mathf.Exp(-12f * dt);
            _armR = Mathf.Lerp(_armR, target + swing, k);
            _armL = Mathf.Lerp(_armL, target - swing, k);
            if (armR != null) armR.localRotation = Quaternion.Euler(_armR, 0f, -8f);
            if (armL != null) armL.localRotation = Quaternion.Euler(_armL, 0f, 8f);

            float leg = Mathf.Sin(_phase) * maxLegSwing * speed01;
            float bend = crouch * 50f;
            if (legL != null) legL.localRotation = Quaternion.Euler(leg - bend, 0f, 0f);
            if (legR != null) legR.localRotation = Quaternion.Euler(-leg - bend, 0f, 0f);
        }
    }
}
