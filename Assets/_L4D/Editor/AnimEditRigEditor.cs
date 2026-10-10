using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 애니메이션 편집기의 씬 쪽: Scene 뷰에 본을 색으로 띄우고(왼쪽 파랑 · 오른쪽 빨강 · 가운데 노랑, 선택 = 노란 큰 점),
    // 점을 클릭해 고르고 회전 핸들(이동 도구 + 골반 = 이동 핸들)로 돌린다. 핸들을 놓을 때 자동 키(또는 "키 안 찍은 변경").
    // 인스펙터: 모델·클립 불러오기/새로·타임라인(키 표시)·키/자세/되돌리기·선택 본 회전값·저장. 플레이 중에도 그대로 쓸 수 있다.
    [CustomEditor(typeof(AnimEditRig))]
    public class AnimEditRigEditor : Editor
    {
        AnimEditRig _rig;
        bool _dragging;
        string _filter = "", _newName = "";
        List<string> _clips;
        Vector2 _listScroll;
        bool _showList;
        double _lastTick;

        static readonly string[] KevinModels =
        {
            "Assets/_L4D/Animations/Survivor/KevinIglesias/HumanM_Model.fbx",
            "Assets/_L4D/Animations/Survivor/KevinIglesias/HumanF_Model.fbx",
        };

        void OnEnable()
        {
            _rig = (AnimEditRig)target;
            _lastTick = EditorApplication.timeSinceStartup;
            EditorApplication.update += Tick;
            Tools.hidden = true; // 기본 이동 핸들을 숨기고 본 핸들만
        }

        void OnDisable()
        {
            EditorApplication.update -= Tick;
            Tools.hidden = false;
        }

        // 편집 모드 미리보기 재생
        void Tick()
        {
            double now = EditorApplication.timeSinceStartup;
            float dt = (float)(now - _lastTick);
            _lastTick = now;
            if (_rig == null || Application.isPlaying || !_rig.Playing || !_rig.HasClip) return;
            float len = _rig.Length, t = _rig.time + dt;
            if (t > len) { if (_rig.Loop) t = Mathf.Repeat(t, Mathf.Max(len, 1e-3f)); else { t = len; _rig.Playing = false; } }
            _rig.SetTime(t);
            SceneView.RepaintAll();
            Repaint();
        }

        // ---------------- Scene 뷰 ----------------

        void OnSceneGUI()
        {
            if (_rig == null || !_rig.EnsureModel()) return;
            Event e = Event.current;

            // 본 선 + 점 (클릭해서 선택)
            foreach ((HumanBodyBones a, HumanBodyBones b) in _rig.Pairs)
            {
                if (!_rig.Visible(b)) continue;
                Transform ta = _rig.Bone(a), tb = _rig.Bone(b);
                if (ta == null || tb == null) continue;
                Color c = AnimEditRig.BoneColor(b);
                if (a == _rig.selected || b == _rig.selected) c = Color.Lerp(c, Color.white, 0.5f);
                Handles.color = c;
                Handles.DrawAAPolyLine(AnimEditRig.IsFinger(b) ? 2f : 4f, ta.position, tb.position);
            }
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                var hb = (HumanBodyBones)i;
                Transform t = _rig.Bone(hb);
                if (t == null || !_rig.Visible(hb)) continue;
                bool sel = hb == _rig.selected;
                float size = HandleUtility.GetHandleSize(t.position) * (sel ? 0.07f : AnimEditRig.IsFinger(hb) ? 0.025f : 0.045f);
                Handles.color = sel ? Color.yellow : AnimEditRig.BoneColor(hb);
                if (Handles.Button(t.position, Quaternion.identity, size, size * 1.3f, Handles.SphereHandleCap))
                {
                    _rig.Select(hb);
                    Repaint();
                }
            }

            // 선택한 본: 회전 핸들 (골반 + 이동 도구 = 이동 핸들). 로컬/전역은 툴바의 Pivot Rotation 설정
            Transform s = _rig.Bone(_rig.selected);
            if (s != null)
            {
                Handles.Label(s.position + Vector3.up * HandleUtility.GetHandleSize(s.position) * 0.25f, _rig.selected.ToString(), EditorStyles.whiteBoldLabel);
                if (_rig.selected == HumanBodyBones.Hips && Tools.current == Tool.Move)
                {
                    EditorGUI.BeginChangeCheck();
                    Vector3 p = Handles.PositionHandle(s.position, Tools.pivotRotation == PivotRotation.Local ? s.rotation : Quaternion.identity);
                    if (EditorGUI.EndChangeCheck())
                    {
                        StartDrag();
                        s.position = p;
                        _rig.MarkPoseDirty();
                    }
                }
                else
                {
                    Quaternion basis = Tools.pivotRotation == PivotRotation.Local ? s.rotation : Quaternion.identity;
                    EditorGUI.BeginChangeCheck();
                    Quaternion r = Handles.RotationHandle(basis, s.position);
                    if (EditorGUI.EndChangeCheck())
                    {
                        StartDrag();
                        s.rotation = r * Quaternion.Inverse(basis) * s.rotation;
                        _rig.MarkPoseDirty();
                    }
                }
            }
            // 핸들을 놓으면 확정 (자동 키)
            if (_dragging && GUIUtility.hotControl == 0)
            {
                _dragging = false;
                _rig.OnPoseEdited();
                Repaint();
            }

            // 단축키 (Scene 뷰): K = 키, , . = 프레임, [ ] = 이전/다음 키, P = 부모 본
            if (e.type == EventType.KeyDown && !e.control && !e.alt)
            {
                switch (e.keyCode)
                {
                    case KeyCode.K: _rig.KeyAt(_rig.time); e.Use(); break;
                    case KeyCode.Comma: _rig.StepFrame(-1); e.Use(); break;
                    case KeyCode.Period: _rig.StepFrame(1); e.Use(); break;
                    case KeyCode.LeftBracket: _rig.NextKey(-1); e.Use(); break;
                    case KeyCode.RightBracket: _rig.NextKey(1); e.Use(); break;
                    case KeyCode.P: _rig.SelectParent(); e.Use(); break;
                }
                Repaint();
            }
        }

        void StartDrag()
        {
            if (_dragging) return;
            _dragging = true;
            _rig.BeginEdit();
        }

        // ---------------- 인스펙터 ----------------

        public override void OnInspectorGUI()
        {
            if (_rig == null) return;
            EditorGUILayout.LabelField("애니메이션 편집기", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox("Scene 뷰: 점 클릭 = 본 선택 · 회전 핸들로 돌리기 (골반은 이동 도구(W)면 이동) · 핸들을 놓으면 자동 키\n" +
                                    "K = 키 · , . = 프레임 · [ ] = 이전/다음 키 · P = 부모 본 · 플레이 중엔 게임 화면 UI 로도 편집", MessageType.None);

            // 모델
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("모델", EditorStyles.boldLabel);
            var prefab = (GameObject)EditorGUILayout.ObjectField("프리팹", _rig.modelPrefab, typeof(GameObject), false);
            if (prefab != _rig.modelPrefab) _rig.SetModel(prefab);
            GameDatabase db = GameDatabase.I;
            EditorGUILayout.BeginHorizontal();
            if (db != null && db.survivorModels != null)
                for (int i = 0; i < db.survivorModels.Length; i++)
                    if (db.survivorModels[i] != null && GUILayout.Button(SurvivorRoster.Get(i).name, EditorStyles.miniButton)) _rig.SetModel(db.survivorModels[i]);
            if (GUILayout.Button("마네킹 남", EditorStyles.miniButton)) _rig.SetModel(AssetDatabase.LoadAssetAtPath<GameObject>(KevinModels[0]));
            if (GUILayout.Button("마네킹 여", EditorStyles.miniButton)) _rig.SetModel(AssetDatabase.LoadAssetAtPath<GameObject>(KevinModels[1]));
            EditorGUILayout.EndHorizontal();

            // 클립
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("클립", EditorStyles.boldLabel);
            var c = (AnimationClip)EditorGUILayout.ObjectField("불러오기", _rig.clip, typeof(AnimationClip), false);
            if (c != _rig.clip && c != null && ConfirmDiscard()) _rig.Load(c);
            EditorGUILayout.LabelField($"{(_rig.ClipName == "" ? "(없음)" : _rig.ClipName)}{(_rig.Dirty ? "  *수정됨" : "")}{(_rig.ReadOnly ? "  [읽기 전용]" : "")}", EditorStyles.label);
            if (!string.IsNullOrEmpty(_rig.clipPath)) EditorGUILayout.LabelField(_rig.clipPath, EditorStyles.miniLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button(_showList ? "목록 닫기" : "클립 목록…")) { _showList = !_showList; _clips = null; }
            _newName = EditorGUILayout.TextField(_newName, GUILayout.Width(110));
            if (GUILayout.Button("새 클립(현재 자세)") && ConfirmDiscard()) _rig.NewFromPose(_newName);
            EditorGUILayout.EndHorizontal();
            if (_showList)
            {
                if (_clips == null) _clips = AnimEditRig.ListClips();
                _filter = EditorGUILayout.TextField("검색", _filter);
                _listScroll = EditorGUILayout.BeginScrollView(_listScroll, GUILayout.Height(200));
                foreach (string entry in _clips)
                {
                    if (_filter.Length > 0 && entry.IndexOf(_filter, System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                    if (GUILayout.Button(entry.Replace(AnimEditRig.AnimRoot + "/", ""), EditorStyles.miniButton) && ConfirmDiscard())
                    {
                        _rig.Load(entry);
                        _showList = false;
                    }
                }
                EditorGUILayout.EndScrollView();
            }

            // 타임라인
            if (_rig.HasClip)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField("타임라인", EditorStyles.boldLabel);
                float len = _rig.Length;
                Rect r = GUILayoutUtility.GetRect(10f, 30f, GUILayout.ExpandWidth(true));
                DrawTimeline(r, len);
                EditorGUILayout.BeginHorizontal();
                int f = EditorGUILayout.IntField($"프레임 (0~{_rig.FrameCount})", _rig.Frame);
                if (f != _rig.Frame) _rig.SetTime(Mathf.Max(0, f) / AnimEditRig.Fps);
                EditorGUILayout.LabelField($"{_rig.time:0.000}s{(_rig.HasKeyAt(_rig.time) ? "  ◆" : "")}", GUILayout.Width(90));
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("◀◆")) _rig.NextKey(-1);
                if (GUILayout.Button("◀")) _rig.StepFrame(-1);
                if (GUILayout.Button(_rig.Playing ? "■ 정지" : "▶ 재생")) _rig.Playing = !_rig.Playing;
                if (GUILayout.Button("▶")) _rig.StepFrame(1);
                if (GUILayout.Button("◆▶")) _rig.NextKey(1);
                EditorGUILayout.EndHorizontal();
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("키 설정 (K)")) _rig.KeyAt(_rig.time);
                if (GUILayout.Button("키 삭제")) _rig.DeleteKey(_rig.time);
                if (GUILayout.Button("+1프레임")) _rig.SetTime(len + 1f / AnimEditRig.Fps);
                _rig.autoKey = GUILayout.Toggle(_rig.autoKey, "자동 키", "Button");
                EditorGUILayout.EndHorizontal();
                if (_rig.PoseDirty) EditorGUILayout.HelpBox("키를 안 찍은 자세 변경이 있습니다 — 키 설정(K) 하거나 저장하면 지금 프레임에 찍힙니다. 프레임을 옮기면 사라집니다.", MessageType.Warning);
            }

            // 자세
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("자세", EditorStyles.boldLabel);
            EditorGUILayout.BeginHorizontal();
            if (GUILayout.Button("복사")) _rig.CopyPose();
            GUI.enabled = _rig.CanPaste;
            if (GUILayout.Button("붙여넣기")) _rig.PastePose();
            GUI.enabled = true;
            if (GUILayout.Button("좌우 반전")) _rig.Mirror();
            EditorGUILayout.EndHorizontal();
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = _rig.UndoCount > 0;
            if (GUILayout.Button($"되돌리기 ({_rig.UndoCount})")) _rig.Undo();
            GUI.enabled = _rig.RedoCount > 0;
            if (GUILayout.Button($"다시 ({_rig.RedoCount})")) _rig.Redo();
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();

            // 선택한 본
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("선택한 본", EditorStyles.boldLabel);
            var sel = (HumanBodyBones)EditorGUILayout.EnumPopup("본", _rig.selected);
            if (sel != _rig.selected) { _rig.Select(sel); SceneView.RepaintAll(); }
            Transform bone = _rig.Bone(_rig.selected);
            if (bone != null)
            {
                EditorGUI.BeginChangeCheck();
                Vector3 eul = EditorGUILayout.Vector3Field("로컬 회전", bone.localEulerAngles);
                if (EditorGUI.EndChangeCheck())
                {
                    _rig.BeginEdit();
                    bone.localEulerAngles = eul;
                    _rig.OnPoseEdited();
                    SceneView.RepaintAll();
                }
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("이 본 되돌리기")) _rig.ResetBone(_rig.selected);
                if (GUILayout.Button("부모 본 (P)")) _rig.SelectParent();
                EditorGUILayout.EndHorizontal();
            }

            // 보기
            EditorGUILayout.Space(4);
            EditorGUILayout.LabelField("보기", EditorStyles.boldLabel);
            bool fingers = EditorGUILayout.Toggle("손가락 본 표시", _rig.showFingers);
            if (fingers != _rig.showFingers) { _rig.showFingers = fingers; SceneView.RepaintAll(); }
            bool ip = EditorGUILayout.Toggle("제자리 (수평 이동 무시)", _rig.inPlace);
            if (ip != _rig.inPlace) { _rig.inPlace = ip; _rig.Apply(); }
            bool gp = EditorGUILayout.Toggle("총 미리보기", _rig.gunPreview);
            var w = (WeaponData)EditorGUILayout.ObjectField("미리보기 무기 (비면 클립 이름)", _rig.previewWeapon, typeof(WeaponData), false);
            if (gp != _rig.gunPreview || w != _rig.previewWeapon) { _rig.gunPreview = gp; _rig.previewWeapon = w; _rig.Apply(); }

            // 장전 소품 (지금 무기의 WeaponData.arms — 고치면 바로 미리보기, 에셋에 저장)
            WeaponData pw = _rig.PreviewWeaponData;
            if (pw != null)
            {
                EditorGUILayout.Space(4);
                EditorGUILayout.LabelField($"장전 소품 — {pw.displayName} (재장전 클립에서 보임, 지금 {_rig.PropCount}개)", EditorStyles.boldLabel);
                EditorGUILayout.HelpBox("재장전 진행도(0~1) 구간 동안 손에 든다. 위치·회전 = 손바닥 기준 (x 가로, y 손바닥 바깥, z 손가락 방향). 떨어뜨리기 = 그 구간이 끝나면 놓음(빈 탄창). 총 탄창 숨김 = WeaponModel.magazine", MessageType.None);
                var so = new SerializedObject(pw);
                so.Update();
                EditorGUI.BeginChangeCheck();
                if (_rig.IsTacticalClip)
                {
                    // 전술 재장전 클립: 새 탄창 · 뺀 탄창(spent) 두 소품
                    EditorGUILayout.PropertyField(so.FindProperty("arms.tactical.props"), new GUIContent("소품 (전술)"), true);
                    EditorGUILayout.PropertyField(so.FindProperty("arms.tactical.hideMagazine"), new GUIContent("총 탄창 숨김 구간 (전술)"));
                }
                else
                {
                    EditorGUILayout.PropertyField(so.FindProperty("arms.reloadProps"), new GUIContent("소품"), true);
                    EditorGUILayout.PropertyField(so.FindProperty("arms.hideMagazine"), new GUIContent("총 탄창 숨김 구간"));
                }
                if (EditorGUI.EndChangeCheck())
                {
                    so.ApplyModifiedProperties();
                    _rig.RefreshProps();
                    SceneView.RepaintAll();
                }
            }

            // 저장
            EditorGUILayout.Space(6);
            EditorGUILayout.BeginHorizontal();
            GUI.enabled = _rig.HasClip && !_rig.ReadOnly && !string.IsNullOrEmpty(_rig.clipPath);
            if (GUILayout.Button("저장", GUILayout.Height(26))) _rig.Save();
            GUI.enabled = _rig.HasClip;
            if (GUILayout.Button("다른 이름으로 저장…", GUILayout.Height(26)))
            {
                string dir = !string.IsNullOrEmpty(_rig.clipPath) && _rig.clipPath.EndsWith(".anim") ? System.IO.Path.GetDirectoryName(_rig.clipPath) : AnimEditRig.AnimRoot + "/Survivor/Actions";
                string path = EditorUtility.SaveFilePanelInProject("애니메이션 저장", string.IsNullOrEmpty(_rig.ClipName) ? "NewPose" : _rig.ClipName, "anim", "저장할 위치", dir);
                if (!string.IsNullOrEmpty(path)) _rig.Save(path);
            }
            GUI.enabled = _rig.clip != null;
            if (GUILayout.Button("원본 다시", GUILayout.Height(26)) && ConfirmDiscard()) _rig.Revert();
            GUI.enabled = true;
            EditorGUILayout.EndHorizontal();
            if (!string.IsNullOrEmpty(_rig.Status)) EditorGUILayout.HelpBox(_rig.Status, MessageType.Info);
            if (_rig.clipPath != null && _rig.clipPath.Contains("/Animations/Weapons/"))
                EditorGUILayout.HelpBox("무기 팔 클립: 저장하면 손 자세(WeaponData.arms)를 자동으로 다시 굽습니다.", MessageType.None);
        }

        bool ConfirmDiscard() => !_rig.Dirty || EditorUtility.DisplayDialog("애니메이션 편집기", "저장하지 않은 변경이 있습니다. 버릴까요?", "버리기", "취소");

        // 타임라인: 키 = 노란 마름모(클릭하면 그 시각), 빈 곳 클릭/드래그 = 시각 이동
        void DrawTimeline(Rect r, float len)
        {
            EditorGUI.DrawRect(r, new Color(0.16f, 0.16f, 0.16f));
            Rect bar = new Rect(r.x + 6f, r.y + 4f, r.width - 12f, r.height - 8f);
            int frames = Mathf.Max(1, Mathf.RoundToInt(len * AnimEditRig.Fps));
            for (int i = 0; i <= frames; i++)
            {
                float x = Mathf.Lerp(bar.x, bar.xMax, i / (float)frames);
                EditorGUI.DrawRect(new Rect(x, bar.yMax - (i % 5 == 0 ? 8f : 4f), 1f, i % 5 == 0 ? 8f : 4f), new Color(0.45f, 0.45f, 0.45f));
            }
            foreach (float k in _rig.KeyTimes())
            {
                float x = Mathf.Lerp(bar.x, bar.xMax, len > 0f ? k / len : 0f);
                EditorGUI.DrawRect(new Rect(x - 3f, bar.y + 2f, 6f, 10f), new Color(1f, 0.82f, 0.2f));
            }
            float cx = Mathf.Lerp(bar.x, bar.xMax, len > 0f ? _rig.time / len : 0f);
            EditorGUI.DrawRect(new Rect(cx - 1f, r.y, 2f, r.height), new Color(1f, 0.3f, 0.3f));
            Event e = Event.current;
            if ((e.type == EventType.MouseDown || e.type == EventType.MouseDrag) && r.Contains(e.mousePosition) && e.button == 0)
            {
                float t = Mathf.InverseLerp(bar.x, bar.xMax, e.mousePosition.x) * len;
                _rig.Playing = false;
                _rig.SetTime(Mathf.Round(t * AnimEditRig.Fps) / AnimEditRig.Fps);
                e.Use();
                SceneView.RepaintAll();
                Repaint();
            }
        }
    }
}
