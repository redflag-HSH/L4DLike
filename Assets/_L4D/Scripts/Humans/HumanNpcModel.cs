using System.Collections;
using UnityEngine;

namespace L4D
{
    // 인간형 적의 표현 (각 피어 로컬): Kevin 마네킹 + 생존자와 같은 클립 재생(SurvivorAnimator: 8방향 이동 + 무기 팔 클립 + 사망 클립)
    // → 상체를 조준 쪽으로 비틀고 → 총(조준 피벗)을 오른쪽 어깨에 → 손은 무기 팔 클립에서 구운 손 자세로 IK (SurvivorModel 과 같은 규칙).
    // 상태는 HumanNPC 의 복제값(속도·조준·재장전·사망)만 읽는다.
    [DefaultExecutionOrder(120)]
    public class HumanNpcModel : MonoBehaviour
    {
        [Tooltip("마네킹의 Animator (꺼진 채, 휴머노이드 아바타)")]
        public Animator animator;
        public bool female;
        [Tooltip("조준 피벗(총 개머리 기준)의 오른쪽 어깨 기준 위치 (몸통 좌표: x 오른쪽, y 위, z 앞)")]
        public Vector3 shoulderToPivot = Vector3.zero; // 총 정렬 기준 = 오른쪽 어깨 관절 (생존자와 같음)
        [Tooltip("총구 방향을 상체가 따라가는 비율 (좌우 / 위아래)")]
        public Vector2 bodyAimShare = new Vector2(0.7f, 0.45f);

        HumanNPC _npc;
        SurvivorAnimator _anim;
        SurvivorAnimSet _set;
        Transform _pivot;
        WeaponModel _gun;
        WeaponData _gunData;
        Transform _spine, _chest, _upperChest, _neck, _head;
        readonly Transform[] _upperArm = new Transform[2], _lowerArm = new Transform[2], _hand = new Transform[2];
        readonly Transform[] _middle = new Transform[2], _index = new Transform[2], _little = new Transform[2];
        float _legLength, _palmLength, _speed, _moveAngle, _dead, _reloadBlend, _aimYaw, _aimPitch;
        int _steps;
        bool _ready, _deadLayer;
        Quaternion _chestBindRel = Quaternion.identity;

        public WeaponModel Gun => _gun;
        public string Info => _anim != null ? $"{_anim.Describe()} dead={_dead:F2} reload={_reloadBlend:F2} gun={(_gunData != null ? _gunData.name : "-")}" : "no anim";

        void Start()
        {
            _npc = GetComponent<HumanNPC>();
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return;
            animator.enabled = false;
            Transform B(HumanBodyBones b) => animator.GetBoneTransform(b);
            _spine = B(HumanBodyBones.Spine);
            _chest = B(HumanBodyBones.Chest);
            _upperChest = B(HumanBodyBones.UpperChest);
            _neck = B(HumanBodyBones.Neck);
            _head = B(HumanBodyBones.Head);
            for (int s = 0; s < 2; s++)
            {
                bool l = s == 0;
                _upperArm[s] = B(l ? HumanBodyBones.LeftUpperArm : HumanBodyBones.RightUpperArm);
                _lowerArm[s] = B(l ? HumanBodyBones.LeftLowerArm : HumanBodyBones.RightLowerArm);
                _hand[s] = B(l ? HumanBodyBones.LeftHand : HumanBodyBones.RightHand);
                _middle[s] = B(l ? HumanBodyBones.LeftMiddleProximal : HumanBodyBones.RightMiddleProximal);
                _index[s] = B(l ? HumanBodyBones.LeftIndexProximal : HumanBodyBones.RightIndexProximal);
                _little[s] = B(l ? HumanBodyBones.LeftLittleProximal : HumanBodyBones.RightLittleProximal);
            }
            Transform ul = B(HumanBodyBones.RightUpperLeg), ll = B(HumanBodyBones.RightLowerLeg), ft = B(HumanBodyBones.RightFoot);
            _legLength = Vector3.Distance(ul.position, ll.position) + Vector3.Distance(ll.position, ft.position);
            _palmLength = _middle[1] != null ? Vector3.Distance(_hand[1].position, _middle[1].position) * 0.85f : 0.07f;
            _chestBindRel = Quaternion.Inverse(transform.rotation) * _chest.rotation;

            _pivot = new GameObject("AimPivot").transform;
            _pivot.SetParent(transform, false);
            _aimYaw = transform.eulerAngles.y;

            GameDatabase db = GameDatabase.I;
            _set = db != null ? db.survivorAnims : null;
            if (_set != null && _set.IsValid) _anim = new SurvivorAnimator(animator, _set, _legLength, name);
            if (_npc != null) _npc.ReloadStarted += OnReload;
            _ready = true;
        }

        ReloadPropDriver _props; // 장전 소품 (탄창·산탄)

        void OnDestroy()
        {
            _props?.Clear();
            if (_anim != null) _anim.Destroy();
            if (_npc != null) _npc.ReloadStarted -= OnReload;
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_LateUpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.HumanNpcModel.LateUpdate");
        void LateUpdate() { using (s_LateUpdateMarker.Auto()) LateUpdateBody(); }

        void LateUpdateBody()
        {
            if (!_ready || _npc == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            bool dead = _npc.IsDead;
            _dead = Mathf.MoveTowards(_dead, dead ? 1f : 0f, dt * 2.5f);
            if (dead && !_deadLayer) OnDeath();
            if (!dead) EnsureGun();

            Vector3 vel = _npc.Velocity;
            vel.y = 0f;
            float speed = dead ? 0f : vel.magnitude;
            _speed = Mathf.Lerp(_speed, speed, 1f - Mathf.Exp(-10f * dt));
            if (speed > 0.3f)
                _moveAngle = Mathf.DeltaAngle(0f, Mathf.LerpAngle(_moveAngle, Vector3.SignedAngle(transform.forward, vel, Vector3.up), 1f - Mathf.Exp(-10f * dt)));
            float rp = _npc.ReloadProgress;
            _reloadBlend = Mathf.MoveTowards(_reloadBlend, rp >= 0f ? 1f : 0f, dt * 6f);

            if (_anim != null && _anim.IsValid)
            {
                _anim.Evaluate(new SurvivorAnimator.State
                {
                    speed = speed,
                    moveAngle = _moveAngle,
                    armWeight = _gun != null && !dead ? 1f : 0f,
                    reloadWeight = _reloadBlend,
                    reloadProgress = Mathf.Max(0f, rp),
                    grounded = _set.overrideGait ? _set.gait.grounded : 0f,
                    actionDead = _dead,
                }, dt);
                // 발소리 (걸음 클립 위상이 착지를 지날 때)
                if (_anim.Steps != _steps)
                {
                    _steps = _anim.Steps;
                    if (speed > 0.5f && Sfx.Bank != null) Sfx.Play(Sfx.Bank.footstep, transform.position, 0.7f, 0.95f);
                }
            }
            if (dead) return;

            // 조준 (복제값은 0.1초마다라 평활)
            Vector2 a = _npc.Aim;
            float k = 1f - Mathf.Exp(-14f * dt);
            _aimYaw = Mathf.LerpAngle(_aimYaw, a.x, k);
            _aimPitch = Mathf.Lerp(_aimPitch, a.y, k);
            float w = 1f - _dead;
            float relYaw = Mathf.Clamp(Mathf.DeltaAngle(transform.eulerAngles.y, _aimYaw), -75f, 75f) * w;
            float pitch = Mathf.Clamp(_aimPitch, -60f, 60f) * w;
            Vector3 up = Vector3.up, right = transform.right, fwd = transform.forward;
            float yawShare = relYaw * bodyAimShare.x, pitchShare = pitch * bodyAimShare.y;
            Twist(_spine, up, right, yawShare * 0.35f, pitchShare * 0.3f);
            Twist(_chest, up, right, yawShare * 0.35f, pitchShare * 0.4f);
            if (_upperChest != null) Twist(_upperChest, up, right, yawShare * 0.3f, pitchShare * 0.3f);
            Twist(_neck, up, right, relYaw * 0.12f, pitch * 0.2f);
            Twist(_head, up, right, relYaw * 0.12f, pitch * 0.3f);

            // 총: 오른쪽 어깨 + 조준 방향 (재장전 중엔 오른쪽으로 굴리고 총구를 내린다)
            Quaternion aimRot = Quaternion.Euler(_aimPitch, _aimYaw, 0f);
            Vector3 sh = _upperArm[1].position;
            Vector3 bodyRight = Quaternion.AngleAxis(yawShare, up) * right, bodyFwd = Quaternion.AngleAxis(yawShare, up) * fwd;
            _pivot.SetPositionAndRotation(sh + bodyRight * shoulderToPivot.x + up * shoulderToPivot.y + bodyFwd * shoulderToPivot.z, aimRot);
            if (_gun != null && _gunData != null)
            {
                float tilt = _reloadBlend * (_gunData.pellets > 1 ? 0.8f : _gunData.slot == WeaponSlot.Secondary ? 0.5f : 1f);
                _gun.transform.localPosition = _gunData.holdOffset;
                _gun.transform.localRotation = Quaternion.Euler(10f * tilt, 0f, -24f * tilt);
            }
            Arms(right, up, fwd);
            if (_props == null) _props = new ReloadPropDriver(transform);
            _props.Update(_gunData != null ? _gunData.arms : null, _gun, _npc.ReloadProgress, _hand, _middle, _index, _little, _palmLength, true,
                Net.IsAuthority ? _npc.Ammo : -1, _gunData != null ? _gunData.magazineSize : -1); // 탄 수는 서버만 안다 (클라이언트 화면은 가득)
        }

        static void Twist(Transform bone, Vector3 up, Vector3 right, float yaw, float pitch)
        {
            if (bone == null) return;
            bone.rotation = Quaternion.AngleAxis(yaw, up) * Quaternion.AngleAxis(pitch, right) * bone.rotation;
        }

        void EnsureGun()
        {
            WeaponData d = _npc.Weapon;
            if (d == _gunData) return;
            _gunData = d;
            if (_gun != null) Destroy(_gun.gameObject);
            _gun = null;
            if (d == null || d.modelPrefab == null) return;
            GameObject go = Instantiate(d.modelPrefab, _pivot);
            go.transform.localPosition = d.holdOffset;
            go.transform.localRotation = Quaternion.identity;
            foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) Destroy(c);
            _gun = go.GetComponent<WeaponModel>();
            if (_anim != null && d.arms != null && d.arms.HasHold) _anim.SetWeapon(d.arms);
        }

        // 사망: 총은 바닥에 떨어진 픽업으로 대신하고, 판정 콜라이더는 시체 레이어로 (총알이 막히지 않게)
        void OnDeath()
        {
            _deadLayer = true;
            _props?.Clear();
            if (_gun != null) _gun.gameObject.SetActive(false);
            foreach (Collider c in GetComponentsInChildren<Collider>(true)) c.gameObject.layer = Layers.Debris;
        }

        // 재장전 소리 + 총 자체 애니 (시작 → 60% → 끝)
        void OnReload(float duration)
        {
            if (_gunData == null) return;
            StopAllCoroutines();
            StartCoroutine(ReloadFx(_gunData, duration));
        }

        IEnumerator ReloadFx(WeaponData d, float duration)
        {
            Sfx.PlayAttached(d.sounds.reloadStart, transform, Vector3.up * 1.3f);
            if (_gun != null) _gun.ReloadStart();
            yield return new WaitForSeconds(duration * 0.6f);
            Sfx.PlayAttached(d.shellReload ? d.sounds.shellInsert : d.sounds.reloadMid, transform, Vector3.up * 1.3f);
            if (_gun != null) _gun.ReloadMid();
            yield return new WaitForSeconds(duration * 0.4f);
            Sfx.PlayAttached(d.sounds.reloadEnd, transform, Vector3.up * 1.3f);
            if (_gun != null) _gun.ReloadEnd();
        }

        // ---------------- 손 IK (SurvivorModel 과 같은 규칙) ----------------

        void Arms(Vector3 right, Vector3 up, Vector3 fwd)
        {
            if (_gun == null || _gunData == null) return;
            Transform g = _gun.transform;
            WeaponArmPose ap = _gunData.arms;
            Vector3 tl, tr, fl, fr, nl, nr, pl, pr;
            if (ap != null && ap.HasHold)
            {
                ArmSample smp = _reloadBlend > 0.001f ? ArmSample.Lerp(ap.holdSample, ap.SampleReload(Mathf.Max(0f, _npc.ReloadProgress)), _reloadBlend) : ap.holdSample;
                Quaternion bodyRot = _chest.rotation * Quaternion.Inverse(_chestBindRel);
                PoseHand(smp.left, 0, g, bodyRot, out tl, out fl, out nl, out pl);
                PoseHand(smp.right, 1, g, bodyRot, out tr, out fr, out nr, out pr);
            }
            else if (_gun.gripRight != null)
            {
                tr = _gun.gripRight.position;
                tl = (_gun.gripLeft != null ? _gun.gripLeft : _gun.gripRight).position;
                fr = (g.forward * 0.45f - g.up * 0.9f).normalized; nr = -g.right;
                fl = (g.forward * 0.5f + g.right * 0.8f).normalized; nl = g.up;
                pr = _upperArm[1].position - up * 0.6f + right * 0.45f - fwd * 0.1f;
                pl = _upperArm[0].position - up * 0.6f - right * 0.35f - fwd * 0.05f;
            }
            else return;
            Arm(1, tr, fr, nr, pr);
            Arm(0, tl, fl, nl, pl);
        }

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

        void Arm(int s, Vector3 grip, Vector3 fingers, Vector3 palm, Vector3 pole)
        {
            if (_upperArm[s] == null || _lowerArm[s] == null || _hand[s] == null) return;
            HumanoidIK.SolveTwoBone(_upperArm[s], _lowerArm[s], _hand[s], HumanoidIK.WristFor(grip, fingers, palm, _palmLength), pole);
            HumanoidIK.OrientHand(s == 0, _hand[s], _middle[s], _index[s], _little[s], fingers, palm);
        }
    }
}
