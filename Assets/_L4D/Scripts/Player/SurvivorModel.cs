using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 외부 휴머노이드 모델(아바타)을 생존자 표현으로 입히고 절차적으로 움직인다. 슬롯별 모델 = GameDatabase.survivorModels.
    // 프리미티브 몸은 렌더러만 끈다 (조준 피벗·아이템·손전등·콜라이더는 그대로라 게임 규칙은 변하지 않음).
    //
    // 매 프레임: 이동 클립 재생(SurvivorAnimator, DB 에 클립 세트가 있을 때) 또는 바인드 자세 → 다리를 이동 방향으로 돌리고 상체는 되돌림
    //          → (다운·사망·제압·파쿠르는 바인드 쪽으로 섞어 절차 자세) → 골반 높이/기울기 → 척추·목·머리 FK (조준 따라 비틀기, 월드 축이라 리그와 무관)
    //          → 다리 2본 IK (클립 발 + 지면 높이 / 절차 보폭) → 조준 피벗을 오른쪽 어깨로 → 팔 2본 IK (무기 팔 클립에서 구운 손 자세 / 아이템 / 소생 대상)
    // 무기 손가락은 무기 팔 클립(팔 레이어), 그 밖의 손가락은 초기화 때 머슬로 만든 쥔/편 자세. 모든 피어가 복제된 상태로 같은 계산을 한다 (네트워크 전송 없음).
    [DefaultExecutionOrder(120)] // WeaponHandler(100) 가 총 방향을 정한 뒤, HUD(200) 앞
    public class SurvivorModel : MonoBehaviour
    {
        public SurvivorMotor motor;
        public SurvivorHealth health;
        public WeaponHandler weapons;
        public SurvivorVisual visual;
        public Interactor interactor;
        public SurvivorItems items;

        [Header("Gait")]
        public float lean = 1f;
        public float crouchDrop = 0.36f;
        [Header("Clip Gait (차분하게 땅에 붙은 걸음)")]
        [Tooltip("달리기 속도에서 걷기 클립을 섞는 정도 (체공·바운스가 줄어든다)")]
        [Range(0f, 1f)] public float groundedGait = 1f;
        [Tooltip("이동 중 골반이 평균보다 위로 튀는 흔들림을 남기는 비율")]
        [Range(0f, 1f)] public float hipBobKeep = 0.2f;
        [Tooltip("이동 중 골반이 디딜 때 아래로 꺼지는 흔들림을 남기는 비율 (낮출수록 다리가 펴진다 → movingCrouch 로 여유)")]
        [Range(0f, 1f)] public float hipDipKeep = 0.5f;
        [Tooltip("이동 중 골반을 낮추는 양 (m) — 발은 바닥에 붙어 있으므로 무릎이 굽는다")]
        public float movingCrouch = 0.08f;
        [Tooltip("스윙하는 발이 4cm 위로 드는 높이를 남기는 비율 (낮을수록 무릎을 덜 들고 낮게)")]
        [Range(0f, 1f)] public float footLiftKeep = 0.35f;
        [Tooltip("척추·목·머리의 출렁임을 걸러내는 비율 (평균 기울기는 유지)")]
        [Range(0f, 1f)] public float upperBodyCalm = 0.8f;
        [Tooltip("이동 중 총(조준 피벗) 높이의 출렁임을 걸러내는 비율 — 손은 총을 따라간다")]
        [Range(0f, 1f)] public float gunSteady = 0.75f;

        [Tooltip("조준 피벗의 오른쪽 어깨 관절 기준 위치 (몸통 좌표: x 오른쪽, y 위, z 앞). 0 = 모든 총의 정렬 기준이 오른쪽 어깨 관절 (GunAlignment)")]
        public Vector3 shoulderToPivot = Vector3.zero;

        [Header("Prone (등을 대고 발 쪽 조준)")]
        [Tooltip("등을 댔을 때 상체를 일으키는 각도 (작을수록 가슴이 바닥에 붙는다). 바꾸면 동작 클립을 다시 구울 것")]
        public float supineCrunch = 20f;
        [Tooltip("등을 댔을 때 총(조준 피벗)을 들어 올리는 높이 m — 손은 총을 따라 배 위로 올라온다")]
        public float supineGunLift = 0.22f;
        [Tooltip("등을 댔을 때 총을 오른쪽 어깨에서 가슴 가운데 쪽으로 옮기는 비율")]
        [Range(0f, 1f)] public float supineGunCenter = 0.6f;

        // 카메라 가림 처리가 렌더러 목록을 다시 모으도록 (모델이 바뀌면 증가)
        public static int RendererVersion { get; private set; }

        GameObject _model;
        Animator _anim;
        Transform _hips, _spine, _chest, _upperChest, _neck, _head;
        readonly Transform[] _upperLeg = new Transform[2], _lowerLeg = new Transform[2], _foot = new Transform[2];
        readonly Transform[] _upperArm = new Transform[2], _lowerArm = new Transform[2], _hand = new Transform[2];
        readonly Transform[] _middle = new Transform[2], _index = new Transform[2], _little = new Transform[2];
        // 0 = 왼쪽, 1 = 오른쪽
        readonly List<Transform> _bones = new List<Transform>();
        readonly List<Quaternion> _bindRot = new List<Quaternion>();
        readonly List<Vector3> _bindPos = new List<Vector3>();
        readonly List<Transform> _fingers = new List<Transform>();
        readonly List<Quaternion> _fingerOpen = new List<Quaternion>(), _fingerGrip = new List<Quaternion>();
        int _leftFingers; // _fingers 앞쪽의 왼손 손가락 수
        Vector3 _hipsFwdLocal = Vector3.forward; // 골반 뼈 기준 몸 앞쪽 (누운 자세에서 무릎이 굽는 방향)

        // 상호작용 손짓 (Interactor.GetGesture — 잡기·누르기·장치 조작): 왼손 목표·상체 숙임·무릎 굽힘. 각 피어가 복제된 손짓으로 같은 자세
        float _gW, _gPhase, _gCrouch, _gGrip, _gLean;
        Vector3 _gPoint;
        InteractMotion _gKind;
        readonly Quaternion[] _footRelRoot = new Quaternion[2];
        float _footHeight, _legLength, _palmLength;
        Vector3 _hipsBindLocal;

        // 부드럽게 바뀌는 상태
        float _phase, _speed, _crouch, _air, _grip;
        // 다운 계열·파쿠르: 상태 가중치(…S, 판단·손 IK 용) → 동작 클립이 있으면 클립으로, 없으면 절차 자세 가중치(_down 등, 그리기 용)로
        float _down, _dead, _pinned, _downS, _deadS, _pinnedS;
        // 파쿠르 자세 가중치 (진행도에서 계산, 끝나면 서서히 0) + 마지막 동작의 손 짚는 점/방향. _vaultHand 는 손 IK 전용(상태)
        float _vault, _vaultHand, _mantle, _mantleT, _slide, _vaultS, _mantleS, _slideS, _vaultT;
        // 뛰어들기: 공중(몸을 눕혀 날아감) / 엎드림 / 일어서며 무릎 꿇기
        // 상태 가중치(_diveS/_proneS/_getUpS = 단계에서 계산) → 동작 클립이 있으면 클립으로, 없으면 절차 자세 가중치(_dive/_proneW/_kneel)로
        float _dive, _proneW, _kneel;
        float _diveS, _proneS, _kneelS, _getUpS, _getUpT, _proneAim;
        float Lie => Mathf.Max(_dive, _proneW);
        float LieState => Mathf.Max(_diveS, _proneS);
        // 동작 클립 재생 비율 (발 고정·다리 비틀기를 끈다)
        float _actionW;
        bool ClipsOn => _animator != null && _animator.IsValid && !ForceProcedural;
        bool DiveClips => ClipsOn && _animator.HasDiveClips;
        bool ParkourClips => ClipsOn && _animator.HasParkourClips;
        bool DownClips => ClipsOn && _animator.HasDownClips;
#if UNITY_EDITOR || DEBUG
        // 동작 클립 굽기(DevTools.BakeActionClips): 내 생존자의 자세 가중치·조준 각을 고정해 절차 자세를 그대로 재현한다
        // (…T 는 진행도, 음수 = 그 동작 아님)
        public struct BakePose { public bool on; public float dive, prone, getUpT, aimYaw, vaultT, mantleT, slide, down, dead, pinned; }
        public static BakePose Bake;
        // 디버그: 다음 프레임 클립 평가 직후(보정 전) 자세
        public static bool DebugCaptureNext;
        public static HumanPose DebugPose;
        Survivor _owner;
        bool Baking
        {
            get
            {
                if (!Bake.on) return false;
                if (_owner == null) _owner = GetComponent<Survivor>();
                return _owner != null && _owner == Survivor.Local;
            }
        }
#else
        bool Baking => false;
#endif
        // 엎드림 조준: 다리는 그대로 두고 상체가 몸 긴 축으로 구른다 (도, + = 오른쪽을 보며 모로 → ±180 = 등을 대고 발 쪽으로 겨눔)
        float _proneRoll, _pelvisRoll, _supine, _supineS;
        float _airShare; // 누운 자세 중 공중(뛰어듦) 비율 — 구르기 축·골반 몫
        Vector3 _headFaceLocal;
        // 클립 재생 (SurvivorAnimator): 다리 방향 비틀기, 제자리 회전 속도, 무기 팔 클립, 발 지면 보정
        SurvivorAnimator _animator;
        SurvivorAnimSet _animSet;
        int _setVersion;
        float _moveAngle;
        // 차분한 걸음 값: 세트가 정하면(overrideGait) 세트 값, 아니면 위 Clip Gait 컴포넌트 값. DevTools.Gait 로 조정하면 컴포넌트 값
        public static bool UseComponentGait;
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetGaitStatic() => UseComponentGait = false;
        readonly SurvivorAnimSet.Gait _componentGait = new SurvivorAnimSet.Gait();
        public SurvivorAnimSet.Gait CurrentGait => G;
        SurvivorAnimSet.Gait G
        {
            get
            {
                if (!UseComponentGait && _animSet != null && _animSet.overrideGait) return _animSet.gait;
                SurvivorAnimSet.Gait g = _componentGait;
                g.grounded = groundedGait; g.hipBobKeep = hipBobKeep; g.hipDipKeep = hipDipKeep; g.movingCrouch = movingCrouch;
                g.footLiftKeep = footLiftKeep; g.upperBodyCalm = upperBodyCalm; g.gunSteady = gunSteady;
                return g;
            }
        }
        Quaternion _chestBindRel = Quaternion.identity;
        float _warp, _yawRate, _lastYaw, _reloadBlend, _pelvisDrop;
        bool _backward, _gunPose;
        readonly float[] _footOffset = new float[2];
        readonly Vector3[] _clipFoot = new Vector3[2];
        readonly Quaternion[] _clipFootRot = new Quaternion[2];
        // 발 고정: 클립 발이 땅에 닿으면(낮고 느림) 그 자리에 묶어 미끄러지지 않게, 들리거나 다리가 늘어나면 풀며 클립 발로 섞어 돌아간다
        readonly Vector3[] _lockPos = new Vector3[2], _prevClipFoot = new Vector3[2];
        readonly bool[] _locked = new bool[2];
        readonly float[] _lockW = new float[2];
        // 차분한 걸음: 골반 높이 평균, 상체 뼈 회전 평균, 이동 비율
        float _hipsAvgY, _calmMoving, _pivotAvgY;
        bool _calmInit;
        readonly Quaternion[] _calmRot = new Quaternion[5];
        // 테스트 표시: 왼손 목표 (총 기준 비율, 총 로컬 좌표, IK 후 오차)
        float _dbgLeftW, _dbgLeftErr;
        Vector3 _dbgLeftGun;
        Vector3 _pkHand, _pkDir = Vector3.forward;
        Vector3 _moveDir = Vector3.forward, _lastVel, _accel;
        Vector2 _lean;

        public bool HasModel => _model != null;
        // 상체·머리를 총구 위아래와 상관없이 수평으로 (메인 화면: 총을 내려도 고개를 들고 카메라를 봄 — 내 화면만)
        public bool LevelGaze { get; set; }
        // 지금 입힌 모델 프리팹 (Survivor 가 같은 모델이면 다시 만들지 않는다)
        public GameObject Prefab { get; private set; }
        public Animator Animator => _anim;
        // 발 뼈 (0 = 왼쪽) / 바인드 자세의 발목 높이 (측정·테스트용)
        public Transform Foot(int s) => _model != null ? _foot[s] : null;
        public Transform Hand(int s) => _model != null ? _hand[s] : null;
        public float FootHeight => _footHeight;
        // 클립으로 움직이는 중 (아니면 절차 애니) / 발 디딘 횟수 (발소리를 클립 발에 맞춘다)
        public bool Animated => _animator != null && _animator.IsValid && !ForceProcedural;
        public bool AnimDirectional => Animated && _animator.Directional;
        // 테스트용: 클립이 있어도 절차 애니로 / 클립 그대로(차분한 걸음 보정 끔) (DevTools.AnimMode, 비교 측정)
        public static bool ForceProcedural, RawClips;
        public Transform Hips => _model != null ? _hips : null;
        public Transform Head => _model != null ? _head : null; // 이름표 자리 (로비 PvpLobbyStage)
        // 휴머노이드 뼈 (인벤토리 화면의 장비 자리 — InventoryView). 모델이 없으면 null
        public Transform Bone(HumanBodyBones b) => _model != null && _anim != null ? _anim.GetBoneTransform(b) : null;
        public int StepCount => Animated ? _animator.Steps : 0;
        public float StepMoving => Animated ? _animator.Moving : 0f;
        public string AnimInfo => Animated
            ? $"{_animator.Describe()} warp={_warp:F0} back={_backward} proc={ProceduralWeight:F2} gunPose={_gunPose} reload={_reloadBlend:F2} foot=({_footOffset[0]:F2},{_footOffset[1]:F2}) pelvis={_pelvisDrop:F2} lock=({_lockW[0]:F1},{_lockW[1]:F1}) clipFootL={(_model != null ? transform.InverseTransformPoint(_clipFoot[0]) : Vector3.zero):F2} " +
              $"reloadP={(weapons != null ? weapons.ReloadProgress : 0f):F2} tac={(weapons != null && weapons.TacticalReload)} leftGunW={_dbgLeftW:F2} leftInGun={_dbgLeftGun:F2} leftErr={_dbgLeftErr:F3}"
            : "procedural";
        // 클립 대신 절차 자세를 쓰는 비율 (다운·사망·제압·파쿠르)
        float ProceduralWeight => Mathf.Max(Mathf.Max(Mathf.Max(_down, _pinned), Mathf.Max(_vault, Mathf.Max(_mantle, _slide))), Mathf.Max(Lie, _kneel));

        // ---------------- 적용 ----------------

        public void Apply(GameObject prefab)
        {
            Prefab = prefab;
            _partRenderers.Clear();
            if (_animator != null) _animator.Destroy();
            _animator = null;
            _props?.Clear();
            _props = null;
            if (_model != null) Destroy(_model);
            _model = null;
            if (prefab == null) { SetPrimitives(true); return; }

            _model = Instantiate(prefab, transform);
            _model.name = "HumanoidModel";
            _model.transform.localPosition = Vector3.zero;
            _model.transform.localRotation = Quaternion.identity;
            _anim = _model.GetComponent<Animator>();
            if (_anim == null || _anim.avatar == null || !_anim.avatar.isHuman)
            {
                Destroy(_model);
                _model = null;
                SetPrimitives(true);
                return;
            }
            _anim.enabled = false;
            CacheBones();
            SetPrimitives(false);
            CacheParts();
            SetParts(_partFlips);
            RendererVersion++;
            // 이동 클립 세트가 있으면 클립 재생 (손가락 자세를 머슬로 만든 뒤에 Animator 를 켠다)
            CreateAnimator();
        }

        // 켜고 끌 수 있는 부품 (SurvivorLook.Parts) — 렌더러와 프리팹 기본 상태
        readonly List<(Renderer r, int part, bool on)> _partRenderers = new List<(Renderer, int, bool)>();
        uint _partFlips;

        void CacheParts()
        {
            _partRenderers.Clear();
            foreach (Renderer r in _model.GetComponentsInChildren<Renderer>(true))
            {
                int part = SurvivorLook.PartOf(r.transform, _model.transform);
                if (part >= 0) _partRenderers.Add((r, part, r.enabled && SurvivorLook.ActiveUnder(r.transform, _model.transform)));
            }
        }

        // 부품 뒤집기 (기본에서 켜고 끈 것 — 플레이어가 고른 외형). 꺼진 채 저장된 부품(멀티캠의 바람막이 등)도 켤 수 있다.
        // 부품 단위로: 켬 = 각 렌더러의 기본 상태 (부품 안에 원래 꺼져 있던 보조 구체 등은 그대로 꺼짐), 끔 = 모두 끔
        public void SetParts(uint flips)
        {
            _partFlips = flips;
            uint partOn = 0; // 부품의 기본 상태 (렌더러 하나라도 보이면 켜짐 — SurvivorLook.PartsIn 과 같은 규칙)
            foreach ((Renderer r, int part, bool on) p in _partRenderers)
                if (p.on) partOn |= 1u << p.part;
            bool changed = false;
            foreach ((Renderer r, int part, bool on) p in _partRenderers)
            {
                if (p.r == null) continue;
                bool partDefault = (partOn & (1u << p.part)) != 0;
                bool show = partDefault != ((flips & (1u << p.part)) != 0) && (p.on || !partDefault);
                if (show)
                {
                    for (Transform t = p.r.transform; t != null && t != _model.transform; t = t.parent)
                        if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
                }
                if (p.r.enabled != show) { p.r.enabled = show; changed = true; }
            }
            if (changed) RendererVersion++;
        }

        void CreateAnimator()
        {
            _setVersion = SurvivorAnimSet.Version;
            SurvivorAnimSet set = SurvivorAnimSet.Active;
            _animSet = set != null && set.IsValid ? set : null;
            if (_animSet != null) _animator = new SurvivorAnimator(_anim, set, _legLength, name);
        }

        // 비교용으로 클립 세트를 바꾸면 그래프를 새로 만든다 (팔 클립은 다음 UpdateArmLayer 가 다시 붙인다)
        void RebuildAnimator()
        {
            if (_animator != null) _animator.Destroy();
            _animator = null;
            CreateAnimator();
        }

        void OnDestroy()
        {
            if (_animator != null) _animator.Destroy();
            _props?.Clear();
        }

        // 장전 소품 (재장전 애니메이션 동안 손에 드는 탄창·산탄 — WeaponArmPose.reloadProps). 손 IK 뒤에
        ReloadPropDriver _props;

        void UpdateReloadProps()
        {
            if (_model == null || weapons == null) return;
            if (_props == null) _props = new ReloadPropDriver(_model.transform);
            WeaponData d = weapons.Current != null ? weapons.Current.data : null;
            bool reloading = weapons.IsReloading && !weapons.Holstered && _deadS < 0.5f;
            _props.Update(d != null ? d.arms : null, weapons.Model, reloading ? weapons.ReloadProgress : -1f, _hand, _middle, _index, _little, _palmLength, true,
                weapons.Current != null ? weapons.Current.magazine : -1, d != null ? d.magazineSize : -1, weapons.TacticalReload);
        }

        // 프리미티브 몸 렌더러 (조준 피벗 아래 = 아이템/손전등은 유지)
        void SetPrimitives(bool on)
        {
            if (visual == null || visual.model == null) return;
            foreach (Renderer r in visual.model.GetComponentsInChildren<Renderer>(true))
                if (weapons == null || !r.transform.IsChildOf(weapons.aimPivot)) r.enabled = on;
        }

        Transform B(HumanBodyBones b) => _anim.GetBoneTransform(b);

        void CacheBones()
        {
            _hips = B(HumanBodyBones.Hips);
            if (_hips != null) _hipsFwdLocal = Quaternion.Inverse(_hips.rotation) * transform.forward; // 막 입힌 바인드 자세 = 몸 앞
            _spine = B(HumanBodyBones.Spine);
            _chest = B(HumanBodyBones.Chest);
            _upperChest = B(HumanBodyBones.UpperChest);
            _neck = B(HumanBodyBones.Neck);
            _head = B(HumanBodyBones.Head);
            _upperLeg[0] = B(HumanBodyBones.LeftUpperLeg); _upperLeg[1] = B(HumanBodyBones.RightUpperLeg);
            _lowerLeg[0] = B(HumanBodyBones.LeftLowerLeg); _lowerLeg[1] = B(HumanBodyBones.RightLowerLeg);
            _foot[0] = B(HumanBodyBones.LeftFoot); _foot[1] = B(HumanBodyBones.RightFoot);
            _upperArm[0] = B(HumanBodyBones.LeftUpperArm); _upperArm[1] = B(HumanBodyBones.RightUpperArm);
            _lowerArm[0] = B(HumanBodyBones.LeftLowerArm); _lowerArm[1] = B(HumanBodyBones.RightLowerArm);
            _hand[0] = B(HumanBodyBones.LeftHand); _hand[1] = B(HumanBodyBones.RightHand);
            _middle[0] = B(HumanBodyBones.LeftMiddleProximal); _middle[1] = B(HumanBodyBones.RightMiddleProximal);
            _index[0] = B(HumanBodyBones.LeftIndexProximal); _index[1] = B(HumanBodyBones.RightIndexProximal);
            _little[0] = B(HumanBodyBones.LeftLittleProximal); _little[1] = B(HumanBodyBones.RightLittleProximal);

            _bones.Clear(); _bindRot.Clear(); _bindPos.Clear();
            // 골반의 조상(Armature/root 같은 비휴머노이드 뼈)도 포함: HumanPoseHandler 가 건드릴 수 있다
            for (Transform t = _hips.parent; t != null && t != _model.transform; t = t.parent)
            {
                _bones.Add(t);
                _bindRot.Add(t.localRotation);
                _bindPos.Add(t.localPosition);
            }
            for (int i = 0; i < (int)HumanBodyBones.LastBone; i++)
            {
                Transform t = B((HumanBodyBones)i);
                if (t == null || IsFinger((HumanBodyBones)i)) continue;
                _bones.Add(t);
                _bindRot.Add(t.localRotation);
                _bindPos.Add(t.localPosition);
            }
            _hipsBindLocal = _hips.localPosition;
            for (int s = 0; s < 2; s++)
                _footRelRoot[s] = Quaternion.Inverse(transform.rotation) * _foot[s].rotation;
            _headFaceLocal = Quaternion.Inverse(_head.rotation) * transform.forward;
            _footHeight = transform.InverseTransformPoint(_foot[1].position).y;
            _legLength = Vector3.Distance(_upperLeg[1].position, _lowerLeg[1].position) + Vector3.Distance(_lowerLeg[1].position, _foot[1].position);
            _palmLength = _middle[1] != null ? Vector3.Distance(_hand[1].position, _middle[1].position) * 0.85f : 0.07f;
            // 무기 팔 자세의 "몸 기준" 좌표: 가슴 뼈 위치 + (가슴이 바인드에서 돈 만큼 돌린) 몸 방향 — 빌더의 굽기와 같은 규칙
            _chestBindRel = Quaternion.Inverse(transform.rotation) * _chest.rotation;

            BuildFingerPoses();
        }

        static bool IsFinger(HumanBodyBones b) => b >= HumanBodyBones.LeftThumbProximal && b <= HumanBodyBones.RightLittleDistal;

        // 손가락: 머슬로 편 손 / 쥔 손 두 자세를 만들어 로컬 회전으로 저장
        void BuildFingerPoses()
        {
            _fingers.Clear(); _fingerOpen.Clear(); _fingerGrip.Clear();
            _leftFingers = 0;
            for (int i = (int)HumanBodyBones.LeftThumbProximal; i <= (int)HumanBodyBones.RightLittleDistal; i++)
            {
                Transform t = B((HumanBodyBones)i);
                if (t == null) continue;
                _fingers.Add(t);
                if (i < (int)HumanBodyBones.RightThumbProximal) _leftFingers++;
            }
            if (_fingers.Count == 0) return;
            var handler = new HumanPoseHandler(_anim.avatar, _model.transform);
            var pose = new HumanPose();
            handler.GetHumanPose(ref pose);
            float[] baseMuscles = (float[])pose.muscles.Clone();
            string[] names = HumanTrait.MuscleName;

            void Record(List<Quaternion> into, float stretch, float thumb)
            {
                pose.muscles = (float[])baseMuscles.Clone();
                for (int m = 0; m < names.Length; m++)
                {
                    string n = names[m];
                    if (!n.Contains("Stretched")) continue;
                    if (!(n.StartsWith("Left ") || n.StartsWith("Right "))) continue;
                    if (!(n.Contains("Thumb") || n.Contains("Index") || n.Contains("Middle") || n.Contains("Ring") || n.Contains("Little"))) continue;
                    pose.muscles[m] = n.Contains("Thumb") ? thumb : stretch;
                }
                handler.SetHumanPose(ref pose);
                foreach (Transform t in _fingers) into.Add(t.localRotation);
            }
            Record(_fingerOpen, 0.15f, 0.2f);
            Record(_fingerGrip, -0.75f, -0.2f);
            // 손가락 외의 본을 바인드로 되돌린다
            RestoreBind();
            handler.Dispose();
        }

        void RestoreBind()
        {
            for (int i = 0; i < _bones.Count; i++)
            {
                _bones[i].localRotation = _bindRot[i];
                _bones[i].localPosition = _bindPos[i];
            }
        }

        // ---------------- 매 프레임 ----------------

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_LateUpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.SurvivorModel.LateUpdate");
        void LateUpdate() { using (s_LateUpdateMarker.Auto()) LateUpdateBody(); }

        void LateUpdateBody()
        {
            if (_model == null || motor == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (_setVersion != SurvivorAnimSet.Version) RebuildAnimator();

            UpdateState(dt);
            UpdateGesture();

            Vector3 up = Vector3.up, fwd = transform.forward, right = transform.right;
            Vector3 groundPos = transform.position;

            // 클립 재생 → 다리 방향 → 절차 상태(다운·사망·제압·파쿠르)는 바인드 쪽으로 섞는다. 클립이 없으면 바인드에서 전부 절차
            bool animated = Animated;
            float proc = animated ? ProceduralWeight : 1f;
            if (animated)
            {
                UpdateArmLayer(dt);
                _animator.Evaluate(AnimState(), dt);
#if UNITY_EDITOR || DEBUG
                if (DebugCaptureNext && Baking == false && GetComponent<Survivor>() == Survivor.Local) { DebugCaptureNext = false; DebugPose = new HumanPose(); CaptureHumanPose(ref DebugPose); }
#endif
                CalmUpperBody(dt, proc);
                WarpLegs(dt, proc);
                if (proc > 0.001f) BlendToBind(proc);
                FootGround(groundPos, dt, proc);
                CalmHips(dt);
            }
            else RestoreBind();

            // 골반: 앉기/걸음 바운스/다운 (클립 재생 중엔 클립이 정하고, 지면 보정만큼 내린다)
            float bob = _speed > 0.3f && _air < 0.5f ? (0.5f + 0.5f * Mathf.Cos(_phase * 2f)) * Mathf.Clamp01(_speed / 6f) * 0.045f * proc : 0f;
            Vector3 hipsPos = _hips.position + up * (-_crouch * crouchDrop * proc - bob + _pelvisDrop * (1f - proc) - _gCrouch);
            // 총구 방향 (몸 기준). 엎드림은 ±180 전체를 쓴다
            float aimYaw = 0f, aimPitch = 0f, aimYawFull = 0f;
            float lie = Lie, stand = 1f - Mathf.Max(LieState, _getUpS * 0.7f);
            if (weapons != null && weapons.aimPivot != null && _downS < 0.5f && _deadS <= 0f)
            {
                Vector3 e = weapons.aimPivot.rotation.eulerAngles;
                aimYawFull = Mathf.DeltaAngle(transform.eulerAngles.y, e.y);
#if UNITY_EDITOR || DEBUG
                if (Baking) aimYawFull = Bake.aimYaw;
#endif
                aimYaw = Mathf.Clamp(aimYawFull, -70f, 70f);
                aimPitch = LevelGaze ? 0f : Mathf.Clamp(Mathf.DeltaAngle(0f, e.x), -60f, 60f);
            }
            UpdateProneRoll(aimYawFull, dt);
            // 상호작용 손짓: 내린 총 대신 손이 가는 곳으로 상체를 숙이고 돌린다
            if (_gW > 0f)
            {
                Vector3 to = _gPoint - (_chest != null ? _chest.position : transform.position + up * 1.3f);
                float horiz = new Vector2(to.x, to.z).magnitude;
                // 아래로 향한 만큼 + 멀수록 앞으로 더 숙여 손을 뻗는다 (E 는 2m 안팎에서 누르므로 팔만으로는 안 닿는다)
                float leanPitch = Mathf.Clamp(Mathf.Atan2(-to.y, Mathf.Max(horiz, 0.25f)) * Mathf.Rad2Deg * 0.75f + Mathf.Clamp((horiz - 0.45f) * 22f, 0f, 22f), -15f, 55f);
                float leanYaw = Mathf.Clamp(Mathf.DeltaAngle(transform.eulerAngles.y, Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg) * 1.1f, -60f, 60f); // 가슴이 대상을 보게 (뻗는 왼손이 몸을 가로지르지 않게)
                aimPitch = Mathf.Lerp(aimPitch, leanPitch, _gW);
                _gLean = leanPitch * _gW;
                aimYaw = Mathf.Lerp(aimYaw, leanYaw, _gW);
            }

            // 다운: 주저앉아 뒤로 기댐 / 사망: 옆으로 누움 / 헌터 제압: 등을 대고 누움
            float sitDrop = _hips.position.y - groundPos.y - 0.22f;
            hipsPos += up * (-sitDrop * Mathf.Max(_down, _pinned));
            // 뛰어넘기: 골반을 낮춰 장애물 위를 스치듯 / 슬라이딩: 바닥 가까이 주저앉아 미끄러짐
            hipsPos += up * (-0.42f * _vault);
            hipsPos.y = Mathf.Lerp(hipsPos.y, groundPos.y + 0.4f, _slide);
            // 엎드림: 골반을 바닥 가까이, 몸통이 캡슐 위에 오도록 조금 뒤로 / 일어서는 중: 무릎 꿇은 높이를 거쳐 선다
            hipsPos = Vector3.Lerp(hipsPos, groundPos + up * 0.2f - fwd * 0.2f, _proneW);
            hipsPos.y = Mathf.Lerp(hipsPos.y, groundPos.y + 0.55f, _kneel * (1f - _proneW));
            _hips.position = hipsPos;
            Quaternion hipTilt = Quaternion.AngleAxis(-55f * _down * (1f - _dead) - 80f * _pinned, right) * Quaternion.AngleAxis(-80f * _dead, fwd);
            // 뛰어넘기 = 짚는 왼손 쪽으로 기울고 앞으로 숙임 / 올라서기 = 벽 쪽으로 숙임 / 슬라이딩 = 뒤로 젖힘
            hipTilt = Quaternion.AngleAxis(18f * _vault + 22f * _mantle - 32f * _slide, right) * Quaternion.AngleAxis(20f * _vault, fwd) * hipTilt;
            // 뛰어들기 = 앞으로 눕혀 날아감(72°) / 엎드림 = 배를 깔고(88°) / 무릎 꿇기 = 약간 숙임
            Quaternion lieTilt = Quaternion.AngleAxis(Mathf.Max(72f * _dive, 88f * _proneW) + 20f * _kneel * (1f - _proneW), right);
            hipTilt = lieTilt * hipTilt;
            // 엎드려 옆/뒤를 겨누면 골반도 몸 긴 축으로 함께 구른다 (나머지는 척추가). 공중은 기울어진 몸 긴 축(머리 방향)으로 — 머리 높이가 구르기와 무관
            hipTilt = Quaternion.AngleAxis(_pelvisRoll, Vector3.Slerp(fwd, lieTilt * up, _airShare)) * hipTilt;
            // 이동 관성 기울기 (가속도 방향으로) + 앉은 자세 숙임
            hipTilt = Quaternion.AngleAxis(_lean.x * Mathf.Lerp(0.5f, 1f, proc) + _crouch * 12f * proc, right) * Quaternion.AngleAxis(_lean.y * Mathf.Lerp(0.5f, 1f, proc), fwd) * hipTilt;
            _hips.rotation = hipTilt * _hips.rotation;
            Vector3 bodyUp = hipTilt * up, bodyFwd = hipTilt * fwd, bodyRight = hipTilt * right;

            // 척추 비틀기/숙이기: 총구 방향을 몸이 따라간다 (조준 좌우는 상체가, 위아래는 상체 일부 + 머리)
            Twist(_spine, bodyUp, bodyRight, aimYaw * 0.25f * stand, aimPitch * 0.15f * stand);
            Twist(_chest, bodyUp, bodyRight, aimYaw * 0.25f * stand, aimPitch * 0.15f * stand);
            if (_upperChest != null) Twist(_upperChest, bodyUp, bodyRight, aimYaw * 0.2f * stand, aimPitch * 0.1f * stand);
            if (_gW > 0f)
            {
                // 손짓: 허리·가슴을 더 숙여 어깨를 대상 쪽으로 (조준 비틀기는 상체에 40% 만 주므로), 고개는 덜 숙이게 되돌림
                Twist(_spine, bodyUp, bodyRight, 0f, _gLean * 0.3f * stand);
                Twist(_chest, bodyUp, bodyRight, 0f, _gLean * 0.3f * stand);
            }
            if (lie > 0f) ProneUpperBody(aimYawFull, lie, bodyRight);
            Twist(_neck, bodyUp, bodyRight, aimYaw * 0.1f * stand, (aimPitch * 0.2f + 14f * _slide - 8f * _vault - _gLean * 0.35f) * stand);
            Twist(_head, bodyUp, bodyRight, aimYaw * 0.1f * stand, (aimPitch * 0.3f + 12f * _slide) * stand);
            if (lie > 0f) LookHead(lie);
            if (_slide > 0f) Twist(_chest, bodyUp, bodyRight, 0f, 10f * _slide);

            Legs(groundPos, fwd, right, up, animated, proc);

            // 총이 매달린 조준 피벗을 실제 오른쪽 어깨로 (모든 피어에서 같은 표현 계산)
            if (weapons != null && weapons.aimPivot != null)
            {
                Vector3 sh = _upperArm[1].position;
                Vector3 pivot = sh + bodyRight * shoulderToPivot.x + bodyUp * shoulderToPivot.y + bodyFwd * shoulderToPivot.z;
                // 등을 대고 발 쪽을 겨누면 총을 가슴 가운데 위로 들어 배 위로 겨눈다 (바닥 옆구리에 붙어 다리에 묻히지 않게)
                if (_supineS > 0f)
                {
                    Vector3 mid = (_upperArm[0].position + _upperArm[1].position) * 0.5f;
                    pivot = Vector3.Lerp(pivot, mid, supineGunCenter * _supineS) + Vector3.up * (supineGunLift * _supineS);
                }
                // 이동 중 총 높이 출렁임을 거른다 (몸 기준 높이의 0.15초 평균 쪽으로)
                Vector3 lpv = transform.InverseTransformPoint(pivot);
                _pivotAvgY = _pivotAvgY == 0f ? lpv.y : Mathf.Lerp(_pivotAvgY, lpv.y, 1f - Mathf.Exp(-dt / 0.15f));
                if (animated && _calmMoving > 0f)
                {
                    lpv.y = Mathf.Lerp(lpv.y, _pivotAvgY, G.gunSteady * _calmMoving);
                    pivot = transform.TransformPoint(lpv);
                }
                weapons.aimPivot.position = pivot;
            }

            Arms(bodyFwd, bodyRight, bodyUp, animated);
            UpdateReloadProps();
        }

        // ---------------- 클립 재생 ----------------

        SurvivorAnimator.State AnimState() => new SurvivorAnimator.State
        {
            speed = motor.PlanarVelocity.magnitude,
            moveAngle = _moveAngle,
            backward = _backward,
            crouch = _crouch,
            air = _air,
            turnSpeed = _yawRate,
            armWeight = _gunPose ? 1f : 0f,
            reloadWeight = _reloadBlend,
            reloadProgress = weapons != null ? weapons.ReloadProgress : 0f,
            reloadTactical = weapons != null && weapons.TacticalReload,
            grounded = RawClips ? 0f : G.grounded,
            sprinting = motor.IsSprinting,
            actionAir = DiveClips ? _diveS : 0f,
            actionProne = DiveClips ? _proneS : 0f,
            proneAngle = _proneAim,
            actionGetUp = DiveClips ? _getUpS : 0f,
            getUpProgress = _getUpT,
            actionVault = ParkourClips ? _vaultS : 0f,
            vaultProgress = _vaultT,
            actionMantle = ParkourClips ? _mantleS : 0f,
            mantleProgress = _mantleT,
            actionSlide = ParkourClips ? _slideS : 0f,
            actionDown = DownClips ? _downS * (1f - _deadS) : 0f,
            actionDead = DownClips ? _deadS : 0f,
            actionPinned = DownClips ? _pinnedS : 0f,
        };

        // 차분한 걸음 1: 척추·목·머리 회전의 출렁임을 걸러낸다 (0.35초 평균 쪽으로). 평균 자세(스프린트 숙임 등)는 남는다
        void CalmUpperBody(float dt, float proc)
        {
            _calmMoving = RawClips ? 0f : _animator.Moving * (1f - proc) * (1f - _air);
            float k = G.upperBodyCalm * _calmMoving, a = 1f - Mathf.Exp(-dt / 0.35f);
            Transform[] bones = { _spine, _chest, _upperChest, _neck, _head };
            for (int i = 0; i < bones.Length; i++)
            {
                Transform b = bones[i];
                if (b == null) continue;
                Quaternion q = b.localRotation;
                _calmRot[i] = _calmInit ? Quaternion.Slerp(_calmRot[i], q, a) : q;
                if (k > 0f) b.localRotation = Quaternion.Slerp(q, _calmRot[i], k);
            }
            _calmInit = true;
        }

        // 차분한 걸음 2: 골반 높이를 평균 쪽으로 (위로 튀는 건 hipBobKeep, 디딜 때 꺼지는 건 hipDipKeep 만 남김) + 이동 중 movingCrouch 만큼 낮춘다
        //   발은 클립 위치로 IK → 무릎이 굽은 낮은 자세. 꺼짐을 많이 누를수록 다리가 펴지므로 낮춤으로 여유를 준다 (안 그러면 디딘 발이 끌린다)
        void CalmHips(float dt)
        {
            Vector3 lp = transform.InverseTransformPoint(_hips.position);
            _hipsAvgY = Mathf.Lerp(_hipsAvgY, lp.y, _hipsAvgY == 0f ? 1f : 1f - Mathf.Exp(-dt / 0.45f));
            if (_calmMoving <= 0f) return;
            // 위로 튀는 쪽만 누른다 (디딜 때 내려간 골반을 끌어올리면 다리가 발에 닿지 못해 발이 끌린다)
            float bob = lp.y - _hipsAvgY;
            SurvivorAnimSet.Gait g = G;
            float flat = _hipsAvgY + bob * (bob > 0f ? g.hipBobKeep : g.hipDipKeep);
            float y = Mathf.Lerp(lp.y, flat, _calmMoving) - g.movingCrouch * _calmMoving * (1f - _crouch * 0.7f);
            _hips.position = transform.TransformPoint(new Vector3(lp.x, y, lp.z));
        }

        // 무기 팔 클립: 총/근접무기를 들고 있을 때 (아이템·소생·사망·제압 중엔 끔)
        void UpdateArmLayer(float dt)
        {
            WeaponModel gun = weapons != null ? weapons.Model : null;
            WeaponArmPose ap = weapons != null && weapons.Current != null ? weapons.Current.data.arms : null;
            if (ap != null && !ap.HasHold) ap = null;
            _animator.SetWeapon(ap);
            _gunPose = ap != null && gun != null && gun.gameObject.activeInHierarchy && !weapons.Holstered && _deadS < 0.5f && _pinnedS < 0.5f;
            _reloadBlend = Mathf.MoveTowards(_reloadBlend, _gunPose && weapons.IsReloading && ap.HasReload ? 1f : 0f, dt * 8f);
        }

        // 걸음 클립이 앞으로만 있는 세트: 옆/비스듬히 가면 골반(다리)을 이동 방향으로 돌리고 척추로 되돌려 상체는 조준 방향 유지,
        // 뒤로 가면 클립을 거꾸로 재생하며 다리는 이동 반대 방향. 앞/뒤 전환은 115°/95° 히스테리시스. 8방향 세트는 클립이 방향을 정하므로 비틀지 않는다
        void WarpLegs(float dt, float proc)
        {
            Vector3 v = motor.PlanarVelocity;
            float target = 0f;
            if (_animator.Directional) _backward = false;
            else if (v.sqrMagnitude > 0.36f && _air < 0.5f && proc < 0.5f && _actionW < 0.5f)
            {
                float a = Vector3.SignedAngle(transform.forward, v, Vector3.up);
                if (_backward ? Mathf.Abs(a) < 95f : Mathf.Abs(a) > 115f) _backward = !_backward;
                target = _backward ? Mathf.Clamp(Mathf.DeltaAngle(180f, a), -70f, 70f) : Mathf.Clamp(a, -90f, 90f);
            }
            else if (v.sqrMagnitude < 0.04f) _backward = false;
            _warp = Mathf.LerpAngle(_warp, target, 1f - Mathf.Exp(-12f * dt));
            if (Mathf.Abs(_warp) < 0.05f) return;
            _hips.rotation = Quaternion.AngleAxis(_warp, Vector3.up) * _hips.rotation;
            float spineShare = _upperChest != null ? 0.45f : 0.5f, chestShare = _upperChest != null ? 0.35f : 0.5f;
            Twist(_spine, Vector3.up, Vector3.right, -_warp * spineShare, 0f);
            Twist(_chest, Vector3.up, Vector3.right, -_warp * chestShare, 0f);
            if (_upperChest != null) Twist(_upperChest, Vector3.up, Vector3.right, -_warp * 0.2f, 0f);
        }

        // 절차 자세 비율만큼 바인드 자세로 (기존 절차 계산이 바인드 기준이라)
        void BlendToBind(float w)
        {
            for (int i = 0; i < _bones.Count; i++)
            {
                _bones[i].localRotation = Quaternion.Slerp(_bones[i].localRotation, _bindRot[i], w);
                _bones[i].localPosition = Vector3.Lerp(_bones[i].localPosition, _bindPos[i], w);
            }
        }

        // 발 지면 보정: 클립의 발 밑 바닥 높이(계단/경사) 차이만큼 발을 올리고 내리며, 낮은 쪽 발만큼 골반을 내린다
        void FootGround(Vector3 ground, float dt, float proc)
        {
            float drop = 0f;
            for (int s = 0; s < 2; s++)
            {
                _clipFoot[s] = _foot[s].position;
                _clipFootRot[s] = _foot[s].rotation;
                float target = 0f;
                // 동작 클립(눕기·다운·파쿠르)은 몸 기준으로 구운 자세라 보정하지 않는다 (다운 땐 몸이 바닥보다 5cm 떠 있어 허벅지가 바닥에 묻혔다)
                if (_air < 0.5f && proc < 0.99f && _actionW < 0.99f && Physics.Raycast(new Vector3(_clipFoot[s].x, ground.y + 0.55f, _clipFoot[s].z), Vector3.down,
                        out RaycastHit hit, 1.1f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                    target = Mathf.Clamp(hit.point.y - ground.y, -0.45f, 0.45f) * (1f - _actionW);
                _footOffset[s] = Mathf.Lerp(_footOffset[s], target, 1f - Mathf.Exp(-18f * dt));
                drop = Mathf.Min(drop, _footOffset[s]);
                FootLock(s, ground, dt, proc);
            }
            _pelvisDrop = Mathf.Lerp(_pelvisDrop, drop, 1f - Mathf.Exp(-12f * dt));
        }

        void FootLock(int s, Vector3 ground, float dt, float proc)
        {
            Vector3 clip = _clipFoot[s];
            float worldSpeed = new Vector2(clip.x - _prevClipFoot[s].x, clip.z - _prevClipFoot[s].z).magnitude / dt;
            _prevClipFoot[s] = clip;
            float height = clip.y - ground.y - _footHeight; // 바닥에 닿은 발목 높이 기준
            float body = motor.PlanarVelocity.magnitude;
            bool canLock = _air < 0.3f && proc < 0.5f && _actionW < 0.3f && worldSpeed < body * 2.5f + 3f;
            // 걸을 때는 걸음 위상의 디딤 구간(왼발 0.92~0.5, 오른발 +0.5)에서만: 스윙 중 낮게 지나가는 발을 묶지 않고,
            // 착지 순간 클립 발이 아직 앞으로 미끄러지는 달리기 클립도 닿는 즉시 묶는다
            bool stance = true;
            if (_animator.Moving > 0.3f)
            {
                float p = Mathf.Repeat(_animator.Phase - (s == 0 ? 0f : 0.5f), 1f);
                stance = p > 0.92f || p < 0.5f; // 걷기를 섞은 차분한 걸음은 디딤이 조금 길다 (발이 들리면 높이 기준으로 풀린다)
            }
            bool contact = canLock && stance && height < 0.12f;
            if (_locked[s])
            {
                Vector3 d = clip - _lockPos[s];
                d.y = 0f;
                // 들림 / 디딤 구간 끝 / 다리가 너무 늘어남 / 순간이동이면 놓는다
                if (!canLock || !stance || height > 0.16f || d.magnitude > 0.35f) _locked[s] = false;
            }
            else if (contact)
            {
                _locked[s] = true;
                _lockPos[s] = clip;
            }
            _lockW[s] = _locked[s] ? 1f : Mathf.MoveTowards(_lockW[s], 0f, dt * 10f);
            if (!_locked[s] && _lockW[s] <= 0f) _lockPos[s] = clip;
        }

        void UpdateState(float dt)
        {
            Vector3 vel = motor.PlanarVelocity;
            float speed = vel.magnitude;
            _speed = Mathf.Lerp(_speed, speed, 1f - Mathf.Exp(-10f * dt));
            if (speed > 0.25f) _moveDir = Vector3.Slerp(_moveDir, vel / speed, 1f - Mathf.Exp(-12f * dt));
            // 몸 기준 이동 방향 (8방향 클립): 느릴 땐 그대로 두고 방향이 바뀔 때 0.1초 정도로 따라간다
            if (speed > 0.3f) _moveAngle = Mathf.DeltaAngle(0f, Mathf.LerpAngle(_moveAngle, Vector3.SignedAngle(transform.forward, vel, Vector3.up), 1f - Mathf.Exp(-10f * dt)));
            _crouch = motor.CrouchAmount;
            _air = Mathf.MoveTowards(_air, motor.IsGrounded ? 0f : 1f, dt * 6f);

            bool pinned = health != null && health.PinnedBy != null && health.PinnedBy.Type == SpecialType.Hunter;
            bool down = health != null && (health.IsIncapacitated || health.IsDead);
            _downS = Mathf.MoveTowards(_downS, down && !pinned ? 1f : 0f, dt * 3f);
            _deadS = Mathf.MoveTowards(_deadS, health != null && health.IsDead ? 1f : 0f, dt * 2f);
            _pinnedS = Mathf.MoveTowards(_pinnedS, pinned ? 1f : 0f, dt * 5f);

            UpdateParkour(dt);

            // 몸 회전 속도 (제자리 회전 걸음)
            float yaw = transform.eulerAngles.y;
            _yawRate = Mathf.Lerp(_yawRate, Mathf.DeltaAngle(_lastYaw, yaw) / dt, 1f - Mathf.Exp(-10f * dt));
            _lastYaw = yaw;

            // 걸음 주기: 빠를수록 잦고 크게 (지상에서만)
            if (_air < 0.5f && _speed > 0.05f) _phase += dt * 2f * Mathf.PI * (0.9f + 0.12f * _speed);

            // 가속도 기울기 (SurvivorVisual 과 같은 규칙, 몸통 좌표)
            Vector3 accel = (vel - _lastVel) / dt;
            _lastVel = vel;
            _accel = Vector3.Lerp(_accel, accel, 1f - Mathf.Exp(-10f * dt));
            Vector3 la = transform.InverseTransformDirection(_accel), lv = transform.InverseTransformDirection(vel);
            Vector2 target = new Vector2(Mathf.Clamp(la.z * 0.7f + lv.z * 1.1f, -14f, 14f), Mathf.Clamp(-la.x * 0.7f - lv.x * 0.5f, -12f, 12f)) * lean;
            // 파쿠르 중엔 동작 자세가 기울기를 정한다 (경로 이동의 급가속으로 몸이 꺾이지 않게)
            target *= 1f - Mathf.Max(Mathf.Max(_vaultS, Mathf.Max(_mantleS, _slideS)), Mathf.Max(LieState, Mathf.Max(_kneelS, _getUpS)));
            _lean = Vector2.Lerp(_lean, target, 1f - Mathf.Exp(-8f * dt));
        }

        // 파쿠르 단계 → 자세 가중치. 모든 피어가 복제된 동작 종류/진행도로 같은 값을 얻는다
        void UpdateParkour(float dt)
        {
            ParkourNet pk = motor.Parkour;
            float t = motor.ParkourProgress;
            if (pk.kind != ParkourKind.None)
            {
                _pkHand = pk.hand;
                if (pk.dir.sqrMagnitude > 0.01f) _pkDir = pk.dir;
            }
            float fade = dt * 6f;
            if (pk.kind == ParkourKind.Vault)
            {
                _vaultS = Window(t, 0f, 0.22f, 0.7f, 1f);
                _vaultHand = Window(t, 0.04f, 0.2f, 0.55f, 0.75f);
                _vaultT = t;
            }
            else
            {
                _vaultS = Mathf.MoveTowards(_vaultS, 0f, fade);
                _vaultHand = Mathf.MoveTowards(_vaultHand, 0f, fade);
            }
            if (pk.kind == ParkourKind.Mantle)
            {
                _mantleS = Window(t, 0f, 0.12f, 0.7f, 1f);
                _mantleT = t;
            }
            else _mantleS = Mathf.MoveTowards(_mantleS, 0f, fade);
            _slideS = Mathf.MoveTowards(_slideS, pk.kind == ParkourKind.Slide ? 1f : 0f, dt * (pk.kind == ParkourKind.Slide ? 10f : 5f));
            _diveS = Mathf.MoveTowards(_diveS, pk.kind == ParkourKind.Dive ? 1f : 0f, dt * (pk.kind == ParkourKind.Dive ? 10f : 8f));
            if (pk.kind == ParkourKind.GetUp)
            {
                // 일어서기: 팔로 밀어 몸을 세우며(엎드림 풀림) 무릎을 꿇었다가 선다 (클립은 진행도 그대로)
                _proneS = Mathf.Min(_proneS, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.6f, t)));
                _kneelS = Window(t, 0.05f, 0.35f, 0.65f, 1f);
                _getUpT = t;
                _getUpS = Mathf.MoveTowards(_getUpS, 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.85f, 1f, t)), dt * 12f);
            }
            else
            {
                _proneS = Mathf.MoveTowards(_proneS, pk.kind == ParkourKind.Prone ? 1f : 0f, dt * (pk.kind == ParkourKind.Prone ? 8f : 5f));
                _kneelS = Mathf.MoveTowards(_kneelS, 0f, dt * 6f);
                _getUpS = Mathf.MoveTowards(_getUpS, 0f, dt * 8f);
            }
#if UNITY_EDITOR || DEBUG
            if (Baking)
            {
                bool getUp = Bake.getUpT >= 0f;
                float bt = Mathf.Clamp01(Bake.getUpT);
                _diveS = Bake.dive;
                _proneS = getUp ? 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.05f, 0.6f, bt)) : Bake.prone;
                _kneelS = getUp ? Window(bt, 0.05f, 0.35f, 0.65f, 1f) : 0f;
                _getUpS = 0f; // 굽는 동안은 절차 자세로
                _getUpT = bt;
                // 파쿠르는 동작 내내 가중치 1 로 (런타임이 진행도 창으로 섞는다), 손 짚는 점은 몸 기준 그럴듯한 자리
                Vector3 f = transform.forward;
                _vaultS = Bake.vaultT >= 0f ? 1f : 0f;
                _vaultT = Mathf.Max(0f, Bake.vaultT);
                _vaultHand = Bake.vaultT >= 0f ? Window(_vaultT, 0.04f, 0.2f, 0.55f, 0.75f) : 0f;
                _mantleS = Bake.mantleT >= 0f ? 1f : 0f;
                _mantleT = Mathf.Max(0f, Bake.mantleT);
                _slideS = Bake.slide;
                if (Bake.vaultT >= 0f) _pkHand = transform.position + f * 0.45f + Vector3.up * 0.95f - transform.right * 0.15f;
                if (Bake.mantleT >= 0f) _pkHand = transform.position + f * 0.4f + Vector3.up * Mathf.Lerp(1.55f, 0.15f, _mantleT);
                _pkDir = f;
                _downS = Bake.down;
                _deadS = Bake.dead;
                _pinnedS = Bake.pinned;
            }
#endif
            bool dive = DiveClips && !Baking, park = ParkourClips && !Baking, downC = DownClips && !Baking;
            _actionW = Mathf.Min(1f, (dive ? _diveS + _proneS + _getUpS : 0f) + (park ? _vaultS + _mantleS + _slideS : 0f) + (downC ? _downS + _pinnedS : 0f));
            _dive = dive ? 0f : _diveS;
            _proneW = dive ? 0f : _proneS;
            _kneel = dive ? 0f : _kneelS;
            _vault = park ? 0f : _vaultS;
            _mantle = park ? 0f : _mantleS;
            _slide = park ? 0f : _slideS;
            _down = downC ? 0f : _downS;
            _dead = downC ? 0f : _deadS;
            _pinned = downC ? 0f : _pinnedS;
        }

        // a~b 에서 0→1, c~d 에서 1→0 (부드럽게)
        static float Window(float t, float a, float b, float c, float d) =>
            Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(a, b, t)) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(c, d, t)));

        // 엎드림 조준 → 구르기 각: 35° 까지는 배를 깐 채 상체만 비틀고, 100° 에 모로(90°), 170° 에 등을 대고(180°) 발 쪽으로 겨눈다.
        // 골반은 그중 60% 만 구르다 등을 댈 때 다 따라간다(±180 을 넘어도 같은 자세라 튀지 않게)
        // 뛰어든 공중도 같은 구르기 (2026-10-07, 8방향 공중 자세): 몸은 뛰어든 방향으로 날아가고, 총구가 그 방향에서 돌아간 만큼
        // 배(앞) → 모로(옆) → 등(뒤로 뛰어듦)으로 구른다 — 착지하면 같은 엎드림 자세로 이어진다. 공중은 다리가 땅에 없으니 골반까지 통째로 구른다
        void UpdateProneRoll(float aimYawFull, float dt)
        {
            _proneAim = Baking ? aimYawFull : Mathf.DeltaAngle(0f, Mathf.LerpAngle(_proneAim, aimYawFull, 1f - Mathf.Exp(-9f * dt)));
            float lieW = Lie;
            _airShare = lieW > 0.001f ? _dive / Mathf.Max(1e-4f, _dive + _proneW) : 0f;
            float a = Mathf.Abs(aimYawFull);
            float r = a < 100f ? 90f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(35f, 100f, a))
                               : 90f + 90f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(100f, 170f, a));
            r *= Mathf.Sign(aimYawFull);
            if (lieW <= 0.01f) r = 0f;
            _proneRoll = Baking ? r : Mathf.LerpAngle(_proneRoll, r, 1f - Mathf.Exp(-9f * dt));
            _proneRoll = Mathf.DeltaAngle(0f, _proneRoll);
            float ar = Mathf.Abs(_proneRoll);
            float pelvisShare = Mathf.Lerp(Mathf.Lerp(0.6f, 1f, Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(120f, 178f, ar))), 1f, _airShare);
            _pelvisRoll = _proneRoll * pelvisShare * lieW;
            _supine = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(110f, 170f, ar)) * lieW;
            // 상태 기준 (동작 클립 재생 중에도 — 총 들어 올리기용): 평활한 조준 각에서 같은 구르기 곡선
            float sa = Mathf.Abs(_proneAim);
            float sr = sa < 100f ? 90f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(35f, 100f, sa))
                                 : 90f + 90f * Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(100f, 170f, sa));
            _supineS = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(110f, 170f, sr)) * LieState;
        }

        // 엎드림 상체: ① 배를 깐 구간은 바닥 기준(월드 위축)으로 비틀기 ② 척추가 나머지 구르기(몸 긴 축) ③ 등을 대면 상체를 일으켜(크런치) 발 너머로
        void ProneUpperBody(float aimYawFull, float lie, Vector3 bodyRight)
        {
            float a = Mathf.Abs(aimYawFull);
            float twist = (aimYawFull - _proneRoll) * (1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(80f, 115f, a))) * lie;
            twist = Mathf.Clamp(twist, -60f, 60f);
            Twist(_spine, Vector3.up, bodyRight, twist * 0.35f, 0f);
            Twist(_chest, Vector3.up, bodyRight, twist * 0.45f, 0f);
            float spineRoll = (_proneRoll * Lie - _pelvisRoll) * lie;
            if (Mathf.Abs(spineRoll) > 0.01f)
            {
                Vector3 axis = (_neck.position - _hips.position).normalized;
                _spine.rotation = Quaternion.AngleAxis(spineRoll * 0.5f, axis) * _spine.rotation;
                axis = (_neck.position - _spine.position).normalized;
                _chest.rotation = Quaternion.AngleAxis(spineRoll * 0.5f, axis) * _chest.rotation;
            }
            // 크런치: 구른 몸의 오른쪽 축으로 앞으로 숙인다 (등을 대면 상체가 들린다). 배를 깐 구간은 가슴을 살짝 젖힌다
            Vector3 rolledRight = Quaternion.AngleAxis(_proneRoll * _proneW * (1f - _airShare), transform.forward) * bodyRight; // 공중은 골반째 굴러 bodyRight 가 이미 구른 축
            float crunch = supineCrunch * _supine - 12f * (1f - _supine) * lie;
            Twist(_spine, Vector3.up, rolledRight, 0f, crunch * 0.45f);
            Twist(_chest, Vector3.up, rolledRight, 0f, crunch * 0.55f);
        }

        // 엎드림 머리: 어떤 자세든 얼굴을 총구 쪽으로 (바인드 자세의 얼굴 방향 기준, 80%)
        void LookHead(float lie)
        {
            if (_head == null || weapons == null || weapons.aimPivot == null) return;
            Vector3 face = _head.rotation * _headFaceLocal;
            Vector3 want = Vector3.Slerp(face, weapons.aimPivot.forward, 0.8f);
            Quaternion look = Quaternion.FromToRotation(face, want);
            if (_neck != null)
            {
                Quaternion half = Quaternion.Slerp(Quaternion.identity, look, 0.4f * lie);
                _neck.rotation = half * _neck.rotation;
                face = _head.rotation * _headFaceLocal;
                look = Quaternion.FromToRotation(face, Vector3.Slerp(face, weapons.aimPivot.forward, 0.8f));
            }
            _head.rotation = Quaternion.Slerp(Quaternion.identity, look, lie) * _head.rotation;
        }

        HumanPoseHandler _poseHandler;

        // 지금 모델 자세 → 휴머노이드 포즈 (머슬 + 모델 루트 기준 몸 위치·회전). 동작 클립 굽기용
        public bool CaptureHumanPose(ref HumanPose pose)
        {
            if (_model == null || _anim == null || _anim.avatar == null) return false;
            if (_poseHandler == null) _poseHandler = new HumanPoseHandler(_anim.avatar, _model.transform);
            _poseHandler.GetHumanPose(ref pose);
            return true;
        }

        static void Twist(Transform bone, Vector3 up, Vector3 right, float yaw, float pitch)
        {
            if (bone == null) return;
            bone.rotation = Quaternion.AngleAxis(yaw, up) * Quaternion.AngleAxis(pitch, right) * bone.rotation;
        }

        // ---------------- 다리 ----------------

        void Legs(Vector3 ground, Vector3 fwd, Vector3 right, Vector3 up, bool animated, float proc)
        {
            float speed01 = Mathf.Clamp01(_speed / 7.6f);
            float amp = Mathf.Min(0.12f + 0.065f * _speed, 0.5f) * (1f - _crouch * 0.35f);
            float lift = (0.07f + 0.13f * speed01) * (1f - _crouch * 0.4f);
            Vector3 move = Vector3.ProjectOnPlane(_moveDir, up).normalized;
            if (move.sqrMagnitude < 0.01f) move = fwd;
            float moving = Mathf.Clamp01(_speed / 0.6f);

            for (int s = 0; s < 2; s++)
            {
                if (_upperLeg[s] == null || _lowerLeg[s] == null || _foot[s] == null) continue;
                float p = _phase + (s == 0 ? 0f : Mathf.PI);
                Vector3 hip = _upperLeg[s].position;
                // 엉덩이 바로 아래 바닥 (다리 사이 간격 유지)
                Vector3 baseFoot = new Vector3(hip.x, ground.y + _footHeight, hip.z);
                Vector3 target = baseFoot + move * (-Mathf.Cos(p) * amp * moving) + up * (Mathf.Max(0f, Mathf.Sin(p)) * lift * moving);
                // 공중: 다리를 모아 굽힘
                target = Vector3.Lerp(target, hip - up * (_legLength * 0.72f) + fwd * (s == 0 ? 0.12f : -0.05f), _air);
                // 다운/제압/사망: 다리를 앞으로 뻗어 바닥에
                Vector3 sitFoot = hip + (Vector3.ProjectOnPlane(transform.forward, up).normalized * 0.75f + right * (s == 0 ? -0.12f : 0.12f));
                sitFoot.y = ground.y + _footHeight;
                target = Vector3.Lerp(target, sitFoot, Mathf.Max(_down, _pinned) * (1f - _dead));
                Vector3 pole = _lowerLeg[s].position + fwd * 0.5f + right * (s == 0 ? -0.08f : 0.08f);
                ParkourLeg(s, hip, ground, fwd, right, up, ref target, ref pole);
                // 발은 몸 방향으로 평평하게 (다운/사망은 그대로)
                Quaternion footRot = Quaternion.Slerp(transform.rotation * _footRelRoot[s], _foot[s].rotation, Mathf.Max(_down, _dead));
                if (animated)
                {
                    // 클립 발 위치(골반 기울기·지면 보정 전) + 발 밑 바닥 높이. 무릎은 클립이 굽힌 방향 그대로
                    Vector3 knee = _lowerLeg[s].position, foot = _foot[s].position;
                    Vector3 animPole = knee + (knee - (hip + foot) * 0.5f).normalized * 0.4f;
                    Vector3 clipFoot = _clipFoot[s];
                    if (_lockW[s] > 0f) clipFoot = Vector3.Lerp(clipFoot, new Vector3(_lockPos[s].x, clipFoot.y, _lockPos[s].z), _lockW[s]);
                    // 스윙하는 발은 낮게: 4cm 위로 들어 올리는 부분만 줄인다 (걷기처럼 원래 낮은 스윙까지 줄이면 발을 끌게 된다)
                    float swingLift = clipFoot.y - (ground.y + _footHeight);
                    if (swingLift > 0.04f) clipFoot.y = ground.y + _footHeight + 0.04f + (swingLift - 0.04f) * Mathf.Lerp(1f, G.footLiftKeep, _calmMoving);
                    target = Vector3.Lerp(clipFoot + up * _footOffset[s], target, proc);
                    pole = Vector3.Lerp(animPole, pole, proc);
                    footRot = Quaternion.Slerp(_clipFootRot[s], footRot, proc);
                }
                // 다운·사망·제압(앉거나 누움): 무릎은 골반 앞쪽(누우면 하늘 쪽)으로 굽힌다.
                // 골반을 뒤로 젖히면 허벅지가 앞-아래로 돌아 무릎이 엉덩이-발 선 아래에 오는데, 지금 무릎 자리로 굽힐 방향을 잡으면
                // 무릎이 바닥 쪽으로 꺾였다(사마귀 다리) — 그 절차 자세가 다운 클립에도 구워져 있어 클립 재생 때도 같은 방향을 썼다
                float lying = Mathf.Max(Mathf.Max(Mathf.Max(_downS, _down), Mathf.Max(_deadS, _dead)), Mathf.Max(_pinnedS, _pinned));
                if (lying > 0f && _hips != null)
                {
                    Vector3 front = _hips.rotation * _hipsFwdLocal;
                    Vector3 mid = (hip + target) * 0.5f;
                    pole = Vector3.Lerp(pole, mid + front * 0.6f + right * (s == 0 ? -0.1f : 0.1f), lying);
                }
                if (Lie > 0f) footRot = Quaternion.Slerp(footRot, Quaternion.AngleAxis(_pelvisRoll, fwd) * Quaternion.AngleAxis(Mathf.Lerp(75f, 20f, _supine), right) * transform.rotation * _footRelRoot[s], Lie);
                HumanoidIK.SolveTwoBone(_upperLeg[s], _lowerLeg[s], _foot[s], target, pole);
                _foot[s].rotation = footRot;
            }
        }

        // 파쿠르 다리: 뛰어넘기 = 두 다리를 오른쪽으로 접어 넘김 / 올라서기 = 한 발은 벽을 딛고 왼 무릎을 턱 위로 / 슬라이딩 = 오른 다리를 앞으로 뻗고 왼 다리는 접음
        void ParkourLeg(int s, Vector3 hip, Vector3 ground, Vector3 fwd, Vector3 right, Vector3 up, ref Vector3 target, ref Vector3 pole)
        {
            if (_vault > 0f)
            {
                Vector3 tuck = s == 1 ? hip + right * 0.32f + fwd * 0.28f - up * 0.3f : hip + right * 0.2f + fwd * 0.08f - up * 0.42f;
                target = Vector3.Lerp(target, tuck, _vault);
                pole = Vector3.Lerp(pole, _lowerLeg[s].position + fwd * 0.4f + right * 0.5f, _vault);
            }
            if (_mantle > 0f)
            {
                Vector3 wall = _pkDir;
                Vector3 foot;
                if (s == 0)
                {
                    // 왼발: 벽을 딛다가 무릎을 끌어올려 턱 위로
                    float knee = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.25f, 0.6f, _mantleT));
                    foot = hip + wall * Mathf.Lerp(0.2f, 0.32f, knee) - up * Mathf.Lerp(_legLength * 0.85f, 0.3f, knee);
                }
                else foot = hip + wall * 0.18f - up * (_legLength * 0.9f); // 오른발: 벽을 딛고 민다
                target = Vector3.Lerp(target, foot, _mantle);
                pole = Vector3.Lerp(pole, _lowerLeg[s].position + wall * 0.5f + up * 0.2f, _mantle);
            }
            float lie = Lie;
            if (lie > 0f)
            {
                // 뛰어들기·엎드림: 다리를 몸 뒤로 뻗는다 (공중에선 살짝 굽혀 늘어뜨리고, 엎드리면 바닥에 무릎을 아래로)
                Vector3 back = -Vector3.ProjectOnPlane(fwd, up).normalized;
                // 등을 대면 다리를 벌려 거의 편다 (발 너머로 겨누는 시야를 무릎이 막지 않게)
                Vector3 foot = hip + back * (_legLength * Mathf.Lerp(0.92f, 0.86f, _supine)) + right * (s == 0 ? -0.12f : 0.12f) * (1f + 1.6f * _supine);
                foot.y = _proneW >= _dive ? ground.y + Mathf.Lerp(0.07f, _footHeight, _supine) : hip.y - 0.12f - (s == 0 ? 0.1f : 0f);
                target = Vector3.Lerp(target, foot, lie);
                // 무릎은 몸 앞쪽(엎드림 = 바닥, 모로 = 옆, 등을 대면 위)으로
                Vector3 front = Quaternion.AngleAxis(_pelvisRoll, fwd) * -up;
                pole = Vector3.Lerp(pole, _lowerLeg[s].position + front * 0.6f + back * 0.1f, lie);
            }
            if (_kneel > 0f)
            {
                // 일어서기: 오른발은 앞에 딛고, 왼 무릎은 바닥에
                Vector3 f = Vector3.ProjectOnPlane(fwd, up).normalized;
                Vector3 foot = s == 1 ? hip + f * 0.35f + right * 0.1f : hip - f * 0.42f - right * 0.1f;
                foot.y = ground.y + (s == 1 ? _footHeight : 0.08f);
                Vector3 p = s == 1 ? _lowerLeg[s].position + f * 0.5f + up * 0.3f : _lowerLeg[s].position - up * 0.5f + f * 0.3f;
                float w = _kneel * (1f - _proneW * 0.5f);
                target = Vector3.Lerp(target, foot, w);
                pole = Vector3.Lerp(pole, p, w);
            }
            if (_slide > 0f)
            {
                Vector3 foot = s == 1 ? hip + fwd * 0.82f + right * 0.05f : hip + fwd * 0.28f - right * 0.06f;
                foot.y = ground.y + _footHeight + (s == 1 ? 0.04f : 0f);
                target = Vector3.Lerp(target, foot, _slide);
                Vector3 p = s == 1 ? _lowerLeg[s].position + up * 0.6f + fwd * 0.2f : _lowerLeg[s].position + up * 0.5f - right * 0.4f;
                pole = Vector3.Lerp(pole, p, _slide);
            }
        }

        // ---------------- 팔 ----------------

        void Arms(Vector3 fwd, Vector3 right, Vector3 up, bool animated)
        {
            bool gotTargets = false, clipFingers = false;
            Vector3 tl = default, tr = default, fl = default, fr = default, nl = default, nr = default;
            Vector3 pr = _upperArm[1].position - up * 0.6f + right * 0.45f - fwd * 0.1f;
            Vector3 pl = _upperArm[0].position - up * 0.6f - right * 0.35f - fwd * 0.05f;
            float gripTarget = 0f;

            WeaponModel gun = weapons != null ? weapons.Model : null;
            if (_deadS > 0.5f)
            {
                // 늘어진 팔
            }
            else if (_pinnedS > 0.5f)
            {
                // 헌터에게 깔림: 얼굴 앞을 막는다
                Vector3 face = _head.position + up * 0.05f;
                tl = face + right * -0.15f + transform.forward * 0.25f;
                tr = face + right * 0.15f + transform.forward * 0.25f;
                fl = fr = up; nl = transform.forward; nr = transform.forward;
                gotTargets = true;
            }
            else if (interactor != null && interactor.HoldTarget is ReviveTarget revive && revive.owner != null)
            {
                // 소생/끌기: 다운된 팀원의 양 어깨
                Transform o = revive.owner.transform;
                Vector3 shoulders = o.position + Vector3.up * 0.6f;
                tr = shoulders + o.right * 0.2f;
                tl = shoulders - o.right * 0.2f;
                fl = fr = -up; nl = nr = (shoulders - _head.position).normalized;
                gripTarget = 0.6f;
                gotTargets = true;
            }
            else if (weapons != null && weapons.Mount != null && weapons.Mount.model != null && weapons.Mount.model.gripRight != null)
            {
                // 거치 무기: 두 손으로 세운 뒤 손잡이를 쥔다 (손가락은 앞으로 감고 손바닥은 서로 마주 봄), 팔꿈치는 바깥 아래로
                WeaponModel mm = weapons.Mount.model;
                Transform g = mm.transform;
                tr = mm.gripRight.position;
                tl = (mm.gripLeft != null ? mm.gripLeft : mm.gripRight).position;
                fr = g.forward; nr = -g.right;
                fl = g.forward; nl = g.right;
                pr = tr - g.forward * 0.3f + g.right * 0.3f - g.up * 0.25f;
                pl = tl - g.forward * 0.3f - g.right * 0.3f - g.up * 0.25f;
                gripTarget = 1f;
                gotTargets = true;
            }
            else if (items != null && items.ThrowableHand(out Vector3 throwLocal, out float wind))
            {
                // 투척물: 오른손이 손 자리(젖힘 → 휘두름)를 따라가고, 왼손은 던질 쪽을 가리킨다 (젖힐수록 앞으로 뻗음)
                Transform p = weapons.aimPivot;
                tr = p.TransformPoint(throwLocal);
                fr = (p.forward * 0.6f + p.up * 0.8f).normalized;
                nr = -p.right;
                tl = Vector3.Lerp(p.position + p.forward * 0.3f - p.up * 0.12f - p.right * 0.3f,
                                  p.position + p.forward * 0.52f + p.up * 0.06f - p.right * 0.42f, wind);
                fl = p.forward;
                nl = -p.up;
                gripTarget = 0.85f;
                gotTargets = true;
            }
            else if (weapons != null && weapons.Holstered)
            {
                // 아이템을 양손으로 앞에 든다 (아이템 모델은 조준 피벗 아래)
                Transform p = weapons.aimPivot;
                Vector3 hold = p.position + p.forward * 0.32f - p.up * 0.08f - p.right * 0.12f;
                tr = hold + p.right * 0.07f;
                tl = hold - p.right * 0.07f;
                fr = p.forward; fl = p.forward; nr = -p.right; nl = p.right;
                gripTarget = 0.7f;
                gotTargets = true;
            }
            else if (animated && _gunPose && gun != null)
            {
                // 무기 팔 클립에서 구운 손 자세 (총 기준 손은 총을 따라가고, 탄창 주머니 같은 몸 기준 손은 가슴을 따라간다). 손가락은 클립 그대로
                WeaponArmPose ap = weapons.Current.data.arms;
                ArmSample smp = _reloadBlend > 0.001f ? ArmSample.Lerp(ap.holdSample, ap.SampleReload(weapons.ReloadProgress, weapons.TacticalReload), _reloadBlend) : ap.holdSample;
                Quaternion bodyRot = _chest.rotation * Quaternion.Inverse(_chestBindRel);
                PoseHand(smp.left, 0, gun.transform, bodyRot, out tl, out fl, out nl, out pl);
                _dbgLeftW = smp.left.gunWeight;
                _dbgLeftGun = gun.transform.InverseTransformPoint(tl);
                PoseHand(smp.right, 1, gun.transform, bodyRot, out tr, out fr, out nr, out pr);
                clipFingers = true;
                gripTarget = 1f;
                gotTargets = true;
            }
            else if (gun != null && gun.gripRight != null && gun.gameObject.activeInHierarchy)
            {
                Transform g = gun.transform;
                bool melee = weapons.Current != null && weapons.Current.data.melee;
                tr = gun.gripRight.position;
                tl = (gun.gripLeft != null ? gun.gripLeft : gun.gripRight).position;
                if (melee)
                {
                    // 근접무기 자루(모델 +Z)를 감아 쥔다: 손가락은 자루를 가로질러, 두 손바닥은 서로 마주 봄
                    fr = (-g.up * 0.85f - g.right * 0.3f).normalized; nr = -g.right;
                    fl = (-g.up * 0.85f + g.right * 0.3f).normalized; nl = g.right;
                    if (gun.gripLeft == null)
                    {
                        // 한 손 무기: 왼손은 가슴 앞에서 균형을 잡는다
                        tl = _upperArm[0].position + fwd * 0.3f - up * 0.3f + right * 0.12f;
                        fl = fwd; nl = right;
                    }
                }
                else
                {
                    // 오른손: 손잡이를 감아 쥠 (손가락은 앞-아래, 손바닥은 왼쪽을 향함) / 왼손: 총열 덮개 밑을 받침 (손가락은 오른쪽, 손바닥은 위)
                    fr = (g.forward * 0.45f - g.up * 0.9f).normalized; nr = -g.right;
                    fl = (g.forward * 0.5f + g.right * 0.8f).normalized; nl = g.up;
                }
                gripTarget = 1f;
                gotTargets = true;
            }

            // 파쿠르 손: 올라서기 = 두 손으로 턱을 잡고 민다 / 뛰어넘기 = 왼손으로 윗면을 짚는다 / 슬라이딩 = 왼손으로 바닥을 짚는다
            if (_mantleS > 0f || _vaultHand > 0f || _slideS > 0f)
            {
                if (!gotTargets)
                {
                    tl = _upperArm[0].position - right * 0.08f - up * 0.5f + fwd * 0.05f;
                    tr = _upperArm[1].position + right * 0.08f - up * 0.5f + fwd * 0.05f;
                    fl = fr = -up; nl = right; nr = -right;
                    gotTargets = true;
                }
                Vector3 side = Vector3.Cross(Vector3.up, _pkDir).normalized; // 넘는 방향의 오른쪽
                if (_mantleS > 0f)
                {
                    Vector3 ledge = _pkHand + Vector3.up * 0.02f;
                    tl = Vector3.Lerp(tl, ledge - side * 0.24f, _mantleS);
                    tr = Vector3.Lerp(tr, ledge + side * 0.24f, _mantleS);
                    fl = Vector3.Slerp(fl, _pkDir, _mantleS); fr = Vector3.Slerp(fr, _pkDir, _mantleS);
                    nl = Vector3.Slerp(nl, -Vector3.up, _mantleS); nr = Vector3.Slerp(nr, -Vector3.up, _mantleS);
                    gripTarget = Mathf.Lerp(gripTarget, 0.35f, _mantleS);
                }
                if (_vaultHand > 0f)
                {
                    tl = Vector3.Lerp(tl, _pkHand - side * 0.12f + Vector3.up * 0.02f, _vaultHand);
                    fl = Vector3.Slerp(fl, (_pkDir - side * 0.4f).normalized, _vaultHand);
                    nl = Vector3.Slerp(nl, -Vector3.up, _vaultHand);
                }
                if (_slideS > 0f)
                {
                    Vector3 hand = transform.position - transform.right * 0.38f - transform.forward * 0.05f + Vector3.up * 0.03f;
                    tl = Vector3.Lerp(tl, hand, _slideS);
                    fl = Vector3.Slerp(fl, (-transform.right * 0.3f + transform.forward * 0.7f).normalized, _slideS);
                    nl = Vector3.Slerp(nl, -Vector3.up, _slideS);
                }
            }

            if (_gW > 0.001f) GestureHand(fwd, right, up, ref tl, ref fl, ref nl, ref pl, ref tr, ref fr, ref nr, ref pr, ref gotTargets);

            _grip = Mathf.MoveTowards(_grip, gripTarget, Time.deltaTime * 6f);
            if (!clipFingers)
                for (int i = 0; i < _fingers.Count; i++)
                    _fingers[i].localRotation = Quaternion.Slerp(_fingerOpen[i], _fingerGrip[i], _grip);
            // 손짓하는 왼손 손가락 (잡기 = 닿는 순간 쥠, 누르기 = 편 손, 조작 = 반쯤 쥐고 꼼지락)
            if (_gW > 0.001f)
                for (int i = 0; i < _leftFingers && i < _fingers.Count; i++)
                    _fingers[i].localRotation = Quaternion.Slerp(_fingers[i].localRotation, Quaternion.Slerp(_fingerOpen[i], _fingerGrip[i], _gGrip), _gW);

            if (!gotTargets)
            {
                // 팔을 몸 옆으로 내린다
                for (int s = 0; s < 2; s++)
                {
                    float side = s == 0 ? -1f : 1f;
                    Vector3 hang = _upperArm[s].position + right * (side * 0.08f) - up * 0.5f + fwd * 0.05f;
                    Arm(s, hang, -up, right * -side, _upperArm[s].position - up + fwd * -0.3f + right * side * 0.3f);
                }
                return;
            }
            Arm(1, tr, fr, nr, pr);
            Arm(0, tl, fl, nl, pl);
            _dbgLeftErr = Vector3.Distance(HumanoidIK.PalmCenter(_hand[0], fl, nl, _palmLength), tl);
        }

        // ---------------- 상호작용 손짓 ----------------

        void UpdateGesture()
        {
            _gW = 0f;
            _gCrouch = 0f;
            _gLean = 0f;
            bool busy = _deadS > 0.5f || _downS > 0.5f || _pinnedS > 0.5f || Lie > 0.3f || _vaultS + _mantleS + _slideS > 0.01f;
            if (interactor == null || busy || !interactor.GetGesture(out Vector3 p, out InteractMotion k, out float w, out float phase)) return;
            _gPoint = p;
            _gKind = k;
            _gW = w;
            _gPhase = phase;
            // 낮은 곳(바닥·낮은 상자)은 무릎을 굽혀 내려간다 — 팔 + 상체 숙임으로 닿는 높이(발 기준 ~0.56m)보다 낮은 만큼
            _gCrouch = Mathf.Clamp(0.56f - (p.y - transform.position.y), 0f, 0.42f) * w;
        }

        // 왼손을 대상으로 (오른손은 내린 총을 쥔 그대로). 닿지 않으면 팔 길이까지
        void GestureHand(Vector3 fwd, Vector3 right, Vector3 up, ref Vector3 tl, ref Vector3 fl, ref Vector3 nl, ref Vector3 pl,
            ref Vector3 tr, ref Vector3 fr, ref Vector3 nr, ref Vector3 pr, ref bool gotTargets)
        {
            if (_upperArm[0] == null || _lowerArm[0] == null || _hand[0] == null) return;
            if (!gotTargets)
            {
                // 빈손: 오른팔은 내리고 왼팔만 뻗는다
                tr = _upperArm[1].position + right * 0.08f - up * 0.5f + fwd * 0.05f; fr = -up; nr = -right;
                pr = _upperArm[1].position - up + fwd * -0.3f + right * 0.3f;
                tl = _upperArm[0].position - right * 0.08f - up * 0.5f + fwd * 0.05f; fl = -up; nl = right;
                pl = _upperArm[0].position - up + fwd * -0.3f - right * 0.3f;
                gotTargets = true;
            }
            Vector3 shoulder = _upperArm[0].position;
            float reach = Vector3.Distance(shoulder, _lowerArm[0].position) + Vector3.Distance(_lowerArm[0].position, _hand[0].position) + _palmLength;
            Vector3 flat = Vector3.ProjectOnPlane(_gPoint - shoulder, up);
            Vector3 dir = flat.sqrMagnitude > 0.0001f ? flat.normalized : fwd;
            Vector3 target, f, n;
            switch (_gKind)
            {
                case InteractMotion.Grab:
                    // 위에서 덮어 잡는다: 손바닥 아래, 손가락은 앞으로 조금 숙여서. 닿는 순간(28~43%) 쥔다
                    target = _gPoint + up * 0.04f;
                    f = (dir * 0.8f - up * 0.2f).normalized;
                    n = -up;
                    _gGrip = Mathf.SmoothStep(0f, 1f, (_gPhase - 0.28f) / 0.15f);
                    break;
                case InteractMotion.Pick:
                {
                    // 락픽: 왼손 = 텐션 도구를 자물쇠 아래쪽에 눌러 대고 (거의 고정), 오른손은 아래에서 따로 (픽을 꼼지락)
                    float t = _gPhase;
                    target = _gPoint - up * 0.025f - right * 0.02f + right * (Mathf.Sin(t * 3f) * 0.004f);
                    f = dir;
                    n = (-up * 0.3f + dir * 0.7f).normalized;
                    _gGrip = 0.7f;
                    break;
                }
                case InteractMotion.Work:
                {
                    // 장치를 만진다: 손가락은 장치 쪽, 손바닥은 비스듬히 아래, 손이 조금씩 움직이고 손가락이 꼼지락
                    float t = _gPhase;
                    Vector3 jiggle = right * (Mathf.Sin(t * 7f) * 0.03f) + up * (Mathf.Sin(t * 11f + 1f) * 0.02f) + dir * (Mathf.Sin(t * 5f) * 0.015f);
                    target = _gPoint + up * 0.03f + jiggle;
                    f = dir;
                    n = (-up * 0.6f + dir * 0.4f).normalized;
                    _gGrip = 0.45f + 0.15f * Mathf.Sin(t * 6f);
                    break;
                }
                default:
                    // 누르기: 편 손바닥으로 민다 (손가락은 위로)
                    target = _gPoint - dir * 0.03f;
                    f = (up * 0.75f + dir * 0.25f).normalized;
                    n = dir;
                    _gGrip = 0.1f;
                    break;
            }
            Vector3 off = target - shoulder;
            if (off.magnitude > reach * 0.97f) target = shoulder + off.normalized * reach * 0.97f;
            tl = Vector3.Lerp(tl, target, _gW);
            fl = Vector3.Slerp(fl, f, _gW).normalized;
            nl = Vector3.Slerp(nl, n, _gW).normalized;
            pl = Vector3.Lerp(pl, shoulder - up * 0.45f - right * 0.35f + dir * 0.1f, _gW);
            if (_gKind == InteractMotion.Pick && _upperArm[1] != null) PickRightHand(up, right, dir, ref tr, ref fr, ref nr, ref pr);
        }

        // 락픽 오른손: 픽을 쥐고 자물쇠 구멍 바로 앞에서 조금씩 비튼다 (총은 집어넣은 상태)
        void PickRightHand(Vector3 up, Vector3 right, Vector3 dir, ref Vector3 tr, ref Vector3 fr, ref Vector3 nr, ref Vector3 pr)
        {
            Vector3 shoulder = _upperArm[1].position;
            float reach = Vector3.Distance(shoulder, _lowerArm[1].position) + Vector3.Distance(_lowerArm[1].position, _hand[1].position) + _palmLength;
            float t = _gPhase;
            Vector3 jiggle = up * (Mathf.Sin(t * 9f) * 0.008f) + right * (Mathf.Sin(t * 5.3f + 1f) * 0.006f) + dir * (Mathf.Sin(t * 3.1f) * 0.006f);
            Vector3 target = _gPoint + right * 0.05f - dir * 0.05f + up * 0.01f + jiggle;
            Vector3 off = target - shoulder;
            if (off.magnitude > reach * 0.97f) target = shoulder + off.normalized * reach * 0.97f;
            tr = Vector3.Lerp(tr, target, _gW);
            fr = Vector3.Slerp(fr, (dir * 0.8f - right * 0.2f).normalized, _gW).normalized;
            nr = Vector3.Slerp(nr, (-right * 0.6f - up * 0.4f).normalized, _gW).normalized;
            pr = Vector3.Lerp(pr, shoulder - up * 0.45f + right * 0.35f + dir * 0.1f, _gW);
        }

        // 개발: 지금 손짓 (DevTools.Gesture)
        public string DescribeGesture() =>
            $"w={_gW:F2} kind={_gKind} phase={_gPhase:F2} crouch={_gCrouch:F2} grip={_gGrip:F2} point={_gPoint:F2} " +
            $"leftHand={(_hand[0] != null ? _hand[0].position : Vector3.zero):F2} dist={(_hand[0] != null && _gW > 0f ? Vector3.Distance(_hand[0].position, _gPoint) : -1f):F2} " +
            $"shoulder={(_upperArm[0] != null ? _upperArm[0].position : Vector3.zero):F2} armSpan={(_upperArm[0] != null ? Vector3.Distance(_upperArm[0].position, _hand[0].position) : 0f):F2}";

        // 구운 손 자세 → 월드 목표 (gunWeight 로 총 기준/몸 기준을 섞음). 팔꿈치는 클립 팔꿈치 쪽으로 굽힌다
        void PoseHand(HandSample h, int s, Transform gun, Quaternion bodyRot, out Vector3 grip, out Vector3 fingers, out Vector3 palm, out Vector3 pole)
        {
            float w = h.gunWeight;
            Vector3 body = _chest.position;
            grip = Vector3.Lerp(body + bodyRot * h.bodyPos, gun.TransformPoint(h.gunPos), w);
            fingers = Vector3.Slerp(bodyRot * h.bodyFingers, gun.TransformDirection(h.gunFingers), w).normalized;
            palm = Vector3.Slerp(bodyRot * h.bodyPalm, gun.TransformDirection(h.gunPalm), w).normalized;
            Vector3 elbow = Vector3.Lerp(body + bodyRot * h.bodyElbow, gun.TransformPoint(h.gunElbow), w);
            pole = elbow + (elbow - (_upperArm[s].position + grip) * 0.5f).normalized * 0.3f;
        }

        // grip = 손바닥 중심이 닿을 곳, fingers/palm = 원하는 손가락 방향/손바닥 법선(물체 쪽)
        void Arm(int s, Vector3 grip, Vector3 fingers, Vector3 palm, Vector3 pole)
        {
            if (_upperArm[s] == null || _lowerArm[s] == null || _hand[s] == null) return;
            HumanoidIK.SolveTwoBone(_upperArm[s], _lowerArm[s], _hand[s], HumanoidIK.WristFor(grip, fingers, palm, _palmLength), pole);
            HumanoidIK.OrientHand(s == 0, _hand[s], _middle[s], _index[s], _little[s], fingers, palm);
        }
    }
}
