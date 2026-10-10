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

        void Awake()
        {
            if (flash != null) flash.SetActive(false);
            if (flashLight != null) flashLight.enabled = false;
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
            if (Time.time < _flashEnd) return;
            if (flash != null && flash.activeSelf) flash.SetActive(false);
            if (flashLight != null && flashLight.enabled) flashLight.enabled = false;
        }
    }
}
