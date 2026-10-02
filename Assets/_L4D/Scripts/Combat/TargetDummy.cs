using UnityEngine;

namespace L4D
{
    // 사격장 표적: 체력이 다하면 뒤로 넘어졌다가 잠시 후 다시 일어선다.
    public class TargetDummy : Health, IShoveable
    {
        public float resetDelay = 2.5f;
        public float fallSpeed = 420f;
        public Transform visual;
        public Renderer flashRenderer;

        float _fallAngle;
        float _resetTime;
        float _flash;
        Vector3 _fallAxis = Vector3.right;
        MaterialPropertyBlock _mpb;
        Color _baseColor;

        protected override void Awake()
        {
            base.Awake();
            team = Team.Infected;
            _mpb = new MaterialPropertyBlock();
            if (flashRenderer != null) _baseColor = flashRenderer.sharedMaterial.GetColor("_BaseColor");
        }

        public override void TakeDamage(in DamageInfo info)
        {
            if (!IsAlive) return;
            base.TakeDamage(info);
            _flash = info.headshot ? 1f : 0.6f;
            if (!IsAlive)
            {
                Vector3 d = info.direction;
                d.y = 0f;
                if (d.sqrMagnitude > 0.001f) _fallAxis = Vector3.Cross(Vector3.up, d.normalized);
                _resetTime = Time.time + resetDelay;
            }
        }

        public void Shove(Vector3 direction, GameObject by)
        {
            _flash = 0.4f;
        }

        void Update()
        {
            float target = IsAlive ? 0f : 85f;
            _fallAngle = Mathf.MoveTowards(_fallAngle, target, fallSpeed * Time.deltaTime);
            if (visual != null) visual.rotation = Quaternion.AngleAxis(_fallAngle, _fallAxis) * transform.rotation;

            if (!IsAlive && Time.time >= _resetTime) ResetHealth();

            if (flashRenderer != null)
            {
                _flash = Mathf.MoveTowards(_flash, 0f, Time.deltaTime * 5f);
                _mpb.SetColor("_BaseColor", Color.Lerp(_baseColor, Color.white, _flash));
                flashRenderer.SetPropertyBlock(_mpb);
            }
        }
    }
}
