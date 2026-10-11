using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace L4D
{
    // 메인 메뉴 (L4D_Menu 씬, 코드로 만드는 uGUI): 닉네임, 챕터/오픈 미션 선택, 호스트 시작 / 주소로 참가.
    // 호스트는 접속한 플레이어 수만큼 봇 슬롯을 넘겨주며 캠페인을 진행한다 (최대 4명, 빈자리는 봇).
    public class MainMenu : MonoBehaviour
    {
        Font _font, _bold, _title;
        InputField _name, _address, _port;
        SettingsPanel _settings;
        GameObject _menuRoot;
        Text _chapterLabel, _status;
        Button _hostButton, _joinButton, _lobbyButton;
        int _chapter = 1;

        void Start()
        {
            PlayerController.LockCursor(false);
            EnsureEventSystem();
            NetBootstrap.Ensure();
            GameSettings.Apply();
            Build();
        }

        static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
            go.transform.SetParent(null);
        }

        void Build()
        {
            GameDatabase db = GameDatabase.I;
            _font = db != null && db.uiFont != null ? db.uiFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _bold = db != null && db.uiFontBold != null ? db.uiFontBold : _font;
            _title = db != null && db.uiFontTitle != null ? db.uiFontTitle : _bold;

            var canvasGo = new GameObject("MenuCanvas", typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            var scaler = canvasGo.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.matchWidthOrHeight = 0.5f;
            var canvasRoot = (RectTransform)canvasGo.transform;
            // 메뉴 내용은 자식 하나에 모아 설정 화면을 열 때 통째로 숨긴다
            RectTransform root = Rect(canvasRoot, Vector2.zero, Vector2.zero);
            root.name = "Menu";
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;

            Panel(root, new Vector2(0f, 0f), new Vector2(760f, 860f), new Color(0.05f, 0.06f, 0.07f, 0.82f));
            Label(root, "L4DLike", new Vector2(0f, 360f), 96, _bold, Color.white);
            Label(root, "도시 탈출 캠페인 · 오픈 미션 · PVP · 4인 온라인 (빈자리는 봇)", new Vector2(0f, 290f), 28, _title, new Color(1f, 1f, 1f, 0.7f));

            Label(root, "닉네임", new Vector2(-250f, 210f), 26, _title, new Color(1f, 1f, 1f, 0.8f));
            _name = Input(root, new Vector2(80f, 210f), new Vector2(420f, 54f), PlayerPrefs.GetString("l4d.name", NetSession.LocalName));

            // 호스트: 챕터 선택 + 시작
            Label(root, "호스트", new Vector2(0f, 130f), 30, _bold, new Color(1f, 0.85f, 0.5f));
            Button(root, "◀", new Vector2(-280f, 60f), new Vector2(70f, 56f), () => ChangeChapter(-1));
            _chapterLabel = Label(root, "", new Vector2(0f, 60f), 30, _title, Color.white);
            Button(root, "▶", new Vector2(280f, 60f), new Vector2(70f, 56f), () => ChangeChapter(1));
            _hostButton = Button(root, "호스트 시작", new Vector2(-110f, -10f), new Vector2(400f, 64f), Host);
            // PVP 로비: 방식·팀을 고르고 모두 준비하면 함께 시작 (배틀로얄 / 팀·개인 데스매치)
            _lobbyButton = Button(root, "PVP 로비", new Vector2(215f, -10f), new Vector2(220f, 64f), HostLobby);
            ChangeChapter(0);

            // 참가
            Label(root, "참가", new Vector2(0f, -100f), 30, _bold, new Color(0.6f, 0.85f, 1f));
            _address = Input(root, new Vector2(-70f, -170f), new Vector2(380f, 54f), PlayerPrefs.GetString("l4d.addr", "127.0.0.1"));
            _port = Input(root, new Vector2(210f, -170f), new Vector2(150f, 54f), PlayerPrefs.GetInt("l4d.port", Net.DefaultPort).ToString());
            _joinButton = Button(root, "참가", new Vector2(0f, -240f), new Vector2(420f, 64f), Join);

            _status = Label(root, "", new Vector2(0f, -320f), 24, _font, new Color(1f, 0.8f, 0.6f));
            Label(root, "다른 PC에서 접속하려면 호스트가 UDP 포트(기본 7777)를 열어야 합니다 · 게임 중 Esc = 메뉴",
                new Vector2(0f, -380f), 20, _font, new Color(1f, 1f, 1f, 0.45f));
            Button(root, "설정", new Vector2(-110f, -470f), new Vector2(200f, 50f), OpenSettings);
            Button(root, "종료", new Vector2(110f, -470f), new Vector2(200f, 50f), Application.Quit);
            _menuRoot = root.gameObject;
            _settings = SettingsPanel.Create(canvasRoot, CloseSettings);
            _settings.gameObject.SetActive(false);
        }

        void OpenSettings()
        {
            _menuRoot.SetActive(false);
            _settings.Open();
        }

        void CloseSettings() => _menuRoot.SetActive(true);

        void ChangeChapter(int delta)
        {
            _chapter = Mathf.Clamp(_chapter + delta, 1, GameScenes.Count);
            _chapterLabel.text = GameScenes.Titles[_chapter - 1];
        }

        void SaveName()
        {
            string nick = string.IsNullOrWhiteSpace(_name.text) ? "생존자" : _name.text.Trim();
            NetSession.LocalName = nick;
            PlayerPrefs.SetString("l4d.name", nick);
        }

        void Host()
        {
            SaveName();
            ushort port = ParsePort();
            NetSession.LastMessage = null;
            if (NetSession.I == null || !NetSession.I.StartHost(GameScenes.Choose(_chapter), port))
                _status.text = NetSession.LastMessage ?? "호스트를 시작하지 못했습니다";
        }

        void HostLobby()
        {
            SaveName();
            ushort port = ParsePort();
            NetSession.LastMessage = null;
            if (NetSession.I == null || !NetSession.I.StartHost(PvpMatch.LobbyScene, port, Net.MaxSlots))
                _status.text = NetSession.LastMessage ?? "로비를 열지 못했습니다";
        }

        void Join()
        {
            SaveName();
            string address = string.IsNullOrWhiteSpace(_address.text) ? "127.0.0.1" : _address.text.Trim();
            ushort port = ParsePort();
            PlayerPrefs.SetString("l4d.addr", address);
            PlayerPrefs.SetInt("l4d.port", port);
            if (NetSession.I == null || !NetSession.I.StartClient(address, port))
                _status.text = NetSession.LastMessage ?? "접속하지 못했습니다";
        }

        ushort ParsePort() => ushort.TryParse(_port != null ? _port.text : "", out ushort p) ? p : Net.DefaultPort;

        void Update()
        {
            NetworkManager m = NetworkManager.Singleton;
            bool busy = m != null && m.IsListening;
            if (_hostButton != null) _hostButton.interactable = !busy;
            if (_joinButton != null) _joinButton.interactable = !busy;
            if (_lobbyButton != null) _lobbyButton.interactable = !busy;
            if (_status == null) return;
            if (busy && !m.IsServer) _status.text = m.IsConnectedClient ? "접속됨 · 게임을 불러오는 중..." : "접속 중...";
            else if (busy) _status.text = "호스트 시작 · 챕터를 불러오는 중...";
            else if (!string.IsNullOrEmpty(NetSession.LastMessage)) _status.text = NetSession.LastMessage;
        }

        // ---------------- UI helpers ----------------

        static RectTransform Rect(Transform parent, Vector2 pos, Vector2 size)
        {
            var go = new GameObject("UI", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return rt;
        }

        static Image Panel(Transform parent, Vector2 pos, Vector2 size, Color color)
        {
            var img = Rect(parent, pos, size).gameObject.AddComponent<Image>();
            img.color = color;
            return img;
        }

        Text Label(Transform parent, string text, Vector2 pos, int size, Font font, Color color)
        {
            var t = Rect(parent, pos, new Vector2(1400f, size * 1.6f)).gameObject.AddComponent<Text>();
            t.font = font;
            t.fontSize = size;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = color;
            t.text = text;
            t.raycastTarget = false;
            t.horizontalOverflow = HorizontalWrapMode.Overflow;
            return t;
        }

        Button Button(Transform parent, string text, Vector2 pos, Vector2 size, UnityEngine.Events.UnityAction onClick)
        {
            Image bg = Panel(parent, pos, size, new Color(0.22f, 0.25f, 0.28f, 0.95f));
            var b = bg.gameObject.AddComponent<Button>();
            ColorBlock c = b.colors;
            c.highlightedColor = new Color(1.3f, 1.3f, 1.3f);
            c.pressedColor = new Color(0.8f, 0.8f, 0.8f);
            c.disabledColor = new Color(0.5f, 0.5f, 0.5f, 0.6f);
            b.colors = c;
            b.onClick.AddListener(onClick);
            Text t = Label(bg.transform, text, Vector2.zero, Mathf.RoundToInt(size.y * 0.48f), _title, Color.white);
            t.rectTransform.sizeDelta = size;
            return b;
        }

        InputField Input(Transform parent, Vector2 pos, Vector2 size, string value)
        {
            Image bg = Panel(parent, pos, size, new Color(0.12f, 0.13f, 0.15f, 1f));
            var field = bg.gameObject.AddComponent<InputField>();
            Text t = Label(bg.transform, "", Vector2.zero, Mathf.RoundToInt(size.y * 0.5f), _font, Color.white);
            t.rectTransform.sizeDelta = size - new Vector2(24f, 0f);
            t.alignment = TextAnchor.MiddleLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.supportRichText = false;
            field.textComponent = t;
            field.targetGraphic = bg;
            field.text = value;
            return field;
        }
    }
}
