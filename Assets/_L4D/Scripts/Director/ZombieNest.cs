using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 오픈 미션 거점의 감염자 무리: prespawn 이면 미션 시작 때 반경 안에 배회 좀비를 미리 깔아 둔다 (멀리서도 보여 루트를 짤 수 있게,
    // 미리 깐 좀비는 디렉터 상한·회수에서 빠진다). 특수 감염자는 생존자가 처음 triggerDistance 안에 들어올 때 — 평온하게 서성이다 알아채면 교전.
    // 둥지의 커먼·특수는 한 무리(GroupId): 하나가 깨면 함께 깬다 (2026-12-01 좀비 개편).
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
        [Tooltip("둥지 좀비가 잠들어 있을 확률 (둥지째, GTFO 식 — 2026-12-01)")]
        [Range(0f, 1f)] public float sleepChance = 0.5f;

        bool _fired, _commonsSpawned;
        int _group;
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
            if (spawnSpecial) d.SpawnSpecialAt(special, transform.position, true, Group(d));
        }

        // 에디터 Scene 뷰: 거점 둥지 = 연두색 원(배회 좀비가 깔리는 반경) + 흐린 원(특수 감염자가 깨는 거리)
        void OnDrawGizmos()
        {
            var c = new Color(0.75f, 1f, 0.45f);
            Gizmos.color = c;
            DrawCircle(transform.position, radius);
            Gizmos.color = new Color(c.r, c.g, c.b, 0.15f);
            DrawCircle(transform.position, triggerDistance);
#if UNITY_EDITOR
            var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { normal = { textColor = c } };
            UnityEditor.Handles.Label(transform.position + Vector3.up * 2f, name + "\n둥지 커먼 " + commons + (spawnSpecial ? " + " + special : ""), style);
#endif
        }

        public static void DrawCircle(Vector3 center, float r)
        {
            const int seg = 40;
            for (int i = 0; i < seg; i++)
            {
                float a0 = i * Mathf.PI * 2f / seg, a1 = (i + 1) * Mathf.PI * 2f / seg;
                Gizmos.DrawLine(center + new Vector3(Mathf.Cos(a0), 0.1f, Mathf.Sin(a0)) * r, center + new Vector3(Mathf.Cos(a1), 0.1f, Mathf.Sin(a1)) * r);
            }
        }

        void SpawnCommons(AIDirector d)
        {
            _commonsSpawned = true;
            int group = Group(d), spawned = 0;
            bool sleep = !GameRules.PvpArena && Random.value < sleepChance;
            for (int i = 0; i < commons * 3 && spawned < commons; i++)
            {
                Vector2 c = Random.insideUnitCircle * radius;
                Vector3 p = transform.position + new Vector3(c.x, 0f, c.y);
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 2.5f, NavMesh.AllAreas)) continue;
                CommonInfected z = d.SpawnCalm(hit.position, true, true, group: group);
                if (z == null) continue;
                spawned++;
                if (sleep) z.SetSleeping();
            }
        }

        int Group(AIDirector d)
        {
            if (_group == 0) _group = d.NewGroupId();
            return _group;
        }
    }
}
