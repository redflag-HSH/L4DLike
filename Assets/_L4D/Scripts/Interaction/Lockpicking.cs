using UnityEngine;

namespace L4D
{
    // 락픽 기믹 (2026-12-01 사용자 요청): 잠긴 문(열쇠 문 — 열쇠가 없을 때)·사물함·보급 상자를 락픽(소모품, 시작할 때마다 1개)으로 딴다.
    //   미니게임(LockpickGame, 하는 사람 화면): 파란 봉을 따라 노란 피스를 밀어 넣어 초록 원판들의 홈을 지나게 한다 — 마우스 위/아래 = 밀기/당기기, 좌우 = 돌리기.
    //   원판에 닿으면 실패(원판·봉이 붉게 → 약한 피해 + 소음으로 주변 좀비가 알아챔), 봉 끝까지 가면 열린다. 다시 하려면 락픽을 하나 더 써서 처음부터.
    //   잠금 종류마다 원판 수·홈 너비가 다르다 (LockTier).
    public enum LockTier : byte { Locker, Crate, Door }

    // 락픽으로 딸 수 있는 것 (Interactable 과 함께 — SaferoomDoor · LockedContainer)
    public interface ILockpickable
    {
        LockTier PickTier { get; }
        // 자물쇠 자리 (손 IK · 미니게임 봉의 시작)
        Vector3 LockPoint { get; }
        // 자물쇠 면에 수직인 축 (부호 무관 — 미니게임 봉이 이 축을 따라 문 안쪽으로 곧게 뻗는다)
        Vector3 LockAxis { get; }
        // 지금 잠겨 있고 락픽으로 딸 수 있나
        bool PickableNow { get; }
        // 성공 (서버)
        void ServerPicked(Survivor by);
    }

    public static class Lockpicking
    {
        public const int MaxCarried = 9;           // 한 사람이 지니는 락픽 최대
        public const float FailDamage = 5f;        // 실패 피해 (픽이 튕겨 손을 다침)
        public const float FailNoiseRadius = 12f;  // 실패 소음 (Noise.Emit — 벽 너머 ×0.45, 잠든 좀비 ×0.5 = 경고 인식)
        public const float MaxDistance = 3f;       // 자물쇠에서 이만큼 멀어지면 (서버) 중단

        // 잠금 종류별 원판 수 / 홈 너비 (도)
        public static int Discs(LockTier t) => t == LockTier.Locker ? 3 : 4;
        public static float GapDegrees(LockTier t) => t == LockTier.Locker ? 60f : t == LockTier.Crate ? 45f : 30f;
        public static string TierName(LockTier t) => t == LockTier.Locker ? "사물함" : t == LockTier.Crate ? "보급 상자" : "문";

        public static int CountOf(Survivor s) => s != null && s.Inventory != null ? s.Inventory.Lockpicks : 0;

        // 다른 사람이 이 자물쇠를 따는 중인가
        public static bool BusyBy(Interactable target, Survivor except)
        {
            foreach (Survivor s in Survivor.All)
                if (s != null && s != except && s.Inventory != null && s.Inventory.PickTarget == target) return true;
            return false;
        }
    }
}
