using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 커먼 좀비 프리팹 생성 (프리미티브 + NavMeshAgent + 히트박스 + NetworkObject/NetworkTransform)
    public static class InfectedFactory
    {
        const string InfectedDir = PrefabDir + "/Infected";

        public static void BuildAll(GameDatabase db)
        {
            db.commonInfected = BuildCommon();
            SpecialFactory.BuildAll(db);
            EditorUtility.SetDirty(db);
        }

        static GameObject BuildCommon()
        {
            Material skin = Mat("Infected_Skin", new Color(0.5f, 0.56f, 0.47f));
            Material shirt = Mat("Infected_Shirt", new Color(0.35f, 0.3f, 0.25f));
            Material pants = Mat("Infected_Pants", new Color(0.2f, 0.2f, 0.22f));

            var root = new GameObject("CommonInfected");

            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = 0.3f;
            agent.height = 1.8f;
            agent.speed = 5.8f;
            agent.acceleration = 40f;
            agent.angularSpeed = 720f;
            agent.stoppingDistance = 0.9f;
            agent.autoBraking = false;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.LowQualityObstacleAvoidance;

            var body = root.AddComponent<CapsuleCollider>();
            body.center = new Vector3(0f, 0.75f, 0f);
            body.height = 1.5f;
            body.radius = 0.3f;

            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.mass = 60f;
            rb.linearDamping = 0.3f;
            rb.angularDamping = 1f;

            var health = root.AddComponent<Health>();
            health.maxHealth = 50f;
            health.team = Team.Infected;

            var ai = root.AddComponent<CommonInfected>();

            Transform bodyPivot = Empty(root.transform, "Body", new Vector3(0f, 0.9f, 0f));
            GameObject torso = Part(bodyPivot, PrimitiveType.Capsule, "Torso", new Vector3(0f, 0.32f, 0f), new Vector3(0.5f, 0.34f, 0.32f), shirt);

            // 머리: 헤드샷 판정용 콜라이더 유지
            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            head.transform.SetParent(bodyPivot, false);
            head.transform.localPosition = new Vector3(0f, 0.72f, 0.06f);
            head.transform.localScale = Vector3.one * 0.26f;
            head.GetComponent<Renderer>().sharedMaterial = skin;
            var headHit = head.AddComponent<Hitbox>();
            headHit.owner = health;
            headHit.isHead = true;
            headHit.damageMultiplier = 4f;
            ai.headCollider = head.GetComponent<Collider>();
            ai.headRenderer = head.GetComponent<Renderer>();

            Transform armL = Empty(bodyPivot, "ArmL", new Vector3(-0.27f, 0.55f, 0f));
            Part(armL, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.3f, 0f), new Vector3(0.1f, 0.6f, 0.1f), skin);
            Transform armR = Empty(bodyPivot, "ArmR", new Vector3(0.27f, 0.55f, 0f));
            Part(armR, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.3f, 0f), new Vector3(0.1f, 0.6f, 0.1f), skin);

            Transform legL = Empty(root.transform, "LegL", new Vector3(-0.12f, 0.9f, 0f));
            Part(legL, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.45f, 0f), new Vector3(0.15f, 0.9f, 0.18f), pants);
            Transform legR = Empty(root.transform, "LegR", new Vector3(0.12f, 0.9f, 0f));
            Part(legR, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.45f, 0f), new Vector3(0.15f, 0.9f, 0.18f), pants);

            var visual = root.AddComponent<InfectedVisual>();
            visual.ai = ai;
            visual.body = bodyPivot;
            visual.armL = armL;
            visual.armR = armR;
            visual.legL = legL;
            visual.legR = legR;
            visual.shirtRenderer = torso.GetComponent<Renderer>();

            SetLayerRecursive(root, Layers.Infected);
            // 서버 AI → 위치/회전(쓰러질 때 기울기 포함) 동기화
            NetBuildUtil.AddNetworkObject(root);
            NetBuildUtil.AddNetworkTransform(root, ownerAuthority: false, fullRotation: true);

            EnsureFolder(InfectedDir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, InfectedDir + "/CommonInfected.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }
    }
}
