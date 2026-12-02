using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 감염자 지형 이동 링크 (2026-12-01 좀비 개편 — 월드워Z 식): 서버가 씬 시작 때 NavMesh 가장자리를 훑어
    //   턱 아래로 뛰어내리기(0.9~5m) · 턱 위로 기어오르기(2.7m 이하는 양방향) 링크를 Jump 구역(NavAreas.Jump)으로 NavMesh 에 더한다.
    //   걸어서 금방 가는 곳(계단·경사로)엔 만들지 않는다. 커먼 좀비만 Jump 를 쓰고(CommonInfected 가 링크에서 뛰어 건넌다),
    //   봇·인간형 적·특수 감염자는 NavAreas.Walk 로 길을 찾는다. 프레임당 시간 예산으로 나눠 만든다 (서버 전용 — 클라이언트는 길찾기 없음).
    public static class InfectedLinks
    {
        public const float MinDrop = 0.9f, MaxDrop = 5f, MaxClimb = 2.7f, Spacing = 2.2f, Probe = 0.7f, MaxReach = 2.2f;

        static readonly List<NavMeshLinkInstance> _links = new List<NavMeshLinkInstance>();
        static readonly List<(Vector3 a, Vector3 b)> _ends = new List<(Vector3 a, Vector3 b)>();
        static readonly Dictionary<Vector2Int, List<int>> _grid = new Dictionary<Vector2Int, List<int>>();
        static NavMeshPath _path;

        public static int Count => _links.Count;
        public static int Climbs { get; private set; }
        public static int Samples { get; private set; }
        public static float BuildMs { get; private set; }
        public static bool Ready { get; private set; }
        public static bool Building { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _links.Clear();
            _ends.Clear();
            _grid.Clear();
            Climbs = Samples = 0;
            BuildMs = 0f;
            Ready = Building = false;
        }

        // 링크 끝점 (진단·지도용)
        public static IReadOnlyList<(Vector3 a, Vector3 b)> Ends => _ends;

        public static void Clear()
        {
            foreach (NavMeshLinkInstance l in _links) NavMesh.RemoveLink(l);
            _links.Clear();
            _ends.Clear();
            _grid.Clear();
            Climbs = Samples = 0;
            Ready = false;
        }

        // budgetMs = 프레임당 시간 예산
        public static IEnumerator Build(float budgetMs = 3f, int maxLinks = 900)
        {
            Clear();
            Building = true;
            if (_path == null) _path = new NavMeshPath();
            var frame = Stopwatch.StartNew();
            var total = Stopwatch.StartNew();
            float idle = 0f;

            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            Vector3[] v = tri.vertices;
            int[] idx = tri.indices;
            // 같은 자리 꼭짓점을 합쳐(타일 경계 중복) 가장자리(삼각형 하나에만 속한 변)를 찾는다
            var weld = new Dictionary<Vector3Int, int>();
            var map = new int[v.Length];
            for (int i = 0; i < v.Length; i++)
            {
                var key = new Vector3Int(Mathf.RoundToInt(v[i].x * 50f), Mathf.RoundToInt(v[i].y * 50f), Mathf.RoundToInt(v[i].z * 50f));
                if (!weld.TryGetValue(key, out int w)) weld[key] = w = i;
                map[i] = w;
            }
            var edges = new Dictionary<long, (int a, int b, int c, int n)>();
            for (int t = 0; t + 2 < idx.Length; t += 3)
                for (int e = 0; e < 3; e++)
                {
                    int a = map[idx[t + e]], b = map[idx[t + (e + 1) % 3]], c = map[idx[t + (e + 2) % 3]];
                    long key = a < b ? ((long)a << 32) | (uint)b : ((long)b << 32) | (uint)a;
                    edges[key] = edges.TryGetValue(key, out var x) ? (x.a, x.b, x.c, x.n + 1) : (a, b, c, 1);
                }
            int envMask = Layers.EnvironmentMask;
            int agentType = NavMesh.GetSettingsByIndex(0).agentTypeID;
            foreach (var kv in edges)
            {
                if (kv.Value.n != 1) continue;
                if (_links.Count >= maxLinks) break;
                Vector3 a = v[kv.Value.a], b = v[kv.Value.b], c = v[kv.Value.c];
                Vector3 e = b - a;
                e.y = 0f;
                float len = e.magnitude;
                if (len < 0.4f) continue;
                Vector3 dir = e / len;
                Vector3 n = Vector3.Cross(Vector3.up, dir);
                Vector3 toC = c - a;
                toC.y = 0f;
                if (Vector3.Dot(n, toC) > 0f) n = -n; // 바깥쪽
                for (float s = Mathf.Min(len * 0.5f, Spacing * 0.5f); s < len; s += Spacing)
                {
                    Samples++;
                    Vector3 p = Vector3.Lerp(a, b, s / len);
                    TryAdd(p, n, envMask, agentType);
                    if (frame.Elapsed.TotalMilliseconds > budgetMs)
                    {
                        idle += (float)frame.Elapsed.TotalMilliseconds;
                        yield return null;
                        frame.Restart();
                    }
                }
            }
            BuildMs = idle + (float)frame.Elapsed.TotalMilliseconds;
            Building = false;
            Ready = true;
            UnityEngine.Debug.Log($"[L4D] 감염자 이동 링크 {_links.Count}개 (기어오르기 {Climbs}) — 가장자리 표본 {Samples}, 계산 {BuildMs:F0}ms / 실제 {total.ElapsedMilliseconds}ms");
        }

        static void TryAdd(Vector3 p, Vector3 n, int envMask, int agentType)
        {
            Vector3 o = p + n * Probe + Vector3.up * 0.3f;
            // 앞이 막혔으면 (벽·높은 난간) 없음 — 허리 높이 난간(1.2m 이하)은 넘는다
            if (Physics.Linecast(p + Vector3.up * 1.3f, o + Vector3.up * 1.0f, envMask, QueryTriggerInteraction.Ignore)) return;
            if (!Physics.Raycast(o, Vector3.down, out RaycastHit hit, MaxDrop + 0.5f, envMask, QueryTriggerInteraction.Ignore)) return;
            float dy = p.y - hit.point.y;
            if (dy < MinDrop || dy > MaxDrop) return;
            if (!NavMesh.SamplePosition(hit.point, out NavMeshHit q, 0.6f, NavMesh.AllAreas)) return;
            if (Mathf.Abs(q.position.y - hit.point.y) > 0.35f) return;
            Vector3 qp = q.position;
            Vector3 flat = qp - p;
            flat.y = 0f;
            if (flat.magnitude > MaxReach) return;
            if (Near(p, qp)) return;
            // 걸어서 금방 가는 곳 (계단·경사로)
            if (NavMesh.CalculatePath(p, qp, NavAreas.Walk, _path) && _path.status == NavMeshPathStatus.PathComplete && Length(_path) < 3f + dy * 2.5f) return;
            bool climb = dy <= MaxClimb;
            NavMeshLinkInstance inst = NavMesh.AddLink(new NavMeshLinkData
            {
                startPosition = p, endPosition = qp, width = 0f, costModifier = -1f, bidirectional = climb,
                area = NavAreas.Jump, agentTypeID = agentType,
            });
            if (!inst.valid) return;
            _links.Add(inst);
            int id = _ends.Count;
            _ends.Add((p, qp));
            if (climb) Climbs++;
            var cell = Cell(p);
            if (!_grid.TryGetValue(cell, out var list)) _grid[cell] = list = new List<int>();
            list.Add(id);
        }

        static Vector2Int Cell(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / 2f), Mathf.FloorToInt(p.z / 2f));

        // 이미 비슷한 링크가 있다 (시작 2m · 끝 2.5m 안)
        static bool Near(Vector3 a, Vector3 b)
        {
            Vector2Int c = Cell(a);
            for (int x = -1; x <= 1; x++)
            for (int z = -1; z <= 1; z++)
            {
                if (!_grid.TryGetValue(new Vector2Int(c.x + x, c.y + z), out var list)) continue;
                foreach (int i in list)
                    if ((_ends[i].a - a).sqrMagnitude < 4f && (_ends[i].b - b).sqrMagnitude < 6.25f) return true;
            }
            return false;
        }

        static float Length(NavMeshPath path)
        {
            Vector3[] c = path.corners;
            float l = 0f;
            for (int i = 1; i < c.Length; i++) l += Vector3.Distance(c[i - 1], c[i]);
            return l;
        }
    }
}
