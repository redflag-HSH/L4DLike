using UnityEngine;

namespace L4D
{
    // 투척물 종류 (슬롯 3, 하나만 든다). 번호는 네트워크·이월·장비 모델 순서 — 바꾸지 말 것
    // Grenade40 = 자동 유탄발사기(거치 무기)의 40mm 유탄 — 줍거나 던지는 투척물이 아니라 같은 투사체 프리팹을 쓰는 것
    public enum ThrowableType : byte { None, Frag, Smoke, Molotov, PipeBomb, Bile, Grenade40 }

    // 투척물 규칙 값 (코드 상수 — 무기처럼 에셋으로 튜닝하지 않는다)
    //   수류탄   = 신관 3초, 반경 7m 폭발 (PVP 에도)
    //   연막탄   = 신관 1.8초, CS2 식 복셀 연막 20초 (HD2Like 에서 옮김: 벽에 막히고 문틈으로 흘러나감, 총알·폭발이 잠깐 구멍을 뚫음, AI 시야를 막음)
    //   화염병   = 부딪히면 깨져 바닥에 불 15초 (들어온 모든 것에 피해)
    //   파이프 폭탄 = 삐삐 소리로 6초 동안 30m 안의 커먼 좀비를 끌어모은 뒤 폭발 (생존자 피해 없음 — L4D 규칙)
    //   담즙병   = 부딪히면 깨져 3.5m 안 좀비에게 담즙 → 다른 좀비가 그 좀비를 공격하고, 30m 안 좀비가 20초 동안 그쪽으로
    public static class Throwables
    {
        public const int Count = 7; // None 포함 (Grenade40 까지)

        // 손에 들고 줍는 투척물인가 (Grenade40 = 거치 유탄발사기 탄)
        public static bool IsItem(ThrowableType t) => t != ThrowableType.None && t != ThrowableType.Grenade40;

        public static string Name(ThrowableType t) => t switch
        {
            ThrowableType.Frag => "수류탄",
            ThrowableType.Smoke => "연막탄",
            ThrowableType.Molotov => "화염병",
            ThrowableType.PipeBomb => "파이프 폭탄",
            ThrowableType.Bile => "담즙병",
            ThrowableType.Grenade40 => "40mm 유탄",
            _ => "",
        };

        // HUD 줄임 표시
        public static string Short(ThrowableType t) => t switch
        {
            ThrowableType.Frag => "수류",
            ThrowableType.Smoke => "연막",
            ThrowableType.Molotov => "화염",
            ThrowableType.PipeBomb => "파이프",
            ThrowableType.Bile => "담즙",
            ThrowableType.Grenade40 => "유탄",
            _ => "",
        };

        // PVP 시작·부활 지급 (좀비가 거의 없어 파이프 폭탄·담즙병은 빼고): 수류탄 40 · 연막탄 35 · 화염병 25
        public static ThrowableType RollPvp()
        {
            float r = Random.value;
            return r < 0.4f ? ThrowableType.Frag : r < 0.75f ? ThrowableType.Smoke : ThrowableType.Molotov;
        }

        // 처치 피드 무기 번호: 투척물은 100 + 종류 (무기 번호 0~8 과 겹치지 않게, sbyte 안)
        public const int FeedBase = 100;
        public static int FeedCode(in DamageInfo info) =>
            info.type == DamageType.Explosion ? FeedBase + (int)ThrowableType.Frag : info.type == DamageType.Fire ? FeedBase + (int)ThrowableType.Molotov : -1;

        // 부딪히면 깨진다 (유리병)
        public static bool Shatters(ThrowableType t) => t == ThrowableType.Molotov || t == ThrowableType.Bile || t == ThrowableType.Grenade40;
        // 터지면 폭발 (수류탄·파이프 폭탄·유탄)
        public static bool Explodes(ThrowableType t) => t == ThrowableType.Frag || t == ThrowableType.PipeBomb || t == ThrowableType.Grenade40;

        // 던진 뒤 효과까지 (초). 깨지는 병은 부딪힐 때 (최대 이만큼 날다 그 자리에서 깨짐)
        public static float Fuse(ThrowableType t) => t switch
        {
            ThrowableType.Frag => 3f,
            ThrowableType.Smoke => 1.8f,
            ThrowableType.PipeBomb => 6f,
            _ => 6f,
        };

        // 효과가 끝나 투사체를 거둘 때까지 (효과 시작부터 초)
        public static float EffectLife(ThrowableType t) => t switch
        {
            ThrowableType.Smoke => SmokeVolume.LifeSeconds + SmokeVolume.DissipateSeconds + 1f,
            ThrowableType.Molotov => FireArea.Duration + 1f,
            _ => 1.2f,
        };

        // 던지는 속도 (m/s): 위로 던지기 / 아래로 굴리기
        public const float OverhandSpeed = 17f;
        public const float UnderhandSpeed = 8.5f;
        // 카메라 시선보다 이만큼 위로 (똑바로 겨눠도 포물선)
        public const float OverhandLift = 7f;
        public const float UnderhandLift = 4f;
        public const float Gravity = 9.81f;

        // 폭발: 반경 · 중심 피해 (가장자리로 갈수록 줄어듦)
        public static float BlastRadius(ThrowableType t) => t == ThrowableType.PipeBomb ? 6.5f : t == ThrowableType.Grenade40 ? 4.5f : 7f;
        public static float BlastDamage(ThrowableType t) => t == ThrowableType.PipeBomb ? 320f : t == ThrowableType.Grenade40 ? 160f : 220f;
        // 폭발 연출 크기 (FX.Explosion · 카메라 흔들림)
        public static float BlastScale(ThrowableType t) => t == ThrowableType.Grenade40 ? 0.6f : t == ThrowableType.PipeBomb ? 1.2f : 1f;

        // 유인 (파이프 폭탄·담즙병)
        public const float LureRadius = 30f;
        public const float BileLureSeconds = 20f;
        public const float BileSplashRadius = 3.5f;

        // 투척물 모델의 색 (빌더·HUD 공용)
        public static Color Tint(ThrowableType t) => t switch
        {
            ThrowableType.Frag => new Color(0.3f, 0.36f, 0.22f),
            ThrowableType.Smoke => new Color(0.55f, 0.58f, 0.55f),
            ThrowableType.Molotov => new Color(0.45f, 0.25f, 0.08f),
            ThrowableType.PipeBomb => new Color(0.5f, 0.5f, 0.52f),
            ThrowableType.Bile => new Color(0.42f, 0.55f, 0.12f),
            ThrowableType.Grenade40 => new Color(0.55f, 0.45f, 0.2f),
            _ => Color.white,
        };
    }
}
