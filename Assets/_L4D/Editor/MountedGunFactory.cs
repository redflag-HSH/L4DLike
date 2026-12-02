using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // 거치 무기 (2026-11-27 사용자 요청 "대규모 웨이브 스테이지가 불리하다 — 거치형 무기군으로 난이도 조정"):
    //   중기관총(M2 식, 관통 4) · 미니건(총열 회전, 30발/초) · 자동 유탄발사기(40mm 유탄, 폭발 4.5m) — 탄약 대신 과열.
    //   데이터 = WeaponData 에셋 3개 (Generated/Data/Weapons/Mounted_*, GameDatabase.mounted — 처음 만들 때만 스탯, Reset 이면 덮어씀)
    //   모양 = 레벨 빌더가 그 자리에 프리미티브로 짓는다 (Place: in-scene NetworkObject — 씬마다, Dynamic 루트 = NavMesh 베이크 밖)
    public static class MountedGunFactory
    {
        const string WeaponDir = L4DBuildUtil.DataDir + "/Weapons";

        [MenuItem("L4DLike/Reset Mounted Gun Stats (거치 무기)", priority = 16)]
        public static void ResetMenu()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(WeaponFactory.DatabasePath);
            if (db == null) return;
            BuildData(db, true);
            AudioFactory.BuildAll(db);
            AssetDatabase.SaveAssets();
            Debug.Log("[L4D] 거치 무기 스탯을 코드 값으로 되돌림");
        }

        // invoke L4D.EditorTools.MountedGunFactory.BuildNow [reset]
        public static string BuildNow(string arg)
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(WeaponFactory.DatabasePath);
            if (db == null) return "no db";
            BuildData(db, arg == "reset");
            AudioFactory.BuildAll(db);
            AssetDatabase.SaveAssets();
            var sb = new System.Text.StringBuilder();
            foreach (WeaponData d in db.mounted)
                if (d != null) sb.Append($"{d.name}({d.displayName} {d.damage}dmg {d.roundsPerMinute}rpm heat {d.heatPerShot}) ");
            return sb.ToString();
        }

        // ---------------- 데이터 ----------------

        public static void BuildData(GameDatabase db, bool reset)
        {
            if (db.mounted == null || db.mounted.Length != MountedGuns.Count) db.mounted = new WeaponData[MountedGuns.Count];
            db.mounted[(int)MountedType.HeavyMG] = Data("Mounted_HeavyMG", reset, d =>
            {
                // 관통 4: 한 발이 줄지은 좀비 다섯을 뚫는다. 11초쯤 연사하면 과열 (식는 데 약 4초)
                d.damage = 70f; d.range = 160f; d.falloffStart = 70f; d.minDamageScale = 0.7f; d.penetration = 4; d.stagger = 1.2f;
                d.roundsPerMinute = 500f;
                d.hipSpread = 0.9f; d.aimSpread = 0.45f; d.bloomPerShot = 0.08f; d.maxBloom = 1.2f; d.bloomRecovery = 4f;
                d.aimSmoothTime = 0.16f; d.maxAimSpeed = 95f;
                d.recoilPitch = 0.55f; d.recoilYaw = 0.3f; d.cameraKick = 0.18f;
                d.heatPerShot = 0.011f; d.coolRate = 0.22f; d.coolDelay = 0.45f; d.overheatResume = 0.15f;
                d.tracerEvery = 2;
            });
            db.mounted[(int)MountedType.Minigun] = Data("Mounted_Minigun", reset, d =>
            {
                // 총열이 0.5초 돌아야 쏜다. 30발/초 — 호드를 쓸어 낸다. 9초쯤 연사하면 과열
                d.damage = 30f; d.range = 120f; d.falloffStart = 50f; d.minDamageScale = 0.6f; d.penetration = 1; d.stagger = 0.5f;
                d.roundsPerMinute = 1800f;
                d.hipSpread = 1.8f; d.aimSpread = 1.2f; d.bloomPerShot = 0.02f; d.maxBloom = 0.8f; d.bloomRecovery = 3f;
                d.aimSmoothTime = 0.2f; d.maxAimSpeed = 85f;
                d.recoilPitch = 0.08f; d.recoilYaw = 0.08f; d.cameraKick = 0.04f;
                d.heatPerShot = 0.0036f; d.coolRate = 0.2f; d.coolDelay = 0.5f; d.overheatResume = 0.2f;
                d.spinUpTime = 0.5f;
                d.tracerEvery = 3;
            });
            db.mounted[(int)MountedType.Launcher] = Data("Mounted_Launcher", reset, d =>
            {
                // 40mm 유탄 (폭발 4.5m · 중심 160 — Throwables.Grenade40). 2.3발/초, 14발쯤에 과열
                d.damage = 160f; d.range = 200f; d.falloffStart = 200f; d.minDamageScale = 1f; d.penetration = 0;
                d.roundsPerMinute = 140f;
                d.hipSpread = 0.8f; d.aimSpread = 0.4f; d.bloomPerShot = 0.1f; d.maxBloom = 0.8f; d.bloomRecovery = 2f;
                d.aimSmoothTime = 0.18f; d.maxAimSpeed = 80f;
                d.recoilPitch = 1.6f; d.recoilYaw = 0.4f; d.cameraKick = 0.35f;
                d.heatPerShot = 0.07f; d.coolRate = 0.18f; d.coolDelay = 0.6f; d.overheatResume = 0.25f;
                d.launchSpeed = 45f;
            });

            // 규칙 (매 빌드): 거치 무기 표시 · 이름 · 탄약 없음 · 탄피 (배출구 = 총 몸통 로컬, 아래로)
            foreach (MountedType t in new[] { MountedType.HeavyMG, MountedType.Minigun, MountedType.Launcher })
            {
                WeaponData d = db.mounted[(int)t];
                d.mounted = true;
                d.displayName = MountedGuns.Name(t);
                d.slot = WeaponSlot.Primary;
                d.fireMode = FireMode.Auto;
                d.magazineSize = 0;
                d.maxReserve = 0;
                d.infiniteReserve = true;
                d.pellets = 1;
                d.noiseRadius = 50f;
                d.loopFireSound = t == MountedType.Minigun;
                d.modelPrefab = null;
                switch (t)
                {
                    case MountedType.HeavyMG:
                        d.casing = CasingType.Rifle; d.ejectPos = new Vector3(0.11f, -0.08f, -0.05f); d.ejectEuler = new Vector3(0f, 0f, -75f); d.casingScale = 2.1f;
                        break;
                    case MountedType.Minigun:
                        d.casing = CasingType.Rifle; d.ejectPos = new Vector3(0.1f, -0.1f, 0.02f); d.ejectEuler = new Vector3(0f, 0f, -90f); d.casingScale = 1.3f;
                        break;
                    default:
                        d.casing = CasingType.None;
                        break;
                }
                EditorUtility.SetDirty(d);
            }
            EditorUtility.SetDirty(db);
        }

        static WeaponData Data(string id, bool reset, System.Action<WeaponData> preset)
        {
            EnsureFolder(WeaponDir);
            string path = $"{WeaponDir}/{id}.asset";
            var data = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            bool created = data == null;
            if (created)
            {
                data = ScriptableObject.CreateInstance<WeaponData>();
                AssetDatabase.CreateAsset(data, path);
            }
            if (created || reset) preset(data);
            EditorUtility.SetDirty(data);
            return data;
        }

        // ---------------- 모양 (씬에 짓기) ----------------

        static Material _steel, _dark, _olive, _brass, _flash, _glow;

        static void Mats()
        {
            _steel = Mat("MG_Steel", new Color(0.16f, 0.16f, 0.17f), 0.5f, 0.75f);
            _dark = Mat("MG_Dark", new Color(0.07f, 0.07f, 0.075f), 0.35f, 0.4f);
            _olive = Mat("MG_Olive", new Color(0.24f, 0.27f, 0.17f), 0.3f, 0.15f);
            _brass = Mat("MG_Brass", new Color(0.62f, 0.48f, 0.2f), 0.6f, 0.85f);
            _flash = UnlitMat("MuzzleFlash", new Color(1f, 0.8f, 0.4f, 1f), false);
            _glow = GlowMat("MG_HeatGlow");
        }

        // 과열 빛 (가산, 알파는 MountedGun 이 MaterialPropertyBlock 으로)
        static Material GlowMat(string name)
        {
            EnsureFolder(MaterialDir);
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetColor("_BaseColor", new Color(1f, 0.32f, 0.08f, 0f));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 2f); // Additive
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.One);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 거치 무기 하나를 짓는다. position = 바닥 (snap 이면 아래 바닥에 붙임), yaw = 놓인 방향(총구), yawLimit = 좌우로 돌 수 있는 각 (180 = 한 바퀴)
        public static MountedGun Place(Transform parent, MountedType type, Vector3 position, float yaw, float yawLimit = 80f, bool snap = true)
        {
            Mats();
            if (snap) position = Snap(position);
            var root = new GameObject($"Mounted_{type}");
            root.transform.SetParent(parent, true);
            root.transform.position = position;
            root.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            Transform r = root.transform;

            var gun = root.AddComponent<MountedGun>();
            gun.type = type;
            gun.yawLimit = yawLimit;
            gun.prompt = MountedGuns.Name(type) + " 사용";

            float pivotY = type == MountedType.Minigun ? 0.8f : type == MountedType.Launcher ? 0.82f : 0.86f;
            if (type == MountedType.Minigun) Pedestal(r);
            else Tripod(r, type == MountedType.Launcher ? 0.58f : 0.62f, pivotY, type == MountedType.Launcher ? 1.15f : 1f);

            Transform yawPivot = Empty(r, "Yaw", new Vector3(0f, pivotY, 0f));
            Transform pitchPivot = Empty(yawPivot, "Gun", new Vector3(0f, type == MountedType.Minigun ? 0.28f : 0.22f, 0f));
            gun.yawPivot = yawPivot;
            gun.pitchPivot = pitchPivot;
            var model = pitchPivot.gameObject.AddComponent<WeaponModel>();
            gun.model = model;

            Vector3 muzzle, gripR, gripL;
            float flashScale;
            switch (type)
            {
                case MountedType.Minigun:
                    gun.spinner = Minigun(yawPivot, pitchPivot, out muzzle, out gripR, out gripL, out Renderer glowM);
                    gun.heatGlow = glowM;
                    gun.operatorBack = 0.78f;
                    flashScale = 1.4f;
                    break;
                case MountedType.Launcher:
                    Launcher(yawPivot, pitchPivot, out muzzle, out gripR, out gripL, out Renderer glowL);
                    gun.heatGlow = glowL;
                    gun.operatorBack = 0.86f;
                    flashScale = 2.2f;
                    break;
                default:
                    HeavyMG(yawPivot, pitchPivot, out muzzle, out gripR, out gripL, out Renderer glowH);
                    gun.heatGlow = glowH;
                    gun.operatorBack = 0.9f;
                    flashScale = 2.4f;
                    break;
            }
            if (gun.heatGlow != null)
            {
                gun.heatGlow.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                gun.heatGlow.enabled = false;
            }

            model.muzzle = Empty(pitchPivot, "Muzzle", muzzle);
            model.gripRight = Empty(pitchPivot, "GripR", gripR);
            model.gripLeft = Empty(pitchPivot, "GripL", gripL);
            Transform holder = Empty(model.muzzle, "FlashHolder", new Vector3(0f, 0f, 0.05f * flashScale));
            holder.localScale = new Vector3(flashScale, flashScale, flashScale * 1.6f);
            GameObject f = Part(holder, PrimitiveType.Sphere, "Flash", Vector3.zero, Vector3.one * 0.18f, _flash);
            f.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            model.flash = f;
            var lightGo = new GameObject("FlashLight");
            lightGo.transform.SetParent(model.muzzle, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, 0.15f);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 7f;
            l.intensity = 4f;
            l.color = new Color(1f, 0.75f, 0.45f);
            l.shadows = LightShadows.None;
            model.flashLight = l;
            model.flashDuration = type == MountedType.Minigun ? 0.03f : 0.05f;

            // 밑동 콜라이더 (걸어서 뚫고 지나가지 않게 — 총열·손잡이 높이 아래까지만, 조작자 자리는 비움)
            var baseCol = new GameObject("BaseCollider").AddComponent<BoxCollider>();
            baseCol.transform.SetParent(r, false);
            baseCol.center = new Vector3(0f, 0.38f, 0.05f);
            baseCol.size = type == MountedType.Minigun ? new Vector3(0.6f, 0.76f, 0.6f) : new Vector3(0.75f, 0.76f, 0.75f);
            // 좀비가 밑동을 피해 가게 (구멍은 내지 않음 — 길을 막지 않는다)
            var obstacle = root.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.center = baseCol.center;
            obstacle.size = baseCol.size;
            obstacle.carving = false;

            // E 대상 (Interactable 레이어 트리거): 손잡이 둘레
            var use = new GameObject("Use") { layer = Layers.Interactable };
            use.transform.SetParent(r, false);
            var trig = use.AddComponent<BoxCollider>();
            trig.isTrigger = true;
            trig.center = new Vector3(0f, pivotY + 0.15f, -0.25f);
            trig.size = new Vector3(1.3f, 0.9f, 1.5f);

            foreach (Transform t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
            return gun;
        }

        // 바닥에 붙인다 (위 2m 에서 아래로 — 콜라이더·지형)
        static Vector3 Snap(Vector3 p)
        {
            Physics.SyncTransforms();
            if (Physics.Raycast(p + Vector3.up * 2f, Vector3.down, out RaycastHit hit, 6f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore))
                p.y = hit.point.y;
            return p;
        }

        // center 둘레에서 거치 무기를 놓을 빈 바닥 (반경 minR~maxR, 12방향 × 3거리). 빈 자리 중 center 반대쪽(바깥)이 가장 트인 곳 —
        //   바깥 다섯 방향(±60°)으로 1.1m 높이에서 20m 까지 막히지 않은 거리의 합. 위가 트여 있어야 하면 needSky. 못 찾으면 center
        public static Vector3 FindSpot(Vector3 center, float minR, float maxR, float startAngle, bool needSky)
        {
            Physics.SyncTransforms();
            Vector3 best = center;
            float bestScore = -1f;
            for (int ring = 0; ring < 3; ring++)
            {
                float rr = Mathf.Lerp(minR, maxR, ring / 2f);
                for (int k = 0; k < 12; k++)
                {
                    float a = (startAngle + k * 30f) * Mathf.Deg2Rad;
                    Vector3 dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    Vector3 p = center + dir * rr;
                    if (!Physics.Raycast(p + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 8f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                    if (Mathf.Abs(hit.point.y - center.y) > 2f || hit.normal.y < 0.9f) continue;
                    Vector3 g = hit.point;
                    // 총 + 조작자가 한 바퀴 도는 자리 (가로 2.4m, 무릎~머리). 지형 자체는 빼고 (경사면이면 늘 걸린다) 장애물만
                    if (Blocked(g)) continue;
                    if (needSky && Physics.Raycast(g + Vector3.up * 2f, Vector3.up, 30f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                    float score = 0f;
                    for (int j = -2; j <= 2; j++)
                    {
                        Vector3 d = Quaternion.Euler(0f, j * 30f, 0f) * dir;
                        score += Physics.Raycast(g + Vector3.up * 1.1f, d, out RaycastHit h, 20f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore) ? h.distance : 20f;
                    }
                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = g;
                    }
                }
            }
            return best;
        }

        static bool Blocked(Vector3 ground)
        {
            Collider[] cols = Physics.OverlapBox(ground + Vector3.up * 1.15f, new Vector3(1.2f, 0.75f, 1.2f), Quaternion.identity, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
            foreach (Collider c in cols)
                if (!(c is TerrainCollider)) return true;
            return false;
        }

        // ---------------- 부품 ----------------

        // 원기둥을 a → b 로 (Unity 원기둥: 높이 2 = y 축)
        static void Rod(Transform parent, string name, Vector3 a, Vector3 b, float thickness, Material mat)
        {
            Vector3 d = b - a;
            Part(parent, PrimitiveType.Cylinder, name, (a + b) * 0.5f, new Vector3(thickness, d.magnitude * 0.5f, thickness), mat,
                Quaternion.FromToRotation(Vector3.up, d.normalized));
        }

        // 원기둥을 총구 방향(+Z)으로 눕혀 z0 → z1
        static Renderer Tube(Transform parent, string name, float x, float y, float z0, float z1, float diameter, Material mat)
        {
            GameObject go = Part(parent, PrimitiveType.Cylinder, name, new Vector3(x, y, (z0 + z1) * 0.5f), new Vector3(diameter, (z1 - z0) * 0.5f, diameter), mat,
                Quaternion.Euler(90f, 0f, 0f));
            return go.GetComponent<Renderer>();
        }

        static void Tripod(Transform r, float hubY, float pivotY, float spread)
        {
            Vector3 hub = new Vector3(0f, hubY, 0f);
            Part(r, PrimitiveType.Cylinder, "Hub", hub, new Vector3(0.13f, 0.05f, 0.13f), _steel);
            Rod(r, "LegFL", hub, new Vector3(-0.45f, 0.02f, 0.55f) * spread, 0.045f, _olive);
            Rod(r, "LegFR", hub, new Vector3(0.45f, 0.02f, 0.55f) * spread, 0.045f, _olive);
            Rod(r, "LegR", hub, new Vector3(0f, 0.02f, -0.75f) * spread, 0.045f, _olive);
            foreach (Vector3 foot in new[] { new Vector3(-0.45f, 0f, 0.55f), new Vector3(0.45f, 0f, 0.55f), new Vector3(0f, 0f, -0.75f) })
                Part(r, PrimitiveType.Cylinder, "Foot", foot * spread + Vector3.up * 0.015f, new Vector3(0.09f, 0.015f, 0.09f), _steel);
            Rod(r, "Post", hub, new Vector3(0f, pivotY, 0f), 0.065f, _steel);
        }

        static void Pedestal(Transform r)
        {
            Part(r, PrimitiveType.Cylinder, "BasePlate", new Vector3(0f, 0.03f, 0f), new Vector3(0.6f, 0.03f, 0.6f), _steel);
            Part(r, PrimitiveType.Cylinder, "Post", new Vector3(0f, 0.42f, 0f), new Vector3(0.13f, 0.38f, 0.13f), _olive);
            Part(r, PrimitiveType.Cylinder, "Collar", new Vector3(0f, 0.78f, 0f), new Vector3(0.18f, 0.03f, 0.18f), _steel);
            // 탄약 상자 (밑동 옆) — 급탄 벨트가 총으로
            Part(r, PrimitiveType.Cube, "AmmoBox", new Vector3(-0.42f, 0.2f, 0.05f), new Vector3(0.32f, 0.36f, 0.42f), _olive);
            Part(r, PrimitiveType.Cube, "AmmoLid", new Vector3(-0.42f, 0.39f, 0.05f), new Vector3(0.34f, 0.03f, 0.44f), _dark);
        }

        static void HeavyMG(Transform yaw, Transform gun, out Vector3 muzzle, out Vector3 gripR, out Vector3 gripL, out Renderer glow)
        {
            Part(yaw, PrimitiveType.Cube, "Cradle", new Vector3(0f, 0.08f, 0f), new Vector3(0.16f, 0.12f, 0.3f), _steel);
            Part(gun, PrimitiveType.Cube, "Receiver", new Vector3(0f, 0f, -0.02f), new Vector3(0.2f, 0.22f, 0.8f), _dark);
            Part(gun, PrimitiveType.Cube, "TopCover", new Vector3(0f, 0.125f, -0.06f), new Vector3(0.18f, 0.035f, 0.5f), _steel);
            Tube(gun, "Jacket", 0f, 0f, 0.38f, 0.72f, 0.11f, _steel);
            for (int i = 0; i < 4; i++) Tube(gun, "JacketRib", 0f, 0f, 0.42f + i * 0.08f, 0.44f + i * 0.08f, 0.125f, _dark);
            Tube(gun, "Tube", 0f, 0f, 0.72f, 1.48f, 0.05f, _dark);
            Tube(gun, "FlashHider", 0f, 0f, 1.46f, 1.56f, 0.075f, _dark);
            glow = Tube(gun, "HeatGlow", 0f, 0f, 0.72f, 1.48f, 0.062f, _glow);
            Part(gun, PrimitiveType.Cube, "CarryHandle", new Vector3(0f, 0.09f, 0.62f), new Vector3(0.03f, 0.06f, 0.14f), _steel);
            Part(gun, PrimitiveType.Cube, "RearSight", new Vector3(0f, 0.17f, -0.3f), new Vector3(0.025f, 0.06f, 0.02f), _steel);
            Part(gun, PrimitiveType.Cube, "FrontSight", new Vector3(0f, 0.065f, 1.4f), new Vector3(0.02f, 0.05f, 0.02f), _steel);
            Part(gun, PrimitiveType.Cube, "AmmoCan", new Vector3(-0.21f, -0.07f, 0.02f), new Vector3(0.13f, 0.2f, 0.32f), _olive);
            Part(gun, PrimitiveType.Cube, "Belt", new Vector3(-0.125f, 0.03f, 0.02f), new Vector3(0.07f, 0.02f, 0.08f), _brass);
            // 뒤 손잡이 (세운 두 자루 + 받침판)
            Part(gun, PrimitiveType.Cube, "BackPlate", new Vector3(0f, 0f, -0.44f), new Vector3(0.3f, 0.07f, 0.04f), _steel);
            Part(gun, PrimitiveType.Cylinder, "SpadeR", new Vector3(0.13f, 0f, -0.47f), new Vector3(0.04f, 0.07f, 0.04f), _dark);
            Part(gun, PrimitiveType.Cylinder, "SpadeL", new Vector3(-0.13f, 0f, -0.47f), new Vector3(0.04f, 0.07f, 0.04f), _dark);
            Part(gun, PrimitiveType.Cube, "Trigger", new Vector3(0f, 0.005f, -0.47f), new Vector3(0.06f, 0.03f, 0.02f), _brass);
            muzzle = new Vector3(0f, 0f, 1.57f);
            gripR = new Vector3(0.13f, 0f, -0.47f);
            gripL = new Vector3(-0.13f, 0f, -0.47f);
        }

        static Transform Minigun(Transform yaw, Transform gun, out Vector3 muzzle, out Vector3 gripR, out Vector3 gripL, out Renderer glow)
        {
            // 요크 (U 자)
            Part(yaw, PrimitiveType.Cube, "YokeBase", new Vector3(0f, 0.03f, 0f), new Vector3(0.5f, 0.06f, 0.12f), _steel);
            Part(yaw, PrimitiveType.Cube, "YokeL", new Vector3(-0.22f, 0.17f, 0f), new Vector3(0.04f, 0.28f, 0.09f), _steel);
            Part(yaw, PrimitiveType.Cube, "YokeR", new Vector3(0.22f, 0.17f, 0f), new Vector3(0.04f, 0.28f, 0.09f), _steel);
            Tube(gun, "Trunnion", 0f, 0f, -0.02f, 0.02f, 0.06f, _steel);
            Part(gun, PrimitiveType.Cube, "Housing", new Vector3(0f, 0f, -0.04f), new Vector3(0.18f, 0.18f, 0.36f), _dark);
            Part(gun, PrimitiveType.Cylinder, "Motor", new Vector3(0.12f, -0.04f, -0.1f), new Vector3(0.08f, 0.06f, 0.08f), _steel, Quaternion.Euler(0f, 0f, 90f));
            Part(gun, PrimitiveType.Cube, "FeedChute", new Vector3(-0.14f, -0.1f, 0f), new Vector3(0.06f, 0.06f, 0.3f), _olive, Quaternion.Euler(0f, -10f, 20f));
            // 총열 묶음 (돈다)
            Transform spinner = Empty(gun, "Spinner", new Vector3(0f, 0f, 0.16f));
            for (int i = 0; i < 6; i++)
            {
                float a = i * 60f * Mathf.Deg2Rad;
                Tube(spinner, "Barrel", Mathf.Cos(a) * 0.045f, Mathf.Sin(a) * 0.045f, 0f, 0.76f, 0.028f, _dark);
            }
            Tube(spinner, "ClampRear", 0f, 0f, 0.13f, 0.15f, 0.15f, _steel);
            Tube(spinner, "ClampFront", 0f, 0f, 0.64f, 0.67f, 0.14f, _steel);
            Tube(spinner, "Hub", 0f, 0f, 0f, 0.7f, 0.03f, _steel);
            glow = Tube(gun, "HeatGlow", 0f, 0f, 0.3f, 0.9f, 0.135f, _glow);
            // 손잡이: 가로대 + 세운 두 자루
            Part(gun, PrimitiveType.Cube, "HandleBar", new Vector3(0f, -0.05f, -0.32f), new Vector3(0.5f, 0.03f, 0.03f), _steel);
            Part(gun, PrimitiveType.Cube, "HandleArmR", new Vector3(0.16f, -0.05f, -0.25f), new Vector3(0.14f, 0.03f, 0.12f), _steel, Quaternion.Euler(0f, -30f, 0f));
            Part(gun, PrimitiveType.Cube, "HandleArmL", new Vector3(-0.16f, -0.05f, -0.25f), new Vector3(0.14f, 0.03f, 0.12f), _steel, Quaternion.Euler(0f, 30f, 0f));
            Part(gun, PrimitiveType.Cylinder, "HandleR", new Vector3(0.23f, 0.02f, -0.33f), new Vector3(0.04f, 0.08f, 0.04f), _dark);
            Part(gun, PrimitiveType.Cylinder, "HandleL", new Vector3(-0.23f, 0.02f, -0.33f), new Vector3(0.04f, 0.08f, 0.04f), _dark);
            muzzle = new Vector3(0f, 0f, 0.95f);
            gripR = new Vector3(0.23f, 0.02f, -0.33f);
            gripL = new Vector3(-0.23f, 0.02f, -0.33f);
            return spinner;
        }

        static void Launcher(Transform yaw, Transform gun, out Vector3 muzzle, out Vector3 gripR, out Vector3 gripL, out Renderer glow)
        {
            Part(yaw, PrimitiveType.Cube, "Cradle", new Vector3(0f, 0.08f, 0f), new Vector3(0.18f, 0.12f, 0.3f), _steel);
            Part(gun, PrimitiveType.Cube, "Receiver", new Vector3(0f, 0f, -0.08f), new Vector3(0.26f, 0.26f, 0.62f), _olive);
            Part(gun, PrimitiveType.Cube, "FeedTray", new Vector3(0f, 0.15f, -0.05f), new Vector3(0.2f, 0.04f, 0.18f), _steel);
            Tube(gun, "Tube", 0f, 0f, 0.23f, 0.71f, 0.1f, _dark);
            Tube(gun, "Rib1", 0f, 0f, 0.3f, 0.32f, 0.12f, _steel);
            Tube(gun, "Rib2", 0f, 0f, 0.42f, 0.44f, 0.12f, _steel);
            Tube(gun, "MuzzleRing", 0f, 0f, 0.68f, 0.73f, 0.12f, _steel);
            glow = Tube(gun, "HeatGlow", 0f, 0f, 0.23f, 0.71f, 0.112f, _glow);
            Part(gun, PrimitiveType.Cube, "SightLeaf", new Vector3(0f, 0.2f, -0.1f), new Vector3(0.04f, 0.12f, 0.02f), _steel);
            Part(gun, PrimitiveType.Cube, "AmmoCan", new Vector3(-0.29f, -0.08f, -0.05f), new Vector3(0.22f, 0.28f, 0.36f), _olive);
            Part(gun, PrimitiveType.Cube, "AmmoLid", new Vector3(-0.29f, 0.07f, -0.05f), new Vector3(0.23f, 0.03f, 0.37f), _dark);
            for (int i = 0; i < 3; i++)
                Part(gun, PrimitiveType.Cylinder, "Round", new Vector3(-0.15f, 0.06f, -0.12f + i * 0.07f), new Vector3(0.045f, 0.035f, 0.045f), _brass, Quaternion.Euler(0f, 0f, 90f));
            Part(gun, PrimitiveType.Cube, "BackPlate", new Vector3(0f, 0f, -0.41f), new Vector3(0.32f, 0.07f, 0.04f), _steel);
            Part(gun, PrimitiveType.Cylinder, "SpadeR", new Vector3(0.14f, 0f, -0.44f), new Vector3(0.045f, 0.07f, 0.045f), _dark);
            Part(gun, PrimitiveType.Cylinder, "SpadeL", new Vector3(-0.14f, 0f, -0.44f), new Vector3(0.045f, 0.07f, 0.045f), _dark);
            muzzle = new Vector3(0f, 0f, 0.74f);
            gripR = new Vector3(0.14f, 0f, -0.44f);
            gripL = new Vector3(-0.14f, 0f, -0.44f);
        }
    }
}
