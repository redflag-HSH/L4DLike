using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 런타임에 코드로 생성하는 uGUI HUD.
    // 중앙 점 = 카메라 조준 (크로스헤어), 원형 레티클 = 총구가 실제로 가리키는 지점 (드래그로 늦게 따라옴, 크기 = 탄퍼짐)
    // 로컬 전용: 이 클라이언트가 조종하는 생존자(Survivor.Local)에 자동으로 연결된다 (조종 대상이 바뀌면 다시 연결).
    [DefaultExecutionOrder(200)]
    public class HUD : MonoBehaviour
    {
        public static HUD I { get; private set; }

        public WeaponHandler weapons;
        public Interactor interactor;
        public ThirdPersonCamera cam;

        Canvas _canvas;
        RectTransform _root;
        Font _font, _fontBold, _fontTitle;
        Sprite _ring, _dot;

        RectTransform _reticle;
        Image _reticleImage, _reticleDot;
        BodyGauge _gauge;   // 몸 옆 3중 호 (체력·스테미나·방어막) + 탄약 — 2026-11-30 (예전 레티클 아래 스테미나 막대·우하단 탄약 대신)
        readonly Image[] _hitBars = new Image[4];
        float _hitAlpha;
        Color _hitColor = Color.white;

        InventoryView _inventory;   // Tab 인벤토리 화면 (장비 설명·가방 창) — 2026-12-01 우하단 장비 글자 대신
        public InventoryView Inventory => _inventory;

        Text _prompt;
        Image _holdFill;
        GameObject _holdBar;

        Text _toast;
        Text _keys;                 // 오른쪽 아래: 팀이 지닌 열쇠 (2026-12-01 열쇠 기믹)
        string _keysShown;
        float _toastUntil;

        // 사망 등으로 조준/탄약 UI 숨김
        public bool CombatHidden { get; set; }

        public RectTransform Root => _root;
        public string GaugeInfo => _gauge != null ? _gauge.Describe() : "";
        public Font Font => _font;
        public Font FontBold => _fontBold;
        public Font FontTitle => _fontTitle;

        public enum Weight { Regular, Title, Bold }

        void Awake()
        {
            I = this;
            Build();
        }

        void OnEnable()
        {
            if (weapons != null) weapons.HitConfirmed += OnHit;
        }

        void OnDisable()
        {
            if (weapons != null) weapons.HitConfirmed -= OnHit;
        }

        // 조종하는 생존자에 연결 (접속/봇 인계/관전 전환)
        void Bind()
        {
            Survivor me = Survivor.Local;
            WeaponHandler w = me != null ? me.Weapons : null;
            if (w == weapons && (me == null || me.Interactor == interactor)) return;
            if (weapons != null) weapons.HitConfirmed -= OnHit;
            weapons = w;
            interactor = me != null ? me.Interactor : null;
            if (weapons != null) weapons.HitConfirmed += OnHit;
            if (cam == null) cam = FindAnyObjectByType<ThirdPersonCamera>();
        }

        void OnDestroy()
        {
            if (I == this) I = null;
        }

        // ---------------- Build ----------------

        void Build()
        {
            // UI 폰트: 프로젝트에 포함된 Freesentation (없으면 OS 폰트 → 기본 폰트 순)
            GameDatabase db = GameDatabase.I;
            _font = db != null ? db.uiFont : null;
            if (_font == null) _font = Font.CreateDynamicFontFromOSFont(new[] { "Freesentation", "Malgun Gothic", "Arial" }, 32);
            if (_font == null) _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _fontBold = db != null && db.uiFontBold != null ? db.uiFontBold : _font;
            _fontTitle = db != null && db.uiFontTitle != null ? db.uiFontTitle : _fontBold;
            _ring = MakeRingSprite(128, 7f);
            _dot = MakeRingSprite(32, 16f);

            var canvasGo = new GameObject("HUDCanvas", typeof(Canvas), typeof(CanvasScaler));
            canvasGo.transform.SetParent(transform, false);
            _canvas = canvasGo.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 10;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            _root = (RectTransform)canvasGo.transform;

            // 총구 레티클 (화면 중앙의 고정 크로스헤어는 없음: 총구가 실제로 향하는 곳만 표시)
            _reticleImage = Img("WeaponReticle", _root, Center, Vector2.zero, new Vector2(40f, 40f), new Color(1f, 1f, 1f, 0.75f), _ring);
            _reticle = _reticleImage.rectTransform;
            _reticleDot = Img("ReticleDot", _reticle, Center, Vector2.zero, new Vector2(4f, 4f), new Color(1f, 0.9f, 0.6f, 0.9f), _dot);
            // 히트마커
            for (int i = 0; i < 4; i++)
            {
                float a = (45f + i * 90f) * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                Image bar = Img("HitBar", _root, Center, dir * 16f, new Vector2(12f, 3f), Color.clear);
                bar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f + i * 90f);
                _hitBars[i] = bar;
            }

            // 몸 옆 게이지 (체력·스테미나·방어막 호 + 탄약) — 화면 UI 가 아니라 캐릭터 옆 월드 캔버스 (게이지 카메라가 그림)
            _gauge = new BodyGauge(this);

            // 인벤토리 화면 (Tab — 장비 설명 + 가방 창, 따로 캔버스). 우하단 장비 글자는 2026-12-01 이 화면으로 옮겨 없앴다
            _inventory = new InventoryView(this);

            // 빠른 대화·핑 (Z — 모든 모드, 모닥불은 근처만 들린다)
            if (GetComponent<QuickChat>() == null) gameObject.AddComponent<QuickChat>();

            // 열쇠 (오른쪽 아래): 팀 누군가 지닌 열쇠마다 한 줄 — 색 네모 · 이름 · 지닌 사람 (없으면 빈칸)
            _keys = Txt("Keys", _root, new Vector2(1f, 0f), new Vector2(-48f, 48f), new Vector2(420f, 140f), 19, TextAnchor.LowerRight, Color.white, Weight.Title);
            _keys.rectTransform.pivot = new Vector2(1f, 0f);
            _keys.supportRichText = true;
            _keys.lineSpacing = 1.1f;

            // 상호작용 프롬프트 (몸 옆 게이지 아래 — 2026-11-30 예전 -150)
            _prompt = Txt("Prompt", _root, Center, new Vector2(0f, -320f), new Vector2(900f, 40f), 28, TextAnchor.MiddleCenter, Color.white, Weight.Title);
            _holdBar = Bar("HoldBar", _root, Center, new Vector2(0f, -352f), new Vector2(260f, 8f), out _holdFill);

            // 알림
            _toast = Txt("Toast", _root, new Vector2(0.5f, 1f), new Vector2(0f, -140f), new Vector2(1200f, 50f), 34, TextAnchor.MiddleCenter, Color.white, Weight.Title);
        }

        static readonly Vector2 Center = new Vector2(0.5f, 0.5f);

        public RectTransform Rect(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public Image Img(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, Color color, Sprite sprite = null)
        {
            RectTransform rt = Rect(name, parent, anchor, pos, size);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = sprite;
            img.color = color;
            img.raycastTarget = false;
            return img;
        }

        public Text Txt(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, int fontSize, TextAnchor align, Color color, Weight weight = Weight.Regular)
        {
            RectTransform rt = Rect(name, parent, anchor, pos, size);
            var t = rt.gameObject.AddComponent<Text>();
            t.font = weight == Weight.Bold ? _fontBold : weight == Weight.Title ? _fontTitle : _font;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = color;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(2f, -2f);
            return t;
        }

        public GameObject Bar(string name, Transform parent, Vector2 anchor, Vector2 pos, Vector2 size, out Image fill, Color? fillColor = null)
        {
            Image bg = Img(name, parent, anchor, pos, size, new Color(0f, 0f, 0f, 0.55f));
            fill = Img("Fill", bg.transform, new Vector2(0f, 0.5f), Vector2.zero, size, fillColor ?? new Color(1f, 1f, 1f, 0.9f));
            fill.rectTransform.pivot = new Vector2(0f, 0.5f);
            fill.type = Image.Type.Filled;
            fill.sprite = MakeWhiteSprite();
            fill.fillMethod = Image.FillMethod.Horizontal;
            return bg.gameObject;
        }

        static Sprite _white;
        public static Sprite WhiteSprite => MakeWhiteSprite();

        static Sprite MakeWhiteSprite()
        {
            if (_white != null) return _white;
            var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false);
            var px = new Color[16];
            for (int i = 0; i < px.Length; i++) px[i] = Color.white;
            tex.SetPixels(px);
            tex.Apply();
            _white = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f));
            return _white;
        }

        static Sprite MakeRingSprite(int size, float thickness)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            float c = (size - 1) * 0.5f;
            float outer = size * 0.5f - 1f;
            float mid = outer - thickness * 0.5f;
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c));
                float a = Mathf.Clamp01(thickness * 0.5f - Mathf.Abs(d - mid) + 0.5f);
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
            tex.SetPixels(px);
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
        }

        // ---------------- Update ----------------

        void LateUpdate()
        {
            Bind();
            UpdateReticle();
            _inventory.Update(Survivor.Local, cam);
            _gauge.Update(Survivor.Local, weapons, cam, _canvas.enabled, CombatHidden || InventoryView.IsOpen || LockpickGame.Active); // 락픽 미니게임과 겹치지 않게
            UpdatePrompt();
            UpdateKeys();
            UpdateHitMarker();
            if (_toast.enabled && Time.unscaledTime > _toastUntil) _toast.enabled = false;
        }

        // 팀이 지닌 열쇠: 내 것은 금색 "나", 남의 것은 그 사람 이름 (누가 문을 열 수 있는지)
        void UpdateKeys()
        {
            var sb = new System.Text.StringBuilder();
            foreach (KeyPickup k in KeyPickup.All)
            {
                Survivor c = k != null ? k.Carrier : null;
                if (c == null) continue;
                if (sb.Length > 0) sb.Append('\n');
                string who = c == Survivor.Local ? "<color=#ffd36b>나</color>" : c.displayName;
                sb.Append($"<color=#{KeyCatalog.Hex(k.key)}>■</color> {k.KeyName} <color=#ffffff90>· {who}</color>");
            }
            // 내 락픽 (2026-12-01)
            Survivor me = Survivor.Local;
            int picks = me != null && me.Inventory != null ? me.Inventory.Lockpicks : 0;
            if (picks > 0)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append($"<color=#c9d3dc>⚷</color> 락픽 × {picks}");
            }
            string text = sb.ToString();
            if (text == _keysShown) return;
            _keysShown = text;
            _keys.text = text;
        }

        public string KeysInfo => _keysShown ?? "";

        void UpdateReticle()
        {
            // 거치 무기: 거치 무기 총구가 가리키는 곳
            bool mounted = weapons != null && weapons.Mounted;
            // 조준경 시점에선 조준경 십자선이 대신한다 (ScopeView)
            if (weapons == null || cam == null || (!mounted && (weapons.Current == null || weapons.Holstered)) || CombatHidden || InventoryView.IsOpen || (ScopeView.I != null && ScopeView.I.Amount > 0.3f))
            {
                _reticle.gameObject.SetActive(false);
                return;
            }

            Vector3 screen = cam.Cam.WorldToScreenPoint(mounted ? weapons.MountAimPoint : weapons.WeaponAimPoint);
            bool visible = screen.z > 0f && (mounted || !weapons.IsLowered);
            _reticle.gameObject.SetActive(visible);
            if (!visible) return;

            RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, screen, null, out Vector2 local);
            _reticle.anchoredPosition = local;

            // 탄퍼짐 각 → 화면 반지름
            float pxPerUnit = Screen.height * 0.5f / Mathf.Tan(cam.Cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float radius = Mathf.Tan((mounted ? weapons.MountSpread : weapons.CurrentSpread) * Mathf.Deg2Rad) * pxPerUnit / _canvas.scaleFactor;
            float d = Mathf.Max(14f, radius * 2f + 6f);
            _reticle.sizeDelta = new Vector2(d, d);

            // 총구가 크로스헤어에 붙으면 살짝 밝게
            bool aligned = local.magnitude < 6f;
            _reticleImage.color = aligned ? new Color(1f, 1f, 1f, 0.9f) : new Color(1f, 0.85f, 0.6f, 0.7f);
        }

        void UpdatePrompt()
        {
            Interactable focus = interactor != null ? interactor.Focus : null;
            bool holding = interactor != null && interactor.IsHolding;
            // 엎드림: 일어서기는 점프로만 (조작 안내)
            Survivor me = Survivor.Local;
            bool prone = focus == null && !holding && !CombatHidden && me != null && me.Motor != null && me.Motor.Parkour.kind == ParkourKind.Prone;
            // 거치 무기를 잡은 동안: 내리기 안내 (과열이면 식는 중)
            bool mounted = focus == null && !holding && !CombatHidden && weapons != null && weapons.Mounted;
            // 인벤토리 화면(Tab)이 열린 동안엔 가방 창과 겹치므로 숨긴다 (E 줍기는 그대로)
            _prompt.enabled = (focus != null || holding || prone || mounted) && !InventoryView.IsOpen;
            _prompt.color = prone || mounted ? new Color(1f, 1f, 1f, 0.6f) : Color.white;
            if (mounted) _prompt.text = (weapons.MountOverheated ? "과열 — 식는 중 · " : "") + $"[{GameInput.KeyName(GameInput.I.Interact)}] 내리기";
            else if (focus != null) _prompt.text = $"[{GameInput.KeyName(GameInput.I.Interact)}] {focus.GetPrompt(interactor)}";
            else if (prone) _prompt.text = me.Motor.UnderLowCeiling ? "머리 위가 낮아 일어설 수 없다 · 이동 키로 기어 나가기" : $"[{GameInput.KeyName(GameInput.I.Jump)}] 일어서기";
            _holdBar.SetActive(holding);
            if (holding) _holdFill.fillAmount = interactor.HoldProgress;
        }

        void OnHit(bool headshot, bool killed)
        {
            _hitAlpha = 1f;
            _hitColor = killed ? new Color(1f, 0.25f, 0.2f) : headshot ? new Color(1f, 0.8f, 0.3f) : Color.white;
            if (headshot) Sfx.Play2D(Sfx.Bank.uiHeadshot, killed ? 1f : 0.6f);
        }

        void UpdateHitMarker()
        {
            _hitAlpha = Mathf.MoveTowards(_hitAlpha, 0f, Time.deltaTime * 6f);
            Color c = _hitColor;
            c.a = _hitAlpha;
            Vector2 center = _reticle.gameObject.activeSelf ? _reticle.anchoredPosition : Vector2.zero;
            for (int i = 0; i < 4; i++)
            {
                _hitBars[i].color = c;
                float a = (45f + i * 90f) * Mathf.Deg2Rad;
                _hitBars[i].rectTransform.anchoredPosition = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * (14f + (1f - _hitAlpha) * 6f);
            }
        }

        // ESC 메뉴가 열려 있는 동안 HUD 를 숨긴다
        public void SetVisible(bool visible)
        {
            if (_canvas != null && _canvas.enabled != visible) _canvas.enabled = visible;
        }

        public void Toast(string message, float seconds = 3f)
        {
            _toast.text = message;
            _toast.enabled = true;
            _toastUntil = Time.unscaledTime + seconds;
        }
    }
}
