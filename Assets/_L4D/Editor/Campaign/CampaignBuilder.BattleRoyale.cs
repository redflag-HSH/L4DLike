using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using static L4D.EditorTools.L4DBuildUtil;

namespace L4D.EditorTools
{
    // PVP 배틀로얄 (2026-10-10): 오픈 미션 "외곽 농촌 지대"의 지형·거점을 그대로 짓고 미션 요소(목표·헬기·둥지·캠프·힌트·출발 구역)를 걷어낸 뒤
    //   전리품(집 안 + 들판 보급 상자, 모두 1회), 시작 지점 후보, 자기장 컨트롤러(BattleRoyale), 미니맵을 넣는다.
    //   감염자는 배회 구역에 미리 깐 무리만 (디렉터는 켜지 않는다 → 호드·특수 없음).
    public static partial class CampaignBuilder
    {
        [MenuItem("L4DLike/Build Battle Royale (PVP)", priority = 7)]
        public static void BuildBattleRoyale()
        {
            _rng = new System.Random(77);
            _terrainAsset = "L4D_BattleRoyale_TerrainData";
            // 면적 약 3배 (2026-10-11): 플레이 영역 ±140 → ±245m, 지형 540m, 높이·칠 해상도 두 배. 가운데는 오픈 미션 지도 그대로 + 바깥 고리 거점
            SetFieldSize(270f, 245f, 513, 1024, true);
            GameDatabase db = L4DSceneBuilder.BeginScene(out Scene scene);
            _sounds = db.sounds;
            var c = new Ctx
            {
                level = new GameObject("Level").transform,
                dyn = new GameObject("Dynamic").transform,
                events = new GameObject("Events").transform,
                reverb = new GameObject("ReverbZones").transform,
                db = db,
                m = CreateMats(),
            };
            OpenFieldLevel(c);
            StripMission(c);
            OneShotLoot();

            L4DSceneBuilder.BakeNavMesh(c.level.gameObject, "L4D_BattleRoyale_NavMesh", 0.25f);
            ValidateRoute("BattleRoyale", c.flow);
            OpenFieldSpawnZones();
            BattleRoyaleOuterZones();
            SpawnZoneBuilder.Validate("BattleRoyale", c.playerStart);
            L4DSceneBuilder.BuildActors(db, c.playerStart, c.playerYaw, true);

            int loot = BattleRoyaleLoot(c);
            // 편집 모드에서 방금 만든 콜라이더는 동기화해야 레이캐스트에 걸린다 (시작 지점·미니맵)
            Physics.SyncTransforms();
            BattleRoyale br = BattleRoyaleController(c, out int spawns);
            br.minimap = BakeMinimap(br);
            Debug.Log($"[L4D] BattleRoyale minimap: {_minimapInfo}");

            // 게임 흐름: 전멸 판정은 배틀로얄이 한다 (마지막 1명), 결과 화면 10초 뒤 새 라운드
            var flow = Object.FindAnyObjectByType<GameFlow>();
            flow.failWhenAllDown = false;
            flow.restartDelay = 10f;
            Object.FindAnyObjectByType<HUD>().gameObject.AddComponent<BattleRoyaleHUD>();
            var director = Object.FindAnyObjectByType<AIDirector>();
            director.autoActivate = false;
            director.prePopulation = 44;

            Debug.Log($"[L4D] BattleRoyale: 전리품 {loot}개 추가, 시작 지점 후보 {spawns}곳, 자기장 {br.phases.Length}단계");
            L4DSceneBuilder.SaveScene(scene, L4DSceneBuilder.BattleRoyalePath);
        }

        // 오픈 미션 요소 걷어내기 (목표 장치의 모양은 그대로 둔다 — 지형지물)
        static void StripMission(Ctx c)
        {
            void Kill<T>() where T : Component
            {
                foreach (T t in Object.FindObjectsByType<T>(FindObjectsInactive.Include))
                    if (t != null) Object.DestroyImmediate(t.gameObject);
            }
            foreach (MissionObjective o in Object.FindObjectsByType<MissionObjective>(FindObjectsInactive.Include))
                if (o.activeVisual != null) Object.DestroyImmediate(o.activeVisual);
            foreach (FinaleController f in Object.FindObjectsByType<FinaleController>(FindObjectsInactive.Include))
                if (f.rescueVehicle != null) Object.DestroyImmediate(f.rescueVehicle.gameObject);
            Kill<MissionObjective>();
            Kill<OpenMission>();
            Kill<FinaleRadio>();
            Kill<RescueZone>();
            Kill<FinaleController>();
            Kill<ZombieNest>();
            Kill<HumanCamp>();
            Kill<HintZone>();
            Kill<SaferoomExit>();
        }

        // 거점에 원래 있던 보급도 1회용으로 (무기 테이블 = 1자루씩, 탄약 더미 = 2번)
        static void OneShotLoot()
        {
            foreach (WeaponPickup w in Object.FindObjectsByType<WeaponPickup>(FindObjectsInactive.Include)) w.count = 1;
            foreach (ItemPickup i in Object.FindObjectsByType<ItemPickup>(FindObjectsInactive.Include)) i.count = 1;
            foreach (global::L4D.AmmoPile a in Object.FindObjectsByType<global::L4D.AmmoPile>(FindObjectsInactive.Include)) a.uses = 2;
        }

        // ---------------- Loot ----------------

        enum LootKind { Smg, Vector, Shotgun, Rifle, Hunting, Axe, Bat, Machete, Pills, Medkit, Ammo, ArmorLight, ArmorRig, ArmorPlate, ArmorHeavy, BeltAmmo }

        static readonly (LootKind kind, float weight)[] LootTable =
        {
            (LootKind.Smg, 14f), (LootKind.Vector, 9f), (LootKind.Shotgun, 14f), (LootKind.Rifle, 14f), (LootKind.Hunting, 7f),
            (LootKind.Axe, 3f), (LootKind.Bat, 3f), (LootKind.Machete, 3f),
            (LootKind.Pills, 12f), (LootKind.Medkit, 7f), (LootKind.Ammo, 16f),
            (LootKind.ArmorLight, 6f), (LootKind.ArmorRig, 5f), (LootKind.ArmorPlate, 4f), (LootKind.ArmorHeavy, 2f), (LootKind.BeltAmmo, 4f),
        };

        static LootKind RollLoot()
        {
            float sum = 0f;
            foreach (var e in LootTable) sum += e.weight;
            float r = Rand(0f, sum);
            foreach (var e in LootTable)
            {
                r -= e.weight;
                if (r <= 0f) return e.kind;
            }
            return LootKind.Pills;
        }

        // 전리품 하나 (로컬 pos = 바닥 높이). 무기·탄약·회복템·장비 모두 1회
        static void PlaceLoot(Transform parent, Ctx c, Vector3 local, float yaw, LootKind kind)
        {
            Transform t = Root(parent, "Loot", parent.TransformPoint(local), parent.eulerAngles.y + yaw);
            GameDatabase db = c.db;
            void Weapon(WeaponData w)
            {
                if (w == null) return;
                L4DSceneBuilder.Pickup(t, w, new Vector3(0f, 0.12f, 0f));
                t.GetComponentInChildren<WeaponPickup>().count = 1;
            }
            void Gear(string id)
            {
                GearData g = db.FindGear(id);
                if (g != null) GearFactory.Place(t, g, Vector3.zero, 90f);
            }
            switch (kind)
            {
                case LootKind.Smg: Weapon(db.smg); break;
                case LootKind.Vector: Weapon(db.vector != null ? db.vector : db.smg); break;
                case LootKind.Shotgun: Weapon(db.pumpShotgun); break;
                case LootKind.Rifle: Weapon(db.assaultRifle); break;
                case LootKind.Hunting: Weapon(db.huntingRifle); break;
                case LootKind.Axe: Weapon(db.fireAxe); break;
                case LootKind.Bat: Weapon(db.baseballBat); break;
                case LootKind.Machete: Weapon(db.machete); break;
                case LootKind.Pills: L4DSceneBuilder.Item(t, ItemType.Pills, Vector3.zero, 1); break;
                case LootKind.Medkit: L4DSceneBuilder.Item(t, ItemType.Medkit, Vector3.zero, 1); break;
                case LootKind.Ammo:
                    AmmoPile(t, c.m, Vector3.zero);
                    t.GetComponentInChildren<global::L4D.AmmoPile>().uses = 1;
                    break;
                case LootKind.ArmorLight: Gear("Armor_Light"); break;
                case LootKind.ArmorRig: Gear("Armor_AmmoRig"); break;
                case LootKind.ArmorPlate: Gear("Armor_Plate"); break;
                case LootKind.ArmorHeavy: Gear("Armor_Heavy"); break;
                case LootKind.BeltAmmo: Gear("Belt_Ammo"); break;
            }
        }

        // 집 안(구석 2곳) + 들판 보급 상자(상자 위 1~2개). 같은 시드라 매번 같은 배치
        static int BattleRoyaleLoot(Ctx c)
        {
            Transform root = new GameObject("BRLoot").transform;
            root.SetParent(c.dyn, false);
            int n = 0;
            foreach ((Transform house, float w, float d) in _houses)
            {
                if (house == null) continue;
                float ix = w * 0.5f - 1.1f, iz = d * 0.5f - 1.1f;
                // 문(+z) 반대쪽 두 구석
                Vector3[] corners = { new Vector3(-ix, 0.1f, -iz), new Vector3(ix, 0.1f, -iz), new Vector3(-ix, 0.1f, iz * 0.2f) };
                int count = w * d > 90f ? 3 : 2;
                for (int i = 0; i < count; i++)
                {
                    PlaceLoot(house, c, corners[i], Rand(0f, 360f), RollLoot());
                    n++;
                }
            }

            // 들판 보급 상자: 플레이 영역 곳곳 (도로·거점·밭 밖, 서로 18m 이상)
            Material crate = Mat("BR_SupplyCrate", new Color(0.32f, 0.36f, 0.22f));
            Material band = Mat("BR_SupplyBand", new Color(0.75f, 0.62f, 0.2f));
            var spots = new List<Vector2>();
            for (int i = 0; i < 5000 && spots.Count < 75; i++)
            {
                float x = Rand(-PlayHalf + 8f, PlayHalf - 8f), z = Rand(-PlayHalf + 8f, PlayHalf - 8f);
                if (!FreeSpot(x, z, 3f)) continue;
                var p = new Vector2(x, z);
                bool near = false;
                foreach (Vector2 q in spots)
                    if (Vector2.Distance(p, q) < 18f) near = true;
                if (near) continue;
                Vector3 g = G(x, z);
                if (!NavMesh.SamplePosition(g, out NavMeshHit hit, 1.5f, NavMesh.AllAreas)) continue;
                spots.Add(p);
                Transform box = Root(root, "SupplyCrate", hit.position, Rand(0f, 360f));
                Box(box, "Crate", new Vector3(0f, 0.3f, 0f), new Vector3(1.3f, 0.6f, 0.9f), crate);
                Part(box, PrimitiveType.Cube, "Band", new Vector3(0f, 0.3f, 0f), new Vector3(1.32f, 0.12f, 0.92f), band);
                int items = Rand(0f, 1f) < 0.45f ? 2 : 1;
                for (int k = 0; k < items; k++)
                {
                    PlaceLoot(box, c, new Vector3(items == 1 ? 0f : (k == 0 ? -0.33f : 0.33f), 0.6f, 0f), 0f, RollLoot());
                    n++;
                }
            }
            return n;
        }

        // ---------------- Controller ----------------

        static BattleRoyale BattleRoyaleController(Ctx c, out int spawnCount)
        {
            var go = new GameObject("[BattleRoyale]");
            var br = go.AddComponent<BattleRoyale>();
            br.playHalf = PlayHalf;
            br.mapMin = new Vector2(-PlayHalf, -PlayHalf);
            br.mapSize = PlayHalf * 2f;
            // 넓은 맵 자기장: 처음 원 = 맵 전체, 7단계 (약 8분)
            br.startRadius = PlayHalf * 1.45f;
            br.phases = new[]
            {
                new BattleRoyale.Phase { wait = 60f, shrink = 60f, radius = 210f, dps = 1f },
                new BattleRoyale.Phase { wait = 45f, shrink = 45f, radius = 130f, dps = 2f },
                new BattleRoyale.Phase { wait = 40f, shrink = 40f, radius = 80f, dps = 4f },
                new BattleRoyale.Phase { wait = 35f, shrink = 35f, radius = 45f, dps = 7f },
                new BattleRoyale.Phase { wait = 25f, shrink = 25f, radius = 22f, dps = 12f },
                new BattleRoyale.Phase { wait = 20f, shrink = 20f, radius = 9f, dps = 18f },
                new BattleRoyale.Phase { wait = 15f, shrink = 15f, radius = 4f, dps = 25f },
            };
            br.wallMaterial = ZoneWallMaterial();

            // 시작 지점 후보: 20m 격자에서 걸을 수 있는 땅(지붕·물체 위 아님, 맵 가운데까지 길이 이어짐)을 모아 서로 먼 16곳 (가장 먼 점 고르기)
            var grid = new List<Vector3>();
            var path = new NavMeshPath();
            NavMesh.SamplePosition(G(0f, 0f), out NavMeshHit center, 6f, NavMesh.AllAreas);
            for (float x = -PlayHalf + 14f; x <= PlayHalf - 14f; x += 28f)
            for (float z = -PlayHalf + 14f; z <= PlayHalf - 14f; z += 28f)
            {
                Vector3 top = new Vector3(x + Rand(-4f, 4f), 300f, z + Rand(-4f, 4f));
                if (!Physics.Raycast(top, Vector3.down, out RaycastHit hit, 600f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) continue;
                if (!(hit.collider is TerrainCollider)) continue;
                if (!NavMesh.SamplePosition(hit.point, out NavMeshHit nav, 1f, NavMesh.AllAreas)) continue;
                if (!NavMesh.CalculatePath(nav.position, center.position, NavMesh.AllAreas, path) || path.status != NavMeshPathStatus.PathComplete) continue;
                grid.Add(nav.position);
            }
            var picked = new List<Vector3>();
            if (grid.Count > 0) picked.Add(grid[(int)Rand(0f, grid.Count - 0.01f)]);
            while (picked.Count < 20 && picked.Count < grid.Count)
            {
                Vector3 best = Vector3.zero;
                float bestD = -1f;
                foreach (Vector3 p in grid)
                {
                    float d = float.MaxValue;
                    foreach (Vector3 q in picked) d = Mathf.Min(d, Vector3.Distance(p, q));
                    if (d > bestD)
                    {
                        bestD = d;
                        best = p;
                    }
                }
                picked.Add(best);
            }
            var points = new List<Transform>();
            Transform spawnRoot = Empty(go.transform, "SpawnPoints", Vector3.zero);
            for (int i = 0; i < picked.Count; i++)
            {
                Transform t = Empty(spawnRoot, $"Spawn{i:00}", Vector3.zero);
                t.position = picked[i] + Vector3.up * 0.05f;
                Vector3 toCenter = -new Vector3(picked[i].x, 0f, picked[i].z);
                t.rotation = toCenter.sqrMagnitude > 1f ? Quaternion.LookRotation(toCenter) : Quaternion.identity;
                points.Add(t);
            }
            br.spawnPoints = points.ToArray();
            spawnCount = points.Count;
            return br;
        }

        // 자기장 벽: URP Particles/Unlit 반투명(정점 알파로 위쪽이 흐려짐) + 세로 줄무늬, 양면
        static Material ZoneWallMaterial()
        {
            EnsureFolder(MaterialDir);
            string path = $"{MaterialDir}/BR_ZoneWall.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Particles/Unlit"));
                AssetDatabase.CreateAsset(mat, path);
            }
            mat.SetTexture("_BaseMap", StripeTexture());
            mat.SetColor("_BaseColor", new Color(0.35f, 0.62f, 1f, 0.42f));
            mat.SetFloat("_Surface", 1f);
            mat.SetFloat("_Blend", 0f); // Alpha
            mat.SetOverrideTag("RenderType", "Transparent");
            mat.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            mat.SetInt("_ZWrite", 0);
            mat.SetFloat("_Cull", 0f); // 안·밖 모두
            mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static Texture2D StripeTexture()
        {
            string dir = Generated + "/Textures";
            EnsureFolder(dir);
            string path = $"{dir}/BR_ZoneStripes.png";
            const int w = 64, h = 8;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w;
                float stripe = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(1f - Mathf.Abs(u - 0.25f) * 6f));
                tex.SetPixel(x, y, new Color(1f, 1f, 1f, 0.55f + 0.45f * stripe));
            }
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = TextureWrapMode.Repeat;
            imp.alphaIsTransparency = true;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ---------------- Minimap ----------------

        // 열린 배틀로얄 씬의 미니맵만 다시 굽는다 (씬 저장): invoke L4D.EditorTools.CampaignBuilder.BakeMinimapNow
        public static string BakeMinimapNow()
        {
            var br = Object.FindAnyObjectByType<BattleRoyale>();
            if (br == null) return "no BattleRoyale in scene";
            Physics.SyncTransforms();
            br.minimap = BakeMinimap(br);
            EditorUtility.SetDirty(br);
            UnityEditor.SceneManagement.EditorSceneManager.SaveScene(br.gameObject.scene);
            return $"minimap {AssetDatabase.GetAssetPath(br.minimap)} · {_minimapInfo}";
        }

        static string _minimapInfo;

        // 진단: 열린 씬 지형의 칠(레이어 무게)을 "x,z" 에서
        public static string ProbeTerrainAlpha(string arg)
        {
            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            if (terrain == null) return "no terrain";
            string[] a = arg.Split(',');
            float x = float.Parse(a[0], System.Globalization.CultureInfo.InvariantCulture), z = float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture);
            TerrainData td = terrain.terrainData;
            Vector3 tp = terrain.transform.position;
            int ax = Mathf.Clamp(Mathf.RoundToInt((x - tp.x) / td.size.x * (td.alphamapWidth - 1)), 0, td.alphamapWidth - 1);
            int az = Mathf.Clamp(Mathf.RoundToInt((z - tp.z) / td.size.z * (td.alphamapHeight - 1)), 0, td.alphamapHeight - 1);
            float[,,] w = td.GetAlphamaps(ax, az, 1, 1);
            var sb = new System.Text.StringBuilder($"td={td.name} res={td.alphamapWidth}x{td.alphamapHeight} layers={td.alphamapLayers} textures={td.alphamapTextureCount} at ({ax},{az}):");
            for (int l = 0; l < td.alphamapLayers; l++) sb.Append($" {w[0, 0, l]:F2}");
            return sb.ToString();
        }

        static Texture2D BakeMinimap(BattleRoyale br) => BakeMinimap(br.mapMin, br.mapSize, "BR_Minimap");

        // 위에서 본 지도 (CPU, 256²): 위에서 레이를 쏴 맞은 곳의 색 — 지형은 칠한 레이어 색, 물체는 머티리얼 색.
        // 지형이 있으면 언덕 음영, 없으면(데스매치 맵) 높을수록 밝게 (지붕·컨테이너가 바닥과 구별되게). mapMin~mapMin+mapSize 정사각형
        static Texture2D BakeMinimap(Vector2 mapMin, float mapSize, string fileName)
        {
            const int n = 256;
            Terrain terrain = Object.FindAnyObjectByType<Terrain>();
            TerrainData td = terrain != null ? terrain.terrainData : null;
            float H(float x, float z) => terrain.SampleHeight(new Vector3(x, 0f, z)) + terrain.transform.position.y;
            float[,,] alpha = td != null ? td.GetAlphamaps(0, 0, td.alphamapWidth, td.alphamapHeight) : null;
            Color[] layerColors = new Color[td != null ? td.terrainLayers.Length : 0];
            for (int i = 0; i < layerColors.Length; i++)
            {
                Texture2D lt = td.terrainLayers[i].diffuseTexture;
                layerColors[i] = lt != null && lt.isReadable ? Average(lt) : LayerFallback(i);
            }
            var px = new Color[n * n];
            Vector3 tpos = terrain != null ? terrain.transform.position : Vector3.zero;
            int objects = 0;
            var dominant = new int[layerColors.Length];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float wx = mapMin.x + (x + 0.5f) / n * mapSize, wz = mapMin.y + (y + 0.5f) / n * mapSize;
                bool hitAny = Physics.Raycast(new Vector3(wx, 300f, wz), Vector3.down, out RaycastHit hit, 600f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
                Color col;
                float shade = 1f;
                if (hitAny && !(hit.collider is TerrainCollider))
                {
                    var r = hit.collider.GetComponent<Renderer>();
                    Material m = r != null && r.enabled ? r.sharedMaterial : null;
                    col = m != null && m.HasProperty("_BaseColor") ? m.GetColor("_BaseColor") : new Color(0.08f, 0.08f, 0.09f);
                    col *= 0.85f;
                    objects++;
                    if (td == null) shade = Mathf.Clamp(0.85f + hit.point.y * 0.07f, 0.85f, 1.45f);
                }
                else if (td != null)
                {
                    int ax = Mathf.Clamp(Mathf.RoundToInt((wx - tpos.x) / td.size.x * (td.alphamapWidth - 1)), 0, td.alphamapWidth - 1);
                    int az = Mathf.Clamp(Mathf.RoundToInt((wz - tpos.z) / td.size.z * (td.alphamapHeight - 1)), 0, td.alphamapHeight - 1);
                    col = Color.black;
                    int top = 0;
                    for (int l = 0; l < layerColors.Length; l++)
                    {
                        col += layerColors[l] * alpha[az, ax, l];
                        if (alpha[az, ax, l] > alpha[az, ax, top]) top = l;
                    }
                    dominant[top]++;
                }
                else col = new Color(0.05f, 0.05f, 0.06f); // 맵 밖
                // 언덕 음영 (북서쪽 빛): 법선 (-dx, 1, -dz) · 빛 (-1, 1, 1)
                if (td != null)
                {
                    float h0 = H(wx, wz), dx = H(wx + 1.5f, wz) - h0, dz = H(wx, wz + 1.5f) - h0;
                    shade = Mathf.Clamp(1f + (dx - dz) * 0.35f, 0.65f, 1.3f);
                }
                float lift = td == null && hitAny ? 0.08f : 0f; // 지형 없는 맵은 바닥이 어두운 아스팔트라 조금 밝게
                col = new Color(col.r * shade + lift, col.g * shade + lift, col.b * shade + lift, 1f);
                px[y * n + x] = col;
            }
            _minimapInfo = $"물체 {objects}px, 지형 레이어 {string.Join("/", dominant)}px, 색 {string.Join(" ", System.Array.ConvertAll(layerColors, c => ColorUtility.ToHtmlStringRGB(c)))}";
            var tex = new Texture2D(n, n, TextureFormat.RGB24, false);
            tex.SetPixels(px);
            tex.Apply();
            string dir = Generated + "/Textures";
            EnsureFolder(dir);
            string path = $"{dir}/{fileName}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.wrapMode = TextureWrapMode.Clamp;
            imp.mipmapEnabled = false;
            imp.textureCompression = TextureImporterCompression.Uncompressed;
            imp.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        static Color Average(Texture2D t)
        {
            Color sum = Color.black;
            Color[] p = t.GetPixels();
            foreach (Color c in p) sum += c;
            return sum / Mathf.Max(1, p.Length);
        }

        // 지형 레이어 순서: 풀 / 마른 풀 / 흙 / 아스팔트 (BuildTerrain)
        static Color LayerFallback(int i) => i switch
        {
            0 => new Color(0.26f, 0.32f, 0.16f),
            1 => new Color(0.42f, 0.38f, 0.22f),
            2 => new Color(0.36f, 0.29f, 0.21f),
            _ => new Color(0.2f, 0.2f, 0.21f),
        };
    }
}
