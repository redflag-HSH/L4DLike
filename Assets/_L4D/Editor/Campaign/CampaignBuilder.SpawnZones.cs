using UnityEngine;
using static L4D.EditorTools.SpawnZoneBuilder;

namespace L4D.EditorTools
{
    // 레벨별 감염자 스폰 구역 (SpawnZone) — 감염자는 이 상자 안에서만 나온다 (2026-10-10).
    // 좌표 = 각 챕터 파일 머리 주석의 구역(+z 진행), (x, 바닥 y, z) 바닥 가운데 + 바닥 넓이. 종류: C 배회(+미리 깔기) · H 호드 · S 특수 · T 탱크.
    // 대체로 흐름 경로를 따라 구간마다 하나, 옆 공간(골목·매장·통로)은 호드가 쏟아져 나오는 자리로. 시작 세이프룸 문 앞 15m 와 도착 세이프룸 앞은 비운다.
    // 확인: 빌드 로그 "[L4D] Chapter N spawn zones" (구역별 도달 NavMesh %) · LevelSnapshot 지도의 색 상자 · 에디터 Scene 뷰 기즈모
    public static partial class CampaignBuilder
    {
        // 지금 열린 씬에 구역 배치 (기존 SpawnZones 루트는 지운다). chapter 1~5, 6 = 오픈 미션 — SpawnZoneBuilder.AddToScenesNow 가 부른다
        public static void PlaceSpawnZones(int chapter)
        {
            GameObject old = GameObject.Find("SpawnZones");
            if (old != null) Object.DestroyImmediate(old);
            if (chapter == 6) OpenFieldSpawnZones();
            else SpawnZones(chapter == 17 ? 6 : chapter); // 17 = 챕터 6 "폭주 열차" (게임 번호 — 6 은 오픈 미션)
        }

        static void SpawnZones(int chapter)
        {
            Transform r = SpawnZoneBuilder.Root();
            switch (chapter)
            {
                case 1: // 무너진 거리
                    SpawnZoneBuilder.Zone(r, 1, "거리A_남", new Vector3(0f, 0f, 24f), new Vector2(16f, 16f), CHS);
                    SpawnZoneBuilder.Zone(r, 2, "거리A_북", new Vector3(0f, 0f, 48f), new Vector2(16f, 24f), CHS);
                    SpawnZoneBuilder.Zone(r, 3, "골목", new Vector3(19f, 0f, 56f), new Vector2(18f, 5f), CH);
                    SpawnZoneBuilder.Zone(r, 4, "안뜰", new Vector3(41f, 0f, 59f), new Vector2(20f, 22f), CHS);
                    SpawnZoneBuilder.Zone(r, 5, "창고_남", new Vector3(46f, 0f, 84f), new Vector2(22f, 20f), CHS);
                    SpawnZoneBuilder.Zone(r, 6, "창고_북", new Vector3(46f, 0f, 103f), new Vector2(22f, 16f), CHS);
                    SpawnZoneBuilder.Zone(r, 7, "거리B_남", new Vector3(48f, 0f, 125f), new Vector2(14f, 22f), CHST);
                    SpawnZoneBuilder.Zone(r, 8, "거리B_중", new Vector3(48f, 0f, 148f), new Vector2(14f, 20f), CHST);
                    SpawnZoneBuilder.Zone(r, 9, "거리B_북", new Vector3(48f, 0f, 168f), new Vector2(14f, 14f), CHST);
                    break;
                case 2: // 지하철 (광장 0 → 매표소·승강장 -6 → 선로·발전기실 -7 → 출구 광장 0)
                    SpawnZoneBuilder.Zone(r, 1, "광장", new Vector3(0f, 0f, 12f), new Vector2(36f, 14f), CHS);
                    SpawnZoneBuilder.Zone(r, 2, "매표소", new Vector3(0f, -6f, 41f), new Vector2(22f, 16f), CHS);
                    SpawnZoneBuilder.Zone(r, 3, "승강장홀", new Vector3(0f, -6.5f, 74f), new Vector2(20f, 30f), CHS, height: 5f);
                    SpawnZoneBuilder.Zone(r, 4, "선로터널_남", new Vector3(0f, -7f, 106f), new Vector2(12f, 24f), CHS);
                    SpawnZoneBuilder.Zone(r, 5, "선로터널_북", new Vector3(0f, -7f, 130f), new Vector2(12f, 20f), CHS);
                    SpawnZoneBuilder.Zone(r, 6, "정비통로", new Vector3(17f, -7f, 136f), new Vector2(22f, 4f), CH);
                    SpawnZoneBuilder.Zone(r, 7, "발전기실", new Vector3(38f, -7f, 138f), new Vector2(20f, 24f), CHS);
                    SpawnZoneBuilder.Zone(r, 8, "출구광장_남", new Vector3(42f, 0f, 174f), new Vector2(46f, 16f), CHST);
                    SpawnZoneBuilder.Zone(r, 9, "출구광장_북", new Vector3(42f, 0f, 188f), new Vector2(46f, 8f), CHT);
                    break;
                case 3: // 고가도로 (톨게이트·고가 0 → 공사장·북쪽 거리 -8)
                    SpawnZoneBuilder.Zone(r, 1, "톨게이트", new Vector3(0f, 0f, 18f), new Vector2(36f, 18f), CHS);
                    SpawnZoneBuilder.Zone(r, 2, "고가_1", new Vector3(0f, 0f, 43f), new Vector2(22f, 22f), CHS);
                    SpawnZoneBuilder.Zone(r, 3, "고가_2", new Vector3(0f, 0f, 66f), new Vector2(22f, 22f), CHS);
                    SpawnZoneBuilder.Zone(r, 4, "고가_3_탱크", new Vector3(0f, 0f, 90f), new Vector2(22f, 22f), CHST);
                    SpawnZoneBuilder.Zone(r, 5, "고가_4", new Vector3(0f, 0f, 114f), new Vector2(22f, 22f), CHST);
                    SpawnZoneBuilder.Zone(r, 6, "고가_5", new Vector3(0f, 0f, 136f), new Vector2(22f, 18f), CHS);
                    SpawnZoneBuilder.Zone(r, 7, "공사장_남", new Vector3(-47f, -8f, 132f), new Vector2(34f, 22f), CHS);
                    SpawnZoneBuilder.Zone(r, 8, "공사장_북", new Vector3(-47f, -8f, 160f), new Vector2(34f, 30f), CHS);
                    SpawnZoneBuilder.Zone(r, 9, "북쪽거리", new Vector3(-48f, -8f, 198f), new Vector2(18f, 36f), CHS);
                    break;
                case 6: // 폭주 열차 (갑판 1.2, 화차 길이 18 + 연결부 1.6 — 호드는 뒤따라오거나 앞 화차 안에서 나온다)
                    SpawnZoneBuilder.Zone(r, 1, "무개화차1", new Vector3(0f, 1.2f, 28.6f), new Vector2(5f, 18f), SpawnZoneBuilder.H | SpawnZoneBuilder.S);
                    SpawnZoneBuilder.Zone(r, 2, "유개화차", new Vector3(0f, 1.2f, 48.2f), new Vector2(5f, 18f), CHS);
                    SpawnZoneBuilder.Zone(r, 3, "컨테이너", new Vector3(0f, 1.2f, 67.8f), new Vector2(5f, 18f), CHS);
                    SpawnZoneBuilder.Zone(r, 4, "탱크화차", new Vector3(0f, 1.2f, 87.4f), new Vector2(5f, 18f), CH);
                    SpawnZoneBuilder.Zone(r, 5, "차량화차", new Vector3(0f, 1.2f, 107f), new Vector2(5f, 18f), CHS);
                    SpawnZoneBuilder.Zone(r, 6, "객차", new Vector3(0f, 1.2f, 126.6f), new Vector2(5f, 18f), CHS);
                    SpawnZoneBuilder.Zone(r, 7, "장갑차_뒤", new Vector3(0f, 1.2f, 141.6f), new Vector2(5f, 8f), CH);
                    SpawnZoneBuilder.Zone(r, 8, "무기고", new Vector3(0f, 1.2f, 150.6f), new Vector2(5f, 8f), SpawnZoneBuilder.H | SpawnZoneBuilder.S);
                    SpawnZoneBuilder.Zone(r, 9, "무개화차2_탱크", new Vector3(0f, 1.2f, 165.8f), new Vector2(5f, 18f), CHST);
                    SpawnZoneBuilder.Zone(r, 10, "지붕", new Vector3(0f, 4.35f, 185.4f), new Vector2(5f, 18f), CHST);
                    break;
                case 4: // 쇼핑몰 (질주: 아트리움 경보 → 호드는 양옆 매장에서 쏟아져 나온다)
                    SpawnZoneBuilder.Zone(r, 1, "주차장_남", new Vector3(0f, 0f, 20f), new Vector2(76f, 14f), CHS);
                    SpawnZoneBuilder.Zone(r, 2, "주차장_북", new Vector3(0f, 0f, 38f), new Vector2(76f, 16f), CHS);
                    SpawnZoneBuilder.Zone(r, 3, "로비", new Vector3(0f, 0f, 54f), new Vector2(76f, 9f), CHS);
                    SpawnZoneBuilder.Zone(r, 4, "아트리움_남", new Vector3(0f, 0f, 72f), new Vector2(26f, 22f), C);
                    SpawnZoneBuilder.Zone(r, 5, "아트리움_북", new Vector3(0f, 0f, 98f), new Vector2(26f, 24f), C);
                    SpawnZoneBuilder.Zone(r, 6, "매장_서남", new Vector3(-27f, 0f, 69f), new Vector2(24f, 14f), CHS);
                    SpawnZoneBuilder.Zone(r, 7, "매장_서중", new Vector3(-27f, 0f, 86f), new Vector2(24f, 14f), CHS);
                    SpawnZoneBuilder.Zone(r, 8, "매장_서북", new Vector3(-27f, 0f, 104f), new Vector2(24f, 12f), CHS);
                    SpawnZoneBuilder.Zone(r, 9, "매장_동남", new Vector3(27f, 0f, 69f), new Vector2(24f, 14f), CHS);
                    SpawnZoneBuilder.Zone(r, 10, "매장_동중", new Vector3(27f, 0f, 86f), new Vector2(24f, 14f), CHS);
                    SpawnZoneBuilder.Zone(r, 11, "매장_동북", new Vector3(27f, 0f, 104f), new Vector2(24f, 12f), CHS);
                    SpawnZoneBuilder.Zone(r, 12, "푸드코트", new Vector3(0f, 0f, 118f), new Vector2(76f, 10f), CHS);
                    SpawnZoneBuilder.Zone(r, 13, "서비스통로", new Vector3(0f, 0f, 141f), new Vector2(4f, 16f), CH);
                    SpawnZoneBuilder.Zone(r, 14, "하역장_남", new Vector3(0f, 0f, 160f), new Vector2(58f, 16f), CHST);
                    SpawnZoneBuilder.Zone(r, 15, "하역장_북", new Vector3(0f, 0f, 175f), new Vector2(58f, 10f), CHT);
                    break;
                default: // 5 항구 (피날레: 호드·탱크는 야적장 통로와 부두에서)
                    SpawnZoneBuilder.Zone(r, 1, "부두도로", new Vector3(0f, 0f, 24f), new Vector2(34f, 28f), CHS);
                    SpawnZoneBuilder.Zone(r, 2, "통로A", new Vector3(-24f, 0f, 74f), new Vector2(5f, 64f), CHST);
                    SpawnZoneBuilder.Zone(r, 3, "통로B", new Vector3(0f, 0f, 74f), new Vector2(5f, 64f), CHST);
                    SpawnZoneBuilder.Zone(r, 4, "통로C", new Vector3(24f, 0f, 74f), new Vector2(5f, 64f), CHST);
                    SpawnZoneBuilder.Zone(r, 5, "동서통로_57", new Vector3(0f, 0f, 57.5f), new Vector2(88f, 4f), CH);
                    SpawnZoneBuilder.Zone(r, 6, "동서통로_75", new Vector3(0f, 0f, 75.5f), new Vector2(88f, 4f), CH);
                    SpawnZoneBuilder.Zone(r, 7, "동서통로_93", new Vector3(0f, 0f, 93.5f), new Vector2(88f, 4f), CH);
                    SpawnZoneBuilder.Zone(r, 8, "부두_남", new Vector3(0f, 0f, 113f), new Vector2(88f, 8f), CHST);
                    SpawnZoneBuilder.Zone(r, 9, "부두_서", new Vector3(-22f, 0f, 135f), new Vector2(40f, 24f), CHST);
                    SpawnZoneBuilder.Zone(r, 10, "부두_동", new Vector3(22f, 0f, 128f), new Vector2(40f, 22f), CHST);
                    break;
            }
        }

        // 오픈 미션: 거점 사이 들판·숲 (출발 지점·인간형 캠프(주유소·통신 기지)는 비우고, 거점 둥지는 따로). 착륙장(-40,108) 둘레는 탱크까지
        // 지형 높이: 빌드 중이면 필드 높이 함수, 이미 만든 씬이면 지형에서
        static Vector3 Ground(float x, float z)
        {
            Terrain t = Object.FindAnyObjectByType<Terrain>();
            if (t == null) return G(x, z);
            var p = new Vector3(x, 0f, z);
            return new Vector3(x, t.SampleHeight(p) + t.transform.position.y, z);
        }

        static void OpenFieldSpawnZones()
        {
            Transform r = SpawnZoneBuilder.Root();
            int i = 1;
            void Z(string label, float x, float z, float w, float d, SpawnZoneKind k) =>
                SpawnZoneBuilder.Zone(r, i++, label, Ground(x, z), new Vector2(w, d), k, height: 16f);
            Z("남서들판", -42f, -102f, 30f, 24f, CHS);
            Z("남동들판", 44f, -110f, 26f, 20f, CHS);
            Z("남서숲", -115f, -112f, 30f, 30f, CHS);
            Z("남동숲", 115f, -112f, 30f, 30f, CHS);
            Z("서쪽둑", -122f, -40f, 26f, 34f, CHS);
            Z("중앙서들판", -45f, -35f, 30f, 30f, CHS);
            Z("중앙남들판", 40f, -40f, 30f, 26f, CHS);
            Z("동쪽숲", 122f, 0f, 26f, 40f, CHS);
            Z("교차로동쪽", 62f, 38f, 28f, 26f, CHS);
            Z("마을동쪽", -45f, 42f, 30f, 30f, CHS);
            Z("북서숲", -112f, 72f, 30f, 30f, CHS);
            Z("착륙장서쪽", -92f, 118f, 30f, 24f, CHST);
            Z("착륙장북쪽", -40f, 134f, 44f, 10f, CHST);
            Z("착륙장동쪽", 0f, 86f, 30f, 30f, CHST);
            Z("북쪽가장자리", 12f, 130f, 30f, 16f, CHS);
            Z("북동숲", 112f, 112f, 30f, 30f, CHS);
            Z("동북들판", 112f, 60f, 30f, 30f, CHS);
        }
    }
}
