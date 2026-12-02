using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 생존자 인벤토리: 방탄복·가방·벨트 슬롯 하나씩 (서버 권한, 상태는 NetworkVariable 로 복제).
    //   방탄복 = 방어막(체력보다 먼저 피해를 받는다, 자동으로 다시 차지 않음) + 주무기 여분탄(탄창 n개분 예비탄 최대치 추가)
    //   벨트 = 특수 행동 (BeltAbility: 다운·끌려갈 때 권총 / 재장전 때 남은 탄 보존)
    //   가방 = 소지품 인벤토리 (2026-12-01): 종류(다목적·의료품·탄약)마다 받는 아이템이 다르고 무게(GearData.capacity)로 제한.
    //          내용물 = ulong 하나(종류별 개수 4비트, ItemCatalog) 서버 쓰기 NV. 단축키 칸(SurvivorItems)과 주고받기·떨어뜨리기는 소유자 → 서버 RPC.
    //          가방을 내려놓으면 내용물은 그 가방(GearPickup)이 기억한다
    //          무기 가방 = 주무기 한 정을 남은 탄째 담는 무기 칸(BagWeaponNet, 서버 쓰기 NV) — 넣기·꺼내기·맞바꾸기·떨어뜨리기는 소유자 → 서버 RPC,
    //          무기를 주울 때 무기 칸이 비어 있으면 원래 들던 주무기가 바닥 대신 가방으로 (WeaponPickup)
    // 방어막은 줄어들기만 한다 (2026-10-07 사용자 요청으로 자동 충전 제거). 내려놓은 방탄복은 남은 방어막을 줍기 자리가 기억한다(GearPickup)
    public partial class SurvivorInventory : NetBehaviour // 락픽 = SurvivorInventory.Lockpick.cs
    {
        readonly NetworkVariable<GearNet> _gear = new NetworkVariable<GearNet>(GearNet.Empty, Everyone, ServerWrite);
        readonly NetworkVariable<float> _shield = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<ulong> _bag = new NetworkVariable<ulong>(0UL, Everyone, ServerWrite);
        readonly NetworkVariable<BagWeaponNet> _bagWeapon = new NetworkVariable<BagWeaponNet>(BagWeaponNet.Empty, Everyone, ServerWrite);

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

        // ---------------- 가방 ----------------

        public ulong Bag => _bag.Value;
        public float BagCapacity => Backpack != null ? Mathf.Max(0f, Backpack.capacity) : 0f;
        public float BagWeight => ItemCatalog.Weight(Bag);

        // 이 아이템을 가방에 더 넣을 수 있나 (종류·무게·종류당 개수) → 안 되면 이유
        public bool CanStore(byte code) => StoreBlock(code, Bag) == null;

        public string StoreBlock(byte code, ulong bag)
        {
            GearData b = Backpack;
            if (b == null) return "가방이 없다";
            if (!ItemCatalog.Valid(code)) return "넣을 수 없는 물건";
            if (!ItemCatalog.Accepts(b.bagKind, code)) return $"{b.displayName}에는 {ItemCatalog.Name(code)}을(를) 넣을 수 없다 ({ItemCatalog.KindName(b.bagKind)})";
            if (ItemCatalog.Count(bag, code) >= ItemCatalog.MaxPerKind) return "같은 물건은 15개까지";
            if (ItemCatalog.Weight(bag) + ItemCatalog.Weight(code) > b.capacity + 1e-4f) return $"가방이 무겁다 ({ItemCatalog.Weight(bag):0.0}/{b.capacity:0.#}kg)";
            return null;
        }

        // ---------------- 무기 가방의 무기 칸 ----------------

        public bool HasWeaponSlot => Backpack != null && Backpack.HoldsWeapon;
        public BagWeaponNet BagWeaponState => _bagWeapon.Value;
        public WeaponData BagWeapon => Db != null && !_bagWeapon.Value.IsEmpty ? Db.WeaponAt(_bagWeapon.Value.weapon) : null;
        public int BagWeaponMag => _bagWeapon.Value.magazine;
        public int BagWeaponReserve => _bagWeapon.Value.reserve;

        public static BagWeaponNet Pack(WeaponData d, int magazine, int reserve) =>
            d == null || Db == null ? BagWeaponNet.Empty
                : new BagWeaponNet { weapon = (sbyte)Db.IndexOf(d), magazine = (short)Mathf.Clamp(magazine, 0, short.MaxValue), reserve = (short)Mathf.Clamp(reserve, 0, short.MaxValue) };

        public static string Describe(BagWeaponNet w)
        {
            WeaponData d = Db != null && !w.IsEmpty ? Db.WeaponAt(w.weapon) : null;
            return d == null ? "" : d.melee || d.infiniteReserve ? d.displayName : $"{d.displayName} (탄 {w.magazine}/{w.reserve})";
        }

        public override void OnNetworkSpawn()
        {
            _gear.OnValueChanged += OnGearChanged;
            _bag.OnValueChanged += OnBagChanged;
            _bagWeapon.OnValueChanged += OnBagWeaponChanged;
        }

        public override void OnNetworkDespawn()
        {
            _gear.OnValueChanged -= OnGearChanged;
            _bag.OnValueChanged -= OnBagChanged;
            _bagWeapon.OnValueChanged -= OnBagWeaponChanged;
        }

        void OnBagWeaponChanged(BagWeaponNet previous, BagWeaponNet current)
        {
            if (!IsServer) Changed?.Invoke();
        }

        void OnGearChanged(GearNet previous, GearNet current)
        {
            if (!IsServer) Changed?.Invoke();
        }

        void OnBagChanged(ulong previous, ulong current)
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
        public void ApplyCarried(GearData armor, GearData backpack, GearData belt, float shield, ulong bag = 0UL, BagWeaponNet? bagWeapon = null)
        {
            if (!Auth || Db == null) return;
            _gear.Value = new GearNet { armor = (sbyte)Db.IndexOf(armor), backpack = (sbyte)Db.IndexOf(backpack), belt = (sbyte)Db.IndexOf(belt) };
            _shield.Value = armor != null ? Mathf.Clamp(shield, 0f, armor.shield) : 0f;
            _bag.Value = backpack != null ? bag : 0UL;
            _bagWeapon.Value = backpack != null && backpack.HoldsWeapon && bagWeapon.HasValue ? bagWeapon.Value : BagWeaponNet.Empty;
            Changed?.Invoke();
        }

        public void Clear()
        {
            if (!Auth) return;
            _gear.Value = GearNet.Empty;
            _shield.Value = 0f;
            _bag.Value = 0UL;
            _bagWeapon.Value = BagWeaponNet.Empty;
            Changed?.Invoke();
        }

        // 가방 내용물을 통째로 (가방을 맞바꿀 때 — 그 가방이 기억하던 내용물·무기 칸). 서버
        public void ServerSetBag(ulong bag, BagWeaponNet weapon)
        {
            if (!Auth) return;
            _bag.Value = Backpack != null ? bag : 0UL;
            _bagWeapon.Value = HasWeaponSlot ? weapon : BagWeaponNet.Empty;
            Changed?.Invoke();
        }

        // 무기를 주울 때 바뀌는 주무기를 무기 칸에 (비어 있을 때만) → 넣었나. nowHeld = 방금 쥐어 준 무기. 서버 (WeaponPickup)
        public bool ServerStoreWeapon(WeaponData d, int magazine, int reserve, WeaponData nowHeld)
        {
            if (!Auth || d == null || d.slot != WeaponSlot.Primary || !HasWeaponSlot || BagWeapon != null) return false;
            _bagWeapon.Value = Pack(d, magazine, reserve);
            ExpectPrimary(nowHeld);
            Changed?.Invoke();
            return true;
        }

        // 무기를 주울 때 무기 칸으로 들어갈 수 있나 (줍기 문구 — 각 피어가 복제된 값으로)
        public bool WouldStoreWeapon(WeaponData replaced) => replaced != null && replaced.slot == WeaponSlot.Primary && HasWeaponSlot && BagWeapon == null;

        public bool ServerStore(byte code)
        {
            if (!Auth || !CanStore(code)) return false;
            _bag.Value = ItemCatalog.With(Bag, code, 1);
            Changed?.Invoke();
            return true;
        }

        public bool ServerTake(byte code)
        {
            if (!Auth || ItemCatalog.Count(Bag, code) <= 0) return false;
            _bag.Value = ItemCatalog.With(Bag, code, -1);
            Changed?.Invoke();
            return true;
        }

        // ---------------- 가방 ↔ 단축키 칸 · 떨어뜨리기 (소유자가 부름 → 서버) ----------------
        // 실패 이유는 소유자 화면(InventoryView)이 복제된 상태로 먼저 걸러 보여 주고, 서버는 조용히 거절한다

        SurvivorItems Items => GetComponent<SurvivorItems>();

        // 가방 → 단축키 칸 (칸이 비었으면 옮김, 차 있으면 맞바꿈 — 칸의 아이템이 가방으로)
        public void BagToSlot(byte code) { if (Auth) BagToSlotServer(code); else if (Owner && IsSpawned) BagToSlotRpc(code); }
        // 단축키 칸 → 가방
        public void SlotToBag(ItemType type) { if (Auth) SlotToBagServer(type); else if (Owner && IsSpawned) SlotToBagRpc((byte)type); }
        // 가방에서 떨어뜨림 / 단축키 칸에서 떨어뜨림
        public void DropFromBag(byte code) { if (Auth) DropFromBagServer(code); else if (Owner && IsSpawned) DropFromBagRpc(code); }
        public void DropFromSlot(ItemType type) { if (Auth) DropFromSlotServer(type); else if (Owner && IsSpawned) DropFromSlotRpc((byte)type); }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] void BagToSlotRpc(byte code) => BagToSlotServer(code);
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] void SlotToBagRpc(byte type) => SlotToBagServer((ItemType)type);
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] void DropFromBagRpc(byte code) => DropFromBagServer(code);
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] void DropFromSlotRpc(byte type) => DropFromSlotServer((ItemType)type);

        // 가방 → 칸이 되는지 (안 되면 이유) — 소유자 화면과 서버가 같은 규칙
        public string SwapBlock(byte code)
        {
            SurvivorItems items = Items;
            if (items == null || ItemCatalog.Count(Bag, code) <= 0) return "없는 물건";
            ItemType t = ItemCatalog.TypeOf(code);
            if (items.IsUsing) return "쓰는 중에는 바꿀 수 없다";
            byte cur = items.SlotCode(t);
            if (cur == code) return $"단축키 {ItemCatalog.SlotKey(code)}에 이미 {ItemCatalog.Name(code)}이(가) 있다";
            if (cur == ItemCatalog.None) return null;
            return StoreBlock(cur, ItemCatalog.With(Bag, code, -1));
        }

        void BagToSlotServer(byte code)
        {
            SurvivorItems items = Items;
            if (items == null || SwapBlock(code) != null) return;
            ItemType t = ItemCatalog.TypeOf(code);
            byte cur = items.SlotCode(t);
            if (cur != ItemCatalog.None && !items.ServerRemove(t)) return;
            ulong bag = ItemCatalog.With(Bag, code, -1);
            if (cur != ItemCatalog.None) bag = ItemCatalog.With(bag, cur, 1);
            _bag.Value = bag;
            items.ServerPut(code);
            Changed?.Invoke();
            if (Sfx.Bank != null) NetFx.SoundAttached(Sfx.Bank.pickupItem, this, Vector3.up * 1.1f, 0.7f);
        }

        public string SlotToBagBlock(ItemType type)
        {
            SurvivorItems items = Items;
            byte code = items != null ? items.SlotCode(type) : ItemCatalog.None;
            if (code == ItemCatalog.None) return "비어 있다";
            if (items.IsUsing && items.Equipped == type) return "쓰는 중";
            return StoreBlock(code, Bag);
        }

        void SlotToBagServer(ItemType type)
        {
            SurvivorItems items = Items;
            if (items == null || SlotToBagBlock(type) != null) return;
            byte code = items.SlotCode(type);
            if (!items.ServerRemove(type)) return;
            _bag.Value = ItemCatalog.With(Bag, code, 1);
            Changed?.Invoke();
            if (Sfx.Bank != null) NetFx.SoundAttached(Sfx.Bank.pickupItem, this, Vector3.up * 1.1f, 0.7f);
        }

        void DropFromBagServer(byte code)
        {
            if (!ServerTake(code)) return;
            DropAtFeet(code);
        }

        void DropFromSlotServer(ItemType type)
        {
            SurvivorItems items = Items;
            byte code = items != null ? items.SlotCode(type) : ItemCatalog.None;
            if (code == ItemCatalog.None || !items.ServerRemove(type)) return;
            DropAtFeet(code);
        }

        // ---------------- 무기 칸 (소유자가 부름 → 서버) ----------------
        // 넣기 = 지금 든 주무기를 무기 칸으로 (주무기 슬롯이 빔) · 꺼내기 = 무기 칸의 총을 주무기로 (주무기가 있으면 그 총이 무기 칸으로 — 맞바꾸기)
        // 떨어뜨리기 = 무기 칸의 총을 남은 탄째 바닥에. 총은 남은 탄을 그대로 기억한다 (WeaponHandler.GiveExact)

        WeaponHandler Weapons => GetComponent<WeaponHandler>();

        // 원격 플레이어의 무기 상태는 소유자가 쓴 NV 로 서버에 늦게 온다 → 방금 바꾼 뒤 서버가 보는 주무기가 기대한 것과 같아질 때까지(최대 2초)
        // 다음 조작을 받지 않는다 (옛 상태로 또 맞바꾸면 총이 둘이 되는 것을 막음)
        sbyte _expectPrimary;
        float _expectUntil = -1f;

        void ExpectPrimary(WeaponData d)
        {
            _expectPrimary = (sbyte)(d != null && Db != null ? Db.IndexOf(d) : -1);
            _expectUntil = Time.time + 2f;
        }

        // 서버: 주무기가 방금 바뀜 (무기 줍기) / 그 변화가 아직 서버에 안 왔나
        public void NotePrimary(WeaponData d) { if (Auth) ExpectPrimary(d); }
        public bool WeaponPending => Auth && WeaponBusy();

        bool WeaponBusy()
        {
            if (Time.time >= _expectUntil) return false;
            WeaponInstance p = Weapons != null ? Weapons.GetSlot(WeaponSlot.Primary) : null;
            sbyte now = (sbyte)(p != null && Db != null ? Db.IndexOf(p.data) : -1);
            if (now == _expectPrimary) _expectUntil = -1f;
            return now != _expectPrimary;
        }

        string WeaponStateBlock()
        {
            if (!HasWeaponSlot) return "무기 가방이 없다";
            SurvivorHealth h = GetComponent<SurvivorHealth>();
            if (h != null && (h.IsDead || h.IsIncapacitated || h.IsPinned)) return "지금은 무기를 바꿀 수 없다";
            WeaponHandler w = Weapons;
            if (w == null) return "무기가 없다";
            if (w.Mounted) return "거치 무기를 잡은 동안은 바꿀 수 없다";
            return null;
        }

        // 지금 든 주무기를 무기 칸으로 넣을 수 있나 (안 되면 이유) — 소유자 화면과 서버가 같은 규칙
        public string StoreWeaponBlock()
        {
            string b = WeaponStateBlock();
            if (b != null) return b;
            if (BagWeapon != null) return "무기 칸이 차 있다";
            if (Weapons.GetSlot(WeaponSlot.Primary) == null) return "넣을 주무기가 없다";
            return null;
        }

        // 무기 칸의 총을 꺼낼 수 있나 (주무기가 있으면 맞바꿈)
        public string TakeWeaponBlock()
        {
            string b = WeaponStateBlock();
            if (b != null) return b;
            return BagWeapon == null ? "무기 칸이 비어 있다" : null;
        }

        // 원격 플레이어는 지금 든 주무기의 탄을 같이 보낸다 — 서버가 보는 탄(소유자가 쓴 NV)은 왕복 한 번 늦다 (협동: 클라이언트 값을 믿는다)
        public void StoreWeapon() { if (Auth) StoreWeaponServer(OwnPrimary()); else if (Owner && IsSpawned) StoreWeaponRpc(OwnPrimary()); }
        public void TakeWeapon() { if (Auth) TakeWeaponServer(OwnPrimary()); else if (Owner && IsSpawned) TakeWeaponRpc(OwnPrimary()); }
        public void DropBagWeapon() { if (Auth) DropBagWeaponServer(); else if (Owner && IsSpawned) DropBagWeaponRpc(); }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] void StoreWeaponRpc(BagWeaponNet held) => StoreWeaponServer(held);
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] void TakeWeaponRpc(BagWeaponNet held) => TakeWeaponServer(held);
        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)] void DropBagWeaponRpc() => DropBagWeaponServer();

        BagWeaponNet OwnPrimary()
        {
            WeaponInstance p = Weapons != null ? Weapons.GetSlot(WeaponSlot.Primary) : null;
            return p != null ? Pack(p.data, p.magazine, p.reserve) : BagWeaponNet.Empty;
        }

        // 서버가 보는 주무기 (소유자가 같은 총이라고 알려 오면 그 탄으로)
        BagWeaponNet HeldPrimary(BagWeaponNet reported)
        {
            WeaponInstance p = Weapons != null ? Weapons.GetSlot(WeaponSlot.Primary) : null;
            if (p == null) return BagWeaponNet.Empty;
            if (reported.IsEmpty || Db == null || reported.weapon != Db.IndexOf(p.data)) return Pack(p.data, p.magazine, p.reserve);
            return Pack(p.data, Mathf.Min(reported.magazine, p.data.magazineSize), reported.reserve);
        }

        void StoreWeaponServer(BagWeaponNet reported)
        {
            if (StoreWeaponBlock() != null || WeaponBusy()) return;
            WeaponHandler w = Weapons;
            _bagWeapon.Value = HeldPrimary(reported);
            w.RemoveSlot(WeaponSlot.Primary);
            ExpectPrimary(null);
            Changed?.Invoke();
            WeaponSound();
        }

        void TakeWeaponServer(BagWeaponNet reported)
        {
            if (TakeWeaponBlock() != null || WeaponBusy()) return;
            WeaponHandler w = Weapons;
            WeaponData d = BagWeapon;
            int mag = BagWeaponMag, reserve = BagWeaponReserve;
            _bagWeapon.Value = HeldPrimary(reported);   // 주무기가 있으면 맞바꿈, 없으면 빔
            w.GiveExact(d, mag, reserve);
            ExpectPrimary(d);
            Changed?.Invoke();
            WeaponSound();
        }

        void DropBagWeaponServer()
        {
            WeaponData d = BagWeapon;
            if (d == null) return;
            int mag = BagWeaponMag, reserve = BagWeaponReserve;
            _bagWeapon.Value = BagWeaponNet.Empty;
            Changed?.Invoke();
            Vector3 pos = transform.position + transform.forward * 0.7f + Vector3.up * 0.3f;
            WeaponPickup.SpawnDropped(d, pos, transform.rotation, mag, reserve);
        }

        void WeaponSound()
        {
            if (Sfx.Bank != null) NetFx.SoundAttached(Sfx.Bank.pickupWeapon, this, Vector3.up * 1.1f, 0.6f);
        }

        // 인벤토리 화면을 열고 닫는 지퍼 소리: 내 화면은 가깝게(local), 다른 피어에겐 이 캐릭터 자리에서 (소유자 → 모두)
        public void PlayZip(bool open)
        {
            PlayZipHere(open, true);
            if (IsSpawned && Owner) ZipRpc(open);
        }

        [Rpc(SendTo.NotMe, InvokePermission = RpcInvokePermission.Owner)]
        void ZipRpc(bool open) => PlayZipHere(open, false);

        void PlayZipHere(bool open, bool local)
        {
            SoundDef def = Sfx.Bank == null ? null : open ? Sfx.Bank.inventoryOpen : Sfx.Bank.inventoryClose;
            if (def != null) Sfx.Play(def, transform.position + Vector3.up * 1.1f, 1f, 1f, local);
        }

        // 몸 앞 바닥에 (여러 개 떨어뜨려도 겹치지 않게 조금씩 흩뜨림)
        void DropAtFeet(byte code)
        {
            Vector3 fwd = transform.forward;
            Vector3 side = Vector3.Cross(Vector3.up, fwd);
            Vector3 pos = transform.position + fwd * 0.65f + side * UnityEngine.Random.Range(-0.25f, 0.25f) + Vector3.up * 0.4f;
            ItemPickup.SpawnDropped(code, pos, Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f));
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
            string weapon = HasWeaponSlot ? $" weapon=[{(BagWeapon != null ? Describe(_bagWeapon.Value) : "비어 있음")}]" : "";
            return $"armor={N(Armor)} backpack={N(Backpack)} belt={N(Belt)} shield={Shield:F0}/{MaxShield:F0} extraMags={ExtraMagazines} bag=[{ItemCatalog.Describe(Bag)}] {BagWeight:0.0}/{BagCapacity:0.#}kg{weapon}";
        }
    }
}
