using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 생존자 봇: 플레이어와 같은 모터/무기(드래그 관성 포함)를 코드로 조종한다.
    // 우선순위: 다운 중 사격 > 팀원 소생 > 회복 > (전투 + 추종) > 아이템 줍기
    // 네트워크: 서버에서만 켜진다 (봇 슬롯 = 서버 소유). 플레이어가 그 슬롯으로 들어오면 꺼지고, 나가면 다시 켜진다.
    // 리더는 가장 앞서 있는 플레이어 (모두 봇이거나 플레이어가 죽었으면 살아있는 다른 생존자).
    // 숨은 역할(모닥불, GameRules.HiddenRoles): 협동 규칙 그대로 감염자와 싸우되 리더 대신 기지 모닥불 둘레를 지키고(Holdout.GuardPoint), 나를 쏜 생존자에게 10초 반격.
    // PVP 경기장(데스매치, GameRules.PvpArena): 리더 없이 혼자 — 무기·탄약·회복템·장비를 주우며 맵을 돌아다니고, 보이는 다른 생존자를 공격한다
    //   (사람보다 느린 반응·큰 조준 오차, 휴전 중엔 생존자를 쏘지 않는다). UpdatePvp 가 따로 돌린다
    [RequireComponent(typeof(SurvivorMotor))]
    public class SurvivorBot : MonoBehaviour
    {
        [Header("Formation")]
        [Tooltip("리더 기준 대형 위치 (x = 오른쪽, z = 앞)")]
        public Vector3 formationOffset = new Vector3(-1.8f, 0f, -1.8f);
        public float followSlack = 2.5f;
        public float sprintDistance = 15f;
        public float teleportDistance = 60f;

        [Header("Body Rotation")]
        [Tooltip("이동/목표 방향으로 도는 속도 (지수 스무딩)")]
        public float turnSharpness = 10f;
        [Tooltip("총-몸 각도 한계를 넘어 몸을 돌릴 때의 속도")]
        public float combatTurnSharpness = 20f;

        [Header("Combat")]
        public float engageRange = 30f;

        static bool Sneaking(Survivor leader) => leader != null && leader.Motor != null && leader.Motor.IsCrouching;

        static bool SleeperWarnedNear(Vector3 p, float radius)
        {
            float r2 = radius * radius;
            foreach (CommonInfected z in CommonInfected.All)
                if (z.SleepWarned && (z.transform.position - p).sqrMagnitude < r2) return true;
            return false;
        }
        public float aimRange = 12f;
        public float shoveRange = 1.3f;
        [Tooltip("조준 오차 초기값 (m) → 시간에 따라 줄어듦")]
        public float aimErrorStart = 0.7f;
        public float aimErrorSettle = 0.35f;
        [Range(0f, 1f)] public float headshotChance = 0.3f;
        [Tooltip("총구가 조준점과 이 각도 이내여야 쏜다 (드래그가 따라붙은 뒤)")]
        public float fireAngleTolerance = 3f;
        public Vector2 semiAutoDelay = new Vector2(0.12f, 0.3f);

        [Header("PVP")]
        public float pvpEngageRange = 45f;
        [Tooltip("팀 라운드전 다운: 이 거리 안의 다운된 팀원을 소생하러 간다 (m)")]
        public float pvpReviveRange = 35f;
        [Tooltip("다른 생존자를 겨눌 때 조준 오차 초기값 (m) — 좀비보다 크게")]
        public float pvpAimErrorStart = 1.2f;
        public float pvpAimErrorSettle = 0.6f;
        [Tooltip("생존자를 처음 발견하고 쏘기 시작할 때까지 (초)")]
        public Vector2 pvpReaction = new Vector2(0.35f, 0.75f);
        [Range(0f, 1f)] public float pvpHeadshotChance = 0.15f;
        public float pvpLootRadius = 30f;

        [Header("Support")]
        public float healThreshold = 40f;
        public float pillsThreshold = 50f;
        public float safeRadius = 10f;
        public float itemSearchRadius = 10f;

        public string CurrentActivity { get; private set; } = "";

        SurvivorMotor _motor;
        WeaponHandler _weapons;
        PlayerController _pc; // 꺼져 있어도 총-몸 각도 한계값만 읽는다
        SurvivorHealth _health;
        SurvivorItems _items;
        Interactor _interactor;
        Survivor _self;

        NavMeshPath _path;
        Vector3[] _corners = new Vector3[0];
        int _cornerIndex;
        Vector3 _pathGoal;
        float _nextRepath;

        // 현재 교전 대상 (커먼 좀비 또는 특수 감염자)
        Transform _target;
        Health _targetHealth;
        SpecialInfected _targetSpecial;
        CommonInfected _targetCommon;
        bool _aimHead;
        Vector3 _aimError;
        float _nextTargetScan, _nextSemiShot;

        float _stuckTimer;
        Vector3 _lastPos;

        // PVP: 겨누는 생존자, 사격 시작 시각(반응), 배회 목표, 옆걸음 방향
        Survivor _targetSurvivor;
        CharacterController _targetController;
        float _fireReadyAt;
        // 숨은 역할: 나를 쏜 생존자 (그 시각까지 반격)
        Survivor _grudge;
        float _grudgeUntil;
        Vector3 _roamGoal;
        bool _hasRoamGoal;
        float _roamUntil, _nextStrafe, _strafeSign = 1f;
        static readonly List<Interactable> LootCache = new List<Interactable>();
        static float _lootCacheAt = -99f;

        static readonly Collider[] ItemBuffer = new Collider[64];

        void Awake()
        {
            _motor = GetComponent<SurvivorMotor>();
            _weapons = GetComponent<WeaponHandler>();
            _pc = GetComponent<PlayerController>();
            _health = GetComponent<SurvivorHealth>();
            _items = GetComponent<SurvivorItems>();
            _interactor = GetComponent<Interactor>();
            _self = GetComponent<Survivor>();
            _path = new NavMeshPath();
            if (_health != null) _health.Damaged += info =>
            {
                if (!GameRules.HiddenRoles || info.attacker == null || info.attackerTeam != Team.Survivor) return;
                var a = info.attacker.GetComponent<Survivor>();
                if (a == null || a == _self) return;
                _grudge = a;
                _grudgeUntil = Time.time + 10f;
            };
            if (_health != null) _health.Incapacitated += () =>
            {
                if (!enabled) return; // 플레이어가 조종 중이면 PlayerController 가 처리
                _items?.Holster();
                _interactor?.CancelHold();
                // 권총은 벨트가 있을 때만 WeaponHandler 가 꺼낸다
            };
        }

        void OnDisable()
        {
            if (_motor != null) _motor.SetMoveInput(Vector3.zero, false, false);
            if (_weapons != null) _weapons.TriggerHeld = _weapons.TriggerPressed = false;
            if (_interactor != null && _interactor.HoldTarget is ReviveTarget) _interactor.CancelHold();
        }

        void Update()
        {
            if (_health != null && _health.IsDead)
            {
                _motor.SetMoveInput(Vector3.zero, false, false);
                _weapons.TriggerHeld = _weapons.TriggerPressed = false;
                return;
            }
            float dt = Time.deltaTime;
            float now = Time.time;
            if (GameRules.PvpArena)
            {
                UpdatePvp(dt, now);
                return;
            }
            Survivor leader = Survivor.Leader;
            if (leader == null || leader == _self) leader = FirstOtherAlive();
            Holdout holdout = Holdout.I;
            if (holdout != null) leader = null; // 모닥불: 리더 대신 기지를 지킨다

            ScanTarget(now);
            Vector3 move = Vector3.zero;
            bool sprint = false;
            bool wantFire = false;
            bool busy = false;

            if (_health != null && _health.IsPinned)
            {
                _motor.SetMoveInput(Vector3.zero, false, false);
                // 권총 벨트: 스모커에게 끌려가는 동안 권총으로 쏜다
                if (_health.IsBeingPulled && _weapons.SidearmAllowed && HasTarget)
                {
                    CurrentActivity = "끌려가며 사격";
                    DriveWeapons(now, dt, true, false, leader);
                    return;
                }
                // 제압당함: 팀원을 기다린다
                CurrentActivity = "잡힘";
                _weapons.TriggerHeld = _weapons.TriggerPressed = false;
                return;
            }
            if (_health != null && _health.IsIncapacitated)
            {
                CurrentActivity = "다운";
            }
            else if (TryRescue(ref move)) { }
            else if (TryRevive(dt, ref move, ref busy)) { }
            else if (TryHeal(dt, ref busy)) { }
            else
            {
                if (_items != null && _items.Equipped != ItemType.None && !_items.IsUsing) _items.Holster();
                if (!TryFetchItem(leader, ref move))
                {
                    if (holdout != null) GuardBase(holdout, ref move, ref sprint);
                    else FollowLeader(leader, ref move, ref sprint);
                }
            }

            wantFire = !busy && HasTarget;
            if (wantFire) sprint = false;
            // 은신: 리더가 앉아 있으면 따라 앉는다 (앉은 생존자는 좀비 경계도가 늦게 찬다)
            bool sneak = Sneaking(leader) && !wantFire;
            if (sneak) sprint = false;
            // 잠든 좀비가 경고 인식 중이면 (근처 10m) 멈춰 선다 (GTFO 식 — 그때 움직이면 깬다)
            if (!wantFire && SleeperWarnedNear(transform.position, 10f))
            {
                move = Vector3.zero;
                sprint = false;
                CurrentActivity = "경고 인식 — 정지";
            }
            DriveWeapons(now, dt, wantFire, sprint, leader);
            _motor.SetMoveInput(move, sprint, sneak);
            UpdateFacing(move, dt);
            CheckStuck(move, dt, leader);
        }

        Survivor FirstOtherAlive()
        {
            foreach (Survivor s in Survivor.All)
                if (s != _self && s.IsAlive) return s;
            return null;
        }

        // ---------------- Combat ----------------

        bool HasTarget => _target != null && _targetHealth != null && _targetHealth.IsAlive;

        void ScanTarget(float now)
        {
            if (now < _nextTargetScan) return;
            _nextTargetScan = now + Random.Range(0.2f, 0.3f);

            Vector3 eye = _self.HeadPosition;
            Transform best = null;
            Health bestHealth = null;
            SpecialInfected bestSpecial = null;
            CommonInfected bestCommon = null;
            Survivor bestSurvivor = null;
            float bestScore = float.MaxValue;
            float range2 = engageRange * engageRange;

            // 숨은 역할(모닥불): 나를 쏜 생존자에게 반격 (10초, 서 있고 보일 때만 — 다운된 사람은 마무리하지 않는다)
            Survivor g = _grudge;
            if (GameRules.HiddenRoles && g != null && Time.time < _grudgeUntil && g.IsAlive && !g.IsIncapacitated &&
                (g.Position - transform.position).sqrMagnitude < range2 && PhysicsUtil.CanSee(eye, g.ChestPosition))
            {
                best = g.transform;
                bestHealth = g.SurvivorHealth;
                bestSurvivor = g;
                bestScore = -1f;
            }

            // 특수 감염자 우선 (팀원을 제압 중이면 최우선)
            foreach (SpecialInfected sp in SpecialInfected.All)
            {
                if (sp.IsDead) continue;
                Vector3 p = sp.transform.position;
                float d2 = (p - transform.position).sqrMagnitude;
                if (d2 > range2 * 1.7f) continue;
                if (!PhysicsUtil.CanSee(eye, p + Vector3.up * 1f)) continue;
                float score = sp.Pinned != null ? 0f : d2 * 0.4f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = sp.transform;
                    bestHealth = sp.Health;
                    bestSpecial = sp;
                    bestCommon = null;
                }
            }

            // 적대적인 인간형 적 (총을 쏘므로 일반 좀비보다 먼저, 중립은 쏘지 않는다)
            foreach (HumanNPC h in HumanNPC.All)
            {
                if (!h.IsAlive || !h.HostileToSurvivors) continue;
                float d2 = (h.Position - transform.position).sqrMagnitude;
                if (d2 > range2 * 2f) continue;
                if (!PhysicsUtil.CanSee(eye, h.ChestPosition)) continue;
                float score = d2 * 0.5f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = h.transform;
                    bestHealth = h.Health;
                    bestSpecial = null;
                    bestCommon = null;
                }
            }

            foreach (CommonInfected z in CommonInfected.All)
            {
                Vector3 zp = z.transform.position;
                float d2 = (zp - transform.position).sqrMagnitude;
                if (d2 > range2) continue;
                // 추적 중이거나 가까운 좀비를 우선 (배회 좀비는 가까울 때만 — 리더가 몰래 다가가는 중이면 바로 붙었을 때만)
                if (z.IsSleeping || (z.IsCalm && d2 > (Sneaking(Survivor.Leader) ? 4f : 36f))) continue; // 잠든 좀비는 건드리지 않는다
                if (!PhysicsUtil.CanSee(eye, z.AimPoint(false))) continue;
                float score = d2 * (z.CurrentState == CommonInfected.State.Attack ? 0.3f : 1f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = z.transform;
                    bestHealth = z.GetComponent<Health>();
                    bestSpecial = null;
                    bestCommon = z;
                }
            }

            if (best != _target)
            {
                _target = best;
                _targetHealth = bestHealth;
                _targetSpecial = bestSpecial;
                _targetCommon = bestCommon;
                _targetSurvivor = bestSurvivor;
                _targetController = bestSurvivor != null ? bestSurvivor.GetComponent<CharacterController>() : null;
                _aimHead = bestSpecial == null && Random.value < headshotChance;
                _aimError = Random.insideUnitSphere * aimErrorStart;
            }
        }

        // 조준점: 헌터가 누군가를 깔고 있으면 낮게, 큰 탱크는 체격에 맞춰
        Vector3 TargetAimPoint()
        {
            if (_targetCommon != null && _targetCommon.transform == _target) return _targetCommon.AimPoint(_aimHead);
            // PVP 생존자: 캡슐 기준 (앉거나 엎드리면 낮아진다)
            if (_targetSurvivor != null && _targetController != null && _targetSurvivor.transform == _target)
            {
                Bounds b = _targetController.bounds;
                return _aimHead ? new Vector3(b.center.x, b.max.y - 0.15f, b.center.z) : b.center + Vector3.up * b.extents.y * 0.2f;
            }
            float scale = _target.lossyScale.y;
            float height = _aimHead ? 1.62f : 1.15f;
            if (_targetSpecial != null && _targetSpecial.Type == SpecialType.Hunter && _targetSpecial.Pinned != null) height = 0.8f;
            return _target.position + Vector3.up * (height * scale);
        }

        void DriveWeapons(float now, float dt, bool wantFire, bool sprint, Survivor leader)
        {
            WeaponHandler w = _weapons;
            w.Lowered = sprint && _motor.IsSprinting;
            w.MoveSpeed01 = Mathf.Clamp01(_motor.PlanarVelocity.magnitude / _motor.runSpeed);
            w.Crouching = _motor.IsCrouching || (_health != null && _health.IsIncapacitated);
            w.Airborne = !_motor.IsGrounded;
            w.TriggerHeld = false;
            w.TriggerPressed = false;

            if (!HasTarget)
            {
                w.IsAiming = false;
                // 할 일 없으면 리더가 보는 방향 멀리를 본다
                Vector3 fwd = leader != null ? leader.transform.forward : transform.forward;
                w.AimPoint = transform.position + Vector3.up * 1.4f + fwd * 15f;
                // 기본 재장전은 남은 탄을 버리므로 거의 비었을 때만 (탄 보존 벨트면 절반)
                if (w.Current != null && w.Current.magazine < w.Current.data.magazineSize * (w.RetainsAmmo || w.Current.data.infiniteReserve ? 0.5f : 0.2f)) w.RequestReload();
                return;
            }

            // 사람다운 조준: 오차가 시간에 따라 줄어든다 (PVP 생존자는 더 천천히, 덜 정확하게)
            bool vsSurvivor = _targetSurvivor != null;
            _aimError = Vector3.Lerp(_aimError, Random.insideUnitSphere * (vsSurvivor ? 0.18f : 0.08f),
                1f - Mathf.Exp(-dt / (vsSurvivor ? pvpAimErrorSettle : aimErrorSettle)));
            Vector3 point = TargetAimPoint() + _aimError;
            w.AimPoint = point;
            float dist = Vector3.Distance(transform.position, _target.position);
            w.IsAiming = dist > aimRange && !sprint;

            if (!wantFire) return;
            // 근접무기(플레이어 슬롯을 넘겨받은 경우): 주무기가 있으면 바꾸고, 없으면 붙었을 때만 휘두른다
            if (w.Current != null && w.Current.data.melee)
            {
                if (w.GetSlot(WeaponSlot.Primary) != null && (_health == null || !_health.IsIncapacitated)) w.Equip(WeaponSlot.Primary);
                else if (dist <= w.Current.data.meleeRange + 0.4f) w.TriggerHeld = true;
                return;
            }
            if (dist < shoveRange && Vector3.Angle(transform.forward, _target.position - transform.position) < 60f && (_health == null || !_health.IsPinned))
            {
                w.TryShove();
                return;
            }

            if (w.Current == null) return;
            if (w.Current.magazine == 0)
            {
                w.RequestReload();
                return;
            }
            if (w.AimError > fireAngleTolerance || !LineOfFireClear(point)) return;

            if (w.Current.data.fireMode == FireMode.Auto) w.TriggerHeld = true;
            else if (now >= _nextSemiShot)
            {
                w.TriggerPressed = true;
                _nextSemiShot = now + w.Current.data.FireInterval + Random.Range(semiAutoDelay.x, semiAutoDelay.y);
            }
        }

        // 사선에 (서 있는) 다른 생존자가 있으면 쏘지 않는다
        bool LineOfFireClear(Vector3 point)
        {
            Vector3 from = _weapons.MuzzlePosition;
            Vector3 d = point - from;
            if (AlarmCarInLine(from, d.normalized)) return false;
            if (NeutralHumanInLine(from, d)) return false;
            // PVP 개인전: 사선의 생존자는 모두 적 / 팀전: 같은 팀이 사선에 있으면 쏘지 않는다
            if ((GameRules.PvpArena && !GameRules.Teams) || !PhysicsUtil.Raycast(from, d.normalized, d.magnitude, 1 << Layers.Survivor, transform, out RaycastHit hit)) return true;
            var s = hit.collider.GetComponent<Survivor>();
            if (GameRules.PvpArena) return s == null || GameRules.Enemies(_self, s);
            if (s != null && s == _targetSurvivor) return true; // 숨은 역할: 반격 대상
            return s != null && (s.IsIncapacitated || s.IsPinned);
        }

        // 중립 인간형 적이 사선(목표까지, 반경 0.6m)에 있으면 쏘지 않는다 (맞히면 무리 전체가 적대로)
        bool NeutralHumanInLine(Vector3 from, Vector3 d)
        {
            float len = d.magnitude;
            if (len < 0.01f) return false;
            Vector3 dir = d / len;
            foreach (HumanNPC h in HumanNPC.All)
            {
                if (!h.IsAlive || h.HostileToSurvivors) continue;
                Vector3 to = h.ChestPosition - from;
                float along = Vector3.Dot(to, dir);
                if (along < 0f || along > len + 1f) continue;
                if ((to - dir * along).sqrMagnitude < 0.36f) return true;
            }
            return false;
        }

        // 빗나간 탄/관통탄이 경보차를 울리지 않게: 탄퍼짐 원뿔(+차의 겉보기 크기) 안에 보이는 경보차가 있으면 쏘지 않는다
        bool AlarmCarInLine(Vector3 from, Vector3 dir)
        {
            float range = _weapons.Current != null ? _weapons.Current.data.range : 100f;
            float cone = _weapons.CurrentSpread + 1.5f;
            foreach (CarAlarm a in CarAlarm.All)
            {
                if (a.Triggered) continue;
                Vector3 to = a.transform.position + Vector3.up * 0.8f - from;
                float dist = to.magnitude;
                if (dist > range || dist < 0.5f) continue;
                if (Vector3.Angle(dir, to) > cone + Mathf.Atan2(2.4f, dist) * Mathf.Rad2Deg) continue;
                // 벽 너머라면 괜찮다
                if (!Physics.Raycast(from, to / dist, out RaycastHit hit, dist, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore) ||
                    hit.collider.GetComponentInParent<CarAlarm>() == a) return true;
            }
            return false;
        }

        // 제압당한 팀원 구출: 가까우면 달려가 밀친다 (헌터는 헌터를, 스모커는 끌려가는 팀원을). 멀면 사격에 맡긴다
        bool TryRescue(ref Vector3 move)
        {
            foreach (Survivor s in Survivor.All)
            {
                if (s == _self || !s.IsPinned) continue;
                SpecialInfected pinner = s.SurvivorHealth.PinnedBy;
                if (pinner == null || Vector3.Distance(transform.position, pinner.transform.position) > 10f) continue;

                CurrentActivity = "구출";
                bool smoker = pinner.Type == SpecialType.Smoker;
                Vector3 spot = smoker ? s.Position : pinner.transform.position;
                float reach = smoker ? 0.7f : shoveRange;
                if (FlatDistance(transform.position, spot) > reach)
                {
                    move = PathDirection(spot, out _);
                    return true;
                }
                _weapons.TryShove();
                return true;
            }
            return false;
        }

        // ---------------- Support ----------------

        bool TryRevive(float dt, ref Vector3 move, ref bool busy)
        {
            if (_interactor == null) return false;
            SurvivorHealth downed = null;
            float best = float.MaxValue;
            foreach (Survivor s in Survivor.All)
            {
                // PVP(팀 라운드전 다운)는 우리 팀만
                if (s == _self || !s.IsIncapacitated || GameRules.Enemies(_self, s)) continue;
                float d = (s.Position - transform.position).sqrMagnitude;
                if (GameRules.PvpArena && d > pvpReviveRange * pvpReviveRange) continue;
                if (d < best)
                {
                    best = d;
                    downed = s.SurvivorHealth;
                }
            }
            if (downed == null)
            {
                if (_interactor.HoldTarget is ReviveTarget) _interactor.CancelHold();
                return false;
            }

            CurrentActivity = "소생";
            if (_interactor.IsHolding)
            {
                busy = true;
                _interactor.TickHold(dt);
                return true;
            }
            float dist = Mathf.Sqrt(best);
            if (dist > 1.3f)
            {
                move = PathDirection(downed.transform.position, out float remaining);
                return true;
            }
            var revive = downed.GetComponentInChildren<ReviveTarget>();
            if (revive != null)
            {
                _interactor.BeginUse(revive);
                busy = _interactor.IsHolding;
            }
            return true;
        }

        bool TryHeal(float dt, ref bool busy)
        {
            if (_items == null || _health == null) return false;
            if (_items.IsUsing)
            {
                busy = true;
                CurrentActivity = "치료";
                bool other = _items.UsingOnOther;
                _items.Tick(!other, other, dt);
                return true;
            }

            bool safe = NoThreatWithin(safeRadius);
            if (_items.HasPills && _health.Total < pillsThreshold)
            {
                _items.Equip(ItemType.Pills);
                _items.Tick(true, false, dt);
                busy = true;
                return true;
            }
            if (_items.HasMedkit && safe)
            {
                if (_health.Total < healThreshold)
                {
                    _items.Equip(ItemType.Medkit);
                    _items.Tick(true, false, dt);
                    busy = _items.IsUsing;
                    return busy;
                }
                // 체력이 넉넉하면 빈사 상태 팀원 치료 (PVP 엔 팀원이 없다)
                SurvivorHealth weak = GameRules.PvpArena ? null : WeakTeammateNearby();
                if (weak != null && _health.Total > 60f)
                {
                    Vector3 to = weak.transform.position - transform.position;
                    to.y = 0f;
                    transform.rotation = Quaternion.LookRotation(to);
                    _weapons.AimPoint = weak.transform.position + Vector3.up;
                    _items.Equip(ItemType.Medkit);
                    _items.Tick(false, true, dt);
                    busy = _items.IsUsing;
                    return busy;
                }
            }
            return false;
        }

        SurvivorHealth WeakTeammateNearby()
        {
            foreach (Survivor s in Survivor.All)
            {
                if (s == _self || s.SurvivorHealth == null) continue;
                SurvivorHealth h = s.SurvivorHealth;
                if (h.IsDead || h.IsIncapacitated || h.Total >= 30f) continue;
                if (s.Items != null && s.Items.HasMedkit) continue;
                if (Vector3.Distance(s.Position, transform.position) < 2f) return h;
            }
            return null;
        }

        bool NoThreatWithin(float radius)
        {
            float r2 = radius * radius;
            foreach (CommonInfected z in CommonInfected.All)
                if (!z.IsCalm && (z.transform.position - transform.position).sqrMagnitude < r2) return false;
            return true;
        }

        // 필요한 아이템이 근처에 있으면 주우러 간다
        bool TryFetchItem(Survivor leader, ref Vector3 move)
        {
            if (HasTarget) return false;
            // 리더와 너무 멀어지면서까지 줍지 않는다
            if (leader != null && Vector3.Distance(leader.Position, transform.position) > 12f) return false;
            int n = Physics.OverlapSphereNonAlloc(transform.position, GameRules.PvpArena ? pvpLootRadius : itemSearchRadius, ItemBuffer, 1 << Layers.Interactable, QueryTriggerInteraction.Collide);
            Interactable want = null;
            float best = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var it = ItemBuffer[i].GetComponentInParent<Interactable>();
                if (it == null || !Wants(it) || !it.CanInteract(_interactor)) continue;
                if (_unreachable.TryGetValue(it, out float until) && Time.time < until) continue;
                float d = (it.FocusPoint - transform.position).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    want = it;
                }
            }
            if (want == null) return false;

            CurrentActivity = "아이템";
            float dist = Mathf.Sqrt(best);
            // 손이 닿는 거리 (플레이어 상호작용 거리 2.3m 안 — 탁자 위·상자 위도 길 끝에서 닿는다)
            if (dist < FetchReach)
            {
                _interactor.BeginUse(want);
                _fetchTarget = null;
                return false;
            }
            // 다가가도 3초 동안 가까워지지 않으면 (길 끝에서 안 닿음·막힘) 30초 동안 그 물건은 포기
            float now = Time.time;
            if (want != _fetchTarget)
            {
                _fetchTarget = want;
                _fetchBest = dist;
                _fetchSince = now;
            }
            else if (dist < _fetchBest - 0.3f)
            {
                _fetchBest = dist;
                _fetchSince = now;
            }
            else if (now - _fetchSince > 3f)
            {
                _unreachable[want] = now + 30f;
                _fetchTarget = null;
                return false;
            }
            move = PathDirection(want.FocusPoint, out _);
            return true;
        }

        // 살아 있는 사람(플레이어) 생존자 중 주무기 총이 없는 사람이 있다
        static bool HumanWithoutPrimary()
        {
            foreach (Survivor s in Survivor.All)
                if (s != null && !s.IsBot && s.IsAlive && s.Weapons != null && s.Weapons.GetSlot(WeaponSlot.Primary) == null) return true;
            return false;
        }

        const float FetchReach = 2.1f;
        Interactable _fetchTarget;
        float _fetchBest, _fetchSince;
        readonly Dictionary<Interactable, float> _unreachable = new Dictionary<Interactable, float>();

        bool Wants(Interactable it)
        {
            switch (it)
            {
                case ItemPickup item:
                    // 봇은 투척물을 쓰지 않는다 (사람에게 남겨 둠)
                    return _items != null && item.item != ItemType.Throwable && !_items.Has(item.item);
                case WeaponPickup weapon:
                    if (weapon.weapon == null || weapon.weapon.slot != WeaponSlot.Primary) return false;
                    WeaponInstance held = _weapons.GetSlot(WeaponSlot.Primary);
                    // 캠페인 하드코어: 총이 1회용이라 주무기가 없는 사람이 있으면 사람에게 양보한다
                    if (held == null && WeaponHandler.Scarce(weapon.weapon) && HumanWithoutPrimary()) return false;
                    // PVP: 화력(피해 × 펠릿 × 연사)이 확실히 센 총이면 바꾼다
                    return held == null || (GameRules.PvpArena && held.data != weapon.weapon && Firepower(weapon.weapon) > Firepower(held.data) * 1.15f);
                case GearPickup gear:
                    // PVP: 방탄복·벨트가 없으면 줍는다 (가방은 효과 없음)
                    GearData g = gear.Current;
                    SurvivorInventory inv = _self.Inventory;
                    return GameRules.PvpArena && g != null && inv != null && g.slot != GearSlot.Backpack && inv.Get(g.slot) == null;
                case AmmoPile _:
                    if (GameRules.ScarceAmmo)
                    {
                        // 캠페인 하드코어: 탄약 더미 횟수가 정해져 있어 정말 바닥났을 때만 (주무기 예비탄 0 + 탄창 절반 아래 / 주무기가 없으면 권총 예비탄 0)
                        WeaponInstance p = _weapons.GetSlot(WeaponSlot.Primary);
                        if (p != null && WeaponHandler.Scarce(p.data)) return p.reserve <= 0 && p.magazine <= p.data.magazineSize / 2;
                        return p == null && _weapons.AmmoFraction(WeaponSlot.Secondary) <= 0f;
                    }
                    // 주무기 또는 권총(예비탄 유한) 예비탄이 절반 아래면
                    return _weapons.AmmoFraction(WeaponSlot.Primary) < 0.5f || _weapons.AmmoFraction(WeaponSlot.Secondary) < 0.5f;
                default:
                    return false;
            }
        }

        // ---------------- PVP 경기장 (데스매치·라운드전) ----------------

        void UpdatePvp(float dt, float now)
        {
            ScanTargetPvp(now);
            Vector3 move = Vector3.zero;
            bool sprint = false;
            bool busy = false;

            if (_health != null && _health.IsPinned)
            {
                CurrentActivity = "잡힘";
                _motor.SetMoveInput(Vector3.zero, false, false);
                _weapons.TriggerHeld = _weapons.TriggerPressed = false;
                return;
            }
            // 팀 라운드전 다운: 서 있는 적이 보이지 않으면 다운된 팀원을 소생 (적이 보이면 놓고 싸운다)
            bool downed = _health != null && _health.IsIncapacitated;
            bool threat = HasTarget && _targetSurvivor != null && !_targetSurvivor.IsIncapacitated;
            if (GameRules.PvpDowns && !downed && !threat && TryRevive(dt, ref move, ref busy)) { }
            else
            {
                if (_interactor != null && _interactor.HoldTarget is ReviveTarget) _interactor.CancelHold();
                PvpActivity(dt, now, ref move, ref sprint, ref busy);
            }

            // 휴전 중엔 생존자를 쏘지 않는다, 처음 발견하면 반응 시간 뒤부터
            bool wantFire = !busy && HasTarget && now >= _fireReadyAt && !(GameRules.Truce && _targetSurvivor != null);
            if (HasTarget) sprint = false;
            DriveWeapons(now, dt, wantFire, sprint, null);
            _motor.SetMoveInput(move, sprint, false);
            UpdateFacing(move, dt);
            CheckStuck(move, dt, null);
            if (_stuckTimer > 3f) _hasRoamGoal = false;
        }

        // PVP 평소: 회복(겨누는 적이 없을 때만, 시작한 치료는 끝까지) / 전리품 줍기 / 돌아다니기·교전 이동
        void PvpActivity(float dt, float now, ref Vector3 move, ref bool sprint, ref bool busy)
        {
            bool healing = (_items != null && _items.IsUsing) || !HasTarget;
            if (healing && TryHeal(dt, ref busy)) { }
            else
            {
                if (_items != null && _items.Equipped != ItemType.None && !_items.IsUsing) _items.Holster();
                if (!TryFetchItem(null, ref move)) RoamPvp(now, ref move, ref sprint);
            }
        }

        // 목표: 보이는 다른 생존자 우선 (휴전 중 제외), 그다음 다가오는 좀비·특수 감염자
        void ScanTargetPvp(float now)
        {
            if (now < _nextTargetScan) return;
            _nextTargetScan = now + Random.Range(0.2f, 0.3f);

            Vector3 eye = _self.HeadPosition;
            Transform best = null;
            Health bestHealth = null;
            Survivor bestSurvivor = null;
            CommonInfected bestCommon = null;
            SpecialInfected bestSpecial = null;
            float bestScore = float.MaxValue;

            if (!GameRules.Truce)
            {
                float r2 = pvpEngageRange * pvpEngageRange;
                foreach (Survivor s in Survivor.All)
                {
                    if (s == _self || !s.IsAlive || s.SurvivorHealth == null || !GameRules.Enemies(_self, s)) continue;
                    float d2 = (s.Position - transform.position).sqrMagnitude;
                    if (d2 > r2) continue;
                    if (!PhysicsUtil.CanSee(eye, s.ChestPosition) && !PhysicsUtil.CanSee(eye, s.HeadPosition)) continue;
                    // 지금 겨누던 대상은 조금 더 붙잡는다 (목표가 자꾸 바뀌면 오차가 다시 커진다), 다운된 적은 서 있는 적 다음 (마무리)
                    float score = d2 * (s == _targetSurvivor ? 0.35f : 0.5f) * (s.IsIncapacitated ? 4f : 1f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        best = s.transform;
                        bestHealth = s.SurvivorHealth;
                        bestSurvivor = s;
                        bestCommon = null;
                        bestSpecial = null;
                    }
                }
            }

            float range2 = engageRange * engageRange;
            foreach (SpecialInfected sp in SpecialInfected.All)
            {
                if (sp.IsDead) continue;
                float d2 = (sp.transform.position - transform.position).sqrMagnitude;
                if (d2 > range2 || !PhysicsUtil.CanSee(eye, sp.transform.position + Vector3.up)) continue;
                float score = d2 * 0.6f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = sp.transform;
                    bestHealth = sp.Health;
                    bestSpecial = sp;
                    bestSurvivor = null;
                    bestCommon = null;
                }
            }
            foreach (CommonInfected z in CommonInfected.All)
            {
                float d2 = (z.transform.position - transform.position).sqrMagnitude;
                if (d2 > range2 || z.IsSleeping || (z.IsCalm && d2 > 36f)) continue;
                if (!PhysicsUtil.CanSee(eye, z.AimPoint(false))) continue;
                float score = d2 * (z.CurrentState == CommonInfected.State.Attack ? 0.3f : 1f);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = z.transform;
                    bestHealth = z.GetComponent<Health>();
                    bestCommon = z;
                    bestSurvivor = null;
                    bestSpecial = null;
                }
            }

            if (best == _target) return;
            _target = best;
            _targetHealth = bestHealth;
            _targetSpecial = bestSpecial;
            _targetCommon = bestCommon;
            _targetSurvivor = bestSurvivor;
            _targetController = bestSurvivor != null ? bestSurvivor.GetComponent<CharacterController>() : null;
            bool vsSurvivor = bestSurvivor != null;
            _aimHead = Random.value < (vsSurvivor ? pvpHeadshotChance : headshotChance);
            _aimError = Random.insideUnitSphere * (vsSurvivor ? pvpAimErrorStart : aimErrorStart);
            _fireReadyAt = now + (vsSurvivor ? Random.Range(pvpReaction.x, pvpReaction.y) : 0f);
        }

        // 이동: 생존자와 교전 중이면 거리 조절 + 옆걸음 / 아니면 맵의 전리품·배회 지점을 돌아다닌다
        void RoamPvp(float now, ref Vector3 move, ref bool sprint)
        {
            Vector3 pos = transform.position;
            if (HasTarget && _targetSurvivor != null)
            {
                CombatMovePvp(now, ref move);
                return;
            }
            if (!_hasRoamGoal || FlatDistance(pos, _roamGoal) < 3f || now > _roamUntil) PickRoamGoal(now);
            CurrentActivity = HasTarget ? "전투" : "배회";
            move = PathDirection(_roamGoal, out float remaining) * (HasTarget ? 0.5f : 1f);
            sprint = !HasTarget && remaining > 20f;
            if (move.sqrMagnitude < 0.01f && remaining > 3f) _hasRoamGoal = false;
        }

        // 지금 자리에서 끝까지 이어지는 NavMesh 길이 있나 (지붕 위 등 섬 같은 곳은 제외)
        bool Reachable(Vector3 goal, out Vector3 onMesh)
        {
            onMesh = goal;
            if (!NavMesh.SamplePosition(transform.position, out NavMeshHit a, 2f, NavMesh.AllAreas) ||
                !NavMesh.SamplePosition(goal, out NavMeshHit b, 2f, NavMesh.AllAreas)) return false;
            onMesh = b.position;
            return NavMesh.CalculatePath(a.position, b.position, NavAreas.Walk, _path) && _path.status == NavMeshPathStatus.PathComplete;
        }

        void CombatMovePvp(float now, ref Vector3 move)
        {
            CurrentActivity = "교전";
            Vector3 to = _targetSurvivor.Position - transform.position;
            to.y = 0f;
            float d = to.magnitude;
            if (d < 0.01f) return;
            to /= d;
            if (now > _nextStrafe)
            {
                _strafeSign = Random.value < 0.5f ? -1f : 1f;
                _nextStrafe = now + Random.Range(1.2f, 2.8f);
            }
            Vector3 side = Vector3.Cross(Vector3.up, to) * _strafeSign;
            if (d > 28f) move = PathDirection(_targetSurvivor.Position, out _);
            else if (d < 7f) move = (-to * 0.6f + side).normalized;
            else move = side * 0.8f;
        }

        // 배회 목표: 맵 배회 지점(데스매치) / 남은 전리품 중 가까운 쪽(무작위), 없으면 걸을 수 있는 무작위 지점
        void PickRoamGoal(float now)
        {
            _hasRoamGoal = true;
            _roamUntil = now + 40f;
            Vector3 pos = transform.position;
            // 데스매치: 맵의 배회 지점 — 반은 살아 있는 적 하나에 가장 가까운 지점(총성을 듣고 가듯), 반은 무작위 (8m 넘게 떨어진 곳)
            if (GameRules.RoamPoints.Count > 0)
            {
                _roamUntil = now + 20f;
                Survivor enemy = Random.value < 0.5f ? RandomEnemy() : null;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 p = GameRules.RoamPoints[Random.Range(0, GameRules.RoamPoints.Count)];
                    if (enemy != null && i == 0)
                    {
                        float best = float.MaxValue;
                        foreach (Vector3 q in GameRules.RoamPoints)
                        {
                            float d = (q - enemy.Position).sqrMagnitude;
                            if (d < best)
                            {
                                best = d;
                                p = q;
                            }
                        }
                    }
                    else if (FlatDistance(pos, p) < 8f) continue;
                    if (!Reachable(p, out Vector3 at)) continue;
                    _roamGoal = at;
                    return;
                }
            }
            {
                RefreshLoot();
                Interactable pick = null;
                float bestScore = float.MaxValue;
                foreach (Interactable it in LootCache)
                {
                    if (it == null || !it.isActiveAndEnabled) continue;
                    var col = it.GetComponent<Collider>();
                    if (col != null && !col.enabled) continue; // 다 주운 것 (ShowDepleted)
                    Vector3 p = it.transform.position;
                    float d = FlatDistance(pos, p);
                    if (d < 4f || d > 90f) continue;
                    if (_unreachable.TryGetValue(it, out float until) && Time.time < until) continue;
                    float score = d * Random.Range(0.6f, 1.4f);
                    if (score < bestScore)
                    {
                        bestScore = score;
                        pick = it;
                    }
                }
                if (pick != null && Reachable(pick.transform.position, out Vector3 at))
                {
                    _roamGoal = at;
                    return;
                }
                if (pick != null) _unreachable[pick] = now + 30f;
            }
            Vector2 c = new Vector2(pos.x, pos.z);
            float r = 60f;
            // 열린 땅(지형)만 — 하늘에서 쏜 레이가 지붕에 맞으면 지붕 위 NavMesh 섬이 목표가 되어 길 끝에서 멈췄다
            for (int i = 0; i < 20; i++)
            {
                Vector2 p = c + Random.insideUnitCircle * Mathf.Max(1f, r);
                if (!Physics.Raycast(new Vector3(p.x, 300f, p.y), Vector3.down, out RaycastHit hit, 600f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                if (!(hit.collider is TerrainCollider) || !Reachable(hit.point, out Vector3 at)) continue;
                _roamGoal = at;
                return;
            }
            _roamGoal = new Vector3(c.x, pos.y, c.y);
        }

        Survivor RandomEnemy()
        {
            var list = new List<Survivor>();
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && GameRules.Enemies(_self, s)) list.Add(s);
            return list.Count > 0 ? list[Random.Range(0, list.Count)] : null;
        }

        // 맵의 전리품 목록 (10초마다 다시 모은다 — 떨군 무기가 생긴다)
        static void RefreshLoot()
        {
            if (Time.time - _lootCacheAt < 10f && LootCache.Count > 0) return;
            _lootCacheAt = Time.time;
            LootCache.Clear();
            foreach (Interactable it in FindObjectsByType<Interactable>())
                if (it is WeaponPickup || it is ItemPickup || it is GearPickup || it is AmmoPile) LootCache.Add(it);
        }

        static float Firepower(WeaponData d) => d == null || d.melee ? 0f : d.damage * Mathf.Max(1, d.pellets) * d.roundsPerMinute;

        // ---------------- Movement ----------------

        // 모닥불: 기지 모닥불 둘레의 자기 자리 (슬롯마다 다른 방향)를 지킨다. 감염자와 싸우는 중엔 덜 움직인다
        void GuardBase(Holdout h, ref Vector3 move, ref bool sprint)
        {
            CurrentActivity = HasTarget ? "기지 방어" : "기지 경계";
            Vector3 post = h.GuardPoint(_self.Slot);
            float d = FlatDistance(transform.position, post);
            if (d < 2.5f) return;
            Vector3 dir = PathDirection(post, out float remaining);
            move = dir * (HasTarget ? 0.5f : Mathf.Clamp01(d / 4f));
            sprint = !HasTarget && remaining > 18f;
        }

        void FollowLeader(Survivor leader, ref Vector3 move, ref bool sprint)
        {
            if (leader == null) return;
            CurrentActivity = HasTarget ? "전투" : "추종";
            Vector3 slot = leader.Position + leader.transform.rotation * formationOffset;
            float toLeader = Vector3.Distance(transform.position, leader.Position);
            float toSlot = Vector3.Distance(transform.position, slot);

            if (toLeader > teleportDistance) TryTeleportNear(leader);
            if (toSlot < followSlack && toLeader < followSlack + 3f) return;

            Vector3 dir = PathDirection(slot, out float remaining);
            float urgency = Mathf.Clamp01((toSlot - followSlack * 0.5f) / 4f);
            move = dir * Mathf.Max(0.35f, urgency);
            sprint = toLeader > sprintDistance && !HasTarget;
        }

        Vector3 PathDirection(Vector3 goal, out float remaining)
        {
            float now = Time.time;
            if (now >= _nextRepath || (goal - _pathGoal).sqrMagnitude > 4f)
            {
                _nextRepath = now + 0.35f;
                _pathGoal = goal;
                if (NavMesh.SamplePosition(transform.position, out NavMeshHit a, 2f, NavMesh.AllAreas) &&
                    NavMesh.SamplePosition(goal, out NavMeshHit b, 3f, NavMesh.AllAreas) &&
                    NavMesh.CalculatePath(a.position, b.position, NavAreas.Walk, _path) && _path.status != NavMeshPathStatus.PathInvalid) // 감염자 이동 링크는 쓰지 않는다
                {
                    _corners = _path.corners;
                    _cornerIndex = 1;
                }
                else
                {
                    _corners = new[] { transform.position, goal };
                    _cornerIndex = 1;
                }
            }

            while (_cornerIndex < _corners.Length - 1 && FlatDistance(transform.position, _corners[_cornerIndex]) < 0.6f)
                _cornerIndex++;

            remaining = FlatDistance(transform.position, goal);
            if (_cornerIndex >= _corners.Length) return Vector3.zero;
            Vector3 to = _corners[_cornerIndex] - transform.position;
            to.y = 0f;
            return to.sqrMagnitude > 0.01f ? to.normalized : Vector3.zero;
        }

        static float FlatDistance(Vector3 a, Vector3 b)
        {
            a.y = b.y = 0f;
            return Vector3.Distance(a, b);
        }

        // 몸 방향: 소생 대상 > 목표 > 이동 방향. 총은 조준점(목표/리더 시선)을 드래그로 따라가므로
        // 플레이어와 같은 총-몸 각도 제한을 적용해 팔만 비틀리지 않게 몸이 따라 돈다 (한계값은 같은 프리팹의 PlayerController)
        void UpdateFacing(Vector3 move, float dt)
        {
            if (_health != null && _health.IsIncapacitated && (!HasTarget || _health.DraggedBy != null)) return; // 끌려가는 중엔 끄는 쪽이 방향을 정한다
            float bodyYaw = transform.eulerAngles.y;
            float targetYaw = bodyYaw;
            float sharpness = turnSharpness;
            Vector3 look = Vector3.zero;
            // 소생 중엔 붙잡은 팀원을 본다 (두 손으로 붙잡는 자세)
            if (_interactor != null && _interactor.HoldTarget is ReviveTarget revive && revive.owner != null)
                look = revive.owner.transform.position - transform.position;
            else if (HasTarget) look = _target.position - transform.position;
            else if (move.sqrMagnitude > 0.01f) look = move;
            look.y = 0f;
            if (look.sqrMagnitude > 0.001f) targetYaw = Mathf.Atan2(look.x, look.z) * Mathf.Rad2Deg;

            // 스프린트/꺼내는 중(총이 몸 방향으로 내려감)·총을 집어넣은 동안(소생/치료)은 제한하지 않는다
            WeaponHandler w = _weapons;
            bool gunRaised = w != null && w.Current != null && !w.Lowered && !w.IsDrawing && !w.Holstered;
            float aimYaw = 0f;
            if (gunRaised)
            {
                aimYaw = PlayerController.GunYaw(w, bodyYaw);
                float limited = PlayerController.LimitTwist(aimYaw, targetYaw, TwistRight, TwistLeft);
                if (Mathf.Abs(Mathf.DeltaAngle(limited, targetYaw)) > 0.5f) sharpness = Mathf.Max(sharpness, combatTurnSharpness);
                targetYaw = limited;
            }
            bodyYaw = Mathf.LerpAngle(bodyYaw, targetYaw, 1f - Mathf.Exp(-sharpness * dt));
            if (gunRaised) bodyYaw = PlayerController.ClampTwist(aimYaw, bodyYaw, TwistRight, TwistLeft, TwistMargin);
            transform.rotation = Quaternion.Euler(0f, bodyYaw, 0f);
        }

        float TwistRight => _pc != null ? _pc.maxAimTwistRight : 60f;
        float TwistLeft => _pc != null ? _pc.maxAimTwistLeft : 45f;
        float TwistMargin => _pc != null ? _pc.aimTwistHardMargin : 20f;

        void CheckStuck(Vector3 move, float dt, Survivor leader)
        {
            if (move.sqrMagnitude < 0.05f)
            {
                _stuckTimer = 0f;
                _lastPos = transform.position;
                return;
            }
            if ((transform.position - _lastPos).sqrMagnitude > 0.25f)
            {
                _stuckTimer = 0f;
                _lastPos = transform.position;
                return;
            }
            _stuckTimer += dt;
            if (_stuckTimer > 1.5f) _nextRepath = 0f;
            if (_stuckTimer > 6f && leader != null)
            {
                TryTeleportNear(leader);
                _stuckTimer = 0f;
            }
        }

        // 플레이어 중 누구라도 그 지점을 볼 수 있는가
        static bool SeenByPlayer(Vector3 point)
        {
            foreach (Survivor s in Survivor.All)
                if (!s.IsBot && s.IsAlive && PhysicsUtil.HasLineOfSight(s.HeadPosition, point)) return true;
            return false;
        }

        // 리더 뒤쪽, 아무에게도 보이지 않는 곳으로 순간이동 (L4D 봇 따라잡기)
        void TryTeleportNear(Survivor leader)
        {
            for (int i = 0; i < 10; i++)
            {
                Vector3 p = leader.Position - leader.transform.forward * Random.Range(4f, 8f) + Random.insideUnitSphere * 3f;
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 2f, NavMesh.AllAreas)) continue;
                if (i < 7 && SeenByPlayer(hit.position + Vector3.up)) continue;
                _motor.Teleport(hit.position + Vector3.up * 0.05f);
                _nextRepath = 0f;
                return;
            }
        }
    }
}
