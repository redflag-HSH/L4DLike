using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;

namespace L4D
{
    public enum SpecialType { Hunter, Boomer, Smoker, Tank }

    // 특수 감염자 공통: NavMesh 추적, 경직, 제압(pin), 사망 물리.
    [RequireComponent(typeof(NavMeshAgent))]
    public abstract class SpecialInfected : MonoBehaviour, IShoveable
    {
        public static readonly List<SpecialInfected> All = new List<SpecialInfected>();
        public static event Action<SpecialInfected> AnyDied;

        [Header("Common")]
        public float runSpeed = 5.5f;
        public float turnSpeed = 540f;
        public float staggerTime = 0.9f;
        public float staggerPush = 3f;
        public float corpseLifetime = 12f;

        public abstract SpecialType Type { get; }
        public Survivor Target { get; protected set; }
        public Survivor Pinned { get; private set; }
        public bool IsDead { get; private set; }
        public bool IsStaggered => Time.time < _staggerUntil;
        public Vector3 Velocity => Agent != null && Agent.enabled ? Agent.velocity : _manualVelocity;
        public Health Health { get; private set; }
        public float StaggerAmount => IsStaggered ? Mathf.Clamp01((_staggerUntil - Time.time) / staggerTime) : 0f;

        // SpecialVisual 이 읽는 자세 값 (0~1)
        public virtual float PoseCrouch => 0f;
        public virtual float PoseArmsForward => 0.3f;
        public virtual float PoseArmsUp => 0f;

        protected NavMeshAgent Agent { get; private set; }
        protected Rigidbody Body { get; private set; }
        protected Vector3 _manualVelocity;

        float _staggerUntil, _nextRepath, _nextRetarget, _nextVoice;
        Vector3 _staggerVelocity;

        protected static readonly Vector3 VoiceOffset = new Vector3(0f, 1.5f, 0f);

        // 경고음: 살아있는 동안 주기적으로 내는 특유의 소리 (헌터 으르렁, 부머 꾸르륵, 스모커 기침, 탱크 숨소리)
        protected virtual SoundDef IdleVoice => null;
        protected virtual Vector2 IdleInterval => new Vector2(2.5f, 5f);
        protected virtual SoundDef DeathVoice => Sfx.Bank.zombieDeath;

        protected virtual void Awake()
        {
            Agent = GetComponent<NavMeshAgent>();
            Health = GetComponent<Health>();
            Body = GetComponent<Rigidbody>();
            Agent.updateRotation = false;
            Agent.speed = runSpeed;
            Health.Damaged += OnDamaged;
            Health.Died += OnDied;
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            All.Clear();
            AnyDied = null;
        }

        protected virtual void Start()
        {
            MusicDirector.SpecialSpawned(Type);
            _nextVoice = Time.time + Random.Range(0.3f, 1.5f);
        }

        // 목소리/동작음 (머리 위치를 따라감). 다음 경고음을 hold 초 미룬다
        protected void Say(SoundDef def, float hold = 1.5f)
        {
            Sfx.PlayAttached(def, transform, VoiceOffset);
            _nextVoice = Mathf.Max(_nextVoice, Time.time + hold);
        }

        void Update()
        {
            if (IsDead) return;
            if (Time.time >= _nextVoice && Pinned == null)
            {
                Vector2 iv = IdleInterval;
                _nextVoice = Time.time + Random.Range(iv.x, iv.y);
                Sfx.PlayAttached(IdleVoice, transform, VoiceOffset);
            }
            if (IsStaggered)
            {
                _staggerVelocity = Vector3.MoveTowards(_staggerVelocity, Vector3.zero, staggerPush * 2.5f * Time.deltaTime);
                if (Agent.enabled && Agent.isOnNavMesh) Agent.Move(_staggerVelocity * Time.deltaTime);
                return;
            }
            Think(Time.time, Time.deltaTime);
        }

        protected abstract void Think(float now, float dt);

        // ---------------- helpers ----------------

        protected Survivor PickTarget(float now)
        {
            if (now < _nextRetarget && Target != null && Target.IsAlive) return Target;
            _nextRetarget = now + Random.Range(0.8f, 1.5f);
            Survivor best = null;
            float bestScore = float.MaxValue;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive || s.IsPinned) continue;
                float d = (s.Position - transform.position).sqrMagnitude;
                if (s.IsIncapacitated) d *= 4f; // 서 있는 생존자 우선
                if (d < bestScore)
                {
                    bestScore = d;
                    best = s;
                }
            }
            Target = best;
            return best;
        }

        protected void MoveTo(Vector3 position, float speed)
        {
            if (!Agent.enabled || !Agent.isOnNavMesh) return;
            Agent.isStopped = false;
            Agent.speed = speed;
            if (Time.time >= _nextRepath)
            {
                _nextRepath = Time.time + Random.Range(0.25f, 0.4f);
                Agent.SetDestination(position);
            }
        }

        protected void StopMoving()
        {
            if (Agent.enabled && Agent.isOnNavMesh) Agent.isStopped = true;
        }

        protected void Face(Vector3 point, float dt)
        {
            Vector3 d = point - transform.position;
            d.y = 0f;
            if (d.sqrMagnitude < 0.001f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(d), turnSpeed * dt);
        }

        protected void FaceVelocity(float dt)
        {
            Vector3 v = Velocity;
            v.y = 0f;
            if (v.sqrMagnitude > 0.1f) Face(transform.position + v, dt);
        }

        protected bool CanSee(Survivor s, float maxDistance)
        {
            Vector3 eye = transform.position + Vector3.up * 1.6f;
            Vector3 to = s.ChestPosition - eye;
            return to.sqrMagnitude <= maxDistance * maxDistance && PhysicsUtil.HasLineOfSight(eye, s.ChestPosition);
        }

        protected float DistanceTo(Survivor s) => Vector3.Distance(transform.position, s.Position);

        // ---------------- pin ----------------

        protected void BeginPin(Survivor s)
        {
            if (s == null || s.SurvivorHealth == null || s.IsPinned) return;
            Pinned = s;
            s.SurvivorHealth.PinnedBy = this;
            s.Items?.Holster();
            if (AIDirector.I != null) AIDirector.I.AddIntensity(s, 0.35f);
            OnPinStarted(s);
        }

        public void ReleasePin()
        {
            if (Pinned == null) return;
            Survivor s = Pinned;
            Pinned = null;
            if (s.SurvivorHealth != null && s.SurvivorHealth.PinnedBy == this) s.SurvivorHealth.PinnedBy = null;
            if (s.Motor != null) s.Motor.ForcedVelocity = null;
            OnPinReleased(s);
        }

        protected virtual void OnPinStarted(Survivor s) { }
        protected virtual void OnPinReleased(Survivor s) { }

        // ---------------- reactions ----------------

        public virtual void Shove(Vector3 direction, GameObject by)
        {
            if (IsDead) return;
            ReleasePin();
            Stagger(direction, 1f);
        }

        public virtual void Stagger(Vector3 direction, float power)
        {
            if (IsDead) return;
            direction.y = 0f;
            _staggerVelocity = direction.normalized * staggerPush * power;
            _staggerUntil = Time.time + staggerTime * Mathf.Clamp(power, 0.6f, 1.4f);
            StopMoving();
        }

        protected virtual void OnDamaged(DamageInfo info)
        {
            if (IsDead) return;
            if (Target == null && info.attacker != null) Target = info.attacker.GetComponent<Survivor>();
        }

        protected virtual void OnDied(DamageInfo info)
        {
            IsDead = true;
            ReleasePin();
            All.Remove(this);
            AnyDied?.Invoke(this);
            Sfx.PlayAttached(DeathVoice, transform, VoiceOffset);

            if (Agent.enabled) Agent.enabled = false;
            SetLayer(gameObject, Layers.Debris);
            FX.BloodBurst(info.point, info.direction, 16);
            if (Body != null)
            {
                Body.isKinematic = false;
                Body.useGravity = true;
                Vector3 dir = info.direction.sqrMagnitude > 0.01f ? info.direction.normalized : -transform.forward;
                Body.AddForceAtPosition((dir + Vector3.up * 0.2f) * 4f, info.point, ForceMode.VelocityChange);
            }
            Destroy(gameObject, corpseLifetime);
        }

        protected static void SetLayer(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayer(c.gameObject, layer);
        }

        // 수동 이동 (도약 등) 뒤 NavMesh 로 복귀
        protected void RestoreAgent()
        {
            if (NavMesh.SamplePosition(transform.position, out NavMeshHit hit, 3f, NavMesh.AllAreas))
            {
                Agent.enabled = true;
                Agent.Warp(hit.position);
            }
            _manualVelocity = Vector3.zero;
        }
    }
}
