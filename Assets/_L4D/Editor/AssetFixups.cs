using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace L4D.EditorTools
{
    // 외부 모델 에셋의 콘솔 오류 수리 (원래 VRChat 빌드 도구가 채워 주던 것들)
    public static class AssetFixups
    {
        // 전이 조건이 쓰는데 목록에 없는 애니메이터 파라미터를 조건 종류로 타입을 추정해 추가
        // ("Transition ... uses parameter 'x' which does not exist in controller")
        // invoke L4D.EditorTools.AssetFixups.AnimatorParameters "폴더;폴더"
        public static string AnimatorParameters(string folders)
        {
            var log = new List<string>();
            foreach (string g in AssetDatabase.FindAssets("t:AnimatorController", folders.Split(';')))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                var ac = AssetDatabase.LoadAssetAtPath<AnimatorController>(path);
                if (ac == null) continue;
                var have = new HashSet<string>(ac.parameters.Select(p => p.name));
                var need = new Dictionary<string, AnimatorControllerParameterType>();
                foreach (AnimatorControllerLayer layer in ac.layers)
                    foreach (AnimatorTransitionBase t in Transitions(layer.stateMachine))
                        foreach (AnimatorCondition c in t.conditions)
                            if (!have.Contains(c.parameter) && !need.ContainsKey(c.parameter))
                                need[c.parameter] = c.mode switch
                                {
                                    AnimatorConditionMode.If or AnimatorConditionMode.IfNot => AnimatorControllerParameterType.Bool,
                                    AnimatorConditionMode.Equals or AnimatorConditionMode.NotEqual => AnimatorControllerParameterType.Int,
                                    _ => AnimatorControllerParameterType.Float,
                                };
                if (need.Count == 0) continue;
                foreach (var kv in need) ac.AddParameter(kv.Key, kv.Value);
                EditorUtility.SetDirty(ac);
                log.Add($"{path}: " + string.Join(", ", need.Select(kv => $"{kv.Key}({kv.Value})")));
            }
            AssetDatabase.SaveAssets();
            return log.Count == 0 ? "빠진 파라미터 없음" : string.Join("\n", log);
        }

        static IEnumerable<AnimatorTransitionBase> Transitions(AnimatorStateMachine sm)
        {
            foreach (var t in sm.anyStateTransitions) yield return t;
            foreach (var t in sm.entryTransitions) yield return t;
            foreach (ChildAnimatorState s in sm.states)
                foreach (var t in s.state.transitions) yield return t;
            foreach (ChildAnimatorStateMachine c in sm.stateMachines)
            {
                foreach (var t in sm.GetStateMachineTransitions(c.stateMachine)) yield return t;
                foreach (var t in Transitions(c.stateMachine)) yield return t;
            }
        }

        // 바깥 프리팹 안에 중첩된 특정 프리팹 인스턴스를 통째로 뺀다 (VRChat 도구 프리팹 등)
        // invoke L4D.EditorTools.AssetFixups.RemoveNested "바깥.prefab,중첩.prefab"
        public static string RemoveNested(string arg)
        {
            string[] p = arg.Split(',');
            string outer = p[0].Trim(), nested = p[1].Trim();
            GameObject root = PrefabUtility.LoadPrefabContents(outer);
            int n = 0;
            try
            {
                foreach (Transform t in root.GetComponentsInChildren<Transform>(true).ToArray())
                {
                    if (t == null || !PrefabUtility.IsOutermostPrefabInstanceRoot(t.gameObject)) continue;
                    if (PrefabUtility.GetPrefabAssetPathOfNearestInstanceRoot(t.gameObject) != nested) continue;
                    Object.DestroyImmediate(t.gameObject);
                    n++;
                }
                if (n > 0) PrefabUtility.SaveAsPrefabAsset(root, outer);
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
            return $"{outer}: {nested} 인스턴스 {n}개 제거";
        }

        // 메시 모드 파티클이 서브메시 여러 개짜리 메시를 쓰면 매번 오류 → 서브메시를 하나로 합친 사본을 만들어 바꿔 끼운다
        // invoke L4D.EditorTools.AssetFixups.ParticleMeshes "폴더;폴더"
        public static string ParticleMeshes(string folders)
        {
            var merged = new Dictionary<Mesh, Mesh>();
            var log = new List<string>();
            // 중첩 원본(총 프리팹)부터 고치도록 짧은 경로 순
            var prefabs = AssetDatabase.FindAssets("t:Prefab", folders.Split(';')).Select(AssetDatabase.GUIDToAssetPath)
                .OrderBy(p => File.ReadAllText(p).Split("m_SourcePrefab").Length).ToList();
            foreach (string path in prefabs)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (asset == null || !asset.GetComponentsInChildren<ParticleSystemRenderer>(true).Any(NeedsFix)) continue;
                GameObject root = PrefabUtility.LoadPrefabContents(path);
                int n = 0;
                try
                {
                    foreach (ParticleSystemRenderer r in root.GetComponentsInChildren<ParticleSystemRenderer>(true))
                    {
                        if (!NeedsFix(r)) continue;
                        var meshes = new Mesh[r.meshCount];
                        r.GetMeshes(meshes);
                        for (int i = 0; i < meshes.Length; i++)
                            if (meshes[i] != null && meshes[i].subMeshCount > 1) meshes[i] = Merge(meshes[i], merged);
                        r.SetMeshes(meshes);
                        n++;
                    }
                    if (n > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                finally { PrefabUtility.UnloadPrefabContents(root); }
                if (n > 0) log.Add($"{path}: {n}");
            }
            return log.Count == 0 ? "고칠 파티클 없음" : string.Join("\n", log);
        }

        static bool NeedsFix(ParticleSystemRenderer r)
        {
            if (r.renderMode != ParticleSystemRenderMode.Mesh) return false;
            var meshes = new Mesh[r.meshCount];
            r.GetMeshes(meshes);
            return meshes.Any(m => m != null && m.subMeshCount > 1);
        }

        static Mesh Merge(Mesh src, Dictionary<Mesh, Mesh> cache)
        {
            if (cache.TryGetValue(src, out Mesh done)) return done;
            string dir = Path.GetDirectoryName(AssetDatabase.GetAssetPath(src)).Replace('\\', '/');
            string path = $"{dir}/{src.name}_ParticleMesh.asset";
            var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null) return cache[src] = existing;

            var m = new Mesh { name = src.name + "_ParticleMesh", indexFormat = src.indexFormat };
            m.vertices = src.vertices;
            m.normals = src.normals;
            m.tangents = src.tangents;
            m.colors32 = src.colors32;
            m.uv = src.uv;
            m.uv2 = src.uv2;
            var tris = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++) tris.AddRange(src.GetTriangles(s));
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            AssetDatabase.CreateAsset(m, path);
            return cache[src] = m;
        }
    }
}
