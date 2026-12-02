using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 챕터 사이에 이어지는 캠페인 상태 (씬 로드를 넘어 유지되는 정적 데이터). 서버(호스트)에만 존재한다.
    // L4D 규칙: 챕터를 클리어하면 체력/흑백/무기/탄약/아이템이 다음 챕터로 이어진다.
    //   사망한 생존자는 50 HP 권총만으로 부활, 다운 상태였던 생존자는 소생된 상태(1 + 임시 29)로 시작.
    //   전멸하면 챕터 시작 때 상태로 다시 시작한다 (캡처는 클리어할 때만 하므로 그대로 재적용된다).
    public static class Campaign
    {
        public class SurvivorState
        {
            public bool dead, incapacitated;
            public float health, tempHealth;
            public int incapCount;
            public bool medkit, pills;
            public ThrowableType throwable;
            public WeaponData primary;
            public int magazine, reserve;
            public WeaponData melee; // 보조 슬롯의 근접무기 (권총이면 null)
            public GearData armor, backpack, belt; // 인벤토리 (사망하면 잃는다)
            public ulong bag;                      // 가방 내용물 (ItemCatalog 압축)
            public BagWeaponNet bagWeapon;         // 무기 가방의 무기 칸 (총 + 남은 탄)
            public int lockpicks;                  // 지닌 락픽 (2026-12-01)
            public float shield;
            public bool pistol;                    // 권총 탄 (2026-10-08 부터 권총도 예비탄이 유한)
            public int pistolMag, pistolReserve;
        }

        static readonly Dictionary<string, SurvivorState> Carry = new Dictionary<string, SurvivorState>();

        // 캠페인 누적 통계 (클리어한 챕터만)
        public static float TotalTime { get; private set; }
        public static int TotalCommonKills { get; private set; }
        public static int TotalSpecialKills { get; private set; }
        public static int ChaptersCleared { get; private set; }
        public static bool HasCarry => Carry.Count > 0;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Reset();

        public static void Reset()
        {
            Carry.Clear();
            TotalTime = 0f;
            TotalCommonKills = TotalSpecialKills = ChaptersCleared = 0;
        }

        // 챕터 클리어 순간의 팀 상태 저장 + 통계 누적
        public static void CompleteChapter()
        {
            Carry.Clear();
            foreach (Survivor s in Survivor.All)
            {
                SurvivorHealth h = s.SurvivorHealth;
                var st = new SurvivorState { dead = h == null || h.IsDead };
                if (!st.dead)
                {
                    st.incapacitated = h.IsIncapacitated;
                    st.health = h.Current;
                    st.tempHealth = h.TempHealth;
                    st.incapCount = h.IncapCount;
                    if (s.Items != null)
                    {
                        st.medkit = s.Items.HasMedkit;
                        st.pills = s.Items.HasPills;
                        st.throwable = s.Items.Throwable;
                    }
                    if (s.Inventory != null)
                    {
                        st.armor = s.Inventory.Armor;
                        st.backpack = s.Inventory.Backpack;
                        st.belt = s.Inventory.Belt;
                        st.shield = s.Inventory.Shield;
                        st.bag = s.Inventory.Bag;
                        st.bagWeapon = s.Inventory.BagWeaponState;
                        st.lockpicks = s.Inventory.Lockpicks;
                    }
                    WeaponData sec = s.Weapons != null ? s.Weapons.CarriedSecondary : null;
                    if (sec != null && sec.melee) st.melee = sec;
                    WeaponInstance p = s.Weapons != null ? s.Weapons.GetSlot(WeaponSlot.Primary) : null;
                    if (p != null)
                    {
                        st.primary = p.data;
                        st.magazine = p.magazine;
                        st.reserve = p.reserve;
                    }
                    WeaponInstance sp = s.Weapons != null ? s.Weapons.GetSlot(WeaponSlot.Secondary) : null;
                    if (sp != null && !sp.data.melee && !sp.data.infiniteReserve)
                    {
                        st.pistol = true;
                        st.pistolMag = sp.magazine;
                        st.pistolReserve = sp.reserve;
                    }
                }
                Carry[s.displayName] = st;
            }
            if (GameStats.I != null)
            {
                TotalTime += GameStats.I.Elapsed;
                TotalCommonKills += GameStats.I.CommonKills;
                TotalSpecialKills += GameStats.I.SpecialKills;
            }
            ChaptersCleared++;
        }

        // 챕터 시작 시 저장된 상태를 적용 (없으면 기본 상태 그대로). GameFlow 가 생존자를 스폰하기 직전에 서버에서 호출
        public static void ApplyTo(Survivor s)
        {
            if (!Carry.TryGetValue(s.displayName, out SurvivorState st)) return;
            SurvivorHealth h = s.SurvivorHealth;
            if (h == null) return;

            if (st.dead)
            {
                h.ApplyCarriedState(50f, 0f, 0);
                return;
            }
            if (st.incapacitated) h.ApplyCarriedState(1f, h.reviveTempHealth - 1f, st.incapCount);
            else h.ApplyCarriedState(st.health, st.tempHealth, st.incapCount);

            if (s.Items != null)
            {
                if (st.medkit) s.Items.Give(ItemType.Medkit);
                if (st.pills) s.Items.Give(ItemType.Pills);
                if (st.throwable != ThrowableType.None) s.Items.Give(st.throwable);
            }
            // 장비 먼저 (방탄복 여분 탄창이 예비탄 최대치에 들어가야 아래 탄약이 잘리지 않음)
            if (s.Inventory != null)
            {
                s.Inventory.ApplyCarried(st.armor, st.backpack, st.belt, st.shield, st.bag, st.bagWeapon);
                s.Inventory.ServerSetLockpicks(st.lockpicks);
            }
            // 근접무기 먼저 (지급하면 그 슬롯을 꺼내므로 주무기를 나중에)
            if (st.melee != null && s.Weapons != null) s.Weapons.Give(st.melee);
            if (st.primary != null && s.Weapons != null)
            {
                s.Weapons.Give(st.primary);
                s.Weapons.SetAmmo(WeaponSlot.Primary, st.magazine, st.reserve);
            }
            // 권총 탄 (근접무기를 들고 넘어왔으면 권총이 없다)
            WeaponInstance sec = s.Weapons != null ? s.Weapons.GetSlot(WeaponSlot.Secondary) : null;
            if (st.pistol && sec != null && !sec.data.melee) s.Weapons.SetAmmo(WeaponSlot.Secondary, st.pistolMag, st.pistolReserve);
        }

        public static string TotalsSummary()
        {
            int t = Mathf.FloorToInt(TotalTime);
            return $"총 시간 {t / 60:00}:{t % 60:00}   좀비 {TotalCommonKills}   특수 감염자 {TotalSpecialKills}";
        }

        public static string Describe()
        {
            if (Carry.Count == 0) return "carry=none";
            var sb = new System.Text.StringBuilder($"cleared={ChaptersCleared} total=[{TotalsSummary()}] ");
            foreach (var kv in Carry)
            {
                SurvivorState st = kv.Value;
                sb.Append(st.dead ? $"[{kv.Key} dead] " :
                    $"[{kv.Key} hp={st.health:F0}+{st.tempHealth:F0} incap={st.incapacitated}({st.incapCount}) " +
                    $"{(st.primary != null ? $"{st.primary.name} {st.magazine}/{st.reserve}" : "-")} pistol={(st.pistol ? $"{st.pistolMag}/{st.pistolReserve}" : "-")} med={st.medkit} pills={st.pills} " +
                    $"gear={(st.armor != null ? st.armor.name : "-")}/{(st.backpack != null ? st.backpack.name : "-")}/{(st.belt != null ? st.belt.name : "-")} shield={st.shield:F0}] ");
            }
            return sb.ToString();
        }
    }
}
