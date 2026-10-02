using UnityEngine;

namespace L4D
{
    // 총 모델 프리팹에 붙는 소켓 정보 + 머즐 플래시.
    public class WeaponModel : MonoBehaviour
    {
        public Transform muzzle;
        public Transform gripRight;
        public Transform gripLeft;
        public GameObject flash;
        public Light flashLight;
        public float flashDuration = 0.045f;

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
        }

        void LateUpdate()
        {
            if (Time.time < _flashEnd) return;
            if (flash != null && flash.activeSelf) flash.SetActive(false);
            if (flashLight != null && flashLight.enabled) flashLight.enabled = false;
        }
    }
}
