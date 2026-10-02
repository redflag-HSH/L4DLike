using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 탱크 바위: 생존자 근처를 지나가거나 무언가에 부딪히면 부서지며 피해 + 넉백.
    // 네트워크 프리팹: 서버가 물리를 돌리고 NetworkTransform 이 옮긴다 (클라이언트는 키네마틱). 부서지는 연출은 RPC 로 모두에게.
    [RequireComponent(typeof(Rigidbody))]
    public class TankRock : NetBehaviour
    {
        [System.NonSerialized] public Tank owner;
        public float damage = 24f;
        public float knockback = 9f;
        public float hitRadius = 1.3f;
        public float lifetime = 6f;

        Rigidbody _rb;
        bool _done;
        float _spawnTime;

        void Awake() => _rb = GetComponent<Rigidbody>();

        // 서버: 스폰 직전에 던진다
        public void Launch(Vector3 velocity)
        {
            _rb.isKinematic = false;
            _rb.linearVelocity = velocity;
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) _rb.isKinematic = true;
        }

        void Start()
        {
            _spawnTime = Time.time;
            if (Auth) Invoke(nameof(Expire), lifetime);
        }

        void Expire() => Net.Despawn(gameObject);

        void Update()
        {
            if (!Auth || _done) return;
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
            if (!Auth || _done || Time.time - _spawnTime < 0.1f) return;
            Break();
        }

        void Hit(Survivor s)
        {
            Vector3 dir = _rb.linearVelocity;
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
            BreakFx(transform.position);
            if (IsSpawned && Net.IsOnline) BreakRpc(transform.position);
            Net.Despawn(gameObject);
        }

        [Rpc(SendTo.NotServer)]
        void BreakRpc(Vector3 position) => BreakFx(position);

        static void BreakFx(Vector3 position)
        {
            Sfx.Play(Sfx.Bank.tankRockBreak, position);
            FX.Impact(position, Vector3.up, Surface.Environment);
            FX.SmokeBurst(position);
        }
    }
}
