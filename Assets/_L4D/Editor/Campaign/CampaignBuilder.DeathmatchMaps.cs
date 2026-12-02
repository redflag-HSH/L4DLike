using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 데스매치 맵 2·3 (2026-10-11, 사용자 요청 "팀 데스매치용 맵 두 개 더") — "화물 야적장"(CampaignBuilder.Arena)과 같은 규칙:
    // 원점 기준 점대칭(서 = 알파 진영, 동 = 브라보 진영), 한쪽 절반(s = 1)을 짓고 MP/MBlock 으로 반대쪽을 똑같이. 팀당 시작 지점 6 · 개인전 12 → 8명까지.
    //
    // "폐허 도심 교차로" (L4D_ArenaDowntown, 80×60m, 해 질 녘 야외): 동서 대로(z ±7) × 남북 거리(x ±6), 가운데 = 분수대·동상.
    //   모서리 건물 넷 — 북서/남동 = 상가(1층 + 바깥 계단으로 오르는 옥상, 소총) / 북동/남서 = 2층 사무실(안쪽 계단, 2층 창으로 대로를 내려다봄, 헌팅 라이플).
    //   건물 뒤 골목(z 24~30) · 진영 옆 주차장 · 대로의 불탄 버스와 방벽.
    // "폐공장" (L4D_ArenaFactory, 74×50m 실내, 천창): 큰 홀 + 북/남 벽을 따라 캣워크(높이 3.6, 양 끝 계단) + 가운데 다리(남북 캣워크를 잇는다, 헌팅 라이플).
    //   홀 = 컨베이어(뛰어넘기)·선반·공작 기계·기둥·지게차, 북서/남동 모서리 = 제어실(지붕이 캣워크와 이어진 높은 자리), 가운데 = 프레스 기계(다리 밑).
    public static partial class CampaignBuilder
    {
        // ================= 공용 =================

        // 문·창이 뚫린 벽 (점대칭 s). alongX = 벽이 x 방향으로 뻗음(at = z 좌표), 아니면 z 방향(at = x). 두께는 at 을 가운데로.
        // holes: (from, to, lo, hi) — 길이 방향 [from, to] 구간의 높이 [lo, hi] 를 비운다 (구간끼리 겹치면 안 됨)
        static void HoleWall(Transform L, int s, string name, bool alongX, float at, float from, float to, float y0, float y1, float thick, Material mat,
            params (float a, float b, float lo, float hi)[] holes)
        {
            var list = new List<(float a, float b, float lo, float hi)>(holes);
            list.Sort((p, q) => p.a.CompareTo(q.a));
            void Seg(float a, float b, float lo, float hi)
            {
                if (b - a < 0.01f || hi - lo < 0.01f) return;
                if (alongX) MBlock(L, s, name, a, at - thick * 0.5f, b, at + thick * 0.5f, lo, hi, mat);
                else MBlock(L, s, name, at - thick * 0.5f, a, at + thick * 0.5f, b, lo, hi, mat);
            }
            float cur = from;
            foreach (var h in list)
            {
                Seg(cur, h.a, y0, y1);
                Seg(h.a, h.b, y0, Mathf.Max(y0, h.lo));
                Seg(h.a, h.b, Mathf.Min(y1, h.hi), y1);
                cur = h.b;
            }
            Seg(cur, to, y0, y1);
        }

        static GameObject MDeco(Transform parent, int s, string name, float x0, float z0, float x1, float z1, float y0, float y1, Material mat) =>
            s > 0 ? Deco(parent, name, x0, z0, x1, z1, y0, y1, mat) : Deco(parent, name, -x1, -z1, -x0, -z0, y0, y1, mat);

        // 진영 공통: 팀 색 바닥·깃발·탄약·조명 + 팀 시작 지점 6 (뒤 4 + 앞 2). x0..x1 = 진영 안쪽 (서쪽 기준), backX = 뒤 벽 안쪽 면
        static void TeamBase(Transform L, Transform props, Mats m, ArenaPoints pts, int s, float x0, float x1, float backX, float spawnX, float frontSpawnX)
        {
            int team = s > 0 ? 0 : 1;
            Color tc = GameRules.TeamColors[team];
            Material teamMat = Mat(team == 0 ? "A_TeamAlpha" : "A_TeamBravo", tc * 0.45f, 0.2f, 0f, tc * 0.12f);
            Vector3 a = MP(s, x0, 0f, 0f), b = MP(s, x1, 0f, 0f);
            Deco(L, "TeamFloor", Mathf.Min(a.x, b.x), -8.6f, Mathf.Max(a.x, b.x), 8.6f, 0.005f, 0.02f, teamMat);
            Part(props, PrimitiveType.Cube, "TeamBanner", MP(s, backX + 0.1f, 2.4f, 0f), new Vector3(0.05f, 1.6f, 6f), teamMat);
            AmmoPile(props, m, MP(s, backX + 1.4f, 0f, 0f));
            Fluorescent(props, m, MP(s, (x0 + x1) * 0.5f, 3.5f, 0f));
            List<(Vector3, float)> teamList = s > 0 ? pts.teamA : pts.teamB;
            foreach (float z in new[] { -5f, -1.7f, 1.7f, 5f })
                teamList.Add((MP(s, spawnX, 0.05f, z), MY(s, 90f)));
            teamList.Add((MP(s, frontSpawnX, 0.05f, -6.5f), MY(s, 90f)));
            teamList.Add((MP(s, frontSpawnX, 0.05f, 6.5f), MY(s, 90f)));
        }

        static void AddFfa(ArenaPoints pts, int s, params (float x, float y, float z)[] list)
        {
            foreach ((float x, float y, float z) in list)
            {
                Vector3 p = MP(s, x, y + 0.05f, z);
                pts.ffa.Add((p, Mathf.Atan2(-p.x, -p.z) * Mathf.Rad2Deg));
            }
        }

        static void AddRoam(ArenaPoints pts, int s, params (float x, float y, float z)[] list)
        {
            foreach ((float x, float y, float z) in list) pts.roam.Add(MP(s, x, y, z));
        }

        // ================= 맵 2: 폐허 도심 교차로 =================

        [MenuItem("L4DLike/Build Arena 2 (데스매치 맵: 폐허 도심 교차로)", priority = 9)]
        public static void BuildDowntown() =>
            BuildDeathmatchScene(2020, "폐허 도심 교차로", "L4D_ArenaDowntown_NavMesh", "Downtown_Minimap", L4DSceneBuilder.DowntownPath,
                new Vector2(-44f, -44f), 88f, DowntownLevel, "Downtown");

        static void DowntownLevel(Ctx c, ArenaPoints pts)
        {
            // 해 질 녘: 낮고 붉은 햇빛, 긴 그림자, 옅은 안개
            Lighting(new Color(1f, 0.72f, 0.48f), 1.15f, new Vector3(22f, -60f, 0f),
                new Color(0.5f, 0.48f, 0.56f), new Color(0.42f, 0.36f, 0.34f), new Color(0.16f, 0.13f, 0.12f), new Color(0.58f, 0.5f, 0.46f), 0.008f);
            Mats m = c.m;
            Transform L = c.level;
            Transform props = new GameObject("Props").transform;
            props.SetParent(L, false);

            Block(L, "Ground", -46f, -36f, 46f, 36f, -0.5f, 0f, m.asphalt);
            // 대로 가운데 점선 (교차로 밖)
            for (float x = -30f; x < -8f; x += 6f)
            {
                Deco(L, "LaneDash", x, -0.12f, x + 3f, 0.12f, 0.001f, 0.012f, m.laneWhite);
                Deco(L, "LaneDash", -x - 3f, -0.12f, -x, 0.12f, 0.001f, 0.012f, m.laneWhite);
            }
            DowntownHalf(c, props, pts, 1);
            DowntownHalf(c, props, pts, -1);
            DowntownCenter(c, props, pts);
        }

        // s = 1: 서쪽 진영 + 대로 서쪽 + 북쪽 띠 전체(주차장·상가·남북 거리·사무실·골목) / s = -1: 그 점대칭
        static void DowntownHalf(Ctx c, Transform props, ArenaPoints pts, int s)
        {
            Mats m = c.m;
            Transform L = c.level;
            GameDatabase db = c.db;
            const float wt = 0.3f;

            // ---- 둘레: 북쪽 건물 벽면(12m, 창) + 진영 뒤 담 ----
            if (s > 0) Building(L, m, "Facade", -46f, 30f, 46f, 36f, 12f, m.beige, faceZ: 30f);
            else Building(L, m, "Facade", -46f, -36f, 46f, -30f, 12f, m.beige, faceZ: -30f);
            MBlock(L, s, "WallBack", -41f, -30f, -40f, 30f, 0f, 6f, m.concrete);
            if (s > 0) InvisibleWall(L, "BoundW", -41f, -30f, -40f, 30f, 6f, 16f);
            else InvisibleWall(L, "BoundE", 40f, -30f, 41f, 30f, 6f, 16f);

            // ---- 진영: 지붕 덮인 버스 터미널 입구 (뒤 = 담, 옆 벽, 앞이 열림) ----
            MBlock(L, s, "BaseRoof", -40f, -9f, -31f, 9f, 3.6f, 3.9f, m.metal);
            MBlock(L, s, "BaseWall", -40f, 8.6f, -31f, 9f, 0f, 3.6f, m.brick);
            MBlock(L, s, "BaseWall", -40f, -9f, -31f, -8.6f, 0f, 3.6f, m.brick);
            TeamBase(L, props, m, pts, s, -40f, -31f, -40f, -37.5f, -33.5f);
            Jersey(props, m, MP(s, -28.5f, 0f, -4.5f), true);
            Jersey(props, m, MP(s, -28.5f, 0f, 4.5f), true);

            // ---- 대로 서쪽 (z -7..7): 불탄 버스·방벽·차 ----
            Truck(props, m, MP(s, -16f, 0f, 3f), MY(s, 90f), m.containerOrange);
            Jersey(props, m, MP(s, -9f, 0f, -2.5f), true);
            Jersey(props, m, MP(s, -26.5f, 0f, -2f), true);
            Car(props, m, MP(s, -21f, 0f, -4.4f), MY(s, 80f));
            Barrel(props, m, MP(s, -11.5f, 0f, 5.3f));
            Barrel(props, m, MP(s, -12.2f, 0f, 5.9f));
            Barrel(props, m, MP(s, -11.2f, 0f, 6.1f));
            Box(props, "Crate", MP(s, -25.5f, 0.5f, 5f), Vector3.one, m.crate, 20f);
            AmmoPile(props, m, MP(s, -9.5f, 0f, 5.6f));
            ArenaItem(props, MP(s, -18f, 0f, -6.2f), ItemType.Pills, 25f);
            ArenaThrow(props, MP(s, -17.2f, 0f, -6.2f), ThrowableType.Smoke, 40f);

            // ---- 보도 + 가로등 ----
            MBlock(L, s, "Sidewalk", -30f, 7f, -6f, 11f, 0f, 0.12f, m.sidewalk);
            MBlock(L, s, "Sidewalk", -11f, 11f, -6f, 24f, 0f, 0.12f, m.sidewalk);
            MBlock(L, s, "Sidewalk", 6f, 7f, 30f, 11f, 0f, 0.12f, m.sidewalk);
            MBlock(L, s, "Sidewalk", 6f, 11f, 11f, 24f, 0f, 0.12f, m.sidewalk);
            Lamp(props, m, MP(s, -18f, 0.12f, 8f), true);
            Lamp(props, m, MP(s, 18f, 0.12f, 8f), true);

            // ---- 북서 상가 (x -27..-11, z 11..24, 높이 3.8) + 바깥 계단으로 오르는 옥상 ----
            HoleWall(L, s, "ShopS", true, 11f, -27f, -11f, 0f, 3.8f, wt, m.brick, (-23f, -20.6f, 0f, 2.4f), (-19.5f, -17f, 1f, 2.4f), (-16f, -13.6f, 0f, 2.4f));
            HoleWall(L, s, "ShopN", true, 24f, -27f, -11f, 0f, 3.8f, wt, m.brick, (-20f, -17.6f, 0f, 2.4f));
            HoleWall(L, s, "ShopW", false, -27f, 11f, 24f, 0f, 3.8f, wt, m.brick, (14f, 16.4f, 0f, 2.4f));
            HoleWall(L, s, "ShopE", false, -11f, 11f, 24f, 0f, 3.8f, wt, m.brick, (16f, 18.4f, 0f, 2.4f), (20f, 22.5f, 1.1f, 2.2f));
            MBlock(L, s, "ShopRoof", -27.15f, 10.85f, -10.85f, 24.15f, 3.8f, 4.1f, m.roof);
            MBlock(L, s, "ShopParapet", -27.15f, 10.85f, -10.85f, 11.05f, 4.1f, 5f, m.concrete);
            MBlock(L, s, "ShopParapet", -11.05f, 10.85f, -10.85f, 24.15f, 4.1f, 5f, m.concrete);
            MBlock(L, s, "ShopParapet", -27.15f, 10.85f, -26.95f, 24.15f, 4.1f, 5f, m.concrete);
            MBlock(L, s, "ShopParapet", -23.5f, 23.95f, -10.85f, 24.15f, 4.1f, 5f, m.concrete);
            MBlock(L, s, "ShopLanding", -27.15f, 24.15f, -23.5f, 28.6f, 3.8f, 4.1f, m.metal);
            MBlock(L, s, "ShopLandingRail", -27.15f, 28.4f, -23.5f, 28.6f, 4.1f, 5f, m.metal);
            MBlock(L, s, "ShopLandingRail", -27.15f, 24.15f, -26.95f, 28.6f, 4.1f, 5f, m.metal);
            Box(L, "LandingPost", MP(s, -26.9f, 1.9f, 28.4f), new Vector3(0.25f, 3.8f, 0.25f), m.pole);
            Box(L, "LandingPost", MP(s, -23.7f, 1.9f, 28.4f), new Vector3(0.25f, 3.8f, 0.25f), m.pole);
            Ramp(L, "ShopStairs", MP(s, -12f, 0f, 27.55f), MP(s, -23.5f, 4.1f, 27.55f), 1.8f, m.metal);
            MBlock(L, s, "ShopShelf", -24f, 16f, -21f, 16.6f, 0f, 1.8f, m.shelf);
            MBlock(L, s, "ShopShelf", -24f, 20f, -21f, 20.6f, 0f, 1.8f, m.shelf);
            MBlock(L, s, "ShopShelf", -17f, 19f, -14f, 19.6f, 0f, 1.8f, m.shelf);
            MBlock(L, s, "ShopCounter", -14.5f, 13.8f, -12.2f, 14.6f, 0f, 1f, m.table);
            Fluorescent(props, m, MP(s, -22f, 3.7f, 18f));
            Fluorescent(props, m, MP(s, -15f, 3.7f, 15.5f));
            ArenaWeapon(props, m, MP(s, -19f, 0f, 22.3f), db.pumpShotgun, 30f);
            ArenaWeapon(props, m, MP(s, -15f, 4.1f, 17.5f), db.assaultRifle, 30f);
            ArenaItem(props, MP(s, -25.5f, 0f, 12.5f), ItemType.Medkit, 40f);
            ArenaThrow(props, MP(s, -24.7f, 0f, 12.5f), ThrowableType.Frag, 45f);
            Box(L, "RoofCrate", MP(s, -21f, 4.6f, 13f), Vector3.one, m.crate);

            // ---- 북동 2층 사무실 (x 11..27, z 11..24, 높이 7.6): 1층 문 넷, 2층 = 남쪽 절반(대로 쪽 창), 안쪽 계단 ----
            HoleWall(L, s, "OfficeS", true, 11f, 11f, 27f, 0f, 3.6f, wt, m.darkWall, (16f, 18.4f, 0f, 2.4f), (21f, 24f, 1.1f, 2.2f));
            HoleWall(L, s, "OfficeS2", true, 11f, 11f, 27f, 3.6f, 7.6f, wt, m.darkWall, (12.5f, 15f, 4.6f, 6f), (17.5f, 20f, 4.6f, 6f), (22f, 24.5f, 4.6f, 6f));
            HoleWall(L, s, "OfficeW", false, 11f, 11f, 24f, 0f, 3.6f, wt, m.darkWall, (13f, 16f, 1.1f, 2.2f), (19f, 21.4f, 0f, 2.4f));
            HoleWall(L, s, "OfficeW2", false, 11f, 11f, 24f, 3.6f, 7.6f, wt, m.darkWall, (12.5f, 16f, 4.6f, 6f));
            HoleWall(L, s, "OfficeN", true, 24f, 11f, 27f, 0f, 7.6f, wt, m.darkWall, (14f, 16.4f, 0f, 2.4f));
            HoleWall(L, s, "OfficeE", false, 27f, 11f, 24f, 0f, 3.6f, wt, m.darkWall, (13f, 15.4f, 0f, 2.4f));
            HoleWall(L, s, "OfficeE2", false, 27f, 11f, 24f, 3.6f, 7.6f, wt, m.darkWall, (12.5f, 16f, 4.6f, 6f));
            MBlock(L, s, "OfficeFloor2", 11.15f, 11.15f, 26.85f, 17f, 3.6f, 3.9f, m.floor);
            MBlock(L, s, "OfficeRail", 11.15f, 16.85f, 24.6f, 17f, 3.9f, 4.9f, m.metal);
            Ramp(L, "OfficeStairs", MP(s, 25.6f, 0f, 23.4f), MP(s, 25.6f, 3.9f, 17f), 1.6f, m.metal);
            MBlock(L, s, "OfficeRoof", 10.85f, 10.85f, 27.15f, 24.15f, 7.6f, 7.9f, m.roof);
            Box(L, "Desk", MP(s, 14f, 0.4f, 21f), new Vector3(2f, 0.8f, 1f), m.table);
            Box(L, "Desk", MP(s, 21f, 0.4f, 13.5f), new Vector3(2f, 0.8f, 1f), m.table);
            MBlock(L, s, "OfficeShelf", 17f, 23.25f, 22f, 23.85f, 0f, 2.2f, m.shelf);
            Box(L, "Crate", MP(s, 14.5f, 4.4f, 15.6f), Vector3.one, m.crate);
            Box(L, "Crate", MP(s, 22.2f, 4.4f, 15.6f), Vector3.one, m.crate);
            Fluorescent(props, m, MP(s, 18f, 3.5f, 14f));
            Fluorescent(props, m, MP(s, 18f, 7.45f, 14f));
            ArenaWeapon(props, m, MP(s, 19f, 3.9f, 13.6f), db.huntingRifle, 45f);
            ArenaItem(props, MP(s, 23.8f, 0f, 21.5f), ItemType.Medkit, 40f);

            // ---- 남북 거리 북쪽 (x -6..6) + 건물 뒤 골목 (z 24..30) ----
            Car(props, m, MP(s, -3.4f, 0f, 16f), MY(s, 8f));
            Jersey(props, m, MP(s, 2.8f, 0f, 21f), false);
            Box(props, "Dumpster", MP(s, 4.2f, 0.7f, 27.5f), new Vector3(1.4f, 1.4f, 2.4f), m.dumpster);
            Box(props, "Crate", MP(s, 8.5f, 0.5f, 27.6f), Vector3.one, m.crate, 12f);
            Box(props, "Crate", MP(s, 9.6f, 0.5f, 27.3f), Vector3.one, m.crate, 40f);
            ArenaGear(props, db, MP(s, 0f, 0f, 12.5f), "Armor_Plate", 60f);
            ArenaGear(props, db, MP(s, -1.5f, 0f, 27f), "Armor_Light", 45f);
            Lamp(props, m, MP(s, 0f, 0f, 29.3f), true);

            // ---- 주차장: 진영 북쪽(x -40..-30) / 반대편 진영 북쪽(x 30..40) ----
            Car(props, m, MP(s, -35f, 0f, 14f), MY(s, 0f));
            Car(props, m, MP(s, -36.5f, 0f, 22.5f), MY(s, 180f));
            Jersey(props, m, MP(s, -31.8f, 0f, 18.5f), true);
            Box(props, "Crate", MP(s, -38.5f, 0.5f, 27.5f), Vector3.one, m.crate, 8f);
            Truck(props, m, MP(s, 35.5f, 0f, 22f), MY(s, 0f), m.containerGreen);
            Car(props, m, MP(s, 33f, 0f, 12.5f), MY(s, 90f));
            AmmoPile(props, m, MP(s, 38.5f, 0f, 28f));
            Barrel(props, m, MP(s, 31.5f, 0f, 27f));
            Barrel(props, m, MP(s, 32.2f, 0f, 27.6f));

            AddFfa(pts, s, (-35.5f, 0f, 18.5f), (-19f, 0f, 18f), (-1.5f, 0f, 22f), (18f, 0f, 20.5f), (35f, 0f, 28f), (-15f, 0f, -4.5f));
            AddRoam(pts, s, (-26f, 0f, 0f), (-15f, 0f, -1f), (-8f, 0f, 3.5f), (-35f, 0f, 18f), (-19f, 0f, 18f), (-19f, 4.1f, 17f),
                (0.5f, 0f, 17f), (1f, 0f, 26f), (-20f, 0f, 25.3f), (18f, 0f, 20.5f), (16f, 3.9f, 14f), (35f, 0f, 28f));
        }

        // 가운데 교차로: 분수대(낮은 벽 0.7m, 북·남이 트임) + 동상 + 차 두 대
        static void DowntownCenter(Ctx c, Transform props, ArenaPoints pts)
        {
            Mats m = c.m;
            Transform L = c.level;
            foreach (int s in new[] { 1, -1 })
            {
                MBlock(L, s, "FountainWall", -3f, 2.6f, -0.8f, 3f, 0f, 0.7f, m.marble);
                MBlock(L, s, "FountainWall", 0.8f, 2.6f, 3f, 3f, 0f, 0.7f, m.marble);
                MBlock(L, s, "FountainWall", -3f, -3f, -2.6f, 3f, 0f, 0.7f, m.marble);
            }
            Deco(L, "FountainWater", -2.6f, -2.6f, 2.6f, 2.6f, 0.02f, 0.12f, m.fountain);
            Box(L, "Plinth", new Vector3(0f, 0.4f, 0f), new Vector3(1.6f, 0.8f, 1.6f), m.marble);
            Box(L, "Statue", new Vector3(0f, 2.2f, 0f), new Vector3(0.9f, 2.8f, 0.9f), m.marble);
            Car(props, m, new Vector3(4.6f, 0f, 5.2f), 30f);
            Car(props, m, new Vector3(-4.6f, 0f, -5.2f), 210f);
            pts.roam.Add(new Vector3(0f, 0f, 5f));
            pts.roam.Add(new Vector3(0f, 0f, -5f));
            pts.roam.Add(new Vector3(1.8f, 0f, 0f));
            pts.roam.Add(new Vector3(-1.8f, 0f, 0f));
        }

        // ================= 맵 3: 폐공장 =================

        const float FactoryH = 10f, CatwalkY = 3.6f;

        [MenuItem("L4DLike/Build Arena 3 (데스매치 맵: 폐공장)", priority = 10)]
        public static void BuildFactory() =>
            BuildDeathmatchScene(3030, "폐공장", "L4D_ArenaFactory_NavMesh", "Factory_Minimap", L4DSceneBuilder.FactoryPath,
                new Vector2(-40f, -40f), 80f, FactoryLevel, "Factory");

        [MenuItem("L4DLike/Build All Deathmatch Maps (데스매치 맵 3개)", priority = 11)]
        public static void BuildAllDeathmatchMaps()
        {
            BuildArena();
            BuildDowntown();
            BuildFactory();
        }

        static void FactoryLevel(Ctx c, ArenaPoints pts)
        {
            // 흐린 낮: 천창 띠로 들어오는 햇빛 + 형광등, 실내라 안개는 옅게
            Lighting(new Color(0.95f, 0.93f, 0.88f), 1.1f, new Vector3(64f, -25f, 0f),
                new Color(0.32f, 0.33f, 0.37f), new Color(0.24f, 0.24f, 0.25f), new Color(0.1f, 0.1f, 0.1f), new Color(0.22f, 0.22f, 0.24f), 0.01f);
            Mats m = c.m;
            Transform L = c.level;
            Transform props = new GameObject("Props").transform;
            props.SetParent(L, false);

            Block(L, "Floor", -40f, -28f, 40f, 28f, -0.5f, 0f, m.concrete);
            Block(L, "WallN", -38f, 25f, 38f, 26f, 0f, FactoryH, m.darkWall);
            Block(L, "WallS", -38f, -26f, 38f, -25f, 0f, FactoryH, m.darkWall);
            Block(L, "WallW", -38f, -26f, -37f, 26f, 0f, FactoryH, m.darkWall);
            Block(L, "WallE", 37f, -26f, 38f, 26f, 0f, FactoryH, m.darkWall);
            // 지붕: 띠 다섯 + 천창 네 줄 (미니맵을 구울 땐 끈다)
            foreach ((float z0, float z1) in new[] { (-26f, -19f), (-16f, -6f), (-3f, 3f), (6f, 16f), (19f, 26f) })
                _minimapHide.Add(Block(L, "Roof", -38f, z0, 38f, z1, FactoryH, FactoryH + 0.4f, m.roof).GetComponent<Collider>());
            for (float x = -30f; x <= 30f; x += 10f)
                Deco(L, "Truss", x - 0.2f, -25f, x + 0.2f, 25f, 8.8f, 9.2f, m.metal);
            // 바닥 안전선
            foreach (float z in new[] { -19.2f, 19f })
                Deco(L, "FloorLine", -30f, z, 30f, z + 0.2f, 0.001f, 0.012f, m.hazard);

            FactoryHalf(c, props, pts, 1);
            FactoryHalf(c, props, pts, -1);
            FactoryCenter(c, props, pts);
            Reverb(c, "Factory", new Vector3(0f, 3f, 0f), 12f, 40f, AudioReverbPreset.Hangar);
        }

        // s = 1: 서쪽 진영 + 서쪽 홀(x -30..-4) + 북쪽 캣워크 띠 전체 / s = -1: 그 점대칭
        static void FactoryHalf(Ctx c, Transform props, ArenaPoints pts, int s)
        {
            Mats m = c.m;
            Transform L = c.level;
            GameDatabase db = c.db;

            // ---- 진영: 출하장 (뒤 = 셔터 벽, 옆 벽, 덮개) ----
            MBlock(L, s, "BaseWall", -37f, 8.6f, -30f, 9f, 0f, 3.6f, m.brick);
            MBlock(L, s, "BaseWall", -37f, -9f, -30f, -8.6f, 0f, 3.6f, m.brick);
            MBlock(L, s, "BaseRoof", -37f, -9f, -30f, 9f, 3.6f, 3.9f, m.metal);
            Part(props, PrimitiveType.Cube, "Shutter", MP(s, -36.97f, 2.2f, 0f), new Vector3(0.04f, 4.4f, 6.5f), m.shutter);
            TeamBase(L, props, m, pts, s, -37f, -30f, -37f, -34.5f, -31.5f);
            Jersey(props, m, MP(s, -27.5f, 0f, -4.5f), true);
            Jersey(props, m, MP(s, -27.5f, 0f, 4.5f), true);

            // ---- 북쪽 캣워크 (z 20.4..25, 높이 3.6) + 양 끝 계단 + 기둥, 아래는 창고 ----
            MBlock(L, s, "Catwalk", -26f, 20.4f, 26f, 25f, CatwalkY - 0.3f, CatwalkY, m.metal);
            // 안쪽 난간: 제어실 지붕 다리(x -25..-23)와 가운데 다리(x ±1.6) 자리는 비움
            MBlock(L, s, "CatwalkRail", -26f, 20.4f, -25f, 20.55f, CatwalkY, CatwalkY + 1f, m.metal);
            MBlock(L, s, "CatwalkRail", -23f, 20.4f, -1.6f, 20.55f, CatwalkY, CatwalkY + 1f, m.metal);
            MBlock(L, s, "CatwalkRail", 1.6f, 20.4f, 26f, 20.55f, CatwalkY, CatwalkY + 1f, m.metal);
            foreach (float x in new[] { -26f, 25.85f })
            {
                MBlock(L, s, "CatwalkEnd", x, 20.4f, x + 0.15f, 21.6f, CatwalkY, CatwalkY + 1f, m.metal);
                MBlock(L, s, "CatwalkEnd", x, 23.8f, x + 0.15f, 25f, CatwalkY, CatwalkY + 1f, m.metal);
            }
            foreach (float x in new[] { -24f, -16f, -8f, 8f, 16f, 24f })
                Box(L, "CatwalkPost", MP(s, x, (CatwalkY - 0.3f) * 0.5f, 20.6f), new Vector3(0.25f, CatwalkY - 0.3f, 0.25f), m.pole);
            Ramp(L, "CatwalkStairs", MP(s, -33f, 0f, 22.7f), MP(s, -26f, CatwalkY, 22.7f), 2f, m.metal);
            Ramp(L, "CatwalkStairs", MP(s, 33f, 0f, 22.7f), MP(s, 26f, CatwalkY, 22.7f), 2f, m.metal);
            Box(props, "Crate", MP(s, -20f, 0.5f, 23.5f), Vector3.one, m.crate, 10f);
            Box(props, "Crate", MP(s, -19f, 0.5f, 23.8f), Vector3.one, m.crate, 35f);
            Box(props, "Crate", MP(s, 12f, 0.5f, 23.8f), Vector3.one, m.crate, 5f);
            Box(props, "Pallets", MP(s, 18f, 0.55f, 23.6f), new Vector3(1.2f, 1.1f, 1.2f), m.pallet);
            ArenaGear(props, db, MP(s, -6f, 0f, 23f), "Armor_Light", 45f);
            ArenaWeapon(props, m, MP(s, -15f, CatwalkY, 23.5f), db.assaultRifle, 30f);

            // ---- 북서 제어실 (x -30..-22, z 12..19.4): 지붕 = 캣워크와 이어진 높은 자리 ----
            HoleWall(L, s, "CtrlS", true, 12f, -30f, -22f, 0f, 3.3f, 0.3f, m.saferoomWall, (-28f, -24f, 1.1f, 2.1f));
            HoleWall(L, s, "CtrlE", false, -22f, 12f, 19.4f, 0f, 3.3f, 0.3f, m.saferoomWall, (14.5f, 16.9f, 0f, 2.4f));
            HoleWall(L, s, "CtrlN", true, 19.4f, -30f, -22f, 0f, 3.3f, 0.3f, m.saferoomWall);
            HoleWall(L, s, "CtrlW", false, -30f, 12f, 19.4f, 0f, 3.3f, 0.3f, m.saferoomWall, (14f, 16.4f, 0f, 2.4f));
            MBlock(L, s, "CtrlRoof", -30.15f, 11.85f, -21.85f, 19.55f, 3.3f, 3.6f, m.metal);
            MBlock(L, s, "CtrlBridge", -25f, 19.55f, -23f, 20.4f, 3.3f, 3.6f, m.metal);
            MBlock(L, s, "CtrlRail", -30.15f, 11.85f, -21.85f, 12.05f, 3.6f, 4.5f, m.metal);
            MBlock(L, s, "CtrlRail", -22.05f, 11.85f, -21.85f, 19.55f, 3.6f, 4.5f, m.metal);
            MBlock(L, s, "CtrlDesk", -29.5f, 13f, -27f, 14f, 0f, 0.9f, m.table);
            Fluorescent(props, m, MP(s, -26f, 3.2f, 15.7f));
            ArenaWeapon(props, m, MP(s, -27.5f, 0f, 17.5f), db.pumpShotgun, 30f);
            ArenaItem(props, MP(s, -24f, 0f, 18.5f), ItemType.Medkit, 40f);
            ArenaThrow(props, MP(s, -23.2f, 0f, 18.5f), ThrowableType.Frag, 45f);

            // ---- 서쪽 홀 (x -30..-4): 컨베이어·선반·공작 기계·기둥·지게차 ----
            MBlock(L, s, "Conveyor", -25f, 7.4f, -17.5f, 8.6f, 0f, 0.9f, m.metal);
            MBlock(L, s, "Conveyor", -15f, 7.4f, -7f, 8.6f, 0f, 0.9f, m.metal);
            MDeco(L, s, "ConveyorBelt", -25f, 7.55f, -17.5f, 8.45f, 0.9f, 0.93f, m.rubble);
            MDeco(L, s, "ConveyorBelt", -15f, 7.55f, -7f, 8.45f, 0.9f, 0.93f, m.rubble);
            MBlock(L, s, "Rack", -24f, -6.6f, -16f, -5.8f, 0f, 2.6f, m.shelf);
            Box(props, "Crate", MP(s, -22f, 3.1f, -6.2f), Vector3.one, m.crate, 10f);
            Box(props, "Crate", MP(s, -18.5f, 3.1f, -6.2f), Vector3.one, m.crate, 25f);
            Box(L, "Machine", MP(s, -20f, 0.75f, 1.5f), new Vector3(2.6f, 1.5f, 1.4f), m.rust);
            Box(L, "Machine", MP(s, -11f, 0.75f, -2.5f), new Vector3(1.6f, 1.5f, 2.6f), m.rust);
            Box(L, "Machine", MP(s, -26f, 0.75f, -13f), new Vector3(2.6f, 1.5f, 1.6f), m.rust);
            Box(L, "BigMachine", MP(s, -14f, 1.2f, 13.5f), new Vector3(3f, 2.4f, 2.2f), m.metal);
            foreach ((float x, float z) in new[] { (-24f, -12f), (-10f, -12f), (-24f, 4.5f), (-10f, 4.5f) })
                Box(L, "Pillar", MP(s, x, FactoryH * 0.5f, z), new Vector3(0.8f, FactoryH, 0.8f), m.concrete);
            Forklift(props, m, MP(s, -7f, 0f, 14f), MY(s, 30f));
            Barrel(props, m, MP(s, -6.5f, 0f, -15f));
            Barrel(props, m, MP(s, -7.2f, 0f, -15.6f));
            Barrel(props, m, MP(s, -6f, 0f, -16.2f));
            AmmoPile(props, m, MP(s, -12f, 0f, -17f));
            ArenaItem(props, MP(s, -18f, 0f, 16.5f), ItemType.Pills, 25f);
            ArenaThrow(props, MP(s, -17.2f, 0f, 16.5f), ThrowableType.Smoke, 40f);
            Fluorescent(props, m, MP(s, -20f, 6f, -2f));
            Fluorescent(props, m, MP(s, -9f, 6f, -10f));
            Fluorescent(props, m, MP(s, -9f, 6f, 10f));

            AddFfa(pts, s, (-34f, 0f, 15f), (-26f, 0f, 16f), (-18f, 0f, -10f), (-10f, CatwalkY, 22.5f), (-8f, 0f, 2f), (-20f, 0f, 18f));
            AddRoam(pts, s, (-27f, 0f, 0f), (-20f, 0f, -10f), (-8f, 0f, 4f), (-16f, 0f, 10f), (-26f, 0f, 16f), (-26f, CatwalkY, 15.5f),
                (-10f, CatwalkY, 22.5f), (-34f, 0f, 18f), (-6f, 0f, 23f), (-9f, 0f, -13f));
        }

        // 가운데: 남북 캣워크를 잇는 다리(헌팅 라이플) + 다리 밑 프레스 기계 + 판형 방탄복 두 벌(다리 밑, 양 팀에서 같은 거리)
        static void FactoryCenter(Ctx c, Transform props, ArenaPoints pts)
        {
            Mats m = c.m;
            Transform L = c.level;
            GameDatabase db = c.db;
            Block(L, "Bridge", -1.6f, -20.4f, 1.6f, 20.4f, CatwalkY - 0.3f, CatwalkY, m.metal);
            Block(L, "BridgeRail", -1.6f, -20.4f, -1.45f, 20.4f, CatwalkY, CatwalkY + 1f, m.metal);
            Block(L, "BridgeRail", 1.45f, -20.4f, 1.6f, 20.4f, CatwalkY, CatwalkY + 1f, m.metal);
            foreach (float z in new[] { -14f, -7f, 7f, 14f })
            foreach (float x in new[] { -1.4f, 1.4f })
                Box(L, "BridgePost", new Vector3(x, (CatwalkY - 0.3f) * 0.5f, z), new Vector3(0.2f, CatwalkY - 0.3f, 0.2f), m.pole);
            Block(L, "Press", -4f, -2.5f, 4f, 2.5f, 0f, 2.6f, m.rust);
            Part(props, PrimitiveType.Cube, "PressHead", new Vector3(0f, 2.75f, 0f), new Vector3(3f, 0.3f, 2f), m.hazard);
            Box(L, "Crate", new Vector3(3f, 0.5f, 9f), Vector3.one, m.crate, 15f);
            Box(L, "Crate", new Vector3(-3f, 0.5f, -9f), Vector3.one, m.crate, 195f);
            ArenaWeapon(props, m, new Vector3(0f, CatwalkY, 0f), db.huntingRifle, 45f);
            ArenaGear(props, db, new Vector3(0f, 0f, 11f), "Armor_Plate", 60f);
            ArenaGear(props, db, new Vector3(0f, 0f, -11f), "Armor_Plate", 60f);
            Fluorescent(props, m, new Vector3(0f, 6.5f, 0f));
            pts.roam.Add(new Vector3(0f, CatwalkY, 7f));
            pts.roam.Add(new Vector3(0f, CatwalkY, -7f));
            pts.roam.Add(new Vector3(-2.8f, 0f, 6f));
            pts.roam.Add(new Vector3(2.8f, 0f, -6f));
        }

        // 지게차 (몸체·보호대·마스트·포크)
        static void Forklift(Transform parent, Mats m, Vector3 pos, float yaw)
        {
            Transform t = Root(parent, "Forklift", pos, yaw);
            Box(t, "Body", new Vector3(0f, 0.75f, 0f), new Vector3(1.2f, 1.5f, 2.2f), m.hazard);
            Box(t, "Cage", new Vector3(0f, 1.9f, -0.2f), new Vector3(1.1f, 0.8f, 1.2f), m.pole);
            Box(t, "Mast", new Vector3(0f, 1.3f, 1.25f), new Vector3(0.9f, 2.6f, 0.15f), m.pole);
            Box(t, "Forks", new Vector3(0f, 0.15f, 1.75f), new Vector3(0.8f, 0.08f, 1f), m.pole);
        }
    }
}
