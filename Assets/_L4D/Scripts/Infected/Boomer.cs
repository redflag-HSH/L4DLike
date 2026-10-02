using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 부머: 느리게 다가와 담즙을 토한다 → 맞은 생존자에게 호드가 몰린다. 죽으면 터져 주변에 담즙.
    // 가까이서 쏘지 말고 밀쳐서 떨어뜨린 뒤 처리하는 게 정석.
    public class Boomer : SpecialInfected
    {
        public override SpecialType Type => SpecialType.Boomer;

        [Header("Vomit")]
        public float vomitRange = 5.5f;
        public float vomitAngle = 35f;
        public float vomitWindup = 0.4f;
        public float vomitDuration = 1f;
        public float vomitCooldown = 14f;
        public float bileDuration = 10f;
        public Transform mouth;

        [Header("Explosion")]
        public float explodeRadius = 3.5f;
        public float explodeKnockback = 6f;

        enum Phase { Approach, Windup, Vomit, Retreat }

        Phase _phase;
        float _phaseUntil, _nextVomit, _nextVomitTick;
        bool _mobCalled;

        protected override SoundDef IdleVoice => Sfx.Bank.boomerIdle;
        protected override Vector2 IdleInterval => new Vector2(1.8f, 3.5f);
        protected override SoundDef DeathVoice => null; // 폭발음으로 대신

        public override float PoseArmsForward => _phase == Phase.Vomit ? 0.6f : 0.15f;
        public override float PoseCrouch => _phase == Phase.Vomit ? 0.3f : 0f;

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
                case Phase.Approach:
                    if (DistanceTo(t) <= vomitRange - 0.5f && now >= _nextVomit && CanSee(t, vomitRange + 1f))
                    {
                        _phase = Phase.Windup;
                        _phaseUntil = now + vomitWindup;
                        StopMoving();
                        Say(Sfx.Bank.boomerVomit, 3f);
                        return;
                    }
                    MoveTo(t.Position, runSpeed);
                    FaceVelocity(dt);
                    break;
                case Phase.Windup:
                    Face(t.Position, dt);
                    if (now >= _phaseUntil)
                    {
                        _phase = Phase.Vomit;
                        _phaseUntil = now + vomitDuration;
                        _mobCalled = false;
                    }
                    break;
                case Phase.Vomit:
                    Face(t.Position, dt);
                    if (now >= _nextVomitTick)
                    {
                        _nextVomitTick = now + 0.1f;
                        Vector3 origin = mouth != null ? mouth.position : transform.position + Vector3.up * 1.5f;
                        FX.Bile(origin, transform.forward);
                        SprayBile(origin);
                    }
                    if (now >= _phaseUntil)
                    {
                        _phase = Phase.Retreat;
                        _phaseUntil = now + 4f;
                        _nextVomit = now + vomitCooldown;
                    }
                    break;
                case Phase.Retreat:
                    Vector3 away = transform.position + (transform.position - t.Position).normalized * 6f;
                    if (NavMesh.SamplePosition(away, out NavMeshHit hit, 3f, NavMesh.AllAreas)) MoveTo(hit.position, runSpeed);
                    FaceVelocity(dt);
                    if (now >= _phaseUntil) _phase = Phase.Approach;
                    break;
            }
        }

        void SprayBile(Vector3 origin)
        {
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                Vector3 to = s.ChestPosition - origin;
                if (to.magnitude > vomitRange + 0.5f || Vector3.Angle(transform.forward, to) > vomitAngle) continue;
                if (!PhysicsUtil.HasLineOfSight(origin, s.ChestPosition)) continue;
                Bile(s);
            }
        }

        void Bile(Survivor s)
        {
            bool fresh = !s.SurvivorHealth.IsBiled;
            s.SurvivorHealth.ApplyBile(bileDuration);
            if (fresh && !_mobCalled)
            {
                _mobCalled = true;
                if (AIDirector.I != null) AIDirector.I.BileMob(s);
            }
        }

        protected override void OnDied(DamageInfo info)
        {
            Vector3 center = transform.position + Vector3.up;
            base.OnDied(info);
            FX.BileBurst(center);
            Sfx.Play(Sfx.Bank.boomerExplode, center);
            bool called = false;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                Vector3 to = s.Position - transform.position;
                if (to.magnitude > explodeRadius) continue;
                s.SurvivorHealth.ApplyBile(bileDuration);
                to.y = 0f;
                s.Motor.AddImpulse((to.sqrMagnitude > 0.01f ? to.normalized : Vector3.forward) * explodeKnockback + Vector3.up * 3f);
                if (!called && AIDirector.I != null)
                {
                    called = true;
                    AIDirector.I.BileMob(s);
                }
            }
            // 터진 몸은 사라진다
            foreach (Renderer r in GetComponentsInChildren<Renderer>()) r.enabled = false;
        }
    }
}
