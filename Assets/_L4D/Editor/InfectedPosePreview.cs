using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace L4D.EditorTools
{
    // 커먼 좀비 애니메이션 확인용 콘택트 시트 (에디트 모드): 클립마다 한 줄, 위상 0/0.25/0.5/0.75 (동작은 주요 시점) 를 나란히 렌더.
    // invoke L4D.EditorTools.InfectedPosePreview.Sheet A:/.../poses.png  → poses_side.png (옆), poses_front.png (앞 3/4)
    // 잘린 부위 클립(절뚝/기어오기/박치기/물기)은 해당 팔다리를 숨기고 찍는다.
    public static class InfectedPosePreview
    {
        const int CellPx = 220;

        public static string Sheet(string path)
        {
            if (EditorApplication.isPlaying) return "stop play mode first";
            string[] only = null;
            int bar = path.IndexOf('|');
            if (bar >= 0)
            {
                only = path.Substring(bar + 1).Split(';');
                path = path.Substring(0, bar);
            }
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(L4DBuildUtil.Root + "/Resources/L4DDatabase.asset");
            GameObject prefab = db != null ? db.commonInfected : null;
            var pv = prefab != null ? prefab.GetComponent<InfectedVisual>() : null;
            if (pv == null) return "no common infected prefab";

            float[] loop = { 0f, 0.25f, 0.5f, 0.75f };
            // (이름, 클립, 시점들, 숨길 부위: 0 왼팔 1 오른팔 2 왼다리 3 오른다리 비트)
            var rows = new List<(string name, AnimationClip clip, float[] times, int hide)>
            {
                ("idle", pv.idle, new[] { 0f, 0.33f }, 0),
                ("shamble", pv.shamble, loop, 0),
                ("sprint", pv.sprint, loop, 0),
                ("sprintFlail", pv.sprintFlail, loop, 0),
                ("limpL", pv.limpL, loop, 4),
                ("crawl", pv.crawl, loop, 12),
                ("attackR", pv.attackR, new[] { 0f, 0.42f, 0.52f, 0.62f }, 0),
                ("headbutt", pv.headbutt, new[] { 0f, 0.5f, 0.6f, 0.66f }, 3),
                ("crawlAttackR", pv.crawlAttackR, new[] { 0f, 0.44f, 0.55f, 0.62f }, 12),
                ("crawlBite", pv.crawlBite, new[] { 0f, 0.5f, 0.68f }, 15),
                ("stagger", pv.stagger, new[] { 0f, 0.22f, 0.55f, 1f }, 0),
                // 2026-12-01 좀비 개편: 포효 · 잠듦 · 맥박 · 링크 건너기
                ("roar", pv.roar, new[] { 0.2f, 0.34f, 0.6f, 0.95f }, 0),
                ("sleep", pv.sleep, new[] { 0f, 0.25f, 0.5f, 0.75f }, 0),
                ("sleepWarn", pv.sleepWarn, new[] { 0.12f, 0.3f, 0.65f, 1f }, 0),
                ("leap", pv.leap, new[] { 0.14f, 0.38f, 0.6f, 0.84f }, 0),
            };
            // "경로|이름;이름" = 그 클립 줄만
            if (only != null) rows.RemoveAll(r => System.Array.IndexOf(only, r.name) < 0 || r.clip == null);
            int cols = 4;
            const float dx = 1.7f, dy = 2.3f;
            Vector3 origin = new Vector3(0f, 1000f, 0f);

            var temp = new List<Object>();
            var zombies = new List<GameObject>();
            bool fog = RenderSettings.fog;
            AmbientMode ambMode = RenderSettings.ambientMode;
            Color amb = RenderSettings.ambientLight;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.5f, 0.5f, 0.52f);
            try
            {
                for (int r = 0; r < rows.Count; r++)
                for (int c = 0; c < rows[r].times.Length; c++)
                {
                    var go = (GameObject)Object.Instantiate(prefab);
                    go.hideFlags = HideFlags.HideAndDontSave;
                    temp.Add(go);
                    zombies.Add(go);
                    go.transform.position = origin + new Vector3(0f, -r * dy, c * dx);
                    var v = go.GetComponent<InfectedVisual>();
                    AnimationClip clip = rows[r].clip;
                    if (clip != null) clip.SampleAnimation(go, rows[r].times[c] * clip.length);
                    Transform[] limbs = { v.armL, v.armR, v.legL, v.legR };
                    for (int i = 0; i < 4; i++)
                    {
                        if ((rows[r].hide & (1 << i)) == 0 || limbs[i] == null) continue;
                        foreach (Renderer rr in limbs[i].GetComponentsInChildren<Renderer>()) rr.enabled = false;
                        if (v.stumps[i] != null) v.stumps[i].SetActive(true);
                    }
                }
                // 바닥 (발 높이 확인용)
                for (int r = 0; r < rows.Count; r++)
                {
                    var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    floor.hideFlags = HideFlags.HideAndDontSave;
                    temp.Add(floor);
                    floor.transform.position = origin + new Vector3(0f, -r * dy - 0.01f, (cols - 1) * dx * 0.5f);
                    floor.transform.localScale = new Vector3(1.2f, 0.02f, cols * dx);
                }

                var lightGo = new GameObject("PreviewSun") { hideFlags = HideFlags.HideAndDontSave };
                temp.Add(lightGo);
                var light = lightGo.AddComponent<Light>();
                light.type = LightType.Directional;
                light.intensity = 1.2f;
                lightGo.transform.rotation = Quaternion.Euler(40f, 230f, 0f);

                var camGo = new GameObject("PreviewCam") { hideFlags = HideFlags.HideAndDontSave };
                temp.Add(camGo);
                var cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<UniversalAdditionalCameraData>().renderPostProcessing = false;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.3f, 0.32f, 0.35f);
                cam.orthographic = true;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 60f;
                cam.useOcclusionCulling = false;

                float width = cols * dx, height = rows.Count * dy;
                int wpx = CellPx * cols, hpx = Mathf.RoundToInt(wpx * height / width);
                cam.orthographicSize = height * 0.5f;
                cam.aspect = width / height;
                Vector3 center = origin + new Vector3(0f, 2.1f - height * 0.5f, (cols - 1) * dx * 0.5f);

                string side = Path.ChangeExtension(path, null) + "_side.png";
                string front = Path.ChangeExtension(path, null) + "_front.png";
                // 옆: +X 에서 −X 로 (얼굴이 오른쪽 = +Z) / 앞 3/4: 각자 제자리에서 카메라 쪽(+X)으로 55도 돌려 다시
                Render(cam, center, Quaternion.LookRotation(Vector3.left), wpx, hpx, side);
                foreach (GameObject z in zombies) z.transform.rotation = Quaternion.Euler(0f, 55f, 0f);
                Render(cam, center, Quaternion.LookRotation(Vector3.left), wpx, hpx, front);
                var names = new List<string>();
                foreach (var row in rows) names.Add(row.name);
                return $"ok rows: {string.Join(", ", names)} → {side}, {front}";
            }
            finally
            {
                RenderSettings.fog = fog;
                RenderSettings.ambientMode = ambMode;
                RenderSettings.ambientLight = amb;
                foreach (Object o in temp) if (o != null) Object.DestroyImmediate(o);
            }
        }

        static void Render(Camera cam, Vector3 center, Quaternion rot, int w, int h, string path)
        {
            cam.transform.rotation = rot;
            cam.transform.position = center - rot * Vector3.forward * 30f;
            var rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false);
            try
            {
                for (int i = 0; i < 2; i++)
                {
                    var req = new RenderPipeline.StandardRequest { destination = rt };
                    if (RenderPipeline.SupportsRenderRequest(cam, req)) RenderPipeline.SubmitRenderRequest(cam, req);
                    else { cam.targetTexture = rt; cam.Render(); cam.targetTexture = null; }
                }
                RenderTexture prev = RenderTexture.active;
                RenderTexture.active = rt;
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0);
                RenderTexture.active = prev;
                tex.Apply();
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllBytes(path, tex.EncodeToPNG());
            }
            finally
            {
                rt.Release();
                Object.DestroyImmediate(rt);
                Object.DestroyImmediate(tex);
            }
        }
    }
}
