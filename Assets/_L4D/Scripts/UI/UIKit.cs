using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace L4D
{
    // 코드로 만드는 uGUI 공용 부품 (메뉴/설정 화면). 기준 해상도 1920x1080, 기본 앵커는 화면/부모 중앙.
    public static class UIKit
    {
        static Font _regular, _bold, _title;

        public static Font Regular { get { LoadFonts(); return _regular; } }
        public static Font Bold { get { LoadFonts(); return _bold; } }
        public static Font Title { get { LoadFonts(); return _title; } }

        public static readonly Color PanelColor = new Color(0.05f, 0.06f, 0.07f, 1f);
        public static readonly Color ButtonColor = new Color(0.22f, 0.25f, 0.28f, 0.95f);
        public static readonly Color AccentColor = new Color(1f, 0.82f, 0.45f);

        static void LoadFonts()
        {
            if (_regular != null) return;
            GameDatabase db = GameDatabase.I;
            _regular = db != null && db.uiFont != null ? db.uiFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _bold = db != null && db.uiFontBold != null ? db.uiFontBold : _regular;
            _title = db != null && db.uiFontTitle != null ? db.uiFontTitle : _bold;
        }

        public static void EnsureEventSystem()
        {
            if (Object.FindAnyObjectByType<EventSystem>() != null) return;
            new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        }

        public static Canvas CreateCanvas(Transform parent, string name, int sortingOrder)
        {
            var go = new GameObject(name, typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.transform.SetParent(parent, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = sortingOrder;
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            return canvas;
        }

        public static RectTransform Rect(Transform parent, string name, Vector2 pos, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        public static Image Panel(Transform parent, Vector2 pos, Vector2 size, Color color, string name = "Panel")
        {
            var img = Rect(parent, name, pos, size).gameObject.AddComponent<Image>();
            img.color = color;
            return img;
        }

        public static Image FullScreen(Transform parent, Color color)
        {
            Image img = Panel(parent, Vector2.zero, Vector2.zero, color, "Dim");
            img.rectTransform.anchorMin = Vector2.zero;
            img.rectTransform.anchorMax = Vector2.one;
            return img;
        }

        public static Text Label(Transform parent, string text, Vector2 pos, Vector2 size, int fontSize, Font font, Color color,
                                 TextAnchor align = TextAnchor.MiddleCenter)
        {
            var t = Rect(parent, "Label", pos, size).gameObject.AddComponent<Text>();
            t.font = font != null ? font : Regular;
            t.fontSize = fontSize;
            t.alignment = align;
            t.color = color;
            t.text = text;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        public static Button Button(Transform parent, string text, Vector2 pos, Vector2 size, UnityAction onClick, int fontSize = 0)
        {
            Image bg = Panel(parent, pos, size, ButtonColor, "Button");
            var b = bg.gameObject.AddComponent<Button>();
            ColorBlock c = b.colors;
            c.highlightedColor = new Color(1.35f, 1.35f, 1.35f);
            c.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            c.selectedColor = new Color(1.15f, 1.15f, 1.15f);
            c.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            b.colors = c;
            if (onClick != null) b.onClick.AddListener(onClick);
            Text t = Label(bg.transform, text, Vector2.zero, size, fontSize > 0 ? fontSize : Mathf.RoundToInt(size.y * 0.46f), Title, Color.white);
            t.rectTransform.sizeDelta = size;
            return b;
        }

        public static Text ButtonText(Button b) => b.GetComponentInChildren<Text>();

        // 가로 슬라이더 (배경 + 채움 + 손잡이)
        public static Slider Slider(Transform parent, Vector2 pos, Vector2 size, float min, float max, float value, UnityAction<float> onChange)
        {
            RectTransform root = Rect(parent, "Slider", pos, size);
            var slider = root.gameObject.AddComponent<Slider>();

            Image bg = Panel(root, Vector2.zero, new Vector2(0f, 10f), new Color(0.3f, 0.32f, 0.35f, 1f), "Background");
            bg.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            bg.rectTransform.anchorMax = new Vector2(1f, 0.5f);

            RectTransform fillArea = Rect(root, "Fill Area", Vector2.zero, new Vector2(-16f, 10f));
            fillArea.anchorMin = new Vector2(0f, 0.5f);
            fillArea.anchorMax = new Vector2(1f, 0.5f);
            Image fill = Panel(fillArea, Vector2.zero, Vector2.zero, AccentColor, "Fill");
            fill.rectTransform.anchorMin = Vector2.zero;
            fill.rectTransform.anchorMax = new Vector2(0f, 1f);
            fill.rectTransform.sizeDelta = new Vector2(8f, 0f);

            RectTransform handleArea = Rect(root, "Handle Slide Area", Vector2.zero, new Vector2(-16f, 0f));
            handleArea.anchorMin = Vector2.zero;
            handleArea.anchorMax = Vector2.one;
            Image handle = Panel(handleArea, Vector2.zero, new Vector2(16f, 0f), Color.white, "Handle");
            handle.rectTransform.anchorMin = new Vector2(0f, 0f);
            handle.rectTransform.anchorMax = new Vector2(0f, 1f);

            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = UnityEngine.UI.Slider.Direction.LeftToRight;
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(value);
            if (onChange != null) slider.onValueChanged.AddListener(onChange);
            return slider;
        }

        public static Toggle Toggle(Transform parent, Vector2 pos, bool value, UnityAction<bool> onChange)
        {
            Image bg = Panel(parent, pos, new Vector2(36f, 36f), new Color(0.3f, 0.32f, 0.35f, 1f), "Toggle");
            var toggle = bg.gameObject.AddComponent<Toggle>();
            Image check = Panel(bg.transform, Vector2.zero, new Vector2(22f, 22f), AccentColor, "Checkmark");
            toggle.targetGraphic = bg;
            toggle.graphic = check;
            toggle.SetIsOnWithoutNotify(value);
            if (onChange != null) toggle.onValueChanged.AddListener(onChange);
            return toggle;
        }
    }
}
