using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace L4D.EditorTools
{
    // 열린 씬의 모델(메시 렌더러들)을 에디터에서 바로 찍는다 (플레이 불필요). 머티리얼 변환 확인용.
    // invoke L4D.EditorTools.ModelSnapshot.Capture "A:/.../shot.png[,루트오브젝트이름]"
    // → 2x2: 정면 전신 / 뒤 전신 / 정면 머리 / 오른쪽 측면 (VRChat 아바타처럼 +Z 를 바라본다고 가정)
    public static class ModelSnapshot
    {
        const int Cell = 800;

        public static string Capture(string arg)
        {
            string[] parts = arg.Split(',');
            return CaptureCore(parts[0].Trim(), parts.Length > 1 ? parts[1].Trim() : null, default);
        }

        // 다른 씬을 추가로 열어 그 씬의 모델만 찍고 닫는다 (지금 열린 씬은 그대로)
        // invoke L4D.EditorTools.ModelSnapshot.CaptureScene "Assets/.../x.unity,A:/.../shot.png"
        public static string CaptureScene(string arg)
        {
            string[] parts = arg.Split(',');
            Scene scene = EditorSceneManager.OpenScene(parts[0].Trim(), OpenSceneMode.Additive);
            try { return CaptureCore(parts[1].Trim(), null, scene); }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        // 프리팹을 빈 씬에 놓고 찍은 뒤 씬은 버린다
        // invoke L4D.EditorTools.ModelSnapshot.CapturePrefab "Assets/.../x.prefab,A:/.../shot.png"
        public static string CapturePrefab(string arg)
        {
            string[] parts = arg.Split(',');
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(parts[0].Trim());
            if (prefab == null) return "프리팹 없음";
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                PrefabUtility.InstantiatePrefab(prefab, scene);
                return CaptureCore(parts[1].Trim(), null, scene);
            }
            finally { EditorSceneManager.CloseScene(scene, true); }
        }

        static string CaptureCore(string path, string rootName, Scene only)
        {
            var renderers = new List<Renderer>();
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (only.IsValid() && r.gameObject.scene != only) continue;
                if (!r.enabled || r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                if (rootName != null && !IsUnder(r.transform, rootName)) continue;
                if (r.bounds.size.magnitude > 20f) continue;
                renderers.Add(r);
            }
            if (renderers.Count == 0) return "렌더러 없음";
            // 이름을 안 주면 스킨드 메시가 가장 많은 루트(캐릭터)만
            if (rootName == null)
            {
                var counts = new Dictionary<Transform, int>();
                foreach (Renderer r in renderers)
                    if (r is SkinnedMeshRenderer) counts[r.transform.root] = counts.TryGetValue(r.transform.root, out int n) ? n + 1 : 1;
                Transform best = null;
                foreach (var kv in counts) if (best == null || kv.Value > counts[best]) best = kv.Key;
                if (best != null)
                {
                    rootName = best.name;
                    renderers.RemoveAll(r => r.transform.root != best);
                }
            }
            Bounds b = renderers[0].bounds;
            foreach (Renderer r in renderers) b.Encapsulate(r.bounds);

            // 앞을 가리는 다른 물체는 촬영 중에만 숨긴다 (forceRenderingOff 는 직렬화되지 않음)
            var hidden = new List<Renderer>();
            var keep = new HashSet<Renderer>(renderers);
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                if (!keep.Contains(r) && !r.forceRenderingOff)
                {
                    r.forceRenderingOff = true;
                    hidden.Add(r);
                }

            var temp = new List<Object>();
            var camGo = new GameObject("ModelSnapshotCam") { hideFlags = HideFlags.HideAndDontSave };
            temp.Add(camGo);
            var cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.32f, 0.34f, 0.37f);
            cam.fieldOfView = 30f;
            cam.nearClipPlane = 0.02f;
            cam.farClipPlane = 100f;
            cam.useOcclusionCulling = false; // 월드에 구운 오클루전 데이터가 있으면 캐릭터가 잘린다

            // 씬에 켜진 방향광이 없으면 임시 키라이트
            bool hasSun = false;
            foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
                if (l.enabled && l.type == LightType.Directional) hasSun = true;
            if (!hasSun)
            {
                var lightGo = new GameObject("ModelSnapshotLight") { hideFlags = HideFlags.HideAndDontSave };
                temp.Add(lightGo);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.3f;
                light.shadows = LightShadows.Soft;
                lightGo.transform.rotation = Quaternion.Euler(35f, 200f, 0f);
            }

            var sheet = new Texture2D(Cell * 2, Cell * 2, TextureFormat.RGB24, false);
            var rt = new RenderTexture(Cell, Cell, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            float h = b.size.y;
            Vector3 head = new(b.center.x, b.max.y - h * 0.08f, b.center.z);
            // 휴머노이드면 본 위치로 구도를 잡는다 (스킨드 메시 경계는 부풀려져 있을 때가 많음)
            Animator anim = renderers[0].GetComponentInParent<Animator>();
            if (anim == null) anim = renderers[0].transform.root.GetComponentInChildren<Animator>();
            if (anim != null && anim.isHuman && anim.GetBoneTransform(HumanBodyBones.Head) != null)
            {
                Vector3 hb = anim.GetBoneTransform(HumanBodyBones.Head).position;
                float feet = Mathf.Min(anim.GetBoneTransform(HumanBodyBones.LeftFoot).position.y, anim.GetBoneTransform(HumanBodyBones.RightFoot).position.y) - 0.12f;
                float top = hb.y + 0.25f;
                h = top - feet;
                b = new Bounds(new Vector3(hb.x, (top + feet) * 0.5f, hb.z), new Vector3(b.size.x, h, b.size.z));
                head = hb + Vector3.up * 0.05f;
            }
            var shots = new (Vector3 target, Vector3 dir, float height, int cx, int cy)[]
            {
                (b.center, Vector3.forward, h * 1.1f, 0, 1),
                (b.center, Vector3.back, h * 1.1f, 1, 1),
                (head, Vector3.forward, h * 0.2f, 0, 0),
                (b.center, Vector3.right, h * 1.1f, 1, 0),
            };
            // 앰비언트가 거의 없는 씬이면 그늘진 쪽이 새까매진다 → 촬영 중에만 중립 회색 앰비언트
            AmbientMode ambMode = RenderSettings.ambientMode;
            Color ambLight = RenderSettings.ambientLight;
            bool fog = RenderSettings.fog;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.47f);
            RenderSettings.fog = false;
            try
            {
                // 방금 만든 씬/인스턴스는 첫 렌더에서 스킨드 메시가 빠질 때가 있어 한 번 버리고 찍는다
                for (int warm = 0; warm < 2; warm++)
                {
                    camGo.transform.SetPositionAndRotation(b.center + Vector3.forward * 4f, Quaternion.LookRotation(Vector3.back));
                    var warmReq = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, warmReq)) RenderPipeline.SubmitRenderRequest(cam, warmReq);
                }
                foreach (var s in shots)
                {
                    float dist = s.height * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                    camGo.transform.position = s.target + s.dir * dist;
                    camGo.transform.rotation = Quaternion.LookRotation(-s.dir, Vector3.up);
                    var request = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                    else { cam.targetTexture = rt; cam.Render(); cam.targetTexture = null; }
                    RenderTexture prev = RenderTexture.active;
                    RenderTexture.active = rt;
                    sheet.ReadPixels(new Rect(0, 0, Cell, Cell), s.cx * Cell, s.cy * Cell);
                    RenderTexture.active = prev;
                }
                sheet.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, sheet.EncodeToPNG());
            }
            finally
            {
                RenderSettings.ambientMode = ambMode;
                RenderSettings.ambientLight = ambLight;
                RenderSettings.fog = fog;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(sheet);
                foreach (Object o in temp) Object.DestroyImmediate(o);
                foreach (Renderer r in hidden) if (r != null) r.forceRenderingOff = false;
            }
            return $"ok {rootName}: {renderers.Count} renderers, bounds {b.size} → {path}";
        }

        // 블렌드 셰이프 무게별 촬영: 렌더러 하나만 보이게 두고 무게마다 옆(+x)·위 앞(비스듬히) 두 칸씩 → 가로 띠
        // invoke L4D.EditorTools.ModelSnapshot.CaptureBlend "프리팹,렌더러,셰이프번호,w1;w2;…,A:/.../out.png"
        public static string CaptureBlend(string arg)
        {
            string[] p = arg.Split(',');
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p[0].Trim());
            if (prefab == null) return "프리팹 없음";
            string[] ws = p[3].Split(';');
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            var temp = new List<Object>();
            var hidden = new List<Renderer>();
            const int cell = 600;
            var sheet = new Texture2D(cell * ws.Length, cell * 2, TextureFormat.RGB24, false);
            var rt = new RenderTexture(cell, cell, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            AmbientMode ambMode = RenderSettings.ambientMode;
            Color ambLight = RenderSettings.ambientLight;
            try
            {
                var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, scene);
                SkinnedMeshRenderer smr = null;
                foreach (SkinnedMeshRenderer s in inst.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                    if (s.name == p[1].Trim()) smr = s;
                if (smr == null) return "렌더러 없음";
                int shape = int.Parse(p[2].Trim());
                foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                    if (r != smr && !r.forceRenderingOff) { r.forceRenderingOff = true; hidden.Add(r); }

                var camGo = new GameObject("BlendCam") { hideFlags = HideFlags.HideAndDontSave };
                temp.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.32f, 0.34f, 0.37f);
                cam.fieldOfView = 25f;
                cam.nearClipPlane = 0.01f;
                cam.useOcclusionCulling = false;
                var lightGo = new GameObject("BlendLight") { hideFlags = HideFlags.HideAndDontSave };
                temp.Add(lightGo);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.3f;
                lightGo.transform.rotation = Quaternion.Euler(40f, 230f, 0f);
                RenderSettings.ambientMode = AmbientMode.Flat;
                RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.52f);

                // 메시 로컬 바운즈 → 월드 (스킨드 메시 bounds 는 부풀려져 있을 수 있어 굽은 메시로)
                var baked = new Mesh();
                temp.Add(baked);
                smr.BakeMesh(baked, true); // 렌더러 위치·회전 기준, 스케일 포함
                Bounds lb = baked.bounds;
                Vector3 c = smr.transform.position + smr.transform.rotation * lb.center;
                float size = lb.size.magnitude * 1.1f;
                if (size < 0.02f)
                {
                    // 굽기가 비면 (스키닝 전 첫 프레임 등) 메시 바인드 바운즈로
                    lb = smr.sharedMesh.bounds;
                    c = smr.transform.TransformPoint(lb.center);
                    size = Vector3.Scale(lb.size, smr.transform.lossyScale).magnitude * 1.1f;
                }
                smr.gameObject.SetActive(true);
                smr.enabled = true;
                smr.updateWhenOffscreen = true; // 부풀려지거나 어긋난 바운즈로 잘리지 않게
                float dist = size * 0.5f / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                Transform gun = inst.transform;
                Vector3[] dirs = { gun.right, (gun.forward + gun.up * 1.2f + gun.right * 0.4f).normalized };
                // 편집 모드 스킨드 메시는 무게 변경이 바로 그려지지 않는다 → CPU 로 섞은 정적 메시를 같은 자리에 그린다
                var proxy = new GameObject("BlendProxy") { hideFlags = HideFlags.HideAndDontSave };
                temp.Add(proxy);
                proxy.transform.SetPositionAndRotation(smr.transform.position, smr.transform.rotation);
                proxy.transform.localScale = smr.transform.lossyScale;
                var pmesh = Object.Instantiate(smr.sharedMesh);
                temp.Add(pmesh);
                proxy.AddComponent<MeshFilter>().sharedMesh = pmesh;
                proxy.AddComponent<MeshRenderer>().sharedMaterials = smr.sharedMaterials;
                smr.forceRenderingOff = true;
                hidden.Add(smr);
                Vector3[] baseV = smr.sharedMesh.vertices;
                for (int i = 0; i < ws.Length; i++)
                {
                    pmesh.vertices = BlendVertices(smr.sharedMesh, shape, float.Parse(ws[i], System.Globalization.CultureInfo.InvariantCulture), baseV);
                    pmesh.RecalculateBounds();
                    for (int v = 0; v < 2; v++)
                    {
                        camGo.transform.position = c + dirs[v] * dist;
                        camGo.transform.rotation = Quaternion.LookRotation(-dirs[v], v == 0 ? gun.up : gun.forward);
                        for (int warm = 0; warm < 2; warm++)
                        {
                            var req = new RenderPipeline.StandardRequest { destination = rt };
                            RenderPipeline.SubmitRenderRequest(cam, req);
                        }
                        RenderTexture prev = RenderTexture.active;
                        RenderTexture.active = rt;
                        sheet.ReadPixels(new Rect(0, 0, cell, cell), i * cell, (1 - v) * cell);
                        RenderTexture.active = prev;
                    }
                }
                sheet.Apply();
                string path = p[4].Trim();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, sheet.EncodeToPNG());
                return $"ok {ws.Length} weights → {path} (center {c:F3} size {size:F3} lossy {smr.transform.lossyScale:F3})";
            }
            finally
            {
                RenderSettings.ambientMode = ambMode;
                RenderSettings.ambientLight = ambLight;
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(sheet);
                foreach (Object o in temp) Object.DestroyImmediate(o);
                foreach (Renderer r in hidden) if (r != null) r.forceRenderingOff = false;
                EditorSceneManager.CloseScene(scene, true);
            }
        }

        // 다중 프레임 블렌드 셰이프를 Unity 와 같은 방식으로 섞은 정점 (프레임 사이 선형, 첫 프레임 아래는 0 에서)
        public static Vector3[] BlendVertices(Mesh m, int shape, float weight, Vector3[] baseV)
        {
            int n = m.GetBlendShapeFrameCount(shape);
            var a = new Vector3[baseV.Length];
            var b = new Vector3[baseV.Length];
            int hi = 0;
            while (hi < n - 1 && m.GetBlendShapeFrameWeight(shape, hi) < weight) hi++;
            float wHi = m.GetBlendShapeFrameWeight(shape, hi);
            float wLo = hi > 0 ? m.GetBlendShapeFrameWeight(shape, hi - 1) : 0f;
            float t = Mathf.Clamp01((weight - wLo) / Mathf.Max(1e-4f, wHi - wLo));
            m.GetBlendShapeFrameVertices(shape, hi, b, null, null);
            if (hi > 0) m.GetBlendShapeFrameVertices(shape, hi - 1, a, null, null);
            var v = new Vector3[baseV.Length];
            for (int i = 0; i < v.Length; i++) v[i] = baseV[i] + Vector3.LerpUnclamped(a[i], b[i], t);
            return v;
        }

        static bool IsUnder(Transform t, string name)
        {
            for (; t != null; t = t.parent)
                if (t.name == name) return true;
            return false;
        }
    }
}
