using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 캠페인 "도시 탈출" 빌더 (챕터 1~5). 공용 도구는 이 파일, 챕터별 레벨은 CampaignBuilder.ChapterN.cs.
    //   1 무너진 거리 → 2 지하철 → 3 고가도로 → 4 쇼핑몰 → 5 항구(피날레)
    // 좌표: +z = 진행 방향. 문/셔터/이벤트 영역은 Level 밖(Dynamic/Events)에 둬서 NavMesh 베이크에서 제외한다.
    // 빌드 후 흐름 경로 전 구간의 NavMesh 연결을 검증해 로그로 남긴다 ([L4D] Chapter N route: OK/FAIL).
    public static partial class CampaignBuilder
    {
        public static readonly string[] Titles = { "무너진 거리", "지하철", "고가도로", "쇼핑몰", "항구", "폭주 열차" };

        class Mats
        {
            public Material asphalt, sidewalk, brick, concrete, beige, darkWall, window, windowLit, roof, metal, rust, crate,
                saferoomWall, saferoomDoor, floor, table, rubble, carRed, carBlue, carGray, glass, barrel, fire, pole, stripe, dumpster, shelf, shutter, button,
                tile, tileDark, train, trainStripe, rail, hazard, guardrail, laneWhite, sand, containerRed, containerBlue, containerGreen, containerOrange,
                water, hull, storeGlass, marble, fountain, pallet, emergency;
        }

        // 챕터 빌드 공용 문맥
        class Ctx
        {
            public Transform level, dyn, events, reverb;
            public GameDatabase db;
            public Mats m;
            public Vector3 playerStart;
            public float playerYaw;
            public Vector3[] flow;
        }

        static System.Random _rng;
        static SoundBank _sounds;

        // 거치 무기 (웨이브 지점 — 크레센도·피날레·방어 목표). Dynamic 루트 = NavMesh 베이크 밖 (길을 막지 않음, 좀비는 NavMeshObstacle 로 비켜 감)
        static MountedGun Mounted(Ctx c, MountedType type, Vector3 pos, float yaw, float yawLimit = 80f) =>
            MountedGunFactory.Place(c.dyn, type, pos, yaw, yawLimit);

        // 캠페인 하드코어 보급 (챕터 빌드 중에만 켜짐 — 오픈 미션·PVP·기지는 같은 도구를 무한으로 쓴다):
        // 무기 테이블의 총·근접무기는 한 번 줍고 사라지고, 탄약 더미는 CampaignAmmoUses 번만. 주운 총의 예비탄 0 은 런타임 규칙 (GameRules.ScarceAmmo)
        static bool _campaignLoot;
        const int CampaignAmmoUses = 2;

        [MenuItem("L4DLike/Build Campaign (All Chapters)", priority = 0)]
        public static void BuildAll()
        {
            RemoveLegacyScene();
            for (int n = 1; n <= L4DSceneBuilder.ChapterCount; n++) BuildChapter(n);
            MenuSceneBuilder.BuildMenu();
        }

        [MenuItem("L4DLike/Build Chapter/1 무너진 거리", priority = 1)] static void Build1() => BuildChapter(1);
        [MenuItem("L4DLike/Build Chapter/2 지하철", priority = 2)] static void Build2() => BuildChapter(2);
        [MenuItem("L4DLike/Build Chapter/3 고가도로", priority = 3)] static void Build3() => BuildChapter(3);
        [MenuItem("L4DLike/Build Chapter/4 쇼핑몰", priority = 4)] static void Build4() => BuildChapter(4);
        [MenuItem("L4DLike/Build Chapter/5 항구", priority = 5)] static void Build5() => BuildChapter(5);
        [MenuItem("L4DLike/Build Chapter/6 폭주 열차 (피날레)", priority = 6)] static void Build6() => BuildChapter(6);

        public static void BuildChapter(int n)
        {
            _rng = new System.Random(41 + n);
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
                playerStart = new Vector3(0f, 0.05f, -5.2f),
            };

            _campaignLoot = true;
            try
            {
                switch (n)
                {
                    case 1: Chapter1(c); break;
                    case 2: Chapter2(c); break;
                    case 3: Chapter3(c); break;
                    case 4: Chapter4(c); break;
                    case 5: Chapter5(c); break;
                    default: Chapter6(c); break;
                }
            }
            finally { _campaignLoot = false; }

            var flow = new GameObject("FlowPath").AddComponent<FlowPath>();
            for (int i = 0; i < c.flow.Length; i++) Empty(flow.transform, $"P{i:00}", c.flow[i]);

            L4DSceneBuilder.BakeNavMesh(c.level.gameObject, $"L4D_Chapter{n}_NavMesh");
            ValidateRoute($"Chapter {n}", c.flow);
            CheckLoot($"Chapter {n}");
            SpawnZones(n);
            SpawnZoneBuilder.Validate($"Chapter {n}", c.playerStart);
            L4DSceneBuilder.BuildActors(db, c.playerStart, c.playerYaw, true);

            var info = new GameObject("ChapterInfo").AddComponent<ChapterInfo>();
            info.chapter = n;
            info.chapterCount = L4DSceneBuilder.ChapterCount;
            info.title = Titles[n - 1];
            info.isFinale = n == L4DSceneBuilder.ChapterCount;
            int next = info.isFinale ? 1 : n + 1;
            info.nextScene = L4DSceneBuilder.ChapterScene(next);
            info.nextTitle = Titles[next - 1];
            TuneDirector(n);
            if (n == 6) TuneTrainDirector();

            L4DSceneBuilder.SaveScene(scene, L4DSceneBuilder.ChapterPath(n));
        }

        // 보급 집계 + 보급 테이블이 다른 물체에 파묻히지 않았는지 (테이블을 늘렸을 때 벽·차·선반과 겹침 — 경고만)
        static void CheckLoot(string label)
        {
            Physics.SyncTransforms();
            int guns = 0, melee = 0, medkits = 0, pills = 0, piles = 0, pileUses = 0, tables = 0, throws = 0;
            foreach (WeaponPickup w in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
                if (w.weapon != null) { if (w.weapon.melee) melee++; else guns++; }
            foreach (ItemPickup it in Object.FindObjectsByType<ItemPickup>(FindObjectsSortMode.None))
            {
                if (it.item == ItemType.Medkit) medkits++;
                else if (it.item == ItemType.Pills) pills++;
                else if (it.item == ItemType.Throwable) throws++;
            }
            foreach (AmmoPile a in Object.FindObjectsByType<AmmoPile>(FindObjectsSortMode.None))
            {
                piles++;
                pileUses += a.uses;
            }
            var overlaps = new System.Text.StringBuilder();
            foreach (BoxCollider col in Object.FindObjectsByType<BoxCollider>(FindObjectsSortMode.None))
            {
                string nm = col.gameObject.name;
                if (col.isTrigger || (nm != "WeaponTable" && nm != "ItemTable" && nm != "GearTable")) continue;
                tables++;
                Transform t = col.transform;
                Vector3 half = Vector3.Scale(col.size, t.lossyScale) * 0.5f - new Vector3(0.04f, 0.04f, 0.04f);
                foreach (Collider o in Physics.OverlapBox(t.TransformPoint(col.center), half, t.rotation, ~0, QueryTriggerInteraction.Ignore))
                    if (o != col && !(o is TerrainCollider))
                        overlaps.Append($" {nm}@({t.position.x:F1},{t.position.z:F1})↔{o.name}");
            }
            Debug.Log($"[L4D] {label} 보급: 총 {guns} · 근접 {melee} · 구급상자 {medkits} · 진통제 {pills} · 탄약 더미 {piles}개({pileUses}회) · 투척물 {throws} · 테이블 {tables}" +
                      (overlaps.Length == 0 ? " · 겹침 없음" : ""));
            if (overlaps.Length > 0) Debug.LogWarning($"[L4D] {label} 보급 테이블 겹침:{overlaps}");
        }

        // 챕터가 진행될수록 조금씩 빡빡하게
        static void TuneDirector(int n)
        {
            var d = Object.FindAnyObjectByType<AIDirector>();
            if (d == null) return;
            d.wandererCount = 12 + (n - 1);
            d.maxCommons = 55 + (n - 1) * 3; // 2026-12-01 호드 규모 확대 (30 + 2n → 55 + 3n)
            // 호드는 포효·이벤트로만 (2026-12-01) — 챕터가 갈수록 포효 쿨다운이 짧고 특수가 자주 섞인다
            d.roarCooldown = new Vector2(Mathf.Max(24f, 36f - n * 2f), Mathf.Max(36f, 52f - n * 3f));
            d.commonsPerSpecial = Mathf.Max(12, 19 - n);
            d.preSpecialMax = 3 + n / 2;
        }

        // 이전 단일 캠페인 씬 (L4D_Campaign) 정리
        static void RemoveLegacyScene()
        {
            AssetDatabase.DeleteAsset(SceneDir + "/L4D_Campaign.unity");
            AssetDatabase.DeleteAsset(Generated + "/NavMesh/L4D_Campaign_NavMesh.asset");
        }

        // 흐름 경로의 각 구간이 NavMesh 로 이어지는지 (= 문이 열리고 크레센도가 끝났을 때 길이 이어지는가).
        // 문/게이트의 carving 장애물은 꺼진 채 저장되고 런타임 Awake 에서 켜지므로 여기서는 길을 막지 않는다
        static void ValidateRoute(string label, Vector3[] points)
        {
            var path = new NavMeshPath();
            var errors = new List<string>();
            float length = 0f;
            for (int i = 0; i < points.Length - 1; i++)
            {
                if (!NavMesh.SamplePosition(points[i], out NavMeshHit a, 3f, NavMesh.AllAreas))
                {
                    errors.Add($"P{i:00} {points[i]} off-mesh");
                    continue;
                }
                if (!NavMesh.SamplePosition(points[i + 1], out NavMeshHit b, 3f, NavMesh.AllAreas)) continue;
                if (!NavMesh.CalculatePath(a.position, b.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                {
                    errors.Add($"P{i:00}->P{i + 1:00} {path.status}");
                    continue;
                }
                for (int k = 1; k < path.corners.Length; k++) length += Vector3.Distance(path.corners[k - 1], path.corners[k]);
            }
            if (errors.Count == 0) Debug.Log($"[L4D] {label} route: OK ({points.Length} points, {length:F0}m)");
            else Debug.LogError($"[L4D] {label} route: FAIL {string.Join(" | ", errors)}");
        }

        // ---------------- Lighting ----------------

        static void Lighting(Color sunColor, float sunIntensity, Vector3 sunEuler, Color sky, Color equator, Color ground, Color fog, float fogDensity)
        {
            Light sun = RenderSettings.sun;
            sun.color = sunColor;
            sun.intensity = sunIntensity;
            sun.transform.rotation = Quaternion.Euler(sunEuler);
            RenderSettings.ambientSkyColor = sky;
            RenderSettings.ambientEquatorColor = equator;
            RenderSettings.ambientGroundColor = ground;
            RenderSettings.fogColor = fog;
            RenderSettings.fogDensity = fogDensity;
        }

        static void NightLighting() => Lighting(new Color(0.62f, 0.7f, 0.9f), 0.55f, new Vector3(38f, -140f, 0f),
            new Color(0.2f, 0.23f, 0.32f), new Color(0.15f, 0.16f, 0.2f), new Color(0.07f, 0.07f, 0.08f), new Color(0.14f, 0.16f, 0.21f), 0.028f);

        // ---------------- Materials ----------------

        static Mats CreateMats() => new Mats
        {
            asphalt = Mat("C_Asphalt", new Color(0.17f, 0.17f, 0.19f), 0.15f),
            sidewalk = Mat("C_Sidewalk", new Color(0.36f, 0.36f, 0.35f)),
            brick = Mat("C_Brick", new Color(0.42f, 0.24f, 0.19f)),
            concrete = Mat("C_Concrete", new Color(0.46f, 0.46f, 0.44f)),
            beige = Mat("C_Beige", new Color(0.55f, 0.5f, 0.42f)),
            darkWall = Mat("C_DarkWall", new Color(0.24f, 0.24f, 0.26f)),
            window = Mat("C_Window", new Color(0.05f, 0.06f, 0.08f), 0.85f),
            windowLit = Mat("C_WindowLit", new Color(0.4f, 0.32f, 0.15f), 0.6f, 0f, new Color(1f, 0.7f, 0.35f) * 1.5f),
            roof = Mat("C_Roof", new Color(0.2f, 0.2f, 0.21f)),
            metal = Mat("C_Metal", new Color(0.32f, 0.34f, 0.36f), 0.5f, 0.6f),
            rust = Mat("C_Rust", new Color(0.38f, 0.22f, 0.13f), 0.3f, 0.3f),
            crate = Mat("C_Crate", new Color(0.45f, 0.32f, 0.18f)),
            saferoomWall = Mat("C_SaferoomWall", new Color(0.5f, 0.52f, 0.5f)),
            saferoomDoor = Mat("C_SaferoomDoor", new Color(0.6f, 0.08f, 0.06f), 0.4f, 0.3f),
            floor = Mat("C_Floor", new Color(0.3f, 0.29f, 0.27f)),
            table = Mat("Table", new Color(0.33f, 0.3f, 0.26f)),
            rubble = Mat("C_Rubble", new Color(0.38f, 0.36f, 0.33f)),
            carRed = Mat("CarRed", new Color(0.55f, 0.16f, 0.14f), 0.55f, 0.2f),
            carBlue = Mat("CarBlue", new Color(0.17f, 0.28f, 0.47f), 0.55f, 0.2f),
            carGray = Mat("C_CarGray", new Color(0.4f, 0.41f, 0.42f), 0.55f, 0.2f),
            glass = Mat("CarGlass", new Color(0.1f, 0.12f, 0.15f), 0.9f),
            barrel = Mat("C_Barrel", new Color(0.25f, 0.28f, 0.22f), 0.3f, 0.4f),
            fire = UnlitMat("C_Fire", new Color(1f, 0.55f, 0.15f), false),
            pole = Mat("C_Pole", new Color(0.18f, 0.19f, 0.2f), 0.4f, 0.6f),
            stripe = Mat("Stripe", new Color(0.85f, 0.72f, 0.2f)),
            dumpster = Mat("C_Dumpster", new Color(0.16f, 0.3f, 0.2f), 0.3f, 0.3f),
            shelf = Mat("C_Shelf", new Color(0.3f, 0.34f, 0.42f), 0.4f, 0.5f),
            shutter = Mat("C_Shutter", new Color(0.42f, 0.44f, 0.4f), 0.4f, 0.6f),
            button = Mat("C_Button", new Color(0.8f, 0.15f, 0.1f), 0.5f, 0f, new Color(1f, 0.1f, 0.05f) * 1.2f),
            tile = Mat("C_Tile", new Color(0.62f, 0.62f, 0.58f), 0.45f),
            tileDark = Mat("C_TileDark", new Color(0.3f, 0.31f, 0.3f), 0.4f),
            train = Mat("C_Train", new Color(0.66f, 0.68f, 0.7f), 0.5f, 0.5f),
            trainStripe = Mat("C_TrainStripe", new Color(0.15f, 0.45f, 0.3f), 0.4f, 0.2f),
            rail = Mat("C_Rail", new Color(0.35f, 0.3f, 0.26f), 0.6f, 0.8f),
            hazard = Mat("C_Hazard", new Color(0.85f, 0.6f, 0.08f), 0.3f),
            guardrail = Mat("C_Guardrail", new Color(0.55f, 0.56f, 0.55f), 0.5f, 0.6f),
            laneWhite = Mat("C_LaneWhite", new Color(0.8f, 0.8f, 0.78f)),
            sand = Mat("C_Sand", new Color(0.55f, 0.47f, 0.33f)),
            containerRed = Mat("C_ContainerRed", new Color(0.5f, 0.14f, 0.1f), 0.3f, 0.4f),
            containerBlue = Mat("C_ContainerBlue", new Color(0.12f, 0.24f, 0.45f), 0.3f, 0.4f),
            containerGreen = Mat("C_ContainerGreen", new Color(0.16f, 0.36f, 0.2f), 0.3f, 0.4f),
            containerOrange = Mat("C_ContainerOrange", new Color(0.72f, 0.36f, 0.08f), 0.3f, 0.4f),
            water = Mat("C_Water", new Color(0.05f, 0.09f, 0.12f), 0.95f),
            hull = Mat("C_Hull", new Color(0.12f, 0.14f, 0.18f), 0.5f, 0.3f),
            storeGlass = UnlitMat("C_StoreGlass", new Color(0.55f, 0.7f, 0.8f, 0.18f), true),
            marble = Mat("C_Marble", new Color(0.72f, 0.7f, 0.66f), 0.7f),
            fountain = Mat("C_FountainWater", new Color(0.1f, 0.2f, 0.25f), 0.95f),
            pallet = Mat("C_Pallet", new Color(0.5f, 0.4f, 0.26f)),
            emergency = UnlitMat("C_EmergencyLamp", new Color(1f, 0.15f, 0.1f), false),
        };

        // ---------------- Primitives ----------------

        static GameObject Block(Transform parent, string name, float x0, float z0, float x1, float z1, float y0, float y1, Material mat)
        {
            var center = new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f);
            var size = new Vector3(Mathf.Abs(x1 - x0), Mathf.Abs(y1 - y0), Mathf.Abs(z1 - z0));
            return Box(parent, name, center, size, mat);
        }

        // 보이지 않는 벽 (추락 방지, 가드레일 위 넘어가기 방지)
        static void InvisibleWall(Transform parent, string name, float x0, float z0, float x1, float z1, float y0, float y1)
        {
            Block(parent, name, x0, z0, x1, z1, y0, y1, null).GetComponent<Renderer>().enabled = false;
        }

        // 장식 (콜라이더 없음)
        static GameObject Deco(Transform parent, string name, float x0, float z0, float x1, float z1, float y0, float y1, Material mat)
        {
            GameObject go = Block(parent, name, x0, z0, x1, z1, y0, y1, mat);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.isStatic = true;
            return go;
        }

        // 경사로/계단: low → high 윗면 중심. 폭은 진행 방향의 수직
        static GameObject Ramp(Transform parent, string name, Vector3 low, Vector3 high, float width, Material mat, float thickness = 0.3f)
        {
            Vector3 d = high - low;
            Vector3 flat = new Vector3(d.x, 0f, d.z);
            float run = flat.magnitude;
            float angle = Mathf.Atan2(d.y, run) * Mathf.Rad2Deg;
            float yaw = Mathf.Atan2(flat.x, flat.z) * Mathf.Rad2Deg;
            float len = d.magnitude;
            Vector3 center = (low + high) * 0.5f - Vector3.up * (thickness * 0.5f / Mathf.Cos(angle * Mathf.Deg2Rad));
            return Box(parent, name, center, new Vector3(width, thickness, len), mat, yaw, -angle);
        }

        static float Rand(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

        // 거리에 면한 건물 + 창문. faceX/faceZ: 창문이 붙을 면 (NaN = 없음)
        static void Building(Transform parent, Mats m, string name, float x0, float z0, float x1, float z1, float h, Material mat,
            float faceX = float.NaN, float faceZ = float.NaN, float y0 = 0f)
        {
            Block(parent, name, x0, z0, x1, z1, y0, h, mat);
            if (!float.IsNaN(faceX)) Windows(parent, m, true, faceX, Mathf.Min(z0, z1), Mathf.Max(z0, z1), h, faceX > (x0 + x1) * 0.5f ? 1f : -1f, Mathf.Max(0f, y0));
            if (!float.IsNaN(faceZ)) Windows(parent, m, false, faceZ, Mathf.Min(x0, x1), Mathf.Max(x0, x1), h, faceZ > (z0 + z1) * 0.5f ? 1f : -1f, Mathf.Max(0f, y0));
            if (!EnvMeshes.Active || h - y0 < 4f) return;
            // 건물 장식 (콜라이더 없음): 옥상 처마 돌림 + 창 있는 면의 밑단·층 사이 돌림띠·1층 문
            float bx0 = Mathf.Min(x0, x1), bx1 = Mathf.Max(x0, x1), bz0 = Mathf.Min(z0, z1), bz1 = Mathf.Max(z0, z1), gy = Mathf.Max(0f, y0);
            Part(parent, PrimitiveType.Cube, "Cornice", new Vector3((bx0 + bx1) * 0.5f, h - 0.05f, (bz0 + bz1) * 0.5f), new Vector3(bx1 - bx0 + 0.3f, 0.3f, bz1 - bz0 + 0.3f), m.roof);
            if (!float.IsNaN(faceX)) FacadeTrim(parent, m, true, faceX, bz0, bz1, h, faceX > (x0 + x1) * 0.5f ? 1f : -1f, gy);
            if (!float.IsNaN(faceZ)) FacadeTrim(parent, m, false, faceZ, bx0, bx1, h, faceZ > (z0 + z1) * 0.5f ? 1f : -1f, gy);
        }

        // 창 있는 면의 장식: 밑단 띠 · 층 사이 돌림띠 · 세 칸마다 1층 문 (난수를 쓰지 않는다 — 레벨 배치 순서 유지)
        static void FacadeTrim(Transform parent, Mats m, bool alongZ, float face, float from, float to, float h, float sign, float yStart)
        {
            float len = to - from, mid = (from + to) * 0.5f;
            Vector3 P(float t, float y, float off) => alongZ ? new Vector3(face + sign * off, y, t) : new Vector3(t, y, face + sign * off);
            Vector3 S(float along, float tall, float deep) => alongZ ? new Vector3(deep, tall, along) : new Vector3(along, tall, deep);
            Part(parent, PrimitiveType.Cube, "Plinth", P(mid, yStart + 0.3f, 0.03f), S(len, 0.6f, 0.1f), m.concrete);
            for (float y = yStart + 3f - 1.05f; y < h - 1.5f; y += 3.2f)
                Part(parent, PrimitiveType.Cube, "StringCourse", P(mid, y, 0.03f), S(len, 0.14f, 0.1f), m.concrete);
            int bay = 0;
            for (float t = from + 2f; t < to - 1.5f; t += 3.6f, bay++)
                if (bay % 3 == 1) Part(parent, PrimitiveType.Cube, "DoorUnit", P(t, yStart + 1.12f, 0.03f), S(1.25f, 2.25f, 0.1f), m.darkWall);
        }

        static void Windows(Transform parent, Mats m, bool alongZ, float face, float from, float to, float h, float sign, float yStart = 0f)
        {
            for (float y = yStart + 3f; y < h - 1.5f; y += 3.2f)
            for (float t = from + 2f; t < to - 1.5f; t += 3.6f)
            {
                Material mat = _rng.NextDouble() < 0.12 ? m.windowLit : m.window;
                Vector3 pos = alongZ ? new Vector3(face + sign * 0.03f, y, t) : new Vector3(t, y, face + sign * 0.03f);
                Vector3 size = alongZ ? new Vector3(0.08f, 1.6f, 1.3f) : new Vector3(1.3f, 1.6f, 0.08f);
                Part(parent, PrimitiveType.Cube, "Window", pos, size, mat);
            }
        }

        static void Sidewalk(Transform parent, Mats m, float x0, float z0, float x1, float z1, float y = 0f) =>
            Block(parent, "Sidewalk", x0, z0, x1, z1, y, y + 0.15f, m.sidewalk);

        static void LaneStripes(Transform parent, Material mat, float x, float z0, float z1, float y = 0f)
        {
            for (float z = z0; z < z1; z += 8f)
                Block(parent, "LaneStripe", x - 0.12f, z, x + 0.12f, z + 3.5f, y + 0.001f, y + 0.012f, mat).GetComponent<Collider>().enabled = false;
        }

        static Light PointLight(Transform parent, string name, Vector3 pos, Color color, float range, float intensity, bool flicker = false, bool buzz = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = range;
            l.intensity = intensity;
            l.color = color;
            l.shadows = LightShadows.None;
            if (flicker) go.AddComponent<LightFlicker>().amount = 0.6f;
            if (buzz) Ambient(go, _sounds.lampBuzz);
            return l;
        }

        static void Lamp(Transform parent, Mats m, Vector3 pos, bool lit, bool flicker = false)
        {
            GameObject pole = Box(parent, "LampPole", pos + Vector3.up * 2.75f, new Vector3(0.18f, 5.5f, 0.18f), m.pole);
            EnvMeshes.MakeLampPost(pole, lit ? m.windowLit : m.window);
            if (!lit) return;
            PointLight(parent, "LampLight", pos + Vector3.up * 5.3f, new Color(1f, 0.78f, 0.5f), 14f, 3f, flicker, flicker);
        }

        // 형광등 (실내/지하): 천장 판 + 차가운 조명
        static void Fluorescent(Transform parent, Mats m, Vector3 pos, bool on = true, bool flicker = false)
        {
            Part(parent, PrimitiveType.Cube, "LightPanel", pos + Vector3.up * 0.05f, new Vector3(0.4f, 0.08f, 1.6f), on ? m.windowLit : m.metal);
            if (on) PointLight(parent, "FluoLight", pos - Vector3.up * 0.3f, new Color(0.8f, 0.9f, 1f), 11f, 2.2f, flicker, flicker);
        }

        // 비상등 (붉은 빛)
        static void EmergencyLight(Transform parent, Mats m, Vector3 pos)
        {
            Part(parent, PrimitiveType.Cube, "EmergencyLamp", pos, new Vector3(0.3f, 0.18f, 0.3f), m.emergency);
            PointLight(parent, "EmergencyLight", pos - Vector3.up * 0.4f, new Color(1f, 0.25f, 0.15f), 9f, 2.4f);
        }

        // 지속음 (리스너가 가까울 때만 AmbientSound 가 루프를 켠다)
        static void Ambient(GameObject go, SoundDef sound)
        {
            if (sound == null || !sound.IsValid) return;
            go.AddComponent<AmbientSound>().sound = sound;
        }

        // 잔향 존: 리스너가 영역 안에 있을 때 모든 3D 소리에 잔향이 걸린다
        static void Reverb(Ctx c, string name, Vector3 center, float min, float max, AudioReverbPreset preset)
        {
            var go = new GameObject(name);
            go.transform.SetParent(c.reverb, false);
            go.transform.localPosition = center;
            var z = go.AddComponent<AudioReverbZone>();
            z.minDistance = min;
            z.maxDistance = max;
            z.reverbPreset = preset;
        }

        static void FireBarrel(Transform parent, Mats m, Vector3 pos)
        {
            var barrel = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            barrel.name = "Barrel";
            barrel.transform.SetParent(parent, false);
            barrel.transform.localPosition = pos + Vector3.up * 0.5f;
            barrel.transform.localScale = new Vector3(0.6f, 0.5f, 0.6f);
            barrel.GetComponent<Renderer>().sharedMaterial = m.barrel;
            barrel.isStatic = true;
            EnvMeshes.MakeDrum(barrel);
            Part(parent, PrimitiveType.Sphere, "Fire", pos + Vector3.up * 1.05f, new Vector3(0.5f, 0.35f, 0.5f), m.fire)
                .GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            Light l = PointLight(parent, "FireLight", pos + Vector3.up * 1.6f, new Color(1f, 0.55f, 0.2f), 9f, 3.5f);
            l.gameObject.AddComponent<LightFlicker>();
            Ambient(l.gameObject, _sounds.fireLoop);
        }

        static void Crates(Transform parent, Mats m, Vector3 pos)
        {
            Box(parent, "Crate", pos + new Vector3(0f, 0.5f, 0f), Vector3.one, m.crate, Rand(0f, 40f));
            Box(parent, "Crate", pos + new Vector3(1.1f, 0.5f, 0.3f), Vector3.one, m.crate, Rand(0f, 40f));
            if (_rng.NextDouble() < 0.6) Box(parent, "Crate", pos + new Vector3(0.5f, 1.5f, 0.1f), Vector3.one, m.crate, Rand(0f, 40f));
        }

        static void Car(Transform parent, Mats m, Vector3 pos, float yaw, bool alarm = false)
        {
            Material paint = alarm ? m.carRed : _rng.NextDouble() < 0.5 ? m.carBlue : m.carGray;
            L4DSceneBuilder.Car(parent, alarm ? "AlarmCar" : "Car", pos, yaw, paint, m.glass, alarm);
        }

        // 트럭 (운전석 + 짐칸)
        static void Truck(Transform parent, Mats m, Vector3 pos, float yaw, Material trailer)
        {
            var root = new GameObject("Truck").transform;
            root.SetParent(parent, false);
            root.localPosition = pos;
            root.localRotation = Quaternion.Euler(0f, yaw, 0f);
            GameObject box = Box(root, "Trailer", new Vector3(0f, 1.9f, -1.6f), new Vector3(2.5f, 3f, 8f), trailer);
            GameObject cab = Box(root, "Cab", new Vector3(0f, 1.3f, 3.6f), new Vector3(2.4f, 2.4f, 2.4f), m.carGray);
            if (EnvMeshes.Active) EnvMeshes.MakeTruck(box, cab, m.glass); // 두 상자는 콜라이더 그대로, 보이는 건 짐칸·운전석 메시
            else Part(root, PrimitiveType.Cube, "Windshield", new Vector3(0f, 1.9f, 4.82f), new Vector3(2.1f, 0.9f, 0.05f), m.glass);
        }

        // 컨테이너 (길이 방향 = yaw 0 이면 z)
        static void Container(Transform parent, Mats m, Vector3 pos, float yaw, bool longOne = true, int stack = 1)
        {
            Material[] paints = { m.containerRed, m.containerBlue, m.containerGreen, m.containerOrange };
            for (int s = 0; s < stack; s++)
                Box(parent, "Container", pos + Vector3.up * (1.3f + s * 2.6f), new Vector3(2.5f, 2.6f, longOne ? 12f : 6f),
                    paints[_rng.Next(paints.Length)], yaw + (s > 0 ? Rand(-3f, 3f) : 0f));
        }

        static void Zone<T>(Transform parent, string name, Vector3 center, Vector3 size) where T : SurvivorZone
        {
            var go = new GameObject(name) { layer = 2 }; // Ignore Raycast
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            var box = go.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = size;
            go.AddComponent<T>();
        }

        static T ZoneGet<T>(Transform parent, string name, Vector3 center, Vector3 size) where T : SurvivorZone
        {
            Zone<T>(parent, name, center, size);
            return parent.GetChild(parent.childCount - 1).GetComponent<T>();
        }

        static void Hint(Transform parent, Vector3 center, Vector3 size, string message) =>
            ZoneGet<HintZone>(parent, "Hint", center, size).message = message;

        static void AmmoPile(Transform parent, Mats m, Vector3 pos)
        {
            var pile = new GameObject("AmmoPile") { layer = Layers.Interactable };
            pile.transform.SetParent(parent, false);
            pile.transform.localPosition = pos;
            var trigger = pile.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 0.4f, 0f);
            trigger.size = new Vector3(1.4f, 0.8f, 1.2f);
            var ap = pile.AddComponent<AmmoPile>();
            ap.prompt = "탄약 보충";
            if (_campaignLoot) ap.uses = CampaignAmmoUses;
            Material ammo = Mat("AmmoBox", new Color(0.28f, 0.33f, 0.2f));
            Box(pile.transform, "Crate", new Vector3(0f, 0.25f, 0f), new Vector3(0.9f, 0.5f, 0.6f), ammo, 10f);
            Box(pile.transform, "CrateTop", new Vector3(0.05f, 0.62f, 0.02f), new Vector3(0.6f, 0.24f, 0.4f), ammo, -15f);
        }

        // 무기 테이블 (z 방향으로 늘어놓음)
        static void WeaponTable(Transform parent, Mats m, Vector3 pos, params WeaponData[] weapons)
        {
            float len = Mathf.Max(1.6f, weapons.Length * 0.85f + 0.5f);
            Box(parent, "WeaponTable", pos + new Vector3(0f, 0.45f, 0f), new Vector3(1f, 0.9f, len), m.table);
            for (int i = 0; i < weapons.Length; i++)
                L4DSceneBuilder.Pickup(parent, weapons[i], pos + new Vector3(0f, 0.97f, -len * 0.5f + 0.6f + i * 0.85f), _campaignLoot ? 1 : -1);
        }

        // 장비 테이블 (z 방향으로 늘어놓음): 방탄복·가방·벨트 줍기 — 착용하면 끼던 장비를 그 자리에 내려놓는다 (GearPickup)
        static void GearTable(Transform parent, Mats m, Vector3 pos, GameDatabase db, params string[] ids)
        {
            float len = Mathf.Max(1.4f, ids.Length * 0.7f + 0.4f);
            Box(parent, "GearTable", pos + new Vector3(0f, 0.45f, 0f), new Vector3(1f, 0.9f, len), m.table);
            for (int i = 0; i < ids.Length; i++)
            {
                GearData g = db.FindGear(ids[i]);
                if (g == null) Debug.LogWarning("[L4D] 장비 없음: " + ids[i]);
                else GearFactory.Place(parent, g, pos + new Vector3(0f, 0.9f, -len * 0.5f + 0.55f + i * 0.7f), 90f);
            }
        }

        // 챕터 시작 세이프룸(x -5~5, z -10~-2) 뒷벽 앞의 장비 테이블 (x 방향)
        static void SaferoomGear(Transform props, Mats m, GameDatabase db, params string[] ids)
        {
            var t = new GameObject("GearRoot").transform;
            t.SetParent(props, false);
            t.localPosition = new Vector3(0f, 0f, -9.25f);
            t.localRotation = Quaternion.Euler(0f, 90f, 0f);
            GearTable(t, m, Vector3.zero, db, ids);
        }

        static void ItemTable(Transform parent, Mats m, Vector3 pos, params ItemType[] items) => ItemTable(parent, m, pos, items, null);

        // 의약품 + 투척물: 투척물은 같은 칸 옆자리 (테이블 길이는 그대로 — 벽·선반과 겹치지 않게)
        static void ItemTable(Transform parent, Mats m, Vector3 pos, ItemType[] items, params ThrowableType[] throws)
        {
            int n = Mathf.Max(items.Length, throws != null ? throws.Length : 0);
            float len = Mathf.Max(1.2f, n * 0.8f + 0.4f);
            bool two = throws != null && throws.Length > 0;
            Box(parent, "ItemTable", pos + new Vector3(0f, 0.45f, 0f), new Vector3(1f, 0.9f, len), m.table);
            for (int i = 0; i < items.Length; i++)
                L4DSceneBuilder.Item(parent, items[i], pos + new Vector3(two ? -0.22f : 0f, 0.9f, -len * 0.5f + 0.5f + i * 0.8f), 1);
            if (two)
                for (int i = 0; i < throws.Length; i++)
                    L4DSceneBuilder.Throwable(parent, throws[i], pos + new Vector3(0.25f, 0.9f, -len * 0.5f + 0.5f + i * 0.8f), 1);
        }

        // ---------------- Saferooms ----------------

        // 방 벽(문 구멍 포함) + 천장 + 조명. 문짝은 dynamicRoot 에 (NavMesh 베이크 제외, carving 장애물). y = 바닥 높이
        static SaferoomDoor Room(Transform level, Transform dynamicRoot, Mats m, string name, float x0, float z0, float x1, float z1,
            bool doorOnNorth, float doorX0, float doorX1, float openAngle, bool startOpen, float y = 0f)
        {
            const float h = 3.2f, t = 0.3f;
            Transform room = new GameObject(name).transform;
            room.SetParent(level, false);
            Block(room, "Floor", x0, z0, x1, z1, y, y + 0.02f, m.floor);
            Block(room, "Ceiling", x0 - t, z0 - t, x1 + t, z1 + t, y + h, y + h + 0.25f, m.saferoomWall);
            Block(room, "WallW", x0 - t, z0 - t, x0, z1 + t, y, y + h, m.saferoomWall);
            Block(room, "WallE", x1, z0 - t, x1 + t, z1 + t, y, y + h, m.saferoomWall);
            float doorZ = doorOnNorth ? z1 : z0;
            float wz0 = doorOnNorth ? z1 : z0 - t, wz1 = doorOnNorth ? z1 + t : z0;
            float backZ0 = doorOnNorth ? z0 - t : z1, backZ1 = doorOnNorth ? z0 : z1 + t;
            Block(room, "WallBack", x0 - t, backZ0, x1 + t, backZ1, y, y + h, m.saferoomWall);
            Block(room, "WallDoorL", x0 - t, wz0, doorX0, wz1, y, y + h, m.saferoomWall);
            Block(room, "WallDoorR", doorX1, wz0, x1 + t, wz1, y, y + h, m.saferoomWall);
            Block(room, "Lintel", doorX0, wz0, doorX1, wz1, y + 2.4f, y + h, m.saferoomWall);

            Light l = PointLight(room, "RoomLight", new Vector3((x0 + x1) * 0.5f, y + h - 0.4f, (z0 + z1) * 0.5f), new Color(1f, 0.86f, 0.62f), 11f, 2.6f);
            l.shadows = LightShadows.Soft;

            // 문짝: 경첩 = doorX0 쪽. 루트(상호작용 트리거)는 문 앞에
            var doorRoot = new GameObject($"{name}_Door") { layer = Layers.Interactable };
            doorRoot.transform.SetParent(dynamicRoot, false);
            doorRoot.transform.localPosition = new Vector3((doorX0 + doorX1) * 0.5f, y, doorZ);
            var trigger = doorRoot.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, 1.2f, 0f);
            trigger.size = new Vector3(doorX1 - doorX0 + 0.6f, 2.4f, 2.4f);

            var hinge = new GameObject("Hinge").transform;
            hinge.SetParent(dynamicRoot, false);
            hinge.localPosition = new Vector3(doorX0, y, doorZ + (doorOnNorth ? t * 0.5f : -t * 0.5f));
            float w = doorX1 - doorX0;
            GameObject leafMesh = Box(hinge, "Leaf", new Vector3(w * 0.5f, 1.2f, 0f), new Vector3(w, 2.4f, 0.12f), m.saferoomDoor);
            leafMesh.isStatic = false;
            var obstacle = leafMesh.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one;
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;
            obstacle.enabled = false; // 에디터에서 carving 이 베이크 검증을 막지 않게. SaferoomDoor.Awake 가 켠다

            var door = doorRoot.AddComponent<SaferoomDoor>();
            door.leaf = hinge;
            door.openAngle = openAngle;
            door.startOpen = startOpen;
            return door;
        }

        // 시작 세이프룸 (북쪽 문, 닫힌 채 시작) + 나가면 디렉터 활성화
        static void StartRoom(Ctx c, float x0, float z0, float x1, float z1, float doorX0, float doorX1, string hint, float y = 0f,
            string exitMessage = null)
        {
            Room(c.level, c.dyn, c.m, "StartSaferoom", x0, z0, x1, z1, true, doorX0, doorX1, -100f, false, y);
            Vector3 center = new Vector3((x0 + x1) * 0.5f, y + 1.5f, (z0 + z1) * 0.5f);
            Vector3 size = new Vector3(x1 - x0 + 0.4f, 3.4f, z1 - z0 + 0.6f);
            var exit = ZoneGet<SaferoomExit>(c.events, "SaferoomExit", center, size);
            if (exitMessage != null) exit.message = exitMessage;
            Hint(c.events, center, size - new Vector3(0.4f, 0.4f, 0.6f), hint);
            Reverb(c, "StartSaferoom", center, 3.5f, 6f, AudioReverbPreset.Room);
        }

        // 도착 세이프룸 (남쪽 문, 열린 채 시작): 구급상자 4 + 진통제 2 + 탄약. 모두 들어와 문을 닫으면 클리어
        static void EndRoom(Ctx c, float x0, float z0, float x1, float z1, float doorX0, float doorX1, float y = 0f)
        {
            SaferoomDoor door = Room(c.level, c.dyn, c.m, "EndSaferoom", x0, z0, x1, z1, false, doorX0, doorX1, 100f, true, y);
            Transform props = new GameObject("EndSaferoom_Props").transform;
            props.SetParent(c.level, false);
            ItemTable(props, c.m, new Vector3(x1 - 0.8f, y, (z0 + z1) * 0.5f + 0.4f),
                ItemType.Medkit, ItemType.Medkit, ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills);
            AmmoPile(props, c.m, new Vector3(x0 + 1f, y, z1 - 1.5f));

            var zoneGo = new GameObject("EndSaferoomZone") { layer = 2 };
            zoneGo.transform.SetParent(c.events, false);
            zoneGo.transform.localPosition = new Vector3((x0 + x1) * 0.5f, y + 1.5f, (z0 + z1) * 0.5f + 0.1f);
            var box = zoneGo.AddComponent<BoxCollider>();
            box.isTrigger = true;
            box.size = new Vector3(x1 - x0, 3f, z1 - z0 - 0.2f);
            zoneGo.AddComponent<EndSaferoom>().door = door;
            Reverb(c, "EndSaferoom", zoneGo.transform.localPosition, 3.5f, 6f, AudioReverbPreset.Room);
            Hint(c.events, new Vector3((x0 + x1) * 0.5f, y + 1.5f, z0 - 6f), new Vector3(x1 - x0 + 6f, 3f, 8f), "세이프룸이 보인다! 모두 들어가 문을 닫아라");
        }

        // ---------------- Events ----------------

        // 크레센도 장애물 (셔터/잔해): NavMesh carving 으로 길을 막았다가 openDelay 동안 openOffset 만큼 움직인다
        static CrescendoGate Gate(Ctx c, string name, Vector3 center, Vector3 size, Material mat, Vector3 openOffset, float delay,
            string holdMessage = null, string openedMessage = null)
        {
            var gateGo = new GameObject(name);
            gateGo.transform.SetParent(c.dyn, false);
            GameObject body = Box(gateGo.transform, name + "_Body", center, size, mat);
            body.isStatic = false;
            var obstacle = body.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one;
            obstacle.carving = true;
            obstacle.enabled = false; // CrescendoGate.Awake 가 켠다
            var gate = gateGo.AddComponent<CrescendoGate>();
            gate.shutter = body.transform;
            gate.openOffset = openOffset;
            gate.openDelay = delay;
            if (holdMessage != null) gate.holdMessage = holdMessage;
            if (openedMessage != null) gate.openedMessage = openedMessage;
            return gate;
        }

        // 벽 패널 버튼 (패닉 트리거). yaw = 패널이 바라보는 방향
        static PanicTrigger PanicButton(Transform parent, Mats m, Vector3 pos, float yaw, string prompt, string message, CrescendoGate gate, int waves)
        {
            var btn = new GameObject("PanicButton") { layer = Layers.Interactable };
            btn.transform.SetParent(parent, false);
            btn.transform.localPosition = pos;
            btn.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var col = btn.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(1f, 1f, 1f);
            var panic = btn.AddComponent<PanicTrigger>();
            panic.prompt = prompt;
            panic.message = message;
            panic.gate = gate;
            panic.waves = waves;
            Box(btn.transform, "Panel", Vector3.zero, new Vector3(0.5f, 0.7f, 0.12f), m.metal).GetComponent<Collider>().enabled = false;
            Part(btn.transform, PrimitiveType.Cube, "Button", new Vector3(0f, 0.08f, 0.08f), new Vector3(0.18f, 0.18f, 0.06f), m.button);
            return panic;
        }
    }
}
