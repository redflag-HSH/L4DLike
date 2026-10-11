using Unity.AI.Navigation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // L4DLike/Build Scene : 레이어/머티리얼/레벨/플레이어/카메라를 코드로 생성해 씬으로 저장한다.
    // 생성물은 매번 덮어쓰므로 수정은 스크립트 기본값이나 이 빌더에서 한다.
    public static class L4DSceneBuilder
    {
        public const string ScenePath = SceneDir + "/L4D_Main.unity";

        [MenuItem("L4DLike/Setup Project", priority = 1)]
        public static void SetupProject()
        {
            SetupLayers();
            // 에디터 포커스를 잃어도 플레이 모드가 계속 돌도록 (자동 테스트/멀티 모니터 작업용)
            PlayerSettings.runInBackground = true;
            SetupAudio();
            SetupRendering(true, true, 0.5f);
            AssetDatabase.SaveAssets();
        }

        // GPU 인스턴싱: URP GPU Resident Drawer (같은 메시 + 같은 머티리얼을 BatchRendererGroup 로 자동 인스턴싱 — Forward+ 필요, 이미 Forward+)
        //   + BatchRendererGroup 셰이더 변형 유지(빌드에서 빠지면 GPU 기반 렌더링이 꺼진다) + 정적 배칭 끔(메시를 합치면 인스턴싱이 안 된다)
        //   + GPU 오클루전 컬링 + 작은 메시 컬링(화면 0.5%). 측정(개발 빌드, 오픈 미션 가장 무거운 시점): 정적 배칭 6.3ms → GRD 만 8.0ms(느려짐)
        //   → GRD + 오클루전 4.7ms. 다른 시점·챕터 1 은 ±0.4ms 로 비슷. 첫 플레이어 빌드는 셰이더 변형 때문에 ~24분
        public const int ShadowCascades = 2;

        public static string SetupRendering(bool gpuDriven, bool occlusion = false, float smallMeshPercent = 0f)
        {
            var sb = new System.Text.StringBuilder();
            foreach (string guid in AssetDatabase.FindAssets("t:UniversalRenderPipelineAsset"))
            {
                var urp = AssetDatabase.LoadAssetAtPath<UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset>(AssetDatabase.GUIDToAssetPath(guid));
                if (urp == null) continue;
                urp.gpuResidentDrawerMode = gpuDriven ? UnityEngine.Rendering.GPUResidentDrawerMode.InstancedDrawing : UnityEngine.Rendering.GPUResidentDrawerMode.Disabled;
                urp.gpuResidentDrawerEnableOcclusionCullingInCameras = gpuDriven && occlusion;
                urp.smallMeshScreenPercentage = gpuDriven ? smallMeshPercent : 0f;
                // 해 그림자 단계 (2026-10-10 성능: 4단계는 캐릭터를 단계마다 다시 그려 드로우콜의 절반이 그림자 패스였다 → 2단계, 가까운 25% = 12.5m)
                urp.shadowCascadeCount = Mathf.Min(urp.shadowCascadeCount, ShadowCascades); // 줄이기만 (모바일 에셋은 1단계 그대로)
                urp.cascade2Split = 0.25f;
                EditorUtility.SetDirty(urp);
                sb.Append($"{urp.name}={urp.gpuResidentDrawerMode}/occ={urp.gpuResidentDrawerEnableOcclusionCullingInCameras}/small={urp.smallMeshScreenPercentage}/cascades={urp.shadowCascadeCount} ");
            }
            // BatchRendererGroup 셰이더 변형: 모두 유지 (읽기 전용 프로퍼티라 GraphicsSettings 에셋의 직렬화 값을 바꾼다)
            Object[] graphics = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/GraphicsSettings.asset");
            if (graphics.Length > 0)
            {
                var so = new SerializedObject(graphics[0]);
                SerializedProperty brg = so.FindProperty("m_BrgStripping");
                if (brg != null && brg.intValue != (int)UnityEditor.Rendering.BatchRendererGroupStrippingMode.KeepAll)
                {
                    brg.intValue = (int)UnityEditor.Rendering.BatchRendererGroupStrippingMode.KeepAll;
                    so.ApplyModifiedProperties();
                }
            }
            PlayerSettings.SetStaticBatchingForPlatform(BuildTarget.StandaloneWindows64, !gpuDriven);
            AssetDatabase.SaveAssets();
            sb.Append($"brg={UnityEditor.Rendering.EditorGraphicsSettings.batchRendererGroupShaderStrippingMode} staticBatching={PlayerSettings.GetStaticBatchingForPlatform(BuildTarget.StandaloneWindows64)}");
            return sb.ToString();
        }

        // 비교 측정용 (invoke L4D.EditorTools.L4DSceneBuilder.SetupRenderingNow occ|on|off)  occ = 기본값(GRD + 오클루전 + 작은 메시 컬링), on = GRD 만, off = 정적 배칭
        public static string SetupRenderingNow(string arg) => SetupRendering(arg != "off", arg != "on", arg != "on" ? 0.5f : 0f);

        // 효과음 풀(48) + 음악 레이어 + 환경음이 동시에 실제로 믹스되도록 실제 보이스 수를 늘린다 (기본 32)
        static void SetupAudio()
        {
            var assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/AudioManager.asset");
            if (assets.Length == 0) return;
            var audio = new SerializedObject(assets[0]);
            SerializedProperty real = audio.FindProperty("m_RealVoiceCount");
            if (real == null || real.intValue >= 64) return;
            real.intValue = 64;
            audio.ApplyModifiedProperties();
        }

        public const int ChapterCount = 5;
        public static string ChapterScene(int n) => $"L4D_Chapter{n}";
        public static string ChapterPath(int n) => $"{SceneDir}/{ChapterScene(n)}.unity";
        public const string OpenFieldPath = SceneDir + "/" + GameScenes.OpenField + ".unity";
        public const string BattleRoyalePath = SceneDir + "/" + GameScenes.BattleRoyale + ".unity";
        public const string ArenaPath = SceneDir + "/" + GameScenes.Arena + ".unity";
        public const string LobbyPath = SceneDir + "/" + GameScenes.Lobby + ".unity";
        public const string DowntownPath = SceneDir + "/" + GameScenes.ArenaDowntown + ".unity";
        public const string FactoryPath = SceneDir + "/" + GameScenes.ArenaFactory + ".unity";

        [MenuItem("L4DLike/Build Test Yard", priority = 2)]
        public static void BuildScene()
        {
            GameDatabase db = BeginScene(out Scene scene);
            Transform level = new GameObject("Level").transform;
            BuildTestYard(level);
            BuildShootingRange(level, db);
            BakeNavMesh(level.gameObject, "L4D_Main_NavMesh");
            SpawnZoneBuilder.TestYard();
            SpawnZoneBuilder.Validate("Test Yard", new Vector3(0f, 0.05f, -30f));
            BuildActors(db, new Vector3(0f, 0.05f, -30f), 0f, false);
            SaveScene(scene, ScenePath);
        }

        // 새 빈 씬 + 공용 데이터(무기/좀비 프리팹) + 조명
        public static GameDatabase BeginScene(out Scene scene)
        {
            SetupProject();
            EnsureFolder(SceneDir);
            // NewScene 이 미사용 에셋을 언로드하므로 데이터 생성은 씬 생성 뒤에
            scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameDatabase db = WeaponFactory.BuildAll();
            AssignShaders(db);
            InfectedFactory.BuildAll(db);
            HumanFactory.BuildAll(db);
            NetBuildUtil.BuildAll(db);
            AudioFactory.BuildAll(db);
            SetupLighting();
            return db;
        }

        public const string OcclusionFadeShaderPath = Root + "/Shaders/CharacterOcclusionFade.shadergraph";
        public const string HighlightOutlineShaderPath = Root + "/Shaders/InteractHighlightOutline.shadergraph";
        public const string HighlightRimShaderPath = Root + "/Shaders/InteractHighlightRim.shadergraph";

        // 런타임에 머티리얼을 만들어 쓰는 셰이더 (빌드에 포함되도록 DB 에서 참조)
        public static void AssignShaders(GameDatabase db)
        {
            db.occlusionFadeShader = AssetDatabase.LoadAssetAtPath<Shader>(OcclusionFadeShaderPath);
            if (db.occlusionFadeShader == null) Debug.LogError("[L4D] 셰이더 그래프가 없습니다: " + OcclusionFadeShaderPath);
            db.highlightOutlineShader = AssetDatabase.LoadAssetAtPath<Shader>(HighlightOutlineShaderPath);
            db.highlightRimShader = AssetDatabase.LoadAssetAtPath<Shader>(HighlightRimShaderPath);
            if (db.highlightOutlineShader == null || db.highlightRimShader == null) Debug.LogError("[L4D] 하이라이트 셰이더 그래프가 없습니다");
            EditorUtility.SetDirty(db);
        }

        // 씬 재빌드 없이 DB 에만 반영 (invoke L4D.EditorTools.L4DSceneBuilder.AssignShadersNow)
        public static string AssignShadersNow()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(Root + "/Resources/L4DDatabase.asset");
            AssignShaders(db);
            AssetDatabase.SaveAssets();
            string D(Shader s) => s == null ? "missing" : $"{s.name} supported={s.isSupported} passes={s.passCount} props={s.GetPropertyCount()}";
            return $"{D(db.occlusionFadeShader)} | {D(db.highlightOutlineShader)} | {D(db.highlightRimShader)}";
        }

        // 생존자 시작 위치 4 + 로컬 표현(카메라/리스너/음악/HUD/포스트) + 네트워크 매니저 오브젝트(게임 흐름/통계/이벤트, 디렉터).
        // 생존자는 씬에 두지 않는다: GameFlow(서버)가 프리팹을 스폰하고 접속한 플레이어/봇에게 배정한다.
        // campaign: L4D 처럼 권총만 들고 시작하고, 디렉터는 세이프룸을 나갈 때 활성화
        public static void BuildActors(GameDatabase db, Vector3 playerPos, float yaw, bool campaign)
        {
            var director = new GameObject("AIDirector").AddComponent<AIDirector>();
            director.autoActivate = !campaign;

            // 시작 위치: 슬롯 0(하진) 기준, 나머지는 뒤쪽 대형
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            var spawn = new GameObject("TeamSpawn").AddComponent<TeamSpawn>();
            Vector3[] offsets = { Vector3.zero, new Vector3(-1.6f, 0f, -2f), new Vector3(1.6f, 0f, -2f), new Vector3(0f, 0f, -3.5f) };
            for (int i = 0; i < offsets.Length; i++)
            {
                Transform t = Empty(spawn.transform, $"Slot{i}", playerPos + rot * offsets[i]);
                t.rotation = rot;
            }
            spawn.startPrimary = campaign ? new WeaponData[4] : new[] { db.smg, db.pumpShotgun, db.smg, db.assaultRifle };

            // 로컬 전용 (네트워크 동기화 없음): 조종하는 생존자가 정해지면 런타임에 연결된다
            ThirdPersonCamera cam = BuildCamera(playerPos, yaw);
            var listener = new GameObject("AudioListener");
            listener.AddComponent<AudioListener>();
            listener.AddComponent<AudioListenerRig>().cam = cam;
            new GameObject("MusicDirector").AddComponent<MusicDirector>();

            var hud = new GameObject("HUD").AddComponent<HUD>();
            hud.cam = cam;
            var survivorHud = hud.gameObject.AddComponent<SurvivorHUD>();
            survivorHud.cam = cam;
            hud.gameObject.AddComponent<PauseMenu>();

            var effects = BuildPostProcess().gameObject.AddComponent<ScreenEffects>();
            effects.volume = effects.GetComponent<Volume>();

            // 서버 권한 게임 흐름 + 모두에게 보내는 이벤트 통로 (씬 NetworkObject 는 SaveScene 에서 붙인다)
            var game = new GameObject("[Game]");
            game.AddComponent<GameFlow>();
            game.AddComponent<GameStats>();
            game.AddComponent<NetEvents>();
        }

        // 저장 + 빌드 설정 (메뉴 → 캠페인 챕터 1~5 → 테스트 야드 → 오픈 미션 → PVP 배틀로얄 → 데스매치 맵 → PVP 로비 → 데스매치 맵 2·3 순).
        // 네트워크: NetworkBehaviour 에 NetworkObject 를 붙이고, 빌드 목록에 오른 뒤 저장된 씬 기준으로 GlobalObjectIdHash 를 생성해 다시 저장
        public static void SaveScene(Scene scene, string path)
        {
            NetBuildUtil.PrepareScene();
            EditorSceneManager.SaveScene(scene, path);
            UpdateBuildSettings();
            NetBuildUtil.FixSceneHashes(scene, path);
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] Scene built: " + path);
        }

        public const string MenuPath = SceneDir + "/L4D_Menu.unity";

        public static void UpdateBuildSettings()
        {
            var list = new System.Collections.Generic.List<EditorBuildSettingsScene>();
            if (System.IO.File.Exists(MenuPath)) list.Add(new EditorBuildSettingsScene(MenuPath, true));
            for (int n = 1; n <= ChapterCount; n++)
                if (System.IO.File.Exists(ChapterPath(n))) list.Add(new EditorBuildSettingsScene(ChapterPath(n), true));
            if (System.IO.File.Exists(ScenePath)) list.Add(new EditorBuildSettingsScene(ScenePath, true));
            if (System.IO.File.Exists(OpenFieldPath)) list.Add(new EditorBuildSettingsScene(OpenFieldPath, true));
            if (System.IO.File.Exists(BattleRoyalePath)) list.Add(new EditorBuildSettingsScene(BattleRoyalePath, true));
            if (System.IO.File.Exists(ArenaPath)) list.Add(new EditorBuildSettingsScene(ArenaPath, true));
            if (System.IO.File.Exists(LobbyPath)) list.Add(new EditorBuildSettingsScene(LobbyPath, true));
            if (System.IO.File.Exists(DowntownPath)) list.Add(new EditorBuildSettingsScene(DowntownPath, true));
            if (System.IO.File.Exists(FactoryPath)) list.Add(new EditorBuildSettingsScene(FactoryPath, true));
            EditorBuildSettings.scenes = list.ToArray();
        }

        // 전역 포스트프로세스 (비네트/컬러/블룸). ScreenEffects 가 런타임에 흑백/붉은 비네트를 조절
        public static Volume BuildPostProcess()
        {
            string path = Generated + "/L4D_PostProfile.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);

            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.45f);
            vignette.color.Override(Color.black);
            var color = profile.Add<ColorAdjustments>(true);
            color.saturation.Override(0f);
            color.contrast.Override(10f);
            color.colorFilter.Override(new Color(1f, 0.97f, 0.93f));
            var bloom = profile.Add<Bloom>(true);
            bloom.intensity.Override(0.35f);
            bloom.threshold.Override(1.1f);
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            foreach (VolumeComponent c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            AssetDatabase.SaveAssets();

            var go = new GameObject("PostProcess");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = profile;
            return volume;
        }

        // 환경(Default 레이어) 콜라이더로 NavMesh 를 굽고 에셋으로 저장
        // voxelSize > 0: 넓은 맵(오픈 필드)에서 굽는 시간을 줄이려고 복셀을 키운다
        public static void BakeNavMesh(GameObject level, string assetName, float voxelSize = 0f)
        {
            var surface = level.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.Children;
            surface.useGeometry = UnityEngine.AI.NavMeshCollectGeometry.PhysicsColliders;
            surface.layerMask = Layers.EnvironmentMask;
            if (voxelSize > 0f)
            {
                surface.overrideVoxelSize = true;
                surface.voxelSize = voxelSize;
            }
            surface.BuildNavMesh();

            string dir = Generated + "/NavMesh";
            EnsureFolder(dir);
            string path = $"{dir}/{assetName}.asset";
            AssetDatabase.DeleteAsset(path);
            AssetDatabase.CreateAsset(surface.navMeshData, path);
        }

        public static ThirdPersonCamera BuildCamera(Vector3 playerPos, float yaw)
        {
            var go = new GameObject("Main Camera") { tag = "MainCamera" };
            var camera = go.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 300f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = RenderSettings.fogColor;
            var urp = go.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = true;
            urp.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

            var tps = go.AddComponent<ThirdPersonCamera>();
            go.transform.SetPositionAndRotation(playerPos + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0.6f, 1.8f, -3.4f), Quaternion.Euler(0f, yaw, 0f));
            return tps;
        }

        public static void SetupLighting()
        {
            var sunGo = new GameObject("Sun");
            var sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.84f, 0.7f);
            sun.intensity = 1.15f;
            sun.shadows = LightShadows.Soft;
            sunGo.transform.rotation = Quaternion.Euler(32f, -38f, 0f);
            RenderSettings.sun = sun;

            RenderSettings.skybox = null;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.36f, 0.4f, 0.5f);
            RenderSettings.ambientEquatorColor = new Color(0.27f, 0.27f, 0.3f);
            RenderSettings.ambientGroundColor = new Color(0.13f, 0.12f, 0.11f);

            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.33f, 0.36f, 0.42f);
            RenderSettings.fogDensity = 0.016f;
        }

        // 1단계 테스트 야드: 이동/카메라 확인용 (경사로, 계단, 앉아서 지나갈 틈, 상자, 차량, 건물)
        static void BuildTestYard(Transform level)
        {
            Material asphalt = Mat("Asphalt", new Color(0.23f, 0.24f, 0.26f), 0.1f);
            Material concrete = Mat("Concrete", new Color(0.54f, 0.54f, 0.52f));
            Material wall = Mat("Wall", new Color(0.43f, 0.42f, 0.4f));
            Material building = Mat("Building", new Color(0.62f, 0.58f, 0.52f));
            Material crate = Mat("Crate", new Color(0.52f, 0.36f, 0.2f));
            Material metal = Mat("Metal", new Color(0.36f, 0.4f, 0.44f), 0.45f, 0.6f);
            Material carRed = Mat("CarRed", new Color(0.55f, 0.16f, 0.14f), 0.55f, 0.2f);
            Material carBlue = Mat("CarBlue", new Color(0.17f, 0.28f, 0.47f), 0.55f, 0.2f);
            Material glass = Mat("CarGlass", new Color(0.1f, 0.12f, 0.15f), 0.9f);
            Material stripe = Mat("Stripe", new Color(0.85f, 0.72f, 0.2f));

            Box(level, "Ground", new Vector3(0f, -0.5f, 0f), new Vector3(90f, 1f, 90f), asphalt);
            for (int i = -4; i <= 4; i++)
                Box(level, "LaneStripe", new Vector3(0f, 0.005f, i * 9f), new Vector3(0.25f, 0.01f, 4f), stripe).GetComponent<Collider>().enabled = false;

            // 외곽 벽
            Box(level, "WallN", new Vector3(0f, 2.5f, 45f), new Vector3(90f, 5f, 1f), wall);
            Box(level, "WallS", new Vector3(0f, 2.5f, -45f), new Vector3(90f, 5f, 1f), wall);
            Box(level, "WallE", new Vector3(45f, 2.5f, 0f), new Vector3(1f, 5f, 90f), wall);
            Box(level, "WallW", new Vector3(-45f, 2.5f, 0f), new Vector3(1f, 5f, 90f), wall);

            // 건물 블록
            Box(level, "BuildingA", new Vector3(-30f, 6f, 20f), new Vector3(20f, 12f, 16f), building);
            Box(level, "BuildingB", new Vector3(30f, 4f, 25f), new Vector3(18f, 8f, 20f), building);
            Box(level, "BuildingC", new Vector3(32f, 5f, -20f), new Vector3(14f, 10f, 18f), building);

            // 경사로 → 플랫폼
            Box(level, "Platform", new Vector3(-20f, 1f, -10f), new Vector3(8f, 2f, 8f), concrete);
            Box(level, "Ramp", new Vector3(-20f, 0.95f, -18.3f), new Vector3(4f, 0.3f, 9f), concrete, 0f, -13f);

            // 계단 (플랫폼 동쪽 면으로 올라감, 한 칸 0.25m)
            for (int i = 0; i < 8; i++)
            {
                float h = 0.25f * (i + 1);
                Box(level, $"Step{i}", new Vector3(-13.4f - i * 0.4f, h * 0.5f, -10f), new Vector3(0.4f, h, 3f), concrete);
            }

            // 앉아서 통과하는 틈 (높이 1.3m)
            Box(level, "CrawlPostL", new Vector3(-31f, 0.8f, -30f), new Vector3(0.4f, 1.6f, 0.4f), metal);
            Box(level, "CrawlPostR", new Vector3(-25f, 0.8f, -30f), new Vector3(0.4f, 1.6f, 0.4f), metal);
            Box(level, "CrawlTop", new Vector3(-28f, 1.45f, -30f), new Vector3(6.4f, 0.3f, 3f), metal);

            // 상자
            Box(level, "Crate1", new Vector3(16f, 0.5f, -24f), Vector3.one, crate, 15f);
            Box(level, "Crate2", new Vector3(17.2f, 0.5f, -23.4f), Vector3.one, crate, 40f);
            Box(level, "Crate3", new Vector3(16.6f, 1.5f, -23.7f), Vector3.one, crate, 25f);
            Box(level, "CrateBig", new Vector3(12f, 1f, -6f), Vector3.one * 2f, crate, 10f);
            Box(level, "Barrier1", new Vector3(-6f, 0.5f, 4f), new Vector3(4f, 1f, 0.6f), concrete);
            Box(level, "Barrier2", new Vector3(4f, 0.5f, 10f), new Vector3(4f, 1f, 0.6f), concrete, 20f);

            // 기둥
            for (int i = 0; i < 4; i++)
                Box(level, $"Pillar{i}", new Vector3(-8f + i * 5.5f, 2f, 22f), new Vector3(1f, 4f, 1f), concrete);

            // 파쿠르 코스 (+x 로 달린다, z=4 줄): 난간 0.9 → 벽 1.25 → 넓은 탁자 1.0×1.6 (뛰어넘기) → 블록 1.9 (올라서기) → 턱 2.5 (점프 후 공중에서 붙잡기)
            //   z=10 줄: 1.15m 높이 틈 (스프린트 중 앉기 = 슬라이딩으로만 통과, 앉은 키 1.2)
            Box(level, "PkRail", new Vector3(20.5f, 0.45f, 4f), new Vector3(0.3f, 0.9f, 3f), metal);
            Box(level, "PkWall", new Vector3(25f, 0.625f, 4f), new Vector3(0.6f, 1.25f, 3f), concrete);
            Box(level, "PkTable", new Vector3(29.5f, 0.5f, 4f), new Vector3(1.6f, 1f, 3f), crate);
            Box(level, "PkBlock", new Vector3(34.5f, 0.95f, 4f), new Vector3(2f, 1.9f, 3f), concrete);
            Box(level, "PkLedge", new Vector3(41f, 1.25f, 4f), new Vector3(3f, 2.5f, 3f), concrete);
            Box(level, "PkSlidePostL", new Vector3(27f, 0.775f, 8.4f), new Vector3(1.2f, 1.55f, 0.3f), metal);
            Box(level, "PkSlidePostR", new Vector3(27f, 0.775f, 11.6f), new Vector3(1.2f, 1.55f, 0.3f), metal);
            Box(level, "PkSlideBar", new Vector3(27f, 1.35f, 10f), new Vector3(1.2f, 0.4f, 3.5f), metal);

            Car(level, "CarRed", new Vector3(10f, 0f, 2f), 70f, carRed, glass, true);
            Car(level, "CarBlue", new Vector3(-12f, 0f, 12f), -20f, carBlue, glass, false);

            // 크레센도 테스트: 플랫폼 위 무전기
            var radio = new GameObject("PanicRadio") { layer = Layers.Interactable };
            radio.transform.SetParent(level, false);
            radio.transform.localPosition = new Vector3(-20f, 2f, -8f);
            var radioCol = radio.AddComponent<BoxCollider>();
            radioCol.isTrigger = true;
            radioCol.center = new Vector3(0f, 0.3f, 0f);
            radioCol.size = new Vector3(1f, 0.8f, 1f);
            radio.AddComponent<PanicTrigger>().prompt = "무전기로 구조 요청";
            Box(radio.transform, "RadioBody", new Vector3(0f, 0.2f, 0f), new Vector3(0.5f, 0.4f, 0.3f), Mat("Radio", new Color(0.2f, 0.25f, 0.2f)));
            Part(radio.transform, PrimitiveType.Cylinder, "Antenna", new Vector3(0.18f, 0.65f, 0f), new Vector3(0.02f, 0.25f, 0.02f), metal);
        }

        // 2단계 사격장: 무기 테이블, 탄약 더미, 거리별 표적, 관통 테스트 줄
        static void BuildShootingRange(Transform level, GameDatabase db)
        {
            Material table = Mat("Table", new Color(0.33f, 0.3f, 0.26f));
            Material ammoBox = Mat("AmmoBox", new Color(0.28f, 0.33f, 0.2f));

            Transform range = new GameObject("ShootingRange").transform;
            range.SetParent(level, false);

            // 무기 테이블 (스폰 왼쪽 앞)
            Box(range, "WeaponTable", new Vector3(-3.2f, 0.45f, -25.7f), new Vector3(1.2f, 0.9f, 4.4f), table);
            WeaponData[] rack = { db.smg, db.pumpShotgun, db.assaultRifle, db.huntingRifle, db.vector };
            for (int i = 0; i < rack.Length; i++)
                if (rack[i] != null) Pickup(range, rack[i], new Vector3(-3.2f, 0.97f, -27.4f + i * 0.85f));
            // 근접무기 테이블 (무기 테이블 왼쪽)
            Box(range, "MeleeTable", new Vector3(-4.7f, 0.45f, -26.3f), new Vector3(1.2f, 0.9f, 2.8f), table);
            WeaponData[] melee = { db.fireAxe, db.baseballBat, db.machete };
            for (int i = 0; i < melee.Length; i++)
                Pickup(range, melee[i], new Vector3(-4.7f, 0.97f, -27.3f + i * 0.95f));

            // 탄약 더미 (스폰 오른쪽 앞)
            var pile = new GameObject("AmmoPile") { layer = Layers.Interactable };
            pile.transform.SetParent(range, false);
            pile.transform.localPosition = new Vector3(3.2f, 0f, -26f);
            var trigger = pile.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 0.4f, 0f);
            trigger.size = new Vector3(1.4f, 0.8f, 1.2f);
            pile.AddComponent<AmmoPile>().prompt = "탄약 보충";
            Box(pile.transform, "Crate", new Vector3(0f, 0.25f, 0f), new Vector3(0.9f, 0.5f, 0.6f), ammoBox, 10f);
            Box(pile.transform, "CrateTop", new Vector3(0.05f, 0.62f, 0.02f), new Vector3(0.6f, 0.24f, 0.4f), ammoBox, -15f);

            // 아이템 테이블 (탄약 더미 오른쪽): 구급상자 / 진통제 (무한)
            Box(range, "ItemTable", new Vector3(5.6f, 0.45f, -26f), new Vector3(1f, 0.9f, 1.8f), table);
            Item(range, ItemType.Medkit, new Vector3(5.6f, 0.9f, -26.5f));
            Item(range, ItemType.Pills, new Vector3(5.6f, 0.9f, -25.5f));

            // 장비 테이블 (아이템 테이블 오른쪽): 방탄복 4 / 가방 3 + 벨트 2 — 착용하면 끼던 장비를 그 자리에 내려놓는다
            Box(range, "ArmorTable", new Vector3(7.2f, 0.45f, -26f), new Vector3(1f, 0.9f, 3.6f), table);
            Box(range, "GearTable", new Vector3(8.6f, 0.45f, -26f), new Vector3(1f, 0.9f, 3.6f), table);
            if (db.gear != null)
            {
                int armor = 0, other = 0;
                foreach (GearData g in db.gear)
                {
                    if (g == null) continue;
                    if (g.slot == GearSlot.Armor) GearFactory.Place(range, g, new Vector3(7.2f, 0.9f, -27.35f + 0.9f * armor++), 90f);
                    else GearFactory.Place(range, g, new Vector3(8.6f, 0.9f, -27.5f + 0.75f * other++), 90f);
                }
            }

            // 15m 표적 3개, 45m 표적 2개
            Dummy(range, new Vector3(-4f, 0f, -15f), 180f);
            Dummy(range, new Vector3(0f, 0f, -15f), 180f);
            Dummy(range, new Vector3(4f, 0f, -15f), 180f);
            Dummy(range, new Vector3(-6f, 0f, 15f), 180f);
            Dummy(range, new Vector3(6f, 0f, 15f), 180f);

            // 관통 테스트: x=10 에 일렬 (x=10, z=-26 에서 +z 로 쏘면 전부 관통)
            for (int i = 0; i < 5; i++)
                Dummy(range, new Vector3(10f, 0f, -14f + i * 0.9f), 180f);
            Box(range, "PenetrationMark", new Vector3(10f, 0.006f, -26f), new Vector3(1.2f, 0.01f, 1.2f), Mat("Stripe", new Color(0.85f, 0.72f, 0.2f)))
                .GetComponent<Collider>().enabled = false;
        }

        public static void Pickup(Transform parent, WeaponData data, Vector3 pos)
        {
            var go = new GameObject($"Pickup_{data.name}") { layer = Layers.Interactable };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, 0f, 0f);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(1.1f, 0.35f, 0.8f);
            var p = go.AddComponent<WeaponPickup>();
            p.weapon = data;
            p.count = -1;
            p.prompt = data.displayName;
            p.visual = WeaponPickup.BuildVisual(data, go.transform);
        }

        public static ItemPickup Item(Transform parent, ItemType type, Vector3 pos, int count = -1)
        {
            var go = new GameObject($"Item_{type}") { layer = Layers.Interactable };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.15f, 0f);
            col.size = new Vector3(0.7f, 0.4f, 0.7f);
            var p = go.AddComponent<ItemPickup>();
            p.item = type;
            p.count = count;
            if (type == ItemType.Medkit)
            {
                GameObject box = Part(go.transform, PrimitiveType.Cube, "Medkit", new Vector3(0f, 0.1f, 0f), new Vector3(0.42f, 0.2f, 0.3f), Mat("Item_Medkit", new Color(0.75f, 0.1f, 0.1f)));
                Part(box.transform, PrimitiveType.Cube, "CrossH", new Vector3(0f, 0.52f, 0f), new Vector3(0.5f, 0.1f, 0.14f), Mat("Item_White", new Color(0.92f, 0.92f, 0.9f)));
                Part(box.transform, PrimitiveType.Cube, "CrossV", new Vector3(0f, 0.52f, 0f), new Vector3(0.18f, 0.1f, 0.42f), Mat("Item_White", new Color(0.92f, 0.92f, 0.9f)));
            }
            else
            {
                Part(go.transform, PrimitiveType.Cylinder, "Pills", new Vector3(0f, 0.08f, 0f), new Vector3(0.09f, 0.08f, 0.09f), Mat("Item_Pills", new Color(0.9f, 0.55f, 0.1f)));
                Part(go.transform, PrimitiveType.Cylinder, "Cap", new Vector3(0f, 0.17f, 0f), new Vector3(0.095f, 0.02f, 0.095f), Mat("Item_White", new Color(0.92f, 0.92f, 0.9f)));
            }
            return p;
        }

        static void Dummy(Transform parent, Vector3 pos, float yaw)
        {
            Material skin = Mat("Dummy", new Color(0.55f, 0.62f, 0.45f));
            Material stand = Mat("DummyStand", new Color(0.25f, 0.25f, 0.27f));

            var root = new GameObject("TargetDummy");
            root.transform.SetParent(parent, false);
            root.transform.localPosition = pos;
            root.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var dummy = root.AddComponent<TargetDummy>();
            dummy.maxHealth = 50f;

            Part(root.transform, PrimitiveType.Cylinder, "Stand", new Vector3(0f, 0.03f, 0f), new Vector3(0.7f, 0.03f, 0.7f), stand);
            Transform visual = Empty(root.transform, "Visual", Vector3.zero);
            dummy.visual = visual;

            var body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            body.name = "Body";
            body.transform.SetParent(visual, false);
            body.transform.localPosition = new Vector3(0f, 0.85f, 0f);
            body.transform.localScale = new Vector3(0.6f, 0.8f, 0.45f);
            body.GetComponent<Renderer>().sharedMaterial = skin;
            var bodyHit = body.AddComponent<Hitbox>();
            bodyHit.owner = dummy;
            dummy.flashRenderer = body.GetComponent<Renderer>();

            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            head.transform.SetParent(visual, false);
            head.transform.localPosition = new Vector3(0f, 1.8f, 0f);
            head.transform.localScale = Vector3.one * 0.3f;
            head.GetComponent<Renderer>().sharedMaterial = skin;
            var headHit = head.AddComponent<Hitbox>();
            headHit.owner = dummy;
            headHit.isHead = true;
            headHit.damageMultiplier = 4f;

            SetLayerRecursive(root, Layers.Infected);
        }

        public static void Car(Transform level, string name, Vector3 pos, float yaw, Material paint, Material glass, bool alarm)
        {
            var root = new GameObject(name).transform;
            root.SetParent(level, false);
            root.localPosition = pos;
            root.localRotation = Quaternion.Euler(0f, yaw, 0f);
            Box(root, "Body", new Vector3(0f, 0.75f, 0f), new Vector3(1.9f, 0.9f, 4.4f), paint);
            Box(root, "Cabin", new Vector3(0f, 1.5f, -0.2f), new Vector3(1.7f, 0.65f, 2.3f), glass);
            Material tire = Mat("Tire", new Color(0.08f, 0.08f, 0.08f));
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -0.9f : 0.9f;
                float z = i < 2 ? 1.4f : -1.4f;
                Part(root, PrimitiveType.Cylinder, "Wheel", new Vector3(x, 0.35f, z), new Vector3(0.7f, 0.12f, 0.7f), tire, Quaternion.Euler(0f, 0f, 90f));
            }
            if (!alarm) return;

            // 차량 경보: 쏘면 경광등 + 패닉 이벤트
            Material lamp = Mat("CarLamp", new Color(0.9f, 0.7f, 0.3f), 0.8f, 0f, Color.black);
            var lamps = new Renderer[4];
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -0.7f : 0.7f;
                float z = i < 2 ? 2.2f : -2.2f;
                lamps[i] = Part(root, PrimitiveType.Cube, "Lamp", new Vector3(x, 0.85f, z), new Vector3(0.35f, 0.15f, 0.06f), lamp).GetComponent<Renderer>();
            }
            var lightGo = new GameObject("AlarmLight");
            lightGo.transform.SetParent(root, false);
            lightGo.transform.localPosition = new Vector3(0f, 2.2f, 0f);
            var light = lightGo.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 12f;
            light.intensity = 4f;
            light.color = new Color(1f, 0.7f, 0.25f);
            var carAlarm = root.gameObject.AddComponent<CarAlarm>();
            carAlarm.lights = lamps;
            carAlarm.flashLight = light;
        }
    }
}
