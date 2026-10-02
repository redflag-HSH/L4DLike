using UnityEngine;

namespace L4D
{
    // 3인칭 리스너: 카메라(캐릭터 뒤 2~3.4m)가 아니라 캐릭터 머리 쪽에 두어 거리감/좌우가 캐릭터 기준이 되게 한다.
    // 방향은 카메라를 따른다 (화면 오른쪽 소리 = 오른쪽 스피커). 카메라(50) 다음에 갱신.
    [DefaultExecutionOrder(60)]
    [RequireComponent(typeof(AudioListener))]
    public class AudioListenerRig : MonoBehaviour
    {
        public ThirdPersonCamera cam;
        [Tooltip("카메라 → 캐릭터 머리 사이 위치 (1 = 머리)")]
        [Range(0f, 1f)] public float towardTarget = 0.75f;

        void LateUpdate()
        {
            if (cam == null) return;
            Transform c = cam.transform;
            Vector3 p = cam.target != null ? Vector3.Lerp(c.position, cam.target.position, towardTarget) : c.position;
            transform.SetPositionAndRotation(p, c.rotation);
        }
    }
}
