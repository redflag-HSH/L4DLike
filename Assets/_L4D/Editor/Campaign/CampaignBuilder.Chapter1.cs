using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 챕터 1 "무너진 거리" (밤)
    //   시작 세이프룸 x[-5,5] z[-10,-2] → 거리 A x[-9,9] z[-2,64] (경보차, 북단 트럭으로 봉쇄) → 동쪽 골목 z[54,58]
    //   → 안뜰 x[30,52] z[46,72] → 창고 x[34,60] z[72,112] (T2 무기, 셔터 크레센도) → 거리 B x[40,56] z[112,180] (탱크)
    //   → 도착 세이프룸 x[43,53] z[180,188]
    public static partial class CampaignBuilder
    {
        static void Chapter1(Ctx c)
        {
            NightLighting();
            Mats m = c.m;
            Block(c.level, "Ground", -35f, -25f, 85f, 205f, -1f, 0f, m.asphalt);

            StartRoom(c, -5f, -10f, 5f, -2f, -1f, 1f, "무기를 챙기고 문을 열어 출발하세요");
            Block(c.level, "SR1_FillW", -9f, -12f, -5.3f, -1.7f, 0f, 9f, m.beige);
            Block(c.level, "SR1_FillE", 5.3f, -12f, 9f, -1.7f, 0f, 9f, m.beige);
            Block(c.level, "SR1_FillS", -9f, -14f, 9f, -10.3f, 0f, 9f, m.beige);
            Block(c.level, "SR1_Upper", -9f, -12f, 9f, -1.7f, 3.45f, 9f, m.beige);
            Transform props = new GameObject("SR1_Props").transform;
            props.SetParent(c.level, false);
            WeaponTable(props, m, new Vector3(-4.2f, 0f, -6.5f), c.db.smg, c.db.fireAxe, c.db.pumpShotgun, c.db.baseballBat, c.db.machete);
            ItemTable(props, m, new Vector3(4.2f, 0f, -7f), ItemType.Medkit, ItemType.Medkit, ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills);
            AmmoPile(props, m, new Vector3(3.6f, 0f, -3.3f));
            SaferoomGear(props, m, c.db, "Armor_Light", "Belt_Sidearm", "Belt_Sidearm"); // 인벤토리 장비

            C1_StreetA(c);
            C1_AlleyAndCourtyard(c);
            C1_Warehouse(c);
            C1_StreetB(c);

            EndRoom(c, 43f, 180f, 53f, 188f, 47f, 49f);
            Block(c.level, "SR2_FillW", 40f, 179.7f, 42.7f, 192f, 0f, 10f, m.brick);
            Block(c.level, "SR2_FillE", 53.3f, 179.7f, 56f, 192f, 0f, 10f, m.brick);
            Block(c.level, "SR2_FillN", 40f, 188.3f, 56f, 192f, 0f, 10f, m.brick);
            Block(c.level, "SR2_Upper", 40f, 179.7f, 56f, 192f, 3.45f, 10f, m.brick);

            Reverb(c, "AlleyW", new Vector3(15f, 2f, 56f), 3f, 6f, AudioReverbPreset.Alley);
            Reverb(c, "AlleyE", new Vector3(25f, 2f, 56f), 3f, 6f, AudioReverbPreset.Alley);
            Reverb(c, "WarehouseS", new Vector3(47f, 4f, 83f), 10f, 14f, AudioReverbPreset.Stoneroom);
            Reverb(c, "WarehouseN", new Vector3(47f, 4f, 101f), 10f, 14f, AudioReverbPreset.Stoneroom);

            c.flow = new[]
            {
                new Vector3(0f, 0f, -6f), new Vector3(0f, 0f, 10f), new Vector3(0f, 0f, 30f), new Vector3(0f, 0f, 48f),
                new Vector3(6f, 0f, 56f), new Vector3(20f, 0f, 56f), new Vector3(34f, 0f, 58f), new Vector3(42f, 0f, 68f),
                new Vector3(42f, 0f, 80f), new Vector3(46f, 0f, 100f), new Vector3(47f, 0f, 110f), new Vector3(48f, 0f, 125f),
                new Vector3(48f, 0f, 150f), new Vector3(48f, 0f, 172f), new Vector3(48f, 0f, 184f),
            };
        }

        static void C1_StreetA(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("StreetA").transform;
            s.SetParent(c.level, false);

            Sidewalk(s, m, -9f, -1.7f, -6f, 66f);
            Sidewalk(s, m, 6f, -1.7f, 9f, 54f);
            Sidewalk(s, m, 6f, 58f, 9f, 66f);
            LaneStripes(s, m.stripe, 0f, 2f, 62f);

            Building(s, m, "W1", -24f, -12f, -9f, 14f, 11f, m.brick, -9f);
            Building(s, m, "W2", -24f, 14f, -9f, 32f, 8f, m.beige, -9f);
            Building(s, m, "W3", -24f, 32f, -9f, 50f, 14f, m.concrete, -9f);
            Building(s, m, "W4", -24f, 50f, -9f, 80f, 10f, m.brick, -9f);
            Building(s, m, "E1", 9f, -12f, 24f, 20f, 9f, m.concrete, 9f);
            Building(s, m, "E2", 9f, 20f, 24f, 40f, 12f, m.brick, 9f);
            Building(s, m, "E3", 9f, 40f, 30f, 54f, 10f, m.beige, 9f);
            // 북단: 무너진 건물 + 전복 트럭으로 막힘
            Building(s, m, "N1", -24f, 66f, 30f, 82f, 13f, m.darkWall, float.NaN, 66f);
            Box(s, "TruckTrailer", new Vector3(-1f, 1.6f, 63.5f), new Vector3(12f, 3.2f, 2.6f), m.rust, 8f, 0f);
            Box(s, "TruckCab", new Vector3(6.2f, 1.3f, 62.2f), new Vector3(2.6f, 2.6f, 2.8f), m.carRed, 20f, 0f);
            Box(s, "Rubble1", new Vector3(-6.5f, 0.8f, 61.5f), new Vector3(4f, 1.6f, 3f), m.rubble, 30f, 8f);
            Box(s, "Rubble2", new Vector3(-8.5f, 1.2f, 64f), new Vector3(3f, 2.4f, 3f), m.rubble, -20f, 12f);

            Car(s, m, new Vector3(4.6f, 0f, 9f), 2f);
            Car(s, m, new Vector3(-4.7f, 0f, 21f), 178f);
            Car(s, m, new Vector3(4.2f, 0f, 34f), 8f, true);
            Car(s, m, new Vector3(-4.4f, 0f, 45f), 170f);
            Car(s, m, new Vector3(1.2f, 0f, 52f), 38f);
            Box(s, "Barrier1", new Vector3(-3.8f, 0.5f, 27f), new Vector3(3.6f, 1f, 0.6f), m.concrete, 6f);
            Box(s, "Barrier2", new Vector3(3.6f, 0.5f, 27.4f), new Vector3(3.6f, 1f, 0.6f), m.concrete, -8f);
            Crates(s, m, new Vector3(-7.8f, 0.15f, 12f));
            Crates(s, m, new Vector3(7.2f, 0.15f, 44f));
            Box(s, "BusStop", new Vector3(-7.6f, 1.3f, 38f), new Vector3(1.2f, 2.3f, 3.5f), m.metal);
            KeyFactory.PlaceKey(s, KeyCatalog.Red, new Vector3(-8.55f, 0.15f, 36.7f), 70f); // 정류장 뒤 (안뜰 녹슨 창고 열쇠)

            for (float z = 4f; z < 62f; z += 16f)
            {
                Lamp(s, m, new Vector3(-8.2f, 0.15f, z), z < 40f, z > 20f && z < 30f);
                Lamp(s, m, new Vector3(8.2f, 0.15f, z + 8f), z > 10f);
            }
            FireBarrel(s, m, new Vector3(-7f, 0.15f, 17f));
            FireBarrel(s, m, new Vector3(7f, 0.15f, 50f));

            Hint(c.events, new Vector3(3f, 1.5f, 50f), new Vector3(12f, 3f, 8f), "길이 막혔다. 동쪽 골목으로!");
        }

        static void C1_AlleyAndCourtyard(Ctx c)
        {
            Mats m = c.m;
            Transform a = new GameObject("Alley").transform;
            a.SetParent(c.level, false);

            // 골목 z[54,58] x[9,30]: 남쪽 벽 = E3, 북쪽 벽 = AlleyN
            Building(a, m, "AlleyN", 9f, 58f, 30f, 66f, 12f, m.concrete, 9f);
            Box(a, "Dumpster", new Vector3(17f, 0.65f, 55.1f), new Vector3(2f, 1.3f, 1.2f), m.dumpster);
            Crates(a, m, new Vector3(24f, 0f, 56.9f));
            Lamp(a, m, new Vector3(13f, 0f, 57.6f), true, true);

            // 안뜰 x[30,52] z[46,72]
            Building(a, m, "CourtW_S", 22f, 30f, 30f, 54f, 10f, m.beige);
            Building(a, m, "CourtS", 30f, 36f, 60f, 46f, 9f, m.concrete, float.NaN, 46f);
            Building(a, m, "CourtE", 52f, 46f, 66f, 72f, 11f, m.brick, 52f);
            // 녹슨 창고: 빨간 열쇠로 잠김 (열쇠 = 거리 A 버스 정류장 뒤). 안 = GSR · 구급상자 · 진통제 · 화염병 (선택 보급 — 흐름 경로 밖)
            KeyFactory.LockedRoom(c.level, c.dyn, "KeyShed", 44.6f, 49.2f, 49.8f, 53.6f, true, 46.4f, 47.8f, KeyCatalog.Red, m.floor, m.rust, m.metal);
            Transform shed = new GameObject("KeyShedLoot").transform;
            shed.SetParent(a, false);
            WeaponTable(shed, m, new Vector3(45.3f, 0f, 51.4f), c.db.assaultRifle);
            ItemTable(shed, m, new Vector3(49.1f, 0f, 51.4f), new[] { ItemType.Medkit, ItemType.Pills }, ThrowableType.Molotov);
            Box(a, "Fence1", new Vector3(38f, 1f, 60f), new Vector3(6f, 2f, 0.12f), m.metal, 0f);
            Crates(a, m, new Vector3(33f, 0f, 49f));
            Car(a, m, new Vector3(44f, 0f, 64f), 95f);
            FireBarrel(a, m, new Vector3(36f, 0f, 66f));
            Lamp(a, m, new Vector3(50.8f, 0f, 58f), true);

            Hint(c.events, new Vector3(20f, 1.5f, 56f), new Vector3(8f, 3f, 4f), "안뜰을 지나 창고로 들어가자");
        }

        static void C1_Warehouse(Ctx c)
        {
            Mats m = c.m;
            Transform w = new GameObject("Warehouse").transform;
            w.SetParent(c.level, false);
            const float h = 8f, t = 0.4f;
            const float x0 = 34f, x1 = 60f, z0 = 72f, z1 = 112f;

            Block(w, "Floor", x0, z0, x1, z1, 0f, 0.02f, m.floor);
            Block(w, "Roof", x0 - t, z0 - t, x1 + t, z1 + t, h, h + 0.4f, m.roof);
            Block(w, "WallW", x0 - t, z0, x0, z1, 0f, h, m.concrete);
            Block(w, "WallE", x1, z0, x1 + t, z1, 0f, h, m.concrete);
            // 남쪽 입구 x[40,44]
            Block(w, "WallS_L", x0 - t, z0 - t, 40f, z0, 0f, h, m.concrete);
            Block(w, "WallS_R", 44f, z0 - t, x1 + t, z0, 0f, h, m.concrete);
            Block(w, "WallS_Top", 40f, z0 - t, 44f, z0, 3.5f, h, m.concrete);
            // 북쪽 셔터 x[44,50]
            Block(w, "WallN_L", x0 - t, z1, 44f, z1 + t, 0f, h, m.concrete);
            Block(w, "WallN_R", 50f, z1, x1 + t, z1 + t, 0f, h, m.concrete);
            Block(w, "WallN_Top", 44f, z1, 50f, z1 + t, 4f, h, m.concrete);
            Block(c.level, "CourtN_W", 30f, 72f, 34f, 76f, 0f, 9f, m.brick);

            float[] rows = { 38.5f, 53.5f };
            foreach (float x in rows)
            {
                Box(w, "Shelf", new Vector3(x, 1.6f, 86f), new Vector3(1.4f, 3.2f, 14f), m.shelf);
                Box(w, "Shelf", new Vector3(x, 1.6f, 103f), new Vector3(1.4f, 3.2f, 10f), m.shelf);
            }
            Box(w, "ShelfMid", new Vector3(46f, 1.6f, 92f), new Vector3(1.4f, 3.2f, 10f), m.shelf);
            Crates(w, m, new Vector3(42f, 0f, 82f));
            Crates(w, m, new Vector3(56f, 0f, 96f));
            Crates(w, m, new Vector3(49f, 0f, 104f));
            Box(w, "ForkliftBody", new Vector3(50.5f, 0.9f, 80f), new Vector3(1.4f, 1.8f, 2.4f), m.stripe, 25f);

            // 아이템: T2 무기, 탄약, 진통제, 구급상자
            WeaponTable(w, m, new Vector3(35.2f, 0f, 80f), c.db.assaultRifle, c.db.fireAxe, c.db.huntingRifle, c.db.machete);
            AmmoPile(w, m, new Vector3(35.6f, 0f, 84f));
            ItemTable(w, m, new Vector3(58.8f, 0f, 84f), new[] { ItemType.Pills, ItemType.Pills, ItemType.Medkit, ItemType.Medkit }, ThrowableType.Molotov, ThrowableType.PipeBomb);

            for (int i = 0; i < 4; i++)
                PointLight(w, "WarehouseLight", new Vector3(i % 2 == 0 ? 41f : 53f, h - 0.6f, 78f + i * 9f), new Color(0.75f, 0.85f, 1f), 20f, 4f, i == 3, i == 3);

            CrescendoGate gate = Gate(c, "CrescendoGate", new Vector3(47f, 2f, z1 + t * 0.5f), new Vector3(6f, 4f, 0.25f), m.shutter,
                new Vector3(0f, 3.4f, 0f), 40f);
            PanicButton(w, m, new Vector3(52f, 1.3f, z1 - 0.25f), 180f, "셔터 개방 버튼 누르기", "셔터가 열리는 소리에 호드가 몰려온다!", gate, 4);
            // 거치 무기: 창고 가운데 미니건 (한 바퀴 — 크레센도 호드가 사방에서)
            Mounted(c, MountedType.Minigun, new Vector3(46f, 0f, 100.5f), 0f, 180f);

            Hint(c.events, new Vector3(47f, 1.5f, 76f), new Vector3(8f, 3f, 5f), "창고 북쪽 셔터 옆 버튼으로 셔터를 열어라");
            Hint(c.events, new Vector3(49f, 1.5f, 108f), new Vector3(10f, 3f, 6f), "버튼을 누르면 호드가 몰려온다. 준비하고 눌러라!");
        }

        static void C1_StreetB(Ctx c)
        {
            Mats m = c.m;
            Transform s = new GameObject("StreetB").transform;
            s.SetParent(c.level, false);

            Sidewalk(s, m, 40f, 112.4f, 42.5f, 180f);
            Sidewalk(s, m, 53.5f, 112.4f, 56f, 180f);
            Building(s, m, "BW1", 26f, 112.4f, 40f, 140f, 12f, m.concrete, 40f);
            Building(s, m, "BW2", 26f, 140f, 40f, 192f, 9f, m.brick, 40f);
            Building(s, m, "BE1", 56f, 112.4f, 70f, 150f, 10f, m.beige, 56f);
            Building(s, m, "BE2", 56f, 150f, 70f, 192f, 14f, m.darkWall, 56f);

            Box(s, "Bus", new Vector3(44.5f, 1.6f, 142f), new Vector3(2.8f, 3.2f, 11f), m.stripe, 12f);
            Box(s, "BusWindows", new Vector3(44.5f, 2.3f, 142f), new Vector3(2.9f, 0.9f, 10f), m.glass, 12f).GetComponent<Collider>().enabled = false;
            Car(s, m, new Vector3(52f, 0f, 122f), 184f);
            Car(s, m, new Vector3(51f, 0f, 158f), 150f);
            Car(s, m, new Vector3(44f, 0f, 166f), 20f);
            Box(s, "BarrierB1", new Vector3(50f, 0.5f, 132f), new Vector3(3.6f, 1f, 0.6f), m.concrete, 10f);
            Crates(s, m, new Vector3(41.5f, 0.15f, 126f));
            Crates(s, m, new Vector3(54f, 0.15f, 170f));
            for (float z = 118f; z < 178f; z += 18f)
            {
                Lamp(s, m, new Vector3(41.3f, 0.15f, z), true, z > 150f);
                Lamp(s, m, new Vector3(54.7f, 0.15f, z + 9f), z < 150f);
            }
            FireBarrel(s, m, new Vector3(54f, 0.15f, 136f));

            Zone<TankEventZone>(c.events, "TankEvent", new Vector3(48f, 1.5f, 130f), new Vector3(16f, 3f, 8f));
        }
    }
}
