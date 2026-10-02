using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 생존자에게 보이지 않는 NavMesh 스폰 지점 찾기
    public static class SpawnFinder
    {
        static readonly NavMeshPath Path = new NavMeshPath();

        // 어떤 생존자에게도 보이지 않는가 (머리 → 스폰 지점의 발/머리 두 점)
        public static bool IsHidden(Vector3 point)
        {
            foreach (Survivor s in Survivor.All)
            {
                if (!s.IsAlive) continue;
                Vector3 eye = s.HeadPosition;
                if (PhysicsUtil.HasLineOfSight(eye, point + Vector3.up * 1.6f)) return false;
                if (PhysicsUtil.HasLineOfSight(eye, point + Vector3.up * 0.4f)) return false;
            }
            return true;
        }

        // 세이프룸(시작/도착) 안이나 문턱 근처인가. margin = 영역을 넓히는 여유 (m)
        public static bool InNoSpawnZone(Vector3 point, float margin = 1.5f)
        {
            foreach (SurvivorZone z in SurvivorZone.SpawnBlockers)
                if (z.ContainsPoint(point, margin)) return true;
            return false;
        }

        public static float NearestSurvivorDistance(Vector3 point)
        {
            float best = float.MaxValue;
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive) best = Mathf.Min(best, Vector3.Distance(s.Position, point));
            return best;
        }

        // center 주변 [minDist, maxDist] 링에서 숨은 지점. aheadBias > 0 이면 FlowPath 진행 방향 앞쪽을 선호.
        // 숨은 곳이 없으면 allowVisible 일 때 가장 먼 후보를 반환.
        public static bool Find(Vector3 center, float minDist, float maxDist, float aheadBias, bool allowVisible, out Vector3 result)
        {
            result = center;
            Vector3 ahead = Vector3.zero;
            FlowPath flow = FlowPath.I;
            if (flow != null && aheadBias > 0f)
            {
                float p = flow.Progress(center);
                ahead = (flow.PointAt(p + 30f) - center);
                ahead.y = 0f;
                ahead = ahead.sqrMagnitude > 0.01f ? ahead.normalized : Vector3.zero;
            }

            float bestFallback = -1f;
            Vector3 fallback = center;
            for (int i = 0; i < 30; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized;
                Vector3 dir = new Vector3(c.x, 0f, c.y);
                if (ahead != Vector3.zero && Random.value < aheadBias)
                    dir = Vector3.Slerp(ahead, dir, Random.Range(0f, 0.45f)).normalized;

                Vector3 candidate = center + dir * Random.Range(minDist, maxDist);
                if (!NavMesh.SamplePosition(candidate, out NavMeshHit hit, 4f, NavMesh.AllAreas)) continue;
                Vector3 pos = hit.position;
                // 세이프룸은 벽에 가려 "숨은 지점"으로 뽑히기 쉽다 → 제외
                if (InNoSpawnZone(pos)) continue;
                float near = NearestSurvivorDistance(pos);
                if (near < minDist * 0.8f) continue;
                if (!Reachable(pos, center)) continue;

                if (IsHidden(pos))
                {
                    result = pos;
                    return true;
                }
                if (near > bestFallback)
                {
                    bestFallback = near;
                    fallback = pos;
                }
            }

            if (allowVisible && bestFallback > 0f)
            {
                result = fallback;
                return true;
            }
            return false;
        }

        static bool Reachable(Vector3 from, Vector3 to)
        {
            if (!NavMesh.SamplePosition(to, out NavMeshHit target, 3f, NavMesh.AllAreas)) return false;
            return NavMesh.CalculatePath(from, target.position, NavMesh.AllAreas, Path) && Path.status == NavMeshPathStatus.PathComplete;
        }
    }
}
