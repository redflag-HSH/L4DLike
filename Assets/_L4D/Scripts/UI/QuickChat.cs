using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 빠른 대화·핑 (2026-12-02, 모든 모드 — 근접 음성 채팅 대신): Z 짧게 = 조준한 곳에 핑("여기!") / Z 누르고 있기 = 6방향 휠 → 마우스로 고르고 떼면 보냄.
    //   받은 말은 왼쪽 아래 대화 줄(8초) + 말한 사람 머리 위 말풍선(3초), 핑은 화면 마커(8초) + 짧은 소리.
    //   모닥불(숨은 역할)에선 근처(NearRange)에 있는 사람만 듣는다 — 서버가 거리로 골라 보낸다 (NetEvents.ServerQuick)
    [DefaultExecutionOrder(207)]
    public class QuickChat : MonoBehaviour
    {
        public static readonly string[] Messages = { "이쪽으로!", "도와줘!", "장작이 필요해", "저 사람 수상해", "조심해!", "고마워" };
        public const byte PingMessage = 255;
        public const float NearRange = 30f;
        const float HoldToWheel = 0.22f;

        public static QuickChat I { get; private set; }
        // 휠이 열려 있으면 카메라를 돌리지 않는다 (마우스로 고른다)
        public static bool WheelOpen { get; private set; }

        RectTransform _root, _wheel;
        readonly Text[] _wheelText = new Text[6];
        readonly Image[] _wheelBack = new Image[6];
        Text _log;
        float _pressAt = -1f;
        Vector2 _pick;
        int _picked = -1;
        bool _built;

        struct Line { public string text; public float until; }
        readonly List<Line> _lines = new List<Line>();

        class Bubble { public Survivor who; public string text; public float until; public Text label; }
        readonly List<Bubble> _bubbles = new List<Bubble>();

        class Ping { public Vector3 point; public string who; public float until; public RectTransform rt; public Text label; public Image icon; }
        readonly List<Ping> _pings = new List<Ping>();

        void Awake() => I = this;

        void OnDestroy()
        {
            if (I == this) I = null;
            WheelOpen = false;
        }

        void Build(HUD hud)
        {
            _built = true;
            _root = hud.Root;
            _log = hud.Txt("ChatLog", _root, new Vector2(0f, 0f), new Vector2(24f, 210f), new Vector2(520f, 170f), 19, TextAnchor.LowerLeft, Color.white, HUD.Weight.Title);
            _log.rectTransform.pivot = new Vector2(0f, 0f);
            _log.supportRichText = true;
            _log.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.85f);
            _wheel = hud.Rect("ChatWheel", _root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(420f, 420f));
            for (int i = 0; i < Messages.Length; i++)
            {
                float a = (90f - i * 60f) * Mathf.Deg2Rad;
                Vector2 p = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 150f;
                _wheelBack[i] = hud.Img("WheelItem", _wheel, new Vector2(0.5f, 0.5f), p, new Vector2(170f, 44f), new Color(0f, 0f, 0f, 0.55f), HUD.WhiteSprite);
                _wheelText[i] = hud.Txt("WheelText", _wheel, new Vector2(0.5f, 0.5f), p, new Vector2(170f, 44f), 20, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Bold);
            }
            Text hint = hud.Txt("WheelHint", _wheel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(240f, 50f), 16, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.75f), HUD.Weight.Title);
            hint.text = "마우스로 고르고\n키를 떼면 보낸다";
            _wheel.gameObject.SetActive(false);
        }

        void Update()
        {
            HUD hud = HUD.I;
            if (hud == null || hud.Root == null) return;
            if (!_built) Build(hud);
            UpdateInput();
            UpdateLog();
            UpdateBubbles(hud);
            UpdatePings(hud);
        }

        bool CanTalk(Survivor me) =>
            me != null && me.IsAlive && !PauseMenu.BlocksInput && !LockpickGame.Active && InventoryView.Amount < 0.01f && !FrontEndMenu.Active;

        void UpdateInput()
        {
            GameInput input = GameInput.I;
            Survivor me = Survivor.Local;
            if (!CanTalk(me))
            {
                _pressAt = -1f;
                SetWheel(false);
                return;
            }
            if (input.Pressed(input.Ping))
            {
                _pressAt = Time.unscaledTime;
                _pick = Vector2.zero;
                _picked = -1;
            }
            if (_pressAt < 0f) return;
            bool held = input.Held(input.Ping);
            if (held && !WheelOpen && Time.unscaledTime - _pressAt >= HoldToWheel) SetWheel(true);
            if (WheelOpen)
            {
                _pick += input.LookDelta;
                if (_pick.sqrMagnitude > 64f)
                {
                    float ang = Mathf.Atan2(_pick.y, _pick.x) * Mathf.Rad2Deg; // 0 = 오른쪽, 90 = 위
                    _picked = Mathf.RoundToInt(Mathf.Repeat(90f - ang, 360f) / 60f) % Messages.Length;
                }
                for (int i = 0; i < Messages.Length; i++)
                {
                    bool on = i == _picked;
                    _wheelText[i].text = Messages[i];
                    _wheelText[i].color = on ? new Color(1f, 0.85f, 0.4f) : Color.white;
                    _wheelBack[i].color = on ? new Color(0.25f, 0.2f, 0.05f, 0.8f) : new Color(0f, 0f, 0f, 0.55f);
                }
            }
            if (held) return;
            // 뗌: 휠이면 고른 말, 짧게면 핑
            if (WheelOpen)
            {
                if (_picked >= 0) Send(me, (byte)_picked, AimPoint(me));
            }
            else Send(me, PingMessage, AimPoint(me));
            _pressAt = -1f;
            SetWheel(false);
        }

        void SetWheel(bool open)
        {
            if (WheelOpen == open) return;
            WheelOpen = open;
            if (_wheel != null) _wheel.gameObject.SetActive(open);
        }

        static Vector3 AimPoint(Survivor me)
        {
            Camera cam = HUD.I != null && HUD.I.cam != null ? HUD.I.cam.GetComponent<Camera>() : Camera.main;
            if (cam == null) return me.HeadPosition;
            Ray r = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            int mask = Layers.EnvironmentMask | (1 << Layers.Infected) | (1 << Layers.Survivor);
            return Physics.Raycast(r, out RaycastHit hit, 150f, mask, QueryTriggerInteraction.Ignore) && !hit.transform.IsChildOf(me.transform)
                ? hit.point : r.GetPoint(40f);
        }

        static void Send(Survivor me, byte msg, Vector3 point)
        {
            NetEvents ev = NetEvents.I;
            if (ev != null) ev.SendQuick(me, msg, point);
            else Receive(me.Slot, msg, point); // 오프라인
        }

        // ---------------- 받기 (모든 피어 — NetEvents 가 부른다) ----------------

        public static void Receive(int slot, byte msg, Vector3 point)
        {
            QuickChat q = I;
            if (q == null) return;
            Survivor who = Survivor.BySlot(slot);
            string name = who != null ? PvpFeed.NameOf(who) : $"슬롯 {slot}";
            Color c = who != null ? who.color : Color.white;
            string hex = ColorUtility.ToHtmlStringRGB(Color.Lerp(c, Color.white, 0.35f));
            if (msg == PingMessage)
            {
                q._lines.Add(new Line { text = $"<color=#{hex}>{name}</color>: 여기!", until = Time.time + 8f });
                q._pings.Add(new Ping { point = point, who = name, until = Time.time + 8f });
            }
            else if (msg < Messages.Length)
            {
                q._lines.Add(new Line { text = $"<color=#{hex}>{name}</color>: {Messages[msg]}", until = Time.time + 8f });
                if (who != null) q._bubbles.Add(new Bubble { who = who, text = Messages[msg], until = Time.time + 3f });
            }
            while (q._lines.Count > 6) q._lines.RemoveAt(0);
            if (Sfx.Bank != null && Sfx.Bank.uiHeadshot != null) Sfx.Play2D(Sfx.Bank.uiHeadshot, 0.35f, msg == PingMessage ? 1.35f : 1.1f);
        }

        void UpdateLog()
        {
            float now = Time.time;
            _lines.RemoveAll(l => l.until < now);
            var sb = new System.Text.StringBuilder();
            foreach (Line l in _lines) sb.Append(l.text).Append('\n');
            _log.text = sb.ToString().TrimEnd();
        }

        void UpdateBubbles(HUD hud)
        {
            Camera cam = hud.cam != null ? hud.cam.GetComponent<Camera>() : Camera.main;
            float now = Time.time;
            for (int i = _bubbles.Count - 1; i >= 0; i--)
            {
                Bubble b = _bubbles[i];
                bool alive = b.until > now && b.who != null && cam != null;
                if (alive && b.label == null)
                {
                    b.label = hud.Txt("Bubble", _root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(260f, 36f), 20, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Bold);
                    b.label.gameObject.AddComponent<Outline>().effectColor = new Color(0f, 0f, 0f, 0.85f);
                }
                if (!alive)
                {
                    if (b.label != null) Destroy(b.label.gameObject);
                    _bubbles.RemoveAt(i);
                    continue;
                }
                Vector3 sp = cam.WorldToScreenPoint(b.who.HeadPosition + Vector3.up * 0.55f);
                bool show = sp.z > 0f && b.who != Survivor.Local;
                b.label.gameObject.SetActive(show);
                if (!show) continue;
                Vector2 size = _root.rect.size;
                b.label.rectTransform.anchoredPosition = new Vector2(sp.x / Screen.width * size.x - size.x * 0.5f, sp.y / Screen.height * size.y - size.y * 0.5f);
                b.label.text = $"\"{b.text}\"";
            }
        }

        void UpdatePings(HUD hud)
        {
            Camera cam = hud.cam != null ? hud.cam.GetComponent<Camera>() : Camera.main;
            float now = Time.time;
            Survivor me = Survivor.Local;
            for (int i = _pings.Count - 1; i >= 0; i--)
            {
                Ping p = _pings[i];
                if (p.until < now || cam == null)
                {
                    if (p.rt != null) Destroy(p.rt.gameObject);
                    if (p.label != null) Destroy(p.label.gameObject);
                    _pings.RemoveAt(i);
                    continue;
                }
                if (p.rt == null)
                {
                    p.rt = UIKit.Rect(_root, "Ping", Vector2.zero, new Vector2(18f, 18f));
                    p.icon = p.rt.gameObject.AddComponent<Image>();
                    p.icon.raycastTarget = false;
                    p.rt.localRotation = Quaternion.Euler(0f, 0f, 45f);
                    p.label = UIKit.Label(_root, "", Vector2.zero, new Vector2(220f, 46f), 16, UIKit.Bold, Color.white, TextAnchor.UpperCenter);
                    p.label.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
                }
                Vector2 size = _root.rect.size;
                Vector3 sp = cam.WorldToScreenPoint(p.point);
                bool behind = sp.z < 0f;
                if (behind) sp = new Vector3(Screen.width - sp.x, Screen.height - sp.y, -sp.z);
                Vector2 local = new Vector2(sp.x / Screen.width * size.x - size.x * 0.5f, sp.y / Screen.height * size.y - size.y * 0.5f);
                float mx = size.x * 0.5f - 50f, my = size.y * 0.5f - 60f;
                if (behind || Mathf.Abs(local.x) > mx || Mathf.Abs(local.y) > my)
                {
                    if (behind && local.y > -my) local.y = -my;
                    float k = Mathf.Min(mx / Mathf.Max(0.001f, Mathf.Abs(local.x)), my / Mathf.Max(0.001f, Mathf.Abs(local.y)));
                    local *= Mathf.Min(1f, k);
                }
                float pulse = 0.75f + 0.25f * Mathf.Sin(now * 8f);
                p.rt.anchoredPosition = local;
                p.icon.color = new Color(0.4f, 0.95f, 1f, pulse);
                p.label.rectTransform.anchoredPosition = local + new Vector2(0f, -34f);
                float dist = me != null ? Vector3.Distance(me.Position, p.point) : 0f;
                p.label.text = $"{p.who}: 여기!\n{Mathf.RoundToInt(dist)}m";
            }
        }
    }
}
