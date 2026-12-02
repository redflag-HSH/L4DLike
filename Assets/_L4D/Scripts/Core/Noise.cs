using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 소리: 반경 안의 배회 좀비·평온한 특수 감염자를 깨운다 (총성, 폭발, 차량 경보 등)
    // 2026-12-01: 벽 너머(소리 → 귀 사이가 막힘)는 반경 ×BlockedScale, 잠든 좀비는 ×sleepNoiseScale.
    //   같은 생존자의 연사는 0.25초에 한 번만 계산 (반경이 같거나 작고 3m 안이면 건너뜀 — 레이캐스트 비용)
    public static class Noise
    {
        public const float GunshotRadius = 35f;
        public const float BlockedScale = 0.45f;
        public const float SleepDeafRadius = 8f;   // 이하 (근접·병 깨짐) = 잠든 좀비는 못 듣는다
        public const float SleepWakeRadius = 25f;  // 이상 (총성·폭발·경보) = 바로 깬다, 그 사이 (소음기 총 등) = 경고 인식
        const float ThrottleTime = 0.25f;

        struct Last
        {
            public float time, radius;
            public Vector3 position;
        }

        static readonly Dictionary<Survivor, Last> _last = new Dictionary<Survivor, Last>();
        static readonly Vector3 Ear = new Vector3(0f, 1.5f, 0f), Mouth = new Vector3(0f, 1.2f, 0f);
        public static int Emitted, Throttled; // 진단

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _last.Clear();
            Emitted = Throttled = 0;
        }

        // 그 자리에서 소리가 들리는가: 반경 안이고, 벽에 막히면 반경 ×BlockedScale 안
        public static bool Hears(Vector3 noise, Vector3 listener, float radius)
        {
            float d2 = (listener - noise).sqrMagnitude;
            if (d2 >= radius * radius) return false;
            float open = radius * BlockedScale;
            if (d2 < open * open) return true;
            return PhysicsUtil.HasLineOfSight(noise + Mouth, listener + Ear);
        }

        public static void Emit(Vector3 position, float radius, Survivor source) => Emit(position, radius, source, null);

        // human = 소리를 낸 인간형 적 (좀비가 그쪽으로 몰려간다). 인간형 적도 소리를 듣고 그쪽을 경계한다
        public static void Emit(Vector3 position, float radius, Survivor source, HumanNPC human)
        {
            float now = Time.time;
            if (source != null)
            {
                if (_last.TryGetValue(source, out Last l) && now - l.time < ThrottleTime && radius <= l.radius &&
                    (l.position - position).sqrMagnitude < 9f)
                {
                    Throttled++;
                    return;
                }
                _last[source] = new Last { time = now, radius = radius, position = position };
            }
            Emitted++;
            float r2 = radius * radius;
            var all = CommonInfected.All;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                CommonInfected z = all[i];
                if (!z.IsCalm || (z.transform.position - position).sqrMagnitude >= r2) continue;
                if (z.IsSleeping)
                {
                    // 잠든 좀비: 작은 소리는 못 듣고(은신 처치), 반경 ×sleepNoiseScale 안에서 큰 소리는 깨고 중간 소리는 경고 인식
                    if (radius <= SleepDeafRadius || !Hears(position, z.transform.position, radius * z.sleepNoiseScale)) continue;
                    if (human != null) z.AlertTo(human);
                    else if (radius >= SleepWakeRadius) z.Alert(source);
                    else z.Disturb(source);
                    continue;
                }
                if (!Hears(position, z.transform.position, radius)) continue;
                if (human != null) z.AlertTo(human);
                else z.Alert(source);
            }
            if (human == null)
                foreach (SpecialInfected sp in SpecialInfected.All)
                    if (sp != null && sp.Calm && Hears(position, sp.transform.position, radius)) sp.HearNoise(position, source);
            float h2 = r2 * 0.64f;
            foreach (HumanNPC h in HumanNPC.All)
                if (h != human && (h.transform.position - position).sqrMagnitude < h2) h.Hear(position);
        }
    }
}
