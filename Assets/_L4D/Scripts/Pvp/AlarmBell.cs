using UnityEngine;

namespace L4D
{
    // 기지의 종 (PVP 모닥불, 2026-12-02): E = 모두에게 울림 + 화면 마커 12초 (Holdout.ServerRingBell, 12초에 한 번). 소리가 멀리 퍼져 좀비도 듣는다
    public class AlarmBell : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Press;
        public override Vector3 FocusPoint => transform.position + Vector3.up * 1.6f;

        void Reset() => prompt = "종을 울린다 (모두를 부른다)";

        public override string GetPrompt(Interactor who)
        {
            Holdout h = Holdout.I;
            return h != null && h.BellAge < 12f ? "종 (방금 울렸다)" : prompt;
        }

        public override void Interact(Interactor who)
        {
            Holdout h = Holdout.I;
            if (h != null) h.ServerRingBell(who.GetComponent<Survivor>());
        }
    }
}
