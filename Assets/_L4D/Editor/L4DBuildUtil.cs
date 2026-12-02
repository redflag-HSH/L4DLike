using System.IO;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 빌더 공용 헬퍼: 폴더, 머티리얼, 프리미티브, 레이어 설정
    public static class L4DBuildUtil
    {
        public const string Root = "Assets/_L4D";
        public const string Generated = Root + "/Generated";
        public const string MaterialDir = Generated + "/Materials";
        public const string PrefabDir = Generated + "/Prefabs";
        public const string DataDir = Generated + "/Data";
        public const string SceneDir = Root + "/Scenes";

        public static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = Path.GetDirectoryName(path).Replace('\\', '/');
            EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
        }

        public static Material Mat(string name, Color color, float smoothness = 0.15f, float metallic = 0f, Color? emission = null)
        {
            EnsureFolder(MaterialDir);
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", metallic);
            if (emission.HasValue)
            {
                mat.EnableKeyword("_EMISSION");
                mat.SetColor("_EmissionColor", emission.Value);
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            EditorUtility.SetDirty(mat);
            EnvTextures.Style(mat); // 레벨 머티리얼이면 질감 텍스처 + 3면 투영 셰이더
            return mat;
        }

        // 반투명/무광 이펙트용 (Unlit)
        public static Material UnlitMat(string name, Color color, bool transparent)
        {
            EnsureFolder(MaterialDir);
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", color);
            if (transparent)
            {
                mat.SetFloat("_Surface", 1f);
                mat.SetFloat("_Blend", 0f);
                mat.SetOverrideTag("RenderType", "Transparent");
                mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                mat.SetInt("_ZWrite", 0);
                mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 콜라이더가 있는 박스 (레벨 지오메트리)
        public static GameObject Box(Transform parent, string name, Vector3 center, Vector3 size, Material mat, float yaw = 0f, float pitch = 0f)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = center;
            go.transform.localRotation = Quaternion.Euler(pitch, yaw, 0f);
            go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = mat;
            go.isStatic = true;
            EnvMeshes.Style(go, PrimitiveType.Cube, name, mat); // 씬 빌드 중이면 이름·크기에 맞는 절차 메시로 (콜라이더는 그대로)
            return go;
        }

        // 콜라이더 없는 장식/캐릭터 파츠
        public static GameObject Part(Transform parent, PrimitiveType type, string name, Vector3 localPos, Vector3 localScale, Material mat, Quaternion? localRot = null)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot ?? Quaternion.identity;
            go.transform.localScale = localScale;
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            EnvMeshes.Style(go, type, name, mat);
            return go;
        }

        public static Transform Empty(Transform parent, string name, Vector3 localPos)
        {
            var t = new GameObject(name).transform;
            t.SetParent(parent, false);
            t.localPosition = localPos;
            return t;
        }

        public static void SetLayerRecursive(GameObject go, int layer)
        {
            go.layer = layer;
            foreach (Transform c in go.transform) SetLayerRecursive(c.gameObject, layer);
        }

        public static void SetupLayers()
        {
            var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
            SerializedProperty layers = tagManager.FindProperty("layers");
            SetLayer(layers, Layers.Survivor, "Survivor");
            SetLayer(layers, Layers.Infected, "Infected");
            SetLayer(layers, Layers.Debris, "Debris");
            SetLayer(layers, Layers.Interactable, "Interactable");
            tagManager.ApplyModifiedProperties();

            // 시체/파편은 캐릭터를 막지 않는다. 상호작용 트리거는 환경과만.
            Physics.IgnoreLayerCollision(Layers.Debris, Layers.Survivor, true);
            Physics.IgnoreLayerCollision(Layers.Debris, Layers.Infected, true);
            Physics.IgnoreLayerCollision(Layers.Debris, Layers.Debris, false);
            Physics.IgnoreLayerCollision(Layers.Interactable, Layers.Infected, true);
            // 좀비 무리가 CharacterController 를 밀어내거나 발판이 되지 않게 (바디블록은 SurvivorMotor 가 처리)
            Physics.IgnoreLayerCollision(Layers.Survivor, Layers.Infected, true);
            Physics.IgnoreLayerCollision(Layers.Interactable, Layers.Debris, true);
        }

        static void SetLayer(SerializedProperty layers, int index, string name)
        {
            SerializedProperty p = layers.GetArrayElementAtIndex(index);
            if (p.stringValue != name) p.stringValue = name;
        }
    }
}
