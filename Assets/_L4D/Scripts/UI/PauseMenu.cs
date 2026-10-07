using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // ESC 메뉴: 계속하기 / 설정 / 메인 메뉴로 / 게임 종료.
    // 온라인 게임이므로 다른 플레이어가 있으면 게임은 멈추지 않는다 (메뉴가 열린 동안 내 입력만 막힘).
    // 혼자 호스트 중(또는 오프라인)일 때만 시간을 멈춘다 — 누가 접속하면 바로 풀린다.
    [DefaultExecutionOrder(220)]
    public class PauseMenu : MonoBehaviour
    {
        public static bool IsOpen { get; private set; }
        static int _closedFrame = -10;
        // 메뉴가 열려 있거나 막 닫힌 프레임 (닫기 클릭이 사격으로 이어지지 않게)
        public static bool BlocksInput => IsOpen || Time.frameCount - _closedFrame <= 1 || AnimEditRig.BlocksGameInput; // 게임 안 애니메이션 편집기도 막는다

        GameObject _root;
        Text _subtitle;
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
            UIKit.Panel(rt, Vector2.zero, new Vector2(560f, 560f), UIKit.PanelColor);
            UIKit.Label(rt, "메뉴", new Vector2(0f, 220f), new Vector2(500f, 60f), 48, UIKit.Bold, Color.white);
            _subtitle = UIKit.Label(rt, "", new Vector2(0f, 168f), new Vector2(520f, 30f), 22, UIKit.Regular, UIKit.AccentColor);
            UIKit.Button(rt, "계속하기", new Vector2(0f, 95f), new Vector2(380f, 62f), Close);
            UIKit.Button(rt, "설정", new Vector2(0f, 15f), new Vector2(380f, 62f), OpenSettings);
            UIKit.Button(rt, "메인 메뉴로", new Vector2(0f, -65f), new Vector2(380f, 62f), LeaveToMenu);
            UIKit.Button(rt, "게임 종료", new Vector2(0f, -145f), new Vector2(380f, 62f), QuitGame);
            UIKit.Label(rt, "Esc = 닫기", new Vector2(0f, -225f), new Vector2(400f, 30f), 20, UIKit.Regular, new Color(1f, 1f, 1f, 0.45f));

            _settings = SettingsPanel.Create(canvas.transform, () => _root.SetActive(IsOpen));
            _settings.gameObject.SetActive(false);
            _root.SetActive(false);
        }

        void Update()
        {
            var input = GameInput.I;
            if (!SettingsPanel.BlocksEscape && input.Pressed(input.Pause))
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
            if (HUD.I != null) HUD.I.SetVisible(false);
            PlayerController.LockCursor(false);
            UpdatePause();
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

        void LeaveToMenu()
        {
            Close();
            if (NetSession.I != null) NetSession.I.Leave(Net.IsHost ? "호스트를 종료했습니다" : "게임에서 나왔습니다");
            else UnityEngine.SceneManagement.SceneManager.LoadScene(GameDatabase.I != null ? GameDatabase.I.menuScene : "L4D_Menu");
        }

        static void QuitGame()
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
