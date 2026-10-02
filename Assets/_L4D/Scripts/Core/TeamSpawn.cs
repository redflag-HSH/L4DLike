using UnityEngine;

namespace L4D
{
    // 생존자 4명의 시작 위치 (자식 Transform 순서 = 슬롯 0~3) + 시작 주무기. 빌더가 씬에 배치하고 GameFlow(서버)가 읽는다.
    public class TeamSpawn : MonoBehaviour
    {
        [Tooltip("슬롯별 시작 주무기 (비우면 권총만, 캠페인 규칙)")]
        public WeaponData[] startPrimary = new WeaponData[4];

        public Transform Point(int slot)
        {
            if (transform.childCount == 0) return transform;
            return transform.GetChild(Mathf.Clamp(slot, 0, transform.childCount - 1));
        }

        public WeaponData PrimaryFor(int slot) => startPrimary != null && slot < startPrimary.Length ? startPrimary[slot] : null;

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.3f, 1f, 0.4f, 0.8f);
            foreach (Transform t in transform) Gizmos.DrawWireSphere(t.position + Vector3.up * 0.9f, 0.4f);
        }
    }
}
