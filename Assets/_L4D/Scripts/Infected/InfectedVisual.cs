using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace L4D
{
    // 커먼 좀비 애니메이션: InfectedFactory 가 생성한 클립(질주 2종·걷기·절뚝·기어오기·공격·박치기·경직)을 Playable 믹서로 섞고
    //   그 위에 개체별 보정(박자·팔 휘두름 세기·질주 변형 비율)과 절차적 노이즈(팔다리를 크게 휘둘러 부위 사격을 유도),
    //   선회/가속 기울기, 부위별 피격 반동(스프링)을 덧씌운다.
    // 그래프는 수동 평가: LateUpdate 에서 가중치/시각을 정하고 Evaluate → 보정. 다음 평가가 클립 값으로 덮어쓰므로 보정은 누적되지 않는다.
    // 서버/클라이언트 모두 복제된 상태(CurrentState/AttackPhase/StaggerAmount/Severed)와 속도로 같은 자세를 만든다 (판정은 각자 보이는 모습 기준).
    [RequireComponent(typeof(Animator))]
    public class InfectedVisual : MonoBehaviour
    {
        public CommonInfected ai;

        [Header("Rig")]
        public Transform hips;
        public Transform body, neck, armL, armR, foreArmL, foreArmR, legL, legR, shinL, shinR;
        public Renderer shirtRenderer;
        [Tooltip("잘린 자리 (ArmL, ArmR, LegL, LegR 순서, 꺼진 채 저장)")]
        public GameObject[] stumps = new GameObject[4];

        [Header("Clips (InfectedAnimations 생성)")]
        public AnimationClip idle;
        public AnimationClip shamble, sprint, sprintFlail, limpL, limpR, crawl;
        public AnimationClip attackR, attackL, headbutt, crawlAttackR, crawlAttackL, crawlBite, stagger;
        public AnimationClip roar; // 포효 (2026-12-01, 끝까지 지르면 호드)
        public AnimationClip sleep, sleepWarn; // 잠듦 (고개를 떨군 채 꿈틀거림, 반복) / 경고 인식 (크게 꿈틀 → 멈춰 섬) — 2026-12-01
        public AnimationClip leap; // 링크 건너기 (웅크렸다 몸을 날려 팔을 뻗고 착지) — 2026-12-01

        [Header("Procedural correction")]
        [Tooltip("팔 휘두름 노이즈 최대 각도 (도). 달릴수록 커진다")]
        public float flailAngle = 34f;
        public float flailFrequency = 2.6f;
        [Tooltip("선회 시 안쪽으로 기우는 정도 (도 / (도/초))")]
        public float turnLean = 0.035f;
        [Tooltip("피격 반동 스프링")]
        public float reactStiffness = 170f;
        [Range(0.1f, 1f)] public float reactDamping = 0.45f;

        public Color[] shirtColors =
        {
            new Color(0.35f, 0.3f, 0.25f), new Color(0.25f, 0.3f, 0.36f), new Color(0.42f, 0.4f, 0.36f),
            new Color(0.3f, 0.22f, 0.22f), new Color(0.22f, 0.3f, 0.24f), new Color(0.5f, 0.45f, 0.3f),
        };

        enum C { Idle, Shamble, Sprint, SprintFlail, LimpL, LimpR, Crawl, AttackR, AttackL, Headbutt, CrawlAttackR, CrawlAttackL, CrawlBite, Stagger, Roar, Sleep, SleepWarn, Leap, Count }
        const int Locomotion = (int)C.Crawl; // 0~Crawl = 보행 주기를 공유하는 루프 클립

        PlayableGraph _graph;
        AnimationMixerPlayable _mixer;
        AnimationClipPlayable[] _clips;
        float[] _lengths;
        readonly float[] _w = new float[(int)C.Count];
        readonly float[] _target = new float[(int)C.Count];

        // 개체별 보정
        float _seed, _cadence = 1f, _flailBias = 0.5f, _flailAmp = 1f;
        float _cycle, _idleTime, _lastYaw, _lastSpeed;
        Vector2 _lean;

        // 피격 반동: 0 몸, 1 목, 2 왼팔, 3 오른팔, 4 왼다리, 5 오른다리 (오일러 도)
        readonly Vector3[] _rOff = new Vector3[6];
        readonly Vector3[] _rVel = new Vector3[6];

        static readonly Queue<GameObject> Gibs = new Queue<GameObject>();
        const int MaxGibs = 48;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Gibs.Clear();

        void Awake()
        {
            Init(Random.Range(0, int.MaxValue));
            BuildGraph();
        }

        void OnDestroy()
        {
            if (_graph.IsValid()) _graph.Destroy();
        }

        // 체격/셔츠 색/움직임 버릇. 네트워크에서는 NetworkObjectId 로 시드를 맞춰 모든 피어가 같은 모습을 본다
        public void Init(int seed)
        {
            var rng = new System.Random(seed);
            float Range(float a, float b) => a + (float)rng.NextDouble() * (b - a);
            _seed = Range(0f, 100f);
            _cycle = Range(0f, 1f);
            _idleTime = Range(0f, 10f);
            float scale = Range(0.92f, 1.08f);
            transform.localScale = new Vector3(scale, scale * Range(0.96f, 1.04f), scale);
            if (shirtRenderer != null)
            {
                _shirt = shirtColors[rng.Next(shirtColors.Length)] * Range(0.8f, 1.1f);
                _shirtBiled = false;
                ApplyShirt();
            }
            _cadence = Range(0.9f, 1.18f);
            _flailBias = Range(0f, 1f);
            _flailAmp = Range(0.75f, 1.45f);
        }

        // 풀에서 다시 꺼낼 때 (각 피어): 잘린 자리·피격 반동·가중치를 처음대로. reseed = 오프라인이면 체격·셔츠 색을 새로 (온라인은 OnNetworkSpawn 이 id 로)
        public void ResetForReuse(bool reseed)
        {
            if (reseed) Init(Random.Range(0, int.MaxValue));
            foreach (GameObject s in stumps)
                if (s != null) s.SetActive(false);
            System.Array.Clear(_w, 0, _w.Length);
            _w[(int)C.Idle] = 1f;
            if (_mixer.IsValid())
                for (int i = 0; i < _w.Length; i++) _mixer.SetInputWeight(i, _w[i]);
            System.Array.Clear(_rOff, 0, _rOff.Length);
            System.Array.Clear(_rVel, 0, _rVel.Length);
            _skipDt = 0f;
            _lean = Vector2.zero;
            _lastYaw = transform.eulerAngles.y;
            _lastSpeed = 0f;
        }

        void BuildGraph()
        {
            AnimationClip[] src = { idle, shamble, sprint, sprintFlail, limpL, limpR, crawl, attackR, attackL, headbutt, crawlAttackR, crawlAttackL, crawlBite, stagger, roar != null ? roar : stagger,
                sleep != null ? sleep : idle, sleepWarn != null ? sleepWarn : idle, leap != null ? leap : stagger };
            foreach (AnimationClip c in src)
                if (c == null) return; // 클립이 없으면 바인드 자세 그대로 (빌더를 다시 돌릴 것)

            _graph = PlayableGraph.Create(name + ".Infected");
            _graph.SetTimeUpdateMode(DirectorUpdateMode.Manual);
            var output = AnimationPlayableOutput.Create(_graph, "Pose", GetComponent<Animator>());
            _mixer = AnimationMixerPlayable.Create(_graph, src.Length);
            output.SetSourcePlayable(_mixer);
            _clips = new AnimationClipPlayable[src.Length];
            _lengths = new float[src.Length];
            for (int i = 0; i < src.Length; i++)
            {
                AnimationClipPlayable p = AnimationClipPlayable.Create(_graph, src[i]);
                p.SetApplyFootIK(false);
                p.SetSpeed(0d);
                _graph.Connect(p, 0, _mixer, i);
                _clips[i] = p;
                _lengths[i] = Mathf.Max(0.01f, src[i].length);
            }
            _w[(int)C.Idle] = 1f;
            _mixer.SetInputWeight((int)C.Idle, 1f);
            _graph.Play();
        }

        // 갱신 빈도 (미리 깔린 좀비가 많아져서): 평온한 좀비가 화면 밖이면 0.25초, 카메라에서 35m 밖이면 1/12초마다만 평가 (그 사이 자세 유지)
        // AI LOD (CommonInfected.LodEnabled): 추적 중이어도 카메라에서 40m 밖이거나, 화면 밖이면서 20m 밖이면 15Hz
        //   (그 거리에선 팔다리 판정 위치 차이가 몇 cm — 가까운 좀비는 늘 매 프레임)
        float _skipDt;
        Renderer _lodRenderer;
        static ThirdPersonCamera _cam;

        bool Throttled(float pending)
        {
            if (_lodRenderer == null) _lodRenderer = GetComponentInChildren<Renderer>();
            if (_cam == null) _cam = FindAnyObjectByType<ThirdPersonCamera>();
            bool visible = _lodRenderer == null || _lodRenderer.isVisible;
            float d2 = _cam != null ? (_cam.transform.position - transform.position).sqrMagnitude : 0f;
            if (ai.IsCalm)
            {
                if (!visible) return pending < 0.25f;
                if (d2 > 35f * 35f) return pending < 1f / 12f;
                return false;
            }
            if (!CommonInfected.LodEnabled) return false;
            if (d2 > 40f * 40f || (!visible && d2 > 20f * 20f)) return pending < 1f / 15f;
            return false;
        }

        // 프로파일러 마커 (DevTools.Profile · 프로파일러 창에서 스크립트별 시간)
        static readonly Unity.Profiling.ProfilerMarker s_LateUpdateMarker = new Unity.Profiling.ProfilerMarker("L4D.InfectedVisual.LateUpdate");
        void LateUpdate() { using (s_LateUpdateMarker.Auto()) LateUpdateBody(); }

        // 담즙병에 맞은 좀비: 셔츠가 녹색 (각 피어, 복제된 담즙 시각)
        Color _shirt;
        bool _shirtBiled;
        MaterialPropertyBlock _shirtMpb;

        void ApplyShirt()
        {
            if (shirtRenderer == null) return;
            if (_shirtMpb == null) _shirtMpb = new MaterialPropertyBlock();
            _shirtMpb.SetColor("_BaseColor", _shirtBiled ? Color.Lerp(_shirt, new Color(0.35f, 0.62f, 0.08f), 0.8f) : _shirt);
            shirtRenderer.SetPropertyBlock(_shirtMpb);
        }

        void LateUpdateBody()
        {
            if (ai != null && ai.IsBiled != _shirtBiled)
            {
                _shirtBiled = !_shirtBiled;
                ApplyShirt();
                if (_shirtBiled) FX.Bile(transform.position + Vector3.up * 1.5f, Vector3.up);
            }
            if (ai == null || ai.IsDead || !_graph.IsValid()) return;
            _skipDt += Time.deltaTime;
            if (_skipDt <= 0f || Throttled(_skipDt)) return;
            float dt = Mathf.Min(_skipDt, 0.5f);
            _skipDt = 0f;

            Vector3 v = ai.Velocity;
            v.y = 0f;
            float speed = v.magnitude;
            CommonInfected.Limb sev = ai.Severed;
            bool lostL = (sev & CommonInfected.Limb.LegL) != 0, lostR = (sev & CommonInfected.Limb.LegR) != 0;
            bool crawling = lostL && lostR, limping = lostL != lostR;
            int armsLost = ((sev & CommonInfected.Limb.ArmL) != 0 ? 1 : 0) + ((sev & CommonInfected.Limb.ArmR) != 0 ? 1 : 0);
            CommonInfected.State state = ai.CurrentState;
            bool chasing = state == CommonInfected.State.Chase || state == CommonInfected.State.Attack;

            // 1) 보행 주기: 실제 속도 / 보폭 × 개체 박자 → 미끄러지지 않게 클립 시각을 맞춘다
            float stride = crawling ? 0.8f : limping ? 1.6f : Mathf.Lerp(1.25f, 3.5f, Mathf.InverseLerp(1f, 5.6f, speed));
            _cycle += speed / stride * _cadence * dt;
            _cycle -= Mathf.Floor(_cycle);
            _idleTime += dt;

            // 2) 보행 가중치
            System.Array.Clear(_target, 0, _target.Length);
            if (state == CommonInfected.State.Sleep && !crawling) _target[(int)C.Sleep] = 1f;
            else if (crawling) _target[(int)C.Crawl] = 1f;
            else if (limping)
            {
                float m = Mathf.Clamp01(speed / 1f);
                _target[(int)(lostL ? C.LimpL : C.LimpR)] = m;
                _target[(int)C.Idle] = 1f - m;
            }
            else
            {
                float moving = Mathf.Clamp01(speed / 0.8f);
                float run = Mathf.InverseLerp(1.8f, 4.2f, speed);
                // 개체마다 정해진 비율 + 천천히 변하는 노이즈로 두 질주 클립을 섞는다
                float flail = Mathf.Clamp01(_flailBias + (Mathf.PerlinNoise(_seed, Time.time * 0.25f) - 0.5f) * 0.9f);
                _target[(int)C.Idle] = 1f - moving;
                _target[(int)C.Shamble] = moving * (1f - run);
                _target[(int)C.Sprint] = moving * run * (1f - flail);
                _target[(int)C.SprintFlail] = moving * run * flail;
            }

            // 3) 동작 (공격/경직): 복제된 진행도로 같은 시점을 재생
            int action = -1;
            float actionW = 0f, actionT = 0f;
            float attack = ai.AttackPhase;
            bool rightGone = (sev & CommonInfected.Limb.ArmR) != 0;
            if (attack > 0f)
            {
                if (crawling) action = (int)(armsLost >= 2 ? C.CrawlBite : rightGone ? C.CrawlAttackL : C.CrawlAttackR);
                else action = (int)(armsLost >= 2 ? C.Headbutt : rightGone ? C.AttackL : C.AttackR);
                actionW = Mathf.Clamp01(attack / 0.1f) * Mathf.Clamp01((1f - attack) / 0.25f);
                actionT = attack;
            }
            else if (state == CommonInfected.State.Leap && !crawling)
            {
                float lp = ai.LeapPhase;
                action = (int)C.Leap;
                actionW = Mathf.Clamp01(lp / 0.08f) * Mathf.Clamp01((1f - lp) / 0.12f);
                actionT = lp;
            }
            else if (state == CommonInfected.State.Sleep && !crawling && ai.SleepWarnElapsed >= 0f)
            {
                // 경고 인식: 크게 꿈틀(클립 앞부분) → 마지막 자세로 멈춰 선다 (용서가 끝나면 꿈틀거림으로 섞여 돌아감)
                float e = ai.SleepWarnElapsed;
                action = (int)C.SleepWarn;
                actionW = Mathf.Clamp01(e / 0.06f);
                actionT = Mathf.Clamp01(e / Mathf.Max(0.1f, _lengths[(int)C.SleepWarn]));
            }
            else if (ai.CurrentState == CommonInfected.State.Roar && !crawling)
            {
                float r = ai.RoarPhase;
                action = (int)C.Roar;
                actionW = Mathf.Clamp01(r / 0.08f) * Mathf.Clamp01((1f - r) / 0.12f);
                actionT = r;
            }
            else if (ai.StaggerAmount > 0f && !crawling)
            {
                float s = ai.StaggerAmount;
                action = (int)C.Stagger;
                actionW = Mathf.Clamp01(s * 3f);
                actionT = 1f - s;
            }
            if (action >= 0)
            {
                for (int i = 0; i < _target.Length; i++) _target[i] *= 1f - actionW;
                _target[action] += actionW;
            }

            // 4) 가중치 스무딩(상태 전환 튐 방지) + 정규화, 시각
            float k = 1f - Mathf.Exp(-14f * dt);
            float sum = 0f;
            for (int i = 0; i < _w.Length; i++)
            {
                _w[i] = i == action ? _target[i] : Mathf.Lerp(_w[i], _target[i], k);
                sum += _w[i];
            }
            for (int i = 0; i < _w.Length; i++) _mixer.SetInputWeight(i, sum > 1e-4f ? _w[i] / sum : (i == 0 ? 1f : 0f));
            for (int i = 0; i <= Locomotion; i++)
            {
                if (_w[i] <= 0.001f) continue;
                float u = i == (int)C.Idle ? Mathf.Repeat(_idleTime / _lengths[i], 1f) : _cycle;
                _clips[i].SetTime(u * _lengths[i]);
            }
            // 잠든 좀비의 꿈틀거림 (개체마다 다른 시점부터 반복)
            if (_w[(int)C.Sleep] > 0.001f)
                _clips[(int)C.Sleep].SetTime(Mathf.Repeat(_idleTime, _lengths[(int)C.Sleep]));
            if (action >= 0) _clips[action].SetTime(actionT * _lengths[action]);
            _graph.Evaluate(0f);

            // 5) 절차 보정
            float speed01 = Mathf.Clamp01(speed / 5.5f);
            float calm = 1f - actionW;
            float t = Time.time * flailFrequency * _cadence;
            // 팔: 달릴수록 크게, 몸 바깥으로 (부위 사격 유도). 한 팔만 남으면 그 팔이 더 크게 휘두른다
            float amp = flailAngle * _flailAmp * calm * (armsLost == 1 ? 1.4f : 1f) *
                        (crawling ? 0.25f : chasing ? 0.35f + 0.9f * speed01 : state == CommonInfected.State.Sleep ? 0.08f : 0.25f);
            if (amp > 0.01f)
            {
                Post(armL, new Vector3(N(0, t) * amp, N(6, t) * amp * 0.3f, -Mathf.Abs(N(1, t)) * amp * 0.9f));
                Post(armR, new Vector3(N(2, t) * amp, N(7, t) * amp * 0.3f, Mathf.Abs(N(3, t)) * amp * 0.9f));
                Post(foreArmL, new Vector3(-Mathf.Abs(N(4, t)) * amp * 1.2f, 0f, 0f));
                Post(foreArmR, new Vector3(-Mathf.Abs(N(5, t)) * amp * 1.2f, 0f, 0f));
            }
            // 머리/몸통 휘청 (노이즈)
            float headAmp = (chasing ? 9f : 5f) * _flailAmp * calm;
            Post(neck, new Vector3(N(8, t * 0.7f) * headAmp, N(9, t * 0.7f) * headAmp, N(10, t * 0.7f) * headAmp));
            Post(body, new Vector3(N(11, t * 0.5f) * 5f, N(12, t * 0.5f) * 8f * speed01, N(13, t * 0.5f) * 6f) * calm);

            // 선회 시 안쪽으로, 가속 시 앞으로 기운다 (기어올 때 제외)
            float yaw = transform.eulerAngles.y;
            float yawRate = Mathf.DeltaAngle(_lastYaw, yaw) / dt;
            float accel = (speed - _lastSpeed) / dt;
            _lastYaw = yaw;
            _lastSpeed = speed;
            Vector2 lean = crawling ? Vector2.zero
                : new Vector2(Mathf.Clamp(accel * 1.5f, -10f, 12f), Mathf.Clamp(-yawRate * turnLean, -16f, 16f) * speed01);
            _lean = Vector2.Lerp(_lean, lean, 1f - Mathf.Exp(-8f * dt));
            Pre(hips, new Vector3(_lean.x, 0f, _lean.y));

            // 피격 반동 스프링
            UpdateReact(dt);
            Post(body, _rOff[0]);
            Post(neck, _rOff[1]);
            Post(armL, _rOff[2]);
            Post(armR, _rOff[3]);
            Post(legL, _rOff[4]);
            Post(legR, _rOff[5]);
        }

        float N(int k, float t) => (Mathf.PerlinNoise(_seed + k * 7.31f, t) - 0.5f) * 2.2f;

        static void Post(Transform tr, Vector3 euler)
        {
            if (tr != null) tr.localRotation *= Quaternion.Euler(euler);
        }

        static void Pre(Transform tr, Vector3 euler)
        {
            if (tr != null) tr.localRotation = Quaternion.Euler(euler) * tr.localRotation;
        }

        // ---------------- 피격 반동 ----------------

        // 맞은 피어 어디서나 (사격자 로컬 + ShotRpc/MeleeRpc 재현)
        public static void React(Component target, BodyPart part, Vector3 dir, float amount)
        {
            if (target == null) return;
            var v = target.GetComponent<InfectedVisual>();
            if (v != null) v.React(part, dir, amount);
        }

        public void React(BodyPart part, Vector3 dir, float amount)
        {
            if (ai != null && ai.IsDead) return;
            if (dir.sqrMagnitude < 1e-6f) dir = -transform.forward;
            Vector3 d = transform.InverseTransformDirection(dir.normalized);
            float kick = Mathf.Clamp(amount / 25f, 0.35f, 1.6f) * 420f; // 도/초
            // 몸/머리: 맞은 방향으로 젖힘 (+X 숙임, +Z 왼쪽) / 팔다리: 맞은 방향으로 밀림 (+X 뒤로, +Z 오른쪽)
            Vector3 torso = new Vector3(d.z, d.x * 0.6f, -d.x);
            Vector3 limb = new Vector3(-d.z, 0f, d.x);
            switch (part)
            {
                case BodyPart.Head:
                    Kick(1, torso * (kick * 1.4f));
                    Kick(0, torso * (kick * 0.3f));
                    break;
                case BodyPart.ArmL: Kick(2, limb * (kick * 1.7f)); Kick(0, torso * (kick * 0.2f)); break;
                case BodyPart.ArmR: Kick(3, limb * (kick * 1.7f)); Kick(0, torso * (kick * 0.2f)); break;
                case BodyPart.LegL: Kick(4, limb * (kick * 1.2f)); Kick(0, torso * (kick * 0.25f)); break;
                case BodyPart.LegR: Kick(5, limb * (kick * 1.2f)); Kick(0, torso * (kick * 0.25f)); break;
                default: Kick(0, torso * kick); break;
            }
        }

        void Kick(int i, Vector3 impulse) => _rVel[i] += impulse;

        void UpdateReact(float dt)
        {
            float c = 2f * Mathf.Sqrt(reactStiffness) * reactDamping;
            int steps = Mathf.Clamp(Mathf.CeilToInt(dt / 0.016f), 1, 4);
            float h = dt / steps;
            for (int s = 0; s < steps; s++)
            for (int i = 0; i < _rOff.Length; i++)
            {
                _rVel[i] += (-reactStiffness * _rOff[i] - c * _rVel[i]) * h;
                _rOff[i] = Vector3.ClampMagnitude(_rOff[i] + _rVel[i] * h, 60f);
            }
        }

        // ---------------- 부위 파괴 ----------------

        Transform LimbRoot(int index) => index switch { 0 => armL, 1 => armR, 2 => legL, _ => legR };

        // index: 0 왼팔, 1 오른팔, 2 왼다리, 3 오른다리. fx = 조각/피/소리 (중간 참가 시 이미 잘린 부위는 false)
        public void Sever(int index, Vector3 dir, bool fx)
        {
            Transform limb = LimbRoot(index);
            if (limb == null) return;
            if (fx) SpawnGib(limb, dir);
            foreach (Renderer r in limb.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            foreach (Collider c in limb.GetComponentsInChildren<Collider>(true)) c.enabled = false;
            if (index < stumps.Length && stumps[index] != null) stumps[index].SetActive(true);
            if (!fx) return;
            Vector3 p = limb.position;
            Vector3 outward = p - (body != null ? body.position : transform.position);
            outward.y = 0f;
            FX.BloodBurst(p, outward.sqrMagnitude > 1e-4f ? outward.normalized + Vector3.up * 0.3f : Vector3.up, 18);
            Sfx.Play(Sfx.Bank.gib, p, 0.6f, Random.Range(1.05f, 1.25f));
        }

        // 떨어져 나가는 팔다리: 메시를 복사한 물리 조각 (각 피어 로컬, 9초 뒤 제거)
        void SpawnGib(Transform limb, Vector3 dir)
        {
            var go = new GameObject("InfectedGib") { layer = Layers.Debris };
            go.transform.SetPositionAndRotation(limb.position, limb.rotation);
            int pieces = 0;
            foreach (MeshRenderer r in limb.GetComponentsInChildren<MeshRenderer>())
            {
                if (!r.enabled) continue;
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                var piece = new GameObject(r.name, typeof(MeshFilter), typeof(MeshRenderer)) { layer = Layers.Debris };
                piece.transform.SetParent(go.transform, false);
                piece.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
                piece.transform.localScale = r.transform.lossyScale;
                piece.GetComponent<MeshFilter>().sharedMesh = mf.sharedMesh;
                piece.GetComponent<MeshRenderer>().sharedMaterial = r.sharedMaterial;
                piece.AddComponent<BoxCollider>();
                pieces++;
            }
            if (pieces == 0)
            {
                Destroy(go);
                return;
            }
            var rb = go.AddComponent<Rigidbody>();
            rb.mass = 3f;
            rb.linearDamping = 0.2f;
            rb.angularDamping = 0.5f;
            Vector3 outward = limb.position - transform.position;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 1e-4f ? outward.normalized : -transform.forward;
            Vector3 d = dir.sqrMagnitude > 1e-4f ? dir.normalized : outward;
            Vector3 carry = ai != null ? ai.Velocity * 0.6f : Vector3.zero;
            rb.linearVelocity = carry + (d * 0.6f + outward * 0.5f + Vector3.up * 0.7f).normalized * Random.Range(2.5f, 4.5f);
            rb.angularVelocity = Random.insideUnitSphere * 10f;
            Destroy(go, 9f);
            Gibs.Enqueue(go);
            while (Gibs.Count > MaxGibs)
            {
                GameObject old = Gibs.Dequeue();
                if (old != null) Destroy(old);
            }
        }
    }
}
