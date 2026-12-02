using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace L4D
{
    // 코드로 생성하는 입력 액션. 별도 .inputactions 에셋/코드 생성 없이 어디서나 GameInput.I 로 접근한다.
    // 게임 코드는 Held/Pressed/Released 를 통해 읽는다 → 자동 테스트용 가상 입력(Sim*)과 합쳐진다.
    // 키 설정: 사용자가 바꾼 키는 바인딩 오버라이드 JSON 으로 PlayerPrefs 에 저장되고 생성 시 다시 적용된다 (Rebindable 목록, SettingsPanel)
    public sealed class GameInput
    {
        static GameInput _instance;
        public static GameInput I => _instance ??= new GameInput();

        public readonly InputAction Move, Look, Fire, Aim, Reload, Interact, Shove, Jump, Crouch, Sprint, Scroll, SwapLast, Pause, Leave, Flashlight, LobbyMenu, Ping;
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
            LobbyMenu = _map.AddAction("LobbyMenu", InputActionType.Button, "<Keyboard>/tab"); // 게임 = 인벤토리 화면 (InventoryView) · 전진 기지(PVP 로비) = 로비 메뉴
            Ping = _map.AddAction("Ping", InputActionType.Button, "<Keyboard>/z"); // 빠른 대화·핑 (QuickChat — 짧게 = 핑, 누르고 있기 = 휠)

            for (int i = 0; i < Slots.Length; i++)
                Slots[i] = _map.AddAction($"Slot{i + 1}", InputActionType.Button, $"<Keyboard>/{i + 1}");

            LoadBindings();
            _map.Enable();
        }

        // ---------------- 키 설정 ----------------

        const string BindingsKey = "l4d.bindings";

        // 설정 화면에서 바꿀 수 있는 키 (액션 + 바인딩 번호). Esc(메뉴)는 잠기지 않게 고정
        public struct Rebindable
        {
            public string label;
            public InputAction action;
            public int bindingIndex;
        }

        List<Rebindable> _rebindables;

        public IReadOnlyList<Rebindable> Rebindables
        {
            get
            {
                if (_rebindables != null) return _rebindables;
                _rebindables = new List<Rebindable>
                {
                    Part("앞으로", Move, "up"), Part("뒤로", Move, "down"), Part("왼쪽", Move, "left"), Part("오른쪽", Move, "right"),
                    R("점프", Jump), R("앉기", Crouch), R("스프린트", Sprint),
                    R("사격", Fire), R("조준", Aim), R("재장전", Reload),
                    R("사용 / 소생", Interact), R("밀치기", Shove), R("손전등", Flashlight),
                    R("주무기", Slots[0]), R("보조무기", Slots[1]), R("구급상자", Slots[3]), R("진통제", Slots[4]),
                    R("직전 무기", SwapLast), R("나가기", Leave), R("인벤토리 / 로비 메뉴", LobbyMenu), R("핑 / 빠른 대화", Ping),
                };
                return _rebindables;
            }
        }

        static Rebindable R(string label, InputAction a) => new Rebindable { label = label, action = a, bindingIndex = 0 };

        static Rebindable Part(string label, InputAction a, string part)
        {
            int index = 0;
            for (int i = 0; i < a.bindings.Count; i++)
                if (a.bindings[i].isPartOfComposite && string.Equals(a.bindings[i].name, part, System.StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            return new Rebindable { label = label, action = a, bindingIndex = index };
        }

        // 저장 형식: "액션이름:바인딩번호=경로;..." — 액션을 코드로 매번 새로 만들어 바인딩 GUID 가 바뀌므로
        // Input System 의 오버라이드 JSON(바인딩 id 기준) 대신 이름+번호로 저장한다
        public void SaveBindings()
        {
            var sb = new System.Text.StringBuilder();
            foreach (InputAction a in _map.actions)
                for (int i = 0; i < a.bindings.Count; i++)
                {
                    string over = a.bindings[i].overridePath;
                    if (over == null) continue;
                    sb.Append(a.name).Append(':').Append(i).Append('=').Append(over).Append(';');
                }
            PlayerPrefs.SetString(BindingsKey, sb.ToString());
            PlayerPrefs.Save();
        }

        void LoadBindings()
        {
            string data = PlayerPrefs.GetString(BindingsKey, "");
            if (string.IsNullOrEmpty(data)) return;
            foreach (string entry in data.Split(';'))
            {
                int colon = entry.IndexOf(':'), eq = entry.IndexOf('=');
                if (colon <= 0 || eq <= colon) continue;
                InputAction a = _map.FindAction(entry.Substring(0, colon));
                if (a == null || !int.TryParse(entry.Substring(colon + 1, eq - colon - 1), out int index) || index >= a.bindings.Count) continue;
                a.ApplyBindingOverride(index, entry.Substring(eq + 1));
            }
        }

        public void ResetBindings()
        {
            _map.RemoveAllBindingOverrides();
            PlayerPrefs.DeleteKey(BindingsKey);
        }

        // HUD/설정 표시용 키 이름 ("E", "마우스 왼쪽" ...)
        public static string KeyName(InputAction action, int bindingIndex = 0)
        {
            if (action == null || bindingIndex >= action.bindings.Count) return "?";
            string path = action.bindings[bindingIndex].effectivePath;
            if (string.IsNullOrEmpty(path)) return "없음";
            string name = InputControlPath.ToHumanReadableString(path, InputControlPath.HumanReadableStringOptions.OmitDevice);
            switch (name)
            {
                case "Left Button": return "마우스 왼쪽";
                case "Right Button": return "마우스 오른쪽";
                case "Middle Button": return "휠 클릭";
                case "Forward": return "마우스 앞 버튼";
                case "Back": return "마우스 뒤 버튼";
                case "Space": return "스페이스";
                case "Left Shift": return "왼쪽 Shift";
                case "Right Shift": return "오른쪽 Shift";
                case "Left Control": return "왼쪽 Ctrl";
                case "Right Control": return "오른쪽 Ctrl";
                case "Left Alt": return "왼쪽 Alt";
                case "Right Alt": return "오른쪽 Alt";
                case "Escape": return "Esc";
            }
            return name.Length == 1 ? name.ToUpperInvariant() : name;
        }

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Rebindable r in Rebindables) sb.Append($"{r.label}={KeyName(r.action, r.bindingIndex)} ");
            return sb.ToString();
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
