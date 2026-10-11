using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace L4D.EditorTools
{
    // 에디터 개발용 파일 브릿지. Temp/ClaudeBridge/cmd.txt 에 한 줄에 하나씩 명령을 쓰면
    // 실행 후 result.txt 에 결과를 남긴다. 콘솔 로그/컴파일 에러는 console.log 에 누적된다.
    //   refresh | resolve | reimport <asset> | menu <path> | play | stop | open <scene> | shot <png> | invoke <Type.Method> [arg] | status | clearlog
    [InitializeOnLoad]
    static class ClaudeBridge
    {
        static readonly string Dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Temp/ClaudeBridge"));
        static string CmdPath => Path.Combine(Dir, "cmd.txt");
        static string ResultPath => Path.Combine(Dir, "result.txt");
        static string LogPath => Path.Combine(Dir, "console.log");

        static readonly object LogLock = new object();
        static double _nextPoll;

        static ClaudeBridge()
        {
            Directory.CreateDirectory(Dir);
            EditorApplication.update += Poll;
            Application.logMessageReceivedThreaded += OnLog;
            CompilationPipeline.assemblyCompilationFinished += OnCompiled;
            Append($"[bridge] domain loaded {DateTime.Now:HH:mm:ss} playing={EditorApplication.isPlayingOrWillChangePlaymode}");
        }

        static void Append(string line)
        {
            lock (LogLock)
            {
                try { File.AppendAllText(LogPath, line + "\n"); }
                catch (IOException) { }
            }
        }

        static void OnLog(string msg, string stack, LogType type)
        {
            if (type == LogType.Log && msg.StartsWith("[bridge]")) return;
            string line = $"[{type}] {msg}";
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
                line += "\n    " + string.Join("\n    ", (stack ?? "").Split('\n').Take(4));
            Append(line);
        }

        static void OnCompiled(string assembly, CompilerMessage[] messages)
        {
            foreach (var m in messages)
                if (m.type == CompilerMessageType.Error)
                    Append($"[compile-error] {m.file}({m.line}): {m.message}");
        }

        static void Poll()
        {
            if (EditorApplication.timeSinceStartup < _nextPoll) return;
            _nextPoll = EditorApplication.timeSinceStartup + 0.25;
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

        static void Execute(string line, StringBuilder sb)
        {
            int space = line.IndexOf(' ');
            string cmd = space < 0 ? line : line.Substring(0, space);
            string arg = space < 0 ? "" : line.Substring(space + 1).Trim();

            switch (cmd)
            {
                case "refresh":
                    AssetDatabase.Refresh(ImportAssetOptions.ForceUpdate);
                    sb.AppendLine("ok refresh");
                    break;
                case "menu":
                    sb.AppendLine($"menu {arg} -> {EditorApplication.ExecuteMenuItem(arg)}");
                    break;
                case "play":
                    EditorApplication.isPlaying = true;
                    sb.AppendLine("ok play");
                    break;
                case "stop":
                    EditorApplication.isPlaying = false;
                    sb.AppendLine("ok stop");
                    break;
                case "open":
                    // 열려 있는 씬에 저장 안 한 수정이 있으면 바꾸지 않는다 (OpenScene 은 묻지 않고 버린다)
                    if (EditorSceneManager.GetActiveScene().isDirty && !EditorApplication.isPlaying)
                    {
                        sb.AppendLine($"refused open {arg}: {EditorSceneManager.GetActiveScene().path} has unsaved changes");
                        break;
                    }
                    EditorSceneManager.OpenScene(arg);
                    sb.AppendLine($"ok open {arg}");
                    break;
                case "shot":
                    ScreenCapture.CaptureScreenshot(arg);
                    sb.AppendLine($"ok shot {arg}");
                    break;
                case "invoke":
                    sb.AppendLine($"invoke {arg} -> {Invoke(arg)}");
                    break;
                case "status":
                    sb.AppendLine($"playing={EditorApplication.isPlaying} compiling={EditorApplication.isCompiling} " +
                                  $"scene={EditorSceneManager.GetActiveScene().path} time={Time.time:F1}");
                    break;
                case "reimport":
                    // 에셋을 디스크에서 강제로 다시 읽기 (새로 추가한 필드가 메모리의 옛 값으로 남아 있을 때 — 초기값을 다시 적용)
                    AssetDatabase.ImportAsset(arg, ImportAssetOptions.ForceUpdate);
                    sb.AppendLine($"ok reimport {arg}");
                    break;
                case "resolve":
                    // manifest.json 을 바꾼 뒤 패키지 다시 해석 (포커스 없이)
                    UnityEditor.PackageManager.Client.Resolve();
                    sb.AppendLine("ok resolve");
                    break;
                case "clearlog":
                    lock (LogLock) { File.WriteAllText(LogPath, ""); }
                    sb.AppendLine("ok clearlog");
                    break;
                default:
                    sb.AppendLine($"unknown command: {cmd}");
                    break;
            }
        }

        // "Namespace.Type.Method optionalStringArg" 형태의 정적 메서드 호출
        static string Invoke(string arg)
        {
            string[] parts = arg.Split(new[] { ' ' }, 2);
            string full = parts[0];
            int dot = full.LastIndexOf('.');
            string typeName = full.Substring(0, dot);
            string methodName = full.Substring(dot + 1);

            Type type = Type.GetType($"{typeName}, Assembly-CSharp") ?? Type.GetType($"{typeName}, Assembly-CSharp-Editor");
#pragma warning disable UAC0005 // 패키지 어셈블리의 타입도 찾기 위해 (명령 실행 시점에만)
            if (type == null)
                foreach (System.Reflection.Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
                    if ((type = asm.GetType(typeName)) != null) break;
#pragma warning restore UAC0005
            if (type == null) return "type not found";

            MethodInfo method = type.GetMethod(methodName, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (method == null) return "method not found";

            object[] args = method.GetParameters().Length == 0 ? null : new object[] { parts.Length > 1 ? parts[1] : "" };
            return method.Invoke(null, args)?.ToString() ?? "null";
        }
    }
}
