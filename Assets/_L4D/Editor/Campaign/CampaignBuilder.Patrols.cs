using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.AI;

namespace L4D.EditorTools
{
    // 오픈 미션 정찰대 (Patrol, 2026-10-10 — 사용자 요청 "돌아다니는 좀비 무리와 중립/적대 무리, 명칭은 정찰대"):
    // "Patrols" 루트 아래 경로 지점(지면 높이) 목록. 경로는 도로·들판을 따라 거점 사이를 잇고, 출발 지점(0,-122)에서 40m 넘게 떨어뜨린다.
    //   좀비 정찰대_동서도로 — 마을 동쪽 끝 ↔ 교차로 ↔ 농장 입구 (왕복, 10마리)
    //   좀비 정찰대_남동들판 — 추락 헬기 둘레 들판 (순환, 8마리)
    //   약탈자 정찰대_북쪽 — 통신 기지 남문 → 북쪽 간선 → 헬기 착륙장 앞 (왕복, 3명: 소총·SMG·산탄)
    //   중립 정찰대_서쪽 — 교차로 → 마을 동쪽 → 중앙 서쪽 들판 → 남쪽 간선 (순환, 3명: SMG·권총·헌팅)
    // 확인: 빌드 로그 "[L4D] OpenField patrols" (구간별 NavMesh 길 + 출발 지점에서 닿는지) · Scene 뷰 기즈모 · DevTools.Patrols
    public static partial class CampaignBuilder
    {
        // 지금 열린 씬에 정찰대 배치 (기존 Patrols 루트는 지운다). 오픈 미션만
        public static void PlacePatrols()
        {
            GameObject old = GameObject.Find("Patrols");
            if (old != null) Object.DestroyImmediate(old);
            OpenFieldPatrols();
        }

        static void OpenFieldPatrols()
        {
            Transform root = new GameObject("Patrols").transform;
            GameDatabase db = GameDatabase.I;
            void P(string name, PatrolKind kind, int count, bool loop, float speed, float spread, float startAt, WeaponData[] weapons, params float[] xz)
            {
                var go = new GameObject(name);
                go.transform.SetParent(root, false);
                var route = new Vector3[xz.Length / 2];
                for (int i = 0; i < route.Length; i++) route[i] = Ground(xz[i * 2], xz[i * 2 + 1]);
                go.transform.position = route[0];
                var p = go.AddComponent<Patrol>();
                p.kind = kind;
                p.count = count;
                p.loop = loop;
                p.speed = speed;
                p.spread = spread;
                p.startAt = startAt;
                p.weapons = weapons ?? new WeaponData[0];
                p.route = route;
            }
            P("좀비 정찰대_동서도로", PatrolKind.Zombies, 10, false, 0.9f, 3.5f, 0.35f, null,
              -58f, 6f, -20f, 2f, 20f, 1f, 60f, -2f, 82f, -4f);
            P("좀비 정찰대_남동들판", PatrolKind.Zombies, 8, true, 0.9f, 3f, 0f, null,
              14f, -58f, 60f, -60f, 68f, -96f, 36f, -100f);
            P("약탈자 정찰대_북쪽", PatrolKind.Hostile, 3, false, 1.3f, 2.5f, 0f,
              db != null ? new[] { db.assaultRifle, db.smg, db.pumpShotgun } : null,
              48f, 86f, 28f, 77f, 10f, 60f, 2f, 85f, -12f, 104f, -26f, 106f);
            P("중립 정찰대_서쪽", PatrolKind.Neutral, 3, true, 1.3f, 2.5f, 0.2f,
              db != null ? new[] { db.smg, db.pistol, db.huntingRifle } : null,
              10f, 6f, -50f, 6f, -44f, -40f, -8f, -48f, 0f, -12f);
        }

        // 정찰대 경로 검증 (NavMesh 를 구운 뒤): 구간마다 NavMesh 길이 이어지는지 + 출발 지점(from)에서 경로에 닿는지
        //   [L4D] <레벨> patrols: N (좀비 a · 약탈자 b · 중립 c), 경로 OK | 이름=길이m … / FAIL: 이름 구간 i
        public static string ValidatePatrols(string label, Vector3 from)
        {
            var patrols = Object.FindObjectsByType<Patrol>(FindObjectsInactive.Include);
            System.Array.Sort(patrols, (a, b) => string.CompareOrdinal(a.name, b.name));
            int zombies = 0, hostile = 0, neutral = 0;
            var fails = new List<string>();
            var detail = new StringBuilder();
            var path = new NavMeshPath();
            NavMesh.SamplePosition(from, out NavMeshHit start, 3f, NavMesh.AllAreas);
            foreach (Patrol p in patrols)
            {
                if (p.kind == PatrolKind.Zombies) zombies++;
                else if (p.kind == PatrolKind.Hostile) hostile++;
                else neutral++;
                Vector3[] r = p.route ?? new Vector3[0];
                var pts = new List<Vector3>();
                for (int i = 0; i < r.Length; i++)
                {
                    if (NavMesh.SamplePosition(r[i], out NavMeshHit hit, 4f, NavMesh.AllAreas)) pts.Add(hit.position);
                    else fails.Add($"{p.name} 지점 {i} NavMesh 없음");
                }
                if (pts.Count != r.Length || pts.Count == 0) continue;
                if (!p.PingPong) pts.Add(pts[0]);
                for (int i = 0; i + 1 < pts.Count; i++)
                    if (!NavMesh.CalculatePath(pts[i], pts[i + 1], NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                        fails.Add($"{p.name} 구간 {i}");
                if (!NavMesh.CalculatePath(start.position, pts[0], NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete)
                    fails.Add($"{p.name} 출발 지점에서 못 감");
                float len = Patrol.BuildPath(r, !p.PingPong, new List<Vector3>(), new List<float>());
                detail.Append($" {p.name}={len:F0}m");
            }
            string msg = $"[L4D] {label} patrols: {patrols.Length} (좀비 {zombies} · 약탈자 {hostile} · 중립 {neutral}), 경로 " +
                         (fails.Count == 0 ? "OK" : "FAIL: " + string.Join(", ", fails)) + " |" + detail;
            if (fails.Count > 0) Debug.LogWarning(msg);
            else Debug.Log(msg);
            return msg;
        }

        // 이미 만든 오픈 미션 씬에 정찰대만 넣기 (씬을 다시 빌드하지 않고): 열기 → 기존 Patrols 지우기 → 배치 → 검증 → 저장
        // invoke L4D.EditorTools.CampaignBuilder.AddPatrolsNow [nosave] — nosave = 지금 열린 오픈 미션 씬에 넣기만 (열지도 저장하지도 않음, 저장 안 한 수정이 있을 때)
        public static string AddPatrolsNow(string arg)
        {
            if (arg != null && arg.Trim() == "nosave")
            {
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                if (active.path != L4DSceneBuilder.OpenFieldPath) return $"열린 씬이 오픈 미션이 아님 ({active.name})";
                PlacePatrols();
                TeamSpawn t = Object.FindAnyObjectByType<TeamSpawn>();
                UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(active);
                return ValidatePatrols(active.name, t != null ? t.Point(0).position : Vector3.zero) + " (저장 안 함)";
            }
            for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
                if (UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).isDirty)
                    return $"열린 씬 {UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).name} 에 저장 안 한 수정이 있어 중단";
            var scene = UnityEditor.SceneManagement.EditorSceneManager.OpenScene(L4DSceneBuilder.OpenFieldPath, UnityEditor.SceneManagement.OpenSceneMode.Single);
            PlacePatrols();
            TeamSpawn ts = Object.FindAnyObjectByType<TeamSpawn>();
            string msg = ValidatePatrols(scene.name, ts != null ? ts.Point(0).position : Vector3.zero);
            UnityEditor.SceneManagement.EditorSceneManager.MarkSceneDirty(scene);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(scene);
            return msg;
        }
    }
}
