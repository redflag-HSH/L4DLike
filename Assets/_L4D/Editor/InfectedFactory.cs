using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 커먼 좀비 프리팹 생성 (프리미티브 관절 리그 + 생성 애니메이션 + NavMeshAgent + 부위 히트박스 + NetworkObject/NetworkTransform)
    // 판정 콜라이더는 모두 움직이는 부위에 붙는다 (몸통 캡슐·머리 구·팔/다리 상하 박스) → 휘두르는 팔다리를 맞히면 그 부위로 판정된다.
    // 루트에는 콜라이더가 없고 키네마틱 리지드바디가 자식 콜라이더를 묶는다 (사망 시 그대로 물리 몸이 된다).
    public static class InfectedFactory
    {
        const string InfectedDir = PrefabDir + "/Infected";

        public static void BuildAll(GameDatabase db)
        {
            db.commonInfected = BuildCommon();
            SpecialFactory.BuildAll(db);
            EditorUtility.SetDirty(db);
        }

        // 커먼 좀비 프리팹 + 애니메이션만 다시 만든다 (씬에 배치되지 않고 디렉터가 스폰하므로 씬 재빌드 불필요. 플레이어 빌드는 다시)
        [MenuItem("L4DLike/Build Common Infected", priority = 23)]
        public static void RebuildCommon()
        {
            GameDatabase db = AssetDatabase.LoadAssetAtPath<GameDatabase>(Root + "/Resources/L4DDatabase.asset");
            db.commonInfected = BuildCommon();
            NetBuildUtil.FixPrefabHash(db.commonInfected);
            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] Common infected rebuilt");
        }

        static GameObject BuildCommon()
        {
            Material skin = Mat("Infected_Skin", new Color(0.5f, 0.56f, 0.47f));
            Material shirt = Mat("Infected_Shirt", new Color(0.35f, 0.3f, 0.25f));
            Material pants = Mat("Infected_Pants", new Color(0.2f, 0.2f, 0.22f));
            Material shoes = Mat("Infected_Shoes", new Color(0.12f, 0.1f, 0.09f));
            Material wound = Mat("Infected_Wound", new Color(0.32f, 0.02f, 0.02f), 0.55f);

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

            var rb = root.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.mass = 60f;
            rb.linearDamping = 0.3f;
            rb.angularDamping = 1f;

            var health = root.AddComponent<Health>();
            health.maxHealth = 65f;
            health.team = Team.Infected;

            var ai = root.AddComponent<CommonInfected>();

            var animator = root.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate; // 서버 봇의 사격 판정도 움직이는 팔다리 기준

            // 엉덩이 → 몸통(척추) → 목/팔,  엉덩이 → 다리
            Transform hips = Empty(root.transform, "Hips", new Vector3(0f, 0.9f, 0f));
            Transform bodyPivot = Empty(hips, "Body", Vector3.zero);
            GameObject torso = Part(bodyPivot, PrimitiveType.Capsule, "Torso", new Vector3(0f, 0.32f, 0f), new Vector3(0.5f, 0.34f, 0.32f), shirt);
            ai.torsoCollider = Hit(torso, torso.AddComponent<CapsuleCollider>(), health, BodyPart.Torso, 1f);

            Transform neck = Empty(bodyPivot, "Neck", new Vector3(0f, 0.6f, 0.03f));
            var head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            head.name = "Head";
            head.transform.SetParent(neck, false);
            head.transform.localPosition = new Vector3(0f, 0.12f, 0.03f);
            head.transform.localScale = Vector3.one * 0.26f;
            head.GetComponent<Renderer>().sharedMaterial = skin;
            var headHit = head.AddComponent<Hitbox>();
            headHit.owner = health;
            headHit.isHead = true;
            headHit.part = BodyPart.Head;
            headHit.damageMultiplier = CommonInfected.HeadDamageScale;
            ai.headCollider = head.GetComponent<Collider>();
            ai.headRenderer = head.GetComponent<Renderer>();

            var visual = root.AddComponent<InfectedVisual>();
            visual.ai = ai;
            visual.hips = hips;
            visual.body = bodyPivot;
            visual.neck = neck;
            visual.shirtRenderer = torso.GetComponent<Renderer>();

            // 팔: 위팔 0.3 + 아래팔 0.3 (+손), 각각 부위 히트박스
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? -1f : 1f;
                string s = side == 0 ? "L" : "R";
                BodyPart part = side == 0 ? BodyPart.ArmL : BodyPart.ArmR;
                Transform arm = Empty(bodyPivot, "Arm" + s, new Vector3(0.27f * x, 0.55f, 0f));
                Limb(arm, "Upper" + s, new Vector3(0f, -0.15f, 0f), new Vector3(0.1f, 0.3f, 0.1f), skin, health, part);
                Transform fore = Empty(arm, "ForeArm" + s, new Vector3(0f, -0.3f, 0f));
                Limb(fore, "Fore" + s, new Vector3(0f, -0.15f, 0f), new Vector3(0.09f, 0.3f, 0.09f), skin, health, part);
                Part(fore, PrimitiveType.Cube, "Hand" + s, new Vector3(0f, -0.33f, 0.01f), new Vector3(0.07f, 0.09f, 0.05f), skin);
                visual.stumps[side] = Stump(bodyPivot, "StumpArm" + s, new Vector3(0.27f * x, 0.55f, 0f), 0.12f, wound);
                if (side == 0) { visual.armL = arm; visual.foreArmL = fore; }
                else { visual.armR = arm; visual.foreArmR = fore; }
            }

            // 다리: 허벅지 0.45 + 정강이 0.45 (+발)
            for (int side = 0; side < 2; side++)
            {
                float x = side == 0 ? -1f : 1f;
                string s = side == 0 ? "L" : "R";
                BodyPart part = side == 0 ? BodyPart.LegL : BodyPart.LegR;
                Transform leg = Empty(hips, "Leg" + s, new Vector3(0.12f * x, 0f, 0f));
                Limb(leg, "Thigh" + s, new Vector3(0f, -0.225f, 0f), new Vector3(0.15f, 0.45f, 0.18f), pants, health, part);
                Transform shin = Empty(leg, "Shin" + s, new Vector3(0f, -0.45f, 0f));
                Limb(shin, "Calf" + s, new Vector3(0f, -0.2f, 0f), new Vector3(0.13f, 0.4f, 0.15f), pants, health, part);
                Part(shin, PrimitiveType.Cube, "Foot" + s, new Vector3(0f, -0.42f, 0.04f), new Vector3(0.12f, 0.06f, 0.22f), shoes);
                visual.stumps[2 + side] = Stump(hips, "StumpLeg" + s, new Vector3(0.12f * x, -0.02f, 0f), 0.17f, wound);
                if (side == 0) { visual.legL = leg; visual.shinL = shin; }
                else { visual.legR = leg; visual.shinR = shin; }
            }

            InfectedAnimations.BuildAll(visual);

            SetLayerRecursive(root, Layers.Infected);
            // 서버 AI → 위치/회전(쓰러질 때 기울기 포함) 동기화
            NetBuildUtil.AddNetworkObject(root);
            NetBuildUtil.AddNetworkTransform(root, ownerAuthority: false, fullRotation: true);

            EnsureFolder(InfectedDir);
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, InfectedDir + "/CommonInfected.prefab");
            Object.DestroyImmediate(root);
            return prefab;
        }

        // 부위 히트박스 (총알은 본체 체력에 LimbDamageScale 만큼, 부위 체력엔 원래 피해만큼)
        static void Limb(Transform parent, string name, Vector3 pos, Vector3 scale, Material mat, Health owner, BodyPart part)
        {
            GameObject go = Part(parent, PrimitiveType.Cube, name, pos, scale, mat);
            Hit(go, go.AddComponent<BoxCollider>(), owner, part, CommonInfected.LimbDamageScale);
        }

        static Collider Hit(GameObject go, Collider col, Health owner, BodyPart part, float multiplier)
        {
            var hb = go.AddComponent<Hitbox>();
            hb.owner = owner;
            hb.part = part;
            hb.damageMultiplier = multiplier;
            return col;
        }

        // 잘린 자리 (피 묻은 단면). 꺼진 채 저장, 부위가 떨어지면 켠다
        static GameObject Stump(Transform parent, string name, Vector3 pos, float size, Material wound)
        {
            GameObject go = Part(parent, PrimitiveType.Sphere, name, pos, new Vector3(size, size * 0.7f, size), wound);
            go.SetActive(false);
            return go;
        }
    }
}
