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
        GameObject _armBar;
        Image _armBg, _armFill;
        float _armAlpha;
        readonly Image[] _hitBars = new Image[4];
        float _hitAlpha;
        Color _hitColor = Color.white;

        Text _weaponName, _ammoMag, _ammoReserve;
        Text _gear;  // 인벤토리 (방탄복·가방·벨트) — 탄약 위
        Image _reloadFill;
        GameObject _reloadBar;

        Text _prompt;
        Image _holdFill;
        GameObject _holdBar;

        Text _toast;
        float _toastUntil;

        // 사망 등으로 조준/탄약 UI 숨김
        public bool CombatHidden { get; set; }

        public RectTransform Root => _root;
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
            // 팔 스테미나 (레티클 아래 얇은 막대, 가득이면 숨김)
            _armBar = Bar("ArmStamina", _root, Center, Vector2.zero, new Vector2(44f, 4f), out _armFill);
            _armBg = _armBar.GetComponent<Image>();
            _armBar.SetActive(false);

            // 히트마커
            for (int i = 0; i < 4; i++)
            {
                float a = (45f + i * 90f) * Mathf.Deg2Rad;
                Vector2 dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                Image bar = Img("HitBar", _root, Center, dir * 16f, new Vector2(12f, 3f), Color.clear);
                bar.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f + i * 90f);
                _hitBars[i] = bar;
            }

            // 탄약 (우하단)
            var ammo = Rect("Ammo", _root, new Vector2(1f, 0f), new Vector2(-60f, 60f), new Vector2(360f, 130f));
            ammo.pivot = new Vector2(1f, 0f);
            _weaponName = Txt("WeaponName", ammo, new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(360f, 34f), 26, TextAnchor.UpperRight, new Color(1f, 1f, 1f, 0.85f), Weight.Title);
            _weaponName.rectTransform.pivot = new Vector2(1f, 1f);
            _ammoMag = Txt("Mag", ammo, new Vector2(1f, 0f), new Vector2(-130f, 0f), new Vector2(200f, 80f), 64, TextAnchor.LowerRight, Color.white, Weight.Bold);
            _ammoMag.rectTransform.pivot = new Vector2(1f, 0f);
            _ammoReserve = Txt("Reserve", ammo, new Vector2(1f, 0f), new Vector2(0f, 8f), new Vector2(125f, 40f), 30, TextAnchor.LowerLeft, new Color(1f, 1f, 1f, 0.7f), Weight.Bold);
            _ammoReserve.rectTransform.pivot = new Vector2(1f, 0f);
            _reloadBar = Bar("ReloadBar", ammo, new Vector2(1f, 1f), new Vector2(0f, -42f), new Vector2(220f, 6f), out _reloadFill);
            _reloadBar.GetComponent<RectTransform>().pivot = new Vector2(1f, 1f);

            // 인벤토리 (탄약 위, 세 줄: 방탄복 / 가방 / 벨트)
            _gear = Txt("Gear", _root, new Vector2(1f, 0f), new Vector2(-60f, 200f), new Vector2(520f, 80f), 17, TextAnchor.LowerRight, new Color(1f, 1f, 1f, 0.75f));
            _gear.rectTransform.pivot = new Vector2(1f, 0f);
            _gear.supportRichText = true;
            _gear.lineSpacing = 1.1f;

            // 상호작용 프롬프트
            _prompt = Txt("Prompt", _root, Center, new Vector2(0f, -150f), new Vector2(900f, 40f), 28, TextAnchor.MiddleCenter, Color.white, Weight.Title);
            _holdBar = Bar("HoldBar", _root, Center, new Vector2(0f, -182f), new Vector2(260f, 8f), out _holdFill);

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
            UpdateArmStamina();
            UpdateAmmo();
            UpdateGear();
            UpdatePrompt();
            UpdateHitMarker();
            if (_toast.enabled && Time.unscaledTime > _toastUntil) _toast.enabled = false;
        }

        void UpdateReticle()
        {
            // 조준경 시점에선 조준경 십자선이 대신한다 (ScopeView)
            if (weapons == null || cam == null || weapons.Current == null || weapons.Holstered || CombatHidden || (ScopeView.I != null && ScopeView.I.Amount > 0.3f))
            {
                _reticle.gameObject.SetActive(false);
                return;
            }

            Vector3 screen = cam.Cam.WorldToScreenPoint(weapons.WeaponAimPoint);
            bool visible = screen.z > 0f && !weapons.IsLowered;
            _reticle.gameObject.SetActive(visible);
            if (!visible) return;

            RectTransformUtility.ScreenPointToLocalPointInRectangle(_root, screen, null, out Vector2 local);
            _reticle.anchoredPosition = local;

            // 탄퍼짐 각 → 화면 반지름
            float pxPerUnit = Screen.height * 0.5f / Mathf.Tan(cam.Cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float radius = Mathf.Tan(weapons.CurrentSpread * Mathf.Deg2Rad) * pxPerUnit / _canvas.scaleFactor;
            float d = Mathf.Max(14f, radius * 2f + 6f);
            _reticle.sizeDelta = new Vector2(d, d);

            // 총구가 크로스헤어에 붙으면 살짝 밝게
            bool aligned = local.magnitude < 6f;
            _reticleImage.color = aligned ? new Color(1f, 1f, 1f, 0.9f) : new Color(1f, 0.85f, 0.6f, 0.7f);
        }

        // 팔 스테미나 막대: 총구 레티클 아래 (조준경 시점이면 화면 가운데 아래). 흰색 → 30% 아래 주황 → 지침(0 에 닿음) 빨강, 저격소총이 고정된 동안 하늘색
        void UpdateArmStamina()
        {
            bool has = weapons != null && weapons.Current != null && !weapons.Holstered && !CombatHidden;
            bool show = has && (weapons.ArmStamina < 0.995f || weapons.ArmExhausted);
            _armAlpha = Mathf.MoveTowards(_armAlpha, show ? 1f : 0f, Time.unscaledDeltaTime * (show ? 8f : 2.5f));
            bool on = has && _armAlpha > 0.01f;
            if (_armBar.activeSelf != on) _armBar.SetActive(on);
            if (!on) return;
            var rt = (RectTransform)_armBar.transform;
            rt.anchoredPosition = _reticle.gameObject.activeSelf
                ? _reticle.anchoredPosition + new Vector2(0f, -(_reticle.sizeDelta.y * 0.5f + 9f))
                : new Vector2(0f, -90f);
            float st = weapons.ArmStamina;
            _armFill.fillAmount = st;
            Color c = weapons.ArmExhausted ? new Color(1f, 0.3f, 0.25f) : weapons.SteadyAim > 0.5f ? new Color(0.55f, 0.85f, 1f) : st < 0.3f ? new Color(1f, 0.65f, 0.25f) : new Color(1f, 1f, 1f);
            c.a = 0.9f * _armAlpha;
            _armFill.color = c;
            _armBg.color = new Color(0f, 0f, 0f, 0.55f * _armAlpha);
        }

        void UpdateGear()
        {
            Survivor me = Survivor.Local;
            SurvivorInventory inv = me != null ? me.Inventory : null;
            _gear.enabled = inv != null && !CombatHidden;
            if (!_gear.enabled) return;
            _gear.text = GearLine(inv, GearSlot.Armor) + "\n" + GearLine(inv, GearSlot.Backpack) + "\n" + GearLine(inv, GearSlot.Belt);
        }

        static string GearLine(SurvivorInventory inv, GearSlot slot)
        {
            GearData g = inv.Get(slot);
            string label = $"<color=#ffffff80>{GearData.SlotName(slot)}</color>  ";
            if (g == null) return label + "<color=#ffffff50>없음</color>";
            string extra = slot == GearSlot.Armor ? $"  <color=#7fc4ff>방어막 {Mathf.CeilToInt(inv.Shield)}/{g.shield:0}</color> · 탄창 +{g.extraMagazines}" :
                slot == GearSlot.Belt ? $"  <color=#ffffffa0>{g.Summary}</color>" : "";
            return label + g.displayName + extra;
        }

        void UpdateAmmo()
        {
            WeaponInstance w = weapons != null ? weapons.Current : null;
            bool has = w != null && !CombatHidden;
            _weaponName.enabled = _ammoMag.enabled = _ammoReserve.enabled = has;
            _reloadBar.SetActive(has && weapons.IsReloading);
            if (!has) return;

            _weaponName.text = w.data.displayName;
            if (w.data.melee)
            {
                _ammoMag.text = "";
                _ammoReserve.text = "근접";
                _reloadFill.fillAmount = 0f;
                return;
            }
            _ammoMag.text = w.magazine.ToString();
            _ammoMag.color = w.magazine <= Mathf.Max(1, w.data.magazineSize / 5) ? new Color(1f, 0.35f, 0.3f) : Color.white;
            _ammoReserve.text = w.data.infiniteReserve ? "/ ∞" : $"/ {w.reserve}";
            _reloadFill.fillAmount = weapons.ReloadProgress;
        }

        void UpdatePrompt()
        {
            Interactable focus = interactor != null ? interactor.Focus : null;
            bool holding = interactor != null && interactor.IsHolding;
            // 엎드림: 일어서기는 점프로만 (조작 안내)
            Survivor me = Survivor.Local;
            bool prone = focus == null && !holding && !CombatHidden && me != null && me.Motor != null && me.Motor.Parkour.kind == ParkourKind.Prone;
            _prompt.enabled = focus != null || holding || prone;
            _prompt.color = prone ? new Color(1f, 1f, 1f, 0.6f) : Color.white;
            if (focus != null) _prompt.text = $"[{GameInput.KeyName(GameInput.I.Interact)}] {focus.GetPrompt(interactor)}";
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
