using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 피날레 (L4D 구조 요청): 무전 → 호드 → 탱크 → 호드 → 탱크 → 구조 차량 도착 → 서 있는 생존자 전원 탑승 시 캠페인 클리어.
    // 탱크 단계는 탱크가 죽거나 tankTimeout 이 지나면 넘어간다. 구조 단계에서는 탑승할 때까지 호드가 끝없이 온다.
    // 네트워크: 단계 진행은 서버. 단계/마감 시각/보트 출발 시각을 복제해 보트 이동·엔진·뱃고동은 각 피어가 같은 시각으로 계산한다.
    public class FinaleController : NetBehaviour
    {
        public static FinaleController I { get; private set; }

        public enum Phase { Waiting, Horde1, Tank1, Horde2, Tank2, Rescue, Escaped }

        [Header("Timeline")]
        public float horde1Duration = 60f;
        public float horde2Duration = 45f;
        [Tooltip("탱크를 못 잡아도 이 시간이 지나면 다음 단계")]
        public float tankTimeout = 90f;
        [Tooltip("피날레 중 호드 웨이브 간격")]
        public float waveInterval = 10f;

        [Header("Rescue")]
        public Transform rescueVehicle;
        [Tooltip("도착 지점 기준 출발 위치 (월드 오프셋)")]
        public Vector3 vehicleApproach = new Vector3(90f, 0f, 0f);
        public float vehicleTravelTime = 14f;
        public string vehicleName = "보트";
        [Tooltip("헬기: 엔진 = 로터 소리, 뱃고동 없음")]
        public bool helicopter;
        [Tooltip("false = 탱크 한 번 뒤 바로 구조 (오픈 미션 탈출)")]
        public bool secondTank = true;

        readonly NetworkVariable<byte> _phase = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<float> _phaseUntil = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _rescueStart = new NetworkVariable<float>(-1f, Everyone, ServerWrite);

        public Phase CurrentPhase => (Phase)_phase.Value;
        float Travel => _rescueStart.Value < 0f ? 0f : Mathf.Clamp01((Net.Now - _rescueStart.Value) / Mathf.Max(0.01f, vehicleTravelTime));
        public bool RescueArrived => CurrentPhase == Phase.Rescue && Travel >= 1f;
        public float PhaseRemaining => Mathf.Max(0f, _phaseUntil.Value - Net.Now);

        float _nextTankTry;
        bool _tankSpawned, _arrivedAnnounced, _vehicleShown;
        Vector3 _dockPos;
        int _engine;

        void Awake()
        {
            I = this;
            if (rescueVehicle == null) return;
            _dockPos = rescueVehicle.position;
            rescueVehicle.position = _dockPos + vehicleApproach;
            rescueVehicle.gameObject.SetActive(false);
        }

        public override void OnDestroy()
        {
            if (I == this) I = null;
            Sfx.Stop(_engine, 0f);
            base.OnDestroy();
        }

        void SetPhase(Phase p, float duration)
        {
            _phase.Value = (byte)p;
            _phaseUntil.Value = Net.Now + duration;
        }

        // FinaleRadio 가 호출 (서버)
        public void Begin()
        {
            if (!Auth || CurrentPhase != Phase.Waiting) return;
            if (AIDirector.I != null) AIDirector.I.panicWaveInterval = waveInterval;
            EnterHorde(Phase.Horde1, horde1Duration, $"구조 요청 완료! {vehicleName}가 올 때까지 버텨라!");
        }

        void EnterHorde(Phase phase, float duration, string message)
        {
            SetPhase(phase, duration);
            if (AIDirector.I != null) AIDirector.I.StartEndlessPanic(message);
        }

        void EnterTank(Phase phase)
        {
            SetPhase(phase, tankTimeout);
            _tankSpawned = false;
            _nextTankTry = 0f;
            if (AIDirector.I != null) AIDirector.I.StopPanic();
        }

        void EnterRescue()
        {
            SetPhase(Phase.Rescue, 0f);
            _rescueStart.Value = Net.Now;
            if (AIDirector.I != null) AIDirector.I.StartEndlessPanic($"{vehicleName}가 오고 있다! 조금만 더 버텨라!", false);
            NetFx.Stinger(Sfx.Bank != null ? Sfx.Bank.stingerRescue : null, 1f, true);
        }

        public void Escape()
        {
            if (!Auth || CurrentPhase != Phase.Rescue) return;
            SetPhase(Phase.Escaped, 0f);
            if (AIDirector.I != null) AIDirector.I.StopPanic();
            if (GameFlow.I != null) GameFlow.I.End(true);
        }

        void Update()
        {
            UpdateVehicle();
            if (!Auth || (GameFlow.I != null && GameFlow.I.IsGameOver)) return;
            float now = Net.Now;
            AIDirector d = AIDirector.I;
            switch (CurrentPhase)
            {
                case Phase.Horde1:
                    if (now >= _phaseUntil.Value) EnterTank(Phase.Tank1);
                    break;
                case Phase.Horde2:
                    if (now >= _phaseUntil.Value) EnterTank(Phase.Tank2);
                    break;
                case Phase.Tank1:
                case Phase.Tank2:
                    // 스폰 지점을 못 찾으면 1초마다 재시도
                    if (!_tankSpawned && now >= _nextTankTry && d != null)
                    {
                        _nextTankTry = now + 1f;
                        _tankSpawned = d.SpawnSpecial(SpecialType.Tank) != null;
                    }
                    bool tankDone = _tankSpawned && d != null && !d.TankAlive;
                    if (tankDone || now >= _phaseUntil.Value)
                    {
                        if (CurrentPhase == Phase.Tank1 && secondTank) EnterHorde(Phase.Horde2, horde2Duration, "또 몰려온다! 버텨라!");
                        else EnterRescue();
                    }
                    break;
            }
        }

        // 모든 피어: 복제된 출발 시각으로 보트를 움직이고 엔진/뱃고동을 낸다
        void UpdateVehicle()
        {
            if (_rescueStart.Value < 0f || rescueVehicle == null) return;
            if (!_vehicleShown)
            {
                _vehicleShown = true;
                rescueVehicle.gameObject.SetActive(true);
                _engine = Sfx.Loop(helicopter ? Sfx.Bank.heliRotor : Sfx.Bank.boatEngine, rescueVehicle, 1f, false, false);
                if (!helicopter) Sfx.PlayAttached(Sfx.Bank.boatHorn, rescueVehicle);
            }
            float travel = Travel;
            // 감속하며 접안
            float t = 1f - (1f - travel) * (1f - travel);
            rescueVehicle.position = Vector3.Lerp(_dockPos + vehicleApproach, _dockPos, t);
            if (travel >= 1f && !_arrivedAnnounced)
            {
                _arrivedAnnounced = true;
                if (!helicopter) Sfx.PlayAttached(Sfx.Bank.boatHorn, rescueVehicle);
                if (Auth) NetFx.Toast($"{vehicleName} 도착! 모두 탑승 구역으로!", 5f);
            }
        }

        // 디버그: 현재 단계를 즉시 끝낸다 (서버)
        public void DebugSkip()
        {
            if (!Auth) return;
            _phaseUntil.Value = Net.Now;
            if (CurrentPhase == Phase.Rescue) _rescueStart.Value = Net.Now - vehicleTravelTime;
        }

        void OnDisable() => Sfx.Stop(_engine, 0f);
    }
}
