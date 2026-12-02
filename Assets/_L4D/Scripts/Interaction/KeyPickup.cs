using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 열쇠 (2026-12-01 열쇠 기믹): 레벨에 놓인 줍기. E = 줍는다 → 그 생존자가 지닌다 (가방 무게와 무관 — HUD 오른쪽 아래에 팀 전체 열쇠 표시).
    // 같은 번호의 잠긴 문(SaferoomDoor.requiredKey)은 이 열쇠를 지닌 사람만 연다 → 문의 consumeKey 면 열쇠는 사라진다.
    // 지닌 사람이 죽거나 나가면(봇으로 바뀌면) 그 자리에 떨어진다 — 다른 사람이 주워 막히지 않게. 다운은 그대로 지님.
    // 네트워크: 열쇠 하나 = in-scene NetworkObject 하나 (디스폰하지 않음). 지닌 생존자 슬롯·바닥 자리·사용됨 = 서버 쓰기 NV →
    // 각 피어가 매 프레임 비교해 모양·트리거를 숨기거나 그 자리로 옮긴다 (중간 참가자도 같은 값으로)
    public class KeyPickup : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Grab;
        [Tooltip("KeyCatalog 번호 (1 빨강 · 2 파랑 · 3 노랑 · 4 초록 · 5 보안 카드키)")]
        public byte key = KeyCatalog.Red;

        public static readonly List<KeyPickup> All = new List<KeyPickup>();

        readonly NetworkVariable<sbyte> _carrier = new NetworkVariable<sbyte>(-1, Everyone, ServerWrite); // 지닌 생존자 슬롯 (-1 = 바닥)
        readonly NetworkVariable<Vector3> _pos = new NetworkVariable<Vector3>(Vector3.zero, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _used = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        Vector3 _home;
        Quaternion _homeRot;
        Transform _visual;
        Collider[] _colliders;
        bool _shown = true;
        Vector3 _shownPos;
        Vector3 _lastCarrierPos;
        float _nextCheck;

        public string KeyName => KeyCatalog.Name(key);
        public bool Used => _used.Value;
        public bool OnGround => _carrier.Value < 0 && !_used.Value;
        public Survivor Carrier => _carrier.Value >= 0 && !_used.Value ? Survivor.BySlot(_carrier.Value) : null;

        void Awake()
        {
            _home = transform.position;
            _homeRot = transform.rotation;
            if (Auth) _pos.Value = _home;
            _shownPos = _home;
            _visual = BuildVisual(key, transform);
            _colliders = GetComponentsInChildren<Collider>(true);
        }

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        public override void OnNetworkSpawn() => Refresh(true);

        // ---------------- 상호작용 ----------------

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && OnGround;

        public override string GetPrompt(Interactor who) => $"{KeyName} 줍기";

        public override Vector3 FocusPoint => transform.position + Vector3.up * 0.08f;

        public override void Interact(Interactor who)
        {
            var s = who.GetComponent<Survivor>();
            if (!OnGround || s == null) return;
            _carrier.Value = (sbyte)s.Slot;
            _lastCarrierPos = s.Position;
            Refresh(false);
            if (Sfx.Bank != null) PickupSound(who, Sfx.Bank.keyPickup != null ? Sfx.Bank.keyPickup : Sfx.Bank.pickupItem);
            NetFx.Toast($"{KeyCatalog.With(s.displayName, "이", "가")} {KeyCatalog.With(KeyName, "을", "를")} 챙겼다");
        }

        // ---------------- 서버 ----------------

        // 문을 열며 쓴다 (사라짐)
        public void ServerConsume()
        {
            if (!Auth) return;
            _used.Value = true;
            _carrier.Value = -1;
            Refresh(false);
        }

        // 지닌 사람 자리(바닥)에 떨어뜨린다
        public void ServerDrop(Vector3 at)
        {
            if (!Auth || _carrier.Value < 0) return;
            Survivor s = Carrier;
            Vector3 p = at + Vector3.up * 0.6f;
            if (Physics.Raycast(p, Vector3.down, out RaycastHit hit, 4f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) p = hit.point;
            else p = at;
            _pos.Value = p + Vector3.up * 0.02f;
            _carrier.Value = -1;
            Refresh(false);
            NetFx.Toast($"{(s != null ? KeyCatalog.With(s.displayName, "이", "가") : "누군가")} {KeyCatalog.With(KeyName, "을", "를")} 떨어뜨렸다");
        }

        // 서버: 처음 자리로 (PVP 라운드 재시작 등)
        public override void ServerRestock()
        {
            if (!Auth) return;
            _used.Value = false;
            _carrier.Value = -1;
            _pos.Value = _home;
            Refresh(false);
        }

        // 개발: 이 생존자에게 바로 쥐어 준다
        public void ServerGive(Survivor s)
        {
            if (!Auth || s == null || _used.Value) return;
            _carrier.Value = (sbyte)s.Slot;
            _lastCarrierPos = s.Position;
            Refresh(false);
        }

        void Update()
        {
            Refresh(false);
            // 서버: 지닌 사람이 죽거나 나가면(봇으로 바뀌거나 사라짐) 떨어뜨린다
            if (!Auth || _carrier.Value < 0 || _used.Value || Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.2f;
            Survivor s = Survivor.BySlot(_carrier.Value);
            if (s != null) _lastCarrierPos = s.Position;
            bool lost = s == null || s.SurvivorHealth == null || s.SurvivorHealth.IsDead || s.IsBot;
            if (lost) ServerDrop(_lastCarrierPos);
        }

        // 각 피어: 바닥에 있으면 그 자리에 보이고, 누가 지녔거나 썼으면 숨긴다
        void Refresh(bool force)
        {
            bool show = OnGround;
            Vector3 pos = _pos.Value;
            if (IsSpawned || Auth)
            {
                if (pos != _shownPos || force)
                {
                    _shownPos = pos;
                    // 떨어진 자리의 방향은 자리에서 계산 (모든 피어가 같게)
                    if (pos != Vector3.zero) transform.SetPositionAndRotation(pos, pos == _home ? _homeRot : Quaternion.Euler(0f, Mathf.Repeat(pos.x * 37f + pos.z * 91f, 360f), 0f));
                }
            }
            if (show == _shown && !force) return;
            _shown = show;
            if (_visual != null) _visual.gameObject.SetActive(show);
            if (_colliders != null) foreach (Collider c in _colliders) if (c != null) c.enabled = show;
            InteractHighlight.Invalidate(this);
        }

        // 모형: 쇠 열쇠 + 색 꼬리표 / 카드키 = 색 카드 (실물보다 크게 — 바닥에서 보이게). 꼬리표는 발광 머티리얼 (GameDatabase.keyMaterials)
        public static Transform BuildVisual(byte key, Transform parent)
        {
            var root = new GameObject("Visual").transform;
            root.SetParent(parent, false);
            root.localScale = Vector3.one * 1.4f; // 실물보다 크게 — 바닥에서 보이게
            Material tag = TagMaterial(key);
            Material steel = SteelMaterial();
            if (KeyCatalog.IsCard(key))
            {
                Part(root, PrimitiveType.Cube, new Vector3(0f, 0.006f, 0f), new Vector3(0.15f, 0.012f, 0.095f), tag);
                Part(root, PrimitiveType.Cube, new Vector3(0f, 0.0125f, -0.025f), new Vector3(0.15f, 0.002f, 0.02f), steel); // 자기 띠
                Part(root, PrimitiveType.Cube, new Vector3(-0.045f, 0.0125f, 0.018f), new Vector3(0.035f, 0.002f, 0.028f), steel); // 칩
            }
            else
            {
                // 고리 + 몸통 + 이빨 (x 방향으로 누움) + 꼬리표
                Part(root, PrimitiveType.Cylinder, new Vector3(-0.07f, 0.006f, 0f), new Vector3(0.05f, 0.006f, 0.05f), steel);
                Part(root, PrimitiveType.Cube, new Vector3(0.0f, 0.006f, 0f), new Vector3(0.1f, 0.01f, 0.016f), steel);
                Part(root, PrimitiveType.Cube, new Vector3(0.03f, 0.006f, -0.014f), new Vector3(0.012f, 0.01f, 0.016f), steel);
                Part(root, PrimitiveType.Cube, new Vector3(0.042f, 0.006f, -0.011f), new Vector3(0.01f, 0.01f, 0.01f), steel);
                Part(root, PrimitiveType.Cube, new Vector3(-0.115f, 0.008f, 0.03f), new Vector3(0.07f, 0.014f, 0.045f), tag, Quaternion.Euler(0f, 30f, 0f));
            }
            return root;
        }

        static void Part(Transform parent, PrimitiveType type, Vector3 pos, Vector3 scale, Material m, Quaternion? rot = null)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot ?? Quaternion.identity;
            go.transform.localScale = scale;
            go.GetComponent<Renderer>().sharedMaterial = m;
        }

        static readonly Dictionary<byte, Material> TagMats = new Dictionary<byte, Material>();
        static Material _steel;

        static Material TagMaterial(byte key)
        {
            GameDatabase db = GameDatabase.I;
            if (db != null && db.keyMaterials != null && key < db.keyMaterials.Length && db.keyMaterials[key] != null) return db.keyMaterials[key];
            if (TagMats.TryGetValue(key, out Material m) && m != null) return m;
            m = RuntimeMat(KeyCatalog.Tint(key), "KeyTag");
            TagMats[key] = m;
            return m;
        }

        static Material SteelMaterial()
        {
            if (_steel == null) _steel = RuntimeMat(new Color(0.62f, 0.6f, 0.55f), "KeySteel");
            return _steel;
        }

        static Material RuntimeMat(Color c, string name)
        {
            Material baseMat = GameDatabase.I != null ? GameDatabase.I.gearMaterial : null;
            var m = baseMat != null ? new Material(baseMat) : new Material(Shader.Find("Universal Render Pipeline/Lit"));
            m.name = name;
            m.hideFlags = HideFlags.DontSave;
            m.SetColor("_BaseColor", c);
            return m;
        }

        // ---------------- 조회 ----------------

        // 이 생존자가 지닌 그 열쇠 (없으면 null)
        public static KeyPickup CarriedBy(Survivor s, byte key)
        {
            if (s == null) return null;
            foreach (KeyPickup k in All)
                if (k != null && k.key == key && !k.Used && k._carrier.Value == s.Slot) return k;
            return null;
        }

        public string Describe()
        {
            Survivor c = Carrier;
            return $"{name}({KeyName}) {(Used ? "used" : c != null ? "carried by " + c.displayName : "ground")} pos={transform.position:F1} shown={_shown}";
        }
    }
}
