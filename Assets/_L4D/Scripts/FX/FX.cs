using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    public enum Surface { Environment, Flesh }

    // 전역 이펙트: 공유 파티클 시스템에 Emit + 트레이서 라인 풀. 첫 사용 시 자동 생성된다.
    public class FX : MonoBehaviour
    {
        static FX _instance;

        ParticleSystem _sparks, _dust, _blood, _bile, _smoke, _flame;
        readonly List<TracerLine> _tracers = new List<TracerLine>();
        int _tracerCursor;

        class TracerLine
        {
            public LineRenderer line;
            public float life, maxLife;
            public Color color;
        }

        static FX I
        {
            get
            {
                if (_instance == null)
                {
                    var go = new GameObject("[FX]");
                    _instance = go.AddComponent<FX>();
                    _instance.Init();
                }
                return _instance;
            }
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        void Init()
        {
            GameDatabase db = GameDatabase.I;
            Material particleMat = db != null && db.particleMaterial != null
                ? db.particleMaterial
                : new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            Material tracerMat = db != null && db.tracerMaterial != null ? db.tracerMaterial : particleMat;

            _sparks = CreateSystem("Sparks", particleMat, 1.2f);
            _dust = CreateSystem("Dust", particleMat, -0.05f);
            _blood = CreateSystem("Blood", particleMat, 1.4f);
            _bile = CreateSystem("Bile", particleMat, 0.9f);
            _smoke = CreateSystem("Smoke", particleMat, -0.08f);
            _flame = CreateSystem("Flame", db != null && db.flameMaterial != null ? db.flameMaterial : particleMat, -0.3f);

            for (int i = 0; i < 32; i++)
            {
                var go = new GameObject("Tracer");
                go.transform.SetParent(transform, false);
                var lr = go.AddComponent<LineRenderer>();
                lr.sharedMaterial = tracerMat;
                lr.positionCount = 2;
                lr.useWorldSpace = true;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.numCapVertices = 0;
                lr.enabled = false;
                _tracers.Add(new TracerLine { line = lr });
            }
        }

        ParticleSystem CreateSystem(string name, Material mat, float gravity)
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
            main.maxParticles = 2000;
            main.startLifetime = 0.5f;

            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;

            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0f, 1f) });
            col.color = g;

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.4f));

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        void Update()
        {
            float dt = Time.deltaTime;
            foreach (TracerLine t in _tracers)
            {
                if (!t.line.enabled) continue;
                t.life -= dt;
                if (t.life <= 0f)
                {
                    t.line.enabled = false;
                    continue;
                }
                Color c = t.color;
                c.a *= t.life / t.maxLife;
                t.line.startColor = c;
                t.line.endColor = new Color(c.r, c.g, c.b, c.a * 0.2f);
            }
        }

        static void Emit(ParticleSystem ps, Vector3 pos, Vector3 velocity, float size, float life, Color color)
        {
            var ep = new ParticleSystem.EmitParams
            {
                position = pos,
                velocity = velocity,
                startSize = size,
                startLifetime = life,
                startColor = color,
                applyShapeToPosition = false,
            };
            ps.Emit(ep, 1);
        }

        static Vector3 Cone(Vector3 normal, float spread)
        {
            return (normal + Random.insideUnitSphere * spread).normalized;
        }

        // --- public API ---

        public static void Impact(Vector3 point, Vector3 normal, Surface surface)
        {
            FX fx = I;
            Vector3 p = point + normal * 0.02f;
            if (surface == Surface.Flesh)
            {
                for (int i = 0; i < 10; i++)
                    Emit(fx._blood, p, Cone(normal, 0.8f) * Random.Range(1f, 4.5f), Random.Range(0.05f, 0.13f), Random.Range(0.3f, 0.7f),
                        new Color(Random.Range(0.35f, 0.55f), 0.02f, 0.02f, 1f));
                return;
            }
            for (int i = 0; i < 6; i++)
                Emit(fx._sparks, p, Cone(normal, 0.7f) * Random.Range(3f, 8f), Random.Range(0.02f, 0.04f), Random.Range(0.1f, 0.3f),
                    new Color(1f, Random.Range(0.6f, 0.85f), 0.3f, 1f));
            for (int i = 0; i < 4; i++)
                Emit(fx._dust, p, Cone(normal, 0.5f) * Random.Range(0.3f, 1.2f), Random.Range(0.12f, 0.3f), Random.Range(0.4f, 0.9f),
                    new Color(0.55f, 0.53f, 0.5f, 0.6f));
        }

        // 피 튀김 (방향성) - 좀비 절단/사망 연출용
        public static void BloodBurst(Vector3 point, Vector3 direction, int count)
        {
            FX fx = I;
            for (int i = 0; i < count; i++)
                Emit(fx._blood, point, Cone(direction, 1.2f) * Random.Range(1.5f, 5f), Random.Range(0.06f, 0.16f), Random.Range(0.4f, 0.9f),
                    new Color(Random.Range(0.3f, 0.5f), 0.02f, 0.02f, 1f));
        }

        // 부머 구토: 입에서 앞쪽 부채꼴로 녹색 액체
        public static void Bile(Vector3 origin, Vector3 forward)
        {
            FX fx = I;
            for (int i = 0; i < 12; i++)
                Emit(fx._bile, origin, Cone(forward, 0.35f) * Random.Range(4f, 8f), Random.Range(0.08f, 0.18f), Random.Range(0.5f, 0.9f),
                    new Color(Random.Range(0.35f, 0.5f), Random.Range(0.5f, 0.65f), 0.1f, 0.9f));
        }

        public static void BileBurst(Vector3 center)
        {
            FX fx = I;
            for (int i = 0; i < 60; i++)
                Emit(fx._bile, center, Random.onUnitSphere * Random.Range(2f, 7f) + Vector3.up * 2f, Random.Range(0.1f, 0.25f), Random.Range(0.6f, 1.2f),
                    new Color(Random.Range(0.35f, 0.5f), Random.Range(0.5f, 0.65f), 0.1f, 0.9f));
        }

        public static void SmokeBurst(Vector3 center)
        {
            FX fx = I;
            for (int i = 0; i < 24; i++)
                Emit(fx._smoke, center + Random.insideUnitSphere * 0.5f, Random.insideUnitSphere * 1.2f + Vector3.up * 0.4f, Random.Range(0.6f, 1.4f), Random.Range(1.5f, 3f),
                    new Color(0.45f, 0.45f, 0.42f, 0.45f));
        }

        // 폭발 (수류탄·파이프 폭탄, 화염병은 scale 0.35): 불덩이 + 불꽃 + 연기 + 흙먼지 + 잠깐 번쩍이는 빛
        public static void Explosion(Vector3 center, float scale = 1f)
        {
            FX fx = I;
            Vector3 c = center + Vector3.up * 0.3f;
            int fire = Mathf.RoundToInt(40 * scale);
            for (int i = 0; i < fire; i++)
                Emit(fx._flame, c + Random.insideUnitSphere * 0.4f * scale, Random.insideUnitSphere * 5f * scale + Vector3.up * 2.5f * scale, Random.Range(0.8f, 1.8f) * scale, Random.Range(0.25f, 0.55f),
                    new Color(1f, Random.Range(0.6f, 0.85f), 0.35f, 1f));
            for (int i = 0; i < Mathf.RoundToInt(30 * scale); i++)
                Emit(fx._sparks, c, Random.onUnitSphere * Random.Range(6f, 16f) * scale + Vector3.up * 3f, Random.Range(0.03f, 0.06f), Random.Range(0.3f, 0.8f),
                    new Color(1f, Random.Range(0.6f, 0.85f), 0.3f, 1f));
            for (int i = 0; i < Mathf.RoundToInt(26 * scale); i++)
                Emit(fx._smoke, c + Random.insideUnitSphere * 1.2f * scale, Random.insideUnitSphere * 2.5f * scale + Vector3.up * 1.6f, Random.Range(1.6f, 3.2f) * scale, Random.Range(2.5f, 4.5f),
                    new Color(0.2f, 0.19f, 0.18f, 0.55f));
            for (int i = 0; i < Mathf.RoundToInt(20 * scale); i++)
                Emit(fx._dust, center + Vector3.up * 0.1f, new Vector3(Random.Range(-1f, 1f), Random.Range(0.1f, 0.6f), Random.Range(-1f, 1f)) * 7f * scale, Random.Range(0.3f, 0.7f), Random.Range(0.6f, 1.2f),
                    new Color(0.5f, 0.47f, 0.42f, 0.6f));
            fx.Flash(c, scale);
        }

        // 폭발 빛 (짧게, 그림자 없음 — 하나를 다시 쓴다)
        Light _flash;
        float _flashUntil, _flashPeak;

        void Flash(Vector3 at, float scale)
        {
            if (_flash == null)
            {
                var go = new GameObject("ExplosionFlash");
                go.transform.SetParent(transform, false);
                _flash = go.AddComponent<Light>();
                _flash.type = LightType.Point;
                _flash.color = new Color(1f, 0.7f, 0.35f);
                _flash.shadows = LightShadows.None;
            }
            _flash.transform.position = at + Vector3.up * 0.8f;
            _flash.range = 16f * Mathf.Max(0.5f, scale);
            _flashPeak = 9f * Mathf.Max(0.4f, scale);
            _flashUntil = Time.time + 0.28f;
            _flash.intensity = _flashPeak;
            _flash.enabled = true;
        }

        void LateUpdate()
        {
            if (_flash == null || !_flash.enabled) return;
            float left = _flashUntil - Time.time;
            if (left <= 0f) _flash.enabled = false;
            else _flash.intensity = _flashPeak * (left / 0.28f);
        }

        public static void Tracer(Vector3 from, Vector3 to, Color color, float width = 0.03f, float duration = 0.07f)
        {
            // 총알이 지나간 연막에 잠깐 구멍 (모든 사격 연출 — 내 사격·원격 ShotRpc·인간형 적 — 이 여기를 지난다)
            if (SmokeVolume.Active.Count > 0) SmokeVolume.DisturbSegment(from, to);
            FX fx = I;
            TracerLine t = fx._tracers[fx._tracerCursor];
            fx._tracerCursor = (fx._tracerCursor + 1) % fx._tracers.Count;
            t.line.enabled = true;
            t.line.SetPosition(0, from);
            t.line.SetPosition(1, to);
            t.line.startWidth = width;
            t.line.endWidth = width * 0.5f;
            t.color = color;
            t.life = t.maxLife = duration;
            t.line.startColor = color;
            t.line.endColor = color;
        }
    }
}
