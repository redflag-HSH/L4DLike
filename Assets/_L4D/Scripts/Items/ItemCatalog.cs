using UnityEngine;

namespace L4D
{
    // 가방 종류 (GearData.bagKind): 다목적 = 전부 · 의료품 = 구급상자·진통제 · 탄약 = 투척물 (+ 추후 특수탄약·탄약 보급)
    //   무기 (2026-12-01) = 주무기 한 정을 따로 담는 무기 칸 + 나머지는 탄약 가방과 같은 물건 (SurvivorInventory.BagWeapon)
    public enum BagKind : byte { General, Medical, Ammo, Weapon }

    // 아이템 분류: 가방 종류가 받는지 정한다 (Ammo = 추후 특수탄약·탄약 보급 아이템 자리)
    public enum ItemCategory : byte { Medical, Throwable, Ammo }

    // 소지품 아이템 목록 (2026-12-01 가방 인벤토리): 코드·이름·무게·분류·설명. 코드 = 네트워크·이월 번호 — 바꾸지 말 것
    //   1 구급상자 · 2 진통제 · 10 + ThrowableType (11 수류탄 · 12 연막탄 · 13 화염병 · 14 파이프 폭탄 · 15 담즙병). 0 = 없음
    // 가방 내용물 = ulong 하나에 종류별 개수 4비트씩 (All 순서, 종류당 최대 15) — SurvivorInventory 가 복제, GearPickup 이 내려놓은 가방의 내용물로 기억
    public static class ItemCatalog
    {
        public const byte None = 0, Medkit = 1, Pills = 2, ThrowBase = 10;
        public static readonly byte[] All = { Medkit, Pills, 11, 12, 13, 14, 15 };
        public const int MaxPerKind = 15;

        public static byte Code(ItemType type, ThrowableType throwable = ThrowableType.None) => type switch
        {
            ItemType.Medkit => Medkit,
            ItemType.Pills => Pills,
            ItemType.Throwable => Throwables.IsItem(throwable) ? (byte)(ThrowBase + (byte)throwable) : None,
            _ => None,
        };

        public static ItemType TypeOf(byte code) => code == Medkit ? ItemType.Medkit : code == Pills ? ItemType.Pills : code > ThrowBase && code <= ThrowBase + (byte)ThrowableType.Bile ? ItemType.Throwable : ItemType.None;
        public static ThrowableType ThrowableOf(byte code) => TypeOf(code) == ItemType.Throwable ? (ThrowableType)(code - ThrowBase) : ThrowableType.None;
        public static bool Valid(byte code) => TypeOf(code) != ItemType.None;

        public static string Name(byte code) => code == Medkit ? "구급상자" : code == Pills ? "진통제" : Throwables.Name(ThrowableOf(code));

        // 무게 (kg)
        public static float Weight(byte code) => code switch
        {
            Medkit => 1.2f,
            Pills => 0.3f,
            11 => 0.5f,   // 수류탄
            12 => 0.5f,   // 연막탄
            13 => 0.8f,   // 화염병
            14 => 0.6f,   // 파이프 폭탄
            15 => 0.6f,   // 담즙병
            _ => 0f,
        };

        public static ItemCategory Category(byte code) => TypeOf(code) == ItemType.Throwable ? ItemCategory.Throwable : ItemCategory.Medical;

        public static string CategoryName(ItemCategory c) => c == ItemCategory.Medical ? "의료품" : c == ItemCategory.Throwable ? "투척물" : "탄약";

        // 단축키 칸 (3 투척물 · 4 구급상자 · 5 진통제)
        public static int SlotKey(byte code) => TypeOf(code) switch { ItemType.Throwable => 3, ItemType.Medkit => 4, ItemType.Pills => 5, _ => 0 };

        public static string Desc(byte code) => code switch
        {
            Medkit => "5초 동안 써서 잃은 체력의 80% 회복 · 흑백 해제. 팀원에게도",
            Pills => "임시 체력 +50 (서서히 줄어듦). 팀원에게 건넬 수 있다",
            11 => "신관 3초 뒤 반경 7m 폭발",
            12 => "20초 동안 시야를 막는 연막 (AI 도 못 본다)",
            13 => "깨지면 바닥에 15초 동안 불",
            14 => "삐삐 소리로 좀비를 끌어모은 뒤 폭발",
            15 => "맞은 좀비를 다른 좀비가 공격한다",
            _ => "",
        };

        // 아이콘 (색 + 한 글자)
        public static Color IconColor(byte code) => code switch
        {
            Medkit => new Color(0.8f, 0.16f, 0.14f),
            Pills => new Color(0.95f, 0.6f, 0.15f),
            11 => new Color(0.36f, 0.42f, 0.24f),
            12 => new Color(0.55f, 0.58f, 0.6f),
            13 => new Color(0.85f, 0.45f, 0.12f),
            14 => new Color(0.45f, 0.45f, 0.48f),
            15 => new Color(0.45f, 0.62f, 0.2f),
            _ => Color.gray,
        };
        public static string IconLetter(byte code) => code == Medkit ? "+" : code == Pills ? "P" : Throwables.Short(ThrowableOf(code));

        public static string KindName(BagKind k) => k switch
        {
            BagKind.General => "다목적",
            BagKind.Medical => "의료품 전용",
            BagKind.Weapon => "주무기 1정 + 탄약·투척물",
            _ => "탄약·투척물 전용",
        };

        // 무기 가방은 무기 칸 말고는 탄약 가방과 같은 물건을 받는다
        public static bool Accepts(BagKind kind, byte code)
        {
            if (!Valid(code)) return false;
            ItemCategory c = Category(code);
            return kind == BagKind.General || (kind == BagKind.Medical && c == ItemCategory.Medical)
                   || ((kind == BagKind.Ammo || kind == BagKind.Weapon) && (c == ItemCategory.Throwable || c == ItemCategory.Ammo));
        }

        // ---------------- 가방 내용물 (ulong: 종류별 개수 4비트) ----------------

        public static int Index(byte code) => System.Array.IndexOf(All, code);

        public static int Count(ulong bag, byte code)
        {
            int i = Index(code);
            return i < 0 ? 0 : (int)((bag >> (i * 4)) & 0xF);
        }

        public static ulong With(ulong bag, byte code, int delta)
        {
            int i = Index(code);
            if (i < 0) return bag;
            int n = Mathf.Clamp(Count(bag, code) + delta, 0, MaxPerKind);
            return (bag & ~(0xFUL << (i * 4))) | ((ulong)n << (i * 4));
        }

        public static float Weight(ulong bag)
        {
            float w = 0f;
            foreach (byte c in All) w += Count(bag, c) * Weight(c);
            return w;
        }

        public static int Total(ulong bag)
        {
            int n = 0;
            foreach (byte c in All) n += Count(bag, c);
            return n;
        }

        public static string Describe(ulong bag)
        {
            var sb = new System.Text.StringBuilder();
            foreach (byte c in All)
            {
                int n = Count(bag, c);
                if (n > 0) sb.Append(sb.Length > 0 ? " · " : "").Append(Name(c)).Append(n > 1 ? $"×{n}" : "");
            }
            return sb.Length > 0 ? sb.ToString() : "비어 있음";
        }
    }
}
