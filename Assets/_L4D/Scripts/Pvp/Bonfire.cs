using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 모닥불 (PVP 모닥불, 2026-12-02): 연료 0~100 이 시간에 따라 준다 (밤엔 더 빨리, 방화범 좀비가 붙으면 더 빨리).
    //   단계 = 꺼짐 / 1 불씨 / 2 모닥불 / 3 화톳불 — 단계마다 불빛·불꽃·온기 반경(생존자 체온 회복)이 커진다.
    //   E 홀드 = 지닌 장작을 모두 넣는다: 마른 장작은 바로 +연료, 젖은 장작(컬티스트가 제단에서 얻음)은 겉보기엔 똑같지만 25초 동안 불을 몰래 죽인다.
    // 네트워크: 연료 = FireNet (값·시각·초당 감소) — 장작·방화범·낮밤이 바뀔 때만 서버가 다시 쓰고 각 피어가 Net.Now 로 계산한다. 표현은 각 피어 로컬
    public class Bonfire : Interactable
    {
        public float maxFuel = 100f, startFuel = 70f;
        [Tooltip("마른 장작 하나당 연료")]
        public float woodFuel = 13f;
        [Tooltip("초당 감소 (낮 / 밤)")]
        public float burnDay = 0.4f, burnNight = 0.55f;
        [Tooltip("젖은 장작 하나: 이 시간 동안 초당 감소를 더한다 (겉으로는 마른 장작과 같다)")]
        public float wetSmother = 0.5f, wetSeconds = 25f;
        [Tooltip("단계 경계 (연료): 1 불씨 · 2 모닥불 · 3 화톳불")]
        public float level2 = 30f, level3 = 65f;
        public float[] warmRadius = { 0f, 6f, 10f, 14f };
        public float[] warmRate = { 0f, 3f, 5f, 7f };

        readonly Unity.Netcode.NetworkVariable<FireNet> _net = new Unity.Netcode.NetworkVariable<FireNet>(default, Everyone, ServerWrite);

        // 서버
        readonly List<float> _smother = new List<float>(); // 젖은 장작 효과가 끝나는 시각 (Net.Now)
        bool _night;
        float _extra;

        public float Fuel
        {
            get
            {
                FireNet f = _net.Value;
                return Mathf.Clamp(f.fuel - f.rate * (Net.Now - f.at), 0f, maxFuel);
            }
        }
        public float Rate => _net.Value.rate;
        public int Level { get { float f = Fuel; return f <= 0.01f ? 0 : f < level2 ? 1 : f < level3 ? 2 : 3; } }
        public float WarmRadius => warmRadius[Mathf.Clamp(Level, 0, warmRadius.Length - 1)];
        public float WarmRate => warmRate[Mathf.Clamp(Level, 0, warmRate.Length - 1)];
        public static readonly string[] LevelNames = { "꺼짐", "불씨", "모닥불", "화톳불" };

        public bool Warms(Vector3 p)
        {
            float r = WarmRadius;
            if (r <= 0f) return false;
            Vector3 d = p - transform.position;
            return d.y > -3f && d.y < 4f && d.x * d.x + d.z * d.z <= r * r;
        }

        public override InteractMotion Motion => InteractMotion.Work;
        public override Vector3 FocusPoint => transform.position + Vector3.up * 0.6f;

        public override string GetPrompt(Interactor who)
        {
            var inv = who.GetComponent<SurvivorInventory>();
            int n = inv != null ? inv.Wood : 0;
            return n > 0 ? $"모닥불에 장작 넣기 (장작 {n}개)" : $"모닥불 · {LevelNames[Level]} — 장작이 필요하다 (나무를 근접무기로 베어라)";
        }

        public override void Interact(Interactor who)
        {
            var inv = who.GetComponent<SurvivorInventory>();
            var s = who.GetComponent<Survivor>();
            if (inv == null || inv.Wood <= 0)
            {
                NetFx.ToastTo(s, "장작이 없다 — 나무를 근접무기로 베거나 통나무 더미에서 주워라", 3f);
                return;
            }
            inv.ServerTakeWood(out int dry, out int wet);
            ServerAdd(dry, wet);
            if (Sfx.Bank != null && Sfx.Bank.fireIgnite != null) NetFx.Sound(Sfx.Bank.fireIgnite, transform.position + Vector3.up * 0.5f, 0.7f);
            NetFx.ToastTo(s, $"장작 {dry + wet}개를 넣었다", 2.5f);
        }

        // ---------------- Server ----------------

        public void ServerIgnite()
        {
            if (!Auth) return;
            Write(startFuel);
        }

        public void ServerSetFuel(float fuel)
        {
            if (!Auth) return;
            Write(Mathf.Clamp(fuel, 0f, maxFuel));
        }

        public void ServerAdd(int dry, int wet)
        {
            if (!Auth) return;
            float now = Net.Now;
            for (int i = 0; i < wet; i++) _smother.Add(now + wetSeconds);
            Write(Mathf.Min(maxFuel, Fuel + dry * woodFuel));
        }

        // Holdout 이 0.5초마다: 낮밤 · 방화범 추가 감소 (바뀌었을 때만 다시 씀)
        public void ServerSetBurn(bool night, float extra)
        {
            if (!Auth) return;
            float now = Net.Now;
            int before = _smother.Count;
            _smother.RemoveAll(t => t <= now);
            if (night != _night || !Mathf.Approximately(extra, _extra) || before != _smother.Count)
            {
                _night = night;
                _extra = extra;
                Write(Fuel);
            }
        }

        float CurrentRate => (_night ? burnNight : burnDay) + _extra + _smother.Count * wetSmother;

        void Write(float fuel)
        {
            _net.Value = new FireNet { fuel = fuel, at = Net.Now, rate = fuel > 0f ? CurrentRate : 0f };
        }

        void FixedUpdate()
        {
            // 0 에 닿으면 감소를 멈춘다 (꺼진 채로)
            if (Auth && _net.Value.rate > 0f && Fuel <= 0f) _net.Value = new FireNet { fuel = 0f, at = Net.Now, rate = 0f };
        }

        // ---------------- Visual (각 피어) ----------------

        ParticleSystem _flames, _smoke;
        Light _light;
        int _loop;
        float _emit, _smokeAcc, _shown = -1f;

        void Start() => BuildVisuals();

        public override void OnDestroy()
        {
            if (_loop != 0) Sfx.Stop(_loop, 0.3f);
            base.OnDestroy();
        }

        void BuildVisuals()
        {
            GameDatabase db = GameDatabase.I;
            _flames = MakeSystem("Flames", db != null ? db.flameMaterial : null, -0.6f, true);
            _smoke = MakeSystem("Smoke", db != null ? db.particleMaterial : null, -0.1f, false);
            var lg = new GameObject("FireLight");
            lg.transform.SetParent(transform, false);
            lg.transform.localPosition = Vector3.up * 1.3f;
            _light = lg.AddComponent<Light>();
            _light.type = LightType.Point;
            _light.color = new Color(1f, 0.55f, 0.22f);
            _light.shadows = LightShadows.Soft;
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
            main.maxParticles = flame ? 400 : 200;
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
                    new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.5f, 0.2f), new GradientAlphaKey(0f, 1f) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = flame ? new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 1f, 1f, 0.35f)) : new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0f, 0.6f, 1f, 2f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            if (mat != null) r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        void Update()
        {
            if (_flames == null) return;
            float fuel = Fuel;
            int level = Level;
            // 크기 0~1 (연료에 따라 부드럽게) — 단계 경계에서 갑자기 바뀌지 않게
            float k = fuel <= 0.01f ? 0f : Mathf.Clamp01(0.25f + fuel / maxFuel * 0.75f);
            _shown = _shown < 0f ? k : Mathf.MoveTowards(_shown, k, Time.deltaTime * 0.6f);
            float s = _shown;
            if (_light != null)
            {
                float flick = 0.75f + Mathf.PerlinNoise(0.37f, Time.time * 9f) * 0.5f; // 깜빡임 (LightFlicker 는 처음 밝기를 고정해서 직접)
                _light.intensity = (1.5f + 5.5f * s) * flick;
                _light.range = 6f + 18f * s;
                _light.enabled = s > 0.01f;
            }
            float dt = Time.deltaTime;
            Vector3 c = transform.position;
            _emit += dt * 70f * s;
            while (_emit >= 1f)
            {
                _emit -= 1f;
                Vector2 o = Random.insideUnitCircle * (0.25f + 0.55f * s);
                _flames.Emit(new ParticleSystem.EmitParams
                {
                    position = c + new Vector3(o.x, 0.25f, o.y),
                    velocity = new Vector3(Random.Range(-0.15f, 0.15f), Random.Range(1.2f, 2.6f) * (0.6f + s), Random.Range(-0.15f, 0.15f)),
                    startSize = Random.Range(0.45f, 0.95f) * (0.5f + 0.9f * s),
                    startLifetime = Random.Range(0.4f, 0.8f),
                    startColor = Color.white,
                    rotation = Random.Range(0f, 360f),
                }, 1);
            }
            // 연기: 꺼진 불씨는 가늘게 계속, 타는 불은 조금
            _smokeAcc += dt * (s <= 0.01f ? 1.5f : 2.5f + 3f * s);
            while (_smokeAcc >= 1f)
            {
                _smokeAcc -= 1f;
                _smoke.Emit(new ParticleSystem.EmitParams
                {
                    position = c + Vector3.up * (0.6f + 1.2f * s),
                    velocity = new Vector3(Random.Range(-0.3f, 0.3f), Random.Range(0.9f, 1.6f), Random.Range(-0.3f, 0.3f)),
                    startSize = Random.Range(0.7f, 1.4f) * (0.6f + s),
                    startLifetime = Random.Range(2f, 3.2f),
                    startColor = new Color(0.14f, 0.13f, 0.12f, s <= 0.01f ? 0.35f : 0.6f),
                }, 1);
            }
            bool burning = level > 0;
            if (burning && _loop == 0 && Sfx.Bank != null && Sfx.Bank.fireLoop != null) _loop = Sfx.Loop(Sfx.Bank.fireLoop, transform, 1.1f);
            else if (!burning && _loop != 0)
            {
                Sfx.Stop(_loop, 1.5f);
                _loop = 0;
            }
        }
    }
}
