using UnityEngine;

namespace L4D
{
    // 메뉴/명령줄(-l4dchapter)/DevTools 가 고르는 게임 번호: 1~5 = 캠페인 챕터, 6 = 오픈 미션, 7 = PVP 배틀로얄,
    // 8/9 = 팀/개인 데스매치 (화물 야적장 — 같은 씬, 방식은 호스트가 고른 번호로), 10/11 = 팀 데스매치 (폐허 도심 교차로 / 폐공장).
    // PVP 로비는 방식(8/9)을 고른 뒤 맵 씬을 따로 고른다 (PvpMatch.MapScenes)
    public static class GameScenes
    {
        public const int ChapterCount = 5;
        public const int OpenFieldIndex = 6;
        public const string OpenField = "L4D_OpenField";
        public const int BattleRoyaleIndex = 7;
        public const string BattleRoyale = "L4D_BattleRoyale";
        public const int TeamDeathmatchIndex = 8, FreeForAllIndex = 9;
        public const string Arena = "L4D_Arena";
        public const int TeamDeathmatchDowntownIndex = 10, TeamDeathmatchFactoryIndex = 11;
        public const string ArenaDowntown = "L4D_ArenaDowntown", ArenaFactory = "L4D_ArenaFactory";
        public const string Lobby = PvpMatch.LobbyScene;

        // 호스트가 마지막으로 고른 게임 번호 (0 = 씬을 바로 실행). 데스매치가 팀/개인전을 정한다 (재시작해도 유지)
        public static int Chosen { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Chosen = 0;

        // 게임 번호를 고르고 씬 이름을 돌려준다 (호스트 시작·씬 전환 경로는 모두 이걸 거친다)
        public static string Choose(int n)
        {
            Chosen = n;
            return ForIndex(n);
        }

        public static readonly string[] Titles =
        {
            "챕터 1: 무너진 거리", "챕터 2: 지하철", "챕터 3: 고가도로", "챕터 4: 쇼핑몰", "챕터 5: 항구 (피날레)",
            "오픈 미션: 외곽 농촌 지대",
            "PVP: 배틀로얄 (외곽 농촌 지대)",
            "PVP: 팀 데스매치 (화물 야적장)",
            "PVP: 개인 데스매치 (화물 야적장)",
            "PVP: 팀 데스매치 (폐허 도심 교차로)",
            "PVP: 팀 데스매치 (폐공장)",
        };

        // 팀전 번호인가 (데스매치가 팀/개인을 정한다)
        public static bool IsTeamDeathmatch(int n) => n == TeamDeathmatchIndex || n == TeamDeathmatchDowntownIndex || n == TeamDeathmatchFactoryIndex;

        public static int Count => Titles.Length;

        public static string ForIndex(int n) =>
            n == OpenFieldIndex ? OpenField : n == BattleRoyaleIndex ? BattleRoyale :
            n == TeamDeathmatchIndex || n == FreeForAllIndex ? Arena :
            n == TeamDeathmatchDowntownIndex ? ArenaDowntown : n == TeamDeathmatchFactoryIndex ? ArenaFactory :
            $"L4D_Chapter{Mathf.Clamp(n, 1, ChapterCount)}";
    }
}
