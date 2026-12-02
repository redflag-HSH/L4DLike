using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace L4D
{
    // 접속 세션 (NetworkManager 프리팹에 붙어 씬 전환 내내 유지).
    //   호스트/참가/종료, 접속 승인(최대 4명 + 닉네임), 플레이어 ↔ 생존자 슬롯 배정(챕터가 바뀌어도 유지),
    //   중간 참가 시 봇 슬롯 인계 / 퇴장 시 봇으로 복귀, 연결이 끊긴 클라이언트는 메뉴(= 전진 기지)로.
    //   전진 기지(게임의 시작 화면)는 들어오면 내 기지를 호스트한다 (HostBase — 정원 8, 포트가 쓰이고 있으면 다음 포트),
    //   다른 분대 참가(Join)는 내 기지 세션을 닫고 접속 — 실패하거나 끊기면 내 기지로 돌아와 다시 호스트.
    [RequireComponent(typeof(NetworkManager))]
    public class NetSession : MonoBehaviour
    {
        public static NetSession I { get; private set; }

        // 닉네임 (접속 요청에 실어 보낸다 — PlayerPrefs "l4d.name", 전진 기지 통신 장비에서 바꿈)
        public static string LocalName = "생존자";
        // 내가 고른 외형 (SurvivorLook.Pack — PlayerPrefs "l4d.look", 메인 화면의 캐릭터 꾸미기). 접속 요청에 닉네임과 함께 실어 보낸다
        public static ulong LocalLook;
        const char PayloadSep = '\u001F';
        // 다른 분대에 접속 중 (전진 기지에서 참가 — 화면에 "접속 중" 표시), 아니면 null
        public static string ConnectingTo;
        public bool Switching { get; private set; }
        // 메뉴에 띄울 마지막 연결 메시지 (끊김 사유 등)
        public static string LastMessage;
        // 서버: 네트워크 씬 로드를 요청했고 아직 모든 클라이언트가 끝내지 않았다 (GameFlow 가 생존자 스폰을 미룬다)
        public static bool PendingLoad;

        public NetworkManager Manager { get; private set; }

        // 서버 전용: 접속자 닉네임, 생존자 슬롯
        readonly Dictionary<ulong, string> _names = new Dictionary<ulong, string>();
        readonly Dictionary<ulong, ulong> _looks = new Dictionary<ulong, ulong>();
        readonly Dictionary<ulong, int> _slots = new Dictionary<ulong, int>();
        bool _leaving;

        public static event Action<ulong> ClientReady;   // 서버: 접속자가 씬 동기화를 마침 (슬롯 인계 시점)
        public static event Action<ulong> ClientLeft;    // 서버: 접속자 퇴장
        public static event Action SceneLoaded;          // 서버: 모든 클라이언트가 새 씬 로드를 마침

        public IReadOnlyDictionary<ulong, int> Slots => _slots;
        // 서버: 이 세션의 정원 (협동 = 4, PVP 로비 = 8 — StartHost 에서 정함, 슬롯 0 ~ Capacity-1)
        public int Capacity { get; private set; } = Net.MaxPlayers;

        // 서버: 정원 바꾸기 (전진 기지 8 ↔ 협동 경기 4 — 이미 들어온 사람은 그대로, 새 접속만 막는다)
        public void SetCapacity(int capacity) => Capacity = Mathf.Clamp(capacity, 1, Net.MaxSlots);

        // 서버: 접속자 닉네임 바꾸기 (통신 장비)
        public void SetName(ulong clientId, string nick)
        {
            if (!string.IsNullOrEmpty(nick)) _names[clientId] = nick;
        }

        // 서버: 접속자 외형 바꾸기 (꾸미기 화면 → PvpLobby.SetLook)
        public void SetLook(ulong clientId, ulong look) => _looks[clientId] = look;

        public ulong LookOf(ulong clientId) => _looks.TryGetValue(clientId, out ulong l) ? l : 0;

        public static void SetLocalLook(ulong look)
        {
            LocalLook = look;
            PlayerPrefs.SetString("l4d.look", look.ToString());
            PlayerPrefs.Save();
        }

        static byte[] Payload() => Encoding.UTF8.GetBytes((LocalName ?? "") + PayloadSep + LocalLook);

        public static string CleanName(string nick)
        {
            nick = (nick ?? "").Trim();
            if (nick.Length > 16) nick = nick.Substring(0, 16);
            return nick;
        }

        public static void SetLocalName(string nick)
        {
            nick = CleanName(nick);
            if (string.IsNullOrEmpty(nick)) return;
            LocalName = nick;
            PlayerPrefs.SetString("l4d.name", nick);
            PlayerPrefs.Save();
        }

        // 내 전진 기지 호스트 (이미 로드된 기지 씬 그대로, 정원 8). 이전 세션 종료가 끝나기를 기다렸다가 열고,
        // 포트가 쓰이고 있으면(같은 PC 의 두 번째 실행) 다음 포트 9개까지 — 바인드 실패 뒤 NGO 의 종료가 끝나야 다시 시작할 수 있다.
        // 끝내 못 열면 오프라인 생존자 (GameFlow.SpawnOfflineTeam)
        public void HostBaseWhenReady(ushort preferred = 0) => StartCoroutine(HostBaseRoutine(preferred));

        IEnumerator HostBaseRoutine(ushort preferred)
        {
            ushort first = preferred != 0 ? preferred : (ushort)PlayerPrefs.GetInt("l4d.hostport", Net.DefaultPort);
            string error = null;
            for (int i = 0; i < 10; i++)
            {
                float until = Time.realtimeSinceStartup + 5f;
                while ((Manager.ShutdownInProgress || Manager.IsListening) && Time.realtimeSinceStartup < until) yield return null;
                if (Manager.IsListening || Switching || !NetBootstrap.IsMenu(SceneManager.GetActiveScene().name)) yield break;
                ushort port = (ushort)(first + i);
                // 쓰이는 포트는 미리 걸러 낸다 (트랜스포트가 바인드에 실패하면 오류 로그 + 개발 빌드 콘솔이 뜬다)
                if (i < 9 && !PortFree(port)) continue;
                if (StartHost(null, port, Net.MaxSlots))
                {
                    if (i > 0) Debug.Log($"[Net] 포트 {first} 사용 중 → 내 기지는 포트 {port}");
                    if (error != null) LastMessage = null; // 앞 포트 실패 메시지는 남기지 않는다
                    yield break;
                }
                error = LastMessage;
                yield return null;
            }
            LastMessage = error ?? "내 기지를 열지 못했습니다";
            if (GameFlow.I != null) GameFlow.I.SpawnOfflineTeam();
        }

        static bool PortFree(ushort port)
        {
            try
            {
                using (var u = new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Any, port))) return true;
            }
            catch (System.Net.Sockets.SocketException)
            {
                return false;
            }
        }

        // 다른 분대에 참가: 세션이 없으면 바로, 내 기지를 호스트 중이면 닫고 나서 접속 (실패하면 Leave → 내 기지로)
        public void Join(string address, ushort port)
        {
            if (Switching) return;
            if (!Manager.IsListening)
            {
                ConnectingTo = $"{address}:{port}";
                if (!StartClient(address, port)) Leave(LastMessage ?? "접속하지 못했습니다");
                return;
            }
            StartCoroutine(SwitchToClient(address, port));
        }

        IEnumerator SwitchToClient(string address, ushort port)
        {
            Switching = true;
            ConnectingTo = $"{address}:{port}";
            PendingLoad = false;
            Manager.Shutdown();
            while (Manager.ShutdownInProgress || Manager.IsListening) yield return null;
            yield return null;
            Switching = false;
            if (!StartClient(address, port)) Leave(LastMessage ?? "접속하지 못했습니다");
        }

        void Awake()
        {
            if (I != null && I != this)
            {
                Destroy(gameObject);
                return;
            }
            I = this;
            Manager = GetComponent<NetworkManager>();
            RegisterPrefabs();
        }

        void OnDestroy()
        {
            if (I == this) I = null;
        }

        void RegisterPrefabs()
        {
            GameDatabase db = GameDatabase.I;
            if (db == null || db.networkPrefabs == null) return;
            foreach (GameObject p in db.networkPrefabs)
                if (p != null && !Manager.NetworkConfig.Prefabs.Contains(p)) Manager.AddNetworkPrefab(p);
            InfectedPool.Register(Manager); // 커먼 좀비는 서버·클라이언트 모두 풀에서 꺼내고 돌려놓는다
        }

        UnityTransport Transport => Manager.NetworkConfig.NetworkTransport as UnityTransport;

        // ---------------- Start / Stop ----------------

        // 호스트 시작. firstScene 을 주면 접속 직후 그 씬을 네트워크로 로드한다 (이미 게임 씬이면 null).
        // capacity = 정원 (협동 4, PVP 로비 8)
        public bool StartHost(string firstScene, ushort port = Net.DefaultPort, int capacity = Net.MaxPlayers)
        {
            if (Manager.IsListening) return false;
            Capacity = Mathf.Clamp(capacity, 1, Net.MaxSlots);
            Transport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
            Hook();
            Manager.NetworkConfig.ConnectionApproval = true;
            Manager.ConnectionApprovalCallback = Approve;
            Manager.NetworkConfig.ConnectionData = Payload();
            _names.Clear();
            _looks.Clear();
            _slots.Clear();
            // 호스트 = 클라이언트 0, 슬롯 0. StartHost 안에서 씬 오브젝트가 스폰되며 바로 팀을 만들므로 먼저 등록한다
            _names[NetworkManager.ServerClientId] = LocalName;
            _looks[NetworkManager.ServerClientId] = LocalLook;
            _slots[NetworkManager.ServerClientId] = 0;
            if (!Manager.StartHost())
            {
                _names.Clear();
                _slots.Clear();
                LastMessage = $"호스트를 시작하지 못했습니다 (포트 {port} 사용 중?)";
                return false;
            }
            if (!string.IsNullOrEmpty(firstScene)) LoadScene(firstScene);
            Debug.Log($"[Net] host started port={port} scene={(firstScene ?? SceneManager.GetActiveScene().name)}");
            return true;
        }

        public bool StartClient(string address, ushort port = Net.DefaultPort)
        {
            if (Manager.IsListening) return false;
            Transport.SetConnectionData(address, port);
            Hook();
            Manager.NetworkConfig.ConnectionApproval = true;
            Manager.NetworkConfig.ConnectionData = Payload();
            LastMessage = null;
            if (!Manager.StartClient())
            {
                LastMessage = "접속을 시작하지 못했습니다";
                return false;
            }
            Debug.Log($"[Net] client connecting to {address}:{port}");
            return true;
        }

        // 세션 종료 후 메뉴(= 전진 기지)로 — 기지에 있었어도 다시 로드해 내 기지를 새로 연다
        public void Leave(string message = null)
        {
            if (_leaving) return;
            _leaving = true;
            if (message != null) LastMessage = message;
            PendingLoad = false;
            ConnectingTo = null;
            if (Manager.IsListening) Manager.Shutdown();
            Unhook();
            _leaving = false;
            ReturnToMenu();
        }

        static void ReturnToMenu()
        {
            GameDatabase db = GameDatabase.I;
            string menu = db != null ? db.menuScene : PvpMatch.LobbyScene;
            SceneManager.LoadScene(menu);
        }

        bool _hooked;

        void Hook()
        {
            if (_hooked) return;
            _hooked = true;
            Manager.OnClientConnectedCallback += OnClientConnected;
            Manager.OnClientDisconnectCallback += OnClientDisconnected;
            Manager.OnServerStarted += OnServerStarted;
        }

        void Unhook()
        {
            if (!_hooked) return;
            _hooked = false;
            Manager.OnClientConnectedCallback -= OnClientConnected;
            Manager.OnClientDisconnectCallback -= OnClientDisconnected;
            Manager.OnServerStarted -= OnServerStarted;
            if (Manager.SceneManager != null)
            {
                Manager.SceneManager.OnSynchronizeComplete -= OnSynchronizeComplete;
                Manager.SceneManager.OnLoadEventCompleted -= OnLoadEventCompleted;
            }
        }

        void OnServerStarted()
        {
            Manager.SceneManager.OnSynchronizeComplete += OnSynchronizeComplete;
            Manager.SceneManager.OnLoadEventCompleted += OnLoadEventCompleted;
        }

        // ---------------- Scenes ----------------

        // 서버: 모든 클라이언트와 함께 씬 전환 (오프라인이면 그냥 로드)
        public static void LoadScene(string sceneName)
        {
            NetworkManager m = NetworkManager.Singleton;
            if (m != null && m.IsListening)
            {
                if (!m.IsServer) return;
                PendingLoad = true;
                m.SceneManager.LoadScene(sceneName, LoadSceneMode.Single);
                return;
            }
            SceneManager.LoadScene(sceneName);
        }

        void OnLoadEventCompleted(string sceneName, LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut)
        {
            foreach (ulong id in timedOut) Debug.LogWarning($"[Net] client {id} timed out loading {sceneName}");
            PendingLoad = false;
            SceneLoaded?.Invoke();
        }

        // ---------------- Approval / slots (server) ----------------

        void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            // 호스트 자신
            if (request.ClientNetworkId == Manager.LocalClientId)
            {
                response.Approved = true;
                return;
            }
            if (Manager.ConnectedClientsIds.Count >= Capacity)
            {
                response.Approved = false;
                response.Reason = $"방이 가득 찼습니다 (최대 {Capacity}명)";
                return;
            }
            // 닉네임 [구분자 외형]
            string payload = request.Payload != null && request.Payload.Length > 0 ? Encoding.UTF8.GetString(request.Payload) : "";
            string[] parts = payload.Split(PayloadSep);
            string nick = CleanName(parts[0]);
            if (string.IsNullOrEmpty(nick)) nick = "생존자";
            _names[request.ClientNetworkId] = nick;
            _looks[request.ClientNetworkId] = parts.Length > 1 && ulong.TryParse(parts[1], out ulong look) ? look : 0;
            response.Approved = true;
        }

        void OnClientConnected(ulong clientId)
        {
            if (!Manager.IsServer)
            {
                ConnectingTo = null;
                Debug.Log($"[Net] connected as client {clientId}");
                return;
            }
            if (clientId == Manager.LocalClientId) return;
            AssignSlot(clientId);
            Debug.Log($"[Net] client {clientId} ({NameOf(clientId)}) connected → slot {SlotOf(clientId)}");
        }

        void OnSynchronizeComplete(ulong clientId)
        {
            if (clientId == Manager.LocalClientId) return;
            // NGO 는 동기화 완료가 접속 콜백보다 먼저 올 수 있다 → 여기서도 슬롯을 정한다
            AssignSlot(clientId);
            Debug.Log($"[Net] client {clientId} ({NameOf(clientId)}) synchronized → slot {SlotOf(clientId)}");
            ClientReady?.Invoke(clientId);
        }

        void OnClientDisconnected(ulong clientId)
        {
            if (Manager.IsServer)
            {
                if (clientId == Manager.LocalClientId) return;
                string nick = NameOf(clientId);
                _slots.Remove(clientId);
                _names.Remove(clientId);
                _looks.Remove(clientId);
                ClientLeft?.Invoke(clientId);
                bool bots = PvpLobby.I == null && (Deathmatch.I == null || Deathmatch.I.Bots);
                NetFx.Toast(bots ? $"{nick} 님이 나갔습니다. 봇이 대신합니다" : $"{nick} 님이 나갔습니다", 3f);
                Debug.Log($"[Net] client {clientId} left");
                return;
            }
            // 클라이언트: 서버와 끊김 → 메뉴
            if (clientId == Manager.LocalClientId || clientId == NetworkManager.ServerClientId)
            {
                // 승인 거절 사유(정원 등)는 그대로, NGO 가 만든 영문 사유("[Disconnect Event]…")는 알기 쉬운 문장으로
                string reason = Manager.DisconnectReason;
                bool ours = !string.IsNullOrEmpty(reason) && !reason.StartsWith("[");
                Leave(ours ? reason : ConnectingTo != null ? $"{ConnectingTo} 에 접속하지 못했습니다 — 내 기지로 돌아왔습니다" : "호스트와 연결이 끊어졌습니다 — 내 기지로 돌아왔습니다");
            }
        }

        int AssignSlot(ulong clientId)
        {
            if (_slots.TryGetValue(clientId, out int s)) return s;
            for (int slot = 0; slot < Capacity; slot++)
            {
                if (_slots.ContainsValue(slot)) continue;
                _slots[clientId] = slot;
                return slot;
            }
            return -1;
        }

        public int SlotOf(ulong clientId) => _slots.TryGetValue(clientId, out int s) ? s : -1;

        // 이 슬롯을 조종하는 플레이어 (없으면 Net.NoClient = 봇)
        public ulong ClientOfSlot(int slot)
        {
            foreach (var kv in _slots)
                if (kv.Value == slot) return kv.Key;
            return Net.NoClient;
        }

        public string NameOf(ulong clientId) => _names.TryGetValue(clientId, out string n) ? n : $"플레이어{clientId}";

        public int HumanCount => Manager.IsListening ? Manager.ConnectedClientsIds.Count : 1;

        void Update()
        {
            // 에디터/개발 빌드: F10 = 나가기
            if (Manager.IsListening && GameInput.I.Pressed(GameInput.I.Leave))
                Leave(Manager.IsServer ? "호스트를 종료했습니다" : "게임에서 나왔습니다");
        }
    }
}
