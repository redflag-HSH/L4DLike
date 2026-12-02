using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    public enum PatrolKind : byte { Zombies, Hostile, Neutral }

    // 정찰대: 정한 경로(route)를 따라 맵을 돌아다니는 무리 (서버 전용 로직 — 대원은 각자 네트워크 스폰되는 좀비/인간형 적이라 따로 복제할 것이 없다).
    //  대열 중심점이 경로(지점 사이는 NavMesh 길)를 speed 로 걷고, 대원은 중심점 기준 대열 자리를 따라간다 (좀비 = 느슨한 무리, 사람 = 지그재그 한 줄).
    //  평온한데 자리에서 처진 대원이 있으면 기다린다. 사람 정찰대는 누가 경계·교전·수색 중이면 멈춰 싸우고 다 끝나면 다시 걷는다.
    //  좀비 정찰대는 추적에 들어간 대원만 대열에서 빠진다 (추적은 포기하지 않으므로 기다리지 않음) — 평온해지면 다시 합류.
    //  loop = 마지막 지점에서 첫 지점으로 이어 돈다, 아니면 끝에서 되돌아온다. 대원이 다 죽으면 해산 (다시 생기지 않음).
    //  좀비 대원은 미리 깐 좀비(Placed)라 디렉터 상한·거리 회수에서 빠지고, 스폰 구역 밖이어도 된다 (둥지와 같은 예외).
    public class Patrol : MonoBehaviour
    {
        public static readonly List<Patrol> All = new List<Patrol>();

        public PatrolKind kind = PatrolKind.Zombies;
        [Tooltip("대원 수")]
        public int count = 8;
        [Tooltip("경로 지점 (월드 좌표, 순서대로)")]
        public Vector3[] route = new Vector3[0];
        [Tooltip("켜면 마지막 지점에서 첫 지점으로 이어 돈다 (지점 3개 이상), 끄면 끝에서 되돌아온다")]
        public bool loop = true;
        [Tooltip("대열 중심점이 걷는 속도 (m/s)")]
        public float speed = 0.9f;
        [Tooltip("대열 크기: 좀비 = 무리 반경, 사람 = 줄 간격 (m)")]
        public float spread = 3f;
        [Tooltip("출발 위치 (경로 길이 비율)")]
        [Range(0f, 1f)] public float startAt;
        [Tooltip("인간형 정찰대 무기 (돌아가며). 비면 SMG")]
        public WeaponData[] weapons = new WeaponData[0];

        const float StragglerDistance = 7f;
        const float TickInterval = 0.2f;

        readonly List<Component> _members = new List<Component>();
        readonly List<Vector3> _offsets = new List<Vector3>();
        readonly List<int> _seeds = new List<int>(); // 대원별 흔들림 시드
        readonly List<Vector3> _path = new List<Vector3>();
        readonly List<float> _dist = new List<float>();
        float _length, _s, _dir = 1f, _heading, _startAt, _nextTick;
        bool _spawned;
        int _spawnedCount, _zombieGroup;

        public bool Spawned => _spawned;
        public int AliveCount => _members.Count;
        public int SpawnedCount => _spawnedCount;
        public float Length => _length;
        public float Progress => _length > 0f ? _s / _length : 0f;
        public Vector3 Anchor { get; private set; }
        // 멈춘 이유 ("" = 걷는 중): 교전(사람) / 추적(좀비가 전부 추적 중) / 기다림(처진 대원) / 해산
        public string Hold { get; private set; } = "";
        public bool PingPong => !loop || route == null || route.Length <= 2;
        public IReadOnlyList<Component> Members => _members;

        void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        void Start() => _startAt = Time.time + 1.5f;

        void Update()
        {
            if (!Net.IsAuthority || Time.time < _startAt || Time.time < _nextTick) return;
            if (Unity.Netcode.NetworkManager.Singleton != null && !Unity.Netcode.NetworkManager.Singleton.IsListening) return;
            float dt = _nextTick > 0f ? Mathf.Min(Time.time - _nextTick + TickInterval, 1f) : TickInterval;
            _nextTick = Time.time + TickInterval;
            if (!_spawned) Spawn();
            else Tick(dt);
        }

        // ---------------- 경로 ----------------

        // 경로 지점을 NavMesh 길로 이은 선 (지점 사이가 막혔으면 직선). 길이를 돌려준다. 에디터 기즈모도 같은 선을 그린다
        public static float BuildPath(Vector3[] route, bool closed, List<Vector3> path, List<float> dist)
        {
            path.Clear();
            dist.Clear();
            if (route == null) return 0f;
            var pts = new List<Vector3>();
            foreach (Vector3 p in route)
                pts.Add(NavMesh.SamplePosition(p, out NavMeshHit hit, 4f, NavMesh.AllAreas) ? hit.position : p);
            if (closed && pts.Count > 2) pts.Add(pts[0]);
            float length = 0f;
            void Add(Vector3 p)
            {
                if (path.Count > 0)
                {
                    float d = Vector3.Distance(path[path.Count - 1], p);
                    if (d < 0.05f) return;
                    length += d;
                }
                path.Add(p);
                dist.Add(length);
            }
            var np = new NavMeshPath();
            for (int i = 0; i + 1 < pts.Count; i++)
            {
                if (NavMesh.CalculatePath(pts[i], pts[i + 1], NavMesh.AllAreas, np) && np.status == NavMeshPathStatus.PathComplete)
                    foreach (Vector3 c in np.corners) Add(c);
                else
                {
                    Add(pts[i]);
                    Add(pts[i + 1]);
                }
            }
            if (pts.Count == 1) Add(pts[0]);
            return length;
        }

        Vector3 PointAt(float s, out Vector3 tangent)
        {
            tangent = Vector3.zero;
            if (_path.Count == 0) return transform.position;
            if (_path.Count == 1) return _path[0];
            int i = 1;
            while (i < _path.Count - 1 && _dist[i] < s) i++;
            float seg = _dist[i] - _dist[i - 1];
            float u = seg > 0f ? Mathf.Clamp01((s - _dist[i - 1]) / seg) : 0f;
            tangent = _path[i] - _path[i - 1];
            tangent.y = 0f;
            return Vector3.Lerp(_path[i - 1], _path[i], u);
        }

        // ---------------- 스폰 ----------------

        void Spawn()
        {
            _spawned = true;
            _length = BuildPath(route, !PingPong, _path, _dist);
            _s = startAt * _length;
            Anchor = PointAt(_s, out Vector3 t);
            _heading = t.sqrMagnitude > 1e-4f ? Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg : transform.eulerAngles.y;
            int group = Random.Range(1000, 1000000); // 정찰대마다 다른 무리 번호 (중립이 도발당하면 이 무리만 적대로)
            for (int i = 0; i < count; i++)
            {
                Vector3 off = Formation(i);
                Vector3 p = Slot(off, i);
                Component m = kind == PatrolKind.Zombies ? SpawnZombie(p) : SpawnHuman(p, i, group);
                if (m == null) continue;
                _members.Add(m);
                _offsets.Add(off);
                _seeds.Add(i);
            }
            _spawnedCount = _members.Count;
            Debug.Log($"[L4D] 정찰대 {name}: {kind} {_members.Count}/{count}, 경로 {_length:F0}m ({(PingPong ? "왕복" : "순환")})");
        }

        // 대열 자리 (대열 기준: +z = 가는 쪽). 좀비 = 앞뒤로 긴 타원 안 무작위, 사람 = 앞사람 뒤로 좌우 번갈아 한 줄
        Vector3 Formation(int i)
        {
            if (kind == PatrolKind.Zombies)
            {
                Vector2 r = Random.insideUnitCircle;
                return new Vector3(r.x * spread, 0f, r.y * spread * 1.6f);
            }
            return i == 0 ? Vector3.zero : new Vector3((i % 2 == 1 ? -1f : 1f) * spread * 0.4f, 0f, -i * spread);
        }

        // 대열 자리의 월드 위치 (좀비는 느릿하게 흔들려 줄맞춰 걷지 않게). NavMesh 밖이면 중심점
        Vector3 Slot(Vector3 off, int seed)
        {
            Vector3 p = Anchor + Quaternion.Euler(0f, _heading, 0f) * off;
            if (kind == PatrolKind.Zombies)
                p += new Vector3(Mathf.PerlinNoise(seed * 7.31f, Time.time * 0.12f) - 0.5f, 0f, Mathf.PerlinNoise(seed * 3.17f + 50f, Time.time * 0.12f) - 0.5f) * 2.4f;
            return NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, NavMesh.AllAreas) ? hit.position : Anchor;
        }

        CommonInfected SpawnZombie(Vector3 p)
        {
            AIDirector d = AIDirector.I;
            if (d != null && _zombieGroup == 0) _zombieGroup = d.NewGroupId(); // 한 대원이 알아채면 정찰대 전체가 깬다
            CommonInfected z = d != null ? d.SpawnCalm(p, true, patrol: true, group: _zombieGroup) : null;
            if (z == null) return null;
            z.Patrolling = true;
            z.PatrolSpeed = speed;
            z.Home = z.transform.position;
            return z;
        }

        HumanNPC SpawnHuman(Vector3 p, int i, int group)
        {
            WeaponData w = weapons != null && weapons.Length > 0 ? weapons[i % weapons.Length] : null;
            HumanNPC h = HumanCamp.SpawnOne(kind == PatrolKind.Hostile ? HumanFaction.Hostile : HumanFaction.Neutral, w, p, Quaternion.Euler(0f, _heading, 0f), group);
            if (h == null) return null;
            h.Patrolling = true;
            h.PatrolSpeed = speed;
            h.PatrolPoint = p;
            return h;
        }

        // ---------------- 진행 ----------------

        // 좀비는 풀에서 다시 쓰일 수 있어 정찰대 대원 표시(Patrolling)까지 본다 (다시 쓰이면 꺼진다)
        static bool IsAlive(Component m) =>
            m != null && (m is CommonInfected z ? !z.IsDead && z.Patrolling : m is HumanNPC h && h.IsAlive);

        // 대열을 따라가는 중인가 (좀비 = 평온, 사람 = 평소)
        static bool Following(Component m) =>
            m is CommonInfected z ? z.IsCalm : m is HumanNPC h && h.CurrentMode == HumanNPC.Mode.Idle;

        void Tick(float dt)
        {
            for (int i = _members.Count - 1; i >= 0; i--)
                if (!IsAlive(_members[i]))
                {
                    _members.RemoveAt(i);
                    _offsets.RemoveAt(i);
                    _seeds.RemoveAt(i);
                }
            if (_members.Count == 0)
            {
                Hold = "해산";
                return;
            }

            Hold = "";
            int following = 0;
            for (int i = 0; i < _members.Count && Hold != "교전"; i++)
            {
                Component m = _members[i];
                if (m is HumanNPC h && h.CurrentMode != HumanNPC.Mode.Idle) Hold = "교전";
                else if (Following(m))
                {
                    following++;
                    Vector3 d = m.transform.position - Slot(_offsets[i], _seeds[i]);
                    d.y = 0f;
                    if (d.sqrMagnitude > StragglerDistance * StragglerDistance) Hold = "기다림";
                }
            }
            // 좀비가 전부 추적 중이면 대열 자리에서 멈춘다 (중심점만 혼자 걸어가지 않게 — 평온해지면 여기로 돌아와 이어 간다)
            if (Hold.Length == 0 && following == 0) Hold = "추적";
            if (Hold.Length == 0 && _length > 0.1f) Advance(dt);

            for (int i = 0; i < _members.Count; i++)
            {
                Vector3 slot = Slot(_offsets[i], _seeds[i]);
                if (_members[i] is CommonInfected z) z.Home = slot;
                else if (_members[i] is HumanNPC h) h.PatrolPoint = slot;
            }
        }

        void Advance(float dt)
        {
            float step = speed * dt;
            if (!PingPong) _s = Mathf.Repeat(_s + step, _length);
            else
            {
                _s += step * _dir;
                if (_s >= _length) { _s = _length; _dir = -1f; }
                else if (_s <= 0f) { _s = 0f; _dir = 1f; }
            }
            Anchor = PointAt(_s, out Vector3 t);
            if (PingPong) t *= _dir;
            // 방향은 천천히 돌린다 (되돌아올 때 대열이 휙 뒤집히지 않고 돌아선다)
            if (t.sqrMagnitude > 1e-4f) _heading = Mathf.MoveTowardsAngle(_heading, Mathf.Atan2(t.x, t.z) * Mathf.Rad2Deg, 90f * dt);
        }

        // ---------------- 에디터 표시 ----------------

        // 기즈모 색: 좀비 = 연두(거점 둥지와 같은 "고정 좀비 무리"), 약탈자 = 분홍빨강, 중립 = 파랑 (인간형 캠프와 같은 색)
        public Color GizmoColor =>
            kind == PatrolKind.Zombies ? new Color(0.75f, 1f, 0.45f) :
            kind == PatrolKind.Hostile ? new Color(1f, 0.35f, 0.55f) : new Color(0.4f, 0.7f, 1f);

        public string Label =>
            $"{name}\n정찰대 · {(kind == PatrolKind.Zombies ? $"좀비 {count}" : kind == PatrolKind.Hostile ? $"약탈자 {count}명" : $"중립 {count}명")} · {(PingPong ? "왕복" : "순환")}";

        // 에디터에서 그릴 길 (NavMesh 길, 경로가 바뀌면 다시 계산)
        readonly List<Vector3> _preview = new List<Vector3>();
        readonly List<float> _previewDist = new List<float>();
        int _previewKey;

        public List<Vector3> PreviewPath()
        {
            if (Application.isPlaying && _spawned) return _path;
            int key = PingPong ? 17 : 31;
            if (route != null) foreach (Vector3 p in route) key = key * 486187739 + p.GetHashCode();
            if (key != _previewKey || _preview.Count == 0)
            {
                _previewKey = key;
                BuildPath(route, !PingPong, _preview, _previewDist);
            }
            return _preview;
        }

        void OnDrawGizmos()
        {
            if (route == null || route.Length == 0) return;
            Color c = GizmoColor;
            List<Vector3> path = PreviewPath();
            Gizmos.color = c;
            for (int i = 0; i + 1 < path.Count; i++) Gizmos.DrawLine(path[i] + Vector3.up * 0.3f, path[i + 1] + Vector3.up * 0.3f);
            foreach ((Vector3 at, Vector3 dir) in Arrows(path, PingPong))
            {
                Vector3 r = Vector3.Cross(Vector3.up, dir) * 1.1f;
                Gizmos.DrawLine(at, at - dir * 2f + r);
                Gizmos.DrawLine(at, at - dir * 2f - r);
            }
            for (int i = 0; i < route.Length; i++) Gizmos.DrawWireSphere(route[i] + Vector3.up * 0.3f, i == 0 ? 1.2f : 0.6f);
            if (Application.isPlaying && _spawned && _members.Count > 0)
            {
                Gizmos.DrawSphere(Anchor + Vector3.up * 0.5f, 0.7f);
                foreach (Component m in _members)
                    if (m != null) Gizmos.DrawLine(Anchor + Vector3.up * 0.5f, m.transform.position + Vector3.up * 0.5f);
            }
#if UNITY_EDITOR
            var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { normal = { textColor = c } };
            UnityEditor.Handles.Label(route[0] + Vector3.up * 2.5f, Label, style);
#endif
        }

        // 길을 따라 25m 마다 방향 화살표 (화살촉 끝, 가는 방향). 왕복이면 양쪽으로
        public static IEnumerable<(Vector3 at, Vector3 dir)> Arrows(List<Vector3> path, bool both)
        {
            float next = 12f, run = 0f;
            for (int i = 0; i + 1 < path.Count; i++)
            {
                Vector3 a = path[i], b = path[i + 1];
                Vector3 d = b - a;
                d.y = 0f;
                float len = d.magnitude;
                if (len < 0.01f) continue;
                d /= len;
                for (; next < run + len; next += 25f)
                {
                    Vector3 p = Vector3.Lerp(a, b, (next - run) / len) + Vector3.up * 0.3f;
                    yield return (p, d);
                    if (both) yield return (p - d * 3f, -d);
                }
                run += len;
            }
        }
    }
}
