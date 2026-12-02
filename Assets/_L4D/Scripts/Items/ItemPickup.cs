using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 구급상자/진통제/투척물 줍기. count = -1 이면 무한 (테스트 테이블). 남은 수량은 서버 권한(복제), 다 주우면 모든 피어에서 숨긴다 (ShowDepleted)
    // 2026-12-01 가방: 단축키 칸이 비어 있으면 칸으로, 차 있으면 가방에 들어가면 가방으로 (SurvivorInventory.CanStore — 종류·무게).
    // 떨군 아이템(dropped): 네트워크 프리팹 DroppedItem — 아이템 코드를 복제하고(_code) 각 피어가 프리팹 안의 모양(V_코드) 하나만 남긴다. 다 주우면 디스폰
    public class ItemPickup : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Grab; // 손을 뻗어 집는다
        public ItemType item = ItemType.Medkit;
        [Tooltip("item = Throwable 일 때 종류")]
        public ThrowableType throwable = ThrowableType.Frag;
        public int count = 1;
        [Tooltip("다 떨어진 뒤 다시 생기는 시간 (초, 0 = 안 생김 — 데스매치 맵)")]
        public float respawnTime;
        [Tooltip("떨군 아이템 프리팹 (다 주우면 디스폰, 모양은 자식 V_<코드> 중 하나)")]
        public bool dropped;

        float _respawnAt = -1f;
        byte _shownCode;

        readonly NetworkVariable<int> _remaining = new NetworkVariable<int>(1, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _code = new NetworkVariable<byte>(0, Everyone, ServerWrite);   // 떨군 아이템의 코드 (0 = 필드 값)

        public byte Code => ItemCatalog.Code(item, throwable);
        string Name => ItemCatalog.Name(Code);

        void Awake()
        {
            if (Auth) _remaining.Value = count;
        }

        public override void OnNetworkSpawn()
        {
            _remaining.OnValueChanged += OnRemainingChanged;
            _code.OnValueChanged += OnCodeChanged;
            if (_code.Value != 0) ApplyCode(_code.Value);
            if (_remaining.Value == 0) ShowDepleted(true);
        }

        public override void OnNetworkDespawn()
        {
            _remaining.OnValueChanged -= OnRemainingChanged;
            _code.OnValueChanged -= OnCodeChanged;
        }

        void OnRemainingChanged(int previous, int current) => ShowDepleted(current == 0);
        void OnCodeChanged(byte previous, byte current) => ApplyCode(current);

        // 떨군 아이템: 종류를 정하고 그 모양만 남긴다 (나머지 V_ 자식은 지움)
        void ApplyCode(byte code)
        {
            if (code == 0 || code == _shownCode) return;
            _shownCode = code;
            item = ItemCatalog.TypeOf(code);
            throwable = ItemCatalog.ThrowableOf(code);
            name = "Dropped_" + ItemCatalog.Name(code);
            string keep = "V_" + code;
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (!c.name.StartsWith("V_")) continue;
                if (c.name == keep) c.gameObject.SetActive(true);
                else Destroy(c.gameObject);
            }
            InteractHighlight.Invalidate(this);
        }

        // 단축키 칸이 비었나 / 가방에 넣을 수 있나
        bool SlotFree(Interactor who, out SurvivorItems items, out SurvivorInventory inv)
        {
            items = who.GetComponent<SurvivorItems>();
            inv = who.GetComponent<SurvivorInventory>();
            return items != null && !items.Has(item);
        }

        public override bool CanInteract(Interactor who)
        {
            if (!base.CanInteract(who) || _remaining.Value == 0) return false;
            bool free = SlotFree(who, out SurvivorItems items, out SurvivorInventory inv);
            return items != null && (free || (inv != null && inv.CanStore(Code)));
        }

        public override string GetPrompt(Interactor who)
        {
            bool free = SlotFree(who, out _, out SurvivorInventory inv);
            if (free || inv == null) return $"{Name} 줍기";
            return $"{Name} 가방에 넣기 ({inv.BagWeight + ItemCatalog.Weight(Code):0.0}/{inv.BagCapacity:0.#}kg)";
        }

        public override void Interact(Interactor who)
        {
            if (_remaining.Value == 0) return;
            bool free = SlotFree(who, out SurvivorItems items, out SurvivorInventory inv);
            if (items == null) return;
            bool ok = free ? (item == ItemType.Throwable ? items.Give(throwable) : items.Give(item)) : inv != null && inv.ServerStore(Code);
            if (!ok) return;
            PickupSound(who, Sfx.Bank.pickupItem);
            if (_remaining.Value > 0 && --_remaining.Value == 0)
            {
                if (dropped)
                {
                    Net.Despawn(gameObject);
                    return;
                }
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

        public override void ServerRestock()
        {
            if (!Auth) return;
            if (dropped)
            {
                Net.Despawn(gameObject);
                return;
            }
            if (_remaining.Value == count) return;
            _respawnAt = -1f;
            _remaining.Value = count;
            ShowDepleted(false);
        }

        // 서버: 떨군 아이템 스폰 (가방·단축키 칸에서 떨어뜨림 — SurvivorInventory)
        public static ItemPickup SpawnDropped(byte code, Vector3 position, Quaternion rotation)
        {
            GameDatabase db = GameDatabase.I;
            if (!ItemCatalog.Valid(code) || db == null || db.droppedItem == null) return null;
            if (Physics.Raycast(position + Vector3.up * 0.3f, Vector3.down, out RaycastHit hit, 5f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                position = hit.point + Vector3.up * 0.02f;
            GameObject go = Instantiate(db.droppedItem, position, rotation);
            var p = go.GetComponent<ItemPickup>();
            p.count = 1;
            p.dropped = true;
            p._remaining.Value = 1;
            p._code.Value = code;
            p.ApplyCode(code);
            Net.Spawn(go);
            return p;
        }
    }
}
