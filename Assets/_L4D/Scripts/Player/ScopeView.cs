using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace L4D
{
    // 조준경 시점 (각 피어 로컬, ThirdPersonCamera 가 카메라 오브젝트에 붙인다).
    // 조준경 무기(WeaponData.scoped)를 조준하면 어깨 너머 카메라가 조준경 눈 위치(총 모델 로컬 scopeEye)로 옮겨 가 총구 방향을 그대로 본다(1인칭).
    // 총은 여전히 마우스 조준점을 드래그로 따라가므로 시야도 같은 관성으로 따라오고, 반동·숨쉬기 흔들림·이동 보빙이 시야에 그대로 보인다.
    // 내 캐릭터는 지우고(ThirdPersonCamera.FadeSelf), 재장전·꺼내기·스프린트면 나온다.
    // PiP 렌즈 (2026-10-10, WeaponData.scopeLensRadius > 0): 본 카메라는 mainFov 로 조금만 줌하고, 확대는 렌즈 안에서만 —
    //   조준경 앞끝의 조준경 카메라가 scopeFov 로 렌더 텍스처에 그리고, 조준경 뒤끝의 원판 두 장(렌즈 = 렌더 텍스처, 십자선·렌즈 그늘)이 총에 붙어 보인다.
    //   렌즈 밖으로는 조준경 몸통과 주변이 보통 배율로 보인다. 조준경 카메라는 조준 중에만 켠다 (후처리는 본 카메라가 렌즈까지 한 번에)
    //   내 캐릭터는 지우지 않고 눈앞을 가리는 머리 뼈만 접는다 (keepArms — 팔·손·몸이 보임, 휴머노이드 모델이 없으면 예전처럼 총만 남기고 지움)
    // 렌즈 데이터가 없는 총은 예전 방식: 본 카메라를 scopeFov 로 줌하고 화면을 검은 테두리 + 십자선(코드로 만든 텍스처)으로 덮는다.
    // 실행 순서 130: WeaponHandler(100, 총구 방향) · SurvivorModel(120, 조준 피벗을 어깨로) 뒤, HUD(200) 앞
    [DefaultExecutionOrder(130)]
    public class ScopeView : MonoBehaviour
    {
        [Tooltip("눈을 조준경에 대는 시간 (초)")]
        public float enterTime = 0.18f;
        public float exitTime = 0.12f;
        [Tooltip("이 진행도부터 조준경 테두리가 짙어진다 (예전 방식)")]
        public float overlayStart = 0.7f;
        [Header("PiP 렌즈")]
        [Tooltip("조준경 시점의 본 카메라 시야각 — 줌은 최소로 (확대는 렌즈 안에서만)")]
        public float mainFov = 40f;
        [Tooltip("렌즈 렌더 텍스처 해상도 (정사각형)")]
        public int lensResolution = 1024;
        [Tooltip("렌즈 원판 반지름 = 조준경 단면 반지름 × 이 값 (테두리 금속이 조금 보이게)")]
        public float lensRadiusScale = 0.92f;
        [Tooltip("PiP 조준경 시점: 내 캐릭터를 지우지 않고 머리 뼈만 접는다 (팔·손·몸이 보인다). 끄면 총만 남기고 몸을 지움")]
        public bool keepArms = true;

        // 비교용 (DevTools.ScopeMode): 렌즈 데이터가 있어도 예전 방식 (본 카메라 전체 줌 + 덮개)
        public static bool ForceLegacy;

        public static ScopeView I { get; private set; }
        // 0 = 어깨 너머, 1 = 조준경 안
        public float Amount => _s;
        public bool Active => _s > 0.5f;

        ThirdPersonCamera _tps;
        WeaponData _data;
        float _s;
        CanvasGroup _overlay;
        static Texture2D _scopeTex, _reticleTex;
        static Mesh _disc;
        // PiP: 렌즈 원판·조준경 카메라는 지금 총 모델 아래 (총이 바뀌면 다시 만든다)
        Transform _lens;
        WeaponModel _lensFor;
        Camera _scopeCam;
        RenderTexture _rt;
        Material _lensMat, _reticleMat;
        // 접어 둔 내 머리 뼈와 원래 크기
        Transform _hiddenHead;
        Vector3 _headScale;

        // PiP 진단 (DevTools.Scope)
        public bool Pip => _lens != null && _lens.gameObject.activeSelf;
        public Camera ScopeCamera => _scopeCam;

        void Awake()
        {
            I = this;
            _tps = GetComponent<ThirdPersonCamera>();
        }

        void OnDestroy()
        {
            if (I == this) I = null;
            RestoreHead();
            if (_lens != null) Destroy(_lens.gameObject);
            if (_rt != null) { _rt.Release(); Destroy(_rt); }
            if (_lensMat != null) Destroy(_lensMat);
            if (_reticleMat != null) Destroy(_reticleMat);
        }

        void LateUpdate()
        {
            if (_tps == null) return;
            Survivor me = Survivor.Local;
            WeaponHandler w = me != null && _tps.ignoreRoot == me.transform ? me.Weapons : null;
            WeaponData d = w != null && w.Current != null ? w.Current.data : null;
            SurvivorHealth h = me != null ? me.SurvivorHealth : null;
            bool want = d != null && d.scoped && w.Model != null && _tps.IsAiming && !PauseMenu.BlocksInput &&
                        !w.IsReloading && !w.Holstered && !w.IsLowered && !w.IsDrawing && (h == null || (!h.IsDead && !h.IsIncapacitated));
            if (want) _data = d;
            _s = Mathf.MoveTowards(_s, want ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, want ? enterTime : exitTime));
            if (_data == null || w == null || w.Model == null) _s = 0f;
            _tps.ScopeAmount = _s;
            _tps.ScopeSensitivity = _data != null ? Mathf.Clamp(_data.scopeFov / Mathf.Max(1f, _tps.otsFov), 0.05f, 1f) : 1f;
            if (_s <= 0f)
            {
                ShowOverlay(0f);
                HideLens();
                RestoreHead();
                _tps.ScopeKeep = null;
                _tps.ScopeFadeSelf = true;
                return;
            }
            bool pip = !ForceLegacy && _data.scopeLensRadius > 0f && GameDatabase.I != null && GameDatabase.I.scopeLensMaterial != null && GameDatabase.I.scopeReticleMaterial != null;

            // 눈 = 총 모델의 조준경 뒤, 시선 = 조준 피벗 회전(롤 없음, 재장전·밀치기 기울기는 빼고)
            Vector3 eye = w.Model.transform.TransformPoint(_data.scopeEye);
            Quaternion rot = w.aimPivot.rotation;
            _tps.ScopeEye = eye;
            float e = _s * _s * (3f - 2f * _s);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, eye, e), Quaternion.Slerp(transform.rotation, rot, e));
            float fov0 = _tps.Cam.fieldOfView;
            float target = pip ? Mathf.Min(mainFov, fov0) : _data.scopeFov;
            _tps.Cam.fieldOfView = Mathf.Exp(Mathf.Lerp(Mathf.Log(fov0), Mathf.Log(Mathf.Max(1f, target)), e));
            // PiP: 머리 뼈만 접고 몸·팔은 그대로 (모델이 없거나 keepArms 를 끄면 몸을 지우되 조준경·렌즈가 붙은 총은 남김)
            bool headHidden = pip && keepArms && HideHead(me);
            if (!headHidden) RestoreHead();
            _tps.ScopeFadeSelf = !headHidden;
            _tps.ScopeKeep = pip && !headHidden ? w.Model.transform : null;
            if (pip)
            {
                ShowOverlay(0f);
                ShowLens(w.Model, _data);
            }
            else
            {
                HideLens();
                ShowOverlay(Mathf.InverseLerp(overlayStart, 1f, _s));
            }
        }

        // ---------------- PiP 렌즈 ----------------

        // 내 머리 뼈를 접는다 (머리·머리카락·헬멧이 눈앞을 가리지 않게). 크기 0 은 스키닝 행렬이 깨지므로 아주 작게. 휴머노이드 모델이 없으면 false
        bool HideHead(Survivor me)
        {
            SurvivorModel sm = me != null ? me.GetComponent<SurvivorModel>() : null;
            Animator a = sm != null && sm.HasModel ? sm.Animator : null;
            Transform head = a != null && a.isHuman ? a.GetBoneTransform(HumanBodyBones.Head) : null;
            if (head != _hiddenHead)
            {
                RestoreHead();
                if (head == null) return false;
                _hiddenHead = head;
                _headScale = head.localScale;
            }
            _hiddenHead.localScale = Vector3.one * 0.0001f;
            return true;
        }

        void RestoreHead()
        {
            if (_hiddenHead != null) _hiddenHead.localScale = _headScale;
            _hiddenHead = null;
        }

        void ShowLens(WeaponModel model, WeaponData d)
        {
            if (_lens == null || _lensFor != model) BuildLens(model, d);
            if (!_lens.gameObject.activeSelf) _lens.gameObject.SetActive(true);
            // 조준경 카메라는 본 카메라를 따라간다 (배경 = 안개 색, 시야 끝 = 안개로 정한 거리), 시야각 = 조준경 배율
            Camera main = _tps.Cam;
            _scopeCam.fieldOfView = Mathf.Max(1f, d.scopeFov);
            _scopeCam.farClipPlane = main.farClipPlane;
            _scopeCam.clearFlags = main.clearFlags;
            _scopeCam.backgroundColor = main.backgroundColor;
            _scopeCam.cullingMask = main.cullingMask;
            _scopeCam.depth = main.depth - 1f; // 같은 프레임에 본 카메라보다 먼저
        }

        void HideLens()
        {
            if (_lens != null && _lens.gameObject.activeSelf) _lens.gameObject.SetActive(false);
        }

        // 렌즈 원판(뒤끝, 눈 쪽을 향함) 2장 + 조준경 카메라(앞끝 1cm 앞)를 총 모델 아래에 — 총의 관성·반동·흔들림을 그대로 따라간다
        void BuildLens(WeaponModel model, WeaponData d)
        {
            if (_lens != null) Destroy(_lens.gameObject);
            _lensFor = model;
            var root = new GameObject("ScopeLens").transform;
            root.SetParent(model.transform, false);
            root.localPosition = d.scopeRear;
            root.localRotation = Quaternion.identity;
            _lens = root;
            int layer = model.gameObject.layer;
            GameDatabase db = GameDatabase.I;
            if (_rt == null)
            {
                _rt = new RenderTexture(lensResolution, lensResolution, 24, RenderTextureFormat.DefaultHDR) { name = "ScopeLens", antiAliasing = 1 };
                _rt.Create();
            }
            if (_lensMat == null)
            {
                _lensMat = new Material(db.scopeLensMaterial);
                _lensMat.SetTexture("_BaseMap", _rt);
            }
            if (_reticleMat == null)
            {
                _reticleMat = new Material(db.scopeReticleMaterial);
                _reticleMat.SetTexture("_BaseMap", ReticleTexture());
            }
            float r = d.scopeLensRadius * lensRadiusScale;
            Disc(root, "LensImage", -0.002f, r, _lensMat, layer);
            Disc(root, "LensReticle", -0.003f, r, _reticleMat, layer);

            var camGo = new GameObject("ScopeCamera");
            camGo.transform.SetParent(root, false);
            camGo.transform.localPosition = d.scopeFront - d.scopeRear + new Vector3(0f, 0f, 0.01f);
            camGo.transform.localRotation = Quaternion.identity;
            _scopeCam = camGo.AddComponent<Camera>();
            _scopeCam.nearClipPlane = 0.02f;
            _scopeCam.targetTexture = _rt;
            _scopeCam.allowMSAA = false;
            var urp = camGo.AddComponent<UniversalAdditionalCameraData>();
            urp.renderPostProcessing = false; // 후처리(색 보정·톤 매핑)는 렌즈를 그리는 본 카메라가 한 번에 (HDR 텍스처라 밝기가 그대로 넘어간다)
            urp.antialiasing = AntialiasingMode.None;
            urp.renderShadows = true;
        }

        static void Disc(Transform parent, string name, float z, float radius, Material mat, int layer)
        {
            var go = new GameObject(name, typeof(MeshFilter), typeof(MeshRenderer));
            go.layer = layer;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = new Vector3(0f, 0f, z);
            go.transform.localScale = new Vector3(radius, radius, 1f);
            go.GetComponent<MeshFilter>().sharedMesh = DiscMesh();
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            mr.receiveShadows = false;
            mr.lightProbeUsage = UnityEngine.Rendering.LightProbeUsage.Off;
            mr.reflectionProbeUsage = UnityEngine.Rendering.ReflectionProbeUsage.Off;
        }

        // 반지름 1 원판 (XY 평면, UV = 가운데 0.5 기준 원 — 렌더 텍스처를 그대로). 양면 머티리얼이라 감는 방향은 상관없다
        static Mesh DiscMesh()
        {
            if (_disc != null) return _disc;
            const int seg = 48;
            var v = new Vector3[seg + 1];
            var uv = new Vector2[seg + 1];
            var tri = new int[seg * 3];
            v[0] = Vector3.zero;
            uv[0] = new Vector2(0.5f, 0.5f);
            for (int i = 0; i < seg; i++)
            {
                float a = i * Mathf.PI * 2f / seg;
                v[i + 1] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                uv[i + 1] = new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a));
                tri[i * 3] = 0;
                tri[i * 3 + 1] = i + 1;
                tri[i * 3 + 2] = (i + 1) % seg + 1;
            }
            _disc = new Mesh { name = "ScopeDisc", vertices = v, uv = uv, triangles = tri };
            _disc.RecalculateNormals();
            _disc.RecalculateBounds();
            return _disc;
        }

        // 렌즈 위 십자선 텍스처: 가장자리 그늘 + 테두리 검은 고리 + 듀플렉스 십자선 + 가운데 점 (검정, 나머지는 투명)
        static Texture2D ReticleTexture()
        {
            if (_reticleTex != null) return _reticleTex;
            const int n = 1024;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, name = "ScopeReticle" };
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            float r = n * 0.5f;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = x - c, dy = y - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float rim = Mathf.InverseLerp(r * 0.72f, r * 0.97f, d);
                float a = Mathf.Max(rim * rim * 0.85f, Mathf.Clamp01((d - r * 0.965f) / 2f));
                float ax = Mathf.Abs(dx), ay = Mathf.Abs(dy);
                float thin = 1.6f, thick = 7f;
                float lineV = ax < (ay > r * 0.42f ? thick : thin) ? 1f : 0f;
                float lineH = ay < (ax > r * 0.42f ? thick : thin) ? 1f : 0f;
                a = Mathf.Max(a, Mathf.Max(lineV, lineH) * 0.95f);
                if (d < 4f) a = 1f;
                px[y * n + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(true, true);
            _reticleTex = tex;
            return tex;
        }

        void ShowOverlay(float a)
        {
            if (_overlay == null)
            {
                if (a <= 0f) return;
                BuildOverlay();
            }
            _overlay.alpha = a;
            bool on = a > 0f;
            if (_overlay.gameObject.activeSelf != on) _overlay.gameObject.SetActive(on);
        }

        // 화면 높이 정사각형 = 조준경 텍스처(원 밖 검정 + 안쪽 테두리 그늘 + 십자선), 좌우는 검은 판
        void BuildOverlay()
        {
            var go = new GameObject("ScopeOverlay", typeof(Canvas), typeof(CanvasScaler), typeof(CanvasGroup));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 5; // HUD(10) 아래: 탄약·프롬프트는 위에 보인다
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 1f;
            _overlay = go.GetComponent<CanvasGroup>();
            _overlay.blocksRaycasts = false;
            _overlay.interactable = false;

            var lens = new GameObject("Lens", typeof(RectTransform), typeof(RawImage));
            var lr = (RectTransform)lens.transform;
            lr.SetParent(go.transform, false);
            lr.anchorMin = lr.anchorMax = new Vector2(0.5f, 0.5f);
            lr.sizeDelta = new Vector2(1080f, 1080f);
            var raw = lens.GetComponent<RawImage>();
            raw.texture = ScopeTexture();
            raw.raycastTarget = false;
            Side(go.transform, 0f, -540f);
            Side(go.transform, 1f, 540f);
        }

        static void Side(Transform parent, float anchorX, float edge)
        {
            var g = new GameObject("Side", typeof(RectTransform), typeof(Image));
            var r = (RectTransform)g.transform;
            r.SetParent(parent, false);
            // 화면 가장자리 → 정사각형 가장자리 (가운데 기준 ±540)
            r.anchorMin = new Vector2(Mathf.Min(anchorX, 0.5f), 0f);
            r.anchorMax = new Vector2(Mathf.Max(anchorX, 0.5f), 1f);
            r.offsetMin = new Vector2(anchorX < 0.5f ? 0f : edge, 0f);
            r.offsetMax = new Vector2(anchorX < 0.5f ? edge : 0f, 0f);
            var img = g.GetComponent<Image>();
            img.color = Color.black;
            img.raycastTarget = false;
        }

        static Texture2D ScopeTexture()
        {
            if (_scopeTex != null) return _scopeTex;
            const int n = 1024;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "ScopeOverlay" };
            var px = new Color32[n * n];
            float c = (n - 1) * 0.5f;
            float r = n * 0.47f;
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float dx = x - c, dy = y - c;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                // 원 밖 검정 (가장자리 1.5px 부드럽게), 안쪽 테두리 그늘 (렌즈 가장자리)
                float outside = Mathf.Clamp01((d - r) / 1.5f + 0.5f);
                float rim = Mathf.InverseLerp(r * 0.8f, r, d);
                float a = Mathf.Max(outside, rim * rim * 0.75f);
                // 십자선: 가운데는 가는 선, 바깥 60% 부터는 굵은 기둥 (듀플렉스), 가운데 점
                float ax = Mathf.Abs(dx), ay = Mathf.Abs(dy);
                float thin = 1.1f, thick = 4.5f;
                float lineV = ax < (ay > r * 0.4f ? thick : thin) ? 1f : 0f;
                float lineH = ay < (ax > r * 0.4f ? thick : thin) ? 1f : 0f;
                float line = Mathf.Max(lineV, lineH) * (d < r ? 0.92f : 0f);
                if (d < 3f) line = 0.95f;
                a = Mathf.Max(a, line);
                px[y * n + x] = new Color32(0, 0, 0, (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f));
            }
            tex.SetPixels32(px);
            tex.Apply(false, true);
            _scopeTex = tex;
            return tex;
        }
    }
}
