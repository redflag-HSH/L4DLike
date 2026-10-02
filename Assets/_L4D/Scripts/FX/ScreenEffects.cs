using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace L4D
{
    // 플레이어 상태 → 전역 포스트프로세스: 흑백(채도), 저체력/다운 붉은 비네트. 대상은 이 클라이언트가 조종하는 생존자
    public class ScreenEffects : MonoBehaviour
    {
        public Volume volume;
        public SurvivorHealth target;
        public float baseVignette = 0.22f;

        Vignette _vignette;
        ColorAdjustments _color;
        float _saturation, _vig;
        Color _vigColor = Color.black;

        void Start()
        {
            if (volume == null) return;
            VolumeProfile profile = volume.profile; // 런타임 복제본 (에셋 수정 방지)
            profile.TryGet(out _vignette);
            profile.TryGet(out _color);
        }

        void Update()
        {
            Survivor me = Survivor.Local;
            if (me != null) target = me.SurvivorHealth;
            if (target == null) return;
            float dt = Time.deltaTime;

            float sat = target.IsDead ? -100f : target.IsBlackAndWhite ? -90f : target.IsIncapacitated ? -45f : 0f;
            float low = target.IsIncapacitated ? 1f : Mathf.Clamp01((40f - target.Total) / 40f);
            float vig = baseVignette + low * 0.22f;
            Color vigColor = Color.Lerp(Color.black, new Color(0.45f, 0f, 0f), low);

            _saturation = Mathf.MoveTowards(_saturation, sat, dt * 80f);
            _vig = Mathf.MoveTowards(_vig, vig, dt * 0.5f);
            _vigColor = Color.Lerp(_vigColor, vigColor, dt * 3f);

            if (_color != null) _color.saturation.Override(_saturation);
            if (_vignette != null)
            {
                _vignette.intensity.Override(_vig);
                _vignette.color.Override(_vigColor);
            }
        }
    }
}
