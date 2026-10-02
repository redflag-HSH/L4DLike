using UnityEngine;

namespace L4D
{
    // 무기 스폰/드롭된 무기. 같은 무기를 들고 있으면 탄약만 보충, 다르면 교체하고 기존 무기를 떨군다.
    public class WeaponPickup : Interactable
    {
        public WeaponData weapon;
        [Tooltip("-1 = 무한 (무기 테이블), 1 = 한 번 줍고 사라짐 (드롭)")]
        public int count = -1;
        public Transform visual;

        void Awake()
        {
            if (visual == null && weapon != null && weapon.modelPrefab != null)
                visual = BuildVisual(weapon, transform);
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

        public override string GetPrompt(Interactor who)
        {
            WeaponInstance held = who.Weapons != null ? who.Weapons.GetSlot(weapon.slot) : null;
            return held != null && held.data == weapon ? $"{weapon.displayName} 탄약 보충" : $"{weapon.displayName} 줍기";
        }

        public override void Interact(Interactor who)
        {
            if (who.Weapons == null) return;
            PickupSound(who, Sfx.Bank.pickupWeapon);
            WeaponData dropped = who.Weapons.Give(weapon);
            if (dropped != null && !dropped.infiniteReserve)
                SpawnDropped(dropped, who.transform.position + who.transform.forward * 0.6f + Vector3.up * 0.3f, who.transform.rotation);

            if (count > 0 && --count == 0) Destroy(gameObject);
        }

        public static WeaponPickup SpawnDropped(WeaponData data, Vector3 position, Quaternion rotation)
        {
            if (Physics.Raycast(position + Vector3.up * 0.5f, Vector3.down, out RaycastHit hit, 5f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                position = hit.point + Vector3.up * 0.08f;

            var go = new GameObject($"Dropped_{data.displayName}") { layer = Layers.Interactable };
            go.transform.SetPositionAndRotation(position, rotation);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(0.9f, 0.4f, 0.9f);
            var pickup = go.AddComponent<WeaponPickup>();
            pickup.weapon = data;
            pickup.count = 1;
            pickup.visual = BuildVisual(data, go.transform);
            return pickup;
        }
    }
}
