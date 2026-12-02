using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // RPC/NetworkVariable 로 주고받는 작은 구조체들 (memcpy 직렬화)

    // 상호작용 손짓 (Interactor): 대상 자리 · 서버 시작 시각 · 종류 (InteractMotion)
    public struct GestureNet : INetworkSerializeByMemcpy
    {
        public Vector3 point;
        public float start;
        public byte kind;
    }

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

    // 무기 가방의 무기 칸 (서버 쓰기, SurvivorInventory · 내려놓은 가방 GearPickup): GameDatabase.WeaponAt 번호(-1 = 비어 있음) + 남은 탄
    public struct BagWeaponNet : INetworkSerializeByMemcpy
    {
        public sbyte weapon;
        public short magazine, reserve;

        public static BagWeaponNet Empty => new BagWeaponNet { weapon = -1 };
        public bool IsEmpty => weapon < 0;
    }

    // 모닥불 경기 상태 (서버 쓰기, Holdout — 2026-12-02): 각 피어가 Net.Now 로 지금 날짜·낮밤을 계산한다.
    //   역할은 여기 없다 (서버만 앎 — 각자 자기 역할만 RPC 로 받는다). 끝나면 reveal 로 컬티스트를 모두에게 공개
    public struct HoldNet : INetworkSerializeByMemcpy
    {
        public float start;             // 1일차 낮이 시작한 서버 시각 (0 = 아직)
        public float shift;             // 개발 명령이 앞당긴 시간 (낮밤 계산에 더한다)
        public byte state;              // 0 대기 · 1 진행 · 2 구조 헬기 · 3 끝
        public byte winner;             // 0 진행 중 · 1 생존자 · 2 컬티스트 · 3 아무도
        public byte cultists;           // 컬티스트 수 (모두가 안다)
        public byte reveal;             // 끝난 뒤 공개하는 컬티스트 슬롯 (bit)
        public byte escaped;            // 헬기에 탄 슬롯 (bit)
        public byte lobby;              // 1 = 전진 기지에서 시작한 경기 (끝나면 기지로)
        public short scrap;             // 공용 고철 (바리케이드 수리)
        public float bellAt;            // 마지막으로 종이 울린 서버 시각
        public float rescueAt;          // 구조 헬기가 접근을 시작한 서버 시각 (0 = 아직)
        public ulong warm;              // 슬롯별 체온 0~255 (SlotBytes, 0.5초마다)
    }

    // 모닥불 연료 (서버 쓰기, Bonfire): 각 피어가 fuel - rate × (Net.Now - at) 으로 지금 연료를 계산한다 (장작·방화범·낮밤이 바뀔 때만 다시 씀)
    public struct FireNet : INetworkSerializeByMemcpy
    {
        public float fuel, at, rate;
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
        // 팀 라운드전 (rounds = 1): 지금 라운드(1~), 팀별 라운드 승리, 라운드 시작(준비 끝)·제한 시간 끝·결정 시각, 라운드 승자(-1 진행 중, 0/1 팀, -2 무승부)와 이유
        public byte rounds, round, winsA, winsB;
        public float roundStart, roundEnd, roundOverAt;
        public sbyte roundWinner;
        public byte roundCause;         // 0 섬멸 · 1 시간 종료(생존 인원) · 2 시간 종료(남은 체력) · 3 시간 종료 무승부

        public static DmNet Empty => new DmNet { winner = -1, bravo = GameRules.DefaultBravoMask, bots = 1, roundWinner = -1 };
    }

    // PVP 로비 (서버 쓰기, PvpLobby): 슬롯별 닉네임·사람/준비/브라보 팀 비트, 방식, 호스트 슬롯
    public struct LobbyNet : INetworkSerializeByMemcpy
    {
        public FixedString64Bytes n0, n1, n2, n3, n4, n5, n6, n7;   // 닉네임 (봇이면 빈 값)
        public ulong c0, c1, c2, c3, c4, c5, c6, c7;                // 조종하는 클라이언트 (봇 = Net.NoClient) — 클라이언트가 자기 슬롯을 찾는다
        public byte humans, ready, bravo;               // bit = 슬롯
        public byte mode;                               // 0 모닥불, 1 팀 데스매치, 2 개인 데스매치, 3 팀 라운드전, 4 캠페인, 5 오픈 미션 (PvpMatch)
        public sbyte hostSlot;
        public byte capacity;                           // 정원 (NetSession.Capacity, 0 = 아직)
        public byte bots;                               // 1 = 데스매치 빈자리를 봇으로 채움
        public byte map;                                // 맵 선택 (데스매치 = PvpMatch.MapScenes 번호 · 오픈 미션 = FieldNames 번호, 그 수 = 랜덤) / 캠페인 챕터 (0~4)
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
