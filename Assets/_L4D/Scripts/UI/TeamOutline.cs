using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace L4D
{
    // 동료 체력 테두리 (2026-11-30 사용자 스케치 "동료 상태 UI — 체력만 표기, 나머지는 표기하지 않음"): 왼쪽 아래 팀 패널 대신
    //   동료 캐릭터에 얇은 외곽선(뒷면을 법선 방향으로 부풀린 껍데기를 카메라에서 뒤로 밀어 실루엣만 — 셰이더 L4D/TeamOutline, 깊이 검사라 벽 너머로는 안 보임)을 두른다.
    //   색 = 체력(영구 + 임시) 초록 → 노랑(50) → 빨강(0), 다운이면 빨강 깜빡임. 화면에서 늘 PxWidth 두께가 되게 너비를 카메라 거리에 비례.
    //   + 벽 너머 실루엣(같은 셰이더의 두 번째 패스): 벽·물체에 가려진 부분을 체력 색 반투명(가장자리 진하게)으로 칠한다 (L4D 식).
    //   그리는 법: 서브메시가 하나인 렌더러는 머티리얼 두 개(테두리 패스만 켠 것 — 큐 3000, 실루엣 패스만 켠 것 — 큐 3001)를 덧붙인다
    //   (같은 스키닝을 한 번 더 그림 — 스키닝 비용 없음. 한 머티리얼에 두 패스를 두면 렌더러마다 셰이더가 번갈아 SetPass 가 드로우마다 생겼다).
    //   서브메시가 여럿이면(덧붙인 머티리얼은 마지막 서브메시만 그리므로) 같은 뼈·메시를 쓰는 사본 렌더러를 자식으로 둘(테두리용·실루엣용) 만든다(그만큼 스키닝 추가).
    //   0.5초마다 다시 모은다(무기 교체·외형 변경·가림 반투명이 머티리얼을 되돌린 경우). 각 피어 로컬 — SurvivorHUD 가 매 프레임 갱신
    //   대상 = 내가 아닌 살아 있는 생존자 (PVP 는 팀전의 우리 팀만)
    public class TeamOutline
    {
        class Entry
        {
            public Survivor survivor;
            public Material mat, hidden;   // 테두리 패스만 (큐 3000) · 실루엣 패스만 (큐 3001)
            public Material[] All => new[] { mat, hidden };
            public readonly List<Renderer> appended = new List<Renderer>();
            public readonly List<Renderer> dupSources = new List<Renderer>();
            public readonly List<Renderer> dups = new List<Renderer>();
            public float nextScan;
            public bool attached;
        }

        const float PxWidth = 2.6f;   // 1080p 화면에서의 테두리 두께 (px)
        // 끄면 모두 떼어 냄 (비용 비교 — DevTools.Outline 0|1)
        public static bool Enabled = true;
        readonly Dictionary<Survivor, Entry> _entries = new Dictionary<Survivor, Entry>();
        readonly List<Survivor> _gone = new List<Survivor>();
        readonly List<Material> _tmp = new List<Material>();
        readonly List<Renderer> _rs = new List<Renderer>();
        static readonly int ColorId = Shader.PropertyToID("_Color"), IntensityId = Shader.PropertyToID("_Intensity"), WidthId = Shader.PropertyToID("_Width");
        const string OutlinePass = "UniversalForward", HiddenPass = "SRPDefaultUnlit";   // 셰이더의 두 패스 LightMode

        static Shader OutlineShader => GameDatabase.I != null ? GameDatabase.I.teamOutlineShader : null;

        // 가림 반투명(OcclusionFader)이 머티리얼을 바꿔 끼울 때 이 테두리 머티리얼은 그대로 둔다
        public static bool IsOutline(Material m) => m != null && OutlineShader != null && m.shader == OutlineShader;

        public void Update(Survivor local, ThirdPersonCamera cam)
        {
            if (OutlineShader == null) return;
            foreach (Survivor s in Survivor.All)
            {
                if (s == null) continue;
                _entries.TryGetValue(s, out Entry e);
                if (!Enabled || !Wanted(local, s))
                {
                    if (e != null && e.attached) Detach(e);
                    continue;
                }
                if (e == null)
                {
                    e = new Entry { survivor = s };
                    e.mat = NewMat("TeamOutline", 3000, hiddenPass: false);
                    e.hidden = NewMat("TeamOutlineHidden", 3001, outlinePass: false);
                    _entries[s] = e;
                }
                if (!e.attached || Time.unscaledTime >= e.nextScan)
                {
                    e.nextScan = Time.unscaledTime + 0.5f;
                    Scan(e);
                }
                SyncDups(e);
                Paint(e, cam);
            }
            foreach (KeyValuePair<Survivor, Entry> kv in _entries)
                if (kv.Key == null) _gone.Add(kv.Key);
            foreach (Survivor s in _gone)
            {
                Entry e = _entries[s];
                foreach (Material m in e.All) if (m != null) Object.Destroy(m);
                _entries.Remove(s);
            }
            _gone.Clear();
        }

        static Material NewMat(string name, int queue, bool outlinePass = true, bool hiddenPass = true)
        {
            var m = new Material(OutlineShader) { name = name, hideFlags = HideFlags.DontSave, renderQueue = queue };
            m.SetShaderPassEnabled(OutlinePass, outlinePass);
            m.SetShaderPassEnabled(HiddenPass, hiddenPass);
            return m;
        }

        static bool Wanted(Survivor local, Survivor s)
        {
            if (s == local || s.IsMine) return false;
            SurvivorHealth h = s.SurvivorHealth;
            if (h == null || h.IsDead) return false;
            if (GameRules.PvpArena) return local != null && GameRules.Teams && !GameRules.Enemies(local, s);
            return true;
        }

        void Scan(Entry e)
        {
            // 사라진 렌더러 정리, 덧붙인 머티리얼이 빠졌으면(가림 반투명이 되돌림) 다시
            for (int i = e.appended.Count - 1; i >= 0; i--)
            {
                Renderer r = e.appended[i];
                if (r == null) { e.appended.RemoveAt(i); continue; }
                Append(r, e);
            }
            for (int i = e.dups.Count - 1; i >= 0; i--)
            {
                if (e.dupSources[i] != null && e.dups[i] != null) continue;
                if (e.dups[i] != null) Object.Destroy(e.dups[i].gameObject);
                e.dups.RemoveAt(i);
                e.dupSources.RemoveAt(i);
            }
            e.survivor.GetComponentsInChildren(true, _rs);
            foreach (Renderer r in _rs)
            {
                if (!(r is SkinnedMeshRenderer || r is MeshRenderer)) continue;
                if (e.appended.Contains(r) || e.dupSources.Contains(r) || e.dups.Contains(r)) continue;
                Mesh mesh = MeshOf(r);
                if (mesh == null || !Eligible(r)) continue;
                if (mesh.subMeshCount <= 1)
                {
                    Append(r, e);
                    e.appended.Add(r);
                }
                else
                {
                    // 사본도 패스별로 둘 (테두리 · 실루엣 — 한 머티리얼에 두 패스면 드로우마다 SetPass)
                    foreach (Material m in new[] { e.mat, e.hidden })
                    {
                        Renderer dup = MakeDup(r, mesh, m);
                        if (dup == null) continue;
                        e.dupSources.Add(r);
                        e.dups.Add(dup);
                    }
                }
            }
            e.attached = true;
        }

        static Mesh MeshOf(Renderer r)
        {
            if (r is SkinnedMeshRenderer sk) return sk.sharedMesh;
            MeshFilter mf = r.GetComponent<MeshFilter>();
            return mf != null ? mf.sharedMesh : null;
        }

        // 빛·입자·발광 장식(손전등 빛줄기·렌즈·총구 섬광 등)은 빼고 몸·옷·장비·총만
        bool Eligible(Renderer r)
        {
            r.GetSharedMaterials(_tmp);
            if (_tmp.Count == 0) return false;
            foreach (Material m in _tmp)
            {
                if (m == null || IsOutline(m)) continue;
                string sh = m.shader != null ? m.shader.name : "";
                if (sh.Contains("Particles") || sh.Contains("Unlit") || sh.Contains("UI/")) return false;
            }
            return true;
        }

        // 머티리얼 목록 끝을 [테두리, 실루엣] 으로 (이미 그렇다면 그대로)
        void Append(Renderer r, Entry e)
        {
            r.GetSharedMaterials(_tmp);
            int n = _tmp.Count;
            if (n >= 2 && _tmp[n - 2] == e.mat && _tmp[n - 1] == e.hidden) return;
            _tmp.RemoveAll(m => m == e.mat || m == e.hidden);
            _tmp.Add(e.mat);
            _tmp.Add(e.hidden);
            r.SetSharedMaterials(_tmp);
        }

        void Strip(Renderer r, Entry e)
        {
            r.GetSharedMaterials(_tmp);
            if (_tmp.RemoveAll(m => m == e.mat || m == e.hidden) > 0) r.SetSharedMaterials(_tmp);
        }

        // 서브메시가 여럿인 렌더러: 같은 메시·뼈를 쓰는 사본 (서브메시마다 외곽선 머티리얼)
        static Renderer MakeDup(Renderer src, Mesh mesh, Material mat)
        {
            var go = new GameObject("TeamOutline");
            go.layer = src.gameObject.layer;
            go.transform.SetParent(src.transform, false);
            Renderer dup;
            if (src is SkinnedMeshRenderer sk)
            {
                var d = go.AddComponent<SkinnedMeshRenderer>();
                d.sharedMesh = mesh;
                d.bones = sk.bones;
                d.rootBone = sk.rootBone;
                d.localBounds = sk.localBounds;
                d.updateWhenOffscreen = sk.updateWhenOffscreen;
                d.quality = sk.quality;
                dup = d;
            }
            else
            {
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                dup = go.AddComponent<MeshRenderer>();
            }
            var mats = new Material[mesh.subMeshCount];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            dup.sharedMaterials = mats;
            dup.shadowCastingMode = ShadowCastingMode.Off;
            dup.receiveShadows = false;
            dup.lightProbeUsage = LightProbeUsage.Off;
            dup.reflectionProbeUsage = ReflectionProbeUsage.Off;
            return dup;
        }

        // 사본은 원본이 꺼지면(부품 끄기·숨김) 같이 끈다
        static void SyncDups(Entry e)
        {
            for (int i = 0; i < e.dups.Count; i++)
            {
                Renderer src = e.dupSources[i], dup = e.dups[i];
                if (src == null || dup == null) continue;
                bool on = src.enabled && !src.forceRenderingOff;
                if (dup.enabled != on) dup.enabled = on;
            }
        }

        void Detach(Entry e)
        {
            foreach (Renderer r in e.appended) if (r != null) Strip(r, e);
            foreach (Renderer d in e.dups) if (d != null) Object.Destroy(d.gameObject);
            e.appended.Clear();
            e.dups.Clear();
            e.dupSources.Clear();
            // 가림 반투명이 예전 머티리얼 배열을 되돌려 테두리가 남아도 보이지 않게
            foreach (Material m in e.All) m.SetFloat(IntensityId, 0f);
            e.attached = false;
        }

        static void Paint(Entry e, ThirdPersonCamera tpc)
        {
            SurvivorHealth h = e.survivor.SurvivorHealth;
            Color c;
            float intensity = 1f;
            if (h.IsIncapacitated)
            {
                c = new Color(1f, 0.12f, 0.08f);
                intensity = 0.4f + 0.6f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 4f));
            }
            else c = HealthColor(h.Total / Mathf.Max(1f, h.maxHealth));
            // 카메라를 가려 반투명이면 같이 흐린다 (몸에 구멍이 나 뒤의 껍데기가 통째로 보이지 않게)
            if (tpc != null) intensity *= Mathf.InverseLerp(0.7f, 1f, tpc.OcclusionFade(h.transform));
            Camera cam = tpc != null ? tpc.Cam : null;
            float width = 0.012f;
            if (cam != null)
            {
                float d = Vector3.Distance(cam.transform.position, e.survivor.transform.position + Vector3.up);
                float perPx = 2f * d * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) / 1080f;
                width = Mathf.Clamp(perPx * PxWidth, 0.005f, 0.12f);
            }
            foreach (Material m in e.All)
            {
                m.SetColor(ColorId, c * 1.25f);
                m.SetFloat(IntensityId, intensity);
                m.SetFloat(WidthId, width);
            }
        }

        // 초록(가득) → 노랑(절반) → 빨강(0)
        public static Color HealthColor(float f)
        {
            f = Mathf.Clamp01(f);
            Color green = new Color(0.3f, 0.95f, 0.35f), yellow = new Color(1f, 0.85f, 0.2f), red = new Color(1f, 0.18f, 0.12f);
            return f > 0.5f ? Color.Lerp(yellow, green, (f - 0.5f) / 0.5f) : Color.Lerp(red, yellow, f / 0.5f);
        }

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            foreach (KeyValuePair<Survivor, Entry> kv in _entries)
            {
                if (kv.Key == null) continue;
                Entry e = kv.Value;
                SurvivorHealth h = kv.Key.SurvivorHealth;
                Color c = e.mat.GetColor(ColorId) / 1.25f;
                sb.Append($"[{kv.Key.displayName} on={e.attached} hp={(h != null ? h.Total : -1f):0} incap={(h != null && h.IsIncapacitated)} appended={e.appended.Count} dups={e.dups.Count} " +
                    $"color=({c.r:0.00},{c.g:0.00},{c.b:0.00}) int={e.mat.GetFloat(IntensityId):0.00} width={e.mat.GetFloat(WidthId) * 100f:0.0}cm] ");
            }
            return sb.Length > 0 ? sb.ToString() : "no teammates";
        }
    }
}
