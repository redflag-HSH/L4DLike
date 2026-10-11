using UnityEngine;

namespace L4D
{
    // PVP 로비 → 경기 → 로비로 넘겨 주는 값 (호스트 쪽 정적 상태 — 씬이 바뀌어도 남는다, 클라이언트는 각 씬의 NV 로 받는다)
    //   FromLobby: 로비에서 시작한 경기면 끝난 뒤 로비로 돌아간다 (아니면 같은 씬 재시작)
    //   BravoMask: 팀전 팀 배정 (bit = 그 슬롯이 브라보) — Deathmatch 가 DmNet 으로 복제
    //   LastResult: 끝난 경기 요약 (모드 컨트롤러가 쓰고 로비가 보여 줌)
    public static class PvpMatch
    {
        public const string LobbyScene = "L4D_Lobby";
        // 로비 방식 0~2 → 게임 번호 (GameScenes)
        public static readonly int[] ModeGames = { GameScenes.BattleRoyaleIndex, GameScenes.TeamDeathmatchIndex, GameScenes.FreeForAllIndex };
        public static readonly string[] ModeNames = { "배틀로얄", "팀 데스매치", "개인 데스매치" };
        public static readonly string[] ModeMaps = { "외곽 농촌 지대 (490m, 자기장 7단계)", "팀전 · 먼저 25킬", "개인전 · 먼저 15킬" };

        // 데스매치 맵 (로비에서 고름 — 번호 MapCount = 랜덤). 팀전·개인전 공용, 모두 점대칭
        public static readonly string[] MapScenes = { GameScenes.Arena, GameScenes.ArenaDowntown, GameScenes.ArenaFactory };
        public static readonly string[] MapNames = { "화물 야적장", "폐허 도심 교차로", "폐공장" };
        public static readonly string[] MapDescs =
        {
            "84×60m 컨테이너 야적장 · 가운데 창고 옥상 · 모서리 망루",
            "80×60m 해 질 녘 시가지 · 분수대 교차로 · 상가 옥상 · 2층 사무실",
            "74×50m 실내 공장 · 벽을 두른 캣워크 · 가운데 다리 · 제어실 지붕",
        };
        public static int MapCount => MapScenes.Length;
        public static bool ModeHasMapChoice(int mode) => mode == 1 || mode == 2;
        public static string MapLabel(int choice) => choice >= 0 && choice < MapCount ? MapNames[choice] : "랜덤";

        // 랜덤 = 지난 판과 다른 맵 중에서
        public static int ResolveMap(int choice)
        {
            if (choice >= 0 && choice < MapCount) return choice;
            int pick = Random.Range(0, MapCount);
            if (MapCount > 1 && pick == LastMap) pick = (pick + Random.Range(1, MapCount)) % MapCount;
            return pick;
        }
        public static readonly string[] ModeRules =
        {
            "최후의 1인이 우승 · 다운 없이 탈락 · 줄어드는 자기장 · 맵 곳곳의 전리품 · 빈자리는 봇",
            "알파 vs 브라보 · 죽으면 4초 뒤 부활 · 아군 피해 없음 · 8분 제한",
            "모두가 적 · 죽으면 4초 뒤 부활 · 8분 제한",
        };

        public static bool FromLobby { get; set; }
        public static int Mode { get; set; }
        public static byte BravoMask { get; set; } = GameRules.DefaultBravoMask;
        public static string LastResult { get; set; } = "";
        // 데스매치 맵 선택 (0 ~ MapCount-1, MapCount = 랜덤) / 지난 판에 실제로 한 맵
        public static int MapChoice { get; set; }
        public static int LastMap { get; set; } = -1;
        // 데스매치 빈자리를 봇으로 채우는가 (배틀로얄은 늘 채움)
        public static bool Bots { get; set; } = true;
        public static bool ModeHasBotOption(int mode) => mode == 1 || mode == 2;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            FromLobby = false;
            Mode = 0;
            BravoMask = GameRules.DefaultBravoMask;
            LastResult = "";
            Bots = true;
            MapChoice = 0;
            LastMap = -1;
        }
    }
}
