using UnityEngine;

namespace L4D
{
    // 휴머노이드 팔다리용 월드 공간 IK (SurvivorModel 런타임과 SurvivorAnimationBuilder 의 무기 팔 클립 생성이 같은 계산을 쓴다).
    // 리그마다 다른 본 축과 무관하게 "손가락 방향 / 손바닥 법선" 같은 월드 벡터로 손을 맞춘다.
    public static class HumanoidIK
    {
        // 월드 공간 2본 IK: a(어깨/엉덩이) → b(팔꿈치/무릎) → c(손목/발목). pole 쪽으로 관절이 굽는다
        public static void SolveTwoBone(Transform a, Transform b, Transform c, Vector3 target, Vector3 pole)
        {
            Vector3 A = a.position, Bp = b.position, C = c.position;
            float la = (Bp - A).magnitude, lb = (C - Bp).magnitude;
            if (la < 1e-4f || lb < 1e-4f) return;
            Vector3 toT = target - A;
            float d = Mathf.Clamp(toT.magnitude, Mathf.Abs(la - lb) + 1e-3f, la + lb - 1e-3f);
            Vector3 dir = toT.sqrMagnitude > 1e-8f ? toT.normalized : (C - A).normalized;
            float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
            float sinA = Mathf.Sqrt(1f - cosA * cosA);
            Vector3 poleDir = Vector3.ProjectOnPlane(pole - A, dir);
            if (poleDir.sqrMagnitude < 1e-8f) poleDir = Vector3.ProjectOnPlane(Bp - A, dir);
            poleDir.Normalize();
            Vector3 elbow = A + dir * (la * cosA) + poleDir * (la * sinA);
            a.rotation = Quaternion.FromToRotation(Bp - A, elbow - A) * a.rotation;
            Bp = b.position;
            C = c.position;
            b.rotation = Quaternion.FromToRotation(C - Bp, A + dir * d - Bp) * b.rotation;
        }

        // 손가락 방향 (손목 → 가운뎃손가락 첫마디)
        public static Vector3 FingerDir(Transform hand, Transform middle) => (middle.position - hand.position).normalized;

        // 손바닥 법선 (손바닥이 향하는 쪽). left = 왼손
        public static Vector3 PalmNormal(bool left, Transform hand, Transform middle, Transform index, Transform little)
        {
            Vector3 f = FingerDir(hand, middle);
            Vector3 across = index != null && little != null ? index.position - little.position : Vector3.Cross(Vector3.up, f);
            return (left ? Vector3.Cross(across, f) : Vector3.Cross(f, across)).normalized;
        }

        // 손을 돌려 손가락이 fingers, 손바닥이 palm 을 향하게
        public static void OrientHand(bool left, Transform hand, Transform middle, Transform index, Transform little, Vector3 fingers, Vector3 palm)
        {
            if (middle == null) return;
            Vector3 f = FingerDir(hand, middle);
            Vector3 n = PalmNormal(left, hand, middle, index, little);
            Quaternion q1 = Quaternion.FromToRotation(f, fingers);
            Vector3 nNow = Vector3.ProjectOnPlane(q1 * n, fingers);
            Vector3 nWant = Vector3.ProjectOnPlane(palm, fingers);
            Quaternion q2 = nNow.sqrMagnitude > 1e-6f && nWant.sqrMagnitude > 1e-6f ? Quaternion.FromToRotation(nNow, nWant) : Quaternion.identity;
            hand.rotation = q2 * q1 * hand.rotation;
        }

        // 손바닥 중심 (손목에서 손가락 방향으로 palmLength, 손바닥 쪽으로 2.5cm) — 무기 손잡이에 닿는 점
        public static Vector3 PalmCenter(Transform hand, Vector3 fingers, Vector3 palm, float palmLength) =>
            hand.position + fingers * palmLength + palm * 0.025f;

        // 손바닥 중심이 grip 에 오도록 하는 손목 위치
        public static Vector3 WristFor(Vector3 grip, Vector3 fingers, Vector3 palm, float palmLength) =>
            grip - fingers * palmLength - palm * 0.025f;
    }
}
