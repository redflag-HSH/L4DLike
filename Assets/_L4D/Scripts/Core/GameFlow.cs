using UnityEngine;
using UnityEngine.SceneManagement;

namespace L4D
{
    // 판정: 모든 생존자가 다운/사망하면 전멸 → 잠시 후 같은 챕터 재시작. 탈출(세이프룸/구조) 시 승리 → 다음 챕터.
    public class GameFlow : MonoBehaviour
    {
        public static GameFlow I { get; private set; }

        public float restartDelay = 6f;
        [Tooltip("챕터 클리어 후 다음 챕터까지 / 캠페인 완료 후 처음으로 돌아갈 때까지")]
        public float nextChapterDelay = 7f;
        public float campaignEndDelay = 12f;
        [Tooltip("모두 다운되면 전멸 처리 (봇 없이 테스트할 땐 끈다)")]
        public bool failWhenAllDown = true;

        public bool IsGameOver { get; private set; }
        public bool Victory { get; private set; }
        public float RestartIn => Mathf.Max(0f, _restartAt - Time.unscaledTime);

        float _restartAt;

        void Awake() => I = this;

        void OnDestroy()
        {
            if (I == this) I = null;
        }

        void Update()
        {
            if (IsGameOver)
            {
                if (Time.unscaledTime < _restartAt) return;
                ChapterInfo chapter = ChapterInfo.I;
                if (CampaignComplete) Campaign.Reset();
                if (Victory && chapter != null && !string.IsNullOrEmpty(chapter.nextScene))
                    SceneManager.LoadScene(chapter.nextScene);
                else SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
                return;
            }
            if (failWhenAllDown && Survivor.All.Count > 0 && AllDown()) End(false);
        }

        static bool AllDown()
        {
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && !s.IsIncapacitated) return false;
            return true;
        }

        public void End(bool victory)
        {
            if (IsGameOver) return;
            IsGameOver = true;
            Victory = victory;
            float delay = restartDelay;
            ChapterInfo chapter = ChapterInfo.I;
            if (victory && chapter != null)
            {
                // 팀 상태/통계를 다음 챕터로. 캠페인 마지막이면 결과 화면 뒤 처음부터 (상태 초기화는 로드 직전)
                Campaign.CompleteChapter();
                delay = chapter.IsLastChapter ? campaignEndDelay : nextChapterDelay;
                CampaignComplete = chapter.IsLastChapter;
            }
            _restartAt = Time.unscaledTime + delay;
        }

        // 피날레 구조 성공 (결과 화면에 캠페인 누적 통계 표시)
        public bool CampaignComplete { get; private set; }
    }
}
