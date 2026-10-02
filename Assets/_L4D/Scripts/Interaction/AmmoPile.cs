namespace L4D
{
    // 탄약 더미: 주무기 예비탄을 최대로 채운다 (무한 사용). 서버가 판단해 소유자에게 보충을 요청한다
    public class AmmoPile : Interactable
    {
        void Reset() => prompt = "탄약 보충";

        public override bool CanInteract(Interactor who)
        {
            if (!base.CanInteract(who) || who.Weapons == null) return false;
            WeaponInstance p = who.Weapons.GetSlot(WeaponSlot.Primary);
            return p != null && p.reserve < p.data.maxReserve;
        }

        public override void Interact(Interactor who)
        {
            if (who.Weapons != null && who.Weapons.RefillAmmo()) PickupSound(who, Sfx.Bank.pickupAmmo);
        }
    }
}
