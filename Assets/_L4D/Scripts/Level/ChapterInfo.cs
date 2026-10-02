using UnityEngine;

namespace L4D
{
    // 챕터 씬 정보 (빌더가 배치). 시작 시 이전 챕터 상태를 적용하고, 클리어 시 GameFlow 가 다음 씬을 로드한다.
    // WeaponHandler.Start(기본 무기 지급) 뒤에 적용해야 하므로 늦게 실행한다.
    [DefaultExecutionOrder(1000)]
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

        public bool IsLastChapter => isFinale || chapter >= chapterCount;

        void Awake() => I = this;

        void OnDestroy()
        {
            if (I == this) I = null;
        }

        void Start()
        {
            foreach (Survivor s in Survivor.All) Campaign.ApplyTo(s);
        }
    }
}
