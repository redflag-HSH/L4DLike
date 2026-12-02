using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    public enum ItemType { None, Medkit, Pills, Throwable }

    // 슬롯 3 투척물 / 슬롯 4 구급상자 / 슬롯 5 진통제. 꺼내면 총을 집어넣고, 사용은 홀드 방식.
    //   구급상자: 자기 치료(LMB 홀드) / 앞의 팀원 치료(RMB 홀드), 5초, 이동 불가
    //   진통제:   복용(LMB) / 앞의 팀원에게 전달(RMB)
    //   투척물:   LMB 홀드 = 위로 멀리 / RMB 홀드 = 아래로 가까이 굴리기 — 누르는 동안 팔을 뒤로 젖히고(포물선 미리보기 = PlayerController), 떼면 던진다
    // 네트워크: 소지품·꺼낸 아이템·사용 진행은 서버 권한. 소유자는 입력(꺼내기/집어넣기/LMB·RMB 홀드)만 보내고,
    // 서버가 기존 규칙대로 진행해 결과를 복제한다 (진행 바는 시작 시각 + 길이로 각 피어가 계산).
    //   던지기: 소유자가 손 자리·속도를 계산해 ThrowRpc → 서버가 검사 후 투사체 스폰 (ThrowableProjectile). 팔 젖힘은 소유자 쓰기 값, 휘두름은 서버 시각으로 복제
    public class SurvivorItems : NetBehaviour
    {
        public float medkitUseTime = 5f;
        public float pillsUseTime = 0.6f;
        public float giveRange = 2.2f;
        public float pillsTempHealth = 50f;
        public GameObject medkitModel;
        public GameObject pillsModel;
        [Tooltip("손에 드는 투척물 모델 (번호 = ThrowableType, 조준 피벗 아래)")]
        public GameObject[] throwableModels = new GameObject[Throwables.Count];

        readonly NetworkVariable<bool> _hasMedkit = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _hasPills = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _throwable = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        // 팔을 젖힌 상태 (0 없음, 1 위로, 2 아래로) — 소유자 쓰기
        readonly NetworkVariable<byte> _windup = new NetworkVariable<byte>(0, Everyone, OwnerWrite);
        // 마지막으로 던진 시각·방식 (휘두르는 연출, 서버 시각)
        readonly NetworkVariable<Vector2> _thrown = new NetworkVariable<Vector2>(new Vector2(-10f, 0f), Everyone, ServerWrite);
        readonly NetworkVariable<byte> _equipped = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<NetworkObjectReference> _useTarget = new NetworkVariable<NetworkObjectReference>(default, Everyone, ServerWrite);
        readonly NetworkVariable<float> _useStart = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _useDuration = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        public bool HasMedkit => _hasMedkit.Value;
        public bool HasPills => _hasPills.Value;
        public ThrowableType Throwable => (ThrowableType)_throwable.Value;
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
            _throwable.OnValueChanged += OnThrowableChanged;
            _equipped.OnValueChanged += OnEquippedChanged;
            _windup.OnValueChanged += OnWindupChanged;
        }

        public override void OnNetworkDespawn()
        {
            _hasMedkit.OnValueChanged -= OnInventoryChanged;
            _hasPills.OnValueChanged -= OnInventoryChanged;
            _throwable.OnValueChanged -= OnThrowableChanged;
            _equipped.OnValueChanged -= OnEquippedChanged;
            _windup.OnValueChanged -= OnWindupChanged;
        }

        void OnInventoryChanged(bool previous, bool current) => Changed?.Invoke();
        void OnThrowableChanged(byte previous, byte current) => Changed?.Invoke();

        // 다른 피어: 팔을 젖히면 핀 뽑는 소리 (소유자는 직접 냈다)
        void OnWindupChanged(byte previous, byte current)
        {
            if (Owner || previous != 0 || current == 0) return;
            PlayWindupSound();
        }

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

        // 투척물은 하나만 (이미 들고 있으면 못 줍는다 — 맞바꾸기 없음)
        public bool Give(ThrowableType type)
        {
            if (!Auth || type == ThrowableType.None || Throwable != ThrowableType.None) return false;
            _throwable.Value = (byte)type;
            Changed?.Invoke();
            return true;
        }

        // 개발: 들고 있던 투척물 버리기 (서버)
        public void ServerClearThrowable()
        {
            if (!Auth) return;
            if (Equipped == ItemType.Throwable) HolsterServer();
            _throwable.Value = 0;
        }

        public bool Has(ItemType type) => type switch
        {
            ItemType.Medkit => HasMedkit,
            ItemType.Pills => HasPills,
            ItemType.Throwable => Throwable != ThrowableType.None,
            _ => false,
        };

        // 모두 버린다 (데스매치 부활). 서버
        public void ServerClear()
        {
            if (!Auth) return;
            CancelUse();
            if (Equipped != ItemType.None) HolsterServer();
            _hasMedkit.Value = false;
            _hasPills.Value = false;
            _throwable.Value = 0;
            Changed?.Invoke();
        }

        // ---------------- 가방 인벤토리와 주고받기 (서버, SurvivorInventory) ----------------

        // 그 단축키 칸에 든 아이템 코드 (ItemCatalog, 0 = 비어 있음)
        public byte SlotCode(ItemType type) => type switch
        {
            ItemType.Medkit => HasMedkit ? ItemCatalog.Medkit : ItemCatalog.None,
            ItemType.Pills => HasPills ? ItemCatalog.Pills : ItemCatalog.None,
            ItemType.Throwable => ItemCatalog.Code(ItemType.Throwable, Throwable),
            _ => ItemCatalog.None,
        };

        // 칸이 비어 있으면 넣는다
        public bool ServerPut(byte code)
        {
            ItemType t = ItemCatalog.TypeOf(code);
            return t == ItemType.Throwable ? Give(ItemCatalog.ThrowableOf(code)) : t != ItemType.None && Give(t);
        }

        // 칸에서 뺀다 (쓰는 중이면 못 뺌, 손에 들고 있으면 총으로 돌아감)
        public bool ServerRemove(ItemType type)
        {
            if (!Auth || !Has(type) || (IsUsing && Equipped == type)) return false;
            if (Equipped == type) HolsterServer();
            if (type == ItemType.Medkit) _hasMedkit.Value = false;
            else if (type == ItemType.Pills) _hasPills.Value = false;
            else _throwable.Value = 0;
            Changed?.Invoke();
            return true;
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
            PlaySound(type == ItemType.Medkit ? Sfx.Bank.medkitOpen : type == ItemType.Pills ? Sfx.Bank.pillsRattle : Sfx.Bank.pickupItem);
            Changed?.Invoke();
        }

        // 총으로 돌아간다
        public void Holster()
        {
            CancelWindup();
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
            if (Auth && _holsterAt > 0f && Time.time >= _holsterAt)
            {
                _holsterAt = -1f;
                if (Equipped == ItemType.Throwable) HolsterServer();
            }
            if (_shownModel != Equipped || _shownThrowable != Throwable || _shownHidden != ThrownHidden) RefreshModels();
            PoseThrowable();
        }

        void TickServer(bool selfHeld, bool otherHeld, float dt)
        {
            if (Equipped == ItemType.None || Equipped == ItemType.Throwable || _health == null) return;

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
            _shownThrowable = Throwable;
            _shownHidden = ThrownHidden;
            if (medkitModel != null) medkitModel.SetActive(Equipped == ItemType.Medkit);
            if (pillsModel != null) pillsModel.SetActive(Equipped == ItemType.Pills);
            int shown = Equipped == ItemType.Throwable && !_shownHidden ? (int)Throwable : -1;
            if (throwableModels != null)
                for (int i = 0; i < throwableModels.Length; i++)
                    if (throwableModels[i] != null) throwableModels[i].SetActive(i == shown);
        }

        // ---------------- 투척물 ----------------

        ThrowableType _shownThrowable = (ThrowableType)255;
        bool _shownHidden;
        float _holsterAt = -1f;
        // 소유자: 젖힘 시작 시각, 미리 재생하는 휘두름 (서버 값이 오기 전)
        byte _localWind;
        float _windStart, _localThrowAt = -10f;
        byte _localThrowKind;

        public const float SwingTime = 0.38f;   // 휘두름 전체
        public const float ReleaseTime = 0.09f; // 손을 떠나는 순간

        // 팔을 젖힌 상태 (소유자는 로컬 값)
        public byte Windup => Owner ? _localWind : _windup.Value;
        // 던진 지 (초) · 방식 (1 위로, 2 아래로). 소유자는 미리 재생한 값이 더 최신이면 그것
        float ThrowAge(out byte kind)
        {
            Vector2 t = _thrown.Value;
            float at = t.x;
            kind = (byte)t.y;
            if (Owner && _localThrowAt > at)
            {
                at = _localThrowAt;
                kind = _localThrowKind;
            }
            return Net.Now - at;
        }

        // 손을 떠났으면 모델을 숨긴다 (휘두름 끝까지 손은 앞으로)
        bool ThrownHidden => ThrowAge(out _) is float a && a >= ReleaseTime && a < SwingTime + 0.4f;

        // 투척물 손 자리 (조준 피벗 기준) + 젖힘 정도 0~1 (SurvivorModel 이 오른손을 이 모델에 붙인다)
        public bool ThrowableHand(out Vector3 local, out float wind)
        {
            local = default;
            wind = 0f;
            if (Equipped != ItemType.Throwable) return false;
            Vector3 hold = new Vector3(0.0f, -0.1f, 0.3f);
            float age = ThrowAge(out byte kind);
            if (age >= 0f && age < SwingTime + 0.25f && kind != 0)
            {
                bool over = kind == 1;
                Vector3 back = over ? WindOver : WindUnder, rel = over ? ReleaseOver : ReleaseUnder, follow = over ? FollowOver : FollowUnder;
                if (age < ReleaseTime) local = Vector3.Lerp(back, rel, Smooth(age / ReleaseTime));
                else if (age < SwingTime) local = Vector3.Lerp(rel, follow, Smooth((age - ReleaseTime) / (SwingTime - ReleaseTime)));
                else local = Vector3.Lerp(follow, hold, Smooth((age - SwingTime) / 0.25f));
                wind = age < ReleaseTime ? 1f - age / ReleaseTime : 0f;
                return true;
            }
            byte w = Windup;
            float k = w != 0 ? Smooth(Mathf.Clamp01((Owner ? Time.time - _windStart : 1f) / 0.22f)) : 0f;
            _windShown = Mathf.MoveTowards(_windShown, k, Time.deltaTime * 6f);
            if (w != 0) _windKind = w;
            local = Vector3.Lerp(hold, _windKind == 2 ? WindUnder : WindOver, w != 0 ? k : _windShown);
            wind = w != 0 ? k : _windShown;
            return true;
        }

        float _windShown;
        byte _windKind = 1;

        static readonly Vector3 WindOver = new Vector3(0.1f, 0.22f, -0.14f);
        static readonly Vector3 ReleaseOver = new Vector3(-0.02f, 0.18f, 0.42f);
        static readonly Vector3 FollowOver = new Vector3(-0.2f, -0.22f, 0.36f);
        static readonly Vector3 WindUnder = new Vector3(0.08f, -0.45f, -0.12f);
        static readonly Vector3 ReleaseUnder = new Vector3(0.0f, -0.24f, 0.42f);
        static readonly Vector3 FollowUnder = new Vector3(-0.06f, 0.02f, 0.46f);

        static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3f - 2f * t);
        }

        // 손 모델을 손 자리로 (각 피어)
        void PoseThrowable()
        {
            if (Equipped != ItemType.Throwable || throwableModels == null) return;
            int i = (int)Throwable;
            if (i <= 0 || i >= throwableModels.Length || throwableModels[i] == null) return;
            if (ThrowableHand(out Vector3 local, out float wind))
            {
                Transform m = throwableModels[i].transform;
                m.localPosition = local;
                m.localRotation = Quaternion.Euler(-60f * wind, 0f, 0f);
            }
        }

        // 소유자: 매 프레임 (PlayerController). over/under = LMB/RMB 홀드. 떼면 던진다 (aimRotation = 카메라 시선)
        public void TickThrow(bool overHeld, bool underHeld, Quaternion aimRotation, Vector3 carry)
        {
            if (Equipped != ItemType.Throwable || Throwable == ThrowableType.None) return;
            if (ThrowAge(out _) < SwingTime) return; // 휘두르는 중
            if (_localWind == 0)
            {
                byte w = overHeld ? (byte)1 : underHeld ? (byte)2 : (byte)0;
                if (w == 0) return;
                SetWindup(w);
                PlayWindupSound();
                return;
            }
            bool held = _localWind == 1 ? overHeld : underHeld;
            if (held) return;
            // 뗐다 → 던진다
            byte kind = _localWind;
            SetWindup(0);
            if (!PredictLaunch(kind, aimRotation, carry, out Vector3 origin, out Vector3 velocity)) return;
            _localThrowAt = Net.Now;
            _localThrowKind = kind;
            if (Auth) ThrowServer((byte)Throwable, origin, velocity, kind);
            else if (IsSpawned) ThrowRpc((byte)Throwable, origin, velocity, kind);
        }

        // 던지기 취소 (꺼내기 바꿈·다운 등)
        public void CancelWindup()
        {
            if (_localWind != 0) SetWindup(0);
        }

        void SetWindup(byte w)
        {
            _localWind = w;
            _windStart = Time.time;
            if (IsSpawned && IsOwner) _windup.Value = w;
        }

        void PlayWindupSound()
        {
            SoundBank b = Sfx.Bank;
            if (b == null) return;
            ThrowableType t = Throwable;
            SoundDef def = t == ThrowableType.Molotov ? b.lighterFlick : t == ThrowableType.Bile ? null : b.grenadePin;
            if (def != null) Sfx.PlayAttached(def, transform, Vector3.up * 1.4f, 1f, 1f, 0f, Owner);
        }

        // 던질 자리·속도 (소유자 — 포물선 미리보기도 같은 값)
        public bool PredictLaunch(byte kind, Quaternion aimRotation, Vector3 carry, out Vector3 origin, out Vector3 velocity)
        {
            origin = velocity = default;
            if (_weapons == null || _weapons.aimPivot == null) return false;
            Transform pivot = _weapons.aimPivot;
            bool over = kind != 2;
            origin = pivot.TransformPoint(over ? ReleaseOver : ReleaseUnder);
            // 손이 벽 너머에 있으면 벽 앞에서
            Vector3 chest = transform.position + Vector3.up * 1.35f;
            if (Physics.Linecast(chest, origin, out RaycastHit block, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                origin = block.point - (origin - chest).normalized * 0.12f;
            Vector3 fwd = aimRotation * Vector3.forward;
            Vector3 right = aimRotation * Vector3.right;
            Vector3 dir = Quaternion.AngleAxis(-(over ? Throwables.OverhandLift : Throwables.UnderhandLift), right) * fwd;
            carry.y = 0f;
            velocity = dir * (over ? Throwables.OverhandSpeed : Throwables.UnderhandSpeed) + carry * 0.5f;
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void ThrowRpc(byte type, Vector3 origin, Vector3 velocity, byte kind) => ThrowServer(type, origin, velocity, kind);

        void ThrowServer(byte type, Vector3 origin, Vector3 velocity, byte kind)
        {
            if (_health == null || _health.IsDead || _health.IsIncapacitated) return;
            if (Equipped != ItemType.Throwable || _throwable.Value != type || type == 0) return;
            // 검사: 손은 몸 근처, 속도는 던질 수 있는 만큼 (협동 게임이라 느슨하게)
            Vector3 chest = transform.position + Vector3.up * 1.35f;
            if ((origin - chest).sqrMagnitude > 2.5f * 2.5f) origin = chest + transform.forward * 0.4f;
            float max = Throwables.OverhandSpeed * 1.2f + 6f;
            if (velocity.sqrMagnitude > max * max) velocity = velocity.normalized * max;
            ThrowableProjectile.Launch((ThrowableType)type, origin, velocity, GetComponent<Survivor>());
            _throwable.Value = 0;
            _thrown.Value = new Vector2(Net.Now, kind);
            _holsterAt = Time.time + SwingTime + 0.1f;
            Changed?.Invoke();
        }

        // 개발: 지금 투척물 상태 (DevTools)
        public string DescribeThrow() =>
            $"throwable={Throwable} equipped={Equipped} wind={Windup} age={ThrowAge(out byte k):F2} kind={k} hidden={ThrownHidden}";
    }
}
