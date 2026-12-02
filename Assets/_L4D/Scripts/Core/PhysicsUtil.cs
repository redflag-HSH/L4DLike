using System;
using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    public static class PhysicsUtil
    {
        static readonly RaycastHit[] Hits = new RaycastHit[64];

        // ignoreRoot 하위 콜라이더를 무시한 가장 가까운 히트
        public static bool Raycast(Vector3 origin, Vector3 dir, float maxDistance, int mask, Transform ignoreRoot, out RaycastHit best)
        {
            int n = Physics.RaycastNonAlloc(origin, dir, Hits, maxDistance, mask, QueryTriggerInteraction.Ignore);
            best = default;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < n; i++)
            {
                RaycastHit h = Hits[i];
                if (ignoreRoot != null && h.collider.transform.IsChildOf(ignoreRoot)) continue;
                if (h.distance < bestDistance)
                {
                    bestDistance = h.distance;
                    best = h;
                }
            }
            return bestDistance < float.MaxValue;
        }

        // 거리순 정렬된 히트 목록 (관통 사격용). 반환된 배열은 다음 호출 때 덮어써진다.
        public static int RaycastAllSorted(Vector3 origin, Vector3 dir, float maxDistance, int mask, out RaycastHit[] hits)
        {
            int n = Physics.RaycastNonAlloc(origin, dir, Hits, maxDistance, mask, QueryTriggerInteraction.Ignore);
            Array.Sort(Hits, 0, n, Comparer.Instance);
            hits = Hits;
            return n;
        }

        // 두 점 사이에 환경 지오메트리가 없는지
        public static bool HasLineOfSight(Vector3 from, Vector3 to)
        {
            Vector3 d = to - from;
            return !Physics.Raycast(from, d, d.magnitude, Layers.SightMask, QueryTriggerInteraction.Ignore);
        }

        // AI 의 눈: 지오메트리 + 연막 (연막탄 — SmokeVolume). 몸이 닿는 판정(부머 구토·스모커 혀)은 HasLineOfSight 그대로
        public static bool CanSee(Vector3 from, Vector3 to) => HasLineOfSight(from, to) && !SmokeVolume.BlocksSight(from, to);

        sealed class Comparer : IComparer<RaycastHit>
        {
            public static readonly Comparer Instance = new Comparer();
            public int Compare(RaycastHit a, RaycastHit b) => a.distance.CompareTo(b.distance);
        }
    }
}
