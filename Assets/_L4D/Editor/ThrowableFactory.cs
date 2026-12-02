using System.IO;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 투척물 (ThrowableType): 모델(프리미티브) · 던진 투사체 네트워크 프리팹 · 연막/불꽃 파티클 머티리얼.
    //   모델 하나를 세 곳에 쓴다: 투사체 프리팹(종류별 자식) · 생존자 손 모델(SurvivorFactory) · 줍기 자리(L4DSceneBuilder.Throwable)
    //   모델 규약: 원점 = 물체 가운데, +Y = 위(병 주둥이·핀 쪽)
    public static class ThrowableFactory
    {
        const string TextureDir = Generated + "/Textures";

        // NetBuildUtil.BuildAll 이 부른다 (생존자 프리팹보다 먼저 — 손 모델 머티리얼)
        public static void BuildAll(GameDatabase db)
        {
            BuildFxMaterials(db);
            db.throwable = BuildProjectile();
            EditorUtility.SetDirty(db);
        }

        [MenuItem("L4DLike/Build Throwables (투척물)")]
        public static void BuildMenu()
        {
            GameDatabase db = AssetDatabase.LoadAssetAtPath<GameDatabase>(Root + "/Resources/L4DDatabase.asset");
            if (db == null) return;
            BuildAll(db);
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] 투척물 프리팹·머티리얼 갱신 (생존자 손 모델은 씬 빌드/Build Character Models 때)");
        }

        // ---------------- 모델 ----------------

        static Material M(string name, Color c, float smooth = 0.3f, float metal = 0f, Color? emission = null) => Mat(name, c, smooth, metal, emission);

        public static GameObject BuildModel(ThrowableType t, Transform parent)
        {
            var root = new GameObject($"Throwable_{t}").transform;
            root.SetParent(parent, false);
            Material metal = M("Throwable_Metal", new Color(0.36f, 0.36f, 0.37f), 0.55f, 0.8f);
            switch (t)
            {
                case ThrowableType.Frag:
                {
                    Material body = M("Throwable_Frag", Throwables.Tint(t), 0.25f, 0.2f);
                    Part(root, PrimitiveType.Sphere, "Body", Vector3.zero, new Vector3(0.062f, 0.075f, 0.062f), body);
                    Part(root, PrimitiveType.Cylinder, "Fuse", new Vector3(0f, 0.044f, 0f), new Vector3(0.026f, 0.012f, 0.026f), metal);
                    Part(root, PrimitiveType.Cube, "Spoon", new Vector3(0.018f, 0.02f, 0f), new Vector3(0.008f, 0.06f, 0.016f), metal, Quaternion.Euler(0f, 0f, -12f));
                    Part(root, PrimitiveType.Cylinder, "Ring", new Vector3(-0.018f, 0.052f, 0f), new Vector3(0.022f, 0.002f, 0.022f), metal, Quaternion.Euler(0f, 0f, 90f));
                    break;
                }
                case ThrowableType.Smoke:
                {
                    Material body = M("Throwable_Smoke", Throwables.Tint(t), 0.3f, 0.3f);
                    Material band = M("Throwable_SmokeBand", new Color(0.92f, 0.92f, 0.9f), 0.3f);
                    Part(root, PrimitiveType.Cylinder, "Can", Vector3.zero, new Vector3(0.062f, 0.062f, 0.062f), body);
                    Part(root, PrimitiveType.Cylinder, "Band", new Vector3(0f, 0.025f, 0f), new Vector3(0.064f, 0.008f, 0.064f), band);
                    Part(root, PrimitiveType.Cylinder, "Fuse", new Vector3(0f, 0.068f, 0f), new Vector3(0.024f, 0.008f, 0.024f), metal);
                    Part(root, PrimitiveType.Cube, "Spoon", new Vector3(0.022f, 0.045f, 0f), new Vector3(0.008f, 0.05f, 0.016f), metal, Quaternion.Euler(0f, 0f, -8f));
                    break;
                }
                case ThrowableType.Molotov:
                {
                    Material glass = M("Throwable_Bottle", new Color(0.42f, 0.24f, 0.08f), 0.85f, 0f);
                    Material rag = M("Throwable_Rag", new Color(0.82f, 0.78f, 0.68f), 0.1f);
                    Material flame = M("Throwable_RagFlame", new Color(1f, 0.55f, 0.15f), 0.5f, 0f, new Color(3f, 1.2f, 0.2f));
                    Part(root, PrimitiveType.Cylinder, "Bottle", new Vector3(0f, -0.02f, 0f), new Vector3(0.07f, 0.07f, 0.07f), glass);
                    Part(root, PrimitiveType.Cylinder, "Neck", new Vector3(0f, 0.075f, 0f), new Vector3(0.028f, 0.03f, 0.028f), glass);
                    Part(root, PrimitiveType.Cube, "Rag", new Vector3(0f, 0.115f, 0f), new Vector3(0.03f, 0.05f, 0.022f), rag, Quaternion.Euler(0f, 0f, 14f));
                    Part(root, PrimitiveType.Sphere, "RagFlame", new Vector3(0.004f, 0.15f, 0f), new Vector3(0.03f, 0.045f, 0.03f), flame)
                        .GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    break;
                }
                case ThrowableType.PipeBomb:
                {
                    Material pipe = M("Throwable_Pipe", Throwables.Tint(t), 0.5f, 0.75f);
                    Material tape = M("Throwable_Tape", new Color(0.55f, 0.56f, 0.6f), 0.4f, 0.1f);
                    Material wire = M("Throwable_Wire", new Color(0.75f, 0.12f, 0.1f), 0.3f);
                    Part(root, PrimitiveType.Cylinder, "Pipe", Vector3.zero, new Vector3(0.045f, 0.09f, 0.045f), pipe);
                    Part(root, PrimitiveType.Cylinder, "CapTop", new Vector3(0f, 0.092f, 0f), new Vector3(0.054f, 0.01f, 0.054f), pipe);
                    Part(root, PrimitiveType.Cylinder, "CapBottom", new Vector3(0f, -0.092f, 0f), new Vector3(0.054f, 0.01f, 0.054f), pipe);
                    Part(root, PrimitiveType.Cylinder, "Tape", new Vector3(0f, 0.01f, 0f), new Vector3(0.05f, 0.03f, 0.05f), tape);
                    Part(root, PrimitiveType.Cube, "Box", new Vector3(0f, 0.01f, 0.03f), new Vector3(0.034f, 0.045f, 0.018f), tape);
                    Part(root, PrimitiveType.Cube, "Wire", new Vector3(0.012f, 0.06f, 0.024f), new Vector3(0.004f, 0.06f, 0.004f), wire, Quaternion.Euler(14f, 0f, 0f));
                    break;
                }
                case ThrowableType.Bile:
                {
                    Material jar = M("Throwable_BileJar", Throwables.Tint(t), 0.8f, 0f);
                    Material lid = M("Throwable_BileLid", new Color(0.3f, 0.28f, 0.25f), 0.3f, 0.5f);
                    Part(root, PrimitiveType.Cylinder, "Jar", Vector3.zero, new Vector3(0.075f, 0.06f, 0.075f), jar);
                    Part(root, PrimitiveType.Cylinder, "Lid", new Vector3(0f, 0.065f, 0f), new Vector3(0.062f, 0.008f, 0.062f), lid);
                    Part(root, PrimitiveType.Cube, "Strap", new Vector3(0f, 0.03f, 0.036f), new Vector3(0.05f, 0.012f, 0.006f), lid);
                    break;
                }
                case ThrowableType.Grenade40:
                {
                    // 40mm 유탄 (거치 자동 유탄발사기): 투사체는 회전 없이 날아가는 방향(+Z)을 본다 — 황동 몸통 + 국방색 탄두 + 흰 연기 꼬리
                    Material brass = M("Throwable_40mmBrass", new Color(0.62f, 0.48f, 0.2f), 0.6f, 0.85f);
                    Material nose = M("Throwable_40mmNose", Throwables.Tint(t), 0.35f, 0.3f);
                    Quaternion along = Quaternion.Euler(90f, 0f, 0f);
                    Part(root, PrimitiveType.Cylinder, "Case", new Vector3(0f, 0f, -0.02f), new Vector3(0.042f, 0.022f, 0.042f), brass, along);
                    Part(root, PrimitiveType.Cylinder, "Body", new Vector3(0f, 0f, 0.03f), new Vector3(0.04f, 0.025f, 0.04f), nose, along);
                    Part(root, PrimitiveType.Sphere, "Nose", new Vector3(0f, 0f, 0.055f), new Vector3(0.04f, 0.04f, 0.04f), nose);
                    break;
                }
            }
            return root.gameObject;
        }

        // ---------------- 투사체 ----------------

        static GameObject BuildProjectile()
        {
            var go = new GameObject("Throwable") { layer = Layers.Debris };
            var col = go.AddComponent<SphereCollider>();
            col.radius = 0.055f;
            col.sharedMaterial = BounceMaterial();
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.45f;
            rb.linearDamping = 0.05f;
            rb.angularDamping = 0.6f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.Interpolate;
            var p = go.AddComponent<ThrowableProjectile>();
            p.models = new GameObject[Throwables.Count];
            for (int i = 1; i < Throwables.Count; i++)
            {
                GameObject m = BuildModel((ThrowableType)i, go.transform);
                m.SetActive(false);
                p.models[i] = m;
                if ((ThrowableType)i == ThrowableType.Grenade40)
                {
                    // 유탄 꼬리 연기 (모델이 켜진 동안만 — 터지면 모델과 함께 꺼짐)
                    var trail = m.AddComponent<TrailRenderer>();
                    trail.time = 0.3f;
                    trail.startWidth = 0.07f;
                    trail.endWidth = 0.01f;
                    trail.minVertexDistance = 0.3f;
                    trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    trail.sharedMaterial = UnlitMat("Throwable_40mmTrail", new Color(0.85f, 0.83f, 0.78f, 0.35f), true);
                    trail.colorGradient = new Gradient
                    {
                        colorKeys = new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                        alphaKeys = new[] { new GradientAlphaKey(0.8f, 0f), new GradientAlphaKey(0f, 1f) },
                    };
                }
                if ((ThrowableType)i == ThrowableType.PipeBomb)
                {
                    // 깜빡이: 빨간 점 + 점광원 (ThrowableProjectile 이 박자에 맞춰 켜고 끈다)
                    GameObject led = Part(m.transform, PrimitiveType.Sphere, "Led", new Vector3(0f, 0.035f, 0.04f), Vector3.one * 0.012f,
                        M("Throwable_Led", new Color(1f, 0.1f, 0.05f), 0.5f, 0f, new Color(6f, 0.3f, 0.2f)));
                    var lr = led.GetComponent<Renderer>();
                    lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    lr.enabled = false;
                    p.blinkRenderer = lr;
                    var lg = new GameObject("BlinkLight");
                    lg.transform.SetParent(m.transform, false);
                    lg.transform.localPosition = new Vector3(0f, 0.04f, 0.06f);
                    var light = lg.AddComponent<Light>();
                    light.type = LightType.Point;
                    light.color = new Color(1f, 0.15f, 0.1f);
                    light.range = 3f;
                    light.intensity = 2.5f;
                    light.shadows = LightShadows.None;
                    light.enabled = false;
                    p.blinkLight = light;
                }
            }
            SetLayerRecursive(go, Layers.Debris);
            NetBuildUtil.AddNetworkObject(go);
            NetBuildUtil.AddNetworkTransform(go, ownerAuthority: false, fullRotation: true);
            return NetBuildUtil.Save(go, "Throwable");
        }

        static PhysicsMaterial BounceMaterial()
        {
            string path = $"{MaterialDir}/Throwable_Bounce.physicMaterial";
            var pm = AssetDatabase.LoadAssetAtPath<PhysicsMaterial>(path);
            if (pm == null)
            {
                EnsureFolder(MaterialDir);
                pm = new PhysicsMaterial("Throwable_Bounce");
                AssetDatabase.CreateAsset(pm, path);
            }
            pm.bounciness = 0.32f;
            pm.dynamicFriction = 0.55f;
            pm.staticFriction = 0.6f;
            pm.bounceCombine = PhysicsMaterialCombine.Average;
            pm.frictionCombine = PhysicsMaterialCombine.Average;
            EditorUtility.SetDirty(pm);
            return pm;
        }

        // ---------------- 파티클 머티리얼 ----------------

        static void BuildFxMaterials(GameDatabase db)
        {
            EnsureFolder(TextureDir);
            EnsureFolder(MaterialDir);

            // 연막 뭉게 텍스처 (HD2Like SmokeTextureUtility 와 같은 방식: 중심 몸통 + 엇갈린 혹 5개 + 잔결 잡음, 가장자리는 반드시 0)
            string puffPath = TextureDir + "/SmokePuff.png";
            if (!File.Exists(puffPath))
            {
                File.WriteAllBytes(puffPath, SmokePuff(128).EncodeToPNG());
                AssetDatabase.ImportAsset(puffPath);
                var imp = (TextureImporter)AssetImporter.GetAtPath(puffPath);
                imp.alphaIsTransparency = true;
                imp.wrapMode = TextureWrapMode.Clamp;
                imp.mipmapEnabled = true;
                imp.sRGBTexture = false;
                imp.SaveAndReimport();
            }
            var puff = AssetDatabase.LoadAssetAtPath<Texture2D>(puffPath);

            Shader smokeShader = AssetDatabase.LoadAssetAtPath<Shader>(Root + "/Shaders/SmokeParticle.shader");
            string smokePath = $"{MaterialDir}/FX_Smoke.mat";
            var smoke = AssetDatabase.LoadAssetAtPath<Material>(smokePath);
            if (smoke == null)
            {
                smoke = new Material(smokeShader);
                AssetDatabase.CreateAsset(smoke, smokePath);
            }
            smoke.shader = smokeShader;
            smoke.SetTexture("_MainTex", puff);
            smoke.SetColor("_BaseColor", Color.white);
            smoke.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(smoke);
            db.smokeMaterial = smoke;

            // 불꽃: 가산 (부드러운 점 텍스처 = WeaponFactory 의 SoftDot)
            var softDot = AssetDatabase.LoadAssetAtPath<Texture2D>(TextureDir + "/SoftDot.png");
            string flamePath = $"{MaterialDir}/FX_Flame.mat";
            var flame = AssetDatabase.LoadAssetAtPath<Material>(flamePath);
            if (flame == null)
            {
                flame = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(flame, flamePath);
            }
            flame.SetTexture("_BaseMap", softDot);
            flame.SetColor("_BaseColor", Color.white);
            flame.SetFloat("_Surface", 1f);
            flame.SetFloat("_Blend", 2f); // Additive
            flame.SetOverrideTag("RenderType", "Transparent");
            flame.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            flame.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            flame.SetInt("_ZWrite", 0);
            flame.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            flame.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(flame);
            db.flameMaterial = flame;
        }

        static Texture2D SmokePuff(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false, true);
            Vector2 center = new Vector2(size - 1, size - 1) * 0.5f;
            float maxDist = size * 0.5f;
            var rng = new System.Random(12345);
            const int lobes = 5;
            var lc = new Vector2[lobes];
            var lr = new float[lobes];
            for (int i = 0; i < lobes; i++)
            {
                float a = (float)(rng.NextDouble() * Mathf.PI * 2);
                float off = (float)rng.NextDouble() * maxDist * 0.4f;
                lc[i] = center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * off;
                lr[i] = maxDist * Mathf.Lerp(0.4f, 0.7f, (float)rng.NextDouble());
            }
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                var p = new Vector2(x, y);
                float shape = Soft(p, center, maxDist * 0.7f);
                for (int i = 0; i < lobes; i++) shape = Mathf.Max(shape, Soft(p, lc[i], lr[i]));
                shape *= Soft(p, center, maxDist);
                float noise = Mathf.PerlinNoise(x * 0.12f + 7.3f, y * 0.12f + 4.1f);
                float a = Mathf.Pow(Mathf.Clamp01(shape * Mathf.Lerp(0.75f, 1f, noise)), 1.3f);
                px[y * size + x] = new Color(1f, 1f, 1f, a);
            }
            tex.SetPixels32(px);
            tex.Apply(false);
            return tex;
        }

        static float Soft(Vector2 p, Vector2 c, float r) => Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(Vector2.Distance(p, c) / r));
    }
}
