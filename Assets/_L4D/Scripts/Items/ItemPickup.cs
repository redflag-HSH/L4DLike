namespace L4D
{
    // 구급상자/진통제 줍기. count = -1 이면 무한 (테스트 테이블)
    public class ItemPickup : Interactable
    {
        public ItemType item = ItemType.Medkit;
        public int count = 1;

        static string Name(ItemType t) => t == ItemType.Medkit ? "구급상자" : "진통제";

        public override bool CanInteract(Interactor who)
        {
            var items = who.GetComponent<SurvivorItems>();
            return base.CanInteract(who) && items != null && !items.Has(item);
        }

        public override string GetPrompt(Interactor who) => $"{Name(item)} 줍기";

        public override void Interact(Interactor who)
        {
            var items = who.GetComponent<SurvivorItems>();
            if (items == null || !items.Give(item)) return;
            PickupSound(who, Sfx.Bank.pickupItem);
            if (count > 0 && --count == 0) Destroy(gameObject);
        }
    }
}
