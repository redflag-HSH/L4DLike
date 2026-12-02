using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace L4D
{
    // 몸 옆 게이지 (2026-11-30 사용자 스케치): 내 캐릭터 가슴 높이 오른쪽에 ")" 모양 호 + 탄약.
    //   안쪽 초록 = 팔 스테미나(거치 무기면 과열) · 바깥 빨강 = 체력(임시 체력은 옅게, 다운이면 다운 체력)
    //   + 방어막 = 체력 호 위에 덧씌운 반투명 하늘색 관 (체력과 같은 눈금: 100 = 호 끝까지, 방탄복이 없으면 없음 — 같은 날 사용자 요청으로 바깥 호 대신)
    //   각 호는 아래에서 위로 찬다. 호 안쪽(몸 쪽)에 탄약 "30 / 90", 위에 무기 이름(바꾼 직후 잠깐), 아래에 상태·재장전 막대.
    // 3D (같은 날 사용자 요청 "UI 에 붙어 있는 느낌 → 3D 오브젝트 느낌"): 화면 UI 가 아니라 캐릭터 옆 공간에 떠 있는 월드 캔버스.
    //   호 = 음영을 구운 입체 관(GaugeTube), 카메라를 보되 오른쪽 끝이 뒤로 물러나게 기울이고(TiltYaw), 몸을 살짝 늦게 따라간다(평활).
    //   크기는 월드 크기 고정이되 화면에서 0.8~1.35배로 묶는다.
    //   게이지 전용 오버레이 카메라(본 카메라 스택, 레이어 UI 만, 후처리 없음)가 그려서 벽·캐릭터에 가리지 않고 흑백 효과에도 색이 남는다.
    // HUD 가 만들고 HUD.LateUpdate(실행 순서 200 — 카메라·조준경 시점 뒤)에서 갱신한다 (MonoBehaviour 아님)
    public class BodyGauge
    {
        // 호 모양: 오른쪽(0°)을 가운데로 위아래 ±Half°, 반지름·관 지름 (캔버스 px)
        const float Half = 55f;
        const float Thick = 8f;
        const float StaminaR = 52f, HealthR = 63f;

        // 몸 기준 자리: 가슴 높이(캡슐 키의 68%)에서 카메라 오른쪽으로 (m)
        const float SideOffset = 0.55f;
        const float ChestRatio = 0.68f;
        // 캔버스 1px 의 월드 크기 (m) — 반지름 63px = 0.25m. 화면 크기는 1080p 기준 MinScreen~MaxScreen 배로 묶음
        const float WorldPerPx = 0.004f;
        const float MinScreen = 0.8f, MaxScreen = 1.35f;
        // 기울기 (도): 오른쪽 끝(호)이 카메라에서 멀어지게 + 위가 살짝 뒤로
        const float TiltYaw = -20f, TiltPitch = 5f;
        // 몸을 따라가는 늦음 (초)
        const float Follow = 0.045f;
        // 게이지 레이어 (UI = 5): 본 카메라 컬링에서 빼고 게이지 카메라만 그린다
        public const int Layer = 5;
        const float GlowPad = 14f;

        readonly HUD _hud;
        readonly GameObject _go;
        readonly Canvas _canvas;
        readonly RectTransform _root;
        readonly GaugeTube _staminaTrack, _healthTrack;
        readonly GaugeTube _stamina, _healthTemp, _health, _shield;
        readonly Image _staminaGlow, _healthGlow;   // 관 뒤의 번짐 (홀로그램 느낌)
        readonly Text _ammo, _name, _status;
        readonly GameObject _reloadBar;
        readonly Image _reloadFill;

        Camera _main, _overlay;
        Vector3 _pos, _vel;
        Quaternion _rot = Quaternion.identity;
        bool _placed;
        WeaponData _lastWeapon;
        float _nameUntil;

        static readonly Color Track = new Color(0.04f, 0.04f, 0.05f, 0.55f);
        static readonly Color Red = new Color(0.95f, 0.24f, 0.2f);
        static readonly Color TempRed = new Color(1f, 0.62f, 0.6f, 0.55f);
        static readonly Color Green = new Color(0.45f, 0.92f, 0.45f);
        static readonly Color ShieldBlue = new Color(0.35f, 0.8f, 1f, 0.6f);

        public BodyGauge(HUD hud)
        {
            _hud = hud;
            _go = new GameObject("BodyGauge3D", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler));
            _go.transform.SetParent(hud.transform, false);
            _canvas = _go.GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.WorldSpace;
            var scaler = _go.GetComponent<CanvasScaler>();
            scaler.dynamicPixelsPerUnit = 3f;   // 글자를 3배 해상도로 (가까이 와도 덜 흐림)
            _root = (RectTransform)_go.transform;
            _root.sizeDelta = new Vector2(10f, 10f);
            _root.pivot = new Vector2(0.5f, 0.5f);

            // 그리는 순서 = 뒤에서 앞으로: 번짐 → 바탕 관 → 값 관 → 방어막 덧씌움 → 글자
            _staminaGlow = Glow("StaminaGlow", StaminaR);
            _healthGlow = Glow("HealthGlow", HealthR);
            _staminaTrack = Tube("StaminaTrack", StaminaR, Thick * 0.55f, Track, 0.15f, 0f);
            _healthTrack = Tube("HealthTrack", HealthR, Thick * 0.55f, Track, 0.15f, 2f);
            _stamina = Tube("Stamina", StaminaR, Thick, Green, 0.6f, 0f);
            _healthTemp = Tube("HealthTemp", HealthR, Thick * 0.9f, TempRed, 0.3f, 2f);
            _health = Tube("Health", HealthR, Thick, Red, 0.6f, 2f);
            _shield = Tube("Shield", HealthR, Thick + 5f, ShieldBlue, 0.9f, -1f);
            _shield.bulge = 1.25f;

            // 탄약: 호 안쪽(몸 쪽)에 오른쪽 맞춤 — 안쪽 호의 위아래 끝(cos55° × 52 ≈ 30px)보다 왼쪽
            _ammo = hud.Txt("Ammo", _root, new Vector2(0.5f, 0.5f), new Vector2(26f, 2f), new Vector2(160f, 44f), 34, TextAnchor.MiddleRight, Color.white, HUD.Weight.Bold);
            _ammo.rectTransform.pivot = new Vector2(1f, 0.5f);
            _ammo.supportRichText = true;
            _name = hud.Txt("Weapon", _root, new Vector2(0.5f, 0.5f), new Vector2(26f, 30f), new Vector2(220f, 24f), 17, TextAnchor.MiddleRight, new Color(1f, 1f, 1f, 0.8f), HUD.Weight.Title);
            _name.rectTransform.pivot = new Vector2(1f, 0.5f);
            _status = hud.Txt("Status", _root, new Vector2(0.5f, 0.5f), new Vector2(26f, -28f), new Vector2(220f, 22f), 16, TextAnchor.MiddleRight, new Color(1f, 0.45f, 0.4f), HUD.Weight.Title);
            _status.rectTransform.pivot = new Vector2(1f, 0.5f);
            _status.supportRichText = true;
            _reloadBar = hud.Bar("Reload", _root, new Vector2(0.5f, 0.5f), new Vector2(26f, -24f), new Vector2(84f, 4f), out _reloadFill);
            ((RectTransform)_reloadBar.transform).pivot = new Vector2(1f, 0.5f);
            _reloadBar.SetActive(false);
            foreach (Graphic g in new Graphic[] { _ammo, _name, _status, _reloadBar.GetComponent<Image>() }) Depth(g.rectTransform, -6f);

            foreach (Transform t in _go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
            _go.SetActive(false);
        }

        // 입체 관 하나 (z = 깊이, + = 카메라에서 멀리)
        GaugeTube Tube(string name, float radius, float thickness, Color color, float gloss, float z)
        {
            RectTransform rt = _hud.Rect(name, _root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(radius * 2f, radius * 2f));
            rt.gameObject.AddComponent<CanvasRenderer>();
            var tube = rt.gameObject.AddComponent<GaugeTube>();
            tube.radius = radius;
            tube.thickness = thickness;
            tube.half = Half;
            tube.gloss = gloss;
            tube.raycastTarget = false;
            tube.color = color;
            Depth(rt, z);
            return tube;
        }

        static void Depth(RectTransform rt, float z)
        {
            Vector3 p = rt.localPosition;
            rt.localPosition = new Vector3(p.x, p.y, z);
        }

        // 번짐: 관 둘레로 부드럽게 퍼지는 빛 고리를 Radial360 으로 채운다 (채우기 시작 = 아래 끝, 반시계)
        Image Glow(string name, float radius)
        {
            float size = (radius + Thick * 0.5f + GlowPad) * 2f + 4f;
            Image img = _hud.Img(name, _root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(size, size), Color.clear, GlowSprite(radius));
            img.type = Image.Type.Filled;
            img.fillMethod = Image.FillMethod.Radial360;
            img.fillOrigin = (int)Image.Origin360.Right;
            img.fillClockwise = false;
            img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -Half);
            Depth(img.rectTransform, 4f);
            return img;
        }

        static readonly System.Collections.Generic.Dictionary<float, Sprite> Glows = new System.Collections.Generic.Dictionary<float, Sprite>();

        // 번짐 고리 텍스처 (가우스, 반지름 ± GlowPad)
        static Sprite GlowSprite(float radius)
        {
            if (Glows.TryGetValue(radius, out Sprite s) && s != null) return s;
            float outerUi = radius + Thick * 0.5f + GlowPad, sizeUi = outerUi * 2f + 4f;
            int tex = Mathf.CeilToInt(sizeUi);
            float k = tex / sizeUi, mid = radius * k, sigma = GlowPad * 0.42f * k, c = (tex - 1) * 0.5f;
            var t = new Texture2D(tex, tex, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            var px = new Color32[tex * tex];
            for (int y = 0; y < tex; y++)
            for (int x = 0; x < tex; x++)
            {
                float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) - mid;
                float a = Mathf.Exp(-d * d / (2f * sigma * sigma));
                px[y * tex + x] = new Color32(255, 255, 255, (byte)(a * 255f));
            }
            t.SetPixels32(px);
            t.Apply();
            s = Sprite.Create(t, new Rect(0, 0, tex, tex), new Vector2(0.5f, 0.5f));
            Glows[radius] = s;
            return s;
        }

        static void SetGlow(Image glow, GaugeTube tube)
        {
            glow.fillAmount = tube.fill * Half * 2f / 360f;
            Color c = tube.color;
            c.a *= 0.3f;
            glow.color = c;
        }

        // hudVisible = HUD 캔버스가 켜져 있는가 (ESC 메뉴·메인 화면·로비 메뉴·애니메이션 편집기가 끔)
        public void Update(Survivor me, WeaponHandler weapons, ThirdPersonCamera cam, bool hudVisible, bool hidden)
        {
            SurvivorHealth h = me != null ? me.SurvivorHealth : null;
            bool show = hudVisible && !hidden && me != null && h != null && !h.IsDead && cam != null && cam.Cam != null;
            if (show) EnsureCamera(cam.Cam);
            if (!show || !Place(me, cam))
            {
                if (_go.activeSelf) _go.SetActive(false);
                _placed = false;
                return;
            }
            if (!_go.activeSelf) _go.SetActive(true);
            float pulse = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 5f));

            // 체력 (다운이면 다운 체력, 흑백이면 회색 깜빡임)
            if (h.IsIncapacitated)
            {
                _healthTemp.Set(0f, TempRed);
                _health.Set(h.IncapHealth / Mathf.Max(1f, h.MaxIncapHealth), new Color(0.85f, 0.1f, 0.08f, pulse));
            }
            else
            {
                _healthTemp.Set(h.Total / h.maxHealth, TempRed);
                _health.Set(h.Current / h.maxHealth, h.IsBlackAndWhite ? new Color(0.85f, 0.85f, 0.85f, pulse) : Red);
            }

            // 방어막: 체력 관 위에 덧씌움 (체력과 같은 눈금, 방탄복이 없거나 다운이면 없음)
            SurvivorInventory inv = me.Inventory;
            bool armor = inv != null && inv.MaxShield > 0f && !h.IsIncapacitated;
            _shield.Set(armor ? inv.Shield / h.maxHealth : 0f, ShieldBlue);

            // 스테미나 / 거치 무기 과열
            if (weapons != null && weapons.Mounted)
            {
                float heat = weapons.MountHeat;
                _stamina.Set(heat, weapons.MountOverheated ? new Color(1f, 0.25f, 0.2f, pulse) : heat > 0.6f ? new Color(1f, 0.6f, 0.2f) : new Color(1f, 1f, 1f, 0.9f));
            }
            else if (weapons != null)
            {
                float st = weapons.ArmStamina;
                _stamina.Set(st, weapons.ArmExhausted ? new Color(1f, 0.3f, 0.25f) : weapons.SteadyAim > 0.5f ? new Color(0.95f, 1f, 0.95f) : st < 0.3f ? new Color(1f, 0.65f, 0.25f) : Green);
            }
            else _stamina.Set(0f, Green);

            SetGlow(_staminaGlow, _stamina);
            SetGlow(_healthGlow, _health);
            UpdateAmmo(weapons);
            UpdateStatus(h);
        }

        void UpdateAmmo(WeaponHandler weapons)
        {
            MountedGun mount = weapons != null ? weapons.Mount : null;
            WeaponInstance w = weapons != null ? weapons.Current : null;
            WeaponData d = mount != null ? mount.Data : w != null ? w.data : null;
            // 무기를 바꾸면 이름을 2.5초 보여 주고 흐려진다
            if (d != _lastWeapon) { _lastWeapon = d; _nameUntil = Time.unscaledTime + 2.5f; }
            float nameA = Mathf.Clamp01((_nameUntil - Time.unscaledTime) / 0.6f);
            _name.enabled = d != null && nameA > 0f;
            if (_name.enabled) { _name.text = d.displayName; _name.color = new Color(1f, 1f, 1f, 0.8f * nameA); }

            bool reloading = false;
            if (mount != null && mount.Data != null)
            {
                bool over = weapons.MountOverheated;
                _ammo.text = over ? "<color=#ff5a4c>과열</color>" : $"∞<size=18><color=#ffffffaa>  열 {Mathf.RoundToInt(weapons.MountHeat * 100f)}%</color></size>";
            }
            else if (w == null || weapons.Holstered) _ammo.text = "";
            else if (w.data.melee) _ammo.text = "<size=22><color=#ffffffcc>근접</color></size>";
            else
            {
                bool low = w.magazine <= Mathf.Max(1, w.data.magazineSize / 5);
                string mag = low ? $"<color=#ff5a4c>{w.magazine}</color>" : w.magazine.ToString();
                string res = w.data.infiniteReserve ? "∞" : w.reserve.ToString();
                _ammo.text = $"{mag}<size=20><color=#ffffffb0> / {res}</color></size>";
                reloading = weapons.IsReloading;
                if (reloading) _reloadFill.fillAmount = weapons.ReloadProgress;
            }
            if (_reloadBar.activeSelf != reloading) _reloadBar.SetActive(reloading);
        }

        void UpdateStatus(SurvivorHealth h)
        {
            string s = h.IsPinned ? "잡힘" : h.IsIncapacitated ? "다운" : h.IsBiled ? "<color=#a6d65a>담즙</color>" : h.IsBlackAndWhite ? "<color=#cccccc>흑백</color>" : "";
            _status.enabled = s.Length > 0 && !_reloadBar.activeSelf;
            if (_status.enabled) _status.text = s;
        }

        // 게이지 카메라: 본 카메라 자식 오버레이 카메라 (레이어 UI 만, 후처리·그림자 없음, 깊이를 지우고 그림 → 늘 위에)
        void EnsureCamera(Camera main)
        {
            if (main == _main && _overlay != null) { SyncCamera(); return; }
            _main = main;
            if (_overlay == null)
            {
                var go = new GameObject("GaugeCamera");
                _overlay = go.AddComponent<Camera>();
                _overlay.cullingMask = 1 << Layer;
                _overlay.clearFlags = CameraClearFlags.Depth;
                UniversalAdditionalCameraData od = _overlay.GetUniversalAdditionalCameraData();
                od.renderType = CameraRenderType.Overlay;
                od.renderPostProcessing = false;
                od.renderShadows = false;
                od.antialiasing = AntialiasingMode.None;
                od.requiresColorOption = CameraOverrideOption.Off;
                od.requiresDepthOption = CameraOverrideOption.Off;
            }
            _overlay.transform.SetParent(main.transform, false);
            _overlay.transform.localPosition = Vector3.zero;
            _overlay.transform.localRotation = Quaternion.identity;
            main.cullingMask &= ~(1 << Layer);
            UniversalAdditionalCameraData md = main.GetUniversalAdditionalCameraData();
            if (md != null && !md.cameraStack.Contains(_overlay)) md.cameraStack.Add(_overlay);
            _canvas.worldCamera = _overlay;
            SyncCamera();
        }

        void SyncCamera()
        {
            _overlay.fieldOfView = _main.fieldOfView;
            _overlay.nearClipPlane = 0.02f;
            _overlay.farClipPlane = 60f;
        }

        // 월드 자리: 가슴 높이에서 카메라 오른쪽으로 SideOffset(m). 화면 안·조준점 아래(뷰포트 y ≤ 0.4)로 묶되 깊이는 그대로.
        // 어깨 너머 조준(몸이 화면 왼쪽 아래로 크게 빠짐)이면 조준 블렌드만큼 카메라 앞 1.2m 의 어깨 오른쪽 아래 자리로,
        // 조준경 시점이면 렌즈(화면 높이의 약 70%) 밖 왼쪽 아래. 몸 자리는 월드에서 살짝 늦게 따라가고(흔들림), 고정 자리는 카메라에 붙는다
        bool Place(Survivor me, ThirdPersonCamera tpc)
        {
            Camera c = tpc.Cam;
            Transform ct = c.transform;
            bool scope = ScopeView.I != null && ScopeView.I.Amount > 0.3f;
            float fixedW = scope ? 1f : Mathf.Clamp01(tpc.AimBlend * 1.4f);

            CharacterController cc = me.Motor != null ? me.Motor.Controller : null;
            float height = cc != null ? cc.height : 1.8f;
            float bottom = cc != null ? cc.center.y - cc.height * 0.5f : 0f;
            Vector3 right = ct.right;
            right.y = 0f;
            right = right.sqrMagnitude > 1e-4f ? right.normalized : me.transform.right;
            Vector3 body = me.transform.position + Vector3.up * (bottom + height * ChestRatio) + right * SideOffset;
            Vector3 v = c.WorldToViewportPoint(body);
            if (v.z < 0.3f) v.z = 0.3f;
            v.x = Mathf.Clamp(v.x, 0.1f, 0.88f);
            v.y = Mathf.Clamp(v.y, 0.1f, 0.4f);
            body = c.ViewportToWorldPoint(v);

            if (!_placed) { _pos = body; _vel = Vector3.zero; }
            else _pos = Vector3.SmoothDamp(_pos, body, ref _vel, Follow, Mathf.Infinity, Time.unscaledDeltaTime);

            Vector2 fv = scope ? new Vector2(0.255f, 0.195f) : new Vector2(0.43f, 0.3f);
            Vector3 fixedPos = c.ViewportToWorldPoint(new Vector3(fv.x, fv.y, 1.2f));
            Vector3 pos = Vector3.Lerp(_pos, fixedPos, fixedW);

            // 크기: 몸 자리 = 월드 크기 고정(화면 0.8~1.35배로 묶음), 고정 자리 = 화면 크기 그대로 (1080p 화면 px 1개의 월드 크기)
            float d = Mathf.Max(0.05f, Vector3.Distance(ct.position, pos));
            float perPx = 2f * d * Mathf.Tan(c.fieldOfView * 0.5f * Mathf.Deg2Rad) / 1080f;
            float bodyScale = Mathf.Clamp(WorldPerPx, perPx * MinScreen, perPx * MaxScreen);
            float scale = Mathf.Lerp(bodyScale, perPx, fixedW);

            // 방향: 카메라를 보되 기울임 (캔버스 앞면 = 카메라 → 캔버스 방향)
            Quaternion face = Quaternion.LookRotation(pos - ct.position, ct.up) * Quaternion.Euler(TiltPitch, TiltYaw, 0f);
            _rot = _placed ? Quaternion.Slerp(_rot, face, 1f - Mathf.Exp(-Time.unscaledDeltaTime / Follow)) : face;
            _placed = true;

            _root.SetPositionAndRotation(pos, _rot);
            _root.localScale = Vector3.one * scale;
            return true;
        }

        public string Describe()
        {
            Camera c = _main;
            Vector3 vp = c != null ? c.WorldToViewportPoint(_root.position) : Vector3.zero;
            bool stacked = c != null && _overlay != null && c.GetUniversalAdditionalCameraData().cameraStack.Contains(_overlay);
            return $"gauge on={_go.activeSelf} world={_root.position} viewport=({vp.x:0.00},{vp.y:0.00}) dist={vp.z:0.00} scale={_root.localScale.x * 1000f:0.00}mm/px " +
                $"cam={(_overlay != null ? "overlay" : "none")} stacked={stacked} " +
                $"st={_stamina.fill:0.00} hp={_health.fill:0.00} temp={_healthTemp.fill:0.00} shield={_shield.fill:0.00} ammo='{_ammo.text}' status='{(_status.enabled ? _status.text : "")}' reload={_reloadBar.activeSelf}";
        }
    }
}
