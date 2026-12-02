using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // PVP 데스매치 맵 "화물 야적장" (2026-10-10): 84×60m 야적장, 원점 기준 점대칭(180° 돌리면 같은 맵) — 팀전·개인전 공용 (Deathmatch)
    //   좌표: x ∈ [-42, 42] (서 = 알파 진영, 동 = 브라보 진영), z ∈ [-30, 30]. 서쪽 진영 + 북쪽 마당을 정하고 Mirror 로 동쪽 진영 + 남쪽 마당을 똑같이 → 양 팀 공정
    //   가운데 = 창고(14×10, 문 4개, 판형 방탄복·구급상자) + 옥상(경사로 2개, 헌팅 라이플)
    //   북/남 = 컨테이너 두 줄 사이 골목(샷건·경량 조끼) + 벽 쪽 길(차·팔레트) + 모서리 망루(경사로, 소총)
    //   진영과 가운데 사이 = 낮은 방벽(뛰어넘기 0.95m)·트럭·차·드럼통. 줍기는 모두 다시 생긴다 (respawnTime)
    public static partial class CampaignBuilder
    {
        class ArenaPoints
        {
            public readonly List<(Vector3 p, float yaw)> teamA = new List<(Vector3, float)>(), teamB = new List<(Vector3, float)>(), ffa = new List<(Vector3, float)>();
            public readonly List<Vector3> roam = new List<Vector3>();
        }

        const float WarehouseH = 4.5f;

        [MenuItem("L4DLike/Build Arena (데스매치 맵: 화물 야적장)", priority = 8)]
        public static void BuildArena() =>
            BuildDeathmatchScene(1010, "화물 야적장", "L4D_Arena_NavMesh", "Arena_Minimap", L4DSceneBuilder.ArenaPath, new Vector2(-44f, -44f), 88f, ArenaLevel, "Arena");

        // 미니맵을 구울 때 잠시 콜라이더를 끄는 것 (실내 맵의 지붕 — 위에서 쏜 레이가 바닥까지 가게)
        static readonly List<Collider> _minimapHide = new List<Collider>();

        // 데스매치 맵 공용 씬 빌드: 레벨 → NavMesh → 액터 → [Deathmatch](지점·미니맵) → 경로 검증 → GameFlow/HUD/디렉터 설정 → 저장
        static void BuildDeathmatchScene(int seed, string mapName, string navMesh, string minimapFile, string path, Vector2 mapMin, float mapSize,
            System.Action<Ctx, ArenaPoints> level, string label)
        {
            _rng = new System.Random(seed);
            _minimapHide.Clear();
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
            var pts = new ArenaPoints();
            level(c, pts);

            L4DSceneBuilder.BakeNavMesh(c.level.gameObject, navMesh);
            (Vector3 start, float yaw) = pts.teamA[0];
            L4DSceneBuilder.BuildActors(db, start, yaw, true);

            Deathmatch dm = ArenaController(c, pts, mapName, mapMin, mapSize);
            foreach (Collider col in _minimapHide) col.enabled = false;
            Physics.SyncTransforms();
            dm.minimap = BakeMinimap(dm.mapMin, dm.mapSize, minimapFile);
            foreach (Collider col in _minimapHide) col.enabled = true;
            Physics.SyncTransforms();
            ValidateArena(dm, label);

            var flow = Object.FindAnyObjectByType<GameFlow>();
            flow.failWhenAllDown = false;
            flow.restartDelay = 12f;
            Object.FindAnyObjectByType<HUD>().gameObject.AddComponent<DeathmatchHUD>();
            var director = Object.FindAnyObjectByType<AIDirector>();
            director.autoActivate = false;
            director.prePopulation = 0; // 감염자 없음

            L4DSceneBuilder.SaveScene(scene, path);
        }

        // ---------------- Level ----------------

        static void ArenaLevel(Ctx c, ArenaPoints pts)
        {
            // 흐린 오후, 시야는 맵 끝까지 (안개 옅게)
            Lighting(new Color(1f, 0.93f, 0.82f), 1.3f, new Vector3(44f, -32f, 0f),
                new Color(0.55f, 0.58f, 0.64f), new Color(0.42f, 0.42f, 0.42f), new Color(0.2f, 0.19f, 0.17f), new Color(0.56f, 0.58f, 0.62f), 0.006f);
            Mats m = c.m;
            Transform L = c.level;
            Transform props = new GameObject("Props").transform;
            props.SetParent(L, false);

            Block(L, "Ground", -46f, -34f, 46f, 34f, -0.5f, 0f, m.asphalt);
            Deco(L, "CenterPad", -10f, -8f, 10f, 8f, 0f, 0.02f, m.concrete);
            // 둘레 담 (4.5m) + 보이지 않는 벽 (담 위로 넘어가기 방지)
            Block(L, "WallN", -43f, 30f, 43f, 31f, 0f, 4.5f, m.concrete);
            Block(L, "WallS", -43f, -31f, 43f, -30f, 0f, 4.5f, m.concrete);
            Block(L, "WallW", -43f, -31f, -42f, 31f, 0f, 4.5f, m.concrete);
            Block(L, "WallE", 42f, -31f, 43f, 31f, 0f, 4.5f, m.concrete);
            InvisibleWall(L, "BoundN", -43f, 30f, 43f, 31f, 4.5f, 16f);
            InvisibleWall(L, "BoundS", -43f, -31f, 43f, -30f, 4.5f, 16f);
            InvisibleWall(L, "BoundW", -43f, -31f, -42f, 31f, 4.5f, 16f);
            InvisibleWall(L, "BoundE", 42f, -31f, 43f, 31f, 4.5f, 16f);

            ArenaHalf(c, props, pts, 1);
            ArenaHalf(c, props, pts, -1);
            ArenaCenter(c, props, pts);
        }

        // 점대칭: s = 1 이면 그대로(서쪽 진영 + 북쪽 마당), -1 이면 원점 기준 180° (동쪽 진영 + 남쪽 마당)
        static Vector3 MP(int s, float x, float y, float z) => new Vector3(x * s, y, z * s);
        static float MY(int s, float yaw) => s > 0 ? yaw : yaw + 180f;

        static GameObject MBlock(Transform parent, int s, string name, float x0, float z0, float x1, float z1, float y0, float y1, Material mat) =>
            s > 0 ? Block(parent, name, x0, z0, x1, z1, y0, y1, mat) : Block(parent, name, -x1, -z1, -x0, -z0, y0, y1, mat);

        // 콘크리트 방벽 (0.95m — 뛰어넘을 수 있음). alongZ = 길이 방향
        static void Jersey(Transform parent, Mats m, Vector3 pos, bool alongZ, float length = 3f)
        {
            Box(parent, "Barrier", pos + Vector3.up * 0.475f, alongZ ? new Vector3(0.6f, 0.95f, length) : new Vector3(length, 0.95f, 0.6f), m.concrete);
            Part(parent, PrimitiveType.Cube, "BarrierStripe", pos + Vector3.up * 0.75f, alongZ ? new Vector3(0.62f, 0.12f, length * 0.98f) : new Vector3(length * 0.98f, 0.12f, 0.62f), m.hazard);
        }

        static void Barrel(Transform parent, Mats m, Vector3 pos)
        {
            var b = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            b.name = "Barrel";
            b.transform.SetParent(parent, false);
            b.transform.localPosition = pos + Vector3.up * 0.5f;
            b.transform.localScale = new Vector3(0.6f, 0.5f, 0.6f);
            b.GetComponent<Renderer>().sharedMaterial = m.barrel;
            b.isStatic = true;
            EnvMeshes.MakeDrum(b);
        }

        // 다시 생기는 줍기 (count 1 + respawnTime)
        static void ArenaWeapon(Transform parent, Mats m, Vector3 pos, WeaponData w, float respawn)
        {
            Transform t = Root(parent, "WeaponSpawn", pos, 0f);
            WeaponTable(t, m, Vector3.zero, w);
            foreach (WeaponPickup p in t.GetComponentsInChildren<WeaponPickup>())
            {
                p.count = 1;
                p.respawnTime = respawn;
            }
        }

        static void ArenaItem(Transform parent, Vector3 pos, ItemType type, float respawn) =>
            L4DSceneBuilder.Item(parent, type, pos + Vector3.up * 0.02f, 1).respawnTime = respawn;

        static void ArenaThrow(Transform parent, Vector3 pos, ThrowableType type, float respawn) =>
            L4DSceneBuilder.Throwable(parent, type, pos + Vector3.up * 0.02f, 1).respawnTime = respawn;

        static void ArenaGear(Transform parent, GameDatabase db, Vector3 pos, string id, float respawn)
        {
            GearPickup g = GearFactory.Place(parent, db.FindGear(id), pos + Vector3.up * 0.02f, 90f);
            if (g != null) g.respawnTime = respawn;
        }

        // 서쪽 진영 + 북쪽 마당 (s = -1 이면 동쪽 진영 + 남쪽 마당)
        static void ArenaHalf(Ctx c, Transform props, ArenaPoints pts, int s)
        {
            Mats m = c.m;
            Transform L = c.level;
            GameDatabase db = c.db;
            int team = s > 0 ? 0 : 1;
            Color tc = GameRules.TeamColors[team];
            Material teamMat = Mat(team == 0 ? "A_TeamAlpha" : "A_TeamBravo", tc * 0.45f, 0.2f, 0f, tc * 0.12f);

            // ---- 진영: 지붕 있는 하역장 (뒤 = 담, 옆 벽, 앞이 열림) ----
            MBlock(L, s, "BaseRoof", -42f, -8.6f, -33f, 8.6f, 3.6f, 3.9f, m.metal);
            MBlock(L, s, "BaseWall", -42f, 8.2f, -33f, 8.6f, 0f, 3.6f, m.brick);
            MBlock(L, s, "BaseWall", -42f, -8.6f, -33f, -8.2f, 0f, 3.6f, m.brick);
            Vector3 sign = MP(s, -37.5f, 0f, 0f);
            Deco(L, "TeamFloor", Mathf.Min(sign.x - 4.5f, sign.x + 4.5f), -8.2f, Mathf.Max(sign.x - 4.5f, sign.x + 4.5f), 8.2f, 0.005f, 0.02f, teamMat);
            Part(props, PrimitiveType.Cube, "TeamBanner", MP(s, -41.85f, 2.4f, 0f), new Vector3(0.05f, 1.6f, 6f), teamMat);
            AmmoPile(props, m, MP(s, -40.6f, 0f, 0f));
            Fluorescent(props, m, MP(s, -37.5f, 3.5f, 0f));
            Jersey(props, m, MP(s, -30.5f, 0f, -4.5f), true);
            Jersey(props, m, MP(s, -30.5f, 0f, 4.5f), true);
            List<(Vector3, float)> teamList = s > 0 ? pts.teamA : pts.teamB;
            foreach (float z in new[] { -5f, -1.7f, 1.7f, 5f })
                teamList.Add((MP(s, -39.5f, 0.05f, z), MY(s, 90f)));
            teamList.Add((MP(s, -35.5f, 0.05f, -6.5f), MY(s, 90f)));
            teamList.Add((MP(s, -35.5f, 0.05f, 6.5f), MY(s, 90f)));

            // ---- 진영과 가운데 사이 ----
            Truck(props, m, MP(s, -16f, 0f, 7.5f), MY(s, 90f), m.containerBlue);
            Jersey(props, m, MP(s, -24f, 0f, 1f), true);
            Jersey(props, m, MP(s, -20f, 0f, -3.5f), false);
            Car(props, m, MP(s, -25f, 0f, -7.2f), MY(s, 20f));
            Barrel(props, m, MP(s, -13.2f, 0f, -7f));
            Barrel(props, m, MP(s, -12.5f, 0f, -7.8f));
            Barrel(props, m, MP(s, -13.6f, 0f, -8.1f));
            Box(props, "Pallets", MP(s, -11.5f, 0.55f, -9.8f), new Vector3(1.2f, 1.1f, 1.2f), m.pallet);
            AmmoPile(props, m, MP(s, -13f, 0f, -10.6f));
            ArenaItem(props, MP(s, -27f, 0f, 9.2f), ItemType.Medkit, 40f);
            ArenaThrow(props, MP(s, -26.2f, 0f, 9.2f), ThrowableType.Frag, 45f);
            ArenaItem(props, MP(s, -21f, 0f, -9f), ItemType.Pills, 25f);
            ArenaThrow(props, MP(s, -20.2f, 0f, -9f), ThrowableType.Smoke, 40f);

            // ---- 북쪽 마당: 컨테이너 두 줄 (골목 z 15.3~20.7) + 벽 쪽 길 ----
            Container(props, m, MP(s, -27f, 0f, 14f), MY(s, 90f), true, 1);
            Container(props, m, MP(s, -5f, 0f, 14f), MY(s, 90f), true, 2);
            Container(props, m, MP(s, 21f, 0f, 14f), MY(s, 90f), true, 1);
            Container(props, m, MP(s, -16f, 0f, 22f), MY(s, 90f), true, 2);
            Container(props, m, MP(s, 12f, 0f, 22f), MY(s, 90f), true, 1);
            Container(props, m, MP(s, 33f, 0f, 22.5f), MY(s, 90f), false, 1);
            ArenaWeapon(props, m, MP(s, -16f, 0f, 18f), db.pumpShotgun, 30f);
            ArenaGear(props, db, MP(s, 8f, 0f, 18f), "Armor_Light", 45f);
            ArenaItem(props, MP(s, 24f, 0f, 26.5f), ItemType.Pills, 25f);
            Car(props, m, MP(s, -4f, 0f, 26.5f), MY(s, 90f));
            Crates(props, m, MP(s, 6f, 0f, 27f));
            Box(props, "Pallets", MP(s, 16f, 0.55f, 26.5f), new Vector3(1.2f, 1.1f, 1.2f), m.pallet);
            Box(props, "Pallets", MP(s, 17.3f, 0.55f, 26.8f), new Vector3(1.2f, 1.1f, 1.2f), m.pallet);
            Lamp(props, m, MP(s, -20f, 0f, 29.3f), true);
            Lamp(props, m, MP(s, 10f, 0f, 29.3f), true);

            // ---- 모서리 망루 (높이 2.7m, 경사로) : 아래는 지붕 덮인 구석 ----
            MBlock(L, s, "Perch", -42f, 23.5f, -36f, 30f, 2.4f, 2.7f, m.metal);
            foreach ((float px, float pz) in new[] { (-36.2f, 23.7f), (-41.8f, 23.7f), (-36.2f, 29.8f) })
                Box(L, "PerchPost", MP(s, px, 1.2f, pz), new Vector3(0.25f, 2.4f, 0.25f), m.pole);
            MBlock(L, s, "PerchRail", -42f, 23.5f, -36f, 23.75f, 2.7f, 3.6f, m.metal);
            MBlock(L, s, "PerchRail", -36.25f, 23.5f, -36f, 25.6f, 2.7f, 3.6f, m.metal);
            MBlock(L, s, "PerchRail", -36.25f, 27.4f, -36f, 30f, 2.7f, 3.6f, m.metal);
            Ramp(L, "PerchRamp", MP(s, -26f, 0f, 26.5f), MP(s, -36f, 2.7f, 26.5f), 1.8f, m.metal);
            ArenaWeapon(props, m, MP(s, -39f, 2.7f, 27f), db.assaultRifle, 30f);

            // ---- 시작/부활 지점 (개인전), 봇 배회 지점 ----
            foreach ((float x, float z) in new[] { (-39.5f, 0f), (-34f, 11f), (-29f, 27.5f), (-9f, 28f), (20f, 28.2f), (35f, 18.5f) })
            {
                Vector3 p = MP(s, x, 0.05f, z);
                pts.ffa.Add((p, Mathf.Atan2(-p.x, -p.z) * Mathf.Rad2Deg));
            }
            foreach ((float x, float y, float z) in new[]
            {
                (-28f, 0f, 0f), (-20f, 0f, -6f), (-12f, 0f, 2f), (-36f, 0f, 10f), (-28f, 0f, 18f), (-10f, 0f, 18f), (4f, 0f, 18f), (28f, 0f, 18f),
                (-20f, 0f, 27f), (2f, 0f, 28f), (26f, 0f, 27.5f), (-39f, 2.7f, 26.5f),
            })
                pts.roam.Add(MP(s, x, y, z));
        }

        // 가운데 창고 (문 4개, 점대칭) + 옥상 (경사로 2개, 낮은 난간)
        static void ArenaCenter(Ctx c, Transform props, ArenaPoints pts)
        {
            Mats m = c.m;
            Transform L = c.level;
            GameDatabase db = c.db;
            const float h = WarehouseH, t = 0.3f, door = 2.4f;
            Material wall = m.brick;
            // 북 (문 x -4.5~-2.5) / 남 (문 x 2.5~4.5)
            Block(L, "WH_N", -7f, 5f - t, -4.5f, 5f, 0f, h, wall);
            Block(L, "WH_N", -2.5f, 5f - t, 7f, 5f, 0f, h, wall);
            Block(L, "WH_NLintel", -4.5f, 5f - t, -2.5f, 5f, door, h, wall);
            Block(L, "WH_S", -7f, -5f, 2.5f, -5f + t, 0f, h, wall);
            Block(L, "WH_S", 4.5f, -5f, 7f, -5f + t, 0f, h, wall);
            Block(L, "WH_SLintel", 2.5f, -5f, 4.5f, -5f + t, door, h, wall);
            // 서 / 동 (문 z -1~1)
            foreach (int s in new[] { 1, -1 })
            {
                MBlock(L, s, "WH_W", -7f, -5f, -7f + t, -1f, 0f, h, wall);
                MBlock(L, s, "WH_W", -7f, 1f, -7f + t, 5f, 0f, h, wall);
                MBlock(L, s, "WH_WLintel", -7f, -1f, -7f + t, 1f, door, h, wall);
            }
            Block(L, "WH_Roof", -7f, -5f, 7f, 5f, h, h + 0.3f, m.roof);
            float top = h + 0.3f, rail = top + 0.9f;
            // 옥상 난간 (경사로가 닿는 자리만 비움) + 경사로 착지대
            Block(L, "WH_RailN", -4f, 4.75f, 7f, 5f, top, rail, m.concrete);
            Block(L, "WH_RailS", -7f, -5f, 4f, -4.75f, top, rail, m.concrete);
            Block(L, "WH_RailW", -7f, -5f, -6.75f, 5f, top, rail, m.concrete);
            Block(L, "WH_RailE", 6.75f, -5f, 7f, 5f, top, rail, m.concrete);
            foreach (int s in new[] { 1, -1 })
            {
                MBlock(L, s, "WH_Landing", -7f, 5f, -4f, 7.6f, h, top, m.metal);
                MBlock(L, s, "WH_LandingRail", -7f, 7.35f, -4f, 7.6f, top, rail, m.metal);
                MBlock(L, s, "WH_LandingRail", -7f, 5f, -6.75f, 7.6f, top, rail, m.metal);
                Ramp(L, "WH_Ramp", MP(s, 5f, 0f, 6.8f), MP(s, -4f, top, 6.8f), 1.6f, m.metal);
            }
            // 안: 선반 두 개(점대칭), 상자, 판형 방탄복(가운데), 구급상자 두 개
            Block(L, "Shelf", -4f, 1.4f, -1f, 2.0f, 0f, 2.2f, m.shelf);
            Block(L, "Shelf", 1f, -2.0f, 4f, -1.4f, 0f, 2.2f, m.shelf);
            Box(L, "Crate", new Vector3(-5.6f, 0.5f, -3.6f), Vector3.one, m.crate, 15f);
            Box(L, "Crate", new Vector3(5.6f, 0.5f, 3.6f), Vector3.one, m.crate, 195f);
            ArenaGear(props, db, Vector3.zero, "Armor_Plate", 60f);
            ArenaItem(props, new Vector3(-5.8f, 0f, 3.8f), ItemType.Medkit, 40f);
            ArenaItem(props, new Vector3(5.8f, 0f, -3.8f), ItemType.Medkit, 40f);
            Fluorescent(props, m, new Vector3(-3f, h - 0.1f, 0f));
            Fluorescent(props, m, new Vector3(3f, h - 0.1f, 0f));
            Reverb(c, "Warehouse", new Vector3(0f, 2f, 0f), 4f, 8f, AudioReverbPreset.Stoneroom);
            // 옥상: 헌팅 라이플 (가운데, 45초마다) + 엄폐 상자
            ArenaWeapon(props, m, new Vector3(0f, top, 0f), db.huntingRifle, 45f);
            Box(L, "RoofCrate", new Vector3(-3.5f, top + 0.5f, -2.5f), Vector3.one, m.crate);
            Box(L, "RoofCrate", new Vector3(3.5f, top + 0.5f, 2.5f), Vector3.one, m.crate);

            pts.roam.Add(new Vector3(0f, 0f, 3f));
            pts.roam.Add(new Vector3(0f, 0f, -3f));
            pts.roam.Add(new Vector3(0f, top, -1.5f));
            pts.roam.Add(new Vector3(0f, top, 1.5f));
        }

        // ---------------- Controller ----------------

        static Deathmatch ArenaController(Ctx c, ArenaPoints pts, string mapName, Vector2 mapMin, float mapSize)
        {
            var go = new GameObject("[Deathmatch]");
            var dm = go.AddComponent<Deathmatch>();
            dm.mapName = mapName;
            dm.primaries = c.db.vector != null ? new[] { c.db.smg, c.db.assaultRifle, c.db.pumpShotgun, c.db.vector } : new[] { c.db.smg, c.db.assaultRifle, c.db.pumpShotgun };
            dm.mapMin = mapMin;
            dm.mapSize = mapSize;
            Transform[] Points(string name, List<(Vector3 p, float yaw)> list)
            {
                Transform root = Empty(go.transform, name, Vector3.zero);
                var arr = new Transform[list.Count];
                for (int i = 0; i < list.Count; i++)
                {
                    arr[i] = Empty(root, $"{name}{i:00}", Vector3.zero);
                    arr[i].position = list[i].p;
                    arr[i].rotation = Quaternion.Euler(0f, list[i].yaw, 0f);
                }
                return arr;
            }
            dm.teamSpawnsA = Points("SpawnA", pts.teamA);
            dm.teamSpawnsB = Points("SpawnB", pts.teamB);
            dm.ffaSpawns = Points("SpawnFFA", pts.ffa);
            var roam = new List<(Vector3, float)>();
            foreach (Vector3 p in pts.roam) roam.Add((p, 0f));
            dm.roamPoints = Points("Roam", roam);
            return dm;
        }

        // 모든 시작·부활·배회 지점이 NavMesh 위이고, 알파 진영에서 브라보 진영·옥상·망루·모든 지점까지 길이 이어지는가
        static void ValidateArena(Deathmatch dm, string label)
        {
            var errors = new List<string>();
            var path = new NavMeshPath();
            if (!NavMesh.SamplePosition(dm.teamSpawnsA[0].position, out NavMeshHit from, 1.5f, NavMesh.AllAreas))
            {
                Debug.LogError($"[L4D] {label} route: FAIL 알파 시작 지점이 NavMesh 밖");
                return;
            }
            int n = 0;
            void Check(string label, Transform[] points)
            {
                foreach (Transform t in points)
                {
                    n++;
                    if (!NavMesh.SamplePosition(t.position, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) errors.Add($"{label}:{t.name} off-mesh {t.position}");
                    else if (!NavMesh.CalculatePath(from.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                        errors.Add($"{label}:{t.name} {path.status} {t.position}");
                }
            }
            Check("A", dm.teamSpawnsA);
            Check("B", dm.teamSpawnsB);
            Check("FFA", dm.ffaSpawns);
            Check("Roam", dm.roamPoints);
            if (errors.Count == 0) Debug.Log($"[L4D] {label} route: OK ({n} points — 진영·개인전 지점·배회 지점 모두 연결)");
            else Debug.LogError($"[L4D] {label} route: FAIL {string.Join(" | ", errors)}");
        }
    }
}
