using UnityEngine;

namespace L4D
{
    // 소리: 반경 안의 배회 좀비를 깨운다 (총성, 폭발, 차량 경보 등)
    public static class Noise
    {
        public const float GunshotRadius = 35f;

        public static void Emit(Vector3 position, float radius, Survivor source) => Emit(position, radius, source, null);

        // human = 소리를 낸 인간형 적 (좀비가 그쪽으로 몰려간다). 인간형 적도 소리를 듣고 그쪽을 경계한다
        public static void Emit(Vector3 position, float radius, Survivor source, HumanNPC human)
        {
            float r2 = radius * radius;
            var all = CommonInfected.All;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                CommonInfected z = all[i];
                if (!z.IsCalm || (z.transform.position - position).sqrMagnitude >= r2) continue;
                if (human != null) z.AlertTo(human);
                else z.Alert(source);
            }
            float h2 = r2 * 0.64f;
            foreach (HumanNPC h in HumanNPC.All)
                if (h != human && (h.transform.position - position).sqrMagnitude < h2) h.Hear(position);
        }
    }
}
