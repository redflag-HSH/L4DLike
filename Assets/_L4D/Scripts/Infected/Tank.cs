using UnityEngine;

namespace L4D
{
    // 탱크: 보스. 펀치로 생존자를 날려버리고, 멀면 바위를 던진다. 밀치기/경직 면역.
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
        public Material rockMaterial;

        enum Phase { Chase, Punch, Throw }

        Phase _phase;
        float _phaseUntil, _nextPunch, _nextRock, _nextStep;
        bool _actionDone;

        protected override SoundDef IdleVoice => Sfx.Bank.tankIdle;
        protected override Vector2 IdleInterval => new Vector2(1.6f, 3f);
        protected override SoundDef DeathVoice => Sfx.Bank.tankDeath;

        public override float PoseArmsUp => _phase == Phase.Throw ? 1f : _phase == Phase.Punch ? 0.5f : 0f;
        public override float PoseArmsForward => _phase == Phase.Punch ? 1f : 0.35f;

        static readonly Collider[] Buffer = new Collider[16];

        protected override void Awake()
        {
            base.Awake();
            _nextRock = Time.time + 3f;
        }

        protected override void Start()
        {
            base.Start();
            Say(Sfx.Bank.tankRoar, 3f); // 등장 포효
        }

        protected override void Think(float now, float dt)
        {
            Survivor t = PickTarget(now);
            if (t == null)
            {
                StopMoving();
                return;
            }

            switch (_phase)
            {
                case Phase.Chase:
                {
                    float d = DistanceTo(t);
                    if (d <= punchRange && now >= _nextPunch)
                    {
                        _phase = Phase.Punch;
                        _phaseUntil = now + punchWindup;
                        _actionDone = false;
                        StopMoving();
                        Say(Sfx.Bank.tankPunchSwing);
                        return;
                    }
                    if (d >= rockMinRange && d <= rockMaxRange && now >= _nextRock && CanSee(t, rockMaxRange))
                    {
                        _phase = Phase.Throw;
                        _phaseUntil = now + rockWindup;
                        _actionDone = false;
                        StopMoving();
                        Say(Sfx.Bank.tankRockLift, 2f);
                        return;
                    }
                    MoveTo(t.Position, runSpeed);
                    // 쿵쿵 발소리 (멀리서도 들린다)
                    if (Velocity.sqrMagnitude > 1f && now >= _nextStep)
                    {
                        _nextStep = now + 0.52f;
                        Sfx.Play(Sfx.Bank.tankStep, transform.position);
                    }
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
                        _phase = Phase.Chase;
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
                        _phase = Phase.Chase;
                    }
                    break;
            }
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
            Sfx.Play(Sfx.Bank.tankPunchHit, s.ChestPosition, 1f, 1f, s.isPlayer);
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

            Sfx.Play(Sfx.Bank.tankRockThrow, hand);
            var rock = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            rock.name = "TankRock";
            rock.transform.position = hand;
            rock.transform.localScale = Vector3.one * 0.9f;
            if (rockMaterial != null) rock.GetComponent<Renderer>().sharedMaterial = rockMaterial;
            var rb = rock.AddComponent<Rigidbody>();
            rb.mass = 80f;
            rb.linearVelocity = v;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            var r = rock.AddComponent<TankRock>();
            r.owner = this;
            r.damage = rockDamage;
            r.knockback = punchKnockback * 0.7f;
            Physics.IgnoreCollision(rock.GetComponent<Collider>(), GetComponent<Collider>());
        }

        // 밀치기/경직 면역
        public override void Shove(Vector3 direction, GameObject by) { }
        public override void Stagger(Vector3 direction, float power) { }
    }
}
