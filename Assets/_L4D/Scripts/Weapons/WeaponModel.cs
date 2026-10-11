using UnityEngine;

namespace L4D
{
    // 총 모델 프리팹에 붙는 소켓 정보 + 머즐 플래시 (+ 있으면 총 자체 애니메이션).
    public class WeaponModel : MonoBehaviour
    {
        public Transform muzzle;
        public Transform gripRight;
        public Transform gripLeft;
        public GameObject flash;
        public Light flashLight;
        public float flashDuration = 0.045f;
        public GunAnimator gunAnimator;
        [Tooltip("총의 탄창 부품 — 재장전 중 손에 든 탄창과 겹치지 않게 숨긴다 (WeaponArmPose.hideMagazine). 총 자체 애니메이션이 탄창을 숨기는 총(GSR)은 비운다")]
        public GameObject magazine;
        [Tooltip("장전 손잡이·커버를 재장전 진행도로 움직이는 부품 (있으면 총 애니메이터의 재장전 트리거를 쓰지 않는다)")]
        public GunReloadRig reloadRig;
        [Tooltip("끼운 탄창 안의 탄 표시 (블렌드 셰이프)")]
        public MagazineRounds rounds;

        // 재장전 3단계 (WeaponHandler 가 재장전 소리와 같은 시점에 부른다). GunReloadRig 가 있으면 손이 탄창·손잡이를 직접 다룬다
        public void ReloadStart() { if (gunAnimator != null && reloadRig == null) gunAnimator.ReloadStart(); }
        public void ReloadMid() { if (gunAnimator != null && reloadRig == null) gunAnimator.ReloadMid(); }
        public void ReloadEnd() { if (gunAnimator != null && reloadRig == null) gunAnimator.ReloadEnd(); }

        float _flashEnd;
        Vector3 _lastPos, _velocity;
        bool _hasLast;

        // 총 모델의 월드 속도 (탄피가 들고 있는 사람의 움직임을 이어받게 — 프레임 위치 차이, 평활)
        public Vector3 Velocity => _velocity;

        void Awake()
        {
            if (flash != null) flash.SetActive(false);
            if (flashLight != null) flashLight.enabled = false;
        }

        void OnEnable() => _hasLast = false;

        // 탄피 배출 (사격 연출과 같은 경로 — 소유자·원격·인간형 적). cycled = 다음 탄을 장전함 (펌프 액션은 이때만)
        public void Eject(WeaponData d, bool cycled = true)
        {
            if (d == null || d.casing == CasingType.None || (d.ejectOnCycle && !cycled)) return;
            Casings.Eject(d.casing, transform, d.ejectPos, Quaternion.Euler(d.ejectEuler), _velocity, d.ejectDelay, d.casingScale > 0f ? d.casingScale : 1f);
        }

        public void PlayFlash()
        {
            _flashEnd = Time.time + flashDuration;
            if (flash != null)
            {
                flash.SetActive(true);
                flash.transform.localRotation = Quaternion.Euler(0f, 0f, Random.Range(0f, 360f));
                flash.transform.localScale = Vector3.one * Random.Range(0.8f, 1.2f) * 0.18f;
            }
            if (flashLight != null) flashLight.enabled = true;
            if (gunAnimator != null) gunAnimator.Shot();
            if (reloadRig != null) reloadRig.Shot();
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            Vector3 pos = transform.position;
            if (_hasLast && dt > 0.0001f) _velocity = Vector3.Lerp(_velocity, (pos - _lastPos) / dt, 0.5f);
            _lastPos = pos;
            _hasLast = true;
            if (Time.time < _flashEnd) return;
            if (flash != null && flash.activeSelf) flash.SetActive(false);
            if (flashLight != null && flashLight.enabled) flashLight.enabled = false;
        }
    }
}
