#if UNITY_EDITOR || DEBUG
using System.Globalization;
using System.Text;
using UnityEngine;

namespace L4D
{
    // 자동 플레이 테스트용 (에디터 브릿지 invoke 로 호출). 인자는 문자열 하나.
    public static class DevTools
    {
        static Vector2 ParseVec2(string s)
        {
            string[] p = s.Split(',');
            return new Vector2(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture));
        }

        public static string Move(string arg)
        {
            GameInput.I.SimActive = true;
            GameInput.I.SimMove = ParseVec2(arg);
            return "ok";
        }

        public static string Look(string arg)
        {
            GameInput.I.SimActive = true;
            GameInput.I.SimLookPerFrame = ParseVec2(arg);
            return "ok";
        }

        public static string Hold(string arg) => ForEachAction(arg, a => GameInput.I.SimHold(a, true));
        public static string Release(string arg) => ForEachAction(arg, a => GameInput.I.SimHold(a, false));
        public static string Press(string arg) => ForEachAction(arg, a => GameInput.I.SimPress(a));

        public static string Clear()
        {
            GameInput.I.SimClear();
            return "ok";
        }

        public static string SetYaw(string arg)
        {
            var cam = Object.FindAnyObjectByType<ThirdPersonCamera>();
            string[] p = arg.Split(',');
            cam.Yaw = float.Parse(p[0], CultureInfo.InvariantCulture);
            if (p.Length > 1) cam.Pitch = float.Parse(p[1], CultureInfo.InvariantCulture);
            return "ok";
        }

        // 크로스헤어가 "x,y,z" 를 지나도록 카메라 yaw/pitch 설정 (카메라 광선은 어깨 피벗을 지난다)
        public static string AimAt(string arg)
        {
            var cam = Object.FindAnyObjectByType<ThirdPersonCamera>();
            string[] p = arg.Split(',');
            var target = new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture));
            float blend = cam.AimBlend;
            float side = Mathf.Lerp(cam.shoulder, cam.aimShoulder, blend);
            float up = Mathf.Lerp(cam.height, cam.aimHeight, blend);
            Vector3 anchor = cam.target.position;
            for (int i = 0; i < 4; i++)
            {
                Vector3 pivot = anchor + Quaternion.Euler(0f, cam.Yaw, 0f) * new Vector3(side, up, 0f);
                Vector3 d = target - pivot;
                cam.Yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg;
                cam.Pitch = -Mathf.Atan2(d.y, new Vector2(d.x, d.z).magnitude) * Mathf.Rad2Deg;
            }
            return $"yaw={cam.Yaw:F1} pitch={cam.Pitch:F1}";
        }

        // 카메라 조준 광선 / 총구 광선이 각각 무엇을 맞추는지
        public static string Probe()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            var cam = player.cam;
            WeaponHandler w = player.Weapons;
            Vector3 aim = cam.GetAimPoint(200f, Layers.ShootMask, out RaycastHit ch, out bool camHit);
            PhysicsUtil.Raycast(w.MuzzlePosition, w.AimForward, 200f, Layers.ShootMask, player.transform, out RaycastHit wh);
            return $"camHit={(camHit ? ch.collider.name : "none")}@{aim:F2} weapAim={w.AimPoint:F2} muzzle={w.MuzzlePosition:F2} " +
                   $"weapHit={(wh.collider != null ? wh.collider.name : "none")}@{wh.point:F2} aimErr={w.AimError:F2} spread={w.CurrentSpread:F2}";
        }

        public static string Teleport(string arg)
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            string[] p = arg.Split(',');
            player.Motor.Teleport(new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture)));
            return "ok";
        }

        public static string Report()
        {
            var sb = new StringBuilder();
            var player = Object.FindAnyObjectByType<PlayerController>();
            if (player != null)
            {
                SurvivorMotor m = player.Motor;
                sb.Append($"pos={player.transform.position:F2} vel={m.Velocity:F2} speed={m.PlanarVelocity.magnitude:F2} ");
                sb.Append($"grounded={m.IsGrounded} crouch={m.CrouchAmount:F2} sprint={m.IsSprinting} aim={player.IsAiming} ");
                sb.Append($"bodyYaw={player.transform.eulerAngles.y:F1} ");
                Interactor it = player.Interactor;
                if (it != null)
                {
                    sb.Append($"focus={(it.Focus != null ? it.Focus.name : "-")} hold={(it.IsHolding ? it.HoldProgress.ToString("F2") : "-")} ");
                    if (it.HoldTarget is ReviveTarget rt && rt.owner != null)
                        sb.Append($"dragged={rt.owner.transform.position:F2} dragDist={Vector3.Distance(rt.owner.transform.position, player.transform.position):F2} ");
                }
                WeaponHandler w = player.Weapons;
                if (w != null && w.Current != null)
                {
                    sb.Append($"weapon={w.Current.data.name} mag={w.Current.magazine}/{w.Current.reserve} reloading={w.IsReloading} " +
                              $"aimErr={w.AimError:F2} spread={w.CurrentSpread:F2} bob={w.MoveBob:F2} lowered={w.IsLowered} holstered={w.Holstered} drag={m.IsDragging} ");
                    // twist > 0: 몸이 총보다 오른쪽 (총이 몸 왼쪽/가슴 앞)
                    float aimYaw = Mathf.Atan2(w.AimForward.x, w.AimForward.z) * Mathf.Rad2Deg;
                    sb.Append($"aimYaw={aimYaw:F1} twist={Mathf.DeltaAngle(aimYaw, player.transform.eulerAngles.y):F1} ");
                }
            }
            var cam = Object.FindAnyObjectByType<ThirdPersonCamera>();
            if (cam != null) sb.Append($"camYaw={cam.Yaw:F1} camPitch={cam.Pitch:F1} fov={cam.Cam.fieldOfView:F1} camPos={cam.transform.position:F2} ");
            GameInput gi = GameInput.I;
            sb.Append($"| realMove={gi.Move.ReadValue<Vector2>():F2} realLook={gi.Look.ReadValue<Vector2>():F1} realSprint={gi.Sprint.IsPressed()} simMove={gi.SimMove:F2}");
            return sb.ToString();
        }

        // 표적/좀비 체력 요약
        public static string Targets()
        {
            var sb = new StringBuilder();
            foreach (var h in Object.FindObjectsByType<Health>(FindObjectsInactive.Exclude))
                if (h.team == Team.Infected) sb.Append($"{h.name}@{h.transform.position:F0}={h.Current:F0} ");
            return sb.ToString();
        }

        public static string Give(string weaponName)
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            GameDatabase db = GameDatabase.I;
            WeaponData d = weaponName switch
            {
                "pistol" => db.pistol, "smg" => db.smg, "shotgun" => db.pumpShotgun,
                "rifle" => db.assaultRifle, "hunting" => db.huntingRifle, _ => null,
            };
            if (d == null) return "unknown weapon";
            player.Weapons.Give(d);
            return "gave " + d.name;
        }

        // 플레이어 주변 반경 25m 링에 좀비 n 마리 (추적 상태로)
        public static string SpawnHorde(string arg)
        {
            int count = int.Parse(arg);
            var player = Object.FindAnyObjectByType<PlayerController>();
            Survivor target = player.GetComponent<Survivor>();
            GameObject prefab = GameDatabase.I.commonInfected;
            int spawned = 0;
            for (int i = 0; i < count * 3 && spawned < count; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * Random.Range(20f, 30f);
                Vector3 p = player.transform.position + new Vector3(c.x, 0f, c.y);
                if (!UnityEngine.AI.NavMesh.SamplePosition(p, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                var z = Object.Instantiate(prefab, hit.position, Quaternion.identity).GetComponent<CommonInfected>();
                z.BeginChase(target);
                spawned++;
            }
            return $"spawned {spawned}";
        }

        public static string Zombies()
        {
            int idle = 0, chase = 0, attack = 0, stagger = 0;
            float nearest = float.MaxValue;
            var player = Object.FindAnyObjectByType<PlayerController>();
            foreach (CommonInfected z in CommonInfected.All)
            {
                switch (z.CurrentState)
                {
                    case CommonInfected.State.Idle:
                    case CommonInfected.State.Wander: idle++; break;
                    case CommonInfected.State.Chase: chase++; break;
                    case CommonInfected.State.Attack: attack++; break;
                    case CommonInfected.State.Stagger: stagger++; break;
                }
                if (player != null) nearest = Mathf.Min(nearest, Vector3.Distance(z.transform.position, player.transform.position));
            }
            return $"alive={CommonInfected.All.Count} calm={idle} chase={chase} attack={attack} stagger={stagger} nearest={nearest:F1}";
        }

        public static string KillSpecials()
        {
            var list = new System.Collections.Generic.List<SpecialInfected>(SpecialInfected.All);
            foreach (SpecialInfected s in list)
                s.Health.TakeDamage(new DamageInfo { amount = 99999f, direction = Vector3.forward, point = s.transform.position + Vector3.up, attackerTeam = Team.Survivor });
            return $"killed {list.Count}";
        }

        public static string KillAll()
        {
            var list = new System.Collections.Generic.List<CommonInfected>(CommonInfected.All);
            foreach (CommonInfected z in list)
                z.GetComponent<Health>().TakeDamage(new DamageInfo { amount = 999f, direction = Random.onUnitSphere, point = z.transform.position + Vector3.up });
            return $"killed {list.Count}";
        }

        public static string Hurt(string arg)
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            player.Health.TakeDamage(new DamageInfo { amount = float.Parse(arg, CultureInfo.InvariantCulture), type = DamageType.Infected, attackerTeam = Team.Infected });
            return Status();
        }

        public static string Status()
        {
            var sb = new StringBuilder();
            foreach (Survivor s in Survivor.All)
            {
                SurvivorHealth h = s.SurvivorHealth;
                if (h == null) continue;
                sb.Append($"[{s.displayName} hp={h.Current:F1} temp={h.TempHealth:F1} incap={h.IsIncapacitated}({h.IncapHealth:F0}) " +
                          $"count={h.IncapCount} bw={h.IsBlackAndWhite} dead={h.IsDead} speedMul={s.Motor.SpeedMultiplier:F2} " +
                          $"medkit={s.Items?.HasMedkit} pills={s.Items?.HasPills} item={s.Items?.Equipped} using={s.Items?.IsUsing}] ");
            }
            if (GameFlow.I != null) sb.Append($"gameOver={GameFlow.I.IsGameOver}");
            return sb.ToString();
        }

        public static string Director()
        {
            AIDirector d = AIDirector.I;
            if (d == null) return "no director";
            var sb = new StringBuilder($"tempo={d.CurrentTempo} maxIntensity={d.MaxIntensity:F2} nextMob={d.NextMobIn:F0}s panic={d.PanicActive} pending={d.PendingSpawns} | ");
            return sb.Append(Zombies()).ToString();
        }

        public static string Mob(string arg) => $"mob {AIDirector.I.SpawnMob(int.Parse(arg), "테스트 호드")}";

        public static string Panic()
        {
            AIDirector.I.TriggerPanic();
            return Director();
        }

        // 스폰 지점 시야 검증: 좀비가 생존자에게 보이는 위치에서 태어났는지 확인용
        public static string VisibleCommons()
        {
            int visible = 0, total = 0;
            foreach (CommonInfected z in CommonInfected.All)
            {
                total++;
                if (!SpawnFinder.IsHidden(z.transform.position)) visible++;
            }
            return $"visible={visible}/{total}";
        }

        public static string Bots()
        {
            var sb = new StringBuilder();
            foreach (SurvivorBot b in Object.FindObjectsByType<SurvivorBot>(FindObjectsInactive.Exclude))
            {
                var s = b.GetComponent<Survivor>();
                WeaponInstance w = s.Weapons.Current;
                float toPlayer = Survivor.Player != null ? Vector3.Distance(Survivor.Player.Position, s.Position) : -1f;
                sb.Append($"[{s.displayName} {b.CurrentActivity} pos={s.Position:F1} hp={s.SurvivorHealth.Total:F0}{(s.IsIncapacitated ? "(down)" : "")} " +
                          $"{(w != null ? $"{w.data.name} {w.magazine}/{w.reserve}" : "-")} d={toPlayer:F1} aimErr={s.Weapons.AimError:F1}] ");
            }
            return sb.ToString();
        }

        // 봇 한 명을 다운시킨다 (소생 테스트)
        public static string DownBot(string displayName)
        {
            foreach (Survivor s in Survivor.All)
                if (s.displayName == displayName)
                    s.SurvivorHealth.TakeDamage(new DamageInfo { amount = 500f, type = DamageType.Infected, attackerTeam = Team.Infected });
            return Bots();
        }

        // "hunter" / "boomer" / "smoker" / "tank" 를 플레이어 앞 거리 d 에 소환: "hunter,12"
        public static string Special(string arg)
        {
            string[] p = arg.Split(',');
            SpecialType type = p[0] switch
            {
                "hunter" => SpecialType.Hunter, "boomer" => SpecialType.Boomer, "smoker" => SpecialType.Smoker, _ => SpecialType.Tank,
            };
            float dist = p.Length > 1 ? float.Parse(p[1], CultureInfo.InvariantCulture) : 15f;
            GameDatabase db = GameDatabase.I;
            GameObject prefab = type switch
            {
                SpecialType.Hunter => db.hunter, SpecialType.Boomer => db.boomer, SpecialType.Smoker => db.smoker, _ => db.tank,
            };
            var player = Object.FindAnyObjectByType<PlayerController>();
            Vector3 pos = player.transform.position + player.cam.PlanarForward * dist;
            if (!UnityEngine.AI.NavMesh.SamplePosition(pos, out var hit, 5f, UnityEngine.AI.NavMesh.AllAreas)) return "no navmesh";
            Object.Instantiate(prefab, hit.position, Quaternion.LookRotation(-player.cam.PlanarForward));
            return $"spawned {type} at {hit.position:F1}";
        }

        public static string FaceSpecial()
        {
            if (SpecialInfected.All.Count == 0) return "none";
            Vector3 p = SpecialInfected.All[0].transform.position + Vector3.up * 1.5f;
            return AimAt($"{p.x.ToString(CultureInfo.InvariantCulture)},{p.y.ToString(CultureInfo.InvariantCulture)},{p.z.ToString(CultureInfo.InvariantCulture)}");
        }

        public static string Specials()
        {
            var sb = new StringBuilder();
            foreach (SpecialInfected s in SpecialInfected.All)
                sb.Append($"[{s.Type} hp={s.Health.Current:F0} target={(s.Target != null ? s.Target.displayName : "-")} pinned={(s.Pinned != null ? s.Pinned.displayName : "-")} d={(Survivor.Player != null ? Vector3.Distance(s.transform.position, Survivor.Player.Position) : 0f):F1}] ");
            foreach (Survivor sv in Survivor.All)
                if (sv.SurvivorHealth.IsPinned || sv.SurvivorHealth.IsBiled) sb.Append($"<{sv.displayName} pinned={sv.IsPinned} biled={sv.SurvivorHealth.IsBiled}> ");
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        // "0" = 봇 정지 (제자리, 사격 안 함), "1" = 재개
        public static string BotsActive(string arg)
        {
            bool on = arg != "0";
            foreach (SurvivorBot b in Object.FindObjectsByType<SurvivorBot>(FindObjectsInactive.Exclude))
            {
                b.enabled = on;
                if (on) continue;
                b.GetComponent<SurvivorMotor>().SetMoveInput(Vector3.zero, false, false);
                var w = b.GetComponent<WeaponHandler>();
                w.TriggerHeld = w.TriggerPressed = false;
            }
            return $"bots active={on}";
        }

        // 플레이어 + 봇 전원을 "x,y,z" 근처로
        public static string TeleportTeam(string arg)
        {
            string[] p = arg.Split(',');
            var c = new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture));
            int i = 0;
            foreach (Survivor s in Survivor.All)
            {
                Vector3 offset = s.isPlayer ? Vector3.zero : new Vector3((i % 2 == 0 ? -1.4f : 1.4f), 0f, -1.5f - i * 0.6f);
                if (!s.isPlayer) i++;
                s.Motor.Teleport(c + offset);
            }
            return "ok";
        }

        public static string Progress()
        {
            var sb = new StringBuilder();
            if (FlowPath.I != null && Survivor.Player != null)
                sb.Append($"flow={FlowPath.I.Progress(Survivor.Player.Position):F0}/{FlowPath.I.TotalLength:F0} ");
            foreach (SaferoomDoor d in Object.FindObjectsByType<SaferoomDoor>(FindObjectsInactive.Exclude))
                sb.Append($"{d.name}:{(d.IsOpen ? "open" : "closed")} ");
            foreach (CrescendoGate g in Object.FindObjectsByType<CrescendoGate>(FindObjectsInactive.Exclude))
                sb.Append($"gate={(g.IsOpen ? "open" : g.IsOpening ? $"opening {g.Progress:P0}" : "closed")} ");
            foreach (GauntletTrigger g in Object.FindObjectsByType<GauntletTrigger>(FindObjectsInactive.Exclude))
                sb.Append($"gauntlet={(g.IsActive ? "ACTIVE" : g.IsStopped ? "stopped" : "idle")} ");
            foreach (CarAlarm a in Object.FindObjectsByType<CarAlarm>(FindObjectsInactive.Exclude))
                if (a.Triggered) sb.Append($"carAlarm@{a.transform.position:F0} ");
            if (FinaleController.I != null) sb.Append(Finale() + " ");
            if (AIDirector.I != null) sb.Append($"panic={AIDirector.I.PanicActive} ");
            if (GameStats.I != null) sb.Append(GameStats.I.Summary() + " ");
            if (GameFlow.I != null) sb.Append($"gameOver={GameFlow.I.IsGameOver} victory={GameFlow.I.Victory}");
            return sb.ToString();
        }

        // 가장 가까운 상호작용 대상 사용 (문/버튼)
        public static string UseNearest()
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            Interactable best = null;
            float bestD = 4f;
            foreach (Interactable it in Object.FindObjectsByType<Interactable>(FindObjectsInactive.Exclude))
            {
                float d = Vector3.Distance(it.FocusPoint, player.transform.position + Vector3.up);
                if (d < bestD && it.CanInteract(player.Interactor))
                {
                    bestD = d;
                    best = it;
                }
            }
            if (best == null) return "nothing in range";
            best.Interact(player.Interactor);
            return $"used {best.name} ({best.GetType().Name})";
        }

        public static string ReviveSelf()
        {
            Object.FindAnyObjectByType<PlayerController>().Health.Revive();
            return Status();
        }

        public static string NoFail()
        {
            if (GameFlow.I != null) GameFlow.I.failWhenAllDown = false;
            return "failWhenAllDown=false";
        }

        public static string TimeScale(string arg)
        {
            Time.timeScale = float.Parse(arg, CultureInfo.InvariantCulture);
            return "ok";
        }

        // 오디오 상태: 재생 중 보이스 + 음악 레이어 + 실제 출력 레벨(RMS dBFS)
        public static string Audio()
        {
            var data = new float[2048];
            AudioListener.GetOutputData(data, 0);
            float sum = 0f, peak = 0f;
            foreach (float s in data)
            {
                sum += s * s;
                peak = Mathf.Max(peak, Mathf.Abs(s));
            }
            float rms = Mathf.Sqrt(sum / data.Length);
            string music = MusicDirector.I != null ? MusicDirector.I.Report() : "no music";
            return $"out rms={20f * Mathf.Log10(rms + 1e-7f):F1}dB peak={peak:F2} | {music} | {Sfx.Report()}";
        }

        // ---------------- 캠페인 ----------------

        // 챕터 씬 로드 (이어받은 상태 유지). "1"~"5"
        public static string Chapter(string arg)
        {
            UnityEngine.SceneManagement.SceneManager.LoadScene($"L4D_Chapter{arg.Trim()}");
            return "loading chapter " + arg;
        }

        // 챕터 강제 클리어 (다음 챕터 전환/상태 이월 테스트)
        public static string Win()
        {
            if (GameFlow.I == null) return "no GameFlow";
            GameFlow.I.End(true);
            return Campaign.Describe();
        }

        public static string Carry() => Campaign.Describe();

        // 스폰 지점 표본: 플레이어 기준 호드 조건(20~40m, 전방 편향)으로 n 번 뽑아 세이프룸 안에 떨어진 수
        public static string SpawnScan(string arg)
        {
            int n = string.IsNullOrEmpty(arg) ? 200 : int.Parse(arg);
            var player = Object.FindAnyObjectByType<PlayerController>();
            int found = 0, inside = 0, nearDoor = 0;
            Vector3 example = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                if (!SpawnFinder.Find(player.transform.position, 20f, 40f, 0.6f, true, out Vector3 p)) continue;
                found++;
                if (SpawnFinder.InNoSpawnZone(p, 0f))
                {
                    inside++;
                    example = p;
                }
                else if (SpawnFinder.InNoSpawnZone(p)) nearDoor++;
            }
            return $"found={found}/{n} inSaferoom={inside} nearDoor={nearDoor}" + (inside > 0 ? $" e.g.{example:F1}" : "");
        }

        // 현재 세이프룸 안에 있는 커먼 좀비 수
        public static string SaferoomZombies()
        {
            int n = 0;
            foreach (CommonInfected z in CommonInfected.All)
                if (SpawnFinder.InNoSpawnZone(z.transform.position, 0f)) n++;
            return $"inSaferoom={n} alive={CommonInfected.All.Count}";
        }

        public static string Obstacles()
        {
            var sb = new StringBuilder();
            foreach (var o in Object.FindObjectsByType<UnityEngine.AI.NavMeshObstacle>(FindObjectsInactive.Include))
            {
                if (!o.carving) continue; // 생존자(비 carving) 제외
                sb.Append($"[{o.name} en={o.enabled} act={o.gameObject.activeInHierarchy} pos={o.transform.position:F1} scale={o.transform.lossyScale:F2} rot={o.transform.eulerAngles.y:F0}] ");
            }
            return sb.ToString();
        }

        // 플레이어 위치 → "x,y,z" NavMesh 경로 상태 (닫힌 문/셔터가 길을 막는지 확인)
        public static string PathTest(string arg)
        {
            var player = Object.FindAnyObjectByType<PlayerController>();
            string[] p = arg.Split(',');
            var target = new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture));
            if (!UnityEngine.AI.NavMesh.SamplePosition(player.transform.position, out var a, 3f, UnityEngine.AI.NavMesh.AllAreas) ||
                !UnityEngine.AI.NavMesh.SamplePosition(target, out var b, 3f, UnityEngine.AI.NavMesh.AllAreas)) return "off-mesh";
            var path = new UnityEngine.AI.NavMeshPath();
            UnityEngine.AI.NavMesh.CalculatePath(a.position, b.position, UnityEngine.AI.NavMesh.AllAreas, path);
            return path.status.ToString();
        }

        public static string Finale()
        {
            FinaleController f = FinaleController.I;
            if (f == null) return "no finale";
            return $"phase={f.CurrentPhase} remain={f.PhaseRemaining:F0} arrived={f.RescueArrived} panic={(AIDirector.I != null && AIDirector.I.PanicActive)} tank={(AIDirector.I != null && AIDirector.I.TankAlive)}";
        }

        public static string FinaleSkip()
        {
            FinaleController f = FinaleController.I;
            if (f == null) return "no finale";
            f.DebugSkip();
            return Finale();
        }

        // 마지막 호출 이후 재생된 효과음 목록 ("시각:id")
        public static string AudioLog() => Sfx.DrainLog();

        // SoundBank 필드 이름으로 플레이어 앞 3m 에서 재생 (예: "zombieAlert", "voiceLow.help")
        public static string Sound(string arg)
        {
            object target = Sfx.Bank;
            SoundDef def = null;
            foreach (string part in arg.Split('.'))
            {
                var f = target.GetType().GetField(part.Trim());
                if (f == null) return "no field " + part;
                target = f.GetValue(target);
                def = target as SoundDef;
                if (target == null) return "null " + part;
            }
            if (def == null) return "not a SoundDef";
            var player = Object.FindAnyObjectByType<PlayerController>();
            Vector3 pos = player.transform.position + player.cam.PlanarForward * 3f + Vector3.up * 1.5f;
            return $"handle={Sfx.Play(def, pos)} clips={def.clips?.Length}";
        }

        // 스팅어 이름으로 재생 (예: "stingerHorde")
        public static string Stinger(string arg)
        {
            var f = typeof(SoundBank).GetField(arg.Trim());
            if (f == null || !(f.GetValue(Sfx.Bank) is AudioClip clip)) return "no clip " + arg;
            MusicDirector.Stinger(clip, 1f, true);
            return "ok " + clip.name;
        }

        static string ForEachAction(string names, System.Action<UnityEngine.InputSystem.InputAction> fn)
        {
            foreach (string n in names.Split(','))
            {
                var a = GameInput.I.Find(n.Trim());
                if (a == null) return "unknown action " + n;
                fn(a);
            }
            return "ok";
        }
    }
}
#endif
