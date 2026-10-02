using UnityEngine;

namespace L4D
{
    // 어깨 → 총 손잡이로 팔 메쉬를 늘려 붙인다. 총이 드래그로 늦게 따라오면 팔/자세도 같이 끌려 보인다.
    [DefaultExecutionOrder(110)]
    public class ArmRig : MonoBehaviour
    {
        public WeaponHandler weapons;
        public Transform shoulderLeft, shoulderRight;
        public Transform armLeft, armRight; // 단위 큐브 (피벗 중앙)
        public float thickness = 0.11f;

        void LateUpdate()
        {
            if (weapons != null && weapons.Holstered)
            {
                // 아이템을 양손으로 앞에 든다
                Transform p = weapons.aimPivot;
                Vector3 hold = p.position + p.forward * 0.32f - p.up * 0.08f - p.right * 0.12f;
                Stretch(armRight, shoulderRight.position, hold + p.right * 0.05f);
                Stretch(armLeft, shoulderLeft.position, hold - p.right * 0.05f);
                return;
            }

            WeaponModel m = weapons != null ? weapons.Model : null;
            if (m == null || m.gripRight == null)
            {
                Hang(armLeft, shoulderLeft);
                Hang(armRight, shoulderRight);
                return;
            }
            Stretch(armRight, shoulderRight.position, m.gripRight.position);
            Stretch(armLeft, shoulderLeft.position, (m.gripLeft != null ? m.gripLeft : m.gripRight).position);
        }

        void Stretch(Transform arm, Vector3 from, Vector3 to)
        {
            if (arm == null) return;
            Vector3 d = to - from;
            float len = Mathf.Max(0.05f, d.magnitude);
            arm.SetPositionAndRotation(from + d * 0.5f, Quaternion.LookRotation(d / len, Vector3.up));
            arm.localScale = new Vector3(thickness, thickness, len);
        }

        void Hang(Transform arm, Transform shoulder)
        {
            if (arm == null || shoulder == null) return;
            Stretch(arm, shoulder.position, shoulder.position + Vector3.down * 0.6f + transform.forward * 0.05f);
        }
    }
}
