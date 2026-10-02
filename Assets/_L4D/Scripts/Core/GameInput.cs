using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace L4D
{
    // 코드로 생성하는 입력 액션. 별도 .inputactions 에셋/코드 생성 없이 어디서나 GameInput.I 로 접근한다.
    // 게임 코드는 Held/Pressed/Released 를 통해 읽는다 → 자동 테스트용 가상 입력(Sim*)과 합쳐진다.
    public sealed class GameInput
    {
        static GameInput _instance;
        public static GameInput I => _instance ??= new GameInput();

        public readonly InputAction Move, Look, Fire, Aim, Reload, Interact, Shove, Jump, Crouch, Sprint, Scroll, SwapLast, Pause, Leave, Flashlight;
        public readonly InputAction[] Slots = new InputAction[5];

        readonly InputActionMap _map;

        // 가상 입력 (DevTools/에디터 브릿지)
        public Vector2 SimMove;
        public Vector2 SimLookPerFrame;
        public bool SimActive;
        readonly HashSet<InputAction> _simHeld = new HashSet<InputAction>();
        readonly Dictionary<InputAction, int> _simPressFrame = new Dictionary<InputAction, int>();
        readonly Dictionary<InputAction, int> _simReleaseFrame = new Dictionary<InputAction, int>();

        GameInput()
        {
            _map = new InputActionMap("Gameplay");

            Move = _map.AddAction("Move", InputActionType.Value);
            Move.AddCompositeBinding("2DVector")
                .With("Up", "<Keyboard>/w").With("Down", "<Keyboard>/s")
                .With("Left", "<Keyboard>/a").With("Right", "<Keyboard>/d");

            Look = _map.AddAction("Look", InputActionType.Value, "<Mouse>/delta");
            Fire = _map.AddAction("Fire", InputActionType.Button, "<Mouse>/leftButton");
            Aim = _map.AddAction("Aim", InputActionType.Button, "<Mouse>/rightButton");
            Reload = _map.AddAction("Reload", InputActionType.Button, "<Keyboard>/r");
            Interact = _map.AddAction("Interact", InputActionType.Button, "<Keyboard>/e");
            Shove = _map.AddAction("Shove", InputActionType.Button, "<Keyboard>/f");
            Shove.AddBinding("<Mouse>/middleButton");
            Jump = _map.AddAction("Jump", InputActionType.Button, "<Keyboard>/space");
            Crouch = _map.AddAction("Crouch", InputActionType.Button, "<Keyboard>/leftCtrl");
            Sprint = _map.AddAction("Sprint", InputActionType.Button, "<Keyboard>/leftShift");
            Scroll = _map.AddAction("Scroll", InputActionType.Value, "<Mouse>/scroll/y");
            SwapLast = _map.AddAction("SwapLast", InputActionType.Button, "<Keyboard>/q");
            Pause = _map.AddAction("Pause", InputActionType.Button, "<Keyboard>/escape");
            // 세션 나가기 (메뉴로)
            Leave = _map.AddAction("Leave", InputActionType.Button, "<Keyboard>/f10");
            // 손전등 (F 는 밀치기라 T)
            Flashlight = _map.AddAction("Flashlight", InputActionType.Button, "<Keyboard>/t");

            for (int i = 0; i < Slots.Length; i++)
                Slots[i] = _map.AddAction($"Slot{i + 1}", InputActionType.Button, $"<Keyboard>/{i + 1}");

            _map.Enable();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _instance?._map.Dispose();
            _instance = null;
        }

        public void SetEnabled(bool on)
        {
            if (on) _map.Enable();
            else _map.Disable();
        }

        // 가상 입력이 켜져 있으면 실제 입력은 무시 (자동 테스트가 사람 입력과 섞이지 않게)
        public Vector2 MoveValue => SimActive ? Vector2.ClampMagnitude(SimMove, 1f) : Move.ReadValue<Vector2>();
        public Vector2 LookDelta => SimActive ? SimLookPerFrame : Look.ReadValue<Vector2>();

        public bool Held(InputAction a) => SimActive ? _simHeld.Contains(a) : a.IsPressed();
        public bool Pressed(InputAction a) => SimActive ? SimFrameMatches(_simPressFrame, a) : a.WasPressedThisFrame();
        public bool Released(InputAction a) => SimActive ? SimFrameMatches(_simReleaseFrame, a) : a.WasReleasedThisFrame();

        // 휠 한 칸 = +1 / -1
        public int ScrollStep
        {
            get
            {
                float v = Scroll.ReadValue<float>();
                return v > 0.01f ? 1 : v < -0.01f ? -1 : 0;
            }
        }

        // --- 가상 입력 ---
        const int Armed = -1; // 다음 조회 프레임에 활성화

        public void SimHold(InputAction a, bool held)
        {
            SimActive = true;
            if (held)
            {
                if (_simHeld.Add(a)) _simPressFrame[a] = Armed;
            }
            else if (_simHeld.Remove(a)) _simReleaseFrame[a] = Armed;
        }

        public void SimPress(InputAction a)
        {
            SimActive = true;
            _simPressFrame[a] = Armed;
        }

        public void SimClear()
        {
            SimActive = false;
            SimMove = Vector2.zero;
            SimLookPerFrame = Vector2.zero;
            _simHeld.Clear();
            _simPressFrame.Clear();
            _simReleaseFrame.Clear();
        }

        // 한 프레임 동안만 true (같은 프레임의 여러 조회자에게 동일하게)
        static bool SimFrameMatches(Dictionary<InputAction, int> frames, InputAction a)
        {
            if (!frames.TryGetValue(a, out int f)) return false;
            if (f == Armed)
            {
                frames[a] = Time.frameCount;
                return true;
            }
            if (f == Time.frameCount) return true;
            frames.Remove(a);
            return false;
        }

        public InputAction Find(string actionName) => _map.FindAction(actionName);
    }
}
