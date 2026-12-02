using UnityEngine;

namespace L4D
{
    // 투척물 포물선 미리보기 (내 화면만, PlayerController 가 만든다): 던질 자리·속도로 중력 궤적을 따라가다 처음 부딪히는 곳까지 선 + 떨어질 자리 고리.
    //   실제 투사체는 튕기거나 굴러가므로 "처음 닿는 곳" 까지만 보여 준다
    public class ThrowArc : MonoBehaviour
    {
        const int MaxPoints = 90;
        const float Step = 0.033f;
        const int RingPoints = 24;

        LineRenderer _line, _ring;
        readonly Vector3[] _pts = new Vector3[MaxPoints];
        readonly Vector3[] _ringPts = new Vector3[RingPoints];

        public static ThrowArc Create()
        {
            var go = new GameObject("[ThrowArc]");
            var a = go.AddComponent<ThrowArc>();
            a.Init();
            return a;
        }

        void Init()
        {
            GameDatabase db = GameDatabase.I;
            Material mat = db != null && db.tracerMaterial != null ? db.tracerMaterial : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            _line = MakeLine("Arc", mat, 0.022f);
            _ring = MakeLine("Ring", mat, 0.02f);
            _ring.loop = true;
            Hide();
        }

        LineRenderer MakeLine(string name, Material mat, float width)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = mat;
            lr.useWorldSpace = true;
            lr.widthMultiplier = width;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.95f, 0.8f), 0f), new GradientColorKey(new Color(1f, 0.8f, 0.4f), 1f) },
                new[] { new GradientAlphaKey(0.15f, 0f), new GradientAlphaKey(0.8f, 0.25f), new GradientAlphaKey(0.9f, 1f) });
            lr.colorGradient = g;
            return lr;
        }

        public void Hide()
        {
            if (_line != null) _line.enabled = false;
            if (_ring != null) _ring.enabled = false;
        }

        // 투사체는 Debris 레이어라 생존자 몸을 지나간다 → 미리보기도 환경 + (깨지는 병이면) 감염자·인간형 적까지만
        // 궤적이 처음 닿는 곳만 (선 없이 — 거치 유탄발사기 레티클). 3초 안에 닿지 않으면 false
        public static bool Predict(Vector3 origin, Vector3 velocity, Transform ignore, bool hitsCharacters, out Vector3 point)
        {
            int mask = Layers.EnvironmentMask | (hitsCharacters ? 1 << Layers.Infected : 0);
            Vector3 p = origin, v = velocity;
            for (int i = 1; i < MaxPoints; i++)
            {
                Vector3 next = p + v * Step + 0.5f * Physics.gravity * (Step * Step);
                v += Physics.gravity * Step;
                Vector3 d = next - p;
                float m = d.magnitude;
                if (m > 0.0001f && PhysicsUtil.Raycast(p, d / m, m, mask, ignore, out RaycastHit hit))
                {
                    point = hit.point;
                    return true;
                }
                p = next;
            }
            point = p;
            return false;
        }

        // ringRadius = 떨어질 자리 고리 반지름 (투척물 0.35m, 유탄발사기 = 폭발 반경)
        public void Show(Vector3 origin, Vector3 velocity, Transform ignore, bool hitsCharacters = false, float ringRadius = 0.35f)
        {
            int mask = Layers.EnvironmentMask | (hitsCharacters ? 1 << Layers.Infected : 0);
            Vector3 p = origin, v = velocity;
            int n = 0;
            _pts[n++] = p;
            bool hitSomething = false;
            Vector3 hitPoint = p, hitNormal = Vector3.up;
            for (int i = 1; i < MaxPoints; i++)
            {
                Vector3 next = p + v * Step + 0.5f * Physics.gravity * (Step * Step);
                v += Physics.gravity * Step;
                Vector3 d = next - p;
                float m = d.magnitude;
                if (m > 0.0001f && PhysicsUtil.Raycast(p, d / m, m, mask, ignore, out RaycastHit hit))
                {
                    _pts[n++] = hit.point;
                    hitSomething = true;
                    hitPoint = hit.point;
                    hitNormal = hit.normal;
                    break;
                }
                p = next;
                _pts[n++] = p;
            }
            _line.positionCount = n;
            _line.SetPositions(_pts);
            _line.enabled = true;
            if (!hitSomething)
            {
                _ring.enabled = false;
                return;
            }
            Vector3 a = Vector3.Cross(hitNormal, Vector3.right);
            if (a.sqrMagnitude < 0.01f) a = Vector3.Cross(hitNormal, Vector3.forward);
            a.Normalize();
            Vector3 b = Vector3.Cross(hitNormal, a);
            for (int i = 0; i < RingPoints; i++)
            {
                float t = i * Mathf.PI * 2f / RingPoints;
                _ringPts[i] = hitPoint + hitNormal * 0.03f + (a * Mathf.Cos(t) + b * Mathf.Sin(t)) * ringRadius;
            }
            _ring.positionCount = RingPoints;
            _ring.SetPositions(_ringPts);
            _ring.enabled = true;
        }
    }
}
