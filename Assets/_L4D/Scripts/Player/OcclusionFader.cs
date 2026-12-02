using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 카메라를 가리는 캐릭터(팀원/좀비)를 디더 반투명으로 (셰이더 그래프 L4D/CharacterOcclusionFade).
    // 평소엔 원래 머티리얼 그대로 두고, 가릴 때만 같은 텍스처·값을 복사한 페이드 머티리얼로 바꿔 끼운다.
    //   페이드 머티리얼은 원본당 하나를 공유하고, 투명도는 렌더러별 MaterialPropertyBlock(_Fade) 로 준다 → 같은 모델을 쓰는 다른 캐릭터에 번지지 않음.
    //   다시 보이게 되면(_Fade = 1) 원래 머티리얼로 되돌린다. URP Lit 계열이 아닌 머티리얼(파티클/언릿/손전등 빛줄기)은 반쯤 사라질 때 렌더링만 끈다.
    // ThirdPersonCamera 가 매 프레임 Request(가릴 캐릭터, 목표 투명도) → Tick 을 부른다. 로컬 전용 (네트워크 없음).
    public class OcclusionFader
    {
        static readonly int FadeId = Shader.PropertyToID("_Fade");
        static readonly Dictionary<Material, Material> FadeMats = new Dictionary<Material, Material>();

        class Part
        {
            public Renderer renderer;
            public Material[] original;
            public Material[] faded;   // null = 지원 안 함 (반쯤 사라지면 렌더링 끔)
            public bool hadBlock;
        }

        class Entry
        {
            public Transform root;
            public readonly List<Part> parts = new List<Part>();
            public float fade = 1f, request = 1f, nextScan, rate = 1f;
            public bool requested, swapped;
            public Transform keep; // 이 아래 렌더러는 지우지 않는다 (PiP 조준경 시점의 총·렌즈)
        }

        readonly Dictionary<Transform, Entry> _entries = new Dictionary<Transform, Entry>();
        readonly List<Transform> _remove = new List<Transform>();
        readonly MaterialPropertyBlock _mpb = new MaterialPropertyBlock();
        readonly Shader _shader;

        // 초당 투명도 변화량 (0.2초 안팎으로 사라지고 나타남)
        public float speed = 5f;

        public OcclusionFader(Shader shader) => _shader = shader;

        // 그 캐릭터의 지금 불투명도 (가리지 않으면 1) — 동료 테두리(TeamOutline)가 같이 흐려진다
        public float FadeOf(Transform root) => root != null && _entries.TryGetValue(root, out Entry e) ? e.fade : 1f;

        // 테스트용: "이름 fade=0.42 parts=12(unsupported 2)" 목록
        public string Describe()
        {
            var sb = new System.Text.StringBuilder(_shader == null ? "no shader " : "");
            foreach (Entry e in _entries.Values)
            {
                if (e.root == null) continue;
                int unsupported = e.parts.FindAll(p => p.faded == null).Count;
                sb.Append($"[{e.root.name} fade={e.fade:F2} parts={e.parts.Count}(unsupported {unsupported})] ");
            }
            return sb.Length == 0 ? "none" : sb.ToString();
        }

        // 이번 프레임 이 캐릭터를 최대 alpha 까지 투명하게 (여러 번 부르면 가장 투명한 값). rate = 사라지는 속도 배율 (조준경 시점의 내 몸)
        // keep = 그 아래 렌더러는 남긴다 (PiP 조준경 시점: 눈앞의 조준경·렌즈가 붙은 총 모델)
        public void Request(Transform root, float alpha, float rate = 1f, Transform keep = null)
        {
            if (root == null) return;
            if (!_entries.TryGetValue(root, out Entry e))
            {
                e = new Entry { root = root };
                _entries[root] = e;
            }
            e.request = e.requested ? Mathf.Min(e.request, alpha) : alpha;
            e.rate = e.requested ? Mathf.Max(e.rate, rate) : rate;
            e.requested = true;
            e.keep = keep;
        }

        public void Tick(float dt)
        {
            foreach (Entry e in _entries.Values)
            {
                float target = e.requested ? e.request : 1f;
                e.requested = false;
                if (e.root == null)
                {
                    _remove.Add(e.root);
                    continue;
                }
                e.fade = Mathf.MoveTowards(e.fade, target, speed * (target < e.fade ? e.rate : 1f) * dt);
                e.rate = 1f;
                if (e.fade < 0.999f) Apply(e);
                else
                {
                    Restore(e);
                    _remove.Add(e.root);
                }
            }
            foreach (Transform t in _remove) _entries.Remove(t);
            _remove.Clear();
        }

        // 카메라 대상이 바뀌거나 씬을 떠날 때 전부 원래대로
        public void Clear()
        {
            foreach (Entry e in _entries.Values) Restore(e);
            _entries.Clear();
        }

        void Apply(Entry e)
        {
            // 무기 교체/모델 변경으로 렌더러가 바뀌면 다시 모은다 (0.5초마다 확인)
            if (!e.swapped || Time.unscaledTime >= e.nextScan)
            {
                e.nextScan = Time.unscaledTime + 0.5f;
                Rescan(e);
                e.swapped = true;
            }
            for (int i = e.parts.Count - 1; i >= 0; i--)
            {
                Part p = e.parts[i];
                if (p.renderer == null) continue;
                // 남길 대상 아래로 들어온 렌더러(조준경에 눈을 댄 총)는 원래대로 돌려 놓고 뺀다
                if (e.keep != null && p.renderer.transform.IsChildOf(e.keep))
                {
                    RestorePart(p);
                    e.parts.RemoveAt(i);
                    continue;
                }
                if (p.faded == null)
                {
                    p.renderer.forceRenderingOff = e.fade < 0.5f;
                    continue;
                }
                p.renderer.GetPropertyBlock(_mpb);
                _mpb.SetFloat(FadeId, e.fade);
                p.renderer.SetPropertyBlock(_mpb);
            }
        }

        void Rescan(Entry e)
        {
            // 사라진 렌더러 정리, 새 렌더러 추가 (이미 바꾼 것은 그대로)
            for (int i = e.parts.Count - 1; i >= 0; i--)
                if (e.parts[i].renderer == null) e.parts.RemoveAt(i);
            foreach (Renderer r in e.root.GetComponentsInChildren<Renderer>())
            {
                if (e.parts.Exists(p => p.renderer == r)) continue;
                if (e.keep != null && r.transform.IsChildOf(e.keep)) continue;
                var part = new Part { renderer = r, original = r.sharedMaterials, hadBlock = r.HasPropertyBlock() };
                part.faded = FadeSet(part.original);
                if (part.faded != null) r.sharedMaterials = part.faded;
                e.parts.Add(part);
            }
        }

        void Restore(Entry e)
        {
            foreach (Part p in e.parts) RestorePart(p);
            e.parts.Clear();
            e.swapped = false;
        }

        void RestorePart(Part p)
        {
            if (p.renderer == null) return;
            if (p.faded == null)
            {
                p.renderer.forceRenderingOff = false;
                return;
            }
            p.renderer.sharedMaterials = p.original;
            if (p.hadBlock)
            {
                p.renderer.GetPropertyBlock(_mpb);
                _mpb.SetFloat(FadeId, 1f);
                p.renderer.SetPropertyBlock(_mpb);
            }
            else p.renderer.SetPropertyBlock(null); // 원래 블록이 없었으면 지워서 SRP 배처를 되살린다
        }

        // 렌더러의 머티리얼 전부를 페이드 머티리얼로 (하나라도 지원 안 하면 null)
        Material[] FadeSet(Material[] originals)
        {
            if (_shader == null) return null;
            var set = new Material[originals.Length];
            for (int i = 0; i < originals.Length; i++)
            {
                // 동료 체력 테두리(TeamOutline)는 페이드 없이 그대로
                if (TeamOutline.IsOutline(originals[i])) { set[i] = originals[i]; continue; }
                Material m = FadeMaterial(originals[i]);
                if (m == null) return null;
                set[i] = m;
            }
            return set;
        }

        Material FadeMaterial(Material src)
        {
            if (src == null || !Supported(src.shader)) return null;
            if (FadeMats.TryGetValue(src, out Material m) && m != null) return m;
            m = new Material(_shader) { name = src.name + " (Fade)", hideFlags = HideFlags.DontSave };
            // 이름이 같은 속성(_BaseMap, _BaseColor, _BumpMap, _Metallic …)을 그대로 가져온다
            m.CopyPropertiesFromMaterial(src);
            m.shaderKeywords = new string[0];
            m.renderQueue = -1;
            if (src.HasProperty("_BaseMap"))
            {
                m.SetVector("_BaseTiling", src.GetTextureScale("_BaseMap"));
                m.SetVector("_BaseOffset", src.GetTextureOffset("_BaseMap"));
            }
            bool clip = src.HasProperty("_AlphaClip") && src.GetFloat("_AlphaClip") > 0.5f;
            bool transparent = src.HasProperty("_Surface") && src.GetFloat("_Surface") > 0.5f;
            m.SetFloat("_UseCutoff", clip ? 1f : 0f);
            m.SetFloat("_UseAlpha", transparent ? 1f : 0f);
            m.SetFloat("_UseMetallicMap", src.HasProperty("_MetallicGlossMap") && src.GetTexture("_MetallicGlossMap") != null ? 1f : 0f);
            if (!src.IsKeywordEnabled("_EMISSION")) m.SetColor("_EmissionColor", Color.black);
            m.SetFloat(FadeId, 1f);
            FadeMats[src] = m;
            return m;
        }

        static bool Supported(Shader s)
        {
            if (s == null) return false;
            string n = s.name;
            return n == "Universal Render Pipeline/Lit" || n == "Universal Render Pipeline/Simple Lit" || n == "Universal Render Pipeline/Complex Lit";
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => FadeMats.Clear();
    }
}
