using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace L4D
{
    // PVP 배틀로얄 (2026-10-10): 오픈 필드에서 4명(플레이어 + 빈자리 봇) 개인전, 마지막 1명이 우승.
    //   라운드: 팀 스폰(서로 먼 무작위 시작 지점, 권총만) → 휴전(truceDuration) → 자기장 단계(대기 → 축소)를 반복 → 1명 남으면 GameFlow.End → 같은 씬 재시작
    //   자기장: 다음 원 = 지금 원 안의 무작위 자리(걸을 수 있는 땅), 원 밖은 단계별 초당 피해(방어막 무시, DamageType.Zone)
    //   규칙: GameRules.Pvp (생존자끼리 피해 100% · 다운 없이 사망 · 사선/관통/근접이 생존자를 적으로), 휴전 중엔 GameRules.Truce
    // 네트워크: 씬에 하나 (in-scene NetworkObject). 진행은 서버, 자기장(ZoneNet)·점수(ScoreNet)는 NV → 각 피어가 같은 원을 Net.Now 로 계산.
    //   처치 피드는 KillRpc. 표현은 각 피어 로컬: 자기장 벽(이 컴포넌트가 만든 원통), 미니맵·타이머·결과(BattleRoyaleHUD)
    public class BattleRoyale : NetBehaviour
    {
        [Serializable]
        public struct Phase
        {
            [Tooltip("대기 시간 (다음 원이 지도에 보인다)")] public float wait;
            [Tooltip("축소 시간")] public float shrink;
            [Tooltip("이 단계가 끝났을 때 반지름 (m)")] public float radius;
            [Tooltip("이 단계 동안 원 밖 초당 피해")] public float dps;
        }

        public static BattleRoyale I { get; private set; }

        [Header("Round")]
        public float truceDuration = 10f;
        public float pvpDamageScale = 1f;
        public float headshotScale = 2f;
        [Tooltip("시작 지점 후보 (빌더가 맵 곳곳에 배치). 라운드마다 서로 먼 곳을 무작위로 고른다")]
        public Transform[] spawnPoints = new Transform[0];

        [Header("Zone")]
        public Vector2 startCenter = Vector2.zero;
        [Tooltip("처음 원 (맵 전체를 덮는다)")]
        public float startRadius = 205f;
        [Tooltip("다음 원 중심은 이 사각형(xz ±) 안 — 원 대부분이 플레이 영역 안에 들게")]
        public float playHalf = 140f;
        public Phase[] phases =
        {
            new Phase { wait = 45f, shrink = 40f, radius = 120f, dps = 1f },
            new Phase { wait = 35f, shrink = 35f, radius = 75f, dps = 2f },
            new Phase { wait = 30f, shrink = 30f, radius = 45f, dps = 4f },
            new Phase { wait = 25f, shrink = 25f, radius = 25f, dps = 7f },
            new Phase { wait = 20f, shrink = 20f, radius = 10f, dps = 12f },
            new Phase { wait = 15f, shrink = 15f, radius = 4f, dps = 20f },
        };
        [Tooltip("원 밖 피해 간격 (초)")]
        public float damageTick = 1f;

        [Header("Visual")]
        [Tooltip("자기장 벽 (반투명, 정점 알파로 위쪽이 흐려짐)")]
        public Material wallMaterial;
        public float wallBottom = -30f, wallTop = 90f;

        [Header("Minimap")]
        [Tooltip("위에서 본 지형 (빌더가 굽는다)")]
        public Texture2D minimap;
        public Vector2 mapMin = new Vector2(-140f, -140f);
        public float mapSize = 280f;

        readonly NetworkVariable<ZoneNet> _zone = new NetworkVariable<ZoneNet>(default, Everyone, ServerWrite);
        readonly NetworkVariable<ScoreNet> _score = new NetworkVariable<ScoreNet>(ScoreNet.Empty, Everyone, ServerWrite);

        bool _started, _ended;
        float _nextTick;
        int[] _spawnOrder;
        Transform _wall;
        static Mesh _wallMesh;

        // ---------------- Queries (모든 피어) ----------------

        public ZoneNet Zone => _zone.Value;
        public int PhaseIndex => _zone.Value.phase;
        public int PhaseCount => phases.Length;
        public bool Started => _score.Value.truceEnd > 0f;
        public bool InTruce => !Started || Net.Now < _score.Value.truceEnd;
        public float TruceLeft => Started ? Mathf.Max(0f, _score.Value.truceEnd - Net.Now) : truceDuration;
        public int Winner => _score.Value.winner;
        public bool Waiting => Started && Net.Now < _zone.Value.shrinkStart;
        public bool Shrinking => Net.Now >= _zone.Value.shrinkStart && Net.Now < _zone.Value.shrinkEnd;
        public float ShrinkStartsIn => Mathf.Max(0f, _zone.Value.shrinkStart - Net.Now);
        public float ShrinkEndsIn => Mathf.Max(0f, _zone.Value.shrinkEnd - Net.Now);
        public bool FinalCircle => _zone.Value.phase >= phases.Length && Net.Now >= _zone.Value.shrinkEnd;

        // 로비에서 시작한 경기 (끝나면 로비로 — 클라이언트도 알 수 있게 복제)
        public bool FromLobby => _score.Value.lobby != 0;

        public int Kills(int slot)
        {
            return SlotBytes.Get(_score.Value.kills, slot);
        }

        // 로비에 보일 순위표 (등수 순, 등수 없음 = 뒤)
        string Board()
        {
            var list = new List<Survivor>(Survivor.All);
            list.Sort((a, b) =>
            {
                int pa = Place(a.Slot), pb = Place(b.Slot);
                if (pa == 0) pa = 99;
                if (pb == 0) pb = 99;
                return pa != pb ? pa.CompareTo(pb) : Kills(b.Slot).CompareTo(Kills(a.Slot));
            });
            var sb = new System.Text.StringBuilder();
            foreach (Survivor s in list)
            {
                int p = Place(s.Slot);
                sb.Append($"{(p > 0 ? p + "위" : "-")}. {NameOf(s)} — 처치 {Kills(s.Slot)}\n");
            }
            return sb.ToString().TrimEnd();
        }

        public int Place(int slot)
        {
            return SlotBytes.Get(_score.Value.places, slot);
        }

        public static int AliveCount
        {
            get
            {
                int n = 0;
                foreach (Survivor s in Survivor.All)
                    if (s.IsAlive) n++;
                return n;
            }
        }

        // 지금 원 (축소 중이면 보간)
        public void CurrentCircle(out Vector2 center, out float radius) => Circle(_zone.Value, Net.Now, out center, out radius);

        // 다음 원 (대기·축소 중의 목표). 휴전 중이면 처음 원 그대로
        public void NextCircle(out Vector2 center, out float radius)
        {
            center = _zone.Value.to;
            radius = _zone.Value.toRadius;
        }

        public bool Inside(Vector3 p, float margin = 0f)
        {
            CurrentCircle(out Vector2 c, out float r);
            return (new Vector2(p.x, p.z) - c).sqrMagnitude <= (r - margin) * (r - margin) || r <= margin;
        }

        public bool InsideNext(Vector3 p, float margin = 0f)
        {
            NextCircle(out Vector2 c, out float r);
            float rr = Mathf.Max(0f, r - margin);
            return (new Vector2(p.x, p.z) - c).sqrMagnitude <= rr * rr;
        }

        public static void Circle(in ZoneNet z, float t, out Vector2 center, out float radius)
        {
            float k = z.shrinkEnd > z.shrinkStart ? Mathf.Clamp01((t - z.shrinkStart) / (z.shrinkEnd - z.shrinkStart)) : t >= z.shrinkEnd ? 1f : 0f;
            center = Vector2.Lerp(z.from, z.to, k);
            radius = Mathf.Lerp(z.fromRadius, z.toRadius, k);
        }

        // ---------------- Lifecycle ----------------

        void Awake()
        {
            I = this;
            GameRules.Pvp = true;
            GameRules.Truce = true;
            GameRules.PvpDamageScale = pvpDamageScale;
            GameRules.PvpHeadshotScale = headshotScale;
            // 캠페인과 별개: 이전 챕터에서 넘어온 팀 상태를 쓰지 않는다 (생존자 스폰 전, 서버)
            if (Net.IsAuthority) Campaign.Reset();
            var z = new ZoneNet { from = startCenter, to = startCenter, fromRadius = startRadius, toRadius = startRadius };
            if (Net.IsAuthority) _zone.Value = z;
        }

        void Start()
        {
            if (Auth) SurvivorHealth.ServerKilled += OnServerKilled;
            BuildWall();
        }

        public override void OnDestroy()
        {
            SurvivorHealth.ServerKilled -= OnServerKilled;
            if (I == this)
            {
                I = null;
                GameRules.Reset();
            }
            if (_wall != null) Destroy(_wall.gameObject);
            base.OnDestroy();
        }

        void Update()
        {
            GameRules.Truce = InTruce;
            UpdateWall();
            if (!Auth) return;
            if (!_started)
            {
                if (GameFlow.I != null && GameFlow.I.TeamSpawned) StartRound();
                return;
            }
            ServerZone();
            ServerZoneDamage();
            ServerCheckEnd();
        }

        // ---------------- Server: round ----------------

        // GameFlow.SpawnTeam 이 슬롯마다 부른다 (서버, 스폰 전): 시작 지점 후보 중 서로 먼 곳
        public void SpawnPose(int slot, ref Vector3 position, ref Quaternion rotation)
        {
            if (spawnPoints == null || spawnPoints.Length == 0) return;
            _spawnOrder ??= PickSpawns(Net.MaxSlots);
            Transform t = spawnPoints[_spawnOrder[slot % _spawnOrder.Length]];
            if (t == null) return;
            position = t.position;
            rotation = t.rotation;
        }

        // 가장 먼 점 고르기 (무작위 시작 + 매번 가장 먼 3곳 중 무작위) → 라운드마다 다른 배치, 서로는 멀리
        int[] PickSpawns(int n)
        {
            int count = spawnPoints.Length;
            var chosen = new List<int> { Random.Range(0, count) };
            var scores = new List<(float d, int i)>();
            while (chosen.Count < n && chosen.Count < count)
            {
                scores.Clear();
                for (int i = 0; i < count; i++)
                {
                    if (chosen.Contains(i) || spawnPoints[i] == null) continue;
                    float best = float.MaxValue;
                    foreach (int c in chosen)
                        best = Mathf.Min(best, Vector3.Distance(spawnPoints[i].position, spawnPoints[c].position));
                    scores.Add((best, i));
                }
                if (scores.Count == 0) break;
                scores.Sort((a, b) => b.d.CompareTo(a.d));
                chosen.Add(scores[Random.Range(0, Mathf.Min(3, scores.Count))].i);
            }
            while (chosen.Count < n) chosen.Add(chosen[chosen.Count % Mathf.Max(1, count)]);
            for (int i = chosen.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (chosen[i], chosen[j]) = (chosen[j], chosen[i]);
            }
            return chosen.ToArray();
        }

        void StartRound()
        {
            _started = true;
            ScoreNet s = ScoreNet.Empty;
            s.truceEnd = Net.Now + truceDuration;
            s.lobby = (byte)(PvpMatch.FromLobby ? 1 : 0);
            _score.Value = s;
            _zone.Value = new ZoneNet
            {
                phase = 0, from = startCenter, to = startCenter, fromRadius = startRadius, toRadius = startRadius,
                waitStart = Net.Now, shrinkStart = s.truceEnd, shrinkEnd = s.truceEnd, dps = 0f,
            };
            NetFx.Toast($"배틀로얄 · 최후의 1인이 되어라 · {truceDuration:0}초 휴전 동안 무기를 챙겨라", 6f);
            Debug.Log($"[L4D] 배틀로얄 시작 ({GameFlow.Describe()})");
        }

        // 단계 전환: 지금 단계의 축소가 끝나면 다음 단계 (다음 원 = 지금 원 안의 무작위 자리)
        void ServerZone()
        {
            ZoneNet z = _zone.Value;
            if (Net.Now < z.shrinkEnd || z.phase >= phases.Length) return;
            int next = z.phase + 1;
            Phase ph = phases[next - 1];
            float now = Net.Now;
            var n = new ZoneNet
            {
                phase = (byte)next,
                from = z.to,
                fromRadius = z.toRadius,
                toRadius = Mathf.Min(ph.radius, z.toRadius),
                waitStart = now,
                shrinkStart = now + ph.wait,
                shrinkEnd = now + ph.wait + ph.shrink,
                dps = ph.dps,
            };
            n.to = PickCenter(n.from, n.fromRadius, n.toRadius);
            _zone.Value = n;
            NetFx.Toast(next == 1
                ? $"휴전 끝! 자기장이 생겼다 · {ph.wait:0}초 뒤 축소 시작 (지도의 흰 원)"
                : $"자기장 {next}/{phases.Length}단계 · {ph.wait:0}초 뒤 다시 줄어든다", 4f);
        }

        // 다음 원 중심: 지금 원 안에서 새 원이 들어가는 자리, 플레이 영역 안, 걸을 수 있는 땅
        Vector2 PickCenter(Vector2 from, float fromRadius, float radius)
        {
            float slack = Mathf.Max(0f, fromRadius - radius);
            float lim = Mathf.Max(8f, playHalf - radius * 0.35f - 6f);
            for (int i = 0; i < 40; i++)
            {
                Vector2 c = from + Random.insideUnitCircle * slack;
                c.x = Mathf.Clamp(c.x, -lim, lim);
                c.y = Mathf.Clamp(c.y, -lim, lim);
                if ((c - from).magnitude > slack + 0.01f) continue;
                if (Walkable(c)) return c;
            }
            return from;
        }

        // 열린 땅(지형 — 지붕·바위 위 아님)이고 시작 지점에서 걸어갈 수 있는 곳 (마지막 원이 지붕 위에 잡히면 아무도 못 들어간다)
        bool Walkable(Vector2 c)
        {
            if (!Physics.Raycast(new Vector3(c.x, 300f, c.y), Vector3.down, out RaycastHit hit, 600f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) return false;
            if (!(hit.collider is TerrainCollider)) return false;
            if (!NavMesh.SamplePosition(hit.point, out NavMeshHit nav, 3f, NavMesh.AllAreas) ||
                new Vector2(nav.position.x - c.x, nav.position.z - c.y).sqrMagnitude >= 9f) return false;
            if (spawnPoints == null || spawnPoints.Length == 0 || spawnPoints[0] == null) return true;
            _reach ??= new NavMeshPath();
            return NavMesh.SamplePosition(spawnPoints[0].position, out NavMeshHit from, 2f, NavMesh.AllAreas) &&
                   NavMesh.CalculatePath(from.position, nav.position, NavMesh.AllAreas, _reach) && _reach.status == NavMeshPathStatus.PathComplete;
        }

        NavMeshPath _reach;

        void ServerZoneDamage()
        {
            if (Net.Now < _nextTick) return;
            _nextTick = Net.Now + damageTick;
            ZoneNet z = _zone.Value;
            if (z.dps <= 0f || _ended) return;
            CurrentCircle(out Vector2 c, out float r);
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive || s.SurvivorHealth == null) continue;
                if ((new Vector2(s.Position.x, s.Position.z) - c).sqrMagnitude <= r * r) continue;
                s.SurvivorHealth.TakeDamage(new DamageInfo
                {
                    amount = z.dps * damageTick,
                    type = DamageType.Zone,
                    point = s.ChestPosition,
                    direction = Vector3.down,
                    attackerTeam = Team.Neutral,
                });
            }
        }

        void ServerCheckEnd()
        {
            if (_ended || GameFlow.I == null || GameFlow.I.IsGameOver || Survivor.All.Count == 0) return;
            Survivor last = null;
            int alive = 0;
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive)
                {
                    alive++;
                    last = s;
                }
            if (alive > 1) return;
            _ended = true;
            ScoreNet sc = _score.Value;
            int winner = last != null ? last.Slot : SlotWithPlace(sc, 1);
            if (last != null) SetPlace(ref sc, last.Slot, 1);
            sc.winner = (sbyte)winner;
            _score.Value = sc;
            Survivor w = winner >= 0 ? Survivor.BySlot(winner) : null;
            NetFx.Toast(w != null ? $"{NameOf(w)} 우승! (처치 {Kills(winner)})" : "무승부 — 모두 쓰러졌다", 6f);
            NetFx.Stinger(Sfx.Bank != null ? Sfx.Bank.stingerVictory : null, 0.9f, true);
            Debug.Log($"[L4D] 배틀로얄 종료: 우승 {(w != null ? NameOf(w) : "없음")}");
            PvpMatch.LastResult = (w != null ? $"배틀로얄 · {NameOf(w)} 우승 (처치 {Kills(winner)})" : "배틀로얄 · 무승부") + "\n" + Board();
            GameFlow.I.End(w != null);
        }

        // 처치 기록 + 순위 + 처치 피드 (서버)
        void OnServerKilled(SurvivorHealth health, DamageInfo info)
        {
            var victim = health.GetComponent<Survivor>();
            if (victim == null || _ended) return;
            int alive = AliveCount;
            ScoreNet sc = _score.Value;
            SetPlace(ref sc, victim.Slot, alive + 1);
            Survivor killer = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            int cause = info.type == DamageType.Zone ? 1 : killer != null && killer != victim ? 0 : info.attackerTeam == Team.Infected ? 2 : 3;
            if (cause == 0) AddKill(ref sc, killer.Slot);
            _score.Value = sc;
            int weapon = cause == 0 && killer.Weapons != null && killer.Weapons.Current != null && GameDatabase.I != null
                ? GameDatabase.I.IndexOf(killer.Weapons.Current.data) : -1;
            int killerSlot = cause == 0 ? killer.Slot : -1;
            PvpFeed.Raise(killerSlot, victim.Slot, weapon, info.headshot, cause, alive);
            if (IsSpawned && Net.IsOnline) KillRpc((sbyte)killerSlot, (sbyte)victim.Slot, (sbyte)weapon, info.headshot, (byte)cause, (byte)alive);
        }

        [Rpc(SendTo.NotServer)]
        void KillRpc(sbyte killer, sbyte victim, sbyte weapon, bool headshot, byte cause, byte alive) =>
            PvpFeed.Raise(killer, victim, weapon, headshot, cause, alive);

        static void SetPlace(ref ScoreNet s, int slot, int place) => s.places = SlotBytes.Set(s.places, slot, place);

        static void AddKill(ref ScoreNet s, int slot) => s.kills = SlotBytes.Add(s.kills, slot, 1);

        static int SlotWithPlace(in ScoreNet s, int place)
        {
            for (int slot = 0; slot < Net.MaxSlots; slot++)
                if (SlotBytes.Get(s.places, slot) == place) return slot;
            return -1;
        }

        public static string NameOf(Survivor s) => PvpFeed.NameOf(s);

        // ---------------- Dev (서버) ----------------

        // 지금 단계를 앞당긴다: 대기 중이면 바로 축소 시작, 축소 중이면 바로 끝 (→ 다음 단계)
        public string DevSkip()
        {
            if (!Auth) return "server only";
            if (!_started) return "not started";
            ZoneNet z = _zone.Value;
            float now = Net.Now;
            if (z.phase == 0)
            {
                ScoreNet s = _score.Value;
                s.truceEnd = now;
                _score.Value = s;
                z.shrinkStart = z.shrinkEnd = now;
            }
            else if (now < z.shrinkStart)
            {
                float len = z.shrinkEnd - z.shrinkStart;
                z.shrinkStart = now;
                z.shrinkEnd = now + len;
            }
            else z.shrinkEnd = now;
            _zone.Value = z;
            return Describe();
        }

        public string Describe()
        {
            ZoneNet z = _zone.Value;
            CurrentCircle(out Vector2 c, out float r);
            var sb = new System.Text.StringBuilder();
            sb.Append($"phase={z.phase}/{phases.Length} truce={InTruce}({TruceLeft:F0}s) {(Shrinking ? $"shrinking {ShrinkEndsIn:F0}s" : $"wait {ShrinkStartsIn:F0}s")} ");
            sb.Append($"circle=({c.x:F0},{c.y:F0}) r={r:F1} next=({z.to.x:F0},{z.to.y:F0}) r={z.toRadius:F0} dps={z.dps:F0} alive={AliveCount} winner={Winner}");
            foreach (Survivor s in Survivor.All)
                sb.Append($" | {s.displayName}{(s.IsBot ? "(봇)" : "")} {(s.IsAlive ? "alive" : "dead")} k={Kills(s.Slot)} place={Place(s.Slot)} in={Inside(s.Position)}");
            return sb.ToString();
        }

        // ---------------- Visual: 자기장 벽 (각 피어 로컬) ----------------

        void BuildWall()
        {
            if (wallMaterial == null) return;
            var go = new GameObject("ZoneWall", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            go.GetComponent<MeshFilter>().sharedMesh = WallMesh();
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = wallMaterial;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
            _wall = go.transform;
            UpdateWall();
        }

        void UpdateWall()
        {
            if (_wall == null) return;
            CurrentCircle(out Vector2 c, out float r);
            r = Mathf.Max(0.5f, r);
            _wall.position = new Vector3(c.x, wallBottom, c.y);
            _wall.localScale = new Vector3(r, wallTop - wallBottom, r);
        }

        // 반지름 1·높이 1 열린 원통 (양면 머티리얼). 정점 알파: 아래 1 → 위 0, 세로 줄무늬가 보이게 u 는 둘레를 여러 번 감는다
        static Mesh WallMesh()
        {
            if (_wallMesh != null) return _wallMesh;
            const int seg = 128;
            var v = new Vector3[(seg + 1) * 3];
            var uv = new Vector2[v.Length];
            var col = new Color[v.Length];
            var tri = new List<int>();
            float[] hs = { 0f, 0.25f, 1f };
            float[] alpha = { 1f, 0.75f, 0f };
            for (int row = 0; row < 3; row++)
            for (int i = 0; i <= seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                int k = row * (seg + 1) + i;
                v[k] = new Vector3(Mathf.Cos(a), hs[row], Mathf.Sin(a));
                uv[k] = new Vector2(i / (float)seg * 64f, hs[row] * 8f);
                col[k] = new Color(1f, 1f, 1f, alpha[row]);
            }
            for (int row = 0; row < 2; row++)
            for (int i = 0; i < seg; i++)
            {
                int a = row * (seg + 1) + i, b = a + 1, c = a + seg + 1, d = c + 1;
                tri.Add(a); tri.Add(c); tri.Add(b);
                tri.Add(b); tri.Add(c); tri.Add(d);
            }
            _wallMesh = new Mesh { name = "ZoneWall", vertices = v, uv = uv, colors = col, triangles = tri.ToArray() };
            _wallMesh.RecalculateNormals();
            _wallMesh.bounds = new Bounds(new Vector3(0f, 0.5f, 0f), new Vector3(2f, 1f, 2f));
            return _wallMesh;
        }
    }
}
