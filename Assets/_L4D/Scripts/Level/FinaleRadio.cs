namespace L4D
{
    // 피날레 시작 무전기 (한 번만). 피날레 단계는 FinaleController 가 복제하므로 모든 피어에서 프롬프트가 맞게 사라진다.
    // 오픈 미션에서는 목표를 모두 끝내야 쓸 수 있다 (탈출 신호탄)
    public class FinaleRadio : Interactable
    {
        public override UnityEngine.Vector3 GesturePoint => TriggerCenter(); // 손은 장치 가운데로
        public FinaleController finale;

        void Reset() => prompt = "무전기로 구조 요청";

        public override bool CanInteract(Interactor who) =>
            base.CanInteract(who) && finale != null && finale.CurrentPhase == FinaleController.Phase.Waiting &&
            (OpenMission.I == null || OpenMission.I.AllObjectivesDone);

        public override void Interact(Interactor who)
        {
            if (!CanInteract(who)) return;
            NetFx.Sound(Sfx.Bank.panicButton, transform.position);
            finale.Begin();
        }
    }
}
