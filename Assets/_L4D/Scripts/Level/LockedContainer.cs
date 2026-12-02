using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 락픽으로만 여는 사물함·보급 상자 (2026-12-01 락픽 기믹): E = 락픽 1개를 쓰고 미니게임 (SurvivorInventory.ServerStartPick).
    //   성공하면 문짝/뚜껑이 열리고 안에 든 보급품이 나온다 (아이템·무기 = 떨군 줍기로 스폰, 락픽 = 연 사람에게 바로).
    //   락픽이 없으면 손잡이 덜컥 + 그 사람에게만 안내. 열림 = 서버 쓰기 NV → 각 피어가 문짝을 돌리고 자물쇠 판을 숨긴다
    public class LockedContainer : Interactable, ILockpickable
    {
        public enum LootKind : byte { Item, Weapon, Lockpicks, Scrap } // Scrap = 모닥불(PVP) 공용 고철

        [Serializable]
        public struct Loot
        {
            public LootKind kind;
            [Tooltip("Item = ItemCatalog 코드 (1 구급상자 · 2 진통제 · 11~15 투척물)")]
            public byte item;
            public WeaponData weapon;
            [Tooltip("Lockpicks · Scrap = 개수 (그 밖은 1)")]
            public int count;
        }

        public LockTier tier = LockTier.Locker;
        public string displayName = "사물함";
        [Tooltip("경첩 기준으로 회전하는 문짝·뚜껑 (로컬 회전 openEuler 까지)")]
        public Transform lid;
        public Vector3 openEuler = new Vector3(0f, -115f, 0f);
        public Transform lockPoint;
        public GameObject lockVisual;
        [Tooltip("보급품이 나오는 자리 (모자라면 마지막 자리 둘레에 흩는다)")]
        public Transform[] lootSpots;
        public Loot[] loot;

        readonly NetworkVariable<bool> _open = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        Quaternion _closedRot;
        float _t;
        bool _shownOpen;

        public bool IsOpen => _open.Value;
        public LockTier PickTier => tier;
        public Vector3 LockPoint => lockPoint != null ? lockPoint.position : transform.position + Vector3.up;
        public bool PickableNow => !_open.Value;
        public Vector3 LockAxis => transform.forward; // 앞면 (문짝·자물쇠 쪽 = 로컬 +z)
        public override Vector3 FocusPoint => LockPoint;
        public override Vector3 GesturePoint => LockPoint;
        public override InteractMotion Motion => InteractMotion.Press;

        void Awake()
        {
            if (lid != null) _closedRot = lid.localRotation;
        }

        public override void OnNetworkSpawn()
        {
            // 중간 참가: 이미 열린 것은 연출 없이
            if (_open.Value)
            {
                _shownOpen = true;
                _t = 1f;
                Apply();
            }
        }

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && !_open.Value;

        public override string GetPrompt(Interactor who)
        {
            Survivor s = who.GetComponent<Survivor>();
            int n = Lockpicking.CountOf(s);
            if (Lockpicking.BusyBy(this, s)) return $"잠긴 {displayName} — 다른 사람이 따는 중";
            return n > 0 ? $"잠긴 {displayName} — 락픽으로 따기 (락픽 {n})" : $"잠긴 {displayName} — 락픽 필요";
        }

        public override void Interact(Interactor who)
        {
            if (_open.Value) return;
            Survivor s = who.GetComponent<Survivor>();
            var inv = who.GetComponent<SurvivorInventory>();
            if (inv != null && inv.ServerStartPick(this)) return;
            if (Sfx.Bank != null && Sfx.Bank.doorLocked != null) NetFx.Sound(Sfx.Bank.doorLocked, LockPoint);
            NetFx.ToastTo(s, Lockpicking.BusyBy(this, s) ? "다른 사람이 따는 중이다" : "잠겨 있다 — 락픽이 필요하다", 2.5f);
        }

        // 성공 (서버): 열고 보급품을 꺼낸다
        public void ServerPicked(Survivor by)
        {
            if (!Auth || _open.Value) return;
            _open.Value = true;
            if (Sfx.Bank != null && Sfx.Bank.doorUnlock != null) NetFx.Sound(Sfx.Bank.doorUnlock, LockPoint);
            int picks = 0, spot = 0, scrap = 0;
            if (loot != null)
                foreach (Loot l in loot)
                {
                    if (l.kind == LootKind.Lockpicks)
                    {
                        picks += Mathf.Max(1, l.count);
                        continue;
                    }
                    if (l.kind == LootKind.Scrap)
                    {
                        if (Holdout.I != null) Holdout.I.ServerAddScrap(Mathf.Max(1, l.count));
                        scrap += Mathf.Max(1, l.count);
                        continue;
                    }
                    Pose p = Spot(spot++);
                    if (l.kind == LootKind.Item && ItemCatalog.Valid(l.item)) ItemPickup.SpawnDropped(l.item, p.position, p.rotation);
                    else if (l.kind == LootKind.Weapon && l.weapon != null) WeaponPickup.SpawnDropped(l.weapon, p.position, p.rotation);
                }
            if (picks > 0 && by != null && by.Inventory != null) by.Inventory.ServerAddLockpicks(picks);
            string who = by != null ? KeyCatalog.With(by.displayName, "이", "가") : "누군가";
            NetFx.Toast($"{who} {KeyCatalog.With(displayName, "을", "를")} 땄다{(picks > 0 ? $" — 락픽 {picks}개를 챙겼다" : "")}{(scrap > 0 ? $" · 공용 고철 +{scrap}" : "")}", 3f);
        }

        Pose Spot(int i)
        {
            if (lootSpots == null || lootSpots.Length == 0) return new Pose(LockPoint - transform.forward * 0.3f, transform.rotation);
            if (i < lootSpots.Length) return new Pose(lootSpots[i].position, lootSpots[i].rotation);
            Transform last = lootSpots[lootSpots.Length - 1];
            float a = i * 2.1f;
            return new Pose(last.position + last.rotation * new Vector3(Mathf.Cos(a) * 0.18f, 0.02f * i, Mathf.Sin(a) * 0.12f), last.rotation);
        }

        // 서버: 처음 상태로 (개발 명령 Lockpick reset)
        public override void ServerRestock()
        {
            if (!Auth) return;
            _open.Value = false;
        }

        void Update()
        {
            bool open = _open.Value;
            if (open != _shownOpen)
            {
                _shownOpen = open;
                if (open && Sfx.Bank != null && Sfx.Bank.doorOpen != null) Sfx.Play(Sfx.Bank.doorOpen, LockPoint, 0.7f, 1.15f);
            }
            float target = open ? 1f : 0f;
            if (Mathf.Approximately(_t, target)) return;
            _t = Mathf.MoveTowards(_t, target, Time.deltaTime * 2.2f);
            Apply();
        }

        void Apply()
        {
            if (lid != null) lid.localRotation = _closedRot * Quaternion.Euler(openEuler * Mathf.SmoothStep(0f, 1f, _t));
            if (lockVisual != null) lockVisual.SetActive(_t < 0.05f);
        }

        public string Describe() => $"{name} ({displayName}, {tier}) open={IsOpen} loot={(loot != null ? loot.Length : 0)} pos={transform.position:F1}";
    }
}
