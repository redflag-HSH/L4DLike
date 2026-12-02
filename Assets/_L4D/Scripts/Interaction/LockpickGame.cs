using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace L4D
{
    // 락픽 미니게임 (2026-12-01, 조종하는 플레이어 화면만 — SurvivorInventory 가 서버의 "따는 중"을 보고 연다/닫는다)
    //   화면: 견착처럼 어깨 너머로 자물쇠에 줌 (ThirdPersonCamera 조준 리그 + FovOverride). 자물쇠에서 문 안쪽으로 뻗은 파란 봉,
    //         봉에 꽂힌 초록 원판(쐐기 홈 하나 — 팩맨), 봉을 따라 움직이는 노란 피스. 문 너머로 보이게 맨 위 오버레이 카메라(레이어 31)로 그린다
    //   조작 (마우스만): 위 = 피스를 밀어 넣기, 아래 = 당기기, 좌우 = 봉 둘레로 돌리기, 오른쪽 클릭 = 그만두기
    //   규칙: 피스가 원판을 지날 때 홈 안이면 통과(딸깍), 원판 몸통에 닿으면 실패 — 그 원판과 봉이 붉게 → 서버가 약한 피해·소음.
    //         통과한 원판은 멈춤턱 (뒤로 당기면 그 앞에서 멈춤, 실패 없음). 봉 끝까지 가면 성공 → 서버가 연다.
    //   맞거나(피해) 서버가 끝내면(다운·멀어짐 등) 닫힌다. 이미 쓴 락픽은 돌아오지 않는다
    [DefaultExecutionOrder(45)] // PlayerController(입력) 뒤, ThirdPersonCamera(50) 앞 — 카메라 방향·조준 리그를 덮어쓴다
    public class LockpickGame : MonoBehaviour
    {
        public static LockpickGame I { get; private set; }
        public static bool Active => I != null && I._running;
        public static Vector3 LockPoint => I != null ? I._lock : Vector3.zero;
        // 따는 자리: 자물쇠 앞 0.5m, 조금 왼쪽 (오른손이 자물쇠에 닿게) — PlayerController 가 여기로 천천히 다가선다
        public static Vector3 StandPoint => I != null ? I._stand : Vector3.zero;

        const int OverlayLayer = 31;
        // 오버레이 크기 (m, 자물쇠 둘레 월드 공간)
        const float RodLength = 0.6f, RodRadius = 0.007f, DiscRadius = 0.09f, DiscThick = 0.01f;
        const float PieceLen = 0.028f, PieceHalfDeg = 6f, PieceInner = 0.012f, PieceOuter = 0.075f;
        // 마우스 (LookDelta 단위당)
        const float AdvancePerUnit = 0.0016f, TurnPerUnit = 0.55f, MaxAdvanceSpeed = 0.7f;
        const float ZoomFov = 34f;

        SurvivorInventory _inv;
        Interactable _target;
        LockTier _tier;
        bool _running;
        float _endAt = -1f;
        Vector3 _lock, _axis, _stand;
        Quaternion _frame;
        float[] _discZ, _gapDeg;
        bool[] _passed;
        float _gap, _s, _theta;
        int _hitDisc = -1;
        bool _success;

        GameObject _root;
        Transform _piece;
        Transform[] _discs;
        Renderer _rodR, _pieceR;
        Renderer[] _discR;
        Material _blue, _green, _greenFar, _greenDone, _yellow, _yellowHot, _red, _white;
        Camera _overlay, _main;
        int _mainMask;
        ThirdPersonCamera _cam;
        SurvivorHealth _health;
        GUIStyle _style;

        // ---------------- 열기·닫기 ----------------

        public static void Begin(SurvivorInventory inv, Interactable target)
        {
            if (inv == null || !(target is ILockpickable l)) return;
            if (I == null) I = new GameObject("[Lockpick]").AddComponent<LockpickGame>();
            I.Open(inv, target, l);
        }

        // 서버가 끝냄 (결과를 보낸 뒤 붉게/초록으로 잠깐 보여 주는 중이면 무시 — 그 연출이 끝나면 닫힌다)
        public static void EndFromServer()
        {
            if (I != null && I._running && I._endAt < 0f) I.Close();
        }

        void OnDestroy()
        {
            if (_running) Close();
            if (I == this) I = null;
        }

        void Open(SurvivorInventory inv, Interactable target, ILockpickable l)
        {
            if (_running) Close();
            _inv = inv;
            _target = target;
            _tier = l.PickTier;
            _lock = l.LockPoint;
            _running = true;
            _endAt = -1f;
            _hitDisc = -1;
            _success = false;
            _s = 0.03f;
            _theta = Random.Range(0f, 360f);

            // 원판: 봉의 20~85% 에 고르게, 홈 방향은 무작위 (이웃 원판과 40° 넘게 차이 — 돌려야 지나간다)
            int n = Lockpicking.Discs(_tier);
            _gap = Lockpicking.GapDegrees(_tier);
            _discZ = new float[n];
            _gapDeg = new float[n];
            _passed = new bool[n];
            for (int i = 0; i < n; i++)
            {
                _discZ[i] = RodLength * Mathf.Lerp(0.22f, 0.85f, n > 1 ? i / (float)(n - 1) : 0.5f);
                float prev = i > 0 ? _gapDeg[i - 1] : _theta;
                float g;
                int guard = 0;
                do g = Random.Range(0f, 360f);
                while (Mathf.Abs(Mathf.DeltaAngle(g, prev)) < 40f && ++guard < 20);
                _gapDeg[i] = g;
            }

            // 축: 자물쇠 면에 수직으로, 문 안쪽(생존자 반대쪽)으로 곧게 (2026-12-02 사용자 요청 — 처음엔 화면 오른쪽 위로 비스듬히였다).
            // 원판이 거의 정면으로 보여 홈 방향이 시계 바늘처럼 읽힌다 (앞 원판이 뒤 원판을 가리므로 통과한 원판은 작아진다)
            Vector3 me = inv.transform.position;
            Vector3 toLock = _lock - me;
            toLock.y = 0f;
            toLock = toLock.sqrMagnitude > 1e-4f ? toLock.normalized : inv.transform.forward;
            Vector3 f = l.LockAxis;
            f.y = 0f;
            f = f.sqrMagnitude > 1e-4f ? f.normalized : toLock;
            if (Vector3.Dot(f, toLock) < 0f) f = -f;          // 안쪽 = 생존자 반대쪽
            if (Vector3.Dot(f, toLock) < 0.3f) f = toLock;     // 문짝 방향을 못 믿겠으면 (옆에 서 있음) 바라보는 쪽
            Vector3 r = Vector3.Cross(Vector3.up, f);
            _axis = f;
            _stand = new Vector3(_lock.x, me.y, _lock.z) - f * 0.5f - r * 0.12f;
            _frame = Quaternion.LookRotation(_axis, Vector3.up);

            _cam = FindAnyObjectByType<ThirdPersonCamera>();
            _main = _cam != null ? _cam.Cam : Camera.main;
            _health = inv.GetComponent<SurvivorHealth>();
            if (_health != null) _health.Damaged += OnDamaged;
            Build();
            SetupOverlayCamera(true);
            if (_cam != null) _cam.FovOverride = ZoomFov;
        }

        void Close()
        {
            _running = false;
            _endAt = -1f;
            if (_health != null) _health.Damaged -= OnDamaged;
            _health = null;
            SetupOverlayCamera(false);
            if (_cam != null)
            {
                _cam.FovOverride = 0f;
                _cam.SetAiming(false);
                _cam.LookEnabled = true;
            }
            if (_root != null) Destroy(_root);
            _root = null;
        }

        // 맞으면 중단 (자기 실패 피해는 이미 끝나는 중이라 무시)
        void OnDamaged(DamageInfo info)
        {
            if (!_running || _endAt >= 0f) return;
            _inv.SendPickResult(0);
            Close();
        }

        // ---------------- 매 프레임 ----------------

        void Update()
        {
            if (!_running) return;
            if (_inv == null || _target == null)
            {
                Close();
                return;
            }
            if (_endAt >= 0f)
            {
                if (Time.time >= _endAt) Close();
                else UpdateCamera();
                return;
            }
            UpdateCamera();
            if (PauseMenu.BlocksInput) return;

            var input = GameInput.I;
            // 오른쪽 클릭 = 그만두기
            if (input.Pressed(input.Aim))
            {
                _inv.SendPickResult(0);
                Close();
                return;
            }
            Vector2 d = input.LookDelta;
            _theta = Mathf.Repeat(_theta + d.x * TurnPerUnit, 360f);
            float step = Mathf.Clamp(d.y * AdvancePerUnit, -MaxAdvanceSpeed * Time.deltaTime, MaxAdvanceSpeed * Time.deltaTime);
            Advance(step);
            UpdateVisuals();
        }

        // 피스를 봉을 따라 옮긴다: 앞으로 가다 원판을 지나면 홈 판정, 뒤로는 마지막으로 통과한 원판 앞까지 (멈춤턱)
        void Advance(float step)
        {
            if (step < 0f)
            {
                float stop = 0.03f;
                for (int i = 0; i < _discZ.Length; i++)
                    if (_passed[i]) stop = _discZ[i] + DiscThick * 0.5f + PieceLen * 0.5f + 0.002f;
                _s = Mathf.Max(stop, _s + step);
                return;
            }
            float next = _s + step;
            for (int i = 0; i < _discZ.Length; i++)
            {
                if (_passed[i]) continue;
                float face = _discZ[i] - DiscThick * 0.5f - PieceLen * 0.5f; // 피스 앞면이 원판에 닿는 자리
                if (_s <= face && next > face)
                {
                    if (Aligned(i))
                    {
                        _passed[i] = true;
                        if (Sfx.Bank != null && Sfx.Bank.lockpickTick != null) Sfx.Play(Sfx.Bank.lockpickTick, _lock, 1f, Random.Range(0.95f, 1.08f), true);
                    }
                    else
                    {
                        _s = face;
                        Fail(i);
                        return;
                    }
                }
            }
            _s = next;
            if (_s >= RodLength - PieceLen * 0.5f)
            {
                _s = RodLength - PieceLen * 0.5f;
                Succeed();
            }
        }

        bool Aligned(int i) => Mathf.Abs(Mathf.DeltaAngle(_theta, _gapDeg[i])) + PieceHalfDeg <= _gap * 0.5f;

        void Fail(int disc)
        {
            _hitDisc = disc;
            _endAt = Time.time + 0.9f;
            _inv.SendPickResult(2);
            UpdateVisuals();
        }

        void Succeed()
        {
            _success = true;
            _endAt = Time.time + 0.45f;
            _inv.SendPickResult(1);
            UpdateVisuals();
        }

        // 카메라: 어깨 너머 조준 리그 + 줌, 자물쇠와 봉 가운데를 본다 (마우스 시점은 막음 — 마우스는 미니게임)
        void UpdateCamera()
        {
            if (_cam == null) return;
            _cam.LookEnabled = false;
            _cam.SetAiming(true);
            Vector3 look = _lock + _axis * (RodLength * 0.42f);
            Vector3 eye = _cam.transform.position;
            Vector3 to = look - eye;
            if (to.sqrMagnitude < 1e-4f) return;
            Quaternion want = Quaternion.LookRotation(to);
            Vector3 e = want.eulerAngles;
            float k = 1f - Mathf.Exp(-8f * Time.deltaTime);
            _cam.Yaw = Mathf.LerpAngle(_cam.Yaw, e.y, k);
            _cam.Pitch = Mathf.LerpAngle(_cam.Pitch, Mathf.DeltaAngle(0f, e.x), k);
        }

        void LateUpdate()
        {
            if (!_running || _overlay == null || _main == null) return;
            _overlay.fieldOfView = _main.fieldOfView;
            _overlay.nearClipPlane = 0.01f;
        }

        // ---------------- 그리기 ----------------

        void SetupOverlayCamera(bool on)
        {
            if (_main == null) return;
            var mainData = _main.GetUniversalAdditionalCameraData();
            if (on)
            {
                if (_overlay == null)
                {
                    var go = new GameObject("LockpickOverlayCamera");
                    go.transform.SetParent(_main.transform, false);
                    _overlay = go.AddComponent<Camera>();
                    _overlay.cullingMask = 1 << OverlayLayer;
                    _overlay.clearFlags = CameraClearFlags.Depth;
                    var data = _overlay.GetUniversalAdditionalCameraData();
                    data.renderType = CameraRenderType.Overlay;
                    data.renderPostProcessing = false;
                    data.renderShadows = false;
                }
                _overlay.gameObject.SetActive(true);
                if (mainData != null && !mainData.cameraStack.Contains(_overlay)) mainData.cameraStack.Add(_overlay);
                _mainMask = _main.cullingMask;
                _main.cullingMask &= ~(1 << OverlayLayer);
            }
            else if (_overlay != null)
            {
                if (mainData != null) mainData.cameraStack.Remove(_overlay);
                _overlay.gameObject.SetActive(false);
                _main.cullingMask |= _mainMask & (1 << OverlayLayer);
            }
        }

        // 반투명 홀로그램 (2026-12-02 사용자 요청 — 처음엔 불투명이라 화면을 덮어씌우는 느낌): URP Particles/Unlit 알파 블렌딩
        // (손전등 빛줄기가 같은 변형을 써서 빌드에 들어 있다). 깊이는 쓰지 않고 물체마다 뒤에서 앞으로 그린다
        static Material Mat(Color c)
        {
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
            if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
            var m = new Material(sh);
            m.SetFloat("_Surface", 1f); // Transparent
            m.SetFloat("_Blend", 0f);   // Alpha
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_SrcBlendAlpha", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_DstBlendAlpha", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetFloat("_ZWrite", 0f);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            m.SetColor("_BaseColor", c);
            m.color = c;
            return m;
        }

        void Build()
        {
            if (_blue == null)
            {
                _blue = Mat(new Color(0.25f, 0.5f, 1f, 0.6f));
                _green = Mat(new Color(0.3f, 0.95f, 0.65f, 0.55f));
                _greenFar = Mat(new Color(0.2f, 0.7f, 0.5f, 0.22f));
                _greenDone = Mat(new Color(0.2f, 0.6f, 0.45f, 0.25f));
                _yellow = Mat(new Color(1f, 0.86f, 0.15f, 0.85f));
                _yellowHot = Mat(new Color(1f, 1f, 0.75f, 0.95f));
                _red = Mat(new Color(1f, 0.18f, 0.12f, 0.7f));
                _white = Mat(new Color(0.85f, 1f, 0.9f, 0.7f));
            }
            _root = new GameObject("LockpickOverlay");
            _root.transform.SetPositionAndRotation(_lock, _frame);

            // 봉 (내장 원기둥: 높이 2·반지름 0.5, y 축 → z 축으로 눕힌다)
            var rod = new GameObject("Rod");
            rod.transform.SetParent(_root.transform, false);
            rod.transform.localPosition = new Vector3(0f, 0f, RodLength * 0.5f);
            rod.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            rod.transform.localScale = new Vector3(RodRadius * 2f, RodLength * 0.5f, RodRadius * 2f);
            rod.AddComponent<MeshFilter>().sharedMesh = Resources.GetBuiltinResource<Mesh>("Cylinder.fbx");
            _rodR = MakeRenderer(rod, _blue);

            // 원판 (홈 = 로컬 +x 방향 쐐기 — 원판을 z 축으로 돌려 홈 방향을 맞춘다)
            Mesh pie = Sector(_gap * 0.5f, 360f - _gap * 0.5f, 0f, DiscRadius, -DiscThick * 0.5f, DiscThick * 0.5f, 48);
            _discs = new Transform[_discZ.Length];
            _discR = new Renderer[_discZ.Length];
            for (int i = 0; i < _discZ.Length; i++)
            {
                var d = new GameObject("Disc" + i);
                d.transform.SetParent(_root.transform, false);
                d.transform.localPosition = new Vector3(0f, 0f, _discZ[i]);
                d.transform.localRotation = Quaternion.Euler(0f, 0f, _gapDeg[i]);
                d.AddComponent<MeshFilter>().sharedMesh = pie;
                _discR[i] = MakeRenderer(d, _green);
                _discs[i] = d.transform;
            }

            // 피스 (작은 쐐기 — 봉에서 바깥으로)
            var p = new GameObject("Piece");
            p.transform.SetParent(_root.transform, false);
            p.AddComponent<MeshFilter>().sharedMesh = Sector(-PieceHalfDeg, PieceHalfDeg, PieceInner, PieceOuter, -PieceLen * 0.5f, PieceLen * 0.5f, 4);
            _pieceR = MakeRenderer(p, _yellow);
            _piece = p.transform;
            UpdateVisuals();
        }

        static Renderer MakeRenderer(GameObject go, Material m)
        {
            go.layer = OverlayLayer;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return r;
        }

        void UpdateVisuals()
        {
            if (_root == null) return;
            _piece.localPosition = new Vector3(0f, 0f, _s);
            _piece.localRotation = Quaternion.Euler(0f, 0f, _theta);
            bool failed = _hitDisc >= 0;
            _rodR.sharedMaterial = failed ? _red : _success ? _white : _blue;
            int next = -1;
            for (int i = 0; i < _discR.Length; i++)
            {
                if (next < 0 && !_passed[i]) next = i;
                // 다음에 지날 원판만 밝게, 그 뒤 원판은 어둡게 (정면으로 겹쳐 보여도 구분되게)
                _discR[i].sharedMaterial = i == _hitDisc ? _red : _success ? _white : _passed[i] ? _greenDone : i == next ? _green : _greenFar;
                // 통과한 원판은 작게 (정면으로 보면 앞 원판이 다음 원판을 가린다)
                float k = _passed[i] && i != _hitDisc && !_success ? 0.3f : 1f;
                _discs[i].localScale = new Vector3(k, k, 1f);
            }
            // 다음 원판의 홈에 맞으면 피스가 밝아진다
            _pieceR.sharedMaterial = !failed && next >= 0 && Aligned(next) ? _yellowHot : _yellow;
        }

        // 고리 조각 프리즘 (각도 a0→a1 도, 반지름 r0~r1, z0~z1) — 원판(팩맨)과 피스(쐐기)
        static Mesh Sector(float a0, float a1, float r0, float r1, float z0, float z1, int seg)
        {
            var v = new List<Vector3>();
            var t = new List<int>();
            int n = Mathf.Max(1, seg);
            for (int i = 0; i <= n; i++)
            {
                float a = Mathf.Lerp(a0, a1, i / (float)n) * Mathf.Deg2Rad;
                Vector3 dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                v.Add(dir * r0 + Vector3.forward * z0); // 0 안 앞
                v.Add(dir * r1 + Vector3.forward * z0); // 1 밖 앞
                v.Add(dir * r0 + Vector3.forward * z1); // 2 안 뒤
                v.Add(dir * r1 + Vector3.forward * z1); // 3 밖 뒤
            }
            for (int i = 0; i < n; i++)
            {
                int a = i * 4, b = (i + 1) * 4;
                Quad(t, a + 0, a + 1, b + 1, b + 0);   // 앞면
                Quad(t, a + 2, b + 2, b + 3, a + 3);   // 뒷면
                Quad(t, a + 1, a + 3, b + 3, b + 1);   // 바깥 둘레
                if (r0 > 0f) Quad(t, a + 0, b + 0, b + 2, a + 2); // 안쪽 둘레
            }
            int e = n * 4;
            Quad(t, 0, 2, 3, 1);           // 시작 쪽 단면 (홈 벽)
            Quad(t, e + 0, e + 1, e + 3, e + 2); // 끝 쪽 단면
            var m = new Mesh { name = "LockpickSector" };
            m.SetVertices(v);
            m.SetTriangles(t, 0);
            m.RecalculateNormals();
            m.RecalculateBounds();
            return m;
        }

        // 양면으로 (언릿이라 감김 방향에 상관없이 보이게)
        static void Quad(List<int> t, int a, int b, int c, int d)
        {
            t.Add(a); t.Add(b); t.Add(c);
            t.Add(a); t.Add(c); t.Add(d);
            t.Add(a); t.Add(c); t.Add(b);
            t.Add(a); t.Add(d); t.Add(c);
        }

        // 조작 안내 (화면 아래)
        void OnGUI()
        {
            if (!_running) return;
            if (_style == null)
            {
                _style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = Mathf.RoundToInt(Screen.height * 0.024f), richText = true };
                if (GameDatabase.I != null && GameDatabase.I.uiFont != null) _style.font = GameDatabase.I.uiFont;
            }
            int passed = 0;
            foreach (bool b in _passed) if (b) passed++;
            string state = _hitDisc >= 0 ? "<color=#ff5a4a>실패 — 픽이 튕겼다</color>"
                : _success ? "<color=#a8ffcf>열렸다!</color>"
                : $"{Lockpicking.TierName(_tier)} · 원판 {passed}/{_passed.Length} · 남은 락픽 {(_inv != null ? _inv.Lockpicks : 0)}";
            string help = "마우스 ↑ 밀어 넣기 · ↓ 당기기 · ←→ 돌리기 · 우클릭 그만두기";
            var r = new Rect(0f, Screen.height * 0.80f, Screen.width, Screen.height * 0.05f);
            GUI.color = new Color(0f, 0f, 0f, 0.6f);
            GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), state, _style);
            GUI.Label(new Rect(r.x + 2f, r.y + 2f + r.height, r.width, r.height), help, _style);
            GUI.color = Color.white;
            GUI.Label(r, state, _style);
            GUI.Label(new Rect(r.x, r.y + r.height, r.width, r.height), help, _style);
        }

        // 개발: 지금 상태 (DevTools.Lockpick)
        public string Describe()
        {
            if (!_running) return "closed";
            var sb = new System.Text.StringBuilder($"tier={_tier} gap={_gap:F0} s={_s:F3}/{RodLength} theta={_theta:F0} hit={_hitDisc} success={_success} discs=");
            for (int i = 0; i < _discZ.Length; i++) sb.Append($"[z={_discZ[i]:F2} gap={_gapDeg[i]:F0} passed={_passed[i]}]");
            return sb.ToString();
        }

        // 개발: 다음 원판 홈에 피스를 맞춘다 (DevTools.Lockpick align)
        public void DevAlign()
        {
            if (!_running) return;
            for (int i = 0; i < _passed.Length; i++)
                if (!_passed[i])
                {
                    _theta = _gapDeg[i];
                    UpdateVisuals();
                    return;
                }
        }
    }
}
