using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

namespace L4D
{
    // 감염자가 나올 수 있는 종류 (여러 개를 함께)
    [Flags]
    public enum SpawnZoneKind
    {
        None = 0,
        Common = 1,  // 배회 좀비 유지 + 맵 시작 때 미리 깔기
        Horde = 2,   // 호드 · 패닉 웨이브 · 담즙 호드
        Special = 4, // 헌터 · 부머 · 스모커
        Tank = 8,    // 탱크 (탱크 이벤트 영역 · 피날레)
        All = Common | Horde | Special | Tank,
    }

    // 감염자 스폰 구역 (2026-10-10 리워크): 감염자는 이 상자 안의 NavMesh 에서만 나온다 (디렉터의 배회·미리 깔기·호드·특수·탱크 전부).
    // 상자 = 이 오브젝트의 위치·회전(y 축) + size (스케일 무시), 바닥이 아니라 가운데 기준 — 높이(size.y)는 NavMesh 를 찾는 위아래 범위.
    // 빌더가 레벨마다 배치하고(L4DSceneBuilder.Zone), 에디터 Scene 뷰에 종류별 색 상자 + 이름으로 보인다 (선택하면 채워짐).
    // 켜고 끌 수 있다(오브젝트 비활성 = 스폰 안 함 — 이벤트로 열리는 구역). 서버만 쓰는 데이터 (네트워크 상태 없음)
    public class SpawnZone : MonoBehaviour
    {
        public static readonly List<SpawnZone> All = new List<SpawnZone>();

        [Tooltip("이 구역에서 나올 수 있는 것")]
        public SpawnZoneKind kinds = SpawnZoneKind.Common | SpawnZoneKind.Horde | SpawnZoneKind.Special;
        [Tooltip("상자 크기 (m): x·z = 바닥 넓이, y = NavMesh 를 찾는 위아래 범위")]
        public Vector3 size = new Vector3(12f, 4f, 12f);
        [Tooltip("고를 때 가중치 (넓이의 제곱근과 곱한다)")]
        [Min(0f)] public float weight = 1f;
        [Tooltip("맵 시작 때 미리 깔린 배회 좀비를 이 구역에 깐다 (Common 일 때)")]
        public bool prePopulate = true;

        // 진단 (서버): 이 구역에서 나온 감염자 수
        [NonSerialized] public int spawned;

        void OnEnable() { if (!All.Contains(this)) All.Add(this); }
        void OnDisable() => All.Remove(this);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        public bool Has(SpawnZoneKind k) => (kinds & k) != 0;

        // 켜진 구역 중 하나라도 point 를 담는가 (진단: 디렉터 스폰이 구역 안이었나)
        public static bool AnyContains(Vector3 point, float margin = 1f)
        {
            foreach (SpawnZone z in All)
                if (z.Contains(point, margin)) return true;
            return false;
        }
        public float Area => Mathf.Max(0.01f, size.x * size.z);
        Quaternion Rot => Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

        public Vector3 ToLocal(Vector3 world) => Quaternion.Inverse(Rot) * (world - transform.position);

        public bool Contains(Vector3 world, float margin = 0f)
        {
            Vector3 l = ToLocal(world);
            Vector3 h = size * 0.5f + Vector3.one * margin;
            return Mathf.Abs(l.x) <= h.x && Mathf.Abs(l.y) <= h.y && Mathf.Abs(l.z) <= h.z;
        }

        // 바닥 평면에서 point 까지 가장 가까운 거리 / 가장 먼 모서리 거리 (m)
        public float NearestDistance(Vector3 point)
        {
            Vector3 l = ToLocal(point);
            float dx = Mathf.Max(0f, Mathf.Abs(l.x) - size.x * 0.5f), dz = Mathf.Max(0f, Mathf.Abs(l.z) - size.z * 0.5f);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        public float FarthestDistance(Vector3 point)
        {
            Vector3 l = ToLocal(point);
            float dx = Mathf.Abs(l.x) + size.x * 0.5f, dz = Mathf.Abs(l.z) + size.z * 0.5f;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // 상자 안의 무작위 NavMesh 지점 (상자 밖으로 끌려 나간 표본은 버린다)
        public bool TrySample(out Vector3 point, int tries = 4)
        {
            float reach = Mathf.Max(1f, size.y * 0.5f + 0.5f);
            for (int i = 0; i < tries; i++)
            {
                var local = new Vector3(UnityEngine.Random.Range(-0.5f, 0.5f) * size.x, 0f, UnityEngine.Random.Range(-0.5f, 0.5f) * size.z);
                Vector3 q = transform.position + Rot * local;
                if (!NavMesh.SamplePosition(q, out NavMeshHit hit, reach, NavMesh.AllAreas)) continue;
                if (!Contains(hit.position, 0.3f)) continue;
                point = hit.position;
                return true;
            }
            point = transform.position;
            return false;
        }

        // 표시 색: 가장 "센" 종류 (탱크 > 특수 > 호드 > 배회)
        public Color GizmoColor =>
            Has(SpawnZoneKind.Tank) ? new Color(1f, 0.25f, 0.2f) :
            Has(SpawnZoneKind.Special) ? new Color(0.75f, 0.4f, 1f) :
            Has(SpawnZoneKind.Horde) ? new Color(1f, 0.6f, 0.15f) :
            new Color(0.35f, 0.95f, 0.35f);

        public string KindLabel
        {
            get
            {
                var parts = new List<string>();
                if (Has(SpawnZoneKind.Common)) parts.Add(prePopulate ? "배회+깔기" : "배회");
                if (Has(SpawnZoneKind.Horde)) parts.Add("호드");
                if (Has(SpawnZoneKind.Special)) parts.Add("특수");
                if (Has(SpawnZoneKind.Tank)) parts.Add("탱크");
                return parts.Count > 0 ? string.Join("·", parts) : "없음";
            }
        }

        // 이름 끝의 번호 ("Spawn_07_골목" → "07") — 지도·로그에서 구역을 가리킬 때
        public static string Number(string name)
        {
            int u = name.IndexOf('_');
            if (u < 0) return name;
            int e = name.IndexOf('_', u + 1);
            return e < 0 ? name.Substring(u + 1) : name.Substring(u + 1, e - u - 1);
        }

        void OnDrawGizmos() => Draw(false);
        void OnDrawGizmosSelected() => Draw(true);

        void Draw(bool selected)
        {
            Color c = GizmoColor;
            if (!isActiveAndEnabled) c *= 0.5f;
            Gizmos.matrix = Matrix4x4.TRS(transform.position, Rot, Vector3.one);
            Gizmos.color = new Color(c.r, c.g, c.b, selected ? 0.28f : 0.08f);
            Gizmos.DrawCube(Vector3.zero, size);
            Gizmos.color = new Color(c.r, c.g, c.b, selected ? 1f : 0.85f);
            Gizmos.DrawWireCube(Vector3.zero, size);
            // 바닥 테두리를 한 번 더 (위에서 볼 때 잘 보이게)
            Gizmos.DrawWireCube(new Vector3(0f, -size.y * 0.5f, 0f), new Vector3(size.x, 0.02f, size.z));
            Gizmos.matrix = Matrix4x4.identity;
#if UNITY_EDITOR
            if (selected || UnityEditor.SceneView.currentDrawingSceneView == null ||
                Vector3.Distance(UnityEditor.SceneView.currentDrawingSceneView.camera.transform.position, transform.position) < 120f)
            {
                var style = new GUIStyle(UnityEditor.EditorStyles.boldLabel) { normal = { textColor = c } };
                UnityEditor.Handles.Label(transform.position + Vector3.up * (size.y * 0.5f + 0.4f), $"{name}\n{KindLabel}", style);
            }
#endif
        }
    }
}
