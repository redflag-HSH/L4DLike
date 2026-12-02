using UnityEngine;

namespace L4D
{
    // 생존자 소리: 발소리/착지, 피격·다운·사망·제압(도움 요청) 목소리, 소생·치료 부스럭, 담즙 구역질, 큰 충격 시 귀울림.
    // 무기 소리는 WeaponHandler, 아이템 사용음은 SurvivorItems 가 낸다.
    public class SurvivorAudio : MonoBehaviour
    {
        public enum VoiceType { Low, High }

        public VoiceType voiceType = VoiceType.Low;
        [Range(0.7f, 1.4f)] public float voicePitch = 1f;
        [Tooltip("최고 속도(스프린트)에서의 초당 걸음 수")]
        public float sprintStepRate = 3.2f;
        [Tooltip("이 이상의 피해면 플레이어 귀가 먹먹해진다 (탱크 펀치/바위)")]
        public float stunDamage = 20f;

        Survivor _survivor;
        SurvivorMotor _motor;
        SurvivorModel _model;
        int _lastSteps;
        SurvivorHealth _health;
        SurvivorItems _items;
        float _stepAccum, _minAirVelocity, _nextHurt, _nextHelp;
        bool _wasGrounded = true, _wasPinned, _wasBiled;
        ParkourKind _lastParkour;
        int _slideHandle = -1;
        int _rustle;

        bool Local => _survivor != null && _survivor.IsMine;
        Vector3 Mouth => Vector3.up * (_health != null && (_health.IsIncapacitated || _motor.Prone) ? 0.5f : 1.6f);

        SurvivorVoice Voice
        {
            get
            {
                SoundBank b = Sfx.Bank;
                return voiceType == VoiceType.High ? b.voiceHigh : b.voiceLow;
            }
        }

        void Awake()
        {
            _survivor = GetComponent<Survivor>();
            _motor = GetComponent<SurvivorMotor>();
            _model = GetComponent<SurvivorModel>();
            _health = GetComponent<SurvivorHealth>();
            _items = GetComponent<SurvivorItems>();
            if (_health != null)
            {
                _health.Damaged += OnDamaged;
                _health.Died += _ => Speak(Voice?.death, true);
                _health.Incapacitated += () => Speak(Voice?.incap, true);
                _health.Revived += () => Speak(Voice?.revive, true);
            }
        }

        void OnDisable()
        {
            Sfx.Stop(_rustle);
            _rustle = 0;
        }

        void OnDamaged(DamageInfo info)
        {
            if (_health.IsDead || info.amount <= 0f) return;
            bool infected = info.attackerTeam == Team.Infected;
            // 실제로 들어간 피해 기준 (아군 사격은 SurvivorHealth 가 줄여서 적용)
            float amount = info.amount;
            if (info.attackerTeam == Team.Survivor && info.attacker != gameObject) amount *= _health.friendlyFireScale;
            // 제압 중(헌터/스모커)엔 공격자가 자기 소리를 내므로 타격음은 생략
            if (infected && !_health.IsPinned)
                Sfx.Play(Sfx.Bank.zombieHit, info.point, amount >= 10f ? 1.3f : 1f, 1f, Local);

            // 이 피해로 쓰러지면 신음 대신 다운/사망 비명만 (Incapacitated/Died 이벤트가 곧 온다)
            if (_health.IsIncapacitated || _health.IsPinned || _health.Total <= 0f) return;
            SurvivorVoice v = Voice;
            if (v != null) Speak(amount >= 15f ? v.hurtBig : v.hurt, amount >= 15f);

            if (Local && infected && amount >= stunDamage)
            {
                Sfx.Stun(1.6f);
                Sfx.Play2D(Sfx.Bank.earRing, 0.8f);
            }
        }

        // 꾸미기 화면에서 고른 목소리 들어 보기 (짧은 신음)
        public void PreviewVoice() => Speak(Voice?.hurt, true);

        // 목소리: 캐릭터별 음높이를 곱해 재생 (쿨다운으로 연속 신음 방지)
        void Speak(SoundDef def, bool force)
        {
            if (def == null) return;
            if (!force && Time.time < _nextHurt) return;
            _nextHurt = Time.time + Random.Range(0.55f, 0.9f);
            Sfx.PlayAttached(def, transform, Mouth, 1f, voicePitch, 0f, Local);
        }

        void Update()
        {
            if (_health == null || _health.IsDead) return;
            float dt = Time.deltaTime;
            UpdateFootsteps(dt);
            UpdateParkour();
            UpdateStates();
        }

        // 파쿠르 동작이 바뀔 때 (모든 피어: 복제된 동작 종류)
        void UpdateParkour()
        {
            ParkourKind k = _motor.ParkourKind;
            if (k == _lastParkour) return;
            SoundBank b = Sfx.Bank;
            if ((_lastParkour == ParkourKind.Slide || _lastParkour == ParkourKind.Prone) && _slideHandle >= 0)
            {
                Sfx.Stop(_slideHandle, 0.12f);
                _slideHandle = -1;
            }
            if (_lastParkour == ParkourKind.Mantle && k == ParkourKind.None)
                Sfx.Play(b.footstep, transform.position, Local ? 0.5f : 0.9f, 1f, Local); // 턱 위에 발을 디딤
            if (k == ParkourKind.Vault || k == ParkourKind.Mantle)
                Sfx.PlayAttached(b.vault, transform, Vector3.up * 1.1f, k == ParkourKind.Mantle ? 0.85f : 1f, k == ParkourKind.Mantle ? 0.9f : 1f, 0f, Local);
            // 뛰어들기: 몸을 날리는 휙 + 장비 / 배로 떨어지는 쿵 + 바닥에 쓸림 / 일어설 때 장비 부스럭(발소리)
            else if (k == ParkourKind.Dive)
                Sfx.PlayAttached(b.vault, transform, Vector3.up * 0.9f, 1f, 0.85f, 0f, Local);
            else if (k == ParkourKind.Prone && _lastParkour == ParkourKind.Dive)
            {
                Sfx.Play(b.land, transform.position, Local ? 0.8f : 1f, 0.85f, Local);
                _slideHandle = Sfx.PlayAttached(b.slide, transform, Vector3.up * 0.2f, 0.9f, 0.9f, 0f, Local);
            }
            else if (k == ParkourKind.GetUp)
                Sfx.Play(b.footstep, transform.position, Local ? 0.5f : 0.9f, 0.9f, Local);
            else if (k == ParkourKind.Slide)
                _slideHandle = Sfx.PlayAttached(b.slide, transform, Vector3.up * 0.2f, 1f, 1f, 0f, Local);
            _lastParkour = k;
        }

        void UpdateFootsteps(float dt)
        {
            bool grounded = _motor.IsGrounded;
            float speed = _motor.PlanarVelocity.magnitude;
            SoundBank b = Sfx.Bank;

            if (!grounded) _minAirVelocity = Mathf.Min(_minAirVelocity, _motor.Velocity.y);
            if (grounded && !_wasGrounded)
            {
                if (_minAirVelocity < -4f)
                    Sfx.Play(b.land, transform.position, Mathf.InverseLerp(-4f, -12f, _minAirVelocity) * 0.6f + 0.5f, 1f, Local);
                _minAirVelocity = 0f;
                _stepAccum = 0.5f;
            }
            else if (!grounded && _wasGrounded && _motor.Velocity.y > 2f)
                Sfx.Play(b.footstep, transform.position, 0.8f, 1f, Local); // 도약 발구름
            _wasGrounded = grounded;

            // 스모커에게 끌려갈 때(ForcedVelocity)는 발이 끌리는 소리로 계속 낸다
            if (!grounded || speed < 0.8f || _health.IsIncapacitated || (_motor.InputLocked && _motor.ForcedVelocity == null))
            {
                _stepAccum = Mathf.Min(_stepAccum, 0.6f);
                if (_model != null) _lastSteps = _model.StepCount;
                return;
            }

            // 클립으로 걸으면 클립의 발 착지(위상 0/0.5)에 맞춘다
            if (_model != null && _model.Animated)
            {
                int steps = _model.StepCount;
                if (steps == _lastSteps) return;
                _lastSteps = steps;
            }
            else
            {
                // 걸음 수: 앉기 ~1.9 / 달리기 ~2.6 / 스프린트 3.2 걸음/초
                float speed01 = Mathf.Clamp01(speed / _motor.sprintSpeed);
                _stepAccum += dt * Mathf.Lerp(1.4f, sprintStepRate, speed01);
                if (_stepAccum < 1f) return;
                _stepAccum -= 1f;
            }

            float volume = _motor.IsCrouching ? 0.3f : _motor.IsSprinting ? 1f : 0.65f;
            if (Local) volume *= 0.55f;
            Sfx.Play(b.footstep, transform.position, volume, _motor.IsSprinting ? 0.94f : 1f, Local);
        }

        void UpdateStates()
        {
            SurvivorVoice v = Voice;
            float now = Time.time;

            // 제압: 계속 도움을 외친다
            bool pinned = _health.IsPinned;
            if (pinned && (!_wasPinned || now >= _nextHelp))
            {
                _nextHelp = now + Random.Range(1.6f, 2.4f);
                if (v != null) Speak(v.help, true);
            }
            _wasPinned = pinned;

            bool biled = _health.IsBiled;
            if (biled && !_wasBiled && v != null) Speak(v.gag, true);
            _wasBiled = biled;

            // 치료/소생 받는 중 부스럭 소리
            bool rustle = (_items != null && _items.IsUsing && _items.Equipped == ItemType.Medkit) || _health.BeingRevivedProgress > 0.01f;
            bool on = Sfx.IsPlaying(_rustle);
            if (rustle && !on) _rustle = Sfx.Loop(Sfx.Bank.bandageLoop, transform, 1f, Local);
            else if (!rustle && on)
            {
                Sfx.Stop(_rustle, 0.2f);
                _rustle = 0;
            }
        }
    }
}
