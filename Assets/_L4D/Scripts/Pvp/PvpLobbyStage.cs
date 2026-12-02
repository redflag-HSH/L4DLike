using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 로비 무대 (전진 기지, 각 피어 로컬 — PvpLobby 의 복제 상태만 읽는다).
    //   걸어 다니는 기지(씬에 GameFlow 가 있으면): 사람은 각자 생존자로 걸어 다니고, 여기서는 봇(AI 분대원)만 헬기 앞 대기 분대로 세운다.
    //   카메라는 플레이어 카메라 그대로(무대가 움직이지 않음), 이름표는 대기 분대 + 다른 플레이어 머리 위. 기지가 없는 옛 로비면 모두 정렬 + 고정 카메라 연출.
    //   분대 정렬: 경기에 나가는 슬롯마다 생존자 모델(LobbyOperator)을 자리(spots)에 세운다 — 팀전 = 알파 왼쪽 / 브라보 오른쪽, 개인전 = 앞 절반 / 뒤 절반.
    //   준비하면 총을 들고, 새로 들어온 사람은 천막 입구에서 걸어 나오고, 나간 자리는 천막으로 걸어 들어가 사라진다. 팀을 바꾸면 반대쪽으로 걸어간다.
    //   머리 위 이름표(캐릭터·닉네임·준비 상태, 팀 색) + 발밑 고리(팀 색, 준비하면 밝게)
    //   카메라: 천천히 흔들리고, 시작 카운트다운 동안 앞으로 다가가며 헬기 로터가 돌기 시작한다. 2D 앰비언스·잔잔한 음악
    [DefaultExecutionOrder(130)]
    public class PvpLobbyStage : MonoBehaviour
    {
        public const int SpotsPerSide = 4;

        [Tooltip("분대원 자리 (0~3 = 왼쪽 무리, 4~7 = 오른쪽 무리 — 무리 안 순서 = 앞 안쪽 · 앞 바깥 · 뒤 안쪽 · 뒤 바깥). 방향 = 그 자리에서 볼 쪽")]
        public Transform[] spots = new Transform[Net.MaxSlots];
        [Tooltip("자리 발밑 고리 (spots 순서, 발광 머티리얼 — 색은 MaterialPropertyBlock)")]
        public Renderer[] rings = new Renderer[Net.MaxSlots];
        [Tooltip("새 분대원이 걸어 나오고, 떠나는 분대원이 사라지는 곳 (천막 입구)")]
        public Transform entrance;
        public Camera cam;
        [Tooltip("카메라가 보는 점")]
        public Transform camLook;
        [Tooltip("시작 카운트다운 동안 돌기 시작하는 헬기 로터")]
        public Spinner heliRotor;
        [Tooltip("슬롯별로 들고 있는 무기 (장식)")]
        public WeaponData[] displayWeapons = new WeaponData[Net.MaxSlots];
        [Range(0f, 1f)] public float ambienceVolume = 0.55f;
        [Range(0f, 1f)] public float musicVolume = 0.32f;

        class Plate
        {
            public RectTransform root;
            public CanvasGroup group;
            public Text name, sub, status;
            public Image strip, statusBg;
        }

        readonly LobbyOperator[] _ops = new LobbyOperator[Net.MaxSlots];
        readonly int[] _spotOf = new int[Net.MaxSlots];
        readonly Plate[] _plates = new Plate[Net.MaxSlots];
        readonly System.Collections.Generic.List<LobbyOperator> _leaving = new System.Collections.Generic.List<LobbyOperator>();
        MaterialPropertyBlock _mpb;
        Canvas _canvas;
        Vector3 _camPos;
        Quaternion _camRot;
        float _camFov, _push, _heliSpin;
        bool _placed;
        // 걸어 다니는 기지 (씬에 GameFlow 가 있음)
        bool _walkable;
        Canvas _skyCanvas;
        int _heliHandle;
        AudioSource _ambience, _music;

        public LobbyOperator Operator(int slot) => slot >= 0 && slot < _ops.Length ? _ops[slot] : null;

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"placed={_placed} push={_push:F2} heli={_heliSpin:F0}");
            for (int i = 0; i < _ops.Length; i++)
                if (_ops[i] != null) sb.Append($"\n slot{i} spot={_spotOf[i]} pos={_ops[i].transform.position:F2} {_ops[i].Info}");
            sb.Append($"\n leaving={_leaving.Count}");
            return sb.ToString();
        }

        void Start()
        {
            _mpb = new MaterialPropertyBlock();
            _walkable = FindAnyObjectByType<GameFlow>() != null;
            if (cam == null) cam = Camera.main;
            if (cam != null)
            {
                _camPos = cam.transform.position;
                _camRot = cam.transform.rotation;
                _camFov = cam.fieldOfView;
            }
            for (int i = 0; i < _spotOf.Length; i++) _spotOf[i] = -1;
            BuildPlates();
            BuildSky();
            SoundBank bank = GameDatabase.I != null ? GameDatabase.I.sounds : null;
            if (bank != null)
            {
                _ambience = Loop2D("Ambience", bank.ambience);
                _music = Loop2D("Music", bank.musicCalm);
            }
        }

        AudioSource Loop2D(string name, AudioClip clip)
        {
            if (clip == null) return null;
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var a = go.AddComponent<AudioSource>();
            a.clip = clip;
            a.loop = true;
            a.spatialBlend = 0f;
            a.playOnAwake = false;
            a.volume = 0f;
            a.time = Random.Range(0f, clip.length * 0.5f);
            a.Play();
            return a;
        }

        void OnDestroy()
        {
            if (_heliHandle != 0) Sfx.Stop(_heliHandle, 0.2f);
        }

        // ---------------- 하늘 ----------------

        [Header("Sky (해 질 녘)")]
        public Color skyGlow = new Color(0.86f, 0.47f, 0.3f);
        public Color skyRose = new Color(0.5f, 0.3f, 0.34f);
        public Color skyMid = new Color(0.22f, 0.19f, 0.3f);
        public Color skyTop = new Color(0.06f, 0.075f, 0.14f);

        RawImage _sky;
        const float SkyRange = 50f; // 텍스처가 덮는 고도 범위 (±도)

        // 카메라 뒤 먼 평면에 그리는 그라데이션 하늘 (Screen Space - Camera 캔버스 = 모든 물체 뒤, 후처리도 받음).
        // 지평선 아래 = 안개 색 (안개에 묻힌 먼 언덕과 이어짐), 바로 위 = 노을빛 → 장밋빛 → 보라 → 짙은 남색
        void BuildSky()
        {
            if (cam == null) return;
            var go = new GameObject("Sky", typeof(Canvas));
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = cam;
            canvas.planeDistance = cam.farClipPlane * 0.97f;
            _skyCanvas = canvas;
            canvas.sortingOrder = -100;
            const int h = 256;
            var tex = new Texture2D(1, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "LobbySky" };
            Color fog = RenderSettings.fogColor;
            for (int y = 0; y < h; y++)
            {
                float e = Mathf.Lerp(-SkyRange, SkyRange, y / (h - 1f)); // 고도 (도)
                Color c;
                if (e < 0f) c = fog;
                else if (e < 1.2f) c = Color.Lerp(fog, skyGlow, e / 1.2f);
                else if (e < 7f) c = Color.Lerp(skyGlow, skyRose, (e - 1.2f) / 5.8f);
                else if (e < 18f) c = Color.Lerp(skyRose, skyMid, (e - 7f) / 11f);
                else c = Color.Lerp(skyMid, skyTop, Mathf.Clamp01((e - 18f) / 30f));
                tex.SetPixel(0, y, c);
            }
            tex.Apply();
            _sky = UIKit.Rect(go.transform, "Gradient", Vector2.zero, Vector2.zero).gameObject.AddComponent<RawImage>();
            _sky.texture = tex;
            _sky.raycastTarget = false;
            _sky.rectTransform.anchorMin = Vector2.zero;
            _sky.rectTransform.anchorMax = Vector2.one;
        }

        // 화면 위·아래 끝의 고도에 맞춰 텍스처 구간을 고른다 (카메라가 흔들리고 다가가도 지평선이 제자리)
        void UpdateSky()
        {
            if (_sky == null || cam == null) return;
            // 플레이어 카메라는 안개로 시야 거리를 바꾼다 (ThirdPersonCamera.fogFarClip) → 하늘 평면을 그 안쪽에
            if (_skyCanvas != null) _skyCanvas.planeDistance = cam.farClipPlane * 0.95f;
            float pitchUp = -Mathf.DeltaAngle(0f, cam.transform.eulerAngles.x);
            float half = cam.fieldOfView * 0.5f;
            float bottom = pitchUp - half, top = pitchUp + half;
            _sky.uvRect = new Rect(0f, (bottom + SkyRange) / (2f * SkyRange), 1f, (top - bottom) / (2f * SkyRange));
        }

        // ---------------- 이름표 ----------------

        void BuildPlates()
        {
            _canvas = UIKit.CreateCanvas(transform, "Nameplates", 5);
            Destroy(_canvas.GetComponent<GraphicRaycaster>());
            for (int i = 0; i < _plates.Length; i++)
            {
                var p = new Plate();
                // 머리 위 점 = 판 아래 가운데 (pivot), 자식 좌표는 판 가운데(32px 위) 기준
                p.root = UIKit.Rect(_canvas.transform, $"Plate{i}", Vector2.zero, new Vector2(140f, 64f));
                p.root.anchorMin = p.root.anchorMax = Vector2.zero;
                p.root.pivot = new Vector2(0.5f, 0f);
                p.group = p.root.gameObject.AddComponent<CanvasGroup>();
                p.group.blocksRaycasts = false;
                p.name = UIKit.Label(p.root, "", new Vector2(0f, 24f), new Vector2(180f, 26f), 21, UIKit.Bold, Color.white);
                p.name.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.9f);
                p.sub = UIKit.Label(p.root, "", new Vector2(0f, 6f), new Vector2(180f, 18f), 14, UIKit.Title, new Color(1f, 1f, 1f, 0.8f));
                p.sub.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.9f);
                p.strip = UIKit.Panel(p.root, new Vector2(0f, -7f), new Vector2(70f, 3f), Color.white, "Strip");
                p.strip.raycastTarget = false;
                p.statusBg = UIKit.Panel(p.root, new Vector2(0f, -20f), new Vector2(84f, 19f), new Color(0f, 0f, 0f, 0.62f), "StatusBg");
                p.statusBg.raycastTarget = false;
                p.status = UIKit.Label(p.statusBg.transform, "", Vector2.zero, new Vector2(84f, 19f), 14, UIKit.Title, Color.white);
                p.root.gameObject.SetActive(false);
                _plates[i] = p;
            }
        }

        // ---------------- 매 프레임 ----------------

        void LateUpdate()
        {
            PvpLobby l = PvpLobby.I;
            Unity.Netcode.NetworkManager m = Unity.Netcode.NetworkManager.Singleton;
            bool valid = l != null && (l.IsSpawned || m == null || !m.IsListening) && l.HumanCount > 0;
            if (valid) UpdateSquad(l);
            UpdateLeaving();
            UpdateRings(valid ? l : null);
            UpdateCamera(valid ? l : null);
            UpdatePlates(valid ? l : null);
            UpdateSky();
            UpdateAudio();
        }

        void UpdateSquad(PvpLobby l)
        {
            int cap = l.Slots; // 이 방식에서 경기에 나가는 자리 (협동 4)
            bool teams = l.TeamMode;
            // 자리 배정: 경기에 나가는 슬롯만 무리 안에서 앞부터 채운다 (로비 화면의 열 순서와 같음)
            int n0 = 0, n1 = 0;
            for (int slot = 0; slot < Net.MaxSlots; slot++)
            {
                _spotOf[slot] = -1;
                if (slot >= cap || !l.Plays(slot)) continue;
                if (_walkable && l.Human(slot)) continue; // 사람은 자기 생존자로 걸어 다닌다
                int col = teams ? l.TeamOf(slot) : (slot < (cap + 1) / 2 ? 0 : 1);
                int idx = col == 0 ? n0++ : n1++;
                if (idx < SpotsPerSide) _spotOf[slot] = col * SpotsPerSide + idx;
            }

            GameDatabase db = GameDatabase.I;
            for (int slot = 0; slot < Net.MaxSlots; slot++)
            {
                int spot = _spotOf[slot];
                Transform t = spot >= 0 && spot < spots.Length ? spots[spot] : null;
                LobbyOperator op = _ops[slot];
                if (t == null)
                {
                    if (op != null) Dismiss(slot);
                    continue;
                }
                bool ready = l.Ready(slot) || !l.Human(slot);
                if (op == null)
                {
                    GameObject model = db != null && db.survivorModels != null && db.survivorModels.Length > 0 ? db.survivorModels[slot % db.survivorModels.Length] : null;
                    WeaponData weapon = DisplayWeapon(slot);
                    // 처음 들어왔을 땐 바로 자리에, 그 뒤에 들어온 사람은 천막 입구에서 걸어 나온다
                    Vector3 from = _placed && entrance != null ? entrance.position : t.position;
                    float yaw = _placed && entrance != null ? entrance.eulerAngles.y : t.eulerAngles.y;
                    op = LobbyOperator.Create(transform, $"Operator{slot}", model, weapon, from, yaw, slot + 1);
                    if (op == null) continue;
                    op.ready = ready;
                    op.SnapStance();
                    _ops[slot] = op;
                    if (_placed && Sfx.Bank != null) Sfx.Play(Sfx.Bank.footstep, from, 0.6f);
                }
                WeaponData held = DisplayWeapon(slot);
                if (op.ready != ready && held != null && held.sounds != null && held.sounds.draw != null)
                    Sfx.Play(held.sounds.draw, op.transform.position + Vector3.up * 1.3f, 0.6f);
                op.ready = ready;
                op.GoTo(t.position, t.eulerAngles.y);
            }
            _placed = true;
        }

        WeaponData DisplayWeapon(int slot) => slot < displayWeapons.Length ? displayWeapons[slot] : null;

        void Dismiss(int slot)
        {
            LobbyOperator op = _ops[slot];
            _ops[slot] = null;
            if (op == null) return;
            if (entrance == null) { Destroy(op.gameObject); return; }
            op.ready = false;
            op.Leave(entrance.position);
            _leaving.Add(op);
        }

        void UpdateLeaving()
        {
            for (int i = _leaving.Count - 1; i >= 0; i--)
            {
                LobbyOperator op = _leaving[i];
                if (op == null) { _leaving.RemoveAt(i); continue; }
                if (op.Arrived)
                {
                    Destroy(op.gameObject);
                    _leaving.RemoveAt(i);
                }
            }
        }

        void UpdateRings(PvpLobby l)
        {
            if (_mpb == null) return;
            for (int spot = 0; spot < rings.Length; spot++)
            {
                Renderer r = rings[spot];
                if (r == null) continue;
                int slot = -1;
                for (int s = 0; s < Net.MaxSlots; s++)
                    if (_spotOf[s] == spot) { slot = s; break; }
                Color c;
                float glow;
                if (l == null || slot < 0)
                {
                    c = new Color(0.35f, 0.35f, 0.35f);
                    glow = 0.15f;
                }
                else
                {
                    c = l.TeamMode ? GameRules.TeamColors[l.TeamOf(slot)] : SurvivorRoster.Get(slot).color;
                    bool ready = l.Ready(slot) || !l.Human(slot);
                    glow = ready ? 1.6f + 0.25f * Mathf.Sin(Time.time * 2.4f + slot) : 0.55f;
                }
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor("_BaseColor", c * 0.6f);
                _mpb.SetColor("_EmissionColor", c * glow);
                r.SetPropertyBlock(_mpb);
            }
        }

        void UpdateCamera(PvpLobby l)
        {
            float dt = Time.deltaTime;
            bool counting = l != null && l.Counting;
            float total = l != null ? Mathf.Max(0.1f, l.countdown) : 3f;
            float want = counting ? Mathf.Clamp01(1f - l.CountdownLeft / total) : 0f;
            _push = counting ? Mathf.Max(_push, want) : Mathf.MoveTowards(_push, 0f, dt * 0.8f);
            float e = Mathf.SmoothStep(0f, 1f, _push);

            // 옛 로비(고정 카메라): 천천히 흔들리고 카운트다운 동안 다가간다. 걸어 다니는 기지는 플레이어 카메라 그대로
            if (!_walkable && cam != null)
            {
                float t = Time.unscaledTime;
                Vector3 right = _camRot * Vector3.right, fwd = _camRot * Vector3.forward;
                Vector3 pos = _camPos + right * (0.28f * Mathf.Sin(t * 0.085f)) + Vector3.up * (0.06f * Mathf.Sin(t * 0.13f + 1.3f)) + fwd * (1.5f * e);
                Vector3 look = camLook != null ? camLook.position : _camPos + fwd * 8f;
                look += right * (0.12f * Mathf.Sin(t * 0.07f + 0.6f)) + Vector3.up * (0.04f * Mathf.Sin(t * 0.11f));
                cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
                cam.fieldOfView = _camFov - 4f * e;
            }

            // 출격: 카운트다운 동안 헬기 로터가 돌기 시작하고 소리가 커진다
            float spinWant = counting ? Mathf.Lerp(60f, 900f, e * e) : 0f;
            _heliSpin = Mathf.MoveTowards(_heliSpin, spinWant, dt * (counting ? 600f : 250f));
            if (heliRotor != null) heliRotor.speed = _heliSpin;
            if (counting && _heliHandle == 0 && heliRotor != null && Sfx.Bank != null && Sfx.Bank.heliRotor != null)
                _heliHandle = Sfx.Loop(Sfx.Bank.heliRotor, heliRotor.transform, 0.55f, false, true, GameSettings.Bus.Ambience);
            else if (!counting && _heliHandle != 0)
            {
                Sfx.Stop(_heliHandle, 1.2f);
                _heliHandle = 0;
            }
        }

        void UpdatePlates(PvpLobby l)
        {
            if (_canvas == null) return;
            float scale = _canvas.scaleFactor > 0f ? _canvas.scaleFactor : 1f;
            int me = l != null ? l.LocalSlot : -1;
            for (int slot = 0; slot < _plates.Length; slot++)
            {
                Plate p = _plates[slot];
                // 머리 위 점: 대기 분대원(봇) 또는 걸어 다니는 다른 플레이어 (내 생존자는 표시 안 함)
                Vector3 head = Vector3.zero;
                bool show = false;
                LobbyOperator op = _ops[slot];
                if (op != null && op.Head != null) { head = op.Head.position + Vector3.up * 0.26f; show = true; }
                else if (_walkable && l != null && l.Human(slot))
                {
                    Survivor s = Survivor.BySlot(slot);
                    if (s != null && !s.IsMine)
                    {
                        SurvivorModel model = s.GetComponentInChildren<SurvivorModel>();
                        Transform bone = model != null ? model.Head : null;
                        head = bone != null ? bone.position + Vector3.up * 0.26f : s.transform.position + Vector3.up * 2.05f;
                        show = true;
                    }
                }
                show &= l != null && cam != null && (!l.Counting || _walkable) && !PvpLobbyUI.PanelOpen; // 로비 메뉴가 열리면 숨김
                Vector3 sp = Vector3.zero;
                float alpha = 1f, size = 1f;
                if (show)
                {
                    sp = cam.WorldToScreenPoint(head);
                    float dist = Vector3.Distance(cam.transform.position, head);
                    alpha = _walkable ? Mathf.Clamp01((32f - dist) / 10f) : 1f; // 멀면 흐려지다 사라짐
                    size = _walkable ? Mathf.Clamp(8f / Mathf.Max(dist, 0.1f), 0.5f, 1f) : 1f; // 멀면 작게 (대기 분대 이름표가 겹치지 않게)
                    show = sp.z > 0.1f && alpha > 0.02f;
                }
                p.root.gameObject.SetActive(show);
                if (!show) continue;
                p.root.anchoredPosition = new Vector2(sp.x, sp.y) / scale;
                p.root.localScale = Vector3.one * size;
                p.group.alpha = alpha;
                bool human = l.Human(slot);
                bool teams = l.TeamMode;
                Color team = teams ? GameRules.TeamColors[l.TeamOf(slot)] : SurvivorRoster.Get(slot).color;
                p.name.text = SurvivorRoster.Get(slot).name + (slot == me ? "  ◀ 나" : "");
                p.name.color = slot == me ? UIKit.AccentColor : Color.white;
                // 사람 = 이름 + 닉네임, 봇 = 이름만 (닉네임 줄을 비우고 이름을 내린다)
                p.sub.text = human ? l.NickOf(slot) : "";
                p.name.rectTransform.anchoredPosition = new Vector2(0f, human ? 24f : 10f);
                p.strip.color = team;
                if (human && slot == l.State.hostSlot) { p.status.text = "호스트"; p.status.color = UIKit.AccentColor; }
                else if (!human) { p.status.text = "AI 분대원"; p.status.color = new Color(1f, 1f, 1f, 0.6f); }
                else if (l.Ready(slot)) { p.status.text = "준비 완료"; p.status.color = new Color(0.55f, 1f, 0.55f); }
                else { p.status.text = "대기 중"; p.status.color = new Color(1f, 0.75f, 0.5f); }
            }
        }

        void UpdateAudio()
        {
            if (_ambience != null) _ambience.volume = ambienceVolume * GameSettings.Ambience;
            if (_music != null) _music.volume = musicVolume * GameSettings.Music * (1f - 0.6f * _push);
        }
    }
}
