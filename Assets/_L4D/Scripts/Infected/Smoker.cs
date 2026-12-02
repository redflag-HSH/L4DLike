using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 스모커: 거리를 두고 조준 → 혀로 낚아채 끌어당기고, 가까우면 목을 조른다.
    // 풀려나는 조건: 스모커 사망/밀치기, 끌려가는 생존자를 팀원이 밀치기, 시야 차단, 스모커가 일정 피해를 받음.
    // 네트워크: 끌어당김(희생자 모터의 ForcedVelocity)과 피해는 서버. 혀 선과 끌기 소리는 복제된 단계 + 제압 대상으로 각 피어가 그린다.
    public class Smoker : SpecialInfected
    {
        public override SpecialType Type => SpecialType.Smoker;

        [Header("Tongue")]
        public float tongueRange = 26f;
        public float preferredDistance = 12f;
        public float tongueWindup = 0.8f;
        public float pullSpeed = 3.2f;
        public float chokeDistance = 1.6f;
        public float chokeDamage = 3f;
        public float chokeInterval = 0.5f;
        public float tongueCooldown = 10f;
        [Tooltip("끌어당기는 중 이만큼 맞으면 혀가 끊어진다")]
        public float breakDamage = 50f;
        public Transform mouth;
        public LineRenderer tongue;

        enum Phase : byte { Position, Aim, Pull, Choke, Recover }

        Phase CurPhase
        {
            get => (Phase)NetPhase;
            set => NetPhase = (byte)value;
        }

        float _phaseUntil, _nextTongue, _nextChoke, _blockedTime, _pullDamage;
        int _pullSound;
        Survivor _soundVictim;

        protected override SoundDef IdleVoice => Sfx.Bank.smokerIdle;
        protected override Vector2 IdleInterval => new Vector2(2.5f, 5f);
        protected override SoundDef DeathVoice => Sfx.Bank.smokerDeath;

        // 혀로 끌어당기는 중 (복제된 단계, 모든 피어) — 벨트(DownedPistol)가 있으면 끌려가는 생존자가 권총을 쏠 수 있다
        public bool IsPulling => CurPhase == Phase.Pull;

        public override float PoseArmsUp => CurPhase == Phase.Aim || CurPhase == Phase.Pull ? 0.6f : 0f;
        public override float PoseArmsForward => CurPhase == Phase.Choke ? 0.8f : 0.2f;
        protected override float SightRange => 30f; // 멀리 본다 (높은 곳에서 혀)

        Vector3 MouthPos => mouth != null ? mouth.position : transform.position + Vector3.up * 1.7f;

        protected override void Awake()
        {
            base.Awake();
            if (tongue != null) tongue.enabled = false;
        }

        protected override void Think(float now, float dt)
        {
            switch (CurPhase)
            {
                case Phase.Position:
                {
                    Survivor t = PickTarget(now);
                    if (t == null)
                    {
                        StopMoving();
                        return;
                    }
                    float d = DistanceTo(t);
                    bool see = CanSee(t, tongueRange);
                    if (see && d >= 4f && d <= tongueRange && now >= _nextTongue)
                    {
                        CurPhase = Phase.Aim;
                        _phaseUntil = now + tongueWindup;
                        StopMoving();
                        return;
                    }
                    if (!see || d > tongueRange * 0.8f) MoveTo(t.Position, runSpeed);
                    else if (d < preferredDistance * 0.6f) Retreat(t);
                    else StopMoving();
                    if (see) Face(t.Position, dt);
                    else FaceVelocity(dt);
                    break;
                }
                case Phase.Aim:
                    if (Target == null || !Target.IsAlive || Target.IsPinned || !CanSee(Target, tongueRange))
                    {
                        CurPhase = Phase.Position;
                        return;
                    }
                    Face(Target.Position, dt);
                    if (now >= _phaseUntil)
                    {
                        _pullDamage = 0f;
                        _blockedTime = 0f;
                        BeginPin(Target);
                        CurPhase = Phase.Pull;
                        NetFx.Sound(Sfx.Bank.smokerTongue, MouthPos);
                    }
                    break;
                case Phase.Pull:
                case Phase.Choke:
                    UpdateTongue(now, dt);
                    break;
                case Phase.Recover:
                    if (now >= _phaseUntil) CurPhase = Phase.Position;
                    break;
            }
        }

        void Retreat(Survivor t)
        {
            Vector3 away = transform.position + (transform.position - t.Position).normalized * 5f;
            if (NavMesh.SamplePosition(away, out NavMeshHit hit, 3f, NavMesh.AllAreas)) MoveTo(hit.position, runSpeed);
        }

        void UpdateTongue(float now, float dt)
        {
            Survivor victim = Pinned;
            if (victim == null || !victim.IsAlive)
            {
                ReleasePin();
                return;
            }

            // 혀가 벽에 걸리면 끊어진다
            if (!PhysicsUtil.HasLineOfSight(MouthPos, victim.ChestPosition)) _blockedTime += dt;
            else _blockedTime = 0f;
            if (_blockedTime > 0.25f)
            {
                ReleasePin();
                return;
            }

            Face(victim.Position, dt);
            Vector3 to = transform.position - victim.Position;
            to.y = 0f;
            if (CurPhase == Phase.Pull)
            {
                victim.Motor.ForcedVelocity = to.normalized * pullSpeed;
                if (to.magnitude <= chokeDistance) CurPhase = Phase.Choke;
            }
            else
            {
                victim.Motor.ForcedVelocity = Vector3.zero;
                if (now >= _nextChoke)
                {
                    _nextChoke = now + chokeInterval;
                    victim.SurvivorHealth.TakeDamage(new DamageInfo
                    {
                        amount = chokeDamage, type = DamageType.Infected, point = victim.ChestPosition, direction = to.normalized,
                        attacker = gameObject, attackerTeam = Team.Infected,
                    });
                }
            }
        }

        // 모든 피어: 혀 선 + 끌려가는 소리 (복제된 단계/제압 대상)
        protected override void UpdateVisuals(float dt)
        {
            Survivor victim = CurPhase == Phase.Pull || CurPhase == Phase.Choke ? Pinned : null;
            if (tongue != null)
            {
                tongue.enabled = victim != null;
                if (victim != null)
                {
                    tongue.SetPosition(0, MouthPos);
                    tongue.SetPosition(1, victim.ChestPosition);
                }
            }
            if (victim != _soundVictim)
            {
                Sfx.Stop(_pullSound, 0.1f);
                _pullSound = victim != null ? Sfx.Loop(Sfx.Bank.smokerPull, victim.transform, 1f, victim.IsMine) : 0;
                _soundVictim = victim;
            }
        }

        protected override void OnPinReleased(Survivor s)
        {
            if (IsDead) return;
            CurPhase = Phase.Recover;
            _phaseUntil = Time.time + 1.5f;
            _nextTongue = Time.time + tongueCooldown;
        }

        protected override void OnDamaged(DamageInfo info)
        {
            base.OnDamaged(info);
            if (Pinned == null || IsDead) return;
            _pullDamage += info.amount;
            if (_pullDamage >= breakDamage) ReleasePin();
        }

        protected override void OnDeathFx(Vector3 point, Vector3 direction)
        {
            if (tongue != null) tongue.enabled = false;
            Sfx.Stop(_pullSound, 0.1f);
            _pullSound = 0;
            FX.SmokeBurst(transform.position + Vector3.up * 1.2f);
        }

        protected override void OnDisable()
        {
            base.OnDisable();
            Sfx.Stop(_pullSound, 0f);
        }
    }
}
