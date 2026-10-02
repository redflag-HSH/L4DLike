using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // L4D 식 AI 디렉터: 생존자 긴장도(intensity)로 템포를 조절해 호드를 몰아쳤다가 쉬게 한다.
    //   BuildUp → (긴장도 최고치) SustainPeak → PeakFade → Relax → BuildUp
    // 배회 좀비 개체 수 유지, 시야 밖 호드 스폰, 패닉 이벤트(크레센도/차량 경보) 처리.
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
        public int PendingSpawns => _pending.Count;

        struct Pending
        {
            public Vector3 position;
            public float time;
            public bool chase;
            public Survivor target;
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

        void Update()
        {
            if (!Auth) return;
            HookSurvivors();
            if (_panicNet.Value != _panicWavesLeft > 0) _panicNet.Value = _panicWavesLeft > 0;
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
            for (int c = 0; c < clusters; c++)
                if (SpawnFinder.Find(anchor.Position, mobMinDistance, mobMaxDistance, mobAheadBias, true, out Vector3 p))
                    points.Add(p);
            if (points.Count == 0) return 0;

            float now = Time.time;
            for (int i = 0; i < count; i++)
            {
                Vector3 basePos = points[i % points.Count];
                Vector2 jitter = Random.insideUnitCircle * 1.5f;
                _pending.Add(new Pending
                {
                    position = basePos + new Vector3(jitter.x, 0f, jitter.y),
                    time = now + Random.Range(0f, mobSpawnDuration),
                    chase = true,
                    target = target,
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

        public SpecialInfected SpawnSpecial(SpecialType type)
        {
            if (!Auth) return null;
            GameDatabase db = GameDatabase.I;
            GameObject prefab = type switch
            {
                SpecialType.Hunter => db.hunter,
                SpecialType.Boomer => db.boomer,
                SpecialType.Smoker => db.smoker,
                _ => db.tank,
            };
            Survivor anchor = PickAnchorSurvivor();
            if (prefab == null || anchor == null) return null;
            float min = type == SpecialType.Tank ? 25f : specialMinDistance;
            float max = type == SpecialType.Tank ? 45f : specialMaxDistance;
            if (!SpawnFinder.Find(anchor.Position, min, max, 0.7f, true, out Vector3 p)) return null;
            GameObject go = Instantiate(prefab, p, Quaternion.identity);
            Net.Spawn(go);
            if (type == SpecialType.Tank) NetFx.Toast("탱크가 나타났다!", 4f);
            return go.GetComponent<SpecialInfected>();
        }

        void ProcessPending(float now)
        {
            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                if (_pending[i].time > now) continue;
                if (CommonInfected.All.Count >= maxCommons + 10) continue; // 호드는 약간 초과 허용
                Pending p = _pending[i];
                _pending.RemoveAt(i);
                CommonInfected z = Spawn(p.position);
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
            return go.GetComponent<CommonInfected>();
        }

        // 배회 좀비 유지 + 멀리 뒤처진 좀비 회수
        void ManagePopulation()
        {
            int calm = 0;
            var all = CommonInfected.All;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                CommonInfected z = all[i];
                if (!z.IsCalm) continue;
                float near = SpawnFinder.NearestSurvivorDistance(z.transform.position);
                if (near > despawnDistance && SpawnFinder.IsHidden(z.transform.position))
                {
                    Net.Despawn(z.gameObject);
                    continue;
                }
                calm++;
            }

            if (_tempo == Tempo.PeakFade) return;
            int room = Mathf.Min(wandererCount - calm, maxCommons - all.Count, 4);
            Survivor anchor = PickAnchorSurvivor();
            if (anchor == null) return;
            for (int i = 0; i < room; i++)
                if (SpawnFinder.Find(anchor.Position, wandererMinDistance, wandererMaxDistance, 0.5f, false, out Vector3 p))
                    Spawn(p);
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
