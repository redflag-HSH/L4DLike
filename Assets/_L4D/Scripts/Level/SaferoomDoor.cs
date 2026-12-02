using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 세이프룸 문 (+ 열쇠로 잠긴 문): E 로 여닫는다. 닫혀 있으면 NavMesh 를 막아 좀비가 들어오지 못한다.
    // 열쇠 잠금 (2026-12-01): requiredKey 가 있으면 그 열쇠(KeyPickup)를 지닌 사람만 연다 — 문구 "잠김 — 빨간 열쇠 필요",
    //   열쇠 없이 E = 손잡이 덜컥 + 그 사람에게만 안내, 열쇠로 E = 자물쇠 풀림 소리 → 0.45초 뒤 열림 (consumeKey 면 열쇠 사라짐). 한 번 풀리면 계속 풀림
    // 락픽 (2026-12-01): 열쇠가 없어도 락픽(소모품)이 있으면 E = 락픽 미니게임 (lockpickable, LockTier.Door — 원판 4·홈 30°), 성공하면 열쇠로 연 것과 같다.
    // 네트워크: 열림/잠김/열쇠 잠김은 서버 권한(복제). 문짝 회전·여닫는 소리·자물쇠 판은 각 피어가 상태 변화를 보고 재생한다.
    public class SaferoomDoor : Interactable, ILockpickable
    {
        public Transform leaf;        // 경첩 기준으로 회전하는 문짝
        public float openAngle = 100f;
        public float swingSpeed = 240f;
        public bool startOpen;

        [Header("열쇠 잠금 (0 = 없음)")]
        [Tooltip("KeyCatalog 번호 — 이 열쇠를 지닌 사람만 연다 (1 빨강 · 2 파랑 · 3 노랑 · 4 초록 · 5 보안 카드키)")]
        public byte requiredKey;
        [Tooltip("열면 열쇠가 사라진다 (같은 열쇠로 여러 문을 열려면 끔)")]
        public bool consumeKey = true;
        [Tooltip("자물쇠 판 (열쇠 색) — 풀리면 숨김")]
        public GameObject lockVisual;
        [Tooltip("열쇠가 없어도 락픽으로 딸 수 있다 (열쇠 잠금일 때만)")]
        public bool lockpickable = true;
        public LockTier pickTier = LockTier.Door;

        readonly NetworkVariable<bool> _open = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _locked = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _keyLocked = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        float _openAt = -1f;   // 서버: 자물쇠를 푼 뒤 열리는 시각
        bool _shownKeyLock;

        public bool IsOpen => _open.Value;
        // 열쇠가 있어야 열리는 상태 (복제)
        public bool KeyLocked => _keyLocked.Value;
        public string KeyName => KeyCatalog.Name(requiredKey);
        // 잠긴 문 (도착 세이프룸을 닫은 뒤 등). 서버에서 설정
        public bool Locked
        {
            get => _locked.Value;
            set
            {
                if (Auth) _locked.Value = value;
            }
        }
        public bool IsFullyClosed => !IsOpen && Mathf.Abs(_angle) < 1f;

        float _angle;
        bool _shownOpen;
        Renderer _leafRenderer;

        void Awake()
        {
            if (leaf != null)
            {
                _leafRenderer = leaf.GetComponentInChildren<Renderer>();
                // 빌더는 carving 장애물을 꺼서 저장한다 (에디터 NavMesh 검증용) → 플레이 시 켠다
                foreach (var o in leaf.GetComponentsInChildren<UnityEngine.AI.NavMeshObstacle>(true)) o.enabled = true;
            }
            if (Auth)
            {
                _open.Value = startOpen;
                _keyLocked.Value = KeyCatalog.Valid(requiredKey) && !startOpen;
            }
            _shownOpen = startOpen;
            _angle = startOpen ? openAngle : 0f;
            Apply();
            ShowKeyLock(KeyCatalog.Valid(requiredKey) && !startOpen);
        }

        public override void OnNetworkSpawn()
        {
            // 중간 참가: 이미 열린 문은 소리 없이 그 자리로
            _shownOpen = _open.Value;
            _angle = _shownOpen ? openAngle : 0f;
            Apply();
            ShowKeyLock(KeyLocked);
        }

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && !Locked && _openAt < 0f;

        public override string GetPrompt(Interactor who)
        {
            if (KeyLocked)
            {
                Survivor s = who.GetComponent<Survivor>();
                if (KeyPickup.CarriedBy(s, requiredKey) != null) return $"{KeyCatalog.With(KeyName, "으로", "로")} 열기";
                if (!lockpickable) return $"잠김 — {KeyName} 필요";
                if (Lockpicking.BusyBy(this, s)) return "잠김 — 다른 사람이 따는 중";
                int n = Lockpicking.CountOf(s);
                return n > 0 ? $"락픽으로 따기 (락픽 {n}) · {KeyName} 없음" : $"잠김 — {KeyName} 또는 락픽 필요";
            }
            return IsOpen ? "문 닫기" : "문 열기";
        }

        public override Vector3 FocusPoint => leaf != null ? leaf.position + Vector3.up * 1f : transform.position;

        // ---------------- 락픽 (ILockpickable) ----------------
        public LockTier PickTier => pickTier;
        // 자물쇠 판 자리 (없으면 문짝 가운데 손잡이 높이)
        public Vector3 LockPoint => lockVisual != null ? lockVisual.transform.position
            : _leafRenderer != null ? new Vector3(_leafRenderer.bounds.center.x, transform.position.y + 1.05f, _leafRenderer.bounds.center.z) : FocusPoint;
        public bool PickableNow => lockpickable && KeyLocked && !Locked && _openAt < 0f;
        public Vector3 LockAxis => leaf != null ? leaf.forward : transform.forward; // 문짝 두께 방향 (KeyFactory.Door: 폭 = 로컬 x, 두께 = z)
        public override Vector3 GesturePoint => KeyLocked ? LockPoint : FocusPoint;

        // 락픽 성공 (서버): 열쇠로 연 것과 같다 (자물쇠 풀림 → 0.45초 뒤 열림)
        public void ServerPicked(Survivor by)
        {
            if (!Auth || !KeyLocked) return;
            _keyLocked.Value = false;
            if (Sfx.Bank != null && Sfx.Bank.doorUnlock != null) NetFx.Sound(Sfx.Bank.doorUnlock, LockPoint);
            NetFx.Toast($"{(by != null ? KeyCatalog.With(by.displayName, "이", "가") : "누군가")} 락픽으로 문을 땄다");
            _openAt = Time.time + 0.45f;
        }

        public override void Interact(Interactor who)
        {
            if (Locked || _openAt >= 0f) return;
            if (KeyLocked)
            {
                var s = who.GetComponent<Survivor>();
                KeyPickup k = KeyPickup.CarriedBy(s, requiredKey);
                if (k == null)
                {
                    // 열쇠 없음: 락픽이 있으면 따기 시작 (락픽 1개 소모 → 그 사람 화면에 미니게임)
                    var inv = who.GetComponent<SurvivorInventory>();
                    if (lockpickable && inv != null && inv.ServerStartPick(this)) return;
                    // 아니면 손잡이만 덜컥 (모두에게 들림) + 그 사람에게만 안내
                    if (Sfx.Bank != null && Sfx.Bank.doorLocked != null) NetFx.Sound(Sfx.Bank.doorLocked, FocusPoint);
                    NetFx.ToastTo(s, lockpickable && Lockpicking.BusyBy(this, s) ? "다른 사람이 따는 중이다"
                        : $"잠겨 있다 — {KeyCatalog.With(KeyName, "이", "가")} 필요하다{(lockpickable ? " (또는 락픽)" : "")}");
                    return;
                }
                _keyLocked.Value = false;
                if (consumeKey) k.ServerConsume();
                if (Sfx.Bank != null && Sfx.Bank.doorUnlock != null) NetFx.Sound(Sfx.Bank.doorUnlock, FocusPoint);
                NetFx.Toast($"{(s != null ? KeyCatalog.With(s.displayName, "이", "가") : "누군가")} {KeyCatalog.With(KeyName, "으로", "로")} 문을 열었다");
                _openAt = Time.time + 0.45f; // 자물쇠 풀리는 소리 뒤에 열린다
                return;
            }
            _open.Value = !_open.Value;
        }

        // 서버: 열쇠 잠금을 처음 상태로 (닫고 다시 잠금 — 개발 명령 Keys reset)
        public void ServerResetKeyLock()
        {
            if (!Auth || !KeyCatalog.Valid(requiredKey)) return;
            _openAt = -1f;
            _open.Value = false;
            _keyLocked.Value = true;
        }

        void ShowKeyLock(bool locked)
        {
            _shownKeyLock = locked;
            if (lockVisual != null) lockVisual.SetActive(locked);
        }

        public string Describe() =>
            $"{name} open={IsOpen} locked={Locked} key={(KeyCatalog.Valid(requiredKey) ? KeyName : "-")} keyLocked={KeyLocked} consume={consumeKey} pos={transform.position:F1}";

        // 문짝 중앙에서 (문짝 자신은 차폐 판정에서 제외)
        void PlaySound(SoundDef def)
        {
            if (leaf == null || _leafRenderer == null) Sfx.Play(def, FocusPoint);
            else Sfx.PlayAttached(def, leaf, _leafRenderer.bounds.center - leaf.position);
        }

        void Update()
        {
            if (_openAt >= 0f && Auth && Time.time >= _openAt)
            {
                _openAt = -1f;
                _open.Value = true;
            }
            if (KeyLocked != _shownKeyLock) ShowKeyLock(KeyLocked);
            bool open = IsOpen;
            if (open != _shownOpen)
            {
                _shownOpen = open;
                if (open) PlaySound(Sfx.Bank.doorOpen);
            }
            float target = open ? openAngle : 0f;
            if (Mathf.Approximately(_angle, target)) return;
            _angle = Mathf.MoveTowards(_angle, target, swingSpeed * Time.deltaTime);
            Apply();
            // 완전히 닫히는 순간 쾅
            if (!open && Mathf.Approximately(_angle, 0f)) PlaySound(Sfx.Bank.doorClose);
        }

        void Apply()
        {
            if (leaf != null) leaf.localRotation = Quaternion.Euler(0f, _angle, 0f);
        }
    }
}
