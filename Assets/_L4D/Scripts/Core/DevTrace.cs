#if UNITY_EDITOR || DEBUG
using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace L4D
{
    // 테스트용 (DevTools.Trace/TraceDump): 브릿지 명령은 프레임보다 빨리 처리돼 짧은 동작을 놓치므로,
    // 매 프레임 로컬 생존자의 위치·파쿠르 상태를 기록하고 파쿠르 진행도가 지정한 값을 넘는 순간 화면을 저장한다.
    [DefaultExecutionOrder(500)] // LateUpdate 측정은 SurvivorModel(120) 이 자세를 정한 뒤
    public partial class DevTrace : MonoBehaviour
    {
        static DevTrace _i;
        readonly StringBuilder _log = new StringBuilder();
        float _start, _until, _nextIdle;
        string _shotPrefix;
        float[] _shotAt;
        int _shotIndex, _shots;
        ParkourKind _lastKind;
        bool _lastGrounded, _everyFrame;
        // 예약 입력 (DevTools.After): 브릿지 지연과 무관하게 게임 시각 기준으로 실행
        readonly List<(float at, System.Action action)> _scheduled = new List<(float, System.Action)>();

        static DevTrace I
        {
            get
            {
                if (_i == null)
                {
                    var go = new GameObject("[DevTrace]");
                    DontDestroyOnLoad(go);
                    _i = go.AddComponent<DevTrace>();
                }
                return _i;
            }
        }

        public static void Schedule(float delay, System.Action action) => I._scheduled.Add((Time.time + delay, action));

        // 발 미끄러짐: 바닥에 닿아 있는 발(발목 높이 + 6cm 이내)의 수평 속도 평균 = 디딘 발이 미끄러지는 정도
        float _slipUntil, _slipSum, _slipTime, _slipSpeedSum, _slipFrames, _slipMax, _slipTotal;
        // 골반 높이(모델 기준) 합/제곱합 → 표준편차, 두 발이 모두 뜬 시간
        double _hipSum, _hipSq, _gunSum, _gunSq;
        float _airTime;
        Vector3[] _slipLast;
        // 렌더링 통계: ProfilerRecorder(배치·드로우콜·SetPass·삼각형·메인 스레드) + 프레임 시간을 일정 시간 평균
        Unity.Profiling.ProfilerRecorder _batches, _draws, _setpass, _tris, _main;
        float _rsUntil, _rsFrames, _rsFrameMs;
        double _rsBatches, _rsDraws, _rsSetpass, _rsTris, _rsMain;

        public static void BeginRenderStats(float seconds)
        {
            _ = I;
            if (!_i._batches.Valid)
            {
                _i._batches = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Batches Count");
                _i._draws = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Draw Calls Count");
                _i._setpass = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "SetPass Calls Count");
                _i._tris = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Render, "Triangles Count");
                _i._main = Unity.Profiling.ProfilerRecorder.StartNew(Unity.Profiling.ProfilerCategory.Internal, "Main Thread", 15);
            }
            _i._rsUntil = Time.unscaledTime + seconds;
            _i._rsFrames = _i._rsFrameMs = 0f;
            _i._rsBatches = _i._rsDraws = _i._rsSetpass = _i._rsTris = _i._rsMain = 0;
        }

        public static string RenderStats()
        {
            if (_i == null || _i._rsFrames <= 0f) return "no data";
            float n = _i._rsFrames;
            return $"{(Time.unscaledTime < _i._rsUntil ? "(measuring) " : "")}batches={_i._rsBatches / n:F0} drawCalls={_i._rsDraws / n:F0} setPass={_i._rsSetpass / n:F0} " +
                   $"tris={_i._rsTris / n / 1000:F0}k frame={_i._rsFrameMs / n:F2}ms mainThread={_i._rsMain / n / 1e6:F2}ms frames={n:F0} " +
                   $"gpuDriven={UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset u && u.gpuResidentDrawerMode != UnityEngine.Rendering.GPUResidentDrawerMode.Disabled}";
        }

        // 에디터: 렌더 카운터가 0 으로 오는 경우가 있어 Game 창 통계(UnityEditor.UnityStats)를 리플렉션으로 읽는다
        static System.Reflection.PropertyInfo _statBatches, _statDraws, _statSetPass, _statTris;
        static bool _statInit;

        static long EditorStat(System.Reflection.PropertyInfo p) => p != null ? System.Convert.ToInt64(p.GetValue(null)) : 0;

        void SampleRenderStats()
        {
            if (Time.unscaledTime > _rsUntil || !_batches.Valid) return;
            if (!_statInit)
            {
                _statInit = true;
                System.Type t = System.Type.GetType("UnityEditor.UnityStats, UnityEditor");
                if (t != null)
                {
                    _statBatches = t.GetProperty("batches");
                    _statDraws = t.GetProperty("drawCalls");
                    _statSetPass = t.GetProperty("setPassCalls");
                    _statTris = t.GetProperty("triangles");
                }
            }
            _rsFrames++;
            _rsFrameMs += Time.unscaledDeltaTime * 1000f;
            long b = _batches.LastValue, d = _draws.LastValue;
            if (b == 0 && _statBatches != null) b = EditorStat(_statBatches);
            if (d == 0 && _statDraws != null) d = EditorStat(_statDraws);
            _rsBatches += b;
            _rsDraws += d;
            _rsSetpass += _setpass.LastValue;
            _rsTris += _tris.LastValue;
            _rsMain += _main.Valid ? _main.LastValue : 0;
        }

        System.Text.StringBuilder _footLog;
        float _footLogStart;
        public static string FootLog() => _i != null && _i._footLog != null ? _i._footLog.ToString() : "none";

        public static void BeginFootSlip(float seconds)
        {
            _ = I;
            _i._footLog = new System.Text.StringBuilder();
            _i._footLogStart = Time.time;
            _i._slipUntil = Time.time + seconds;
            _i._slipSum = _i._slipTime = _i._slipSpeedSum = _i._slipFrames = _i._slipMax = _i._slipTotal = 0f;
            _i._hipSum = _i._hipSq = _i._gunSum = _i._gunSq = 0;
            _i._airTime = 0f;
            _i._slipLast = null;
        }

        public static string FootSlip() => _i == null || _i._slipFrames <= 0f ? "no data" :
            $"{(Time.time < _i._slipUntil ? "(measuring) " : "")}plantedSlip={_i._slipSum / Mathf.Max(1e-4f, _i._slipTime):F3}m/s max={_i._slipMax:F2} " +
            $"planted={_i._slipTime / Mathf.Max(1e-4f, _i._slipTotal):P0} bodySpeed={_i._slipSpeedSum / _i._slipFrames:F2} " +
            $"hipBob={System.Math.Sqrt(System.Math.Max(0, _i._hipSq / _i._slipFrames - (_i._hipSum / _i._slipFrames) * (_i._hipSum / _i._slipFrames))) * 100:F1}cm " +
            $"gunBob={System.Math.Sqrt(System.Math.Max(0, _i._gunSq / _i._slipFrames - (_i._gunSum / _i._slipFrames) * (_i._gunSum / _i._slipFrames))) * 100:F1}cm " +
            $"bothFeetUp={_i._airTime / Mathf.Max(1e-4f, _i._slipTotal):P0}";

        void MeasureFootSlip()
        {
            if (Time.time > _slipUntil) return;
            Survivor s = Survivor.Local;
            SurvivorModel model = s != null ? s.GetComponent<SurvivorModel>() : null;
            if (model == null || !model.HasModel || Time.deltaTime <= 0f) return;
            if (_slipLast == null) _slipLast = new[] { model.Foot(0).position, model.Foot(1).position };
            // 디딘 발 = 두 발 중 낮은 쪽이 바닥 가까이 (발목 높이 + 3cm) 있을 때
            float ground = s.transform.position.y + model.FootHeight + 0.03f;
            Vector3 p0 = model.Foot(0).position, p1 = model.Foot(1).position;
            int low = p0.y <= p1.y ? 0 : 1;
            Vector3 p = low == 0 ? p0 : p1;
            Vector3 d = p - _slipLast[low];
            _slipLast[0] = p0;
            _slipLast[1] = p1;
            float v = new Vector2(d.x, d.z).magnitude / Time.deltaTime;
            if (p.y <= ground && v < 20f) // 20 m/s 이상 = 순간이동
            {
                _slipSum += v * Time.deltaTime;
                _slipTime += Time.deltaTime;
                _slipMax = Mathf.Max(_slipMax, v);
            }
            if (_footLog != null && _footLog.Length < 6000)
                _footLog.Append($"{Time.time - _footLogStart:F3} L=({p0.x:F2},{p0.y - s.transform.position.y:F2}) R=({p1.x:F2},{p1.y - s.transform.position.y:F2}) body={s.transform.position.x:F2}\n");
            if (model.Hips != null)
            {
                double hy = s.transform.InverseTransformPoint(model.Hips.position).y;
                _hipSum += hy;
                _hipSq += hy * hy;
            }
            if (p0.y > ground && p1.y > ground) _airTime += Time.deltaTime;
            if (s.Weapons != null && s.Weapons.aimPivot != null)
            {
                double gy = s.transform.InverseTransformPoint(s.Weapons.aimPivot.position).y;
                _gunSum += gy;
                _gunSq += gy * gy;
            }
            _slipSpeedSum += s.Motor.PlanarVelocity.magnitude;
            _slipFrames++;
            _slipTotal += Time.deltaTime;
        }

        string _who;

        public static void Begin(float seconds, string shotPrefix, float[] shotAt, string who = null)
        {
            _ = I;
            _i._who = who;
            _i._log.Clear();
            _i._start = Time.time;
            _i._until = Time.time + seconds;
            // 접두어 "frames" = 스크린샷 없이 매 프레임 기록
            _i._everyFrame = shotPrefix == "frames";
            _i._shotPrefix = _i._everyFrame ? null : shotPrefix;
            _i._shotAt = shotAt;
            _i._shotIndex = 0;
            _i._shots = 0;
            _i._lastKind = ParkourKind.None;
            _i._nextIdle = 0f;
        }

        public static string Dump() => _i == null ? "no trace" : (Time.time < _i._until ? "(recording) " : "") + _i._log;

        void LateUpdate()
        {
            CaptureRequested();
            MeasureFootSlip();
            SampleRenderStats();
            SampleProfile();
            UpdateView();
        }

        // 자세 확인용 카메라: 생존자 몸 기준 위치에서 가슴을 바라보며 화면을 덮는다 (+ 조명). 스크린샷이 이 시점으로 찍힌다
        Camera _viewCam;
        Vector3 _viewOffset;
        string _viewWho;
        float _viewHeight = 0.95f;
        Vector2 _viewLook;
        public static bool ViewHands; // 두 손 가운데를 바라본다 (offset 은 그 점 기준)

        // offset = 카메라 위치(몸 좌표), height = 바라볼 높이, look = 바라볼 점의 (오른쪽, 앞) 오프셋
        public static void View(string who, Vector3 offset, float height = 0.95f, Vector2 look = default)
        {
            _ = I;
            if (_i._viewCam == null)
            {
                var go = new GameObject("[DevViewCam]");
                go.transform.SetParent(_i.transform, false);
                _i._viewCam = go.AddComponent<Camera>();
                _i._viewCam.depth = 100;
                _i._viewCam.fieldOfView = 40f;
                _i._viewCam.nearClipPlane = 0.05f;
                var light = go.AddComponent<Light>();
                light.type = LightType.Point;
                light.range = 8f;
                light.intensity = 3f;
                light.shadows = LightShadows.None;
            }
            _i._viewOffset = offset;
            _i._viewWho = who;
            _i._viewHeight = height;
            _i._viewLook = look;
        }

        public static void ViewOff()
        {
            if (_i != null && _i._viewCam != null) Destroy(_i._viewCam.gameObject);
        }

        void UpdateView()
        {
            if (_viewCam == null) return;
            // 대상: 생존자 이름, 또는 npc0/npc1… = 인간형 적 (HumanNPC.All 순서)
            Transform t = Survivor.Local != null ? Survivor.Local.transform : null;
            if (!string.IsNullOrEmpty(_viewWho) && _viewWho.StartsWith("npc") && int.TryParse(_viewWho.Substring(3), out int ni))
                t = ni < HumanNPC.All.Count ? HumanNPC.All[ni].transform : null;
            else if (!string.IsNullOrEmpty(_viewWho))
                foreach (Survivor o in Survivor.All)
                    if (o.displayName == _viewWho) t = o.transform;
            if (t == null) return;
            Vector3 c = t.position + Vector3.up * _viewHeight + t.right * _viewLook.x + t.forward * _viewLook.y;
            SurvivorModel model = t.GetComponent<SurvivorModel>();
            if (ViewHands && model != null && model.HasModel) c = (model.Hand(0).position + model.Hand(1).position) * 0.5f;
            Vector3 pos = c + t.rotation * _viewOffset;
            _viewCam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(c - pos));
        }

        // ---- 동작 클립 굽기 (DevTools.BakeActionClips): 내 생존자를 그 자리에 엎드린 상태(몸 방향 고정)로 두고, SurvivorModel.Bake 로 절차 자세를 하나씩 세워
        // 프레임 끝에 휴머노이드 포즈를 기록한다 — 뛰어들기(공중·엎드림 8방향·일어서기) / 파쿠르(뛰어넘기·올라서기 진행도, 슬라이딩) / 다운·사망·제압.
        // 저장은 에디터(SurvivorAnimationBuilder.WriteActionClips)가 BakedActions 를 읽어 .anim 으로
        public static readonly Dictionary<string, List<(float t, HumanPose pose)>> BakedActions = new Dictionary<string, List<(float t, HumanPose pose)>>();
        public static string BakeStatus = "idle";
        // 기록 요청: SurvivorModel(실행 순서 120)이 자세를 정한 뒤 이 LateUpdate(500)에서 잡는다 (WaitForEndOfFrame 은 Game 창이 안 그려지면 오지 않는다)
        string _capClip;
        float _capT;
        bool _capPending;
        SurvivorModel _capModel;

        // 카메라를 텍스처로 직접 렌더해 PNG 저장 (Game 창이 그려지지 않아도 된다 — ScreenCapture 는 Game 창이 안 보이면 저장되지 않는다).
        // 자세 확인 카메라(View)가 있으면 그것, 없으면 메인 카메라
        public static bool RenderShot(string path, int width = 1280, int height = 720)
        {
            Camera cam = _i != null && _i._viewCam != null ? _i._viewCam : Camera.main;
            if (cam == null) return false;
            var rt = RenderTexture.GetTemporary(width, height, 24, RenderTextureFormat.ARGB32);
            var req = new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = rt };
            if (UnityEngine.Rendering.RenderPipeline.SupportsRenderRequest(cam, req))
                UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(cam, req);
            else
            {
                RenderTexture prev = cam.targetTexture;
                cam.targetTexture = rt;
                cam.Render();
                cam.targetTexture = prev;
            }
            RenderTexture active = RenderTexture.active;
            RenderTexture.active = rt;
            var tex = new Texture2D(width, height, TextureFormat.RGB24, false);
            tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            tex.Apply();
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(rt);
            System.IO.Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
            System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            return true;
        }

        void CaptureRequested()
        {
            if (!_capPending) return;
            _capPending = false;
            var pose = new HumanPose();
            if (_capModel == null || !_capModel.CaptureHumanPose(ref pose)) return;
            if (!BakedActions.TryGetValue(_capClip, out List<(float t, HumanPose pose)> list)) BakedActions[_capClip] = list = new List<(float t, HumanPose pose)>();
            list.Add((_capT, pose));
        }
        public const int BakeProgressFrames = 16;

        // only = 이름 앞부분 (예: "Dive_Air_") 이면 그 클립만 굽는다
        public static void BeginBakeActions(string only = null)
        {
            _ = I;
            _bakeOnly = only;
            _i.StopAllCoroutines();
            _i.StartCoroutine(_i.BakeActionLoop());
        }

        static string _bakeOnly;

        static SurvivorModel.BakePose Pose(float dive = 0f, float prone = 0f, float getUpT = -1f, float aimYaw = 0f, float vaultT = -1f, float mantleT = -1f,
            float slide = 0f, float down = 0f, float dead = 0f, float pinned = 0f) =>
            new SurvivorModel.BakePose { on = true, dive = dive, prone = prone, getUpT = getUpT, aimYaw = aimYaw, vaultT = vaultT, mantleT = mantleT, slide = slide, down = down, dead = dead, pinned = pinned };

        System.Collections.IEnumerator BakeActionLoop()
        {
            Survivor s = Survivor.Local;
            SurvivorModel m = s != null ? s.GetComponent<SurvivorModel>() : null;
            if (m == null || !m.HasModel) { BakeStatus = "no local model"; yield break; }
            BakedActions.Clear();
            _capModel = m;
            DevTools.Clear();
            DevTools.Move("0,0");
            s.Motor.DevForceProne(true);
            float bodyYaw = s.transform.eulerAngles.y;
            string Yaw(float a) => (bodyYaw + a).ToString(System.Globalization.CultureInfo.InvariantCulture) + ",4";
            void Request(string clip, float t)
            {
                _capClip = clip;
                _capT = t;
                _capPending = true;
            }
            // 진행도 클립: 0~1 을 BakeProgressFrames 장으로 (duration = 클립 길이)
            System.Collections.IEnumerator Progress(string clip, float duration, System.Func<float, SurvivorModel.BakePose> pose)
            {
                SurvivorModel.Bake = pose(0f);
                for (int w = 0; w < 36; w++) yield return null; // 프레임으로 기다린다 (게임 시간 배율과 무관)
                for (int k = 0; k < BakeProgressFrames; k++)
                {
                    float t = k / (float)(BakeProgressFrames - 1);
                    BakeStatus = $"{clip} {t:F2}";
                    SurvivorModel.Bake = pose(t);
                    Request(clip, t * duration);
                    while (_capPending) yield return null;
                }
            }
            System.Collections.IEnumerator Still(string clip, SurvivorModel.BakePose pose, float wait = 0.8f)
            {
                BakeStatus = clip;
                SurvivorModel.Bake = pose;
                for (int w = 0, n = Mathf.RoundToInt(wait * 60f); w < n; w++) yield return null; // 총 드래그·자세 평활이 자리 잡게
                Request(clip, 0f);
                while (_capPending) yield return null;
            }

            bool Want(string clip) => string.IsNullOrEmpty(_bakeOnly) || clip.StartsWith(_bakeOnly, System.StringComparison.OrdinalIgnoreCase);

            // 뛰어들기: 공중 (슈퍼맨, 8방향이 없을 때의 한 장)
            DevTools.SetYaw(Yaw(0f));
            if (Want("Dive_Air")) yield return Still("Dive_Air", Pose(dive: 1f));

            // 공중 8방향: 총구가 뛰어든 방향(몸)에서 돌아간 각도 — 배 → 모로 → 등 (엎드림과 같은 구르기, 골반째)
            for (int i = 0; i < SurvivorAnimSet.Dirs; i++)
            {
                string clip = $"Dive_Air_{i * 360 / SurvivorAnimSet.Dirs:000}";
                if (!Want(clip)) continue;
                float a = Mathf.DeltaAngle(0f, i * 360f / SurvivorAnimSet.Dirs);
                DevTools.SetYaw(Yaw(a));
                yield return Still(clip, Pose(dive: 1f, aimYaw: a), 1.0f);
            }

            // 엎드림 조준 8방향 (총이 그 방향을 향할 때까지 기다렸다가)
            for (int i = 0; i < SurvivorAnimSet.Dirs; i++)
            {
                string clip = $"Prone_Aim_{i * 360 / SurvivorAnimSet.Dirs:000}";
                if (!Want(clip)) continue;
                float a = Mathf.DeltaAngle(0f, i * 360f / SurvivorAnimSet.Dirs);
                DevTools.SetYaw(Yaw(a));
                yield return Still(clip, Pose(prone: 1f, aimYaw: a), 1.0f);
            }
            DevTools.SetYaw(Yaw(0f));

            // 일어서기 / 파쿠르 진행도
            if (Want("Prone_GetUp")) yield return Progress("Prone_GetUp", s.Motor.getUpDuration, t => Pose(prone: 1f, getUpT: t));
            if (Want("Parkour_Vault")) yield return Progress("Parkour_Vault", s.Motor.vaultDuration, t => Pose(vaultT: t));
            if (Want("Parkour_Mantle")) yield return Progress("Parkour_Mantle", s.Motor.mantleDuration + s.Motor.mantleDurationPerMeter * 1.5f, t => Pose(mantleT: t));
            if (Want("Parkour_Slide")) yield return Still("Parkour_Slide", Pose(slide: 1f));

            // 다운 계열
            if (Want("Down_Idle")) yield return Still("Down_Idle", Pose(down: 1f));
            if (Want("Dead")) yield return Still("Dead", Pose(down: 1f, dead: 1f));
            if (Want("Pinned_Hunter")) yield return Still("Pinned_Hunter", Pose(pinned: 1f));

            SurvivorModel.Bake = default;
            s.Motor.DevForceProne(false);
            DevTools.SetYaw(Yaw(0f));
            BakeStatus = $"done {BakedActions.Count} clips";
        }

        // ---- 이동 클립 세트 비교 영상 (DevTools.AnimDemo): 세트 × 동작마다 같은 조건으로 걸어 프레임을 저장 ----
        // Time.captureFramerate 로 게임 시각을 프레임당 1/fps 로 고정 → 캡처가 느려도 동작 시각이 일정. 화면 가운데 정사각형을 JPG 로
        public static string DemoStatus = "idle";

        public static void BeginAnimDemo(string dir, SurvivorAnimSet[] sets, string[] modes, int frames, Vector3 start, float yaw, Vector3 viewOffset)
        {
            _ = I;
            _i.StopAllCoroutines();
            _i.StartCoroutine(_i.AnimDemoLoop(dir, sets, modes, frames, start, yaw, viewOffset));
        }

        System.Collections.IEnumerator AnimDemoLoop(string dir, SurvivorAnimSet[] sets, string[] modes, int frames, Vector3 start, float yaw, Vector3 viewOffset)
        {
            const int fps = 30;
            System.IO.Directory.CreateDirectory(dir);
            int prevCapture = Time.captureFramerate;
            Time.captureFramerate = fps;
            var stats = new StringBuilder();
            var wait = new WaitForEndOfFrame();
            string yawArg = yaw.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",5";
            View(null, viewOffset, 0.92f);
            // HUD(조준 레티클·줍기 안내 등)는 영상에서 뺀다
            var hidden = new List<Canvas>();
            foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
                if (c.enabled && c.isRootCanvas) { c.enabled = false; hidden.Add(c); }
            for (int si = 0; si < sets.Length; si++)
            {
                SurvivorAnimSet.SetOverride(sets[si]);
                foreach (string mode in modes)
                {
                    DemoStatus = $"{si + 1}/{sets.Length} {sets[si].Label} {mode}";
                    DevTools.Clear();
                    DevTools.Move("0,0");
                    DevTools.Teleport($"{start.x.ToString(System.Globalization.CultureInfo.InvariantCulture)},{start.y.ToString(System.Globalization.CultureInfo.InvariantCulture)},{start.z.ToString(System.Globalization.CultureInfo.InvariantCulture)}");
                    // 조준 이동(aimF/aimFR/aimR/aimBR/aimB/aimBL/aimL/aimFL, 걷기는 aimR_walk 처럼 _walk): 카메라를 돌려 어느 방향이든 같은 레인(yaw 방향)으로 움직인다
                    float camYaw = yaw;
                    Vector2 move = new Vector2(0f, mode == "walk" ? 0.32f : mode == "idle" ? 0f : 1f);
                    bool aim = mode.StartsWith("aim");
                    if (aim)
                    {
                        string d = mode.Substring(3).Replace("_walk", "");
                        float rel = d == "F" ? 0f : d == "FR" ? 45f : d == "R" ? 90f : d == "BR" ? 135f : d == "B" ? 180f : d == "BL" ? -135f : d == "L" ? -90f : -45f;
                        camYaw = yaw - rel;
                        float m = mode.EndsWith("_walk") ? 0.32f : 1f;
                        move = new Vector2(Mathf.Sin(rel * Mathf.Deg2Rad), Mathf.Cos(rel * Mathf.Deg2Rad)) * m;
                        DevTools.SetYaw(camYaw.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",5");
                        DevTools.Hold("Aim");
                    }
                    else DevTools.SetYaw(yawArg);
                    for (int k = 0; k < fps / 2; k++) yield return null;
                    DevTools.Move(move.x.ToString(System.Globalization.CultureInfo.InvariantCulture) + "," + move.y.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    if (mode == "sprint") DevTools.Hold("Sprint");
                    if (mode == "crouch" || mode == "crouchidle") DevTools.Hold("Crouch");
                    if (mode == "crouchidle") DevTools.Move("0,0");
                    // 정속까지 1.5초 (가속·앉기 전환)
                    for (int k = 0; k < fps * 3 / 2; k++) yield return null;
                    BeginFootSlip(frames / (float)fps);
                    for (int k = 0; k < frames; k++)
                    {
                        yield return wait;
                        Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
                        int side = Mathf.Min(shot.width, shot.height);
                        var crop = new Texture2D(side, side, TextureFormat.RGB24, false);
                        crop.SetPixels(shot.GetPixels((shot.width - side) / 2, (shot.height - side) / 2, side, side));
                        crop.Apply();
                        System.IO.File.WriteAllBytes($"{dir}/{si:00}_{mode}_{k:000}.jpg", crop.EncodeToJPG(90));
                        Destroy(shot);
                        Destroy(crop);
                    }
                    stats.Append($"{si:00}\t{sets[si].Label}\t{mode}\t{FootSlip()}\n");
                }
            }
            DevTools.Clear();
            ViewOff();
            foreach (Canvas c in hidden) if (c != null) c.enabled = true;
            SurvivorAnimSet.SetOverride(null);
            Time.captureFramerate = prevCapture;
            System.IO.File.WriteAllText(dir + "/stats.txt", stats.ToString());
            DemoStatus = "done";
        }

        // ---- 연속 프레임 녹화 (DevTools.Record — 포트폴리오 GIF 등) ----
        // Time.captureFramerate 로 게임 시각을 프레임당 1/fps 로 고정 → 저장이 느려도 영상 속도가 일정. 화면 전체를 JPG 로
        public static string RecordStatus = "idle";

        public static void BeginRecord(string dir, int frames, int fps, bool hideHud)
        {
            _ = I;
            _i.StartCoroutine(_i.RecordLoop(dir, frames, fps, hideHud));
        }

        System.Collections.IEnumerator RecordLoop(string dir, int frames, int fps, bool hideHud)
        {
            System.IO.Directory.CreateDirectory(dir);
            int prevCapture = Time.captureFramerate;
            Time.captureFramerate = fps;
            var hidden = new List<Canvas>();
            if (hideHud)
                foreach (Canvas c in FindObjectsByType<Canvas>(FindObjectsInactive.Exclude))
                    if (c.enabled && c.isRootCanvas && c.renderMode != RenderMode.WorldSpace) { c.enabled = false; hidden.Add(c); }
            var wait = new WaitForEndOfFrame();
            for (int k = 0; k < frames; k++)
            {
                RecordStatus = $"{k}/{frames}";
                yield return wait;
                Texture2D shot = ScreenCapture.CaptureScreenshotAsTexture();
                System.IO.File.WriteAllBytes($"{dir}/f_{k:000}.jpg", shot.EncodeToJPG(92));
                Destroy(shot);
            }
            foreach (Canvas c in hidden) if (c != null) c.enabled = true;
            Time.captureFramerate = prevCapture;
            RecordStatus = "done " + frames;
        }

        void Update()
        {
            for (int i = _scheduled.Count - 1; i >= 0; i--)
            {
                if (Time.time < _scheduled[i].at) continue;
                System.Action a = _scheduled[i].action;
                _scheduled.RemoveAt(i);
                a();
            }
            if (Time.time > _until) return;
            Survivor s = Survivor.Local;
            if (!string.IsNullOrEmpty(_who))
                foreach (Survivor o in Survivor.All)
                    if (o.displayName == _who) s = o;
            if (s == null || s.Motor == null) return;
            SurvivorMotor m = s.Motor;
            ParkourKind k = m.ParkourKind;
            float p = m.ParkourProgress;
            if (k != _lastKind) _shotIndex = 0;
            bool changed = k != _lastKind || m.IsGrounded != _lastGrounded;
            _lastKind = k;
            _lastGrounded = m.IsGrounded;
            if (k != ParkourKind.None || changed || Time.time >= _nextIdle || _everyFrame)
            {
                _nextIdle = Time.time + 0.1f;
                _log.Append($"t={Time.time - _start:F2} pos={s.transform.position:F2} pk={k}:{p:F2} g={(m.IsGrounded ? 1 : 0)} h={m.Controller.height:F2} v={m.PlanarVelocity.magnitude:F1} fail={m.ParkourFail} jh={(m.JumpHeld ? 1 : 0)}\n");
            }
            if (k != ParkourKind.None && !string.IsNullOrEmpty(_shotPrefix) && _shotAt != null && _shotIndex < _shotAt.Length && p >= _shotAt[_shotIndex])
            {
                string path = $"{_shotPrefix}_{_shots}_{k}_{p:F2}.png";
                RenderShot(path);
                _log.Append($"  shot {path}\n");
                _shotIndex++;
                _shots++;
            }
        }
    }
}
#endif
