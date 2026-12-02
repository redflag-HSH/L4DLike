using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace L4D
{
    // 커먼 좀비 AI: 배회 → (경계도/소리/피격/소음) → 추적 → 공격, 밀치기/샷건에 경직, 사망 시 물리 쓰러짐.
    // 은신: 시야에 든 생존자는 바로 알아채지 않고 경계도가 찬다 (거리·앉기·정지·스프린트·손전등에 따라). 반쯤 차면 멈춰서 그쪽을 보고,
    //   가득 차면 발견 비명 + 주변 무리(groupAlertRadius)를 깨운다. 움직임 소리(hearRange)는 시야와 무관하게 바로 알아챈다.
    // 미리 깔린 좀비(Placed, 디렉터의 PrePopulate/거점 둥지): 회수되지 않고 홈 주변(homeRadius)만 서성인다.
    // 정찰대 대원(Patrolling, Patrol): 평온할 때 서성이지 않고 정찰대가 계속 옮기는 대열 자리(Home)를 따라 걷는다.
    // 네트워크: AI 는 서버에서만 돈다 (NavMeshAgent 는 클라이언트에서 끈다). 위치/회전은 NetworkTransform(서버 권한),
    //   상태(배회/추적/공격/경직)와 그 시작·끝 시각, 진입 시 낼 소리를 하나의 NetworkVariable 로 복제해 절차 애니메이션과 목소리를 재현한다.
    //   사망은 DeathRpc 로 모두에게 (피 튀김, 머리 날아감, 쓰러지는 소리), 쓰러지는 몸은 서버 물리 → NetworkTransform 으로 동기화.
    // 부위 파괴: 팔/다리 히트박스에 맞은 피해(부위 배율 적용 전 원래 피해)가 쌓여 부위 체력을 넘으면 그 부위가 떨어진다 (서버 판정,
    //   잘린 부위 비트마스크를 NetworkVariable 로 복제 → 각 피어가 숨기고 조각/피를 튀긴다).
    //   다리 하나 = 절뚝(속도 감소), 다리 둘 = 기어오기 / 팔 하나 = 공격이 느려짐, 팔 둘 = 박치기.
    // 오브젝트 풀(InfectedPool): 디스폰되면 파괴하지 않고 꺼 두었다가 PrepareReuse 로 처음 상태(체력·부위·레이어·물리·애니메이션)로 되돌려 다시 쓴다.
    // AI LOD (서버): 가장 가까운 생존자까지 거리 단계(LodNear/LodFar)로 생각·길찾기 간격을 늘리고, 먼 좀비는 NavMeshAgent 회피 계산을 끈다.
    [RequireComponent(typeof(NavMeshAgent))]
    public class CommonInfected : NetBehaviour, IShoveable
    {
        public static readonly List<CommonInfected> All = new List<CommonInfected>();

        public enum State : byte { Idle, Wander, Chase, Attack, Stagger, Dead, Roar, Sleep, Leap } // Roar = 서서 포효 (끝까지 지르면 호드), Sleep = 잠듦, Leap = 링크를 뛰어 건넘 (2026-12-01)
        public enum Vocal : byte { None, Alert, Attack, Stagger, Roar, SleepWarn }

        // 잘린 부위 (비트마스크). 순서 = BodyPart.ArmL.. 와 같은 0~3
        [Flags]
        public enum Limb : byte { None = 0, ArmL = 1, ArmR = 2, LegL = 4, LegR = 8, Arms = ArmL | ArmR, Legs = LegL | LegR }

        // 부위별 본체 체력 피해 배율 (InfectedFactory 가 히트박스에 같은 값을 넣는다). 팔다리 사격은 잘 안 죽는 대신 부위를 뗀다
        public const float LimbDamageScale = 0.4f;
        public const float HeadDamageScale = 4f;

        // 복제 상태 (NGO 코드 생성이 접근할 수 있게 public)
        public struct StateNet : INetworkSerializeByMemcpy
        {
            public State state;
            public Vocal vocal;
            public float start, end; // 서버 시각
        }

        [Header("Movement")]
        public float runSpeed = 6.3f; // 2026-12-01 월드워Z 식으로 빠르게 (5.8 → 6.3, 개체별 ×0.92~1.12 — 생존자 달리기 5.2 · 스프린트 7.6)
        public float wanderSpeed = 1.1f;
        public float turnSpeed = 600f;

        [Header("Perception (경계도)")]
        [Tooltip("서서 걷는 생존자를 알아채는 시야 거리 (앉으면/멈추면/스프린트/손전등 배율)")]
        public float sightRange = 18f;
        public float sightAngle = 110f;
        public float crouchSightScale = 0.55f, stillSightScale = 0.75f, sprintSightScale = 1.3f, flashlightSightScale = 1.35f;
        [Tooltip("시야에 있을 때 경계도가 차는 속도 (/초): x = 시야 끝, y = 바로 앞. 1 이 되면 발견")]
        public Vector2 awarenessRate = new Vector2(0.35f, 3.2f);
        public float awarenessDecay = 0.3f;
        [Tooltip("시야와 무관하게 바로 알아채는 움직임 소리 거리: x 정지, y 앉아 이동, z 걷기/달리기, w 스프린트")]
        public Vector4 hearRange = new Vector4(1.2f, 2.2f, 4.5f, 8f);
        [Tooltip("발견 비명이 깨우는 주변 배회 좀비 반경")]
        public float groupAlertRadius = 10f;
        [Tooltip("미리 깔린 좀비가 서성이는 홈 반경")]
        public float homeRadius = 5f;

        [Header("Roar (포효 → 호드, 2026-12-01)")]
        [Tooltip("스스로 생존자를 알아챈 좀비가 서서 포효하는 시간 — 끝까지 지르면 디렉터가 호드를 부른다 (중간에 죽이거나 밀치면 끊김)")]
        public float roarDuration = 1.8f;

        [Header("Sleep (잠든 좀비, 2026-12-01 — GTFO 식: 경고 인식 = 용서 단계)")]
        [Tooltip("잠든 좀비가 경고 인식하는 움직임 거리 (m): x 앉아 이동, y 걷기·달리기, z 스프린트 (엎드림 = 앉아 이동 ×0.6, 가만히 있으면 0). 벽 너머는 절반")]
        public Vector3 sleepNoticeRange = new Vector3(2.5f, 5f, 8f);
        [Tooltip("경고 인식(용서) 시간: 크게 꿈틀하고 멈춰 선 채 이 시간 안에 또 건드리면 깬다, 가만히 있으면 다시 잠든다")]
        public float sleepWarnTime = 4f;
        [Tooltip("크게 꿈틀하는 동안은 판정하지 않는다 (생존자가 멈출 시간)")]
        public float sleepWarnGrace = 1f; // 사람 반응 ~0.3초 + 달리다 멈추는 ~0.4초
        [Tooltip("경고 인식 중 감지 거리 배율 (더 예민)")]
        public float sleepWarnRangeScale = 1.25f;
        [Tooltip("잠든 좀비가 듣는 소음 반경 배율 (총성·폭발 — Noise.Emit)")]
        public float sleepNoiseScale = 0.5f;

        [Header("Lunge (덮치기, 2026-12-01)")]
        [Tooltip("이 거리 사이에서 확률로 몸을 날려 덮친다 (예비동작 동안 빠르게 붙는다)")]
        public float lungeMinDistance = 2.2f;
        public float lungeMaxDistance = 3.8f;
        public float lungeSpeed = 9f;
        [Range(0f, 1f)] public float lungeChance = 0.55f;
        public Vector2 lungeCooldown = new Vector2(2.5f, 5f);

        [Header("Attack")]
        public float attackRange = 1.25f;
        public float attackHitRange = 1.7f;
        public float attackWindup = 0.3f;
        public float attackRecover = 0.35f;
        public float attackCooldown = 1.1f;
        public float attackDamage = 3f;

        [Header("Stagger")]
        public float staggerTime = 0.9f;
        public float staggerPush = 3.5f;

        [Header("Dismemberment (부위 파괴)")]
        [Tooltip("팔 하나를 떼는 데 드는 원래 피해 (부위 배율 적용 전). 권총/소총 2발, 헌팅 라이플 1발")]
        public float armHealth = 40f;
        public float legHealth = 50f;
        [Tooltip("다리 하나: 이동 속도 배율 (깽깽이로 절뚝)")]
        public float limpSpeedScale = 0.5f;
        [Tooltip("다리 둘: 기어오는 속도 (m/s)")]
        public float crawlSpeed = 1.3f;
        [Tooltip("팔 하나: 공격 예비동작/쿨다운 배율")]
        public float oneArmWindupScale = 1.35f;
        public float oneArmCooldownScale = 1.7f;
        [Tooltip("팔 둘: 박치기 (예비동작에 고개를 젖힌다)")]
        public float headbuttWindup = 0.5f;
        public float headbuttRecover = 0.4f;
        public float headbuttCooldownScale = 1.4f;
        public float headbuttRange = 1.05f;
        [Tooltip("기어오는 좀비: 발목을 할퀴거나 문다")]
        public float crawlAttackRange = 1f;
        public float crawlAttackHitRange = 1.4f;
        public float crawlDamageScale = 0.67f;

        [Header("Chase weave (지그재그로 달려와 조준을 어렵게)")]
        public float weaveSpeed = 1.2f;
        public float weaveMinDistance = 3.5f;

        [Header("Death")]
        public float corpseLifetime = 12f;
        public Collider headCollider;
        [Tooltip("봇 조준점 (몸통 중심)")]
        public Collider torsoCollider;
        public Renderer headRenderer;
        [Tooltip("이 이상 피해의 헤드샷 킬은 머리가 날아간다")]
        public float headGibDamage = 100f;

        readonly NetworkVariable<StateNet> _net = new NetworkVariable<StateNet>(default, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _limbNet = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        // 담즙병에 맞음: 이 서버 시각까지 다른 좀비가 이 좀비를 공격한다 (각 피어: 셔츠가 녹색)
        readonly NetworkVariable<float> _bileNet = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        public State CurrentState => Auth ? _state : _net.Value.state;
        public Survivor Target { get; private set; }
        // 디렉터가 미리 깐 좀비 (서버): 회수 안 함, 홈 주변만 서성임
        [NonSerialized] public bool Placed;
        [NonSerialized] public Vector3 Home;
        // 정찰대 대원 (서버): Home = 대열 자리, PatrolSpeed = 대열이 걷는 속도. 추적 중엔 무시하고 평온해지면 다시 따라간다
        [NonSerialized] public bool Patrolling;
        [NonSerialized] public float PatrolSpeed;
        // 무리 번호 (서버, 0 = 없음): 미리 깔기 무리·거점 둥지·정찰대 — 한 마리가 깨면 같은 무리 전체가 깬다 (섞인 특수 감염자 포함)
        [NonSerialized] public int GroupId;
        // 경계도 0~1 과 그 대상 (서버, 테스트 표시용)
        public float Awareness => _awareness;
        public Survivor Suspect => _suspect;
        public bool IsCalm => CurrentState == State.Idle || CurrentState == State.Wander || CurrentState == State.Sleep;
        public bool IsSleeping => CurrentState == State.Sleep;
        // 경고 인식 중 (잠든 채 생존자를 알아챘지만 잠시 용서하는 동안 — 크게 꿈틀하고 멈춰 섬): 복제된 시작/끝 시각
        public bool SleepWarned => CurrentState == State.Sleep && Net.Now < _net.Value.end;
        // 경고 인식 경과 초 (InfectedVisual — 크게 꿈틀 → 멈춤), 아니면 -1 / 남은 초
        public float SleepWarnElapsed => SleepWarned ? Net.Now - _net.Value.start : -1f;
        public float SleepWarnLeft => SleepWarned ? _net.Value.end - Net.Now : 0f;
        public static int SleepWarnings; // 진단
        public bool IsDead => _dead || CurrentState == State.Dead;
        // 공격 모션 0→1 (InfectedVisual). 길이는 부위 상태에 따라 달라서 복제된 시작/끝 시각으로
        public float AttackPhase => CurrentState == State.Attack
            ? Mathf.Clamp01((Net.Now - _net.Value.start) / Mathf.Max(0.05f, _net.Value.end - _net.Value.start)) : 0f;
        // 링크 건너기 0→1 (InfectedVisual — 뛰어내리기·기어오르기)
        public float LeapPhase => CurrentState == State.Leap
            ? Mathf.Clamp01((Net.Now - _net.Value.start) / Mathf.Max(0.05f, _net.Value.end - _net.Value.start)) : 0f;
        public static int LeapsStarted, Lunges; // 진단
        // 포효 0→1 (InfectedVisual). 복제된 시작/끝 시각으로
        public float RoarPhase => CurrentState == State.Roar
            ? Mathf.Clamp01((Net.Now - _net.Value.start) / Mathf.Max(0.05f, _net.Value.end - _net.Value.start)) : 0f;
        public Limb Severed => (Limb)(Auth ? _limbs : _limbNet.Value);
        public bool IsCrawling => (Severed & Limb.Legs) == Limb.Legs;
        public bool IsLimping => LegsLost == 1;
        public int LegsLost => Count(Severed & Limb.Legs);
        public int ArmsLost => Count(Severed & Limb.Arms);
        public float StaggerAmount => CurrentState == State.Stagger ? Mathf.Clamp01((_net.Value.end - Net.Now) / staggerTime) : 0f;
        public Vector3 Velocity => Auth ? (_agent != null && _agent.enabled ? _agent.velocity : Vector3.zero) : _proxyVelocity;
        public float SpeedFactor { get; set; } = 1f;
        public bool IsBiled => Net.Now < _bileNet.Value;
        // 유인 (파이프 폭탄·담즙병, 서버): 있으면 생존자 대신 그쪽 (담즙병 = 담즙 맞은 좀비를 공격)
        public Lure LureGoal => _lure;
        public CommonInfected LureVictim => _lureVictim;

        public event Action<CommonInfected> Died;
        // 디렉터 긴장도 계산용 (모든 좀비 사망)
        public static event Action<CommonInfected> AnyDied;

        NavMeshAgent _agent;
        Health _health;
        Rigidbody _rb;
        State _state;
        bool _dead;
        float _nextThink, _nextRepath, _nextRetarget, _stateUntil, _nextAttack, _attackStart;
        bool _attackHitDone;
        Vector3 _staggerVelocity;
        float _flinchUntil, _nextVocal;
        Vector3 _proxyVelocity, _lastPos;
        State _shownState;
        float _shownStart;
        byte _limbs, _shownLimbs;
        readonly float[] _limbDamage = new float[4];
        float _attackWindupNow, _attackLengthNow, _speedJitter = 1f, _weavePhase, _weaveFreq = 4f;
        float _awareness, _lastPerceive, _groupAlertAt = -1f, _lookUntil;
        bool _lunging;
        Vector3 _leapFrom, _leapTo;
        float _leapStart, _leapDur, _nextLungeCheck;
        State _leapResume;
        Survivor _suspect, _groupAlertTarget;
        // 인간형 적 목표: 생존자보다 확실히 가까우면 그쪽을 쫓아 때린다 (서버)
        HumanNPC _human;
        Lure _lure;
        CommonInfected _lureVictim;
        // 모닥불 (PVP): 방화범 — 이 좀비만의 유인(모닥불 자리, 생존자가 5m 안에 오면 그 사람에게) / 지금 때리는 바리케이드
        Lure _raid;
        Barricade _barricade;
        public const float RaidBreakDistance = 5f;
        Vector3 _lookAt;
        InfectedVisual _visual;

        static readonly Vector3 VoiceOffset = new Vector3(0f, 1.5f, 0f);

        // 시체 상한 큐: 풀에서 다시 쓰인 개체를 옛 시체로 착각해 치우지 않게 그때의 세대(_life)를 같이 둔다
        static readonly Queue<(CommonInfected z, int life)> Corpses = new Queue<(CommonInfected z, int life)>();
        const int MaxCorpses = 40;

        // ---------------- AI LOD (서버) ----------------
        // 개발용 A/B (DevTools.AiLod). 가까움 < LodNear <= 중간 < LodFar <= 멂
        public static bool LodEnabled = true;
        public const float LodNear = 25f, LodFar = 60f;
        int _lodTier;
        float _nextLod, _nearestSurvivor;
        public int LodTier => _lodTier;
        public float NearestSurvivorDistance => _nearestSurvivor;

        // ---------------- 풀 재사용 ----------------
        bool _awoken;
        int _life; // 풀에서 꺼낼 때마다 +1 (시체 큐가 다른 생애의 개체를 치우지 않게)
        Renderer[] _rends;
        bool[] _rendOn;
        Collider[] _cols;
        bool[] _colOn;
        int _layer;
        bool _rbKinematic, _rbGravity;
        ObstacleAvoidanceType _avoid;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _health = GetComponent<Health>();
            _rb = GetComponent<Rigidbody>();
            _health.Damaged += OnDamaged;
            _health.Died += OnDied;
            _health.ModifyDamage = SleepDamage;
            _agent.updateRotation = false;
            _agent.autoTraverseOffMeshLink = false; // 이동 링크는 직접 뛰어 건넌다 (UpdateLeap)
            _agent.avoidancePriority = Random.Range(30, 70);
            _lastPos = transform.position;
            _visual = GetComponent<InfectedVisual>();
            // 개체마다 조금씩 다른 달리기 속도/지그재그
            _speedJitter = Random.Range(0.92f, 1.12f);
            _weavePhase = Random.Range(0f, 10f);
            _weaveFreq = Random.Range(3.2f, 5f);
            // 풀 재사용 때 되돌릴 처음 상태 (사망·부위 파괴가 바꾸는 것들)
            _rends = GetComponentsInChildren<Renderer>(true);
            _rendOn = new bool[_rends.Length];
            for (int i = 0; i < _rends.Length; i++) _rendOn[i] = _rends[i].enabled;
            _cols = GetComponentsInChildren<Collider>(true);
            _colOn = new bool[_cols.Length];
            for (int i = 0; i < _cols.Length; i++) _colOn[i] = _cols[i].enabled;
            _layer = gameObject.layer;
            if (_rb != null)
            {
                _rbKinematic = _rb.isKinematic;
                _rbGravity = _rb.useGravity;
            }
            _avoid = _agent.obstacleAvoidanceType;
            _awoken = true;
        }

        // 풀에서 다시 꺼낼 때 (각 피어, 아직 꺼진 채 — InfectedPool.Get): 처음 스폰된 것처럼 되돌린다.
        // 서버는 이어서 스폰하므로 NetworkVariable 도 처음 값으로 (스폰 메시지에 실린다), 클라이언트는 스폰 메시지 값을 받는다
        public void PrepareReuse()
        {
            if (!_awoken) return; // 한 번도 깨지 않은 개체는 처음 상태 그대로
            _life++;
            CancelInvoke();
            Died = null;
            _dead = false;
            _state = _shownState = State.Idle;
            Target = null;
            _human = null;
            _lure = null;
            _lureVictim = null;
            _raid = null;
            _barricade = null;
            _suspect = _groupAlertTarget = null;
            Placed = Patrolling = false;
            GroupId = 0;
            Home = transform.position;
            PatrolSpeed = 0f;
            SpeedFactor = 1f;
            float now = Time.time;
            _nextThink = now + Random.Range(0f, 0.5f);
            _nextVocal = now + Random.Range(1f, 8f);
            _nextRepath = _nextRetarget = _stateUntil = _nextAttack = _attackStart = _flinchUntil = _lookUntil = 0f;
            _attackHitDone = false;
            _staggerVelocity = _proxyVelocity = Vector3.zero;
            _lastPos = transform.position;
            _limbs = _shownLimbs = 0;
            Array.Clear(_limbDamage, 0, _limbDamage.Length);
            _awareness = _lastPerceive = 0f;
            _groupAlertAt = -1f;
            _lunging = false;
            _nextLungeCheck = 0f;
            _lodTier = 0;
            _nextLod = _nearestSurvivor = 0f;

            // 쓰러진 몸 → 다시 키네마틱, 레이어·콜라이더·렌더러(잘린 팔다리·날아간 머리)를 처음대로
            if (_rb != null)
            {
                if (!_rb.isKinematic)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }
                _rb.isKinematic = _rbKinematic;
                _rb.useGravity = _rbGravity;
            }
            SetLayerRecursive(gameObject, _layer);
            for (int i = 0; i < _rends.Length; i++)
                if (_rends[i] != null) _rends[i].enabled = _rendOn[i];
            for (int i = 0; i < _cols.Length; i++)
                if (_cols[i] != null) _cols[i].enabled = _colOn[i];
            _agent.obstacleAvoidanceType = _avoid;
            _agent.enabled = Auth; // 클라이언트는 길찾기 없이 복제된 위치만
            if (Auth)
            {
                _net.Value = default;
                _limbNet.Value = 0;
                _bileNet.Value = 0f;
                _health.ResetHealth();
            }
            // 온라인이면 OnNetworkSpawn 이 NetworkObjectId 로 체격·셔츠 색을 다시 정한다
            if (_visual != null) _visual.ResetForReuse(!Net.IsOnline);
        }

        // 테스트용 (DevTools.Pool check): 살아 있는데 처음 상태와 다른 것 (레이어·렌더러·콜라이더·잘린 자리·물리·에이전트)
        public string DebugReuseMismatch()
        {
            if (!_awoken || IsDead) return null;
            var sb = new System.Text.StringBuilder();
            if (gameObject.layer != _layer) sb.Append("layer ");
            for (int i = 0; i < _rends.Length; i++)
                if (_rends[i] != null && _rends[i].enabled != _rendOn[i] && _rends[i].gameObject.activeInHierarchy) { sb.Append("renderer:" + _rends[i].name + " "); break; }
            for (int i = 0; i < _cols.Length; i++)
                if (_cols[i] != null && _cols[i].enabled != _colOn[i] && (_limbs == 0)) { sb.Append("collider:" + _cols[i].name + " "); break; }
            if (_visual != null && _limbs == 0)
                foreach (GameObject s in _visual.stumps)
                    if (s != null && s.activeSelf) { sb.Append("stump "); break; }
            if (_rb != null && _rb.isKinematic != _rbKinematic) sb.Append("rigidbody ");
            if (Auth && !_agent.enabled) sb.Append("agent ");
            return sb.Length == 0 ? null : $"{name}#{_life}: {sb}";
        }

        // 풀로 돌아갈 때 (각 피어): 예약된 시체 정리를 취소하고, 옛 참조(봇 목표 등)가 죽은 것으로 보게
        public void OnReturnToPool()
        {
            if (_state == State.Roar) CancelRoar();
            CancelInvoke();
            _dead = true;
            _life++;
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            All.Clear();
            Corpses.Clear();
            AnyDied = null;
        }

        public override void OnNetworkSpawn()
        {
            // 클라이언트: AI/길찾기 없이 복제된 위치만 따른다
            if (!IsServer && _agent != null) _agent.enabled = false;
            _shownState = _net.Value.state;
            _shownStart = _net.Value.start;
            if (_visual != null) _visual.Init((int)NetworkObjectId);
            // 중간 참가: 이미 잘린 부위는 연출 없이 숨긴다
            _shownLimbs = 0;
            ShowSevered(Vector3.zero, false);
        }

        void Start()
        {
            if (_state == State.Idle) _nextThink = Time.time + Random.Range(0f, 0.5f);
            _nextVocal = Time.time + Random.Range(1f, 8f);
        }

        // 디렉터 호드: 처음부터 추적 상태로 (서버)
        public void BeginChase(Survivor target)
        {
            if (IsDead) return;
            Target = target;
            SetState(State.Chase, IsCalm && Random.value < 0.3f ? Vocal.Alert : Vocal.None);
        }

        // propagate = 발견 비명으로 주변 무리를 깨운다 (무리 경보로 깨어난 좀비는 다시 퍼뜨리지 않음 → 맵 전체로 번지지 않게)
        // 스스로 알아챈 좀비(propagate)는 디렉터가 허락하면 서서 포효한다 — 끝까지 지르면 호드 (한 번에 하나·쿨다운, AIDirector.RequestRoar)
        public void Alert(Survivor source, bool propagate = true)
        {
            if (IsDead) return;
            if (source != null) Target = source;
            if (!IsCalm) return;
            _awareness = 0f;
            if (Target == null) Target = Survivor.Nearest(transform.position);
            if (propagate && Auth && Target != null && AIDirector.I != null && AIDirector.I.RequestRoar(this))
                SetState(State.Roar, Vocal.Roar, roarDuration);
            else
                SetState(State.Chase, Vocal.Alert); // 발견 비명
            if (propagate) AlertGroup(Target);
        }

        // 잠든 좀비에게 근접 공격: 깨기 전에 조용히 죽는다 (Health.ModifyDamage — 무리를 깨우지 않음, GTFO 식 은신 처치)
        float SleepDamage(DamageInfo info) =>
            _state == State.Sleep && info.type == DamageType.Melee ? Mathf.Max(info.amount, _health.Current + 1f) : info.amount;

        // 재운다 (서버, 디렉터 미리 깔기·거점 둥지): 서서 고개를 떨군 채 꿈틀거린다 — 근처에서 움직이면 경고 인식(용서), 그때 또 움직이면 깬다. 큰 소음·피격이면 바로 깬다 (근접 공격이면 조용히 죽는다)
        public void SetSleeping()
        {
            if (!Auth || IsDead || !IsCalm) return;
            _awareness = 0f;
            _suspect = null;
            SetState(State.Sleep);
            _nextThink = Time.time + Random.Range(0.5f, 1.5f);
        }

        // 잠든 좀비를 건드림 (서버 — 근처 움직임·중간 소음): 처음이면 경고 인식(크게 꿈틀 → sleepWarnTime 동안 멈춰 섬 = 용서),
        // 경고 중(크게 꿈틀하는 sleepWarnGrace 뒤)에 또 건드리면 깬다 → 포효·무리 경보
        public void Disturb(Survivor s)
        {
            if (!Auth || IsDead || !IsSleeping) return;
            if (SleepWarned)
            {
                if (Net.Now - _net.Value.start >= sleepWarnGrace) Alert(s != null ? s : Survivor.Nearest(transform.position));
                return;
            }
            _suspect = s;
            SleepWarnings++;
            SetState(State.Sleep, Vocal.SleepWarn, sleepWarnTime);
        }

        // 같은 무리가 깨울 때 (특수 감염자 → 커먼): delay 초 뒤 추적, 포효·전파 없음
        public void WakeFromGroup(Survivor source, float delay)
        {
            if (IsDead || !IsCalm) return;
            ScheduleAlert(source, delay);
        }

        // 인간형 적의 총성/공격 (서버)
        public void AlertTo(HumanNPC human)
        {
            if (IsDead || human == null) return;
            _human = human;
            if (!IsCalm) return;
            _awareness = 0f;
            SetState(State.Chase, Vocal.Alert);
        }

        public HumanNPC HumanTarget => _human;
        bool LureActive => _lure != null && _lure.Alive;
        bool VictimAlive => _lureVictim != null && !_lureVictim.IsDead && _lureVictim.IsBiled;
        bool HasGoal => LureActive || (_human != null && _human.IsAlive) || Target != null;
        Vector3 GoalPosition => LureActive ? (VictimAlive ? _lureVictim.transform.position : _lure.Position)
            : _human != null && _human.IsAlive ? _human.Position : Target.Position;

        // 서버: 담즙병 (seconds 동안 다른 좀비의 표적)
        public void SetBiled(float seconds)
        {
            if (!Auth || IsDead) return;
            _bileNet.Value = Net.Now + seconds;
        }

        // 모닥불 방화범 (서버): seconds 동안 그 자리로 달려가 머문다 (생존자가 RaidBreakDistance 안에 오면 그 사람을 공격) — Holdout 이 모닥불 연료를 깎는다
        public void Raid(Vector3 point, float seconds)
        {
            if (!Auth || IsDead) return;
            _raid = Lure.Add(ThrowableType.PipeBomb, point, null, 9999f, seconds);
            Lure.Active.Remove(_raid); // 다른 좀비는 끌지 않는다
            FollowLure(_raid);
            _awareness = 0f;
            SetState(State.Chase, Vocal.Alert);
        }

        bool SurvivorWithin(float r)
        {
            Survivor s = Survivor.Nearest(transform.position);
            return s != null && (s.Position - transform.position).sqrMagnitude < r * r;
        }

        // 진단: 길 상태 (Holdout zdbg)
        public string NavDebug => _agent == null || !_agent.enabled ? "no agent" :
            $"{_agent.pathStatus} has={_agent.hasPath} pend={_agent.pathPending} rem={_agent.remainingDistance:F1} vel={_agent.velocity.magnitude:F1} next={_nextAttack - Time.time:F1}";

        // 지금 방화 중 (모닥불로 가거나 붙어 있음)
        public bool Raiding => _raid != null && _raid.Alive && _lure == _raid;

        // 유인을 따라간다 (서버). 담즙병이면 반경 안의 담즙 맞은 좀비 중 가장 가까운 것을 표적으로
        void FollowLure(Lure l)
        {
            _lure = l;
            _lureVictim = null;
            if (l.kind != ThrowableType.Bile) return;
            float best = l.radius * l.radius;
            Vector3 p = transform.position;
            foreach (CommonInfected z in All)
            {
                if (z == this || z.IsDead || !z.IsBiled) continue;
                float d = (z.transform.position - p).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    _lureVictim = z;
                }
            }
        }

        // 발견 비명이 깨우는 것: 같은 무리(GroupId) 전체 + 무리 없는 근처(10m) 좀비 + 같은 무리 특수 감염자 (한 번만 — 깨어난 쪽은 다시 퍼뜨리지 않음)
        void AlertGroup(Survivor source)
        {
            float r2 = groupAlertRadius * groupAlertRadius;
            foreach (CommonInfected z in All)
            {
                if (z == this || !z.IsCalm || z.IsDead) continue;
                bool sameGroup = GroupId != 0 && z.GroupId == GroupId;
                if (sameGroup || (z.transform.position - transform.position).sqrMagnitude < r2)
                    z.ScheduleAlert(source, Random.Range(0.15f, sameGroup ? 0.9f : 0.7f));
            }
            if (GroupId != 0)
                foreach (SpecialInfected sp in SpecialInfected.All)
                    if (sp != null && sp.GroupId == GroupId) sp.Alert(source);
        }

        void ScheduleAlert(Survivor source, float delay)
        {
            float at = Time.time + delay;
            if (_groupAlertAt > 0f && _groupAlertAt <= at) return;
            _groupAlertAt = at;
            _groupAlertTarget = source;
        }

        // 목소리: 머리 위치를 따라가고, 다음 자동 발성을 hold 초 미룬다 (모든 피어에서 각자)
        void PlayVocal(SoundDef def, float hold)
        {
            Sfx.PlayAttached(def, transform, VoiceOffset);
            _nextVocal = Time.time + hold + Random.Range(0.5f, 1.5f);
        }

        void PlayStateVocal(Vocal v)
        {
            switch (v)
            {
                case Vocal.Alert: PlayVocal(Sfx.Bank.zombieAlert, 1.5f); break;
                case Vocal.Attack: PlayVocal(Sfx.Bank.zombieAttack, 0.6f); break;
                case Vocal.Stagger: PlayVocal(Sfx.Bank.zombieStagger, 0.8f); break;
                case Vocal.Roar: PlayVocal(Sfx.Bank.zombieRoar != null ? Sfx.Bank.zombieRoar : Sfx.Bank.zombieAlert, 2.2f); break;
                case Vocal.SleepWarn: PlayVocal(Sfx.Bank.zombieSleepWarn != null ? Sfx.Bank.zombieSleepWarn : Sfx.Bank.zombieGroan, 1f); break;
            }
        }

        // 배회 중엔 가끔 신음, 추적 중엔 거친 숨소리/으르렁 (각 피어가 따로 굴린다)
        void UpdateVocal(float now)
        {
            if (CurrentState == State.Sleep)
            {
                // 잠든 좀비는 조용하다 (경고 인식 때만 짧게 그르렁 — Vocal.SleepWarn)
                _nextVocal = now + Random.Range(2f, 6f);
                return;
            }
            if (now < _nextVocal) return;
            bool calm = IsCalm;
            _nextVocal = now + (calm ? Random.Range(4f, 10f) : Random.Range(1.3f, 3f));
            Sfx.PlayAttached(calm ? Sfx.Bank.zombieGroan : Sfx.Bank.zombieSnarl, transform, VoiceOffset);
        }

        void SetState(State s, Vocal vocal = Vocal.None, float duration = 0f)
        {
            _state = s;
            float now = Net.Now;
            if (Auth) _net.Value = new StateNet { state = s, vocal = vocal, start = now, end = now + duration };
            _shownState = s;
            PlayStateVocal(vocal);
            if (!_agent.enabled || !_agent.isOnNavMesh) return;
            switch (s)
            {
                case State.Chase:
                    _agent.isStopped = false;
                    _agent.speed = ChaseSpeed;
                    _nextRepath = 0f;
                    break;
                case State.Wander:
                    _agent.isStopped = false;
                    _agent.speed = wanderSpeed * (IsCrawling ? 0.6f : IsLimping ? 0.75f : 1f);
                    break;
                case State.Idle:
                case State.Attack:
                case State.Stagger:
                case State.Roar:
                case State.Sleep:
                    _agent.isStopped = true;
                    break;
            }
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_UpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.CommonInfected.Update");
        void Update() { using (s_UpdateMarker.Auto()) UpdateBody(); }

        void UpdateBody()
        {
            if (!Auth)
            {
                UpdateProxy();
                return;
            }
            if (IsDead || !_agent.isOnNavMesh) return;
            float now = Time.time;
            UpdateLod(now);
            // 이동 링크(InfectedLinks)에 닿으면 뛰어내리거나 기어오른다
            if (_state != State.Leap && (_state == State.Chase || _state == State.Wander) && _agent.isOnOffMeshLink) BeginLeap(now);

            switch (_state)
            {
                case State.Idle:
                case State.Wander:
                    UpdateCalm(now);
                    break;
                case State.Chase:
                    UpdateChase(now);
                    break;
                case State.Attack:
                    UpdateAttack(now);
                    break;
                case State.Stagger:
                    UpdateStagger(now);
                    break;
                case State.Roar:
                    UpdateRoar();
                    break;
                case State.Sleep:
                    UpdateSleep(now);
                    break;
                case State.Leap:
                    UpdateLeap(now);
                    break;
            }
            UpdateFacing();
            KeepOffSurvivors();
            UpdateVocal(now);
        }

        // 클라이언트: 상태가 바뀌면 그 상태의 목소리, 보간된 위치로 속도 역산
        void UpdateProxy()
        {
            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                Vector3 p = transform.position;
                Vector3 v = (p - _lastPos) / dt;
                _lastPos = p;
                if (v.sqrMagnitude > 400f) v = Vector3.zero;
                _proxyVelocity = Vector3.Lerp(_proxyVelocity, v, 1f - Mathf.Exp(-12f * dt));
            }
            if (_limbNet.Value != _shownLimbs) ShowSevered(Vector3.zero, true);
            if (IsDead) return;
            StateNet n = _net.Value;
            if (n.state != _shownState || n.start != _shownStart)
            {
                _shownState = n.state;
                _shownStart = n.start;
                PlayStateVocal(n.vocal);
            }
            UpdateVocal(Time.time);
        }

        // 가장 가까운 생존자 거리 → LOD 단계 (0.4~0.6초마다). 단계가 바뀔 때만 에이전트 설정을 바꾼다
        void UpdateLod(float now)
        {
            if (now < _nextLod) return;
            _nextLod = now + Random.Range(0.4f, 0.6f);
            float best = float.MaxValue;
            Vector3 p = transform.position;
            foreach (Survivor s in Survivor.All)
            {
                if (s == null || !s.IsAlive) continue;
                float d = (s.Position - p).sqrMagnitude;
                if (d < best) best = d;
            }
            _nearestSurvivor = best == float.MaxValue ? 999f : Mathf.Sqrt(best);
            int tier = !LodEnabled ? 0 : _nearestSurvivor < LodNear ? 0 : _nearestSurvivor < LodFar ? 1 : 2;
            if (tier == _lodTier) return;
            _lodTier = tier;
            // 멀리 있는 무리는 서로 비켜 가는 계산을 끈다 (안개 너머라 보이지 않고, 다가오면 다시 켠다)
            _agent.obstacleAvoidanceType = tier == 2 ? ObstacleAvoidanceType.NoObstacleAvoidance : _avoid;
        }

        // 단계별 간격: 평온할 때 생각(지각·서성임) / 추적할 때 길 다시 찾기 / 목표 다시 고르기
        float ThinkInterval => _lodTier == 0 ? Random.Range(0.25f, 0.45f) : _lodTier == 1 ? Random.Range(0.6f, 0.9f) : Random.Range(1.2f, 1.8f);
        float RepathInterval => _lodTier == 0 ? Random.Range(0.25f, 0.4f) : _lodTier == 1 ? Random.Range(0.5f, 0.8f) : Random.Range(0.9f, 1.3f);
        float RetargetInterval => _lodTier == 0 ? Random.Range(0.8f, 1.4f) : Random.Range(1.5f, 2.5f);

        // 뒤에서 미는 에이전트 때문에 생존자 몸 안으로 파고들지 않게
        void KeepOffSurvivors()
        {
            if (_state == State.Idle || _state == State.Wander || _state == State.Sleep || _state == State.Leap) return;
            const float minDistance = 0.7f;
            foreach (Survivor s in Survivor.All)
            {
                Vector3 d = transform.position - s.Position;
                d.y = 0f;
                float m = d.magnitude;
                if (m >= minDistance || m < 0.001f || Mathf.Abs(transform.position.y - s.Position.y) > 1.5f) continue;
                _agent.Move(d / m * ((minDistance - m) * Mathf.Min(1f, 12f * Time.deltaTime)));
            }
        }

        void UpdateCalm(float now)
        {
            if (_groupAlertAt > 0f && now >= _groupAlertAt)
            {
                _groupAlertAt = -1f;
                Alert(_groupAlertTarget != null && _groupAlertTarget.IsAlive ? _groupAlertTarget : Survivor.Nearest(transform.position), false);
                return;
            }
            if (now < _nextThink) return;
            float dt = _lastPerceive > 0f ? Mathf.Min(now - _lastPerceive, 2f) : 0.3f;
            _lastPerceive = now;
            _nextThink = now + ThinkInterval;

            // 유인 (파이프 폭탄 삐삐 소리·담즙병): 평온해도 그쪽으로 달려간다
            Lure lure = Lure.Active.Count > 0 ? Lure.Find(transform.position) : null;
            if (lure != null)
            {
                FollowLure(lure);
                _awareness = 0f;
                SetState(State.Chase, Vocal.Alert);
                return;
            }

            Survivor seen = Perceive(dt);
            if (seen != null)
            {
                Alert(seen);
                return;
            }
            HumanNPC near = HumanNPC.Nearest(transform.position, 7f);
            if (near != null && PhysicsUtil.CanSee(transform.position + Vector3.up * 1.6f, near.ChestPosition))
            {
                AlertTo(near);
                return;
            }
            // 수상함: 멈춰서 그쪽을 본다 (은신 플레이의 신호)
            if (_awareness > 0.4f && _suspect != null)
            {
                if (_state == State.Wander) SetState(State.Idle);
                _lookAt = _suspect.Position;
                _lookUntil = now + 0.8f;
                return;
            }
            if (Patrolling)
            {
                FollowPatrol();
                return;
            }

            if (_state == State.Idle && Random.value < (Placed ? 0.05f : 0.08f))
            {
                // 미리 깔린 좀비는 홈 주변에서만 (추적 후에도 서서히 돌아온다)
                Vector2 o = Random.insideUnitCircle * (Placed ? homeRadius : 5f);
                Vector3 p = (Placed ? Home : transform.position) + new Vector3(o.x, 0f, o.y);
                if (NavMesh.SamplePosition(p, out NavMeshHit hit, 2f, NavMesh.AllAreas))
                {
                    SetState(State.Wander);
                    _agent.SetDestination(hit.position);
                }
            }
            else if (_state == State.Wander && !_agent.pathPending && _agent.remainingDistance < 0.5f)
                SetState(State.Idle);
        }

        // 잠듦 (서버): 시야는 없다. 근처에서 움직이는 생존자가 있으면 경고 인식(크게 꿈틀 → 멈춰 섬) → 그동안 또 움직이면 깬다 → 포효 + 무리 경보,
        // 가만히 있으면 sleepWarnTime 뒤 용서하고 다시 잠든다 (꿈틀거림). 가만히 서 있는 생존자는 바로 옆이어도 안전. 같은 층(높이 차 2.5m 안)만
        void UpdateSleep(float now)
        {
            if (_groupAlertAt > 0f && now >= _groupAlertAt)
            {
                _groupAlertAt = -1f;
                Alert(_groupAlertTarget != null && _groupAlertTarget.IsAlive ? _groupAlertTarget : Survivor.Nearest(transform.position), false);
                return;
            }
            if (now < _nextThink) return;
            _nextThink = now + (_nearestSurvivor < 12f ? 0.15f : 0.6f);
            bool warned = SleepWarned;
            if (!warned && _net.Value.end > _net.Value.start) SetState(State.Sleep); // 용서: 다시 잠든다
            if (warned && Net.Now - _net.Value.start < sleepWarnGrace) return;       // 크게 꿈틀하는 동안 (멈출 시간)
            if (_nearestSurvivor > 12f) return;
            Survivor w = SleepDisturbedBy(warned ? sleepWarnRangeScale : 1f);
            if (w != null) Disturb(w);
        }

        Survivor SleepDisturbedBy(float scale)
        {
            Vector3 p = transform.position, head = p + Vector3.up * 1.4f;
            foreach (Survivor s in Survivor.All)
            {
                if (s == null || !s.IsAlive) continue;
                Vector3 d = s.Position - p;
                if (Mathf.Abs(d.y) > 2.5f) continue;
                float dist = d.magnitude;
                if (dist > sleepNoticeRange.z * scale + 0.5f) continue;
                SurvivorMotor m = s.Motor;
                if (m == null || m.PlanarVelocity.magnitude < 0.3f) continue; // 가만히 있으면 안전
                bool prone = m.IsProne, crouch = m.IsCrouching || prone, sprint = m.IsSprinting;
                float r = (sprint ? sleepNoticeRange.z : crouch ? sleepNoticeRange.x : sleepNoticeRange.y) * scale * (prone ? 0.6f : 1f);
                if (dist >= r) continue;
                if (dist > r * 0.5f && !PhysicsUtil.HasLineOfSight(head, s.ChestPosition)) continue; // 벽 너머는 절반 거리
                return s;
            }
            return null;
        }

        // 정찰대 대원: 대열 자리(Home)로 계속 걷는다. 처지면 조금 서둘러 따라잡는다 (자리에 닿으면 에이전트가 멈춤)
        void FollowPatrol()
        {
            Vector3 d = Home - transform.position;
            d.y = 0f;
            float m = d.magnitude;
            if (_state != State.Wander) SetState(State.Wander);
            float limb = IsCrawling ? 0.6f : IsLimping ? 0.75f : 1f;
            // 자리 근처에선 대열과 같은 속도 (더 빠르면 닿아서 섰다 가기를 반복한다)
            _agent.speed = (PatrolSpeed > 0f ? PatrolSpeed : wanderSpeed) * limb * (m > 3f ? 1.6f : m > 1f ? 1.2f : 1f);
            if ((_agent.destination - Home).sqrMagnitude > 0.04f || !_agent.hasPath) _agent.SetDestination(Home);
        }

        // 경계도 갱신. 발견한 생존자를 돌려준다 (움직임 소리 거리 안이면 즉시, 시야면 경계도가 1 이 될 때)
        Survivor Perceive(float dt)
        {
            Vector3 eye = transform.position + Vector3.up * 1.6f;
            var p = new InfectedSenses.Params
            {
                sightRange = sightRange, sightAngle = sightAngle, hearScale = 1f, hearRange = hearRange, awarenessRate = awarenessRate,
                crouchScale = crouchSightScale, stillScale = stillSightScale, sprintScale = sprintSightScale, flashlightScale = flashlightSightScale,
                touchRange = InfectedSenses.TouchRange,
            };
            InfectedSenses.Scan(eye, transform.forward, p, out Survivor heard, out Survivor best, out float bestRate);
            if (heard != null) return heard;
            if (best != null)
            {
                _suspect = best;
                _awareness += bestRate * dt;
            }
            else _awareness = Mathf.Max(0f, _awareness - awarenessDecay * dt);
            if (_awareness >= 1f) return _suspect;
            if (_awareness <= 0f) _suspect = null;
            return null;
        }

        void UpdateChase(float now)
        {
            if (_lure != null && !_lure.Alive) _lure = null;
            if (now >= _nextRetarget || (Target == null && _lure == null) || (Target != null && !Target.IsAlive))
            {
                _nextRetarget = now + RetargetInterval;
                // 유인이 있으면 생존자보다 우선
                Lure lure = Lure.Active.Count > 0 ? Lure.Find(transform.position) : null;
                if (lure != null) FollowLure(lure);
                else if (_raid != null && _raid.Alive && !SurvivorWithin(RaidBreakDistance)) FollowLure(_raid); // 방화범: 생존자가 붙기 전까진 모닥불로
                else
                {
                    _lure = null;
                    _lureVictim = null;
                    if (_raid != null && !_raid.Alive) _raid = null;
                }
                // 담즙 맞은 생존자가 근처에 있으면 무조건 그쪽
                Survivor biled = Survivor.NearestBiled(transform.position, 40f);
                Survivor nearest = biled != null ? biled : Survivor.Nearest(transform.position);
                // 현재 타깃보다 확실히 가까운 생존자가 있으면 바꾼다
                if (biled != null || (nearest != null && (Target == null || !Target.IsAlive ||
                    (nearest.Position - transform.position).sqrMagnitude < (Target.Position - transform.position).sqrMagnitude * 0.6f)))
                    Target = nearest;
                // 인간형 적: 생존자보다 확실히 가까우면 (담즙 맞은 생존자가 있으면 그쪽이 우선)
                HumanNPC h = biled != null ? null : HumanNPC.Nearest(transform.position, 18f);
                float sd = Target != null && Target.IsAlive ? (Target.Position - transform.position).sqrMagnitude : float.MaxValue;
                if (h != null && (h.Position - transform.position).sqrMagnitude < sd * 0.7f) _human = h;
                else if (Target != null && Target.IsAlive) _human = null;
            }
            if (_human != null && !_human.IsAlive) _human = null;
            if (!HasGoal)
            {
                SetState(State.Idle);
                return;
            }

            _agent.speed = ChaseSpeed * (now < _flinchUntil ? 0.4f : 1f);
            if (now >= _nextRepath)
            {
                _nextRepath = now + RepathInterval;
                _agent.SetDestination(GoalPosition);
            }

            Vector3 to = GoalPosition - transform.position;
            float flat = new Vector2(to.x, to.z).magnitude;
            // 멀리서는 좌우로 흔들리며 달려온다 (기어오는 좀비는 그대로)
            if (flat > weaveMinDistance && !IsCrawling && _agent.hasPath)
            {
                float weave = Mathf.Sin(now * _weaveFreq + _weavePhase) * weaveSpeed * (IsLimping ? 0.4f : 1f);
                _agent.Move(transform.right * (weave * Time.deltaTime));
            }
            bool lureOnly = LureActive && !VictimAlive; // 파이프 폭탄·담즙 자리: 몰려들기만 한다
            // 모닥불 바리케이드: 길이 막혀(부분 경로) 끝에 닿았으면 앞의 바리케이드를 부수고 들어간다
            // (길을 자주 다시 계산해 pathPending 이 늘 참이므로 기다리지 않는다 — 부분 경로 + 거의 멈춤 / 끝에 닿음)
            if (!lureOnly && Barricade.All.Count > 0 && now >= _nextAttack &&
                _agent.pathStatus == UnityEngine.AI.NavMeshPathStatus.PathPartial &&
                (!_agent.hasPath || _agent.remainingDistance < 1.6f || _agent.velocity.sqrMagnitude < 0.5f))
            {
                Barricade b = Barricade.Nearest(transform.position, 2.4f);
                if (b != null)
                {
                    StartAttack(now, false);
                    _barricade = b;
                    return;
                }
            }
            // 덮치기: 2.2~3.8m 에서 확률로 몸을 날린다 (예비동작 동안 빠르게 붙어 그대로 친다)
            if (!lureOnly && !IsCrawling && !IsLimping && Target != null && _human == null && flat >= lungeMinDistance && flat <= lungeMaxDistance &&
                Mathf.Abs(to.y) < 1.2f && now >= _nextAttack && now >= _nextLungeCheck)
            {
                _nextLungeCheck = now + Random.Range(lungeCooldown.x, lungeCooldown.y);
                if (Random.value < lungeChance && PhysicsUtil.HasLineOfSight(transform.position + Vector3.up, GoalPosition + Vector3.up))
                {
                    StartAttack(now, true);
                    return;
                }
            }
            if (!lureOnly && flat <= AttackRange && Mathf.Abs(to.y) < 2.1f && now >= _nextAttack) StartAttack(now, false);
        }

        void StartAttack(float now, bool lunge)
        {
            _barricade = null;
            _attackStart = now;
            _attackHitDone = false;
            _lunging = lunge;
            if (lunge) Lunges++;
            // 시작할 때의 부위 상태로 길이를 고정 (도중에 팔이 잘려도 박자가 꼬이지 않게)
            _attackWindupNow = lunge ? Mathf.Max(AttackWindup, 0.34f) : AttackWindup;
            _attackLengthNow = _attackWindupNow + (ArmsLost >= 2 ? headbuttRecover : attackRecover);
            SetState(State.Attack, Vocal.Attack, _attackLengthNow);
        }

        float ChaseSpeed => IsCrawling ? crawlSpeed * SpeedFactor : runSpeed * SpeedFactor * _speedJitter * (IsLimping ? limpSpeedScale : 1f);
        float AttackRange => IsCrawling ? crawlAttackRange : ArmsLost >= 2 ? headbuttRange : attackRange;
        float AttackWindup => ArmsLost >= 2 ? headbuttWindup : IsCrawling ? attackWindup * 1.3f : ArmsLost == 1 ? attackWindup * oneArmWindupScale : attackWindup;
        float AttackCooldownScale => ArmsLost >= 2 ? headbuttCooldownScale : ArmsLost == 1 ? oneArmCooldownScale : 1f;

        void UpdateAttack(float now)
        {
            float t = now - _attackStart;
            // 덮치기: 예비동작 동안 목표 쪽으로 빠르게 붙는다 (0.85m 앞에서 멈춤)
            if (_lunging && !_attackHitDone && HasGoal)
            {
                Vector3 d = GoalPosition - transform.position;
                d.y = 0f;
                float m = d.magnitude;
                if (m > 0.85f) _agent.Move(d / m * Mathf.Min(lungeSpeed * Time.deltaTime, m - 0.85f));
            }
            if (!_attackHitDone && t >= _attackWindupNow)
            {
                _attackHitDone = true;
                float hitRange = IsCrawling ? crawlAttackHitRange : attackHitRange;
                Vector3 rel = HasGoal ? GoalPosition - transform.position : Vector3.zero;
                bool inReach = new Vector2(rel.x, rel.z).magnitude <= hitRange && Mathf.Abs(rel.y) <= 2.1f;
                if (_barricade != null)
                {
                    // 바리케이드 (모닥불)
                    if (!_barricade.Broken && (_barricade.Closest(transform.position) - transform.position).sqrMagnitude < 2.6f * 2.6f)
                        _barricade.ServerDamage(attackDamage * 3f);
                    _barricade = null;
                }
                else if (LureActive && VictimAlive)
                {
                    // 담즙 맞은 좀비를 공격
                    if (inReach && _lureVictim.TryGetComponent(out Health vh))
                        vh.TakeDamage(new DamageInfo
                        {
                            amount = attackDamage * 4f, type = DamageType.Infected, point = _lureVictim.transform.position + Vector3.up * 1.2f,
                            direction = rel.normalized, attacker = gameObject, attackerTeam = Team.Infected,
                        });
                }
                else if (_human != null && _human.IsAlive && inReach && _human.Health != null)
                {
                    _human.Health.TakeDamage(new DamageInfo
                    {
                        amount = attackDamage * 2f * (IsCrawling ? crawlDamageScale : 1f), type = DamageType.Infected, point = _human.ChestPosition,
                        direction = rel.normalized, attacker = gameObject, attackerTeam = Team.Infected,
                    });
                }
                else if (Target != null && Target.IsAlive && inReach && Target.Health != null)
                {
                    Vector3 dir = (Target.Position - transform.position).normalized;
                    Target.Health.TakeDamage(new DamageInfo
                    {
                        amount = attackDamage * (IsCrawling ? crawlDamageScale : 1f), type = DamageType.Infected, point = Target.ChestPosition, direction = dir,
                        attacker = gameObject, attackerTeam = Team.Infected,
                    });
                }
            }
            if (t >= _attackLengthNow)
            {
                _lunging = false;
                _nextAttack = now + attackCooldown * AttackCooldownScale + Random.Range(0f, 0.3f);
                SetState(State.Chase);
            }
        }

        // ---------------- 이동 링크 (뛰어내리기·기어오르기, 서버) ----------------

        // 링크 시작에 닿음: 높이에 따라 길이를 정하고 Leap 으로 (모든 피어가 복제된 시작/끝 시각으로 같은 자세, 위치는 NetworkTransform)
        void BeginLeap(float now)
        {
            OffMeshLinkData link = _agent.currentOffMeshLinkData;
            _leapFrom = transform.position;
            _leapTo = link.endPos;
            float dy = _leapTo.y - _leapFrom.y;
            Vector3 flat = _leapTo - _leapFrom;
            flat.y = 0f;
            _leapDur = Mathf.Clamp((dy > 0.3f ? 0.5f + 0.28f * dy : 0.32f + 0.11f * -dy) + 0.06f * flat.magnitude, 0.32f, 1.5f);
            if (IsCrawling) _leapDur *= 1.6f;
            else if (IsLimping) _leapDur *= 1.25f;
            _leapResume = _state;
            _leapStart = Net.Now; // 자세(LeapPhase)와 같은 시계 — 느린 시간에서도 몸과 자세가 맞게
            LeapsStarted++;
            SetState(State.Leap, Vocal.None, _leapDur);
        }

        void UpdateLeap(float now)
        {
            State resume = _leapResume == State.Wander ? State.Wander : State.Chase;
            if (!_agent.isOnOffMeshLink)
            {
                SetState(resume);
                return;
            }
            float t = Mathf.Clamp01((Net.Now - _leapStart) / _leapDur);
            float dy = _leapTo.y - _leapFrom.y;
            // 오를 땐 먼저 올라가고 나중에 앞으로, 내릴 땐 먼저 앞으로 나가고 나중에 떨어진다
            float rise = dy > 0f ? Mathf.Sqrt(t) : t * t;
            float fwd = dy > 0f ? t * t : Mathf.Sqrt(t);
            Vector3 p = Vector3.Lerp(_leapFrom, _leapTo, fwd);
            p.y = Mathf.Lerp(_leapFrom.y, _leapTo.y, rise) + Mathf.Sin(t * Mathf.PI) * (dy > 0f ? 0.25f : 0.4f);
            transform.position = p;
            Vector3 look = _leapTo - _leapFrom;
            look.y = 0f;
            if (look.sqrMagnitude > 0.01f)
                transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(look), turnSpeed * Time.deltaTime);
            if (t < 1f) return;
            transform.position = _leapTo;
            _agent.CompleteOffMeshLink();
            SetState(resume);
            _nextRepath = 0f;
        }

        // 포효: 서서 목표 쪽을 보고 지른다 → 끝까지 지르면 디렉터가 호드 (서버)
        void UpdateRoar()
        {
            if (Net.Now < _net.Value.end) return;
            SetState(State.Chase);
            if (AIDirector.I != null) AIDirector.I.RoarCompleted(this, Target);
        }

        void CancelRoar()
        {
            if (AIDirector.I != null) AIDirector.I.RoarCancelled(this);
        }

        void UpdateStagger(float now)
        {
            _staggerVelocity = Vector3.MoveTowards(_staggerVelocity, Vector3.zero, staggerPush * 2.5f * Time.deltaTime);
            _agent.Move(_staggerVelocity * Time.deltaTime);
            if (now >= _stateUntil) SetState(HasGoal ? State.Chase : State.Idle);
        }

        void UpdateFacing()
        {
            Vector3 look;
            if (((_state == State.Attack || _state == State.Chase) && HasGoal &&
                (GoalPosition - transform.position).sqrMagnitude < 9f) || (_state == State.Roar && HasGoal))
                look = GoalPosition - transform.position;
            else if (_state == State.Stagger) return;
            else if (_state == State.Idle && Time.time < _lookUntil) look = _lookAt - transform.position; // 수상한 쪽을 돌아봄
            else look = _agent.velocity;
            look.y = 0f;
            if (look.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(look), turnSpeed * Time.deltaTime);
        }

        // ---------------- Reactions (server) ----------------

        public void Shove(Vector3 direction, GameObject by)
        {
            if (!Auth || IsDead) return;
            Stagger(direction, 1f);
            Survivor s = by != null ? by.GetComponent<Survivor>() : null;
            if (s != null) Target = s;
        }

        public void Stagger(Vector3 direction, float power)
        {
            if (!Auth || IsDead || _state == State.Leap) return; // 뛰어 건너는 중엔 경직 없음
            direction.y = 0f;
            _staggerVelocity = direction.normalized * staggerPush * power;
            float duration = staggerTime * Mathf.Clamp(power, 0.6f, 1.4f);
            _stateUntil = Time.time + duration;
            if (_state == State.Roar) CancelRoar(); // 밀치거나 경직시키면 포효가 끊긴다 (호드 없음)
            if (_agent.isOnNavMesh) _agent.ResetPath();
            SetState(State.Stagger, _state != State.Stagger ? Vocal.Stagger : Vocal.None, duration);
        }

        void OnDamaged(DamageInfo info)
        {
            if (IsDead) return;
            DamageLimb(info);
            if (!_health.IsAlive) return; // 한 방에 죽으면 비명(무리 경보) 없음 — 총성 소음은 따로 퍼진다
            Survivor s = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            if (s == null && info.attacker != null && info.attacker.TryGetComponent(out HumanNPC human)) AlertTo(human);
            else
            {
                if (s != null) _human = null;
                Alert(s);
            }
            if (info.stagger > 0f) Stagger(info.direction, info.stagger);
            else _flinchUntil = Time.time + 0.25f; // 총에 맞으면 잠깐 휘청
        }

        void OnDied(DamageInfo info)
        {
            bool gib = info.headshot && info.amount >= headGibDamage;
            float force = 4f + info.stagger * 4f + (info.type == DamageType.Explosion ? 10f : 0f);
            Vector3 dir = info.direction.sqrMagnitude > 0.01f ? info.direction.normalized : -transform.forward;
            if (Auth && _state == State.Roar) CancelRoar(); // 포효 중에 죽이면 호드 없음
            if (Auth) _net.Value = new StateNet { state = State.Dead, start = Net.Now };
            Die(info.point, dir, gib, info.headshot);
            if (IsSpawned && Net.IsOnline) DeathRpc(info.point, dir, gib, info.headshot);

            // 쓰러지는 몸은 서버 물리 (NetworkTransform 이 클라이언트에 옮긴다)
            if (_rb != null)
            {
                _rb.isKinematic = false;
                _rb.useGravity = true;
                _rb.AddForceAtPosition((dir + Vector3.up * 0.2f) * force, info.point, ForceMode.VelocityChange);
            }

            Corpses.Enqueue((this, _life));
            while (Corpses.Count > MaxCorpses)
            {
                (CommonInfected old, int life) = Corpses.Dequeue();
                if (old != null && old._life == life && old._dead) Net.Despawn(old.gameObject);
            }
            Invoke(nameof(RemoveCorpse), corpseLifetime);
        }

        void RemoveCorpse() => Net.Despawn(gameObject);

        // ---------------- Dismemberment ----------------

        static int Count(Limb l)
        {
            int n = 0;
            for (int b = (int)l; b != 0; b &= b - 1) n++;
            return n;
        }

        static int LimbIndex(BodyPart p) => p switch
        {
            BodyPart.ArmL => 0, BodyPart.ArmR => 1, BodyPart.LegL => 2, BodyPart.LegR => 3, _ => -1,
        };

        // 서버: 부위 피해 누적 → 부위 체력을 넘으면 떨어진다. 총알은 부위 배율로 깎인 값이 오므로 원래 피해로 되돌려 쌓는다
        void DamageLimb(in DamageInfo info)
        {
            if (!Auth) return;
            int i = LimbIndex(info.part);
            if (i < 0 || (_limbs & (1 << i)) != 0) return;
            float raw = info.type == DamageType.Bullet ? info.amount / LimbDamageScale : info.amount;
            _limbDamage[i] += raw;
            if (_limbDamage[i] < (i < 2 ? armHealth : legHealth)) return;
            Sever((Limb)(1 << i), info.direction);
        }

        void Sever(Limb limb, Vector3 dir)
        {
            if ((_limbs & (byte)limb) == (byte)limb) return;
            _limbs |= (byte)limb;
            if (Auth) _limbNet.Value = _limbs;
            ShowSevered(dir, true);
            if (IsDead || !_health.IsAlive) return;
            // 다리가 떨어지면 넘어지듯 휘청한 뒤 절뚝이거나 기어온다, 팔은 잠깐 움찔
            if ((limb & Limb.Legs) != 0) Stagger(dir.sqrMagnitude > 0.01f ? dir : -transform.forward, 0.7f);
            else _flinchUntil = Time.time + 0.4f;
            if (_agent.enabled && _agent.isOnNavMesh && _state == State.Chase) _agent.speed = ChaseSpeed;
        }

        // 테스트용: 부위별 누적 원래 피해 (왼팔/오른팔/왼다리/오른다리, 서버)
        public string DebugLimbDamage => $"{_limbDamage[0]:F0}/{_limbDamage[1]:F0}/{_limbDamage[2]:F0}/{_limbDamage[3]:F0}";

        // 테스트용 (DevTools.Dismember)
        public void DevSever(Limb limbs)
        {
            if (!Auth || IsDead) return;
            for (int i = 0; i < 4; i++)
                if (((int)limbs & (1 << i)) != 0) Sever((Limb)(1 << i), -transform.forward);
        }

        // 모든 피어: 새로 잘린 부위를 숨기고 (fx 면) 조각/피/소리. 클라이언트는 방향을 모르니 몸 바깥쪽으로
        void ShowSevered(Vector3 dir, bool fx)
        {
            byte now = Auth ? _limbs : _limbNet.Value;
            int added = now & ~_shownLimbs;
            _shownLimbs = now;
            if (added == 0 || _visual == null) return;
            for (int i = 0; i < 4; i++)
                if ((added & (1 << i)) != 0) _visual.Sever(i, dir, fx);
        }

        // 봇 조준점: 머리 / 몸통 중심 (기어오는 좀비는 낮다)
        public Vector3 AimPoint(bool head)
        {
            if (head && headCollider != null && headCollider.enabled) return headCollider.bounds.center;
            if (torsoCollider != null) return torsoCollider.bounds.center;
            return transform.position + Vector3.up * 1.15f;
        }

        [Rpc(SendTo.NotServer)]
        void DeathRpc(Vector3 point, Vector3 direction, bool gib, bool headshot) => Die(point, direction, gib, headshot);

        // 모든 피어: 사망 연출 (상태/레이어/피/소리)
        void Die(Vector3 point, Vector3 direction, bool gib, bool headshot)
        {
            if (_dead) return;
            _dead = true;
            _state = State.Dead;
            All.Remove(this);
            Died?.Invoke(this);
            AnyDied?.Invoke(this);

            _agent.enabled = false;
            SetLayerRecursive(gameObject, Layers.Debris);
            if (headCollider != null) headCollider.enabled = false;

            if (gib && headRenderer != null)
            {
                headRenderer.enabled = false;
                FX.BloodBurst(headRenderer.transform.position, Vector3.up, 24);
                Sfx.Play(Sfx.Bank.gib, headRenderer.transform.position);
            }
            else
            {
                FX.BloodBurst(point, direction, 10);
                // 헤드샷 즉사는 소리 없이 쓰러진다
                if (!headshot) Sfx.PlayAttached(Sfx.Bank.zombieDeath, transform, VoiceOffset);
            }
            Sfx.PlayAttached(Sfx.Bank.bodyFall, transform, Vector3.zero, 1f, 1f, Random.Range(0.45f, 0.7f));
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }
    }
}
