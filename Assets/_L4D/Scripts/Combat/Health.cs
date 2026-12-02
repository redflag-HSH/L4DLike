using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 기본 체력. 좀비/표적 등이 그대로 쓰고, 생존자는 SurvivorHealth 로 확장한다.
    // 서버 권한: 피해는 서버에서만 적용되고 현재 체력은 모든 피어에 복제된다 (보스 바, 사격자의 처치 예측).
    public class Health : NetBehaviour, IDamageable
    {
        public float maxHealth = 50f;
        public Team team = Team.Infected;

        readonly NetworkVariable<float> _current = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        public float Current
        {
            get => _current.Value;
            protected set
            {
                if (Auth) _current.Value = value;
            }
        }

        public virtual bool IsAlive => Current > 0f;
        public Team Team => team;
        public float Normalized => maxHealth > 0f ? Current / maxHealth : 0f;

        public event Action<DamageInfo> Damaged;
        // 서버: 들어온 피해를 바꾼다 (잠든 좀비의 근접 즉사 등). 없으면 그대로
        public Func<DamageInfo, float> ModifyDamage;
        public event Action<DamageInfo> Died;

        // 클라이언트는 쓰지 않고 스폰 시 서버 값을 받는다
        protected virtual void Awake()
        {
            if (Auth) Current = maxHealth;
        }

        // 서버에서만 실제로 적용된다 (클라이언트의 사격은 서버에 보고되어 거기서 호출)
        public virtual void TakeDamage(in DamageInfo info)
        {
            if (!Auth || !IsAlive || info.amount <= 0f) return;
            float amount = ModifyDamage != null ? ModifyDamage(info) : info.amount;
            Current = Mathf.Max(0f, Current - amount);
            Damaged?.Invoke(info);
            if (Current <= 0f) Die(info);
        }

        protected virtual void Die(in DamageInfo info)
        {
            Died?.Invoke(info);
        }

        public virtual void ResetHealth()
        {
            Current = maxHealth;
        }

        protected void RaiseDamaged(in DamageInfo info) => Damaged?.Invoke(info);
        protected void RaiseDied(in DamageInfo info) => Died?.Invoke(info);
    }
}
