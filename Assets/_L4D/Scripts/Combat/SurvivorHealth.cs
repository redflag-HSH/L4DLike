using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // L4D 생존자 체력: 영구 HP + 임시 HP(진통제/소생), 다운(incap) → 소생, 3번째 다운은 사망, 흑백 상태.
    // 서버 권한: 모든 변경은 서버에서, 상태는 NetworkVariable 로 복제된다.
    //   임시 HP/다운 체력처럼 시간에 따라 줄어드는 값은 "값 + 서버 시각"으로 보내 각 피어가 같은 식으로 계산한다 (매 프레임 전송 없음).
    //   이벤트(피격/다운/소생/사망)는 서버에서 바로, 클라이언트에서는 RPC·상태 변화로 같은 이벤트를 다시 올린다 → 목소리/HUD/음악이 그대로 동작
    public class SurvivorHealth : Health
    {
        [Header("Temp Health")]
        [Tooltip("임시 HP 감소 속도 (초당)")]
        public float tempDecayRate = 0.27f;

        [Header("Incapacitation")]
        public float maxIncapHealth = 300f;
        [Tooltip("다운 중 출혈 (초당)")]
        public float incapBleedRate = 3f;
        [Tooltip("이 횟수만큼 다운된 뒤 다시 쓰러지면 사망 (흑백 상태)")]
        public int maxIncaps = 2;
        public float reviveTempHealth = 30f;

        [Header("Modifiers")]
        [Range(0f, 1f)] public float friendlyFireScale = 0.1f;
        public float limpThreshold = 40f;
        [Range(0.3f, 1f)] public float limpSpeed = 0.7f;
        [Tooltip("피격 시 잠깐 둔화")]
        [Range(0.3f, 1f)] public float hitSlow = 0.8f;
        public float hitSlowTime = 0.35f;

        const byte FlagIncap = 1, FlagDead = 2;

        readonly NetworkVariable<float> _temp = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _tempStamp = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _incap = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _incapStamp = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _flags = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _incapCount = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<float> _biledUntil = new NetworkVariable<float>(-1f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _revive = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<NetworkObjectReference> _pinnedBy = new NetworkVariable<NetworkObjectReference>(default, Everyone, ServerWrite);
        readonly NetworkVariable<NetworkObjectReference> _draggedBy = new NetworkVariable<NetworkObjectReference>(default, Everyone, ServerWrite);

        public float TempHealth
        {
            get
            {
                if (IsIncapacitated || IsDead) return 0f;
                return Mathf.Max(0f, _temp.Value - tempDecayRate * Mathf.Max(0f, Net.Now - _tempStamp.Value));
            }
        }
        public float Total => Current + TempHealth;
        public bool IsIncapacitated => (_flags.Value & FlagIncap) != 0;
        public float IncapHealth => IsIncapacitated ? Mathf.Max(0f, _incap.Value - BleedRate * Mathf.Max(0f, Net.Now - _incapStamp.Value)) : 0f;
        // 다운 체력 최대·초당 출혈: PVP 다운(팀 라운드전)이면 그 모드 값, 아니면 L4D 값
        bool PvpDown => GameRules.Pvp && GameRules.PvpDowns;
        public float MaxIncapHealth => PvpDown ? GameRules.PvpDownHealth : maxIncapHealth;
        float BleedRate => PvpDown ? GameRules.PvpDownBleed : incapBleedRate;
        public int IncapCount => _incapCount.Value;
        public bool IsBlackAndWhite => IncapCount >= maxIncaps;
        public bool IsDead => (_flags.Value & FlagDead) != 0;
        // 이 피어에서 마지막으로 피격 이벤트를 받은 시각 (피격 둔화)
        public float LastDamageTime { get; private set; } = -99f;

        // 소생 받는 중 (HUD 표시용, ReviveTarget 이 서버에서 설정)
        public float BeingRevivedProgress
        {
            get => _revive.Value;
            set
            {
                if (!Auth) return;
                if (value == 0f ? _revive.Value != 0f : Mathf.Abs(_revive.Value - value) > 0.004f) _revive.Value = value;
            }
        }

        // 끌면서 소생해 주는 팀원 (끌려가는 동안 스스로 몸을 돌리지 않는다). 서버에서 설정
        Survivor _draggedByLocal;
        Survivor _self;
        public Survivor DraggedBy
        {
            get => Auth ? _draggedByLocal : Resolve<Survivor>(_draggedBy.Value);
            set
            {
                if (!Auth) return;
                _draggedByLocal = value;
                _draggedBy.Value = Ref(value);
            }
        }

        // 특수 감염자에게 제압됨 (헌터/스모커). 팀원이 풀어줘야 한다. 서버에서 설정
        SpecialInfected _pinnedByLocal;
        public SpecialInfected PinnedBy
        {
            get => Auth ? _pinnedByLocal : Resolve<SpecialInfected>(_pinnedBy.Value);
            set
            {
                if (!Auth) return;
                _pinnedByLocal = value;
                _pinnedBy.Value = Ref(value);
            }
        }
        public bool IsPinned => PinnedBy != null;

        // 부머 담즙: 시야 방해 + 좀비 집중 공격
        public bool IsBiled => Net.Now < _biledUntil.Value;

        public void ApplyBile(float duration)
        {
            if (!Auth || IsDead) return;
            _biledUntil.Value = Mathf.Max(_biledUntil.Value, Net.Now + duration);
        }

        public override bool IsAlive => !IsDead;

        public event Action Incapacitated;
        public event Action Revived;
        public event Action Healed;
        // 서버: 사망 순간 (막타 정보 포함 — PVP 처치 기록·처치 피드)
        public static event Action<SurvivorHealth, DamageInfo> ServerKilled;
        // 서버: 다운된 순간 (PVP 다운 처치 피드)
        public static event Action<SurvivorHealth, DamageInfo> ServerDowned;
        // 서버: 이번에 다운시킨 쪽 (출혈사하면 그 적에게 처치 — 소생·초기화하면 지움)
        [System.NonSerialized] public GameObject DownedBy;
        // 서버: 이 시각까지 다른 생존자의 공격을 받지 않는다 (데스매치 부활 직후 보호)
        [System.NonSerialized] public float ProtectedUntil = -1f;

        SurvivorMotor _motor;
        SurvivorInventory _inventory;
        byte _seenFlags;

        protected override void Awake()
        {
            base.Awake();
            team = Team.Survivor;
            _motor = GetComponent<SurvivorMotor>();
            _inventory = GetComponent<SurvivorInventory>();
        }

        // 스모커 혀에 끌려가는 중 (벨트가 있으면 권총을 쓸 수 있는 특수 상태)
        public bool IsBeingPulled => PinnedBy is Smoker s && s.IsPulling;

        public override void OnNetworkSpawn()
        {
            _seenFlags = _flags.Value;
            _flags.OnValueChanged += OnFlagsChanged;
        }

        public override void OnNetworkDespawn() => _flags.OnValueChanged -= OnFlagsChanged;

        static NetworkObjectReference Ref(Component c)
        {
            if (c == null) return default;
            var no = c.GetComponent<NetworkObject>();
            return no != null && no.IsSpawned ? new NetworkObjectReference(no) : default;
        }

        static T Resolve<T>(NetworkObjectReference r) where T : Component =>
            r.TryGet(out NetworkObject no) && no != null ? no.GetComponent<T>() : null;

        // ---------------- Server: damage ----------------

        public override void TakeDamage(in DamageInfo info)
        {
            if (!Auth || IsDead || info.amount <= 0f || GameRules.SafeZone) return;
            float amount = info.amount;
            // 생존자끼리: 협동 = 아군 사격 10%, PVP = 적 (휴전·부활 보호 중엔 0, 팀전 같은 팀은 PvpFriendlyFire)
            if (info.attackerTeam == Team.Survivor && info.attacker != gameObject)
            {
                if (!GameRules.Pvp) amount *= friendlyFireScale;
                else if (GameRules.Truce || Net.Now < ProtectedUntil) amount = 0f;
                else amount *= SameTeam(info.attacker) ? GameRules.PvpFriendlyFire : GameRules.PvpDamageScale;
            }
            if (amount <= 0f) return;

            var applied = info;
            applied.amount = amount;
            if (IsIncapacitated)
            {
                SetIncap(IncapHealth - amount);
                Notify(info);
                if (IncapHealth <= 0f) Kill(applied);
                return;
            }

            // 방탄복 방어막 → 임시 HP → 영구 HP 순서로 깎는다 (환경 피해 Zone — 모닥불 추위 — 는 방어막을 무시)
            if (_inventory != null && info.type != DamageType.Zone) amount = _inventory.Absorb(amount);
            if (amount <= 0f)
            {
                Notify(info);
                return;
            }
            float temp = TempHealth;
            float fromTemp = Mathf.Min(temp, amount);
            SetTemp(temp - fromTemp);
            Current = Mathf.Max(0f, Current - (amount - fromTemp));
            Notify(info);

            if (Current <= 0f && TempHealth <= 0f)
            {
                // PVP 는 다운 없이 바로 탈락 (살려 줄 팀원이 없다) — 팀 라운드전은 다운 (PvpDowns)
                if (IncapCount >= maxIncaps || GameRules.Pvp && !GameRules.PvpDowns) Kill(applied);
                else Incapacitate(applied);
            }
        }

        // PVP 팀전에서 같은 팀 생존자인가
        bool SameTeam(GameObject attacker)
        {
            if (!GameRules.Teams || attacker == null) return false;
            var a = attacker.GetComponent<Survivor>();
            var me = GetComponent<Survivor>();
            return a != null && me != null && !GameRules.Enemies(a, me);
        }

        // 서버: 이벤트 + 클라이언트 전달 (원래 피해량 기준으로 보내 SurvivorAudio 가 같은 계산을 한다)
        void Notify(in DamageInfo raw)
        {
            LastDamageTime = Time.time;
            RaiseDamaged(raw);
            if (IsSpawned && Net.IsOnline)
                DamagedRpc(raw.amount, raw.point, raw.direction, Net.IdOf(raw.attacker != null ? raw.attacker.transform : null), (byte)raw.attackerTeam, (byte)raw.type);
        }

        [Rpc(SendTo.NotServer)]
        void DamagedRpc(float amount, Vector3 point, Vector3 direction, ulong attacker, byte attackerTeam, byte type)
        {
            LastDamageTime = Time.time;
            NetworkObject a = Net.Find(attacker);
            RaiseDamaged(new DamageInfo
            {
                amount = amount, point = point, direction = direction, attacker = a != null ? a.gameObject : null,
                attackerTeam = (Team)attackerTeam, type = (DamageType)type,
            });
        }

        void SetTemp(float value)
        {
            _temp.Value = Mathf.Max(0f, value);
            _tempStamp.Value = Net.Now;
        }

        void SetIncap(float value)
        {
            _incap.Value = Mathf.Max(0f, value);
            _incapStamp.Value = Net.Now;
        }

        void SetFlags(bool incap, bool dead)
        {
            byte f = (byte)((incap ? FlagIncap : 0) | (dead ? FlagDead : 0));
            if (_flags.Value == f) return;
            byte old = _flags.Value;
            _flags.Value = f;
            RaiseFlagEvents(old, f);
        }

        void Incapacitate(in DamageInfo info)
        {
            SetIncap(MaxIncapHealth);
            _incapCount.Value = (byte)Mathf.Min(255, IncapCount + 1);
            Current = 0f;
            SetTemp(0f);
            DownedBy = info.attacker;
            SetFlags(true, false);
            ServerDowned?.Invoke(this, info);
        }

        void Kill(in DamageInfo info)
        {
            if (PinnedBy != null) PinnedBy.ReleasePin();
            Current = 0f;
            SetTemp(0f);
            SetIncap(0f);
            BeingRevivedProgress = 0f;
            SetFlags(false, true);
            ServerKilled?.Invoke(this, info);
        }

        public void Revive()
        {
            if (!Auth || !IsIncapacitated || IsDead) return;
            BeingRevivedProgress = 0f;
            DownedBy = null;
            Current = 1f;
            SetTemp(reviveTempHealth - 1f);
            SetFlags(false, false);
        }

        // 구급상자: 잃은 체력의 80% 회복, 임시 HP 제거, 흑백 해제
        public void HealWithMedkit()
        {
            if (!Auth || IsDead || IsIncapacitated) return;
            Current = Mathf.Min(maxHealth, Current + (maxHealth - Current) * 0.8f);
            SetTemp(0f);
            _incapCount.Value = 0;
            Healed?.Invoke();
        }

        // 이전 챕터에서 이어받은 상태 (Campaign.ApplyTo, 서버에서 스폰 직전)
        public void ApplyCarriedState(float health, float temp, int incapCount)
        {
            if (!Auth) return;
            Current = Mathf.Clamp(health, 1f, maxHealth);
            SetTemp(Mathf.Clamp(temp, 0f, maxHealth - Current));
            _incapCount.Value = (byte)Mathf.Clamp(incapCount, 0, maxIncaps);
            SetFlags(false, false);
        }

        public void AddTempHealth(float amount)
        {
            if (!Auth || IsDead || IsIncapacitated) return;
            SetTemp(Mathf.Min(TempHealth + amount, maxHealth - Current));
            Healed?.Invoke();
        }

        public override void ResetHealth()
        {
            if (!Auth) return;
            base.ResetHealth();
            SetTemp(0f);
            _incapCount.Value = 0;
            DownedBy = null;
            SetFlags(false, false);
        }

        // 서버, 스폰 전: 이번 라운드는 쉬는 생존자 (PVP 라운드전 도중에 들어온 사람) — 사망 상태로 스폰해 관전,
        // 다음 라운드에 ResetHealth 로 살아난다. 사망 이벤트·목소리·처치 기록 없음 (스폰 메시지의 초기값이라 클라이언트도 조용함)
        public void ServerSitOut()
        {
            if (!Auth) return;
            Current = 0f;
            SetTemp(0f);
            SetIncap(0f);
            _flags.Value = FlagDead;
            _seenFlags = FlagDead;
        }

        // ---------------- Events from state ----------------

        void OnFlagsChanged(byte previous, byte current)
        {
            if (IsServer) return; // 서버는 SetFlags 에서 이미 올렸다
            RaiseFlagEvents(_seenFlags, current);
        }

        void RaiseFlagEvents(byte old, byte now)
        {
            _seenFlags = now;
            bool wasIncap = (old & FlagIncap) != 0, isIncap = (now & FlagIncap) != 0;
            bool wasDead = (old & FlagDead) != 0, isDead = (now & FlagDead) != 0;
            if (!wasDead && isDead) RaiseDied(new DamageInfo { type = DamageType.Bleed, attackerTeam = Team.Neutral });
            else if (!wasIncap && isIncap) Incapacitated?.Invoke();
            else if (wasIncap && !isIncap && !isDead) Revived?.Invoke();
        }

        void Update()
        {
            if (IsDead) return;

            // 다운 중 출혈사 (서버)
            if (Auth && IsIncapacitated && IncapHealth <= 0f)
                Kill(new DamageInfo { type = DamageType.Bleed, attacker = gameObject, attackerTeam = Team.Neutral });

            // 이동 배율/입력 잠금/누운 자세: 복제된 상태로 모든 피어가 같은 값을 계산 (실제로 쓰는 건 소유자)
            if (_motor != null)
            {
                float speed = Total < limpThreshold ? limpSpeed : 1f;
                if (Time.time - LastDamageTime < hitSlowTime) speed *= hitSlow;
                // 모드 배율 (모닥불: 추위·든 장작)
                if (GameRules.MoveScale != null)
                {
                    if (_self == null) _self = GetComponent<Survivor>();
                    speed *= GameRules.MoveScale(_self);
                }
                _motor.SpeedMultiplier = speed;
                _motor.InputLocked = IsIncapacitated || IsPinned;
                SpecialInfected pinner = PinnedBy;
                _motor.Prone = IsIncapacitated || (pinner != null && pinner.Type == SpecialType.Hunter);
            }
        }
    }
}
