using UnityEngine;

namespace L4D
{
    // 로컬 플레이어 입력 → 모터/카메라/무기/아이템.
    // 몸 회전 규칙 (HD2Like 와 동일): 평소엔 이동 방향을 보고, 조준 중이거나 막 사격한 직후엔 카메라 방향을 본다.
    // 다운 중엔 이동 불가 + 권총만, 소생/치료 중엔 이동 불가.
    // 네트워크: 이 클라이언트가 조종하는 생존자에서만 켜진다 (Survivor 가 켜고 끈다). 켜질 때 씬의 카메라/HUD 를 이 생존자에 연결한다.
    [RequireComponent(typeof(SurvivorMotor))]
    public class PlayerController : MonoBehaviour
    {
        [Tooltip("런타임에 씬의 ThirdPersonCamera 로 연결된다")]
        public ThirdPersonCamera cam;

        [Header("Body Rotation")]
        [Tooltip("이동 방향으로 도는 속도 (지수 스무딩 계수)")]
        public float turnSharpness = 10f;
        [Tooltip("조준/사격 시 카메라 방향으로 도는 속도")]
        public float combatTurnSharpness = 20f;
        [Tooltip("사격 후 카메라 방향을 유지하는 시간")]
        public float combatHoldTime = 1.2f;
        [Tooltip("다운 시 카메라 앵커를 낮추는 높이")]
        public float incapCameraDrop = 0.9f;
        [Header("Dive")]
        [Tooltip("Space 를 이 시간 안에 두 번 누르면 뛰어든다 (첫 번째는 그대로 점프)")]
        public float diveDoubleTapWindow = 0.3f;
        [Tooltip("엎드렸을 때 카메라를 낮추는 양 (m)")]
        public float proneCameraDrop = 1.0f;


        [Header("Aim Twist Limit (총과 몸의 각도 제한)")]
        [Tooltip("총이 몸 정면에서 오른쪽으로 벌어질 수 있는 최대 각. 넘으면 몸이 따라 돈다")]
        public float maxAimTwistRight = 60f;
        [Tooltip("총이 몸 왼쪽(가슴 앞)으로 벌어질 수 있는 최대 각. 오른쪽 어깨 피벗이라 더 좁다")]
        public float maxAimTwistLeft = 45f;
        [Tooltip("빠르게 돌아 몸이 늦게 따라올 때도 이 각만큼 더 벌어지지 않게 강제로 붙인다")]
        public float aimTwistHardMargin = 20f;

        public SurvivorMotor Motor { get; private set; }
        public WeaponHandler Weapons { get; private set; }
        public SurvivorHealth Health { get; private set; }
        public SurvivorItems Items { get; private set; }
        public Interactor Interactor { get; private set; }
        public Flashlight Flashlight { get; private set; }
        public bool IsAiming { get; private set; }
        public bool FacingAim => IsAiming || _combatTimer > 0f;
        public Vector2 MoveInput { get; private set; }
        // 특수 감염자에게 잡힘 등 외부 요인으로 조작 불가
        public bool ControlsLocked { get; set; }

        float _combatTimer;
        float _lastJumpPress = -10f;

        void Awake()
        {
            Motor = GetComponent<SurvivorMotor>();
            Weapons = GetComponent<WeaponHandler>();
            Health = GetComponent<SurvivorHealth>();
            Items = GetComponent<SurvivorItems>();
            Interactor = GetComponent<Interactor>();
            Flashlight = GetComponent<Flashlight>();
            if (Weapons != null)
            {
                Weapons.Fired += NotifyCombatAction;
                Weapons.Shoved += NotifyCombatAction;
            }
            if (Health != null) Health.Incapacitated += OnIncapacitated;
        }

        // 조종을 넘겨받으면 씬의 로컬 카메라를 이 생존자에 붙인다 (관전 중이던 대상도 초기화)
        void OnEnable()
        {
            if (cam == null) cam = FindAnyObjectByType<ThirdPersonCamera>();
            if (cam != null)
            {
                cam.SetTarget(GetComponent<Survivor>());
                cam.Yaw = transform.eulerAngles.y;
                cam.Pitch = 0f;
            }
            if (Weapons != null) Weapons.aimCamera = cam;
            if (Interactor != null) Interactor.viewCamera = cam;
            Spectating = null;
            LockCursor(true);
        }

        void OnDisable()
        {
            if (Weapons != null) Weapons.aimCamera = null;
            if (Interactor != null) Interactor.viewCamera = null;
            if (Motor != null) Motor.SetMoveInput(Vector3.zero, false, false);
            if (Weapons != null) Weapons.TriggerHeld = Weapons.TriggerPressed = false;
            if (cam != null) cam.SetAiming(false);
            IsAiming = false;
        }

        // 무기에서 사격/근접 시 호출 → 잠시 카메라 방향 유지
        public void NotifyCombatAction() => _combatTimer = combatHoldTime;

        void OnIncapacitated()
        {
            if (!enabled) return; // 이벤트는 모든 피어에서 오지만 처리는 조종하는 쪽만
            if (Items != null) Items.Holster();
            if (Interactor != null) Interactor.CancelHold();
            // 권총 꺼내기는 WeaponHandler 가 벨트(DownedPistol)를 보고 한다 (없으면 총을 못 쓴다)
        }

#if UNITY_EDITOR || DEBUG
        // 개발용: F8 / Shift+F8 = 생존자 이동 클립 세트 비교 후보 순환 (내 화면만, 모든 생존자에 적용)
        static void DevCycleAnimSet()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null || !kb.f8Key.wasPressedThisFrame || PauseMenu.BlocksInput) return;
            SurvivorAnimSet set = SurvivorAnimSet.Cycle(kb.shiftKey.isPressed ? -1 : 1);
            GameDatabase db = GameDatabase.I;
            int n = db != null && db.survivorAnimCandidates != null ? db.survivorAnimCandidates.Length : 0;
            int i = n > 0 ? System.Array.IndexOf(db.survivorAnimCandidates, set) + 1 : 0;
            if (HUD.I != null && set != null) HUD.I.Toast($"애니메이션 {i}/{n}: {set.Label}", 2.5f);
        }
#endif

        void Update()
        {
            if (cam == null) return;
            var input = GameInput.I;
            HandleCursor(input);
#if UNITY_EDITOR || DEBUG
            DevCycleAnimSet();
            AnimEditRig.DevHotkey(); // F9 = 게임 안 애니메이션 편집기
#endif

            bool dead = Health != null && Health.IsDead;
            bool incap = Health != null && Health.IsIncapacitated;
            bool pinned = Health != null && Health.IsPinned;
            // ESC 메뉴가 열려 있으면 (또는 막 닫혔으면) 조작 입력을 받지 않는다
            bool menu = PauseMenu.BlocksInput;
            bool mouseCaptured = (Cursor.lockState == CursorLockMode.Locked || input.SimActive) && !dead && !menu;
            bool busy = (Interactor != null && Interactor.IsHolding) || (Items != null && Items.IsUsing);
            // 끌면서 소생: 홀드 중이어도 (느리게) 움직일 수 있다
            ReviveTarget dragging = Interactor != null ? Interactor.HoldTarget as ReviveTarget : null;
            bool itemOut = Items != null && Items.Equipped != ItemType.None;
            bool moveLocked = dead || incap || pinned || (busy && dragging == null) || Motor.InputLocked || ControlsLocked || menu;
            // 제압당하면 아무것도 못 한다 (팀원이 구해줘야 함). 권총 벨트가 있으면 스모커에게 끌려가는 동안은 권총을 쏜다
            bool pulledArmed = pinned && Health.IsBeingPulled && Weapons != null && Weapons.SidearmAllowed;
            bool canAct = mouseCaptured && !ControlsLocked && !pinned;
            bool canShoot = mouseCaptured && !ControlsLocked && (!pinned || pulledArmed);

            // 손전등 (T): 살아 있으면 다운/제압 중에도 켜고 끌 수 있다
            if (Flashlight != null && !dead && mouseCaptured && input.Pressed(input.Flashlight)) Flashlight.Toggle();

            UpdateSpectate(dead);
            cam.LookEnabled = !dead || Spectating != null;
            cam.ExtraDrop = (incap || dead) && Spectating == null ? incapCameraDrop : Motor.InDive ? proneCameraDrop * Motor.LieAmount : 0f;

            MoveInput = moveLocked ? Vector2.zero : input.MoveValue;
            Vector3 move = cam.PlanarForward * MoveInput.y + cam.PlanarRight * MoveInput.x;

            bool fireHeld = canShoot && input.Held(input.Fire);
            bool aimHeld = canShoot && input.Held(input.Aim);
            // 사격/조준 입력은 스프린트를 끊는다
            bool sprint = !moveLocked && input.Held(input.Sprint) && MoveInput.sqrMagnitude > 0.1f && !aimHeld && !fireHeld;
            if (sprint) _combatTimer = 0f;
            if (fireHeld && !itemOut) NotifyCombatAction();

            Motor.SetMoveInput(move, sprint, !moveLocked && input.Held(input.Crouch));
            // Space: 점프(장애물 앞이면 파쿠르). 빠르게 두 번 = 이동 방향으로 뛰어들기 (엎드려 있으면 일어선다)
            if (!moveLocked && input.Pressed(input.Jump))
            {
                if (Time.time - _lastJumpPress <= diveDoubleTapWindow && !Motor.InDive)
                {
                    Motor.Dive(move);
                    _lastJumpPress = -10f;
                }
                else
                {
                    Motor.Jump();
                    _lastJumpPress = Time.time;
                }
            }
            Motor.JumpHeld = !moveLocked && input.Held(input.Jump);

            // 뛰어드는 중·엎드림에서도 조준/사격한다 (Helldivers 2 처럼), 일어서는 중엔 총을 내린다
            IsAiming = aimHeld && !itemOut && !busy && !Motor.IsSprinting && !Motor.IsParkouring && !Motor.IsGettingUp;
            cam.SetAiming(IsAiming);

            if (Weapons != null) DriveWeapons(input, itemOut ? false : fireHeld, canShoot && !busy, incap || pulledArmed);
            if (Items != null && !incap && !dead) DriveItems(input, fireHeld, aimHeld, canAct);

            _combatTimer -= Time.deltaTime;
            // 치료/소생 중(이동 불가)에도 총·팔과 몸이 벌어지지 않게 제자리 회전은 한다.
            // 팀원에게 끌려가는 중엔 끄는 쪽이 몸 방향을 정한다
            if (dragging != null) FaceDragged(dragging);
            else if (!dead && !pinned && !ControlsLocked && !Motor.IsParkouring && !Motor.IsDiving && !Motor.IsGettingUp && (Health == null || Health.DraggedBy == null))
            {
                // 엎드림: 다리(몸 방향)는 엎드린 방향 그대로, 조준은 상체가 구르며 따라간다 (SurvivorModel)
                if (!Motor.IsProne) UpdateFacing(move, incap, moveLocked && !incap);
            }
        }

        // 끌면서 소생: 붙잡은 팀원을 바라본 채 움직인다 (총은 집어넣은 상태라 각도 제한 없음)
        void FaceDragged(ReviveTarget target)
        {
            Vector3 to = target.owner.transform.position - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.Slerp(transform.rotation, Quaternion.LookRotation(to), 1f - Mathf.Exp(-combatTurnSharpness * Time.deltaTime));
        }

        // 사망하면 살아있는 팀원을 관전
        public Survivor Spectating { get; private set; }

        void UpdateSpectate(bool dead)
        {
            // 되살아났으면 (데스매치 부활) 카메라를 내 생존자로 되돌린다
            if (!dead && Spectating != null)
            {
                Spectating = null;
                cam.SetTarget(GetComponent<Survivor>());
                return;
            }
            if (!dead || (Spectating != null && Spectating.IsAlive)) return;
            Spectating = null;
            foreach (Survivor s in Survivor.All)
            {
                if (s.transform == transform || !s.IsAlive) continue;
                Spectating = s;
                cam.SetTarget(s);
                break;
            }
        }

        void DriveWeapons(GameInput input, bool fireHeld, bool canAct, bool incap)
        {
            WeaponHandler w = Weapons;
            bool itemOut = Items != null && Items.Equipped != ItemType.None;
            w.TriggerHeld = fireHeld && canAct && !Motor.IsParkouring && !Motor.IsGettingUp;
            w.TriggerPressed = canAct && !itemOut && input.Pressed(input.Fire);
            w.IsAiming = IsAiming;
            w.Lowered = Motor.IsSprinting || Motor.IsParkouring || Motor.IsGettingUp;
            w.MoveSpeed01 = Mathf.Clamp01(Motor.PlanarVelocity.magnitude / Motor.runSpeed);
            w.Crouching = Motor.IsCrouching || incap || Motor.IsProne;
            w.Airborne = !Motor.IsGrounded;
            if (!canAct) return;

            if (input.Pressed(input.Reload)) w.RequestReload();
            if (incap) return; // 다운 중엔 권총 고정

            bool switched = false;
            if (input.Pressed(input.Slots[0])) { w.Equip(WeaponSlot.Primary); switched = true; }
            if (input.Pressed(input.Slots[1])) { w.Equip(WeaponSlot.Secondary); switched = true; }
            if (input.Pressed(input.SwapLast)) { w.SwapToPrevious(); switched = true; }
            int scroll = input.ScrollStep;
            if (scroll != 0) { w.Cycle(-scroll); switched = true; }
            if (switched && itemOut) Items.Holster();
            if (input.Pressed(input.Shove) && w.TryShove()) Items?.CancelUse();
        }

        void DriveItems(GameInput input, bool fireHeld, bool aimHeld, bool canAct)
        {
            if (!canAct) return;
            if (input.Pressed(input.Slots[3])) Items.Equip(ItemType.Medkit);
            if (input.Pressed(input.Slots[4])) Items.Equip(ItemType.Pills);
            Items.Tick(fireHeld, aimHeld, Time.deltaTime);
        }

        // locked = 이동 불가(치료/소생 중): 이동 방향은 무시하고 각도 제한만 적용
        void UpdateFacing(Vector3 move, bool incap, bool locked)
        {
            float bodyYaw = transform.eulerAngles.y;
            float targetYaw;
            float sharpness;
            // 다운 중에도 권총을 쏘기 위해 카메라 방향으로 몸을 돌린다
            if (FacingAim || incap)
            {
                targetYaw = cam.Yaw;
                sharpness = incap ? turnSharpness * 0.5f : combatTurnSharpness;
            }
            else if (!locked && move.sqrMagnitude > 0.01f)
            {
                targetYaw = Mathf.Atan2(move.x, move.z) * Mathf.Rad2Deg;
                sharpness = turnSharpness;
            }
            else
            {
                targetYaw = bodyYaw;
                sharpness = turnSharpness;
            }

            // 총(팔)은 드래그로 조준점을 따라가므로 몸이 너무 벌어지면 팔/총이 몸을 뚫는다 → 몸을 따라 돌린다.
            // 스프린트/무기 꺼내는 중엔 총이 몸 방향으로 내려가 몸을 따라가므로 제한하지 않는다 (서로 붙잡는 교착 방지)
            bool gunRaised = Weapons != null && !Weapons.Lowered && !Weapons.IsDrawing;
            float aimYaw = gunRaised ? AimYaw() : 0f;
            if (gunRaised)
            {
                float limited = LimitTwist(aimYaw, targetYaw, maxAimTwistRight, maxAimTwistLeft);
                if (Mathf.Abs(Mathf.DeltaAngle(limited, targetYaw)) > 0.5f) sharpness = Mathf.Max(sharpness, combatTurnSharpness);
                targetYaw = limited;
            }

            bodyYaw = Mathf.LerpAngle(bodyYaw, targetYaw, 1f - Mathf.Exp(-sharpness * Time.deltaTime));
            if (gunRaised) bodyYaw = ClampTwist(aimYaw, bodyYaw, maxAimTwistRight, maxAimTwistLeft, aimTwistHardMargin);
            transform.rotation = Quaternion.Euler(0f, bodyYaw, 0f);
        }

        // 총구가 실제로 향하는 수평 방향 (드래그로 카메라보다 늦다). 무기가 없으면 카메라
        float AimYaw() => GunYaw(Weapons, cam.Yaw);

        // 총구 수평 각 (무기/피벗이 없으면 fallback). 봇도 같이 쓴다
        public static float GunYaw(WeaponHandler w, float fallback)
        {
            if (w == null || w.aimPivot == null) return fallback;
            Vector3 f = w.AimForward;
            f.y = 0f;
            return f.sqrMagnitude > 0.0001f ? Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg : fallback;
        }

        // 몸 방향을 조준 방향 기준 허용각 안으로. twist > 0 = 몸이 조준보다 오른쪽 = 총이 몸 왼쪽(가슴 앞)
        // 허용각을 넘으면 뒤쪽일수록 조준 방향 쪽으로 모은다 (정후진 = 조준 방향을 본 채 뒷걸음, 180° 부근에서 좌우로 튀지 않음)
        public static float LimitTwist(float aimYaw, float yaw, float maxRight, float maxLeft)
        {
            float twist = Mathf.DeltaAngle(aimYaw, yaw);
            float limit = twist > 0f ? maxLeft : maxRight;
            float a = Mathf.Abs(twist);
            if (a <= limit) return yaw;
            a = limit * (180f - a) / (180f - limit);
            return aimYaw + Mathf.Sign(twist) * a;
        }

        // 빠르게 휙 돌렸을 때 몸이 늦게 따라와도 한계 + 여유각은 넘지 않게
        public static float ClampTwist(float aimYaw, float bodyYaw, float maxRight, float maxLeft, float margin)
        {
            float twist = Mathf.DeltaAngle(aimYaw, bodyYaw);
            return aimYaw + Mathf.Clamp(twist, -(maxRight + margin), maxLeft + margin);
        }

        // Esc 는 PauseMenu 가 처리한다. 창 밖으로 나갔다 온 뒤엔 클릭하면 다시 잠근다
        void HandleCursor(GameInput input)
        {
            if (!PauseMenu.BlocksInput && Cursor.lockState != CursorLockMode.Locked && input.Fire.WasPressedThisFrame())
                LockCursor(true);
        }

        public static void LockCursor(bool locked)
        {
            Cursor.lockState = locked ? CursorLockMode.Locked : CursorLockMode.None;
            Cursor.visible = !locked;
        }
    }
}
