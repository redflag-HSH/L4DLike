using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 오픈 필드 맵 3 "사막 정유 기지" (2026-11-06): 뜨겁고 뿌연 늦은 오후, 모래 물결 + 가파른 탁상지(메사, 엄폐물·절벽).
    //   좌표: 플레이 영역 ±140m, 남쪽 끝(0,-122)에서 출발 — 남북·동서 고속도로가 트럭 휴게소(가운데)에서 만난다.
    //   거점: 출발(S) · 트럭 휴게소 모텔·식당·주유소(가운데, 중립 생존자) · 정유 시설(E, 목표 A 압력 밸브 → 패닉) · 유전 펌프잭(SW, 목표 C 비상 차단 8초)
    //         · 비행장 격납고(NW, 목표 B 관제 무전 = 방어 45초) · 고철 야적장(SE, 약탈자 + 좋은 장비) · 추락 수송기(W) · 헬기 착륙장(N, 탈출)
    //   패드 순서(_f.pads): 0 출발 · 1 휴게소 · 2 정유 시설 · 3 유전 · 4 비행장 · 5 고철 야적장 · 6 착륙장 · 7 추락 수송기
    public static partial class CampaignBuilder
    {
        static Material _adobe, _sheetMetal, _tankWhite, _pipeYellow, _neon, _flame;

        // 탁상지 (x, z, 반지름, 높이) — 도로·거점에서 반지름 + 25m 넘게 떨어뜨렸다 (평평하게 다듬는 범위 밖)
        static readonly (float x, float z, float r, float h)[] Mesas =
        {
            (50f, -30f, 14f, 8f), (-38f, 40f, 15f, 9f), (125f, -30f, 18f, 10f), (-45f, -108f, 14f, 8f), (60f, 108f, 16f, 10f),
        };

        static void DesertLighting()
        {
            // 뜨거운 늦은 오후 (주황빛 해, 모래 먼지 안개)
            Lighting(new Color(1f, 0.86f, 0.66f), 1.45f, new Vector3(34f, 62f, 0f),
                new Color(0.62f, 0.6f, 0.55f), new Color(0.55f, 0.48f, 0.38f), new Color(0.26f, 0.2f, 0.14f), new Color(0.73f, 0.63f, 0.5f), 0.0088f);
        }

        static float DesertRelief(float x, float z)
        {
            // 모래 물결 (긴 사선 둔덕, 잡음으로 휘게) + 완만한 기복 + 탁상지
            float dunes = 1.3f * Mathf.Sin((x * 0.55f + z * 0.83f) / 11f + 3f * Fbm(x, z, 60f, 2, 120f, 40f));
            float h = 5f + 2.6f * Fbm(x, z, 95f, 3) + dunes;
            foreach (var m in Mesas) h += Mesa(x, z, m.x, m.z, m.r, m.h);
            return h;
        }

        static void DesertLayout(Field f)
        {
            AddPad(f, 0f, -122f, 16f);   // 0 출발
            AddPad(f, 8f, 10f, 30f);     // 1 트럭 휴게소 (교차로)
            AddPad(f, 88f, 42f, 36f);    // 2 정유 시설
            AddPad(f, -86f, -56f, 30f);  // 3 유전
            AddPad(f, -82f, 66f, 26f);   // 4 비행장 격납고
            AddPad(f, 86f, -86f, 24f);   // 5 고철 야적장
            AddPad(f, -14f, 120f, 16f);  // 6 착륙장
            AddPad(f, -124f, 30f, 14f);  // 7 추락 수송기

            AddRoad(f, 4f, false, true, -2f, -160f, 0f, -122f, 4f, -60f, 8f, 10f, 6f, 70f, 8f, 104f, 12f, 160f);            // 남북 고속도로
            AddRoad(f, 3.6f, false, true, -160f, 6f, -80f, 6f, -40f, 7f, 8f, 10f, 48f, 12f, 80f, 14f, 160f, 18f);          // 동서 고속도로
            AddRoad(f, 7f, false, false, -136f, 92f, -40f, 92f);                                                          // 활주로
            AddRoad(f, 3f, true, false, 80f, 14f, 86f, 26f);                                                              // 정유 시설 진입로
            AddRoad(f, 2.8f, true, false, -80f, 6f, -84f, -24f, -86f, -56f, -96f, -100f, -110f, -130f);                   // 유전 길
            AddRoad(f, 2.8f, true, false, -80f, 6f, -82f, 40f, -82f, 52f);                                                // 비행장 길
            AddRoad(f, 2.8f, true, false, 4f, -60f, 44f, -72f, 80f, -84f);                                                // 고철 야적장 길
            AddRoad(f, 2.6f, true, false, 8f, 112f, -6f, 118f);                                                           // 착륙장 길
        }

        static Vector3[] DesertFlow() => new[]
        {
            G(0f, -122f), G(86f, 26f), G(-84f, -30f), G(-82f, 48f), G(60f, -79f), G(-30f, 7f), G(-6f, 118f), G(-110f, 6f),
        };

        static readonly (float x, float z, float yaw, bool alarm)[] DesertCars =
        {
            (2f, -92f, 175f, false), (5f, -40f, 10f, false), (7f, 42f, 172f, false), (-60f, 4f, 92f, true), (54f, 13f, 88f, false),
            (120f, 17f, 95f, false), (-132f, 5f, 265f, false), (11f, 140f, 10f, false), (-40f, 9f, 270f, false),
        };

        static void DesertMats()
        {
            _adobe = Mat("F3_Adobe", new Color(0.7f, 0.58f, 0.44f));
            _sheetMetal = Mat("F3_SheetMetal", new Color(0.55f, 0.56f, 0.55f), 0.4f, 0.5f);
            _tankWhite = Mat("F3_TankWhite", new Color(0.82f, 0.8f, 0.74f), 0.3f, 0.2f);
            _pipeYellow = Mat("F3_PipeYellow", new Color(0.75f, 0.6f, 0.15f), 0.35f, 0.4f);
            _neon = Mat("F3_Neon", new Color(0.9f, 0.25f, 0.4f), 0.5f, 0f, new Color(2.5f, 0.6f, 1f));
            _flame = Mat("F3_Flame", new Color(1f, 0.5f, 0.1f), 0.5f, 0f, new Color(6f, 2.5f, 0.4f));
        }

        static void DesertOutposts(Ctx c, Transform props, out MissionObjective a, out MissionObjective b, out MissionObjective cObj,
            out FinaleController extraction, out Transform lzMarker)
        {
            DesertMats();
            a = Refinery(c, props);
            b = Airfield(c, props);
            cObj = OilField(c, props);
            TruckStop(c, props);
            ScrapYard(c, props);
            PlaneCrash(c, props);
            extraction = LandingZone(c, props, out lzMarker, new Vector3(130f, 70f, 170f));
        }

        // 정유 시설 (목표 A: 압력 밸브 개방 → 패닉): 저장 탱크 4 · 증류탑 2 · 파이프 랙 · 제어동 · 플레어 굴뚝
        static MissionObjective Refinery(Ctx c, Transform props)
        {
            Pad p = _f.pads[2];
            float y = p.h;
            Vector2 o = p.c;
            Vector3 P(float dx, float dz, float up = 0f) => new Vector3(o.x + dx, y + up, o.y + dz);
            foreach ((float dx, float dz) in new[] { (-22f, 20f), (-8f, 24f), (22f, 22f), (26f, 0f) })
            {
                Cyl(props, "StorageTank", P(dx, dz, 4f), new Vector3(10f, 4f, 10f), _tankWhite);
                Part(props, PrimitiveType.Cylinder, "TankBand", P(dx, dz, 6.5f), new Vector3(10.1f, 0.15f, 10.1f), _pipeYellow);
                Part(props, PrimitiveType.Cube, "TankLadder", P(dx, dz - 5.05f, 4f), new Vector3(0.5f, 8f, 0.08f), c.m.metal);
            }
            // 증류탑 (가는 원기둥 + 층마다 발판)
            foreach ((float dx, float dz, float r, float h) in new[] { (6f, 8f, 2.6f, 18f), (12f, 12f, 2f, 14f) })
            {
                Cyl(props, "Column", P(dx, dz, h * 0.5f), new Vector3(r, h * 0.5f, r), _sheetMetal);
                for (float yy = 4f; yy < h; yy += 4f)
                    Part(props, PrimitiveType.Cylinder, "ColumnDeck", P(dx, dz, yy), new Vector3(r + 1.2f, 0.06f, r + 1.2f), c.m.metal);
                Part(props, PrimitiveType.Cylinder, "ColumnCap", P(dx, dz, h + 0.4f), new Vector3(r * 0.6f, 0.4f, r * 0.6f), _sheetMetal);
            }
            // 파이프 랙 (높이 4.6m — 아래로 지나갈 수 있다)
            for (float x = -22f; x <= 20f; x += 7f)
            for (int s = -1; s <= 1; s += 2)
                Box(props, "RackPost", P(x, -2f + s * 2f, 2.3f), new Vector3(0.3f, 4.6f, 0.3f), _pipeYellow);
            Part(props, PrimitiveType.Cube, "RackBeam", P(-1f, -4f, 4.6f), new Vector3(44f, 0.25f, 0.3f), _pipeYellow);
            Part(props, PrimitiveType.Cube, "RackBeam", P(-1f, 0f, 4.6f), new Vector3(44f, 0.25f, 0.3f), _pipeYellow);
            for (int i = 0; i < 3; i++)
                Part(props, PrimitiveType.Cylinder, "Pipe", P(-1f, -3f + i * 1.1f, 5f), new Vector3(0.45f, 22f, 0.45f), i == 1 ? _tankWhite : c.m.metal, Quaternion.Euler(0f, 0f, 90f));

            Transform ctrl = House(props, "ControlRoom", P(-16f, -14f), 0f, 12f, 8f, 3.6f, c.m.concrete, _f.roofDark, 2f, 1.6f, 6f);
            Box(ctrl, "Console", new Vector3(-3f, 0.55f, -3.2f), new Vector3(4f, 0.9f, 0.8f), c.m.metal);
            Part(ctrl, PrimitiveType.Cube, "Screens", new Vector3(-3f, 1.4f, -3.5f), new Vector3(3.6f, 0.6f, 0.05f), c.m.windowLit);
            LocalItems(ctrl, c.m, new Vector3(3.6f, 0.1f, -2.6f), 0f, ItemType.Medkit);
            LocalTable(ctrl, c.m, new Vector3(-3.6f, 0.1f, 1.6f), 0f, c.db.assaultRifle);
            LocalAmmo(ctrl, c.m, new Vector3(4f, 0.1f, 1.8f));
            PointLight(props, "ControlLight", ctrl.TransformPoint(new Vector3(0f, 3f, 0f)), new Color(0.85f, 0.95f, 1f), 9f, 1.4f, true, true);

            // 플레어 굴뚝 (늘 타오름)
            Vector3 flare = P(28f, -20f);
            Cyl(props, "FlareStack", flare + Vector3.up * 11f, new Vector3(1f, 11f, 1f), _sheetMetal);
            Part(props, PrimitiveType.Sphere, "FlareFlame", flare + Vector3.up * 23f, new Vector3(1.6f, 2.6f, 1.6f), _flame);
            Light fl = PointLight(props, "FlareLight", flare + Vector3.up * 23.5f, new Color(1f, 0.6f, 0.25f), 30f, 3f, true);
            fl.shadows = LightShadows.None;
            Truck(props, c.m, P(-26f, -6f), 0f, _tankWhite);
            Container(props, c.m, G(o.x - 28f, o.y + 6f), 90f, false);
            for (int i = 0; i < 6; i++)
                Box(props, "Drum", P(-10f + (i % 3) * 0.75f, -7f + (i / 3) * 0.75f, 0.45f), new Vector3(0.6f, 0.9f, 0.6f), c.m.barrel);

            // 압력 밸브 다발 (목표 A) + 투광등
            Vector3 man = P(4f, -12f);
            Transform mf = Root(props, "ValveManifold", man, 0f);
            Box(mf, "Manifold", new Vector3(0f, 0.6f, 0f), new Vector3(3.2f, 1f, 0.9f), _pipeYellow);
            for (int i = -1; i <= 1; i++)
            {
                Part(mf, PrimitiveType.Cylinder, "Riser", new Vector3(i * 1.1f, 1.5f, 0f), new Vector3(0.25f, 0.5f, 0.25f), c.m.metal);
                Part(mf, PrimitiveType.Cylinder, "Wheel", new Vector3(i * 1.1f, 2.05f, 0f), new Vector3(0.55f, 0.03f, 0.55f), c.m.carRed);
            }
            MissionObjective obj = Objective(c, "Objective_A_Valve", man + new Vector3(0f, 0f, -1.6f), 0f,
                "정유 시설 압력 밸브 개방", "정유 시설", "압력 밸브 개방 (홀드)", MissionObjective.Kind.Hold, 4f, "압력 밸브 개방");
            obj.panicWaves = 3;
            var active = new GameObject("RefineryActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = man + Vector3.up * 1.2f;
            Ambient(active, _sounds.shutterMotor);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 post = man + new Vector3(s * 7f, 0f, 3f);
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
            obj.activeVisual = active;
            active.SetActive(false);
            Hint(c.events, man + Vector3.up * 1.5f, new Vector3(16f, 4f, 16f), "압력 밸브: 여는 순간 굉음이 호드를 부른다 · 준비하고 열어라");
            Nest(c, P(0f, 4f), 10, 18f, SpecialType.Boomer);
            return obj;
        }

        // 비행장 (목표 B: 관제 무전 = 방어 45초): 큰 격납고(경비행기·무전 책상) + 관제탑 + 활주로 표시 + 급유차
        static MissionObjective Airfield(Ctx c, Transform props)
        {
            Pad p = _f.pads[4];
            float y = p.h;
            Vector2 o = p.c;
            Transform hangar = House(props, "Hangar", new Vector3(o.x, y, o.y + 2f), 0f, 24f, 18f, 8f, _sheetMetal, _f.roofDark, 0f, 12f, 12f, false);
            // 경비행기 (동체·날개 = 엄폐물)
            Box(hangar, "PlaneBody", new Vector3(-4f, 1.2f, 0f), new Vector3(1.6f, 1.6f, 8f), _f.whitePaint);
            Box(hangar, "PlaneWing", new Vector3(-4f, 1.7f, 1f), new Vector3(10f, 0.18f, 1.7f), _f.whitePaint);
            Part(hangar, PrimitiveType.Cube, "PlaneTail", new Vector3(-4f, 2.4f, -3.6f), new Vector3(0.15f, 1.6f, 1.2f), c.m.carRed);
            Part(hangar, PrimitiveType.Cube, "PlaneStab", new Vector3(-4f, 1.5f, -3.7f), new Vector3(3.4f, 0.12f, 0.9f), _f.whitePaint);
            Part(hangar, PrimitiveType.Cylinder, "Prop", new Vector3(-4f, 1.2f, 4.1f), new Vector3(1.9f, 0.03f, 0.15f), c.m.metal, Quaternion.Euler(90f, 0f, 0f));
            // 무전 책상 (뒤 오른쪽 구석)
            Box(hangar, "RadioDesk", new Vector3(8f, 0.55f, -8f), new Vector3(2.6f, 0.9f, 0.9f), c.m.metal);
            Part(hangar, PrimitiveType.Cube, "RadioRack", new Vector3(8.5f, 1.3f, -8.1f), new Vector3(0.8f, 0.55f, 0.5f), c.m.metal);
            Part(hangar, PrimitiveType.Cube, "RadioFace", new Vector3(8.5f, 1.3f, -7.83f), new Vector3(0.7f, 0.35f, 0.04f), c.m.windowLit);
            Box(hangar, "Toolbench", new Vector3(-10f, 0.5f, -7.6f), new Vector3(2.4f, 0.9f, 0.9f), _f.wood);
            LocalTable(hangar, c.m, new Vector3(-9.5f, 0.1f, -4f), 0f, c.db.huntingRifle, c.db.smg);
            LocalItems(hangar, c.m, new Vector3(9.5f, 0.1f, 3f), 0f, ItemType.Medkit, ItemType.Pills);
            LocalAmmo(hangar, c.m, new Vector3(4f, 0.1f, -7.6f));
            Reverb(c, "Hangar", hangar.TransformPoint(new Vector3(0f, 4f, 0f)), 8f, 14f, AudioReverbPreset.Hangar);
            PointLight(props, "HangarLight", hangar.TransformPoint(new Vector3(0f, 7f, -2f)), new Color(0.9f, 0.95f, 1f), 16f, 1.6f, false, true);

            // 관제탑 — 무전 중에 꼭대기 등이 깜빡인다
            Transform tower = LegTower(props, "ControlTower", G(o.x + 22f, o.y - 4f), 0f, 9f, 1.8f, c.m.concrete, _f.whitePaint, _f.roofDark);
            Truck(props, c.m, G(o.x - 20f, o.y - 10f), 0f, _f.whitePaint);
            Box(props, "WindsockPole", G(o.x + 32f, o.y + 14f) + Vector3.up * 2.5f, new Vector3(0.12f, 5f, 0.12f), c.m.pole);
            Part(props, PrimitiveType.Cylinder, "Windsock", G(o.x + 32.9f, o.y + 14f) + Vector3.up * 4.8f, new Vector3(0.4f, 0.8f, 0.4f), c.m.hazard, Quaternion.Euler(0f, 0f, 80f));
            // 활주로 표시 (가운데 점선 · 양 끝 문턱 줄무늬)
            for (float x = -128f; x <= -48f; x += 10f)
                Box(props, "RunwayDash", G(x, 92f) + Vector3.up * 0.07f, new Vector3(5f, 0.04f, 0.6f), _f.mark).GetComponent<Collider>().enabled = false;
            foreach (float x in new[] { -133f, -43f })
                for (int i = -2; i <= 2; i++)
                    Box(props, "Threshold", G(x, 92f + i * 2.4f) + Vector3.up * 0.07f, new Vector3(3f, 0.04f, 1.2f), _f.mark).GetComponent<Collider>().enabled = false;

            Vector3 devicePos = hangar.TransformPoint(new Vector3(8f, 0.1f, -6.8f));
            MissionObjective obj = Objective(c, "Objective_B_TowerRadio", devicePos, hangar.eulerAngles.y + 180f,
                "비행장 관제 무전 구조 요청", "격납고 무전", "구조 요청 송신 시작 (홀드)", MissionObjective.Kind.Defend, 3f, "구조 요청 송신 완료");
            obj.defendDuration = 45f;
            obj.defendRadius = 18f;
            obj.startMessage = "송신 시작! 끝날 때까지 격납고를 지켜라!";
            var active = new GameObject("TowerActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = tower.TransformPoint(new Vector3(0f, 12.6f, 0f));
            Beacon(active.transform, active.transform.position, new Color(1f, 0.15f, 0.1f), 18f);
            Ambient(active, _sounds.lampBuzz);
            obj.activeVisual = active;
            active.SetActive(false);
            Hint(c.events, hangar.TransformPoint(new Vector3(0f, 2f, 0f)), new Vector3(24f, 6f, 18f), "구조 요청 송신: 시작하면 끝날 때까지 근처(18m)를 지켜야 한다");
            Nest(c, new Vector3(o.x, y, o.y), 12, 22f, SpecialType.Hunter);
            return obj;
        }

        // 유전 (목표 C: 비상 차단, 긴 홀드): 펌프잭 4 + 작은 탱크 + 관리 오두막 + 유정 밸브
        static MissionObjective OilField(Ctx c, Transform props)
        {
            Pad p = _f.pads[3];
            float y = p.h;
            Vector2 o = p.c;
            Pumpjack(props, c.m, new Vector3(o.x - 18f, y, o.y + 12f), 90f);
            Pumpjack(props, c.m, new Vector3(o.x + 18f, y, o.y + 10f), -90f);
            Pumpjack(props, c.m, new Vector3(o.x - 22f, y, o.y - 14f), 90f);
            Pumpjack(props, c.m, new Vector3(o.x + 18f, y, o.y - 16f), -90f);
            Cyl(props, "OilTank", new Vector3(o.x + 20f, y + 2f, o.y + 26f), new Vector3(5f, 2f, 5f), c.m.rust);
            Cyl(props, "OilTank", new Vector3(o.x + 14f, y + 2f, o.y + 26f), new Vector3(5f, 2f, 5f), c.m.rust);
            Part(props, PrimitiveType.Cylinder, "OilSpill", new Vector3(o.x - 12f, y + 0.03f, o.y + 4f), new Vector3(5f, 0.02f, 3.4f), Mat("F3_Oil", new Color(0.04f, 0.035f, 0.03f), 0.85f));

            Transform hut = House(props, "WellHut", new Vector3(o.x - 18f, y, o.y - 2f), 90f, 6f, 5f, 2.8f, _adobe, _f.roofDark, 0f, 1.4f, 8f);
            LocalAmmo(hut, c.m, new Vector3(-1.8f, 0.1f, -1.4f));
            LocalItems(hut, c.m, new Vector3(1.8f, 0.1f, -1.4f), 0f, ItemType.Pills);

            // 유정 비상 차단 밸브 (오두막 앞)
            Vector3 well = new Vector3(o.x - 10f, y, o.y - 2f);
            Transform wh = Root(props, "Wellhead", well, -90f);
            Box(wh, "Christmas", new Vector3(0f, 0.8f, 0f), new Vector3(0.6f, 1.6f, 0.6f), c.m.metal);
            Part(wh, PrimitiveType.Cylinder, "Wheel", new Vector3(0f, 1.1f, 0.4f), new Vector3(0.6f, 0.03f, 0.6f), c.m.carRed, Quaternion.Euler(90f, 0f, 0f));
            Box(wh, "Panel", new Vector3(1f, 0.7f, 0f), new Vector3(0.8f, 1.2f, 0.5f), _pipeYellow);
            Box(props, "BeaconPole", well + new Vector3(0f, 3f, -2f), new Vector3(0.15f, 6f, 0.15f), c.m.pole);
            MissionObjective obj = Objective(c, "Objective_C_Wellhead", wh.TransformPoint(new Vector3(0f, 0f, 1.6f)), wh.eulerAngles.y + 180f,
                "유전 비상 차단", "유전", "비상 차단 밸브 잠그기 (홀드)", MissionObjective.Kind.Hold, 8f, "유정 차단 완료");
            obj.panicWaves = 0;
            var active = new GameObject("WellActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = well + new Vector3(0f, 6.2f, -2f);
            Beacon(active.transform, active.transform.position, new Color(1f, 0.2f, 0.1f), 18f);
            obj.activeVisual = active;
            active.SetActive(false);
            Hint(c.events, well + Vector3.up * 2f, new Vector3(18f, 6f, 18f), "비상 차단: 8초 동안 손을 못 쓴다 · 팀원이 엄호하게 하라");
            Nest(c, new Vector3(o.x, y, o.y), 8, 18f, SpecialType.Smoker);
            return obj;
        }

        static void Pumpjack(Transform parent, Mats m, Vector3 pos, float yaw)
        {
            Transform r = Root(parent, "Pumpjack", pos, yaw);
            Box(r, "Base", new Vector3(0f, 0.2f, 0f), new Vector3(1.6f, 0.4f, 5.4f), m.metal);
            Box(r, "Post", new Vector3(0f, 1.9f, 0.4f), new Vector3(0.45f, 3.4f, 0.45f), _pipeYellow);
            Part(r, PrimitiveType.Cube, "LegF", new Vector3(0f, 1.8f, 1.1f), new Vector3(0.22f, 3.6f, 0.22f), _pipeYellow, Quaternion.Euler(-14f, 0f, 0f));
            Part(r, PrimitiveType.Cube, "Beam", new Vector3(0f, 3.75f, 0.3f), new Vector3(0.35f, 0.45f, 5.4f), _pipeYellow, Quaternion.Euler(-5f, 0f, 0f));
            Part(r, PrimitiveType.Cube, "HorseHead", new Vector3(0f, 3.35f, 3f), new Vector3(0.5f, 1.4f, 0.8f), _pipeYellow, Quaternion.Euler(-5f, 0f, 0f));
            Part(r, PrimitiveType.Cylinder, "Rod", new Vector3(0f, 1.5f, 3.25f), new Vector3(0.06f, 1.3f, 0.06f), m.metal);
            Part(r, PrimitiveType.Cylinder, "Wellhead", new Vector3(0f, 0.45f, 3.25f), new Vector3(0.35f, 0.45f, 0.35f), m.metal);
            Box(r, "Gearbox", new Vector3(0f, 0.9f, -1.6f), new Vector3(1.1f, 1f, 1f), m.metal);
            Box(r, "Engine", new Vector3(0f, 0.6f, -2.4f), new Vector3(1f, 0.8f, 0.8f), m.carRed);
            // 크랭크 + 평형추 (천천히 돈다)
            Transform crank = Empty(r, "Crank", new Vector3(0f, 1.2f, -1.6f));
            var sp = crank.gameObject.AddComponent<Spinner>();
            sp.axis = Vector3.right;
            sp.speed = 70f;
            for (int s = -1; s <= 1; s += 2)
                Part(crank, PrimitiveType.Cube, "Counterweight", new Vector3(s * 0.72f, -0.4f, 0f), new Vector3(0.18f, 1.5f, 0.9f), m.metal);
        }

        // 트럭 휴게소 (교차로, 중립 생존자): 모텔 방 4 · 식당 · 주유소 · 간판
        static void TruckStop(Ctx c, Transform props)
        {
            Pad p = _f.pads[1];
            float y = p.h;
            Vector2 o = p.c;
            var rooms = new System.Collections.Generic.List<Transform>();
            for (int i = 0; i < 4; i++)
                rooms.Add(House(props, $"MotelRoom{i}", new Vector3(o.x + 9.5f + i * 6.5f, y, o.y + 20f), 180f, 6f, 7f, 3f, i % 2 == 0 ? _adobe : _f.plaster,
                    _f.roofDark, 1.5f, 1.2f, 8f));
            LocalItems(rooms[0], c.m, new Vector3(-1.6f, 0.1f, -2.4f), 0f, ItemType.Medkit);
            if (c.db.vector != null) LocalTable(rooms[1], c.m, new Vector3(-1.4f, 0.1f, -2.0f), 0f, c.db.smg, c.db.vector); // 두 자루 테이블(2.2m)이 뒷벽을 뚫지 않게
            else LocalTable(rooms[1], c.m, new Vector3(-1.4f, 0.1f, -2.4f), 0f, c.db.smg);
            LocalAmmo(rooms[2], c.m, new Vector3(-1.6f, 0.1f, -2.4f));
            // 열쇠 기믹: 끝 방(4호실)은 초록 열쇠로 잠김 (열쇠 = 추락 수송기 옆) — 진통제 + 소총·구급상자
            LockHouse(c, rooms[3], KeyCatalog.Green, c.m.metal);
            LocalItems(rooms[3], c.m, new Vector3(-1.6f, 0.1f, -1.9f), 0f, new[] { ItemType.Pills, ItemType.Medkit }, ThrowableType.Frag); // 테이블이 길어 뒷벽에서 띄움
            LocalTable(rooms[3], c.m, new Vector3(1.6f, 0.1f, -2.4f), 0f, c.db.assaultRifle);
            Box(props, "MotelSignPole", G(o.x + 7f, o.y + 30f) + Vector3.up * 3f, new Vector3(0.3f, 6f, 0.3f), c.m.pole);
            Part(props, PrimitiveType.Cube, "MotelSign", G(o.x + 7f, o.y + 30f) + Vector3.up * 6.2f, new Vector3(0.25f, 1.4f, 3.6f), _neon);

            Transform diner = House(props, "Diner", new Vector3(o.x - 22f, y, o.y + 18f), 180f, 14f, 9f, 3.6f, _f.whitePaint, c.m.carRed, 2f, 1.8f, 10f);
            Box(diner, "Counter", new Vector3(-2f, 0.55f, -1.5f), new Vector3(6f, 0.9f, 0.8f), c.m.shelf);
            LocalItems(diner, c.m, new Vector3(4.4f, 0.1f, -2.8f), 0f, ItemType.Pills, ItemType.Pills);

            // 주유소 (남동)
            Vector3 gs = G(o.x + 18f, o.y - 18f);
            Box(props, "StationSlab", gs + new Vector3(2f, -0.45f, 0f), new Vector3(20f, 1f, 14f), c.m.concrete);
            for (int i = 0; i < 4; i++)
                Box(props, "CanopyPillar", gs + new Vector3(i % 2 == 0 ? -5f : 5f, 2.3f, i < 2 ? -3.5f : 3.5f), new Vector3(0.4f, 4.6f, 0.4f), c.m.concrete);
            Box(props, "Canopy", gs + new Vector3(0f, 4.8f, 0f), new Vector3(12f, 0.5f, 9f), _f.whitePaint);
            for (int i = -1; i <= 1; i += 2)
                Box(props, "Pump", gs + new Vector3(i * 2f, 0.9f, 0f), new Vector3(0.6f, 1.6f, 0.7f), c.m.carRed);
            PointLight(props, "CanopyLight", gs + new Vector3(0f, 4.4f, 0f), new Color(0.95f, 0.95f, 1f), 13f, 2f, true, true);
            Transform store = House(props, "GasStore", gs + new Vector3(12f, 0f, 0f), -90f, 9f, 7f, 3.4f, _adobe, _f.roofDark, 0f, 1.6f, 6f);
            LocalTable(store, c.m, new Vector3(-2.4f, 0.1f, -2.2f), 0f, c.db.pumpShotgun);
            // 간판 (남서)
            for (int s = -1; s <= 1; s += 2)
                Box(props, "BillboardPost", G(o.x - 20f + s * 3f, o.y - 22f) + Vector3.up * 3f, new Vector3(0.3f, 6f, 0.3f), c.m.pole);
            Part(props, PrimitiveType.Cube, "Billboard", G(o.x - 20f, o.y - 22f) + Vector3.up * 6.6f, new Vector3(8f, 3f, 0.2f), c.m.containerOrange);

            Car(props, c.m, G(o.x + 14f, o.y + 12f), 0f);
            Car(props, c.m, G(o.x + 27f, o.y + 12f), 180f);
            Truck(props, c.m, G(o.x - 18f, o.y - 6f), 92f, c.m.containerBlue);
            Camp(c, G(o.x + 18f, o.y + 11f), HumanFaction.Neutral, 3, 7f, c.db.smg, c.db.pistol, c.db.pumpShotgun);
            Hint(c.events, G(o.x, o.y) + Vector3.up * 2f, new Vector3(56f, 8f, 50f), "휴게소의 생존자들은 중립이다 · 쏘지 않으면 공격하지 않는다 (맞히면 무리 전체가 적이 된다)");
        }

        // 고철 야적장 (남동): 담장 + 찌그러진 차 더미 + 크레인 + 사무실 컨테이너 — 약탈자 캠프 + 좋은 장비
        static void ScrapYard(Ctx c, Transform props)
        {
            Pad p = _f.pads[5];
            float y = p.h;
            Vector2 o = p.c;
            Vector3 P(float dx, float dz, float up = 0f) => new Vector3(o.x + dx, y + up, o.y + dz);
            const float wh = 2.6f;
            Box(props, "YardWallN", P(1f, 14f, wh * 0.5f), new Vector3(34f, wh, 0.2f), c.m.rust);
            Box(props, "YardWallS", P(1f, -14f, wh * 0.5f), new Vector3(34f, wh, 0.2f), c.m.rust);
            Box(props, "YardWallE", P(18f, 0f, wh * 0.5f), new Vector3(0.2f, wh, 28f), c.m.rust);
            Box(props, "YardWallW", P(-16f, 11.5f, wh * 0.5f), new Vector3(0.2f, wh, 5f), c.m.rust);  // 서쪽 문 (길이 들어오는 z -85~-77 열림)
            Box(props, "YardWallW", P(-16f, -6.5f, wh * 0.5f), new Vector3(0.2f, wh, 15f), c.m.rust);
            Material[] paints = { c.m.carRed, c.m.carBlue, c.m.carGray };
            foreach ((float dx, float dz, int n) in new[] { (-8f, 11f, 3), (-2f, 10f, 2), (8f, 9f, 3), (12f, -2f, 2), (-6f, -9f, 2), (6f, -10f, 3) })
                for (int k = 0; k < n; k++)
                    Box(props, "CrushedCar", P(dx + Rand(-0.2f, 0.2f), dz, 0.45f + k * 0.92f), new Vector3(1.8f, 0.9f, 4f), paints[_rng.Next(paints.Length)], Rand(-12f, 12f) + 90f);
            // 크레인 (자석)
            Box(props, "CraneBase", P(2f, 2f, 0.8f), new Vector3(2.6f, 1.6f, 3.2f), c.m.hazard);
            Part(props, PrimitiveType.Cube, "CraneBoom", P(2f, 5f, 4.5f), new Vector3(0.5f, 0.5f, 9f), c.m.hazard, Quaternion.Euler(-40f, 0f, 0f));
            Part(props, PrimitiveType.Cylinder, "CraneMagnet", P(2f, 8.6f, 5.5f), new Vector3(1.4f, 0.25f, 1.4f), c.m.metal);
            Container(props, c.m, P(12f, 8f), 90f, false);
            Transform yard = Root(props, "ScrapYardLoot", P(0f, 0f), 0f);
            LocalTable(yard, c.m, new Vector3(-4f, 0f, -8f), 0f, c.db.assaultRifle, c.db.huntingRifle);
            LocalItems(yard, c.m, new Vector3(8f, 0f, 3f), 0f, ItemType.Medkit, ItemType.Medkit);
            LocalAmmo(yard, c.m, new Vector3(4f, 0f, -6f));
            GearTable(Root(props, "YardGear", P(12f, -8f), 0f), c.m, Vector3.zero, c.db, "Armor_Heavy", "Armor_Plate", "Belt_Ammo", "Backpack_Ammo", "Backpack_Weapon");
            Lamp(props, c.m, P(-2f, -2f), true, true);
            Camp(c, P(0f, 0f), HumanFaction.Hostile, 4, 8f, c.db.assaultRifle, c.db.smg, c.db.pumpShotgun, c.db.huntingRifle);
            Hint(c.events, P(-30f, 2f, 2f), new Vector3(20f, 8f, 30f), "고철 야적장에 약탈자들이 진을 쳤다 · 보면 바로 쏜다");
        }

        // 추락 수송기 (서쪽): 부서진 동체 · 날개 · 꼬리 + 불 + 보급
        static void PlaneCrash(Ctx c, Transform props)
        {
            Vector3 o = PadCenter(7);
            Transform w = Root(props, "PlaneWreck", o, 70f);
            Box(w, "Fuselage", new Vector3(0f, 1.5f, 0f), new Vector3(3.4f, 3.2f, 14f), _f.heli, 0f, 6f);
            Box(w, "TailBroken", new Vector3(1.8f, 1.1f, -10f), new Vector3(2.4f, 2.2f, 5f), _f.heli, 25f, -4f);
            Part(w, PrimitiveType.Cube, "TailFin", new Vector3(2.4f, 3.4f, -11.5f), new Vector3(0.2f, 3f, 2f), _f.heli, Quaternion.Euler(0f, 25f, 8f));
            RolledBox(w, "Wing", new Vector3(-8f, 0.6f, 1f), new Vector3(12f, 0.4f, 2.8f), _f.heli, 0f, 0f, 9f);
            Part(w, PrimitiveType.Cylinder, "Engine", new Vector3(-5f, 0.9f, 2f), new Vector3(1.2f, 1.3f, 1.2f), c.m.metal, Quaternion.Euler(90f, 0f, 0f));
            Part(w, PrimitiveType.Cube, "WingStub", new Vector3(3.6f, 1.6f, 1f), new Vector3(3.4f, 0.35f, 2.4f), _f.heli, Quaternion.Euler(0f, 0f, -12f));
            Crates(props, c.m, w.TransformPoint(new Vector3(4f, 0f, 6f)));
            FireBarrel(props, c.m, w.TransformPoint(new Vector3(-3f, 0f, -5f)));
            LocalTable(w, c.m, new Vector3(4.5f, 0f, -3f), 90f, c.db.assaultRifle);
            LocalItems(w, c.m, new Vector3(-3.5f, 0f, 5f), 0f, ItemType.Medkit);
            KeyFactory.PlaceKey(w, KeyCatalog.Green, new Vector3(3.2f, 0.02f, 2.4f), 15f); // 모텔 끝 방 열쇠
            Nest(c, o, 6, 12f);
        }

        // 사막 식생: 덤불 무리 · 선인장 · 마른 나무, 경계는 큰 바위 줄, 탁상지 기슭 바위
        static void DesertNature(Ctx c, Transform parent)
        {
            (float x, float z, float r, int n)[] scrub =
            {
                (-110f, -20f, 24f, 30), (40f, 60f, 24f, 30), (110f, -60f, 22f, 26), (-30f, -40f, 22f, 26), (-110f, 120f, 18f, 18), (60f, -120f, 20f, 22),
                (100f, 110f, 20f, 22), (-60f, 100f, 16f, 16), (30f, -30f, 14f, 14),
            };
            foreach (var s in scrub)
                for (int i = 0, placed = 0; i < s.n * 4 && placed < s.n; i++)
                {
                    Vector2 q = Random2(s.r);
                    float x = s.x + q.x, z = s.z + q.y;
                    if (!FreeSpot(x, z, 1.5f)) continue;
                    Shrub(parent, x, z);
                    placed++;
                }
            float area = PlayHalf / 140f * (PlayHalf / 140f);
            for (int i = 0, placed = 0; i < 400 * area && placed < 90 * area; i++)
            {
                float x = Rand(-PlayHalf + 6f, PlayHalf - 6f), z = Rand(-PlayHalf + 6f, PlayHalf - 6f);
                if (!FreeSpot(x, z, 2f)) continue;
                Shrub(parent, x, z);
                placed++;
            }
            for (int i = 0, placed = 0; i < 500 * area && placed < 60 * area; i++)
            {
                float x = Rand(-PlayHalf + 6f, PlayHalf - 6f), z = Rand(-PlayHalf + 6f, PlayHalf - 6f);
                if (!FreeSpot(x, z, 3f)) continue;
                Cactus(parent, x, z, Rand(0.8f, 1.3f));
                placed++;
            }
            for (int i = 0, placed = 0; i < 300 * area && placed < 26 * area; i++)
            {
                float x = Rand(-PlayHalf + 6f, PlayHalf - 6f), z = Rand(-PlayHalf + 6f, PlayHalf - 6f);
                if (!FreeSpot(x, z, 3f)) continue;
                DeadTree(parent, x, z, Rand(0.8f, 1.3f));
                placed++;
            }
            // 탁상지 기슭 바위
            foreach (var m in Mesas)
                for (int i = 0; i < 9; i++)
                {
                    float ang = i / 9f * Mathf.PI * 2f + Rand(-0.25f, 0.25f), r = m.r + Rand(0f, 4f);
                    Rock(parent, m.x + Mathf.Cos(ang) * r, m.z + Mathf.Sin(ang) * r, Rand(1.4f, 3f));
                }
            // 경계: 큰 바위 줄 (보이지 않는 벽 바깥) + 안쪽에 드문드문
            for (float t = -FieldHalf + 4f; t < FieldHalf - 4f; t += Rand(8f, 12f))
            for (int side = 0; side < 4; side++)
            {
                float band = PlayHalf + 6f + Rand(-2f, 2f);
                float x = side < 2 ? t : (side == 2 ? band : -band);
                float z = side < 2 ? (side == 0 ? band : -band) : t;
                if (RoadDistance(x, z, out _, out Road road) < road.half + 2f) continue;
                Rock(parent, x, z, Rand(3f, 6f));
            }
            for (float t = -PlayHalf + 8f; t < PlayHalf - 8f; t += Rand(14f, 22f))
            for (int side = 0; side < 4; side++)
            {
                float band = PlayHalf - 4f;
                float x = side < 2 ? t : (side == 2 ? band : -band);
                float z = side < 2 ? (side == 0 ? band : -band) : t;
                if (!FreeSpot(x, z, 2f)) continue;
                if (_rng.NextDouble() < 0.5) DeadTree(parent, x, z, Rand(1f, 1.4f));
                else Rock(parent, x, z, Rand(1.5f, 3f));
            }
        }

        // 덤불 (장식, 콜라이더 없음)
        static void Shrub(Transform parent, float x, float z)
        {
            float s = Rand(0.7f, 1.7f);
            GameObject shrub = Part(parent, PrimitiveType.Sphere, "Shrub", G(x, z, 0.15f * s), new Vector3(s, s * Rand(0.45f, 0.7f), s * Rand(0.8f, 1.2f)),
                _rng.NextDouble() < 0.6 ? _f.leafA : _f.leafB, Quaternion.Euler(0f, Rand(0f, 360f), 0f));
            shrub.isStatic = true;
            EnvMeshes.MakeShrub(shrub);
        }

        // 선인장 (줄기 콜라이더 + 팔 1~2개)
        static void Cactus(Transform parent, float x, float z, float s)
        {
            Transform root = Root(parent, "Cactus", G(x, z), Rand(0f, 360f));
            root.gameObject.isStatic = true;
            float h = 2.6f * s;
            var trunk = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            trunk.name = "Trunk";
            trunk.transform.SetParent(root, false);
            trunk.transform.localPosition = new Vector3(0f, h * 0.5f, 0f);
            trunk.transform.localScale = new Vector3(0.45f * s, h * 0.5f, 0.45f * s);
            trunk.GetComponent<Renderer>().sharedMaterial = _f.leafC;
            trunk.isStatic = true;
            EnvMeshes.MakeCactusPart(trunk);
            int arms = _rng.NextDouble() < 0.4 ? 1 : 2;
            for (int i = 0; i < arms; i++)
            {
                float side = i == 0 ? 1f : -1f, ay = h * Rand(0.35f, 0.55f);
                GameObject armOut = Part(root, PrimitiveType.Capsule, "ArmOut", new Vector3(side * 0.42f * s, ay, 0f), new Vector3(0.28f * s, 0.32f * s, 0.28f * s), _f.leafC,
                    Quaternion.Euler(0f, 0f, 90f));
                GameObject armUp = Part(root, PrimitiveType.Capsule, "ArmUp", new Vector3(side * 0.7f * s, ay + 0.5f * s, 0f), new Vector3(0.3f * s, 0.55f * s, 0.3f * s), _f.leafC);
                armOut.isStatic = armUp.isStatic = true;
                EnvMeshes.MakeCactusPart(armOut);
                EnvMeshes.MakeCactusPart(armUp);
            }
        }

        // 마른 나무 (줄기 콜라이더 + 가지)
        static void DeadTree(Transform parent, float x, float z, float s)
        {
            Transform root = Root(parent, "DeadTree", G(x, z), Rand(0f, 360f));
            root.gameObject.isStatic = true;
            float th = 3.2f * s;
            var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            trunk.name = "Trunk";
            trunk.transform.SetParent(root, false);
            trunk.transform.localPosition = new Vector3(0f, th * 0.5f - 0.2f, 0f);
            trunk.transform.localScale = new Vector3(0.3f * s, th * 0.5f, 0.3f * s);
            trunk.GetComponent<Renderer>().sharedMaterial = _f.trunk;
            trunk.isStatic = true;
            EnvMeshes.MakeDeadTrunk(trunk);
            for (int i = 0; i < 3; i++)
            {
                float yaw = i * 120f + Rand(-30f, 30f), by = th * Rand(0.55f, 0.95f);
                Quaternion rot = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(Rand(35f, 60f), 0f, 0f);
                GameObject branch = Part(root, PrimitiveType.Cylinder, "Branch", new Vector3(0f, by, 0f) + rot * new Vector3(0f, 0.7f * s, 0f),
                    new Vector3(0.12f * s, 0.75f * s, 0.12f * s), _f.trunk, rot);
                branch.isStatic = true;
                EnvMeshes.MakeBranch(branch);
            }
        }

        static void DesertSpawnZones()
        {
            var avoid = new System.Collections.Generic.List<(Vector2, float)>
            {
                (new Vector2(26f, 21f), 32f), (new Vector2(86f, -86f), 32f),
            };
            foreach (var m in Mesas) avoid.Add((new Vector2(m.x, m.z), m.r + 6f));
            FieldGridZones(new Vector2(0f, -122f), new Vector2(-14f, 120f), avoid.ToArray());
        }

        static void DesertPatrols()
        {
            Transform root = PatrolRoot();
            GameDatabase db = GameDatabase.I;
            AddPatrol(root, "좀비 정찰대_동서 고속도로", PatrolKind.Zombies, 10, false, 0.9f, 3.5f, 0.35f, null,
                -60f, 6f, -20f, 8f, 40f, 12f, 76f, 14f);
            AddPatrol(root, "좀비 정찰대_남서 모래 언덕", PatrolKind.Zombies, 8, true, 0.9f, 3f, 0f, null,
                -60f, -80f, -30f, -62f, -22f, -30f, -56f, -34f);
            AddPatrol(root, "약탈자 정찰대_남동 길", PatrolKind.Hostile, 3, false, 1.3f, 2.5f, 0f,
                db != null ? new[] { db.assaultRifle, db.smg, db.pumpShotgun } : null,
                76f, -83f, 44f, -72f, 4f, -60f, 4f, -30f);
            AddPatrol(root, "중립 정찰대_북쪽 순환", PatrolKind.Neutral, 3, true, 1.3f, 2.5f, 0.2f,
                db != null ? new[] { db.smg, db.pistol, db.huntingRifle } : null,
                8f, 34f, 6f, 70f, -50f, 74f, -82f, 40f, -40f, 7f);
        }
    }
}
