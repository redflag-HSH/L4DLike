using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 장작 (PVP 모닥불, 2026-12-02): 지닌 개수(서버 쓰기, 모두가 읽음 — 등에 묶음이 보인다) + 그중 젖은 장작 수(서버 쓰기, 본인만 읽음 — 컬티스트가 제단에서 얻는다).
    //   모닥불 E 홀드 = 모두 넣는다 (Bonfire). 많이 들면 느려진다 (Holdout.MoveScaleOf). 죽으면 잃는다
    public partial class SurvivorInventory
    {
        public const int MaxWood = 5;

        readonly NetworkVariable<byte> _wood = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _wet = new NetworkVariable<byte>(0, NetworkVariableReadPermission.Owner, ServerWrite);

        public int Wood => _wood.Value;
        // 젖은 장작 (서버·본인만 정확 — 다른 피어에선 0)
        public int WetWood => _wet.Value;

        // 넣은 수 (꽉 차면 덜)
        public int ServerAddWood(int n, bool wet)
        {
            if (!Auth || n <= 0) return 0;
            int add = Mathf.Min(n, MaxWood - _wood.Value);
            if (add <= 0) return 0;
            _wood.Value = (byte)(_wood.Value + add);
            if (wet) _wet.Value = (byte)Mathf.Min(_wood.Value, _wet.Value + add);
            return add;
        }

        public void ServerTakeWood(out int dry, out int wet)
        {
            wet = Mathf.Min(_wet.Value, _wood.Value);
            dry = _wood.Value - wet;
            if (!Auth) return;
            _wood.Value = 0;
            _wet.Value = 0;
        }

        // ---------------- 등의 장작 묶음 (각 피어) ----------------

        Transform _bundle;
        int _bundleShown = -1;
        bool _bundleOnBone;
        float _bundleCheck;
        static Material _logMat;

        void UpdateWood()
        {
            // 죽으면 잃는다 (서버)
            if (Auth && _wood.Value > 0)
            {
                Survivor s = GetComponent<Survivor>();
                if (s != null && !s.IsAlive)
                {
                    _wood.Value = 0;
                    _wet.Value = 0;
                }
            }
            int n = _wood.Value;
            // 모델이 늦게 생기거나 바뀌면(외형) 1초마다 다시 붙인다
            bool redo = n > 0 && (_bundle == null || (!_bundleOnBone && Time.time >= _bundleCheck));
            if (n == _bundleShown && !redo) return;
            _bundleCheck = Time.time + 1f;
            _bundleShown = n;
            if (_bundle != null) Destroy(_bundle.gameObject);
            _bundle = null;
            if (n <= 0) return;
            var model = GetComponentInChildren<SurvivorModel>();
            Transform chest = model != null ? model.Bone(HumanBodyBones.Chest) : null;
            Transform parent = chest != null ? chest : transform;
            _bundleOnBone = chest != null;
            var root = new GameObject("WoodBundle").transform;
            root.SetParent(parent, false);
            // 몸 기준 자리: 등 뒤 (생존자 루트의 뒤쪽) — 뼈 축이 모델마다 달라 월드 방향으로 놓는다
            root.position = (chest != null ? chest.position : transform.position + Vector3.up * 1.25f) - transform.forward * 0.24f;
            root.rotation = transform.rotation;
            if (_logMat == null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit");
                _logMat = new Material(sh != null ? sh : Shader.Find("Standard")) { name = "WoodBundle" };
                _logMat.SetColor("_BaseColor", new Color(0.36f, 0.25f, 0.16f));
                _logMat.color = new Color(0.36f, 0.25f, 0.16f);
            }
            for (int i = 0; i < n; i++)
            {
                var log = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                Destroy(log.GetComponent<Collider>());
                log.name = "Log";
                log.transform.SetParent(root, false);
                int row = i / 3, col = i % 3;
                log.transform.localPosition = new Vector3((col - 1) * 0.11f + row * 0.055f, -0.05f + row * 0.1f, -row * 0.02f);
                log.transform.localRotation = Quaternion.Euler(0f, 0f, 90f + (i % 2 == 0 ? 6f : -5f));
                log.transform.localScale = new Vector3(0.1f, 0.34f, 0.1f);
                var r = log.GetComponent<Renderer>();
                r.sharedMaterial = _logMat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            }
            _bundle = root;
        }
    }
}
