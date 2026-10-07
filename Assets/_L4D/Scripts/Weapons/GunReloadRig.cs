using UnityEngine;

namespace L4D
{
    // 총 자체의 재장전 부품 (각 피어 로컬): 장전 손잡이를 꺾고(foldAngle) → 커버·볼트를 뒤로 당겼다가(pullLocal) → 놓으면 튀어 돌아오고 손잡이를 접는다.
    // 재장전 진행도와 무기 팔 자세의 시점(WeaponArmPose.charge)으로 매 프레임 자세를 정한다 → 왼손 팔 클립(손잡이를 잡고 당김)과 같은 시점.
    // ReloadPropDriver 가 손 IK 뒤에 부른다 (총 Animator 뒤라 덮어씀). 이 부품이 있는 총은 총 애니메이터의 재장전 트리거(탄창 빼기/끼우기/손잡이 툭)를
    // 쓰지 않는다(WeaponModel.Reload*) — 탄창은 손이 들고 나가고(장전 소품), 손잡이는 여기서 움직인다
    public class GunReloadRig : MonoBehaviour
    {
        [Tooltip("꺾이는 장전 손잡이 (로컬 y 축으로 foldAngle)")]
        public Transform handle;
        [Tooltip("원본의 다른 손잡이 변형 (있으면 altFoldAngle)")]
        public Transform handleAlt;
        public float foldAngle = -90f;
        public float altFoldAngle = 75f;
        [Tooltip("손잡이와 같이 뒤로 밀리는 부품 (커버·볼트)")]
        public Transform[] slides = new Transform[0];
        [Tooltip("당겼을 때 slides 의 로컬 위치 변화 (부모 로컬, m)")]
        public Vector3 pullLocal = new Vector3(0f, -0.0874f, 0f);

        Quaternion _handleRest, _altRest;
        Vector3[] _slideRest;
        bool _init, _posed;

        public float Fold { get; private set; }
        public float Pull { get; private set; }

        void Init()
        {
            if (_init) return;
            _init = true;
            if (handle != null) _handleRest = handle.localRotation;
            if (handleAlt != null) _altRest = handleAlt.localRotation;
            _slideRest = new Vector3[slides.Length];
            for (int i = 0; i < slides.Length; i++) if (slides[i] != null) _slideRest[i] = slides[i].localPosition;
        }

        void Awake() => Init();

        // progress < 0 = 재장전 아님 (쉬는 자세로 한 번 되돌린 뒤엔 건드리지 않음 — 총 Animator 의 사격 볼트 등이 그대로)
        public void Apply(Vector4 charge, float progress)
        {
            Init();
            float fold = 0f, pull = 0f;
            if (progress >= 0f && charge.x >= 0f)
            {
                float foldOut = Smooth(Mathf.InverseLerp(charge.x, charge.y, progress));
                float foldIn = Smooth(Mathf.InverseLerp(Mathf.Lerp(charge.z, charge.w, 0.35f), charge.w, progress));
                fold = foldOut * (1f - foldIn);
                float pullOut = Smooth(Mathf.InverseLerp(charge.y, charge.z, progress));
                // 놓으면 스프링으로 빠르게 돌아간다 (z → z 와 w 사이 30%)
                float back = Mathf.InverseLerp(charge.z, Mathf.Lerp(charge.z, charge.w, 0.3f), progress);
                pull = pullOut * (1f - back * back);
            }
            Fold = fold;
            Pull = pull;
            bool posed = fold > 0f || pull > 0f;
            if (!posed && !_posed) return;
            _posed = posed;
            if (handle != null) handle.localRotation = _handleRest * Quaternion.Euler(0f, foldAngle * fold, 0f);
            if (handleAlt != null) handleAlt.localRotation = _altRest * Quaternion.Euler(0f, altFoldAngle * fold, 0f);
            for (int i = 0; i < slides.Length; i++)
                if (slides[i] != null) slides[i].localPosition = _slideRest[i] + pullLocal * pull;
        }

        static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}
