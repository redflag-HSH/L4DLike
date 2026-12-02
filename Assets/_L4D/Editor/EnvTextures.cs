using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 레벨 환경 텍스처: 타일링 디테일(rgb = 밝기·색 변화, 0.5 = 그대로 / a = 무늬 자리) + 노멀맵을 코드로 만들고,
    // 이름표(Table)에 있는 레벨 머티리얼을 L4D/EnvTriplanar(위치로 3면 투영)로 연결한다.
    // 바탕색·매끈함·금속성은 빌더가 정한 값 그대로 — 텍스처는 그 위에 질감만 얹는다(미니맵 굽기 등 _BaseColor 를 읽는 코드 불변).
    public static class EnvTextures
    {
        public const string ShaderName = "L4D/EnvTriplanar";
        const string LitName = "Universal Render Pipeline/Lit";
        const string Dir = Generated + "/Textures/Env";
        const int N = 512;

        public enum Kind { Concrete, Asphalt, Brick, Plaster, Metal, Sheet, Wood, Tile, Fabric, Rock, Dirt, Foliage, Bark, Shingle, Stone }

        struct Spec
        {
            public Kind kind;
            public float meters, bump, detail, patternSmooth, macro;
            public Color pattern; // a = 세기
        }

        // 텍스처 한 장이 덮는 길이(m) — 무늬를 그 크기로 그렸다 (벽돌 25cm, 판자 17cm …)
        static readonly float[] KindMeters = { 4f, 3f, 2f, 3f, 2f, 2f, 2f, 2f, 1f, 4f, 3f, 1.5f, 1f, 2f, 3f };
        // 높이 → 노멀 세기 (높이 1 이 몇 텍셀 높이인가)
        static readonly float[] KindSlope = { 3f, 4f, 6f, 3f, 2.5f, 8f, 5f, 6f, 3f, 7f, 5f, 5f, 7f, 7f, 7f };

        static Spec S(Kind k, Color pattern, float strength, float bump = 1f, float detail = 1f, float patternSmooth = 0.5f, float meters = 0f, float macro = 0.6f) => new Spec
        {
            kind = k, meters = meters > 0f ? meters : KindMeters[(int)k], bump = bump, detail = detail, patternSmooth = patternSmooth, macro = macro,
            pattern = new Color(pattern.r, pattern.g, pattern.b, strength),
        };

        static readonly Color Grime = new Color(0.16f, 0.15f, 0.13f), Rust = new Color(0.33f, 0.17f, 0.08f), RustDark = new Color(0.2f, 0.1f, 0.05f),
            Mortar = new Color(0.56f, 0.54f, 0.5f), Gap = new Color(0.09f, 0.065f, 0.045f), Grout = new Color(0.3f, 0.3f, 0.29f), Damp = new Color(0.2f, 0.17f, 0.13f);

        // 머티리얼 이름 → 질감. 여기 없는 머티리얼(유리·발광·차 유리·표시선 등)은 URP Lit 그대로
        static readonly Dictionary<string, Spec> Table = new Dictionary<string, Spec>
        {
            // 콘크리트·회벽
            ["C_Concrete"] = S(Kind.Concrete, Grime, 0.6f), ["Concrete"] = S(Kind.Concrete, Grime, 0.5f), ["Wall"] = S(Kind.Concrete, Grime, 0.6f),
            ["C_Floor"] = S(Kind.Concrete, Grime, 0.6f, 0.8f), ["F_Slab"] = S(Kind.Concrete, Grime, 0.6f),
            ["C_Beige"] = S(Kind.Plaster, Grime, 0.55f), ["C_DarkWall"] = S(Kind.Plaster, new Color(0.08f, 0.08f, 0.08f), 0.55f), ["Building"] = S(Kind.Plaster, Grime, 0.5f),
            ["C_SaferoomWall"] = S(Kind.Plaster, Grime, 0.35f, 0.8f), ["F_Plaster"] = S(Kind.Plaster, Grime, 0.5f), ["F3_Adobe"] = S(Kind.Plaster, new Color(0.4f, 0.3f, 0.2f), 0.5f, 1.3f),
            // 바닥
            ["C_Asphalt"] = S(Kind.Asphalt, new Color(0.05f, 0.05f, 0.055f), 0.8f), ["Asphalt"] = S(Kind.Asphalt, new Color(0.07f, 0.07f, 0.075f), 0.8f),
            ["C_Roof"] = S(Kind.Asphalt, new Color(0.07f, 0.07f, 0.07f), 0.6f, 1f, 1f, 0.5f, 2f),
            ["C_Sidewalk"] = S(Kind.Tile, new Color(0.2f, 0.2f, 0.19f), 0.85f, 0.8f, 1f, 0.6f, 3f),
            ["C_Tile"] = S(Kind.Tile, Grout, 0.9f, 0.7f, 1f, 0.3f), ["C_TileDark"] = S(Kind.Tile, new Color(0.1f, 0.1f, 0.1f), 0.9f, 0.7f, 1f, 0.3f),
            ["C_Marble"] = S(Kind.Tile, new Color(0.4f, 0.39f, 0.36f), 0.8f, 0.5f, 0.8f, 0.6f, 4f),
            ["L_Dirt"] = S(Kind.Dirt, Damp, 0.7f), ["L_Gravel"] = S(Kind.Dirt, Damp, 0.5f, 1.4f, 1f, 0.5f, 2f), ["C_Sand"] = S(Kind.Dirt, new Color(0.36f, 0.3f, 0.2f), 0.6f, 0.7f),
            // 흐르는 선로 바닥 (챕터 6): 타일이 이어지는 자리에서 큰 얼룩이 끊기지 않게 큰 얼룩 변화는 끈다
            ["T_Ground"] = S(Kind.Dirt, Damp, 0.6f, 1f, 1f, 0.5f, 3f, 0f), ["T_Ballast"] = S(Kind.Dirt, new Color(0.22f, 0.21f, 0.2f), 0.4f, 1.6f, 1f, 0.5f, 1.5f, 0f),
            // 벽돌·돌
            ["C_Brick"] = S(Kind.Brick, Mortar, 1f), ["F_Stone"] = S(Kind.Stone, new Color(0.5f, 0.48f, 0.44f), 0.9f),
            ["F_Rock"] = S(Kind.Rock, Grime, 0.6f), ["F2_Rock"] = S(Kind.Rock, Grime, 0.6f), ["F3_Rock"] = S(Kind.Rock, new Color(0.3f, 0.17f, 0.1f), 0.6f),
            ["C_Rubble"] = S(Kind.Rock, Grime, 0.6f, 1f, 1f, 0.5f, 2f),
            // 금속
            ["C_Metal"] = S(Kind.Metal, Rust, 0.45f), ["Metal"] = S(Kind.Metal, Rust, 0.4f), ["F_Steel"] = S(Kind.Metal, Rust, 0.45f), ["C_Pole"] = S(Kind.Metal, Rust, 0.35f),
            ["C_Guardrail"] = S(Kind.Metal, Rust, 0.4f), ["C_Rail"] = S(Kind.Metal, Rust, 0.75f), ["C_Rust"] = S(Kind.Metal, RustDark, 0.95f, 1.5f),
            ["C_Dumpster"] = S(Kind.Metal, Rust, 0.6f), ["C_Barrel"] = S(Kind.Metal, Rust, 0.55f), ["C_Shelf"] = S(Kind.Metal, Rust, 0.25f, 0.6f),
            ["C_Train"] = S(Kind.Metal, Grime, 0.4f, 0.6f), ["C_Hull"] = S(Kind.Metal, Rust, 0.5f), ["C_SaferoomDoor"] = S(Kind.Metal, RustDark, 0.3f, 0.7f),
            ["C_ContainerRed"] = S(Kind.Metal, Rust, 0.55f), ["C_ContainerBlue"] = S(Kind.Metal, Rust, 0.55f), ["C_ContainerGreen"] = S(Kind.Metal, Rust, 0.55f),
            ["C_ContainerOrange"] = S(Kind.Metal, Rust, 0.55f),
            ["F_GenYellow"] = S(Kind.Metal, Rust, 0.4f), ["F3_PipeYellow"] = S(Kind.Metal, Rust, 0.45f), ["F3_TankWhite"] = S(Kind.Metal, Rust, 0.5f),
            ["F_Heli"] = S(Kind.Metal, Grime, 0.25f, 0.5f), ["F_Olive"] = S(Kind.Metal, Grime, 0.35f, 0.6f), ["L_Olive"] = S(Kind.Metal, Grime, 0.35f, 0.6f),
            ["L_OliveDark"] = S(Kind.Metal, Grime, 0.35f, 0.6f), ["L_HescoFrame"] = S(Kind.Metal, Rust, 0.4f),
            ["C_CarGray"] = S(Kind.Metal, Rust, 0.3f, 0.35f, 0.7f), ["CarBlue"] = S(Kind.Metal, Rust, 0.3f, 0.35f, 0.7f), ["CarRed"] = S(Kind.Metal, Rust, 0.3f, 0.35f, 0.7f),
            ["C_Shutter"] = S(Kind.Sheet, Rust, 0.5f), ["F3_SheetMetal"] = S(Kind.Sheet, Rust, 0.6f), ["F2_RoofGreen"] = S(Kind.Sheet, Rust, 0.4f),
            // 나무
            ["F_Wood"] = S(Kind.Wood, Gap, 0.9f), ["F2_Timber"] = S(Kind.Wood, Gap, 0.9f), ["C_Crate"] = S(Kind.Wood, Gap, 0.9f), ["Crate"] = S(Kind.Wood, Gap, 0.9f),
            ["C_Pallet"] = S(Kind.Wood, Gap, 0.9f), ["Table"] = S(Kind.Wood, Gap, 0.8f, 0.8f), ["L_Plywood"] = S(Kind.Wood, Gap, 0.5f, 0.7f, 1f, 0.5f, 3f),
            ["F_BarnRed"] = S(Kind.Wood, new Color(0.1f, 0.03f, 0.025f), 0.85f), ["F_WhitePaint"] = S(Kind.Wood, new Color(0.25f, 0.24f, 0.22f), 0.75f, 0.8f, 0.8f),
            ["BR_SupplyCrate"] = S(Kind.Wood, new Color(0.07f, 0.08f, 0.05f), 0.85f),
            ["F_Trunk"] = S(Kind.Bark, Gap, 0.8f), ["F2_Trunk"] = S(Kind.Bark, Gap, 0.8f), ["F2_Log"] = S(Kind.Bark, Gap, 0.8f), ["F3_DeadWood"] = S(Kind.Bark, new Color(0.15f, 0.13f, 0.1f), 0.7f),
            ["F_Hay"] = S(Kind.Bark, new Color(0.3f, 0.24f, 0.1f), 0.6f, 0.8f, 1f, 0.5f, 0.6f),
            // 지붕
            ["F_RoofTile"] = S(Kind.Shingle, new Color(0.1f, 0.045f, 0.035f), 0.8f), ["F_RoofDark"] = S(Kind.Shingle, new Color(0.05f, 0.05f, 0.06f), 0.8f),
            // 천
            ["L_Canvas"] = S(Kind.Fabric, Damp, 0.5f), ["L_CanvasDark"] = S(Kind.Fabric, new Color(0.08f, 0.08f, 0.06f), 0.5f), ["F_Sandbag"] = S(Kind.Fabric, Damp, 0.6f),
            ["L_Hesco"] = S(Kind.Fabric, Damp, 0.6f),
            // 식생
            ["F_LeafA"] = S(Kind.Foliage, new Color(0.3f, 0.4f, 0.14f), 0.5f), ["F_LeafB"] = S(Kind.Foliage, new Color(0.36f, 0.42f, 0.15f), 0.5f),
            ["F_LeafC"] = S(Kind.Foliage, new Color(0.45f, 0.4f, 0.16f), 0.5f),
            ["F2_LeafA"] = S(Kind.Foliage, new Color(0.18f, 0.3f, 0.16f), 0.5f), ["F2_LeafB"] = S(Kind.Foliage, new Color(0.22f, 0.33f, 0.17f), 0.5f),
            ["F2_LeafC"] = S(Kind.Foliage, new Color(0.28f, 0.34f, 0.15f), 0.5f),
            ["F3_Shrub"] = S(Kind.Foliage, new Color(0.45f, 0.44f, 0.25f), 0.5f), ["F3_ShrubDry"] = S(Kind.Foliage, new Color(0.58f, 0.5f, 0.3f), 0.5f),
            ["F_Crop"] = S(Kind.Foliage, new Color(0.5f, 0.52f, 0.2f), 0.5f, 1f, 1f, 0.5f, 0.8f), ["F3_Cactus"] = S(Kind.Foliage, new Color(0.28f, 0.4f, 0.22f), 0.3f, 0.4f, 0.5f),
        };

        static bool _off; // 비교용: 켜면 모든 환경 머티리얼을 URP Lit 으로 되돌린다

        static string BaseName(string n) => n.EndsWith("_OS") ? n.Substring(0, n.Length - 3) : n;
        static string TexPath(Kind k, string suffix) => $"{Dir}/Env_{k}_{suffix}.png";

        // ------------------------------------------------------------------ 머티리얼 연결

        // L4DBuildUtil.Mat 이 머티리얼을 만들거나 고칠 때마다 부른다
        public static void Style(Material mat)
        {
            if (mat == null) return;
            bool mine = mat.shader != null && mat.shader.name == ShaderName;
            Shader env = Shader.Find(ShaderName);
            if (_off || env == null || !Table.TryGetValue(BaseName(mat.name), out Spec s))
            {
                if (mine)
                {
                    mat.shader = Shader.Find(LitName);
                    EditorUtility.SetDirty(mat);
                }
                return;
            }
            Ensure();
            if (!mine) mat.shader = env;
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(s.kind, "D")));
            mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(TexPath(s.kind, "N")));
            mat.SetFloat("_Tiling", 1f / s.meters);
            mat.SetFloat("_BumpScale", s.bump);
            mat.SetFloat("_DetailStrength", s.detail);
            mat.SetColor("_PatternColor", s.pattern);
            mat.SetFloat("_PatternSmooth", s.patternSmooth);
            mat.SetFloat("_MacroStrength", s.macro);
            mat.SetFloat("_ObjectSpace", mat.name.EndsWith("_OS") ? 1f : 0f);
            EditorUtility.SetDirty(mat);
        }

        // 움직이는 물체용 사본 (무늬가 오브젝트에 붙어 다닌다)
        static Material Moving(Material mat)
        {
            string path = $"{MaterialDir}/{mat.name}_OS.mat";
            var os = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (os == null)
            {
                os = new Material(mat);
                AssetDatabase.CreateAsset(os, path);
            }
            else
            {
                os.shader = mat.shader;
                os.CopyPropertiesFromMaterial(mat);
            }
            os.SetFloat("_ObjectSpace", 1f);
            EditorUtility.SetDirty(os);
            return os;
        }

        static bool IsMoving(Transform t)
        {
            for (; t != null; t = t.parent)
            {
                if (t.parent == null && t.name == "Dynamic") return true; // 문·셔터·헬기·보트 등 (빌더의 움직이는 것 루트)
                if (t.GetComponent<Spinner>() != null || t.GetComponent<Rigidbody>() != null || t.GetComponent<CrescendoGate>() != null || t.GetComponent<SaferoomDoor>() != null)
                    return true;
            }
            return false;
        }

        // 씬 저장 직전: 움직이는 물체의 환경 머티리얼을 _OS 사본으로 바꾼다 (월드에 고정된 무늬는 물체가 움직이면 미끄러져 보인다)
        public static int FixMoving()
        {
            int n = 0;
            var cache = new Dictionary<Material, Material>();
            foreach (MeshRenderer r in UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsInactive.Include))
            {
                Material[] mats = r.sharedMaterials;
                bool changed = false;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null || m.shader == null || m.shader.name != ShaderName || m.name.EndsWith("_OS")) continue;
                    if (!IsMoving(r.transform)) break;
                    if (!cache.TryGetValue(m, out Material os)) cache[m] = os = Moving(m);
                    mats[i] = os;
                    changed = true;
                }
                if (!changed) continue;
                r.sharedMaterials = mats;
                n++;
            }
            return n;
        }

        // 이름표에 있는 머티리얼을 모두 다시 연결 (텍스처·값을 고친 뒤, 씬 재빌드 없이)
        static int RestyleAll()
        {
            int n = 0;
            foreach (string g in AssetDatabase.FindAssets("t:Material", new[] { MaterialDir }))
            {
                var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(g));
                if (mat == null || !Table.ContainsKey(BaseName(mat.name))) continue;
                Style(mat);
                n++;
            }
            AssetDatabase.SaveAssets();
            return n;
        }

        [MenuItem("L4DLike/Build Env Textures (환경 텍스처)", priority = 44)]
        public static void BuildMenu() => Debug.Log("[L4D] " + BuildNow("force"));

        // invoke L4D.EditorTools.EnvTextures.BuildNow [force|종류 이름] — 텍스처를 (다시) 만들고 머티리얼을 연결
        public static string BuildNow(string arg)
        {
            arg = (arg ?? "").Trim();
            int made = Generate(arg.Length > 0, arg == "force" ? null : arg);
            int styled = RestyleAll();
            return $"env textures: {made} written, {styled} materials styled ({(_off ? "off" : "on")})";
        }

        // 전후 비교: invoke L4D.EditorTools.EnvTextures.EnableNow 0|1 — 머티리얼만 바꾸므로 씬을 다시 지을 필요 없음 (스크립트 리로드 때 켜짐으로 돌아가지만 머티리얼은 그대로 — 끝나면 반드시 1)
        public static string EnableNow(string arg)
        {
            _off = arg != null && arg.Trim() == "0";
            return $"env textures {(_off ? "off (URP Lit)" : "on")}: {RestyleAll()} materials";
        }

        // 환경 머티리얼을 쓰는 프리팹 (런타임에 스폰돼 움직일 수 있으니 확인용). invoke L4D.EditorTools.EnvTextures.PrefabsNow
        public static string PrefabsNow(string arg)
        {
            var guids = new Dictionary<string, string>();
            foreach (string g in AssetDatabase.FindAssets("t:Material", new[] { MaterialDir }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                string n = Path.GetFileNameWithoutExtension(p);
                if (Table.ContainsKey(n)) guids[g] = n;
            }
            var sb = new System.Text.StringBuilder();
            foreach (string g in AssetDatabase.FindAssets("t:Prefab", new[] { Root }))
            {
                string p = AssetDatabase.GUIDToAssetPath(g);
                string text = File.ReadAllText(p);
                var used = new List<string>();
                foreach (KeyValuePair<string, string> kv in guids)
                    if (text.Contains(kv.Key)) used.Add(kv.Value);
                if (used.Count > 0) sb.Append(Path.GetFileNameWithoutExtension(p)).Append('=').Append(string.Join("/", used)).Append(' ');
            }
            return sb.Length == 0 ? "no prefab uses env materials" : sb.ToString();
        }

        // 셰이더 컴파일 오류·경고 (변형은 쓰일 때 컴파일되므로 플레이 뒤에 확인). invoke L4D.EditorTools.EnvTextures.ShaderNow
        public static string ShaderNow(string arg)
        {
            Shader s = Shader.Find(ShaderName);
            if (s == null) return "shader not found";
            var sb = new System.Text.StringBuilder($"{s.name} supported={s.isSupported} passes={s.passCount} messages=");
            var msgs = ShaderUtil.GetShaderMessages(s);
            sb.Append(msgs.Length);
            foreach (var m in msgs) sb.Append($" | {m.severity} L{m.line} {m.message}");
            return sb.ToString();
        }

        // ------------------------------------------------------------------ 텍스처 생성

        static bool _checked;

        static void Ensure()
        {
            if (_checked) return;
            _checked = true;
            Generate(false, null);
        }

        // force = 있어도 다시 만든다. only = 그 종류만
        static int Generate(bool force, string only)
        {
            EnsureFolder(Dir);
            int made = 0;
            foreach (Kind k in Enum.GetValues(typeof(Kind)))
            {
                if (!string.IsNullOrEmpty(only) && !string.Equals(only, k.ToString(), StringComparison.OrdinalIgnoreCase)) continue;
                string dp = TexPath(k, "D"), np = TexPath(k, "N");
                if (!force && File.Exists(dp) && File.Exists(np)) continue;
                var h = new float[N * N];
                var c = new Color[N * N];
                Paint(k, h, c);
                Save(dp, c, false);
                Save(np, NormalFrom(h, KindSlope[(int)k]), true);
                made++;
            }
            if (made > 0) AssetDatabase.Refresh();
            return made;
        }

        static void Save(string path, Color[] px, bool normal)
        {
            var tex = new Texture2D(N, N, TextureFormat.RGBA32, false, true);
            tex.SetPixels(px);
            tex.Apply();
            byte[] png = tex.EncodeToPNG();
            UnityEngine.Object.DestroyImmediate(tex);
            if (!File.Exists(path) || !Same(File.ReadAllBytes(path), png)) File.WriteAllBytes(path, png);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            bool dirty = false;
            TextureImporterType type = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            if (imp.textureType != type) { imp.textureType = type; dirty = true; }
            if (imp.sRGBTexture) { imp.sRGBTexture = false; dirty = true; }
            if (imp.wrapMode != TextureWrapMode.Repeat) { imp.wrapMode = TextureWrapMode.Repeat; dirty = true; }
            if (imp.filterMode != FilterMode.Trilinear) { imp.filterMode = FilterMode.Trilinear; dirty = true; }
            if (imp.anisoLevel != 8) { imp.anisoLevel = 8; dirty = true; }
            if (!imp.mipmapEnabled) { imp.mipmapEnabled = true; dirty = true; }
            if (!normal && imp.alphaSource != TextureImporterAlphaSource.FromInput) { imp.alphaSource = TextureImporterAlphaSource.FromInput; dirty = true; }
            if (imp.alphaIsTransparency) { imp.alphaIsTransparency = false; dirty = true; }
            if (imp.maxTextureSize != N) { imp.maxTextureSize = N; dirty = true; }
            if (dirty) imp.SaveAndReimport();
        }

        static bool Same(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++)
                if (a[i] != b[i]) return false;
            return true;
        }

        static Color[] NormalFrom(float[] h, float slope)
        {
            var o = new Color[N * N];
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float l = h[y * N + (x + N - 1) % N], r = h[y * N + (x + 1) % N], d = h[(y + N - 1) % N * N + x], u = h[(y + 1) % N * N + x];
                Vector3 n = new Vector3((l - r) * slope, (d - u) * slope, 2f).normalized;
                o[y * N + x] = new Color(n.x * 0.5f + 0.5f, n.y * 0.5f + 0.5f, n.z * 0.5f + 0.5f, 1f);
            }
            return o;
        }

        // ---- 주기 잡음 (텍스처 가장자리에서 이어진다)

        static float Hash(int x, int y, int seed)
        {
            unchecked
            {
                uint h = (uint)x * 0x8da6b343u + (uint)y * 0xd8163841u + (uint)seed * 0xcb1ab31fu;
                h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15; h *= 0x27d4eb2du; h ^= h >> 13;
                return (h & 0xffffff) / 16777216f;
            }
        }

        static int Mod(int a, int m) { int r = a % m; return r < 0 ? r + m : r; }
        static float Frac(float x) => x - Mathf.Floor(x);
        static float SS(float a, float b, float x) { float t = Mathf.Clamp01((x - a) / (b - a)); return t * t * (3f - 2f * t); }
        static float Wrap(float a, float b) { float d = Mathf.Abs(a - b); d -= Mathf.Floor(d); return Mathf.Min(d, 1f - d); } // 주기 1 인 축에서의 거리

        static float VNoise(float x, float y, int px, int py, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * fx * (fx * (fx * 6f - 15f) + 10f);
            fy = fy * fy * fy * (fy * (fy * 6f - 15f) + 10f);
            int xa = Mod(x0, px), xb = Mod(x0 + 1, px), ya = Mod(y0, py), yb = Mod(y0 + 1, py);
            return Mathf.Lerp(Mathf.Lerp(Hash(xa, ya, seed), Hash(xb, ya, seed), fx), Mathf.Lerp(Hash(xa, yb, seed), Hash(xb, yb, seed), fx), fy);
        }

        // u, v 0~1. 주파수 (fx, fy) 에서 시작해 옥타브마다 두 배
        static float Fbm(float u, float v, int fx, int fy, int oct, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < oct; o++)
            {
                sum += VNoise(u * fx, v * fy, fx, fy, seed + o * 17) * amp;
                norm += amp; amp *= 0.5f; fx *= 2; fy *= 2;
            }
            return sum / norm;
        }

        // 능선 잡음 (갈라진 틈 = 낮은 값)
        static float Ridged(float u, float v, int fx, int fy, int oct, int seed)
        {
            float sum = 0f, amp = 1f, norm = 0f;
            for (int o = 0; o < oct; o++)
            {
                float r = 1f - Mathf.Abs(VNoise(u * fx, v * fy, fx, fy, seed + o * 17) * 2f - 1f);
                sum += r * r * amp;
                norm += amp; amp *= 0.5f; fx *= 2; fy *= 2;
            }
            return sum / norm;
        }

        // 좌표를 잡음으로 흔든다 (값 잡음의 격자 느낌을 없앰 — 흔드는 양도 주기라 이음새는 그대로)
        static void Warp(ref float u, ref float v, int seed, float amount)
        {
            float du = Fbm(u, v, 4, 4, 3, seed) - 0.5f, dv = Fbm(u, v, 4, 4, 3, seed + 5) - 0.5f;
            u += du * amount; v += dv * amount;
        }

        struct Cell { public float f1, f2, rnd; }

        // 세포 잡음: 가장 가까운 점까지 거리 f1, 그다음 f2 (칸 단위), 그 칸의 난수
        static Cell Worley(float u, float v, int cx, int cy, int seed, float jitter = 1f)
        {
            float x = u * cx, y = v * cy;
            int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
            var c = new Cell { f1 = 9f, f2 = 9f };
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                int gx = ix + dx, gy = iy + dy, wx = Mod(gx, cx), wy = Mod(gy, cy);
                float px = gx + 0.5f + (Hash(wx, wy, seed) - 0.5f) * jitter, py = gy + 0.5f + (Hash(wx, wy, seed + 7) - 0.5f) * jitter;
                float d = Mathf.Sqrt((px - x) * (px - x) + (py - y) * (py - y));
                if (d < c.f1) { c.f2 = c.f1; c.f1 = d; c.rnd = Hash(wx, wy, seed + 13); }
                else if (d < c.f2) c.f2 = d;
            }
            return c;
        }

        // 긁힌 자국: 가는 선을 흩뿌린다 (가장자리에서 이어지게)
        static float[] Scratches(int count, int seed)
        {
            var s = new float[N * N];
            var rng = new System.Random(seed);
            for (int i = 0; i < count; i++)
            {
                float x = (float)rng.NextDouble() * N, y = (float)rng.NextDouble() * N;
                float a = (float)rng.NextDouble() * Mathf.PI * 2f, len = 14f + (float)rng.NextDouble() * 110f, str = 0.35f + (float)rng.NextDouble() * 0.65f;
                float curve = ((float)rng.NextDouble() - 0.5f) * 0.01f;
                for (float t = 0f; t < len; t += 0.5f)
                {
                    a += curve;
                    x += Mathf.Cos(a) * 0.5f; y += Mathf.Sin(a) * 0.5f;
                    int ix = Mod(Mathf.RoundToInt(x), N), iy = Mod(Mathf.RoundToInt(y), N);
                    float fade = Mathf.Sin(t / len * Mathf.PI);
                    int k = iy * N + ix;
                    s[k] = Mathf.Max(s[k], str * fade);
                }
            }
            return s;
        }

        static Color Gray(float g, float a) => new Color(g, g, g, Mathf.Clamp01(a));

        // ---- 종류별 그리기: h = 높이(0~1), c.rgb = 밝기·색 변화(0.5 = 그대로), c.a = 무늬 자리
        static void Paint(Kind kind, float[] h, Color[] c)
        {
            float[] scratch = kind == Kind.Metal ? Scratches(90, 57) : null;
            const float Tau = Mathf.PI * 2f;
            for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                int i = y * N + x;
                float u = (x + 0.5f) / N, v = (y + 0.5f) / N;
                switch (kind)
                {
                    case Kind.Concrete:
                    {
                        float big = Fbm(u, v, 3, 3, 5, 11), grain = Fbm(u, v, 48, 48, 3, 12);
                        Cell pit = Worley(u, v, 40, 40, 13);
                        float pits = pit.rnd > 0.72f ? SS(0.16f, 0.04f, pit.f1) : 0f;
                        Cell cr = Worley(u, v, 3, 3, 14);
                        float crack = SS(0.024f, 0.006f, cr.f2 - cr.f1) * SS(0.5f, 0.68f, Fbm(u, v, 2, 2, 3, 15));
                        float wu = u, wv = v;
                        Warp(ref wu, ref wv, 17, 0.25f);
                        float stain = SS(0.55f, 0.8f, Fbm(wu, wv, 2, 4, 4, 16));
                        h[i] = 0.5f + (big - 0.5f) * 0.25f + (grain - 0.5f) * 0.22f - pits * 0.35f - crack * 0.6f;
                        c[i] = Gray(0.5f + (big - 0.5f) * 0.26f + (grain - 0.5f) * 0.12f - pits * 0.12f, Mathf.Max(crack, stain * 0.55f));
                        break;
                    }
                    case Kind.Asphalt:
                    {
                        Cell ag = Worley(u, v, 110, 110, 21);
                        float stone = SS(0.55f, 0.15f, ag.f1), big = Fbm(u, v, 4, 4, 4, 22), fine = Fbm(u, v, 96, 96, 2, 23);
                        float wu = u, wv = v;
                        Warp(ref wu, ref wv, 27, 0.2f);
                        Cell cr = Worley(wu, wv, 3, 3, 24);
                        float crack = SS(0.02f, 0.005f, cr.f2 - cr.f1) * SS(0.56f, 0.7f, Fbm(u, v, 2, 2, 3, 25)); // 군데군데만
                        float patch = SS(0.62f, 0.7f, Fbm(wu, wv, 2, 2, 3, 26));
                        h[i] = 0.4f + stone * 0.35f * (0.6f + 0.4f * ag.rnd) + (fine - 0.5f) * 0.15f - crack * 0.5f;
                        c[i] = Gray(0.5f + (ag.rnd - 0.5f) * 0.24f * stone + (big - 0.5f) * 0.2f + (fine - 0.5f) * 0.08f, Mathf.Max(crack, patch * 0.5f));
                        break;
                    }
                    case Kind.Brick:
                    {
                        const int cols = 8, rows = 24; // 25cm × 8.3cm (줄눈 포함)
                        float ry = v * rows;
                        int r = Mathf.FloorToInt(ry);
                        float fy = ry - r, bx = u * cols + ((r & 1) == 0 ? 0f : 0.5f);
                        int ci = Mod(Mathf.FloorToInt(bx), cols);
                        float fx = bx - Mathf.Floor(bx);
                        float d = Mathf.Min(Mathf.Min(fx, 1f - fx) * 0.25f, Mathf.Min(fy, 1f - fy) * 0.0833f); // 벽돌 가장자리까지 (m)
                        float mortar = 1f - SS(0.004f, 0.009f, d);
                        float rnd = Hash(ci, r, 31), rnd2 = Hash(ci, r, 32);
                        float grain = Fbm(u, v, 64, 64, 3, 33), big = Fbm(u, v, 4, 4, 3, 34);
                        float tone = 0.5f + (rnd - 0.5f) * 0.34f + (big - 0.5f) * 0.12f + (grain - 0.5f) * 0.14f;
                        if (rnd2 > 0.86f) tone *= 0.72f; else if (rnd2 < 0.08f) tone *= 1.18f; // 탄 벽돌 · 밝은 벽돌
                        float mg = 0.5f + (grain - 0.5f) * 0.2f;
                        h[i] = Mathf.Lerp(0.3f + (grain - 0.5f) * 0.25f, 0.65f + (rnd - 0.5f) * 0.1f + (grain - 0.5f) * 0.2f, SS(0.004f, 0.012f, d));
                        c[i] = new Color(Mathf.Lerp(tone * (1f + (rnd2 - 0.5f) * 0.1f), mg, mortar), Mathf.Lerp(tone, mg, mortar),
                            Mathf.Lerp(tone * (1f - (rnd2 - 0.5f) * 0.12f), mg, mortar), mortar);
                        break;
                    }
                    case Kind.Plaster:
                    {
                        float big = Fbm(u, v, 3, 3, 4, 41), mid = Fbm(u, v, 12, 12, 3, 42), fine = Fbm(u, v, 80, 80, 2, 43);
                        float streak = SS(0.55f, 0.9f, Fbm(u, v, 24, 1, 3, 44)) * SS(0.4f, 0.75f, Fbm(u, v, 2, 2, 3, 45)); // 세로로 길게 흘러내린 옅은 얼룩
                        float wu = u, wv = v;
                        Warp(ref wu, ref wv, 47, 0.2f);
                        float chip = SS(0.76f, 0.8f, Fbm(wu, wv, 5, 5, 4, 46)); // 떨어져 나간 자리 (드물게)
                        h[i] = 0.5f + (mid - 0.5f) * 0.3f + (fine - 0.5f) * 0.3f - chip * 0.35f;
                        c[i] = Gray(0.5f + (big - 0.5f) * 0.2f + (mid - 0.5f) * 0.08f + (fine - 0.5f) * 0.05f - chip * 0.08f, Mathf.Max(streak * 0.45f, chip * 0.6f));
                        break;
                    }
                    case Kind.Metal:
                    {
                        float wu = u, wv = v;
                        Warp(ref wu, ref wv, 56, 0.3f);
                        float fine = Fbm(u, v, 128, 128, 2, 51), big = Fbm(u, v, 3, 3, 4, 52), rn = Fbm(wu, wv, 5, 5, 5, 53);
                        float rust = SS(0.56f, 0.68f, rn) * (0.65f + 0.35f * Fbm(u, v, 40, 40, 2, 54));
                        float drip = SS(0.6f, 0.85f, Fbm(u, v, 36, 3, 3, 55)) * SS(0.45f, 0.6f, rn); // 녹물 자국
                        float sc = scratch[i];
                        h[i] = 0.5f + (fine - 0.5f) * 0.08f + (big - 0.5f) * 0.06f + rust * 0.25f * (0.5f + fine) - sc * 0.3f;
                        c[i] = Gray(0.5f + (big - 0.5f) * 0.14f + (fine - 0.5f) * 0.05f + sc * 0.16f * (1f - rust), Mathf.Max(rust, drip * 0.6f));
                        break;
                    }
                    case Kind.Sheet:
                    {
                        float t = Frac(u * 10f); // 골 간격 20cm
                        float rib = SS(0.2f, 0.4f, t) - SS(0.6f, 0.8f, t);
                        float wu = u, wv = v;
                        Warp(ref wu, ref wv, 65, 0.3f);
                        float fine = Fbm(u, v, 96, 96, 2, 61), big = Fbm(u, v, 3, 3, 4, 62), rn = Fbm(wu, wv, 4, 3, 4, 63);
                        float rust = SS(0.56f, 0.7f, rn) * (0.7f + 0.3f * fine);
                        float drip = SS(0.6f, 0.85f, Fbm(u, v, 30, 2, 3, 64)) * SS(0.42f, 0.6f, rn);
                        float seam = SS(0.012f, 0.003f, Wrap(v * 2f, 0f) * 0.5f); // 1m 마다 판 이음
                        h[i] = 0.3f + rib * 0.5f + (fine - 0.5f) * 0.05f - seam * 0.3f;
                        c[i] = Gray(0.5f + (rib - 0.5f) * 0.06f + (big - 0.5f) * 0.14f + (fine - 0.5f) * 0.04f, Mathf.Max(Mathf.Max(rust, drip * 0.6f), seam * 0.8f));
                        break;
                    }
                    case Kind.Wood:
                    {
                        const int rows = 12; // 판자 폭 17cm, 길이 방향 = u
                        float ry = v * rows;
                        int r = Mathf.FloorToInt(ry);
                        float fy = ry - r, uu = u + Hash(r, 0, 71);
                        float j1 = Hash(r, 1, 71), j2 = Frac(j1 + 0.37f + 0.26f * Hash(r, 2, 71)); // 끝 이음 두 곳
                        float dj = Mathf.Min(Wrap(u, j1), Wrap(u, j2)) * 2f, gy = Mathf.Min(fy, 1f - fy) * (2f / rows);
                        float gap = Mathf.Max(1f - SS(0.0025f, 0.006f, gy), 1f - SS(0.002f, 0.005f, dj));
                        float lo = Mathf.Min(j1, j2), hi = Mathf.Max(j1, j2);
                        int seg = u > lo && u < hi ? 0 : 1;
                        float tone = 0.5f + (Hash(r, 3 + seg, 72) - 0.5f) * 0.26f;
                        float grain = Fbm(uu, v, 6, 192, 4, 73), grain2 = Fbm(uu, v, 3, 48, 3, 74);
                        Cell kn = Worley(uu, v, 3, rows, 75);
                        float knot = kn.rnd > 0.8f ? SS(0.2f, 0.05f, kn.f1) : 0f;
                        h[i] = 0.55f + (grain - 0.5f) * 0.35f + (grain2 - 0.5f) * 0.15f + (0.5f - Mathf.Abs(fy - 0.5f)) * 0.1f - gap * 0.5f - knot * 0.15f;
                        float g = tone + (grain - 0.5f) * 0.22f + (grain2 - 0.5f) * 0.12f - knot * 0.2f;
                        c[i] = new Color(g * 1.02f, g, g * 0.97f, gap);
                        break;
                    }
                    case Kind.Tile:
                    {
                        float tx = u * 4f, ty = v * 4f; // 50cm 타일
                        int ix = Mathf.FloorToInt(tx), iy = Mathf.FloorToInt(ty);
                        float fx = tx - ix, fy = ty - iy;
                        float d = Mathf.Min(Mathf.Min(fx, 1f - fx), Mathf.Min(fy, 1f - fy)) * 0.5f;
                        float grout = 1f - SS(0.003f, 0.007f, d), rnd = Hash(ix, iy, 81);
                        float fine = Fbm(u, v, 96, 96, 2, 82), big = Fbm(u, v, 5, 5, 3, 83);
                        float dirt = SS(0.6f, 0.8f, Fbm(u, v, 6, 6, 4, 84)) * 0.35f;
                        h[i] = Mathf.Lerp(0.3f + (fine - 0.5f) * 0.2f, 0.62f + (rnd - 0.5f) * 0.04f + (fine - 0.5f) * 0.04f, SS(0.003f, 0.012f, d));
                        c[i] = Gray(Mathf.Lerp(0.5f + (rnd - 0.5f) * 0.1f + (big - 0.5f) * 0.1f + (fine - 0.5f) * 0.03f, 0.5f + (fine - 0.5f) * 0.15f, grout), Mathf.Max(grout, dirt));
                        break;
                    }
                    case Kind.Fabric:
                    {
                        float weave = Mathf.Sin(u * Tau * 64f) * Mathf.Sin(v * Tau * 64f); // 올 1.6cm 간격
                        float wr = Fbm(u, v, 4, 4, 4, 91), fine = Fbm(u, v, 64, 64, 2, 92);
                        h[i] = 0.5f + weave * 0.12f + (wr - 0.5f) * 0.5f;
                        c[i] = Gray(0.5f + weave * 0.05f + (wr - 0.5f) * 0.16f + (fine - 0.5f) * 0.08f, SS(0.58f, 0.8f, Fbm(u, v, 3, 3, 4, 93)) * 0.8f);
                        break;
                    }
                    case Kind.Rock:
                    {
                        // 깨진 바위: 크고 작은 면(세포) + 그 사이 갈라진 틈
                        float wu = u, wv = v;
                        Warp(ref wu, ref wv, 104, 0.3f);
                        Cell a = Worley(wu, wv, 5, 5, 101), b = Worley(wu, wv, 13, 13, 106);
                        float fine = Fbm(u, v, 64, 64, 3, 103), big = Fbm(u, v, 3, 3, 4, 102);
                        float edge = SS(0.07f, 0f, a.f2 - a.f1), edge2 = SS(0.06f, 0f, b.f2 - b.f1) * 0.5f;
                        h[i] = 0.35f + a.rnd * 0.3f + b.rnd * 0.15f + (fine - 0.5f) * 0.2f - edge * 0.3f - edge2 * 0.15f;
                        c[i] = Gray(0.5f + (a.rnd - 0.5f) * 0.2f + (b.rnd - 0.5f) * 0.12f + (big - 0.5f) * 0.2f + (fine - 0.5f) * 0.1f, Mathf.Max(edge, edge2));
                        break;
                    }
                    case Kind.Dirt:
                    {
                        float big = Fbm(u, v, 3, 3, 5, 111), fine = Fbm(u, v, 72, 72, 3, 112);
                        Cell pb = Worley(u, v, 56, 56, 113);
                        float pebble = pb.rnd > 0.6f ? SS(0.42f, 0.18f, pb.f1) : 0f;
                        h[i] = 0.45f + (big - 0.5f) * 0.3f + (fine - 0.5f) * 0.25f + pebble * 0.35f;
                        c[i] = Gray(0.5f + (big - 0.5f) * 0.28f + (fine - 0.5f) * 0.12f + pebble * (pb.rnd - 0.75f) * 0.5f, SS(0.55f, 0.75f, Fbm(u, v, 2, 2, 4, 114)) * 0.7f);
                        break;
                    }
                    case Kind.Foliage:
                    {
                        Cell lf = Worley(u, v, 22, 22, 121), cl = Worley(u, v, 9, 9, 122);
                        float leaf = SS(0.75f, 0.2f, lf.f1);
                        h[i] = leaf * 0.6f + SS(0.8f, 0.2f, cl.f1) * 0.3f;
                        c[i] = Gray(0.5f + (lf.rnd - 0.5f) * 0.3f + (cl.rnd - 0.5f) * 0.16f - (1f - leaf) * 0.2f, lf.rnd > 0.78f ? leaf : 0f);
                        break;
                    }
                    case Kind.Bark:
                    {
                        float rid = Ridged(u, v, 14, 2, 4, 131), fine = Fbm(u, v, 64, 16, 3, 132); // 세로 골
                        h[i] = rid * 0.7f + (fine - 0.5f) * 0.25f;
                        c[i] = Gray(0.5f + (rid - 0.5f) * 0.4f + (fine - 0.5f) * 0.12f, SS(0.4f, 0.2f, rid));
                        break;
                    }
                    case Kind.Shingle:
                    {
                        const int rows = 8, tabs = 6; // 줄 25cm, 조각 33cm. 줄마다 아래 끝이 두껍고 위로 갈수록 윗줄 밑으로 들어간다
                        float ry = v * rows;
                        int r = Mathf.FloorToInt(ry);
                        float fy = ry - r, bx = u * tabs + ((r & 1) == 0 ? 0f : 0.5f);
                        int ci = Mod(Mathf.FloorToInt(bx), tabs);
                        float fx = bx - Mathf.Floor(bx), rnd = Hash(ci, r, 142);
                        float slit = 1f - SS(0.012f, 0.03f, Mathf.Min(fx, 1f - fx));
                        float shadow = SS(0.86f, 1f, fy); // 윗줄 끝이 드리운 그늘
                        float fine = Fbm(u, v, 96, 96, 2, 143), big = Fbm(u, v, 4, 4, 3, 144);
                        h[i] = 0.3f + (1f - fy) * 0.4f + (fine - 0.5f) * 0.12f - slit * 0.25f;
                        c[i] = Gray(0.5f + (rnd - 0.5f) * 0.22f + (big - 0.5f) * 0.1f + (fine - 0.5f) * 0.1f, Mathf.Max(slit * 0.9f, shadow));
                        break;
                    }
                    case Kind.Stone:
                    {
                        Cell s = Worley(u, v, 7, 7, 151, 0.9f); // 막돌 ~43cm
                        float e = s.f2 - s.f1, mortar = 1f - SS(0.03f, 0.08f, e);
                        float fine = Fbm(u, v, 64, 64, 3, 152), mid = Fbm(u, v, 12, 12, 3, 153);
                        h[i] = Mathf.Lerp(0.25f + (fine - 0.5f) * 0.2f, 0.45f + SS(0f, 0.5f, e) * 0.3f + (mid - 0.5f) * 0.25f + (fine - 0.5f) * 0.15f, SS(0.03f, 0.1f, e));
                        float g = Mathf.Lerp(0.5f + (s.rnd - 0.5f) * 0.3f + (mid - 0.5f) * 0.14f + (fine - 0.5f) * 0.08f, 0.5f + (fine - 0.5f) * 0.2f, mortar);
                        c[i] = Gray(g, mortar);
                        break;
                    }
                }
                h[i] = Mathf.Clamp01(h[i]);
                c[i].r = Mathf.Clamp01(c[i].r); c[i].g = Mathf.Clamp01(c[i].g); c[i].b = Mathf.Clamp01(c[i].b);
            }
        }
    }
}
