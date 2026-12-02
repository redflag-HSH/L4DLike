using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace L4D
{
    // 메인 화면 (전진 기지 + UI 패널): 게임을 켜고 처음 기지에 들어오면 내 생존자가 카메라를 보고 서 있고(배경 = 헬기·노을), 조작은 UI 패널로 한다.
    //   플레이 = 지금처럼 3인칭으로 기지를 걸어 다님 (캐릭터가 돌아서고 카메라가 등 뒤로 옮겨 감)
    //   캐릭터 = 외형 꾸미기 (모델·부품·표시 색·목소리·닉네임 — SurvivorLook. 저장 + 서버가 내 생존자에 입혀 모두에게 같은 모습, 경기에서도)
    //   분대 참가 = 다른 기지(IP:포트)에 참가 · 설정 · 게임 종료. 드래그 = 캐릭터 돌리기
    // 각 피어 로컬. 열린 동안 게임 입력이 막히고(PauseMenu.BlocksInput) 커서가 풀리며 HUD·기지 상태판이 숨는다. ESC 메뉴의 "메인 화면"으로 다시 연다.
    [DefaultExecutionOrder(55)] // ThirdPersonCamera(50) 가 정한 카메라를 덮어쓴다 (AudioListenerRig(60) 앞)
    public class FrontEndMenu : MonoBehaviour
    {
        public static FrontEndMenu I { get; private set; }
        public static bool Active { get; private set; }
        static int _closedFrame = -10;
        static bool _shownOnce; // 이번 실행에서 이미 보였다 (자동으로 여는 건 처음 기지에 들어올 때만)
        public static bool BlocksInput => Active || Time.frameCount - _closedFrame <= 1;
        public static bool BlocksEscape => Active || Time.frameCount == _closedFrame;

        [Header("카메라 (메인 화면 — 내 생존자 앞)")]
        public float camDistance = 3.3f;
        public float camHeight = 1.3f;
        public float lookHeight = 1f;
        [Tooltip("정면에서 비껴 보는 각도 (3/4 뷰, + = 캐릭터의 오른쪽 앞)")] public float camAngle = 18f;
        [Tooltip("캐릭터를 화면 오른쪽에 두려고 시선을 왼쪽으로 돌리는 각도")] public float screenShift = 13f;
        public float fov = 40f;
        [Tooltip("처음 메인 화면에서 캐릭터가 보는 쪽 — 출격 갑판은 +z(헬기)를 보므로 뒤돌아 카메라를 봄. 카메라 시선 = 북북동(헬기·대기 분대·노을), 왼쪽 천막은 UI 뒤로")]
        public float facingYaw = 195f;
        public float blendOutTime = 0.8f;
        [Tooltip("메인 화면 동안 캐릭터 앞을 비추는 채움 빛 (해가 등 뒤라 얼굴이 어두움) — 내 화면만")]
        public float fillIntensity = 2.2f;
        public Color fillColor = new Color(1f, 0.88f, 0.76f);

        enum Tab { None, Character, Join }

        static readonly Color ColumnBg = new Color(0.02f, 0.025f, 0.03f, 0.86f);
        static readonly Color PanelBg = new Color(0.04f, 0.045f, 0.055f, 0.93f);
        static readonly Color HeaderBg = new Color(0.1f, 0.11f, 0.12f, 0.95f);
        static readonly Color NavSelected = new Color(0.36f, 0.39f, 0.43f, 0.98f);
        static readonly Color PartOn = new Color(0.62f, 0.47f, 0.18f, 0.98f);
        static readonly Color Dim = new Color(1f, 1f, 1f, 0.55f);

        ThirdPersonCamera _tpc;
        Camera _cam;
        GameObject _root, _charPanel, _joinPanel;
        SettingsPanel _settings;
        Tab _tab;

        // 카메라·캐릭터
        Survivor _faced;
        SurvivorModel _gazeModel;
        Light _fill;
        float _baseYaw, _yaw, _spin, _playFrom, _playTo, _blendT = -1f;
        bool _camInit, _dragging;
        Vector3 _camPos;
        Quaternion _camRot;
        float _camFov;

        // 화면
        Text _nick, _who, _where, _squad, _hint;
        Button _charButton, _joinButton;
        Text _modelLabel, _colorLabel, _voiceLabel, _pitchLabel, _partsNote, _joinStatus;
        RectTransform _partsRoot;
        readonly List<(int part, bool on, Image bg, Text text)> _parts = new List<(int, bool, Image, Text)>();
        GameObject _partsFor;
        readonly List<Image> _swatchFrames = new List<Image>();
        Slider _pitch;
        InputField _nickField, _addressField, _portField;
        float _nextSlowUpdate;

        void Awake() => I = this;

        void Start()
        {
            Build();
            _root.SetActive(false);
            // 처음 기지에 들어올 때만 (걸어 다니는 기지 = GameFlow 가 있는 씬)
            if (!_shownOnce && FindAnyObjectByType<GameFlow>() != null) Open(true);
        }

        void OnDestroy()
        {
            if (I == this) I = null;
            if (Active) _closedFrame = Time.frameCount;
            Active = false;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Active = false;
            _shownOnce = false;
            _closedFrame = -10;
        }

        // ---------------- 열기 / 플레이 ----------------

        public void Open() => Open(false);

        // first = 처음 기지에 들어옴 (캐릭터가 헬기 반대쪽을 봄), 아니면 지금 보던 방향에서 뒤돌아 카메라를 봄
        void Open(bool first)
        {
            if (_root == null) return;
            UIKit.EnsureEventSystem();
            if (PvpLobbyUI.I != null) PvpLobbyUI.I.Close();
            FindCamera();
            Active = true;
            _shownOnce = true;
            _root.SetActive(true);
            ShowTab(Tab.None);
            _baseYaw = first || _tpc == null ? facingYaw : _tpc.Yaw + 180f;
            _faced = null;
            _spin = 0f;
            _camInit = false;
            _blendT = -1f;
            if (HUD.I != null) HUD.I.SetVisible(false);
            PlayerController.LockCursor(false);
            RefreshCharacter();
        }

        public void Play()
        {
            if (!Active) return;
            Active = false;
            _closedFrame = Time.frameCount;
            if (_settings != null && _settings.gameObject.activeSelf) _settings.Close();
            _root.SetActive(false);
            if (HUD.I != null) HUD.I.SetVisible(true);
            if (Survivor.Local != null) PlayerController.LockCursor(true);
            // 캐릭터가 돌아서며(메인 화면 반대쪽 = 처음엔 헬기 쪽) 카메라가 등 뒤로
            _playFrom = _yaw;
            _playTo = _baseYaw + 180f;
            _blendT = _camInit ? 0f : -1f;
        }

        void FindCamera()
        {
            if (_tpc != null) return;
            _tpc = FindAnyObjectByType<ThirdPersonCamera>();
            if (_tpc != null) _cam = _tpc.GetComponent<Camera>();
        }

        // ---------------- 매 프레임 ----------------

        void Update()
        {
            if (!Active) return;
            if (Cursor.lockState != CursorLockMode.None) PlayerController.LockCursor(false); // 생존자가 늦게 스폰되며 잠근 커서도 푼다
            if (HUD.I != null) HUD.I.SetVisible(false);
            GameInput input = GameInput.I;
            bool settings = _settings != null && _settings.gameObject.activeSelf;
            if (!Typing && !SettingsPanel.BlocksEscape && input.Pressed(input.Pause))
            {
                if (settings) _settings.Close();
                else if (_tab != Tab.None) ShowTab(Tab.None);
            }
            var kb = Keyboard.current;
            if (!settings && !Typing && kb != null && (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)) Play();
            UpdateDrag();
            if (Time.unscaledTime >= _nextSlowUpdate)
            {
                _nextSlowUpdate = Time.unscaledTime + 0.25f;
                RefreshStatus();
            }
        }

        // 빈 곳을 끌면 캐릭터가 돈다 (턴테이블 — 카메라·배경은 그대로)
        void UpdateDrag()
        {
            var mouse = Mouse.current;
            if (mouse == null) return;
            if (mouse.leftButton.wasPressedThisFrame)
                _dragging = EventSystem.current == null || !EventSystem.current.IsPointerOverGameObject();
            if (!mouse.leftButton.isPressed) _dragging = false;
            if (_dragging) _spin -= mouse.delta.ReadValue().x * 0.35f;
        }

        void LateUpdate()
        {
            FindCamera();
            Survivor me = Survivor.Local;
            // 메인 화면 동안 내 캐릭터는 고개를 들고 카메라를 본다 (총은 내린 채)
            SurvivorModel model = me != null ? me.GetComponent<SurvivorModel>() : null;
            if (_gazeModel != model && _gazeModel != null) _gazeModel.LevelGaze = false;
            _gazeModel = model;
            if (model != null) model.LevelGaze = Active;
            if (_cam == null) return;
            float dt = Time.unscaledDeltaTime;
            UpdateFill(me, dt);
            if (Active)
            {
                if (me == null) return;
                if (_faced != me)
                {
                    _faced = me;
                    _yaw = me.transform.eulerAngles.y; // 스폰 방향에서 천천히 돌아서 카메라를 봄
                }
                _yaw = Mathf.LerpAngle(_yaw, _baseYaw + _spin, 1f - Mathf.Exp(-9f * dt));
                Face(me, _yaw);
                Pose(me, out Vector3 pos, out Quaternion rot);
                if (!_camInit)
                {
                    _camPos = _cam.transform.position;
                    _camRot = _cam.transform.rotation;
                    _camFov = _cam.fieldOfView;
                    _camInit = true;
                }
                float k = 1f - Mathf.Exp(-5f * dt);
                _camPos = Vector3.Lerp(_camPos, pos, k);
                _camRot = Quaternion.Slerp(_camRot, rot, k);
                _camFov = Mathf.Lerp(_camFov, fov, k);
                _cam.transform.SetPositionAndRotation(_camPos, _camRot);
                _cam.fieldOfView = _camFov;
            }
            else if (_blendT >= 0f)
            {
                // 플레이: ThirdPersonCamera 가 이번 프레임에 정한 자리(등 뒤)로 옮겨 감
                _blendT += dt / Mathf.Max(0.05f, blendOutTime);
                float e = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_blendT));
                if (me != null) Face(me, Mathf.LerpAngle(_playFrom, _playTo, e));
                _cam.transform.SetPositionAndRotation(Vector3.Lerp(_camPos, _cam.transform.position, e), Quaternion.Slerp(_camRot, _cam.transform.rotation, e));
                _cam.fieldOfView = Mathf.Lerp(_camFov, _cam.fieldOfView, e);
                if (_blendT >= 1f) _blendT = -1f;
            }
        }

        // 채움 빛: 카메라 쪽 앞·위에서 (메인 화면 동안만, 플레이하면 사라짐)
        void UpdateFill(Survivor me, float dt)
        {
            if (_fill == null)
            {
                _fill = new GameObject("FrontEndFill").AddComponent<Light>();
                _fill.transform.SetParent(transform, false);
                _fill.type = LightType.Point;
                _fill.range = 5f;
                _fill.shadows = LightShadows.None;
                _fill.intensity = 0f;
            }
            _fill.color = fillColor;
            _fill.intensity = Mathf.MoveTowards(_fill.intensity, Active && me != null ? fillIntensity : 0f, fillIntensity * 2f * dt);
            _fill.enabled = _fill.intensity > 0.01f;
            if (me == null) return;
            Vector3 toCam = _cam.transform.position - me.transform.position;
            toCam.y = 0f;
            _fill.transform.position = me.transform.position + (toCam.sqrMagnitude > 0.01f ? toCam.normalized : me.transform.forward) * 1.5f + Vector3.up * 1.8f;
        }

        // 몸과 조준을 같은 방향으로 (조준이 몸과 어긋나지 않아 PlayerController 가 몸을 다시 돌리지 않는다)
        void Face(Survivor me, float yaw)
        {
            if (!me.IsMine) return;
            me.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (_tpc != null)
            {
                _tpc.Yaw = yaw;
                _tpc.Pitch = 0f;
            }
        }

        // 캐릭터 앞(3/4 뷰), 캐릭터는 화면 오른쪽 — 왼쪽은 UI 패널. 벽에 막히면 당긴다
        void Pose(Survivor me, out Vector3 pos, out Quaternion rot)
        {
            Vector3 p = me.transform.position;
            Vector3 look = p + Vector3.up * lookHeight;
            pos = p + Quaternion.Euler(0f, _baseYaw + camAngle, 0f) * Vector3.forward * camDistance + Vector3.up * camHeight;
            Vector3 dir = pos - look;
            float dist = dir.magnitude;
            if (dist > 0.01f && Physics.SphereCast(look, 0.2f, dir / dist, out RaycastHit hit, dist, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                pos = look + dir / dist * Mathf.Max(1.2f, hit.distance - 0.05f);
            rot = Quaternion.Euler(0f, -screenShift, 0f) * Quaternion.LookRotation(look - pos);
        }

        // 입력 칸에 글을 쓰는 중 (Esc·Enter 를 메뉴 키로 쓰지 않음)
        static bool Typing
        {
            get
            {
                GameObject sel = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                InputField f = sel != null ? sel.GetComponent<InputField>() : null;
                return f != null && f.isFocused;
            }
        }

        // ---------------- 화면 만들기 ----------------

        void Build()
        {
            Canvas canvas = UIKit.CreateCanvas(transform, "FrontEndCanvas", 60);
            _root = new GameObject("FrontEnd", typeof(RectTransform));
            var root = (RectTransform)_root.transform;
            root.SetParent(canvas.transform, false);
            root.anchorMin = Vector2.zero;
            root.anchorMax = Vector2.one;
            root.sizeDelta = Vector2.zero;

            // 왼쪽 기둥: 제목 · 내 정보 · 메뉴 (오른쪽으로 옅어지는 그늘이 뒤의 기지를 가라앉힌다)
            var shade = UIKit.Rect(root, "Shade", new Vector2(-280f, 0f), new Vector2(520f, 1200f)).gameObject.AddComponent<RawImage>();
            shade.texture = FadeTexture();
            shade.raycastTarget = false;
            UIKit.Panel(root, new Vector2(-750f, 0f), new Vector2(420f, 1200f), ColumnBg, "Column").raycastTarget = true;
            UIKit.Panel(root, new Vector2(-539f, 0f), new Vector2(2f, 1200f), new Color(UIKit.AccentColor.r, UIKit.AccentColor.g, UIKit.AccentColor.b, 0.5f), "Edge").raycastTarget = false;
            Shadowed(UIKit.Label(root, "전진 기지", new Vector2(-735f, 440f), new Vector2(380f, 76f), 64, UIKit.Title, Color.white, TextAnchor.MiddleLeft));
            UIKit.Label(root, "FORWARD OPERATING BASE", new Vector2(-735f, 388f), new Vector2(380f, 26f), 18, UIKit.Title, UIKit.AccentColor, TextAnchor.MiddleLeft);

            UIKit.Panel(root, new Vector2(-750f, 290f), new Vector2(370f, 120f), new Color(0.13f, 0.14f, 0.16f, 0.95f), "Card").raycastTarget = false;
            UIKit.Panel(root, new Vector2(-932f, 290f), new Vector2(6f, 120f), UIKit.AccentColor, "CardMark").raycastTarget = false;
            _nick = UIKit.Label(root, "", new Vector2(-735f, 318f), new Vector2(330f, 40f), 32, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
            _who = UIKit.Label(root, "", new Vector2(-735f, 282f), new Vector2(330f, 26f), 18, UIKit.Regular, Dim, TextAnchor.MiddleLeft);
            _where = UIKit.Label(root, "", new Vector2(-735f, 254f), new Vector2(330f, 26f), 17, UIKit.Regular, UIKit.AccentColor, TextAnchor.MiddleLeft);

            Button play = NavButton(root, "플레이", 150f, 86f, Play, 40);
            play.GetComponent<Image>().color = new Color(0.86f, 0.64f, 0.24f, 0.98f);
            UIKit.ButtonText(play).color = new Color(0.08f, 0.07f, 0.05f);
            _charButton = NavButton(root, "캐릭터 꾸미기", 42f, 66f, () => ShowTab(_tab == Tab.Character ? Tab.None : Tab.Character));
            _joinButton = NavButton(root, "분대 참가", -34f, 66f, () => ShowTab(_tab == Tab.Join ? Tab.None : Tab.Join));
            NavButton(root, "설정", -110f, 66f, OpenSettings);
            NavButton(root, "게임 종료", -186f, 66f, PauseMenu.QuitGame);
            _hint = UIKit.Label(root, "Enter = 플레이 · 빈 곳을 끌면 캐릭터가 돈다 · Esc = 뒤로", new Vector2(-750f, -470f), new Vector2(380f, 50f), 16, UIKit.Regular, Dim);

            // 오른쪽 위: 이 기지의 분대·작전
            _squad = Shadowed(UIKit.Label(root, "", new Vector2(720f, 360f), new Vector2(400f, 260f), 19, UIKit.Regular, Color.white, TextAnchor.UpperRight));
            _squad.supportRichText = true;

            BuildCharacterPanel(root);
            BuildJoinPanel(root);

            _settings = SettingsPanel.Create(canvas.transform, () => _root.SetActive(Active));
            _settings.gameObject.SetActive(false);
        }

        // 왼쪽(진함) → 오른쪽(투명) 가로 그늘
        static Texture2D FadeTexture()
        {
            var tex = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
            for (int i = 0; i < 64; i++)
                tex.SetPixel(i, 0, new Color(0.02f, 0.025f, 0.03f, Mathf.Pow(1f - i / 63f, 1.5f) * ColumnBg.a));
            tex.Apply();
            return tex;
        }

        Button NavButton(Transform root, string label, float y, float h, UnityEngine.Events.UnityAction onClick, int fontSize = 26)
        {
            Button b = UIKit.Button(root, label, new Vector2(-750f, y), new Vector2(360f, h), onClick, fontSize);
            return b;
        }

        static Text Shadowed(Text t)
        {
            t.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.85f);
            return t;
        }

        static void Header(Transform parent, float y, float width, string title, string sub)
        {
            UIKit.Panel(parent, new Vector2(0f, y), new Vector2(width, 46f), HeaderBg, "Header").raycastTarget = false;
            UIKit.Panel(parent, new Vector2(-width * 0.5f + 3f, y), new Vector2(6f, 46f), UIKit.AccentColor, "HeaderMark").raycastTarget = false;
            UIKit.Label(parent, title, new Vector2(-6f, y), new Vector2(width - 50f, 40f), 25, UIKit.Bold, Color.white, TextAnchor.MiddleLeft);
            UIKit.Label(parent, sub, new Vector2(6f, y), new Vector2(width - 30f, 40f), 15, UIKit.Title, UIKit.AccentColor, TextAnchor.MiddleRight);
        }

        static Text Section(Transform parent, float y, string text) =>
            UIKit.Label(parent, text, new Vector2(0f, y), new Vector2(430f, 28f), 18, UIKit.Title, UIKit.AccentColor, TextAnchor.MiddleLeft);

        void BuildCharacterPanel(RectTransform root)
        {
            RectTransform p = UIKit.Rect(root, "CharacterPanel", new Vector2(-292f, -10f), new Vector2(480f, 900f));
            _charPanel = p.gameObject;
            UIKit.Panel(p, Vector2.zero, p.sizeDelta, PanelBg, "Bg").raycastTarget = true;
            Header(p, 427f, 480f, "캐릭터", "OPERATOR · 외형");

            Section(p, 372f, "외형");
            UIKit.Button(p, "◀", new Vector2(-195f, 330f), new Vector2(56f, 46f), () => StepModel(-1), 24);
            _modelLabel = UIKit.Label(p, "", new Vector2(0f, 330f), new Vector2(320f, 46f), 24, UIKit.Bold, Color.white);
            UIKit.Button(p, "▶", new Vector2(195f, 330f), new Vector2(56f, 46f), () => StepModel(1), 24);

            Section(p, 278f, "장비 · 누르면 켜고 끔");
            _partsRoot = UIKit.Rect(p, "Parts", Vector2.zero, Vector2.zero);
            _partsNote = UIKit.Label(p, "", new Vector2(0f, 150f), new Vector2(430f, 28f), 17, UIKit.Regular, Dim);

            _colorLabel = Section(p, 18f, "표시 색");
            for (int i = -1; i < SurvivorLook.Colors.Length; i++)
            {
                int c = i;
                float x = -210f + (i + 1) * 35f;
                Image frame = UIKit.Panel(p, new Vector2(x, -22f), new Vector2(34f, 34f), Color.white, "SwatchFrame");
                frame.raycastTarget = false;
                _swatchFrames.Add(frame);
                Button b = UIKit.Button(p, i < 0 ? "기본" : "", new Vector2(x, -22f), new Vector2(28f, 28f), () => SetColor(c), 11);
                b.GetComponent<Image>().color = i < 0 ? new Color(0.25f, 0.27f, 0.3f) : SurvivorLook.Colors[i];
            }
            UIKit.Label(p, "손전등 빛·팀 패널·처치 피드에 쓰이는 내 색", new Vector2(0f, -56f), new Vector2(430f, 24f), 15, UIKit.Regular, Dim, TextAnchor.MiddleLeft);

            Section(p, -96f, "목소리");
            UIKit.Button(p, "◀", new Vector2(-195f, -138f), new Vector2(56f, 46f), () => StepVoice(-1), 24);
            _voiceLabel = UIKit.Label(p, "", new Vector2(0f, -138f), new Vector2(320f, 46f), 22, UIKit.Bold, Color.white);
            UIKit.Button(p, "▶", new Vector2(195f, -138f), new Vector2(56f, 46f), () => StepVoice(1), 24);
            _pitchLabel = UIKit.Label(p, "", new Vector2(-150f, -190f), new Vector2(150f, 30f), 18, UIKit.Regular, Color.white, TextAnchor.MiddleLeft);
            _pitch = UIKit.Slider(p, new Vector2(80f, -190f), new Vector2(290f, 30f), SurvivorLook.MinPitch, SurvivorLook.MaxPitch, 100f, SetPitch);
            _pitch.wholeNumbers = true;
            UIKit.Button(p, "들어 보기", new Vector2(-112f, -240f), new Vector2(206f, 42f), PreviewVoice, 19);
            UIKit.Button(p, "외형 기본값으로", new Vector2(112f, -240f), new Vector2(206f, 42f), () => ApplyLook(SurvivorLook.Default), 19);

            Section(p, -298f, "닉네임");
            _nickField = Field(p, new Vector2(-58f, -340f), new Vector2(322f, 46f), NetSession.LocalName);
            UIKit.Button(p, "변경", new Vector2(172f, -340f), new Vector2(104f, 46f), Rename, 20);
            UIKit.Label(p, "고른 외형은 저장되어 경기에서도 쓰이고, 다른 플레이어에게도 그대로 보입니다", new Vector2(0f, -405f), new Vector2(440f, 50f), 15, UIKit.Regular, Dim);
        }

        void BuildJoinPanel(RectTransform root)
        {
            RectTransform p = UIKit.Rect(root, "JoinPanel", new Vector2(-292f, 170f), new Vector2(480f, 380f));
            _joinPanel = p.gameObject;
            UIKit.Panel(p, Vector2.zero, p.sizeDelta, PanelBg, "Bg").raycastTarget = true;
            Header(p, 167f, 480f, "분대 참가", "COMMS · 다른 기지");
            Section(p, 112f, "주소");
            _addressField = Field(p, new Vector2(0f, 72f), new Vector2(430f, 46f), PlayerPrefs.GetString("l4d.addr", "127.0.0.1"));
            Section(p, 22f, "포트");
            _portField = Field(p, new Vector2(-120f, -18f), new Vector2(190f, 46f), PlayerPrefs.GetInt("l4d.port", Net.DefaultPort).ToString());
            UIKit.Button(p, "참가", new Vector2(110f, -18f), new Vector2(210f, 46f), JoinOther, 22);
            _joinStatus = UIKit.Label(p, "", new Vector2(0f, -100f), new Vector2(430f, 90f), 17, UIKit.Regular, Dim);
        }

        static InputField Field(Transform parent, Vector2 pos, Vector2 size, string value)
        {
            Image bg = UIKit.Panel(parent, pos, size, new Color(0.12f, 0.13f, 0.15f, 1f), "Field");
            var field = bg.gameObject.AddComponent<InputField>();
            Text t = UIKit.Label(bg.transform, "", Vector2.zero, size - new Vector2(20f, 0f), Mathf.RoundToInt(size.y * 0.48f), UIKit.Regular, Color.white, TextAnchor.MiddleLeft);
            t.supportRichText = false;
            field.textComponent = t;
            field.targetGraphic = bg;
            field.text = value;
            return field;
        }

        void ShowTab(Tab tab)
        {
            _tab = tab;
            if (_charPanel != null) _charPanel.SetActive(tab == Tab.Character);
            if (_joinPanel != null) _joinPanel.SetActive(tab == Tab.Join);
            SetNavSelected(_charButton, tab == Tab.Character);
            SetNavSelected(_joinButton, tab == Tab.Join);
            if (tab == Tab.Character) RefreshCharacter();
            if (tab == Tab.Join) RefreshStatus();
        }

        static void SetNavSelected(Button b, bool on)
        {
            if (b != null) b.GetComponent<Image>().color = on ? NavSelected : UIKit.ButtonColor;
        }

        void OpenSettings()
        {
            if (_settings == null) return;
            _root.SetActive(false);
            _settings.Open();
        }

        // ---------------- 외형 ----------------

        static SurvivorLook CurrentLook => SurvivorLook.Unpack(NetSession.LocalLook);

        static int MySlot => Survivor.Local != null ? Survivor.Local.Slot : PvpLobby.I != null && PvpLobby.I.LocalSlot >= 0 ? PvpLobby.I.LocalSlot : 0;

        // 지금 입은 모델 (고른 모델, 없으면 내 슬롯 기본)
        static GameObject CurrentPrefab(SurvivorLook look)
        {
            GameObject p = SurvivorLook.ModelPrefab(look.model);
            if (p != null) return p;
            GameDatabase db = GameDatabase.I;
            return db != null && db.survivorModels != null && db.survivorModels.Length > 0 ? db.survivorModels[MySlot % db.survivorModels.Length] : null;
        }

        // 저장 + 서버에 알림 (기지 = PvpLobby RPC → 내 생존자 외형 NV)
        public void ApplyLook(SurvivorLook look)
        {
            ulong v = look.Pack();
            if (PvpLobby.I != null) PvpLobby.I.SetLook(v);
            else NetSession.SetLocalLook(v);
            RefreshCharacter();
        }

        void StepModel(int delta)
        {
            int n = SurvivorLook.Models.Length;
            if (n == 0) return;
            SurvivorLook look = CurrentLook;
            int i = look.model >= 0 ? look.model : Mathf.Max(0, SurvivorLook.ModelIndexOf(CurrentPrefab(look)));
            look.model = ((i + delta) % n + n) % n;
            ApplyLook(look);
        }

        void TogglePart(int part)
        {
            SurvivorLook look = CurrentLook;
            look.parts ^= 1u << part;
            ApplyLook(look);
        }

        void SetColor(int color)
        {
            SurvivorLook look = CurrentLook;
            look.color = color;
            ApplyLook(look);
        }

        void StepVoice(int delta)
        {
            SurvivorLook look = CurrentLook;
            look.voice = ((look.voice + 1 + delta) % 3 + 3) % 3 - 1; // 기본 → 낮은 → 높은
            ApplyLook(look);
            StartCoroutine(PreviewLater());
        }

        void SetPitch(float value)
        {
            SurvivorLook look = CurrentLook;
            look.pitch = Mathf.RoundToInt(value);
            ApplyLook(look);
        }

        // 서버에서 외형이 돌아온 뒤에 (클라이언트는 왕복 지연)
        IEnumerator PreviewLater()
        {
            yield return new WaitForSecondsRealtime(Net.IsOnline && !Net.IsHost ? 0.35f : 0.05f);
            PreviewVoice();
        }

        void PreviewVoice()
        {
            Survivor me = Survivor.Local;
            var audio = me != null ? me.GetComponent<SurvivorAudio>() : null;
            if (audio != null) audio.PreviewVoice();
        }

        void Rename()
        {
            string nick = NetSession.CleanName(_nickField.text);
            if (string.IsNullOrEmpty(nick)) return;
            if (PvpLobby.I != null) PvpLobby.I.Rename(nick);
            else NetSession.SetLocalName(nick);
            RefreshStatus();
        }

        void JoinOther()
        {
            string address = _addressField.text.Trim();
            if (string.IsNullOrEmpty(address) || NetSession.I == null) return;
            if (!ushort.TryParse(_portField.text.Trim(), out ushort port)) port = Net.DefaultPort;
            PlayerPrefs.SetString("l4d.addr", address);
            PlayerPrefs.SetInt("l4d.port", port);
            PlayerPrefs.Save();
            NetSession.I.Join(address, port);
            RefreshStatus();
        }

        void RefreshCharacter()
        {
            if (_modelLabel == null) return;
            SurvivorLook look = CurrentLook;
            GameObject prefab = CurrentPrefab(look);
            int index = SurvivorLook.ModelIndexOf(prefab);
            _modelLabel.text = look.model >= 0 ? SurvivorLook.ModelLabel(look.model) : $"{SurvivorLook.ModelLabel(index)} (기본)";
            if (prefab != _partsFor) BuildParts(prefab);
            foreach ((int part, bool on, Image bg, Text text) p in _parts)
            {
                bool show = p.on != look.Flipped(p.part);
                p.bg.color = show ? PartOn : UIKit.ButtonColor;
                p.text.text = $"{SurvivorLook.Parts[p.part].label}  ·  {(show ? "켬" : "끔")}";
                p.text.color = show ? Color.white : Dim;
            }
            for (int i = 0; i < _swatchFrames.Count; i++)
                _swatchFrames[i].enabled = i == look.color + 1;
            SurvivorRoster.Entry e = SurvivorRoster.Get(MySlot);
            _colorLabel.text = look.color >= 0 && look.color < SurvivorLook.ColorNames.Length ? $"표시 색 · {SurvivorLook.ColorNames[look.color]}" : $"표시 색 · 기본 ({e.name}의 색)";
            _voiceLabel.text = look.voice == 0 || look.voice == 1 ? SurvivorLook.VoiceNames[look.voice] : $"기본 ({SurvivorLook.VoiceNames[(int)e.voice]})";
            float pitch = look.pitch > 0 ? look.pitch : Mathf.Round(e.voicePitch * 100f);
            _pitch.SetValueWithoutNotify(pitch);
            _pitchLabel.text = $"음높이 ×{pitch / 100f:F2}{(look.pitch > 0 ? "" : " 기본")}";
        }

        // 모델에 있는 부품만 버튼으로 (2열)
        void BuildParts(GameObject prefab)
        {
            _partsFor = prefab;
            foreach ((int part, bool on, Image bg, Text text) p in _parts)
                if (p.bg != null) Destroy(p.bg.gameObject);
            _parts.Clear();
            List<(int part, bool on)> list = SurvivorLook.PartsIn(prefab);
            for (int i = 0; i < list.Count && i < 8; i++)
            {
                int part = list[i].part;
                float x = i % 2 == 0 ? -113f : 113f, y = 236f - (i / 2) * 50f;
                Button b = UIKit.Button(_partsRoot, "", new Vector2(x, y), new Vector2(218f, 44f), () => TogglePart(part), 18);
                _parts.Add((part, list[i].on, b.GetComponent<Image>(), UIKit.ButtonText(b)));
            }
            int rows = (Mathf.Min(list.Count, 8) + 1) / 2;
            _partsNote.text = list.Count == 0 ? "이 모델은 켜고 끌 장비가 없습니다" : "";
            _partsNote.rectTransform.anchoredPosition = new Vector2(0f, rows == 0 ? 236f : 150f);
        }

        // 내 정보·이 기지의 분대·접속 상태
        void RefreshStatus()
        {
            if (_nick == null) return;
            _nick.text = NetSession.LocalName;
            Survivor me = Survivor.Local;
            SurvivorLook look = CurrentLook;
            _who.text = me != null ? $"{me.displayName} · {SurvivorLook.ModelLabel(SurvivorLook.ModelIndexOf(CurrentPrefab(look)))}" : "기지에 들어가는 중...";
            PvpLobby l = PvpLobby.I;
            NetworkManager m = NetworkManager.Singleton;
            string port = m != null && m.NetworkConfig.NetworkTransport is Unity.Netcode.Transports.UTP.UnityTransport t ? t.ConnectionData.Port.ToString() : Net.DefaultPort.ToString();
            string connecting = NetSession.ConnectingTo;
            bool online = m != null && m.IsListening;
            int hostSlot = l != null ? Mathf.Clamp(l.State.hostSlot, 0, Net.MaxSlots - 1) : 0;
            if (connecting != null) _where.text = $"다른 분대에 접속 중... {connecting}";
            else if (!online) _where.text = "오프라인 · 내 기지를 열지 못했습니다";
            else if (l != null && l.IsHost) _where.text = $"내 전진 기지 · 포트 {port}/UDP";
            else _where.text = l != null ? $"{l.NickOf(hostSlot)} 님의 전진 기지" : "전진 기지";

            if (l != null && l.HumanCount > 0)
            {
                var sb = new StringBuilder();
                sb.Append($"<b>분대</b>  사람 {l.HumanCount}/{l.Capacity}\n");
                int mode = l.Mode;
                string choice = l.HasChoice ? PvpMatch.ChoiceLabel(mode, l.Choice) : PvpMatch.ModeMaps[mode];
                sb.Append($"<color=#FFD173>작전 · {PvpMatch.ModeNames[mode]}</color>\n<size=16>{choice}</size>\n\n");
                for (int slot = 0; slot < Net.MaxSlots; slot++)
                {
                    if (!l.Human(slot)) continue;
                    string tag = slot == hostSlot ? " · 호스트" : l.Ready(slot) ? " · 준비" : "";
                    string nick = slot == l.LocalSlot ? $"<color=#FFD173>{l.NickOf(slot)}</color>" : l.NickOf(slot);
                    sb.Append($"{nick}  <size=16>{SurvivorRoster.Get(slot).name}{tag}</size>\n");
                }
                _squad.text = sb.ToString();
            }
            else _squad.text = "";

            if (_joinStatus != null)
                _joinStatus.text = connecting != null ? $"접속 중... {connecting}"
                    : l != null && l.IsHost && online ? $"내 기지는 포트 {port}/UDP 로 열려 있습니다.\n다른 PC 는 이 PC 의 주소:{port} 로 참가합니다."
                    : "참가하면 지금 기지를 떠나 그 분대의 기지로 갑니다.\n접속에 실패하면 내 기지로 돌아옵니다.";
        }

        // ---------------- 개발 ----------------

        public void DevTab(string tab) => ShowTab(tab == "character" ? Tab.Character : tab == "join" ? Tab.Join : Tab.None);
        public void DevSpin(float degrees) => _spin = degrees;

        public string Describe()
        {
            Survivor me = Survivor.Local;
            return $"active={Active} tab={_tab} baseYaw={_baseYaw:F0} spin={_spin:F0} yaw={_yaw:F0} blend={_blendT:F2} " +
                   $"me={(me != null ? $"{me.displayName} yaw={me.transform.eulerAngles.y:F0} lowered={(me.Weapons != null && me.Weapons.IsLowered)}" : "-")} " +
                   $"cam={(_cam != null ? $"{_cam.transform.position:F1} fov={_cam.fieldOfView:F0}" : "-")} look={NetSession.LocalLook}";
        }
    }
}
