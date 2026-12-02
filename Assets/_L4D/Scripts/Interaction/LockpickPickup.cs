using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 락픽 줍기 (2026-12-01): E = amount 개를 챙긴다 (최대 Lockpicking.MaxCarried). uses 번 주우면 다 떨어져 숨는다 (-1 = 무한, 테스트 테이블).
    // 남은 횟수 = 서버 쓰기 NV → 모든 피어가 모양·트리거를 끈다 (ShowDepleted — 디스폰하지 않음)
    public class LockpickPickup : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Grab;
        public int amount = 2;
        public int uses = 1;

        readonly NetworkVariable<int> _left = new NetworkVariable<int>(1, Everyone, ServerWrite);

        void Awake()
        {
            if (Auth) _left.Value = uses;
        }

        public override void OnNetworkSpawn()
        {
            _left.OnValueChanged += OnLeftChanged;
            if (_left.Value == 0) ShowDepleted(true);
        }

        public override void OnNetworkDespawn() => _left.OnValueChanged -= OnLeftChanged;

        void OnLeftChanged(int previous, int current) => ShowDepleted(current == 0);

        public override bool CanInteract(Interactor who) =>
            base.CanInteract(who) && _left.Value != 0 && Lockpicking.CountOf(who.GetComponent<Survivor>()) < Lockpicking.MaxCarried;

        public override string GetPrompt(Interactor who) =>
            $"락픽 줍기 (+{amount}) · 지닌 {Lockpicking.CountOf(who.GetComponent<Survivor>())}/{Lockpicking.MaxCarried}";

        public override void Interact(Interactor who)
        {
            var inv = who.GetComponent<SurvivorInventory>();
            if (inv == null || _left.Value == 0 || inv.Lockpicks >= Lockpicking.MaxCarried) return;
            inv.ServerAddLockpicks(amount);
            PickupSound(who, Sfx.Bank.keyPickup != null ? Sfx.Bank.keyPickup : Sfx.Bank.pickupItem);
            NetFx.ToastTo(who.GetComponent<Survivor>(), $"락픽 {amount}개를 챙겼다 (지닌 {inv.Lockpicks})", 2f);
            if (_left.Value > 0)
            {
                _left.Value--;
                if (_left.Value == 0) ShowDepleted(true);
            }
        }

        public override void ServerRestock()
        {
            if (!Auth) return;
            _left.Value = uses;
            ShowDepleted(false);
        }
    }
}
