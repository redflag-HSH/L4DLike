using UnityEngine;

namespace L4D.EditorTools
{
    // 선로 부품 (챕터 6 "폭주 열차"의 흐르는 배경)
    public static partial class EnvMeshes
    {
        // 침목 한 줄: 상자(폭 × 높이 × 길이) 자리에 간격마다 침목 하나씩 — 렌더러 하나로 (타일 한 장에 침목 100개)
        public static void MakeTies(GameObject box, float spacing, float tieWidth)
        {
            if (!Active) return;
            Vector3 s = Quant(box.transform.localScale);
            int count = Mathf.Max(1, Mathf.RoundToInt(s.z / spacing));
            box.GetComponent<MeshFilter>().sharedMesh = Get($"Cube.Ties.{Key(s)}.{count}", () =>
            {
                var m = new MeshBuf();
                float step = s.z / count;
                for (int i = 0; i < count; i++)
                    m.Box(new Vector3(0f, 0f, -s.z * 0.5f + (i + 0.5f) * step), new Vector3(s.x, s.y, tieWidth), 0.015f);
                return m;
            }, s);
        }
    }
}
