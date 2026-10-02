using System;
using UnityEngine;

namespace L4D
{
    // 기본 체력. 좀비/표적 등이 그대로 쓰고, 생존자는 SurvivorHealth 로 확장한다.
    public class Health : MonoBehaviour, IDamageable
    {
        public float maxHealth = 50f;
        public Team team = Team.Infected;

        public float Current { get; protected set; }
        public virtual bool IsAlive => Current > 0f;
        public Team Team => team;
        public float Normalized => maxHealth > 0f ? Current / maxHealth : 0f;

        public event Action<DamageInfo> Damaged;
        public event Action<DamageInfo> Died;

        protected virtual void Awake()
        {
            Current = maxHealth;
        }

        public virtual void TakeDamage(in DamageInfo info)
        {
            if (!IsAlive || info.amount <= 0f) return;
            Current = Mathf.Max(0f, Current - info.amount);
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
