using UnityEngine;

namespace L4D
{
    // 헌터: 웅크려 예비동작 → 포물선 도약 → 생존자를 깔아뭉개고 할퀸다. 팀원이 헌터를 밀치거나 죽여야 풀린다.
    // 네트워크: 도약 궤적은 서버가 직접 움직이고 NetworkTransform 이 옮긴다. 단계는 복제되어 자세가 맞춰진다.
    public class Hunter : SpecialInfected
    {
        public override SpecialType Type => SpecialType.Hunter;

        [Header("Pounce")]
        public float pounceMaxRange = 14f;
        public float pounceWindup = 0.55f;
        public float leapSpeed = 13f;
        public float gravity = 20f;
        public float pounceCooldown = 2f;
        public float pinRadius = 1.1f;
        public float pounceDamage = 5f;

        [Header("Shred")]
        public float shredDamage = 4f;
        public float shredInterval = 0.4f;

        enum Phase : byte { Stalk, Crouch, Leap, Recover, Pinning }

        Phase CurPhase
        {
            get => (Phase)NetPhase;
            set => NetPhase = (byte)value;
        }

        float _phaseUntil, _nextPounce, _nextShred;
        Vector3 _leapVelocity;

        public bool IsLeaping => CurPhase == Phase.Leap;
        protected override SoundDef IdleVoice => Sfx.Bank.hunterIdle;
        protected override SoundDef DeathVoice => Sfx.Bank.hunterDeath;
        public override float PoseCrouch => Calm ? 0.75f : CurPhase == Phase.Crouch ? 1f : CurPhase == Phase.Pinning ? 0.8f : 0.45f; // 평온 = 웅크려 매복
        protected override float SightRange => 20f;
        protected override float HearScale => 1.5f; // 귀가 밝다
        public override float PoseArmsForward => CurPhase == Phase.Leap || CurPhase == Phase.Pinning ? 1f : 0.3f;

        protected override void Think(float now, float dt)
        {
            switch (CurPhase)
            {
                case Phase.Stalk:
                {
                    Survivor t = PickTarget(now);
                    if (t == null)
                    {
                        StopMoving();
                        return;
                    }
                    float d = DistanceTo(t);
                    if (d <= pounceMaxRange && now >= _nextPounce && CanSee(t, pounceMaxRange + 1f))
                    {
                        CurPhase = Phase.Crouch;
                        _phaseUntil = now + pounceWindup;
                        StopMoving();
                        Say(Sfx.Bank.hunterWarn, 2f); // 도약 직전 날카로운 비명 = 피하거나 밀칠 신호
                        return;
                    }
                    MoveTo(t.Position, runSpeed);
                    FaceVelocity(dt);
                    break;
                }
                case Phase.Crouch:
                    if (Target == null || !Target.IsAlive || Target.IsPinned)
                    {
                        CurPhase = Phase.Stalk;
                        return;
                    }
                    Face(Target.Position, dt);
                    if (now >= _phaseUntil) StartLeap(now);
                    break;
                case Phase.Leap:
                    UpdateLeap(now, dt);
                    break;
                case Phase.Recover:
                    if (now >= _phaseUntil) CurPhase = Phase.Stalk;
                    break;
                case Phase.Pinning:
                    UpdatePin(now);
                    break;
            }
        }

        void StartLeap(float now)
        {
            Vector3 to = Target.Position - transform.position;
            float flat = new Vector2(to.x, to.z).magnitude;
            float t = Mathf.Clamp(flat / leapSpeed, 0.35f, 1.1f);
            float vy = (to.y + 0.5f * gravity * t * t) / t + 1f;
            Vector3 horizontal = new Vector3(to.x, 0f, to.z) / t;
            _leapVelocity = horizontal + Vector3.up * vy;
            Agent.enabled = false;
            CurPhase = Phase.Leap;
            _phaseUntil = now + 2.5f;
        }

        void UpdateLeap(float now, float dt)
        {
            Vector3 pos = transform.position;
            Vector3 step = _leapVelocity * dt;

            // 벽에 부딪히면 떨어진다
            if (step.sqrMagnitude > 0.0001f &&
                Physics.SphereCast(pos + Vector3.up * 0.7f, 0.3f, step.normalized, out _, step.magnitude, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
            {
                _leapVelocity = new Vector3(0f, Mathf.Min(0f, _leapVelocity.y), 0f);
                step = Vector3.zero;
            }

            pos += step;
            _leapVelocity.y -= gravity * dt;
            _manualVelocity = _leapVelocity;
            transform.position = pos;
            Vector3 flat = new Vector3(_leapVelocity.x, 0f, _leapVelocity.z);
            if (flat.sqrMagnitude > 0.1f) transform.rotation = Quaternion.LookRotation(flat);

            // 생존자 명중 → 제압
            Vector3 body = pos + Vector3.up * 0.8f;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive || s.IsPinned || s.IsIncapacitated) continue;
                if ((s.ChestPosition - body).sqrMagnitude > pinRadius * pinRadius) continue;
                Pin(s, now);
                return;
            }

            if (_leapVelocity.y < 0f && Physics.Raycast(pos + Vector3.up * 0.3f, Vector3.down, out RaycastHit ground, 0.4f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
            {
                transform.position = ground.point;
                Land(now);
            }
            else if (now > _phaseUntil) Land(now);
        }

        void Land(float now)
        {
            RestoreAgent();
            CurPhase = Phase.Recover;
            _phaseUntil = now + 0.6f;
            _nextPounce = now + pounceCooldown;
        }

        void Pin(Survivor s, float now)
        {
            BeginPin(s);
            CurPhase = Phase.Pinning;
            _nextShred = now + shredInterval;
            _manualVelocity = Vector3.zero;
            NetFx.Sound(Sfx.Bank.hunterPounce, s.ChestPosition);
            s.SurvivorHealth.TakeDamage(new DamageInfo
            {
                amount = pounceDamage, type = DamageType.Infected, point = s.ChestPosition, direction = transform.forward,
                attacker = gameObject, attackerTeam = Team.Infected,
            });
        }

        void UpdatePin(float now)
        {
            Survivor victim = Pinned;
            if (victim == null || !victim.IsAlive)
            {
                ReleasePin();
                return;
            }
            // 쓰러진 생존자 위에 올라탄다
            transform.position = victim.Position + victim.transform.forward * 0.45f;
            transform.rotation = Quaternion.LookRotation(-victim.transform.forward);
            if (now < _nextShred) return;
            _nextShred = now + shredInterval;
            NetFx.Sound(Sfx.Bank.hunterShred, victim.Position + Vector3.up * 0.4f);
            victim.SurvivorHealth.TakeDamage(new DamageInfo
            {
                amount = shredDamage, type = DamageType.Infected, point = victim.ChestPosition, direction = Vector3.down,
                attacker = gameObject, attackerTeam = Team.Infected,
            });
        }

        protected override void OnPinReleased(Survivor s)
        {
            if (IsDead) return;
            // 피해자 옆으로 떨어져 나간다
            transform.position = s.Position + (transform.position - s.Position).normalized * 1.2f;
            RestoreAgent();
            CurPhase = Phase.Recover;
            _phaseUntil = Time.time + 0.5f;
            _nextPounce = Time.time + pounceCooldown;
        }

        public override void Shove(Vector3 direction, GameObject by)
        {
            if (!Auth || IsDead) return;
            if (CurPhase == Phase.Leap) Land(Time.time); // 공중에서 밀쳐 튕겨냄 (스킷)
            base.Shove(direction, by);
        }
    }
}
