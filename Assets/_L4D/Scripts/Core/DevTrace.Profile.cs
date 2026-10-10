#if UNITY_EDITOR || DEBUG
using System.Collections.Generic;
using System.Text;
using Unity.Profiling;
using Unity.Profiling.LowLevel;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Rendering;

namespace L4D
{
    // 성능 진단 (DevTools.Profile / ProfileResult / RenderCensus):
    //  Profile = 프로파일러 창 없이 사용 가능한 모든 시간 마커를 ProfilerRecorder 로 잡아(메인 스레드) 프레임당 평균 ms 를 큰 순서로.
    //  값은 포함 시간(자식 포함)이라 PlayerLoop > Update.ScriptRunBehaviourUpdate > 스크립트 Update 처럼 겹친다.
    //  RenderCensus = 지금 켜진 렌더러를 무리별(좀비·인간형 적·생존자·특수·레벨…)로 세고, GPU Resident Drawer 에서 빠지는 것(스킨드·MaterialPropertyBlock),
    //  그림자 드리우는 것, 그림자 있는 조명, 카메라 시야 거리·안개를 보여 준다.
    public partial class DevTrace
    {
        struct ProfEntry
        {
            public string name, category;
            public ProfilerRecorder rec;
            public double sum;
            public int hits;
        }

        List<ProfEntry> _prof;
        float _profUntil, _profFrameMs;
        int _profFrames;

        public static string BeginProfile(float seconds)
        {
            _ = I;
            _i.StopProfile();
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            _i._prof = new List<ProfEntry>(handles.Count);
            foreach (ProfilerRecorderHandle h in handles)
            {
                ProfilerRecorderDescription d = ProfilerRecorderHandle.GetDescription(h);
                if (d.UnitType != ProfilerMarkerDataUnit.TimeNanoseconds) continue;
                var rec = new ProfilerRecorder(h, 1, ProfilerRecorderOptions.Default);
                rec.Start();
                _i._prof.Add(new ProfEntry { name = d.Name, category = d.Category.Name, rec = rec });
            }
            _i._profUntil = Time.unscaledTime + seconds;
            _i._profFrames = 0;
            _i._profFrameMs = 0f;
            return $"profiling {_i._prof.Count} markers for {seconds:F1}s";
        }

        void StopProfile()
        {
            if (_prof == null) return;
            foreach (ProfEntry e in _prof) e.rec.Dispose();
            _prof = null;
        }

        void SampleProfile()
        {
            if (_prof == null || Time.unscaledTime > _profUntil) return;
            _profFrames++;
            _profFrameMs += Time.unscaledDeltaTime * 1000f;
            for (int i = 0; i < _prof.Count; i++)
            {
                ProfEntry e = _prof[i];
                if (e.rec.Count == 0) continue;
                long v = e.rec.LastValue;
                if (v <= 0) continue;
                e.sum += v;
                e.hits++;
                _prof[i] = e;
            }
        }

        // top = 보여 줄 개수, filter = 이름이나 분류에 들어갈 글자 (예: "Update()", "Render", "Physics")
        public static string ProfileResult(int top, string filter)
        {
            if (_i == null || _i._prof == null || _i._profFrames == 0) return "no data";
            int n = _i._profFrames;
            var list = new List<ProfEntry>(_i._prof);
            if (!string.IsNullOrEmpty(filter))
                list.RemoveAll(e => e.name.IndexOf(filter, System.StringComparison.OrdinalIgnoreCase) < 0 && e.category.IndexOf(filter, System.StringComparison.OrdinalIgnoreCase) < 0);
            list.Sort((a, b) => b.sum.CompareTo(a.sum));
            var sb = new StringBuilder($"{(Time.unscaledTime < _i._profUntil ? "(measuring) " : "")}frames={n} frame={_i._profFrameMs / n:F2}ms |");
            for (int i = 0; i < list.Count && i < top; i++)
            {
                ProfEntry e = list[i];
                if (e.sum <= 0) break;
                sb.Append($" {e.name}[{e.category}]={e.sum / n / 1e6:F2}");
            }
            return sb.ToString();
        }

        // 핵심 마커만 (프레임당 ms): 게임(PlayerLoop) / 에디터 화면 / 스크립트 / 렌더링 / 그림자 / 스키닝 / 애니메이션·컨스트레인트 / 물리
        static readonly string[] KeyMarkers =
        {
            "PlayerLoop", "EditorLoop", "SceneView.Render", "GameView.Render", "Update.ScriptRunBehaviourUpdate", "PreLateUpdate.ScriptRunBehaviourLateUpdate",
            "Inl_UniversalRenderTotal", "UniversalRenderPipeline.RenderSingleCameraInternal: Main Camera", "Shadows.DrawSRPBatcher", "RenderLoop.DrawSRPBatcher",
            "MeshSkinning.CalcMatrices", "PostLateUpdate.UpdateAllSkinnedMeshes", "ConstraintManager::Update", "Animators.Update", "FixedUpdate.PhysicsFixedUpdate",
            "UpdateRendererBoundingVolumes", "UpdateOccluders", "PreUpdate.AIUpdate", "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForGfxCommandsFromMainThread",
        };

        public static string ProfileKeys()
        {
            if (_i == null || _i._prof == null || _i._profFrames == 0) return "no data";
            int n = _i._profFrames;
            var sb = new StringBuilder($"{(Time.unscaledTime < _i._profUntil ? "(measuring) " : "")}frame={_i._profFrameMs / n:F2}ms |");
            foreach (string k in KeyMarkers)
                foreach (ProfEntry e in _i._prof)
                    if (e.name == k && e.sum > 0) { sb.Append($" {k}={e.sum / n / 1e6:F2}"); break; }
            return sb.ToString();
        }

        // ---------------- 끄기 실험 (DevTools.Perf) ----------------
        // shadows 0|1 = 해 그림자 / cascades n = 그림자 단계 수 / survivors·infected·humans·nature·props 0|1 = 그 무리 렌더링 / charshadows 0|1 = 캐릭터 그림자 드리우기 / reset
        LightShadows _origSunShadows = (LightShadows)(-1);
        int _origCascades = -1;
        readonly Dictionary<Renderer, ShadowCastingMode> _origCast = new Dictionary<Renderer, ShadowCastingMode>();
        readonly HashSet<Renderer> _hidden = new HashSet<Renderer>();
        readonly Dictionary<Renderer, MaterialPropertyBlock> _origMpb = new Dictionary<Renderer, MaterialPropertyBlock>();

        public static string Perf(string arg)
        {
            _ = I;
            string[] a = (arg ?? "").Split(',');
            string what = a[0].Trim();
            bool on = a.Length < 2 || a[1].Trim() != "0";
            Light sun = RenderSettings.sun;
            if (sun == null) foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude)) if (l.type == LightType.Directional) { sun = l; break; }
            var urp = GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            switch (what)
            {
                case "shadows":
                    if (sun == null) return "no sun";
                    if ((int)_i._origSunShadows < 0) _i._origSunShadows = sun.shadows;
                    sun.shadows = on ? _i._origSunShadows : LightShadows.None;
                    return $"sun shadows={sun.shadows}";
                case "cascades":
                    if (urp == null) return "no urp";
                    if (_i._origCascades < 0) _i._origCascades = urp.shadowCascadeCount;
                    urp.shadowCascadeCount = Mathf.Clamp(a.Length > 1 ? int.Parse(a[1]) : 4, 1, 4);
                    return $"cascades={urp.shadowCascadeCount}";
                case "survivors":
                case "infected":
                case "humans":
                case "nature":
                case "props":
                    int n = 0;
                    foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                    {
                        if (!InGroup(r, what)) continue;
                        if (on) { if (_i._hidden.Remove(r)) r.forceRenderingOff = false; }
                        else if (!r.forceRenderingOff) { r.forceRenderingOff = true; _i._hidden.Add(r); }
                        n++;
                    }
                    return $"{what} visible={on} ({n} renderers)";
                case "charshadows":
                    int m = 0;
                    foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                    {
                        if (!InGroup(r, "survivors") && !InGroup(r, "infected") && !InGroup(r, "humans")) continue;
                        if (!_i._origCast.ContainsKey(r)) _i._origCast[r] = r.shadowCastingMode;
                        r.shadowCastingMode = on ? _i._origCast[r] : ShadowCastingMode.Off;
                        m++;
                    }
                    return $"character shadows={on} ({m} renderers)";
                case "far":
                    // 시야 거리: 1 = 안개로 정한 값 (ThirdPersonCamera), 0 = 예전 300m
                    Camera cam = Camera.main;
                    if (cam == null) return "no camera";
                    var tpc = cam.GetComponent<ThirdPersonCamera>();
                    float cut = ThirdPersonCamera.FogCutoffDistance(tpc != null ? tpc.fogFarClipVisibility : 0.01f);
                    cam.farClipPlane = on && cut > 0f ? Mathf.Clamp(cut, tpc != null ? tpc.minFarClip : 60f, 300f) : 300f;
                    return $"camFar={cam.farClipPlane:F0}";
                case "mpb":
                    // 감염자 렌더러의 MaterialPropertyBlock 을 잠시 지운다 (GPU Resident Drawer 인스턴싱에서 빠지는지 확인)
                    int k = 0;
                    foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
                    {
                        if (!InGroup(r, "infected")) continue;
                        if (!on && r.HasPropertyBlock())
                        {
                            var b = new MaterialPropertyBlock();
                            r.GetPropertyBlock(b);
                            _i._origMpb[r] = b;
                            r.SetPropertyBlock(null);
                            k++;
                        }
                        else if (on && _i._origMpb.TryGetValue(r, out MaterialPropertyBlock b2)) { r.SetPropertyBlock(b2); k++; }
                    }
                    if (on) _i._origMpb.Clear();
                    return $"infected mpb={on} ({k} renderers)";
                case "reset":
                    if (sun != null && (int)_i._origSunShadows >= 0) sun.shadows = _i._origSunShadows;
                    if (urp != null && _i._origCascades >= 0) urp.shadowCascadeCount = _i._origCascades;
                    foreach (var kv in _i._origCast) if (kv.Key != null) kv.Key.shadowCastingMode = kv.Value;
                    foreach (Renderer r in _i._hidden) if (r != null) r.forceRenderingOff = false;
                    foreach (var kv in _i._origMpb) if (kv.Key != null) kv.Key.SetPropertyBlock(kv.Value);
                    _i._origMpb.Clear();
                    _i._origCast.Clear();
                    _i._hidden.Clear();
                    _i._origSunShadows = (LightShadows)(-1);
                    _i._origCascades = -1;
                    return "reset";
            }
            return "usage: shadows|cascades|survivors|infected|humans|charshadows [0|1|n] | reset";
        }

        static bool InGroup(Renderer r, string what) =>
            what == "survivors" ? r.GetComponentInParent<Survivor>() != null :
            what == "infected" ? r.GetComponentInParent<CommonInfected>() != null || r.GetComponentInParent<SpecialInfected>() != null :
            what == "humans" ? r.GetComponentInParent<HumanNPC>() != null :
            what == "nature" ? GroupOf(r) == "Level/Nature" :
            what == "props" && GroupOf(r) == "Level/Props";

        // 렌더러 설정 비교 (GPU Resident Drawer 호환 조건): 무리(infected|humans|survivors|nature|props)의 처음 n 개
        public static string RendererInfo(string what, int n)
        {
            var sb = new StringBuilder();
            int c = 0;
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (!InGroup(r, what) || r is ParticleSystemRenderer) continue;
                if (c++ >= n) break;
                Material m = r.sharedMaterial;
                var comps = new List<string>();
                foreach (Component co in r.GetComponents<Component>()) if (co != null && !(co is Transform)) comps.Add(co.GetType().Name);
                sb.Append($"[{r.name} {r.GetType().Name} mat={(m != null ? m.name : "-")} shader={(m != null ? m.shader.name : "-")} mats={r.sharedMaterials.Length} " +
                          $"lp={r.lightProbeUsage} rp={r.reflectionProbeUsage} mv={r.motionVectorGenerationMode} occ={r.allowOcclusionWhenDynamic} mpb={r.HasPropertyBlock()} " +
                          $"static={r.isPartOfStaticBatch} layer={r.renderingLayerMask} scale={r.transform.lossyScale:F2} comps={string.Join("/", comps)}] ");
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        // ---------------- 렌더러 집계 ----------------

        public static string RenderCensus()
        {
            var groups = new Dictionary<string, int[]>(); // 무리 → [렌더러, 스킨드, MPB, 그림자, 화면에 보임, 삼각형(천)]
            var tris = new Dictionary<string, long>();
            int total = 0;
            foreach (Renderer r in Object.FindObjectsByType<Renderer>(FindObjectsInactive.Exclude))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || r.forceRenderingOff) continue;
                if (r is ParticleSystemRenderer || r is TrailRenderer || r is LineRenderer) continue;
                total++;
                string g = GroupOf(r);
                if (!groups.TryGetValue(g, out int[] c)) groups[g] = c = new int[5];
                Mesh mesh = r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.TryGetComponent(out MeshFilter mf) ? mf.sharedMesh : null;
                if (mesh != null)
                {
                    long t = 0;
                    for (int sm = 0; sm < mesh.subMeshCount; sm++) t += (long)mesh.GetIndexCount(sm) / 3;
                    tris[g] = (tris.TryGetValue(g, out long old) ? old : 0) + t;
                }
                c[0]++;
                if (r is SkinnedMeshRenderer) c[1]++;
                if (r.HasPropertyBlock()) c[2]++;
                if (r.shadowCastingMode != ShadowCastingMode.Off) c[3]++;
                if (r.isVisible) c[4]++;
            }
            var sb = new StringBuilder($"renderers={total} |");
            var keys = new List<string>(groups.Keys);
            keys.Sort((a, b) => groups[b][0].CompareTo(groups[a][0]));
            foreach (string k in keys)
            {
                int[] c = groups[k];
                sb.Append($" {k}: n={c[0]} skinned={c[1]} mpb={c[2]} shadow={c[3]} visible={c[4]} tris={(tris.TryGetValue(k, out long tk) ? tk / 1000 : 0)}k |");
            }
            // 조명 (그림자 있는 추가 조명은 그림자 맵을 따로 그린다: 점광원 6면, 스포트 1면)
            int lights = 0, shadowPoint = 0, shadowSpot = 0, shadowDir = 0;
            var shadowNames = new List<string>();
            foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (!l.isActiveAndEnabled) continue;
                lights++;
                if (l.shadows == LightShadows.None) continue;
                if (l.type == LightType.Directional) shadowDir++;
                else if (l.type == LightType.Point) { shadowPoint++; shadowNames.Add($"{l.name}(점 {l.range:F0}m)"); }
                else if (l.type == LightType.Spot) { shadowSpot++; shadowNames.Add($"{l.name}(스포트 {l.range:F0}m)"); }
            }
            sb.Append($" lights={lights} shadowDir={shadowDir} shadowPoint={shadowPoint} shadowSpot={shadowSpot} [{string.Join(", ", shadowNames)}] |");
            Camera cam = Camera.main;
            if (cam != null) sb.Append($" camFar={cam.farClipPlane:F0} fog={(RenderSettings.fog ? $"{RenderSettings.fogMode} {RenderSettings.fogStartDistance:F0}~{RenderSettings.fogEndDistance:F0} d={RenderSettings.fogDensity:F4}" : "off")}");
            if (GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset u)
                sb.Append($" shadowDistance={u.shadowDistance:F0} cascades={u.shadowCascadeCount} addShadows={u.supportsAdditionalLightShadows} gpuDriven={u.gpuResidentDrawerMode}");
            return sb.ToString();
        }

        // 렌더러가 속한 무리: 감염자·인간형 적·생존자 등은 컴포넌트로, 나머지는 씬 최상위 이름 / 그 아래 이름
        static string GroupOf(Renderer r)
        {
            if (r.GetComponentInParent<CommonInfected>() != null) return "CommonInfected";
            if (r.GetComponentInParent<SpecialInfected>() != null) return "SpecialInfected";
            if (r.GetComponentInParent<HumanNPC>() != null) return "HumanNPC";
            Survivor sv = r.GetComponentInParent<Survivor>();
            if (sv != null)
            {
                // 생존자는 입힌 모델별로 (모델 루트 = Survivor 바로 아래 자식)
                Transform m = r.transform;
                while (m.parent != null && m.parent != sv.transform) m = m.parent;
                return "Survivor/" + sv.displayName + ":" + m.name;
            }
            Transform t = r.transform;
            Transform root = t.root;
            Transform second = t;
            while (second.parent != null && second.parent != root) second = second.parent;
            return second == t || second.parent == null ? root.name : root.name + "/" + second.name;
        }
    }
}
#endif
