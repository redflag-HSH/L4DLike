using UnityEngine;

namespace L4D
{
    // 질주 이벤트 (쇼핑몰 경보 등): 생존자가 영역에 들어가면 경보가 울리고, AlarmSwitch 로 끌 때까지 호드가 끝없이 온다.
    public class GauntletTrigger : SurvivorZone
    {
        public string message = "경보가 울렸다! 경보를 끌 때까지 호드가 계속 몰려온다!";
        public string stoppedMessage = "경보 해제! 남은 감염자를 처리하고 이동하라";
        [Tooltip("경보음 위치 (비우면 이 오브젝트)")]
        public Transform alarmSource;
        [Tooltip("경보 중에만 켜지는 경광등 등")]
        public GameObject alarmVisual;

        public bool IsActive { get; private set; }
        public bool IsStopped { get; private set; }

        int _alarm;

        protected override void Check()
        {
            if (IsActive || IsStopped || !AnyInside()) return;
            IsActive = true;
            if (alarmVisual != null) alarmVisual.SetActive(true);
            if (AIDirector.I != null) AIDirector.I.StartEndlessPanic(message);
            _alarm = Sfx.Loop(Sfx.Bank.alarmBell, alarmSource != null ? alarmSource : transform, 1f, false, false);
        }

        public void Stop()
        {
            if (!IsActive) return;
            IsActive = false;
            IsStopped = true;
            if (alarmVisual != null) alarmVisual.SetActive(false);
            Sfx.Stop(_alarm, 0.3f);
            if (AIDirector.I != null) AIDirector.I.StopPanic();
            if (HUD.I != null) HUD.I.Toast(stoppedMessage, 4f);
        }

        void OnDisable() => Sfx.Stop(_alarm, 0f);
    }
}
