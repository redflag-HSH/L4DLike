using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 장작이 나오는 곳 (PVP 모닥불, 2026-12-02):
    //   Tree = 벨 수 있는 나무 — 근접무기로 hitsToFell 번 찍으면(WeaponHandler 근접 → 벽 대신 나무 줄기에 맞음 → TryChop) 쓰러지고 통나무 logs 개가 남는다.
    //          쓰러질 때 우지끈 소리·소음(좀비가 듣는다). 아침이면 다시 선다 (ServerRestock — Holdout 이 RestockAll)
    //   Pile = 통나무 더미 — 처음부터 logs 개, 아침마다 다시 채워진다
    //   E = 남은 통나무를 지닐 수 있는 만큼 줍는다 (SurvivorInventory.ServerAddWood)
    // 네트워크: 쓰러짐(시각)·남은 통나무 = NV. 찍은 횟수는 서버만. 쓰러지는 연출은 각 피어가 시각으로
    public class WoodSource : Interactable
    {
        public enum Kind : byte { Tree, Pile }

        public Kind kind = Kind.Tree;
        public int hitsToFell = 4;
        public int logs = 3;
        [Tooltip("나무: 줄기·수관 (쓰러질 때 밑동을 축으로 돌린다 — 콜라이더는 줄기에)")]
        public Transform standing;
        [Tooltip("쓰러진 뒤 보이는 통나무 (남은 수만큼 자식을 켠다)")]
        public Transform logVisuals;
        [Tooltip("쓰러지는 방향 (월드 yaw)")]
        public float fallYaw;

        readonly NetworkVariable<float> _felledAt = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _left = new NetworkVariable<byte>(0, Everyone, ServerWrite);

        int _hits;            // 서버
        Quaternion _standRot;
        bool _shownFelled;
        int _shownLeft = -1;

        public bool Felled => kind == Kind.Pile || _felledAt.Value > 0f;
        public int Left => _left.Value;

        public override InteractMotion Motion => InteractMotion.Grab;
        public override Vector3 FocusPoint => logVisuals != null ? logVisuals.position + Vector3.up * 0.3f : transform.position + Vector3.up * 0.4f;
        public override bool CanInteract(Interactor who) => base.CanInteract(who) && Felled && _left.Value > 0;

        public override string GetPrompt(Interactor who)
        {
            var inv = who.GetComponent<SurvivorInventory>();
            int have = inv != null ? inv.Wood : 0;
            return have >= SurvivorInventory.MaxWood ? $"통나무 (남은 {Left}) — 더 들 수 없다 ({have}/{SurvivorInventory.MaxWood})" : $"통나무 줍기 (남은 {Left}) · 지닌 장작 {have}/{SurvivorInventory.MaxWood}";
        }

        void Awake()
        {
            if (standing != null) _standRot = standing.localRotation;
        }

        public override void OnNetworkSpawn()
        {
            if (Auth && kind == Kind.Pile && _left.Value == 0) _left.Value = (byte)logs;
            Apply(true);
        }

        void Start()
        {
            if (!Net.IsOnline && kind == Kind.Pile && _left.Value == 0) _left.Value = (byte)logs;
            Apply(true);
        }

        public override void Interact(Interactor who)
        {
            var inv = who.GetComponent<SurvivorInventory>();
            if (inv == null || _left.Value == 0) return;
            int took = inv.ServerAddWood(_left.Value, false);
            if (took <= 0)
            {
                NetFx.ToastTo(who.GetComponent<Survivor>(), $"장작을 더 들 수 없다 ({SurvivorInventory.MaxWood}개) — 모닥불에 넣어라", 2.5f);
                return;
            }
            _left.Value = (byte)(_left.Value - took);
            if (Sfx.Bank != null) PickupSound(who, Sfx.Bank.pickupItem);
        }

        // ---------------- 찍기 ----------------

        // 소유자의 근접 공격이 벽(환경)에 맞았을 때 (WeaponHandler): 그 콜라이더가 나무 줄기면 서버로
        public static bool TryChop(Collider c, Survivor by)
        {
            if (c == null || by == null) return false;
            var w = c.GetComponentInParent<WoodSource>();
            if (w == null || w.kind != Kind.Tree || w.Felled) return false;
            if (Auth) w.ServerChop(by);
            else if (w.IsSpawned) w.ChopRpc(by.NetworkObject);
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void ChopRpc(NetworkObjectReference who)
        {
            if (who.TryGet(out NetworkObject no)) ServerChop(no.GetComponent<Survivor>());
        }

        void ServerChop(Survivor by)
        {
            if (!Auth || Felled || by == null || (by.Position - transform.position).sqrMagnitude > 16f) return;
            _hits++;
            if (_hits < hitsToFell) return;
            _hits = 0;
            _left.Value = (byte)logs;
            _felledAt.Value = Net.Now;
            if (Sfx.Bank != null && Sfx.Bank.bodyFall != null) NetFx.Sound(Sfx.Bank.bodyFall, transform.position + Vector3.up, 1f, 0.55f, 0.6f);
            Noise.Emit(transform.position, 22f, by); // 우지끈 — 근처 좀비가 듣는다
        }

        // 아침: 다시 선다 / 더미는 다시 찬다 (Holdout → Interactable.RestockAll)
        public override void ServerRestock()
        {
            if (!Auth) return;
            _hits = 0;
            if (kind == Kind.Pile) _left.Value = (byte)logs;
            else
            {
                _felledAt.Value = 0f;
                _left.Value = 0;
            }
        }

        // ---------------- 표현 (각 피어) ----------------

        void Update() => Apply(false);

        void Apply(bool snap)
        {
            bool felled = Felled;
            if (standing != null && kind == Kind.Tree)
            {
                float k = felled ? Mathf.Clamp01((Net.Now - _felledAt.Value) / 1.4f) : 0f;
                if (snap && felled) k = 1f;
                k = k * k; // 천천히 기울다 빨라진다
                bool gone = felled && k >= 1f;
                // 밑동을 축으로 fallYaw 쪽으로 90°
                Quaternion fall = Quaternion.AngleAxis(90f * k, Quaternion.Euler(0f, fallYaw - transform.eulerAngles.y, 0f) * Vector3.right);
                standing.localRotation = fall * _standRot;
                if (felled != _shownFelled || snap)
                {
                    // 쓰러지면 줄기 콜라이더를 끈다 (누운 나무가 길을 막지 않게)
                    foreach (Collider col in standing.GetComponentsInChildren<Collider>(true)) col.enabled = !felled;
                }
                if (standing.gameObject.activeSelf == gone) standing.gameObject.SetActive(!gone);
            }
            _shownFelled = felled;
            int left = _left.Value;
            if (logVisuals != null && (left != _shownLeft || snap))
            {
                _shownLeft = left;
                bool show = felled && (kind == Kind.Pile || Net.Now - _felledAt.Value > 1.2f || snap);
                for (int i = 0; i < logVisuals.childCount; i++) logVisuals.GetChild(i).gameObject.SetActive(show && i < left);
            }
            else if (logVisuals != null && kind == Kind.Tree && felled && Net.Now - _felledAt.Value <= 1.6f) _shownLeft = -1; // 쓰러지는 중엔 계속 다시 본다
        }
    }
}
