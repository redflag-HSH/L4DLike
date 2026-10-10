using System;
using System.Collections.Generic;
using UnityEngine;
#if UNITY_EDITOR
using UnityEditor;
#endif

namespace L4D
{
    // 애니메이션 편집기 (휴머노이드 머슬 클립 .anim): 모델의 본을 골라 돌리고 키를 찍어 저장한다.
    //  - 씬: 편집 씬(L4D_AnimEditor, 메뉴 L4DLike/Animation Editor) 또는 아무 씬에 두고 Scene 뷰 핸들로 (AnimEditRigEditor)
    //  - 플레이 중: 게임 화면 UI(이 컴포넌트의 OnGUI) — 본 클릭으로 선택, 드래그로 회전. 게임 씬에서는 F9 로 내 생존자 모델을 앞에 띄운다
    //  편집 데이터는 클립의 머슬 커브(95개) + RootT/RootQ 를 이 컴포넌트에 복사해 두고(직렬화 → 도메인 리로드·플레이 진입에도 유지),
    //  자세 = 커브를 그 시각에 평가해 HumanPoseHandler.SetHumanPose. 본을 돌리면 GetHumanPose 로 머슬을 다시 읽어 키를 찍는다(머슬 한계로 잘린 값이 보이는 그대로 저장).
    //  저장/불러오기는 에디터에서만 (빌드에선 편집만).
    public class AnimEditRig : MonoBehaviour
    {
        public static AnimEditRig Active { get; private set; }
        // 게임 씬에서 띄운 편집기가 열려 있으면 게임 입력을 막는다 (PauseMenu.BlocksInput)
        public static bool BlocksGameInput => Active != null && Active._inGame;
        // 저장한 클립 경로 (에디터 훅: 무기 팔 클립이면 손 자세를 다시 굽는다)
        public static event Action<string> Saved;

        public const string AnimRoot = "Assets/_L4D/Animations";
        public const float Fps = 30f;
        public const HumanBodyBones None = HumanBodyBones.LastBone;

        [Header("모델 (휴머노이드: Animator + 아바타)")]
        public GameObject modelPrefab;
        [HideInInspector] public Transform model;

        [Header("편집")]
        public AnimationClip clip;
        [HideInInspector] public string clipPath;
        [HideInInspector] public float time;
        [Tooltip("본을 돌리면 지금 시각에 바로 키를 찍는다")]
        public bool autoKey = true;
        public bool showFingers;
        [Tooltip("RootT 의 수평 이동을 무시하고 제자리에서 (이동 클립 확인용, 저장값은 그대로)")]
        public bool inPlace;
        [Tooltip("무기 팔 클립(Arms_<무기>_*)이면 게임과 같은 자리에 총을 띄운다")]
        public bool gunPreview = true;
        public WeaponData previewWeapon;
        [HideInInspector] public HumanBodyBones selected = HumanBodyBones.Hips;

        [SerializeField, HideInInspector] AnimationCurve[] _muscles;
        [SerializeField, HideInInspector] AnimationCurve[] _root; // RootT.xyz, RootQ.xyzw
        [SerializeField, HideInInspector] bool _dirty, _loop, _readOnly;
        [SerializeField, HideInInspector] string _status = "";
        [SerializeField, HideInInspector] string _clipName = "";

        static readonly string[] RootAttr = { "RootT.x", "RootT.y", "RootT.z", "RootQ.x", "RootQ.y", "RootQ.z", "RootQ.w" };

        // 캐시는 직렬화하지 않는다 (스크립트 리로드 때 Unity 가 private 필드도 저장·복원해 낡은 값이 돌아온다)
        [NonSerialized] Animator _anim;
        HumanPoseHandler _handler;
        HumanPose _pose, _bindPose;
        [NonSerialized] Transform _gun;
        [NonSerialized] WeaponData _gunData;
        [NonSerialized] bool _playing, _poseDirty;
        bool _inGame;
        [NonSerialized] List<float> _keyCache;
        readonly List<(HumanBodyBones a, HumanBodyBones b)> _pairs = new List<(HumanBodyBones, HumanBodyBones)>();
        readonly Dictionary<Transform, HumanBodyBones> _boneOf = new Dictionary<Transform, HumanBodyBones>();

        struct Snapshot
        {
            public Keyframe[][] muscles, root;
            public float[] pose;
            public Vector3 bodyPos;
            public Quaternion bodyRot;
            public float time;
        }
        readonly List<Snapshot> _undo = new List<Snapshot>(), _redo = new List<Snapshot>();
        static float[] _clipMuscles;
        static Vector3 _clipPos;
        static Quaternion _clipRot;

        public bool HasClip => _muscles != null && _muscles.Length == HumanTrait.MuscleCount && _root != null && _root.Length == 7;
        public bool Dirty => _dirty;
        public bool PoseDirty => _poseDirty;
        public bool ReadOnly => _readOnly;
        public bool Loop => _loop;
        public bool Playing { get => _playing; set => _playing = value; }
        public string Status => _status;
        public string ClipName => _clipName;
        public int UndoCount => _undo.Count;
        public int RedoCount => _redo.Count;
        public IReadOnlyList<(HumanBodyBones a, HumanBodyBones b)> Pairs { get { EnsureModel(); return _pairs; } }
        public bool InGame => _inGame;

        public float Length
        {
            get
            {
                if (!HasClip) return 1f / Fps;
                float m = 1f / Fps;
                foreach (AnimationCurve c in _muscles) if (c != null && c.length > 0) m = Mathf.Max(m, c[c.length - 1].time);
                return m;
            }
        }

        // ---------------- 모델 ----------------

        void OnEnable()
        {
            Active = this;
            if (Application.isPlaying) { EnsureModel(); Apply(); }
            if (_inGame) HideGameUI(true);
        }

        // 게임 안 편집기: 게임 HUD 캔버스를 잠시 끈다 (닫으면 되돌림)
        readonly List<Canvas> _hiddenCanvases = new List<Canvas>();

        void HideGameUI(bool hide)
        {
            if (hide)
            {
                foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
                    if (c.enabled && c.isRootCanvas) { c.enabled = false; _hiddenCanvases.Add(c); }
            }
            else
            {
                foreach (Canvas c in _hiddenCanvases) if (c != null) c.enabled = true;
                _hiddenCanvases.Clear();
            }
        }

        void OnDisable()
        {
            if (_inGame) HideGameUI(false);
            if (Active == this) Active = null;
            _handler?.Dispose();
            _handler = null;
        }

        void OnDestroy()
        {
            _handler?.Dispose();
            _handler = null;
            if (_gun != null) DestroyObj(_gun.gameObject);
            if (_inGame && _cam != null) DestroyObj(_cam.gameObject);
        }

        public bool EnsureModel()
        {
            if (model != null && _anim != null && _handler != null) return true;
            if (model == null)
            {
                Transform t = transform.Find("EditModel");
                if (t != null) model = t;
            }
            if (model == null)
            {
                GameObject prefab = modelPrefab;
                if (prefab == null && GameDatabase.I != null && GameDatabase.I.survivorModels != null && GameDatabase.I.survivorModels.Length > 0)
                    prefab = modelPrefab = GameDatabase.I.survivorModels[0];
                if (prefab == null) { _status = "모델 프리팹이 없습니다"; return false; }
                GameObject go = Instantiate(prefab, transform);
                go.name = "EditModel";
                go.transform.localPosition = Vector3.zero;
                go.transform.localRotation = Quaternion.identity;
                model = go.transform;
            }
            _anim = model.GetComponent<Animator>();
            if (_anim == null || _anim.avatar == null || !_anim.avatar.isHuman) { _status = "휴머노이드 아바타가 없는 모델"; return false; }
            _anim.enabled = false;
            _handler?.Dispose();
            _handler = new HumanPoseHandler(_anim.avatar, model);
            _handler.GetHumanPose(ref _bindPose);
            BuildPairs();
            return true;
        }

        public void SetModel(GameObject prefab)
        {
            if (prefab == null) return;
            if (model != null) DestroyObj(model.gameObject);
            model = null;
            _anim = null;
            _handler?.Dispose();
            _handler = null;
            modelPrefab = prefab;
            if (EnsureModel()) Apply();
        }

        void BuildPairs()
        {
            _pairs.Clear();
            _boneOf.Clear();
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                Transform t = _anim.GetBoneTransform((HumanBodyBones)i);
                if (t != null) _boneOf[t] = (HumanBodyBones)i;
            }
            foreach (KeyValuePair<Transform, HumanBodyBones> kv in _boneOf)
                for (Transform p = kv.Key.parent; p != null && p != model; p = p.parent)
                    if (_boneOf.TryGetValue(p, out HumanBodyBones pb)) { _pairs.Add((pb, kv.Value)); break; }
        }

        public Transform Bone(HumanBodyBones b) => b != None && EnsureModel() ? _anim.GetBoneTransform(b) : null;

        public static bool IsFinger(HumanBodyBones b) => b >= HumanBodyBones.LeftThumbProximal && b <= HumanBodyBones.RightLittleDistal;

        public bool Visible(HumanBodyBones b) => showFingers || !IsFinger(b);

        // ---------------- 클립 데이터 ----------------

        // 휴머노이드 클립 커브 이름: 손가락은 "LeftHand.Index.1 Stretched", 나머지는 머슬 이름 그대로 (SurvivorAnimationBuilder 와 같은 규칙)
        public static string Attr(string muscle)
        {
            foreach (string side in new[] { "Left", "Right" })
                foreach (string f in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    string prefix = side + " " + f + " ";
                    if (muscle.StartsWith(prefix)) return side + "Hand." + f + "." + muscle.Substring(prefix.Length);
                }
            return muscle;
        }

        // 현재 자세(없으면 바인드)로 한 자세짜리 새 클립 데이터 (저장은 다른 이름으로)
        public void NewFromPose(string name)
        {
            if (!EnsureModel()) return;
            PushUndo();
            _handler.GetHumanPose(ref _pose);
            int n = HumanTrait.MuscleCount;
            _muscles = new AnimationCurve[n];
            for (int i = 0; i < n; i++) _muscles[i] = Pair(_pose.muscles[i]);
            float[] r = RootValues(_pose);
            _root = new AnimationCurve[7];
            for (int i = 0; i < 7; i++) _root[i] = Pair(r[i]);
            clip = null;
            clipPath = "";
            _clipName = string.IsNullOrEmpty(name) ? "NewPose" : name;
            _loop = true;
            _readOnly = false;
            _dirty = true;
            time = 0f;
            _keyCache = null;
            _status = "새 클립 (아직 저장 안 됨)";
            Apply();
        }

        static AnimationCurve Pair(float v) => new AnimationCurve(new Keyframe(0f, v), new Keyframe(1f / Fps, v));

        static float[] RootValues(HumanPose p) => new[] { p.bodyPosition.x, p.bodyPosition.y, p.bodyPosition.z, p.bodyRotation.x, p.bodyRotation.y, p.bodyRotation.z, p.bodyRotation.w };

#if UNITY_EDITOR
        // 클립 불러오기 (.anim 은 편집·저장, FBX 클립은 읽기 전용 — 다른 이름으로 저장)
        public bool Load(AnimationClip c)
        {
            if (c == null || !EnsureModel()) return false;
            if (!c.humanMotion) { _status = $"{c.name}: 휴머노이드 클립이 아닙니다"; return false; }
            var map = new Dictionary<string, AnimationCurve>();
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(c))
                if (b.type == typeof(Animator) && string.IsNullOrEmpty(b.path)) map[b.propertyName] = AnimationUtility.GetEditorCurve(c, b);
            string[] names = HumanTrait.MuscleName;
            int n = HumanTrait.MuscleCount, missing = 0;
            _muscles = new AnimationCurve[n];
            for (int i = 0; i < n; i++)
            {
                if (map.TryGetValue(Attr(names[i]), out AnimationCurve cv) && cv != null && cv.length > 0) _muscles[i] = new AnimationCurve(cv.keys);
                else { _muscles[i] = Pair(_bindPose.muscles != null ? _bindPose.muscles[i] : 0f); missing++; }
            }
            float[] bind = RootValues(_bindPose);
            _root = new AnimationCurve[7];
            for (int i = 0; i < 7; i++)
                _root[i] = map.TryGetValue(RootAttr[i], out AnimationCurve cv) && cv != null && cv.length > 0 ? new AnimationCurve(cv.keys) : Pair(bind[i]);
            clip = c;
            clipPath = AssetDatabase.GetAssetPath(c);
            _clipName = c.name;
            _readOnly = !clipPath.EndsWith(".anim", StringComparison.OrdinalIgnoreCase);
            _loop = AnimationUtility.GetAnimationClipSettings(c).loopTime;
            _dirty = false;
            _poseDirty = false;
            _undo.Clear();
            _redo.Clear();
            _keyCache = null;
            time = Mathf.Clamp(time, 0f, Length);
            previewWeapon = GuessWeapon(c.name);
            _status = $"불러옴: {clipPath}{(_readOnly ? " (읽기 전용 — 다른 이름으로 저장)" : "")}{(missing > 0 ? $" · 머슬 커브 {missing}개 없음(바인드 값)" : "")}";
            Apply();
            return true;
        }

        public bool Load(string entry)
        {
            // "경로" 또는 "경로|클립 이름" (FBX 안 클립)
            string path = entry, name = null;
            int bar = entry.IndexOf('|');
            if (bar >= 0) { path = entry.Substring(0, bar); name = entry.Substring(bar + 1); }
            foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                if (o is AnimationClip c && !c.name.StartsWith("__preview__") && (name == null || c.name == name)) return Load(c);
            _status = "클립을 찾지 못함: " + entry;
            return false;
        }

        // 편집할 수 있는 클립 목록 (Animations 폴더의 .anim + FBX 안 휴머노이드 클립)
        public static List<string> ListClips()
        {
            var list = new List<string>();
            foreach (string guid in AssetDatabase.FindAssets("t:AnimationClip", new[] { AnimRoot }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) { if (!list.Contains(path)) list.Add(path); continue; }
                foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(path))
                    if (o is AnimationClip c && !c.name.StartsWith("__preview__") && c.humanMotion)
                    {
                        string e = path + "|" + c.name;
                        if (!list.Contains(e)) list.Add(e);
                    }
            }
            list.Sort(StringComparer.OrdinalIgnoreCase);
            return list;
        }

        // 저장 (path 가 없으면 지금 파일, 새 파일이면 만든다)
        public bool Save(string path = null)
        {
            if (!HasClip) { _status = "저장할 클립이 없습니다"; return false; }
            if (_poseDirty) KeyAt(time, false); // 키를 안 찍은 자세 변경은 지금 시각에 찍어서 저장
            if (string.IsNullOrEmpty(path)) path = clipPath;
            if (string.IsNullOrEmpty(path) || !path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
            {
                _status = "읽기 전용/새 클립 — 다른 이름으로 저장하세요";
                return false;
            }
            if (!path.StartsWith("Assets/")) { _status = "Assets 폴더 안에 저장해야 합니다"; return false; }
            var c = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            bool isNew = c == null;
            if (!isNew) Backup(path);
            if (isNew) c = new AnimationClip { frameRate = Fps };
            string[] names = HumanTrait.MuscleName;
            for (int i = 0; i < _muscles.Length; i++)
                AnimationUtility.SetEditorCurve(c, EditorCurveBinding.FloatCurve("", typeof(Animator), Attr(names[i])), _muscles[i]);
            for (int i = 0; i < 7; i++)
                AnimationUtility.SetEditorCurve(c, EditorCurveBinding.FloatCurve("", typeof(Animator), RootAttr[i]), _root[i]);
            if (isNew)
            {
                AnimationClipSettings s = AnimationUtility.GetAnimationClipSettings(c);
                s.loopTime = _loop;
                s.keepOriginalOrientation = s.keepOriginalPositionY = s.keepOriginalPositionXZ = true;
                s.loopBlendOrientation = s.loopBlendPositionY = s.loopBlendPositionXZ = true;
                AnimationUtility.SetAnimationClipSettings(c, s);
                string dir = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(dir)) System.IO.Directory.CreateDirectory(dir);
                AssetDatabase.CreateAsset(c, path);
            }
            else EditorUtility.SetDirty(c);
            AssetDatabase.SaveAssets();
            clip = c;
            clipPath = path;
            _clipName = c.name;
            _readOnly = false;
            _dirty = false;
            _status = $"저장함: {path} ({System.DateTime.Now:HH:mm:ss})";
            if (Application.isPlaying) SurvivorAnimSet.Refresh(); // 플레이 중인 생존자 클립 그래프를 다시 만든다
            Saved?.Invoke(path);
            return true;
        }

        // 이번 세션에 처음 덮어쓰는 파일은 원본을 AssetBackups/AnimEditor/ 에 복사해 둔다 (로컬 전용, gitignore)
        static readonly HashSet<string> BackedUp = new HashSet<string>();

        static void Backup(string path)
        {
            if (!BackedUp.Add(path)) return;
            try
            {
                string dir = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "AssetBackups", "AnimEditor");
                System.IO.Directory.CreateDirectory(dir);
                string dst = System.IO.Path.Combine(dir, $"{System.IO.Path.GetFileNameWithoutExtension(path)}_{DateTime.Now:yyyyMMdd_HHmmss}.anim");
                System.IO.File.Copy(path, dst, true);
            }
            catch (Exception e) { Debug.LogWarning("[L4D] 애니메이션 백업 실패: " + e.Message); }
        }

        public bool SaveAs(string nameOrPath)
        {
            if (string.IsNullOrWhiteSpace(nameOrPath)) { _status = "파일 이름을 입력하세요"; return false; }
            string path = nameOrPath.Trim();
            if (!path.Contains("/"))
            {
                string dir = !string.IsNullOrEmpty(clipPath) && clipPath.EndsWith(".anim") ? System.IO.Path.GetDirectoryName(clipPath).Replace('\\', '/') : AnimRoot + "/Survivor/Actions";
                path = dir + "/" + path;
            }
            if (!path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) path += ".anim";
            return Save(path);
        }

        public bool Revert() => clip != null ? Load(clip) : false;
#else
        public bool Save(string path = null) { _status = "저장은 에디터에서만"; return false; }
        public bool SaveAs(string nameOrPath) => Save();
        public bool Revert() => false;
#endif

        static WeaponData GuessWeapon(string clipName)
        {
            GameDatabase db = GameDatabase.I;
            if (db == null || string.IsNullOrEmpty(clipName) || !clipName.StartsWith("Arms_")) return null;
            foreach (WeaponData d in db.Weapons)
                if (d != null && clipName.StartsWith("Arms_" + d.name + "_")) return d;
            return null;
        }

        // ---------------- 자세 ----------------

        // 지금 시각의 클립 자세를 모델에 (키를 안 찍은 변경은 사라진다)
        public void Apply()
        {
            if (!EnsureModel()) return;
            if (HasClip)
            {
                Evaluate(time, ref _pose);
                _handler.SetHumanPose(ref _pose);
            }
            _poseDirty = false;
            UpdateGun();
        }

        void Evaluate(float t, ref HumanPose p)
        {
            int n = HumanTrait.MuscleCount;
            if (p.muscles == null || p.muscles.Length != n) p.muscles = new float[n];
            for (int i = 0; i < n; i++) p.muscles[i] = _muscles[i].Evaluate(t);
            var bp = new Vector3(_root[0].Evaluate(t), _root[1].Evaluate(t), _root[2].Evaluate(t));
            if (inPlace) { bp.x = 0f; bp.z = 0f; }
            var q = new Quaternion(_root[3].Evaluate(t), _root[4].Evaluate(t), _root[5].Evaluate(t), _root[6].Evaluate(t));
            float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w);
            q = m > 1e-4f ? new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m) : Quaternion.identity;
            p.bodyPosition = bp;
            p.bodyRotation = q;
        }

        public void SetTime(float t)
        {
            float len = Length;
            time = Mathf.Clamp(t, 0f, Mathf.Max(len, t));
            Apply();
        }

        public int Frame => Mathf.RoundToInt(time * Fps);
        public int FrameCount => Mathf.RoundToInt(Length * Fps);

        // 본을 돌린 뒤 (핸들/드래그/슬라이더): 자동 키면 지금 시각에 키, 아니면 "키 안 찍은 변경"으로 표시
        public void OnPoseEdited()
        {
            if (!EnsureModel()) return;
            if (autoKey && HasClip) KeyAt(time, false);
            else { _poseDirty = true; UpdateGun(); }
        }

        // 편집 시작 (드래그 시작 등) — 되돌리기 지점
        public void BeginEdit() => PushUndo();

        // 드래그 중 (아직 확정 전): 총 미리보기만 따라간다
        public void MarkPoseDirty()
        {
            _poseDirty = true;
            UpdateGun();
        }

        public void KeyAt(float t, bool undo = true)
        {
            if (!EnsureModel()) return;
            if (!HasClip) { NewFromPose(""); return; }
            if (undo) PushUndo();
            t = Mathf.Max(0f, Mathf.Round(t * Fps) / Fps); // 키는 항상 프레임 위에
            _handler.GetHumanPose(ref _pose);
            // 한 자세 클립(길이 ≤ 2프레임)에서 기존 키를 고치면 모든 키를 같은 값으로 (두 키가 어긋나면 재생 중 자세가 흔들린다)
            List<float> keys = KeyTimes();
            bool single = Length <= 2.5f / Fps && keys.Exists(k => Mathf.Abs(k - t) < 0.25f / Fps);
            var times = single ? new List<float>(keys) : new List<float> { t };
            int n = HumanTrait.MuscleCount;
            float[] r = RootValues(_pose);
            foreach (float kt in times)
            {
                for (int i = 0; i < n; i++) Key(_muscles[i], kt, _pose.muscles[i]);
                for (int i = 0; i < 7; i++)
                {
                    // 제자리 보기 중엔 수평 이동(RootT.x/z)을 바꾸지 않는다
                    if (inPlace && (i == 0 || i == 2)) continue;
                    Key(_root[i], kt, r[i]);
                }
            }
            _dirty = true;
            _keyCache = null;
            time = t;
            Apply(); // 머슬 한계로 잘린 값을 보이는 그대로
        }

        static void Key(AnimationCurve c, float t, float v)
        {
            int idx = Find(c, t);
            if (idx >= 0)
            {
                Keyframe k = c[idx];
                k.value = v;
                idx = c.MoveKey(idx, k);
            }
            else idx = c.AddKey(new Keyframe(t, v));
            if (idx >= 0 && c.length > 2) c.SmoothTangents(idx, 0f);
        }

        static int Find(AnimationCurve c, float t)
        {
            for (int i = 0; i < c.length; i++) if (Mathf.Abs(c[i].time - t) < 0.5f / Fps * 0.5f) return i;
            return -1;
        }

        public bool HasKeyAt(float t) => HasClip && Find(_muscles[0], t) >= 0;

        public void DeleteKey(float t)
        {
            if (!HasClip) return;
            PushUndo();
            t = Mathf.Max(0f, Mathf.Round(t * Fps) / Fps);
            int removed = 0;
            foreach (AnimationCurve c in Curves())
            {
                int idx = Find(c, t);
                if (idx >= 0 && c.length > 1) { c.RemoveKey(idx); removed++; }
            }
            _dirty |= removed > 0;
            _keyCache = null;
            _status = removed > 0 ? $"키 삭제 ({t * Fps:0}프레임)" : "그 시각에 키가 없습니다";
            Apply();
        }

        IEnumerable<AnimationCurve> Curves()
        {
            foreach (AnimationCurve c in _muscles) yield return c;
            foreach (AnimationCurve c in _root) yield return c;
        }

        // 모든 커브의 키 시각 (합집합, 정렬)
        public List<float> KeyTimes()
        {
            if (_keyCache != null) return _keyCache;
            var list = new List<float>();
            if (HasClip)
                foreach (AnimationCurve c in Curves())
                    for (int i = 0; i < c.length; i++)
                    {
                        float t = c[i].time;
                        bool dup = false;
                        foreach (float x in list) if (Mathf.Abs(x - t) < 0.25f / Fps) { dup = true; break; }
                        if (!dup) list.Add(t);
                    }
            list.Sort();
            return _keyCache = list;
        }

        public void NextKey(int dir)
        {
            List<float> keys = KeyTimes();
            if (keys.Count == 0) return;
            float t = time;
            if (dir > 0) { foreach (float k in keys) if (k > t + 0.25f / Fps) { SetTime(k); return; } SetTime(keys[0]); }
            else { for (int i = keys.Count - 1; i >= 0; i--) if (keys[i] < t - 0.25f / Fps) { SetTime(keys[i]); return; } SetTime(keys[keys.Count - 1]); }
        }

        public void StepFrame(int d) => SetTime(Mathf.Max(0f, (Frame + d) / Fps));

        // 선택한 본만 클립 값(키를 찍기 전 자세)으로 되돌린다
        public void ResetBone(HumanBodyBones b)
        {
            Transform t = Bone(b);
            if (t == null || !HasClip) return;
            BeginEdit();
            var keep = new List<(Transform, Quaternion, Vector3)>();
            foreach (Transform x in _boneOf.Keys) keep.Add((x, x.localRotation, x.localPosition));
            Evaluate(time, ref _pose);
            _handler.SetHumanPose(ref _pose);
            Quaternion orig = t.localRotation;
            Vector3 origPos = t.localPosition;
            foreach ((Transform x, Quaternion r, Vector3 p) in keep) { x.localRotation = r; x.localPosition = p; }
            t.localRotation = orig;
            if (b == HumanBodyBones.Hips) t.localPosition = origPos;
            OnPoseEdited();
        }

        // 좌우 반전: 왼쪽 ↔ 오른쪽 머슬을 맞바꾸고 몸통의 좌우·비틀기는 부호를 바꾼다
        public void Mirror()
        {
            if (!EnsureModel()) return;
            BeginEdit();
            _handler.GetHumanPose(ref _pose);
            string[] names = HumanTrait.MuscleName;
            float[] m = (float[])_pose.muscles.Clone();
            for (int i = 0; i < names.Length; i++)
            {
                string nm = names[i];
                int other = -1;
                if (nm.StartsWith("Left ")) other = Array.IndexOf(names, "Right " + nm.Substring(5));
                else if (nm.StartsWith("Right ")) other = Array.IndexOf(names, "Left " + nm.Substring(6));
                if (other >= 0) m[i] = _pose.muscles[other];
                else if (nm.Contains("Left-Right")) m[i] = -_pose.muscles[i];
            }
            _pose.muscles = m;
            Quaternion q = _pose.bodyRotation;
            _pose.bodyRotation = new Quaternion(q.x, -q.y, -q.z, q.w);
            Vector3 p = _pose.bodyPosition;
            _pose.bodyPosition = new Vector3(-p.x, p.y, p.z);
            _handler.SetHumanPose(ref _pose);
            OnPoseEdited();
        }

        public void CopyPose()
        {
            if (!EnsureModel()) return;
            _handler.GetHumanPose(ref _pose);
            _clipMuscles = (float[])_pose.muscles.Clone();
            _clipPos = _pose.bodyPosition;
            _clipRot = _pose.bodyRotation;
            _status = $"자세 복사 ({Frame}프레임)";
        }

        public bool CanPaste => _clipMuscles != null;

        public void PastePose()
        {
            if (_clipMuscles == null || !EnsureModel()) return;
            BeginEdit();
            _pose.muscles = (float[])_clipMuscles.Clone();
            _pose.bodyPosition = _clipPos;
            _pose.bodyRotation = _clipRot;
            _handler.SetHumanPose(ref _pose);
            OnPoseEdited();
        }

        // 일부 근육만 한 키의 값으로 모든 키를 맞춘다 (첫 키에서 고친 오른손을 클립 전체에). prefixes = 커브 이름 앞부분 (Attr 규칙, 예 "Right Hand", "RightHand.")
        // 값만 바꾸고 기울기는 0 — 그 근육은 클립 내내 같은 값. 되돌리기 가능. 돌려주는 값 = 실제로 바뀐 근육 수
        public int SpreadKey(string[] prefixes, int keyIndex)
        {
            if (!HasClip) return 0;
            PushUndo();
            string[] names = HumanTrait.MuscleName;
            int changed = 0;
            for (int i = 0; i < _muscles.Length; i++)
            {
                string attr = Attr(names[i]);
                if (!Array.Exists(prefixes, x => x.Length > 0 && attr.StartsWith(x))) continue;
                Keyframe[] keys = _muscles[i].keys;
                if (keyIndex >= keys.Length) continue;
                float v = keys[keyIndex].value;
                bool diff = false;
                for (int k = 0; k < keys.Length; k++)
                {
                    diff |= Mathf.Abs(keys[k].value - v) > 1e-4f;
                    keys[k].value = v;
                    keys[k].inTangent = keys[k].outTangent = 0f;
                }
                _muscles[i] = new AnimationCurve(keys);
                if (diff) changed++;
            }
            _dirty = true;
            _keyCache = null;
            Apply();
            _status = $"키 {keyIndex} 값을 {string.Join("·", prefixes)} 모든 키에 (바뀐 근육 {changed}개)";
            return changed;
        }

#if UNITY_EDITOR
        // 리그 데이터와 저장된 파일이 다른 근육·루트 커브 수 (저장 안 한 편집이 있는지)
        public int DiffFromFile() => DiffFromFile(null);

        public int DiffFromFile(System.Text.StringBuilder detail)
        {
            var c = string.IsNullOrEmpty(clipPath) ? null : AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (c == null || !HasClip) return -1;
            var map = new Dictionary<string, AnimationCurve>();
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(c))
                if (b.type == typeof(Animator) && string.IsNullOrEmpty(b.path)) map[b.propertyName] = AnimationUtility.GetEditorCurve(c, b);
            int diff = 0;
            string[] names = HumanTrait.MuscleName;
            bool Same(string name, AnimationCurve a, AnimationCurve f)
            {
                if (f == null || a.length != f.length) { detail?.Append($" {name}(키 {a.length}/{(f != null ? f.length : 0)})"); return false; }
                bool same = true;
                var at = new List<string>();
                for (int k = 0; k < a.length; k++)
                    if (Mathf.Abs(a[k].time - f[k].time) > 1e-4f || Mathf.Abs(a[k].value - f[k].value) > 1e-4f)
                    {
                        same = false;
                        at.Add($"{a[k].time:F3}:{f[k].value:F3}→{a[k].value:F3}");
                    }
                if (!same) detail?.Append($" {name}[{string.Join(" ", at)}]");
                return same;
            }
            for (int i = 0; i < _muscles.Length; i++) if (!Same(Attr(names[i]), _muscles[i], map.TryGetValue(Attr(names[i]), out AnimationCurve f) ? f : null)) diff++;
            for (int i = 0; i < 7; i++) if (!Same(RootAttr[i], _root[i], map.TryGetValue(RootAttr[i], out AnimationCurve f) ? f : null)) diff++;
            return diff;
        }
#endif

        // ---------------- 되돌리기 ----------------

        void PushUndo()
        {
            _undo.Add(Take());
            if (_undo.Count > 80) _undo.RemoveAt(0);
            _redo.Clear();
        }

        Snapshot Take()
        {
            var s = new Snapshot { time = time };
            if (HasClip)
            {
                s.muscles = new Keyframe[_muscles.Length][];
                for (int i = 0; i < _muscles.Length; i++) s.muscles[i] = _muscles[i].keys;
                s.root = new Keyframe[7][];
                for (int i = 0; i < 7; i++) s.root[i] = _root[i].keys;
            }
            if (EnsureModel())
            {
                _handler.GetHumanPose(ref _pose);
                s.pose = (float[])_pose.muscles.Clone();
                s.bodyPos = _pose.bodyPosition;
                s.bodyRot = _pose.bodyRotation;
            }
            return s;
        }

        void Restore(Snapshot s)
        {
            if (s.muscles != null)
            {
                _muscles = new AnimationCurve[s.muscles.Length];
                for (int i = 0; i < s.muscles.Length; i++) _muscles[i] = new AnimationCurve(s.muscles[i]);
                _root = new AnimationCurve[7];
                for (int i = 0; i < 7; i++) _root[i] = new AnimationCurve(s.root[i]);
            }
            time = s.time;
            _keyCache = null;
            _dirty = true;
            if (s.pose != null && EnsureModel())
            {
                _pose.muscles = (float[])s.pose.Clone();
                _pose.bodyPosition = s.bodyPos;
                _pose.bodyRotation = s.bodyRot;
                _handler.SetHumanPose(ref _pose);
                Evaluate(time, ref _bindTmp);
                _poseDirty = !SameAs(_bindTmp, _pose);
                UpdateGun();
            }
            else Apply();
        }

        HumanPose _bindTmp;

        static bool SameAs(HumanPose a, HumanPose b)
        {
            if (a.muscles == null || b.muscles == null) return false;
            for (int i = 0; i < a.muscles.Length; i++) if (Mathf.Abs(a.muscles[i] - b.muscles[i]) > 0.01f) return false; // 머슬 왕복 오차
            return true;
        }

        public void Undo()
        {
            if (_undo.Count == 0) return;
            _redo.Add(Take());
            Snapshot s = _undo[_undo.Count - 1];
            _undo.RemoveAt(_undo.Count - 1);
            Restore(s);
            _status = "되돌리기";
        }

        public void Redo()
        {
            if (_redo.Count == 0) return;
            _undo.Add(Take());
            Snapshot s = _redo[_redo.Count - 1];
            _redo.RemoveAt(_redo.Count - 1);
            Restore(s);
            _status = "다시 하기";
        }

        // ---------------- 총 미리보기 (무기 팔 클립) ----------------

        void UpdateGun()
        {
            WeaponData d = gunPreview ? (previewWeapon != null ? previewWeapon : GuessWeapon(_clipName)) : null;
            if (d != _gunData || (d != null && _gun == null))
            {
                if (_gun != null) DestroyObj(_gun.gameObject);
                RemoveStale("PreviewGun"); // 스크립트 리로드 뒤 남은 미리보기 총
                _gun = null;
                _gunData = d;
                if (d != null && d.modelPrefab != null)
                {
                    GameObject g = Instantiate(d.modelPrefab, transform);
                    g.name = "PreviewGun";
                    g.hideFlags = HideFlags.DontSave;
                    foreach (Collider c in g.GetComponentsInChildren<Collider>(true)) DestroyObj(c);
                    // 편집 모드에선 WeaponModel.Awake 가 돌지 않아 총구 섬광이 켜진 채로 보인다
                    if (g.TryGetComponent(out WeaponModel wm))
                    {
                        if (wm.flash != null) wm.flash.SetActive(false);
                        if (wm.flashLight != null) wm.flashLight.enabled = false;
                    }
                    _gun = g.transform;
                }
            }
            UpdateProps();
            if (_gun == null || model == null) return;
            Transform sh = Bone(HumanBodyBones.RightUpperArm);
            if (sh == null) return;
            // 게임과 같은 규칙: 오른쪽 어깨 + shoulderToPivot(몸 좌표) + holdOffset, 정면 조준 (SurvivorAnimationBuilder 의 굽기와 같음)
            Vector3 stp = Vector3.zero; // 총 정렬 기준 = 오른쪽 어깨 관절
            GameDatabase db = GameDatabase.I;
            if (db != null && db.survivor != null && db.survivor.TryGetComponent(out SurvivorModel sm)) stp = sm.shoulderToPivot;
            Quaternion r = model.rotation;
            _gun.SetPositionAndRotation(sh.position + r * stp + r * _gunData.holdOffset, r * (_gunData.melee ? WeaponHandler.MeleeIdleRot : Quaternion.identity));
        }

        // 장전 소품 미리보기: 무기 재장전 클립(Arms_<무기>_Reload / _ReloadTac = 전술 재장전)이면 지금 시각 = 재장전 진행도로 소품을 손에 (떨어뜨리기는 안 함)
        [NonSerialized] ReloadPropDriver _props;
        readonly Transform[] _hands = new Transform[2], _mids = new Transform[2], _idx = new Transform[2], _lit = new Transform[2];

        public int PropCount => _props != null ? _props.ActiveCount : 0;
        // 총 미리보기·장전 소품에 쓰는 무기 (지정 무기 또는 클립 이름 Arms_<무기>_*)
        public WeaponData PreviewWeaponData => gunPreview ? (previewWeapon != null ? previewWeapon : GuessWeapon(_clipName)) : null;

        void UpdateProps()
        {
            if (model == null || !EnsureModel()) return;
            if (_props == null)
            {
                RemoveStale("ReloadProp_"); // 스크립트 리로드 뒤 남은 소품
                _props = new ReloadPropDriver(transform);
            }
            bool tac = IsTacticalClip;
            bool reload = _clipName.StartsWith("Arms_") && (_clipName.EndsWith("_Reload") || tac) && HasClip;
            WeaponData d = gunPreview ? (previewWeapon != null ? previewWeapon : GuessWeapon(_clipName)) : null;
            _hands[0] = Bone(HumanBodyBones.LeftHand); _hands[1] = Bone(HumanBodyBones.RightHand);
            _mids[0] = Bone(HumanBodyBones.LeftMiddleProximal); _mids[1] = Bone(HumanBodyBones.RightMiddleProximal);
            _idx[0] = Bone(HumanBodyBones.LeftIndexProximal); _idx[1] = Bone(HumanBodyBones.RightIndexProximal);
            _lit[0] = Bone(HumanBodyBones.LeftLittleProximal); _lit[1] = Bone(HumanBodyBones.RightLittleProximal);
            float palm = _hands[1] != null && _mids[1] != null ? Vector3.Distance(_hands[1].position, _mids[1].position) * 0.85f : 0.07f;
            float progress = reload && d != null ? Mathf.Clamp01(time / Mathf.Max(Length, 1e-4f)) : -1f;
            _props.Update(d != null ? d.arms : null, _gun != null ? _gun.GetComponent<WeaponModel>() : null, progress, _hands, _mids, _idx, _lit, palm, false, -1, -1, tac);
        }

        // 전술 재장전 클립 (Arms_<무기>_ReloadTac) — 장전 소품·숨김 구간은 WeaponArmPose.tactical
        public bool IsTacticalClip => _clipName != null && _clipName.StartsWith("Arms_") && _clipName.EndsWith("_ReloadTac");

        // 인스펙터에서 장전 소품 값을 고친 뒤 미리보기 갱신
        public void RefreshProps()
        {
            _props?.Clear();
            UpdateGun();
        }

        void RemoveStale(string prefix)
        {
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform c = transform.GetChild(i);
                if (c.name.StartsWith(prefix) && c != _gun) DestroyObj(c.gameObject);
            }
        }

        static void DestroyObj(UnityEngine.Object o)
        {
            if (o == null) return;
            if (Application.isPlaying) Destroy(o);
            else DestroyImmediate(o);
        }

        // ---------------- 게임 화면 (플레이 중) ----------------

        Camera _cam;
        float _camYaw = 200f, _camPitch = 12f, _camDist = 2.6f;
        Vector3 _camPan;
        Vector2 _listScroll, _panelScroll;
        string _filter = "", _saveName = "";
        bool _showList;
        List<string> _clipList;
        HumanBodyBones _hover = None;
        int _drag; // 0 없음, 1 본 회전, 2 궤도, 3 이동
        Vector3 _sliderEuler;
        Quaternion _sliderBase;
        bool _sliderActive;
        Material _lineMat;
        GUIStyle _box, _label, _small, _button, _title;
        Rect _panel;

        // 게임 씬에서 내 생존자 모델로 편집기를 띄운다 (F9 / DevTools.AnimEdit)
        public static AnimEditRig OpenInGame()
        {
            if (Active != null && Active._inGame) return Active;
            Survivor me = Survivor.Local;
            Vector3 pos = me != null ? me.Position + me.transform.forward * 3f : Vector3.zero;
            Quaternion rot = me != null ? Quaternion.LookRotation(-me.transform.forward) : Quaternion.identity;
            var go = new GameObject("AnimEditRig (게임 안)");
            go.transform.SetPositionAndRotation(pos, rot);
            go.SetActive(false);
            var rig = go.AddComponent<AnimEditRig>();
            rig._inGame = true;
            GameDatabase db = GameDatabase.I;
            if (db != null && db.survivorModels != null && db.survivorModels.Length > 0)
            {
                int slot = me != null ? Mathf.Clamp(me.Slot, 0, db.survivorModels.Length - 1) : 0;
                rig.modelPrefab = db.survivorModels[slot] != null ? db.survivorModels[slot] : db.survivorModels[0];
            }
            go.SetActive(true);
            rig._camYaw = go.transform.eulerAngles.y + 180f + 25f;
            PlayerController.LockCursor(false);
            return rig;
        }

        public void Close()
        {
            if (_inGame) Destroy(gameObject);
            else enabled = false;
        }

        // 개발용 단축키 (PlayerController 가 매 프레임 부른다): F9 = 게임 안 편집기 열기/닫기
        public static void DevHotkey()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || !kb.f9Key.wasPressedThisFrame) return;
            if (Active != null && Active._inGame) Active.Close();
            else if (!PauseMenu.IsOpen) OpenInGame();
        }

        Camera EditCamera()
        {
            if (!_inGame) return Camera.main;
            if (_cam == null)
            {
                var go = new GameObject("AnimEditCam");
                _cam = go.AddComponent<Camera>();
                _cam.depth = 50;
                _cam.nearClipPlane = 0.03f;
                _cam.fieldOfView = 45f;
                var l = go.AddComponent<Light>();
                l.type = LightType.Point;
                l.range = 8f;
                l.intensity = 2.5f;
            }
            return _cam;
        }

        void Update()
        {
            if (!Application.isPlaying) return;
            if (_playing && HasClip)
            {
                float len = Length;
                float t = time + Time.unscaledDeltaTime;
                if (t > len) t = _loop ? Mathf.Repeat(t, Mathf.Max(len, 1e-3f)) : len;
                time = t;
                if (!_loop && t >= len) _playing = false;
                Apply();
            }
            if (_inGame && Cursor.lockState == CursorLockMode.Locked) PlayerController.LockCursor(false);
            UpdateCamera();
        }

        void UpdateCamera()
        {
            Camera cam = EditCamera();
            if (cam == null || model == null) return;
            Transform hips = Bone(HumanBodyBones.Hips);
            Vector3 focus = (hips != null ? hips.position : model.position + Vector3.up) + _camPan;
            Quaternion q = Quaternion.Euler(_camPitch, _camYaw, 0f);
            cam.transform.SetPositionAndRotation(focus - q * Vector3.forward * _camDist, q);
        }

        void EnsureStyles()
        {
            if (_box != null) return;
            Font f = GameDatabase.I != null ? GameDatabase.I.uiFont : null;
            _box = new GUIStyle(GUI.skin.box) { font = f, alignment = TextAnchor.UpperLeft };
            _label = new GUIStyle(GUI.skin.label) { font = f, fontSize = 13, wordWrap = true };
            _small = new GUIStyle(_label) { fontSize = 11 };
            _button = new GUIStyle(GUI.skin.button) { font = f, fontSize = 12 };
            _title = new GUIStyle(_label) { fontSize = 16, fontStyle = FontStyle.Bold };
            _lineMat = new Material(Shader.Find("Hidden/Internal-Colored")) { hideFlags = HideFlags.HideAndDontSave };
            _lineMat.SetInt("_ZTest", (int)UnityEngine.Rendering.CompareFunction.Always);
            _lineMat.SetInt("_Cull", 0);
            _lineMat.SetInt("_ZWrite", 0);
        }

        void OnGUI()
        {
            if (!Application.isPlaying || !EnsureModel()) return;
            EnsureStyles();
            Camera cam = EditCamera();
            _panel = new Rect(8, 8, 330, Screen.height - 16);
            Event e = Event.current;
            bool overPanel = _panel.Contains(e.mousePosition);

            // 본 표시 + 선택 (패널 밖)
            if (cam != null)
            {
                _hover = overPanel ? None : PickBone(cam, e.mousePosition, 14f);
                if (e.type == EventType.Repaint) DrawBones(cam);
                HandleViewInput(cam, e, overPanel);
            }
            DrawPanel();
        }

        Vector2 ToGui(Camera cam, Vector3 world, out bool front)
        {
            Vector3 s = cam.WorldToScreenPoint(world);
            front = s.z > 0f;
            return new Vector2(s.x, Screen.height - s.y);
        }

        HumanBodyBones PickBone(Camera cam, Vector2 mouse, float radius)
        {
            HumanBodyBones best = None;
            float bd = radius * radius;
            foreach (KeyValuePair<Transform, HumanBodyBones> kv in _boneOf)
            {
                if (!Visible(kv.Value)) continue;
                Vector2 p = ToGui(cam, kv.Key.position, out bool front);
                if (!front) continue;
                float d = (p - mouse).sqrMagnitude;
                if (d < bd) { bd = d; best = kv.Value; }
            }
            return best;
        }

        public static Color BoneColor(HumanBodyBones b)
        {
            string n = b.ToString();
            if (n.StartsWith("Left")) return new Color(0.35f, 0.65f, 1f);
            if (n.StartsWith("Right")) return new Color(1f, 0.45f, 0.4f);
            return new Color(1f, 0.85f, 0.35f);
        }

        void DrawBones(Camera cam)
        {
            _lineMat.SetPass(0);
            GL.PushMatrix();
            GL.LoadPixelMatrix();
            GL.Begin(GL.LINES);
            foreach ((HumanBodyBones a, HumanBodyBones b) in _pairs)
            {
                if (!Visible(b)) continue;
                Transform ta = Bone(a), tb = Bone(b);
                if (ta == null || tb == null) continue;
                // OnGUI 안의 GL 픽셀 행렬은 위가 원점(GUI 좌표)이라 화면 좌표의 y 를 뒤집는다
                Vector2 pa = ToGui(cam, ta.position, out bool fa), pb = ToGui(cam, tb.position, out bool fb);
                if (!fa || !fb) continue;
                Color c = BoneColor(b);
                if (b == selected || a == selected) c = Color.Lerp(c, Color.white, 0.6f);
                GL.Color(new Color(c.r, c.g, c.b, 0.9f));
                // 두께 2px (가로/세로로 한 번 더)
                GL.Vertex3(pa.x, pa.y, 0f); GL.Vertex3(pb.x, pb.y, 0f);
                GL.Vertex3(pa.x + 1f, pa.y, 0f); GL.Vertex3(pb.x + 1f, pb.y, 0f);
                GL.Vertex3(pa.x, pa.y + 1f, 0f); GL.Vertex3(pb.x, pb.y + 1f, 0f);
            }
            GL.End();
            GL.PopMatrix();
            foreach (KeyValuePair<Transform, HumanBodyBones> kv in _boneOf)
            {
                if (!Visible(kv.Value)) continue;
                Vector2 p = ToGui(cam, kv.Key.position, out bool front);
                if (!front) continue;
                bool sel = kv.Value == selected, hov = kv.Value == _hover;
                float s = sel ? 14f : hov ? 12f : IsFinger(kv.Value) ? 6f : 9f;
                Color c = sel ? Color.yellow : hov ? Color.white : BoneColor(kv.Value);
                GUI.color = Color.black;
                GUI.DrawTexture(new Rect(p.x - s * 0.5f - 1f, p.y - s * 0.5f - 1f, s + 2f, s + 2f), Texture2D.whiteTexture);
                GUI.color = c;
                GUI.DrawTexture(new Rect(p.x - s * 0.5f, p.y - s * 0.5f, s, s), Texture2D.whiteTexture);
            }
            GUI.color = Color.white;
            if (_hover != None)
            {
                Vector2 p = ToGui(cam, Bone(_hover).position, out _);
                GUI.Label(new Rect(p.x + 10f, p.y - 10f, 260f, 22f), _hover.ToString(), _label);
            }
        }

        void HandleViewInput(Camera cam, Event e, bool overPanel)
        {
            switch (e.type)
            {
                case EventType.MouseDown:
                    if (overPanel) return;
                    if (e.button == 0)
                    {
                        if (_hover != None) { Select(_hover); _drag = 0; }
                        else if (selected != None) { BeginEdit(); _drag = 1; }
                    }
                    else if (e.button == 1) _drag = 2;
                    else if (e.button == 2) _drag = 3;
                    e.Use();
                    break;
                case EventType.MouseDrag:
                    if (_drag == 1)
                    {
                        Transform t = Bone(selected);
                        if (t != null)
                        {
                            Quaternion q = e.shift
                                ? Quaternion.AngleAxis(-e.delta.x * 0.5f, cam.transform.forward)
                                : Quaternion.AngleAxis(e.delta.x * 0.5f, cam.transform.up) * Quaternion.AngleAxis(e.delta.y * 0.5f, cam.transform.right);
                            t.rotation = q * t.rotation;
                            _poseDirty = true;
                            UpdateGun();
                        }
                    }
                    else if (_drag == 2) { _camYaw += e.delta.x * 0.3f; _camPitch = Mathf.Clamp(_camPitch + e.delta.y * 0.3f, -80f, 85f); }
                    else if (_drag == 3) _camPan += (-cam.transform.right * e.delta.x + cam.transform.up * e.delta.y) * (0.0015f * _camDist);
                    if (_drag != 0) e.Use();
                    break;
                case EventType.MouseUp:
                    if (_drag == 1) OnPoseEdited();
                    if (_drag != 0) e.Use();
                    _drag = 0;
                    break;
                case EventType.ScrollWheel:
                    if (overPanel) return;
                    _camDist = Mathf.Clamp(_camDist * (1f + e.delta.y * 0.05f), 0.4f, 12f);
                    e.Use();
                    break;
                case EventType.KeyDown:
                    if (e.control && e.keyCode == KeyCode.Z) { Undo(); e.Use(); }
                    else if (e.control && e.keyCode == KeyCode.Y) { Redo(); e.Use(); }
                    else if (e.control && e.keyCode == KeyCode.S) { Save(); e.Use(); }
                    else if (e.keyCode == KeyCode.K) { KeyAt(time); e.Use(); }
                    else if (e.keyCode == KeyCode.Comma) { StepFrame(-1); e.Use(); }
                    else if (e.keyCode == KeyCode.Period) { StepFrame(1); e.Use(); }
                    break;
            }
        }

        public void Select(HumanBodyBones b)
        {
            selected = b;
            _sliderActive = false;
            _sliderEuler = Vector3.zero;
        }

        void DrawPanel()
        {
            GUI.Box(_panel, GUIContent.none, _box);
            GUILayout.BeginArea(new Rect(_panel.x + 8, _panel.y + 6, _panel.width - 16, _panel.height - 12));
            _panelScroll = GUILayout.BeginScrollView(_panelScroll);
            GUILayout.BeginHorizontal();
            GUILayout.Label("애니메이션 편집기", _title);
            if (_inGame && GUILayout.Button("닫기 (F9)", _button, GUILayout.Width(80))) { Close(); GUILayout.EndHorizontal(); GUILayout.EndScrollView(); GUILayout.EndArea(); return; }
            GUILayout.EndHorizontal();

            // 클립
            GUILayout.Label($"{(_clipName == "" ? "(클립 없음)" : _clipName)}{(_dirty ? " *" : "")}{(_readOnly ? "  [읽기 전용]" : "")}", _label);
            GUILayout.Label(clipPath, _small);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(_showList ? "목록 닫기" : "불러오기…", _button)) { _showList = !_showList; _clipList = null; }
            if (GUILayout.Button("새 클립(현재 자세)", _button)) NewFromPose(_saveName);
            GUILayout.EndHorizontal();
#if UNITY_EDITOR
            if (_showList)
            {
                if (_clipList == null) _clipList = ListClips();
                _filter = GUILayout.TextField(_filter);
                _listScroll = GUILayout.BeginScrollView(_listScroll, GUILayout.Height(220));
                foreach (string entry in _clipList)
                {
                    if (_filter.Length > 0 && entry.IndexOf(_filter, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    string label = entry.Replace(AnimRoot + "/", "");
                    if (GUILayout.Button(label, _small)) { Load(entry); _showList = false; }
                }
                GUILayout.EndScrollView();
            }
#endif
            GUILayout.Space(6);

            // 타임라인
            if (HasClip)
            {
                float len = Length;
                GUILayout.Label($"시각 {time:0.000}s · 프레임 {Frame} / {FrameCount}{(HasKeyAt(time) ? "  ◆키" : "")}{(_poseDirty ? "  (키 안 찍은 변경)" : "")}", _label);
                float nt = GUILayout.HorizontalSlider(time, 0f, Mathf.Max(len, 1f / Fps));
                Rect sr = GUILayoutUtility.GetLastRect();
                if (Event.current.type == EventType.Repaint)
                    foreach (float k in KeyTimes())
                    {
                        float x = Mathf.Lerp(sr.x + 6f, sr.xMax - 6f, len > 0f ? k / len : 0f);
                        GUI.color = Color.yellow;
                        GUI.DrawTexture(new Rect(x - 2f, sr.yMax - 4f, 4f, 6f), Texture2D.whiteTexture);
                    }
                GUI.color = Color.white;
                if (!Mathf.Approximately(nt, time)) { _playing = false; SetTime(Mathf.Round(nt * Fps) / Fps); }
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("◀◆", _button)) NextKey(-1);
                if (GUILayout.Button("◀", _button)) StepFrame(-1);
                if (GUILayout.Button(_playing ? "■" : "▶", _button)) _playing = !_playing;
                if (GUILayout.Button("▶", _button)) StepFrame(1);
                if (GUILayout.Button("◆▶", _button)) NextKey(1);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("키 설정 (K)", _button)) KeyAt(time);
                if (GUILayout.Button("키 삭제", _button)) DeleteKey(time);
                autoKey = GUILayout.Toggle(autoKey, "자동 키", _button);
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("+1프레임 늘리기", _button)) SetTime(len + 1f / Fps);
                _loop = GUILayout.Toggle(_loop, "반복 재생", _button);
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(6);

            // 자세
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("복사", _button)) CopyPose();
            GUI.enabled = CanPaste;
            if (GUILayout.Button("붙여넣기", _button)) PastePose();
            GUI.enabled = true;
            if (GUILayout.Button("좌우 반전", _button)) Mirror();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = _undo.Count > 0;
            if (GUILayout.Button($"되돌리기 ({_undo.Count})", _button)) Undo();
            GUI.enabled = _redo.Count > 0;
            if (GUILayout.Button($"다시 ({_redo.Count})", _button)) Redo();
            GUI.enabled = true;
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            // 선택한 본
            Transform sb = Bone(selected);
            GUILayout.Label($"선택: {(sb != null ? selected.ToString() : "없음")}", _label);
            if (sb != null)
            {
                if (!_sliderActive) _sliderBase = sb.localRotation;
                Vector3 prev = _sliderEuler;
                GUILayout.BeginHorizontal(); GUILayout.Label("X", _small, GUILayout.Width(14)); _sliderEuler.x = GUILayout.HorizontalSlider(_sliderEuler.x, -90f, 90f); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); GUILayout.Label("Y", _small, GUILayout.Width(14)); _sliderEuler.y = GUILayout.HorizontalSlider(_sliderEuler.y, -90f, 90f); GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal(); GUILayout.Label("Z", _small, GUILayout.Width(14)); _sliderEuler.z = GUILayout.HorizontalSlider(_sliderEuler.z, -90f, 90f); GUILayout.EndHorizontal();
                if (prev != _sliderEuler)
                {
                    if (!_sliderActive) { BeginEdit(); _sliderActive = true; }
                    sb.localRotation = _sliderBase * Quaternion.Euler(_sliderEuler);
                    _poseDirty = true;
                    UpdateGun();
                }
                // 슬라이더를 놓으면(드래그 중인 컨트롤 없음) 확정 — 다음 조절은 지금 자세에서
                if (_sliderActive && GUIUtility.hotControl == 0)
                {
                    _sliderActive = false;
                    _sliderEuler = Vector3.zero;
                    OnPoseEdited();
                }
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("이 본 되돌리기", _button)) ResetBone(selected);
                if (GUILayout.Button("부모 본", _button)) SelectParent();
                GUILayout.EndHorizontal();
            }
            GUILayout.Space(6);

            // 보기
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("앞", _button)) CameraPreset("front");
            if (GUILayout.Button("뒤", _button)) CameraPreset("back");
            if (GUILayout.Button("오른쪽", _button)) CameraPreset("right");
            if (GUILayout.Button("왼쪽", _button)) CameraPreset("left");
            if (GUILayout.Button("위", _button)) CameraPreset("top");
            GUILayout.EndHorizontal();
            bool f = GUILayout.Toggle(showFingers, "손가락 본 표시", _button);
            if (f != showFingers) showFingers = f;
            bool ip = GUILayout.Toggle(inPlace, "제자리 (수평 이동 무시)", _button);
            if (ip != inPlace) { inPlace = ip; Apply(); }
            bool gp = GUILayout.Toggle(gunPreview, "총 미리보기 (무기 팔 클립)", _button);
            if (gp != gunPreview) { gunPreview = gp; UpdateGun(); }
            GUILayout.Space(6);

            // 저장
            GUILayout.BeginHorizontal();
            GUI.enabled = HasClip && !_readOnly && !string.IsNullOrEmpty(clipPath);
            if (GUILayout.Button("저장 (Ctrl+S)", _button)) Save();
            GUI.enabled = true;
            if (GUILayout.Button("원본 다시", _button)) Revert();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            _saveName = GUILayout.TextField(_saveName);
            if (GUILayout.Button("다른 이름으로", _button, GUILayout.Width(100))) SaveAs(_saveName);
            GUILayout.EndHorizontal();
            GUILayout.Label(_status, _small);
            GUILayout.Space(6);
            GUILayout.Label("좌클릭 = 본 선택 · 선택 후 빈 곳 좌드래그 = 본 회전 (Shift = 화면 축으로 굴리기)\n우드래그 = 카메라 회전 · 휠 = 확대 · 가운데 드래그 = 이동\nK = 키 · , . = 프레임 · Ctrl+Z/Y = 되돌리기/다시 · Ctrl+S = 저장", _small);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // 에이전트 검증용 명령 (편집 모드 AnimEditorSetup.Do / 플레이 중 DevTools.AnimEditDo):
        //  load 경로[|클립] · time 초 · rotate 본,x,y,z(로컬 오일러 더하기) · key · delete · mirror · undo · redo · copy · paste · save [경로] · revert · new 이름 · fingers 0|1 · info
        //  spread 커브 앞부분;…[,키 번호] (그 근육들을 모든 키에서 그 키 값으로) · diff (저장된 파일과 다른 커브 수)
        public string Command(string cmd)
        {
            string[] p = (cmd ?? "").Trim().Split(new[] { ' ' }, 2);
            string a = p.Length > 1 ? p[1].Trim() : "";
            System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
            switch (p[0])
            {
#if UNITY_EDITOR
                case "load": Load(a); break;
#endif
                case "time": SetTime(float.Parse(a, inv)); break;
                case "rotate":
                {
                    string[] q = a.Split(',');
                    var b = (HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), q[0]);
                    Transform t = Bone(b);
                    if (t == null) return "no bone " + q[0];
                    Select(b);
                    BeginEdit();
                    t.localRotation *= Quaternion.Euler(float.Parse(q[1], inv), float.Parse(q[2], inv), float.Parse(q[3], inv));
                    OnPoseEdited();
                    break;
                }
                case "select": Select((HumanBodyBones)Enum.Parse(typeof(HumanBodyBones), a)); break;
                case "key": KeyAt(time); break;
                case "delete": DeleteKey(time); break;
                case "mirror": Mirror(); break;
                case "undo": Undo(); break;
                case "redo": Redo(); break;
                case "copy": CopyPose(); break;
                case "paste": PastePose(); break;
                case "save": Save(string.IsNullOrEmpty(a) ? null : a); break;
                case "revert": Revert(); break;
                case "new": NewFromPose(a); break;
                case "fingers": showFingers = a == "1"; break;
                case "play": _playing = a != "0"; break;
                case "cam": CameraPreset(a); break;
                case "spread":
                {
                    // spread 앞부분;앞부분[,키 번호]
                    string[] q = a.Split(',');
                    SpreadKey(q[0].Split(';'), q.Length > 1 ? int.Parse(q[1]) : 0);
                    break;
                }
#if UNITY_EDITOR
                case "diff":
                {
                    var d = new System.Text.StringBuilder();
                    _status = $"파일과 다른 커브 {DiffFromFile(d)}개 (키 시각:파일→리그){d}";
                    break;
                }
#endif
                case "info": break;
                default: return "unknown: " + p[0];
            }
            Transform hips = Bone(HumanBodyBones.Hips), sel = Bone(selected);
            return $"clip={_clipName} dirty={_dirty} poseDirty={_poseDirty} t={time:0.000} frame={Frame}/{FrameCount} keys={KeyTimes().Count} undo={_undo.Count} " +
                   $"sel={selected} selLocal={(sel != null ? sel.localEulerAngles.ToString("F1") : "-")} hips={(hips != null ? hips.position.ToString("F2") : "-")} gun={(_gunData != null ? _gunData.name : "-")} | {_status}";
        }

        // 카메라 시점 (게임 화면 편집): front/back/left/right/top 또는 "yaw,pitch[,거리]" (모델 기준)
        public void CameraPreset(string v)
        {
            float baseYaw = model != null ? model.eulerAngles.y : transform.eulerAngles.y;
            switch (v)
            {
                case "front": _camYaw = baseYaw + 180f; _camPitch = 5f; break;
                case "back": _camYaw = baseYaw; _camPitch = 5f; break;
                case "right": _camYaw = baseYaw - 90f; _camPitch = 5f; break;
                case "left": _camYaw = baseYaw + 90f; _camPitch = 5f; break;
                case "top": _camYaw = baseYaw; _camPitch = 85f; break;
                default:
                {
                    string[] q = v.Split(',');
                    var inv = System.Globalization.CultureInfo.InvariantCulture;
                    if (q.Length >= 2) { _camYaw = baseYaw + float.Parse(q[0], inv); _camPitch = float.Parse(q[1], inv); }
                    if (q.Length >= 3) _camDist = float.Parse(q[2], inv);
                    break;
                }
            }
            _camPan = Vector3.zero;
        }

        public void SelectParent()
        {
            foreach ((HumanBodyBones a, HumanBodyBones b) in _pairs)
                if (b == selected) { Select(a); return; }
        }
    }
}
