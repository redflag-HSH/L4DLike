using UnityEngine;

namespace L4D
{
    // 총 자체의 재장전 부품 (각 피어 로컬): 장전 손잡이를 꺾고(foldAngle) → 커버·볼트를 뒤로 당겼다가(pullLocal) → 놓으면 튀어 돌아오고 손잡이를 접는다.
    // 재장전 진행도와 무기 팔 자세의 시점(WeaponArmPose.charge)으로 매 프레임 자세를 정한다 → 왼손 팔 클립(손잡이를 잡고 당김)과 같은 시점.
    // ReloadPropDriver 가 손 IK 뒤에 부른다 (총 Animator 뒤라 덮어씀). 이 부품이 있는 총은 총 애니메이터의 재장전 트리거(탄창 빼기/끼우기/손잡이 툭)를
    // 쓰지 않는다(WeaponModel.Reload*) — 탄창은 손이 들고 나가고(장전 소품), 손잡이는 여기서 움직인다
    // 권총(GRAVE)은 슬라이드가 블렌드 셰이프(SLIDE)라 당김을 셰이프 무게로: 재장전 때 왼손이 잡아 당기고, 사격할 때마다 한 번 뒤로 갔다 온다(cycleOnFire) + 방아쇠 셰이프
    // TKB-19 는 꺾이지 않는 앞쪽 손잡이(handle 뼈 = 슬라이드 0번)와 안쪽 볼트가 부품마다 다른 거리로 밀린다(slidePulls/slideTurns), 사격할 때마다 왕복
    public class GunReloadRig : MonoBehaviour
    {
        [Tooltip("꺾이는 장전 손잡이 (로컬 y 축으로 foldAngle, 없으면 꺾지 않음)")]
        public Transform handle;
        [Tooltip("원본의 다른 손잡이 변형 (있으면 altFoldAngle)")]
        public Transform handleAlt;
        public float foldAngle = -90f;
        public float altFoldAngle = 75f;
        [Tooltip("손이 잡는 자리 (팔 클립 생성용, 없으면 handle → slides[0])")]
        public Transform grab;
        [Tooltip("손잡이와 같이 뒤로 밀리는 부품 (커버·볼트)")]
        public Transform[] slides = new Transform[0];
        [Tooltip("당겼을 때 slides 의 로컬 위치 변화 (부모 로컬, m) — slidePulls 가 slides 와 길이가 같으면 그쪽")]
        public Vector3 pullLocal = new Vector3(0f, -0.0874f, 0f);
        [Tooltip("부품별 당겼을 때 로컬 위치 변화 (비우면 모두 pullLocal)")]
        public Vector3[] slidePulls = new Vector3[0];
        [Tooltip("부품별 당겼을 때 로컬 회전 변화 (오일러, 비우면 회전 없음)")]
        public Vector3[] slideTurns = new Vector3[0];
        [Tooltip("당김·방아쇠를 블렌드 셰이프로 움직이는 렌더러 (권총 슬라이드)")]
        public SkinnedMeshRenderer blendTarget;
        [Tooltip("당김 블렌드 셰이프 번호 (무게 100 = 다 당김, -1 = 없음)")]
        public int pullShape = -1;
        [Tooltip("방아쇠 블렌드 셰이프 번호 (사격할 때 당김, -1 = 없음)")]
        public int triggerShape = -1;
        [Tooltip("다 당겼을 때 당김 부품이 뒤로 가는 거리 (총 로컬 m, 팔 클립의 손 키와 맞춘다)")]
        public float travel;
        [Tooltip("사격할 때마다 당김 부품이 뒤로 갔다 온다 (권총 슬라이드 블로백)")]
        public bool cycleOnFire;
        [Tooltip("사격 한 번의 슬라이드 왕복 시간 (초)")]
        public float cycleTime = 0.09f;

        Quaternion _handleRest, _altRest;
        Vector3[] _slideRest;
        Quaternion[] _slideRestRot;
        bool _init, _posed;
        float _shotAt = -9f;

        public float Fold { get; private set; }
        public float Pull { get; private set; }

        // 부품 i 를 다 당겼을 때의 로컬 위치·회전 변화
        public Vector3 SlidePull(int i) => slidePulls != null && slidePulls.Length == slides.Length ? slidePulls[i] : pullLocal;
        Vector3 SlideTurn(int i) => slideTurns != null && slideTurns.Length == slides.Length ? slideTurns[i] : Vector3.zero;

        // 손이 잡는 부품 (팔 클립 생성: 이 점을 잡고 슬라이드 0번이 움직이는 만큼 당긴다)
        public Transform GrabPoint => grab != null ? grab : handle != null ? handle : slides != null && slides.Length > 0 ? slides[0] : null;

        void Init()
        {
            if (_init) return;
            _init = true;
            if (handle != null) _handleRest = handle.localRotation;
            if (handleAlt != null) _altRest = handleAlt.localRotation;
            _slideRest = new Vector3[slides.Length];
            _slideRestRot = new Quaternion[slides.Length];
            for (int i = 0; i < slides.Length; i++)
                if (slides[i] != null)
                {
                    _slideRest[i] = slides[i].localPosition;
                    _slideRestRot[i] = slides[i].localRotation;
                }
        }

        void Awake() => Init();

        // 사격 (WeaponModel.PlayFlash — 원격 피어도 총성과 같은 시점)
        public void Shot() => _shotAt = Time.time;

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
            // 사격: 슬라이드가 빠르게 뒤로(30%) → 스프링으로 돌아옴, 방아쇠는 그동안 당김
            float shot = Time.time - _shotAt;
            if (cycleOnFire && shot < cycleTime)
            {
                float u = shot / cycleTime;
                pull = Mathf.Max(pull, u < 0.3f ? Smooth(u / 0.3f) : 1f - Smooth((u - 0.3f) / 0.7f));
            }
            float trigger = triggerShape >= 0 && shot < cycleTime ? 1f : 0f;
            Fold = fold;
            Pull = pull;
            bool posed = fold > 0f || pull > 0f || trigger > 0f;
            if (!posed && !_posed) return;
            _posed = posed;
            if (handle != null) handle.localRotation = _handleRest * Quaternion.Euler(0f, foldAngle * fold, 0f);
            if (handleAlt != null) handleAlt.localRotation = _altRest * Quaternion.Euler(0f, altFoldAngle * fold, 0f);
            for (int i = 0; i < slides.Length; i++)
            {
                if (slides[i] == null) continue;
                slides[i].localPosition = _slideRest[i] + SlidePull(i) * pull;
                Vector3 turn = SlideTurn(i);
                if (turn != Vector3.zero) slides[i].localRotation = _slideRestRot[i] * Quaternion.Euler(turn * pull);
            }
            if (blendTarget != null)
            {
                if (pullShape >= 0) blendTarget.SetBlendShapeWeight(pullShape, pull * 100f);
                if (triggerShape >= 0) blendTarget.SetBlendShapeWeight(triggerShape, trigger * 100f);
            }
        }

        static float Smooth(float t) => t * t * (3f - 2f * t);
    }
}
