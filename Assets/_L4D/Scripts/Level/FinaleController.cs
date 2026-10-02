using UnityEngine;

namespace L4D
{
    // 피날레 (L4D 구조 요청): 무전 → 호드 → 탱크 → 호드 → 탱크 → 구조 차량 도착 → 서 있는 생존자 전원 탑승 시 캠페인 클리어.
    // 탱크 단계는 탱크가 죽거나 tankTimeout 이 지나면 넘어간다. 구조 단계에서는 탑승할 때까지 호드가 끝없이 온다.
    public class FinaleController : MonoBehaviour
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

        public Phase CurrentPhase { get; private set; }
        public bool RescueArrived => CurrentPhase == Phase.Rescue && _travel >= 1f;
        public float PhaseRemaining => Mathf.Max(0f, _phaseUntil - Time.time);

        float _phaseUntil, _travel, _nextTankTry;
        bool _tankSpawned, _arrivedAnnounced;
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

        void OnDestroy()
        {
            if (I == this) I = null;
        }

        // FinaleRadio 가 호출
        public void Begin()
        {
            if (CurrentPhase != Phase.Waiting) return;
            if (AIDirector.I != null) AIDirector.I.panicWaveInterval = waveInterval;
            EnterHorde(Phase.Horde1, horde1Duration, $"구조 요청 완료! {vehicleName}가 올 때까지 버텨라!");
        }

        void EnterHorde(Phase phase, float duration, string message)
        {
            CurrentPhase = phase;
            _phaseUntil = Time.time + duration;
            if (AIDirector.I != null) AIDirector.I.StartEndlessPanic(message);
        }

        void EnterTank(Phase phase)
        {
            CurrentPhase = phase;
            _phaseUntil = Time.time + tankTimeout;
            _tankSpawned = false;
            _nextTankTry = 0f;
            if (AIDirector.I != null) AIDirector.I.StopPanic();
        }

        void EnterRescue()
        {
            CurrentPhase = Phase.Rescue;
            _travel = 0f;
            if (AIDirector.I != null) AIDirector.I.StartEndlessPanic($"{vehicleName}가 오고 있다! 조금만 더 버텨라!", false);
            MusicDirector.Stinger(Sfx.Bank.stingerRescue, 1f, true);
            if (rescueVehicle != null)
            {
                rescueVehicle.gameObject.SetActive(true);
                _engine = Sfx.Loop(Sfx.Bank.boatEngine, rescueVehicle, 1f, false, false);
                Sfx.PlayAttached(Sfx.Bank.boatHorn, rescueVehicle);
            }
        }

        public void Escape()
        {
            if (CurrentPhase != Phase.Rescue) return;
            CurrentPhase = Phase.Escaped;
            if (AIDirector.I != null) AIDirector.I.StopPanic();
            if (GameFlow.I != null) GameFlow.I.End(true);
        }

        void Update()
        {
            if (GameFlow.I != null && GameFlow.I.IsGameOver) return;
            float now = Time.time;
            AIDirector d = AIDirector.I;
            switch (CurrentPhase)
            {
                case Phase.Horde1:
                    if (now >= _phaseUntil) EnterTank(Phase.Tank1);
                    break;
                case Phase.Horde2:
                    if (now >= _phaseUntil) EnterTank(Phase.Tank2);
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
                    if (tankDone || now >= _phaseUntil)
                    {
                        if (CurrentPhase == Phase.Tank1) EnterHorde(Phase.Horde2, horde2Duration, "또 몰려온다! 버텨라!");
                        else EnterRescue();
                    }
                    break;
                case Phase.Rescue:
                    UpdateVehicle(Time.deltaTime);
                    break;
            }
        }

        void UpdateVehicle(float dt)
        {
            if (rescueVehicle == null)
            {
                _travel = 1f;
                return;
            }
            if (_travel < 1f)
            {
                _travel = Mathf.MoveTowards(_travel, 1f, dt / vehicleTravelTime);
                // 감속하며 접안
                float t = 1f - (1f - _travel) * (1f - _travel);
                rescueVehicle.position = Vector3.Lerp(_dockPos + vehicleApproach, _dockPos, t);
            }
            if (_travel >= 1f && !_arrivedAnnounced)
            {
                _arrivedAnnounced = true;
                Sfx.PlayAttached(Sfx.Bank.boatHorn, rescueVehicle);
                if (HUD.I != null) HUD.I.Toast($"{vehicleName} 도착! 모두 탑승 구역으로!", 5f);
            }
        }

        // 디버그: 현재 단계를 즉시 끝낸다
        public void DebugSkip()
        {
            _phaseUntil = Time.time;
            if (CurrentPhase == Phase.Rescue) _travel = 1f;
        }

        void OnDisable() => Sfx.Stop(_engine, 0f);
    }
}
