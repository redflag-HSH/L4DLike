using System;
using UnityEngine;

namespace L4D
{
    // 사용자 설정 (PlayerPrefs, 이 PC 에만 저장). 볼륨은 0~1 배율이고 즉시 적용된다.
    //   마스터 = AudioListener.volume / 효과음 = Sfx 보이스 / 환경음 = 앰비언스 레이어 + AmbientSound / 음악 = 음악 레이어 + 스팅어
    // 키 설정은 GameInput 이 따로 저장한다.
    public static class GameSettings
    {
        public enum Bus { Sfx, Ambience }

        const string KMaster = "l4d.vol.master", KSfx = "l4d.vol.sfx", KAmb = "l4d.vol.amb", KMusic = "l4d.vol.music";
        const string KSens = "l4d.sens", KInvert = "l4d.invertY";

        static bool _loaded;
        static float _master = 1f, _sfx = 1f, _ambience = 1f, _music = 1f, _sensitivity = 1f;
        static bool _invertY;

        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _loaded = false;
            Changed = null;
        }

        static void Load()
        {
            if (_loaded) return;
            _loaded = true;
            _master = PlayerPrefs.GetFloat(KMaster, 1f);
            _sfx = PlayerPrefs.GetFloat(KSfx, 1f);
            _ambience = PlayerPrefs.GetFloat(KAmb, 1f);
            _music = PlayerPrefs.GetFloat(KMusic, 1f);
            _sensitivity = PlayerPrefs.GetFloat(KSens, 1f);
            _invertY = PlayerPrefs.GetInt(KInvert, 0) != 0;
            AudioListener.volume = _master;
        }

        public static float Master { get { Load(); return _master; } set => Set(ref _master, value, KMaster); }
        public static float Sfx { get { Load(); return _sfx; } set => Set(ref _sfx, value, KSfx); }
        public static float Ambience { get { Load(); return _ambience; } set => Set(ref _ambience, value, KAmb); }
        public static float Music { get { Load(); return _music; } set => Set(ref _music, value, KMusic); }

        // 마우스 감도 배율 (0.2 ~ 3)
        public static float Sensitivity
        {
            get { Load(); return _sensitivity; }
            set
            {
                Load();
                _sensitivity = Mathf.Clamp(value, 0.2f, 3f);
                PlayerPrefs.SetFloat(KSens, _sensitivity);
                Changed?.Invoke();
            }
        }

        public static bool InvertY
        {
            get { Load(); return _invertY; }
            set
            {
                Load();
                _invertY = value;
                PlayerPrefs.SetInt(KInvert, value ? 1 : 0);
                Changed?.Invoke();
            }
        }

        public static float BusVolume(Bus bus) => bus == Bus.Ambience ? Ambience : Sfx;

        static void Set(ref float field, float value, string key)
        {
            Load();
            field = Mathf.Clamp01(value);
            PlayerPrefs.SetFloat(key, field);
            if (key == KMaster) AudioListener.volume = field;
            Changed?.Invoke();
        }

        // 시작할 때 한 번 (마스터 볼륨을 리스너에 반영)
        public static void Apply()
        {
            Load();
            AudioListener.volume = _master;
        }

        public static void Save() => PlayerPrefs.Save();

        public static void ResetAudio()
        {
            Master = Sfx = Ambience = Music = 1f;
        }

        public static string Describe() =>
            $"master={Master:F2} sfx={Sfx:F2} amb={Ambience:F2} music={Music:F2} sens={Sensitivity:F2} invertY={InvertY}";
    }
}
