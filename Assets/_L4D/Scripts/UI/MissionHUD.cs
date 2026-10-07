using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 오픈 미션 HUD (로컬): 왼쪽 위 목표 목록 + 화면 마커(목표/탈출 지점 방향·거리, 화면 밖이면 가장자리에 고정).
    // HUD 캔버스 아래에 만들어 ESC 메뉴/사망 시 HUD 와 함께 숨는다. 복제된 목표 상태만 읽으므로 모든 피어에서 같다.
    [DefaultExecutionOrder(205)]
    public class MissionHUD : MonoBehaviour
    {
        static readonly Color Pending = new Color(1f, 1f, 1f, 0.92f);
        static readonly Color Active = new Color(1f, 0.82f, 0.4f);
        static readonly Color Done = new Color(0.65f, 0.7f, 0.65f, 0.7f);
        static readonly Color ObjectiveColor = new Color(1f, 0.78f, 0.25f);
        static readonly Color ExtractColor = new Color(0.45f, 1f, 0.55f);

        class Marker
        {
            public RectTransform rt;
            public Image icon;
            public Text label;
        }

        RectTransform _panel;
        Text _header;
        readonly List<Text> _lines = new List<Text>();
        readonly List<Marker> _markers = new List<Marker>();
        readonly List<Vector2> _placed = new List<Vector2>();
        RectTransform _root;
        Font _font, _bold;
        bool _built;

        void LateUpdate()
        {
            OpenMission m = OpenMission.I;
            HUD hud = HUD.I;
            if (m == null || hud == null || hud.Root == null) return;
            if (!_built) Build(hud);

            bool over = GameFlow.I != null && GameFlow.I.IsGameOver;
            _panel.gameObject.SetActive(!over);
            UpdateList(m);
            UpdateMarkers(m, hud, !over);
        }

        void Build(HUD hud)
        {
            _built = true;
            _root = hud.Root;
            _font = hud.Font;
            _bold = hud.FontBold;
            _panel = UIKit.Rect(_root, "MissionPanel", Vector2.zero, new Vector2(560f, 260f));
            _panel.anchorMin = _panel.anchorMax = new Vector2(0f, 1f);
            _panel.pivot = new Vector2(0f, 1f);
            _panel.anchoredPosition = new Vector2(36f, -30f);
            _header = UIKit.Label(_panel, "", new Vector2(0f, 0f), new Vector2(560f, 34f), 24, _bold, new Color(1f, 0.85f, 0.5f), TextAnchor.UpperLeft);
            Pin(_header.rectTransform, 0f);
        }

        static void Pin(RectTransform rt, float y)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(0f, y);
        }

        Text Line(int i)
        {
            while (_lines.Count <= i)
            {
                Text t = UIKit.Label(_panel, "", Vector2.zero, new Vector2(560f, 30f), 22, _font, Pending, TextAnchor.UpperLeft);
                t.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.7f);
                Pin(t.rectTransform, -40f - _lines.Count * 30f);
                _lines.Add(t);
            }
            return _lines[i];
        }

        void UpdateList(OpenMission m)
        {
            _header.text = $"오픈 미션 · {m.title}   목표 {m.DoneCount}/{m.objectives.Length}";
            int n = 0;
            foreach (MissionObjective o in m.objectives)
            {
                if (o == null) continue;
                Text t = Line(n++);
                switch (o.CurrentState)
                {
                    case MissionObjective.State.Done:
                        t.text = $"■ {o.title}";
                        t.color = Done;
                        break;
                    case MissionObjective.State.Defending:
                        t.text = $"▶ {o.title}  {Mathf.FloorToInt(o.Progress01 * 100f)}%{(o.Stalled ? "  (멈춤 · 가까이!)" : "")}";
                        t.color = Active;
                        break;
                    default:
                        t.text = $"□ {o.title}";
                        t.color = Pending;
                        break;
                }
            }
            if (m.AllObjectivesDone)
            {
                Text t = Line(n++);
                t.text = ExtractionLine(m, out bool finished);
                t.color = finished ? Done : ExtractColor;
            }
            for (int i = n; i < _lines.Count; i++) _lines[i].text = "";
        }

        static string ExtractionLine(OpenMission m, out bool finished)
        {
            finished = false;
            FinaleController f = m.extraction;
            if (f == null) return $"▶ {m.extractionTitle}";
            switch (f.CurrentPhase)
            {
                case FinaleController.Phase.Waiting: return $"▶ {m.extractionTitle}";
                case FinaleController.Phase.Horde1:
                case FinaleController.Phase.Horde2:
                    int s = Mathf.CeilToInt(f.PhaseRemaining);
                    return $"▶ {f.vehicleName}가 올 때까지 버텨라  {s / 60}:{s % 60:00}";
                case FinaleController.Phase.Tank1:
                case FinaleController.Phase.Tank2:
                    return "▶ 탱크를 막아내라!";
                case FinaleController.Phase.Rescue:
                    return f.RescueArrived ? $"▶ {f.vehicleName}에 탑승하라! (착륙 지점에 모두 모여라)" : $"▶ {f.vehicleName} 접근 중... 버텨라";
                default:
                    finished = true;
                    return "■ 탈출";
            }
        }

        Marker GetMarker(int i)
        {
            while (_markers.Count <= i)
            {
                var mk = new Marker();
                mk.rt = UIKit.Rect(_root, "MissionMarker", Vector2.zero, new Vector2(30f, 30f));
                mk.icon = mk.rt.gameObject.AddComponent<Image>();
                mk.icon.raycastTarget = false;
                mk.rt.localRotation = Quaternion.Euler(0f, 0f, 45f);
                mk.label = UIKit.Label(_root, "", Vector2.zero, new Vector2(260f, 60f), 20, _bold, Color.white, TextAnchor.UpperCenter);
                mk.label.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
                _markers.Add(mk);
            }
            return _markers[i];
        }

        void UpdateMarkers(OpenMission m, HUD hud, bool visible)
        {
            Camera cam = hud.cam != null ? hud.cam.GetComponent<Camera>() : Camera.main;
            Survivor me = Survivor.Local;
            int n = 0;
            _placed.Clear();
            if (visible && cam != null)
            {
                foreach (MissionObjective o in m.objectives)
                {
                    if (o == null || o.IsDone) continue;
                    string extra = o.CurrentState == MissionObjective.State.Defending ? $" {Mathf.FloorToInt(o.Progress01 * 100f)}%" : "";
                    Place(GetMarker(n++), cam, me, o.MarkerPosition, o.markerName + extra, ObjectiveColor);
                }
                FinaleController f = m.extraction;
                if (m.AllObjectivesDone && m.extractionPoint != null && (f == null || f.CurrentPhase != FinaleController.Phase.Escaped))
                    Place(GetMarker(n++), cam, me, m.extractionPoint.position, m.extractionName, ExtractColor);
            }
            for (int i = n; i < _markers.Count; i++)
            {
                _markers[i].rt.gameObject.SetActive(false);
                _markers[i].label.gameObject.SetActive(false);
            }
        }

        // 월드 → 캔버스 좌표. 카메라 뒤거나 화면 밖이면 중앙에서 그 방향으로 가장자리에 붙인다
        void Place(Marker mk, Camera cam, Survivor me, Vector3 world, string name, Color color)
        {
            mk.rt.gameObject.SetActive(true);
            mk.label.gameObject.SetActive(true);
            Vector2 size = _root.rect.size;
            Vector3 sp = cam.WorldToScreenPoint(world);
            bool behind = sp.z < 0f;
            if (behind) sp = new Vector3(Screen.width - sp.x, Screen.height - sp.y, -sp.z);
            Vector2 local = new Vector2(sp.x / Screen.width * size.x - size.x * 0.5f, sp.y / Screen.height * size.y - size.y * 0.5f);
            float mx = size.x * 0.5f - 60f, my = size.y * 0.5f - 70f;
            bool off = behind || Mathf.Abs(local.x) > mx || Mathf.Abs(local.y) > my;
            if (off)
            {
                if (behind && local.y > -my) local.y = -my; // 뒤쪽은 아래 가장자리 쪽으로
                float k = Mathf.Min(mx / Mathf.Max(0.001f, Mathf.Abs(local.x)), my / Mathf.Max(0.001f, Mathf.Abs(local.y)));
                local *= Mathf.Min(1f, k);
            }
            // 가장자리에 붙은 마커끼리 겹치면 옆으로 비킨다
            for (int i = 0; i < _placed.Count; i++)
                if ((_placed[i] - local).sqrMagnitude < 90f * 90f) local.x += local.x > 0f ? -110f : 110f;
            _placed.Add(local);
            float dist = Vector3.Distance(me != null ? me.Position : cam.transform.position, world);
            float alpha = dist < 8f ? 0.35f : off ? 0.75f : 1f;
            mk.rt.anchoredPosition = local;
            mk.icon.color = new Color(color.r, color.g, color.b, alpha);
            mk.label.rectTransform.anchoredPosition = local + new Vector2(0f, -50f);
            mk.label.color = new Color(1f, 1f, 1f, alpha);
            mk.label.text = $"{name}\n{Mathf.RoundToInt(dist)}m";
        }
    }
}
