using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 모드별 규칙 스위치 (각 피어 로컬, 씬의 모드 컨트롤러가 켜고 끈다 — PVP = Holdout(모닥불) / Deathmatch).
    //   Pvp:   생존자끼리 적 — 피해 100%(friendlyFireScale 대신 PvpDamageScale), 다운 없이 바로 사망, 사선·관통·히트마커·근접이 다른 생존자를 적으로 본다
    //   Teams: PVP 팀전 — 같은 팀(TeamOf: BravoMask, 기본 슬롯 0·2 = 알파 / 1·3 = 브라보, 로비에서 바꿀 수 있음)은 아군 (피해 PvpFriendlyFire, 사선·히트마커·봇 목표에서 빠짐)
    //   Truce: 시작 전 휴전 — 생존자끼리 피해 없음 (복제된 라운드 상태로 각 피어가 같은 값)
    //   SafeZone: 안전 구역 (PVP 로비 = 전진 기지) — 생존자가 아무 피해도 받지 않는다 (사격장에서 서로 쏴도, 떨어져도)
    //   PvpDowns: PVP 에서도 체력 0 이면 다운 (팀 라운드전 — 팀원이 소생, 적이 마무리). 다운 체력·출혈은 PVP 값 (각 피어가 같은 값으로 다운 체력을 계산)
    //   HiddenRoles: 숨은 역할 (모닥불 — Holdout). Pvp 와 함께 켠다: 생존자끼리 피해는 들어가지만(Hostile) 누가 적인지는 모른다 —
    //                Enemies 는 늘 false (봇은 협동처럼 감염자만 쏘고 누구든 소생, 동료 테두리는 모두에게), 좀비·디렉터는 협동 규칙 그대로 (PvpArena 아님)
    //   ScarceAmmo: 캠페인 하드코어 (ChapterInfo 가 켠다) — 주무기 총은 탄창 하나만 들고 오고(예비탄 0), 같은 총을 또 주우면 그 탄을 예비탄으로,
    //               떨군 총은 남은 탄을 그대로 갖는다. 권총·근접무기는 그대로 (WeaponHandler.Scarce). 1회용 총·탄약 더미 횟수는 빌더가 씬에 넣는다
    public static class GameRules
    {
        public static bool Pvp { get; set; }
        public static bool ScarceAmmo { get; set; }
        public static bool Teams { get; set; }
        public static bool Truce { get; set; }
        public static bool SafeZone { get; set; }
        public static bool HiddenRoles { get; set; }
        // PVP 경기장 (데스매치·라운드전): 좀비·디렉터를 최소로 (잠든 좀비·포효 호드·특수 섞기 없음), 봇은 생존자를 노린다. 숨은 역할 모드는 아님
        public static bool PvpArena => Pvp && !HiddenRoles;
        // 모드가 더하는 이동 속도·조준 관성 배율 (모닥불: 추위·든 장작). null = 1
        public static System.Func<Survivor, float> MoveScale;
        public static System.Func<Survivor, float> AimInertiaScale;
        // PVP 에서 생존자가 생존자에게 주는 피해 배율 / 머리 높이에 맞았을 때 배율 (생존자는 머리 판정 콜라이더가 없어 캡슐 윗부분으로 판정)
        public static float PvpDamageScale { get; set; } = 1f;
        public static float PvpHeadshotScale { get; set; } = 2f;
        // 팀전 아군 피해 배율 (0 = 끔)
        public static float PvpFriendlyFire { get; set; }
        public static bool PvpDowns { get; set; }
        public static float PvpDownHealth { get; set; } = 100f;
        public static float PvpDownBleed { get; set; } = 4f;
        // 봇이 돌아다닐 지점 (데스매치 맵이 넣는다 — 지형이 없어 무작위 땅 지점을 고를 수 없다)
        public static readonly List<Vector3> RoamPoints = new List<Vector3>();

        public const int TeamCount = 2;
        // 팀 배정 (bit = 그 슬롯이 브라보). 기본 = 홀수 슬롯 1·3·5·7 (호스트와 첫 참가자가 서로 다른 팀, 4명이면 2:2 · 8명이면 4:4).
        // Deathmatch 가 복제된 값으로 매 프레임 맞춘다
        public const byte DefaultBravoMask = 0b10101010;
        public static byte BravoMask { get; set; } = DefaultBravoMask;
        public static readonly string[] TeamNames = { "알파", "브라보" };
        public static readonly Color[] TeamColors = { new Color(0.35f, 0.65f, 1f), new Color(1f, 0.45f, 0.3f) };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Reset();

        public static void Reset()
        {
            Pvp = false;
            ScarceAmmo = false;
            Teams = false;
            Truce = false;
            SafeZone = false;
            HiddenRoles = false;
            MoveScale = null;
            AimInertiaScale = null;
            PvpDamageScale = 1f;
            PvpHeadshotScale = 2f;
            PvpFriendlyFire = 0f;
            PvpDowns = false;
            PvpDownHealth = 100f;
            PvpDownBleed = 4f;
            BravoMask = DefaultBravoMask;
            RoamPoints.Clear();
        }

        // 슬롯 → 팀 (0 = 알파, 1 = 브라보)
        public static int TeamOf(int slot) => slot >= 0 && slot < 8 && (BravoMask >> slot & 1) != 0 ? 1 : 0;

        // 두 생존자가 서로 적인가 (협동 = 아님, PVP 개인전 = 다른 사람이면 적, 팀전 = 다른 팀)
        public static bool Enemies(Survivor a, Survivor b)
        {
            if (a == null || b == null || a == b || !Pvp || HiddenRoles) return false;
            return !Teams || TeamOf(a.Slot) != TeamOf(b.Slot);
        }

        // 무기(attacker 팀, 쏜 사람 attackerRoot)가 target 을 적으로 보는가 (같은 팀이면 아군 — PVP 에선 생존자끼리도 적, 팀전은 다른 팀만)
        public static bool Hostile(Team attacker, IDamageable target, Component attackerRoot = null)
        {
            if (target == null) return false;
            if (target.Team != attacker) return true;
            if (!Pvp || attacker != Team.Survivor) return false;
            if (!Teams) return true;
            Survivor a = attackerRoot != null ? attackerRoot.GetComponent<Survivor>() : null;
            Survivor b = target is Component c ? c.GetComponent<Survivor>() : null;
            return a == null || b == null || TeamOf(a.Slot) != TeamOf(b.Slot);
        }
    }
}
