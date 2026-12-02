using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 탄약 더미: 주무기·권총 예비탄을 최대로 채운다. 서버가 판단해 소유자에게 보충을 요청한다.
    // uses = -1 이면 무한 (캠페인·테스트), > 0 이면 그 횟수만 (PVP 전리품) — 다 쓰면 모든 피어에서 숨긴다
    public class AmmoPile : Interactable
    {
        public override InteractMotion Motion => InteractMotion.Grab; // 손을 뻗어 집는다
        // 손은 상자 윗면으로 (오브젝트 원점은 바닥이라 그대로면 쪼그려 앉아 바닥을 짚는다)
        public override Vector3 GesturePoint
        {
            get
            {
                bool any = false;
                Bounds b = default;
                foreach (Renderer r in GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled) continue;
                    if (any) b.Encapsulate(r.bounds);
                    else { b = r.bounds; any = true; }
                }
                return any ? new Vector3(b.center.x, b.max.y, b.center.z) : FocusPoint;
            }
        }
        public int uses = -1;
        [Tooltip("다 떨어진 뒤 다시 생기는 시간 (초, 0 = 안 생김 — 데스매치 맵)")]
        public float respawnTime;

        float _respawnAt = -1f;

        readonly NetworkVariable<int> _remaining = new NetworkVariable<int>(-1, Everyone, ServerWrite);

        // 남은 횟수 (-1 = 무한, 복제)
        public int Remaining => _remaining.Value;

        void Reset() => prompt = "탄약 보충";

        void Awake()
        {
            if (Auth) _remaining.Value = uses;
        }

        public override void OnNetworkSpawn()
        {
            _remaining.OnValueChanged += OnRemainingChanged;
            if (_remaining.Value == 0) ShowDepleted(true);
        }

        public override void OnNetworkDespawn() => _remaining.OnValueChanged -= OnRemainingChanged;

        void OnRemainingChanged(int previous, int current) => ShowDepleted(current == 0);

        public override bool CanInteract(Interactor who)
        {
            return base.CanInteract(who) && _remaining.Value != 0 && who.Weapons != null && who.Weapons.NeedsAmmo;
        }

        public override string GetPrompt(Interactor who) => _remaining.Value > 0 ? $"{prompt} (남은 {_remaining.Value})" : prompt;

        public override void Interact(Interactor who)
        {
            if (_remaining.Value == 0 || who.Weapons == null || !who.Weapons.RefillAmmo()) return;
            PickupSound(who, Sfx.Bank.pickupAmmo);
            if (_remaining.Value > 0 && --_remaining.Value == 0)
            {
                ShowDepleted(true);
                if (respawnTime > 0f) _respawnAt = Time.time + respawnTime;
            }
        }

        void Update()
        {
            if (_respawnAt < 0f || !Auth || Time.time < _respawnAt) return;
            _respawnAt = -1f;
            _remaining.Value = uses;
            ShowDepleted(false);
        }

        public override void ServerRestock()
        {
            if (!Auth || _remaining.Value == uses) return;
            _respawnAt = -1f;
            _remaining.Value = uses;
            ShowDepleted(false);
        }
    }
}
