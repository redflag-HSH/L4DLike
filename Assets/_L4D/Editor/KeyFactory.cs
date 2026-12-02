using UnityEditor;
using UnityEngine;
using UnityEngine.AI;

namespace L4D.EditorTools
{
    // 열쇠 기믹 (2026-12-01): 열쇠 색 머티리얼(DB, 발광) + 레벨에 열쇠 줍기 놓기 + 문을 열쇠로 잠그기(자물쇠 판) + 잠긴 작은 방.
    // 씬 빌드(L4DSceneBuilder.BeginScene)가 매번 BuildAll — 값은 KeyCatalog 코드가 원본
    public static class KeyFactory
    {
        public static void BuildAll(GameDatabase db)
        {
            var mats = new Material[KeyCatalog.Count];
            for (byte k = 1; k < KeyCatalog.Count; k++) mats[k] = KeyMat(k);
            db.keyMaterials = mats;
            EditorUtility.SetDirty(db);
        }

        static Material KeyMat(byte k)
        {
            Color c = KeyCatalog.Tint(k);
            return L4DBuildUtil.Mat("Key_" + k, c, 0.55f, 0.1f, c * 1.4f);
        }

        // 열쇠 줍기 (in-scene NetworkObject 는 SaveScene 의 PrepareScene 이 붙인다). pos = 놓일 바닥·테이블 윗면
        public static KeyPickup PlaceKey(Transform parent, byte key, Vector3 pos, float yaw = 0f)
        {
            var go = new GameObject($"Key_{KeyCatalog.Name(key)}") { layer = Layers.Interactable };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.12f, 0f);
            col.size = new Vector3(0.55f, 0.3f, 0.55f);
            var k = go.AddComponent<KeyPickup>();
            k.key = key;
            k.prompt = KeyCatalog.Name(key);
            return k;
        }

        // 문을 열쇠로 잠근다 + 문짝 손잡이 자리에 열쇠 색 자물쇠 판 (문짝을 뚫고 양면에 보임, 콜라이더 없음 — 풀리면 숨김)
        public static void LockDoor(SaferoomDoor door, byte key, float doorWidth, bool consume = true)
        {
            if (door == null || door.leaf == null) return;
            door.requiredKey = key;
            door.consumeKey = consume;
            float x = Mathf.Sign(doorWidth) * (Mathf.Abs(doorWidth) - 0.16f);
            GameObject plate = L4DBuildUtil.Part(door.leaf, PrimitiveType.Cube, "KeyLock", new Vector3(x, 1.05f, 0f),
                KeyCatalog.IsCard(key) ? new Vector3(0.11f, 0.17f, 0.2f) : new Vector3(0.12f, 0.22f, 0.18f), KeyMat(key));
            plate.isStatic = false;
            door.lockVisual = plate;
        }

        // 방의 문이 나는 벽 (바깥 = 그 방향)
        public enum Side { North, South, East, West }

        // 잠긴 작은 방 (벽·천장·바닥·조명 + 열쇠로 잠긴 문). 벽은 level 아래(NavMesh 베이크), 문짝은 dyn 아래(베이크 제외, carving 장애물은 꺼진 채 저장 — SaferoomDoor.Awake 가 켠다).
        // 축 정렬. 문 = side 벽의 가운데 doorCenter(그 벽을 따라가는 좌표)·폭 doorWidth. 바깥으로 열림 (inward = 안으로 — 좁은 통로 쪽 문)
        public static SaferoomDoor LockedRoom(Transform level, Transform dyn, string name, float x0, float z0, float x1, float z1,
            Side side, float doorCenter, float doorWidth, byte key, Material floor, Material wall, Material doorMat, float y = 0f, bool consume = true,
            bool inward = false, float height = 3.2f, bool light = true)
        {
            const float t = 0.3f, doorH = 2.4f;
            float h = height;
            Transform room = new GameObject(name).transform;
            room.SetParent(level, false);
            L4DBuildUtil.Box(room, "Floor", new Vector3((x0 + x1) * 0.5f, y + 0.01f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, 0.02f, z1 - z0), floor);
            Block(room, "Ceiling", x0 - t, z0 - t, x1 + t, z1 + t, y + h, y + h + 0.25f, wall);
            float d0 = doorCenter - doorWidth * 0.5f, d1 = doorCenter + doorWidth * 0.5f;
            // 벽 넷 (문 벽은 문 양옆 + 문 위)
            void Wall(Side s2, string wname)
            {
                bool ns = s2 == Side.North || s2 == Side.South;
                float a0 = ns ? (s2 == Side.North ? z1 : z0 - t) : (s2 == Side.East ? x1 : x0 - t);
                float a1 = a0 + t;
                if (s2 != side)
                {
                    if (ns) Block(room, wname, x0 - t, a0, x1 + t, a1, y, y + h, wall);
                    else Block(room, wname, a0, z0 - t, a1, z1 + t, y, y + h, wall);
                    return;
                }
                if (ns)
                {
                    Block(room, wname + "L", x0 - t, a0, d0, a1, y, y + h, wall);
                    Block(room, wname + "R", d1, a0, x1 + t, a1, y, y + h, wall);
                    Block(room, "Lintel", d0, a0, d1, a1, y + doorH, y + h, wall);
                }
                else
                {
                    Block(room, wname + "L", a0, z0 - t, a1, d0, y, y + h, wall);
                    Block(room, wname + "R", a0, d1, a1, z1 + t, y, y + h, wall);
                    Block(room, "Lintel", a0, d0, a1, d1, y + doorH, y + h, wall);
                }
            }
            Wall(Side.North, "WallN");
            Wall(Side.South, "WallS");
            Wall(Side.East, "WallE");
            Wall(Side.West, "WallW");

            if (light)
            {
                var lightGo = new GameObject("RoomLight");
                lightGo.transform.SetParent(room, false);
                lightGo.transform.localPosition = new Vector3((x0 + x1) * 0.5f, y + h - 0.4f, (z0 + z1) * 0.5f);
                Light l = lightGo.AddComponent<Light>();
                l.type = LightType.Point;
                l.color = new Color(1f, 0.86f, 0.62f);
                l.range = 8f;
                l.intensity = 2.2f;
                l.shadows = LightShadows.Soft;
            }

            // 문 자리 = 문 벽의 가운데 면, 문의 바깥(로컬 +z) = side 방향
            Vector3 c; float yaw;
            switch (side)
            {
                case Side.North: c = new Vector3(doorCenter, y, z1 + t * 0.5f); yaw = 0f; break;
                case Side.South: c = new Vector3(doorCenter, y, z0 - t * 0.5f); yaw = 180f; break;
                case Side.East: c = new Vector3(x1 + t * 0.5f, y, doorCenter); yaw = 90f; break;
                default: c = new Vector3(x0 - t * 0.5f, y, doorCenter); yaw = -90f; break;
            }
            return Door(dyn, $"{name}_Door", c, yaw, doorWidth, doorH, doorMat, key, consume, inward);
        }

        // 옛 형식 (문이 북/남 벽, x 범위로)
        public static SaferoomDoor LockedRoom(Transform level, Transform dyn, string name, float x0, float z0, float x1, float z1,
            bool doorOnNorth, float doorX0, float doorX1, byte key, Material floor, Material wall, Material doorMat, float y = 0f, bool consume = true) =>
            LockedRoom(level, dyn, name, x0, z0, x1, z1, doorOnNorth ? Side.North : Side.South, (doorX0 + doorX1) * 0.5f, doorX1 - doorX0, key, floor, wall, doorMat, y, consume);

        // 출입구에 문 하나 (이미 있는 집·방의 문 자리에도). center = 문 아래 가운데(벽 두께의 가운데), yaw = 문의 바깥(로컬 +z) 방향.
        // 구조: 문 루트(상호작용 트리거 + SaferoomDoor, yaw) / 틀(yaw) → 경첩(로컬 -폭/2, SaferoomDoor 가 이 회전을 바꾼다) → 문짝.
        // key = 0 이면 그냥 문. 바깥으로 열림 (inward = 안으로)
        public static SaferoomDoor Door(Transform dyn, string name, Vector3 center, float yaw, float width, float height, Material doorMat, byte key,
            bool consume = true, bool inward = false)
        {
            Quaternion rot = Quaternion.Euler(0f, yaw, 0f);
            var root = new GameObject(name) { layer = Layers.Interactable };
            root.transform.SetParent(dyn, false);
            root.transform.SetLocalPositionAndRotation(center, rot);
            var trigger = root.AddComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.center = new Vector3(0f, height * 0.5f, 0f);
            trigger.size = new Vector3(width + 0.6f, height, 2.4f);

            var frame = new GameObject(name + "_Frame").transform;
            frame.SetParent(dyn, false);
            frame.SetLocalPositionAndRotation(center, rot);
            var hinge = new GameObject("Hinge").transform;
            hinge.SetParent(frame, false);
            hinge.localPosition = new Vector3(-width * 0.5f, 0f, 0f);
            GameObject leafMesh = L4DBuildUtil.Box(hinge, "Leaf", new Vector3(width * 0.5f, height * 0.5f, 0f), new Vector3(width, height, 0.12f), doorMat);
            leafMesh.isStatic = false;
            var obstacle = leafMesh.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one;
            obstacle.carving = true;
            obstacle.carveOnlyStationary = false;
            obstacle.enabled = false;

            var door = root.AddComponent<SaferoomDoor>();
            door.leaf = hinge;
            door.openAngle = inward ? 100f : -100f; // 음수 = 로컬 +z(바깥) 쪽으로
            door.startOpen = false;
            if (KeyCatalog.Valid(key)) LockDoor(door, key, width, consume);
            return door;
        }

        static void Block(Transform parent, string name, float x0, float z0, float x1, float z1, float y0, float y1, Material m) =>
            L4DBuildUtil.Box(parent, name, new Vector3((x0 + x1) * 0.5f, (y0 + y1) * 0.5f, (z0 + z1) * 0.5f), new Vector3(x1 - x0, y1 - y0, z1 - z0), m);
    }
}
