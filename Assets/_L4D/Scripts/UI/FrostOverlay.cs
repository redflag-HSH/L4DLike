using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 동상 오버랩 (2026-12-02, Project SDS 의 동상 오버랩을 옮김 — 각 피어 로컬, 일반 클래스: HoldoutHUD 가 만들고 갱신한다)
    //   SDS 는 동상 진행도로 오버랩 머티리얼의 비네트 지수(_vignettePow 15 → 0)를 낮춰 화면 가장자리부터 서리를 덮었다.
    //   여기서는 화면 전체 RawImage + L4D/FrostOverlay 셰이더(울퉁불퉁한 서리 경계가 안으로 밀려 들어오고, 얼음 결정 가지가 경계보다 먼저 자란다)
    //   + 서리 무늬 텍스처 (GameDatabase — Editor/FrostOverlayFactory)
    //   캔버스 순서 6 = 조준경 화면(5) 위 · HUD(10) 아래 → HUD 글자·게이지는 서리 위에 보인다
    //   진행도 = 내 체온: 50%(춥다)에서 시작 → 25%(동상) 0.44 → 0.5%(얼어붙는 중) 1 + 맥박. 서리는 천천히 자라고(초당 0.25) 불을 쬐면 녹고(0.5) 죽거나 경기가 끝나면 바로 걷힌다(2)
    public class FrostOverlay
    {
        public static float DevOverride = -1f; // DevTools.Frost — 진행도 강제 (-1 = 체온대로)

        public float Shown { get; private set; }
        public float Target { get; private set; }
        public bool Ready => _go != null;

        static readonly int AmountId = Shader.PropertyToID("_Amount");
        static readonly int PulseId = Shader.PropertyToID("_Pulse");
        static readonly int AspectId = Shader.PropertyToID("_Aspect");

        readonly GameObject _go;
        readonly Material _mat;

        public FrostOverlay()
        {
            GameDatabase db = GameDatabase.I;
            if (db == null || db.frostOverlayShader == null || db.frostOverlayTexture == null) return;
            _go = new GameObject("FrostOverlay", typeof(Canvas));
            var canvas = _go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 6;
            var child = new GameObject("Frost", typeof(RectTransform), typeof(RawImage));
            child.transform.SetParent(_go.transform, false);
            var rt = (RectTransform)child.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            var img = child.GetComponent<RawImage>();
            img.raycastTarget = false;
            _mat = new Material(db.frostOverlayShader) { name = "FrostOverlay (runtime)" };
            img.material = _mat;
            img.texture = db.frostOverlayTexture;
            _go.SetActive(false);
        }

        // warmth: 내 체온 0~100 (보여 줄 생존자가 없으면 음수 — 바로 걷힌다), freezing: 얼어붙는 중(체온 0) → 최대 + 맥박
        public void Update(float warmth, bool freezing)
        {
            if (_go == null) return;
            float target = warmth < 0f ? 0f : Mathf.Clamp01((50f - warmth) / 50f) * 0.88f + (freezing ? 0.12f : 0f);
            if (DevOverride >= 0f) target = DevOverride;
            Target = target;
            if (DevOverride >= 0f) Shown = target;
            else
            {
                float rate = target > Shown ? 0.25f : warmth < 0f ? 2f : 0.5f;
                Shown = Mathf.MoveTowards(Shown, target, Time.deltaTime * rate);
            }
            bool on = Shown > 0.002f;
            if (_go.activeSelf != on) _go.SetActive(on);
            if (!on) return;
            bool pulsing = freezing || (DevOverride >= 0.999f);
            _mat.SetFloat(AmountId, Shown);
            _mat.SetFloat(PulseId, pulsing ? 0.5f + 0.5f * Mathf.Sin(Time.time * 2.4f) : 0f);
            _mat.SetFloat(AspectId, Screen.height > 0 ? (float)Screen.width / Screen.height : 1.7777f);
        }

        public void Destroy()
        {
            if (_go != null) Object.Destroy(_go);
            if (_mat != null) Object.Destroy(_mat);
        }
    }
}
