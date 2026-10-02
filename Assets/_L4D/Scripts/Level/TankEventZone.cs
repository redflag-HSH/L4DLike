using UnityEngine;

namespace L4D
{
    // 영역에 처음 들어가면 탱크 등장 (서버)
    public class TankEventZone : SurvivorZone
    {
        bool _fired;

        protected override void Check()
        {
            if (_fired || !AnyInside()) return;
            _fired = true;
            if (AIDirector.I != null) AIDirector.I.SpawnSpecial(SpecialType.Tank);
        }
    }
}
