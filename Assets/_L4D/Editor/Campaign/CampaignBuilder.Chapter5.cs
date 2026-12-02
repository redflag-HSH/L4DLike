using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 챕터 5 "항구" (새벽 안개, 피날레)
    //   시작 세이프룸(항만 사무소) x[-5,5] z[-10,-2] → 부두 도로 x[-18,18] z[-2,40]
    //   → 컨테이너 야적장 x[-45,45] z[40,108]: 남북 통로 A(x=-24)/B(x=0)/C(x=24) + 동서 통로 z=57.5/75.5/93.5, 일부 막힘 (미로)
    //   → 부두 x[-45,45] z[108,150]: 부두 사무소 x[-40,-26] z[112,124] 무전기 → 피날레
    //     호드 60초 → 탱크 → 호드 45초 → 탱크 → 구조 보트 접안 → 탑승 구역 x[30,44] z[143,150] 에 서 있는 전원이 들어가면 탈출
    public static partial class CampaignBuilder
    {
        static void Chapter5(Ctx c)
        {
            Lighting(new Color(0.62f, 0.66f, 0.8f), 0.5f, new Vector3(14f, -20f, 0f),
                new Color(0.22f, 0.25f, 0.32f), new Color(0.16f, 0.18f, 0.22f), new Color(0.07f, 0.08f, 0.09f), new Color(0.24f, 0.27f, 0.32f), 0.021f);
            Mats m = c.m;
            Block(c.level, "Ground", -56f, -20f, 56f, 150f, -1f, 0f, m.concrete);
            Deco(c.level, "Water", -300f, 150f, 300f, 500f, -3f, -2.9f, m.water);

            C5_Road(c);
            C5_ContainerYard(c);
            C5_Pier(c);

            c.flow = new[]
            {
                new Vector3(0f, 0f, -6f), new Vector3(0f, 0f, 12f), new Vector3(0f, 0f, 36f), new Vector3(0f, 0f, 50f),
                new Vector3(0f, 0f, 57.5f), new Vector3(-24f, 0f, 57.5f), new Vector3(-24f, 0f, 66f), new Vector3(-24f, 0f, 75.5f),
                new Vector3(0f, 0f, 75.5f), new Vector3(0f, 0f, 85f), new Vector3(0f, 0f, 93.5f), new Vector3(0f, 0f, 104f),
                new Vector3(-18f, 0f, 118f), new Vector3(-33f, 0f, 118f), new Vector3(0f, 0f, 132f), new Vector3(37f, 0f, 146f),
            };
        }

        static void C5_Road(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("HarborRoad").transform;
            s.SetParent(c.level, false);

            StartRoom(c, -5f, -10f, 5f, -2f, -1f, 1f, "부두까지 가서 구조를 요청하자. 마지막이다!", 0f,
                "감염자들이 몰려옵니다. 부두 사무소로 가서 구조를 요청하세요!");
            Block(s, "SR_FillW", -18f, -16f, -5.3f, -1.7f, 0f, 8f, m.beige);
            Block(s, "SR_FillE", 5.3f, -16f, 18f, -1.7f, 0f, 8f, m.beige);
            Block(s, "SR_FillS", -18f, -16f, 18f, -10.3f, 0f, 8f, m.beige);
            Block(s, "SR_Upper", -18f, -16f, 18f, -1.7f, 3.45f, 8f, m.beige);
            Transform props = new GameObject("SR_Props").transform;
            props.SetParent(c.level, false);
            WeaponTable(props, m, new Vector3(-4.2f, 0f, -6.5f), c.db.smg, c.db.fireAxe, c.db.pumpShotgun, c.db.machete, c.db.baseballBat);
            ItemTable(props, m, new Vector3(4.2f, 0f, -7f), ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills);
            AmmoPile(props, m, new Vector3(3.6f, 0f, -3.3f));
            SaferoomGear(props, m, c.db, "Armor_Heavy", "Belt_Sidearm", "Backpack_General");

            Building(s, m, "WarehouseW", -56f, -16f, -18f, 40f, 11f, m.containerBlue, -18f);
            Building(s, m, "WarehouseE", 18f, -16f, 56f, 40f, 9f, m.rust, 18f);
            Sidewalk(s, m, -18f, -1.7f, -15f, 40f);
            Sidewalk(s, m, 15f, -1.7f, 18f, 40f);
            LaneStripes(s, m.stripe, 0f, 2f, 38f);
            Truck(s, m, new Vector3(-9f, 0f, 12f), 8f, m.containerRed);
            Truck(s, m, new Vector3(9.5f, 0f, 27f), -172f, m.containerGreen);
            Box(s, "Forklift", new Vector3(-12f, 0.9f, 30f), new Vector3(1.4f, 1.8f, 2.4f), m.stripe, 60f);
            Crates(s, m, new Vector3(12f, 0.15f, 6f));
            Box(s, "Barrels", new Vector3(-13.5f, 0.6f, 20f), new Vector3(1.6f, 1.2f, 1.6f), m.barrel);
            Lamp(s, m, new Vector3(-16.5f, 0.15f, 8f), true);
            Lamp(s, m, new Vector3(16.5f, 0.15f, 20f), true, true);
            Lamp(s, m, new Vector3(-16.5f, 0.15f, 34f), false);
            FireBarrel(s, m, new Vector3(4f, 0f, 36f));
        }

        // 사각형을 컨테이너로 채운다 (z 방향 12m / 남는 곳 6m, 대부분 2단)
        static void ContainerBlock(Transform parent, Mats m, float x0, float z0, float x1, float z1, float twoStackChance = 0.8f)
        {
            int cols = Mathf.Max(1, Mathf.RoundToInt((x1 - x0) / 2.5f));
            float colW = (x1 - x0) / cols;
            for (int i = 0; i < cols; i++)
            {
                float x = x0 + colW * (i + 0.5f);
                float z = z0;
                while (z1 - z >= 6f)
                {
                    bool longOne = z1 - z >= 12.1f;
                    float len = longOne ? 12f : 6f;
                    Container(parent, m, new Vector3(x, 0f, z + len * 0.5f), 0f, longOne, _rng.NextDouble() < twoStackChance ? 2 : 1);
                    z += len + 0.1f;
                }
                if (z1 - z > 1f) Box(parent, "ContainerFill", new Vector3(x, 1.3f, (z + z1) * 0.5f), new Vector3(2.5f, 2.6f, z1 - z), m.rust);
            }
        }

        static void C5_ContainerYard(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("ContainerYard").transform;
            s.SetParent(c.level, false);

            Building(s, m, "LongShedW", -56f, 40f, -45f, 150f, 10f, m.darkWall, -45f);
            Building(s, m, "LongShedE", 45f, 40f, 56f, 150f, 10f, m.rust, 45f);

            // 통로: 남북 x A[-26.5,-21.5] B[-2.5,2.5] C[21.5,26.5], 동서 z [55,60] [73,78] [91,96]
            float[] colX = { -45f, -26.5f, -21.5f, -2.5f, 2.5f, 21.5f, 26.5f, 45f };
            float[] rowZ = { 44f, 55f, 60f, 73f, 78f, 91f, 96f, 104f };
            for (int cx = 0; cx < colX.Length; cx += 2)
                for (int rz = 0; rz < rowZ.Length; rz += 2)
                    ContainerBlock(s, m, colX[cx], rowZ[rz], colX[cx + 1], rowZ[rz + 1]);

            // 막힌 통로 (미로)
            ContainerBlock(s, m, -2.5f, 62f, 2.5f, 72f, 1f);   // B 중간
            ContainerBlock(s, m, -26.5f, 80f, -21.5f, 90f, 1f); // A 북쪽
            ContainerBlock(s, m, 21.5f, 46f, 26.5f, 54f, 1f);   // C 남쪽
            ContainerBlock(s, m, 2.5f, 91.5f, 8f, 95.5f, 1f);   // 동쪽 동서통로 일부
            Deco(s, "LaneMarkB", -0.1f, 44f, 0.1f, 104f, 0.001f, 0.012f, m.hazard);

            // 갠트리 크레인 (장식)
            foreach (float x in new[] { -35f, 35f })
                foreach (float z in new[] { 78.5f, 83.5f })
                    Deco(s, "CraneLeg", x - 0.6f, z - 0.6f, x + 0.6f, z + 0.6f, 0f, 20f, m.hazard);
            Deco(s, "CraneBeam", -36f, 77.5f, 36f, 84.5f, 20f, 21.5f, m.hazard);
            Deco(s, "CraneCab", 6f, 79f, 10f, 83f, 17f, 20f, m.metal);

            foreach (Vector3 p in new[] { new Vector3(0f, 0f, 57.5f), new Vector3(-24f, 0f, 75.5f), new Vector3(24f, 0f, 93.5f), new Vector3(0f, 0f, 93.5f) })
            {
                Box(s, "YardPole", p + new Vector3(1.8f, 4f, 1.8f), new Vector3(0.25f, 8f, 0.25f), m.pole);
                PointLight(s, "YardLight", p + new Vector3(1.8f, 7.6f, 1.8f), new Color(1f, 0.85f, 0.6f), 16f, 2.6f, p.x > 0f, p.x > 0f);
            }
            ItemTable(s, m, new Vector3(-23f, 0f, 70f), new[] { ItemType.Pills, ItemType.Medkit, ItemType.Pills }, ThrowableType.Molotov, ThrowableType.PipeBomb);
            KeyFactory.PlaceKey(s, KeyCatalog.Green, new Vector3(-23f, 0.02f, 72.1f), 30f); // 부두 창고 열쇠 (보급 테이블 북쪽 끝 바닥)
            Hint(c.events, new Vector3(0f, 1.5f, 46f), new Vector3(5f, 3f, 4f), "컨테이너 사이를 지나 북쪽 부두로!");
        }

        static void C5_Pier(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Pier").transform;
            s.SetParent(c.level, false);

            Block(s, "PierCurb", -45f, 149.7f, 45f, 150f, 0f, 0.3f, m.hazard);
            InvisibleWall(s, "PierEdge", -45f, 150f, 45f, 150.3f, 0f, 3.5f);
            for (float x = -42f; x <= 42f; x += 7f)
                Box(s, "Bollard", new Vector3(x, 0.3f, 149f), new Vector3(0.4f, 0.6f, 0.4f), m.pole);

            // 부두 사무소 (무전기 + 피날레 준비물)
            Transform office = new GameObject("DockOffice").transform;
            office.SetParent(s, false);
            const float h = 3.6f;
            Block(office, "Floor", -40f, 112f, -26f, 124f, 0f, 0.02f, m.floor);
            Block(office, "WallW", -40.3f, 111.7f, -40f, 124.3f, 0f, h, m.beige);
            Block(office, "WallS", -40.3f, 111.7f, -25.7f, 112f, 0f, h, m.beige);
            Block(office, "WallN", -40.3f, 124f, -25.7f, 124.3f, 0f, h, m.beige);
            Block(office, "WallE_S", -26f, 112f, -25.7f, 116f, 0f, h, m.beige);
            Block(office, "WallE_N", -26f, 120f, -25.7f, 124f, 0f, h, m.beige);
            Block(office, "WallE_Top", -26f, 116f, -25.7f, 120f, 2.6f, h, m.beige);
            Block(office, "Roof", -40.3f, 111.7f, -25.7f, 124.3f, h, h + 0.25f, m.roof);
            Deco(office, "WindowN", -38f, 124.3f, -28f, 124.35f, 1.2f, 2.4f, m.windowLit);
            Box(office, "RadioDesk", new Vector3(-38.8f, 0.45f, 118f), new Vector3(1.4f, 0.9f, 3f), m.table);
            Box(office, "RadioSet", new Vector3(-39f, 1.15f, 118f), new Vector3(0.6f, 0.5f, 0.9f), m.metal);
            // 무기·의약품 테이블은 북·남 벽에 붙여 x 방향으로 (방 깊이 12m — z 방향이면 벽을 뚫고, 가운데 두면 문 → 무전기 길을 막는다)
            Transform officeWeapons = new GameObject("WeaponRoot").transform;
            officeWeapons.SetParent(office, false);
            officeWeapons.localPosition = new Vector3(-33f, 0f, 123.2f);
            officeWeapons.localRotation = Quaternion.Euler(0f, 90f, 0f);
            WeaponTable(officeWeapons, m, Vector3.zero, c.db.assaultRifle, c.db.machete, c.db.huntingRifle, c.db.fireAxe);
            Transform officeItems = new GameObject("ItemRoot").transform;
            officeItems.SetParent(office, false);
            officeItems.localPosition = new Vector3(-33f, 0f, 112.8f);
            officeItems.localRotation = Quaternion.Euler(0f, 90f, 0f);
            ItemTable(officeItems, m, Vector3.zero, new[] { ItemType.Medkit, ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills, ItemType.Pills }, ThrowableType.Bile, ThrowableType.Frag, ThrowableType.Smoke);
            AmmoPile(office, m, new Vector3(-28f, 0f, 122.5f));
            PointLight(office, "OfficeLight", new Vector3(-33f, h - 0.4f, 118f), new Color(1f, 0.86f, 0.62f), 11f, 2.6f);

            // 엄폐물
            Container(s, m, new Vector3(10f, 0f, 118f), 90f, true, 2);
            Container(s, m, new Vector3(-8f, 0f, 136f), 0f, false, 1);
            Container(s, m, new Vector3(20f, 0f, 138f), 90f, false, 1);
            Crates(s, m, new Vector3(-16f, 0f, 128f));
            Crates(s, m, new Vector3(2f, 0f, 142f));
            Crates(s, m, new Vector3(28f, 0f, 126f));
            Box(s, "Forklift", new Vector3(18f, 0.9f, 126f), new Vector3(1.4f, 1.8f, 2.4f), m.stripe, 110f);
            // 부두 창고: 초록 열쇠로 잠김 (열쇠 = 컨테이너 미로 통로 A 보급 테이블 옆) — 피날레 준비물 (소총·구급상자·투척물·탄약)
            KeyFactory.LockedRoom(s, c.dyn, "PierShed", 28.3f, 112.3f, 35.7f, 117.7f, KeyFactory.Side.North, 32f, 1.4f, KeyCatalog.Green, m.floor, m.containerGreen, m.metal);
            WeaponTable(s, m, new Vector3(28.9f, 0f, 114.6f), c.db.assaultRifle);
            ItemTable(s, m, new Vector3(35.1f, 0f, 115f), new[] { ItemType.Medkit, ItemType.Medkit, ItemType.Pills }, ThrowableType.Frag, ThrowableType.Molotov);
            AmmoPile(s, m, new Vector3(32f, 0f, 113.3f));
            for (int i = 0; i < 4; i++)
                Lamp(s, m, new Vector3(-30f + i * 20f, 0f, 146.5f), i != 1, i == 2);
            Box(s, "Lighthouse", new Vector3(-50f, 8f, 160f), new Vector3(3f, 16f, 3f), m.saferoomWall);
            PointLight(s, "LighthouseLamp", new Vector3(-50f, 16.8f, 160f), new Color(1f, 0.9f, 0.6f), 30f, 4f);

            // 구조 보트 (Dynamic: 베이크 제외, 피날레 구조 단계에 동쪽에서 들어와 접안)
            Transform boat = new GameObject("RescueBoat").transform;
            boat.SetParent(c.dyn, false);
            boat.localPosition = new Vector3(37f, 0f, 156f);
            GameObject[] parts =
            {
                Box(boat, "Hull", new Vector3(0f, -1.3f, 0f), new Vector3(16f, 2.8f, 6f), m.hull),
                Box(boat, "HullStripe", new Vector3(0f, -0.2f, 0f), new Vector3(16.1f, 0.3f, 6.1f), m.carRed),
                Box(boat, "Deck", new Vector3(0f, 0.2f, 0f), new Vector3(15.4f, 0.2f, 5.6f), m.pallet),
                Box(boat, "Cabin", new Vector3(-2.5f, 1.5f, 0f), new Vector3(6f, 2.4f, 4.4f), m.saferoomWall),
                Box(boat, "CabinWindows", new Vector3(-2.5f, 2f, 0f), new Vector3(6.05f, 0.7f, 4.45f), m.glass),
                Box(boat, "Mast", new Vector3(1.5f, 4f, 0f), new Vector3(0.25f, 5f, 0.25f), m.metal),
            };
            foreach (GameObject p in parts)
            {
                Object.DestroyImmediate(p.GetComponent<Collider>());
                p.isStatic = false;
            }
            PointLight(boat, "BoatLight", new Vector3(-2.5f, 3.4f, 0f), new Color(1f, 0.95f, 0.8f), 18f, 4f);
            PointLight(boat, "NavLight", new Vector3(7f, 1f, -2.8f), new Color(1f, 0.2f, 0.15f), 6f, 2f);

            var finale = new GameObject("Finale").AddComponent<FinaleController>();
            finale.transform.SetParent(c.events, false);
            finale.rescueVehicle = boat;
            finale.vehicleApproach = new Vector3(100f, 0f, 0f);
            finale.vehicleName = "구조 보트";

            var radio = new GameObject("FinaleRadio") { layer = Layers.Interactable };
            radio.transform.SetParent(office, false);
            radio.transform.localPosition = new Vector3(-38.8f, 1.2f, 118f);
            var radioCol = radio.AddComponent<BoxCollider>();
            radioCol.isTrigger = true;
            radioCol.size = new Vector3(1.4f, 1f, 1.4f);
            var finaleRadio = radio.AddComponent<FinaleRadio>();
            finaleRadio.prompt = "무전기로 구조 요청";
            finaleRadio.finale = finale;

            // 거치 무기 (피날레): 부두 서쪽 미니건 (한 바퀴) · 가운데 중기관총 · 동쪽 자동 유탄발사기 — 모두 컨테이너 야적장(남쪽)을 본다
            Mounted(c, MountedType.Minigun, new Vector3(-18f, 0f, 134f), 180f, 180f);
            Mounted(c, MountedType.HeavyMG, new Vector3(4f, 0f, 128f), 180f, 100f);
            Mounted(c, MountedType.Launcher, new Vector3(24f, 0f, 132f), 200f, 90f);

            var zone = ZoneGet<RescueZone>(c.events, "RescueZone", new Vector3(37f, 1.5f, 146.5f), new Vector3(14f, 3f, 7f));
            zone.finale = finale;
            Deco(s, "BoardingMark", 30f, 143f, 44f, 149.7f, 0.001f, 0.012f, m.hazard);
            Deco(s, "Gangway", 36f, 149.7f, 38f, 153f, 0.25f, 0.35f, m.metal);

            Reverb(c, "DockOffice", new Vector3(-33f, 1.8f, 118f), 4f, 7f, AudioReverbPreset.Room);
            Hint(c.events, new Vector3(0f, 1.5f, 110f), new Vector3(40f, 3f, 6f), "서쪽 부두 사무소의 무전기로 구조를 요청하라. 준비하고 눌러라!");
        }
    }
}
