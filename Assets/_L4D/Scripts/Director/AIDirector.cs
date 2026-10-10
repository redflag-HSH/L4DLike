using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // L4D 식 AI 디렉터: 생존자 긴장도(intensity)로 템포를 조절해 호드를 몰아쳤다가 쉬게 한다.
    //   BuildUp → (긴장도 최고치) SustainPeak → PeakFade → Relax → BuildUp
    // 배회 좀비 개체 수 유지, 시야 밖 호드 스폰, 패닉 이벤트(크레센도/차량 경보) 처리.
    // 스폰 위치는 전부 레벨의 스폰 구역(SpawnZone, 종류별: 배회·호드·특수·탱크) 안에서만 (SpawnFinder) — 구역이 없는 종류는 나오지 않는다.
    // 네트워크: 서버에서만 돈다. 스폰한 감염자는 네트워크 오브젝트로 Spawn, 알림/스팅어/호드 함성은 NetFx 로 모두에게.
    //   템포와 패닉 여부는 복제해 클라이언트 음악(전투 강도)에 쓰고, 생존자별 긴장도는 Survivor.Intensity 로 복제한다.
    public class AIDirector : NetBehaviour
    {
        public static AIDirector I { get; private set; }

        public enum Tempo { Inactive, BuildUp, SustainPeak, PeakFade, Relax }

        [Header("Activation")]
        [Tooltip("시작하자마자 활성 (캠페인 맵은 세이프룸을 나갈 때 Activate)")]
        public bool autoActivate = true;

        [Header("Population")]
        public int maxCommons = 30;
        public int wandererCount = 12;
        public float wandererMinDistance = 25f;
        public float wandererMaxDistance = 55f;
        public float despawnDistance = 80f;

        [Header("Pre-spawn (미리 깔린 감염자: 은신 접근·루트 판단용)")]
        [Tooltip("맵 시작 때 미리 깔 배회 좀비 수 (미리 깔기를 켠 배회 구역에 넓이 비례로). -1 = 자동 (캠페인 = 24 + 챕터×3, 오픈 미션 = 44, 그 밖 0)")]
        public int prePopulation = -1;
        public Vector2Int prePopulationGroup = new Vector2Int(2, 5);
        [Tooltip("생존자 시작 위치에서 이 거리 안에는 깔지 않는다")]
        public float prePopulationClearance = 30f;
        [Tooltip("캠페인: 선두보다 흐름 경로로 이만큼 뒤에 남겨진 미리 깐 좀비는 보이지 않을 때 정리")]
        public float leftBehindDistance = 70f;

        [Header("Mob (호드)")]
        public Vector2 mobInterval = new Vector2(50f, 80f);
        public Vector2Int mobSize = new Vector2Int(10, 20);
        public float mobSpawnDuration = 4f;
        public float mobMinDistance = 20f;
        public float mobMaxDistance = 40f;
        [Range(0f, 1f)] public float mobAheadBias = 0.6f;

        [Header("Intensity")]
        public float peakThreshold = 0.8f;
        public float sustainPeakTime = 4f;
        public float fadeThreshold = 0.3f;
        public float relaxTime = 30f;
        public float decayDelay = 4f;
        public float decayRate = 0.06f;
        [Tooltip("받은 피해 1 당 긴장도")]
        public float damageIntensity = 0.015f;
        public float incapIntensity = 0.6f;
        public float nearbyKillIntensity = 0.02f;
        public float nearbyKillRadius = 6f;

        [Header("Special Infected")]
        public Vector2 specialInterval = new Vector2(25f, 40f);
        public int maxSpecials = 2;
        public float specialMinDistance = 20f;
        public float specialMaxDistance = 40f;
        public Vector2Int bileMobSize = new Vector2Int(12, 18);

        [Header("Panic Event")]
        public int panicWaves = 3;
        public float panicWaveInterval = 12f;
        public Vector2Int panicWaveSize = new Vector2Int(14, 22);

        readonly NetworkVariable<byte> _tempoNet = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _panicNet = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        public Tempo CurrentTempo => Auth ? _tempo : (Tempo)_tempoNet.Value;
        public float MaxIntensity { get; private set; }
        public float NextMobIn => Mathf.Max(0f, _nextMobTime - Time.time);
        public bool PanicActive => Auth ? _panicWavesLeft > 0 : _panicNet.Value;
        public bool IsActive => CurrentTempo != Tempo.Inactive;
        public int PendingSpawns => _pending.Count;
        public int PrePopulated { get; private set; }
        // 진단: 띄운 감염자가 스폰 구역 안 / 밖 / 거점 둥지(ZombieNest — 정해진 둥지 자리) / 정찰대(Patrol — 경로 위 대열 자리)에서
        public int SpawnedInZone { get; private set; }
        public int SpawnedOutsideZone { get; private set; }
        public int SpawnedFromNest { get; private set; }
        public int SpawnedFromPatrol { get; private set; }
        bool _nestSpawn, _patrolSpawn;
        public int PrePopulationTarget => ResolvePrePopulation();
        bool _prePopulated;
        float _prePopulateAt;

        struct Pending
        {
            public Vector3 position;
            public float time;
            public bool chase;
            public Survivor target;
            public SpawnZone zone;
        }

        readonly Dictionary<Survivor, float> _intensity = new Dictionary<Survivor, float>();
        readonly Dictionary<Survivor, float> _lastRise = new Dictionary<Survivor, float>();
        readonly List<Pending> _pending = new List<Pending>();
        readonly HashSet<SurvivorHealth> _hooked = new HashSet<SurvivorHealth>();
        Tempo _tempo = Tempo.Inactive;
        float _tempoSince, _nextMobTime, _nextPopulationTick, _nextSpecialTime;
        int _panicWavesLeft;
        float _nextPanicWave;
        GameObject _prefab;

        void Awake()
        {
            I = this;
            CommonInfected.AnyDied += OnInfectedDied;
        }

        public override void OnDestroy()
        {
            CommonInfected.AnyDied -= OnInfectedDied;
            if (I == this) I = null;
            base.OnDestroy();
        }

        void Start()
        {
            _prefab = GameDatabase.I != null ? GameDatabase.I.commonInfected : null;
            if (autoActivate && Auth) Activate();
            _prePopulateAt = Time.time + 1f; // 호스트 시작·NavMesh 로드 뒤
        }

        public bool TankAlive
        {
            get
            {
                foreach (SpecialInfected s in SpecialInfected.All)
                    if (s.Type == SpecialType.Tank) return true;
                return false;
            }
        }

        public void Activate()
        {
            if (!Auth || _tempo != Tempo.Inactive) return;
            SetTempo(Tempo.BuildUp);
            ScheduleNextMob();
            _nextSpecialTime = Time.time + Random.Range(specialInterval.x, specialInterval.y);
        }

        void SetTempo(Tempo t)
        {
            _tempo = t;
            _tempoSince = Time.time;
            _tempoNet.Value = (byte)t;
        }

        void ScheduleNextMob() => _nextMobTime = Time.time + Random.Range(mobInterval.x, mobInterval.y);

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_UpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.AIDirector.Update");
        void Update() { using (s_UpdateMarker.Auto()) UpdateBody(); }

        void UpdateBody()
        {
            if (!Auth) return;
            HookSurvivors();
            if (_panicNet.Value != _panicWavesLeft > 0) _panicNet.Value = _panicWavesLeft > 0;
            // 디렉터가 활성화되기 전(캠페인 세이프룸)에도 맵은 미리 채워 둔다 → 앞길이 보이고 조심스럽게 다가갈 수 있다
            if (!_prePopulated && _prefab != null && Time.time >= _prePopulateAt && (Unity.Netcode.NetworkManager.Singleton == null || Unity.Netcode.NetworkManager.Singleton.IsListening))
            {
                _prePopulated = true;
                PrePopulate();
            }
            if (_tempo == Tempo.Inactive || _prefab == null) return;
            if (GameFlow.I != null && GameFlow.I.IsGameOver) return;

            float now = Time.time;
            UpdateIntensity(now, Time.deltaTime);
            UpdateTempo(now);
            UpdateMobTimer(now);
            UpdateSpecials(now);
            UpdatePanic(now);
            ProcessPending(now);

            if (now >= _nextPopulationTick)
            {
                _nextPopulationTick = now + 1.5f;
                ManagePopulation();
            }
        }

        // ---------------- Intensity ----------------

        void HookSurvivors()
        {
            foreach (Survivor s in Survivor.All)
            {
                SurvivorHealth h = s.SurvivorHealth;
                if (h == null || !_hooked.Add(h)) continue;
                Survivor captured = s;
                h.Damaged += info => { if (info.attackerTeam != Team.Survivor) AddIntensity(captured, info.amount * damageIntensity); };
                h.Incapacitated += () => AddIntensity(captured, incapIntensity);
            }
        }

        public void AddIntensity(Survivor s, float amount)
        {
            if (!Auth || s == null) return;
            _intensity.TryGetValue(s, out float v);
            _intensity[s] = Mathf.Clamp01(v + amount);
            _lastRise[s] = Time.time;
            s.Intensity = _intensity[s];
        }

        // 서버는 직접 계산값, 클라이언트는 복제된 값
        public float IntensityOf(Survivor s) => s == null ? 0f : Auth ? (_intensity.TryGetValue(s, out float v) ? v : 0f) : s.Intensity;

        void OnInfectedDied(CommonInfected z)
        {
            if (!Auth) return;
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && (s.Position - z.transform.position).sqrMagnitude < nearbyKillRadius * nearbyKillRadius)
                    AddIntensity(s, nearbyKillIntensity);
        }

        void UpdateIntensity(float now, float dt)
        {
            MaxIntensity = 0f;
            foreach (Survivor s in Survivor.All)
            {
                if (!_intensity.TryGetValue(s, out float v)) continue;
                _lastRise.TryGetValue(s, out float last);
                if (now - last > decayDelay) v = Mathf.Max(0f, v - decayRate * dt);
                _intensity[s] = v;
                s.Intensity = v;
                if (s.IsAlive) MaxIntensity = Mathf.Max(MaxIntensity, v);
            }
        }

        // ---------------- Tempo ----------------

        void UpdateTempo(float now)
        {
            switch (_tempo)
            {
                case Tempo.BuildUp:
                    if (MaxIntensity >= peakThreshold) SetTempo(Tempo.SustainPeak);
                    break;
                case Tempo.SustainPeak:
                    if (now - _tempoSince >= sustainPeakTime) SetTempo(Tempo.PeakFade);
                    break;
                case Tempo.PeakFade:
                    if (MaxIntensity < fadeThreshold && !PanicActive) SetTempo(Tempo.Relax);
                    break;
                case Tempo.Relax:
                    if (now - _tempoSince >= relaxTime)
                    {
                        SetTempo(Tempo.BuildUp);
                        ScheduleNextMob();
                    }
                    break;
            }
        }

        void UpdateMobTimer(float now)
        {
            bool mobsAllowed = (_tempo == Tempo.BuildUp || _tempo == Tempo.SustainPeak) && !TankAlive;
            if (!mobsAllowed || PanicActive)
            {
                // 휴식 중엔 타이머를 멈춘다
                _nextMobTime += Time.deltaTime;
                return;
            }
            if (now < _nextMobTime) return;
            if (SpawnMob(Random.Range(mobSize.x, mobSize.y + 1), "호드가 몰려옵니다!") > 0)
                NetFx.Stinger(Sfx.Bank.stingerHorde);
            ScheduleNextMob();
        }

        // ---------------- Panic ----------------

        public void TriggerPanic(string message = "패닉 이벤트! 호드가 몰려옵니다!", int waves = -1)
        {
            if (!Auth) return;
            if (_tempo == Tempo.Inactive) Activate();
            // 진행 중인 패닉(특히 질주/피날레의 무한 패닉)을 짧게 덮어쓰지 않는다. 첫 웨이브는 2초 안에
            bool wasActive = PanicActive;
            _panicWavesLeft = Mathf.Max(_panicWavesLeft, waves > 0 ? waves : panicWaves);
            if (!wasActive || _nextPanicWave > Time.time + 2f) _nextPanicWave = Time.time + 2f;
            NetFx.Stinger(Sfx.Bank.stingerPanic, 1f, true);
            NetFx.Toast(message, 4f);
        }

        // 질주 이벤트/피날레: StopPanic 전까지 웨이브가 끝없이 온다
        public void StartEndlessPanic(string message, bool stinger = true)
        {
            if (!Auth) return;
            if (_tempo == Tempo.Inactive) Activate();
            _panicWavesLeft = int.MaxValue;
            _nextPanicWave = Time.time + 2f;
            if (stinger) NetFx.Stinger(Sfx.Bank.stingerPanic, 1f, true);
            if (message != null) NetFx.Toast(message, 4f);
        }

        public void StopPanic()
        {
            if (!Auth || _panicWavesLeft <= 0) return;
            _panicWavesLeft = 0;
            _pending.Clear(); // 아직 나오지 않은 웨이브는 취소
            if (_tempo != Tempo.Relax && _tempo != Tempo.Inactive) SetTempo(Tempo.PeakFade);
        }

        void UpdatePanic(float now)
        {
            if (_panicWavesLeft <= 0 || now < _nextPanicWave) return;
            _nextPanicWave = now + panicWaveInterval;
            bool endless = _panicWavesLeft == int.MaxValue;
            // 무한 패닉에서 스폰 대기열이 밀려 있으면 이번 웨이브는 건너뛴다 (상한에 막힌 좀비가 끝없이 쌓이지 않게)
            if (endless && _pending.Count > 24) return;
            if (!endless) _panicWavesLeft--;
            SpawnMob(Random.Range(panicWaveSize.x, panicWaveSize.y + 1), null);
            if (_panicWavesLeft == 0 && _tempo != Tempo.Relax) SetTempo(Tempo.PeakFade);
        }

        // ---------------- Spawning ----------------

        public int SpawnMob(int count, string toast, Survivor target = null)
        {
            if (!Auth) return 0;
            Survivor anchor = target != null ? target : PickAnchorSurvivor();
            if (anchor == null) return 0;

            int clusters = count > 12 ? 2 : 1;
            var points = new List<Vector3>();
            var zones = new List<SpawnZone>();
            for (int c = 0; c < clusters; c++)
                if (SpawnFinder.Find(SpawnZoneKind.Horde, anchor.Position, mobMinDistance, mobMaxDistance, mobAheadBias, true, out Vector3 p, out SpawnZone zone))
                {
                    points.Add(p);
                    zones.Add(zone);
                }
            if (points.Count == 0) return 0;

            float now = Time.time;
            for (int i = 0; i < count; i++)
            {
                Vector3 basePos = points[i % points.Count];
                SpawnZone zone = zones[i % zones.Count];
                Vector2 jitter = Random.insideUnitCircle * 1.5f;
                Vector3 pos = basePos + new Vector3(jitter.x, 0f, jitter.y);
                if (zone != null && !zone.Contains(pos, 0.5f)) pos = basePos; // 구역 밖으로 흩어지지 않게
                _pending.Add(new Pending
                {
                    position = pos,
                    time = now + Random.Range(0f, mobSpawnDuration),
                    chase = true,
                    target = target,
                    zone = zone,
                });
            }
            if (toast != null) NetFx.Toast(toast, 3f);
            // 호드가 오는 방향에서 멀리 함성이 들린다 (방향 단서)
            NetFx.Sound(Sfx.Bank.hordeRoar, points[0] + Vector3.up * 2f);
            return count;
        }

        // 담즙 맞은 생존자에게 호드 (부머)
        public void BileMob(Survivor target)
        {
            if (!Auth) return;
            if (_tempo == Tempo.Inactive) Activate();
            NetFx.Stinger(Sfx.Bank.stingerHorde);
            SpawnMob(Random.Range(bileMobSize.x, bileMobSize.y + 1), null, target);
            foreach (CommonInfected z in CommonInfected.All)
                if ((z.transform.position - target.Position).sqrMagnitude < 40f * 40f) z.BeginChase(target);
        }

        // ---------------- Specials ----------------

        void UpdateSpecials(float now)
        {
            bool allowed = _tempo == Tempo.BuildUp || _tempo == Tempo.SustainPeak;
            if (!allowed || TankAlive)
            {
                _nextSpecialTime += Time.deltaTime;
                return;
            }
            if (now < _nextSpecialTime) return;
            _nextSpecialTime = now + Random.Range(specialInterval.x, specialInterval.y);

            if (SpecialInfected.All.Count >= maxSpecials) return;
            var pick = (SpecialType)Random.Range(0, 3); // Hunter/Boomer/Smoker
            SpawnSpecial(pick);
        }

        static GameObject PrefabOf(SpecialType type)
        {
            GameDatabase db = GameDatabase.I;
            return type switch
            {
                SpecialType.Hunter => db.hunter,
                SpecialType.Boomer => db.boomer,
                SpecialType.Smoker => db.smoker,
                _ => db.tank,
            };
        }

        public SpecialInfected SpawnSpecial(SpecialType type)
        {
            if (!Auth) return null;
            GameObject prefab = PrefabOf(type);
            Survivor anchor = PickAnchorSurvivor();
            if (prefab == null || anchor == null) return null;
            float min = type == SpecialType.Tank ? 25f : specialMinDistance;
            float max = type == SpecialType.Tank ? 45f : specialMaxDistance;
            SpawnZoneKind kind = type == SpecialType.Tank ? SpawnZoneKind.Tank : SpawnZoneKind.Special;
            if (!SpawnFinder.Find(kind, anchor.Position, min, max, 0.7f, true, out Vector3 p, out SpawnZone zone)) return null;
            GameObject go = Instantiate(prefab, p, Quaternion.identity);
            Net.Spawn(go);
            if (zone != null) zone.spawned++;
            if (SpawnZone.AnyContains(p)) SpawnedInZone++;
            else SpawnedOutsideZone++;
            if (type == SpecialType.Tank) NetFx.Toast("탱크가 나타났다!", 4f);
            return go.GetComponent<SpecialInfected>();
        }

        // 오픈 미션 거점(ZombieNest): 정한 자리 근처에 특수 감염자 (서버)
        public SpecialInfected SpawnSpecialAt(SpecialType type, Vector3 position)
        {
            if (!Auth) return null;
            GameObject prefab = PrefabOf(type);
            if (prefab == null || !UnityEngine.AI.NavMesh.SamplePosition(position, out var hit, 4f, UnityEngine.AI.NavMesh.AllAreas)) return null;
            SpawnedFromNest++;
            GameObject go = Instantiate(prefab, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            Net.Spawn(go);
            if (type == SpecialType.Tank) NetFx.Toast("탱크가 나타났다!", 4f);
            return go.GetComponent<SpecialInfected>();
        }

        // 오픈 미션 거점(ZombieNest)·정찰대(Patrol): 정한 자리에 배회 좀비 (서버). placed = 미리 깐 좀비 (회수 안 함, 홈 주변만)
        // nest / patrol = 거점 둥지·정찰대가 정한 자리 (스폰 구역 밖이어도 되는 경우는 이 둘뿐)
        public CommonInfected SpawnCalm(Vector3 position, bool placed = false, bool nest = false, bool patrol = false)
        {
            _nestSpawn = nest;
            _patrolSpawn = patrol;
            CommonInfected z = Auth && _prefab != null ? Spawn(position) : null;
            _nestSpawn = _patrolSpawn = false;
            if (z != null && placed)
            {
                z.Placed = true;
                z.Home = z.transform.position;
            }
            return z;
        }

        // 디렉터가 띄운(미리 깔지 않은) 좀비 수 = 개체 수 상한에 드는 것
        public static int DynamicCount
        {
            get
            {
                int n = 0;
                foreach (CommonInfected z in CommonInfected.All)
                    if (!z.Placed) n++;
                return n;
            }
        }

        int ResolvePrePopulation()
        {
            if (prePopulation >= 0) return prePopulation;
            if (FlowPath.I != null) return 24 + 3 * (ChapterInfo.I != null ? ChapterInfo.I.chapter : 1);
            return OpenMission.I != null ? 44 : 0;
        }

        // ---------------- Pre-spawn ----------------

        // 맵 시작 때 배회 좀비 무리(2~5)를 미리 깐다 (서버): 미리 깔기를 켠 배회(Common) 구역에 넓이 비례로.
        // 세이프룸·시작 위치 근처는 비우고, 무리끼리는 떨어뜨린다. 깔린 좀비는 회수하지 않고 홈 주변만 서성인다
        void PrePopulate()
        {
            int target = ResolvePrePopulation();
            if (target <= 0) return;
            var zones = new List<SpawnZone>();
            var areas = new List<float>();
            foreach (SpawnZone z in SpawnZone.All)
                if (z.Has(SpawnZoneKind.Common) && z.prePopulate)
                {
                    zones.Add(z);
                    areas.Add(z.Area * z.weight);
                }
            if (zones.Count == 0)
            {
                Debug.LogWarning("[L4D] 미리 깔 배회 구역(SpawnZone Common + prePopulate)이 없습니다");
                return;
            }
            var starts = new List<Vector3>();
            TeamSpawn ts = FindAnyObjectByType<TeamSpawn>();
            if (ts != null) starts.Add(ts.transform.position);
            foreach (Survivor s in Survivor.All) starts.Add(s.Position);
            var groups = new List<Vector3>();
            float spacing = FlowPath.I != null ? 9f : 16f;
            int placed = 0;
            for (int attempt = 0; attempt < target * 12 && placed < target; attempt++)
            {
                SpawnZone z = zones[PickWeighted(areas)];
                if (!z.TrySample(out Vector3 center)) continue;
                if (SpawnFinder.InNoSpawnZone(center, 4f) || Near(starts, center, prePopulationClearance) || Near(groups, center, spacing)) continue;
                groups.Add(center);
                int size = Mathf.Min(Random.Range(prePopulationGroup.x, prePopulationGroup.y + 1), target - placed);
                for (int i = 0; i < size * 3 && size > 0; i++)
                {
                    Vector2 o = Random.insideUnitCircle * 3.5f;
                    if (!UnityEngine.AI.NavMesh.SamplePosition(center + new Vector3(o.x, 0f, o.y), out var p, 2f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    if (!z.Contains(p.position, 0.5f) || SpawnCalm(p.position, true) == null) continue;
                    z.spawned++;
                    placed++;
                    size--;
                }
            }
            PrePopulated = placed;
            Debug.Log($"[L4D] 미리 깐 감염자 {placed}/{target} ({groups.Count}무리, 배회 구역 {zones.Count}곳)");
        }

        static int PickWeighted(List<float> weights)
        {
            float sum = 0f;
            foreach (float w in weights) sum += w;
            float r = Random.value * sum;
            for (int i = 0; i < weights.Count; i++)
            {
                r -= weights[i];
                if (r <= 0f) return i;
            }
            return weights.Count - 1;
        }

        static bool Near(List<Vector3> points, Vector3 p, float distance)
        {
            float d2 = distance * distance;
            foreach (Vector3 q in points)
                if ((q - p).sqrMagnitude < d2) return true;
            return false;
        }

        void ProcessPending(float now)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].time > now) continue;
                if (DynamicCount >= maxCommons + 10) continue; // 호드는 약간 초과 허용 (미리 깐 좀비는 세지 않음)
                Pending p = _pending[i];
                _pending.RemoveAt(i);
                CommonInfected z = Spawn(p.position);
                if (z != null && p.zone != null) p.zone.spawned++;
                if (z != null && p.chase) z.BeginChase(p.target != null && p.target.IsAlive ? p.target : Survivor.Nearest(p.position));
            }
        }

        CommonInfected Spawn(Vector3 position)
        {
            if (!UnityEngine.AI.NavMesh.SamplePosition(position, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) return null;
            // 호드 지터 + 재샘플링이 벽 너머 세이프룸 바닥으로 넘어가는 경우까지 막는다
            if (SpawnFinder.InNoSpawnZone(hit.position)) return null;
            GameObject go = Instantiate(_prefab, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            Net.Spawn(go);
            if (_patrolSpawn) SpawnedFromPatrol++;
            else if (_nestSpawn) SpawnedFromNest++;
            else if (SpawnZone.AnyContains(hit.position)) SpawnedInZone++;
            else SpawnedOutsideZone++;
            return go.GetComponent<CommonInfected>();
        }

        // 배회 좀비 유지 + 멀리 뒤처진 좀비 회수. 미리 깐 좀비는 유지·상한에서 빼고, 캠페인에서 한참 뒤에 남겨진 것만 정리
        void ManagePopulation()
        {
            int calm = 0;
            var all = CommonInfected.All;
            FlowPath flow = FlowPath.I;
            Survivor lead = flow != null ? PickAnchorSurvivor() : null;
            float leadProgress = lead != null ? flow.Progress(lead.Position) : 0f;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                CommonInfected z = all[i];
                if (!z.IsCalm) continue;
                if (z.Placed)
                {
                    if (lead != null && flow.Progress(z.transform.position) < leadProgress - leftBehindDistance && SpawnFinder.IsHidden(z.transform.position))
                        Net.Despawn(z.gameObject);
                    continue;
                }
                float near = SpawnFinder.NearestSurvivorDistance(z.transform.position);
                if (near > despawnDistance && SpawnFinder.IsHidden(z.transform.position))
                {
                    Net.Despawn(z.gameObject);
                    continue;
                }
                calm++;
            }

            if (_tempo == Tempo.PeakFade) return;
            // 맵이 미리 채워져 있으면 생존자 근처에 새로 띄우는 배회 좀비는 절반만
            int wanderers = PrePopulated > 0 ? wandererCount / 2 : wandererCount;
            int room = Mathf.Min(wanderers - calm, maxCommons - DynamicCount, 4);
            Survivor anchor = PickAnchorSurvivor();
            if (anchor == null) return;
            for (int i = 0; i < room; i++)
                if (SpawnFinder.Find(SpawnZoneKind.Common, anchor.Position, wandererMinDistance, wandererMaxDistance, 0.5f, false, out Vector3 p, out SpawnZone zone) &&
                    Spawn(p) != null && zone != null)
                    zone.spawned++;
        }

        // 선두(진행도가 가장 높은) 생존자. FlowPath 가 없으면 무작위.
        Survivor PickAnchorSurvivor()
        {
            Survivor best = null;
            float bestProgress = float.MinValue;
            FlowPath flow = FlowPath.I;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                float p = flow != null ? flow.Progress(s.Position) : Random.value;
                if (p > bestProgress)
                {
                    bestProgress = p;
                    best = s;
                }
            }
            return best;
        }
    }
}
