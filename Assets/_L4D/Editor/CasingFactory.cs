using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 탄피 (2026-10-11, 사용자 요청 "총을 쏘면 탄피를 떨어뜨리게"): CasingSystem 이 메시 파티클로 쓰는 메시·머티리얼 + 총마다 배출구.
    //   메시 = 가운데 원점·길이 축 z·길이 1 로 맞춘 사본 (파티클 크기 = 실제 길이 → 충돌 구도 맞는 크기):
    //     권총 9mm = ENH G19X 의 9mm_casing.fbx · 소총 6.5mm = GSR 의 6-5casing.fbx (없으면 황동 원통) · 산탄 = 코드로 만든 원통(빨간 몸통 + 황동 바닥, 2픽셀 텍스처)
    //   머티리얼 = URP Particles/Lit (메시 파티클 GPU 인스턴싱): 황동(금속) / 산탄(텍스처)
    //   배출구 = 총 모델 표면에서 매 빌드 계산 (WeaponData.ejectPos/ejectEuler — 오른쪽 면, TKB-19 는 아래로) — 규칙이라 덮어쓴다
    public static class CasingFactory
    {
        const string PistolFbx = "Assets/ENH_DLC/G19Xverka/9mm_casing.fbx";
        const string RifleFbx = "Assets/ENH_DLC/GSRGAC_VerKa/6-5casing.fbx";
        const string Dir = Generated + "/Casings";

        public static void BuildAll(GameDatabase db)
        {
            EnsureFolder(Dir);
            Material brass = CasingMat("Casing_Brass", new Color(0.78f, 0.6f, 0.27f), 0.85f, 0.72f, null);
            Material shell = CasingMat("Casing_Shell", Color.white, 0.1f, 0.45f, ShellTexture());
            var meshes = new Mesh[4];
            var mats = new Material[4];
            var sizes = new Vector2[4];

            meshes[1] = FromFbx(PistolFbx, "Casing_Pistol", out Vector2 ps) ?? Cylinder("Casing_Pistol", 0.26f, 1f);
            sizes[1] = meshes[1] != null && ps.x > 0f ? ps : new Vector2(0.019f, 0.0099f);
            mats[1] = brass;
            meshes[2] = FromFbx(RifleFbx, "Casing_Rifle", out Vector2 rs) ?? Cylinder("Casing_Rifle", 0.13f, 1f);
            sizes[2] = rs.x > 0f ? rs : new Vector2(0.048f, 0.012f);
            mats[2] = brass;
            meshes[3] = Cylinder("Casing_Shell", 0.15f, 0.23f);
            sizes[3] = new Vector2(0.07f, 0.021f);
            mats[3] = shell;
            db.casingMeshes = meshes;
            db.casingMaterials = mats;
            db.casingSizes = sizes;
            EditorUtility.SetDirty(db);

            ApplyEjection(db);
        }

        // 이미 만든 무기 에셋·DB 에 탄피만 넣기: invoke L4D.EditorTools.CasingFactory.BuildNow
        public static string BuildNow()
        {
            GameDatabase db = AssetDatabase.LoadAssetAtPath<GameDatabase>(Root + "/Resources/L4DDatabase.asset");
            if (db == null) return "no database";
            BuildAll(db);
            AssetDatabase.SaveAssets();
            var sb = new System.Text.StringBuilder("casings:");
            for (int i = 1; i < 4; i++) sb.Append($" {(CasingType)i}={(db.casingMeshes[i] != null ? db.casingMeshes[i].vertexCount + "v" : "-")} {db.casingSizes[i].x * 1000f:0}x{db.casingSizes[i].y * 1000f:0}mm");
            foreach (WeaponData d in Guns(db))
                sb.Append($" | {d.name} {d.casing} pos={d.ejectPos:F3} rot={d.ejectEuler:F0} delay={d.ejectDelay:0.00}{(d.ejectOnCycle ? " cycle" : "")} x{d.casingScale:0.00}");
            return sb.ToString();
        }

        static IEnumerable<WeaponData> Guns(GameDatabase db)
        {
            foreach (WeaponData d in new[] { db.pistol, db.smg, db.assaultRifle, db.pumpShotgun, db.huntingRifle, db.vector })
                if (d != null) yield return d;
        }

        // ---------------- 배출구 ----------------

        // z = 총 길이 방향 자리, y = 높이 (오른쪽 면 모드) — x 는 그 자리 단면의 오른쪽 끝. down = 아래로 배출 (그 자리 단면의 아래 끝)
        static void ApplyEjection(GameDatabase db)
        {
            Eject(db.pistol, CasingType.Pistol, 0.075f, 0.012f, tilt: 40f);            // 슬라이드 오른쪽 위 배출구
            Eject(db.smg, CasingType.Pistol, 0.16f, 0f, down: true);                     // TKB-19 (위 탄창 불펍) = 아래로
            Eject(db.assaultRifle, CasingType.Rifle, 0.40f, 0.012f, tilt: 15f);          // 탄창 위 오른쪽
            Eject(db.pumpShotgun, CasingType.Shell, 0.32f, 0.005f, tilt: 25f, delay: 0.4f, onCycle: true); // 펌프를 당길 때
            Eject(db.huntingRifle, CasingType.Rifle, 0.34f, 0.012f, tilt: 20f, scale: 1.15f);
            Eject(db.vector, CasingType.Pistol, 0.37f, 0.005f, tilt: 20f, scale: 1.2f);  // .45 ACP
            foreach (WeaponData d in new[] { db.fireAxe, db.baseballBat, db.machete })
                if (d != null && d.casing != CasingType.None)
                {
                    d.casing = CasingType.None;
                    EditorUtility.SetDirty(d);
                }
        }

        static void Eject(WeaponData d, CasingType type, float z, float y, float tilt = 0f, bool down = false, float delay = 0f, bool onCycle = false, float scale = 1f)
        {
            if (d == null) return;
            List<Vector3> verts = ModelVertices(d.modelPrefab);
            if (down)
            {
                float minY = float.MaxValue;
                foreach (Vector3 v in verts)
                    if (Mathf.Abs(v.z - z) < 0.03f && Mathf.Abs(v.x) < 0.02f) minY = Mathf.Min(minY, v.y);
                d.ejectPos = new Vector3(0f, minY < float.MaxValue ? minY - 0.004f : -0.04f, z);
                d.ejectEuler = new Vector3(0f, 0f, -90f); // 로컬 +x → 아래
            }
            else
            {
                float maxX = float.MinValue;
                foreach (Vector3 v in verts)
                    if (Mathf.Abs(v.z - z) < 0.03f && Mathf.Abs(v.y - y) < 0.025f) maxX = Mathf.Max(maxX, v.x);
                d.ejectPos = new Vector3(maxX > float.MinValue ? maxX + 0.004f : 0.02f, y, z);
                d.ejectEuler = new Vector3(0f, 0f, tilt); // +x(오른쪽)를 위로 tilt 만큼
            }
            d.casing = type;
            d.ejectDelay = delay;
            d.ejectOnCycle = onCycle;
            d.casingScale = scale;
            EditorUtility.SetDirty(d);
        }

        // 총 모델의 정점 (모델 루트 로컬, 스킨드 메시는 지금 자세로 구워서)
        static List<Vector3> ModelVertices(GameObject prefab)
        {
            var list = new List<Vector3>();
            if (prefab == null) return list;
            GameObject go = Object.Instantiate(prefab);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                Transform root = go.transform;
                foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(false))
                {
                    Mesh m = mf.sharedMesh;
                    if (m == null || !m.isReadable && !Application.isEditor) continue;
                    Matrix4x4 mat = root.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    foreach (Vector3 v in m.vertices) list.Add(mat.MultiplyPoint3x4(v));
                }
                foreach (SkinnedMeshRenderer smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(false))
                {
                    if (smr.sharedMesh == null) continue;
                    var baked = new Mesh();
                    smr.BakeMesh(baked, true);
                    Matrix4x4 mat = root.worldToLocalMatrix * Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                    foreach (Vector3 v in baked.vertices) list.Add(mat.MultiplyPoint3x4(v));
                    Object.DestroyImmediate(baked);
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
            return list;
        }

        // ---------------- 메시 ----------------

        // FBX 의 메시들을 합쳐 가운데 원점·길이 축 z·길이 1 로 (size = 실제 길이·지름)
        static Mesh FromFbx(string path, string name, out Vector2 size)
        {
            size = Vector2.zero;
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (src == null) return null;
            var pos = new List<Vector3>();
            var nor = new List<Vector3>();
            var uv = new List<Vector2>();
            var tri = new List<int>();
            GameObject go = Object.Instantiate(src);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                foreach (MeshFilter mf in go.GetComponentsInChildren<MeshFilter>(true))
                {
                    Mesh m = mf.sharedMesh;
                    if (m == null) continue;
                    int start = pos.Count;
                    Matrix4x4 mat = go.transform.worldToLocalMatrix * mf.transform.localToWorldMatrix;
                    Vector3[] mv = m.vertices, mn = m.normals;
                    Vector2[] mu = m.uv;
                    for (int i = 0; i < mv.Length; i++)
                    {
                        pos.Add(mat.MultiplyPoint3x4(mv[i]));
                        nor.Add(i < mn.Length ? mat.MultiplyVector(mn[i]).normalized : Vector3.up);
                        uv.Add(i < mu.Length ? mu[i] : Vector2.zero);
                    }
                    foreach (int t in m.triangles) tri.Add(start + t);
                }
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
            if (pos.Count == 0) return null;
            var b = new Bounds(pos[0], Vector3.zero);
            foreach (Vector3 p in pos) b.Encapsulate(p);
            // 길이 축이 z 가 아니면 z 로 돌린다
            Quaternion orient = Quaternion.identity;
            if (b.size.x > b.size.z && b.size.x >= b.size.y) orient = Quaternion.Euler(0f, -90f, 0f);
            else if (b.size.y > b.size.z && b.size.y > b.size.x) orient = Quaternion.Euler(90f, 0f, 0f);
            float length = Mathf.Max(b.size.x, Mathf.Max(b.size.y, b.size.z));
            float diameter = length == b.size.z ? Mathf.Max(b.size.x, b.size.y) : length == b.size.x ? Mathf.Max(b.size.y, b.size.z) : Mathf.Max(b.size.x, b.size.z);
            if (length < 1e-5f) return null;
            for (int i = 0; i < pos.Count; i++)
            {
                pos[i] = orient * ((pos[i] - b.center) / length);
                nor[i] = orient * nor[i];
            }
            size = new Vector2(length, diameter);
            var mesh = new Mesh { name = name };
            mesh.SetVertices(pos);
            mesh.SetNormals(nor);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            return Save(mesh, name);
        }

        // 원통 탄피 (길이 1, z -0.5..0.5): 바닥 쪽 brassFraction 만큼 황동(텍스처 v 0.25), 나머지 = 몸통(v 0.75), 바닥 테두리 조금 굵게
        static Mesh Cylinder(string name, float radius, float brassFraction)
        {
            const int seg = 14;
            var pos = new List<Vector3>();
            var nor = new List<Vector3>();
            var uv = new List<Vector2>();
            var tri = new List<int>();
            float zSplit = -0.5f + brassFraction;
            void Ring(float z0, float z1, float r0, float r1, float v)
            {
                int start = pos.Count;
                for (int i = 0; i <= seg; i++)
                {
                    float a = i / (float)seg * Mathf.PI * 2f;
                    var n = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                    pos.Add(new Vector3(n.x * r0, n.y * r0, z0));
                    pos.Add(new Vector3(n.x * r1, n.y * r1, z1));
                    nor.Add(n);
                    nor.Add(n);
                    uv.Add(new Vector2(i / (float)seg, v));
                    uv.Add(new Vector2(i / (float)seg, v));
                }
                for (int i = 0; i < seg; i++)
                {
                    int a = start + i * 2;
                    tri.AddRange(new[] { a, a + 2, a + 1, a + 1, a + 2, a + 3 });
                }
            }
            void Cap(float z, float r, float v, bool front)
            {
                int c = pos.Count;
                Vector3 n = front ? Vector3.forward : Vector3.back;
                pos.Add(new Vector3(0f, 0f, z));
                nor.Add(n);
                uv.Add(new Vector2(0.5f, v));
                for (int i = 0; i <= seg; i++)
                {
                    float a = i / (float)seg * Mathf.PI * 2f;
                    pos.Add(new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, z));
                    nor.Add(n);
                    uv.Add(new Vector2(0.5f, v));
                }
                for (int i = 0; i < seg; i++)
                {
                    if (front) tri.AddRange(new[] { c, c + 1 + i, c + 2 + i });
                    else tri.AddRange(new[] { c, c + 2 + i, c + 1 + i });
                }
            }
            float rim = radius * 1.08f;
            Ring(-0.5f, -0.47f, rim, rim, 0.25f);                       // 바닥 테두리
            Ring(-0.47f, Mathf.Min(zSplit, 0.5f), radius, radius, 0.25f); // 황동
            if (zSplit < 0.5f) Ring(zSplit, 0.5f, radius, radius, 0.75f); // 몸통
            Cap(-0.5f, rim, 0.25f, false);
            Cap(0.5f, radius, zSplit < 0.5f ? 0.75f : 0.25f, true);
            var mesh = new Mesh { name = name };
            mesh.SetVertices(pos);
            mesh.SetNormals(nor);
            mesh.SetUVs(0, uv);
            mesh.SetTriangles(tri, 0);
            mesh.RecalculateBounds();
            return Save(mesh, name);
        }

        // 같은 경로가 있으면 그 에셋을 고쳐 GUID 를 유지한다
        static Mesh Save(Mesh mesh, string name)
        {
            string path = $"{Dir}/{name}.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing == null)
            {
                AssetDatabase.CreateAsset(mesh, path);
                return mesh;
            }
            existing.Clear();
            existing.SetVertices(mesh.vertices);
            existing.SetNormals(mesh.normals);
            existing.SetUVs(0, mesh.uv);
            existing.SetTriangles(mesh.triangles, 0);
            existing.RecalculateBounds();
            EditorUtility.SetDirty(existing);
            Object.DestroyImmediate(mesh);
            return existing;
        }

        // ---------------- 머티리얼 ----------------

        // 2픽셀 텍스처: 아래 = 황동, 위 = 빨간 플라스틱 (산탄)
        static Texture2D ShellTexture()
        {
            string path = $"{Dir}/Casing_Shell.png";
            if (!File.Exists(path))
            {
                var tex = new Texture2D(1, 2, TextureFormat.RGBA32, false);
                tex.SetPixel(0, 0, new Color(0.8f, 0.62f, 0.28f));
                tex.SetPixel(0, 1, new Color(0.62f, 0.08f, 0.06f));
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                imp.filterMode = FilterMode.Point;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.mipmapEnabled = false;
                imp.textureCompression = TextureImporterCompression.Uncompressed;
                imp.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Material CasingMat(string name, Color color, float metallic, float smoothness, Texture2D tex)
        {
            string path = $"{Dir}/{name}.mat";
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Lit");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Lit");
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.shader = shader;
            mat.SetColor("_BaseColor", color);
            if (tex != null) mat.SetTexture("_BaseMap", tex);
            mat.SetFloat("_Metallic", metallic);
            mat.SetFloat("_Smoothness", smoothness);
            mat.enableInstancing = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
