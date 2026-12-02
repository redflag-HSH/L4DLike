using UnityEngine;

namespace L4D
{
    // 감염자 지각 공용 (2026-12-01 좀비 개편 — 커먼·특수 감염자가 같은 규칙): 생존자마다
    //   움직임 소리 = 동작별 거리(정지·앉아 이동·걷기/달리기·스프린트) × hearScale 안이면 시야·벽과 무관하게 즉시 알아챔
    //   시야 = sightRange × 동작 배율(앉음·정지·스프린트·손전등) 안, 시야각 안, 눈 → 가슴이 벽·연막에 안 가림 → 경계도가 거리에 따라 차는 속도
    public static class InfectedSenses
    {
        public struct Params
        {
            public float sightRange, sightAngle, hearScale;
            public Vector4 hearRange;      // x 정지, y 앉아 이동, z 걷기·달리기, w 스프린트 (m)
            public Vector2 awarenessRate;  // 시야 끝 / 바로 앞 (/초)
            public float crouchScale, stillScale, sprintScale, flashlightScale;
            public float touchRange;       // 이 안이고 가리는 것이 없으면 가만히 있어도 바로 알아챔 (바로 옆)
            public bool omni;              // 시야각 무시 (교전 중 다시 찾기)
        }

        public static Params Default(float sightRange, float sightAngle, float hearScale) => new Params
        {
            sightRange = sightRange, sightAngle = sightAngle, hearScale = hearScale,
            hearRange = new Vector4(1.2f, 2.2f, 4.5f, 8f), awarenessRate = new Vector2(0.35f, 3.2f),
            crouchScale = 0.55f, stillScale = 0.75f, sprintScale = 1.3f, flashlightScale = 1.35f, touchRange = TouchRange,
        };

        public const float TouchRange = 2.5f;

        // heard = 소리로 바로 알아챈 생존자 (있으면 그것만), 아니면 seen/rate = 경계도가 가장 빨리 차는 생존자와 그 속도
        public static void Scan(Vector3 eye, Vector3 forward, in Params p, out Survivor heard, out Survivor seen, out float rate)
        {
            heard = seen = null;
            rate = 0f;
            foreach (Survivor s in Survivor.All)
            {
                if (s == null || !s.IsAlive) continue;
                Vector3 chest = s.ChestPosition;
                Vector3 to = chest - eye;
                float d = to.magnitude;
                SurvivorMotor m = s.Motor;
                float speed = m != null ? m.PlanarVelocity.magnitude : 0f;
                bool still = speed < 0.3f, crouch = m != null && (m.IsCrouching || m.IsProne), sprint = m != null && m.IsSprinting;
                float hear = (still ? p.hearRange.x : sprint ? p.hearRange.w : crouch ? p.hearRange.y : p.hearRange.z) * p.hearScale;
                if (d < hear || (d < p.touchRange && PhysicsUtil.HasLineOfSight(eye, chest)))
                {
                    heard = s;
                    return;
                }
                float range = p.sightRange * (crouch ? p.crouchScale : 1f) * (still ? p.stillScale : sprint ? p.sprintScale : 1f);
                if (s.TryGetComponent(out Flashlight light) && light.IsOn) range *= p.flashlightScale;
                if (d > range || (!p.omni && Vector3.Angle(forward, to) > p.sightAngle * 0.5f)) continue;
                if (!PhysicsUtil.CanSee(eye, chest)) continue;
                float r = Mathf.Lerp(p.awarenessRate.x, p.awarenessRate.y, 1f - d / range);
                if (r > rate)
                {
                    rate = r;
                    seen = s;
                }
            }
        }

        // 지금 이 생존자를 알아채는가 (교전 중 다시 찾기 — 시야각 무시, 경계도 없이 보이거나 들리면)
        public static bool Notices(Vector3 eye, Survivor s, in Params p)
        {
            if (s == null || !s.IsAlive) return false;
            Vector3 chest = s.ChestPosition;
            float d = Vector3.Distance(eye, chest);
            SurvivorMotor m = s.Motor;
            float speed = m != null ? m.PlanarVelocity.magnitude : 0f;
            bool still = speed < 0.3f, crouch = m != null && (m.IsCrouching || m.IsProne), sprint = m != null && m.IsSprinting;
            float hear = (still ? p.hearRange.x : sprint ? p.hearRange.w : crouch ? p.hearRange.y : p.hearRange.z) * p.hearScale;
            if (d < hear || (d < p.touchRange && PhysicsUtil.HasLineOfSight(eye, chest))) return true;
            return d <= p.sightRange * 1.6f && PhysicsUtil.CanSee(eye, chest);
        }
    }
}
