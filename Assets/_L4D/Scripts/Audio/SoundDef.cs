using System;
using UnityEngine;

namespace L4D
{
    // 사운드 하나의 재생 규칙: 변형 클립 + 볼륨/피치 랜덤 + 3D 거리 + 동시 재생 제한.
    // 에디터 AudioFactory 가 채운다 (SoundBank, WeaponData.sounds). 재생은 Sfx 가 한다.
    [Serializable]
    public class SoundDef
    {
        public string id;
        public AudioClip[] clips;
        [Range(0f, 2f)] public float volume = 1f;
        public Vector2 pitch = new Vector2(0.96f, 1.04f);
        [Tooltip("이 거리까지는 최대 음량")]
        public float minDistance = 2f;
        [Tooltip("이 거리에서 무음")]
        public float maxDistance = 40f;
        [Range(0f, 1f)] public float spatialBlend = 1f;
        [Tooltip("같은 사운드 동시 재생 수")]
        public int maxVoices = 4;
        [Tooltip("동시 재생 수를 넘으면 가장 오래된 것을 끊는다 (총성). 끄면 새 소리를 버린다 (목소리)")]
        public bool stealOldest;
        [Tooltip("같은 사운드 재생 최소 간격 (초)")]
        public float cooldown;
        [Tooltip("0 = 가장 중요, 256 = 가장 덜 중요. 보이스가 모자라면 덜 중요한 것부터 끊는다")]
        [Range(0, 256)] public int priority = 128;
        [Header("거리 곡선 (Sfx.RolloffAt)")]
        [Tooltip("감쇠 지수: (minDistance / 거리)^이 값 — 작을수록 멀리까지 남는다")]
        public float falloff = 0.85f;
        [Tooltip("maxDistance 의 이 비율부터 0 으로 페이드")]
        [Range(0.1f, 0.99f)] public float fadeOutFrom = 0.5f;
        [Tooltip("이 거리 안에서는 0 → fadeInTo 에서 최대 (먼 총성 층: 가까이에서는 가까운 총성만). 0 = 없음")]
        public float fadeInFrom;
        public float fadeInTo;

        public bool IsValid => clips != null && clips.Length > 0;
    }
}
