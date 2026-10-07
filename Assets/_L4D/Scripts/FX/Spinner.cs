using UnityEngine;

namespace L4D
{
    // 일정 속도로 도는 장식 (헬기 로터, 풍차 등). 각 피어 로컬
    public class Spinner : MonoBehaviour
    {
        public Vector3 axis = Vector3.up;
        [Tooltip("도/초")]
        public float speed = 720f;

        void Update() => transform.Rotate(axis, speed * Time.deltaTime, Space.Self);
    }
}
