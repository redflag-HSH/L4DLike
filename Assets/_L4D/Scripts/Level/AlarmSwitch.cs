using UnityEngine;

namespace L4D
{
    // 질주 이벤트의 경보 해제 스위치 (경보가 울리는 동안만 사용 가능). gate 가 있으면 경보를 끄면서 연다
    public class AlarmSwitch : Interactable
    {
        public override Vector3 GesturePoint => TriggerCenter(); // 손은 장치 가운데로
        public GauntletTrigger gauntlet;
        public CrescendoGate gate;

        void Reset() => prompt = "경보 해제";

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && gauntlet != null && gauntlet.IsActive;

        public override void Interact(Interactor who)
        {
            if (gauntlet == null || !gauntlet.IsActive) return;
            NetFx.Sound(Sfx.Bank.panicButton, transform.position);
            gauntlet.Stop();
            if (gate != null) gate.BeginOpening();
        }
    }
}
