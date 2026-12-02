using System;
using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 생존자 무기 처리 (플레이어/봇 공용).
    //
    // Drag 관성: 총구(aimPivot)는 조준점(AimPoint)을 즉시 보지 않고 SmoothDampAngle 로 따라간다.
    // 반동은 총구 각도에 직접 더해지고 같은 드래그로 다시 조준점으로 끌려온다. 탄은 총구 방향으로 나간다.
    // 팔 스테미나 (2026-10-10): 조준점을 빠르고 크게 움직일수록 줄고 쉬면 찬다. 관성(SmoothTime)이 줄어든 만큼 정비례로 강해진다 (가득 = 무기 값 ×0.7, 0 = ×2 — 같은 날 강화, 처음엔 ×0.5~×1).
    //   저격소총(WeaponData.steadyWhenStill)은 가만히 있으면 흔들림·조준 관성이 없고(조준점이 움직인 만큼 총구도 바로, 반동은 그대로 끌려 돌아옴),
    //   대신 조준 중 스테미나가 줄며 0 이 되면 흔들림·관성이 다시 생긴다 (armExhaustRecover 까지 회복해야 다시 고정). 소유자 로컬 (복제 안 함)
    // 컨트롤러(PlayerController/봇)는 매 프레임 입력 필드를 채우고, 실제 처리는 카메라 이후 LateUpdate 에서 한다.
    //
    // 네트워크 (소유자 = 그 플레이어의 클라이언트, 봇이면 서버):
    //   소유자가 조준/사격/재장전/교체를 즉시 처리하고(지연 없는 손맛), 총구 각도와 무기 상태를 NetworkVariable 로 보낸다.
    //   사격은 로컬 히트스캔 → ShotRpc 로 결과(착탄점·대상·피해)를 보내고, 서버가 피해를 적용, 다른 피어는 섬광/트레이서/착탄/총성을 재현한다.
    //   무기 지급·탄약 보충은 서버가 결정해 소유자에게 RPC 로 요청한다.
    [DefaultExecutionOrder(100)]
    public partial class WeaponHandler : NetBehaviour
    {
        [Header("Rig")]
        public Transform aimPivot;
        public Transform ownerRoot;
        [Tooltip("플레이어: 크로스헤어 조준점을 여기서 가져온다 (로컬 플레이어에 런타임 연결). 봇은 비워두고 AimPoint 를 직접 설정")]
        public ThirdPersonCamera aimCamera;
        public Team team = Team.Survivor;

        [Header("Drag Modifiers")]
        [Tooltip("조준(RMB) 중 SmoothTime 배율")]
        public float aimDragMultiplier = 0.7f;
        [Tooltip("최고 속도로 달릴 때 SmoothTime 에 더해지는 비율")]
        public float moveDragMultiplier = 0.6f;
        public float crouchDragMultiplier = 0.85f;
        public float airDragMultiplier = 1.4f;
        public float swayFrequency = 0.55f;
        [Tooltip("스프린트/교체 중 총구를 내리는 각도")]
        public float loweredPitch = 40f;

        [Header("Move Bob (이동 시 조준점 흔들림)")]
        [Tooltip("최고 속도로 달릴 때 상하 흔들림 (도)")]
        public float bobPitch = 1.4f;
        [Tooltip("최고 속도로 달릴 때 좌우 흔들림 (도)")]
        public float bobYaw = 1.0f;
        [Tooltip("좌우 흔들림 주기 (Hz, 최고 속도 기준). 상하는 2배 빠르게 → 8자 궤적")]
        public float bobFrequency = 1.1f;
        [Range(0f, 1f)] public float aimBobMultiplier = 0.5f;
        [Range(0f, 1f)] public float crouchBobMultiplier = 0.6f;

        [Header("Arm Stamina (팔 스테미나)")]
        [Tooltip("스테미나가 가득일 때 관성(SmoothTime) 배율 — 줄어든 만큼 정비례로 armInertiaMax 까지")]
        [Range(0f, 1f)] public float armInertiaMin = 0.7f;
        [Tooltip("스테미나가 0 일 때 관성 배율 (1 = 무기 값 그대로, 2 = 두 배 무겁게)")]
        public float armInertiaMax = 2f;
        [Tooltip("이 속도(도/초) 아래의 조준 움직임은 소모 없음 (미세 조정)")]
        public float armFreeSpeed = 40f;
        [Tooltip("조준점이 움직인 1도당 소모 (1 = 전부). 실제 = 이 값 × (1 + 속도/armDrainSpeedRef) — 빠를수록 1도당 더 든다")]
        public float armDrainPerDegree = 0.0004f;
        [Tooltip("소모 속도 배율의 기준 속도 (도/초)")]
        public float armDrainSpeedRef = 300f;
        [Tooltip("회복 (초당, 1 = 전부)")]
        public float armRegenRate = 0.35f;
        [Tooltip("소모가 멈추고 회복이 시작되기까지 (초)")]
        public float armRegenDelay = 0.6f;
        [Tooltip("저격소총: 스테미나가 0 이 된 뒤 이만큼 회복해야 다시 흔들림·관성 없이 고정된다")]
        [Range(0f, 1f)] public float armExhaustRecover = 0.3f;
        [Tooltip("저격소총: 이 이동 속도(달리기 대비 비율) 아래면 가만히 있는 것")]
        public float stillSpeed01 = 0.1f;

        [Header("Shove")]
        public float shoveRange = 2.0f;
        public float shoveAngle = 70f;
        public float shoveCooldown = 0.6f;
        public float shoveDamage = 4f;
        [Tooltip("연속 밀치기 이 횟수 이후 피로 쿨다운")]
        public int shoveFatigueCount = 4;
        public float shoveFatigueCooldown = 1.2f;

        [Header("Network")]
        [Tooltip("원격 피어에서 복제된 총구 각도를 따라가는 속도")]
        public float remoteAimSharpness = 22f;

        // --- 컨트롤러 입력 (매 프레임 설정) ---
        [NonSerialized] public Vector3 AimPoint;
        [NonSerialized] public bool TriggerHeld;
        [NonSerialized] public bool TriggerPressed;
        [NonSerialized] public bool IsAiming;
        [NonSerialized] public bool Lowered;
        [NonSerialized] public float MoveSpeed01;
        [NonSerialized] public bool Crouching;
        [NonSerialized] public bool Airborne;
        [NonSerialized] public float AimBlend; // 카메라가 없을 때 조준 블렌드

        public event Action Fired;
        public event Action Shoved;
        public event Action<bool, bool> HitConfirmed; // (headshot, killed)
        public event Action WeaponChanged;

        readonly NetworkVariable<AimNet> _aimNet = new NetworkVariable<AimNet>(default, Everyone, OwnerWrite);
        readonly NetworkVariable<LoadoutNet> _loadout = new NetworkVariable<LoadoutNet>(LoadoutNet.Empty, Everyone, OwnerWrite);

        readonly WeaponInstance[] _slots = new WeaponInstance[2];
        int _current = -1, _previous = -1;
        WeaponModel _model;
        Survivor _survivor;
        SurvivorItems _items;
        Interactor _interactor;
        SurvivorMotor _motor;

        float _aimYaw, _aimPitch, _yawVelocity, _pitchVelocity;
        float _bloom;
        float _nextFireTime;
        bool _reloading, _reloadTac;
        float _reloadStart, _reloadEnd;
        float _drawEnd;
        float _lowered, _loweredVelocity;
        float _bobPhase, _bobAmount;
        float _armStamina = 1f, _armDrainAt = -9f, _armDrainRate, _steady;
        float _armLastYaw, _armLastPitch, _steadyLastYaw, _steadyLastPitch;
        bool _armExhausted, _armInit, _steadyInit;
        float _nextShoveTime, _shoveChainReset, _shoveAnim;
        int _shoveChain;
        bool _reloadMidPlayed;

        // 근접무기
        public const float MeleeNoiseRadius = 6f;
        float _swingStart = -9f, _hitAt = -1f;
        bool _swingLeft;
        WeaponData _stowedMelee; // 다운 중 권총으로 바꿔 둔 근접무기 (일어서면 되돌림)
        SurvivorHealth _health;
        SurvivorInventory _inventory;
        bool _stunArmed;          // 특수 스턴 중 권총을 꺼내 둠 (벨트)
        int _stunPrevSlot = -1;   // 그 전에 들고 있던 슬롯 (풀리면 되돌림)

        // 원격 표현
        float _remoteYaw, _remotePitch;
        bool _remoteAimInit;
        LoadoutNet _seenLoadout = LoadoutNet.Empty;
        float _remoteMidAt = -1f, _remoteChargeAt = -1f, _remotePullAt = -1f;
        bool _reloadChargePlayed, _reloadPullPlayed;

        // 장전 손잡이 당김이 있는 총 (GunReloadRig + WeaponArmPose.charge): 장전 끝 소리는 손잡이를 놓는 순간
        static bool HasCharge(WeaponData d, bool tac) => d != null && d.arms != null && d.arms.HasChargeFor(tac) && d.modelPrefab != null &&
                                                         d.modelPrefab.TryGetComponent(out WeaponModel m) && m.reloadRig != null;

        // 재장전 길이 / 탄창 끼움 시점 (전술 재장전은 무기 팔 자세의 tactical 값 — 두 탄창을 다루는 만큼 길다)
        static float ReloadDuration(WeaponData d, bool tac) =>
            d.shellReload ? d.shellReloadTime : d.reloadTime * (d.arms != null ? d.arms.TimeScale(tac) : 1f);
        static float InsertAt(WeaponData d, bool tac) => d.arms != null ? d.arms.Insert(tac) : WeaponArmPose.DefaultInsert;
        // 전술 재장전을 쓸 수 있는 무기 (탄창 무기 + Tac 클립)
        static bool CanTactical(WeaponData d) => d != null && !d.shellReload && !d.melee && d.arms != null && d.arms.HasTactical;

        static readonly Collider[] Overlap = new Collider[128]; // 좀비 한 마리 = 콜라이더 ~10개
        static readonly HashSet<IShoveable> ShovedSet = new HashSet<IShoveable>();
        static readonly List<ShotImpact> Impacts = new List<ShotImpact>();
        static readonly List<ulong> ShoveTargets = new List<ulong>();
        static readonly List<Vector3> ShoveDirs = new List<Vector3>();

        // 아이템(구급상자 등)을 들거나 팀원을 붙잡고 있는 동안 총을 숨기고 사격 불가 (복제된 상태에서 계산 → 모든 피어 동일)
        public bool Holstered =>
            (_items != null && _items.Equipped != ItemType.None) || (_interactor != null && _interactor.HoldTarget is ReviveTarget) ||
            (_motor != null && _motor.ParkourKind == ParkourKind.Mantle) || Disarmed || Mounted || // 거치 무기를 붙잡은 동안도
            (_inventory != null && _inventory.Picking); // 락픽으로 따는 동안 (두 손)

        // 특수 스턴 (다운 · 스모커 혀에 끌려가는 중): 권총 벨트(BeltAbility.DownedPistol)가 있으면 권총을 쓰고, 없으면 총을 못 쓴다(집어넣음)
        public bool StunnedSidearm => _health != null && (_health.IsIncapacitated || _health.IsBeingPulled);
        public bool SidearmAllowed => _inventory != null && _inventory.Has(BeltAbility.DownedPistol);
        public bool Disarmed => StunnedSidearm && !SidearmAllowed;
        // 재장전 때 탄창에 남은 탄을 보존 (벨트 BeltAbility.AmmoRetention). 기본은 남은 탄을 버리고 예비탄에서 장탄수만큼 소모
        public bool RetainsAmmo => _inventory != null && _inventory.Has(BeltAbility.AmmoRetention);

        // 예비탄 최대치 = 무기 기본 + 방탄복 여분 탄창 (탄창 n개분)
        public int MaxReserve(WeaponInstance w)
        {
            if (w == null) return 0;
            int extra = _inventory != null && !w.data.infiniteReserve ? _inventory.ExtraMagazines * Mathf.Max(0, w.data.magazineSize) : 0;
            return w.data.maxReserve + extra;
        }

        public WeaponInstance Current => _current >= 0 ? _slots[_current] : null;
        public WeaponInstance GetSlot(WeaponSlot slot) => _slots[(int)slot];
        public WeaponModel Model => _model;
        public bool IsReloading => _reloading;
        // 마지막(지금) 재장전이 전술 재장전인지 — 팔 클립·장전 소품 선택 (재장전이 끝난 뒤 섞여 돌아가는 동안도 유지)
        public bool TacticalReload => _reloadTac;
        public float ReloadProgress => _reloading ? Mathf.InverseLerp(_reloadStart, _reloadEnd, Time.time) : 0f;
        public bool IsDrawing => Time.time < _drawEnd;
        public bool IsLowered => _lowered > 0.35f;
        public float CurrentSpread { get; private set; }
        public Vector3 MuzzlePosition => _model != null && _model.muzzle != null ? _model.muzzle.position : aimPivot.position;
        public bool IsMelee => Current != null && Current.data.melee;
        // 캠페인 이월용 보조 무기 (다운 중이면 바꿔 둔 근접무기)
        public WeaponData CarriedSecondary => _stowedMelee != null ? _stowedMelee : _slots[1]?.data;
        public Vector3 AimForward => aimPivot.forward;
        // 총구가 실제로 가리키는 지점 (HUD 원형 레티클)
        public Vector3 WeaponAimPoint { get; private set; }
        // 총구와 조준점 사이 각도 차 (드래그 지연량)
        public float AimError { get; private set; }
        public float ShoveAnim => _shoveAnim;
        // 현재 이동 보빙 (도): x = 좌우, y = 상하
        public Vector2 MoveBob { get; private set; }
        // 팔 스테미나 0~1 (소유자 로컬) / 0 에 닿아 지친 상태 (저격소총 고정이 풀림) / 지금 관성 배율 / 저격소총 정지 고정 0~1 / 초당 소모량
        public float ArmStamina { get => _armStamina; set { _armStamina = Mathf.Clamp01(value); if (_armStamina <= 0f) _armExhausted = true; else if (_armStamina >= armExhaustRecover) _armExhausted = false; } }
        public bool ArmExhausted => _armExhausted;
        public float ArmInertia => Mathf.Lerp(armInertiaMax, armInertiaMin, _armStamina);
        public float SteadyAim => _steady;
        public float ArmDrainRate => _armDrainRate;
        // 로컬 플레이어의 무기 소리는 공간감을 줄여 크게 들리게 한다
        bool LocalSound => _survivor != null && _survivor.IsMine;
        static GameDatabase Db => GameDatabase.I;

        void Awake()
        {
            if (ownerRoot == null) ownerRoot = transform;
            _aimYaw = ownerRoot.eulerAngles.y;
            _survivor = ownerRoot.GetComponent<Survivor>();
            _items = ownerRoot.GetComponent<SurvivorItems>();
            _interactor = ownerRoot.GetComponent<Interactor>();
            _motor = ownerRoot.GetComponent<SurvivorMotor>();
            _health = ownerRoot.GetComponent<SurvivorHealth>();
            _inventory = ownerRoot.GetComponent<SurvivorInventory>();
            if (_inventory != null) _inventory.Changed += OnGearChanged;
        }

        // 방탄복이 바뀌면 예비탄을 새 최대치로 자른다 (소유자)
        void OnGearChanged()
        {
            if (!Owner) return;
            foreach (WeaponInstance w in _slots)
                if (w != null && w.reserve > MaxReserve(w)) w.reserve = MaxReserve(w);
        }

        void Start()
        {
            AimPoint = ownerRoot.position + ownerRoot.forward * 20f + Vector3.up * 1.4f;
        }

        // 스폰 시 서버가 정한 초기 상태(기본 무기/이전 챕터 장비)를 받는다. 소유자도 여기서 시작한다
        public override void OnNetworkSpawn() => SyncFromNet(true);

        public override void OnGainedOwnership()
        {
            // 원격으로 보던 상태를 그대로 이어받는다
            SyncFromNet(false);
            _aimYaw = _aimNet.Value.yaw;
            _aimPitch = _aimNet.Value.pitch;
            _yawVelocity = _pitchVelocity = 0f;
            _reloading = false;
        }

        public override void OnLostOwnership()
        {
            _remoteAimInit = false;
            _seenLoadout = _loadout.Value;
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_LateUpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.WeaponHandler.LateUpdate");
        void LateUpdate() { using (s_LateUpdateMarker.Auto()) LateUpdateBody(); }

        void LateUpdateBody()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            bool holstered = Holstered;
            if (_model != null && _model.gameObject.activeSelf == holstered) _model.gameObject.SetActive(!holstered);

            if (!Owner)
            {
                UpdateRemote(dt);
                return;
            }
            if (holstered && _reloading) CancelReload();

            WeaponData data = Current?.data;
            if (aimCamera != null)
            {
                AimPoint = aimCamera.GetAimPoint(data != null ? data.range : 100f, Layers.ShootMask, out _, out _);
                AimBlend = aimCamera.AimBlend;
            }
            else AimBlend = Mathf.MoveTowards(AimBlend, IsAiming ? 1f : 0f, dt * 8f);

            UpdateDownedSidearm();
            UpdateAim(data, dt);
            UpdateSpread(data, dt);
            UpdateReload();
            UpdateFire();
            UpdateMeleeHit();
            UpdateWeaponAimPoint(data);
            UpdateMounted(dt); // 거치 무기 (붙잡은 동안 — WeaponHandler.Mounted)
            TriggerPressed = false;
            Publish();
        }

        // ---------------- Aim / Drag ----------------

        void UpdateAim(WeaponData data, float dt)
        {
            float smooth = data != null ? data.aimSmoothTime : 0.1f;
            float maxSpeed = data != null ? data.maxAimSpeed : 900f;
            smooth *= Mathf.Lerp(1f, aimDragMultiplier, AimBlend);
            smooth *= 1f + moveDragMultiplier * MoveSpeed01;
            if (Crouching) smooth *= crouchDragMultiplier;
            if (Airborne) smooth *= airDragMultiplier;

            Vector3 to = AimPoint - aimPivot.position;
            if (to.sqrMagnitude < 0.36f) to = ownerRoot.forward;
            float targetYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
            float targetPitch = -Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg;
            AimError = new Vector2(Mathf.DeltaAngle(_aimYaw, targetYaw), Mathf.DeltaAngle(_aimPitch, targetPitch)).magnitude;

            // 팔 스테미나: 조준점 움직임(내리기 전 값)으로 소모·회복 → 관성 배율
            UpdateArmStamina(data, targetYaw, targetPitch, dt);
            smooth *= ArmInertia;
            // 모드 배율 (모닥불: 추위에 조준이 무거워진다)
            if (GameRules.AimInertiaScale != null) smooth *= GameRules.AimInertiaScale(_survivor);

            // 스프린트/무기 꺼내는 중: 몸 방향으로 총구를 내린다
            // 상호작용 손짓(줍기·누르기·장치 조작) 동안도 — 왼손이 총에서 떨어진다
            bool gesture = _interactor != null && _interactor.GestureLowers;
            _lowered = Mathf.SmoothDamp(_lowered, Lowered || IsDrawing || gesture ? 1f : 0f, ref _loweredVelocity, 0.1f);
            targetYaw = Mathf.LerpAngle(targetYaw, ownerRoot.eulerAngles.y, _lowered);
            targetPitch = Mathf.Lerp(targetPitch, loweredPitch, _lowered);

            // 저격소총 정지 고정: 조준점이 움직인 만큼 총구도 이번 프레임에 바로 옮긴다 (조준 관성 없음).
            // 반동·그 전에 남은 처짐은 아래 SmoothDamp 로 평소처럼 끌려 돌아온다 (반동이 사라지지 않고, 멈추는 순간 총구가 튀지 않게 0.15초에 걸쳐 켬)
            bool steady = data != null && data.steadyWhenStill && !_armExhausted && !Airborne && MoveSpeed01 < stillSpeed01 && _lowered < 0.05f;
            _steady = Mathf.MoveTowards(_steady, steady ? 1f : 0f, dt / 0.15f);
            if (_steadyInit)
            {
                _aimYaw += Mathf.DeltaAngle(_steadyLastYaw, targetYaw) * _steady;
                _aimPitch += (targetPitch - _steadyLastPitch) * _steady;
            }
            _steadyLastYaw = targetYaw;
            _steadyLastPitch = targetPitch;
            _steadyInit = true;

            _aimYaw = Mathf.SmoothDampAngle(_aimYaw, targetYaw, ref _yawVelocity, smooth, maxSpeed, dt);
            _aimPitch = Mathf.SmoothDampAngle(_aimPitch, targetPitch, ref _pitchVelocity, smooth, maxSpeed, dt);
            _aimPitch = Mathf.Clamp(_aimPitch, -85f, 85f);

            // 제자리 흔들림 (숨쉬기, 조준 중엔 작게, 저격소총 정지 고정이면 없음)
            float amp = (data != null ? data.sway : 0.5f) * Mathf.Lerp(1f, 0.35f, AimBlend) * (1f - _steady);
            float t = Time.time * swayFrequency;
            float swayYaw = (Mathf.PerlinNoise(t, 0.37f) - 0.5f) * 2f * amp;
            float swayPitch = (Mathf.PerlinNoise(0.71f, t) - 0.5f) * 2f * amp;

            UpdateMoveBob(data, dt);
            aimPivot.rotation = Quaternion.Euler(_aimPitch + swayPitch + MoveBob.y, _aimYaw + swayYaw + MoveBob.x, 0f);

            // 밀치기 찌르기 연출
            _shoveAnim = Mathf.MoveTowards(_shoveAnim, 0f, dt * 4f);
            ApplyShovePose(data);
        }

        void ApplyShovePose(WeaponData data)
        {
            if (_model == null || data == null) return;
            float push = Mathf.Sin(_shoveAnim * Mathf.PI) * 0.28f;
            if (data.melee)
            {
                MeleePose(data, out Vector3 pos, out Quaternion rot);
                _model.transform.localPosition = pos + new Vector3(0f, 0f, push * 0.6f);
                _model.transform.localRotation = rot;
                return;
            }
            // 재장전: 총을 오른쪽으로 굴리고 총구를 조금 내려 탄창 삽입구를 왼손 쪽으로 (팔 클립의 총 기준 손이 따라온다)
            float tiltTarget = _reloading ? (data.shellReload ? 0.8f : data == Db.pistol ? 0.5f : 1f) : 0f;
            _reloadTilt = Mathf.MoveTowards(_reloadTilt, tiltTarget, Time.deltaTime * 5f);
            _model.transform.localPosition = data.holdOffset + new Vector3(-push * 0.3f, -0.03f * _reloadTilt, push);
            _model.transform.localRotation = Quaternion.Euler(10f * _reloadTilt, -push * 60f, -push * 40f - 24f * _reloadTilt);
        }

        float _reloadTilt;

        // 근접무기 자세 (조준 피벗 기준, 모델 +Z = 무기 끝): 평소엔 어깨에 세워 들고, 휘두르면 바깥 위 → 반대쪽 아래로 쓸어 넘긴다 (번갈아)
        public static readonly Quaternion MeleeIdleRot = Quaternion.Euler(-62f, 12f, 0f);

        void MeleePose(WeaponData d, out Vector3 pos, out Quaternion rot)
        {
            Vector3 idle = d.holdOffset;
            pos = idle;
            rot = MeleeIdleRot;
            float dur = Mathf.Max(0.05f, d.SwingDuration);
            float t = (Time.time - _swingStart) / dur;
            if (t < 0f || t >= 1f) return;
            float side = _swingLeft ? -1f : 1f; // 1 = 오른쪽 위에서 왼쪽 아래로
            Vector3 startPos = idle + new Vector3(0.24f * side, 0.14f, -0.06f);
            Quaternion startRot = Quaternion.Euler(-40f, 72f * side, 25f * side);
            Vector3 endPos = idle + new Vector3(-0.34f * side, -0.2f, 0.24f);
            Quaternion endRot = Quaternion.Euler(28f, -78f * side, -15f * side);
            float hit = Mathf.Clamp(d.meleeHitDelay / dur, 0.1f, 0.6f); // 판정 시점 (정규화)
            float wind = hit * 0.55f, strike = Mathf.Min(hit * 1.5f, 0.85f);
            if (t < wind)
            {
                float k = Smooth(t / wind);
                pos = Vector3.Lerp(idle, startPos, k);
                rot = Quaternion.Slerp(MeleeIdleRot, startRot, k);
            }
            else if (t < strike)
            {
                float k = Smooth((t - wind) / (strike - wind));
                pos = Vector3.Lerp(startPos, endPos, k);
                rot = Quaternion.Slerp(startRot, endRot, k);
            }
            else
            {
                float k = Smooth((t - strike) / (1f - strike));
                pos = Vector3.Lerp(endPos, idle, k);
                rot = Quaternion.Slerp(endRot, MeleeIdleRot, k);
            }
        }

        static float Smooth(float x) => x * x * (3f - 2f * x);

        // 이동 보빙: 걸음에 맞춰 총구가 8자로 흔들린다 (좌우 sinφ, 상하 sin2φ). 이동 시 탄퍼짐 대신 적용.
        void UpdateMoveBob(WeaponData data, float dt)
        {
            float target = Airborne ? 0f : MoveSpeed01 * (data != null ? data.moveBobScale : 1f)
                                           * Mathf.Lerp(1f, aimBobMultiplier, AimBlend) * (Crouching ? crouchBobMultiplier : 1f);
            _bobAmount = Mathf.Lerp(_bobAmount, target, 1f - Mathf.Exp(-8f * dt));
            if (!Airborne && MoveSpeed01 > 0.05f)
                _bobPhase += dt * bobFrequency * 2f * Mathf.PI * Mathf.Lerp(0.6f, 1f, MoveSpeed01);
            MoveBob = new Vector2(Mathf.Sin(_bobPhase) * bobYaw, Mathf.Sin(_bobPhase * 2f) * bobPitch) * (_bobAmount * (1f - _steady));
        }

        // 팔 스테미나: 조준점이 armFreeSpeed 보다 빠르게 움직이면 (넘은 각도 × armDrainPerDegree × (1 + 속도/armDrainSpeedRef)) 만큼 줄고,
        // 저격소총은 조준 중 aimHoldStaminaDrain/초. 소모가 armRegenDelay 동안 없으면 armRegenRate/초로 찬다. 총을 내린 동안은 소모 없음
        void UpdateArmStamina(WeaponData data, float targetYaw, float targetPitch, float dt)
        {
            if (!_armInit)
            {
                _armLastYaw = targetYaw;
                _armLastPitch = targetPitch;
                _armInit = true;
            }
            float deg = new Vector2(Mathf.DeltaAngle(_armLastYaw, targetYaw), targetPitch - _armLastPitch).magnitude;
            _armLastYaw = targetYaw;
            _armLastPitch = targetPitch;
            bool armsDown = data == null || Holstered || _lowered > 0.5f;
            float drain = 0f;
            float speed = deg / dt;
            // 한 프레임 45도 넘게 = 순간이동·관전 전환 같은 끊김 (조준 움직임이 아님)
            if (!armsDown && deg < 45f && speed > armFreeSpeed)
                drain += (deg - armFreeSpeed * dt) * armDrainPerDegree * (1f + speed / armDrainSpeedRef);
            if (!armsDown && data.steadyWhenStill && AimBlend > 0.5f)
                drain += data.aimHoldStaminaDrain * dt;
            _armDrainRate = drain / dt;
            if (drain > 0f)
            {
                _armStamina = Mathf.Max(0f, _armStamina - drain);
                _armDrainAt = Time.time;
            }
            else if (Time.time - _armDrainAt >= armRegenDelay)
                _armStamina = Mathf.Min(1f, _armStamina + armRegenRate * dt);
            if (_armStamina <= 0f) _armExhausted = true;
            else if (_armExhausted && _armStamina >= armExhaustRecover) _armExhausted = false;
        }

        void UpdateSpread(WeaponData data, float dt)
        {
            if (data == null)
            {
                CurrentSpread = 0f;
                return;
            }
            _bloom = Mathf.MoveTowards(_bloom, 0f, data.bloomRecovery * dt);
            float spread = Mathf.Lerp(data.hipSpread, data.aimSpread, AimBlend) + _bloom;
            if (Crouching) spread *= 0.75f;
            if (Airborne) spread *= 2f;
            CurrentSpread = spread;
        }

        void UpdateWeaponAimPoint(WeaponData data)
        {
            float range = Mathf.Min(data != null ? data.range : 100f, 150f);
            Vector3 origin = MuzzlePosition;
            WeaponAimPoint = PhysicsUtil.Raycast(origin, AimForward, range, Layers.ShootMask, ownerRoot, out RaycastHit hit)
                ? hit.point
                : origin + AimForward * range;
        }

        // ---------------- Fire ----------------

        void UpdateFire()
        {
            WeaponInstance w = Current;
            if (w == null || Holstered) return;
            bool wants = w.data.fireMode == FireMode.Auto ? TriggerHeld : TriggerPressed;
            if (!wants) return;
            if (IsLowered || IsDrawing) return;

            // 근접무기: 탄약 없이 주기마다 휘두른다 (누르고 있으면 연속)
            if (w.data.melee)
            {
                if (Time.time < _nextFireTime) return;
                StartSwing(w.data);
                float iv = w.data.FireInterval;
                if (Time.time - _nextFireTime > iv) _nextFireTime = Time.time;
                _nextFireTime += iv;
                return;
            }

            if (_reloading)
            {
                if (w.data.shellReload && w.magazine > 0) CancelReload(); // 샷건은 장전 중 사격으로 끊을 수 있다
                else return;
            }
            if (Time.time < _nextFireTime) return;

            if (w.magazine <= 0)
            {
                if (TriggerPressed && !w.HasReserve) PlayWeaponSound(w.data.sounds.dryFire);
                //자동 재장전 기능은 일단 비활성화
                //if (TriggerPressed || w.data.fireMode == FireMode.Auto) RequestReload();
                return;
            }

            Shoot(w);
            float interval = w.data.FireInterval;
            if (Time.time - _nextFireTime > interval) _nextFireTime = Time.time;
            _nextFireTime += interval;

            if (w.magazine == 0 && w.HasReserve) RequestReload();
        }

        void Shoot(WeaponInstance w)
        {
            WeaponData d = w.data;
            w.magazine--;

            Vector3 pivot = aimPivot.position;
            Vector3 origin = MuzzlePosition;
            // 총구가 벽을 뚫고 나가 있으면 벽 앞에서 쏜다
            if (Physics.Linecast(pivot, origin, out RaycastHit block, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                origin = block.point - (origin - pivot).normalized * 0.02f;

            Impacts.Clear();
            Quaternion rot = aimPivot.rotation;
            for (int p = 0; p < d.pellets; p++)
            {
                Vector2 r = UnityEngine.Random.insideUnitCircle * CurrentSpread;
                Vector3 dir = rot * Quaternion.Euler(r.y, r.x, 0f) * Vector3.forward;
                FireRay(origin, dir, d, d.pellets == 1 || p % 3 == 0);
            }

            // 반동: 총구 각도에 직접 → 드래그로 복귀
            float recoilScale = Mathf.Lerp(1f, 0.7f, AimBlend) * (Crouching ? 0.8f : 1f);
            _aimPitch -= d.recoilPitch * recoilScale * UnityEngine.Random.Range(0.8f, 1.2f);
            _aimYaw += UnityEngine.Random.Range(-d.recoilYaw, d.recoilYaw) * recoilScale;
            _bloom = Mathf.Min(_bloom + d.bloomPerShot, d.maxBloom);

            bool cycle = w.magazine > 0;
            if (_model != null)
            {
                _model.PlayFlash();
                _model.Eject(d, cycle);
            }
            Sfx.PlayGunshot(d.sounds, origin, LocalSound);
            // 펌프 액션: 다음 탄을 약실에 넣는 소리
            if (cycle) Sfx.PlayAttached(d.sounds.cycle, ownerRoot, Vector3.up * 1.3f, 1f, 1f, d.sounds.cycleDelay, LocalSound);
            if (aimCamera != null) aimCamera.AddKick(-d.cameraKick, UnityEngine.Random.Range(-0.5f, 0.5f) * d.cameraKick);
            if (Auth) Noise.Emit(ownerRoot.position, GunshotRadius(d), _survivor);

            // 결과를 서버(피해)와 다른 피어(표현)로
            if (IsSpawned && Net.IsOnline) ShotRpc((sbyte)Db.IndexOf(d), origin, cycle, Impacts.ToArray());
            Fired?.Invoke();
        }

        void FireRay(Vector3 origin, Vector3 dir, WeaponData d, bool tracer)
        {
            int n = PhysicsUtil.RaycastAllSorted(origin, dir, d.range, Layers.ShootMask, out RaycastHit[] hits);
            int penetration = d.penetration;
            Vector3 end = origin + dir * d.range;
            IDamageable last = null;

            for (int i = 0; i < n; i++)
            {
                RaycastHit h = hits[i];
                if (h.collider.transform.IsChildOf(ownerRoot)) continue;
                if (_rayIgnore != null && h.collider.transform.IsChildOf(_rayIgnore)) continue;

                IDamageable target = Hitbox.Resolve(h.collider, out Hitbox hb);
                if (target == null)
                {
                    FX.Impact(h.point, h.normal, Surface.Environment);
                    Sfx.Play(Sfx.Bank.bulletConcrete, h.point + h.normal * 0.1f);
                    AddImpact(ShotImpact.Kind.Environment, h.point, h.normal, null, 0f, false);
                    end = h.point;
                    break;
                }
                if (target == last || !target.IsAlive) continue;
                last = target;

                bool head = hb != null && hb.isHead;
                BodyPart part = hb != null ? hb.Part : BodyPart.None;
                float partScale = hb != null ? hb.damageMultiplier : 1f;
                // PVP: 생존자는 머리 판정 콜라이더가 없다 → 캡슐 윗부분(머리 높이)에 맞으면 머리
                if (GameRules.Pvp && hb == null && target is SurvivorHealth && h.collider is CharacterController cc && h.point.y > cc.bounds.max.y - PvpHeadHeight)
                {
                    head = true;
                    partScale = GameRules.PvpHeadshotScale;
                }
                // 차량 등 중립 물체: 피해만 전달하고 벽처럼 멈춘다
                if (target.Team == Team.Neutral)
                {
                    if (Auth)
                        target.TakeDamage(new DamageInfo
                        {
                            amount = d.damage,
                            type = DamageType.Bullet,
                            point = h.point,
                            direction = dir,
                            attacker = ownerRoot.gameObject,
                            attackerTeam = team,
                        });
                    FX.Impact(h.point, h.normal, Surface.Environment);
                    Sfx.Play(Sfx.Bank.bulletMetal, h.point + h.normal * 0.1f);
                    AddImpact(ShotImpact.Kind.Metal, h.point, h.normal, target, d.damage, false);
                    end = h.point;
                    break;
                }
                var info = new DamageInfo
                {
                    amount = d.damage * Falloff(d, h.distance) * partScale,
                    type = DamageType.Bullet,
                    point = h.point,
                    direction = dir,
                    attacker = ownerRoot.gameObject,
                    attackerTeam = team,
                    headshot = head,
                    part = part,
                    stagger = d.stagger,
                };
                // 서버(호스트/봇)는 바로 적용, 클라이언트는 서버에 보고해 적용시킨다. 처치 표시는 복제된 체력으로 예측
                bool killed;
                if (Auth)
                {
                    target.TakeDamage(info);
                    killed = !target.IsAlive;
                }
                else killed = target is Health th && th.Current - info.amount <= 0f;
                FX.Impact(h.point, h.normal, Surface.Flesh);
                Sfx.Play(head ? Sfx.Bank.bulletHeadshot : Sfx.Bank.bulletFlesh, h.point);
                AddImpact(ShotImpact.Kind.Flesh, h.point, h.normal, target, info.amount, head, part);
                InfectedVisual.React(target as Component, part, dir, info.amount);

                bool enemy = GameRules.Hostile(team, target, ownerRoot);
                if (enemy) HitConfirmed?.Invoke(head, killed);
                if (!enemy || penetration-- <= 0)
                {
                    end = h.point;
                    break;
                }
            }

            if (tracer)
            {
                FX.Tracer(origin, end, new Color(1f, 0.85f, 0.55f, 0.8f));
                Impacts.Add(new ShotImpact { kind = ShotImpact.Kind.Miss, point = end, tracer = true, target = Net.NoClient });
            }
        }

        static void AddImpact(ShotImpact.Kind kind, Vector3 point, Vector3 normal, IDamageable target, float damage, bool head, BodyPart part = BodyPart.None)
        {
            Impacts.Add(new ShotImpact
            {
                kind = kind,
                point = point,
                normal = normal,
                damage = damage,
                headshot = head,
                part = part,
                target = target is Component c ? Net.IdOf(c) : Net.NoClient,
            });
        }

        // 총성이 들리는 거리 (소음기 무기 = WeaponData.noiseRadius)
        static float GunshotRadius(WeaponData d) => d.noiseRadius > 0f ? d.noiseRadius : Noise.GunshotRadius;

        // PVP 머리 판정: 생존자 캡슐 꼭대기에서 이만큼 아래까지 (선 키 1.8m 의 위 30cm, 앉으면 캡슐이 줄어 함께 내려간다)
        const float PvpHeadHeight = 0.3f;

        static float Falloff(WeaponData d, float distance)
        {
            if (distance <= d.falloffStart) return 1f;
            return Mathf.Lerp(1f, d.minDamageScale, Mathf.InverseLerp(d.falloffStart, d.range, distance));
        }

        // 다른 피어: 섬광/총성/트레이서/착탄 재현. 서버: 보고된 피해 적용 + 소음
        [Rpc(SendTo.NotMe)]
        void ShotRpc(sbyte weapon, Vector3 origin, bool cycle, ShotImpact[] impacts)
        {
            WeaponData d = Db.WeaponAt(weapon);
            if (d == null) return;
            if (d.mounted) RemoteMountedShot(d, origin); // 거치 무기: 섬광·탄피는 거치 무기에서
            else
            {
                if (_model != null)
                {
                    _model.PlayFlash();
                    _model.Eject(d, cycle);
                }
                Sfx.PlayGunshot(d.sounds, origin);
                if (cycle) Sfx.PlayAttached(d.sounds.cycle, ownerRoot, Vector3.up * 1.3f, 1f, 1f, d.sounds.cycleDelay);
            }

            foreach (ShotImpact im in impacts)
            {
                switch (im.kind)
                {
                    case ShotImpact.Kind.Environment:
                        FX.Impact(im.point, im.normal, Surface.Environment);
                        Sfx.Play(Sfx.Bank.bulletConcrete, im.point + im.normal * 0.1f);
                        break;
                    case ShotImpact.Kind.Metal:
                        FX.Impact(im.point, im.normal, Surface.Environment);
                        Sfx.Play(Sfx.Bank.bulletMetal, im.point + im.normal * 0.1f);
                        break;
                    case ShotImpact.Kind.Flesh:
                        FX.Impact(im.point, im.normal, Surface.Flesh);
                        Sfx.Play(im.headshot ? Sfx.Bank.bulletHeadshot : Sfx.Bank.bulletFlesh, im.point);
                        if (im.target != Net.NoClient) InfectedVisual.React(Net.Find(im.target), im.part, im.point - origin, im.damage);
                        break;
                }
                if (im.tracer) FX.Tracer(origin, im.point, new Color(1f, 0.85f, 0.55f, 0.8f));
            }

            if (!IsServer) return;
            Noise.Emit(ownerRoot.position, GunshotRadius(d), _survivor);
            foreach (ShotImpact im in impacts)
            {
                if (im.target == Net.NoClient || (im.kind != ShotImpact.Kind.Flesh && im.kind != ShotImpact.Kind.Metal)) continue;
                NetworkObject no = Net.Find(im.target);
                var target = no != null ? no.GetComponent<IDamageable>() : null;
                if (target == null || !target.IsAlive) continue;
                // 비정상적인 값은 무기 최대치로 자른다 (헤드샷 배율 포함)
                float dmg = Mathf.Min(im.damage, d.damage * 4f);
                Vector3 dir = im.point - origin;
                target.TakeDamage(new DamageInfo
                {
                    amount = dmg,
                    type = DamageType.Bullet,
                    point = im.point,
                    direction = dir.sqrMagnitude > 0.0001f ? dir.normalized : ownerRoot.forward,
                    attacker = ownerRoot.gameObject,
                    attackerTeam = team,
                    headshot = im.headshot,
                    part = im.part,
                    stagger = im.kind == ShotImpact.Kind.Flesh ? d.stagger : 0f,
                });
            }
        }

        // ---------------- Melee ----------------

        void StartSwing(WeaponData d)
        {
            _swingStart = Time.time;
            _swingLeft = !_swingLeft;
            _hitAt = Time.time + d.meleeHitDelay;
            Sfx.PlayAttached(d.sounds.fire, ownerRoot, Vector3.up * 1.3f, 1f, 1f, 0f, LocalSound);
            if (aimCamera != null) aimCamera.AddKick(-d.cameraKick * 0.5f, (_swingLeft ? 1f : -1f) * d.cameraKick);
            Fired?.Invoke();
        }

        void UpdateMeleeHit()
        {
            if (_hitAt < 0f || Time.time < _hitAt) return;
            _hitAt = -1f;
            WeaponData d = Current?.data;
            if (d == null || !d.melee || Holstered) return;
            MeleeHit(d);
        }

        static readonly Dictionary<IDamageable, (Vector3 point, float dist, bool head, BodyPart part)> MeleeFound = new Dictionary<IDamageable, (Vector3, float, bool, BodyPart)>();
        static readonly List<KeyValuePair<IDamageable, (Vector3 point, float dist, bool head, BodyPart part)>> MeleeSorted = new List<KeyValuePair<IDamageable, (Vector3, float, bool, BodyPart)>>();

        // 소유자: 가슴 높이에서 조준 방향 부채꼴(반경 meleeRange, 수평 meleeArc) 안의 적을 가까운 순으로 meleeMaxTargets 명까지 (벽 너머 제외)
        void MeleeHit(WeaponData d)
        {
            Vector3 origin = ownerRoot.position + Vector3.up * 1.25f;
            Vector3 aim = aimPivot.forward;
            Vector3 flat = Vector3.ProjectOnPlane(aim, Vector3.up);
            if (flat.sqrMagnitude < 1e-4f) flat = ownerRoot.forward;
            flat.Normalize();

            MeleeFound.Clear();
            int n = Physics.OverlapSphereNonAlloc(origin + flat * (d.meleeRange * 0.4f), d.meleeRange, Overlap, Layers.CharacterMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
            {
                Collider c = Overlap[i];
                if (c.transform.IsChildOf(ownerRoot)) continue;
                IDamageable target = Hitbox.Resolve(c, out Hitbox hb);
                if (target == null || !target.IsAlive || !GameRules.Hostile(team, target, ownerRoot) || target.Team == Team.Neutral) continue;
                Vector3 p = c.ClosestPoint(origin);
                Vector3 to = p - origin;
                float dist = to.magnitude;
                if (dist > d.meleeRange) continue;
                if (dist > 0.7f)
                {
                    Vector3 toFlat = Vector3.ProjectOnPlane(to, Vector3.up);
                    if (Vector3.Angle(flat, toFlat) > d.meleeArc * 0.5f) continue;
                    if (Vector3.Angle(toFlat, to) > 70f) continue; // 너무 위/아래
                }
                if (Physics.Linecast(origin, p, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                bool head = hb != null && hb.isHead;
                BodyPart part = hb != null ? hb.Part : BodyPart.None;
                // 한 대상의 여러 부위가 닿으면 머리 > 가장 가까운 부위
                if (MeleeFound.TryGetValue(target, out var prev))
                {
                    if (head && !prev.head) MeleeFound[target] = (p, Mathf.Min(dist, prev.dist), true, part);
                    else if (!prev.head && dist < prev.dist) MeleeFound[target] = (p, dist, false, part);
                    continue;
                }
                MeleeFound[target] = (p, dist, head, part);
            }
            MeleeSorted.Clear();
            MeleeSorted.AddRange(MeleeFound);
            MeleeSorted.Sort((a, b) => a.Value.dist.CompareTo(b.Value.dist));

            Impacts.Clear();
            int count = Mathf.Min(MeleeSorted.Count, Mathf.Max(1, d.meleeMaxTargets));
            for (int i = 0; i < count; i++)
            {
                IDamageable target = MeleeSorted[i].Key;
                Vector3 p = MeleeSorted[i].Value.point;
                bool head = MeleeSorted[i].Value.head;
                BodyPart part = MeleeSorted[i].Value.part;
                Vector3 dir = (p - origin).sqrMagnitude > 1e-4f ? (p - origin).normalized : flat;
                var info = new DamageInfo
                {
                    amount = d.damage * (head ? 1.25f : 1f),
                    type = DamageType.Melee,
                    point = p,
                    direction = dir,
                    attacker = ownerRoot.gameObject,
                    attackerTeam = team,
                    headshot = head,
                    part = part,
                    stagger = d.stagger,
                };
                bool killed;
                if (Auth)
                {
                    target.TakeDamage(info);
                    killed = !target.IsAlive;
                }
                else killed = target is Health th && th.Current - info.amount <= 0f;
                FX.Impact(p, -dir, Surface.Flesh);
                Sfx.Play(Sfx.Bank.meleeFlesh, p, 1f, 1f, LocalSound);
                AddImpact(ShotImpact.Kind.Flesh, p, -dir, target, info.amount, head, part);
                InfectedVisual.React(target as Component, part, dir, info.amount);
                HitConfirmed?.Invoke(head, killed);
            }
            // 아무도 못 맞히면 앞의 벽/바닥을 친다
            if (count == 0 && PhysicsUtil.Raycast(origin, aim, d.meleeRange * 0.9f, Layers.EnvironmentMask, ownerRoot, out RaycastHit wall))
            {
                FX.Impact(wall.point, wall.normal, Surface.Environment);
                Sfx.Play(Sfx.Bank.meleeWall, wall.point + wall.normal * 0.05f, 1f, 1f, LocalSound);
                AddImpact(ShotImpact.Kind.Environment, wall.point, wall.normal, null, 0f, false);
                // 모닥불 (PVP): 나무를 베고 바리케이드를 부순다 (서버로)
                if (!WoodSource.TryChop(wall.collider, _survivor)) Barricade.TryHit(wall.collider, _survivor);
            }
            if (Auth) Noise.Emit(ownerRoot.position, MeleeNoiseRadius, _survivor);
            if (IsSpawned && Net.IsOnline) MeleeRpc((sbyte)Db.IndexOf(d), origin, _swingLeft, Impacts.ToArray());
        }

        // 다른 피어: 휘두르는 모션(판정 시점 기준으로 맞춤)/소리/타격 재현. 서버: 보고된 피해 적용
        [Rpc(SendTo.NotMe)]
        void MeleeRpc(sbyte weapon, Vector3 origin, bool left, ShotImpact[] impacts)
        {
            WeaponData d = Db.WeaponAt(weapon);
            if (d == null) return;
            _swingLeft = left;
            _swingStart = Time.time - d.meleeHitDelay;
            Sfx.Play(d.sounds.fire, origin);
            foreach (ShotImpact im in impacts)
            {
                if (im.kind == ShotImpact.Kind.Flesh)
                {
                    FX.Impact(im.point, im.normal, Surface.Flesh);
                    Sfx.Play(Sfx.Bank.meleeFlesh, im.point);
                    if (im.target != Net.NoClient) InfectedVisual.React(Net.Find(im.target), im.part, -im.normal, im.damage);
                }
                else if (im.kind == ShotImpact.Kind.Environment)
                {
                    FX.Impact(im.point, im.normal, Surface.Environment);
                    Sfx.Play(Sfx.Bank.meleeWall, im.point + im.normal * 0.05f);
                }
            }

            if (!IsServer) return;
            Noise.Emit(ownerRoot.position, MeleeNoiseRadius, _survivor);
            float reach = d.meleeRange + 2.5f; // 지연 여유
            foreach (ShotImpact im in impacts)
            {
                if (im.kind != ShotImpact.Kind.Flesh || im.target == Net.NoClient) continue;
                NetworkObject no = Net.Find(im.target);
                var target = no != null ? no.GetComponent<IDamageable>() : null;
                if (target == null || !target.IsAlive || !GameRules.Hostile(team, target, ownerRoot)) continue;
                if ((no.transform.position - ownerRoot.position).sqrMagnitude > reach * reach) continue;
                target.TakeDamage(new DamageInfo
                {
                    amount = Mathf.Min(im.damage, d.damage * 1.5f),
                    type = DamageType.Melee,
                    point = im.point,
                    direction = -im.normal,
                    attacker = ownerRoot.gameObject,
                    attackerTeam = team,
                    headshot = im.headshot,
                    part = im.part,
                    stagger = d.stagger,
                });
            }
        }

        // 특수 스턴(다운 · 스모커에게 끌려감) + 권총 벨트: 근접무기 대신 권총을 꺼내 쥐고(L4D2), 풀리면 근접무기와 원래 들던 슬롯으로 되돌린다.
        // 벨트가 없으면 아무것도 꺼내지 않는다 (Disarmed → 총을 집어넣음). 소유자만 (슬롯 변화는 LoadoutNet 으로 복제)
        void UpdateDownedSidearm()
        {
            bool armed = StunnedSidearm && SidearmAllowed;
            WeaponInstance s = _slots[1];
            if (armed && !_stunArmed)
            {
                _stunArmed = true;
                _stunPrevSlot = _current;
                if (s != null && s.data.melee && Db.pistol != null)
                {
                    _stowedMelee = s.data;
                    _slots[1] = new WeaponInstance(Db.pistol);
                    if (_current == 1) _current = -1;
                }
                Equip(WeaponSlot.Secondary);
            }
            else if (!armed && _stunArmed)
            {
                _stunArmed = false;
                if (_stowedMelee != null)
                {
                    WeaponData melee = _stowedMelee;
                    _stowedMelee = null;
                    if (s == null || s.data == Db.pistol)
                    {
                        _slots[1] = new WeaponInstance(melee);
                        if (_current == 1) _current = -1;
                    }
                }
                int prev = _stunPrevSlot;
                _stunPrevSlot = -1;
                if (prev == 0 && _slots[0] != null) Equip(WeaponSlot.Primary);
                else if (_current < 0) Equip(WeaponSlot.Secondary);
            }
        }

        // ---------------- Reload ----------------

        public void RequestReload()
        {
            if (!Owner) return;
            WeaponInstance w = Current;
            if (w == null || _reloading || !w.CanReload || IsDrawing) return;
            _reloading = true;
            // 탄 보존 벨트를 찼으면 전술 재장전 (새 탄창을 먼저 꺼내 쥐고 뺀 탄창을 주머니에 넣는다)
            _reloadTac = RetainsAmmo && CanTactical(w.data);
            _reloadStart = Time.time;
            _reloadEnd = Time.time + ReloadDuration(w.data, _reloadTac);
            _reloadMidPlayed = false;
            _reloadChargePlayed = false;
            _reloadPullPlayed = false;
            PlayWeaponSound(w.data.sounds.reloadStart);
            if (_model != null && !w.data.shellReload) _model.ReloadStart();
        }

        public void CancelReload() => _reloading = false;

        void PlayWeaponSound(SoundDef def, float delay = 0f) => Sfx.PlayAttached(def, ownerRoot, Vector3.up * 1.3f, 1f, 1f, delay, LocalSound);

#if UNITY_EDITOR || DEBUG
        // 개발: 재장전을 진행도 p 에 멈춰 둔다 (자세 촬영, DevTools.ReloadPose). < 0 = 해제
        [NonSerialized] public float DevReloadPin = -1f;
#endif

        void UpdateReload()
        {
            if (!_reloading) return;
#if UNITY_EDITOR || DEBUG
            if (DevReloadPin >= 0f)
            {
                float len = _reloadEnd - _reloadStart;
                _reloadStart = Time.time - Mathf.Clamp01(DevReloadPin) * len;
                _reloadEnd = _reloadStart + len;
            }
#endif
            WeaponInstance w = Current;
            if (w != null && !w.data.shellReload && !_reloadMidPlayed && ReloadProgress >= InsertAt(w.data, _reloadTac))
            {
                _reloadMidPlayed = true;
                PlayWeaponSound(w.data.sounds.reloadMid);
                if (_model != null) _model.ReloadMid();
            }
            // 장전 손잡이를 당기기 시작 (다 꺾은 뒤) → 당김 소리, 다 당김 = 놓는 순간 → 장전 끝 소리
            if (w != null && !w.data.shellReload && !_reloadPullPlayed && HasCharge(w.data, _reloadTac) && ReloadProgress >= w.data.arms.Charge(_reloadTac).y)
            {
                _reloadPullPlayed = true;
                PlayWeaponSound(w.data.sounds.chargePull);
            }
            if (w != null && !w.data.shellReload && !_reloadChargePlayed && HasCharge(w.data, _reloadTac) && ReloadProgress >= w.data.arms.Charge(_reloadTac).z)
            {
                _reloadChargePlayed = true;
                PlayWeaponSound(w.data.sounds.reloadEnd);
            }
            if (Time.time < _reloadEnd) return;
            if (w == null)
            {
                _reloading = false;
                return;
            }

            if (w.data.shellReload)
            {
                w.magazine++;
                if (!w.data.infiniteReserve) w.reserve--;
                PlayWeaponSound(w.data.sounds.shellInsert);
                if (w.CanReload)
                {
                    _reloadStart = Time.time;
                    _reloadEnd = Time.time + w.data.shellReloadTime;
                }
                else
                {
                    _reloading = false;
                    PlayWeaponSound(w.data.sounds.reloadEnd, 0.12f);
                }
                return;
            }

            if (w.data.infiniteReserve) w.magazine = w.data.magazineSize;
            else if (RetainsAmmo)
            {
                // 탄 보존 벨트: 모자란 만큼만 채운다 (남은 탄 유지)
                int take = Mathf.Min(w.data.magazineSize - w.magazine, w.reserve);
                w.magazine += take;
                w.reserve -= take;
            }
            else
            {
                // 기본: 탄창째 갈아 끼운다 — 남은 탄은 버리고 예비탄에서 장탄수만큼 소모
                int fresh = Mathf.Min(w.data.magazineSize, w.reserve);
                w.reserve -= fresh;
                w.magazine = fresh;
            }
            _reloading = false;
            if (!HasCharge(w.data, _reloadTac)) PlayWeaponSound(w.data.sounds.reloadEnd);
            if (_model != null) _model.ReloadEnd();
        }

        // ---------------- Inventory ----------------

        // 캠페인 하드코어 (GameRules.ScarceAmmo): 주무기 총은 탄창 하나만 들고 온다 — 예비탄은 탄약 더미·같은 총의 탄으로. 권총·근접무기는 그대로
        public static bool Scarce(WeaponData d) => GameRules.ScarceAmmo && d != null && d.slot == WeaponSlot.Primary && !d.melee && !d.infiniteReserve;

        // 줍는 총에 든 탄 (magazine/reserve < 0 = 씬의 새 총 = 탄창 가득 + 예비탄 0)
        public static int PickupRounds(WeaponData d, int magazine, int reserve) =>
            d == null ? 0 : (magazine >= 0 ? Mathf.Min(magazine, d.magazineSize) : d.magazineSize) + Mathf.Max(0, reserve);

        // 무기를 받는다. 같은 무기면 탄약 보충. 교체된 기존 무기 데이터를 반환 (드롭용, 서버가 판단)
        // 서버에서 원격 플레이어에게 주면 소유자에게 요청하고, 지금 보이는 상태로 교체될 무기를 계산한다
        public WeaponData Give(WeaponData data) => Give(data, -1, -1, out _, out _);

        // magazine/reserve = 줍는 무기에 남은 탄 (-1 = 새 무기, 하드코어 규칙에서만 쓴다).
        // dropMag/dropReserve = 바뀌어 떨어지는 무기에 남은 탄 (서버가 지금 보는 상태 — 떨군 무기가 기억한다)
        public WeaponData Give(WeaponData data, int magazine, int reserve, out int dropMag, out int dropReserve)
        {
            dropMag = dropReserve = -1;
            if (data == null) return null;
            WeaponInstance old = _slots[(int)data.slot];
            WeaponData dropped = old != null && old.data != data ? old.data : null;
            if (dropped != null)
            {
                dropMag = old.magazine;
                dropReserve = old.reserve;
            }
            if (Owner) GiveLocal(data, magazine, reserve);
            else if (IsSpawned && Auth) GiveRpc((sbyte)Db.IndexOf(data), (short)magazine, (short)reserve, false);
            return dropped;
        }

        // 남은 탄 그대로 손에 쥐어 준다 (무기 가방에서 꺼냄 — 하드코어 여부와 무관, 그 슬롯의 무기는 바꿔치기·떨구지 않음). 서버 → 소유자
        public void GiveExact(WeaponData data, int magazine, int reserve)
        {
            if (data == null) return;
            if (Owner) GiveLocal(data, magazine, reserve, true);
            else if (IsSpawned && Auth) GiveRpc((sbyte)Db.IndexOf(data), (short)magazine, (short)reserve, true);
        }

        [Rpc(SendTo.Owner)]
        void GiveRpc(sbyte weapon, short magazine, short reserve, bool exact) => GiveLocal(Db.WeaponAt(weapon), magazine, reserve, exact);

        // 슬롯을 비운다 (무기 가방에 넣음). 들고 있던 슬롯이면 다른 슬롯을 꺼낸다. 서버 → 소유자
        public void RemoveSlot(WeaponSlot slot)
        {
            if (Owner) RemoveSlotLocal((int)slot);
            else if (IsSpawned && Auth) RemoveSlotRpc((byte)slot);
        }

        [Rpc(SendTo.Owner)]
        void RemoveSlotRpc(byte slot) => RemoveSlotLocal(slot);

        void RemoveSlotLocal(int i)
        {
            if (i < 0 || i >= _slots.Length || _slots[i] == null) return;
            if (_current == i) CancelReload();
            _slots[i] = null;
            if (_previous == i) _previous = -1;
            if (_current != i) return;
            _current = -1;
            int other = 1 - i;
            if (_slots[other] != null) Equip((WeaponSlot)other);
            else
            {
                SpawnModel();
                WeaponChanged?.Invoke();
            }
        }

        void GiveLocal(WeaponData data, int magazine = -1, int reserve = -1, bool exact = false)
        {
            if (data == null) return;
            int i = (int)data.slot;
            if (exact)
            {
                var w = new WeaponInstance(data);
                w.magazine = Mathf.Clamp(magazine, 0, data.magazineSize);
                if (!data.infiniteReserve) w.reserve = Mathf.Clamp(reserve, 0, MaxReserve(w));
                _slots[i] = w;
                if (_current == i) _current = -1; // 같은 슬롯 모델 교체
                Equip(data.slot);
                return;
            }
            WeaponInstance old = _slots[i];
            bool scarce = Scarce(data);
            if (old != null && old.data == data)
            {
                if (scarce)
                {
                    // 같은 총: 그 총에 든 탄을 예비탄으로 옮긴다 (지금 탄창은 그대로)
                    old.reserve = Mathf.Min(MaxReserve(old), old.reserve + PickupRounds(data, magazine, reserve));
                    return;
                }
                old.Refill();
                old.reserve = MaxReserve(old);
                return;
            }
            _slots[i] = new WeaponInstance(data);
            if (scarce)
            {
                // 새 총은 탄창 하나만 (떨군 총이면 남아 있던 그대로)
                _slots[i].magazine = magazine >= 0 ? Mathf.Min(magazine, data.magazineSize) : data.magazineSize;
                _slots[i].reserve = reserve >= 0 ? Mathf.Min(reserve, MaxReserve(_slots[i])) : 0;
            }
            else _slots[i].reserve = MaxReserve(_slots[i]);
            if (_current == i) _current = -1; // 같은 슬롯 모델 교체
            Equip(data.slot);
        }

        // 무기를 처음 상태로 (데스매치 부활): 슬롯을 비우고 권총 + primary 를 가득 채워 primary 를 든다. 서버 → 소유자
        public void ResetLoadout(WeaponData primary)
        {
            if (Owner) ResetLoadoutLocal(primary);
            else if (IsSpawned && Auth) ResetLoadoutRpc((sbyte)(primary != null ? Db.IndexOf(primary) : -1));
        }

        [Rpc(SendTo.Owner)]
        void ResetLoadoutRpc(sbyte primary) => ResetLoadoutLocal(Db.WeaponAt(primary));

        void ResetLoadoutLocal(WeaponData primary)
        {
            CancelReload();
            _stowedMelee = null;
            _stunArmed = false;
            _slots[0] = _slots[1] = null;
            _current = _previous = -1;
            GiveLocal(Db.pistol);
            if (primary != null) GiveLocal(primary);
        }

        // 이전 챕터 탄약 (서버 → 소유자)
        public void SetAmmo(WeaponSlot slot, int magazine, int reserve)
        {
            if (Owner) SetAmmoLocal((int)slot, magazine, reserve);
            else if (IsSpawned && Auth) SetAmmoRpc((byte)slot, magazine, reserve);
        }

        [Rpc(SendTo.Owner)]
        void SetAmmoRpc(byte slot, int magazine, int reserve) => SetAmmoLocal(slot, magazine, reserve);

        void SetAmmoLocal(int slot, int magazine, int reserve)
        {
            WeaponInstance w = _slots[slot];
            if (w == null) return;
            w.magazine = Mathf.Clamp(magazine, 0, w.data.magazineSize);
            w.reserve = Mathf.Clamp(reserve, 0, MaxReserve(w));
        }

        // 주무기 예비탄이 최대치(방탄복 여분 포함)보다 적다 — 서버는 복제된 탄약·장비로 판단 (탄약 더미)
        // 주무기·권총 예비탄 중 하나라도 최대치(방탄복 여분 포함)보다 적다 — 서버는 복제된 탄약·장비로 판단 (탄약 더미)
        public bool NeedsAmmo => SlotNeedsAmmo(_slots[0]) || SlotNeedsAmmo(_slots[1]);

        // 예비탄 비율 (근접무기·무한 = 1) — 봇이 탄약 더미로 갈지
        public float AmmoFraction(WeaponSlot slot)
        {
            WeaponInstance w = _slots[(int)slot];
            if (w == null || w.data.melee || w.data.infiniteReserve) return 1f;
            return w.reserve / (float)Mathf.Max(1, MaxReserve(w));
        }

        bool SlotNeedsAmmo(WeaponInstance w) => w != null && !w.data.melee && !w.data.infiniteReserve && w.reserve < MaxReserve(w);

        public bool RefillAmmo()
        {
            if (!NeedsAmmo) return false;
            if (Owner) RefillLocal();
            else if (IsSpawned && Auth) RefillRpc();
            return true;
        }

        [Rpc(SendTo.Owner)]
        void RefillRpc() => RefillLocal();

        void RefillLocal()
        {
            foreach (WeaponInstance w in _slots)
                if (SlotNeedsAmmo(w)) w.reserve = MaxReserve(w);
        }

        public void Equip(WeaponSlot slot)
        {
            if (!Owner) return;
            int i = (int)slot;
            if (i == 1) UpdateDownedSidearm(); // 다운 순간 보조 무기를 꺼내면 근접무기 대신 권총
            if (_slots[i] == null || i == _current) return;
            CancelReload();
            if (_current >= 0) _previous = _current;
            _current = i;
            SpawnModel();
            _drawEnd = Time.time + Current.data.drawTime;
            _hitAt = -1f;
            _swingStart = -9f;
            if (Time.timeSinceLevelLoad > 0.5f) PlayWeaponSound(Current.data.sounds.draw); // 시작 시 기본 무기 지급은 조용히
            WeaponChanged?.Invoke();
        }

        public void SwapToPrevious()
        {
            if (_previous >= 0 && _slots[_previous] != null) Equip((WeaponSlot)_previous);
        }

        public void Cycle(int direction)
        {
            for (int k = 1; k <= _slots.Length; k++)
            {
                int i = ((_current + direction * k) % _slots.Length + _slots.Length) % _slots.Length;
                if (_slots[i] != null)
                {
                    Equip((WeaponSlot)i);
                    return;
                }
            }
        }

        void SpawnModel()
        {
            if (_model != null) Destroy(_model.gameObject);
            _model = null;
            WeaponData d = Current?.data;
            _modelData = d;
            if (d == null || d.modelPrefab == null) return;
            GameObject go = Instantiate(d.modelPrefab, aimPivot);
            go.transform.localPosition = d.holdOffset;
            go.transform.localRotation = Quaternion.identity;
            go.SetActive(!Holstered);
            _model = go.GetComponent<WeaponModel>();
        }

        // ---------------- Network state ----------------

        // 서버가 스폰 직전에 부른다: 지급한 무기를 스폰 메시지의 초기값으로 싣는다
        public void PublishNow() => Publish();

        // 소유자: 총구 각도 + 무기 상태 전송 (값이 바뀔 때만 실제로 보내진다)
        void Publish()
        {
            Vector3 e = aimPivot.rotation.eulerAngles;
            var aim = new AimNet { yaw = e.y, pitch = e.x > 180f ? e.x - 360f : e.x };
            AimNet cur = _aimNet.Value;
            if (Mathf.Abs(Mathf.DeltaAngle(cur.yaw, aim.yaw)) > 0.05f || Mathf.Abs(cur.pitch - aim.pitch) > 0.05f) _aimNet.Value = aim;

            LoadoutNet l = BuildLoadout();
            if (!Same(l, _loadout.Value)) _loadout.Value = l;
        }

        LoadoutNet BuildLoadout()
        {
            WeaponInstance p = _slots[0], s = _slots[1];
            return new LoadoutNet
            {
                primary = (sbyte)(p != null ? Db.IndexOf(p.data) : -1),
                secondary = (sbyte)(s != null ? Db.IndexOf(s.data) : -1),
                current = (sbyte)_current,
                primaryMag = (short)(p != null ? p.magazine : 0),
                primaryReserve = (short)(p != null ? p.reserve : 0),
                secondaryMag = (short)(s != null ? s.magazine : 0),
                secondaryReserve = (short)(s != null ? s.reserve : 0),
                reloading = _reloading,
                tactical = _reloading && _reloadTac,
            };
        }

        static bool Same(in LoadoutNet a, in LoadoutNet b) =>
            a.primary == b.primary && a.secondary == b.secondary && a.current == b.current && a.primaryMag == b.primaryMag &&
            a.primaryReserve == b.primaryReserve && a.secondaryMag == b.secondaryMag && a.secondaryReserve == b.secondaryReserve && a.reloading == b.reloading &&
            a.tactical == b.tactical;

        // 복제된 무기 상태를 로컬 슬롯/모델에 반영 (원격 피어, 그리고 소유권을 넘겨받을 때)
        void SyncFromNet(bool silent)
        {
            LoadoutNet l = _loadout.Value;
            SyncSlot(0, l.primary, l.primaryMag, l.primaryReserve);
            SyncSlot(1, l.secondary, l.secondaryMag, l.secondaryReserve);
            int cur = l.current >= 0 && l.current < _slots.Length && _slots[l.current] != null ? l.current : -1;
            if (cur != _current || (_model == null && cur >= 0) || (_model != null && Current != null && _modelData != Current.data))
            {
                if (_current >= 0) _previous = _current;
                _current = cur;
                SpawnModel();
                if (!silent && Current != null && Time.timeSinceLevelLoad > 0.5f) PlayWeaponSound(Current.data.sounds.draw);
            }
            _reloading = l.reloading;
            if (l.reloading) _reloadTac = l.tactical;
            _seenLoadout = l;
        }

        WeaponData _modelData;

        void SyncSlot(int slot, sbyte weapon, int magazine, int reserve)
        {
            WeaponData d = Db.WeaponAt(weapon);
            if (d == null)
            {
                _slots[slot] = null;
                return;
            }
            if (_slots[slot] == null || _slots[slot].data != d) _slots[slot] = new WeaponInstance(d);
            _slots[slot].magazine = magazine;
            if (!d.infiniteReserve) _slots[slot].reserve = reserve;
        }

        // 원격 피어: 무기 교체/재장전 소리, 총구 각도 보간
        void UpdateRemote(float dt)
        {
            LoadoutNet prev = _seenLoadout;
            LoadoutNet l = _loadout.Value;
            if (!Same(prev, l))
            {
                bool sameWeapon = prev.current == l.current && (l.current == 0 ? prev.primary == l.primary : prev.secondary == l.secondary);
                int prevMag = l.current == 0 ? prev.primaryMag : prev.secondaryMag;
                int mag = l.current == 0 ? l.primaryMag : l.secondaryMag;
                SyncFromNet(false);
                WeaponData d = Current?.data;
                if (d != null && sameWeapon)
                {
                    if (l.reloading && !prev.reloading)
                    {
                        // 원격 재장전 진행도 (팔 클립·총 기울기): 소유자와 같은 길이로 이 피어에서 잰다
                        bool tac = l.tactical && CanTactical(d);
                        float len = ReloadDuration(d, tac);
                        _reloadStart = Time.time;
                        _reloadEnd = Time.time + len;
                        PlayWeaponSound(d.sounds.reloadStart);
                        _remoteMidAt = d.shellReload ? -1f : Time.time + len * InsertAt(d, tac);
                        _remoteChargeAt = !d.shellReload && HasCharge(d, tac) ? Time.time + len * d.arms.Charge(tac).z : -1f;
                        _remotePullAt = !d.shellReload && HasCharge(d, tac) ? Time.time + len * d.arms.Charge(tac).y : -1f;
                        if (_model != null && !d.shellReload) _model.ReloadStart();
                    }
                    if (prev.reloading && mag > prevMag && d.shellReload)
                    {
                        PlayWeaponSound(d.sounds.shellInsert);
                        _reloadStart = Time.time;
                        _reloadEnd = Time.time + d.shellReloadTime;
                    }
                    // 탄창째 교체는 남은 탄보다 적어질 수도 있다 (예비탄이 모자랄 때) → 바뀌기만 하면 끝난 것
                    if (prev.reloading && !l.reloading && (d.shellReload ? mag > prevMag : mag != prevMag))
                    {
                        if (!HasCharge(d, _reloadTac)) PlayWeaponSound(d.sounds.reloadEnd, d.shellReload ? 0.12f : 0f);
                        if (_model != null && !d.shellReload) _model.ReloadEnd();
                    }
                }
                if (!l.reloading) _remoteMidAt = _remoteChargeAt = _remotePullAt = -1f;
            }
            if (_remoteMidAt > 0f && Time.time >= _remoteMidAt)
            {
                _remoteMidAt = -1f;
                if (Current != null) PlayWeaponSound(Current.data.sounds.reloadMid);
                if (_model != null) _model.ReloadMid();
            }
            if (_remotePullAt > 0f && Time.time >= _remotePullAt)
            {
                _remotePullAt = -1f;
                if (Current != null) PlayWeaponSound(Current.data.sounds.chargePull);
            }
            if (_remoteChargeAt > 0f && Time.time >= _remoteChargeAt)
            {
                _remoteChargeAt = -1f;
                if (Current != null) PlayWeaponSound(Current.data.sounds.reloadEnd);
            }

            AimNet a = _aimNet.Value;
            if (!_remoteAimInit)
            {
                _remoteAimInit = true;
                _remoteYaw = a.yaw;
                _remotePitch = a.pitch;
            }
            float k = 1f - Mathf.Exp(-remoteAimSharpness * dt);
            _remoteYaw = Mathf.LerpAngle(_remoteYaw, a.yaw, k);
            _remotePitch = Mathf.Lerp(_remotePitch, a.pitch, k);
            aimPivot.rotation = Quaternion.Euler(_remotePitch, _remoteYaw, 0f);

            _shoveAnim = Mathf.MoveTowards(_shoveAnim, 0f, dt * 4f);
            ApplyShovePose(Current?.data);
        }

        // ---------------- Shove ----------------

        public bool TryShove()
        {
            if (!Owner || Time.time < _nextShoveTime) return false;
            if (Time.time > _shoveChainReset) _shoveChain = 0;
            _shoveChain++;
            _shoveChainReset = Time.time + 1.5f;
            _nextShoveTime = Time.time + (_shoveChain > shoveFatigueCount ? shoveFatigueCooldown : shoveCooldown);
            _shoveAnim = 1f;

            Vector3 forward = Quaternion.Euler(0f, _aimYaw, 0f) * Vector3.forward;
            Vector3 origin = ownerRoot.position + Vector3.up;
            int n = Physics.OverlapSphereNonAlloc(origin + forward * (shoveRange * 0.5f), shoveRange * 0.75f, Overlap, Layers.CharacterMask, QueryTriggerInteraction.Ignore);
            ShovedSet.Clear();
            ShoveTargets.Clear();
            ShoveDirs.Clear();
            Sfx.Play(Sfx.Bank.shoveSwing, origin + forward * 0.5f, 1f, 1f, LocalSound);
            bool hitAny = false;
            Vector3 hitPoint = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                Collider c = Overlap[i];
                if (c.transform.IsChildOf(ownerRoot)) continue;
                var s = c.GetComponentInParent<IShoveable>();
                if (s == null || ShovedSet.Contains(s)) continue;

                // 각도는 대상 루트 기준 (좀비는 팔다리 콜라이더가 여러 개라 첫 콜라이더로 판단하면 들쭉날쭉)
                Vector3 to = (s is Component sr ? sr.transform.position : c.transform.position) - ownerRoot.position;
                to.y = 0f;
                if (to.magnitude > 0.8f && Vector3.Angle(forward, to) > shoveAngle) continue;
                ShovedSet.Add(s);
                Vector3 dir = to.sqrMagnitude > 0.01f ? to.normalized : forward;
                if (Auth) ApplyShove(s, dir, c.bounds.center);
                else if (s is Component sc && Net.IdOf(sc) != Net.NoClient)
                {
                    ShoveTargets.Add(Net.IdOf(sc));
                    ShoveDirs.Add(dir);
                }
                if (!hitAny)
                {
                    hitAny = true;
                    hitPoint = c.bounds.center;
                    Sfx.Play(Sfx.Bank.shoveHit, hitPoint, 1f, 1f, LocalSound);
                }
            }
            if (IsSpawned && Net.IsOnline) ShoveRpc(origin + forward * 0.5f, hitAny, hitPoint, ShoveTargets.ToArray(), ShoveDirs.ToArray());
            Shoved?.Invoke();
            return true;
        }

        // 서버: 밀치기 적용 (경직/구출) + 감염자에게 작은 피해
        void ApplyShove(IShoveable s, Vector3 dir, Vector3 point)
        {
            s.Shove(dir, ownerRoot.gameObject);
            if (s is IDamageable dmg && GameRules.Hostile(team, dmg, ownerRoot))
                dmg.TakeDamage(new DamageInfo
                {
                    amount = shoveDamage,
                    type = DamageType.Shove,
                    point = point,
                    direction = dir,
                    attacker = ownerRoot.gameObject,
                    attackerTeam = team,
                });
        }

        [Rpc(SendTo.NotMe)]
        void ShoveRpc(Vector3 swingPoint, bool hit, Vector3 hitPoint, ulong[] targets, Vector3[] dirs)
        {
            _shoveAnim = 1f;
            Sfx.Play(Sfx.Bank.shoveSwing, swingPoint);
            if (hit) Sfx.Play(Sfx.Bank.shoveHit, hitPoint);
            if (!IsServer) return;
            for (int i = 0; i < targets.Length && i < dirs.Length; i++)
            {
                NetworkObject no = Net.Find(targets[i]);
                var s = no != null ? no.GetComponent<IShoveable>() : null;
                // 너무 먼 대상은 무시 (지연 여유 포함)
                if (s == null || (no.transform.position - ownerRoot.position).sqrMagnitude > (shoveRange + 2f) * (shoveRange + 2f)) continue;
                ApplyShove(s, dirs[i], no.transform.position + Vector3.up);
            }
        }
    }
}
