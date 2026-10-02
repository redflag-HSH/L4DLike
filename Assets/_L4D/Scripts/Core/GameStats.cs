using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 챕터 통계: 경과 시간, 처치 수 (탈출 화면 표시용). 서버가 세고 모든 피어에 복제한다
    public class GameStats : NetBehaviour
    {
        public static GameStats I { get; private set; }

        readonly NetworkVariable<int> _common = new NetworkVariable<int>(0, Everyone, ServerWrite);
        readonly NetworkVariable<int> _special = new NetworkVariable<int>(0, Everyone, ServerWrite);
        readonly NetworkVariable<float> _start = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<float> _end = new NetworkVariable<float>(-1f, Everyone, ServerWrite);

        public int CommonKills => _common.Value;
        public int SpecialKills => _special.Value;
        public float StartTime => _start.Value;
        // 게임 종료 후엔 멈춘 시간. 종료 프레임(아직 _end 기록 전, 예: Campaign.CompleteChapter)엔 현재 시각
        public float Elapsed => (_end.Value >= 0f ? _end.Value : Net.Now) - StartTime;

        void Awake()
        {
            I = this;
            CommonInfected.AnyDied += OnCommon;
            SpecialInfected.AnyDied += OnSpecial;
        }

        void Start()
        {
            if (!Net.IsOnline) _start.Value = Net.Now;
        }

        public override void OnNetworkSpawn()
        {
            // 서버 시각 기준으로 다시 시작 (호스트 시작 전 오프라인 시각과 섞이지 않게)
            if (IsServer) _start.Value = Net.Now;
        }

        public override void OnDestroy()
        {
            CommonInfected.AnyDied -= OnCommon;
            SpecialInfected.AnyDied -= OnSpecial;
            if (I == this) I = null;
            base.OnDestroy();
        }

        void Update()
        {
            if (Auth && GameFlow.I != null && GameFlow.I.IsGameOver && _end.Value < 0f) _end.Value = Net.Now;
        }

        void OnCommon(CommonInfected z)
        {
            if (Auth) _common.Value++;
        }

        void OnSpecial(SpecialInfected s)
        {
            if (Auth) _special.Value++;
        }

        public string Summary()
        {
            int t = Mathf.FloorToInt(Elapsed);
            return $"시간 {t / 60:00}:{t % 60:00}   좀비 {CommonKills}   특수 감염자 {SpecialKills}";
        }
    }
}
