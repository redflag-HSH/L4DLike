using System.Collections.Generic;
using UnityEngine;

namespace L4D
{
    // 플레이어가 고른 생존자 외형 (메인 화면 = 전진 기지의 캐릭터 꾸미기). ulong 하나로 묶어 복제한다 — 0 = 슬롯 기본 (봇·꾸미지 않음).
    //   byte0 = 모델 + 1 (0 = 슬롯 모델) · byte1 = 색 + 1 (0 = 슬롯 색) · byte2 = 목소리 + 1 (0 = 슬롯 목소리) · byte3 = 음높이 ×100 (0 = 슬롯 음높이)
    //   byte4~7 = 부품 뒤집기 비트 (Parts 순서 — 그 모델의 기본 상태에서 켜고 끈 것. 모델에 없는 부품 비트는 무시)
    // 모델 목록 = GameDatabase.survivorModels 에서 겹치지 않게 (모든 피어가 같은 DB → 같은 번호)
    public struct SurvivorLook
    {
        public int model;   // -1 = 슬롯 모델
        public int color;   // -1 = 슬롯 색
        public int voice;   // -1 = 슬롯 목소리, 0 낮은 · 1 높은 (SurvivorAudio.VoiceType)
        public int pitch;   // 0 = 슬롯 음높이, 85~120 = ×0.85~1.20
        public uint parts;  // 모델 기본에서 뒤집은 부품

        public const int MinPitch = 85, MaxPitch = 120;

        public static SurvivorLook Default => Unpack(0);
        public bool IsDefault => Pack() == 0;

        public ulong Pack()
        {
            ulong v = (ulong)(byte)Mathf.Clamp(model + 1, 0, 255);
            v |= (ulong)(byte)Mathf.Clamp(color + 1, 0, 255) << 8;
            v |= (ulong)(byte)Mathf.Clamp(voice + 1, 0, 255) << 16;
            v |= (ulong)(byte)(pitch == 0 ? 0 : Mathf.Clamp(pitch, MinPitch, MaxPitch)) << 24;
            v |= (ulong)parts << 32;
            return v;
        }

        public static SurvivorLook Unpack(ulong v) => new SurvivorLook
        {
            model = (int)(v & 0xFF) - 1,
            color = (int)((v >> 8) & 0xFF) - 1,
            voice = (int)((v >> 16) & 0xFF) - 1,
            pitch = (int)((v >> 24) & 0xFF),
            parts = (uint)(v >> 32),
        };

        public bool Flipped(int part) => (parts & (1u << part)) != 0;

        // ---------------- 고를 수 있는 것 ----------------

        public static readonly string[] ColorNames = { "하늘", "청록", "초록", "올리브", "노랑", "주황", "빨강", "분홍", "보라", "남색", "흰색", "회색" };
        public static readonly Color[] Colors =
        {
            new Color(0.25f, 0.55f, 0.85f), new Color(0.2f, 0.62f, 0.62f), new Color(0.3f, 0.6f, 0.3f), new Color(0.5f, 0.55f, 0.25f),
            new Color(0.85f, 0.72f, 0.2f), new Color(0.85f, 0.48f, 0.18f), new Color(0.78f, 0.22f, 0.22f), new Color(0.85f, 0.42f, 0.62f),
            new Color(0.55f, 0.35f, 0.72f), new Color(0.22f, 0.28f, 0.6f), new Color(0.88f, 0.88f, 0.88f), new Color(0.45f, 0.47f, 0.5f),
        };
        public static readonly string[] VoiceNames = { "낮은 목소리", "높은 목소리" };

        // 켜고 끌 수 있는 부품: 표시 이름 + 렌더러(또는 그 조상) 오브젝트 이름. 모델에 있는 것만 메뉴에 보인다.
        // Rastachka 는 Survivor_RastachkaLight 가 이미 빼 둔 부품(헬멧·제트팩·기계 다리·무전기 등) = 빼도 몸이 비지 않는 것
        public struct Part
        {
            public string label;
            public string[] objects;
            public Part(string label, params string[] objects) { this.label = label; this.objects = objects; }
        }

        public static readonly Part[] Parts =
        {
            new Part("헬멧", "SkyframeXAlphaBetaC", "Rastachka_helmet"),
            new Part("바람막이", "WindbreakerVerKa"),
            new Part("길리 슈트", "GhillieVerKa"),
            new Part("위장 베일", "VeilKa"),
            new Part("플레이트 캐리어", "SalientMore_PlateCarrier_f", "BackpanelA", "dopepouch010"),
            new Part("전투 벨트", "DynamicBeltKitA_holster001", "InhBeltA"),
            new Part("장갑", "Magpul_gloves"),
            new Part("모럴 패치", "PatchesMoral"),
            new Part("제트팩", "jetpack", "jetpack_hip"),
            new Part("기계 다리", "mechaleg", "mechaleg.001", "mechaleg.002"),
            new Part("무전기", "antenna", "transceiver", "transceiver.001", "transceiver.002", "transceiver.003"),
            new Part("산소통", "airtank", "tank"),
            new Part("돌격 배낭", "assaultpack"),
            new Part("스카프", "scarf"),
            new Part("깃발 파우치", "flagpouch", "flagpouch (1)"),
        };

        static readonly Dictionary<string, string> ModelLabels = new Dictionary<string, string>
        {
            { "Survivor_ENO_Black", "ENO · 블랙" },
            { "Survivor_ENO_Multicam", "ENO · 멀티캠" },
            { "Survivor_Rastachka", "라스타치카 · 메카" },
            { "Survivor_RastachkaLight", "라스타치카 · 경장" },
        };

        static Dictionary<string, int> _partByName;
        static GameObject[] _models;
        static GameDatabase _modelsDb;

        // 고를 수 있는 모델 (survivorModels 에서 겹치지 않게, 처음 나온 순서)
        public static GameObject[] Models
        {
            get
            {
                GameDatabase db = GameDatabase.I;
                if (_models != null && _modelsDb == db) return _models;
                _modelsDb = db;
                var list = new List<GameObject>();
                if (db != null && db.survivorModels != null)
                    foreach (GameObject m in db.survivorModels)
                        if (m != null && !list.Contains(m)) list.Add(m);
                _models = list.ToArray();
                return _models;
            }
        }

        public static GameObject ModelPrefab(int index)
        {
            GameObject[] m = Models;
            return index >= 0 && index < m.Length ? m[index] : null;
        }

        public static string ModelLabel(int index)
        {
            GameObject p = ModelPrefab(index);
            if (p == null) return "기본";
            return ModelLabels.TryGetValue(p.name, out string label) ? label : p.name;
        }

        // 슬롯 기본 모델의 번호 (꾸미기 화면이 "지금 모델"로 보여 줌)
        public static int ModelIndexOf(GameObject prefab) => System.Array.IndexOf(Models, prefab);

        // 이 렌더러가 속한 부품 (렌더러 오브젝트부터 루트 아래까지 올라가며 가장 가까운 이름) — 없으면 -1
        public static int PartOf(Transform t, Transform root)
        {
            if (_partByName == null)
            {
                _partByName = new Dictionary<string, int>();
                for (int i = 0; i < Parts.Length; i++)
                    foreach (string o in Parts[i].objects) _partByName[o] = i;
            }
            for (; t != null && t != root; t = t.parent)
                if (_partByName.TryGetValue(t.name, out int part)) return part;
            return -1;
        }

        // 루트 아래에서 실제로 켜져 있는가 (프리팹 에셋은 activeInHierarchy 가 맞지 않아 직접 올라간다)
        public static bool ActiveUnder(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent)
                if (!t.gameObject.activeSelf) return false;
            return true;
        }

        // 모델에 있는 부품과 기본 상태 (꾸미기 화면 목록)
        public static List<(int part, bool on)> PartsIn(GameObject prefab)
        {
            var on = new Dictionary<int, bool>();
            if (prefab != null)
                foreach (Renderer r in prefab.GetComponentsInChildren<Renderer>(true))
                {
                    int part = PartOf(r.transform, prefab.transform);
                    if (part < 0) continue;
                    bool visible = r.enabled && ActiveUnder(r.transform, prefab.transform);
                    on[part] = on.TryGetValue(part, out bool v) ? v || visible : visible;
                }
            var list = new List<(int, bool)>();
            for (int i = 0; i < Parts.Length; i++)
                if (on.TryGetValue(i, out bool v)) list.Add((i, v));
            return list;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _models = null;
            _modelsDb = null;
        }
    }
}
