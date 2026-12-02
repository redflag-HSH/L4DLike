using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 락픽 기믹 (2026-12-01): 락픽 줍기 · 잠긴 사물함 · 잠긴 보급 상자를 레벨에 놓는다 (in-scene NetworkObject 는 SaveScene 의 PrepareScene 이 붙인다).
    //   몸통 판(콜라이더)은 level 아래(NavMesh 베이크), 문짝·뚜껑·자물쇠·트리거는 dyn 아래. 속은 비어 있어 열리면 안에서 보급품이 나온다
    public static class LockpickFactory
    {
        static Material Steel => Mat("Lockpick_Steel", new Color(0.78f, 0.8f, 0.84f), 0.75f, 0.85f);
        static Material Cloth => Mat("Lockpick_Roll", new Color(0.24f, 0.17f, 0.12f), 0.2f);
        static Material LockerPaint => Mat("Locker_Paint", new Color(0.32f, 0.4f, 0.44f), 0.35f, 0.45f);
        static Material LockerDark => Mat("Locker_Dark", new Color(0.12f, 0.13f, 0.14f), 0.3f, 0.4f);
        static Material BoxPaint => Mat("SupplyBox_Paint", new Color(0.27f, 0.33f, 0.2f), 0.25f, 0.1f);
        static Material BoxTrim => Mat("SupplyBox_Trim", new Color(0.16f, 0.17f, 0.15f), 0.3f, 0.5f);
        static Material LockBrass => Mat("Lockpick_Lock", new Color(0.78f, 0.62f, 0.3f), 0.7f, 0.8f, new Color(0.25f, 0.18f, 0.05f));

        // 락픽 줍기: 바닥·테이블 윗면 pos 에 작은 도구 말이 (천 + 은색 픽·텐션 도구). amount 개씩 uses 번 (-1 = 무한)
        public static LockpickPickup PlaceLockpicks(Transform parent, Vector3 pos, float yaw = 0f, int amount = 2, int uses = 1)
        {
            var go = new GameObject("Lockpicks") { layer = Layers.Interactable };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.08f, 0f);
            col.size = new Vector3(0.45f, 0.25f, 0.35f);
            var lp = go.AddComponent<LockpickPickup>();
            lp.amount = amount;
            lp.uses = uses;
            lp.prompt = "락픽";
            // 모양 (실물보다 크게 — 테이블에서 보이게)
            Part(go.transform, PrimitiveType.Cube, "Roll", new Vector3(0f, 0.018f, 0f), new Vector3(0.26f, 0.035f, 0.15f), Cloth);
            Part(go.transform, PrimitiveType.Cube, "Pick_A", new Vector3(0.01f, 0.042f, -0.035f), new Vector3(0.2f, 0.008f, 0.012f), Steel, Quaternion.Euler(0f, 6f, 0f));
            Part(go.transform, PrimitiveType.Cube, "Pick_B", new Vector3(0.0f, 0.042f, 0.0f), new Vector3(0.21f, 0.008f, 0.012f), Steel, Quaternion.Euler(0f, -4f, 0f));
            Part(go.transform, PrimitiveType.Cube, "Wrench_Long", new Vector3(0.02f, 0.042f, 0.04f), new Vector3(0.14f, 0.008f, 0.014f), Steel);
            Part(go.transform, PrimitiveType.Cube, "Wrench_Short", new Vector3(-0.054f, 0.042f, 0.055f), new Vector3(0.014f, 0.008f, 0.04f), Steel);
            return lp;
        }

        // 잠긴 사물함 (폭 0.6 · 높이 1.85 · 깊이 0.55, 문 = 로컬 +z, 왼쪽 경첩). pos = 바닥 가운데. 보급품은 선반·바닥에서 나온다
        public static LockedContainer Locker(Transform level, Transform dyn, string name, Vector3 pos, float yaw, params LockedContainer.Loot[] loot)
        {
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            var body = new GameObject(name + "_Body").transform;
            body.SetParent(level, false);
            body.localPosition = pos;
            body.localRotation = rot;
            Box(body, "LockerBack", new Vector3(0f, 0.925f, -0.26f), new Vector3(0.6f, 1.85f, 0.03f), LockerPaint);
            Box(body, "LockerSideL", new Vector3(-0.285f, 0.925f, 0f), new Vector3(0.03f, 1.85f, 0.55f), LockerPaint);
            Box(body, "LockerSideR", new Vector3(0.285f, 0.925f, 0f), new Vector3(0.03f, 1.85f, 0.55f), LockerPaint);
            Box(body, "LockerTop", new Vector3(0f, 1.835f, 0f), new Vector3(0.6f, 0.03f, 0.55f), LockerPaint);
            Box(body, "LockerBase", new Vector3(0f, 0.07f, 0f), new Vector3(0.6f, 0.14f, 0.55f), LockerDark);
            Box(body, "LockerRack", new Vector3(0f, 1.0f, -0.02f), new Vector3(0.54f, 0.02f, 0.48f), LockerDark);

            LockedContainer c = Root(dyn, name, pos, rot, new Vector3(0f, 1.0f, 0.33f), new Vector3(0.62f, 1.6f, 0.22f));
            c.tier = LockTier.Locker;
            c.displayName = "사물함";
            // 문짝: 왼쪽 앞 모서리 경첩, 바깥으로 열림
            Transform hinge = Empty(c.transform, "Hinge", new Vector3(-0.3f, 0f, 0.278f));
            Part(hinge, PrimitiveType.Cube, "LockerDoor", new Vector3(0.3f, 0.95f, 0f), new Vector3(0.6f, 1.75f, 0.025f), LockerPaint);
            for (int i = 0; i < 4; i++)
                Part(hinge, PrimitiveType.Cube, "Vent" + i, new Vector3(0.3f, 1.6f - i * 0.05f, 0.014f), new Vector3(0.34f, 0.012f, 0.006f), LockerDark);
            Part(hinge, PrimitiveType.Cube, "Handle", new Vector3(0.52f, 1.05f, 0.03f), new Vector3(0.03f, 0.16f, 0.03f), LockerDark);
            c.lid = hinge;
            c.openEuler = new Vector3(0f, -115f, 0f);
            c.lockVisual = Part(hinge, PrimitiveType.Cube, "Lock", new Vector3(0.52f, 0.92f, 0.03f), new Vector3(0.05f, 0.07f, 0.03f), LockBrass);
            c.lockVisual.isStatic = false;
            c.lockPoint = Empty(c.transform, "LockPoint", new Vector3(0.22f, 0.92f, 0.3f));
            c.lootSpots = new[]
            {
                Spot(c.transform, new Vector3(-0.12f, 1.02f, -0.05f), 0f),
                Spot(c.transform, new Vector3(0.12f, 1.02f, -0.05f), 0f),
                Spot(c.transform, new Vector3(-0.1f, 0.15f, -0.02f), 0f),
                Spot(c.transform, new Vector3(0.12f, 0.15f, -0.02f), 0f),
            };
            c.loot = loot;
            return c;
        }

        // 잠긴 보급 상자 (폭 1.1 · 높이 0.58 · 깊이 0.62, 앞 = 로컬 +z, 뚜껑 = 뒤쪽 경첩). pos = 바닥 가운데. 무기는 상자 안에 가로로 눕는다
        public static LockedContainer SupplyBox(Transform level, Transform dyn, string name, Vector3 pos, float yaw, params LockedContainer.Loot[] loot)
        {
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            var body = new GameObject(name + "_Body").transform;
            body.SetParent(level, false);
            body.localPosition = pos;
            body.localRotation = rot;
            Box(body, "SupplyBoxFloor", new Vector3(0f, 0.04f, 0f), new Vector3(1.1f, 0.08f, 0.62f), BoxTrim);
            Box(body, "SupplyBoxFront", new Vector3(0f, 0.31f, 0.295f), new Vector3(1.1f, 0.46f, 0.03f), BoxPaint);
            Box(body, "SupplyBoxBack", new Vector3(0f, 0.31f, -0.295f), new Vector3(1.1f, 0.46f, 0.03f), BoxPaint);
            Box(body, "SupplyBoxSideL", new Vector3(-0.535f, 0.31f, 0f), new Vector3(0.03f, 0.46f, 0.62f), BoxPaint);
            Box(body, "SupplyBoxSideR", new Vector3(0.535f, 0.31f, 0f), new Vector3(0.03f, 0.46f, 0.62f), BoxPaint);
            // 손잡이·띠 장식
            Part(body, PrimitiveType.Cube, "StrapL", new Vector3(-0.3f, 0.31f, 0.312f), new Vector3(0.05f, 0.46f, 0.008f), BoxTrim);
            Part(body, PrimitiveType.Cube, "StrapR", new Vector3(0.3f, 0.31f, 0.312f), new Vector3(0.05f, 0.46f, 0.008f), BoxTrim);
            Part(body, PrimitiveType.Cube, "GripL", new Vector3(-0.56f, 0.38f, 0f), new Vector3(0.03f, 0.04f, 0.2f), BoxTrim);
            Part(body, PrimitiveType.Cube, "GripR", new Vector3(0.56f, 0.38f, 0f), new Vector3(0.03f, 0.04f, 0.2f), BoxTrim);

            LockedContainer c = Root(dyn, name, pos, rot, new Vector3(0f, 0.4f, 0.38f), new Vector3(1.1f, 0.7f, 0.25f));
            c.tier = LockTier.Crate;
            c.displayName = "보급 상자";
            // 뚜껑: 뒤쪽 위 모서리 경첩, 앞이 들린다
            Transform hinge = Empty(c.transform, "Hinge", new Vector3(0f, 0.555f, -0.31f));
            Part(hinge, PrimitiveType.Cube, "SupplyBoxLid", new Vector3(0f, 0.015f, 0.31f), new Vector3(1.12f, 0.035f, 0.64f), BoxPaint);
            Part(hinge, PrimitiveType.Cube, "LidStrap", new Vector3(0f, 0.035f, 0.31f), new Vector3(1.12f, 0.006f, 0.06f), BoxTrim);
            Part(hinge, PrimitiveType.Cube, "Hasp", new Vector3(0f, -0.04f, 0.625f), new Vector3(0.08f, 0.1f, 0.015f), BoxTrim);
            c.lid = hinge;
            c.openEuler = new Vector3(-105f, 0f, 0f);
            GameObject lk = Part(c.transform, PrimitiveType.Cube, "Lock", new Vector3(0f, 0.44f, 0.33f), new Vector3(0.07f, 0.08f, 0.04f), LockBrass);
            lk.isStatic = false;
            c.lockVisual = lk;
            c.lockPoint = Empty(c.transform, "LockPoint", new Vector3(0f, 0.44f, 0.34f));
            c.lootSpots = new[]
            {
                Spot(c.transform, new Vector3(0f, 0.1f, 0.05f), 90f),
                Spot(c.transform, new Vector3(-0.32f, 0.1f, -0.12f), 0f),
                Spot(c.transform, new Vector3(0.32f, 0.1f, -0.12f), 0f),
                Spot(c.transform, new Vector3(0f, 0.1f, -0.15f), 0f),
            };
            c.loot = loot;
            return c;
        }

        static LockedContainer Root(Transform dyn, string name, Vector3 pos, Quaternion rot, Vector3 triggerCenter, Vector3 triggerSize)
        {
            var go = new GameObject(name) { layer = Layers.Interactable };
            go.transform.SetParent(dyn, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = triggerCenter;
            col.size = triggerSize;
            var c = go.AddComponent<LockedContainer>();
            c.prompt = name;
            return c;
        }

        static Transform Spot(Transform parent, Vector3 p, float yaw)
        {
            Transform t = Empty(parent, "LootSpot", p);
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            return t;
        }

        // 보급품 줄 만들기
        public static LockedContainer.Loot Item(byte code) => new LockedContainer.Loot { kind = LockedContainer.LootKind.Item, item = code, count = 1 };
        public static LockedContainer.Loot Item(ItemType t, ThrowableType th = ThrowableType.Frag) => Item(ItemCatalog.Code(t, th));
        public static LockedContainer.Loot Weapon(WeaponData w) => new LockedContainer.Loot { kind = LockedContainer.LootKind.Weapon, weapon = w, count = 1 };
        public static LockedContainer.Loot Picks(int n) => new LockedContainer.Loot { kind = LockedContainer.LootKind.Lockpicks, count = n };
    }
}
