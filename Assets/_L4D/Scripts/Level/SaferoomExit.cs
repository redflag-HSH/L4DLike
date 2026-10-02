using UnityEngine;

namespace L4D
{
    // 시작 세이프룸: 누군가 밖으로 나가면 디렉터 활성화
    public class SaferoomExit : SurvivorZone
    {
        public string message = "감염자들이 몰려옵니다. 도착 세이프룸까지 이동하세요!";
        bool _fired;

        protected override bool BlocksSpawns => true;

        protected override void Check()
        {
            if (_fired) return;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive || Contains(s)) continue;
                _fired = true;
                if (AIDirector.I != null) AIDirector.I.Activate();
                if (HUD.I != null) HUD.I.Toast(message, 4f);
                return;
            }
        }
    }
}
