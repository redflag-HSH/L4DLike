using UnityEngine;

namespace L4D
{
    // 영역에 처음 들어가면 안내 메시지. 각 클라이언트가 자기 생존자 기준으로 판정해 자기 화면에만 띄운다
    public class HintZone : SurvivorZone
    {
        [TextArea] public string message;
        public float duration = 4f;
        bool _fired;

        protected override bool LocalOnly => true;

        protected override void Check()
        {
            if (_fired) return;
            Survivor me = Survivor.Local;
            if (me == null || !me.IsAlive || !Contains(me)) return;
            _fired = true;
            if (HUD.I != null) HUD.I.Toast(message, duration);
        }
    }
}
