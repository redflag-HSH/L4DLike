using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace L4D.EditorTools
{
    // 외부 에셋(VRChat 아바타 등)의 프리팹/씬에서 스크립트가 없는 컴포넌트(VRChat SDK·PhysBone·FaceEmo 등)를 지운다.
    // invoke L4D.EditorTools.MissingScriptCleaner.Clean "폴더;폴더" — 프리팹을 먼저(중첩 프리팹은 원본에서), 그다음 씬
    public static class MissingScriptCleaner
    {
        public static string Clean(string folders)
        {
            string[] roots = folders.Split(';');
            int prefabCount = 0, sceneCount = 0, removed = 0, skipped = 0;
            var report = new List<string>();

            // 프리팹: 중첩 원본이 먼저 정리되도록 몇 번 반복
            var prefabs = new List<string>();
            foreach (string g in AssetDatabase.FindAssets("t:Prefab", roots)) prefabs.Add(AssetDatabase.GUIDToAssetPath(g));
            for (int pass = 0; pass < 3; pass++)
            {
                int passRemoved = 0;
                foreach (string path in prefabs)
                {
                    if (PrefabUtility.GetPrefabAssetType(AssetDatabase.LoadAssetAtPath<GameObject>(path)) == PrefabAssetType.Model) continue;
                    GameObject root = PrefabUtility.LoadPrefabContents(path);
                    int n = 0;
                    try
                    {
                        foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                            n += RemoveFrom(t.gameObject, ref skipped);
                        if (n > 0) PrefabUtility.SaveAsPrefabAsset(root, path);
                    }
                    finally { PrefabUtility.UnloadPrefabContents(root); }
                    if (n > 0) { report.Add($"{path}: {n}"); prefabCount++; passRemoved += n; }
                }
                removed += passRemoved;
                if (passRemoved == 0) break;
            }

            // 씬: 열려 있으면 그 자리에서, 아니면 추가로 열어서 정리 후 저장/닫기
            foreach (string g in AssetDatabase.FindAssets("t:Scene", roots))
            {
                string path = AssetDatabase.GUIDToAssetPath(g);
                Scene scene = SceneManager.GetSceneByPath(path);
                bool wasOpen = scene.IsValid() && scene.isLoaded;
                if (!wasOpen) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                int n = 0;
                foreach (GameObject go in scene.GetRootGameObjects())
                    foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                        n += RemoveFrom(t.gameObject, ref skipped);
                if (n > 0)
                {
                    EditorSceneManager.MarkSceneDirty(scene);
                    EditorSceneManager.SaveScene(scene);
                    report.Add($"{path}: {n}");
                    sceneCount++;
                    removed += n;
                }
                if (!wasOpen) EditorSceneManager.CloseScene(scene, true);
            }

            AssetDatabase.SaveAssets();
            string outPath = Path.Combine(Path.GetDirectoryName(Application.dataPath), "Temp/MissingScriptCleaner.txt");
            File.WriteAllLines(outPath, report);
            return $"없는 스크립트 컴포넌트 {removed}개 제거 (프리팹 {prefabCount}, 씬 {sceneCount}, 프리팹 원본 소속이라 건너뜀 {skipped}) → {outPath}";
        }

        static int RemoveFrom(GameObject go, ref int skipped)
        {
            int missing = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(go);
            if (missing == 0) return 0;
            // 중첩 프리팹 인스턴스의 원본 컴포넌트는 원본 프리팹에서 지운다 (여기서는 추가된 것만 지워짐)
            int removed = GameObjectUtility.RemoveMonoBehavioursWithMissingScript(go);
            skipped += missing - removed;
            return removed;
        }
    }
}
