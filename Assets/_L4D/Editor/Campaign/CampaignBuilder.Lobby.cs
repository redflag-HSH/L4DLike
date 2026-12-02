using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // PVP 로비 = 걸어 다니는 전진 기지 (MW4 DMZ 의 FOB 를 참고: 출격 사이에 머무는 기지 — 작전 지시·분대·보급·무기 정비·사격장·출격 헬기)
    //   플레이어는 각자 생존자로 스폰돼 3인칭으로 돌아다닌다 (GameFlow 가 사람 슬롯만 스폰, 피해 없음 = GameRules.SafeZone).
    //   배치 (+z = 헬기 쪽): 출격 갑판(0,0,0, 시작 지점 8곳) → 자갈길 → 헬기 앞 대기 분대(봇, PvpLobbyStage) + 출격 콘솔(E: 준비/출격) → 헬기장·수송 헬기.
    //   왼쪽 = 지휘 천막(작전 지시 탁자 E: 로비 메뉴) · 분대 게시판(E: 로비 메뉴) · 무기 정비대(위장망·총 거치대·무기 줍기 테이블) · 트럭·컨테이너 · 감시탑.
    //   오른쪽 = 보급 창고(컨테이너·탄약) · 험비 · 안테나 · 사격장(사선 + 10~32m 표적). 둘레 = HESCO 방벽 + 넘지 못하는 보이지 않는 벽(높이 8m).
    //   해 질 녘, 투광등·가로등·드럼통 불. 모든 그래픽은 프리미티브, 콜라이더는 다 지은 뒤 AddLobbyColliders 가 장식(전구·글자·바닥 무늬 등)을 빼고 붙인다
    public static partial class CampaignBuilder
    {
        class LobbyMats
        {
            public Material dirt, gravel, plywood, canvas, canvasDark, camo, hesco, hescoFrame, sandbag, olive, oliveDark, rubber, wood, steel,
                heli, ring, ringCore, screen, mapTable, board, bulb, flood, hill, tree, padMark, padLight;
        }

        static LobbyMats _lm;

        // 옛 고정 카메라 자리 (걸어 다니는 기지에서는 쓰지 않음 — 무대 연출용 기준점)
        public static readonly Vector3 LobbyCameraPos = new Vector3(0f, 1.8f, -7f);
        public static readonly Vector3 LobbyCameraLook = new Vector3(0f, 1.2f, 0.9f);
        public const float LobbyCameraFov = 36f;

        // 대기 분대(봇) 가운데 — 헬기장 앞, 출격 갑판 쪽(-z)을 보고 선다
        static readonly Vector3 SquadCenter = new Vector3(1f, 0f, 11.5f);
        // 분대원 자리 (왼쪽 무리 — 오른쪽은 x 를 뒤집는다, SquadCenter 기준). 순서 = 앞 안쪽 · 앞 바깥 · 뒤 안쪽 · 뒤 바깥, yaw = 가운데로 조금 돈 정면.
        // 뒷줄은 팔레트 단(높이 RiserH) 위 — 앞줄 사이로 머리·이름표가 겹치지 않게
        const float RiserH = 0.45f;
        static readonly (float x, float y, float z, float turn)[] SquadSpots =
            { (0.6f, 0f, 0f, 10f), (1.52f, 0f, 0.2f, 16f), (1.2f, RiserH, 1.3f, 10f), (2.35f, RiserH, 1.6f, 18f) };
        // 둘레 (HESCO 방벽 안쪽 = 걸어 다닐 수 있는 땅)
        const float BaseBack = 36f, BaseFront = -12f, BaseSide = 30f;

        public static PvpLobbyStage BuildLobbyBase(GameDatabase db)
        {
            _rng = new System.Random(2026);
            _sounds = db.sounds;
            Mats m = CreateMats();
            _lm = CreateLobbyMats();
            LobbyLighting();
            Transform env = new GameObject("FOB").transform;

            // 바닥: 흙 + 출격 갑판(시작 지점) + 대기 분대 받침 + 헬기장으로 가는 자갈길
            Part(env, PrimitiveType.Cube, "Ground", new Vector3(0f, -0.5f, 30f), new Vector3(320f, 1f, 320f), _lm.dirt);
            Part(env, PrimitiveType.Cube, "SpawnDeck", new Vector3(0f, 0.03f, 0.6f), new Vector3(7.2f, 0.06f, 4.2f), _lm.plywood);
            for (int i = -4; i <= 4; i++)
                Part(env, PrimitiveType.Cube, "DeckSeam", new Vector3(i * 0.9f, 0.061f, 0.6f), new Vector3(0.02f, 0.002f, 4.2f), _lm.oliveDark);
            Vector3 c = SquadCenter;
            Part(env, PrimitiveType.Cube, "SquadPad", c + new Vector3(0f, 0.03f, 0.75f), new Vector3(7.4f, 0.06f, 3.4f), _lm.plywood);
            // 뒷줄 단 (팔레트를 쌓고 합판을 얹음, 앞면이 갑판 쪽 -z)
            for (int side = -1; side <= 1; side += 2)
            {
                Transform riser = Root(env, "Riser", c + new Vector3(side * 1.78f, 0.06f, 1.45f), 0f);
                Part(riser, PrimitiveType.Cube, "Pallets", new Vector3(0f, (RiserH - 0.04f) * 0.5f, 0f), new Vector3(2.5f, RiserH - 0.04f, 1.15f), m.pallet);
                Part(riser, PrimitiveType.Cube, "Top", new Vector3(0f, RiserH - 0.02f, 0f), new Vector3(2.6f, 0.04f, 1.25f), _lm.plywood);
                for (int k = 0; k < 3; k++)
                    Part(riser, PrimitiveType.Cube, "Slat", new Vector3(0f, 0.07f + k * 0.14f, -0.576f), new Vector3(2.5f, 0.05f, 0.01f), _lm.oliveDark);
            }
            Part(env, PrimitiveType.Cube, "Path", new Vector3(0.6f, 0.012f, 6.2f), new Vector3(3f, 0.02f, 7.6f), _lm.gravel, Quaternion.Euler(0f, 1f, 0f));
            Part(env, PrimitiveType.Cube, "RangePath", new Vector3(10.5f, 0.012f, -4f), new Vector3(10f, 0.02f, 2.4f), _lm.gravel);

            LobbyCommandTent(env, m, db, new Vector3(-6.2f, 0f, 9.5f), 18f);
            LobbyHelipad(env, m, new Vector3(1f, 0f, 23f), -100f, out Spinner rotor);
            LobbyHumvee(env, new Vector3(9.8f, 0f, 8.2f), -60f);
            LobbyFloodTower(env, new Vector3(-5.6f, 0f, 14.6f), c + new Vector3(0f, 1.1f, 0.4f));
            LobbyFloodTower(env, new Vector3(7.6f, 0f, 16.6f), c + new Vector3(0f, 1.1f, 0.4f));
            LobbyWatchTower(env, new Vector3(-14f, 0f, 27f));
            LobbyAntenna(env, new Vector3(10.5f, 0f, 21f));
            LobbyGunsmith(env, m, db, new Vector3(-6.2f, 0f, 1.6f));
            LobbyArmory(env, m, db);
            LobbyStash(env, m, new Vector3(6.6f, 0f, 3.2f));
            LobbyRange(env, m, db);
            LobbyPerimeter(env, m);
            LobbyBackdrop(env);
            FireBarrel(env, m, new Vector3(-3.7f, 0f, 3.9f));
            LobbyFlag(env, new Vector3(10.4f, 0f, 13.4f));
            LobbyStringLights(env, new Vector3(-3.4f, 2.7f, 6.6f), new Vector3(4.2f, 2.5f, 8.2f), 9);
            LobbyCrates(env, new Vector3(4.5f, 0f, 4.9f), 15f);
            LobbyLamps(env, m);

            // 시설 (E) — 로비 기능: 작전 지시(천막 탁자, LobbyCommandTent 가 만든다) · 분대 게시판 · 출격 콘솔
            LobbySquadBoard(env, db, new Vector3(-2.3f, 0f, 5.3f), 20f);
            LobbyDeployConsole(env, db, c + new Vector3(0f, 0f, -1.35f));
            LobbyComms(env, db, new Vector3(4.7f, 0f, -1.5f), 90f);

            // 표지판 (기지 시설 이름)
            LobbySign(env, db, new Vector3(-5.2f, 2.85f, 6.35f), "작전 지시", "ORDERS · 캠페인 · PVP", 2.2f);
            LobbySign(env, db, new Vector3(-3.6f, 1.35f, 21.5f), "헬기장", "DEPLOY", 1.6f);
            LobbySign(env, db, new Vector3(-6.2f, 2.45f, -0.3f), "무기 정비", "GUNSMITH", 1.8f);
            LobbySign(env, db, new Vector3(6.4f, 2.95f, 0.15f), "보급 창고", "STASH", 1.8f);

            LobbyKeyLights(env, m);
            AddLobbyColliders(env);

            // 무대 (헬기 앞 대기 분대 = 봇)
            var stage = new GameObject("[LobbyStage]").AddComponent<PvpLobbyStage>();
            Transform spotsRoot = new GameObject("Spots").transform;
            spotsRoot.SetParent(stage.transform, false);
            for (int side = 0; side < 2; side++)
            for (int i = 0; i < PvpLobbyStage.SpotsPerSide; i++)
            {
                (float x, float y, float z, float turn) = SquadSpots[i];
                float sx = side == 0 ? -x : x;
                float yaw = 180f + (side == 0 ? -turn : turn);
                int index = side * PvpLobbyStage.SpotsPerSide + i;
                Transform t = Root(spotsRoot, $"Spot{index}", c + new Vector3(sx, 0.06f + y, z), yaw);
                stage.spots[index] = t;
                Part(t, PrimitiveType.Cylinder, "Ring", new Vector3(0f, 0.004f, 0f), new Vector3(0.9f, 0.004f, 0.9f), _lm.ring)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                GameObject core = Part(t, PrimitiveType.Cylinder, "RingCore", new Vector3(0f, 0.009f, 0f), new Vector3(0.76f, 0.004f, 0.76f), _lm.ringCore);
                core.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                stage.rings[index] = t.Find("Ring").GetComponent<Renderer>();
            }
            stage.entrance = Root(stage.transform, "Entrance", new Vector3(-3.4f, 0.06f, 6.2f), 160f);
            var look = new GameObject("CameraLook").transform;
            look.SetParent(stage.transform, false);
            look.position = c + new Vector3(0f, 1.2f, 0f);
            stage.camLook = look;
            stage.heliRotor = rotor;
            stage.displayWeapons = new[]
            {
                db.assaultRifle, db.smg, db.pumpShotgun, db.vector != null ? db.vector : db.smg,
                db.huntingRifle, db.assaultRifle, db.vector != null ? db.vector : db.smg, db.smg,
            };

            // 플레이어: 시작 지점·카메라·HUD·게임 흐름 (후처리 = 로비 전용 프로필 + ScreenEffects)
            ThirdPersonCamera tps = BuildLobbyActors(db);
            stage.cam = tps.GetComponent<Camera>();
            return stage;
        }

        // 걸어 다니는 기지의 액터 (BuildActors 와 같은 구성에서 감염자 디렉터·음악 디렉터를 뺌 — 기지 소리는 PvpLobbyStage 가)
        static ThirdPersonCamera BuildLobbyActors(GameDatabase db)
        {
            // 시작 지점 8곳 (출격 갑판, 헬기 쪽 +z 를 봄) — 슬롯 0~7. 호스트(슬롯 0)가 갑판 가운데: 메인 화면 카메라(캐릭터 왼쪽 앞)가 서쪽 천막·상자에 붙지 않게
            var spawn = new GameObject("TeamSpawn").AddComponent<TeamSpawn>();
            float[] deckX = { 0f, 1.6f, -1.6f, 3.2f, 0.8f, -0.8f, 2.4f, -2.4f };
            for (int i = 0; i < Net.MaxSlots; i++)
            {
                float x = deckX[i], z = i < 4 ? 0.9f : -0.5f;
                Transform t = Empty(spawn.transform, $"Slot{i}", new Vector3(x, 0.08f, z));
                t.rotation = Quaternion.identity;
            }
            spawn.startPrimary = new WeaponData[Net.MaxSlots]; // 권총만 — 주무기는 무기 정비대에서 집는다

            ThirdPersonCamera cam = L4DSceneBuilder.BuildCamera(new Vector3(0f, 0.08f, 0.9f), 0f);
            var listener = new GameObject("AudioListener");
            listener.AddComponent<AudioListener>();
            listener.AddComponent<AudioListenerRig>().cam = cam;

            var hud = new GameObject("HUD").AddComponent<HUD>();
            hud.cam = cam;
            var survivorHud = hud.gameObject.AddComponent<SurvivorHUD>();
            survivorHud.cam = cam;
            hud.gameObject.AddComponent<PauseMenu>();

            Volume post = LobbyPost();
            var effects = post.gameObject.AddComponent<ScreenEffects>();
            effects.volume = post;

            var game = new GameObject("[Game]");
            game.AddComponent<GameFlow>().failWhenAllDown = false;
            game.AddComponent<GameStats>();
            game.AddComponent<NetEvents>();
            return cam;
        }

        static LobbyMats CreateLobbyMats()
        {
            var lm = new LobbyMats
            {
                dirt = Mat("L_Dirt", new Color(0.38f, 0.33f, 0.26f), 0.05f),
                gravel = Mat("L_Gravel", new Color(0.36f, 0.34f, 0.31f), 0.08f),
                plywood = Mat("L_Plywood", new Color(0.5f, 0.41f, 0.28f), 0.18f),
                canvas = Mat("L_Canvas", new Color(0.33f, 0.34f, 0.23f), 0.08f),
                canvasDark = Mat("L_CanvasDark", new Color(0.22f, 0.23f, 0.16f), 0.08f),
                camo = Mat("L_CamoNet", new Color(0.19f, 0.23f, 0.14f), 0.05f),
                hesco = Mat("L_Hesco", new Color(0.5f, 0.45f, 0.34f), 0.05f),
                hescoFrame = Mat("L_HescoFrame", new Color(0.3f, 0.3f, 0.28f), 0.4f, 0.5f),
                sandbag = Mat("F_Sandbag", new Color(0.47f, 0.42f, 0.3f)),
                olive = Mat("L_Olive", new Color(0.27f, 0.3f, 0.2f), 0.3f, 0.1f),
                oliveDark = Mat("L_OliveDark", new Color(0.17f, 0.19f, 0.13f), 0.3f, 0.1f),
                rubber = Mat("L_Rubber", new Color(0.06f, 0.06f, 0.06f), 0.35f),
                wood = Mat("F_Wood", new Color(0.4f, 0.3f, 0.2f)),
                steel = Mat("F_Steel", new Color(0.45f, 0.47f, 0.48f), 0.5f, 0.6f),
                heli = Mat("F_Heli", new Color(0.2f, 0.23f, 0.18f), 0.4f, 0.3f),
                ring = Mat("L_Ring", new Color(0.6f, 0.6f, 0.6f), 0.4f, 0f, Color.white),
                ringCore = Mat("L_RingCore", new Color(0.12f, 0.11f, 0.09f), 0.2f),
                screen = Mat("L_Screen", new Color(0.04f, 0.08f, 0.1f), 0.8f, 0f, new Color(0.25f, 0.75f, 0.85f) * 1.2f),
                board = Mat("L_SignBoard", new Color(0.12f, 0.13f, 0.11f), 0.2f),
                bulb = Mat("L_Bulb", new Color(1f, 0.85f, 0.6f), 0.5f, 0f, new Color(1f, 0.72f, 0.4f) * 3f),
                flood = Mat("L_Flood", new Color(1f, 0.97f, 0.9f), 0.5f, 0f, new Color(1f, 0.96f, 0.88f) * 6f),
                hill = Mat("L_Hill", new Color(0.13f, 0.12f, 0.12f), 0.02f),
                tree = Mat("L_Tree", new Color(0.09f, 0.12f, 0.08f), 0.05f),
                padMark = Mat("F_Mark", new Color(0.85f, 0.85f, 0.8f), 0.2f, 0f, new Color(0.6f, 0.6f, 0.55f) * 0.3f),
                padLight = Mat("L_PadLight", new Color(0.3f, 1f, 0.45f), 0.5f, 0f, new Color(0.3f, 1f, 0.45f) * 3f),
            };
            // 작전 지도 (모닥불 미니맵을 탁자 위에 펼침, 스스로 은은하게 빛남 — 없으면 오픈 미션 들판)
            lm.mapTable = Mat("L_MapTable", Color.white, 0.25f, 0f, new Color(0.32f, 0.3f, 0.26f));
            var map = AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Holdout_Minimap.png");
            if (map == null) map = AssetDatabase.LoadAssetAtPath<Texture2D>(Generated + "/Textures/Field_Minimap.png");
            if (map != null)
            {
                lm.mapTable.SetTexture("_BaseMap", map);
                lm.mapTable.SetTexture("_EmissionMap", map);
                EditorUtility.SetDirty(lm.mapTable);
            }
            return lm;
        }

        // 해 질 녘: 낮은 해(분대 뒤 오른쪽 — 역광), 보랏빛 안개, 어두운 하늘색 환경광
        static void LobbyLighting()
        {
            L4DSceneBuilder.SetupLighting();
            Lighting(new Color(1f, 0.55f, 0.32f), 1.15f, new Vector3(9f, 205f, 0f),
                new Color(0.34f, 0.35f, 0.47f), new Color(0.32f, 0.25f, 0.23f), new Color(0.13f, 0.11f, 0.1f),
                new Color(0.36f, 0.27f, 0.28f), 0.0095f);
            RenderSettings.sun.shadows = LightShadows.Soft;
        }

        static void LobbyKeyLights(Transform env, Mats m)
        {
            // 카메라 쪽 위에서 분대를 비추는 키 조명 (부드러운 그림자)
            Vector3 sq = SquadCenter + new Vector3(0f, 1.1f, 0.5f);
            Transform k = Root(env, "KeyLight", SquadCenter + new Vector3(1.4f, 6.4f, -6.4f), 0f);
            k.rotation = Quaternion.LookRotation(sq - k.position);
            var key = k.gameObject.AddComponent<Light>();
            key.type = LightType.Spot;
            key.range = 22f;
            key.spotAngle = 46f;
            key.innerSpotAngle = 20f;
            key.intensity = 7f;
            key.color = new Color(1f, 0.9f, 0.78f);
            key.shadows = LightShadows.Soft;
            // 아래에서 살짝 채우는 빛 (얼굴이 너무 어둡지 않게)
            Transform f = Root(env, "FillLight", SquadCenter + new Vector3(-2.5f, 2.2f, -4.2f), 0f);
            f.rotation = Quaternion.LookRotation(sq - f.position);
            var fill = f.gameObject.AddComponent<Light>();
            fill.type = LightType.Spot;
            fill.range = 12f;
            fill.spotAngle = 70f;
            fill.intensity = 2.4f;
            fill.color = new Color(0.6f, 0.7f, 0.95f);
            fill.shadows = LightShadows.None;
        }

        // ---------------- 시설 ----------------

        // 지휘 천막 (작전 지시): 열린 앞면 + 차양, 안에 작전 지도 탁자·무전기·노트북·전구
        static void LobbyCommandTent(Transform env, Mats m, GameDatabase db, Vector3 pos, float yaw)
        {
            Transform r = Root(env, "CommandTent", pos, yaw);
            const float w = 7f, d = 6f, h = 2.5f, ridge = 3.8f;
            Part(r, PrimitiveType.Cube, "Floor", new Vector3(0f, 0.04f, 0f), new Vector3(w, 0.08f, d), _lm.plywood);
            Part(r, PrimitiveType.Cube, "WallBack", new Vector3(0f, h * 0.5f, d * 0.5f), new Vector3(w, h, 0.06f), _lm.canvas);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(r, PrimitiveType.Cube, "WallSide", new Vector3(s * w * 0.5f, h * 0.5f, 0f), new Vector3(0.06f, h, d), _lm.canvas);
                float half = w * 0.5f, slope = Mathf.Atan2(ridge - h, half) * Mathf.Rad2Deg;
                float len = half / Mathf.Cos(slope * Mathf.Deg2Rad) + 0.3f;
                Part(r, PrimitiveType.Cube, "Roof", new Vector3(s * half * 0.5f, (h + ridge) * 0.5f + 0.02f, 0f), new Vector3(len, 0.05f, d + 0.4f),
                    _lm.canvasDark, Quaternion.Euler(0f, 0f, -s * slope));
                // 앞면 말아 올린 문 자락
                Part(r, PrimitiveType.Cylinder, "Flap", new Vector3(s * (w * 0.5f - 0.7f), h - 0.15f, -d * 0.5f), new Vector3(0.22f, 0.7f, 0.22f),
                    _lm.canvasDark, Quaternion.Euler(0f, 0f, 90f));
                Part(r, PrimitiveType.Cube, "FrontPole", new Vector3(s * w * 0.5f, ridge * 0.5f, -d * 0.5f), new Vector3(0.08f, ridge, 0.08f), _lm.steel);
            }
            // 박공 (앞 위 삼각 부분 — 기울인 부모로 마름모를 눌러 삼각형)
            for (int e = -1; e <= 1; e += 2)
            {
                Transform g = Empty(r, "Gable", new Vector3(0f, h, e * d * 0.5f));
                g.localScale = new Vector3(1f, (ridge - h) / (w * 0.5f), 1f);
                float diag = w * 0.5f * Mathf.Sqrt(2f);
                Part(g, PrimitiveType.Cube, "GableWall", Vector3.zero, new Vector3(diag, diag, 0.05f), e < 0 ? _lm.canvasDark : _lm.canvas, Quaternion.Euler(0f, 0f, 45f));
            }
            // 차양 (앞으로 뻗은 지붕 + 기둥)
            Part(r, PrimitiveType.Cube, "Awning", new Vector3(0f, h - 0.15f, -d * 0.5f - 1.1f), new Vector3(w - 0.6f, 0.05f, 2.3f), _lm.canvasDark, Quaternion.Euler(-8f, 0f, 0f));
            for (int s = -1; s <= 1; s += 2)
                Part(r, PrimitiveType.Cube, "AwningPole", new Vector3(s * (w * 0.5f - 0.35f), (h - 0.3f) * 0.5f, -d * 0.5f - 2.15f), new Vector3(0.07f, h - 0.3f, 0.07f), _lm.steel);

            // 작전 지도 탁자 = 시설 "작전 지시" (E: 로비 메뉴 — 방식·맵)
            Transform table = Root(r, "OrdersStation", r.TransformPoint(new Vector3(0f, 0f, 0.2f)), r.eulerAngles.y);
            Station(table, LobbyStation.Kind.Orders, new Vector3(3.6f, 1.6f, 2.4f), 0.9f, "작전 지시");
            Part(table, PrimitiveType.Cube, "MapTable", new Vector3(0f, 0.86f, 0f), new Vector3(3.2f, 0.06f, 1.9f), _lm.wood);
            Part(table, PrimitiveType.Cube, "Map", new Vector3(0f, 0.895f, 0f), new Vector3(1.8f, 0.01f, 1.8f), _lm.mapTable);
            for (int i = 0; i < 4; i++)
                Part(table, PrimitiveType.Cube, "Leg", new Vector3(i % 2 == 0 ? -1.5f : 1.5f, 0.43f, i < 2 ? -0.8f : 0.8f), new Vector3(0.07f, 0.86f, 0.07f), _lm.steel);
            Part(table, PrimitiveType.Cube, "Marker", new Vector3(0.35f, 0.92f, -0.1f), new Vector3(0.06f, 0.04f, 0.06f), m.button);
            Part(table, PrimitiveType.Cube, "Marker", new Vector3(-0.4f, 0.92f, 0.3f), new Vector3(0.06f, 0.04f, 0.06f), m.stripe);
            // 무전기 (초록 표시등) + 노트북 둘
            Part(r, PrimitiveType.Cube, "RadioTable", new Vector3(2.6f, 0.75f, 2.2f), new Vector3(1.4f, 0.05f, 0.8f), _lm.wood);
            Part(r, PrimitiveType.Cube, "Radio", new Vector3(2.6f, 1f, 2.3f), new Vector3(0.9f, 0.45f, 0.45f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "RadioFace", new Vector3(2.6f, 1.02f, 2.07f), new Vector3(0.7f, 0.25f, 0.01f), _lm.screen);
            Part(r, PrimitiveType.Cylinder, "Antenna", new Vector3(2.95f, 1.6f, 2.35f), new Vector3(0.02f, 0.6f, 0.02f), _lm.steel);
            for (int i = 0; i < 2; i++)
            {
                float x = -1.1f + i * 1.9f;
                Transform lap = Root(r, "Laptop", r.TransformPoint(new Vector3(x, 0.89f, -0.45f)), r.eulerAngles.y + 180f + (i == 0 ? 15f : -10f));
                Part(lap, PrimitiveType.Cube, "Base", new Vector3(0f, 0.01f, 0f), new Vector3(0.36f, 0.02f, 0.25f), _lm.oliveDark);
                Part(lap, PrimitiveType.Cube, "Screen", new Vector3(0f, 0.13f, 0.13f), new Vector3(0.34f, 0.23f, 0.01f), _lm.screen, Quaternion.Euler(-15f, 0f, 0f));
            }
            // 상황판 (뒷벽)
            Part(r, PrimitiveType.Cube, "Board", new Vector3(-1.6f, 1.5f, d * 0.5f - 0.08f), new Vector3(2f, 1.1f, 0.04f), _lm.board);
            Part(r, PrimitiveType.Cube, "BoardMap", new Vector3(-1.6f, 1.5f, d * 0.5f - 0.11f), new Vector3(1.8f, 0.9f, 0.01f), _lm.mapTable);
            // 전구 둘
            for (int i = 0; i < 2; i++)
            {
                Vector3 p = new Vector3(i == 0 ? -1.4f : 1.4f, h - 0.25f, i == 0 ? -0.6f : 1.1f);
                Part(r, PrimitiveType.Sphere, "Bulb", p, Vector3.one * 0.12f, _lm.bulb).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(r, "BulbLight", p - Vector3.up * 0.1f, new Color(1f, 0.76f, 0.45f), 6.5f, 2.2f);
            }
            // 탄약 상자·의자
            Part(r, PrimitiveType.Cube, "AmmoBox", new Vector3(-2.7f, 0.25f, 1.9f), new Vector3(0.9f, 0.5f, 0.5f), _lm.olive);
            Part(r, PrimitiveType.Cube, "AmmoBox", new Vector3(-2.7f, 0.75f, 1.9f), new Vector3(0.9f, 0.5f, 0.5f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "Chair", new Vector3(1.9f, 0.45f, 1.5f), new Vector3(0.45f, 0.06f, 0.45f), _lm.steel);
        }

        // 헬기장 + 대기 중인 수송 헬기 (출격): 로터는 멈춰 있다가 시작 카운트다운 때 돈다 (PvpLobbyStage)
        static void LobbyHelipad(Transform env, Mats m, Vector3 pos, float yaw, out Spinner rotor)
        {
            Transform pad = Root(env, "Helipad", pos, 0f);
            Part(pad, PrimitiveType.Cube, "Pad", new Vector3(0f, 0.06f, 0f), new Vector3(15f, 0.12f, 15f), m.concrete);
            Part(pad, PrimitiveType.Cube, "H", new Vector3(-1.2f, 0.125f, 0f), new Vector3(0.6f, 0.01f, 4f), _lm.padMark);
            Part(pad, PrimitiveType.Cube, "H", new Vector3(1.2f, 0.125f, 0f), new Vector3(0.6f, 0.01f, 4f), _lm.padMark);
            Part(pad, PrimitiveType.Cube, "H", new Vector3(0f, 0.125f, 0f), new Vector3(2f, 0.01f, 0.6f), _lm.padMark);
            for (int i = 0; i < 12; i++)
            {
                float a = i * Mathf.PI * 2f / 12f;
                Part(pad, PrimitiveType.Sphere, "PadLight", new Vector3(Mathf.Cos(a) * 7f, 0.18f, Mathf.Sin(a) * 7f), Vector3.one * 0.16f, _lm.padLight)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }

            Transform h = Root(env, "TransportHelicopter", pos + Vector3.up * 0.12f, yaw);
            EnvMeshes.MakeHeliBody(Part(h, PrimitiveType.Capsule, "Body", new Vector3(0f, 1.9f, 0f), new Vector3(2.6f, 3.4f, 2.4f), _lm.heli, Quaternion.Euler(90f, 0f, 0f)));
            Part(h, PrimitiveType.Sphere, "Cockpit", new Vector3(0f, 2.1f, 2.8f), new Vector3(2.1f, 1.6f, 2.2f), m.glass);
            Part(h, PrimitiveType.Cube, "Door", new Vector3(1.28f, 1.8f, -0.3f), new Vector3(0.05f, 1.4f, 1.8f), m.glass);
            Part(h, PrimitiveType.Cube, "TailBoom", new Vector3(0f, 2.4f, -6f), new Vector3(0.6f, 0.65f, 6.6f), _lm.heli);
            Part(h, PrimitiveType.Cube, "TailFin", new Vector3(0f, 3.3f, -9.1f), new Vector3(0.16f, 1.8f, 1.1f), _lm.heli);
            Part(h, PrimitiveType.Cube, "Stabilizer", new Vector3(0f, 2.5f, -8.6f), new Vector3(2.4f, 0.08f, 0.6f), _lm.heli);
            Part(h, PrimitiveType.Cube, "Engine", new Vector3(0f, 3.25f, -0.6f), new Vector3(1.4f, 0.6f, 2.6f), _lm.oliveDark);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(h, PrimitiveType.Cube, "Skid", new Vector3(s * 1.35f, 0.07f, 0.2f), new Vector3(0.12f, 0.12f, 5f), m.metal);
                Part(h, PrimitiveType.Cube, "Strut", new Vector3(s * 1.25f, 0.5f, 1.4f), new Vector3(0.08f, 0.85f, 0.08f), m.metal);
                Part(h, PrimitiveType.Cube, "Strut", new Vector3(s * 1.25f, 0.5f, -1f), new Vector3(0.08f, 0.85f, 0.08f), m.metal);
            }
            Transform rt = Empty(h, "MainRotor", new Vector3(0f, 3.7f, -0.4f));
            Part(rt, PrimitiveType.Cylinder, "Hub", Vector3.zero, new Vector3(0.5f, 0.15f, 0.5f), m.metal);
            for (int i = 0; i < 4; i++)
                Part(rt, PrimitiveType.Cube, "Blade", Quaternion.Euler(0f, i * 90f + 20f, 0f) * new Vector3(0f, 0.05f, 3.6f), new Vector3(0.38f, 0.05f, 7.2f), _lm.oliveDark,
                    Quaternion.Euler(0f, i * 90f + 20f, 0f));
            rotor = rt.gameObject.AddComponent<Spinner>();
            rotor.speed = 0f;
            Transform tail = Empty(h, "TailRotor", new Vector3(0.25f, 3.3f, -9.1f));
            Spinner ts = tail.gameObject.AddComponent<Spinner>();
            ts.axis = Vector3.right;
            ts.speed = 0f;
            Part(tail, PrimitiveType.Cube, "TailBlade", Vector3.zero, new Vector3(0.05f, 2.2f, 0.2f), m.metal);
            // 꼬리 로터도 메인 로터를 따라 돌게: 메인 로터의 자식이 아니라 따로 → PvpLobbyStage 가 메인만 돌리므로 꼬리는 정지(멀어서 잘 안 보임)
            // 탑승 대기 표시 (붉은 충돌 방지등)
            Part(h, PrimitiveType.Sphere, "AntiCollision", new Vector3(0f, 3.62f, -2.2f), Vector3.one * 0.18f, m.emergency)
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            // 헬기 앞 장비 더미
            LobbyCrates(env, pos + new Vector3(-5.5f, 0.12f, -5f), 25f);
        }

        // 험비 (오른쪽 뒤): 차체 + 객실 + 바퀴 넷 + 지붕 총좌
        static void LobbyHumvee(Transform env, Vector3 pos, float yaw)
        {
            Transform r = Root(env, "Humvee", pos, yaw);
            Part(r, PrimitiveType.Cube, "Body", new Vector3(0f, 0.95f, 0f), new Vector3(2.2f, 0.9f, 4.7f), _lm.olive);
            Part(r, PrimitiveType.Cube, "Hood", new Vector3(0f, 1.25f, 1.6f), new Vector3(2.1f, 0.3f, 1.5f), _lm.olive, Quaternion.Euler(-4f, 0f, 0f));
            Part(r, PrimitiveType.Cube, "Cabin", new Vector3(0f, 1.8f, -0.4f), new Vector3(2.05f, 0.85f, 2.4f), _lm.olive);
            Part(r, PrimitiveType.Cube, "Windshield", new Vector3(0f, 1.85f, 0.81f), new Vector3(1.8f, 0.55f, 0.04f), _lm.screen);
            for (int i = 0; i < 4; i++)
                Part(r, PrimitiveType.Cylinder, "Wheel", new Vector3(i % 2 == 0 ? -1.05f : 1.05f, 0.48f, i < 2 ? 1.5f : -1.5f), new Vector3(0.95f, 0.18f, 0.95f),
                    _lm.rubber, Quaternion.Euler(0f, 0f, 90f));
            Part(r, PrimitiveType.Cylinder, "TurretRing", new Vector3(0f, 2.28f, -0.5f), new Vector3(0.9f, 0.08f, 0.9f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "TurretShield", new Vector3(0f, 2.6f, -0.15f), new Vector3(0.9f, 0.55f, 0.06f), _lm.oliveDark);
            Part(r, PrimitiveType.Cylinder, "Gun", new Vector3(0f, 2.62f, 0.3f), new Vector3(0.07f, 0.55f, 0.07f), _lm.steel, Quaternion.Euler(90f, 0f, 0f));
            Part(r, PrimitiveType.Cube, "SpareTire", new Vector3(0f, 1.2f, -2.4f), new Vector3(0.8f, 0.8f, 0.2f), _lm.rubber);
        }

        // 투광등 탑: 기둥 + 등 넷 + 분대를 향한 스포트 조명 (역광)
        static void LobbyFloodTower(Transform env, Vector3 pos, Vector3 aim)
        {
            Transform r = Root(env, "FloodTower", pos, 0f);
            Part(r, PrimitiveType.Cube, "Mast", new Vector3(0f, 3.6f, 0f), new Vector3(0.22f, 7.2f, 0.22f), _lm.steel);
            Part(r, PrimitiveType.Cube, "Base", new Vector3(0f, 0.35f, 0f), new Vector3(1.4f, 0.7f, 2f), _lm.olive);
            Part(r, PrimitiveType.Cube, "Generator", new Vector3(0f, 0.95f, 0.4f), new Vector3(1f, 0.5f, 0.9f), _lm.oliveDark);
            Transform head = Root(r, "Head", pos + Vector3.up * 7.3f, 0f);
            head.rotation = Quaternion.LookRotation(aim - head.position);
            Part(head, PrimitiveType.Cube, "Frame", Vector3.zero, new Vector3(1.5f, 0.75f, 0.12f), _lm.steel);
            for (int i = 0; i < 4; i++)
                Part(head, PrimitiveType.Cube, "Lamp", new Vector3(i % 2 == 0 ? -0.36f : 0.36f, i < 2 ? -0.18f : 0.18f, 0.07f), new Vector3(0.6f, 0.3f, 0.04f), _lm.flood)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var l = head.gameObject.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 28f;
            l.spotAngle = 48f;
            l.innerSpotAngle = 25f;
            l.intensity = 9f;
            l.color = new Color(0.82f, 0.88f, 1f);
            l.shadows = LightShadows.None;
            Ambient(head.gameObject, _sounds != null ? _sounds.lampBuzz : null);
        }

        // 감시탑 + 돌아가는 탐조등
        static void LobbyWatchTower(Transform env, Vector3 pos)
        {
            Transform t = Root(env, "WatchTower", pos, 0f);
            for (int i = 0; i < 4; i++) Part(t, PrimitiveType.Cube, "Leg", new Vector3(i % 2 == 0 ? -1.4f : 1.4f, 3f, i < 2 ? -1.4f : 1.4f), new Vector3(0.25f, 6f, 0.25f), _lm.wood);
            Part(t, PrimitiveType.Cube, "Deck", new Vector3(0f, 6f, 0f), new Vector3(3.4f, 0.25f, 3.4f), _lm.wood);
            Part(t, PrimitiveType.Cube, "Wall", new Vector3(0f, 6.6f, -1.6f), new Vector3(3.4f, 1f, 0.12f), _lm.sandbag);
            Part(t, PrimitiveType.Cube, "Wall", new Vector3(1.6f, 6.6f, 0f), new Vector3(0.12f, 1f, 3.4f), _lm.sandbag);
            Part(t, PrimitiveType.Cube, "Wall", new Vector3(-1.6f, 6.6f, 0f), new Vector3(0.12f, 1f, 3.4f), _lm.sandbag);
            Part(t, PrimitiveType.Cube, "Roof", new Vector3(0f, 8.2f, 0f), new Vector3(3.9f, 0.2f, 3.9f), _lm.canvasDark);
            for (int i = 0; i < 4; i++) Part(t, PrimitiveType.Cube, "Post", new Vector3(i % 2 == 0 ? -1.6f : 1.6f, 7.4f, i < 2 ? -1.6f : 1.6f), new Vector3(0.1f, 1.6f, 0.1f), _lm.wood);
            Transform pivot = Empty(t, "SearchlightPivot", new Vector3(0f, 7.3f, 0f));
            pivot.gameObject.AddComponent<Spinner>().speed = 16f;
            Transform lamp = Empty(pivot, "Searchlight", new Vector3(0f, 0f, 0.6f));
            lamp.localRotation = Quaternion.Euler(14f, 0f, 0f);
            Part(lamp, PrimitiveType.Cylinder, "Lamp", Vector3.zero, new Vector3(0.45f, 0.2f, 0.45f), _lm.steel, Quaternion.Euler(90f, 0f, 0f));
            Part(lamp, PrimitiveType.Cylinder, "Lens", new Vector3(0f, 0f, 0.21f), new Vector3(0.4f, 0.01f, 0.4f), _lm.flood, Quaternion.Euler(90f, 0f, 0f))
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            var l = lamp.gameObject.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 70f;
            l.spotAngle = 13f;
            l.intensity = 14f;
            l.color = new Color(0.95f, 0.97f, 1f);
            l.shadows = LightShadows.None;
        }

        static void LobbyAntenna(Transform env, Vector3 pos)
        {
            Transform t = Root(env, "Antenna", pos, 0f);
            Part(t, PrimitiveType.Cylinder, "Mast", new Vector3(0f, 7f, 0f), new Vector3(0.18f, 7f, 0.18f), _lm.steel);
            for (int i = 1; i <= 3; i++)
                Part(t, PrimitiveType.Cube, "Dish", new Vector3(0.2f, 3f + i * 3f, 0f), new Vector3(0.6f, 0.06f, 0.6f), _lm.steel, Quaternion.Euler(0f, i * 70f, 65f));
            Beacon(t, pos + Vector3.up * 14.2f, new Color(1f, 0.12f, 0.08f), 6f);
            Part(t, PrimitiveType.Cube, "Shelter", new Vector3(1.4f, 1.1f, 0.8f), new Vector3(2.2f, 2.2f, 2.6f), _lm.olive);
        }

        // 무기 정비대 (왼쪽 앞, 위장망 아래): 작업대 + 실제 무기 모델을 세운 총 거치대
        static void LobbyGunsmith(Transform env, Mats m, GameDatabase db, Vector3 pos)
        {
            Transform r = Root(env, "Gunsmith", pos, 0f);
            Part(r, PrimitiveType.Cube, "CamoNet", new Vector3(0f, 2.9f, 0.6f), new Vector3(5.6f, 0.04f, 5.4f), _lm.camo, Quaternion.Euler(4f, 0f, -5f));
            for (int i = 0; i < 4; i++)
                Part(r, PrimitiveType.Cube, "NetPole", new Vector3(i % 2 == 0 ? -2.6f : 2.6f, 1.45f, i < 2 ? -1.9f : 3.1f), new Vector3(0.07f, 2.9f, 0.07f), _lm.wood);
            // 작업대 (오른쪽을 봄 — 분대 쪽)
            Part(r, PrimitiveType.Cube, "Bench", new Vector3(1.2f, 0.92f, 1.8f), new Vector3(0.9f, 0.07f, 2.4f), _lm.wood);
            for (int i = 0; i < 4; i++)
                Part(r, PrimitiveType.Cube, "BenchLeg", new Vector3(i % 2 == 0 ? 0.85f : 1.55f, 0.46f, i < 2 ? 0.7f : 2.9f), new Vector3(0.07f, 0.92f, 0.07f), _lm.steel);
            Part(r, PrimitiveType.Cube, "Vise", new Vector3(1.2f, 1.02f, 0.95f), new Vector3(0.2f, 0.14f, 0.16f), _lm.steel);
            LobbyGunModel(r, db.assaultRifle, new Vector3(1.15f, 0.99f, 2.2f), Quaternion.Euler(0f, 175f, 90f));
            Part(r, PrimitiveType.Cube, "Toolbox", new Vector3(1.25f, 1.08f, 2.75f), new Vector3(0.45f, 0.25f, 0.25f), m.button);
            // 작업등
            Transform lamp = Root(r, "WorkLamp", r.TransformPoint(new Vector3(1.1f, 2.4f, 1.8f)), 0f);
            lamp.rotation = Quaternion.LookRotation(Vector3.down + Vector3.right * 0.1f);
            Part(lamp, PrimitiveType.Cylinder, "Shade", Vector3.zero, new Vector3(0.3f, 0.08f, 0.3f), _lm.steel);
            var wl = lamp.gameObject.AddComponent<Light>();
            wl.type = LightType.Spot;
            wl.range = 5f;
            wl.spotAngle = 80f;
            wl.intensity = 3f;
            wl.color = new Color(1f, 0.85f, 0.62f);
            // 총 거치대 (총구가 위, 분대 쪽을 봄)
            Part(r, PrimitiveType.Cube, "RackBase", new Vector3(-1.1f, 0.1f, 1.2f), new Vector3(0.5f, 0.2f, 2.8f), _lm.wood);
            Part(r, PrimitiveType.Cube, "RackRail", new Vector3(-1.25f, 1.05f, 1.2f), new Vector3(0.12f, 0.08f, 2.8f), _lm.wood);
            for (int i = 0; i < 2; i++)
                Part(r, PrimitiveType.Cube, "RackPost", new Vector3(-1.25f, 0.55f, i == 0 ? -0.15f : 2.55f), new Vector3(0.08f, 1.1f, 0.08f), _lm.wood);
            WeaponData[] rack = { db.smg, db.pumpShotgun, db.vector, db.huntingRifle, db.assaultRifle };
            for (int i = 0; i < rack.Length; i++)
                LobbyGunModel(r, rack[i], new Vector3(-1.05f, 0.2f, 0.1f + i * 0.55f), Quaternion.Euler(-80f, 90f, 0f));
            // 탄약 상자 더미
            for (int i = 0; i < 3; i++)
                Part(r, PrimitiveType.Cube, "AmmoCrate", new Vector3(2.2f, 0.22f + i * 0.44f, -1.2f + (i % 2) * 0.1f), new Vector3(1f, 0.44f, 0.55f), i % 2 == 0 ? _lm.olive : _lm.oliveDark);
        }

        // 무기 모델 (장식, 콜라이더·스크립트 동작 없음) — 무기 규약: 원점 = 개머리 끝, +z = 총구
        static void LobbyGunModel(Transform parent, WeaponData d, Vector3 local, Quaternion rot)
        {
            if (d == null || d.modelPrefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(d.modelPrefab, parent);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = "Display_" + d.name;
            go.transform.localPosition = local;
            go.transform.localRotation = rot;
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(c);
            foreach (MonoBehaviour b in go.GetComponentsInChildren<MonoBehaviour>(true)) Object.DestroyImmediate(b);
            foreach (Animator a in go.GetComponentsInChildren<Animator>(true)) a.enabled = false;
            foreach (ParticleSystem p in go.GetComponentsInChildren<ParticleSystem>(true))
                if (p != null) Object.DestroyImmediate(p.gameObject); // 부모째 지워진 자식은 건너뜀
        }

        // 보급 창고 (오른쪽 앞): 문 열린 컨테이너 + 상자·드럼통·팔레트
        static void LobbyStash(Transform env, Mats m, Vector3 pos)
        {
            Transform r = Root(env, "Stash", pos, -8f);
            Part(r, PrimitiveType.Cube, "ContainerTop", new Vector3(0.6f, 2.55f, 1.6f), new Vector3(2.5f, 0.1f, 6.2f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "ContainerBack", new Vector3(0.6f, 1.3f, 4.65f), new Vector3(2.5f, 2.6f, 0.1f), _lm.oliveDark);
            for (int s = -1; s <= 1; s += 2)
                Part(r, PrimitiveType.Cube, "ContainerSide", new Vector3(0.6f + s * 1.2f, 1.3f, 1.6f), new Vector3(0.1f, 2.6f, 6.2f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "ContainerFloor", new Vector3(0.6f, 0.08f, 1.6f), new Vector3(2.5f, 0.16f, 6.2f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "DoorL", new Vector3(-0.85f, 1.3f, -1.95f), new Vector3(0.08f, 2.5f, 1.2f), _lm.oliveDark, Quaternion.Euler(0f, -35f, 0f));
            Part(r, PrimitiveType.Cube, "DoorR", new Vector3(2.05f, 1.3f, -1.95f), new Vector3(0.08f, 2.5f, 1.2f), _lm.oliveDark, Quaternion.Euler(0f, 35f, 0f));
            for (int i = 0; i < 4; i++)
                Part(r, PrimitiveType.Cube, "SupplyCrate", new Vector3(0.6f + (i % 2 == 0 ? -0.55f : 0.55f), 0.42f + (i / 2) * 0.55f, 3.4f), new Vector3(0.9f, 0.52f, 0.9f), i % 3 == 0 ? m.crate : _lm.olive);
            PointLight(r, "ContainerLight", new Vector3(0.6f, 2.2f, 2.5f), new Color(1f, 0.82f, 0.55f), 5f, 1.6f);
            for (int i = 0; i < 3; i++)
                Part(r, PrimitiveType.Cylinder, "Drum", new Vector3(-1.4f + i * 0.62f, 0.45f, -2.9f), new Vector3(0.58f, 0.45f, 0.58f), i == 1 ? m.barrel : _lm.olive);
            Part(r, PrimitiveType.Cube, "Pallet", new Vector3(2.4f, 0.07f, -3f), new Vector3(1.2f, 0.14f, 1f), m.pallet);
            Part(r, PrimitiveType.Cube, "PalletLoad", new Vector3(2.4f, 0.55f, -3f), new Vector3(1.1f, 0.8f, 0.9f), _lm.canvasDark);
        }

        static void LobbyCrates(Transform env, Vector3 pos, float yaw)
        {
            Transform r = Root(env, "Crates", pos, yaw);
            Part(r, PrimitiveType.Cube, "Crate", new Vector3(0f, 0.3f, 0f), new Vector3(1f, 0.6f, 0.6f), _lm.olive);
            Part(r, PrimitiveType.Cube, "Crate", new Vector3(0.15f, 0.85f, 0.05f), new Vector3(0.9f, 0.5f, 0.55f), _lm.oliveDark, Quaternion.Euler(0f, 8f, 0f));
            Part(r, PrimitiveType.Cube, "Crate", new Vector3(1.05f, 0.25f, 0.2f), new Vector3(0.7f, 0.5f, 0.5f), _lm.olive, Quaternion.Euler(0f, -14f, 0f));
            Part(r, PrimitiveType.Cube, "Stencil", new Vector3(0f, 0.3f, -0.301f), new Vector3(0.6f, 0.08f, 0.01f), _lm.padMark);
        }

        static void LobbyFlag(Transform env, Vector3 pos)
        {
            Transform t = Root(env, "Flag", pos, -20f);
            Part(t, PrimitiveType.Cylinder, "Pole", new Vector3(0f, 3.5f, 0f), new Vector3(0.08f, 3.5f, 0.08f), _lm.steel);
            Part(t, PrimitiveType.Cube, "Cloth", new Vector3(0.75f, 6.4f, 0f), new Vector3(1.5f, 0.9f, 0.02f), _lm.olive, Quaternion.Euler(0f, 0f, -4f));
            Part(t, PrimitiveType.Cube, "Emblem", new Vector3(0.75f, 6.4f, -0.015f), new Vector3(0.5f, 0.5f, 0.01f), _lm.padMark, Quaternion.Euler(0f, 0f, 41f));
        }

        static void LobbyStringLights(Transform env, Vector3 a, Vector3 b, int count)
        {
            Transform r = new GameObject("StringLights").transform;
            r.SetParent(env, false);
            for (int i = 0; i < count; i++)
            {
                float f = i / (float)(count - 1);
                Vector3 p = Vector3.Lerp(a, b, f) + Vector3.down * (Mathf.Sin(f * Mathf.PI) * 0.35f);
                Part(r, PrimitiveType.Sphere, "Bulb", p, Vector3.one * 0.09f, _lm.bulb).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            PointLight(r, "StringGlow", Vector3.Lerp(a, b, 0.5f) + Vector3.down * 0.5f, new Color(1f, 0.74f, 0.42f), 6f, 1.4f);
        }

        // HESCO 방벽 둘레 (뒤·양옆) + 문(차단기·초소) + 모래주머니
        static void LobbyPerimeter(Transform env, Mats m)
        {
            Transform r = new GameObject("Perimeter").transform;
            r.SetParent(env, false);
            const float back = BaseBack, side = BaseSide, front = BaseFront, unit = 1.15f;
            for (float x = -side; x <= side; x += unit)
            {
                if (x > 6.5f && x < 12.5f) continue; // 문 (닫힌 문짝)
                Hesco(r, new Vector3(x, 0f, back), 0f, _rng.NextDouble() < 0.35);
                Hesco(r, new Vector3(x, 0f, front), 0f, _rng.NextDouble() < 0.25);
            }
            for (int s = -1; s <= 1; s += 2)
                for (float z = front + unit; z < back; z += unit)
                    Hesco(r, new Vector3(s * side, 0f, z), 90f, _rng.NextDouble() < 0.2);
            Part(r, PrimitiveType.Cube, "Gate", new Vector3(9.5f, 1.3f, back + 0.2f), new Vector3(6f, 2.6f, 0.15f), _lm.oliveDark);
            // 넘어가지 못하는 벽 (HESCO 위로 올라서도 밖으로 못 나감) — 렌더러 없는 콜라이더
            foreach ((Vector3 center, Vector3 size) in new[]
            {
                (new Vector3(0f, 4f, back + 0.7f), new Vector3(2f * side + 4f, 8f, 0.6f)),
                (new Vector3(0f, 4f, front - 0.7f), new Vector3(2f * side + 4f, 8f, 0.6f)),
                (new Vector3(-side - 0.7f, 4f, (back + front) * 0.5f), new Vector3(0.6f, 8f, back - front + 4f)),
                (new Vector3(side + 0.7f, 4f, (back + front) * 0.5f), new Vector3(0.6f, 8f, back - front + 4f)),
            })
            {
                var wall = new GameObject("BoundaryWall");
                wall.transform.SetParent(r, false);
                wall.transform.localPosition = center;
                wall.AddComponent<BoxCollider>().size = size;
                wall.isStatic = true;
            }
            // 문: 차단기 + 초소
            Part(r, PrimitiveType.Cube, "GateBooth", new Vector3(5.6f, 1.2f, back - 1.6f), new Vector3(1.6f, 2.4f, 1.6f), _lm.olive);
            Part(r, PrimitiveType.Cube, "GateBoothRoof", new Vector3(5.6f, 2.5f, back - 1.6f), new Vector3(2f, 0.15f, 2f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "GateArm", new Vector3(9.5f, 1.05f, back), new Vector3(5.8f, 0.12f, 0.12f), m.hazard);
            Part(r, PrimitiveType.Cube, "GatePost", new Vector3(6.6f, 0.55f, back), new Vector3(0.25f, 1.1f, 0.25f), _lm.steel);
            Beacon(r, new Vector3(5.6f, 2.8f, back - 1.6f), new Color(1f, 0.6f, 0.15f), 5f);
            LobbySandbags(r, new Vector3(-8f, 0f, 24f), 10f, 4f);
            LobbySandbags(r, new Vector3(-20f, 0f, 14f), 80f, 5f);
            // 트럭 (왼쪽)
            Truck(r, m, new Vector3(-13.5f, 0f, 9f), 12f, _lm.olive);
            Truck(r, m, new Vector3(-21f, 0f, -4f), 92f, _lm.olive);
            Part(r, PrimitiveType.Cube, "ContainerStack", new Vector3(-17f, 1.3f, 20f), new Vector3(2.5f, 2.6f, 6f), _lm.oliveDark, Quaternion.Euler(0f, 80f, 0f));
            Part(r, PrimitiveType.Cube, "ContainerStack", new Vector3(-17.3f, 3.9f, 20.2f), new Vector3(2.5f, 2.6f, 6f), m.containerGreen, Quaternion.Euler(0f, 84f, 0f));
            Part(r, PrimitiveType.Cube, "FuelBladder", new Vector3(-23f, 0.45f, 30f), new Vector3(4f, 0.9f, 2.6f), _lm.rubber);
            LobbyCrates(r, new Vector3(-17f, 0f, -8f), 30f);
            LobbyCrates(r, new Vector3(-9f, 0f, -9.5f), -10f);
        }

        // 모래주머니 벽 (둥근 자루를 엇갈려 3단)
        static void LobbySandbags(Transform parent, Vector3 center, float yaw, float length)
        {
            Transform t = Root(parent, "Sandbags", center, yaw);
            int n = Mathf.Max(2, Mathf.RoundToInt(length / 0.6f));
            for (int row = 0; row < 3; row++)
                for (int i = 0; i < n - (row % 2); i++)
                {
                    float x = -length * 0.5f + 0.3f + i * (length - 0.6f) / Mathf.Max(1, n - 1) + (row % 2) * 0.3f;
                    Part(t, PrimitiveType.Capsule, "Bag", new Vector3(x, 0.14f + row * 0.24f, (row == 2 ? 0.08f : 0f)), new Vector3(0.3f, 0.32f, 0.42f),
                        _lm.sandbag, Quaternion.Euler(0f, 0f, 90f));
                }
        }

        static void Hesco(Transform parent, Vector3 pos, float yaw, bool tall)
        {
            float h = tall ? 2.3f : 1.45f;
            Transform t = Root(parent, "Hesco", pos, yaw + (float)(_rng.NextDouble() * 4.0 - 2.0));
            Part(t, PrimitiveType.Cube, "Fill", new Vector3(0f, h * 0.5f, 0f), new Vector3(1.1f, h, 1.1f), _lm.hesco);
            Part(t, PrimitiveType.Cube, "Rim", new Vector3(0f, h + 0.01f, 0f), new Vector3(1.14f, 0.04f, 1.14f), _lm.hescoFrame);
        }

        // 먼 언덕·숲 실루엣 (안개에 묻힌다)
        static void LobbyBackdrop(Transform env)
        {
            Transform r = new GameObject("Backdrop").transform;
            r.SetParent(env, false);
            for (int i = 0; i < 9; i++)
            {
                float x = -140f + i * 35f + (float)(_rng.NextDouble() * 14.0);
                float z = 95f + (float)(_rng.NextDouble() * 40.0);
                Part(r, PrimitiveType.Sphere, "Hill", new Vector3(x, -4f, z), new Vector3(Rand(50f, 80f), Rand(16f, 30f), Rand(30f, 50f)), _lm.hill)
                    .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
            for (int i = 0; i < 34; i++)
            {
                float x = Rand(-60f, 60f), z = Rand(42f, 75f);
                if (Mathf.Abs(x) < 6f && z < 50f) continue;
                float h = Rand(6f, 11f);
                Part(r, PrimitiveType.Cylinder, "Trunk", new Vector3(x, h * 0.2f, z), new Vector3(0.35f, h * 0.2f, 0.35f), _lm.wood);
                GameObject crown = Part(r, PrimitiveType.Sphere, "Crown", new Vector3(x, h * 0.62f, z), new Vector3(h * 0.42f, h * 0.7f, h * 0.42f), _lm.tree);
                crown.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        // ---------------- 걸어 다니는 기지: 시설·줍기·사격장·콜라이더 ----------------

        // 시설 트리거 (E — 각 피어에서 바로 쓰는 LobbyStation). size = 트리거 상자, focus = 포커스 점 높이
        static LobbyStation Station(Transform root, LobbyStation.Kind kind, Vector3 size, float focus, string prompt)
        {
            root.gameObject.layer = Layers.Interactable;
            var col = root.gameObject.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, size.y * 0.5f, 0f);
            col.size = size;
            var st = root.gameObject.AddComponent<LobbyStation>();
            st.kind = kind;
            st.prompt = prompt;
            st.focusHeight = focus;
            return st;
        }

        // 분대 게시판 (E: 로비 메뉴 — 참가자·팀 변경): 다리 둘 + 판 + 명단 줄
        static void LobbySquadBoard(Transform env, GameDatabase db, Vector3 pos, float yaw)
        {
            Transform r = Root(env, "SquadBoardStation", pos, yaw);
            Station(r, LobbyStation.Kind.Squad, new Vector3(2.2f, 2f, 1.6f), 1.4f, "분대 게시판");
            for (int s = -1; s <= 1; s += 2)
                Part(r, PrimitiveType.Cube, "BoardLeg", new Vector3(s * 0.8f, 0.9f, 0f), new Vector3(0.07f, 1.8f, 0.07f), _lm.wood);
            Part(r, PrimitiveType.Cube, "Board", new Vector3(0f, 1.45f, 0.02f), new Vector3(1.7f, 1.05f, 0.05f), _lm.board);
            for (int i = 0; i < 4; i++)
            for (int col = 0; col < 2; col++)
                Part(r, PrimitiveType.Cube, "RosterLine", new Vector3(col == 0 ? -0.4f : 0.4f, 1.5f - i * 0.16f, -0.006f), new Vector3(0.62f, 0.07f, 0.01f),
                    col == 0 ? _lm.padLight : CreateMats().hazard);
            BoardText(r, db, new Vector3(0f, 1.86f, -0.01f), 1.7f, "분대 게시판", "OPERATORS · 팀");
        }

        // 출격 콘솔 (E: 준비 / 출격): 받침 + 기울인 화면 + 초록 등 + 위의 표지판
        static void LobbyDeployConsole(Transform env, GameDatabase db, Vector3 pos)
        {
            Transform r = Root(env, "DeployStation", pos, 0f);
            Station(r, LobbyStation.Kind.Deploy, new Vector3(1.6f, 2f, 1.6f), 1.1f, "출격");
            Part(r, PrimitiveType.Cube, "Stand", new Vector3(0f, 0.5f, 0f), new Vector3(0.7f, 1f, 0.5f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "Top", new Vector3(0f, 1.05f, 0.03f), new Vector3(0.8f, 0.08f, 0.55f), _lm.olive, Quaternion.Euler(-18f, 0f, 0f));
            Part(r, PrimitiveType.Cube, "Screen", new Vector3(0f, 1.1f, 0.0f), new Vector3(0.6f, 0.01f, 0.36f), _lm.screen, Quaternion.Euler(-18f, 0f, 0f));
            Part(r, PrimitiveType.Sphere, "ReadyLamp", new Vector3(0.3f, 1.16f, 0.2f), Vector3.one * 0.07f, _lm.padLight)
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Part(r, PrimitiveType.Cube, "SignPost", new Vector3(0f, 1.6f, 0.3f), new Vector3(0.06f, 1.2f, 0.06f), _lm.steel);
            BoardText(r, db, new Vector3(0f, 2.35f, 0.29f), 1.3f, "출격", "DEPLOY · 준비");
            PointLight(r, "ConsoleGlow", new Vector3(0f, 1.6f, -0.4f), new Color(0.5f, 1f, 0.6f), 3f, 0.8f);
        }

        // 통신 장비 (E: 로비 메뉴의 통신 칸 — 닉네임 · 다른 분대(IP:포트)에 참가): 탁자 + 무전기 더미 + 안테나 + 표지판. 앞면 = 부모 -z (yaw 90 = 갑판 쪽 -x)
        static void LobbyComms(Transform env, GameDatabase db, Vector3 pos, float yaw)
        {
            Transform r = Root(env, "CommsStation", pos, yaw);
            Station(r, LobbyStation.Kind.Comms, new Vector3(1.8f, 2f, 1.4f), 1f, "통신 장비");
            Part(r, PrimitiveType.Cube, "CommsTable", new Vector3(0f, 0.8f, 0.05f), new Vector3(1.5f, 0.06f, 0.75f), _lm.wood);
            for (int i = 0; i < 4; i++)
                Part(r, PrimitiveType.Cube, "Leg", new Vector3(i % 2 == 0 ? -0.68f : 0.68f, 0.4f, i < 2 ? -0.28f : 0.38f), new Vector3(0.06f, 0.8f, 0.06f), _lm.steel);
            Part(r, PrimitiveType.Cube, "RadioBig", new Vector3(-0.3f, 1.06f, 0.2f), new Vector3(0.6f, 0.46f, 0.36f), _lm.oliveDark);
            Part(r, PrimitiveType.Cube, "Screen", new Vector3(-0.3f, 1.08f, 0.015f), new Vector3(0.44f, 0.22f, 0.01f), _lm.screen);
            Part(r, PrimitiveType.Cube, "RadioSmall", new Vector3(0.35f, 0.96f, 0.15f), new Vector3(0.4f, 0.26f, 0.3f), _lm.olive);
            Part(r, PrimitiveType.Cube, "Handset", new Vector3(0.35f, 1.12f, 0.05f), new Vector3(0.22f, 0.05f, 0.07f), _lm.rubber);
            Part(r, PrimitiveType.Sphere, "ReadyLamp", new Vector3(0.05f, 1.15f, 0.02f), Vector3.one * 0.05f, _lm.padLight)
                .GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Part(r, PrimitiveType.Cylinder, "Antenna", new Vector3(0.62f, 1.9f, 0.3f), new Vector3(0.03f, 1.1f, 0.03f), _lm.steel);
            Part(r, PrimitiveType.Cube, "SignPost", new Vector3(-0.62f, 1.5f, 0.36f), new Vector3(0.06f, 1.4f, 0.06f), _lm.steel);
            BoardText(r, db, new Vector3(-0.2f, 2.2f, 0.36f), 1.4f, "통신 장비", "COMMS · 참가 · 닉네임");
            PointLight(r, "CommsGlow", new Vector3(0f, 1.5f, -0.5f), new Color(0.5f, 0.9f, 1f), 3f, 0.7f);
        }

        // 판 + 글자 (표지판과 같지만 부모 기준 자리·방향 — 판의 앞면 = 부모 -z 쪽)
        static void BoardText(Transform parent, GameDatabase db, Vector3 local, float width, string title, string sub)
        {
            Transform r = Empty(parent, "Sign", local);
            r.localRotation = Quaternion.identity;
            Part(r, PrimitiveType.Cube, "SignBoard", new Vector3(0f, 0f, 0.03f), new Vector3(width, 0.5f, 0.04f), _lm.board);
            Part(r, PrimitiveType.Cube, "Stripe", new Vector3(0f, -0.22f, 0.0f), new Vector3(width, 0.04f, 0.045f), CreateMats().hazard);
            var go = new GameObject("Text", typeof(RectTransform), typeof(Canvas));
            var rt = (RectTransform)go.transform;
            rt.SetParent(r, false);
            rt.localPosition = new Vector3(0f, 0.02f, -0.006f);
            rt.sizeDelta = new Vector2(width * 100f, 46f);
            rt.localScale = Vector3.one * 0.01f;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            SignText(rt, title, new Vector2(0f, 6f), 24, db.uiFontBold, new Color(0.95f, 0.93f, 0.86f));
            SignText(rt, sub, new Vector2(0f, -14f), 10, db.uiFontTitle, new Color(1f, 0.8f, 0.42f));
        }

        // 무기 줍기 (무기 정비대 앞, 무한 — 들고 사격장으로): 주무기 테이블 + 근접무기 테이블
        static void LobbyArmory(Transform env, Mats m, GameDatabase db)
        {
            Transform t = Root(env, "Armory", new Vector3(-6.4f, 0f, -2.6f), 90f);
            WeaponTable(t, m, Vector3.zero, db.smg, db.pumpShotgun, db.assaultRifle, db.vector != null ? db.vector : db.smg, db.huntingRifle);
            Transform melee = Root(env, "MeleeRack", new Vector3(-10.4f, 0f, 1.4f), 0f);
            WeaponTable(melee, m, Vector3.zero, db.fireAxe, db.baseballBat, db.machete);
        }

        // 사격장 (오른쪽 앞): 사선(모래주머니 + 탁자 + 탄약) → +z 로 레인 4개, 10~32m 표적 (TargetDummy — 맞으면 쓰러졌다 일어남), 뒤에 흙둔덕
        static void LobbyRange(Transform env, Mats m, GameDatabase db)
        {
            Transform r = new GameObject("FiringRange").transform;
            r.SetParent(env, false);
            const float line = -6.2f;
            float[] lanes = { 16.8f, 20.4f, 24f, 27.6f };
            for (int i = 0; i < lanes.Length; i++)
            {
                float x = lanes[i];
                Part(r, PrimitiveType.Cube, "Bench", new Vector3(x, 0.45f, line + 0.5f), new Vector3(1.6f, 0.9f, 0.6f), _lm.wood);
                Part(r, PrimitiveType.Cube, "LaneMark", new Vector3(x, 0.013f, line + 18f), new Vector3(0.08f, 0.01f, 34f), _lm.padMark);
                // 거리 표지 + 표적 둘 (레인마다 거리가 다름)
                float[] dist = i % 2 == 0 ? new[] { 12f, 28f } : new[] { 18f, 34f };
                foreach (float d in dist)
                {
                    L4DSceneBuilder.Dummy(r, new Vector3(x, 0f, line + d), 180f);
                    Part(r, PrimitiveType.Cube, "DistancePost", new Vector3(x - 0.9f, 0.4f, line + d), new Vector3(0.1f, 0.8f, 0.1f), m.hazard);
                }
            }
            for (int i = 0; i < 3; i++)
                Part(r, PrimitiveType.Cube, "LaneDivider", new Vector3((lanes[i] + lanes[i + 1]) * 0.5f, 0.5f, line + 1.4f), new Vector3(0.08f, 1f, 2.4f), _lm.wood);
            LobbySandbags(r, new Vector3(22.2f, 0f, line + 1.05f), 0f, 13f);
            // 흙둔덕 (표적 뒤)
            Part(r, PrimitiveType.Cube, "Berm", new Vector3(22.2f, 1.4f, 33.2f), new Vector3(14f, 2.8f, 2.4f), _lm.dirt, Quaternion.Euler(-12f, 0f, 0f));
            Transform ammo = Root(r, "RangeAmmo", new Vector3(14.6f, 0f, line - 0.6f), 0f);
            AmmoPile(ammo, m, Vector3.zero);
            LobbySign(env, db, new Vector3(13.6f, 2.2f, line - 1.2f), "사격장", "FIRING RANGE", 1.8f);
            // 사격장 투광등 (표적 쪽)
            Transform lamp = Root(r, "RangeFlood", new Vector3(22.2f, 6f, line - 1.5f), 0f);
            lamp.rotation = Quaternion.LookRotation(new Vector3(22.2f, 0.8f, line + 22f) - lamp.position);
            Part(lamp, PrimitiveType.Cube, "Lamp", Vector3.zero, new Vector3(1.2f, 0.5f, 0.12f), _lm.flood).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            Part(r, PrimitiveType.Cube, "RangeFloodMast", new Vector3(22.2f, 3f, line - 1.6f), new Vector3(0.18f, 6f, 0.18f), _lm.steel);
            var l = lamp.gameObject.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 50f;
            l.spotAngle = 40f;
            l.intensity = 8f;
            l.color = new Color(0.9f, 0.93f, 1f);
        }

        // 가로등 (걸어 다니는 길을 밝힘)
        static void LobbyLamps(Transform env, Mats m)
        {
            foreach (Vector3 p in new[] { new Vector3(-9f, 0f, -6f), new Vector3(4f, 0f, -7.5f), new Vector3(-12f, 0f, 16f), new Vector3(13f, 0f, 9f), new Vector3(-20f, 0f, 6f) })
            {
                Part(env, PrimitiveType.Cube, "LampPole", p + Vector3.up * 2.75f, new Vector3(0.16f, 5.5f, 0.16f), m.pole);
                Part(env, PrimitiveType.Cube, "LampHead", p + new Vector3(0f, 5.45f, 0f), new Vector3(0.5f, 0.12f, 0.3f), _lm.bulb).GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
                PointLight(env, "LampLight", p + Vector3.up * 5.2f, new Color(1f, 0.8f, 0.55f), 15f, 3f);
            }
        }

        // 콜라이더: 기지의 덩어리마다 프리미티브 모양대로 (걸어 다니고 파쿠르로 오를 수 있게). 장식(빛·글자·바닥 무늬·무기 모델·로터·먼 배경)은 뺀다
        static readonly string[] NoCollider =
        {
            "Bulb", "Lamp", "Lens", "PadLight", "Window", "DeckSeam", "Map", "Marker", "Ring", "Emblem", "Cloth", "Blade", "Hub", "TailBlade", "Stencil",
            "Screen", "RadioFace", "Antenna", "Fire", "Flap", "RosterLine", "ReadyLamp", "AntiCollision", "LaneMark", "Stripe", "Dish", "H", "Path", "RangePath",
            "Roof", "Awning", "CamoNet", "Gable", "GableWall", "Beacon", "Flood", "Frame", "Shade", "SignBoard", "Board", "SignPost", "Strut", "Door",
        };

        static void AddLobbyColliders(Transform env)
        {
            int added = 0;
            foreach (MeshFilter mf in env.GetComponentsInChildren<MeshFilter>(true))
            {
                GameObject go = mf.gameObject;
                if (go.GetComponent<Collider>() != null || mf.sharedMesh == null) continue;
                if (System.Array.IndexOf(NoCollider, go.name) >= 0) continue;
                bool skip = false;
                for (Transform t = go.transform; t != null && t != env; t = t.parent)
                    if (t.name == "Backdrop" || t.name.StartsWith("Display_") || t.name == "MainRotor" || t.name == "TailRotor" || t.name == "Sign" || t.name.StartsWith("Sign_")
                        || t.name == "StringLights" || t.GetComponent<Canvas>() != null || t.GetComponent<Interactable>() is WeaponPickup) { skip = true; break; }
                if (skip) continue;
                switch (EnvMeshes.PrimitiveName(mf.sharedMesh)) // 절차 메시로 바뀐 것도 원래 프리미티브 모양의 콜라이더
                {
                    case "Cube": go.AddComponent<BoxCollider>(); break;
                    case "Sphere": go.AddComponent<SphereCollider>(); break;
                    case "Capsule":
                    case "Cylinder": go.AddComponent<CapsuleCollider>(); break;
                    default: continue;
                }
                added++;
            }
            Debug.Log($"[L4D] Lobby colliders: {added}");
        }

        // 표지판: 판 + 노란 띠 + 글자 (월드 공간 uGUI — 프리젠테이션 글꼴)
        static void LobbySign(Transform env, GameDatabase db, Vector3 pos, string title, string sub, float width)
        {
            // 카메라를 향해 (글자 앞면 = -z 쪽에서 보임)
            Vector3 away = pos - LobbyCameraPos;
            away.y = 0f;
            float yaw = Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg;
            Transform r = Root(env, "Sign_" + sub.Split(' ')[0], pos, yaw);
            Part(r, PrimitiveType.Cube, "Board", new Vector3(0f, 0f, 0.03f), new Vector3(width, 0.66f, 0.05f), _lm.board);
            Part(r, PrimitiveType.Cube, "Stripe", new Vector3(0f, -0.29f, 0.0f), new Vector3(width, 0.05f, 0.05f), CreateMats().hazard);
            var go = new GameObject("Text", typeof(RectTransform), typeof(Canvas));
            var rt = (RectTransform)go.transform;
            rt.SetParent(r, false);
            rt.localPosition = new Vector3(0f, 0.02f, -0.006f);
            rt.sizeDelta = new Vector2(width * 100f, 60f);
            rt.localScale = Vector3.one * 0.01f;
            go.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
            SignText(rt, title, new Vector2(0f, 7f), 30, db.uiFontBold, new Color(0.95f, 0.93f, 0.86f));
            SignText(rt, sub, new Vector2(0f, -19f), 12, db.uiFontTitle, new Color(1f, 0.8f, 0.42f));
        }

        static void SignText(RectTransform parent, string text, Vector2 pos, int size, Font font, Color color)
        {
            var go = new GameObject("Label", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchoredPosition = pos;
            rt.sizeDelta = new Vector2(parent.sizeDelta.x, size * 1.4f);
            var t = go.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = color;
            t.text = text;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
        }

        // 로비 전용 후처리 프로필 (게임의 L4D_PostProfile 은 건드리지 않는다)
        static Volume LobbyPost()
        {
            string path = Generated + "/L4D_LobbyPostProfile.asset";
            AssetDatabase.DeleteAsset(path);
            var profile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(profile, path);
            var vignette = profile.Add<Vignette>(true);
            vignette.intensity.Override(0.34f);
            vignette.smoothness.Override(0.5f);
            vignette.color.Override(Color.black);
            var color = profile.Add<ColorAdjustments>(true);
            color.contrast.Override(14f);
            color.saturation.Override(-6f);
            color.colorFilter.Override(new Color(1f, 0.95f, 0.9f));
            color.postExposure.Override(0.3f);
            var bloom = profile.Add<Bloom>(true);
            bloom.intensity.Override(0.65f);
            bloom.threshold.Override(1.0f);
            bloom.scatter.Override(0.72f);
            var tone = profile.Add<Tonemapping>(true);
            tone.mode.Override(TonemappingMode.Neutral);
            var dof = profile.Add<DepthOfField>(true);
            dof.mode.Override(DepthOfFieldMode.Gaussian);
            dof.gaussianStart.Override(45f);
            dof.gaussianEnd.Override(140f);
            dof.gaussianMaxRadius.Override(1f);
            dof.highQualitySampling.Override(true);
            foreach (VolumeComponent c in profile.components) AssetDatabase.AddObjectToAsset(c, profile);
            AssetDatabase.SaveAssets();
            var go = new GameObject("PostProcess");
            var volume = go.AddComponent<Volume>();
            volume.isGlobal = true;
            volume.priority = 10f;
            volume.sharedProfile = profile;
            return volume;
        }
    }
}
