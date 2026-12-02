using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace L4D
{
    public enum HumanFaction : byte { Hostile, Neutral }

    // 인간형 적 (총을 든 사람). 서버 AI + NavMeshAgent, 위치/회전은 NetworkTransform(서버 권한).
    //  적대(약탈자) = 생존자를 보면 쏜다 / 중립(떠돌이 생존자) = 감염자만 쏘고, 생존자가 쏘면 한 번 경고한 뒤 무리(groupId) 전체가 적대로 바뀐다.
    //  둘 다 감염자와 싸우고(커먼 좀비도 가까운 사람을 노린다), 서로 다른 진영끼리는 쏘지 않는다(약탈자 ↔ 중립은 서로 무시 — 생존자 중심 게임).
    //  복제: 상태(진영·적대·무기·재장전·사망) NV + 조준 각 NV(10Hz) + 사격 RPC(섬광·총성·트레이서·착탄). 표현은 HumanNpcModel.
    [RequireComponent(typeof(NavMeshAgent))]
    public class HumanNPC : NetBehaviour, IShoveable
    {
        public static readonly List<HumanNPC> All = new List<HumanNPC>();

        public enum Mode : byte { Idle, Alert, Combat, Search, Dead }

        // 복제 상태 (NGO 코드 생성이 접근할 수 있게 public)
        public struct StateNet : INetworkSerializeByMemcpy
        {
            public Mode mode;
            public bool hostile;      // 생존자에게 적대적인가 (약탈자는 처음부터, 중립은 도발당하면)
            public sbyte weapon;      // GameDatabase.WeaponAt
            public float reloadStart; // 서버 시각 (-1 = 아님)
            public float reloadEnd;
            public float deadAt;
        }

        [Header("진영")]
        public HumanFaction faction = HumanFaction.Hostile;
        [Tooltip("같은 무리 번호(0 이 아니면): 중립이 도발당하면 같은 번호가 함께 적대로 바뀐다")]
        public int groupId;

        [Header("이동")]
        public float walkSpeed = 1.7f;
        public float runSpeed = 4.4f;
        public float turnSpeed = 420f;
        public float homeRadius = 6f;

        [Header("지각")]
        public float sightRange = 38f;
        public float sightAngle = 120f;
        [Tooltip("시야 안 생존자 경계도가 차는 속도 (가까울 때 / 시야 끝)")]
        public Vector2 awarenessRate = new Vector2(5f, 0.8f);
        public float zombieEngageRange = 22f;

        [Header("전투")]
        [Tooltip("생존자에게 주는 피해 = 무기 피해 × 이 값 (총 든 사람이 여럿이라 L4D 체력에 맞춤)")]
        public float survivorDamageScale = 0.25f;
        [Tooltip("기본 조준 오차 (도) + 거리 10m 당")]
        public float spreadBase = 3f;
        public float spreadPer10m = 0.9f;
        public float aimSmoothTime = 0.16f;
        public float corpseLifetime = 25f;

        readonly NetworkVariable<StateNet> _net = new NetworkVariable<StateNet>(new StateNet { weapon = -1, reloadStart = -1f, deadAt = -1f }, Everyone, ServerWrite);
        // 조준 (월드 yaw, pitch). 서버가 0.1초마다 바뀌었을 때만
        readonly NetworkVariable<Vector2> _aimNet = new NetworkVariable<Vector2>(Vector2.zero, Everyone, ServerWrite);

        NavMeshAgent _agent;
        Health _health;
        StateNet _local = new StateNet { weapon = -1, reloadStart = -1f, deadAt = -1f };
        Vector3 _home, _proxyVelocity, _lastPos;

        // 서버 AI
        Component _target;          // Survivor / CommonInfected / SpecialInfected
        Vector3 _lastSeen;
        float _lastSeenTime, _awareness, _nextPerceive, _nextMove, _nextAimSend, _nextShot, _burstLeft, _nextBurst, _reloadEnd = -1f;
        float _aimYaw, _aimPitch, _aimYawVel, _aimPitchVel, _provoke, _warnedAt = -100f, _staggerUntil;
        int _ammo;
        Survivor _suspect;
        Vector3 _alertPoint;
        float _alertUntil;

        public StateNet State => Auth ? _local : _net.Value;
        public Mode CurrentMode => State.mode;
        public bool IsDead => CurrentMode == Mode.Dead;
        public bool IsAlive => !IsDead && (_health == null || _health.IsAlive);
        public bool HostileToSurvivors => State.hostile;
        public WeaponData Weapon => GameDatabase.I != null ? GameDatabase.I.WeaponAt(State.weapon) : null;
        public Health Health => _health;
        public Vector3 Position => transform.position;
        public Vector3 ChestPosition => transform.position + Vector3.up * 1.25f;
        public Vector3 HeadPosition => transform.position + Vector3.up * 1.62f;
        public Vector3 Velocity => Auth && _agent != null && _agent.enabled ? _agent.velocity : _proxyVelocity;
        // 표현이 읽는 조준 (월드 yaw/pitch)
        public Vector2 Aim => Auth ? new Vector2(_aimYaw, _aimPitch) : _aimNet.Value;
        public float ReloadProgress
        {
            get
            {
                StateNet s = State;
                if (s.reloadStart < 0f || s.reloadEnd <= s.reloadStart) return -1f;
                float t = (Net.Now - s.reloadStart) / (s.reloadEnd - s.reloadStart);
                return t >= 0f && t <= 1f ? t : -1f;
            }
        }
        // 정찰대 대원 (서버, Patrol): 평소(Idle)엔 서성이지 않고 정찰대가 옮기는 대열 자리를 따라 걸으며 걷는 쪽을 본다.
        // 교전·수색이 끝나면 그 자리로 돌아온다 (거점 = 대열 자리)
        [System.NonSerialized] public bool Patrolling;
        [System.NonSerialized] public Vector3 PatrolPoint;
        [System.NonSerialized] public float PatrolSpeed;
        public string TargetName => _target == null ? "-" : _target.name;
        public float Awareness => _awareness;
        public int Ammo => _ammo;

        public event System.Action<float> ReloadStarted; // 표현: 재장전 소리 (각 피어)

        void Awake()
        {
            _agent = GetComponent<NavMeshAgent>();
            _health = GetComponent<Health>();
            _agent.updateRotation = false;
            _agent.areaMask = NavAreas.Walk; // 감염자 이동 링크(Jump)는 쓰지 않는다
            _health.Damaged += OnDamaged;
            _health.Died += OnDied;
            _home = transform.position;
            _lastPos = transform.position;
            _aimYaw = transform.eulerAngles.y;
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        // 살아 있는 가장 가까운 인간형 적 (없으면 null)
        public static HumanNPC Nearest(Vector3 from, float maxDistance)
        {
            HumanNPC best = null;
            float bestD = maxDistance * maxDistance;
            foreach (HumanNPC h in All)
            {
                if (!h.IsAlive) continue;
                float d = (h.transform.position - from).sqrMagnitude;
                if (d < bestD) { bestD = d; best = h; }
            }
            return best;
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer && _agent != null) _agent.enabled = false;
            _net.OnValueChanged += OnStateChanged;
        }

        public override void OnNetworkDespawn() => _net.OnValueChanged -= OnStateChanged;

        // 서버: 스폰 전에 진영·무기·무리 (스폰 메시지에 초기값으로 실린다)
        public void Setup(HumanFaction f, WeaponData weapon, int group)
        {
            faction = f;
            groupId = group;
            _local.hostile = f == HumanFaction.Hostile;
            _local.weapon = (sbyte)(GameDatabase.I != null ? GameDatabase.I.IndexOf(weapon) : -1);
            _ammo = weapon != null ? Mathf.Max(1, weapon.magazineSize) : 0;
            _home = transform.position;
            Publish();
        }

        // 서버 상태 → 복제 (스폰 전에 쓰면 스폰 메시지의 초기값)
        void Publish()
        {
            if (Auth) _net.Value = _local;
        }

        void OnStateChanged(StateNet prev, StateNet cur)
        {
            if (Auth) return;
            if (cur.reloadStart > 0f && cur.reloadStart != prev.reloadStart) ReloadStarted?.Invoke(cur.reloadEnd - cur.reloadStart);
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_UpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.HumanNPC.Update");
        void Update() { using (s_UpdateMarker.Auto()) UpdateBody(); }

        void UpdateBody()
        {
            float dt = Time.deltaTime;
            if (!Auth)
            {
                if (dt > 0f)
                {
                    Vector3 v = (transform.position - _lastPos) / dt;
                    _lastPos = transform.position;
                    if (v.sqrMagnitude > 900f) v = Vector3.zero;
                    _proxyVelocity = Vector3.Lerp(_proxyVelocity, v, 1f - Mathf.Exp(-12f * dt));
                }
                return;
            }
            if (IsDead || !_agent.isOnNavMesh) return;
            float now = Time.time;
            if (now < _staggerUntil) return;

            if (now >= _nextPerceive)
            {
                _nextPerceive = now + 0.2f;
                Perceive(now);
            }
            switch (_local.mode)
            {
                case Mode.Idle: UpdateIdle(now); break;
                case Mode.Alert: UpdateAlert(now); break;
                case Mode.Combat: UpdateCombat(now, dt); break;
                case Mode.Search: UpdateSearch(now); break;
            }
            UpdateReload();
            UpdateAim(dt);
        }

        // ---------------- 지각 (서버) ----------------

        void Perceive(float now)
        {
            Vector3 eye = HeadPosition;
            Vector3 fwd = transform.forward;
            // 감염자: 추적 중이거나 가까운 좀비, 특수 감염자는 바로
            Component zombie = null;
            float zBest = float.MaxValue;
            foreach (CommonInfected z in CommonInfected.All)
            {
                if (z.IsDead) continue;
                float d2 = (z.transform.position - transform.position).sqrMagnitude;
                float range = z.IsCalm ? 8f : zombieEngageRange;
                if (d2 > range * range || d2 >= zBest) continue;
                if (!PhysicsUtil.CanSee(eye, z.AimPoint(false))) continue;
                zBest = d2;
                zombie = z;
            }
            foreach (SpecialInfected sp in SpecialInfected.All)
            {
                if (sp.IsDead) continue;
                float d2 = (sp.transform.position - transform.position).sqrMagnitude;
                if (d2 > zombieEngageRange * zombieEngageRange * 1.5f || d2 * 0.5f >= zBest) continue;
                if (!PhysicsUtil.CanSee(eye, sp.transform.position + Vector3.up)) continue;
                zBest = d2 * 0.5f;
                zombie = sp;
            }

            // 생존자: 적대일 때만. 시야(각도·거리·가림) 안이면 경계도가 차고 1 이 되면 교전
            Survivor seen = null;
            float sBest = float.MaxValue, rate = 0f;
            if (_local.hostile)
                foreach (Survivor s in Survivor.All)
                {
                    if (!s.IsAlive) continue;
                    Vector3 to = s.ChestPosition - eye;
                    float d = to.magnitude;
                    float range = sightRange * (s.Motor != null && s.Motor.IsCrouching ? 0.6f : 1f);
                    if (d > range) continue;
                    bool near = d < 5f;
                    if (!near && Vector3.Angle(fwd, to) > sightAngle * 0.5f && _local.mode != Mode.Combat) continue;
                    if (!PhysicsUtil.CanSee(eye, s.ChestPosition)) continue;
                    float score = d * (s.IsIncapacitated ? 2.5f : 1f);
                    if (score >= sBest) continue;
                    sBest = score;
                    seen = s;
                    float moving = s.Motor != null && s.Motor.IsSprinting ? 1.4f : 1f;
                    rate = Mathf.Lerp(awarenessRate.x, awarenessRate.y, d / range) * moving;
                }

            if (seen != null)
            {
                _suspect = seen;
                _awareness = Mathf.Min(1f, _awareness + rate * 0.2f);
                if (_awareness >= 1f || _local.mode == Mode.Combat)
                {
                    // 생존자가 좀비보다 확실히 멀면 좀비 먼저
                    bool zombieFirst = zombie != null && zBest < 36f && sBest * sBest > zBest * 2f;
                    SetTarget(zombieFirst ? zombie : seen, now);
                    return;
                }
                if (_awareness > 0.35f && _local.mode == Mode.Idle) BeginAlert(seen.Position, now);
            }
            else _awareness = Mathf.Max(0f, _awareness - 0.25f * 0.2f);

            if (zombie != null)
            {
                SetTarget(zombie, now);
                return;
            }
            // 보이던 목표를 놓침 → 마지막 위치를 찾아간다
            if (_local.mode == Mode.Combat && (_target == null || !TargetAlive() || now - _lastSeenTime > 1.2f))
            {
                bool survivorTarget = _target is Survivor;
                _target = null;
                SetMode(survivorTarget && now - _lastSeenTime < 8f ? Mode.Search : Mode.Idle);
            }
        }

        void SetTarget(Component c, float now)
        {
            if (_target != c) _burstLeft = 0f;
            _target = c;
            _lastSeen = TargetPoint(false);
            _lastSeenTime = now;
            if (_local.mode != Mode.Combat)
            {
                SetMode(Mode.Combat);
                _nextShot = Mathf.Max(_nextShot, now + Random.Range(0.25f, 0.55f)); // 처음 보고 겨누는 시간
                if (c is Survivor) CallGroup(_lastSeen); // 생존자를 발견하면 동료에게 알린다
            }
        }

        void BeginAlert(Vector3 point, float now)
        {
            _alertPoint = point;
            _alertUntil = now + 4f;
            SetMode(Mode.Alert);
        }

        // 총성(Noise) — 적대(약탈자)는 30m 안이면 그쪽으로 확인하러 가고, 아니면 경계해서 그쪽을 본다
        public void Hear(Vector3 point)
        {
            if (!Auth || IsDead || _local.mode == Mode.Combat) return;
            if (_local.hostile && (point - transform.position).sqrMagnitude < 30f * 30f) Investigate(point);
            else BeginAlert(point, Time.time);
        }

        void Investigate(Vector3 point)
        {
            _lastSeen = point;
            _lastSeenTime = Time.time;
            SetMode(Mode.Search);
        }

        // 같은 무리가 공격받으면 근처(25m) 동료도 그쪽으로
        void CallGroup(Vector3 point)
        {
            foreach (HumanNPC h in All)
            {
                if (h == this || h.IsDead || h.faction != faction || h._local.mode == Mode.Combat) continue;
                if (groupId != 0 && h.groupId != groupId) continue;
                if ((h.transform.position - transform.position).sqrMagnitude > 25f * 25f) continue;
                if (h._local.hostile) h.Investigate(point);
                else h.BeginAlert(point, Time.time);
            }
        }

        bool TargetAlive()
        {
            switch (_target)
            {
                case Survivor s: return s.IsAlive;
                case CommonInfected z: return !z.IsDead;
                case SpecialInfected sp: return !sp.IsDead;
                default: return false;
            }
        }

        Vector3 TargetPoint(bool head)
        {
            switch (_target)
            {
                case Survivor s: return s.IsIncapacitated ? s.Position + Vector3.up * 0.45f : head ? s.HeadPosition : s.ChestPosition;
                case CommonInfected z: return z.AimPoint(head);
                case SpecialInfected sp: return sp.transform.position + Vector3.up * (1.1f * sp.transform.lossyScale.y);
                default: return _lastSeen;
            }
        }

        // ---------------- 행동 (서버) ----------------

        void UpdateIdle(float now)
        {
            if (Patrolling)
            {
                FollowPatrol();
                return;
            }
            if (now < _nextMove) return;
            _nextMove = now + Random.Range(3f, 7f);
            // 거점 주변을 서성인다
            Vector2 c = Random.insideUnitCircle * homeRadius;
            if (NavMesh.SamplePosition(_home + new Vector3(c.x, 0f, c.y), out NavMeshHit hit, 2f, NavMesh.AllAreas))
                MoveTo(hit.position, walkSpeed);
        }

        // 정찰대 대원: 대열 자리로 (처지면 서둘러), 걷는 쪽을 본다
        void FollowPatrol()
        {
            _home = PatrolPoint;
            Vector3 d = PatrolPoint - transform.position;
            d.y = 0f;
            float m = d.magnitude;
            float pace = PatrolSpeed > 0f ? PatrolSpeed : walkSpeed;
            if (m > 0.3f) MoveTo(PatrolPoint, pace * (m > 4f ? 1.6f : m > 1.5f ? 1.2f : 1f));
            Vector3 v = _agent.velocity;
            v.y = 0f;
            if (v.sqrMagnitude > 0.09f) Face(transform.position + v, Time.deltaTime);
        }

        void UpdateAlert(float now)
        {
            StopMoving();
            if (now > _alertUntil) SetMode(Mode.Idle);
        }

        void UpdateSearch(float now)
        {
            MoveTo(_lastSeen, runSpeed * 0.7f);
            if (now - _lastSeenTime > 10f || (transform.position - _lastSeen).sqrMagnitude < 2f && now - _lastSeenTime > 4f)
                SetMode(Mode.Idle); // 거점으로 돌아간다
        }

        void UpdateCombat(float now, float dt)
        {
            if (_target == null || !TargetAlive()) return; // Perceive 가 정리
            Vector3 aimPoint = TargetPoint(false);
            bool visible = PhysicsUtil.CanSee(HeadPosition, aimPoint);
            if (visible)
            {
                _lastSeen = aimPoint;
                _lastSeenTime = now;
            }
            float dist = Vector3.Distance(transform.position, aimPoint);
            WeaponData w = Weapon;
            float preferred = PreferredRange(w);
            bool zombie = !(_target is Survivor);

            // 이동: 안 보이면 마지막 위치로, 멀면 다가가고, 좀비가 붙으면 물러나고, 아니면 옆으로 조금씩
            if (!visible) MoveTo(_lastSeen, runSpeed);
            else if (zombie && dist < 3.5f) MoveAway(aimPoint, runSpeed);
            else if (dist > preferred * 1.35f) MoveTo(aimPoint, runSpeed * 0.85f);
            else if (now >= _nextMove)
            {
                _nextMove = now + Random.Range(1.6f, 3.4f);
                Vector3 side = Vector3.Cross(Vector3.up, (aimPoint - transform.position).normalized) * (Random.value < 0.5f ? -1f : 1f);
                Vector3 p = transform.position + side * Random.Range(1.5f, 3.5f);
                if (dist < preferred * 0.6f && !zombie) p -= (aimPoint - transform.position).normalized * 2f;
                if (Random.value < 0.25f) StopMoving();
                else if (NavMesh.SamplePosition(p, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) MoveTo(hit.position, walkSpeed * 1.3f);
            }

            // 몸은 목표 쪽 (8방향 걸음 클립이 옆걸음/뒷걸음을 그린다)
            Face(_lastSeen, dt);

            // 사격
            if (!visible || w == null || _reloadEnd > 0f || now < _nextShot) return;
            float err = Mathf.Abs(Mathf.DeltaAngle(_aimYaw, YawTo(aimPoint))) + Mathf.Abs(Mathf.DeltaAngle(_aimPitch, PitchTo(aimPoint)));
            if (err > 8f) return;
            if (_burstLeft <= 0f)
            {
                if (now < _nextBurst) return;
                _burstLeft = w.fireMode == FireMode.Auto ? Random.Range(3, 6) : 1;
            }
            Fire(w, aimPoint, dist);
            _burstLeft--;
            float interval = Mathf.Max(w.FireInterval, w.fireMode == FireMode.Auto ? 0.11f : Random.Range(0.4f, 0.8f));
            _nextShot = now + interval;
            if (_burstLeft <= 0f) _nextBurst = now + Random.Range(0.6f, 1.3f);
        }

        static float PreferredRange(WeaponData w)
        {
            if (w == null) return 10f;
            if (w.pellets > 1) return 7f;
            if (w.penetration >= 4) return 26f; // 헌팅 라이플
            if (w.penetration >= 2) return 18f; // 돌격소총
            return w.slot == WeaponSlot.Secondary ? 11f : 13f;
        }

        void MoveTo(Vector3 p, float speed)
        {
            if (!_agent.enabled || !_agent.isOnNavMesh) return;
            _agent.isStopped = false;
            _agent.speed = speed;
            if ((_agent.destination - p).sqrMagnitude > 0.5f || !_agent.hasPath) _agent.SetDestination(p);
        }

        void MoveAway(Vector3 from, float speed)
        {
            Vector3 away = transform.position - from;
            away.y = 0f;
            Vector3 p = transform.position + away.normalized * 4f;
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 2f, NavMesh.AllAreas)) MoveTo(hit.position, speed);
        }

        void StopMoving()
        {
            if (_agent.enabled && _agent.isOnNavMesh) _agent.isStopped = true;
        }

        void Face(Vector3 point, float dt)
        {
            Vector3 d = point - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), turnSpeed * dt);
        }

        float YawTo(Vector3 p)
        {
            Vector3 d = p - AimOrigin;
            return Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
        }

        float PitchTo(Vector3 p)
        {
            Vector3 d = p - AimOrigin;
            return -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
        }

        // 사격 기준점 (오른쪽 어깨 근처). 트레이서는 각 피어가 자기 총구에서 그린다
        Vector3 AimOrigin => transform.position + Vector3.up * 1.42f + transform.right * 0.18f;

        // 조준: 교전 중이면 목표, 경계 중이면 그 지점, 아니면 몸 앞 (총구 관성은 SmoothDamp)
        void UpdateAim(float dt)
        {
            float wantYaw, wantPitch;
            if (_local.mode == Mode.Combat && _target != null) { Vector3 p = TargetPoint(false); wantYaw = YawTo(p); wantPitch = PitchTo(p); }
            else if (_local.mode == Mode.Alert || _local.mode == Mode.Search)
            {
                Vector3 p = _local.mode == Mode.Alert ? _alertPoint : _lastSeen;
                wantYaw = YawTo(p);
                wantPitch = 0f;
                if (_local.mode == Mode.Alert) Face(p, dt);
            }
            else { wantYaw = transform.eulerAngles.y; wantPitch = 12f; } // 총구를 살짝 내리고
            _aimYaw = Mathf.SmoothDampAngle(_aimYaw, wantYaw, ref _aimYawVel, aimSmoothTime, 600f, dt);
            _aimPitch = Mathf.SmoothDampAngle(_aimPitch, Mathf.Clamp(wantPitch, -60f, 60f), ref _aimPitchVel, aimSmoothTime, 600f, dt);
            if (Time.time >= _nextAimSend)
            {
                _nextAimSend = Time.time + 0.1f;
                Vector2 a = new Vector2(_aimYaw, _aimPitch);
                if (Mathf.Abs(Mathf.DeltaAngle(a.x, _aimNet.Value.x)) > 1.5f || Mathf.Abs(a.y - _aimNet.Value.y) > 1.5f) _aimNet.Value = a;
            }
        }

        void SetMode(Mode m)
        {
            if (_local.mode == m) return;
            _local.mode = m;
            if (m == Mode.Idle) _nextMove = Time.time + Random.Range(1f, 3f);
            Publish();
        }

        // ---------------- 사격 (서버) ----------------

        static readonly List<Vector3> ShotEnds = new List<Vector3>();
        static readonly List<byte> ShotKinds = new List<byte>();

        void Fire(WeaponData w, Vector3 aimPoint, float dist)
        {
            _ammo--;
            Vector3 origin = AimOrigin;
            Vector3 baseDir = Quaternion.Euler(_aimPitch, _aimYaw, 0f) * Vector3.forward;
            // 오차: 기본 + 거리 + 목표가 빠르면 (생존자 스프린트 등) + 내가 움직이면
            float targetSpeed = _target is Survivor s && s.Motor != null ? s.Motor.PlanarVelocity.magnitude : 0f;
            float spread = spreadBase + spreadPer10m * dist / 10f + targetSpeed * 0.35f + _agent.velocity.magnitude * 0.4f;
            if (w.pellets > 1) spread = Mathf.Max(spread * 0.6f, w.hipSpread);
            ShotEnds.Clear();
            ShotKinds.Clear();
            for (int i = 0; i < w.pellets; i++)
            {
                Vector2 r = Random.insideUnitCircle * spread;
                Vector3 dir = Quaternion.AngleAxis(r.x, Vector3.up) * Quaternion.AngleAxis(r.y, Vector3.Cross(baseDir, Vector3.up).normalized) * baseDir;
                Ray(origin, dir, w, out Vector3 end, out byte kind);
                ShotEnds.Add(end);
                ShotKinds.Add(kind);
            }
            ShotFx(w, ShotEnds, ShotKinds);
            if (IsSpawned && Net.IsOnline) ShotRpc(_local.weapon, ShotEnds.ToArray(), ShotKinds.ToArray());
            Noise.Emit(transform.position, Noise.GunshotRadius, null, this);
            if (_ammo <= 0) StartReload(w);
        }

        void Ray(Vector3 origin, Vector3 dir, WeaponData w, out Vector3 end, out byte kind)
        {
            end = origin + dir * w.range;
            kind = 0;
            int n = PhysicsUtil.RaycastAllSorted(origin, dir, w.range, Layers.ShootMask, out RaycastHit[] hits);
            int pen = w.penetration;
            IDamageable last = null;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider.transform.IsChildOf(transform)) continue;
                IDamageable t = Hitbox.Resolve(h.collider, out Hitbox hb);
                if (t == null)
                {
                    end = h.point;
                    kind = 1;
                    return;
                }
                if (t == last || !t.IsAlive) continue;
                last = t;
                if (t.Team == Team.Neutral) { end = h.point; kind = 2; return; }
                // 같은 편 사람은 맞히지 않는다 (사선은 Fire 전에 거르지 않으므로 그냥 통과)
                if (t is Component tc && tc.TryGetComponent(out HumanNPC other) && !CanHurt(other)) continue;
                float amount = w.damage * (hb != null ? hb.damageMultiplier : 1f);
                if (t.Team == Team.Survivor) amount = w.damage * survivorDamageScale * (w.pellets > 1 ? 0.6f : 1f); // 생존자는 부위 배율 없이 (산탄은 더 줄임)
                t.TakeDamage(new DamageInfo
                {
                    amount = amount, type = DamageType.Bullet, point = h.point, direction = dir,
                    attacker = gameObject, attackerTeam = Team.Human, headshot = hb != null && hb.isHead,
                    part = hb != null ? hb.Part : BodyPart.None, stagger = t.Team == Team.Survivor ? 0f : w.stagger,
                });
                end = h.point;
                kind = 3;
                if (t.Team == Team.Survivor || pen-- <= 0) return;
            }
        }

        bool CanHurt(HumanNPC other) => other != this && other.faction != faction;

        [Rpc(SendTo.NotServer)]
        void ShotRpc(sbyte weapon, Vector3[] ends, byte[] kinds)
        {
            WeaponData w = GameDatabase.I != null ? GameDatabase.I.WeaponAt(weapon) : null;
            if (w == null) return;
            ShotEnds.Clear(); ShotEnds.AddRange(ends);
            ShotKinds.Clear(); ShotKinds.AddRange(kinds);
            ShotFx(w, ShotEnds, ShotKinds);
        }

        // 모든 피어: 섬광·총성·트레이서·착탄 (총구는 표현 모델 기준)
        void ShotFx(WeaponData w, List<Vector3> ends, List<byte> kinds)
        {
            WeaponModel gun = TryGetComponent(out HumanNpcModel model) ? model.Gun : null;
            Vector3 muzzle = gun != null && gun.muzzle != null ? gun.muzzle.position : AimOrigin;
            if (gun != null)
            {
                gun.PlayFlash();
                gun.Eject(w);
            }
            Sfx.PlayGunshot(w.sounds, muzzle);
            if (w.pellets > 1 && w.sounds.cycle != null) Sfx.PlayAttached(w.sounds.cycle, transform, Vector3.up * 1.3f, 1f, 1f, w.sounds.cycleDelay);
            for (int i = 0; i < ends.Count; i++)
            {
                Vector3 e = ends[i];
                Vector3 n = (muzzle - e).normalized;
                switch (kinds[i])
                {
                    case 1: FX.Impact(e, n, Surface.Environment); Sfx.Play(Sfx.Bank.bulletConcrete, e + n * 0.1f); break;
                    case 2: FX.Impact(e, n, Surface.Environment); Sfx.Play(Sfx.Bank.bulletMetal, e + n * 0.1f); break;
                    case 3: FX.Impact(e, n, Surface.Flesh); Sfx.Play(Sfx.Bank.bulletFlesh, e); break;
                }
                if (i == 0 || w.pellets <= 3 || i % 3 == 0) FX.Tracer(muzzle, e, new Color(1f, 0.8f, 0.5f, 0.75f));
            }
        }

        void StartReload(WeaponData w)
        {
            float time = w.shellReload ? w.shellReloadTime * Mathf.Min(4, w.magazineSize) : w.reloadTime;
            float now = Net.Now;
            _reloadEnd = Time.time + time;
            _local.reloadStart = now;
            _local.reloadEnd = now + time;
            Publish();
            ReloadStarted?.Invoke(time);
        }

        void UpdateReload()
        {
            if (_reloadEnd < 0f || Time.time < _reloadEnd) return;
            _reloadEnd = -1f;
            WeaponData w = Weapon;
            _ammo = w != null ? Mathf.Max(1, w.magazineSize) : 0;
            _local.reloadStart = -1f;
            Publish();
        }

        // ---------------- 반응 (서버) ----------------

        void OnDamaged(DamageInfo info)
        {
            if (IsDead) return;
            Survivor shooter = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            if (info.attackerTeam == Team.Survivor && shooter != null)
            {
                if (!_local.hostile) Provoke(shooter, info.amount);
                else
                {
                    SetTarget(shooter, Time.time);
                    CallGroup(shooter.Position);
                }
            }
            else if (info.attacker != null)
            {
                if (info.attacker.TryGetComponent(out CommonInfected z)) SetTarget(z, Time.time);
                else if (info.attacker.TryGetComponent(out SpecialInfected sp)) SetTarget(sp, Time.time);
            }
            SurvivorVoice v = VoiceSet;
            if (_health.IsAlive && v != null) NetFx.SoundAttached(v.hurt, this, Vector3.up * 1.6f);
        }

        // 중립: 처음 맞으면 경고("쏘지 마!") — 같은 연사(1.2초 안)는 한 번으로 친다(그 안에 누적 40 이상이면 바로 적대).
        // 경고 뒤 20초 안에 다시 맞으면 무리 전체가 적대로
        void Provoke(Survivor shooter, float amount)
        {
            float now = Time.time;
            bool fresh = now - _warnedAt > 20f;
            if (fresh) _provoke = 0f;
            _provoke += amount;
            if (fresh)
            {
                _warnedAt = now;
                BeginAlert(shooter.Position, now);
                NetFx.ToastTo(shooter, "중립 생존자: \"쏘지 마! 한 번만 더 쏘면 가만 안 둬!\"", 3f);
                return;
            }
            if (now - _warnedAt < 1.2f && _provoke < 40f) return;
            int n = 0;
            foreach (HumanNPC h in All)
            {
                if (h.IsDead || h.faction != faction || h._local.hostile) continue;
                bool same = groupId != 0 ? h.groupId == groupId : (h.transform.position - transform.position).sqrMagnitude < 30f * 30f;
                if (!same && h != this) continue;
                h.BecomeHostile(shooter);
                n++;
            }
            if (n > 0) NetFx.Toast("중립 생존자들이 적대적으로 변했다!", 3.5f);
        }

        public void BecomeHostile(Survivor by)
        {
            if (!Auth || IsDead) return;
            _local.hostile = true;
            Publish();
            if (by != null) SetTarget(by, Time.time);
        }

        public void Shove(Vector3 direction, GameObject by)
        {
            if (!Auth || IsDead) return;
            _staggerUntil = Time.time + 0.5f;
            StopMoving();
            direction.y = 0f;
            if (_agent.enabled && _agent.isOnNavMesh) _agent.Move(direction.normalized * 0.6f);
        }

        void OnDied(DamageInfo info)
        {
            _local.mode = Mode.Dead;
            _local.deadAt = Net.Now;
            _local.reloadStart = -1f;
            Publish();
            if (_agent.enabled) { _agent.isStopped = true; _agent.enabled = false; }
            SurvivorVoice v = VoiceSet;
            if (v != null) NetFx.SoundAttached(v.death, this, Vector3.up * 1.6f);
            NetFx.BloodBurst(info.point, info.direction, 14);
            // 무기를 떨군다 (주울 수 있음)
            WeaponData w = Weapon;
            if (w != null && Net.IsAuthority)
                WeaponPickup.SpawnDropped(w, transform.position + transform.forward * 0.4f + Vector3.up * 0.3f, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f));
            Invoke(nameof(RemoveCorpse), corpseLifetime);
        }

        void RemoveCorpse() => Net.Despawn(gameObject);

        SurvivorVoice VoiceSet => Sfx.Bank == null ? null : TryGetComponent(out HumanNpcModel m) && m.female ? Sfx.Bank.voiceHigh : Sfx.Bank.voiceLow;
    }
}
