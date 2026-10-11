using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 구급상자/진통제 줍기. count = -1 이면 무한 (테스트 테이블). 남은 수량은 서버 권한(복제), 다 주우면 모든 피어에서 숨긴다 (ShowDepleted)
    public class ItemPickup : Interactable
    {
        public ItemType item = ItemType.Medkit;
        public int count = 1;
        [Tooltip("다 떨어진 뒤 다시 생기는 시간 (초, 0 = 안 생김 — 데스매치 맵)")]
        public float respawnTime;

        float _respawnAt = -1f;

        readonly NetworkVariable<int> _remaining = new NetworkVariable<int>(1, Everyone, ServerWrite);

        static string Name(ItemType t) => t == ItemType.Medkit ? "구급상자" : "진통제";

        void Awake()
        {
            if (Auth) _remaining.Value = count;
        }

        public override void OnNetworkSpawn()
        {
            _remaining.OnValueChanged += OnRemainingChanged;
            if (_remaining.Value == 0) ShowDepleted(true);
        }

        public override void OnNetworkDespawn() => _remaining.OnValueChanged -= OnRemainingChanged;

        void OnRemainingChanged(int previous, int current) => ShowDepleted(current == 0);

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
            if (_remaining.Value > 0 && --_remaining.Value == 0)
            {
                ShowDepleted(true);
                if (respawnTime > 0f) _respawnAt = Time.time + respawnTime;
            }
        }

        // 서버: 다시 생김 (클라이언트는 남은 수량 변화로 다시 보인다)
        void Update()
        {
            if (_respawnAt < 0f || !Auth || Time.time < _respawnAt) return;
            _respawnAt = -1f;
            _remaining.Value = count;
            ShowDepleted(false);
        }
    }
}
