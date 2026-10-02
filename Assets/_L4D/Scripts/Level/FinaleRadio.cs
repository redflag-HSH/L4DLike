namespace L4D
{
    // 피날레 시작 무전기 (한 번만)
    public class FinaleRadio : Interactable
    {
        public FinaleController finale;

        void Reset() => prompt = "무전기로 구조 요청";

        public override bool CanInteract(Interactor who) =>
            base.CanInteract(who) && finale != null && finale.CurrentPhase == FinaleController.Phase.Waiting;

        public override void Interact(Interactor who)
        {
            if (!CanInteract(who)) return;
            Sfx.Play(Sfx.Bank.panicButton, transform.position);
            finale.Begin();
        }
    }
}
