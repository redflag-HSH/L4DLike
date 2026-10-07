using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 생존자 인벤토리: 방탄복·가방·벨트 슬롯 하나씩 (서버 권한, 상태는 NetworkVariable 로 복제).
    //   방탄복 = 방어막(체력보다 먼저 피해를 받는다, 자동으로 다시 차지 않음) + 주무기 여분탄(탄창 n개분 예비탄 최대치 추가)
    //   벨트 = 특수 행동 (BeltAbility: 다운·끌려갈 때 권총 / 재장전 때 남은 탄 보존)
    //   가방 = 아직 효과 없음 (자리만)
    // 방어막은 줄어들기만 한다 (2026-10-07 사용자 요청으로 자동 충전 제거). 내려놓은 방탄복은 남은 방어막을 줍기 자리가 기억한다(GearPickup)
    public class SurvivorInventory : NetBehaviour
    {
        readonly NetworkVariable<GearNet> _gear = new NetworkVariable<GearNet>(GearNet.Empty, Everyone, ServerWrite);
        readonly NetworkVariable<float> _shield = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        // 장비가 바뀜 (모든 피어: 서버는 바로, 클라이언트는 복제 변화로)
        public event Action Changed;

        static GameDatabase Db => GameDatabase.I;

        public GearData Armor => Db != null ? Db.GearAt(_gear.Value.armor) : null;
        public GearData Backpack => Db != null ? Db.GearAt(_gear.Value.backpack) : null;
        public GearData Belt => Db != null ? Db.GearAt(_gear.Value.belt) : null;

        public GearData Get(GearSlot slot) => slot == GearSlot.Armor ? Armor : slot == GearSlot.Backpack ? Backpack : Belt;
        public bool Has(BeltAbility ability) => ability != BeltAbility.None && Belt != null && Belt.ability == ability;

        public int ExtraMagazines => Armor != null ? Mathf.Max(0, Armor.extraMagazines) : 0;
        public float MaxShield => Armor != null ? Mathf.Max(0f, Armor.shield) : 0f;
        public float Shield => Mathf.Clamp(_shield.Value, 0f, MaxShield);

        public override void OnNetworkSpawn() => _gear.OnValueChanged += OnGearChanged;
        public override void OnNetworkDespawn() => _gear.OnValueChanged -= OnGearChanged;

        void OnGearChanged(GearNet previous, GearNet current)
        {
            if (!IsServer) Changed?.Invoke();
        }

        // ---------------- Server ----------------

        // 장비를 그 슬롯에 낀다 → 원래 끼던 장비 (줍기 자리에 남긴다). shield = 그 방탄복에 남은 방어막 (< 0 = 가득),
        // oldShield = 벗은 방탄복에 남아 있던 방어막 (방탄복이 아니면 -1)
        public GearData Equip(GearData g, float shield, out float oldShield)
        {
            oldShield = -1f;
            if (!Auth || g == null || Db == null) return null;
            GearData old = Get(g.slot);
            if (old == g) return null;
            if (g.slot == GearSlot.Armor && old != null) oldShield = Shield;
            Set(g.slot, (sbyte)Db.IndexOf(g));
            if (g.slot == GearSlot.Armor) _shield.Value = shield < 0f ? g.shield : Mathf.Clamp(shield, 0f, g.shield);
            return old;
        }

        public GearData Equip(GearData g) => Equip(g, -1f, out _);

        public GearData Unequip(GearSlot slot)
        {
            if (!Auth) return null;
            GearData old = Get(slot);
            if (old != null) Set(slot, -1);
            return old;
        }

        // 이전 챕터 장비 (Campaign, 스폰 직전)
        public void ApplyCarried(GearData armor, GearData backpack, GearData belt, float shield)
        {
            if (!Auth || Db == null) return;
            _gear.Value = new GearNet { armor = (sbyte)Db.IndexOf(armor), backpack = (sbyte)Db.IndexOf(backpack), belt = (sbyte)Db.IndexOf(belt) };
            _shield.Value = armor != null ? Mathf.Clamp(shield, 0f, armor.shield) : 0f;
            Changed?.Invoke();
        }

        public void Clear()
        {
            if (!Auth) return;
            _gear.Value = GearNet.Empty;
            _shield.Value = 0f;
            Changed?.Invoke();
        }

        // 피해를 방어막으로 먼저 받는다 → 남은 피해
        public float Absorb(float amount)
        {
            if (!Auth || amount <= 0f || MaxShield <= 0f) return amount;
            float cur = Shield;
            float take = Mathf.Min(cur, amount);
            if (take <= 0f) return amount;
            _shield.Value = cur - take;
            // 방어막이 깨지는 순간: 금속판 소리 (낮게)
            if (cur - take <= 0f && Sfx.Bank != null) NetFx.SoundAttached(Sfx.Bank.bulletMetal, this, Vector3.up * 1.2f, 1f, 0.7f);
            return amount - take;
        }

        void Set(GearSlot slot, sbyte id)
        {
            GearNet n = _gear.Value;
            if (slot == GearSlot.Armor) n.armor = id;
            else if (slot == GearSlot.Backpack) n.backpack = id;
            else n.belt = id;
            _gear.Value = n;
            Changed?.Invoke();
        }

        public string Describe()
        {
            string N(GearData g) => g != null ? g.name : "-";
            return $"armor={N(Armor)} backpack={N(Backpack)} belt={N(Belt)} shield={Shield:F0}/{MaxShield:F0} extraMags={ExtraMagazines}";
        }
    }
}
