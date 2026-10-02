using System;
using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 생존자 무기 처리 (플레이어/봇 공용).
    //
    // Drag 관성: 총구(aimPivot)는 조준점(AimPoint)을 즉시 보지 않고 SmoothDampAngle 로 따라간다.
    // 반동은 총구 각도에 직접 더해지고 같은 드래그로 다시 조준점으로 끌려온다. 탄은 총구 방향으로 나간다.
    // 컨트롤러(PlayerController/봇)는 매 프레임 입력 필드를 채우고, 실제 처리는 카메라 이후 LateUpdate 에서 한다.
    [DefaultExecutionOrder(100)]
    public class WeaponHandler : MonoBehaviour
    {
        [Header("Rig")]
        public Transform aimPivot;
        public Transform ownerRoot;
        [Tooltip("플레이어: 크로스헤어 조준점을 여기서 가져온다. 봇은 비워두고 AimPoint 를 직접 설정")]
        public ThirdPersonCamera aimCamera;
        public Team team = Team.Survivor;

        [Header("Loadout")]
        public WeaponData startPrimary;
        public WeaponData startSecondary;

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

        [Header("Shove")]
        public float shoveRange = 2.0f;
        public float shoveAngle = 70f;
        public float shoveCooldown = 0.6f;
        public float shoveDamage = 4f;
        [Tooltip("연속 밀치기 이 횟수 이후 피로 쿨다운")]
        public int shoveFatigueCount = 4;
        public float shoveFatigueCooldown = 1.2f;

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

        readonly WeaponInstance[] _slots = new WeaponInstance[2];
        int _current = -1, _previous = -1;
        WeaponModel _model;
        Survivor _survivor;

        float _aimYaw, _aimPitch, _yawVelocity, _pitchVelocity;
        float _bloom;
        float _nextFireTime;
        bool _reloading;
        float _reloadStart, _reloadEnd;
        float _drawEnd;
        float _lowered, _loweredVelocity;
        float _bobPhase, _bobAmount;
        float _nextShoveTime, _shoveChainReset, _shoveAnim;
        int _shoveChain;
        bool _reloadMidPlayed;

        static readonly Collider[] Overlap = new Collider[32];
        static readonly HashSet<IShoveable> ShovedSet = new HashSet<IShoveable>();

        bool _holstered;

        // 아이템(구급상자 등)을 들고 있는 동안 총을 숨기고 사격 불가
        public bool Holstered
        {
            get => _holstered;
            set
            {
                _holstered = value;
                if (value) CancelReload();
                if (_model != null) _model.gameObject.SetActive(!value);
            }
        }

        public WeaponInstance Current => _current >= 0 ? _slots[_current] : null;
        public WeaponInstance GetSlot(WeaponSlot slot) => _slots[(int)slot];
        public WeaponModel Model => _model;
        public bool IsReloading => _reloading;
        public float ReloadProgress => _reloading ? Mathf.InverseLerp(_reloadStart, _reloadEnd, Time.time) : 0f;
        public bool IsDrawing => Time.time < _drawEnd;
        public bool IsLowered => _lowered > 0.35f;
        public float CurrentSpread { get; private set; }
        public Vector3 MuzzlePosition => _model != null && _model.muzzle != null ? _model.muzzle.position : aimPivot.position;
        public Vector3 AimForward => aimPivot.forward;
        // 총구가 실제로 가리키는 지점 (HUD 원형 레티클)
        public Vector3 WeaponAimPoint { get; private set; }
        // 총구와 조준점 사이 각도 차 (드래그 지연량)
        public float AimError { get; private set; }
        public float ShoveAnim => _shoveAnim;
        // 현재 이동 보빙 (도): x = 좌우, y = 상하
        public Vector2 MoveBob { get; private set; }
        // 로컬 플레이어의 무기 소리는 공간감을 줄여 크게 들리게 한다
        bool LocalSound => _survivor != null && _survivor.isPlayer;

        void Awake()
        {
            if (ownerRoot == null) ownerRoot = transform;
            _aimYaw = ownerRoot.eulerAngles.y;
            _survivor = ownerRoot.GetComponent<Survivor>();
        }

        void Start()
        {
            if (startSecondary != null) Give(startSecondary);
            if (startPrimary != null) Give(startPrimary);
            AimPoint = ownerRoot.position + ownerRoot.forward * 20f + Vector3.up * 1.4f;
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            WeaponData data = Current?.data;
            if (aimCamera != null)
            {
                AimPoint = aimCamera.GetAimPoint(data != null ? data.range : 100f, Layers.ShootMask, out _, out _);
                AimBlend = aimCamera.AimBlend;
            }
            else AimBlend = Mathf.MoveTowards(AimBlend, IsAiming ? 1f : 0f, dt * 8f);

            UpdateAim(data, dt);
            UpdateSpread(data, dt);
            UpdateReload();
            UpdateFire();
            UpdateWeaponAimPoint(data);
            TriggerPressed = false;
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

            // 스프린트/무기 꺼내는 중: 몸 방향으로 총구를 내린다
            _lowered = Mathf.SmoothDamp(_lowered, Lowered || IsDrawing ? 1f : 0f, ref _loweredVelocity, 0.1f);
            targetYaw = Mathf.LerpAngle(targetYaw, ownerRoot.eulerAngles.y, _lowered);
            targetPitch = Mathf.Lerp(targetPitch, loweredPitch, _lowered);

            _aimYaw = Mathf.SmoothDampAngle(_aimYaw, targetYaw, ref _yawVelocity, smooth, maxSpeed, dt);
            _aimPitch = Mathf.SmoothDampAngle(_aimPitch, targetPitch, ref _pitchVelocity, smooth, maxSpeed, dt);
            _aimPitch = Mathf.Clamp(_aimPitch, -85f, 85f);

            // 제자리 흔들림 (숨쉬기, 조준 중엔 작게)
            float amp = (data != null ? data.sway : 0.5f) * Mathf.Lerp(1f, 0.35f, AimBlend);
            float t = Time.time * swayFrequency;
            float swayYaw = (Mathf.PerlinNoise(t, 0.37f) - 0.5f) * 2f * amp;
            float swayPitch = (Mathf.PerlinNoise(0.71f, t) - 0.5f) * 2f * amp;

            UpdateMoveBob(data, dt);
            aimPivot.rotation = Quaternion.Euler(_aimPitch + swayPitch + MoveBob.y, _aimYaw + swayYaw + MoveBob.x, 0f);

            // 밀치기 찌르기 연출
            _shoveAnim = Mathf.MoveTowards(_shoveAnim, 0f, dt * 4f);
            if (_model != null && data != null)
            {
                float push = Mathf.Sin(_shoveAnim * Mathf.PI) * 0.28f;
                _model.transform.localPosition = data.holdOffset + new Vector3(-push * 0.3f, 0f, push);
                _model.transform.localRotation = Quaternion.Euler(0f, -push * 60f, -push * 40f);
            }
        }

        // 이동 보빙: 걸음에 맞춰 총구가 8자로 흔들린다 (좌우 sinφ, 상하 sin2φ). 이동 시 탄퍼짐 대신 적용.
        void UpdateMoveBob(WeaponData data, float dt)
        {
            float target = Airborne ? 0f : MoveSpeed01 * (data != null ? data.moveBobScale : 1f)
                                           * Mathf.Lerp(1f, aimBobMultiplier, AimBlend) * (Crouching ? crouchBobMultiplier : 1f);
            _bobAmount = Mathf.Lerp(_bobAmount, target, 1f - Mathf.Exp(-8f * dt));
            if (!Airborne && MoveSpeed01 > 0.05f)
                _bobPhase += dt * bobFrequency * 2f * Mathf.PI * Mathf.Lerp(0.6f, 1f, MoveSpeed01);
            MoveBob = new Vector2(Mathf.Sin(_bobPhase) * bobYaw, Mathf.Sin(_bobPhase * 2f) * bobPitch) * _bobAmount;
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
            if (w == null || _holstered) return;
            bool wants = w.data.fireMode == FireMode.Auto ? TriggerHeld : TriggerPressed;
            if (!wants) return;
            if (IsLowered || IsDrawing) return;

            if (_reloading)
            {
                if (w.data.shellReload && w.magazine > 0) CancelReload(); // 샷건은 장전 중 사격으로 끊을 수 있다
                else return;
            }
            if (Time.time < _nextFireTime) return;

            if (w.magazine <= 0)
            {
                if (TriggerPressed && !w.HasReserve) PlayWeaponSound(w.data.sounds.dryFire);
                if (TriggerPressed || w.data.fireMode == FireMode.Auto) RequestReload();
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

            if (_model != null) _model.PlayFlash();
            Sfx.Play(d.sounds.fire, origin, 1f, 1f, LocalSound);
            // 펌프 액션: 다음 탄을 약실에 넣는 소리
            if (w.magazine > 0) Sfx.PlayAttached(d.sounds.cycle, ownerRoot, Vector3.up * 1.3f, 1f, 1f, d.sounds.cycleDelay, LocalSound);
            if (aimCamera != null) aimCamera.AddKick(-d.cameraKick, UnityEngine.Random.Range(-0.5f, 0.5f) * d.cameraKick);
            Noise.Emit(ownerRoot.position, Noise.GunshotRadius, _survivor);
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

                IDamageable target = Hitbox.Resolve(h.collider, out Hitbox hb);
                if (target == null)
                {
                    FX.Impact(h.point, h.normal, Surface.Environment);
                    Sfx.Play(Sfx.Bank.bulletConcrete, h.point + h.normal * 0.1f);
                    end = h.point;
                    break;
                }
                if (target == last || !target.IsAlive) continue;
                last = target;

                bool head = hb != null && hb.isHead;
                // 차량 등 중립 물체: 피해만 전달하고 벽처럼 멈춘다
                if (target.Team == Team.Neutral)
                {
                    target.TakeDamage(new DamageInfo
                    {
                        amount = d.damage, type = DamageType.Bullet, point = h.point, direction = dir,
                        attacker = ownerRoot.gameObject, attackerTeam = team,
                    });
                    FX.Impact(h.point, h.normal, Surface.Environment);
                    Sfx.Play(Sfx.Bank.bulletMetal, h.point + h.normal * 0.1f);
                    end = h.point;
                    break;
                }
                var info = new DamageInfo
                {
                    amount = d.damage * Falloff(d, h.distance) * (hb != null ? hb.damageMultiplier : 1f),
                    type = DamageType.Bullet,
                    point = h.point,
                    direction = dir,
                    attacker = ownerRoot.gameObject,
                    attackerTeam = team,
                    headshot = head,
                    stagger = d.stagger,
                };
                target.TakeDamage(info);
                FX.Impact(h.point, h.normal, Surface.Flesh);
                Sfx.Play(head ? Sfx.Bank.bulletHeadshot : Sfx.Bank.bulletFlesh, h.point);

                if (target.Team != team) HitConfirmed?.Invoke(head, !target.IsAlive);
                if (target.Team == team || penetration-- <= 0)
                {
                    end = h.point;
                    break;
                }
            }

            if (tracer) FX.Tracer(origin, end, new Color(1f, 0.85f, 0.55f, 0.8f));
        }

        static float Falloff(WeaponData d, float distance)
        {
            if (distance <= d.falloffStart) return 1f;
            return Mathf.Lerp(1f, d.minDamageScale, Mathf.InverseLerp(d.falloffStart, d.range, distance));
        }

        // ---------------- Reload ----------------

        public void RequestReload()
        {
            WeaponInstance w = Current;
            if (w == null || _reloading || !w.CanReload || IsDrawing) return;
            _reloading = true;
            _reloadStart = Time.time;
            _reloadEnd = Time.time + (w.data.shellReload ? w.data.shellReloadTime : w.data.reloadTime);
            _reloadMidPlayed = false;
            PlayWeaponSound(w.data.sounds.reloadStart);
        }

        public void CancelReload() => _reloading = false;

        void PlayWeaponSound(SoundDef def) => Sfx.PlayAttached(def, ownerRoot, Vector3.up * 1.3f, 1f, 1f, 0f, LocalSound);

        void UpdateReload()
        {
            if (!_reloading) return;
            WeaponInstance w = Current;
            if (w != null && !w.data.shellReload && !_reloadMidPlayed && ReloadProgress >= 0.6f)
            {
                _reloadMidPlayed = true;
                PlayWeaponSound(w.data.sounds.reloadMid);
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
                    Sfx.PlayAttached(w.data.sounds.reloadEnd, ownerRoot, Vector3.up * 1.3f, 1f, 1f, 0.12f, LocalSound);
                }
                return;
            }

            int need = w.data.magazineSize - w.magazine;
            int take = w.data.infiniteReserve ? need : Mathf.Min(need, w.reserve);
            w.magazine += take;
            if (!w.data.infiniteReserve) w.reserve -= take;
            _reloading = false;
            PlayWeaponSound(w.data.sounds.reloadEnd);
        }

        // ---------------- Inventory ----------------

        // 무기를 받는다. 같은 무기면 탄약 보충. 교체된 기존 무기 데이터를 반환 (드롭용)
        public WeaponData Give(WeaponData data)
        {
            int i = (int)data.slot;
            WeaponInstance old = _slots[i];
            if (old != null && old.data == data)
            {
                old.Refill();
                return null;
            }
            _slots[i] = new WeaponInstance(data);
            if (_current == i) _current = -1; // 같은 슬롯 모델 교체
            Equip(data.slot);
            return old?.data;
        }

        public bool RefillAmmo()
        {
            WeaponInstance p = _slots[(int)WeaponSlot.Primary];
            if (p == null || p.reserve >= p.data.maxReserve) return false;
            p.reserve = p.data.maxReserve;
            return true;
        }

        public void Equip(WeaponSlot slot)
        {
            int i = (int)slot;
            if (_slots[i] == null || i == _current) return;
            CancelReload();
            if (_current >= 0) _previous = _current;
            _current = i;
            SpawnModel();
            _drawEnd = Time.time + Current.data.drawTime;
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
            if (d == null || d.modelPrefab == null) return;
            GameObject go = Instantiate(d.modelPrefab, aimPivot);
            go.transform.localPosition = d.holdOffset;
            go.transform.localRotation = Quaternion.identity;
            go.SetActive(!_holstered);
            _model = go.GetComponent<WeaponModel>();
        }

        // ---------------- Shove ----------------

        public bool TryShove()
        {
            if (Time.time < _nextShoveTime) return false;
            if (Time.time > _shoveChainReset) _shoveChain = 0;
            _shoveChain++;
            _shoveChainReset = Time.time + 1.5f;
            _nextShoveTime = Time.time + (_shoveChain > shoveFatigueCount ? shoveFatigueCooldown : shoveCooldown);
            _shoveAnim = 1f;

            Vector3 forward = Quaternion.Euler(0f, _aimYaw, 0f) * Vector3.forward;
            Vector3 origin = ownerRoot.position + Vector3.up;
            int n = Physics.OverlapSphereNonAlloc(origin + forward * (shoveRange * 0.5f), shoveRange * 0.75f, Overlap, Layers.CharacterMask, QueryTriggerInteraction.Ignore);
            ShovedSet.Clear();
            Sfx.Play(Sfx.Bank.shoveSwing, origin + forward * 0.5f, 1f, 1f, LocalSound);
            bool hitAny = false;
            for (int i = 0; i < n; i++)
            {
                Collider c = Overlap[i];
                if (c.transform.IsChildOf(ownerRoot)) continue;
                var s = c.GetComponentInParent<IShoveable>();
                if (s == null || !ShovedSet.Add(s)) continue;

                Vector3 to = c.transform.position - ownerRoot.position;
                to.y = 0f;
                if (to.magnitude > 0.8f && Vector3.Angle(forward, to) > shoveAngle) continue;
                Vector3 dir = to.sqrMagnitude > 0.01f ? to.normalized : forward;
                s.Shove(dir, ownerRoot.gameObject);
                if (!hitAny)
                {
                    hitAny = true;
                    Sfx.Play(Sfx.Bank.shoveHit, c.bounds.center, 1f, 1f, LocalSound);
                }

                if (s is IDamageable dmg && dmg.Team != team)
                    dmg.TakeDamage(new DamageInfo
                    {
                        amount = shoveDamage, type = DamageType.Shove, point = c.bounds.center, direction = dir,
                        attacker = ownerRoot.gameObject, attackerTeam = team,
                    });
            }
            Shoved?.Invoke();
            return true;
        }
    }
}
