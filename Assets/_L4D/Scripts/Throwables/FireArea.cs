using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 화염병 불 (각 피어가 같은 시드로 같은 불 자리를 만든다 — ThrowableProjectile 이 시작 시각·자리를 복제).
    //   깨진 자리에서 바깥으로 고리 모양 후보 점을 놓고, 가운데에서 가로로 막히지 않고 아래에 바닥이 있는 점만 불 자리로 (벽 너머·낭떠러지로 번지지 않게).
    //   표현 = 불꽃(가산)·연기 파티클을 불 자리에서 뿜음 + 깜빡이는 주황 조명 + 불 소리. 끝나기 2초 전부터 사그라든다.
    //   서버: 0.25초마다 불 자리 1m 안에 선 대상에게 화염 피해 (커먼 ≈ 1.5초, 특수 감염자·탱크·인간형 적·생존자)
    public class FireArea : MonoBehaviour
    {
        public const float Duration = 15f;
        public const float Radius = 3.8f;
        const float PatchRadius = 1.05f;
        const float Tick = 0.25f;

        // 초당 피해
        const float CommonDps = 45f, SpecialDps = 45f, TankDps = 80f, HumanDps = 25f, SurvivorDps = 9f;

        readonly List<Vector3> _patches = new List<Vector3>();
        ParticleSystem _flames, _smoke;
        Light _light;
        int _loop;
        float _start, _end, _nextTick, _emitAcc, _smokeAcc;
        bool _server;
        Survivor _thrower;
        Vector3 _center;

        public int PatchCount => _patches.Count;
        public float Remaining => _end - Time.time;
        public static readonly List<FireArea> Active = new List<FireArea>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active.Clear();

        void OnEnable() => Active.Add(this);
        void OnDisable() => Active.Remove(this);

        // elapsed = 이미 지난 시간 (중간 참가)
        public static FireArea Create(Transform parent, Vector3 point, int seed, float elapsed, bool server, Survivor thrower)
        {
            var go = new GameObject("FireArea");
            go.transform.SetParent(parent, true);
            go.transform.position = point;
            var f = go.AddComponent<FireArea>();
            f.Init(point, seed, elapsed, server, thrower);
            return f;
        }

        void Init(Vector3 point, int seed, float elapsed, bool server, Survivor thrower)
        {
            _server = server;
            _thrower = thrower;
            _start = Time.time - elapsed;
            _end = _start + Duration;
            _center = point;
            if (Physics.Raycast(point + Vector3.up * 0.5f, Vector3.down, out RaycastHit g, 2.5f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                _center = g.point;
            BuildPatches(seed);
            BuildVisuals();
        }

        void BuildPatches(int seed)
        {
            var rng = new System.Random(seed);
            _patches.Add(_center + Vector3.up * 0.02f);
            Vector3 from = _center + Vector3.up * 0.4f;
            int[] counts = { 6, 10, 14 };
            float[] radii = { 1.25f, 2.5f, 3.6f };
            for (int ring = 0; ring < counts.Length; ring++)
            {
                float offset = (float)rng.NextDouble() * Mathf.PI * 2f;
                for (int i = 0; i < counts[ring]; i++)
                {
                    float a = offset + i * Mathf.PI * 2f / counts[ring] + ((float)rng.NextDouble() - 0.5f) * 0.4f;
                    float r = radii[ring] * (0.85f + (float)rng.NextDouble() * 0.25f);
                    Vector3 p = _center + new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * r;
                    // 가운데에서 가로로 막히면(벽) 안 번진다
                    if (Physics.Linecast(from, p + Vector3.up * 0.4f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                    if (!Physics.Raycast(p + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 2.6f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                    if (Mathf.Abs(hit.point.y - _center.y) > 1.1f || hit.normal.y < 0.6f) continue;
                    _patches.Add(hit.point + Vector3.up * 0.02f);
                }
            }
        }

        void BuildVisuals()
        {
            GameDatabase db = GameDatabase.I;
            _flames = MakeSystem("Flames", db != null && db.flameMaterial != null ? db.flameMaterial : null, -0.6f, true);
            _smoke = MakeSystem("FireSmoke", db != null ? db.particleMaterial : null, -0.12f, false);

            var lg = new GameObject("FireLight");
            lg.transform.SetParent(transform, false);
            lg.transform.position = _center + Vector3.up * 1.4f;
            _light = lg.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = new Color(1f, 0.55f, 0.2f);
            _light.range = 11f;
            _light.intensity = 4f;
            _light.shadows = LightShadows.None;
            var flicker = lg.AddComponent<LightFlicker>();
            flicker.speed = 11f;
            flicker.amount = 0.4f;

            if (Sfx.Bank != null && Sfx.Bank.fireLoop != null) _loop = Sfx.Loop(Sfx.Bank.fireLoop, transform, 1.4f);
        }

        ParticleSystem MakeSystem(string name, Material mat, float gravity, bool flame)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.loop = false;
            main.playOnAwake = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.gravityModifier = gravity;
            main.maxParticles = flame ? 700 : 300;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            if (flame)
                g.SetKeys(
                    new[] { new GradientColorKey(new Color(1f, 0.85f, 0.45f), 0f), new GradientColorKey(new Color(1f, 0.45f, 0.1f), 0.4f), new GradientColorKey(new Color(0.6f, 0.12f, 0.04f), 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.12f), new GradientAlphaKey(0.7f, 0.6f), new GradientAlphaKey(0f, 1f) });
            else
                g.SetKeys(
                    new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.55f, 0.2f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = flame ? new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.35f)) : new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 1.8f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        void Update()
        {
            float now = Time.time;
            float left = _end - now;
            // 끝나기 2초 전부터 사그라든다
            float k = Mathf.Clamp01(left / 2f) * Mathf.Clamp01((now - _start) / 0.25f + 0.3f);
            if (_light != null) _light.intensity = 4f * k;
            if (left > 0f) Emit(k);
            if (left <= 0f && _loop != 0)
            {
                Sfx.Stop(_loop, 1f);
                _loop = 0;
            }
            if (_server && left > 0f && now >= _nextTick)
            {
                _nextTick = now + Tick;
                Damage();
            }
        }

        void Emit(float k)
        {
            float dt = Time.deltaTime;
            _emitAcc += dt * 26f * _patches.Count * k;
            _smokeAcc += dt * 2.2f * _patches.Count * k;
            while (_emitAcc >= 1f)
            {
                _emitAcc -= 1f;
                Vector3 p = _patches[Random.Range(0, _patches.Count)] + new Vector3(Random.Range(-0.45f, 0.45f), 0.05f, Random.Range(-0.45f, 0.45f));
                var ep = new ParticleSystem.EmitParams
                {
                    position = p,
                    velocity = new Vector3(Random.Range(-0.2f, 0.2f), Random.Range(0.9f, 2.1f), Random.Range(-0.2f, 0.2f)),
                    startSize = Random.Range(0.45f, 0.95f) * Mathf.Lerp(0.5f, 1f, k),
                    startLifetime = Random.Range(0.35f, 0.75f),
                    startColor = Color.white,
                    rotation = Random.Range(0f, 360f),
                };
                _flames.Emit(ep, 1);
            }
            while (_smokeAcc >= 1f)
            {
                _smokeAcc -= 1f;
                Vector3 p = _patches[Random.Range(0, _patches.Count)] + Vector3.up * 0.8f;
                var ep = new ParticleSystem.EmitParams
                {
                    position = p,
                    velocity = new Vector3(Random.Range(-0.3f, 0.3f), Random.Range(1f, 1.8f), Random.Range(-0.3f, 0.3f)),
                    startSize = Random.Range(0.8f, 1.5f),
                    startLifetime = Random.Range(1.5f, 2.6f),
                    startColor = new Color(0.12f, 0.11f, 0.1f, 0.7f),
                };
                _smoke.Emit(ep, 1);
            }
        }

        // 그 자리가 불 안인가 (불 자리 1m 안, 높이 1.8m 까지)
        public bool Burns(Vector3 p)
        {
            if (Time.time >= _end) return false;
            if ((p - _center).sqrMagnitude > (Radius + PatchRadius + 2f) * (Radius + PatchRadius + 2f)) return false;
            foreach (Vector3 q in _patches)
            {
                float dy = p.y - q.y;
                if (dy < -0.6f || dy > 1.8f) continue;
                float dx = p.x - q.x, dz = p.z - q.z;
                if (dx * dx + dz * dz <= PatchRadius * PatchRadius) return true;
            }
            return false;
        }

        // 서버: 불 안의 대상에게 피해
        void Damage()
        {
            GameObject attacker = _thrower != null ? _thrower.gameObject : gameObject;
            for (int i = CommonInfected.All.Count - 1; i >= 0; i--)
            {
                CommonInfected z = CommonInfected.All[i];
                if (z == null || z.IsDead || !Burns(z.transform.position)) continue;
                if (z.TryGetComponent(out Health h)) h.TakeDamage(Info(CommonDps, z.transform.position, attacker, Team.Survivor));
            }
            foreach (SpecialInfected s in SpecialInfected.All)
            {
                if (s == null || !Burns(s.transform.position) || !s.TryGetComponent(out Health h) || !h.IsAlive) continue;
                h.TakeDamage(Info(s is Tank ? TankDps : SpecialDps, s.transform.position, attacker, Team.Survivor));
            }
            foreach (HumanNPC n in HumanNPC.All)
            {
                if (n == null || !n.IsAlive || n.Health == null || !Burns(n.transform.position)) continue;
                n.Health.TakeDamage(Info(HumanDps, n.transform.position, attacker, Team.Survivor));
            }
            // 생존자: 협동 = 환경 피해 (아군 사격 배율 없음), PVP = 던진 사람의 피해 (팀·휴전 규칙)
            foreach (Survivor s in Survivor.All)
            {
                if (s == null || !s.IsAlive || s.SurvivorHealth == null || !Burns(s.Position)) continue;
                s.SurvivorHealth.TakeDamage(Info(SurvivorDps, s.Position, GameRules.Pvp ? attacker : gameObject, GameRules.Pvp ? Team.Survivor : Team.Neutral));
            }
        }

        static DamageInfo Info(float dps, Vector3 at, GameObject attacker, Team team) => new DamageInfo
        {
            amount = dps * Tick, type = DamageType.Fire, point = at + Vector3.up, direction = Vector3.up, attacker = attacker, attackerTeam = team,
        };

        void OnDestroy()
        {
            if (_loop != 0) Sfx.Stop(_loop, 0.3f);
        }
    }
}
