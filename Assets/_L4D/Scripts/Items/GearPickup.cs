using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 장비 줍기 (방탄복·가방·벨트): E = 착용. 같은 슬롯에 끼던 장비가 있으면 맞바꿔 이 자리에 내려놓는다 (없으면 비어서 사라짐).
    // 놓인 장비 번호는 서버 쓰기 NetworkVariable(-1 = 비어 있음) → 모든 피어가 모양을 다시 만들고 숨긴다.
    // 디스폰하지 않으므로 클라이언트·중간 참가자 화면에도 맞게 남거나 사라진다 (ItemPickup 의 디스폰 버그를 피함).
    // 모형은 장비 종류·색으로 코드가 만드는 프리미티브 (조끼·가방·벨트)
    public class GearPickup : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Grab; // 손을 뻗어 집는다
        public GearData gear;
        [Tooltip("비어 있게 된 뒤 처음 장비가 다시 놓이는 시간 (초, 0 = 안 생김 — 데스매치 맵). 맞바꿔 내려놓은 장비가 있으면 그대로")]
        public float respawnTime;
        float _respawnAt = -1f;

        readonly NetworkVariable<sbyte> _gearIndex = new NetworkVariable<sbyte>(-1, Everyone, ServerWrite);
        // 놓인 방탄복에 남은 방어막 (< 0 = 가득 — 새 장비). 방어막은 자동으로 차지 않으므로 벗었다 다시 입어도 그대로
        readonly NetworkVariable<float> _shield = new NetworkVariable<float>(-1f, Everyone, ServerWrite);
        // 놓인 가방의 내용물 (ItemCatalog 압축 — 새 가방 = 비어 있음). 가방을 맞바꾸면 내용물도 그 가방과 함께 간다
        readonly NetworkVariable<ulong> _bag = new NetworkVariable<ulong>(0UL, Everyone, ServerWrite);
        // 놓인 무기 가방의 무기 칸 (총 + 남은 탄)
        readonly NetworkVariable<BagWeaponNet> _bagWeapon = new NetworkVariable<BagWeaponNet>(BagWeaponNet.Empty, Everyone, ServerWrite);

        Transform _visual;
        GearData _shown;
        Collider _trigger;
        static readonly Dictionary<Color, Material> Mats = new Dictionary<Color, Material>();

        // 지금 놓여 있는 장비 (오프라인/스폰 전엔 필드 값)
        public GearData Current => IsSpawned ? GameDatabase.I.GearAt(_gearIndex.Value) : gear;

        void Awake()
        {
            _trigger = GetComponent<Collider>();
            if (Auth && GameDatabase.I != null) _gearIndex.Value = (sbyte)GameDatabase.I.IndexOf(gear);
            Show(gear);
        }

        public override void OnNetworkSpawn()
        {
            _gearIndex.OnValueChanged += OnGearChanged;
            Show(Current);
        }

        public override void OnNetworkDespawn() => _gearIndex.OnValueChanged -= OnGearChanged;

        void OnGearChanged(sbyte previous, sbyte current) => Show(GameDatabase.I.GearAt(current));

        public override Vector3 FocusPoint => transform.position + Vector3.up * 0.1f;

        public override bool CanInteract(Interactor who)
        {
            GearData g = Current;
            if (!base.CanInteract(who) || g == null) return false;
            var inv = who.GetComponent<SurvivorInventory>();
            return inv != null && inv.Get(g.slot) != g;
        }

        public override string GetPrompt(Interactor who)
        {
            GearData g = Current;
            if (g == null) return "";
            var inv = who.GetComponent<SurvivorInventory>();
            GearData worn = inv != null ? inv.Get(g.slot) : null;
            string summary = g.slot == GearSlot.Armor && _shield.Value >= 0f
                ? $"방어막 {Mathf.CeilToInt(Mathf.Min(_shield.Value, g.shield))}/{g.shield:0} · 여분 탄창 +{g.extraMagazines}"
                : g.slot == GearSlot.Backpack ? BagSummary(g) : g.Summary;
            return worn != null ? $"{g.displayName} 착용 ({summary}) — {worn.displayName} 내려놓음" : $"{g.displayName} 착용 ({summary})";
        }

        // 가방 문구: 종류·용량 + 기억하는 내용물 (무기 칸의 총 먼저)
        string BagSummary(GearData g)
        {
            string weapon = g.HoldsWeapon ? SurvivorInventory.Describe(_bagWeapon.Value) : "";
            string items = _bag.Value != 0UL ? ItemCatalog.Describe(_bag.Value) : "";
            string contents = weapon.Length > 0 && items.Length > 0 ? weapon + " · " + items : weapon + items;
            return contents.Length > 0 ? $"{g.Summary} · {contents}" : g.Summary;
        }

        public override void Interact(Interactor who)
        {
            GearData g = Current;
            var inv = who.GetComponent<SurvivorInventory>();
            if (g == null || inv == null || inv.Get(g.slot) == g) return;
            ulong oldBag = inv.Bag;
            BagWeaponNet oldWeapon = inv.BagWeaponState;
            GearData old = inv.Equip(g, _shield.Value, out float oldShield);
            if (g.slot == GearSlot.Backpack) inv.ServerSetBag(_bag.Value, _bagWeapon.Value); // 주운 가방의 내용물 (무기 칸 포함)
            PickupSound(who, Sfx.Bank.pickupItem);
            _gearIndex.Value = (sbyte)GameDatabase.I.IndexOf(old);
            _shield.Value = old != null && old.slot == GearSlot.Armor ? oldShield : -1f; // 벗은 방탄복의 남은 방어막을 이 자리가 기억
            bool oldPack = old != null && old.slot == GearSlot.Backpack;
            _bag.Value = oldPack ? oldBag : 0UL;   // 내려놓은 가방의 내용물도
            _bagWeapon.Value = oldPack && old.HoldsWeapon ? oldWeapon : BagWeaponNet.Empty;
            if (!IsSpawned) Show(old);
            if (old == null && respawnTime > 0f) _respawnAt = Time.time + respawnTime;
        }

        // 서버: 빈 자리에 처음 장비를 다시 놓는다 (새것 — 방어막 가득)
        void Update()
        {
            if (_respawnAt < 0f || !Auth || Time.time < _respawnAt) return;
            _respawnAt = -1f;
            if (Current != null) return;
            _shield.Value = -1f;
            _bag.Value = 0UL;
            _bagWeapon.Value = BagWeaponNet.Empty;
            _gearIndex.Value = (sbyte)GameDatabase.I.IndexOf(gear);
            if (!IsSpawned) Show(gear);
        }

        // 서버: 처음 놓인 장비(새것)로 (맞바꿔 내려놓은 장비가 있어도)
        public override void ServerRestock()
        {
            if (!Auth || GameDatabase.I == null || Current == gear && _shield.Value < 0f && _bag.Value == 0UL && _bagWeapon.Value.IsEmpty) return;
            _respawnAt = -1f;
            _shield.Value = -1f;
            _bag.Value = 0UL;
            _bagWeapon.Value = BagWeaponNet.Empty;
            _gearIndex.Value = (sbyte)GameDatabase.I.IndexOf(gear);
            if (!IsSpawned) Show(gear);
        }

        // ---------------- 모형 ----------------

        void Show(GearData g)
        {
            if (g == _shown && (_visual != null || g == null)) return;
            _shown = g;
            if (_visual != null) Destroy(_visual.gameObject);
            _visual = null;
            if (_trigger != null) _trigger.enabled = g != null;
            if (g != null)
            {
                _visual = BuildVisual(g, transform);
                name = "Gear_" + g.name;
            }
            InteractHighlight.Invalidate(this);
        }

        public static Transform BuildVisual(GearData g, Transform parent)
        {
            var root = new GameObject("Visual").transform;
            root.SetParent(parent, false);
            Material main = Mat(g.color), dark = Mat(g.color * 0.55f), strap = Mat(new Color(0.08f, 0.08f, 0.08f));
            switch (g.slot)
            {
                case GearSlot.Armor:
                {
                    // 바닥에 눕힌 조끼: 몸판 + 판(방어막이 클수록 두꺼움) + 어깨끈 + 탄창 주머니(여분 탄창 수)
                    float plate = Mathf.Lerp(0.02f, 0.07f, Mathf.InverseLerp(0f, 90f, g.shield));
                    Part(root, PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), new Vector3(0.42f, 0.08f, 0.5f), main);
                    if (g.shield > 0f) Part(root, PrimitiveType.Cube, new Vector3(0f, 0.08f + plate * 0.5f, 0.02f), new Vector3(0.3f, plate, 0.34f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(-0.13f, 0.09f, 0.27f), new Vector3(0.07f, 0.03f, 0.14f), strap);
                    Part(root, PrimitiveType.Cube, new Vector3(0.13f, 0.09f, 0.27f), new Vector3(0.07f, 0.03f, 0.14f), strap);
                    int pouches = Mathf.Clamp(g.extraMagazines, 0, 5);
                    for (int i = 0; i < pouches; i++)
                    {
                        float x = (i - (pouches - 1) * 0.5f) * 0.075f;
                        Part(root, PrimitiveType.Cube, new Vector3(x, 0.11f + plate, -0.17f), new Vector3(0.06f, 0.05f, 0.09f), dark);
                    }
                    break;
                }
                case GearSlot.Backpack when g.bagKind == BagKind.Weapon:
                    // 무기 가방: 바닥에 눕힌 긴 총 가방 (길이 = 로컬 z — 테이블을 가로질러 놓인다) + 지퍼 줄 + 손잡이 + 앞 주머니 + 어깨끈
                    Part(root, PrimitiveType.Cube, new Vector3(0f, 0.06f, 0f), new Vector3(0.3f, 0.12f, 0.92f), main);
                    Part(root, PrimitiveType.Cube, new Vector3(0f, 0.121f, 0f), new Vector3(0.012f, 0.004f, 0.88f), strap);
                    Part(root, PrimitiveType.Cube, new Vector3(0.06f, 0.15f, 0f), new Vector3(0.035f, 0.05f, 0.16f), strap);
                    Part(root, PrimitiveType.Cube, new Vector3(-0.09f, 0.13f, 0.18f), new Vector3(0.12f, 0.035f, 0.26f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(-0.09f, 0.13f, -0.2f), new Vector3(0.12f, 0.035f, 0.2f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(0.155f, 0.07f, 0f), new Vector3(0.02f, 0.03f, 0.7f), strap);
                    break;
                case GearSlot.Backpack:
                    // 세운 가방: 몸통 + 덮개 + 옆 주머니 + 어깨끈
                    Part(root, PrimitiveType.Cube, new Vector3(0f, 0.21f, 0f), new Vector3(0.32f, 0.42f, 0.2f), main);
                    Part(root, PrimitiveType.Cube, new Vector3(0f, 0.4f, 0.02f), new Vector3(0.33f, 0.07f, 0.22f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(-0.19f, 0.15f, 0f), new Vector3(0.06f, 0.18f, 0.14f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(0.19f, 0.15f, 0f), new Vector3(0.06f, 0.18f, 0.14f), dark);
                    Part(root, PrimitiveType.Cube, new Vector3(-0.08f, 0.24f, -0.11f), new Vector3(0.05f, 0.34f, 0.02f), strap);
                    Part(root, PrimitiveType.Cube, new Vector3(0.08f, 0.24f, -0.11f), new Vector3(0.05f, 0.34f, 0.02f), strap);
                    break;
                default:
                {
                    // 바닥에 둥글게 놓인 벨트 + 버클 + 능력별 부착물 (권총집 / 탄창 주머니)
                    const int n = 14;
                    for (int i = 0; i < n; i++)
                    {
                        float a = i * Mathf.PI * 2f / n;
                        var p = new Vector3(Mathf.Sin(a) * 0.18f, 0.02f, Mathf.Cos(a) * 0.18f);
                        Part(root, PrimitiveType.Cube, p, new Vector3(0.085f, 0.04f, 0.02f), main, Quaternion.Euler(0f, a * Mathf.Rad2Deg + 90f, 0f));
                    }
                    Part(root, PrimitiveType.Cube, new Vector3(0f, 0.025f, 0.18f), new Vector3(0.06f, 0.05f, 0.025f), Mat(new Color(0.7f, 0.68f, 0.6f)));
                    if (g.ability == BeltAbility.DownedPistol)
                    {
                        Part(root, PrimitiveType.Cube, new Vector3(0.2f, 0.05f, -0.04f), new Vector3(0.05f, 0.08f, 0.17f), dark);
                        Part(root, PrimitiveType.Cube, new Vector3(0.2f, 0.11f, -0.1f), new Vector3(0.035f, 0.07f, 0.04f), strap);
                    }
                    else
                    {
                        for (int i = 0; i < 3; i++)
                            Part(root, PrimitiveType.Cube, new Vector3(-0.2f, 0.05f, -0.07f + i * 0.07f), new Vector3(0.05f, 0.09f, 0.06f), dark);
                    }
                    break;
                }
            }
            return root;
        }

        static void Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material m, Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = m;
        }

        static Material Mat(Color c)
        {
            c.a = 1f;
            if (Mats.TryGetValue(c, out Material m) && m != null) return m;
            Material baseMat = GameDatabase.I != null ? GameDatabase.I.gearMaterial : null;
            m = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.name = "Gear_" + ColorUtility.ToHtmlStringRGB(c);
            m.hideFlags = HideFlags.DontSave;
            m.SetColor("_BaseColor", c);
            Mats[c] = m;
            return m;
        }
    }
}
