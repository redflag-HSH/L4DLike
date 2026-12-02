using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 기지 바리케이드 (PVP 모닥불, 2026-12-02): 모닥불 둘레를 두른 낮은 나무 방책 — 사람은 뛰어넘고(파쿠르), 좀비는 못 넘어 부수고 들어온다.
    //   좀비: 길이 막혀(부분 경로) 끝에 닿으면 가까운 바리케이드를 때린다 (CommonInfected → ServerDamage).
    //   생존자의 근접 공격도 부순다 (WeaponHandler → TryHit — 컬티스트의 몰래 방해, 실수).
    //   E 홀드 3초 = 공용 고철 1개로 다시 튼튼하게 (Holdout.ServerUseScrap). 내구가 줄면 판자가 하나씩 떨어지고, 0 이면 뚫린다 (콜라이더·NavMesh 장애물 끔)
    // 네트워크: 내구 = NV, 표현은 각 피어
    public class Barricade : Interactable
    {
        public static readonly List<Barricade> All = new List<Barricade>();
        public static int Hits; // 진단: 받은 타격 수

        public float maxHealth = 260f;
        [Tooltip("판자들 (내구에 비례해 남는다 — 콜라이더 포함)")]
        public Transform planks;
        [Tooltip("막는 콜라이더 (부서지면 끈다)")]
        public Collider[] blockers = new Collider[0];
        public NavMeshObstacle obstacle;
        public float survivorMeleeDamage = 35f;

        readonly NetworkVariable<float> _hp = new NetworkVariable<float>(-1f, Everyone, ServerWrite);
        int _shownPlanks = -1;
        bool _shownBroken;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            All.Clear();
            Hits = 0;
        }

        public float Health => _hp.Value < 0f ? maxHealth : _hp.Value;
        public bool Broken => Health <= 0f;
        public Vector3 Position => transform.position;
        public override InteractMotion Motion => InteractMotion.Work;
        public override Vector3 FocusPoint => transform.position + Vector3.up * 0.7f;
        public override bool CanInteract(Interactor who) => base.CanInteract(who) && Health < maxHealth - 0.5f;

        void OnEnable() => All.Add(this);
        void OnDisable() => All.Remove(this);

        void Awake()
        {
            // NavMesh 장애물은 꺼진 채 저장된다 (에디터 경로 검증을 막지 않게) — 시작할 때 켠다
            if (obstacle != null) obstacle.enabled = true;
        }

        public override string GetPrompt(Interactor who)
        {
            Holdout h = Holdout.I;
            int scrap = h != null ? h.Scrap : 0;
            int pct = Mathf.RoundToInt(Health / maxHealth * 100f);
            return Broken ? $"부서진 바리케이드 다시 세우기 (고철 1 · 공용 고철 {scrap})" : $"바리케이드 보강 (고철 1 · 내구 {pct}% · 공용 고철 {scrap})";
        }

        public override void Interact(Interactor who)
        {
            Holdout h = Holdout.I;
            if (h == null || !h.ServerUseScrap(1))
            {
                NetFx.ToastTo(who.GetComponent<Survivor>(), "공용 고철이 없다 — 사물함·보급 상자를 따거나 고철 더미를 주워라", 3f);
                return;
            }
            _hp.Value = maxHealth;
            if (Sfx.Bank != null && Sfx.Bank.doorClose != null) NetFx.Sound(Sfx.Bank.doorClose, FocusPoint, 0.8f, 1.2f);
        }

        public void ServerDamage(float amount)
        {
            if (!Auth || Broken) return;
            float before = Health;
            Hits++;
            _hp.Value = Mathf.Max(0f, before - amount);
            if (Sfx.Bank != null && Sfx.Bank.meleeWall != null) NetFx.Sound(Sfx.Bank.meleeWall, FocusPoint, 0.9f, 0.8f);
            if (_hp.Value <= 0f && Sfx.Bank != null && Sfx.Bank.bodyFall != null) NetFx.Sound(Sfx.Bank.bodyFall, FocusPoint, 1f, 0.7f);
        }

        // 가장 가까운 서 있는 바리케이드 (서버 — 좀비)
        public static Barricade Nearest(Vector3 p, float within)
        {
            Barricade best = null;
            float bestD = within * within;
            foreach (Barricade b in All)
            {
                if (b == null || b.Broken) continue;
                float d = (b.Closest(p) - p).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = b;
                }
            }
            return best;
        }

        public Vector3 Closest(Vector3 p)
        {
            Vector3 best = transform.position;
            float bestD = float.MaxValue;
            foreach (Collider c in blockers)
            {
                if (c == null || !c.enabled) continue;
                Vector3 q = c.ClosestPoint(p);
                float d = (q - p).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = q;
                }
            }
            return best;
        }

        // 소유자의 근접 공격이 환경에 맞았을 때 (WeaponHandler)
        public static bool TryHit(Collider c, Survivor by)
        {
            if (c == null || by == null) return false;
            var b = c.GetComponentInParent<Barricade>();
            if (b == null || b.Broken) return false;
            if (Auth) b.ServerMelee(by);
            else if (b.IsSpawned) b.MeleeRpc(by.NetworkObject);
            return true;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void MeleeRpc(NetworkObjectReference who)
        {
            if (who.TryGet(out NetworkObject no)) ServerMelee(no.GetComponent<Survivor>());
        }

        void ServerMelee(Survivor by)
        {
            if (by == null || (Closest(by.Position) - by.Position).sqrMagnitude > 9f) return;
            ServerDamage(survivorMeleeDamage);
        }

        public override void ServerRestock() { } // 아침에도 저절로 고쳐지지 않는다

        void Update()
        {
            float hp = Health;
            bool broken = hp <= 0f;
            if (planks != null)
            {
                int n = planks.childCount;
                int show = broken ? 0 : Mathf.Clamp(Mathf.CeilToInt(hp / maxHealth * n), 1, n);
                if (show != _shownPlanks)
                {
                    _shownPlanks = show;
                    for (int i = 0; i < n; i++) planks.GetChild(i).gameObject.SetActive(i < show);
                }
            }
            if (broken != _shownBroken || _shownPlanks < 0)
            {
                _shownBroken = broken;
                foreach (Collider c in blockers)
                    if (c != null) c.enabled = !broken;
                if (obstacle != null) obstacle.enabled = !broken;
            }
        }
    }
}
