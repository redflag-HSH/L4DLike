using UnityEngine;

namespace L4D
{
    // 차량 경보: 생존자가 쏘면 경광등이 깜빡이고 큰 소음 + 패닉 이벤트.
    public class CarAlarm : MonoBehaviour, IDamageable
    {
        public static readonly System.Collections.Generic.List<CarAlarm> All = new System.Collections.Generic.List<CarAlarm>();

        public Renderer[] lights;
        public Light flashLight;
        public float alarmDuration = 20f;
        public float blinkInterval = 0.35f;
        public float noiseRadius = 60f;

        public bool Triggered { get; private set; }
        public bool IsAlive => true;
        public Team Team => Team.Neutral;

        float _until;
        MaterialPropertyBlock _mpb;
        int _siren;

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            SetLights(false);
        }

        public void TakeDamage(in DamageInfo info)
        {
            if (Triggered || info.attackerTeam != Team.Survivor) return;
            Triggered = true;
            _until = Time.time + alarmDuration;
            _siren = Sfx.Loop(Sfx.Bank.carAlarm, transform, 1f, false, false);
            Survivor by = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            Noise.Emit(transform.position, noiseRadius, by);
            if (AIDirector.I != null) AIDirector.I.TriggerPanic("차량 경보! 호드가 몰려옵니다!");
        }

        void Update()
        {
            if (!Triggered) return;
            bool active = Time.time < _until;
            SetLights(active && Mathf.FloorToInt(Time.time / blinkInterval) % 2 == 0);
            if (!active)
            {
                Sfx.Stop(_siren, 0.4f);
                enabled = false;
            }
        }

        void SetLights(bool on)
        {
            Color c = on ? new Color(1f, 0.75f, 0.2f) * 4f : Color.black;
            foreach (Renderer r in lights)
            {
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor("_EmissionColor", c);
                r.SetPropertyBlock(_mpb);
            }
            if (flashLight != null) flashLight.enabled = on;
        }
    }
}
