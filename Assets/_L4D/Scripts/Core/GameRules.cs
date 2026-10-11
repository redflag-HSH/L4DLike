using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 모드별 규칙 스위치 (각 피어 로컬, 씬의 모드 컨트롤러가 켜고 끈다 — PVP = BattleRoyale / Deathmatch).
    //   Pvp:   생존자끼리 적 — 피해 100%(friendlyFireScale 대신 PvpDamageScale), 다운 없이 바로 사망, 사선·관통·히트마커·근접이 다른 생존자를 적으로 본다
    //   Teams: PVP 팀전 — 같은 팀(TeamOf: BravoMask, 기본 슬롯 0·2 = 알파 / 1·3 = 브라보, 로비에서 바꿀 수 있음)은 아군 (피해 PvpFriendlyFire, 사선·히트마커·봇 목표에서 빠짐)
    //   Truce: 시작 전 휴전 — 생존자끼리 피해 없음 (복제된 라운드 상태로 각 피어가 같은 값)
    public static class GameRules
    {
        public static bool Pvp { get; set; }
        public static bool Teams { get; set; }
        public static bool Truce { get; set; }
        // PVP 에서 생존자가 생존자에게 주는 피해 배율 / 머리 높이에 맞았을 때 배율 (생존자는 머리 판정 콜라이더가 없어 캡슐 윗부분으로 판정)
        public static float PvpDamageScale { get; set; } = 1f;
        public static float PvpHeadshotScale { get; set; } = 2f;
        // 팀전 아군 피해 배율 (0 = 끔)
        public static float PvpFriendlyFire { get; set; }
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
            Teams = false;
            Truce = false;
            PvpDamageScale = 1f;
            PvpHeadshotScale = 2f;
            PvpFriendlyFire = 0f;
            BravoMask = DefaultBravoMask;
            RoamPoints.Clear();
        }

        // 슬롯 → 팀 (0 = 알파, 1 = 브라보)
        public static int TeamOf(int slot) => slot >= 0 && slot < 8 && (BravoMask >> slot & 1) != 0 ? 1 : 0;

        // 두 생존자가 서로 적인가 (협동 = 아님, PVP 개인전 = 다른 사람이면 적, 팀전 = 다른 팀)
        public static bool Enemies(Survivor a, Survivor b)
        {
            if (a == null || b == null || a == b || !Pvp) return false;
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
