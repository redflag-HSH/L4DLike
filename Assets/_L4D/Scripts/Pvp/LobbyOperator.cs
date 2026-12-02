using UnityEngine;

namespace L4D
{
    // 로비(전진 기지)에 서 있는 분대원 한 명 (각 피어 로컬, 복제 없음 — PvpLobbyStage 가 만들고 지운다).
    // 생존자 모델 + 생존자와 같은 클립 재생(SurvivorAnimator: 대기·걷기 + 무기 팔 클립) → 총을 오른쪽 어깨 조준 피벗에 → 손은 구운 손 자세로 IK
    // (HumanNpcModel 과 같은 규칙). 준비 = 총을 들어 앞을 겨눔, 대기 = 총을 내려 몸 앞으로 비스듬히. 걸어서 자리로 오가며, 서면 자리 방향을 본다.
    [DefaultExecutionOrder(120)]
    public class LobbyOperator : MonoBehaviour
    {
        [Tooltip("준비 자세 (총을 들어 앞을 겨눔). 아니면 총을 내린 편한 자세")]
        public bool ready;
        [Tooltip("걷는 속도 (m/s)")]
        public float walkSpeed = 1.5f;

        Animator _animator;
        SurvivorAnimator _anim;
        SurvivorAnimSet _set;
        Transform _pivot;
        WeaponModel _gun;
        WeaponData _gunData;
        Transform _spine, _chest, _upperChest, _neck, _head;
        readonly Transform[] _upperArm = new Transform[2], _lowerArm = new Transform[2], _hand = new Transform[2];
        readonly Transform[] _middle = new Transform[2], _index = new Transform[2], _little = new Transform[2];
        float _legLength, _palmLength, _stance, _speed, _moveAngle, _seed, _yawVel;
        Quaternion _chestBindRel = Quaternion.identity;
        Vector3 _target;
        float _targetYaw;
        bool _leaving;

        public Transform Head => _head;
        public bool Arrived => (_target - transform.position).sqrMagnitude < 0.0025f;
        /// <summary>떠나는 중 (자리를 비워 사라질 곳으로 걷는 중) — 도착하면 PvpLobbyStage 가 지운다</summary>
        public bool Leaving => _leaving;
        public string Info => $"{name} ready={ready} stance={_stance:F2} speed={_speed:F2} gun={(_gunData != null ? _gunData.name : "-")} {(_anim != null ? _anim.Describe() : "no anim")}";

        public static LobbyOperator Create(Transform parent, string name, GameObject modelPrefab, WeaponData weapon, Vector3 pos, float yaw, int seed)
        {
            if (modelPrefab == null) return null;
            var root = new GameObject(name);
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            GameObject model = Instantiate(modelPrefab, root.transform);
            model.name = "HumanoidModel";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            var op = root.AddComponent<LobbyOperator>();
            if (!op.Init(model.GetComponent<Animator>(), weapon, seed))
            {
                Destroy(root);
                return null;
            }
            op._target = pos;
            op._targetYaw = yaw;
            return op;
        }

        bool Init(Animator animator, WeaponData weapon, int seed)
        {
            if (animator == null || animator.avatar == null || !animator.avatar.isHuman) return false;
            _animator = animator;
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
            if (_chest == null || _upperArm[1] == null) return false;
            Transform ul = B(HumanBodyBones.RightUpperLeg), ll = B(HumanBodyBones.RightLowerLeg), ft = B(HumanBodyBones.RightFoot);
            _legLength = Vector3.Distance(ul.position, ll.position) + Vector3.Distance(ll.position, ft.position);
            _palmLength = _middle[1] != null ? Vector3.Distance(_hand[1].position, _middle[1].position) * 0.85f : 0.07f;
            _chestBindRel = Quaternion.Inverse(transform.rotation) * _chest.rotation;
            _seed = seed * 7.31f;

            _pivot = new GameObject("AimPivot").transform;
            _pivot.SetParent(transform, false);

            _set = SurvivorAnimSet.Active;
            if (_set != null && _set.IsValid)
            {
                _anim = new SurvivorAnimator(animator, _set, _legLength, name);
                SetWeapon(weapon);
                // 대기 클립 위상을 사람마다 다르게 (모두 같은 박자로 숨 쉬지 않게)
                _anim.Evaluate(new SurvivorAnimator.State { armWeight = 1f }, 0.7f + (seed * 1.37f) % 4f);
            }
            else SetWeapon(weapon);
            _stance = ready ? 1f : 0f;
            return true;
        }

        public void SetWeapon(WeaponData d)
        {
            if (d == _gunData && _gun != null) return;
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

        /// <summary>이 자리로 걸어간다 (서면 yaw 를 본다)</summary>
        public void GoTo(Vector3 pos, float yaw)
        {
            _target = pos;
            _targetYaw = yaw;
        }

        /// <summary>즉시 그 자리에 (처음 로비에 들어왔을 때)</summary>
        public void Place(Vector3 pos, float yaw)
        {
            _target = pos;
            _targetYaw = yaw;
            transform.SetPositionAndRotation(pos, Quaternion.Euler(0f, yaw, 0f));
            _yawVel = 0f;
        }

        /// <summary>자세를 바로 지금 상태(ready)로 (처음 만들 때)</summary>
        public void SnapStance() => _stance = ready ? 1f : 0f;

        public void Leave(Vector3 exit)
        {
            _leaving = true;
            _target = exit;
        }

        void OnDestroy()
        {
            if (_anim != null) _anim.Destroy();
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f || _animator == null) return;

            // 이동: 자리까지 걷고 (가는 쪽을 봄), 도착하면 자리 방향으로 돈다
            Vector3 to = _target - transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            float speed = 0f, yaw = transform.eulerAngles.y, wantYaw = _targetYaw;
            if (dist > 0.03f)
            {
                speed = Mathf.Min(walkSpeed, dist / Mathf.Max(dt, 0.001f));
                if (dist > 0.4f) wantYaw = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg;
                float slow = Mathf.Clamp01(dist / 0.5f);
                speed = Mathf.Min(speed, Mathf.Lerp(0.5f, walkSpeed, slow));
                transform.position += to / dist * Mathf.Min(dist, speed * dt);
            }
            // 높이 (뒷줄 단): 오를 땐 거의 다 와서 한 걸음에, 내려갈 땐 바로
            float dy = _target.y - transform.position.y;
            if (Mathf.Abs(dy) > 0.001f && (dy < 0f || dist < 0.9f))
                transform.position += Vector3.up * Mathf.Clamp(dy, -1.6f * dt, 1.6f * dt);
            float turn = Mathf.DeltaAngle(yaw, wantYaw);
            yaw = Mathf.SmoothDampAngle(yaw, wantYaw, ref _yawVel, 0.22f, 400f, dt);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Vector3 vel = dist > 0.03f ? to / dist * speed : Vector3.zero;
            _speed = Mathf.Lerp(_speed, speed, 1f - Mathf.Exp(-10f * dt));
            if (speed > 0.2f)
                _moveAngle = Mathf.DeltaAngle(0f, Mathf.LerpAngle(_moveAngle, Vector3.SignedAngle(transform.forward, vel, Vector3.up), 1f - Mathf.Exp(-10f * dt)));

            // 걷는 동안은 총을 내린다
            float wantStance = ready && _speed < 0.3f ? 1f : 0f;
            _stance = Mathf.MoveTowards(_stance, wantStance, dt * 2.2f);
            float st = Mathf.SmoothStep(0f, 1f, _stance);

            if (_anim != null && _anim.IsValid)
            {
                _anim.Evaluate(new SurvivorAnimator.State
                {
                    speed = _speed,
                    moveAngle = _moveAngle,
                    turnSpeed = Mathf.Abs(_speed) < 0.2f ? turn * 3f : 0f,
                    armWeight = _gun != null ? 1f : 0f,
                    grounded = _set.overrideGait ? _set.gait.grounded : 0f,
                }, dt);
            }

            // 조준: 준비 = 정면에서 조금 아래, 대기 = 총구를 크게 내리고 몸 앞으로 비스듬히 (사람마다 조금씩 다른 버릇)
            float t = Time.time;
            float bodyYaw = transform.eulerAngles.y;
            float idleYaw = (Mathf.PerlinNoise(_seed, t * 0.13f) - 0.5f) * 18f;
            float idlePitch = (Mathf.PerlinNoise(_seed + 3.1f, t * 0.11f) - 0.5f) * 6f;
            float aimYaw = bodyYaw + Mathf.Lerp(-28f, idleYaw * 0.5f, st);
            float aimPitch = Mathf.Lerp(40f, 9f, st) + idlePitch;
            float relYaw = Mathf.DeltaAngle(bodyYaw, aimYaw);
            Vector3 up = Vector3.up, right = transform.right, fwd = transform.forward;
            float yawShare = relYaw * 0.55f, pitchShare = (aimPitch - 10f) * 0.25f;
            Twist(_spine, up, right, yawShare * 0.35f, pitchShare * 0.3f);
            Twist(_chest, up, right, yawShare * 0.35f, pitchShare * 0.4f);
            if (_upperChest != null) Twist(_upperChest, up, right, yawShare * 0.3f, pitchShare * 0.3f);
            // 고개: 둘러봄 (준비면 앞을, 대기면 더 자유롭게)
            float lookYaw = idleYaw * Mathf.Lerp(1.6f, 0.6f, st) - yawShare * 0.6f;
            float lookPitch = idlePitch - pitchShare * 0.8f;
            Twist(_neck, up, right, lookYaw * 0.4f, lookPitch * 0.4f);
            Twist(_head, up, right, lookYaw * 0.6f, lookPitch * 0.6f);

            Vector3 sh = _upperArm[1].position;
            _pivot.SetPositionAndRotation(sh, Quaternion.Euler(aimPitch, aimYaw, 0f));
            if (_gun != null && _gunData != null)
            {
                _gun.transform.localPosition = _gunData.holdOffset;
                _gun.transform.localRotation = Quaternion.Euler(0f, 0f, -12f * (1f - st));
            }
            Arms(right, up, fwd);
        }

        static void Twist(Transform bone, Vector3 up, Vector3 right, float yaw, float pitch)
        {
            if (bone == null) return;
            bone.rotation = Quaternion.AngleAxis(yaw, up) * Quaternion.AngleAxis(pitch, right) * bone.rotation;
        }

        // ---------------- 손 IK (HumanNpcModel 과 같은 규칙) ----------------

        void Arms(Vector3 right, Vector3 up, Vector3 fwd)
        {
            if (_gun == null || _gunData == null) return;
            Transform g = _gun.transform;
            WeaponArmPose ap = _gunData.arms;
            Vector3 tl, tr, fl, fr, nl, nr, pl, pr;
            if (ap != null && ap.HasHold)
            {
                ArmSample smp = ap.holdSample;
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
