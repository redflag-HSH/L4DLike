using System;
using UnityEngine;

namespace L4D
{
    // 생존자 목소리 한 벌 (낮은 목소리 / 높은 목소리)
    [Serializable]
    public class SurvivorVoice
    {
        public SoundDef hurt;     // 짧은 신음
        public SoundDef hurtBig;  // 큰 피해
        public SoundDef incap;    // 다운 비명
        public SoundDef death;
        public SoundDef help;     // 제압당했을 때 도움 요청
        public SoundDef revive;   // 소생 직후 숨 몰아쉬기
        public SoundDef gag;      // 담즙 구역질
    }

    // 전체 효과음/음악 레퍼런스 (Generated/Data/SoundBank.asset, AudioFactory 가 매 빌드 채움)
    public class SoundBank : ScriptableObject
    {
        [Header("Combat")]
        public SoundDef shoveSwing;
        public SoundDef shoveHit;
        public SoundDef meleeFlesh;
        public SoundDef meleeWall;
        public SoundDef bulletFlesh;
        public SoundDef bulletHeadshot;
        public SoundDef bulletConcrete;
        public SoundDef bulletMetal;
        public SoundDef uiHeadshot;
        public SoundDef casingBrass;   // 황동 탄피가 바닥에 튕김
        public SoundDef casingShell;   // 산탄 탄피가 바닥에 튕김

        [Header("Survivor")]
        public SoundDef footstep;
        public SoundDef land;
        public SoundDef vault;   // 파쿠르: 손으로 짚고 넘기/올라서기
        public SoundDef slide;   // 파쿠르: 슬라이딩 마찰
        public SoundDef earRing;
        public SurvivorVoice voiceLow;
        public SurvivorVoice voiceHigh;

        [Header("Items")]
        public SoundDef medkitOpen;
        public SoundDef bandageLoop;
        public SoundDef medkitDone;
        public SoundDef pillsRattle;
        public SoundDef pillsUse;
        public SoundDef pickupWeapon;
        public SoundDef pickupAmmo;
        public SoundDef pickupItem;
        public SoundDef flashlightClick;
        public SoundDef inventoryOpen;   // 인벤토리 열기·닫기 = 가방 지퍼 (InventoryView)
        public SoundDef inventoryClose;

        [Header("투척물")]
        public SoundDef grenadePin;     // 핀 뽑기 (수류탄·연막탄·파이프 폭탄 — 팔을 젖힐 때)
        public SoundDef lighterFlick;   // 화염병 심지에 불붙이기
        public SoundDef grenadeBounce;  // 금속 통이 바닥에 튕김
        public SoundDef explosion;      // 수류탄·파이프 폭탄 폭발
        public SoundDef pipeBeep;       // 파이프 폭탄 삐삐
        public SoundDef smokePop;       // 연막탄 터짐 + 쉬익
        public SoundDef glassBreak;     // 병 깨짐 (화염병·담즙병)
        public SoundDef fireIgnite;     // 화염병 불이 확 붙음

        [Header("Common Infected")]
        public SoundDef zombieGroan;
        public SoundDef zombieSnarl;
        public SoundDef zombieAlert;
        public SoundDef zombieRoar;      // 포효 (발견한 좀비가 서서 지르면 호드 — 2026-12-01 좀비 개편)
        public SoundDef zombieSleepWarn;  // 잠든 좀비가 경고 인식할 때 짧게 그르렁 (크게 꿈틀 → 멈춰 섬)
        public SoundDef zombieAttack;
        public SoundDef zombieHit;
        public SoundDef zombieStagger;
        public SoundDef zombieDeath;
        public SoundDef bodyFall;
        public SoundDef gib;
        public SoundDef hordeRoar;

        [Header("Hunter")]
        public SoundDef hunterIdle;
        public SoundDef hunterWarn;
        public SoundDef hunterPounce;
        public SoundDef hunterShred;
        public SoundDef hunterDeath;

        [Header("Boomer")]
        public SoundDef boomerIdle;
        public SoundDef boomerVomit;
        public SoundDef boomerExplode;

        [Header("Smoker")]
        public SoundDef smokerIdle;
        public SoundDef smokerTongue;
        public SoundDef smokerPull;
        public SoundDef smokerDeath;

        [Header("Tank")]
        public SoundDef tankIdle;
        public SoundDef tankRoar;
        public SoundDef tankDeath;
        public SoundDef tankStep;
        public SoundDef tankPunchSwing;
        public SoundDef tankPunchHit;
        public SoundDef tankRockLift;
        public SoundDef tankRockThrow;
        public SoundDef tankRockBreak;

        [Header("World")]
        public SoundDef carAlarm;
        public SoundDef doorOpen;
        public SoundDef doorClose;
        public SoundDef doorLocked;  // 열쇠로 잠긴 문 손잡이 덜컥 (열쇠 없이 E)
        public SoundDef doorUnlock;  // 열쇠를 돌려 자물쇠가 풀림
        public SoundDef keyPickup;   // 열쇠 줍기 (짤랑)
        public SoundDef lockpickFiddle; // 락픽: 자물쇠에 도구를 꽂아 더듬음 (시작)
        public SoundDef lockpickTick;   // 락픽: 피스가 원판 홈을 지나 딸깍 (하는 사람만)
        public SoundDef lockpickSnap;   // 락픽 실패: 픽이 튕겨 스프링 쇳소리 (소음)
        public SoundDef shutterMotor;
        public SoundDef shutterStop;
        public SoundDef panicButton;
        public SoundDef fireLoop;
        public SoundDef lampBuzz;
        public SoundDef alarmBell;   // 질주 이벤트 경보 (루프)
        public SoundDef boatHorn;
        public SoundDef boatEngine;  // 구조 보트 엔진 (루프)
        public SoundDef heliRotor;   // 구조 헬기 로터 (루프, 오픈 미션)
        public SoundDef trainLoop;   // 달리는 열차 주행음 (루프, 챕터 6)

        [Header("Music / Ambience (2D)")]
        public AudioClip ambience;
        public AudioClip heartbeat;
        public AudioClip musicCalm;
        public AudioClip musicCombat;
        public AudioClip musicTank;
        public AudioClip musicIncap;

        [Header("Stingers")]
        public AudioClip stingerHorde;
        public AudioClip stingerPanic;
        public AudioClip stingerHunter;
        public AudioClip stingerBoomer;
        public AudioClip stingerSmoker;
        public AudioClip stingerTank;
        public AudioClip stingerRescue;
        public AudioClip stingerVictory;
        public AudioClip stingerDefeat;
    }
}
