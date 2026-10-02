using Unity.Netcode;

namespace L4D
{
    // 구급상자/진통제 줍기. count = -1 이면 무한 (테스트 테이블). 남은 수량은 서버 권한(복제), 다 줍으면 디스폰
    public class ItemPickup : Interactable
    {
        public ItemType item = ItemType.Medkit;
        public int count = 1;

        readonly NetworkVariable<int> _remaining = new NetworkVariable<int>(1, Everyone, ServerWrite);

        static string Name(ItemType t) => t == ItemType.Medkit ? "구급상자" : "진통제";

        void Awake()
        {
            if (Auth) _remaining.Value = count;
        }

        public override bool CanInteract(Interactor who)
        {
            var items = who.GetComponent<SurvivorItems>();
            return base.CanInteract(who) && _remaining.Value != 0 && items != null && !items.Has(item);
        }

        public override string GetPrompt(Interactor who) => $"{Name(item)} 줍기";

        public override void Interact(Interactor who)
        {
            var items = who.GetComponent<SurvivorItems>();
            if (items == null || _remaining.Value == 0 || !items.Give(item)) return;
            PickupSound(who, Sfx.Bank.pickupItem);
            if (_remaining.Value > 0 && --_remaining.Value == 0) Net.Despawn(gameObject);
        }
    }
}
