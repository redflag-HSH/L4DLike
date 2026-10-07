using UnityEngine;

namespace L4D
{
    // 메뉴/명령줄(-l4dchapter)/DevTools 가 고르는 게임 번호: 1~5 = 캠페인 챕터, 6 = 오픈 미션
    public static class GameScenes
    {
        public const int ChapterCount = 5;
        public const int OpenFieldIndex = 6;
        public const string OpenField = "L4D_OpenField";

        public static readonly string[] Titles =
        {
            "챕터 1: 무너진 거리", "챕터 2: 지하철", "챕터 3: 고가도로", "챕터 4: 쇼핑몰", "챕터 5: 항구 (피날레)",
            "오픈 미션: 외곽 농촌 지대",
        };

        public static int Count => Titles.Length;

        public static string ForIndex(int n) => n == OpenFieldIndex ? OpenField : $"L4D_Chapter{Mathf.Clamp(n, 1, ChapterCount)}";
    }
}
