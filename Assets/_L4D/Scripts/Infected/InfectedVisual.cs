using UnityEngine;

namespace L4D
{
    // 커먼 좀비 절차적 애니메이션: 달릴 때 앞으로 숙이고 팔을 뻗고, 공격 시 휘두르고, 경직 시 뒤로 젖힌다.
    // 서버/클라이언트 모두 복제된 상태(CommonInfected.CurrentState/AttackPhase/StaggerAmount)와 속도로 같은 자세를 만든다.
    public class InfectedVisual : MonoBehaviour
    {
        public CommonInfected ai;
        public Transform body, armL, armR, legL, legR;
        public Renderer shirtRenderer;
        public Color[] shirtColors =
        {
            new Color(0.35f, 0.3f, 0.25f), new Color(0.25f, 0.3f, 0.36f), new Color(0.42f, 0.4f, 0.36f),
            new Color(0.3f, 0.22f, 0.22f), new Color(0.22f, 0.3f, 0.24f), new Color(0.5f, 0.45f, 0.3f),
        };

        float _phase, _seed;
        Quaternion _bodyRot = Quaternion.identity;
        float _armPitchL, _armPitchR;

        void Awake() => Init(Random.Range(0, int.MaxValue));

        // 체격/셔츠 색. 네트워크에서는 NetworkObjectId 로 시드를 맞춰 모든 피어가 같은 모습을 본다
        public void Init(int seed)
        {
            var rng = new System.Random(seed);
            float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            _seed = Range(0f, 100f);
            _phase = _seed;
            float scale = Range(0.92f, 1.08f);
            transform.localScale = new Vector3(scale, scale * Range(0.96f, 1.04f), scale);
            if (shirtRenderer != null)
            {
                var mpb = new MaterialPropertyBlock();
                mpb.SetColor("_BaseColor", shirtColors[rng.Next(shirtColors.Length)] * Range(0.8f, 1.1f));
                shirtRenderer.SetPropertyBlock(mpb);
            }
        }

        void LateUpdate()
        {
            if (ai == null || ai.IsDead) return;
            float dt = Time.deltaTime;
            Vector3 v = ai.Velocity;
            v.y = 0f;
            float speed = v.magnitude;
            float speed01 = Mathf.Clamp01(speed / 5.5f);
            _phase += speed * dt * 3.4f;

            // 몸통: 추적 중 앞으로 숙임, 경직 시 뒤로, 대기 중 흔들
            float t = Time.time + _seed;
            float pitch = 8f + speed01 * 16f - ai.StaggerAmount * 35f;
            float roll = Mathf.Sin(t * 0.9f) * 5f * (1f - speed01) + Mathf.Sin(_phase) * 4f * speed01;
            float attack = ai.AttackPhase;
            if (attack > 0f) pitch += Mathf.Sin(attack * Mathf.PI) * 18f;
            _bodyRot = Quaternion.Slerp(_bodyRot, Quaternion.Euler(pitch, 0f, roll), 1f - Mathf.Exp(-10f * dt));
            if (body != null) body.localRotation = _bodyRot;

            // 팔: 대기 = 늘어뜨림, 추적 = 앞으로 뻗음, 공격 = 위에서 아래로 휘두름 (오른팔 먼저)
            bool chasing = ai.CurrentState == CommonInfected.State.Chase || ai.CurrentState == CommonInfected.State.Attack;
            float reach = chasing ? -70f - Mathf.Sin(_phase * 0.5f) * 12f : -8f + Mathf.Sin(t * 1.3f) * 6f;
            float targetR = reach, targetL = reach + (chasing ? 10f : 0f);
            if (attack > 0f)
            {
                targetR = Mathf.Lerp(-160f, -10f, Mathf.SmoothStep(0f, 1f, attack * 1.3f));
                targetL = Mathf.Lerp(-130f, -30f, Mathf.SmoothStep(0f, 1f, attack * 1.1f));
            }
            if (ai.StaggerAmount > 0f)
            {
                targetR = targetL = -120f * ai.StaggerAmount;
            }
            float k = 1f - Mathf.Exp(-14f * dt);
            _armPitchR = Mathf.Lerp(_armPitchR, targetR, k);
            _armPitchL = Mathf.Lerp(_armPitchL, targetL, k);
            if (armR != null) armR.localRotation = Quaternion.Euler(_armPitchR, 0f, -6f);
            if (armL != null) armL.localRotation = Quaternion.Euler(_armPitchL, 0f, 6f);

            // 다리
            float swing = Mathf.Sin(_phase) * 40f * speed01;
            if (legL != null) legL.localRotation = Quaternion.Euler(swing, 0f, 0f);
            if (legR != null) legR.localRotation = Quaternion.Euler(-swing, 0f, 0f);
        }
    }
}
