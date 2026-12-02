using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 무기 스폰/드롭된 무기. 같은 무기를 들고 있으면 탄약만 보충, 다르면 교체하고 기존 무기를 떨군다.
    // 네트워크: 남은 수량은 서버 권한(복제). 떨군 무기는 서버가 DroppedWeapon 프리팹을 스폰하고, 무기 종류를 복제해 각 피어가 모양을 만든다.
    // 캠페인 하드코어(WeaponHandler.Scarce — 주무기 총만): 새 총 = 탄창 하나 · 예비탄 0, 떨군 총 = 남아 있던 탄 그대로,
    // 같은 총을 또 주우면 그 탄을 예비탄으로 (예비탄이 가득이면 못 줍는다)
    public class WeaponPickup : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Grab; // 손을 뻗어 집는다
        public WeaponData weapon;
        [Tooltip("-1 = 무한 (무기 테이블), 1 = 한 번 줍고 사라짐 (드롭)")]
        public int count = -1;
        public Transform visual;
        [Tooltip("다 떨어진 뒤 다시 생기는 시간 (초, 0 = 안 생김 — 데스매치 맵)")]
        public float respawnTime;

        float _respawnAt = -1f;

        readonly NetworkVariable<int> _remaining = new NetworkVariable<int>(-1, Everyone, ServerWrite);
        // 떨군 무기(동적 스폰)의 종류. -1 = 씬에 배치된 픽업 (weapon 필드 사용)
        readonly NetworkVariable<sbyte> _weaponIndex = new NetworkVariable<sbyte>(-1, Everyone, ServerWrite);
        // 떨군 무기에 남은 탄 (탄창 | 예비탄 << 10, -1 = 새 총) — 하드코어 규칙에서만 쓴다. 각 피어가 줍기 문구에 쓰므로 복제
        readonly NetworkVariable<int> _ammo = new NetworkVariable<int>(-1, Everyone, ServerWrite);

        // 남은 수량 (-1 = 무한, 복제)
        public int Remaining => _remaining.Value;

        int AmmoMag => _ammo.Value < 0 ? -1 : _ammo.Value & 0x3FF;
        int AmmoReserve => _ammo.Value < 0 ? -1 : _ammo.Value >> 10;

        void Awake()
        {
            if (Auth) _remaining.Value = count;
            if (visual == null && weapon != null && weapon.modelPrefab != null)
                visual = BuildVisual(weapon, transform);
        }

        public override void OnNetworkSpawn()
        {
            if (_weaponIndex.Value >= 0) ApplyWeapon(GameDatabase.I.WeaponAt(_weaponIndex.Value));
            _remaining.OnValueChanged += OnRemainingChanged;
            if (_remaining.Value == 0 && !Dropped) ShowDepleted(true);
        }

        public override void OnNetworkDespawn() => _remaining.OnValueChanged -= OnRemainingChanged;

        // 떨군 무기(동적 스폰)는 다 주우면 디스폰, 씬에 배치된 픽업은 숨긴다 (Interactable.ShowDepleted)
        bool Dropped => _weaponIndex.Value >= 0;

        void OnRemainingChanged(int previous, int current)
        {
            if (!Dropped) ShowDepleted(current == 0);
        }

        void ApplyWeapon(WeaponData data)
        {
            if (data == null || data == weapon && visual != null) return;
            weapon = data;
            name = $"Dropped_{data.displayName}";
            if (visual != null) Destroy(visual.gameObject);
            visual = BuildVisual(data, transform);
        }

        public static Transform BuildVisual(WeaponData data, Transform parent)
        {
            GameObject v = Instantiate(data.modelPrefab, parent);
            v.name = "Visual";
            v.transform.localPosition = Vector3.zero;
            v.transform.localRotation = Quaternion.Euler(0f, 90f, 90f); // 옆으로 눕힘
            foreach (var m in v.GetComponentsInChildren<WeaponModel>()) m.enabled = false;
            return v.transform;
        }

        public override bool CanInteract(Interactor who)
        {
            if (!base.CanInteract(who) || weapon == null || _remaining.Value == 0) return false;
            if (who.Weapons == null) return true;
            WeaponInstance held = who.Weapons.GetSlot(weapon.slot);
            if (held == null || held.data != weapon) return true;
            // 같은 근접무기는 보충할 탄약도 없다
            if (weapon.melee) return false;
            // 하드코어: 같은 총은 옮길 탄이 있고 예비탄에 자리가 있을 때만
            if (WeaponHandler.Scarce(weapon))
                return WeaponHandler.PickupRounds(weapon, AmmoMag, AmmoReserve) > 0 && held.reserve < who.Weapons.MaxReserve(held);
            return true;
        }

        public override string GetPrompt(Interactor who)
        {
            WeaponInstance held = who.Weapons != null ? who.Weapons.GetSlot(weapon.slot) : null;
            bool same = held != null && held.data == weapon;
            // 무기 가방의 무기 칸이 비어 있으면 원래 들던 주무기는 가방으로
            var inv = who.GetComponent<SurvivorInventory>();
            string toBag = !same && held != null && inv != null && inv.WouldStoreWeapon(held.data) ? $" — {held.data.displayName}은(는) 무기 가방에" : "";
            if (WeaponHandler.Scarce(weapon))
            {
                if (same) return $"{weapon.displayName} 탄 챙기기 (+{WeaponHandler.PickupRounds(weapon, AmmoMag, AmmoReserve)})";
                int mag = AmmoMag >= 0 ? Mathf.Min(AmmoMag, weapon.magazineSize) : weapon.magazineSize;
                return $"{weapon.displayName} 줍기 (탄 {mag}/{Mathf.Max(0, AmmoReserve)}){toBag}";
            }
            return same ? $"{weapon.displayName} 탄약 보충" : $"{weapon.displayName} 줍기{toBag}";
        }

        public override void Interact(Interactor who)
        {
            if (who.Weapons == null || _remaining.Value == 0) return;
            var inv = who.GetComponent<SurvivorInventory>();
            // 방금 바꾼 주무기가 아직 서버에 안 왔으면 (원격 플레이어) 기다린다 — 옛 무기를 또 떨궈 총이 둘이 되지 않게
            if (inv != null && inv.WeaponPending) return;
            PickupSound(who, Sfx.Bank.pickupWeapon);
            WeaponData dropped = who.Weapons.Give(weapon, AmmoMag, AmmoReserve, out int dropMag, out int dropReserve);
            if (inv != null && weapon.slot == WeaponSlot.Primary) inv.NotePrimary(weapon);
            // 바뀐 무기는 바닥에 남긴다 (근접무기 ↔ 권총도 다시 바꿔 들 수 있게). 남은 탄을 기억한다 (하드코어에서 다시 주우면 그대로)
            // 무기 가방의 무기 칸이 비어 있으면 바뀐 주무기는 바닥 대신 가방으로
            if (dropped != null && !(inv != null && inv.ServerStoreWeapon(dropped, dropMag, dropReserve, weapon)))
                SpawnDropped(dropped, who.transform.position + who.transform.forward * 0.6f + Vector3.up * 0.3f, who.transform.rotation, dropMag, dropReserve);

            if (_remaining.Value > 0 && --_remaining.Value == 0)
            {
                if (Dropped) Net.Despawn(gameObject);
                else
                {
                    ShowDepleted(true);
                    if (respawnTime > 0f) _respawnAt = Time.time + respawnTime;
                }
            }
        }

        // 서버: 씬의 픽업이 다시 생김
        void Update()
        {
            if (_respawnAt < 0f || !Auth || Time.time < _respawnAt) return;
            _respawnAt = -1f;
            _remaining.Value = count;
            ShowDepleted(false);
        }

        // 서버: 떨군 무기는 치우고, 씬의 픽업은 다시 채운다
        public override void ServerRestock()
        {
            if (!Auth) return;
            if (Dropped)
            {
                Net.Despawn(gameObject);
                return;
            }
            if (_remaining.Value == count) return;
            _respawnAt = -1f;
            _remaining.Value = count;
            ShowDepleted(false);
        }

        // 서버: 떨군 무기 스폰 (magazine/reserve = 남은 탄, -1 = 새 총)
        public static WeaponPickup SpawnDropped(WeaponData data, Vector3 position, Quaternion rotation, int magazine = -1, int reserve = -1)
        {
            if (Physics.Raycast(position + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 5f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                position = hit.point + Vector3.up * 0.08f;

            GameDatabase db = GameDatabase.I;
            GameObject go = db != null && db.droppedWeapon != null
                ? Instantiate(db.droppedWeapon, position, rotation)
                : new GameObject("Dropped", typeof(BoxCollider)) { layer = Layers.Interactable };
            go.transform.SetPositionAndRotation(position, rotation);
            var col = go.GetComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(0.9f, 0.4f, 0.9f);
            WeaponPickup pickup = go.GetComponent<WeaponPickup>();
            if (pickup == null) pickup = go.AddComponent<WeaponPickup>();
            pickup.count = 1;
            pickup._remaining.Value = 1;
            pickup._weaponIndex.Value = (sbyte)(db != null ? db.IndexOf(data) : -1);
            pickup._ammo.Value = magazine < 0 ? -1 : Mathf.Clamp(magazine, 0, 0x3FF) | Mathf.Clamp(reserve, 0, 0x1FFFFF) << 10;
            pickup.ApplyWeapon(data);
            Net.Spawn(go);
            return pickup;
        }
    }
}
