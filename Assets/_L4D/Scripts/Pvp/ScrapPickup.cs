using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 고철 더미 (PVP 모닥불, 2026-12-02): E = 공용 고철 +amount (Holdout — 바리케이드 수리). 아침마다 다시 생긴다 (ServerRestock)
    public class ScrapPickup : Interactable
    {
        public int amount = 1;

        readonly NetworkVariable<bool> _taken = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        bool _shown;

        public override InteractMotion Motion => InteractMotion.Grab;
        public override bool CanInteract(Interactor who) => base.CanInteract(who) && !_taken.Value;
        public override string GetPrompt(Interactor who) => $"고철 줍기 (공용 고철 +{amount})";

        public override void OnNetworkSpawn() => ShowDepleted(_taken.Value);

        public override void Interact(Interactor who)
        {
            Holdout h = Holdout.I;
            if (_taken.Value || h == null) return;
            _taken.Value = true;
            h.ServerAddScrap(amount);
            if (Sfx.Bank != null) PickupSound(who, Sfx.Bank.pickupAmmo);
            NetFx.ToastTo(who.GetComponent<Survivor>(), $"고철 +{amount} (공용 {h.Scrap})", 2.5f);
        }

        public override void ServerRestock()
        {
            if (Auth) _taken.Value = false;
        }

        void Update()
        {
            if (_taken.Value == _shown) return;
            _shown = _taken.Value;
            ShowDepleted(_shown);
        }
    }
}
