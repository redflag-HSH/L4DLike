using System;
using UnityEditor;
using UnityEngine;

namespace L4D.EditorTools
{
    // 인벤토리 장비 데이터 (Generated/Data/Gear/*.asset) + DB 등록 + 레벨에 놓는 줍기.
    //  방탄복 4 (방어막 ↔ 여분 탄창을 맞바꾼 네 단계) / 가방 4 (의료품·탄약·다목적 + 무기 — 배열 끝) / 벨트 2 (권총 벨트, 탄입대 벨트)
    //  값은 처음 만들 때만 넣는다 (인스펙터 튜닝 보존). 메뉴 Reset Gear Stats = 코드 값으로 덮어씀. 네트워크 번호 = 아래 배열 순서
    public static class GearFactory
    {
        const string Dir = L4DBuildUtil.DataDir + "/Gear";

        [MenuItem("L4DLike/Build Gear (인벤토리 장비)")]
        public static void BuildMenu() => Run(false);

        [MenuItem("L4DLike/Reset Gear Stats (장비 값 기본값으로)")]
        public static void ResetMenu()
        {
            if (EditorUtility.DisplayDialog("장비", "모든 장비 값을 코드 기본값으로 덮어씁니다.", "덮어쓰기", "취소")) Run(true);
        }

        // invoke L4D.EditorTools.GearFactory.RunNow [reset]
        public static string RunNow(string arg) => Run(arg == "reset");

        static string Run(bool reset)
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(L4DBuildUtil.Root + "/Resources/L4DDatabase.asset");
            if (db == null) return "no database";
            BuildAll(db, reset);
            AssetDatabase.SaveAssets();
            return $"gear {db.gear.Length}개: " + string.Join(", ", Array.ConvertAll(db.gear, g => g != null ? $"{g.name}({g.Summary})" : "null"));
        }

        public static void BuildAll(GameDatabase db, bool reset)
        {
            L4DBuildUtil.EnsureFolder(Dir);
            db.gearMaterial = L4DBuildUtil.Mat("Gear_Base", Color.white, 0.25f);
            // 2026-12-01 가방 인벤토리: 자리만 있던 배낭 3개를 가방 3종으로 (GUID 를 유지한 이름 변경 — 씬에 놓인 줍기 자리·네트워크 번호가 그대로)
            RenameOld("Backpack_Small", "Backpack_Medical");
            RenameOld("Backpack_Tactical", "Backpack_Ammo");
            RenameOld("Backpack_Large", "Backpack_General");
            db.gear = new[]
            {
                Armor("Armor_AmmoRig", reset, "탄띠 조끼", "방탄판 없이 탄창 주머니만 잔뜩 단 조끼. 방어막은 얇지만 여분 탄을 가장 많이 든다.", 15f, 4, new Color(0.36f, 0.38f, 0.22f)),
                Armor("Armor_Light", reset, "경량 방탄조끼", "가벼운 소프트 아머. 방어막과 탄창 주머니가 적당하다.", 35f, 2, new Color(0.55f, 0.48f, 0.34f)),
                Armor("Armor_Plate", reset, "플레이트 캐리어", "앞뒤로 방탄판을 넣은 캐리어. 주머니는 하나뿐.", 60f, 1, new Color(0.25f, 0.29f, 0.24f)),
                Armor("Armor_Heavy", reset, "중장갑 방탄복", "두꺼운 판을 겹친 방탄복. 방어막이 가장 두껍지만 여분 탄을 넣을 곳이 없다.", 90f, 0, new Color(0.13f, 0.13f, 0.14f)),
                Backpack("Backpack_Medical", reset, "의료품 가방", "흰 십자를 단 의무병 가방. 구급상자·진통제만 넣지만 많이 들어간다.", BagKind.Medical, 5f, new Color(0.78f, 0.76f, 0.72f)),
                Backpack("Backpack_Ammo", reset, "탄약 가방", "칸막이를 댄 탄약 가방. 투척물만 넣는다 (특수탄약·탄약 보급은 추후).", BagKind.Ammo, 5f, new Color(0.33f, 0.36f, 0.25f)),
                Backpack("Backpack_General", reset, "다목적 가방", "평범한 배낭. 무엇이든 넣지만 가장 적게 들어간다.", BagKind.General, 4f, new Color(0.3f, 0.36f, 0.46f)),
                Belt("Belt_Sidearm", reset, "권총 벨트", "권총집을 단 벨트. 다운되거나 스모커에게 끌려가는 동안에도 권총을 쏠 수 있다 (벨트가 없으면 총을 못 쓴다).",
                    BeltAbility.DownedPistol, new Color(0.36f, 0.22f, 0.12f)),
                Belt("Belt_Ammo", reset, "탄입대 벨트", "빈 탄창 회수 주머니를 단 벨트. 재장전할 때 탄창에 남은 탄을 버리지 않는다 (벨트가 없으면 탄창째 버린다).",
                    BeltAbility.AmmoRetention, new Color(0.46f, 0.42f, 0.3f)),
                // 2026-12-01: 네트워크 번호가 밀리지 않게 끝에 덧붙인다
                Backpack("Backpack_Weapon", reset, "무기 가방", "주무기를 한 자루 더 넣는 긴 총 가방. 나머지 칸은 탄약 가방처럼 투척물만.",
                    BagKind.Weapon, 3f, new Color(0.2f, 0.21f, 0.19f)),
            };
            EditorUtility.SetDirty(db);
        }

        static GearData Armor(string id, bool reset, string name, string desc, float shield, int mags, Color color) =>
            Gear(id, reset, g =>
            {
                g.slot = GearSlot.Armor; g.displayName = name; g.description = desc; g.color = color;
                g.shield = shield; g.extraMagazines = mags;
            });

        // 가방: 용량이 0 인 옛 배낭 에셋(효과 없던 자리)은 reset 이 아니어도 값을 넣는다
        static GearData Backpack(string id, bool reset, string name, string desc, BagKind kind, float capacity, Color color)
        {
            void Preset(GearData g)
            {
                g.slot = GearSlot.Backpack; g.displayName = name; g.description = desc; g.color = color;
                g.bagKind = kind; g.capacity = capacity;
            }
            GearData d = Gear(id, reset, Preset);
            if (d != null && d.capacity <= 0f)
            {
                Preset(d);
                EditorUtility.SetDirty(d);
            }
            return d;
        }

        static void RenameOld(string oldId, string newId)
        {
            string oldPath = $"{Dir}/{oldId}.asset", newPath = $"{Dir}/{newId}.asset";
            if (AssetDatabase.LoadAssetAtPath<GearData>(oldPath) == null || AssetDatabase.LoadAssetAtPath<GearData>(newPath) != null) return;
            string err = AssetDatabase.RenameAsset(oldPath, newId);
            if (!string.IsNullOrEmpty(err)) Debug.LogError($"[L4D] {oldId} → {newId} 이름 바꾸기 실패: {err}");
        }

        static GearData Belt(string id, bool reset, string name, string desc, BeltAbility ability, Color color) =>
            Gear(id, reset, g =>
            {
                g.slot = GearSlot.Belt; g.displayName = name; g.description = desc; g.color = color; g.ability = ability;
            });

        static GearData Gear(string id, bool reset, Action<GearData> preset)
        {
            string path = $"{Dir}/{id}.asset";
            var g = AssetDatabase.LoadAssetAtPath<GearData>(path);
            bool created = g == null;
            if (created)
            {
                g = ScriptableObject.CreateInstance<GearData>();
                AssetDatabase.CreateAsset(g, path);
            }
            if (created || reset) preset(g);
            EditorUtility.SetDirty(g);
            return g;
        }

        // 레벨에 장비 줍기를 놓는다 (in-scene NetworkObject 는 SaveScene 의 PrepareScene 이 붙인다)
        public static GearPickup Place(Transform parent, GearData g, Vector3 pos, float yaw = 0f)
        {
            if (g == null) return null;
            var go = new GameObject($"Gear_{g.name}") { layer = Layers.Interactable };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.15f, 0f);
            col.size = g.HoldsWeapon ? new Vector3(0.4f, 0.3f, 0.95f) : new Vector3(0.6f, 0.4f, 0.6f); // 무기 가방 = 긴 총 가방 (로컬 z)
            var p = go.AddComponent<GearPickup>();
            p.gear = g;
            p.prompt = g.displayName;
            return p;
        }

        public static GearData Find(GameDatabase db, string id) => db != null ? db.FindGear(id) : null;
    }
}
