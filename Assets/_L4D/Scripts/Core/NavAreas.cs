using UnityEngine.AI;

namespace L4D
{
    // NavMesh 구역 (2026-12-01 좀비 개편): Jump = 감염자 이동 링크(뛰어내리기·기어오르기, InfectedLinks).
    //   커먼 좀비만 Jump 를 쓴다 — 봇·인간형 적·특수 감염자의 길찾기는 Walk (링크로 뛰어내리지 않게)
    public static class NavAreas
    {
        public const int Jump = 2; // Unity 기본 구역: 0 Walkable, 1 Not Walkable, 2 Jump
        public const int Walk = NavMesh.AllAreas & ~(1 << Jump);
    }
}
