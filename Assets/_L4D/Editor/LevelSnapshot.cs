using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace L4D.EditorTools
{
    // 열린 씬을 위에서 내려다본 지도 PNG: 지오메트리 + NavMesh(높이별 색) + 흐름 경로(빨강) + 시작(초록)/끝(파랑).
    // 레벨 디자인 검증용: invoke L4D.EditorTools.LevelSnapshot.Capture A:/.../map.png
    public static class LevelSnapshot
    {
        public static string Capture(string path)
        {
            NavMeshTriangulation tri = NavMesh.CalculateTriangulation();
            if (tri.vertices.Length == 0) return "no navmesh";
            var flow = Object.FindAnyObjectByType<FlowPath>();

            // 지붕 위 같은 도달 불가 섬은 빼고, 흐름 경로 높이 범위의 NavMesh 만 그린다
            float lo = float.MaxValue, hi = float.MinValue;
            if (flow != null)
                foreach (Transform p in flow.transform)
                {
                    lo = Mathf.Min(lo, p.position.y);
                    hi = Mathf.Max(hi, p.position.y);
                }
            else
            {
                lo = -1000f;
                hi = 1000f;
            }
            lo -= 1.5f;
            hi += 2.5f;
            var kept = new System.Collections.Generic.List<int>();
            for (int i = 0; i < tri.indices.Length; i += 3)
            {
                bool inRange = true;
                for (int k = 0; k < 3; k++)
                {
                    float y = tri.vertices[tri.indices[i + k]].y;
                    if (y < lo || y > hi) inRange = false;
                }
                if (inRange) kept.AddRange(new[] { tri.indices[i], tri.indices[i + 1], tri.indices[i + 2] });
            }
            if (kept.Count == 0) return "no navmesh in flow range";
            var b = new Bounds(tri.vertices[kept[0]], Vector3.zero);
            foreach (int idx in kept) b.Encapsulate(tri.vertices[idx]);
            b.Expand(new Vector3(16f, 0f, 16f));
            float minY = b.min.y, maxY = Mathf.Max(b.max.y, 12f);

            // 렌더 대상 크기 (가로 1600 기준, 세로는 비율대로)
            const int width = 1600;
            int height = Mathf.Clamp(Mathf.RoundToInt(width * b.size.z / b.size.x), 400, 2800);
            var rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);

            var root = new GameObject("__Snapshot");
            root.hideFlags = HideFlags.HideAndDontSave;
            var camGo = new GameObject("SnapshotCam");
            camGo.transform.SetParent(root.transform, false);
            var cam = camGo.AddComponent<Camera>();
            camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
            cam.orthographic = true;
            cam.aspect = (float)width / height;
            cam.orthographicSize = Mathf.Max(b.size.z * 0.5f, b.size.x * 0.5f / cam.aspect);
            cam.transform.SetPositionAndRotation(new Vector3(b.center.x, maxY + 80f, b.center.z), Quaternion.Euler(90f, 0f, 0f));
            cam.nearClipPlane = 1f;
            cam.farClipPlane = 200f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.05f, 0.05f, 0.06f);
            cam.targetTexture = rt;

            // NavMesh 오버레이: 평평하게 눌러 모든 것 위에 반투명으로, 높이별 색 (낮음 파랑 → 높음 노랑)
            var mesh = new Mesh { indexFormat = IndexFormat.UInt32 };
            var verts = new Vector3[tri.vertices.Length];
            var colors = new Color[tri.vertices.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 v = tri.vertices[i];
                verts[i] = new Vector3(v.x, maxY + 20f, v.z);
                float t = Mathf.InverseLerp(b.min.y, b.max.y, v.y);
                colors[i] = Color.Lerp(new Color(0.2f, 0.5f, 1f, 0.5f), new Color(1f, 0.9f, 0.2f, 0.5f), t);
            }
            mesh.vertices = verts;
            mesh.colors = colors;
            mesh.triangles = kept.ToArray();
            Material overlay = TransparentMat(Color.white);
            var nav = new GameObject("NavOverlay", typeof(MeshFilter), typeof(MeshRenderer));
            nav.transform.SetParent(root.transform, false);
            nav.GetComponent<MeshFilter>().sharedMesh = mesh;
            nav.GetComponent<MeshRenderer>().sharedMaterial = overlay;

            // 흐름 경로
            Material red = TransparentMat(new Color(1f, 0.15f, 0.1f, 1f));
            if (flow != null)
            {
                int n = flow.transform.childCount;
                for (int i = 0; i < n; i++)
                {
                    Vector3 p = flow.transform.GetChild(i).position;
                    Color col = i == 0 ? new Color(0.2f, 1f, 0.3f, 1f) : i == n - 1 ? new Color(0.3f, 0.6f, 1f, 1f) : new Color(1f, 0.15f, 0.1f, 1f);
                    Marker(root.transform, new Vector3(p.x, maxY + 25f, p.z), i == 0 || i == n - 1 ? 4f : 2f, TransparentMat(col));
                    if (i == n - 1) break;
                    Vector3 q = flow.transform.GetChild(i + 1).position;
                    Vector3 a = new Vector3(p.x, maxY + 24f, p.z), c = new Vector3(q.x, maxY + 24f, q.z);
                    var seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Object.DestroyImmediate(seg.GetComponent<Collider>());
                    seg.transform.SetParent(root.transform, false);
                    seg.transform.position = (a + c) * 0.5f;
                    seg.transform.rotation = Quaternion.LookRotation(c - a);
                    seg.transform.localScale = new Vector3(0.6f, 0.1f, Vector3.Distance(a, c));
                    seg.GetComponent<Renderer>().sharedMaterial = red;
                }
            }

            // 위에서 잘 보이도록 조명/안개를 잠시 바꾼다
            AmbientMode ambMode = RenderSettings.ambientMode;
            Color ambLight = RenderSettings.ambientLight;
            bool fog = RenderSettings.fog;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.75f, 0.75f, 0.75f);
            RenderSettings.fog = false;
            try
            {
                var request = new RenderPipeline.StandardRequest { destination = rt };
                if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
                else cam.Render();

                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = prev;
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
            }
            finally
            {
                RenderSettings.ambientMode = ambMode;
                RenderSettings.ambientLight = ambLight;
                RenderSettings.fog = fog;
                cam.targetTexture = null;
                rt.Release();
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(mesh);
            }
            return $"saved {path} ({width}x{height}, {b.size.x:F0}x{b.size.z:F0}m, y {minY:F1}~{maxY:F1})";
        }

        static void Marker(Transform parent, Vector3 pos, float size, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.position = pos;
            go.transform.localScale = new Vector3(size, 0.1f, size);
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }

        static Material TransparentMat(Color color)
        {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Surface", 1f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)RenderQueue.Transparent;
            mat.hideFlags = HideFlags.HideAndDontSave;
            return mat;
        }
    }
}
