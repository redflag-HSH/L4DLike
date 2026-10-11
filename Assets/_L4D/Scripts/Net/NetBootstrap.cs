using System;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace L4D
{
    // 플레이 시작 시 NetworkManager 를 보장한다 (씬에 배치하지 않고 GameDatabase.networkManager 프리팹에서 생성 → DontDestroyOnLoad).
    //   메뉴 씬: 생성만 하고 메뉴가 호스트/참가를 고른다 (명령줄 -l4dhost / -l4dclient 가 있으면 바로 시작)
    //   게임 씬을 직접 플레이 (에디터에서 챕터를 열고 Play): 자동으로 호스트를 시작해 혼자 테스트할 수 있게 한다
    //     (-l4dclient 가 있으면 그 주소로 참가)
    // 명령줄: -l4dhost | -l4dclient <ip> | -l4dport <n> | -l4dname <닉네임> | -l4dchapter <n> (게임 번호, GameScenes) | -l4dlobby (호스트로 PVP 로비)
    public static class NetBootstrap
    {
        public static bool AutoStartDisabled;

        // 서버는 스폰 직전에 NetworkVariable 초기값을 쓴다 (스폰 메시지에 실려 간다 = 의도된 사용).
        // NGO 가 이때마다 "스폰 전에 썼다" 경고를 내므로 끈다 (internal 플래그)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void SilencePreSpawnWriteWarning()
        {
            var f = typeof(NetworkVariableBase).GetField("IgnoreInitializeWarning",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            f?.SetValue(null, true);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void OnFirstSceneLoaded()
        {
            GameSettings.Apply();
            NetworkManager m = Ensure();
            if (m == null || m.IsListening || AutoStartDisabled) return;

            string nick = Arg("-l4dname");
            if (!string.IsNullOrEmpty(nick)) NetSession.LocalName = nick;
            ushort port = ushort.TryParse(Arg("-l4dport"), out ushort p) ? p : Net.DefaultPort;
            string client = Arg("-l4dclient");
            bool menu = IsMenu(SceneManager.GetActiveScene().name);

            if (!string.IsNullOrEmpty(client))
            {
                NetSession.I.StartClient(client, port);
                return;
            }
            if (menu)
            {
                if (HasFlag("-l4dlobby"))
                    NetSession.I.StartHost(PvpMatch.LobbyScene, port, Net.MaxSlots);
                else if (HasFlag("-l4dhost"))
                {
                    int chapter = int.TryParse(Arg("-l4dchapter"), out int c) ? c : 1;
                    NetSession.I.StartHost(GameScenes.Choose(Mathf.Clamp(chapter, 1, GameScenes.Count)), port);
                }
                return;
            }
            // 게임 씬 직접 실행: 이미 로드된 씬 그대로 호스트 (씬 오브젝트가 스폰된다). PVP 로비 씬이면 정원 8
            bool lobby = SceneManager.GetActiveScene().name == PvpMatch.LobbyScene;
            NetSession.I.StartHost(null, port, lobby ? Net.MaxSlots : Net.MaxPlayers);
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
            return sceneName == (db != null ? db.menuScene : "L4D_Menu");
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
