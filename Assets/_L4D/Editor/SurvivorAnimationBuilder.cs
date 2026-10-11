using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 생존자 애니메이션 데이터 빌더 (메뉴 L4DLike/Build Survivor Animations).
    //  1) 외부 이동 클립(Quaternius Universal Animation Library, CC0) 임포트 설정: 휴머노이드, 필요한 테이크만, *_Loop 루프, 루트 이동은 포즈에 굽기
    //  2) 이동 클립 측정 → SurvivorAnimSet: 디딘 발이 뒤로 밀리는 속도(= 미끄러짐 없는 이동 속도), 왼발이 가장 앞에 오는 위상, 기준 다리 길이
    //  3) 무기별 팔 클립(Animations/Weapons/Arms_<무기>_Hold/_Reload.anim): 없을 때만 기준 모델(하진)에서 IK 로 생성 → 이후엔 손으로 편집 가능
    //     (Reset Weapon Arm Clips = 다시 생성). 매 빌드 클립을 기준 모델에서 샘플링해 손 위치/방향/팔꿈치를 WeaponData.arms 에 굽는다
    public static partial class SurvivorAnimationBuilder
    {
        const string Root = "Assets/_L4D";
        public const string SourceFbx = Root + "/Animations/Survivor/Quaternius/UAL1_Standard.fbx";
        public const string ArmsDir = Root + "/Animations/Weapons";
        const string SetPath = Root + "/Generated/Data/SurvivorAnimSet.asset";
        const string DbPath = Root + "/Resources/L4DDatabase.asset";
        const string ReferenceModel = Root + "/Generated/Prefabs/Characters/Survivor_ENO_Black.prefab";
        const string ImportMark = "l4d-anim-v1";
        const int ReloadSamples = 61; // 손잡이 당김 같은 짧은 동작도 따라가게 (이전 25)
        const float ClipFps = 30f;

        static readonly string[] Takes =
        {
            "Idle_Loop", "Walk_Loop", "Jog_Fwd_Loop", "Sprint_Loop", "Crouch_Idle_Loop", "Crouch_Fwd_Loop",
            "Jump_Start", "Jump_Loop", "Jump_Land", "Pistol_Idle_Loop", "Pistol_Aim_Neutral",
        };

        [MenuItem("L4DLike/Build Survivor Animations")]
        public static void BuildMenu() => Debug.Log("[L4D] Survivor animations: " + Build(false));

        [MenuItem("L4DLike/Reset Weapon Arm Clips")]
        public static void ResetMenu() => Debug.Log("[L4D] Survivor animations (arm clips reset): " + Build(true));

        // invoke L4D.EditorTools.SurvivorAnimationBuilder.BuildNow [reset]
        public static string BuildNow(string arg) => Build(arg == "reset");

        // 무기 팔 클립의 손 자세만 다시 굽는다 (애니메이션 편집기로 팔 클립을 저장한 뒤 — 이동 클립 측정은 건너뜀)
        // 총 자리가 무기마다 delta(몸 좌표, m)만큼 옮겨질 때: 무기 팔 클립의 손을 같은 만큼 옮긴다 — 손가락·손 방향은 그대로, 팔 머슬만 다시(IK).
        // 손이 총에 붙은 비율(지금 굽힌 gunWeight)만큼 옮긴다 (재장전의 탄창 주머니 구간 = 몸 기준이라 그대로). 원본은 AssetBackups/GunAlign_<시각>/ 에
        public static string ShiftArmClips(Dictionary<WeaponData, Vector3> deltas)
        {
            if (deltas == null || deltas.Count == 0) return "shift arms: 없음";
            var refPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ReferenceModel);
            if (refPrefab == null) return "shift arms: no reference model";
            string backup = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(Application.dataPath), "AssetBackups", $"GunAlign_{System.DateTime.Now:yyyyMMdd_HHmmss}");
            System.IO.Directory.CreateDirectory(backup);
            var sb = new StringBuilder("shift arms:");
            using (var r = new Ref(refPrefab, Vector3.zero))
            {
                foreach (KeyValuePair<WeaponData, Vector3> kv in deltas)
                {
                    WeaponData d = kv.Key;
                    if (d == null || d.arms == null) continue;
                    for (int k = 0; k < 3; k++)
                    {
                        AnimationClip clip = k == 0 ? d.arms.hold : k == 1 ? d.arms.reload : d.arms.tactical != null ? d.arms.tactical.clip : null;
                        if (clip == null) continue;
                        string path = AssetDatabase.GetAssetPath(clip);
                        System.IO.File.Copy(path, System.IO.Path.Combine(backup, System.IO.Path.GetFileName(path)), true);
                        int n = ShiftClip(r, clip, d, k, kv.Value);
                        sb.Append($" {clip.name}({n}키)");
                    }
                }
            }
            AssetDatabase.SaveAssets();
            return sb + $" · 백업 {backup}";
        }

        static readonly string[] ArmMuscles = { "Arm Down-Up", "Arm Front-Back", "Arm Twist In-Out", "Forearm Stretch", "Forearm Twist In-Out", "Hand Down-Up", "Hand In-Out" };

        // variant: 0 = 유지, 1 = 재장전, 2 = 전술 재장전
        static int ShiftClip(Ref r, AnimationClip clip, WeaponData d, int variant, Vector3 delta)
        {
            string[] names = HumanTrait.MuscleName;
            var curves = new List<(int idx, EditorCurveBinding b, AnimationCurve c)>();
            foreach (string side in new[] { "Left", "Right" })
                foreach (string m in ArmMuscles)
                {
                    string name = side + " " + m;
                    int idx = System.Array.IndexOf(names, name);
                    var b = EditorCurveBinding.FloatCurve("", typeof(Animator), Attr(name));
                    AnimationCurve c = AnimationUtility.GetEditorCurve(clip, b);
                    if (idx >= 0 && c != null && c.length > 0) curves.Add((idx, b, c));
                }
            if (curves.Count == 0) return 0;
            var times = new List<float>();
            foreach (var e in curves)
                for (int i = 0; i < e.c.length; i++)
                {
                    float kt = e.c[i].time;
                    if (!times.Exists(t => Mathf.Abs(t - kt) < 1e-4f)) times.Add(kt);
                }
            times.Sort();
            float len = Mathf.Max(clip.length, 1e-4f);
            var pose = new HumanPose();
            foreach (float t in times)
            {
                r.s.Sample(clip, t);
                ArmSample smp = variant == 2 ? d.arms.SampleReload(t / len, true) : variant == 1 && d.arms.HasReload ? d.arms.SampleReload(t / len) : d.arms.holdSample;
                for (int side = 0; side < 2; side++)
                {
                    float w = !d.arms.baked ? 1f : side == 0 ? smp.left.gunWeight : smp.right.gunWeight;
                    if (w <= 0.001f) continue;
                    Vector3 f = HumanoidIK.FingerDir(r.hand[side], r.middle[side]);
                    Vector3 n = HumanoidIK.PalmNormal(side == 0, r.hand[side], r.middle[side], r.index[side], r.little[side]);
                    Vector3 grip = HumanoidIK.PalmCenter(r.hand[side], f, n, r.palmLength) + delta * w;
                    Vector3 elbow = r.lower[side].position + delta * w;
                    Vector3 pole = elbow + (elbow - (r.upper[side].position + grip) * 0.5f).normalized * 0.3f;
                    r.PoseHand(side, grip, f, n, pole);
                }
                r.handler.GetHumanPose(ref pose);
                foreach (var e in curves)
                    for (int i = 0; i < e.c.length; i++)
                        if (Mathf.Abs(e.c[i].time - t) < 1e-4f)
                        {
                            Keyframe key = e.c[i];
                            key.value = pose.muscles[e.idx];
                            e.c.MoveKey(i, key);
                        }
                r.s.RestoreBind();
            }
            foreach (var e in curves) AnimationUtility.SetEditorCurve(clip, e.b, e.c);
            EditorUtility.SetDirty(clip);
            return times.Count;
        }

        public static string BakeArmsOnly()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DbPath);
            if (db == null) return "no database";
            string r = BuildArms(db, false);
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
            return r;
        }

        // 한 무기의 재장전 팔 클립만 코드 규칙으로 다시 만들고 손 자세를 다시 굽는다 (원본은 AssetBackups/ArmClips/ 에 복사)
        // invoke L4D.EditorTools.SurvivorAnimationBuilder.RegenerateReload AssaultRifle
        public static string RegenerateReload(string weapon)
        {
            string path = $"{ArmsDir}/Arms_{weapon.Trim()}_Reload.anim";
            if (System.IO.File.Exists(path))
            {
                string dir = "AssetBackups/ArmClips";
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.Copy(path, $"{dir}/Arms_{weapon.Trim()}_Reload_{System.DateTime.Now:yyyyMMdd_HHmmss}.anim", true);
            }
            _regenReload = weapon.Trim();
            try { return BakeArmsOnly(); }
            finally { _regenReload = null; }
        }

        static string _regenReload;

        // 전술 재장전 팔 클립(Arms_<무기>_ReloadTac)을 코드 규칙으로 다시 만들고 손 자세·전술 소품을 다시 굽는다 (all = 모든 탄창 무기)
        // invoke L4D.EditorTools.SurvivorAnimationBuilder.RegenerateTactical AssaultRifle
        public static string RegenerateTactical(string weapon)
        {
            weapon = string.IsNullOrWhiteSpace(weapon) ? "all" : weapon.Trim();
            foreach (string path in System.IO.Directory.GetFiles(ArmsDir, "Arms_*_ReloadTac.anim"))
            {
                string n = System.IO.Path.GetFileNameWithoutExtension(path);
                if (weapon != "all" && n != $"Arms_{weapon}_ReloadTac") continue;
                string dir = "AssetBackups/ArmClips";
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.Copy(path, $"{dir}/{n}_{System.DateTime.Now:yyyyMMdd_HHmmss}.anim", true);
            }
            _regenTac = weapon;
            try { return BakeArmsOnly(); }
            finally { _regenTac = null; }
        }

        static string _regenTac;

        // 한 무기의 팔 클립 셋(Hold · Reload · ReloadTac)을 코드 규칙으로 다시 만들고 손 자세를 다시 굽는다 (총 모델을 바꿨을 때, 원본은 AssetBackups/ArmClips/)
        // invoke L4D.EditorTools.SurvivorAnimationBuilder.RegenerateArms Pistol
        public static string RegenerateArms(string weapon)
        {
            weapon = (weapon ?? "").Trim();
            string dir = "AssetBackups/ArmClips";
            System.IO.Directory.CreateDirectory(dir);
            foreach (string suffix in new[] { "Hold", "Reload", "ReloadTac" })
            {
                string path = $"{ArmsDir}/Arms_{weapon}_{suffix}.anim";
                if (System.IO.File.Exists(path)) System.IO.File.Copy(path, $"{dir}/Arms_{weapon}_{suffix}_{System.DateTime.Now:yyyyMMdd_HHmmss}.anim", true);
            }
            _regenHold = _regenReload = _regenTac = weapon;
            try { return BakeArmsOnly(); }
            finally { _regenHold = _regenReload = _regenTac = null; }
        }

        static string _regenHold;

        // 권총의 실제 부품 자리 (총 로컬): 탄창 축(밑면·윗면 가운데 — 손잡이 각도만큼 기울어 있다) + 슬라이드(블렌드 셰이프로 움직이는 정점)
        //  → 탄창을 넣는 손은 탄창 밑면 아래에서 탄창 축을 따라 밀고, 슬라이드를 당기는 손은 슬라이드 뒤쪽 위를 덮어 잡아 슬라이드가 실제로 움직이는 거리만큼 당긴다
        sealed class PistolGeo
        {
            public bool hasMag, hasSlide;
            public Vector3 magBottom, magTop;
            public Vector3 slideGrab; // 왼손바닥 가운데 (슬라이드 뒤쪽 윗면 위)
            public float travel;      // 슬라이드가 뒤로 가는 거리 (m)
        }

        static PistolGeo MeasurePistol(WeaponModel g, GunReloadRig rig)
        {
            var pg = new PistolGeo();
            Transform gt = g.transform;
            if (g.magazine != null && g.magazine.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null)
            {
                Vector3[] v = mf.sharedMesh.vertices.Select(x => gt.InverseTransformPoint(mf.transform.TransformPoint(x))).ToArray();
                float minY = v.Min(x => x.y), maxY = v.Max(x => x.y);
                Vector3 Avg(IEnumerable<Vector3> pts) { Vector3 s0 = Vector3.zero; int n = 0; foreach (Vector3 q in pts) { s0 += q; n++; } return n > 0 ? s0 / n : Vector3.zero; }
                pg.magBottom = Avg(v.Where(x => x.y < minY + 0.008f));
                pg.magTop = Avg(v.Where(x => x.y > maxY - 0.008f));
                pg.hasMag = (pg.magTop - pg.magBottom).sqrMagnitude > 1e-4f;
            }
            if (rig != null && CharacterModelFactory.BlendBounds(rig.blendTarget, rig.pullShape, gt, out Bounds slide, out Vector3 delta))
            {
                pg.slideGrab = new Vector3(slide.center.x - 0.004f, slide.max.y + 0.006f, slide.min.z + 0.025f); // 손바닥이 윗면에 닿게 (손가락은 오른쪽 옆면을 감쌈)
                pg.travel = delta.magnitude;
                pg.hasSlide = pg.travel > 0.005f;
            }
            return pg;
        }

        // 진단: 무기의 손잡이·탄창(WeaponModel.magazine) 위치 (총 로컬). invoke L4D.EditorTools.SurvivorAnimationBuilder.GunInfo SMG
        public static string GunInfo(string weapon)
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DbPath);
            WeaponData d = db != null ? db.Weapons.FirstOrDefault(w => w != null && w.name == weapon.Trim()) : null;
            if (d == null || d.modelPrefab == null) return "no weapon";
            var go = (GameObject)Object.Instantiate(d.modelPrefab);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                WeaponModel g = go.GetComponent<WeaponModel>();
                string P(Transform t) => t != null ? go.transform.InverseTransformPoint(t.position).ToString("F3") + $"(local {t.localPosition:F3}, parent {t.parent.name})" : "-";
                string mag = ReloadPropFactory.MagBounds(d, null, out Bounds b) ? $"center={b.center:F3} size={b.size:F3}" : "-";
                return $"{d.name} gripR={P(g.gripRight)} gripL={P(g.gripLeft)} muzzle={P(g.muzzle)} mag={mag} spacing={MagSpacing(d):F3}";
            }
            finally { Object.DestroyImmediate(go); }
        }

        public static string Build(bool resetArms)
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DbPath);
            if (db == null) return "no database";
            if (!ConfigureImport(out string importInfo)) return importInfo;
            SurvivorAnimSet set = BuildSet(out string setInfo);
            string candidates = BuildCandidates(db, set); // 기본 세트(db.survivorAnims)도 여기서 정한다
            EditorUtility.SetDirty(db);
            string arms = BuildArms(db, resetArms);
            string dive = AssignActionClips(db);
            AssetDatabase.SaveAssets();
            return $"{importInfo} | {setInfo} | {candidates} | {arms} | {dive}";
        }

        // ---------------- 1) 임포트 ----------------

        static bool ConfigureImport(out string info)
        {
            var mi = AssetImporter.GetAtPath(SourceFbx) as ModelImporter;
            if (mi == null)
            {
                info = "애니메이션 원본이 없습니다: " + SourceFbx;
                Debug.LogError("[L4D] " + info);
                return false;
            }
            if (mi.userData != ImportMark || mi.animationType != ModelImporterAnimationType.Human)
            {
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.bakeAxisConversion = true;
                mi.importAnimation = true;
                mi.importBlendShapes = false;
                mi.materialImportMode = ModelImporterMaterialImportMode.None;
                mi.SaveAndReimport();
                mi = (ModelImporter)AssetImporter.GetAtPath(SourceFbx);
                var clips = new List<ModelImporterClipAnimation>();
                foreach (ModelImporterClipAnimation c in mi.defaultClipAnimations)
                {
                    string take = TakeName(c.takeName);
                    if (System.Array.IndexOf(Takes, take) < 0) continue;
                    c.name = take;
                    c.loopTime = take.EndsWith("_Loop");
                    c.lockRootRotation = c.lockRootHeightY = c.lockRootPositionXZ = true;
                    c.keepOriginalOrientation = c.keepOriginalPositionY = c.keepOriginalPositionXZ = true;
                    clips.Add(c);
                }
                mi.clipAnimations = clips.ToArray();
                mi.userData = ImportMark;
                mi.SaveAndReimport();
            }
            Avatar avatar = AssetDatabase.LoadAllAssetsAtPath(SourceFbx).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isHuman || !avatar.isValid)
            {
                info = "휴머노이드 아바타가 만들어지지 않았습니다 (본 매핑 확인)";
                Debug.LogError("[L4D] " + info);
                return false;
            }
            info = $"import ok ({SourceClips().Count} clips)";
            return true;
        }

        static string TakeName(string take) => take.Contains("|") ? take.Substring(take.LastIndexOf('|') + 1) : take;

        static Dictionary<string, AnimationClip> SourceClips() =>
            AssetDatabase.LoadAllAssetsAtPath(SourceFbx).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());

        // ---------------- 2) 이동 클립 측정 ----------------

        static SurvivorAnimSet BuildSet(out string info)
        {
            var set = AssetDatabase.LoadAssetAtPath<SurvivorAnimSet>(SetPath);
            if (set == null)
            {
                L4DBuildUtil.EnsureFolder(System.IO.Path.GetDirectoryName(SetPath).Replace('\\', '/'));
                set = ScriptableObject.CreateInstance<SurvivorAnimSet>();
                AssetDatabase.CreateAsset(set, SetPath);
            }
            Dictionary<string, AnimationClip> clips = SourceClips();
            AnimationClip C(string n) => clips.TryGetValue(n, out AnimationClip c) ? c : null;
            using (var s = new Sampler(AssetDatabase.LoadAssetAtPath<GameObject>(SourceFbx)))
            {
                set.referenceLegLength = s.LegLength();
                set.idle = s.Measure(C("Idle_Loop"), false);
                set.walk = s.Measure(C("Walk_Loop"), true);
                set.jog = s.Measure(C("Jog_Fwd_Loop"), true);
                set.sprint = s.Measure(C("Sprint_Loop"), true);
                set.crouchIdle = s.Measure(C("Crouch_Idle_Loop"), false);
                set.crouchWalk = s.Measure(C("Crouch_Fwd_Loop"), true);
            }
            set.jumpLoop = C("Jump_Loop");
            set.jumpLand = C("Jump_Land");
            set.displayName = "Quaternius UAL";
            set.credit = "Universal Animation Library — Quaternius (CC0)";
            EditorUtility.SetDirty(set);
            info = $"set leg={set.referenceLegLength:F2} walk={set.walk.speed:F2}m/s@{set.walk.phaseOffset:F2} jog={set.jog.speed:F2}@{set.jog.phaseOffset:F2} " +
                   $"sprint={set.sprint.speed:F2}@{set.sprint.phaseOffset:F2} crouch={set.crouchWalk.speed:F2}@{set.crouchWalk.phaseOffset:F2} valid={set.IsValid}";
            return set;
        }

        // 편집 모드에서 휴머노이드 클립을 모델에 적용해 보는 도구 (AnimationClip.SampleAnimation — 편집 모드의 PlayableGraph 평가는 휴머노이드 포즈를 쓰지 않는다)
        sealed partial class Sampler : System.IDisposable
        {
            public readonly GameObject go;
            public readonly Animator anim;
            readonly Transform[] _all;
            readonly Vector3[] _bindPos;
            readonly Quaternion[] _bindRot;

            public Sampler(GameObject prefab)
            {
                go = (GameObject)Object.Instantiate(prefab);
                go.hideFlags = HideFlags.HideAndDontSave;
                go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                anim = go.GetComponent<Animator>();
                anim.enabled = true;
                anim.applyRootMotion = false;
                _all = go.GetComponentsInChildren<Transform>(true);
                _bindPos = _all.Select(t => t.localPosition).ToArray();
                _bindRot = _all.Select(t => t.localRotation).ToArray();
                // 단위 보정: 센티미터 뼈대(모션캡처)나 짧은 다리(치비 마네킹)는 다리 0.85m 기준으로 잰다 (휴머노이드 리타겟도 다리 길이로 맞춘다)
                float leg = RawLegLength();
                unit = leg < 0.5f || leg > 1.5f ? 0.85f / leg : 1f;
            }

            public readonly float unit = 1f;
            // 루트 이동이 있는 클립(모션캡처)을 잴 때: 엉덩이 기준
            public bool bodyRelative;
            public float lastTravelAngle;

            public Transform Bone(HumanBodyBones b) => anim.GetBoneTransform(b);

            public void RestoreBind()
            {
                for (int i = 0; i < _all.Length; i++)
                {
                    _all[i].localPosition = _bindPos[i];
                    _all[i].localRotation = _bindRot[i];
                }
            }

            public void Sample(AnimationClip clip, float time) => clip.SampleAnimation(go, time);

            // 바인드 자세의 몸 방향 (오른쪽 = 왼허벅지→오른허벅지, 위 = 월드 위)
            public Quaternion BodyFrame()
            {
                RestoreBind();
                Vector3 right = Bone(HumanBodyBones.RightUpperLeg).position - Bone(HumanBodyBones.LeftUpperLeg).position;
                right.y = 0f;
                return Quaternion.LookRotation(Vector3.Cross(right.normalized, Vector3.up), Vector3.up);
            }

            public float LegLength() => RawLegLength() * unit;

            float RawLegLength()
            {
                RestoreBind();
                Transform u = Bone(HumanBodyBones.LeftUpperLeg), l = Bone(HumanBodyBones.LeftLowerLeg), f = Bone(HumanBodyBones.LeftFoot);
                return Vector3.Distance(u.position, l.position) + Vector3.Distance(l.position, f.position);
            }

            // 디딘 발이 뒤로 밀리는 속도 (= 미끄러짐 없는 이동 속도) + 왼발이 가장 앞에 오는 위상
            // dirDeg = 클립의 이동 방향 (몸 기준, 0 = 앞, 90 = 오른쪽): 그 방향을 앞으로 돌려 놓고 잰다 (8방향 클립)
            public SurvivorAnimSet.Loco Measure(AnimationClip clip, bool moving, float dirDeg = 0f)
            {
                var l = new SurvivorAnimSet.Loco { clip = clip };
                if (clip == null || !moving) return l;
                int n = Mathf.Max(40, Mathf.CeilToInt(clip.length * 60f));
                var feet = new[] { new Vector3[n + 1], new Vector3[n + 1] };
                Transform lf = Bone(HumanBodyBones.LeftFoot), rf = Bone(HumanBodyBones.RightFoot);
                // 몸 기준 좌표 (마네킹이 -Z 를 보고 있는 팩도 있어 바인드 자세의 허벅지로 앞을 정한다)
                Quaternion inv = Quaternion.Inverse(BodyFrame());
                Transform hips = Bone(HumanBodyBones.Hips), ul = Bone(HumanBodyBones.LeftUpperLeg), ur = Bone(HumanBodyBones.RightUpperLeg);
                for (int i = 0; i <= n; i++)
                {
                    Sample(clip, clip.length * i / n);
                    Vector3 origin = go.transform.position;
                    if (bodyRelative)
                    {
                        // 루트 이동이 있는 클립: 편집 모드 샘플링은 루트 이동을 엉덩이에 그대로 실어 몸이 앞으로 나간다 → 엉덩이(수평)와 그 순간 몸 방향 기준
                        origin = new Vector3(hips.position.x, origin.y, hips.position.z);
                        Vector3 right = ur.position - ul.position;
                        right.y = 0f;
                        inv = Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(right.normalized, Vector3.up), Vector3.up));
                    }
                    Quaternion toDir = Quaternion.Euler(0f, -dirDeg, 0f) * inv;
                    feet[0][i] = toDir * (lf.position - origin) * unit;
                    feet[1][i] = toDir * (rf.position - origin) * unit;
                }
                // 디딘 발 = 두 발 중 낮은 쪽 (달리기는 디딘 발도 뒤꿈치가 들려 높이 기준만으로는 못 잡는다)
                float minY = feet.SelectMany(f => f).Min(p => p.y);
                float dt = clip.length / n;
                var speeds = new List<float>();
                Vector2 push = Vector2.zero;
                for (int side = 0; side < 2; side++)
                {
                    Vector3[] f = feet[side], o = feet[1 - side];
                    for (int i = 0; i < n; i++)
                        if (f[i].y < o[i].y && f[i + 1].y < o[i + 1].y && f[i].y < minY + 0.12f)
                        {
                            speeds.Add((f[i].z - f[i + 1].z) / dt);
                            push += new Vector2(f[i].x - f[i + 1].x, f[i].z - f[i + 1].z);
                        }
                }
                // 디딘 발이 밀리는 방향 (0 = 몸 정면(dirDeg 방향)으로 이동, 옆걸음/몸을 튼 채 걷는 클립은 크다) — 클립 고르기·방향 확인용
                lastTravelAngle = push.sqrMagnitude > 1e-8f ? Mathf.Atan2(push.x, push.y) * Mathf.Rad2Deg : 0f;
                speeds.Sort();
                // 70 백분위: 착지/도약 순간의 느린 프레임을 빼고 발이 땅을 미는 구간의 속도
                l.speed = speeds.Count > 0 ? speeds[Mathf.Min(speeds.Count - 1, (int)(speeds.Count * 0.7f))] : 0f;
                int best = 0;
                for (int i = 1; i < n; i++)
                    if (feet[0][i].z > feet[0][best].z) best = i;
                l.phaseOffset = best / (float)n;
                l.cycles = CountCycles(feet[0], n);
                RestoreBind();
                return l;
            }

            // 클립 안의 걸음 주기 수 = 왼발 앞뒤 움직임의 기본 주파수 (루프 클립 한 바퀴를 DFT, 1~4 중 가장 센 성분).
            // 극대 세기는 30fps 키 사이 평평한 구간이나 골반 회전 때문에 한 주기에 두 번 잡히기도 했다
            static int CountCycles(Vector3[] foot, int n)
            {
                float mean = 0f;
                for (int i = 0; i < n; i++) mean += foot[i].z;
                mean /= n;
                int best = 1;
                float bestMag = -1f;
                for (int k = 1; k <= 4; k++)
                {
                    float re = 0f, im = 0f;
                    for (int i = 0; i < n; i++)
                    {
                        float a = 2f * Mathf.PI * k * i / n;
                        re += (foot[i].z - mean) * Mathf.Cos(a);
                        im += (foot[i].z - mean) * Mathf.Sin(a);
                    }
                    float mag = re * re + im * im;
                    if (mag > bestMag) { bestMag = mag; best = k; }
                }
                return best;
            }

            public void Dispose() => Object.DestroyImmediate(go);
        }

        // ---------------- 3) 무기별 팔 클립 ----------------

        // 손가락 굽힘 (휴머노이드 Stretched 머슬: -1 = 쥠, +1 = 폄)
        struct Curl
        {
            public float thumb, index, middle, ring, little, spread;
            public Curl(float thumb, float index, float middle, float ring, float little, float spread = 0f)
            {
                this.thumb = thumb; this.index = index; this.middle = middle; this.ring = ring; this.little = little; this.spread = spread;
            }

            public static Curl Lerp(Curl a, Curl b, float t) => new Curl(
                Mathf.Lerp(a.thumb, b.thumb, t), Mathf.Lerp(a.index, b.index, t), Mathf.Lerp(a.middle, b.middle, t),
                Mathf.Lerp(a.ring, b.ring, t), Mathf.Lerp(a.little, b.little, t), Mathf.Lerp(a.spread, b.spread, t));
        }

        static readonly Curl TriggerHand = new Curl(-0.45f, -0.15f, -0.8f, -0.85f, -0.85f, -0.2f); // 손잡이 감싸고 검지는 방아쇠
        static readonly Curl SupportHand = new Curl(-0.25f, -0.45f, -0.5f, -0.55f, -0.6f, -0.1f); // 총열 덮개 받침
        static readonly Curl PumpHand = new Curl(-0.6f, -0.75f, -0.78f, -0.8f, -0.8f, -0.1f);     // 펌프 감싸 쥠
        static readonly Curl CupHand = new Curl(-0.1f, -0.75f, -0.8f, -0.82f, -0.85f, 0f);         // 권총 쥔 손을 감쌈
        static readonly Curl WrapHand = new Curl(-0.7f, -0.88f, -0.9f, -0.9f, -0.9f, -0.1f);       // 근접무기 자루
        static readonly Curl RelaxedHand = new Curl(-0.1f, -0.25f, -0.32f, -0.38f, -0.42f, 0.1f); // 빈손
        static readonly Curl OpenHand = new Curl(0.1f, 0.05f, 0.0f, -0.05f, -0.1f, 0.3f);
        static readonly Curl HoldMag = new Curl(-0.55f, -0.65f, -0.7f, -0.72f, -0.75f, 0f);       // 탄창/탄 쥠

        enum Kind { Rifle, Shotgun, Pistol, TwoHandMelee, OneHandMelee }

        static Kind KindOf(GameDatabase db, WeaponData d, WeaponModel g)
        {
            if (d.melee) return g.gripLeft != null ? Kind.TwoHandMelee : Kind.OneHandMelee;
            if (d == db.pistol) return Kind.Pistol;
            if (d.shellReload) return Kind.Shotgun;
            return Kind.Rifle;
        }

        // 재장전 키 (왼손). gun = 총 모델 로컬 좌표, 아니면 몸(가슴 위치 + 몸 방향) 좌표
        struct Key
        {
            public float t;
            public bool gun;
            public Vector3 pos, fingers, palm;
            public Curl curl;
            public Key(float t, bool gun, Vector3 pos, Vector3 fingers, Vector3 palm, Curl curl)
            {
                this.t = t; this.gun = gun; this.pos = pos; this.fingers = fingers.normalized; this.palm = palm.normalized; this.curl = curl;
            }
        }

        sealed class Ref : System.IDisposable
        {
            public readonly Sampler s;
            public readonly HumanPoseHandler handler;
            public readonly Transform chest;
            public readonly Transform[] upper = new Transform[2], lower = new Transform[2], hand = new Transform[2];
            public readonly Transform[] middle = new Transform[2], index = new Transform[2], little = new Transform[2];
            public readonly float palmLength;
            public readonly Quaternion chestBindRel;
            public readonly Vector3 shoulderToPivot;

            public Ref(GameObject prefab, Vector3 shoulderToPivot)
            {
                s = new Sampler(prefab);
                this.shoulderToPivot = shoulderToPivot;
                chest = s.Bone(HumanBodyBones.Chest);
                upper[0] = s.Bone(HumanBodyBones.LeftUpperArm); upper[1] = s.Bone(HumanBodyBones.RightUpperArm);
                lower[0] = s.Bone(HumanBodyBones.LeftLowerArm); lower[1] = s.Bone(HumanBodyBones.RightLowerArm);
                hand[0] = s.Bone(HumanBodyBones.LeftHand); hand[1] = s.Bone(HumanBodyBones.RightHand);
                middle[0] = s.Bone(HumanBodyBones.LeftMiddleProximal); middle[1] = s.Bone(HumanBodyBones.RightMiddleProximal);
                index[0] = s.Bone(HumanBodyBones.LeftIndexProximal); index[1] = s.Bone(HumanBodyBones.RightIndexProximal);
                little[0] = s.Bone(HumanBodyBones.LeftLittleProximal); little[1] = s.Bone(HumanBodyBones.RightLittleProximal);
                palmLength = Vector3.Distance(hand[1].position, middle[1].position) * 0.85f;
                chestBindRel = chest.rotation; // 루트가 원점·정면이므로 월드 = 루트 기준
                handler = new HumanPoseHandler(s.anim.avatar, s.go.transform);
            }

            public Quaternion BodyRot => chest.rotation * Quaternion.Inverse(chestBindRel);
            // 총이 매달린 조준 피벗 (SurvivorModel 과 같은 규칙: 오른쪽 어깨 + shoulderToPivot, 정면 조준)
            public Vector3 Pivot => upper[1].position + shoulderToPivot;

            public void PlaceGun(Transform gun, WeaponData d) =>
                gun.SetPositionAndRotation(Pivot + d.holdOffset, d.melee ? WeaponHandler.MeleeIdleRot : Quaternion.identity);

            public Vector3 BodyPoint(Vector3 local) => chest.position + BodyRot * local;
            public Vector3 BodyDir(Vector3 local) => BodyRot * local;

            public void PoseHand(int side, Vector3 grip, Vector3 fingers, Vector3 palm, Vector3 pole)
            {
                Vector3 wrist = HumanoidIK.WristFor(grip, fingers, palm, palmLength);
                HumanoidIK.SolveTwoBone(upper[side], lower[side], hand[side], wrist, pole);
                HumanoidIK.OrientHand(side == 0, hand[side], middle[side], index[side], little[side], fingers, palm);
            }

            public Vector3 Pole(int side) => side == 1
                ? upper[1].position + Vector3.down * 0.6f + Vector3.right * 0.45f + Vector3.back * 0.1f
                : upper[0].position + Vector3.down * 0.6f + Vector3.left * 0.35f + Vector3.back * 0.05f;

            public HandSample Measure(int side, Transform gun, float gunWeight)
            {
                Vector3 f = HumanoidIK.FingerDir(hand[side], middle[side]);
                Vector3 n = HumanoidIK.PalmNormal(side == 0, hand[side], middle[side], index[side], little[side]);
                Vector3 pc = HumanoidIK.PalmCenter(hand[side], f, n, palmLength);
                Vector3 elbow = lower[side].position;
                Quaternion inv = Quaternion.Inverse(BodyRot);
                return new HandSample
                {
                    gunPos = gun.InverseTransformPoint(pc),
                    gunFingers = gun.InverseTransformDirection(f),
                    gunPalm = gun.InverseTransformDirection(n),
                    gunElbow = gun.InverseTransformPoint(elbow),
                    bodyPos = inv * (pc - chest.position),
                    bodyFingers = inv * f,
                    bodyPalm = inv * n,
                    bodyElbow = inv * (elbow - chest.position),
                    gunWeight = gunWeight,
                };
            }

            public void Dispose()
            {
                handler.Dispose();
                s.Dispose();
            }
        }

        static string BuildArms(GameDatabase db, bool reset)
        {
            var refPrefab = AssetDatabase.LoadAssetAtPath<GameObject>(ReferenceModel);
            if (refPrefab == null) return "arms: no reference model (Build Character Models)";
            L4DBuildUtil.EnsureFolder(ArmsDir);
            Vector3 stp = GunAlignment.Pivot;
            if (db.survivor != null && db.survivor.GetComponent<SurvivorModel>() != null) stp = db.survivor.GetComponent<SurvivorModel>().shoulderToPivot;
            var sb = new StringBuilder("arms:");
            using (var r = new Ref(refPrefab, stp))
            {
                foreach (WeaponData d in db.Weapons)
                {
                    if (d == null || d.modelPrefab == null) continue;
                    var gunGo = (GameObject)Object.Instantiate(d.modelPrefab);
                    gunGo.hideFlags = HideFlags.HideAndDontSave;
                    WeaponModel g = gunGo.GetComponent<WeaponModel>();
                    if (g == null || g.gripRight == null)
                    {
                        Object.DestroyImmediate(gunGo);
                        continue;
                    }
                    Kind kind = KindOf(db, d, g);
                    string holdPath = $"{ArmsDir}/Arms_{d.name}_Hold.anim";
                    string reloadPath = $"{ArmsDir}/Arms_{d.name}_Reload.anim";
                    bool hasReload = !d.melee;
                    // 장전 손잡이 부품이 있는 소총(GSR)·SMG(TKB-19) = 손잡이 당김 / 슬라이드 블렌드 셰이프가 있는 권총(GRAVE) = 슬라이드 당김
                    GunReloadRig rig = kind == Kind.Rifle || kind == Kind.Pistol ? gunGo.GetComponent<GunReloadRig>() : null;
                    if (rig != null && kind == Kind.Rifle && (rig.GrabPoint == null || rig.slides == null || rig.slides.Length == 0 || rig.slides[0] == null)) rig = null;
                    if (rig != null && kind == Kind.Pistol && (rig.blendTarget == null || rig.pullShape < 0)) rig = null;
                    PistolGeo pg = kind == Kind.Pistol ? MeasurePistol(g, rig) : null;
                    // 위에 얹는 탄창(TKB-19) + 손잡이 부품 = 탄창을 들어 올려 던지는 재장전
                    Bounds topBox = default;
                    bool topMag = kind == Kind.Rifle && rig != null && ReloadPropFactory.MagWell(d, out topBox, out _) && IsTopMag(g, topBox);
                    List<Key> keys = hasReload ? (kind == Kind.Rifle && rig != null ? (topMag ? TopMagReloadKeys(g, rig, topBox) : RifleSpeedReloadKeys(g, rig)) : ReloadKeys(kind, g, pg)) : null;
                    bool genReload = hasReload && (reset || d.name == _regenReload || AssetDatabase.LoadAssetAtPath<AnimationClip>(reloadPath) == null);
                    if (genReload && rig != null && kind == Kind.Rifle)
                    {
                        float old = d.reloadTime;
                        d.reloadTime = topMag ? TopMagReloadTime : RifleReloadTime;
                        // 전술 재장전 길이(reloadTime × timeScale)는 그대로 둔다
                        if (d.arms != null && d.arms.tactical != null && old > 0f) d.arms.tactical.timeScale *= old / d.reloadTime;
                    }
                    float reloadLength = d.shellReload ? d.shellReloadTime : d.reloadTime;
                    if (reset || d.name == _regenHold || AssetDatabase.LoadAssetAtPath<AnimationClip>(holdPath) == null) GenerateHold(r, d, g, kind, holdPath);
                    if (genReload) GenerateReload(r, d, g, kind, keys, reloadLength, reloadPath);

                    // 굽기: 클립(손으로 고쳤을 수 있음)을 기준 모델에 적용해 손 자세를 측정
                    WeaponArmPose arms = d.arms ?? new WeaponArmPose();
                    // 손잡이 당김 시점: 클립을 새로 만들었거나 비어 있을 때만 (인스펙터에서 맞춘 값 유지)
                    if (rig == null) arms.charge = new Vector4(-1f, 0f, 0f, 0f);
                    else if (genReload || !arms.HasCharge) arms.charge = kind == Kind.Pistol ? PistolSlideTiming : topMag ? TopMagChargeTiming : ChargeTiming;
                    arms.hold = AssetDatabase.LoadAssetAtPath<AnimationClip>(holdPath);
                    arms.reload = hasReload ? AssetDatabase.LoadAssetAtPath<AnimationClip>(reloadPath) : null;
                    float holdLeftGun = kind == Kind.OneHandMelee ? 0f : 1f;
                    arms.holdSample = Bake(r, arms.hold, 0f, gunGo.transform, d, holdLeftGun);
                    if (arms.reload != null)
                    {
                        arms.reloadSamples = new ArmSample[ReloadSamples];
                        for (int i = 0; i < ReloadSamples; i++)
                        {
                            float u = i / (float)(ReloadSamples - 1);
                            arms.reloadSamples[i] = Bake(r, arms.reload, u * arms.reload.length, gunGo.transform, d, KeyGunWeight(keys, u));
                        }
                    }
                    else arms.reloadSamples = new ArmSample[0];
                    arms.baked = arms.hold != null;
                    d.arms = arms;
                    string tacInfo = BuildTactical(r, d, g, kind, rig, pg, gunGo.transform, reset);
                    EditorUtility.SetDirty(d);
                    sb.Append($" {d.name}({kind}{(arms.reload != null ? "+reload" : "")}{tacInfo})");
                    Object.DestroyImmediate(gunGo);
                }
            }
            return sb.ToString();
        }

        // 전술 재장전 (탄 보존 벨트): 탄창 무기만. 클립이 없거나 reset/RegenerateTactical 이면 코드 규칙으로 만들고, 손 자세를 굽고,
        // 시점(끼움·숨김·손잡이·시간 배율)과 소품은 클립을 새로 만들었거나 비어 있을 때만 (인스펙터·편집기에서 고친 값 유지)
        static string BuildTactical(Ref r, WeaponData d, WeaponModel g, Kind kind, GunReloadRig rig, PistolGeo pg, Transform gun, bool reset)
        {
            WeaponArmPose arms = d.arms;
            if (arms.tactical == null) arms.tactical = new ReloadVariant();
            if (d.melee || d.shellReload || kind == Kind.Shotgun || arms.reload == null)
            {
                arms.tactical = new ReloadVariant();
                return "";
            }
            string path = $"{ArmsDir}/Arms_{d.name}_ReloadTac.anim";
            bool well = ReloadPropFactory.MagWell(d, out Bounds magBox, out Quaternion magRot);
            TacPlan plan = TacticalKeys(kind, g, rig, MagSpacing(d), well ? magBox : (Bounds?)null, magRot, pg);
            bool fresh = arms.tactical.clip == null;
            bool gen = reset || _regenTac == "all" || _regenTac == d.name || AssetDatabase.LoadAssetAtPath<AnimationClip>(path) == null;
            if (gen || fresh) arms.tactical.timeScale = plan.timeScale;
            if (gen) GenerateReload(r, d, g, kind, plan.keys, d.reloadTime * arms.tactical.timeScale, path);
            arms.tactical.clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            if (arms.tactical.clip == null) return " tac=fail";
            if (gen || fresh)
            {
                arms.tactical.insert = plan.insert;
                arms.tactical.hideMagazine = new Vector2(plan.grab, plan.insert);
                arms.tactical.charge = rig != null ? plan.charge : new Vector4(-1f, 0f, 0f, 0f);
            }
            var samples = new ArmSample[ReloadSamples];
            for (int i = 0; i < ReloadSamples; i++)
            {
                float u = i / (float)(ReloadSamples - 1);
                samples[i] = Bake(r, arms.tactical.clip, u * arms.tactical.clip.length, gun, d, KeyGunWeight(plan.keys, u));
            }
            arms.tactical.samples = samples;
            bool props = ReloadPropFactory.TacticalProps(d, gen || fresh, plan.draw, plan.grab, plan.insert, plan.stow, plan.spacing);
            return $"+tac{(gen ? "(new)" : "")}{(props ? "+props" : "")}";
        }

        // 두 탄창을 나란히 쥘 때 간격 (총 좌우 방향, m) = 탄창 두께 + 틈. 장전 소품 프리팹(총 탄창을 구운 것은 총 축 그대로)의 좁은 쪽 폭
        static float MagSpacing(WeaponData d)
        {
            GameObject prefab = d.arms != null && d.arms.reloadProps != null && d.arms.reloadProps.Length > 0 ? d.arms.reloadProps[0].prefab : null;
            float thick = 0.026f;
            if (prefab != null)
            {
                var inst = (GameObject)Object.Instantiate(prefab);
                inst.hideFlags = HideFlags.HideAndDontSave;
                inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Bounds b = default;
                bool any = false;
                foreach (Renderer rd in inst.GetComponentsInChildren<Renderer>())
                {
                    Bounds rb = rd is SkinnedMeshRenderer sm && sm.sharedMesh != null ? sm.sharedMesh.bounds
                              : rd.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null ? TransformBounds(rd.transform, mf.sharedMesh.bounds) : rd.bounds;
                    if (!any) { b = rb; any = true; }
                    else b.Encapsulate(rb);
                }
                Object.DestroyImmediate(inst);
                if (any) thick = Mathf.Min(b.size.x, b.size.z);
            }
            return Mathf.Clamp(thick + 0.012f, 0.03f, 0.055f);
        }

        static Bounds TransformBounds(Transform t, Bounds local)
        {
            var b = new Bounds(t.TransformPoint(local.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
            {
                var corner = new Vector3((i & 1) == 0 ? -1f : 1f, (i & 2) == 0 ? -1f : 1f, (i & 4) == 0 ? -1f : 1f);
                b.Encapsulate(t.TransformPoint(local.center + Vector3.Scale(local.extents, corner)));
            }
            return b;
        }

        static ArmSample Bake(Ref r, AnimationClip clip, float time, Transform gun, WeaponData d, float leftGun)
        {
            if (clip == null) return default;
            r.s.Sample(clip, time);
            r.PlaceGun(gun, d);
            var a = new ArmSample { left = r.Measure(0, gun, leftGun), right = r.Measure(1, gun, 1f) };
            r.s.RestoreBind();
            return a;
        }

        // 평소 자세: 오른손 = 손잡이(근접은 자루), 왼손 = 총열 덮개/펌프/권총 감싸기/자루 (한 손 근접무기는 가슴 앞)
        static void HoldHand(Ref r, Transform gun, WeaponModel g, Kind kind, int side, out Vector3 grip, out Vector3 fingers, out Vector3 palm, out Curl curl)
        {
            bool melee = kind == Kind.TwoHandMelee || kind == Kind.OneHandMelee;
            if (side == 1)
            {
                grip = g.gripRight.position;
                if (melee)
                {
                    fingers = (-gun.up * 0.85f - gun.right * 0.3f).normalized;
                    palm = -gun.right;
                    curl = WrapHand;
                }
                else
                {
                    fingers = (gun.forward * 0.45f - gun.up * 0.9f).normalized;
                    palm = -gun.right;
                    curl = TriggerHand;
                }
                return;
            }
            if (kind == Kind.OneHandMelee || g.gripLeft == null)
            {
                grip = r.upper[0].position + Vector3.forward * 0.3f + Vector3.down * 0.3f + Vector3.right * 0.12f;
                fingers = Vector3.forward;
                palm = Vector3.right;
                curl = RelaxedHand;
                return;
            }
            grip = g.gripLeft.position;
            if (melee)
            {
                fingers = (-gun.up * 0.85f + gun.right * 0.3f).normalized;
                palm = gun.right;
                curl = WrapHand;
            }
            else if (kind == Kind.Pistol)
            {
                fingers = (gun.forward * 0.3f + gun.right * 0.75f - gun.up * 0.4f).normalized;
                palm = (gun.up * 0.4f + gun.right * 0.6f).normalized;
                curl = CupHand;
            }
            else
            {
                fingers = (gun.forward * 0.5f + gun.right * 0.8f).normalized;
                palm = gun.up;
                curl = kind == Kind.Shotgun ? PumpHand : SupportHand;
            }
        }

        static void GenerateHold(Ref r, WeaponData d, WeaponModel g, Kind kind, string path)
        {
            r.s.RestoreBind();
            r.PlaceGun(g.transform, d);
            var curls = new Curl[2];
            for (int side = 1; side >= 0; side--)
            {
                HoldHand(r, g.transform, g, kind, side, out Vector3 grip, out Vector3 f, out Vector3 n, out curls[side]);
                r.PoseHand(side, grip, f, n, r.Pole(side));
            }
            HumanPose pose = Capture(r, curls[0], curls[1]);
            WriteClip(path, new List<(float, HumanPose)> { (0f, pose), (1f, pose) }, true);
            r.s.RestoreBind();
        }

        // 재장전 키 (왼손). 오른손은 내내 손잡이
        // 권총 슬라이드 당김 시점 (GunReloadRig, 재장전 진행도): x = 잡음, y = 당기기 시작(= 잡음), z = 다 당김·놓음(장전 끝 소리), w = 다 돌아감
        static readonly Vector4 PistolSlideTiming = new Vector4(0.79f, 0.79f, 0.87f, 0.92f);
        static readonly Vector4 PistolSlideTimingTac = new Vector4(0.84f, 0.84f, 0.91f, 0.95f);

        // 권총 슬라이드 키: 위·뒤에서 손을 펴고 다가가 → 슬라이드 뒤쪽 윗면을 덮어 잡고(c.x) → 슬라이드가 실제로 움직이는 거리만큼 뒤로(c.x→c.z, GunReloadRig 와 같은 곡선) → 놓고 뒤·위로 빠짐
        static void SlideKeys(List<Key> k, PistolGeo pg, Vector3 gR, Vector4 c, float approach)
        {
            Vector3 fwd = Vector3.forward, right = Vector3.right, up = Vector3.up;
            Vector3 slide = pg != null && pg.hasSlide ? pg.slideGrab : new Vector3(-0.01f, gR.y + 0.085f, gR.z - 0.03f);
            Vector3 pull = new Vector3(0f, 0f, -(pg != null && pg.hasSlide ? pg.travel : 0.06f));
            Vector3 sF = right + fwd * 0.2f, sN = -up;
            k.Add(new Key(approach, true, slide + new Vector3(0f, 0.04f, -0.02f), sF, sN, OpenHand)); // 위·뒤에서 다가감
            k.Add(new Key(c.x, true, slide, sF, sN, HoldMag));                                         // 덮어 잡음
            k.Add(new Key(c.z, true, slide + pull, sF, sN, HoldMag));                                  // 슬라이드와 같이 뒤로
            k.Add(new Key(c.z + 0.03f, true, slide + pull + new Vector3(0f, 0.05f, -0.04f), sF, sN, OpenHand)); // 놓음 (슬라이드가 튀어 돌아감)
        }

        // 권총 탄창 축: 아래쪽(빼는 쪽) 방향과 손바닥 가운데 자리 (탄창 밑면 1.2cm 아래)
        static void PistolMag(PistolGeo pg, Vector3 gR, out Vector3 down, out Vector3 mag)
        {
            down = pg != null && pg.hasMag ? (pg.magBottom - pg.magTop).normalized : Vector3.down;
            mag = pg != null && pg.hasMag ? pg.magBottom + down * 0.012f : gR + new Vector3(-0.01f, -0.09f, -0.01f);
        }

        static List<Key> ReloadKeys(Kind kind, WeaponModel g, PistolGeo pg = null)
        {
            Vector3 gR = g.gripRight.localPosition;
            Vector3 gL = g.gripLeft != null ? g.gripLeft.localPosition : gR + new Vector3(0f, 0f, 0.15f);
            Vector3 fwd = Vector3.forward, right = Vector3.right, up = Vector3.up;
            Vector3 holdF = (fwd * 0.5f + right * 0.8f).normalized;
            // 몸 좌표: 왼쪽 허리 앞 탄창 주머니
            Vector3 pouch = new Vector3(-0.17f, -0.44f, 0.1f), pouchUp = new Vector3(-0.15f, -0.34f, 0.16f);
            Vector3 pouchF = new Vector3(0.2f, -1f, 0.3f), pouchN = new Vector3(1f, 0f, 0.1f);
            var k = new List<Key>();
            switch (kind)
            {
                case Kind.Pistol:
                {
                    // 탄창 버림(0.05~, 장전 소품이 오른손에서 떨어뜨림) → 주머니 → 탄창 축을 따라 끼움(60%) → 슬라이드 당김
                    PistolMag(pg, gR, out Vector3 down, out Vector3 mag);
                    Vector3 magLow = mag + down * 0.12f;
                    Vector3 cupF = (fwd * 0.3f + right * 0.75f - up * 0.4f), cupN = (up * 0.4f + right * 0.6f);
                    Vector3 magF = right * 0.3f + fwd, magN = -down;
                    k.Add(new Key(0f, true, gL, cupF, cupN, CupHand));
                    k.Add(new Key(0.1f, true, gL, cupF, cupN, CupHand));
                    k.Add(new Key(0.26f, false, pouch, pouchF, pouchN, OpenHand));
                    k.Add(new Key(0.38f, false, pouchUp, pouchF, pouchN, HoldMag));
                    k.Add(new Key(0.5f, true, magLow, magF, magN, HoldMag));
                    k.Add(new Key(0.6f, true, mag, magF, magN, HoldMag));
                    k.Add(new Key(0.66f, true, mag + down * 0.02f, fwd, magN, OpenHand));
                    SlideKeys(k, pg, gR, PistolSlideTiming, 0.74f);
                    k.Add(new Key(1f, true, gL, cupF, cupN, CupHand));
                    break;
                }
                case Kind.Shotgun:
                {
                    // 한 발 주기: 탄 넣는 구멍 → 주머니 → 구멍 아래 → 밀어 넣음
                    Vector3 port = Vector3.Lerp(gR, gL, 0.4f) + new Vector3(0f, -0.045f, 0f);
                    Vector3 portLow = port + new Vector3(0f, -0.07f, -0.02f);
                    Vector3 portF = fwd * 0.7f + right * 0.6f;
                    k.Add(new Key(0f, true, port, portF, up, HoldMag));
                    k.Add(new Key(0.38f, false, pouch, pouchF, pouchN, OpenHand));
                    k.Add(new Key(0.5f, false, pouchUp, pouchF, pouchN, HoldMag));
                    k.Add(new Key(0.75f, true, portLow, portF, up, HoldMag));
                    k.Add(new Key(0.88f, true, port, portF, up, HoldMag));
                    k.Add(new Key(1f, true, port, portF, up, HoldMag));
                    break;
                }
                default:
                {
                    // 탄창 무기: 총열 덮개 → 탄창 → 빼서 내림 → 주머니 → 새 탄창 → 삽입(60%, 총의 탄창 끼움과 같은 시점) → 툭 → 총열 덮개
                    Vector3 mag = Vector3.Lerp(gR, gL, 0.35f) + new Vector3(-0.015f, -0.06f, 0f), magLow = mag + new Vector3(0f, -0.15f, -0.02f);
                    Vector3 magF = right * 0.85f + fwd * 0.3f;
                    k.Add(new Key(0f, true, gL, holdF, up, SupportHand));
                    k.Add(new Key(0.08f, true, gL, holdF, up, SupportHand));
                    k.Add(new Key(0.2f, true, mag, magF, up, HoldMag));
                    k.Add(new Key(0.3f, true, magLow, magF, up, HoldMag));
                    k.Add(new Key(0.42f, false, pouch, pouchF, pouchN, OpenHand));
                    k.Add(new Key(0.5f, false, pouchUp, pouchF, pouchN, HoldMag));
                    k.Add(new Key(0.58f, true, magLow, magF, up, HoldMag));
                    k.Add(new Key(0.65f, true, mag, magF, up, HoldMag));
                    k.Add(new Key(0.72f, true, mag + new Vector3(0f, 0.015f, 0f), magF, up, OpenHand));
                    k.Add(new Key(0.86f, true, gL, holdF, up, SupportHand));
                    k.Add(new Key(1f, true, gL, holdF, up, SupportHand));
                    break;
                }
            }
            return k;
        }

        // 돌격소총(GunReloadRig) 기본 재장전 = 스피드 리로드 (2026-10-11 사용자 요청 "새 탄창을 꺼내며 기존 탄창을 떨구는 방식"):
        // 왼손이 바로 허리 주머니로 가는 동안 오른손 엄지로 탄창을 놓아 기존 탄창이 떨어지고(장전 소품 0.05~0.08 → 물리), 꺼낸 새 탄창을 끼운 뒤(60%)
        // 왼손으로 총몸 왼쪽의 장전 손잡이를 잡아 꺾고(ChargeTiming.x→y) 뒤로 당겼다가(y→z) 놓는다(z→w). 장전 소품 구간(ReloadPropFactory.RifleSpeedDefaults)과 같은 시점.
        // 예전(2026-10-07)엔 뺀 탄창을 허리 주머니에 넣는 3.0초 동작이었다 — 그 동작은 전술 재장전(탄입대 벨트)이 비슷하게 한다
        const float RifleReloadTime = 2.6f;
        static readonly Vector4 ChargeTiming = new Vector4(0.73f, 0.77f, 0.85f, 0.9f);

        static List<Key> RifleSpeedReloadKeys(WeaponModel g, GunReloadRig rig)
        {
            Transform gt = g.transform;
            Vector3 gR = gt.InverseTransformPoint(g.gripRight.position);
            Vector3 gL = g.gripLeft != null ? gt.InverseTransformPoint(g.gripLeft.position) : gR + new Vector3(0f, 0f, 0.15f);
            Vector3 fwd = Vector3.forward, right = Vector3.right, up = Vector3.up;
            Vector3 holdF = (fwd * 0.5f + right * 0.8f).normalized;
            Vector3 pouch = new Vector3(-0.17f, -0.44f, 0.1f), pouchUp = new Vector3(-0.15f, -0.34f, 0.16f);
            Vector3 pouch2 = pouch + new Vector3(0.07f, 0f, 0.02f), pouch2Up = pouchUp + new Vector3(0.07f, 0f, 0.02f);
            Vector3 pouchF = new Vector3(0.2f, -1f, 0.3f), pouchN = new Vector3(1f, 0f, 0.1f);
            Vector3 mag = Vector3.Lerp(gR, gL, 0.35f) + new Vector3(-0.015f, -0.06f, 0f), magLow = mag + new Vector3(0f, -0.15f, -0.02f);
            Vector3 magF = right * 0.85f + fwd * 0.3f;
            ChargeHand(gt, rig, out Vector3 grip, out Vector3 pull, out Vector3 hF, out Vector3 hN, out Vector3 approach, out Vector3 release);
            Vector4 c = ChargeTiming;
            var k = new List<Key>
            {
                new Key(0f, true, gL, holdF, up, SupportHand),
                new Key(0.03f, true, gL, holdF, up, SupportHand),      // 이때 오른손 엄지가 탄창을 놓는다 (소품 0.05~0.08 → 떨어짐)
                new Key(0.16f, false, pouch2, pouchF, pouchN, OpenHand), // 바로 허리 주머니로
                new Key(0.24f, false, pouch2Up, pouchF, pouchN, HoldMag),// 새 탄창을 꺼냄 (소품 0.22~)
                new Key(0.36f, false, pouchUp + new Vector3(0.06f, 0.12f, 0.08f), pouchF, pouchN, HoldMag), // 들어 올림
                new Key(0.48f, true, magLow, magF, up, HoldMag),       // 탄창 구멍 아래
                new Key(0.60f, true, mag, magF, up, HoldMag),          // 끼움 (60%, 소리)
                new Key(0.65f, true, mag + new Vector3(0f, 0.015f, 0f), magF, up, OpenHand), // 툭
                new Key(c.x - 0.02f, true, grip + approach, hF, hN, OpenHand), // 손잡이로
                new Key(c.x + 0.02f, true, grip, hF, hN, HoldMag),     // 잡고 꺾기
                new Key(c.y, true, grip, hF, hN, HoldMag),
                new Key(c.z, true, grip + pull, hF, hN, HoldMag),      // 뒤로 당김
                new Key(c.z + 0.03f, true, grip + pull + release, hF, hN, OpenHand), // 놓음
                new Key(0.96f, true, gL, holdF, up, SupportHand),
                new Key(1f, true, gL, holdF, up, SupportHand),
            };
            return k;
        }

        // 장전 손잡이를 잡는 왼손 (총 로컬): grip = 손바닥 가운데, pull = 다 당겼을 때 손이 움직이는 거리(= 슬라이드 0번), hF/hN = 손가락/손바닥 방향,
        // approach/release = 잡기 직전·놓은 직후 손이 비켜 있는 자리 (grip 기준)
        //  GSR(꺾이는 손잡이) = 왼쪽으로 꺾여 나온 끝을 위·왼쪽에서 덮어 쥔다 (손가락 = 앞·조금 아래, 손바닥 = 총 쪽 아래)
        //  TKB-19(앞쪽 손잡이, 꺾이지 않음) = 앞 손잡이 바로 위 왼쪽 날개를 옆에서 손가락으로 감아 쥔다 (손바닥 = 총 쪽, 손가락 = 위·앞) — 앞 손잡이 아래에서 올라와 당기고 다시 내려간다
        static void ChargeHand(Transform gt, GunReloadRig rig, out Vector3 grip, out Vector3 pull, out Vector3 hF, out Vector3 hN, out Vector3 approach, out Vector3 release)
        {
            Vector3 fwd = Vector3.forward, right = Vector3.right, up = Vector3.up;
            pull = gt.InverseTransformVector(rig.slides[0].parent.TransformVector(rig.SlidePull(0)));
            if (rig.handle != null)
            {
                grip = gt.InverseTransformPoint(rig.handle.position) + new Vector3(-0.045f, 0.03f, 0f);
                hF = fwd - up * 0.35f;
                hN = right * 0.6f - up * 0.8f;
                approach = new Vector3(-0.04f, 0.04f, 0.02f);
                release = new Vector3(-0.06f, 0.04f, 0f);
                return;
            }
            grip = gt.InverseTransformPoint(rig.GrabPoint.position) + TkbGripOffset;
            hF = fwd * 0.55f + up * 0.8f;
            hN = right - up * 0.15f;
            approach = new Vector3(-0.03f, -0.035f, 0.01f);
            release = new Vector3(-0.04f, -0.03f, -0.01f);
        }

        // TKB-19 손잡이 날개(handle_L 뼈)에서 왼손바닥 가운데까지 (총 로컬)
        static readonly Vector3 TkbGripOffset = new Vector3(-0.045f, -0.005f, -0.005f);

        // 탄창 부품이 손잡이보다 위에 있는 총 (TKB-19)
        static bool IsTopMag(WeaponModel g, Bounds magBox)
        {
            Transform gt = g.transform;
            Vector3 gR = gt.InverseTransformPoint(g.gripRight.position);
            Vector3 gL = g.gripLeft != null ? gt.InverseTransformPoint(g.gripLeft.position) : gR;
            return magBox.center.y > Mathf.Max(gR.y, gL.y) + 0.03f;
        }

        // SMG(TKB-19: 위에 얹는 탄창 + 앞쪽 장전 손잡이) 기본 재장전 (2026-10-12 사용자 요청 "TKB-19 의 charging handle 을 당기는 모션"):
        // 왼손이 총 왼쪽으로 올라가 탄창을 위에서 덮어 잡고(0.12, 소품 시작) → 얼굴을 피해 앞·위로 들어 올려(0.2) 왼쪽으로 던지고(0.26 → 떨어짐) →
        // 허리 주머니(0.36) → 새 탄창(0.44) → 들어 올림(0.52) → 탄창 자리 앞·위(0.56) → 눌러 끼움(0.6, 소리) → 앞 손잡이 위 장전 손잡이 날개를 잡아(c.x)
        // 뒤로 당겼다가(c.y→c.z, GunReloadRig 와 같은 곡선, 장전 끝 소리) 놓고 앞 손잡이로. 장전 소품 구간(ReloadPropFactory.TopMagDefaults)과 같은 시점
        const float TopMagReloadTime = 2.5f;
        static readonly Vector4 TopMagChargeTiming = new Vector4(0.73f, 0.75f, 0.84f, 0.9f);

        static List<Key> TopMagReloadKeys(WeaponModel g, GunReloadRig rig, Bounds magBox)
        {
            Transform gt = g.transform;
            Vector3 gR = gt.InverseTransformPoint(g.gripRight.position);
            Vector3 gL = g.gripLeft != null ? gt.InverseTransformPoint(g.gripLeft.position) : gR + new Vector3(0f, 0f, 0.15f);
            Vector3 fwd = Vector3.forward, right = Vector3.right, up = Vector3.up;
            Vector3 holdF = (fwd * 0.5f + right * 0.8f).normalized;
            Vector3 pouchUp = new Vector3(-0.15f, -0.34f, 0.16f);
            Vector3 pouch2 = new Vector3(-0.1f, -0.44f, 0.12f), pouch2Up = pouchUp + new Vector3(0.07f, 0f, 0.02f);
            Vector3 pouchF = new Vector3(0.2f, -1f, 0.3f), pouchN = new Vector3(1f, 0f, 0.1f);
            // 탄창: 전술 재장전과 같은 손 자리 (윗면 가운데에서 조금 왼쪽, 손바닥이 아래), 빼는 쪽 = 얼굴을 피해 앞·위
            Vector3 outDir = (up + fwd * 0.8f).normalized, back = new Vector3(0f, 0f, -0.02f);
            Vector3 m = magBox.center + new Vector3(-0.02f, magBox.extents.y + 0.015f, 0f);
            Vector3 mF = right * 0.85f + fwd * 0.3f, mN = -up;
            Vector3 lifted = m + outDir * 0.12f + back, toss = m + outDir * 0.16f + new Vector3(-0.14f, 0f, 0f);
            Vector3 mLow = m + outDir * 0.15f + back, mPush = m - outDir * 0.012f;
            Vector3 side = gL + new Vector3(-0.09f, 0.06f, -0.05f); // 앞 손잡이에서 총 왼쪽으로 올라가는 길 (총몸을 뚫지 않게)
            ChargeHand(gt, rig, out Vector3 grip, out Vector3 pull, out Vector3 hF, out Vector3 hN, out Vector3 approach, out Vector3 release);
            Vector4 c = TopMagChargeTiming;
            return new List<Key>
            {
                new Key(0f, true, gL, holdF, up, SupportHand),
                new Key(0.03f, true, gL, holdF, up, SupportHand),
                new Key(0.08f, true, side, mF, mN, OpenHand),          // 총 왼쪽으로 올라감
                new Key(0.12f, true, m, mF, mN, HoldMag),              // 탄창을 위에서 덮어 잡음 (총 탄창 숨김·소품 0.12~)
                new Key(0.2f, true, lifted, mF, mN, HoldMag),          // 앞·위로 들어 올림
                new Key(0.26f, true, toss, mF, mN, OpenHand),          // 왼쪽으로 던짐 (소품 ~0.26 → 떨어짐)
                new Key(0.36f, false, pouch2, pouchF, pouchN, OpenHand), // 허리 주머니
                new Key(0.44f, false, pouch2Up, pouchF, pouchN, HoldMag),// 새 탄창을 꺼냄 (소품 0.42~)
                new Key(0.52f, false, pouchUp + new Vector3(0.06f, 0.16f, 0.1f), pouchF, pouchN, HoldMag), // 들어 올림
                new Key(0.56f, true, mLow, mF, mN, HoldMag),           // 탄창 자리 앞·위
                new Key(0.6f, true, m, mF, mN, HoldMag),               // 끼움 (60%, 소리)
                new Key(0.64f, true, mPush, mF, mN, HoldMag),          // 눌러 넣음
                new Key(0.67f, true, m + up * 0.03f, mF, mN, OpenHand),// 놓음
                new Key(c.x - 0.03f, true, grip + approach, hF, hN, OpenHand), // 장전 손잡이로
                new Key(c.x, true, grip, hF, hN, HoldMag),             // 날개를 잡음
                new Key(c.y, true, grip, hF, hN, HoldMag),
                new Key(c.z, true, grip + pull, hF, hN, HoldMag),      // 뒤로 당김 (장전 끝 소리)
                new Key(c.z + 0.03f, true, grip + pull + release, hF, hN, OpenHand), // 놓음 (손잡이가 튀어 돌아감)
                new Key(0.96f, true, gL, holdF, up, SupportHand),
                new Key(1f, true, gL, holdF, up, SupportHand),
            };
        }

        // 전술 재장전 (Tac) 계획: 왼손 키 + 소품 시점. 기본 재장전의 시작·끝(권총은 슬라이드, 소총 GSR 은 장전 손잡이)은 그대로 두고 가운데만 바꾼다:
        //  1) 허리 옆 주머니에서 새 탄창을 꺼낸다 → 2) 새 탄창을 손바닥에 쥔 채 끼운 탄창을 손가락으로 잡아(두 탄창) 빼낸다 →
        //  3) 손을 옆으로 옮겨 새 탄창을 끼운다 → 4) 뺀 탄창을 허리 주머니에 넣는다.
        //  두 탄창은 총 좌우로 나란히 (새 탄창 = 손바닥 쪽 왼쪽, 뺀 탄창 = 손가락 쪽 오른쪽, 간격 spacing.x) → 끼운 탄창을 잡을 때 손은 끼울 때보다 간격만큼 왼쪽
        class TacPlan
        {
            public List<Key> keys = new List<Key>();
            public float draw, grab, insert, stow; // 새 탄창 손에 듦 / 끼운 탄창 잡음(총 탄창 숨김) / 새 탄창 끼움 / 뺀 탄창 주머니에 넣음
            public float timeScale = 1.25f;        // 기본 재장전 시간 배율
            public Vector3 spacing;                // 뺀 탄창 − 새 탄창 (총 로컬)
            public Vector4 charge = new Vector4(-1f, 0f, 0f, 0f);
        }

        // magBox = 총 탄창 부품의 바운즈 (총 로컬, 없으면 null): 손잡이보다 위에 있으면 위에 얹는 탄창(TKB-19) — 위에서 손바닥을 덮어 잡고 위로 빼고 눌러 끼운다
        // 권총: magBox = 탄창이 든 손잡이(축 = magRot) → 손바닥을 손잡이 밑면에
        static TacPlan TacticalKeys(Kind kind, WeaponModel g, GunReloadRig rig, float spacing, Bounds? magBox, Quaternion magRot, PistolGeo pg = null)
        {
            Transform gt = g.transform;
            Vector3 gR = gt.InverseTransformPoint(g.gripRight.position);
            Vector3 gL = g.gripLeft != null ? gt.InverseTransformPoint(g.gripLeft.position) : gR + new Vector3(0f, 0f, 0.15f);
            Vector3 fwd = Vector3.forward, right = Vector3.right, up = Vector3.up;
            Vector3 holdF = (fwd * 0.5f + right * 0.8f).normalized;
            // 몸 좌표: 왼쪽 허리 앞 주머니 (뺀 탄창을 넣는 곳) + 그 옆 새 탄창 주머니
            Vector3 pouch = new Vector3(-0.17f, -0.44f, 0.1f), pouchUp = new Vector3(-0.15f, -0.34f, 0.16f);
            Vector3 pouch2 = pouch + new Vector3(0.07f, 0f, 0.02f), pouch2Up = pouchUp + new Vector3(0.07f, 0f, 0.02f);
            Vector3 pouchF = new Vector3(0.2f, -1f, 0.3f), pouchN = new Vector3(1f, 0f, 0.1f);
            Vector3 side = new Vector3(-spacing, 0f, 0f);
            var p = new TacPlan { spacing = new Vector3(spacing, 0f, 0f) };
            List<Key> k = p.keys;
            if (kind == Kind.Pistol)
            {
                // 탄창 축: 실제 탄창 부품(손잡이 각도로 기운 축) → 없으면 탄창 자리(손잡이 부품)
                Vector3 wellDown, mag;
                if (pg != null && pg.hasMag) PistolMag(pg, gR, out wellDown, out mag);
                else
                {
                    wellDown = magBox.HasValue ? magRot * Vector3.down : Vector3.down;
                    mag = magBox.HasValue ? magBox.Value.center + wellDown * (magBox.Value.extents.y + 0.012f) : gR + new Vector3(-0.01f, -0.09f, -0.01f);
                }
                Vector3 magLow = mag + wellDown * 0.12f;
                Vector3 cupF = fwd * 0.3f + right * 0.75f - up * 0.4f, cupN = up * 0.4f + right * 0.6f;
                Vector3 magF = right * 0.3f + fwd, magN = -wellDown, grab = mag + side;
                k.Add(new Key(0f, true, gL, cupF, cupN, CupHand));
                k.Add(new Key(0.06f, true, gL, cupF, cupN, CupHand));
                k.Add(new Key(0.16f, false, pouch2, pouchF, pouchN, OpenHand));                     // 1) 새 탄창 주머니
                k.Add(new Key(0.24f, false, pouch2Up, pouchF, pouchN, HoldMag));                    // 꺼냄
                k.Add(new Key(0.33f, true, grab + wellDown * 0.1f, magF, magN, HoldMag));             // 손잡이 밑으로 (새 탄창은 옆에)
                k.Add(new Key(0.39f, true, grab, magF, magN, HoldMag));                               // 2) 끼운 탄창을 손가락으로 (두 탄창)
                k.Add(new Key(0.45f, true, grab + wellDown * 0.12f, magF, magN, HoldMag));            // 빼냄
                k.Add(new Key(0.51f, true, magLow, magF, magN, HoldMag));                             // 새 탄창을 손잡이 밑에
                k.Add(new Key(0.57f, true, mag, magF, magN, HoldMag));                                // 3) 끼움
                k.Add(new Key(0.61f, true, mag - wellDown * 0.01f, magF, magN, HoldMag));             // 밀어 넣음
                k.Add(new Key(0.68f, false, pouchUp, pouchF, pouchN, HoldMag));                     // 4) 뺀 탄창을 주머니로
                k.Add(new Key(0.74f, false, pouch, pouchF, pouchN, OpenHand));                      // 넣고 놓음
                SlideKeys(k, pg, gR, PistolSlideTimingTac, 0.8f);                                  // 슬라이드 당김 (기본과 같은 동작, 시점만 뒤로)
                k.Add(new Key(1f, true, gL, cupF, cupN, CupHand));
                p.draw = 0.21f; p.grab = 0.39f; p.insert = 0.57f; p.stow = 0.74f; p.timeScale = 1.4f;
                if (rig != null) p.charge = PistolSlideTimingTac;
                return p;
            }
            bool top = magBox.HasValue && magBox.Value.center.y > Mathf.Max(gR.y, gL.y) + 0.03f;
            Vector3 outDir = top ? (up + fwd * 0.8f).normalized : -up; // 탄창을 빼는 쪽 (위 탄창은 얼굴을 피해 앞·위로)
            Vector3 m = top ? magBox.Value.center + new Vector3(-0.02f, magBox.Value.extents.y + 0.015f, 0f)
                            : Vector3.Lerp(gR, gL, 0.35f) + new Vector3(-0.015f, -0.06f, 0f); // 아래 탄창 = 기본 재장전과 같은 손 자리
            Vector3 back = new Vector3(0f, 0f, -0.02f);
            Vector3 mLow = m + outDir * 0.15f + back, mPush = m - outDir * 0.012f;
            Vector3 mF = right * 0.85f + fwd * 0.3f, mN = top ? -up : up, g0 = m + side;
            Vector3 grabLow = g0 + outDir * 0.1f + back, pulled = g0 + outDir * 0.15f + back;
            if (rig != null)
            {
                // 돌격소총(GSR)·SMG(TKB-19): 기본 재장전의 탄창 교체 부분을 바꾸고 장전 손잡이 당김은 그대로 (시점만 뒤로)
                ChargeHand(gt, rig, out Vector3 hGrip, out Vector3 pull, out Vector3 hF, out Vector3 hN, out Vector3 approach, out Vector3 release);
                Vector4 c = new Vector4(0.79f, 0.82f, 0.88f, 0.92f);
                k.Add(new Key(0f, true, gL, holdF, up, SupportHand));
                k.Add(new Key(0.05f, true, gL, holdF, up, SupportHand));
                k.Add(new Key(0.13f, false, pouch2, pouchF, pouchN, OpenHand));                 // 1) 새 탄창 주머니
                k.Add(new Key(0.19f, false, pouch2Up, pouchF, pouchN, HoldMag));                // 꺼냄 (소품 0.17~)
                k.Add(new Key(0.27f, true, grabLow, mF, mN, HoldMag));                          // 탄창 옆으로 (새 탄창은 옆에)
                k.Add(new Key(0.33f, true, g0, mF, mN, HoldMag));                               // 2) 끼운 탄창을 손가락으로 (두 탄창, 총 탄창 숨김 0.33~)
                k.Add(new Key(0.40f, true, pulled, mF, mN, HoldMag));                           // 빼냄
                k.Add(new Key(0.46f, true, mLow, mF, mN, HoldMag));                             // 새 탄창을 탄창 구멍 앞에
                k.Add(new Key(0.53f, true, m, mF, mN, HoldMag));                                // 3) 끼움 (소리)
                k.Add(new Key(0.57f, true, mPush, mF, mN, HoldMag));                            // 밀어 넣음
                k.Add(new Key(0.63f, false, pouchUp, pouchF, pouchN, HoldMag));                 // 4) 뺀 탄창을 주머니로
                k.Add(new Key(0.68f, false, pouch, pouchF, pouchN, OpenHand));                  // 넣고 놓음 (소품 ~0.68)
                k.Add(new Key(c.x - 0.02f, true, hGrip + approach, hF, hN, OpenHand));          // 손잡이로
                k.Add(new Key(c.x + 0.02f, true, hGrip, hF, hN, HoldMag));                      // 잡고 꺾기
                k.Add(new Key(c.y, true, hGrip, hF, hN, HoldMag));
                k.Add(new Key(c.z, true, hGrip + pull, hF, hN, HoldMag));                       // 뒤로 당김
                k.Add(new Key(c.z + 0.03f, true, hGrip + pull + release, hF, hN, OpenHand));    // 놓음
                k.Add(new Key(0.96f, true, gL, holdF, up, SupportHand));
                k.Add(new Key(1f, true, gL, holdF, up, SupportHand));
                p.draw = 0.17f; p.grab = 0.33f; p.insert = 0.53f; p.stow = 0.68f; p.charge = c;
                return p;
            }
            // 탄창 무기 (SMG · 헌팅 라이플)
            k.Add(new Key(0f, true, gL, holdF, up, SupportHand));
            k.Add(new Key(0.06f, true, gL, holdF, up, SupportHand));
            k.Add(new Key(0.17f, false, pouch2, pouchF, pouchN, OpenHand));                     // 1) 새 탄창 주머니
            k.Add(new Key(0.24f, false, pouch2Up, pouchF, pouchN, HoldMag));                    // 꺼냄
            k.Add(new Key(0.34f, true, grabLow, mF, mN, HoldMag));                              // 탄창 옆으로 (새 탄창은 옆에)
            k.Add(new Key(0.41f, true, g0, mF, mN, HoldMag));                                   // 2) 끼운 탄창을 손가락으로 (두 탄창)
            k.Add(new Key(0.49f, true, pulled, mF, mN, HoldMag));                               // 빼냄
            k.Add(new Key(0.55f, true, mLow, mF, mN, HoldMag));                                 // 새 탄창을 탄창 구멍 앞에
            k.Add(new Key(0.62f, true, m, mF, mN, HoldMag));                                    // 3) 끼움
            k.Add(new Key(0.66f, true, mPush, mF, mN, HoldMag));                                // 밀어 넣음
            k.Add(new Key(0.73f, false, pouchUp, pouchF, pouchN, HoldMag));                     // 4) 뺀 탄창을 주머니로
            k.Add(new Key(0.79f, false, pouch, pouchF, pouchN, OpenHand));                      // 넣고 놓음
            k.Add(new Key(0.91f, true, gL, holdF, up, SupportHand));
            k.Add(new Key(1f, true, gL, holdF, up, SupportHand));
            p.draw = 0.22f; p.grab = 0.41f; p.insert = 0.62f; p.stow = 0.79f;
            return p;
        }

        static void KeyAt(List<Key> keys, float u, out int i, out float w)
        {
            i = 0;
            while (i < keys.Count - 2 && u > keys[i + 1].t) i++;
            float span = Mathf.Max(1e-4f, keys[i + 1].t - keys[i].t);
            w = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - keys[i].t) / span));
        }

        static float KeyGunWeight(List<Key> keys, float u)
        {
            if (keys == null || keys.Count < 2) return 1f;
            KeyAt(keys, u, out int i, out float w);
            return Mathf.Lerp(keys[i].gun ? 1f : 0f, keys[i + 1].gun ? 1f : 0f, w);
        }

        static void GenerateReload(Ref r, WeaponData d, WeaponModel g, Kind kind, List<Key> keys, float length, string path)
        {
            int frames = Mathf.Max(8, Mathf.CeilToInt(length * ClipFps));
            var poses = new List<(float, HumanPose)>();
            for (int fi = 0; fi <= frames; fi++)
            {
                float u = fi / (float)frames;
                r.s.RestoreBind();
                r.PlaceGun(g.transform, d);
                Transform gun = g.transform;
                // 오른손: 손잡이
                HoldHand(r, gun, g, kind, 1, out Vector3 gripR, out Vector3 fR, out Vector3 nR, out Curl curlR);
                r.PoseHand(1, gripR, fR, nR, r.Pole(1));
                // 왼손: 키 보간 (총 좌표/몸 좌표를 월드로 풀어 섞는다)
                KeyAt(keys, u, out int i, out float w);
                Key a = keys[i], b = keys[i + 1];
                Vector3 P(Key k) => k.gun ? gun.TransformPoint(k.pos) : r.BodyPoint(k.pos);
                Vector3 D(Key k, Vector3 v) => k.gun ? gun.TransformDirection(v) : r.BodyDir(v);
                Vector3 pos = Vector3.Lerp(P(a), P(b), w);
                Vector3 f = Vector3.Slerp(D(a, a.fingers), D(b, b.fingers), w).normalized;
                Vector3 n = Vector3.Slerp(D(a, a.palm), D(b, b.palm), w).normalized;
                r.PoseHand(0, pos, f, n, r.Pole(0));
                poses.Add((u * length, Capture(r, Curl.Lerp(a.curl, b.curl, w), curlR)));
            }
            WriteClip(path, poses, false);
            r.s.RestoreBind();
        }

        // 지금 자세를 머슬로 읽고 손가락 머슬만 덮어쓴다
        static HumanPose Capture(Ref r, Curl left, Curl right)
        {
            var pose = new HumanPose();
            r.handler.GetHumanPose(ref pose);
            string[] names = HumanTrait.MuscleName;
            for (int m = 0; m < names.Length; m++)
            {
                string n = names[m];
                bool isLeft = n.StartsWith("Left "), isRight = n.StartsWith("Right ");
                if (!isLeft && !isRight) continue;
                Curl c = isLeft ? left : right;
                float? v = null;
                if (n.Contains(" Thumb ")) v = n.EndsWith("Spread") ? c.spread * 0.5f : c.thumb;
                else if (n.Contains(" Index ")) v = n.EndsWith("Spread") ? c.spread : c.index;
                else if (n.Contains(" Middle ")) v = n.EndsWith("Spread") ? c.spread * 0.3f : c.middle;
                else if (n.Contains(" Ring ")) v = n.EndsWith("Spread") ? -c.spread * 0.4f : c.ring;
                else if (n.Contains(" Little ")) v = n.EndsWith("Spread") ? -c.spread : c.little;
                if (v.HasValue) pose.muscles[m] = v.Value;
            }
            return pose;
        }

        // 휴머노이드 클립 커브 이름: 손가락은 "LeftHand.Index.1 Stretched" / "LeftHand.Index.Spread", 나머지는 머슬 이름 그대로
        static string Attr(string muscle)
        {
            foreach (string side in new[] { "Left", "Right" })
                foreach (string f in new[] { "Thumb", "Index", "Middle", "Ring", "Little" })
                {
                    string prefix = side + " " + f + " ";
                    if (muscle.StartsWith(prefix)) return side + "Hand." + f + "." + muscle.Substring(prefix.Length);
                }
            return muscle;
        }

        // ---------------- 4) 동작 클립 (뛰어들기·파쿠르·다운 계열) ----------------
        public const string ActionDir = Root + "/Animations/Survivor/Actions";
        const string OldDiveDir = Root + "/Animations/Survivor/Dive";
        // 진행도로 재생하는 클립 (루프 아님)
        static readonly string[] ProgressClips = { "Prone_GetUp", "Parkour_Vault", "Parkour_Mantle" };

        // 플레이 중 DevTools.BakeActionClips 로 기록한 포즈 → .anim (덮어씀) → DB. invoke L4D.EditorTools.SurvivorAnimationBuilder.WriteActionClips
        // only = "이름;이름" 이면 그 클립만 쓴다 (손으로 다듬은 클립을 덮지 않게, 예: Parkour_Vault;Parkour_Mantle)
        public static string WriteActionClips(string only = null)
        {
            var baked = DevTrace.BakedActions;
            if (baked.Count == 0) return "기록된 포즈 없음 (플레이 중 invoke L4D.DevTools.BakeActionClips 먼저)";
            string[] names = string.IsNullOrWhiteSpace(only) ? null : only.Split(';').Select(s => s.Trim()).ToArray();
            MoveOldDiveFolder();
            L4DBuildUtil.EnsureFolder(ActionDir);
            int written = 0;
            foreach (KeyValuePair<string, List<(float t, HumanPose pose)>> kv in baked)
            {
                if (names != null && !names.Contains(kv.Key)) continue;
                written++;
                var keys = new List<(float t, HumanPose pose)>(kv.Value);
                if (keys.Count == 1) keys.Add((1f / ClipFps, keys[0].pose)); // 한 자세 클립도 두 키 (루프)
                WriteClip($"{ActionDir}/{kv.Key}.anim", keys, System.Array.IndexOf(ProgressClips, kv.Key) < 0);
            }
            AssetDatabase.SaveAssets();
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DbPath);
            string info = db != null ? AssignActionClips(db) : "no db";
            AssetDatabase.SaveAssets();
            if (Application.isPlaying) SurvivorAnimSet.SetOverride(null); // 지금 플레이 중인 생존자도 클립 그래프를 다시 만든다
            return $"wrote {written}/{baked.Count} clips | {info}";
        }

        // 처음엔 뛰어들기 클립만 Dive/ 에 있었다 → Actions/ 로 (GUID 유지라 DB 참조는 그대로)
        static void MoveOldDiveFolder()
        {
            if (!AssetDatabase.IsValidFolder(OldDiveDir) || AssetDatabase.IsValidFolder(ActionDir)) return;
            string err = AssetDatabase.MoveAsset(OldDiveDir, ActionDir);
            if (!string.IsNullOrEmpty(err)) Debug.LogWarning("[L4D] 동작 클립 폴더 이동 실패: " + err);
        }

        // Animations/Survivor/Actions/ 의 클립을 DB 에 (묶음이 비면 그 묶음은 절차 자세)
        static string AssignActionClips(GameDatabase db)
        {
            MoveOldDiveFolder();
            AnimationClip L(string n) => AssetDatabase.LoadAssetAtPath<AnimationClip>($"{ActionDir}/{n}.anim");
            var c = db.actionClips ?? new SurvivorActionClips();
            c.air = L("Dive_Air");
            c.airDirs = new AnimationClip[SurvivorAnimSet.Dirs];
            for (int i = 0; i < SurvivorAnimSet.Dirs; i++) c.airDirs[i] = L($"Dive_Air_{i * 360 / SurvivorAnimSet.Dirs:000}");
            c.getUp = L("Prone_GetUp");
            c.prone = new AnimationClip[SurvivorAnimSet.Dirs];
            for (int i = 0; i < SurvivorAnimSet.Dirs; i++) c.prone[i] = L($"Prone_Aim_{i * 360 / SurvivorAnimSet.Dirs:000}");
            c.vault = L("Parkour_Vault");
            c.mantle = L("Parkour_Mantle");
            c.slide = L("Parkour_Slide");
            c.down = L("Down_Idle");
            c.dead = L("Dead");
            c.pinned = L("Pinned_Hunter");
            db.actionClips = c;
            EditorUtility.SetDirty(db);
            return $"action clips dive={c.HasDive}(air8={c.HasAirDirs}) parkour={c.HasParkour} down={c.HasDown}";
        }

        static void WriteClip(string path, List<(float t, HumanPose pose)> keys, bool loop)
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(path);
            bool isNew = clip == null;
            if (isNew) clip = new AnimationClip { frameRate = ClipFps };
            else clip.ClearCurves();
            string[] names = HumanTrait.MuscleName;
            void Curve(string attr, System.Func<HumanPose, float> value)
            {
                var c = new AnimationCurve(keys.Select(k => new Keyframe(k.t, value(k.pose))).ToArray());
                AnimationUtility.SetEditorCurve(clip, EditorCurveBinding.FloatCurve("", typeof(Animator), attr), c);
            }
            for (int m = 0; m < names.Length; m++)
            {
                int mi = m;
                Curve(Attr(names[m]), p => p.muscles[mi]);
            }
            Curve("RootT.x", p => p.bodyPosition.x);
            Curve("RootT.y", p => p.bodyPosition.y);
            Curve("RootT.z", p => p.bodyPosition.z);
            Curve("RootQ.x", p => p.bodyRotation.x);
            Curve("RootQ.y", p => p.bodyRotation.y);
            Curve("RootQ.z", p => p.bodyRotation.z);
            Curve("RootQ.w", p => p.bodyRotation.w);
            AnimationClipSettings settings = AnimationUtility.GetAnimationClipSettings(clip);
            settings.loopTime = loop;
            settings.keepOriginalOrientation = settings.keepOriginalPositionY = settings.keepOriginalPositionXZ = true;
            settings.loopBlendOrientation = settings.loopBlendPositionY = settings.loopBlendPositionXZ = true;
            AnimationUtility.SetAnimationClipSettings(clip, settings);
            if (isNew) AssetDatabase.CreateAsset(clip, path);
            else EditorUtility.SetDirty(clip);
        }
    }
}
