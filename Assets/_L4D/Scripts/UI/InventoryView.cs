using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace L4D
{
    // 인벤토리 화면 (2026-12-01 사용자 스케치): Tab 으로 비네트와 함께 켜고 끈다 (게임 씬 — 전진 기지의 Tab 은 로비 메뉴).
    //   착용 장비 자리에서 지시선이 나와 설명이 붙는다: 방탄복 = 가슴 · 벨트 = 골반 (왼쪽 상자), 가방 = 등 → 오른쪽 가방 창.
    //   가방 창: 이름·종류·무게 막대 + 스크롤 목록(아이템 한 줄씩) + 단축키 칸 3·4·5.
    //     목록 좌클릭 = 단축키 칸으로 (칸이 차 있으면 맞바꿈 — 칸의 아이템이 가방으로) · 우클릭 = 바닥에 떨어뜨리기
    //     단축키 칸 좌클릭 = 가방에 넣기 · 우클릭 = 떨어뜨리기. 안 되는 이유(종류·무게·쓰는 중)는 창 아래에 잠깐
    //   열린 동안 커서가 풀려 마우스 시점·사격은 멈추고, 이동(WASD)·E 는 그대로. 조작은 SurvivorInventory (소유자 → 서버 RPC)
    // HUD 가 만들고 HUD.LateUpdate 에서 갱신한다 (MonoBehaviour 아님). 각 피어 로컬 — 내 생존자만
    public class InventoryView
    {
        public static bool IsOpen { get; private set; }
        static int _closedFrame = -10;
        // Esc 로 닫은 프레임엔 ESC 메뉴가 열리지 않게
        public static bool BlocksEscape => IsOpen || Time.frameCount == _closedFrame;
        // 열림 정도 0~1 (ScreenEffects 비네트)
        public static float Amount { get; private set; }

        class Callout
        {
            public RectTransform box;
            public Image accent, line, dot;
            public Text title, body, desc;
            public Vector2 pos, vel;
        }

        class Row
        {
            public RectTransform rt;
            public Image bg;
            public InventoryClick click;
            public byte code;
        }

        class SlotBox
        {
            public ItemType type;
            public int key;
            public Image bg, icon;
            public InventoryClick click;
            public Text name, letter;
        }

        const float PanelW = 400f, PanelH = 500f, RowH = 46f, ListTop = 84f, ListH = 268f, WeaponH = 62f;
        static readonly Color BoxColor = new Color(0.03f, 0.04f, 0.05f, 0.78f);
        static readonly Color RowColor = new Color(0.12f, 0.13f, 0.15f, 0.92f), RowHover = new Color(0.24f, 0.26f, 0.29f, 0.95f);
        static readonly Color LineColor = new Color(1f, 1f, 1f, 0.75f);
        static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);

        readonly HUD _hud;
        readonly Canvas _canvas;
        readonly RectTransform _root;
        readonly CanvasGroup _group;
        readonly Callout _armor, _belt;
        readonly RectTransform _bag;
        readonly Image _bagLine, _bagDot, _bagAccent, _weightFill;
        readonly Text _bagTitle, _bagKind, _bagWeight, _empty, _msg;
        readonly RectTransform _content, _viewport;
        readonly ScrollRect _scroll;
        // 무기 가방의 무기 칸 (목록 위)
        readonly Image _weaponBg;
        readonly InventoryClick _weaponClick;
        readonly Text _weaponName, _weaponAmmo, _weaponHint;
        readonly List<Row> _rows = new List<Row>();
        readonly SlotBox[] _slots = new SlotBox[3];
        Vector2 _bagPos, _bagVel;
        bool _placed;
        ulong _shownBag = ulong.MaxValue;
        GearData _shownPack;
        bool _shownAny;
        float _msgUntil;
        Survivor _me;

        public InventoryView(HUD hud)
        {
            _hud = hud;
            var go = new GameObject("InventoryCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
            go.transform.SetParent(hud.transform, false);
            _canvas = go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 15;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _root = (RectTransform)go.transform;
            _group = go.GetComponent<CanvasGroup>();
            _group.alpha = 0f;
            _canvas.enabled = false;

            Vector2 c = new Vector2(0.5f, 0.5f);
            Text head = hud.Txt("Title", _root, new Vector2(0.5f, 1f), new Vector2(0f, -54f), new Vector2(900f, 40f), 30, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Bold);
            head.text = "인벤토리";
            Text help = hud.Txt("Help", _root, new Vector2(0.5f, 1f), new Vector2(0f, -88f), new Vector2(1200f, 26f), 17, TextAnchor.MiddleCenter, Dim);
            help.text = $"[{GameInput.KeyName(GameInput.I.LobbyMenu)}] 닫기 · 가방 아이템 좌클릭 = 단축키 칸으로 (맞바꾸기) · 우클릭 = 떨어뜨리기 · 단축키 칸 좌클릭 = 가방에 넣기 · 무기 칸 좌클릭 = 넣기·꺼내기 (맞바꾸기)";

            _armor = MakeCallout("Armor");
            _belt = MakeCallout("Belt");

            // ---- 가방 창 ----
            _bagLine = hud.Img("BagLine", _root, c, Vector2.zero, new Vector2(10f, 2f), LineColor, HUD.WhiteSprite);
            _bagLine.rectTransform.pivot = new Vector2(0f, 0.5f);
            _bagDot = hud.Img("BagDot", _root, c, Vector2.zero, new Vector2(9f, 9f), Color.white, HUD.WhiteSprite);
            _bagDot.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            _bag = hud.Img("BagPanel", _root, c, Vector2.zero, new Vector2(PanelW, PanelH), BoxColor, HUD.WhiteSprite).rectTransform;
            _bag.pivot = new Vector2(0f, 0.5f);
            _bagAccent = hud.Img("Accent", _bag, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(4f, PanelH), Color.gray, HUD.WhiteSprite);
            _bagAccent.rectTransform.pivot = new Vector2(0f, 0.5f);
            _bagTitle = Label(_bag, "BagTitle", new Vector2(16f, -10f), new Vector2(250f, 30f), 23, Color.white, HUD.Weight.Bold);
            // 종류 · 설명: 두 줄까지 감싸고 창 안에서 자른다
            _bagKind = Label(_bag, "BagKind", new Vector2(16f, -39f), new Vector2(368f, 30f), 12, Dim, HUD.Weight.Regular);
            _bagKind.horizontalOverflow = HorizontalWrapMode.Wrap;
            _bagKind.verticalOverflow = VerticalWrapMode.Truncate;
            _bagKind.lineSpacing = 0.95f;
            _bagWeight = hud.Txt("BagWeight", _bag, new Vector2(1f, 1f), new Vector2(-14f, -14f), new Vector2(160f, 26f), 19, TextAnchor.UpperRight, Color.white, HUD.Weight.Bold);
            _bagWeight.rectTransform.pivot = new Vector2(1f, 1f);
            GameObject wbar = hud.Bar("Weight", _bag, new Vector2(0f, 1f), new Vector2(16f, -75f), new Vector2(PanelW - 32f, 5f), out _weightFill, Color.white);
            ((RectTransform)wbar.transform).pivot = new Vector2(0f, 0.5f);

            // 무기 칸 (무기 가방일 때만 — 목록이 그만큼 아래로)
            _weaponBg = hud.Img("WeaponSlot", _bag, new Vector2(0f, 1f), new Vector2(10f, -ListTop), new Vector2(PanelW - 20f, WeaponH - 6f), RowColor, HUD.WhiteSprite);
            _weaponBg.rectTransform.pivot = new Vector2(0f, 1f);
            _weaponBg.raycastTarget = true;
            _weaponClick = _weaponBg.gameObject.AddComponent<InventoryClick>();
            _weaponClick.onClick = OnWeaponClick;
            Label(_weaponBg.rectTransform, "Key", new Vector2(10f, -5f), new Vector2(200f, 18f), 13, new Color(1f, 0.82f, 0.45f), HUD.Weight.Bold).text = "무기 칸 · 주무기 1정";
            _weaponName = Label(_weaponBg.rectTransform, "Name", new Vector2(10f, -24f), new Vector2(200f, 28f), 20, Color.white, HUD.Weight.Bold);
            _weaponAmmo = _hud.Txt("Ammo", _weaponBg.rectTransform, new Vector2(1f, 1f), new Vector2(-12f, -6f), new Vector2(170f, 22f), 17, TextAnchor.UpperRight, Color.white, HUD.Weight.Title);
            _weaponAmmo.rectTransform.pivot = new Vector2(1f, 1f);
            _weaponHint = _hud.Txt("Hint", _weaponBg.rectTransform, new Vector2(1f, 0f), new Vector2(-12f, 6f), new Vector2(230f, 20f), 12, TextAnchor.LowerRight, Dim);
            _weaponHint.rectTransform.pivot = new Vector2(1f, 0f);
            _weaponHint.supportRichText = _weaponName.supportRichText = true;
            _weaponBg.gameObject.SetActive(false);

            // 스크롤 목록
            Image viewport = hud.Img("Viewport", _bag, new Vector2(0f, 1f), new Vector2(10f, -ListTop), new Vector2(PanelW - 20f, ListH), new Color(0f, 0f, 0f, 0.25f), HUD.WhiteSprite);
            viewport.rectTransform.pivot = new Vector2(0f, 1f);
            _viewport = viewport.rectTransform;
            viewport.raycastTarget = true;   // 휠 스크롤을 받는다
            viewport.gameObject.AddComponent<RectMask2D>();
            _content = hud.Rect("Content", viewport.rectTransform, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(PanelW - 20f, 0f));
            _content.pivot = new Vector2(0.5f, 1f);
            _scroll = viewport.gameObject.AddComponent<ScrollRect>();
            _scroll.viewport = viewport.rectTransform;
            _scroll.content = _content;
            _scroll.horizontal = false;
            _scroll.vertical = true;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 28f;
            _scroll.inertia = false;
            _empty = hud.Txt("Empty", viewport.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(PanelW - 60f, 120f), 16, TextAnchor.MiddleCenter, Dim);
            _empty.horizontalOverflow = HorizontalWrapMode.Wrap;

            // 단축키 칸 (3 투척물 · 4 구급상자 · 5 진통제)
            Text slotHead = Label(_bag, "SlotsHead", new Vector2(16f, -(ListTop + ListH + 10f)), new Vector2(300f, 20f), 15, Dim, HUD.Weight.Title);
            slotHead.text = "단축키 칸";
            ItemType[] types = { ItemType.Throwable, ItemType.Medkit, ItemType.Pills };
            for (int i = 0; i < 3; i++)
                _slots[i] = MakeSlot(types[i], 3 + i, new Vector2(12f + i * 127f, -(ListTop + ListH + 34f)));

            _msg = hud.Txt("Msg", _bag, new Vector2(0.5f, 0f), new Vector2(0f, 12f), new Vector2(PanelW - 24f, 22f), 15, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Title);
            _msg.horizontalOverflow = HorizontalWrapMode.Wrap;
            _msg.enabled = false;
        }

        Text Label(RectTransform parent, string name, Vector2 pos, Vector2 size, int fontSize, Color color, HUD.Weight weight)
        {
            Text t = _hud.Txt(name, parent, new Vector2(0f, 1f), pos, size, fontSize, TextAnchor.UpperLeft, color, weight);
            t.rectTransform.pivot = new Vector2(0f, 1f);
            t.supportRichText = true;
            return t;
        }

        Callout MakeCallout(string name)
        {
            var co = new Callout();
            Vector2 c = new Vector2(0.5f, 0.5f);
            co.line = _hud.Img(name + "Line", _root, c, Vector2.zero, new Vector2(10f, 2f), LineColor, HUD.WhiteSprite);
            co.line.rectTransform.pivot = new Vector2(0f, 0.5f);
            co.dot = _hud.Img(name + "Dot", _root, c, Vector2.zero, new Vector2(9f, 9f), Color.white, HUD.WhiteSprite);
            co.dot.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            co.box = _hud.Img(name + "Box", _root, c, Vector2.zero, new Vector2(350f, 104f), BoxColor, HUD.WhiteSprite).rectTransform;
            co.box.pivot = new Vector2(1f, 0.5f);
            co.accent = _hud.Img("Accent", co.box, new Vector2(1f, 0.5f), Vector2.zero, new Vector2(4f, 104f), Color.gray, HUD.WhiteSprite);
            co.accent.rectTransform.pivot = new Vector2(1f, 0.5f);
            co.title = Label(co.box, "Title", new Vector2(14f, -10f), new Vector2(320f, 28f), 21, Color.white, HUD.Weight.Bold);
            co.body = Label(co.box, "Body", new Vector2(14f, -38f), new Vector2(320f, 22f), 16, new Color(0.62f, 0.86f, 1f), HUD.Weight.Title);
            co.desc = Label(co.box, "Desc", new Vector2(14f, -62f), new Vector2(322f, 38f), 13, Dim, HUD.Weight.Regular);
            co.desc.horizontalOverflow = HorizontalWrapMode.Wrap;
            co.desc.verticalOverflow = VerticalWrapMode.Truncate;
            return co;
        }

        SlotBox MakeSlot(ItemType type, int key, Vector2 pos)
        {
            var s = new SlotBox { type = type, key = key };
            s.bg = _hud.Img($"Slot{key}", _bag, new Vector2(0f, 1f), pos, new Vector2(120f, 62f), RowColor, HUD.WhiteSprite);
            s.bg.rectTransform.pivot = new Vector2(0f, 1f);
            s.bg.raycastTarget = true;
            s.click = s.bg.gameObject.AddComponent<InventoryClick>();
            s.click.onClick = b => OnSlotClick(s, b);
            Text k = Label(s.bg.rectTransform, "Key", new Vector2(7f, -4f), new Vector2(60f, 18f), 14, new Color(1f, 0.82f, 0.45f), HUD.Weight.Bold);
            k.text = $"{key} · {(type == ItemType.Throwable ? "투척물" : type == ItemType.Medkit ? "구급" : "진통")}";
            s.name = Label(s.bg.rectTransform, "Name", new Vector2(7f, -28f), new Vector2(76f, 30f), 15, Color.white, HUD.Weight.Title);
            s.name.horizontalOverflow = HorizontalWrapMode.Wrap;
            s.icon = _hud.Img("Icon", s.bg.rectTransform, new Vector2(1f, 0.5f), new Vector2(-8f, -4f), new Vector2(28f, 28f), Color.gray, HUD.WhiteSprite);
            s.icon.rectTransform.pivot = new Vector2(1f, 0.5f);
            s.letter = _hud.Txt("Letter", s.icon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(28f, 28f), 15, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Bold);
            return s;
        }

        // ---------------- 열고 닫기 ----------------

        void Open()
        {
            UIKit.EnsureEventSystem();
            IsOpen = true;
            _placed = false;
            _shownBag = ulong.MaxValue;
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
            Zip(true);
        }

        // 지퍼 소리 (가방 지퍼 열기·닫기 — 다른 사람에게도 이 캐릭터 자리에서)
        void Zip(bool open)
        {
            SurvivorInventory inv = _me != null ? _me.Inventory : null;
            if (inv != null) inv.PlayZip(open);
            else if (Sfx.Bank != null) Sfx.Play2D(open ? Sfx.Bank.inventoryOpen : Sfx.Bank.inventoryClose);
        }

        void Close()
        {
            IsOpen = false;
            _closedFrame = Time.frameCount;
            Zip(false);
            if (!PauseMenu.IsOpen && !FrontEndMenu.Active) PlayerController.LockCursor(true);
        }

        public void Update(Survivor me, ThirdPersonCamera cam)
        {
            _me = me;
            GameInput input = GameInput.I;
            SurvivorHealth h = me != null ? me.SurvivorHealth : null;
            bool allowed = me != null && h != null && !h.IsDead && cam != null && cam.Cam != null && PvpLobby.I == null
                           && !PauseMenu.IsOpen && !FrontEndMenu.Active && !AnimEditRig.BlocksGameInput;
            if (input != null)
            {
                if (IsOpen && (!allowed || input.Pressed(input.Pause) || input.Pressed(input.LobbyMenu))) Close();
                else if (!IsOpen && allowed && input.Pressed(input.LobbyMenu)) Open();
            }
            else if (IsOpen && !allowed) Close();

            Amount = Mathf.MoveTowards(Amount, IsOpen ? 1f : 0f, Time.unscaledDeltaTime * 7f);
            _group.alpha = Amount;
            _group.blocksRaycasts = IsOpen;
            bool show = Amount > 0.001f && me != null && cam != null && cam.Cam != null;
            if (_canvas.enabled != show) _canvas.enabled = show;
            if (!show) return;

            SurvivorInventory inv = me.Inventory;
            SurvivorItems items = me.Items;
            UpdateCallout(_armor, "방탄복", inv != null ? inv.Armor : null, inv, "없음 — 방탄복을 입으면 방어막·여분 탄창");
            UpdateCallout(_belt, "벨트", inv != null ? inv.Belt : null, inv, "없음 — 권총 벨트·탄입대 벨트");
            UpdateBag(inv);
            UpdateSlots(items);
            Layout(me, cam.Cam);
            if (_msg.enabled && Time.unscaledTime > _msgUntil) _msg.enabled = false;
        }

        // ---------------- 내용 ----------------

        void UpdateCallout(Callout co, string slotName, GearData g, SurvivorInventory inv, string emptyText)
        {
            co.accent.color = g != null ? g.color : new Color(0.4f, 0.4f, 0.4f);
            if (g == null)
            {
                co.title.text = $"<color=#ffffff88>{slotName}</color>";
                co.body.text = $"<color=#ffffff70>{emptyText}</color>";
                co.desc.text = "";
                return;
            }
            co.title.text = $"<color=#ffffff88>{slotName}</color>  {g.displayName}";
            co.body.text = g.slot == GearSlot.Armor && inv != null
                ? $"방어막 {Mathf.CeilToInt(inv.Shield)}/{g.shield:0} · 여분 탄창 +{g.extraMagazines}" : g.Summary;
            co.desc.text = g.description;
        }

        void UpdateBag(SurvivorInventory inv)
        {
            GearData pack = inv != null ? inv.Backpack : null;
            ulong bag = inv != null ? inv.Bag : 0UL;
            _bagAccent.color = pack != null ? pack.color : new Color(0.4f, 0.4f, 0.4f);
            if (pack == null)
            {
                _bagTitle.text = "<color=#ffffff88>가방 없음</color>";
                _bagKind.text = "가방을 주우면 소지품을 넣을 수 있다";
                _bagWeight.text = "";
                _weightFill.fillAmount = 0f;
            }
            else
            {
                float w = inv.BagWeight, cap = Mathf.Max(0.01f, inv.BagCapacity);
                _bagTitle.text = pack.displayName;
                _bagKind.text = ItemCatalog.KindName(pack.bagKind) + " · " + pack.description;
                _bagWeight.text = $"{w:0.0} / {cap:0.#} kg";
                float f = Mathf.Clamp01(w / cap);
                _weightFill.fillAmount = f;
                _weightFill.color = f < 0.7f ? new Color(0.55f, 0.85f, 0.5f) : f < 0.95f ? new Color(1f, 0.7f, 0.25f) : new Color(1f, 0.35f, 0.3f);
            }
            // 무기 가방: 목록 위에 무기 칸, 목록은 그만큼 짧게
            bool wslot = pack != null && pack.HoldsWeapon;
            if (_weaponBg.gameObject.activeSelf != wslot)
            {
                _weaponBg.gameObject.SetActive(wslot);
                float top = ListTop + (wslot ? WeaponH : 0f);
                _viewport.anchoredPosition = new Vector2(10f, -top);
                _viewport.sizeDelta = new Vector2(PanelW - 20f, ListH - (wslot ? WeaponH : 0f));
                _shownBag = ulong.MaxValue;
            }
            if (wslot) UpdateWeaponSlot(inv);
            if (pack != _shownPack || bag != _shownBag) RebuildRows(pack, bag);
            foreach (Row r in _rows) r.bg.color = r.click.Hover ? RowHover : RowColor;
        }

        void UpdateWeaponSlot(SurvivorInventory inv)
        {
            WeaponData d = inv.BagWeapon;
            WeaponHandler wh = _me != null ? _me.Weapons : null;
            WeaponInstance held = wh != null ? wh.GetSlot(WeaponSlot.Primary) : null;
            _weaponName.text = d != null ? d.displayName : "<color=#ffffff60>비어 있음</color>";
            _weaponAmmo.text = d != null ? $"탄 {inv.BagWeaponMag} / {inv.BagWeaponReserve}" : "";
            _weaponHint.text = d != null
                ? (held != null ? $"좌클릭 ⇄ {held.data.displayName} · 우클릭 떨어뜨리기" : "좌클릭 꺼내 들기 · 우클릭 떨어뜨리기")
                : held != null ? $"좌클릭 = 든 {held.data.displayName} 넣기" : "무기를 주우면 들던 주무기가 여기로";
            _weaponBg.color = _weaponClick.Hover ? RowHover : RowColor;
        }

        void RebuildRows(GearData pack, ulong bag)
        {
            _shownPack = pack;
            _shownBag = bag;
            foreach (Row r in _rows) Object.Destroy(r.rt.gameObject);
            _rows.Clear();
            foreach (byte code in ItemCatalog.All)
            {
                int n = ItemCatalog.Count(bag, code);
                for (int i = 0; i < n; i++) _rows.Add(MakeRow(code, _rows.Count));
            }
            _content.sizeDelta = new Vector2(_content.sizeDelta.x, Mathf.Max(_viewport.sizeDelta.y, _rows.Count * RowH + 4f));
            _empty.enabled = _rows.Count == 0;
            _empty.text = pack == null ? "가방이 없다" : $"비어 있음\n<size=13>단축키 칸이 차 있으면 줍는 물건이 가방으로 들어간다 ({ItemCatalog.KindName(pack.bagKind)})</size>";
            _empty.supportRichText = true;
            foreach (Transform t in _content.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = _root.gameObject.layer;
            if (!_shownAny) _scroll.verticalNormalizedPosition = 1f;
            _shownAny = true;
        }

        Row MakeRow(byte code, int index)
        {
            var r = new Row { code = code };
            r.bg = _hud.Img("Row_" + ItemCatalog.Name(code), _content, new Vector2(0.5f, 1f), new Vector2(0f, -2f - index * RowH), new Vector2(PanelW - 28f, RowH - 4f), RowColor, HUD.WhiteSprite);
            r.bg.rectTransform.pivot = new Vector2(0.5f, 1f);
            r.bg.raycastTarget = true;
            r.rt = r.bg.rectTransform;
            r.click = r.bg.gameObject.AddComponent<InventoryClick>();
            r.click.onClick = b => OnRowClick(r, b);
            Image icon = _hud.Img("Icon", r.rt, new Vector2(0f, 0.5f), new Vector2(7f, 0f), new Vector2(32f, 32f), ItemCatalog.IconColor(code), HUD.WhiteSprite);
            icon.rectTransform.pivot = new Vector2(0f, 0.5f);
            _hud.Txt("Letter", icon.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(32f, 32f), 16, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Bold).text = ItemCatalog.IconLetter(code);
            Text name = Label(r.rt, "Name", new Vector2(48f, -3f), new Vector2(220f, 22f), 18, Color.white, HUD.Weight.Title);
            name.text = $"{ItemCatalog.Name(code)}  <size=12><color=#ffffff70>단축키 {ItemCatalog.SlotKey(code)}</color></size>";
            Text desc = Label(r.rt, "Desc", new Vector2(48f, -24f), new Vector2(260f, 16f), 12, Dim, HUD.Weight.Regular);
            desc.horizontalOverflow = HorizontalWrapMode.Wrap;
            desc.verticalOverflow = VerticalWrapMode.Truncate;
            desc.text = ItemCatalog.Desc(code);
            Text w = _hud.Txt("Weight", r.rt, new Vector2(1f, 0.5f), new Vector2(-10f, 0f), new Vector2(70f, 22f), 15, TextAnchor.MiddleRight, Dim, HUD.Weight.Title);
            w.rectTransform.pivot = new Vector2(1f, 0.5f);
            w.text = $"{ItemCatalog.Weight(code):0.0}kg";
            return r;
        }

        void UpdateSlots(SurvivorItems items)
        {
            foreach (SlotBox s in _slots)
            {
                byte code = items != null ? items.SlotCode(s.type) : ItemCatalog.None;
                bool has = code != ItemCatalog.None;
                s.name.text = has ? ItemCatalog.Name(code) : "<color=#ffffff60>비어 있음</color>";
                s.name.supportRichText = true;
                s.icon.enabled = s.letter.enabled = has;
                if (has)
                {
                    s.icon.color = ItemCatalog.IconColor(code);
                    s.letter.text = ItemCatalog.IconLetter(code);
                }
                bool equipped = has && items.Equipped == s.type;
                s.bg.color = s.click.Hover && has ? RowHover : equipped ? new Color(0.3f, 0.27f, 0.15f, 0.95f) : RowColor;
            }
        }

        // ---------------- 클릭 ----------------

        void OnRowClick(Row r, PointerEventData.InputButton button)
        {
            SurvivorInventory inv = _me != null ? _me.Inventory : null;
            if (inv == null) return;
            byte code = r.code;
            if (button == PointerEventData.InputButton.Right)
            {
                inv.DropFromBag(code);
                Message($"{ItemCatalog.Name(code)} 떨어뜨림", Color.white);
                return;
            }
            if (button != PointerEventData.InputButton.Left) return;
            string block = inv.SwapBlock(code);
            if (block != null)
            {
                Message(block, new Color(1f, 0.5f, 0.45f));
                return;
            }
            SurvivorItems items = _me.Items;
            byte cur = items != null ? items.SlotCode(ItemCatalog.TypeOf(code)) : ItemCatalog.None;
            inv.BagToSlot(code);
            Message(cur == ItemCatalog.None
                ? $"{ItemCatalog.Name(code)} → 단축키 {ItemCatalog.SlotKey(code)}"
                : $"{ItemCatalog.Name(code)} ⇄ {ItemCatalog.Name(cur)} (단축키 {ItemCatalog.SlotKey(code)})", Color.white);
        }

        void OnSlotClick(SlotBox s, PointerEventData.InputButton button)
        {
            SurvivorInventory inv = _me != null ? _me.Inventory : null;
            SurvivorItems items = _me != null ? _me.Items : null;
            if (inv == null || items == null) return;
            byte code = items.SlotCode(s.type);
            if (code == ItemCatalog.None) return;
            if (button == PointerEventData.InputButton.Right)
            {
                if (items.IsUsing && items.Equipped == s.type)
                {
                    Message("쓰는 중", new Color(1f, 0.5f, 0.45f));
                    return;
                }
                inv.DropFromSlot(s.type);
                Message($"{ItemCatalog.Name(code)} 떨어뜨림", Color.white);
                return;
            }
            if (button != PointerEventData.InputButton.Left) return;
            string block = inv.SlotToBagBlock(s.type);
            if (block != null)
            {
                Message(block, new Color(1f, 0.5f, 0.45f));
                return;
            }
            inv.SlotToBag(s.type);
            Message($"{ItemCatalog.Name(code)} → 가방", Color.white);
        }

        // 무기 칸: 좌클릭 = 비었으면 든 주무기 넣기 / 차 있으면 꺼내 들기 (주무기가 있으면 맞바꿈) · 우클릭 = 바닥에 떨어뜨리기
        void OnWeaponClick(PointerEventData.InputButton button)
        {
            SurvivorInventory inv = _me != null ? _me.Inventory : null;
            if (inv == null) return;
            WeaponData d = inv.BagWeapon;
            Color bad = new Color(1f, 0.5f, 0.45f);
            if (button == PointerEventData.InputButton.Right)
            {
                if (d == null) return;
                inv.DropBagWeapon();
                Message($"{d.displayName} 떨어뜨림", Color.white);
                return;
            }
            if (button != PointerEventData.InputButton.Left) return;
            WeaponHandler wh = _me.Weapons;
            WeaponInstance held = wh != null ? wh.GetSlot(WeaponSlot.Primary) : null;
            string block = d == null ? inv.StoreWeaponBlock() : inv.TakeWeaponBlock();
            if (block != null)
            {
                Message(block, bad);
                return;
            }
            if (d == null)
            {
                inv.StoreWeapon();
                Message($"{held.data.displayName} → 무기 칸", Color.white);
            }
            else
            {
                inv.TakeWeapon();
                Message(held != null ? $"{d.displayName} ⇄ {held.data.displayName}" : $"{d.displayName} 꺼내 듦", Color.white);
            }
        }

        void Message(string text, Color color)
        {
            _msg.text = text;
            _msg.color = color;
            _msg.enabled = true;
            _msgUntil = Time.unscaledTime + 2.5f;
        }

        // ---------------- 자리 (장비 자리 → 지시선) ----------------

        void Layout(Survivor me, Camera cam)
        {
            var model = me.GetComponent<SurvivorModel>();
            Transform chestBone = model != null ? model.Bone(HumanBodyBones.UpperChest) : null;
            if (chestBone == null && model != null) chestBone = model.Bone(HumanBodyBones.Chest);
            Transform hipsBone = model != null ? model.Hips : null;
            Vector3 up = Vector3.up, fwd = me.transform.forward;
            Vector3 chest = chestBone != null ? chestBone.position : me.transform.position + up * 1.35f;
            Vector3 hips = hipsBone != null ? hipsBone.position + up * -0.04f : me.transform.position + up * 0.95f;
            Vector3 back = chest - fwd * 0.17f + up * -0.05f;

            Vector2 half = _root.rect.size * 0.5f;
            Vector2 chestS = ToCanvas(cam, chest), hipsS = ToCanvas(cam, hips), backS = ToCanvas(cam, back);

            // 왼쪽 상자 두 개 (방탄복 위 · 벨트 아래), 오른쪽 가방 창
            Vector2 armorT = chestS + new Vector2(-150f, 95f), beltT = hipsS + new Vector2(-150f, -75f);
            armorT.x = beltT.x = Mathf.Min(armorT.x, beltT.x);
            armorT.x = beltT.x = Mathf.Clamp(armorT.x, -half.x + 360f, half.x - 20f);
            if (armorT.y - beltT.y < 128f)
            {
                float mid = (armorT.y + beltT.y) * 0.5f;
                armorT.y = mid + 64f;
                beltT.y = mid - 64f;
            }
            armorT.y = Mathf.Clamp(armorT.y, -half.y + 190f, half.y - 140f);
            beltT.y = Mathf.Clamp(beltT.y, -half.y + 70f, armorT.y - 128f);
            Vector2 bagT = backS + new Vector2(160f, 30f);
            bagT.x = Mathf.Clamp(bagT.x, -half.x + 40f, half.x - PanelW - 24f);
            bagT.y = Mathf.Clamp(bagT.y, -half.y + PanelH * 0.5f + 24f, half.y - PanelH * 0.5f - 120f);

            float dt = Time.unscaledDeltaTime;
            if (!_placed)
            {
                _armor.pos = armorT;
                _belt.pos = beltT;
                _bagPos = bagT;
                _armor.vel = _belt.vel = _bagVel = Vector2.zero;
                _placed = true;
            }
            else
            {
                _armor.pos = Vector2.SmoothDamp(_armor.pos, armorT, ref _armor.vel, 0.07f, Mathf.Infinity, dt);
                _belt.pos = Vector2.SmoothDamp(_belt.pos, beltT, ref _belt.vel, 0.07f, Mathf.Infinity, dt);
                _bagPos = Vector2.SmoothDamp(_bagPos, bagT, ref _bagVel, 0.07f, Mathf.Infinity, dt);
            }

            PlaceCallout(_armor, chestS);
            PlaceCallout(_belt, hipsS);
            _bag.anchoredPosition = _bagPos;
            _bagDot.rectTransform.anchoredPosition = backS;
            Line(_bagLine, backS, _bagPos);
        }

        void PlaceCallout(Callout co, Vector2 anchor)
        {
            co.box.anchoredPosition = co.pos;
            co.dot.rectTransform.anchoredPosition = anchor;
            Line(co.line, anchor, co.pos);
        }

        static void Line(Image line, Vector2 a, Vector2 b)
        {
            Vector2 d = b - a;
            line.rectTransform.anchoredPosition = a;
            line.rectTransform.sizeDelta = new Vector2(d.magnitude, 2f);
            line.rectTransform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        }

        Vector2 ToCanvas(Camera cam, Vector3 world)
        {
            Vector3 sp = cam.WorldToScreenPoint(world);
            if (sp.z < 0.05f) sp = new Vector3(Screen.width * 0.5f, Screen.height * 0.5f, 0f);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, sp, null, out Vector2 local);
            return local;
        }

        // ---------------- 개발 (DevTools.Inventory) ----------------

        public void SetOpen(bool open)
        {
            if (open && !IsOpen) Open();
            else if (!open && IsOpen) Close();
        }

        public string ClickRow(int index, bool right)
        {
            if (index < 0 || index >= _rows.Count) return $"no row {index} (rows={_rows.Count})";
            OnRowClick(_rows[index], right ? PointerEventData.InputButton.Right : PointerEventData.InputButton.Left);
            return $"row {index} {ItemCatalog.Name(_rows[index].code)} → '{_msg.text}'";
        }

        public string ClickSlot(int key, bool right)
        {
            int i = key - 3;
            if (i < 0 || i >= 3) return "slot 3~5";
            OnSlotClick(_slots[i], right ? PointerEventData.InputButton.Right : PointerEventData.InputButton.Left);
            return $"slot {key} → '{(_msg.enabled ? _msg.text : "")}'";
        }

        // 실제 화면 좌표에서 EventSystem 레이캐스트 → 클릭 / 휠 (마우스와 같은 길: GraphicRaycaster → InventoryClick · ScrollRect)
        public string UiClickRow(int index, bool right)
        {
            if (index < 0 || index >= _rows.Count) return $"no row {index} (rows={_rows.Count})";
            return UiClickAt(ScreenOf(_rows[index].rt), right);
        }

        public string UiClickSlot(int key, bool right)
        {
            int i = key - 3;
            return i < 0 || i >= 3 ? "slot 3~5" : UiClickAt(ScreenOf(_slots[i].bg.rectTransform), right);
        }

        public string ClickWeapon(bool right)
        {
            if (!_weaponBg.gameObject.activeInHierarchy) return "무기 칸 없음 (무기 가방이 아님)";
            OnWeaponClick(right ? PointerEventData.InputButton.Right : PointerEventData.InputButton.Left);
            return $"weapon → '{(_msg.enabled ? _msg.text : "")}'";
        }

        public string UiClickWeapon(bool right) =>
            _weaponBg.gameObject.activeInHierarchy ? UiClickAt(ScreenOf(_weaponBg.rectTransform), right) : "무기 칸 없음 (무기 가방이 아님)";

        static Vector2 ScreenOf(RectTransform rt) => RectTransformUtility.WorldToScreenPoint(null, rt.TransformPoint(rt.rect.center));

        string UiClickAt(Vector2 sp, bool right)
        {
            EventSystem es = EventSystem.current;
            if (es == null) return "no EventSystem";
            var data = new PointerEventData(es) { position = sp, button = right ? PointerEventData.InputButton.Right : PointerEventData.InputButton.Left };
            var hits = new List<RaycastResult>();
            es.RaycastAll(data, hits);
            if (hits.Count == 0) return $"nothing at {sp}";
            GameObject handler = ExecuteEvents.GetEventHandler<IPointerClickHandler>(hits[0].gameObject);
            if (handler == null) return $"hit {hits[0].gameObject.name} (no click handler)";
            data.pointerCurrentRaycast = hits[0];
            data.pointerPress = handler;
            ExecuteEvents.Execute(handler, data, ExecuteEvents.pointerClickHandler);
            return $"screen {sp} hit {hits[0].gameObject.name} → {handler.name} · msg='{(_msg.enabled ? _msg.text : "")}'";
        }

        public string UiScroll(float delta)
        {
            EventSystem es = EventSystem.current;
            if (es == null) return "no EventSystem";
            var data = new PointerEventData(es) { position = ScreenOf((RectTransform)_scroll.transform), scrollDelta = new Vector2(0f, delta) };
            var hits = new List<RaycastResult>();
            es.RaycastAll(data, hits);
            if (hits.Count == 0) return "nothing under the list";
            float before = _scroll.verticalNormalizedPosition;
            GameObject handler = ExecuteEvents.ExecuteHierarchy(hits[0].gameObject, data, ExecuteEvents.scrollHandler);
            return $"hit {hits[0].gameObject.name} → {(handler != null ? handler.name : "none")} · scroll {before:0.00} → {_scroll.verticalNormalizedPosition:0.00} (content {_content.sizeDelta.y:0}px / view {ListH:0}px)";
        }

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"open={IsOpen} amount={Amount:0.00} rows={_rows.Count} msg='{(_msg.enabled ? _msg.text : "")}' bag='{_bagTitle.text}' {_bagWeight.text} | ");
            sb.Append($"armor='{_armor.title.text}' / '{_armor.body.text}' | belt='{_belt.title.text}' / '{_belt.body.text}' | slots=");
            foreach (SlotBox s in _slots) sb.Append($"[{s.key} {s.name.text}]");
            if (_weaponBg.gameObject.activeSelf) sb.Append($" | weaponSlot='{_weaponName.text}' '{_weaponAmmo.text}' hint='{_weaponHint.text}' view={_viewport.sizeDelta.y:0}px");
            sb.Append($" | boxes armor={_armor.pos} belt={_belt.pos} bag={_bagPos}");
            return sb.ToString();
        }
    }
}
