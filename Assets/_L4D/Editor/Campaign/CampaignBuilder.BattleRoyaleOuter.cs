using System.Collections.Generic;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // PVP 배틀로얄 바깥 고리 (2026-10-11 사용자 요청 "배틀로얄 맵을 3배 정도, 더 많은 구조물과 건축물"):
    //   가운데 ±140m = 오픈 미션 "외곽 농촌 지대" 그대로, 그 바깥(플레이 영역 ±245m, 면적 약 3배)에 거점 8곳 + 둘레 도로 + 간선 연장 + 언덕·숲.
    //   거점 (반지름 약 190~225m 고리): 공업 단지(NE) · 휴게소(N) · 군 기지(NW) · 대목장(W) · 철도역(SW) · 변전소(S) · 신도시 주택가(SE) · 채석장(E).
    //   집·창고는 House() 로 지어 실내 전리품(_houses)이 자동으로 붙고, 거점마다 무기·장비 테이블을 더한다
    public static partial class CampaignBuilder
    {
        // 거점 중심 (DefineOuterLayout 의 평지 순서와 같다)
        static readonly Vector2 OIndustry = new Vector2(178f, 168f), ODiner = new Vector2(30f, 212f), OMilitary = new Vector2(-180f, 172f),
            ORanch = new Vector2(-212f, -30f), ORail = new Vector2(-182f, -170f), OSubstation = new Vector2(-30f, -212f),
            OSuburb = new Vector2(182f, -172f), OQuarry = new Vector2(214f, 30f);

        static readonly (float x, float z, float r, int n)[] OuterForests =
        {
            (-110f, 205f, 30f, 40), (110f, 210f, 28f, 36), (-225f, 95f, 26f, 34), (228f, -95f, 26f, 34), (-110f, -210f, 28f, 36), (105f, -215f, 28f, 36),
            (-225f, -115f, 22f, 26), (225f, 120f, 22f, 26), (0f, 175f, 20f, 22), (-175f, 0f, 20f, 22), (175f, -10f, 18f, 18), (0f, -175f, 20f, 22),
        };

        // 바깥 언덕 (거점 사이 들판에 기복)
        static float OuterBumps(float x, float z) =>
            Bump(x, z, -230f, 120f, 50f, 9f) + Bump(x, z, 232f, -128f, 46f, 8f) + Bump(x, z, 100f, 228f, 45f, 7f) + Bump(x, z, -110f, -228f, 48f, 8f) +
            Bump(x, z, -150f, 50f, 38f, 6f) + Bump(x, z, 150f, -60f, 36f, 6f);

        static void DefineOuterLayout(Field f)
        {
            void P(Vector2 c, float r, float dh = 0f) => f.pads.Add(new Pad { c = c, r = r, h = SmoothH(c.x, c.y) + dh });
            P(OIndustry, 36f); P(ODiner, 20f); P(OMilitary, 34f); P(ORanch, 30f);
            P(ORail, 32f); P(OSubstation, 18f); P(OSuburb, 40f); P(OQuarry, 26f, -5f); // 채석장 = 5m 파인 구덩이

            void R(float half, bool dirt, params float[] xz)
            {
                var pts = new Vector2[xz.Length / 2];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2(xz[i * 2], xz[i * 2 + 1]);
                f.roads.Add(new Road { pts = pts, half = half, dirt = dirt });
            }
            // 간선 연장 (원래 ±160 에서 끝났다)
            R(3.6f, false, -16f, 160f, -10f, 190f, 18f, 205f, 30f, 212f);                     // 북 → 휴게소
            R(3.6f, false, -4f, -160f, -12f, -190f, -30f, -212f);                             // 남 → 변전소
            R(3.6f, false, -160f, 20f, -190f, -5f, -212f, -30f);                              // 서 → 대목장
            R(3.6f, false, 160f, -6f, 190f, 12f, 214f, 30f);                                  // 동 → 채석장
            // 둘레 도로 (거점을 잇는 고리)
            R(3.2f, false, 214f, 30f, 205f, 100f, 178f, 168f, 110f, 200f, 30f, 212f, -60f, 205f, -130f, 195f, -180f, 172f,
                -205f, 110f, -212f, -30f, -205f, -100f, -182f, -170f, -110f, -205f, -30f, -212f, 60f, -208f, 130f, -195f, 182f, -172f,
                208f, -100f, 214f, 30f);
            // 철도 (철도역을 가로질러 서쪽 끝까지 — 장식, 흙 칠)
            R(2.2f, true, -245f, -160f, -120f, -175f);
        }

        // 경로 검증에 넣을 바깥 거점 (출발 지점에서 모두 걸어갈 수 있어야) — 거점 안의 빈 땅 (가운데에 트럭·변압기가 있는 곳은 비켜서)
        static Vector3[] OuterFlow() => new[]
        {
            G(OQuarry.x, OQuarry.y), G(OIndustry.x, OIndustry.y), G(ODiner.x, ODiner.y), OP(OMilitary, -6f, -16f),
            G(ORanch.x, ORanch.y), G(ORail.x, ORail.y), OP(OSubstation, 0f, 16f), OP(OSuburb, 0f, -11f),
        };

        static void OuterRing(Ctx c, Transform props)
        {
            Industry(c, props);
            Diner(c, props);
            MilitaryBase(c, props);
            Ranch(c, props);
            RailStation(c, props);
            Substation(c, props);
            Suburb(c, props);
            Quarry(c, props);
            // 바깥 길가 차량
            (float x, float z, float yaw)[] cars = { (-12f, 185f, 160f), (196f, 6f, 60f), (-200f, -12f, 230f), (-14f, -196f, 200f), (150f, 183f, 300f), (-120f, -200f, 80f) };
            foreach (var cc in cars) Car(props, c.m, G(cc.x, cc.z), cc.yaw);
        }

        static Vector3 OP(Vector2 o, float dx, float dz) => G(o.x + dx, o.y + dz);

        // 공업 단지 (NE): 큰 창고 3동 + 저장 탱크 + 컨테이너 더미 + 크레인
        static void Industry(Ctx c, Transform props)
        {
            Vector2 o = OIndustry;
            float y = H(o.x, o.y);
            Transform w1 = House(props, "Warehouse", new Vector3(o.x - 14f, y, o.y - 6f), 90f, 20f, 14f, 7f, c.m.concrete, _f.roofDark, 0f, 4f, 12f, false);
            Transform w2 = House(props, "Warehouse", new Vector3(o.x + 12f, y, o.y + 12f), 180f, 18f, 12f, 6.5f, _f.steel, _f.roofDark, 2f, 4f, 12f, false);
            Transform w3 = House(props, "Workshop", new Vector3(o.x + 14f, y, o.y - 16f), 0f, 12f, 9f, 4.5f, c.m.beige, _f.roofDark, -2f, 3f, 18f);
            LocalTable(w1, c.m, new Vector3(-6f, 0.1f, -3f), 0f, c.db.assaultRifle, c.db.smg);
            LocalAmmo(w2, c.m, new Vector3(5f, 0.1f, -3f));
            LocalItems(w3, c.m, new Vector3(3f, 0.1f, -2.5f), 0f, ItemType.Medkit, ItemType.Pills);
            for (int i = 0; i < 2; i++)
            {
                var tank = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tank.name = "StorageTank";
                tank.transform.SetParent(props, false);
                tank.transform.position = OP(o, -4f + i * 8f, 22f) + Vector3.up * 4f;
                tank.transform.localScale = new Vector3(6f, 4f, 6f);
                tank.GetComponent<Renderer>().sharedMaterial = _f.whitePaint;
                tank.isStatic = true;
            }
            Container(props, c.m, OP(o, 26f, 6f), 0f, true, 2);
            Container(props, c.m, OP(o, 29f, 6f), 0f, true, 1);
            Container(props, c.m, OP(o, -28f, 16f), 90f, false, 2);
            Container(props, c.m, OP(o, 0f, -26f), 90f, true, 1);
            // 크레인 (다리 4개 + 들보)
            for (int i = 0; i < 4; i++)
                Box(props, "CraneLeg", OP(o, (i % 2 == 0 ? -5f : 5f), (i < 2 ? -30f : -22f)) + Vector3.up * 6f, new Vector3(0.5f, 12f, 0.5f), c.m.hazard);
            Box(props, "CraneBeam", OP(o, 0f, -26f) + Vector3.up * 12.2f, new Vector3(11f, 0.8f, 9f), c.m.hazard);
            Truck(props, c.m, OP(o, -2f, 4f), 20f, c.m.containerRed);
            Lamp(props, c.m, OP(o, 0f, 0f), true);
            Crates(props, c.m, OP(o, 6f, -6f));
        }

        // 휴게소 (N): 식당 + 주유 캐노피
        static void Diner(Ctx c, Transform props)
        {
            Vector2 o = ODiner;
            float y = H(o.x, o.y);
            Transform diner = House(props, "Diner", new Vector3(o.x + 6f, y, o.y + 4f), 180f, 14f, 9f, 3.6f, _f.whitePaint, c.m.carRed, 2f, 1.8f, 10f);
            LocalItems(diner, c.m, new Vector3(-4f, 0.1f, -2.5f), 0f, ItemType.Pills, ItemType.Pills);
            Box(props, "DinerCanopy", OP(o, -8f, -2f) + Vector3.up * 4.4f, new Vector3(10f, 0.4f, 8f), c.m.concrete);
            for (int i = 0; i < 4; i++)
                Box(props, "CanopyPost", OP(o, -12.5f + (i % 2) * 9f, -5.5f + (i / 2) * 7f) + Vector3.up * 2.2f, new Vector3(0.35f, 4.4f, 0.35f), c.m.concrete);
            Box(props, "Pump", OP(o, -10f, -2f) + Vector3.up * 0.8f, new Vector3(0.6f, 1.6f, 0.7f), c.m.carRed);
            Box(props, "Pump", OP(o, -6f, -2f) + Vector3.up * 0.8f, new Vector3(0.6f, 1.6f, 0.7f), c.m.carRed);
            Car(props, c.m, OP(o, -8f, 7f), 90f, true);
            Car(props, c.m, OP(o, 10f, -8f), 15f);
        }

        // 군 기지 (NW): 막사 2동 + 벙커 + 감시탑 3 + 모래주머니 + 헬기장 + 좋은 장비
        static void MilitaryBase(Ctx c, Transform props)
        {
            Vector2 o = OMilitary;
            float y = H(o.x, o.y);
            Transform b1 = House(props, "Barracks", new Vector3(o.x - 10f, y, o.y + 10f), 180f, 16f, 7f, 3.2f, _f.olive, _f.roofDark, 0f, 1.6f, 8f);
            Transform b2 = House(props, "Barracks", new Vector3(o.x + 10f, y, o.y + 10f), 180f, 16f, 7f, 3.2f, _f.olive, _f.roofDark, 0f, 1.6f, 8f);
            Transform hq = House(props, "Command", new Vector3(o.x, y, o.y - 10f), 0f, 10f, 8f, 3.4f, c.m.concrete, _f.roofDark, 0f, 1.6f, 6f);
            GearTable(Root(hq, "GearRoot", hq.TransformPoint(new Vector3(-3f, 0.1f, -1.5f)), hq.eulerAngles.y), c.m, Vector3.zero, c.db, "Armor_Heavy", "Armor_Plate", "Belt_Ammo");
            LocalTable(b1, c.m, new Vector3(5f, 0.1f, -2f), 0f, c.db.assaultRifle, c.db.huntingRifle);
            LocalTable(b2, c.m, new Vector3(-5f, 0.1f, -2f), 0f, c.db.vector != null ? c.db.vector : c.db.smg, c.db.pumpShotgun);
            LocalAmmo(b2, c.m, new Vector3(5f, 0.1f, -2f));
            // 벙커 (낮은 콘크리트, 앞이 열림)
            Transform bunker = Root(props, "Bunker", OP(o, 22f, -14f), -30f);
            Box(bunker, "BunkerRoof", new Vector3(0f, 2.3f, 0f), new Vector3(7f, 0.6f, 5f), c.m.concrete);
            Box(bunker, "BunkerBack", new Vector3(0f, 1f, -2.3f), new Vector3(7f, 2.6f, 0.5f), c.m.concrete);
            Box(bunker, "BunkerSide", new Vector3(-3.3f, 1f, 0f), new Vector3(0.5f, 2.6f, 5f), c.m.concrete);
            Box(bunker, "BunkerSide", new Vector3(3.3f, 1f, 0f), new Vector3(0.5f, 2.6f, 5f), c.m.concrete);
            Box(bunker, "BunkerFront", new Vector3(0f, 0.5f, 2.3f), new Vector3(7f, 1f, 0.5f), c.m.concrete);
            // 감시탑 (오르는 경사로)
            foreach ((float dx, float dz) in new[] { (-26f, -22f), (26f, 22f), (-26f, 24f) })
            {
                Transform t = Root(props, "WatchTower", OP(o, dx, dz), 0f);
                for (int i = 0; i < 4; i++) Box(t, "Leg", new Vector3(i % 2 == 0 ? -1.4f : 1.4f, 2.2f, i < 2 ? -1.4f : 1.4f), new Vector3(0.25f, 4.4f, 0.25f), _f.wood);
                Box(t, "Deck", new Vector3(0f, 4.4f, 0f), new Vector3(3.4f, 0.25f, 3.4f), _f.wood);
                Box(t, "Rail", new Vector3(0f, 5f, 1.6f), new Vector3(3.4f, 1f, 0.15f), _f.wood);
                Box(t, "Rail", new Vector3(1.6f, 5f, 0f), new Vector3(0.15f, 1f, 3.4f), _f.wood);
                Box(t, "Rail", new Vector3(-1.6f, 5f, 0f), new Vector3(0.15f, 1f, 3.4f), _f.wood);
                Box(t, "Roof", new Vector3(0f, 6.6f, 0f), new Vector3(3.8f, 0.2f, 3.8f), _f.olive);
                Ramp(t, "Ladder", new Vector3(0f, 0f, -9f), new Vector3(0f, 4.5f, -1.7f), 1.2f, _f.wood);
            }
            Sandbags(props, OP(o, -6f, -24f), 0f, 8f);
            Sandbags(props, OP(o, 8f, -24f), 0f, 6f);
            Sandbags(props, OP(o, 26f, 0f), 90f, 7f);
            // 헬기장
            Box(props, "Helipad", OP(o, -18f, -10f) + Vector3.down * 0.35f, new Vector3(12f, 0.8f, 12f), _f.slab);
            Box(props, "HeliH", OP(o, -18f, -10f) + Vector3.up * 0.07f, new Vector3(3f, 0.04f, 0.6f), _f.mark).GetComponent<Collider>().enabled = false;
            Truck(props, c.m, OP(o, 2f, 0f), 75f, _f.olive);
            Truck(props, c.m, OP(o, 16f, 2f), 100f, _f.olive);
            Lamp(props, c.m, OP(o, 0f, 22f), true);
        }

        // 대목장 (W): 큰 헛간 + 사일로 2 + 방목장 울타리 + 건초
        static void Ranch(Ctx c, Transform props)
        {
            Vector2 o = ORanch;
            float y = H(o.x, o.y);
            Transform barn = House(props, "BigBarn", new Vector3(o.x + 4f, y, o.y), 90f, 14f, 20f, 7f, _f.barnRed, _f.roofDark, 0f, 5f, 35f);
            LocalTable(barn, c.m, new Vector3(-5f, 0.1f, -6f), 0f, c.db.huntingRifle, c.db.fireAxe);
            LocalAmmo(barn, c.m, new Vector3(5f, 0.1f, -7f));
            House(props, "RanchHouse", new Vector3(o.x - 12f, y, o.y + 16f), 180f, 9f, 8f, 3f, _f.whitePaint, _f.roofTile);
            for (int i = 0; i < 2; i++)
            {
                var silo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                silo.name = "Silo";
                silo.transform.SetParent(props, false);
                silo.transform.position = OP(o, 14f, -12f + i * 7f) + Vector3.up * 5f;
                silo.transform.localScale = new Vector3(5f, 6f, 5f);
                silo.GetComponent<Renderer>().sharedMaterial = _f.steel;
                silo.isStatic = true;
            }
            Fence(props, OP(o, -24f, -10f), OP(o, -24f, -26f));
            Fence(props, OP(o, -24f, -26f), OP(o, -6f, -26f));
            Fence(props, OP(o, -6f, -26f), OP(o, -6f, -16f));
            for (int i = 0; i < 8; i++) HayBale(props, OP(o, -18f + (i % 4) * 2.3f, -18f - (i / 4) * 2.4f), 90f);
        }

        // 철도역 (SW): 승강장 + 역사 + 화물칸 4 + 급수탑
        static void RailStation(Ctx c, Transform props)
        {
            Vector2 o = ORail;
            float y = H(o.x, o.y);
            // 승강장 (높이 1m, 양 끝 경사로)
            Box(props, "Platform", new Vector3(o.x, y + 0.5f, o.y + 6f), new Vector3(34f, 1f, 5f), c.m.concrete);
            Ramp(props, "PlatformRamp", new Vector3(o.x - 21f, y, o.y + 6f), new Vector3(o.x - 17f, y + 1f, o.y + 6f), 4f, c.m.concrete);
            Ramp(props, "PlatformRamp", new Vector3(o.x + 21f, y, o.y + 6f), new Vector3(o.x + 17f, y + 1f, o.y + 6f), 4f, c.m.concrete);
            Transform station = House(props, "Station", new Vector3(o.x, y, o.y + 16f), 180f, 16f, 9f, 4f, c.m.brick, _f.roofDark, 0f, 2f, 22f);
            LocalItems(station, c.m, new Vector3(-5f, 0.1f, -2.5f), 0f, ItemType.Medkit);
            LocalTable(station, c.m, new Vector3(5f, 0.1f, -2.5f), 0f, c.db.smg);
            // 선로 위 화물칸 (철도 도로 위)
            for (int i = 0; i < 4; i++)
            {
                float x = o.x - 30f + i * 14f;
                float z = Mathf.Lerp(-160f, -175f, Mathf.InverseLerp(-245f, -120f, x));
                Box(props, "FreightCar", G(x, z) + Vector3.up * 2f, new Vector3(12f, 3.2f, 3f), i % 2 == 0 ? c.m.rust : c.m.containerBlue,
                    -Mathf.Atan2(-15f, 125f) * Mathf.Rad2Deg + 90f);
            }
            Transform wt = Root(props, "RailWaterTower", OP(o, 22f, 18f), 0f);
            for (int i = 0; i < 4; i++) Box(wt, "Leg", new Vector3(i % 2 == 0 ? -1.5f : 1.5f, 4f, i < 2 ? -1.5f : 1.5f), new Vector3(0.3f, 8f, 0.3f), c.m.rust);
            var tank = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tank.name = "Tank";
            tank.transform.SetParent(wt, false);
            tank.transform.localPosition = new Vector3(0f, 9.5f, 0f);
            tank.transform.localScale = new Vector3(4.5f, 1.8f, 4.5f);
            tank.GetComponent<Renderer>().sharedMaterial = c.m.rust;
            tank.isStatic = true;
            Lamp(props, c.m, OP(o, -10f, 8.6f) + Vector3.up * 1f, true);
        }

        // 변전소 (S): 울타리 + 변압기 + 철탑 + 관리동
        static void Substation(Ctx c, Transform props)
        {
            Vector2 o = OSubstation;
            float y = H(o.x, o.y);
            float h = 2.4f;
            Box(props, "SubFenceW", new Vector3(o.x - 11f, y + h * 0.5f, o.y), new Vector3(0.1f, h, 22f), c.m.metal);
            Box(props, "SubFenceE", new Vector3(o.x + 11f, y + h * 0.5f, o.y), new Vector3(0.1f, h, 22f), c.m.metal);
            Box(props, "SubFenceS", new Vector3(o.x, y + h * 0.5f, o.y - 11f), new Vector3(22f, h, 0.1f), c.m.metal);
            Box(props, "SubFenceN", new Vector3(o.x - 7f, y + h * 0.5f, o.y + 11f), new Vector3(8f, h, 0.1f), c.m.metal);
            Box(props, "SubFenceN", new Vector3(o.x + 7f, y + h * 0.5f, o.y + 11f), new Vector3(8f, h, 0.1f), c.m.metal);
            for (int i = 0; i < 4; i++)
            {
                Box(props, "Transformer", OP(o, -6f + (i % 2) * 7f, -5f + (i / 2) * 6f) + Vector3.up * 1.1f, new Vector3(2.4f, 2.2f, 1.8f), _f.steel);
                Box(props, "Insulator", OP(o, -6f + (i % 2) * 7f, -5f + (i / 2) * 6f) + Vector3.up * 2.8f, new Vector3(0.3f, 1.2f, 0.3f), _f.whitePaint);
            }
            Box(props, "PylonA", OP(o, 4f, 7f) + Vector3.up * 8f, new Vector3(0.8f, 16f, 0.8f), _f.steel);
            Box(props, "PylonArm", OP(o, 4f, 7f) + Vector3.up * 14f, new Vector3(7f, 0.4f, 0.4f), _f.steel);
            Transform hut = House(props, "SubHut", new Vector3(o.x - 4f, y, o.y + 6f), 180f, 6f, 5f, 2.8f, c.m.concrete, _f.roofDark, 0f, 1.4f, 8f);
            LocalItems(hut, c.m, new Vector3(1.8f, 0.1f, -1.2f), 0f, ItemType.Pills);
        }

        // 신도시 주택가 (SE): 길 두 줄에 집 12채 + 울타리 + 차
        static void Suburb(Ctx c, Transform props)
        {
            Vector2 o = OSuburb;
            float y = H(o.x, o.y);
            Material[] walls = { _f.whitePaint, _f.plaster, c.m.beige, c.m.brick };
            int n = 0;
            foreach (float row in new[] { -22f, 0f, 22f })
            for (int i = 0; i < 4; i++)
            {
                float x = o.x - 24f + i * 15f + (row == 0f ? 7f : 0f);
                if (row == 0f && i == 3) continue;
                float z = o.y + row;
                float yaw = row < 0f ? 0f : 180f;
                Transform hse = House(props, $"SuburbHouse{n}", new Vector3(x, y, z), yaw, Rand(8f, 10f), Rand(7f, 8f), 3f, walls[n % walls.Length],
                    n % 2 == 0 ? _f.roofTile : _f.roofDark, Rand(-1.5f, 1.5f));
                Fence(props, hse.TransformPoint(new Vector3(-5f, 0f, 5.5f)), hse.TransformPoint(new Vector3(-1.5f, 0f, 5.7f)));
                n++;
            }
            for (int i = 0; i < 5; i++) Car(props, c.m, OP(o, -28f + i * 13f, -11f + (i % 2) * 22f), i % 2 == 0 ? 90f : 270f, i == 2);
            Lamp(props, c.m, OP(o, -10f, -11f), true);
            Lamp(props, c.m, OP(o, 18f, 11f), true);
        }

        // 채석장 (E): 5m 파인 구덩이 + 바위 더미 + 컨베이어 + 굴삭기 + 창고
        static void Quarry(Ctx c, Transform props)
        {
            Vector2 o = OQuarry;
            for (int i = 0; i < 12; i++)
            {
                float a = i / 12f * Mathf.PI * 2f, r = Rand(8f, 20f);
                Rock(props, o.x + Mathf.Cos(a) * r, o.y + Mathf.Sin(a) * r, Rand(1.4f, 3.2f));
            }
            Transform ex = Root(props, "Excavator", OP(o, 4f, -4f), 40f);
            Box(ex, "Tracks", new Vector3(0f, 0.6f, 0f), new Vector3(3f, 1.2f, 4.5f), c.m.metal);
            Box(ex, "Cab", new Vector3(0f, 2f, -0.5f), new Vector3(2.6f, 1.8f, 2.6f), c.m.hazard);
            Part(ex, PrimitiveType.Cube, "Boom", new Vector3(0f, 3.2f, 2.6f), new Vector3(0.6f, 0.6f, 4.5f), c.m.hazard, Quaternion.Euler(-30f, 0f, 0f));
            Box(props, "Conveyor", OP(o, -10f, 8f) + Vector3.up * 3f, new Vector3(1.4f, 0.4f, 18f), c.m.rust, 30f, -18f);
            Transform shed = House(props, "QuarryShed", new Vector3(o.x - 14f, H(o.x - 14f, o.y - 12f), o.y - 12f), 45f, 8f, 6f, 3f, c.m.concrete, _f.roofDark, 0f, 2f, 10f);
            LocalAmmo(shed, c.m, new Vector3(2f, 0.1f, -1.5f));
            Truck(props, c.m, OP(o, 10f, 10f), -60f, c.m.rust);
        }

        // 바깥 고리 감염자 구역 (미리 깔기 — 배회 무리)
        static void BattleRoyaleOuterZones()
        {
            Transform r = SpawnZoneBuilder.Root();
            int i = 100;
            void Z(string label, Vector2 o, float w, float d) =>
                SpawnZoneBuilder.Zone(r, i++, label, Ground(o.x, o.y), new Vector2(w, d), SpawnZoneKind.Common | SpawnZoneKind.Horde | SpawnZoneKind.Special, height: 18f);
            Z("공업단지", OIndustry + new Vector2(0f, -40f), 34f, 18f);
            Z("휴게소", ODiner + new Vector2(-30f, 0f), 22f, 22f);
            Z("군기지", OMilitary + new Vector2(0f, -40f), 34f, 16f);
            Z("대목장", ORanch + new Vector2(30f, 0f), 18f, 30f);
            Z("철도역", ORail + new Vector2(0f, 36f), 30f, 18f);
            Z("변전소", OSubstation + new Vector2(30f, 0f), 22f, 22f);
            Z("신도시", OSuburb + new Vector2(-44f, 0f), 18f, 34f);
            Z("채석장", OQuarry + new Vector2(0f, -36f), 26f, 18f);
            Z("북서들판", new Vector2(-120f, 160f), 34f, 30f);
            Z("남동들판", new Vector2(120f, -160f), 34f, 30f);
            Z("북동들판", new Vector2(140f, 110f), 30f, 30f);
            Z("남서들판", new Vector2(-140f, -110f), 30f, 30f);
        }
    }
}
