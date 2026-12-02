using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 챕터 6 "폭주 열차" (늦은 오후, 피날레) — 달리는 화물 열차 위에서 맨 뒤 차장차부터 기관차 쪽 승무원차까지 전진한다.
    // 열차는 제자리에 있고(레벨·NavMesh 고정) 배경이 뒤로 흐른다 (TrainWorld). 열차에서 떨어지면 피해를 입고 되돌아온다 (TrainHazard).
    //   +z = 열차 진행 방향, 갑판 높이 1.2, 반폭 2.5, 화차 길이 18 + 연결부 1.6 (발판 폭 2.4 — 그 옆은 뚫려 있다)
    //   0 차장차 = 시작 세이프룸 z[0,18] → 1 무개화차(상자) → 2 유개화차(안을 지나감, 옆문 열림) → 3 컨테이너 화차(오른쪽 통로)
    //   → 4 탱크 화차(위 캣워크) → 5 차량 운반 화차(경보차) → 6 객차(안이 감염자로 가득)
    //   → 7 장갑 화물차(크레센도: 유압문 40초 → 무기고) → 8 무개화차(탱크) → 지붕으로 오르는 경사로
    //   → 9 봉인된 유개화차의 지붕(난간 없음) → 10 승무원차 = 도착 세이프룸 z[196,214] → 기관차(장식)
    // 터널: 열차 맨 앞이 터널에 들어갈 때마다 어두워지고 호드가 몰려온다.
    public static partial class CampaignBuilder
    {
        const float T6D = 1.2f, T6W = 2.5f, T6Car = 18f, T6Gap = 1.6f, T6Roof = 3f;
        const float T6Speed = 22f, T6Period = 540f, T6Min = -170f, T6Tunnel = 420f;

        static Material _t6Wood, _t6Steel, _t6Tie, _t6Ground, _t6Ballast, _t6Rock, _t6Trunk, _t6LeafA, _t6LeafB, _t6Tank, _t6Olive, _t6Red;

        static float T6Z(int car) => car * (T6Car + T6Gap);

        static void Chapter6(Ctx c)
        {
            Lighting(new Color(1f, 0.8f, 0.6f), 1.15f, new Vector3(24f, -118f, 0f),
                new Color(0.42f, 0.46f, 0.55f), new Color(0.3f, 0.29f, 0.28f), new Color(0.12f, 0.11f, 0.1f), new Color(0.52f, 0.5f, 0.47f), 0.0125f);
            _t6Wood = Mat("F_Wood", new Color(0.4f, 0.3f, 0.2f));
            _t6Steel = Mat("T_RailSteel", new Color(0.5f, 0.5f, 0.52f), 0.6f, 0.8f);
            _t6Tie = Mat("T_Tie", new Color(0.2f, 0.15f, 0.11f));
            _t6Ground = Mat("T_Ground", new Color(0.34f, 0.35f, 0.22f), 0.05f);
            _t6Ballast = Mat("T_Ballast", new Color(0.4f, 0.38f, 0.35f), 0.08f);
            _t6Rock = Mat("F_Rock", new Color(0.4f, 0.39f, 0.37f), 0.2f);
            _t6Trunk = Mat("F_Trunk", new Color(0.24f, 0.18f, 0.13f));
            _t6LeafA = Mat("F_LeafA", new Color(0.17f, 0.27f, 0.12f));
            _t6LeafB = Mat("F2_LeafA", new Color(0.1f, 0.2f, 0.12f));
            _t6Tank = Mat("F3_TankWhite", new Color(0.82f, 0.8f, 0.74f), 0.3f, 0.2f);
            _t6Olive = Mat("L_Olive", new Color(0.27f, 0.3f, 0.2f), 0.3f, 0.1f);
            _t6Red = Mat("F_BarnRed", new Color(0.45f, 0.12f, 0.09f));

            c.playerStart = new Vector3(0f, T6D + 0.05f, 9f);
            T6_Track(c);
            T6_Caboose(c);
            T6_CrateFlat(c);
            T6_Boxcar(c);
            T6_ContainerCar(c);
            T6_TankCar(c);
            T6_VehicleCar(c);
            T6_Coach(c);
            T6_ArmoredCar(c);
            T6_TankFlat(c);
            T6_RoofCar(c);
            T6_CrewCar(c);
            T6_Locomotive(c);

            var hazard = new GameObject("TrainHazard").AddComponent<TrainHazard>();
            hazard.transform.SetParent(c.events, false);
            hazard.deckY = T6D;
            hazard.zMin = 1f;
            hazard.zMax = T6Z(10) + T6Car - 1f;

            c.flow = new[]
            {
                new Vector3(0f, T6D, 9f), new Vector3(0f, T6D, 16.5f), new Vector3(0f, T6D, T6Z(1) + 9f), new Vector3(0f, T6D, T6Z(2) + 9f),
                new Vector3(1.4f, T6D, T6Z(3) + 9f), new Vector3(0f, T6D, T6Z(4) + 0.4f), new Vector3(0f, T6D + 3.3f, T6Z(4) + 9f), new Vector3(0f, T6D, T6Z(4) + 17.6f),
                new Vector3(1.4f, T6D, T6Z(5) + 5f), new Vector3(-1.4f, T6D, T6Z(5) + 12.4f), new Vector3(0f, T6D, T6Z(6) + 9f), new Vector3(0f, T6D, T6Z(7) + 5f),
                new Vector3(0f, T6D, T6Z(7) + 13f), new Vector3(0f, T6D, T6Z(8) + 7f), new Vector3(0f, T6D + T6Roof + 0.15f, T6Z(9) + 9f),
                new Vector3(0f, T6D, T6Z(10) + 4.6f), new Vector3(0f, T6D, T6Z(10) + 11f),
            };
        }

        // ------------------------------------------------------------------ 화차 공용

        // 화차 바닥틀: 갑판(걷는 면) + 옆 보 + 대차 2개(바퀴) + 다음 화차로 가는 연결기·발판
        static Transform T6_Base(Ctx c, string name, int car, Material deck, bool next = true)
        {
            Mats m = c.m;
            float z0 = T6Z(car), z1 = z0 + T6Car;
            Transform s = new GameObject(name).transform;
            s.SetParent(c.level, false);
            Block(s, "Deck", -T6W, z0, T6W, z1, T6D - 0.35f, T6D, deck);
            Deco(s, "SillL", -T6W - 0.06f, z0, -T6W + 0.1f, z1, T6D - 0.62f, T6D - 0.04f, m.pole);
            Deco(s, "SillR", T6W - 0.1f, z0, T6W + 0.06f, z1, T6D - 0.62f, T6D - 0.04f, m.pole);
            foreach (float zb in new[] { z0 + 3.2f, z1 - 3.2f })
            {
                Deco(s, "Bogie", -1.25f, zb - 1.5f, 1.25f, zb + 1.5f, 0.42f, T6D - 0.35f, m.pole);
                foreach (float dz in new[] { -0.9f, 0.9f })
                foreach (float x in new[] { -0.78f, 0.78f })
                    Part(s, PrimitiveType.Cylinder, "Wheel", new Vector3(x, 0.68f, zb + dz), new Vector3(1f, 0.07f, 1f), _t6Steel, Quaternion.Euler(0f, 0f, 90f));
            }
            if (next)
            {
                Deco(s, "Coupler", -0.22f, z1, 0.22f, z1 + T6Gap, T6D - 0.6f, T6D - 0.32f, m.pole);
                Block(s, "Walkway", -1.2f, z1 - 0.05f, 1.2f, z1 + T6Gap + 0.05f, T6D - 0.1f, T6D, m.guardrail);
            }
            return s;
        }

        // 옆널 (높이 h 의 얇은 판 — 넘어가려면 뛰어넘어야 한다). side: -1 왼쪽 / +1 오른쪽
        static void T6_Board(Transform s, Material mat, int side, float z0, float z1, float h = 0.9f, float y = T6D)
        {
            float x = side * (T6W - 0.05f);
            Block(s, "SideBoard", x - 0.05f, z0, x + 0.05f, z1, y, y + h, mat);
        }

        // 난간: 보이는 건 위 난간대와 기둥뿐이지만 그 아래는 보이지 않는 벽으로 막는다 (난간 밑으로 빠지지 않게)
        static void T6_Rail(Transform s, Mats m, float x, float z0, float z1, float y)
        {
            Deco(s, "RailTop", x - 0.04f, z0, x + 0.04f, z1, y + 0.98f, y + 1.06f, m.guardrail);
            Deco(s, "RailMid", x - 0.03f, z0, x + 0.03f, z1, y + 0.5f, y + 0.55f, m.guardrail);
            for (float z = z0; z <= z1 + 0.01f; z += Mathf.Max(1.5f, (z1 - z0) / Mathf.Max(1f, Mathf.Round((z1 - z0) / 2f))))
                Part(s, PrimitiveType.Cube, "RailPost", new Vector3(x, y + 0.53f, z), new Vector3(0.06f, 1.06f, 0.06f), m.guardrail);
            InvisibleWall(s, "RailBlock", x - 0.06f, z0, x + 0.06f, z1, y, y + 1.06f);
        }

        // 벽에 문 구멍을 낸다 (z 고정 벽, x 방향). 문 = x[-half, half], 높이 2.3
        static void T6_EndWall(Transform s, Material mat, float z, float y, float h, float half = 0.8f)
        {
            Block(s, "EndWallL", -T6W, z - 0.08f, -half, z + 0.08f, y, y + h, mat);
            Block(s, "EndWallR", half, z - 0.08f, T6W, z + 0.08f, y, y + h, mat);
            Block(s, "EndLintel", -half, z - 0.08f, half, z + 0.08f, y + 2.3f, y + h, mat);
        }

        // 바깥 세로 보강대 (장식)
        static void T6_Ribs(Transform s, Material mat, float z0, float z1, float h)
        {
            for (float z = z0 + 0.75f; z < z1; z += 1.5f)
                foreach (int side in new[] { -1, 1 })
                    Part(s, PrimitiveType.Cube, "Rib", new Vector3(side * (T6W + 0.03f), T6D + h * 0.5f, z), new Vector3(0.08f, h, 0.12f), mat);
        }

        // ------------------------------------------------------------------ 화차

        // 0 차장차: 시작 세이프룸
        static void T6_Caboose(Ctx c)
        {
            Mats m = c.m;
            Transform s = T6_Base(c, "Car0_Caboose", 0, m.guardrail);
            StartRoom(c, -2.1f, 1.5f, 2.1f, 13.5f, -0.7f, 0.7f, "달리는 열차다! 기관차 쪽 승무원차까지 앞으로 나아가라", T6D,
                "열차 위에 감염자가 있다! 떨어지지 않게 조심해라");
            // 붉은 나무 외장 + 망루
            Deco(s, "CladL", -T6W, 1.2f, -2.42f, 13.8f, T6D, T6D + 3.2f, _t6Red);
            Deco(s, "CladR", 2.42f, 1.2f, T6W, 13.8f, T6D, T6D + 3.2f, _t6Red);
            Deco(s, "CladBack", -T6W, 1.1f, T6W, 1.18f, T6D, T6D + 3.2f, _t6Red);
            Deco(s, "Cupola", -1f, 6f, 1f, 9f, T6D + 3.45f, T6D + 4.3f, _t6Red);
            Deco(s, "CupolaRoof", -1.2f, 5.8f, 1.2f, 9.2f, T6D + 4.3f, T6D + 4.42f, m.roof);
            foreach (int side in new[] { -1, 1 })
                Part(s, PrimitiveType.Cube, "Window", new Vector3(side * 1.01f, T6D + 3.9f, 7.5f), new Vector3(0.06f, 0.5f, 1.6f), m.window);
            Part(s, PrimitiveType.Cube, "TailLamp", new Vector3(0f, T6D + 2.6f, 1.05f), new Vector3(0.3f, 0.3f, 0.1f), m.emergency);
            // 앞 발판 (문 앞)
            T6_Rail(s, m, -T6W + 0.06f, 13.9f, 18f, T6D);
            T6_Rail(s, m, T6W - 0.06f, 13.9f, 18f, T6D);

            Transform props = new GameObject("SR_Props").transform;
            props.SetParent(c.level, false);
            WeaponTable(props, m, new Vector3(-1.5f, T6D, 5.6f), c.db.smg, c.db.fireAxe, c.db.pumpShotgun, c.db.machete, c.db.baseballBat);
            ItemTable(props, m, new Vector3(1.5f, T6D, 4.2f), ItemType.Medkit, ItemType.Medkit, ItemType.Pills, ItemType.Pills);
            GearTable(props, m, new Vector3(1.5f, T6D, 7.6f), c.db, "Armor_Light", "Belt_Ammo");
            AmmoPile(props, m, new Vector3(1.3f, T6D, 11.6f));
        }

        // 1 무개화차: 나무 상자·팔레트 (엄폐)
        static void T6_CrateFlat(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(1);
            Transform s = T6_Base(c, "Car1_Flat", 1, _t6Wood);
            T6_Board(s, _t6Wood, -1, z0 + 0.4f, z0 + T6Car - 0.4f);
            T6_Board(s, _t6Wood, 1, z0 + 0.4f, z0 + 7f);
            T6_Board(s, _t6Wood, 1, z0 + 11f, z0 + T6Car - 0.4f); // 오른쪽 가운데 4m 는 널이 떨어져 나갔다
            // 엄폐물은 좌우로 번갈아 — 반대쪽으로 2m 넘게 비워야 길(NavMesh)이 이어진다
            Crates(s, m, new Vector3(-1.75f, T6D, z0 + 4f));
            Box(s, "Pallets", new Vector3(1.65f, T6D + 0.55f, z0 + 8.6f), new Vector3(1.2f, 1.1f, 1.2f), m.pallet, 8f);
            Box(s, "Pallets", new Vector3(-1.7f, T6D + 0.4f, z0 + 11.4f), new Vector3(1.2f, 0.8f, 1.2f), m.pallet, -6f);
            Box(s, "Crate", new Vector3(1.75f, T6D + 0.5f, z0 + 14.2f), Vector3.one, m.crate, 10f);
            Box(s, "Crate", new Vector3(1.75f, T6D + 0.5f, z0 + 15.4f), Vector3.one, m.crate, -6f);
            Hint(c.events, new Vector3(0f, T6D + 1.5f, z0 + 3f), new Vector3(5f, 3f, 5f), "열차에서 떨어지면 크게 다친다 — 화차 사이는 가운데 발판으로 건너라");
        }

        // 2 유개화차: 안을 지나간다. 오른쪽 옆문이 열려 있다 (밖은 달리는 선로)
        static void T6_Boxcar(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(2), z1 = z0 + T6Car, h = T6Roof;
            Transform s = T6_Base(c, "Car2_Boxcar", 2, _t6Wood);
            Block(s, "WallL", -T6W, z0, -T6W + 0.15f, z1, T6D, T6D + h, _t6Red);
            Block(s, "WallR_A", T6W - 0.15f, z0, T6W, z0 + 6.5f, T6D, T6D + h, _t6Red);
            Block(s, "WallR_B", T6W - 0.15f, z0 + 11.5f, T6W, z1, T6D, T6D + h, _t6Red);
            Block(s, "WallR_Top", T6W - 0.15f, z0 + 6.5f, T6W, z0 + 11.5f, T6D + 2.5f, T6D + h, _t6Red);
            Deco(s, "SlideDoor", T6W + 0.02f, z0 + 11.4f, T6W + 0.12f, z0 + 16.4f, T6D + 0.05f, T6D + 2.5f, m.rust);
            T6_EndWall(s, _t6Red, z0 + 0.08f, T6D, h);
            T6_EndWall(s, _t6Red, z1 - 0.08f, T6D, h);
            Block(s, "Roof", -T6W - 0.1f, z0 - 0.1f, T6W + 0.1f, z1 + 0.1f, T6D + h, T6D + h + 0.15f, m.roof);
            T6_Ribs(s, m.rust, z0, z1, h);
            Crates(s, m, new Vector3(-1.75f, T6D, z0 + 3.4f));
            Crates(s, m, new Vector3(-1.75f, T6D, z0 + 12.6f));
            Box(s, "Pallets", new Vector3(1.6f, T6D + 0.5f, z0 + 15.6f), new Vector3(1.2f, 1f, 1.2f), m.pallet, 4f);
            Box(s, "Crate", new Vector3(-1.8f, T6D + 0.5f, z0 + 8f), Vector3.one, m.crate, 12f);
            KeyFactory.PlaceKey(s, KeyCatalog.Red, new Vector3(-1.8f, T6D + 1.01f, z0 + 8f), 30f); // 다음 칸 잠긴 컨테이너 열쇠
            PointLight(s, "CarLight", new Vector3(0f, T6D + 2.6f, z0 + 9f), new Color(1f, 0.82f, 0.55f), 9f, 1.8f, true, true);
            Reverb(c, "Boxcar", new Vector3(0f, T6D + 1.5f, z0 + 9f), 5f, 10f, AudioReverbPreset.Room);
        }

        // 3 컨테이너 화차: 2단 컨테이너가 왼쪽에 치우쳐 실려 오른쪽 통로(2.5m)로 지나간다. 통로 가운데는 난간이 없다
        static void T6_ContainerCar(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(3);
            Transform s = T6_Base(c, "Car3_Container", 3, m.guardrail);
            // 아래 컨테이너 = 빨간 열쇠로 잠긴 컨테이너 (열쇠 = 앞 칸 유개화차 가운데 상자 위). 문 = 통로 쪽, 좁아서 안으로 열림. 위 컨테이너는 그 위에
            KeyFactory.LockedRoom(s, c.dyn, "LockedContainer", -2.2f, z0 + 3.3f, -0.3f, z0 + 14.7f, KeyFactory.Side.East, z0 + 13f, 1.4f, KeyCatalog.Red,
                m.floor, m.containerRed, m.metal, T6D, true, true, 2.6f);
            Box(s, "Container", new Vector3(-1.25f, T6D + 2.85f + 1.3f, z0 + 9f), new Vector3(2.5f, 2.6f, 12f), m.containerBlue);
            WeaponTable(s, m, new Vector3(-1.65f, T6D, z0 + 10.6f), c.db.assaultRifle);
            ItemTable(s, m, new Vector3(-1.65f, T6D, z0 + 6.8f), new[] { ItemType.Medkit, ItemType.Pills }, ThrowableType.Frag);
            T6_Rail(s, m, T6W - 0.06f, z0 + 0.4f, z0 + 6.4f, T6D);
            T6_Rail(s, m, T6W - 0.06f, z0 + 11.6f, z0 + T6Car - 0.4f, T6D);
            T6_Board(s, m.hazard, 1, z0 + 6.4f, z0 + 11.6f, 0.25f); // 낮은 턱뿐인 구간
            Box(s, "Crate", new Vector3(1.9f, T6D + 0.5f, z0 + 2f), Vector3.one, m.crate, 6f);
            Box(s, "Crate", new Vector3(-1.7f, T6D + 0.5f, z0 + 16.6f), Vector3.one, m.crate, -8f);
            ItemTable(s, m, new Vector3(-1.7f, T6D, z0 + 1.6f), new[] { ItemType.Pills, ItemType.Medkit }, ThrowableType.Molotov, ThrowableType.PipeBomb);
        }

        // 4 탱크 화차: 둥근 탱크 위의 좁은 캣워크로 넘어간다 (양 끝 계단)
        static void T6_TankCar(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(4), top = T6D + 3.2f;
            Transform s = T6_Base(c, "Car4_Tank", 4, m.guardrail);
            GameObject tank = Part(s, PrimitiveType.Cylinder, "Tank", new Vector3(0f, T6D + 1.7f, z0 + 9f), new Vector3(3f, 4.3f, 3f), _t6Tank, Quaternion.Euler(90f, 0f, 0f));
            tank.AddComponent<MeshCollider>().sharedMesh = tank.GetComponent<MeshFilter>().sharedMesh;
            foreach (float dz in new[] { -4.3f, 4.3f })
                Part(s, PrimitiveType.Sphere, "TankDome", new Vector3(0f, T6D + 1.7f, z0 + 9f + dz), new Vector3(3f, 3f, 1.6f), _t6Tank);
            foreach (float dz in new[] { -3f, 0f, 3f })
                Deco(s, "TankBand", -1.53f, z0 + 9f + dz - 0.1f, 1.53f, z0 + 9f + dz + 0.1f, T6D + 0.15f, T6D + 1.7f, m.pole);
            Block(s, "TankSaddle", -1.3f, z0 + 5f, 1.3f, z0 + 13f, T6D, T6D + 0.5f, m.pole);
            Part(s, PrimitiveType.Cylinder, "Hatch", new Vector3(0.0f, top + 0.2f, z0 + 9f), new Vector3(0.7f, 0.12f, 0.7f), m.pole);

            Block(s, "Catwalk", -0.9f, z0 + 4.4f, 0.9f, z0 + 13.6f, top - 0.08f, top, m.guardrail);
            T6_Rail(s, m, -0.9f, z0 + 4.4f, z0 + 13.6f, top);
            T6_Rail(s, m, 0.9f, z0 + 4.4f, z0 + 13.6f, top);
            Ramp(s, "StairUp", new Vector3(0f, T6D, z0 + 0.3f), new Vector3(0f, top, z0 + 4.6f), 1.7f, m.guardrail, 0.12f);
            Ramp(s, "StairDown", new Vector3(0f, T6D, z0 + T6Car - 0.3f), new Vector3(0f, top, z0 + 13.4f), 1.7f, m.guardrail, 0.12f);
            foreach (float x in new[] { -0.85f, 0.85f })
            {
                Ramp(s, "StairRail", new Vector3(x, T6D + 0.95f, z0 + 0.3f), new Vector3(x, top + 0.95f, z0 + 4.6f), 0.06f, m.guardrail, 0.06f);
                Ramp(s, "StairRail", new Vector3(x, T6D + 0.95f, z0 + T6Car - 0.3f), new Vector3(x, top + 0.95f, z0 + 13.4f), 0.06f, m.guardrail, 0.06f);
            }
            Part(s, PrimitiveType.Cube, "HazardPlate", new Vector3(T6W - 0.3f, T6D + 1.2f, z0 + 9f), new Vector3(0.05f, 0.6f, 0.6f), m.hazard, Quaternion.Euler(45f, 0f, 0f));
        }

        // 5 차량 운반 화차: 차 두 대 사이를 지그재그로. 앞차는 경보차 — 쏘면 호드가 몰려온다
        static void T6_VehicleCar(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(5);
            Transform s = T6_Base(c, "Car5_Vehicles", 5, _t6Wood);
            Car(s, m, new Vector3(-1.35f, T6D, z0 + 5f), 2f);
            Car(s, m, new Vector3(1.35f, T6D, z0 + 12.4f), 181f, true);
            T6_Board(s, m.hazard, -1, z0 + 0.4f, z0 + T6Car - 0.4f, 0.3f);
            T6_Board(s, m.hazard, 1, z0 + 0.4f, z0 + T6Car - 0.4f, 0.3f);
            T6_Rail(s, m, T6W - 0.06f, z0 + 0.6f, z0 + 7.4f, T6D);
            T6_Rail(s, m, -T6W + 0.06f, z0 + 10f, z0 + T6Car - 0.6f, T6D);
            foreach (float z in new[] { z0 + 3.2f, z0 + 6.8f })
                Box(s, "Chock", new Vector3(-1.35f, T6D + 0.1f, z), new Vector3(1.9f, 0.2f, 0.25f), m.hazard);
            foreach (float z in new[] { z0 + 10.6f, z0 + 14.2f })
                Box(s, "Chock", new Vector3(1.35f, T6D + 0.1f, z), new Vector3(1.9f, 0.2f, 0.25f), m.hazard);
            Hint(c.events, new Vector3(0f, T6D + 1.5f, z0 + 2f), new Vector3(5f, 3f, 4f), "경보 차량(붉은 차)은 쏘지 마라!");
        }

        // 6 객차: 좌석 사이 통로 — 안은 감염자로 가득하다
        static void T6_Coach(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(6), z1 = z0 + T6Car, h = T6Roof;
            Transform s = T6_Base(c, "Car6_Coach", 6, m.tileDark);
            Block(s, "WallL", -T6W, z0, -T6W + 0.12f, z1, T6D, T6D + h, _t6Olive);
            Block(s, "WallR", T6W - 0.12f, z0, T6W, z1, T6D, T6D + h, _t6Olive);
            T6_EndWall(s, _t6Olive, z0 + 0.08f, T6D, h, 0.75f);
            T6_EndWall(s, _t6Olive, z1 - 0.08f, T6D, h, 0.75f);
            Block(s, "Roof", -T6W - 0.08f, z0 - 0.1f, T6W + 0.08f, z1 + 0.1f, T6D + h, T6D + h + 0.18f, m.roof);
            Deco(s, "Stripe", -T6W - 0.02f, z0, -T6W, z1, T6D + 0.9f, T6D + 1.1f, m.trainStripe);
            Deco(s, "Stripe", T6W, z0, T6W + 0.02f, z1, T6D + 0.9f, T6D + 1.1f, m.trainStripe);
            int k = 0;
            for (float z = z0 + 2.2f; z < z1 - 1.6f; z += 2.2f, k++)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    // 창 (안팎) + 좌석 (통로 폭 2m)
                    Part(s, PrimitiveType.Cube, "Window", new Vector3(side * (T6W + 0.01f), T6D + 1.75f, z), new Vector3(0.06f, 0.9f, 1.4f), (k + side) % 4 == 0 ? m.windowLit : m.window);
                    Part(s, PrimitiveType.Cube, "Window", new Vector3(side * (T6W - 0.13f), T6D + 1.75f, z), new Vector3(0.04f, 0.9f, 1.4f), m.window);
                    Box(s, "Seat", new Vector3(side * 1.7f, T6D + 0.25f, z), new Vector3(1.4f, 0.5f, 0.9f), m.trainStripe);
                    Box(s, "SeatBack", new Vector3(side * 1.7f, T6D + 0.8f, z - 0.4f), new Vector3(1.4f, 0.7f, 0.12f), m.trainStripe);
                }
            }
            Fluorescent(s, m, new Vector3(0f, T6D + h - 0.08f, z0 + 4.5f), true, true);
            Fluorescent(s, m, new Vector3(0f, T6D + h - 0.08f, z0 + 13.5f), true, false);
            Reverb(c, "Coach", new Vector3(0f, T6D + 1.5f, z0 + 9f), 5f, 10f, AudioReverbPreset.Room);
            Hint(c.events, new Vector3(0f, T6D + 1.5f, z0 - 1f), new Vector3(5f, 3f, 3f), "객차 안이 감염자로 가득하다 — 통로가 좁다");
        }

        // 7 장갑 화물차 (크레센도): 뒤쪽 절반 = 버티는 자리, 유압문(40초)이 열리면 앞쪽 무기고로
        static void T6_ArmoredCar(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(7), z1 = z0 + T6Car, zw = z0 + 8.8f, h = 3.2f;
            Transform s = T6_Base(c, "Car7_Armored", 7, m.guardrail);
            // 뒤 절반: 장갑판 옆벽 (1.2m) + 엄폐물
            T6_Board(s, m.hull, -1, z0 + 0.4f, zw, 1.2f);
            T6_Board(s, m.hull, 1, z0 + 0.4f, zw, 1.2f);
            Box(s, "Sandbags", new Vector3(-1.2f, T6D + 0.45f, z0 + 3.4f), new Vector3(2f, 0.9f, 0.7f), Mat("F_Sandbag", new Color(0.47f, 0.42f, 0.3f)));
            Box(s, "Sandbags", new Vector3(1.2f, T6D + 0.45f, z0 + 6f), new Vector3(2f, 0.9f, 0.7f), Mat("F_Sandbag", new Color(0.47f, 0.42f, 0.3f)));
            // 가운데 벽 + 유압문
            Block(s, "ArmorWallL", -T6W, zw, -1.2f, zw + 0.4f, T6D, T6D + h, m.hull);
            Block(s, "ArmorWallR", 1.2f, zw, T6W, zw + 0.4f, T6D, T6D + h, m.hull);
            Block(s, "ArmorLintel", -1.2f, zw, 1.2f, zw + 0.4f, T6D + 2.6f, T6D + h, m.hull);
            CrescendoGate gate = Gate(c, "ArmorDoor", new Vector3(0f, T6D + 1.3f, zw + 0.2f), new Vector3(2.4f, 2.6f, 0.3f), m.shutter,
                new Vector3(0f, 2.65f, 0f), 40f, "유압문이 열리는 중 — 버텨라!", "문이 열렸다! 무기고를 지나 앞으로!");
            PanicButton(s, m, new Vector3(1.85f, T6D + 1.3f, zw - 0.07f), 180f, "유압문 가동", "유압 펌프 소음에 감염자가 몰려온다!", gate, 4);
            EmergencyLight(s, m, new Vector3(-1.85f, T6D + 2.5f, zw - 0.1f));
            // 거치 무기: 장갑문 앞 중기관총 (뒤쪽 화차를 보고, 한 바퀴 — 크레센도 40초)
            Mounted(c, MountedType.HeavyMG, new Vector3(-0.9f, T6D, z0 + 7f), 180f, 180f);
            // 앞 절반: 무기고
            Block(s, "VaultL", -T6W, zw + 0.4f, -T6W + 0.2f, z1, T6D, T6D + h, m.hull);
            Block(s, "VaultR", T6W - 0.2f, zw + 0.4f, T6W, z1, T6D, T6D + h, m.hull);
            T6_EndWall(s, m.hull, z1 - 0.08f, T6D, h);
            Block(s, "VaultRoof", -T6W, zw, T6W, z1 + 0.1f, T6D + h, T6D + h + 0.2f, m.hull);
            T6_Ribs(s, m.pole, zw + 0.4f, z1, h);
            WeaponTable(s, m, new Vector3(-1.7f, T6D, zw + 4.6f), c.db.assaultRifle, c.db.fireAxe, c.db.huntingRifle, c.db.machete);
            ItemTable(s, m, new Vector3(1.7f, T6D, zw + 3.6f), new[] { ItemType.Medkit, ItemType.Pills, ItemType.Medkit }, ThrowableType.Frag, ThrowableType.Smoke, ThrowableType.Bile);
            AmmoPile(s, m, new Vector3(1.5f, T6D, zw + 6.6f));
            GearTable(s, m, new Vector3(1.7f, T6D, zw + 1.32f), c.db, "Armor_Plate", "Backpack_Weapon"); // 길이 1.8 — 앞 벽(zw+0.4)과 아이템 테이블(zw+2.2) 사이
            PointLight(s, "VaultLight", new Vector3(0f, T6D + 2.7f, zw + 4.6f), new Color(0.9f, 0.95f, 1f), 8f, 2f);
            Hint(c.events, new Vector3(0f, T6D + 1.5f, z0 + 2f), new Vector3(5f, 3f, 4f), "장갑문이 잠겨 있다. 유압 장치를 가동하면 소음이 난다");
        }

        // 8 무개화차: 엄폐물이 거의 없다 — 탱크. 앞 끝의 경사로로 다음 화차 지붕에 오른다
        static void T6_TankFlat(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(8), roof = T6D + T6Roof + 0.15f;
            Transform s = T6_Base(c, "Car8_Flat", 8, _t6Wood, false);
            Deco(s, "Coupler", -0.22f, z0 + T6Car, 0.22f, z0 + T6Car + T6Gap, T6D - 0.6f, T6D - 0.32f, m.pole);
            T6_Board(s, _t6Wood, -1, z0 + 0.4f, z0 + 5f);
            T6_Board(s, _t6Wood, -1, z0 + 9f, z0 + T6Car - 0.4f);
            T6_Board(s, _t6Wood, 1, z0 + 3f, z0 + T6Car - 0.4f);
            Box(s, "Crate", new Vector3(1.7f, T6D + 0.5f, z0 + 5.5f), Vector3.one, m.crate, 10f);
            Box(s, "Pallets", new Vector3(-1.5f, T6D + 0.4f, z0 + 10.5f), new Vector3(1.2f, 0.8f, 1.2f), m.pallet, -5f);
            Ramp(s, "RoofRampUp", new Vector3(0f, T6D, z0 + 13.1f), new Vector3(0f, roof, z0 + 17.8f), 2.2f, _t6Wood, 0.15f);
            Block(s, "RoofBridge", -1.1f, z0 + 17.7f, 1.1f, z0 + T6Car + T6Gap + 0.2f, roof - 0.1f, roof, _t6Wood);
            foreach (float x in new[] { -0.7f, 0.7f })
                Box(s, "RampPost", new Vector3(x, T6D + 1.55f, z0 + 17.6f), new Vector3(0.14f, 3.1f, 0.14f), m.pole);
            Zone<TankEventZone>(c.events, "TankEvent", new Vector3(0f, T6D + 1.5f, z0 + 3f), new Vector3(5f, 3f, 4f));
        }

        // 9 봉인된 유개화차: 지붕 위를 달린다 (난간 없음). 앞 끝에서 승무원차로 내려간다
        static void T6_RoofCar(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(9), z1 = z0 + T6Car, roof = T6D + T6Roof + 0.15f;
            Transform s = T6_Base(c, "Car9_RoofRun", 9, m.guardrail, false);
            Deco(s, "Coupler", -0.22f, z1, 0.22f, z1 + T6Gap, T6D - 0.6f, T6D - 0.32f, m.pole);
            Block(s, "Body", -T6W, z0, T6W, z1, T6D, T6D + T6Roof, m.rust);
            Block(s, "Roof", -T6W - 0.1f, z0 - 0.1f, T6W + 0.1f, z1 + 0.1f, T6D + T6Roof, roof, m.roof);
            Deco(s, "RoofWalk", -0.6f, z0, 0.6f, z1, roof, roof + 0.04f, _t6Wood);
            T6_Ribs(s, m.pole, z0, z1, T6Roof);
            foreach (int side in new[] { -1, 1 })
                Deco(s, "SealedDoor", side * (T6W + 0.03f) - 0.03f, z0 + 6.5f, side * (T6W + 0.03f) + 0.03f, z0 + 11.5f, T6D + 0.05f, T6D + 2.5f, m.shutter);
            foreach (float z in new[] { z0 + 4.5f, z0 + 13.5f })
                Box(s, "RoofHatch", new Vector3(1.5f, roof + 0.12f, z), new Vector3(0.9f, 0.24f, 0.9f), m.pole);
            // 내려가는 경사로는 지붕 끝에서 시작해야 한다 (지붕 안쪽에서 시작하면 지붕 끝에 턱이 생겨 길이 끊긴다)
            Ramp(s, "RoofRampDown", new Vector3(0f, T6D, z1 + 5f), new Vector3(0f, roof, z1 + 0.1f), 2.2f, _t6Wood, 0.15f);
            foreach (float x in new[] { -0.7f, 0.7f })
                Box(s, "RampPost", new Vector3(x, T6D + 1.2f, z1 + T6Gap + 0.5f), new Vector3(0.14f, 2.4f, 0.14f), m.pole);
            Hint(c.events, new Vector3(0f, roof + 1.5f, z0 + 2f), new Vector3(5f, 3f, 4f), "지붕에는 난간이 없다 — 떨어지지 마라!");
        }

        // 10 승무원차: 도착 세이프룸
        static void T6_CrewCar(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(10);
            Transform s = T6_Base(c, "Car10_Crew", 10, m.guardrail);
            EndRoom(c, -2.1f, z0 + 6.2f, 2.1f, z0 + 16.6f, -0.7f, 0.7f, T6D);
            Deco(s, "CladL", -T6W, z0 + 5.9f, -2.42f, z0 + 16.9f, T6D, T6D + 3.2f, m.hull);
            Deco(s, "CladR", 2.42f, z0 + 5.9f, T6W, z0 + 16.9f, T6D, T6D + 3.2f, m.hull);
            T6_Rail(s, m, -T6W + 0.06f, z0 + 0.4f, z0 + 5.8f, T6D);
            T6_Rail(s, m, T6W - 0.06f, z0 + 0.4f, z0 + 5.8f, T6D);
            PointLight(s, "DoorLight", new Vector3(0f, T6D + 2.9f, z0 + 5.4f), new Color(0.6f, 1f, 0.7f), 7f, 2.2f);
        }

        // 기관차 (장식 — 도착 세이프룸 뒤라 갈 수 없다)
        static void T6_Locomotive(Ctx c)
        {
            Mats m = c.m;
            float z0 = T6Z(11), z1 = z0 + 20f;
            Transform s = new GameObject("Locomotive").transform;
            s.SetParent(c.level, false);
            Block(s, "Frame", -T6W, z0, T6W, z1, T6D - 0.5f, T6D, m.pole);
            Block(s, "Cab", -2.3f, z0 + 0.4f, 2.3f, z0 + 4.4f, T6D, T6D + 3.9f, m.hull);
            Block(s, "Hood", -1.6f, z0 + 4.4f, 1.6f, z1 - 1.2f, T6D, T6D + 3.3f, m.hull);
            Block(s, "Nose", -2f, z1 - 1.2f, 2f, z1, T6D, T6D + 2.2f, m.hull);
            Deco(s, "HazardNose", -2.02f, z1 - 0.02f, 2.02f, z1 + 0.03f, T6D + 0.1f, T6D + 1f, m.hazard);
            Deco(s, "Walk", -T6W, z0 + 4.4f, T6W, z1 - 1.2f, T6D, T6D + 0.06f, m.guardrail);
            foreach (int side in new[] { -1, 1 })
            {
                Part(s, PrimitiveType.Cube, "Window", new Vector3(side * 2.31f, T6D + 2.9f, z0 + 2.4f), new Vector3(0.06f, 0.9f, 2.4f), m.window);
                Deco(s, "HoodVent", side * 1.6f - 0.03f, z0 + 6f, side * 1.6f + 0.03f, z1 - 3f, T6D + 1.2f, T6D + 2.6f, m.pole);
            }
            foreach (float z in new[] { z0 + 8f, z0 + 12f })
                Part(s, PrimitiveType.Cylinder, "Exhaust", new Vector3(0f, T6D + 3.7f, z), new Vector3(0.7f, 0.5f, 0.7f), m.pole);
            Part(s, PrimitiveType.Cube, "Headlight", new Vector3(0f, T6D + 2.6f, z1 + 0.02f), new Vector3(0.7f, 0.35f, 0.06f), m.windowLit);
            foreach (float zb in new[] { z0 + 3.5f, z1 - 3.5f })
            {
                Deco(s, "Bogie", -1.3f, zb - 2.2f, 1.3f, zb + 2.2f, 0.42f, T6D - 0.5f, m.pole);
                foreach (float dz in new[] { -1.5f, 0f, 1.5f })
                foreach (float x in new[] { -0.78f, 0.78f })
                    Part(s, PrimitiveType.Cylinder, "Wheel", new Vector3(x, 0.68f, zb + dz), new Vector3(1f, 0.07f, 1f), _t6Steel, Quaternion.Euler(0f, 0f, 90f));
            }
            var spot = new GameObject("HeadlightBeam").AddComponent<Light>();
            spot.transform.SetParent(s, false);
            spot.transform.localPosition = new Vector3(0f, T6D + 2.6f, z1 + 0.3f);
            spot.transform.localRotation = Quaternion.Euler(6f, 0f, 0f);
            spot.type = LightType.Spot;
            spot.spotAngle = 50f;
            spot.range = 90f;
            spot.intensity = 6f;
            spot.color = new Color(1f, 0.95f, 0.8f);
            spot.shadows = LightShadows.None;
        }

        // ------------------------------------------------------------------ 선로와 흐르는 배경

        static void T6_Track(Ctx c)
        {
            Mats m = c.m;
            // 레일은 이어진 선이라 멈춰 있어도 달리는 것처럼 보인다 (무늬 없는 매끈한 강철)
            Transform track = new GameObject("Track").transform;
            track.SetParent(c.level, false);
            foreach (float x in new[] { -0.72f, 0.72f })
                Deco(track, "Rail", x - 0.04f, T6Min - 30f, x + 0.04f, T6Min + T6Period + 30f, 0.03f, 0.19f, _t6Steel);

            Transform world = new GameObject("TrainWorld").transform;
            world.SetParent(c.dyn, false);
            Transform ground = Empty(world, "Ground", Vector3.zero), scenery = Empty(world, "Scenery", Vector3.zero), tunnel = Empty(world, "Tunnel", Vector3.zero);

            // 60m 타일 9장 = 한 바퀴 540m: 들판 + 자갈 도상 + 침목 + 오른쪽 울타리 + 왼쪽 전신주 둘
            const float tile = 60f;
            int tiles = Mathf.RoundToInt(T6Period / tile);
            for (int k = 0; k < tiles; k++)
            {
                Transform t = Empty(ground, $"Tile{k}", new Vector3(0f, 0f, T6Min + tile * 0.5f + k * tile));
                Deco(t, "Field", -160f, -tile * 0.5f, 160f, tile * 0.5f, -0.16f, -0.01f, _t6Ground);
                Deco(t, "Ballast", -2.4f, -tile * 0.5f, 2.4f, tile * 0.5f, -0.02f, 0.05f, _t6Ballast);
                EnvMeshes.MakeTies(Deco(t, "Ties", -1.3f, -tile * 0.5f, 1.3f, tile * 0.5f, 0.03f, 0.15f, _t6Tie), 0.6f, 0.24f);
                foreach (float y in new[] { 0.55f, 1.05f })
                    Deco(t, "FenceRail", 7.46f, -tile * 0.5f, 7.54f, tile * 0.5f, y, y + 0.1f, _t6Wood);
                for (float z = -tile * 0.5f + 3f; z < tile * 0.5f; z += 6f)
                    Part(t, PrimitiveType.Cube, "FencePost", new Vector3(7.5f, 0.65f, z), new Vector3(0.14f, 1.3f, 0.14f), _t6Wood);
                foreach (float z in new[] { -15f, 15f })
                {
                    Part(t, PrimitiveType.Cylinder, "Pole", new Vector3(-7.8f, 4.2f, z), new Vector3(0.3f, 4.2f, 0.3f), _t6Trunk);
                    Part(t, PrimitiveType.Cube, "PoleArm", new Vector3(-7.8f, 7.7f, z), new Vector3(2.2f, 0.14f, 0.14f), _t6Trunk);
                    foreach (float wx in new[] { -0.9f, 0f, 0.9f })
                        Part(t, PrimitiveType.Cube, "Wire", new Vector3(-7.8f + wx, 7.85f, z + 15f), new Vector3(0.03f, 0.03f, 30f), m.pole);
                }
                foreach (Renderer r in t.GetComponentsInChildren<Renderer>()) r.gameObject.isStatic = false;
            }

            // 나무·바위·덤불: 한 바퀴 돌 때마다 선로에서의 거리·크기가 바뀐다 (TrainWorld)
            for (int i = 0; i < 96; i++)
            {
                float z = T6Min + (i + Rand(0.1f, 0.9f)) * (T6Period / 96f);
                float side = i % 2 == 0 ? -1f : 1f, x = side * (i % 7 == 0 ? Rand(11f, 14f) : Rand(14f, 75f));
                Transform t = Empty(scenery, "Tree", new Vector3(x, -0.05f, z));
                bool conifer = _rng.NextDouble() < 0.45;
                EnvMeshes.MakeTree(t, conifer ? 1 : 0, Rand(0.9f, 1.5f), _t6Trunk, conifer ? _t6LeafB : _t6LeafA);
                foreach (Transform ch in t) ch.gameObject.isStatic = false;
            }
            for (int i = 0; i < 44; i++)
            {
                float z = T6Min + (i + Rand(0.1f, 0.9f)) * (T6Period / 44f);
                float side = i % 2 == 0 ? 1f : -1f, x = side * Rand(10f, 45f);
                bool rock = i % 3 == 0;
                float sz = rock ? Rand(1.2f, 3.2f) : Rand(1.4f, 2.6f);
                Transform t = Empty(scenery, rock ? "Rock" : "Bush", new Vector3(x, rock ? sz * 0.2f : sz * 0.3f, z));
                GameObject g = Part(t, PrimitiveType.Sphere, rock ? "RockMesh" : "BushMesh", Vector3.zero, new Vector3(sz, sz * (rock ? 0.7f : 0.8f), sz), rock ? _t6Rock : _t6LeafA);
                if (rock) EnvMeshes.MakeRock(g);
                else EnvMeshes.MakeShrub(g);
            }

            // 터널 (원점 = 입구, +z): 안쪽 폭 12 · 높이 8.5 의 관 + 그 둘레의 산. 전신주·울타리는 벽 속에 묻힌다
            Material hill = _t6Rock, concrete = m.concrete;
            Deco(tunnel, "WallL", -7f, 0f, -6f, T6Tunnel, -0.1f, 8.5f, concrete);
            Deco(tunnel, "WallR", 6f, 0f, 7f, T6Tunnel, -0.1f, 8.5f, concrete);
            Deco(tunnel, "Ceiling", -7f, 0f, 7f, T6Tunnel, 8.5f, 9.5f, concrete);
            Deco(tunnel, "HillL", -140f, 0f, -7f, T6Tunnel, -0.1f, 46f, hill);
            Deco(tunnel, "HillR", 7f, 0f, 140f, T6Tunnel, -0.1f, 46f, hill);
            Deco(tunnel, "HillTop", -7f, 0f, 7f, T6Tunnel, 9.5f, 46f, hill);
            foreach (float z in new[] { -0.4f, T6Tunnel + 0.4f })
            {
                Deco(tunnel, "PortalL", -7.8f, z - 0.4f, -6f, z + 0.4f, -0.1f, 9.4f, concrete);
                Deco(tunnel, "PortalR", 6f, z - 0.4f, 7.8f, z + 0.4f, -0.1f, 9.4f, concrete);
                Deco(tunnel, "PortalTop", -7.8f, z - 0.4f, 7.8f, z + 0.4f, 8.5f, 10.4f, concrete);
            }
            for (float z = 10f; z < T6Tunnel; z += 20f)
                foreach (int side in new[] { -1, 1 })
                    Part(tunnel, PrimitiveType.Cube, "TunnelLamp", new Vector3(side * 5.95f, 6.2f, z), new Vector3(0.1f, 0.22f, 1.4f), m.windowLit);
            foreach (Renderer r in tunnel.GetComponentsInChildren<Renderer>()) r.gameObject.isStatic = false;
            tunnel.gameObject.SetActive(false);

            var tw = world.gameObject.AddComponent<TrainWorld>();
            tw.speed = T6Speed;
            tw.period = T6Period;
            tw.minZ = T6Min;
            tw.ground = ground;
            tw.scenery = scenery;
            tw.tunnel = tunnel;
            tw.tunnelLength = T6Tunnel;
            tw.tunnelEvery = 2640f; // 2분마다 (22 m/s)
            tw.firstTunnel = 1500f; // 시작 후 약 1분
            tw.trainLength = T6Z(11) + 20f;
        }

        // 열차 위는 좁다 — 배회·상한을 줄이고 호드는 조금 드물게 (터널마다 호드가 따로 온다)
        static void TuneTrainDirector()
        {
            var d = Object.FindAnyObjectByType<AIDirector>();
            if (d == null) return;
            d.wandererCount = 8;
            d.maxCommons = 40;
            d.roarCooldown = new Vector2(30f, 45f);
            d.commonsPerSpecial = 14;
        }
    }
}
