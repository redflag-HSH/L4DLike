using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 네트워크 공용 헬퍼. 호스트 권한(L4D 식 리슨 서버) 모델:
    //   서버(호스트) = 게임 규칙 전부 (감염자 AI, 디렉터, 피해 판정, 체력/상태, 문·이벤트·피날레, 게임 흐름, 캠페인 이월)
    //   소유 클라이언트 = 자기 생존자의 이동(관성)·카메라·총구 드래그·사격 (히트스캔은 즉시, 피해는 서버에 보고)
    //   나머지 클라이언트 = 복제된 상태로 표현만 (보간된 위치, 자세, 소리, 이펙트)
    // NetworkManager 가 없거나 시작 전이면 오프라인(= 혼자서 서버 역할)으로 동작한다.
    public static class Net
    {
        public const ulong NoClient = ulong.MaxValue;
        public const ushort DefaultPort = 7777;
        public const int MaxPlayers = 4;     // 협동 (캠페인·오픈 미션) 정원 = 생존자 4명
        public const int MaxSlots = 8;       // PVP 로비 정원 — 슬롯·복제 구조체의 최대 (NetSession.Capacity 가 실제 정원)

        public static NetworkManager Manager => NetworkManager.Singleton;

        public static bool IsOnline
        {
            get
            {
                NetworkManager m = NetworkManager.Singleton;
                return m != null && m.IsListening;
            }
        }

        // 게임 규칙을 실행하는 쪽인가 (서버/호스트, 또는 오프라인).
        // 클라이언트에서 씬 오브젝트가 아직 스폰되기 전(씬 로드 직후 몇 프레임)에도 false 여야 하므로 IsSpawned 가 아니라 매니저로 판단한다
        public static bool IsAuthority
        {
            get
            {
                NetworkManager m = NetworkManager.Singleton;
                return m == null || !m.IsListening || m.IsServer;
            }
        }

        public static bool IsHost
        {
            get
            {
                NetworkManager m = NetworkManager.Singleton;
                return m != null && m.IsListening && m.IsHost;
            }
        }

        public static bool IsClientOnly
        {
            get
            {
                NetworkManager m = NetworkManager.Singleton;
                return m != null && m.IsListening && !m.IsServer;
            }
        }

        public static ulong LocalClientId
        {
            get
            {
                NetworkManager m = NetworkManager.Singleton;
                return m != null && m.IsListening ? m.LocalClientId : NetworkManager.ServerClientId;
            }
        }

        // 서버 기준 시각 (클라이언트는 추정치). 복제된 타임스탬프와 비교할 때 쓴다. 실시간(timeScale 무시)
        public static float Now
        {
            get
            {
                NetworkManager m = NetworkManager.Singleton;
                return m != null && m.IsListening ? m.ServerTime.TimeAsFloat : Time.unscaledTime;
            }
        }

        public static NetworkObject Find(ulong networkObjectId)
        {
            NetworkManager m = NetworkManager.Singleton;
            if (m == null || m.SpawnManager == null || networkObjectId == NoClient) return null;
            return m.SpawnManager.SpawnedObjects.TryGetValue(networkObjectId, out NetworkObject no) ? no : null;
        }

        public static T Find<T>(NetworkObjectReference reference) where T : Component
        {
            return reference.TryGet(out NetworkObject no) && no != null ? no.GetComponent<T>() : null;
        }

        // 스폰된 오브젝트의 id (없으면 NoClient)
        public static ulong IdOf(Component c)
        {
            if (c == null) return NoClient;
            var no = c.GetComponentInParent<NetworkObject>();
            return no != null && no.IsSpawned ? no.NetworkObjectId : NoClient;
        }

        // 서버에서: 스폰(온라인) 또는 그냥 둔다(오프라인)
        public static void Spawn(GameObject go, bool destroyWithScene = true)
        {
            if (!IsOnline || go == null) return;
            var no = go.GetComponent<NetworkObject>();
            if (no != null && !no.IsSpawned) no.Spawn(destroyWithScene);
        }

        // 서버에서: 디스폰 + 파괴 (오프라인이면 Destroy).
        // 씬에 배치된 오브젝트(줍기 등)는 파괴하지 않고 디스폰 + 비활성화 (NGO 권장, 중간 참가자에게도 사라진 상태로 동기화된다)
        public static void Despawn(GameObject go)
        {
            if (go == null) return;
            var no = go.GetComponent<NetworkObject>();
            if (IsOnline && no != null && no.IsSpawned)
            {
                if (!IsAuthority) return;
                if (no.InScenePlaced)
                {
                    no.Despawn(false);
                    go.SetActive(false);
                }
                else no.Despawn(true); // 풀 핸들러가 등록된 프리팹(커먼 좀비)은 NGO 가 InfectedPool.Release 로 돌려놓는다
                return;
            }
            if (InfectedPool.Owns(go)) InfectedPool.Release(go); // 오프라인: 바로 풀로
            else Object.Destroy(go);
        }

        public static float Rtt
        {
            get
            {
                NetworkManager m = NetworkManager.Singleton;
                if (m == null || !m.IsListening || m.IsServer) return 0f;
                var t = m.NetworkConfig.NetworkTransport;
                return t != null ? t.GetCurrentRtt(NetworkManager.ServerClientId) : 0f;
            }
        }
    }
}
