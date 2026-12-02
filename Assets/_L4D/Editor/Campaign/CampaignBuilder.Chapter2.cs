using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 챕터 2 "지하철" (밤, 대부분 지하)
    //   시작 세이프룸 x[-5,5] z[-10,-2] → 광장 x[-20,20] z[-2,20] → 계단(0 → -6) z[20,32]
    //   → 매표소 x[-12,12] z[32,50] (개찰구) → 통로 → 승강장 홀 x[-10,10] z[56,92] (섬식 승강장 -6, 선로 -7, 탈선 열차)
    //   → 선로 터널 x[-6,6] z[92,146] (-7, 비상등, 북쪽 붕괴) → 정비 통로 x[6,28] z[134,138]
    //   → 발전기실 x[28,48] z[126,150] (크레센도: 발전기 가동 → 보안 셔터 45초) → 계단(-7 → 0) z[150,164]
    //   → 출구 광장 x[18,66] z[164,200] → 도착 세이프룸 x[37,47] z[196,204]
    // 지하 공간의 천장은 지상 건물 덩어리(y -1.5 ~ 10)의 바닥면이 겸한다.
    public static partial class CampaignBuilder
    {
        const float C2Floor = -6f, C2Track = -7f, C2Ceil = -1.5f;

        static void Chapter2(Ctx c)
        {
            Lighting(new Color(0.55f, 0.62f, 0.85f), 0.4f, new Vector3(40f, -120f, 0f),
                new Color(0.12f, 0.13f, 0.18f), new Color(0.09f, 0.09f, 0.11f), new Color(0.04f, 0.04f, 0.05f), new Color(0.08f, 0.09f, 0.12f), 0.03f);
            Mats m = c.m;

            C2_StartPlaza(c);
            C2_Concourse(c);
            C2_Platform(c);
            C2_Tunnel(c);
            C2_Generator(c);
            C2_ExitPlaza(c);

            c.flow = new[]
            {
                new Vector3(0f, 0f, -6f), new Vector3(0f, 0f, 8f), new Vector3(0f, 0f, 18f), new Vector3(0f, C2Floor, 34f),
                new Vector3(0f, C2Floor, 46f), new Vector3(0f, C2Floor, 53f), new Vector3(0f, C2Floor, 62f), new Vector3(0f, C2Floor, 86f),
                new Vector3(0f, C2Track, 96f), new Vector3(1f, C2Track, 118f), new Vector3(0f, C2Track, 132f), new Vector3(4f, C2Track, 136f),
                new Vector3(18f, C2Track, 136f), new Vector3(32f, C2Track, 136f), new Vector3(38f, C2Track, 146f), new Vector3(38f, C2Track, 151f),
                new Vector3(38f, 0f, 166f), new Vector3(42f, 0f, 180f), new Vector3(42f, 0f, 193f), new Vector3(42f, 0f, 200f),
            };
        }

        static void C2_StartPlaza(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("StartPlaza").transform;
            s.SetParent(c.level, false);

            Block(s, "Ground", -20f, -14f, 20f, 20f, C2Ceil, 0f, m.asphalt);
            StartRoom(c, -5f, -10f, 5f, -2f, -1f, 1f, "지하철 선로를 따라 도시를 빠져나가자");
            Block(s, "SR_FillW", -12f, -14f, -5.3f, -1.7f, 0f, 9f, m.beige);
            Block(s, "SR_FillE", 5.3f, -14f, 12f, -1.7f, 0f, 9f, m.beige);
            Block(s, "SR_FillS", -12f, -14f, 12f, -10.3f, 0f, 9f, m.beige);
            Block(s, "SR_Upper", -12f, -14f, 12f, -1.7f, 3.45f, 9f, m.beige);
            Transform props = new GameObject("SR_Props").transform;
            props.SetParent(c.level, false);
            WeaponTable(props, m, new Vector3(-4.2f, 0f, -6.5f), c.db.smg, c.db.baseballBat, c.db.pumpShotgun, c.db.fireAxe, c.db.machete);
            ItemTable(props, m, new Vector3(4.2f, 0f, -7f), ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills);
            AmmoPile(props, m, new Vector3(3.6f, 0f, -3.3f));
            SaferoomGear(props, m, c.db, "Armor_AmmoRig", "Belt_Ammo", "Backpack_Medical");

            // 광장을 둘러싼 건물 (지하 공간의 천장 겸용)
            Building(s, m, "W", -32f, -14f, -20f, 60f, 12f, m.brick, -20f, float.NaN, C2Ceil);
            Building(s, m, "E", 20f, -14f, 32f, 60f, 14f, m.concrete, 20f, float.NaN, C2Ceil);
            Building(s, m, "NW", -20f, 20f, -3.3f, 56f, 10f, m.darkWall, float.NaN, 20f, C2Ceil);
            Building(s, m, "NE", 3.3f, 20f, 20f, 56f, 11f, m.beige, float.NaN, 20f, C2Ceil);
            Block(s, "NMid", -3.3f, 32f, 3.3f, 56f, C2Ceil, 10f, m.darkWall);

            // 지하철 입구 계단 (0 → -6), 옆벽, 캐노피
            Ramp(s, "Stairs", new Vector3(0f, C2Floor, 32f), new Vector3(0f, 0f, 20f), 6.6f, m.tileDark);
            Block(s, "StairWallW", -3.6f, 20f, -3.3f, 32f, C2Floor - 0.5f, C2Ceil, m.tile);
            Block(s, "StairWallE", 3.3f, 20f, 3.6f, 32f, C2Floor - 0.5f, C2Ceil, m.tile);
            Deco(s, "Canopy", -3.8f, 19.4f, 3.8f, 24f, 3f, 3.25f, m.metal);
            Deco(s, "SubwaySign", -1.6f, 19.2f, 1.6f, 19.35f, 3.3f, 4.1f, m.trainStripe);
            Box(s, "SignPole", new Vector3(4.6f, 1.8f, 18.5f), new Vector3(0.18f, 3.6f, 0.18f), m.pole);
            Part(s, PrimitiveType.Cube, "SignBoard", new Vector3(4.6f, 3.8f, 18.5f), new Vector3(0.8f, 0.8f, 0.1f), m.trainStripe);

            Sidewalk(s, m, -20f, -1.7f, -16f, 20f);
            Sidewalk(s, m, 16f, -1.7f, 20f, 20f);
            LaneStripes(s, m.stripe, 0f, 0f, 14f);
            Car(s, m, new Vector3(-10f, 0f, 6f), 80f);
            Car(s, m, new Vector3(9.5f, 0f, 12f), 170f, true);
            Car(s, m, new Vector3(-12f, 0f, 15f), 20f);
            Box(s, "Kiosk", new Vector3(-13.5f, 1.2f, 1.5f), new Vector3(2.4f, 2.4f, 2.4f), m.trainStripe);
            KeyFactory.PlaceKey(s, KeyCatalog.Blue, new Vector3(-15.3f, 0.02f, 1.0f), 25f); // 매표소 사무실 열쇠
            Box(s, "BarrierP1", new Vector3(6f, 0.5f, 4f), new Vector3(3.6f, 1f, 0.6f), m.concrete, 25f);
            Crates(s, m, new Vector3(14f, 0.15f, 2f));
            Lamp(s, m, new Vector3(-17.5f, 0.15f, 8f), true);
            Lamp(s, m, new Vector3(17.5f, 0.15f, 4f), true, true);
            Lamp(s, m, new Vector3(17.5f, 0.15f, 17f), true);
            FireBarrel(s, m, new Vector3(-8f, 0f, 17f));

            Hint(c.events, new Vector3(0f, 1.5f, 15f), new Vector3(10f, 3f, 6f), "지하철역으로 내려가자");
        }

        static void C2_Concourse(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Concourse").transform;
            s.SetParent(c.level, false);
            const float f = C2Floor;

            Block(s, "Floor", -12f, 32f, 12f, 50f, f - 0.5f, f, m.tile);
            Block(s, "WallW", -12.3f, 31.7f, -12f, 50.3f, f - 0.5f, C2Ceil, m.tile);
            Block(s, "WallE", 12f, 31.7f, 12.3f, 50.3f, f - 0.5f, C2Ceil, m.tile);
            Block(s, "WallS_W", -12f, 31.7f, -3.3f, 32f, f - 0.5f, C2Ceil, m.tile);
            Block(s, "WallS_E", 3.3f, 31.7f, 12f, 32f, f - 0.5f, C2Ceil, m.tile);
            Block(s, "WallN_W", -12f, 50f, -3f, 50.3f, f - 0.5f, C2Ceil, m.tile);
            Block(s, "WallN_E", 3f, 50f, 12f, 50.3f, f - 0.5f, C2Ceil, m.tile);

            // 개찰구 줄 (1.2m 틈)
            for (int i = 0; i < 10; i++)
            {
                float x = -10.8f + i * 2.4f;
                Box(s, "Turnstile", new Vector3(x, f + 0.5f, 43f), new Vector3(1.2f, 1f, 0.5f), m.metal);
            }
            // 매표소 사무실: 파란 열쇠로 잠김 (열쇠 = 시작 광장 키오스크 뒤). 문 = 동쪽 벽 남쪽 끝 (열린 문짝이 기둥에 걸리지 않게)
            KeyFactory.LockedRoom(s, c.dyn, "BoothOffice", -11.5f, 34f, -7.5f, 38f, KeyFactory.Side.East, 35f, 1.4f, KeyCatalog.Blue, m.tile, m.trainStripe, m.metal, f);
            Deco(s, "BoothWindow", -7.17f, 36.3f, -7.12f, 37.6f, f + 1.1f, f + 2f, m.glass);
            if (c.db.vector != null) WeaponTable(s, m, new Vector3(-10.9f, f, 36.6f), c.db.vector);
            else WeaponTable(s, m, new Vector3(-10.9f, f, 36.6f), c.db.smg);
            ItemTable(s, m, new Vector3(-9f, f, 37f), new[] { ItemType.Medkit, ItemType.Pills }, ThrowableType.Smoke);
            foreach (float x in new[] { -6f, 6f })
            foreach (float z in new[] { 36.5f, 47f })
                Box(s, "Pillar", new Vector3(x, (f + C2Ceil) * 0.5f, z), new Vector3(0.8f, C2Ceil - f, 0.8f), m.tile);
            Box(s, "Vending1", new Vector3(11.4f, f + 0.95f, 35.5f), new Vector3(1f, 1.9f, 1f), m.carRed);
            Box(s, "Vending2", new Vector3(11.4f, f + 0.95f, 37f), new Vector3(1f, 1.9f, 1f), m.carBlue);
            Box(s, "Bench1", new Vector3(-11.3f, f + 0.25f, 46f), new Vector3(0.8f, 0.5f, 3f), m.metal);
            Box(s, "CeilingCollapse", new Vector3(8f, f + 0.8f, 47f), new Vector3(3f, 1.6f, 2.5f), m.rubble, 25f, 10f);

            float ly = C2Ceil - 0.2f;
            Fluorescent(s, m, new Vector3(-6f, ly, 40f));
            Fluorescent(s, m, new Vector3(6f, ly, 40f), true, true);
            Fluorescent(s, m, new Vector3(0f, ly, 36f));
            Fluorescent(s, m, new Vector3(0f, ly, 47f), false);
            Fluorescent(s, m, new Vector3(-6f, ly, 48f));

            // 통로 → 승강장
            Block(s, "CorridorFloor", -3f, 50f, 3f, 56f, f - 0.5f, f, m.tile);
            Block(s, "CorridorW", -3.3f, 50f, -3f, 56f, f - 0.5f, C2Ceil, m.tile);
            Block(s, "CorridorE", 3f, 50f, 3.3f, 56f, f - 0.5f, C2Ceil, m.tile);
            Fluorescent(s, m, new Vector3(0f, ly, 53f), true, true);

            Reverb(c, "Concourse", new Vector3(0f, -4f, 41f), 8f, 12f, AudioReverbPreset.Stoneroom);
        }

        static void C2_Platform(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Platform").transform;
            s.SetParent(c.level, false);
            const float f = C2Floor, t = C2Track;

            Block(s, "TrackBed", -10f, 56f, 10f, 92f, t - 0.6f, t, m.rubble);
            Block(s, "PlatformBlock", -3f, 56f, 3f, 88f, t - 0.5f, f, m.tile);
            Ramp(s, "PlatformRamp", new Vector3(0f, t, 92f), new Vector3(0f, f, 88f), 6f, m.tile);
            Deco(s, "EdgeW", -3f, 56f, -2.6f, 88f, f, f + 0.01f, m.hazard);
            Deco(s, "EdgeE", 2.6f, 56f, 3f, 88f, f, f + 0.01f, m.hazard);

            Block(s, "WallW", -10.3f, 56f, -10f, 92f, t - 0.6f, C2Ceil, m.tile);
            Block(s, "WallE", 10f, 56f, 10.3f, 92f, t - 0.6f, C2Ceil, m.tile);
            Block(s, "WallS_W", -10.3f, 55.7f, -3.3f, 56f, t - 0.6f, C2Ceil, m.tile);
            Block(s, "WallS_E", 3.3f, 55.7f, 10.3f, 56f, t - 0.6f, C2Ceil, m.tile);
            Block(s, "WallN_W", -10.3f, 92f, -6f, 92.3f, t - 0.6f, C2Ceil, m.tile);
            Block(s, "WallN_E", 6f, 92f, 10.3f, 92.3f, t - 0.6f, C2Ceil, m.tile);
            Block(s, "HallCover", -20f, 56f, 20f, 96f, C2Ceil, 10f, m.darkWall);

            foreach (float x in new[] { -7.2f, -5.8f, 5.8f, 7.2f })
                Deco(s, "Rail", x - 0.05f, 56f, x + 0.05f, 92f, t, t + 0.15f, m.rail);

            // 탈선 열차: 서쪽 선로를 막는다
            Box(s, "TrainCar", new Vector3(-6.5f, t + 1.8f, 72f), new Vector3(5.4f, 3.6f, 24f), m.train);
            Deco(s, "TrainStripe", -9.25f, 60f, -3.75f, 84f, t + 1.4f, t + 1.7f, m.trainStripe);
            Deco(s, "TrainWindows", -3.78f, 61f, -3.7f, 83f, t + 2.1f, t + 3f, m.glass);
            Box(s, "TrainCar2", new Vector3(-3.5f, t + 1.8f, 97f), new Vector3(3f, 3.4f, 12f), m.train, 12f);

            foreach (float z in new[] { 64f, 72f, 80f })
                Box(s, "Pillar", new Vector3(0f, (f + C2Ceil) * 0.5f, z), new Vector3(0.7f, C2Ceil - f, 0.7f), m.tile);
            Box(s, "Bench1", new Vector3(-1.8f, f + 0.25f, 68f), new Vector3(0.7f, 0.5f, 2.4f), m.metal);
            Box(s, "Bench2", new Vector3(1.8f, f + 0.25f, 76f), new Vector3(0.7f, 0.5f, 2.4f), m.metal);
            WeaponTable(s, m, new Vector3(2.2f, f, 70f), c.db.assaultRifle, c.db.machete, c.db.pumpShotgun, c.db.fireAxe);
            AmmoPile(s, m, new Vector3(-2.1f, f, 84f));

            float ly = C2Ceil - 0.2f;
            Fluorescent(s, m, new Vector3(0f, ly, 60f));
            Fluorescent(s, m, new Vector3(0f, ly, 68f), false);
            Fluorescent(s, m, new Vector3(0f, ly, 76f), true, true);
            Fluorescent(s, m, new Vector3(0f, ly, 86f));
            EmergencyLight(s, m, new Vector3(7f, -2.5f, 74f));

            Reverb(c, "Platform", new Vector3(0f, -4f, 74f), 12f, 18f, AudioReverbPreset.Stoneroom);
            Hint(c.events, new Vector3(0f, f + 1.5f, 60f), new Vector3(6f, 3f, 5f), "승강장 끝에서 선로로 내려가 터널을 따라가자");
        }

        static void C2_Tunnel(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("Tunnel").transform;
            s.SetParent(c.level, false);
            const float t = C2Track;

            Block(s, "Floor", -6f, 92f, 6f, 150f, t - 0.6f, t, m.rubble);
            Block(s, "WallW_S", -6.3f, 92f, -6f, 110f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallW_N", -6.3f, 116f, -6f, 150f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallE_S", 6f, 92f, 6.3f, 134f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallE_N", 6f, 138f, 6.3f, 150f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "Cover", -20f, 96f, 66f, 150f, C2Ceil, 10f, m.darkWall);
            foreach (float x in new[] { -0.72f, 0.72f })
                Deco(s, "Rail", x - 0.05f, 92f, x + 0.05f, 146f, t, t + 0.15f, m.rail);

            // 북쪽 붕괴
            Block(s, "Collapse", -6f, 146f, 6f, 150f, t, C2Ceil, m.rubble);
            Box(s, "CollapseRubble1", new Vector3(-3f, t + 0.8f, 144.5f), new Vector3(4f, 1.6f, 2.5f), m.rubble, 20f, 14f);
            Box(s, "CollapseRubble2", new Vector3(2.5f, t + 0.6f, 144f), new Vector3(3f, 1.2f, 2.5f), m.rubble, -35f, 10f);

            // 서쪽 정비 알코브 (진통제/탄약)
            Block(s, "AlcoveFloor", -10f, 110f, -6f, 116f, t - 0.6f, t, m.concrete);
            Block(s, "AlcoveW", -10.3f, 109.7f, -10f, 116.3f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "AlcoveS", -10.3f, 109.7f, -6f, 110f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "AlcoveN", -10.3f, 116f, -6f, 116.3f, t - 0.6f, C2Ceil, m.concrete);
            ItemTable(s, m, new Vector3(-9.3f, t, 113f), new[] { ItemType.Pills, ItemType.Medkit, ItemType.Pills, ItemType.Medkit }, ThrowableType.PipeBomb, ThrowableType.Smoke);
            AmmoPile(s, m, new Vector3(-7.2f, t, 111f));
            EmergencyLight(s, m, new Vector3(-8f, -2.5f, 113f));

            Box(s, "MaintCart", new Vector3(0.5f, t + 0.6f, 121.5f), new Vector3(3.6f, 1.2f, 3f), m.rust, 6f);
            Box(s, "Debris1", new Vector3(-4f, t + 0.5f, 104f), new Vector3(2f, 1f, 2.2f), m.rubble, 30f, 8f);
            Box(s, "Debris2", new Vector3(4.2f, t + 0.4f, 128f), new Vector3(2.2f, 0.8f, 1.8f), m.rubble, -20f, 6f);
            for (int i = 0; i < 4; i++)
                EmergencyLight(s, m, new Vector3(i % 2 == 0 ? 5.6f : -5.6f, -2.5f, 102f + i * 11f));

            // 동쪽 정비 통로 → 발전기실
            Block(s, "CorridorFloor", 6f, 134f, 28f, 138f, t - 0.6f, t, m.concrete);
            Block(s, "CorridorS", 6.3f, 133.7f, 28f, 134f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "CorridorN", 6.3f, 138f, 28f, 138.3f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "CorridorCeiling", 6f, 133.7f, 28f, 138.3f, -4f, -3.7f, m.concrete);
            Deco(s, "Pipe1", 6.3f, 134.05f, 28f, 134.3f, -4.6f, -4.3f, m.rust);
            Deco(s, "Pipe2", 6.3f, 137.7f, 28f, 137.95f, -4.9f, -4.6f, m.metal);
            Fluorescent(s, m, new Vector3(12f, -4.15f, 136f));
            Fluorescent(s, m, new Vector3(21f, -4.15f, 136f), true, true);

            Reverb(c, "Tunnel", new Vector3(0f, -4f, 120f), 20f, 28f, AudioReverbPreset.StoneCorridor);
            Reverb(c, "Corridor", new Vector3(17f, -5f, 136f), 5f, 9f, AudioReverbPreset.SewerPipe);
            Hint(c.events, new Vector3(0f, t + 1.5f, 138f), new Vector3(12f, 3f, 6f), "터널이 무너졌다. 동쪽 정비 통로로!");
        }

        static void C2_Generator(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("GeneratorRoom").transform;
            s.SetParent(c.level, false);
            const float t = C2Track;

            Block(s, "Floor", 28f, 126f, 48f, 150.3f, t - 0.6f, t, m.concrete);
            Block(s, "WallW_S", 27.7f, 125.7f, 28f, 134f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallW_N", 27.7f, 138f, 28f, 150.3f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallE", 48f, 125.7f, 48.3f, 150.3f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallS", 27.7f, 125.7f, 48.3f, 126f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallN_W", 27.7f, 150f, 35f, 150.3f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "WallN_E", 41f, 150f, 48.3f, 150.3f, t - 0.6f, C2Ceil, m.concrete);
            Block(s, "Lintel", 35f, 150f, 41f, 150.3f, -3f, C2Ceil, m.concrete);

            Box(s, "Generator", new Vector3(39f, t + 1.25f, 132f), new Vector3(6f, 2.5f, 4f), m.hazard);
            Box(s, "GeneratorEngine", new Vector3(39f, t + 2.9f, 132f), new Vector3(3f, 0.8f, 2.4f), m.metal);
            Deco(s, "Exhaust", 41.5f, 131.6f, 42.1f, 132.2f, t + 2.5f, C2Ceil, m.rust);
            Crates(s, m, new Vector3(30f, t, 128f));
            Crates(s, m, new Vector3(45f, t, 145f));
            Box(s, "Workbench", new Vector3(31f, t + 0.45f, 146f), new Vector3(2.6f, 0.9f, 1f), m.table);
            Box(s, "Barrels", new Vector3(46.5f, t + 0.6f, 129f), new Vector3(1.6f, 1.2f, 1.6f), m.barrel);

            CrescendoGate gate = Gate(c, "SecurityGate", new Vector3(38f, t + 2f, 150.15f), new Vector3(6f, 4f, 0.3f), m.shutter,
                new Vector3(0f, 3.6f, 0f), 45f, "보안 셔터가 열릴 때까지 버텨라! ({0}초)", "셔터가 열렸다! 계단으로 올라가라!");
            PanicButton(s, m, new Vector3(47.75f, t + 1.3f, 140f), -90f, "비상 발전기 가동", "발전기 소음에 호드가 몰려온다!", gate, 4);
            // 거치 무기: 발전기실 중기관총 (정비 통로 입구 = 서쪽을 보고, 한 바퀴)
            Mounted(c, MountedType.HeavyMG, new Vector3(38f, t, 141f), 270f, 180f);
            Deco(s, "HazardFloor", 35f, 148.5f, 41f, 150f, t, t + 0.01f, m.hazard);

            PointLight(s, "WorkLight1", new Vector3(32f, -2.2f, 131f), new Color(1f, 0.7f, 0.4f), 12f, 3f);
            PointLight(s, "WorkLight2", new Vector3(44f, -2.2f, 140f), new Color(1f, 0.7f, 0.4f), 12f, 3f, true, true);
            PointLight(s, "WorkLight3", new Vector3(36f, -2.2f, 147f), new Color(1f, 0.7f, 0.4f), 12f, 2.6f);

            // 지상으로 올라가는 계단 (-7 → 0)
            Ramp(s, "ExitStairs", new Vector3(38f, t, 150.3f), new Vector3(38f, 0f, 164.3f), 6f, m.tileDark);
            Block(s, "StairWallW", 34.7f, 150.3f, 35f, 164.5f, t - 0.6f, 1f, m.tile);
            Block(s, "StairWallE", 41f, 150.3f, 41.3f, 164.5f, t - 0.6f, 1f, m.tile);

            Reverb(c, "Generator", new Vector3(38f, -4f, 138f), 8f, 12f, AudioReverbPreset.Stoneroom);
            Hint(c.events, new Vector3(31f, t + 1.5f, 136f), new Vector3(5f, 3f, 5f), "비상 발전기를 가동하면 보안 셔터가 열린다. 준비하고 가동하라!");
        }

        static void C2_ExitPlaza(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("ExitPlaza").transform;
            s.SetParent(c.level, false);

            Block(s, "GroundW", 18f, 150f, 34.7f, 164.3f, C2Ceil, 0f, m.asphalt);
            Block(s, "GroundE", 41.3f, 150f, 66f, 164.3f, C2Ceil, 0f, m.asphalt);
            Block(s, "GroundN", 18f, 164.3f, 66f, 214f, C2Ceil, 0f, m.asphalt);
            Building(s, m, "W", 8f, 146f, 18f, 214f, 12f, m.brick, 18f);
            Building(s, m, "E", 66f, 146f, 76f, 214f, 13f, m.concrete, 66f);
            Building(s, m, "NW2", 18f, 200f, 30f, 214f, 11f, m.beige, float.NaN, 200f);
            Building(s, m, "NE2", 54f, 200f, 66f, 214f, 9f, m.brick, float.NaN, 200f);

            EndRoom(c, 37f, 196f, 47f, 204f, 41f, 43f);
            Block(s, "SR_FillW", 30f, 195.7f, 36.7f, 214f, 0f, 10f, m.beige);
            Block(s, "SR_FillE", 47.3f, 195.7f, 54f, 214f, 0f, 10f, m.beige);
            Block(s, "SR_FillN", 30f, 204.3f, 54f, 214f, 0f, 10f, m.beige);
            Block(s, "SR_Upper", 30f, 195.7f, 54f, 214f, 3.45f, 10f, m.beige);

            Sidewalk(s, m, 18f, 164.3f, 22f, 200f);
            Sidewalk(s, m, 62f, 164.3f, 66f, 200f);
            Box(s, "Bus", new Vector3(55f, 1.6f, 178f), new Vector3(2.8f, 3.2f, 11f), m.stripe, -15f);
            Car(s, m, new Vector3(27f, 0f, 172f), 100f);
            Car(s, m, new Vector3(47f, 0f, 186f), 200f);
            Car(s, m, new Vector3(30f, 0f, 190f), -10f);
            Box(s, "BarrierX1", new Vector3(36f, 0.5f, 180f), new Vector3(3.6f, 1f, 0.6f), m.concrete, 15f);
            Crates(s, m, new Vector3(58f, 0.15f, 192f));
            FireBarrel(s, m, new Vector3(24f, 0.15f, 184f));
            Lamp(s, m, new Vector3(21f, 0.15f, 168f), true);
            Lamp(s, m, new Vector3(63f, 0.15f, 176f), true, true);
            Lamp(s, m, new Vector3(21f, 0.15f, 194f), true);
            Lamp(s, m, new Vector3(63f, 0.15f, 196f), false);
        }
    }
}
