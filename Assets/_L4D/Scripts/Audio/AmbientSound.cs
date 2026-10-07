using UnityEngine;

namespace L4D
{
    // 레벨 오브젝트의 지속음 (드럼통 불, 고장난 전등 등). 리스너가 들을 수 있는 거리일 때만 루프를 켠다. 설정의 "환경음" 볼륨을 따른다
    public class AmbientSound : MonoBehaviour
    {
        public SoundDef sound;
        [Range(0f, 2f)] public float volume = 1f;

        int _handle;
        float _nextCheck;

        void Update()
        {
            if (Time.time < _nextCheck || sound == null || !sound.IsValid) return;
            _nextCheck = Time.time + Random.Range(0.4f, 0.6f);
            Transform listener = Sfx.Listener;
            if (listener == null) return;

            bool want = (listener.position - transform.position).sqrMagnitude < (sound.maxDistance + 3f) * (sound.maxDistance + 3f);
            bool on = Sfx.IsPlaying(_handle);
            if (want && !on) _handle = Sfx.Loop(sound, transform, volume, false, true, GameSettings.Bus.Ambience);
            else if (!want && on)
            {
                Sfx.Stop(_handle, 0.5f);
                _handle = 0;
            }
        }

        void OnDisable()
        {
            Sfx.Stop(_handle, 0.2f);
            _handle = 0;
        }
    }
}
