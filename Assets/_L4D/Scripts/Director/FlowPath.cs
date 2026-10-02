using UnityEngine;

namespace L4D
{
    // 시작 → 끝 세이프룸까지의 진행 경로 (자식 Transform 순서가 웨이포인트).
    // 디렉터가 생존자 진행도를 재고 "앞쪽"에 스폰하는 데 쓴다.
    public class FlowPath : MonoBehaviour
    {
        public static FlowPath I { get; private set; }

        Vector3[] _points;
        float[] _cumulative;

        public float TotalLength { get; private set; }

        void Awake()
        {
            I = this;
            Rebuild();
        }

        void OnDestroy()
        {
            if (I == this) I = null;
        }

        public void Rebuild()
        {
            int n = transform.childCount;
            _points = new Vector3[n];
            _cumulative = new float[n];
            for (int i = 0; i < n; i++)
            {
                _points[i] = transform.GetChild(i).position;
                if (i > 0) _cumulative[i] = _cumulative[i - 1] + Vector3.Distance(_points[i - 1], _points[i]);
            }
            TotalLength = n > 0 ? _cumulative[n - 1] : 0f;
        }

        // 위치를 경로에 투영한 진행 거리 (m)
        public float Progress(Vector3 position)
        {
            float best = 0f, bestSqr = float.MaxValue;
            for (int i = 0; i < _points.Length - 1; i++)
            {
                Vector3 a = _points[i], b = _points[i + 1];
                Vector3 ab = b - a;
                float t = Mathf.Clamp01(Vector3.Dot(position - a, ab) / Mathf.Max(0.0001f, ab.sqrMagnitude));
                Vector3 p = a + ab * t;
                float d = (position - p).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = _cumulative[i] + ab.magnitude * t;
                }
            }
            return best;
        }

        public Vector3 PointAt(float distance)
        {
            if (_points.Length == 0) return transform.position;
            distance = Mathf.Clamp(distance, 0f, TotalLength);
            for (int i = 0; i < _points.Length - 1; i++)
            {
                if (distance <= _cumulative[i + 1])
                {
                    float seg = _cumulative[i + 1] - _cumulative[i];
                    return Vector3.Lerp(_points[i], _points[i + 1], seg > 0f ? (distance - _cumulative[i]) / seg : 0f);
                }
            }
            return _points[_points.Length - 1];
        }

        void OnDrawGizmos()
        {
            Gizmos.color = new Color(0.3f, 0.9f, 1f, 0.8f);
            for (int i = 0; i < transform.childCount - 1; i++)
                Gizmos.DrawLine(transform.GetChild(i).position, transform.GetChild(i + 1).position);
        }
    }
}
