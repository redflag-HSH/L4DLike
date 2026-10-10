using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace L4D.EditorTools
{
    // Scene 뷰의 Gizmos 토글이 꺼져 있어도 스폰 범위가 보이게: 감염자 스폰 구역(SpawnZone) · 생존자 시작(TeamSpawn) · 거점 둥지(ZombieNest) ·
    // 인간형 캠프(HumanCamp) · 정찰대 경로(Patrol)를 Handles 로 그린다 (각 컴포넌트의 OnDrawGizmos 와 같은 색·모양). Gizmos 가 켜진 Scene 뷰는 OnDrawGizmos 가 그리므로 건너뛴다.
    // 가려진 부분은 흐리게, 구역 바닥 가운데 점을 클릭하면 그 구역 선택. 메뉴 L4DLike/Spawn Zone Overlay 로 끄고 켠다 (EditorPrefs)
    [InitializeOnLoad]
    public static class SpawnZoneSceneOverlay
    {
        const string Pref = "L4D.SpawnZoneOverlay";
        const string MenuPath = "L4DLike/Spawn Zone Overlay (Gizmos 꺼져도 표시)";
        static readonly Color StartColor = new Color(0.35f, 0.85f, 1f);
        static readonly Color NestColor = new Color(0.75f, 1f, 0.45f);

        static SpawnZone[] _zones = new SpawnZone[0];
        static TeamSpawn[] _starts = new TeamSpawn[0];
        static ZombieNest[] _nests = new ZombieNest[0];
        static HumanCamp[] _camps = new HumanCamp[0];
        static Patrol[] _patrols = new Patrol[0];
        static bool _dirty = true;
        static bool _savedView, _svOrtho;
        static Vector3 _svPivot;
        static Quaternion _svRot;
        static float _svSize;

        static SpawnZoneSceneOverlay()
        {
            SceneView.duringSceneGui += OnScene;
            EditorApplication.hierarchyChanged += () => _dirty = true;
        }

        public static bool Enabled => EditorPrefs.GetBool(Pref, true);

        [MenuItem(MenuPath, false, 200)]
        static void Toggle()
        {
            EditorPrefs.SetBool(Pref, !Enabled);
            SceneView.RepaintAll();
        }

        [MenuItem(MenuPath, true)]
        static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, Enabled);
            return true;
        }

        static void Refresh()
        {
            _dirty = false;
            _zones = Object.FindObjectsByType<SpawnZone>(FindObjectsInactive.Include);
            _starts = Object.FindObjectsByType<TeamSpawn>(FindObjectsInactive.Exclude);
            _nests = Object.FindObjectsByType<ZombieNest>(FindObjectsInactive.Exclude);
            _camps = Object.FindObjectsByType<HumanCamp>(FindObjectsInactive.Exclude);
            _patrols = Object.FindObjectsByType<Patrol>(FindObjectsInactive.Exclude);
        }

        static void OnScene(SceneView sv)
        {
            if (!Enabled || sv.drawGizmos) return;
            if (_dirty) Refresh();
            Event e = Event.current;
            bool repaint = e.type == EventType.Repaint;
            Vector3 camPos = sv.camera.transform.position;
            Matrix4x4 oldMatrix = Handles.matrix;
            Color oldColor = Handles.color;
            CompareFunction oldZ = Handles.zTest;
            try
            {
                foreach (SpawnZone z in _zones)
                {
                    if (z == null) continue;
                    if (repaint) DrawZone(z, camPos);
                    PickButton(z.gameObject, z.transform.position + Vector3.down * (z.size.y * 0.5f), z.GizmoColor);
                }
                foreach (Patrol pt in _patrols)
                {
                    if (pt == null || pt.route == null || pt.route.Length == 0) continue;
                    if (repaint) DrawPatrol(pt);
                    PickButton(pt.gameObject, pt.route[0], pt.GizmoColor);
                }
                if (!repaint) return;
                foreach (TeamSpawn t in _starts) if (t != null) DrawStart(t);
                foreach (ZombieNest n in _nests)
                {
                    if (n == null) continue;
                    Ring(n.transform.position, n.radius, NestColor, 1f);
                    Ring(n.transform.position, n.triggerDistance, NestColor, 0.18f);
                    Label(n.transform.position + Vector3.up * 2f, n.name + "\n둥지 커먼 " + n.commons + (n.spawnSpecial ? " + " + n.special : ""), NestColor, camPos, null);
                }
                foreach (HumanCamp c in _camps)
                {
                    if (c == null) continue;
                    Color col = c.faction == HumanFaction.Hostile ? new Color(1f, 0.35f, 0.55f) : new Color(0.4f, 0.7f, 1f);
                    Ring(c.transform.position, c.radius, col, 1f);
                    Label(c.transform.position + Vector3.up * 2f, c.name + "\n" + (c.faction == HumanFaction.Hostile ? "약탈자 " : "중립 ") + c.count + "명", col, camPos, null);
                }
            }
            finally
            {
                Handles.matrix = oldMatrix;
                Handles.color = oldColor;
                Handles.zTest = oldZ;
            }
        }

        static bool IsSelected(GameObject go) => Selection.Contains(go);

        // 스폰 구역: 상자 테두리 + 바닥 면(선택하면 진하게) + 이름·종류 (SpawnZone.Draw 와 같은 모양)
        static void DrawZone(SpawnZone z, Vector3 camPos)
        {
            bool sel = IsSelected(z.gameObject);
            Color c = z.GizmoColor;
            if (!z.isActiveAndEnabled) c *= 0.5f;
            Handles.matrix = Matrix4x4.TRS(z.transform.position, Quaternion.Euler(0f, z.transform.eulerAngles.y, 0f), Vector3.one);
            Vector3 h = z.size * 0.5f;
            var floor = new[] { new Vector3(-h.x, -h.y, -h.z), new Vector3(-h.x, -h.y, h.z), new Vector3(h.x, -h.y, h.z), new Vector3(h.x, -h.y, -h.z) };
            Handles.zTest = CompareFunction.LessEqual;
            Handles.DrawSolidRectangleWithOutline(floor, new Color(c.r, c.g, c.b, sel ? 0.3f : 0.1f), new Color(c.r, c.g, c.b, 0f));
            Box(z.size, c, sel);
            Handles.matrix = Matrix4x4.identity;
            Label(z.transform.position + Vector3.up * (h.y + 0.4f), $"{z.name}\n{z.KindLabel}", c, camPos, z.gameObject);
        }

        // 테두리 상자: 보이는 곳은 진하게(바닥 테두리는 두껍게), 가려진 곳은 흐리게
        static void Box(Vector3 size, Color c, bool sel)
        {
            Vector3 h = size * 0.5f;
            var f = new[] { new Vector3(-h.x, -h.y, -h.z), new Vector3(-h.x, -h.y, h.z), new Vector3(h.x, -h.y, h.z), new Vector3(h.x, -h.y, -h.z), new Vector3(-h.x, -h.y, -h.z) };
            for (int pass = 0; pass < 2; pass++)
            {
                bool hidden = pass == 0;
                Handles.zTest = hidden ? CompareFunction.Greater : CompareFunction.LessEqual;
                Handles.color = new Color(c.r, c.g, c.b, hidden ? 0.25f : (sel ? 1f : 0.85f));
                Handles.DrawWireCube(Vector3.zero, size);
                Handles.DrawAAPolyLine(hidden ? 2f : 4f, f);
            }
        }

        // 정찰대: NavMesh 길(가려진 곳은 흐리게) + 25m 마다 방향 화살표(왕복이면 양쪽) + 경로 지점 + 이름. 플레이 중엔 대열 중심점과 대원까지 선
        static void DrawPatrol(Patrol pt)
        {
            Color c = pt.GizmoColor;
            bool sel = IsSelected(pt.gameObject);
            var path = pt.PreviewPath();
            var pts = new Vector3[path.Count];
            for (int i = 0; i < pts.Length; i++) pts[i] = path[i] + Vector3.up * 0.3f;
            for (int pass = 0; pass < 2; pass++)
            {
                bool hidden = pass == 0;
                Handles.zTest = hidden ? CompareFunction.Greater : CompareFunction.LessEqual;
                Handles.color = new Color(c.r, c.g, c.b, hidden ? 0.3f : 1f);
                if (pts.Length > 1) Handles.DrawAAPolyLine(hidden ? 2f : (sel ? 6f : 4f), pts);
            }
            Handles.zTest = CompareFunction.Always;
            Handles.color = c;
            foreach ((Vector3 at, Vector3 dir) in Patrol.Arrows(path, pt.PingPong))
            {
                Vector3 r = Vector3.Cross(Vector3.up, dir) * 1.1f;
                Handles.DrawAAPolyLine(3f, at - dir * 2f + r, at, at - dir * 2f - r);
            }
            for (int i = 0; i < pt.route.Length; i++)
                Handles.DrawWireDisc(pt.route[i] + Vector3.up * 0.3f, Vector3.up, i == 0 ? 1.2f : 0.6f, 2f);
            if (Application.isPlaying && pt.Spawned && pt.AliveCount > 0)
            {
                Vector3 a = pt.Anchor + Vector3.up * 0.5f;
                Handles.DrawWireDisc(a, Vector3.up, 0.8f, 3f);
                foreach (Component m in pt.Members)
                    if (m != null) Handles.DrawDottedLine(a, m.transform.position + Vector3.up * 0.5f, 3f);
            }
            Label(pt.route[0] + Vector3.up * 2.5f, pt.Label + (Application.isPlaying && pt.Spawned ? $"\n{pt.AliveCount}/{pt.SpawnedCount} {(pt.Hold.Length > 0 ? pt.Hold : "이동")}" : ""), c, Vector3.zero, null);
        }

        static void DrawStart(TeamSpawn ts)
        {
            Transform tr = ts.transform;
            Color c = StartColor;
            if (tr.childCount > 0)
            {
                var b = new Bounds(tr.GetChild(0).position, Vector3.zero);
                foreach (Transform t in tr) b.Encapsulate(t.position);
                b.Expand(new Vector3(1.6f, 0f, 1.6f));
                b.center += Vector3.up * 0.9f;
                b.size = new Vector3(b.size.x, 1.8f, b.size.z);
                Handles.matrix = Matrix4x4.Translate(b.center);
                Box(b.size, c, IsSelected(ts.gameObject));
                Handles.matrix = Matrix4x4.identity;
                Label(b.center + Vector3.up * 1.3f, "생존자 시작 (TeamSpawn)", c, Vector3.zero, null);
            }
            Handles.zTest = CompareFunction.Always;
            Handles.color = c;
            int slot = 0;
            foreach (Transform t in tr)
            {
                Handles.DrawWireDisc(t.position + Vector3.up * 0.9f, Vector3.up, 0.4f);
                Vector3 fw = t.forward, a = t.position + Vector3.up * 0.1f, e = a + fw * 1.2f;
                Handles.DrawAAPolyLine(3f, a, e);
                Handles.DrawAAPolyLine(3f, e - fw * 0.35f + t.right * 0.25f, e, e - fw * 0.35f - t.right * 0.25f);
                Handles.Label(t.position + Vector3.up * 1.6f, slot.ToString());
                slot++;
            }
        }

        static void Ring(Vector3 center, float r, Color c, float alpha)
        {
            if (r <= 0f) return;
            Handles.zTest = CompareFunction.Always;
            Handles.color = new Color(c.r, c.g, c.b, alpha);
            Handles.DrawWireDisc(center + Vector3.up * 0.1f, Vector3.up, r, alpha >= 1f ? 2.5f : 1f);
        }

        // 이름 글자: 구역은 120m 밖이면 생략 (선택한 것은 항상, go = null 이면 항상 — 기즈모와 같은 규칙)
        static void Label(Vector3 pos, string text, Color c, Vector3 camPos, GameObject go)
        {
            if (go != null && !IsSelected(go) && (pos - camPos).sqrMagnitude > 120f * 120f) return;
            Handles.zTest = CompareFunction.Always;
            var style = new GUIStyle(EditorStyles.boldLabel) { normal = { textColor = c } };
            Handles.Label(pos, text, style);
        }

        // 구역 바닥 가운데 점: 클릭하면 선택 (Gizmos 가 꺼져 있으면 상자를 눌러 고를 수 없으므로)
        static void PickButton(GameObject go, Vector3 pos, Color c)
        {
            float size = HandleUtility.GetHandleSize(pos) * 0.07f;
            Handles.zTest = CompareFunction.Always;
            Handles.color = c;
            if (Handles.Button(pos, Quaternion.identity, size, size * 1.6f, Handles.DotHandleCap))
                Selection.activeGameObject = go;
        }

        // 진단: Scene 뷰 창의 백버퍼를 PNG 로 (다른 창에 가려져 있어도 — 내부 GUIView.GrabPixels). 먼저 "repaint" 로 다시 그리게 한 뒤 경로를 주고 다시 부른다
        // invoke L4D.EditorTools.SpawnZoneSceneOverlay.CaptureSceneView repaint | A:/.../scene.png
        public static string CaptureSceneView(string path)
        {
            // 성능 비교: Game 뷰 최대화 켜기/끄기 (최대화하면 Scene 뷰가 가려져 플레이 중 다시 그리지 않는다)
            if ((path ?? "").Trim() == "maxgame" || (path ?? "").Trim() == "unmaxgame")
            {
                System.Type gv = typeof(Editor).Assembly.GetType("UnityEditor.GameView");
                EditorWindow game = gv != null ? EditorWindow.GetWindow(gv, false, null, false) : null;
                if (game == null) return "no game view";
                game.maximized = (path ?? "").Trim() == "maxgame";
                return $"game view maximized={game.maximized}";
            }
            SceneView sv = SceneView.lastActiveSceneView;
            if (sv == null) return "no scene view";
            if (string.IsNullOrWhiteSpace(path) || path.Trim() == "repaint")
            {
                sv.Repaint();
                return $"repaint drawGizmos={sv.drawGizmos} overlay={Enabled} zones={_zones.Length}";
            }
            // 확인용 시점: top = 구역 전체를 위에서 (지금 시점을 기억), restore = 기억한 시점으로
            if (path.Trim() == "top")
            {
                if (!_savedView) { _svPivot = sv.pivot; _svRot = sv.rotation; _svSize = sv.size; _svOrtho = sv.orthographic; _savedView = true; }
                if (_dirty) Refresh();
                if (_zones.Length == 0) return "no zones";
                var b = new Bounds(_zones[0].transform.position, Vector3.zero);
                foreach (SpawnZone z in _zones) b.Encapsulate(new Bounds(z.transform.position, z.size));
                sv.orthographic = true;
                sv.LookAtDirect(b.center, Quaternion.Euler(90f, 0f, 0f), Mathf.Max(b.extents.x * 0.5f, b.extents.z));
                sv.Repaint();
                return $"top center={b.center:F0} size={b.size:F0}";
            }
            if (path.Trim() == "restore")
            {
                if (!_savedView) return "nothing saved";
                sv.orthographic = _svOrtho;
                sv.LookAtDirect(_svPivot, _svRot, _svSize);
                _savedView = false;
                sv.Repaint();
                return "restored";
            }
            if (path.Trim() == "gizmos")
            {
                sv.drawGizmos = !sv.drawGizmos;
                sv.Repaint();
                return $"drawGizmos={sv.drawGizmos}";
            }
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
            object host = typeof(EditorWindow).GetField("m_Parent", F)?.GetValue(sv);
            if (host == null) return "no host view";
            System.Reflection.MethodInfo grab = null;
            for (System.Type t = host.GetType(); t != null && grab == null; t = t.BaseType)
                grab = t.GetMethod("GrabPixels", F, null, new[] { typeof(RenderTexture), typeof(Rect) }, null);
            if (grab == null) return "GrabPixels 없음";
            float ppp = EditorGUIUtility.pixelsPerPoint;
            int w = Mathf.RoundToInt(sv.position.width * ppp), h = Mathf.RoundToInt(sv.position.height * ppp);
            var rt = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32);
            RenderTexture prev = RenderTexture.active;
            try
            {
                grab.Invoke(host, new object[] { rt, new Rect(0f, 0f, w, h) });
                RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0f, 0f, w, h), 0, 0);
                // GrabPixels 결과는 위아래가 뒤집혀 있다
                Color32[] px = tex.GetPixels32(), flip = new Color32[px.Length];
                for (int y = 0; y < h; y++) System.Array.Copy(px, y * w, flip, (h - 1 - y) * w, w);
                tex.SetPixels32(flip);
                tex.Apply();
                System.IO.File.WriteAllBytes(path.Trim(), tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                RenderTexture.active = prev;
                rt.Release();
                Object.DestroyImmediate(rt);
            }
            return $"saved {w}x{h} drawGizmos={sv.drawGizmos} overlay={Enabled} zones={_zones.Length} nests={_nests.Length} camps={_camps.Length}";
        }
    }
}
