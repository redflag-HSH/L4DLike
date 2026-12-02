using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 던진 투척물 (네트워크 프리팹 하나, 종류는 복제 값).
    //   서버: 물리(튕김·굴러감)·신관·부딪힘 판정·피해·유인. 클라이언트는 키네마틱 + NetworkTransform 으로 따라간다 (탱크 바위와 같은 방식).
    //   효과 시작(터짐·깨짐)은 ThrowNet(단계·자리·시각)으로 복제 → 각 피어가 같은 자리에서 연출 (연막 복셀 채우기·불·폭발·담즙 튀김).
    //   중간 참가자는 지난 시간만큼 앞당겨 시작 (연막은 바로 다 찬 채, 불은 남은 시간만).
    //   투사체 레이어는 Debris (생존자·좀비 몸에 튕기지 않음). 깨지는 병은 서버가 FixedUpdate 마다 지나온 길로 캐릭터를 SphereCast 해서 맞으면 깨진다
    [RequireComponent(typeof(Rigidbody))]
    public class ThrowableProjectile : NetBehaviour
    {
        // 종류별 모델 (번호 = ThrowableType, 0 비움). 빌더(ThrowableFactory)가 채운다
        public GameObject[] models = new GameObject[Throwables.Count];
        [Tooltip("파이프 폭탄 깜빡이 (빨간 점광원)")]
        public Light blinkLight;
        public Renderer blinkRenderer;

        public struct ThrowNet : INetworkSerializeByMemcpy
        {
            public ThrowableType type;
            public byte phase;      // 0 날아감, 1 효과 중
            public float thrownAt;  // 서버 시각
            public float effectAt;
            public Vector3 effectPos;
            public ulong thrower;   // 던진 생존자 NetworkObjectId (없으면 0)
        }

        readonly NetworkVariable<ThrowNet> _net = new NetworkVariable<ThrowNet>(default, Everyone, ServerWrite);

        public ThrowableType Type => _net.Value.type;
        public bool Triggered => _net.Value.phase != 0;
        public Vector3 EffectPosition => _net.Value.effectPos;
        public float ThrownAt => _net.Value.thrownAt;
        public SmokeVolume Smoke { get; private set; }
        public FireArea Fire { get; private set; }

        public static readonly System.Collections.Generic.List<ThrowableProjectile> All = new System.Collections.Generic.List<ThrowableProjectile>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        Rigidbody _rb;
        Collider _col;
        ThrowableType _shownType = (ThrowableType)255;
        byte _shownPhase;
        // 서버
        Survivor _thrower;
        Lure _lure;
        Vector3 _lastPos;
        float _nextBounceSound, _despawnAt = -1f;
        float _nextBeep;

        void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _col = GetComponent<Collider>();
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        // ---------------- 서버: 던지기 ----------------

        public static ThrowableProjectile Launch(ThrowableType type, Vector3 origin, Vector3 velocity, Survivor thrower)
        {
            GameDatabase db = GameDatabase.I;
            if (!Net.IsAuthority || db == null || db.throwable == null || type == ThrowableType.None) return null;
            GameObject go = Object.Instantiate(db.throwable, origin, Quaternion.LookRotation(velocity.sqrMagnitude > 0.01f ? velocity : Vector3.forward));
            var p = go.GetComponent<ThrowableProjectile>();
            p._thrower = thrower;
            p._net.Value = new ThrowNet { type = type, thrownAt = Net.Now, thrower = thrower != null ? Net.IdOf(thrower) : 0 };
            p._lastPos = origin;
            p.ApplyModel();
            p._rb.isKinematic = false;
            p._rb.linearVelocity = velocity;
            p._rb.angularVelocity = type == ThrowableType.Grenade40 ? Vector3.zero : Random.insideUnitSphere * (type == ThrowableType.Molotov || type == ThrowableType.Bile ? 9f : 6f);
            // 던진 사람 몸에 걸리지 않게
            if (thrower != null && p._col != null)
                foreach (Collider c in thrower.GetComponentsInChildren<Collider>())
                    Physics.IgnoreCollision(p._col, c);
            if (type == ThrowableType.PipeBomb) p._lure = Lure.Add(type, origin, go.transform, Throwables.LureRadius, Throwables.Fuse(type) + 0.2f);
            Net.Spawn(go);
            return p;
        }

        // 서버: 이 물체의 콜라이더와 부딪히지 않게 (거치 유탄발사기 자신)
        public void IgnoreColliders(Transform root)
        {
            if (_col == null || root == null) return;
            foreach (Collider c in root.GetComponentsInChildren<Collider>())
                if (!c.isTrigger) Physics.IgnoreCollision(_col, c);
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer && _rb != null) _rb.isKinematic = true;
            ApplyModel();
        }

        void ApplyModel()
        {
            ThrowableType t = _net.Value.type;
            if (t == _shownType) return;
            _shownType = t;
            for (int i = 0; i < models.Length; i++)
                if (models[i] != null) models[i].SetActive(i == (int)t && _net.Value.phase == 0);
            if (blinkLight != null) blinkLight.enabled = false;
        }

        void Update()
        {
            ThrowNet n = _net.Value;
            if (n.type != _shownType) ApplyModel();
            if (n.phase != _shownPhase && n.phase == 1)
            {
                _shownPhase = n.phase;
                BeginEffect(n, Net.Now - n.effectAt);
            }
            if (n.phase == 0 && n.type == ThrowableType.PipeBomb) UpdateBeep(n);

            if (!Auth) return;
            if (n.phase == 0)
            {
                // 신관 (깨지는 병은 너무 오래 날면 그 자리에서 깨짐)
                if (Net.Now - n.thrownAt >= Throwables.Fuse(n.type)) Trigger(transform.position);
            }
            else if (_despawnAt > 0f && Time.time >= _despawnAt)
            {
                _despawnAt = -1f;
                Net.Despawn(gameObject);
            }
        }

        // 파이프 폭탄: 터질 때가 가까울수록 빨라지는 삐삐 소리 + 빨간 깜빡이 (각 피어)
        void UpdateBeep(ThrowNet n)
        {
            float fuse = Throwables.Fuse(n.type);
            float t = Mathf.Clamp01((Net.Now - n.thrownAt) / fuse);
            float interval = Mathf.Lerp(0.55f, 0.07f, t * t);
            bool on = Time.time < _nextBeep - interval * 0.55f;
            if (Time.time >= _nextBeep)
            {
                _nextBeep = Time.time + interval;
                if (Sfx.Bank != null) Sfx.PlayAttached(Sfx.Bank.pipeBeep, transform, Vector3.zero, 1f, Mathf.Lerp(1f, 1.15f, t));
                on = true;
            }
            if (blinkLight != null) blinkLight.enabled = on;
            if (blinkRenderer != null) blinkRenderer.enabled = on;
        }

        void FixedUpdate()
        {
            if (!Auth || _net.Value.phase != 0) return;
            Vector3 p = _rb.position;
            // 깨지는 병: 지나온 길에 좀비·사람이 있으면 깨진다
            if (Throwables.Shatters(_net.Value.type) && Net.Now - _net.Value.thrownAt > 0.05f)
            {
                Vector3 d = p - _lastPos;
                float m = d.magnitude;
                if (m > 0.001f && Physics.SphereCast(_lastPos, 0.12f, d / m, out RaycastHit hit, m, Layers.CharacterMask, QueryTriggerInteraction.Ignore))
                {
                    bool self = _thrower != null && hit.collider.transform.IsChildOf(_thrower.transform);
                    if (!self || Net.Now - _net.Value.thrownAt > 0.5f)
                    {
                        Trigger(hit.point);
                        return;
                    }
                }
            }
            _lastPos = p;
        }

        void OnCollisionEnter(Collision c)
        {
            if (!Auth || _net.Value.phase != 0) return;
            ThrowableType t = _net.Value.type;
            if (Throwables.Shatters(t))
            {
                Trigger(c.contactCount > 0 ? c.GetContact(0).point : transform.position);
                return;
            }
            // 튕기는 소리 (서버 → 모두)
            if (c.relativeVelocity.magnitude > 1.5f && Time.time >= _nextBounceSound && Sfx.Bank != null)
            {
                _nextBounceSound = Time.time + 0.12f;
                NetFx.Sound(Sfx.Bank.grenadeBounce, transform.position, Mathf.Clamp01(c.relativeVelocity.magnitude / 8f), t == ThrowableType.PipeBomb ? 0.8f : 1f);
            }
        }

        // 서버: 터짐·깨짐
        void Trigger(Vector3 point)
        {
            ThrowNet n = _net.Value;
            if (n.phase != 0) return;
            if (_rb != null)
            {
                if (!_rb.isKinematic)
                {
                    _rb.linearVelocity = Vector3.zero;
                    _rb.angularVelocity = Vector3.zero;
                }
                _rb.isKinematic = true;
            }
            if (_col != null) _col.enabled = false;
            n.phase = 1;
            n.effectAt = Net.Now;
            n.effectPos = point;
            _net.Value = n;
            if (_lure != null)
            {
                _lure.End();
                _lure = null;
            }
            switch (n.type)
            {
                case ThrowableType.Frag:
                case ThrowableType.PipeBomb:
                case ThrowableType.Grenade40:
                    Explode(n.type, point);
                    break;
                case ThrowableType.Bile:
                    BileSplash(point);
                    break;
                case ThrowableType.Smoke:
                    Noise.Emit(point, 8f, _thrower);
                    break;
                case ThrowableType.Molotov:
                    Noise.Emit(point, 15f, _thrower);
                    break;
            }
            _despawnAt = Time.time + Throwables.EffectLife(n.type);
        }

        // 서버: 폭발 피해 (반경 안, 가려지지 않은 대상 — 가장자리로 갈수록 약하게)
        void Explode(ThrowableType type, Vector3 at)
        {
            float radius = Throwables.BlastRadius(type), damage = Throwables.BlastDamage(type);
            Vector3 center = at + Vector3.up * 0.3f;
            GameObject attacker = _thrower != null ? _thrower.gameObject : gameObject;
            var hit = new System.Collections.Generic.HashSet<IDamageable>();
            Collider[] cols = Physics.OverlapSphere(center, radius, Layers.CharacterMask | (1 << Layers.Default), QueryTriggerInteraction.Ignore);
            foreach (Collider col in cols)
            {
                IDamageable target = Hitbox.Resolve(col, out _);
                if (target == null || !target.IsAlive || !hit.Add(target)) continue;
                var comp = target as Component;
                if (comp == null) continue;
                Vector3 tp = col.bounds.center;
                float d = Vector3.Distance(center, tp);
                if (d > radius) continue;
                if (Physics.Linecast(center, tp, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                float amount = damage * Mathf.Pow(1f - d / radius, 0.8f);
                Vector3 dir = (tp - center).sqrMagnitude > 0.01f ? (tp - center).normalized : Vector3.up;
                Team team = Team.Survivor;
                if (target is SurvivorHealth sh)
                {
                    // 파이프 폭탄은 생존자를 다치게 하지 않는다 (협동 · L4D 규칙). 수류탄: 협동 = 아군 사격 규칙(10%), 자기 자신도 같은 배율
                    if (type == ThrowableType.PipeBomb && !GameRules.Pvp) continue;
                    if (_thrower != null && sh.gameObject == _thrower.gameObject) amount *= GameRules.Pvp ? 0.5f : sh.friendlyFireScale;
                    var motor = sh.GetComponent<SurvivorMotor>();
                    if (motor != null && amount > 1f && !sh.IsIncapacitated && (type != ThrowableType.Grenade40 || GameRules.Pvp)) motor.AddImpulse(dir * Mathf.Lerp(2f, 7f, 1f - d / radius) + Vector3.up * 2f);
                }
                if (amount < 1f) continue;
                target.TakeDamage(new DamageInfo
                {
                    amount = amount, type = DamageType.Explosion, point = tp, direction = dir, attacker = attacker, attackerTeam = team,
                    stagger = Mathf.Lerp(0.6f, 1.4f, 1f - d / radius),
                });
                // 특수 감염자: 휘청 (탱크는 면역)
                if (comp.TryGetComponent(out SpecialInfected special) && !(special is Tank)) special.Stagger(dir, 1f);
            }
            Noise.Emit(at, 60f, _thrower);
        }

        // 서버: 담즙병 — 3.5m 안 커먼에게 담즙 (다른 좀비가 그 좀비를 공격), 30m 안 좀비를 20초 끌어모음
        void BileSplash(Vector3 at)
        {
            float r2 = Throwables.BileSplashRadius * Throwables.BileSplashRadius;
            foreach (CommonInfected z in CommonInfected.All)
                if (!z.IsDead && (z.transform.position - at).sqrMagnitude < r2) z.SetBiled(Throwables.BileLureSeconds);
            Lure.Add(ThrowableType.Bile, at, null, Throwables.LureRadius, Throwables.BileLureSeconds);
        }

        // ---------------- 각 피어: 연출 ----------------

        void BeginEffect(ThrowNet n, float elapsed)
        {
            foreach (GameObject m in models)
                if (m != null) m.SetActive(false);
            if (blinkLight != null) blinkLight.enabled = false;
            if (blinkRenderer != null) blinkRenderer.enabled = false;
            if (!IsServer && _col != null) _col.enabled = false;
            Vector3 p = n.effectPos;
            bool fresh = elapsed < 1f;
            SoundBank b = Sfx.Bank;
            switch (n.type)
            {
                case ThrowableType.Frag:
                case ThrowableType.PipeBomb:
                case ThrowableType.Grenade40:
                {
                    if (!fresh) break;
                    float scale = Throwables.BlastScale(n.type);
                    FX.Explosion(p, scale);
                    SmokeVolume.DisturbAt(p + Vector3.up, 4.5f * Mathf.Min(1f, scale + 0.2f), 3.5f);
                    if (b != null) Sfx.Play(b.explosion, p, n.type == ThrowableType.Grenade40 ? 0.85f : 1f, n.type == ThrowableType.Grenade40 ? 1.12f : 1f);
                    Shake(p, scale);
                    break;
                }
                case ThrowableType.Smoke:
                    Smoke = gameObject.AddComponent<SmokeVolume>();
                    Smoke.Begin(p + Vector3.up * 0.25f, elapsed);
                    if (fresh && b != null) Sfx.PlayAttached(b.smokePop, transform);
                    break;
                case ThrowableType.Molotov:
                    Fire = FireArea.Create(transform, p, (int)(NetworkObjectId + 17), elapsed, Auth, _thrower);
                    if (fresh)
                    {
                        if (b != null)
                        {
                            Sfx.Play(b.glassBreak, p);
                            Sfx.Play(b.fireIgnite, p);
                        }
                        FX.Explosion(p, 0.35f);
                    }
                    break;
                case ThrowableType.Bile:
                    if (!fresh) break;
                    FX.BileBurst(p + Vector3.up * 0.3f);
                    if (b != null)
                    {
                        Sfx.Play(b.glassBreak, p);
                        Sfx.Play(b.boomerVomit, p, 0.7f, 1.3f);
                    }
                    break;
            }
        }

        // 가까운 폭발: 내 카메라 흔들림 + 귀 먹먹함
        static void Shake(Vector3 p, float scale)
        {
            Survivor me = Survivor.Local;
            if (me == null) return;
            float d = Vector3.Distance(me.Position, p);
            if (d > 25f) return;
            var pc = me.GetComponent<PlayerController>();
            if (pc != null && pc.cam != null) pc.cam.AddShake(Mathf.Lerp(1.6f, 0.2f, d / 25f) * scale);
            if (d < 7f) Sfx.Stun(Mathf.Lerp(1.6f, 0.5f, d / 7f));
        }

        public override void OnDestroy()
        {
            if (_lure != null) _lure.End();
            base.OnDestroy();
        }
    }
}
