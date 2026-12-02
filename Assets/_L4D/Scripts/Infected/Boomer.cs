using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 부머: 느리게 다가와 담즙을 토한다 → 맞은 생존자에게 호드가 몰린다. 죽으면 터져 주변에 담즙.
    // 가까이서 쏘지 말고 밀쳐서 떨어뜨린 뒤 처리하는 게 정석.
    // 네트워크: 담즙 판정/호드 호출/넉백은 서버, 구토 줄기와 폭발 연출은 복제된 단계·사망 RPC 로 각 피어가 그린다.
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

        enum Phase : byte { Approach, Windup, Vomit, Retreat }

        Phase CurPhase
        {
            get => (Phase)NetPhase;
            set => NetPhase = (byte)value;
        }

        float _phaseUntil, _nextVomit, _nextVomitTick, _nextVomitFx;
        bool _mobCalled;

        protected override SoundDef IdleVoice => Sfx.Bank.boomerIdle;
        protected override Vector2 IdleInterval => new Vector2(1.8f, 3.5f);
        protected override SoundDef DeathVoice => null; // 폭발음으로 대신

        public override float PoseArmsForward => CurPhase == Phase.Vomit ? 0.6f : 0.15f;
        public override float PoseCrouch => CurPhase == Phase.Vomit ? 0.3f : 0f;
        protected override float SightRange => 12f; // 눈·귀가 둔하다
        protected override float HearScale => 0.7f;

        Vector3 MouthPos => mouth != null ? mouth.position : transform.position + Vector3.up * 1.5f;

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
                case Phase.Approach:
                    if (DistanceTo(t) <= vomitRange - 0.5f && now >= _nextVomit && CanSee(t, vomitRange + 1f))
                    {
                        CurPhase = Phase.Windup;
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
                        CurPhase = Phase.Vomit;
                        _phaseUntil = now + vomitDuration;
                        _mobCalled = false;
                    }
                    break;
                case Phase.Vomit:
                    Face(t.Position, dt);
                    if (now >= _nextVomitTick)
                    {
                        _nextVomitTick = now + 0.1f;
                        SprayBile(MouthPos);
                    }
                    if (now >= _phaseUntil)
                    {
                        CurPhase = Phase.Retreat;
                        _phaseUntil = now + 4f;
                        _nextVomit = now + vomitCooldown;
                    }
                    break;
                case Phase.Retreat:
                    Vector3 away = transform.position + (transform.position - t.Position).normalized * 6f;
                    if (NavMesh.SamplePosition(away, out NavMeshHit hit, 3f, NavMesh.AllAreas)) MoveTo(hit.position, runSpeed);
                    FaceVelocity(dt);
                    if (now >= _phaseUntil) CurPhase = Phase.Approach;
                    break;
            }
        }

        // 모든 피어: 구토 줄기 (복제된 단계)
        protected override void UpdateVisuals(float dt)
        {
            if (CurPhase != Phase.Vomit || Time.time < _nextVomitFx) return;
            _nextVomitFx = Time.time + 0.1f;
            FX.Bile(MouthPos, transform.forward);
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

        // 서버: 폭발 담즙 + 넉백
        protected override void OnDied(DamageInfo info)
        {
            base.OnDied(info);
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
        }

        // 모든 피어: 터지는 연출, 터진 몸은 사라진다
        protected override void OnDeathFx(Vector3 point, Vector3 direction)
        {
            Vector3 center = transform.position + Vector3.up;
            FX.BileBurst(center);
            Sfx.Play(Sfx.Bank.boomerExplode, center);
            foreach (Renderer r in GetComponentsInChildren<Renderer>()) r.enabled = false;
        }
    }
}
