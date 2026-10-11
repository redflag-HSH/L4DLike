using Unity.Collections;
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
        public short primaryMag, primaryReserve, secondaryMag, secondaryReserve; // 권총도 예비탄이 유한 (2026-10-08)
        public bool reloading;
        public bool tactical;   // 전술 재장전 (탄 보존 벨트 — 재장전을 시작할 때 정함)

        public static LoadoutNet Empty => new LoadoutNet { primary = -1, secondary = -1, current = -1 };
    }

    // 인벤토리 장비 (서버 쓰기): GameDatabase.GearAt 번호, -1 = 없음
    public struct GearNet : INetworkSerializeByMemcpy
    {
        public sbyte armor, backpack, belt;

        public static GearNet Empty => new GearNet { armor = -1, backpack = -1, belt = -1 };
    }

    // PVP 자기장 한 단계 (서버 쓰기, BattleRoyale): 각 피어가 Net.Now 로 지금 원을 계산한다 (from → to 를 shrinkStart~shrinkEnd 동안)
    public struct ZoneNet : INetworkSerializeByMemcpy
    {
        public byte phase;              // 0 = 휴전(시작 전), 1~N = 단계 (마지막 단계가 끝나면 마지막 원 유지)
        public Vector2 from, to;        // 원 중심 (월드 xz)
        public float fromRadius, toRadius;
        public float waitStart, shrinkStart, shrinkEnd; // 서버 시각
        public float dps;               // 원 밖 초당 피해 (방어막 무시)
    }

    // 슬롯 8개(Net.MaxSlots)의 작은 값(0~255)을 ulong 하나에 — 바이트 = 슬롯 (복제 구조체의 슬롯별 처치·사망·순위)
    public static class SlotBytes
    {
        public static int Get(ulong packed, int slot) => slot >= 0 && slot < 8 ? (int)(packed >> (slot * 8) & 0xFFUL) : 0;

        public static ulong Set(ulong packed, int slot, int value)
        {
            if (slot < 0 || slot >= 8) return packed;
            int shift = slot * 8;
            return (packed & ~(0xFFUL << shift)) | ((ulong)Mathf.Clamp(value, 0, 255) << shift);
        }

        public static ulong Add(ulong packed, int slot, int delta) => Set(packed, slot, Get(packed, slot) + delta);
    }

    // PVP 점수 (서버 쓰기): 슬롯별 처치 수·순위, 우승 슬롯, 휴전 끝
    public struct ScoreNet : INetworkSerializeByMemcpy
    {
        public ulong kills;             // 처치 수 (SlotBytes, 슬롯 8개)
        public ulong places;            // 순위 (0 = 아직 살아 있음 / 집계 전)
        public sbyte winner;            // 우승 슬롯, -1 = 진행 중·없음
        public float truceEnd;          // 휴전이 끝나는 서버 시각 (0 = 라운드 시작 전)
        public byte lobby;              // 1 = PVP 로비에서 시작한 경기 (끝나면 로비로)

        public static ScoreNet Empty => new ScoreNet { winner = -1 };
    }

    // 데스매치 경기 상태 (서버 쓰기, Deathmatch): 방식·슬롯별 처치/사망·시작/끝 시각·슬롯별 부활 시각·승자
    public struct DmNet : INetworkSerializeByMemcpy
    {
        public bool teams;              // 팀전(알파/브라보) / 개인전
        public ulong kills, deaths;     // 처치 / 사망 (SlotBytes, 슬롯 8개)
        public float startAt;           // 시작(카운트다운 끝) 서버 시각, 0 = 아직
        public float endAt;             // 제한 시간이 끝나는 서버 시각
        public float r0, r1, r2, r3, r4, r5, r6, r7;    // 부활 시각 (0 = 살아 있음)
        public sbyte winner;            // 팀전 = 팀 번호, 개인전 = 슬롯 / -1 = 진행 중, -2 = 무승부
        public byte bravo;              // 팀 배정 (bit = 그 슬롯이 브라보, GameRules.BravoMask)
        public byte lobby;              // 1 = PVP 로비에서 시작한 경기 (끝나면 로비로)
        public byte bots;               // 1 = 빈자리를 봇으로 채움 (0 = 사람만, 로비에서 정함)

        public static DmNet Empty => new DmNet { winner = -1, bravo = GameRules.DefaultBravoMask, bots = 1 };
    }

    // PVP 로비 (서버 쓰기, PvpLobby): 슬롯별 닉네임·사람/준비/브라보 팀 비트, 방식, 호스트 슬롯
    public struct LobbyNet : INetworkSerializeByMemcpy
    {
        public FixedString64Bytes n0, n1, n2, n3, n4, n5, n6, n7;   // 닉네임 (봇이면 빈 값)
        public ulong c0, c1, c2, c3, c4, c5, c6, c7;                // 조종하는 클라이언트 (봇 = Net.NoClient) — 클라이언트가 자기 슬롯을 찾는다
        public byte humans, ready, bravo;               // bit = 슬롯
        public byte mode;                               // 0 배틀로얄, 1 팀 데스매치, 2 개인 데스매치 (PvpMatch.ModeGames)
        public sbyte hostSlot;
        public byte capacity;                           // 정원 (NetSession.Capacity, 0 = 아직)
        public byte bots;                               // 1 = 데스매치 빈자리를 봇으로 채움
        public byte map;                                // 데스매치 맵 선택 (PvpMatch.MapScenes 번호, MapCount = 랜덤)
        public byte mapResolved;                        // 카운트다운 중 실제로 할 맵 (랜덤이면 여기서 정해짐, 255 = 아직)
        public float startAt;                           // 시작 카운트다운 끝 (서버 시각, 0 = 대기 중)
        public FixedString512Bytes result;              // 지난 경기 결과 (여러 줄)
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
