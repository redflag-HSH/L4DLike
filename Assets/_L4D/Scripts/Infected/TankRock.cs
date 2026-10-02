using UnityEngine;

namespace L4D
{
    // 탱크 바위: 생존자 근처를 지나가거나 무언가에 부딪히면 부서지며 피해 + 넉백
    public class TankRock : MonoBehaviour
    {
        public Tank owner;
        public float damage = 24f;
        public float knockback = 9f;
        public float hitRadius = 1.3f;

        bool _done;
        float _spawnTime;

        void Start()
        {
            _spawnTime = Time.time;
            Destroy(gameObject, 6f);
        }

        void Update()
        {
            if (_done) return;
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                if ((s.ChestPosition - transform.position).sqrMagnitude < hitRadius * hitRadius)
                {
                    Hit(s);
                    Break();
                    return;
                }
            }
        }

        void OnCollisionEnter(Collision c)
        {
            if (_done || Time.time - _spawnTime < 0.1f) return;
            Break();
        }

        void Hit(Survivor s)
        {
            Vector3 dir = GetComponent<Rigidbody>().linearVelocity;
            dir.y = 0f;
            dir = dir.sqrMagnitude > 0.01f ? dir.normalized : Vector3.forward;
            s.SurvivorHealth.TakeDamage(new DamageInfo
            {
                amount = damage, type = DamageType.Infected, point = s.ChestPosition, direction = dir,
                attacker = owner != null ? owner.gameObject : gameObject, attackerTeam = Team.Infected,
            });
            if (!s.IsIncapacitated) s.Motor.AddImpulse(dir * knockback + Vector3.up * 4f);
        }

        void Break()
        {
            _done = true;
            Sfx.Play(Sfx.Bank.tankRockBreak, transform.position);
            FX.Impact(transform.position, Vector3.up, Surface.Environment);
            FX.SmokeBurst(transform.position);
            Destroy(gameObject);
        }
    }
}
