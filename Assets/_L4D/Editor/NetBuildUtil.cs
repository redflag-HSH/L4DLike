using System.Collections.Generic;
using System.Reflection;
using Unity.Netcode;
using Unity.Netcode.Components;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 네트워크 빌드 도구:
    //   - 네트워크 프리팹(생존자/떨군 무기/탱크 바위)과 NetworkManager 프리팹 생성 → GameDatabase 에 등록
    //   - 씬의 NetworkBehaviour 에 NetworkObject 를 붙이고(in-scene placed), GlobalObjectIdHash 를 생성해 저장
    //     (코드로 만든 새 씬은 저장 전엔 GlobalObjectId 가 없어 해시가 0 → 저장 후 NetworkObject.OnValidate 를 다시 돌린다)
    public static class NetBuildUtil
    {
        const string NetDir = PrefabDir + "/Net";

        public static NetworkObject AddNetworkObject(GameObject go, bool dontDestroyWithOwner = false)
        {
            var no = go.GetComponent<NetworkObject>();
            if (no == null) no = go.AddComponent<NetworkObject>();
            no.DontDestroyWithOwner = dontDestroyWithOwner;
            return no;
        }

        // 위치 xyz + 회전(y 만 또는 전체), 스케일 동기화 안 함
        public static NetworkTransform AddNetworkTransform(GameObject go, bool ownerAuthority, bool fullRotation)
        {
            var nt = go.GetComponent<NetworkTransform>();
            if (nt == null) nt = go.AddComponent<NetworkTransform>();
            nt.AuthorityMode = ownerAuthority ? NetworkTransform.AuthorityModes.Owner : NetworkTransform.AuthorityModes.Server;
            nt.SyncPositionX = nt.SyncPositionY = nt.SyncPositionZ = true;
            nt.SyncRotAngleY = true;
            nt.SyncRotAngleX = nt.SyncRotAngleZ = fullRotation;
            nt.SyncScaleX = nt.SyncScaleY = nt.SyncScaleZ = false;
            nt.Interpolate = true;
            nt.InLocalSpace = false;
            return nt;
        }

        // ---------------- GlobalObjectIdHash ----------------

        static readonly MethodInfo OnValidateMethod = typeof(NetworkObject).GetMethod("OnValidate", BindingFlags.Instance | BindingFlags.NonPublic);

        static readonly PropertyInfo HashProperty = typeof(NetworkObject).GetProperty("GlobalObjectIdHash", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        static readonly FieldInfo HashField = typeof(NetworkObject).GetField("GlobalObjectIdHash", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

        static void Validate(NetworkObject no) => OnValidateMethod?.Invoke(no, null);

        public static uint HashOf(NetworkObject no)
        {
            object v = HashProperty != null ? HashProperty.GetValue(no) : HashField?.GetValue(no);
            return v is uint u ? u : 0u;
        }

        // 저장된 프리팹 에셋의 해시 생성
        public static void FixPrefabHash(GameObject prefabAsset)
        {
            if (prefabAsset == null) return;
            foreach (NetworkObject no in prefabAsset.GetComponentsInChildren<NetworkObject>(true))
            {
                Validate(no);
                EditorUtility.SetDirty(no);
            }
        }

        // 씬: 모든 NetworkBehaviour 가 NetworkObject 아래에 있게 하고 (씬에 배치된 네트워크 오브젝트), 저장 후 해시를 생성해 다시 저장
        public static void PrepareScene()
        {
            foreach (NetworkBehaviour nb in Object.FindObjectsByType<NetworkBehaviour>(FindObjectsInactive.Include))
            {
                if (nb.GetComponentInParent<NetworkObject>(true) != null) continue;
                AddNetworkObject(nb.gameObject);
            }
        }

        public static void FixSceneHashes(Scene scene, string path)
        {
            var hashes = new HashSet<uint>();
            int zero = 0, dup = 0, count = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            foreach (NetworkObject no in root.GetComponentsInChildren<NetworkObject>(true))
            {
                Validate(no);
                EditorUtility.SetDirty(no);
                count++;
                uint h = HashOf(no);
                if (h == 0) zero++;
                else if (!hashes.Add(h)) dup++;
            }
            EditorSceneManager.MarkSceneDirty(scene);
            EditorSceneManager.SaveScene(scene, path);
            if (zero > 0 || dup > 0) Debug.LogError($"[L4D] {scene.name}: NetworkObject hash 문제 zero={zero} dup={dup} / {count}");
            else Debug.Log($"[L4D] {scene.name}: in-scene NetworkObject {count}개 해시 OK");
        }

        // ---------------- Prefabs ----------------

        public static void BuildAll(GameDatabase db)
        {
            EnsureFolder(NetDir);
            ThrowableFactory.BuildAll(db); // 투척물 투사체 + 연막·불꽃 머티리얼 (생존자 손 모델이 같은 머티리얼을 쓴다)
            db.survivor = SurvivorFactory.BuildPrefab(db);
            db.droppedWeapon = BuildDroppedWeapon();
            db.droppedItem = BuildDroppedItem();
            var list = new System.Collections.Generic.List<GameObject> { db.survivor, db.commonInfected, db.hunter, db.boomer, db.smoker, db.tank, db.tankRock, db.droppedWeapon, db.throwable, db.droppedItem };
            foreach (GameObject h in db.humanHostile) if (h != null) list.Add(h);
            foreach (GameObject h in db.humanNeutral) if (h != null) list.Add(h);
            db.networkPrefabs = list.ToArray();
            foreach (GameObject p in db.networkPrefabs) FixPrefabHash(p);
            db.networkManager = BuildNetworkManager();
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
        }

        static GameObject BuildDroppedWeapon()
        {
            var go = new GameObject("DroppedWeapon") { layer = Layers.Interactable };
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.size = new Vector3(0.9f, 0.4f, 0.9f);
            var pickup = go.AddComponent<WeaponPickup>();
            pickup.count = 1;
            AddNetworkObject(go);
            return Save(go, "DroppedWeapon");
        }

        // 떨군 소지품 아이템: 모든 아이템 모양을 V_<코드> 자식으로 품고(꺼진 채), 스폰된 뒤 코드에 맞는 것만 남긴다 (ItemPickup.ApplyCode)
        static GameObject BuildDroppedItem()
        {
            var go = new GameObject("DroppedItem") { layer = Layers.Interactable };
            var col = go.AddComponent<BoxCollider>();
            col.isTrigger = true;
            col.center = new Vector3(0f, 0.15f, 0f);
            col.size = new Vector3(0.6f, 0.4f, 0.6f);
            var pickup = go.AddComponent<ItemPickup>();
            pickup.count = 1;
            pickup.dropped = true;
            foreach (byte code in ItemCatalog.All)
            {
                ItemType t = ItemCatalog.TypeOf(code);
                ItemPickup src = t == ItemType.Throwable
                    ? L4DSceneBuilder.Throwable(go.transform, ItemCatalog.ThrowableOf(code), Vector3.zero, 1)
                    : L4DSceneBuilder.Item(go.transform, t, Vector3.zero, 1);
                GameObject v = src.gameObject;
                Object.DestroyImmediate(src);
                Object.DestroyImmediate(v.GetComponent<BoxCollider>());
                v.name = "V_" + code;
                v.layer = 0;
                v.SetActive(false);
            }
            AddNetworkObject(go);
            return Save(go, "DroppedItem");
        }

        // 네트워크 프리팹만 다시 (invoke L4D.EditorTools.NetBuildUtil.BuildNow) — 생존자·떨군 무기/아이템·NetworkManager·목록·해시
        public static string BuildNow()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>("Assets/_L4D/Resources/L4DDatabase.asset");
            BuildAll(db);
            return $"network prefabs {db.networkPrefabs.Length}: droppedItem={(db.droppedItem != null ? db.droppedItem.name : "null")}";
        }

        static GameObject BuildNetworkManager()
        {
            var go = new GameObject("NetworkManager");
            var transport = go.AddComponent<UnityTransport>();
            transport.SetConnectionData("127.0.0.1", Net.DefaultPort, "0.0.0.0");
            var nm = go.AddComponent<NetworkManager>();
            nm.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                TickRate = 30,
                ConnectionApproval = true,
                EnableSceneManagement = true,
                ForceSamePrefabs = true,
            };
            nm.RunInBackground = true;
            go.AddComponent<NetSession>();
            return Save(go, "NetworkManager");
        }

        public static GameObject Save(GameObject go, string name)
        {
            EnsureFolder(NetDir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(go, $"{NetDir}/{name}.prefab");
            Object.DestroyImmediate(go);
            return prefab;
        }
    }
}
