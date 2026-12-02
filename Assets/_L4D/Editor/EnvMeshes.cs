using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    public enum Shade { Smooth, Flat, Facet } // 매끈(정점 공유) · 각짐(면마다 따로) · 둘레만 각짐(길이 방향은 매끈)

    // 절차 메시 조립기: 정점(위치 + 선택 법선) + 서브메시별 삼각형. 감는 방향은 "바깥" 힌트로 맞춘다(뒤집힌 면 방지)
    public class MeshBuf
    {
        readonly List<Vector3> _p = new List<Vector3>();
        readonly List<Vector3> _n = new List<Vector3>(); // zero = RecalculateNormals 값
        readonly List<List<int>> _t = new List<List<int>> { new List<int>() };
        readonly Stack<Matrix4x4> _stack = new Stack<Matrix4x4>();
        Matrix4x4 _m = Matrix4x4.identity;
        int _sub;

        public int Triangles { get { int n = 0; foreach (List<int> t in _t) n += t.Count / 3; return n; } }

        public MeshBuf Sub(int i)
        {
            while (_t.Count <= i) _t.Add(new List<int>());
            _sub = i;
            return this;
        }

        public void Push(Matrix4x4 m) { _stack.Push(_m); _m = _m * m; }
        public void Push(Vector3 pos) => Push(Matrix4x4.Translate(pos));
        public void Push(Vector3 pos, Quaternion rot) => Push(Matrix4x4.TRS(pos, rot, Vector3.one));
        public void Push(Vector3 pos, Quaternion rot, Vector3 scale) => Push(Matrix4x4.TRS(pos, rot, scale));
        public void Pop() => _m = _stack.Pop();
        Vector3 W(Vector3 local) => _m.MultiplyPoint3x4(local);

        public int V(Vector3 p) { _p.Add(W(p)); _n.Add(Vector3.zero); return _p.Count - 1; }
        public int V(Vector3 p, Vector3 n) { _p.Add(W(p)); _n.Add(_m.MultiplyVector(n).normalized); return _p.Count - 1; }

        // (a,b,c) 의 앞면이 worldOut 쪽을 보게
        public void TriOut(int a, int b, int c, Vector3 worldOut)
        {
            Vector3 n = Vector3.Cross(_p[b] - _p[a], _p[c] - _p[a]);
            if (n.sqrMagnitude < 1e-12f) return;
            if (Vector3.Dot(n, worldOut) < 0f) { int t = b; b = c; c = t; }
            List<int> tris = _t[_sub];
            tris.Add(a); tris.Add(b); tris.Add(c);
        }

        public void QuadOut(int a, int b, int c, int d, Vector3 worldOut) { TriOut(a, b, c, worldOut); TriOut(a, c, d, worldOut); }

        // 각진 면 (자기 정점). a→b→c→d = 둘레 순서
        public void Face(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 localOut) =>
            QuadOut(V(a), V(b), V(c), V(d), _m.MultiplyVector(localOut));
        public void Face3(Vector3 a, Vector3 b, Vector3 c, Vector3 localOut) => TriOut(V(a), V(b), V(c), _m.MultiplyVector(localOut));
        public void FaceN(Vector3 a, Vector3 na, Vector3 b, Vector3 nb, Vector3 c, Vector3 nc, Vector3 d, Vector3 nd, Vector3 localOut) =>
            QuadOut(V(a, na), V(b, nb), V(c, nc), V(d, nd), _m.MultiplyVector(localOut));
        public void Face3N(Vector3 a, Vector3 na, Vector3 b, Vector3 nb, Vector3 c, Vector3 nc, Vector3 localOut) =>
            TriOut(V(a, na), V(b, nb), V(c, nc), _m.MultiplyVector(localOut));

        // 고리들을 이어 붙인다 (모든 고리 같은 점 수). 고리 중심에서 멀어지는 쪽이 앞면
        public void Loft(IList<Vector3[]> rings, bool closed, Shade shade, bool capStart = false, bool capEnd = false)
        {
            int rc = rings.Count, n = rings[0].Length, segs = closed ? n : n - 1;
            var local = new Vector3[rc];
            for (int r = 0; r < rc; r++)
            {
                Vector3 s = Vector3.zero;
                foreach (Vector3 q in rings[r]) s += q;
                local[r] = s / n;
            }
            int[][] idx = null;
            if (shade != Shade.Flat)
            {
                idx = new int[rc][];
                for (int r = 0; r < rc; r++)
                {
                    if (shade == Shade.Facet)
                    {
                        idx[r] = new int[segs * 2];
                        for (int k = 0; k < segs; k++) { idx[r][k * 2] = V(rings[r][k]); idx[r][k * 2 + 1] = V(rings[r][(k + 1) % n]); }
                    }
                    else
                    {
                        idx[r] = new int[n];
                        for (int k = 0; k < n; k++) idx[r][k] = V(rings[r][k]);
                    }
                }
            }
            for (int r = 0; r < rc - 1; r++)
            {
                Vector3 inside = W((local[r] + local[r + 1]) * 0.5f);
                for (int k = 0; k < segs; k++)
                {
                    int k2 = (k + 1) % n, a, b, c, d;
                    if (shade == Shade.Flat) { a = V(rings[r][k]); b = V(rings[r][k2]); c = V(rings[r + 1][k2]); d = V(rings[r + 1][k]); }
                    else if (shade == Shade.Facet) { a = idx[r][k * 2]; b = idx[r][k * 2 + 1]; c = idx[r + 1][k * 2 + 1]; d = idx[r + 1][k * 2]; }
                    else { a = idx[r][k]; b = idx[r][k2]; c = idx[r + 1][k2]; d = idx[r + 1][k]; }
                    QuadOut(a, b, c, d, (_p[a] + _p[b] + _p[c] + _p[d]) * 0.25f - inside);
                }
            }
            if (capStart) Cap(rings[0], rc > 1 ? local[0] - local[1] : Vector3.down);
            if (capEnd) Cap(rings[rc - 1], rc > 1 ? local[rc - 1] - local[rc - 2] : Vector3.up);
        }

        // 고리를 부채꼴로 막는다 (각진 면)
        public void Cap(Vector3[] ring, Vector3 localOut)
        {
            Vector3 c = Vector3.zero;
            foreach (Vector3 q in ring) c += q;
            c /= ring.Length;
            for (int k = 0; k < ring.Length; k++) Face3(c, ring[k], ring[(k + 1) % ring.Length], localOut);
        }

        // 회전체: 프로파일 (반지름, 축 높이, 꺾임). 축 = rot * up
        public void Lathe(Vector3 origin, Quaternion rot, (float r, float y, bool hard)[] prof, int sides, Shade shade = Shade.Smooth, float rx = 1f, float rz = 1f)
        {
            var rings = new List<Vector3[]>();
            foreach ((float r, float y, bool hard) q in prof)
            {
                var ring = new Vector3[sides];
                for (int k = 0; k < sides; k++)
                {
                    float a = k * Mathf.PI * 2f / sides;
                    ring[k] = origin + rot * new Vector3(Mathf.Cos(a) * q.r * rx, q.y, Mathf.Sin(a) * q.r * rz);
                }
                rings.Add(ring);
                if (q.hard) rings.Add((Vector3[])ring.Clone());
            }
            Loft(rings, true, shade);
        }

        // 모서리를 깎은 상자 (b = 0 이면 그냥 상자). 깎은 면의 법선은 이웃한 두 면 것을 그대로 써서 둥근 모서리처럼 보인다
        public void Box(Vector3 c, Vector3 size, float b = 0f)
        {
            Vector3 h = size * 0.5f;
            b = Mathf.Min(b, Mathf.Min(h.x, Mathf.Min(h.y, h.z)) * 0.49f);
            Vector3[] ax = { Vector3.right, Vector3.up, Vector3.forward };
            float[] he = { h.x, h.y, h.z };
            // 정점은 면마다 네 개(면 법선)뿐 — 깎은 모서리·꼭짓점 면은 이 정점들을 같이 쓴다 (정점 24개 · 삼각형 44개)
            var idx = new int[3, 2, 2, 2]; // [면 축, 면 부호, u 부호, v 부호]
            for (int a = 0; a < 3; a++)
            for (int s = 0; s < 2; s++)
            {
                int u = (a + 1) % 3, v = (a + 2) % 3;
                Vector3 n = ax[a] * (s * 2 - 1), o = c + n * he[a];
                for (int su = 0; su < 2; su++)
                for (int sv = 0; sv < 2; sv++)
                    idx[a, s, su, sv] = V(o + ax[u] * ((su * 2 - 1) * (he[u] - b)) + ax[v] * ((sv * 2 - 1) * (he[v] - b)), n);
                QuadOut(idx[a, s, 0, 0], idx[a, s, 1, 0], idx[a, s, 1, 1], idx[a, s, 0, 1], _m.MultiplyVector(n));
            }
            if (b <= 0f) return;
            for (int a = 0; a < 3; a++)
            {
                int a2 = (a + 1) % 3;
                for (int s1 = 0; s1 < 2; s1++)
                for (int s2 = 0; s2 < 2; s2++)
                    QuadOut(idx[a, s1, s2, 0], idx[a, s1, s2, 1], idx[a2, s2, 1, s1], idx[a2, s2, 0, s1], _m.MultiplyVector(ax[a] * (s1 * 2 - 1) + ax[a2] * (s2 * 2 - 1)));
            }
            for (int sx = 0; sx < 2; sx++)
            for (int sy = 0; sy < 2; sy++)
            for (int sz = 0; sz < 2; sz++)
                TriOut(idx[0, sx, sy, sz], idx[1, sy, sz, sx], idx[2, sz, sx, sy], _m.MultiplyVector(new Vector3(sx * 2 - 1, sy * 2 - 1, sz * 2 - 1)));
        }

        // 기울인 상자 (판자·가새)
        public void Box(Vector3 c, Vector3 size, Quaternion rot, float b = 0f)
        {
            Push(c, rot);
            Box(Vector3.zero, size, b);
            Pop();
        }

        // 두 점을 잇는 원기둥/원뿔대
        public void Tube(Vector3 a, Vector3 b, float ra, float rb, int sides, Shade shade = Shade.Smooth, bool caps = true)
        {
            Vector3 d = b - a;
            Quaternion rot = Quaternion.FromToRotation(Vector3.up, d.normalized);
            float len = d.magnitude;
            var prof = new List<(float, float, bool)>();
            if (caps) prof.Add((0f, 0f, false));
            prof.Add((ra, 0f, caps));
            prof.Add((rb, len, caps));
            if (caps) prof.Add((0f, len, false));
            Lathe(a, rot, prof.ToArray(), sides, shade);
        }

        static readonly Dictionary<int, (Vector3[] v, int[] t)> IcoCache = new Dictionary<int, (Vector3[], int[])>();

        static (Vector3[] v, int[] t) Ico(int subdiv)
        {
            if (IcoCache.TryGetValue(subdiv, out (Vector3[] v, int[] t) cached)) return cached;
            float g = (1f + Mathf.Sqrt(5f)) * 0.5f;
            var v = new List<Vector3>
            {
                new Vector3(-1, g, 0), new Vector3(1, g, 0), new Vector3(-1, -g, 0), new Vector3(1, -g, 0), new Vector3(0, -1, g), new Vector3(0, 1, g),
                new Vector3(0, -1, -g), new Vector3(0, 1, -g), new Vector3(g, 0, -1), new Vector3(g, 0, 1), new Vector3(-g, 0, -1), new Vector3(-g, 0, 1),
            };
            for (int i = 0; i < v.Count; i++) v[i] = v[i].normalized;
            var t = new List<int> { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            for (int s = 0; s < subdiv; s++)
            {
                var mid = new Dictionary<long, int>();
                var next = new List<int>();
                int Mid(int a, int b)
                {
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    if (mid.TryGetValue(key, out int m)) return m;
                    v.Add(((v[a] + v[b]) * 0.5f).normalized);
                    mid[key] = v.Count - 1;
                    return v.Count - 1;
                }
                for (int i = 0; i < t.Count; i += 3)
                {
                    int a = t[i], b = t[i + 1], c = t[i + 2], ab = Mid(a, b), bc = Mid(b, c), ca = Mid(c, a);
                    next.AddRange(new[] { a, ab, ca, b, bc, ab, c, ca, bc, ab, bc, ca });
                }
                t = next;
            }
            var result = (v.ToArray(), t.ToArray());
            IcoCache[subdiv] = result;
            return result;
        }

        public static float Noise3(Vector3 p, float seed) =>
            (Mathf.PerlinNoise(p.x + seed * 1.31f + 7.1f, p.y + seed * 0.71f + 3.3f) + Mathf.PerlinNoise(p.y + seed * 2.17f + 1.7f, p.z + seed * 1.13f + 9.2f)
                + Mathf.PerlinNoise(p.z + seed * 0.37f + 5.9f, p.x + seed * 1.93f + 2.6f)) / 3f;

        // 울퉁불퉁한 덩어리 (정이십면체 구를 잡음으로 밀어냄). floor > -99 이면 그 높이(로컬) 아래를 눌러 편다
        public void Blob(Vector3 center, Vector3 radii, int subdiv, float noise, float seed, bool smooth, float freq = 1.6f, float floor = -100f)
        {
            (Vector3[] v, int[] t) = Ico(subdiv);
            var pts = new Vector3[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                float k = 1f + noise * (Noise3(v[i] * freq, seed) * 2f - 1f) * 1.8f;
                pts[i] = center + Vector3.Scale(v[i] * k, radii);
                if (pts[i].y < floor) pts[i].y = floor;
            }
            Vector3 wc = W(center);
            int[] idx = null;
            if (smooth)
            {
                idx = new int[pts.Length];
                for (int i = 0; i < pts.Length; i++) idx[i] = V(pts[i]);
            }
            for (int i = 0; i < t.Length; i += 3)
            {
                int a = smooth ? idx[t[i]] : V(pts[t[i]]), b = smooth ? idx[t[i + 1]] : V(pts[t[i + 1]]), c = smooth ? idx[t[i + 2]] : V(pts[t[i + 2]]);
                TriOut(a, b, c, (_p[a] + _p[b] + _p[c]) / 3f - wc);
            }
        }

        // 메시에 쓴다. size 를 주면 그 크기의 단위 상자 공간으로 정규화(스케일된 프리미티브 자리에 그대로 끼움) — 법선은 스케일 뒤에도 맞게 보정.
        // UV = 실제 크기 기준 상자 투영(1m = 1) — 나중에 타일 텍스처를 입혀도 늘어나지 않는다
        public void ToMesh(Mesh mesh, Vector3 size)
        {
            mesh.Clear();
            mesh.indexFormat = _p.Count > 65000 ? UnityEngine.Rendering.IndexFormat.UInt32 : UnityEngine.Rendering.IndexFormat.UInt16;
            mesh.SetVertices(_p);
            mesh.subMeshCount = _t.Count;
            for (int i = 0; i < _t.Count; i++) mesh.SetTriangles(_t[i], i);
            mesh.RecalculateNormals();
            Vector3[] n = mesh.normals;
            var p = new Vector3[_p.Count];
            var uv = new Vector2[_p.Count];
            bool norm = size != Vector3.zero;
            for (int i = 0; i < p.Length; i++)
            {
                if (_n[i] != Vector3.zero) n[i] = _n[i];
                Vector3 q = _p[i], a = new Vector3(Mathf.Abs(n[i].x), Mathf.Abs(n[i].y), Mathf.Abs(n[i].z));
                uv[i] = a.y >= a.x && a.y >= a.z ? new Vector2(q.x, q.z) : a.x >= a.z ? new Vector2(q.z, q.y) : new Vector2(q.x, q.y);
                if (norm)
                {
                    q = new Vector3(q.x / size.x, q.y / size.y, q.z / size.z);
                    n[i] = Vector3.Scale(n[i], size).normalized;
                }
                p[i] = q;
            }
            mesh.SetVertices(p);
            mesh.SetNormals(n);
            mesh.SetUVs(0, uv);
            mesh.RecalculateBounds();
        }
    }

    // 레벨 지형지물의 절차 메시: 상자·원기둥 프리미티브를 모양 있는 메시로 바꿔 끼운다.
    // 콜라이더·트랜스폼은 그대로(보이는 메시만 교체) → NavMesh·파쿠르·사격 판정 불변.
    // 메시 이름은 원래 프리미티브 이름으로 시작한다("Cube.Crate.…") — 이름으로 프리미티브 종류를 보는 코드(로비 콜라이더)가 그대로 동작
    public static partial class EnvMeshes
    {
        public static bool Active; // 씬 빌드 중에만 (무기·좀비 프리팹 공장은 건드리지 않는다)
        const string Dir = Generated + "/Meshes";
        const string AssetPath = Dir + "/EnvMeshes.asset";
        static readonly Dictionary<string, Mesh> Cache = new Dictionary<string, Mesh>();
        static readonly HashSet<string> Fresh = new HashSet<string>();
        static bool _loaded;

        static bool _off; // 비교용: 켜면 다음 씬 빌드부터 옛 프리미티브 그대로 (도메인 리로드 때 풀림)

        public static void Begin()
        {
            if (_off) { Active = false; return; }
            Load();
            Fresh.Clear();
            Active = true;
        }

        // 전후 비교(성능·화면)용: invoke L4D.EditorTools.EnvMeshes.EnableNow 0|1 → 씬을 다시 빌드
        public static string EnableNow(string arg)
        {
            _off = arg != null && arg.Trim() == "0";
            return _off ? "절차 메시 끔 — 다음 씬 빌드는 프리미티브 (다시 켜려면 EnableNow 1 또는 스크립트 리로드)" : "절차 메시 켬";
        }

        public static void End() => Active = false;

        // 어떤 씬·프리팹도 쓰지 않는 메시를 에셋에서 지운다 (규칙·크기를 바꾼 뒤 남은 옛 메시). invoke L4D.EditorTools.EnvMeshes.PruneNow
        public static string PruneNow(string arg)
        {
            Load();
            string key = ", guid: " + AssetDatabase.AssetPathToGUID(AssetPath);
            var used = new HashSet<long>();
            foreach (string g in AssetDatabase.FindAssets("t:Scene t:Prefab", new[] { "Assets/_L4D" }))
            {
                string text = System.IO.File.ReadAllText(AssetDatabase.GUIDToAssetPath(g));
                for (int at = text.IndexOf(key, StringComparison.Ordinal); at >= 0; at = text.IndexOf(key, at + key.Length, StringComparison.Ordinal))
                {
                    int start = text.LastIndexOf("fileID: ", at, StringComparison.Ordinal);
                    if (start >= 0 && long.TryParse(text.Substring(start + 8, at - start - 8), out long id)) used.Add(id);
                }
            }
            if (used.Count == 0) return "쓰는 메시를 하나도 못 찾음 — 지우지 않음 (씬이 텍스트 직렬화인지 확인)";
            int removed = 0;
            foreach (Mesh m in new List<Mesh>(Cache.Values))
            {
                if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out string _, out long id) || used.Contains(id)) continue;
                Cache.Remove(m.name);
                AssetDatabase.RemoveObjectFromAsset(m);
                UnityEngine.Object.DestroyImmediate(m, true);
                removed++;
            }
            AssetDatabase.SaveAssets();
            return $"removed {removed}, kept {Cache.Count}";
        }

        static void Load()
        {
            EnsureFolder(Dir);
            if (AssetDatabase.LoadMainAssetAtPath(AssetPath) == null) AssetDatabase.CreateAsset(new Mesh { name = "EnvMeshes" }, AssetPath);
            Cache.Clear();
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(AssetPath))
                if (o is Mesh m && m.name != "EnvMeshes") Cache[m.name] = m;
            _loaded = true;
        }

        // 이름으로 찾고, 이번 빌드에서 처음이면 (다시) 만든다 — 같은 입력이면 같은 메시라 에셋이 바뀌지 않는다
        static Mesh Get(string name, Func<MeshBuf> build, Vector3 normalize = default)
        {
            if (!_loaded) Load();
            Cache.TryGetValue(name, out Mesh mesh);
            if (mesh == null && Cache.ContainsKey(name)) { Load(); Cache.TryGetValue(name, out mesh); } // 씬을 새로 열며 언로드된 경우
            if (mesh != null && Fresh.Contains(name)) return mesh;
            MeshBuf buf = build();
            if (mesh == null)
            {
                mesh = new Mesh { name = name };
                buf.ToMesh(mesh, normalize);
                AssetDatabase.AddObjectToAsset(mesh, AssetPath);
                Cache[name] = mesh;
            }
            else
            {
                buf.ToMesh(mesh, normalize);
                EditorUtility.SetDirty(mesh);
            }
            Fresh.Add(name);
            return mesh;
        }

        // 원래 프리미티브 이름 ("Cube.Crate.100x100x100" → "Cube")
        public static string PrimitiveName(Mesh mesh)
        {
            if (mesh == null) return "";
            int dot = mesh.name.IndexOf('.');
            return dot < 0 ? mesh.name : mesh.name.Substring(0, dot);
        }

        static string Key(Vector3 s) => $"{Mathf.RoundToInt(s.x * 100f)}x{Mathf.RoundToInt(s.y * 100f)}x{Mathf.RoundToInt(s.z * 100f)}";
        static Vector3 Quant(Vector3 s) => new Vector3(Mathf.Max(0.01f, Mathf.Round(s.x * 100f) / 100f), Mathf.Max(0.01f, Mathf.Round(s.y * 100f) / 100f), Mathf.Max(0.01f, Mathf.Round(s.z * 100f) / 100f));

        // 위치로 정하는 변형 번호 (레벨 난수 순서를 건드리지 않는다)
        public static int Pick(Vector3 worldPos, int count, float salt = 0f)
        {
            float h = Mathf.Sin(worldPos.x * 12.9898f + worldPos.z * 78.233f + salt * 37.719f) * 43758.5453f;
            h -= Mathf.Floor(h);
            return Mathf.Min(count - 1, (int)(h * count));
        }

        static void Swap(GameObject go, Mesh mesh, params Material[] more)
        {
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            if (more == null || more.Length == 0) return;
            var r = go.GetComponent<Renderer>();
            var mats = new Material[more.Length + 1];
            mats[0] = r.sharedMaterial;
            Array.Copy(more, 0, mats, 1, more.Length);
            r.sharedMaterials = mats;
        }

        static Material _frame, _dark, _chrome, _tail;
        static Material FrameMat => _frame != null ? _frame : _frame = Mat("Env_WindowFrame", new Color(0.3f, 0.3f, 0.31f), 0.3f);
        static Material DarkMat => _dark != null ? _dark : _dark = Mat("Env_Rubber", new Color(0.07f, 0.07f, 0.075f), 0.25f);
        static Material ChromeMat => _chrome != null ? _chrome : _chrome = Mat("Env_Chrome", new Color(0.62f, 0.63f, 0.65f), 0.7f, 0.8f);
        static Material TailMat => _tail != null ? _tail : _tail = Mat("Env_TailLight", new Color(0.45f, 0.05f, 0.04f), 0.6f);

        // ------------------------------------------------------------------ 이름·머티리얼 규칙 (Box/Part 가 부른다)

        public static void Style(GameObject go, PrimitiveType type, string name, Material mat)
        {
            if (!Active || mat == null || go == null || mat.shader == null || !(mat.shader.name.EndsWith("/Lit") || mat.shader.name == EnvTextures.ShaderName)) return;
            Transform t = go.transform;
            if (t.parent != null && (t.parent.lossyScale - Vector3.one).sqrMagnitude > 1e-5f) return; // 스케일된 부모 밑(비스듬한 박공 등)은 그대로
            Vector3 s = Quant(new Vector3(Mathf.Abs(t.localScale.x), Mathf.Abs(t.localScale.y), Mathf.Abs(t.localScale.z)));
            string key = Key(s), mn = mat.name;
            float lo = Mathf.Min(s.x, Mathf.Min(s.y, s.z)), hi = Mathf.Max(s.x, Mathf.Max(s.y, s.z)), thin = Mathf.Min(s.x, s.z), wide = Mathf.Max(s.x, s.z);

            if (type == PrimitiveType.Cube)
            {
                if (name == "Window") Swap(go, Get("Cube.Window." + key, () => WindowBuf(s), s), FrameMat);
                else if (name == "DoorUnit") Swap(go, Get("Cube.Door." + key, () => DoorBuf(s), s), FrameMat);
                else if (mn.StartsWith("C_Container") && lo >= 1.5f && s.y <= 3.6f && Mathf.Min(s.x, s.z) <= 3.6f) Swap(go, Get("Cube.Container." + key, () => ContainerBuf(s), s)); // 컨테이너 색 창고 건물은 제외
                else if ((name.StartsWith("Crate") || mn == "C_Crate" || mn == "Crate") && hi <= 3.2f && lo >= 0.3f) Swap(go, Get("Cube.Crate." + key, () => CrateBuf(s), s));
                else if (name.StartsWith("Sandbag") && s.y >= 0.5f && wide >= 1f) Swap(go, Get("Cube.Sandbags." + key, () => SandbagsBuf(s), s));
                else if (name == "BarrierStripe") Swap(go, Get("Cube.JerseyStripe." + key, () => JerseyStripeBuf(s), s));
                else if (name.StartsWith("Barrier") && s.y >= 0.8f && s.y <= 1.1f && thin <= 0.7f && wide >= 1.5f) Swap(go, Get("Cube.Jersey." + key, () => JerseyBuf(s), s));
                else if (name.StartsWith("Shelf") && s.y >= 1.2f) Swap(go, Get("Cube.Shelf." + key, () => ShelfBuf(s), s));
                else if (name.StartsWith("Pallet") && hi <= 4f && s.y >= 0.12f) Swap(go, Get("Cube.Pallets." + key, () => PalletsBuf(s), s));
                else if ((name.EndsWith("Table") || name.StartsWith("Table") || name.StartsWith("Desk")) && s.y >= 0.6f && s.y <= 1.2f && thin >= 0.5f)
                    Swap(go, Get("Cube.Table." + key, () => TableBuf(s), s));
                else if (name.StartsWith("Dumpster") && lo >= 0.8f) Swap(go, Get("Cube.Dumpster." + key, () => DumpsterBuf(s), s));
                else if (name.StartsWith("Bench") && s.y <= 0.7f && s.y >= 0.3f && wide >= 1f) Swap(go, Get("Cube.Bench." + key, () => BenchBuf(s), s));
                else if (name.StartsWith("Pillar") && s.y >= 2.5f && wide <= 1.6f) Swap(go, Get("Cube.Pillar." + key, () => PillarBuf(s), s));
                else if ((name.Contains("Rubble") || name.StartsWith("Debris")) && lo >= 0.4f) Swap(go, Get("Cube.Rubble." + key, () => RubbleBuf(s), s));
                else if (name == "TailBoom" && s.z >= 3f) Swap(go, Get("Cube.TailBoom." + key, () => TailBoomBuf(s), s));
                else if (name == "TailFin" && s.y >= 1f) Swap(go, Get("Cube.TailFin." + key, () => TailFinBuf(s), s));
                else if (name == "Skid" && s.z >= 3f) Swap(go, Get("Cube.Skid." + key, () => SkidBuf(s), s));
                else if (lo >= 0.1f && hi <= 3.2f)
                {
                    float b = Mathf.Clamp(lo * 0.08f, 0.008f, 0.025f);
                    Swap(go, Get("Cube.Bev." + key, () => { var m = new MeshBuf(); m.Box(Vector3.zero, s, b); return m; }, s));
                }
            }
            else if (type == PrimitiveType.Cylinder)
            {
                // Unity 원기둥: 지름 1 · 높이 2
                var real = new Vector3(s.x, s.y * 2f, s.z);
                if (mn == "C_Barrel" && real.y >= 0.6f && real.y <= 1.4f) Swap(go, Drum(real));
                else if (thin >= 0.08f && real.y >= 0.05f && hi <= 4f) Swap(go, Get("Cylinder.Bev." + Key(real), () => BevelCylBuf(real), new Vector3(s.x, s.y, s.z)));
            }
        }

        // ------------------------------------------------------------------ 일반 모양

        // 모서리를 깎은 원기둥 (Unity 원기둥 자리: 지름 1 · 높이 2 → 정규화 크기 = localScale)
        static MeshBuf BevelCylBuf(Vector3 real)
        {
            var m = new MeshBuf();
            float r = Mathf.Min(real.x, real.z) * 0.5f, h = real.y * 0.5f, b = Mathf.Clamp(Mathf.Min(r, h) * 0.14f, 0.004f, 0.03f);
            float k = (r - b) / r;
            m.Lathe(Vector3.zero, Quaternion.identity, new[] { (0f, -h, false), (k, -h, true), (1f, -h + b, false), (1f, h - b, false), (k, h, true), (0f, h, false) }, 18,
                Shade.Smooth, real.x * 0.5f, real.z * 0.5f);
            return m;
        }

        // 드럼통: 테두리 턱 + 굴림 띠 두 줄
        public static Mesh Drum(Vector3 real) => Get("Cylinder.Drum." + Key(real), () =>
        {
            var m = new MeshBuf();
            float r = Mathf.Min(real.x, real.z) * 0.5f, h = real.y * 0.5f, i = r * 0.965f;
            m.Lathe(Vector3.zero, Quaternion.identity, new[]
            {
                (0f, -h + 0.012f, false), (r * 0.92f, -h + 0.012f, true), (r * 0.92f, -h, true), (r, -h, true), (r, -h + 0.03f, true), (i, -h + 0.036f, false),
                (i, -h * 0.4f, false), (r, -h * 0.36f, false), (r, -h * 0.3f, false), (i, -h * 0.26f, false),
                (i, h * 0.26f, false), (r, h * 0.3f, false), (r, h * 0.36f, false), (i, h * 0.4f, false),
                (i, h - 0.036f, false), (r, h - 0.03f, true), (r, h, true), (r * 0.92f, h, true), (r * 0.92f, h - 0.022f, true), (0f, h - 0.022f, false),
            }, 18);
            return m;
        }, new Vector3(real.x, real.y * 0.5f, real.z));

        public static void MakeDrum(GameObject cyl)
        {
            if (!Active) return;
            Vector3 s = cyl.transform.localScale;
            Swap(cyl, Drum(Quant(new Vector3(s.x, s.y * 2f, s.z))));
        }

        // 건초 롤 (원기둥 자리): 가장자리가 둥글고 옆면이 살짝 부푼다
        public static void MakeHayRoll(GameObject cyl)
        {
            if (!Active) return;
            Vector3 s = cyl.transform.localScale;
            Vector3 real = Quant(new Vector3(s.x, s.y * 2f, s.z));
            Swap(cyl, Get("Cylinder.Hay." + Key(real), () =>
            {
                var m = new MeshBuf();
                float r = real.x * 0.5f, h = real.y * 0.5f;
                m.Lathe(Vector3.zero, Quaternion.identity, new[]
                {
                    (0f, -h + 0.05f, false), (r * 0.35f, -h + 0.05f, true), (r * 0.35f, -h, true), (r * 0.9f, -h, false), (r * 0.985f, -h + 0.06f, false), (r, -h * 0.5f, false),
                    (r * 0.99f, 0f, false), (r, h * 0.5f, false), (r * 0.985f, h - 0.06f, false), (r * 0.9f, h, false), (r * 0.35f, h, true), (r * 0.35f, h - 0.05f, true), (0f, h - 0.05f, false),
                }, 20);
                return m;
            }, new Vector3(real.x, real.y * 0.5f, real.z)));
        }

        // 나무 상자: 속 상자 + 모서리 테두리 판자 + 옆면 가새
        static MeshBuf CrateBuf(Vector3 s)
        {
            var m = new MeshBuf();
            float lo = Mathf.Min(s.x, Mathf.Min(s.y, s.z)), bw = Mathf.Clamp(lo * 0.11f, 0.04f, 0.1f), inset = 0.02f;
            m.Box(Vector3.zero, s - Vector3.one * inset * 2f);
            Vector3 h = s * 0.5f;
            for (int a = 0; a < 3; a++)
            {
                int u = (a + 1) % 3, v = (a + 2) % 3;
                for (int su = -1; su <= 1; su += 2)
                for (int sv = -1; sv <= 1; sv += 2)
                {
                    Vector3 c = Vector3.zero, size = Vector3.one * bw;
                    c[u] = su * (h[u] - bw * 0.5f);
                    c[v] = sv * (h[v] - bw * 0.5f);
                    size[a] = s[a];
                    m.Box(c, size, 0.006f);
                }
            }
            // 가새 (세로 면 넷)
            for (int f = 0; f < 4; f++)
            {
                bool alongX = f < 2;
                float sign = f % 2 == 0 ? 1f : -1f, w = (alongX ? s.x : s.z) - bw * 2f, hh = s.y - bw * 2f, depth = alongX ? h.z : h.x;
                float len = Mathf.Sqrt(w * w + hh * hh), ang = Mathf.Atan2(hh, w) * Mathf.Rad2Deg;
                Vector3 c = alongX ? new Vector3(0f, 0f, sign * (depth - 0.012f)) : new Vector3(sign * (depth - 0.012f), 0f, 0f);
                Quaternion rot = alongX ? Quaternion.Euler(0f, 0f, ang * sign) : Quaternion.Euler(ang * sign, 0f, 0f);
                Vector3 size = alongX ? new Vector3(len, bw * 0.9f, 0.024f) : new Vector3(0.024f, bw * 0.9f, len);
                m.Box(c, size, rot);
            }
            return m;
        }

        // 선반: 기둥 넷 + 선반 판 + 올려 둔 상자들
        static MeshBuf ShelfBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            const float post = 0.05f;
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                m.Box(new Vector3(sx * (h.x - post * 0.5f), 0f, sz * (h.z - post * 0.5f)), new Vector3(post, s.y, post));
            int levels = Mathf.Max(2, Mathf.RoundToInt(s.y / 0.5f));
            var rng = new System.Random(Mathf.RoundToInt(s.x * 131f + s.y * 71f + s.z * 311f));
            bool alongX = s.x >= s.z;
            float len = alongX ? s.x : s.z, dep = alongX ? s.z : s.x;
            for (int i = 0; i <= levels; i++)
            {
                float y = -h.y + 0.12f + (s.y - 0.16f) * i / levels;
                m.Box(new Vector3(0f, y, 0f), new Vector3(s.x - 0.01f, 0.035f, s.z - 0.01f));
                if (i == levels) break;
                float gap = (s.y - 0.16f) / levels - 0.06f;
                for (float t = -len * 0.5f + 0.1f; t < len * 0.5f - 0.7f;)
                {
                    float bw = 0.35f + (float)rng.NextDouble() * 0.5f, bh = Mathf.Min(gap, 0.16f + (float)rng.NextDouble() * 0.26f), bd = dep * (0.5f + (float)rng.NextDouble() * 0.3f);
                    if (rng.NextDouble() < 0.72)
                    {
                        Vector3 c = alongX ? new Vector3(t + bw * 0.5f, y + 0.018f + bh * 0.5f, 0f) : new Vector3(0f, y + 0.018f + bh * 0.5f, t + bw * 0.5f);
                        m.Box(c, alongX ? new Vector3(bw, bh, bd) : new Vector3(bd, bh, bw), 0.012f);
                    }
                    t += bw + 0.05f + (float)rng.NextDouble() * 0.2f;
                }
            }
            return m;
        }

        // 팔레트 더미: 팔레트(아래 판 3 + 받침 9 + 윗판 여럿)를 높이만큼 쌓는다
        static MeshBuf PalletsBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            int count = Mathf.Max(1, Mathf.RoundToInt(s.y / 0.15f));
            float ph = s.y / count, board = ph * 0.16f, block = ph - board * 2f;
            bool alongX = s.x >= s.z;
            int slats = Mathf.Max(4, Mathf.RoundToInt((alongX ? s.x : s.z) / 0.16f));
            for (int i = 0; i < count; i++)
            {
                float y0 = -h.y + i * ph;
                for (int k = -1; k <= 1; k++)
                {
                    // 아래 판 (길이 방향) + 받침목
                    Vector3 c = alongX ? new Vector3(0f, y0 + board * 0.5f, k * (h.z - 0.06f)) : new Vector3(k * (h.x - 0.06f), y0 + board * 0.5f, 0f);
                    m.Box(c, alongX ? new Vector3(s.x, board, 0.11f) : new Vector3(0.11f, board, s.z));
                    for (int j = -1; j <= 1; j++)
                    {
                        Vector3 b = alongX ? new Vector3(j * (h.x - 0.07f), y0 + board + block * 0.5f, k * (h.z - 0.06f)) : new Vector3(k * (h.x - 0.06f), y0 + board + block * 0.5f, j * (h.z - 0.07f));
                        m.Box(b, new Vector3(0.12f, block, 0.12f));
                    }
                }
                for (int k = 0; k < slats; k++)
                {
                    float t = -0.5f + (k + 0.5f) / slats, w = (alongX ? s.x : s.z) / slats * 0.72f;
                    Vector3 c = alongX ? new Vector3(t * s.x, y0 + ph - board * 0.5f, 0f) : new Vector3(0f, y0 + ph - board * 0.5f, t * s.z);
                    m.Box(c, alongX ? new Vector3(w, board, s.z) : new Vector3(s.x, board, w));
                }
            }
            return m;
        }

        // 탁자: 상판 + 다리 + 앞치마 판
        static MeshBuf TableBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            const float top = 0.06f, leg = 0.07f, inset = 0.07f;
            m.Box(new Vector3(0f, h.y - top * 0.5f, 0f), new Vector3(s.x, top, s.z), 0.012f);
            bool alongX = s.x >= s.z;
            float len = alongX ? s.x : s.z;
            int pairs = len > 2.4f ? 3 : 2;
            for (int i = 0; i < pairs; i++)
            for (int side = -1; side <= 1; side += 2)
            {
                float t = pairs == 1 ? 0f : Mathf.Lerp(-len * 0.5f + inset + leg * 0.5f, len * 0.5f - inset - leg * 0.5f, i / (float)(pairs - 1));
                float o = side * ((alongX ? h.z : h.x) - inset - leg * 0.5f);
                m.Box(alongX ? new Vector3(t, -top * 0.5f, o) : new Vector3(o, -top * 0.5f, t), new Vector3(leg, s.y - top, leg), 0.008f);
            }
            for (int side = -1; side <= 1; side += 2)
            {
                m.Box(new Vector3(0f, h.y - top - 0.05f, side * (h.z - inset - leg * 0.5f)), new Vector3(s.x - inset * 2f, 0.09f, 0.025f));
                m.Box(new Vector3(side * (h.x - inset - leg * 0.5f), h.y - top - 0.05f, 0f), new Vector3(0.025f, 0.09f, s.z - inset * 2f));
            }
            // 아래 선반 (물건을 올려 두는 낮은 단)
            m.Box(new Vector3(0f, -h.y + 0.18f, 0f), new Vector3(s.x - inset * 2f - leg, 0.03f, s.z - inset * 2f - leg));
            return m;
        }

        // 쓰레기 수거함: 위가 넓은 통 + 테두리 + 비스듬한 뚜껑 + 지게 고리
        static MeshBuf DumpsterBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            float body = s.y * 0.8f, taper = 0.1f;
            Vector3[] Ring(float y, float inset) => new[]
            {
                new Vector3(-h.x + inset, y, -h.z + inset), new Vector3(h.x - inset, y, -h.z + inset), new Vector3(h.x - inset, y, h.z - inset), new Vector3(-h.x + inset, y, h.z - inset),
            };
            m.Loft(new[] { Ring(-h.y + 0.1f, taper), Ring(-h.y + body, 0.03f) }, true, Shade.Flat, true, false);
            bool alongX = s.x >= s.z;
            float ridge = h.y - 0.02f, eave = -h.y + body + 0.04f;
            // 테두리
            m.Box(new Vector3(0f, -h.y + body, 0f), new Vector3(s.x, 0.07f, s.z), 0.015f);
            // 뚜껑 (용마루가 길이 방향)
            if (alongX)
            {
                for (int side = -1; side <= 1; side += 2)
                    m.Face(new Vector3(-h.x, eave, side * h.z), new Vector3(h.x, eave, side * h.z), new Vector3(h.x, ridge, 0f), new Vector3(-h.x, ridge, 0f), new Vector3(0f, 1f, side * 0.4f));
                for (int side = -1; side <= 1; side += 2)
                    m.Face3(new Vector3(side * h.x, eave, -h.z), new Vector3(side * h.x, eave, h.z), new Vector3(side * h.x, ridge, 0f), new Vector3(side, 0f, 0f));
            }
            else
            {
                for (int side = -1; side <= 1; side += 2)
                    m.Face(new Vector3(side * h.x, eave, -h.z), new Vector3(side * h.x, eave, h.z), new Vector3(0f, ridge, h.z), new Vector3(0f, ridge, -h.z), new Vector3(side * 0.4f, 1f, 0f));
                for (int side = -1; side <= 1; side += 2)
                    m.Face3(new Vector3(-h.x, eave, side * h.z), new Vector3(h.x, eave, side * h.z), new Vector3(0f, ridge, side * h.z), new Vector3(0f, 0f, side));
            }
            // 옆 지게 고리 + 보강 띠
            for (int side = -1; side <= 1; side += 2)
            {
                Vector3 c = alongX ? new Vector3(side * (h.x + 0.02f), -h.y + body * 0.6f, 0f) : new Vector3(0f, -h.y + body * 0.6f, side * (h.z + 0.02f));
                m.Box(c, alongX ? new Vector3(0.1f, 0.14f, s.z * 0.5f) : new Vector3(s.x * 0.5f, 0.14f, 0.1f), 0.01f);
                for (int k = -1; k <= 1; k += 2)
                {
                    Vector3 r = alongX ? new Vector3(k * s.x * 0.25f, -h.y + body * 0.5f, side * (h.z - 0.05f)) : new Vector3(side * (h.x - 0.05f), -h.y + body * 0.5f, k * s.z * 0.25f);
                    m.Box(r, alongX ? new Vector3(0.06f, body * 0.8f, 0.06f) : new Vector3(0.06f, body * 0.8f, 0.06f));
                }
            }
            // 바퀴 넷
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                m.Tube(new Vector3(sx * (h.x - 0.2f) - 0.03f, -h.y + 0.07f, sz * (h.z - 0.2f)), new Vector3(sx * (h.x - 0.2f) + 0.03f, -h.y + 0.07f, sz * (h.z - 0.2f)), 0.07f, 0.07f, 10);
            return m;
        }

        // 벤치: 다리 틀 둘 + 좌판 널
        static MeshBuf BenchBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            bool alongX = s.x >= s.z;
            float len = alongX ? s.x : s.z, dep = alongX ? s.z : s.x;
            for (int side = -1; side <= 1; side += 2)
            {
                float t = side * (len * 0.5f - 0.18f);
                m.Box(alongX ? new Vector3(t, -0.03f, 0f) : new Vector3(0f, -0.03f, t), alongX ? new Vector3(0.07f, s.y - 0.06f, dep * 0.86f) : new Vector3(dep * 0.86f, s.y - 0.06f, 0.07f), 0.01f);
            }
            int slats = Mathf.Max(2, Mathf.RoundToInt(dep / 0.13f));
            for (int k = 0; k < slats; k++)
            {
                float o = (-0.5f + (k + 0.5f) / slats) * dep, w = dep / slats * 0.78f;
                m.Box(alongX ? new Vector3(0f, h.y - 0.025f, o) : new Vector3(o, h.y - 0.025f, 0f), alongX ? new Vector3(len, 0.05f, w) : new Vector3(w, 0.05f, len), 0.01f);
            }
            return m;
        }

        // 기둥: 받침 + 모서리 깎은 몸통 + 기둥머리
        static MeshBuf PillarBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            float w = Mathf.Min(s.x, s.z), baseH = Mathf.Min(0.3f, s.y * 0.08f), capH = Mathf.Min(0.22f, s.y * 0.06f);
            m.Box(new Vector3(0f, -h.y + baseH * 0.5f, 0f), new Vector3(s.x, baseH, s.z), 0.02f);
            m.Box(new Vector3(0f, h.y - capH * 0.5f, 0f), new Vector3(s.x, capH, s.z), 0.02f);
            m.Box(new Vector3(0f, (baseH - capH) * 0.5f, 0f), new Vector3(s.x - w * 0.14f, s.y - baseH - capH, s.z - w * 0.14f), w * 0.13f);
            return m;
        }

        // 잔해 더미: 깨진 덩어리와 기운 판 (상자 콜라이더 안을 채운다)
        static MeshBuf RubbleBuf(Vector3 s)
        {
            var m = new MeshBuf();
            Vector3 h = s * 0.5f;
            var rng = new System.Random(Mathf.RoundToInt(s.x * 97f + s.y * 193f + s.z * 389f));
            float R(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            // 바닥을 덮는 낮은 무더기 + 가운데로 갈수록 높게
            m.Blob(new Vector3(0f, -h.y, 0f), new Vector3(h.x * 0.98f, s.y * 0.7f, h.z * 0.98f), 2, 0.22f, s.x * 3.1f + s.z, false, 2.4f, -h.y);
            int chunks = Mathf.Clamp(Mathf.RoundToInt(s.x * s.z * 1.2f), 5, 16);
            for (int i = 0; i < chunks; i++)
            {
                float x = R(-h.x, h.x) * 0.8f, z = R(-h.z, h.z) * 0.8f;
                float edge = 1f - Mathf.Max(Mathf.Abs(x) / h.x, Mathf.Abs(z) / h.z), y = -h.y + s.y * Mathf.Lerp(0.15f, 0.75f, edge);
                float r = Mathf.Min(R(0.18f, 0.42f), Mathf.Min(h.x, h.z) * 0.5f);
                if (rng.NextDouble() < 0.45)
                    m.Box(new Vector3(x, y, z), new Vector3(r * 2.6f, r * 0.5f, r * 1.8f), Quaternion.Euler(R(-35f, 35f), R(0f, 360f), R(-25f, 25f)));
                else
                    m.Blob(new Vector3(x, y, z), new Vector3(r, r * 0.75f, r), 1, 0.3f, i * 7.3f + s.y, false);
            }
            return m;
        }

        // 콘크리트 방벽 (뉴저지형 단면)
        static MeshBuf JerseyBuf(Vector3 s)
        {
            var m = new MeshBuf();
            bool alongZ = s.z >= s.x;
            float w = alongZ ? s.x : s.z, len = alongZ ? s.z : s.x, hy = s.y * 0.5f;
            (float u, float y)[] half = { (0.5f * w, 0f), (0.5f * w, 0.08f * s.y), (0.29f * w, 0.33f * s.y), (0.17f * w, 0.97f * s.y), (0.13f * w, s.y) };
            Vector3[] Ring(float t)
            {
                var ring = new Vector3[half.Length * 2];
                for (int i = 0; i < half.Length; i++)
                {
                    ring[i] = alongZ ? new Vector3(half[i].u, half[i].y - hy, t) : new Vector3(t, half[i].y - hy, half[i].u);
                    ring[half.Length * 2 - 1 - i] = alongZ ? new Vector3(-half[i].u, half[i].y - hy, t) : new Vector3(t, half[i].y - hy, -half[i].u);
                }
                return ring;
            }
            m.Loft(new[] { Ring(-len * 0.5f), Ring(len * 0.5f) }, true, Shade.Flat, true, true);
            return m;
        }

        // 방벽 경고 띠: 방벽의 비스듬한 옆면에 붙는 얇은 띠 (상자 0.62 × 0.12 × 길이, 방벽 바닥에서 0.69~0.81m)
        static MeshBuf JerseyStripeBuf(Vector3 s)
        {
            var m = new MeshBuf();
            bool alongZ = s.z >= s.x;
            float len = (alongZ ? s.z : s.x) * 0.5f, hy = s.y * 0.5f;
            const float lo = 0.1305f, hi = 0.1165f; // 폭 0.6 · 높이 0.95 방벽의 그 높이 반폭 + 3mm
            for (int side = -1; side <= 1; side += 2)
            {
                if (alongZ) m.Face(new Vector3(side * lo, -hy, -len), new Vector3(side * lo, -hy, len), new Vector3(side * hi, hy, len), new Vector3(side * hi, hy, -len), new Vector3(side, 0.2f, 0f));
                else m.Face(new Vector3(-len, -hy, side * lo), new Vector3(len, -hy, side * lo), new Vector3(len, hy, side * hi), new Vector3(-len, hy, side * hi), new Vector3(0f, 0.2f, side));
            }
            return m;
        }

        // 모래주머니 벽: 둥근 주머니를 엇갈려 쌓는다
        static MeshBuf SandbagsBuf(Vector3 s)
        {
            var m = new MeshBuf();
            bool alongX = s.x >= s.z;
            float len = alongX ? s.x : s.z, dep = alongX ? s.z : s.x;
            int rows = Mathf.Max(1, Mathf.RoundToInt(s.y / 0.3f));
            float bh = s.y / rows, bl = 0.58f;
            int perRow = Mathf.Max(1, Mathf.RoundToInt(len / bl));
            bl = len / perRow;
            for (int row = 0; row < rows; row++)
            {
                bool odd = row % 2 == 1;
                int cols = dep >= 0.6f && row < rows - 1 ? 2 : 1;
                int n = odd ? perRow - 1 : perRow;
                if (n <= 0) n = 1;
                for (int col = 0; col < cols; col++)
                for (int i = 0; i < n; i++)
                {
                    float t = -len * 0.5f + bl * (i + 0.5f) + (odd && perRow > 1 ? bl * 0.5f : 0f);
                    float o = cols == 2 ? (col == 0 ? -1f : 1f) * dep * 0.24f : 0f;
                    float bd = cols == 2 ? dep * 0.29f : Mathf.Min(dep * 0.4f, 0.22f);
                    Vector3 c = alongX ? new Vector3(t, -s.y * 0.5f + bh * (row + 0.5f), o) : new Vector3(o, -s.y * 0.5f + bh * (row + 0.5f), t);
                    Vector3 r = alongX ? new Vector3(bl * 0.54f, bh * 0.6f, bd) : new Vector3(bd, bh * 0.6f, bl * 0.54f);
                    m.Blob(c, r, 1, 0.1f, row * 13.7f + i * 3.1f + col * 5.3f, true, 1.2f);
                }
            }
            return m;
        }

        // 화물 컨테이너: 골진 옆판 + 모서리 기둥·레일 + 양 끝 문 잠금봉
        static MeshBuf ContainerBuf(Vector3 s)
        {
            var m = new MeshBuf();
            bool alongZ = s.z >= s.x;
            if (!alongZ) m.Push(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            float w = alongZ ? s.x : s.z, len = alongZ ? s.z : s.x, hx = w * 0.5f, hy = s.y * 0.5f, hz = len * 0.5f;
            const float post = 0.14f, depth = 0.035f;
            // 모서리 기둥 + 위·아래 레일
            for (int sx = -1; sx <= 1; sx += 2)
            for (int sz = -1; sz <= 1; sz += 2)
                m.Box(new Vector3(sx * (hx - post * 0.5f), 0f, sz * (hz - post * 0.5f)), new Vector3(post, s.y, post), 0.012f);
            for (int sy = -1; sy <= 1; sy += 2)
            {
                for (int sx = -1; sx <= 1; sx += 2) m.Box(new Vector3(sx * (hx - post * 0.5f), sy * (hy - post * 0.5f), 0f), new Vector3(post, post, len - post * 2f), 0.01f);
                for (int sz = -1; sz <= 1; sz += 2) m.Box(new Vector3(0f, sy * (hy - post * 0.5f), sz * (hz - post * 0.5f)), new Vector3(w - post * 2f, post, post), 0.01f);
            }
            // 골진 옆판 (사다리꼴 물결)
            float z0 = -hz + post, z1 = hz - post, y0 = -hy + post, y1 = hy - post;
            int waves = Mathf.Max(2, Mathf.RoundToInt((z1 - z0) / 0.3f));
            float period = (z1 - z0) / waves;
            for (int sx = -1; sx <= 1; sx += 2)
            {
                float outer = sx * (hx - 0.012f), inner = sx * (hx - 0.012f - depth);
                var line = new List<Vector2>(); // (z, x)
                for (int i = 0; i < waves; i++)
                {
                    float z = z0 + i * period;
                    line.Add(new Vector2(z, outer)); line.Add(new Vector2(z + period * 0.34f, outer));
                    line.Add(new Vector2(z + period * 0.5f, inner)); line.Add(new Vector2(z + period * 0.84f, inner));
                }
                line.Add(new Vector2(z1, outer));
                for (int i = 0; i < line.Count - 1; i++)
                    m.Face(new Vector3(line[i].y, y0, line[i].x), new Vector3(line[i + 1].y, y0, line[i + 1].x), new Vector3(line[i + 1].y, y1, line[i + 1].x), new Vector3(line[i].y, y1, line[i].x),
                        new Vector3(sx, 0f, 0f));
            }
            // 지붕·바닥 판
            m.Face(new Vector3(-hx + post, hy - 0.03f, z0), new Vector3(hx - post, hy - 0.03f, z0), new Vector3(hx - post, hy - 0.03f, z1), new Vector3(-hx + post, hy - 0.03f, z1), Vector3.up);
            m.Face(new Vector3(-hx + post, -hy + 0.05f, z0), new Vector3(hx - post, -hy + 0.05f, z0), new Vector3(hx - post, -hy + 0.05f, z1), new Vector3(-hx + post, -hy + 0.05f, z1), Vector3.down);
            // 양 끝: 문짝 + 잠금봉 넷 + 가운데 이음
            for (int sz = -1; sz <= 1; sz += 2)
            {
                float z = sz * (hz - 0.035f);
                m.Face(new Vector3(-hx + post, y0, z), new Vector3(hx - post, y0, z), new Vector3(hx - post, y1, z), new Vector3(-hx + post, y1, z), new Vector3(0f, 0f, sz));
                foreach (float fx in new[] { -0.72f, -0.3f, 0.3f, 0.72f })
                    m.Box(new Vector3(fx * (hx - post), 0f, sz * (hz - 0.02f)), new Vector3(0.035f, y1 - y0, 0.035f));
                m.Box(new Vector3(0f, 0f, sz * (hz - 0.03f)), new Vector3(0.02f, y1 - y0, 0.02f));
                for (int k = -1; k <= 1; k += 2)
                    m.Box(new Vector3(0f, k * (y1 - y0) * 0.3f, sz * (hz - 0.028f)), new Vector3(w - post * 2f, 0.05f, 0.02f));
            }
            if (!alongZ) m.Pop();
            return m;
        }

        // 창: 틀 + 창턱 + 윗인방 + 살 + 안으로 들어간 유리 (서브메시 0 = 유리, 1 = 틀). 얇은 축 양쪽이 같은 모양
        static MeshBuf WindowBuf(Vector3 s)
        {
            var m = new MeshBuf();
            bool thinX = s.x < s.z;
            if (thinX) m.Push(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            float w = thinX ? s.z : s.x, hh = s.y, d = thinX ? s.x : s.z, fw = Mathf.Min(0.07f, w * 0.1f);
            m.Sub(1);
            for (int side = -1; side <= 1; side += 2)
            {
                m.Box(new Vector3(side * (w - fw) * 0.5f, 0f, 0f), new Vector3(fw, hh, d), 0.008f);
                m.Box(new Vector3(0f, side * (hh - fw) * 0.5f, 0f), new Vector3(w - fw * 2f, fw, d), 0.008f);
            }
            m.Box(new Vector3(0f, 0f, 0f), new Vector3(0.035f, hh - fw * 2f, d * 0.6f));
            m.Box(new Vector3(0f, hh * 0.14f, 0f), new Vector3(w - fw * 2f, 0.035f, d * 0.6f));
            m.Box(new Vector3(0f, -hh * 0.5f - 0.03f, 0f), new Vector3(w + 0.16f, 0.06f, d + 0.14f), 0.012f);
            m.Box(new Vector3(0f, hh * 0.5f + 0.04f, 0f), new Vector3(w + 0.1f, 0.08f, d + 0.06f), 0.012f);
            m.Sub(0);
            float gx = w * 0.5f - fw, gy = hh * 0.5f - fw;
            for (int side = -1; side <= 1; side += 2)
                m.Face(new Vector3(-gx, -gy, side * d * 0.16f), new Vector3(gx, -gy, side * d * 0.16f), new Vector3(gx, gy, side * d * 0.16f), new Vector3(-gx, gy, side * d * 0.16f), new Vector3(0f, 0f, side));
            if (thinX) m.Pop();
            return m;
        }

        // 문: 틀 + 문짝(패널 둘·손잡이) + 디딤돌 + 차양 (서브메시 0 = 문짝, 1 = 틀)
        static MeshBuf DoorBuf(Vector3 s)
        {
            var m = new MeshBuf();
            bool thinX = s.x < s.z;
            if (thinX) m.Push(Vector3.zero, Quaternion.Euler(0f, 90f, 0f));
            float w = thinX ? s.z : s.x, hh = s.y, d = thinX ? s.x : s.z;
            const float fw = 0.09f;
            m.Sub(1);
            for (int side = -1; side <= 1; side += 2) m.Box(new Vector3(side * (w - fw) * 0.5f, 0f, 0f), new Vector3(fw, hh, d), 0.01f);
            m.Box(new Vector3(0f, (hh - fw) * 0.5f, 0f), new Vector3(w - fw * 2f, fw, d), 0.01f);
            m.Box(new Vector3(0f, -hh * 0.5f + 0.05f, 0f), new Vector3(w + 0.3f, 0.1f, d + 0.5f), 0.015f);
            m.Box(new Vector3(0f, hh * 0.5f + 0.16f, 0f), new Vector3(w + 0.5f, 0.07f, d + 0.9f), 0.015f);
            m.Box(new Vector3(w * 0.3f, -hh * 0.03f, 0f), new Vector3(0.035f, 0.14f, d * 0.5f + 0.1f), 0.008f);
            m.Sub(0);
            float dw = w - fw * 2f, dh = hh - fw - 0.1f, cy = (-hh * 0.5f + 0.1f + hh * 0.5f - fw) * 0.5f;
            m.Box(new Vector3(0f, cy, 0f), new Vector3(dw, dh, d * 0.45f));
            for (int k = -1; k <= 1; k += 2)
                m.Box(new Vector3(0f, cy + k * dh * 0.24f, 0f), new Vector3(dw * 0.7f, dh * 0.36f, d * 0.45f + 0.03f), 0.012f);
            if (thinX) m.Pop();
            return m;
        }

        // 가로등 (기둥 상자 자리): 팔각 받침 + 가는 기둥 + 등갓 (서브메시 0 = 기둥, 1 = 등 유리)
        public static void MakeLampPost(GameObject pole, Material glass)
        {
            if (!Active) return;
            Vector3 s = Quant(pole.transform.localScale);
            Swap(pole, Get("Cube.LampPost." + Key(s), () =>
            {
                var m = new MeshBuf();
                float b = -s.y * 0.5f, t = s.y * 0.5f;
                m.Lathe(Vector3.zero, Quaternion.identity, new[]
                {
                    (0.15f, b, false), (0.15f, b + 0.32f, true), (0.11f, b + 0.42f, false), (0.075f, b + 0.6f, false), (0.052f, t - 0.72f, false),
                    (0.085f, t - 0.72f, true), (0.085f, t - 0.66f, true), (0.05f, t - 0.66f, false), (0.05f, t - 0.58f, false), (0.17f, t - 0.52f, true), (0.17f, t - 0.5f, false),
                }, 8, Shade.Facet);
                m.Lathe(Vector3.zero, Quaternion.identity, new[]
                {
                    (0.26f, t - 0.12f, false), (0.27f, t - 0.09f, true), (0.07f, t + 0.06f, false), (0.03f, t + 0.14f, false), (0f, t + 0.15f, false),
                }, 8, Shade.Facet);
                for (int k = 0; k < 4; k++)
                {
                    float a = (k + 0.5f) * Mathf.PI * 0.5f;
                    m.Box(new Vector3(Mathf.Cos(a) * 0.2f, t - 0.31f, Mathf.Sin(a) * 0.2f), new Vector3(0.022f, 0.4f, 0.022f));
                }
                m.Sub(1);
                m.Lathe(Vector3.zero, Quaternion.identity, new[] { (0.14f, t - 0.5f, false), (0.23f, t - 0.12f, false) }, 8, Shade.Facet);
                return m;
            }, s), glass);
        }
    }
}
