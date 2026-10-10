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
    [RequireComponent(typeof(NavMeshAgent))]
    public class CommonInfected : NetBehaviour, IShoveable
    {
        public static readonly List<CommonInfected> All = new List<CommonInfected>();

        public enum State : byte { Idle, Wander, Chase, Attack, Stagger, Dead }
        public enum Vocal : byte { None, Alert, Attack, Stagger }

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
        public float runSpeed = 5.8f;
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

        public State CurrentState => Auth ? _state : _net.Value.state;
        public Survivor Target { get; private set; }
        // 디렉터가 미리 깐 좀비 (서버): 회수 안 함, 홈 주변만 서성임
        [NonSerialized] public bool Placed;
        [NonSerialized] public Vector3 Home;
        // 정찰대 대원 (서버): Home = 대열 자리, PatrolSpeed = 대열이 걷는 속도. 추적 중엔 무시하고 평온해지면 다시 따라간다
        [NonSerialized] public bool Patrolling;
        [NonSerialized] public float PatrolSpeed;
        // 경계도 0~1 과 그 대상 (서버, 테스트 표시용)
        public float Awareness => _awareness;
        public Survivor Suspect => _suspect;
        public bool IsCalm => CurrentState == State.Idle || CurrentState == State.Wander;
        public bool IsDead => _dead || CurrentState == State.Dead;
        // 공격 모션 0→1 (InfectedVisual). 길이는 부위 상태에 따라 달라서 복제된 시작/끝 시각으로
        public float AttackPhase => CurrentState == State.Attack
            ? Mathf.Clamp01((Net.Now - _net.Value.start) / Mathf.Max(0.05f, _net.Value.end - _net.Value.start)) : 0f;
        public Limb Severed => (Limb)(Auth ? _limbs : _limbNet.Value);
        public bool IsCrawling => (Severed & Limb.Legs) == Limb.Legs;
        public bool IsLimping => LegsLost == 1;
        public int LegsLost => Count(Severed & Limb.Legs);
        public int ArmsLost => Count(Severed & Limb.Arms);
        public float StaggerAmount => CurrentState == State.Stagger ? Mathf.Clamp01((_net.Value.end - Net.Now) / staggerTime) : 0f;
        public Vector3 Velocity => Auth ? (_agent != null && _agent.enabled ? _agent.velocity : Vector3.zero) : _proxyVelocity;
        public float SpeedFactor { get; set; } = 1f;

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
        byte _limbs, _shownLimbs;
        readonly float[] _limbDamage = new float[4];
        float _attackWindupNow, _attackLengthNow, _speedJitter = 1f, _weavePhase, _weaveFreq = 4f;
        float _awareness, _lastPerceive, _groupAlertAt = -1f, _lookUntil;
        Survivor _suspect, _groupAlertTarget;
        // 인간형 적 목표: 생존자보다 확실히 가까우면 그쪽을 쫓아 때린다 (서버)
        HumanNPC _human;
        Vector3 _lookAt;
        InfectedVisual _visual;

        static readonly Vector3 VoiceOffset = new Vector3(0f, 1.5f, 0f);

        static readonly Queue<CommonInfected> Corpses = new Queue<CommonInfected>();
        const int MaxCorpses = 40;

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _health = GetComponent<Health>();
            _rb = GetComponent<Rigidbody>();
            _health.Damaged += OnDamaged;
            _health.Died += OnDied;
            _agent.updateRotation = false;
            _agent.avoidancePriority = Random.Range(30, 70);
            _lastPos = transform.position;
            _visual = GetComponent<InfectedVisual>();
            // 개체마다 조금씩 다른 달리기 속도/지그재그
            _speedJitter = Random.Range(0.92f, 1.12f);
            _weavePhase = Random.Range(0f, 10f);
            _weaveFreq = Random.Range(3.2f, 5f);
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
        public void Alert(Survivor source, bool propagate = true)
        {
            if (IsDead) return;
            if (source != null) Target = source;
            if (!IsCalm) return;
            _awareness = 0f;
            SetState(State.Chase, Vocal.Alert); // 발견 비명
            if (propagate) AlertGroup(source);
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
        bool HasGoal => (_human != null && _human.IsAlive) || Target != null;
        Vector3 GoalPosition => _human != null && _human.IsAlive ? _human.Position : Target.Position;

        void AlertGroup(Survivor source)
        {
            float r2 = groupAlertRadius * groupAlertRadius;
            foreach (CommonInfected z in All)
                if (z != this && z.IsCalm && !z.IsDead && (z.transform.position - transform.position).sqrMagnitude < r2)
                    z.ScheduleAlert(source, Random.Range(0.15f, 0.7f));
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
            }
        }

        // 배회 중엔 가끔 신음, 추적 중엔 거친 숨소리/으르렁 (각 피어가 따로 굴린다)
        void UpdateVocal(float now)
        {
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
            if (n.state != _shownState)
            {
                _shownState = n.state;
                PlayStateVocal(n.vocal);
            }
            UpdateVocal(Time.time);
        }

        // 뒤에서 미는 에이전트 때문에 생존자 몸 안으로 파고들지 않게
        void KeepOffSurvivors()
        {
            if (_state == State.Idle || _state == State.Wander) return;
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
            float dt = _lastPerceive > 0f ? Mathf.Min(now - _lastPerceive, 1f) : 0.3f;
            _lastPerceive = now;
            _nextThink = now + Random.Range(0.25f, 0.45f);

            Survivor seen = Perceive(dt);
            if (seen != null)
            {
                Alert(seen);
                return;
            }
            HumanNPC near = HumanNPC.Nearest(transform.position, 7f);
            if (near != null && PhysicsUtil.HasLineOfSight(transform.position + Vector3.up * 1.6f, near.ChestPosition))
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
            Survivor best = null;
            float bestRate = 0f;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                Vector3 chest = s.ChestPosition;
                Vector3 to = chest - eye;
                float d = to.magnitude;
                SurvivorMotor m = s.Motor;
                float speed = m != null ? m.PlanarVelocity.magnitude : 0f;
                bool still = speed < 0.3f, crouch = m != null && (m.IsCrouching || m.IsProne), sprint = m != null && m.IsSprinting;
                float hear = still ? hearRange.x : sprint ? hearRange.w : crouch ? hearRange.y : hearRange.z;
                if (d < hear) return s;
                float range = sightRange * (crouch ? crouchSightScale : 1f) * (still ? stillSightScale : sprint ? sprintSightScale : 1f);
                if (s.TryGetComponent(out Flashlight light) && light.IsOn) range *= flashlightSightScale;
                if (d > range || Vector3.Angle(transform.forward, to) > sightAngle * 0.5f) continue;
                if (!PhysicsUtil.HasLineOfSight(eye, chest)) continue;
                float rate = Mathf.Lerp(awarenessRate.x, awarenessRate.y, 1f - d / range);
                if (rate > bestRate)
                {
                    bestRate = rate;
                    best = s;
                }
            }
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
            if (now >= _nextRetarget || Target == null || !Target.IsAlive)
            {
                _nextRetarget = now + Random.Range(0.8f, 1.4f);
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
                _nextRepath = now + Random.Range(0.25f, 0.4f);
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
            if (flat <= AttackRange && Mathf.Abs(to.y) < 2.1f && now >= _nextAttack)
            {
                _attackStart = now;
                _attackHitDone = false;
                // 시작할 때의 부위 상태로 길이를 고정 (도중에 팔이 잘려도 박자가 꼬이지 않게)
                _attackWindupNow = AttackWindup;
                _attackLengthNow = _attackWindupNow + (ArmsLost >= 2 ? headbuttRecover : attackRecover);
                SetState(State.Attack, Vocal.Attack, _attackLengthNow);
            }
        }

        float ChaseSpeed => IsCrawling ? crawlSpeed * SpeedFactor : runSpeed * SpeedFactor * _speedJitter * (IsLimping ? limpSpeedScale : 1f);
        float AttackRange => IsCrawling ? crawlAttackRange : ArmsLost >= 2 ? headbuttRange : attackRange;
        float AttackWindup => ArmsLost >= 2 ? headbuttWindup : IsCrawling ? attackWindup * 1.3f : ArmsLost == 1 ? attackWindup * oneArmWindupScale : attackWindup;
        float AttackCooldownScale => ArmsLost >= 2 ? headbuttCooldownScale : ArmsLost == 1 ? oneArmCooldownScale : 1f;

        void UpdateAttack(float now)
        {
            float t = now - _attackStart;
            if (!_attackHitDone && t >= _attackWindupNow)
            {
                _attackHitDone = true;
                float hitRange = IsCrawling ? crawlAttackHitRange : attackHitRange;
                Vector3 rel = HasGoal ? GoalPosition - transform.position : Vector3.zero;
                bool inReach = new Vector2(rel.x, rel.z).magnitude <= hitRange && Mathf.Abs(rel.y) <= 2.1f;
                if (_human != null && _human.IsAlive && inReach && _human.Health != null)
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
                _nextAttack = now + attackCooldown * AttackCooldownScale + Random.Range(0f, 0.3f);
                SetState(State.Chase);
            }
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
            if ((_state == State.Attack || _state == State.Chase) && HasGoal &&
                (GoalPosition - transform.position).sqrMagnitude < 9f)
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
            if (!Auth || IsDead) return;
            direction.y = 0f;
            _staggerVelocity = direction.normalized * staggerPush * power;
            float duration = staggerTime * Mathf.Clamp(power, 0.6f, 1.4f);
            _stateUntil = Time.time + duration;
            if (_agent.isOnNavMesh) _agent.ResetPath();
            SetState(State.Stagger, _state != State.Stagger ? Vocal.Stagger : Vocal.None, duration);
        }

        void OnDamaged(DamageInfo info)
        {
            if (IsDead) return;
            DamageLimb(info);
            Survivor s = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            if (s == null && info.attacker != null && info.attacker.TryGetComponent(out HumanNPC human)) AlertTo(human);
            else
            {
                if (s != null) _human = null;
                Alert(s);
            }
            if (!_health.IsAlive) return;
            if (info.stagger > 0f) Stagger(info.direction, info.stagger);
            else _flinchUntil = Time.time + 0.25f; // 총에 맞으면 잠깐 휘청
        }

        void OnDied(DamageInfo info)
        {
            bool gib = info.headshot && info.amount >= headGibDamage;
            float force = 4f + info.stagger * 4f + (info.type == DamageType.Explosion ? 10f : 0f);
            Vector3 dir = info.direction.sqrMagnitude > 0.01f ? info.direction.normalized : -transform.forward;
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

            Corpses.Enqueue(this);
            while (Corpses.Count > MaxCorpses)
            {
                CommonInfected old = Corpses.Dequeue();
                if (old != null) Net.Despawn(old.gameObject);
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
