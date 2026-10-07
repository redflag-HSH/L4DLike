using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 오픈 미션 거점의 감염자 무리: prespawn 이면 미션 시작 때 반경 안에 배회 좀비를 미리 깔아 둔다 (멀리서도 보여 루트를 짤 수 있게,
    // 미리 깐 좀비는 디렉터 상한·회수에서 빠진다). 특수 감염자는 생존자가 처음 triggerDistance 안에 들어올 때.
    // 서버 전용 로직 (네트워크 상태 없음, 스폰한 감염자는 디렉터가 네트워크 스폰).
    public class ZombieNest : MonoBehaviour
    {
        public int commons = 10;
        public float radius = 9f;
        public float triggerDistance = 80f;
        public bool spawnSpecial;
        public SpecialType special = SpecialType.Hunter;
        [Tooltip("배회 좀비를 미션 시작 때 미리 깐다 (끄면 예전처럼 다가갈 때)")]
        public bool prespawn = true;

        bool _fired, _commonsSpawned;
        float _nextCheck, _startAt;

        public bool Fired => _fired;

        void Start() => _startAt = Time.time + 1.2f;

        void Update()
        {
            if (_fired || !Net.IsAuthority || Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.5f;
            AIDirector d = AIDirector.I;
            if (d == null) return;
            if (prespawn && !_commonsSpawned && Time.time >= _startAt &&
                (Unity.Netcode.NetworkManager.Singleton == null || Unity.Netcode.NetworkManager.Singleton.IsListening))
                SpawnCommons(d);
            if (!d.IsActive || SpawnFinder.NearestSurvivorDistance(transform.position) > triggerDistance) return;
            Fire(d);
        }

        public void Fire(AIDirector d)
        {
            _fired = true;
            if (!_commonsSpawned) SpawnCommons(d);
            if (spawnSpecial) d.SpawnSpecialAt(special, transform.position);
        }

        void SpawnCommons(AIDirector d)
        {
            _commonsSpawned = true;
            int spawned = 0;
            for (int i = 0; i < commons * 3 && spawned < commons; i++)
            {
                Vector2 c = Random.insideUnitCircle * radius;
                Vector3 p = transform.position + new Vector3(c.x, 0f, c.y);
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 2.5f, NavMesh.AllAreas)) continue;
                if (d.SpawnCalm(hit.position, true) != null) spawned++;
            }
        }
    }
}
