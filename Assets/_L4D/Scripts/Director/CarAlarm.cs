using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 차량 경보: 생존자가 쏘면 경광등이 깜빡이고 큰 소음 + 패닉 이벤트.
    // 네트워크: 작동 시각만 복제(서버 권한). 경광등/사이렌은 각 피어가 그 시각으로 재생하고, 소음·패닉은 서버에서.
    public class CarAlarm : NetBehaviour, IDamageable
    {
        public static readonly System.Collections.Generic.List<CarAlarm> All = new System.Collections.Generic.List<CarAlarm>();

        public Renderer[] lights;
        public Light flashLight;
        public float alarmDuration = 20f;
        public float blinkInterval = 0.35f;
        public float noiseRadius = 60f;

        // 작동한 서버 시각 (-1 = 대기)
        readonly NetworkVariable<float> _triggeredAt = new NetworkVariable<float>(-1f, Everyone, ServerWrite);

        public bool Triggered => _triggeredAt.Value >= 0f;
        public bool IsAlive => true;
        public Team Team => Team.Neutral;

        MaterialPropertyBlock _mpb;
        int _siren;
        bool _sirenDone;

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        void Awake()
        {
            _mpb = new MaterialPropertyBlock();
            SetLights(false);
        }

        // 서버 (사격자의 보고로 호출)
        public void TakeDamage(in DamageInfo info)
        {
            if (!Auth || Triggered || info.attackerTeam != Team.Survivor) return;
            _triggeredAt.Value = Net.Now;
            Survivor by = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            Noise.Emit(transform.position, noiseRadius, by);
            if (AIDirector.I != null) AIDirector.I.TriggerPanic("차량 경보! 호드가 몰려옵니다!");
        }

        void Update()
        {
            if (!Triggered || _sirenDone) return;
            float t = Net.Now - _triggeredAt.Value;
            bool active = t < alarmDuration;
            if (active && _siren == 0) _siren = Sfx.Loop(Sfx.Bank.carAlarm, transform, 1f, false, false);
            SetLights(active && Mathf.FloorToInt(t / blinkInterval) % 2 == 0);
            if (active) return;
            Sfx.Stop(_siren, 0.4f);
            _siren = 0;
            _sirenDone = true;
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

        public override void OnDestroy()
        {
            Sfx.Stop(_siren, 0f);
            base.OnDestroy();
        }
    }
}
