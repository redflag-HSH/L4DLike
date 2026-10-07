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

    // 장전 소품: 재장전 애니메이션 동안 손에 드는 물건 (탄창·산탄 등). 위치는 손바닥 기준 좌표 — 손바닥 중심에서
    // x = 손바닥 가로(손가락×법선), y = 손바닥 바깥(물체 쪽), z = 손가락 방향. 모델(리그)이 달라도 같은 자리에 쥔다
    [Serializable]
    public class ReloadProp
    {
        [Tooltip("손에 들 오브젝트/프리팹 (콜라이더·리지드바디는 떼고 붙인다)")]
        public GameObject prefab;
        [Tooltip("0 = 왼손, 1 = 오른손")]
        [Range(0, 1)] public int hand;
        [Tooltip("재장전 진행도(0~1) 구간들 — 이 사이에 손에 든다 (샷건은 한 발 주기)")]
        public Vector2[] windows = { new Vector2(0.5f, 0.66f) };
        [Tooltip("손바닥 기준 위치 (x 가로, y 손바닥 바깥, z 손가락 방향, m)")]
        public Vector3 position = new Vector3(0f, 0.05f, 0f);
        [Tooltip("손바닥 기준 회전 (도). 프리팹 Y = 긴 축, Z = 앞")]
        public Vector3 rotation;
        [Tooltip("이 번호의 구간이 끝날 때 손에서 놓아 떨어뜨린다 (-1 = 없음, 빈 탄창 버리기)")]
        public int dropWindow = -1;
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
        [Tooltip("재장전 중 손에 드는 소품들 (비어 있으면 빌드 때 기본값)")]
        public ReloadProp[] reloadProps = new ReloadProp[0];
        [Tooltip("재장전 진행도 이 구간 동안 총 모델의 탄창(WeaponModel.magazine)을 숨긴다 (x < 0 = 안 숨김)")]
        public Vector2 hideMagazine = new Vector2(-1f, -1f);
        [Tooltip("장전 손잡이 당김 시점 (총에 GunReloadRig 가 있을 때, 재장전 진행도): x = 손잡이를 잡고 꺾기 시작, y = 다 꺾음·당기기 시작, " +
                 "z = 다 당김(놓음 — 커버가 튀어 돌아감, 장전 끝 소리), w = 손잡이 접힘. x < 0 = 없음. 왼손 팔 클립의 손잡이 키와 맞춘다")]
        public Vector4 charge = new Vector4(-1f, 0f, 0f, 0f);

        public bool HasHold => baked && hold != null;
        public bool HasCharge => charge.x >= 0f;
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
