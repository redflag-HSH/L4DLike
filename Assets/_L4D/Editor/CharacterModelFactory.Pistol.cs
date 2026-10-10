using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 권총 = GRAVE 18 REV (Tier6 Performance, 글록 18 계열). 무기 규약: +Z 총구, y = 총열 높이(0), 원점 = 손잡이 뒤
    public static partial class CharacterModelFactory
    {
        const string GravePrefab = "Assets/Tier6 Performance/2023/GRAVE 18 REV/GRAVE REV.prefab";
        public const string GraveBody = "GRAVE.001", GraveMag = "Short MAG";

        public static GameObject LoadOrBuildPistol(Material flashMat)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/GRAVE_Pistol.prefab");
            return p != null ? p : BuildGravePistol(flashMat);
        }

        // GRAVE 18 REV → 권총. 원본 축: +x 총구, +y 위, +z 왼쪽 → Y −90° 로 무기 규약(+Z 총구, +X 오른쪽)에 맞추고,
        // 원점 = 슬라이드 뒤 끝, y 0 = 총열(약실의 9mm 탄 높이). 몸통(GRAVE.001)은 뼈 없는 스킨드 메시 + 블렌드 셰이프
        // (SLIDE = 슬라이드 4.2cm 뒤로, Trigger = 방아쇠, LOCK = 슬라이드 멈치, FULL = 연발 선택) → 슬라이드는 GunReloadRig 가 SLIDE 무게로 움직인다.
        // 탄창은 짧은 탄창(Short MAG, 15발 장탄수에 맞춤 — 원본 기본은 긴 탄창), 긴 탄창과 총열 앞의 VL617(라이트 겸 보정기, 총이 34cm 로 길어짐)은 뺀다
        public static GameObject BuildGravePistol(Material flashMat)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(GravePrefab);
            if (src == null) return null;
            var rootGo = new GameObject("GRAVE_Pistol");
            var holder = new GameObject("Model").transform;
            holder.SetParent(rootGo.transform, false);
            GameObject gun = Object.Instantiate(src, holder);
            gun.name = "GRAVE REV";
            gun.transform.localPosition = Vector3.zero;
            gun.transform.localRotation = Quaternion.identity;
            StripComponents(rootGo, keepRootAnimator: false, keepConstraints: false);
            foreach (Transform t in gun.GetComponentsInChildren<Transform>(true).Where(t => t.name == "LONG MAG" || t.name == "VL617").ToArray()) Object.DestroyImmediate(t.gameObject);
            Transform mag = gun.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == GraveMag);
            if (mag != null) mag.gameObject.SetActive(true);
            SkinnedMeshRenderer body = gun.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == GraveBody);
            if (body == null || body.sharedMesh == null) { Object.DestroyImmediate(rootGo); return null; }
            for (int i = 0; i < body.sharedMesh.blendShapeCount; i++) body.SetBlendShapeWeight(i, 0f);

            // 슬라이드 = SLIDE 셰이프로 움직이는 정점 (원본 총 좌표)
            int slideShape = body.sharedMesh.GetBlendShapeIndex("SLIDE");
            if (!BlendBounds(body, slideShape, gun.transform, out Bounds slide, out Vector3 slideDelta)) { Object.DestroyImmediate(rootGo); return null; }
            Transform round = gun.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "9mm TIP");
            float boreY = round != null ? gun.transform.InverseTransformPoint(round.position).y : slide.center.y - 0.006f;
            holder.localRotation = Quaternion.Euler(0f, -90f, 0f);
            holder.localPosition = -(holder.localRotation * new Vector3(slide.min.x, boreY, 0f));
            Vector3 G(Vector3 modelPoint) => rootGo.transform.InverseTransformPoint(gun.transform.TransformPoint(modelPoint));

            // 손잡이 = 탄창 축 가운데 (오른손 손바닥은 손잡이 오른쪽 뒤, 왼손은 그 앞 아래를 감싼다 — 프리미티브 권총과 같은 상대 자리)
            Vector3 gripR = G(new Vector3(-0.01f, 0f, 0f)) + new Vector3(0.005f, 0f, 0f);
            if (mag != null && mag.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
            {
                Vector3[] v = mf.sharedMesh.vertices.Select(x => rootGo.transform.InverseTransformPoint(mag.TransformPoint(x))).ToArray();
                float minY = v.Min(x => x.y), maxY = v.Max(x => x.y);
                Vector3 bottom = Avg(v.Where(x => x.y < minY + 0.008f)), top = Avg(v.Where(x => x.y > maxY - 0.008f));
                gripR = Vector3.Lerp(bottom, top, 0.5f) + new Vector3(0.005f, -0.005f, -0.008f);
            }
            Vector3 gripL = gripR + new Vector3(-0.015f, -0.01f, 0.015f);
            // 총구: 슬라이드 앞
            Vector3 muzzle = G(new Vector3(slide.max.x + 0.004f, boreY, 0f));
            WeaponModel m = Rig(rootGo, muzzle, gripR, gripL, flashMat);
            if (mag != null) m.magazine = mag.gameObject;

            var rig = rootGo.AddComponent<GunReloadRig>();
            rig.slides = new Transform[0];
            rig.pullLocal = Vector3.zero;
            rig.blendTarget = body;
            rig.pullShape = slideShape;
            rig.triggerShape = body.sharedMesh.GetBlendShapeIndex("Trigger");
            rig.travel = slideDelta.magnitude;
            rig.cycleOnFire = true;
            m.reloadRig = rig;
            return SaveGun(rootGo, "GRAVE_Pistol");
        }

        // 권총 프리팹만 다시 만들고 소켓 위치 보고 (무기 데이터·팔 클립은 그대로). invoke L4D.EditorTools.CharacterModelFactory.BuildPistolNow
        public static string BuildPistolNow(string _)
        {
            Material flash = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/MuzzleFlash.mat");
            GameObject p = BuildGravePistol(flash);
            if (p == null) return "GRAVE 없음";
            var m = p.GetComponent<WeaponModel>();
            GunReloadRig rig = m.reloadRig;
            return $"GRAVE_Pistol muzzle={m.muzzle.localPosition:F3} gripR={m.gripRight.localPosition:F3} gripL={m.gripLeft.localPosition:F3} " +
                   $"mag={(m.magazine != null ? m.magazine.name : "-")} slideShape={rig.pullShape} trigger={rig.triggerShape} travel={rig.travel:F4}";
        }

        static Vector3 Avg(IEnumerable<Vector3> pts)
        {
            Vector3 s = Vector3.zero;
            int n = 0;
            foreach (Vector3 p in pts) { s += p; n++; }
            return n > 0 ? s / n : Vector3.zero;
        }

        // 블렌드 셰이프로 움직이는 정점의 바운즈와 평균 이동 (space 좌표)
        public static bool BlendBounds(SkinnedMeshRenderer smr, int shape, Transform space, out Bounds bounds, out Vector3 delta)
        {
            bounds = default;
            delta = Vector3.zero;
            Mesh m = smr != null ? smr.sharedMesh : null;
            if (m == null || shape < 0 || shape >= m.blendShapeCount) return false;
            Vector3[] v = m.vertices, dv = new Vector3[m.vertexCount], dn = new Vector3[m.vertexCount], dt = new Vector3[m.vertexCount];
            m.GetBlendShapeFrameVertices(shape, m.GetBlendShapeFrameCount(shape) - 1, dv, dn, dt);
            Transform t = smr.transform;
            bool any = false;
            int n = 0;
            for (int i = 0; i < v.Length; i++)
            {
                Vector3 w = space.InverseTransformVector(t.TransformVector(dv[i]));
                if (w.sqrMagnitude < 1e-8f) continue;
                Vector3 p = space.InverseTransformPoint(t.TransformPoint(v[i]));
                if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                else bounds.Encapsulate(p);
                delta += w;
                n++;
            }
            if (n > 0) delta /= n;
            return any;
        }

        // 진단: 프리팹의 렌더러별 메시·정점·서브메시·바운즈(루트 기준). 렌더러 이름을 주면 그 메시의 연결된 덩어리별 바운즈
        // invoke L4D.EditorTools.CharacterModelFactory.ProbeMesh "프리팹경로[,렌더러]"
        public static string ProbeMesh(string arg)
        {
            string[] p = (arg ?? "").Split(',');
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(p[0].Trim());
            if (src == null) return "no prefab";
            GameObject go = Object.Instantiate(src);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var sb = new StringBuilder();
                foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    Mesh m = mf.sharedMesh;
                    if (m == null) continue;
                    Bounds b = WorldBounds(mf.transform, m.vertices);
                    sb.Append($"[{mf.name} mesh={m.name} v={m.vertexCount} sub={m.subMeshCount} b.c={b.center:F3} b.s={b.size:F3} active={mf.gameObject.activeInHierarchy}] ");
                    if (p.Length > 1 && mf.name == p[1].Trim())
                        foreach ((Bounds cb, int tris) in Components(mf.transform, m).OrderByDescending(c => c.tris).Take(40))
                            sb.Append($"\n  piece tris={tris} c={cb.center:F3} s={cb.size:F3}");
                }
                foreach (SkinnedMeshRenderer smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                {
                    Mesh m = smr.sharedMesh;
                    if (m == null) continue;
                    var baked = new Mesh();
                    smr.BakeMesh(baked, true);
                    Bounds b = WorldBounds(smr.transform, baked.vertices);
                    sb.Append($"\n[skinned {smr.name} mesh={m.name} v={m.vertexCount} sub={m.subMeshCount} blend={m.blendShapeCount} bones={smr.bones.Length}({string.Join(",", smr.bones.Where(x => x != null).Select(x => x.name))}) root={(smr.rootBone != null ? smr.rootBone.name : "-")} b.c={b.center:F3} b.s={b.size:F3}]");
                    for (int i = 0; i < m.blendShapeCount; i++) sb.Append($" shape{i}={m.GetBlendShapeName(i)}({m.GetBlendShapeFrameCount(i)})");
                    if (p.Length > 1 && smr.name == p[1].Trim())
                    {
                        // 뼈별 정점 수 (가장 큰 무게)
                        var count = new Dictionary<int, int>();
                        foreach (BoneWeight w in m.boneWeights) count[w.boneIndex0] = count.TryGetValue(w.boneIndex0, out int c) ? c + 1 : 1;
                        foreach (var kv in count) sb.Append($"\n  bone {(kv.Key < smr.bones.Length && smr.bones[kv.Key] != null ? smr.bones[kv.Key].name : "?")}: {kv.Value} verts");
                        foreach ((Bounds cb, int tris) in Components(smr.transform, baked).OrderByDescending(c => c.tris).Take(40))
                            sb.Append($"\n  piece tris={tris} c={cb.center:F3} s={cb.size:F3}");
                    }
                    Object.DestroyImmediate(baked);
                }
                foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                    if (t.GetComponent<Renderer>() == null) sb.Append($"\n  node {t.name} pos={go.transform.InverseTransformPoint(t.position):F3} parent={(t.parent != null ? t.parent.name : "-")}");
                return sb.ToString();
            }
            finally { Object.DestroyImmediate(go); }
        }

        // 진단: 블렌드 셰이프별로 움직이는 정점 수·평균/최대 이동(루트 기준 m)·움직이는 정점의 바운즈
        // invoke L4D.EditorTools.CharacterModelFactory.ProbeBlend "프리팹경로,렌더러"
        public static string ProbeBlend(string arg)
        {
            string[] p = (arg ?? "").Split(',');
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(p[0].Trim());
            if (src == null || p.Length < 2) return "usage: 프리팹,렌더러";
            GameObject go = Object.Instantiate(src);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                SkinnedMeshRenderer smr = go.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => r.name == p[1].Trim());
                if (smr == null || smr.sharedMesh == null) return "no renderer";
                Mesh m = smr.sharedMesh;
                Transform t = smr.transform;
                Vector3[] v = m.vertices, dv = new Vector3[m.vertexCount], dn = new Vector3[m.vertexCount], dt = new Vector3[m.vertexCount];
                var sb = new StringBuilder();
                for (int s = 0; s < m.blendShapeCount; s++)
                {
                    m.GetBlendShapeFrameVertices(s, m.GetBlendShapeFrameCount(s) - 1, dv, dn, dt);
                    int moved = 0;
                    Vector3 sum = Vector3.zero, max = Vector3.zero;
                    var pts = new List<Vector3>();
                    for (int i = 0; i < dv.Length; i++)
                    {
                        Vector3 w = t.TransformVector(dv[i]);
                        if (w.sqrMagnitude < 1e-8f) continue;
                        moved++;
                        sum += w;
                        if (w.sqrMagnitude > max.sqrMagnitude) max = w;
                        pts.Add(t.TransformPoint(v[i]));
                    }
                    Bounds b = pts.Count > 0 ? WorldBounds(go.transform, pts) : default;
                    sb.Append($"\n{m.GetBlendShapeName(s)} w={m.GetBlendShapeFrameWeight(s, m.GetBlendShapeFrameCount(s) - 1)} moved={moved} mean={(moved > 0 ? sum / moved : Vector3.zero):F4} max={max:F4} movedBounds c={b.center:F3} s={b.size:F3}");
                }
                return sb.ToString();
            }
            finally { Object.DestroyImmediate(go); }
        }

        static Bounds WorldBounds(Transform t, IEnumerable<Vector3> verts)
        {
            bool any = false;
            Bounds b = default;
            foreach (Vector3 v in verts)
            {
                Vector3 w = t.TransformPoint(v);
                if (!any) { b = new Bounds(w, Vector3.zero); any = true; }
                else b.Encapsulate(w);
            }
            return b;
        }

        // 메시의 연결된 덩어리 (같은 위치 정점을 하나로 보고 삼각형으로 이어진 것) → 루트 기준 바운즈 + 삼각형 수
        static List<(Bounds b, int tris)> Components(Transform t, Mesh m)
        {
            List<int[]> pieces = ComponentTriangles(m);
            Vector3[] v = m.vertices;
            var list = new List<(Bounds, int)>();
            foreach (int[] tri in pieces)
                list.Add((WorldBounds(t, tri.Select(i => v[i])), tri.Length / 3));
            return list;
        }

        // 덩어리별 삼각형 정점 번호 (모든 서브메시)
        static List<int[]> ComponentTriangles(Mesh m)
        {
            Vector3[] v = m.vertices;
            var weld = new Dictionary<Vector3Int, int>();
            var id = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var k = new Vector3Int(Mathf.RoundToInt(v[i].x * 1e5f), Mathf.RoundToInt(v[i].y * 1e5f), Mathf.RoundToInt(v[i].z * 1e5f));
                if (!weld.TryGetValue(k, out int w)) { w = weld.Count; weld[k] = w; }
                id[i] = w;
            }
            var parent = Enumerable.Range(0, weld.Count).ToArray();
            int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            var all = new List<int>();
            for (int s = 0; s < m.subMeshCount; s++) all.AddRange(m.GetTriangles(s));
            for (int i = 0; i < all.Count; i += 3) { Union(id[all[i]], id[all[i + 1]]); Union(id[all[i]], id[all[i + 2]]); }
            var groups = new Dictionary<int, List<int>>();
            for (int i = 0; i < all.Count; i += 3)
            {
                int r = Find(id[all[i]]);
                if (!groups.TryGetValue(r, out List<int> g)) groups[r] = g = new List<int>();
                g.Add(all[i]); g.Add(all[i + 1]); g.Add(all[i + 2]);
            }
            return groups.Values.Select(g => g.ToArray()).ToList();
        }
    }
}
