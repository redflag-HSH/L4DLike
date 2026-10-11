using UnityEngine;

namespace L4D
{
    // 생존자 슬롯별 고정 정보 (슬롯 번호 = 캐릭터). 프리팹 하나에 슬롯 정보를 입혀 쓴다.
    // 협동은 0~3 (하진·도윤·미아·카터), PVP 로비(최대 8명)는 4~7 도 쓴다 — 모델은 슬롯 % 4 (Survivor.ApplySlot)
    public static class SurvivorRoster
    {
        public struct Entry
        {
            public string name;
            public Color color;
            public SurvivorAudio.VoiceType voice;
            public float voicePitch;
            public Vector3 formation; // 봇일 때 리더 기준 대형 위치
        }

        public static readonly Entry[] Slots =
        {
            new Entry { name = "하진", color = new Color(0.2f, 0.45f, 0.6f), voice = SurvivorAudio.VoiceType.Low, voicePitch = 1.04f, formation = new Vector3(0f, 0f, -1.8f) },
            new Entry { name = "도윤", color = new Color(0.3f, 0.55f, 0.3f), voice = SurvivorAudio.VoiceType.Low, voicePitch = 0.88f, formation = new Vector3(-1.8f, 0f, -1.8f) },
            new Entry { name = "미아", color = new Color(0.5f, 0.35f, 0.62f), voice = SurvivorAudio.VoiceType.High, voicePitch = 1f, formation = new Vector3(1.8f, 0f, -1.8f) },
            new Entry { name = "카터", color = new Color(0.78f, 0.45f, 0.2f), voice = SurvivorAudio.VoiceType.Low, voicePitch = 0.95f, formation = new Vector3(0f, 0f, -3.2f) },
            new Entry { name = "서준", color = new Color(0.72f, 0.24f, 0.24f), voice = SurvivorAudio.VoiceType.Low, voicePitch = 1f, formation = new Vector3(-1.8f, 0f, -3.2f) },
            new Entry { name = "엘리", color = new Color(0.2f, 0.62f, 0.62f), voice = SurvivorAudio.VoiceType.High, voicePitch = 1.08f, formation = new Vector3(1.8f, 0f, -3.2f) },
            new Entry { name = "태오", color = new Color(0.7f, 0.64f, 0.2f), voice = SurvivorAudio.VoiceType.Low, voicePitch = 0.92f, formation = new Vector3(-1.8f, 0f, -4.6f) },
            new Entry { name = "리나", color = new Color(0.78f, 0.42f, 0.62f), voice = SurvivorAudio.VoiceType.High, voicePitch = 0.95f, formation = new Vector3(1.8f, 0f, -4.6f) },
        };

        public static Entry Get(int slot) => Slots[Mathf.Clamp(slot, 0, Slots.Length - 1)];
    }
}
