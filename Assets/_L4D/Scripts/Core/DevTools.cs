#if UNITY_EDITOR || DEBUG
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace L4D
{
    // 자동 플레이 테스트용 (에디터 브릿지 / 플레이어 브릿지 invoke 로 호출). 인자는 문자열 하나.
    // 네트워크: 입력/카메라 계열은 이 클라이언트의 생존자, 게임 상태를 바꾸는 명령(스폰/피해/승리 등)은 호스트에서만 효과가 있다.
    public static class DevTools
    {
        // 이 클라이언트가 조종하는 생존자의 컨트롤러 (없으면 null)
        static PlayerController PC()
        {
            Survivor me = Survivor.Local;
            return me != null ? me.GetComponent<PlayerController>() : null;
        }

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

        // 카메라를 가려 반투명해진 캐릭터 목록 (OcclusionFader)
        public static string Occlusion()
        {
            var cam = Object.FindAnyObjectByType<ThirdPersonCamera>();
            if (cam == null) return "no camera";
            var sb = new StringBuilder(cam.OcclusionState + " | sphere:");
            foreach (Collider c in Physics.OverlapSphere(cam.transform.position, cam.nearFadeRadius, Layers.CharacterMask, QueryTriggerInteraction.Ignore))
                sb.Append($" {c.name}({c.GetType().Name})");
            Survivor me = Survivor.Local;
            if (me != null)
            {
                sb.Append(" | capsule:");
                foreach (Collider c in Physics.OverlapCapsule(cam.transform.position, me.HeadPosition, cam.occluderRadius, Layers.CharacterMask, QueryTriggerInteraction.Ignore))
                    sb.Append($" {c.name}({c.GetType().Name})");
            }
            return sb.ToString();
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
            float side = Mathf.Lerp(cam.shoulder, cam.otsShoulder, blend);
            float up = Mathf.Lerp(cam.height, cam.otsHeight, blend);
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
            var player = PC();
            var cam = player.cam;
            WeaponHandler w = player.Weapons;
            Vector3 aim = cam.GetAimPoint(200f, Layers.ShootMask, out RaycastHit ch, out bool camHit);
            PhysicsUtil.Raycast(w.MuzzlePosition, w.AimForward, 200f, Layers.ShootMask, player.transform, out RaycastHit wh);
            return $"camHit={(camHit ? ch.collider.name : "none")}@{aim:F2} weapAim={w.AimPoint:F2} muzzle={w.MuzzlePosition:F2} " +
                   $"weapHit={(wh.collider != null ? wh.collider.name : "none")}@{wh.point:F2} aimErr={w.AimError:F2} spread={w.CurrentSpread:F2}";
        }

        // "x,y,z,dx,dy,dz[,거리]": 환경+캐릭터 레이캐스트 결과 (레벨 지오메트리 확인용)
        public static string Ray(string arg)
        {
            float[] v = System.Array.ConvertAll(arg.Split(','), x => float.Parse(x, CultureInfo.InvariantCulture));
            var o = new Vector3(v[0], v[1], v[2]);
            var d = new Vector3(v[3], v[4], v[5]).normalized;
            float len = v.Length > 6 ? v[6] : 10f;
            return Physics.Raycast(o, d, out RaycastHit h, len, Layers.ShootMask, QueryTriggerInteraction.Ignore)
                ? $"{h.collider.name} layer={LayerMask.LayerToName(h.collider.gameObject.layer)} point={h.point:F3} dist={h.distance:F3} bounds={h.collider.bounds.min:F2}~{h.collider.bounds.max:F2}"
                : "none";
        }

        public static string Teleport(string arg)
        {
            var player = PC();
            string[] p = arg.Split(',');
            player.Motor.Teleport(new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture)));
            return "ok";
        }

        public static string Report()
        {
            var sb = new StringBuilder();
            var player = PC();
            if (player != null)
            {
                SurvivorMotor m = player.Motor;
                sb.Append($"pos={player.transform.position:F2} vel={m.Velocity:F2} speed={m.PlanarVelocity.magnitude:F2} ");
                sb.Append($"grounded={m.IsGrounded} crouch={m.CrouchAmount:F2} sprint={m.IsSprinting} aim={player.IsAiming} ");
                sb.Append($"bodyYaw={player.transform.eulerAngles.y:F1} light={(player.Flashlight != null && player.Flashlight.IsOn ? "on" : "off")} ");
                sb.Append($"pk={m.ParkourKind}:{m.ParkourProgress:F2} pkFail={m.ParkourFail} ccH={m.Controller.height:F2} cc={(m.Controller.enabled ? "on" : "off")} ");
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
                              $"aimErr={w.AimError:F2} spread={w.CurrentSpread:F2} bob={w.MoveBob:F2} lowered={w.IsLowered} holstered={w.Holstered} drag={m.IsDragging} " +
                              $"arm={w.ArmStamina:F2}{(w.ArmExhausted ? "(지침)" : "")} inertia={w.ArmInertia:F2} steady={w.SteadyAim:F2} armDrain={w.ArmDrainRate:F2}/s ");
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
            var player = PC();
            GameDatabase db = GameDatabase.I;
            WeaponData d = weaponName switch
            {
                "pistol" => db.pistol, "smg" => db.smg, "shotgun" => db.pumpShotgun,
                "rifle" => db.assaultRifle, "hunting" => db.huntingRifle,
                "axe" => db.fireAxe, "bat" => db.baseballBat, "machete" => db.machete, "vector" => db.vector, _ => null,
            };
            if (d == null) return "unknown weapon";
            player.Weapons.Give(d);
            return "gave " + d.name;
        }

        // "탄창[,예비]": 지금 든 무기의 탄 수 (내 생존자, 소유자에서 바로)
        public static string Ammo(string arg)
        {
            var player = PC();
            WeaponHandler w = player.Weapons;
            if (w.Current == null) return "no weapon";
            string[] p = arg.Split(',');
            w.Current.magazine = Mathf.Clamp(int.Parse(p[0]), 0, w.Current.data.magazineSize);
            if (p.Length > 1) w.Current.reserve = Mathf.Max(0, int.Parse(p[1]));
            return $"{w.Current.data.name} {w.Current.magazine}/{w.Current.reserve} (max {w.MaxReserve(w.Current)})";
        }

        // "p|off": 재장전을 시작해 진행도 p(0~1) 에 멈춰 둔다 (팔·장전 소품·장전 손잡이 자세 촬영). off = 풀고 끝까지 진행
        public static string ReloadPose(string arg)
        {
            WeaponHandler w = PC().Weapons;
            if (arg == "off")
            {
                w.DevReloadPin = -1f;
                return "unpinned";
            }
            float p = float.Parse(arg, CultureInfo.InvariantCulture);
            if (!w.IsReloading)
            {
                if (w.Current != null && w.Current.magazine >= w.Current.data.magazineSize) w.Current.magazine = w.Current.data.magazineSize - 1;
                w.RequestReload();
            }
            w.DevReloadPin = p;
            WeaponModel m = w.Model;
            string rig = m != null && m.reloadRig != null ? $" fold={m.reloadRig.Fold:F2} pull={m.reloadRig.Pull:F2}" : "";
            string rounds = m != null && m.rounds != null ? $" magShown={m.rounds.Shown}" : "";
            return $"reloading={w.IsReloading} tac={w.TacticalReload} p={w.ReloadProgress:F2}{rig}{rounds} mag={(w.Current != null ? w.Current.magazine : -1)}" +
                   $" magObj={(m != null && m.magazine != null ? m.magazine.activeSelf.ToString() : "-")}";
        }

        // 지금 든 총의 장전 손잡이 부품(GunReloadRig) 상태: 꺾임·당김 + 부품별 쉬는 자리에서 움직인 거리 (사격 왕복·재장전 확인)
        public static string GunRig(string arg)
        {
            WeaponModel m = PC().Weapons.Model;
            if (m == null || m.reloadRig == null) return "no reload rig";
            GunReloadRig rig = m.reloadRig;
            var sb = new StringBuilder($"{m.name} fold={rig.Fold:F2} pull={rig.Pull:F2}");
            foreach (Transform t in rig.slides)
                if (t != null) sb.Append($" {t.name}=({t.localPosition.x:F3},{t.localPosition.y:F3},{t.localPosition.z:F3})");
            return sb.ToString();
        }

        // 인벤토리: "" = 모든 생존자 상태 / "list" = 장비 목록 / "장비이름[,생존자 이름]" = 착용 (호스트) / "clear[,생존자]" = 모두 벗기
        public static string Gear(string arg)
        {
            GameDatabase db = GameDatabase.I;
            if (string.IsNullOrEmpty(arg))
            {
                var sb = new StringBuilder();
                foreach (Survivor s in Survivor.All)
                    sb.Append($"[{s.displayName} {(s.Inventory != null ? s.Inventory.Describe() : "-")}] ");
                return sb.ToString();
            }
            if (arg == "list") return string.Join(" ", System.Array.ConvertAll(db.gear, g => g != null ? $"{g.name}({g.displayName}: {g.Summary})" : "null"));
            string[] p = arg.Split(',');
            Survivor target = p.Length > 1 ? FindSurvivor(p[1].Trim()) : PC().GetComponent<Survivor>();
            if (target == null || target.Inventory == null) return "no survivor";
            if (p[0] == "clear")
            {
                target.Inventory.Clear();
                return target.displayName + " " + target.Inventory.Describe();
            }
            GearData gear = db.FindGear(p[0].Trim());
            if (gear == null) return "unknown gear (list)";
            GearData old = target.Inventory.Equip(gear);
            return $"{target.displayName} {target.Inventory.Describe()}{(old != null ? $" (벗음 {old.name})" : "")}";
        }

        static Survivor FindSurvivor(string name)
        {
            foreach (Survivor s in Survivor.All)
                if (s.displayName == name) return s;
            return null;
        }

        // ---------------- 투척물 ----------------

        static ThrowableType ParseThrowable(string s) => s.Trim().ToLowerInvariant() switch
        {
            "frag" or "grenade" => ThrowableType.Frag,
            "smoke" => ThrowableType.Smoke,
            "molotov" or "fire" => ThrowableType.Molotov,
            "pipe" or "pipebomb" => ThrowableType.PipeBomb,
            "bile" => ThrowableType.Bile,
            _ => ThrowableType.None,
        };

        // "종류[,생존자 이름]": 투척물 지급 (들고 있던 것은 버린다, 호스트). 종류 = frag|smoke|molotov|pipe|bile
        public static string GiveThrow(string arg)
        {
            string[] p = arg.Split(',');
            ThrowableType t = ParseThrowable(p[0]);
            if (t == ThrowableType.None) return "unknown (frag|smoke|molotov|pipe|bile)";
            Survivor target = p.Length > 1 ? FindSurvivor(p[1].Trim()) : Survivor.Local;
            if (target == null || target.Items == null) return "no survivor";
            if (!Net.IsAuthority) return "host only";
            target.Items.ServerClearThrowable();
            bool ok = target.Items.Give(t);
            return $"{target.displayName} {(ok ? "got" : "failed")} {t}";
        }

        // "종류,앞 거리[,높이]": 내 앞 그 거리 자리에 바로 투척물을 떨어뜨린다 (호스트 — 효과 확인용, 조작 없이)
        public static string DropThrow(string arg)
        {
            string[] p = arg.Split(',');
            ThrowableType t = ParseThrowable(p[0]);
            var player = PC();
            if (t == ThrowableType.None || player == null) return "usage: frag|smoke|molotov|pipe|bile,distance[,height]";
            float dist = p.Length > 1 ? float.Parse(p[1]) : 8f;
            float h = p.Length > 2 ? float.Parse(p[2]) : 1.2f;
            Vector3 at = player.transform.position + player.cam.PlanarForward * dist + Vector3.up * h;
            ThrowableProjectile proj = ThrowableProjectile.Launch(t, at, Vector3.down * 0.5f, player.GetComponent<Survivor>());
            return proj != null ? $"dropped {t} at {at:F1}" : "failed";
        }

        // 투척물 상태: 내 손 · 날아가는/효과 중인 투사체 · 연막 · 불 · 유인
        // 거치 무기: 인자 없음 = 목록 (종류·조작자·방향·과열) / n = 내 생존자를 n 번째 총 뒤로 옮겨 붙잡기 (호스트) / off = 내리기 / heat,x = 내 과열 값
        public static string Mount(string arg)
        {
            arg = (arg ?? "").Trim();
            Survivor me = Survivor.Local;
            WeaponHandler w = me != null ? me.Weapons : null;
            if (arg == "off")
            {
                if (w == null) return "no local survivor";
                w.RequestDismount();
                return $"dismount requested (mounted={w.Mounted})";
            }
            if (arg.StartsWith("heat,"))
            {
                if (w == null || !w.Mounted) return "not mounted";
                w.DevSetMountHeat(float.Parse(arg.Substring(5), System.Globalization.CultureInfo.InvariantCulture));
                return $"heat={w.MountHeat:F2} over={w.MountOverheated}";
            }
            if (int.TryParse(arg, out int n))
            {
                if (n < 0 || n >= MountedGun.All.Count || me == null) return $"no gun {n} (count {MountedGun.All.Count})";
                if (!Net.IsAuthority) return "host only (클라이언트는 실제 E 로)";
                MountedGun g = MountedGun.All[n];
                if (me.Motor != null) me.Motor.Teleport(g.OperatorSpot(g.Yaw), g.Yaw);
                g.Interact(me.GetComponent<Interactor>());
                return $"mount {n} {g.type} → operator={(g.Operator != null ? g.Operator.name : "-")}";
            }
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < MountedGun.All.Count; i++)
            {
                MountedGun g = MountedGun.All[i];
                Survivor op = g.Operator;
                sb.Append($"{i} {g.type} pos={g.transform.position:F1} base={g.BaseYaw:F0} limit={g.yawLimit:F0} yaw={g.Yaw:F0} pitch={g.Pitch:F0} " +
                          $"op={(op != null ? op.name : "-")} heat={g.Heat01:F2} over={g.Overheated} {g.DescribeState()}" +
                          $"{(me != null ? $" dist={Vector3.Distance(me.Position, g.transform.position):F1}" : "")}").Append('\n');
            }
            if (w != null)
                sb.Append($"me mounted={w.Mounted} heat={w.MountHeat:F2} over={w.MountOverheated} spin={w.MountSpinUp:F2} spread={w.MountSpread:F2} aim={w.MountAimPoint:F1} holstered={w.Holstered}");
            return sb.ToString();
        }

        public static string ThrowInfo()
        {
            var sb = new System.Text.StringBuilder();
            Survivor me = Survivor.Local;
            if (me != null && me.Items != null) sb.Append(me.Items.DescribeThrow()).Append('\n');
            foreach (ThrowableProjectile t in ThrowableProjectile.All)
                sb.Append($"proj {t.Type} triggered={t.Triggered} pos={t.transform.position:F1} effect={t.EffectPosition:F1} age={Net.Now - t.ThrownAt:F1}" +
                          $"{(t.Smoke != null ? " smoke=" + t.Smoke.Stats : "")}{(t.Fire != null ? $" fire patches={t.Fire.PatchCount} left={t.Fire.Remaining:F1}" : "")}\n");
            sb.Append($"smokeVolumes={SmokeVolume.Active.Count} fires={FireArea.Active.Count} lures={Lure.Active.Count} smokeView={SmokeView.Amount:F2}");
            foreach (Lure l in Lure.Active) sb.Append($"\nlure {l.kind} pos={l.Position:F1} left={l.until - Time.time:F1}");
            int lured = 0, biled = 0, victims = 0;
            foreach (CommonInfected z in CommonInfected.All)
            {
                if (z.IsDead) continue;
                if (z.LureGoal != null) lured++;
                if (z.IsBiled) biled++;
                if (z.LureVictim != null) victims++;
            }
            sb.Append($"\ncommons lured={lured} biled={biled} attackingBiled={victims}");
            return sb.ToString();
        }

        // "x,y,z,x2,y2,z2": 두 점 사이 시야가 연막에 막히나 (AI 의 눈)
        public static string SmokeSight(string arg)
        {
            float[] v = System.Array.ConvertAll(arg.Split(','), float.Parse);
            Vector3 a = new Vector3(v[0], v[1], v[2]), b = new Vector3(v[3], v[4], v[5]);
            float len = 0f;
            foreach (SmokeVolume s in SmokeVolume.Active) len += s.SmokeLength(a, b);
            return $"geometry={PhysicsUtil.HasLineOfSight(a, b)} smokeLen={len:F2} blocked={SmokeVolume.BlocksSight(a, b)} canSee={PhysicsUtil.CanSee(a, b)}";
        }

        // 조준경 시점 상태
        public static string Scope()
        {
            var cam = Object.FindAnyObjectByType<ThirdPersonCamera>();
            ScopeView sv = ScopeView.I;
            return $"aiming={cam.IsAiming} blend={cam.AimBlend:F2} scope={(sv != null ? sv.Amount : -1f):F2} fov={cam.Cam.fieldOfView:F1} " +
                   $"camPos={cam.transform.position:F2} look={cam.LookPosition:F2} eye={cam.ScopeEye:F2} sens={cam.ScopeSensitivity:F2}" +
                   (sv != null && sv.Pip && sv.ScopeCamera != null ? $" pip lensFov={sv.ScopeCamera.fieldOfView:F1} lensCam={sv.ScopeCamera.transform.position:F2} lensFwd={sv.ScopeCamera.transform.forward:F3}" : " pip=off");
        }

        // 조준경 방식 비교: "pip|legacy[,arms|noarms]" — legacy = 렌즈가 있어도 예전 방식(본 카메라 전체 줌), noarms = PiP 에서 몸을 지움 (머리 뼈 접기 대신)
        public static string ScopeMode(string arg)
        {
            string[] a = (arg ?? "").Split(',');
            if (a[0].Length > 0) ScopeView.ForceLegacy = a[0].Trim() == "legacy";
            if (a.Length > 1 && ScopeView.I != null) ScopeView.I.keepArms = a[1].Trim() != "noarms";
            return $"legacy={ScopeView.ForceLegacy} keepArms={(ScopeView.I != null && ScopeView.I.keepArms)}";
        }

        // 프로파일러 켜기/끄기 (개발 빌드에서 드로우콜 같은 렌더 카운터는 프로파일러가 켜져 있어야 잡힌다)
        public static string ProfilerOn(string arg)
        {
            bool on = arg != "0";
            // 프레임을 기록해야 렌더 카운터가 찬다 → 임시 파일로 바이너리 기록 (끄면 멈춤)
            if (on)
            {
                UnityEngine.Profiling.Profiler.logFile = System.IO.Path.Combine(Application.temporaryCachePath, "l4d_profile");
                UnityEngine.Profiling.Profiler.enableBinaryLog = true;
            }
            UnityEngine.Profiling.Profiler.enabled = on;
            if (!on) UnityEngine.Profiling.Profiler.enableBinaryLog = false;
            return $"profiler={UnityEngine.Profiling.Profiler.enabled} supported={UnityEngine.Profiling.Profiler.supported} log={UnityEngine.Profiling.Profiler.logFile}";
        }

        // 플레이어 주변 반경 25m 링에 좀비 n 마리 (추적 상태로)
        public static string SpawnHorde(string arg)
        {
            int count = int.Parse(arg);
            var player = PC();
            Survivor target = player.GetComponent<Survivor>();
            GameObject prefab = GameDatabase.I.commonInfected;
            int spawned = 0;
            for (int i = 0; i < count * 3 && spawned < count; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * Random.Range(20f, 30f);
                Vector3 p = player.transform.position + new Vector3(c.x, 0f, c.y);
                if (!UnityEngine.AI.NavMesh.SamplePosition(p, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                var z = InfectedPool.Get(hit.position, Quaternion.identity).GetComponent<CommonInfected>();
                Net.Spawn(z.gameObject);
                z.BeginChase(target);
                spawned++;
            }
            return $"spawned {spawned}";
        }

        // 좀비 풀: 인자 0|1 = 끄고 켬 (A/B — 끄면 예전처럼 Instantiate/Destroy), "prewarm,n" = n 까지 미리 만들기. 반환 = 풀 상태
        public static string Pool(string arg)
        {
            string a = (arg ?? "").Trim();
            if (a == "0" || a == "1") InfectedPool.Enabled = a == "1";
            else if (a.StartsWith("prewarm")) InfectedPool.Prewarm(int.Parse(a.Split(',')[1]), PC().transform.position);
            else if (a == "check")
            {
                // 살아 있는 좀비가 모두 처음 상태인가 (풀에서 다시 쓰인 개체의 잔재: 잘린 자리·꺼진 렌더러·Debris 레이어·물리)
                int n = 0, bad = 0;
                var sb = new StringBuilder();
                foreach (CommonInfected z in CommonInfected.All)
                {
                    n++;
                    string m = z.DebugReuseMismatch();
                    if (m == null) continue;
                    bad++;
                    if (bad <= 5) sb.Append(m).Append(" | ");
                }
                return $"checked {n} alive, mismatch {bad} {sb} · {InfectedPool.Describe()}";
            }
            return InfectedPool.Describe();
        }

        // AI LOD: 인자 0|1 = 끄고 켬 (A/B). 반환 = 단계별 좀비 수(평온/추적)
        public static string AiLod(string arg)
        {
            string a = (arg ?? "").Trim();
            if (a == "0" || a == "1") CommonInfected.LodEnabled = a == "1";
            var calm = new int[3];
            var chase = new int[3];
            foreach (CommonInfected z in CommonInfected.All)
            {
                if (z.IsDead) continue;
                int t = Mathf.Clamp(z.LodTier, 0, 2);
                if (z.IsCalm) calm[t]++;
                else chase[t]++;
            }
            return $"lod={(CommonInfected.LodEnabled ? "on" : "off")} near(<{CommonInfected.LodNear:F0}m) calm {calm[0]} chase {chase[0]} · " +
                   $"mid calm {calm[1]} chase {chase[1]} · far(>={CommonInfected.LodFar:F0}m) calm {calm[2]} chase {chase[2]}";
        }

        // 생성 비용: "n[,chase[,최소m,최대m]]" = 플레이어 둘레(기본 20~30m)에 좀비 n 마리를 한 프레임에 띄우는 시간·할당 (풀/Instantiate 비교, 호스트).
        // "despawn" = 그동안 띄운 것을 모두 돌려놓는 시간
        static readonly List<CommonInfected> BenchSpawned = new List<CommonInfected>();
        public static string SpawnBench(string arg)
        {
            string[] a = (arg ?? "").Split(',');
            long alloc0 = System.GC.GetAllocatedBytesForCurrentThread();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            if (a[0].Trim() == "despawn")
            {
                int d = 0;
                foreach (CommonInfected z in BenchSpawned)
                    if (z != null && z.isActiveAndEnabled) { Net.Despawn(z.gameObject); d++; }
                BenchSpawned.Clear();
                sw.Stop();
                return $"despawned {d} in {sw.Elapsed.TotalMilliseconds:F2}ms ({sw.Elapsed.TotalMilliseconds / Mathf.Max(1, d):F3}ms each) alloc {(System.GC.GetAllocatedBytesForCurrentThread() - alloc0) / 1024}KB · {InfectedPool.Describe()}";
            }
            int count = int.Parse(a[0]);
            bool chase = a.Length > 1 && a[1].Trim() == "chase";
            float rMin = a.Length > 3 ? float.Parse(a[2], CultureInfo.InvariantCulture) : 20f;
            float rMax = a.Length > 3 ? float.Parse(a[3], CultureInfo.InvariantCulture) : 30f;
            var player = PC();
            Survivor target = player.GetComponent<Survivor>();
            var points = new List<Vector3>();
            for (int i = 0; i < count * 8 && points.Count < count; i++)
            {
                Vector2 c = Random.insideUnitCircle.normalized * Random.Range(rMin, rMax);
                if (UnityEngine.AI.NavMesh.SamplePosition(player.transform.position + new Vector3(c.x, 0f, c.y), out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas))
                    points.Add(hit.position);
            }
            alloc0 = System.GC.GetAllocatedBytesForCurrentThread();
            int reused0 = InfectedPool.Reused, created0 = InfectedPool.Created;
            sw.Restart();
            foreach (Vector3 p in points)
            {
                var z = InfectedPool.Get(p, Quaternion.Euler(0f, Random.Range(0f, 360f), 0f)).GetComponent<CommonInfected>();
                Net.Spawn(z.gameObject);
                if (chase) z.BeginChase(target);
                BenchSpawned.Add(z);
            }
            sw.Stop();
            long kb = (System.GC.GetAllocatedBytesForCurrentThread() - alloc0) / 1024;
            return $"spawned {points.Count} in {sw.Elapsed.TotalMilliseconds:F2}ms ({sw.Elapsed.TotalMilliseconds / Mathf.Max(1, points.Count):F3}ms each) alloc {kb}KB " +
                   $"(reused {InfectedPool.Reused - reused0}, created {InfectedPool.Created - created0}) · {InfectedPool.Describe()}";
        }

        // "x,y,z[,yaw]" 에 배회 좀비 한 마리 (호스트). yaw = 바라보는 방향 (기본 180 = -z)
        public static string SpawnCommonAt(string arg)
        {
            string[] p = arg.Split(',');
            var pos = new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture));
            float yaw = p.Length > 3 ? float.Parse(p[3], CultureInfo.InvariantCulture) : 180f;
            if (!UnityEngine.AI.NavMesh.SamplePosition(pos, out var hit, 3f, UnityEngine.AI.NavMesh.AllAreas)) return "no navmesh";
            GameObject go = InfectedPool.Get(hit.position, Quaternion.Euler(0f, yaw, 0f));
            Net.Spawn(go);
            return $"spawned at {hit.position:F1} id={Net.IdOf(go.transform)}";
        }

        public static string Zombies()
        {
            int idle = 0, chase = 0, attack = 0, stagger = 0, limp = 0, crawl = 0, oneArm = 0, noArms = 0;
            float nearest = float.MaxValue;
            var player = PC();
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
                if (z.IsCrawling) crawl++;
                else if (z.IsLimping) limp++;
                if (z.ArmsLost == 1) oneArm++;
                else if (z.ArmsLost == 2) noArms++;
                if (player != null) nearest = Mathf.Min(nearest, Vector3.Distance(z.transform.position, player.transform.position));
            }
            return $"alive={CommonInfected.All.Count} calm={idle} chase={chase} attack={attack} stagger={stagger} nearest={nearest:F1} " +
                   $"limp={limp} crawl={crawl} oneArm={oneArm} noArms={noArms}";
        }

        // 가까운 순 n 마리 (살아 있는 커먼)
        static List<CommonInfected> NearestCommons(int n, int skip = 0)
        {
            var player = PC();
            Vector3 from = player != null ? player.transform.position : Vector3.zero;
            var list = new List<CommonInfected>(CommonInfected.All);
            list.RemoveAll(z => z.IsDead);
            list.Sort((a, b) => (a.transform.position - from).sqrMagnitude.CompareTo((b.transform.position - from).sqrMagnitude));
            list.RemoveRange(0, Mathf.Min(skip, list.Count));
            if (list.Count > n) list.RemoveRange(n, list.Count - n);
            return list;
        }

        static CommonInfected.Limb ParseLimbs(string s) => s.Trim().ToLowerInvariant() switch
        {
            "arml" => CommonInfected.Limb.ArmL, "armr" => CommonInfected.Limb.ArmR, "legl" => CommonInfected.Limb.LegL, "legr" => CommonInfected.Limb.LegR,
            "arms" => CommonInfected.Limb.Arms, "legs" => CommonInfected.Limb.Legs, "all" => CommonInfected.Limb.Arms | CommonInfected.Limb.Legs,
            _ => CommonInfected.Limb.None,
        };

        // 가까운 n 마리(기본 3): 체력, 잘린 부위, 부위별 누적 피해(왼팔/오른팔/왼다리/오른다리), 상태
        public static string Limbs(string arg)
        {
            int n = string.IsNullOrEmpty(arg) ? 3 : int.Parse(arg);
            var sb = new StringBuilder();
            foreach (CommonInfected z in NearestCommons(n))
                sb.Append($"[id={Net.IdOf(z.transform)} hp={z.GetComponent<Health>().Current:F1} severed={z.Severed} limbDmg={z.DebugLimbDamage} state={z.CurrentState}] ");
            return sb.ToString();
        }

        // "armL|armR|legL|legR|arms|legs|all[,n[,skip]]" — 가까운 순으로 skip 마리를 건너뛰고 n 마리(기본 1)의 부위를 바로 뗀다 (호스트)
        public static string Dismember(string arg)
        {
            string[] p = arg.Split(',');
            CommonInfected.Limb limbs = ParseLimbs(p[0]);
            if (limbs == CommonInfected.Limb.None) return "unknown limb";
            int n = p.Length > 1 ? int.Parse(p[1]) : 1;
            var list = NearestCommons(n, p.Length > 2 ? int.Parse(p[2]) : 0);
            foreach (CommonInfected z in list) z.DevSever(limbs);
            return $"severed {limbs} on {list.Count}";
        }

        // "부위,원래피해[,n]" — 가까운 n 마리에 그 부위 총알 피해 (부위 배율 적용해서 넣음 → 부위 체력/본체 체력 계산 확인)
        public static string HurtPart(string arg)
        {
            string[] p = arg.Split(',');
            BodyPart part = p[0].Trim().ToLowerInvariant() switch
            {
                "head" => BodyPart.Head, "torso" => BodyPart.Torso, "arml" => BodyPart.ArmL, "armr" => BodyPart.ArmR,
                "legl" => BodyPart.LegL, "legr" => BodyPart.LegR, _ => BodyPart.None,
            };
            float raw = float.Parse(p[1], CultureInfo.InvariantCulture);
            int n = p.Length > 2 ? int.Parse(p[2]) : 1;
            float scale = part == BodyPart.Head ? CommonInfected.HeadDamageScale : part == BodyPart.Torso || part == BodyPart.None ? 1f : CommonInfected.LimbDamageScale;
            var sb = new StringBuilder();
            foreach (CommonInfected z in NearestCommons(n))
            {
                var h = z.GetComponent<Health>();
                h.TakeDamage(new DamageInfo
                {
                    amount = raw * scale, type = DamageType.Bullet, part = part, headshot = part == BodyPart.Head,
                    point = z.transform.position + Vector3.up, direction = -z.transform.forward, attackerTeam = Team.Survivor,
                });
                sb.Append($"hp={h.Current:F1} severed={z.Severed} state={z.CurrentState}; ");
            }
            return sb.ToString();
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
            var player = PC();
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
                          $"medkit={s.Items?.HasMedkit} pills={s.Items?.HasPills} throw={s.Items?.Throwable} item={s.Items?.Equipped} using={s.Items?.IsUsing}] ");
            }
            if (GameFlow.I != null) sb.Append($"gameOver={GameFlow.I.IsGameOver}");
            return sb.ToString();
        }

        public static string Director()
        {
            AIDirector d = AIDirector.I;
            if (d == null) return "no director";
            var sb = new StringBuilder($"tempo={d.CurrentTempo} maxIntensity={d.MaxIntensity:F2} roarReady={d.RoarReadyIn:F0}s roaring={(d.Roarer != null ? d.Roarer.name : "-")} " +
                $"roars={d.RoarsStarted}/{d.RoarsCompleted}/{d.RoarsCancelled}(start/horde/cut) panic={d.PanicActive} pending={d.PendingSpawns} " +
                $"specials pre={d.PrePopulatedSpecials} mob={d.MobSpecials} awake={AIDirector.AwakeSpecials} | ");
            return sb.Append(Zombies()).ToString();
        }

        // "0" = 디렉터 정지 (스폰 없음), "1" = 재개 (호스트)
        public static string DirectorActive(string arg)
        {
            if (AIDirector.I == null) return "no director";
            AIDirector.I.enabled = arg != "0";
            return $"director enabled={AIDirector.I.enabled}";
        }

        public static string Mob(string arg) => $"mob {AIDirector.I.SpawnMob(int.Parse(arg), "테스트 호드")}";

        // 잠든 좀비 (호스트): "" = 목록 (가까운 순 8: 거리·경고 인식 남은 초), "n" = 나에게 가까운 평온한 커먼 n 마리를 재움, "wake" = 모두 깨움 (무리 경보 없이)
        public static string Sleep(string arg)
        {
            Survivor me = Survivor.Local;
            Vector3 at = me != null ? me.Position : Vector3.zero;
            var list = new List<CommonInfected>();
            foreach (CommonInfected z in CommonInfected.All)
                if (!z.IsDead) list.Add(z);
            list.Sort((a, b) => (a.transform.position - at).sqrMagnitude.CompareTo((b.transform.position - at).sqrMagnitude));
            arg = (arg ?? "").Trim();
            if (arg == "wake")
            {
                int w = 0;
                foreach (CommonInfected z in list)
                    if (z.IsSleeping) { z.Alert(me, false); w++; }
                return $"woke {w}";
            }
            if (int.TryParse(arg, out int n))
            {
                int k = 0;
                foreach (CommonInfected z in list)
                    if (k < n && z.IsCalm && !z.IsSleeping) { z.SetSleeping(); k++; }
                return $"slept {k}";
            }
            var sb = new StringBuilder();
            int sleeping = 0;
            foreach (CommonInfected z in list) if (z.IsSleeping) sleeping++;
            sb.Append($"sleeping={sleeping}/{list.Count} warnings={CommonInfected.SleepWarnings} noise emitted={Noise.Emitted} throttled={Noise.Throttled} | ");
            int shown = 0;
            foreach (CommonInfected z in list)
            {
                if (shown++ >= 8) break;
                sb.Append($"[{z.CurrentState} d={Vector3.Distance(z.transform.position, at):F1} warn={z.SleepWarnLeft:F1} g={z.GroupId} pos={z.transform.position:F1}] ");
            }
            return sb.ToString();
        }

        // 락픽 (2026-12-01): "" = 상태 (생존자별 락픽·따는 중, 미니게임, 잠긴 사물함·상자), "give,n[,생존자]" = 락픽 n 개 (호스트),
        // "align" = 미니게임 피스를 다음 원판 홈에 맞춤 (내 화면), "reset" = 사물함·상자를 다시 잠금 (호스트)
        public static string Lockpick(string arg)
        {
            string[] p = (arg ?? "").Split(',');
            string cmd = p[0].Trim();
            if (cmd == "give")
            {
                int n = p.Length > 1 ? int.Parse(p[1]) : 3;
                Survivor who = p.Length > 2 ? FindSurvivor(p[2].Trim()) : Survivor.Local;
                if (who == null || who.Inventory == null) return "no survivor";
                who.Inventory.ServerAddLockpicks(n);
                return $"{who.displayName} lockpicks={who.Inventory.Lockpicks}";
            }
            if (cmd == "align")
            {
                if (LockpickGame.I != null) LockpickGame.I.DevAlign();
                return LockpickGame.I != null ? LockpickGame.I.Describe() : "closed";
            }
            if (cmd == "reset")
            {
                int r = 0;
                foreach (LockedContainer c in Object.FindObjectsByType<LockedContainer>(FindObjectsInactive.Exclude)) { c.ServerRestock(); r++; }
                return $"reset {r}";
            }
            var sb = new StringBuilder($"started={SurvivorInventory.PicksStarted} ok={SurvivorInventory.PicksSucceeded} fail={SurvivorInventory.PicksFailed} | ");
            foreach (Survivor s in Survivor.All)
                if (s.Inventory != null) sb.Append($"[{s.displayName} picks={s.Inventory.Lockpicks} picking={(s.Inventory.PickTarget != null ? s.Inventory.PickTarget.name : "-")}] ");
            sb.Append("| game: ").Append(LockpickGame.I != null ? LockpickGame.I.Describe() : "closed").Append(" | ");
            foreach (LockedContainer c in Object.FindObjectsByType<LockedContainer>(FindObjectsInactive.Exclude)) sb.Append(c.Describe()).Append(' ');
            return sb.ToString();
        }

        // 감염자 이동 링크·건너기·덮치기 (호스트): "rebuild" = 링크 다시 만들기
        public static string Links(string arg)
        {
            if ((arg ?? "").Trim() == "rebuild" && AIDirector.I != null)
            {
                AIDirector.I.StartCoroutine(InfectedLinks.Build());
                return "rebuilding";
            }
            int leaping = 0;
            foreach (CommonInfected z in CommonInfected.All)
                if (z.CurrentState == CommonInfected.State.Leap) leaping++;
            var sb = new StringBuilder($"links={InfectedLinks.Count} climb={InfectedLinks.Climbs} samples={InfectedLinks.Samples} ms={InfectedLinks.BuildMs:F0} ready={InfectedLinks.Ready} " +
                $"leapsStarted={CommonInfected.LeapsStarted} leapingNow={leaping} lunges={CommonInfected.Lunges} roofSpawns={(AIDirector.I != null ? AIDirector.I.SpawnedFromRoof : 0)}");
            Survivor me = Survivor.Local;
            if (me != null)
            {
                // 나와 가까운 링크 5개
                var list = new List<(float d, Vector3 a, Vector3 b)>();
                foreach (var e in InfectedLinks.Ends) list.Add(((e.a - me.Position).sqrMagnitude, e.a, e.b));
                list.Sort((x, y) => x.d.CompareTo(y.d));
                for (int i = 0; i < Mathf.Min(5, list.Count); i++) sb.Append($" [{list[i].a:F1}→{list[i].b:F1} d={Mathf.Sqrt(list[i].d):F0}]");
            }
            return sb.ToString();
        }

        // 포효 시험 (호스트): 쿨다운을 지우고 내 생존자에게 가장 가까운 평온한 커먼이 나를 알아챈 것으로 (→ 포효). "reset" = 쿨다운만
        public static string Roar(string arg)
        {
            AIDirector d = AIDirector.I;
            if (d == null) return "no director";
            if (!d.IsActive) d.Activate();
            d.ResetRoar();
            if (arg == "reset") return Director();
            Survivor me = Survivor.Local;
            if (me == null) return "no local survivor";
            CommonInfected best = null;
            float bd = float.MaxValue;
            foreach (CommonInfected z in CommonInfected.All)
            {
                if (!z.IsCalm || z.IsDead) continue;
                float dd = (z.transform.position - me.Position).sqrMagnitude;
                if (dd < bd) { bd = dd; best = z; }
            }
            if (best == null) return "no calm common";
            best.Alert(me);
            return $"{best.name} d={Mathf.Sqrt(bd):F1} state={best.CurrentState} group={best.GroupId} | " + Director();
        }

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
                if (!b.enabled) continue;
                var s = b.GetComponent<Survivor>();
                WeaponInstance w = s.Weapons.Current;
                float toPlayer = Survivor.Local != null ? Vector3.Distance(Survivor.Local.Position, s.Position) : -1f;
                sb.Append($"[{s.displayName} {b.CurrentActivity} pos={s.Position:F1} hp={s.SurvivorHealth.Total:F0}{(s.IsIncapacitated ? "(down)" : "")} " +
                          $"{(w != null ? $"{w.data.name} {w.magazine}/{w.reserve}" : "-")} d={toPlayer:F1} aimErr={s.Weapons.AimError:F1} " +
                          $"body={s.transform.eulerAngles.y:F0} gun={PlayerController.GunYaw(s.Weapons, 0f):F0} twist={Mathf.DeltaAngle(PlayerController.GunYaw(s.Weapons, 0f), s.transform.eulerAngles.y):F0}] ");
            }
            return sb.ToString();
        }

        // 봇 한 명을 다운시킨다 (소생 테스트)
        // ---------------- PVP 모닥불 (숨은 역할) ----------------

        // "[명령]": 상태(날짜·낮밤·역할·체온·장작·불·고철·헬기) / role,이름,cult|surv (역할 바꾸기) / skip (다음 낮·밤으로) / day,n (n일차 낮으로)
        //   / fuel,x · warm,x[,이름] · wood,n[,wet][,이름] · scrap,n / bell / rescue (마지막 밤 끝 = 헬기) / end,s|c / altar,이름 (제단 효과를 바로) / raid,n. 호스트
        public static string Holdout(string arg) => L4D.Holdout.I != null ? L4D.Holdout.I.DevCommand((arg ?? "").Trim()) : "no Holdout";

        // 동상 오버랩 (모닥불): "" = 상태 / "0~1" = 진행도 강제 (촬영·비교, 1 = 맥박까지) / "off" = 체온대로
        public static string Frost(string arg)
        {
            arg = (arg ?? "").Trim();
            if (arg == "off") FrostOverlay.DevOverride = -1f;
            else if (arg.Length > 0) FrostOverlay.DevOverride = Mathf.Clamp01(float.Parse(arg, CultureInfo.InvariantCulture));
            Survivor me = Survivor.Local;
            string warm = L4D.Holdout.I != null && me != null ? $"{L4D.Holdout.I.Warmth(me.Slot):F0}% ({L4D.Holdout.ColdNames[L4D.Holdout.I.ColdStage(me.Slot)]})" : "-";
            return $"override={(FrostOverlay.DevOverride >= 0f ? FrostOverlay.DevOverride.ToString("F2") : "off")} shown={HoldoutHUD.FrostShown:F2} target={HoldoutHUD.FrostTarget:F2} cold={HoldoutHUD.ColdAmount:F2} warmth={warm}";
        }

        // "이름[,me]": 그 생존자를 처치 (me = 내가 쏜 것으로, 아니면 환경 피해). 호스트
        public static string PvpKill(string arg) => Hit(arg, true, () => L4D.Holdout.I != null ? L4D.Holdout.I.DevCommand("") : DM());

        // "이름[,me]": 다운시키기 (팀 라운드전 다운 — 한 번만 큰 피해). 호스트
        public static string DMDown(string arg) => Hit(arg, false, DM);

        // 큰 피해: kill = 다운된 채로 남지 않게 한 번 더 (다운 → 마무리)
        static string Hit(string arg, bool kill, System.Func<string> report)
        {
            string[] a = (arg ?? "").Split(',');
            Survivor me = Survivor.Local;
            foreach (Survivor s in Survivor.All)
            {
                if (s.displayName != a[0].Trim() || !s.IsAlive) continue;
                bool byMe = a.Length > 1 && a[1].Trim() == "me" && me != null && me != s;
                for (int i = 0; i < (kill ? 2 : 1) && s.IsAlive; i++)
                    s.SurvivorHealth.TakeDamage(new DamageInfo
                    {
                        amount = 9999f, type = byMe ? DamageType.Bullet : DamageType.Zone, point = s.ChestPosition,
                        attacker = byMe ? me.gameObject : null, attackerTeam = byMe ? Team.Survivor : Team.Neutral, headshot = byMe,
                    });
            }
            return report();
        }

        // ---------------- PVP 데스매치 ----------------

        // 방식·카운트다운·남은 시간·팀 점수·슬롯별 팀/생존/부활/처치/사망/체력
        public static string DM() => Deathmatch.I != null ? Deathmatch.I.Describe() : "no Deathmatch";

        // "team|ffa|rounds": 방식 바꾸기 + 점수·시간 초기화 (모두 부활 지점 / 라운드전은 진영으로). 호스트
        public static string DMMode(string arg) => Deathmatch.I != null ? Deathmatch.I.DevSetMode((arg ?? "").Trim()) : "no Deathmatch";

        // 팀 라운드전 앞당기기: 준비 중 = 바로 시작 / 진행 중 = 지금 시간 종료(생존 인원·체력으로 판정) / 결과 중 = 바로 다음 라운드. 호스트
        public static string DMRound() => Deathmatch.I != null ? Deathmatch.I.DevRoundSkip() : "no Deathmatch";

        // 남은 시간을 n 초로 (시간 종료 판정 시험). 호스트
        public static string DMTime(string arg) => Deathmatch.I != null ? Deathmatch.I.DevTimeLeft(float.Parse(arg, CultureInfo.InvariantCulture)) : "no Deathmatch";

        // "이름[,me]": 처치 (PvpKill 과 같음 — me = 내가 쏜 것으로, 카운트다운·부활 보호 중엔 피해 0). 호스트
        public static string DMKill(string arg)
        {
            PvpKill(arg);
            return DM();
        }

        // "무기[,거리;거리…][,ground]": 총성을 거리마다 하나씩 재생해 리스너 출력 피크를 잰다 (음악·환경음 끄고). 결과는 GunshotStatus
        //   무기 = pistol|smg|rifle|shotgun|hunting|vector, ground = 수평(레벨 차폐 포함 — 기본은 위 25°로 차폐 없이)
        public static string GunshotTest(string arg)
        {
            string[] p = arg.Split(',');
            WeaponData w = WeaponByName(p[0].Trim());
            if (w == null || w.sounds == null || w.sounds.fire == null) return "no weapon " + p[0];
            float[] dist = p.Length > 1 && p[1].Trim() != "ground"
                ? System.Array.ConvertAll(p[1].Split(';'), s => float.Parse(s, CultureInfo.InvariantCulture))
                : new[] { 5f, 25f, 50f, 75f, 100f, 150f, 200f, 300f, 450f, 600f };
            bool ground = arg.Contains("ground");
            DevTrace.BeginGunshotTest(w.sounds, dist, ground);
            return $"testing {w.name} at {string.Join(",", dist)}m (~{dist.Length * 4.5f:0}s) → GunshotStatus";
        }

        public static string GunshotStatus() => DevTrace.GunshotStatus;

        static WeaponData WeaponByName(string n)
        {
            GameDatabase db = GameDatabase.I;
            return n switch
            {
                "pistol" => db.pistol, "smg" => db.smg, "rifle" => db.assaultRifle, "shotgun" => db.pumpShotgun,
                "hunting" => db.huntingRifle, "vector" => db.vector, _ => null,
            };
        }

        // 살아 있는 탄피 수 (종류별 / 최대)
        public static string Casings() => L4D.Casings.Describe();

        // ---------------- PVP 로비 ----------------

        // 메뉴에서: 호스트로 로비 열기
        public static string LobbyHost()
        {
            if (NetSession.I == null) return "no NetSession";
            return NetSession.I.StartHost(PvpMatch.LobbyScene, Net.DefaultPort, Net.MaxSlots) ? "lobby host started" : NetSession.LastMessage ?? "failed";
        }

        // 슬롯·준비·팀·방식·지난 결과
        public static string Lobby() => PvpLobby.I != null ? PvpLobby.I.Describe() : "no PvpLobby";

        // 상호작용 대상의 홀드 시간 바꾸기 (손짓 시험 — 0 = 즉시 사용): 이름 일부,초 (호스트)
        public static string SetHold(string arg)
        {
            string[] a = (arg ?? "").Split(',');
            float sec = a.Length > 1 ? float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) : 3f;
            int n = 0;
            foreach (Interactable i in Object.FindObjectsByType<Interactable>(FindObjectsSortMode.None))
                if (i.name.Contains(a[0].Trim())) { i.holdDuration = sec; n++; }
            return $"holdDuration={sec} x{n}";
        }

        // 상호작용 손짓(잡기·누르기·장치 조작): 생존자별 손짓 무게·종류·진행도·왼손과 대상 거리
        public static string Gesture()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Survivor s in Survivor.All)
            {
                var m = s.GetComponent<SurvivorModel>();
                sb.Append($"[{s.displayName} {(m != null ? m.DescribeGesture() : "-")} lowered={(s.Weapons != null && s.Weapons.IsLowered)}] ");
            }
            return sb.ToString();
        }

        // 메인 화면 (전진 기지 + UI 패널): 상태 · open · play · tab character|join|none · spin 각도(캐릭터 돌리기)
        public static string FrontEnd(string arg)
        {
            FrontEndMenu f = FrontEndMenu.I;
            if (f == null) return "no FrontEndMenu";
            string[] a = (arg ?? "").Split(',');
            switch (a[0].Trim())
            {
                case "open": f.Open(); break;
                case "play": f.Play(); break;
                case "tab": f.DevTab(a.Length > 1 ? a[1].Trim() : ""); break;
                case "spin": f.DevSpin(a.Length > 1 ? float.Parse(a[1], System.Globalization.CultureInfo.InvariantCulture) : 0f); break;
            }
            return f.Describe();
        }

        // 내 외형 (메인 화면의 캐릭터 꾸미기와 같은 길): 조회 · model n · part i(켜고 끄기) · color n(-1 = 기본) · voice n(-1/0/1) · pitch n(0 = 기본) · reset
        public static string Outfit(string arg)
        {
            string[] a = (arg ?? "").Split(',');
            string cmd = a[0].Trim();
            int n = a.Length > 1 && int.TryParse(a[1].Trim(), out int v) ? v : 0;
            SurvivorLook look = SurvivorLook.Unpack(NetSession.LocalLook);
            bool change = true;
            switch (cmd)
            {
                case "model": look.model = n; break;
                case "part": look.parts ^= 1u << n; break;
                case "color": look.color = n; break;
                case "voice": look.voice = n; break;
                case "pitch": look.pitch = n; break;
                case "reset": look = SurvivorLook.Default; break;
                default: change = false; break;
            }
            if (change)
            {
                if (FrontEndMenu.I != null) FrontEndMenu.I.ApplyLook(look);
                else if (PvpLobby.I != null) PvpLobby.I.SetLook(look.Pack());
                else NetSession.SetLocalLook(look.Pack());
            }
            var sb = new System.Text.StringBuilder();
            sb.Append($"local={NetSession.LocalLook} model={look.model}({SurvivorLook.ModelLabel(look.model)}) color={look.color} voice={look.voice} pitch={look.pitch} parts=0x{look.parts:X} models={SurvivorLook.Models.Length}");
            foreach (Survivor s in Survivor.All)
            {
                var model = s.GetComponent<SurvivorModel>();
                var audio = s.GetComponent<SurvivorAudio>();
                int shown = 0, hidden = 0;
                if (model != null && model.HasModel)
                    foreach (Renderer r in s.GetComponentsInChildren<Renderer>(true))
                        if (SurvivorLook.PartOf(r.transform, s.transform) >= 0) { if (r.enabled && r.gameObject.activeInHierarchy) shown++; else hidden++; }
                sb.Append($" | {s.displayName}{(s.IsBot ? "(봇)" : "")} look={s.LookValue} model={(model != null && model.Prefab != null ? model.Prefab.name : "-")} parts={shown}on/{hidden}off color={s.color} voice={(audio != null ? $"{audio.voiceType}x{audio.voicePitch:F2}" : "-")}");
            }
            return sb.ToString();
        }

        // ESC 메뉴의 "전진 기지로" (경기 중 호스트 = 모두 함께 기지로, 클라이언트 = 내 기지로)
        public static string ToBase()
        {
            var menu = Object.FindAnyObjectByType<PauseMenu>();
            if (menu == null) return "no PauseMenu";
            menu.GoToBase();
            return "ok";
        }

        // 로비 무대 (전진 기지): 분대원별 자리·위치·자세·애니
        public static string LobbyStage()
        {
            var stage = Object.FindAnyObjectByType<PvpLobbyStage>();
            return stage != null ? stage.Describe() : "no PvpLobbyStage";
        }

        // 방식 0 모닥불 / 1 팀 데스매치 / 2 개인 데스매치 / 3 팀 라운드전 / 4 캠페인 / 5 오픈 미션 (호스트)
        public static string LobbyMode(string arg)
        {
            if (PvpLobby.I == null) return "no PvpLobby";
            PvpLobby.I.SetMode(int.Parse(arg.Trim()));
            return Lobby();
        }

        // 데스매치 맵 0 화물 야적장 / 1 폐허 도심 교차로 / 2 폐공장 / 3 랜덤 (호스트)
        public static string LobbyMap(string arg)
        {
            if (PvpLobby.I == null) return "no PvpLobby";
            PvpLobby.I.SetMap(int.Parse(arg.Trim()));
            return Lobby();
        }

        // 데스매치 봇 참가 0|1 (호스트)
        public static string LobbyBots(string arg)
        {
            if (PvpLobby.I == null) return "no PvpLobby";
            PvpLobby.I.SetBots(arg.Trim() != "0");
            return Lobby();
        }

        // 내 준비 0|1 (각자)
        public static string LobbyReady(string arg)
        {
            if (PvpLobby.I == null) return "no PvpLobby";
            PvpLobby.I.SetReady(arg.Trim() != "0");
            return "requested";
        }

        // 팀 바꾸기 [슬롯] (비우면 내 슬롯 — 클라이언트는 자기 슬롯만)
        public static string LobbyTeam(string arg)
        {
            if (PvpLobby.I == null) return "no PvpLobby";
            int slot = string.IsNullOrWhiteSpace(arg) ? PvpLobby.I.LocalSlot : int.Parse(arg.Trim());
            PvpLobby.I.ChangeTeam(slot);
            return "requested";
        }

        // 경기 시작 (호스트, 모두 준비했을 때) / "cancel" = 카운트다운 취소
        public static string LobbyStart(string arg)
        {
            if (PvpLobby.I == null) return "no PvpLobby";
            if (arg != null && arg.Trim() == "cancel") PvpLobby.I.CancelStart();
            else PvpLobby.I.StartMatch();
            return Lobby();
        }

        // 경기를 바로 끝내기 (로비 복귀 시험): 모닥불 = 생존자 승리 / 데스매치 = 남은 시간 0 / 라운드전 = 지금 승리 수로. 호스트
        public static string PvpEnd()
        {
            if (Deathmatch.I != null) return Deathmatch.I.DevEndMatch();
            if (L4D.Holdout.I != null) return L4D.Holdout.I.DevCommand("end,s");
            return "no PVP match";
        }

        public static string DownBot(string displayName)
        {
            foreach (Survivor s in Survivor.All)
                if (s.displayName == displayName)
                    s.SurvivorHealth.TakeDamage(new DamageInfo { amount = 500f, type = DamageType.Infected, attackerTeam = Team.Infected });
            return Bots();
        }

        // "hunter" / "boomer" / "smoker" / "tank" 를 플레이어 앞 거리 d 에 소환: "hunter,12"
        // 디렉터 경로로 특수 감염자/탱크 (스폰 구역 Special/Tank 에서, 생존자에게 안 보이는 곳): hunter|boomer|smoker|tank
        public static string DirectorSpecial(string arg)
        {
            SpecialType type = arg switch { "hunter" => SpecialType.Hunter, "boomer" => SpecialType.Boomer, "smoker" => SpecialType.Smoker, _ => SpecialType.Tank };
            SpecialInfected s = AIDirector.I != null ? AIDirector.I.SpawnSpecial(type) : null;
            if (s == null) return $"{type}: 스폰 실패 (구역 없음/숨은 곳 없음)";
            Vector3 p = s.transform.position;
            return $"{type} at {p:F1} inZone={SpawnZone.AnyContains(p)} hidden={SpawnFinder.IsHidden(p)} dist={SpawnFinder.NearestSurvivorDistance(p):F0}";
        }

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
            var player = PC();
            Vector3 pos = player.transform.position + player.cam.PlanarForward * dist;
            if (!UnityEngine.AI.NavMesh.SamplePosition(pos, out var hit, 5f, UnityEngine.AI.NavMesh.AllAreas)) return "no navmesh";
            GameObject go = Object.Instantiate(prefab, hit.position, Quaternion.LookRotation(-player.cam.PlanarForward));
            Net.Spawn(go);
            bool calm = p.Length > 2 && p[2].Trim() == "calm"; // 평온하게 (지각으로 알아채야 교전)
            if (calm) go.GetComponent<SpecialInfected>().SetCalm();
            return $"spawned {type} at {hit.position:F1}{(calm ? " calm" : "")}";
        }

        // "hostile|neutral[,무기(pistol|smg|shotgun|rifle|hunting)[,수[,거리]]]": 카메라 앞 거리 m 에 인간형 적 (호스트). 한 번에 스폰한 무리는 같은 groupId
        public static string SpawnHuman(string arg)
        {
            string[] p = (arg ?? "").Split(',');
            HumanFaction f = p[0].Trim().StartsWith("n") ? HumanFaction.Neutral : HumanFaction.Hostile;
            GameDatabase db = GameDatabase.I;
            WeaponData w = p.Length > 1 ? p[1].Trim() switch
            {
                "pistol" => db.pistol, "shotgun" => db.pumpShotgun, "rifle" => db.assaultRifle, "hunting" => db.huntingRifle, _ => db.smg,
            } : db.smg;
            int n = p.Length > 2 ? int.Parse(p[2], CultureInfo.InvariantCulture) : 1;
            float dist = p.Length > 3 ? float.Parse(p[3], CultureInfo.InvariantCulture) : 12f;
            var player = PC();
            Vector3 fwd = player.cam.PlanarForward, side = Vector3.Cross(Vector3.up, fwd);
            int group = Random.Range(1000, 1000000);
            var sb = new StringBuilder();
            for (int i = 0; i < n; i++)
            {
                Vector3 pos = player.transform.position + fwd * dist + side * ((i - (n - 1) * 0.5f) * 1.6f);
                if (!UnityEngine.AI.NavMesh.SamplePosition(pos, out var hit, 4f, UnityEngine.AI.NavMesh.AllAreas)) continue;
                HumanNPC h = HumanCamp.SpawnOne(f, w, hit.position, Quaternion.LookRotation(-fwd), group);
                if (h != null) sb.Append($"{h.name}@{hit.position:F1} ");
            }
            return sb.Length > 0 ? $"spawned {f} {w.name}: {sb}" : "no navmesh / no prefab";
        }

        // 인간형 적 상태: 진영·적대·행동·체력·무기·탄·목표·경계도·거리
        public static string Humans()
        {
            var sb = new StringBuilder();
            Survivor me = Survivor.Local;
            foreach (HumanNPC h in HumanNPC.All)
            {
                float d = me != null ? Vector3.Distance(me.Position, h.Position) : -1f;
                sb.Append($"[{h.name.Replace("(Clone)", "")} {h.faction} hostile={h.HostileToSurvivors} {h.CurrentMode} hp={(h.Health != null ? h.Health.Current : 0f):F0} " +
                          $"{(h.Weapon != null ? h.Weapon.name : "-")} ammo={h.Ammo} target={h.TargetName} aware={h.Awareness:F2} aim=({h.Aim.x:F0},{h.Aim.y:F0}) pos={h.Position.x:F1};{h.Position.y:F1};{h.Position.z:F1} d={d:F1}] ");
            }
            return sb.Length > 0 ? $"{HumanNPC.All.Count}: {sb}" : "none";
        }

        // 정찰대 (Patrol): 종류·살아 있는 대원/처음 수·멈춘 이유(교전/기다림/해산, 없으면 이동)·경로 진행·중심점·나와의 거리·대원 상태
        public static string Patrols()
        {
            var sb = new StringBuilder();
            Survivor me = Survivor.Local;
            for (int i = 0; i < Patrol.All.Count; i++)
            {
                Patrol p = Patrol.All[i];
                float d = me != null ? Vector3.Distance(me.Position, p.Anchor) : -1f;
                sb.Append($"[{i} {p.name} {p.kind} {p.AliveCount}/{p.SpawnedCount} {(p.Hold.Length > 0 ? p.Hold : "이동")} {p.Progress * 100f:F0}%/{p.Length:F0}m " +
                          $"anchor={p.Anchor.x:F1};{p.Anchor.y:F1};{p.Anchor.z:F1} d={d:F0} :");
                foreach (Component m in p.Members)
                {
                    if (m == null) continue;
                    float off = Vector3.Distance(m.transform.position, p.Anchor);
                    string st = m is CommonInfected z ? z.CurrentState.ToString() : m is HumanNPC h ? h.CurrentMode.ToString() : "?";
                    sb.Append($" {st}@{off:F1}");
                }
                sb.Append("] ");
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        // 정찰대 n 의 대열 중심점에서 거리 dist(기본 25m) 떨어진 곳으로 순간이동 (가는 쪽 앞, 정찰대를 바라봄). 호스트(대열은 서버에만)
        public static string PatrolGo(string arg)
        {
            string[] a = string.IsNullOrEmpty(arg) ? new string[0] : arg.Split(',');
            int n = a.Length > 0 ? int.Parse(a[0]) : 0;
            float dist = a.Length > 1 ? float.Parse(a[1], CultureInfo.InvariantCulture) : 25f;
            if (n < 0 || n >= Patrol.All.Count) return "no patrol";
            Patrol p = Patrol.All[n];
            if (!p.Spawned) return "not spawned";
            Vector3 fwd = p.Members.Count > 0 && p.Members[0] != null ? p.Members[0].transform.forward : Vector3.forward;
            fwd.y = 0f;
            Vector3 at = p.Anchor + fwd.normalized * dist;
            string r = TeleportGround($"{at.x.ToString(CultureInfo.InvariantCulture)},{at.z.ToString(CultureInfo.InvariantCulture)}");
            Vector3 to = p.Anchor - at;
            SetYaw($"{(Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg).ToString(CultureInfo.InvariantCulture)},8");
            return $"{p.name} {r}";
        }

        // 커먼 좀비별 상태·목표 (생존자 / 인간형 적) — 가까운 n 마리
        public static string ZombieTargets(string arg)
        {
            int n = string.IsNullOrEmpty(arg) ? 8 : int.Parse(arg);
            Survivor me = Survivor.Local;
            var list = new List<CommonInfected>(CommonInfected.All);
            if (me != null) list.Sort((a, b) => (a.transform.position - me.Position).sqrMagnitude.CompareTo((b.transform.position - me.Position).sqrMagnitude));
            var sb = new StringBuilder();
            for (int i = 0; i < list.Count && i < n; i++)
            {
                CommonInfected z = list[i];
                HumanNPC h = z.HumanTarget;
                HumanNPC nh = HumanNPC.Nearest(z.transform.position, 99f);
                sb.Append($"[{z.CurrentState} @{z.transform.position.x:F1};{z.transform.position.z:F1} target={(z.Target != null ? z.Target.displayName + "@" + Vector3.Distance(z.Target.Position, z.transform.position).ToString("F1") : "-")} " +
                          $"human={(h != null ? h.name.Replace("(Clone)", "") + "@" + Vector3.Distance(h.Position, z.transform.position).ToString("F1") : "-")} nearestHuman={(nh != null ? Vector3.Distance(nh.Position, z.transform.position).ToString("F1") : "-")}] ");
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        // "[open|close]": 게임 안 애니메이션 편집기 (F9 과 같음) — 내 생존자 모델을 앞에 띄운다
        public static string AnimEdit(string arg)
        {
            if (arg == "close") { if (AnimEditRig.Active != null) AnimEditRig.Active.Close(); return "closed"; }
            AnimEditRig rig = AnimEditRig.Active != null ? AnimEditRig.Active : AnimEditRig.OpenInGame();
            return rig != null ? rig.Command("info") : "failed";
        }

        // 열린 편집기에 명령 (AnimEditRig.Command: load/time/rotate/key/delete/mirror/undo/save/info …)
        public static string AnimEditDo(string cmd)
        {
            AnimEditRig rig = AnimEditRig.Active != null ? AnimEditRig.Active : Object.FindAnyObjectByType<AnimEditRig>();
            return rig != null ? rig.Command(cmd) : "no editor (AnimEdit open)";
        }

        // "이름일부[,개수[,x,z,반경]]": 씬 오브젝트 찾기 — 위치·콜라이더 바운즈 (지형 높이 = 그 자리 지면)
        public static string Find(string arg)
        {
            string[] p = arg.Split(',');
            int max = p.Length > 1 ? int.Parse(p[1]) : 10;
            bool near = p.Length > 4;
            Vector2 c = near ? new Vector2(float.Parse(p[2], CultureInfo.InvariantCulture), float.Parse(p[3], CultureInfo.InvariantCulture)) : Vector2.zero;
            float r = near ? float.Parse(p[4], CultureInfo.InvariantCulture) : 0f;
            var sb = new StringBuilder();
            int n = 0;
            foreach (Transform t in Object.FindObjectsByType<Transform>(FindObjectsInactive.Exclude))
            {
                if (t.name.IndexOf(p[0], System.StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (near && (new Vector2(t.position.x, t.position.z) - c).magnitude > r) continue;
                Collider col = t.GetComponent<Collider>();
                Terrain tr = Terrain.activeTerrain;
                float ground = tr != null ? tr.SampleHeight(t.position) + tr.transform.position.y : float.NaN;
                sb.Append($"[{t.name} pos={t.position:F2} {(col != null ? $"bounds={col.bounds.min:F2}~{col.bounds.max:F2}" : "nocol")} terrain={ground:F2}] ");
                if (++n >= max) break;
            }
            return n > 0 ? sb.ToString() : "none";
        }

        public static string KillHumans()
        {
            int n = 0;
            foreach (HumanNPC h in new List<HumanNPC>(HumanNPC.All))
            {
                if (!h.IsAlive || h.Health == null) continue;
                h.Health.TakeDamage(new DamageInfo { amount = 9999f, type = DamageType.Bullet, point = h.ChestPosition, direction = Vector3.forward, attackerTeam = Team.Infected });
                n++;
            }
            return $"killed {n}";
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
                sb.Append($"[{s.Type} hp={s.Health.Current:F0} calm={s.Calm} aw={s.Awareness:F2} group={s.GroupId} target={(s.Target != null ? s.Target.displayName : "-")} pinned={(s.Pinned != null ? s.Pinned.displayName : "-")} d={(Survivor.Local != null ? Vector3.Distance(s.transform.position, Survivor.Local.Position) : 0f):F1}] ");
            foreach (Survivor sv in Survivor.All)
                if (sv.SurvivorHealth.IsPinned || sv.SurvivorHealth.IsBiled) sb.Append($"<{sv.displayName} pinned={sv.IsPinned} biled={sv.SurvivorHealth.IsBiled}> ");
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        // "0" = 봇 정지 (제자리, 사격 안 함), "1" = 재개
        public static string BotsActive(string arg)
        {
            bool on = arg != "0";
            Survivor.BotsPaused = !on;
            foreach (SurvivorBot b in Object.FindObjectsByType<SurvivorBot>(FindObjectsInactive.Exclude))
            {
                var sv = b.GetComponent<Survivor>();
                if (sv == null || !sv.IsBot || !Net.IsAuthority) continue;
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
                Vector3 offset = s.IsMine ? Vector3.zero : new Vector3((i % 2 == 0 ? -1.4f : 1.4f), 0f, -1.5f - i * 0.6f);
                if (!s.IsMine) i++;
                s.Motor.Teleport(c + offset);
            }
            return "ok";
        }

        public static string Progress()
        {
            var sb = new StringBuilder();
            if (FlowPath.I != null && Survivor.Local != null)
                sb.Append($"flow={FlowPath.I.Progress(Survivor.Local.Position):F0}/{FlowPath.I.TotalLength:F0} ");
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
            var player = PC();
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

        // "이름[,생존자]": 이름에 그 글자가 들어간 가장 가까운 상호작용 대상을 그 생존자(기본 = 내 생존자)로 바로 사용
        // (조준·거리 무시, 호스트 — 서버의 Interact 를 그대로 부르므로 원격 플레이어를 고르면 소유자에게 가는 RPC 까지 시험된다). 반환 = 결과 + 그 전 프롬프트
        public static string UseNamed(string arg)
        {
            string[] a = (arg ?? "").Split(',');
            Interactor who = PC().Interactor;
            if (a.Length > 1)
            {
                who = null;
                foreach (Survivor s in Survivor.All)
                    if (s != null && s.displayName.Contains(a[1].Trim())) who = s.GetComponent<Interactor>();
                if (who == null) return "no survivor " + a[1];
            }
            Interactable best = null;
            float bestD = float.MaxValue;
            foreach (Interactable it in Object.FindObjectsByType<Interactable>(FindObjectsInactive.Exclude))
            {
                if (!it.name.Contains(a[0].Trim()) || it.transform.IsChildOf(who.transform)) continue;
                // 쓸 수 있는 대상을 먼저 (이름이 남은 빈 줍기 자리는 뒤로)
                float d = Vector3.Distance(it.FocusPoint, who.transform.position) + (it.CanInteract(who) ? 0f : 1000f);
                if (d < bestD)
                {
                    bestD = d;
                    best = it;
                }
            }
            if (best == null) return "not found " + a[0];
            if (!best.CanInteract(who)) return $"{best.name}: can=False ({best.GetPrompt(who)})";
            string prompt = best.GetPrompt(who);
            best.Interact(who);
            return $"used {best.name} by {who.name} [{prompt}]";
        }

        public static string ReviveSelf()
        {
            PC().Health.Revive();
            return Status();
        }

        public static string NoFail()
        {
            if (GameFlow.I != null) GameFlow.I.failWhenAllDown = false;
            return "failWhenAllDown=false";
        }

        // 달리는 열차(챕터 6): 상태 조회. "tunnel[,초]" = 열차 맨 앞이 다음 터널 입구 초 전(기본 3)에 오도록 앞당김, "skip,초" = 그만큼 앞당김
        // 캠페인 하드코어 탄약 규칙: 켜짐 여부 + 생존자별 탄 + 탄약 더미 남은 횟수 + 무기 스폰 남은 수. 인자 0|1 = 이 피어의 규칙을 끄고 켬 (호스트에서 쓰면 줍기 판정도)
        public static string Hardcore(string arg)
        {
            if (!string.IsNullOrWhiteSpace(arg)) GameRules.ScarceAmmo = arg.Trim() == "1";
            var sb = new StringBuilder();
            sb.AppendLine($"scarceAmmo={GameRules.ScarceAmmo} chapter={(ChapterInfo.I != null ? ChapterInfo.I.chapter : 0)}");
            foreach (Survivor s in Survivor.All)
            {
                if (s == null || s.Weapons == null) continue;
                WeaponInstance p = s.Weapons.GetSlot(WeaponSlot.Primary), q = s.Weapons.GetSlot(WeaponSlot.Secondary);
                sb.AppendLine($"  {s.displayName}{(s.IsBot ? "(봇)" : "")}: primary={(p != null ? $"{p.data.displayName} {p.magazine}/{p.reserve} (max {s.Weapons.MaxReserve(p)})" : "-")} " +
                              $"secondary={(q != null ? $"{q.data.displayName} {q.magazine}/{q.reserve}" : "-")}");
            }
            int piles = 0, weapons = 0;
            foreach (AmmoPile a in Object.FindObjectsByType<AmmoPile>(FindObjectsSortMode.None))
            {
                piles++;
                sb.AppendLine($"  ammo {a.name} @{a.transform.position.x:F0},{a.transform.position.z:F0} remaining={a.Remaining}");
            }
            var counts = new SortedDictionary<string, string>();
            foreach (WeaponPickup w in Object.FindObjectsByType<WeaponPickup>(FindObjectsSortMode.None))
            {
                if (w.weapon == null) continue;
                weapons++;
                string k = w.weapon.displayName;
                counts[k] = (counts.TryGetValue(k, out string v) ? v + "," : "") + w.Remaining;
            }
            foreach (var kv in counts) sb.AppendLine($"  weapon {kv.Key}: {kv.Value}");
            sb.Append($"piles={piles} weaponPickups={weapons}");
            return sb.ToString();
        }

        public static string Train(string arg)
        {
            TrainWorld w = TrainWorld.I;
            if (w == null) return "no TrainWorld";
            string[] a = (arg ?? "").Split(',');
            if (a[0].Trim() == "tunnel")
            {
                float lead = a.Length > 1 ? float.Parse(a[1], CultureInfo.InvariantCulture) : 3f;
                TrainWorld.DevSkip += (w.DistanceToTunnel() - lead * w.speed) / w.speed;
            }
            else if (a[0].Trim() == "skip" && a.Length > 1) TrainWorld.DevSkip += float.Parse(a[1], CultureInfo.InvariantCulture);
            Camera cam = Camera.main;
            return $"distance={w.Distance:F0}m speed={w.speed} toTunnel={w.DistanceToTunnel():F0}m frontTunnel={w.TunnelIndexAt(w.trainLength)} " +
                   $"camInTunnel={(cam != null && w.InTunnel(cam.transform.position.z))} dark={w.Darkness:F2} sun={(RenderSettings.sun != null ? RenderSettings.sun.intensity : 0f):F2} " +
                   $"tunnelActive={(w.tunnel != null && w.tunnel.gameObject.activeSelf)} tunnelZ={(w.tunnel != null ? w.tunnel.localPosition.z : 0f):F0} skip={TrainWorld.DevSkip:F1}s";
        }

        public static string TimeScale(string arg)
        {
            Time.timeScale = float.Parse(arg, CultureInfo.InvariantCulture);
            return "ok";
        }

        // "초[,스크린샷 경로 접두어|frames[,진행도;진행도…[,생존자 이름]]]": 매 프레임 위치·파쿠르 상태 기록 + 파쿠르 진행도가 넘을 때 화면 저장 → TraceDump
        //   frames = 스크린샷 없이 매 프레임 기록, 이름을 주면 내 생존자 대신 그 생존자(원격 표현 확인용)
        public static string Trace(string arg)
        {
            string[] p = arg.Split(',');
            float seconds = float.Parse(p[0], CultureInfo.InvariantCulture);
            string prefix = p.Length > 1 ? p[1] : null;
            float[] at = p.Length > 2 && p[2].Length > 0 ? System.Array.ConvertAll(p[2].Split(';'), x => float.Parse(x, CultureInfo.InvariantCulture)) : null;
            DevTrace.Begin(seconds, prefix, at, p.Length > 3 ? p[3] : null);
            return "tracing";
        }

        public static string TraceDump() => DevTrace.Dump();

        // "초": 내 생존자 디딘 발의 수평 미끄러짐을 잰다 → FootSlipResult
        public static string FootSlip(string arg)
        {
            DevTrace.BeginFootSlip(float.Parse(arg, CultureInfo.InvariantCulture));
            return "measuring";
        }

        public static string FootSlipResult() => DevTrace.FootSlip();

        // "초": 렌더링 통계를 그 시간 동안 평균 → RenderStatsResult (배치·드로우콜·SetPass·삼각형·프레임·메인 스레드, GPU Resident Drawer 여부)
        public static string RenderStats(string arg)
        {
            DevTrace.BeginRenderStats(string.IsNullOrEmpty(arg) ? 2f : float.Parse(arg, CultureInfo.InvariantCulture));
            return "measuring";
        }

        public static string RenderStatsResult() => DevTrace.RenderStats();

        // 팔 스테미나 (내 생존자): 인자 없으면 조회, "0~1" = 설정 (지침 판정 포함)
        public static string ArmStamina(string arg)
        {
            var player = PC();
            if (player == null) return "no player";
            WeaponHandler w = player.GetComponent<WeaponHandler>();
            if (!string.IsNullOrEmpty(arg)) w.ArmStamina = float.Parse(arg, CultureInfo.InvariantCulture);
            // muzzleErr = 총구 실제 방향과 조준점 사이 각도 (흔들림·보빙·반동 포함), aimErr = 드래그 지연만
            float muzzleErr = Vector3.Angle(w.AimForward, w.AimPoint - w.aimPivot.position);
            return $"arm={w.ArmStamina:F3} exhausted={w.ArmExhausted} inertia={w.ArmInertia:F2} steady={w.SteadyAim:F2} drain={w.ArmDrainRate:F3}/s aimErr={w.AimError:F2} muzzleErr={muzzleErr:F2} aiming={w.AimBlend:F2} weapon={(w.Current != null ? w.Current.data.name : "-")}";
        }

        // "초": CPU 시간 마커 전부(메인 스레드)를 그 시간 동안 평균 → ProfileResult [개수[,글자]] (프레임당 ms 큰 순, 포함 시간이라 부모·자식이 겹침)
        public static string Profile(string arg) => DevTrace.BeginProfile(string.IsNullOrEmpty(arg) ? 3f : float.Parse(arg, CultureInfo.InvariantCulture));

        public static string ProfileResult(string arg)
        {
            string[] a = string.IsNullOrEmpty(arg) ? new string[0] : arg.Split(',');
            return DevTrace.ProfileResult(a.Length > 0 && a[0].Length > 0 ? int.Parse(a[0]) : 40, a.Length > 1 ? a[1] : null);
        }

        // 켜진 렌더러 무리별 수(스킨드·MaterialPropertyBlock·그림자·보임) + 그림자 조명 + 카메라 시야 거리·안개·그림자 거리
        public static string RenderCensus() => DevTrace.RenderCensus();

        // ProfileResult 의 핵심 마커만 (게임 PlayerLoop / 에디터 화면 / 스크립트 / 렌더링 / 그림자 / 스키닝 / 컨스트레인트 / 물리)
        public static string ProfileKeys() => DevTrace.ProfileKeys();

        // 끄기 실험: shadows 0|1 · cascades n · survivors|infected|humans 0|1 · charshadows 0|1 · reset (cascades 는 URP 에셋 값 — 끝나면 reset)
        public static string Perf(string arg) => DevTrace.Perf(arg);

        // "무리[,n]": 렌더러 설정 (셰이더·라이트 프로브·모션 벡터·MPB·붙은 컴포넌트) — GPU Resident Drawer 인스턴싱 조건 비교용
        public static string RendererInfo(string arg)
        {
            string[] a = (arg ?? "infected").Split(',');
            return DevTrace.RendererInfo(a[0], a.Length > 1 ? int.Parse(a[1]) : 6);
        }

        // "x,z[,yaw,pitch]": 그 지점의 땅(위에서 아래로 레이) 위로 순간이동 + 카메라 방향 (고정 시점 측정용)
        public static string TeleportGround(string arg)
        {
            float[] v = System.Array.ConvertAll(arg.Split(','), x => float.Parse(x, CultureInfo.InvariantCulture));
            var player = PC();
            if (player == null) return "no player";
            if (!Physics.Raycast(new Vector3(v[0], 300f, v[1]), Vector3.down, out RaycastHit hit, 600f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore)) return "no ground";
            player.Motor.Teleport(hit.point + Vector3.up * 0.05f);
            if (v.Length >= 3) SetYaw($"{v[2].ToString(CultureInfo.InvariantCulture)},{(v.Length > 3 ? v[3] : 5f).ToString(CultureInfo.InvariantCulture)}");
            return $"ok {hit.point:F1}";
        }

        // 감염자를 모두 지운다 (시체 없이, 측정용 — 무작위 배치가 숫자를 흔들지 않게). 호스트
        public static string DespawnInfected()
        {
            int n = 0;
            foreach (CommonInfected z in new List<CommonInfected>(CommonInfected.All)) { Net.Despawn(z.gameObject); n++; }
            foreach (SpecialInfected s in new List<SpecialInfected>(SpecialInfected.All)) { Net.Despawn(s.gameObject); n++; }
            return $"despawned {n}";
        }

        // 감염자 개체 수: 미리 깐 / 디렉터가 띄운, 평온 / 추적, 미리 깔기 목표
        public static string Population()
        {
            int placed = 0, dyn = 0, calm = 0, chase = 0;
            foreach (CommonInfected z in CommonInfected.All)
            {
                if (z.IsDead) continue;
                if (z.Placed) placed++; else dyn++;
                if (z.IsCalm) calm++; else chase++;
            }
            AIDirector d = AIDirector.I;
            return $"placed={placed} dynamic={dyn} calm={calm} chasing={chase} prePopulated={(d != null ? d.PrePopulated : 0)}/{(d != null ? d.PrePopulationTarget : 0)} director={(d != null && d.IsActive ? d.CurrentTempo.ToString() : "inactive")}" +
                   (d != null ? $" spawnedInZone={d.SpawnedInZone} outsideZone={d.SpawnedOutsideZone} nest={d.SpawnedFromNest} patrol={d.SpawnedFromPatrol}" : "");
        }

        // 내 생존자 주변 좀비의 경계도 (가까운 순 n개): 거리, 경계도, 상태, 미리 깐 것 여부
        public static string Awareness(string arg)
        {
            Survivor me = Survivor.Local;
            if (me == null) return "no local survivor";
            int n = string.IsNullOrEmpty(arg) ? 6 : int.Parse(arg);
            var list = new List<CommonInfected>(CommonInfected.All);
            list.RemoveAll(z => z.IsDead);
            list.Sort((a, b) => (a.transform.position - me.Position).sqrMagnitude.CompareTo((b.transform.position - me.Position).sqrMagnitude));
            var sb = new StringBuilder($"crouch={me.Motor.IsCrouching} speed={me.Motor.PlanarVelocity.magnitude:F1} ");
            for (int i = 0; i < Mathf.Min(n, list.Count); i++)
            {
                CommonInfected z = list[i];
                Vector3 zp = z.transform.position;
                sb.Append($"[{Vector3.Distance(zp, me.Position):F1}m @({zp.x:F0},{zp.y:F1},{zp.z:F0}) aware={z.Awareness:F2}{(z.Suspect == me ? "*" : "")} {z.CurrentState}{(z.Placed ? " placed" : "")}] ");
            }
            return sb.ToString();
        }

        // 상호작용 하이라이트: 포커스, 근처 줍는 물건 수, 그려지는 대상(세기·자식 렌더러 수)
        public static string Highlight() => InteractHighlight.Describe();

        // 몸 옆 게이지 (체력·스테미나·방어막 호 + 탄약) 상태 — 화면 자리·호 채움(0~1)·탄약 글자
        public static string Gauge() => HUD.I != null ? HUD.I.GaugeInfo : "no HUD";

        // 인벤토리 화면 (Tab): open|close · click,행 · rclick,행 (가방 목록 좌/우클릭) · slot,3~5 · rslot,3~5 (단축키 칸 좌/우클릭) · 인자 없으면 상태
        public static string Inventory(string arg)
        {
            InventoryView v = HUD.I != null ? HUD.I.Inventory : null;
            if (v == null) return "no HUD";
            string[] p = (arg ?? "").Split(',');
            switch (p[0])
            {
                case "open": v.SetOpen(true); break;
                case "close": v.SetOpen(false); break;
                case "click": return v.ClickRow(int.Parse(p[1]), false);
                case "rclick": return v.ClickRow(int.Parse(p[1]), true);
                case "slot": return v.ClickSlot(int.Parse(p[1]), false);
                case "rslot": return v.ClickSlot(int.Parse(p[1]), true);
                case "uirow": return v.UiClickRow(int.Parse(p[1]), p.Length > 2 && p[2] == "r");     // 화면 좌표 레이캐스트로 클릭
                case "uislot": return v.UiClickSlot(int.Parse(p[1]), p.Length > 2 && p[2] == "r");
                case "uiscroll": return v.UiScroll(float.Parse(p[1], CultureInfo.InvariantCulture));
                case "weapon": return v.ClickWeapon(p.Length > 1 && p[1] == "r");      // 무기 칸 좌/우클릭
                case "uiweapon": return v.UiClickWeapon(p.Length > 1 && p[1] == "r");
            }
            return v.Describe();
        }

        // 열쇠 기믹: 인자 없으면 열쇠(지닌 사람·바닥 자리·사용됨)·열쇠로 잠긴 문 목록 · give,번호[,생존자] (그 번호의 남은 열쇠를 바로 쥐어 줌, 호스트) · drop[,생존자] (지닌 열쇠를 그 자리에) · reset (열쇠·잠긴 문을 처음 상태로) · HUD 표시
        public static string Keys(string arg)
        {
            string[] p = (arg ?? "").Split(',');
            if (p[0] == "give")
            {
                byte id = byte.Parse(p[1]);
                Survivor target = p.Length > 2 ? FindSurvivor(p[2]) : Survivor.Local;
                KeyPickup k = KeyPickup.All.Find(x => x != null && x.key == id && x.OnGround);
                if (k == null || target == null) return "줄 열쇠 없음 (바닥에 남은 그 번호 열쇠가 없다)";
                k.ServerGive(target);
            }
            else if (p[0] == "reset")
            {
                foreach (KeyPickup k in KeyPickup.All) if (k != null) k.ServerRestock();
                foreach (SaferoomDoor d in Object.FindObjectsByType<SaferoomDoor>(FindObjectsInactive.Exclude)) d.ServerResetKeyLock();
            }
            else if (p[0] == "drop")
            {
                Survivor target = p.Length > 1 ? FindSurvivor(p[1]) : Survivor.Local;
                foreach (KeyPickup k in KeyPickup.All.ToArray())
                    if (k != null && target != null && k.Carrier == target) k.ServerDrop(target.Position);
            }
            var sb = new StringBuilder();
            foreach (KeyPickup k in KeyPickup.All) if (k != null) sb.Append($"[{k.Describe()}] ");
            foreach (SaferoomDoor d in Object.FindObjectsByType<SaferoomDoor>(FindObjectsInactive.Exclude))
                if (KeyCatalog.Valid(d.requiredKey)) sb.Append($"[door {d.Describe()}] ");
            sb.Append($"| hud='{(HUD.I != null ? HUD.I.KeysInfo : "")}'");
            return sb.ToString();
        }

        // 가방 (호스트): 인자 없으면 생존자별 장비·가방 · give,코드[,생존자] (가방에 바로) · clear[,생존자] · 코드 = 1 구급 2 진통 11 수류 12 연막 13 화염 14 파이프 15 담즙
        //   무기 가방의 무기 칸: weapon,무기이름[,생존자] (칸에 바로, 탄 가득) · store|take|drop[,생존자] (화면의 넣기·꺼내기(맞바꾸기)·떨어뜨리기와 같은 서버 조작)
        public static string Bag(string arg)
        {
            string[] p = (arg ?? "").Split(',');
            bool one = p[0] == "clear" || p[0] == "store" || p[0] == "take" || p[0] == "drop";
            Survivor target = p.Length > 2 ? FindSurvivor(p[2]) : p.Length > 1 && one ? FindSurvivor(p[1]) : Survivor.Local;
            if (p[0] == "give" && target != null && target.Inventory != null)
            {
                byte code = byte.Parse(p[1]);
                bool ok = target.Inventory.ServerStore(code);
                return $"{target.displayName} give {ItemCatalog.Name(code)} → {(ok ? "ok" : target.Inventory.StoreBlock(code, target.Inventory.Bag))} | {target.Inventory.Describe()}";
            }
            if (p[0] == "weapon" && target != null && target.Inventory != null && target.Weapons != null)
            {
                WeaponData d = WeaponByName(p[1]);
                WeaponInstance held = target.Weapons.GetSlot(WeaponSlot.Primary);
                bool ok = d != null && target.Inventory.ServerStoreWeapon(d, d.magazineSize, d.maxReserve, held != null ? held.data : null);
                return $"{target.displayName} weapon {(d != null ? d.displayName : p[1])} → {(ok ? "ok" : "안 됨 (무기 가방이 없거나 칸이 차 있음 / 주무기만)")} | {target.Inventory.Describe()}";
            }
            if (target != null && target.Inventory != null)
            {
                SurvivorInventory inv = target.Inventory;
                string before = p[0] == "store" ? inv.StoreWeaponBlock() : p[0] == "take" ? inv.TakeWeaponBlock() : null;
                if (p[0] == "store") inv.StoreWeapon();
                else if (p[0] == "take") inv.TakeWeapon();
                else if (p[0] == "drop") inv.DropBagWeapon();
                if (p[0] == "store" || p[0] == "take" || p[0] == "drop")
                {
                    WeaponInstance held = target.Weapons != null ? target.Weapons.GetSlot(WeaponSlot.Primary) : null;
                    return $"{target.displayName} {p[0]} → {before ?? "ok"} | primary={(held != null ? $"{held.data.displayName} {held.magazine}/{held.reserve}" : "-")} | {inv.Describe()}";
                }
            }
            if (p[0] == "clear" && target != null && target.Inventory != null) target.Inventory.ServerSetBag(0UL, BagWeaponNet.Empty);
            var sb = new System.Text.StringBuilder();
            foreach (Survivor s in Survivor.All)
                if (s != null && s.Inventory != null && s.Items != null)
                    sb.Append($"[{s.displayName} {s.Inventory.Describe()} slots=3:{ItemCatalog.Name(s.Items.SlotCode(ItemType.Throwable))}/4:{ItemCatalog.Name(s.Items.SlotCode(ItemType.Medkit))}/5:{ItemCatalog.Name(s.Items.SlotCode(ItemType.Pills))}] ");
            return sb.ToString();
        }

        // 동료 체력 테두리 (TeamOutline): 동료별 켜짐·체력·덧붙인 렌더러 수·사본 렌더러 수·색·너비
        public static string Outline(string arg)
        {
            if (arg == "0" || arg == "1") TeamOutline.Enabled = arg == "1";
            SurvivorHUD sh = Object.FindAnyObjectByType<SurvivorHUD>();
            return $"enabled={TeamOutline.Enabled} " + (sh != null ? sh.OutlineInfo : "no SurvivorHUD");
        }
        public static string FootLog() => DevTrace.FootLog();

        // "[hands,]front|back|left|right|x,y,z[,바라볼 높이[,바라볼 점 오른쪽,앞]][,생존자 이름]" | "off" (hands = 두 손 가운데를 x,y,z 만큼 떨어져서): 생존자 몸 기준 위치에서 찍는 자세 확인 카메라 (스크린샷이 이 시점)
        public static string View(string arg)
        {
            if (arg == "off") { DevTrace.ViewOff(); return "off"; }
            DevTrace.ViewHands = arg.StartsWith("hands,");
            if (DevTrace.ViewHands) arg = arg.Substring(6);
            string[] p = arg.Split(',');
            Vector3 o;
            int next = 1;
            switch (p[0])
            {
                case "front": o = new Vector3(0.4f, 0.25f, 2.6f); break;
                case "back": o = new Vector3(-0.3f, 0.35f, -2.6f); break;
                case "left": o = new Vector3(-2.6f, 0.2f, 0.3f); break;
                case "right": o = new Vector3(2.6f, 0.2f, 0.3f); break;
                default:
                    o = new Vector3(float.Parse(p[0], CultureInfo.InvariantCulture), float.Parse(p[1], CultureInfo.InvariantCulture), float.Parse(p[2], CultureInfo.InvariantCulture));
                    next = 3;
                    break;
            }
            float h = 0.95f;
            var look = Vector2.zero;
            if (p.Length > next && float.TryParse(p[next], NumberStyles.Float, CultureInfo.InvariantCulture, out float hv)) { h = hv; next++; }
            if (p.Length > next + 1 && float.TryParse(p[next], NumberStyles.Float, CultureInfo.InvariantCulture, out float lr) &&
                float.TryParse(p[next + 1], NumberStyles.Float, CultureInfo.InvariantCulture, out float lf)) { look = new Vector2(lr, lf); next += 2; }
            DevTrace.View(p.Length > next ? p[next] : null, o, h, look);
            return "view " + o;
        }

        // "clip|raw|procedural": 생존자 애니메이션 방식 전환 (비교 측정용). raw = 클립 그대로 (차분한 걸음 보정 끔)
        public static string AnimMode(string arg)
        {
            SurvivorModel.ForceProcedural = arg == "procedural";
            SurvivorModel.RawClips = arg == "raw";
            return SurvivorModel.ForceProcedural ? "procedural" : SurvivorModel.RawClips ? "raw" : "clip";
        }

        // "[번호(1부터)|이름 일부|next|prev|default]": 이동 클립 세트 비교 후보 전환 (내 화면의 모든 생존자, F8 과 같음). 인자 없으면 목록
        public static string AnimSet(string arg)
        {
            GameDatabase db = GameDatabase.I;
            SurvivorAnimSet[] list = db != null && db.survivorAnimCandidates != null ? db.survivorAnimCandidates : new SurvivorAnimSet[0];
            if (arg == "next" || arg == "prev") SurvivorAnimSet.Cycle(arg == "next" ? 1 : -1);
            else if (arg == "default") SurvivorAnimSet.SetOverride(null);
            else if (!string.IsNullOrEmpty(arg))
            {
                SurvivorAnimSet pick = int.TryParse(arg, out int n) && n >= 1 && n <= list.Length ? list[n - 1]
                    : System.Array.Find(list, x => x != null && (x.name.IndexOf(arg, System.StringComparison.OrdinalIgnoreCase) >= 0 || x.Label.Contains(arg)));
                if (pick == null) return "no such set: " + arg;
                SurvivorAnimSet.SetOverride(pick);
            }
            var sb = new StringBuilder();
            for (int i = 0; i < list.Length; i++)
                sb.Append($"{(list[i] == SurvivorAnimSet.Active ? "*" : " ")}{i + 1} {list[i].name} '{list[i].Label}' walk={list[i].walk.speed:F2}x{list[i].walk.Cycles} jog={list[i].jog.speed:F2}x{list[i].jog.Cycles} sprint={list[i].sprint.speed:F2}x{list[i].sprint.Cycles}\n");
            return sb.ToString();
        }

        // "폴더,프레임수,x,y,z,yaw[,세트 번호들(1;3;4)][,동작들(idle;walk;run;sprint;crouch)][,카메라 x;y;z]": 세트 × 동작마다 같은 직선을 걸어 화면 가운데를 JPG 로 저장 (+ stats.txt 발 미끄러짐/골반 흔들림).
        // 게임 시각은 30fps 고정. 진행은 AnimDemoStatus
        public static string AnimDemo(string arg)
        {
            string[] p = arg.Split(',');
            GameDatabase db = GameDatabase.I;
            if (db == null || db.survivorAnimCandidates == null || db.survivorAnimCandidates.Length == 0) return "no candidates";
            float F(int i) => float.Parse(p[i], CultureInfo.InvariantCulture);
            SurvivorAnimSet[] sets = db.survivorAnimCandidates;
            if (p.Length > 6 && p[6].Length > 0) sets = System.Array.ConvertAll(p[6].Split(';'), x => db.survivorAnimCandidates[int.Parse(x) - 1]);
            string[] modes = p.Length > 7 && p[7].Length > 0 ? p[7].Split(';') : new[] { "idle", "walk", "run", "sprint", "crouch" };
            Vector3 view = new Vector3(-2.3f, 0.3f, 1.5f);
            if (p.Length > 8) { string[] v = p[8].Split(';'); view = new Vector3(float.Parse(v[0], CultureInfo.InvariantCulture), float.Parse(v[1], CultureInfo.InvariantCulture), float.Parse(v[2], CultureInfo.InvariantCulture)); }
            DevTrace.BeginAnimDemo(p[0], sets, modes, int.Parse(p[1]), new Vector3(F(2), F(3), F(4)), F(5), view);
            return $"demo {sets.Length} sets x {modes.Length} modes";
        }

        public static string AnimDemoStatus() => DevTrace.DemoStatus;

        // "폴더,프레임수[,fps(기본 30)[,nohud]]": 지금 화면을 프레임마다 JPG 로 (게임 시각은 fps 고정 — GIF·영상용). 진행은 RecordStatus
        public static string Record(string arg)
        {
            string[] p = arg.Split(',');
            int frames = p.Length > 1 ? int.Parse(p[1]) : 90;
            int fps = p.Length > 2 && p[2].Length > 0 ? int.Parse(p[2]) : 30;
            bool noHud = p.Length > 3 && p[3].Trim() == "nohud";
            DevTrace.BeginRecord(p[0], frames, fps, noHud);
            return $"recording {frames} frames @{fps}{(noHud ? " (HUD 숨김)" : "")} -> {p[0]}";
        }

        public static string RecordStatus() => DevTrace.RecordStatus;

        // 동작 클립 굽기 (플레이 중, 내 생존자): 절차 자세(뛰어들기·엎드림 8방향·일어서기 / 뛰어넘기·올라서기·슬라이딩 / 다운·사망·제압)를 휴머노이드 포즈로 기록
        // → 끝나면 BakeActionStatus 가 done, 그다음 invoke L4D.EditorTools.SurvivorAnimationBuilder.WriteActionClips 가 Animations/Survivor/Actions/*.anim 으로 저장(덮어씀)하고 DB 에 넣는다
        // 인자 = 이름 앞부분이면 그 클립만 (예: "Dive_Air_" = 공중 8방향만 — 손으로 다듬은 다른 클립은 굽지도 쓰지도 않게)
        public static string BakeActionClips(string only)
        {
            DevTrace.BeginBakeActions(string.IsNullOrWhiteSpace(only) ? null : only.Trim());
            return "baking" + (string.IsNullOrWhiteSpace(only) ? "" : " " + only.Trim());
        }

        public static string BakeActionStatus() => DevTrace.BakeStatus;

        // "경로.png": 카메라(View 가 있으면 그것)를 텍스처로 렌더해 저장 — Game 창이 가려져 있어도 된다 (브릿지 shot 은 Game 창이 그려질 때만)
        public static string Shot(string arg) => DevTrace.RenderShot(arg) ? "saved " + arg : "no camera";

        public static string TimeInfo() => $"timeScale={Time.timeScale} time={Time.time:F1} frame={Time.frameCount} captureFramerate={Time.captureFramerate} paused={PauseMenu.BlocksInput}";

        // "1|0": 테스트용 — 그 자리에서 엎드리기 / 해제
        public static string Prone(string arg)
        {
            Survivor me = Survivor.Local;
            if (me == null) return "no local survivor";
            me.Motor.DevForceProne(arg != "0");
            return "prone " + (arg != "0");
        }

        // "[crunch,lift,center]": 등을 대고 엎드린 자세(발 쪽 조준)의 상체 일으킴 각도·총 들어 올림 높이·가슴 가운데 비율 (모든 생존자, 튜닝용).
        // 상체 각도는 절차 자세라 클립 모드에선 다시 구워야 보인다 (AnimMode procedural 로 확인)
        public static string Supine(string arg)
        {
            if (!string.IsNullOrEmpty(arg))
            {
                float[] v = System.Array.ConvertAll(arg.Split(','), x => float.Parse(x, CultureInfo.InvariantCulture));
                foreach (Survivor s in Survivor.All)
                {
                    var m = s.GetComponent<SurvivorModel>();
                    if (m == null) continue;
                    m.supineCrunch = v[0];
                    if (v.Length > 1) m.supineGunLift = v[1];
                    if (v.Length > 2) m.supineGunCenter = v[2];
                }
            }
            Survivor me = Survivor.Local;
            SurvivorModel model = me != null ? me.GetComponent<SurvivorModel>() : null;
            if (model == null) return "no local model";
            return $"crunch={model.supineCrunch} lift={model.supineGunLift} center={model.supineGunCenter}";
        }

        // "grounded,hipBobKeep,movingCrouch,footLiftKeep,upperBodyCalm[,hipDipKeep,gunSteady]" | "set": 모든 생존자의 차분한 걸음 값 (튜닝/비교용).
        // 값을 주면 세트 값 대신 이 값(컴포넌트)을 쓰고, "set" 이면 다시 세트 값. 인자 없으면 지금 쓰는 값
        public static string Gait(string arg)
        {
            if (arg == "set") SurvivorModel.UseComponentGait = false;
            else if (!string.IsNullOrEmpty(arg))
            {
                float[] v = System.Array.ConvertAll(arg.Split(','), x => float.Parse(x, CultureInfo.InvariantCulture));
                foreach (Survivor s in Survivor.All)
                {
                    var m = s.GetComponent<SurvivorModel>();
                    if (m == null) continue;
                    m.groundedGait = v[0]; m.hipBobKeep = v[1]; m.movingCrouch = v[2]; m.footLiftKeep = v[3]; m.upperBodyCalm = v[4];
                    if (v.Length > 6) { m.hipDipKeep = v[5]; m.gunSteady = v[6]; }
                }
                SurvivorModel.UseComponentGait = true;
            }
            Survivor me = Survivor.Local;
            SurvivorModel model = me != null ? me.GetComponent<SurvivorModel>() : null;
            if (model == null) return "no local model";
            SurvivorAnimSet.Gait g = model.CurrentGait;
            return $"{(SurvivorModel.UseComponentGait ? "component" : "set")} grounded={g.grounded} hipBobKeep={g.hipBobKeep} movingCrouch={g.movingCrouch} footLiftKeep={g.footLiftKeep} upperBodyCalm={g.upperBodyCalm} hipDipKeep={g.hipDipKeep} gunSteady={g.gunSteady}";
        }

        // "[생존자 이름]": 클립 재생 상태 (가중치·위상·다리 방향·절차 비율·무기 팔·발 지면 보정)
        public static string Anim(string arg)
        {
            var sb = new StringBuilder();
            foreach (Survivor s in Survivor.All)
            {
                if (!string.IsNullOrEmpty(arg) ? s.displayName != arg : !s.IsMine) continue;
                var m = s.GetComponent<SurvivorModel>();
                sb.Append($"[{s.displayName} {(m != null ? m.AnimInfo : "-")}] ");
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        // "초,Hold|Release|Press|Move,인자" : 게임 시각으로 그만큼 뒤에 입력 (짧은 타이밍이 필요한 테스트용, 예: After 0.5,Hold,Crouch / After 1,Move,0;1)
        public static string After(string arg)
        {
            string[] p = arg.Split(new[] { ',' }, 3);
            float delay = float.Parse(p[0], CultureInfo.InvariantCulture);
            string what = p[1], value = p.Length > 2 ? p[2] : "";
            System.Action a = what switch
            {
                "Hold" => () => Hold(value),
                "Release" => () => Release(value),
                "Press" => () => Press(value),
                "Move" => () => Move(value.Replace(';', ',')),
                _ => null
            };
            if (a == null) return "unknown " + what;
            DevTrace.Schedule(delay, a);
            return "scheduled";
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
            NetSession.LoadScene(GameScenes.Choose(int.Parse(arg.Trim())));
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

        // 스폰 지점 표본: "종류[,n]" (horde|common|special|tank, 기본 horde 200) — 플레이어 기준 그 종류의 디렉터 조건으로 n 번 뽑아
        // 구역 밖·세이프룸 안에 떨어진 수, 숨은 비율, 구역별 횟수
        public static string SpawnScan(string arg)
        {
            string[] a = string.IsNullOrEmpty(arg) ? new string[0] : arg.Split(',');
            SpawnZoneKind kind = a.Length > 0 && a[0].Trim().Length > 0 ? ParseKind(a[0]) : SpawnZoneKind.Horde;
            int n = a.Length > 1 ? int.Parse(a[1]) : 200;
            AIDirector d = AIDirector.I;
            Vector2 range = kind switch
            {
                SpawnZoneKind.Common => d != null ? new Vector2(d.wandererMinDistance, d.wandererMaxDistance) : new Vector2(25f, 55f),
                SpawnZoneKind.Special => d != null ? new Vector2(d.specialMinDistance, d.specialMaxDistance) : new Vector2(20f, 40f),
                SpawnZoneKind.Tank => new Vector2(25f, 45f),
                _ => d != null ? new Vector2(d.mobMinDistance, d.mobMaxDistance) : new Vector2(20f, 40f),
            };
            var player = PC();
            int found = 0, inside = 0, outside = 0, hidden = 0;
            var perZone = new Dictionary<string, int>();
            Vector3 example = Vector3.zero;
            for (int i = 0; i < n; i++)
            {
                if (!SpawnFinder.Find(kind, player.transform.position, range.x, range.y, 0.6f, kind != SpawnZoneKind.Common, out Vector3 p, out SpawnZone zone)) continue;
                found++;
                if (SpawnFinder.IsHidden(p)) hidden++;
                if (zone == null || !zone.Contains(p, 0.5f)) outside++;
                string key = zone != null ? SpawnZone.Number(zone.name) : "-";
                perZone[key] = perZone.TryGetValue(key, out int c) ? c + 1 : 1;
                if (SpawnFinder.InNoSpawnZone(p, 0f))
                {
                    inside++;
                    example = p;
                }
            }
            var sb = new StringBuilder($"{kind} {range.x:F0}~{range.y:F0}m found={found}/{n} hidden={hidden} outsideZone={outside} inSaferoom={inside}");
            if (inside > 0) sb.Append($" e.g.{example:F1}");
            sb.Append(" zones=");
            foreach (var kv in perZone) sb.Append($"{kv.Key}:{kv.Value} ");
            return sb.ToString();
        }

        static SpawnZoneKind ParseKind(string s) => s.Trim().ToLowerInvariant() switch
        {
            "common" or "wander" => SpawnZoneKind.Common,
            "special" => SpawnZoneKind.Special,
            "tank" => SpawnZoneKind.Tank,
            _ => SpawnZoneKind.Horde,
        };

        // 스폰 구역 목록: 번호·종류·넓이·켜짐·플레이어와의 거리·NavMesh 표본 성공률·지금까지 나온 수. 인자 = 종류로 거르기
        public static string SpawnZones(string arg)
        {
            SpawnZoneKind filter = string.IsNullOrEmpty(arg) ? SpawnZoneKind.All : ParseKind(arg);
            var player = PC();
            var zones = new List<SpawnZone>(Object.FindObjectsByType<SpawnZone>(FindObjectsInactive.Include));
            zones.Sort((x, y) => string.CompareOrdinal(x.name, y.name));
            var sb = new StringBuilder($"zones={zones.Count} ");
            int total = 0;
            foreach (SpawnZone z in zones)
            {
                if ((z.kinds & filter) == 0) continue;
                int ok = 0;
                for (int i = 0; i < 10; i++) if (z.TrySample(out _, 1)) ok++;
                float dist = player != null ? z.NearestDistance(player.transform.position) : -1f;
                sb.Append($"[{z.name} {z.KindLabel} {z.size.x:F0}x{z.size.z:F0} on={z.isActiveAndEnabled} d={dist:F0} nav={ok * 10}% spawned={z.spawned}] ");
                total += z.spawned;
            }
            sb.Append($"total spawned={total}");
            return sb.ToString();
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
            var player = PC();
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

        // 오픈 미션 상태: 목표별 상태/진행도, 탈출 단계, 둥지
        public static string Mission()
        {
            OpenMission m = OpenMission.I;
            if (m == null) return "no mission";
            var sb = new StringBuilder($"done={m.DoneCount}/{m.objectives.Length} ");
            for (int i = 0; i < m.objectives.Length; i++)
            {
                MissionObjective o = m.objectives[i];
                sb.Append($"[{i} {o.name} {o.CurrentState} {o.Progress01:P0}{(o.Stalled ? " stalled" : "")}] ");
            }
            int fired = 0, nests = 0;
            foreach (ZombieNest n in Object.FindObjectsByType<ZombieNest>(FindObjectsInactive.Exclude))
            {
                nests++;
                if (n.Fired) fired++;
            }
            sb.Append($"nests={fired}/{nests} director={(AIDirector.I != null && AIDirector.I.IsActive)} ");
            if (m.extraction != null) sb.Append(Finale());
            return sb.ToString();
        }

        // "n|all" — 목표 강제 완료 (호스트)
        public static string MissionDone(string arg)
        {
            OpenMission m = OpenMission.I;
            if (m == null) return "no mission";
            for (int i = 0; i < m.objectives.Length; i++)
                if (arg.Trim() == "all" || arg.Trim() == i.ToString()) m.objectives[i].DebugComplete();
            return Mission();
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
            var player = PC();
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

        // ---------------- 메뉴 / 설정 ----------------

        public static string MenuOpen()
        {
            var m = Object.FindAnyObjectByType<PauseMenu>();
            if (m == null) return "no PauseMenu";
            m.Open();
            return $"open={PauseMenu.IsOpen} timeScale={Time.timeScale}";
        }

        public static string MenuClose()
        {
            var m = Object.FindAnyObjectByType<PauseMenu>();
            if (m == null) return "no PauseMenu";
            m.Close();
            return $"open={PauseMenu.IsOpen} timeScale={Time.timeScale}";
        }

        // "sound" | "controls"
        public static string MenuSettings(string arg)
        {
            var m = Object.FindAnyObjectByType<PauseMenu>();
            if (m != null && !PauseMenu.IsOpen) m.Open();
            if (m != null) m.OpenSettings();
            var panel = Object.FindAnyObjectByType<SettingsPanel>(FindObjectsInactive.Include);
            if (panel == null) return "no SettingsPanel";
            if (m == null) panel.Open();
            if (arg.Trim() == "controls") panel.ShowControls();
            return "ok";
        }

        // "master|sfx|amb|music,0~1"
        public static string Volume(string arg)
        {
            string[] p = arg.Split(',');
            float v = float.Parse(p[1], CultureInfo.InvariantCulture);
            switch (p[0].Trim())
            {
                case "master": GameSettings.Master = v; break;
                case "sfx": GameSettings.Sfx = v; break;
                case "amb": GameSettings.Ambience = v; break;
                case "music": GameSettings.Music = v; break;
                default: return "unknown bus";
            }
            return GameSettings.Describe() + $" listener={AudioListener.volume:F2}";
        }

        public static string Settings() => $"{GameSettings.Describe()} listener={AudioListener.volume:F2} | {GameInput.I.Describe()}";

        // 키 설정 화면의 n 번째 항목을 키 입력 대기로 (실제 리바인딩 경로 그대로)
        public static string Rebind(string arg)
        {
            var panel = Object.FindAnyObjectByType<SettingsPanel>(FindObjectsInactive.Include);
            if (panel == null || !panel.gameObject.activeInHierarchy) return "settings not open (MenuSettings controls)";
            int i = int.Parse(arg.Trim());
            panel.StartRebind(i);
            return $"waiting key for {GameInput.I.Rebindables[i].label} rebinding={SettingsPanel.IsRebinding}";
        }

        // 가상 키보드 이벤트 (예: "g", "escape"). KeyUp 으로 뗀다
        public static string KeyDown(string arg)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return "no keyboard";
            var key = (UnityEngine.InputSystem.Key)System.Enum.Parse(typeof(UnityEngine.InputSystem.Key), arg.Trim(), true);
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState(key));
            return "down " + key;
        }

        public static string KeyUp()
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            if (kb == null) return "no keyboard";
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(kb, new UnityEngine.InputSystem.LowLevel.KeyboardState());
            return $"up rebinding={SettingsPanel.IsRebinding}";
        }

        public static string ResetSettings()
        {
            GameSettings.ResetAudio();
            GameSettings.Sensitivity = 1f;
            GameSettings.InvertY = false;
            GameInput.I.ResetBindings();
            return Settings();
        }

        // ---------------- 네트워크 ----------------

        // 접속 상태 + 생존자 조종자
        public static string NetStatus()
        {
            var m = Unity.Netcode.NetworkManager.Singleton;
            if (m == null) return "no NetworkManager";
            string role = !m.IsListening ? "offline" : m.IsHost ? "host" : m.IsServer ? "server" : "client";
            string clients = m.IsListening && m.IsServer ? string.Join(",", m.ConnectedClientsIds) : "-";
            return $"role={role} local={(m.IsListening ? m.LocalClientId.ToString() : "-")} clients=[{clients}] rtt={Net.Rtt:F0}ms " +
                   $"scene={UnityEngine.SceneManagement.SceneManager.GetActiveScene().name} pendingLoad={NetSession.PendingLoad} " +
                   $"me={(Survivor.Local != null ? Survivor.Local.displayName : "-")} | {GameFlow.Describe()}";
        }

        // 생존자 전원: 조종자/위치/체력/무기 (호스트·클라이언트 각자 보이는 값)
        public static string TeamInfo()
        {
            var sb = new StringBuilder();
            foreach (Survivor s in Survivor.All)
            {
                WeaponInstance w = s.Weapons != null ? s.Weapons.Current : null;
                SurvivorHealth h = s.SurvivorHealth;
                var fl = s.GetComponent<Flashlight>();
                sb.Append($"[{s.displayName} {(s.IsBot ? "bot" : $"c{s.ControllerId}")}{(s.IsMine ? "*" : "")} owner={(s.IsSpawned ? s.OwnerClientId.ToString() : "-")} light={(fl != null && fl.IsOn ? "on" : "off")} " +
                          $"pos={s.Position:F1} yaw={s.transform.eulerAngles.y:F0} hp={(h != null ? h.Total : 0f):F0}{(s.IsIncapacitated ? "(down)" : "")} " +
                          $"{(w != null ? $"{w.data.name} {w.magazine}/{w.reserve}" : "-")} aim={s.Weapons.AimForward:F2} " +
                          $"pk={s.Motor.ParkourKind}:{s.Motor.ParkourProgress:F2} ccH={s.Motor.Controller.height:F2}] ");
            }
            return sb.ToString();
        }

        // 내 생존자 주변 8m 의 상호작용 대상 (이름@위치 사용가능여부)
        public static string Interactables()
        {
            Survivor me = Survivor.Local;
            if (me == null) return "no local survivor";
            var sb = new StringBuilder();
            foreach (Interactable it in Object.FindObjectsByType<Interactable>(FindObjectsInactive.Exclude))
            {
                float d = Vector3.Distance(it.FocusPoint, me.Position);
                if (d > 8f || it.transform.IsChildOf(me.transform)) continue;
                // shown = 모양이 보이는가 (다 주운 줍기는 모든 피어에서 숨는다 — Interactable.ShowDepleted)
                Renderer r = it.GetComponentInChildren<Renderer>(true);
                bool shown = r != null && r.enabled;
                sb.Append($"[{it.name}@{it.FocusPoint:F1} d={d:F1} can={it.CanInteract(me.Interactor)} shown={shown}] ");
            }
            return sb.Length > 0 ? sb.ToString() : "none";
        }

        // 이름에 arg 가 들어간 가장 가까운 상호작용 대상 1m 앞으로 가서 바라본다 (순간이동, 소유자)
        public static string GoToInteractable(string arg)
        {
            Survivor me = Survivor.Local;
            if (me == null) return "no local survivor";
            Interactable best = null;
            float bestD = float.MaxValue;
            foreach (Interactable it in Object.FindObjectsByType<Interactable>(FindObjectsInactive.Exclude))
            {
                if (!it.name.Contains(arg) || it.transform.IsChildOf(me.transform)) continue;
                float d = Vector3.Distance(it.FocusPoint, me.Position);
                if (d < bestD)
                {
                    bestD = d;
                    best = it;
                }
            }
            if (best == null) return "not found " + arg;
            Vector3 to = best.FocusPoint - me.Position;
            to.y = 0f;
            Vector3 stand = best.FocusPoint - to.normalized * 1.1f;
            if (UnityEngine.AI.NavMesh.SamplePosition(stand, out var hit, 2f, UnityEngine.AI.NavMesh.AllAreas)) stand = hit.position;
            me.Motor.Teleport(stand + Vector3.up * 0.05f);
            Vector3 p = best.FocusPoint;
            AimAt($"{p.x.ToString(CultureInfo.InvariantCulture)},{p.y.ToString(CultureInfo.InvariantCulture)},{p.z.ToString(CultureInfo.InvariantCulture)}");
            return $"at {best.name} {best.FocusPoint:F1}";
        }

        // 메뉴(또는 아무 데서나): "주소[:포트]" 로 참가
        public static string Join(string arg)
        {
            string[] p = (string.IsNullOrEmpty(arg) ? "127.0.0.1" : arg.Trim()).Split(':');
            ushort port = p.Length > 1 ? ushort.Parse(p[1]) : Net.DefaultPort;
            NetBootstrap.Ensure();
            if (NetSession.I == null) return "no NetSession";
            NetSession.I.Join(p[0], port); // 전진 기지를 호스트 중이면 닫고 접속 (통신 장비와 같은 길)
            return $"connecting {p[0]}:{port}";
        }

        // 게임 번호 n 으로 바로 (인자 없으면 1): 호스트 중이면(전진 기지) 모두 함께 그 씬으로, 세션이 없으면 호스트 시작
        public static string Host(string arg)
        {
            int n = string.IsNullOrEmpty(arg) ? 1 : int.Parse(arg.Trim());
            NetBootstrap.Ensure();
            if (NetSession.I == null) return "no NetSession";
            if (Net.IsOnline && Net.IsHost)
            {
                NetSession.LoadScene(GameScenes.Choose(n));
                return $"loading {GameScenes.ForIndex(n)}";
            }
            return NetSession.I.StartHost(GameScenes.Choose(n)) ? $"hosting {GameScenes.ForIndex(n)}" : "failed: " + NetSession.LastMessage;
        }

        public static string Leave()
        {
            if (NetSession.I == null) return "no NetSession";
            NetSession.I.Leave("테스트: 나가기");
            return "left";
        }

        public static string SetName(string arg)
        {
            NetSession.LocalName = arg;
            return "name=" + arg;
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
