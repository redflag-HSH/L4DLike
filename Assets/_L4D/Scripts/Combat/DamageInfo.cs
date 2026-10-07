using UnityEngine;

namespace L4D
{
    public enum Team { Survivor, Infected, Neutral }

    public enum DamageType { Bullet, Melee, Shove, Explosion, Fire, Infected, Fall, Bleed }

    // 맞은 부위 (Hitbox.part). 커먼 좀비는 팔/다리가 부위 체력을 가져 파괴된다
    public enum BodyPart : byte { None, Torso, Head, ArmL, ArmR, LegL, LegR }

    public struct DamageInfo
    {
        public float amount;
        public DamageType type;
        public Vector3 point;
        public Vector3 direction;
        public GameObject attacker;
        public Team attackerTeam;
        public bool headshot;
        public BodyPart part;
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
