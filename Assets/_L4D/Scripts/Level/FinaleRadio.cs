namespace L4D
{
    // 피날레 시작 무전기 (한 번만). 피날레 단계는 FinaleController 가 복제하므로 모든 피어에서 프롬프트가 맞게 사라진다
    public class FinaleRadio : Interactable
    {
        public FinaleController finale;

        void Reset() => prompt = "무전기로 구조 요청";

        public override bool CanInteract(Interactor who) =>
            base.CanInteract(who) && finale != null && finale.CurrentPhase == FinaleController.Phase.Waiting;

        public override void Interact(Interactor who)
        {
            if (!CanInteract(who)) return;
            NetFx.Sound(Sfx.Bank.panicButton, transform.position);
            finale.Begin();
        }
    }
}
