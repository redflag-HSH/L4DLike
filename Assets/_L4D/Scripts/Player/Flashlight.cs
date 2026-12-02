using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 손전등 (T 로 켜고 끔). 조준 피벗에 달려 드래그된 총구 방향을 비춘다.
    // 팀원 구별: 다른 사람 화면에는 슬롯 색의 빛줄기(가산 블렌드 원뿔)와 렌즈가 보이고, 빛도 슬롯 색이 살짝 섞인다.
    // 네트워크: 켜짐 상태는 소유자 쓰기 NetworkVariable (봇은 서버가 리더의 손전등을 따라 켠다).
    //   그림자는 비용 때문에 내 손전등만 (L4D 와 같은 방식), 빛줄기는 내 화면에선 숨긴다 (시야를 뿌옇게 하지 않게).
    // 실행 순서 125: SurvivorModel(120)이 조준 피벗을 어깨로 옮긴 뒤 — 거치 무기를 잡은 동안 손전등을 그 총에 옮겨 단다
    [DefaultExecutionOrder(125)]
    public class Flashlight : NetBehaviour
    {
        public Light spot;
        public MeshRenderer beam;
        public Renderer lens;
        [Tooltip("빛에 섞는 슬롯 색 비율")]
        [Range(0f, 1f)] public float tint = 0.18f;
        public Color baseColor = new Color(1f, 0.95f, 0.85f);
        [Tooltip("빛줄기 길이 (m) / 원뿔 각 대비 굵기 비율")]
        public float beamLength = 9f;
        public float beamWidthScale = 0.55f;
        [Range(0f, 1f)] public float beamAlpha = 0.16f;

        readonly NetworkVariable<bool> _on = new NetworkVariable<bool>(false, Everyone, OwnerWrite);

        public bool IsOn => _on.Value;

        Survivor _survivor;
        MaterialPropertyBlock _mpb;
        bool _shown, _visualInit;
        int _appliedSlot = -1;
        float _beamFade = -1f;
        static Mesh _cone;
        static Camera _cam;
        // 거치 무기를 잡은 동안: 손전등(빛·렌즈·빛줄기 묶음)을 거치 무기 총 몸통 오른쪽에 (총구 방향을 비춤). 내리면 원래 자리(조준 피벗)로
        static readonly Vector3 MountOffset = new Vector3(0.13f, 0.07f, 0.3f);
        Transform _root;
        Vector3 _rootLocalPos;
        Quaternion _rootLocalRot;
        bool _rootMoved;

        void Awake()
        {
            _survivor = GetComponent<Survivor>();
            _mpb = new MaterialPropertyBlock();
            _root = spot != null ? spot.transform : null; // "Flashlight" 묶음 (빛이 그 자체에, 렌즈·빛줄기는 자식)
            if (_root == transform) _root = null;
            if (_root != null)
            {
                _rootLocalPos = _root.localPosition;
                _rootLocalRot = _root.localRotation;
            }
            if (beam != null)
            {
                var mf = beam.GetComponent<MeshFilter>();
                if (mf != null) mf.sharedMesh = Cone();
            }
            Apply(false);
        }

        public override void OnNetworkSpawn()
        {
            // 중간 참가: 이미 켜져 있던 손전등은 딸깍 소리 없이
            _shown = _on.Value;
            _visualInit = false;
        }

        // 소유자 (PlayerController / 봇 로직)
        public void Toggle() => SetOn(!IsOn);

        public void SetOn(bool on)
        {
            if (!Owner || _on.Value == on) return;
            _on.Value = on;
        }

        void Update()
        {
            // 서버의 봇: 리더(가장 앞선 플레이어)가 켜면 같이 켠다
            if (Auth && Owner && _survivor != null && _survivor.IsBot)
            {
                Survivor leader = Survivor.Leader;
                Flashlight lf = leader != null ? leader.GetComponent<Flashlight>() : null;
                SetOn(lf != null && lf.IsOn);
            }

            bool on = IsOn;
            if (on != _shown)
            {
                _shown = on;
                if (_survivor == null || _survivor.IsAlive)
                    Sfx.PlayAttached(Sfx.Bank.flashlightClick, transform, Vector3.up * 1.3f, 1f, 1f, 0f, _survivor != null && _survivor.IsMine);
            }
            Apply(on && (_survivor == null || _survivor.IsAlive));
            UpdateBeamFade();
        }

        void LateUpdate()
        {
            if (_root == null) return;
            MountedGun g = _survivor != null && _survivor.Weapons != null ? _survivor.Weapons.Mount : null;
            if (g != null && g.pitchPivot != null)
            {
                _root.SetPositionAndRotation(g.pitchPivot.TransformPoint(MountOffset), g.pitchPivot.rotation);
                _rootMoved = true;
            }
            else if (_rootMoved)
            {
                _root.localPosition = _rootLocalPos;
                _root.localRotation = _rootLocalRot;
                _rootMoved = false;
            }
        }

        // 카메라가 빛줄기 원뿔 안이나 근처에 들어오면(팀원이 나를 비추면) 화면 전체가 뿌옇게 덮이지 않게 흐린다
        void UpdateBeamFade()
        {
            if (beam == null || !beam.enabled) return;
            if (_cam == null) _cam = Camera.main;
            float fade = 1f;
            if (_cam != null)
            {
                Transform b = beam.transform;
                Vector3 toCam = _cam.transform.position - b.position;
                float dist = toCam.magnitude;
                float len = b.localScale.z;
                float half = Mathf.Atan2(b.localScale.x, len) * Mathf.Rad2Deg;
                if (dist < len + 2f)
                {
                    float angle = Vector3.Angle(b.forward, toCam);
                    fade = Mathf.InverseLerp(half * 1.2f, half * 2.5f + 10f, angle);
                    // 원뿔 밖이어도 카메라 바로 옆을 지나가면 화면 한쪽을 크게 덮는다 → 축까지의 거리로도 흐린다
                    float along = Mathf.Clamp(Vector3.Dot(toCam, b.forward), 0f, len);
                    float radiusHere = b.localScale.x * along / len;
                    float fromAxis = Vector3.Distance(_cam.transform.position, b.position + b.forward * along);
                    fade = Mathf.Min(fade, Mathf.InverseLerp(radiusHere + 0.3f, radiusHere + 3.5f, fromAxis));
                }
                if (dist < 1.5f) fade = Mathf.Min(fade, dist / 1.5f);
            }
            if (Mathf.Abs(fade - _beamFade) < 0.02f) return;
            _beamFade = fade;
            Color slotColor = _survivor != null ? _survivor.color : Color.white;
            Color c = Color.Lerp(Color.white, slotColor, 0.65f);
            c.a = beamAlpha * fade;
            beam.GetPropertyBlock(_mpb);
            _mpb.SetColor("_BaseColor", c);
            beam.SetPropertyBlock(_mpb);
        }

        void Apply(bool on)
        {
            bool mine = _survivor != null && _survivor.IsMine;
            int look = _survivor != null ? _survivor.Slot * 100000 + _survivor.LookVersion : 0; // 슬롯이나 고른 색이 바뀌면 다시 칠한다
            if (_visualInit && look == _appliedSlot && spot != null && spot.enabled == on && (spot.shadows != LightShadows.None) == (on && mine))
                return;
            _visualInit = true;
            _appliedSlot = look;
            Color slotColor = _survivor != null ? _survivor.color : Color.white;

            if (spot != null)
            {
                spot.enabled = on;
                spot.color = Color.Lerp(baseColor, slotColor, tint);
                spot.shadows = on && mine ? LightShadows.Soft : LightShadows.None;
            }
            if (beam != null)
            {
                beam.enabled = on && !mine;
                float len = beamLength;
                float radius = Mathf.Tan((spot != null ? spot.spotAngle : 50f) * 0.5f * Mathf.Deg2Rad) * len * beamWidthScale;
                beam.transform.localScale = new Vector3(radius, radius, len);
                _beamFade = -1f; // 색/표시가 바뀌었으니 다음 UpdateBeamFade 에서 다시 칠한다
            }
            if (lens != null)
            {
                lens.GetPropertyBlock(_mpb);
                _mpb.SetColor("_EmissionColor", on ? slotColor * 4f : Color.black);
                lens.SetPropertyBlock(_mpb);
            }
        }

        // 꼭짓점이 원점, +z 방향 길이 1·밑면 반지름 1 인 열린 원뿔 (양면). 정점 알파: 꼭짓점 1 → 끝 0 (빛줄기가 멀어질수록 흐려짐)
        static Mesh Cone()
        {
            if (_cone != null) return _cone;
            const int seg = 20;
            var verts = new Vector3[seg * 2];
            var colors = new Color[seg * 2];
            for (int i = 0; i < seg; i++)
            {
                float a = i / (float)seg * Mathf.PI * 2f;
                verts[i] = new Vector3(Mathf.Cos(a) * 0.04f, Mathf.Sin(a) * 0.04f, 0f);
                verts[seg + i] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 1f);
                colors[i] = new Color(1f, 1f, 1f, 1f);
                colors[seg + i] = new Color(1f, 1f, 1f, 0f);
            }
            var tris = new int[seg * 12];
            int t = 0;
            for (int i = 0; i < seg; i++)
            {
                int a0 = i, a1 = (i + 1) % seg, b0 = seg + i, b1 = seg + (i + 1) % seg;
                // 바깥면
                tris[t++] = a0; tris[t++] = b0; tris[t++] = b1;
                tris[t++] = a0; tris[t++] = b1; tris[t++] = a1;
                // 안쪽면
                tris[t++] = a0; tris[t++] = b1; tris[t++] = b0;
                tris[t++] = a0; tris[t++] = a1; tris[t++] = b1;
            }
            _cone = new Mesh { name = "FlashlightBeam" };
            _cone.vertices = verts;
            _cone.colors = colors;
            _cone.triangles = tris;
            _cone.RecalculateBounds();
            return _cone;
        }
    }
}
