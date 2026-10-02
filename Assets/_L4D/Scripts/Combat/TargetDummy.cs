using UnityEngine;

namespace L4D
{
    // 사격장 표적: 체력이 다하면 뒤로 넘어졌다가 잠시 후 다시 일어선다.
    // 네트워크: 체력은 서버 권한(복제), 넘어짐/깜빡임은 각 피어가 복제된 체력 변화를 보고 그린다.
    public class TargetDummy : Health, IShoveable
    {
        public float resetDelay = 2.5f;
        public float fallSpeed = 420f;
        public Transform visual;
        public Renderer flashRenderer;

        float _fallAngle;
        float _resetTime;
        float _flash;
        float _lastHealth;
        Vector3 _fallAxis = Vector3.right;
        MaterialPropertyBlock _mpb;
        Color _baseColor;

        protected override void Awake()
        {
            base.Awake();
            team = Team.Infected;
            _mpb = new MaterialPropertyBlock();
            if (flashRenderer != null) _baseColor = flashRenderer.sharedMaterial.GetColor("_BaseColor");
            _lastHealth = maxHealth;
        }

        public override void TakeDamage(in DamageInfo info)
        {
            if (!Auth || !IsAlive) return;
            base.TakeDamage(info);
            if (!IsAlive) _resetTime = Time.time + resetDelay;
        }

        public void Shove(Vector3 direction, GameObject by)
        {
            _flash = 0.4f;
        }

        void Update()
        {
            // 체력이 줄면 깜빡이고, 0 이 되면 사격자 반대쪽(카메라 기준 뒤)으로 넘어진다
            float hp = Current;
            if (hp < _lastHealth - 0.01f)
            {
                _flash = hp <= 0f ? 1f : 0.6f;
                Survivor viewer = Survivor.Local;
                if (hp <= 0f && viewer != null)
                {
                    Vector3 d = transform.position - viewer.Position;
                    d.y = 0f;
                    if (d.sqrMagnitude > 0.001f) _fallAxis = Vector3.Cross(Vector3.up, d.normalized);
                }
            }
            _lastHealth = hp;

            float target = IsAlive ? 0f : 85f;
            _fallAngle = Mathf.MoveTowards(_fallAngle, target, fallSpeed * Time.deltaTime);
            if (visual != null) visual.rotation = Quaternion.AngleAxis(_fallAngle, _fallAxis) * transform.rotation;

            if (Auth && !IsAlive && Time.time >= _resetTime) ResetHealth();

            if (flashRenderer != null)
            {
                _flash = Mathf.MoveTowards(_flash, 0f, Time.deltaTime * 5f);
                _mpb.SetColor("_BaseColor", Color.Lerp(_baseColor, Color.white, _flash));
                flashRenderer.SetPropertyBlock(_mpb);
            }
        }
    }
}
