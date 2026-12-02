using UnityEngine;

namespace L4D
{
    // 탱크: 보스. 펀치로 생존자를 날려버리고, 멀면 바위를 던진다. 밀치기/경직 면역.
    // 네트워크: 펀치 판정/넉백(소유자에게 전달)/바위 스폰은 서버. 바위는 네트워크 프리팹(서버 물리 → NetworkTransform).
    //   쿵쿵 발소리는 각 피어가 보간된 속도로 낸다.
    public class Tank : SpecialInfected
    {
        public override SpecialType Type => SpecialType.Tank;

        [Header("Punch")]
        public float punchRange = 2.4f;
        public float punchWindup = 0.45f;
        public float punchCooldown = 1.4f;
        public float punchDamage = 24f;
        public float punchKnockback = 13f;
        public float punchLift = 6f;

        [Header("Rock")]
        public float rockMinRange = 12f;
        public float rockMaxRange = 38f;
        public float rockWindup = 1.3f;
        public float rockCooldown = 7f;
        public float rockFlightTime = 1.1f;
        public float rockDamage = 24f;

        enum Phase : byte { Chase, Punch, Throw }

        Phase CurPhase
        {
            get => (Phase)NetPhase;
            set => NetPhase = (byte)value;
        }

        float _phaseUntil, _nextPunch, _nextRock, _nextStep;
        bool _actionDone;

        protected override SoundDef IdleVoice => Sfx.Bank.tankIdle;
        protected override Vector2 IdleInterval => new Vector2(1.6f, 3f);
        protected override SoundDef DeathVoice => Sfx.Bank.tankDeath;

        public override float PoseArmsUp => CurPhase == Phase.Throw ? 1f : CurPhase == Phase.Punch ? 0.5f : 0f;
        public override float PoseArmsForward => CurPhase == Phase.Punch ? 1f : 0.35f;
        protected override bool Omniscient => true; // 이벤트 등장 — 처음부터 끝까지 위치를 안다

        static readonly Collider[] Buffer = new Collider[16];

        protected override void Awake()
        {
            base.Awake();
            _nextRock = Time.time + 3f;
        }

        protected override void Start()
        {
            base.Start();
            // 등장 포효 (각 피어가 스폰을 보는 순간)
            Sfx.PlayAttached(Sfx.Bank.tankRoar, transform, VoiceOffset);
        }

        protected override void Think(float now, float dt)
        {
            Survivor t = PickTarget(now);
            if (t == null)
            {
                StopMoving();
                return;
            }

            switch (CurPhase)
            {
                case Phase.Chase:
                {
                    float d = DistanceTo(t);
                    if (d <= punchRange && now >= _nextPunch)
                    {
                        CurPhase = Phase.Punch;
                        _phaseUntil = now + punchWindup;
                        _actionDone = false;
                        StopMoving();
                        Say(Sfx.Bank.tankPunchSwing);
                        return;
                    }
                    if (d >= rockMinRange && d <= rockMaxRange && now >= _nextRock && CanSee(t, rockMaxRange))
                    {
                        CurPhase = Phase.Throw;
                        _phaseUntil = now + rockWindup;
                        _actionDone = false;
                        StopMoving();
                        Say(Sfx.Bank.tankRockLift, 2f);
                        return;
                    }
                    MoveTo(t.Position, runSpeed);
                    if (d < 4f) Face(t.Position, dt);
                    else FaceVelocity(dt);
                    break;
                }
                case Phase.Punch:
                    Face(t.Position, dt);
                    if (!_actionDone && now >= _phaseUntil)
                    {
                        _actionDone = true;
                        Punch();
                    }
                    if (now >= _phaseUntil + 0.3f)
                    {
                        _nextPunch = now + punchCooldown;
                        CurPhase = Phase.Chase;
                    }
                    break;
                case Phase.Throw:
                    Face(t.Position, dt);
                    if (!_actionDone && now >= _phaseUntil)
                    {
                        _actionDone = true;
                        ThrowRock(t);
                    }
                    if (now >= _phaseUntil + 0.4f)
                    {
                        _nextRock = now + rockCooldown;
                        CurPhase = Phase.Chase;
                    }
                    break;
            }
        }

        // 모든 피어: 쿵쿵 발소리 (멀리서도 들린다)
        protected override void UpdateVisuals(float dt)
        {
            if (Velocity.sqrMagnitude <= 1f || Time.time < _nextStep) return;
            _nextStep = Time.time + 0.52f;
            Sfx.Play(Sfx.Bank.tankStep, transform.position);
        }

        void Punch()
        {
            Vector3 center = transform.position + transform.forward * 1.3f + Vector3.up;
            int n = Physics.OverlapSphereNonAlloc(center, 1.7f, Buffer, 1 << Layers.Survivor, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                var s = Buffer[i].GetComponentInParent<Survivor>();
                if (s == null || !s.IsAlive) continue;
                Vector3 dir = s.Position - transform.position;
                dir.y = 0f;
                dir = dir.sqrMagnitude > 0.01f ? dir.normalized : transform.forward;
                HitSurvivor(s, dir, punchDamage);
            }
        }

        void HitSurvivor(Survivor s, Vector3 dir, float damage)
        {
            NetFx.SoundAttached(Sfx.Bank.tankPunchHit, s, Vector3.up * 1.2f);
            s.SurvivorHealth.TakeDamage(new DamageInfo
            {
                amount = damage, type = DamageType.Infected, point = s.ChestPosition, direction = dir,
                attacker = gameObject, attackerTeam = Team.Infected,
            });
            if (!s.IsIncapacitated) s.Motor.AddImpulse(dir * punchKnockback + Vector3.up * punchLift);
        }

        void ThrowRock(Survivor t)
        {
            Vector3 hand = transform.position + Vector3.up * 3.2f + transform.forward * 0.5f;
            // 이동 방향으로 약간 앞을 노린다
            Vector3 aim = t.Position + Vector3.up * 1f + t.Motor.Velocity * (rockFlightTime * 0.5f);
            float time = rockFlightTime * Mathf.Clamp(Vector3.Distance(hand, aim) / 25f, 0.7f, 1.3f);
            Vector3 v = (aim - hand) / time - 0.5f * Physics.gravity * time;

            NetFx.Sound(Sfx.Bank.tankRockThrow, hand);
            GameObject prefab = GameDatabase.I != null ? GameDatabase.I.tankRock : null;
            if (prefab == null) return;
            GameObject rock = Instantiate(prefab, hand, Quaternion.identity);
            var r = rock.GetComponent<TankRock>();
            r.owner = this;
            r.damage = rockDamage;
            r.knockback = punchKnockback * 0.7f;
            r.Launch(v);
            Physics.IgnoreCollision(rock.GetComponent<Collider>(), GetComponent<Collider>());
            Net.Spawn(rock);
        }

        // 밀치기/경직 면역
        public override void Shove(Vector3 direction, GameObject by) { }
        public override void Stagger(Vector3 direction, float power) { }
    }
}
