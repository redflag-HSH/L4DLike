using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // PVP "모닥불" (2026-12-02 — 숨은 역할 생존, 예전 배틀로얄 자리): 오픈 미션 "산간 벌목장"을 설원으로(_snow — 지형 칠·식생·조명) 짓고
    //   미션 요소를 걷어낸 뒤(StripMission — 구조 헬기는 남긴다) 기지·나무·장작·제단·보급·사물함·고철·구역·컨트롤러(Holdout)·미니맵을 넣는다.
    //   기지 = 벌목 캠프 오두막촌 한가운데: 모닥불 + 바리케이드 고리(반지름 13m — 사람은 뛰어넘고 좀비는 부숨) + 종 + 도끼 걸이.
    //   벨 수 있는 나무 = 기지 둘레 숲 가장자리 (WoodSource Tree), 통나무 더미 = 제재소·목재 야적장 (Pile), 제단 = 북서쪽 숲속 공터
    public static partial class CampaignBuilder
    {
        // 설원 (모닥불): 지형 칠·식생·바위·조명을 눈 덮인 색으로, 벌목 캠프의 드럼통 불을 치운다 (기지 자리)
        static bool _snow;
        // 제단 공터 패드 번호 (LoggingLayout 이 _snow 일 때 더한다)
        const int AltarPad = 8;

        [MenuItem("L4DLike/Build Holdout (모닥불 · 설원 벌목장)", priority = 7)]
        public static void BuildHoldout()
        {
            _fieldMap = 1;
            _snow = true;
            try { BuildHoldoutScene(); }
            finally { _snow = false; }
        }

        static void BuildHoldoutScene()
        {
            _rng = new System.Random(FieldSeeds[_fieldMap]);
            _terrainAsset = "L4D_Holdout_TerrainData";
            SetFieldSize(160f, 140f, 257, 512);
            GameDatabase db = L4DSceneBuilder.BeginScene(out Scene scene);
            _sounds = db.sounds;
            var c = new Ctx
            {
                level = new GameObject("Level").transform,
                dyn = new GameObject("Dynamic").transform,
                events = new GameObject("Events").transform,
                reverb = new GameObject("ReverbZones").transform,
                db = db,
                m = CreateMats(),
            };
            OpenFieldLevel(c);

            // 구조 헬기는 남긴다 (StripMission 이 FinaleController 와 함께 지우기 전에 떼어 둔다) — 마지막 밤이 끝나면 Holdout 이 착륙시킨다
            var finale = Object.FindAnyObjectByType<FinaleController>();
            Transform heli = finale != null ? finale.rescueVehicle : null;
            Vector3 approach = finale != null ? finale.vehicleApproach : new Vector3(-150f, 60f, 160f);
            Vector3 lz = finale != null ? finale.transform.position : PadCenter(6);
            if (finale != null) finale.rescueVehicle = null;
            StripMission(c);
            OneShotLoot();

            Vector3 basePos = HoldoutBase(c, out Bonfire fire, out AlarmBell bell);
            int trees = HoldoutTrees(c, basePos);
            int piles = HoldoutPiles(c);
            CultAltar altar = HoldoutAltar(c);
            Physics.SyncTransforms();
            int loot = HoldoutLoot(c, basePos);
            int stashes = HoldoutStashes(c, basePos);

            L4DSceneBuilder.BakeNavMesh(c.level.gameObject, "L4D_Holdout_NavMesh", 0.25f);
            ValidateRoute("Holdout", c.flow);
            FieldSpawnZones(_fieldMap);
            int zones = HoldoutZones(basePos);
            SpawnZoneBuilder.Validate("Holdout", basePos);
            L4DSceneBuilder.BuildActors(db, basePos + new Vector3(0f, 0f, -4f), 0f, true); // campaign = 디렉터는 Holdout 이 켠다

            Physics.SyncTransforms();
            var go = new GameObject("[Holdout]");
            var h = go.AddComponent<Holdout>();
            h.fire = fire;
            h.bell = bell;
            h.altar = altar;
            h.mapName = "설원 벌목장";
            h.rescueHeli = heli;
            h.heliApproach = approach;
            h.rescueCenter = lz + Vector3.up * 2f;
            h.rescueSize = new Vector3(20f, 6f, 20f);
            h.mapMin = new Vector2(-PlayHalf, -PlayHalf);
            h.mapSize = PlayHalf * 2f;
            h.snow = true;
            h.minimap = BakeMinimap(h.mapMin, h.mapSize, "Holdout_Minimap");
            Debug.Log($"[L4D] Holdout minimap: {_minimapInfo}");

            // 게임 흐름: 승패는 Holdout 이 정한다 (전멸 판정 끔), 결과 화면 12초 뒤 새 경기 / 기지로
            var flow = Object.FindAnyObjectByType<GameFlow>();
            flow.failWhenAllDown = false;
            flow.restartDelay = 12f;
            var spawn = Object.FindAnyObjectByType<TeamSpawn>();
            spawn.startPrimary = new WeaponData[4];
            Object.FindAnyObjectByType<HUD>().gameObject.AddComponent<HoldoutHUD>();
            TuneHoldoutDirector();

            Debug.Log($"[L4D] Holdout (설원 벌목장): 기지 {basePos} · 나무 {trees} · 통나무 더미 {piles} · 전리품 {loot} · 사물함/상자/고철/락픽 {stashes} · 기지 둘레 구역 {zones}");
            L4DSceneBuilder.SaveScene(scene, L4DSceneBuilder.HoldoutPath);
        }

        static void TuneHoldoutDirector()
        {
            var d = Object.FindAnyObjectByType<AIDirector>();
            if (d == null) return;
            d.autoActivate = false;
            d.prePopulation = 30;
            d.sleepChance = 0.5f;
            d.maxCommons = 45;
            d.roarCooldown = new Vector2(55f, 85f);
            d.roarMobMinDistance = 20f;
            d.roarMobMaxDistance = 45f;
            d.mobMinDistance = 25f;
            d.mobMaxDistance = 45f;
            d.mobAheadBias = 0f;
            d.mobSize = new Vector2Int(12, 20);
            d.despawnDistance = 120f;
            d.preSpecialMax = 3;
            d.commonsPerSpecial = 16;
            d.maxSpecials = 2;
        }

        // ---------------- 설원 ----------------

        static void SnowLighting()
        {
            // 흐린 설원 한낮: 차갑고 밝은 빛, 하얀 안개 (밤은 Holdout 이 런타임에 어둡게)
            Lighting(new Color(0.9f, 0.94f, 1f), 1.0f, new Vector3(32f, -125f, 0f),
                new Color(0.62f, 0.68f, 0.76f), new Color(0.5f, 0.54f, 0.58f), new Color(0.34f, 0.36f, 0.38f), new Color(0.76f, 0.8f, 0.85f), 0.0135f);
        }

        static TerrainLayer[] SnowLayers(string dir) => new[]
        {
            Layer(dir, "Snow_Fresh", new Color(0.86f, 0.89f, 0.93f), 8f),
            Layer(dir, "Snow_Packed", new Color(0.72f, 0.75f, 0.8f), 7f),
            Layer(dir, "Snow_Mud", new Color(0.4f, 0.37f, 0.35f), 6f),
            Layer(dir, "Snow_Road", new Color(0.42f, 0.44f, 0.47f), 5f),
        };

        static void SnowMats(Field f)
        {
            f.trunk = Mat("F4_Trunk", new Color(0.2f, 0.15f, 0.11f));
            f.leafA = Mat("F4_LeafA", new Color(0.22f, 0.32f, 0.27f));      // 짙은 침엽 (눈 조금)
            f.leafB = Mat("F4_LeafB", new Color(0.66f, 0.72f, 0.75f), 0.3f); // 눈 덮인 가지
            f.leafC = Mat("F4_LeafC", new Color(0.45f, 0.53f, 0.52f));
            f.rock = Mat("F4_Rock", new Color(0.6f, 0.62f, 0.66f), 0.25f);
        }

        // ---------------- 기지 ----------------

        // 벌목 캠프(패드 1) 오두막 줄 사이: 모닥불 · 바리케이드 고리 · 종 · 도끼 걸이 · 진통제. 반환 = 모닥불 자리 (땅)
        static Vector3 HoldoutBase(Ctx c, out Bonfire fire, out AlarmBell bell)
        {
            Vector3 o = PadCenter(1);
            Vector3 center = G(o.x - 2f, o.z + 5f);
            Transform props = Root(c.level, "HoldoutBase", center, 0f);
            Material stone = _f.rock, log = _logMat != null ? _logMat : _f.wood;

            // 화덕: 돌 고리 + 엇갈린 통나무 (장식, 콜라이더 없음)
            for (int i = 0; i < 11; i++)
            {
                float a = i / 11f * Mathf.PI * 2f;
                Part(props, PrimitiveType.Sphere, "PitStone", new Vector3(Mathf.Cos(a) * 1.05f, 0.12f, Mathf.Sin(a) * 1.05f), new Vector3(0.42f, 0.28f, 0.38f), stone);
            }
            for (int i = 0; i < 3; i++)
                Part(props, PrimitiveType.Cylinder, "PitLog", new Vector3(0f, 0.18f, 0f), new Vector3(0.22f, 0.75f, 0.22f), log, Quaternion.Euler(80f, i * 60f, 0f));
            // 둘레 통나무 의자
            for (int i = 0; i < 4; i++)
            {
                float a = (i * 90f + 45f) * Mathf.Deg2Rad;
                Box(props, "LogSeat", new Vector3(Mathf.Cos(a) * 3.1f, 0.22f, Mathf.Sin(a) * 3.1f), new Vector3(0.45f, 0.44f, 2.2f), log, -i * 90f - 45f);
            }

            // 모닥불 (상호작용 + 불·빛·소리)
            var fg = new GameObject("Bonfire") { layer = Layers.Interactable };
            fg.transform.SetParent(c.dyn, false);
            fg.transform.position = center;
            var fcol = fg.AddComponent<BoxCollider>();
            fcol.isTrigger = true;
            fcol.center = new Vector3(0f, 0.6f, 0f);
            fcol.size = new Vector3(2.6f, 1.4f, 2.6f);
            fire = fg.AddComponent<Bonfire>();
            fire.holdDuration = 1.2f;

            // 바리케이드 고리 (반지름 13m, 14칸)
            const float ring = 13f;
            const int count = 14;
            Material plank = Mat("H_Plank", new Color(0.38f, 0.28f, 0.19f));
            Material post = Mat("H_Post", new Color(0.26f, 0.19f, 0.13f));
            float seg = 2f * Mathf.PI * ring / count;
            for (int i = 0; i < count; i++)
            {
                float a = i / (float)count * 360f;
                Vector3 dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
                Vector3 p = center + dir * ring;
                p = G(p.x, p.z);
                BarricadeSegment(c, $"Barricade_{i:00}", p, a, seg - 0.1f, plank, post); // 로컬 x(폭) = 고리의 접선
            }

            // 종 (모닥불 북동쪽)
            Vector3 bp = G(center.x + 5f, center.z + 4f);
            Transform belT = Root(c.level, "BellFrame", bp, 30f);
            Box(belT, "BellPostL", new Vector3(-0.8f, 1.4f, 0f), new Vector3(0.18f, 2.8f, 0.18f), post);
            Box(belT, "BellPostR", new Vector3(0.8f, 1.4f, 0f), new Vector3(0.18f, 2.8f, 0.18f), post);
            Part(belT, PrimitiveType.Cube, "BellBeam", new Vector3(0f, 2.8f, 0f), new Vector3(1.9f, 0.18f, 0.2f), post);
            Material brass = Mat("H_Bell", new Color(0.55f, 0.42f, 0.18f), 0.6f, 0.7f);
            Part(belT, PrimitiveType.Sphere, "Bell", new Vector3(0f, 2.35f, 0f), new Vector3(0.62f, 0.66f, 0.62f), brass);
            Part(belT, PrimitiveType.Cylinder, "BellLip", new Vector3(0f, 2.08f, 0f), new Vector3(0.72f, 0.06f, 0.72f), brass);
            var bg = new GameObject("AlarmBell") { layer = Layers.Interactable };
            bg.transform.SetParent(c.dyn, false);
            bg.transform.position = bp;
            var bcol = bg.AddComponent<BoxCollider>();
            bcol.isTrigger = true;
            bcol.center = new Vector3(0f, 1.6f, 0f);
            bcol.size = new Vector3(2f, 2.6f, 1.2f);
            bell = bg.AddComponent<AlarmBell>();
            bell.prompt = "종을 울린다 (모두를 부른다)";

            // 도끼 걸이 (모닥불 남서쪽): 근접무기가 있어야 나무를 벤다 — 아침마다 다시 채워진다
            Vector3 rp = G(center.x - 5.5f, center.z - 3f);
            Transform rack = Root(c.level, "AxeRack", rp, 120f);
            Box(rack, "Table", new Vector3(0f, 0.42f, 0f), new Vector3(2.2f, 0.84f, 0.8f), _f.wood);
            Transform rackDyn = Root(c.dyn, "AxeRackItems", rp + Vector3.up * 0.85f, 120f);
            L4DSceneBuilder.Pickup(rackDyn, c.db.fireAxe, new Vector3(-0.6f, 0.05f, 0f), 2);
            L4DSceneBuilder.Pickup(rackDyn, c.db.machete, new Vector3(0.5f, 0.05f, 0f), 2);
            L4DSceneBuilder.Item(rackDyn, ItemType.Pills, new Vector3(0.95f, 0.05f, 0.2f), 1);
            LockpickFactory.PlaceLockpicks(rackDyn, new Vector3(0.95f, 0.05f, -0.2f), 0f, 1, 1);

            Hint(c.events, center + Vector3.up * 2f, new Vector3(26f, 8f, 26f), "기지: 모닥불을 꺼뜨리지 마라 · 바리케이드는 뛰어넘을 수 있다 (좀비는 부순다 — 공용 고철로 보강) · 종 = 모두를 부른다");
            return center;
        }

        // 바리케이드 한 칸: 기둥 2(장식) + 판자 3(내구에 따라 떨어짐) + 막는 상자 콜라이더 + 홀드 트리거 + NavMesh 장애물(꺼진 채 저장, 시작할 때 켬)
        static void BarricadeSegment(Ctx c, string name, Vector3 pos, float yaw, float width, Material plank, Material post)
        {
            Transform r = Root(c.dyn, name, pos, yaw);
            r.gameObject.layer = Layers.Interactable;
            var trig = r.gameObject.AddComponent<BoxCollider>();
            trig.isTrigger = true;
            trig.center = new Vector3(0f, 0.7f, 0f);
            trig.size = new Vector3(width, 1.4f, 1.6f);
            var b = r.gameObject.AddComponent<Barricade>();
            b.holdDuration = 3f;
            for (int s = -1; s <= 1; s += 2)
            {
                GameObject p = Part(r, PrimitiveType.Cube, "Post", new Vector3(s * width * 0.5f, 0.6f, 0f), new Vector3(0.16f, 1.3f, 0.16f), post);
                p.isStatic = false;
            }
            Transform planks = Empty(r, "Planks", Vector3.zero);
            float[] ys = { 0.28f, 0.62f, 0.96f };
            for (int i = 0; i < ys.Length; i++)
            {
                GameObject p = Part(planks, PrimitiveType.Cube, "Plank", new Vector3(0f, ys[i], (i % 2 == 0 ? 0.03f : -0.03f)), new Vector3(width + 0.1f, 0.22f, 0.08f), plank,
                    Quaternion.Euler(0f, 0f, i == 1 ? 3f : -2f));
                p.isStatic = false;
            }
            var block = new GameObject("Block");
            block.transform.SetParent(r, false);
            block.transform.localPosition = new Vector3(0f, 0.55f, 0f);
            var bc = block.AddComponent<BoxCollider>();
            bc.size = new Vector3(width, 1.1f, 0.3f);
            var obs = r.gameObject.AddComponent<NavMeshObstacle>();
            obs.shape = NavMeshObstacleShape.Box;
            // 위아래로 넉넉히 (비탈에서 칸 끝의 땅이 높거나 낮아도 NavMesh 를 깎게 — 1.2m 로는 틈이 남았다)
            obs.center = new Vector3(0f, 0.3f, 0f);
            obs.size = new Vector3(width + 0.2f, 4f, 0.5f);
            obs.carving = true;
            obs.carveOnlyStationary = false;
            obs.enabled = false;
            b.planks = planks;
            b.blockers = new Collider[] { bc };
            b.obstacle = obs;
        }

        // ---------------- 나무 · 통나무 ----------------

        // 벨 수 있는 나무: 기지 둘레 숲 가장자리 (기지에서 22~60m) + 맵 곳곳 숲. 서로 4m, 기존 콜라이더와 겹치지 않게
        static int HoldoutTrees(Ctx c, Vector3 basePos)
        {
            Physics.SyncTransforms();
            Transform root = new GameObject("ChoppableTrees").transform;
            root.SetParent(c.dyn, false);
            (float x, float z, float r, int n)[] groves =
            {
                (-108f, 22f, 14f, 6), (-62f, -4f, 14f, 5), (-122f, -40f, 14f, 5), (-74f, -52f, 14f, 5), (-50f, 30f, 18f, 5),
                (-24f, -36f, 14f, 4), (-124f, -66f, 14f, 3), (40f, 40f, 20f, 3), (-40f, -62f, 16f, 3), (2f, 102f, 18f, 3),
            };
            var placed = new List<Vector2>();
            int n = 0;
            foreach (var g in groves)
            {
                int got = 0;
                for (int tries = 0; tries < 120 && got < g.n; tries++)
                {
                    float a = Rand(0f, Mathf.PI * 2f), d = Mathf.Sqrt(Rand(0f, 1f)) * g.r;
                    float x = g.x + Mathf.Cos(a) * d, z = g.z + Mathf.Sin(a) * d;
                    var p = new Vector2(x, z);
                    if (Vector2.Distance(p, new Vector2(basePos.x, basePos.z)) < 20f) continue;
                    if (!FreeSpot(x, z, 2.5f)) continue;
                    bool near = false;
                    foreach (Vector2 q in placed)
                        if ((q - p).sqrMagnitude < 16f) near = true;
                    if (near) continue;
                    Vector3 gp = G(x, z);
                    if (BlockedNotTerrain(gp + Vector3.up * 1f, gp + Vector3.up * 3f, 1.1f)) continue;
                    placed.Add(p);
                    ChoppableTree(root, $"Tree_{n:00}", gp, Rand(0f, 360f));
                    got++;
                    n++;
                }
            }
            return n;
        }

        // 지형을 뺀 환경 콜라이더와 겹치나 (나무 자리 — 지형 콜라이더는 늘 닿으니 뺀다)
        static readonly Collider[] _overlap = new Collider[16];
        static bool BlockedNotTerrain(Vector3 a, Vector3 b, float r)
        {
            int n = Physics.OverlapCapsuleNonAlloc(a, b, r, _overlap, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (!(_overlap[i] is TerrainCollider)) return true;
            return false;
        }

        static void ChoppableTree(Transform parent, string name, Vector3 pos, float fallYaw)
        {
            Transform r = Root(parent, name, pos, 0f);
            var ws = r.gameObject.AddComponent<WoodSource>();
            ws.kind = WoodSource.Kind.Tree;
            ws.hitsToFell = 4;
            ws.logs = 3;
            ws.fallYaw = fallYaw;
            float scale = Rand(0.85f, 1.15f);
            Part(r, PrimitiveType.Cylinder, "Stump", new Vector3(0f, 0.22f, 0f), new Vector3(0.52f, 0.22f, 0.52f), _f.trunk).isStatic = false;
            Transform standing = Empty(r, "Standing", Vector3.zero);
            GameObject trunk = Part(standing, PrimitiveType.Cylinder, "Trunk", new Vector3(0f, 2.4f * scale, 0f), new Vector3(0.42f, 2.4f * scale, 0.42f), _f.trunk);
            var cap = trunk.AddComponent<CapsuleCollider>(); // 베는 판정 (환경 레이어)
            cap.radius = 0.5f;
            cap.height = 2f;
            // 침엽수 수관: 아래가 넓은 층 셋 (눈 덮인 가지 = 위쪽)
            for (int i = 0; i < 3; i++)
            {
                float y = (2.6f + i * 1.35f) * scale, w = (2.5f - i * 0.65f) * scale;
                Part(standing, PrimitiveType.Sphere, "Crown", new Vector3(0f, y, 0f), new Vector3(w, 1.5f * scale, w), i == 0 ? _f.leafA : _f.leafB);
            }
            Part(standing, PrimitiveType.Sphere, "CrownTop", new Vector3(0f, 6.4f * scale, 0f), new Vector3(0.7f * scale, 1.2f * scale, 0.7f * scale), _f.leafB);
            ws.standing = standing;
            // 쓰러진 뒤의 통나무 (쓰러지는 쪽 2.4m)
            Vector3 dir = Quaternion.Euler(0f, fallYaw, 0f) * Vector3.forward;
            Transform logs = Empty(r, "Logs", dir * 2.4f + Vector3.up * 0.18f);
            logs.rotation = Quaternion.Euler(0f, fallYaw, 0f);
            for (int i = 0; i < 3; i++)
                Part(logs, PrimitiveType.Cylinder, "Log", new Vector3((i - 1) * 0.36f, i == 1 ? 0.28f : 0f, Rand(-0.2f, 0.2f)), new Vector3(0.32f, 0.9f, 0.32f), _f.trunk, Quaternion.Euler(90f, 0f, 0f));
            ws.logVisuals = logs;
            // 줍기 트리거는 루트 아래 (통나무 묶음의 자식이면 남은 수만큼 켜고 끌 때 같이 꺼진다)
            var zone = new GameObject("LogZone") { layer = Layers.Interactable };
            zone.transform.SetParent(r, false);
            zone.transform.localPosition = logs.localPosition;
            zone.transform.rotation = logs.rotation;
            var zc = zone.AddComponent<BoxCollider>();
            zc.isTrigger = true;
            zc.center = new Vector3(0f, 0.3f, 0f);
            zc.size = new Vector3(1.8f, 1.2f, 2.2f);
            foreach (Transform t in r.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
        }

        // 통나무 더미 (아침마다 3개): 제재소·목재 야적장·오두막촌 장작더미 옆
        static int HoldoutPiles(Ctx c)
        {
            Transform root = new GameObject("WoodPiles").transform;
            root.SetParent(c.dyn, false);
            Vector3 saw = PadCenter(2), yard = PadCenter(5), camp = PadCenter(1), ranger = PadCenter(4);
            Vector3[] spots =
            {
                G(saw.x - 14f, saw.z - 2f), G(saw.x + 20f, saw.z - 8f), G(yard.x - 8f, yard.z - 2f), G(yard.x + 10f, yard.z - 4f),
                G(camp.x - 30f, camp.z + 6f), G(ranger.x + 12f, ranger.z - 10f),
            };
            int n = 0;
            foreach (Vector3 s in spots)
            {
                Vector3 p = s;
                // 비어 있는 자리로 조금씩 옮긴다
                for (int t = 0; t < 12 && Physics.CheckBox(p + Vector3.up * 0.5f, new Vector3(0.9f, 0.4f, 1.2f), Quaternion.identity, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore); t++)
                    p = G(s.x + Rand(-6f, 6f), s.z + Rand(-6f, 6f));
                Transform r = Root(root, $"WoodPile_{n:00}", p, Rand(0f, 180f));
                var ws = r.gameObject.AddComponent<WoodSource>();
                ws.kind = WoodSource.Kind.Pile;
                ws.logs = 3;
                Transform logs = Empty(r, "Logs", Vector3.up * 0.18f);
                for (int i = 0; i < 3; i++)
                    Part(logs, PrimitiveType.Cylinder, "Log", new Vector3((i - 1) * 0.36f, i == 1 ? 0.3f : 0f, 0f), new Vector3(0.32f, 0.85f, 0.32f), _logMat != null ? _logMat : _f.wood, Quaternion.Euler(90f, 0f, 0f));
                ws.logVisuals = logs;
                var zone = new GameObject("LogZone") { layer = Layers.Interactable };
                zone.transform.SetParent(r, false);
                var zc = zone.AddComponent<BoxCollider>();
                zc.isTrigger = true;
                zc.center = new Vector3(0f, 0.4f, 0f);
                zc.size = new Vector3(1.6f, 1.2f, 2f);
                foreach (Transform t in r.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
                n++;
            }
            return n;
        }

        // ---------------- 제단 ----------------

        static CultAltar HoldoutAltar(Ctx c)
        {
            Vector3 o = PadCenter(AltarPad);
            Transform r = Root(c.level, "CultAltar", o, 35f);
            Material dark = Mat("H_AltarStone", new Color(0.18f, 0.17f, 0.18f), 0.25f);
            Material cloth = Mat("H_AltarCloth", new Color(0.42f, 0.05f, 0.05f), 0.2f);
            Material candle = Mat("H_Candle", new Color(1f, 0.85f, 0.6f), 0.3f, 0f, new Color(1f, 0.55f, 0.2f) * 2.5f);
            Box(r, "Slab", new Vector3(0f, 0.45f, 0f), new Vector3(1.8f, 0.9f, 0.9f), dark);
            Part(r, PrimitiveType.Cube, "Cloth", new Vector3(0f, 0.92f, 0f), new Vector3(1.4f, 0.04f, 1f), cloth);
            Box(r, "Totem", new Vector3(0f, 1.6f, -0.65f), new Vector3(0.35f, 3.2f, 0.35f), dark);
            Part(r, PrimitiveType.Cube, "TotemArm", new Vector3(0f, 2.7f, -0.65f), new Vector3(1.6f, 0.2f, 0.2f), dark, Quaternion.Euler(0f, 0f, 15f));
            Part(r, PrimitiveType.Sphere, "Skull", new Vector3(0f, 3.35f, -0.65f), new Vector3(0.38f, 0.42f, 0.4f), Mat("H_Bone", new Color(0.82f, 0.78f, 0.68f)));
            for (int i = 0; i < 5; i++)
            {
                float a = (i / 5f) * Mathf.PI * 2f;
                Part(r, PrimitiveType.Cylinder, "Candle", new Vector3(Mathf.Cos(a) * 1.4f, 0.15f, Mathf.Sin(a) * 1.1f + 0.4f), new Vector3(0.08f, 0.15f, 0.08f), candle);
            }
            var lg = new GameObject("AltarLight");
            lg.transform.SetParent(r, false);
            lg.transform.localPosition = new Vector3(0f, 1.4f, 0.4f);
            var l = lg.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = new Color(1f, 0.3f, 0.2f);
            l.range = 7f;
            l.intensity = 1.6f;

            var ag = new GameObject("Altar") { layer = Layers.Interactable };
            ag.transform.SetParent(c.dyn, false);
            ag.transform.position = o;
            ag.transform.rotation = r.rotation;
            var col = ag.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.9f, 0.4f);
            col.size = new Vector3(2.4f, 1.8f, 2f);
            var altar = ag.AddComponent<CultAltar>();
            altar.prompt = "기묘한 제단에 손을 얹는다 (홀드)";
            altar.holdDuration = 3f;
            return altar;
        }

        // ---------------- 전리품 · 보급 ----------------

        enum HoldLoot { Smg, Vector, Shotgun, Rifle, Hunting, Axe, Bat, Machete, Pills, Medkit, Ammo, ArmorLight, ArmorRig, Frag, Smoke, Molotov, Lockpicks, Scrap }

        static readonly (HoldLoot kind, float weight)[] HoldLootTable =
        {
            (HoldLoot.Smg, 9f), (HoldLoot.Vector, 4f), (HoldLoot.Shotgun, 8f), (HoldLoot.Rifle, 6f), (HoldLoot.Hunting, 3f),
            (HoldLoot.Axe, 9f), (HoldLoot.Bat, 5f), (HoldLoot.Machete, 7f),
            (HoldLoot.Pills, 10f), (HoldLoot.Medkit, 6f), (HoldLoot.Ammo, 12f),
            (HoldLoot.ArmorLight, 3f), (HoldLoot.ArmorRig, 3f), (HoldLoot.Frag, 3f), (HoldLoot.Smoke, 3f), (HoldLoot.Molotov, 3f),
            (HoldLoot.Lockpicks, 7f), (HoldLoot.Scrap, 8f),
        };

        static HoldLoot RollHoldLoot()
        {
            float sum = 0f;
            foreach (var e in HoldLootTable) sum += e.weight;
            float r = Rand(0f, sum);
            foreach (var e in HoldLootTable)
            {
                r -= e.weight;
                if (r <= 0f) return e.kind;
            }
            return HoldLoot.Pills;
        }

        // 전리품 하나 (부모 로컬, 바닥 높이). 아침마다 다시 생긴다 (RestockAll)
        static void PlaceHoldLoot(Transform parent, Ctx c, Vector3 local, float yaw, HoldLoot kind)
        {
            Transform t = Root(parent, "Loot", parent.TransformPoint(local), parent.eulerAngles.y + yaw);
            GameDatabase db = c.db;
            void Weapon(WeaponData w)
            {
                if (w != null) L4DSceneBuilder.Pickup(t, w, new Vector3(0f, 0.12f, 0f), 1);
            }
            void Gear(string id)
            {
                GearData g = db.FindGear(id);
                if (g != null) GearFactory.Place(t, g, Vector3.zero, 90f);
            }
            switch (kind)
            {
                case HoldLoot.Smg: Weapon(db.smg); break;
                case HoldLoot.Vector: Weapon(db.vector != null ? db.vector : db.smg); break;
                case HoldLoot.Shotgun: Weapon(db.pumpShotgun); break;
                case HoldLoot.Rifle: Weapon(db.assaultRifle); break;
                case HoldLoot.Hunting: Weapon(db.huntingRifle); break;
                case HoldLoot.Axe: Weapon(db.fireAxe); break;
                case HoldLoot.Bat: Weapon(db.baseballBat); break;
                case HoldLoot.Machete: Weapon(db.machete); break;
                case HoldLoot.Pills: L4DSceneBuilder.Item(t, ItemType.Pills, Vector3.zero, 1); break;
                case HoldLoot.Medkit: L4DSceneBuilder.Item(t, ItemType.Medkit, Vector3.zero, 1); break;
                case HoldLoot.Ammo:
                    AmmoPile(t, c.m, Vector3.zero);
                    t.GetComponentInChildren<global::L4D.AmmoPile>().uses = 1;
                    break;
                case HoldLoot.ArmorLight: Gear("Armor_Light"); break;
                case HoldLoot.ArmorRig: Gear("Armor_AmmoRig"); break;
                case HoldLoot.Frag: L4DSceneBuilder.Throwable(t, ThrowableType.Frag, Vector3.zero, 1); break;
                case HoldLoot.Smoke: L4DSceneBuilder.Throwable(t, ThrowableType.Smoke, Vector3.zero, 1); break;
                case HoldLoot.Molotov: L4DSceneBuilder.Throwable(t, ThrowableType.Molotov, Vector3.zero, 1); break;
                case HoldLoot.Lockpicks: LockpickFactory.PlaceLockpicks(t, Vector3.zero, 0f, 2, 1); break;
                case HoldLoot.Scrap: ScrapPile(t, Vector3.zero, 1); break;
            }
        }

        // 고철 더미 (E = 공용 고철 +n)
        static ScrapPickup ScrapPile(Transform parent, Vector3 local, int amount)
        {
            var go = new GameObject("ScrapPile") { layer = Layers.Interactable };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.2f, 0f);
            col.size = new Vector3(0.9f, 0.5f, 0.7f);
            Material rust = Mat("H_Scrap", new Color(0.42f, 0.27f, 0.17f), 0.35f, 0.5f);
            Material metal = Mat("H_ScrapSteel", new Color(0.5f, 0.52f, 0.54f), 0.45f, 0.7f);
            Part(go.transform, PrimitiveType.Cube, "Sheet", new Vector3(0f, 0.06f, 0f), new Vector3(0.7f, 0.05f, 0.5f), rust, Quaternion.Euler(0f, 20f, 6f)).isStatic = false;
            Part(go.transform, PrimitiveType.Cylinder, "Pipe", new Vector3(0.1f, 0.14f, 0.05f), new Vector3(0.08f, 0.32f, 0.08f), metal, Quaternion.Euler(90f, 40f, 0f)).isStatic = false;
            Part(go.transform, PrimitiveType.Cube, "Bracket", new Vector3(-0.18f, 0.16f, -0.1f), new Vector3(0.22f, 0.18f, 0.08f), rust, Quaternion.Euler(10f, -30f, 20f)).isStatic = false;
            var s = go.AddComponent<ScrapPickup>();
            s.amount = amount;
            return s;
        }

        // 집 안(구석 2곳) + 들판 보급 상자 24곳 (기지에서 25m 밖). 같은 시드라 매번 같은 배치
        static int HoldoutLoot(Ctx c, Vector3 basePos)
        {
            Transform root = new GameObject("HoldLoot").transform;
            root.SetParent(c.dyn, false);
            int n = 0;
            foreach ((Transform house, float w, float d) in _houses)
            {
                if (house == null) continue;
                float ix = w * 0.5f - 1.1f, iz = d * 0.5f - 1.1f;
                Vector3[] corners = { new Vector3(-ix, 0.1f, -iz), new Vector3(ix, 0.1f, -iz) };
                foreach (Vector3 corner in corners)
                {
                    PlaceHoldLoot(house, c, corner, Rand(0f, 360f), RollHoldLoot());
                    n++;
                }
            }
            Material crate = Mat("H_SupplyCrate", new Color(0.3f, 0.33f, 0.24f));
            Material band = Mat("H_SupplyBand", new Color(0.72f, 0.6f, 0.2f));
            var spots = new List<Vector2>();
            for (int i = 0; i < 4000 && spots.Count < 24; i++)
            {
                float x = Rand(-PlayHalf + 8f, PlayHalf - 8f), z = Rand(-PlayHalf + 8f, PlayHalf - 8f);
                if (!FreeSpot(x, z, 3f)) continue;
                var p = new Vector2(x, z);
                if (Vector2.Distance(p, new Vector2(basePos.x, basePos.z)) < 25f) continue;
                bool near = false;
                foreach (Vector2 q in spots)
                    if (Vector2.Distance(p, q) < 20f) near = true;
                if (near) continue;
                Vector3 g = G(x, z);
                if (Physics.CheckBox(g + Vector3.up * 0.5f, new Vector3(0.8f, 0.4f, 0.6f), Quaternion.identity, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                spots.Add(p);
                Transform box = Root(root, "SupplyCrate", g, Rand(0f, 360f));
                Box(box, "Crate", new Vector3(0f, 0.3f, 0f), new Vector3(1.3f, 0.6f, 0.9f), crate);
                Part(box, PrimitiveType.Cube, "Band", new Vector3(0f, 0.3f, 0f), new Vector3(1.32f, 0.12f, 0.92f), band);
                PlaceHoldLoot(box, c, new Vector3(0f, 0.6f, 0f), 0f, RollHoldLoot());
                n++;
            }
            return n;
        }

        // 락픽 사물함·보급 상자(고철 + 좋은 보급) · 고철 더미 · 락픽 — 거점마다. 빈 자리를 찾아 놓는다
        static int HoldoutStashes(Ctx c, Vector3 basePos)
        {
            GameDatabase db = c.db;
            LockedContainer.Loot Scrap(int k) => new LockedContainer.Loot { kind = LockedContainer.LootKind.Scrap, count = k };
            int n = 0;
            void Locker(int pad, string name, params LockedContainer.Loot[] loot)
            {
                if (FreeNear(PadCenter(pad), 6f, _f.pads[pad].r - 2f, new Vector3(0.4f, 1f, 0.4f), out Vector3 p, out float yaw))
                {
                    LockpickFactory.Locker(c.level, c.dyn, name, p, yaw, loot);
                    n++;
                }
            }
            void Crate(int pad, string name, params LockedContainer.Loot[] loot)
            {
                if (FreeNear(PadCenter(pad), 6f, _f.pads[pad].r - 2f, new Vector3(0.7f, 0.4f, 0.5f), out Vector3 p, out float yaw))
                {
                    LockpickFactory.SupplyBox(c.level, c.dyn, name, p, yaw, loot);
                    n++;
                }
            }
            Locker(2, "Locker_Sawmill", Scrap(2), LockpickFactory.Picks(1), LockpickFactory.Item(ItemType.Pills));
            Crate(2, "Crate_Sawmill", LockpickFactory.Weapon(db.pumpShotgun), Scrap(2), LockpickFactory.Item(ItemType.Medkit));
            Locker(4, "Locker_Ranger", Scrap(2), LockpickFactory.Weapon(db.smg), LockpickFactory.Item(ItemType.Throwable, ThrowableType.Frag));
            Crate(5, "Crate_Yard", LockpickFactory.Weapon(db.assaultRifle), Scrap(3), LockpickFactory.Item(ItemType.Throwable, ThrowableType.Molotov));
            Locker(7, "Locker_Truck", Scrap(1), LockpickFactory.Item(ItemType.Medkit), LockpickFactory.Picks(2));
            Crate(3, "Crate_Lookout", LockpickFactory.Weapon(db.huntingRifle), Scrap(2));
            Locker(0, "Locker_Start", Scrap(1), LockpickFactory.Item(ItemType.Pills), LockpickFactory.Picks(1));

            // 락픽 (거점마다 하나, 아침마다 다시) · 고철 더미 (길가 차 옆 + 거점)
            Transform root = new GameObject("HoldStash").transform;
            root.SetParent(c.dyn, false);
            foreach (int pad in new[] { 0, 2, 4, 7 })
                if (FreeNear(PadCenter(pad), 4f, _f.pads[pad].r - 2f, new Vector3(0.3f, 0.2f, 0.3f), out Vector3 p, out float _))
                {
                    LockpickFactory.PlaceLockpicks(root, root.InverseTransformPoint(p), 0f, 2, 1);
                    n++;
                }
            foreach (var car in LoggingCars)
            {
                Vector3 p = G(car.x + 2.6f, car.z + 1.5f);
                if (Physics.CheckBox(p + Vector3.up * 0.3f, new Vector3(0.5f, 0.25f, 0.4f), Quaternion.identity, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                Transform t = Root(root, "ScrapSpot", p, Rand(0f, 360f));
                ScrapPile(t, Vector3.zero, 1);
                n++;
            }
            return n;
        }

        // c 둘레 rMin~rMax 에서 halfExtents 상자가 비어 있고 땅이 평평한 자리 (yaw = c 를 등지게)
        static bool FreeNear(Vector3 c, float rMin, float rMax, Vector3 halfExtents, out Vector3 pos, out float yaw)
        {
            rMax = Mathf.Max(rMin + 1f, rMax);
            for (int i = 0; i < 80; i++)
            {
                float a = Rand(0f, Mathf.PI * 2f), d = Rand(rMin, rMax);
                Vector3 p = G(c.x + Mathf.Cos(a) * d, c.z + Mathf.Sin(a) * d);
                if (Mathf.Abs(H(p.x + 1f, p.z) - p.y) > 0.25f || Mathf.Abs(H(p.x, p.z + 1f) - p.y) > 0.25f) continue;
                if (Physics.CheckBox(p + Vector3.up * (halfExtents.y + 0.05f), halfExtents + new Vector3(0.3f, 0f, 0.3f), Quaternion.identity, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                pos = p;
                Vector3 out_ = p - c;
                yaw = Mathf.Atan2(out_.x, out_.z) * Mathf.Rad2Deg + 180f;
                return true;
            }
            pos = c;
            yaw = 0f;
            return false;
        }

        // 기지 둘레 호드 구역 (밤 웨이브·방화범 — 모닥불에서 34m 고리 6곳). 기지 24m 안의 구역은 지운다
        static int HoldoutZones(Vector3 basePos)
        {
            Transform root = SpawnZoneBuilder.Root();
            foreach (SpawnZone z in Object.FindObjectsByType<SpawnZone>(FindObjectsInactive.Include))
            {
                Vector3 d = z.transform.position - basePos;
                d.y = 0f;
                if (d.magnitude < 24f + Mathf.Max(z.size.x, z.size.z) * 0.5f) Object.DestroyImmediate(z.gameObject);
            }
            int n = 0;
            for (int i = 0; i < 6; i++)
            {
                float a = (i * 60f + 15f) * Mathf.Deg2Rad;
                float x = basePos.x + Mathf.Sin(a) * 34f, z = basePos.z + Mathf.Cos(a) * 34f;
                if (Mathf.Abs(x) > PlayHalf - 8f || Mathf.Abs(z) > PlayHalf - 8f) continue;
                SpawnZoneBuilder.Zone(root, 200 + i, $"기지둘레_{i}", Ground(x, z), new Vector2(14f, 14f), SpawnZoneBuilder.H | SpawnZoneBuilder.S, 0f, false, 10f);
                n++;
            }
            return n;
        }

        // ---------------- 미션 걷어내기 (공용) ----------------

        // 오픈 미션 요소 걷어내기 (목표 장치의 모양은 그대로 둔다 — 지형지물)
        static void StripMission(Ctx c)
        {
            void Kill<T>() where T : Component
            {
                foreach (T t in Object.FindObjectsByType<T>(FindObjectsInactive.Include))
                    if (t != null) Object.DestroyImmediate(t.gameObject);
            }
            foreach (MissionObjective o in Object.FindObjectsByType<MissionObjective>(FindObjectsInactive.Include))
                if (o.activeVisual != null) Object.DestroyImmediate(o.activeVisual);
            foreach (FinaleController f in Object.FindObjectsByType<FinaleController>(FindObjectsInactive.Include))
                if (f.rescueVehicle != null) Object.DestroyImmediate(f.rescueVehicle.gameObject);
            Kill<MissionObjective>();
            Kill<OpenMission>();
            Kill<FinaleRadio>();
            Kill<RescueZone>();
            Kill<FinaleController>();
            Kill<ZombieNest>();
            Kill<HumanCamp>();
            Kill<HintZone>();
            Kill<SaferoomExit>();
            Kill<MountedGun>(); // 거치 무기는 협동 전용
            Kill<Patrol>();
            // 열쇠 기믹도 협동 전용: 열쇠를 치우고, 열쇠로 잠긴 문은 문짝째 없앤다 (출입구는 그대로 열림)
            Kill<KeyPickup>();
            foreach (SaferoomDoor d in Object.FindObjectsByType<SaferoomDoor>(FindObjectsInactive.Include))
            {
                if (d == null || !KeyCatalog.Valid(d.requiredKey)) continue;
                Transform frame = d.leaf != null ? d.leaf.parent : null;
                if (frame != null && frame.name.EndsWith("_Frame")) Object.DestroyImmediate(frame.gameObject);
                else if (d.leaf != null) Object.DestroyImmediate(d.leaf.gameObject);
                Object.DestroyImmediate(d.gameObject);
            }
        }

        // 거점에 원래 있던 보급도 1회용으로 (아침마다 다시 — 무기 테이블 = 1자루씩, 탄약 더미 = 2번)
        static void OneShotLoot()
        {
            foreach (WeaponPickup w in Object.FindObjectsByType<WeaponPickup>(FindObjectsInactive.Include)) w.count = 1;
            foreach (ItemPickup i in Object.FindObjectsByType<ItemPickup>(FindObjectsInactive.Include)) i.count = 1;
            foreach (global::L4D.AmmoPile a in Object.FindObjectsByType<global::L4D.AmmoPile>(FindObjectsInactive.Include)) a.uses = 2;
        }

        // ---------------- Minimap (공용 — 모닥불·오픈 미션·데스매치) ----------------

        static string _minimapInfo;

        // 진단: 열린 씬 지형의 칠(레이어 무게)을 "x,z" 에서
        public static string ProbeTerrainAlpha(string arg)
        {
            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            if (terrain == null) return "no terrain";
            string[] a = arg.Split(',');
            float x = float.Parse(a[0], System.Globalization.CultureInfo.InvariantCulture), z = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
            TerrainData td = terrain.terrainData;
            Vector3 tp = terrain.transform.position;
            int ax = Mathf.Clamp(Mathf.RoundToInt((x - tp.x) / td.size.x * (td.alphamapWidth - 1)), 0, td.alphamapWidth - 1);
            int az = Mathf.Clamp(Mathf.RoundToInt((z - tp.z) / td.size.z * (td.alphamapHeight - 1)), 0, td.alphamapHeight - 1);
            float[,,] w = td.GetAlphamaps(ax, az, 1, 1);
            var sb = new System.Text.StringBuilder($"td={td.name} res={td.alphamapWidth}x{td.alphamapHeight} layers={td.alphamapLayers} textures={td.alphamapTextureCount} at ({ax},{az}):");
            for (int l = 0; l < td.alphamapLayers; l++) sb.Append($" {w[0, 0, l]:F2}");
            return sb.ToString();
        }

        // 위에서 본 지도 (CPU, 256²): 위에서 레이를 쏴 맞은 곳의 색 — 지형은 칠한 레이어 색, 물체는 머티리얼 색.
        // 지형이 있으면 언덕 음영, 없으면(데스매치 맵) 높을수록 밝게 (지붕·컨테이너가 바닥과 구별되게). mapMin~mapMin+mapSize 정사각형
        static Texture2D BakeMinimap(Vector2 mapMin, float mapSize, string fileName)
        {
            const int n = 256;
            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            TerrainData td = terrain != null ? terrain.terrainData : null;
            float Hh(float x, float z) => terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            float[,,] alpha = td != null ? td.GetAlphamaps(0, 0, td.alphamapWidth, td.alphamapHeight) : null;
            Color[] layerColors = new Color[td != null ? td.terrainLayers.Length : 0];
            for (int i = 0; i < layerColors.Length; i++)
            {
                Texture2D lt = td.terrainLayers[i].diffuseTexture;
                layerColors[i] = lt != null && lt.isReadable ? Average(lt) : LayerFallback(i);
            }
            var px = new Color[n * n];
            Vector3 tpos = terrain != null ? terrain.transform.position : Vector3.zero;
            int objects = 0;
            var dominant = new int[layerColors.Length];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float wx = mapMin.x + (x + 0.5f) / n * mapSize, wz = mapMin.y + (y + 0.5f) / n * mapSize;
                bool hitAny = Physics.Raycast(new Vector3(wx, 300f, wz), Vector3.down, out RaycastHit hit, 600f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
                Color col;
                float shade = 1f;
                if (hitAny && !(hit.collider is TerrainCollider))
                {
                    var r = hit.collider.GetComponent<Renderer>();
                    Material m = r != null && r.enabled ? r.sharedMaterial : null;
                    col = m != null && m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : new Color(0.08f, 0.08f, 0.09f);
                    col *= 0.85f;
                    objects++;
                    if (td == null) shade = Mathf.Clamp(0.85f + hit.point.y * 0.07f, 0.85f, 1.45f);
                }
                else if (td != null)
                {
                    int ax = Mathf.Clamp(Mathf.RoundToInt((wx - tpos.x) / td.size.x * (td.alphamapWidth - 1)), 0, td.alphamapWidth - 1);
                    int az = Mathf.Clamp(Mathf.RoundToInt((wz - tpos.z) / td.size.z * (td.alphamapHeight - 1)), 0, td.alphamapHeight - 1);
                    col = Color.black;
                    int top = 0;
                    for (int l = 0; l < layerColors.Length; l++)
                    {
                        col += layerColors[l] * alpha[az, ax, l];
                        if (alpha[az, ax, l] > alpha[az, ax, top]) top = l;
                    }
                    dominant[top]++;
                }
                else col = new Color(0.05f, 0.05f, 0.06f); // 맵 밖
                if (td != null)
                {
                    float h0 = Hh(wx, wz), dx = Hh(wx + 1.5f, wz) - h0, dz = Hh(wx, wz + 1.5f) - h0;
                    shade = Mathf.Clamp(1f + (dx - dz) * 0.35f, 0.65f, 1.3f);
                }
                float lift = td == null && hitAny ? 0.08f : 0f;
                col = new Color(col.r * shade + lift, col.g * shade + lift, col.b * shade + lift, 1f);
                px[y * n + x] = col;
            }
            _minimapInfo = $"물체 {objects}px, 지형 레이어 {string.Join("/", dominant)}px, 색 {string.Join(" ", System.Array.ConvertAll(layerColors, cc => ColorUtility.ToHtmlStringRGB(cc)))}";
            var tex = new Texture2D(n, n, TextureFormat.RGB24, false);
            tex.SetPixels(px);
            tex.Apply();
            string dir = Generated + "/Textures";
            EnsureFolder(dir);
            string path = $"{dir}/{fileName}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.mipmapEnabled = false;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Color Average(Texture2D t)
        {
            Color sum = Color.black;
            Color[] p = t.GetPixels();
            foreach (Color cc in p) sum += cc;
            return sum / Mathf.Max(1, p.Length);
        }

        // 지형 레이어 순서: 바탕 / 마른 바탕 / 흙 / 아스팔트 (BuildTerrain)
        static Color LayerFallback(int i) => i switch
        {
            0 => new Color(0.26f, 0.32f, 0.16f),
            1 => new Color(0.42f, 0.38f, 0.22f),
            2 => new Color(0.36f, 0.29f, 0.21f),
            _ => new Color(0.2f, 0.2f, 0.21f),
        };
    }
}
