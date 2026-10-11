using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    public enum ItemType { None, Medkit, Pills }

    // 슬롯 4 구급상자 / 슬롯 5 진통제. 꺼내면 총을 집어넣고, 사용은 홀드 방식.
    //   구급상자: 자기 치료(LMB 홀드) / 앞의 팀원 치료(RMB 홀드), 5초, 이동 불가
    //   진통제:   복용(LMB) / 앞의 팀원에게 전달(RMB)
    // 네트워크: 소지품·꺼낸 아이템·사용 진행은 서버 권한. 소유자는 입력(꺼내기/집어넣기/LMB·RMB 홀드)만 보내고,
    // 서버가 기존 규칙대로 진행해 결과를 복제한다 (진행 바는 시작 시각 + 길이로 각 피어가 계산).
    public class SurvivorItems : NetBehaviour
    {
        public float medkitUseTime = 5f;
        public float pillsUseTime = 0.6f;
        public float giveRange = 2.2f;
        public float pillsTempHealth = 50f;
        public GameObject medkitModel;
        public GameObject pillsModel;

        readonly NetworkVariable<bool> _hasMedkit = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _hasPills = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _equipped = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<NetworkObjectReference> _useTarget = new NetworkVariable<NetworkObjectReference>(default, Everyone, ServerWrite);
        readonly NetworkVariable<float> _useStart = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _useDuration = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        public bool HasMedkit => _hasMedkit.Value;
        public bool HasPills => _hasPills.Value;
        public ItemType Equipped => (ItemType)_equipped.Value;
        public bool IsUsing => UseTarget != null;
        public float UseProgress => IsUsing && _useDuration.Value > 0f ? Mathf.Clamp01((Net.Now - _useStart.Value) / _useDuration.Value) : 0f;
        public SurvivorHealth UseTarget => Auth ? _useTargetLocal : _useTarget.Value.TryGet(out NetworkObject no) && no != null ? no.GetComponent<SurvivorHealth>() : null;
        public bool UsingOnOther => UseTarget != null && UseTarget != _health;

        public event Action Changed;

        WeaponHandler _weapons;
        SurvivorHealth _health;
        SurvivorHealth _useTargetLocal;
        float _useElapsed;
        // 원격 플레이어의 홀드 입력 (서버)
        bool _remoteSelf, _remoteOther, _remoteInput;
        // 소유자가 마지막으로 보낸 입력
        bool _sentSelf, _sentOther;
        ItemType _shownModel = (ItemType)255;

        void Awake()
        {
            _weapons = GetComponent<WeaponHandler>();
            _health = GetComponent<SurvivorHealth>();
            if (_weapons != null) _weapons.WeaponChanged += () => { if (Equipped != ItemType.None) Holster(); };
            RefreshModels();
        }

        public override void OnNetworkSpawn()
        {
            _hasMedkit.OnValueChanged += OnInventoryChanged;
            _hasPills.OnValueChanged += OnInventoryChanged;
            _equipped.OnValueChanged += OnEquippedChanged;
        }

        public override void OnNetworkDespawn()
        {
            _hasMedkit.OnValueChanged -= OnInventoryChanged;
            _hasPills.OnValueChanged -= OnInventoryChanged;
            _equipped.OnValueChanged -= OnEquippedChanged;
        }

        void OnInventoryChanged(bool previous, bool current) => Changed?.Invoke();

        void OnEquippedChanged(byte previous, byte current)
        {
            RefreshModels();
            Changed?.Invoke();
        }

        // ---------------- Server: inventory ----------------

        public bool Give(ItemType type)
        {
            if (!Auth) return false;
            if (type == ItemType.Medkit && !HasMedkit) _hasMedkit.Value = true;
            else if (type == ItemType.Pills && !HasPills) _hasPills.Value = true;
            else return false;
            Changed?.Invoke();
            return true;
        }

        public bool Has(ItemType type) => type == ItemType.Medkit ? HasMedkit : type == ItemType.Pills && HasPills;

        // 모두 버린다 (데스매치 부활). 서버
        public void ServerClear()
        {
            if (!Auth) return;
            CancelUse();
            if (Equipped != ItemType.None) HolsterServer();
            _hasMedkit.Value = false;
            _hasPills.Value = false;
            Changed?.Invoke();
        }

        // ---------------- Input (소유자/봇) ----------------

        public void Equip(ItemType type)
        {
            if (Auth) EquipServer(type);
            else if (Owner && IsSpawned) EquipRpc((byte)type);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void EquipRpc(byte type) => EquipServer((ItemType)type);

        void EquipServer(ItemType type)
        {
            if (!Has(type) || Equipped == type || _health == null || _health.IsIncapacitated || _health.IsDead) return;
            CancelUse();
            _equipped.Value = (byte)type;
            RefreshModels();
            PlaySound(type == ItemType.Medkit ? Sfx.Bank.medkitOpen : Sfx.Bank.pillsRattle);
            Changed?.Invoke();
        }

        // 총으로 돌아간다
        public void Holster()
        {
            if (Auth) HolsterServer();
            else if (Owner && IsSpawned && Equipped != ItemType.None) HolsterRpc();
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void HolsterRpc() => HolsterServer();

        void HolsterServer()
        {
            CancelUse();
            if (Equipped == ItemType.None) return;
            _equipped.Value = (byte)ItemType.None;
            RefreshModels();
            Changed?.Invoke();
        }

        // 컨트롤러가 매 프레임 호출: selfHeld = LMB, otherHeld = RMB.
        // 서버(호스트 플레이어/봇)는 바로 진행, 원격 플레이어는 입력이 바뀔 때만 서버로 보낸다
        public void Tick(bool selfHeld, bool otherHeld, float dt)
        {
            if (Auth)
            {
                TickServer(selfHeld, otherHeld, dt);
                return;
            }
            if (!Owner || !IsSpawned) return;
            if (selfHeld == _sentSelf && otherHeld == _sentOther) return;
            _sentSelf = selfHeld;
            _sentOther = otherHeld;
            UseInputRpc(selfHeld, otherHeld);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void UseInputRpc(bool selfHeld, bool otherHeld)
        {
            _remoteSelf = selfHeld;
            _remoteOther = otherHeld;
            _remoteInput = selfHeld || otherHeld || IsUsing;
        }

        void Update()
        {
            // 서버: 원격 플레이어 입력으로 진행 (호스트 플레이어와 봇은 컨트롤러가 직접 Tick)
            if (Auth && _remoteInput && IsSpawned && !IsOwnedByServer)
            {
                TickServer(_remoteSelf, _remoteOther, Time.deltaTime);
                if (!_remoteSelf && !_remoteOther && !IsUsing) _remoteInput = false;
            }
            if (_shownModel != Equipped) RefreshModels();
        }

        void TickServer(bool selfHeld, bool otherHeld, float dt)
        {
            if (Equipped == ItemType.None || _health == null) return;

            if (_useTargetLocal == null)
            {
                if (selfHeld) BeginUse(_health);
                else if (otherHeld)
                {
                    SurvivorHealth other = FindTeammateInFront();
                    if (other != null)
                    {
                        if (Equipped == ItemType.Pills) GivePillsTo(other);
                        else BeginUse(other);
                    }
                }
                return;
            }

            bool held = _useTargetLocal == _health ? selfHeld : otherHeld;
            bool targetOk = !_useTargetLocal.IsDead && !_useTargetLocal.IsIncapacitated &&
                            (_useTargetLocal == _health || Vector3.Distance(_useTargetLocal.transform.position, transform.position) <= giveRange + 0.5f);
            if (!held || !targetOk || _health.IsIncapacitated)
            {
                CancelUse();
                return;
            }

            _useElapsed += dt;
            if (_useElapsed >= _useDuration.Value) CompleteUse();
        }

        void BeginUse(SurvivorHealth target)
        {
            if (target.IsIncapacitated || target.IsDead) return;
            // 가득 찬 상태에선 구급상자를 쓰지 않는다
            if (Equipped == ItemType.Medkit && target.Current >= target.maxHealth - 0.5f) return;
            _useTargetLocal = target;
            _useTarget.Value = Ref(target);
            _useDuration.Value = Equipped == ItemType.Medkit ? medkitUseTime : pillsUseTime;
            _useStart.Value = Net.Now;
            _useElapsed = 0f;
        }

        static NetworkObjectReference Ref(Component c)
        {
            var no = c != null ? c.GetComponent<NetworkObject>() : null;
            return no != null && no.IsSpawned ? new NetworkObjectReference(no) : default;
        }

        public void CancelUse()
        {
            if (!Auth)
            {
                // 소유자: 입력을 떼는 것과 같다
                if (Owner && IsSpawned && (_sentSelf || _sentOther)) Tick(false, false, 0f);
                return;
            }
            if (_useTargetLocal == null) return;
            _useTargetLocal = null;
            _useTarget.Value = default;
            _useElapsed = 0f;
        }

        void CompleteUse()
        {
            SurvivorHealth target = _useTargetLocal;
            ItemType used = Equipped;
            CancelUse();

            if (used == ItemType.Medkit)
            {
                target.HealWithMedkit();
                _hasMedkit.Value = false;
                PlaySound(Sfx.Bank.medkitDone);
            }
            else if (used == ItemType.Pills)
            {
                target.AddTempHealth(pillsTempHealth);
                _hasPills.Value = false;
                PlaySound(Sfx.Bank.pillsUse);
            }
            HolsterServer();
        }

        void GivePillsTo(SurvivorHealth other)
        {
            var items = other.GetComponent<SurvivorItems>();
            if (items == null || !items.Give(ItemType.Pills)) return;
            _hasPills.Value = false;
            PlaySound(Sfx.Bank.pillsRattle);
            HolsterServer();
        }

        void PlaySound(SoundDef def) => NetFx.SoundAttached(def, this, Vector3.up * 1.2f);

        public SurvivorHealth FindTeammateInFront()
        {
            SurvivorHealth best = null;
            float bestDot = 0.5f;
            foreach (Survivor s in Survivor.All)
            {
                if (s.transform == transform) continue;
                var h = s.GetComponent<SurvivorHealth>();
                if (h == null || h.IsDead || h.IsIncapacitated) continue;
                Vector3 to = s.Position - transform.position;
                float d = to.magnitude;
                if (d > giveRange) continue;
                Vector3 fwd = _weapons != null ? _weapons.AimForward : transform.forward;
                fwd.y = 0f;
                to.y = 0f;
                float dot = Vector3.Dot(fwd.normalized, to.normalized);
                if (dot > bestDot)
                {
                    bestDot = dot;
                    best = h;
                }
            }
            return best;
        }

        void RefreshModels()
        {
            _shownModel = Equipped;
            if (medkitModel != null) medkitModel.SetActive(Equipped == ItemType.Medkit);
            if (pillsModel != null) pillsModel.SetActive(Equipped == ItemType.Pills);
        }
    }
}
