using UnityEngine;

namespace L4D
{
    // 챕터 통계: 경과 시간, 처치 수 (탈출 화면 표시용)
    public class GameStats : MonoBehaviour
    {
        public static GameStats I { get; private set; }

        public int CommonKills { get; private set; }
        public int SpecialKills { get; private set; }
        public float StartTime { get; private set; }
        // 게임 종료 후엔 멈춘 시간. 종료 프레임(아직 _endTime 기록 전, 예: Campaign.CompleteChapter)엔 현재 시각
        public float Elapsed => (GameFlow.I != null && GameFlow.I.IsGameOver && _endTime > 0f ? _endTime : Time.time) - StartTime;

        float _endTime;

        void Awake()
        {
            I = this;
            StartTime = Time.time;
            CommonInfected.AnyDied += OnCommon;
            SpecialInfected.AnyDied += OnSpecial;
        }

        void OnDestroy()
        {
            CommonInfected.AnyDied -= OnCommon;
            SpecialInfected.AnyDied -= OnSpecial;
            if (I == this) I = null;
        }

        void Update()
        {
            if (GameFlow.I != null && GameFlow.I.IsGameOver && _endTime <= 0f) _endTime = Time.time;
        }

        void OnCommon(CommonInfected z) => CommonKills++;
        void OnSpecial(SpecialInfected s) => SpecialKills++;

        public string Summary()
        {
            int t = Mathf.FloorToInt(Elapsed);
            return $"시간 {t / 60:00}:{t % 60:00}   좀비 {CommonKills}   특수 감염자 {SpecialKills}";
        }
    }
}
