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

        [Header("Common Infected")]
        public SoundDef zombieGroan;
        public SoundDef zombieSnarl;
        public SoundDef zombieAlert;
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
        public SoundDef shutterMotor;
        public SoundDef shutterStop;
        public SoundDef panicButton;
        public SoundDef fireLoop;
        public SoundDef lampBuzz;
        public SoundDef alarmBell;   // 질주 이벤트 경보 (루프)
        public SoundDef boatHorn;
        public SoundDef boatEngine;  // 구조 보트 엔진 (루프)
        public SoundDef heliRotor;   // 구조 헬기 로터 (루프, 오픈 미션)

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
