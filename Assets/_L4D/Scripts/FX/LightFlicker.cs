using UnityEngine;

namespace L4D
{
    // 드럼통 불/깨진 가로등 깜빡임
    [RequireComponent(typeof(Light))]
    public class LightFlicker : MonoBehaviour
    {
        public float speed = 8f;
        [Range(0f, 1f)] public float amount = 0.35f;

        Light _light;
        float _base, _seed;

        void Awake()
        {
            _light = GetComponent<Light>();
            _base = _light.intensity;
            _seed = Random.value * 100f;
        }

        void Update()
        {
            float n = Mathf.PerlinNoise(_seed, Time.time * speed);
            _light.intensity = _base * (1f - amount + n * amount * 2f);
        }
    }
}
