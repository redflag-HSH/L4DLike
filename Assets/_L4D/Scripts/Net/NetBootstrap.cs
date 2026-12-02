using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace L4D
{
    // 플레이 시작 시 NetworkManager 를 보장한다 (씬에 배치하지 않고 GameDatabase.networkManager 프리팹에서 생성 → DontDestroyOnLoad).
    //   메뉴 씬 = 전진 기지 (GameDatabase.menuScene): 내 기지를 바로 호스트한다 (NetSession.HostBase — 정원 8). 명령줄 -l4dhost / -l4dclient 가 있으면 그것.
    //     기지로 돌아올 때마다(나가기·끊김) 씬이 다시 로드되며 세션이 없으면 다시 호스트 (SceneManager.sceneLoaded)
    //   게임 씬을 직접 플레이 (에디터에서 챕터를 열고 Play): 자동으로 호스트를 시작해 혼자 테스트할 수 있게 한다
    //     (-l4dclient 가 있으면 그 주소로 참가)
    // 명령줄: -l4dhost | -l4dclient <ip> | -l4dport <n> | -l4dname <닉네임> | -l4dchapter <n> (게임 번호, GameScenes) | -l4dlobby (호스트로 PVP 로비)
    public static class NetBootstrap
    {
        public static bool AutoStartDisabled;
        static ushort _bootPort; // -l4dport 로 정한 내 기지 포트 (부트 씬 → 기지 로드 뒤에 씀)

        // 서버는 스폰 직전에 NetworkVariable 초기값을 쓴다 (스폰 메시지에 실려 간다 = 의도된 사용).
        // NGO 가 이때마다 "스폰 전에 썼다" 경고를 내므로 끈다 (internal 플래그)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void SilencePreSpawnWriteWarning()
        {
            var f = typeof(NetworkVariableBase).GetField("IgnoreInitializeWarning",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            f?.SetValue(null, true);
        }

        // 첫 씬이 깨어나기 전에 NetworkManager 를 만든다 — 첫 씬(전진 기지)의 씬 오브젝트가 Awake 에서 NetworkVariable 을 쓴다
        // (NetworkManager 없이 쓰면 NGO 가 NullReference — 옛 메뉴 씬 시절엔 메뉴가 먼저라 문제없었다)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void EnsureBeforeFirstScene() => Ensure();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void OnFirstSceneLoaded()
        {
            GameSettings.Apply();
            NetSession.LocalName = PlayerPrefs.GetString("l4d.name", NetSession.LocalName);
            NetSession.LocalLook = ulong.TryParse(PlayerPrefs.GetString("l4d.look", "0"), out ulong look) ? look : 0;
            NetworkManager m = Ensure();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            if (m == null || m.IsListening || AutoStartDisabled) return;

            string nick = Arg("-l4dname");
            if (!string.IsNullOrEmpty(nick)) NetSession.LocalName = nick;
            ushort port = ushort.TryParse(Arg("-l4dport"), out ushort p) ? p : Net.DefaultPort;
            bool portGiven = !string.IsNullOrEmpty(Arg("-l4dport"));
            string client = Arg("-l4dclient");
            string active = SceneManager.GetActiveScene().name;
            bool boot = active == GameScenes.Boot;
            bool menu = IsMenu(active) || boot;

            if (!string.IsNullOrEmpty(client))
            {
                NetSession.I.StartClient(client, port);
                return;
            }
            if (menu)
            {
                if (HasFlag("-l4dhost"))
                {
                    int chapter = int.TryParse(Arg("-l4dchapter"), out int c) ? c : 1;
                    NetSession.I.StartHost(GameScenes.Choose(Mathf.Clamp(chapter, 1, GameScenes.Count)), port);
                }
                // 전진 기지 (-l4dlobby 도 같음): 부트 씬이면 BootLoader 가 기지를 로드한 뒤 OnSceneLoaded 가, 기지를 바로 실행했으면 여기서
                else if (portGiven) _bootPort = port;
                if (!boot && !HasFlag("-l4dhost")) NetSession.I.HostBaseWhenReady(_bootPort);
                return;
            }
            // 게임 씬 직접 실행: 이미 로드된 씬 그대로 호스트 (씬 오브젝트가 스폰된다). PVP 로비 씬이면 정원 8
            bool lobby = SceneManager.GetActiveScene().name == PvpMatch.LobbyScene;
            NetSession.I.StartHost(null, port, lobby ? Net.MaxSlots : Net.MaxPlayers);
        }

        // 전진 기지로 돌아옴 (나가기·끊김 → Leave 가 다시 로드): 세션이 없으면 내 기지를 다시 호스트
        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (mode != LoadSceneMode.Single || AutoStartDisabled || !IsMenu(scene.name)) return;
            NetworkManager m = NetworkManager.Singleton;
            if (m == null || m.IsListening || NetSession.I == null || NetSession.I.Switching) return;
            NetSession.I.HostBaseWhenReady(_bootPort); // Leave 의 이전 세션 종료가 끝난 뒤
        }

        public static NetworkManager Ensure()
        {
            if (NetworkManager.Singleton != null) return NetworkManager.Singleton;
            GameDatabase db = GameDatabase.I;
            if (db == null || db.networkManager == null)
            {
                Debug.LogWarning("[Net] GameDatabase.networkManager 가 없습니다 → 오프라인으로 실행 (빌더를 다시 실행하세요)");
                return null;
            }
            GameObject go = UnityEngine.Object.Instantiate(db.networkManager);
            go.name = "NetworkManager";
            return go.GetComponent<NetworkManager>();
        }

        public static bool IsMenu(string sceneName)
        {
            GameDatabase db = GameDatabase.I;
            return sceneName == (db != null ? db.menuScene : PvpMatch.LobbyScene);
        }

        static string Arg(string name)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
                if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase)) return args[i + 1];
            return null;
        }

        static bool HasFlag(string name)
        {
            foreach (string a in Environment.GetCommandLineArgs())
                if (string.Equals(a, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }
    }
}
