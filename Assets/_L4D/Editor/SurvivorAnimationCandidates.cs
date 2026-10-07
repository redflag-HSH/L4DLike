using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 비교용 이동 클립 세트 후보 (SurvivorAnimationBuilder 가 기본 세트 다음에 만든다 → GameDatabase.survivorAnimCandidates).
    //  팩마다 FBX 를 휴머노이드로 임포트(뼈 이름을 직접 매핑) → 세트 정의대로 클립을 골라 측정 → Generated/Data/AnimSets/<id>.asset
    //  모션캡처(rootMotion)는 걷는 장면 전체가 한 테이크라: 루트 이동/회전은 추출해 버리고(제자리), 자세가 가장 잘 이어지는 구간을 찾아 잘라 루프한다
    //  팩에 없는 동작(앉아 대기·점프)은 기본(Quaternius) 세트의 클립을 쓴다
    public static partial class SurvivorAnimationBuilder
    {
        const string CandidateDir = Root + "/Generated/Data/AnimSets";
        const string PackImportMark = "l4d-pack-v1";
        const string FullSuffix = "__full";

        sealed class Pack
        {
            public string folder, credit;
            public string[] bones;   // "휴머노이드 뼈=원본 뼈" (HumanTrait.BoneName 이름)
            public bool rootMotion;  // 원본에 루트 이동이 있는 모션캡처
            public string tposeTake; // 바인드 자세가 T 자세가 아니면 이 테이크의 첫 프레임을 아바타 기준 자세로 (KayKit)
            public bool keepAvatar;  // 원본 .meta 의 아바타 설정(다른 모델 아바타 복사)을 그대로 쓴다 (Kevin Iglesias)
            public string flipBone;  // -Z 를 보는 리그: 이 뼈(아마추어)를 아바타 기준 자세에서 Y 180도 돌린다 (KayKit — 안 돌리면 다리 앞뒤만 거울처럼 뒤집혀 뒷걸음질)
            public float rotationOffset; // 클립 루트 회전 오프셋 (flipBone 으로 돌린 만큼 되돌려 몸이 +Z 를 보게)
        }

        struct Src
        {
            public string file, take;
            public float from, to;   // 초. to <= 0 = 모션캡처는 자동 루프 구간, 아니면 테이크 전체
            public bool loop;
            public bool Auto => to <= 0f;
        }

        static Src S(string file, string take = null, float from = 0f, float to = 0f, bool loop = true) =>
            new Src { file = file, take = take, from = from, to = to, loop = loop };

        sealed class SetDef
        {
            public string id, display;
            public Pack pack;
            public Src? idle, walk, jog, sprint, crouchIdle, crouchWalk, jump;
            public Src[] walkDirs, jogDirs;          // 8방향 (앞부터 시계 방향 45°씩, [0] = walk/jog)
            public SurvivorAnimSet.Gait gait;        // null = SurvivorModel 컴포넌트 값 (Quaternius 에 맞춘 차분한 걸음)
        }

        // 게임 기본 세트 (2026-10-07 사용자 선택: Kevin Iglesias). 없거나 잘못되면 Quaternius
        const string DefaultCandidate = "Kevin_M";
        static readonly string[] DirNames = { "Forward", "ForwardRight", "Right", "BackwardRight", "Backward", "BackwardLeft", "Left", "ForwardLeft" };

        static readonly Pack KayKit = new Pack
        {
            folder = Root + "/Animations/Survivor/KayKit",
            credit = "KayKit Character Animations 1.1 — Kay Lousberg (CC0)",
            tposeTake = "T-Pose",
            flipBone = "Rig_Medium",
            rotationOffset = 180f,
            bones = new[]
            {
                "Hips=hips", "Spine=spine", "Chest=chest", "Head=head",
                "LeftUpperArm=upperarm.l", "LeftLowerArm=lowerarm.l", "LeftHand=wrist.l",
                "RightUpperArm=upperarm.r", "RightLowerArm=lowerarm.r", "RightHand=wrist.r",
                "LeftUpperLeg=upperleg.l", "LeftLowerLeg=lowerleg.l", "LeftFoot=foot.l", "LeftToes=toes.l",
                "RightUpperLeg=upperleg.r", "RightLowerLeg=lowerleg.r", "RightFoot=foot.r", "RightToes=toes.r",
            },
        };

        static readonly Pack Cmu = new Pack
        {
            folder = Root + "/Animations/Survivor/CMU",
            credit = "CMU Graphics Lab Motion Capture Database (mocap.cs.cmu.edu, NSF EIA-0196217) — cgspeed BVH / RancidMilk FBX 변환",
            rootMotion = true,
            bones = new[]
            {
                "Hips=hip", "Spine=abdomen", "Chest=chest", "Neck=neck", "Head=head",
                "LeftShoulder=lCollar", "LeftUpperArm=lShldr", "LeftLowerArm=lForeArm", "LeftHand=lHand",
                "RightShoulder=rCollar", "RightUpperArm=rShldr", "RightLowerArm=rForeArm", "RightHand=rHand",
                "LeftUpperLeg=lThigh", "LeftLowerLeg=lShin", "LeftFoot=lFoot",
                "RightUpperLeg=rThigh", "RightLowerLeg=rShin", "RightFoot=rFoot",
            },
        };

        static readonly Pack Kevin = new Pack
        {
            folder = Root + "/Animations/Survivor/KevinIglesias",
            credit = "Human Basic Motions FREE 2.4 — Kevin Iglesias (Asset Store 표준 EULA: 상업 사용 가능, 재판매 금지)",
            // 애니메이션 FBX 의 바인드 자세는 T 자세가 아니라 원본처럼 HumanM/F_Model 아바타를 복사한다 (원본 .meta 유지, 뼈 매핑은 참고용)
            keepAvatar = true,
            bones = new[]
            {
                "Hips=B-hips", "Spine=B-spine", "Chest=B-chest", "Neck=B-neck", "Head=B-head",
                "LeftShoulder=B-shoulder.L", "LeftUpperArm=B-upperArm.L", "LeftLowerArm=B-forearm.L", "LeftHand=B-hand.L",
                "RightShoulder=B-shoulder.R", "RightUpperArm=B-upperArm.R", "RightLowerArm=B-forearm.R", "RightHand=B-hand.R",
                "LeftUpperLeg=B-thigh.L", "LeftLowerLeg=B-shin.L", "LeftFoot=B-foot.L", "LeftToes=B-toe.L",
                "RightUpperLeg=B-thigh.R", "RightLowerLeg=B-shin.R", "RightFoot=B-foot.R", "RightToes=B-toe.R",
            },
        };

        // Kevin: 걷기·달리기 8방향 (스프린트는 앞만 — 스프린트 중엔 몸이 이동 방향을 본다). 원본이 이미 체공·출렁임이 작아 차분한 걸음 보정은 가볍게
        static SetDef KevinSet(string g, string display) => new SetDef
        {
            id = "Kevin_" + g, display = display, pack = Kevin,
            idle = S($"Human{g}@Idle01.fbx"), walk = S($"Human{g}@Walk01_Forward.fbx"), jog = S($"Human{g}@Run01_Forward.fbx"),
            sprint = S($"Human{g}@Sprint01_Forward.fbx"), jump = S($"Human{g}@Fall01.fbx"),
            walkDirs = DirNames.Select(d => S($"Human{g}@Walk01_{d}.fbx")).ToArray(),
            jogDirs = DirNames.Select(d => S($"Human{g}@Run01_{d}.fbx")).ToArray(),
            gait = new SurvivorAnimSet.Gait { grounded = 0f, hipBobKeep = 0.5f, hipDipKeep = 0.7f, movingCrouch = 0.03f, footLiftKeep = 1f, upperBodyCalm = 0.6f, gunSteady = 0.7f },
        };

        static readonly SetDef[] Candidates =
        {
            KevinSet("M", "Kevin Iglesias 남성"),
            KevinSet("F", "Kevin Iglesias 여성"),
            // KayKit: Sneaking 은 발끝 걸음, Crouching 은 몸을 숙인 달리기라 (게임의 낮은 앉기 캡슐과 안 맞음) 앉기는 기본 세트
            new SetDef
            {
                id = "KayKit_Basic", display = "KayKit 기본", pack = KayKit,
                idle = S("Rig_Medium_General.fbx", "Idle_A"), walk = S("Rig_Medium_MovementBasic.fbx", "Walking_A"),
                jog = S("Rig_Medium_MovementBasic.fbx", "Running_A"), sprint = S("Rig_Medium_MovementBasic.fbx", "Running_B"),
                jump = S("Rig_Medium_MovementBasic.fbx", "Jump_Idle"),
            },
            new SetDef
            {
                id = "KayKit_Rifle", display = "KayKit 소총", pack = KayKit,
                idle = S("Rig_Medium_General.fbx", "Idle_B"), walk = S("Rig_Medium_MovementBasic.fbx", "Walking_B"),
                jog = S("Rig_Medium_MovementAdvanced.fbx", "Running_HoldingRifle"), sprint = S("Rig_Medium_MovementBasic.fbx", "Running_A"),
                jump = S("Rig_Medium_MovementBasic.fbx", "Jump_Idle"),
            },
            // CMU: AnalyzePack 으로 고른 테이크 (루프 이음새 비용이 낮고 이동 방향이 몸 정면에 가까운 것). 대기는 기본 세트
            // (139번 피험자 클립은 몸이 진행 방향에서 크게 돌아가 있고, 139_02 대기는 다리가 꼬여 뺐다. 136_10 은 거의 서서 걸어 앉아 걷기는 둘 다 136_09)
            new SetDef
            {
                id = "CMU_Walk", display = "모션캡처 · 35번", pack = Cmu,
                walk = S("35_01.fbx"), jog = S("35_18.fbx"), sprint = S("09_07.fbx"), crouchWalk = S("136_09.fbx"),
            },
            new SetDef
            {
                id = "CMU_Action", display = "모션캡처 · 16번", pack = Cmu,
                walk = S("16_15.fbx"), jog = S("16_35.fbx"), sprint = S("16_46.fbx"), crouchWalk = S("136_09.fbx"),
            },
        };

        // ---------------- 후보 세트 ----------------

        static string BuildCandidates(GameDatabase db, SurvivorAnimSet fallback)
        {
            var sets = new List<SurvivorAnimSet> { fallback };
            var log = new StringBuilder();
            // 팩 FBX 별로 필요한 클립을 모아 한 번에 임포트
            var clips = new Dictionary<string, Dictionary<string, AnimationClip>>();
            var loops = new Dictionary<string, (float from, float to, int cycles)>();
            foreach (IGrouping<string, (Pack pack, Src src)> g in Candidates
                         .SelectMany(d => Roles(d).Select(s => (pack: d.pack, src: s)))
                         .GroupBy(x => x.pack.folder + "/" + x.src.file))
            {
                Pack pack = g.First().pack;
                Dictionary<string, AnimationClip> got = ImportPackFile(pack, g.First().src.file, g.Select(x => x.src).ToList(), loops, log);
                if (got != null) clips[g.Key] = got;
            }

            L4DBuildUtil.EnsureFolder(CandidateDir);
            foreach (SetDef d in Candidates)
            {
                string path = $"{CandidateDir}/{d.id}.asset";
                var set = AssetDatabase.LoadAssetAtPath<SurvivorAnimSet>(path);
                if (set == null)
                {
                    set = ScriptableObject.CreateInstance<SurvivorAnimSet>();
                    AssetDatabase.CreateAsset(set, path);
                }
                set.displayName = d.display;
                set.credit = d.pack.credit + "\n앉아 대기·점프 등 빠진 동작은 Quaternius UAL";
                AnimationClip Clip(Src? s)
                {
                    if (s == null) return null;
                    string key = d.pack.folder + "/" + s.Value.file;
                    return clips.TryGetValue(key, out Dictionary<string, AnimationClip> c) && c.TryGetValue(ClipName(s.Value, loops), out AnimationClip a) ? a : null;
                }
                GameObject model = d.walk != null ? AssetDatabase.LoadAssetAtPath<GameObject>(d.pack.folder + "/" + d.walk.Value.file) : null;
                // 다른 모델의 아바타를 복사하는 FBX 는 Animator 가 없다 → 그 모델로 잰다
                if (d.walk != null && AssetImporter.GetAtPath(d.pack.folder + "/" + d.walk.Value.file) is ModelImporter wmi &&
                    wmi.avatarSetup == ModelImporterAvatarSetup.CopyFromOther && wmi.sourceAvatar != null)
                    model = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GetAssetPath(wmi.sourceAvatar));
                if (model == null || model.GetComponent<Animator>() == null || Clip(d.walk) == null)
                {
                    log.Append($" {d.id}: 클립 없음;");
                    continue;
                }
                using (var s = new Sampler(model))
                {
                    s.bodyRelative = d.pack.rootMotion;
                    set.referenceLegLength = s.LegLength();
                    set.idle = Pick(s, Clip(d.idle), false, fallback.idle);
                    set.walk = Pick(s, Clip(d.walk), true, fallback.walk);
                    set.jog = Pick(s, Clip(d.jog), true, fallback.jog);
                    set.sprint = Pick(s, Clip(d.sprint), true, fallback.sprint);
                    set.crouchIdle = Pick(s, Clip(d.crouchIdle), false, fallback.crouchIdle);
                    set.crouchWalk = Pick(s, Clip(d.crouchWalk), true, fallback.crouchWalk);
                    // 8방향: 방향마다 그 방향을 앞으로 놓고 잰다 (속도·왼발 위상·주기). 하나라도 없으면 앞 클립만 쓰는 세트
                    set.walkDirs = Dirs(s, d.walkDirs, Clip);
                    set.jogDirs = Dirs(s, d.jogDirs, Clip);
                    if (set.Directional)
                    {
                        set.walk = set.walkDirs[0];
                        set.jog = set.jogDirs[0];
                        log.Append($" {d.id} 8방향 이동방향 걷기=" + string.Join("/", set.walkDirs.Select((l, i) => TravelOf(s, l.clip, i))) +
                                   " 달리기=" + string.Join("/", set.jogDirs.Select((l, i) => TravelOf(s, l.clip, i))) +
                                   " 위상 걷기=" + string.Join("/", set.walkDirs.Select(l => l.phaseOffset.ToString("F2"))) +
                                   " 달리기=" + string.Join("/", set.jogDirs.Select(l => l.phaseOffset.ToString("F2"))) + ";");
                    }
                }
                set.overrideGait = d.gait != null;
                if (d.gait != null) set.gait = d.gait;
                set.jumpLoop = Clip(d.jump) != null ? Clip(d.jump) : fallback.jumpLoop;
                set.jumpLand = fallback.jumpLand;
                EditorUtility.SetDirty(set);
                sets.Add(set);
                log.Append($" {d.id}: walk={set.walk.speed:F2}x{set.walk.cycles} jog={set.jog.speed:F2}x{set.jog.cycles} sprint={set.sprint.speed:F2}x{set.sprint.cycles} " +
                           $"crouch={set.crouchWalk.speed:F2}x{set.crouchWalk.cycles} valid={set.IsValid};");
            }
            db.survivorAnimCandidates = sets.Where(x => x != null && x.IsValid).Distinct().ToArray();
            SurvivorAnimSet chosen = db.survivorAnimCandidates.FirstOrDefault(x => x.name == DefaultCandidate);
            db.survivorAnims = chosen != null ? chosen : fallback;
            return $"candidates {db.survivorAnimCandidates.Length} default={db.survivorAnims.name}:{log}";
        }

        static SurvivorAnimSet.Loco[] Dirs(Sampler s, Src[] srcs, System.Func<Src?, AnimationClip> clip)
        {
            if (srcs == null || srcs.Length != SurvivorAnimSet.Dirs) return new SurvivorAnimSet.Loco[0];
            var r = new SurvivorAnimSet.Loco[srcs.Length];
            for (int i = 0; i < srcs.Length; i++)
            {
                AnimationClip c = clip(srcs[i]);
                if (c == null) return new SurvivorAnimSet.Loco[0];
                r[i] = s.Measure(c, true, i * 360f / SurvivorAnimSet.Dirs);
            }
            return r;
        }

        // 방향 확인: 그 방향을 앞으로 놓고 잰 이동 방향 (0 에 가까워야 이름과 실제 이동이 맞다)
        static string TravelOf(Sampler s, AnimationClip c, int dir)
        {
            s.Measure(c, true, dir * 360f / SurvivorAnimSet.Dirs);
            return s.lastTravelAngle.ToString("F0");
        }

        // 다른 팩의 클립을 이 팩 마네킹에서 재면 비율이 달라지므로 빠진 동작은 기본 세트 값을 그대로 (런타임은 모델마다 다시 잰다)
        static SurvivorAnimSet.Loco Pick(Sampler s, AnimationClip clip, bool moving, SurvivorAnimSet.Loco fallback) =>
            clip != null ? s.Measure(clip, moving) : new SurvivorAnimSet.Loco { clip = fallback.clip, speed = fallback.speed, phaseOffset = fallback.phaseOffset, cycles = fallback.cycles };

        static IEnumerable<Src> Roles(SetDef d)
        {
            foreach (Src? s in new[] { d.idle, d.walk, d.jog, d.sprint, d.crouchIdle, d.crouchWalk, d.jump })
                if (s != null) yield return s.Value;
            foreach (Src[] arr in new[] { d.walkDirs, d.jogDirs })
                if (arr != null) foreach (Src s in arr) yield return s;
        }

        static string ClipName(Src s, Dictionary<string, (float from, float to, int cycles)> loops)
        {
            string take = s.take ?? System.IO.Path.GetFileNameWithoutExtension(s.file);
            if (s.Auto && loops.TryGetValue(s.file + "|" + take, out var r)) return $"{take}_loop{r.cycles}";
            return s.Auto ? take : $"{take}_{s.from:0.00}-{s.to:0.00}";
        }

        // ---------------- 팩 FBX 임포트 ----------------

        static Dictionary<string, AnimationClip> ImportPackFile(Pack pack, string file, List<Src> srcs,
            Dictionary<string, (float from, float to, int cycles)> loops, StringBuilder log)
        {
            string path = pack.folder + "/" + file;
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi == null)
            {
                log.Append($" 없음 {path};");
                return null;
            }
            // 1) 휴머노이드 아바타: 일반 설정으로 한 번 임포트해 뼈대(바인드 자세)를 읽고, 뼈 이름을 직접 매핑
            string mark = PackImportMark + (pack.tposeTake != null ? "-tpose" : "") + (pack.flipBone != null ? "-flip" : "");
            if (!pack.keepAvatar && (mi.userData != mark || mi.animationType != ModelImporterAnimationType.Human))
            {
                mi.animationType = ModelImporterAnimationType.Generic;
                mi.bakeAxisConversion = true;
                mi.importAnimation = true;
                mi.importBlendShapes = false;
                mi.importCameras = mi.importLights = false;
                mi.materialImportMode = ModelImporterMaterialImportMode.None;
                mi.clipAnimations = new ModelImporterClipAnimation[0];
                mi.SaveAndReimport();
                mi = (ModelImporter)AssetImporter.GetAtPath(path);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                HumanDescription desc = mi.humanDescription;
                var names = new HashSet<string>(go.GetComponentsInChildren<Transform>(true).Select(t => t.name));
                var human = new List<HumanBone>();
                foreach (string pair in pack.bones)
                {
                    string[] kv = pair.Split('=');
                    if (!names.Contains(kv[1])) { log.Append($" {file}: 뼈 없음 {kv[1]};"); continue; }
                    human.Add(new HumanBone { humanName = HumanTrait.BoneName.First(n => n.Replace(" ", "") == kv[0]), boneName = kv[1], limit = new HumanLimit { useDefaultValues = true } });
                }
                desc.human = human.ToArray();
                // 기준 자세: 바인드 자세, 또는 T 자세 테이크의 첫 프레임 (일반 클립이라 편집 모드 샘플링이 그대로 뼈에 쓴다)
                var inst = (GameObject)Object.Instantiate(go);
                inst.hideFlags = HideFlags.HideAndDontSave;
                AnimationClip tpose = pack.tposeTake != null && LoadClips(path).TryGetValue(pack.tposeTake, out AnimationClip tc) ? tc : null;
                if (tpose != null) tpose.SampleAnimation(inst, 0f);
                else if (pack.tposeTake != null) log.Append($" {file}: T 자세 테이크 없음;");
                Quaternion flip = Quaternion.Euler(0f, 180f, 0f);
                desc.skeleton = inst.GetComponentsInChildren<Transform>(true)
                    .Select(t => t.name == pack.flipBone
                        ? new SkeletonBone { name = t.name, position = flip * t.localPosition, rotation = flip * t.localRotation, scale = t.localScale }
                        : new SkeletonBone { name = t == inst.transform ? go.name : t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray();
                Object.DestroyImmediate(inst);
                desc.hasTranslationDoF = false;
                mi.animationType = ModelImporterAnimationType.Human;
                mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                mi.humanDescription = desc;
                mi.userData = mark;
                mi.SaveAndReimport();
                mi = (ModelImporter)AssetImporter.GetAtPath(path);
            }
            Avatar avatar = mi.avatarSetup == ModelImporterAvatarSetup.CopyFromOther ? mi.sourceAvatar : AssetDatabase.LoadAllAssetsAtPath(path).OfType<Avatar>().FirstOrDefault();
            if (avatar == null || !avatar.isHuman || !avatar.isValid)
            {
                log.Append($" {file}: 휴머노이드 실패;");
                return null;
            }

            ModelImporterClipAnimation[] takes = mi.defaultClipAnimations;
            ModelImporterClipAnimation Take(string take) =>
                takes.FirstOrDefault(c => TakeName(c.takeName) == take) ?? (take == null || takes.Length == 1 ? takes.FirstOrDefault() : null);
            float Fps(ModelImporterClipAnimation c)
            {
                TakeInfo info = mi.importedTakeInfos.FirstOrDefault(t => t.name == c.takeName);
                return info.sampleRate > 0f ? info.sampleRate : 30f;
            }

            // 2) 자동 루프 구간: 테이크 전체 클립(__full)을 샘플링 (다음 빌드에서도 다시 찾을 수 있게 전체 클립을 남긴다)
            var wanted = new List<ModelImporterClipAnimation>();
            var autos = srcs.Where(s => s.Auto && pack.rootMotion).ToList();
            foreach (Src s in autos)
            {
                ModelImporterClipAnimation t = Take(s.take);
                if (t == null || wanted.Any(w => w.name == TakeName(t.takeName) + FullSuffix)) continue;
                wanted.Add(MakeClip(pack, t, TakeName(t.takeName) + FullSuffix, t.firstFrame, t.lastFrame, false));
            }
            if (autos.Count > 0)
            {
                ApplyClips(mi, path, wanted);
                mi = (ModelImporter)AssetImporter.GetAtPath(path);
                Dictionary<string, AnimationClip> full = LoadClips(path);
                using (var sampler = new Sampler(AssetDatabase.LoadAssetAtPath<GameObject>(path)))
                    foreach (Src s in autos)
                    {
                        ModelImporterClipAnimation t = Take(s.take);
                        string take = s.take ?? System.IO.Path.GetFileNameWithoutExtension(s.file);
                        if (t == null || !full.TryGetValue(TakeName(t.takeName) + FullSuffix, out AnimationClip fc)) continue;
                        (float from, float to, int cycles, float cost) r = sampler.FindLoop(fc);
                        loops[s.file + "|" + take] = (r.from, r.to, r.cycles);
                        log.Append($" {file}: loop {r.from:F2}-{r.to:F2}s x{r.cycles} cost={r.cost:F3} (len {fc.length:F1});");
                    }
            }

            // 3) 쓸 클립 (이름 = ClipName)
            foreach (Src s in srcs)
            {
                ModelImporterClipAnimation t = Take(s.take);
                if (t == null) { log.Append($" {file}: 테이크 없음 {s.take};"); continue; }
                string name = ClipName(s, loops);
                if (wanted.Any(w => w.name == name)) continue;
                float fps = Fps(t);
                float first = t.firstFrame, last = t.lastFrame;
                string take = s.take ?? System.IO.Path.GetFileNameWithoutExtension(s.file);
                if (s.Auto && loops.TryGetValue(s.file + "|" + take, out var r))
                {
                    first = t.firstFrame + r.from * fps;
                    last = t.firstFrame + r.to * fps;
                }
                else if (!s.Auto)
                {
                    first = t.firstFrame + s.from * fps;
                    last = t.firstFrame + s.to * fps;
                }
                wanted.Add(MakeClip(pack, t, name, first, last, s.loop));
            }
            ApplyClips(mi, path, wanted);
            return LoadClips(path);
        }

        static ModelImporterClipAnimation MakeClip(Pack pack, ModelImporterClipAnimation take, string name, float first, float last, bool loop)
        {
            var c = new ModelImporterClipAnimation
            {
                name = name,
                takeName = take.takeName,
                firstFrame = first,
                lastFrame = last,
                loopTime = loop,
                loopPose = loop && pack.rootMotion, // 잘라낸 구간 끝 자세를 처음에 맞춰 이음새를 없앤다
                wrapMode = loop ? WrapMode.Loop : WrapMode.Default,
                rotationOffset = pack.rotationOffset,
            };
            if (pack.rootMotion)
            {
                // 루트 이동·회전은 추출(재생 시 버림) = 제자리, 몸 중심(무게중심) 기준. 높이는 발 기준으로 자세에 굽는다
                // (원본 높이 그대로면 BVH 의 엉덩이 높이가 모델 비율과 달라 발이 떠 있었다)
                c.lockRootRotation = false;
                c.keepOriginalOrientation = false;
                c.lockRootHeightY = true;
                c.keepOriginalPositionY = false;
                c.heightFromFeet = true;
                c.lockRootPositionXZ = false;
                c.keepOriginalPositionXZ = false;
            }
            else
            {
                c.lockRootRotation = c.lockRootHeightY = c.lockRootPositionXZ = true;
                c.keepOriginalOrientation = c.keepOriginalPositionY = c.keepOriginalPositionXZ = true;
            }
            return c;
        }

        static void ApplyClips(ModelImporter mi, string path, List<ModelImporterClipAnimation> wanted)
        {
            ModelImporterClipAnimation[] cur = mi.clipAnimations;
            bool same = cur.Length == wanted.Count && cur.Zip(wanted, (a, b) =>
                a.name == b.name && a.takeName == b.takeName && Mathf.Abs(a.firstFrame - b.firstFrame) < 0.01f && Mathf.Abs(a.lastFrame - b.lastFrame) < 0.01f &&
                a.loopTime == b.loopTime && a.loopPose == b.loopPose && a.lockRootPositionXZ == b.lockRootPositionXZ && a.keepOriginalPositionXZ == b.keepOriginalPositionXZ &&
                a.keepOriginalPositionY == b.keepOriginalPositionY && a.heightFromFeet == b.heightFromFeet && Mathf.Approximately(a.rotationOffset, b.rotationOffset)).All(x => x);
            if (same) return;
            mi.clipAnimations = wanted.ToArray();
            mi.SaveAndReimport();
        }

        static Dictionary<string, AnimationClip> LoadClips(string path) =>
            AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview__")).GroupBy(c => c.name).ToDictionary(g => g.Key, g => g.First());

        // invoke L4D.EditorTools.SurvivorAnimationBuilder.AnalyzePack cmu|kaykit|kevin [파일 일부] — 팩의 FBX 마다 자동 루프 구간·속도·주기·이동 방향(정면 0도) (클립 고르기용)
        public static string AnalyzePack(string arg)
        {
            string[] p = (arg ?? "").Split(' ');
            Pack pack = p[0] == "kaykit" ? KayKit : p[0] == "kevin" ? Kevin : Cmu;
            var sb = new StringBuilder();
            var loops = new Dictionary<string, (float from, float to, int cycles)>();
            foreach (string full in System.IO.Directory.GetFiles(pack.folder, "*.fbx"))
            {
                string file = System.IO.Path.GetFileName(full);
                if (p.Length > 1 && !file.Contains(p[1])) continue;
                var log = new StringBuilder();
                var src = S(file);
                Dictionary<string, AnimationClip> clips = ImportPackFile(pack, file, new List<Src> { src }, loops, log);
                if (clips == null || !clips.TryGetValue(ClipName(src, loops), out AnimationClip clip)) { sb.Append($"{file}: fail {log}\n"); continue; }
                using (var s = new Sampler(AssetDatabase.LoadAssetAtPath<GameObject>(pack.folder + "/" + file)))
                {
                    s.bodyRelative = pack.rootMotion;
                    SurvivorAnimSet.Loco l = s.Measure(clip, true);
                    sb.Append($"{file}: len={clip.length:F2} speed={l.speed:F2} cycles={l.cycles} travel={s.lastTravelAngle:F0}deg {log.ToString().Trim()}\n");
                }
            }
            return sb.ToString();
        }

        // invoke L4D.EditorTools.SurvivorAnimationBuilder.MeasureOn 클립FBX,클립이름[,모델 프리팹] — 다른 모델(기본 = 하진)에 입혀 잰 속도/위상/주기 (런타임 보정과 비교)
        public static string MeasureOn(string arg)
        {
            string[] p = arg.Split(',');
            if (!LoadClips(p[0]).TryGetValue(p[1], out AnimationClip clip)) return "no clip";
            var model = AssetDatabase.LoadAssetAtPath<GameObject>(p.Length > 2 ? p[2] : ReferenceModel);
            using (var s = new Sampler(model))
            {
                SurvivorAnimSet.Loco l = s.Measure(clip, true);
                return $"speed={l.speed:F2} phase={l.phaseOffset:F2} cycles={l.cycles} travel={s.lastTravelAngle:F0} leg={s.LegLength():F2}";
            }
        }

        // invoke L4D.EditorTools.SurvivorAnimationBuilder.ClipMuscles 클립경로,필터 — 클립 첫 키의 머슬/루트 커브 값
        public static string ClipMuscles(string arg)
        {
            string[] p = arg.Split(',');
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(p[0]);
            if (clip == null) return "no clip";
            var sb = new StringBuilder();
            foreach (EditorCurveBinding b in AnimationUtility.GetCurveBindings(clip))
                if (p.Length < 2 || b.propertyName.Contains(p[1]) || b.propertyName.StartsWith("Root"))
                    sb.Append($"{b.propertyName}={AnimationUtility.GetEditorCurve(clip, b).Evaluate(0f):F3} ");
            return sb.ToString();
        }

        // invoke L4D.EditorTools.SurvivorAnimationBuilder.Hierarchy 경로 — 뼈 이름/계층과 테이크 목록 (매핑 확인용)
        public static string Hierarchy(string path)
        {
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (go == null) return "no asset";
            var sb = new StringBuilder();
            void Walk(Transform t, int depth)
            {
                sb.Append(new string(' ', depth)).Append(t.name);
                if (depth <= 3) sb.Append($" pos={t.localPosition:F3} rot={t.localEulerAngles:F0} scale={t.localScale:F2}");
                sb.Append('\n');
                foreach (Transform c in t) Walk(c, depth + 1);
            }
            Walk(go.transform, 0);
            var mi = AssetImporter.GetAtPath(path) as ModelImporter;
            if (mi != null)
            {
                sb.Append("takes: ").Append(string.Join(", ", mi.importedTakeInfos.Select(t => $"{t.name} {t.stopTime - t.startTime:F2}s@{t.sampleRate}")));
                sb.Append("\nclips: ").Append(string.Join(", ", LoadClips(path).Values.Select(c => $"{c.name} {c.length:F2}s")));
            }
            return sb.ToString();
        }

        // invoke L4D.EditorTools.SurvivorAnimationBuilder.ProbeClip 경로,클립이름[,모델] — 샘플 시각마다 루트/엉덩이/왼발 위치 (측정 디버그)
        public static string ProbeClip(string arg)
        {
            string[] p = arg.Split(',');
            Dictionary<string, AnimationClip> clips = LoadClips(p[0]);
            if (!clips.TryGetValue(p[1], out AnimationClip clip)) return "no clip; " + string.Join(" ", clips.Keys);
            var sb = new StringBuilder($"len={clip.length:F2} human={clip.humanMotion} ");
            using (var s = new Sampler(AssetDatabase.LoadAssetAtPath<GameObject>(p.Length > 2 ? p[2] : p[0])))
            {
                sb.Append($"unit={s.unit:F4} leg={s.LegLength():F2} frame={s.BodyFrame().eulerAngles}\n");
                for (int i = 0; i <= 8; i++)
                {
                    s.Sample(clip, clip.length * i / 8f);
                    sb.Append($"t={clip.length * i / 8f:F2} root={s.go.transform.position:F2} hips={s.Bone(HumanBodyBones.Hips).position:F2} lf={s.Bone(HumanBodyBones.LeftFoot).position:F2} rf={s.Bone(HumanBodyBones.RightFoot).position:F2}\n");
                }
            }
            return sb.ToString();
        }

        sealed partial class Sampler
        {
            static readonly HumanBodyBones[] LoopBones =
            {
                HumanBodyBones.LeftFoot, HumanBodyBones.RightFoot, HumanBodyBones.LeftLowerLeg, HumanBodyBones.RightLowerLeg,
                HumanBodyBones.LeftHand, HumanBodyBones.RightHand, HumanBodyBones.LeftLowerArm, HumanBodyBones.RightLowerArm, HumanBodyBones.Head,
            };

            // 모션캡처 테이크에서 루프 구간 찾기: 몸 기준(엉덩이 원점, 허벅지로 정한 좌우 축) 팔다리 위치 + 속도가 가장 비슷한 두 시점.
            // 시작/정지 동작을 피해 테이크 앞 15%·뒤 10% 는 쓰지 않고(3초 미만 테이크는 3%), 길이 0.55~2.8초. 주기 수 = 그 안에서 왼발이 가장 앞에 오는 횟수
            public (float from, float to, int cycles, float cost) FindLoop(AnimationClip clip)
            {
                const float fps = 60f;
                int n = Mathf.FloorToInt(clip.length * fps);
                if (n < 30) return (0f, clip.length, 1, 0f);
                int dim = LoopBones.Length * 3 + 1;
                var f = new float[n + 1, dim];
                var lz = new float[n + 1];
                Transform hips = Bone(HumanBodyBones.Hips), ul = Bone(HumanBodyBones.LeftUpperLeg), ur = Bone(HumanBodyBones.RightUpperLeg);
                Transform lf = Bone(HumanBodyBones.LeftFoot), rf = Bone(HumanBodyBones.RightFoot);
                for (int i = 0; i <= n; i++)
                {
                    Sample(clip, Mathf.Min(clip.length, i / fps));
                    Vector3 right = ur.position - ul.position;
                    right.y = 0f;
                    Quaternion inv = Quaternion.Inverse(Quaternion.LookRotation(Vector3.Cross(right.normalized, Vector3.up), Vector3.up));
                    for (int b = 0; b < LoopBones.Length; b++)
                    {
                        Vector3 p = inv * (Bone(LoopBones[b]).position - hips.position) * unit;
                        f[i, b * 3] = p.x; f[i, b * 3 + 1] = p.y; f[i, b * 3 + 2] = p.z;
                    }
                    f[i, dim - 1] = (hips.position.y - Mathf.Min(lf.position.y, rf.position.y)) * unit;
                    lz[i] = (inv * (lf.position - hips.position)).z;
                }
                RestoreBind();
                float Dist(int a, int b)
                {
                    float d = 0f;
                    for (int k = 0; k < dim; k++)
                    {
                        float dp = f[a, k] - f[b, k];
                        // 속도 차 (0.1초 동안 움직인 거리로 환산)
                        float va = (f[Mathf.Min(n, a + 1), k] - f[Mathf.Max(0, a - 1), k]) * fps * 0.5f * 0.1f;
                        float vb = (f[Mathf.Min(n, b + 1), k] - f[Mathf.Max(0, b - 1), k]) * fps * 0.5f * 0.1f;
                        d += dp * dp + (va - vb) * (va - vb);
                    }
                    return d;
                }
                // 짧은 테이크(달리기 1~1.5초)는 거의 전부 정속이라 가장자리만 뺀다
                bool shortTake = clip.length < 3f;
                int lo = Mathf.RoundToInt(n * (shortTake ? 0.03f : 0.15f)), hi = Mathf.RoundToInt(n * (shortTake ? 0.97f : 0.9f));
                int minL = Mathf.RoundToInt(0.55f * fps), maxL = Mathf.RoundToInt(2.8f * fps);
                float best = float.MaxValue;
                int bi = lo, bj = Mathf.Min(hi, lo + minL);
                for (int i = lo; i < hi; i++)
                    for (int j = i + minL; j <= Mathf.Min(hi, i + maxL); j++)
                    {
                        // 길수록 조금 유리하게 (한 주기만 반복하면 기계적으로 보인다)
                        float c = Dist(i, j) * (1.15f - 0.15f * (j - i) / (float)maxL);
                        if (c < best) { best = c; bi = i; bj = j; }
                    }
                // 주기 수: 구간 안 왼발 앞 극대 (진폭 70% 이상, 0.25초 이상 떨어짐)
                float mn = float.MaxValue, mx = float.MinValue;
                for (int i = bi; i <= bj; i++) { mn = Mathf.Min(mn, lz[i]); mx = Mathf.Max(mx, lz[i]); }
                int cycles = 0, last = -999;
                for (int i = bi; i < bj; i++)
                {
                    float prev = lz[Mathf.Max(bi, i - 1)], next = lz[i + 1];
                    if (lz[i] >= mn + (mx - mn) * 0.7f && lz[i] >= prev && lz[i] > next && i - last > fps * 0.25f) { cycles++; last = i; }
                }
                return (bi / fps, bj / fps, Mathf.Max(1, cycles), best);
            }
        }
    }
}
