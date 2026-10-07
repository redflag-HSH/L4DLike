using UnityEngine;

namespace L4D
{
    public enum GearSlot : byte { Armor, Backpack, Belt }

    // 벨트 특수 행동
    public enum BeltAbility : byte
    {
        None,
        DownedPistol,   // 다운·스모커에게 끌려가는 중에도 권총 사격 (기본은 불가)
        AmmoRetention,  // 재장전 때 탄창에 남은 탄을 버리지 않음 (기본은 남은 탄을 버리고 예비탄에서 장탄수만큼 소모)
    }

    // 인벤토리 장비: 방탄복(방어막 + 여분탄) / 가방(아직 효과 없음, 자리만) / 벨트(특수 행동). 생존자마다 슬롯당 하나 (SurvivorInventory),
    // 줍기 = GearPickup. 네트워크 번호 = GameDatabase.gear 배열 순서. 값은 GearFactory 가 처음 만들 때만 넣는다 (인스펙터 튜닝 보존)
    [CreateAssetMenu(menuName = "L4DLike/Gear", fileName = "Gear")]
    public class GearData : ScriptableObject
    {
        public GearSlot slot;
        public string displayName = "장비";
        [TextArea] public string description;
        [Tooltip("줍기 모형·HUD 색")]
        public Color color = Color.gray;

        [Header("방탄복")]
        [Tooltip("방어막 최대치: 체력(임시 HP 포함)보다 먼저 피해를 받는다. 다운 중엔 쓰지 않는다")]
        public float shield;
        [Tooltip("마지막 피격 뒤 방어막이 다시 차오르기 시작할 때까지 (초)")]
        public float shieldRegenDelay = 8f;
        [Tooltip("방어막 회복 속도 (초당)")]
        public float shieldRegenRate = 4f;
        [Tooltip("여분탄 추가 소지량 = 주무기 탄창 n개분 (예비탄 최대치에 더함, 무한 탄약 무기는 무관)")]
        public int extraMagazines;

        [Header("벨트")]
        public BeltAbility ability;

        public static string SlotName(GearSlot s) => s == GearSlot.Armor ? "방탄복" : s == GearSlot.Backpack ? "가방" : "벨트";

        // 한 줄 효과 요약 (프롬프트·HUD)
        public string Summary
        {
            get
            {
                switch (slot)
                {
                    case GearSlot.Armor:
                        return $"방어막 {shield:0} · 여분 탄창 +{extraMagazines}";
                    case GearSlot.Belt:
                        return ability == BeltAbility.DownedPistol ? "다운·끌려갈 때 권총 사용" : ability == BeltAbility.AmmoRetention ? "재장전 때 남은 탄 보존" : "효과 없음";
                    default:
                        return "효과 없음 · 추후 추가";
                }
            }
        }
    }
}
