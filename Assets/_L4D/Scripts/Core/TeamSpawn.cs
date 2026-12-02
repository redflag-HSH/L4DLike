using UnityEngine;

namespace L4D
{
    // 생존자 스폰 구역: 생존자 4명의 시작 위치 (자식 Transform 순서 = 슬롯 0~3) + 시작 주무기. 빌더가 씬에 배치하고 GameFlow(서버)가 읽는다 —
    // 생존자는 여기서만 스폰한다(챕터 시작·재시작). 봇의 따라잡기 순간이동은 스폰이 아니라 이동이라 별개(SurvivorBot.TryTeleportNear)
    public class TeamSpawn : MonoBehaviour
    {
        [Tooltip("슬롯별 시작 주무기 (비우면 권총만 — 2026-12-01 부터 협동 씬은 모두 비움: 캠페인·오픈 미션·테스트 야드)")]
        public WeaponData[] startPrimary = new WeaponData[4];

        public Transform Point(int slot)
        {
            if (transform.childCount == 0) return transform;
            return transform.GetChild(Mathf.Clamp(slot, 0, transform.childCount - 1));
        }

        public WeaponData PrimaryFor(int slot) => startPrimary != null && slot < startPrimary.Length ? startPrimary[slot] : null;

        // 에디터 Scene 뷰: 생존자 스폰 구역(슬롯을 감싸는 하늘색 상자 + 이름) + 슬롯마다 몸 높이 원과 바라보는 방향 화살표
        void OnDrawGizmos() => Draw(false);
        void OnDrawGizmosSelected() => Draw(true);

        void Draw(bool selected)
        {
            var c = new Color(0.35f, 0.85f, 1f);
            if (transform.childCount > 0)
            {
                var b = new Bounds(transform.GetChild(0).position, Vector3.zero);
                foreach (Transform t in transform) b.Encapsulate(t.position);
                b.Expand(new Vector3(1.6f, 0f, 1.6f));
                b.center += Vector3.up * 0.9f;
                b.size = new Vector3(b.size.x, 1.8f, b.size.z);
                Gizmos.color = new Color(c.r, c.g, c.b, selected ? 0.25f : 0.08f);
                Gizmos.DrawCube(b.center, b.size);
                Gizmos.color = c;
                Gizmos.DrawWireCube(b.center, b.size);
#if UNITY_EDITOR
                var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { normal = { textColor = c } };
                UnityEditor.Handles.Label(b.center + Vector3.up * 1.3f, "생존자 시작 (TeamSpawn)", style);
#endif
            }
            int slot = 0;
            foreach (Transform t in transform)
            {
                Gizmos.color = c;
                Gizmos.DrawWireSphere(t.position + Vector3.up * 0.9f, 0.4f);
                Vector3 f = t.forward;
                Vector3 a = t.position + Vector3.up * 0.1f, e = a + f * 1.2f;
                Gizmos.DrawLine(a, e);
                Gizmos.DrawLine(e, e - f * 0.35f + t.right * 0.25f);
                Gizmos.DrawLine(e, e - f * 0.35f - t.right * 0.25f);
#if UNITY_EDITOR
                UnityEditor.Handles.Label(t.position + Vector3.up * 1.6f, slot.ToString());
#endif
                slot++;
            }
        }
    }
}
