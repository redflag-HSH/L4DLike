using UnityEngine;

namespace L4D
{
    // 전진 기지(로비, 게임의 시작 화면) → 경기 → 기지로 넘겨 주는 값 (호스트 쪽 정적 상태 — 씬이 바뀌어도 남는다, 클라이언트는 각 씬의 NV 로 받는다)
    //   방식: 0 모닥불(숨은 역할 생존, 2026-12-02 — 예전 배틀로얄 자리) · 1 팀 데스매치 · 2 개인 데스매치 · 3 팀 라운드전 (PVP, 정원 8) / 4 캠페인 · 5 오픈 미션 (협동, 최대 4명 + 봇)
    //   FromLobby: 기지에서 시작한 경기면 끝난 뒤 기지로 돌아간다 (PVP = 경기 끝, 협동 = 캠페인 완료·미션 완료. 아니면 같은 씬 재시작)
    //   BravoMask: 팀전 팀 배정 (bit = 그 슬롯이 브라보) — Deathmatch 가 DmNet 으로 복제
    //   LastResult: 끝난 경기 요약 (모드 컨트롤러가 쓰고 로비가 보여 줌)
    public static class PvpMatch
    {
        public const string LobbyScene = "L4D_Lobby";
        // 방식 → 게임 번호 (GameScenes). 캠페인은 고른 챕터 번호로 (ChapterGame)
        public const int CampaignMode = 4, OpenMissionMode = 5;
        public static readonly int[] ModeGames =
            { GameScenes.HoldoutIndex, GameScenes.TeamDeathmatchIndex, GameScenes.FreeForAllIndex, GameScenes.TeamRoundsIndex, 1, GameScenes.OpenFieldIndex };
        public static readonly string[] ModeNames = { "모닥불 (숨은 역할)", "팀 데스매치", "개인 데스매치", "팀 라운드전", "캠페인 (협동)", "오픈 미션 (협동)" };
        public static readonly string[] ModeMaps =
            { "설원 벌목장 · 최대 8명 · 7일", "팀전 · 먼저 25킬", "개인전 · 먼저 15킬", "팀전 · 먼저 5라운드 승리", "도시 탈출 · 5챕터", "들판 맵 3개 · 최대 4명" };
        // 작전 지시 ◀ ▶ 순서 (협동 먼저)
        public static readonly int[] ModeOrder = { CampaignMode, OpenMissionMode, 0, 1, 2, 3 };
        // 협동 방식 (감염자·디렉터, 최대 4명 + 빈자리 봇)
        public static bool ModeIsCoop(int mode) => mode == CampaignMode || mode == OpenMissionMode;
        // 그 방식에서 경기에 나가는 슬롯 수 (협동 = 4, PVP = 세션 정원)
        public static int ModeSlots(int mode, int capacity) => ModeIsCoop(mode) ? Mathf.Min(Net.MaxPlayers, capacity) : capacity;
        public static int NextMode(int mode, int delta)
        {
            int i = System.Array.IndexOf(ModeOrder, mode);
            if (i < 0) i = 0;
            return ModeOrder[(int)Mathf.Repeat(i + delta, ModeOrder.Length)];
        }

        // 캠페인 챕터 (작전 지시에서 고름, 0~5 = 챕터 1~6)
        public static int Chapter { get; set; }
        public static readonly string[] ChapterDescs =
        {
            "밤 · 거리 → 골목 → 창고 셔터 크레센도 → 거리 B 탱크",
            "밤/지하 · 지하철역 → 선로 터널 → 발전기실 보안 셔터",
            "해 질 녘 · 고가도로 경보차 → 붕괴 구간 → 공사장 · 탱크",
            "밤/실내 · 쇼핑몰 아트리움 질주 — 보안실 경보 끄기",
            "새벽 안개 · 항구 컨테이너 미로 → 구조 보트로 만을 건넌다",
            "늦은 오후 · 달리는 화물 열차 위 — 터널 호드 · 유압문 버티기 · 탱크 → 승무원차 (피날레)",
        };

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

        // 들판 맵 (2026-11-06 — 오픈 미션이 고른다, 번호 FieldCount = 랜덤). 씬은 GameScenes.FieldMissionScenes
        public static readonly string[] FieldNames = { "외곽 농촌 지대", "산간 벌목장", "사막 정유 기지" };
        public static readonly string[] FieldDescsMission =
        {
            "흐린 해 질 녘 농촌 · 농장 발전기 · 교회 중계기 업로드 · 급수탑 안테나 → 착륙장",
            "안개 낀 산간 · 제재소 전원 · 레인저 초소 구조 신호 · 산불 감시탑 중계기 → 숲 속 착륙장",
            "뜨거운 사막 · 정유 시설 압력 밸브 · 격납고 관제 무전 · 유전 비상 차단 → 북쪽 착륙장",
        };
        public static int FieldCount => FieldNames.Length;
        // 들판 맵을 고르는 방식 (오픈 미션). 모닥불은 맵 하나 (설원 벌목장)
        public static bool ModeIsField(int mode) => mode == OpenMissionMode;
        // 숨은 역할 생존 (모닥불)
        public const int HoldoutMode = 0;
        // 맵을 고르는 방식 = 데스매치 계열 (맵 3개 + 랜덤) · 들판 계열 (들판 맵 3개 + 랜덤). 캠페인은 같은 자리에서 챕터를 고른다 (ModeHasChoice)
        public static bool ModeHasMapChoice(int mode) => (mode >= 1 && mode <= 3) || ModeIsField(mode);
        public static bool ModeHasChoice(int mode) => ModeHasMapChoice(mode) || mode == CampaignMode;
        // 그 방식의 맵 수 (랜덤 번호 = 이 값)
        public static int MapCountOf(int mode) => ModeIsField(mode) ? FieldCount : MapCount;
        public static string MapNameOf(int mode, int map)
        {
            string[] names = ModeIsField(mode) ? FieldNames : MapNames;
            return map >= 0 && map < names.Length ? names[map] : "랜덤";
        }
        // 실제 씬 / 게임 번호 (map = 정해진 맵, 랜덤 아님)
        public static string MapSceneOf(int mode, int map) =>
            mode == OpenMissionMode ? GameScenes.FieldMissionScenes[Mathf.Clamp(map, 0, FieldCount - 1)]
            : MapScenes[Mathf.Clamp(map, 0, MapCount - 1)];
        public static int MapGameOf(int mode, int map) =>
            mode == OpenMissionMode ? GameScenes.FieldMissionGames[Mathf.Clamp(map, 0, FieldCount - 1)]
            : ModeGames[Mathf.Clamp(mode, 0, ModeGames.Length - 1)];
        // 고를 수 있는 개수 (데스매치·들판 = 맵 + 랜덤, 캠페인 = 챕터 5개)
        public static int ChoiceCount(int mode) => mode == CampaignMode ? GameScenes.ChapterCount : ModeHasMapChoice(mode) ? MapCountOf(mode) + 1 : 1;
        public static string ChoiceLabel(int mode, int choice) =>
            mode == CampaignMode ? GameScenes.ChapterTitle(Mathf.Clamp(choice, 0, GameScenes.ChapterCount - 1)) : MapNameOf(mode, choice);
        public static string ChoiceDesc(int mode, int choice)
        {
            if (mode == CampaignMode) return ChapterDescs[Mathf.Clamp(choice, 0, ChapterDescs.Length - 1)];
            if (!ModeHasMapChoice(mode)) return "";
            int n = MapCountOf(mode);
            if (choice < 0 || choice >= n) return $"랜덤 — 시작할 때 {n}개 맵 중 하나 (지난 판과 다른 맵)";
            return mode == OpenMissionMode ? FieldDescsMission[choice] : MapDescs[choice];
        }
        // 팀을 나누는 방식 (팀 데스매치·팀 라운드전)
        public static bool ModeIsTeam(int mode) => mode == 1 || mode == 3;

        // 그 방식 계열의 고른 맵 (데스매치 계열 MapChoice / 들판 계열 FieldChoice — 다음 판에도 유지)
        public static int MapChoiceOf(int mode) => Mathf.Clamp(ModeIsField(mode) ? FieldChoice : MapChoice, 0, MapCountOf(mode));
        public static void SetMapChoice(int mode, int choice)
        {
            if (ModeIsField(mode)) FieldChoice = choice;
            else MapChoice = choice;
        }

        // 랜덤 = 지난 판과 다른 맵 중에서 (계열마다 따로 기억)
        public static int ResolveMap(int mode, int choice)
        {
            int n = MapCountOf(mode);
            if (choice >= 0 && choice < n) return choice;
            int last = ModeIsField(mode) ? LastField : LastMap;
            int pick = Random.Range(0, n);
            if (n > 1 && pick == last) pick = (pick + Random.Range(1, n)) % n;
            return pick;
        }
        public static void SetLastMap(int mode, int map)
        {
            if (ModeIsField(mode)) LastField = map;
            else LastMap = map;
        }
        public static readonly string[] ModeRules =
        {
            "숨은 역할 · 4명 중 1명은 컬티스트(서로도 모름) · 모닥불을 지키며 7일을 버텨라 — 추위·밤 호드 · 장작은 나무를 베어서 · 마지막 날 헬기 · 컬티스트는 생존자를 모두 쓰러뜨리면 승리 · 빈자리는 봇(늘 생존자)",
            "알파 vs 브라보 · 죽으면 4초 뒤 부활 · 아군 피해 없음 · 8분 제한",
            "모두가 적 · 죽으면 4초 뒤 부활 · 8분 제한",
            "알파 vs 브라보 · 라운드 안에선 부활 없음 — 상대를 전멸시키면 라운드 승리 · 라운드 100초 · 매 라운드 진영에서 새 장비 · 아군 피해 없음",
            "협동 · 최대 4명(빈자리는 봇) · 하드코어 보급: 주운 총은 탄창 하나뿐 · 총은 한 번 줍고 사라짐 · 탄약 더미 2회 — 근접무기·의약품을 챙겨라 · 챕터를 깨면 다음 챕터로, 6챕터를 마치면 기지로 · 전멸하면 그 챕터 재시작",
            "협동 · 최대 4명(빈자리는 봇) · 넓은 들판의 목표 3곳(순서 자유) → 헬기 호출 → 탈출하면 기지로",
        };

        public static bool FromLobby { get; set; }
        public static int Mode { get; set; } = CampaignMode;
        public static byte BravoMask { get; set; } = GameRules.DefaultBravoMask;
        public static string LastResult { get; set; } = "";
        // 데스매치 맵 선택 (0 ~ MapCount-1, MapCount = 랜덤) / 지난 판에 실제로 한 맵
        public static int MapChoice { get; set; }
        public static int LastMap { get; set; } = -1;
        // 들판 맵 선택 (0 ~ FieldCount-1, FieldCount = 랜덤) / 지난 판에 실제로 한 들판 맵
        public static int FieldChoice { get; set; }
        public static int LastField { get; set; } = -1;
        // 데스매치·모닥불 빈자리를 봇으로 채우는가 (모닥불 봇은 늘 생존자)
        public static bool Bots { get; set; } = true;
        public static bool ModeHasBotOption(int mode) => mode >= 0 && mode <= 3;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            FromLobby = false;
            Mode = CampaignMode;
            Chapter = 0;
            BravoMask = GameRules.DefaultBravoMask;
            LastResult = "";
            Bots = true;
            MapChoice = 0;
            LastMap = -1;
            FieldChoice = 0;
            LastField = -1;
        }
    }
}
