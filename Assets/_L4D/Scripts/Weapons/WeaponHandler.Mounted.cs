using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 거치 무기 조작 (MountedGun). 붙잡은 동안 내 총은 집어넣고(Holstered), 소유자가 거치 무기를 조준·사격한다.
    //   조준 = 총의 회전축에서 크로스헤어 조준점으로 무거운 드래그 (WeaponData.aimSmoothTime·maxAimSpeed, 놓인 방향 기준 각도 제한)
    //   사격 = 기존 히트스캔(FireRay) + ShotRpc (서버 피해 · 다른 피어 연출 — 무기 번호 20 + 종류), 유탄발사기는 LaunchRpc → 서버가 투사체
    //   탄약 대신 과열: 한 발마다 heatPerShot, 쉬면 식는다. 1 에 닿으면 overheatResume 까지 식을 때까지 못 쏨
    //   상태(방향·과열·쏘는 중·총열 회전)는 소유자 쓰기 NV MountNet → MountedGun 이 각 피어에서 총을 돌리고 소리를 낸다
    public partial class WeaponHandler
    {
        readonly NetworkVariable<MountNet> _mountNet = new NetworkVariable<MountNet>(default, Everyone, OwnerWrite);

        MountedGun _mount, _mountActive;
        int _mountFrame = -1;
        float _mYaw, _mPitch, _mYawVel, _mPitchVel, _mHeat, _mSpin, _mBloom, _mNextShot, _mLastShot = -10f;
        float _mountSince = -10f, _mountSeenAt = -10f, _dismountAt = -10f, _dismountSent = -10f, _srvNextLaunch;
        bool _mOverheated;
        int _mShots, _remoteMountShots;
        // FireRay 가 건너뛸 콜라이더 (거치 무기 자신)
        Transform _rayIgnore;

        // 지금 붙잡은 거치 무기 (모든 피어 — 거치 무기의 복제된 조작자로 계산, 프레임마다 한 번)
        public MountedGun Mount
        {
            get
            {
                if (_mountFrame != Time.frameCount)
                {
                    _mountFrame = Time.frameCount;
                    MountedGun m = MountedGun.All.Count > 0 ? MountedGun.Of(_survivor) : null;
                    if (m != null && m != _mount) _mountSeenAt = Time.time; // 붙잡은 그 프레임의 E 를 내리기로 치지 않게
                    _mount = m;
                }
                return _mount;
            }
        }

        public bool Mounted => Mount != null;
        // 방금 내렸다 (같은 E 로 다시 붙잡지 않게 — Interactor)
        public bool JustDismounted => Time.time - _dismountAt < 0.35f;
        // 붙잡은 직후의 E 는 내리기로 치지 않는다
        public bool CanDismount => Mounted && Time.time - _mountSeenAt > 0.3f;
        public float MountHeat => Owner ? _mHeat : _mountNet.Value.heat / 255f;
        public bool MountOverheated => Owner ? _mOverheated : (_mountNet.Value.flags & MountNet.Overheated) != 0;
        public float MountSpinUp => _mSpin;
        // 거치 무기 총구가 실제로 가리키는 지점 · 탄퍼짐 (HUD 레티클)
        public Vector3 MountAimPoint { get; private set; }
        public float MountSpread { get; private set; }

        // MountedGun: 조작자의 총 상태 (소유자 = 이 프레임 로컬 값, 다른 피어 = 복제 값)
        public bool ReadMount(out MountNet m, out bool owner)
        {
            owner = Owner;
            if (owner)
            {
                m = LocalMountNet();
                return _mountActive != null;
            }
            m = _mountNet.Value;
            return true;
        }

        // 서버: 강제로 내려놓을 때 마지막 과열
        public void MountReport(out float heat, out bool overheated)
        {
            heat = MountHeat;
            overheated = MountOverheated;
        }

        MountNet LocalMountNet()
        {
            byte flags = 0;
            WeaponData d = _mountActive != null ? _mountActive.Data : null;
            float interval = d != null ? d.FireInterval : 0.1f;
            if (Time.time - _mLastShot < Mathf.Max(0.12f, interval * 1.6f)) flags |= MountNet.Firing;
            if (_mSpin > 0.05f && d != null && d.spinUpTime > 0f && TriggerHeld && !_mOverheated) flags |= MountNet.Spinning;
            if (_mOverheated) flags |= MountNet.Overheated;
            return new MountNet { yaw = _mYaw, pitch = _mPitch, heat = (byte)Mathf.RoundToInt(Mathf.Clamp01(_mHeat) * 255f), flags = flags };
        }

        // 개발: 과열 값 (소유자)
        public void DevSetMountHeat(float heat)
        {
            _mHeat = Mathf.Clamp01(heat);
            if (_mHeat >= 1f) _mOverheated = true;
            _mLastShot = Time.time;
        }

        // 소유자: E / Space = 내리기
        public void RequestDismount()
        {
            MountedGun g = Mount;
            if (g == null || !CanDismount || Time.time - _dismountSent < 0.5f) return;
            _dismountAt = _dismountSent = Time.time;
            if (Auth) g.ServerRelease(_mHeat, _mOverheated, _mYaw, _mPitch);
            else if (IsSpawned) DismountRpc(_mHeat, _mOverheated, _mYaw, _mPitch);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void DismountRpc(float heat, bool overheated, float yaw, float pitch)
        {
            MountedGun g = Mount;
            if (g != null) g.ServerRelease(heat, overheated, yaw, pitch);
        }

        // 소유자: 매 프레임 (LateUpdateBody — 내 총 조준·사격 뒤)
        void UpdateMounted(float dt)
        {
            MountedGun g = Mount;
            if (g != _mountActive)
            {
                if (_mountActive != null) OnUnmounted();
                _mountActive = g;
                if (g != null) OnMounted(g);
            }
            if (g == null) return;
            WeaponData d = g.Data;
            if (d == null || g.pitchPivot == null) return;

            // 조준: 총의 회전축 → 크로스헤어 조준점 (무거운 드래그). 놓인 방향에서 좌우·위아래 제한
            Vector3 to = AimPoint - g.pitchPivot.position;
            if (to.sqrMagnitude < 1f) to = g.pitchPivot.forward;
            float ty = g.ClampYaw(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg);
            float tp = g.ClampPitch(-Mathf.Atan2(to.y, new Vector2(to.x, to.z).magnitude) * Mathf.Rad2Deg);
            float smooth = d.aimSmoothTime * Mathf.Lerp(1f, 0.85f, AimBlend);
            _mYaw = g.ClampYaw(Mathf.SmoothDampAngle(_mYaw, ty, ref _mYawVel, smooth, d.maxAimSpeed, dt));
            _mPitch = g.ClampPitch(Mathf.SmoothDampAngle(_mPitch, tp, ref _mPitchVel, smooth, d.maxAimSpeed, dt));
            g.ApplyPose(_mYaw, _mPitch);

            // 총열 회전 (미니건: 다 돌아야 쏜다) · 과열 · 사격
            bool trigger = (TriggerHeld || TriggerPressed) && !_mOverheated && Time.time - _dismountSent > 1f; // 한 프레임 클릭도 한 발
            if (d.spinUpTime > 0f) _mSpin = Mathf.MoveTowards(_mSpin, trigger ? 1f : 0f, dt / (trigger ? d.spinUpTime : d.spinUpTime * 2.2f));
            else _mSpin = trigger ? 1f : 0f;
            _mBloom = Mathf.MoveTowards(_mBloom, 0f, d.bloomRecovery * dt);
            int fired = 0;
            if (trigger && _mSpin >= 1f)
            {
                float interval = d.FireInterval;
                if (Time.time - _mNextShot > interval) _mNextShot = Time.time;
                while (Time.time >= _mNextShot && fired < 4 && !_mOverheated)
                {
                    MountedShoot(g, d);
                    fired++;
                    _mNextShot += interval;
                    _mHeat += d.heatPerShot;
                    if (_mHeat >= 1f)
                    {
                        _mHeat = 1f;
                        _mOverheated = true;
                    }
                }
            }
            if (fired > 0) _mLastShot = Time.time;
            else if (Time.time - _mLastShot > d.coolDelay) _mHeat = Mathf.Max(0f, _mHeat - d.coolRate * dt);
            if (_mOverheated && _mHeat <= d.overheatResume) _mOverheated = false;

            MountSpread = Mathf.Lerp(d.hipSpread, d.aimSpread, AimBlend) + _mBloom;
            Transform muzzle = g.Muzzle;
            float range = Mathf.Min(d.range, 200f);
            if (d.launchSpeed > 0f)
            {
                // 유탄: 포물선이 처음 닿는 곳 (PlayerController 가 같은 궤적을 선으로 그린다)
                ThrowArc.Predict(muzzle.position, g.pitchPivot.forward * d.launchSpeed, ownerRoot, true, out Vector3 land);
                MountAimPoint = land;
            }
            else
                MountAimPoint = PhysicsUtil.Raycast(muzzle.position, g.pitchPivot.forward, range, Layers.ShootMask, ownerRoot, out RaycastHit hit)
                    ? hit.point
                    : muzzle.position + g.pitchPivot.forward * range;

            if (IsSpawned)
            {
                MountNet cur = _mountNet.Value, now = LocalMountNet();
                if (cur.flags != now.flags || cur.heat != now.heat || Mathf.Abs(Mathf.DeltaAngle(cur.yaw, now.yaw)) > 0.05f || Mathf.Abs(cur.pitch - now.pitch) > 0.05f)
                    _mountNet.Value = now;
            }
        }

        void OnMounted(MountedGun g)
        {
            _mountSince = Time.time;
            _mHeat = g.RestHeat(out _mOverheated);
            _mYaw = g.Yaw;
            _mPitch = g.Pitch;
            _mYawVel = _mPitchVel = 0f;
            _mSpin = _mBloom = 0f;
            _mLastShot = -10f;
            if (_reloading) CancelReload();
        }

        void OnUnmounted()
        {
            _dismountAt = Time.time;
            _mSpin = 0f;
            _mLastShot = -10f;
            if (IsSpawned)
            {
                MountNet m = _mountNet.Value;
                m.flags = 0;
                _mountNet.Value = m;
            }
            // 내 총을 다시 꺼낸다
            WeaponInstance w = Current;
            if (w != null)
            {
                _drawEnd = Time.time + w.data.drawTime;
                PlayWeaponSound(w.data.sounds.draw);
            }
        }

        void MountedShoot(MountedGun g, WeaponData d)
        {
            Vector3 origin = g.Muzzle.position;
            Vector2 r = Random.insideUnitCircle * (Mathf.Lerp(d.hipSpread, d.aimSpread, AimBlend) + _mBloom);
            Vector3 dir = g.pitchPivot.rotation * Quaternion.Euler(r.y, r.x, 0f) * Vector3.forward;
            _mShots++;
            bool local = LocalSound;
            if (d.launchSpeed > 0f)
            {
                // 유탄: 서버가 투사체를 띄운다 (호스트는 바로, 클라이언트는 요청)
                Vector3 o = origin + dir * 0.25f, v = dir * d.launchSpeed;
                if (Auth) g.ServerLaunch(o, v, _survivor);
                g.PlayShot();
                Sfx.PlayGunshot(d.sounds, origin, local);
                if (IsSpawned && Net.IsOnline) LaunchRpc(o, v);
            }
            else
            {
                Impacts.Clear();
                _rayIgnore = g.transform;
                FireRay(origin, dir, d, _mShots % Mathf.Max(1, d.tracerEvery) == 0);
                _rayIgnore = null;
                g.PlayShot();
                // 미니건은 연사 루프(MountedGun)가 가까운 소리 — 먼 총성만 세 발에 한 번
                if (!d.loopFireSound) Sfx.PlayGunshot(d.sounds, origin, local);
                if (Auth) Noise.Emit(ownerRoot.position, GunshotRadius(d), _survivor);
                if (IsSpawned && Net.IsOnline) ShotRpc((sbyte)Db.IndexOf(d), origin, false, Impacts.ToArray());
            }
            // 반동: 거치 무기 총구에 → 같은 드래그로 돌아온다
            _mPitch -= d.recoilPitch * Random.Range(0.7f, 1.2f);
            _mYaw += Random.Range(-d.recoilYaw, d.recoilYaw);
            _mBloom = Mathf.Min(_mBloom + d.bloomPerShot, d.maxBloom);
            if (aimCamera != null) aimCamera.AddKick(-d.cameraKick, Random.Range(-0.5f, 0.5f) * d.cameraKick);
            Fired?.Invoke();
        }

        // 원격 사격 연출 (ShotRpc 가 거치 무기 번호면): 섬광·탄피·총성
        void RemoteMountedShot(WeaponData d, Vector3 origin)
        {
            MountedGun g = Mount;
            if (g != null) g.PlayShot();
            if (!d.loopFireSound || ++_remoteMountShots % 3 == 0) Sfx.PlayGunshot(d.sounds, origin);
        }

        // 다른 피어: 섬광·발사음. 서버: 검사 후 유탄 투사체
        [Rpc(SendTo.NotMe)]
        void LaunchRpc(Vector3 origin, Vector3 velocity)
        {
            MountedGun g = Mount;
            WeaponData d = g != null ? g.Data : null;
            if (d == null) return;
            g.PlayShot();
            Sfx.PlayGunshot(d.sounds, origin);
            if (!IsServer) return;
            // 총구 근처에서 · 정해진 속도 이하로 · 연사 간격 안에서만
            if ((origin - g.Muzzle.position).sqrMagnitude > 3f * 3f || velocity.magnitude > d.launchSpeed * 1.1f || Time.time < _srvNextLaunch) return;
            _srvNextLaunch = Time.time + d.FireInterval * 0.6f;
            g.ServerLaunch(origin, velocity, _survivor);
        }
    }
}
