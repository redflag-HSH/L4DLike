using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // ESC 메뉴: 계속하기 / 설정 / 전진 기지로 (옛 "메인 메뉴로" — 경기 중 호스트 = 모두 함께 기지로, 클라이언트 = 내 기지로, 내 기지에선 숨김) / 게임 종료.
    // 온라인 게임이므로 다른 플레이어가 있으면 게임은 멈추지 않는다 (메뉴가 열린 동안 내 입력만 막힘).
    // 혼자 호스트 중(또는 오프라인)일 때만 시간을 멈춘다 — 누가 접속하면 바로 풀린다.
    [DefaultExecutionOrder(220)]
    public class PauseMenu : MonoBehaviour
    {
        public static bool IsOpen { get; private set; }
        static int _closedFrame = -10;
        // 메뉴가 열려 있거나 막 닫힌 프레임 (닫기 클릭이 사격으로 이어지지 않게)
        public static bool BlocksInput => IsOpen || Time.frameCount - _closedFrame <= 1 || AnimEditRig.BlocksGameInput // 게임 안 애니메이션 편집기도 막는다
            || PvpLobbyUI.BlocksInput // 전진 기지의 로비 메뉴
            || FrontEndMenu.BlocksInput; // 메인 화면 (전진 기지 + UI 패널)

        GameObject _root;
        Text _subtitle, _baseText;
        Button _baseButton, _quitButton, _resumeButton, _settingsButton, _frontButton;
        RectTransform _box, _title, _hint;
        SettingsPanel _settings;
        bool _paused;

        void Start()
        {
            Canvas canvas = UIKit.CreateCanvas(transform, "PauseCanvas", 100);
            _root = new GameObject("Menu", typeof(RectTransform));
            var rt = (RectTransform)_root.transform;
            rt.SetParent(canvas.transform, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.sizeDelta = Vector2.zero;

            UIKit.FullScreen(rt, new Color(0f, 0f, 0f, 0.55f));
            _box = UIKit.Panel(rt, Vector2.zero, new Vector2(560f, 560f), UIKit.PanelColor).rectTransform;
            _title = UIKit.Label(rt, "메뉴", new Vector2(0f, 220f), new Vector2(500f, 60f), 48, UIKit.Bold, Color.white).rectTransform;
            _subtitle = UIKit.Label(rt, "", new Vector2(0f, 168f), new Vector2(520f, 30f), 22, UIKit.Regular, UIKit.AccentColor);
            _resumeButton = UIKit.Button(rt, "계속하기", new Vector2(0f, 95f), new Vector2(380f, 62f), Close);
            _settingsButton = UIKit.Button(rt, "설정", new Vector2(0f, 15f), new Vector2(380f, 62f), OpenSettings);
            // 기지 안: 메인 화면 (UI 패널 — 캐릭터 꾸미기·분대 참가)
            _frontButton = UIKit.Button(rt, "메인 화면 · 캐릭터 꾸미기", new Vector2(0f, -65f), new Vector2(380f, 62f), OpenFrontEnd);
            _baseButton = UIKit.Button(rt, "전진 기지로", new Vector2(0f, -65f), new Vector2(380f, 62f), GoToBase);
            _baseText = UIKit.ButtonText(_baseButton);
            _quitButton = UIKit.Button(rt, "게임 종료", new Vector2(0f, -145f), new Vector2(380f, 62f), QuitGame);
            _hint = UIKit.Label(rt, "Esc = 닫기", new Vector2(0f, -225f), new Vector2(400f, 30f), 20, UIKit.Regular, new Color(1f, 1f, 1f, 0.45f)).rectTransform;

            _settings = SettingsPanel.Create(canvas.transform, () => _root.SetActive(IsOpen));
            _settings.gameObject.SetActive(false);
            _root.SetActive(false);
        }

        void Update()
        {
            var input = GameInput.I;
            if (!SettingsPanel.BlocksEscape && !PvpLobbyUI.BlocksEscape && !FrontEndMenu.BlocksEscape && !InventoryView.BlocksEscape && input.Pressed(input.Pause))
            {
                if (_settings != null && _settings.gameObject.activeSelf) _settings.Close(); // 설정 → 메뉴로
                else if (IsOpen) Close();
                else Open();
            }
            if (IsOpen) UpdatePause();
        }

        public void Open()
        {
            if (_root == null) return;
            UIKit.EnsureEventSystem();
            IsOpen = true;
            _root.SetActive(true);
            // 전진 기지로: 내 기지(호스트)면 숨김, 남의 기지·경기 중 클라이언트 = 내 기지로, 경기 중 호스트 = 모두 함께
            bool inBase = PvpLobby.I != null, server = !Net.IsOnline || Net.IsHost;
            bool showBase = !(inBase && server);
            bool showFront = inBase && FrontEndMenu.I != null;
            _baseButton.gameObject.SetActive(showBase);
            _frontButton.gameObject.SetActive(showFront);
            _baseText.text = server ? "모두 전진 기지로" : "내 기지로 돌아가기";
            Layout(_resumeButton, _settingsButton, showFront ? _frontButton : null, showBase ? _baseButton : null, _quitButton);
            if (HUD.I != null) HUD.I.SetVisible(false);
            PlayerController.LockCursor(false);
            UpdatePause();
        }

        // 보이는 버튼만 빈자리 없이 위에서부터 (판 높이도 맞춤)
        void Layout(params Button[] buttons)
        {
            int n = 0;
            foreach (Button b in buttons) if (b != null) n++;
            float h = 260f + n * 80f, top = h * 0.5f;
            _box.sizeDelta = new Vector2(560f, h);
            _title.anchoredPosition = new Vector2(0f, top - 60f);
            _subtitle.rectTransform.anchoredPosition = new Vector2(0f, top - 112f);
            float y = top - 185f;
            foreach (Button b in buttons)
            {
                if (b == null) continue;
                ((RectTransform)b.transform).anchoredPosition = new Vector2(0f, y);
                y -= 80f;
            }
            _hint.anchoredPosition = new Vector2(0f, -top + 35f);
        }

        void OpenFrontEnd()
        {
            Close();
            if (FrontEndMenu.I != null) FrontEndMenu.I.Open();
        }

        public void Close()
        {
            if (!IsOpen) return;
            if (_settings != null && _settings.gameObject.activeSelf) _settings.Close();
            IsOpen = false;
            _closedFrame = Time.frameCount;
            _root.SetActive(false);
            if (HUD.I != null) HUD.I.SetVisible(true);
            Resume();
            if (Survivor.Local != null) PlayerController.LockCursor(true);
        }

        public void OpenSettings()
        {
            if (_settings == null) return;
            _root.SetActive(false);
            _settings.Open();
        }

        // 혼자 하는 중이면 멈추고, 누가 있으면 멈추지 않는다
        void UpdatePause()
        {
            bool solo = !Net.IsOnline || (Net.IsHost && Net.Manager.ConnectedClientsIds.Count <= 1);
            if (solo != _paused)
            {
                _paused = solo;
                Time.timeScale = solo ? 0f : 1f;
            }
            if (_subtitle != null)
                _subtitle.text = solo ? "일시정지됨" : "온라인 게임은 멈추지 않습니다 · 내 캐릭터는 그대로 서 있어요";
        }

        void Resume()
        {
            if (!_paused) return;
            _paused = false;
            Time.timeScale = 1f;
        }

        public void GoToBase()
        {
            Close();
            // 경기 중 호스트 = 접속한 사람들과 함께 기지로 (세션 유지)
            if (Net.IsOnline && Net.IsHost && PvpLobby.I == null)
            {
                PvpMatch.LastResult = "경기를 중단하고 기지로 돌아왔습니다";
                NetSession.LoadScene(PvpMatch.LobbyScene);
                return;
            }
            if (NetSession.I != null) NetSession.I.Leave("내 기지로 돌아왔습니다");
            else UnityEngine.SceneManagement.SceneManager.LoadScene(GameDatabase.I != null ? GameDatabase.I.menuScene : PvpMatch.LobbyScene);
        }

        public static void QuitGame()
        {
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        void OnDestroy()
        {
            if (_paused) Time.timeScale = 1f;
            _paused = false;
            IsOpen = false;
        }
    }
}
