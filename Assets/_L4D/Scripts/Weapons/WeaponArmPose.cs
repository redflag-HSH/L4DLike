using System;
using UnityEngine;

namespace L4D
{
    // 무기별 팔·손 자세. 원본은 휴머노이드 클립(Animations/Weapons/Arms_<무기>_Hold/_Reload.anim, Animation 창에서 편집 가능)이고,
    // SurvivorAnimationBuilder 가 기준 모델(하진)에서 클립을 샘플링해 손 위치/방향/팔꿈치를 "총 기준"과 "몸(가슴) 기준" 두 좌표로 구워 둔다.
    // 런타임(SurvivorModel): 손가락은 클립 그대로(팔 레이어), 손은 구운 값으로 IK — 총은 조준 관성으로 몸과 따로 움직이므로 총 기준 손은 총을 따라간다.
    // gunWeight 1 = 손이 총에 붙음(손잡이·총열 덮개·탄창 삽입구), 0 = 몸 기준(탄창 주머니, 한 손 근접무기의 빈손).
    [Serializable]
    public struct HandSample
    {
        public Vector3 gunPos, gunFingers, gunPalm, gunElbow;     // 총 모델 로컬
        public Vector3 bodyPos, bodyFingers, bodyPalm, bodyElbow; // 가슴 위치 + 몸 방향 기준
        public float gunWeight;

        public static HandSample Lerp(HandSample a, HandSample b, float t) => new HandSample
        {
            gunPos = Vector3.Lerp(a.gunPos, b.gunPos, t),
            gunFingers = Vector3.Slerp(a.gunFingers, b.gunFingers, t),
            gunPalm = Vector3.Slerp(a.gunPalm, b.gunPalm, t),
            gunElbow = Vector3.Lerp(a.gunElbow, b.gunElbow, t),
            bodyPos = Vector3.Lerp(a.bodyPos, b.bodyPos, t),
            bodyFingers = Vector3.Slerp(a.bodyFingers, b.bodyFingers, t),
            bodyPalm = Vector3.Slerp(a.bodyPalm, b.bodyPalm, t),
            bodyElbow = Vector3.Lerp(a.bodyElbow, b.bodyElbow, t),
            gunWeight = Mathf.Lerp(a.gunWeight, b.gunWeight, t),
        };
    }

    [Serializable]
    public struct ArmSample
    {
        public HandSample left, right;

        public static ArmSample Lerp(ArmSample a, ArmSample b, float t) =>
            new ArmSample { left = HandSample.Lerp(a.left, b.left, t), right = HandSample.Lerp(a.right, b.right, t) };
    }

    [Serializable]
    public class WeaponArmPose
    {
        [Tooltip("평소 자세 (팔·손·손가락 휴머노이드 클립)")]
        public AnimationClip hold;
        [Tooltip("재장전 (0~1 = 재장전 진행도. 샷건은 한 발 넣는 주기)")]
        public AnimationClip reload;
        [Tooltip("빌더가 hold 클립에서 구운 손 자세")]
        public ArmSample holdSample;
        [Tooltip("빌더가 reload 클립에서 균등 간격으로 구운 손 자세")]
        public ArmSample[] reloadSamples = new ArmSample[0];
        public bool baked;

        public bool HasHold => baked && hold != null;
        public bool HasReload => baked && reload != null && reloadSamples != null && reloadSamples.Length >= 2;

        public ArmSample SampleReload(float t)
        {
            if (!HasReload) return holdSample;
            float x = Mathf.Clamp01(t) * (reloadSamples.Length - 1);
            int i = Mathf.Min((int)x, reloadSamples.Length - 2);
            return ArmSample.Lerp(reloadSamples[i], reloadSamples[i + 1], x - i);
        }
    }
}
