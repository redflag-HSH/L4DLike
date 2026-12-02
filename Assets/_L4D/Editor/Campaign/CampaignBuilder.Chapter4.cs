using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 챕터 4 "쇼핑몰" (밤, 질주 이벤트)
    //   시작 세이프룸(주차장 관리실) x[-5,5] z[-10,-2] → 주차장 x[-40,40] z[-2,48] (경보차 2대)
    //   → 쇼핑몰 x[-40,40] z[48,132]: 로비 z[48,60] → 아트리움 x[-14,14] z[60,112] (분수, 2층 난간)
    //     양옆 매장 6곳 (서: 의류/약국/전자, 동: 스포츠(무기)/서점) → 푸드코트 z[112,132]
    //   질주: 아트리움에 들어서면 경보 → 푸드코트 북쪽 보안실 x[-6,6] z[120,132] 에서 끌 때까지 호드 무한
    //     경보를 끄면 보안실 뒤 셔터가 열린다 → 서비스 통로 z[132,150] → 하역장 x[-30,30] z[150,182]
    //   → 도착 세이프룸 x[-5,5] z[182,190]
    public static partial class CampaignBuilder
    {
        static void Chapter4(Ctx c)
        {
            Lighting(new Color(0.6f, 0.66f, 0.85f), 0.45f, new Vector3(42f, 150f, 0f),
                new Color(0.16f, 0.18f, 0.26f), new Color(0.12f, 0.12f, 0.16f), new Color(0.05f, 0.05f, 0.06f), new Color(0.12f, 0.13f, 0.18f), 0.024f);
            Mats m = c.m;
            Block(c.level, "Ground", -50f, -20f, 50f, 200f, -1f, 0f, m.asphalt);

            C4_Parking(c);
            C4_MallShell(c);
            C4_Stores(c);
            C4_FoodCourtAndGauntlet(c);
            C4_LoadingDock(c);

            c.flow = new[]
            {
                new Vector3(0f, 0f, -6f), new Vector3(0f, 0f, 6f), new Vector3(0f, 0f, 28f), new Vector3(0f, 0f, 44f),
                new Vector3(0f, 0f, 53f), new Vector3(0f, 0f, 64f), new Vector3(-8f, 0f, 74f), new Vector3(-3f, 0f, 90f),
                new Vector3(0f, 0f, 104f), new Vector3(0f, 0f, 116f), new Vector3(0f, 0f, 126f), new Vector3(0f, 0f, 136f),
                new Vector3(0f, 0f, 148f), new Vector3(0f, 0f, 162f), new Vector3(0f, 0f, 178f), new Vector3(0f, 0f, 186f),
            };
        }

        static void C4_Parking(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Parking").transform;
            s.SetParent(c.level, false);

            StartRoom(c, -5f, -10f, 5f, -2f, -1f, 1f, "쇼핑몰을 가로질러 북쪽 하역장으로 빠져나가자");
            Block(s, "SR_FillW", -14f, -16f, -5.3f, -1.7f, 0f, 8f, m.concrete);
            Block(s, "SR_FillE", 5.3f, -16f, 14f, -1.7f, 0f, 8f, m.concrete);
            Block(s, "SR_FillS", -14f, -16f, 14f, -10.3f, 0f, 8f, m.concrete);
            Block(s, "SR_Upper", -14f, -16f, 14f, -1.7f, 3.45f, 8f, m.concrete);
            Transform props = new GameObject("SR_Props").transform;
            props.SetParent(c.level, false);
            WeaponTable(props, m, new Vector3(-4.2f, 0f, -6.5f), c.db.smg, c.db.baseballBat, c.db.pumpShotgun, c.db.fireAxe, c.db.machete);
            ItemTable(props, m, new Vector3(4.2f, 0f, -7f), ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills);
            AmmoPile(props, m, new Vector3(3.6f, 0f, -3.3f));
            SaferoomGear(props, m, c.db, "Armor_AmmoRig", "Belt_Ammo", "Backpack_Ammo");

            // 주차장 둘레: 주차 빌딩
            Building(s, m, "GarageSW", -40f, -16f, -14f, -1.7f, 8f, m.concrete, float.NaN, -1.7f);
            Building(s, m, "GarageSE", 14f, -16f, 40f, -1.7f, 8f, m.concrete, float.NaN, -1.7f);
            Building(s, m, "W", -52f, -16f, -40f, 60f, 10f, m.beige, -40f);
            Building(s, m, "E", 40f, -16f, 52f, 60f, 10f, m.brick, 40f);

            // 주차 칸 표시 + 주차된 차 3줄
            for (float x = -38f; x <= 38f; x += 3f)
                foreach (float z in new[] { 10f, 24f, 38f })
                    if (Mathf.Abs(x) > 6f) Deco(s, "ParkLine", x - 0.06f, z - 2.4f, x + 0.06f, z + 2.4f, 0.001f, 0.012f, m.laneWhite);
            foreach (float z in new[] { 10f, 24f, 38f })
                for (float x = -35f; x <= 35f; x += 6f)
                {
                    if (Mathf.Abs(x) < 7f || _rng.NextDouble() < 0.35) continue;
                    Car(s, m, new Vector3(x + Rand(-0.3f, 0.3f), 0f, z + Rand(-0.4f, 0.4f)), (_rng.NextDouble() < 0.5 ? 0f : 180f) + Rand(-8f, 8f));
                }
            Car(s, m, new Vector3(-22f, 0f, 24.3f), 4f, true);
            Car(s, m, new Vector3(22f, 0f, 9.7f), 178f, true);
            Car(s, m, new Vector3(3f, 0f, 18f), 70f);
            Box(s, "CartCorral1", new Vector3(-30f, 0.5f, 31f), new Vector3(1.2f, 1f, 4f), m.metal);
            Box(s, "CartCorral2", new Vector3(28f, 0.5f, 17f), new Vector3(1.2f, 1f, 4f), m.metal);
            Box(s, "Ambulance", new Vector3(13f, 1.2f, 43f), new Vector3(2.2f, 2.4f, 5f), m.saferoomWall, 70f);
            ItemTable(s, m, new Vector3(16f, 0f, 46f), new[] { ItemType.Pills, ItemType.Medkit, ItemType.Pills }, ThrowableType.Bile, ThrowableType.Smoke);
            foreach (float x in new[] { -20f, -10f, 10f, 20f })
                Box(s, "Planter", new Vector3(x, 0.4f, 46.2f), new Vector3(3f, 0.8f, 1.2f), m.concrete);
            KeyFactory.PlaceKey(s, KeyCatalog.Card, new Vector3(-20f, 0.81f, 46.2f), 10f); // 신발 매장 관리 사무실 카드키
            foreach (float x in new[] { -20f, 20f })
                foreach (float z in new[] { 5f, 18f, 31f })
                {
                    Box(s, "LotPole", new Vector3(x, 4f, z), new Vector3(0.25f, 8f, 0.25f), m.pole);
                    if (_rng.NextDouble() < 0.6) PointLight(s, "LotLight", new Vector3(x, 7.6f, z), new Color(1f, 0.85f, 0.6f), 16f, 2.6f, _rng.NextDouble() < 0.3);
                }
            FireBarrel(s, m, new Vector3(-8f, 0f, 44f));
            Hint(c.events, new Vector3(0f, 1.5f, 40f), new Vector3(14f, 3f, 6f), "쇼핑몰 안으로. 경보 장치를 조심해라");
        }

        const float MallH = 8f;

        static void C4_MallShell(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("MallShell").transform;
            s.SetParent(c.level, false);

            Block(s, "Floor", -40f, 48f, 40f, 132f, 0f, 0.02f, m.marble);
            Block(s, "Roof", -40.3f, 47.7f, 40.3f, 132.3f, MallH, MallH + 0.4f, m.roof);
            Block(s, "WallW", -40.3f, 48f, -40f, 132f, 0f, MallH, m.beige);
            Block(s, "WallE", 40f, 48f, 40.3f, 132f, 0f, MallH, m.beige);
            Block(s, "WallS_W", -40.3f, 47.7f, -6f, 48f, 0f, MallH, m.beige);
            Block(s, "WallS_E", 6f, 47.7f, 40.3f, 48f, 0f, MallH, m.beige);
            Block(s, "WallS_Top", -6f, 47.7f, 6f, 48f, 4f, MallH, m.beige);
            Block(s, "WallN_W", -40.3f, 132f, -2f, 132.3f, 0f, MallH, m.beige);
            Block(s, "WallN_E", 2f, 132f, 40.3f, 132.3f, 0f, MallH, m.beige);
            Block(s, "WallN_Top", -2f, 132f, 2f, 132.3f, 3f, MallH, m.beige);
            Deco(s, "EntranceGlassW", -6f, 47.8f, -3.2f, 47.9f, 0f, 4f, m.storeGlass);
            Deco(s, "EntranceGlassE", 3.2f, 47.8f, 6f, 47.9f, 0f, 4f, m.storeGlass);
            Deco(s, "MallSign", -8f, 47.4f, 8f, 47.6f, 5f, 6.6f, m.windowLit);

            // 로비
            Box(s, "InfoDesk", new Vector3(0f, 0.55f, 56.5f), new Vector3(4f, 1.1f, 1.6f), m.marble);
            Box(s, "BenchL1", new Vector3(-20f, 0.25f, 54f), new Vector3(3f, 0.5f, 0.8f), m.table);
            Box(s, "BenchL2", new Vector3(20f, 0.25f, 54f), new Vector3(3f, 0.5f, 0.8f), m.table);
            foreach (float x in new[] { -28f, 28f })
                PointLight(s, "LobbyLight", new Vector3(x, MallH - 0.8f, 54f), new Color(1f, 0.9f, 0.75f), 14f, 2f, x > 0f, x > 0f);

            // 아트리움: 분수, 키오스크, 2층 난간(장식) + 기둥
            Block(s, "FountainRim", -3.5f, 70.5f, 3.5f, 77.5f, 0f, 0.8f, m.marble);
            Deco(s, "FountainWater", -3.2f, 70.8f, 3.2f, 77.2f, 0.8f, 0.85f, m.fountain);
            Box(s, "FountainStatue", new Vector3(0f, 1.8f, 74f), new Vector3(1f, 2f, 1f), m.marble);
            Box(s, "Kiosk1", new Vector3(-7.5f, 0.65f, 86f), new Vector3(3f, 1.3f, 2f), m.carBlue);
            Box(s, "Kiosk2", new Vector3(7.5f, 0.65f, 92f), new Vector3(3f, 1.3f, 2f), m.carRed);
            Box(s, "Kiosk3", new Vector3(-6.5f, 0.65f, 103f), new Vector3(3f, 1.3f, 2f), m.trainStripe);
            Box(s, "PlanterA1", new Vector3(5f, 0.45f, 81f), new Vector3(2f, 0.9f, 2f), m.concrete);
            Box(s, "PlanterA2", new Vector3(-3f, 0.45f, 96f), new Vector3(2f, 0.9f, 2f), m.concrete);
            foreach (float x in new[] { -12f, 12f })
            {
                Deco(s, "Balcony", x - 2f, 60f, x + 2f, 112f, 4f, 4.3f, m.marble);
                float edge = x < 0f ? x + 2f : x - 2f;
                Deco(s, "BalconyRail", edge - 0.05f, 60f, edge + 0.05f, 112f, 4.3f, 5.3f, m.storeGlass);
                foreach (float z in new[] { 64f, 76f, 88f, 100f })
                    Box(s, "BalconyPillar", new Vector3(edge, 2f, z), new Vector3(0.6f, 4f, 0.6f), m.marble);
            }
            for (int i = 0; i < 3; i++)
                PointLight(s, "SkylightGlow", new Vector3(0f, MallH - 0.8f, 66f + i * 20f), new Color(0.65f, 0.75f, 1f), 18f, 2.2f, i == 1, false);

            Reverb(c, "Lobby", new Vector3(0f, 4f, 54f), 12f, 18f, AudioReverbPreset.Stoneroom);
            Reverb(c, "Atrium", new Vector3(0f, 4f, 86f), 16f, 24f, AudioReverbPreset.Stoneroom);
        }

        // 매장 한 칸: 앞면(x=frontX)에 z[open0,open1] 입구
        static Transform Store(Transform parent, Mats m, string name, float frontX, float backX, float z0, float z1, float open0, float open1, Material sign, bool lit)
        {
            Transform st = new GameObject(name).transform;
            st.SetParent(parent, false);
            float sgn = Mathf.Sign(backX - frontX);
            float fx0 = sgn > 0 ? frontX - 0.3f : frontX, fx1 = sgn > 0 ? frontX : frontX + 0.3f;
            Block(st, "FrontS", fx0, z0, fx1, open0, 0f, MallH, m.beige);
            Block(st, "FrontN", fx0, open1, fx1, z1, 0f, MallH, m.beige);
            Block(st, "FrontTop", fx0, open0, fx1, open1, 3.6f, MallH, m.beige);
            Deco(st, "Sign", sgn > 0 ? frontX - 0.35f : frontX + 0.3f, open0, sgn > 0 ? frontX - 0.3f : frontX + 0.35f, open1, 3.8f, 4.6f, sign);
            if (lit) PointLight(st, "StoreLight", new Vector3((frontX + backX) * 0.5f, MallH - 1.2f, (z0 + z1) * 0.5f), new Color(1f, 0.92f, 0.8f), 13f, 1.8f);
            return st;
        }

        static void C4_Stores(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Stores").transform;
            s.SetParent(c.level, false);

            // 매장 사이 벽 / 로비·푸드코트 쪽 벽
            foreach (float side in new[] { -1f, 1f })
            {
                float inner = 14f * side, outer = 40f * side;
                float a = Mathf.Min(inner, outer), b = Mathf.Max(inner, outer);
                Block(s, "StoreWallLobby", a, 59.7f, b, 60f, 0f, MallH, m.beige);
                Block(s, "StoreWall1", a, 76f, b, 76.3f, 0f, MallH, m.beige);
                Block(s, "StoreWall2", a, 94f, b, 94.3f, 0f, MallH, m.beige);
                Block(s, "StoreWallFood", a, 112f, b, 112.3f, 0f, MallH, m.beige);
            }

            // 서쪽: 의류 / 약국 / 전자
            Transform w1 = Store(s, m, "Clothing", -14f, -40f, 60f, 76f, 64f, 72f, m.carRed, true);
            for (float z = 63f; z < 75f; z += 3.5f)
                Box(w1, "Rack", new Vector3(-24f, 0.75f, z), new Vector3(8f, 1.5f, 0.5f), m.metal);
            Transform w2 = Store(s, m, "Pharmacy", -14f, -40f, 76.3f, 94f, 81f, 89f, m.trainStripe, true);
            for (float x = -36f; x < -20f; x += 4f)
                Box(w2, "Shelf", new Vector3(x, 1.1f, 85f), new Vector3(1f, 2.2f, 10f), m.shelf);
            Box(w2, "Counter", new Vector3(-17f, 0.55f, 91.5f), new Vector3(1f, 1.1f, 3f), m.marble);
            ItemTable(w2, m, new Vector3(-17f, 0f, 79.2f), new[] { ItemType.Pills, ItemType.Pills, ItemType.Pills, ItemType.Medkit, ItemType.Medkit }, ThrowableType.PipeBomb, ThrowableType.Molotov);
            Transform w3 = Store(s, m, "Electronics", -14f, -40f, 94.3f, 112f, 99f, 107f, m.carBlue, false);
            for (float z = 97f; z < 111f; z += 4f)
                Box(w3, "Shelf", new Vector3(-28f, 0.9f, z), new Vector3(12f, 1.8f, 0.8f), m.shelf);
            PointLight(w3, "BrokenLight", new Vector3(-27f, MallH - 1.2f, 103f), new Color(0.8f, 0.9f, 1f), 12f, 1.6f, true, true);

            // 동쪽: 신발 / 스포츠(무기) / 서점
            Transform e1 = Store(s, m, "Shoes", 14f, 40f, 60f, 76f, 64f, 72f, m.containerOrange, false);
            for (float z = 62f; z < 75f; z += 4f)
                Box(e1, "Display", new Vector3(30f, 0.6f, z), new Vector3(6f, 1.2f, 1.2f), m.table);
            // 관리 사무실 (신발 매장 안쪽): 보안 카드키로 잠김 (카드 = 쇼핑몰 입구 화단 위) — 샷건·구급상자·파이프 폭탄
            KeyFactory.LockedRoom(e1, c.dyn, "MallOffice", 35.2f, 66f, 39.7f, 71f, KeyFactory.Side.West, 68.5f, 1.4f, KeyCatalog.Card, m.tile, m.beige, m.metal);
            WeaponTable(e1, m, new Vector3(39.1f, 0f, 68.5f), c.db.pumpShotgun);
            ItemTable(e1, m, new Vector3(36.9f, 0f, 70f), new[] { ItemType.Medkit, ItemType.Pills }, ThrowableType.PipeBomb);
            Transform e2 = Store(s, m, "SportingGoods", 14f, 40f, 76.3f, 94f, 81f, 89f, m.containerGreen, true);
            if (c.db.vector != null) WeaponTable(e2, m, new Vector3(22f, 0f, 85f), c.db.assaultRifle, c.db.baseballBat, c.db.vector, c.db.fireAxe, c.db.huntingRifle, c.db.baseballBat);
            else WeaponTable(e2, m, new Vector3(22f, 0f, 85f), c.db.assaultRifle, c.db.baseballBat, c.db.huntingRifle, c.db.fireAxe, c.db.baseballBat);
            AmmoPile(e2, m, new Vector3(26f, 0f, 90.5f));
            for (float z = 79f; z < 93f; z += 4.5f)
                Box(e2, "Shelf", new Vector3(35f, 1.1f, z), new Vector3(6f, 2.2f, 1f), m.shelf);
            Transform e3 = Store(s, m, "Books", 14f, 40f, 94.3f, 112f, 99f, 107f, m.beige, true);
            for (float x = 20f; x < 38f; x += 4f)
                Box(e3, "Bookshelf", new Vector3(x, 1.1f, 104f), new Vector3(1f, 2.2f, 12f), m.crate);

            Hint(c.events, new Vector3(0f, 1.5f, 55f), new Vector3(14f, 3f, 6f), "동쪽 스포츠 매장에 무기, 서쪽 약국에 약이 있다");
        }

        static void C4_FoodCourtAndGauntlet(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("FoodCourt").transform;
            s.SetParent(c.level, false);

            for (float x = -32f; x <= 32f; x += 6f)
                foreach (float z in new[] { 116f, 124f })
                {
                    if ((Mathf.Abs(x) < 9f && z > 118f) || Mathf.Abs(x) < 4f) continue; // 보안실 앞/입구 동선은 비움
                    Box(s, "Table", new Vector3(x + Rand(-0.5f, 0.5f), 0.38f, z + Rand(-0.6f, 0.6f)), new Vector3(1.3f, 0.75f, 1.3f), m.table, Rand(0f, 45f));
                }
            Block(s, "StallsW", -38f, 128.5f, -9f, 132f, 0f, 1.1f, m.marble);
            Block(s, "StallsE", 9f, 128.5f, 38f, 132f, 0f, 1.1f, m.marble);
            Deco(s, "StallSignsW", -38f, 131.6f, -9f, 131.9f, 3f, 4.2f, m.windowLit);
            Deco(s, "StallSignsE", 9f, 131.6f, 38f, 131.9f, 3f, 4.2f, m.windowLit);
            foreach (float x in new[] { -24f, 24f })
                PointLight(s, "FoodLight", new Vector3(x, MallH - 1f, 122f), new Color(1f, 0.85f, 0.65f), 16f, 2.2f, x < 0f, x < 0f);

            // 보안실: 경보 해제 스위치 + 서비스 셔터
            Transform office = new GameObject("SecurityOffice").transform;
            office.SetParent(s, false);
            Block(office, "WallW", -6.3f, 119.7f, -6f, 132f, 0f, 4f, m.darkWall);
            Block(office, "WallE", 6f, 119.7f, 6.3f, 132f, 0f, 4f, m.darkWall);
            Block(office, "WallS_W", -6.3f, 119.7f, -1.5f, 120f, 0f, 4f, m.darkWall);
            Block(office, "WallS_E", 1.5f, 119.7f, 6.3f, 120f, 0f, 4f, m.darkWall);
            Block(office, "WallS_Top", -1.5f, 119.7f, 1.5f, 120f, 2.6f, 4f, m.darkWall);
            Block(office, "Ceiling", -6.3f, 119.7f, 6.3f, 132f, 4f, 4.2f, m.darkWall);
            Box(office, "Desk", new Vector3(-3.5f, 0.45f, 127f), new Vector3(3f, 0.9f, 1.2f), m.table);
            Box(office, "Monitors", new Vector3(-3.5f, 1.2f, 127.4f), new Vector3(2.6f, 0.6f, 0.2f), m.window);
            Box(office, "Lockers", new Vector3(5.5f, 1f, 123f), new Vector3(0.6f, 2f, 3f), m.metal);
            Fluorescent(office, m, new Vector3(0f, 3.85f, 126f), true, true);

            CrescendoGate gate = Gate(c, "ServiceShutter", new Vector3(0f, 1.5f, 132.15f), new Vector3(4f, 3f, 0.3f), m.shutter,
                new Vector3(0f, 2.8f, 0f), 4f, "서비스 셔터 개방 중...", "셔터가 열렸다! 하역장으로!");

            // 거치 무기: 푸드코트 보안실 앞 미니건 — 아트리움(남쪽)을 본다. 한 명이 경보를 끄러 간 동안 버티는 자리
            Mounted(c, MountedType.Minigun, new Vector3(2.5f, 0f, 113.5f), 180f, 110f);

            var sw = new GameObject("AlarmSwitch") { layer = Layers.Interactable };
            sw.transform.SetParent(office, false);
            sw.transform.localPosition = new Vector3(3.8f, 1.3f, 131.75f);
            sw.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            var swCol = sw.AddComponent<BoxCollider>();
            swCol.isTrigger = true;
            swCol.size = Vector3.one;
            var alarmSwitch = sw.AddComponent<AlarmSwitch>();
            alarmSwitch.prompt = "경보 해제";
            alarmSwitch.gate = gate;
            Box(sw.transform, "Panel", Vector3.zero, new Vector3(0.7f, 0.9f, 0.12f), m.metal).GetComponent<Collider>().enabled = false;
            Part(sw.transform, PrimitiveType.Cube, "Lever", new Vector3(0f, 0.1f, 0.09f), new Vector3(0.12f, 0.35f, 0.08f), m.hazard);

            // 질주 트리거: 아트리움 입구. 경보 벨 + 경광등 (경보 중에만)
            var gauntlet = ZoneGet<GauntletTrigger>(c.events, "Gauntlet", new Vector3(0f, 1.5f, 64f), new Vector3(28f, 3f, 5f));
            gauntlet.message = "쇼핑몰 경보가 울렸다! 푸드코트 뒤 보안실에서 경보를 꺼라!";
            gauntlet.stoppedMessage = "경보 해제! 보안실 뒤 셔터로 빠져나가라";
            alarmSwitch.gauntlet = gauntlet;
            var bell = new GameObject("AlarmBell").transform;
            bell.SetParent(c.dyn, false);
            bell.localPosition = new Vector3(0f, 6f, 88f);
            gauntlet.alarmSource = bell;
            var alarmLights = new GameObject("AlarmLights");
            alarmLights.transform.SetParent(c.dyn, false);
            foreach (Vector3 p in new[] { new Vector3(0f, 7f, 70f), new Vector3(0f, 7f, 100f), new Vector3(0f, 7f, 124f) })
            {
                Light l = PointLight(alarmLights.transform, "AlarmLight", p, new Color(1f, 0.15f, 0.1f), 22f, 3f);
                var f = l.gameObject.AddComponent<LightFlicker>();
                f.amount = 1f;
                f.speed = 14f;
            }
            alarmLights.SetActive(false);
            gauntlet.alarmVisual = alarmLights;

            Reverb(c, "FoodCourt", new Vector3(0f, 4f, 122f), 14f, 20f, AudioReverbPreset.Stoneroom);
            Hint(c.events, new Vector3(0f, 1.5f, 114f), new Vector3(20f, 3f, 4f), "보안실(정면)의 스위치로 경보를 꺼라!");
        }

        static void C4_LoadingDock(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("LoadingDock").transform;
            s.SetParent(c.level, false);

            // 서비스 통로 z[132,150]
            Block(s, "CorridorW", -2.8f, 132.3f, -2.5f, 150f, 0f, 4f, m.concrete);
            Block(s, "CorridorE", 2.5f, 132.3f, 2.8f, 150f, 0f, 4f, m.concrete);
            Block(s, "CorridorCeiling", -2.8f, 132.3f, 2.8f, 150f, 4f, 4.2f, m.concrete);
            Fluorescent(s, m, new Vector3(0f, 3.85f, 138f));
            Fluorescent(s, m, new Vector3(0f, 3.85f, 146f), true, true);
            Block(s, "BackW", -40f, 132.3f, -2.8f, 150f, 0f, MallH, m.concrete);
            Block(s, "BackE", 2.8f, 132.3f, 40f, 150f, 0f, MallH, m.concrete);

            Building(s, m, "W", -40f, 150f, -30f, 196f, 9f, m.concrete, -30f);
            Building(s, m, "E", 30f, 150f, 40f, 196f, 9f, m.brick, 30f);
            Deco(s, "DockLine", -30f, 150f, 30f, 150.2f, 0.001f, 0.012f, m.hazard);
            for (int i = 0; i < 3; i++)
            {
                float z = 158f + i * 8f;
                Deco(s, "BayDoor", -30.05f, z - 2f, -29.95f, z + 2f, 0f, 3.5f, m.shutter);
                if (i != 1) Truck(s, m, new Vector3(-24f, 0f, z), -90f, i == 0 ? m.containerBlue : m.containerRed);
            }
            Box(s, "Forklift", new Vector3(12f, 0.9f, 160f), new Vector3(1.4f, 1.8f, 2.4f), m.stripe, 30f);
            Box(s, "Dumpster1", new Vector3(26f, 0.65f, 168f), new Vector3(2f, 1.3f, 1.2f), m.dumpster, 90f);
            Box(s, "Dumpster2", new Vector3(26f, 0.65f, 172f), new Vector3(2f, 1.3f, 1.2f), m.dumpster, 90f);
            for (int i = 0; i < 4; i++)
                Box(s, "Pallets", new Vector3(8f + i * 3f, 0.3f, 176f), new Vector3(1.2f, 0.6f, 1.2f), m.pallet, Rand(0f, 30f));
            Crates(s, m, new Vector3(18f, 0f, 154f));
            Crates(s, m, new Vector3(-14f, 0f, 176f));
            Lamp(s, m, new Vector3(-8f, 0f, 156f), true);
            Lamp(s, m, new Vector3(22f, 0f, 162f), true, true);
            Lamp(s, m, new Vector3(-20f, 0f, 178f), false);
            FireBarrel(s, m, new Vector3(6f, 0f, 170f));

            EndRoom(c, -5f, 182f, 5f, 190f, -1f, 1f);
            Block(s, "SR_FillW", -30f, 181.7f, -5.3f, 196f, 0f, 9f, m.beige);
            Block(s, "SR_FillE", 5.3f, 181.7f, 30f, 196f, 0f, 9f, m.beige);
            Block(s, "SR_FillN", -30f, 190.3f, 30f, 196f, 0f, 9f, m.beige);
            Block(s, "SR_Upper", -30f, 181.7f, 30f, 196f, 3.45f, 9f, m.beige);
            Reverb(c, "ServiceCorridor", new Vector3(0f, 2f, 141f), 3f, 7f, AudioReverbPreset.Hallway);
        }
    }
}
