using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;
using static L4D.EditorTools.SpawnZoneBuilder;

namespace L4D.EditorTools
{
    // 오픈 필드 맵 2·3 (산간 벌목장 · 사막 정유 기지, 2026-11-06 사용자 요청 "오픈 필드 미션용 맵 2개 + 배틀로얄·오픈 미션 변형") 공용 도구:
    //   도로 추가 · 격자 스폰 구역 · 정찰대 · 통나무 더미 · 다리 넷 달린 탑. 맵 정의는 CampaignBuilder.FieldLogging / .FieldDesert
    public static partial class CampaignBuilder
    {
        static void AddRoad(Field f, float half, bool dirt, bool poles, params float[] xz)
        {
            var pts = new Vector2[xz.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new Vector2(xz[i * 2], xz[i * 2 + 1]);
            f.roads.Add(new Road { pts = pts, half = half, dirt = dirt, poles = poles });
        }

        static void AddPad(Field f, float x, float z, float r) => f.pads.Add(new Pad { c = new Vector2(x, z), r = r, h = SmoothH(x, z) });

        static Vector3 PadCenter(int i) => new Vector3(_f.pads[i].c.x, _f.pads[i].h, _f.pads[i].c.y);

        // 탁상지(메사): 꼭대기 평평 + 가파른 옆면 (7m 폭 비탈 — NavMesh 가 못 오르는 절벽 = 엄폐물)
        static float Mesa(float x, float z, float cx, float cz, float r, float h)
        {
            float d = Vector2.Distance(new Vector2(x, z), new Vector2(cx, cz));
            return h * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(r - 7f, r + 1f, d)));
        }

        // 격자 스폰 구역 (34m 상자, 46m 간격): 출발 지점 50m · 인간형 캠프 · 탁상지 둘레는 비우고, 착륙장 60m 안은 탱크까지
        static void FieldGridZones(Vector2 start, Vector2 lz, params (Vector2 c, float r)[] avoid)
        {
            Transform root = SpawnZoneBuilder.Root();
            int i = 1;
            for (float x = -115f; x <= 115.1f; x += 46f)
            for (float z = -115f; z <= 115.1f; z += 46f)
            {
                var c = new Vector2(x, z);
                if (Vector2.Distance(c, start) < 50f) continue;
                bool skip = false;
                foreach ((Vector2 ac, float ar) in avoid)
                    if (Vector2.Distance(c, ac) < ar) skip = true;
                if (skip) continue;
                SpawnZoneKind kind = Vector2.Distance(c, lz) < 60f ? CHST : CHS;
                string ns = z >= 0f ? "북" : "남", ew = x >= 0f ? "동" : "서";
                SpawnZoneBuilder.Zone(root, i++, $"들판_{ns}{Mathf.Abs(z):0}_{ew}{Mathf.Abs(x):0}", Ground(x, z), new Vector2(34f, 34f), kind, height: 18f);
            }
        }

        static Transform PatrolRoot()
        {
            GameObject old = GameObject.Find("Patrols");
            if (old != null) Object.DestroyImmediate(old);
            return new GameObject("Patrols").transform;
        }

        static void AddPatrol(Transform root, string name, PatrolKind kind, int count, bool loop, float speed, float spread, float startAt, WeaponData[] weapons,
            params float[] xz)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var route = new Vector3[xz.Length / 2];
            for (int i = 0; i < route.Length; i++) route[i] = Ground(xz[i * 2], xz[i * 2 + 1]);
            go.transform.position = route[0];
            var p = go.AddComponent<Patrol>();
            p.kind = kind;
            p.count = count;
            p.loop = loop;
            p.speed = speed;
            p.spread = spread;
            p.startAt = startAt;
            p.weapons = weapons ?? new WeaponData[0];
            p.route = route;
        }

        // 통나무 더미: 원기둥 통나무(장식) + 보이지 않는 상자 콜라이더 하나 (NavMesh·총알·파쿠르는 상자로). pos = 땅 높이, 통나무는 로컬 z 방향
        static void LogPile(Transform parent, Vector3 pos, float yaw, float length, int rows, int perRow, Material log, Material logEnd)
        {
            Transform r = Root(parent, "LogPile", pos, yaw);
            const float d = 0.55f;
            float rowH = d * 0.87f;
            for (int row = 0; row < rows; row++)
            {
                int n = perRow - row;
                for (int i = 0; i < n; i++)
                {
                    float x = (i - (n - 1) * 0.5f) * d;
                    float y = d * 0.5f + row * rowH;
                    float len = length * Rand(0.92f, 1.04f);
                    Part(r, PrimitiveType.Cylinder, "Log", new Vector3(x, y, Rand(-0.15f, 0.15f)), new Vector3(d, len * 0.5f, d), log, Quaternion.Euler(90f, 0f, 0f));
                    if (logEnd != null)
                        Part(r, PrimitiveType.Cylinder, "LogEnd", new Vector3(x, y, len * 0.5f + 0.01f), new Vector3(d * 0.86f, 0.01f, d * 0.86f), logEnd, Quaternion.Euler(90f, 0f, 0f));
                }
            }
            float h = d + (rows - 1) * rowH;
            GameObject col = Box(r, "LogPileCollider", new Vector3(0f, h * 0.5f, 0f), new Vector3(perRow * d, h, length), log);
            col.GetComponent<Renderer>().enabled = false;
        }

        // 다리 넷 달린 탑 (감시탑·관제탑): 다리 + 가새 + 꼭대기 바닥·난간·창·지붕. 오르지 않는다 (장식 + 다리 콜라이더). 반환 = 루트, top = 꼭대기 바닥 높이(로컬)
        static Transform LegTower(Transform parent, string name, Vector3 pos, float yaw, float height, float half, Material legs, Material cab, Material roof)
        {
            Transform t = Root(parent, name, pos, yaw);
            for (int i = 0; i < 4; i++)
            {
                float x = i % 2 == 0 ? -half : half, z = i < 2 ? -half : half;
                Box(t, "Leg", new Vector3(x, height * 0.5f, z), new Vector3(0.3f, height, 0.3f), legs);
            }
            for (float y = height * 0.3f; y < height - 1f; y += height * 0.3f)
            {
                Part(t, PrimitiveType.Cube, "Brace", new Vector3(0f, y, -half), new Vector3(half * 2f, 0.15f, 0.15f), legs);
                Part(t, PrimitiveType.Cube, "Brace", new Vector3(0f, y, half), new Vector3(half * 2f, 0.15f, 0.15f), legs);
                Part(t, PrimitiveType.Cube, "Brace", new Vector3(-half, y, 0f), new Vector3(0.15f, 0.15f, half * 2f), legs);
                Part(t, PrimitiveType.Cube, "Brace", new Vector3(half, y, 0f), new Vector3(0.15f, 0.15f, half * 2f), legs);
            }
            float cabHalf = half + 0.6f;
            Box(t, "CabFloor", new Vector3(0f, height, 0f), new Vector3(cabHalf * 2f, 0.25f, cabHalf * 2f), cab);
            for (int s = -1; s <= 1; s += 2)
            {
                Part(t, PrimitiveType.Cube, "CabWall", new Vector3(0f, height + 0.6f, s * cabHalf), new Vector3(cabHalf * 2f, 1.1f, 0.12f), cab);
                Part(t, PrimitiveType.Cube, "CabWall", new Vector3(s * cabHalf, height + 0.6f, 0f), new Vector3(0.12f, 1.1f, cabHalf * 2f), cab);
                Part(t, PrimitiveType.Cube, "CabGlass", new Vector3(0f, height + 1.65f, s * cabHalf), new Vector3(cabHalf * 2f, 1f, 0.06f), CreateMatsWindow());
                Part(t, PrimitiveType.Cube, "CabGlass", new Vector3(s * cabHalf, height + 1.65f, 0f), new Vector3(0.06f, 1f, cabHalf * 2f), CreateMatsWindow());
            }
            for (int i = 0; i < 4; i++)
                Part(t, PrimitiveType.Cube, "CabPost", new Vector3(i % 2 == 0 ? -cabHalf : cabHalf, height + 1.2f, i < 2 ? -cabHalf : cabHalf), new Vector3(0.14f, 2.4f, 0.14f), legs);
            Part(t, PrimitiveType.Cube, "CabRoof", new Vector3(0f, height + 2.45f, 0f), new Vector3(cabHalf * 2.3f, 0.18f, cabHalf * 2.3f), roof);
            Part(t, PrimitiveType.Cube, "CabRoofTop", new Vector3(0f, height + 2.85f, 0f), new Vector3(cabHalf * 1.3f, 0.9f, cabHalf * 1.3f), roof, Quaternion.Euler(0f, 45f, 0f));
            return t;
        }

        // 원기둥 (탱크·기둥): 메시 콜라이더 (원기둥 기본 캡슐 콜라이더는 납작한 탱크에서 공처럼 부푼다). center = 월드
        static GameObject Cyl(Transform parent, string name, Vector3 center, Vector3 scale, Material mat, bool collider = true)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.position = center;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            if (collider) go.AddComponent<MeshCollider>();
            go.isStatic = true;
            return go;
        }

        // 쓰러진(옆으로 누운) 상자 — Box 는 yaw/pitch 만 받으므로 굴림을 따로
        static GameObject RolledBox(Transform parent, string name, Vector3 center, Vector3 size, Material mat, float yaw, float pitch, float roll)
        {
            GameObject g = Box(parent, name, center, size, mat);
            g.transform.localRotation = Quaternion.Euler(pitch, yaw, roll);
            return g;
        }
    }
}
