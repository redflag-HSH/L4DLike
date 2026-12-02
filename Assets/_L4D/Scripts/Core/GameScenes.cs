using UnityEngine;

namespace L4D
{
    // 메뉴/명령줄(-l4dchapter)/DevTools 가 고르는 게임 번호: 1~5 = 캠페인 챕터, 6 = 오픈 미션, 7 = PVP 모닥불 (숨은 역할 생존 — 2026-12-02, 예전 배틀로얄 자리),
    // 8/9 = 팀/개인 데스매치 (화물 야적장 — 같은 씬, 방식은 호스트가 고른 번호로), 10/11 = 팀 데스매치 (폐허 도심 교차로 / 폐공장),
    // 12 = 팀 라운드전 (화물 야적장 — 데스매치 씬의 Deathmatch 가 라운드 방식으로). PVP 로비는 방식(8/9/12)을 고른 뒤 맵 씬을 따로 고른다 (PvpMatch.MapScenes)
    // 13/14 = 오픈 미션 2·3 (산간 벌목장 · 사막 정유 기지) — 로비는 들판 맵을 따로 고른다 (PvpMatch.FieldMissionScenes). 15/16 = 비어 있음 (예전 배틀로얄 2·3, 모닥불로 이어짐)
    public static class GameScenes
    {
        public const int ChapterCount = 6;
        // 챕터 6 "폭주 열차"는 번호 6 이 오픈 미션이라 따로 (17)
        public const int Chapter6Index = 17;
        public const string Chapter6 = "L4D_Chapter6";
        public const int OpenFieldIndex = 6;
        public const string OpenField = "L4D_OpenField";
        public const int HoldoutIndex = 7;
        public const string Holdout = "L4D_Holdout";
        public const int OpenField2Index = 13, OpenField3Index = 14;
        public const string OpenField2 = "L4D_OpenField2", OpenField3 = "L4D_OpenField3";
        // 들판 맵 번호(0 농촌 · 1 벌목장 · 2 사막) → 씬 / 게임 번호
        public static readonly string[] FieldMissionScenes = { OpenField, OpenField2, OpenField3 };
        public static readonly int[] FieldMissionGames = { OpenFieldIndex, OpenField2Index, OpenField3Index };
        public const int TeamDeathmatchIndex = 8, FreeForAllIndex = 9;
        public const string Arena = "L4D_Arena";
        public const int TeamDeathmatchDowntownIndex = 10, TeamDeathmatchFactoryIndex = 11;
        public const string ArenaDowntown = "L4D_ArenaDowntown", ArenaFactory = "L4D_ArenaFactory";
        public const int TeamRoundsIndex = 12;
        public const string Lobby = PvpMatch.LobbyScene;
        // 빌드 순서 0: 빈 부트 씬 → 곧바로 전진 기지 (BootLoader)
        public const string Boot = "L4D_Boot";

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
            "챕터 1: 무너진 거리", "챕터 2: 지하철", "챕터 3: 고가도로", "챕터 4: 쇼핑몰", "챕터 5: 항구",
            "오픈 미션: 외곽 농촌 지대",
            "PVP: 모닥불 (설원 벌목장)",
            "PVP: 팀 데스매치 (화물 야적장)",
            "PVP: 개인 데스매치 (화물 야적장)",
            "PVP: 팀 데스매치 (폐허 도심 교차로)",
            "PVP: 팀 데스매치 (폐공장)",
            "PVP: 팀 라운드전 (화물 야적장)",
            "오픈 미션: 산간 벌목장",
            "오픈 미션: 사막 정유 기지",
            "(비어 있음 — 모닥불)",
            "(비어 있음 — 모닥불)",
            "챕터 6: 폭주 열차 (피날레)",
        };

        // 캠페인 챕터 순번(0~5) → 게임 번호 / 제목
        public static int ChapterGame(int chapter) => chapter >= 5 ? Chapter6Index : Mathf.Clamp(chapter, 0, 4) + 1;
        public static string ChapterTitle(int chapter) => Titles[ChapterGame(chapter) - 1];

        // 팀전 번호인가 (데스매치가 팀/개인을 정한다)
        public static bool IsTeamDeathmatch(int n) => n == TeamDeathmatchIndex || n == TeamDeathmatchDowntownIndex || n == TeamDeathmatchFactoryIndex;
        // 라운드전 번호인가 (팀전 · 라운드마다 부활 없음)
        public static bool IsRounds(int n) => n == TeamRoundsIndex;

        public static int Count => Titles.Length;

        public static string ForIndex(int n) =>
            n == OpenFieldIndex ? OpenField : n == HoldoutIndex || n == 15 || n == 16 ? Holdout :
            n == OpenField2Index ? OpenField2 : n == OpenField3Index ? OpenField3 :
            n == TeamDeathmatchIndex || n == FreeForAllIndex || n == TeamRoundsIndex ? Arena :
            n == TeamDeathmatchDowntownIndex ? ArenaDowntown : n == TeamDeathmatchFactoryIndex ? ArenaFactory :
            n == Chapter6Index ? Chapter6 :
            $"L4D_Chapter{Mathf.Clamp(n, 1, 5)}";
    }
}
