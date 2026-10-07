using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 외부 모델 에셋의 머티리얼 진단 (셰이더 종류, URP 가 아니라 분홍으로 나올 것, FBX 의 끊긴 머티리얼 연결)
    public static class MaterialAudit
    {
        // invoke L4D.EditorTools.MaterialAudit.Report "폴더|프리팹|씬;..." → Temp/MaterialAudit.txt
        // 대상이 의존하는 모든 머티리얼(.mat 와 .asset/.fbx 안의 하위 머티리얼 포함)을 셰이더별로 묶는다
        public static string Report(string targets)
        {
            var mats = new Dictionary<Material, string>();
            foreach (string path in Expand(targets))
                foreach (string dep in AssetDatabase.GetDependencies(path, true))
                    foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(dep))
                        if (o is Material m && !mats.ContainsKey(m)) mats[m] = dep;

            var sb = new StringBuilder();
            int bad = 0;
            foreach (var g in mats.GroupBy(kv => ShaderLabel(kv.Key)).OrderBy(g => g.Key))
            {
                sb.AppendLine($"[{g.Count()}] {g.Key}");
                if (IsUrp(g.First().Key)) continue;
                bad += g.Count();
                foreach (var kv in g) sb.AppendLine($"    {kv.Value}{(kv.Value.EndsWith(".mat") ? "" : " :: " + kv.Key.name)}");
            }
            string outPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp/MaterialAudit.txt");
            File.WriteAllText(outPath, sb.ToString());
            return $"머티리얼 {mats.Count}, URP 아님 {bad} → {outPath}";
        }

        // FBX 의 머티리얼 연결(externalObjects) 중 대상이 없는 것 + 모델 렌더러의 빈/분홍 슬롯
        public static string MissingSlots(string targets)
        {
            var sb = new StringBuilder();
            foreach (string path in Expand(targets))
            {
                if (!(AssetImporter.GetAtPath(path) is ModelImporter mi)) continue;
                var broken = new List<string>();
                foreach (var kv in mi.GetExternalObjectMap())
                    if (kv.Key.type == typeof(Material) && kv.Value == null) broken.Add(kv.Key.name);
                var used = new HashSet<string>();
                var model = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                var badSlots = new List<string>();
                if (model != null)
                    foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                        foreach (Material m in r.sharedMaterials)
                        {
                            if (m == null) { badSlots.Add($"{r.name}:null"); continue; }
                            used.Add(m.name);
                            if (!IsUrp(m)) badSlots.Add($"{r.name}:{m.name}({ShaderLabel(m)})");
                        }
                if (broken.Count == 0 && badSlots.Count == 0) continue;
                sb.AppendLine(path);
                if (broken.Count > 0) sb.AppendLine("    끊긴 연결: " + string.Join(", ", broken));
                if (badSlots.Count > 0) sb.AppendLine("    문제 슬롯: " + string.Join(", ", badSlots));
            }
            return sb.Length == 0 ? "문제 없음" : sb.ToString();
        }

        // 메시 모드 파티클이 서브메시가 여러 개인 메시를 쓰는 곳 ("Particle system meshes will only work with exactly one sub mesh")
        public static string ParticleMeshes(string targets)
        {
            var sb = new StringBuilder();
            foreach (string path in Expand(targets))
            {
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (go == null) continue;
                foreach (ParticleSystemRenderer r in go.GetComponentsInChildren<ParticleSystemRenderer>(true))
                {
                    if (r.renderMode != ParticleSystemRenderMode.Mesh) continue;
                    var meshes = new Mesh[r.meshCount];
                    r.GetMeshes(meshes);
                    foreach (Mesh m in meshes)
                        if (m != null && m.subMeshCount != 1)
                            sb.AppendLine($"{path} :: {GetPath(r.transform)} → {m.name} ({AssetDatabase.GetAssetPath(m)}) 서브메시 {m.subMeshCount}");
                }
            }
            return sb.Length == 0 ? "없음" : sb.ToString();
        }

        static string GetPath(Transform t) => t.parent == null ? t.name : GetPath(t.parent) + "/" + t.name;

        // 계층 덤프: invoke L4D.EditorTools.MaterialAudit.Dump "프리팹|씬 경로[,하위 오브젝트 이름][,최대 깊이]" → Temp/Dump.txt
        public static string Dump(string arg)
        {
            string[] p = arg.Split(',');
            string path = p[0].Trim();
            string start = p.Length > 1 && p[1].Trim().Length > 0 ? p[1].Trim() : null;
            int maxDepth = p.Length > 2 ? int.Parse(p[2].Trim()) : 99;
            var sb = new StringBuilder();
            UnityEngine.SceneManagement.Scene scene = default;
            bool opened = false;
            var roots = new List<GameObject>();
            if (path.EndsWith(".unity"))
            {
                scene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(path);
                if (!scene.IsValid() || !scene.isLoaded)
                {
                    scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Additive);
                    opened = true;
                }
                roots.AddRange(scene.GetRootGameObjects());
            }
            else roots.Add(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            try
            {
                foreach (GameObject r in roots)
                {
                    Transform from = r.transform;
                    if (start != null)
                    {
                        from = r.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == start);
                        if (from == null) continue;
                    }
                    DumpRec(from, 0, maxDepth, sb);
                }
            }
            finally { if (opened) UnityEditor.SceneManagement.EditorSceneManager.CloseScene(scene, true); }
            string outPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp/Dump.txt");
            File.WriteAllText(outPath, sb.ToString());
            return $"{sb.ToString().Split('\n').Length} 줄 → {outPath}";
        }

        static void DumpRec(Transform t, int depth, int maxDepth, StringBuilder sb)
        {
            var comps = t.GetComponents<Component>().Where(c => c != null && !(c is Transform)).Select(c =>
            {
                string n = c.GetType().Name;
                if (c is Renderer r) n += "[" + string.Join(",", r.sharedMaterials.Select(m => m != null ? m.name : "null")) + "]";
                if (c is SkinnedMeshRenderer smr && smr.sharedMesh != null) n += "{" + smr.sharedMesh.name + "}";
                if (c is MeshFilter mf && mf.sharedMesh != null) n += "{" + mf.sharedMesh.name + "}";
                return n;
            });
            sb.AppendLine($"{new string(' ', depth * 2)}{(t.gameObject.activeSelf ? "" : "(off) ")}{t.name}  p{Fmt(t.localPosition)} r{Fmt(t.localEulerAngles)} s{Fmt(t.localScale)}  {string.Join(" ", comps)}");
            if (depth >= maxDepth) return;
            foreach (Transform c in t) DumpRec(c, depth + 1, maxDepth, sb);
        }

        static string Fmt(Vector3 v) => $"({v.x:0.###},{v.y:0.###},{v.z:0.###})";

        // invoke L4D.EditorTools.MaterialAudit.Remap "모델경로,머티리얼이름,대상.mat"
        public static string Remap(string arg)
        {
            string[] p = arg.Split(',');
            if (!(AssetImporter.GetAtPath(p[0].Trim()) is ModelImporter mi)) return "모델 아님";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(p[2].Trim());
            if (mat == null) return "머티리얼 없음";
            mi.AddRemap(new AssetImporter.SourceAssetIdentifier(typeof(Material), p[1].Trim()), mat);
            mi.SaveAndReimport();
            return $"ok {p[1].Trim()} → {p[2].Trim()}";
        }

        public static bool IsUrp(Material m) =>
            m.shader != null && (m.shader.name.StartsWith("Universal Render Pipeline/") || m.shader.name.StartsWith("Skybox/") ||
                                 m.shader.name.StartsWith("Shader Graphs/") || m.shader.name.StartsWith("Sprites/") || m.shader.name.StartsWith("UI/"));

        static string ShaderLabel(Material m)
        {
            if (m.shader == null) return "(셰이더 없음)";
            if (m.shader.name == "Hidden/InternalErrorShader")
            {
                var so = new SerializedObject(m);
                // 셰이더 파일이 없으면 저장된 속성으로 짐작
                string props = string.Join(" ", Enumerable.Range(0, so.FindProperty("m_SavedProperties.m_Floats").arraySize)
                    .Select(i => so.FindProperty("m_SavedProperties.m_Floats").GetArrayElementAtIndex(i).FindPropertyRelative("first").stringValue));
                if (props.Contains("_lilToonVersion")) return "(없음: lilToon)";
                if (props.Contains("_ShaderOptimizerEnabled")) return "(없음: Poiyomi)";
                if (props.Contains("_MToonVersion")) return "(없음: MToon)";
                if (props.Contains("_utsVersion")) return "(없음: UTS)";
                return "(없음: ?)";
            }
            return m.shader.name;
        }

        static IEnumerable<string> Expand(string targets)
        {
            foreach (string raw in targets.Split(';'))
            {
                string t = raw.Trim().Replace('\\', '/');
                if (t.Length == 0) continue;
                if (AssetDatabase.IsValidFolder(t))
                {
                    foreach (string g in AssetDatabase.FindAssets("t:Prefab t:Scene t:Material t:Model", new[] { t }))
                        yield return AssetDatabase.GUIDToAssetPath(g);
                }
                else yield return t;
            }
        }
    }
}
