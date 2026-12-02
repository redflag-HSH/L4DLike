using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace L4D
{
    // PVP "모닥불" (2026-12-02, 사용자 기획 Project SDS 를 PVP 모드로 — 예전 배틀로얄 자리): 숨은 역할 생존.
    //   눈 덮인 벌목장에서 모닥불을 지키며 N일(낮·밤)을 버틴다. 사람 중 1/4(최소 1, 사람 2명 이상일 때)은 컬티스트 — 자기 역할만 알고 컬티스트끼리도 모른다.
    //   생존자 승리 = 마지막 밤을 넘기고 구조 헬기에 생존자가 한 명이라도 탄다 / 컬티스트 승리 = 생존자(역할)가 모두 죽거나, 헬기에 아무도 못 탄다.
    //   추위: 체온이 줄면 느려지고 조준이 무거워지다 얼어 죽는다 — 모닥불 반경에서만 회복 (지붕 아래는 덜 줄어든다).
    //   모닥불: 장작(나무를 근접무기로 베어 얻음)을 넣어야 탄다. 컬티스트는 제단에서 젖은 장작(넣으면 몰래 불을 죽임)·미끼 투척물을 얻는다.
    //   밤: 기지로 호드 웨이브 + 모닥불을 노리는 방화범 좀비. 아침마다 맵의 보급·나무·사물함이 새로 생긴다 (Interactable.RestockAll).
    // 네트워크: 씬에 하나 (in-scene NetworkObject). 진행·역할·체온·승패는 서버, 상태는 HoldNet NV 하나 (각 피어가 Net.Now 로 날짜·낮밤을 계산).
    //   역할은 어떤 NV 에도 없다 — 각 플레이어에게 자기 역할만 RoleRpc(그 클라이언트에게만). 끝나면 HoldNet.reveal 로 모두에게 공개.
    //   사인(시체 조사)은 DeathRpc 로 모두에게. 표현(낮밤 조명·눈·구조 헬기)은 각 피어 로컬
    public class Holdout : NetBehaviour
    {
        public enum Role : byte { Unknown, Survivor, Cultist }

        public static Holdout I { get; private set; }
        // 이 피어가 조종하는 생존자의 역할 (RoleRpc 로 받는다. 서버 = 바로)
        public static Role LocalRole { get; private set; }

        [Header("Match")]
        public int days = 7;
        public float dayLength = 100f, nightLength = 70f;
        [Tooltip("시작 휴전 (역할 공개 화면 동안 — 생존자끼리 피해 없음)")]
        public float truceDuration = 15f;
        [Range(0f, 0.5f)] public float cultistRatio = 0.25f;
        public float pvpDamageScale = 0.75f, headshotScale = 1.5f;
        public float downHealth = 150f, downBleed = 3f;
        [Tooltip("맵 이름 (결과표·HUD — 빌더가 넣는다)")]
        public string mapName = "설원 벌목장";

        [Header("Base")]
        public Bonfire fire;
        [Tooltip("기지 반경 (봇 경계 자리·밤 웨이브 목표)")]
        public float baseRadius = 16f;
        public CultAltar altar;
        public AlarmBell bell;

        [Header("Cold")]
        public float drainDay = 0.42f, drainNight = 0.95f;
        [Tooltip("지붕 아래면 체온이 이 배율로 준다")]
        public float shelterScale = 0.45f;
        [Tooltip("체온 0 = 초당 피해 (방어막 무시)")]
        public float freezeDps = 3f;

        [Header("Night")]
        public float waveInterval = 30f;
        public int waveBase = 6, wavePerDay = 2, waveMax = 22;
        public int raidersBase = 1;
        [Tooltip("모닥불 이 거리 안의 방화범 하나당 초당 연료 감소")]
        public float raiderDrain = 1.4f, raiderRange = 3.5f;

        [Header("Rescue (마지막 밤이 끝나면)")]
        public Transform rescueHeli;
        public Vector3 heliApproach = new Vector3(-150f, 60f, 160f);
        public float heliTravel = 18f, heliBoardTime = 45f;
        public Vector3 rescueCenter;
        public Vector3 rescueSize = new Vector3(20f, 6f, 20f);

        [Header("Minimap")]
        public Texture2D minimap;
        public Vector2 mapMin = new Vector2(-140f, -140f);
        public float mapSize = 280f;

        [Header("Snow (설원)")]
        public bool snow = true;

        readonly NetworkVariable<HoldNet> _net = new NetworkVariable<HoldNet>(default, Everyone, ServerWrite);

        // 서버
        byte _cult;                 // 컬티스트 슬롯 (bit)
        bool _started, _ended;
        int _lastPhase = -1;
        float _nextTick, _nextWave, _freezeAcc;
        readonly float[] _warm = new float[8];
        byte _altarUsed;            // 오늘 제단을 쓴 슬롯 (bit)
        readonly Dictionary<int, string> _downCause = new Dictionary<int, string>();
        readonly List<CommonInfected> _raiders = new List<CommonInfected>();
        bool _heliDeparted;

        // 각 피어: 사인 (시체 조사)
        public readonly Dictionary<int, string> Deaths = new Dictionary<int, string>();

        // 빈자리를 봇(늘 생존자)으로 채우는가 (서버 — 전진 기지에서 끌 수 있다)
        public bool Bots => !PvpMatch.FromLobby || PvpMatch.Bots;

        // ---------------- Queries (모든 피어) ----------------

        public HoldNet State => _net.Value;
        public bool Started => _net.Value.start > 0f;
        public bool Ended => _net.Value.state == 3;
        public bool Rescue => _net.Value.state == 2;
        public int Winner => _net.Value.winner;
        public int CultistCount => _net.Value.cultists;
        public bool FromLobby => _net.Value.lobby != 0;
        public float Cycle => dayLength + nightLength;
        public float Elapsed => Started ? Net.Now - _net.Value.start + _net.Value.shift : 0f;
        public int DayIndex => Mathf.Clamp(Mathf.FloorToInt(Elapsed / Cycle), 0, Mathf.Max(0, days - 1));
        public int Day => DayIndex + 1;
        public bool Night => Started && !Rescue && !Ended && (Elapsed - DayIndex * Cycle) >= dayLength;
        // 지금 단계의 남은 시간
        public float PhaseLeft
        {
            get
            {
                float t = Elapsed - DayIndex * Cycle;
                return Mathf.Max(0f, t < dayLength ? dayLength - t : Cycle - t);
            }
        }
        // 낮 = 0 → 밤 = 1 (해 질 녘·새벽 8초에 걸쳐 — 조명)
        public float NightBlend
        {
            get
            {
                if (!Started) return 0f;
                if (Rescue || Ended) return 0.35f; // 동틀 무렵
                float t = Elapsed - DayIndex * Cycle;
                const float fade = 8f;
                if (t < dayLength) return Mathf.Clamp01((t - (dayLength - fade)) / fade);
                return Mathf.Clamp01((Cycle - t) / fade);
            }
        }
        public bool InTruce => !Started || Net.Now < _net.Value.start + truceDuration;
        public float TruceLeft => Mathf.Max(0f, _net.Value.start + truceDuration - Net.Now);
        public int Scrap => _net.Value.scrap;
        public float BellAge => _net.Value.bellAt > 0f ? Net.Now - _net.Value.bellAt : float.MaxValue;
        // 구조 헬기가 접근을 시작한 뒤 지난 시간 (구조·끝 단계에서만 — 시각이 음수일 수 있다: 개발 명령이 앞당김)
        public float RescueAge => _net.Value.state >= 2 && _rescueStarted ? Net.Now - _net.Value.rescueAt : -1f;
        bool _rescueStarted => _net.Value.rescueAt != 0f;
        public bool HeliLanded => Rescue && RescueAge >= heliTravel;
        public float BoardLeft => Mathf.Max(0f, heliTravel + heliBoardTime - RescueAge);
        public Vector3 FirePosition => fire != null ? fire.transform.position : transform.position;

        public float Warmth(int slot) => SlotBytes.Get(_net.Value.warm, slot) / 2.55f;
        // 0 따뜻함 · 1 춥다 · 2 동상 · 3 얼어붙음
        public int ColdStage(int slot)
        {
            if (!Started) return 0;
            float w = Warmth(slot);
            return w <= 0.5f ? 3 : w < 25f ? 2 : w < 50f ? 1 : 0;
        }
        public static readonly string[] ColdNames = { "따뜻함", "춥다", "동상", "얼어붙는 중" };

        // 끝난 뒤 공개된 역할 (진행 중엔 내 것만)
        public bool RevealedCultist(int slot) => (_net.Value.reveal >> slot & 1) != 0;
        public bool Escaped(int slot) => (_net.Value.escaped >> slot & 1) != 0;

        // 서버만: 그 슬롯이 컬티스트인가
        public bool IsCultist(int slot) => Auth && (_cult >> slot & 1) != 0;

        public static string NameOf(Survivor s) => PvpFeed.NameOf(s);

        // ---------------- Lifecycle ----------------

        void Awake()
        {
            I = this;
            LocalRole = Role.Unknown;
            GameRules.Pvp = true;
            GameRules.HiddenRoles = true;
            GameRules.Truce = true;
            GameRules.PvpDamageScale = pvpDamageScale;
            GameRules.PvpHeadshotScale = headshotScale;
            GameRules.PvpDowns = true;
            GameRules.PvpDownHealth = downHealth;
            GameRules.PvpDownBleed = downBleed;
            GameRules.MoveScale = MoveScaleOf;
            GameRules.AimInertiaScale = AimScaleOf;
            if (Net.IsAuthority) Campaign.Reset();
        }

        void Start()
        {
            if (Auth)
            {
                SurvivorHealth.ServerKilled += OnServerKilled;
                SurvivorHealth.ServerDowned += OnServerDowned;
            }
            StartLocal();
        }

        public override void OnDestroy()
        {
            SurvivorHealth.ServerKilled -= OnServerKilled;
            SurvivorHealth.ServerDowned -= OnServerDowned;
            if (I == this)
            {
                I = null;
                LocalRole = Role.Unknown;
                GameRules.Reset();
            }
            StopLocal();
            base.OnDestroy();
        }

        void Update()
        {
            GameRules.Truce = InTruce;
            UpdateLocal();
            if (!Auth) return;
            if (!_started)
            {
                if (GameFlow.I != null && GameFlow.I.TeamSpawned && Survivor.All.Count > 0) StartMatch();
                return;
            }
            if (_ended) return;
            if (Time.time >= _nextTick)
            {
                float dt = _nextTick > 0f ? Mathf.Min(1f, Time.time - (_nextTick - 0.5f)) : 0.5f;
                _nextTick = Time.time + 0.5f;
                ServerTick(dt);
            }
        }

        // ---------------- Server: start / roles ----------------

        // GameFlow.SpawnSurvivor (서버, 스폰 전): 모닥불 둘레 (슬롯마다 다른 방향, 불을 본다)
        public void SpawnPose(int slot, ref Vector3 position, ref Quaternion rotation)
        {
            Vector3 c = FirePosition;
            float a = (slot * 45f + 22f) * Mathf.Deg2Rad;
            Vector3 p = c + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * 4.6f;
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 3f, NavMesh.AllAreas)) p = hit.position;
            position = p + Vector3.up * 0.05f;
            Vector3 look = c - p;
            look.y = 0f;
            rotation = look.sqrMagnitude > 0.01f ? Quaternion.LookRotation(look) : rotation;
        }

        // 봇 경계 자리: 모닥불에서 바깥으로 (기지 반경의 60%)
        public Vector3 GuardPoint(int slot)
        {
            Vector3 c = FirePosition;
            float a = (slot * 45f + 22f + 10f) * Mathf.Deg2Rad;
            Vector3 p = c + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * baseRadius * 0.6f;
            return NavMesh.SamplePosition(p, out NavMeshHit hit, 4f, NavMesh.AllAreas) ? hit.position : p;
        }

        void StartMatch()
        {
            _started = true;
            var humans = new List<Survivor>();
            foreach (Survivor s in Survivor.All)
                if (!s.IsBot) humans.Add(s);
            int total = Survivor.All.Count;
            int count = humans.Count >= 2 ? Mathf.Clamp(Mathf.RoundToInt(total * cultistRatio), 1, humans.Count - 1) : 0;
            for (int i = humans.Count - 1; i > 0; i--)
            {
                int j = Random.Range(0, i + 1);
                (humans[i], humans[j]) = (humans[j], humans[i]);
            }
            _cult = 0;
            for (int i = 0; i < count; i++) _cult |= (byte)(1 << humans[i].Slot);
            for (int i = 0; i < 8; i++) _warm[i] = 100f;
            var n = new HoldNet
            {
                start = Net.Now, state = 1, cultists = (byte)count, lobby = (byte)(PvpMatch.FromLobby ? 1 : 0),
                scrap = 2, warm = AllWarm(100f),
            };
            _net.Value = n;
            foreach (Survivor s in Survivor.All) SendRole(s);
            if (fire != null) fire.ServerIgnite();
            AIDirector d = AIDirector.I;
            if (d != null) d.Activate();
            NetFx.Toast($"모닥불 · {days}일을 버텨라 · 컬티스트 {count}명이 숨어 있다 · {truceDuration:0}초 뒤부터 서로 피해", 6f);
            Debug.Log($"[L4D] 모닥불 시작: 사람 {humans.Count} · 전체 {total} · 컬티스트 {count} (bit {System.Convert.ToString(_cult, 2)}) ({GameFlow.Describe()})");
        }

        static ulong AllWarm(float w)
        {
            ulong v = 0;
            for (int i = 0; i < 8; i++) v = SlotBytes.Set(v, i, Mathf.RoundToInt(w * 2.55f));
            return v;
        }

        // 자기 역할을 그 플레이어에게만 (서버). 봇은 보내지 않는다
        void SendRole(Survivor s)
        {
            if (!Auth || s == null || s.IsBot) return;
            Role r = (_cult >> s.Slot & 1) != 0 ? Role.Cultist : Role.Survivor;
            ulong client = s.ControllerId;
            if (!Net.IsOnline || client == Net.LocalClientId) LocalRole = r;
            else if (IsSpawned) RoleRpc((byte)r, RpcTarget.Single(client, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void RoleRpc(byte role, RpcParams p = default) => LocalRole = (Role)role;

        // GameFlow: 중간 참가로 슬롯을 넘겨받으면 그 슬롯의 역할을 알려 준다 (봇 슬롯 = 생존자)
        public void OnControllerChanged(Survivor s)
        {
            if (_started) SendRole(s);
        }

        // ---------------- Server: tick ----------------

        void ServerTick(float dt)
        {
            HoldNet n = _net.Value;
            if (n.state == 1)
            {
                if (Elapsed >= days * Cycle) BeginRescue();
                else
                {
                    int phase = DayIndex * 2 + (Night ? 1 : 0);
                    if (phase != _lastPhase) OnPhase(phase);
                    if (Night) ServerNight();
                }
            }
            if (_net.Value.state == 2) ServerRescue();
            ServerCold(dt);
            ServerFire();
            ServerCheckEnd();
        }

        void OnPhase(int phase)
        {
            bool night = phase % 2 == 1;
            int day = phase / 2 + 1;
            bool first = _lastPhase < 0;
            _lastPhase = phase;
            if (night)
            {
                NetFx.Toast($"{day}일차 밤 — 추위가 매섭다 · 기지로 호드가 몰려온다{(day >= days ? " · 마지막 밤!" : "")}", 5f);
                NetFx.Stinger(Sfx.Bank != null ? Sfx.Bank.stingerHorde : null, 0.8f);
                _nextWave = Time.time + 12f;
                SpawnRaiders(raidersBase + (day - 1) / 2);
            }
            else
            {
                if (!first)
                {
                    int restocked = Interactable.RestockAll(); // 보급·나무·통나무·사물함이 새로
                    NetFx.Toast($"{day}일차 아침 — 보급과 나무가 새로 생겼다{(day == days ? " · 오늘 밤을 넘기면 구조 헬기가 온다" : "")}", 5f);
                    Debug.Log($"[L4D] 모닥불 {day}일차 아침 (되돌린 상호작용 {restocked})");
                }
                _altarUsed = 0;
                _raiders.Clear();
            }
        }

        // 밤: 기지로 호드 웨이브 (모닥불 둘레 구역에서, 기지 근처의 생존자를 노림)
        void ServerNight()
        {
            if (Time.time < _nextWave) return;
            _nextWave = Time.time + waveInterval;
            ServerNightWave(0);
        }

        void ServerNightWave(int forced)
        {
            AIDirector d = AIDirector.I;
            if (d == null) return;
            Survivor target = NearestToFire(baseRadius * 2f);
            if (target == null) return;
            int size = forced > 0 ? forced : Mathf.Min(waveMax, waveBase + wavePerDay * DayIndex);
            int spawned = d.SpawnMob(size, null, target, FirePosition);
            if (spawned > 0) Debug.Log($"[L4D] 모닥불 밤 웨이브 {size} (목표 {target.displayName})");
        }

        Survivor NearestToFire(float within)
        {
            Survivor best = null;
            float bestD = within * within;
            Vector3 c = FirePosition;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                float d = (s.Position - c).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = s;
                }
            }
            if (best != null) return best;
            // 기지에 아무도 없으면 가장 가까운 사람
            bestD = float.MaxValue;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                float d = (s.Position - c).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = s;
                }
            }
            return best;
        }

        // 방화범: 모닥불을 노리는 좀비 (생존자가 5m 안에 오면 그 사람에게)
        void SpawnRaiders(int count)
        {
            AIDirector d = AIDirector.I;
            if (d == null || fire == null) return;
            for (int i = 0; i < count; i++)
            {
                if (!SpawnFinder.Find(SpawnZoneKind.Horde, FirePosition, 30f, 55f, 0f, true, out Vector3 p, out SpawnZone _)) continue;
                CommonInfected z = d.SpawnCalm(p);
                if (z == null) continue;
                z.Raid(FirePosition, nightLength + 5f);
                _raiders.Add(z);
            }
            if (count > 0) Debug.Log($"[L4D] 모닥불 방화범 {_raiders.Count}");
        }

        public int RaidersAtFire
        {
            get
            {
                int n = 0;
                Vector3 c = FirePosition;
                foreach (CommonInfected z in CommonInfected.All)
                    if (!z.IsDead && z.Raiding && (z.transform.position - c).sqrMagnitude < raiderRange * raiderRange) n++;
                return n;
            }
        }

        void ServerFire()
        {
            if (fire == null) return;
            fire.ServerSetBurn(Night, RaidersAtFire * raiderDrain);
        }

        // 체온 (0.5초마다): 모닥불 반경 = 회복, 밖 = 낮/밤 감소 (지붕 아래는 덜), 0 이면 얼어 죽는 피해
        void ServerCold(float dt)
        {
            bool night = Night;
            bool freezeTick = false;
            _freezeAcc += dt;
            if (_freezeAcc >= 1f)
            {
                _freezeAcc -= 1f;
                freezeTick = true;
            }
            ulong packed = _net.Value.warm;
            foreach (Survivor s in Survivor.All)
            {
                int slot = s.Slot;
                if (slot < 0 || slot >= 8) continue;
                if (!s.IsAlive)
                {
                    _warm[slot] = 0f;
                    packed = SlotBytes.Set(packed, slot, 0);
                    continue;
                }
                float w = _warm[slot];
                if (InTruce) w = 100f;
                else if (fire != null && fire.Warms(s.Position)) w += fire.WarmRate * dt;
                else w -= (night ? drainNight : drainDay) * (Sheltered(s) ? shelterScale : 1f) * dt;
                w = Mathf.Clamp(w, 0f, 100f);
                _warm[slot] = w;
                packed = SlotBytes.Set(packed, slot, Mathf.RoundToInt(w * 2.55f));
                if (freezeTick && w <= 0.5f && s.SurvivorHealth != null && !Ended)
                    s.SurvivorHealth.TakeDamage(new DamageInfo
                    {
                        amount = freezeDps, type = DamageType.Zone, point = s.ChestPosition, direction = Vector3.down, attackerTeam = Team.Neutral,
                    });
            }
            HoldNet n = _net.Value;
            if (n.warm != packed)
            {
                n.warm = packed;
                _net.Value = n;
            }
        }

        // 머리 위 8m 안에 지붕(환경)이 있나
        static bool Sheltered(Survivor s) =>
            Physics.Raycast(s.HeadPosition, Vector3.up, 8f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);

        // ---------------- Server: rescue ----------------

        void BeginRescue()
        {
            HoldNet n = _net.Value;
            n.state = 2;
            n.rescueAt = Net.Now;
            _net.Value = n;
            NetFx.Toast($"{days}일을 버텼다! 구조 헬기가 온다 — 착륙장(북서)으로! {heliTravel + heliBoardTime:0}초 안에 타라", 6f);
            NetFx.Stinger(Sfx.Bank != null ? Sfx.Bank.stingerHorde : null, 0.9f, true);
            AIDirector d = AIDirector.I;
            if (d != null) d.StartEndlessPanic(null, false);
        }

        void ServerRescue()
        {
            if (_heliDeparted || RescueAge < heliTravel + heliBoardTime) return;
            _heliDeparted = true;
            byte escaped = 0;
            int survivorsAboard = 0;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive || s.IsIncapacitated || !InRescueZone(s.Position)) continue;
                escaped |= (byte)(1 << s.Slot);
                if ((_cult >> s.Slot & 1) == 0) survivorsAboard++;
            }
            HoldNet n = _net.Value;
            n.escaped = escaped;
            _net.Value = n;
            EndMatch(survivorsAboard > 0 ? 1 : AnyCultistAlive() ? 2 : 3, survivorsAboard > 0 ? $"생존자 {survivorsAboard}명이 헬기로 탈출했다" : "헬기에 탄 생존자가 없다");
        }

        public bool InRescueZone(Vector3 p)
        {
            Vector3 d = p - rescueCenter;
            return Mathf.Abs(d.x) <= rescueSize.x * 0.5f && Mathf.Abs(d.z) <= rescueSize.z * 0.5f && d.y > -rescueSize.y * 0.5f && d.y < rescueSize.y * 0.5f;
        }

        bool AnyCultistAlive()
        {
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && (_cult >> s.Slot & 1) != 0) return true;
            return false;
        }

        // ---------------- Server: end ----------------

        void ServerCheckEnd()
        {
            if (_ended || GameFlow.I == null || GameFlow.I.IsGameOver || Survivor.All.Count == 0) return;
            int survivors = 0;
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && (_cult >> s.Slot & 1) == 0) survivors++;
            if (survivors > 0) return;
            bool cultAlive = AnyCultistAlive();
            EndMatch(cultAlive ? 2 : 3, cultAlive ? "생존자가 모두 쓰러졌다" : "모두 쓰러졌다");
        }

        void EndMatch(int winner, string why)
        {
            if (_ended) return;
            _ended = true;
            HoldNet n = _net.Value;
            n.state = 3;
            n.winner = (byte)winner;
            n.reveal = _cult;
            _net.Value = n;
            AIDirector d = AIDirector.I;
            if (d != null) d.StopPanic();
            string title = winner == 1 ? "생존자 승리" : winner == 2 ? "컬티스트 승리" : "아무도 살아남지 못했다";
            NetFx.Toast($"{title} — {why}", 6f);
            NetFx.Stinger(Sfx.Bank != null ? Sfx.Bank.stingerVictory : null, 0.9f, true);
            Debug.Log($"[L4D] 모닥불 끝: {title} ({why}) · {Day}일차");
            PvpMatch.LastResult = $"모닥불 · {mapName} · {title} ({why}, {Day}일차)\n{Board()}";
            if (GameFlow.I != null) GameFlow.I.End(winner == 1);
        }

        string Board()
        {
            var sb = new System.Text.StringBuilder();
            var list = new List<Survivor>(Survivor.All);
            list.Sort((a, b) => a.Slot.CompareTo(b.Slot));
            foreach (Survivor s in list)
            {
                bool cult = (_cult >> s.Slot & 1) != 0;
                string state = Escaped(s.Slot) ? "탈출" : s.IsAlive ? "생존" : "사망";
                sb.Append($"{(cult ? "컬티스트" : "생존자")} · {NameOf(s)} — {state}\n");
            }
            return sb.ToString().TrimEnd();
        }

        // ---------------- Server: deaths (사인) ----------------

        void OnServerDowned(SurvivorHealth health, DamageInfo info)
        {
            var victim = health.GetComponent<Survivor>();
            if (victim == null) return;
            _downCause[victim.Slot] = CauseOf(info);
        }

        void OnServerKilled(SurvivorHealth health, DamageInfo info)
        {
            var victim = health.GetComponent<Survivor>();
            if (victim == null || !_started) return;
            string cause = info.type == DamageType.Bleed && _downCause.TryGetValue(victim.Slot, out string down) ? $"출혈 — {down}" : CauseOf(info);
            string when = $"{Day}일차 {(Night ? "밤" : "낮")}";
            string text = $"{cause} · {when}";
            Deaths[victim.Slot] = text;
            if (IsSpawned && Net.IsOnline) DeathRpc((sbyte)victim.Slot, new FixedString128Bytes(text));
            NetFx.Toast($"{KeyCatalog.With(NameOf(victim), "이", "가")} 쓰러졌다", 3.5f);
        }

        [Rpc(SendTo.NotServer)]
        void DeathRpc(sbyte slot, FixedString128Bytes text) => Deaths[slot] = text.ToString();

        static string CauseOf(in DamageInfo info)
        {
            Survivor killer = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            switch (info.type)
            {
                case DamageType.Bullet:
                case DamageType.Melee:
                    if (killer != null)
                    {
                        string w = PvpFeed.WeaponName(PvpFeed.WeaponCode(killer, info));
                        return info.type == DamageType.Melee ? $"베이고 찍힌 상처 ({w})" : $"총상 ({w}{(info.headshot ? " · 머리" : "")})";
                    }
                    return info.attackerTeam == Team.Human ? "총상 (약탈자)" : "총상";
                case DamageType.Explosion: return killer != null ? $"폭발 ({PvpFeed.WeaponName(PvpFeed.WeaponCode(killer, info))})" : "폭발";
                case DamageType.Fire: return "화상";
                case DamageType.Infected: return "감염자에게 물어뜯김";
                case DamageType.Zone: return "동사 (얼어 죽음)";
                case DamageType.Fall: return "추락";
                case DamageType.Bleed: return "출혈";
                default: return "알 수 없음";
            }
        }

        // ---------------- Server: 공용 고철 · 종 · 제단 ----------------

        public bool ServerUseScrap(int n)
        {
            HoldNet s = _net.Value;
            if (!Auth || s.scrap < n) return false;
            s.scrap = (short)(s.scrap - n);
            _net.Value = s;
            return true;
        }

        public void ServerAddScrap(int n)
        {
            if (!Auth) return;
            HoldNet s = _net.Value;
            s.scrap = (short)Mathf.Clamp(s.scrap + n, 0, 99);
            _net.Value = s;
        }

        public void ServerRingBell(Survivor by)
        {
            if (!Auth) return;
            HoldNet s = _net.Value;
            if (Net.Now - s.bellAt < 12f) return;
            s.bellAt = Net.Now;
            _net.Value = s;
            Vector3 p = bell != null ? bell.transform.position : FirePosition;
            if (Sfx.Bank != null && Sfx.Bank.alarmBell != null) NetFx.Sound(Sfx.Bank.alarmBell, p, 1f, 0.8f);
            NetFx.Toast(by != null ? $"기지의 종이 울렸다! ({NameOf(by)})" : "기지의 종이 울렸다!", 4f);
            Noise.Emit(p, 45f, by);
        }

        // 제단 (홀드가 끝나면, 서버): 컬티스트면 하루에 한 번 젖은 장작 2 + 미끼 투척물. 아니면 아무 일도 (같은 손짓·시간이라 옆에서는 구별이 안 된다)
        public void ServerAltar(Survivor by)
        {
            if (!Auth || by == null) return;
            if ((_cult >> by.Slot & 1) == 0)
            {
                NetFx.ToastTo(by, "기묘한 제단이다… 아무 일도 일어나지 않았다", 3f);
                return;
            }
            if ((_altarUsed >> by.Slot & 1) != 0)
            {
                NetFx.ToastTo(by, "제단: 오늘은 이미 받았다 (아침에 다시)", 3f);
                return;
            }
            _altarUsed |= (byte)(1 << by.Slot);
            int wet = by.Inventory != null ? by.Inventory.ServerAddWood(2, true) : 0;
            ThrowableType lure = Random.value < 0.5f ? ThrowableType.Bile : ThrowableType.PipeBomb;
            bool gave = by.Items != null && by.Items.Give(lure);
            NetFx.ToastTo(by, $"제단의 축복: 젖은 장작 {wet}개{(gave ? $" · {Throwables.Name(lure)}" : "")} — 젖은 장작은 모닥불을 몰래 죽인다", 5f);
        }

        // ---------------- Move / aim (모든 피어 — 쓰는 건 소유자) ----------------

        float MoveScaleOf(Survivor s)
        {
            if (s == null) return 1f;
            int stage = ColdStage(s.Slot);
            float cold = stage == 1 ? 0.93f : stage == 2 ? 0.82f : stage == 3 ? 0.72f : 1f;
            int wood = s.Inventory != null ? s.Inventory.Wood : 0;
            return cold * (1f - 0.05f * wood);
        }

        float AimScaleOf(Survivor s)
        {
            if (s == null) return 1f;
            int stage = ColdStage(s.Slot);
            return stage == 1 ? 1.15f : stage == 2 ? 1.4f : stage == 3 ? 1.65f : 1f;
        }

        // ---------------- Local: 낮밤 조명 · 눈 · 헬기 ----------------

        Light _sun;
        Material _sky, _skyAsset;
        Color _amb0, _amb1, _amb2, _fog0, _sun0, _zen0, _mid0, _sunSky0, _cloud0;
        float _fogDensity0, _sunI0, _stars0;
        bool _local;
        ParticleSystem _snow;
        int _heliLoop;
        Vector3 _heliDock;
        Quaternion _heliRot;

        void StartLocal()
        {
            _local = true;
            _sun = RenderSettings.sun;
            if (_sun != null)
            {
                _sunI0 = _sun.intensity;
                _sun0 = _sun.color;
            }
            _amb0 = RenderSettings.ambientSkyColor;
            _amb1 = RenderSettings.ambientEquatorColor;
            _amb2 = RenderSettings.ambientGroundColor;
            _fog0 = RenderSettings.fogColor;
            _fogDensity0 = RenderSettings.fogDensity;
            _skyAsset = RenderSettings.skybox;
            if (_skyAsset != null)
            {
                _sky = new Material(_skyAsset);
                RenderSettings.skybox = _sky;
                _zen0 = Get(_sky, "_ZenithColor");
                _mid0 = Get(_sky, "_MidColor");
                _sunSky0 = Get(_sky, "_SunColor");
                _cloud0 = Get(_sky, "_CloudColor");
                _stars0 = _sky.HasProperty("_StarAmount") ? _sky.GetFloat("_StarAmount") : 0f;
            }
            if (rescueHeli != null)
            {
                _heliDock = rescueHeli.position;
                _heliRot = rescueHeli.rotation;
                rescueHeli.gameObject.SetActive(false);
            }
            if (snow) BuildSnow();
        }

        static Color Get(Material m, string p) => m.HasProperty(p) ? m.GetColor(p) : Color.black;

        void StopLocal()
        {
            if (!_local) return;
            _local = false;
            if (_sun != null)
            {
                _sun.intensity = _sunI0;
                _sun.color = _sun0;
            }
            RenderSettings.ambientSkyColor = _amb0;
            RenderSettings.ambientEquatorColor = _amb1;
            RenderSettings.ambientGroundColor = _amb2;
            RenderSettings.fogColor = _fog0;
            RenderSettings.fogDensity = _fogDensity0;
            if (_skyAsset != null) RenderSettings.skybox = _skyAsset;
            if (_sky != null) Destroy(_sky);
            if (_heliLoop != 0) Sfx.Stop(_heliLoop, 0.5f);
            _heliLoop = 0;
        }

        static readonly Color NightTint = new Color(0.16f, 0.2f, 0.34f);

        void UpdateLocal()
        {
            float k = NightBlend;
            if (_sun != null)
            {
                _sun.intensity = Mathf.Lerp(_sunI0, _sunI0 * 0.08f, k);
                _sun.color = Color.Lerp(_sun0, new Color(0.55f, 0.65f, 0.95f), k);
            }
            RenderSettings.ambientSkyColor = Color.Lerp(_amb0, _amb0 * NightTint * 1.6f, k);
            RenderSettings.ambientEquatorColor = Color.Lerp(_amb1, _amb1 * NightTint * 1.3f, k);
            RenderSettings.ambientGroundColor = Color.Lerp(_amb2, _amb2 * 0.25f, k);
            RenderSettings.fogColor = Color.Lerp(_fog0, _fog0 * NightTint * 0.9f, k);
            RenderSettings.fogDensity = Mathf.Lerp(_fogDensity0, _fogDensity0 * 1.25f, k);
            if (_sky != null)
            {
                if (_sky.HasProperty("_ZenithColor")) _sky.SetColor("_ZenithColor", Color.Lerp(_zen0, _zen0 * NightTint * 0.5f, k));
                if (_sky.HasProperty("_MidColor")) _sky.SetColor("_MidColor", Color.Lerp(_mid0, _mid0 * NightTint * 0.6f, k));
                if (_sky.HasProperty("_SunColor")) _sky.SetColor("_SunColor", Color.Lerp(_sunSky0, _sunSky0 * 0.05f, k));
                if (_sky.HasProperty("_CloudColor")) _sky.SetColor("_CloudColor", Color.Lerp(_cloud0, _cloud0 * 0.2f, k));
                if (_sky.HasProperty("_StarAmount")) _sky.SetFloat("_StarAmount", Mathf.Lerp(_stars0, 1f, k));
            }
            UpdateSnow();
            UpdateHeli();
        }

        void BuildSnow()
        {
            var go = new GameObject("Snowfall");
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = true;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startLifetime = 7f;
            main.startSpeed = 0f;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.075f);
            main.startColor = new Color(1f, 1f, 1f, 0.85f);
            main.maxParticles = 2500;
            main.gravityModifier = 0f;
            var em = ps.emission;
            em.rateOverTime = 320f;
            var shape = ps.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(40f, 1f, 40f);
            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(-0.6f, 0.9f);
            vel.y = new ParticleSystem.MinMaxCurve(-1.6f, -0.9f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.4f, 0.4f);
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.35f;
            noise.frequency = 0.4f;
            var r = go.GetComponent<ParticleSystemRenderer>();
            GameDatabase db = GameDatabase.I;
            if (db != null && db.particleMaterial != null) r.sharedMaterial = db.particleMaterial;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            _snow = ps;
        }

        void UpdateSnow()
        {
            if (_snow == null) return;
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 p = cam.transform.position;
            _snow.transform.position = new Vector3(p.x, p.y + 9f, p.z) + cam.transform.forward * 8f;
        }

        // 구조 헬기: rescueAt 부터 heliTravel 동안 접근 → 착륙 → 탑승 시간이 끝나면 위로 떠난다 (각 피어, 서버 시각)
        void UpdateHeli()
        {
            if (rescueHeli == null) return;
            float age = RescueAge;
            if (age < 0f)
            {
                if (rescueHeli.gameObject.activeSelf) rescueHeli.gameObject.SetActive(false);
                return;
            }
            if (!rescueHeli.gameObject.activeSelf)
            {
                rescueHeli.gameObject.SetActive(true);
                if (Sfx.Bank != null && Sfx.Bank.heliRotor != null) _heliLoop = Sfx.Loop(Sfx.Bank.heliRotor, rescueHeli, 1f, false, false);
            }
            float leave = heliTravel + heliBoardTime;
            if (age < heliTravel)
            {
                float t = Mathf.SmoothStep(0f, 1f, age / heliTravel);
                rescueHeli.position = Vector3.Lerp(_heliDock + heliApproach, _heliDock, t);
            }
            else if (age < leave) rescueHeli.position = _heliDock;
            else
            {
                float t = Mathf.Clamp01((age - leave) / 10f);
                rescueHeli.position = _heliDock + new Vector3(0f, t * t * 70f, 0f) + rescueHeli.forward * (t * t * 60f);
                if (t >= 1f && _heliLoop != 0)
                {
                    Sfx.Stop(_heliLoop, 1.5f);
                    _heliLoop = 0;
                }
            }
            rescueHeli.rotation = _heliRot;
        }

        // ---------------- Dev ----------------

        public string DevCommand(string arg)
        {
            string[] a = arg.Split(',');
            string cmd = a[0].Trim();
            if (cmd.Length > 0 && !Auth) return "server only";
            HoldNet n = _net.Value;
            switch (cmd)
            {
                case "":
                    return Describe();
                case "role":
                {
                    Survivor s = Find(a.Length > 1 ? a[1] : "");
                    if (s == null) return "no survivor";
                    bool cult = a.Length > 2 && a[2].Trim().StartsWith("c");
                    if (cult) _cult |= (byte)(1 << s.Slot);
                    else _cult &= (byte)~(1 << s.Slot);
                    int count = 0;
                    for (int i = 0; i < 8; i++) count += _cult >> i & 1;
                    n.cultists = (byte)count;
                    _net.Value = n;
                    SendRole(s);
                    return Describe();
                }
                case "skip":
                {
                    // 다음 단계(낮 → 밤 → 다음 날 낮)로
                    n.shift += PhaseLeft + 0.05f;
                    _net.Value = n;
                    return Describe();
                }
                case "day":
                {
                    int d = Mathf.Clamp(int.Parse(a[1].Trim()), 1, days) - 1;
                    n.shift += d * Cycle - Elapsed + 0.05f;
                    _net.Value = n;
                    return Describe();
                }
                case "rescue":
                    n.shift += days * Cycle - Elapsed + 0.05f;
                    _net.Value = n;
                    return Describe();
                case "board":
                    // 구조 중이면 탑승 시간을 바로 끝 (헬기 출발)
                    if (n.state == 2) n.rescueAt = Net.Now - heliTravel - heliBoardTime;
                    _net.Value = n;
                    return Describe();
                case "fuel":
                    if (fire != null) fire.ServerSetFuel(float.Parse(a[1].Trim(), System.Globalization.CultureInfo.InvariantCulture));
                    return Describe();
                case "warm":
                {
                    float w = float.Parse(a[1].Trim(), System.Globalization.CultureInfo.InvariantCulture);
                    Survivor only = a.Length > 2 ? Find(a[2]) : null;
                    foreach (Survivor s in Survivor.All)
                        if (only == null || s == only) _warm[s.Slot] = w;
                    return Describe();
                }
                case "wood":
                {
                    int k = int.Parse(a[1].Trim());
                    bool wet = a.Length > 2 && a[2].Trim() == "wet";
                    Survivor s = Find(a.Length > (wet ? 3 : 2) ? a[wet ? 3 : 2] : "");
                    if (s == null) s = Survivor.Local;
                    if (s != null && s.Inventory != null) s.Inventory.ServerAddWood(k, wet);
                    return Describe();
                }
                case "scrap":
                    ServerAddScrap(int.Parse(a[1].Trim()));
                    return Describe();
                case "bell":
                    ServerRingBell(Survivor.Local);
                    return Describe();
                case "altar":
                {
                    Survivor s = Find(a.Length > 1 ? a[1] : "");
                    ServerAltar(s != null ? s : Survivor.Local);
                    return Describe();
                }
                case "raid":
                    SpawnRaiders(a.Length > 1 ? int.Parse(a[1].Trim()) : 1);
                    return Describe();
                case "bar":
                {
                    var sb = new System.Text.StringBuilder($"hits={Barricade.Hits}");
                    foreach (Barricade b in Barricade.All) sb.Append($" | {b.name} {b.Health:F0}{(b.Broken ? " BROKEN" : "")}");
                    return sb.ToString();
                }
                case "zdbg":
                {
                    var sb = new System.Text.StringBuilder();
                    var list = new List<CommonInfected>(CommonInfected.All);
                    Vector3 c = FirePosition;
                    list.RemoveAll(z => z.IsDead || z.IsCalm);
                    list.Sort((x, y) => (x.transform.position - c).sqrMagnitude.CompareTo((y.transform.position - c).sqrMagnitude));
                    for (int i = 0; i < Mathf.Min(5, list.Count); i++)
                    {
                        CommonInfected z = list[i];
                        Barricade b = Barricade.Nearest(z.transform.position, 3f);
                        sb.Append($" | d={Vector3.Distance(z.transform.position, c):F1} {z.CurrentState} {z.NavDebug} bar={(b != null ? b.name : "-")}");
                    }
                    return sb.ToString();
                }
                case "wave":
                    _nextWave = 0f;
                    ServerNightWave(a.Length > 1 ? int.Parse(a[1].Trim()) : 0);
                    return Describe();
                case "end":
                    EndMatch(a.Length > 1 && a[1].Trim().StartsWith("c") ? 2 : 1, "개발 명령");
                    return Describe();
                default:
                    return "unknown: " + cmd;
            }
        }

        static Survivor Find(string name)
        {
            name = (name ?? "").Trim();
            if (name.Length == 0) return null;
            foreach (Survivor s in Survivor.All)
                if (s.displayName == name) return s;
            return null;
        }

        public string Describe()
        {
            HoldNet n = _net.Value;
            var sb = new System.Text.StringBuilder();
            sb.Append($"state={n.state} day={Day}/{days} {(Night ? "night" : "day")} left={PhaseLeft:F0}s truce={InTruce} winner={n.winner} cultists={n.cultists} scrap={n.scrap} localRole={LocalRole}");
            if (fire != null) sb.Append($" fire={fire.Fuel:F1}(lv{fire.Level}, rate {fire.Rate:F2}, r {fire.WarmRadius:F0}m)");
            int broken = 0;
            float minHp = float.MaxValue;
            foreach (Barricade b in Barricade.All)
            {
                if (b.Broken) broken++;
                minHp = Mathf.Min(minHp, b.Health);
            }
            sb.Append($" barricades={Barricade.All.Count - broken}/{Barricade.All.Count}(min {(Barricade.All.Count > 0 ? minHp : 0f):F0}, hits {Barricade.Hits})");
            sb.Append($" raiders={RaidersAtFire}/{_raiders.Count} rescue={(n.state >= 2 ? $"{RescueAge:F0}s landed={HeliLanded} board={BoardLeft:F0}s" : "-")} escaped={System.Convert.ToString(n.escaped, 2)}");
            foreach (Survivor s in Survivor.All)
            {
                string role = Auth ? ((_cult >> s.Slot & 1) != 0 ? "CULT" : "surv") : RevealedCultist(s.Slot) ? "CULT" : "?";
                sb.Append($" | {s.displayName}{(s.IsBot ? "(봇)" : "")} {role} {(s.IsAlive ? s.IsIncapacitated ? "down" : "alive" : "dead")} warm={Warmth(s.Slot):F0}({ColdNames[ColdStage(s.Slot)]}) wood={(s.Inventory != null ? s.Inventory.Wood : 0)}");
                if (Deaths.TryGetValue(s.Slot, out string d)) sb.Append($" 사인={d}");
            }
            return sb.ToString();
        }
    }
}
