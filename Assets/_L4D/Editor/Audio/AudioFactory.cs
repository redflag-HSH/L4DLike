using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using static L4D.EditorTools.L4DBuildUtil;
using Debug = UnityEngine.Debug;
using Rng = L4D.EditorTools.Synth.Rng;
using S = L4D.EditorTools.SfxRecipes;
using M = L4D.EditorTools.MusicRecipes;

namespace L4D.EditorTools
{
    // 절차 합성한 효과음/음악을 Generated/Audio/*.wav 로 저장하고 SoundBank 와 WeaponData.sounds 를 채운다.
    // 씬 빌드는 없는 파일만 합성한다 (전체 합성 ~13초). 레시피를 고쳤으면 메뉴 Build Sounds 로 전부 다시 합성.
    // 합성은 시드 고정이라 매번 같은 결과가 나오고, 내용이 바뀐 파일만 다시 쓴다 (재임포트 최소화).
    // 소리 모양은 SfxRecipes/MusicRecipes, 재생 규칙(음량·거리·동시 재생)은 여기 Assign 에서 정한다.
    public static class AudioFactory
    {
        public const string AudioDir = Generated + "/Audio";
        public const string BankPath = DataDir + "/SoundBank.asset";

        static readonly Dictionary<string, string[]> Paths = new Dictionary<string, string[]>();
        static readonly List<string> Written = new List<string>();
        static bool _force;

        [MenuItem("L4DLike/Build Sounds", priority = 21)]
        public static void BuildMenu()
        {
            var db = AssetDatabase.LoadAssetAtPath<GameDatabase>(WeaponFactory.DatabasePath);
            if (db == null) db = WeaponFactory.BuildAll();
            BuildAll(db, true);
            AssetDatabase.SaveAssets();
        }

        // force = false 면 이미 있는 WAV 는 그대로 쓴다 (설정/뱅크만 갱신)
        public static SoundBank BuildAll(GameDatabase db, bool force = false)
        {
            var sw = Stopwatch.StartNew();
            _force = force;
            Paths.Clear();
            Written.Clear();
            GenerateAll();
            long synthMs = sw.ElapsedMilliseconds;
            ImportWritten();

            var bank = AssetDatabase.LoadAssetAtPath<SoundBank>(BankPath);
            if (bank == null)
            {
                EnsureFolder(DataDir);
                bank = ScriptableObject.CreateInstance<SoundBank>();
                AssetDatabase.CreateAsset(bank, BankPath);
            }
            Assign(bank);
            AssignWeapons(db);
            db.sounds = bank;
            EditorUtility.SetDirty(bank);
            EditorUtility.SetDirty(db);

            int clips = 0;
            foreach (string[] p in Paths.Values) clips += p.Length;
            Debug.Log($"[L4D] Sounds built: {clips} clips ({Written.Count} rewritten), synth {synthMs}ms, total {sw.ElapsedMilliseconds}ms");
            return bank;
        }

        // ---------------- generation ----------------

        static void Gen(string name, int variants, Func<Rng, int, float[]> gen)
        {
            var paths = new string[variants];
            for (int v = 0; v < variants; v++)
            {
                string path = variants == 1 ? $"{AudioDir}/{name}.wav" : $"{AudioDir}/{name}_{v + 1}.wav";
                paths[v] = path;
                if (!_force && File.Exists(path)) continue;
                EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                float[] data = gen(new Rng(Synth.Seed(name, v)), v);
                if (Synth.WriteWavIfChanged(path, data)) Written.Add(path);
            }
            Paths[name] = paths;
        }

        static void Gen(string name, Func<Rng, float[]> gen) => Gen(name, 1, (r, v) => gen(r));

        static void GenerateAll()
        {
            // 무기
            Gen("Weapons/Pistol_Fire", 3, (r, v) => S.Gunshot(S.Pistol, r));
            Gen("Weapons/SMG_Fire", 4, (r, v) => S.Gunshot(S.Smg, r));
            Gen("Weapons/Rifle_Fire", 4, (r, v) => S.Gunshot(S.Rifle, r));
            Gen("Weapons/Shotgun_Fire", 3, (r, v) => S.Gunshot(S.Shotgun, r));
            Gen("Weapons/Hunting_Fire", 3, (r, v) => S.Gunshot(S.Hunting, r));
            Gen("Weapons/Vector_Fire", 4, (r, v) => S.SuppressedShot(r));
            // 먼 총성 층 (멀리서 들리는 소리)
            Gen("Weapons/Pistol_FireFar", 3, (r, v) => S.DistantShot(S.PistolFar, r));
            Gen("Weapons/SMG_FireFar", 3, (r, v) => S.DistantShot(S.SmgFar, r));
            Gen("Weapons/Rifle_FireFar", 3, (r, v) => S.DistantShot(S.RifleFar, r));
            Gen("Weapons/Shotgun_FireFar", 3, (r, v) => S.DistantShot(S.ShotgunFar, r));
            Gen("Weapons/Hunting_FireFar", 3, (r, v) => S.DistantShot(S.HuntingFar, r));
            Gen("Weapons/Vector_FireFar", 2, (r, v) => S.DistantShot(S.VectorFar, r));
            Gen("Weapons/Casing_Brass", 5, (r, v) => S.CasingBrass(r));
            Gen("Weapons/Casing_Shell", 3, (r, v) => S.CasingShell(r));
            Gen("Weapons/Pistol_MagOut", r => S.MagOut(r, 0f));
            Gen("Weapons/Pistol_MagIn", r => S.MagIn(r, 0f));
            Gen("Weapons/Pistol_Rack", r => S.Rack(r, 0f));
            Gen("Weapons/Rifle_MagOut", r => S.MagOut(r, 0.8f));
            Gen("Weapons/Rifle_MagIn", r => S.MagIn(r, 0.8f));
            Gen("Weapons/Rifle_Rack", r => S.Rack(r, 0.8f));
            Gen("Weapons/SMG_MagOut", r => S.MagOut(r, 0.45f));
            Gen("Weapons/SMG_MagIn", r => S.MagIn(r, 0.45f));
            Gen("Weapons/SMG_Rack", r => S.Rack(r, 0.45f));
            Gen("Weapons/Hunting_MagOut", r => S.MagOut(r, 1f));
            Gen("Weapons/Hunting_MagIn", r => S.MagIn(r, 1f));
            Gen("Weapons/Hunting_Rack", r => S.Rack(r, 1f));
            Gen("Weapons/Shotgun_Shell", 2, (r, v) => S.ShellInsert(r));
            Gen("Weapons/Shotgun_Pump", S.Pump);
            Gen("Weapons/DryFire", S.DryFire);
            Gen("Weapons/Draw_Light", r => S.Draw(r, 0f));
            Gen("Weapons/Draw_Heavy", r => S.Draw(r, 1f));
            Gen("Weapons/Shove_Swing", 2, (r, v) => S.ShoveSwing(r));
            Gen("Weapons/Shove_Hit", 3, (r, v) => S.ShoveHit(r));
            Gen("Weapons/Melee_SwingHeavy", 3, (r, v) => S.MeleeSwing(r, 1f));
            Gen("Weapons/Melee_SwingMid", 3, (r, v) => S.MeleeSwing(r, 0.6f));
            Gen("Weapons/Melee_SwingLight", 3, (r, v) => S.MeleeSwing(r, 0f));
            Gen("Impact/MeleeFlesh", 4, (r, v) => S.MeleeFlesh(r));
            Gen("Impact/MeleeWall", 3, (r, v) => S.MeleeWall(r));

            // 착탄
            Gen("Impact/Flesh", 4, (r, v) => S.BulletFlesh(r));
            Gen("Impact/Headshot", 3, (r, v) => S.BulletHeadshot(r));
            Gen("Impact/Concrete", 5, (r, v) => S.BulletConcrete(r, v >= 3));
            Gen("Impact/Metal", 2, (r, v) => S.BulletMetal(r));
            Gen("UI/Headshot", S.UiHeadshot);

            // 생존자
            Gen("Survivor/Footstep", 5, (r, v) => S.Footstep(r));
            Gen("Survivor/Land", 2, (r, v) => S.Land(r));
            Gen("Survivor/Vault", 3, (r, v) => S.Vault(r));
            Gen("Survivor/Slide", 2, (r, v) => S.Slide(r));
            Gen("Survivor/EarRing", r => S.EarRing());
            GenVoice("Low", S.LowVoice);
            GenVoice("High", S.HighVoice);

            // 아이템
            Gen("Items/MedkitOpen", S.MedkitOpen);
            Gen("Items/BandageLoop", S.BandageLoop);
            Gen("Items/MedkitDone", S.MedkitDone);
            Gen("Items/PillsRattle", S.PillsRattle);
            Gen("Items/PillsUse", S.PillsUse);
            Gen("Items/PickupWeapon", S.PickupWeapon);
            Gen("Items/PickupAmmo", S.PickupAmmo);
            Gen("Items/PickupItem", S.PickupItem);
            Gen("Items/FlashlightClick", S.FlashlightClick);

            // 커먼 좀비
            Gen("Infected/Groan", 6, S.Groan);
            Gen("Infected/Snarl", 6, S.Snarl);
            Gen("Infected/Alert", 5, S.Alert);
            Gen("Infected/Attack", 3, (r, v) => S.ZombieAttack(r));
            Gen("Infected/HitSurvivor", 4, (r, v) => S.ZombieHit(r));
            Gen("Infected/Stagger", 4, (r, v) => S.Stagger(r));
            Gen("Infected/Death", 6, S.ZombieDeath);
            Gen("Infected/BodyFall", 4, (r, v) => S.BodyFall(r));
            Gen("Infected/Gib", 2, (r, v) => S.Gib(r));
            Gen("Infected/HordeRoar", 2, (r, v) => S.HordeRoar(r));

            // 특수 감염자
            Gen("Special/Hunter_Idle", 3, S.HunterIdle);
            Gen("Special/Hunter_Warn", 2, (r, v) => S.HunterWarn(r));
            Gen("Special/Hunter_Pounce", 2, (r, v) => S.HunterPounce(r));
            Gen("Special/Hunter_Shred", 4, (r, v) => S.HunterShred(r));
            Gen("Special/Hunter_Death", S.HunterDeath);
            Gen("Special/Boomer_Idle", 4, S.BoomerIdle);
            Gen("Special/Boomer_Vomit", S.BoomerVomit);
            Gen("Special/Boomer_Explode", 2, (r, v) => S.BoomerExplode(r));
            Gen("Special/Smoker_Idle", 4, S.SmokerIdle);
            Gen("Special/Smoker_Tongue", S.SmokerTongue);
            Gen("Special/Smoker_Pull", S.SmokerPull);
            Gen("Special/Smoker_Death", S.SmokerDeath);
            Gen("Special/Tank_Idle", 3, S.TankIdle);
            Gen("Special/Tank_Roar", 2, S.TankRoar);
            Gen("Special/Tank_Step", 3, (r, v) => S.TankStep(r));
            Gen("Special/Tank_PunchSwing", S.TankPunchSwing);
            Gen("Special/Tank_PunchHit", 2, (r, v) => S.TankPunchHit(r));
            Gen("Special/Tank_RockLift", S.TankRockLift);
            Gen("Special/Tank_RockThrow", S.TankRockThrow);
            Gen("Special/Tank_RockBreak", 2, (r, v) => S.TankRockBreak(r));

            // 월드
            Gen("World/CarAlarm", r => S.CarAlarm());
            Gen("World/DoorOpen", S.DoorOpen);
            Gen("World/DoorClose", S.DoorClose);
            Gen("World/ShutterMotor", S.ShutterMotor);
            Gen("World/ShutterStop", S.ShutterStop);
            Gen("World/HeliRotor", S.HeliRotor);
            Gen("World/PanicButton", S.PanicButton);
            Gen("World/FireLoop", S.FireLoop);
            Gen("World/LampBuzz", S.LampBuzz);
            Gen("World/AlarmBell", S.AlarmBell);
            Gen("World/BoatHorn", S.BoatHorn);

            // 음악 / 앰비언스
            Gen("Music/Ambience", M.Ambience);
            Gen("Music/Heartbeat", r => M.Heartbeat());
            Gen("Music/Calm", M.Calm);
            Gen("Music/Combat", M.Combat);
            Gen("Music/Tank", M.TankTheme);
            Gen("Music/Incap", M.Incap);
            Gen("Music/Stinger_Horde", M.Horde);
            Gen("Music/Stinger_Panic", M.Panic);
            Gen("Music/Stinger_Hunter", M.Hunter);
            Gen("Music/Stinger_Boomer", M.Boomer);
            Gen("Music/Stinger_Smoker", M.Smoker);
            Gen("Music/Stinger_Tank", M.Tank);
            Gen("Music/Stinger_Rescue", M.Rescue);
            Gen("Music/Stinger_Victory", M.Victory);
            Gen("Music/Stinger_Defeat", M.Defeat);
        }

        static void GenVoice(string type, S.Timbre t)
        {
            string p = $"Survivor/Voice{type}_";
            Gen(p + "Hurt", 4, (r, v) => S.Hurt(t, r, v));
            Gen(p + "HurtBig", 2, (r, v) => S.HurtBig(t, r));
            Gen(p + "Incap", 2, (r, v) => S.Incap(t, r));
            Gen(p + "Death", r => S.Death(t, r));
            Gen(p + "Help", 3, (r, v) => S.Help(t, r, v));
            Gen(p + "Revive", r => S.Revive(t, r));
            Gen(p + "Gag", r => S.Gag(t, r));
        }

        // 바뀐 파일만 한 번에 임포트. 긴 음악/앰비언스는 메모리 절약을 위해 압축 상태로 둔다
        static void ImportWritten()
        {
            if (Written.Count == 0) return;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string p in Written) AssetDatabase.ImportAsset(p, ImportAssetOptions.ForceSynchronousImport);
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }

            foreach (string p in Written)
            {
                if (!p.Contains("/Music/") || p.Contains("Heartbeat")) continue;
                if (!(AssetImporter.GetAtPath(p) is AudioImporter imp)) continue;
                AudioImporterSampleSettings s = imp.defaultSampleSettings;
                if (s.loadType == AudioClipLoadType.CompressedInMemory && s.compressionFormat == AudioCompressionFormat.Vorbis) continue;
                s.loadType = AudioClipLoadType.CompressedInMemory;
                s.compressionFormat = AudioCompressionFormat.Vorbis;
                s.quality = 0.7f;
                imp.defaultSampleSettings = s;
                imp.SaveAndReimport();
            }
        }

        // ---------------- bank ----------------

        static AudioClip[] Clips(string name)
        {
            string[] paths = Paths[name];
            var clips = new AudioClip[paths.Length];
            for (int i = 0; i < paths.Length; i++)
            {
                clips[i] = AssetDatabase.LoadAssetAtPath<AudioClip>(paths[i]);
                if (clips[i] == null)
                {
                    // 파일은 그대로인데 임포트가 안 된 경우 (이전 빌드 중단 등)
                    AssetDatabase.ImportAsset(paths[i], ImportAssetOptions.ForceSynchronousImport);
                    clips[i] = AssetDatabase.LoadAssetAtPath<AudioClip>(paths[i]);
                }
                if (clips[i] == null) Debug.LogError("[L4D] missing clip " + paths[i]);
            }
            return clips;
        }

        static AudioClip Clip(string name) => Clips(name)[0];

        // volume, 최대 음량 거리, 무음 거리, 동시 재생, 우선순위(0 중요)
        static SoundDef Def(string name, float volume, float min, float max, int voices = 3, int priority = 128,
                            float pitchLow = 0.95f, float pitchHigh = 1.05f, float cooldown = 0f, bool steal = false, float spatial = 1f, string id = null)
        {
            return new SoundDef
            {
                id = id ?? name.Substring(name.LastIndexOf('/') + 1),
                clips = Clips(name),
                volume = volume,
                minDistance = min,
                maxDistance = max,
                maxVoices = voices,
                priority = priority,
                pitch = new Vector2(pitchLow, pitchHigh),
                cooldown = cooldown,
                stealOldest = steal,
                spatialBlend = spatial,
            };
        }

        static void Assign(SoundBank b)
        {
            b.shoveSwing = Def("Weapons/Shove_Swing", 0.55f, 1f, 12f, 4, 120);
            b.shoveHit = Def("Weapons/Shove_Hit", 0.8f, 1f, 15f, 4, 90);
            b.meleeFlesh = Def("Impact/MeleeFlesh", 0.85f, 1.5f, 22f, 6, 90, 0.9f, 1.1f, 0.02f, true);
            b.meleeWall = Def("Impact/MeleeWall", 0.7f, 1.5f, 25f, 4, 120, 0.9f, 1.1f, 0.03f, true);
            b.bulletFlesh = Def("Impact/Flesh", 0.6f, 1.5f, 25f, 6, 110, 0.9f, 1.1f, 0.02f, true);
            b.bulletHeadshot = Def("Impact/Headshot", 0.85f, 1.5f, 28f, 4, 90, 0.92f, 1.08f, 0.03f, true);
            b.bulletConcrete = Def("Impact/Concrete", 0.65f, 1.5f, 30f, 6, 140, 0.9f, 1.1f, 0.03f, true);
            b.bulletMetal = Def("Impact/Metal", 0.55f, 2f, 35f, 3, 130, 0.95f, 1.05f, 0.05f, true);
            b.uiHeadshot = Def("UI/Headshot", 0.35f, 1f, 2f, 2, 30, 0.97f, 1.03f, 0.05f, true, 0f);
            // 탄피 튕김: 작고 짧게, 동시에 많이 나도 몇 개만 (연사하면 튕김 소리가 쌓이지 않게 쿨다운)
            b.casingBrass = Def("Weapons/Casing_Brass", 0.22f, 0.8f, 14f, 5, 40, 0.92f, 1.1f, 0.025f, true);
            b.casingShell = Def("Weapons/Casing_Shell", 0.3f, 0.8f, 14f, 3, 40, 0.92f, 1.08f, 0.04f, true);

            b.footstep = Def("Survivor/Footstep", 0.5f, 1f, 18f, 8, 160, 0.9f, 1.1f);
            b.land = Def("Survivor/Land", 0.7f, 1f, 20f, 3, 120);
            b.vault = Def("Survivor/Vault", 0.7f, 1f, 18f, 4, 120, 0.94f, 1.06f);
            b.slide = Def("Survivor/Slide", 0.75f, 1f, 22f, 4, 115, 0.95f, 1.05f);
            b.earRing = Def("Survivor/EarRing", 0.5f, 1f, 2f, 1, 20, 1f, 1f, 0.5f, false, 0f);
            b.voiceLow = Voice("Low");
            b.voiceHigh = Voice("High");

            b.medkitOpen = Def("Items/MedkitOpen", 0.6f, 1f, 12f, 2, 100);
            b.bandageLoop = Def("Items/BandageLoop", 0.45f, 1f, 10f, 4, 110, 0.95f, 1.05f);
            b.medkitDone = Def("Items/MedkitDone", 0.7f, 1f, 12f, 2, 100);
            b.pillsRattle = Def("Items/PillsRattle", 0.6f, 1f, 12f, 2, 100);
            b.pillsUse = Def("Items/PillsUse", 0.7f, 1f, 12f, 2, 100);
            b.pickupWeapon = Def("Items/PickupWeapon", 0.6f, 1f, 12f, 2, 100);
            b.pickupAmmo = Def("Items/PickupAmmo", 0.6f, 1f, 12f, 2, 100);
            b.pickupItem = Def("Items/PickupItem", 0.6f, 1f, 12f, 2, 100);
            b.flashlightClick = Def("Items/FlashlightClick", 0.45f, 1f, 10f, 3, 140, 0.95f, 1.05f);

            // 좀비 목소리는 개체가 많아 동시 재생 수/쿨다운으로 합창을 제한한다
            b.zombieGroan = Def("Infected/Groan", 0.5f, 2f, 22f, 5, 180, 0.9f, 1.12f, 0.25f);
            b.zombieSnarl = Def("Infected/Snarl", 0.55f, 2f, 25f, 6, 170, 0.9f, 1.12f, 0.1f);
            b.zombieAlert = Def("Infected/Alert", 0.8f, 3f, 45f, 3, 100, 0.9f, 1.1f, 0.3f);
            b.zombieAttack = Def("Infected/Attack", 0.65f, 1.5f, 18f, 4, 120, 0.9f, 1.1f, 0.05f);
            b.zombieHit = Def("Infected/HitSurvivor", 0.8f, 1f, 15f, 3, 60, 0.92f, 1.08f, 0.05f, true);
            b.zombieStagger = Def("Infected/Stagger", 0.55f, 1.5f, 18f, 4, 150, 0.9f, 1.12f, 0.04f);
            b.zombieDeath = Def("Infected/Death", 0.65f, 2f, 28f, 4, 130, 0.9f, 1.1f);
            b.bodyFall = Def("Infected/BodyFall", 0.6f, 1.5f, 20f, 5, 170, 0.9f, 1.1f);
            b.gib = Def("Infected/Gib", 0.8f, 2f, 25f, 2, 90);
            b.hordeRoar = Def("Infected/HordeRoar", 1f, 15f, 110f, 2, 10, 0.95f, 1.05f, 2f);

            b.hunterIdle = Def("Special/Hunter_Idle", 0.8f, 3f, 35f, 2, 40);
            b.hunterWarn = Def("Special/Hunter_Warn", 1f, 4f, 45f, 2, 15);
            b.hunterPounce = Def("Special/Hunter_Pounce", 1f, 2f, 35f, 2, 20);
            b.hunterShred = Def("Special/Hunter_Shred", 0.8f, 1.5f, 20f, 2, 60, 0.9f, 1.1f);
            b.hunterDeath = Def("Special/Hunter_Death", 0.9f, 3f, 35f, 2, 40);
            b.boomerIdle = Def("Special/Boomer_Idle", 0.85f, 3f, 30f, 2, 40, 0.92f, 1.08f);
            b.boomerVomit = Def("Special/Boomer_Vomit", 1f, 3f, 30f, 2, 20, 0.97f, 1.03f);
            b.boomerExplode = Def("Special/Boomer_Explode", 1f, 5f, 70f, 2, 10);
            b.smokerIdle = Def("Special/Smoker_Idle", 0.8f, 3f, 35f, 2, 40);
            b.smokerTongue = Def("Special/Smoker_Tongue", 0.9f, 3f, 35f, 2, 20);
            b.smokerPull = Def("Special/Smoker_Pull", 0.7f, 2f, 25f, 2, 30, 1f, 1f);
            b.smokerDeath = Def("Special/Smoker_Death", 0.9f, 3f, 35f, 2, 40);
            b.tankIdle = Def("Special/Tank_Idle", 0.9f, 5f, 55f, 2, 25, 0.92f, 1.05f);
            b.tankRoar = Def("Special/Tank_Roar", 1f, 8f, 110f, 2, 5, 0.97f, 1.03f);
            b.tankDeath = Def("Special/Tank_Roar", 1f, 8f, 90f, 2, 5, 0.72f, 0.78f, 0f, false, 1f, "tankDeath");
            b.tankStep = Def("Special/Tank_Step", 0.9f, 5f, 60f, 3, 40, 0.9f, 1.1f);
            b.tankPunchSwing = Def("Special/Tank_PunchSwing", 0.9f, 3f, 35f, 2, 30);
            b.tankPunchHit = Def("Special/Tank_PunchHit", 1f, 3f, 40f, 3, 10);
            b.tankRockLift = Def("Special/Tank_RockLift", 1f, 5f, 60f, 2, 20);
            b.tankRockThrow = Def("Special/Tank_RockThrow", 0.9f, 4f, 50f, 2, 30);
            b.tankRockBreak = Def("Special/Tank_RockBreak", 1f, 5f, 70f, 3, 20);

            b.carAlarm = Def("World/CarAlarm", 0.9f, 8f, 110f, 2, 5, 1f, 1f);
            b.doorOpen = Def("World/DoorOpen", 1f, 1.5f, 20f, 2, 80);
            b.doorClose = Def("World/DoorClose", 1f, 2f, 30f, 2, 80);
            b.shutterMotor = Def("World/ShutterMotor", 0.8f, 4f, 45f, 1, 30, 1f, 1f);
            b.shutterStop = Def("World/ShutterStop", 1f, 5f, 60f, 1, 30);
            b.panicButton = Def("World/PanicButton", 0.5f, 2f, 20f, 1, 40, 1f, 1f);
            b.fireLoop = Def("World/FireLoop", 0.55f, 1.5f, 14f, 6, 200, 0.95f, 1.05f);
            b.lampBuzz = Def("World/LampBuzz", 0.3f, 1f, 9f, 4, 220, 0.98f, 1.02f);
            b.alarmBell = Def("World/AlarmBell", 0.85f, 10f, 90f, 1, 5, 1f, 1f);
            b.boatHorn = Def("World/BoatHorn", 1f, 20f, 250f, 1, 5, 1f, 1f);
            b.boatEngine = Def("World/ShutterMotor", 0.9f, 8f, 120f, 1, 20, 0.55f, 0.55f, 0f, false, 1f, "boatEngine");
            b.heliRotor = Def("World/HeliRotor", 1f, 15f, 260f, 1, 15, 1f, 1f);

            b.ambience = Clip("Music/Ambience");
            b.heartbeat = Clip("Music/Heartbeat");
            b.musicCalm = Clip("Music/Calm");
            b.musicCombat = Clip("Music/Combat");
            b.musicTank = Clip("Music/Tank");
            b.musicIncap = Clip("Music/Incap");
            b.stingerHorde = Clip("Music/Stinger_Horde");
            b.stingerPanic = Clip("Music/Stinger_Panic");
            b.stingerHunter = Clip("Music/Stinger_Hunter");
            b.stingerBoomer = Clip("Music/Stinger_Boomer");
            b.stingerSmoker = Clip("Music/Stinger_Smoker");
            b.stingerTank = Clip("Music/Stinger_Tank");
            b.stingerRescue = Clip("Music/Stinger_Rescue");
            b.stingerVictory = Clip("Music/Stinger_Victory");
            b.stingerDefeat = Clip("Music/Stinger_Defeat");
        }

        static SurvivorVoice Voice(string type)
        {
            string p = $"Survivor/Voice{type}_";
            return new SurvivorVoice
            {
                hurt = Def(p + "Hurt", 0.8f, 2f, 30f, 2, 70, 0.95f, 1.05f),
                hurtBig = Def(p + "HurtBig", 0.95f, 2f, 35f, 2, 60, 0.95f, 1.05f),
                incap = Def(p + "Incap", 1f, 3f, 50f, 2, 30, 0.97f, 1.03f),
                death = Def(p + "Death", 1f, 3f, 45f, 2, 30, 0.97f, 1.03f),
                help = Def(p + "Help", 1f, 3f, 50f, 2, 25, 0.95f, 1.05f),
                revive = Def(p + "Revive", 0.8f, 2f, 25f, 2, 70, 0.97f, 1.03f),
                gag = Def(p + "Gag", 0.9f, 2f, 30f, 2, 60, 0.95f, 1.05f),
            };
        }

        // 무기 에셋의 소리는 스탯과 달리 매 빌드 덮어쓴다 (코드가 정의)
        static void AssignWeapons(GameDatabase db)
        {
            SoundDef dry = Def("Weapons/DryFire", 0.6f, 1f, 12f, 2, 100);
            SoundDef drawLight = Def("Weapons/Draw_Light", 0.5f, 1f, 12f, 2, 120);
            SoundDef drawHeavy = Def("Weapons/Draw_Heavy", 0.55f, 1f, 12f, 2, 120);

            SetWeapon(db.pistol, new WeaponSounds
            {
                fire = Def("Weapons/Pistol_Fire", 0.75f, 5f, 100f, 4, 20, 0.96f, 1.04f, 0f, true),
                fireFar = Far("Weapons/Pistol_FireFar", 0.085f, 300f, 25f, 70f, 4),
                dryFire = dry, draw = drawLight,
                reloadStart = Foley("Weapons/Pistol_MagOut"), reloadMid = Foley("Weapons/Pistol_MagIn"), reloadEnd = Foley("Weapons/Pistol_Rack"),
            });
            SetWeapon(db.smg, new WeaponSounds
            {
                fire = Def("Weapons/SMG_Fire", 0.7f, 5f, 100f, 8, 20, 0.96f, 1.04f, 0f, true),
                fireFar = Far("Weapons/SMG_FireFar", 0.075f, 300f, 25f, 70f, 6),
                dryFire = dry, draw = drawLight,
                reloadStart = Foley("Weapons/SMG_MagOut"), reloadMid = Foley("Weapons/SMG_MagIn"), reloadEnd = Foley("Weapons/SMG_Rack"),
            });
            SetWeapon(db.assaultRifle, new WeaponSounds
            {
                fire = Def("Weapons/Rifle_Fire", 0.75f, 6f, 130f, 8, 20, 0.96f, 1.04f, 0f, true),
                fireFar = Far("Weapons/Rifle_FireFar", 0.1f, 520f, 30f, 80f, 6),
                dryFire = dry, draw = drawHeavy,
                reloadStart = Foley("Weapons/Rifle_MagOut"), reloadMid = Foley("Weapons/Rifle_MagIn"), reloadEnd = Foley("Weapons/Rifle_Rack"),
            });
            // 벡터: 소음기 총성 (작고 가깝게만 들림), 재장전은 SMG 소리
            SetWeapon(db.vector, new WeaponSounds
            {
                fire = Def("Weapons/Vector_Fire", 0.55f, 3f, 45f, 8, 30, 0.96f, 1.04f, 0f, true),
                fireFar = Far("Weapons/Vector_FireFar", 0.09f, 100f, 12f, 32f, 4, 12f),
                dryFire = dry, draw = drawLight,
                reloadStart = Foley("Weapons/SMG_MagOut"), reloadMid = Foley("Weapons/SMG_MagIn"), reloadEnd = Foley("Weapons/SMG_Rack"),
            });
            SetWeapon(db.pumpShotgun, new WeaponSounds
            {
                fire = Def("Weapons/Shotgun_Fire", 0.85f, 6f, 120f, 4, 20, 0.95f, 1.05f, 0f, true),
                fireFar = Far("Weapons/Shotgun_FireFar", 0.11f, 380f, 25f, 75f, 4),
                dryFire = dry, draw = drawHeavy,
                shellInsert = Foley("Weapons/Shotgun_Shell"),
                reloadEnd = Foley("Weapons/Shotgun_Pump"),
                cycle = Foley("Weapons/Shotgun_Pump"), cycleDelay = 0.32f,
            });
            SetWeapon(db.huntingRifle, new WeaponSounds
            {
                fire = Def("Weapons/Hunting_Fire", 0.85f, 7f, 160f, 4, 15, 0.96f, 1.04f, 0f, true),
                fireFar = Far("Weapons/Hunting_FireFar", 0.12f, 700f, 30f, 90f, 4),
                dryFire = dry, draw = drawHeavy,
                reloadStart = Foley("Weapons/Hunting_MagOut"), reloadMid = Foley("Weapons/Hunting_MagIn"), reloadEnd = Foley("Weapons/Hunting_Rack"),
            });
            // 근접무기: fire = 휘두르는 소리 (타격음은 SoundBank.meleeFlesh/meleeWall)
            SetWeapon(db.fireAxe, new WeaponSounds { fire = Def("Weapons/Melee_SwingHeavy", 0.6f, 1f, 14f, 4, 100, 0.92f, 1.06f), draw = drawHeavy });
            SetWeapon(db.baseballBat, new WeaponSounds { fire = Def("Weapons/Melee_SwingMid", 0.6f, 1f, 14f, 4, 100, 0.92f, 1.06f), draw = drawHeavy });
            SetWeapon(db.machete, new WeaponSounds { fire = Def("Weapons/Melee_SwingLight", 0.55f, 1f, 12f, 4, 100, 0.92f, 1.08f), draw = drawLight });
        }

        static SoundDef Foley(string name) => Def(name, 0.7f, 1f, 15f, 4, 90, 0.96f, 1.04f);

        // 먼 총성 층: fadeFrom → fadeTo 사이에서 커지고(가까이에선 가까운 총성만), 기준 거리 reference 부터 (ref/거리)^0.75 로 천천히 줄며,
        //   max 의 75% 부터 0 으로. 가까운 총성보다 덜 중요(보이스가 모자라면 먼저 끊김), 가장 오래된 것을 끊어 연사에도 쌓이지 않게
        static SoundDef Far(string name, float volume, float max, float fadeFrom, float fadeTo, int voices, float reference = 40f)
        {
            SoundDef d = Def(name, volume, reference, max, voices, 60, 0.94f, 1.06f, 0f, true);
            d.falloff = 0.75f;
            d.fadeOutFrom = 0.75f;
            d.fadeInFrom = fadeFrom;
            d.fadeInTo = fadeTo;
            return d;
        }

        static void SetWeapon(WeaponData data, WeaponSounds sounds)
        {
            if (data == null) return;
            data.sounds = sounds;
            EditorUtility.SetDirty(data);
        }
    }
}
