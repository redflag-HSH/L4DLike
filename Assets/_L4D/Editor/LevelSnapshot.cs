using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.AI;

namespace L4D.EditorTools
{
    // 열린 씬을 위에서 내려다본 지도 PNG (CPU 로 그림 — 렌더 파이프라인 설정(GPU Resident Drawer 등)과 무관):
    //   NavMesh(높이별 색: 낮음 파랑 → 높음 노랑) + 10m 격자(50m 마다 진하게, 좌표 숫자) + 흐름 경로(빨강, 시작 초록/끝 파랑)
    //   + 스폰 구역(종류별 색 테두리 + 번호) + 세이프룸(흰 테두리) + 생존자 시작(하늘색 점) + 거점 둥지·인간형 캠프(원)
    // 레벨 디자인 검증용: invoke L4D.EditorTools.LevelSnapshot.Capture A:/.../map.png
    // (이전엔 위에서 카메라로 렌더했는데 GPU Resident Drawer 를 켠 뒤 지오메트리가 검게, NavMesh 오버레이가 분홍으로 나왔다)
    public static class LevelSnapshot
    {
        const int MaxWidth = 1600, MaxHeight = 2800;

        public static string Capture(string path)
        {
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            if (tri.vertices.Length == 0) return "no navmesh";
            var flow = Object.FindAnyObjectByType<FlowPath>();

            // 지붕 위 같은 도달 불가 섬은 빼고, 흐름 경로 높이 범위의 NavMesh 만 그린다
            float lo = -1000f, hi = 1000f;
            if (flow != null && flow.transform.childCount > 0)
            {
                lo = float.MaxValue;
                hi = float.MinValue;
                foreach (Transform p in flow.transform)
                {
                    lo = Mathf.Min(lo, p.position.y);
                    hi = Mathf.Max(hi, p.position.y);
                }
                lo -= 1.5f;
                hi += 2.5f;
            }
            var kept = new List<int>();
            for (int i = 0; i < tri.indices.Length; i += 3)
            {
                bool inRange = true;
                for (int k = 0; k < 3; k++)
                {
                    float y = tri.vertices[tri.indices[i + k]].y;
                    if (y < lo || y > hi) inRange = false;
                }
                if (inRange) kept.AddRange(new[] { tri.indices[i], tri.indices[i + 1], tri.indices[i + 2] });
            }
            if (kept.Count == 0) return "no navmesh in flow range";
            var b = new Bounds(tri.vertices[kept[0]], Vector3.zero);
            foreach (int idx in kept) b.Encapsulate(tri.vertices[idx]);
            b.Expand(new Vector3(16f, 0f, 16f));

            float ppm = Mathf.Min(MaxWidth / b.size.x, MaxHeight / b.size.z); // 픽셀 / m
            int width = Mathf.CeilToInt(b.size.x * ppm), height = Mathf.CeilToInt(b.size.z * ppm);
            var img = new Canvas(width, height, new Color32(13, 13, 15, 255), b.min.x, b.min.z, ppm);

            // 격자 (10m, 50m 마다 진하게) — NavMesh 아래
            for (int x = Mathf.CeilToInt(b.min.x / 10f) * 10; x <= b.max.x; x += 10)
                img.LineWorld(new Vector2(x, b.min.z), new Vector2(x, b.max.z), x % 50 == 0 ? new Color32(70, 70, 78, 255) : new Color32(34, 34, 40, 255), 1);
            for (int z = Mathf.CeilToInt(b.min.z / 10f) * 10; z <= b.max.z; z += 10)
                img.LineWorld(new Vector2(b.min.x, z), new Vector2(b.max.x, z), z % 50 == 0 ? new Color32(70, 70, 78, 255) : new Color32(34, 34, 40, 255), 1);

            // NavMesh (높이별 색, 반투명)
            for (int i = 0; i < kept.Count; i += 3)
            {
                Vector3 a = tri.vertices[kept[i]], c1 = tri.vertices[kept[i + 1]], c2 = tri.vertices[kept[i + 2]];
                float t = Mathf.InverseLerp(b.min.y, b.max.y, (a.y + c1.y + c2.y) / 3f);
                Color col = Color.Lerp(new Color(0.2f, 0.5f, 1f), new Color(1f, 0.9f, 0.2f), t);
                img.FillTriangle(a, c1, c2, col, 0.45f);
            }

            // 좌표 숫자 (50m 격자선 위)
            for (int x = Mathf.CeilToInt(b.min.x / 50f) * 50; x <= b.max.x; x += 50)
                img.TextWorld(x.ToString(), new Vector2(x + 1f, b.max.z - 3f), new Color32(170, 170, 180, 255), 2);
            for (int z = Mathf.CeilToInt(b.min.z / 50f) * 50; z <= b.max.z; z += 50)
                img.TextWorld(z.ToString(), new Vector2(b.min.x + 1f, z + 1f), new Color32(170, 170, 180, 255), 2);

            // 세이프룸·스폰 막는 영역 (흰 테두리)
            foreach (SurvivorZone sz in Object.FindObjectsByType<SurvivorZone>(FindObjectsInactive.Include))
            {
                if (!sz.IsSpawnBlocker || !sz.TryGetComponent(out BoxCollider box)) continue;
                img.Box(sz.transform, box.center, box.size, new Color32(235, 235, 235, 255), 2);
            }

            // 흐름 경로
            if (flow != null)
            {
                int n = flow.transform.childCount;
                for (int i = 0; i < n - 1; i++)
                    img.LineWorld(XZ(flow.transform.GetChild(i).position), XZ(flow.transform.GetChild(i + 1).position), new Color32(255, 40, 25, 255), 3);
                if (n > 0)
                {
                    img.DiscWorld(XZ(flow.transform.GetChild(0).position), 2f, new Color32(50, 255, 80, 255));
                    img.DiscWorld(XZ(flow.transform.GetChild(n - 1).position), 2f, new Color32(80, 150, 255, 255));
                }
            }

            // 거점 둥지 · 인간형 캠프 (원)
            foreach (ZombieNest nest in Object.FindObjectsByType<ZombieNest>(FindObjectsInactive.Include))
                img.CircleWorld(XZ(nest.transform.position), nest.radius, new Color32(200, 255, 120, 255), 2);
            foreach (HumanCamp camp in Object.FindObjectsByType<HumanCamp>(FindObjectsInactive.Include))
                img.CircleWorld(XZ(camp.transform.position), camp.radius, new Color32(255, 120, 200, 255), 2);
            // 정찰대 경로 (NavMesh 길, 기즈모와 같은 색 + 출발 지점)
            foreach (Patrol patrol in Object.FindObjectsByType<Patrol>(FindObjectsInactive.Include))
            {
                var route = patrol.PreviewPath();
                Color32 col = patrol.GizmoColor;
                for (int i = 0; i + 1 < route.Count; i++) img.LineWorld(XZ(route[i]), XZ(route[i + 1]), col, 2);
                if (patrol.route != null && patrol.route.Length > 0) img.DiscWorld(XZ(patrol.route[0]), 1.6f, col);
            }

            // 스폰 구역 (종류별 색 테두리 + 번호)
            SpawnZone[] zones = Object.FindObjectsByType<SpawnZone>(FindObjectsInactive.Include);
            System.Array.Sort(zones, (x, y) => string.CompareOrdinal(x.name, y.name));
            for (int i = 0; i < zones.Length; i++)
            {
                SpawnZone z = zones[i];
                Color32 col = z.GizmoColor;
                img.Box(z.transform, Vector3.zero, z.size, col, 3);
                img.TextWorld(SpawnZone.Number(z.name), XZ(z.transform.position) + new Vector2(-1.5f, 1.5f), col, 3);
            }

            // 생존자 시작 (하늘색 점)
            TeamSpawn ts = Object.FindAnyObjectByType<TeamSpawn>();
            if (ts != null)
                foreach (Transform t in ts.transform) img.DiscWorld(XZ(t.position), 0.8f, new Color32(90, 220, 255, 255));

            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, img.Encode());
            return $"saved {path} ({width}x{height}, x {b.min.x:F0}~{b.max.x:F0} z {b.min.z:F0}~{b.max.z:F0}, {ppm:F1}px/m, zones {zones.Length})";
        }

        static Vector2 XZ(Vector3 p) => new Vector2(p.x, p.z);

        // 아주 단순한 래스터 캔버스 (월드 x,z → 픽셀, 위가 +z)
        sealed class Canvas
        {
            readonly int _w, _h;
            readonly Color32[] _px;
            readonly float _x0, _z0, _ppm;

            public Canvas(int w, int h, Color32 bg, float x0, float z0, float ppm)
            {
                _w = w; _h = h; _x0 = x0; _z0 = z0; _ppm = ppm;
                _px = new Color32[w * h];
                for (int i = 0; i < _px.Length; i++) _px[i] = bg;
            }

            Vector2 P(Vector2 world) => new Vector2((world.x - _x0) * _ppm, (world.y - _z0) * _ppm);

            void Set(int x, int y, Color32 c, float a = 1f)
            {
                if (x < 0 || y < 0 || x >= _w || y >= _h) return;
                int i = y * _w + x;
                _px[i] = a >= 1f ? c : Color32.Lerp(_px[i], c, a);
            }

            public void FillTriangle(Vector3 a, Vector3 b, Vector3 c, Color col, float alpha)
            {
                Vector2 pa = P(new Vector2(a.x, a.z)), pb = P(new Vector2(b.x, b.z)), pc = P(new Vector2(c.x, c.z));
                int minX = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.x, Mathf.Min(pb.x, pc.x))));
                int maxX = Mathf.Min(_w - 1, Mathf.CeilToInt(Mathf.Max(pa.x, Mathf.Max(pb.x, pc.x))));
                int minY = Mathf.Max(0, Mathf.FloorToInt(Mathf.Min(pa.y, Mathf.Min(pb.y, pc.y))));
                int maxY = Mathf.Min(_h - 1, Mathf.CeilToInt(Mathf.Max(pa.y, Mathf.Max(pb.y, pc.y))));
                float area = Edge(pa, pb, pc);
                if (Mathf.Abs(area) < 1e-6f) return;
                Color32 c32 = col;
                for (int y = minY; y <= maxY; y++)
                    for (int x = minX; x <= maxX; x++)
                    {
                        var p = new Vector2(x + 0.5f, y + 0.5f);
                        float w0 = Edge(pb, pc, p), w1 = Edge(pc, pa, p), w2 = Edge(pa, pb, p);
                        bool inside = area > 0f ? (w0 >= 0f && w1 >= 0f && w2 >= 0f) : (w0 <= 0f && w1 <= 0f && w2 <= 0f);
                        if (inside) Set(x, y, c32, alpha);
                    }
            }

            static float Edge(Vector2 a, Vector2 b, Vector2 c) => (b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x);

            public void LineWorld(Vector2 a, Vector2 b, Color32 c, int thick) => Line(P(a), P(b), c, thick);

            void Line(Vector2 a, Vector2 b, Color32 c, int thick)
            {
                float len = Vector2.Distance(a, b);
                int steps = Mathf.Max(1, Mathf.CeilToInt(len));
                int r = thick / 2;
                for (int s = 0; s <= steps; s++)
                {
                    Vector2 p = Vector2.Lerp(a, b, s / (float)steps);
                    for (int dy = -r; dy <= r; dy++)
                        for (int dx = -r; dx <= r; dx++) Set(Mathf.RoundToInt(p.x) + dx, Mathf.RoundToInt(p.y) + dy, c);
                }
            }

            public void Box(Transform t, Vector3 localCenter, Vector3 size, Color32 c, int thick)
            {
                Vector3 h = size * 0.5f;
                Vector3[] corners =
                {
                    t.TransformPoint(localCenter + new Vector3(-h.x, 0f, -h.z)), t.TransformPoint(localCenter + new Vector3(h.x, 0f, -h.z)),
                    t.TransformPoint(localCenter + new Vector3(h.x, 0f, h.z)), t.TransformPoint(localCenter + new Vector3(-h.x, 0f, h.z)),
                };
                for (int i = 0; i < 4; i++) LineWorld(XZ(corners[i]), XZ(corners[(i + 1) % 4]), c, thick);
            }

            public void DiscWorld(Vector2 center, float radius, Color32 c)
            {
                Vector2 p = P(center);
                int r = Mathf.Max(2, Mathf.RoundToInt(radius * _ppm));
                for (int dy = -r; dy <= r; dy++)
                    for (int dx = -r; dx <= r; dx++)
                        if (dx * dx + dy * dy <= r * r) Set(Mathf.RoundToInt(p.x) + dx, Mathf.RoundToInt(p.y) + dy, c);
            }

            public void CircleWorld(Vector2 center, float radius, Color32 c, int thick)
            {
                const int seg = 48;
                for (int i = 0; i < seg; i++)
                {
                    float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
                    LineWorld(center + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius, center + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius, c, thick);
                }
            }

            // 3x5 숫자 글꼴 (0-9, '-')
            static readonly string[] Glyph =
            {
                "111101101101111", "010110010010111", "111001111100111", "111001111001111", "101101111001001",
                "111100111001111", "111100111101111", "111001010010010", "111101111101111", "111101111001111",
            };

            public void TextWorld(string s, Vector2 world, Color32 c, int scale)
            {
                Vector2 p = P(world);
                int x = Mathf.RoundToInt(p.x), y = Mathf.RoundToInt(p.y);
                foreach (char ch in s)
                {
                    string g = ch == '-' ? "000000111000000" : ch >= '0' && ch <= '9' ? Glyph[ch - '0'] : null;
                    if (g != null)
                        for (int row = 0; row < 5; row++)
                            for (int col = 0; col < 3; col++)
                                if (g[row * 3 + col] == '1')
                                    for (int sy = 0; sy < scale; sy++)
                                        for (int sx = 0; sx < scale; sx++)
                                            Set(x + col * scale + sx, y + (4 - row) * scale + sy, c); // 위가 +z (텍스처 y 위쪽)
                    x += 4 * scale;
                }
            }

            public byte[] Encode()
            {
                var tex = new Texture2D(_w, _h, TextureFormat.RGB24, false);
                tex.SetPixels32(_px);
                tex.Apply();
                byte[] png = tex.EncodeToPNG();
                Object.DestroyImmediate(tex);
                return png;
            }
        }
    }
}
