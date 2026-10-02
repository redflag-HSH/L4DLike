using UnityEngine;

namespace L4D
{
    // 세이프룸 문: E 로 여닫는다. 닫혀 있으면 NavMesh 를 막아 좀비가 들어오지 못한다.
    public class SaferoomDoor : Interactable
    {
        public Transform leaf;        // 경첩 기준으로 회전하는 문짝
        public float openAngle = 100f;
        public float swingSpeed = 240f;
        public bool startOpen;
        [Tooltip("잠긴 문 (도착 세이프룸을 닫은 뒤 등)")]
        public bool locked;

        public bool IsOpen { get; private set; }
        public bool IsFullyClosed => !IsOpen && Mathf.Abs(_angle) < 1f;

        float _angle;
        Renderer _leafRenderer;

        void Awake()
        {
            if (leaf != null)
            {
                _leafRenderer = leaf.GetComponentInChildren<Renderer>();
                // 빌더는 carving 장애물을 꺼서 저장한다 (에디터 NavMesh 검증용) → 플레이 시 켠다
                foreach (var o in leaf.GetComponentsInChildren<UnityEngine.AI.NavMeshObstacle>(true)) o.enabled = true;
            }
            IsOpen = startOpen;
            _angle = startOpen ? openAngle : 0f;
            Apply();
        }

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && !locked;

        public override string GetPrompt(Interactor who) => IsOpen ? "문 닫기" : "문 열기";

        public override Vector3 FocusPoint => leaf != null ? leaf.position + Vector3.up * 1f : transform.position;

        public override void Interact(Interactor who)
        {
            IsOpen = !IsOpen;
            if (IsOpen) PlaySound(Sfx.Bank.doorOpen);
        }

        // 문짝 중앙에서 (문짝 자신은 차폐 판정에서 제외)
        void PlaySound(SoundDef def)
        {
            if (leaf == null || _leafRenderer == null) Sfx.Play(def, FocusPoint);
            else Sfx.PlayAttached(def, leaf, _leafRenderer.bounds.center - leaf.position);
        }

        void Update()
        {
            float target = IsOpen ? openAngle : 0f;
            if (Mathf.Approximately(_angle, target)) return;
            _angle = Mathf.MoveTowards(_angle, target, swingSpeed * Time.deltaTime);
            Apply();
            // 완전히 닫히는 순간 쾅
            if (!IsOpen && Mathf.Approximately(_angle, 0f)) PlaySound(Sfx.Bank.doorClose);
        }

        void Apply()
        {
            if (leaf != null) leaf.localRotation = Quaternion.Euler(0f, _angle, 0f);
        }
    }
}
