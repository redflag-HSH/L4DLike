using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 인간형 적 무리 스포너 (씬에 배치, 서버 전용 로직): 시작 때(또는 생존자가 triggerDistance 안에 오면) 반경 안에 count 명을 스폰한다.
    // 한 캠프 = 한 무리(groupId) — 중립 무리는 한 명이 도발당하면 같이 적대로 바뀐다.
    public class HumanCamp : MonoBehaviour
    {
        public HumanFaction faction = HumanFaction.Hostile;
        public int count = 4;
        public float radius = 6f;
        [Tooltip("0 이면 시작 때, 아니면 생존자가 이 거리 안에 처음 올 때")]
        public float triggerDistance;
        [Tooltip("무기 (돌아가며). 비면 SMG")]
        public WeaponData[] weapons = new WeaponData[0];

        bool _spawned;
        float _startAt, _nextCheck;

        public bool Spawned => _spawned;

        void Start() => _startAt = Time.time + 1.2f;

        void Update()
        {
            if (_spawned || !Net.IsAuthority || Time.time < _startAt || Time.time < _nextCheck) return;
            _nextCheck = Time.time + 0.5f;
            if (Unity.Netcode.NetworkManager.Singleton != null && !Unity.Netcode.NetworkManager.Singleton.IsListening) return;
            if (triggerDistance > 0f && SpawnFinder.NearestSurvivorDistance(transform.position) > triggerDistance) return;
            Spawn();
        }

        // 에디터 Scene 뷰: 인간형 적 캠프 = 반경 원 (적대 빨강 / 중립 파랑) + 이름
        void OnDrawGizmos()
        {
            Color c = faction == HumanFaction.Hostile ? new Color(1f, 0.35f, 0.55f) : new Color(0.4f, 0.7f, 1f);
            Gizmos.color = c;
            ZombieNest.DrawCircle(transform.position, radius);
#if UNITY_EDITOR
            var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { normal = { textColor = c } };
            UnityEditor.Handles.Label(transform.position + Vector3.up * 2f, name + "\n" + (faction == HumanFaction.Hostile ? "약탈자 " : "중립 ") + count + "명", style);
#endif
        }

        public void Spawn()
        {
            _spawned = true;
            int group = Random.Range(1000, 1000000); // 캠프마다 다른 무리 번호 (서버에서만 의미)
            int made = 0;
            for (int i = 0; i < count * 4 && made < count; i++)
            {
                Vector2 c = made == 0 ? Vector2.zero : Random.insideUnitCircle * radius;
                if (!NavMesh.SamplePosition(transform.position + new Vector3(c.x, 0f, c.y), out NavMeshHit hit, 2.5f, NavMesh.AllAreas)) continue;
                WeaponData w = weapons != null && weapons.Length > 0 ? weapons[made % weapons.Length] : null;
                if (SpawnOne(faction, w, hit.position, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f), group) != null) made++;
            }
        }

        // 서버: 한 명 스폰 (프리팹은 진영별 남/여 중 무작위)
        public static HumanNPC SpawnOne(HumanFaction faction, WeaponData weapon, Vector3 position, Quaternion rotation, int group)
        {
            GameDatabase db = GameDatabase.I;
            if (db == null) return null;
            GameObject[] set = faction == HumanFaction.Hostile ? db.humanHostile : db.humanNeutral;
            if (set == null || set.Length == 0) return null;
            GameObject prefab = set[Random.Range(0, set.Length)];
            if (prefab == null) return null;
            if (weapon == null) weapon = db.smg;
            GameObject go = Instantiate(prefab, position, rotation);
            var npc = go.GetComponent<HumanNPC>();
            npc.Setup(faction, weapon, group);
            Net.Spawn(go);
            return npc;
        }
    }
}
