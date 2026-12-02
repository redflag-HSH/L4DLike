using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 씬의 하늘과 반사: 씬 저장 직전에 그 씬의 조명·안개 값으로
    //  ① 그라데이션 하늘 머티리얼(L4D/GradientSky)을 만들어 스카이박스로 쓰고 카메라 배경을 하늘로,
    //  ② 그 하늘을 큐브맵으로 구워 기본 반사로(금속·유리·타일·물이 하늘빛을 받는다),
    //  ③ 천장이 있는 곳(실내)에는 그 공간을 비추는 실시간 반사 프로브(시작할 때 한 번 그림)를 자동으로 놓는다.
    public static class EnvSky
    {
        const string Dir = Generated + "/Sky";
        const string ShaderName = "L4D/GradientSky";
        const int CubeSize = 32; // 내용이 부드러운 그라데이션이라 작아도 된다 (에셋 16개 × 130KB)
        const float FogHeight = 25f; // 안개 층 두께 — 이 높이 아래의 먼 물체는 하늘이 아니라 안개 색 앞에 놓인다
        const int MaxProbes = 20;
        // 실내 프로브 밝기. 1 = 찍힌 그대로 — 어두운 실내에서는 금속 소품이 거의 검게 보여(반사할 빛이 없음) 조금 올린다.
        // (이전엔 반사 설정이 없어 Unity 기본값인 밝은 하늘이 실내·밤에도 비쳐 금속이 밝았다)
        const float ProbeIntensity = 1.7f;

        struct Look
        {
            public Color zenith, mid, sun, cloud;
            public Vector3 sunDir;
            public float sunSize, sunGlow, haze, stars, cloudAmount;
        }

        static bool _off; // 비교용: 켜면 다음 씬 빌드부터 하늘·반사를 넣지 않는다

        // invoke L4D.EditorTools.EnvSky.EnableNow 0|1 → 씬 재빌드
        public static string EnableNow(string arg)
        {
            _off = arg != null && arg.Trim() == "0";
            return _off ? "sky off — 다음 씬 빌드는 안개 색 배경·반사 없음 (스크립트 리로드 때 풀림)" : "sky on";
        }

        static Color Punch(Color c, float k)
        {
            float g = c.r * 0.3f + c.g * 0.59f + c.b * 0.11f;
            return new Color(Mathf.Max(0f, g + (c.r - g) * k), Mathf.Max(0f, g + (c.g - g) * k), Mathf.Max(0f, g + (c.b - g) * k), 1f);
        }

        // 조명에서 하늘 모습을 정한다: 달빛(약하고 푸른 해) = 밤하늘 + 별, 낮고 주황빛 해 = 노을, 그 밖 = 낮
        static Look Derive(Light sun)
        {
            Color sc = sun.color, amb = RenderSettings.ambientSkyColor, fog = RenderSettings.fogColor;
            Vector3 dir = -sun.transform.forward;
            float warm = Mathf.Clamp01((sc.r - sc.b) * 2f), low = Mathf.Clamp01(1f - dir.y * 2.2f), sunset = warm * low;
            float day = Mathf.Clamp01((sun.intensity - 0.6f) / 0.55f), night = (1f - day) * (1f - warm);
            Color zen = Punch(amb, 1.45f) * Mathf.Lerp(0.5f, 1.2f, day);
            zen = Color.Lerp(zen, new Color(0.13f, 0.12f, 0.27f), sunset * 0.55f);
            Color mid = Color.Lerp(fog, zen, 0.3f) * Mathf.Lerp(1f, 1.25f, day);
            mid = Color.Lerp(mid, new Color(sc.r, sc.g * 0.75f, sc.b * 0.6f) * 0.75f, sunset * 0.7f);
            Color cloud = Color.Lerp(mid, Color.white * Mathf.Lerp(0.22f, 0.95f, day), 0.5f);
            cloud = Color.Lerp(cloud, sc * 0.65f, sunset * 0.5f);
            cloud.a = Mathf.Lerp(0.3f, 0.5f, day);
            zen.a = mid.a = 1f;
            return new Look
            {
                zenith = zen, mid = mid, cloud = cloud, sunDir = dir,
                sun = sc * Mathf.Lerp(1.1f, 3.5f, Mathf.Max(day, sunset)),
                sunSize = Mathf.Lerp(Mathf.Lerp(0.022f, 0.03f, day), 0.045f, sunset),
                sunGlow = Mathf.Lerp(Mathf.Lerp(0.25f, 0.6f, day), 1.1f, sunset),
                haze = Mathf.Lerp(Mathf.Lerp(0.15f, 0.3f, day), 0.8f, sunset),
                stars = Mathf.Clamp01(Mathf.Max(0f, (night - 0.4f) / 0.6f) + sunset * 0.2f), // 밤에만 (흐린 낮에는 없음), 노을엔 조금
                cloudAmount = 0.5f,
            };
        }

        // L4DSceneBuilder.SaveScene 이 저장 직전에 부른다
        public static void Apply(string sceneName)
        {
            Light sun = RenderSettings.sun;
            GameObject camGo = GameObject.FindWithTag("MainCamera");
            Camera cam = camGo != null ? camGo.GetComponent<Camera>() : null;
            Shader shader = Shader.Find(ShaderName);
            if (_off || sun == null || cam == null || shader == null) return;
            EnsureFolder(Dir);
            EnableRealtimeProbes();

            Look k = Derive(sun);
            string matPath = $"{Dir}/{sceneName}_Sky.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(matPath);
            if (mat == null)
            {
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, matPath);
            }
            mat.shader = shader;
            mat.SetColor("_ZenithColor", k.zenith);
            mat.SetColor("_MidColor", k.mid);
            mat.SetColor("_SunColor", k.sun.linear); // [HDR] 색은 선형 값 그대로 쓰인다
            mat.SetVector("_SunDir", k.sunDir);
            mat.SetFloat("_SunSize", k.sunSize);
            mat.SetFloat("_SunGlow", k.sunGlow);
            mat.SetFloat("_HazeGlow", k.haze);
            mat.SetFloat("_StarAmount", k.stars);
            mat.SetColor("_CloudColor", k.cloud);
            mat.SetFloat("_CloudAmount", k.cloudAmount);
            mat.SetFloat("_FogHeight", FogHeight);
            EditorUtility.SetDirty(mat);

            RenderSettings.skybox = mat;
            cam.clearFlags = CameraClearFlags.Skybox;

            Cubemap cube = BakeReflection(sceneName, k, out string how);
            RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
            RenderSettings.customReflectionTexture = cube;
            RenderSettings.reflectionIntensity = 1f;

            int probes = PlaceProbes();
            Debug.Log($"[L4D] {sceneName} sky: stars {k.stars:F2} · sun {k.sunSize:F3} glow {k.sunGlow:F2} · 반사 큐브맵 {CubeSize}px ({how}) · 실내 반사 프로브 {probes}개");
        }

        // ------------------------------------------------------------------ 반사 큐브맵

        static Cubemap BakeReflection(string sceneName, Look k, out string how)
        {
            string path = $"{Dir}/{sceneName}_Reflection.asset";
            var cube = AssetDatabase.LoadAssetAtPath<Cubemap>(path);
            if (cube == null || cube.width != CubeSize || cube.format != TextureFormat.RGBAHalf)
            {
                if (cube != null) AssetDatabase.DeleteAsset(path);
                cube = new Cubemap(CubeSize, TextureFormat.RGBAHalf, true) { name = sceneName + "_Reflection" };
                AssetDatabase.CreateAsset(cube, path);
            }

            // 하늘만 보는 카메라로 스카이박스를 그대로 굽는다 (별·구름·해 포함). 안 되면 같은 식을 코드로 계산
            how = "camera";
            var go = new GameObject("SkyBakeCamera") { hideFlags = HideFlags.HideAndDontSave };
            bool ok = false;
            try
            {
                var c = go.AddComponent<Camera>();
                c.clearFlags = CameraClearFlags.Skybox;
                c.cullingMask = 0;
                c.nearClipPlane = 0.1f;
                c.farClipPlane = 10f;
                c.allowHDR = true;
                go.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
                ok = c.RenderToCubemap(cube) && LooksLikeSky(cube);
            }
            catch (System.Exception e)
            {
                Debug.LogWarning("[L4D] sky cubemap render failed: " + e.Message);
            }
            Object.DestroyImmediate(go);

            if (!ok)
            {
                how = "computed";
                Color fog = RenderSettings.fogColor.linear, ground = (RenderSettings.ambientGroundColor * 1.3f).linear;
                Color zen = k.zenith.linear, mid = k.mid.linear, sunC = k.sun.linear, cloud = k.cloud.linear;
                float density = RenderSettings.fog ? RenderSettings.fogDensity : 0f;
                var px = new Color[CubeSize * CubeSize];
                for (int f = 0; f < 6; f++)
                {
                    for (int y = 0; y < CubeSize; y++)
                    for (int x = 0; x < CubeSize; x++)
                    {
                        float s = (x + 0.5f) / CubeSize * 2f - 1f, t = (y + 0.5f) / CubeSize * 2f - 1f;
                        Vector3 d;
                        switch ((CubemapFace)f)
                        {
                            case CubemapFace.PositiveX: d = new Vector3(1f, -t, -s); break;
                            case CubemapFace.NegativeX: d = new Vector3(-1f, -t, s); break;
                            case CubemapFace.PositiveY: d = new Vector3(s, 1f, t); break;
                            case CubemapFace.NegativeY: d = new Vector3(s, -1f, -t); break;
                            case CubemapFace.PositiveZ: d = new Vector3(s, -t, 1f); break;
                            default: d = new Vector3(-s, -t, -1f); break;
                        }
                        d.Normalize();
                        Color sky = Color.Lerp(mid, zen, Mathf.Pow(Mathf.Clamp01(d.y), 0.55f));
                        float cc = Mathf.Clamp01(Vector3.Dot(d, k.sunDir));
                        sky += sunC * ((Mathf.Pow(cc, 48f) * 0.6f + Mathf.Pow(cc, 6f) * 0.18f) * k.sunGlow + Mathf.Pow(cc, 400f) * 0.5f);
                        sky = Color.Lerp(sky, cloud, k.cloud.a * 0.25f * Mathf.Clamp01(d.y * 5f));
                        float fz = density * FogHeight / Mathf.Max(d.y, 0.012f);
                        Color col = Color.Lerp(fog, sky, d.y > 0f ? Mathf.Exp(-fz * fz) : 0f);
                        if (d.y < 0f) col = Color.Lerp(fog, ground, Mathf.Clamp01(-d.y * 2.5f));
                        col.a = 1f;
                        px[y * CubeSize + x] = col;
                    }
                    cube.SetPixels(px, (CubemapFace)f);
                }
            }
            cube.SmoothEdges();
            cube.Apply(true);
            EditorUtility.SetDirty(cube);
            return cube;
        }

        // 구운 결과가 하늘인가: 검지 않고, 위쪽 면과 아래쪽 면이 다르다(아래 = 안개 색)
        static bool LooksLikeSky(Cubemap cube)
        {
            int m = cube.width / 2;
            Color up = cube.GetPixel(CubemapFace.PositiveY, m, m), down = cube.GetPixel(CubemapFace.NegativeY, m, m), side = cube.GetPixel(CubemapFace.PositiveX, m, m);
            float sum = up.r + up.g + up.b + down.r + down.g + down.b + side.r + side.g + side.b;
            return sum > 0.003f && !float.IsNaN(sum);
        }

        // ------------------------------------------------------------------ 실내 반사 프로브

        // 실시간 프로브는 품질 설정에서 꺼져 있으면 그려지지 않는다 → 모든 품질 단계에서 켠다
        static void EnableRealtimeProbes()
        {
            Object[] assets = AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/QualitySettings.asset");
            if (assets == null || assets.Length == 0) return;
            var so = new SerializedObject(assets[0]);
            SerializedProperty levels = so.FindProperty("m_QualitySettings");
            if (levels == null) return;
            bool changed = false;
            for (int i = 0; i < levels.arraySize; i++)
            {
                SerializedProperty p = levels.GetArrayElementAtIndex(i).FindPropertyRelative("realtimeReflectionProbes");
                if (p == null || p.boolValue) continue;
                p.boolValue = true;
                changed = true;
            }
            if (changed) so.ApplyModifiedPropertiesWithoutUndo();
        }

        // NavMesh 위를 격자로 훑어 천장이 있는 곳(실내)을 찾고, 천장 바로 아래에서 네 방향 벽까지 재어 그 방 크기의 프로브를 놓는다.
        // 천장이 높은 곳부터(큰 방 먼저), 이미 다른 프로브 상자 안이면 건너뛴다
        static int PlaceProbes()
        {
            GameObject old = GameObject.Find("ReflectionProbes");
            if (old != null) Object.DestroyImmediate(old);
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            if (tri.vertices == null || tri.vertices.Length == 0) return 0;
            Physics.SyncTransforms();
            var b = new Bounds(tri.vertices[0], Vector3.zero);
            foreach (Vector3 v in tri.vertices) b.Encapsulate(v);
            const int mask = 1; // Default (레벨 지오메트리)
            const float step = 10f, reach = 45f;

            var cands = new List<(Vector3 p, float ceil)>();
            // 좁은 레벨(열차 등)도 빠지지 않게 칸 수는 축마다 1 이상
            int nx = Mathf.Max(1, Mathf.CeilToInt(b.size.x / step)), nz = Mathf.Max(1, Mathf.CeilToInt(b.size.z / step));
            for (int ix = 0; ix < nx; ix++)
            for (int iz = 0; iz < nz; iz++)
            {
                float x = b.min.x + (ix + 0.5f) * b.size.x / nx, z = b.min.z + (iz + 0.5f) * b.size.z / nz;
                float lastY = float.MaxValue;
                for (float y = b.max.y + 1f; y >= b.min.y - 1f; y -= 2.5f) // 여러 층
                {
                    if (!NavMesh.SamplePosition(new Vector3(x, y, z), out NavMeshHit hit, 1.4f, NavMesh.AllAreas)) continue;
                    if (Mathf.Abs(hit.position.y - lastY) < 1.5f) continue;
                    lastY = hit.position.y;
                    Vector3 eye = hit.position + Vector3.up * 1.6f;
                    if (Physics.Raycast(eye, Vector3.up, out RaycastHit top, 16f, mask, QueryTriggerInteraction.Ignore) && top.point.y - hit.position.y > 2.2f)
                        cands.Add((hit.position, top.point.y));
                }
            }
            cands.Sort((a, c) => (c.ceil - c.p.y).CompareTo(a.ceil - a.p.y));

            Transform root = null;
            var boxes = new List<Bounds>();
            Vector3[] dirs = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            foreach ((Vector3 p, float ceil) in cands)
            {
                if (boxes.Count >= MaxProbes) break;
                Vector3 eye = p + Vector3.up * 1.6f;
                bool covered = false;
                foreach (Bounds bb in boxes)
                    if (bb.Contains(eye)) { covered = true; break; }
                if (covered) continue;

                Vector3 high = new Vector3(p.x, Mathf.Max(ceil - 0.35f, p.y + 1.2f), p.z); // 천장 바로 아래 — 가구·문·창에 덜 걸린다
                var dist = new float[4];
                int hits = 0;
                for (int i = 0; i < 4; i++)
                {
                    if (Physics.Raycast(high, dirs[i], out RaycastHit h, reach, mask, QueryTriggerInteraction.Ignore)) { dist[i] = h.distance; hits++; }
                    else dist[i] = 20f;
                }
                if (hits < 3) continue; // 처마·다리 밑처럼 벽이 없는 곳은 실외로 본다
                Vector3 min = new Vector3(p.x - dist[1] - 0.6f, p.y - 0.2f, p.z - dist[3] - 0.6f), max = new Vector3(p.x + dist[0] + 0.6f, ceil + 0.3f, p.z + dist[2] + 0.6f);
                Vector3 size = max - min, center = (min + max) * 0.5f;
                if (Mathf.Min(size.x, size.z) < 4.5f) continue; // 좁은 틈·복도 끝은 건너뜀

                // 찍는 자리: 방 가운데(막혀 있지 않고 여기서 보이면), 아니면 이 자리
                Vector3 spot = new Vector3(center.x, Mathf.Min(p.y + 1.8f, ceil - 0.5f), center.z);
                if (Physics.CheckSphere(spot, 0.35f, mask, QueryTriggerInteraction.Ignore) || Physics.Linecast(eye, spot, mask, QueryTriggerInteraction.Ignore))
                    spot = new Vector3(p.x, Mathf.Min(p.y + 1.8f, ceil - 0.5f), p.z);

                if (root == null) root = new GameObject("ReflectionProbes").transform;
                var go = new GameObject($"Probe_{boxes.Count + 1:00}");
                go.transform.SetParent(root, false);
                go.transform.position = spot;
                var rp = go.AddComponent<ReflectionProbe>();
                rp.mode = ReflectionProbeMode.Realtime;
                rp.refreshMode = ReflectionProbeRefreshMode.OnAwake;
                rp.timeSlicingMode = ReflectionProbeTimeSlicingMode.IndividualFaces;
                rp.resolution = 128;
                rp.hdr = true;
                rp.boxProjection = true;
                rp.blendDistance = 0.5f;
                rp.size = size;
                rp.center = center - spot;
                rp.cullingMask = mask;
                rp.nearClipPlane = 0.1f;
                rp.farClipPlane = 90f;
                rp.shadowDistance = 30f;
                rp.clearFlags = ReflectionProbeClearFlags.Skybox;
                rp.intensity = ProbeIntensity;
                boxes.Add(new Bounds(center, size));
            }
            return boxes.Count;
        }
    }
}
