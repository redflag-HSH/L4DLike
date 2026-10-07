using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 인간형 적 프리팹: Kevin 마네킹(남/여, 휴머노이드) + 진영 색·장비(프리미티브) + 뼈마다 판정 콜라이더 + 서버 AI(HumanNPC) + 표현(HumanNpcModel).
    // 적대(약탈자) = 어두운 옷 + 빨간 두건·마스크 / 중립(떠돌이 생존자) = 카키 옷 + 파란 모자·배낭
    public static class HumanFactory
    {
        const string Dir = PrefabDir + "/Humans";
        const string MaleFbx = Root + "/Animations/Survivor/KevinIglesias/HumanM_Model.fbx";
        const string FemaleFbx = Root + "/Animations/Survivor/KevinIglesias/HumanF_Model.fbx";

        struct Look
        {
            public Material body, accent, gear;
            public bool hostile;
        }

        [MenuItem("L4DLike/Build Humans (인간형 적)")]
        public static void BuildMenu()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(Root + "/Resources/L4DDatabase.asset");
            if (db == null) { Debug.LogError("[L4D] GameDatabase 없음"); return; }
            BuildAll(db);
            NetBuildUtil.BuildAll(db); // 네트워크 프리팹 목록에 넣는다
            AssetDatabase.SaveAssets();
            Debug.Log($"[L4D] 인간형 적 프리팹: 적대 {db.humanHostile.Length} / 중립 {db.humanNeutral.Length}");
        }

        public static void BuildAll(GameDatabase db)
        {
            var hostile = new Look
            {
                body = Mat("Human_Hostile_Body", new Color(0.2f, 0.19f, 0.19f), 0.25f),
                accent = Mat("Human_Hostile_Accent", new Color(0.62f, 0.09f, 0.07f), 0.2f),
                gear = Mat("Human_Hostile_Gear", new Color(0.09f, 0.09f, 0.1f), 0.35f),
                hostile = true,
            };
            var neutral = new Look
            {
                body = Mat("Human_Neutral_Body", new Color(0.47f, 0.43f, 0.32f), 0.2f),
                accent = Mat("Human_Neutral_Accent", new Color(0.16f, 0.36f, 0.6f), 0.25f),
                gear = Mat("Human_Neutral_Gear", new Color(0.27f, 0.32f, 0.2f), 0.2f),
                hostile = false,
            };
            db.humanHostile = new[]
            {
                Build("Human_Hostile_M", MaleFbx, false, HumanFaction.Hostile, hostile),
                Build("Human_Hostile_F", FemaleFbx, true, HumanFaction.Hostile, hostile),
            };
            db.humanNeutral = new[]
            {
                Build("Human_Neutral_M", MaleFbx, false, HumanFaction.Neutral, neutral),
                Build("Human_Neutral_F", FemaleFbx, true, HumanFaction.Neutral, neutral),
            };
            EditorUtility.SetDirty(db);
        }

        static GameObject Build(string name, string fbxPath, bool female, HumanFaction faction, Look look)
        {
            var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (fbx == null) { Debug.LogError("[L4D] 마네킹 FBX 없음: " + fbxPath); return null; }

            var root = new GameObject(name);
            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.35f;
            agent.height = 1.85f;
            agent.speed = 3.5f;
            agent.acceleration = 12f;
            agent.angularSpeed = 0f; // 회전은 AI 가 (조준 방향)
            agent.stoppingDistance = 0.4f;
            agent.autoBraking = true;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.MedQualityObstacleAvoidance;
            agent.avoidancePriority = 45;

            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.mass = 75f;

            var health = root.AddComponent<Health>();
            health.maxHealth = faction == HumanFaction.Hostile ? 125f : 100f; // 약탈자는 조금 단단하게 (봇이 강한 편)
            health.team = Team.Human;
            var npc = root.AddComponent<HumanNPC>();
            npc.faction = faction;

            GameObject model = Object.Instantiate(fbx, root.transform);
            model.name = "Model";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.identity;
            var anim = model.GetComponent<Animator>();
            if (anim == null || anim.avatar == null || !anim.avatar.isHuman) Debug.LogError("[L4D] 마네킹에 휴머노이드 아바타가 없음: " + fbxPath);
            else anim.enabled = false;
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                var mats = new Material[r.sharedMaterials.Length];
                for (int i = 0; i < mats.Length; i++) mats[i] = look.body;
                r.sharedMaterials = mats;
            }

            var vis = root.AddComponent<HumanNpcModel>();
            vis.animator = anim;
            vis.female = female;

            if (anim != null && anim.avatar != null && anim.avatar.isHuman)
            {
                Gear(anim, look, female);
                Hitboxes(anim, health);
            }

            SetLayerRecursive(root, Layers.Infected);
            NetBuildUtil.AddNetworkObject(root);
            NetBuildUtil.AddNetworkTransform(root, ownerAuthority: false, fullRotation: false);

            EnsureFolder(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{Dir}/{name}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        // ---------------- 장비 (프리미티브, 뼈에 붙임 — 월드 크기로 놓고 부모만 뼈로) ----------------

        static void Gear(Animator anim, Look look, bool female)
        {
            Transform head = anim.GetBoneTransform(HumanBodyBones.Head);
            Transform chest = ChestBone(anim);
            Transform neck = anim.GetBoneTransform(HumanBodyBones.Neck);
            Transform hips = anim.GetBoneTransform(HumanBodyBones.Hips);
            Transform root = anim.transform;
            Vector3 up = root.up, fwd = root.forward;
            Vector3 headC = head.position + up * 0.11f;
            Vector3 chestC = Vector3.Lerp(chest.position, neck.position, 0.25f) + fwd * 0.01f;
            float w = female ? 0.9f : 1f;

            if (look.hostile)
            {
                Piece(head, PrimitiveType.Sphere, "Beanie", headC + up * 0.06f - fwd * 0.01f, new Vector3(0.21f, 0.15f, 0.23f), look.gear);
                Piece(head, PrimitiveType.Cube, "Bandana", headC - up * 0.045f + fwd * 0.125f, new Vector3(0.17f, 0.1f, 0.05f), look.accent);
                Piece(chest, PrimitiveType.Cube, "Vest", chestC, new Vector3(0.37f * w, 0.36f, 0.27f), look.gear);
                Piece(chest, PrimitiveType.Cube, "Stripe", chestC + fwd * 0.14f + up * 0.06f, new Vector3(0.3f * w, 0.05f, 0.02f), look.accent);
                Piece(hips, PrimitiveType.Cube, "Belt", hips.position + up * 0.04f, new Vector3(0.34f * w, 0.07f, 0.24f), look.gear);
            }
            else
            {
                Piece(head, PrimitiveType.Cylinder, "Cap", headC + up * 0.075f, new Vector3(0.22f, 0.04f, 0.23f), look.accent);
                Piece(head, PrimitiveType.Cube, "Brim", headC + up * 0.06f + fwd * 0.13f, new Vector3(0.19f, 0.02f, 0.1f), look.accent);
                Piece(chest, PrimitiveType.Cube, "Vest", chestC, new Vector3(0.36f * w, 0.34f, 0.26f), look.gear);
                Piece(chest, PrimitiveType.Cube, "Backpack", chestC - fwd * 0.2f - up * 0.04f, new Vector3(0.3f * w, 0.38f, 0.16f), look.gear);
                Piece(chest, PrimitiveType.Cube, "Strap", chestC + fwd * 0.14f + up * 0.02f, new Vector3(0.05f, 0.3f, 0.02f), look.accent);
            }
        }

        static Transform ChestBone(Animator anim)
        {
            Transform t = anim.GetBoneTransform(HumanBodyBones.UpperChest);
            return t != null ? t : anim.GetBoneTransform(HumanBodyBones.Chest);
        }

        static void Piece(Transform parent, PrimitiveType type, string name, Vector3 worldPos, Vector3 worldSize, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.GetComponent<Renderer>().sharedMaterial = mat;
            go.transform.SetPositionAndRotation(worldPos, parent.root.rotation);
            go.transform.localScale = worldSize;
            go.transform.SetParent(parent, true);
        }

        // ---------------- 판정 콜라이더 (Hitbox, 뼈마다) ----------------

        static void Hitboxes(Animator anim, Health health)
        {
            Transform B(HumanBodyBones b) => anim.GetBoneTransform(b);
            Vector3 up = anim.transform.up;
            Transform head = B(HumanBodyBones.Head), neck = B(HumanBodyBones.Neck), hips = B(HumanBodyBones.Hips);
            Transform chest = ChestBone(anim);
            Transform spine = B(HumanBodyBones.Spine);

            Sphere(head, "HB_Head", head.position + up * 0.11f, 0.125f, health, 2.5f, BodyPart.Head, true);
            Box(chest, "HB_Chest", Vector3.Lerp(spine.position, neck.position, 0.55f), new Vector3(0.36f, (neck.position - spine.position).magnitude * 0.95f, 0.25f), health, 1f, BodyPart.Torso);
            Box(hips, "HB_Hips", hips.position, new Vector3(0.34f, 0.24f, 0.23f), health, 1f, BodyPart.Torso);
            Limb(B(HumanBodyBones.LeftUpperArm), B(HumanBodyBones.LeftLowerArm), 0.065f, health, 0.6f, BodyPart.ArmL);
            Limb(B(HumanBodyBones.LeftLowerArm), B(HumanBodyBones.LeftHand), 0.055f, health, 0.6f, BodyPart.ArmL);
            Limb(B(HumanBodyBones.RightUpperArm), B(HumanBodyBones.RightLowerArm), 0.065f, health, 0.6f, BodyPart.ArmR);
            Limb(B(HumanBodyBones.RightLowerArm), B(HumanBodyBones.RightHand), 0.055f, health, 0.6f, BodyPart.ArmR);
            Limb(B(HumanBodyBones.LeftUpperLeg), B(HumanBodyBones.LeftLowerLeg), 0.09f, health, 0.7f, BodyPart.LegL);
            Limb(B(HumanBodyBones.LeftLowerLeg), B(HumanBodyBones.LeftFoot), 0.07f, health, 0.7f, BodyPart.LegL);
            Limb(B(HumanBodyBones.RightUpperLeg), B(HumanBodyBones.RightLowerLeg), 0.09f, health, 0.7f, BodyPart.LegR);
            Limb(B(HumanBodyBones.RightLowerLeg), B(HumanBodyBones.RightFoot), 0.07f, health, 0.7f, BodyPart.LegR);
        }

        // 뼈 아래 자식(월드 크기·방향 유지, 부모 스케일 보정)에 콜라이더 + Hitbox
        static GameObject Holder(Transform bone, string name, Vector3 worldPos, Quaternion worldRot, Health health, float mult, BodyPart part, bool isHead)
        {
            var go = new GameObject(name);
            go.transform.SetParent(bone, false);
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            Vector3 s = bone.lossyScale;
            go.transform.localScale = new Vector3(1f / Mathf.Max(1e-4f, s.x), 1f / Mathf.Max(1e-4f, s.y), 1f / Mathf.Max(1e-4f, s.z));
            var hb = go.AddComponent<Hitbox>();
            hb.owner = health;
            hb.damageMultiplier = mult;
            hb.part = part;
            hb.isHead = isHead;
            return go;
        }

        static void Sphere(Transform bone, string name, Vector3 pos, float radius, Health h, float mult, BodyPart part, bool head)
        {
            var go = Holder(bone, name, pos, bone.root.rotation, h, mult, part, head);
            go.AddComponent<SphereCollider>().radius = radius;
        }

        static void Box(Transform bone, string name, Vector3 pos, Vector3 size, Health h, float mult, BodyPart part)
        {
            var go = Holder(bone, name, pos, bone.root.rotation, h, mult, part, false);
            go.AddComponent<BoxCollider>().size = size;
        }

        static void Limb(Transform a, Transform b, float radius, Health h, float mult, BodyPart part)
        {
            if (a == null || b == null) return;
            Vector3 d = b.position - a.position;
            var go = Holder(a, "HB_" + a.name, (a.position + b.position) * 0.5f, Quaternion.FromToRotation(Vector3.up, d.normalized), h, mult, part, false);
            var cap = go.AddComponent<CapsuleCollider>();
            cap.direction = 1;
            cap.radius = radius;
            cap.height = d.magnitude + radius;
        }
    }
}
