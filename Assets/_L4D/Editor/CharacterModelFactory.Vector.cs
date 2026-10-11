using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 벡터 = KRISS Vector .45 (NanaHASHI_3D, 부품별 FBX + URP Lit 머티리얼). 새 무기 "벡터"(주무기, 기관단총 계열)의 모델.
    public static partial class CharacterModelFactory
    {
        const string VectorPrefab = "Assets/NanaHASHI_3D/Art/3D/Prop/Vector45/Prefab/Kriss_Vector45.prefab";
        public const string VectorMag = "Kriss_Glock_Magazine_low";

        public static GameObject LoadOrBuildVector(Material flashMat)
        {
            var p = AssetDatabase.LoadAssetAtPath<GameObject>($"{Dir}/KrissVector_SMG.prefab");
            return p != null ? p : BuildVector(flashMat);
        }

        // 원본 축이 이미 무기 규약(+Z 총구, +Y 위)이라 돌리지 않고 옮기기만: 원점 = 개머리 끝, y 0 = 총열(약실 Pivot Muzzle 높이 0.023).
        // 소음기는 그대로 (총구 = 소음기 앞), 수직 손잡이(ShiftGrip)는 뺀다 — 왼손은 다른 긴 총처럼 총열 덮개 밑을 받친다 (팔 클립 규칙 그대로)
        public static GameObject BuildVector(Material flashMat)
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(VectorPrefab);
            if (src == null) return null;
            var rootGo = new GameObject("KrissVector_SMG");
            var holder = new GameObject("Model").transform;
            holder.SetParent(rootGo.transform, false);
            GameObject gun = Object.Instantiate(src, holder);
            gun.name = "Kriss_Vector45";
            gun.transform.localPosition = Vector3.zero;
            gun.transform.localRotation = Quaternion.identity;
            StripComponents(rootGo, keepRootAnimator: false, keepConstraints: false);
            foreach (Transform t in gun.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Kriss_FS_ShiftGrip").ToArray()) Object.DestroyImmediate(t.gameObject);

            const float boreY = 0.023f;
            float stockZ = 0f, muzzleZ = 0f;
            foreach (Renderer r in gun.GetComponentsInChildren<Renderer>(true))
            {
                stockZ = Mathf.Min(stockZ, r.bounds.min.z);
                if (r.name.Contains("Suppressor")) muzzleZ = Mathf.Max(muzzleZ, r.bounds.max.z);
            }
            if (muzzleZ <= 0f) muzzleZ = 0.26f; // 소음기가 없으면 총열 끝 (Pivot Muzzle)
            holder.localPosition = new Vector3(0f, -boreY, -stockZ);
            Vector3 G(Vector3 orig) => orig + holder.localPosition;
            // 오른손 = 방아쇠 뒤 손잡이 가운데, 왼손 = 총열 덮개 밑 (원본 좌표)
            WeaponModel m = Rig(rootGo, G(new Vector3(0f, boreY, muzzleZ + 0.004f)), G(new Vector3(0f, -0.035f, -0.005f)), G(new Vector3(0f, -0.02f, 0.235f)), flashMat);
            Transform mag = gun.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "Pivot Magazine");
            if (mag != null) m.magazine = mag.gameObject;
            return SaveGun(rootGo, "KrissVector_SMG");
        }

        // invoke L4D.EditorTools.CharacterModelFactory.BuildVectorNow — 프리팹만 다시
        public static string BuildVectorNow()
        {
            GameObject p = BuildVector(AssetDatabase.LoadAssetAtPath<Material>(MaterialDir + "/MuzzleFlash.mat"));
            if (p == null) return "Vector 원본 없음: " + VectorPrefab;
            var m = p.GetComponent<WeaponModel>();
            return $"KrissVector_SMG muzzle={m.muzzle.localPosition:F3} gripR={m.gripRight.localPosition:F3} gripL={m.gripLeft.localPosition:F3} mag={(m.magazine != null ? m.magazine.name : "-")}";
        }

        // 진단: 원본 프리팹의 렌더러별 (루트 기준) 바운즈·정점 수·부모 경로
        // invoke L4D.EditorTools.CharacterModelFactory.ProbeVector
        public static string ProbeVector()
        {
            var src = AssetDatabase.LoadAssetAtPath<GameObject>(VectorPrefab);
            if (src == null) return "no prefab";
            GameObject inst = Object.Instantiate(src);
            inst.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var sb = new StringBuilder($"root scale={inst.transform.localScale} | ");
            foreach (Renderer r in inst.GetComponentsInChildren<Renderer>(true))
            {
                Mesh mesh = r is SkinnedMeshRenderer sm ? sm.sharedMesh : r.GetComponent<MeshFilter>() != null ? r.GetComponent<MeshFilter>().sharedMesh : null;
                Bounds b = r.bounds;
                string path = r.transform.name;
                for (Transform t = r.transform.parent; t != null && t != inst.transform; t = t.parent) path = t.name + "/" + path;
                sb.Append($"[{path} {(r.gameObject.activeInHierarchy ? "on" : "off")} {r.GetType().Name} v={(mesh != null ? mesh.vertexCount : 0)} min={b.min:F3} max={b.max:F3} mat={(r.sharedMaterial != null ? r.sharedMaterial.shader.name : "-")}] ");
            }
            foreach (Transform t in inst.GetComponentsInChildren<Transform>(true).Where(t => t.GetComponent<Renderer>() == null && t != inst.transform))
                sb.Append($"({t.name} {t.position:F3})");
            Object.DestroyImmediate(inst);
            return sb.ToString();
        }
    }
}
