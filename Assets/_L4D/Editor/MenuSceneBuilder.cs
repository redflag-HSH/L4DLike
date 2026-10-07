using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 메인 메뉴 씬(L4D_Menu, 빌드 순서 0)과 개발용 Windows 플레이어 빌드.
    public static class MenuSceneBuilder
    {
        [MenuItem("L4DLike/Build Menu Scene", priority = 3)]
        public static void BuildMenu()
        {
            L4DSceneBuilder.SetupProject();
            EnsureFolder(SceneDir);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // 데이터베이스(네트워크 프리팹 포함)가 없으면 만든다
            GameDatabase db = AssetDatabase.LoadAssetAtPath<GameDatabase>(Root + "/Resources/L4DDatabase.asset");
            if (db == null || db.networkManager == null)
            {
                db = WeaponFactory.BuildAll();
                InfectedFactory.BuildAll(db);
                HumanFactory.BuildAll(db);
                NetBuildUtil.BuildAll(db);
                AudioFactory.BuildAll(db);
            }

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.08f, 0.09f, 0.1f);
            camGo.AddComponent<UniversalAdditionalCameraData>();
            camGo.AddComponent<AudioListener>();
            new GameObject("MainMenu").AddComponent<MainMenu>();

            EditorSceneManager.SaveScene(scene, L4DSceneBuilder.MenuPath);
            L4DSceneBuilder.UpdateBuildSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] Scene built: " + L4DSceneBuilder.MenuPath);
        }

        public const string PlayerPath = "Builds/Windows/L4DLike.exe";

        // 개발 빌드 (DEBUG 정의 → DevTools/PlayerBridge 포함). 멀티 테스트의 두 번째 클라이언트용
        [MenuItem("L4DLike/Build Player (Windows Dev)", priority = 20)]
        public static void BuildPlayer()
        {
            L4DSceneBuilder.UpdateBuildSettings();
            var scenes = new System.Collections.Generic.List<string>();
            foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
                if (s.enabled) scenes.Add(s.path);
            var options = new BuildPlayerOptions
            {
                scenes = scenes.ToArray(),
                locationPathName = PlayerPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development,
            };
            BuildReport report = BuildPipeline.BuildPlayer(options);
            BuildSummary sum = report.summary;
            string msg = $"[L4D] Player build {sum.result}: {sum.outputPath} ({sum.totalSize / (1024 * 1024)}MB, {sum.totalTime.TotalSeconds:F0}s, errors={sum.totalErrors})";
            if (sum.result == BuildResult.Succeeded) Debug.Log(msg);
            else Debug.LogError(msg);
        }
    }
}
