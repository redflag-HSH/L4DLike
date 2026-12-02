using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // FX 머티리얼 / 총 모델 프리팹 / WeaponData 에셋 / GameDatabase 를 생성한다.
    // WeaponData 는 처음 만들 때만 기본 스탯을 넣는다 (인스펙터 튜닝 보존). 강제 초기화는 메뉴 Reset Weapon Stats.
    public static class WeaponFactory
    {
        const string WeaponDataDir = DataDir + "/Weapons";
        const string WeaponPrefabDir = PrefabDir + "/Weapons";
        const string TextureDir = Generated + "/Textures";
        public const string DatabasePath = Root + "/Resources/L4DDatabase.asset";

        [MenuItem("L4DLike/Reset Weapon Stats", priority = 20)]
        public static void ResetWeaponStats() => BuildAll(true);

        public static GameDatabase BuildAll(bool resetStats = false)
        {
            EnsureFolder(Root + "/Resources");
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DatabasePath);
            if (db == null)
            {
                db = ScriptableObject.CreateInstance<GameDatabase>();
                AssetDatabase.CreateAsset(db, DatabasePath);
            }

            BuildFxMaterials(db);
            db.uiFont = AssetDatabase.LoadAssetAtPath<Font>(Root + "/Fonts/Freesentation-4Regular.ttf");
            db.uiFontTitle = AssetDatabase.LoadAssetAtPath<Font>(Root + "/Fonts/Freesentation-6SemiBold.ttf");
            db.uiFontBold = AssetDatabase.LoadAssetAtPath<Font>(Root + "/Fonts/Freesentation-8ExtraBold.ttf");

            Material metal = Mat("Gun_Metal", new Color(0.11f, 0.11f, 0.12f), 0.55f, 0.7f);
            Material polymer = Mat("Gun_Polymer", new Color(0.17f, 0.17f, 0.16f), 0.25f);
            Material wood = Mat("Gun_Wood", new Color(0.38f, 0.22f, 0.12f), 0.35f);
            Material tan = Mat("Gun_Tan", new Color(0.42f, 0.37f, 0.28f), 0.3f);
            Material flash = UnlitMat("MuzzleFlash", new Color(1f, 0.8f, 0.4f, 1f), false);

            // 권총 = GRAVE 18 REV (외부 에셋, 없으면 프리미티브)
            GameObject pistolModel = CharacterModelFactory.LoadOrBuildPistol(flash);
            db.pistol = Weapon("Pistol", resetStats, pistolModel != null ? pistolModel : BuildPistol(metal, polymer, flash), d =>
            {
                d.displayName = "권총";
                d.slot = WeaponSlot.Secondary; d.fireMode = FireMode.Semi;
                d.damage = 36f; d.range = 80f; d.falloffStart = 25f; d.minDamageScale = 0.6f;
                d.roundsPerMinute = 400f; d.magazineSize = 15; d.maxReserve = 45; d.infiniteReserve = false; // 예비탄 = 탄창 3개분 (2026-10-08, 이전 무한)
                d.reloadTime = 1.6f; d.drawTime = 0.3f;
                d.hipSpread = 1.8f; d.aimSpread = 0.7f; d.bloomPerShot = 0.6f; d.maxBloom = 3f; d.bloomRecovery = 7f;
                d.aimSmoothTime = 0.06f; d.maxAimSpeed = 1400f; d.sway = 0.4f; d.moveBobScale = 0.7f;
                d.recoilPitch = 2.4f; d.recoilYaw = 0.8f; d.cameraKick = 0.35f;
            });

            // 외부 에셋 총이 있으면 그것을 쓴다 (돌격소총 = GSR, SMG = TKB-19). 없으면 프리미티브
            GameObject smgModel = CharacterModelFactory.LoadOrBuildSmg(flash);
            GameObject rifleModel = CharacterModelFactory.LoadOrBuildRifle(flash);
            // 표시 이름 = 모델 이름 (2026-10-12 사용자 요청, 외부 모델이 없으면 분류 이름) — 모델에 묶인 규칙이라 매 빌드 넣는다
            string smgName = smgModel != null ? "TKB-19" : "SMG", rifleName = rifleModel != null ? "GSR" : "돌격소총";
            db.smg = Weapon("SMG", resetStats, smgModel != null ? smgModel : BuildSmg(metal, polymer, flash), d =>
            {
                d.displayName = smgName;
                d.slot = WeaponSlot.Primary; d.fireMode = FireMode.Auto;
                d.damage = 20f; d.range = 90f; d.falloffStart = 25f; d.minDamageScale = 0.5f; d.penetration = 1;
                d.roundsPerMinute = 900f; d.magazineSize = 50; d.maxReserve = 150;
                d.reloadTime = 2.5f; d.drawTime = 0.45f; // 위 탄창 교체 + 장전 손잡이 당김 (TKB-19, 2026-10-12 — 이전 2.2)
                d.hipSpread = 2.6f; d.aimSpread = 1.3f; d.bloomPerShot = 0.25f; d.maxBloom = 3f; d.bloomRecovery = 8f;
                d.aimSmoothTime = 0.09f; d.maxAimSpeed = 1000f; d.sway = 0.5f; d.moveBobScale = 0.9f;
                d.recoilPitch = 0.8f; d.recoilYaw = 0.6f; d.cameraKick = 0.18f;
            });

            db.smg.displayName = smgName;
            db.pumpShotgun = Weapon("PumpShotgun", resetStats, BuildShotgun(metal, wood, flash), d =>
            {
                d.displayName = "펌프 샷건";
                d.slot = WeaponSlot.Primary; d.fireMode = FireMode.Semi;
                d.damage = 22f; d.pellets = 10; d.range = 40f; d.falloffStart = 8f; d.minDamageScale = 0.25f; d.stagger = 1f;
                d.roundsPerMinute = 70f; d.magazineSize = 8; d.maxReserve = 24;
                d.shellReload = true; d.shellReloadTime = 0.45f; d.reloadTime = 0.45f; d.drawTime = 0.5f;
                d.hipSpread = 5.5f; d.aimSpread = 4.5f; d.bloomPerShot = 0f; d.maxBloom = 0f; d.bloomRecovery = 10f;
                d.aimSmoothTime = 0.16f; d.maxAimSpeed = 650f; d.sway = 0.7f; d.moveBobScale = 1.15f;
                d.recoilPitch = 7f; d.recoilYaw = 2f; d.cameraKick = 1.2f;
            });

            db.assaultRifle = Weapon("AssaultRifle", resetStats, rifleModel != null ? rifleModel : BuildRifle(metal, polymer, flash), d =>
            {
                d.displayName = rifleName;
                d.slot = WeaponSlot.Primary; d.fireMode = FireMode.Auto;
                d.damage = 33f; d.range = 150f; d.falloffStart = 60f; d.minDamageScale = 0.7f; d.penetration = 2;
                d.roundsPerMinute = 700f; d.magazineSize = 30; d.maxReserve = 90;
                d.reloadTime = 2.6f; d.drawTime = 0.5f; // 스피드 리로드(기존 탄창을 떨굼) + 장전 손잡이 당김 (GSR, 2026-10-11 — 이전 3.0 전술식, 그 전 2.3)
                d.hipSpread = 2.4f; d.aimSpread = 0.5f; d.bloomPerShot = 0.3f; d.maxBloom = 3.5f; d.bloomRecovery = 6f;
                d.aimSmoothTime = 0.14f; d.maxAimSpeed = 750f; d.sway = 0.65f; d.moveBobScale = 1.1f;
                d.recoilPitch = 1.3f; d.recoilYaw = 0.55f; d.cameraKick = 0.25f;
            });

            db.assaultRifle.displayName = rifleName;
            db.huntingRifle = Weapon("HuntingRifle", resetStats, BuildHuntingRifle(metal, tan, flash), d =>
            {
                d.displayName = "헌팅 라이플";
                d.slot = WeaponSlot.Primary; d.fireMode = FireMode.Semi;
                d.damage = 90f; d.range = 250f; d.falloffStart = 150f; d.minDamageScale = 0.85f; d.penetration = 5; d.stagger = 0.5f;
                d.roundsPerMinute = 240f; d.magazineSize = 15; d.maxReserve = 45;
                d.reloadTime = 3f; d.drawTime = 0.6f;
                d.hipSpread = 3.5f; d.aimSpread = 0.05f; d.bloomPerShot = 1f; d.maxBloom = 4f; d.bloomRecovery = 5f;
                d.aimSmoothTime = 0.22f; d.maxAimSpeed = 500f; d.sway = 0.8f; d.moveBobScale = 1.4f;
                d.recoilPitch = 5f; d.recoilYaw = 1f; d.cameraKick = 0.8f;
                d.scoped = true; d.scopeFov = 11f;
                d.steadyWhenStill = true; d.aimHoldStaminaDrain = 0.16f; // 저격소총: 가만히 있으면 흔들림·관성 없음, 대신 조준 중 팔 스테미나
            });

            // 벡터 (2026-10-11 새 무기, KRISS Vector .45 + 소음기): 아주 빠른 연사·낮은 반동·짧은 사거리, 총성이 작아 멀리 있는 좀비를 덜 부른다
            GameObject vectorModel = CharacterModelFactory.LoadOrBuildVector(flash);
            db.vector = vectorModel == null ? null : Weapon("Vector", resetStats, vectorModel, d =>
            {
                d.displayName = "벡터";
                d.slot = WeaponSlot.Primary; d.fireMode = FireMode.Auto;
                d.damage = 19f; d.range = 70f; d.falloffStart = 18f; d.minDamageScale = 0.45f; d.penetration = 1;
                d.roundsPerMinute = 1150f; d.magazineSize = 25; d.maxReserve = 75;
                d.reloadTime = 2.1f; d.drawTime = 0.4f;
                d.hipSpread = 2.3f; d.aimSpread = 1.1f; d.bloomPerShot = 0.18f; d.maxBloom = 2.6f; d.bloomRecovery = 9f;
                d.aimSmoothTime = 0.075f; d.maxAimSpeed = 1150f; d.sway = 0.45f; d.moveBobScale = 0.85f;
                d.recoilPitch = 0.55f; d.recoilYaw = 0.45f; d.cameraKick = 0.12f;
                d.noiseRadius = 14f; // 소음기 (기본 총성 35m)
            });

            // 근접무기 (보조 슬롯, 권총 대신. 탄약 없음, roundsPerMinute = 휘두르는 주기). 커먼은 한 방, 특수 감염자는 피해만큼
            Material axeRed = Mat("Melee_AxeRed", new Color(0.62f, 0.08f, 0.06f), 0.45f, 0.2f);
            Material grip = Mat("Melee_Grip", new Color(0.07f, 0.07f, 0.07f), 0.2f);
            Material bat = Mat("Melee_Bat", new Color(0.55f, 0.4f, 0.24f), 0.35f);
            Material blade = Mat("Melee_Blade", new Color(0.55f, 0.56f, 0.58f), 0.75f, 0.9f);
            db.fireAxe = Weapon("FireAxe", resetStats, BuildFireAxe(axeRed, wood, blade, grip), d =>
            {
                Melee(d, "소방 도끼", damage: 130f, swing: 1.0f, range: 2.25f, arc: 110f, hitDelay: 0.24f, maxTargets: 4);
                d.drawTime = 0.55f; d.aimSmoothTime = 0.13f; d.maxAimSpeed = 800f; d.moveBobScale = 0.85f; d.cameraKick = 0.6f;
            });
            db.baseballBat = Weapon("BaseballBat", resetStats, BuildBat(bat, grip), d =>
            {
                Melee(d, "야구방망이", damage: 100f, swing: 0.8f, range: 2.1f, arc: 125f, hitDelay: 0.19f, maxTargets: 6);
                d.drawTime = 0.45f; d.aimSmoothTime = 0.11f; d.maxAimSpeed = 900f; d.moveBobScale = 0.8f; d.cameraKick = 0.5f;
            });
            db.machete = Weapon("Machete", resetStats, BuildMachete(blade, grip), d =>
            {
                Melee(d, "마체테", damage: 80f, swing: 0.6f, range: 1.9f, arc: 95f, hitDelay: 0.13f, maxTargets: 3);
                d.drawTime = 0.35f; d.aimSmoothTime = 0.08f; d.maxAimSpeed = 1100f; d.moveBobScale = 0.7f; d.cameraKick = 0.35f;
            });

            // 조준경 눈 위치 (모델에 Scope 부품이 있는 총) + PiP 렌즈 머티리얼
            foreach (WeaponData d in new[] { db.pistol, db.smg, db.pumpShotgun, db.assaultRifle, db.huntingRifle, db.vector }) ApplyScope(d);
            ScopeLensMaterials(db);
            CasingFactory.BuildAll(db); // 탄피 메시·머티리얼 + 총마다 배출구 (모델 표면에서 매번 계산)

            // 총 정렬 = 오른쪽 어깨 관절 기준 (규칙이라 매번 덮어씀, GunAlignment)
            GunAlignment.Apply(db);
            ReloadPropFactory.BuildAll(db, false); // 장전 소품 (비어 있는 무기만 기본값)
            GearFactory.BuildAll(db, false);       // 인벤토리 장비 (처음 만들 때만 값)
            MountedGunFactory.BuildData(db, resetStats); // 거치 무기 데이터 (처음 만들 때만 스탯)
            db.survivorModels = CharacterModelFactory.LoadOrBuildSurvivorModels();

            EditorUtility.SetDirty(db);
            AssetDatabase.SaveAssets();
            return db;
        }

        // 무기 데이터·모델 연결만 다시 (씬 빌드 없이, 스탯은 그대로). invoke L4D.EditorTools.WeaponFactory.BuildAllNow
        public static string BuildAllNow()
        {
            GameDatabase db = BuildAll();
            AssetDatabase.SaveAssets();
            return string.Join(" ", db.Weapons.Where(d => d != null).Select(d => $"{d.name}={(d.modelPrefab != null ? d.modelPrefab.name : "-")}"));
        }

        // 탄약량 (2026-10-08 사용자 요청): 예비탄 = 탄창 3개분, 돌격소총 탄창 30발, 권총도 예비탄 유한
        //   권총 15/45 · SMG 50/150 · 샷건 8/24 · 소총 30/90 · 헌팅 15/45 (이전 15/∞ · 50/650 · 8/56 · 50/360 · 15/150)
        // 프리셋은 새로 만들 때만이라 기존 에셋에 같은 값을 넣는다. invoke L4D.EditorTools.WeaponFactory.ApplyAmmoNow (여러 번 불러도 안전)
        public const int ReserveMagazines = 3;

        public static string ApplyAmmoNow()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DatabasePath);
            var sb = new System.Text.StringBuilder();
            void Set(WeaponData d, int mag)
            {
                if (d == null) return;
                int reserve = mag * ReserveMagazines;
                sb.Append($"{d.name} {d.magazineSize}/{(d.infiniteReserve ? "∞" : d.maxReserve.ToString())}→{mag}/{reserve} ");
                d.magazineSize = mag;
                d.maxReserve = reserve;
                d.infiniteReserve = false;
                EditorUtility.SetDirty(d);
            }
            Set(db.pistol, 15);
            Set(db.smg, 50);
            Set(db.pumpShotgun, 8);
            Set(db.assaultRifle, 30);
            Set(db.huntingRifle, 15);
            AssetDatabase.SaveAssets();
            return sb.ToString();
        }

        // 저격소총 표시 (2026-10-10 팔 스테미나): 헌팅 라이플 = 가만히 있으면 흔들림·관성 없음, 조준 중 스테미나 초당 16%.
        // 프리셋은 새로 만들 때만이라 기존 에셋에 넣는다. invoke L4D.EditorTools.WeaponFactory.ApplySniperNow (여러 번 불러도 안전)
        public static string ApplySniperNow()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DatabasePath);
            if (db == null || db.huntingRifle == null) return "no hunting rifle";
            db.huntingRifle.steadyWhenStill = true;
            db.huntingRifle.aimHoldStaminaDrain = 0.16f;
            EditorUtility.SetDirty(db.huntingRifle);
            AssetDatabase.SaveAssets();
            return $"{db.huntingRifle.name}: steadyWhenStill={db.huntingRifle.steadyWhenStill} aimHoldStaminaDrain={db.huntingRifle.aimHoldStaminaDrain}";
        }

        // invoke L4D.EditorTools.WeaponFactory.ApplyScopesNow — 무기 빌드 없이 조준경 눈 위치만
        public static string ApplyScopesNow()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(DatabasePath);
            var sb = new System.Text.StringBuilder();
            ScopeLensMaterials(db);
            foreach (WeaponData d in new[] { db.pistol, db.smg, db.pumpShotgun, db.assaultRifle, db.huntingRifle })
            {
                ApplyScope(d);
                if (d != null && d.scoped) sb.Append($"{d.name}: eye {d.scopeEye:F3} fov {d.scopeFov} ");
            }
            AssetDatabase.SaveAssets();
            return sb.Length > 0 ? sb.ToString() : "no scoped weapons";
        }

        // 조준경 1인칭 시점의 눈 = 모델의 Scope 부품 뒤 끝에서 8cm 뒤, 조준경 축 위 (모델이 바뀌어도 맞게 매번 계산).
        // 처음 계산할 때만 조준경 무기로 지정 — 이후 인스펙터에서 끈 값은 유지
        // 조준경 PiP 렌즈 머티리얼 (에셋으로 만들어 빌드에 셰이더 변형이 들어가게): 렌즈 = Unlit 불투명, 십자선 = Unlit 반투명, 둘 다 양면
        static void ScopeLensMaterials(GameDatabase db)
        {
            Material lens = UnlitMat("Scope_Lens", Color.white, false);
            Material reticle = UnlitMat("Scope_Reticle", Color.white, true);
            foreach (Material m in new[] { lens, reticle })
            {
                m.SetFloat("_Cull", 0f);
                EditorUtility.SetDirty(m);
            }
            db.scopeLensMaterial = lens;
            db.scopeReticleMaterial = reticle;
            EditorUtility.SetDirty(db);
        }

        static void ApplyScope(WeaponData d)
        {
            if (d == null || d.modelPrefab == null) return;
            Transform root = d.modelPrefab.transform;
            Transform scope = null;
            foreach (Transform t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == "Scope") { scope = t; break; }
            var mf = scope != null ? scope.GetComponent<MeshFilter>() : null;
            if (mf == null || mf.sharedMesh == null) return;
            Matrix4x4 m = root.worldToLocalMatrix * scope.localToWorldMatrix;
            Bounds mb = mf.sharedMesh.bounds;
            var b = new Bounds(m.MultiplyPoint3x4(mb.center), Vector3.zero);
            for (int i = 0; i < 8; i++)
                b.Encapsulate(m.MultiplyPoint3x4(mb.center + Vector3.Scale(mb.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1))));
            bool first = d.scopeEye == Vector3.zero;
            d.scopeEye = new Vector3(b.center.x, b.center.y, b.min.z - 0.08f);
            // PiP 렌즈: 뒤끝 = 렌즈 원판, 앞끝 = 조준경 카메라, 반지름 = 원통 단면
            d.scopeRear = new Vector3(b.center.x, b.center.y, b.min.z);
            d.scopeFront = new Vector3(b.center.x, b.center.y, b.max.z);
            d.scopeLensRadius = Mathf.Min(b.extents.x, b.extents.y);
            if (first) d.scoped = true;
            EditorUtility.SetDirty(d);
        }

        static void Melee(WeaponData d, string name, float damage, float swing, float range, float arc, float hitDelay, int maxTargets)
        {
            d.displayName = name;
            d.slot = WeaponSlot.Secondary; d.fireMode = FireMode.Auto; d.melee = true;
            d.damage = damage; d.range = 50f; d.falloffStart = 50f; d.minDamageScale = 1f; d.stagger = 1f; d.penetration = 0;
            d.roundsPerMinute = 60f / swing; d.magazineSize = 0; d.maxReserve = 0; d.infiniteReserve = true; d.reloadTime = 0f;
            d.meleeRange = range; d.meleeArc = arc; d.meleeHitDelay = hitDelay; d.meleeMaxTargets = maxTargets;
            d.hipSpread = 0.6f; d.aimSpread = 0.4f; d.bloomPerShot = 0f; d.maxBloom = 0f; d.bloomRecovery = 10f;
            d.sway = 0.5f; d.recoilPitch = 0f; d.recoilYaw = 0f;
        }

        static WeaponData Weapon(string id, bool reset, GameObject model, Action<WeaponData> preset)
        {
            EnsureFolder(WeaponDataDir);
            string path = $"{WeaponDataDir}/{id}.asset";
            var data = AssetDatabase.LoadAssetAtPath<WeaponData>(path);
            bool created = data == null;
            if (created)
            {
                data = ScriptableObject.CreateInstance<WeaponData>();
                AssetDatabase.CreateAsset(data, path);
            }
            if (created || reset) preset(data);
            data.modelPrefab = model;
            EditorUtility.SetDirty(data);
            return data;
        }

        // ---------------- FX ----------------

        static void BuildFxMaterials(GameDatabase db)
        {
            EnsureFolder(TextureDir);
            string texPath = TextureDir + "/SoftDot.png";
            if (!File.Exists(texPath))
            {
                const int size = 64;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                float c = (size - 1) * 0.5f;
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Mathf.Sqrt((x - c) * (x - c) + (y - c) * (y - c)) / c;
                    float a = Mathf.Clamp01(1f - d);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
                File.WriteAllBytes(texPath, tex.EncodeToPNG());
                AssetDatabase.ImportAsset(texPath);
                var importer = (TextureImporter)AssetImporter.GetAtPath(texPath);
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.mipmapEnabled = false;
                importer.SaveAndReimport();
            }
            var softDot = AssetDatabase.LoadAssetAtPath<Texture2D>(texPath);

            db.particleMaterial = ParticleMat("FX_Particle", softDot);
            db.tracerMaterial = ParticleMat("FX_Tracer", null);
        }

        static Material ParticleMat(string name, Texture2D tex)
        {
            EnsureFolder(MaterialDir);
            string path = $"{MaterialDir}/{name}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetTexture("_BaseMap", tex);
            mat.SetColor("_BaseColor", Color.white);
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f);
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // ---------------- Models (+Z = 총구 방향, 원점 = 개머리/손잡이 기준) ----------------

        static GameObject SavePrefab(GameObject root, string id)
        {
            EnsureFolder(WeaponPrefabDir);
            string path = $"{WeaponPrefabDir}/{id}.prefab";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return prefab;
        }

        static WeaponModel Rig(GameObject root, Vector3 muzzle, Vector3 gripR, Vector3 gripL, Material flashMat)
        {
            var m = root.AddComponent<WeaponModel>();
            m.muzzle = Empty(root.transform, "Muzzle", muzzle);
            m.gripRight = Empty(root.transform, "GripR", gripR);
            m.gripLeft = Empty(root.transform, "GripL", gripL);
            GameObject f = Part(m.muzzle, PrimitiveType.Sphere, "Flash", new Vector3(0f, 0f, 0.06f), Vector3.one * 0.18f, flashMat);
            f.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m.flash = f;
            var lightGo = new GameObject("FlashLight");
            lightGo.transform.SetParent(m.muzzle, false);
            lightGo.transform.localPosition = new Vector3(0f, 0f, 0.1f);
            var l = lightGo.AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 5f;
            l.intensity = 3f;
            l.color = new Color(1f, 0.75f, 0.45f);
            l.shadows = LightShadows.None;
            m.flashLight = l;
            return m;
        }

        static GameObject BuildPistol(Material metal, Material polymer, Material flash)
        {
            var root = new GameObject("Pistol");
            Part(root.transform, PrimitiveType.Cube, "Slide", new Vector3(0f, 0.02f, 0.1f), new Vector3(0.035f, 0.045f, 0.2f), metal);
            Part(root.transform, PrimitiveType.Cube, "Grip", new Vector3(0f, -0.045f, 0.035f), new Vector3(0.032f, 0.1f, 0.05f), polymer, Quaternion.Euler(-15f, 0f, 0f));
            Rig(root, new Vector3(0f, 0.02f, 0.21f), new Vector3(0.005f, -0.05f, 0.03f), new Vector3(-0.01f, -0.06f, 0.045f), flash);
            return SavePrefab(root, "Pistol");
        }

        static GameObject BuildSmg(Material metal, Material polymer, Material flash)
        {
            var root = new GameObject("SMG");
            Part(root.transform, PrimitiveType.Cube, "Body", new Vector3(0f, 0f, 0.14f), new Vector3(0.05f, 0.08f, 0.28f), metal);
            Part(root.transform, PrimitiveType.Cylinder, "Barrel", new Vector3(0f, 0.01f, 0.31f), new Vector3(0.022f, 0.04f, 0.022f), metal, Quaternion.Euler(90f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Grip", new Vector3(0f, -0.075f, 0.1f), new Vector3(0.035f, 0.1f, 0.045f), polymer, Quaternion.Euler(-10f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Mag", new Vector3(0f, -0.1f, 0.15f), new Vector3(0.03f, 0.14f, 0.035f), polymer);
            Part(root.transform, PrimitiveType.Cube, "Stock", new Vector3(0f, -0.005f, -0.04f), new Vector3(0.03f, 0.05f, 0.1f), polymer);
            Rig(root, new Vector3(0f, 0.01f, 0.36f), new Vector3(0.005f, -0.07f, 0.1f), new Vector3(-0.01f, -0.03f, 0.24f), flash);
            return SavePrefab(root, "SMG");
        }

        static GameObject BuildShotgun(Material metal, Material wood, Material flash)
        {
            var root = new GameObject("PumpShotgun");
            Part(root.transform, PrimitiveType.Cube, "Stock", new Vector3(0f, -0.03f, 0.08f), new Vector3(0.045f, 0.09f, 0.22f), wood, Quaternion.Euler(6f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Receiver", new Vector3(0f, 0f, 0.3f), new Vector3(0.05f, 0.075f, 0.2f), metal);
            Part(root.transform, PrimitiveType.Cylinder, "Barrel", new Vector3(0f, 0.015f, 0.64f), new Vector3(0.028f, 0.25f, 0.028f), metal, Quaternion.Euler(90f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cylinder, "Tube", new Vector3(0f, -0.02f, 0.58f), new Vector3(0.026f, 0.2f, 0.026f), metal, Quaternion.Euler(90f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Pump", new Vector3(0f, -0.025f, 0.55f), new Vector3(0.045f, 0.045f, 0.16f), wood);
            Rig(root, new Vector3(0f, 0.015f, 0.9f), new Vector3(0.005f, -0.06f, 0.2f), new Vector3(-0.01f, -0.035f, 0.55f), flash);
            return SavePrefab(root, "PumpShotgun");
        }

        static GameObject BuildRifle(Material metal, Material polymer, Material flash)
        {
            var root = new GameObject("AssaultRifle");
            Part(root.transform, PrimitiveType.Cube, "Stock", new Vector3(0f, -0.02f, 0.07f), new Vector3(0.04f, 0.08f, 0.2f), polymer);
            Part(root.transform, PrimitiveType.Cube, "Receiver", new Vector3(0f, 0f, 0.3f), new Vector3(0.05f, 0.085f, 0.3f), metal);
            Part(root.transform, PrimitiveType.Cube, "Handguard", new Vector3(0f, 0.005f, 0.58f), new Vector3(0.055f, 0.06f, 0.26f), polymer);
            Part(root.transform, PrimitiveType.Cylinder, "Barrel", new Vector3(0f, 0.01f, 0.8f), new Vector3(0.018f, 0.1f, 0.018f), metal, Quaternion.Euler(90f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Mag", new Vector3(0f, -0.1f, 0.35f), new Vector3(0.032f, 0.14f, 0.055f), metal, Quaternion.Euler(12f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Grip", new Vector3(0f, -0.07f, 0.22f), new Vector3(0.033f, 0.09f, 0.04f), polymer, Quaternion.Euler(-15f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Handle", new Vector3(0f, 0.065f, 0.3f), new Vector3(0.02f, 0.04f, 0.14f), metal);
            Rig(root, new Vector3(0f, 0.01f, 0.9f), new Vector3(0.005f, -0.07f, 0.22f), new Vector3(-0.01f, -0.035f, 0.58f), flash);
            return SavePrefab(root, "AssaultRifle");
        }

        // ---------------- 근접무기 (+Z = 무기 끝, 원점 = 자루 끝) ----------------

        static WeaponModel MeleeRig(GameObject root, Vector3 tip, Vector3 gripR, Vector3? gripL)
        {
            var m = root.AddComponent<WeaponModel>();
            m.muzzle = Empty(root.transform, "Tip", tip);
            m.gripRight = Empty(root.transform, "GripR", gripR);
            if (gripL.HasValue) m.gripLeft = Empty(root.transform, "GripL", gripL.Value);
            return m;
        }

        static GameObject BuildFireAxe(Material red, Material wood, Material blade, Material grip)
        {
            var root = new GameObject("FireAxe");
            Part(root.transform, PrimitiveType.Cube, "Handle", new Vector3(0f, 0f, 0.42f), new Vector3(0.032f, 0.04f, 0.84f), wood);
            Part(root.transform, PrimitiveType.Cube, "Grip", new Vector3(0f, 0f, 0.08f), new Vector3(0.038f, 0.046f, 0.16f), grip);
            Part(root.transform, PrimitiveType.Cube, "Head", new Vector3(0f, 0.01f, 0.8f), new Vector3(0.04f, 0.07f, 0.09f), red);
            Part(root.transform, PrimitiveType.Cube, "Blade", new Vector3(0f, 0.1f, 0.8f), new Vector3(0.012f, 0.13f, 0.12f), red);
            Part(root.transform, PrimitiveType.Cube, "Edge", new Vector3(0f, 0.17f, 0.8f), new Vector3(0.008f, 0.02f, 0.14f), blade);
            Part(root.transform, PrimitiveType.Cube, "Pick", new Vector3(0f, -0.08f, 0.8f), new Vector3(0.022f, 0.11f, 0.03f), red, Quaternion.Euler(-12f, 0f, 0f));
            MeleeRig(root, new Vector3(0f, 0.1f, 0.82f), new Vector3(0f, 0f, 0.07f), new Vector3(0f, 0f, 0.26f));
            return SavePrefab(root, "FireAxe");
        }

        static GameObject BuildBat(Material bat, Material grip)
        {
            var root = new GameObject("BaseballBat");
            Quaternion along = Quaternion.Euler(90f, 0f, 0f); // 실린더 Y축 → +Z
            Part(root.transform, PrimitiveType.Cylinder, "Knob", new Vector3(0f, 0f, 0.01f), new Vector3(0.045f, 0.01f, 0.045f), bat, along);
            Part(root.transform, PrimitiveType.Cylinder, "Handle", new Vector3(0f, 0f, 0.17f), new Vector3(0.03f, 0.16f, 0.03f), grip, along);
            Part(root.transform, PrimitiveType.Cylinder, "Taper", new Vector3(0f, 0f, 0.42f), new Vector3(0.045f, 0.1f, 0.045f), bat, along);
            Part(root.transform, PrimitiveType.Cylinder, "Barrel", new Vector3(0f, 0f, 0.66f), new Vector3(0.066f, 0.16f, 0.066f), bat, along);
            Part(root.transform, PrimitiveType.Sphere, "End", new Vector3(0f, 0f, 0.82f), new Vector3(0.066f, 0.066f, 0.03f), bat);
            MeleeRig(root, new Vector3(0f, 0f, 0.82f), new Vector3(0f, 0f, 0.07f), new Vector3(0f, 0f, 0.18f));
            return SavePrefab(root, "BaseballBat");
        }

        static GameObject BuildMachete(Material blade, Material grip)
        {
            var root = new GameObject("Machete");
            Part(root.transform, PrimitiveType.Cube, "Handle", new Vector3(0f, 0f, 0.07f), new Vector3(0.026f, 0.034f, 0.14f), grip);
            Part(root.transform, PrimitiveType.Cube, "Guard", new Vector3(0f, -0.005f, 0.145f), new Vector3(0.03f, 0.05f, 0.012f), grip);
            Part(root.transform, PrimitiveType.Cube, "Blade", new Vector3(0f, 0.01f, 0.36f), new Vector3(0.004f, 0.055f, 0.42f), blade);
            Part(root.transform, PrimitiveType.Cube, "Tip", new Vector3(0f, 0.022f, 0.585f), new Vector3(0.004f, 0.04f, 0.05f), blade, Quaternion.Euler(30f, 0f, 0f));
            MeleeRig(root, new Vector3(0f, 0.01f, 0.6f), new Vector3(0f, 0f, 0.06f), null);
            return SavePrefab(root, "Machete");
        }

        static GameObject BuildHuntingRifle(Material metal, Material tan, Material flash)
        {
            var root = new GameObject("HuntingRifle");
            Part(root.transform, PrimitiveType.Cube, "Stock", new Vector3(0f, -0.03f, 0.25f), new Vector3(0.05f, 0.085f, 0.55f), tan);
            Part(root.transform, PrimitiveType.Cylinder, "Barrel", new Vector3(0f, 0.02f, 0.78f), new Vector3(0.022f, 0.28f, 0.022f), metal, Quaternion.Euler(90f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cylinder, "Scope", new Vector3(0f, 0.085f, 0.36f), new Vector3(0.04f, 0.16f, 0.04f), metal, Quaternion.Euler(90f, 0f, 0f));
            Part(root.transform, PrimitiveType.Cube, "Mag", new Vector3(0f, -0.085f, 0.36f), new Vector3(0.03f, 0.06f, 0.07f), metal);
            Rig(root, new Vector3(0f, 0.02f, 1.07f), new Vector3(0.005f, -0.06f, 0.2f), new Vector3(-0.01f, -0.04f, 0.6f), flash);
            return SavePrefab(root, "HuntingRifle");
        }
    }
}
