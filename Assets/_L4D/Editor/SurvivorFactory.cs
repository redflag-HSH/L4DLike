using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 프리미티브로 생존자 캐릭터를 조립한다 (플레이어/봇 공용 네트워크 프리팹 하나).
    // 이름/셔츠 색/목소리는 런타임에 슬롯 번호(SurvivorRoster)로 입힌다. 조종은 PlayerController(내 플레이어) / SurvivorBot(서버의 봇)
    // 중 하나만 켜지므로 둘 다 꺼 둔 채 저장한다.
    public static class SurvivorFactory
    {
        public static GameObject BuildPrefab(GameDatabase db)
        {
            GameObject go = Build("Survivor", Color.white, Vector3.zero, 0f);
            var player = go.AddComponent<PlayerController>();
            player.enabled = false;
            var bot = go.AddComponent<SurvivorBot>();
            bot.enabled = false;
            // 플레이어가 나가도 생존자는 남아 봇으로 돌아간다
            NetBuildUtil.AddNetworkObject(go, dontDestroyWithOwner: true);
            NetBuildUtil.AddNetworkTransform(go, ownerAuthority: true, fullRotation: false);
            return NetBuildUtil.Save(go, "Survivor");
        }

        // 빛줄기: 가산 블렌드 파티클 셰이더 (정점 알파로 끝이 흐려진다, 색은 MaterialPropertyBlock)
        static Material BeamMat(string name)
        {
            EnsureFolder(MaterialDir);
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", new Color(1f, 1f, 1f, 0.15f));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f); // Additive
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            mat.SetFloat("_Cull", 2f); // 뒷면 제거: 메시가 양면이라 바깥(가까운 쪽)+안쪽(먼 쪽) 두 겹이 보인다
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static GameObject Build(string name, Color shirt, Vector3 position, float yaw)
        {
            var root = new GameObject(name);
            root.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));

            var cc = root.AddComponent<CharacterController>();
            cc.radius = 0.35f;
            cc.height = 1.8f;
            cc.center = new Vector3(0f, 0.9f, 0f);
            cc.stepOffset = 0.4f;
            cc.slopeLimit = 50f;
            cc.skinWidth = 0.05f;
            cc.minMoveDistance = 0f;

            var motor = root.AddComponent<SurvivorMotor>();

            // 좀비 에이전트 회피가 생존자를 인식하도록 (carving 없음)
            var obstacle = root.AddComponent<UnityEngine.AI.NavMeshObstacle>();
            obstacle.shape = UnityEngine.AI.NavMeshObstacleShape.Capsule;
            obstacle.center = new Vector3(0f, 0.9f, 0f);
            obstacle.radius = 0.4f;
            obstacle.height = 1.8f;
            obstacle.carving = false;

            Material shirtMat = Mat("Survivor_Shirt", shirt);
            Material pants = Mat("Survivor_Pants", new Color(0.18f, 0.2f, 0.24f));
            Material skin = Mat("Survivor_Skin", new Color(0.86f, 0.68f, 0.55f));
            Material gear = Mat("Survivor_Gear", new Color(0.3f, 0.26f, 0.2f));
            Material medkitRed = Mat("Item_Medkit", new Color(0.75f, 0.1f, 0.1f));
            Material white = Mat("Item_White", new Color(0.92f, 0.92f, 0.9f));
            Material pillsOrange = Mat("Item_Pills", new Color(0.9f, 0.55f, 0.1f));

            Transform model = Empty(root.transform, "Model", Vector3.zero);
            Transform body = Empty(model, "Body", new Vector3(0f, 0.92f, 0f));
            GameObject torso = Part(body, PrimitiveType.Capsule, "Torso", new Vector3(0f, 0.34f, 0f), new Vector3(0.55f, 0.36f, 0.38f), shirtMat);
            Part(body, PrimitiveType.Sphere, "Head", new Vector3(0f, 0.76f, 0.02f), Vector3.one * 0.28f, skin);
            Part(body, PrimitiveType.Cube, "Backpack", new Vector3(0f, 0.38f, -0.24f), new Vector3(0.38f, 0.42f, 0.16f), gear);
            Transform shoulderL = Part(body, PrimitiveType.Sphere, "ShoulderL", new Vector3(-0.27f, 0.55f, 0f), Vector3.one * 0.15f, shirtMat).transform;
            Transform shoulderR = Part(body, PrimitiveType.Sphere, "ShoulderR", new Vector3(0.27f, 0.55f, 0f), Vector3.one * 0.15f, shirtMat).transform;
            // 조준 피벗: 오른쪽 어깨 앞. 월드 회전은 WeaponHandler 가 드래그로 매 프레임 설정
            Transform aimPivot = Empty(body, "AimPivot", new Vector3(0.3f, 0.58f, 0.08f));

            // 손에 드는 아이템 모델 (SurvivorItems 가 켜고 끈다)
            GameObject medkit = Part(aimPivot, PrimitiveType.Cube, "MedkitModel", new Vector3(-0.12f, -0.08f, 0.32f), new Vector3(0.26f, 0.18f, 0.08f), medkitRed);
            Part(medkit.transform, PrimitiveType.Cube, "CrossH", new Vector3(0f, 0f, -0.55f), new Vector3(0.5f, 0.15f, 0.2f), white);
            Part(medkit.transform, PrimitiveType.Cube, "CrossV", new Vector3(0f, 0f, -0.55f), new Vector3(0.15f, 0.55f, 0.2f), white);
            medkit.SetActive(false);
            GameObject pills = Part(aimPivot, PrimitiveType.Cylinder, "PillsModel", new Vector3(-0.12f, -0.08f, 0.32f), new Vector3(0.06f, 0.06f, 0.06f), pillsOrange);
            pills.SetActive(false);
            // 투척물 (슬롯 3): 오른손에 든다 — 자리는 SurvivorItems 가 젖힘·휘두름에 맞춰 매 프레임 옮긴다
            var throwModels = new GameObject[Throwables.Count];
            for (int i = 1; i < Throwables.Count; i++)
            {
                if (!Throwables.IsItem((ThrowableType)i)) continue; // 40mm 유탄은 손에 들지 않는다
                GameObject tm = ThrowableFactory.BuildModel((ThrowableType)i, aimPivot);
                tm.transform.localPosition = new Vector3(0f, -0.1f, 0.3f);
                tm.SetActive(false);
                throwModels[i] = tm;
            }

            // 손전등: 총 앞쪽에 달린 스포트라이트 + 렌즈 + 원격용 빛줄기 (Flashlight 가 켜고 끈다)
            Transform flashRoot = Empty(aimPivot, "Flashlight", new Vector3(-0.035f, -0.045f, 0.58f));
            var spot = flashRoot.gameObject.AddComponent<Light>();
            spot.type = LightType.Spot;
            spot.range = 30f;
            spot.spotAngle = 52f;
            spot.innerSpotAngle = 26f;
            spot.intensity = 5f;
            spot.shadows = LightShadows.None;
            spot.enabled = false;
            GameObject lens = Part(flashRoot, PrimitiveType.Cylinder, "Lens", new Vector3(0f, 0f, -0.02f), new Vector3(0.055f, 0.012f, 0.055f),
                Mat("Flashlight_Lens", new Color(0.85f, 0.85f, 0.8f), 0.8f, 0f, Color.black), Quaternion.Euler(90f, 0f, 0f));
            lens.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            var beamGo = new GameObject("Beam");
            beamGo.transform.SetParent(flashRoot, false);
            beamGo.AddComponent<MeshFilter>();
            var beam = beamGo.AddComponent<MeshRenderer>();
            beam.sharedMaterial = BeamMat("Flashlight_Beam");
            beam.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            beam.receiveShadows = false;
            beam.enabled = false;

            Transform legL = Empty(model, "LegL", new Vector3(-0.13f, 0.9f, 0f));
            Part(legL, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.45f, 0f), new Vector3(0.17f, 0.9f, 0.2f), pants);
            Transform legR = Empty(model, "LegR", new Vector3(0.13f, 0.9f, 0f));
            Part(legR, PrimitiveType.Cube, "Mesh", new Vector3(0f, -0.45f, 0f), new Vector3(0.17f, 0.9f, 0.2f), pants);

            Empty(root.transform, "CameraAnchor", new Vector3(0f, 1.6f, 0f));

            // 팔: 어깨 → 총 손잡이 (ArmRig 가 월드 공간에서 늘려 붙임)
            Transform armL = Part(model, PrimitiveType.Cube, "ArmL", Vector3.zero, Vector3.one * 0.1f, shirtMat).transform;
            Transform armR = Part(model, PrimitiveType.Cube, "ArmR", Vector3.zero, Vector3.one * 0.1f, shirtMat).transform;

            var health = root.AddComponent<SurvivorHealth>();
            health.maxHealth = 100f;

            var survivor = root.AddComponent<Survivor>();
            survivor.shirtRenderers = new[]
            {
                torso.GetComponent<Renderer>(), shoulderL.GetComponent<Renderer>(), shoulderR.GetComponent<Renderer>(),
                armL.GetComponent<Renderer>(), armR.GetComponent<Renderer>(),
            };

            var weapons = root.AddComponent<WeaponHandler>();
            weapons.aimPivot = aimPivot;
            weapons.ownerRoot = root.transform;

            var items = root.AddComponent<SurvivorItems>();
            items.medkitModel = medkit;
            items.pillsModel = pills;
            items.throwableModels = throwModels;
            root.AddComponent<SurvivorInventory>(); // 방탄복·가방·벨트

            var arms = root.AddComponent<ArmRig>();
            arms.weapons = weapons;
            arms.shoulderLeft = shoulderL;
            arms.shoulderRight = shoulderR;
            arms.armLeft = armL;
            arms.armRight = armR;

            var visual = root.AddComponent<SurvivorVisual>();
            visual.motor = motor;
            visual.health = health;
            visual.body = body;
            visual.legL = legL;
            visual.legR = legR;
            visual.model = model;

            var interactor = root.AddComponent<Interactor>();
            root.AddComponent<SurvivorAudio>();

            // 휴머노이드 모델 표현 (슬롯이 정해지면 Survivor 가 GameDatabase.survivorModels 에서 골라 입힌다)
            var humanoid = root.AddComponent<SurvivorModel>();
            humanoid.motor = motor;
            humanoid.health = health;
            humanoid.weapons = weapons;
            humanoid.visual = visual;
            humanoid.interactor = interactor;
            humanoid.items = items;

            var flashlight = root.AddComponent<Flashlight>();
            flashlight.spot = spot;
            flashlight.beam = beam;
            flashlight.lens = lens.GetComponent<Renderer>();

            SetLayerRecursive(root, Layers.Survivor);

            // 다운 시에만 켜지는 소생 트리거 (Interactable 레이어)
            var reviveGo = new GameObject("ReviveTarget") { layer = Layers.Interactable };
            reviveGo.transform.SetParent(root.transform, false);
            var reviveCol = reviveGo.AddComponent<SphereCollider>();
            reviveCol.isTrigger = true;
            reviveCol.radius = 1f;
            reviveCol.center = new Vector3(0f, 0.5f, 0f);
            reviveGo.AddComponent<ReviveTarget>().owner = health;

            return root;
        }
    }
}
