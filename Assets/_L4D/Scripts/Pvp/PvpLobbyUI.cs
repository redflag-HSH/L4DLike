using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // PVP 로비 화면 (각 피어 로컬, 코드 uGUI — PvpLobby 의 복제 상태를 매 프레임 그린다).
    //   왼쪽: 방식(호스트만 ◀ ▶)·맵(데스매치는 호스트가 ◀ ▶ — 맵 3개 + 랜덤)·규칙·봇 참가(데스매치, 호스트만 바꿈)·맵 미리보기
    //   오른쪽: 참가자 2열 × 4줄 (팀전 = 알파 / 브라보 열, 개인전 = 슬롯 앞 절반 / 뒤 절반) — 팀 색·이름·준비·팀 변경 + 지난 경기 결과
    //   아래: 준비(참가자) 또는 경기 시작(호스트, 모두 준비하면) · 나가기 / 시작 카운트다운
    public class PvpLobbyUI : MonoBehaviour
    {
        [Tooltip("방식별 맵 미리보기 (PvpMatch.ModeGames 순서 — 빌더가 미니맵을 넣는다)")]
        public Texture2D[] previews = new Texture2D[0];
        [Tooltip("데스매치 맵 미리보기 (PvpMatch.MapScenes 순서)")]
        public Texture2D[] mapPreviews = new Texture2D[0];

        const int Columns = 2;
        const int RowsPerColumn = Net.MaxSlots / Columns;
        const float RightX = 340f, ColumnGap = 554f, RowTop = 222f, RowStep = 82f, RowW = 540f, RowH = 74f;

        static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);
        static readonly Color RowColor = new Color(0.1f, 0.11f, 0.13f, 0.92f);
        static readonly Color RowMine = new Color(0.17f, 0.19f, 0.15f, 0.95f);
        static readonly Color RowEmpty = new Color(0.07f, 0.075f, 0.085f, 0.8f);
        static readonly Color ReadyColor = new Color(0.55f, 1f, 0.55f);

        class Row
        {
            public Image bg, strip;
            public Text name, sub, status;
            public Button teamButton;
            public int slot = -1;
        }

        readonly Row[] _rows = new Row[Net.MaxSlots];
        readonly Text[] _columnHeaders = new Text[Columns];
        readonly List<int>[] _columnSlots = { new List<int>(), new List<int>() };
        Text _subtitle, _mode, _map, _rules, _result, _wait, _countdown, _countdownSub, _hint, _players, _botsLabel, _previewCaption;
        Button _prev, _next, _main, _leave, _botsButton, _mapPrev, _mapNext;
        Text _mainText, _botsButtonText;
        RawImage _preview;
        GameObject _countdownRoot;
        int _lastTick = -1;

        void Start()
        {
            PlayerController.LockCursor(false);
            UIKit.EnsureEventSystem();
            Build();
        }

        void Build()
        {
            Canvas canvas = UIKit.CreateCanvas(transform, "LobbyCanvas", 10);
            Transform root = canvas.transform;
            UIKit.FullScreen(root, new Color(0.035f, 0.04f, 0.05f, 1f));
            Image top = UIKit.Panel(root, new Vector2(0f, 470f), new Vector2(4000f, 140f), new Color(0f, 0f, 0f, 0.35f));
            top.raycastTarget = false;

            UIKit.Label(root, "PVP 로비", new Vector2(-560f, 480f), new Vector2(700f, 90f), 64, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
            _subtitle = UIKit.Label(root, "", new Vector2(-210f, 425f), new Vector2(1400f, 40f), 24, UIKit.Title, Dim, TextAnchor.MiddleLeft);

            // ---- 왼쪽: 방식 ----
            UIKit.Panel(root, new Vector2(-600f, -15f), new Vector2(620f, 730f), new Color(0.07f, 0.08f, 0.09f, 0.9f)).raycastTarget = false;
            UIKit.Label(root, "방식", new Vector2(-600f, 318f), new Vector2(580f, 40f), 26, UIKit.Bold, UIKit.AccentColor);
            _prev = UIKit.Button(root, "◀", new Vector2(-858f, 262f), new Vector2(64f, 58f), () => ChangeMode(-1));
            _next = UIKit.Button(root, "▶", new Vector2(-342f, 262f), new Vector2(64f, 58f), () => ChangeMode(1));
            _mode = UIKit.Label(root, "", new Vector2(-600f, 262f), new Vector2(440f, 60f), 38, UIKit.Bold, Color.white);
            // 맵 (데스매치: 호스트 = ◀ ▶ — 맵 3개 + 랜덤)
            _mapPrev = UIKit.Button(root, "◀", new Vector2(-858f, 200f), new Vector2(64f, 50f), () => ChangeMap(-1));
            _mapNext = UIKit.Button(root, "▶", new Vector2(-342f, 200f), new Vector2(64f, 50f), () => ChangeMap(1));
            _map = UIKit.Label(root, "", new Vector2(-600f, 200f), new Vector2(440f, 40f), 25, UIKit.Bold, new Color(0.75f, 0.88f, 1f));
            _rules = UIKit.Label(root, "", new Vector2(-600f, 128f), new Vector2(570f, 88f), 19, UIKit.Regular, Dim);
            _rules.horizontalOverflow = HorizontalWrapMode.Wrap;
            // 봇 참가 (데스매치): 호스트 = 버튼, 참가자 = 글자
            _botsButton = UIKit.Button(root, "", new Vector2(-600f, 52f), new Vector2(460f, 50f), ToggleBots, 22);
            _botsButtonText = UIKit.ButtonText(_botsButton);
            _botsLabel = UIKit.Label(root, "", new Vector2(-600f, 52f), new Vector2(580f, 40f), 22, UIKit.Title, Color.white);
            var pv = UIKit.Rect(root, "Preview", new Vector2(-600f, -190f), new Vector2(320f, 320f)).gameObject.AddComponent<RawImage>();
            pv.raycastTarget = false;
            _preview = pv;
            _previewCaption = UIKit.Label(root, "", new Vector2(-600f, -330f), new Vector2(560f, 30f), 19, UIKit.Title, Color.white);
            _previewCaption.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.9f);

            // ---- 오른쪽: 참가자 2열 ----
            _players = UIKit.Label(root, "", new Vector2(RightX, 322f), new Vector2(1100f, 40f), 26, UIKit.Bold, UIKit.AccentColor);
            for (int c = 0; c < Columns; c++)
            {
                float x = ColumnX(c);
                _columnHeaders[c] = UIKit.Label(root, "", new Vector2(x, 276f), new Vector2(RowW, 32f), 22, UIKit.Bold, Color.white);
                for (int r = 0; r < RowsPerColumn; r++)
                {
                    float y = RowTop - r * RowStep;
                    var row = new Row();
                    row.bg = UIKit.Panel(root, new Vector2(x, y), new Vector2(RowW, RowH), RowColor, $"Row{c}_{r}");
                    row.bg.raycastTarget = false;
                    Transform t = row.bg.transform;
                    row.strip = UIKit.Panel(t, new Vector2(-RowW * 0.5f + 5f, 0f), new Vector2(10f, RowH), Color.gray, "Team");
                    row.strip.raycastTarget = false;
                    row.name = UIKit.Label(t, "", new Vector2(-112f, 11f), new Vector2(290f, 36f), 24, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
                    row.sub = UIKit.Label(t, "", new Vector2(-112f, -20f), new Vector2(290f, 26f), 17, UIKit.Regular, Dim, TextAnchor.MiddleLeft);
                    row.status = UIKit.Label(t, "", new Vector2(95f, 0f), new Vector2(130f, 36f), 21, UIKit.Title, Dim);
                    Row captured = row;
                    row.teamButton = UIKit.Button(t, "팀 변경", new Vector2(214f, 0f), new Vector2(96f, 44f), () => ChangeTeam(captured.slot), 19);
                    _rows[c * RowsPerColumn + r] = row;
                }
            }

            // ---- 지난 경기 ----
            UIKit.Panel(root, new Vector2(RightX, -242f), new Vector2(1108f, 236f), new Color(0.07f, 0.08f, 0.09f, 0.9f)).raycastTarget = false;
            UIKit.Label(root, "지난 경기", new Vector2(RightX, -142f), new Vector2(1070f, 30f), 21, UIKit.Bold, UIKit.AccentColor, TextAnchor.MiddleLeft);
            _result = UIKit.Label(root, "", new Vector2(RightX, -256f), new Vector2(1070f, 190f), 18, UIKit.Regular, new Color(1f, 1f, 1f, 0.8f), TextAnchor.UpperLeft);
            _result.horizontalOverflow = HorizontalWrapMode.Wrap;
            _result.lineSpacing = 0.95f;

            // ---- 아래 버튼 ----
            _main = UIKit.Button(root, "준비", new Vector2(130f, -460f), new Vector2(460f, 72f), MainButton, 32);
            _mainText = UIKit.ButtonText(_main);
            _leave = UIKit.Button(root, "나가기", new Vector2(520f, -460f), new Vector2(260f, 72f), Leave, 28);
            _hint = UIKit.Label(root, "", new Vector2(-600f, -460f), new Vector2(620f, 40f), 20, UIKit.Regular, Dim);
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            _wait = UIKit.Label(root, "로비 정보를 받는 중...", new Vector2(0f, 0f), new Vector2(900f, 60f), 34, UIKit.Title, Color.white);

            // ---- 카운트다운 ----
            _countdownRoot = UIKit.FullScreen(root, new Color(0f, 0f, 0f, 0.86f)).gameObject;
            _countdownRoot.name = "Countdown";
            _countdownRoot.GetComponent<Image>().raycastTarget = false;
            _countdownSub = UIKit.Label(_countdownRoot.transform, "", new Vector2(0f, 80f), new Vector2(1200f, 50f), 32, UIKit.Title, UIKit.AccentColor);
            _countdown = UIKit.Label(_countdownRoot.transform, "", new Vector2(0f, -20f), new Vector2(400f, 160f), 140, UIKit.Bold, Color.white);
            _countdownRoot.SetActive(false);
        }

        static float ColumnX(int c) => RightX + (c == 0 ? -ColumnGap * 0.5f : ColumnGap * 0.5f);

        // ---------------- Buttons ----------------

        void ChangeMode(int delta)
        {
            PvpLobby l = PvpLobby.I;
            if (l != null && l.IsHost) l.SetMode(l.Mode + delta);
        }

        void ChangeMap(int delta)
        {
            PvpLobby l = PvpLobby.I;
            if (l != null && l.IsHost) l.SetMap(l.MapChoice + delta);
        }

        void ToggleBots()
        {
            PvpLobby l = PvpLobby.I;
            if (l != null && l.IsHost) l.SetBots(!l.BotOption);
        }

        void ChangeTeam(int slot)
        {
            if (PvpLobby.I != null && slot >= 0) PvpLobby.I.ChangeTeam(slot);
        }

        void MainButton()
        {
            PvpLobby l = PvpLobby.I;
            if (l == null) return;
            if (!l.IsHost)
            {
                l.ToggleReady();
                return;
            }
            if (l.Counting) l.CancelStart();
            else l.StartMatch();
        }

        void Leave()
        {
            PvpLobby l = PvpLobby.I;
            if (NetSession.I != null) NetSession.I.Leave(l != null && l.IsHost ? "로비를 닫았습니다" : "로비에서 나왔습니다");
        }

        // ---------------- Draw ----------------

        void Update()
        {
            if (_main == null) return;
            if (Cursor.lockState != CursorLockMode.None) PlayerController.LockCursor(false);
            PvpLobby l = PvpLobby.I;
            NetworkManager m = NetworkManager.Singleton;
            bool ready = l != null && (l.IsSpawned || m == null || !m.IsListening) && l.HumanCount > 0;
            _wait.gameObject.SetActive(!ready);
            if (!ready)
            {
                _main.interactable = false;
                return;
            }

            int mode = l.Mode;
            int me = l.LocalSlot;
            bool host = l.IsHost;
            int capacity = l.Capacity;
            string port = m != null && m.NetworkConfig.NetworkTransport is Unity.Netcode.Transports.UTP.UnityTransport t ? t.ConnectionData.Port.ToString() : Net.DefaultPort.ToString();
            int hs = Mathf.Clamp(l.State.hostSlot, 0, Net.MaxSlots - 1);
            _subtitle.text = $"호스트 {l.NickOf(hs)} · 포트 {port}/UDP · 최대 {capacity}명 · F10 = 나가기";

            _mode.text = PvpMatch.ModeNames[mode];
            _prev.gameObject.SetActive(host);
            _next.gameObject.SetActive(host);
            _prev.interactable = _next.interactable = !l.Counting;
            // 맵: 데스매치 = 고른 맵(랜덤이면 미리보기를 돌려 보여 줌), 배틀로얄 = 고정
            bool maps = l.HasMapChoice;
            int choice = l.MapChoice;
            bool random = maps && choice >= PvpMatch.MapCount;
            _mapPrev.gameObject.SetActive(host && maps);
            _mapNext.gameObject.SetActive(host && maps);
            _mapPrev.interactable = _mapNext.interactable = !l.Counting;
            _map.text = maps ? $"맵: {PvpMatch.MapLabel(choice)}" : PvpMatch.ModeMaps[mode];
            string mapDesc = !maps ? "" : random ? "\n랜덤 — 시작할 때 3개 맵 중 하나 (지난 판과 다른 맵)" : $"\n{PvpMatch.MapDescs[choice]}";
            _rules.text = (maps ? $"{PvpMatch.ModeMaps[mode]} · " : "") + PvpMatch.ModeRules[mode] + mapDesc;
            Texture2D tex;
            if (!maps) tex = mode < previews.Length ? previews[mode] : null;
            else
            {
                int shown = random ? (l.ResolvedMap >= 0 ? l.ResolvedMap : (int)(Time.unscaledTime / 0.9f) % PvpMatch.MapCount) : choice;
                tex = shown < mapPreviews.Length ? mapPreviews[shown] : null;
            }
            _preview.texture = tex;
            _preview.enabled = tex != null;
            _preview.color = random && l.ResolvedMap < 0 ? new Color(1f, 1f, 1f, 0.55f) : Color.white;
            _previewCaption.text = random ? (l.ResolvedMap >= 0 ? $"랜덤 → {PvpMatch.MapNames[l.ResolvedMap]}" : "랜덤 ?") : "";

            // 봇 참가
            string botsText = l.BotOption ? "봇 참가: 켬 · 빈자리를 봇이 채움" : "봇 참가: 끔 · 사람끼리만";
            _botsButton.gameObject.SetActive(host && l.HasBotOption);
            _botsButtonText.text = botsText;
            _botsButton.interactable = !l.Counting;
            _botsLabel.gameObject.SetActive(!host || !l.HasBotOption);
            _botsLabel.text = l.HasBotOption ? botsText : "빈자리는 봇이 채웁니다";
            _botsLabel.color = l.HasBotOption ? Color.white : Dim;

            // 참가자 2열: 팀전 = 알파 / 브라보, 아니면 앞 절반 / 뒤 절반
            bool teams = l.TeamMode;
            _columnSlots[0].Clear();
            _columnSlots[1].Clear();
            for (int slot = 0; slot < capacity; slot++)
            {
                int col = teams ? l.TeamOf(slot) : (slot < (capacity + 1) / 2 ? 0 : 1);
                _columnSlots[col].Add(slot);
            }
            int playing = 0;
            for (int slot = 0; slot < capacity; slot++)
                if (l.Plays(slot)) playing++;
            _players.text = $"참가자 · 사람 {l.HumanCount}/{capacity}" + (l.BotsFill ? $" (봇 {capacity - l.HumanCount})" : $" · 경기 인원 {playing}");
            for (int c = 0; c < Columns; c++)
            {
                Text header = _columnHeaders[c];
                header.gameObject.SetActive(teams);
                if (teams)
                {
                    int humans = l.HumansInTeam(c);
                    header.text = $"{GameRules.TeamNames[c]} 팀 · 사람 {humans}";
                    header.color = GameRules.TeamColors[c];
                }
                for (int r = 0; r < RowsPerColumn; r++)
                {
                    Row row = _rows[c * RowsPerColumn + r];
                    int slot = r < _columnSlots[c].Count ? _columnSlots[c][r] : -1;
                    row.slot = slot;
                    row.bg.gameObject.SetActive(slot >= 0);
                    if (slot >= 0) DrawRow(l, row, slot, me, host, teams, mode);
                }
            }

            string result = l.Result;
            _result.text = string.IsNullOrEmpty(result) ? "아직 끝난 경기가 없습니다" : result;
            _result.color = string.IsNullOrEmpty(result) ? Dim : new Color(1f, 1f, 1f, 0.85f);

            // 아래 버튼
            string block = l.StartBlock;
            if (host)
            {
                int waiting = l.HumanCount - l.ReadyCount;
                _mainText.text = l.Counting ? "시작 취소" : waiting > 0 ? $"준비 대기 ({l.ReadyCount}/{l.HumanCount})" : block != null ? "인원 부족" : "경기 시작";
                _main.interactable = l.Counting || (waiting == 0 && block == null);
                _hint.text = block ?? (l.HumanCount <= 1 ? $"혼자면 봇 {capacity - 1}명과 경기합니다 · 다른 PC 는 메인 메뉴의 참가로 접속"
                    : waiting > 0 ? "모든 참가자가 준비하면 시작할 수 있습니다" : "모두 준비됐습니다");
            }
            else
            {
                bool r = me >= 0 && l.Ready(me);
                _mainText.text = r ? "준비 취소" : "준비";
                _main.interactable = me >= 0 && !l.Counting;
                _hint.text = block ?? (r ? "호스트가 경기를 시작하기를 기다리는 중" : "준비를 누르면 호스트가 경기를 시작할 수 있습니다");
            }

            // 카운트다운
            _countdownRoot.SetActive(l.Counting);
            if (l.Counting)
            {
                float left = l.CountdownLeft;
                int sec = Mathf.CeilToInt(left);
                _countdown.text = sec > 0 ? sec.ToString() : "!";
                string where = l.HasMapChoice && l.ResolvedMap >= 0
                    ? PvpMatch.MapNames[l.ResolvedMap] + (l.MapChoice >= PvpMatch.MapCount ? " (랜덤)" : "")
                    : PvpMatch.ModeMaps[mode];
                _countdownSub.text = $"{PvpMatch.ModeNames[mode]} · {where}";
                if (sec != _lastTick && sec > 0)
                {
                    _lastTick = sec;
                    if (Sfx.Bank != null) Sfx.Play2D(Sfx.Bank.uiHeadshot, 0.6f, sec == 1 ? 1.4f : 1f);
                }
            }
            else _lastTick = -1;
        }

        static void DrawRow(PvpLobby l, Row row, int slot, int me, bool host, bool teams, int mode)
        {
            bool human = l.Human(slot);
            bool plays = l.Plays(slot);
            int team = l.TeamOf(slot);
            row.bg.color = slot == me ? RowMine : plays ? RowColor : RowEmpty;
            row.strip.color = teams ? GameRules.TeamColors[team] : plays ? SurvivorRoster.Get(slot).color : new Color(0.3f, 0.3f, 0.3f);
            row.name.text = l.DisplayName(slot) + (slot == me ? "  (나)" : "");
            row.name.color = human ? Color.white : new Color(1f, 1f, 1f, plays ? 0.5f : 0.3f);
            row.sub.text = teams ? $"{GameRules.TeamNames[team]} 팀" : mode == 0 ? "개인 · 최후의 1인" : "개인전";
            row.sub.color = teams ? GameRules.TeamColors[team] : Dim;
            if (slot == l.State.hostSlot && human) { row.status.text = "호스트"; row.status.color = UIKit.AccentColor; }
            else if (!human) { row.status.text = plays ? "봇" : ""; row.status.color = Dim; }
            else if (l.Ready(slot)) { row.status.text = "준비 완료"; row.status.color = ReadyColor; }
            else { row.status.text = "대기 중"; row.status.color = new Color(1f, 0.75f, 0.5f); }
            // 팀 변경: 팀전에서 자기 줄(상대 팀에 봇·빈자리가 있을 때) 또는 호스트는 경기에 나가는 줄 (봇을 끈 빈자리는 옮길 게 없다)
            bool canSwap = teams && !l.Counting && plays && (host || (slot == me && OtherTeamHasFree(l, team)));
            row.teamButton.gameObject.SetActive(canSwap);
        }

        static bool OtherTeamHasFree(PvpLobby l, int team)
        {
            for (int slot = 0; slot < l.Capacity; slot++)
                if (l.TeamOf(slot) != team && !l.Human(slot)) return true;
            return false;
        }
    }
}
