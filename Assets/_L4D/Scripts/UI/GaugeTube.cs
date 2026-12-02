using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 몸 옆 게이지(BodyGauge)의 호 하나를 입체 관으로 그리는 UI 그래픽 (2026-11-30 사용자 요청 "3D 오브젝트 느낌").
    //   캔버스 평면의 호(오른쪽 0° 가운데 ±half°, 아래 끝부터 fill 만큼)를 따라 단면이 반원인 관을 카메라 쪽(−z)으로 볼록하게 세운다.
    //   음영(왼쪽 위 앞에서 오는 빛의 확산 + 반사광)을 정점 색에 구워 장면 조명과 무관하게 같은 모습 — 월드 캔버스가 기울어 있어 원근으로 입체가 보인다.
    //   양 끝은 반원 마개로 막는다. 정점 = (조각 + 1) × (단면 + 1) + 마개
    [RequireComponent(typeof(CanvasRenderer))]
    public class GaugeTube : MaskableGraphic
    {
        [Tooltip("호 반지름 (캔버스 px)")] public float radius = 60f;
        [Tooltip("관 지름 (캔버스 px)")] public float thickness = 7f;
        [Tooltip("호 범위 ± 도 (오른쪽 0° 가운데)")] public float half = 55f;
        [Range(0f, 1f)] public float fill = 1f;
        [Tooltip("반사광 세기")] public float gloss = 0.6f;
        [Tooltip("볼록한 높이 배율 (1 = 반원)")] public float bulge = 1f;

        const int Segs = 44, Sides = 8;
        static readonly Vector3 Light = new Vector3(-0.45f, 0.6f, -0.66f).normalized;   // 캔버스 로컬, −z = 카메라 쪽
        static readonly Vector3 HalfVec = (Light + Vector3.back).normalized;

        public void Set(float value, Color c)
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Abs(value - fill) > 0.0005f) { fill = value; SetVerticesDirty(); }
            if (color != c) color = c;   // Graphic.color 가 다시 그리기를 부른다
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (fill <= 0.002f) return;
            Color baseC = color;
            int n = Mathf.Max(1, Mathf.CeilToInt(Segs * fill));
            float a0 = -half * Mathf.Deg2Rad, a1 = (-half + 2f * half * fill) * Mathf.Deg2Rad;
            float r = thickness * 0.5f;

            for (int i = 0; i <= n; i++)
            {
                float t = Mathf.Lerp(a0, a1, i / (float)n);
                var dir = new Vector3(Mathf.Cos(t), Mathf.Sin(t), 0f);
                for (int j = 0; j <= Sides; j++)
                {
                    float phi = Mathf.Lerp(-90f, 90f, j / (float)Sides) * Mathf.Deg2Rad;   // −90 = 안쪽 가장자리, +90 = 바깥
                    Vector3 normal = (dir * Mathf.Sin(phi) + Vector3.back * Mathf.Cos(phi)).normalized;
                    Vector3 pos = dir * (radius + r * Mathf.Sin(phi)) + Vector3.back * (r * Mathf.Cos(phi) * bulge);
                    vh.AddVert(pos, Shade(baseC, normal), Vector4.zero);
                }
            }
            int row = Sides + 1;
            for (int i = 0; i < n; i++)
            for (int j = 0; j < Sides; j++)
            {
                int a = i * row + j, b = (i + 1) * row + j;
                vh.AddTriangle(a, b, b + 1);
                vh.AddTriangle(a, b + 1, a + 1);
            }

            Cap(vh, a0, -1f, baseC, r);
            Cap(vh, a1, 1f, baseC, r);
        }

        // 끝 마개: 그 자리의 단면 반원을 부채꼴로 채움 (면 방향 = 호의 접선)
        void Cap(VertexHelper vh, float t, float side, Color baseC, float r)
        {
            var dir = new Vector3(Mathf.Cos(t), Mathf.Sin(t), 0f);
            var tangent = new Vector3(-Mathf.Sin(t), Mathf.Cos(t), 0f) * side;
            Color c = Shade(baseC, tangent);
            int center = vh.currentVertCount;
            vh.AddVert(dir * radius + Vector3.back * (r * 0.4f * bulge), c, Vector4.zero);
            for (int j = 0; j <= Sides; j++)
            {
                float phi = Mathf.Lerp(-90f, 90f, j / (float)Sides) * Mathf.Deg2Rad;
                vh.AddVert(dir * (radius + r * Mathf.Sin(phi)) + Vector3.back * (r * Mathf.Cos(phi) * bulge), c, Vector4.zero);
            }
            for (int j = 0; j < Sides; j++) vh.AddTriangle(center, center + 1 + j, center + 2 + j);
        }

        Color Shade(Color baseC, Vector3 normal)
        {
            float diffuse = 0.38f + 0.62f * Mathf.Max(0f, Vector3.Dot(normal, Light));
            float spec = Mathf.Pow(Mathf.Max(0f, Vector3.Dot(normal, HalfVec)), 26f) * gloss;
            return new Color(Mathf.Min(1f, baseC.r * diffuse + spec), Mathf.Min(1f, baseC.g * diffuse + spec), Mathf.Min(1f, baseC.b * diffuse + spec), baseC.a);
        }
    }
}
