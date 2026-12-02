using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 감염자 스폰 지점 찾기: 정해진 스폰 구역(SpawnZone) 안의 NavMesh 에서만, 생존자에게 보이지 않는 곳 (2026-10-10 리워크 —
    // 이전엔 기준 생존자 주변 링의 아무 NavMesh 나 골랐다)
    public static class SpawnFinder
    {
        static readonly NavMeshPath Path = new NavMeshPath();
        static readonly List<SpawnZone> Candidates = new List<SpawnZone>();
        static readonly List<float> Weights = new List<float>();
        static readonly HashSet<SpawnZoneKind> Warned = new HashSet<SpawnZoneKind>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Warned.Clear();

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

        public static bool HasZones(SpawnZoneKind kind)
        {
            foreach (SpawnZone z in SpawnZone.All)
                if (z.Has(kind)) return true;
            return false;
        }

        // kind 구역 중 anchor 에서 [minDist, maxDist] 에 걸치는 곳의 숨은 지점. aheadBias > 0 이면 FlowPath 진행 방향 앞쪽 구역을 선호.
        // 그 거리에 구역이 없으면 minDist 밖의 가장 가까운 구역들로. 숨은 곳이 없으면 allowVisible 일 때 생존자에게서 가장 먼 후보.
        // 구역이 하나도 없으면 스폰하지 않는다 (경고 한 번)
        public static bool Find(SpawnZoneKind kind, Vector3 anchor, float minDist, float maxDist, float aheadBias, bool allowVisible,
                                out Vector3 result, out SpawnZone zone)
        {
            result = anchor;
            zone = null;
            if (!Collect(kind, anchor, minDist, maxDist, aheadBias)) return false;

            float bestFallback = -1f;
            Vector3 fallback = anchor;
            SpawnZone fallbackZone = null;
            for (int i = 0; i < 30; i++)
            {
                SpawnZone z = Pick();
                if (!z.TrySample(out Vector3 pos, 2)) continue;
                // 세이프룸은 벽에 가려 "숨은 지점"으로 뽑히기 쉽다 → 제외 (구역이 세이프룸에 걸쳐 있어도)
                if (InNoSpawnZone(pos)) continue;
                float near = NearestSurvivorDistance(pos);
                if (near < Mathf.Max(8f, minDist * 0.8f)) continue;
                if (!Reachable(pos, anchor, kind == SpawnZoneKind.Special || kind == SpawnZoneKind.Tank ? NavAreas.Walk : NavMesh.AllAreas)) continue;

                if (IsHidden(pos))
                {
                    result = pos;
                    zone = z;
                    return true;
                }
                if (near > bestFallback)
                {
                    bestFallback = near;
                    fallback = pos;
                    fallbackZone = z;
                }
            }

            if (allowVisible && bestFallback > 0f)
            {
                result = fallback;
                zone = fallbackZone;
                return true;
            }
            return false;
        }

        // 후보 구역과 가중치 (가중치 × √넓이 × 앞쪽 선호)
        static bool Collect(SpawnZoneKind kind, Vector3 anchor, float minDist, float maxDist, float aheadBias)
        {
            Candidates.Clear();
            Weights.Clear();
            bool any = false;
            foreach (SpawnZone z in SpawnZone.All)
            {
                if (!z.Has(kind)) continue;
                any = true;
                if (z.FarthestDistance(anchor) >= minDist && z.NearestDistance(anchor) <= maxDist) Candidates.Add(z);
            }
            if (!any)
            {
                if (Warned.Add(kind)) Debug.LogWarning($"[L4D] {kind} 스폰 구역이 없습니다 — 스폰하지 않음 (빌더가 SpawnZone 을 배치해야 함)");
                return false;
            }
            if (Candidates.Count == 0)
            {
                // 그 거리에 구역이 없으면: minDist 밖에서 가장 가까운 구역 3곳
                var sorted = new List<SpawnZone>();
                foreach (SpawnZone z in SpawnZone.All)
                    if (z.Has(kind) && z.FarthestDistance(anchor) >= minDist * 0.8f) sorted.Add(z);
                sorted.Sort((a, b) => a.NearestDistance(anchor).CompareTo(b.NearestDistance(anchor)));
                for (int i = 0; i < Mathf.Min(3, sorted.Count); i++) Candidates.Add(sorted[i]);
                if (Candidates.Count == 0) return false;
            }

            FlowPath flow = FlowPath.I;
            float anchorProgress = flow != null ? flow.Progress(anchor) : 0f;
            foreach (SpawnZone z in Candidates)
            {
                float w = z.weight * Mathf.Sqrt(z.Area);
                if (flow != null && aheadBias > 0f)
                    w *= flow.Progress(z.transform.position) >= anchorProgress ? 1f + 2f * aheadBias : Mathf.Max(0.15f, 1f - aheadBias);
                Weights.Add(Mathf.Max(0.0001f, w));
            }
            return true;
        }

        static SpawnZone Pick()
        {
            float sum = 0f;
            foreach (float w in Weights) sum += w;
            float r = Random.value * sum;
            for (int i = 0; i < Candidates.Count; i++)
            {
                r -= Weights[i];
                if (r <= 0f) return Candidates[i];
            }
            return Candidates[Candidates.Count - 1];
        }

        // mask: 커먼 = 이동 링크 포함 (AllAreas), 특수·탱크 = 걸어서 (NavAreas.Walk)
        static bool Reachable(Vector3 from, Vector3 to, int mask)
        {
            if (!NavMesh.SamplePosition(to, out NavMeshHit target, 3f, NavMesh.AllAreas)) return false;
            if (!NavMesh.CalculatePath(from, target.position, mask, Path)) return false;
            if (Path.status == NavMeshPathStatus.PathComplete) return true;
            // 모닥불: 바리케이드에 막혀 끊긴 길도 된다 (좀비가 부수고 들어간다) — 끊긴 끝이 서 있는 바리케이드 앞
            if (Path.status == NavMeshPathStatus.PathPartial && Barricade.All.Count > 0 && Path.corners.Length > 0)
                return Barricade.Nearest(Path.corners[Path.corners.Length - 1], 3f) != null;
            return false;
        }
    }
}
