using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 카메라가 연막 안에 있으면 화면을 연막 색으로 덮는다 (각 피어 로컬, 첫 연막이 생길 때 SmokeVolume 이 만든다).
    //   밖에서 연막을 보는 건 파티클이 가린다 — 이건 카메라가 구름 속에 들어가 파티클이 근평면에 잘릴 때를 위한 것.
    //   HUD 보다 아래 캔버스라 HUD·조준선은 그대로 보인다
    public class SmokeView : MonoBehaviour
    {
        static SmokeView _instance;
        Image _image;
        float _k;

        public static float Amount => _instance != null ? _instance._k : 0f;

        public static void Ensure()
        {
            if (_instance != null) return;
            var go = new GameObject("[SmokeView]");
            _instance = go.AddComponent<SmokeView>();
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = -20;
            var img = new GameObject("Fill").AddComponent<Image>();
            img.transform.SetParent(go.transform, false);
            img.raycastTarget = false;
            var rt = img.rectTransform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            img.color = new Color(0.6f, 0.6f, 0.62f, 0f);
            _instance._image = img;
        }

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        void LateUpdate()
        {
            Camera cam = Camera.main;
            float target = 0f;
            if (cam != null && SmokeVolume.Active.Count > 0)
            {
                Vector3 p = cam.transform.position;
                target = SmokeVolume.AnyContains(p) ? 1f : SmokeVolume.Obscuration(p, p + cam.transform.forward * 2.5f);
            }
            _k = Mathf.MoveTowards(_k, target, Time.deltaTime * 3f);
            if (_image == null) return;
            Color c = SmokeVolume.ViewTint;
            c.a = 0.9f * _k;
            _image.color = c;
            _image.enabled = _k > 0.001f;
        }
    }
}
