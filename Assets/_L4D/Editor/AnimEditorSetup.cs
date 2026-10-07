using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace L4D.EditorTools
{
    // 애니메이션 편집기 씬(L4D_AnimEditor: 바닥·조명·카메라·편집 리그)과 저장 훅.
    //  메뉴 L4DLike/Animation Editor/Open Editor Scene — 없으면 만든다. 리그를 고르면 인스펙터/Scene 뷰로 편집, 플레이하면 게임 화면 UI 로도.
    //  저장 훅: 무기 팔 클립(Animations/Weapons)을 저장하면 손 자세(WeaponData.arms)를 다시 굽는다.
    [InitializeOnLoad]
    public static class AnimEditorSetup
    {
        public const string ScenePath = L4DBuildUtil.SceneDir + "/L4D_AnimEditor.unity";

        static AnimEditorSetup()
        {
            AnimEditRig.Saved -= OnSaved;
            AnimEditRig.Saved += OnSaved;
        }

        static void OnSaved(string path)
        {
            if (path.Contains("/Animations/Weapons/"))
                Debug.Log("[L4D] 애니메이션 편집기: 팔 클립 저장 → 손 자세 다시 굽기 " + SurvivorAnimationBuilder.BakeArmsOnly());
            else Debug.Log("[L4D] 애니메이션 편집기: 저장 " + path);
        }

        [MenuItem("L4DLike/Animation Editor/Open Editor Scene (애니메이션 편집기)")]
        public static void OpenMenu() => Open(false);

        [MenuItem("L4DLike/Animation Editor/Rebuild Editor Scene")]
        public static void RebuildMenu() => Open(true);

        // 브릿지용: 편집 씬 저장 (리그 상태가 바뀌어 다른 씬을 못 열 때)
        public static string SaveNow(string _) => EditorSceneManager.SaveOpenScenes() ? "saved" : "failed";

        // 브릿지용: invoke L4D.EditorTools.AnimEditorSetup.OpenNow [rebuild]
        public static string OpenNow(string arg) => Open(arg == "rebuild");

        public static string Open(bool rebuild)
        {
            if (Application.isPlaying) return "플레이 중에는 열 수 없습니다";
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return "취소";
            if (!rebuild && System.IO.File.Exists(ScenePath))
            {
                EditorSceneManager.OpenScene(ScenePath);
                SelectRig();
                return "열기 " + ScenePath;
            }
            Build();
            return "만듦 " + ScenePath;
        }

        static void Build()
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.55f, 0.58f, 0.65f);
            RenderSettings.ambientEquatorColor = new Color(0.38f, 0.38f, 0.4f);
            RenderSettings.ambientGroundColor = new Color(0.2f, 0.2f, 0.22f);

            var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.22f, 0.24f, 0.28f);
            cam.fieldOfView = 45f;
            cam.nearClipPlane = 0.03f;
            camGo.transform.SetPositionAndRotation(new Vector3(1.6f, 1.5f, 2.2f), Quaternion.LookRotation(new Vector3(-1.6f, -0.5f, -2.2f)));
            camGo.AddComponent<AudioListener>();

            var sun = new GameObject("Key Light").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.intensity = 1.2f;
            sun.shadows = LightShadows.Soft;
            sun.transform.rotation = Quaternion.Euler(45f, 150f, 0f);
            var fill = new GameObject("Fill Light").AddComponent<Light>();
            fill.type = LightType.Directional;
            fill.intensity = 0.45f;
            fill.shadows = LightShadows.None;
            fill.transform.rotation = Quaternion.Euler(20f, -40f, 0f);

            // 바닥 + 1m 격자 (크기 감각)
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Floor";
            floor.transform.localScale = new Vector3(2f, 1f, 2f);
            floor.GetComponent<Renderer>().sharedMaterial = L4DBuildUtil.Mat("AnimEditor_Floor", new Color(0.32f, 0.33f, 0.35f), 0.1f);
            Material line = L4DBuildUtil.Mat("AnimEditor_Grid", new Color(0.2f, 0.21f, 0.23f), 0.1f);
            var grid = new GameObject("Grid").transform;
            for (int i = -5; i <= 5; i++)
            {
                Line(grid, new Vector3(i, 0.002f, 0f), new Vector3(0.015f, 0.002f, 10f), line);
                Line(grid, new Vector3(0f, 0.002f, i), new Vector3(10f, 0.002f, 0.015f), line);
            }
            // 정면 표시 (+Z)
            Line(grid, new Vector3(0f, 0.004f, 0.75f), new Vector3(0.04f, 0.004f, 0.5f), L4DBuildUtil.Mat("AnimEditor_Front", new Color(0.3f, 0.55f, 0.9f), 0.1f));

            var rigGo = new GameObject("AnimEditRig");
            var rig = rigGo.AddComponent<AnimEditRig>();
            GameDatabase db = GameDatabase.I;
            if (db != null && db.survivorModels != null && db.survivorModels.Length > 0) rig.modelPrefab = db.survivorModels[0];
            rig.EnsureModel();

            EditorSceneManager.SaveScene(scene, ScenePath);
            SelectRig();
        }

        static void Line(Transform parent, Vector3 pos, Vector3 size, Material m)
        {
            var g = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localScale = size;
            g.GetComponent<Renderer>().sharedMaterial = m;
        }

        static void SelectRig()
        {
            var rig = Object.FindAnyObjectByType<AnimEditRig>();
            if (rig == null) return;
            Selection.activeObject = rig.gameObject;
            SceneView sv = SceneView.lastActiveSceneView;
            if (sv != null)
            {
                sv.pivot = rig.transform.position + Vector3.up * 1f;
                sv.rotation = Quaternion.Euler(10f, 210f, 0f);
                sv.size = 1.6f;
            }
        }

        // ---------------- 에이전트 검증용 (편집 모드): invoke L4D.EditorTools.AnimEditorSetup.Do "명령" (명령은 AnimEditRig.Command) ----------------
        public static string Do(string cmd)
        {
            var rig = Object.FindAnyObjectByType<AnimEditRig>();
            if (rig == null) return "no AnimEditRig in scene";
            if (cmd.StartsWith("model ")) { rig.SetModel(AssetDatabase.LoadAssetAtPath<GameObject>(cmd.Substring(6).Trim())); return rig.Command("info"); }
            return rig.Command(cmd);
        }

    }
}
