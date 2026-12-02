using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // AI 디렉터 (2026-12-01 좀비 개편 — GTFO·월드워Z 식): 호드는 시간이 아니라 사건으로만 온다
    //   ① 포효: 스스로 생존자를 알아챈 커먼이 서서 포효(RequestRoar) → 끝까지 지르면 그 자리 둘레에서 호드 (끊기면 없음, 한 번에 하나·쿨다운)
    //   ② 스크립트 이벤트: 패닉(크레센도·차량 경보)·질주·피날레 웨이브, 부머 담즙
    // 특수 감염자도 계속 띄우지 않는다: 미리 깔린 무리·거점 둥지에 평온하게 섞이고, 호드·패닉 웨이브에 섞여 나온다 (탱크는 이벤트만)
    // 템포(긴장도: BuildUp → SustainPeak → PeakFade → Relax)는 음악과 포효 호드 크기에 쓴다.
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
        [Tooltip("디렉터가 띄운 커먼 동시 상한 (미리 깐 좀비 제외). 2026-12-01 월드워Z 식으로 30 → 60")]
        public int maxCommons = 60;
        [Tooltip("생존자 근처에 배회 좀비를 계속 띄워 유지 (예전 방식). 끄면 맵의 좀비 = 미리 깐 무리 + 사건으로 온 호드뿐")]
        public bool ambientWanderers = false;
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

        [Tooltip("미리 깐 무리마다 특수 감염자(헌터·부머·스모커)가 평온하게 섞일 확률 / 맵 전체 최대 수 (PVP 제외)")]
        [Range(0f, 1f)] public float preSpecialChance = 0.3f;
        public int preSpecialMax = 4;
        [Tooltip("미리 깐 무리가 잠들어 있을 확률 (GTFO 식 — 맥박 때 근처에서 움직이면 깬다, 근접 공격이면 조용히 죽는다). PVP 제외")]
        [Range(0f, 1f)] public float sleepChance = 0.6f;

        [Header("Roar (포효 → 호드)")]
        [Tooltip("포효 호드가 온 뒤 다음 포효가 호드를 부르기까지 (초). 그동안 알아챈 좀비는 그냥 비명 지르고 달려든다")]
        public Vector2 roarCooldown = new Vector2(35f, 50f);
        [Tooltip("포효를 끊었을 때(죽임·밀침·경직) 다음 포효까지")]
        public float roarCancelCooldown = 6f;
        [Tooltip("포효 호드가 나오는 거리 — 포효한 좀비 기준 (호드 구역 안, 생존자에게 안 보이는 곳)")]
        public float roarMobMinDistance = 12f;
        public float roarMobMaxDistance = 40f;
        [Tooltip("포효가 끝나면 이 반경 안의 평온한 감염자도 깬다")]
        public float roarWakeRadius = 20f;

        [Header("Mob (호드)")]
        public Vector2Int mobSize = new Vector2Int(16, 28);
        [Tooltip("호드 무리 중 이 확률로 근처 지붕·높은 곳(감염자 이동 링크로 이어진 곳)에서 나와 뛰어내린다")]
        [Range(0f, 1f)] public float roofSpawnChance = 0.35f;
        [Tooltip("감염자 이동 링크(뛰어내리기·기어오르기)를 씬 시작 때 만든다 (서버, PVP 제외)")]
        public bool infectedLinks = true;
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
        [Tooltip("호드·패닉 웨이브에 특수 감염자를 섞는다: 커먼 이 수마다 하나 (나머지는 확률)")]
        public int commonsPerSpecial = 18;
        [Tooltip("호드에 섞어 넣을 때 동시에 깨어 있는(평온 아닌) 특수 감염자 상한 (탱크 제외)")]
        public int maxSpecials = 3;
        public float specialMinDistance = 20f;
        public float specialMaxDistance = 40f;
        public Vector2Int bileMobSize = new Vector2Int(12, 18);

        [Header("Panic Event")]
        public int panicWaves = 3;
        public float panicWaveInterval = 12f;
        public Vector2Int panicWaveSize = new Vector2Int(18, 28);

        readonly NetworkVariable<byte> _tempoNet = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _panicNet = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        public Tempo CurrentTempo => Auth ? _tempo : (Tempo)_tempoNet.Value;
        public float MaxIntensity { get; private set; }
        // 다음 포효가 호드를 부를 수 있기까지 (초) / 포효 중인 좀비
        public float RoarReadyIn => Mathf.Max(0f, _roarReadyAt - Time.time);
        public CommonInfected Roarer => _roarer;
        // 진단: 포효 시작·완료(호드)·끊김, 미리 깐 특수, 호드에 섞인 특수
        public int RoarsStarted { get; private set; }
        public int RoarsCompleted { get; private set; }
        public int RoarsCancelled { get; private set; }
        public int PrePopulatedSpecials { get; private set; }
        public int PrePopulatedSleepers { get; private set; }
        public int MobSpecials { get; private set; }
        public bool PanicActive => Auth ? _panicWavesLeft > 0 : _panicNet.Value;
        public bool IsActive => CurrentTempo != Tempo.Inactive;
        public int PendingSpawns => _pending.Count;
        public int PrePopulated { get; private set; }
        // 진단: 띄운 감염자가 스폰 구역 안 / 밖 / 거점 둥지(ZombieNest — 정해진 둥지 자리) / 정찰대(Patrol — 경로 위 대열 자리)에서
        public int SpawnedInZone { get; private set; }
        public int SpawnedOutsideZone { get; private set; }
        public int SpawnedFromNest { get; private set; }
        public int SpawnedFromPatrol { get; private set; }
        public int SpawnedFromRoof { get; private set; } // 호드가 지붕·높은 곳에서 (구역 옆)
        bool _nestSpawn, _patrolSpawn, _roofSpawn;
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
            public bool special;      // 호드에 섞인 특수 감염자
            public bool roof;         // 지붕·높은 곳에서 (뛰어내린다)
            public SpecialType type;
        }

        readonly Dictionary<Survivor, float> _intensity = new Dictionary<Survivor, float>();
        readonly Dictionary<Survivor, float> _lastRise = new Dictionary<Survivor, float>();
        readonly List<Pending> _pending = new List<Pending>();
        readonly HashSet<SurvivorHealth> _hooked = new HashSet<SurvivorHealth>();
        Tempo _tempo = Tempo.Inactive;
        float _tempoSince, _nextPopulationTick, _roarReadyAt, _roarStartedAt;
        CommonInfected _roarer;
        int _nextGroup;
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
            if (Auth) InfectedLinks.Clear(); // NavMesh 링크는 씬과 함께 사라지지 않는다
            base.OnDestroy();
        }

        void Start()
        {
            _prefab = GameDatabase.I != null ? GameDatabase.I.commonInfected : null;
            if (autoActivate && Auth) Activate();
            _prePopulateAt = Time.time + 1f; // 호스트 시작·NavMesh 로드 뒤
            if (Auth && infectedLinks && !GameRules.PvpArena) StartCoroutine(InfectedLinks.Build());
            // 좀비 풀 미리 만들기 (각 피어 — 클라이언트도 서버 스폰을 풀에서 받는다): 미리 깔 수 + 동시 상한 + 호드 여유
            TeamSpawn spawn = FindAnyObjectByType<TeamSpawn>();
            InfectedPool.Prewarm(PrewarmCount, spawn != null ? spawn.transform.position : transform.position);
        }

        public int PrewarmCount => Mathf.Clamp(PrePopulationTarget + maxCommons + 10, 24, 160);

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
            _roarReadyAt = Time.time + 5f; // 세이프룸을 나서자마자 들킨 첫 비명은 그냥 비명
        }

        void SetTempo(Tempo t)
        {
            _tempo = t;
            _tempoSince = Time.time;
            _tempoNet.Value = (byte)t;
        }

        // 새 무리 번호 (미리 깐 무리·거점 둥지·정찰대 — CommonInfected/SpecialInfected.GroupId)
        public int NewGroupId() => ++_nextGroup;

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
            UpdateRoarWatch(now);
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
                    if (now - _tempoSince >= relaxTime) SetTempo(Tempo.BuildUp);
                    break;
            }
        }

        // ---------------- Roar (포효 → 호드) ----------------

        // 커먼이 스스로 생존자를 알아챘을 때 (CommonInfected.Alert): 포효해도 되는가. 허락하면 그 좀비가 포효 중인 하나가 된다
        public bool RequestRoar(CommonInfected z)
        {
            if (!Auth || z == null || _tempo == Tempo.Inactive || _prefab == null) return false;
            if (GameFlow.I != null && GameFlow.I.IsGameOver) return false;
            if (GameRules.PvpArena || PanicActive || TankAlive) return false;
            if (_roarer != null || Time.time < _roarReadyAt) return false;
            _roarer = z;
            _roarStartedAt = Time.time;
            RoarsStarted++;
            return true;
        }

        // 끝까지 질렀다: 둘레의 평온한 감염자를 깨우고, 그 자리 둘레의 호드 구역에서 호드가 몰려온다
        public void RoarCompleted(CommonInfected z, Survivor target)
        {
            if (!Auth || z == null || z != _roarer) return;
            _roarer = null;
            _roarReadyAt = Time.time + Random.Range(roarCooldown.x, roarCooldown.y);
            RoarsCompleted++;
            Vector3 origin = z.transform.position;
            if (target == null || !target.IsAlive) target = Survivor.Nearest(origin);
            float r2 = roarWakeRadius * roarWakeRadius;
            foreach (CommonInfected c in CommonInfected.All)
                if (c != z && c.IsCalm && !c.IsDead && (c.transform.position - origin).sqrMagnitude < r2)
                    c.WakeFromGroup(target, Random.Range(0.1f, 0.8f));
            foreach (SpecialInfected sp in SpecialInfected.All)
                if (sp != null && sp.Calm && (sp.transform.position - origin).sqrMagnitude < r2) sp.Alert(target);
            // 템포가 식는 중이면 작은 호드
            int size = Random.Range(mobSize.x, mobSize.y + 1);
            if (_tempo == Tempo.PeakFade || _tempo == Tempo.Relax) size = Mathf.Max(4, Mathf.RoundToInt(size * 0.6f));
            if (SpawnMob(size, "포효가 울려 퍼졌다 — 호드가 몰려온다!", target, origin) > 0)
                NetFx.Stinger(Sfx.Bank.stingerHorde);
        }

        // 포효가 끊겼다 (죽임·밀침·경직·풀로 돌아감): 호드 없음, 잠깐 뒤 다른 좀비가 다시 포효할 수 있다
        public void RoarCancelled(CommonInfected z)
        {
            if (!Auth || z == null || z != _roarer) return;
            _roarer = null;
            _roarReadyAt = Mathf.Max(_roarReadyAt, Time.time + roarCancelCooldown);
            RoarsCancelled++;
        }

        // 안전장치: 포효 중인 좀비가 콜백 없이 사라지면 (예외·씬 정리) 풀어 준다
        void UpdateRoarWatch(float now)
        {
            if (_roarer == null) return;
            if ((!_roarer.isActiveAndEnabled || _roarer.IsDead || now - _roarStartedAt > _roarer.roarDuration + 3f))
                RoarCancelled(_roarer);
        }

        // 개발: 쿨다운을 지운다 (DevTools.Roar)
        public void ResetRoar()
        {
            if (!Auth) return;
            _roarer = null;
            _roarReadyAt = 0f;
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

        // origin = 포효한 자리 (있으면 그 둘레 roarMob 거리에서, 없으면 선두 생존자 둘레 mob 거리에서). 커먼 commonsPerSpecial 마다 특수 하나를 섞는다
        public int SpawnMob(int count, string toast, Survivor target = null, Vector3? origin = null)
        {
            if (!Auth) return 0;
            Survivor anchor = target != null ? target : PickAnchorSurvivor();
            if (anchor == null) return 0;
            Vector3 center = origin ?? anchor.Position;
            float min = origin.HasValue ? roarMobMinDistance : mobMinDistance;
            float max = origin.HasValue ? roarMobMaxDistance : mobMaxDistance;
            float ahead = origin.HasValue ? mobAheadBias * 0.5f : mobAheadBias;

            int clusters = count > 12 ? 2 : 1;
            var points = new List<Vector3>();
            var zones = new List<SpawnZone>();
            for (int c = 0; c < clusters; c++)
                if (SpawnFinder.Find(SpawnZoneKind.Horde, center, min, max, ahead, true, out Vector3 p, out SpawnZone zone))
                {
                    points.Add(p);
                    zones.Add(zone);
                }
            if (points.Count == 0) return 0;
            // 일부 무리는 근처 지붕·높은 곳에서 나와 뛰어내린다 (이동 링크로 이어진 곳만)
            var roofs = new List<bool>();
            for (int k = 0; k < points.Count; k++)
            {
                Vector3 r = default;
                bool roof = InfectedLinks.Count > 0 && Random.value < roofSpawnChance && FindRoof(points[k], center, out r);
                if (roof)
                {
                    points[k] = r;
                    zones[k] = null;
                }
                roofs.Add(roof);
            }

            float now = Time.time;
            for (int i = 0; i < count; i++)
            {
                Vector3 basePos = points[i % points.Count];
                SpawnZone zone = zones[i % zones.Count];
                bool onRoof = roofs[i % roofs.Count];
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
                    roof = onRoof,
                });
            }
            QueueMobSpecials(count, points, zones, target, now);
            if (toast != null) NetFx.Toast(toast, 3f);
            // 호드가 오는 방향에서 멀리 함성이 들린다 (방향 단서)
            NetFx.Sound(Sfx.Bank.hordeRoar, points[0] + Vector3.up * 2f);
            return count;
        }

        // 호드가 나올 지붕·높은 곳: 그 자리 둘레 7m · 위 3~9m 의 NavMesh 중 생존자에게 안 보이고, 링크를 타고 center 까지 내려올 수 있는 곳
        UnityEngine.AI.NavMeshPath _roofNav;

        bool FindRoof(Vector3 p, Vector3 center, out Vector3 result)
        {
            result = p;
            if (_roofNav == null) _roofNav = new UnityEngine.AI.NavMeshPath();
            if (!UnityEngine.AI.NavMesh.SamplePosition(center, out var c, 3f, UnityEngine.AI.NavMesh.AllAreas)) return false;
            for (int i = 0; i < 8; i++)
            {
                Vector2 o = Random.insideUnitCircle * 7f;
                Vector3 probe = p + new Vector3(o.x, Random.Range(3f, 9f), o.y);
                if (!UnityEngine.AI.NavMesh.SamplePosition(probe, out var h, 3f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                if (h.position.y < p.y + 1.8f) continue;
                if (SpawnFinder.InNoSpawnZone(h.position) || SpawnFinder.NearestSurvivorDistance(h.position) < 10f || !SpawnFinder.IsHidden(h.position)) continue;
                if (!UnityEngine.AI.NavMesh.CalculatePath(h.position, c.position, UnityEngine.AI.NavMesh.AllAreas, _roofNav) ||
                    _roofNav.status != UnityEngine.AI.NavMeshPathStatus.PathComplete) continue;
                result = h.position;
                return true;
            }
            return false;
        }

        // 호드에 특수 감염자 섞기: 커먼 commonsPerSpecial 마다 하나(나머지는 확률), 깨어 있는 특수 + 대기 중인 특수 < maxSpecials (PVP 없음)
        void QueueMobSpecials(int commons, List<Vector3> points, List<SpawnZone> zones, Survivor target, float now)
        {
            if (GameRules.PvpArena || commonsPerSpecial <= 0 || TankAlive) return;
            float f = commons / (float)commonsPerSpecial;
            int n = Mathf.FloorToInt(f) + (Random.value < f - Mathf.Floor(f) ? 1 : 0);
            int room = maxSpecials - AwakeSpecials - PendingSpecials;
            n = Mathf.Min(n, room);
            for (int i = 0; i < n; i++)
            {
                int k = Random.Range(0, points.Count);
                _pending.Add(new Pending
                {
                    position = points[k],
                    time = now + Random.Range(mobSpawnDuration * 0.3f, mobSpawnDuration + 1f),
                    chase = true,
                    target = target,
                    zone = zones[k],
                    special = true,
                    type = (SpecialType)Random.Range(0, 3), // Hunter/Boomer/Smoker
                });
            }
        }

        // 깨어 있는(평온 아닌) 특수 감염자 수 (탱크 제외) / 호드 대기열의 특수
        public static int AwakeSpecials
        {
            get
            {
                int n = 0;
                foreach (SpecialInfected sp in SpecialInfected.All)
                    if (sp != null && !sp.Calm && sp.Type != SpecialType.Tank) n++;
                return n;
            }
        }

        int PendingSpecials
        {
            get
            {
                int n = 0;
                foreach (Pending p in _pending)
                    if (p.special) n++;
                return n;
            }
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

        // 오픈 미션 거점(ZombieNest): 정한 자리 근처에 특수 감염자 (서버). calm = 평온하게 서성이다 알아채거나 무리가 깨면 교전 (탱크는 늘 교전)
        public SpecialInfected SpawnSpecialAt(SpecialType type, Vector3 position, bool calm = true, int group = 0)
        {
            SpecialInfected sp = InstantiateSpecial(type, position);
            if (sp == null) return null;
            SpawnedFromNest++;
            if (calm) sp.SetCalm(group);
            return sp;
        }

        SpecialInfected InstantiateSpecial(SpecialType type, Vector3 position)
        {
            if (!Auth) return null;
            GameObject prefab = PrefabOf(type);
            if (prefab == null || !UnityEngine.AI.NavMesh.SamplePosition(position, out var hit, 4f, UnityEngine.AI.NavMesh.AllAreas)) return null;
            GameObject go = Instantiate(prefab, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            Net.Spawn(go);
            if (type == SpecialType.Tank) NetFx.Toast("탱크가 나타났다!", 4f);
            return go.GetComponent<SpecialInfected>();
        }

        // 오픈 미션 거점(ZombieNest)·정찰대(Patrol): 정한 자리에 배회 좀비 (서버). placed = 미리 깐 좀비 (회수 안 함, 홈 주변만)
        // nest / patrol = 거점 둥지·정찰대가 정한 자리 (스폰 구역 밖이어도 되는 경우는 이 둘뿐)
        public CommonInfected SpawnCalm(Vector3 position, bool placed = false, bool nest = false, bool patrol = false, int group = 0)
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
            if (z != null) z.GroupId = group;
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
            if (OpenMission.I != null) return 44;
            return GameRules.PvpArena ? 0 : 16; // 테스트 야드 (계속 띄우는 배회·타이머 호드가 없어져서)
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
            int placed = 0, specials = 0, sleepers = 0;
            for (int attempt = 0; attempt < target * 12 && placed < target; attempt++)
            {
                SpawnZone z = zones[PickWeighted(areas)];
                if (!z.TrySample(out Vector3 center)) continue;
                if (SpawnFinder.InNoSpawnZone(center, 4f) || Near(starts, center, prePopulationClearance) || Near(groups, center, spacing)) continue;
                groups.Add(center);
                int group = NewGroupId();
                bool sleep = !GameRules.PvpArena && Random.value < sleepChance; // 무리째 잠듦
                int size = Mathf.Min(Random.Range(prePopulationGroup.x, prePopulationGroup.y + 1), target - placed);
                for (int i = 0; i < size * 3 && size > 0; i++)
                {
                    Vector2 o = Random.insideUnitCircle * 3.5f;
                    if (!UnityEngine.AI.NavMesh.SamplePosition(center + new Vector3(o.x, 0f, o.y), out var p, 2f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                    if (!z.Contains(p.position, 0.5f)) continue;
                    CommonInfected c = SpawnCalm(p.position, true, group: group);
                    if (c == null) continue;
                    if (sleep)
                    {
                        c.SetSleeping();
                        sleepers++;
                    }
                    z.spawned++;
                    placed++;
                    size--;
                }
                // 무리에 특수 감염자가 평온하게 섞인다 (같은 무리 — 하나가 깨면 함께 깬다)
                if (!GameRules.PvpArena && specials < preSpecialMax && Random.value < preSpecialChance &&
                    SpawnSpecialAt((SpecialType)Random.Range(0, 3), center, true, group) != null)
                {
                    SpawnedFromNest--; // 둥지가 아니라 미리 깔기
                    specials++;
                    z.spawned++;
                }
            }
            PrePopulated = placed;
            PrePopulatedSpecials = specials;
            PrePopulatedSleepers = sleepers;
            Debug.Log($"[L4D] 미리 깐 감염자 {placed}/{target} (잠든 {sleepers}) + 특수 {specials} ({groups.Count}무리, 배회 구역 {zones.Count}곳)");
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
                Pending p = _pending[i];
                if (p.special)
                {
                    _pending.RemoveAt(i);
                    SpecialInfected sp = InstantiateSpecial(p.type, p.position);
                    if (sp == null) continue;
                    MobSpecials++;
                    if (p.zone != null) p.zone.spawned++;
                    if (SpawnZone.AnyContains(sp.transform.position)) SpawnedInZone++;
                    else SpawnedOutsideZone++;
                    sp.Alert(p.target != null && p.target.IsAlive ? p.target : Survivor.Nearest(p.position)); // 호드와 함께 생존자를 알고 온다
                    continue;
                }
                if (DynamicCount >= maxCommons + 20) continue; // 호드는 약간 초과 허용 (미리 깐 좀비는 세지 않음)
                _pending.RemoveAt(i);
                _roofSpawn = p.roof;
                CommonInfected z = Spawn(p.position);
                _roofSpawn = false;
                if (z != null && p.zone != null) p.zone.spawned++;
                if (z != null && p.chase) z.BeginChase(p.target != null && p.target.IsAlive ? p.target : Survivor.Nearest(p.position));
            }
        }

        CommonInfected Spawn(Vector3 position)
        {
            if (!UnityEngine.AI.NavMesh.SamplePosition(position, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) return null;
            // 호드 지터 + 재샘플링이 벽 너머 세이프룸 바닥으로 넘어가는 경우까지 막는다
            if (SpawnFinder.InNoSpawnZone(hit.position)) return null;
            GameObject go = InfectedPool.Get(hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            Net.Spawn(go);
            if (_patrolSpawn) SpawnedFromPatrol++;
            else if (_roofSpawn) SpawnedFromRoof++;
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

            if (_tempo == Tempo.PeakFade || !ambientWanderers) return;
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
