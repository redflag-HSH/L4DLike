using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace L4D
{
    // 전진 기지 로비 화면 = 게임의 메인 메뉴 (각 피어 로컬, 코드 uGUI — PvpLobby 의 복제 상태를 매 프레임 그린다).
    //   방식 = 협동(캠페인 챕터 1~5 · 오픈 미션) + PVP 4가지. 통신 칸 = 닉네임 · 다른 분대(IP:포트)에 참가 (옛 메인 메뉴의 기능).
    //   걸어 다니는 전진 기지(씬에 GameFlow 가 있으면): 평소엔 왼쪽 위 작은 상태 표시만, 로비 메뉴는 Tab 이나 시설(작전 지시·분대 게시판·출격 콘솔, LobbyStation)로 연다
    //   — 열린 동안 커서가 풀리고 게임 입력이 막힌다(PauseMenu.BlocksInput), Tab·Esc·닫기로 닫는다. 기지가 없는 옛 로비 씬이면 메뉴가 늘 열려 있다.
    //   로비 메뉴: 왼쪽 판 "작전 지시": 방식(호스트만 ◀ ▶)·맵(데스매치는 호스트가 ◀ ▶ — 맵 3개 + 랜덤)·규칙·봇 참가(데스매치, 호스트만 바꿈)·맵 미리보기·지난 경기
    //   오른쪽 판 "분대": 참가자 2묶음 × 4줄 (팀전 = 알파 / 브라보, 개인전 = 슬롯 앞 절반 / 뒤 절반) — 팀 색·이름·준비·팀 변경
    //   아래: 준비(참가자) 또는 출격(호스트, 모두 준비하면) · 나가기 / 시작 카운트다운 (기지에서는 화면 위쪽에 숫자만 — 계속 걸어 다닐 수 있다)
    public class PvpLobbyUI : MonoBehaviour
    {
        public static PvpLobbyUI I { get; private set; }
        // 로비 메뉴가 열려 있다 (전진 기지: 게임 입력 차단·커서 풀림)
        public static bool PanelOpen { get; private set; }
        static int _closedFrame = -10;
        // 메뉴가 열려 있거나 막 닫힌 프레임 (닫기 클릭·Tab 이 사격·다른 입력으로 이어지지 않게)
        public static bool BlocksInput => PanelOpen || Time.frameCount - _closedFrame <= 1;
        // Esc 로 메뉴를 닫은 그 프레임엔 ESC 메뉴가 열리지 않게
        public static bool BlocksEscape => PanelOpen || Time.frameCount == _closedFrame;

        [Tooltip("방식별 맵 미리보기 (PvpMatch.ModeGames 순서 — 빌더가 미니맵을 넣는다)")]
        public Texture2D[] previews = new Texture2D[0];
        [Tooltip("데스매치 맵 미리보기 (PvpMatch.MapScenes 순서)")]
        public Texture2D[] mapPreviews = new Texture2D[0];
        [Tooltip("들판 맵 미리보기 (오픈 미션 — PvpMatch.FieldNames 순서, 오픈 미션 미니맵)")]
        public Texture2D[] fieldPreviews = new Texture2D[0];

        const int Columns = 2;
        const int RowsPerColumn = Net.MaxSlots / Columns;
        const float LeftX = -722f, RightX = 722f, PanelW = 432f, RowW = 410f, RowH = 54f, RowStep = 60f;
        const float RowTop = 296f, GroupGap = 22f;

        static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);
        static readonly Color PanelBg = new Color(0.04f, 0.05f, 0.04f, 0.74f);
        static readonly Color HeaderBg = new Color(0.12f, 0.13f, 0.09f, 0.92f);
        static readonly Color RowColor = new Color(0.09f, 0.1f, 0.09f, 0.85f);
        static readonly Color RowMine = new Color(0.2f, 0.21f, 0.13f, 0.92f);
        static readonly Color RowEmpty = new Color(0.06f, 0.065f, 0.06f, 0.6f);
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
        GameObject _countdownRoot, _panel, _hudRoot;
        Image _countdownDim;
        Text _hudMode, _hudReady, _hudHint, _countdownTitle, _hudTitle, _notice, _commsStatus, _chapterList;
        InputField _nameField, _addressField, _portField;
        Button _joinButton;
        Text _leaveText;
        float _noticeUntil;
        Button _close;
        int _lastTick = -1;
        // 걸어 다니는 기지 (씬에 GameFlow 가 있음): 메뉴는 열고 닫는다. 아니면 옛 로비처럼 늘 열림
        bool _walkable;

        void Awake() => I = this;

        void OnDestroy()
        {
            if (I == this) I = null;
            PanelOpen = false;
        }

        void Start()
        {
            _walkable = FindAnyObjectByType<GameFlow>() != null;
            UIKit.EnsureEventSystem();
            Build();
            if (_walkable) SetPanel(false);
            else
            {
                PlayerController.LockCursor(false);
                _panel.SetActive(true);
            }
            // 기지로 돌아온 이유 (끊김·나가기·참가 실패)
            if (!string.IsNullOrEmpty(NetSession.LastMessage))
            {
                Notice(NetSession.LastMessage);
                NetSession.LastMessage = null;
            }
        }

        public void Open() => SetPanel(true);

        // 통신 장비: 메뉴를 열고 참가 주소 칸에 커서
        public void OpenComms()
        {
            SetPanel(true);
            if (_addressField != null && EventSystem.current != null)
            {
                EventSystem.current.SetSelectedGameObject(_addressField.gameObject);
                _addressField.ActivateInputField();
            }
        }

        // 화면 위쪽 알림 (끊김 사유·참가 실패 등 — 기지로 돌아왔을 때)
        void Notice(string message, float seconds = 8f)
        {
            if (_notice == null || string.IsNullOrEmpty(message)) return;
            _notice.text = message;
            _noticeUntil = Time.unscaledTime + seconds;
        }
        public void Close() => SetPanel(false);

        void SetPanel(bool open)
        {
            if (_panel == null) return;
            if (!_walkable) open = true;
            bool was = PanelOpen;
            PanelOpen = open && _walkable;
            _panel.SetActive(open);
            if (!_walkable) return;
            if (was && !open) _closedFrame = Time.frameCount;
            if (HUD.I != null) HUD.I.SetVisible(!open);
            if (open) PlayerController.LockCursor(false);
            else if (Survivor.Local != null) PlayerController.LockCursor(true);
        }

        static Text Shadowed(Text t)
        {
            t.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.85f);
            return t;
        }

        // 판 머리: 진한 띠 + 한국어 제목 + 영문 시설 이름 (전진 기지 시설 = 로비 기능)
        static void PanelHeader(Transform root, float x, float y, string title, string station)
        {
            UIKit.Panel(root, new Vector2(x, y), new Vector2(PanelW, 46f), HeaderBg, "Header").raycastTarget = false;
            UIKit.Panel(root, new Vector2(x - PanelW * 0.5f + 3f, y), new Vector2(6f, 46f), UIKit.AccentColor, "HeaderMark").raycastTarget = false;
            UIKit.Label(root, title, new Vector2(x - 10f, y), new Vector2(PanelW - 60f, 40f), 25, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
            UIKit.Label(root, station, new Vector2(x + 10f, y), new Vector2(PanelW - 40f, 40f), 15, UIKit.Title, UIKit.AccentColor, TextAnchor.MiddleRight);
        }

        void Build()
        {
            Canvas canvas = UIKit.CreateCanvas(transform, "LobbyCanvas", 10);
            Transform canvasRoot = canvas.transform;
            // 로비 메뉴 (전진 기지에서는 열고 닫는다) — 화면 전체 크기라 자식 좌표는 그대로 화면 가운데 기준
            var panelRt = UIKit.Rect(canvasRoot, "LobbyMenu", Vector2.zero, Vector2.zero);
            panelRt.anchorMin = Vector2.zero;
            panelRt.anchorMax = Vector2.one;
            _panel = panelRt.gameObject;
            Transform root = panelRt;
            if (_walkable) UIKit.FullScreen(root, new Color(0f, 0f, 0f, 0.38f)).raycastTarget = true; // 뒤의 기지를 어둡게 + 클릭이 게임으로 새지 않게
            // 위·아래 띠 (가운데는 기지 무대가 보인다)
            UIKit.Panel(root, new Vector2(0f, 492f), new Vector2(4000f, 112f), new Color(0f, 0f, 0f, 0.55f)).raycastTarget = false;
            UIKit.Panel(root, new Vector2(0f, 436f), new Vector2(4000f, 2f), new Color(1f, 0.82f, 0.45f, 0.35f)).raycastTarget = false;
            UIKit.Panel(root, new Vector2(0f, -498f), new Vector2(4000f, 110f), new Color(0f, 0f, 0f, 0.55f)).raycastTarget = false;

            Shadowed(UIKit.Label(root, "전진 기지", new Vector2(-660f, 502f), new Vector2(560f, 70f), 54, UIKit.Bold, Color.white, TextAnchor.MiddleLeft));
            UIKit.Label(root, "FORWARD OPERATING BASE · 협동 · PVP", new Vector2(-660f, 458f), new Vector2(560f, 26f), 17, UIKit.Title, UIKit.AccentColor, TextAnchor.MiddleLeft);
            _subtitle = UIKit.Label(root, "", new Vector2(560f, 488f), new Vector2(760f, 36f), 20, UIKit.Title, Dim, TextAnchor.MiddleRight);

            // ---- 왼쪽: 작전 지시 (방식·맵·규칙·봇·미리보기·지난 경기) ----
            UIKit.Panel(root, new Vector2(LeftX, -6f), new Vector2(PanelW, 816f), PanelBg).raycastTarget = false;
            PanelHeader(root, LeftX, 379f, "작전 지시", "ORDERS");
            _prev = UIKit.Button(root, "◀", new Vector2(LeftX - 180f, 320f), new Vector2(52f, 50f), () => ChangeMode(-1));
            _next = UIKit.Button(root, "▶", new Vector2(LeftX + 180f, 320f), new Vector2(52f, 50f), () => ChangeMode(1));
            _mode = UIKit.Label(root, "", new Vector2(LeftX, 320f), new Vector2(300f, 52f), 31, UIKit.Bold, Color.white);
            // 맵 (데스매치: 호스트 = ◀ ▶ — 맵 3개 + 랜덤)
            _mapPrev = UIKit.Button(root, "◀", new Vector2(LeftX - 180f, 266f), new Vector2(52f, 42f), () => ChangeMap(-1));
            _mapNext = UIKit.Button(root, "▶", new Vector2(LeftX + 180f, 266f), new Vector2(52f, 42f), () => ChangeMap(1));
            _map = UIKit.Label(root, "", new Vector2(LeftX, 266f), new Vector2(300f, 40f), 22, UIKit.Bold, new Color(0.75f, 0.88f, 1f));
            _rules = UIKit.Label(root, "", new Vector2(LeftX, 196f), new Vector2(PanelW - 30f, 92f), 16, UIKit.Regular, new Color(1f, 1f, 1f, 0.7f));
            _rules.horizontalOverflow = HorizontalWrapMode.Wrap;
            // 봇 참가 (데스매치): 호스트 = 버튼, 참가자 = 글자
            _botsButton = UIKit.Button(root, "", new Vector2(LeftX, 124f), new Vector2(PanelW - 40f, 44f), ToggleBots, 19);
            _botsButtonText = UIKit.ButtonText(_botsButton);
            _botsLabel = UIKit.Label(root, "", new Vector2(LeftX, 124f), new Vector2(PanelW - 30f, 40f), 19, UIKit.Title, Color.white);
            UIKit.Panel(root, new Vector2(LeftX, -36f), new Vector2(262f, 262f), new Color(0f, 0f, 0f, 0.55f), "PreviewFrame").raycastTarget = false;
            var pv = UIKit.Rect(root, "Preview", new Vector2(LeftX, -36f), new Vector2(250f, 250f)).gameObject.AddComponent<RawImage>();
            pv.raycastTarget = false;
            _preview = pv;
            _previewCaption = Shadowed(UIKit.Label(root, "", new Vector2(LeftX, -176f), new Vector2(PanelW - 30f, 26f), 17, UIKit.Title, Color.white));
            // 캠페인: 미리보기 대신 챕터 목록 (고른 챕터 = 금색)
            _chapterList = UIKit.Label(root, "", new Vector2(LeftX, -36f), new Vector2(PanelW - 40f, 250f), 19, UIKit.Title, Color.white);
            _chapterList.supportRichText = true;
            _chapterList.lineSpacing = 1.25f;
            // 지난 경기
            UIKit.Panel(root, new Vector2(LeftX, -208f), new Vector2(PanelW - 24f, 2f), new Color(1f, 1f, 1f, 0.12f)).raycastTarget = false;
            UIKit.Label(root, "지난 경기", new Vector2(LeftX, -226f), new Vector2(PanelW - 36f, 26f), 18, UIKit.Bold, UIKit.AccentColor, TextAnchor.MiddleLeft);
            _result = UIKit.Label(root, "", new Vector2(LeftX, -320f), new Vector2(PanelW - 36f, 164f), 14, UIKit.Regular, new Color(1f, 1f, 1f, 0.8f), TextAnchor.UpperLeft);
            _result.horizontalOverflow = HorizontalWrapMode.Wrap;
            _result.lineSpacing = 0.92f;

            // ---- 오른쪽: 분대 (참가자 2묶음 × 4줄) ----
            UIKit.Panel(root, new Vector2(RightX, 56f), new Vector2(PanelW, 692f), PanelBg).raycastTarget = false;
            PanelHeader(root, RightX, 379f, "분대", "OPERATORS");
            _players = UIKit.Label(root, "", new Vector2(RightX, 340f), new Vector2(PanelW - 30f, 26f), 16, UIKit.Title, Dim, TextAnchor.MiddleLeft);
            for (int c = 0; c < Columns; c++)
            {
                float top = GroupTop(c);
                _columnHeaders[c] = UIKit.Label(root, "", new Vector2(RightX, top + 2f), new Vector2(RowW, 26f), 18, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
                for (int r = 0; r < RowsPerColumn; r++)
                {
                    float y = top - 34f - r * RowStep;
                    var row = new Row();
                    row.bg = UIKit.Panel(root, new Vector2(RightX, y), new Vector2(RowW, RowH), RowColor, $"Row{c}_{r}");
                    row.bg.raycastTarget = false;
                    Transform t = row.bg.transform;
                    row.strip = UIKit.Panel(t, new Vector2(-RowW * 0.5f + 4f, 0f), new Vector2(8f, RowH), Color.gray, "Team");
                    row.strip.raycastTarget = false;
                    row.name = UIKit.Label(t, "", new Vector2(-68f, 9f), new Vector2(250f, 30f), 20, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
                    row.sub = UIKit.Label(t, "", new Vector2(-68f, -15f), new Vector2(250f, 22f), 14, UIKit.Regular, Dim, TextAnchor.MiddleLeft);
                    row.status = UIKit.Label(t, "", new Vector2(80f, 0f), new Vector2(100f, 30f), 16, UIKit.Title, Dim);
                    Row captured = row;
                    row.teamButton = UIKit.Button(t, "팀 변경", new Vector2(164f, 0f), new Vector2(72f, 38f), () => ChangeTeam(captured.slot), 15);
                    _rows[c * RowsPerColumn + r] = row;
                }
            }

            // ---- 통신 (닉네임 · 다른 분대에 참가) — 옛 메인 메뉴 기능, 전진 기지에서만 ----
            if (_walkable)
            {
                UIKit.Panel(root, new Vector2(RightX, -366f), new Vector2(PanelW, 136f), PanelBg).raycastTarget = false;
                UIKit.Label(root, "통신", new Vector2(RightX - 10f, -314f), new Vector2(PanelW - 40f, 26f), 19, UIKit.Bold, UIKit.AccentColor, TextAnchor.MiddleLeft);
                UIKit.Label(root, "COMMS · 닉네임 · 다른 분대에 참가", new Vector2(RightX + 10f, -314f), new Vector2(PanelW - 40f, 26f), 13, UIKit.Title, Dim, TextAnchor.MiddleRight);
                UIKit.Label(root, "닉네임", new Vector2(RightX - 168f, -348f), new Vector2(80f, 30f), 16, UIKit.Title, Dim, TextAnchor.MiddleLeft);
                _nameField = Field(root, new Vector2(RightX - 10f, -348f), new Vector2(230f, 34f), NetSession.LocalName);
                UIKit.Button(root, "변경", new Vector2(RightX + 158f, -348f), new Vector2(90f, 34f), Rename, 16);
                UIKit.Label(root, "주소", new Vector2(RightX - 168f, -390f), new Vector2(80f, 30f), 16, UIKit.Title, Dim, TextAnchor.MiddleLeft);
                _addressField = Field(root, new Vector2(RightX - 46f, -390f), new Vector2(158f, 34f), PlayerPrefs.GetString("l4d.addr", "127.0.0.1"));
                _portField = Field(root, new Vector2(RightX + 76f, -390f), new Vector2(66f, 34f), PlayerPrefs.GetInt("l4d.port", Net.DefaultPort).ToString());
                _joinButton = UIKit.Button(root, "참가", new Vector2(RightX + 158f, -390f), new Vector2(90f, 34f), JoinOther, 16);
                _commsStatus = UIKit.Label(root, "", new Vector2(RightX, -422f), new Vector2(PanelW - 30f, 22f), 13, UIKit.Regular, Dim);
            }
            _notice = Shadowed(UIKit.Label(canvasRoot, "", new Vector2(0f, 318f), new Vector2(1200f, 36f), 22, UIKit.Title, new Color(1f, 0.85f, 0.55f)));

            // ---- 아래 버튼 ----
            _main = UIKit.Button(root, "준비", new Vector2(-40f, -496f), new Vector2(420f, 66f), MainButton, 28);
            _mainText = UIKit.ButtonText(_main);
            _leave = UIKit.Button(root, "나가기", new Vector2(300f, -496f), new Vector2(200f, 66f), Leave, 24);
            _leaveText = UIKit.ButtonText(_leave);
            _hint = Shadowed(UIKit.Label(root, "", new Vector2(0f, -420f), new Vector2(900f, 34f), 19, UIKit.Title, new Color(1f, 1f, 1f, 0.85f)));
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            if (_walkable)
            {
                _close = UIKit.Button(root, "닫기 (Tab)", new Vector2(-380f, -496f), new Vector2(220f, 66f), Close, 24);
                UIKit.Label(root, "Tab · Esc = 닫기 · 기지를 걸어 다니며 시설(E)에서도 열 수 있습니다", new Vector2(0f, -385f), new Vector2(1000f, 26f), 16, UIKit.Title, Dim);
            }
            _wait = Shadowed(UIKit.Label(canvasRoot, "로비 정보를 받는 중...", new Vector2(0f, 0f), new Vector2(900f, 60f), 34, UIKit.Title, Color.white));

            // ---- 기지 상태 (왼쪽 위, 메뉴가 닫혀 있을 때) ----
            var hud = UIKit.Rect(canvasRoot, "BaseStatus", new Vector2(-735f, 405f), new Vector2(440f, 150f));
            _hudRoot = hud.gameObject;
            UIKit.Panel(hud, Vector2.zero, new Vector2(440f, 150f), new Color(0.03f, 0.04f, 0.03f, 0.62f)).raycastTarget = false;
            UIKit.Panel(hud, new Vector2(-217f, 0f), new Vector2(6f, 150f), UIKit.AccentColor).raycastTarget = false;
            _hudTitle = UIKit.Label(hud, "전진 기지", new Vector2(4f, 52f), new Vector2(400f, 34f), 24, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
            _hudMode = UIKit.Label(hud, "", new Vector2(4f, 20f), new Vector2(400f, 26f), 18, UIKit.Title, new Color(0.75f, 0.88f, 1f), TextAnchor.MiddleLeft);
            _hudReady = UIKit.Label(hud, "", new Vector2(4f, -10f), new Vector2(400f, 26f), 18, UIKit.Title, Color.white, TextAnchor.MiddleLeft);
            _hudHint = UIKit.Label(hud, "", new Vector2(4f, -46f), new Vector2(400f, 44f), 15, UIKit.Regular, new Color(1f, 1f, 1f, 0.7f), TextAnchor.MiddleLeft);
            _hudHint.horizontalOverflow = HorizontalWrapMode.Wrap;
            _hudRoot.SetActive(_walkable);

            // ---- 카운트다운 (기지가 보이게 옅게 — 카메라가 다가가고 헬기 로터가 돈다) ----
            _countdownDim = UIKit.FullScreen(canvasRoot, new Color(0f, 0f, 0f, _walkable ? 0f : 0.32f));
            _countdownRoot = _countdownDim.gameObject;
            _countdownRoot.name = "Countdown";
            _countdownRoot.GetComponent<Image>().raycastTarget = false;
            _countdownTitle = Shadowed(UIKit.Label(_countdownRoot.transform, "출격 준비", new Vector2(0f, 200f), new Vector2(1200f, 50f), 30, UIKit.Bold, Color.white));
            _countdownSub = Shadowed(UIKit.Label(_countdownRoot.transform, "", new Vector2(0f, 152f), new Vector2(1200f, 50f), 26, UIKit.Title, UIKit.AccentColor));
            _countdown = Shadowed(UIKit.Label(_countdownRoot.transform, "", new Vector2(0f, 40f), new Vector2(400f, 160f), 140, UIKit.Bold, Color.white));
            _countdownRoot.SetActive(false);
        }

        // 묶음 머리 높이 (위 = 0번 묶음, 아래 = 1번 묶음)
        static float GroupTop(int c) => RowTop - c * (34f + RowsPerColumn * RowStep + GroupGap);

        // ---------------- Buttons ----------------

        void ChangeMode(int delta)
        {
            PvpLobby l = PvpLobby.I;
            if (l != null && l.IsHost) l.SetMode(PvpMatch.NextMode(l.Mode, delta));
        }

        void ChangeMap(int delta)
        {
            PvpLobby l = PvpLobby.I;
            if (l != null && l.IsHost) l.SetMap(l.Choice + delta);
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

        void Rename()
        {
            if (_nameField == null) return;
            string nick = NetSession.CleanName(_nameField.text);
            if (string.IsNullOrEmpty(nick)) return;
            if (PvpLobby.I != null) PvpLobby.I.Rename(nick);
            else NetSession.SetLocalName(nick);
            _nameField.text = nick;
            Notice($"닉네임을 '{nick}' 으로 바꿨습니다", 3f);
        }

        void JoinOther()
        {
            if (_addressField == null || NetSession.I == null) return;
            string address = _addressField.text.Trim();
            if (string.IsNullOrEmpty(address)) return;
            if (!ushort.TryParse(_portField.text.Trim(), out ushort port)) port = Net.DefaultPort;
            PlayerPrefs.SetString("l4d.addr", address);
            PlayerPrefs.SetInt("l4d.port", port);
            PlayerPrefs.Save();
            if (_nameField != null) NetSession.SetLocalName(_nameField.text);
            SetPanel(false);
            NetSession.I.Join(address, port);
        }

        // 입력 칸 (옛 메인 메뉴와 같은 모양)
        static InputField Field(Transform parent, Vector2 pos, Vector2 size, string value)
        {
            Image bg = UIKit.Panel(parent, pos, size, new Color(0.12f, 0.13f, 0.15f, 1f), "Field");
            var field = bg.gameObject.AddComponent<InputField>();
            Text t = UIKit.Label(bg.transform, "", Vector2.zero, size - new Vector2(16f, 0f), Mathf.RoundToInt(size.y * 0.5f), UIKit.Regular, Color.white, TextAnchor.MiddleLeft);
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.supportRichText = false;
            field.textComponent = t;
            field.targetGraphic = bg;
            field.text = value;
            return field;
        }

        void Leave()
        {
            PvpLobby l = PvpLobby.I;
            if (NetSession.I != null) NetSession.I.Leave(l != null && l.IsHost ? "기지를 다시 열었습니다 (접속한 사람들은 각자 기지로)" : "내 기지로 돌아왔습니다");
        }

        // ---------------- Draw ----------------

        void Update()
        {
            if (_main == null) return;
            if (!_walkable && Cursor.lockState != CursorLockMode.None) PlayerController.LockCursor(false);
            if (_walkable) UpdateToggle();
            PvpLobby l = PvpLobby.I;
            NetworkManager m = NetworkManager.Singleton;
            bool ready = l != null && (l.IsSpawned || m == null || !m.IsListening) && l.HumanCount > 0;
            string connecting = NetSession.ConnectingTo;
            _wait.text = connecting != null ? $"다른 분대에 접속 중... {connecting}" : "로비 정보를 받는 중...";
            _wait.gameObject.SetActive(!ready || connecting != null);
            if (connecting != null && _hudRoot != null) _hudRoot.SetActive(false); // 다른 분대로 옮기는 중 (내 기지 정보는 숨김)
            if (_notice != null) _notice.gameObject.SetActive(Time.unscaledTime < _noticeUntil);
            if (ready && _walkable) UpdateBaseStatus(l);
            if (!ready)
            {
                _main.interactable = false;
                return;
            }

            int mode = l.Mode;
            int me = l.LocalSlot;
            bool host = l.IsHost;
            int capacity = l.Capacity;
            int slots = l.Slots; // 이 방식에서 경기에 나가는 자리 (협동 4)
            string port = m != null && m.NetworkConfig.NetworkTransport is Unity.Netcode.Transports.UTP.UnityTransport t ? t.ConnectionData.Port.ToString() : Net.DefaultPort.ToString();
            int hs = Mathf.Clamp(l.State.hostSlot, 0, Net.MaxSlots - 1);
            _subtitle.text = $"호스트 {l.NickOf(hs)} · 포트 {port}/UDP · 최대 {capacity}명 · F10 = 나가기";

            _mode.text = PvpMatch.ModeNames[mode];
            _prev.gameObject.SetActive(host);
            _next.gameObject.SetActive(host);
            _prev.interactable = _next.interactable = !l.Counting;
            // 고르기: 데스매치·오픈 미션 = 맵(랜덤이면 미리보기를 돌려 보여 줌), 캠페인 = 챕터, 모닥불 = 고정
            bool choose = l.HasChoice, maps = l.HasMapChoice;
            int choice = l.Choice;
            int mapCount = PvpMatch.MapCountOf(mode);
            bool random = maps && choice >= mapCount;
            _mapPrev.gameObject.SetActive(host && choose);
            _mapNext.gameObject.SetActive(host && choose);
            _mapPrev.interactable = _mapNext.interactable = !l.Counting;
            _map.text = choose ? (maps ? $"맵: {PvpMatch.ChoiceLabel(mode, choice)}" : PvpMatch.ChoiceLabel(mode, choice)) : PvpMatch.ModeMaps[mode];
            string desc = choose ? "\n" + PvpMatch.ChoiceDesc(mode, choice) : "";
            _rules.text = (choose ? $"{PvpMatch.ModeMaps[mode]} · " : "") + PvpMatch.ModeRules[mode] + desc;
            Texture2D tex;
            if (!maps) tex = mode < previews.Length ? previews[mode] : null;
            else
            {
                int shown = random ? (l.ResolvedMap >= 0 ? l.ResolvedMap : (int)(Time.unscaledTime / 0.9f) % mapCount) : choice;
                Texture2D[] list = PvpMatch.ModeIsField(mode) ? fieldPreviews : mapPreviews;
                tex = shown < list.Length ? list[shown] : null;
            }
            bool campaign = mode == PvpMatch.CampaignMode;
            _chapterList.gameObject.SetActive(campaign);
            if (campaign)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < GameScenes.ChapterCount; i++)
                    sb.Append(i == choice ? $"<color=#FFD173>▶ {GameScenes.ChapterTitle(i)}</color>" : $"<color=#FFFFFF88>   {GameScenes.ChapterTitle(i)}</color>").AppendLine();
                _chapterList.text = sb.ToString();
                tex = null;
            }
            _preview.texture = tex;
            _preview.enabled = tex != null;
            _preview.color = random && l.ResolvedMap < 0 ? new Color(1f, 1f, 1f, 0.55f) : Color.white;
            _previewCaption.text = random ? (l.ResolvedMap >= 0 ? $"랜덤 → {PvpMatch.MapNameOf(mode, l.ResolvedMap)}" : "랜덤 ?") : "";

            // 봇 참가
            string botsText = l.BotOption ? "봇 참가: 켬 · 빈자리를 봇이 채움" : "봇 참가: 끔 · 사람끼리만";
            _botsButton.gameObject.SetActive(host && l.HasBotOption);
            _botsButtonText.text = botsText;
            _botsButton.interactable = !l.Counting;
            _botsLabel.gameObject.SetActive(!host || !l.HasBotOption);
            _botsLabel.text = l.HasBotOption ? botsText : l.IsCoop ? $"협동 · 최대 {slots}명 · 빈자리는 봇이 채웁니다" : "빈자리는 봇이 채웁니다";
            _botsLabel.color = l.HasBotOption ? Color.white : Dim;

            // 참가자 2열: 팀전 = 알파 / 브라보, 아니면 앞 절반 / 뒤 절반
            bool teams = l.TeamMode;
            int shownSlots = slots;
            for (int slot = slots; slot < capacity; slot++)
                if (l.Human(slot)) shownSlots = slot + 1;
            _columnSlots[0].Clear();
            _columnSlots[1].Clear();
            for (int slot = 0; slot < shownSlots; slot++)
            {
                int col = teams ? l.TeamOf(slot) : (slot < (shownSlots + 1) / 2 ? 0 : 1);
                _columnSlots[col].Add(slot);
            }
            int playing = 0, bots = 0;
            for (int slot = 0; slot < slots; slot++)
                if (l.Plays(slot))
                {
                    playing++;
                    if (!l.Human(slot)) bots++;
                }
            _players.text = $"참가자 · 사람 {l.HumanCount}/{(l.IsCoop ? slots : capacity)}" + (l.BotsFill ? $" (봇 {bots})" : $" · 경기 인원 {playing}");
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
                _mainText.text = l.Counting ? "시작 취소" : waiting > 0 ? $"준비 대기 ({l.ReadyCount}/{l.HumanCount})" : block != null ? "인원 부족" : "출격";
                _main.interactable = l.Counting || (waiting == 0 && block == null);
                _hint.text = block ?? (l.HumanCount <= 1 ? $"혼자면 봇 {slots - 1}명과 출격합니다 · 다른 PC 는 통신 장비에서 이 PC 주소로 참가"
                    : waiting > 0 ? "모든 참가자가 준비하면 시작할 수 있습니다" : "모두 준비됐습니다");
            }
            else
            {
                bool r = me >= 0 && l.Ready(me);
                _mainText.text = r ? "준비 취소" : "준비";
                _main.interactable = me >= 0 && !l.Counting;
                _hint.text = block ?? (r ? "호스트가 경기를 시작하기를 기다리는 중" : "준비를 누르면 호스트가 경기를 시작할 수 있습니다");
            }

            // 나가기: 호스트 = 내 기지를 닫고 다시 열기(모두 나감), 참가자 = 내 기지로
            if (_leaveText != null && _walkable) _leaveText.text = host ? "기지 다시 열기" : "내 기지로";
            if (_joinButton != null)
            {
                _joinButton.interactable = !l.Counting;
                _commsStatus.text = host ? $"내 기지 포트 {port}/UDP · 다른 PC 는 이 PC 의 주소:{port} 로 참가" : $"{l.NickOf(hs)} 님의 기지에 참가 중 · 다른 분대로 옮기려면 주소를 넣고 참가";
            }

            // 카운트다운
            _countdownRoot.SetActive(l.Counting);
            if (l.Counting && _walkable && _countdown.rectTransform.anchoredPosition.y < 200f)
            {
                // 걸어 다니는 기지: 화면을 가리지 않게 위쪽에 (준비 중인 다른 사람도 계속 움직인다)
                _countdown.rectTransform.anchoredPosition = new Vector2(0f, 290f);
                _countdown.fontSize = 96;
                _countdownSub.rectTransform.anchoredPosition = new Vector2(0f, 360f);
                _countdownTitle.rectTransform.anchoredPosition = new Vector2(0f, 400f);
            }
            if (l.Counting)
            {
                float left = l.CountdownLeft;
                int sec = Mathf.CeilToInt(left);
                _countdown.text = sec > 0 ? sec.ToString() : "!";
                string where = l.HasMapChoice && l.ResolvedMap >= 0
                    ? PvpMatch.MapNameOf(mode, l.ResolvedMap) + (l.MapChoice >= PvpMatch.MapCountOf(mode) ? " (랜덤)" : "")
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

        // Tab = 열기/닫기, Esc = 닫기 (ESC 메뉴가 열려 있으면 건드리지 않음)
        void UpdateToggle()
        {
            GameInput input = GameInput.I;
            if (PauseMenu.IsOpen || SettingsPanel.BlocksEscape || FrontEndMenu.Active) return;
            if (Typing) return;
            if (input.Pressed(input.LobbyMenu)) SetPanel(!PanelOpen);
            else if (PanelOpen && input.Pressed(input.Pause)) SetPanel(false);
            // 메뉴가 열린 동안 다른 곳(창 전환 등)에서 커서가 잠기면 다시 푼다
            if (PanelOpen && Cursor.lockState != CursorLockMode.None) PlayerController.LockCursor(false);
        }

        // 입력 칸에 글을 쓰는 중 (Tab·Esc 를 메뉴 열고 닫기로 쓰지 않음)
        bool Typing
        {
            get
            {
                GameObject sel = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                InputField f = sel != null ? sel.GetComponent<InputField>() : null;
                return f != null && f.isFocused;
            }
        }

        // 왼쪽 위 기지 상태: 방식·맵 / 준비 인원·내 상태 / 할 일 안내 (메뉴가 열려 있으면 숨김)
        void UpdateBaseStatus(PvpLobby l)
        {
            _hudRoot.SetActive(!PanelOpen && !FrontEndMenu.Active);
            if (PanelOpen || FrontEndMenu.Active) return;
            int mode = l.Mode;
            string map = l.HasChoice ? PvpMatch.ChoiceLabel(mode, l.Choice) : PvpMatch.ModeMaps[mode];
            _hudMode.text = $"{PvpMatch.ModeNames[mode]} · {map}";
            int hostSlot = Mathf.Clamp(l.State.hostSlot, 0, Net.MaxSlots - 1);
            _hudTitle.text = l.IsHost ? "내 전진 기지" : $"{l.NickOf(hostSlot)} 님의 전진 기지";
            int me = l.LocalSlot;
            bool mine = me >= 0 && l.Ready(me);
            string state = l.IsHost ? "호스트" : mine ? "<color=#8CFF8C>준비 완료</color>" : "<color=#FFC080>대기 중</color>";
            _hudReady.supportRichText = true;
            _hudReady.text = $"준비 {l.ReadyCount}/{l.HumanCount} · 사람 {l.HumanCount}/{l.Capacity} · 나: {state}";
            string key = GameInput.KeyName(GameInput.I.LobbyMenu), use = GameInput.KeyName(GameInput.I.Interact);
            string todo = l.IsHost
                ? (l.CanStart ? "모두 준비됐습니다 — 헬기 앞 출격 콘솔에서 출격" : l.StartBlock ?? "참가자들이 준비하기를 기다리는 중")
                : mine ? "호스트가 출격하기를 기다리는 중" : "헬기 앞 출격 콘솔에서 준비";
            _hudHint.text = $"{todo}\n[{key}] 로비 메뉴 · [{use}] 작전 지시·분대 게시판·출격 콘솔·통신 장비";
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
            row.sub.text = teams ? $"{GameRules.TeamNames[team]} 팀" : PvpMatch.ModeIsCoop(mode) ? (l.Plays(slot) ? "협동 분대" : "협동은 4명까지") : mode == 0 ? "역할은 출격하면 공개" : "개인전";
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
