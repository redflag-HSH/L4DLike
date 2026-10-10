using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace L4D
{
    // 생존자 휴머노이드 클립 재생 (SurvivorModel 이 소유, 각 피어 로컬 표현). PlayableGraph 수동 평가 — SurvivorModel.LateUpdate 가
    // 상태를 넘겨 Evaluate 한 뒤 그 위에 절차 보정(다리 방향, 조준 비틀기, 발/손 IK)을 한다. 다음 평가가 클립 값으로 덮어써 보정은 누적되지 않는다.
    //  레이어 0 = 이동: 대기·걷기·조깅·스프린트·앉아 대기·앉아 걷기·공중 (+ 세트에 8방향 걷기/달리기가 있으면 나머지 7방향씩).
    //            걸음 클립은 위상 하나(걸음 주기 단위)를 공유하고(빌더가 잰 왼발 위상·주기 수로 맞춤)
    //            실제 속도 / 클립 보폭(빌더가 잰 속도 × 길이)으로 진행해 발이 미끄러지지 않는다.
    //            8방향 세트는 몸 기준 이동 방향의 이웃한 두 방향 클립을 섞고, 없으면 앞 클립만 (뒤로 가면 위상을 거꾸로 — SurvivorModel 이 다리를 비튼다)
    //  레이어 1 = 무기 팔 클립 (팔·손가락만 마스크): 유지 ↔ 재장전(진행도로 시각). 손 위치는 SurvivorModel 이 구운 값으로 IK, 손가락은 이 클립 그대로
    //  동작 클립(GameDatabase.actionClips): 뛰어든 공중 / 엎드림 조준 8방향(이웃한 두 클립) / 일어서기·뛰어넘기·올라서기(진행도) / 슬라이딩 / 다운·사망·제압
    //            — 이동 믹서에 같이 넣고 그 합만큼 이동 가중치를 줄인다. 묶음(뛰어들기/파쿠르/다운)이 다 있을 때만 그 묶음을 넣는다
    public class SurvivorAnimator
    {
        public struct State
        {
            public float speed;          // 수평 속도 (m/s)
            public float moveAngle;      // 몸 기준 이동 방향 (도, 0 = 앞, + = 오른쪽) — 8방향 세트
            public bool backward;        // 몸 기준 뒤로 이동 (앞 클립만 있는 세트: 클립을 거꾸로)
            public float crouch;         // 0~1
            public float air;            // 0~1
            public float turnSpeed;      // 제자리 회전 (도/초) → 제자리 걸음
            public float armWeight;      // 무기 팔 레이어 목표 가중치
            public float reloadWeight;   // 0 = 유지, 1 = 재장전 클립
            public float reloadProgress; // 0~1
            public bool reloadTactical;  // 전술 재장전 클립 (WeaponArmPose.tactical, 없으면 기본 재장전)
            public float grounded;       // 0~1: 달리기 속도에서도 걷기 클립을 섞어 체공 없이 낮게 (차분한 걸음)
            public bool sprinting;       // 스프린트 상태면 스프린트 클립 (차분한 걸음일 때)
            public float actionAir;      // 동작 클립 가중치: 뛰어든 공중
            public float actionProne;    //                  엎드림
            public float proneAngle;     // 엎드림 조준 방향 (다리 반대쪽 기준 도, + = 오른쪽)
            public float actionGetUp;    //                  일어서기
            public float getUpProgress;  // 0~1
            public float actionVault, vaultProgress, actionMantle, mantleProgress, actionSlide; // 파쿠르
            public float actionDown, actionDead, actionPinned;                                   // 다운 계열
        }

        // 입력 번호: 기본 7개 + 8방향 세트면 걷기 1~7 방향(Base..), 달리기 1~7 방향(Base+7..). 방향 0(앞)은 Walk/Jog
        const int Idle = 0, Walk = 1, Jog = 2, Sprint = 3, CrouchIdle = 4, CrouchWalk = 5, Air = 6, Base = 7;
        const int D = SurvivorAnimSet.Dirs;

        readonly SurvivorAnimSet _set;
        readonly bool _dir;
        readonly int _count;
        // 동작 클립 입력 번호 (없으면 -1): 공중, 엎드림 8방향 시작, 일어서기 / 뛰어넘기, 올라서기, 슬라이딩 / 다운, 사망, 제압
        readonly int _air = -1, _prone = -1, _getUp = -1, _vault = -1, _mantle = -1, _slide = -1, _down = -1, _dead = -1, _pinned = -1;
        readonly int _actionStart;
        readonly SurvivorActionClips _action;
        readonly float _scale;
        readonly SurvivorAnimSet.Loco[] _loco;   // 입력별 걸음 데이터 (점프 루프 = null)
        readonly bool[] _moving;                 // 위상으로 진행하는 걸음 클립
        readonly float[] _angle;                 // 걸음 클립의 이동 방향 (몸 기준 도)
        // 이 모델에서 잰 걸음 클립 속도 (휴머노이드 리타겟은 모델 비율마다 보폭이 달라 기준 마네킹 값을 그대로 쓰면 미끄러진다). 아바타별 캐시
        readonly float[] _speed;
        static readonly System.Collections.Generic.Dictionary<(Avatar, AnimationClip, int), float> SpeedCache = new System.Collections.Generic.Dictionary<(Avatar, AnimationClip, int), float>();
        PlayableGraph _graph;
        AnimationLayerMixerPlayable _layers;
        AnimationMixerPlayable _locoMixer, _arms;
        readonly AnimationClipPlayable[] _clips;
        readonly float[] _weights;
        AnimationClipPlayable _hold, _reload, _reloadTac;
        WeaponArmPose _armPose;
        float _phase, _idleTime, _airTime, _armWeight, _movingW, _sprintW, _dirAngle;
        int _steps;

        public bool IsValid => _graph.IsValid();
        public bool Directional => _dir;
        public bool HasDiveClips => _air >= 0;
        public bool HasParkourClips => _vault >= 0;
        public bool HasDownClips => _down >= 0;
        // 걸음 위상 (0 = 왼발 착지, 0.5 = 오른발 착지) / 발 디딘 횟수 (발소리용)
        public float Phase => _phase;
        public int Steps => _steps;
        public float Moving => _movingW;

        static int WalkIndex(int d) => d == 0 ? Walk : Base + d - 1;
        static int JogIndex(int d) => d == 0 ? Jog : Base + D - 1 + d - 1;

        public SurvivorAnimator(Animator animator, SurvivorAnimSet set, float legLength, string name)
        {
            _set = set;
            _dir = set.Directional;
            _count = Base + (_dir ? 2 * (D - 1) : 0);
            _action = GameDatabase.I != null ? GameDatabase.I.actionClips : null;
            _actionStart = _count;
            if (_action != null && _action.HasDive)
            {
                _air = _count;          // 공중 8방향
                _prone = _count + D;    // 엎드림 8방향
                _getUp = _prone + D;
                _count = _getUp + 1;
            }
            if (_action != null && _action.HasParkour)
            {
                _vault = _count++;
                _mantle = _count++;
                _slide = _count++;
            }
            if (_action != null && _action.HasDown)
            {
                _down = _count++;
                _dead = _count++;
                _pinned = _count++;
            }
            _loco = new SurvivorAnimSet.Loco[_count];
            _moving = new bool[_count];
            _angle = new float[_count];
            _speed = new float[_count];
            _clips = new AnimationClipPlayable[_count];
            _weights = new float[_count];
            _scale = Mathf.Clamp(legLength / Mathf.Max(0.1f, set.referenceLegLength), 0.5f, 2f);

            _loco[Idle] = set.idle;
            _loco[Walk] = _dir ? set.walkDirs[0] : set.walk;
            _loco[Jog] = _dir ? set.jogDirs[0] : set.jog;
            _loco[Sprint] = set.sprint;
            _loco[CrouchIdle] = set.crouchIdle;
            _loco[CrouchWalk] = set.crouchWalk;
            _moving[Walk] = _moving[Jog] = _moving[Sprint] = _moving[CrouchWalk] = true;
            if (_dir)
                for (int d = 1; d < D; d++)
                {
                    float a = Mathf.DeltaAngle(0f, d * 360f / D);
                    _loco[WalkIndex(d)] = set.walkDirs[d];
                    _loco[JogIndex(d)] = set.jogDirs[d];
                    _moving[WalkIndex(d)] = _moving[JogIndex(d)] = true;
                    _angle[WalkIndex(d)] = _angle[JogIndex(d)] = a;
                }

            animator.applyRootMotion = false;
            animator.enabled = true; // 컨트롤러 없이 그래프 출력만
            _graph = PlayableGraph.Create(name + ".Survivor");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(_graph, "Pose", animator);
            _layers = AnimationLayerMixerPlayable.Create(_graph, 2);
            output.SetSourcePlayable(_layers);

            _locoMixer = AnimationMixerPlayable.Create(_graph, _count);
            _graph.Connect(_locoMixer, 0, _layers, 0);
            _layers.SetInputWeight(0, 1f);
            for (int i = 0; i < _count; i++)
            {
                AnimationClip clip = i == Air ? set.jumpLoop
                    : _air >= 0 && i >= _air && i < _air + D ? _action.AirDir(i - _air)
                    : i == _getUp ? _action.getUp
                    : _prone >= 0 && i >= _prone && i < _prone + D ? _action.prone[i - _prone]
                    : i == _vault ? _action.vault
                    : i == _mantle ? _action.mantle
                    : i == _slide ? _action.slide
                    : i == _down ? _action.down
                    : i == _dead ? _action.dead
                    : i == _pinned ? _action.pinned
                    : _loco[i].clip;
                _clips[i] = AnimationClipPlayable.Create(_graph, clip);
                _clips[i].SetApplyFootIK(false);
                _graph.Connect(_clips[i], 0, _locoMixer, i);
            }

            _arms = AnimationMixerPlayable.Create(_graph, 3);
            _graph.Connect(_arms, 0, _layers, 1);
            var mask = new AvatarMask();
            for (var p = AvatarMaskBodyPart.Root; p < AvatarMaskBodyPart.LastBodyPart; p++)
                mask.SetHumanoidBodyPartActive(p, p == AvatarMaskBodyPart.LeftArm || p == AvatarMaskBodyPart.RightArm ||
                                                  p == AvatarMaskBodyPart.LeftFingers || p == AvatarMaskBodyPart.RightFingers);
            _layers.SetLayerMaskFromAvatarMask(1, mask);
            _layers.SetInputWeight(1, 0f);
            _graph.Play();
            Calibrate(animator);
        }

        // 걸음 클립마다 이 모델에 적용해 디딘 발(두 발 중 낮은 쪽)이 클립의 이동 반대 방향으로 밀리는 속도를 잰다 (빌더의 측정과 같은 방법, 70 백분위)
        void Calibrate(Animator animator)
        {
            Transform root = animator.transform;
            Transform lf = animator.GetBoneTransform(HumanBodyBones.LeftFoot), rf = animator.GetBoneTransform(HumanBodyBones.RightFoot);
            for (int c = 0; c < _count; c++)
            {
                if (!_moving[c]) continue;
                SurvivorAnimSet.Loco l = _loco[c];
                int angleKey = Mathf.RoundToInt(_angle[c]);
                if (SpeedCache.TryGetValue((animator.avatar, l.clip, angleKey), out float cached)) { _speed[c] = cached; continue; }
                for (int i = 0; i < _count; i++) _locoMixer.SetInputWeight(i, i == c ? 1f : 0f);
                Vector3 dir = Quaternion.Euler(0f, _angle[c], 0f) * Vector3.forward;
                const int n = 40;
                var pl = new Vector3[n + 1];
                var pr = new Vector3[n + 1];
                for (int i = 0; i <= n; i++)
                {
                    _clips[c].SetTime(l.Length * i / n);
                    _graph.Evaluate(0f);
                    pl[i] = root.InverseTransformPoint(lf.position);
                    pr[i] = root.InverseTransformPoint(rf.position);
                }
                float minY = float.MaxValue;
                for (int i = 0; i <= n; i++) minY = Mathf.Min(minY, Mathf.Min(pl[i].y, pr[i].y));
                float dt = l.Length / n;
                var speeds = new System.Collections.Generic.List<float>();
                for (int i = 0; i < n; i++)
                {
                    if (pl[i].y < pr[i].y && pl[i + 1].y < pr[i + 1].y && pl[i].y < minY + 0.12f) speeds.Add(Vector3.Dot(pl[i] - pl[i + 1], dir) / dt);
                    if (pr[i].y < pl[i].y && pr[i + 1].y < pl[i + 1].y && pr[i].y < minY + 0.12f) speeds.Add(Vector3.Dot(pr[i] - pr[i + 1], dir) / dt);
                }
                speeds.Sort();
                float v = speeds.Count > 0 ? speeds[Mathf.Min(speeds.Count - 1, (int)(speeds.Count * 0.7f))] : l.speed * _scale;
                if (v < 0.1f) v = l.speed * _scale;
                _speed[c] = v;
                SpeedCache[(animator.avatar, l.clip, angleKey)] = v;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => SpeedCache.Clear();

        // 들고 있는 무기의 팔 클립으로 교체 (null = 팔 레이어 끔)
        public void SetWeapon(WeaponArmPose pose)
        {
            if (pose == _armPose) return;
            _armPose = pose;
            if (_hold.IsValid()) { _graph.Disconnect(_arms, 0); _hold.Destroy(); }
            if (_reload.IsValid()) { _graph.Disconnect(_arms, 1); _reload.Destroy(); }
            if (_reloadTac.IsValid()) { _graph.Disconnect(_arms, 2); _reloadTac.Destroy(); }
            if (pose == null || pose.hold == null) return;
            // 발 IK 끔: 팔 클립의 서 있는 다리 자세에서 나온 발 목표가 아바타 마스크와 상관없이 발을 끌어당긴다
            // (엎드림 클립에서 다리가 몸 쪽으로 접혔다)
            _hold = AnimationClipPlayable.Create(_graph, pose.hold);
            _hold.SetApplyFootIK(false);
            _graph.Connect(_hold, 0, _arms, 0);
            if (pose.reload != null)
            {
                _reload = AnimationClipPlayable.Create(_graph, pose.reload);
                _reload.SetApplyFootIK(false);
                _graph.Connect(_reload, 0, _arms, 1);
            }
            if (pose.HasTactical)
            {
                _reloadTac = AnimationClipPlayable.Create(_graph, pose.tactical.clip);
                _reloadTac.SetApplyFootIK(false);
                _graph.Connect(_reloadTac, 0, _arms, 2);
            }
        }

        public void Evaluate(State s, float dt)
        {
            float v = s.speed;
            bool turning = false;
            // 제자리에서 몸을 돌리면 발을 떼며 돈다
            if (v < 0.4f && s.air < 0.5f && Mathf.Abs(s.turnSpeed) > 45f)
            {
                v = Mathf.Max(v, Mathf.Min(1.1f, Mathf.Abs(s.turnSpeed) * 0.006f));
                turning = true;
            }
            // 8방향: 이웃한 두 방향과 그 사이 비율 (제자리 회전은 앞)
            int d0 = 0, d1 = 0;
            float dw = 0f;
            if (_dir)
            {
                _dirAngle = turning ? 0f : s.moveAngle;
                float f = Mathf.Repeat(_dirAngle, 360f) / (360f / D);
                d0 = Mathf.FloorToInt(f) % D;
                d1 = (d0 + 1) % D;
                dw = f - Mathf.Floor(f);
            }
            float g = s.grounded;
            float vw = _dir ? Mathf.Lerp(_speed[WalkIndex(d0)], _speed[WalkIndex(d1)], dw) : _speed[Walk];
            float vj = _dir ? Mathf.Lerp(_speed[JogIndex(d0)], _speed[JogIndex(d1)], dw) : _speed[Jog];
            float vs = _speed[Sprint];
            vj = Mathf.Max(vj, vw + 0.3f);
            vs = Mathf.Max(vs, vj + 0.3f);
            float idle = 0f, walk = 0f, jog = 0f, sprint = 0f;
            // 스프린트 클립을 스프린트 상태로 고르는 경우: 차분한 걸음 / 8방향 세트 (스프린트 클립은 앞쪽뿐이라 속도로 섞으면
            // 달리기 클립보다 빠른 옆걸음에 앞으로 뛰는 다리가 섞였다 → 달리기 클립을 빨리 돌린다)
            if (g > 0f || _dir)
            {
                // 차분한 걸음: 조깅 기준 속도를 올려 걷기 비중을 늘리고 (달리기 5.2 m/s ≈ 걷기 55% + 조깅 45%),
                // 스프린트 클립은 속도가 아니라 스프린트 상태로 고른다 (조깅↔스프린트를 속도로 섞으면 체공이 늘었다)
                if (g > 0f) vj = Mathf.Max(vw + 0.5f, vj * (1f + 0.7f * g));
                if (v <= vw) { walk = v / vw; idle = 1f - walk; }
                else { jog = Mathf.Clamp01((v - vw) / (vj - vw)); walk = 1f - jog; }
                _sprintW = Mathf.MoveTowards(_sprintW, s.sprinting && v > vw ? 1f : 0f, dt * 4f);
                idle *= 1f - _sprintW; walk *= 1f - _sprintW; jog *= 1f - _sprintW;
                sprint = _sprintW;
            }
            else
            {
                // 서기: 0(대기) → 걷기 → 조깅 → 스프린트 구간 선형
                if (v <= vw) { walk = v / vw; idle = 1f - walk; }
                else if (v <= vj) { jog = (v - vw) / (vj - vw); walk = 1f - jog; }
                else if (v <= vs) { sprint = (v - vj) / (vs - vj); jog = 1f - sprint; }
                else sprint = 1f;
            }
            // 앉기: 앉아 대기 ↔ 앉아 걷기
            float cWalk = Mathf.Clamp01(v / 0.45f), cIdle = 1f - cWalk;
            float c = s.crouch, ground = 1f - s.air, stand = (1f - c) * ground;
            System.Array.Clear(_weights, 0, _count);
            _weights[Idle] = idle * stand;
            if (_dir)
            {
                _weights[WalkIndex(d0)] += walk * stand * (1f - dw);
                _weights[WalkIndex(d1)] += walk * stand * dw;
                _weights[JogIndex(d0)] += jog * stand * (1f - dw);
                _weights[JogIndex(d1)] += jog * stand * dw;
            }
            else
            {
                _weights[Walk] = walk * stand;
                _weights[Jog] = jog * stand;
            }
            _weights[Sprint] = sprint * stand;
            _weights[CrouchIdle] = cIdle * c * ground;
            _weights[CrouchWalk] = cWalk * c * ground;
            _weights[Air] = s.air;
            if (_count > _actionStart)
            {
                // 동작 클립: 합이 1 을 넘으면 나눠 담고, 남은 만큼만 이동 (없는 묶음의 가중치는 SurvivorModel 이 0 으로 보낸다)
                float sum = 0f;
                if (_air >= 0) sum += s.actionAir + s.actionProne + s.actionGetUp;
                if (_vault >= 0) sum += s.actionVault + s.actionMantle + s.actionSlide;
                if (_down >= 0) sum += s.actionDown + s.actionDead + s.actionPinned;
                float k = sum > 1f ? 1f / sum : 1f;
                float rest = 1f - Mathf.Min(1f, sum);
                for (int i = 0; i < _actionStart; i++) _weights[i] *= rest;
                if (_air >= 0)
                {
                    _weights[_getUp] = s.actionGetUp * k;
                    // 공중·엎드림 모두 조준 각도(몸 기준)의 이웃한 두 방향 클립을 섞는다
                    float f = Mathf.Repeat(s.proneAngle, 360f) / (360f / D);
                    int p0 = Mathf.FloorToInt(f) % D, p1 = (p0 + 1) % D;
                    float pw = f - Mathf.Floor(f);
                    _weights[_air + p0] += s.actionAir * k * (1f - pw);
                    _weights[_air + p1] += s.actionAir * k * pw;
                    _weights[_prone + p0] += s.actionProne * k * (1f - pw);
                    _weights[_prone + p1] += s.actionProne * k * pw;
                    for (int d = 0; d < D; d++)
                    {
                        _clips[_air + d].SetTime(0f);
                        _clips[_prone + d].SetTime(0f);
                    }
                    _clips[_getUp].SetTime(Mathf.Clamp01(s.getUpProgress) * _action.getUp.length);
                }
                if (_vault >= 0)
                {
                    _weights[_vault] = s.actionVault * k;
                    _weights[_mantle] = s.actionMantle * k;
                    _weights[_slide] = s.actionSlide * k;
                    _clips[_vault].SetTime(Mathf.Clamp01(s.vaultProgress) * _action.vault.length);
                    _clips[_mantle].SetTime(Mathf.Clamp01(s.mantleProgress) * _action.mantle.length);
                    _clips[_slide].SetTime(0f);
                }
                if (_down >= 0)
                {
                    _weights[_down] = s.actionDown * k;
                    _weights[_dead] = s.actionDead * k;
                    _weights[_pinned] = s.actionPinned * k;
                    _clips[_down].SetTime(0f);
                    _clips[_dead].SetTime(0f);
                    _clips[_pinned].SetTime(0f);
                }
            }
            for (int i = 0; i < _count; i++) _locoMixer.SetInputWeight(i, _weights[i]);

            // 위상: 섞인 자세의 한 주기 이동 거리로 나눈다 (대기 클립은 거리 0 으로 섞여 보폭을 줄인다 → 그만큼 빨리 딛는다)
            float wSum = 0f, dist = 0f;
            for (int i = 0; i < _count; i++)
            {
                if (i >= _moving.Length || !_moving[i] || _weights[i] <= 0f) continue;
                wSum += _weights[i];
                dist += _weights[i] * Mathf.Max(0.05f, _speed[i]) * _loco[i].Length / _loco[i].Cycles; // 한 걸음 주기 이동 거리
            }
            _movingW = wSum;
            if (wSum > 0.01f && dist > 0.01f)
            {
                float prev = _phase;
                float still = _weights[Idle] + _weights[CrouchIdle];
                float cycle = Mathf.Max(dist / (wSum + still), 0.25f);
                bool reverse = s.backward && !turning && !_dir;
                _phase += (reverse ? -1f : 1f) * Mathf.Min(v / cycle, 2.4f) * dt;
                if (Mathf.FloorToInt(prev * 2f) != Mathf.FloorToInt(_phase * 2f) && ground > 0.5f && wSum > 0.3f) _steps++;
                if (_phase > 1200f || _phase < -1200f) _phase = Mathf.Repeat(_phase, 12f); // 12 = 주기 수 1~4 의 공배수 (클립 시각이 튀지 않게)
            }
            // 위상은 걸음 주기 단위: 여러 주기를 담은 클립은 주기 수로 나눠 클립 시각으로
            for (int i = 0; i < _moving.Length; i++)
                if (_moving[i]) _clips[i].SetTime(Mathf.Repeat(_phase / _loco[i].Cycles + _loco[i].phaseOffset, 1f) * _loco[i].Length);
            _idleTime += dt;
            _clips[Idle].SetTime(Mathf.Repeat(_idleTime, _set.idle.Length));
            _clips[CrouchIdle].SetTime(Mathf.Repeat(_idleTime, _set.crouchIdle.Length));
            _airTime = s.air > 0.01f ? _airTime + dt : 0f;
            _clips[Air].SetTime(Mathf.Repeat(_airTime, _set.jumpLoop.length));

            // 무기 팔
            _armWeight = Mathf.MoveTowards(_armWeight, _hold.IsValid() ? s.armWeight : 0f, dt * 8f);
            _layers.SetInputWeight(1, _armWeight);
            if (_hold.IsValid())
            {
                bool tac = s.reloadTactical && _reloadTac.IsValid();
                float rw = _reload.IsValid() || tac ? s.reloadWeight : 0f;
                _arms.SetInputWeight(0, 1f - rw);
                _arms.SetInputWeight(1, tac ? 0f : rw);
                _arms.SetInputWeight(2, tac ? rw : 0f);
                _hold.SetTime(0f);
                if (_reload.IsValid()) _reload.SetTime(Mathf.Clamp01(s.reloadProgress) * _armPose.reload.length);
                if (_reloadTac.IsValid()) _reloadTac.SetTime(Mathf.Clamp01(s.reloadProgress) * _armPose.tactical.clip.length);
            }
            _graph.Evaluate(0f);
        }

        public string Describe()
        {
            float walk = 0f, jog = 0f;
            for (int d = 0; d < (_dir ? D : 1); d++) { walk += _weights[WalkIndex(d)]; jog += _weights[JogIndex(d)]; }
            var sb = new System.Text.StringBuilder();
            sb.Append($"set={_set.Label} phase={Mathf.Repeat(_phase, 1f):F2} steps={_steps} idle={_weights[Idle]:F2} walk={walk:F2} jog={jog:F2} sprint={_weights[Sprint]:F2} ");
            sb.Append($"cIdle={_weights[CrouchIdle]:F2} cWalk={_weights[CrouchWalk]:F2} air={_weights[Air]:F2} arms={_armWeight:F2} ");
            if (_air >= 0)
            {
                float prone = 0f, air = 0f;
                for (int d = 0; d < D; d++) { prone += _weights[_prone + d]; air += _weights[_air + d]; }
                sb.Append($"action(dive/prone/getUp)={air:F2}{(_action.HasAirDirs ? "(8dir)" : "")}/{prone:F2}/{_weights[_getUp]:F2} ");
            }
            if (_vault >= 0) sb.Append($"parkour(vault/mantle/slide)={_weights[_vault]:F2}/{_weights[_mantle]:F2}/{_weights[_slide]:F2} ");
            if (_down >= 0) sb.Append($"down(down/dead/pinned)={_weights[_down]:F2}/{_weights[_dead]:F2}/{_weights[_pinned]:F2} ");
            if (_dir)
            {
                float f = Mathf.Repeat(_dirAngle, 360f) / (360f / D);
                sb.Append($"dir={_dirAngle:F0}({Mathf.FloorToInt(f) % D}->{(Mathf.FloorToInt(f) + 1) % D} {f - Mathf.Floor(f):F2}) walk8=");
                for (int d = 0; d < D; d++) sb.Append(_speed[WalkIndex(d)].ToString("F1")).Append(d < D - 1 ? "/" : " jog8=");
                for (int d = 0; d < D; d++) sb.Append(_speed[JogIndex(d)].ToString("F1")).Append(d < D - 1 ? "/" : " ");
                sb.Append($"sprint={_speed[Sprint]:F2} crouch={_speed[CrouchWalk]:F2}");
            }
            else sb.Append($"clipSpeed(w/j/s/c)={_speed[Walk]:F2}/{_speed[Jog]:F2}/{_speed[Sprint]:F2}/{_speed[CrouchWalk]:F2}");
            return sb.ToString();
        }

        public void Destroy()
        {
            if (_graph.IsValid()) _graph.Destroy();
        }
    }
}
