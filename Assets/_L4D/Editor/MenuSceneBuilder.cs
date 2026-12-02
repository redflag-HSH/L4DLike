using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 시작 화면 = 전진 기지 씬(L4D_Lobby, 빌드 순서 0 — 옛 메인 메뉴 L4D_Menu 를 대체)과 개발용 Windows 플레이어 빌드.
    public static class MenuSceneBuilder
    {
        // 메인 메뉴 = 전진 기지 (옛 L4D_Menu 씬은 지운다 — 메뉴 기능은 기지의 작전 지시·통신 장비·ESC 메뉴로 옮겼다)
        [MenuItem("L4DLike/Build Menu Scene (= 전진 기지)", priority = 3)]
        public static void BuildMenu()
        {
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
            BuildLobby();
            BuildBoot();
            RemoveOldMenuScene();
        }

        // 부트 씬 (L4D_Boot, 빌드 순서 0): 검은 카메라 + BootLoader → 곧바로 전진 기지.
        // 빌드에서 NGO 직렬화기가 첫 씬 로드 뒤에 준비돼, 씬 오브젝트가 Awake 에서 NetworkVariable 을 쓰는 기지를 첫 씬으로 둘 수 없다
        public static void BuildBoot()
        {
            EnsureFolder(SceneDir);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            camGo.AddComponent<UniversalAdditionalCameraData>();
            new GameObject("BootLoader").AddComponent<BootLoader>();
            EditorSceneManager.SaveScene(scene, L4DSceneBuilder.BootPath);
            L4DSceneBuilder.UpdateBuildSettings();
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] Scene built: " + L4DSceneBuilder.BootPath + " (→ 전진 기지)");
        }

        // 옛 메인 메뉴 씬 (L4D_Menu) — 빌드 목록에서 빠지고 파일도 지운다
        public static void RemoveOldMenuScene()
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(L4DSceneBuilder.MenuPath) == null) return;
            if (EditorSceneManager.GetActiveScene().path == L4DSceneBuilder.MenuPath) return; // 열려 있으면 두고 다음에
            AssetDatabase.DeleteAsset(L4DSceneBuilder.MenuPath);
            L4DSceneBuilder.UpdateBuildSettings();
            Debug.Log("[L4D] 옛 메인 메뉴 씬 삭제: " + L4DSceneBuilder.MenuPath + " (시작 화면 = 전진 기지)");
        }

        // PVP 로비 씬 (L4D_Lobby): 걸어 다니는 전진 기지(CampaignBuilder.BuildLobbyBase — 기지·시설·사격장·대기 분대·시작 지점·카메라·HUD·GameFlow·후처리)
        //   + PvpLobby(네트워크, in-scene NetworkObject) + PvpLobbyUI(로비 메뉴 — 방식별 맵 미리보기 = 각 맵의 미니맵)
        [MenuItem("L4DLike/Build Lobby Scene (PVP 로비)", priority = 4)]
        public static void BuildLobby()
        {
            L4DSceneBuilder.SetupProject();
            EnsureFolder(SceneDir);
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(Root + "/Resources/L4DDatabase.asset");
            // 시작 화면 = 전진 기지 (나가기·끊김도 여기로)
            db.menuScene = GameScenes.Lobby;
            EditorUtility.SetDirty(db);
            EnvMeshes.Begin(); // 기지 프리미티브도 절차 메시로 (SaveScene 이 끈다)
            CampaignBuilder.BuildLobbyBase(db);

            new GameObject("[Lobby]").AddComponent<PvpLobby>();
            var ui = new GameObject("LobbyUI").AddComponent<PvpLobbyUI>();
            Texture2D holdout = AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Holdout_Minimap.png");
            Texture2D field = AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Field_Minimap.png");
            Texture2D arena = AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Arena_Minimap.png");
            ui.previews = new[] { holdout, arena, arena, arena, null, field }; // 방식 순서 (PvpMatch: 0 모닥불 · 4 캠페인 = 미리보기 없음 · 5 오픈 미션 = 들판)
            // 데스매치 맵 미리보기 (PvpMatch.MapScenes 순서)
            ui.mapPreviews = new[]
            {
                arena,
                AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Downtown_Minimap.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Factory_Minimap.png"),
            };
            // 들판 맵 미리보기 (오픈 미션 — PvpMatch.FieldNames 순서, 오픈 미션 빌드가 굽는 미니맵)
            ui.fieldPreviews = new[]
            {
                field,
                AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Field2_Minimap.png"),
                AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Field3_Minimap.png"),
            };

            // 메인 화면 (처음 들어오면 UI 패널 — 캐릭터 꾸미기·분대 참가·설정, 플레이 = 걸어 다님)
            new GameObject("FrontEnd").AddComponent<FrontEndMenu>();

            L4DSceneBuilder.SaveScene(scene, L4DSceneBuilder.LobbyPath);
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
