using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 질주 이벤트 (쇼핑몰 경보 등): 생존자가 영역에 들어가면 경보가 울리고, AlarmSwitch 로 끌 때까지 호드가 끝없이 온다.
    // 네트워크: 상태(대기/경보 중/해제)는 서버 권한(복제). 경광등과 경보 벨은 각 피어가 상태를 보고 켠다.
    public class GauntletTrigger : SurvivorZone
    {
        public string message = "경보가 울렸다! 경보를 끌 때까지 호드가 계속 몰려온다!";
        public string stoppedMessage = "경보 해제! 남은 감염자를 처리하고 이동하라";
        [Tooltip("경보음 위치 (비우면 이 오브젝트)")]
        public Transform alarmSource;
        [Tooltip("경보 중에만 켜지는 경광등 등")]
        public GameObject alarmVisual;

        const byte Idle = 0, Active = 1, Stopped = 2;
        readonly NetworkVariable<byte> _state = new NetworkVariable<byte>(Idle, Everyone, ServerWrite);

        public bool IsActive => _state.Value == Active;
        public bool IsStopped => _state.Value == Stopped;

        int _alarm;
        byte _shown = Idle;

        protected override void Check()
        {
            if (IsActive || IsStopped || !AnyInside()) return;
            _state.Value = Active;
            if (AIDirector.I != null) AIDirector.I.StartEndlessPanic(message);
        }

        // 서버 (AlarmSwitch)
        public void Stop()
        {
            if (!Auth || !IsActive) return;
            _state.Value = Stopped;
            if (AIDirector.I != null) AIDirector.I.StopPanic();
            NetFx.Toast(stoppedMessage, 4f);
        }

        protected override void Update()
        {
            base.Update();
            if (_state.Value == _shown) return;
            _shown = _state.Value;
            bool on = _shown == Active;
            if (alarmVisual != null) alarmVisual.SetActive(on);
            if (on) _alarm = Sfx.Loop(Sfx.Bank.alarmBell, alarmSource != null ? alarmSource : transform, 1f, false, false);
            else
            {
                Sfx.Stop(_alarm, 0.3f);
                _alarm = 0;
            }
        }

        public override void OnDestroy()
        {
            Sfx.Stop(_alarm, 0f);
            base.OnDestroy();
        }
    }
}
