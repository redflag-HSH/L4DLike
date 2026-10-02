using UnityEngine;

namespace L4D
{
    public enum Team { Survivor, Infected, Neutral }

    public enum DamageType { Bullet, Melee, Shove, Explosion, Fire, Infected, Fall, Bleed }

    public struct DamageInfo
    {
        public float amount;
        public DamageType type;
        public Vector3 point;
        public Vector3 direction;
        public GameObject attacker;
        public Team attackerTeam;
        public bool headshot;
        [Tooltip("경직/넉백 세기 (0 = 없음)")]
        public float stagger;
    }

    public interface IDamageable
    {
        bool IsAlive { get; }
        Team Team { get; }
        void TakeDamage(in DamageInfo info);
    }

    // 밀치기(F)에 반응하는 대상 (좀비, 특수 감염자)
    public interface IShoveable
    {
        void Shove(Vector3 direction, GameObject by);
    }
}
