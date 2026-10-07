using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace L4D.EditorTools
{
    // 외부 모델(VRChat 아바타 등)의 머티리얼을 URP 로 "제자리" 변환한다. 머티리얼 GUID 가 그대로라 모델·프리팹 참조가 유지된다.
    //  - Poiyomi Toon (빌트인 VRChat 셰이더): 값 해석 → URP Lit/Unlit
    //  - lilToon (셰이더 파일이 없어도 됨: 셰이더 GUID 로 렌더 모드, 저장 안 된 속성은 lilToon 기본값): → URP Lit
    //  - 빌트인 Standard/Legacy/Particles Standard: URP 공식 업그레이더 (MaterialUpgraderRegistry)
    //  - 레거시/모바일 파티클 (Additive, Alpha Blended…): → URP Particles/Unlit
    //  .mat 뿐 아니라 .asset 안의 하위 머티리얼(VRChat 최적화 도구 산출물 ZZZ_GeneratedAssets)도 바꾼다.
    // URP 에 없는 기능은 텍스처로 굽는다 (머티리얼 폴더의 URP_Baked/): 색 보정 + 색 → 베이스맵, 별도 알파 마스크 → 베이스맵 알파,
    // 금속/스무스니스 맵(Poiyomi Mochie 패킹, lilToon 금속·스무스니스 따로) → URP 금속 맵(R 금속, A 스무스니스)
    // 재현 불가(무시): 툰/SDF 음영, 림, 아웃라인, 매트캡, 그랩패스 굴절, 스텐실, 데칼 시차, lilToon 레이어 텍스처/그라데이션
    public static class MaterialToURP
    {
        const string LitShader = "Universal Render Pipeline/Lit";
        const string UnlitShader = "Universal Render Pipeline/Unlit";
        const string ParticlesShader = "Universal Render Pipeline/Particles/Unlit";

        // 기본 대상: 외부 모델 에셋 폴더
        const string DefaultFolders = "Assets/ENH_DLC;Assets/ENH_universal_textmats;Assets/ENO3D;Assets/Mono9low;Assets/ZZZ_GeneratedAssets";

        enum Blend { Opaque, Cutout, Alpha, Premultiply, Additive, Multiply }
        enum Kind { Lit, Unlit, Particles, Upgrade }

        // lilToon 셰이더 GUID → 렌더 모드 (github.com/lilxyzw/lilToon Assets/lilToon/Shader/*.shader.meta)
        static readonly Dictionary<string, (Blend blend, string name)> LilShaders = new()
        {
            { "df12117ecd77c31469c224178886498e", (Blend.Opaque, "lts") },
            { "efa77a80ca0344749b4f19fdd5891cbe", (Blend.Opaque, "lts_o") },
            { "3eef4aee6ba0de047b0d40409ea2891c", (Blend.Opaque, "lts_tess") },
            { "85d6126cae43b6847aff4b13f4adb8ec", (Blend.Cutout, "lts_cutout") },
            { "3b4aa19949601f046a20ca8bdaee929f", (Blend.Cutout, "lts_cutout_o") },
            { "55706696b2bdb5d4d8541b89e17085c8", (Blend.Cutout, "lts_fur") },
            { "165365ab7100a044ca85fc8c33548a62", (Blend.Alpha, "lts_trans") },
            { "3c79b10c7e0b2784aaa4c2f8dd17d55e", (Blend.Alpha, "lts_trans_o") },
            { "b269573b9937b8340b3e9e191a3ba5a8", (Blend.Alpha, "lts_onetrans") },
            { "7171688840c632447b22ec14e2bdef7e", (Blend.Alpha, "lts_onetrans_o") },
            { "6a77405f7dfdc1447af58854c7f43f39", (Blend.Alpha, "lts_twotrans") },
            { "9cf054060007d784394b8b0bb703e441", (Blend.Alpha, "lts_twotrans_o") },
            { "94274b8ef5d3af842b9427384cba3a8f", (Blend.Alpha, "lts_overlay") },
            { "a8d94439709469942bc7dcc9156ba110", (Blend.Alpha, "lts_gem") },
            { "dce3f3e248acc7b4daeda00daf616b4d", (Blend.Alpha, "lts_ref") },
        };

        // m_SavedProperties 원본 값 (셰이더와 무관하게 파일에 저장된 값을 읽는다)
        class Props
        {
            public readonly Dictionary<string, (Texture tex, Vector2 scale, Vector2 offset)> tex = new();
            public readonly Dictionary<string, float> f = new();
            public readonly Dictionary<string, Color> c = new();

            public bool Has(string n) => f.ContainsKey(n) || c.ContainsKey(n);
            public float F(string n, float d = 0f) => f.TryGetValue(n, out float v) ? v : d;
            public Color C(string n, Color d) => c.TryGetValue(n, out Color v) ? v : d;
            public Texture T(string n) => tex.TryGetValue(n, out var t) ? t.tex : null;
            public Vector2 S(string n) => tex.TryGetValue(n, out var t) ? t.scale : Vector2.one;
            public Vector2 O(string n) => tex.TryGetValue(n, out var t) ? t.offset : Vector2.zero;
        }

        // 굽기 작업 하나 (같은 키는 한 번만 굽고 공유)
        class Bake
        {
            public string path;
            public Func<(Color32[] px, int w, int h)> make;
            public bool srgb, alpha;
            public Texture source; // 임포트 설정을 따라 할 원본
        }

        class Plan
        {
            public Material mat;
            public string path, source;
            public Kind kind;
            public MaterialUpgrader upgrader;
            public Blend blend;
            public float cutoff = 0.5f, cull = 2f, queueOffset;
            public Texture baseMap; public string baseBake;
            public Vector2 baseScale = Vector2.one, baseOffset;
            public Color baseColor = Color.white;
            public Texture bumpMap; public float bumpScale = 1f;
            public string metalBake;
            public float metallic, smoothness = 0.2f;
            public Texture occlusion; public float occlusionStrength = 1f;
            public Texture emissionMap; public Color emission = Color.black;
            public readonly List<string> notes = new();
            public string Label => AssetDatabase.IsMainAsset(mat) ? path : $"{path} :: {mat.name}";
        }

        static readonly Dictionary<string, Bake> _bakes = new();
        static readonly Dictionary<string, string> _fileText = new();
        static StringBuilder _log;

        [MenuItem("L4DLike/Convert Model Materials to URP (Model Folders)")]
        static void MenuConvertDefault() => Debug.Log("[L4D] " + Convert(DefaultFolders));

        [MenuItem("Assets/L4DLike/Convert Materials to URP")]
        static void MenuConvertSelection()
        {
            var folders = new List<string>();
            foreach (UnityEngine.Object o in Selection.GetFiltered<UnityEngine.Object>(SelectionMode.Assets))
            {
                string p = AssetDatabase.GetAssetPath(o);
                if (!string.IsNullOrEmpty(p)) folders.Add(p);
            }
            if (folders.Count > 0) Debug.Log("[L4D] " + Convert(string.Join(";", folders)));
        }

        // 브릿지: invoke L4D.EditorTools.MaterialToURP.Convert "Assets/A;Assets/B" (폴더 또는 .mat/.asset 경로, 비우면 기본 폴더)
        public static string Convert(string targets)
        {
            if (string.IsNullOrWhiteSpace(targets)) targets = DefaultFolders;
            _bakes.Clear();
            _fileText.Clear();
            _log = new StringBuilder();

            List<(Material mat, string path)> mats = Collect(targets);
            List<MaterialUpgrader> upgraders = BuiltinUpgraders();
            var plans = new List<Plan>();
            int skipped = 0;
            foreach (var (m, path) in mats)
            {
                try
                {
                    Plan plan = MakePlan(m, path, upgraders);
                    if (plan != null) plans.Add(plan);
                    else skipped++;
                }
                catch (Exception e) { _log.AppendLine($"FAIL plan {path} :: {m.name}: {e.Message}"); }
            }
            if (plans.Count == 0) return $"변환할 머티리얼 없음 (검사 {mats.Count}, 건너뜀 {skipped})";

            string backup = BackupFiles(plans.Select(p => p.path).Distinct());

            // 1) 텍스처 굽기 → 파일 쓰기 → 임포트 설정
            int baked = 0;
            foreach (Bake b in _bakes.Values)
            {
                try
                {
                    var (px, w, h) = b.make();
                    WritePng(b.path, px, w, h);
                    baked++;
                }
                catch (Exception e) { _log.AppendLine($"FAIL bake {b.path}: {e.Message}"); }
            }
            AssetDatabase.Refresh();
            foreach (Bake b in _bakes.Values) ConfigureImporter(b);

            // 2) 머티리얼 교체
            int ok = 0;
            foreach (Plan plan in plans)
            {
                try { Apply(plan); ok++; }
                catch (Exception e) { _log.AppendLine($"FAIL apply {plan.Label}: {e}"); }
            }
            AssetDatabase.SaveAssets();

            var report = new StringBuilder();
            report.AppendLine($"변환 {ok}/{plans.Count}, 구운 텍스처 {baked}, 비대상 {skipped}, 백업 {backup}");
            foreach (var g in plans.GroupBy(p => p.source)) report.AppendLine($"  {g.Key}: {g.Count()}");
            foreach (Plan plan in plans)
                report.AppendLine($"{plan.Label} → {(plan.kind == Kind.Upgrade ? "URP 업그레이더" : plan.kind + "/" + plan.blend)} [{plan.source}]" +
                                  (plan.notes.Count > 0 ? " · " + string.Join(", ", plan.notes) : ""));
            report.Append(_log);
            string reportPath = Path.Combine(ProjectRoot, "Temp/MaterialToURP_report.txt");
            File.WriteAllText(reportPath, report.ToString());
            string bySource = string.Join(", ", plans.GroupBy(p => p.source).Select(g => $"{g.Key} {g.Count()}"));
            return $"변환 {ok}/{plans.Count} ({bySource}), 텍스처 {baked}, 오류 {CountLines(_log)} → {reportPath}";
        }

        static int CountLines(StringBuilder sb) => sb.Length == 0 ? 0 : sb.ToString().Split('\n').Length - 1;
        static string ProjectRoot => Path.GetDirectoryName(Application.dataPath);

        // .mat 과 .asset(하위 머티리얼) 을 모은다. FBX 내장 머티리얼은 읽기 전용이라 제외
        static List<(Material, string)> Collect(string targets)
        {
            var result = new List<(Material, string)>();
            var seen = new HashSet<Material>();
            var paths = new List<string>();
            foreach (string raw in targets.Split(';'))
            {
                string t = raw.Trim().Replace('\\', '/');
                if (t.Length == 0) continue;
                if (AssetDatabase.IsValidFolder(t))
                    paths.AddRange(AssetDatabase.FindAssets("", new[] { t }).Select(AssetDatabase.GUIDToAssetPath));
                else paths.Add(t);
            }
            foreach (string p in paths.Distinct())
            {
                if (!(p.EndsWith(".mat") || p.EndsWith(".asset")) || p.Contains("/URP_Baked/")) continue;
                foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(p))
                    if (o is Material m && seen.Add(m)) result.Add((m, p));
            }
            return result;
        }

        static Plan MakePlan(Material m, string path, List<MaterialUpgrader> upgraders)
        {
            string shaderName = m.shader != null ? m.shader.name : "";
            if (shaderName.StartsWith("Universal Render Pipeline/")) return null;
            Props p = Read(m);
            string guid = ShaderGuid(m, path);

            if (shaderName.IndexOf("poiyomi", StringComparison.OrdinalIgnoreCase) >= 0) return MakePoiyomiPlan(m, path, p);
            if (p.Has("_lilToonVersion") || (guid != null && LilShaders.ContainsKey(guid)) || shaderName.IndexOf("lilToon", StringComparison.OrdinalIgnoreCase) >= 0)
                return MakeLilPlan(m, path, p, guid);

            MaterialUpgrader up = upgraders?.FirstOrDefault(u => u.OldShaderPath == shaderName);
            if (up != null) return new Plan { mat = m, path = path, source = "빌트인 " + shaderName, kind = Kind.Upgrade, upgrader = up };
            if (shaderName.StartsWith("Legacy Shaders/Particles/") || shaderName.StartsWith("Mobile/Particles/")) return MakeLegacyParticlePlan(m, path, p);

            if (shaderName == "Hidden/InternalErrorShader") _log.AppendLine($"알 수 없는 누락 셰이더(guid {guid}): {path} :: {m.name}");
            return null;
        }

        static string BakedFolder(string path) => Path.GetDirectoryName(path).Replace('\\', '/') + "/URP_Baked";
        static string SafeName(string s) => Regex.Replace(s, @"[\\/:*?""<>|]", "_");

        // ---------------- Poiyomi ----------------

        static Plan MakePoiyomiPlan(Material m, string path, Props p)
        {
            var plan = new Plan { mat = m, path = path, source = "Poiyomi" };
            string folder = BakedFolder(path);

            float src = p.F("_SrcBlend", 1f), dst = p.F("_DstBlend", 0f);
            int rq = m.renderQueue;
            bool grab = m.shader.name.Contains("Grab Pass");
            if (src == 1f && dst == 0f)
                plan.blend = grab ? Blend.Alpha : (p.F("_Mode") == 1f || (rq >= 2450 && rq < 3000 && p.F("_AlphaForceOpaque", 1f) == 0f)) ? Blend.Cutout : Blend.Opaque;
            else if (src == 5f && dst == 10f) plan.blend = Blend.Alpha;
            else if (src == 1f && dst == 10f) plan.blend = p.F("_AlphaPremultiply") > 0f ? Blend.Alpha : Blend.Premultiply;
            else if (dst == 1f) plan.blend = Blend.Additive;
            else if (src == 2f) plan.blend = Blend.Multiply;
            else { plan.blend = Blend.Alpha; plan.notes.Add($"알 수 없는 블렌드 {src}/{dst} → Alpha"); }
            if (src == 2f && dst == 3f) plan.notes.Add("2배 곱하기 → 곱하기 근사");
            if (grab) plan.notes.Add("그랩패스(굴절/블러) → 반투명 근사");

            plan.cull = p.F("_Cull", 2f);
            plan.cutoff = p.F("_Cutoff", 0.5f);
            bool transparent = plan.blend >= Blend.Alpha;
            if (transparent && rq > 2500) plan.queueOffset = Mathf.Clamp(rq - 3000, -50, 50);

            // 스텐실로만 보이는 머티리얼(앞머리 너머로 눈 보이기 등)은 URP 기본 셰이더로 재현할 수 없다 → 투명 처리
            float stencilComp = p.F("_StencilCompareFunction", 8f);
            if (stencilComp != 0f && stencilComp != 8f)
            {
                MakeInvisible(plan, $"스텐실 비교({stencilComp}) 전용 → 보이지 않게");
                return plan;
            }

            Texture main = p.T("_MainTex");
            Color color = p.C("_Color", Color.white);

            // 데칼만으로 그리는 머티리얼 (도트 사이트 점, 조준경 렌더 텍스처)
            Texture decal = p.T("_DecalTexture");
            if (main == null && p.F("_DecalEnabled") > 0f && decal != null)
            {
                PlanDecal(p, plan, decal);
                return plan;
            }

            // 색 보정
            bool adjust = p.F("_MainColorAdjustToggle") > 0f;
            float gamma = p.F("_MainGamma", 1f), sat = p.F("_Saturation"), bright = p.F("_MainBrightness");
            if (adjust && Mathf.Approximately(gamma, 1f) && sat == 0f && bright == 0f) adjust = false;
            if (adjust && p.T("_MainColorAdjustTexture") != null) plan.notes.Add("색 보정 마스크 무시");
            if (adjust && p.F("_MainHueShiftToggle") > 0f && p.F("_MainHueShift") != 0f) plan.notes.Add("색조 이동 무시");
            Func<Vector3, Vector3> colorFn = null;
            if (adjust) colorFn = c => { Adjust(ref c, gamma, sat, bright); return c; };

            // 알파: 메인 알파 × 색 알파 → 마스크 → _AlphaMod
            Texture mask = p.F("_MainAlphaMaskMode") > 0f ? p.T("_AlphaMask") : null;
            Texture clip = p.T("_ClippingMask");
            float alphaMod = p.F("_AlphaMod");
            bool needAlpha = plan.blend != Blend.Opaque && plan.blend != Blend.Multiply;
            bool bakeAlpha = needAlpha && (mask != null || clip != null || (alphaMod != 0f && main != null));
            Func<float, float, bool, float> alphaFn = (a, mv, has) => AlphaFromMask(p, a, mv, has);

            if (needAlpha && !bakeAlpha && main == null)
                color.a = Mathf.Clamp01(AlphaFromMask(p, color.a, 1f, mask != null) + alphaMod);
            if (adjust && main == null)
            {
                color = ApplyColorFn(color, colorFn);
                plan.notes.Add("색 보정 → 색상");
            }

            SetBase(plan, p, main, mask != null ? "_AlphaMask" : clip != null ? "_ClippingMask" : null, color);
            if ((adjust && main != null) || bakeAlpha)
            {
                QueueBaseBake(plan, p, folder, main, mask, "_AlphaMask", clip, p.F("_Inverse_Clipping") > 0f, color,
                              adjust && main != null ? colorFn : null, alphaFn, bakeAlpha, alphaMod,
                              $"poi|{adjust}|{gamma}|{sat}|{bright}|{p.F("_MainAlphaMaskMode")}|{p.F("_AlphaMaskBlendStrength", 1f)}|{p.F("_AlphaMaskValue")}|{p.F("_AlphaMaskInvert")}");
                if (adjust && main != null) plan.notes.Add("색 보정 굽기");
                if (bakeAlpha) plan.notes.Add("알파 마스크 굽기");
            }

            // 노멀
            SetBump(plan, p.T("_BumpMap"), p.F("_BumpScale", 1f));

            // 금속/스무스니스 (Mochie BRDF)
            if (p.F("_MochieBRDF") > 0f)
            {
                float metalMul = p.F("_MochieMetallicMultiplier", 1f), smoothMul = p.F("_MochieRoughnessMultiplier", 1f);
                Texture pbr = p.T("_MochieMetallicMaps");
                plan.smoothness = smoothMul;
                if (pbr != null)
                {
                    int mc = (int)p.F("_MochieMetallicMapsMetallicChannel", 0f), sc = (int)p.F("_MochieMetallicMapsRoughnessChannel", 1f);
                    bool mi = p.F("_MochieMetallicMapInvert") > 0f, si = p.F("_MochieRoughnessMapInvert") > 0f;
                    QueueMetalBake(plan, folder, pbr, mc, mi, metalMul, 0f, pbr, sc, si);
                }
                else plan.metallic = metalMul;
            }
            else
            {
                plan.metallic = 0f;
                plan.smoothness = 0.2f; // 툰 셰이딩: 반사 없음 → 무광에 가깝게
            }

            // 디테일 그림자 맵이 AO 텍스처면 오클루전으로 (ENO3D 의 마스크용 맵은 제외)
            Texture ds = p.T("_LightingDetailShadowMaps");
            if (ds != null && (ds.name.IndexOf("occlusion", StringComparison.OrdinalIgnoreCase) >= 0 || ds.name.EndsWith("_AO", StringComparison.OrdinalIgnoreCase)))
            {
                plan.occlusion = ds;
                plan.occlusionStrength = Mathf.Clamp01(p.F("_LightingDetailShadowStrengthR", 1f));
            }

            // 발광
            if (p.F("_EnableEmission") > 0f)
            {
                Color ec = p.C("_EmissionColor", Color.white);
                float es = p.F("_EmissionStrength", 1f);
                plan.emission = new Color(ec.r * es, ec.g * es, ec.b * es, 1f);
                plan.emissionMap = p.T("_EmissionMap");
                if (p.T("_EmissionMask") != null) plan.notes.Add("발광 마스크 무시");
            }

            // 빛을 받지 않는 오버레이: 곱하기/더하기, 텍스처 없는 검은 반투명
            bool blackOverlay = transparent && main == null && color.maxColorComponent < 0.02f && plan.emission.maxColorComponent <= 0f;
            plan.kind = plan.blend == Blend.Multiply || plan.blend == Blend.Additive || blackOverlay ? Kind.Unlit : Kind.Lit;
            if (plan.blend == Blend.Multiply && src == 2f && dst == 3f)
                plan.baseColor = new Color(Mathf.Min(1f, color.r * 2f), Mathf.Min(1f, color.g * 2f), Mathf.Min(1f, color.b * 2f), 1f);

            if (p.F("_EnableOutlines") > 0f) plan.notes.Add("아웃라인 무시");
            if (p.F("_MatcapEnable") > 0f) plan.notes.Add("매트캡 무시");
            return plan;
        }

        // Poiyomi 데칼 UV: decalUV = (uv - (pos - scale/2)) / scale, 그다음 _DecalTexture_ST
        static void PlanDecal(Props p, Plan plan, Texture decal)
        {
            Color dc = p.C("_DecalColor", Color.white);
            Vector2 pos = (Vector4)p.C("_DecalPosition", new Color(0.5f, 0.5f, 0f, 0f));
            Vector2 scale = (Vector4)p.C("_DecalScale", new Color(1f, 1f, 0f, 0f));
            if (scale.x == 0f) scale.x = 1f;
            if (scale.y == 0f) scale.y = 1f;
            Vector2 st = p.S("_DecalTexture"), so = p.O("_DecalTexture");
            plan.kind = Kind.Unlit;
            plan.baseMap = decal;
            plan.baseScale = new Vector2(st.x / scale.x, st.y / scale.y);
            plan.baseOffset = new Vector2(so.x - (pos.x - scale.x * 0.5f) / scale.x * st.x, so.y - (pos.y - scale.y * 0.5f) / scale.y * st.y);
            bool opaque = plan.blend == Blend.Opaque || plan.blend == Blend.Cutout;
            if (opaque)
            {
                plan.blend = Blend.Opaque;
                plan.baseColor = new Color(dc.r, dc.g, dc.b, 1f);
            }
            else
            {
                float strength = Mathf.Max(1f, p.F("_DecalEmissionStrength", 1f));
                plan.blend = Blend.Additive;
                plan.baseColor = new Color(dc.r * strength, dc.g * strength, dc.b * strength, 1f);
            }
            // 데칼은 반복되지 않는다 → 원본 텍스처(VFX 원형 등)를 Clamp 로
            if (decal is Texture2D && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(decal)) is TextureImporter ti && ti.wrapMode != TextureWrapMode.Clamp)
            {
                ti.wrapMode = TextureWrapMode.Clamp;
                ti.SaveAndReimport();
                plan.notes.Add($"{decal.name} 반복→Clamp");
            }
            plan.notes.Add(opaque ? "데칼 → 언릿 텍스처" : "데칼 → 언릿 가산 (시차 깊이 없음)");
        }

        static float AlphaFromMask(Props p, float alpha, float maskValue, bool hasMask)
        {
            int mode = (int)p.F("_MainAlphaMaskMode");
            if (mode == 0) return alpha;
            bool inv = p.F("_AlphaMaskInvert") > 0f;
            float v = p.F("_AlphaMaskValue");
            float m = Mathf.Clamp01((hasMask ? maskValue : 1f) * p.F("_AlphaMaskBlendStrength", 1f) + (inv ? -v : v));
            if (inv) m = 1f - m;
            return CombineAlpha(mode, alpha, m);
        }

        static float CombineAlpha(int mode, float alpha, float m) => mode switch
        {
            1 => m,
            2 => alpha * m,
            3 => Mathf.Clamp01(alpha + m),
            4 => Mathf.Clamp01(alpha - m),
            _ => alpha,
        };

        // Poiyomi 색 보정 (선형 공간): 감마 → 채도(휘도 0.3/0.59/0.11 쪽으로) → 밝기(×(1+b), 0~1)
        static void Adjust(ref Vector3 c, float gamma, float sat, float bright)
        {
            if (gamma != 1f) c = new Vector3(Mathf.Pow(Mathf.Abs(c.x), gamma), Mathf.Pow(Mathf.Abs(c.y), gamma), Mathf.Pow(Mathf.Abs(c.z), gamma));
            float lum = c.x * 0.3f + c.y * 0.59f + c.z * 0.11f;
            c += (new Vector3(lum, lum, lum) - c) * -sat;
            c *= bright + 1f;
            c = new Vector3(Mathf.Clamp01(c.x), Mathf.Clamp01(c.y), Mathf.Clamp01(c.z));
        }

        // ---------------- lilToon ----------------

        static Plan MakeLilPlan(Material m, string path, Props p, string guid)
        {
            var plan = new Plan { mat = m, path = path, source = "lilToon", kind = Kind.Lit };
            string folder = BakedFolder(path);
            string variant = "?";
            if (guid != null && LilShaders.TryGetValue(guid, out var info))
            {
                plan.blend = info.blend;
                variant = info.name;
            }
            else
            {
                int tm = (int)p.F("_TransparentMode");
                plan.blend = tm == 0 ? Blend.Opaque : tm == 1 || tm == 5 ? Blend.Cutout : Blend.Alpha;
                plan.notes.Add($"셰이더 GUID 미상 → _TransparentMode {tm}");
            }
            if (variant.EndsWith("_o")) plan.notes.Add("아웃라인 무시");
            if (variant.Contains("fur") || variant.Contains("gem") || variant.Contains("ref") || variant.Contains("overlay")) plan.notes.Add($"{variant} → 근사");

            if (p.F("_Invisible") > 0f)
            {
                MakeInvisible(plan, "lilToon 숨김(_Invisible)");
                return plan;
            }

            plan.cull = p.F("_Cull", 2f);
            plan.cutoff = p.F("_Cutoff", 0.5f);
            if (plan.blend >= Blend.Alpha && m.renderQueue > 2500) plan.queueOffset = Mathf.Clamp(m.renderQueue - 3000, -50, 50);

            Texture main = p.T("_MainTex");
            Color color = p.C("_Color", Color.white);

            // 색 보정 (HSV/감마)
            Vector4 hsvg = p.C("_MainTexHSVG", new Color(0f, 1f, 1f, 1f));
            bool adjust = Mathf.Abs(hsvg.x) > 1e-4f || Mathf.Abs(hsvg.y - 1f) > 1e-4f || Mathf.Abs(hsvg.z - 1f) > 1e-4f || Mathf.Abs(hsvg.w - 1f) > 1e-4f;
            Func<Vector3, Vector3> colorFn = adjust ? (c => LilTone(c, hsvg)) : null;
            if (adjust && p.T("_MainColorAdjustMask") != null) plan.notes.Add("색 보정 마스크 무시");
            if (p.F("_MainGradationStrength") > 0f) plan.notes.Add("그라데이션 무시");
            if (p.F("_UseMain2ndTex") > 0f || p.F("_UseMain3rdTex") > 0f) plan.notes.Add("2/3번째 레이어 텍스처 무시");

            // 알파 마스크: saturate(tex.r × 배율 + 값) → 교체/곱/더하기/빼기 (불투명 셰이더에선 lilToon 도 무시)
            int maskMode = (int)p.F("_AlphaMaskMode");
            float maskScale = p.F("_AlphaMaskScale", 1f), maskValue = p.F("_AlphaMaskValue");
            bool needAlpha = plan.blend != Blend.Opaque;
            Texture mask = needAlpha && maskMode > 0 ? p.T("_AlphaMask") : null;
            Func<float, float, bool, float> alphaFn = (a, mv, has) =>
                maskMode == 0 ? a : CombineAlpha(maskMode, a, Mathf.Clamp01((has ? mv : 1f) * maskScale + maskValue));
            bool bakeAlpha = mask != null;
            if (needAlpha && !bakeAlpha && maskMode > 0) color.a = alphaFn(color.a, 1f, false);
            if (adjust && main == null)
            {
                color = ApplyColorFn(color, colorFn);
                plan.notes.Add("색 보정 → 색상");
            }

            SetBase(plan, p, main, mask != null ? "_AlphaMask" : null, color);
            if ((adjust && main != null) || bakeAlpha)
            {
                QueueBaseBake(plan, p, folder, main, mask, "_AlphaMask", null, false, color, adjust && main != null ? colorFn : null,
                              alphaFn, bakeAlpha, 0f, $"lil|{hsvg}|{maskMode}|{maskScale}|{maskValue}");
                if (adjust && main != null) plan.notes.Add("색 보정 굽기");
                if (bakeAlpha) plan.notes.Add("알파 마스크 굽기");
            }

            if (p.F("_UseBumpMap") > 0f) SetBump(plan, p.T("_BumpMap"), p.F("_BumpScale", 1f));

            // 반사: 금속 = _Metallic × 금속맵.r, 스무스니스 = _Smoothness × 스무스니스맵.r
            // (Roughness 맵을 꽂아 둔 경우가 흔해서 이름에 rough 가 있으면 뒤집는다. 스무스니스맵이 없고 반사 색 맵이 Roughness 면 그것을 쓴다)
            if (p.F("_UseReflection") > 0f)
            {
                Texture metalTex = p.T("_MetallicGlossMap"), smoothTex = p.T("_SmoothnessTex");
                if (smoothTex == null && IsRough(p.T("_ReflectionColorTex")))
                {
                    smoothTex = p.T("_ReflectionColorTex");
                    plan.notes.Add("반사 색 맵(Roughness) → 스무스니스");
                }
                bool smoothInv = IsRough(smoothTex);
                if (smoothInv) plan.notes.Add("Roughness 반전");
                float metal = p.F("_Metallic", 0f);
                plan.smoothness = p.F("_Smoothness", 1f);
                if (metalTex != null || smoothTex != null) QueueMetalBake(plan, folder, metalTex, 0, false, metal, metal, smoothTex, 0, smoothInv);
                else plan.metallic = metal;
            }
            else
            {
                plan.metallic = 0f;
                plan.smoothness = 0.2f; // 반사를 끈 lilToon: 툰 음영만 → 무광에 가깝게
            }

            // 발광: 색 × 색 알파 × _EmissionBlend × 맵
            if (p.F("_UseEmission") > 0f)
            {
                Color ec = p.C("_EmissionColor", Color.white);
                float strength = ec.a * p.F("_EmissionBlend", 1f);
                plan.emission = new Color(ec.r * strength, ec.g * strength, ec.b * strength, 1f);
                plan.emissionMap = p.T("_EmissionMap");
                if (p.T("_EmissionBlendMask") != null) plan.notes.Add("발광 마스크 무시");
            }
            if (p.F("_UseEmission2nd") > 0f) plan.notes.Add("2번째 발광 무시");
            if (p.F("_UseMatCap") > 0f) plan.notes.Add("매트캡 무시");
            return plan;
        }

        static bool IsRough(Texture t) => t != null && t.name.IndexOf("rough", StringComparison.OrdinalIgnoreCase) >= 0;

        // lilToon lilToneCorrection: 감마 → HSV(색조 더하기, 채도·명도 곱하기)
        static Vector3 LilTone(Vector3 c, Vector4 hsvg)
        {
            c = new Vector3(Mathf.Pow(Mathf.Abs(c.x), hsvg.w), Mathf.Pow(Mathf.Abs(c.y), hsvg.w), Mathf.Pow(Mathf.Abs(c.z), hsvg.w));
            Color.RGBToHSV(new Color(c.x, c.y, c.z), out float h, out float s, out float v);
            h = Mathf.Repeat(h + hsvg.x, 1f);
            Color r = Color.HSVToRGB(h, Mathf.Clamp01(s * hsvg.y), Mathf.Clamp01(v * hsvg.z), false);
            return new Vector3(r.r, r.g, r.b);
        }

        // ---------------- 레거시/모바일 파티클 ----------------

        static Plan MakeLegacyParticlePlan(Material m, string path, Props p)
        {
            string n = m.shader.name;
            var plan = new Plan { mat = m, path = path, source = "레거시 파티클", kind = Kind.Particles, cull = 0f };
            plan.blend = n.Contains("Additive") ? Blend.Additive : n.Contains("Premultiply") ? Blend.Premultiply : n.Contains("Multiply") ? Blend.Multiply : Blend.Alpha;
            plan.baseMap = p.T("_MainTex");
            plan.baseScale = p.S("_MainTex");
            plan.baseOffset = p.O("_MainTex");
            // 레거시 파티클은 _TintColor × 2, 모바일 파티클은 색 없음
            if (p.c.TryGetValue("_TintColor", out Color tint)) plan.baseColor = new Color(tint.r * 2f, tint.g * 2f, tint.b * 2f, Mathf.Min(1f, tint.a * 2f));
            if (n.Contains("Soft")) plan.notes.Add("소프트 → 일반 가산");
            if (n.Contains("Double")) plan.notes.Add("2배 곱하기 → 곱하기");
            return plan;
        }

        // ---------------- 공용 계획 도우미 ----------------

        static void MakeInvisible(Plan plan, string note)
        {
            plan.kind = Kind.Unlit;
            plan.blend = Blend.Alpha;
            plan.baseColor = new Color(0f, 0f, 0f, 0f);
            plan.notes.Add(note);
        }

        static void SetBase(Plan plan, Props p, Texture main, string maskProp, Color color)
        {
            plan.baseMap = main;
            plan.baseScale = main != null ? p.S("_MainTex") : maskProp != null ? p.S(maskProp) : Vector2.one;
            plan.baseOffset = main != null ? p.O("_MainTex") : maskProp != null ? p.O(maskProp) : Vector2.zero;
            plan.baseColor = color;
        }

        static void SetBump(Plan plan, Texture bump, float scale)
        {
            if (bump == null) return;
            plan.bumpMap = bump;
            plan.bumpScale = scale;
            EnsureNormalMap(bump);
        }

        static Color ApplyColorFn(Color gammaColor, Func<Vector3, Vector3> fn)
        {
            Color lin = gammaColor.linear;
            Vector3 c = fn(new Vector3(lin.r, lin.g, lin.b));
            return new Color(Mathf.LinearToGammaSpace(c.x), Mathf.LinearToGammaSpace(c.y), Mathf.LinearToGammaSpace(c.z), gammaColor.a);
        }

        static void QueueBaseBake(Plan plan, Props p, string folder, Texture main, Texture mask, string maskProp, Texture clip, bool invClip, Color color,
                                  Func<Vector3, Vector3> colorFn, Func<float, float, bool, float> alphaFn, bool bakeAlpha, float alphaMod, string paramKey)
        {
            Texture sizeRef = main != null ? main : (mask != null ? mask : clip);
            Vector2 bs = plan.baseScale, bo = plan.baseOffset;
            Vector2 ks = p.S(maskProp), ko = p.O(maskProp), cs = p.S("_ClippingMask"), co = p.O("_ClippingMask");
            string key = $"base|{Guid(main)}|{Guid(mask)}|{Guid(clip)}|{color}|{bakeAlpha}|{alphaMod}|{paramKey}|{colorFn != null}";
            plan.baseBake = AddBake(key, $"{folder}/{SafeName(plan.mat.name)}_BaseMap.png", true, bakeAlpha, sizeRef,
                () => BakeBase(main, sizeRef, bs, bo, mask, ks, ko, clip, cs, co, invClip, color, colorFn, alphaFn, bakeAlpha, alphaMod));
            // 메인 텍스처가 있으면 색까지 구웠으므로 흰색, 없으면 색은 그대로(알파만 구움)
            plan.baseColor = main != null ? Color.white : new Color(color.r, color.g, color.b, 1f);
        }

        static void QueueMetalBake(Plan plan, string folder, Texture metalTex, int metalCh, bool metalInv, float metalMul, float metalConst,
                                   Texture smoothTex, int smoothCh, bool smoothInv)
        {
            Texture named = metalTex != null ? metalTex : smoothTex;
            string key = $"metal|{Guid(metalTex)}|{metalCh}|{metalInv}|{metalMul}|{metalConst}|{Guid(smoothTex)}|{smoothCh}|{smoothInv}";
            plan.metalBake = AddBake(key, $"{folder}/{SafeName(named.name)}_URPMetal.png", false, true, named,
                () => BakeMetal(metalTex, metalCh, metalInv, metalMul, metalConst, smoothTex, smoothCh, smoothInv));
        }

        // ---------------- 굽기 ----------------

        static string AddBake(string key, string path, bool srgb, bool alpha, Texture source, Func<(Color32[], int, int)> make)
        {
            if (_bakes.TryGetValue(key, out Bake existing)) return existing.path;
            // 같은 이름이 다른 키로 이미 쓰였으면 번호를 붙인다
            string unique = path;
            for (int i = 2; _bakes.Values.Any(b => b.path == unique); i++) unique = path.Replace(".png", $"_{i}.png");
            _bakes[key] = new Bake { path = unique, make = make, srgb = srgb, alpha = alpha, source = source };
            return unique;
        }

        static (Color32[], int, int) BakeBase(Texture main, Texture sizeRef, Vector2 bs, Vector2 bo, Texture mask, Vector2 ks, Vector2 ko,
                                              Texture clip, Vector2 cs, Vector2 co, bool invClip, Color color,
                                              Func<Vector3, Vector3> colorFn, Func<float, float, bool, float> alphaFn, bool bakeAlpha, float alphaMod)
        {
            var (mpx, w, h) = ReadPixels(main != null ? main : sizeRef);
            Color32[] kpx = null, cpx = null;
            int kw = 0, kh = 0, cw = 0, ch = 0;
            if (mask != null) (kpx, kw, kh) = ReadPixels(mask);
            if (clip != null) (cpx, cw, ch) = ReadPixels(clip);

            Color lc = color.linear;
            float[] toLin = SrgbToLinearLut();
            var outPx = new Color32[w * h];
            for (int y = 0; y < h; y++)
            {
                float tv = (y + 0.5f) / h;
                for (int x = 0; x < w; x++)
                {
                    int i = y * w + x;
                    Color32 s = mpx[i];
                    float a = main != null ? s.a / 255f * color.a : color.a;
                    Vector3 c = main != null ? new Vector3(toLin[s.r] * lc.r, toLin[s.g] * lc.g, toLin[s.b] * lc.b) : Vector3.one; // 메인이 없으면 색은 _BaseColor 로
                    if (colorFn != null) c = colorFn(c);

                    if (bakeAlpha)
                    {
                        // 베이스 텍셀 → 메시 UV → 마스크 텍셀
                        float tu = (x + 0.5f) / w;
                        float u = (tu - bo.x) / bs.x, v = (tv - bo.y) / bs.y;
                        if (kpx != null)
                        {
                            float m = (kw == w && kh == h && ks == bs && ko == bo) ? kpx[i].r / 255f : Sample(kpx, kw, kh, u * ks.x + ko.x, v * ks.y + ko.y, 0);
                            a = alphaFn(a, m, true);
                        }
                        else a = alphaFn(a, 1f, false);
                        if (cpx != null)
                        {
                            float m = (cw == w && ch == h && cs == bs && co == bo) ? cpx[i].r / 255f : Sample(cpx, cw, ch, u * cs.x + co.x, v * cs.y + co.y, 0);
                            a *= invClip ? 1f - m : m;
                        }
                        a = Mathf.Clamp01(a + alphaMod);
                    }

                    byte ab = (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f);
                    outPx[i] = main != null ? new Color32(LinToSrgb(c.x), LinToSrgb(c.y), LinToSrgb(c.z), ab) : new Color32(255, 255, 255, ab);
                }
            }
            return (outPx, w, h);
        }

        // URP 금속 맵: R(=G=B) 금속, A 스무스니스. 금속/스무스니스 원본이 서로 다른 텍스처(크기)여도 된다
        static (Color32[], int, int) BakeMetal(Texture metalTex, int metalCh, bool metalInv, float metalMul, float metalConst,
                                               Texture smoothTex, int smoothCh, bool smoothInv)
        {
            Color32[] mpx = null, spx = null;
            int mw = 0, mh = 0, sw = 0, sh = 0;
            if (metalTex != null) (mpx, mw, mh) = ReadPixels(metalTex);
            if (smoothTex != null)
            {
                if (smoothTex == metalTex) (spx, sw, sh) = (mpx, mw, mh);
                else (spx, sw, sh) = ReadPixels(smoothTex);
            }
            int w = Mathf.Max(mw, sw), h = Mathf.Max(mh, sh);
            var outPx = new Color32[w * h];
            for (int y = 0; y < h; y++)
                for (int x = 0; x < w; x++)
                {
                    float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                    float m = mpx == null ? metalConst : (mw == w && mh == h ? Channel(mpx[y * w + x], metalCh) : Sample(mpx, mw, mh, u, v, metalCh));
                    if (mpx != null)
                    {
                        if (metalInv) m = 1f - m;
                        m *= metalMul;
                    }
                    float s = spx == null ? 1f : (sw == w && sh == h ? Channel(spx[y * w + x], smoothCh) : Sample(spx, sw, sh, u, v, smoothCh));
                    if (spx != null && smoothInv) s = 1f - s;
                    byte mb = (byte)Mathf.RoundToInt(Mathf.Clamp01(m) * 255f);
                    outPx[y * w + x] = new Color32(mb, mb, mb, (byte)Mathf.RoundToInt(Mathf.Clamp01(s) * 255f));
                }
            return (outPx, w, h);
        }

        static float Channel(Color32 c, int ch) => ch switch { 0 => c.r / 255f, 1 => c.g / 255f, 2 => c.b / 255f, 3 => c.a / 255f, _ => 1f };

        static float Sample(Color32[] px, int w, int h, float u, float v, int ch)
        {
            if (ch > 3) return 1f;
            u -= Mathf.Floor(u);
            v -= Mathf.Floor(v);
            float fx = u * w - 0.5f, fy = v * h - 0.5f;
            int x0 = Mathf.FloorToInt(fx), y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0, ty = fy - y0;
            int x1 = ((x0 + 1) % w + w) % w, y1 = ((y0 + 1) % h + h) % h;
            x0 = (x0 % w + w) % w;
            y0 = (y0 % h + h) % h;
            float a = Mathf.Lerp(Channel(px[y0 * w + x0], ch), Channel(px[y0 * w + x1], ch), tx);
            float b = Mathf.Lerp(Channel(px[y1 * w + x0], ch), Channel(px[y1 * w + x1], ch), tx);
            return Mathf.Lerp(a, b, ty);
        }

        static float[] _srgbLut;
        static float[] SrgbToLinearLut()
        {
            if (_srgbLut != null) return _srgbLut;
            _srgbLut = new float[256];
            for (int i = 0; i < 256; i++) _srgbLut[i] = Mathf.GammaToLinearSpace(i / 255f);
            return _srgbLut;
        }

        static byte[] _linLut;
        static byte LinToSrgb(float v)
        {
            if (_linLut == null)
            {
                _linLut = new byte[4097];
                for (int i = 0; i <= 4096; i++) _linLut[i] = (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(i / 4096f) * 255f);
            }
            return _linLut[Mathf.Clamp(Mathf.RoundToInt(v * 4096f), 0, 4096)];
        }

        // 원본 파일을 직접 디코드 (임포트 설정의 크기 제한/압축과 무관, 원본 해상도). PNG/JPG 가 아니면 렌더 텍스처로 복사
        static (Color32[], int, int) ReadPixels(Texture t)
        {
            string path = AssetDatabase.GetAssetPath(t);
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
            {
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
                tex.LoadImage(File.ReadAllBytes(Path.Combine(ProjectRoot, path)), false);
                Color32[] px = tex.GetPixels32();
                TextureFormat fmt = tex.format;
                if (fmt == TextureFormat.R8 || fmt == TextureFormat.R16 || fmt == TextureFormat.RFloat || fmt == TextureFormat.RHalf)
                    for (int i = 0; i < px.Length; i++) px[i] = new Color32(px[i].r, px[i].r, px[i].r, 255);
                else if (fmt == TextureFormat.Alpha8)
                    for (int i = 0; i < px.Length; i++) px[i] = new Color32(px[i].a, px[i].a, px[i].a, 255);
                int w = tex.width, h = tex.height;
                UnityEngine.Object.DestroyImmediate(tex);
                return (px, w, h);
            }

            bool srgb = AssetImporter.GetAtPath(path) is TextureImporter ti && ti.sRGBTexture;
            var rt = RenderTexture.GetTemporary(t.width, t.height, 0, RenderTextureFormat.ARGB32, srgb ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            Graphics.Blit(t, rt);
            RenderTexture prev = RenderTexture.active;
            RenderTexture.active = rt;
            var read = new Texture2D(t.width, t.height, TextureFormat.RGBA32, false, !srgb);
            read.ReadPixels(new Rect(0, 0, t.width, t.height), 0, 0);
            RenderTexture.active = prev;
            RenderTexture.ReleaseTemporary(rt);
            Color32[] result = read.GetPixels32();
            UnityEngine.Object.DestroyImmediate(read);
            return (result, t.width, t.height);
        }

        static void WritePng(string assetPath, Color32[] px, int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
            tex.SetPixels32(px);
            string full = Path.Combine(ProjectRoot, assetPath);
            Directory.CreateDirectory(Path.GetDirectoryName(full));
            File.WriteAllBytes(full, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);
        }

        static void ConfigureImporter(Bake b)
        {
            if (!(AssetImporter.GetAtPath(b.path) is TextureImporter ti)) { _log.AppendLine($"no importer {b.path}"); return; }
            var src = b.source != null ? AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(b.source)) as TextureImporter : null;
            ti.textureType = TextureImporterType.Default;
            ti.sRGBTexture = b.srgb;
            ti.alphaSource = TextureImporterAlphaSource.FromInput;
            ti.alphaIsTransparency = b.srgb && b.alpha;
            ti.mipmapEnabled = true;
            if (src != null)
            {
                ti.maxTextureSize = src.maxTextureSize;
                ti.textureCompression = src.textureCompression;
                ti.wrapMode = src.wrapMode;
                ti.filterMode = src.filterMode;
                ti.anisoLevel = src.anisoLevel;
            }
            ti.SaveAndReimport();
        }

        static void EnsureNormalMap(Texture t)
        {
            if (AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(t)) is TextureImporter ti && ti.textureType != TextureImporterType.NormalMap)
            {
                ti.textureType = TextureImporterType.NormalMap;
                ti.SaveAndReimport();
                _log.AppendLine($"노멀맵 임포트 타입 수정: {t.name}");
            }
        }

        // ---------------- 적용 ----------------

        static void Apply(Plan plan)
        {
            if (plan.kind == Kind.Upgrade)
            {
                MaterialUpgrader.Upgrade(plan.mat, plan.upgrader, MaterialUpgrader.UpgradeFlags.None);
                EditorUtility.SetDirty(plan.mat);
                return;
            }

            string shaderName = plan.kind switch { Kind.Unlit => UnlitShader, Kind.Particles => ParticlesShader, _ => LitShader };
            var m = new Material(Shader.Find(shaderName)) { name = plan.mat.name };

            bool transparent = plan.blend >= Blend.Alpha;
            m.SetFloat("_Surface", transparent ? 1f : 0f);
            m.SetFloat("_Blend", plan.blend switch { Blend.Premultiply => 1f, Blend.Additive => 2f, Blend.Multiply => 3f, _ => 0f });
            m.SetFloat("_AlphaClip", plan.blend == Blend.Cutout ? 1f : 0f);
            m.SetFloat("_Cutoff", plan.cutoff);
            m.SetFloat("_Cull", plan.cull);
            m.SetFloat("_QueueOffset", plan.queueOffset);

            Texture baseMap = plan.baseBake != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(plan.baseBake) : plan.baseMap;
            m.SetTexture("_BaseMap", baseMap);
            m.SetTextureScale("_BaseMap", plan.baseScale);
            m.SetTextureOffset("_BaseMap", plan.baseOffset);
            m.SetColor("_BaseColor", plan.baseColor);

            if (plan.kind == Kind.Lit)
            {
                m.SetFloat("_WorkflowMode", 1f);
                if (plan.bumpMap != null)
                {
                    m.SetTexture("_BumpMap", plan.bumpMap);
                    m.SetFloat("_BumpScale", plan.bumpScale);
                }
                if (plan.metalBake != null) m.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(plan.metalBake));
                m.SetFloat("_Metallic", plan.metallic);
                m.SetFloat("_Smoothness", plan.smoothness);
                m.SetFloat("_SmoothnessTextureChannel", 0f);
                if (plan.occlusion != null)
                {
                    m.SetTexture("_OcclusionMap", plan.occlusion);
                    m.SetFloat("_OcclusionStrength", plan.occlusionStrength);
                }
                bool emissive = plan.emission.maxColorComponent > 0f;
                m.SetColor("_EmissionColor", emissive ? plan.emission : Color.black);
                m.SetTexture("_EmissionMap", emissive ? plan.emissionMap : null);
                m.globalIlluminationFlags = emissive ? MaterialGlobalIlluminationFlags.BakedEmissive : MaterialGlobalIlluminationFlags.EmissiveIsBlack;
            }

            // 기존 에셋(GUID·하위 에셋 ID 유지)에 새 머티리얼 내용을 통째로 덮어쓴다 → 원래 셰이더의 수천 개 속성이 정리된다
            EditorUtility.CopySerialized(m, plan.mat);
            UnityEngine.Object.DestroyImmediate(m);
            Validate(plan.mat, plan.kind switch { Kind.Unlit => "UnlitShader", Kind.Particles => "ParticlesUnlitShader", _ => "LitShader" });
            EditorUtility.SetDirty(plan.mat);
        }

        // URP 머티리얼 인스펙터와 같은 키워드/블렌드/렌더 큐 설정 (ShaderGUI.ValidateMaterial, 클래스가 internal 이라 TypeCache 로 찾음)
        static void Validate(Material m, string guiName)
        {
            string typeName = "UnityEditor.Rendering.Universal.ShaderGUI." + guiName;
            Type type = null;
            foreach (Type t in TypeCache.GetTypesDerivedFrom<ShaderGUI>())
                if (t.FullName == typeName) { type = t; break; }
            if (type == null) { _log.AppendLine($"ShaderGUI 없음: {typeName}"); return; }
            var gui = (ShaderGUI)Activator.CreateInstance(type, true);
            gui.ValidateMaterial(m);
        }

        // URP 의 빌트인 → URP 업그레이더 목록 (Edit > Rendering > Materials 메뉴와 같은 것, 레지스트리가 internal 이라 리플렉션)
        static List<MaterialUpgrader> BuiltinUpgraders()
        {
            Type reg = typeof(MaterialUpgrader).Assembly.GetType("UnityEditor.Rendering.MaterialUpgraderRegistry");
            object instance = reg?.GetProperty("instance", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)?.GetValue(null);
            MethodInfo get = reg?.GetMethod("GetMaterialUpgradersForPipeline", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (instance == null || get == null) { _log.AppendLine("URP 업그레이더 목록을 찾지 못함 (빌트인 셰이더 변환 생략)"); return null; }
            return get.Invoke(instance, new object[] { typeof(UniversalRenderPipelineAsset) }) as List<MaterialUpgrader>;
        }

        // ---------------- 읽기 / 백업 ----------------

        static Props Read(Material m)
        {
            var p = new Props();
            var so = new SerializedObject(m);
            SerializedProperty saved = so.FindProperty("m_SavedProperties");
            SerializedProperty texEnvs = saved.FindPropertyRelative("m_TexEnvs");
            for (int i = 0; i < texEnvs.arraySize; i++)
            {
                SerializedProperty e = texEnvs.GetArrayElementAtIndex(i);
                SerializedProperty second = e.FindPropertyRelative("second");
                var tex = second.FindPropertyRelative("m_Texture").objectReferenceValue as Texture;
                if (tex == null) continue;
                p.tex[e.FindPropertyRelative("first").stringValue] = (tex, second.FindPropertyRelative("m_Scale").vector2Value, second.FindPropertyRelative("m_Offset").vector2Value);
            }
            SerializedProperty floats = saved.FindPropertyRelative("m_Floats");
            for (int i = 0; i < floats.arraySize; i++)
            {
                SerializedProperty e = floats.GetArrayElementAtIndex(i);
                p.f[e.FindPropertyRelative("first").stringValue] = e.FindPropertyRelative("second").floatValue;
            }
            SerializedProperty colors = saved.FindPropertyRelative("m_Colors");
            for (int i = 0; i < colors.arraySize; i++)
            {
                SerializedProperty e = colors.GetArrayElementAtIndex(i);
                p.c[e.FindPropertyRelative("first").stringValue] = e.FindPropertyRelative("second").colorValue;
            }
            return p;
        }

        // 셰이더 파일이 없으면 API 로 GUID 를 알 수 없으므로 에셋 YAML 에서 그 머티리얼 문서의 m_Shader 를 읽는다
        static string ShaderGuid(Material m, string path)
        {
            if (m.shader != null && m.shader.name != "Hidden/InternalErrorShader")
                return AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(m.shader));
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(m, out string _, out long localId)) return null;
            if (!_fileText.TryGetValue(path, out string text)) _fileText[path] = text = File.ReadAllText(Path.Combine(ProjectRoot, path));
            int start = text.IndexOf($"--- !u!21 &{localId}\n", StringComparison.Ordinal);
            if (start < 0) start = text.IndexOf($"--- !u!21 &{localId}\r", StringComparison.Ordinal);
            if (start < 0) return null;
            int end = text.IndexOf("--- !u!", start + 10, StringComparison.Ordinal);
            string doc = end < 0 ? text.Substring(start) : text.Substring(start, end - start);
            Match match = Regex.Match(doc, @"m_Shader: \{fileID: -?\d+, guid: ([0-9a-f]{32})");
            return match.Success ? match.Groups[1].Value : null;
        }

        static string Guid(UnityEngine.Object o) => o == null ? "-" : AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(o));

        // 원본 파일(.mat / 하위 머티리얼이 든 .asset)을 프로젝트 밖 AssetBackups/ 로 복사
        static string BackupFiles(IEnumerable<string> paths)
        {
            string dir = Path.Combine(ProjectRoot, "AssetBackups", "MaterialToURP_" + DateTime.Now.ToString("yyyyMMdd_HHmmss"));
            foreach (string path in paths)
            {
                string src = Path.Combine(ProjectRoot, path);
                string dst = Path.Combine(dir, path);
                Directory.CreateDirectory(Path.GetDirectoryName(dst));
                File.Copy(src, dst, true);
                if (File.Exists(src + ".meta")) File.Copy(src + ".meta", dst + ".meta", true);
            }
            return dir.Replace('\\', '/');
        }
    }
}
