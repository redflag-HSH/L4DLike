using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 커먼 좀비 유인 (서버): 파이프 폭탄(삐삐 소리, 굴러가는 폭탄을 따라감) · 담즙병(깨진 자리 — 담즙 맞은 좀비가 있으면 그 좀비를 공격).
    //   반경 안의 커먼은 평온하든 추적 중이든 생존자를 버리고 유인 쪽으로 간다 (CommonInfected.UpdateChase/UpdateCalm). 특수 감염자·인간형 적은 무시
    public sealed class Lure
    {
        public static readonly List<Lure> Active = new List<Lure>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Active.Clear();

        public ThrowableType kind;
        public float radius;
        public float until;
        Transform _follow;
        Vector3 _pos;

        public Vector3 Position => _follow != null ? _follow.position : _pos;
        public bool Alive => Time.time < until;

        public static Lure Add(ThrowableType kind, Vector3 position, Transform follow, float radius, float seconds)
        {
            var l = new Lure { kind = kind, _pos = position, _follow = follow, radius = radius, until = Time.time + seconds };
            Active.Add(l);
            return l;
        }

        // 따라가던 물체가 사라져도 마지막 자리에 남는다 (폭발 직후 잠깐)
        public void End()
        {
            until = 0f;
            Active.Remove(this);
        }

        public void Freeze()
        {
            if (_follow != null) _pos = _follow.position;
            _follow = null;
        }

        // p 에서 가장 가까운 살아 있는 유인 (반경 안)
        public static Lure Find(Vector3 p)
        {
            Lure best = null;
            float bestD = float.MaxValue;
            for (int i = Active.Count - 1; i >= 0; i--)
            {
                Lure l = Active[i];
                if (!l.Alive)
                {
                    Active.RemoveAt(i);
                    continue;
                }
                float d = (l.Position - p).sqrMagnitude;
                if (d < l.radius * l.radius && d < bestD)
                {
                    bestD = d;
                    best = l;
                }
            }
            return best;
        }
    }
}
