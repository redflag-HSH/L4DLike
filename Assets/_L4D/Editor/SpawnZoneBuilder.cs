using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace L4D.EditorTools
{
    // 감염자 스폰 구역(SpawnZone) 배치 도구 (씬 빌더 공용): 레벨마다 정한 구역을 "SpawnZones" 루트 아래에 놓고,
    // NavMesh 를 구운 뒤 구역마다 생존자 시작 위치에서 걸어갈 수 있는 NavMesh 가 얼마나 덮이는지 검증해 로그로 남긴다
    //   [L4D] <레벨> spawn zones: N (배회 a · 호드 b · 특수 c · 탱크 d), 도달 NavMesh 평균 x% [낮음: …]
    // 구역 표: 캠페인 = CampaignBuilder.SpawnZones.cs, 테스트 야드 = 여기 TestYard
    public static class SpawnZoneBuilder
    {
        public const SpawnZoneKind C = SpawnZoneKind.Common, H = SpawnZoneKind.Horde, S = SpawnZoneKind.Special, T = SpawnZoneKind.Tank;
        public const SpawnZoneKind CH = C | H, CHS = C | H | S, CHT = C | H | T, CHST = C | H | S | T;

        // 구역 하나. floor = 바닥 가운데 (상자 가운데는 바닥 + 1m), sizeXZ = 바닥 넓이, height = NavMesh 를 찾는 위아래 범위
        public static SpawnZone Zone(Transform root, int index, string label, Vector3 floor, Vector2 sizeXZ, SpawnZoneKind kinds,
                                     float yaw = 0f, bool prePopulate = true, float height = 4f)
        {
            var go = new GameObject($"Spawn_{index:00}_{label}");
            go.transform.SetParent(root, false);
            go.transform.SetPositionAndRotation(floor + Vector3.up * 1f, Quaternion.Euler(0f, yaw, 0f));
            var z = go.AddComponent<SpawnZone>();
            z.kinds = kinds;
            z.size = new Vector3(sizeXZ.x, height, sizeXZ.y);
            z.prePopulate = prePopulate;
            return z;
        }

        public static Transform Root()
        {
            var existing = GameObject.Find("SpawnZones");
            return existing != null ? existing.transform : new GameObject("SpawnZones").transform;
        }

        // 구역마다 2m 격자 표본: 상자 안 NavMesh 이고 from(생존자 시작)에서 길이 이어지는 비율. NavMesh 를 구운 뒤에
        public static string Validate(string label, Vector3 from)
        {
            var zones = Object.FindObjectsByType<SpawnZone>(FindObjectsInactive.Include);
            System.Array.Sort(zones, (a, b) => string.CompareOrdinal(a.name, b.name));
            if (zones.Length == 0)
            {
                string none = $"[L4D] {label} spawn zones: 0 — 감염자가 나오지 않는다";
                Debug.LogWarning(none);
                return none;
            }
            NavMesh.SamplePosition(from, out NavMeshHit start, 3f, NavMesh.AllAreas);
            var path = new NavMeshPath();
            int common = 0, horde = 0, special = 0, tank = 0;
            float sum = 0f;
            var low = new List<string>();
            var detail = new StringBuilder();
            foreach (SpawnZone z in zones)
            {
                if (z.Has(SpawnZoneKind.Common)) common++;
                if (z.Has(SpawnZoneKind.Horde)) horde++;
                if (z.Has(SpawnZoneKind.Special)) special++;
                if (z.Has(SpawnZoneKind.Tank)) tank++;
                int total = 0, ok = 0;
                Quaternion rot = Quaternion.Euler(0f, z.transform.eulerAngles.y, 0f);
                float reach = Mathf.Max(1f, z.size.y * 0.5f + 0.5f);
                for (float x = -z.size.x * 0.5f + 1f; x <= z.size.x * 0.5f; x += 2f)
                    for (float zz = -z.size.z * 0.5f + 1f; zz <= z.size.z * 0.5f; zz += 2f)
                    {
                        total++;
                        Vector3 q = z.transform.position + rot * new Vector3(x, 0f, zz);
                        if (!NavMesh.SamplePosition(q, out NavMeshHit hit, reach, NavMesh.AllAreas) || !z.Contains(hit.position, 0.3f)) continue;
                        if (!NavMesh.CalculatePath(start.position, hit.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                        ok++;
                    }
                float pct = total > 0 ? ok * 100f / total : 0f;
                sum += pct;
                detail.Append($" {SpawnZone.Number(z.name)}={pct:F0}%");
                if (pct < 25f) low.Add($"{z.name}({pct:F0}%)");
            }
            string msg = $"[L4D] {label} spawn zones: {zones.Length} (배회 {common} · 호드 {horde} · 특수 {special} · 탱크 {tank}), 도달 NavMesh 평균 {sum / zones.Length:F0}%" +
                         (low.Count > 0 ? $" 낮음: {string.Join(", ", low)}" : "") + " |" + detail;
            if (low.Count > 0) Debug.LogWarning(msg);
            else Debug.Log(msg);
            return msg;
        }

        // 열린 씬의 구역 검증만 다시 (구역을 손으로 옮긴 뒤). invoke L4D.EditorTools.SpawnZoneBuilder.ValidateNow
        public static string ValidateNow(string _)
        {
            TeamSpawn ts = Object.FindAnyObjectByType<TeamSpawn>();
            return Validate(UnityEngine.SceneManagement.SceneManager.GetActiveScene().name, ts != null ? ts.Point(0).position : Vector3.zero);
        }

        // 이미 만든 씬들에 구역만 넣기 (씬을 다시 빌드하지 않고): 씬마다 열기 → 기존 SpawnZones 지우기 → 배치 → 검증 → 저장.
        // invoke L4D.EditorTools.SpawnZoneBuilder.AddToScenesNow [main|1~5|6|all]
        public static string AddToScenesNow(string arg)
        {
            arg = string.IsNullOrWhiteSpace(arg) ? "all" : arg.Trim();
            var sb = new StringBuilder();
            void One(string path, int chapter)
            {
                if (!System.IO.File.Exists(path)) return;
                var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(path, UnityEditor.SceneManagement.OpenSceneMode.Single);
                if (chapter == 0)
                {
                    GameObject old = GameObject.Find("SpawnZones");
                    if (old != null) Object.DestroyImmediate(old);
                    TestYard();
                }
                else CampaignBuilder.PlaceSpawnZones(chapter);
                TeamSpawn ts = Object.FindAnyObjectByType<TeamSpawn>();
                sb.AppendLine(Validate(scene.name, ts != null ? ts.Point(0).position : Vector3.zero));
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
                UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
            }
            if (arg == "all" || arg == "main") One(L4DSceneBuilder.ScenePath, 0);
            for (int n = 1; n <= 5; n++)
                if (arg == "all" || arg == n.ToString()) One(L4DSceneBuilder.ChapterPath(n), n);
            if (arg == "all" || arg == "17") One(L4DSceneBuilder.ChapterPath(6), 17); // 챕터 6 "폭주 열차" (6 은 오픈 미션)
            if (arg == "all" || arg == "6") One(L4DSceneBuilder.OpenFieldPath, 6);
            return sb.ToString();
        }

        // 진단: 열린 씬의 구역 수 + 기즈모 표시 상태 (스크립트별 기즈모 켜짐 = Gizmos 메뉴, Scene 뷰 Gizmos 토글)
        // invoke L4D.EditorTools.SpawnZoneBuilder.GizmoInfo
        public static string GizmoInfo(string _)
        {
            var sb = new StringBuilder();
            var zones = Object.FindObjectsByType<SpawnZone>(FindObjectsInactive.Include);
            sb.Append($"scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name} zones={zones.Length} active={System.Array.FindAll(zones, z => z.isActiveAndEnabled).Length}");
            foreach (Patrol p in Object.FindObjectsByType<Patrol>(FindObjectsInactive.Include))
                sb.Append($" | patrol {p.name} active={p.isActiveAndEnabled} route={(p.route != null ? p.route.Length : 0)} path={p.PreviewPath().Count}");
            foreach (SceneView v in SceneView.sceneViews)
                sb.Append($" | sceneView drawGizmos={v.drawGizmos} cam={v.camera.transform.position:F0}");
            var au = typeof(Editor).Assembly.GetType("UnityEditor.AnnotationUtility");
            var get = au?.GetMethod("GetAnnotations", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (get != null)
            {
                foreach (object a in (System.Array)get.Invoke(null, null))
                {
                    var t = a.GetType();
                    string cls = (string)t.GetField("scriptClass").GetValue(a);
                    if (cls != "SpawnZone" && cls != "TeamSpawn" && cls != "ZombieNest" && cls != "HumanCamp" && cls != "Patrol") continue;
                    sb.Append($" | {cls} gizmo={t.GetField("gizmoEnabled").GetValue(a)} icon={t.GetField("iconEnabled").GetValue(a)} flags={t.GetField("flags").GetValue(a)}");
                }
            }
            else sb.Append(" | AnnotationUtility 없음");
            return sb.ToString();
        }

        // 테스트 야드 (x,z ∈ [-44, 44], 시작 (0,-30)): 가장자리 네 곳
        public static void TestYard()
        {
            Transform root = Root();
            Zone(root, 1, "북서", new Vector3(-30f, 0f, 36f), new Vector2(24f, 12f), CHS);
            Zone(root, 2, "북쪽", new Vector3(8f, 0f, 38f), new Vector2(30f, 10f), CHST);
            Zone(root, 3, "동쪽", new Vector3(38f, 0f, -6f), new Vector2(10f, 24f), CHST);
            Zone(root, 4, "서쪽", new Vector3(-38f, 0f, -10f), new Vector2(10f, 30f), CHS);
        }
    }
}
