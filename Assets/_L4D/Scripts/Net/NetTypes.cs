using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // RPC/NetworkVariable 로 주고받는 작은 구조체들 (memcpy 직렬화)

    // 탄 한 발이 만든 결과 하나. 사격자가 로컬 히트스캔으로 만들고, 서버는 피해를, 다른 피어는 이펙트를 처리한다
    public struct ShotImpact : INetworkSerializeByMemcpy
    {
        public enum Kind : byte { Miss, Environment, Metal, Flesh }

        public Vector3 point;
        public Vector3 normal;
        public Kind kind;
        public bool headshot;
        public bool tracer;      // 이 지점까지 트레이서를 그린다 (펠릿의 끝점)
        public ulong target;     // 피해 대상 NetworkObjectId (Net.NoClient = 없음)
        public float damage;
        public BodyPart part;    // 맞은 부위 (커먼 좀비 부위 파괴)
    }

    // 총구 드래그 결과 (조준 피벗의 월드 각도: 반동·흔들림·보빙 포함)
    public struct AimNet : INetworkSerializeByMemcpy
    {
        public float yaw, pitch;
    }

    // 무기 상태 (소유자 쓰기). 다른 피어는 이걸로 모델/탄약 표시/재장전 소리를 재현한다
    public struct LoadoutNet : INetworkSerializeByMemcpy
    {
        public sbyte primary;   // GameDatabase.WeaponAt 번호, -1 = 없음
        public sbyte secondary;
        public sbyte current;   // 슬롯 번호, -1 = 없음
        public short primaryMag, primaryReserve, secondaryMag;
        public bool reloading;

        public static LoadoutNet Empty => new LoadoutNet { primary = -1, secondary = -1, current = -1 };
    }

    // 인벤토리 장비 (서버 쓰기): GameDatabase.GearAt 번호, -1 = 없음
    public struct GearNet : INetworkSerializeByMemcpy
    {
        public sbyte armor, backpack, belt;

        public static GearNet Empty => new GearNet { armor = -1, backpack = -1, belt = -1 };
    }

    // 방탄복 방어막 (서버 쓰기): 남은 값 + 마지막 피격 서버 시각 → 각 피어가 같은 회복식으로 계산 (매 프레임 전송 없음)
    public struct ShieldNet : INetworkSerializeByMemcpy
    {
        public float value, stamp;
    }

    // 생존자 이동 표시용 플래그 (소유자 쓰기)
    public struct MotorNet : INetworkSerializeByMemcpy
    {
        public bool grounded, crouching, sprinting;
    }

    // Dive = 점프 두 번으로 뛰어든 공중 / Prone = 엎드림(배로 미끄러짐 → 입력이 있을 때까지) / GetUp = 일어서는 중
    public enum ParkourKind : byte { None, Vault, Mantle, Slide, Dive, Prone, GetUp }

    // 파쿠르 동작 (소유자 쓰기): 다른 피어는 위치를 NetworkTransform 으로 받고, 자세/소리는 이 값과 서버 시각으로 계산한다
    public struct ParkourNet : INetworkSerializeByMemcpy
    {
        public ParkourKind kind;
        public float start, duration; // Net.Now 기준
        public Vector3 hand;          // 손 짚는 점 (윗면 모서리)
        public Vector3 dir;           // 넘는/올라서는 수평 방향
        public float top;             // 윗면 높이 (월드 y)
    }
}
