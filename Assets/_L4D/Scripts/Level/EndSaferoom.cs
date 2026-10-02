using UnityEngine;

namespace L4D
{
    // 도착 세이프룸: 살아있는 전원이 안에 있고 문이 닫히면 탈출 성공
    public class EndSaferoom : SurvivorZone
    {
        public SaferoomDoor door;
        bool _hinted;

        protected override bool BlocksSpawns => true;

        protected override void Check()
        {
            if (GameFlow.I == null || GameFlow.I.IsGameOver) return;
            bool all = AllAliveInside();
            if (!_hinted && AnyInside())
            {
                _hinted = true;
                if (HUD.I != null) HUD.I.Toast("모두 들어오면 문을 닫아 탈출하세요", 4f);
            }
            if (all && door != null && door.IsFullyClosed)
            {
                door.locked = true;
                GameFlow.I.End(true);
            }
        }
    }
}
