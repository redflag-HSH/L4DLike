using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace L4D
{
    // 연막탄의 연막 (HD2Like 의 CS2 식 복셀 연막을 옮김 — 원본: HD2Like Assets/00.Scripts/Smoke/SmokeVolume.cs).
    //   터진 자리에서 복셀 격자를 바깥으로 채운다 (이웃 칸 사이를 SphereCast 로 막혔는지 검사) → 벽에서 멈추고 문·창으로 흘러나간다.
    //   칸 거리는 터진 자리에서 직접 보이면 직선 거리, 가려진 칸은 돌아간 경로 거리 → 트인 곳에선 둥글고 모퉁이 뒤로는 덜 퍼진다.
    //   탐색은 프레임당 시간 예산(discoveryBudgetMs)으로 나눠 해서 한 프레임에 몰리지 않는다.
    //   같은 칸 정보로 ① 파티클을 뿌리고 ② 시야 판정(BlocksSight — 좀비·인간형 적·봇·특수 감염자)을 한다.
    //   총알(FX.Tracer)·폭발이 지나간 칸은 잠깐 비었다가(Disturb) healSeconds 뒤 다시 찬다.
    // 네트워크: 칸 계산은 각 피어 로컬 (같은 정적 지오메트리에서 같은 자리부터 채우므로 거의 같은 모양). 터진 자리·시각은 ThrowableProjectile 이 복제한다.
    //   시야 판정에 쓰는 건 서버의 칸 (AI 는 서버에서만 돈다)
    public class SmokeVolume : MonoBehaviour
    {
        public const float LifeSeconds = 20f;
        public const float DissipateSeconds = 3f;
        public const float GrowthSeconds = 1.6f;

        public float radius = 5f;
        public float cellSize = 0.5f;
        public float wallCheckRadius = 0.12f;
        [Tooltip("탐색(DiscoverCells)이 한 프레임에 쓸 시간 (ms)")]
        public float discoveryBudgetMs = 1.5f;
        [Tooltip("터진 자리 아래 바닥보다 내려가지 않는다 (계단 아래로 흘러내리지 않음)")]
        public bool clampToFloor = true;
        public float floorSearchDistance = 3f;
        [Range(0f, 1f)] public float particlesPerCell = 0.35f;
        public Color smokeColor = new Color(0.78f, 0.78f, 0.8f, 1f);

        // 시야를 막는 연막 길이 (m): 선분이 이만큼 이상 연막 칸을 지나면 안 보인다
        public const float SightBlockLength = 1.2f;

        public static readonly List<SmokeVolume> Active = new List<SmokeVolume>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active.Clear();

        readonly HashSet<Vector3Int> _filled = new HashSet<Vector3Int>();
        readonly HashSet<Vector3Int> _cleared = new HashSet<Vector3Int>();
        readonly Dictionary<Vector3Int, float> _heal = new Dictionary<Vector3Int, float>();
        readonly List<Vector3Int> _healNow = new List<Vector3Int>();
        readonly List<Vector3Int> _healKeys = new List<Vector3Int>();

        List<Vector3Int> _reveal;
        int _revealIndex;
        Vector3 _origin;
        float _floorY;
        int _target;
        float _cellsPerSecond, _budget;
        bool _discovered;
        int _checks, _blocked;
        double _discoverMs, _worstFrameMs;

        ParticleSystem _ps;
        ParticleSystem.Particle[] _scratch;
        Color _tint;

        enum State { Inactive, Growing, Idle, Dissipating, Done }
        State _state = State.Inactive;
        float _timer, _life = LifeSeconds;

        public Vector3 Origin => _origin;
        public int FilledCount => _filled.Count;
        public int TargetCount => _target;
        public bool IsDone => _state == State.Done;
        public string StateName => _state.ToString();
        public string Stats => $"{_state} cells={_filled.Count}/{_target} cleared={_cleared.Count} checks={_checks} blocked={_blocked} discover={_discoverMs:F1}ms worst={_worstFrameMs:F2}ms particles={(_ps != null ? _ps.particleCount : 0)}";

        static readonly Vector3Int[] Neighbors =
        {
            new Vector3Int(1, 0, 0), new Vector3Int(-1, 0, 0),
            new Vector3Int(0, 1, 0), new Vector3Int(0, -1, 0),
            new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1),
        };

        // 화면 덮개 색 (SmokeView) = 마지막 연막의 색
        public static Color ViewTint = new Color(0.6f, 0.6f, 0.62f, 1f);

        void OnEnable()
        {
            Active.Add(this);
            SmokeView.Ensure();
        }

        void OnDisable() => Active.Remove(this);

        // 터진 자리에서 채우기 시작. elapsed = 이미 지난 시간 (중간 참가 — 바로 다 채우고 남은 시간만 머문다)
        public void Begin(Vector3 worldOrigin, float elapsed = 0f)
        {
            SetupParticles();
            _origin = worldOrigin;
            if (Obstructed(_origin)) _origin += Vector3.up * (cellSize * 0.5f + wallCheckRadius);
            _floorY = float.NegativeInfinity;
            if (clampToFloor && Physics.Raycast(_origin + Vector3.up * 0.05f, Vector3.down, out RaycastHit floor, floorSearchDistance, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                _floorY = floor.point.y + wallCheckRadius;

            float sphere = 4f / 3f * Mathf.PI * radius * radius * radius;
            _target = Mathf.Max(1, Mathf.RoundToInt(sphere / (cellSize * cellSize * cellSize)));
            bool late = elapsed > GrowthSeconds;
            _cellsPerSecond = late ? _target * 20f : _target / GrowthSeconds;
            _life = late ? Mathf.Max(0.5f, LifeSeconds - (elapsed - GrowthSeconds)) : LifeSeconds;
            _budget = 0f;
            _filled.Clear();
            _cleared.Clear();
            _heal.Clear();
            _reveal = new List<Vector3Int>(_target);
            _revealIndex = 0;
            _discovered = false;

            // 장면 밝기만큼 어둡게 (언릿 파티클이라 밤에 하얗게 빛나지 않게)
            Color amb = RenderSettings.ambientMode == UnityEngine.Rendering.AmbientMode.Trilight ? RenderSettings.ambientSkyColor : RenderSettings.ambientLight;
            float lum = Mathf.Clamp01((amb.r * 0.3f + amb.g * 0.59f + amb.b * 0.11f) * 2.2f);
            _tint = smokeColor * Mathf.Lerp(0.32f, 1f, lum);
            _tint.a = 1f;
            ViewTint = _tint * 0.8f;
            var main = _ps.main;
            main.maxParticles = Mathf.CeilToInt(_target * particlesPerCell * 1.4f) + 64;

            _state = State.Growing;
            _timer = 0f;
            StartCoroutine(Discover());
        }

        Vector3 CellToWorld(Vector3Int c) => _origin + new Vector3(c.x, c.y, c.z) * cellSize;

        Vector3Int WorldToCell(Vector3 w)
        {
            Vector3 l = (w - _origin) / cellSize;
            return new Vector3Int(Mathf.RoundToInt(l.x), Mathf.RoundToInt(l.y), Mathf.RoundToInt(l.z));
        }

        // 이웃 칸 사이가 막혔나 (얇은 바닥판도 놓치지 않게 굵은 SphereCast)
        bool PathBlocked(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            float m = d.magnitude;
            return m > 0.0001f && Physics.SphereCast(a, wallCheckRadius, d / m, out _, m, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
        }

        bool Obstructed(Vector3 p) => Physics.CheckSphere(p, wallCheckRadius, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);

        // 거리순(다익스트라)으로 바깥으로 채울 칸을 찾는다. 찾는 대로 _reveal 에 넣어 가까운 칸부터 바로 보이기 시작
        IEnumerator Discover()
        {
            var visited = new HashSet<Vector3Int> { Vector3Int.zero };
            var dist = new Dictionary<Vector3Int, float> { [Vector3Int.zero] = 0f };
            var frontier = new MinHeap();
            frontier.Push(Vector3Int.zero, 0f);
            var total = Stopwatch.StartNew();
            var frame = Stopwatch.StartNew();

            while (frontier.Count > 0 && _reveal.Count < _target)
            {
                Vector3Int cell = frontier.Pop();
                _reveal.Add(cell);
                Vector3 cw = CellToWorld(cell);
                float cd = dist[cell];
                foreach (Vector3Int o in Neighbors)
                {
                    Vector3Int n = cell + o;
                    if (visited.Contains(n)) continue;
                    Vector3 nw = CellToWorld(n);
                    float straight = Vector3.Distance(_origin, nw);
                    if (straight > radius || nw.y < _floorY) continue;
                    _checks++;
                    if (PathBlocked(cw, nw) || Obstructed(nw))
                    {
                        _blocked++;
                        continue;
                    }
                    // 터진 자리에서 직접 보이는 칸은 직선 거리 (6방향 격자의 대각선 손해를 없애 둥글게), 가려진 칸만 돌아간 거리
                    float nd = !Physics.Linecast(_origin, nw, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore) ? straight : cd + cellSize;
                    if (nd > radius) continue;
                    visited.Add(n);
                    dist[n] = nd;
                    frontier.Push(n, nd);
                }
                if (frame.Elapsed.TotalMilliseconds >= discoveryBudgetMs)
                {
                    _worstFrameMs = System.Math.Max(_worstFrameMs, frame.Elapsed.TotalMilliseconds);
                    _discoverMs += frame.Elapsed.TotalMilliseconds;
                    yield return null;
                    frame.Restart();
                }
            }
            _discoverMs += frame.Elapsed.TotalMilliseconds;
            _worstFrameMs = System.Math.Max(_worstFrameMs, frame.Elapsed.TotalMilliseconds);
            _discovered = true;
        }

        sealed class MinHeap
        {
            readonly List<Vector3Int> _cells = new List<Vector3Int>();
            readonly List<float> _p = new List<float>();
            public int Count => _cells.Count;

            public void Push(Vector3Int c, float p)
            {
                _cells.Add(c);
                _p.Add(p);
                int i = _cells.Count - 1;
                while (i > 0)
                {
                    int parent = (i - 1) / 2;
                    if (_p[parent] <= _p[i]) break;
                    Swap(parent, i);
                    i = parent;
                }
            }

            public Vector3Int Pop()
            {
                Vector3Int root = _cells[0];
                int last = _cells.Count - 1;
                _cells[0] = _cells[last];
                _p[0] = _p[last];
                _cells.RemoveAt(last);
                _p.RemoveAt(last);
                int i = 0, n = _cells.Count;
                while (true)
                {
                    int l = i * 2 + 1, r = l + 1, s = i;
                    if (l < n && _p[l] < _p[s]) s = l;
                    if (r < n && _p[r] < _p[s]) s = r;
                    if (s == i) break;
                    Swap(s, i);
                    i = s;
                }
                return root;
            }

            void Swap(int a, int b)
            {
                (_cells[a], _cells[b]) = (_cells[b], _cells[a]);
                (_p[a], _p[b]) = (_p[b], _p[a]);
            }
        }

        void Update()
        {
            switch (_state)
            {
                case State.Growing:
                    _budget += _cellsPerSecond * Time.deltaTime;
                    int n = Mathf.FloorToInt(_budget);
                    _budget -= n;
                    while (n-- > 0 && _revealIndex < _reveal.Count) Fill(_reveal[_revealIndex++]);
                    if (_discovered && _revealIndex >= _reveal.Count)
                    {
                        _state = State.Idle;
                        _timer = 0f;
                    }
                    break;
                case State.Idle:
                    _timer += Time.deltaTime;
                    if (_timer >= _life)
                    {
                        _state = State.Dissipating;
                        _timer = 0f;
                        FadeAllParticles(DissipateSeconds);
                    }
                    break;
                case State.Dissipating:
                    Dissipate();
                    break;
            }
            Heal();
        }

        void Fill(Vector3Int c)
        {
            if (!_filled.Add(c)) return;
            if (Random.value <= particlesPerCell) EmitCell(c);
        }

        // 흩어짐: 남아야 할 칸 수만큼 줄인다 (어느 칸이 먼저 빠지는지는 상관없다)
        void Dissipate()
        {
            _timer += Time.deltaTime;
            float t = Mathf.Clamp01(_timer / DissipateSeconds);
            int remain = Mathf.RoundToInt(Mathf.Lerp(_target, 0, t));
            if (_filled.Count > remain)
            {
                int remove = _filled.Count - remain;
                _healKeys.Clear();
                foreach (Vector3Int c in _filled)
                {
                    _healKeys.Add(c);
                    if (_healKeys.Count >= remove) break;
                }
                foreach (Vector3Int c in _healKeys) _filled.Remove(c);
            }
            if (t >= 1f || _filled.Count == 0) _state = State.Done;
        }

        void Heal()
        {
            if (_heal.Count == 0 || _state == State.Dissipating || _state == State.Done) return;
            _healNow.Clear();
            _healKeys.Clear();
            _healKeys.AddRange(_heal.Keys);
            float dt = Time.deltaTime;
            foreach (Vector3Int c in _healKeys)
            {
                float left = _heal[c] - dt;
                if (left <= 0f) _healNow.Add(c);
                else _heal[c] = left;
            }
            foreach (Vector3Int c in _healNow)
            {
                _heal.Remove(c);
                _cleared.Remove(c);
                if (Random.value <= particlesPerCell) EmitCell(c);
            }
        }

        void EmitCell(Vector3Int c)
        {
            float remaining = _state == State.Growing || _state == State.Idle ? Mathf.Max(0.5f, _life - (_state == State.Idle ? _timer : 0f)) + DissipateSeconds : DissipateSeconds;
            var ep = new ParticleSystem.EmitParams
            {
                position = CellToWorld(c) + Random.insideUnitSphere * (cellSize * 0.35f),
                startSize = cellSize * Random.Range(2.2f, 3.4f),
                startLifetime = remaining + Random.Range(0f, 1f),
                startColor = _tint,
                rotation = Random.Range(0f, 360f),
                velocity = Random.insideUnitSphere * 0.05f,
            };
            _ps.Emit(ep, 1);
        }

        // ---------------- 시야 ----------------

        public bool IsInSmoke(Vector3 p)
        {
            if (_state == State.Inactive || _state == State.Done) return false;
            if ((p - _origin).sqrMagnitude > radius * radius) return false;
            Vector3Int c = WorldToCell(p);
            return _filled.Contains(c) && !_cleared.Contains(c);
        }

        // 선분이 연막 칸을 지나는 길이 (m). 구에 걸치는 부분만 셈
        public float SmokeLength(Vector3 a, Vector3 b)
        {
            if (_state == State.Inactive || _state == State.Done) return 0f;
            if (!SegmentSphere(a, b, _origin, radius, out float t0, out float t1)) return 0f;
            Vector3 d = b - a;
            float len = d.magnitude * (t1 - t0);
            if (len <= 0.001f) return 0f;
            float step = cellSize * 0.5f;
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / step));
            float per = len / steps, sum = 0f;
            for (int i = 0; i < steps; i++)
            {
                Vector3 p = a + d * Mathf.Lerp(t0, t1, (i + 0.5f) / steps);
                if (IsInSmoke(p)) sum += per;
            }
            return sum;
        }

        // 선분과 구가 겹치는 구간 [t0, t1] (0~1)
        static bool SegmentSphere(Vector3 a, Vector3 b, Vector3 c, float r, out float t0, out float t1)
        {
            t0 = 0f;
            t1 = 1f;
            Vector3 d = b - a;
            float dd = Vector3.Dot(d, d);
            Vector3 f = a - c;
            if (dd < 1e-6f) return f.sqrMagnitude <= r * r;
            float bq = Vector3.Dot(f, d);
            float cq = Vector3.Dot(f, f) - r * r;
            float disc = bq * bq - dd * cq;
            if (disc < 0f) return false;
            float s = Mathf.Sqrt(disc);
            t0 = Mathf.Max(0f, (-bq - s) / dd);
            t1 = Mathf.Min(1f, (-bq + s) / dd);
            return t1 > t0;
        }

        // 두 점 사이 시야가 연막에 막혔나 (모든 연막의 길이 합)
        public static bool BlocksSight(Vector3 a, Vector3 b)
        {
            if (Active.Count == 0) return false;
            float sum = 0f;
            for (int i = 0; i < Active.Count; i++)
            {
                sum += Active[i].SmokeLength(a, b);
                if (sum >= SightBlockLength) return true;
            }
            return false;
        }

        public static bool AnyContains(Vector3 p)
        {
            for (int i = 0; i < Active.Count; i++)
                if (Active[i].IsInSmoke(p)) return true;
            return false;
        }

        // 0~1: 카메라 앞 거리만큼 연막에 묻힌 정도 (SmokeView)
        public static float Obscuration(Vector3 from, Vector3 to)
        {
            if (Active.Count == 0) return 0f;
            float len = Vector3.Distance(from, to);
            if (len < 0.01f) return AnyContains(from) ? 1f : 0f;
            float sum = 0f;
            for (int i = 0; i < Active.Count; i++) sum += Active[i].SmokeLength(from, to);
            return Mathf.Clamp01(sum / len);
        }

        // ---------------- 구멍 (총알·폭발) ----------------

        // 캡슐(a→b, 반지름 r) 안의 칸을 healSeconds 동안 비운다
        void Disturb(Vector3 a, Vector3 b, float r, float healSeconds)
        {
            if (_state != State.Growing && _state != State.Idle) return;
            if (!SegmentSphere(a, b, _origin, radius + r, out float t0, out float t1)) return;
            Vector3 d = b - a;
            Vector3 pa = a + d * t0, pb = a + d * t1;
            float len = Vector3.Distance(pa, pb);
            int steps = Mathf.Max(1, Mathf.CeilToInt(len / cellSize));
            int reach = Mathf.CeilToInt(r / cellSize);
            float r2 = r * r;
            bool any = false;
            for (int i = 0; i <= steps; i++)
            {
                Vector3 p = Vector3.Lerp(pa, pb, (float)i / steps);
                Vector3Int center = WorldToCell(p);
                for (int x = -reach; x <= reach; x++)
                for (int y = -reach; y <= reach; y++)
                for (int z = -reach; z <= reach; z++)
                {
                    var c = new Vector3Int(center.x + x, center.y + y, center.z + z);
                    if (!_filled.Contains(c) || (CellToWorld(c) - p).sqrMagnitude > r2) continue;
                    _cleared.Add(c);
                    _heal[c] = healSeconds * Random.Range(0.85f, 1.15f);
                    any = true;
                }
            }
            // 파티클은 칸보다 커서(1~1.7m) 반지름을 조금만 더 — 크게 잡으면 연사 몇 발에 구름 아래가 통째로 사라진다
            if (any) KillParticles(pa, pb, r + cellSize * 0.25f);
        }

        // 구멍 자리의 파티클을 빨리 사라지게 (논리 칸과 보이는 연막이 같이)
        void KillParticles(Vector3 a, Vector3 b, float r)
        {
            int count = _ps.particleCount;
            if (count == 0) return;
            if (_scratch == null || _scratch.Length < count) _scratch = new ParticleSystem.Particle[Mathf.Max(count, 256)];
            int n = _ps.GetParticles(_scratch);
            float r2 = r * r;
            bool changed = false;
            const float fade = 0.2f;
            for (int i = 0; i < n; i++)
            {
                if (_scratch[i].remainingLifetime <= fade) continue;
                if (SqrDistanceToSegment(_scratch[i].position, a, b) > r2) continue;
                _scratch[i].remainingLifetime = fade;
                changed = true;
            }
            if (changed) _ps.SetParticles(_scratch, n);
        }

        void FadeAllParticles(float seconds)
        {
            int count = _ps.particleCount;
            if (count == 0) return;
            if (_scratch == null || _scratch.Length < count) _scratch = new ParticleSystem.Particle[Mathf.Max(count, 256)];
            int n = _ps.GetParticles(_scratch);
            for (int i = 0; i < n; i++)
                _scratch[i].remainingLifetime = Mathf.Min(_scratch[i].remainingLifetime, seconds * Random.Range(0.4f, 1f));
            _ps.SetParticles(_scratch, n);
        }

        static float SqrDistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            float t = ab.sqrMagnitude > 1e-6f ? Mathf.Clamp01(Vector3.Dot(p - a, ab) / ab.sqrMagnitude) : 0f;
            return (a + ab * t - p).sqrMagnitude;
        }

        // 총알이 지나간 길 (각 피어 — FX.Tracer 가 부른다)
        public static void DisturbSegment(Vector3 a, Vector3 b, float r = 0.3f, float healSeconds = 2f)
        {
            for (int i = 0; i < Active.Count; i++) Active[i].Disturb(a, b, r, healSeconds);
        }

        // 폭발 (각 피어)
        public static void DisturbAt(Vector3 p, float r, float healSeconds = 3f)
        {
            for (int i = 0; i < Active.Count; i++) Active[i].Disturb(p, p, r, healSeconds);
        }

        // ---------------- 파티클 ----------------

        void SetupParticles()
        {
            if (_ps != null) return;
            var go = new GameObject("SmokeParticles");
            go.transform.SetParent(transform, false);
            _ps = go.AddComponent<ParticleSystem>();
            _ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startSize = 1f;
            main.startLifetime = LifeSeconds;
            main.maxParticles = 512;
            main.gravityModifier = 0f; // 뜨지 않는다 — 판정 칸은 제자리라 보이는 연막도 제자리에 (약하게 띄워도 20초면 3m 넘게 떠서 아래가 비었다)
            var emission = _ps.emission;
            emission.enabled = false;
            var shape = _ps.shape;
            shape.enabled = false;

            var col = _ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.92f, 0.04f), new GradientAlphaKey(0.85f, 0.85f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = _ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.EaseInOut(0f, 0.55f, 0.1f, 1f));
            var rol = _ps.rotationOverLifetime;
            rol.enabled = true;
            rol.z = new ParticleSystem.MinMaxCurve(-0.12f, 0.12f);

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.alignment = ParticleSystemRenderSpace.View;
            r.sortMode = ParticleSystemSortMode.Distance;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            GameDatabase db = GameDatabase.I;
            r.sharedMaterial = db != null && db.smokeMaterial != null ? db.smokeMaterial : FallbackMaterial();
            _ps.Play();
        }

        static Material _fallback;

        static Material FallbackMaterial()
        {
            if (_fallback != null) return _fallback;
            Shader shader = Shader.Find("L4D/SmokeParticle");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            _fallback = new Material(shader);
            return _fallback;
        }

        void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.7f, 0.7f, 0.9f, 0.4f);
            Gizmos.DrawWireSphere(_state == State.Inactive ? transform.position : _origin, radius);
            float s = cellSize * 0.85f;
            foreach (Vector3Int c in _filled)
            {
                Gizmos.color = _cleared.Contains(c) ? new Color(1f, 0.25f, 0.2f, 0.25f) : new Color(0.9f, 0.9f, 0.9f, 0.25f);
                Gizmos.DrawCube(CellToWorld(c), Vector3.one * s);
            }
        }
    }
}
