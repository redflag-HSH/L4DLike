using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 조준경 시점 (각 피어 로컬, ThirdPersonCamera 가 카메라 오브젝트에 붙인다).
    // 조준경 무기(WeaponData.scoped)를 조준하면 어깨 너머 카메라가 조준경 눈 위치(총 모델 로컬 scopeEye)로 옮겨 가 총구 방향을 그대로 본다(1인칭).
    // 총은 여전히 마우스 조준점을 드래그로 따라가므로 시야도 같은 관성으로 따라오고, 반동·숨쉬기 흔들림·이동 보빙이 시야에 그대로 보인다.
    // 내 캐릭터는 지우고(ThirdPersonCamera.FadeSelf), 화면은 검은 테두리 + 십자선(코드로 만든 텍스처)으로 덮는다. 재장전·꺼내기·스프린트면 나온다.
    // 실행 순서 130: WeaponHandler(100, 총구 방향) · SurvivorModel(120, 조준 피벗을 어깨로) 뒤, HUD(200) 앞
    [DefaultExecutionOrder(130)]
    public class ScopeView : MonoBehaviour
    {
        [Tooltip("눈을 조준경에 대는 시간 (초)")]
        public float enterTime = 0.18f;
        public float exitTime = 0.12f;
        [Tooltip("이 진행도부터 조준경 테두리가 짙어진다")]
        public float overlayStart = 0.7f;

        public static ScopeView I { get; private set; }
        // 0 = 어깨 너머, 1 = 조준경 안
        public float Amount => _s;
        public bool Active => _s > 0.5f;

        ThirdPersonCamera _tps;
        WeaponData _data;
        float _s;
        CanvasGroup _overlay;
        static Texture2D _scopeTex;

        void Awake()
        {
            I = this;
            _tps = GetComponent<ThirdPersonCamera>();
        }

        void OnDestroy()
        {
            if (I == this) I = null;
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
                return;
            }

            // 눈 = 총 모델의 조준경 뒤, 시선 = 조준 피벗 회전(롤 없음, 재장전·밀치기 기울기는 빼고)
            Vector3 eye = w.Model.transform.TransformPoint(_data.scopeEye);
            Quaternion rot = w.aimPivot.rotation;
            _tps.ScopeEye = eye;
            float e = _s * _s * (3f - 2f * _s);
            transform.SetPositionAndRotation(Vector3.Lerp(transform.position, eye, e), Quaternion.Slerp(transform.rotation, rot, e));
            float fov0 = _tps.Cam.fieldOfView;
            _tps.Cam.fieldOfView = Mathf.Exp(Mathf.Lerp(Mathf.Log(fov0), Mathf.Log(Mathf.Max(1f, _data.scopeFov)), e));
            ShowOverlay(Mathf.InverseLerp(overlayStart, 1f, _s));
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
