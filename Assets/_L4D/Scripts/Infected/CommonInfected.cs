using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace L4D
{
    // 커먼 좀비 AI: 배회 → (시야/근접/피격/소음) → 추적 → 공격, 밀치기/샷건에 경직, 사망 시 물리 쓰러짐.
    // 네트워크: AI 는 서버에서만 돈다 (NavMeshAgent 는 클라이언트에서 끈다). 위치/회전은 NetworkTransform(서버 권한),
    //   상태(배회/추적/공격/경직)와 그 시작·끝 시각, 진입 시 낼 소리를 하나의 NetworkVariable 로 복제해 절차 애니메이션과 목소리를 재현한다.
    //   사망은 DeathRpc 로 모두에게 (피 튀김, 머리 날아감, 쓰러지는 소리), 쓰러지는 몸은 서버 물리 → NetworkTransform 으로 동기화.
    [RequireComponent(typeof(NavMeshAgent))]
    public class CommonInfected : NetBehaviour, IShoveable
    {
        public static readonly List<CommonInfected> All = new List<CommonInfected>();

        public enum State : byte { Idle, Wander, Chase, Attack, Stagger, Dead }
        public enum Vocal : byte { None, Alert, Attack, Stagger }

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

        [Header("Perception")]
        public float sightRange = 18f;
        public float sightAngle = 110f;
        public float proximityRange = 5f;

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

        [Header("Death")]
        public float corpseLifetime = 12f;
        public Collider headCollider;
        public Renderer headRenderer;
        [Tooltip("이 이상 피해의 헤드샷 킬은 머리가 날아간다")]
        public float headGibDamage = 100f;

        readonly NetworkVariable<StateNet> _net = new NetworkVariable<StateNet>(default, Everyone, ServerWrite);

        public State CurrentState => Auth ? _state : _net.Value.state;
        public Survivor Target { get; private set; }
        public bool IsCalm => CurrentState == State.Idle || CurrentState == State.Wander;
        public bool IsDead => _dead || CurrentState == State.Dead;
        // 공격 모션 0→1 (InfectedVisual)
        public float AttackPhase => CurrentState == State.Attack ? Mathf.Clamp01((Net.Now - _net.Value.start) / (attackWindup + attackRecover)) : 0f;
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
            var visual = GetComponent<InfectedVisual>();
            if (visual != null) visual.Init((int)NetworkObjectId);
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

        public void Alert(Survivor source)
        {
            if (IsDead) return;
            if (source != null) Target = source;
            if (IsCalm) SetState(State.Chase, Vocal.Alert); // 발견 비명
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
                    _agent.speed = runSpeed * SpeedFactor;
                    _nextRepath = 0f;
                    break;
                case State.Wander:
                    _agent.isStopped = false;
                    _agent.speed = wanderSpeed;
                    break;
                case State.Idle:
                case State.Attack:
                case State.Stagger:
                    _agent.isStopped = true;
                    break;
            }
        }

        void Update()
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
            if (now < _nextThink) return;
            _nextThink = now + Random.Range(0.3f, 0.6f);

            Survivor seen = Perceive();
            if (seen != null)
            {
                Alert(seen);
                return;
            }

            if (_state == State.Idle && Random.value < 0.08f)
            {
                Vector3 p = transform.position + Random.insideUnitSphere * 5f;
                if (NavMesh.SamplePosition(p, out NavMeshHit hit, 2f, NavMesh.AllAreas))
                {
                    SetState(State.Wander);
                    _agent.SetDestination(hit.position);
                }
            }
            else if (_state == State.Wander && !_agent.pathPending && _agent.remainingDistance < 0.5f)
                SetState(State.Idle);
        }

        Survivor Perceive()
        {
            Vector3 eye = transform.position + Vector3.up * 1.6f;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                Vector3 to = s.ChestPosition - eye;
                float d = to.magnitude;
                if (d < proximityRange) return s;
                if (d > sightRange) continue;
                if (Vector3.Angle(transform.forward, to) > sightAngle * 0.5f) continue;
                if (PhysicsUtil.HasLineOfSight(eye, s.ChestPosition)) return s;
            }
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
            }
            if (Target == null)
            {
                SetState(State.Idle);
                return;
            }

            _agent.speed = runSpeed * SpeedFactor * (now < _flinchUntil ? 0.4f : 1f);
            if (now >= _nextRepath)
            {
                _nextRepath = now + Random.Range(0.25f, 0.4f);
                _agent.SetDestination(Target.Position);
            }

            Vector3 to = Target.Position - transform.position;
            float flat = new Vector2(to.x, to.z).magnitude;
            if (flat <= attackRange && Mathf.Abs(to.y) < 1.6f && now >= _nextAttack)
            {
                _attackStart = now;
                _attackHitDone = false;
                SetState(State.Attack, Vocal.Attack, attackWindup + attackRecover);
            }
        }

        void UpdateAttack(float now)
        {
            float t = now - _attackStart;
            if (!_attackHitDone && t >= attackWindup)
            {
                _attackHitDone = true;
                if (Target != null && Target.IsAlive && Vector3.Distance(Target.Position, transform.position) <= attackHitRange && Target.Health != null)
                {
                    Vector3 dir = (Target.Position - transform.position).normalized;
                    Target.Health.TakeDamage(new DamageInfo
                    {
                        amount = attackDamage, type = DamageType.Infected, point = Target.ChestPosition, direction = dir,
                        attacker = gameObject, attackerTeam = Team.Infected,
                    });
                }
            }
            if (t >= attackWindup + attackRecover)
            {
                _nextAttack = now + attackCooldown + Random.Range(0f, 0.3f);
                SetState(State.Chase);
            }
        }

        void UpdateStagger(float now)
        {
            _staggerVelocity = Vector3.MoveTowards(_staggerVelocity, Vector3.zero, staggerPush * 2.5f * Time.deltaTime);
            _agent.Move(_staggerVelocity * Time.deltaTime);
            if (now >= _stateUntil) SetState(Target != null ? State.Chase : State.Idle);
        }

        void UpdateFacing()
        {
            Vector3 look;
            if ((_state == State.Attack || _state == State.Chase) && Target != null &&
                (Target.Position - transform.position).sqrMagnitude < 9f)
                look = Target.Position - transform.position;
            else if (_state == State.Stagger) return;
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
            Survivor s = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            Alert(s);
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
