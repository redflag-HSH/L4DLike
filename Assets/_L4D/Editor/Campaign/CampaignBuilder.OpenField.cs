using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 오픈 미션 "외곽 농촌 지대" (MW3 오픈 전투 미션식): 320m 지형 위 거점들, 목표 3개를 순서 자유로 → 헬기 탈출.
    //   지형 = Unity Terrain: 완만한 언덕(fbm) + 급수탑/통신 기지 언덕 + 가장자리 둑. 도로와 거점 자리는 평평하게 다듬고 흙/아스팔트를 칠한다.
    //   좌표: 플레이 영역 x,z ∈ [-140, 140] (보이지 않는 벽 ±141, 그 밖은 나무 + 둑), 남쪽 끝(0,-122)에서 출발.
    //   거점: 출발 지점(S) · 급수탑 언덕(SW, 목표 C) · 농장(E, 목표 A) · 주유소(교차로 NE) · 마을+교회(W, 목표 B) · 통신 기지(N 언덕) · 헬기 착륙장(NW, 탈출) · 추락 헬기(S)
    //   목표: A 발전기 가동(홀드 4초 → 패닉) / B 교회 중계기 업로드(방어 45초) / C 급수탑 안테나 정렬(홀드 8초)
    public static partial class CampaignBuilder
    {
        // 크기는 빌드마다 정한다 (SetFieldSize — 지금은 오픈 미션·모닥불 모두 아래 기본값)
        static float FieldHalf = 160f, PlayHalf = 140f;
        const float FieldHeight = 40f;
        static int HeightRes = 257, AlphaRes = 512;
        // 오픈 필드 맵 변형 (2026-11-06): 0 외곽 농촌 지대 · 1 산간 벌목장 · 2 사막 정유 기지 — 같은 빌더 위에 지형·거점·식생·조명을 맵마다
        //   (CampaignBuilder.FieldLogging / .FieldDesert). 오픈 미션이 쓰고, 모닥불(PVP)이 벌목장을 설원으로 바꿔 쓴다 (CampaignBuilder.Holdout)
        static int _fieldMap;
        public static readonly string[] FieldMapNames = { "외곽 농촌 지대", "산간 벌목장", "사막 정유 기지" };
        static readonly int[] FieldSeeds = { 77, 1213, 4021 };
        // 씬·에셋 이름 뒤에 붙는 번호 (농촌 = 없음, 벌목장 = 2, 사막 = 3)
        static string FieldSuffix(int map) => map <= 0 ? "" : (map + 1).ToString();

        static void SetFieldSize(float fieldHalf, float playHalf, int heightRes, int alphaRes)
        {
            FieldHalf = fieldHalf;
            PlayHalf = playHalf;
            HeightRes = heightRes;
            AlphaRes = alphaRes;
        }

        struct Pad
        {
            public Vector2 c;
            public float r, h;
        }

        struct Road
        {
            public Vector2[] pts;
            public float half;
            public bool dirt;
            public bool poles; // 길가 전봇대 (새 맵 — 농촌은 동서 도로 규칙)
        }

        class Field
        {
            public Terrain terrain;
            public readonly List<Pad> pads = new List<Pad>();
            public readonly List<Road> roads = new List<Road>();
            public readonly List<Rect> plots = new List<Rect>(); // 밭 (흙)
            public float sx, sz;
            public Material trunk, leafA, leafB, leafC, rock, barnRed, whitePaint, stone, roofTile, roofDark, hay, olive, sandbag, slab, mark, heli, wood, crop, plaster, steel;
        }

        static Field _f;
        // 지형 데이터 에셋 이름 — 씬마다 따로 (같은 경로를 지우고 다시 만들면 다른 씬의 지형이 바뀐다). 모닥불이 바꿔 부른다
        static string _terrainAsset = "L4D_OpenField_TerrainData";
        // 이번 빌드에서 지은 집 (루트, 폭, 깊이) — 모닥불이 실내 전리품을 놓는다
        static readonly List<(Transform root, float w, float d)> _houses = new List<(Transform, float, float)>();
        // 집마다 문 자리 (문 x · 폭 · 깊이 · 높이) — LockHouse 가 그 출입구에 열쇠 문을 단다
        static readonly Dictionary<Transform, (float doorX, float doorW, float d, float h)> _houseDoors = new Dictionary<Transform, (float, float, float, float)>();

        [MenuItem("L4DLike/Build Open Mission (외곽 농촌 지대)", priority = 6)]
        public static void BuildOpenField() => BuildOpenFieldMap(0);

        [MenuItem("L4DLike/Build Open Mission 2 (산간 벌목장)", priority = 6)]
        public static void BuildOpenField2() => BuildOpenFieldMap(1);

        [MenuItem("L4DLike/Build Open Mission 3 (사막 정유 기지)", priority = 6)]
        public static void BuildOpenField3() => BuildOpenFieldMap(2);

        // 오픈 필드 맵 3개 (오픈 미션) + 모닥불 (~1분)
        [MenuItem("L4DLike/Build All Field Maps (오픈 미션 × 3 + 모닥불)", priority = 7)]
        public static void BuildAllFieldMaps()
        {
            for (int m = 0; m < FieldMapNames.Length; m++) BuildOpenFieldMap(m);
            BuildHoldout();
        }

        // invoke L4D.EditorTools.CampaignBuilder.BuildFieldNow "mission|holdout|all,맵번호(0~2)|all"
        public static string BuildFieldNow(string arg)
        {
            string[] a = (arg ?? "all,all").Split(',');
            string kind = a[0].Trim();
            string which = a.Length > 1 ? a[1].Trim() : "all";
            for (int m = 0; m < FieldMapNames.Length; m++)
            {
                if (which != "all" && which != m.ToString()) continue;
                if (kind == "mission" || kind == "all") BuildOpenFieldMap(m);
            }
            if (kind == "holdout" || kind == "all") BuildHoldout();
            return $"built {kind} {which}";
        }

        public static void BuildOpenFieldMap(int map)
        {
            _fieldMap = Mathf.Clamp(map, 0, FieldMapNames.Length - 1);
            string sfx = FieldSuffix(_fieldMap);
            _rng = new System.Random(FieldSeeds[_fieldMap]);
            _terrainAsset = $"L4D_OpenField{sfx}_TerrainData";
            SetFieldSize(160f, 140f, 257, 512);
            _snow = false;
            GameDatabase db = L4DSceneBuilder.BeginScene(out Scene scene);
            _sounds = db.sounds;
            var c = new Ctx
            {
                level = new GameObject("Level").transform,
                dyn = new GameObject("Dynamic").transform,
                events = new GameObject("Events").transform,
                reverb = new GameObject("ReverbZones").transform,
                db = db,
                m = CreateMats(),
            };
            OpenFieldLevel(c);

            L4DSceneBuilder.BakeNavMesh(c.level.gameObject, $"L4D_OpenField{sfx}_NavMesh", 0.25f);
            ValidateRoute("OpenField" + sfx, c.flow);
            FieldSpawnZones(_fieldMap);
            SpawnZoneBuilder.Validate("OpenField" + sfx, c.playerStart);
            FieldPatrols(_fieldMap);
            ValidatePatrols("OpenField" + sfx, c.playerStart);
            L4DSceneBuilder.BuildActors(db, c.playerStart, c.playerYaw, true);

            // 시작 장비 = 권총만 (2026-12-01 사용자 요청 — 예전엔 슬롯별 주무기 SMG·샷건·소총·SMG, 이제 주무기는 맵에서 줍는다), 목표 HUD, 넓은 필드용 디렉터
            var spawn = Object.FindAnyObjectByType<TeamSpawn>();
            spawn.startPrimary = new WeaponData[4];
            Object.FindAnyObjectByType<HUD>().gameObject.AddComponent<MissionHUD>();
            TuneOpenFieldDirector();

            // 로비 미리보기 (들판 맵 — Field_Minimap / Field2 / Field3)
            Physics.SyncTransforms();
            BakeMinimap(new Vector2(-PlayHalf, -PlayHalf), PlayHalf * 2f, $"Field{sfx}_Minimap");
            L4DSceneBuilder.SaveScene(scene, L4DSceneBuilder.OpenFieldPaths[_fieldMap]);
        }

        static void FieldSpawnZones(int map)
        {
            if (map == 1) LoggingSpawnZones();
            else if (map == 2) DesertSpawnZones();
            else OpenFieldSpawnZones();
        }

        static void FieldPatrols(int map)
        {
            if (map == 1) LoggingPatrols();
            else if (map == 2) DesertPatrols();
            else OpenFieldPatrols();
        }

        static void TuneOpenFieldDirector()
        {
            var d = Object.FindAnyObjectByType<AIDirector>();
            if (d == null) return;
            d.wandererCount = 14;
            d.maxCommons = 70;
            d.wandererMinDistance = 30f;
            d.wandererMaxDistance = 65f;
            d.despawnDistance = 110f; // 거점 둥지(80m에서 생성)가 바로 회수되지 않게
            d.roarCooldown = new Vector2(45f, 70f);
            d.roarMobMaxDistance = 50f;
            d.mobMinDistance = 25f;
            d.mobMaxDistance = 45f;
            d.mobAheadBias = 0f;
            d.preSpecialMax = 5;
        }

        // ---------------- Level ----------------

        static void OpenFieldLevel(Ctx c)
        {
            if (_fieldMap == 1 && _snow) SnowLighting();
            else if (_fieldMap == 1) LoggingLighting();
            else if (_fieldMap == 2) DesertLighting();
            else
                // 흐린 해 질 녘, 넓은 시야 (안개는 100m 너머를 지운다)
                Lighting(new Color(1f, 0.8f, 0.64f), 1.25f, new Vector3(18f, -58f, 0f),
                    new Color(0.52f, 0.53f, 0.58f), new Color(0.4f, 0.38f, 0.36f), new Color(0.17f, 0.15f, 0.12f), new Color(0.5f, 0.49f, 0.48f), 0.0105f);

            _f = new Field { sx = Rand(0f, 500f), sz = Rand(0f, 500f) };
            _houses.Clear();
            _houseDoors.Clear();
            FieldMats(_f);
            DefineLayout(_f);
            BuildTerrain(c, _f);

            Transform props = new GameObject("Props").transform;
            props.SetParent(c.level, false);
            Transform nature = new GameObject("Nature").transform;
            nature.SetParent(c.level, false);

            // 경계: 보이지 않는 벽 (밖은 나무와 둑)
            for (int s = -1; s <= 1; s += 2)
            {
                InvisibleWall(c.level, "Bound", -PlayHalf - 1f, s * (PlayHalf + 1f) - 0.5f, PlayHalf + 1f, s * (PlayHalf + 1f) + 0.5f, -5f, 40f);
                InvisibleWall(c.level, "Bound", s * (PlayHalf + 1f) - 0.5f, -PlayHalf - 1f, s * (PlayHalf + 1f) + 0.5f, PlayHalf + 1f, -5f, 40f);
            }

            Transform mission = new GameObject("Mission").transform;
            var om = mission.gameObject.AddComponent<OpenMission>();
            om.title = FieldMapNames[_fieldMap];
            om.briefing = "목표 3곳(화면 마커)을 아무 순서로 완료해 구조 헬기를 불러라";

            Insertion(c, props);
            MissionObjective genA, relayB, antennaC;
            FinaleController extraction;
            Transform lzMarker;
            if (_fieldMap == 1) LoggingOutposts(c, props, out genA, out relayB, out antennaC, out extraction, out lzMarker);
            else if (_fieldMap == 2) DesertOutposts(c, props, out genA, out relayB, out antennaC, out extraction, out lzMarker);
            else
            {
                genA = Farm(c, props);
                relayB = Village(c, props);
                antennaC = WaterTower(c, props);
                GasStation(c, props);
                CommStation(c, props);
                CrashSite(c, props);
                extraction = LandingZone(c, props, out lzMarker);
            }

            om.objectives = new[] { genA, relayB, antennaC };
            om.extraction = extraction;
            om.extractionPoint = lzMarker;

            RoadsideClutter(c, props);
            Nature(c, nature);
            FieldMounted(c, relayB, lzMarker); // 거치 무기 (배틀로얄은 StripMission 이 걷어냄)

            // 경로 검증: 출발 → 각 목표 → 착륙장 → 통신 기지
            c.flow = _fieldMap == 1 ? LoggingFlow() : _fieldMap == 2 ? DesertFlow() : new[]
            {
                G(0f, -122f), G(-74f, -77f), G(96f, -45f), G(24f, 20f), G(-99f, 19f), G(-40f, 108f), G(56f, 98f),
            };
        }

        // ---------------- Layout / terrain ----------------

        static void DefineLayout(Field f)
        {
            if (_fieldMap == 1)
            {
                LoggingLayout(f);
                return;
            }
            if (_fieldMap == 2)
            {
                DesertLayout(f);
                return;
            }
            void P(float x, float z, float r) => f.pads.Add(new Pad { c = new Vector2(x, z), r = r, h = SmoothH(x, z) });
            P(0f, -122f, 16f);   // 출발
            P(24f, 20f, 15f);    // 주유소
            P(-94f, 14f, 33f);   // 마을
            P(90f, -54f, 26f);   // 농장
            P(-78f, -74f, 11f);  // 급수탑 (언덕 위)
            P(58f, 104f, 16f);   // 통신 기지 (언덕 위)
            P(-40f, 108f, 16f);  // 헬기 착륙장
            P(36f, -84f, 11f);   // 추락 헬기

            void R(float half, bool dirt, params float[] xz)
            {
                var pts = new Vector2[xz.Length / 2];
                for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2(xz[i * 2], xz[i * 2 + 1]);
                f.roads.Add(new Road { pts = pts, half = half, dirt = dirt });
            }
            // 남북 간선 (출발 → 교차로 → 착륙장 옆)
            R(3.6f, false, -4f, -160f, -2f, -122f, 0f, -90f, -6f, -50f, 0f, -10f, 0f, 0f, 8f, 30f, 10f, 60f, 2f, 85f, -12f, 104f, -16f, 140f, -16f, 160f);
            // 동서 도로 (마을 → 교차로 → 농장 쪽)
            R(3.6f, false, -160f, 20f, -125f, 18f, -90f, 10f, -55f, 6f, -20f, 2f, 0f, 0f, 30f, 2f, 60f, -2f, 86f, -4f, 120f, -8f, 160f, -6f);
            R(2.6f, true, 86f, -4f, 87f, -25f, 88f, -40f);                    // 농장 진입로
            R(2.6f, true, 10f, 60f, 30f, 78f, 50f, 86f, 58f, 90f);            // 통신 기지 길 (남쪽 문)
            R(2.4f, true, -12f, 104f, -28f, 107f);                            // 착륙장 진입
            R(2.4f, true, -4f, -62f, -30f, -66f, -56f, -72f, -68f, -74f);     // 급수탑 오르막

            f.plots.Add(new Rect(98f, -40f, 28f, 20f));
            f.plots.Add(new Rect(103f, -90f, 24f, 24f));
            f.plots.Add(new Rect(50f, -99f, 22f, 16f));
        }

        static float Fbm(float x, float z, float scale, int octaves, float ox = 0f, float oz = 0f)
        {
            float sum = 0f, amp = 1f, norm = 0f, freq = 1f / scale;
            for (int i = 0; i < octaves; i++)
            {
                sum += (Mathf.PerlinNoise(_f.sx + ox + x * freq, _f.sz + oz + z * freq) - 0.5f) * 2f * amp;
                norm += amp;
                amp *= 0.5f;
                freq *= 2f;
            }
            return sum / norm;
        }

        static float Bump(float x, float z, float cx, float cz, float r, float h)
        {
            float d = Vector2.Distance(new Vector2(x, z), new Vector2(cx, cz)) / r;
            return d >= 1f ? 0f : h * (1f - Mathf.SmoothStep(0f, 1f, d));
        }

        // 큰 기복만 (도로/거점 높이 기준)
        static float SmoothH(float x, float z)
        {
            float h = _fieldMap == 1 ? LoggingRelief(x, z) : _fieldMap == 2 ? DesertRelief(x, z)
                : 6f + 4.5f * Fbm(x, z, 130f, 2) +
                  Bump(x, z, -78f, -74f, 48f, 10f) + Bump(x, z, 58f, 104f, 42f, 8f) + Bump(x, z, -125f, 70f, 40f, 6f) + Bump(x, z, 125f, 40f, 35f, 5f);
            float e = Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) - (PlayHalf - 2f);
            if (e > 0f) h += 14f * Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(e / 20f));
            return h;
        }

        static float GroundH(float x, float z)
        {
            float detail = _fieldMap == 1 ? 2.1f : _fieldMap == 2 ? 0.9f : 1.4f; // 잔 기복 (벌목장 = 거친 산비탈, 사막 = 모래 물결)
            float h = SmoothH(x, z) + detail * Fbm(x, z, 36f, 3, 300f, -200f);
            float d = RoadDistance(x, z, out Vector2 cp, out _);
            if (d < 13f) h = Mathf.Lerp(h, SmoothH(cp.x, cp.y), 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(4f, 13f, d)));
            var p2 = new Vector2(x, z);
            foreach (Pad p in _f.pads)
            {
                float pd = Vector2.Distance(p2, p.c);
                if (pd < p.r + 14f) h = Mathf.Lerp(h, p.h, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.r, p.r + 14f, pd)));
            }
            return h;
        }

        // 가장 가까운 도로 중심선까지 거리 (도로 폭 반을 뺀 값이 아님)
        static float RoadDistance(float x, float z, out Vector2 closest, out Road road)
        {
            var p = new Vector2(x, z);
            float best = float.MaxValue;
            closest = p;
            road = default;
            foreach (Road r in _f.roads)
            for (int i = 0; i < r.pts.Length - 1; i++)
            {
                Vector2 a = r.pts[i], b = r.pts[i + 1], ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(1e-4f, ab.sqrMagnitude));
                Vector2 q = a + ab * t;
                float d = Vector2.Distance(p, q) - r.half; // 폭이 넓은 도로를 우선
                if (d < best)
                {
                    best = d;
                    closest = q;
                    road = r;
                }
            }
            return best + road.half;
        }

        static void BuildTerrain(Ctx c, Field f)
        {
            string dir = Generated + "/Terrain";
            EnsureFolder(dir);

            var heights = new float[HeightRes, HeightRes];
            float step = FieldHalf * 2f / (HeightRes - 1);
            for (int zi = 0; zi < HeightRes; zi++)
            for (int xi = 0; xi < HeightRes; xi++)
                heights[zi, xi] = Mathf.Clamp01(GroundH(-FieldHalf + xi * step, -FieldHalf + zi * step) / FieldHeight);

            // 레이어 순서는 맵마다 같은 역할: 바탕 / 마른 바탕(잡음) / 흙(밭·거점·흙길) / 아스팔트. 이름이 맵마다 달라야 다른 씬 지형 색이 안 바뀐다
            TerrainLayer[] layers = _snow ? SnowLayers(dir) : _fieldMap switch
            {
                1 => new[]
                {
                    Layer(dir, "Pine_Moss", new Color(0.2f, 0.27f, 0.15f), 8f),
                    Layer(dir, "Pine_Needles", new Color(0.33f, 0.24f, 0.15f), 7f),
                    Layer(dir, "Pine_Dirt", new Color(0.3f, 0.25f, 0.2f), 6f),
                    Layer(dir, "Asphalt", new Color(0.2f, 0.2f, 0.21f), 5f),
                },
                2 => new[]
                {
                    Layer(dir, "Desert_Sand", new Color(0.66f, 0.52f, 0.34f), 10f),
                    Layer(dir, "Desert_Pale", new Color(0.74f, 0.64f, 0.47f), 12f),
                    Layer(dir, "Desert_Gravel", new Color(0.5f, 0.41f, 0.32f), 6f),
                    Layer(dir, "Desert_Asphalt", new Color(0.27f, 0.26f, 0.25f), 5f),
                },
                _ => new[]
                {
                    Layer(dir, "Grass", new Color(0.26f, 0.32f, 0.16f), 9f),
                    Layer(dir, "DryGrass", new Color(0.42f, 0.38f, 0.22f), 9f),
                    Layer(dir, "Dirt", new Color(0.36f, 0.29f, 0.21f), 6f),
                    Layer(dir, "Asphalt", new Color(0.2f, 0.2f, 0.21f), 5f),
                },
            };
            var alpha = new float[AlphaRes, AlphaRes, layers.Length];
            float astep = FieldHalf * 2f / AlphaRes;
            for (int zi = 0; zi < AlphaRes; zi++)
            for (int xi = 0; xi < AlphaRes; xi++)
            {
                float x = -FieldHalf + (xi + 0.5f) * astep, z = -FieldHalf + (zi + 0.5f) * astep;
                float d = RoadDistance(x, z, out _, out Road road);
                float asphalt = road.dirt ? 0f : 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(road.half - 0.4f, road.half + 0.3f, d));
                float dirt = road.dirt
                    ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(road.half - 0.6f, road.half + 1.2f, d))
                    : 0.8f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(road.half + 0.3f, road.half + 2.2f, d)));
                float patchy = Mathf.PerlinNoise(f.sx * 3f + x / 9f, f.sz * 3f + z / 9f);
                foreach (Pad p in f.pads)
                {
                    float pd = Vector2.Distance(new Vector2(x, z), p.c);
                    dirt = Mathf.Max(dirt, 0.75f * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(p.r - 6f, p.r + 2f, pd))) * Mathf.Clamp01(patchy * 1.6f));
                }
                foreach (Rect r in f.plots)
                    if (r.Contains(new Vector2(x, z))) dirt = 1f;
                float dryFrom = _fieldMap == 1 ? 0.38f : 0.45f;
                float dry = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(dryFrom, dryFrom + 0.25f, Mathf.PerlinNoise(f.sx * 2f + x / 24f, f.sz * 2f + z / 24f)));
                float grass = (1f - asphalt) * (1f - dirt);
                alpha[zi, xi, 0] = grass * (1f - dry);
                alpha[zi, xi, 1] = grass * dry;
                alpha[zi, xi, 2] = (1f - asphalt) * dirt;
                alpha[zi, xi, 3] = asphalt;
            }

            // 있는 에셋은 지우지 않고 그 자리에서 고친다 — 같은 경로를 지우고 다시 만들면 칠(알파맵)이 저장되지 않아 지형이 전부 풀이었다
            // (도로·흙길·밭 칠이 사라짐, 2026-10-10 발견). 새로 만들 때도 에셋을 만든 뒤 칠을 넣는다
            string dataPath = $"{dir}/{_terrainAsset}.asset";
            var td = AssetDatabase.LoadAssetAtPath<TerrainData>(dataPath);
            if (td == null)
            {
                td = new TerrainData();
                AssetDatabase.CreateAsset(td, dataPath);
            }
            td.heightmapResolution = HeightRes;
            td.alphamapResolution = AlphaRes;
            td.baseMapResolution = 512;
            td.size = new Vector3(FieldHalf * 2f, FieldHeight, FieldHalf * 2f);
            td.SetHeights(0, 0, heights);
            td.terrainLayers = layers;
            td.SetAlphamaps(0, 0, alpha);
            EditorUtility.SetDirty(td);
            AssetDatabase.SaveAssetIfDirty(td);

            GameObject tgo = Terrain.CreateTerrainGameObject(td);
            tgo.name = "Terrain";
            tgo.transform.SetParent(c.level, false);
            tgo.transform.position = new Vector3(-FieldHalf, 0f, -FieldHalf);
            tgo.isStatic = true;
            var terrain = tgo.GetComponent<Terrain>();
            Shader ts = Shader.Find("Universal Render Pipeline/Terrain/Lit");
            if (ts != null)
            {
                string matPath = MaterialDir + "/Terrain_Field.mat";
                var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (mat == null)
                {
                    mat = new Material(ts);
                    AssetDatabase.CreateAsset(mat, matPath);
                }
                terrain.materialTemplate = mat;
            }
            terrain.heightmapPixelError = 4f;
            terrain.basemapDistance = 400f;
            terrain.drawTreesAndFoliage = false;
            terrain.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            f.terrain = terrain;
        }

        static TerrainLayer Layer(string dir, string name, Color color, float tile)
        {
            // 있으면 그 자리에서 고친다 (지우고 다시 만들면 그 레이어를 쓰는 다른 씬의 지형 칠이 사라질 수 있다 — 지형 데이터와 같은 이유)
            string texPath = $"{dir}/T_{name}.asset", layerPath = $"{dir}/L_{name}.terrainlayer";
            Texture2D noise = NoiseTexture(color, name.GetHashCode());
            var tex = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);
            if (tex == null || tex.width != noise.width || !tex.isReadable)
            {
                if (tex != null) AssetDatabase.DeleteAsset(texPath);
                tex = noise;
                AssetDatabase.CreateAsset(tex, texPath);
            }
            else
            {
                tex.SetPixels(noise.GetPixels());
                tex.Apply();
                EditorUtility.SetDirty(tex);
                Object.DestroyImmediate(noise);
            }
            var layer = AssetDatabase.LoadAssetAtPath<TerrainLayer>(layerPath);
            bool created = layer == null;
            if (created) layer = new TerrainLayer();
            // 매끈함은 상수로 (기본값 = 텍스처 알파 → 알파 1 이면 거울처럼 하늘을 비춰 하얗게 보인다)
            layer.diffuseTexture = tex;
            layer.tileSize = new Vector2(tile, tile);
            layer.smoothness = 0.05f;
            layer.metallic = 0f;
            layer.smoothnessSource = TerrainLayerSmoothnessSource.ConstantOnly;
            if (created) AssetDatabase.CreateAsset(layer, layerPath);
            else EditorUtility.SetDirty(layer);
            return layer;
        }

        // 이음새 없는 잡음 텍스처 (격자 값 잡음, 끝과 처음을 감아서)
        static Texture2D NoiseTexture(Color baseColor, int seed)
        {
            const int n = 128;
            var r = new System.Random(seed);
            float[] Grid(int cells)
            {
                var g = new float[cells * cells];
                for (int i = 0; i < g.Length; i++) g[i] = (float)r.NextDouble();
                return g;
            }
            float Sample(float[] g, int cells, float u, float v)
            {
                float x = u * cells, y = v * cells;
                int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
                float tx = Mathf.SmoothStep(0f, 1f, x - x0), ty = Mathf.SmoothStep(0f, 1f, y - y0);
                int Wrap(int i) => ((i % cells) + cells) % cells;
                float a = g[Wrap(y0) * cells + Wrap(x0)], b = g[Wrap(y0) * cells + Wrap(x0 + 1)];
                float c = g[Wrap(y0 + 1) * cells + Wrap(x0)], d = g[Wrap(y0 + 1) * cells + Wrap(x0 + 1)];
                return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
            }
            float[] g8 = Grid(8), g32 = Grid(32);
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear, anisoLevel = 4 };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (float)x / n, v = (float)y / n;
                float k = 0.55f * Sample(g8, 8, u, v) + 0.35f * Sample(g32, 32, u, v) + 0.1f * (float)r.NextDouble();
                Color col = baseColor * (0.78f + 0.44f * k);
                col.a = 0.1f;
                px[y * n + x] = col;
            }
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        static float H(float x, float z) => _f.terrain.SampleHeight(new Vector3(x, 0f, z)) + _f.terrain.transform.position.y;
        static Vector3 G(float x, float z, float up = 0f) => new Vector3(x, H(x, z) + up, z);

        static bool InPad(Vector2 p, float margin)
        {
            foreach (Pad pad in _f.pads)
                if (Vector2.Distance(p, pad.c) < pad.r + margin) return true;
            return false;
        }

        static bool FreeSpot(float x, float z, float clearance)
        {
            if (Mathf.Abs(x) > FieldHalf - 4f || Mathf.Abs(z) > FieldHalf - 4f) return false;
            float d = RoadDistance(x, z, out _, out Road road);
            if (d < road.half + clearance + 1f) return false;
            var p = new Vector2(x, z);
            foreach (Pad pad in _f.pads)
                if (Vector2.Distance(p, pad.c) < pad.r + clearance) return false;
            foreach (Rect r in _f.plots)
                if (r.Contains(p)) return false;
            return true;
        }

        static void FieldMats(Field f)
        {
            f.trunk = Mat("F_Trunk", new Color(0.24f, 0.18f, 0.13f));
            f.leafA = Mat("F_LeafA", new Color(0.17f, 0.27f, 0.12f));
            f.leafB = Mat("F_LeafB", new Color(0.22f, 0.3f, 0.13f));
            f.leafC = Mat("F_LeafC", new Color(0.3f, 0.29f, 0.14f));
            f.rock = Mat("F_Rock", new Color(0.4f, 0.39f, 0.37f), 0.2f);
            f.barnRed = Mat("F_BarnRed", new Color(0.45f, 0.12f, 0.09f));
            f.whitePaint = Mat("F_WhitePaint", new Color(0.72f, 0.7f, 0.65f));
            f.stone = Mat("F_Stone", new Color(0.42f, 0.4f, 0.37f));
            f.roofTile = Mat("F_RoofTile", new Color(0.33f, 0.16f, 0.12f));
            f.roofDark = Mat("F_RoofDark", new Color(0.2f, 0.21f, 0.23f), 0.3f, 0.3f);
            f.hay = Mat("F_Hay", new Color(0.62f, 0.52f, 0.28f));
            f.olive = Mat("F_Olive", new Color(0.24f, 0.27f, 0.17f), 0.3f, 0.2f);
            f.sandbag = Mat("F_Sandbag", new Color(0.47f, 0.42f, 0.3f));
            f.slab = Mat("F_Slab", new Color(0.5f, 0.5f, 0.48f));
            f.mark = Mat("F_Mark", new Color(0.85f, 0.85f, 0.8f), 0.2f, 0f, new Color(0.6f, 0.6f, 0.55f) * 0.3f);
            f.heli = Mat("F_Heli", new Color(0.2f, 0.23f, 0.18f), 0.4f, 0.3f);
            f.wood = Mat("F_Wood", new Color(0.4f, 0.3f, 0.2f));
            f.crop = Mat("F_Crop", new Color(0.36f, 0.4f, 0.16f));
            f.plaster = Mat("F_Plaster", new Color(0.6f, 0.56f, 0.48f));
            f.steel = Mat("F_Steel", new Color(0.45f, 0.47f, 0.48f), 0.5f, 0.6f);
            // 맵별 식생·바위 (이름이 달라야 다른 맵 머티리얼 색이 안 바뀐다)
            if (_fieldMap == 1)
            {
                f.trunk = Mat("F2_Trunk", new Color(0.22f, 0.15f, 0.1f));
                f.leafA = Mat("F2_LeafA", new Color(0.1f, 0.2f, 0.12f));
                f.leafB = Mat("F2_LeafB", new Color(0.13f, 0.23f, 0.13f));
                f.leafC = Mat("F2_LeafC", new Color(0.18f, 0.24f, 0.12f));
                f.rock = Mat("F2_Rock", new Color(0.36f, 0.37f, 0.37f), 0.2f);
            }
            else if (_fieldMap == 2)
            {
                f.trunk = Mat("F3_DeadWood", new Color(0.36f, 0.32f, 0.27f));
                f.leafA = Mat("F3_Shrub", new Color(0.33f, 0.33f, 0.2f));
                f.leafB = Mat("F3_ShrubDry", new Color(0.45f, 0.4f, 0.25f));
                f.leafC = Mat("F3_Cactus", new Color(0.2f, 0.32f, 0.18f));
                f.rock = Mat("F3_Rock", new Color(0.6f, 0.4f, 0.28f), 0.15f);
            }
            if (_snow) SnowMats(f); // 모닥불 (설원 벌목장)
        }

        // ---------------- Building helpers ----------------

        static Transform Root(Transform parent, string name, Vector3 pos, float yaw)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.position = pos;
            t.rotation = Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        // 집: 문 = 로컬 +z 면(doorX 중심). 기초를 땅속 1m 까지 내려 비탈 틈을 막는다. 반환 루트의 로컬 좌표로 내부 소품을 놓는다 (바닥 y = 0.1)
        static Transform House(Transform parent, string name, Vector3 pos, float yaw, float w, float d, float h, Material wall, Material roof,
            float doorX = 0f, float doorW = 1.4f, float pitch = 32f, bool windows = true)
        {
            Transform r = Root(parent, name, pos, yaw);
            _houses.Add((r, w, d));
            _houseDoors[r] = (doorX, doorW, d, h);
            const float t = 0.25f, y0 = 0.1f;
            Box(r, "Foundation", new Vector3(0f, -0.5f, 0f), new Vector3(w + 0.5f, 1.2f, d + 0.5f), _f.stone);
            Box(r, "WallBack", new Vector3(0f, y0 + h * 0.5f, -d * 0.5f + t * 0.5f), new Vector3(w, h, t), wall);
            Box(r, "WallL", new Vector3(-w * 0.5f + t * 0.5f, y0 + h * 0.5f, 0f), new Vector3(t, h, d), wall);
            Box(r, "WallR", new Vector3(w * 0.5f - t * 0.5f, y0 + h * 0.5f, 0f), new Vector3(t, h, d), wall);
            float fz = d * 0.5f - t * 0.5f;
            float l0 = -w * 0.5f, l1 = doorX - doorW * 0.5f, r0 = doorX + doorW * 0.5f, r1 = w * 0.5f;
            if (l1 - l0 > 0.05f) Box(r, "WallFrontL", new Vector3((l0 + l1) * 0.5f, y0 + h * 0.5f, fz), new Vector3(l1 - l0, h, t), wall);
            if (r1 - r0 > 0.05f) Box(r, "WallFrontR", new Vector3((r0 + r1) * 0.5f, y0 + h * 0.5f, fz), new Vector3(r1 - r0, h, t), wall);
            float doorH = doorW > 2.5f ? Mathf.Min(h - 0.4f, 4.2f) : Mathf.Min(h - 0.3f, 2.3f);
            Box(r, "Lintel", new Vector3(doorX, y0 + (doorH + h) * 0.5f, fz), new Vector3(doorW, h - doorH, t), wall);
            Box(r, "Ceiling", new Vector3(0f, y0 + h + 0.08f, 0f), new Vector3(w, 0.16f, d), wall);

            // 박공 지붕 (용마루 = 로컬 x 축) + 박공 벽 (기울인 부모로 마름모를 눌러 삼각형)
            float a = pitch * Mathf.Deg2Rad, half = d * 0.5f + 0.35f, top = y0 + h + 0.16f;
            for (int s = -1; s <= 1; s += 2)
                Part(r, PrimitiveType.Cube, "Roof", new Vector3(0f, top + half * 0.5f * Mathf.Tan(a), s * half * 0.5f),
                    new Vector3(w + 0.6f, 0.14f, half / Mathf.Cos(a)), roof, Quaternion.Euler(s * pitch, 0f, 0f));
            for (int s = -1; s <= 1; s += 2)
            {
                Transform g = Empty(r, "Gable", new Vector3(s * (w * 0.5f - t * 0.5f), top, 0f));
                g.localScale = new Vector3(1f, Mathf.Tan(a), 1f);
                float diag = (d * 0.5f) * Mathf.Sqrt(2f);
                Part(g, PrimitiveType.Cube, "GableWall", Vector3.zero, new Vector3(t, diag, diag), wall, Quaternion.Euler(45f, 0f, 0f));
            }
            if (windows)
            {
                for (float x = -w * 0.5f + 1.6f; x < w * 0.5f - 1f; x += 2.6f)
                {
                    if (Mathf.Abs(x - doorX) < doorW * 0.5f + 0.8f) continue;
                    Part(r, PrimitiveType.Cube, "Window", new Vector3(x, y0 + 1.6f, d * 0.5f + 0.02f), new Vector3(1.1f, 1.1f, 0.06f), CreateMatsWindow());
                }
                for (float z = -d * 0.5f + 1.6f; z < d * 0.5f - 1f; z += 2.8f)
                for (int s = -1; s <= 1; s += 2)
                    Part(r, PrimitiveType.Cube, "Window", new Vector3(s * (w * 0.5f + 0.02f), y0 + 1.6f, z), new Vector3(0.06f, 1.1f, 1.1f), CreateMatsWindow());
            }
            if (EnvMeshes.Active)
            {
                // 장식 (콜라이더 없음): 문틀 · 처마 끝 물받이 선 · 굴뚝 (집 크기로 정한 자리 — 난수 안 씀)
                float fzo = d * 0.5f + 0.03f;
                Part(r, PrimitiveType.Cube, "DoorFrame", new Vector3(doorX - doorW * 0.5f - 0.06f, y0 + doorH * 0.5f, fzo), new Vector3(0.12f, doorH, 0.12f), roof);
                Part(r, PrimitiveType.Cube, "DoorFrame", new Vector3(doorX + doorW * 0.5f + 0.06f, y0 + doorH * 0.5f, fzo), new Vector3(0.12f, doorH, 0.12f), roof);
                Part(r, PrimitiveType.Cube, "DoorFrame", new Vector3(doorX, y0 + doorH + 0.06f, fzo), new Vector3(doorW + 0.24f, 0.12f, 0.12f), roof);
                for (int s = -1; s <= 1; s += 2)
                    Part(r, PrimitiveType.Cube, "Fascia", new Vector3(0f, top + 0.02f, s * (half - 0.02f)), new Vector3(w + 0.66f, 0.12f, 0.1f), roof);
                if (windows && w >= 5f)
                {
                    float cx = w * 0.26f, cz = -d * 0.18f, ridge = top + half * Mathf.Tan(a);
                    Part(r, PrimitiveType.Cube, "Chimney", new Vector3(cx, ridge - 0.25f, cz), new Vector3(0.6f, 1.5f, 0.6f), _f.stone);
                    Part(r, PrimitiveType.Cube, "ChimneyCap", new Vector3(cx, ridge + 0.54f, cz), new Vector3(0.74f, 0.1f, 0.74f), roof);
                }
            }
            return r;
        }

        static Material _windowMat;
        static Material CreateMatsWindow()
        {
            if (_windowMat == null) _windowMat = Mat("C_Window", new Color(0.05f, 0.06f, 0.08f), 0.85f);
            return _windowMat;
        }

        static void Fence(Transform parent, Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float len = new Vector2(d.x, d.z).magnitude;
            float yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
            Vector3 mid = (a + b) * 0.5f;
            Box(parent, "FenceRail", mid + Vector3.up * 0.75f, new Vector3(0.08f, 0.1f, len), _f.wood, yaw);
            // 가로대·기둥 모두 콜라이더 (예전엔 위 가로대만 있어 아래 가로대·기둥은 통과되고 파쿠르 감지도 위 가로대만 볼 수 있었다)
            Box(parent, "FenceRailLow", mid + Vector3.up * 0.4f, new Vector3(0.08f, 0.1f, len), _f.wood, yaw);
            int posts = Mathf.Max(2, Mathf.CeilToInt(len / 2.5f) + 1);
            for (int i = 0; i < posts; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, i / (float)(posts - 1));
                p.y = H(p.x, p.z);
                // 기둥 꼭대기는 위 가로대(0.80m)보다 5cm 위까지만 — 높이 솟으면 넘어가는 몸이 지나갈 틈(뛰어넘기 검사)을 막는다
                Box(parent, "FencePost", p + Vector3.up * 0.375f, new Vector3(0.12f, 0.85f, 0.12f), _f.wood);
            }
        }

        static void Sandbags(Transform parent, Vector3 center, float yaw, float length)
        {
            Box(parent, "Sandbags", center + Vector3.up * 0.45f, new Vector3(length, 0.9f, 0.7f), _f.sandbag, yaw);
        }

        static void HayBale(Transform parent, Vector3 pos, float yaw)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "HayBale";
            go.transform.SetParent(parent, false);
            go.transform.position = pos + Vector3.up * 0.7f;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 90f);
            go.transform.localScale = new Vector3(1.4f, 0.7f, 1.4f);
            go.GetComponent<Renderer>().sharedMaterial = _f.hay;
            go.isStatic = true;
            EnvMeshes.MakeHayRoll(go);
        }

        // 깜빡이는 경고등 (작동 표시용, 발광 구 + 점광원)
        static GameObject Beacon(Transform parent, Vector3 pos, Color color, float range = 14f)
        {
            var go = new GameObject("Beacon");
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            Part(go.transform, PrimitiveType.Sphere, "Lamp", Vector3.zero, Vector3.one * 0.45f,
                Mat("F_Beacon" + ColorUtility.ToHtmlStringRGB(color), color * 0.6f, 0.5f, 0f, color * 3f));
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = range;
            l.intensity = 4f;
            l.color = color;
            go.AddComponent<LightFlicker>().amount = 0.8f;
            return go;
        }

        // 목표 장치의 상호작용 트리거 (장치 앞 바닥). 장치 모양은 Level 에 따로 둔다
        static MissionObjective Objective(Ctx c, string name, Vector3 pos, float yaw, string title, string marker, string prompt,
            MissionObjective.Kind kind, float hold, string doneMessage)
        {
            var go = new GameObject(name) { layer = Layers.Interactable };
            go.transform.SetParent(c.dyn, false);
            go.transform.position = pos;
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.9f, 0f);
            col.size = new Vector3(1.8f, 1.8f, 1.8f);
            var o = go.AddComponent<MissionObjective>();
            o.title = title;
            o.markerName = marker;
            o.prompt = prompt;
            o.kind = kind;
            o.holdDuration = hold;
            o.doneMessage = doneMessage;
            var mp = new GameObject("Marker").transform;
            mp.SetParent(go.transform, false);
            mp.localPosition = Vector3.up * 2.4f;
            o.markerPoint = mp;
            return o;
        }

        static void Nest(Ctx c, Vector3 pos, int commons, float radius, SpecialType? special = null)
        {
            var go = new GameObject("ZombieNest");
            go.transform.SetParent(c.events, false);
            go.transform.position = pos;
            var n = go.AddComponent<ZombieNest>();
            n.commons = commons;
            n.radius = radius;
            n.spawnSpecial = special.HasValue;
            if (special.HasValue) n.special = special.Value;
        }

        // 인간형 적 무리 (시작 때 스폰, 서버)
        static void Camp(Ctx c, Vector3 pos, HumanFaction faction, int count, float radius, params WeaponData[] weapons)
        {
            var go = new GameObject(faction == HumanFaction.Hostile ? "RaiderCamp" : "NeutralCamp");
            go.transform.SetParent(c.events, false);
            go.transform.position = pos;
            var camp = go.AddComponent<HumanCamp>();
            camp.faction = faction;
            camp.count = count;
            camp.radius = radius;
            camp.weapons = weapons;
        }

        static void LocalTable(Transform root, Mats m, Vector3 local, float yaw, params WeaponData[] weapons)
        {
            Transform t = Root(root, "TableRoot", root.TransformPoint(local), root.eulerAngles.y + yaw);
            WeaponTable(t, m, Vector3.zero, weapons);
        }

        static void LocalItems(Transform root, Mats m, Vector3 local, float yaw, params ItemType[] items)
        {
            Transform t = Root(root, "ItemRoot", root.TransformPoint(local), root.eulerAngles.y + yaw);
            ItemTable(t, m, Vector3.zero, items);
        }

        static void LocalItems(Transform root, Mats m, Vector3 local, float yaw, ItemType[] items, params ThrowableType[] throws)
        {
            Transform t = Root(root, "ItemRoot", root.TransformPoint(local), root.eulerAngles.y + yaw);
            ItemTable(t, m, Vector3.zero, items, throws);
        }

        static void LocalGear(Transform root, Ctx c, Vector3 local, float yaw, params string[] ids)
        {
            Transform t = Root(root, "GearRoot", root.TransformPoint(local), root.eulerAngles.y + yaw);
            GearTable(t, c.m, Vector3.zero, c.db, ids);
        }

        // 열쇠 기믹: 집의 출입구에 열쇠로 잠긴 문 (House 와 같은 문 높이·자리, 바깥으로 열림)
        static SaferoomDoor LockHouse(Ctx c, Transform house, byte key, Material doorMat)
        {
            if (!_houseDoors.TryGetValue(house, out var info)) return null;
            const float t = 0.25f, y0 = 0.1f;
            float doorH = info.doorW > 2.5f ? Mathf.Min(info.h - 0.4f, 4.2f) : Mathf.Min(info.h - 0.3f, 2.3f);
            Vector3 center = c.dyn.InverseTransformPoint(house.TransformPoint(new Vector3(info.doorX, y0, info.d * 0.5f - t * 0.5f)));
            return KeyFactory.Door(c.dyn, house.name + "_Door", center, house.eulerAngles.y, info.doorW, doorH, doorMat, key);
        }

        static void LocalAmmo(Transform root, Mats m, Vector3 local)
        {
            Transform t = Root(root, "AmmoRoot", root.TransformPoint(local), root.eulerAngles.y);
            AmmoPile(t, m, Vector3.zero);
        }

        // ---------------- Places ----------------

        // 출발 지점: 군용 트럭 검문소, 보급 (탄약·진통제·구급상자·예비 무기)
        static void Insertion(Ctx c, Transform props)
        {
            Pad p = _f.pads[0];
            Vector3 o = new Vector3(p.c.x, p.h, p.c.y);
            Transform r = Root(props, "Insertion", o, 0f);
            Truck(r, c.m, new Vector3(7f, 0f, -2f), 8f, _f.olive);
            Truck(r, c.m, new Vector3(-8f, 0f, -6f), -12f, _f.olive);
            Sandbags(r, new Vector3(-6f, 0f, 9f), 0f, 6f);
            Sandbags(r, new Vector3(7f, 0f, 9f), 10f, 5f);
            Sandbags(r, new Vector3(-12f, 0f, 3f), 80f, 5f);
            Sandbags(r, new Vector3(13f, 0f, 4f), -80f, 5f);
            LocalAmmo(r, c.m, new Vector3(-4.5f, 0f, 1.5f));
            LocalItems(r, c.m, new Vector3(-4.5f, 0f, -2.5f), 0f, new[] { ItemType.Pills, ItemType.Pills, ItemType.Medkit, ItemType.Medkit },
                ThrowableType.Frag, ThrowableType.Smoke, ThrowableType.Molotov, ThrowableType.PipeBomb);
            LocalTable(r, c.m, new Vector3(4.2f, 0f, 3.5f), 0f, c.db.huntingRifle, c.db.fireAxe, c.db.baseballBat);
            LocalGear(r, c, new Vector3(4.2f, 0f, -2.5f), 0f, "Armor_Light", "Armor_AmmoRig", "Belt_Sidearm", "Belt_Sidearm", "Backpack_General");
            Lamp(r, c.m, new Vector3(0f, 0f, 6f), true);

            c.playerStart = o + new Vector3(0f, 0.05f, -1f);
            c.playerYaw = 0f;
            Vector3 center = o + Vector3.up * 2f;
            var exit = ZoneGet<SaferoomExit>(c.events, "MissionStart", center, new Vector3(30f, 8f, 26f));
            exit.message = "작전 개시! 목표 3곳을 아무 순서로 완료하라 (화면 마커)";
            Hint(c.events, center, new Vector3(28f, 8f, 24f), "보급을 챙겨라 · 총성은 멀리까지 들린다 (근접무기는 조용하다)");
        }

        // 농장 (목표 A: 발전기 가동 → 패닉) : 헛간·사일로·농가·울타리·건초·밭
        static MissionObjective Farm(Ctx c, Transform props)
        {
            Pad p = _f.pads[3];
            float y = p.h;
            Transform barn = House(props, "Barn", new Vector3(90f, y, -60f), 0f, 12f, 16f, 6.5f, _f.barnRed, _f.roofDark, 0f, 4.6f, 35f);
            LocalTable(barn, c.m, new Vector3(-4.6f, 0.1f, -3f), 0f, c.db.fireAxe, c.db.huntingRifle);
            LocalAmmo(barn, c.m, new Vector3(4f, 0.1f, -5f));
            HayBale(props, barn.TransformPoint(new Vector3(3.5f, 0.1f, 2f)), 10f);
            HayBale(props, barn.TransformPoint(new Vector3(-3.8f, 0.1f, 4f)), 80f);
            Reverb(c, "Barn", barn.TransformPoint(new Vector3(0f, 3f, 0f)), 5f, 9f, AudioReverbPreset.Hangar);

            // 사일로
            var silo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            silo.name = "Silo";
            silo.transform.SetParent(props, false);
            silo.transform.position = new Vector3(103f, y + 5f, -66f);
            silo.transform.localScale = new Vector3(5.5f, 6f, 5.5f);
            silo.GetComponent<Renderer>().sharedMaterial = _f.steel;
            silo.isStatic = true;
            Box(props, "SiloBase", new Vector3(103f, y - 0.4f, -66f), new Vector3(6f, 1.2f, 6f), _f.stone);
            Part(props, PrimitiveType.Sphere, "SiloDome", new Vector3(103f, y + 11f, -66f), new Vector3(5.5f, 2.6f, 5.5f), _f.steel);

            Transform house = House(props, "Farmhouse", new Vector3(72f, y, -62f), 90f, 8f, 7f, 3f, _f.whitePaint, _f.roofTile);
            LocalItems(house, c.m, new Vector3(-2.6f, 0.1f, -1.5f), 0f, ItemType.Pills);

            // 울타리 (방목장) + 건초 + 트랙터
            Fence(props, G(70f, -76f), G(70f, -88f));
            Fence(props, G(70f, -88f), G(86f, -88f));
            Fence(props, G(86f, -88f), G(86f, -78f));
            for (int i = 0; i < 6; i++) HayBale(props, G(108f + (i % 3) * 2.2f, -44f - (i / 3) * 2.4f), 90f);
            Transform tractor = Root(props, "Tractor", G(80f, -47f), 30f);
            Box(tractor, "Body", new Vector3(0f, 1.1f, 0.4f), new Vector3(1.4f, 1.2f, 2.6f), c.m.carRed);
            Box(tractor, "Cab", new Vector3(0f, 2.1f, -0.5f), new Vector3(1.3f, 1.2f, 1.2f), c.m.glass);
            Part(tractor, PrimitiveType.Cylinder, "WheelL", new Vector3(-0.95f, 0.75f, -0.6f), new Vector3(1.5f, 0.2f, 1.5f), c.m.metal, Quaternion.Euler(0f, 0f, 90f));
            Part(tractor, PrimitiveType.Cylinder, "WheelR", new Vector3(0.95f, 0.75f, -0.6f), new Vector3(1.5f, 0.2f, 1.5f), c.m.metal, Quaternion.Euler(0f, 0f, 90f));

            // 밭 고랑 (장식)
            foreach (Rect plot in _f.plots)
                for (float px = plot.xMin + 1f; px < plot.xMax - 1f; px += 1.8f)
                {
                    Vector3 a = G(px, plot.yMin + 1f), b = G(px, plot.yMax - 1f);
                    float len = Mathf.Abs(b.z - a.z);
                    Part(props, PrimitiveType.Cube, "CropRow", (a + b) * 0.5f + Vector3.up * 0.25f, new Vector3(0.6f, 0.5f, len), _f.crop,
                        Quaternion.Euler(-Mathf.Atan2(b.y - a.y, len) * Mathf.Rad2Deg, 0f, 0f));
                }

            // 발전기 (헛간 앞마당) + 투광등 (작동하면 켜짐)
            Vector3 gen = new Vector3(97f, y, -46f);
            Transform g = Root(props, "Generator", gen, -90f);
            Box(g, "Body", new Vector3(0f, 0.6f, 0f), new Vector3(1.6f, 1.1f, 1.1f), Mat("F_GenYellow", new Color(0.7f, 0.55f, 0.12f), 0.35f, 0.3f));
            Box(g, "Engine", new Vector3(0.2f, 1.35f, 0f), new Vector3(0.9f, 0.4f, 0.8f), c.m.metal);
            Part(g, PrimitiveType.Cylinder, "Exhaust", new Vector3(-0.6f, 1.6f, 0.3f), new Vector3(0.12f, 0.35f, 0.12f), c.m.metal);
            Part(g, PrimitiveType.Cube, "FuelCan", new Vector3(1.1f, 0.25f, 0.4f), new Vector3(0.3f, 0.5f, 0.45f), c.m.carRed);
            MissionObjective o = Objective(c, "Objective_A_Generator", gen + new Vector3(-1.6f, 0f, 0f), 90f,
                "농장 발전기 가동", "발전기", "발전기 시동 (홀드)", MissionObjective.Kind.Hold, 4f, "발전기 가동");
            o.panicWaves = 3;
            var active = new GameObject("GeneratorActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = gen + Vector3.up * 1.2f;
            Ambient(active, _sounds.shutterMotor);
            for (int s = -1; s <= 1; s += 2)
            {
                Vector3 post = barn.TransformPoint(new Vector3(s * 3.4f, 0.1f, 8.6f));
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
            o.activeVisual = active;
            active.SetActive(false);
            Hint(c.events, gen + Vector3.up * 1.5f, new Vector3(14f, 4f, 14f), "발전기: 켜는 순간 소음이 호드를 부른다 · 준비하고 켜라");
            Nest(c, new Vector3(88f, y, -54f), 10, 14f, SpecialType.Boomer);
            return o;
        }

        // 마을 + 교회 (목표 B: 중계기 업로드 방어)
        static MissionObjective Village(Ctx c, Transform props)
        {
            float y = _f.pads[2].h;
            Material[] walls = { _f.whitePaint, _f.plaster, c.m.beige, c.m.brick };
            (float x, float z, float yaw)[] houses =
            {
                (-118f, 2.5f, 0f), (-100f, -2f, 0f), (-82f, -5f, 0f), (-66f, -6.5f, 0f), (-121f, 32f, 180f), (-77f, 25f, 180f),
            };
            var roots = new List<Transform>();
            for (int i = 0; i < houses.Length; i++)
            {
                (float x, float z, float yaw) = houses[i];
                Transform h = House(props, $"House{i}", new Vector3(x, y, z), yaw, Rand(7.5f, 9f), Rand(6.5f, 7.5f), 3f, walls[i % walls.Length],
                    i % 2 == 0 ? _f.roofTile : _f.roofDark, Rand(-1.5f, 1.5f));
                roots.Add(h);
                Fence(props, h.TransformPoint(new Vector3(-5f, 0f, 5f)), h.TransformPoint(new Vector3(-1.5f, 0f, 5.2f)));
            }
            LocalItems(roots[1], c.m, new Vector3(-2.4f, 0.1f, -1.8f), 0f, ItemType.Medkit);
            LocalTable(roots[3], c.m, new Vector3(2.6f, 0.1f, -1.4f), 0f, c.db.pumpShotgun, c.db.machete);
            LocalItems(roots[4], c.m, new Vector3(2.4f, 0.1f, -1.6f), 0f, ItemType.Pills);
            LocalAmmo(roots[5], c.m, new Vector3(-2.4f, 0.1f, -1.4f));
            // 열쇠 기믹: 서쪽 끝 집은 파란 열쇠로 잠김 (열쇠 = 남쪽 추락 헬기 옆) — 안에 소총·헌팅 라이플·구급상자
            if (_fieldMap == 0)
            {
                LockHouse(c, roots[0], KeyCatalog.Blue, c.m.metal);
                LocalTable(roots[0], c.m, new Vector3(2.6f, 0.1f, -1.4f), 0f, c.db.assaultRifle, c.db.huntingRifle);
                LocalItems(roots[0], c.m, new Vector3(-2.4f, 0.1f, -1.6f), 0f, new[] { ItemType.Medkit, ItemType.Medkit }, ThrowableType.Frag);
            }

            // 교회: 본당(문 = 남쪽 도로 쪽) + 뒤쪽 종탑과 안테나
            Transform church = House(props, "Church", new Vector3(-99f, y, 30f), 180f, 9f, 16f, 6f, _f.stone, _f.roofDark, 0f, 1.8f, 45f);
            Box(church, "Tower", new Vector3(0f, 7.1f, -9.8f), new Vector3(3.6f, 14f, 3.6f), _f.stone);
            Part(church, PrimitiveType.Cube, "Spire", new Vector3(0f, 15.2f, -9.8f), new Vector3(2.6f, 2.6f, 2.6f), _f.roofDark, Quaternion.Euler(45f, 45f, 0f));
            Part(church, PrimitiveType.Cube, "Antenna", new Vector3(0f, 18.2f, -9.8f), new Vector3(0.08f, 3.5f, 0.08f), c.m.metal);
            for (float z = -5f; z <= 4f; z += 1.8f)
            for (int s = -1; s <= 1; s += 2)
                Box(church, "Pew", new Vector3(s * 2.2f, 0.5f, z), new Vector3(2.6f, 0.8f, 0.5f), _f.wood);
            Box(church, "Altar", new Vector3(0f, 0.6f, -6.4f), new Vector3(2.4f, 1f, 1.1f), _f.stone);
            Part(church, PrimitiveType.Cube, "RadioRack", new Vector3(0.6f, 1.35f, -6.4f), new Vector3(0.7f, 0.5f, 0.5f), c.m.metal);
            Part(church, PrimitiveType.Cube, "RadioFace", new Vector3(0.6f, 1.35f, -6.12f), new Vector3(0.6f, 0.3f, 0.04f), c.m.windowLit);
            Reverb(c, "Church", church.TransformPoint(new Vector3(0f, 3f, 0f)), 5f, 10f, AudioReverbPreset.Stoneroom);
            PointLight(props, "ChurchCandle", church.TransformPoint(new Vector3(0f, 2.2f, -5.5f)), new Color(1f, 0.7f, 0.4f), 9f, 1.6f, true);
            PointLight(props, "ChurchLight", church.TransformPoint(new Vector3(0f, 5f, -2f)), new Color(1f, 0.85f, 0.65f), 13f, 1.6f);
            PointLight(props, "ChurchLight", church.TransformPoint(new Vector3(0f, 5f, 4.5f)), new Color(1f, 0.85f, 0.65f), 11f, 1.2f);

            Vector3 devicePos = church.TransformPoint(new Vector3(0f, 0.1f, -5.2f));
            MissionObjective o = Objective(c, "Objective_B_ChurchRelay", devicePos, church.eulerAngles.y + 180f,
                "마을 교회 중계기 업로드", "교회 중계기", "중계기 업로드 시작 (홀드)", MissionObjective.Kind.Defend, 3f, "중계기 업로드 완료");
            o.defendDuration = 45f;
            o.defendRadius = 16f;
            o.startMessage = "업로드 시작! 끝날 때까지 교회를 지켜라!";
            var active = new GameObject("RelayActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = church.TransformPoint(new Vector3(0f, 20f, -9.8f));
            Beacon(active.transform, active.transform.position, new Color(1f, 0.15f, 0.1f), 18f);
            Ambient(active, _sounds.lampBuzz);
            o.activeVisual = active;
            active.SetActive(false);
            Hint(c.events, church.TransformPoint(new Vector3(0f, 2f, 0f)), new Vector3(10f, 4f, 17f), "중계기 업로드: 시작하면 끝날 때까지 근처(16m)를 지켜야 한다");

            Car(props, c.m, G(-108f, 12.5f), 95f);
            Car(props, c.m, G(-60f, 7.5f), 80f, true);
            FireBarrel(props, c.m, G(-90f, 18f));
            Nest(c, new Vector3(-94f, y, 14f), 14, 22f, SpecialType.Hunter);
            return o;
        }

        // 급수탑 언덕 (목표 C: 안테나 정렬, 긴 홀드)
        static MissionObjective WaterTower(Ctx c, Transform props)
        {
            Pad p = _f.pads[4];
            Vector3 o = new Vector3(p.c.x, p.h, p.c.y);
            Transform t = Root(props, "WaterTower", o, 20f);
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -2.4f : 2.4f, z = i < 2 ? -2.4f : 2.4f;
                Box(t, "Leg", new Vector3(x, 6f, z), new Vector3(0.35f, 13f, 0.35f), c.m.rust);
            }
            Box(t, "Brace", new Vector3(0f, 6f, -2.4f), new Vector3(4.8f, 0.2f, 0.2f), c.m.rust);
            Box(t, "Brace", new Vector3(0f, 6f, 2.4f), new Vector3(4.8f, 0.2f, 0.2f), c.m.rust);
            Box(t, "Platform", new Vector3(0f, 12.2f, 0f), new Vector3(6.4f, 0.25f, 6.4f), c.m.rust);
            var tank = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tank.name = "Tank";
            tank.transform.SetParent(t, false);
            tank.transform.localPosition = new Vector3(0f, 15f, 0f);
            tank.transform.localScale = new Vector3(7f, 2.6f, 7f);
            tank.GetComponent<Renderer>().sharedMaterial = c.m.rust;
            tank.isStatic = true;
            Part(t, PrimitiveType.Sphere, "TankRoof", new Vector3(0f, 17.7f, 0f), new Vector3(7f, 1.6f, 7f), c.m.rust);
            Part(t, PrimitiveType.Cube, "Antenna", new Vector3(0f, 20f, 0f), new Vector3(0.1f, 4f, 0.1f), c.m.metal);

            // 안테나 제어함 (탑 아래)
            Box(t, "ControlBox", new Vector3(0f, 0.8f, 3.6f), new Vector3(1f, 1.4f, 0.6f), c.m.metal);
            Part(t, PrimitiveType.Cube, "ControlPanel", new Vector3(0f, 1f, 3.92f), new Vector3(0.7f, 0.5f, 0.04f), c.m.windowLit);
            MissionObjective obj = Objective(c, "Objective_C_Antenna", t.TransformPoint(new Vector3(0f, 0f, 4.8f)), t.eulerAngles.y + 180f,
                "급수탑 안테나 정렬", "급수탑", "안테나 정렬 (홀드)", MissionObjective.Kind.Hold, 8f, "안테나 정렬 완료");
            obj.panicWaves = 0;
            var active = new GameObject("AntennaActive");
            active.transform.SetParent(c.dyn, false);
            active.transform.position = t.TransformPoint(new Vector3(0f, 22.2f, 0f));
            Beacon(active.transform, active.transform.position, new Color(1f, 0.2f, 0.1f), 20f);
            obj.activeVisual = active;
            active.SetActive(false);
            LocalAmmo(t, c.m, new Vector3(-3.6f, 0f, 3f));
            LocalItems(t, c.m, new Vector3(3.8f, 0f, 2.6f), 90f, ItemType.Pills);
            Hint(c.events, o + Vector3.up * 2f, new Vector3(16f, 6f, 16f), "안테나 정렬: 8초 동안 손을 못 쓴다 · 팀원이 엄호하게 하라");

            // 언덕의 바위
            for (int i = 0; i < 10; i++)
            {
                float a = i / 10f * Mathf.PI * 2f + Rand(-0.2f, 0.2f), r = Rand(16f, 34f);
                Rock(props, o.x + Mathf.Cos(a) * r, o.z + Mathf.Sin(a) * r, Rand(1.2f, 2.6f));
            }
            Nest(c, o, 8, 18f, SpecialType.Smoker);
            return obj;
        }

        // 주유소 (교차로 북동): 캐노피·주유기·매점, 경보차
        static void GasStation(Ctx c, Transform props)
        {
            Pad p = _f.pads[1];
            Vector3 o = new Vector3(p.c.x, p.h, p.c.y);
            Box(props, "StationSlab", o + new Vector3(-3f, -0.45f, 0f), new Vector3(22f, 1f, 18f), c.m.concrete);
            for (int i = 0; i < 4; i++)
                Box(props, "CanopyPillar", o + new Vector3(i % 2 == 0 ? -8f : 0f, 2.3f, i < 2 ? -4f : 4f), new Vector3(0.4f, 4.6f, 0.4f), c.m.concrete);
            Box(props, "Canopy", o + new Vector3(-4f, 4.8f, 0f), new Vector3(12f, 0.5f, 11f), _f.whitePaint);
            for (int i = 0; i < 2; i++)
            {
                Vector3 isl = o + new Vector3(-4f, 0f, i == 0 ? -2.5f : 2.5f);
                Box(props, "PumpIsland", isl + Vector3.up * 0.12f, new Vector3(4f, 0.25f, 1.2f), c.m.concrete);
                Box(props, "Pump", isl + new Vector3(-0.9f, 0.9f, 0f), new Vector3(0.6f, 1.6f, 0.7f), c.m.carRed);
                Box(props, "Pump", isl + new Vector3(0.9f, 0.9f, 0f), new Vector3(0.6f, 1.6f, 0.7f), c.m.carRed);
            }
            PointLight(props, "CanopyLight", o + new Vector3(-4f, 4.4f, -2f), new Color(0.9f, 0.95f, 1f), 13f, 2.2f, true, true);
            PointLight(props, "CanopyLight", o + new Vector3(-4f, 4.4f, 2.5f), new Color(0.9f, 0.95f, 1f), 13f, 2.2f);
            Transform store = House(props, "GasStore", o + new Vector3(7f, 0f, 0f), -90f, 10f, 8f, 3.6f, c.m.beige, _f.roofDark, -2f, 1.6f, 8f);
            Box(store, "Counter", new Vector3(2.6f, 0.55f, 1.4f), new Vector3(3f, 0.9f, 0.8f), c.m.shelf);
            Box(store, "Shelf", new Vector3(-1.5f, 0.9f, -2.5f), new Vector3(4f, 1.6f, 0.6f), c.m.shelf);
            LocalItems(store, c.m, new Vector3(2.8f, 0.1f, -2.2f), 90f, ItemType.Pills, ItemType.Pills);
            if (c.db.vector != null) LocalTable(store, c.m, new Vector3(-3.6f, 0.1f, 0.5f), 0f, c.db.smg, c.db.vector);
            else LocalTable(store, c.m, new Vector3(-3.6f, 0.1f, 0.5f), 0f, c.db.smg);
            LocalAmmo(store, c.m, new Vector3(3.8f, 0.1f, 2.6f));
            Car(props, c.m, o + new Vector3(-4f, 0f, -6.5f), 90f, true);
            Car(props, c.m, o + new Vector3(-6f, 0f, 7f), 260f);
            // 좀비 대신 중립 생존자 무리가 주유소를 지킨다 (쏘지 않으면 공격하지 않고 감염자와 싸운다)
            Camp(c, o + new Vector3(-2f, 0f, 0f), HumanFaction.Neutral, 3, 6f, c.db.smg, c.db.pistol, c.db.pumpShotgun);
            Hint(c.events, o + Vector3.up * 2f, new Vector3(40f, 8f, 36f), "주유소의 생존자들은 중립이다 · 쏘지 않으면 공격하지 않는다 (맞히면 무리 전체가 적이 된다)");
        }

        // 통신 기지 (북쪽 언덕): 철조망 울타리·안테나 철탑·관리동 (좋은 보급, 선택 거점)
        static void CommStation(Ctx c, Transform props)
        {
            Pad p = _f.pads[5];
            Vector3 o = new Vector3(p.c.x, p.h, p.c.y);
            float h = 2.4f;
            for (int s = -1; s <= 1; s += 2)
            {
                Box(props, "FenceE", o + new Vector3(s * 12f, h * 0.5f, 0f), new Vector3(0.1f, h, 24f), c.m.metal);
                Box(props, "FenceN", o + new Vector3(0f, h * 0.5f, 12f), new Vector3(24f, h, 0.1f), c.m.metal);
            }
            // 남쪽 문 (가운데 6m 열림)
            Box(props, "FenceS", o + new Vector3(-7.5f, h * 0.5f, -12f), new Vector3(9f, h, 0.1f), c.m.metal);
            Box(props, "FenceS", o + new Vector3(7.5f, h * 0.5f, -12f), new Vector3(9f, h, 0.1f), c.m.metal);
            Transform mast = Root(props, "Mast", o + new Vector3(3f, 0f, 4f), 0f);
            for (int i = 0; i < 4; i++)
                Box(mast, "MastLeg", new Vector3(i % 2 == 0 ? -0.6f : 0.6f, 13f, i < 2 ? -0.6f : 0.6f), new Vector3(0.15f, 26f, 0.15f), _f.steel);
            for (float yy = 2f; yy < 26f; yy += 3f)
                Part(mast, PrimitiveType.Cube, "MastBrace", new Vector3(0f, yy, 0f), new Vector3(1.35f, 0.08f, 1.35f), _f.steel);
            Beacon(mast, mast.TransformPoint(new Vector3(0f, 26.6f, 0f)), new Color(1f, 0.15f, 0.1f), 10f);
            Part(props, PrimitiveType.Cylinder, "Dish", o + new Vector3(-6f, 3.2f, 6f), new Vector3(3.2f, 0.12f, 3.2f), _f.whitePaint, Quaternion.Euler(-55f, 30f, 0f));
            Box(props, "DishPost", o + new Vector3(-6f, 1.4f, 6f), new Vector3(0.3f, 2.8f, 0.3f), _f.steel);
            Transform hut = House(props, "CommHut", o + new Vector3(-5f, 0f, -4f), 90f, 7f, 5.5f, 3f, c.m.concrete, _f.roofDark, 0f, 1.4f, 10f);
            LocalTable(hut, c.m, new Vector3(-2.4f, 0.1f, -0.6f), 0f, c.db.assaultRifle, c.db.huntingRifle);
            LocalItems(hut, c.m, new Vector3(2.4f, 0.1f, -0.8f), 0f, ItemType.Medkit, ItemType.Medkit);
            LocalAmmo(hut, c.m, new Vector3(0f, 0.1f, -1.8f));
            // 좋은 장비 (약탈자가 지키는 마당, 철탑 남쪽)
            Transform gearRoot = Root(props, "CommGear", o + new Vector3(7.5f, 0f, -5f), 0f);
            GearTable(gearRoot, c.m, Vector3.zero, c.db, "Armor_Heavy", "Armor_Plate", "Belt_Ammo", "Backpack_Ammo", "Backpack_Weapon");
            Lamp(props, c.m, o + new Vector3(0f, 0f, -13f), true, true);
            // 약탈자 캠프: 좋은 보급을 지키는 적대 인간형 적 (좀비 둥지 대신)
            Camp(c, o + new Vector3(0f, 0f, -2f), HumanFaction.Hostile, 4, 8f, c.db.assaultRifle, c.db.smg, c.db.pumpShotgun, c.db.huntingRifle);
            Hint(c.events, o + new Vector3(0f, 2f, -24f), new Vector3(30f, 8f, 16f), "통신 기지에 약탈자들이 진을 쳤다 · 보면 바로 쏜다");
        }

        // 추락 헬기 (남쪽): 잔해 + 불 + 보급
        static void CrashSite(Ctx c, Transform props)
        {
            Pad p = _f.pads[7];
            Vector3 o = new Vector3(p.c.x, p.h, p.c.y);
            Transform w = Root(props, "HeliWreck", o, 35f);
            Box(w, "Hull", new Vector3(0f, 1.1f, 0f), new Vector3(2.4f, 2.2f, 5.6f), _f.heli, 0f, 12f);
            Box(w, "TailBroken", new Vector3(2.5f, 0.5f, -5f), new Vector3(0.6f, 0.7f, 4.5f), _f.heli, 25f, -6f);
            Part(w, PrimitiveType.Cube, "Blade", new Vector3(-3f, 0.12f, 2f), new Vector3(0.35f, 0.06f, 6f), c.m.metal, Quaternion.Euler(0f, 70f, 4f));
            Part(w, PrimitiveType.Cube, "Blade", new Vector3(3.5f, 0.1f, 3.5f), new Vector3(0.35f, 0.06f, 5f), c.m.metal, Quaternion.Euler(0f, -20f, -3f));
            FireBarrel(props, c.m, o + new Vector3(-3f, 0f, -3f));
            LocalTable(w, c.m, new Vector3(-3.4f, 0f, 3.4f), 90f, c.db.pumpShotgun);
            LocalItems(w, c.m, new Vector3(3.2f, 0f, -2.6f), 0f, ItemType.Medkit);
            KeyFactory.PlaceKey(w, KeyCatalog.Blue, new Vector3(-1.9f, 0.02f, -1.2f), 20f); // 마을 서쪽 끝 집 열쇠
            Nest(c, o, 6, 10f);
        }

        // 헬기 착륙장 (탈출): 콘크리트 패드 + H 표시 + 신호 상자, 피날레(헬기) + 탑승 구역
        // 거치 무기 (오픈 미션 웨이브 지점): 방어 목표(B) 둘레 빈 바닥에 중기관총 + 착륙장 남쪽 두 모서리에 미니건·자동 유탄발사기 (탈출 호드·탱크)
        static void FieldMounted(Ctx c, MissionObjective defend, Transform lz)
        {
            if (defend != null)
            {
                Vector3 d = defend.transform.position;
                Vector3 spot = MountedGunFactory.FindSpot(d, 5f, 9f, defend.transform.eulerAngles.y, false);
                Vector3 away = spot - d;
                away.y = 0f;
                if (away.sqrMagnitude > 1f) Mounted(c, MountedType.HeavyMG, spot, Mathf.Atan2(away.x, away.z) * Mathf.Rad2Deg, 180f);
                else Debug.LogWarning($"[L4D] {FieldMapNames[_fieldMap]}: 방어 목표 둘레에 거치 무기 놓을 자리가 없다");
            }
            if (lz != null)
            {
                Vector3 o = lz.position - Vector3.up * 3f;
                Mounted(c, MountedType.Minigun, o + new Vector3(-5.5f, 0f, -5.5f), 225f, 180f);
                Mounted(c, MountedType.Launcher, o + new Vector3(5.5f, 0f, -5.5f), 135f, 180f);
            }
        }

        static FinaleController LandingZone(Ctx c, Transform props, out Transform marker, Vector3? approach = null)
        {
            Pad p = _f.pads[6];
            Vector3 o = new Vector3(p.c.x, p.h, p.c.y);
            Box(props, "LZPad", o + new Vector3(0f, -0.4f, 0f), new Vector3(18f, 0.92f, 18f), _f.slab);
            Box(props, "H_L", o + new Vector3(-2.2f, 0.07f, 0f), new Vector3(0.9f, 0.04f, 7f), _f.mark).GetComponent<Collider>().enabled = false;
            Box(props, "H_R", o + new Vector3(2.2f, 0.07f, 0f), new Vector3(0.9f, 0.04f, 7f), _f.mark).GetComponent<Collider>().enabled = false;
            Box(props, "H_M", o + new Vector3(0f, 0.07f, 0f), new Vector3(3.5f, 0.04f, 0.9f), _f.mark).GetComponent<Collider>().enabled = false;
            for (int i = 0; i < 4; i++)
            {
                Vector3 corner = o + new Vector3(i % 2 == 0 ? -8.4f : 8.4f, 0.15f, i < 2 ? -8.4f : 8.4f);
                Part(props, PrimitiveType.Cube, "LZLight", corner, new Vector3(0.3f, 0.2f, 0.3f), Mat("F_LZGreen", new Color(0.2f, 0.6f, 0.25f), 0.5f, 0f, new Color(0.3f, 1f, 0.4f) * 2f));
            }
            Box(props, "WindsockPole", o + new Vector3(10.5f, 2.5f, 9f), new Vector3(0.12f, 5f, 0.12f), c.m.pole);
            Part(props, PrimitiveType.Cylinder, "Windsock", o + new Vector3(11.4f, 4.8f, 9f), new Vector3(0.4f, 0.8f, 0.4f), c.m.hazard, Quaternion.Euler(0f, 0f, 80f));

            marker = Empty(props, "LZMarker", o + Vector3.up * 3f);

            var finaleGo = new GameObject("Extraction");
            finaleGo.transform.SetParent(c.dyn, false);
            finaleGo.transform.position = o;
            var finale = finaleGo.AddComponent<FinaleController>();
            finale.horde1Duration = 50f;
            finale.tankTimeout = 75f;
            finale.secondTank = false;
            finale.waveInterval = 11f;
            finale.vehicleName = "헬기";
            finale.helicopter = true;
            finale.vehicleApproach = approach ?? new Vector3(-120f, 60f, 100f);
            finale.vehicleTravelTime = 16f;
            finale.rescueVehicle = Helicopter(c, o + new Vector3(2f, 0.08f, 2f), 130f);

            // 신호 상자 (목표를 모두 끝내야 쓸 수 있다)
            var radio = new GameObject("FlareCrate") { layer = Layers.Interactable };
            radio.transform.SetParent(c.dyn, false);
            // 포커스 점 = 상자 높이 (오브젝트 위치)
            radio.transform.position = o + new Vector3(-10.5f, 0.7f, -6f);
            var col = radio.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(1.6f, 1.4f, 1.6f);
            var fr = radio.AddComponent<FinaleRadio>();
            fr.finale = finale;
            fr.prompt = "신호탄으로 구조 헬기 호출 (홀드)";
            fr.holdDuration = 2f;
            Box(props, "FlareBox", radio.transform.position + new Vector3(0f, -0.35f, 0.9f), new Vector3(1.1f, 0.7f, 0.7f), _f.olive);
            Part(props, PrimitiveType.Cylinder, "Flare", radio.transform.position + new Vector3(0.2f, 0.15f, 0.9f), new Vector3(0.12f, 0.15f, 0.12f), c.m.button);

            var zone = ZoneGet<RescueZone>(c.events, "RescueZone", o + Vector3.up * 2f, new Vector3(20f, 6f, 20f));
            zone.finale = finale;
            Hint(c.events, o + Vector3.up * 2f, new Vector3(30f, 8f, 30f), "헬기 착륙장 · 목표 3곳을 모두 끝내면 신호탄으로 헬기를 부를 수 있다");
            return finale;
        }

        // 구조 헬기 (콜라이더 없음, FinaleController 가 접근 위치에서 착륙 지점으로 옮긴다)
        static Transform Helicopter(Ctx c, Vector3 pos, float yaw)
        {
            Transform h = Root(c.dyn, "RescueHelicopter", pos, yaw);
            EnvMeshes.MakeHeliBody(Part(h, PrimitiveType.Capsule, "Body", new Vector3(0f, 1.8f, 0f), new Vector3(2.4f, 3f, 2.2f), _f.heli, Quaternion.Euler(90f, 0f, 0f)));
            Part(h, PrimitiveType.Sphere, "Cockpit", new Vector3(0f, 2f, 2.4f), new Vector3(2f, 1.5f, 2.1f), c.m.glass);
            Part(h, PrimitiveType.Cube, "TailBoom", new Vector3(0f, 2.3f, -5.4f), new Vector3(0.55f, 0.6f, 6f), _f.heli);
            Part(h, PrimitiveType.Cube, "TailFin", new Vector3(0f, 3.1f, -8.3f), new Vector3(0.15f, 1.6f, 1f), _f.heli);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(h, PrimitiveType.Cube, "Skid", new Vector3(s * 1.25f, 0.06f, 0.2f), new Vector3(0.12f, 0.12f, 4.6f), c.m.metal);
                Part(h, PrimitiveType.Cube, "Strut", new Vector3(s * 1.15f, 0.45f, 1.2f), new Vector3(0.08f, 0.8f, 0.08f), c.m.metal);
                Part(h, PrimitiveType.Cube, "Strut", new Vector3(s * 1.15f, 0.45f, -0.9f), new Vector3(0.08f, 0.8f, 0.08f), c.m.metal);
            }
            Transform rotor = Empty(h, "MainRotor", new Vector3(0f, 3.35f, 0f));
            rotor.gameObject.AddComponent<Spinner>().speed = 900f;
            Part(rotor, PrimitiveType.Cube, "Blade", Vector3.zero, new Vector3(0.35f, 0.05f, 13f), c.m.metal);
            Part(rotor, PrimitiveType.Cube, "Blade", Vector3.zero, new Vector3(13f, 0.05f, 0.35f), c.m.metal);
            Part(rotor, PrimitiveType.Cylinder, "Hub", Vector3.zero, new Vector3(0.5f, 0.15f, 0.5f), c.m.metal);
            Transform tail = Empty(h, "TailRotor", new Vector3(0.3f, 3.1f, -8.3f));
            var sp = tail.gameObject.AddComponent<Spinner>();
            sp.axis = Vector3.right;
            sp.speed = 1600f;
            Part(tail, PrimitiveType.Cube, "TailBlade", Vector3.zero, new Vector3(0.05f, 2.2f, 0.2f), c.m.metal);
            Part(tail, PrimitiveType.Cube, "TailBlade", Vector3.zero, new Vector3(0.05f, 0.2f, 2.2f), c.m.metal);
            var lightGo = new GameObject("Searchlight");
            lightGo.transform.SetParent(h, false);
            lightGo.transform.localPosition = new Vector3(0f, 1f, 3.2f);
            lightGo.transform.localRotation = Quaternion.Euler(50f, 0f, 0f);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Spot;
            l.range = 60f;
            l.spotAngle = 40f;
            l.intensity = 6f;
            l.color = new Color(1f, 0.96f, 0.85f);
            return h;
        }

        // ---------------- Scatter ----------------

        static void Rock(Transform parent, float x, float z, float size)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Rock";
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            Vector3 scale = new Vector3(size * Rand(1f, 1.6f), size * Rand(0.6f, 1f), size * Rand(1f, 1.6f));
            go.transform.position = new Vector3(x, H(x, z) + scale.y * 0.15f, z);
            go.transform.rotation = Quaternion.Euler(Rand(-10f, 10f), Rand(0f, 360f), Rand(-10f, 10f));
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = _f.rock;
            go.AddComponent<MeshCollider>();
            go.isStatic = true;
            EnvMeshes.MakeRock(go); // 콜라이더는 구 그대로, 보이는 메시만 울퉁불퉁한 바위로
        }

        static void RoadsideClutter(Ctx c, Transform props)
        {
            (float x, float z, float yaw, bool alarm)[] cars = _fieldMap == 1 ? LoggingCars : _fieldMap == 2 ? DesertCars : new[]
            {
                (-3.5f, -96f, 172f, false), (-8.5f, -56f, 195f, false), (2.5f, -18f, 8f, false), (13f, 44f, 12f, false), (7f, 76f, 160f, false),
                (-38f, 4f, 95f, false), (-136f, 17f, 92f, false), (46f, 1.5f, 88f, false), (72f, -2.5f, 96f, true), (118f, -5f, 84f, false),
                (-14f, 122f, 175f, false),
            };
            foreach (var cc in cars) Car(props, c.m, G(cc.x, cc.z), cc.yaw, cc.alarm);
            // 전봇대 (동서 도로 북쪽)
            foreach (Road r in _f.roads)
            {
                if (_fieldMap == 0 ? r.dirt || r.pts[0].x > -10f : !r.poles) continue; // 농촌 = 동서 도로만 (첫 점이 서쪽 끝), 새 맵 = 정한 도로
                for (int i = 0; i < r.pts.Length - 1; i++)
                {
                    Vector2 a = r.pts[i], b = r.pts[i + 1];
                    float len = Vector2.Distance(a, b);
                    Vector2 n = new Vector2(-(b - a).y, (b - a).x).normalized;
                    for (float t = 0f; t < len; t += 26f)
                    {
                        Vector2 q = Vector2.Lerp(a, b, t / len) + n * 6.5f;
                        if (RoadDistance(q.x, q.y, out _, out Road near) < near.half + 1.5f || InPad(q, 1f)) continue;
                        Vector3 g = G(q.x, q.y);
                        Box(props, "PowerPole", g + Vector3.up * 4f, new Vector3(0.28f, 8f, 0.28f), _f.wood);
                        Part(props, PrimitiveType.Cube, "PoleArm", g + Vector3.up * 7.4f, new Vector3(1.8f, 0.12f, 0.12f), _f.wood,
                            Quaternion.Euler(0f, Mathf.Atan2(n.x, n.y) * Mathf.Rad2Deg, 0f));
                    }
                }
            }
            int rocks = 0;
            float area = PlayHalf / 140f * (PlayHalf / 140f); // 넓어진 만큼 더 (배틀로얄)
            float rockMul = _fieldMap == 1 ? 1.4f : _fieldMap == 2 ? 1.8f : 1f; // 산비탈 · 사막은 바위가 더 많다
            for (int i = 0; i < 400 * area * rockMul && rocks < 40 * area * rockMul; i++)
            {
                float x = Rand(-PlayHalf + 5f, PlayHalf - 5f), z = Rand(-PlayHalf + 5f, PlayHalf - 5f);
                if (!FreeSpot(x, z, 3f)) continue;
                Rock(props, x, z, Rand(0.8f, _fieldMap == 2 ? 3.2f : 2.4f));
                rocks++;
            }
        }

        // 나무: 숲 몇 군데 + 흩어진 나무 + 경계를 두르는 숲
        static void Nature(Ctx c, Transform parent)
        {
            if (_fieldMap == 2)
            {
                DesertNature(c, parent);
                return;
            }
            // 침엽수 비율 (벌목장 = 소나무 숲)
            float conifer = _fieldMap == 1 ? 0.85f : 0.45f, conifer2 = _fieldMap == 1 ? 0.8f : 0.3f, conifer3 = _fieldMap == 1 ? 0.9f : 0.6f;
            (float x, float z, float r, int n)[] forests = _fieldMap == 1 ? LoggingForests : new[]
            {
                (-105f, 72f, 28f, 46), (105f, 58f, 26f, 40), (-40f, -28f, 18f, 22), (100f, -114f, 22f, 26), (-112f, -116f, 22f, 26), (10f, 126f, 14f, 14),
                (-60f, 60f, 16f, 16),
            };
            foreach (var fo in forests)
            {
                int placed = 0;
                for (int i = 0; i < fo.n * 4 && placed < fo.n; i++)
                {
                    Vector2 q = Random2(fo.r);
                    float x = fo.x + q.x, z = fo.z + q.y;
                    if (!FreeSpot(x, z, 2.5f)) continue;
                    Tree(parent, x, z, Rand(0.8f, 1.3f), _rng.NextDouble() < conifer ? 1 : 0);
                    placed++;
                }
            }
            float area = PlayHalf / 140f * (PlayHalf / 140f);
            float scatter = _fieldMap == 1 ? 2.2f : 1f;
            for (int i = 0, placed = 0; i < 300 * area * scatter && placed < 45 * area * scatter; i++)
            {
                float x = Rand(-PlayHalf + 8f, PlayHalf - 8f), z = Rand(-PlayHalf + 8f, PlayHalf - 8f);
                if (!FreeSpot(x, z, 5f)) continue;
                Tree(parent, x, z, Rand(0.8f, 1.4f), _rng.NextDouble() < conifer2 ? 1 : 0);
                placed++;
            }
            // 경계 숲 (보이지 않는 벽 안팎으로 두 줄)
            foreach (float band in new[] { PlayHalf - 3f, PlayHalf + 8f })
                for (float t = -FieldHalf + 4f; t < FieldHalf - 4f; t += Rand(7f, 10f))
                for (int side = 0; side < 4; side++)
                {
                    float jitter = Rand(-2f, 2f);
                    float x = side < 2 ? t : (side == 2 ? band + jitter : -band - jitter);
                    float z = side < 2 ? (side == 0 ? band + jitter : -band - jitter) : t;
                    if (RoadDistance(x, z, out _, out Road road) < road.half + 2f) continue;
                    Tree(parent, x, z, Rand(1f, 1.5f), _rng.NextDouble() < conifer3 ? 1 : 0);
                }
            if (_fieldMap == 1) LoggingStumps(parent);
        }

        static Vector2 Random2(float r)
        {
            float a = Rand(0f, Mathf.PI * 2f), d = Mathf.Sqrt(Rand(0f, 1f)) * r;
            return new Vector2(Mathf.Cos(a) * d, Mathf.Sin(a) * d);
        }

        // kind 0 = 활엽수(둥근 수관), 1 = 침엽수(길쭉한 수관). 줄기만 콜라이더
        static void Tree(Transform parent, float x, float z, float s, int kind)
        {
            Transform root = Root(parent, "Tree", new Vector3(x, H(x, z), z), Rand(0f, 360f));
            root.gameObject.isStatic = true;
            float th = (kind == 1 ? 5.5f : 3.4f) * s, tr = 0.2f * s + 0.08f;
            var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            trunk.name = "Trunk";
            trunk.transform.SetParent(root, false);
            trunk.transform.localPosition = new Vector3(0f, th * 0.5f - 0.3f, 0f);
            trunk.transform.localScale = new Vector3(tr * 2f, th * 0.5f + 0.15f, tr * 2f);
            trunk.GetComponent<Renderer>().sharedMaterial = _f.trunk;
            trunk.isStatic = true;
            Material leaf = _rng.Next(3) switch { 0 => _f.leafA, 1 => _f.leafB, _ => _f.leafC };
            if (EnvMeshes.Active)
            {
                // 줄기 원기둥은 콜라이더만 남기고, 줄기 + 수관을 합친 절차 메시 하나를 보인다 (나무 한 그루 = 렌더러 1개)
                Object.DestroyImmediate(trunk.GetComponent<MeshRenderer>());
                Object.DestroyImmediate(trunk.GetComponent<MeshFilter>());
                EnvMeshes.MakeTree(root, kind, s, _f.trunk, leaf);
                return;
            }
            if (kind == 1)
            {
                Part(root, PrimitiveType.Sphere, "Crown", new Vector3(0f, th * 0.8f, 0f), new Vector3(2.8f, 6f, 2.8f) * s, leaf).isStatic = true;
                Part(root, PrimitiveType.Sphere, "CrownTop", new Vector3(0f, th * 1.25f, 0f), new Vector3(1.8f, 3.6f, 1.8f) * s, leaf).isStatic = true;
            }
            else
            {
                Part(root, PrimitiveType.Sphere, "Crown", new Vector3(0f, th + 1.4f * s, 0f), new Vector3(4.4f, 3.4f, 4.4f) * s, leaf).isStatic = true;
                Part(root, PrimitiveType.Sphere, "Crown2", new Vector3(0.9f * s, th + 0.7f * s, 0.5f * s), new Vector3(2.8f, 2.4f, 2.8f) * s, leaf).isStatic = true;
            }
        }
    }
}
