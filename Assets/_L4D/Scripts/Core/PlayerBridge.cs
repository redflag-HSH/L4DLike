#if DEBUG && !UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

namespace L4D
{
    // 개발 빌드 전용 파일 브릿지 (에디터의 ClaudeBridge 와 같은 규약). 명령줄에 -bridge <폴더> 를 주면 켜진다.
    // <폴더>/cmd.txt 에 한 줄에 하나씩: status | invoke <Type.Method> [arg] | shot <png> | clearlog | quit
    // 결과는 result.txt, 로그는 console.log. 멀티플레이 검증 때 두 번째 클라이언트(빌드)를 원격 조작하는 데 쓴다.
    public class PlayerBridge : MonoBehaviour
    {
        string _dir;
        float _nextPoll;
        readonly object _lock = new object();

        string CmdPath => Path.Combine(_dir, "cmd.txt");
        string ResultPath => Path.Combine(_dir, "result.txt");
        string LogPath => Path.Combine(_dir, "console.log");

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            string[] args = Environment.GetCommandLineArgs();
            int i = Array.FindIndex(args, a => string.Equals(a, "-bridge", StringComparison.OrdinalIgnoreCase));
            if (i < 0 || i + 1 >= args.Length) return;
            var go = new GameObject("[PlayerBridge]");
            DontDestroyOnLoad(go);
            go.AddComponent<PlayerBridge>()._dir = args[i + 1];
        }

        void Start()
        {
            Directory.CreateDirectory(_dir);
            Application.logMessageReceivedThreaded += OnLog;
            Append($"[bridge] player started {DateTime.Now:HH:mm:ss}");
        }

        void OnDestroy() => Application.logMessageReceivedThreaded -= OnLog;

        void OnLog(string msg, string stack, LogType type)
        {
            string line = $"[{type}] {msg}";
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                line += "\n    " + string.Join("\n    ", (stack ?? "").Split('\n').Take(4));
            Append(line);
        }

        void Append(string line)
        {
            lock (_lock)
            {
                try { File.AppendAllText(LogPath, line + "\n"); }
                catch (IOException) { }
            }
        }

        void Update()
        {
            if (Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + 0.2f;
            if (!File.Exists(CmdPath)) return;
            string[] lines;
            try
            {
                lines = File.ReadAllLines(CmdPath);
                File.Delete(CmdPath);
            }
            catch (IOException) { return; }

            var sb = new StringBuilder();
            foreach (string raw in lines)
            {
                string line = raw.Trim();
                if (line.Length == 0) continue;
                try { Execute(line, sb); }
                catch (Exception e) { sb.AppendLine($"ERR {line}: {e}"); }
            }
            File.WriteAllText(ResultPath, sb.ToString());
        }

        void Execute(string line, StringBuilder sb)
        {
            int space = line.IndexOf(' ');
            string cmd = space < 0 ? line : line.Substring(0, space);
            string arg = space < 0 ? "" : line.Substring(space + 1).Trim();
            switch (cmd)
            {
                case "status":
                    sb.AppendLine($"player scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name} time={Time.time:F1} fps={1f / Mathf.Max(0.0001f, Time.smoothDeltaTime):F0}");
                    break;
                case "invoke":
                    sb.AppendLine($"invoke {arg} -> {Invoke(arg)}");
                    break;
                case "shot":
                    ScreenCapture.CaptureScreenshot(arg);
                    sb.AppendLine($"ok shot {arg}");
                    break;
                case "clearlog":
                    lock (_lock) { File.WriteAllText(LogPath, ""); }
                    sb.AppendLine("ok clearlog");
                    break;
                case "quit":
                    sb.AppendLine("ok quit");
                    Application.Quit();
                    break;
                default:
                    sb.AppendLine($"unknown command: {cmd}");
                    break;
            }
        }

        static string Invoke(string arg)
        {
            string[] parts = arg.Split(new[] { ' ' }, 2);
            int dot = parts[0].LastIndexOf('.');
            Type type = typeof(PlayerBridge).Assembly.GetType(parts[0].Substring(0, dot));
            if (type == null) return "type not found";
            MethodInfo method = type.GetMethod(parts[0].Substring(dot + 1), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null) return "method not found";
            object[] args = method.GetParameters().Length == 0 ? null : new object[] { parts.Length > 1 ? parts[1] : "" };
            return method.Invoke(null, args)?.ToString() ?? "null";
        }
    }
}
#endif
