using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 장전 소품: 재장전 애니메이션 동안 손에 드는 물건(탄창·산탄) 프리팹과 무기별 기본 설정.
    //  WeaponFactory.BuildAll 끝에서: 소품 프리팹을 (다시) 만들고, 총 모델의 탄창 부품을 WeaponModel.magazine 에 연결하고,
    //  무기의 장전 소품 목록이 비어 있을 때만 기본값을 넣는다 (인스펙터·애니메이션 편집기에서 고친 값은 보존)
    public static class ReloadPropFactory
    {
        const string Dir = L4DBuildUtil.PrefabDir + "/Weapons/ReloadProps";

        [MenuItem("L4DLike/Build Reload Props (장전 소품)")]
        public static void BuildMenu() => Run(false);

        [MenuItem("L4DLike/Reset Reload Props (장전 소품 기본값으로)")]
        public static void ResetMenu()
        {
            if (EditorUtility.DisplayDialog("장전 소품", "모든 무기의 장전 소품 설정을 기본값으로 덮어씁니다 (손으로 고친 위치·구간이 사라짐).", "덮어쓰기", "취소")) Run(true);
        }

        // invoke L4D.EditorTools.ReloadPropFactory.RunNow [reset | reset:무기이름]
        public static string RunNow(string arg)
        {
            arg = arg ?? "";
            return arg.StartsWith("reset:") ? Run(false, arg.Substring(6).Trim()) : Run(arg == "reset");
        }

        static string Run(bool reset, string resetOnly = null)
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(L4DBuildUtil.Root + "/Resources/L4DDatabase.asset");
            if (db == null) return "no database";
            _resetOnly = resetOnly;
            string r;
            try
            {
                r = BuildAll(db, reset);
                // 전술 재장전 소품도 기본값으로: 비우고 손 자세를 다시 구우면 빌더가 새로 만든다
                if (reset || resetOnly != null)
                {
                    foreach (WeaponData d in db.Weapons)
                        if (d != null && d.arms != null && d.arms.tactical != null && (reset || string.Equals(resetOnly, d.name, System.StringComparison.OrdinalIgnoreCase)))
                            d.arms.tactical.props = new ReloadProp[0];
                    r += " | " + SurvivorAnimationBuilder.BakeArmsOnly();
                }
            }
            finally { _resetOnly = null; }
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] 장전 소품: " + r);
            return r;
        }

        static string _resetOnly; // 이 무기만 기본값으로 덮어씀

        // 소품 프리팹 + 총 탄창 연결 + (비어 있으면) 무기별 기본 소품
        public static string BuildAll(GameDatabase db, bool reset)
        {
            L4DBuildUtil.EnsureFolder(Dir);
            // GSR: 장전 손잡이 부품 + 탄창 탄 표시 (총 애니메이터의 재장전 대신 손이 직접) — 탄창 소품을 굽기 전에
            string rig = LinkReloadRig(db.assaultRifle) + LinkTkbRig(db.smg);
            Material metal = L4DBuildUtil.Mat("Gun_Metal", new Color(0.11f, 0.11f, 0.12f), 0.55f, 0.7f);
            Material polymer = L4DBuildUtil.Mat("Gun_Polymer", new Color(0.17f, 0.17f, 0.16f), 0.25f);
            Material red = L4DBuildUtil.Mat("Prop_ShellRed", new Color(0.6f, 0.09f, 0.07f), 0.4f);
            Material brass = L4DBuildUtil.Mat("Prop_Brass", new Color(0.78f, 0.6f, 0.26f), 0.6f, 0.85f);

            // 외부 총은 실제 탄창 메시를 구워서, 없으면 프리미티브
            GameObject rifleMag = BakeMag("ReloadProp_GSRMag", db.assaultRifle, "GMAG20rnAni");
            if (rifleMag == null) rifleMag = BoxMag("ReloadProp_RifleMag", new Vector3(0.032f, 0.15f, 0.055f), polymer, brass);
            GameObject smgMag = BakeMag("ReloadProp_TKB19Mag", db.smg, "mag.001");
            if (smgMag == null) smgMag = BoxMag("ReloadProp_SMGMag", new Vector3(0.03f, 0.14f, 0.035f), polymer, brass);
            GameObject pistolMag = BakeMag("ReloadProp_GraveMag", db.pistol, CharacterModelFactory.GraveMag);
            bool realPistolMag = pistolMag != null;
            if (pistolMag == null) pistolMag = BoxMag("ReloadProp_PistolMag", new Vector3(0.022f, 0.11f, 0.03f), metal, brass);
            GameObject huntMag = BoxMag("ReloadProp_HuntingMag", new Vector3(0.03f, 0.065f, 0.075f), metal, brass);
            GameObject vectorMag = db.vector != null ? BakeMag("ReloadProp_VectorMag", db.vector, CharacterModelFactory.VectorMag) : null;
            if (db.vector != null && vectorMag == null) vectorMag = BoxMag("ReloadProp_VectorMag", new Vector3(0.026f, 0.2f, 0.035f), polymer, brass);
            GameObject shell = Shell("ReloadProp_Shell", red, brass);

            // 총의 탄창 부품 (손에 든 탄창과 겹치지 않게 숨길 것). GSR 은 총 자체 애니메이션이 숨긴다
            var sb = new StringBuilder(rig);
            sb.Append(LinkMagazine(db.smg, "mag.001", "Mag")).Append(LinkMagazine(db.huntingRifle, "Mag"));
            WeaponModel arModel = db.assaultRifle != null && db.assaultRifle.modelPrefab != null ? db.assaultRifle.modelPrefab.GetComponent<WeaponModel>() : null;
            bool arRig = arModel != null && arModel.reloadRig != null;
            if (arModel != null && !arRig && db.assaultRifle.modelPrefab.GetComponentInChildren<GunAnimator>(true) == null)
                sb.Append(LinkMagazine(db.assaultRifle, "Mag"));

            int set = 0;
            // SMG(TKB-19, 장전 손잡이 부품이 있으면): 위에 얹는 탄창을 들어 올려 던지고 새 탄창을 눌러 끼운 뒤 손잡이 당김 (팔 클립과 같은 시점)
            WeaponModel smgModel = db.smg != null && db.smg.modelPrefab != null ? db.smg.modelPrefab.GetComponent<WeaponModel>() : null;
            if (smgModel != null && smgModel.reloadRig != null) set += TopMagDefaults(db.smg, reset, smgMag);
            else set += Defaults(db.smg, reset, MagProp(smgMag, 0.66f), new Vector2(0.2f, 0.66f));
            // 돌격소총(장전 손잡이 부품이 있으면): 스피드 리로드 — 기존 탄창은 놓아 떨어뜨리고 새 탄창을 꺼내 끼운다 (팔 클립과 같은 시점)
            if (arRig) set += RifleSpeedDefaults(db.assaultRifle, reset, rifleMag);
            else set += Defaults(db.assaultRifle, reset, MagProp(rifleMag, 0.62f), new Vector2(0.2f, 0.62f));
            set += Defaults(db.huntingRifle, reset, MagProp(huntMag, 0.66f), new Vector2(0.2f, 0.66f));
            if (vectorMag != null) set += Defaults(db.vector, reset, MagProp(vectorMag, 0.6f), new Vector2(0.2f, 0.6f));
            if (realPistolMag) set += PistolDefaults(db.pistol, reset, pistolMag);
            else set += Defaults(db.pistol, reset, new ReloadProp
            {
                prefab = pistolMag, hand = 0, windows = new[] { new Vector2(0.36f, 0.62f) },
                position = new Vector3(0f, 0.06f, -0.005f), rotation = new Vector3(0f, -15f, 0f), dropWindow = -1,
            }, new Vector2(0.05f, 0.62f));
            set += Defaults(db.pumpShotgun, reset, new ReloadProp
            {
                prefab = shell, hand = 0, windows = new[] { new Vector2(0.5f, 0.88f) },
                position = new Vector3(0f, 0.02f, 0.035f), rotation = new Vector3(90f, 0f, 0f), dropWindow = -1,
            }, new Vector2(-1f, -1f));
            return $"props ok · 탄창 연결 {sb} · 기본값 {set}개 무기";
        }

        // 탄창 무기: 빈 탄창을 잡아 빼서 버리고(0.2~0.34) 주머니에서 새 탄창(0.5~끼움)
        static ReloadProp MagProp(GameObject mag, float insert)
        {
            float half = 0.08f;
            if (mag != null && mag.TryGetComponent(out MeshFilter mf) && mf.sharedMesh != null) half = mf.sharedMesh.bounds.extents.y;
            else if (mag != null && mag.TryGetComponent(out SkinnedMeshRenderer sm) && sm.sharedMesh != null) half = sm.sharedMesh.bounds.extents.y;
            else if (mag != null)
            {
                Renderer r = mag.GetComponentInChildren<Renderer>();
                if (r != null) half = r.bounds.extents.y;
            }
            return new ReloadProp
            {
                prefab = mag, hand = 0, windows = new[] { new Vector2(0.2f, 0.34f), new Vector2(0.54f, insert) }, // 새 탄창은 손이 주머니를 떠날 때부터
                position = new Vector3(0f, half + 0.01f, -0.01f), rotation = new Vector3(0f, -75f, 0f), dropWindow = 0,
            };
        }

        // 권총(GRAVE, 실제 탄창 부품): 재장전을 시작하면 끼운 탄창이 빠져 떨어지고(오른손 기준 자리 0.04~0.07 → 물리로 떨어짐, 기본 재장전 = 남은 탄 버림),
        // 주머니에서 꺼낸 새 탄창(0.36~)을 끼운다(0.6, 팔 클립의 끼움 키 = 소리). 총 탄창은 0.04~0.6 숨김
        static int PistolDefaults(WeaponData d, bool reset, GameObject mag)
        {
            if (d == null || mag == null) return 0;
            if (d.arms == null) d.arms = new WeaponArmPose();
            reset |= _resetOnly != null && string.Equals(_resetOnly, d.name, System.StringComparison.OrdinalIgnoreCase);
            if (!reset && d.arms.reloadProps != null && d.arms.reloadProps.Length > 0) return 0;
            var fresh = new ReloadProp { prefab = mag, hand = 0, windows = new[] { new Vector2(0.36f, 0.6f) }, position = new Vector3(0f, 0.06f, 0f), dropWindow = -1 };
            var dropped = new ReloadProp { prefab = mag, hand = 1, windows = new[] { new Vector2(0.04f, 0.07f) }, position = new Vector3(0f, 0f, -0.08f), dropWindow = 0, spent = true };
            d.arms.reloadProps = new[] { fresh, dropped };
            d.arms.hideMagazine = new Vector2(0.04f, 0.6f);
            AlignMagProp(d, fresh);
            // 빠지는 탄창: 손잡이를 쥔 오른손 기준으로 총의 탄창 자리
            if (d.arms.HasReload && MagCenter(d, out Vector3 center)) AlignAt(d.arms.SampleReload(0.045f).right, center, dropped);
            EditorUtility.SetDirty(d);
            return 1;
        }

        // 돌격소총(GSR) 기본 재장전 = 스피드 리로드: 시작하자마자 오른손 엄지로 놓은 탄창이 빠져 떨어지고(오른손 기준 0.05~0.08 → 물리, 남은 탄 표시),
        // 왼손이 허리에서 꺼낸 새 탄창(0.22~)을 끼운다(0.6). 총 탄창은 0.05~0.6 숨김
        static int RifleSpeedDefaults(WeaponData d, bool reset, GameObject mag)
        {
            if (d == null || mag == null) return 0;
            if (d.arms == null) d.arms = new WeaponArmPose();
            reset |= _resetOnly != null && string.Equals(_resetOnly, d.name, System.StringComparison.OrdinalIgnoreCase);
            if (!reset && d.arms.reloadProps != null && d.arms.reloadProps.Length > 0) return 0;
            ReloadProp fresh = MagProp(mag, 0.6f);
            fresh.windows = new[] { new Vector2(0.22f, 0.6f) };
            fresh.dropWindow = -1;
            var dropped = new ReloadProp { prefab = mag, hand = 1, windows = new[] { new Vector2(0.05f, 0.08f) }, position = new Vector3(0f, 0f, 0.1f), dropWindow = 0, spent = true };
            d.arms.reloadProps = new[] { fresh, dropped };
            d.arms.hideMagazine = new Vector2(0.05f, 0.6f);
            AlignMagProp(d, fresh);
            // 떨어지는 탄창: 손잡이를 쥔 오른손 기준으로 총의 탄창 자리
            if (d.arms.HasReload && MagCenter(d, out Vector3 center)) AlignAt(d.arms.SampleReload(0.06f).right, center, dropped);
            EditorUtility.SetDirty(d);
            return 1;
        }

        // SMG(TKB-19) 기본 재장전 = 위에 얹는 탄창 교체: 왼손이 탄창을 위에서 덮어 잡아(0.12) 앞·위로 들어 올려 왼쪽으로 던지고(0.26 → 물리, 남은 탄 표시),
        // 허리에서 꺼낸 새 탄창(0.42~)을 위에 눌러 끼운다(0.6). 총 탄창은 0.12~0.6 숨김 — 팔 클립(SurvivorAnimationBuilder.TopMagReloadKeys)과 같은 시점
        static int TopMagDefaults(WeaponData d, bool reset, GameObject mag)
        {
            if (d == null || mag == null) return 0;
            if (d.arms == null) d.arms = new WeaponArmPose();
            reset |= _resetOnly != null && string.Equals(_resetOnly, d.name, System.StringComparison.OrdinalIgnoreCase);
            if (!reset && d.arms.reloadProps != null && d.arms.reloadProps.Length > 0) return 0;
            ReloadProp fresh = MagProp(mag, 0.6f);
            fresh.windows = new[] { new Vector2(0.42f, 0.6f) };
            fresh.dropWindow = -1;
            var spent = new ReloadProp { prefab = mag, hand = 0, windows = new[] { new Vector2(0.12f, 0.26f) }, position = new Vector3(0f, -0.04f, 0f), dropWindow = 0, spent = true };
            d.arms.reloadProps = new[] { fresh, spent };
            d.arms.hideMagazine = new Vector2(0.12f, 0.6f);
            AlignMagProp(d, fresh);
            // 던지는 탄창: 잡는 순간의 왼손 기준으로 총의 탄창 자리
            if (d.arms.HasReload && MagCenter(d, out Vector3 center)) AlignAt(d.arms.SampleReload(0.121f).left, center, spent);
            EditorUtility.SetDirty(d);
            return 1;
        }

        static int Defaults(WeaponData d, bool reset, ReloadProp prop, Vector2 hide)
        {
            if (d == null || prop.prefab == null) return 0;
            if (d.arms == null) d.arms = new WeaponArmPose();
            reset |= _resetOnly != null && string.Equals(_resetOnly, d.name, System.StringComparison.OrdinalIgnoreCase);
            if (!reset && d.arms.reloadProps != null && d.arms.reloadProps.Length > 0) return 0;
            d.arms.reloadProps = new[] { prop };
            d.arms.hideMagazine = hide;
            AlignMagProp(d, prop);
            EditorUtility.SetDirty(d);
            return 1;
        }

        // 탄창 소품의 손바닥 기준 자리를 "끼우는 순간(hideMagazine.y)의 구운 왼손 자세"에서 거꾸로 계산 → 그 순간 소품이 총의 탄창 자리와 겹친다
        // (뺄 때도 같은 손 키라 같은 자리에서 나간다). 손 자세가 아직 안 구워졌거나 소품이 총 탄창을 구운 것이 아니면 그대로
        static void AlignMagProp(WeaponData d, ReloadProp prop)
        {
            if (d.arms == null || !d.arms.HasReload || d.arms.hideMagazine.x < 0f || prop.hand != 0 || prop.prefab == null) return;
            if (!MagCenter(d, out Vector3 center)) return;
            AlignAt(d.arms.SampleReload(d.arms.hideMagazine.y - 0.001f).left, center, prop);
        }

        // 구운 손 자세 h 에서 소품이 총 로컬 center 에 오도록 손바닥 기준 자리·회전 (소품 메시 축 = 총 축 × rot)
        static bool AlignAt(HandSample h, Vector3 center, ReloadProp prop, Quaternion? rot = null)
        {
            if (h.gunFingers.sqrMagnitude < 1e-6f || h.gunPalm.sqrMagnitude < 1e-6f) return false;
            Quaternion inv = Quaternion.Inverse(Quaternion.LookRotation(h.gunFingers, h.gunPalm));
            prop.position = inv * (center - h.gunPos);
            prop.rotation = (inv * (rot ?? Quaternion.identity)).eulerAngles;
            return true;
        }

        // 탄창 자리 (총 로컬): 탄창 부품(WeaponModel.magazine)이 있으면 그 바운즈(축 = 총 축), 없으면 탄창이 들어 있는 손잡이 부품("Grip", 프리미티브 권총)의
        // 가운데·크기(손잡이 축)와 기울기. 전술 재장전의 손 자리와 장전 소품 자리에 쓴다
        public static bool MagWell(WeaponData d, out Bounds box, out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (MagBounds(d, null, out box)) return true;
            if (d == null || d.modelPrefab == null) return false;
            Transform root = d.modelPrefab.transform;
            Transform grip = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Grip" && t.GetComponent<MeshFilter>() != null);
            if (grip == null) return false;
            box = new Bounds(root.InverseTransformPoint(grip.position), grip.lossyScale);
            rot = Quaternion.Inverse(root.rotation) * grip.rotation;
            return true;
        }

        // 전술 재장전 소품 (WeaponArmPose.tactical.props, 둘 다 왼손): 새 탄창 = 주머니에서 꺼냄(draw) → 끼움(insert),
        // 뺀 탄창(spent, 남은 탄 표시) = 끼운 탄창을 잡음(grab, 그때부터 총 탄창 숨김) → 주머니에 넣음(stow). 기본 재장전 소품의 프리팹을 쓴다.
        // 총 탄창 메시가 있으면 각자 그 순간의 구운 손 자세에서 거꾸로 계산해 총 탄창 자리와 겹치게, 없으면 기본 소품 자리 + 두 탄창 간격(spacing, 총 로컬).
        // reset 이 아니고 이미 있으면 그대로 (인스펙터·편집기에서 고친 값 유지). SurvivorAnimationBuilder 가 전술 클립을 구운 뒤 부른다
        public static bool TacticalProps(WeaponData d, bool reset, float draw, float grab, float insert, float stow, Vector3 spacing)
        {
            WeaponArmPose a = d.arms;
            if (a == null || !a.HasTactical) return false;
            if (!reset && a.tactical.props != null && a.tactical.props.Length > 0) return false;
            ReloadProp src = a.reloadProps != null && a.reloadProps.Length > 0 ? a.reloadProps[0] : null;
            if (src == null || src.prefab == null)
            {
                a.tactical.props = new ReloadProp[0];
                return false;
            }
            var fresh = new ReloadProp { prefab = src.prefab, hand = 0, windows = new[] { new Vector2(draw, insert) }, position = src.position, rotation = src.rotation, dropWindow = -1 };
            var spent = new ReloadProp { prefab = src.prefab, hand = 0, windows = new[] { new Vector2(grab, stow) }, position = src.position, rotation = src.rotation, dropWindow = -1, spent = true };
            HandSample atInsert = a.SampleReload(insert - 0.001f, true).left;
            // 탄창 자리(총 탄창 부품, 없으면 손잡이)가 있으면 그 가운데에 (소품 = 그 탄창을 구운 것 또는 같은 크기의 상자)
            if (MagWell(d, out Bounds mb, out Quaternion mr))
            {
                AlignAt(atInsert, mb.center, fresh, mr);
                AlignAt(a.SampleReload(grab + 0.001f, true).left, mb.center, spent, mr);
            }
            else if (atInsert.gunFingers.sqrMagnitude > 1e-6f && atInsert.gunPalm.sqrMagnitude > 1e-6f)
                spent.position = fresh.position + Quaternion.Inverse(Quaternion.LookRotation(atInsert.gunFingers, atInsert.gunPalm)) * spacing;
            a.tactical.props = new[] { fresh, spent };
            EditorUtility.SetDirty(d);
            return true;
        }

        // 총 모델 안 탄창 메시의 가운데 (총 루트 기준) — 탄창 소품(BakeMag)의 원점과 같은 점
        static bool MagCenter(WeaponData d, out Vector3 center)
        {
            center = default;
            string name = d.name == "AssaultRifle" ? "GMAG20rnAni" : d.name == "SMG" ? "mag.001" : d.name == "Pistol" ? CharacterModelFactory.GraveMag : null;
            if (name == null || !MagBounds(d, name, out Bounds b)) return false;
            center = b.center;
            return true;
        }

        // 총 모델 안 탄창 메시의 바운즈 (총 루트 기준, 메시 정점으로). rendererName = null 이면 WeaponModel.magazine 아래 렌더러 전부
        public static bool MagBounds(WeaponData d, string rendererName, out Bounds bounds)
        {
            bounds = default;
            if (d == null || d.modelPrefab == null) return false;
            GameObject inst = Object.Instantiate(d.modelPrefab);
            inst.hideFlags = HideFlags.HideAndDontSave;
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var wm = inst.GetComponent<WeaponModel>();
                Renderer[] rs = rendererName != null ? inst.GetComponentsInChildren<Renderer>(true).Where(r => r.name == rendererName).ToArray()
                              : wm != null && wm.magazine != null ? wm.magazine.GetComponentsInChildren<Renderer>(true) : new Renderer[0];
                bool any = false;
                foreach (Renderer src in rs)
                    foreach (Vector3 p in RestVertices(src))
                    {
                        if (!any) { bounds = new Bounds(p, Vector3.zero); any = true; }
                        else bounds.Encapsulate(p);
                    }
                return any;
            }
            finally { Object.DestroyImmediate(inst); }
        }

        // 렌더러 메시의 월드 정점 (블렌드 셰이프 없이). 스킨드 메시는 뼈 행렬 × 바인드 포즈로 직접 스키닝한다
        // (정점은 바인드 공간이라 렌더러 트랜스폼만 곱하면 뼈가 다른 곳에 있는 메시(TKB-19 탄창)가 엉뚱한 자리에 나온다)
        static IEnumerable<Vector3> RestVertices(Renderer src)
        {
            Mesh m = src is SkinnedMeshRenderer sk ? sk.sharedMesh : src.TryGetComponent(out MeshFilter f) ? f.sharedMesh : null;
            if (m == null) yield break;
            Vector3[] v = m.vertices;
            Matrix4x4 local = src.transform.localToWorldMatrix;
            BoneWeight[] bw = m.boneWeights;
            Matrix4x4[] bp = m.bindposes;
            if (src is SkinnedMeshRenderer s && s.bones != null && s.bones.Length > 0 && bp.Length == s.bones.Length && bw.Length == v.Length)
            {
                var mats = new Matrix4x4[bp.Length];
                for (int i = 0; i < bp.Length; i++) mats[i] = s.bones[i] != null ? s.bones[i].localToWorldMatrix * bp[i] : local;
                for (int i = 0; i < v.Length; i++)
                {
                    BoneWeight w = bw[i];
                    float sum = w.weight0 + w.weight1 + w.weight2 + w.weight3;
                    if (sum < 1e-5f) { yield return local.MultiplyPoint3x4(v[i]); continue; }
                    yield return (mats[w.boneIndex0].MultiplyPoint3x4(v[i]) * w.weight0 + mats[w.boneIndex1].MultiplyPoint3x4(v[i]) * w.weight1 +
                                  mats[w.boneIndex2].MultiplyPoint3x4(v[i]) * w.weight2 + mats[w.boneIndex3].MultiplyPoint3x4(v[i]) * w.weight3) / sum;
                }
                yield break;
            }
            foreach (Vector3 p in v) yield return local.MultiplyPoint3x4(p);
        }

        // 총 프리팹의 스킨드 탄창 메시를 지금 자세로 구워 정적 메시 소품으로 (총 기준 축 그대로: Y = 위, Z = 총구 쪽, 원점 = 메시 가운데)
        static GameObject BakeMag(string name, WeaponData d, string rendererName)
        {
            if (d == null || d.modelPrefab == null) return null;
            GameObject inst = Object.Instantiate(d.modelPrefab);
            inst.hideFlags = HideFlags.HideAndDontSave;
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                Renderer src = inst.GetComponentsInChildren<Renderer>(true).FirstOrDefault(r => r.name == rendererName);
                if (src == null) return null;
                // 탄을 빼는 블렌드 셰이프가 있는 탄창은 셰이프째 옮겨 스킨드 메시(뼈 없음) 소품으로 → 뺀 탄창에 남은 탄이 보인다
                if (src is SkinnedMeshRenderer bs && RoundsShape(bs) >= 0) return BakeMagWithShapes(name, bs);
                var baked = new Mesh();
                Transform st = src.transform;
                bool skinned = src is SkinnedMeshRenderer;
                if (skinned) ((SkinnedMeshRenderer)src).BakeMesh(baked, false);
                else if (src.TryGetComponent(out MeshFilter f) && f.sharedMesh != null) baked = Object.Instantiate(f.sharedMesh);
                else return null;
                // 총 루트(원점·정면) 기준으로 옮기고 가운데를 원점으로
                Vector3[] v = baked.vertices;
                Vector3[] n = baked.normals;
                for (int i = 0; i < v.Length; i++)
                {
                    v[i] = skinned ? st.position + st.rotation * v[i] : st.TransformPoint(v[i]);
                    if (n != null && i < n.Length) n[i] = st.rotation * n[i];
                }
                var b = new Bounds(v.Length > 0 ? v[0] : Vector3.zero, Vector3.zero);
                foreach (Vector3 p in v) b.Encapsulate(p);
                for (int i = 0; i < v.Length; i++) v[i] -= b.center;
                baked.vertices = v;
                if (n != null && n.Length == v.Length) baked.normals = n;
                baked.RecalculateBounds();
                baked.name = name + "_Mesh";
                string meshPath = $"{Dir}/{name}_Mesh.asset";
                var old = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
                if (old != null) { EditorUtility.CopySerialized(baked, old); baked = old; }
                else AssetDatabase.CreateAsset(baked, meshPath);
                var go = new GameObject(name);
                go.AddComponent<MeshFilter>().sharedMesh = baked;
                go.AddComponent<MeshRenderer>().sharedMaterials = src.sharedMaterials;
                return Save(go, name);
            }
            finally { Object.DestroyImmediate(inst); }
        }

        // 탄을 빼는 다중 프레임 블렌드 셰이프 (이름에 "_r" + 프레임 여러 개, 예: GMAG20rn_r19). 없으면 -1
        public static int RoundsShape(SkinnedMeshRenderer r)
        {
            Mesh m = r != null ? r.sharedMesh : null;
            if (m == null) return -1;
            for (int i = 0; i < m.blendShapeCount; i++)
                if (m.GetBlendShapeName(i).Contains("_r") && m.GetBlendShapeFrameCount(i) > 1) return i;
            return -1;
        }

        // 스킨드 탄창 메시를 총 루트 기준으로 옮기고(회전만, 가운데가 원점) 블렌드 셰이프도 같이 돌려 담는다 → 뼈 없는 SkinnedMeshRenderer + MagazineRounds
        static GameObject BakeMagWithShapes(string name, SkinnedMeshRenderer src)
        {
            Mesh m = src.sharedMesh;
            Quaternion rot = src.transform.rotation;
            Vector3 pos = src.transform.position;
            Vector3 scale = src.transform.lossyScale;
            Vector3 Tp(Vector3 v) => pos + rot * Vector3.Scale(v, scale);
            Vector3 Td(Vector3 v) => rot * Vector3.Scale(v, scale);
            var mesh = Object.Instantiate(m);
            Vector3[] v = m.vertices, n = m.normals;
            Vector4[] t = m.tangents;
            var b = new Bounds(v.Length > 0 ? Tp(v[0]) : Vector3.zero, Vector3.zero);
            for (int i = 0; i < v.Length; i++) b.Encapsulate(Tp(v[i]));
            for (int i = 0; i < v.Length; i++)
            {
                v[i] = Tp(v[i]) - b.center;
                if (n != null && i < n.Length) n[i] = rot * n[i];
                if (t != null && i < t.Length) { Vector3 tt = rot * (Vector3)t[i]; t[i] = new Vector4(tt.x, tt.y, tt.z, t[i].w); }
            }
            mesh.ClearBlendShapes();
            mesh.vertices = v;
            if (n != null && n.Length == v.Length) mesh.normals = n;
            if (t != null && t.Length == v.Length) mesh.tangents = t;
            mesh.boneWeights = new BoneWeight[0];
            mesh.bindposes = new Matrix4x4[0];
            var dv = new Vector3[v.Length];
            var dn = new Vector3[v.Length];
            var dt = new Vector3[v.Length];
            for (int s = 0; s < m.blendShapeCount; s++)
                for (int f = 0; f < m.GetBlendShapeFrameCount(s); f++)
                {
                    m.GetBlendShapeFrameVertices(s, f, dv, dn, dt);
                    for (int i = 0; i < dv.Length; i++) { dv[i] = Td(dv[i]); dn[i] = rot * dn[i]; dt[i] = rot * dt[i]; }
                    mesh.AddBlendShapeFrame(m.GetBlendShapeName(s), m.GetBlendShapeFrameWeight(s, f), dv, dn, dt);
                }
            mesh.RecalculateBounds();
            mesh.name = name + "_Mesh";
            string meshPath = $"{Dir}/{name}_Mesh.asset";
            var old = AssetDatabase.LoadAssetAtPath<Mesh>(meshPath);
            if (old != null) { EditorUtility.CopySerialized(mesh, old); mesh = old; }
            else AssetDatabase.CreateAsset(mesh, meshPath);
            var go = new GameObject(name);
            var smr = go.AddComponent<SkinnedMeshRenderer>();
            smr.sharedMesh = mesh;
            smr.sharedMaterials = src.sharedMaterials;
            smr.localBounds = mesh.bounds;
            smr.updateWhenOffscreen = true;
            var mr = go.AddComponent<MagazineRounds>();
            mr.target = smr;
            mr.shape = RoundsShape(smr);
            return Save(go, name);
        }

        // GSR: 장전 손잡이(꺾임)·커버·볼트(뒤로 밀림)를 재장전 진행도로 움직이는 GunReloadRig + 끼운 탄창의 탄 표시 MagazineRounds.
        // 원본 VRChat 클립(gac_charginghandle_pulled)과 같은 값: 손잡이 로컬 y −90°, 커버·볼트 부모 로컬 y −0.0874m
        static string LinkReloadRig(WeaponData d)
        {
            if (d == null || d.modelPrefab == null) return "";
            string path = AssetDatabase.GetAssetPath(d.modelPrefab);
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var wm = root.GetComponent<WeaponModel>();
                Transform F(string n) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);
                Transform handle = F("grytac_GSRcharging_handle"), cover = F("grytac_GSRChargingHandleCover"), bolt = F("grytac_GSRbolt");
                if (wm == null || handle == null || cover == null) return "";
                var rig = wm.GetComponent<GunReloadRig>();
                if (rig == null) rig = wm.gameObject.AddComponent<GunReloadRig>();
                rig.handle = handle;
                rig.handleAlt = F("grytac_GSRcharging_handleMG");
                rig.slides = bolt != null ? new[] { cover, bolt } : new[] { cover };
                rig.foldAngle = -90f;
                rig.altFoldAngle = 75f;
                rig.pullLocal = new Vector3(0f, -0.0874f, 0f);
                wm.reloadRig = rig;
                string info = $"{d.name}=손잡이 부품";
                SkinnedMeshRenderer mag = root.GetComponentsInChildren<SkinnedMeshRenderer>(true).FirstOrDefault(r => RoundsShape(r) >= 0);
                if (mag != null)
                {
                    var mr = wm.GetComponent<MagazineRounds>();
                    if (mr == null) mr = wm.gameObject.AddComponent<MagazineRounds>();
                    mr.target = mag;
                    mr.shape = RoundsShape(mag);
                    mr.fullAt = 30;
                    wm.rounds = mr;
                    wm.magazine = mag.gameObject; // 손이 탄창을 빼는 동안 숨김 (총 애니메이터 대신)
                    info += $"+탄 표시({mag.sharedMesh.GetBlendShapeName(mr.shape)})";
                }
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return info + " ";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // TKB-19: 앞쪽 장전 손잡이(handle 뼈 — 양옆 날개 handle_L/R 을 손가락이 잡는다, 꺾이지 않음)와 안쪽 볼트(Bone.002 + Bone.004)를
        // 원본 VRChat 클립 blowback(손잡이를 다 당긴 자세)과 같은 값으로: 손잡이 로컬 z −0.045, 볼트 −0.10, Bone.004 y −0.03·x +10°.
        // 원본 사격 클립(gun_shot)처럼 쏠 때마다 손잡이·볼트가 한 번 왕복한다
        static string LinkTkbRig(WeaponData d)
        {
            if (d == null || d.modelPrefab == null) return "";
            string path = AssetDatabase.GetAssetPath(d.modelPrefab);
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var wm = root.GetComponent<WeaponModel>();
                Transform F(string n, string parent) => root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n && t.parent != null && t.parent.name == parent);
                Transform handle = F("handle", "root"), wing = F("handle_L", "handle"), bolt = F("Bone.002", "root"), boltB = F("Bone.004", "Bone.002");
                if (wm == null || handle == null || wing == null) return "";
                var rig = wm.GetComponent<GunReloadRig>();
                if (rig == null) rig = wm.gameObject.AddComponent<GunReloadRig>();
                rig.handle = null;
                rig.handleAlt = null;
                rig.grab = wing;
                var slides = new List<Transform> { handle };
                var pulls = new List<Vector3> { new Vector3(0f, 0f, -0.045f) };
                var turns = new List<Vector3> { Vector3.zero };
                if (bolt != null) { slides.Add(bolt); pulls.Add(new Vector3(0f, 0f, -0.1f)); turns.Add(Vector3.zero); }
                if (boltB != null) { slides.Add(boltB); pulls.Add(new Vector3(0f, -0.03f, 0f)); turns.Add(new Vector3(10f, 0f, 0f)); }
                rig.slides = slides.ToArray();
                rig.slidePulls = pulls.ToArray();
                rig.slideTurns = turns.ToArray();
                rig.cycleOnFire = true;
                rig.cycleTime = 0.06f; // 900 RPM (0.067초 간격) 안에 한 번 왕복
                wm.reloadRig = rig;
                PrefabUtility.SaveAsPrefabAsset(root, path);
                return $"{d.name}=손잡이 부품(TKB) ";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // 프리미티브 탄창: 몸통 + 바닥판 + 위쪽 탄 (Y = 긴 축, Z = 앞)
        static GameObject BoxMag(string name, Vector3 size, Material body, Material brass)
        {
            var go = new GameObject(name);
            Part(go.transform, PrimitiveType.Cube, "Body", Vector3.zero, size, body);
            Part(go.transform, PrimitiveType.Cube, "Base", new Vector3(0f, -size.y * 0.5f + 0.006f, 0f), new Vector3(size.x * 1.15f, 0.012f, size.z * 1.1f), body);
            Part(go.transform, PrimitiveType.Capsule, "Round", new Vector3(0f, size.y * 0.5f + 0.006f, size.z * 0.1f), new Vector3(size.x * 0.6f, size.z * 0.35f, size.x * 0.6f), brass, Quaternion.Euler(90f, 0f, 0f));
            return Save(go, name);
        }

        // 산탄: 빨간 몸통 + 황동 밑동 (Y = 긴 축)
        static GameObject Shell(string name, Material red, Material brass)
        {
            var go = new GameObject(name);
            Part(go.transform, PrimitiveType.Cylinder, "Hull", new Vector3(0f, 0.008f, 0f), new Vector3(0.019f, 0.026f, 0.019f), red);
            Part(go.transform, PrimitiveType.Cylinder, "Base", new Vector3(0f, -0.026f, 0f), new Vector3(0.0205f, 0.008f, 0.0205f), brass);
            return Save(go, name);
        }

        static void Part(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material m, Quaternion? rot = null)
        {
            var g = GameObject.CreatePrimitive(type);
            g.name = name;
            Object.DestroyImmediate(g.GetComponent<Collider>());
            g.transform.SetParent(parent, false);
            g.transform.localPosition = pos;
            g.transform.localRotation = rot ?? Quaternion.identity;
            g.transform.localScale = scale;
            g.GetComponent<Renderer>().sharedMaterial = m;
        }

        static GameObject Save(GameObject go, string name)
        {
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{Dir}/{name}.prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }

        // 총 프리팹의 탄창 부품을 WeaponModel.magazine 에 (이름 후보 순서대로)
        static string LinkMagazine(WeaponData d, params string[] names)
        {
            if (d == null || d.modelPrefab == null) return "";
            string path = AssetDatabase.GetAssetPath(d.modelPrefab);
            GameObject root = PrefabUtility.LoadPrefabContents(path);
            try
            {
                var wm = root.GetComponent<WeaponModel>();
                if (wm == null) return "";
                Transform hit = null;
                foreach (string n in names)
                {
                    hit = root.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == n);
                    if (hit != null) break;
                }
                if (hit == null) return "";
                if (wm.magazine != hit.gameObject)
                {
                    wm.magazine = hit.gameObject;
                    PrefabUtility.SaveAsPrefabAsset(root, path);
                }
                return $"{d.name}={hit.name} ";
            }
            finally { PrefabUtility.UnloadPrefabContents(root); }
        }

        // 진단: invoke L4D.EditorTools.ReloadPropFactory.Probe "프리팹경로,이름일부"
        public static string Probe(string arg)
        {
            string[] p = arg.Split(',');
            var go = AssetDatabase.LoadAssetAtPath<GameObject>(p[0].Trim());
            if (go == null) return "no prefab";
            var sb = new StringBuilder();
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
            {
                if (p.Length > 1 && t.name.IndexOf(p[1].Trim(), System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                var comps = t.GetComponents<Component>().Where(c => !(c is Transform)).Select(c => c.GetType().Name);
                Renderer r = t.GetComponent<Renderer>();
                sb.Append($"[{Path(t, go.transform)} active={t.gameObject.activeSelf} {string.Join(",", comps)}{(r != null ? $" bounds={r.bounds.size:F3}" : "")}] ");
            }
            return sb.ToString();
        }

        static string Path(Transform t, Transform root)
        {
            string s = t.name;
            for (Transform p = t.parent; p != null && p != root; p = p.parent) s = p.name + "/" + s;
            return s;
        }
    }
}

