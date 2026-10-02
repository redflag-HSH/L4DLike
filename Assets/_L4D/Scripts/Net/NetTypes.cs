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

    // 생존자 이동 표시용 플래그 (소유자 쓰기)
    public struct MotorNet : INetworkSerializeByMemcpy
    {
        public bool grounded, crouching, sprinting;
    }
}
