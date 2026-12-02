using UnityEngine;

namespace L4D
{
    // 챕터 씬 정보 (빌더가 배치, 모든 피어 동일한 정적 데이터). 클리어 시 GameFlow 가 다음 씬을 네트워크로 로드한다.
    // 이전 챕터 상태 적용은 GameFlow 가 생존자를 스폰할 때 서버에서 한다 (Campaign.ApplyTo).
    public class ChapterInfo : MonoBehaviour
    {
        public static ChapterInfo I { get; private set; }

        public int chapter = 1;
        public int chapterCount = 5;
        public string title = "무너진 거리";
        [Tooltip("클리어 후 로드할 씬 이름 (피날레는 캠페인 첫 챕터)")]
        public string nextScene;
        public string nextTitle;
        [Tooltip("피날레: 구조되면 캠페인 완료")]
        public bool isFinale;
        [Tooltip("하드코어 탄약 규칙 (GameRules.ScarceAmmo): 주운 주무기 총은 예비탄 0 — 캠페인 전용, 모든 피어가 켠다")]
        public bool scarceAmmo = true;

        public bool IsLastChapter => isFinale || chapter >= chapterCount;

        void Awake()
        {
            I = this;
            GameRules.ScarceAmmo = scarceAmmo;
        }

        void OnDestroy()
        {
            if (I != this) return;
            I = null;
            GameRules.ScarceAmmo = false;
        }
    }
}
