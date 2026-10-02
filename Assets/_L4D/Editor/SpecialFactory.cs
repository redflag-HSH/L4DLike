using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 특수 감염자 4종 프리팹 (체형/색으로 구분)
    public static class SpecialFactory
    {
        const string Dir = PrefabDir + "/Infected";

        struct Look
        {
            public Material skin, cloth, pants;
            public Vector3 torso;
            public float head, armLength, armThickness, legThickness;
        }

        public static void BuildAll(GameDatabase db)
        {
            Material pants = Mat("Infected_Pants", new Color(0.2f, 0.2f, 0.22f));

            db.hunter = Build<Hunter>("Hunter", 250f, 6.2f, 1f, 0.3f, 2f, new Look
            {
                skin = Mat("Hunter_Skin", new Color(0.55f, 0.58f, 0.52f)),
                cloth = Mat("Hunter_Hoodie", new Color(0.12f, 0.16f, 0.3f)),
                pants = pants, torso = new Vector3(0.46f, 0.34f, 0.3f), head = 0.26f, armLength = 0.62f, armThickness = 0.1f, legThickness = 0.15f,
            }, null);

            db.boomer = Build<Boomer>("Boomer", 50f, 3.6f, 1f, 0.45f, 2f, new Look
            {
                skin = Mat("Boomer_Skin", new Color(0.58f, 0.6f, 0.36f)),
                cloth = Mat("Boomer_Skin", new Color(0.58f, 0.6f, 0.36f)),
                pants = pants, torso = new Vector3(0.95f, 0.5f, 0.85f), head = 0.3f, armLength = 0.5f, armThickness = 0.16f, legThickness = 0.22f,
            }, (go, comp, head) =>
            {
                var b = (Boomer)comp;
                b.mouth = Empty(head, "Mouth", new Vector3(0f, -0.2f, 0.45f));
            });

            db.smoker = Build<Smoker>("Smoker", 250f, 5f, 1.12f, 0.3f, 2f, new Look
            {
                skin = Mat("Smoker_Skin", new Color(0.5f, 0.48f, 0.44f)),
                cloth = Mat("Smoker_Coat", new Color(0.32f, 0.29f, 0.24f)),
                pants = pants, torso = new Vector3(0.4f, 0.42f, 0.28f), head = 0.24f, armLength = 0.72f, armThickness = 0.09f, legThickness = 0.14f,
            }, (go, comp, head) =>
            {
                var s = (Smoker)comp;
                s.mouth = Empty(head, "Mouth", new Vector3(0f, -0.2f, 0.45f));
                var tongueGo = new GameObject("Tongue");
                tongueGo.transform.SetParent(go.transform, false);
                var lr = tongueGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.startWidth = 0.06f;
                lr.endWidth = 0.04f;
                lr.sharedMaterial = UnlitMat("Smoker_Tongue", new Color(0.45f, 0.08f, 0.1f), false);
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.enabled = false;
                s.tongue = lr;
            });

            db.tank = Build<Tank>("Tank", 3000f, 5.6f, 1.75f, 0.4f, 1f, new Look
            {
                skin = Mat("Tank_Skin", new Color(0.68f, 0.72f, 0.58f)),
                cloth = Mat("Tank_Skin", new Color(0.68f, 0.72f, 0.58f)),
                pants = Mat("Tank_Pants", new Color(0.25f, 0.22f, 0.2f)),
                torso = new Vector3(0.95f, 0.45f, 0.7f), head = 0.22f, armLength = 0.85f, armThickness = 0.28f, legThickness = 0.24f,
            }, null);
            db.tankRock = BuildRock(Mat("Tank_Rock", new Color(0.4f, 0.38f, 0.35f)));

            EditorUtility.SetDirty(db);
        }

        // 탱크 바위: 서버 물리 → NetworkTransform
        static GameObject BuildRock(Material mat)
        {
            var rock = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            rock.name = "TankRock";
            rock.transform.localScale = Vector3.one * 0.9f;
            rock.GetComponent<Renderer>().sharedMaterial = mat;
            var rb = rock.AddComponent<Rigidbody>();
            rb.mass = 80f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.interpolation = RigidbodyInterpolation.None;
            rock.AddComponent<TankRock>();
            NetBuildUtil.AddNetworkObject(rock);
            NetBuildUtil.AddNetworkTransform(rock, ownerAuthority: false, fullRotation: true);
            EnsureFolder(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(rock, $"{Dir}/TankRock.prefab");
            Object.DestroyImmediate(rock);
            return prefab;
        }

        static GameObject Build<T>(string name, float hp, float speed, float scale, float agentRadius, float headMultiplier, Look look,
            System.Action<GameObject, SpecialInfected, Transform> extra) where T : SpecialInfected
        {
            var root = new GameObject(name);
            root.transform.localScale = Vector3.one * scale;

            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = agentRadius;
            agent.height = 1.8f;
            agent.speed = speed;
            agent.acceleration = 30f;
            agent.angularSpeed = 540f;
            agent.stoppingDistance = 1f;
            agent.autoBraking = false;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;

            var col = root.AddComponent<CapsuleCollider>();
            col.center = new Vector3(0f, 0.8f, 0f);
            col.height = 1.6f;
            col.radius = Mathf.Max(0.3f, look.torso.x * 0.5f);

            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.mass = 80f * scale;
            rb.linearDamping = 0.3f;
            rb.angularDamping = 1f;

            var health = root.AddComponent<Health>();
            health.maxHealth = hp;
            health.team = Team.Infected;

            T comp = root.AddComponent<T>();
            comp.runSpeed = speed;

            Transform body = Empty(root.transform, "Body", new Vector3(0f, 0.9f, 0f));
            Part(body, PrimitiveType.Capsule, "Torso", new Vector3(0f, 0.32f, 0f), look.torso, look.cloth);

            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            head.transform.SetParent(body, false);
            head.transform.localPosition = new Vector3(0f, 0.32f + look.torso.y + look.head * 0.35f, 0.06f);
            head.transform.localScale = Vector3.one * look.head;
            head.GetComponent<Renderer>().sharedMaterial = look.skin;
            var hb = head.AddComponent<Hitbox>();
            hb.owner = health;
            hb.isHead = true;
            hb.damageMultiplier = headMultiplier;

            float shoulderX = look.torso.x * 0.5f + look.armThickness * 0.5f;
            Transform armL = Empty(body, "ArmL", new Vector3(-shoulderX, 0.55f, 0f));
            Part(armL, PrimitiveType.Cube, "Mesh", new Vector3(0f, -look.armLength * 0.5f, 0f), new Vector3(look.armThickness, look.armLength, look.armThickness), look.skin);
            Transform armR = Empty(body, "ArmR", new Vector3(shoulderX, 0.55f, 0f));
            Part(armR, PrimitiveType.Cube, "Mesh", new Vector3(0f, -look.armLength * 0.5f, 0f), new Vector3(look.armThickness, look.armLength, look.armThickness), look.skin);

            float hipX = Mathf.Max(0.12f, look.torso.x * 0.22f);
            Transform legL = Empty(root.transform, "LegL", new Vector3(-hipX, 0.9f, 0f));
            Part(legL, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.45f, 0f), new Vector3(look.legThickness, 0.9f, look.legThickness * 1.15f), look.pants);
            Transform legR = Empty(root.transform, "LegR", new Vector3(hipX, 0.9f, 0f));
            Part(legR, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.45f, 0f), new Vector3(look.legThickness, 0.9f, look.legThickness * 1.15f), look.pants);

            var visual = root.AddComponent<SpecialVisual>();
            visual.ai = comp;
            visual.body = body;
            visual.armL = armL;
            visual.armR = armR;
            visual.legL = legL;
            visual.legR = legR;

            extra?.Invoke(root, comp, head.transform);
            SetLayerRecursive(root, Layers.Infected);
            NetBuildUtil.AddNetworkObject(root);
            NetBuildUtil.AddNetworkTransform(root, ownerAuthority: false, fullRotation: true);

            EnsureFolder(Dir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, $"{Dir}/{name}.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }
    }
}
