using UnityEngine;

namespace L4D
{
    // 소리: 반경 안의 배회 좀비를 깨운다 (총성, 폭발, 차량 경보 등)
    public static class Noise
    {
        public const float GunshotRadius = 35f;

        public static void Emit(Vector3 position, float radius, Survivor source)
        {
            float r2 = radius * radius;
            var all = CommonInfected.All;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                CommonInfected z = all[i];
                if (z.IsCalm && (z.transform.position - position).sqrMagnitude < r2)
                    z.Alert(source);
            }
        }
    }
}
