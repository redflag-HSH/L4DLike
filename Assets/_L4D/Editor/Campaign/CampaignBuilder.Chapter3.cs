using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 챕터 3 "고가도로" (해 질 녘)
    //   시작 세이프룸(톨게이트 사무소) x[-5,5] z[-10,-2] → 톨게이트 광장 x[-20,20] z[-2,30]
    //   → 고가도로 x[-12,12] z[30,150] (버려진 차량, 경보차 3대, 탱크 z[92,100]) → 북단 붕괴
    //   → 서쪽 비계 경사로 z[138,144] (0 → -8) → 공사장 x[-66,-28] z[120,178] (크레센도: 견인 크레인이 출구의 트럭 잔해를 끌어냄)
    //   → 북쪽 거리 x[-58,-38] z[178,226] (-8) → 도착 세이프룸 x[-53,-43] z[226,234]
    // 고가도로 가장자리는 가드레일 + 보이지 않는 벽. 아래 도시(-8)는 장식이며 공사장 울타리로 분리된다.
    public static partial class CampaignBuilder
    {
        const float C3Low = -8f;

        static void Chapter3(Ctx c)
        {
            Lighting(new Color(1f, 0.55f, 0.32f), 0.85f, new Vector3(9f, -62f, 0f),
                new Color(0.34f, 0.25f, 0.3f), new Color(0.24f, 0.17f, 0.17f), new Color(0.08f, 0.07f, 0.07f), new Color(0.32f, 0.23f, 0.24f), 0.011f);
            Mats m = c.m;
            Block(c.level, "LowerGround", -80f, -20f, 50f, 245f, C3Low - 1f, C3Low, m.asphalt);

            C3_TollPlaza(c);
            C3_Highway(c);
            C3_Scaffold(c);
            C3_Yard(c);
            C3_NorthStreet(c);
            C3_LowerCity(c);

            c.flow = new[]
            {
                new Vector3(0f, 0f, -6f), new Vector3(0f, 0f, 8f), new Vector3(0f, 0f, 26f), new Vector3(3f, 0f, 46f),
                new Vector3(-2f, 0f, 70f), new Vector3(2f, 0f, 96f), new Vector3(-2f, 0f, 120f), new Vector3(-8f, 0f, 141f),
                new Vector3(-20f, -4f, 141f), new Vector3(-31f, C3Low, 141f), new Vector3(-44f, C3Low, 146f), new Vector3(-44f, C3Low, 166f),
                new Vector3(-48f, C3Low, 176f), new Vector3(-48f, C3Low, 184f), new Vector3(-48f, C3Low, 205f), new Vector3(-48f, C3Low, 230f),
            };
        }

        // 가드레일 + 그 위 보이지 않는 벽
        static void Guardrail(Transform parent, Mats m, float x0, float z0, float x1, float z1, float y = 0f)
        {
            Block(parent, "Guardrail", x0, z0, x1, z1, y, y + 1.1f, m.guardrail);
            InvisibleWall(parent, "GuardrailBlock", x0, z0, x1, z1, y + 1.1f, y + 3.5f);
        }

        static void C3_TollPlaza(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("TollPlaza").transform;
            s.SetParent(c.level, false);

            Block(s, "Deck", -20f, -16f, 20f, 30f, -1f, 0f, m.asphalt);
            StartRoom(c, -5f, -10f, 5f, -2f, -1f, 1f, "고가도로를 건너 도시 북쪽으로 빠져나가자");
            Block(s, "Office_W", -12f, -16f, -5.3f, -1.7f, 0f, 6f, m.beige);
            Block(s, "Office_E", 5.3f, -16f, 12f, -1.7f, 0f, 6f, m.beige);
            Block(s, "Office_S", -12f, -16f, 12f, -10.3f, 0f, 6f, m.beige);
            Block(s, "Office_Up", -12f, -16f, 12f, -1.7f, 3.45f, 6f, m.beige);
            Transform props = new GameObject("SR_Props").transform;
            props.SetParent(c.level, false);
            WeaponTable(props, m, new Vector3(-4.2f, 0f, -6.5f), c.db.smg, c.db.machete, c.db.pumpShotgun, c.db.fireAxe, c.db.baseballBat);
            ItemTable(props, m, new Vector3(4.2f, 0f, -7f), ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills);
            AmmoPile(props, m, new Vector3(3.6f, 0f, -3.3f));
            SaferoomGear(props, m, c.db, "Armor_Plate", "Belt_Sidearm", "Backpack_Weapon");

            Guardrail(s, m, -20.3f, -16f, -20f, 30f);
            Guardrail(s, m, 20f, -16f, 20.3f, 30f);
            Guardrail(s, m, -20.3f, 30f, -12f, 30.3f);
            Guardrail(s, m, 12f, 30f, 20.3f, 30.3f);
            Block(s, "BackW", -20f, -16.3f, -12f, -16f, 0f, 3.5f, m.concrete);
            Block(s, "BackE", 12f, -16.3f, 20f, -16f, 0f, 3.5f, m.concrete);

            // 톨게이트 부스 + 캐노피
            foreach (float x in new[] { -16f, -9.6f, -3.2f, 3.2f, 9.6f, 16f })
            {
                Box(s, "TollBooth", new Vector3(x, 1.3f, 12f), new Vector3(1.6f, 2.6f, 3f), m.beige);
                Part(s, PrimitiveType.Cube, "BarrierArm", new Vector3(x + 1.8f, 1f, 13.4f), new Vector3(2.4f, 0.1f, 0.1f), m.hazard);
            }
            Deco(s, "Canopy", -20f, 9f, 20f, 15f, 5f, 5.4f, m.concrete);
            foreach (float x in new[] { -19.5f, 19.5f })
                Box(s, "CanopyPillar", new Vector3(x, 2.5f, 12f), new Vector3(0.5f, 5f, 0.5f), m.concrete);
            for (int i = 0; i < 3; i++)
                PointLight(s, "CanopyLight", new Vector3(-12f + i * 12f, 4.6f, 12f), new Color(1f, 0.85f, 0.6f), 12f, 2.2f, i == 2, i == 2);
            Car(s, m, new Vector3(-12.8f, 0f, 20f), 10f);
            Car(s, m, new Vector3(6.4f, 0f, 6f), 184f);
            Box(s, "BarrierT1", new Vector3(-6f, 0.5f, 24f), new Vector3(3.6f, 1f, 0.6f), m.concrete, -12f);
        }

        static void C3_Highway(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Highway").transform;
            s.SetParent(c.level, false);

            Block(s, "Deck", -12f, 30f, 12f, 150f, -1f, 0f, m.asphalt);
            for (float z = 40f; z <= 150f; z += 20f)
                foreach (float x in new[] { -7f, 7f })
                    Box(s, "Pillar", new Vector3(x, (C3Low - 1f) * 0.5f, z), new Vector3(1.4f, -1f - C3Low, 1.4f), m.concrete);

            Guardrail(s, m, -12.3f, 30f, -12f, 138f);
            Guardrail(s, m, -12.3f, 144f, -12f, 150f);
            Guardrail(s, m, 12f, 30f, 12.3f, 150f);
            InvisibleWall(s, "CollapseEdge", -12f, 150f, 12f, 150.3f, 0f, 3.5f);
            foreach (var seg in new[] { new Vector2(30f, 58f), new Vector2(64f, 98f), new Vector2(104f, 128f), new Vector2(134f, 150f) })
                Block(s, "Median", -0.4f, seg.x, 0.4f, seg.y, 0f, 0.9f, m.concrete);
            LaneStripes(s, m.laneWhite, -6f, 32f, 148f);
            LaneStripes(s, m.laneWhite, 6f, 32f, 148f);
            Deco(s, "ShoulderW", -11f, 30f, -10.85f, 150f, 0.001f, 0.012f, m.laneWhite);
            Deco(s, "ShoulderE", 10.85f, 30f, 11f, 150f, 0.001f, 0.012f, m.laneWhite);

            // 붕괴된 끝: 매달린 상판 조각 (장식)
            Deco(s, "BrokenSlab", -12f, 150f, 12f, 150.8f, -1f, 0f, m.asphalt);
            Object.DestroyImmediate(Box(s, "HangingSlab", new Vector3(-2f, -3.2f, 152.6f), new Vector3(18f, 0.8f, 6f), m.asphalt, 0f, 38f).GetComponent<Collider>());

            // 버려진 차량 (x, z, yaw)
            float[,] cars =
            {
                { -8f, 38f, 5f }, { 6f, 42f, -8f }, { -3f, 50f, 170f }, { 9f, 54f, 12f }, { 3f, 66f, 95f }, { -9f, 72f, -15f },
                { 7f, 78f, 188f }, { 9.5f, 90f, 20f }, { -7f, 96f, 178f }, { -2.5f, 106f, 10f }, { -9f, 112f, 88f },
                { -6f, 122f, 12f }, { 9f, 126f, -170f }, { 6f, 137f, 15f }, { -7.5f, 146f, 178f }, { 3f, 146f, 30f },
            };
            for (int i = 0; i < cars.GetLength(0); i++) Car(s, m, new Vector3(cars[i, 0], 0f, cars[i, 1]), cars[i, 2] + Rand(-6f, 6f));
            Car(s, m, new Vector3(-6f, 0f, 58f), 3f, true);
            Car(s, m, new Vector3(8f, 0f, 101f), 176f, true);
            Car(s, m, new Vector3(-3f, 0f, 131f), 4f, true);
            Truck(s, m, new Vector3(-4f, 0f, 84f), 38f, m.rust);
            Box(s, "Bus", new Vector3(4f, 1.6f, 115f), new Vector3(2.8f, 3.2f, 11f), m.stripe, 8f);
            Box(s, "Ambulance", new Vector3(-9.2f, 1.2f, 86f), new Vector3(2.2f, 2.4f, 5f), m.saferoomWall, -6f);
            KeyFactory.PlaceKey(s, KeyCatalog.Yellow, new Vector3(-11.1f, 0.02f, 85.2f), 60f); // 공사장 현장 사무소 열쇠 (구급차와 가드레일 사이)
            Deco(s, "AmbulanceStripe", -10.35f, 84f, -10.25f, 88f, 1f, 1.4f, m.carRed);

            // 경찰차 옆 무기 / 구급차 옆 아이템
            Car(s, m, new Vector3(9.8f, 0f, 69f), 0f);
            WeaponTable(s, m, new Vector3(10.4f, 0f, 63f), c.db.assaultRifle, c.db.fireAxe, c.db.huntingRifle, c.db.baseballBat);
            AmmoPile(s, m, new Vector3(10.2f, 0f, 58.5f));
            ItemTable(s, m, new Vector3(-10.8f, 0f, 91f), new[] { ItemType.Pills, ItemType.Medkit, ItemType.Pills, ItemType.Medkit }, ThrowableType.Molotov);

            for (float z = 36f; z < 150f; z += 24f)
            {
                Lamp(s, m, new Vector3(-11.6f, 0f, z), z > 100f && z < 110f, false);
                Lamp(s, m, new Vector3(11.6f, 0f, z + 12f), z > 50f && z < 70f, z > 50f && z < 70f);
            }

            Zone<TankEventZone>(c.events, "TankEvent", new Vector3(0f, 1.5f, 96f), new Vector3(24f, 3f, 8f));
            Hint(c.events, new Vector3(0f, 1.5f, 40f), new Vector3(24f, 3f, 6f), "경보 차량(붉은 차)은 쏘지 마라!");
            Hint(c.events, new Vector3(0f, 1.5f, 134f), new Vector3(24f, 3f, 8f), "고가도로가 무너졌다! 서쪽 비계로 내려가자");
        }

        static void C3_Scaffold(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Scaffold").transform;
            s.SetParent(c.level, false);

            var low = new Vector3(-28f, C3Low, 141f);
            var high = new Vector3(-12f, 0f, 141f);
            Ramp(s, "ScaffoldRamp", low, high, 6f, m.pallet);
            // 난간 (보이는 얇은 판) + 보이지 않는 높은 벽
            foreach (float dz in new[] { -3.1f, 3.1f })
            {
                Vector3 o = new Vector3(0f, 0.6f, dz);
                Ramp(s, "Rail", low + o, high + o, 0.12f, m.metal, 1.2f);
                Ramp(s, "RailBlock", low + o + Vector3.up * 1f, high + o + Vector3.up * 1f, 0.3f, null, 3f).GetComponent<Renderer>().enabled = false;
            }
            for (float x = -26f; x <= -13f; x += 4.3f)
                foreach (float z in new[] { 137.7f, 144.3f })
                {
                    float top = Mathf.Lerp(0f, C3Low, (x + 12f) / -16f) + 1.2f;
                    Box(s, "ScaffoldPole", new Vector3(x, (C3Low + top) * 0.5f, z), new Vector3(0.12f, top - C3Low, 0.12f), m.rust);
                }
            PointLight(s, "ScaffoldLight", new Vector3(-20f, 0.5f, 141f), new Color(1f, 0.8f, 0.5f), 10f, 2f, true, false);
        }

        static void C3_Yard(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("ConstructionYard").transform;
            s.SetParent(c.level, false);
            const float y = C3Low, fh = 2.8f;

            Block(s, "FenceW", -66.3f, 120f, -66f, 178f, y, y + fh, m.metal);
            Block(s, "FenceS", -66.3f, 119.7f, -28f, 120f, y, y + fh, m.metal);
            Block(s, "FenceE_S", -28.3f, 119.7f, -28f, 136f, y, y + fh, m.metal);
            Block(s, "FenceE_N", -28.3f, 146f, -28f, 178f, y, y + fh, m.metal);
            Block(s, "FenceN_W", -66.3f, 178f, -52f, 178.3f, y, y + fh, m.metal);
            Block(s, "FenceN_E", -44f, 178f, -28f, 178.3f, y, y + fh, m.metal);
            Deco(s, "YardDirt", -66f, 120f, -28f, 178f, y + 0.005f, y + 0.02f, m.sand);

            Container(s, m, new Vector3(-61f, y, 128f), 0f, true, 2);
            ItemTable(s, m, new Vector3(-57.6f, y, 130f), new[] { ItemType.Medkit, ItemType.Pills, ItemType.Medkit, ItemType.Pills }, ThrowableType.Bile, ThrowableType.Frag);
            AmmoPile(s, m, new Vector3(-57.8f, y, 125.5f));
            Box(s, "ExcavatorBody", new Vector3(-40f, y + 1.5f, 128f), new Vector3(3.2f, 2.2f, 4.2f), m.hazard, 30f);
            Box(s, "ExcavatorArm", new Vector3(-37.6f, y + 3.2f, 131f), new Vector3(0.6f, 0.6f, 5f), m.hazard, 30f, -30f);
            Box(s, "PipeStack", new Vector3(-48f, y + 0.6f, 150f), new Vector3(6f, 1.2f, 2f), m.rust, 10f);
            Box(s, "SandPile", new Vector3(-36f, y + 0.7f, 158f), new Vector3(4f, 1.4f, 4f), m.sand, 20f, 10f);
            Truck(s, m, new Vector3(-58f, y, 160f), 90f, m.concrete);
            Box(s, "Toilet1", new Vector3(-64.8f, y + 1.2f, 146f), new Vector3(1.2f, 2.4f, 1.2f), m.containerBlue);
            Box(s, "Toilet2", new Vector3(-64.8f, y + 1.2f, 148f), new Vector3(1.2f, 2.4f, 1.2f), m.containerBlue);
            // 현장 사무소: 노란 열쇠로 잠김 (열쇠 = 고가도로 구급차 옆) — 헌팅 라이플·구급상자 둘·수류탄
            KeyFactory.LockedRoom(s, c.dyn, "SiteOffice", -65.5f, 169f, -60.5f, 174f, KeyFactory.Side.East, 171f, 1.4f, KeyCatalog.Yellow, m.floor, m.beige, m.metal, y);
            WeaponTable(s, m, new Vector3(-64.9f, y, 171.5f), c.db.huntingRifle);
            ItemTable(s, m, new Vector3(-62.6f, y, 173f), new[] { ItemType.Medkit, ItemType.Medkit }, ThrowableType.Frag);
            Crates(s, m, new Vector3(-52f, y, 132f));
            Crates(s, m, new Vector3(-33f, y, 124f));
            for (int i = 0; i < 3; i++)
            {
                Vector3 p = i == 0 ? new Vector3(-60f, y, 140f) : i == 1 ? new Vector3(-33f, y, 152f) : new Vector3(-50f, y, 170f);
                Box(s, "WorkLightPole", p + Vector3.up * 3f, new Vector3(0.2f, 6f, 0.2f), m.pole);
                PointLight(s, "WorkLight", p + Vector3.up * 5.8f, new Color(1f, 0.95f, 0.8f), 16f, 3.2f, i == 2, false);
            }

            // 크레센도: 견인 트럭이 출구 게이트를 막은 덤프트럭 잔해를 남동쪽으로 끌어낸다
            Truck(s, m, new Vector3(-33f, y, 163f), -35f, m.hazard);
            Box(s, "CraneArm", new Vector3(-35.5f, y + 3.4f, 166.5f), new Vector3(0.4f, 0.4f, 6f), m.hazard, -35f, -25f);
            CrescendoGate gate = Gate(c, "WreckTruck", new Vector3(-48f, y + 1.6f, 178.15f), new Vector3(8f, 3.2f, 3.6f), m.rust,
                new Vector3(7f, 0f, -6f), 40f, "크레인이 잔해를 끌어낼 때까지 버텨라! ({0}초)", "길이 열렸다! 북쪽으로!");
            Box(s, "ControlPost", new Vector3(-37f, y + 0.6f, 171f), new Vector3(0.3f, 1.2f, 0.3f), m.pole);
            PanicButton(s, m, new Vector3(-37f, y + 1.4f, 171f), -120f, "견인 크레인 가동", "크레인 소음에 호드가 몰려온다!", gate, 4);
            // 거치 무기: 공사장 가운데 중기관총 (한 바퀴) + 북서쪽 자동 유탄발사기 (공사장 남쪽을 내려다봄)
            Mounted(c, MountedType.HeavyMG, new Vector3(-44f, y, 162f), 180f, 180f);
            Mounted(c, MountedType.Launcher, new Vector3(-54f, y, 172f), 160f, 90f);

            Hint(c.events, new Vector3(-33f, y + 1.5f, 141f), new Vector3(8f, 3f, 8f), "공사장 출구가 트럭 잔해로 막혔다. 견인 크레인을 가동하라");
        }

        static void C3_NorthStreet(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("NorthStreet").transform;
            s.SetParent(c.level, false);
            const float y = C3Low;

            Building(s, m, "W", -72f, 178f, -58f, 240f, y + 14f, m.brick, -58f, float.NaN, y);
            Building(s, m, "E", -38f, 178f, -24f, 240f, y + 12f, m.concrete, -38f, float.NaN, y);
            Sidewalk(s, m, -58f, 178.3f, -55f, 226f, y);
            Sidewalk(s, m, -41f, 178.3f, -38f, 226f, y);
            LaneStripes(s, m.stripe, -48f, 182f, 222f, y);

            EndRoom(c, -53f, 226f, -43f, 234f, -49f, -47f, y);
            Block(s, "SR_FillW", -58f, 225.7f, -53.3f, 240f, y, y + 10f, m.beige);
            Block(s, "SR_FillE", -42.7f, 225.7f, -38f, 240f, y, y + 10f, m.beige);
            Block(s, "SR_FillN", -58f, 234.3f, -38f, 240f, y, y + 10f, m.beige);
            Block(s, "SR_Upper", -58f, 225.7f, -38f, 240f, y + 3.45f, y + 10f, m.beige);

            Car(s, m, new Vector3(-44f, y, 190f), 170f);
            Car(s, m, new Vector3(-52.5f, y, 204f), 12f);
            Car(s, m, new Vector3(-44.5f, y, 214f), -160f);
            Box(s, "BusStop", new Vector3(-56.4f, y + 1.3f, 198f), new Vector3(1.2f, 2.3f, 3.5f), m.metal);
            Crates(s, m, new Vector3(-40.5f, y + 0.15f, 200f));
            FireBarrel(s, m, new Vector3(-55.5f, y + 0.15f, 218f));
            Lamp(s, m, new Vector3(-56.6f, y + 0.15f, 186f), true);
            Lamp(s, m, new Vector3(-39.4f, y + 0.15f, 206f), true, true);
            Lamp(s, m, new Vector3(-56.6f, y + 0.15f, 222f), true);
        }

        // 고가도로 아래 도시 (장식, 도달 불가)
        static void C3_LowerCity(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("LowerCity").transform;
            s.SetParent(c.level, false);
            const float y = C3Low;

            Building(s, m, "LE1", 16f, 30f, 32f, 60f, 10f, m.concrete, 16f, float.NaN, y);
            Building(s, m, "LE2", 18f, 66f, 34f, 100f, 16f, m.brick, 18f, float.NaN, y);
            Building(s, m, "LE3", 16f, 106f, 30f, 140f, 6f, m.beige, 16f, float.NaN, y);
            Building(s, m, "LE4", 20f, 146f, 40f, 190f, 12f, m.darkWall, 20f, float.NaN, y);
            Building(s, m, "LW1", -36f, 30f, -16f, 70f, 14f, m.beige, -16f, float.NaN, y);
            Building(s, m, "LW2", -40f, 76f, -18f, 114f, 8f, m.brick, -18f, float.NaN, y);
            Building(s, m, "LS1", -40f, -20f, -24f, 24f, 4f, m.concrete, float.NaN, float.NaN, y);
            Building(s, m, "LS2", 24f, -20f, 40f, 24f, 6f, m.brick, float.NaN, float.NaN, y);
            // 붕괴 너머로 이어지는 고가도로 (장식)
            Block(s, "FarDeck", -12f, 168f, 12f, 240f, -1f, 0f, m.asphalt);
            for (float z = 176f; z < 240f; z += 20f)
                foreach (float x in new[] { -7f, 7f })
                    Box(s, "FarPillar", new Vector3(x, (C3Low - 1f) * 0.5f, z), new Vector3(1.4f, -1f - C3Low, 1.4f), m.concrete);
            for (int i = 0; i < 6; i++) Car(s, m, new Vector3(Rand(-9f, 9f), y, Rand(40f, 140f)), Rand(0f, 360f));
        }
    }
}
