using UnityEngine;

namespace L4D
{
    // 영역에 처음 들어가면 안내 메시지
    public class HintZone : SurvivorZone
    {
        [TextArea] public string message;
        public float duration = 4f;
        bool _fired;

        protected override void Check()
        {
            if (_fired || !AnyInside()) return;
            _fired = true;
            if (HUD.I != null) HUD.I.Toast(message, duration);
        }
    }
}
