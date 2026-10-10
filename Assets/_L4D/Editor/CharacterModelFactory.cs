using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 외부 아바타/총 에셋 → 게임용 표현 프리팹 (Generated/Prefabs/Characters).
    //  - 생존자 모델: ENO(기본 검정 / ALTGEAR 멀티캠, 씬에 배치된 인스턴스를 복제해 씬의 머티리얼/옷 설정 유지), Rastachka
    //    손에 들 총·권총·슬링, VRChat/FinalIK 스크립트·오디오·카메라·콜라이더·파티클을 떼고 휴머노이드 Animator 만 남긴다 (SurvivorModel 이 머슬로 움직임)
    //  - 총: GSR(ENO 의 소총, 원본 볼트/탄창/장전 손잡이 애니메이션 포함) → 돌격소총, TKB-19(Rastachka 의 총) → SMG, GRAVE 18 REV(Tier6) → 권총 (.Pistol.cs)
    //    무기 규약에 맞춘다: +Z = 총구, 원점 = 개머리 끝(가장 뒤), y = 총열 높이
    // 원본 에셋이 없으면 null → 프리미티브 모델을 그대로 쓴다.
    public static partial class CharacterModelFactory
    {
        const string Dir = PrefabDir + "/Characters";
        const string EnoScene = "Assets/ENO3D/_ENO3D.unity";
        const string EnoAltScene = "Assets/ENO3D/ENO3D_alt_scenes/ALTGEAR/_ENO3D_altgear.unity";
        const string RastachkaPrefab = "Assets/Mono9low/Rastachka/Rastachka.prefab";
        const string TkbPrefab = "Assets/Mono9low/TKB_19/tkb-19gorgonAR.prefab";
        const string GsrAnimDir = "Assets/ENH_DLC/GSRGAC_VerKa/Animations";

        static readonly string[] EnoStrip = { "VFX_RIFLEVerKa_root", "VFX_PISTOLVerKa_root", "DynamicSling_VerKa", "VFX_TRIPODVerKa_root", "GhillieVerKa" };
        static readonly string[] RastachkaStrip = { "tkb-19gorgonAR", "Blaenis_MP45_19", "knifeON/OFF", "jump", "IK_harness", "IKcable (1)", "IKcable (2)" };

        // 원본 에셋에서 모델/총 프리팹을 다시 만들고 무기 데이터·DB·생존자 프리팹을 갱신 (씬 재빌드 불필요: 생존자는 DB 의 프리팹을 런타임에 스폰)
        [MenuItem("L4DLike/Build Character Models", priority = 22)]
        static void MenuBuild()
        {
            Material flash = AssetDatabase.LoadAssetAtPath<Material>($"{MaterialDir}/MuzzleFlash.mat");
            GameObject[] m = BuildSurvivorModels();
            GameObject rifle = BuildGsrRifle(flash), smg = BuildTkbSmg(flash), pistol = BuildGravePistol(flash);
            GameDatabase db = WeaponFactory.BuildAll();
            NetBuildUtil.BuildAll(db); // 생존자 네트워크 프리팹(SurvivorModel 포함) 갱신
            Debug.Log($"[L4D] 생존자 모델 {m.Count(x => x != null)}/4, 돌격소총 {(rifle != null ? "GSR" : "없음")}, SMG {(smg != null ? "TKB-19" : "없음")}, 권총 {(pistol != null ? "GRAVE" : "없음")}");
        }

        // 씬 빌드용: 이미 만든 프리팹이 있으면 그대로 (다시 만들려면 메뉴 Build Character Models)
        public static GameObject[] LoadOrBuildSurvivorModels()
        {
            GameObject Load(string id) => AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/{id}.prefab");
            GameObject b = Load("Survivor_ENO_Black"), m = Load("Survivor_ENO_Multicam"), r = Load("Survivor_Rastachka");
            if (b == null && m == null && r == null) return BuildSurvivorModels();
            return Slots(b, m, r);
        }

        public static GameObject LoadOrBuildRifle(Material flashMat)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/GSR_AssaultRifle.prefab");
            return p != null ? p : BuildGsrRifle(flashMat);
        }

        public static GameObject LoadOrBuildSmg(Material flashMat)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/TKB19_SMG.prefab");
            return p != null ? p : BuildTkbSmg(flashMat);
        }

        // 없는 모델은 다른 모델로 채운다
        static GameObject[] Slots(GameObject enoBlack, GameObject enoAlt, GameObject rastachka)
        {
            GameObject Pick(GameObject a, GameObject b, GameObject c) => a != null ? a : b != null ? b : c;
            return new[] { Pick(enoBlack, enoAlt, rastachka), Pick(rastachka, enoBlack, enoAlt), Pick(enoAlt, enoBlack, rastachka), Pick(rastachka, enoAlt, enoBlack) };
        }

        // 슬롯 0~3: 하진 = ENO 검정, 도윤 = Rastachka, 미아 = ENO 멀티캠, 카터 = Rastachka
        public static GameObject[] BuildSurvivorModels()
        {
            EnsureFolder(Dir);
            GameObject enoBlack = FromScene(EnoScene, "ENOA", "Survivor_ENO_Black", EnoStrip);
            GameObject enoAlt = FromScene(EnoAltScene, "ENOA", "Survivor_ENO_Multicam", EnoStrip);
            GameObject rastachka = FromPrefab(RastachkaPrefab, "Survivor_Rastachka", RastachkaStrip);
            return Slots(enoBlack, enoAlt, rastachka);
        }

        static GameObject FromScene(string scenePath, string rootName, string id, string[] strip)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(scenePath) == null) return null;
            Scene scene = SceneManager.GetSceneByPath(scenePath);
            bool opened = false;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
                opened = true;
            }
            try
            {
                GameObject src = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true))
                    .Select(t => t.gameObject).FirstOrDefault(g => g.name == rootName && g.GetComponent<Animator>() != null);
                if (src == null) return null;
                GameObject copy = Object.Instantiate(src);
                SceneManager.MoveGameObjectToScene(copy, SceneManager.GetActiveScene());
                return SaveModel(copy, id, strip);
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }

        static GameObject FromPrefab(string prefabPath, string id, string[] strip)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(prefabPath);
            if (src == null) return null;
            return SaveModel(Object.Instantiate(src), id, strip);
        }

        static GameObject SaveModel(GameObject go, string id, string[] strip)
        {
            go.name = id;
            go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            foreach (string n in strip)
                foreach (Transform t in go.GetComponentsInChildren<Transform>(true).Where(t => t != null && t != go.transform && t.name == n).ToArray())
                    if (t != null) Object.DestroyImmediate(t.gameObject);
            // 꺼진 옷/장비(VRChat 토글) 는 빼 버린다
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true).ToArray())
                if (r != null && !r.gameObject.activeInHierarchy && r.transform.childCount == 0) Object.DestroyImmediate(r.gameObject);
            StripComponents(go, keepRootAnimator: true);

            var anim = go.GetComponent<Animator>();
            anim.runtimeAnimatorController = null;
            anim.applyRootMotion = false;
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;
            anim.enabled = false; // 자세는 SurvivorModel 이 HumanPoseHandler 로 직접 쓴다
            foreach (SkinnedMeshRenderer smr in go.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                smr.updateWhenOffscreen = false;
                smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            SetLayerRecursive(go, Layers.Survivor);
            string path = $"{Dir}/{id}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, path);
            Object.DestroyImmediate(go);
            return prefab;
        }

        // 표현에 필요 없는 컴포넌트 제거: 남기는 것 = Transform, 렌더러/메시, (선택) 루트 Animator, 원본 안을 가리키는 Unity 컨스트레인트
        static void StripComponents(GameObject root, bool keepRootAnimator, bool keepConstraints = true, bool keepParticles = false)
        {
            for (int pass = 0; pass < 3; pass++)
                foreach (Component c in root.GetComponentsInChildren<Component>(true))
                {
                    if (c == null || c is Transform || c is MeshFilter || c is MeshRenderer || c is SkinnedMeshRenderer) continue;
                    if (c is Animator && c.gameObject == root && keepRootAnimator) continue;
                    if (keepParticles && (c is ParticleSystem || c is ParticleSystemRenderer)) continue;
                    if (c is IConstraint con && keepConstraints && ConstraintInside(con, root.transform)) continue;
                    Object.DestroyImmediate(c);
                }
        }

        static bool ConstraintInside(IConstraint con, Transform root)
        {
            if (con.sourceCount == 0) return false;
            for (int i = 0; i < con.sourceCount; i++)
            {
                Transform s = con.GetSource(i).sourceTransform;
                if (s == null || !s.IsChildOf(root)) return false;
            }
            return true;
        }

        // ---------------- 총 ----------------

        // GSR(ENO 의 소총) → 돌격소총. 루트(Animator) 아래 VFX_RIFLEVerKa_root/VFX_RIFLE 경로를 원본 아바타와 같게 두어 원본 클립을 그대로 쓴다
        public static GameObject BuildGsrRifle(Material flashMat)
        {
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(EnoScene) == null) return null;
            Scene scene = SceneManager.GetSceneByPath(EnoScene);
            bool opened = false;
            if (!scene.IsValid() || !scene.isLoaded)
            {
                scene = EditorSceneManager.OpenScene(EnoScene, OpenSceneMode.Additive);
                opened = true;
            }
            try
            {
                Transform src = scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<Transform>(true)).FirstOrDefault(t => t.name == "VFX_RIFLE");
                if (src == null) return null;
                var root = new GameObject("GSR_AssaultRifle");
                SceneManager.MoveGameObjectToScene(root, SceneManager.GetActiveScene());
                var holder = new GameObject("VFX_RIFLEVerKa_root").transform;
                holder.SetParent(root.transform, false);
                GameObject rifle = Object.Instantiate(src.gameObject, holder);
                rifle.name = "VFX_RIFLE";
                rifle.transform.localPosition = Vector3.zero;
                rifle.transform.localRotation = Quaternion.identity;
                rifle.transform.localScale = Vector3.one;

                foreach (string n in new[] { "VFX_LAM", "CAMscope", "Particle_semi", "Particle_semi_GetHit", "Muzzle_smoke" })
                    foreach (Transform t in rifle.GetComponentsInChildren<Transform>(true).Where(t => t != null && t.name == n).ToArray())
                        if (t != null) Object.DestroyImmediate(t.gameObject);
                foreach (Transform t in rifle.GetComponentsInChildren<Transform>(true).Where(t => t != null && t.name.StartsWith("SFX_")).ToArray())
                    if (t != null) Object.DestroyImmediate(t.gameObject);
                StripComponents(root, keepRootAnimator: false, keepConstraints: false, keepParticles: true);
                // 탄피/탄창 파티클은 애니메이션이 방출을 켤 때만 나온다
                foreach (ParticleSystem ps in rifle.GetComponentsInChildren<ParticleSystem>(true))
                {
                    var em = ps.emission;
                    em.enabled = false;
                    var main = ps.main;
                    main.playOnAwake = true;
                }

                // VFX_RIFLE 좌표계는 이미 +Z 총구 / 원점 = 손잡이. 원점을 개머리 끝, 높이를 총열에 맞춘다
                const float boreY = 0.06f;
                float rearZ = RearZ(rifle.transform, root.transform);
                holder.localPosition = new Vector3(0f, -boreY, -rearZ);
                Vector3 P(Vector3 rifleLocal) => root.transform.InverseTransformPoint(rifle.transform.TransformPoint(rifleLocal));

                var anim = root.AddComponent<Animator>();
                anim.runtimeAnimatorController = GsrController();
                anim.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
                var gun = root.AddComponent<GunAnimator>();
                gun.animator = anim;
                // 탄피/떨어지는 탄창은 사격·재장전 때 코드로 정확히 하나씩 (클립이 켜는 방출은 0)
                foreach (ParticleSystem ps in rifle.GetComponentsInChildren<ParticleSystem>(true))
                {
                    if (ps.name != "Particle_ejectcasing" && ps.name != "Particle_ejectmag_frommagwell") continue;
                    var em = ps.emission;
                    em.rateOverTime = 0f;
                    var main = ps.main;
                    main.startLifetime = 4f;
                    ps.gameObject.SetActive(true);
                    if (ps.name == "Particle_ejectcasing") gun.casing = ps;
                    else gun.magDrop = ps;
                }

                WeaponModel m = Rig(root, P(new Vector3(0f, boreY, 0.6f)), P(new Vector3(0f, -0.035f, 0.005f)), P(new Vector3(0f, 0.02f, 0.235f)), flashMat);
                m.gunAnimator = gun;
                return SaveGun(root, "GSR_AssaultRifle");
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }

        // TKB-19(Rastachka 의 불펍 소총) → SMG. VRChat 컨스트레인트를 떼어 저장된 자세로 굳히고, 내부 root 본(앞 +Z, 위 +Y) 기준으로 정렬
        public static GameObject BuildTkbSmg(Material flashMat)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(TkbPrefab);
            if (src == null) return null;
            var rootGo = new GameObject("TKB19_SMG");
            var holder = new GameObject("Model").transform;
            holder.SetParent(rootGo.transform, false);
            GameObject gun = Object.Instantiate(src, holder);
            gun.name = "tkb-19gorgonAR";
            gun.transform.localPosition = Vector3.zero;
            gun.transform.localRotation = Quaternion.identity;
            StripComponents(rootGo, keepRootAnimator: false, keepConstraints: false);

            Transform gunRoot = gun.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "root" && t.parent != null && t.parent.name == "Gorgon");
            if (gunRoot == null) { Object.DestroyImmediate(rootGo); return null; }
            // root 본 자세를 단위로 만드는 holder 회전/위치
            Quaternion rootRot = Quaternion.Inverse(rootGo.transform.rotation) * gunRoot.rotation;
            holder.localRotation = Quaternion.Inverse(rootRot);
            holder.localPosition = Vector3.zero;
            Vector3 rootPos = rootGo.transform.InverseTransformPoint(gunRoot.position);
            holder.localPosition = -rootPos;
            Vector3 R(Vector3 rootLocal) => rootGo.transform.InverseTransformPoint(gunRoot.TransformPoint(rootLocal));

            const float boreY = 0.062f;
            float rearZ = RearZ(holder, rootGo.transform);
            holder.localPosition += new Vector3(0f, -boreY, -rearZ);

            Transform barrelEnd = gunRoot.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Bone.001" && t.parent != null && t.parent.name == "barrel");
            Transform fore = gun.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "foregrip" && t.GetComponent<Renderer>() == null);
            Vector3 muzzle = barrelEnd != null ? rootGo.transform.InverseTransformPoint(barrelEnd.position) + Vector3.forward * 0.01f : R(new Vector3(0f, boreY, 0.24f));
            Vector3 gripL = fore != null ? rootGo.transform.InverseTransformPoint(fore.position) + new Vector3(0f, -0.03f, 0f) : R(new Vector3(0f, 0.01f, 0.16f));
            WeaponModel m = Rig(rootGo, muzzle, R(new Vector3(0f, -0.02f, 0.03f)), gripL, flashMat);
            return SaveGun(rootGo, "TKB19_SMG");
        }

        // 렌더러 경계에서 가장 뒤(개머리 끝) z (파티클 제외, space 좌표)
        static float RearZ(Transform model, Transform space)
        {
            float min = float.MaxValue;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer) continue;
                Bounds b = r.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 c = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    min = Mathf.Min(min, space.InverseTransformPoint(c).z);
                }
            }
            return min == float.MaxValue ? 0f : min;
        }

        static WeaponModel Rig(GameObject root, Vector3 muzzle, Vector3 gripR, Vector3 gripL, Material flashMat)
        {
            var m = root.AddComponent<WeaponModel>();
            m.muzzle = Empty(root.transform, "Muzzle", muzzle);
            m.gripRight = Empty(root.transform, "GripR", gripR);
            m.gripLeft = Empty(root.transform, "GripL", gripL);
            if (flashMat != null)
            {
                GameObject f = Part(m.muzzle, PrimitiveType.Sphere, "Flash", new Vector3(0f, 0f, 0.06f), Vector3.one * 0.18f, flashMat);
                f.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m.flash = f;
            }
            var lightGo = new GameObject("FlashLight");
            lightGo.transform.SetParent(m.muzzle, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, 0.1f);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 5f;
            l.intensity = 3f;
            l.color = new Color(1f, 0.75f, 0.45f);
            l.shadows = LightShadows.None;
            m.flashLight = l;
            return m;
        }

        static GameObject SaveGun(GameObject root, string id)
        {
            EnsureFolder(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{Dir}/{id}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        // GSR 원본 클립으로 만든 총 애니메이터: 사격(볼트 후퇴 + 탄피) / 탄창 분리 → 삽입 / 장전 손잡이 당김 → 놓음
        static AnimatorController GsrController()
        {
            string path = $"{Dir}/GSR_Gun.controller";
            AssetDatabase.DeleteAsset(path);
            var ac = AnimatorController.CreateAnimatorControllerAtPath(path);
            foreach (string p in new[] { GunAnimator.Fire, GunAnimator.MagOut, GunAnimator.MagIn, GunAnimator.Charge })
                ac.AddParameter(p, AnimatorControllerParameterType.Trigger);
            AnimatorStateMachine sm = ac.layers[0].stateMachine;

            AnimationClip Clip(string rel) => AssetDatabase.LoadAssetAtPath<AnimationClip>($"{GsrAnimDir}/{rel}.anim");
            AnimatorState State(string name, Motion motion, Vector3 pos)
            {
                AnimatorState s = sm.AddState(name, pos);
                s.motion = motion;
                s.writeDefaultValues = true;
                return s;
            }
            AnimatorState idle = State("Idle", null, new Vector3(300, 0));
            sm.defaultState = idle;
            AnimatorState fire = State("Fire", Clip("anim_ammo/gac_boltfired"), new Vector3(300, 120));
            AnimatorState magOut = State("MagOut", Clip("anim_shooting/gac_mag_ejectmag"), new Vector3(560, 0));
            AnimatorState magIn = State("MagIn", Clip("anim_shooting/gac_mag_inserted"), new Vector3(560, 120));
            AnimatorState pull = State("ChargePull", Clip("anim_shooting/gac_charginghandle_pulled"), new Vector3(560, 240));
            AnimatorState close = State("ChargeClose", Clip("anim_shooting/gac_charginghandle_closed"), new Vector3(300, 240));
            pull.speed = 6f;  // 원본 1초 → 장전 끝에 빠르게 한 번 당겼다 놓는다
            close.speed = 4f;

            AnimatorStateTransition Any(AnimatorState to, string trigger)
            {
                AnimatorStateTransition t = sm.AddAnyStateTransition(to);
                t.AddCondition(AnimatorConditionMode.If, 0f, trigger);
                t.duration = 0f;
                t.hasExitTime = false;
                t.canTransitionToSelf = true;
                return t;
            }
            void Exit(AnimatorState from, AnimatorState to)
            {
                AnimatorStateTransition t = from.AddTransition(to);
                t.hasExitTime = true;
                t.exitTime = 1f;
                t.duration = 0f;
            }
            Any(fire, GunAnimator.Fire);
            Any(magOut, GunAnimator.MagOut);
            Any(magIn, GunAnimator.MagIn);
            Any(pull, GunAnimator.Charge);
            Exit(fire, idle);
            Exit(magIn, idle);
            Exit(pull, close);
            Exit(close, idle);
            // MagOut 은 MagIn 트리거가 올 때까지 탄창이 빠진 마지막 프레임을 유지
            AssetDatabase.SaveAssets();
            return ac;
        }
    }
}
