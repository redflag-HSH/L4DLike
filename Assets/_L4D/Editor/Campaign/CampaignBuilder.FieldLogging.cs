using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 오픈 필드 맵 2 "산간 벌목장" (2026-11-06): 안개 낀 흐린 아침, 언덕이 많은 소나무 숲.
    //   좌표: 플레이 영역 ±140m, 남쪽 끝(0,-122)에서 출발 — 산길(아스팔트)이 북쪽으로 굽이치고 벌목 흙길이 거점을 잇는다.
    //   거점: 출발(S) · 벌목 캠프 오두막촌(W, 중립 생존자) · 제재소(E, 목표 A 전원 복구 → 패닉) · 산불 감시탑 언덕(SW, 목표 C 중계기 정렬 8초)
    //         · 레인저 초소(N, 목표 B 구조 신호 송출 = 방어 45초) · 목재 야적장(NE 언덕, 약탈자 + 좋은 장비) · 전복된 운반 트럭(S) · 헬기 착륙장(NW 공터, 탈출)
    //   패드 순서(_f.pads): 0 출발 · 1 오두막촌 · 2 제재소 · 3 감시탑 · 4 레인저 초소 · 5 목재 야적장 · 6 착륙장 · 7 전복 트럭
    public static partial class CampaignBuilder
    {
        static Material _timber, _cabinRoof, _logMat, _logEnd, _rangerGreen;

        static void LoggingLighting()
        {
            // 흐린 아침 산안개 (차가운 빛, 안개가 숲 너머를 지운다)
            Lighting(new Color(0.86f, 0.9f, 0.96f), 1.05f, new Vector3(30f, -125f, 0f),
                new Color(0.44f, 0.51f, 0.57f), new Color(0.35f, 0.39f, 0.39f), new Color(0.11f, 0.12f, 0.1f), new Color(0.56f, 0.61f, 0.63f), 0.0115f);
        }

        static float LoggingRelief(float x, float z) =>
            9f + 6.5f * Fbm(x, z, 115f, 3) +
            Bump(x, z, -78f, -88f, 46f, 12f) + Bump(x, z, 96f, 88f, 44f, 8f) + Bump(x, z, -96f, 104f, 40f, 5f) +
            Bump(x, z, 130f, -15f, 40f, 9f) + Bump(x, z, -135f, 40f, 42f, 9f) + Bump(x, z, 40f, 135f, 40f, 7f) + Bump(x, z, 50f, 30f, 32f, 6f);

        static void LoggingLayout(Field f)
        {
            AddPad(f, 0f, -122f, 16f);   // 0 출발
            AddPad(f, -92f, -22f, 26f);  // 1 오두막촌
            AddPad(f, 84f, -40f, 28f);   // 2 제재소
            AddPad(f, -78f, -88f, 10f);  // 3 감시탑 (언덕 위)
            AddPad(f, -20f, 64f, 22f);   // 4 레인저 초소
            AddPad(f, 96f, 88f, 20f);    // 5 목재 야적장 (언덕 위)
            AddPad(f, -96f, 104f, 16f);  // 6 착륙장
            AddPad(f, 44f, -96f, 10f);   // 7 전복 트럭
            if (_snow) AddPad(f, -122f, 64f, 7f); // 8 제단 공터 (모닥불 — 숲속)

            // 산길 (남 → 북, 굽이침, 전봇대)
            AddRoad(f, 3.2f, false, true, -4f, -160f, -2f, -122f, 8f, -90f, 26f, -58f, 22f, -18f, 4f, 20f, -8f, 45f, -12f, 62f, -26f, 88f, -30f, 120f, -24f, 160f);
            AddRoad(f, 2.8f, true, false, 22f, -18f, 50f, -28f, 84f, -30f, 118f, -26f, 160f, -30f);      // 제재소 벌목길 (동쪽 끝까지)
            AddRoad(f, 2.6f, true, false, 26f, -58f, 40f, -78f, 44f, -96f, 50f, -125f);                  // 남쪽 벌목길 (전복 트럭)
            AddRoad(f, 2.8f, true, false, 4f, 20f, -30f, 8f, -60f, -6f, -92f, -14f, -125f, -10f, -160f, -12f); // 오두막촌 길 (서쪽 끝까지)
            AddRoad(f, 2.2f, true, false, -92f, -22f, -90f, -50f, -82f, -72f, -78f, -83f);                // 감시탑 오솔길
            AddRoad(f, 2.8f, true, false, -12f, 62f, 20f, 70f, 60f, 80f, 96f, 84f);                       // 목재 야적장 길
            AddRoad(f, 2.6f, true, false, -26f, 88f, -60f, 100f, -84f, 103f);                              // 착륙장 길
        }

        static Vector3[] LoggingFlow() => new[]
        {
            G(0f, -122f), G(70f, -29f), G(42f, -87f), G(-60f, -6f), G(-82f, -72f), G(-12f, 62f), G(80f, 82f), G(-84f, 103f),
        };

        static readonly (float x, float z, float yaw, bool alarm)[] LoggingCars =
        {
            (-6f, -100f, 170f, false), (16f, -75f, 40f, false), (25f, -32f, 10f, false), (14f, 1f, 200f, true), (-3f, 38f, 165f, false),
            (-27f, 104f, 190f, false), (40f, -25f, 95f, false), (-42f, 4f, 100f, false), (112f, -28f, 80f, false),
        };

        // 숲 (x, z, 반지름, 그루) — FreeSpot 이 도로·거점을 비운다
        static readonly (float x, float z, float r, int n)[] LoggingForests =
        {
            (-120f, 62f, 28f, 46), (-50f, 30f, 22f, 32), (40f, 40f, 26f, 40), (122f, 32f, 22f, 32), (-40f, -62f, 24f, 36), (96f, -102f, 24f, 34),
            (-124f, -66f, 20f, 26), (2f, 102f, 22f, 30), (62f, 124f, 18f, 22), (-62f, 134f, 16f, 18), (128f, -72f, 16f, 18), (-24f, -36f, 14f, 16),
            (66f, -2f, 14f, 16), (-108f, 22f, 14f, 14),
        };

        static void LoggingMats()
        {
            _timber = Mat("F2_Timber", new Color(0.44f, 0.31f, 0.2f));
            _cabinRoof = Mat("F2_RoofGreen", new Color(0.17f, 0.23f, 0.17f), 0.25f);
            _logMat = Mat("F2_Log", new Color(0.36f, 0.26f, 0.17f));
            _logEnd = Mat("F2_LogEnd", new Color(0.66f, 0.53f, 0.34f));
            _rangerGreen = Mat("F2_Ranger", new Color(0.31f, 0.35f, 0.24f));
        }

        static void LoggingOutposts(Ctx c, Transform props, out MissionObjective a, out MissionObjective b, out MissionObjective cObj,
            out FinaleController extraction, out Transform lzMarker)
        {
            LoggingMats();
            a = Sawmill(c, props);
            b = RangerStation(c, props);
            cObj = FireLookout(c, props);
            LoggingCamp(c, props);
            LumberYard(c, props);
            LogTruckWreck(c, props);
            extraction = LandingZone(c, props, out lzMarker, new Vector3(-150f, 60f, 160f));
        }

        // 제재소 (목표 A: 전원 복구 → 패닉): 큰 작업장(톱 라인) + 통나무 더미 + 사무실 + 발전기
        static MissionObjective Sawmill(Ctx c, Transform props)
        {
            Pad p = _f.pads[2];
            float y = p.h;
            Vector2 o = p.c;
            Transform shed = House(props, "SawmillShed", new Vector3(o.x + 2f, y, o.y - 10f), 0f, 22f, 14f, 6.5f, _timber, _f.roofDark, 0f, 6f, 14f, false);
            Box(shed, "SawLine", new Vector3(-4f, 0.55f, -1f), new Vector3(1.4f, 0.9f, 10f), c.m.metal);
            Part(shed, PrimitiveType.Cylinder, "SawBlade", new Vector3(-4f, 1.3f, 1.5f), new Vector3(1.7f, 0.02f, 1.7f), _f.steel, Quaternion.Euler(0f, 0f, 90f));
            Part(shed, PrimitiveType.Cylinder, "LogOnLine", new Vector3(-4f, 1.3f, -2.5f), new Vector3(0.6f, 2.6f, 0.6f), _logMat, Quaternion.Euler(90f, 0f, 0f));
            Box(shed, "Planks", new Vector3(4.5f, 0.45f, -3.5f), new Vector3(3f, 0.7f, 4f), _f.wood);
            Box(shed, "Planks", new Vector3(7.5f, 0.35f, 1.5f), new Vector3(2.4f, 0.5f, 3.5f), _f.wood);
            LocalTable(shed, c.m, new Vector3(6.5f, 0.1f, -5.2f), 0f, c.db.fireAxe, c.db.pumpShotgun);
            LocalAmmo(shed, c.m, new Vector3(-8.5f, 0.1f, -5f));
            Reverb(c, "Sawmill", shed.TransformPoint(new Vector3(0f, 3f, 0f)), 6f, 12f, AudioReverbPreset.Hangar);
            PointLight(props, "SawmillLight", shed.TransformPoint(new Vector3(0f, 5.5f, 0f)), new Color(1f, 0.85f, 0.6f), 14f, 1.4f, true);

            LogPile(props, G(o.x - 18f, o.y - 6f), 0f, 8f, 3, 6, _logMat, _logEnd);
            LogPile(props, G(o.x + 24f, o.y - 12f), 0f, 7f, 3, 5, _logMat, _logEnd);
            LogPile(props, G(o.x - 6f, o.y - 25f), 90f, 9f, 4, 7, _logMat, _logEnd);
            Truck(props, c.m, G(o.x - 9f, o.y + 2f), 80f, _logMat);

            Transform office = House(props, "SawmillOffice", new Vector3(o.x + 16f, y, o.y - 22f), -90f, 7f, 6f, 3f, _timber, _cabinRoof);
            LocalItems(office, c.m, new Vector3(-2f, 0.1f, -1.6f), 0f, ItemType.Pills, ItemType.Medkit);

            // 발전기 (작업장 동쪽) + 투광등 (작동하면 켜짐)
            Vector3 gen = new Vector3(o.x + 17f, y, o.y - 4f);
            Transform g = Root(props, "Generator", gen, -90f);
            Box(g, "Body", new Vector3(0f, 0.6f, 0f), new Vector3(1.6f, 1.1f, 1.1f), Mat("F_GenYellow", new Color(0.7f, 0.55f, 0.12f), 0.35f, 0.3f));
            Box(g, "Engine", new Vector3(0.2f, 1.35f, 0f), new Vector3(0.9f, 0.4f, 0.8f), c.m.metal);
            Part(g, PrimitiveType.Cylinder, "Exhaust", new Vector3(-0.6f, 1.6f, 0.3f), new Vector3(0.12f, 0.35f, 0.12f), c.m.metal);
            MissionObjective obj = Objective(c, "Objective_A_SawmillPower", gen + new Vector3(-1.6f, 0f, 0f), 90f,
                "제재소 전원 복구", "제재소", "발전기 시동 (홀드)", MissionObjective.Kind.Hold, 4f, "제재소 전원 복구");
            obj.panicWaves = 3;
            var active = new GameObject("SawmillActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = gen + Vector3.up * 1.2f;
            Ambient(active, _sounds.shutterMotor);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 post = shed.TransformPoint(new Vector3(s * 6f, 0.1f, 8.6f));
                Box(props, "FloodPole", post + Vector3.up * 2.5f, new Vector3(0.18f, 5f, 0.18f), c.m.pole);
                var lightGo = new GameObject("Floodlight");
                lightGo.transform.SetParent(active.transform, false);
                lightGo.transform.position = post + new Vector3(0f, 5.1f, 0.4f);
                Part(lightGo.transform, PrimitiveType.Cube, "Head", Vector3.zero, new Vector3(0.6f, 0.35f, 0.25f), c.m.windowLit);
                var l = lightGo.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = 22f;
                l.intensity = 3.5f;
                l.color = new Color(1f, 0.92f, 0.75f);
            }
            // 톱이 도는 소리·빛 (작업장 안)
            var sawLight = new GameObject("SawLamp");
            sawLight.transform.SetParent(active.transform, false);
            sawLight.transform.position = shed.TransformPoint(new Vector3(-4f, 3f, 0f));
            var sl = sawLight.AddComponent<Light>();
            sl.type = LightType.Point;
            sl.range = 10f;
            sl.intensity = 2.5f;
            sl.color = new Color(1f, 0.8f, 0.55f);
            obj.activeVisual = active;
            active.SetActive(false);
            Hint(c.events, gen + Vector3.up * 1.5f, new Vector3(16f, 4f, 16f), "제재소 발전기: 켜는 순간 톱 소리가 호드를 부른다 · 준비하고 켜라");
            Nest(c, new Vector3(o.x, y, o.y - 10f), 10, 16f, SpecialType.Boomer);
            return obj;
        }

        // 레인저 초소 (목표 B: 구조 신호 송출 = 방어 45초): 통나무 산장(무전실) + 차고 + 무전 철탑 + 국기 게양대
        static MissionObjective RangerStation(Ctx c, Transform props)
        {
            Pad p = _f.pads[4];
            float y = p.h;
            Vector2 o = p.c;
            Transform lodge = House(props, "RangerLodge", new Vector3(o.x - 10f, y, o.y + 2f), 90f, 12f, 10f, 3.4f, _rangerGreen, _f.roofDark, 0f, 1.6f, 30f);
            Box(lodge, "Bunk", new Vector3(-4.6f, 0.45f, 2f), new Vector3(2f, 0.7f, 0.9f), _f.wood);
            Box(lodge, "Bunk", new Vector3(4.6f, 0.45f, 2f), new Vector3(2f, 0.7f, 0.9f), _f.wood);
            Box(lodge, "Table", new Vector3(-3f, 0.45f, -1f), new Vector3(1.8f, 0.8f, 1f), _f.wood);
            Box(lodge, "RadioDesk", new Vector3(0f, 0.55f, -4.2f), new Vector3(2.6f, 0.9f, 0.9f), _f.wood);
            Part(lodge, PrimitiveType.Cube, "RadioRack", new Vector3(0.5f, 1.3f, -4.3f), new Vector3(0.8f, 0.55f, 0.5f), c.m.metal);
            Part(lodge, PrimitiveType.Cube, "RadioFace", new Vector3(0.5f, 1.3f, -4.03f), new Vector3(0.7f, 0.35f, 0.04f), c.m.windowLit);
            LocalTable(lodge, c.m, new Vector3(4.2f, 0.1f, -3.4f), 0f, c.db.huntingRifle, c.db.assaultRifle);
            LocalItems(lodge, c.m, new Vector3(-4.4f, 0.1f, -3.4f), 0f, ItemType.Medkit, ItemType.Pills);
            Reverb(c, "RangerLodge", lodge.TransformPoint(new Vector3(0f, 2f, 0f)), 4f, 8f, AudioReverbPreset.Room);
            PointLight(props, "LodgeLight", lodge.TransformPoint(new Vector3(0f, 3f, -1f)), new Color(1f, 0.82f, 0.6f), 10f, 1.5f, true);

            Transform garage = House(props, "RangerGarage", new Vector3(o.x - 8f, y, o.y - 14f), 90f, 8f, 7f, 3.2f, _rangerGreen, _f.roofDark, 0f, 3f, 12f, false);
            LocalAmmo(garage, c.m, new Vector3(-2.6f, 0.1f, -2f));
            Car(props, c.m, G(o.x + 16f, o.y - 10f), 20f);
            // 무전 철탑 (산장 뒤) — 업로드 중에 꼭대기 등이 깜빡인다
            Vector3 mastPos = G(o.x - 20f, o.y - 4f);
            Transform mast = Root(props, "RadioMast", mastPos, 0f);
            for (int i = 0; i < 4; i++)
                Box(mast, "MastLeg", new Vector3(i % 2 == 0 ? -0.5f : 0.5f, 8f, i < 2 ? -0.5f : 0.5f), new Vector3(0.14f, 16f, 0.14f), _f.steel);
            for (float yy = 2f; yy < 16f; yy += 2.5f)
                Part(mast, PrimitiveType.Cube, "MastBrace", new Vector3(0f, yy, 0f), new Vector3(1.15f, 0.07f, 1.15f), _f.steel);
            Box(props, "FlagPole", G(o.x - 1f, o.y - 7f) + Vector3.up * 3.5f, new Vector3(0.12f, 7f, 0.12f), c.m.pole);
            Part(props, PrimitiveType.Cube, "Flag", G(o.x - 1f, o.y - 7f) + new Vector3(0.75f, 6.4f, 0f), new Vector3(1.4f, 0.9f, 0.03f), _rangerGreen);

            Vector3 devicePos = lodge.TransformPoint(new Vector3(0f, 0.1f, -3.3f));
            MissionObjective obj = Objective(c, "Objective_B_RangerRadio", devicePos, lodge.eulerAngles.y + 180f,
                "레인저 초소 구조 신호 송출", "레인저 초소", "구조 신호 송출 시작 (홀드)", MissionObjective.Kind.Defend, 3f, "구조 신호 송출 완료");
            obj.defendDuration = 45f;
            obj.defendRadius = 16f;
            obj.startMessage = "송출 시작! 끝날 때까지 레인저 초소를 지켜라!";
            var active = new GameObject("RangerActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = mastPos + Vector3.up * 16.4f;
            Beacon(active.transform, active.transform.position, new Color(1f, 0.15f, 0.1f), 18f);
            Ambient(active, _sounds.lampBuzz);
            obj.activeVisual = active;
            active.SetActive(false);
            Hint(c.events, lodge.TransformPoint(new Vector3(0f, 2f, 0f)), new Vector3(16f, 4f, 16f), "구조 신호 송출: 시작하면 끝날 때까지 근처(16m)를 지켜야 한다");
            Nest(c, new Vector3(o.x, y, o.y), 12, 20f, SpecialType.Hunter);
            return obj;
        }

        // 산불 감시탑 (목표 C: 중계기 정렬, 긴 홀드): 언덕 위 높은 감시탑 + 제어함
        static MissionObjective FireLookout(Ctx c, Transform props)
        {
            Vector3 o = PadCenter(3);
            Transform t = LegTower(props, "FireLookout", o, 25f, 13f, 2f, _timber, _timber, _cabinRoof);
            Part(t, PrimitiveType.Cube, "Antenna", new Vector3(1.6f, 18.5f, 1.6f), new Vector3(0.08f, 5f, 0.08f), c.m.metal);
            Box(t, "ControlBox", new Vector3(0f, 0.8f, 3.4f), new Vector3(1f, 1.4f, 0.6f), c.m.metal);
            Part(t, PrimitiveType.Cube, "ControlPanel", new Vector3(0f, 1f, 3.72f), new Vector3(0.7f, 0.5f, 0.04f), c.m.windowLit);
            MissionObjective obj = Objective(c, "Objective_C_Lookout", t.TransformPoint(new Vector3(0f, 0f, 4.6f)), t.eulerAngles.y + 180f,
                "산불 감시탑 중계기 정렬", "감시탑", "중계기 정렬 (홀드)", MissionObjective.Kind.Hold, 8f, "중계기 정렬 완료");
            obj.panicWaves = 0;
            var active = new GameObject("LookoutActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = t.TransformPoint(new Vector3(1.6f, 21.2f, 1.6f));
            Beacon(active.transform, active.transform.position, new Color(1f, 0.2f, 0.1f), 20f);
            obj.activeVisual = active;
            active.SetActive(false);
            LocalAmmo(t, c.m, new Vector3(-3.6f, 0f, 3f));
            LocalItems(t, c.m, new Vector3(3.8f, 0f, 2.4f), 90f, ItemType.Pills);
            Hint(c.events, o + Vector3.up * 2f, new Vector3(16f, 6f, 16f), "중계기 정렬: 8초 동안 손을 못 쓴다 · 팀원이 엄호하게 하라");
            for (int i = 0; i < 10; i++)
            {
                float ang = i / 10f * Mathf.PI * 2f + Rand(-0.2f, 0.2f), r = Rand(14f, 30f);
                Rock(props, o.x + Mathf.Cos(ang) * r, o.z + Mathf.Sin(ang) * r, Rand(1.2f, 2.8f));
            }
            Nest(c, o, 8, 18f, SpecialType.Smoker);
            return obj;
        }

        // 벌목 캠프 오두막촌 (중립 생존자): 오두막 6채 + 식당 + 모닥불
        static void LoggingCamp(Ctx c, Transform props)
        {
            Pad p = _f.pads[1];
            float y = p.h;
            Vector2 o = p.c;
            (float dx, float dz, float yaw)[] cabins =
            {
                (-24f, -12f, 0f), (-11f, -12f, 0f), (10f, -12f, 0f), (22f, -12f, 0f), (-22f, 24f, 180f), (18f, 20f, 180f),
            };
            var roots = new System.Collections.Generic.List<Transform>();
            for (int i = 0; i < cabins.Length; i++)
            {
                (float dx, float dz, float yaw) = cabins[i];
                Transform h = House(props, $"Cabin{i}", new Vector3(o.x + dx, y, o.y + dz), yaw, Rand(6f, 7f), 6f, 2.8f, _timber, _cabinRoof, Rand(-1f, 1f), 1.2f, 38f);
                roots.Add(h);
                Box(props, "Woodpile", h.TransformPoint(new Vector3(3.9f, 0.45f, 0f)), new Vector3(0.9f, 0.9f, 2.4f), _logMat, h.eulerAngles.y);
            }
            Transform mess = House(props, "MessHall", new Vector3(o.x - 2f, y, o.y + 26f), 180f, 12f, 8f, 3.2f, _timber, _f.roofDark, 1.5f, 1.8f, 30f);
            Box(mess, "MessTable", new Vector3(-2f, 0.45f, 0f), new Vector3(4f, 0.8f, 1.2f), _f.wood);
            LocalItems(mess, c.m, new Vector3(3.6f, 0.1f, -2.6f), 0f, ItemType.Pills, ItemType.Pills);
            LocalItems(roots[1], c.m, new Vector3(-2f, 0.1f, -1.6f), 0f, ItemType.Medkit);
            LocalTable(roots[2], c.m, new Vector3(1.8f, 0.1f, -1.6f), 0f, c.db.machete, c.db.smg);
            LocalAmmo(roots[4], c.m, new Vector3(-1.8f, 0.1f, -1.6f));
            // 열쇠 기믹: 서쪽 끝 오두막은 노란 열쇠로 잠김 (열쇠 = 전복된 운반 트럭 옆) — 안에 헌팅 라이플·구급상자
            LockHouse(c, roots[0], KeyCatalog.Yellow, c.m.metal);
            LocalTable(roots[0], c.m, new Vector3(1.8f, 0.1f, -1.6f), 0f, c.db.huntingRifle);
            LocalItems(roots[0], c.m, new Vector3(-2f, 0.1f, -1.6f), 0f, new[] { ItemType.Medkit, ItemType.Pills }, ThrowableType.Molotov);
            // 드럼통 불·벤치 (모닥불 = 이 자리에 기지를 지어서 치운다)
            if (!_snow)
            {
                FireBarrel(props, c.m, G(o.x + 8f, o.y - 2f));
                for (int s = -1; s <= 1; s += 2)
                    Box(props, "Bench", G(o.x + 8f + s * 2.6f, o.y - 2f) + Vector3.up * 0.25f, new Vector3(0.4f, 0.5f, 2.4f), _logMat);
            }
            Lamp(props, c.m, G(o.x + 8f, o.y + 6f), true);
            Camp(c, G(o.x - 4f, o.y - 2f), HumanFaction.Neutral, 3, 7f, c.db.smg, c.db.pistol, c.db.pumpShotgun);
            Hint(c.events, G(o.x, o.y) + Vector3.up * 2f, new Vector3(44f, 8f, 44f), "벌목 캠프의 생존자들은 중립이다 · 쏘지 않으면 공격하지 않는다 (맞히면 무리 전체가 적이 된다)");
        }

        // 목재 야적장 (북동 언덕): 약탈자 캠프 + 좋은 장비
        static void LumberYard(Ctx c, Transform props)
        {
            Pad p = _f.pads[5];
            float y = p.h;
            Vector2 o = p.c;
            Transform office = House(props, "YardOffice", new Vector3(o.x + 6f, y, o.y + 8f), 180f, 9f, 5f, 3f, c.m.beige, _f.roofDark, 0f, 1.4f, 6f);
            LocalTable(office, c.m, new Vector3(-2.6f, 0.1f, -1f), 0f, c.db.assaultRifle, c.db.huntingRifle);
            LocalItems(office, c.m, new Vector3(2.6f, 0.1f, -1f), 0f, ItemType.Medkit, ItemType.Medkit);
            LocalAmmo(office, c.m, new Vector3(0f, 0.1f, -1.6f));
            Transform gearRoot = Root(props, "YardGear", G(o.x - 6f, o.y + 6f), 0f);
            GearTable(gearRoot, c.m, Vector3.zero, c.db, "Armor_Heavy", "Armor_Plate", "Belt_Ammo", "Backpack_Ammo", "Backpack_Weapon");
            LogPile(props, G(o.x - 12f, o.y - 8f), 0f, 10f, 4, 7, _logMat, _logEnd);
            LogPile(props, G(o.x + 8f, o.y - 12f), 90f, 10f, 3, 6, _logMat, _logEnd);
            LogPile(props, G(o.x + 15f, o.y + 2f), 0f, 8f, 3, 5, _logMat, _logEnd);
            Truck(props, c.m, G(o.x - 2f, o.y - 2f), 30f, _logMat);
            Sandbags(props, G(o.x - 14f, o.y + 4f), 90f, 5f);
            Lamp(props, c.m, G(o.x, o.y + 2f), true, true);
            Camp(c, G(o.x, o.y), HumanFaction.Hostile, 4, 8f, c.db.assaultRifle, c.db.smg, c.db.pumpShotgun, c.db.huntingRifle);
            Hint(c.events, G(o.x - 24f, o.y - 4f) + Vector3.up * 2f, new Vector3(18f, 8f, 30f), "목재 야적장에 약탈자들이 진을 쳤다 · 보면 바로 쏜다");
        }

        // 전복된 운반 트럭 (남쪽 벌목길 옆): 넘어진 트럭 + 쏟아진 통나무 + 불 + 보급
        static void LogTruckWreck(Ctx c, Transform props)
        {
            Vector3 o = PadCenter(7);
            Transform w = Root(props, "LogTruckWreck", G(o.x + 7f, o.z + 1f), 160f);
            RolledBox(w, "Cab", new Vector3(0f, 1.2f, 4.4f), new Vector3(2.4f, 2.3f, 2.4f), c.m.carRed, 0f, 0f, 78f);
            RolledBox(w, "Trailer", new Vector3(0f, 0.9f, -1.6f), new Vector3(2.5f, 1.4f, 8.5f), c.m.rust, 0f, 0f, 82f);
            for (int i = 0; i < 7; i++)
                Part(w, PrimitiveType.Cylinder, "SpilledLog", new Vector3(Rand(-5f, -2f), 0.3f, Rand(-5f, 3f)), new Vector3(0.55f, Rand(2.5f, 4f), 0.55f), _logMat,
                    Quaternion.Euler(90f, Rand(-40f, 40f), 0f));
            LogPile(w, w.TransformPoint(new Vector3(-4f, 0f, -6f)), 160f + 70f, 6f, 2, 4, _logMat, _logEnd);
            FireBarrel(props, c.m, w.TransformPoint(new Vector3(2.5f, 0f, 6f)));
            LocalTable(w, c.m, new Vector3(3.4f, 0f, -3.4f), 90f, c.db.pumpShotgun);
            LocalItems(w, c.m, new Vector3(3.2f, 0f, 1.6f), 0f, ItemType.Medkit);
            KeyFactory.PlaceKey(w, KeyCatalog.Yellow, new Vector3(2.6f, 0.02f, -0.8f), 40f); // 오두막촌 서쪽 오두막 열쇠
            Nest(c, o, 6, 10f);
        }

        // 그루터기 (벌목한 비탈 — 장식, 콜라이더 없음)
        static void LoggingStumps(Transform parent)
        {
            (float x, float z, float r, int n)[] cuts = { (118f, -62f, 20f, 26), (60f, 108f, 16f, 18), (-50f, -100f, 16f, 16), (30f, -40f, 12f, 12) };
            foreach (var cut in cuts)
                for (int i = 0, placed = 0; i < cut.n * 4 && placed < cut.n; i++)
                {
                    Vector2 q = Random2(cut.r);
                    float x = cut.x + q.x, z = cut.z + q.y;
                    if (!FreeSpot(x, z, 1.5f)) continue;
                    float s = Rand(0.4f, 0.7f);
                    Part(parent, PrimitiveType.Cylinder, "Stump", G(x, z, 0.12f), new Vector3(s, 0.2f, s), _f.trunk).isStatic = true;
                    placed++;
                }
        }

        static void LoggingSpawnZones()
        {
            FieldGridZones(new Vector2(0f, -122f), new Vector2(-96f, 104f), (new Vector2(-92f, -22f), 32f), (new Vector2(96f, 88f), 32f));
        }

        static void LoggingPatrols()
        {
            Transform root = PatrolRoot();
            GameDatabase db = GameDatabase.I;
            AddPatrol(root, "좀비 정찰대_벌목 도로", PatrolKind.Zombies, 10, false, 0.9f, 3.5f, 0.35f, null,
                -60f, -6f, -30f, 8f, 4f, 20f, 22f, -18f, 50f, -28f);
            AddPatrol(root, "좀비 정찰대_남쪽 숲길", PatrolKind.Zombies, 8, true, 0.9f, 3f, 0f, null,
                26f, -58f, 42f, -87f, 70f, -72f, 60f, -48f);
            AddPatrol(root, "약탈자 정찰대_동쪽 능선", PatrolKind.Hostile, 3, false, 1.3f, 2.5f, 0f,
                db != null ? new[] { db.assaultRifle, db.smg, db.pumpShotgun } : null,
                88f, 83f, 60f, 80f, 20f, 70f);
            AddPatrol(root, "중립 정찰대_서쪽 오솔길", PatrolKind.Neutral, 3, true, 1.3f, 2.5f, 0.2f,
                db != null ? new[] { db.smg, db.pistol, db.huntingRifle } : null,
                -92f, -12f, -90f, -50f, -62f, -46f, -42f, -22f);
        }
    }
}
