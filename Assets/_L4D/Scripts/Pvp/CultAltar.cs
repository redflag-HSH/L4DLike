using UnityEngine;

namespace L4D
{
    // 기묘한 제단 (PVP 모닥불, 2026-12-02): 숲속 외딴 곳. 누구나 E 홀드(3초, 같은 손짓·소리)를 할 수 있지만
    //   컬티스트만 하루 한 번 젖은 장작 2개 + 미끼 투척물(담즙병·파이프 폭탄)을 받는다 (Holdout.ServerAltar) — 옆에서 보면 누가 받았는지 모른다
    public class CultAltar : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Work;
        public override Vector3 FocusPoint => transform.position + Vector3.up * 0.9f;

        void Reset()
        {
            prompt = "기묘한 제단에 손을 얹는다 (홀드)";
            holdDuration = 3f;
        }

        public override string GetPrompt(Interactor who) =>
            Holdout.LocalRole == Holdout.Role.Cultist ? "제단 — 젖은 장작과 미끼 받기 (홀드, 하루 한 번)" : "기묘한 제단에 손을 얹는다 (홀드)";

        public override void Interact(Interactor who)
        {
            Holdout h = Holdout.I;
            if (h != null) h.ServerAltar(who.GetComponent<Survivor>());
        }
    }
}
