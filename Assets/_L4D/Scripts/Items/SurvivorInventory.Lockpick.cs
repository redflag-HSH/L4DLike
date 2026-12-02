using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 락픽 (2026-12-01): 지닌 개수(서버 쓰기 NV, 가방과 별개 — 열쇠처럼 따로 센다) + 지금 따는 자물쇠(서버 쓰기 NV).
    //   서버가 시작(락픽 1개 소모)·결과(성공 = 열림 / 실패 = 피해·소음 / 그만둠)·중단(다운·제압·사망·멀어짐·봇으로 바뀜)을 정한다.
    //   조종하는 플레이어 화면에서만 미니게임(LockpickGame)이 열린다 — 다른 피어는 따는 동안 총을 넣고 두 손을 자물쇠에 댄 모습(Interactor 손짓 Pick)
    public partial class SurvivorInventory
    {
        readonly NetworkVariable<byte> _lockpicks = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<NetworkBehaviourReference> _pick = new NetworkVariable<NetworkBehaviourReference>(default, Everyone, ServerWrite);

        Interactable _pickServer;   // 서버: 따는 중인 대상
        Interactable _shownPick;    // 로컬: 미니게임을 연 대상
        public static int PicksStarted, PicksSucceeded, PicksFailed; // 진단

        public int Lockpicks => _lockpicks.Value;
        public Interactable PickTarget => Auth ? _pickServer : _pick.Value.TryGet(out Interactable t) ? t : null;
        public bool Picking => PickTarget != null;

        // ---------------- Server ----------------

        public void ServerAddLockpicks(int n)
        {
            if (!Auth) return;
            _lockpicks.Value = (byte)Mathf.Clamp(_lockpicks.Value + n, 0, Lockpicking.MaxCarried);
        }

        public void ServerSetLockpicks(int n)
        {
            if (!Auth) return;
            _lockpicks.Value = (byte)Mathf.Clamp(n, 0, Lockpicking.MaxCarried);
        }

        // 시작: 락픽 1개를 쓰고 따는 중으로 (안 되면 false — 락픽 없음 / 이미 따는 중 / 다른 사람이 따는 중)
        public bool ServerStartPick(Interactable target)
        {
            if (!Auth || target == null || !(target is ILockpickable l) || !l.PickableNow) return false;
            if (_pickServer != null || _lockpicks.Value == 0) return false;
            Survivor me = GetComponent<Survivor>();
            if (me == null || me.IsBot || Lockpicking.BusyBy(target, me)) return false;
            _lockpicks.Value--;
            _pickServer = target;
            if (IsSpawned && target.IsSpawned) _pick.Value = new NetworkBehaviourReference(target);
            PicksStarted++;
            if (Sfx.Bank != null && Sfx.Bank.lockpickFiddle != null) NetFx.Sound(Sfx.Bank.lockpickFiddle, l.LockPoint);
            return true;
        }

        void ServerEndPick()
        {
            _pickServer = null;
            if (IsSpawned && IsServer) _pick.Value = default;
        }

        // 조종하는 플레이어: 미니게임 결과 (0 그만둠 · 1 성공 · 2 실패)
        public void SendPickResult(byte result)
        {
            if (Auth) ServerPickResult(result);
            else if (IsSpawned) PickResultRpc(result);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Owner)]
        void PickResultRpc(byte result) => ServerPickResult(result);

        void ServerPickResult(byte result)
        {
            Interactable t = _pickServer;
            if (!Auth || t == null) return;
            ServerEndPick();
            var l = t as ILockpickable;
            Survivor s = GetComponent<Survivor>();
            if (l == null || s == null) return;
            if (result == 1)
            {
                // 성공 (협동이라 결과를 믿는다 — 거리만 본다)
                if (!l.PickableNow || (l.LockPoint - transform.position).sqrMagnitude > Lockpicking.MaxDistance * Lockpicking.MaxDistance) return;
                PicksSucceeded++;
                l.ServerPicked(s);
            }
            else if (result == 2)
            {
                // 실패: 픽이 튕겨 손을 다치고(약한 피해) 쇳소리·신음이 퍼진다 → 주변 좀비가 알아챈다
                PicksFailed++;
                Vector3 p = l.LockPoint;
                if (s.SurvivorHealth != null)
                {
                    Vector3 dir = transform.position - p;
                    dir.y = 0f;
                    s.SurvivorHealth.TakeDamage(new DamageInfo
                    {
                        amount = Lockpicking.FailDamage, type = DamageType.Fall, point = p,
                        direction = dir.sqrMagnitude > 1e-4f ? dir.normalized : -transform.forward, attackerTeam = Team.Neutral,
                    });
                }
                if (Sfx.Bank != null && Sfx.Bank.lockpickSnap != null) NetFx.Sound(Sfx.Bank.lockpickSnap, p);
                Noise.Emit(p, Lockpicking.FailNoiseRadius, s);
            }
        }

        void Update()
        {
            if (Auth && _pickServer != null) ServerCheckPick();
            UpdatePickLocal();
            UpdateWood(); // 장작 (모닥불 — SurvivorInventory.Wood)
        }

        // 서버: 계속 딸 수 있나 (다운·제압·사망·자물쇠에서 멀어짐·이미 열림·봇으로 바뀜 = 중단, 이미 쓴 락픽은 돌려주지 않음)
        void ServerCheckPick()
        {
            var l = _pickServer as ILockpickable;
            Survivor s = GetComponent<Survivor>();
            SurvivorHealth h = s != null ? s.SurvivorHealth : null;
            bool ok = _pickServer != null && l != null && l.PickableNow && s != null && !s.IsBot &&
                      (h == null || (!h.IsDead && !h.IsIncapacitated && !h.IsPinned)) &&
                      (l.LockPoint - transform.position).sqrMagnitude <= Lockpicking.MaxDistance * Lockpicking.MaxDistance;
            if (!ok) ServerEndPick();
        }

        // 로컬: 내 생존자가 따기 시작하면 미니게임을 연다 (서버가 끝내면 닫는다)
        void UpdatePickLocal()
        {
            Survivor me = GetComponent<Survivor>();
            Interactable t = me != null && me == Survivor.Local ? PickTarget : null;
            if (t == _shownPick) return;
            _shownPick = t;
            if (t != null) LockpickGame.Begin(this, t);
            else LockpickGame.EndFromServer();
        }
    }
}
