using System.Collections.Generic;
using UnityEngine;

namespace L4D.EditorTools
{
    // 절차 메시 — 자연물(나무·바위·덤불·선인장)과 차량. 콜라이더 오브젝트는 그대로 두고 보이는 메시만 바꾼다
    public static partial class EnvMeshes
    {
        // ------------------------------------------------------------------ 나무

        // 줄기 + 수관을 메시 하나로 (서브메시 0 = 줄기, 1 = 잎). root 밑에 Visual 을 만든다 — 줄기 콜라이더는 부르는 쪽이 따로 둔다
        public static void MakeTree(Transform root, int kind, float s, Material trunk, Material leaf)
        {
            int v = Pick(root.position, 4, kind);
            Mesh mesh = kind == 1 ? Get("Tree.Conifer." + v, () => ConiferBuf(v)) : Get("Tree.Broadleaf." + v, () => BroadleafBuf(v));
            var go = new GameObject("Visual");
            go.transform.SetParent(root, false);
            go.transform.localScale = Vector3.one * s;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { trunk, leaf };
            go.isStatic = true;
        }

        // 활엽수: 살짝 휜 줄기 + 가지 + 각진 잎 덩어리 여럿 (s = 1 일 때 높이 약 6.8m)
        static MeshBuf BroadleafBuf(int v)
        {
            var m = new MeshBuf();
            var rng = new System.Random(4100 + v * 17);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            float lx = R(-0.3f, 0.3f), lz = R(-0.3f, 0.3f);
            (float y, float r)[] prof = { (-0.35f, 0.52f), (0.05f, 0.36f), (0.5f, 0.27f), (1.6f, 0.23f), (2.7f, 0.19f), (3.7f, 0.12f) };
            var rings = new List<Vector3[]>();
            foreach ((float y, float r) q in prof)
            {
                float t = Mathf.Clamp01(q.y / 3.7f);
                var ring = new Vector3[8];
                for (int k = 0; k < 8; k++)
                {
                    float a = k * Mathf.PI * 0.25f, rr = q.r * (1f + 0.14f * Mathf.Sin(a * 3f + v * 1.7f) * (1f - t));
                    ring[k] = new Vector3(lx * t * t + Mathf.Cos(a) * rr, q.y, lz * t * t + Mathf.Sin(a) * rr);
                }
                rings.Add(ring);
            }
            m.Sub(0).Loft(rings, true, Shade.Smooth, false, true);
            var top = new Vector3(lx, 3.7f, lz);
            int side = 4 + v % 2;
            for (int i = 0; i < side; i++)
            {
                float ang = i * Mathf.PI * 2f / side + R(-0.4f, 0.4f), d = R(1.05f, 1.5f), rad = R(1.05f, 1.4f);
                var c = top + new Vector3(Mathf.Cos(ang) * d, R(0.1f, 1.1f), Mathf.Sin(ang) * d);
                m.Sub(0).Tube(new Vector3(lx * 0.5f, R(2.4f, 3.1f), lz * 0.5f), c - Vector3.up * rad * 0.35f, 0.09f, 0.035f, 5, Shade.Smooth, false);
                m.Sub(1).Blob(c, new Vector3(rad, rad * 0.78f, rad), 1, 0.17f, v * 11.3f + i * 4.7f, false, 1.9f);
            }
            float main = R(1.75f, 2f);
            m.Sub(1).Blob(top + Vector3.up * 1.15f, new Vector3(main, main * 0.78f, main), 1, 0.15f, v * 5.1f + 31f, false, 1.7f);
            m.Sub(1).Blob(top + new Vector3(R(-0.35f, 0.35f), 2.25f, R(-0.35f, 0.35f)), new Vector3(1.15f, 0.9f, 1.15f), 1, 0.18f, v * 3.3f + 57f, false, 2.1f);
            return m;
        }

        // 침엽수: 곧은 줄기 + 들쭉날쭉한 층층 가지 (s = 1 일 때 높이 약 8.7m)
        static MeshBuf ConiferBuf(int v)
        {
            var m = new MeshBuf();
            var rng = new System.Random(5200 + v * 23);
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            const float height = 8.7f;
            m.Sub(0).Tube(new Vector3(0f, -0.35f, 0f), new Vector3(0f, height - 0.8f, 0f), 0.3f, 0.05f, 7, Shade.Smooth, false);
            int tiers = 6 + v % 2;
            const int sides = 10;
            m.Sub(1);
            for (int i = 0; i < tiers; i++)
            {
                float t = i / (float)(tiers - 1), y0 = Mathf.Lerp(1.5f, height - 2.1f, t), r0 = Mathf.Lerp(1.6f, 0.55f, t) * R(0.9f, 1.08f), hh = Mathf.Lerp(2.1f, 1.6f, t), spin = R(0f, 1f);
                var low = new Vector3[sides];
                var high = new Vector3[sides];
                for (int k = 0; k < sides; k++)
                {
                    float a = (k + spin) * Mathf.PI * 2f / sides, rr = r0 * (k % 2 == 0 ? 1f : 0.74f) * R(0.92f, 1.08f);
                    low[k] = new Vector3(Mathf.Cos(a) * rr, y0 - (k % 2 == 0 ? 0.22f : 0f), Mathf.Sin(a) * rr);
                    high[k] = new Vector3(Mathf.Cos(a) * r0 * 0.1f, y0 + hh, Mathf.Sin(a) * r0 * 0.1f);
                }
                m.Loft(new[] { low, high }, true, Shade.Flat);
                var under = new Vector3(0f, y0 + hh * 0.25f, 0f);
                for (int k = 0; k < sides; k++) m.Face3(under, low[k], low[(k + 1) % sides], Vector3.down);
            }
            m.Lathe(Vector3.zero, Quaternion.identity, new[] { (0.36f, height - 1.5f, false), (0f, height, false) }, 6, Shade.Flat);
            return m;
        }

        // ------------------------------------------------------------------ 바위 · 덤불 (구 프리미티브 자리, 반지름 0.5)

        // 바위: 구 콜라이더(MeshCollider)는 원래 구 그대로 두고 보이는 메시만 (NavMesh·파쿠르 불변)
        public static void MakeRock(GameObject sphere)
        {
            if (!Active) return;
            var mf = sphere.GetComponent<MeshFilter>();
            var col = sphere.GetComponent<MeshCollider>();
            if (col != null && col.sharedMesh == null) col.sharedMesh = mf.sharedMesh;
            int v = Pick(sphere.transform.position, 5, 3f);
            mf.sharedMesh = Get("Sphere.Rock." + v, () =>
            {
                var m = new MeshBuf();
                m.Blob(Vector3.zero, Vector3.one * 0.47f, 2, 0.2f, v * 9.7f + 2f, false, 1.25f);
                m.Blob(new Vector3(0.2f - v * 0.07f, -0.06f, 0.16f), new Vector3(0.3f, 0.26f, 0.32f), 1, 0.24f, v * 3.9f + 11f, false, 1.6f);
                if (v % 2 == 0) m.Blob(new Vector3(-0.22f, 0.02f, -0.14f), new Vector3(0.24f, 0.3f, 0.24f), 1, 0.24f, v * 6.1f + 23f, false, 1.6f);
                return m;
            });
        }

        // 덤불: 각진 잎 덩어리 서넛
        public static void MakeShrub(GameObject sphere)
        {
            if (!Active) return;
            int v = Pick(sphere.transform.position, 3, 7f);
            sphere.GetComponent<MeshFilter>().sharedMesh = Get("Sphere.Shrub." + v, () =>
            {
                var m = new MeshBuf();
                var rng = new System.Random(6300 + v * 13);
                float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
                m.Blob(new Vector3(0f, 0.02f, 0f), new Vector3(0.34f, 0.36f, 0.34f), 1, 0.3f, v * 2.9f + 5f, false, 2.4f);
                for (int i = 0; i < 3 + v % 2; i++)
                {
                    float a = i * 2.1f + v, d = R(0.16f, 0.24f), r = R(0.2f, 0.27f);
                    m.Blob(new Vector3(Mathf.Cos(a) * d, R(-0.12f, 0.08f), Mathf.Sin(a) * d), new Vector3(r, r * R(0.85f, 1.2f), r), 1, 0.32f, v * 7.7f + i * 3.3f, false, 2.6f);
                }
                return m;
            });
        }

        // ------------------------------------------------------------------ 선인장 · 마른 나무 (캡슐/원기둥 자리)

        // 골이 진 선인장 마디 (캡슐 자리: 반지름 0.5 · 길이 2). 비율(길이/굵기)마다 메시 하나
        public static void MakeCactusPart(GameObject capsule)
        {
            if (!Active) return;
            Vector3 s = capsule.transform.localScale;
            float ratio = Mathf.Round(s.y / Mathf.Max(0.01f, s.x) * 10f) / 10f; // 굵기를 1 로 본 반길이
            capsule.GetComponent<MeshFilter>().sharedMesh = Get($"Capsule.Cactus.{Mathf.RoundToInt(ratio * 10f)}", () =>
            {
                var m = new MeshBuf();
                const int pts = 20;
                var rings = new List<Vector3[]>();
                // 아래 돔 → 몸통 → 위 돔 (반지름 0.5, 몸통 y = ±(ratio - 0.5))
                float body = Mathf.Max(0.05f, ratio - 0.5f);
                var prof = new List<(float r, float y)>();
                for (int i = 0; i <= 4; i++) { float a = -Mathf.PI * 0.5f + i * Mathf.PI * 0.125f; prof.Add((Mathf.Cos(a) * 0.5f, -body + Mathf.Sin(a) * 0.5f)); }
                for (int i = 0; i <= 4; i++) { float a = i * Mathf.PI * 0.125f; prof.Add((Mathf.Cos(a) * 0.5f, body + Mathf.Sin(a) * 0.5f)); }
                foreach ((float r, float y) q in prof)
                {
                    var ring = new Vector3[pts];
                    for (int k = 0; k < pts; k++)
                    {
                        float a = k * Mathf.PI * 2f / pts, rr = q.r * (k % 2 == 0 ? 1f : 0.8f);
                        ring[k] = new Vector3(Mathf.Cos(a) * rr, q.y, Mathf.Sin(a) * rr);
                    }
                    rings.Add(ring);
                }
                m.Loft(rings, true, Shade.Flat);
                return m;
            }, new Vector3(1f, ratio, 1f));
        }

        // 마른 나무 줄기 (원기둥 자리: 지름 0.3s · 높이 3.2s): 밑동이 벌어지고 위로 가늘어지며 살짝 휜다, 꼭대기는 부러짐
        public static void MakeDeadTrunk(GameObject cyl)
        {
            if (!Active) return;
            int v = Pick(cyl.transform.position, 3, 11f);
            cyl.GetComponent<MeshFilter>().sharedMesh = Get("Cylinder.DeadTrunk." + v, () =>
            {
                var m = new MeshBuf();
                var rng = new System.Random(7400 + v * 19);
                float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
                float bx = R(-0.12f, 0.12f), bz = R(-0.12f, 0.12f);
                (float y, float r)[] prof = { (-1.6f, 0.27f), (-1.35f, 0.17f), (-0.5f, 0.14f), (0.5f, 0.115f), (1.2f, 0.09f), (1.6f, 0.06f) };
                var rings = new List<Vector3[]>();
                foreach ((float y, float r) q in prof)
                {
                    float t = Mathf.InverseLerp(-1.6f, 1.6f, q.y);
                    var ring = new Vector3[7];
                    for (int k = 0; k < 7; k++)
                    {
                        float a = k * Mathf.PI * 2f / 7f;
                        ring[k] = new Vector3(bx * Mathf.Sin(t * 2.6f) + Mathf.Cos(a) * q.r, q.y, bz * t * t + Mathf.Sin(a) * q.r);
                    }
                    rings.Add(ring);
                }
                m.Loft(rings, true, Shade.Flat, false, true);
                return m;
            }, new Vector3(0.3f, 1.6f, 0.3f));
        }

        // 마른 가지 (원기둥 자리: 지름 0.12s · 길이 1.5s): 끝이 뾰족하고 잔가지 하나
        public static void MakeBranch(GameObject cyl)
        {
            if (!Active) return;
            cyl.GetComponent<MeshFilter>().sharedMesh = Get("Cylinder.Branch", () =>
            {
                var m = new MeshBuf();
                m.Tube(new Vector3(0f, -0.75f, 0f), new Vector3(0.05f, 0.25f, 0f), 0.06f, 0.035f, 5, Shade.Flat, false);
                m.Tube(new Vector3(0.05f, 0.25f, 0f), new Vector3(-0.02f, 0.78f, 0.04f), 0.035f, 0.008f, 5, Shade.Flat, false);
                m.Tube(new Vector3(0.03f, 0.05f, 0f), new Vector3(0.3f, 0.5f, -0.1f), 0.022f, 0.005f, 4, Shade.Flat, false);
                return m;
            }, new Vector3(0.12f, 0.75f, 0.12f));
        }

        // ------------------------------------------------------------------ 헬기

        // 동체 (캡슐 자리 — Euler(90,0,0) 으로 눕힌 캡슐: 로컬 +y = 기수, 로컬 -z = 위): 낮은 기수 → 넓은 객실 → 꼬리 붐 뿌리로 좁아지는 유선형
        public static void MakeHeliBody(GameObject capsule)
        {
            if (!Active) return;
            Vector3 s = Quant(capsule.transform.localScale);
            capsule.GetComponent<MeshFilter>().sharedMesh = Get("Capsule.Heli." + Key(s), () =>
            {
                var m = new MeshBuf();
                float wx = s.x * 0.5f, ly = s.y, hz = s.z * 0.5f;
                // (길이 위치, 반폭, 위, 아래) — 모두 비율
                (float y, float w, float up, float down)[] sec =
                {
                    (1f, 0.2f, 0.08f, 0.4f), (0.9f, 0.52f, 0.3f, 0.72f), (0.68f, 0.86f, 0.74f, 0.94f), (0.36f, 1f, 1f, 1f), (-0.15f, 1f, 1f, 1f),
                    (-0.52f, 0.88f, 1f, 0.86f), (-0.8f, 0.5f, 0.98f, 0.3f), (-1f, 0.26f, 0.9f, -0.3f),
                };
                const int pts = 16;
                var rings = new List<Vector3[]>();
                foreach ((float y, float w, float up, float down) q in sec)
                {
                    float cv = (q.up - q.down) * 0.5f, hv = (q.up + q.down) * 0.5f;
                    var ring = new Vector3[pts];
                    for (int k = 0; k < pts; k++)
                    {
                        float a = k * Mathf.PI * 2f / pts, cs = Mathf.Cos(a), sn = Mathf.Sin(a);
                        float x = Mathf.Sign(cs) * Mathf.Pow(Mathf.Abs(cs), 0.55f) * q.w * wx, v = (cv + Mathf.Sign(sn) * Mathf.Pow(Mathf.Abs(sn), 0.55f) * hv) * hz;
                        ring[k] = new Vector3(x, q.y * ly, -v);
                    }
                    rings.Add(ring);
                }
                m.Loft(rings, true, Shade.Smooth, true, true);
                return m;
            }, s);
        }

        // 꼬리 붐 (상자 자리, -z = 꼬리): 뒤로 갈수록 가늘어진다
        static MeshBuf TailBoomBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            var rings = new List<Vector3[]>();
            foreach ((float z, float k) q in new[] { (h.z, 1f), (0f, 0.78f), (-h.z, 0.5f) })
            {
                var ring = new Vector3[8];
                for (int i = 0; i < 8; i++)
                {
                    float a = (i + 0.5f) * Mathf.PI * 0.25f;
                    ring[i] = new Vector3(Mathf.Cos(a) * h.x * 1.08f * q.k, h.y * (1f - q.k) + Mathf.Sin(a) * h.y * 1.08f * q.k, q.z);
                }
                rings.Add(ring);
            }
            m.Loft(rings, true, Shade.Smooth, true, true);
            return m;
        }

        // 꼬리 날개 (상자 자리): 뒤로 젖힌 사다리꼴 판
        static MeshBuf TailFinBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            Vector3[] Ring(float x) => new[]
            {
                new Vector3(x, -h.y, h.z), new Vector3(x, -h.y, -h.z), new Vector3(x * 0.5f, h.y, -h.z - s.z * 0.35f), new Vector3(x * 0.5f, h.y, -h.z + s.z * 0.3f),
            };
            m.Loft(new[] { Ring(-h.x), Ring(h.x) }, true, Shade.Flat, true, true);
            return m;
        }

        // 착륙 스키드 (상자 자리, +z = 앞): 둥근 관 + 위로 휜 앞코
        static MeshBuf SkidBuf(Vector3 s)
        {
            var m = new MeshBuf();
            float r = Mathf.Min(s.x, s.y) * 0.5f, hz = s.z * 0.5f;
            m.Tube(new Vector3(0f, 0f, -hz), new Vector3(0f, 0f, hz * 0.84f), r, r, 8);
            m.Tube(new Vector3(0f, 0f, hz * 0.84f), new Vector3(0f, r * 2.2f, hz * 0.96f), r, r, 8);
            m.Tube(new Vector3(0f, r * 2.2f, hz * 0.96f), new Vector3(0f, r * 5.5f, hz), r, r * 0.8f, 8);
            return m;
        }

        // ------------------------------------------------------------------ 차량

        // 틀(도장) 안에 유리를 끼운 면 — a→b→c→d 둘레
        static void Framed(MeshBuf m, Vector3 a, Vector3 b, Vector3 c, Vector3 d, float border, int frame, int glass, Vector3 outward)
        {
            Vector3 ctr = (a + b + c + d) * 0.25f;
            Vector3 In(Vector3 p) => p + (ctr - p).normalized * Mathf.Min(border * 1.5f, (ctr - p).magnitude * 0.45f);
            Vector3 a2 = In(a), b2 = In(b), c2 = In(c), d2 = In(d);
            m.Sub(frame);
            m.Face(a, b, b2, a2, outward);
            m.Face(b, c, c2, b2, outward);
            m.Face(c, d, d2, c2, outward);
            m.Face(d, a, a2, d2, outward);
            m.Sub(glass).Face(a2, b2, c2, d2, outward);
        }

        // 바퀴: 바깥쪽이 ±x. dark = 타이어, chrome = 휠
        static void Wheel(MeshBuf m, Vector3 center, bool right, float r, float width, int dark, int chrome)
        {
            Quaternion rot = Quaternion.Euler(0f, 0f, right ? -90f : 90f);
            float w = width * 0.5f;
            m.Sub(dark).Lathe(center, rot, new[]
            {
                (0f, -w, false), (r * 0.6f, -w, true), (r * 0.93f, -w, false), (r, -w * 0.6f, false), (r, w * 0.6f, false), (r * 0.93f, w, false), (r * 0.62f, w, true),
            }, 14);
            m.Sub(chrome).Lathe(center, rot, new[]
            {
                (r * 0.62f, w * 0.9f, true), (r * 0.5f, w * 0.5f, false), (r * 0.17f, w * 0.45f, true), (r * 0.17f, w * 0.75f, true), (0f, w * 0.8f, false),
            }, 14);
        }

        const int Paint = 0, Glass = 1, Dark = 2, Chrome = 3, Tail = 4;

        // 승용차: 차체 상자(1.9 × 0.9 × 4.4, 중심 y 0.75)에 차 전체 메시를 끼우고 캐빈 상자는 콜라이더만.
        // 서브메시 0 도장 · 1 유리 · 2 검정(타이어·범퍼·하부) · 3 크롬(휠·전조등) · 4 후미등
        public static void MakeCar(GameObject body, GameObject cabin, Material glass)
        {
            if (!Active) return;
            var size = new Vector3(1.9f, 0.9f, 4.4f);
            Swap(body, Get("Cube.Car", CarBuf, size), glass, DarkMat, ChromeMat, TailMat);
            cabin.GetComponent<Renderer>().enabled = false;
        }

        static MeshBuf CarBuf()
        {
            var m = new MeshBuf();
            m.Sub(Tail).Sub(Paint);
            m.Push(new Vector3(0f, -0.75f, 0f)); // 차체 상자 중심 기준
            const float L = 2.2f;
            float HalfW(float z) { float t = Mathf.InverseLerp(1.5f, L, Mathf.Abs(z)); return 0.95f - 0.13f * t * t; }
            float TopY(float z)
            {
                if (z >= 0.95f) { float t = Mathf.InverseLerp(0.95f, L, z); return Mathf.Lerp(1.2f, 1.05f, t) - 0.08f * Mathf.Pow(t, 6f); }
                if (z <= -1.35f) { float t = Mathf.InverseLerp(-1.35f, -L, z); return 1.2f - 0.02f * t - 0.12f * Mathf.Pow(t, 6f); }
                return 1.2f;
            }
            float LowY(float z)
            {
                const float r = 0.47f;
                float d = Mathf.Min(Mathf.Abs(z - 1.4f), Mathf.Abs(z + 1.4f));
                return d < r ? Mathf.Max(0.3f, 0.34f + Mathf.Sqrt(r * r - d * d)) : 0.3f;
            }
            var zs = new List<float>();
            for (int i = 0; i <= 44; i++) zs.Add(-L + i * 0.1f);
            zs.AddRange(new[] { 0.93f, 1.87f, -0.93f, -1.87f });
            zs.Sort();
            // 겉판: 아래(문턱·휠 아치) → 옆 → 어깨 → 위
            var rings = new List<Vector3[]>();
            foreach (float z in zs)
            {
                float w = HalfW(z), yt = TopY(z), yl = LowY(z);
                (float x, float y)[] half = { (w, yl), (w + 0.012f, Mathf.Lerp(yl, yt, 0.5f)), (w - 0.012f, yt - 0.13f), (w - 0.06f, yt - 0.04f), (w - 0.16f, yt) };
                var ring = new Vector3[11];
                for (int i = 0; i < 5; i++)
                {
                    ring[i] = new Vector3(-half[i].x, half[i].y, z);
                    ring[10 - i] = new Vector3(half[i].x, half[i].y, z);
                }
                ring[5] = new Vector3(0f, yt + 0.025f, z);
                rings.Add(ring);
            }
            m.Sub(Paint).Loft(rings, false, Shade.Smooth);
            m.Cap(rings[0], Vector3.back);
            m.Cap(rings[rings.Count - 1], Vector3.forward);
            // 휠 하우스 안쪽 · 문턱 밑 + 하부
            m.Sub(Dark);
            for (int i = 0; i < zs.Count - 1; i++)
            for (int side = -1; side <= 1; side += 2)
            {
                float z0 = zs[i], z1 = zs[i + 1];
                m.Face(new Vector3(side * HalfW(z0), LowY(z0), z0), new Vector3(side * HalfW(z1), LowY(z1), z1), new Vector3(side * 0.72f, LowY(z1), z1), new Vector3(side * 0.72f, LowY(z0), z0), Vector3.down);
            }
            m.Box(new Vector3(0f, 0.57f, 0f), new Vector3(1.44f, 0.62f, 4.2f));
            // 캐빈: 아래 둘레(벨트라인) → 지붕 둘레
            Vector3 bfl = new Vector3(-0.87f, 1.2f, 0.95f), bfr = new Vector3(0.87f, 1.2f, 0.95f), brl = new Vector3(-0.87f, 1.2f, -1.35f), brr = new Vector3(0.87f, 1.2f, -1.35f);
            Vector3 tfl = new Vector3(-0.74f, 1.8f, 0.38f), tfr = new Vector3(0.74f, 1.8f, 0.38f), trl = new Vector3(-0.74f, 1.8f, -1.08f), trr = new Vector3(0.74f, 1.8f, -1.08f);
            Framed(m, bfl, bfr, tfr, tfl, 0.07f, Paint, Glass, new Vector3(0f, 0.6f, 1f));
            Framed(m, brr, brl, trl, trr, 0.07f, Paint, Glass, new Vector3(0f, 0.4f, -1f));
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 bf = side > 0 ? bfr : bfl, br = side > 0 ? brr : brl, tf = side > 0 ? tfr : tfl, tr = side > 0 ? trr : trl;
                Vector3 bm = new Vector3(side * 0.87f, 1.2f, -0.15f), tm = new Vector3(side * 0.74f, 1.8f, -0.3f);
                Framed(m, bf, bm, tm, tf, 0.06f, Paint, Glass, new Vector3(side, 0.2f, 0f));
                Framed(m, bm, br, tr, tm, 0.06f, Paint, Glass, new Vector3(side, 0.2f, 0f));
                // 사이드 미러 · 문 손잡이
                m.Sub(Paint).Box(new Vector3(side * 0.985f, 1.25f, 0.74f), new Vector3(0.13f, 0.1f, 0.08f), 0.02f);
                m.Sub(Chrome).Box(new Vector3(side * 0.955f, 1.02f, 0.2f), new Vector3(0.02f, 0.03f, 0.16f));
                m.Sub(Chrome).Box(new Vector3(side * 0.955f, 1.02f, -0.75f), new Vector3(0.02f, 0.03f, 0.16f));
            }
            m.Sub(Paint).Face(tfl, tfr, trr, trl, Vector3.up);
            // 범퍼 · 그릴 · 번호판
            m.Sub(Dark).Box(new Vector3(0f, 0.47f, 2.17f), new Vector3(1.72f, 0.3f, 0.2f), 0.05f);
            m.Sub(Dark).Box(new Vector3(0f, 0.5f, -2.17f), new Vector3(1.74f, 0.28f, 0.18f), 0.05f);
            m.Sub(Dark).Box(new Vector3(0f, 0.8f, 2.19f), new Vector3(0.8f, 0.16f, 0.05f), 0.01f);
            m.Sub(Chrome).Box(new Vector3(0f, 0.5f, 2.275f), new Vector3(0.36f, 0.11f, 0.012f));
            m.Sub(Chrome).Box(new Vector3(0f, 0.72f, -2.2f), new Vector3(0.36f, 0.11f, 0.012f));
            for (int side = -1; side <= 1; side += 2)
            {
                m.Sub(Chrome).Box(new Vector3(side * 0.6f, 0.85f, 2.175f), new Vector3(0.32f, 0.14f, 0.07f), 0.02f);
                m.Sub(Tail).Box(new Vector3(side * 0.62f, 0.9f, -2.175f), new Vector3(0.3f, 0.16f, 0.07f), 0.02f);
                Wheel(m, new Vector3(side * 0.83f, 0.36f, 1.4f), side > 0, 0.36f, 0.24f, Dark, Chrome);
                Wheel(m, new Vector3(side * 0.83f, 0.36f, -1.4f), side > 0, 0.36f, 0.24f, Dark, Chrome);
            }
            m.Pop();
            return m;
        }

        // 트럭: 짐칸 상자(2.5 × 3 × 8)와 운전석 상자(2.4³)에 각각 메시를 끼운다 (루트 기준 좌표로 짓고 상자 중심을 뺀다)
        public static void MakeTruck(GameObject trailer, GameObject cab, Material glass)
        {
            if (!Active) return;
            Swap(trailer, Get("Cube.TruckTrailer", TrailerBuf, new Vector3(2.5f, 3f, 8f)), glass, DarkMat, ChromeMat, TailMat);
            Swap(cab, Get("Cube.TruckCab", CabBuf, new Vector3(2.4f, 2.4f, 2.4f)), glass, DarkMat, ChromeMat, TailMat);
        }

        static MeshBuf TrailerBuf()
        {
            var m = new MeshBuf();
            m.Sub(Tail).Sub(Paint);
            m.Push(new Vector3(0f, -1.9f, 1.6f)); // 짐칸 상자 중심 (0, 1.9, -1.6)
            // 화물칸 + 옆 보강살
            m.Box(new Vector3(0f, 2.25f, -1.6f), new Vector3(2.5f, 2.3f, 8f), 0.03f);
            for (int side = -1; side <= 1; side += 2)
            for (float z = -5.2f; z <= 2.01f; z += 0.8f)
                m.Box(new Vector3(side * 1.255f, 2.25f, z), new Vector3(0.035f, 2.2f, 0.07f));
            for (int k = -1; k <= 1; k += 2)
                m.Box(new Vector3(0f, 2.25f + k * 1.12f, -1.6f), new Vector3(2.56f, 0.07f, 8.04f), 0.01f);
            // 차대 · 뒤 범퍼 · 흙받이 · 받침 다리
            m.Sub(Dark).Box(new Vector3(0f, 0.95f, -1.6f), new Vector3(2.1f, 0.3f, 7.6f));
            m.Box(new Vector3(0f, 0.6f, -5.5f), new Vector3(2.3f, 0.14f, 0.12f), 0.02f);
            for (int side = -1; side <= 1; side += 2)
            {
                m.Sub(Dark).Box(new Vector3(side * 0.95f, 0.72f, -5.05f), new Vector3(0.6f, 0.55f, 0.03f));
                m.Sub(Chrome).Box(new Vector3(side * 0.8f, 0.62f, 1.3f), new Vector3(0.1f, 0.6f, 0.1f));
                m.Sub(Chrome).Box(new Vector3(side * 0.8f, 0.3f, 1.3f), new Vector3(0.22f, 0.04f, 0.22f));
                foreach (float z in new[] { -3.3f, -4.45f })
                {
                    Wheel(m, new Vector3(side * 0.98f, 0.5f, z), side > 0, 0.5f, 0.5f, Dark, Chrome);
                }
                m.Sub(Tail).Box(new Vector3(side * 1f, 1.02f, -5.61f), new Vector3(0.22f, 0.1f, 0.04f));
            }
            // 뒷문: 가운데 이음 + 잠금봉
            m.Sub(Dark).Box(new Vector3(0f, 2.25f, -5.605f), new Vector3(0.025f, 2.2f, 0.02f));
            foreach (float x in new[] { -0.9f, -0.32f, 0.32f, 0.9f })
                m.Sub(Chrome).Box(new Vector3(x, 2.25f, -5.62f), new Vector3(0.035f, 2.16f, 0.035f));
            m.Pop();
            return m;
        }

        static MeshBuf CabBuf()
        {
            var m = new MeshBuf();
            m.Sub(Tail).Sub(Paint);
            m.Push(new Vector3(0f, -1.3f, -3.6f)); // 운전석 상자 중심 (0, 1.3, 3.6)
            // 아래 몸통 + 위 유리 칸 (앞유리가 뒤로 눕는다)
            m.Box(new Vector3(0f, 1.05f, 3.62f), new Vector3(2.36f, 1f, 2.36f), 0.07f);
            Vector3 bfl = new Vector3(-1.16f, 1.55f, 4.78f), bfr = new Vector3(1.16f, 1.55f, 4.78f), bbl = new Vector3(-1.16f, 1.55f, 2.46f), bbr = new Vector3(1.16f, 1.55f, 2.46f);
            Vector3 tfl = new Vector3(-1.08f, 2.46f, 4.4f), tfr = new Vector3(1.08f, 2.46f, 4.4f), tbl = new Vector3(-1.08f, 2.46f, 2.46f), tbr = new Vector3(1.08f, 2.46f, 2.46f);
            Framed(m, bfl, bfr, tfr, tfl, 0.08f, Paint, Glass, new Vector3(0f, 0.4f, 1f));
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 bf = side > 0 ? bfr : bfl, bb = side > 0 ? bbr : bbl, tf = side > 0 ? tfr : tfl, tb = side > 0 ? tbr : tbl;
                Vector3 bm = new Vector3(side * 1.16f, 1.55f, 3.45f), tm = new Vector3(side * 1.08f, 2.46f, 3.3f);
                Framed(m, bf, bm, tm, tf, 0.07f, Paint, Glass, new Vector3(side, 0.1f, 0f));
                m.Sub(Paint).Face(bm, bb, tb, tm, new Vector3(side, 0.1f, 0f));
                // 미러 · 발판 · 전조등
                m.Sub(Dark).Box(new Vector3(side * 1.3f, 1.9f, 4.55f), new Vector3(0.08f, 0.42f, 0.14f), 0.015f);
                m.Sub(Dark).Box(new Vector3(side * 1.2f, 0.42f, 3.15f), new Vector3(0.22f, 0.08f, 0.9f), 0.015f);
                m.Sub(Chrome).Box(new Vector3(side * 0.9f, 0.78f, 4.805f), new Vector3(0.34f, 0.2f, 0.06f), 0.02f);
                Wheel(m, new Vector3(side * 0.98f, 0.5f, 3.7f), side > 0, 0.5f, 0.32f, Dark, Chrome);
            }
            m.Sub(Paint).Face(bbr, bbl, tbl, tbr, Vector3.back);
            m.Sub(Paint).Face(tfl, tfr, tbr, tbl, Vector3.up);
            // 범퍼 · 그릴 · 배기관
            m.Sub(Dark).Box(new Vector3(0f, 0.42f, 4.82f), new Vector3(2.4f, 0.32f, 0.2f), 0.04f);
            m.Sub(Dark).Box(new Vector3(0f, 1.08f, 4.81f), new Vector3(1.3f, 0.5f, 0.05f), 0.015f);
            for (int k = -2; k <= 2; k++) m.Sub(Chrome).Box(new Vector3(0f, 1.08f + k * 0.09f, 4.84f), new Vector3(1.24f, 0.02f, 0.012f));
            m.Sub(Chrome).Tube(new Vector3(-1.08f, 0.7f, 2.56f), new Vector3(-1.08f, 2.75f, 2.56f), 0.07f, 0.07f, 10);
            m.Pop();
            return m;
        }
    }
}
