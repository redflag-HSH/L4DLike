using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.Rendering;

namespace L4D
{
    // 상호작용 대상 하이라이트 (각 피어 로컬, 내 생존자 기준. 네트워크 없음).
    //  - 바라보는 대상(E 프롬프트가 뜨는 것): 밝은 외곽선 + 맥박처럼 깜빡이는 림 글로우
    //  - 근처의 줍는 물건(무기·아이템·탄약, nearRadius 안, 화면에서 가려지지 않은 것): 은은한 외곽선
    //  - 쓸 수 없는 대상(CanInteract = false: 소진·잠김)과 소생 대상(팀원)은 그리지 않는다
    // 대상의 메시마다 같은 모양을 Graphics.RenderMesh 로 한 번 더 그린다 (씬에 오브젝트를 만들지 않음, 원래 머티리얼은 그대로):
    // L4D/InteractHighlightOutline(뒷면을 법선 방향으로 부풀린 실루엣) + L4D/InteractHighlightRim(가산 프레넬), 색/세기는 대상별 MaterialPropertyBlock.
    // 읽을 수 있는 메시는 법선을 위치별로 합친 사본(상자 모서리에서도 외곽선이 끊기지 않음), 읽기 불가 메시는 원본 서브메시를 그대로,
    // 정적 배칭된 렌더러는 레벨을 합친 메시에서 그 렌더러 몫의 서브메시 구간만(월드 좌표) 그린다.
    public class InteractHighlight : MonoBehaviour
    {
        static InteractHighlight _i;

        public static void Ensure()
        {
            if (_i != null) return;
            var go = new GameObject("[Highlight]");
            _i = go.AddComponent<InteractHighlight>();
        }

        // 대상의 모양이 바뀜 (장비 줍기 자리에 다른 장비가 놓임 등) → 다음에 그릴 때 메시를 다시 모은다
        public static void Invalidate(Interactable t)
        {
            if (_i == null || t == null || !_i._entries.TryGetValue(t, out Entry e)) return;
            e.parts.Clear();
            e.built = false;
        }

        [Tooltip("이 거리 안의 줍는 물건에 은은한 외곽선 (바깥 40% 구간에서 서서히 옅어짐)")]
        public float nearRadius = 2.5f;
        public Color focusColor = new Color(1f, 0.8f, 0.38f);
        public Color nearColor = new Color(0.55f, 0.82f, 1f);
        [Range(0f, 1f)] public float nearIntensity = 0.45f;
        public float fadeSpeed = 6f;

        struct Part
        {
            public Renderer source;
            public Mesh mesh;
            public int subStart, subCount;
            public bool world;     // 정적 배칭: 합친 메시가 월드 좌표
        }

        class Entry
        {
            public Interactable target;
            public readonly List<Part> parts = new List<Part>();
            public readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            public float current, desired;
            public Color color;
            public bool built;
        }

        readonly Dictionary<Interactable, Entry> _entries = new Dictionary<Interactable, Entry>();
        readonly List<Interactable> _remove = new List<Interactable>();
        readonly HashSet<Interactable> _near = new HashSet<Interactable>();
        readonly Dictionary<Interactable, float> _nearDist = new Dictionary<Interactable, float>();
        static readonly Dictionary<Mesh, Mesh> SmoothCache = new Dictionary<Mesh, Mesh>();
        static readonly Collider[] Buffer = new Collider[64];
        static readonly int ColorId = Shader.PropertyToID("_Color"), IntensityId = Shader.PropertyToID("_Intensity");
        Material _outline, _rim;
        ThirdPersonCamera _cam;
        float _nextScan;
        Interactable _focus;

        void Awake()
        {
            GameDatabase db = GameDatabase.I;
            Shader outline = db != null ? db.highlightOutlineShader : null, rim = db != null ? db.highlightRimShader : null;
            if (outline == null || rim == null)
            {
                Debug.LogWarning("[L4D] 하이라이트 셰이더가 DB 에 없습니다 (L4DSceneBuilder.AssignShadersNow)");
                return;
            }
            _outline = new Material(outline) { name = "InteractHighlightOutline", hideFlags = HideFlags.DontSave };
            _rim = new Material(rim) { name = "InteractHighlightRim", hideFlags = HideFlags.DontSave };
            // 부품이 많은 총(겹친 면이 가산으로 쌓임)도 덩어리처럼 뭉개지지 않게 채움은 약하게, 테두리 위주로
            _rim.SetFloat("_Fill", 0.03f);
            _rim.SetFloat("_RimPower", 3f);
        }

        void OnDestroy()
        {
            if (_i == this) _i = null;
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_LateUpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.InteractHighlight.LateUpdate");
        void LateUpdate() { using (s_LateUpdateMarker.Auto()) LateUpdateBody(); }

        void LateUpdateBody()
        {
            if (_outline == null) return;
            Survivor me = Survivor.Local;
            Interactor it = me != null ? me.Interactor : null;
            Interactable focus = it != null ? it.Focus : null;
            if (focus is ReviveTarget || (focus != null && it != null && !focus.CanInteract(it))) focus = null;
            _focus = focus;
            if (Time.time >= _nextScan)
            {
                _nextScan = Time.time + 0.2f;
                ScanNear(me, it);
            }

            foreach (Entry e in _entries.Values) e.desired = 0f;
            foreach (Interactable n in _near)
            {
                if (n == null || n == focus) continue;
                Entry e = Get(n);
                float d = _nearDist.TryGetValue(n, out float dist) ? dist : 0f;
                e.desired = nearIntensity * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(nearRadius * 0.6f, nearRadius, d)));
                e.color = nearColor;
            }
            if (focus != null)
            {
                Entry e = Get(focus);
                e.desired = 0.78f + 0.22f * Mathf.Sin(Time.time * 6.5f);
                e.color = focusColor;
            }

            float dt = Time.deltaTime;
            foreach (KeyValuePair<Interactable, Entry> kv in _entries)
            {
                Entry e = kv.Value;
                if (kv.Key == null)
                {
                    _remove.Add(kv.Key);
                    continue;
                }
                // 켜질 때는 빠르게, 꺼질 때는 서서히 (바라보는 동안의 맥박은 그대로 따라감)
                e.current = e.desired >= e.current ? Mathf.MoveTowards(e.current, e.desired, dt * fadeSpeed * 2f) : Mathf.MoveTowards(e.current, e.desired, dt * fadeSpeed);
                Apply(e);
            }
            foreach (Interactable k in _remove) _entries.Remove(k);
            _remove.Clear();
        }

        Entry Get(Interactable target)
        {
            if (!_entries.TryGetValue(target, out Entry e))
            {
                e = new Entry { target = target };
                _entries[target] = e;
            }
            return e;
        }

        // 근처의 줍는 물건 중 쓸 수 있고 카메라에서 보이는 것
        void ScanNear(Survivor me, Interactor it)
        {
            _near.Clear();
            _nearDist.Clear();
            if (me == null || it == null || !it.CanAct) return;
            if (_cam == null) _cam = FindAnyObjectByType<ThirdPersonCamera>();
            Vector3 eye = _cam != null ? _cam.transform.position : me.transform.position + Vector3.up * 1.6f;
            int n = Physics.OverlapSphereNonAlloc(me.transform.position, nearRadius, Buffer, 1 << Layers.Interactable, QueryTriggerInteraction.Collide);
            for (int i = 0; i < n; i++)
            {
                Interactable t = Buffer[i].GetComponentInParent<Interactable>();
                if (t == null || _near.Contains(t) || !IsPickup(t) || !t.isActiveAndEnabled || !t.CanInteract(it)) continue;
                Vector3 p = t.FocusPoint;
                if (Physics.Linecast(eye, p, out RaycastHit hit, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore) && !hit.transform.IsChildOf(t.transform)) continue;
                _near.Add(t);
                _nearDist[t] = Vector3.Distance(me.transform.position, Buffer[i].ClosestPoint(me.transform.position));
            }
        }

        static bool IsPickup(Interactable t) => t is WeaponPickup || t is ItemPickup || t is AmmoPile || t is GearPickup || t is KeyPickup;

        void Apply(Entry e)
        {
            if (e.current <= 0.005f) return;
            if (!e.built) Build(e);
            e.mpb.SetColor(ColorId, e.color * 1.4f);
            e.mpb.SetFloat(IntensityId, e.current);
            foreach (Part p in e.parts)
            {
                if (p.source == null || p.mesh == null || !p.source.enabled || !p.source.gameObject.activeInHierarchy) continue;
                Matrix4x4 m = p.world ? Matrix4x4.identity : p.source.transform.localToWorldMatrix;
                int layer = p.source.gameObject.layer;
                for (int i = p.subStart; i < p.subStart + p.subCount; i++)
                {
                    Graphics.RenderMesh(Params(_outline, e.mpb, layer), p.mesh, i, m);
                    Graphics.RenderMesh(Params(_rim, e.mpb, layer), p.mesh, i, m);
                }
            }
        }

        static RenderParams Params(Material mat, MaterialPropertyBlock mpb, int layer) => new RenderParams(mat)
        {
            matProps = mpb,
            layer = layer,
            shadowCastingMode = ShadowCastingMode.Off,
            receiveShadows = false,
            lightProbeUsage = LightProbeUsage.Off,
            reflectionProbeUsage = ReflectionProbeUsage.Off,
        };

        void Build(Entry e)
        {
            e.built = true;
            foreach (Renderer r in e.target.GetComponentsInChildren<Renderer>(true))
            {
                if (!(r is MeshRenderer || r is SkinnedMeshRenderer)) continue;
                if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
                if (r is SkinnedMeshRenderer smr)
                {
                    if (smr.sharedMesh == null) continue;
                    var baked = new Mesh { name = smr.sharedMesh.name + " (Baked)", hideFlags = HideFlags.DontSave };
                    smr.BakeMesh(baked, false); // 스케일 없이 로컬 좌표 → 렌더러 변환 행렬(스케일 포함)로 그린다
                    AddMesh(e, r, baked);
                    continue;
                }
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                if (r.isPartOfStaticBatch && r is MeshRenderer batched)
                {
                    // 정적 배칭: MeshFilter 가 레벨을 합친 메시를 돌려준다 → 이 렌더러 몫의 서브메시 구간만 (월드 좌표)
                    e.parts.Add(new Part { source = r, mesh = mf.sharedMesh, subStart = batched.subMeshStartIndex, subCount = r.sharedMaterials.Length, world = true });
                    continue;
                }
                AddMesh(e, r, mf.sharedMesh);
            }
        }

        static void AddMesh(Entry e, Renderer r, Mesh mesh)
        {
            Mesh smooth = Smoothed(mesh);
            if (smooth != null) e.parts.Add(new Part { source = r, mesh = smooth, subStart = 0, subCount = 1 });
            else e.parts.Add(new Part { source = r, mesh = mesh, subStart = 0, subCount = mesh.subMeshCount }); // 읽기 불가: 원본 서브메시 그대로
        }

        // 위치가 같은 정점의 법선을 합쳐(평균) 부드럽게 + 서브메시를 하나로 → 외곽선/림 두 머티리얼을 같은 삼각형에 그린다
        static Mesh Smoothed(Mesh src)
        {
            if (SmoothCache.TryGetValue(src, out Mesh cached)) return cached;
            if (!src.isReadable)
            {
                SmoothCache[src] = null;
                return null;
            }
            Vector3[] verts = src.vertices;
            Vector3[] normals = src.normals;
            if (normals == null || normals.Length != verts.Length)
            {
                var tmp = Instantiate(src);
                tmp.RecalculateNormals();
                normals = tmp.normals;
                Destroy(tmp);
            }
            var sum = new Dictionary<Vector3Int, Vector3>();
            var keys = new Vector3Int[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                keys[i] = Vector3Int.RoundToInt(verts[i] * 1000f);
                sum.TryGetValue(keys[i], out Vector3 acc);
                sum[keys[i]] = acc + normals[i];
            }
            var smooth = new Vector3[verts.Length];
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 nrm = sum[keys[i]];
                smooth[i] = nrm.sqrMagnitude > 1e-8f ? nrm.normalized : normals[i];
            }
            var tris = new List<int>();
            for (int s = 0; s < src.subMeshCount; s++)
                if (src.GetTopology(s) == MeshTopology.Triangles) tris.AddRange(src.GetTriangles(s));
            var m = new Mesh
            {
                name = src.name + " (Highlight)",
                indexFormat = verts.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16,
                hideFlags = HideFlags.DontSave,
            };
            m.vertices = verts;
            m.normals = smooth;
            m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            SmoothCache[src] = m;
            return m;
        }

        // 테스트 표시: 그려지는 대상
        public static string Describe()
        {
            if (_i == null) return "inactive";
            var sb = new StringBuilder($"focus={(_i._focus != null ? _i._focus.name : "-")} near={_i._near.Count} ");
            foreach (Entry e in _i._entries.Values)
                if (e.target != null && e.current > 0.005f)
                {
                    sb.Append($"[{e.target.name} {e.current:F2} parts={e.parts.Count}");
                    foreach (Part p in e.parts)
                        if (p.source != null && p.mesh != null)
                            sb.Append($" {p.source.name}:sub{p.subStart}+{p.subCount}{(p.world ? "/static" : "")}");
                    sb.Append("] ");
                }
            return sb.ToString();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _i = null;
            SmoothCache.Clear();
        }
    }
}
