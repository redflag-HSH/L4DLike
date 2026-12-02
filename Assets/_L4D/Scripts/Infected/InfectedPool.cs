using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

namespace L4D
{
    // 커먼 좀비 오브젝트 풀 (각 피어 로컬). 좀비를 띄울 때마다 Instantiate(게임오브젝트 ~40개·콜라이더 ~10개·PlayableGraph·NetworkObject)하고
    // 시체를 12초 뒤 파괴하던 것을, 꺼둔 개체를 돌려놓고 다시 쓴다 (CommonInfected.PrepareReuse 가 상태를 처음처럼 되돌린다).
    // 네트워크: NGO 프리팹 핸들러(INetworkPrefabInstanceHandler)를 서버·클라이언트 모두 등록 → 서버의 Spawn/Despawn 에 맞춰
    //   클라이언트도 풀에서 꺼내고 돌려놓는다. 서버는 Get → Net.Spawn, 디스폰(Net.Despawn → Despawn(true))은 NGO 가 핸들러 Destroy → Release 를 부른다.
    //   오프라인은 Net.Despawn 이 바로 Release.
    // 풀의 개체는 지금 씬의 루트에 꺼진 채 둔다 (부모를 바꾸지 않음 — 스폰 전 NetworkObject 의 부모 변경은 NGO 가 되돌린다).
    //   씬이 바뀌면 씬과 함께 사라지고 남은 참조는 건너뛴다. Prewarm = 씬 시작 때 미리 만들어 첫 호드의 생성 끊김을 로딩으로 옮김
    public static class InfectedPool
    {
        // 개발용 A/B (DevTools.Pool). 끄면 예전처럼 Instantiate / Destroy
        public static bool Enabled = true;
        public static int Created, Reused, Released;

        static readonly Stack<CommonInfected> Free = new Stack<CommonInfected>();
        static Scene _scene;
        static NetworkManager _registered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Enabled = true;
            Created = Reused = Released = 0;
            Free.Clear();
            _scene = default;
            _registered = null;
        }

        static GameObject Prefab => GameDatabase.I != null ? GameDatabase.I.commonInfected : null;

        // 지금 풀에서 기다리는 수 (씬이 바뀌어 사라진 개체는 뺀다)
        public static int FreeCount
        {
            get
            {
                SyncScene();
                return Free.Count;
            }
        }

        // 씬이 바뀌면 이전 씬의 개체는 씬과 함께 파괴됐다 → 목록을 비운다
        static void SyncScene()
        {
            Scene active = SceneManager.GetActiveScene();
            if (active == _scene) return;
            _scene = active;
            Free.Clear();
        }

        // 각 피어: 씬 시작 때 (살아 있는 것 포함) count 마리까지 미리 만든다 (NavMesh 위 near 근처에서 한 번 깨워 Awake·그래프를 끝내 두고 끈다).
        // 중간 참가 클라이언트는 이미 동기화된 좀비가 있어 그만큼 덜 만든다
        public static void Prewarm(int count, Vector3 near)
        {
            GameObject prefab = Prefab;
            if (!Enabled || prefab == null) return;
            SyncScene();
            if (NavMesh.SamplePosition(near, out NavMeshHit hit, 50f, NavMesh.AllAreas)) near = hit.position;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            int made = 0;
            while (Free.Count + CommonInfected.All.Count < count)
            {
                CommonInfected z = Create(near, Quaternion.identity);
                if (z == null) break;
                z.gameObject.SetActive(false);
                Free.Push(z);
                made++;
            }
            if (made > 0) Debug.Log($"[L4D] 좀비 풀 미리 만들기: {made}마리 {sw.Elapsed.TotalMilliseconds:F1}ms ({sw.Elapsed.TotalMilliseconds / made:F2}ms 씩)");
        }

        static CommonInfected Create(Vector3 position, Quaternion rotation)
        {
            GameObject go = Object.Instantiate(Prefab, position, rotation);
            go.name = Prefab.name;
            // 좀비는 네트워크 부모 동기화를 쓰지 않는다 (쓰면 스폰 전·오프라인의 부모 변경을 NGO 가 되돌리고 오류를 낸다)
            if (go.TryGetComponent(out NetworkObject no)) no.AutoObjectParentSync = false;
            Created++;
            return go.GetComponent<CommonInfected>();
        }

        // 각 피어: 꺼내기 — 위치를 잡고 상태를 처음처럼 되돌린 뒤 켠다 (서버는 이어서 Net.Spawn)
        public static GameObject Get(Vector3 position, Quaternion rotation)
        {
            GameObject prefab = Prefab;
            if (prefab == null) return null;
            if (!Enabled) return Object.Instantiate(prefab, position, rotation);
            SyncScene();
            CommonInfected z = null;
            while (z == null && Free.Count > 0) z = Free.Pop();
            if (z == null) return Create(position, rotation).gameObject;
            Reused++;
            z.transform.SetPositionAndRotation(position, rotation);
            z.PrepareReuse();
            z.gameObject.SetActive(true);
            return z.gameObject;
        }

        // 각 피어: 돌려놓기 (디스폰된 개체). 풀이 꺼져 있으면 파괴
        public static void Release(GameObject go)
        {
            if (go == null) return;
            if (!Enabled || !go.TryGetComponent(out CommonInfected z) || !go.scene.isLoaded)
            {
                Object.Destroy(go);
                return;
            }
            SyncScene();
            if (go.scene != _scene)
            {
                Object.Destroy(go);
                return;
            }
            z.OnReturnToPool();
            go.SetActive(false);
            Free.Push(z);
            Released++;
        }

        public static bool Owns(GameObject go) => go != null && go.GetComponent<CommonInfected>() != null;

        // NetworkManager 마다 한 번: 이 프리팹의 생성·파괴를 풀로 (서버·클라이언트 모두)
        public static void Register(NetworkManager m)
        {
            GameObject prefab = Prefab;
            if (m == null || prefab == null || _registered == m) return;
            if (m.PrefabHandler.AddHandler(prefab, new Handler())) _registered = m;
        }

        public static string Describe() =>
            $"pool={(Enabled ? "on" : "off")} free={FreeCount} created={Created} reused={Reused} released={Released} live={CommonInfected.All.Count}";

        sealed class Handler : INetworkPrefabInstanceHandler
        {
            public NetworkObject Instantiate(ulong ownerClientId, Vector3 position, Quaternion rotation) =>
                Get(position, rotation).GetComponent<NetworkObject>();

            public void Destroy(NetworkObject networkObject) => Release(networkObject.gameObject);
        }
    }
}
