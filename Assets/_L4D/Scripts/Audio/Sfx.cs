using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace L4D
{
    // 전역 효과음 재생기: AudioSource 풀 + 사운드별 동시 재생 제한/쿨다운 + 우선순위 보이스 스틸.
    //  - 3D 소리는 리스너와의 사이가 벽에 막히면 로우패스로 먹먹해진다 (차폐)
    //  - SetMuffle(다운)/Stun(탱크 펀치 등)으로 월드 소리 전체를 먹먹하게 한다
    //  - local = 플레이어 자신의 소리: 공간감을 줄이고 차폐하지 않는다
    // FX 처럼 첫 사용 시 자동 생성된다. 반환값(핸들)은 Stop/IsPlaying 에 쓴다 (0 = 재생 안 됨).
    public class Sfx : MonoBehaviour
    {
        const int VoiceCount = 48;
        const float OpenCutoff = 22000f;
        const float OccludedCutoff = 1400f;
        const float MuffledCutoff = 550f;
        const float OccludedVolume = 0.55f;
        const float MuffledVolume = 0.55f;
        const float LocalSpatial = 0.3f;
        const float OcclusionInterval = 0.1f;

        static Sfx _instance;
        static SoundBank _bank;
        static Transform _listener;
        static bool _quitting;

        class Voice
        {
            public AudioSource source;
            public AudioLowPassFilter filter;
            public SoundDef def;
            public Transform follow;
            public bool hadFollow;
            public Vector3 offset;
            public int id;
            public float volume;   // 차폐/먹먹함 적용 전
            public float startTime, endTime;
            public float fade;     // >0: 초당 이만큼 볼륨을 줄여 정지
            public float occlusion, occlusionTarget, nextOcclusion;
            public GameSettings.Bus bus; // 설정의 볼륨 배율 (효과음 / 환경음)
            public bool loop, local, ui;
            public bool Busy => def != null;
        }

        class DefState
        {
            public float lastPlay = -999f;
            public int lastIndex = -1;
            public AnimationCurve rolloff;
        }

        readonly Voice[] _voices = new Voice[VoiceCount];
        readonly Dictionary<SoundDef, DefState> _states = new Dictionary<SoundDef, DefState>();
        int _nextId = 1;
        float _muffleTarget, _muffle, _stunUntil, _stunLength = 1f;
#if UNITY_EDITOR || DEBUG
        // 디버그: 최근 재생 기록 (DevTools.AudioLog)
        readonly string[] _recent = new string[48];
        int _recentCount;
#endif

        static Sfx I
        {
            get
            {
                if (_instance == null && !_quitting && Application.isPlaying)
                {
                    var go = new GameObject("[Sfx]");
                    _instance = go.AddComponent<Sfx>();
                    _instance.Init();
                }
                return _instance;
            }
        }

        // 항상 non-null (데이터베이스가 없으면 빈 뱅크 → 모든 재생이 무시된다)
        public static SoundBank Bank
        {
            get
            {
                if (_bank == null)
                {
                    GameDatabase db = GameDatabase.I;
                    _bank = db != null && db.sounds != null ? db.sounds : ScriptableObject.CreateInstance<SoundBank>();
                }
                return _bank;
            }
        }

        public static Transform Listener
        {
            get
            {
                if (_listener == null)
                {
                    var l = FindAnyObjectByType<AudioListener>();
                    if (l != null) _listener = l.transform;
                }
                return _listener;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            _instance = null;
            _bank = null;
            _listener = null;
            _quitting = false;
        }

        void Init()
        {
            for (int i = 0; i < VoiceCount; i++)
            {
                var go = new GameObject("Voice" + i);
                go.transform.SetParent(transform, false);
                var src = go.AddComponent<AudioSource>();
                src.playOnAwake = false;
                src.dopplerLevel = 0f;
                src.rolloffMode = AudioRolloffMode.Custom;
                var lp = go.AddComponent<AudioLowPassFilter>();
                lp.cutoffFrequency = OpenCutoff;
                lp.lowpassResonanceQ = 1f;
                lp.enabled = false;
                _voices[i] = new Voice { source = src, filter = lp };
            }
        }

        void OnApplicationQuit() => _quitting = true;

        void OnDestroy()
        {
            if (_instance == this) _instance = null;
        }

        // ---------------- public API ----------------

        public static int Play(SoundDef def, Vector3 position, float volume = 1f, float pitch = 1f, bool local = false, float delay = 0f)
        {
            Sfx s = I;
            return s == null ? 0 : s.Begin(def, position, null, Vector3.zero, volume, pitch, delay, false, local, false, false);
        }

        // 움직이는 대상을 따라가는 소리 (좀비 목소리 등). offset 은 월드 기준
        public static int PlayAttached(SoundDef def, Transform follow, Vector3 offset = default, float volume = 1f, float pitch = 1f,
                                       float delay = 0f, bool local = false)
        {
            Sfx s = I;
            if (s == null || follow == null) return 0;
            return s.Begin(def, follow.position + offset, follow, offset, volume, pitch, delay, false, local, false, false);
        }

        // 2D (UI)
        public static int Play2D(SoundDef def, float volume = 1f, float pitch = 1f)
        {
            Sfx s = I;
            return s == null ? 0 : s.Begin(def, Vector3.zero, null, Vector3.zero, volume, pitch, 0f, false, true, true, false);
        }

        // 반복음. Stop 으로 끈다. follow 가 파괴되면 자동 정지. bus = 환경음이면 설정의 환경음 볼륨을 따른다 (AmbientSound)
        public static int Loop(SoundDef def, Transform follow, float volume = 1f, bool local = false, bool randomStart = true,
                               GameSettings.Bus bus = GameSettings.Bus.Sfx)
        {
            Sfx s = I;
            if (s == null || follow == null) return 0;
            int id = s.Begin(def, follow.position, follow, Vector3.zero, volume, 1f, 0f, true, local, false, randomStart);
            Voice v = s.Find(id);
            if (v != null && v.bus != bus)
            {
                v.bus = bus;
                s.Apply(v);
            }
            return id;
        }

        public static void Stop(int handle, float fadeTime = 0.15f)
        {
            Sfx s = _instance; // 정지는 인스턴스를 새로 만들지 않는다 (씬 종료 중 호출 대비)
            if (s == null || handle == 0) return;
            Voice v = s.Find(handle);
            if (v == null) return;
            if (fadeTime <= 0f) Release(v);
            else v.fade = Mathf.Max(0.001f, v.volume / fadeTime);
        }

        public static bool IsPlaying(int handle)
        {
            Sfx s = _instance;
            return s != null && handle != 0 && s.Find(handle) != null;
        }

        // 월드 소리 전체를 먹먹하게 (0~1, MusicDirector 가 다운/사망 시 설정)
        public static void SetMuffle(float amount)
        {
            if (_instance == null && amount <= 0f) return;
            Sfx s = I;
            if (s != null) s._muffleTarget = Mathf.Clamp01(amount);
        }

        // 순간 먹먹함 (탱크 펀치/폭발). 서서히 돌아온다
        public static void Stun(float seconds)
        {
            Sfx s = I;
            if (s == null) return;
            s._stunLength = Mathf.Max(0.1f, seconds);
            s._stunUntil = Time.unscaledTime + seconds;
        }

        public static int ActiveVoices
        {
            get
            {
                Sfx s = _instance;
                if (s == null) return 0;
                int n = 0;
                foreach (Voice v in s._voices)
                    if (v.Busy) n++;
                return n;
            }
        }

        public static float CurrentMuffle => _instance != null ? _instance._muffle : 0f;

        // 디버그: 재생 중인 보이스 목록
        public static string Report()
        {
            Sfx s = _instance;
            if (s == null) return "sfx not created";
            var sb = new StringBuilder();
            Transform l = Listener;
            int n = 0;
            foreach (Voice v in s._voices)
            {
                if (!v.Busy) continue;
                n++;
                float d = l != null ? Vector3.Distance(l.position, v.source.transform.position) : -1f;
                sb.Append($"{v.def.id}{(v.loop ? "(loop)" : "")} d={d:F0} vol={v.source.volume:F2} lp={(v.filter.enabled ? v.filter.cutoffFrequency : OpenCutoff):F0} | ");
            }
            return $"voices={n}/{VoiceCount} muffle={s._muffle:F2} :: {sb}";
        }

        // ---------------- internals ----------------

        int Begin(SoundDef def, Vector3 position, Transform follow, Vector3 offset, float volume, float pitch, float delay,
                  bool loop, bool local, bool ui, bool randomStart)
        {
            if (def == null || !def.IsValid || volume <= 0f) return 0;
            DefState st = State(def);
            float now = Time.unscaledTime;
            if (!loop && def.cooldown > 0f && now - st.lastPlay < def.cooldown) return 0;

            bool spatial = !ui && def.spatialBlend > 0.01f;
            Transform listener = Listener;
            // 들리지 않을 만큼 먼 (또는 페이드 인 거리 안의) 1회성 소리는 보이스를 쓰지 않는다
            if (spatial && !local && !loop && listener != null)
            {
                float sq = (position - listener.position).sqrMagnitude;
                if (sq > def.maxDistance * def.maxDistance) return 0;
                if (def.fadeInTo > def.fadeInFrom && sq < def.fadeInFrom * def.fadeInFrom) return 0;
            }

            Voice v = Allocate(def, now);
            if (v == null) return 0;

            AudioClip clip = Pick(def, st);
            if (clip == null) return 0;
            st.lastPlay = now;
            if (st.rolloff == null) st.rolloff = BuildRolloff(def);

            AudioSource src = v.source;
            src.Stop();
            src.clip = clip;
            src.loop = loop;
            src.pitch = Random.Range(def.pitch.x, def.pitch.y) * pitch;
            src.priority = def.priority;
            src.spatialBlend = ui ? 0f : def.spatialBlend * (local ? LocalSpatial : 1f);
            src.minDistance = def.minDistance;
            src.maxDistance = def.maxDistance;
            src.SetCustomCurve(AudioSourceCurveType.CustomRolloff, st.rolloff);
            src.reverbZoneMix = ui ? 0f : 1f;
            src.transform.position = position;

            v.def = def;
            v.follow = follow;
            v.hadFollow = follow != null;
            v.offset = offset;
            v.id = _nextId++;
            v.volume = def.volume * volume;
            v.bus = GameSettings.Bus.Sfx;
            v.loop = loop;
            v.local = local;
            v.ui = ui;
            v.fade = 0f;
            v.startTime = now;
            v.endTime = loop ? float.MaxValue : now + delay + clip.length / Mathf.Max(0.05f, Mathf.Abs(src.pitch)) + 0.05f;
            v.occlusion = v.occlusionTarget = spatial && !local && listener != null && Occluded(listener.position, position, follow) ? 1f : 0f;
            v.nextOcclusion = now + OcclusionInterval;
            Apply(v);

            if (delay > 0f) src.PlayDelayed(delay);
            else src.Play();
            if (loop && randomStart) src.time = Random.value * clip.length * 0.95f;
#if UNITY_EDITOR || DEBUG
            _recent[_recentCount++ % _recent.Length] = $"{Time.time:F2}:{def.id}{(delay > 0f ? $"+{delay:F2}" : "")}";
#endif
            return v.id;
        }

#if UNITY_EDITOR || DEBUG
        // 최근 재생 기록을 오래된 순으로 반환하고 비운다
        public static string DrainLog()
        {
            Sfx s = _instance;
            if (s == null) return "";
            var sb = new StringBuilder();
            int n = Mathf.Min(s._recentCount, s._recent.Length);
            for (int i = s._recentCount - n; i < s._recentCount; i++) sb.Append(s._recent[i % s._recent.Length]).Append(' ');
            s._recentCount = 0;
            return sb.ToString();
        }
#endif

        DefState State(SoundDef def)
        {
            if (!_states.TryGetValue(def, out DefState st))
            {
                st = new DefState();
                _states[def] = st;
            }
            return st;
        }

        static bool IsFree(Voice v, float now) => !v.Busy || (!v.loop && now >= v.endTime);

        Voice Allocate(SoundDef def, float now)
        {
            Voice free = null, oldestSame = null;
            int same = 0;
            foreach (Voice v in _voices)
            {
                if (IsFree(v, now))
                {
                    if (free == null) free = v;
                    continue;
                }
                if (v.def != def) continue;
                same++;
                if (!v.loop && (oldestSame == null || v.startTime < oldestSame.startTime)) oldestSame = v;
            }

            // 같은 사운드 동시 재생 제한
            if (same >= Mathf.Max(1, def.maxVoices))
            {
                if (!def.stealOldest || oldestSame == null) return null;
                Release(oldestSame);
                return oldestSame;
            }
            if (free != null)
            {
                if (free.Busy) Release(free);
                return free;
            }

            // 보이스가 모자라면 덜 중요한(priority 가 큰) 오래된 1회성 소리를 끊는다
            Voice victim = null;
            foreach (Voice v in _voices)
            {
                if (v.loop || v.def.priority < def.priority) continue;
                if (victim == null || v.def.priority > victim.def.priority ||
                    (v.def.priority == victim.def.priority && v.startTime < victim.startTime))
                    victim = v;
            }
            if (victim == null) return null;
            Release(victim);
            return victim;
        }

        Voice Find(int handle)
        {
            float now = Time.unscaledTime;
            foreach (Voice v in _voices)
                if (v.id == handle && v.Busy && !IsFree(v, now)) return v;
            return null;
        }

        // 직전과 다른 변형을 고른다
        static AudioClip Pick(SoundDef def, DefState st)
        {
            int n = def.clips.Length;
            int i;
            if (n == 1 || st.lastIndex < 0) i = Random.Range(0, n);
            else
            {
                i = Random.Range(0, n - 1);
                if (i >= st.lastIndex) i++;
            }
            st.lastIndex = i;
            return def.clips[i];
        }

        static void Release(Voice v)
        {
            v.source.Stop();
            v.source.clip = null;
            v.def = null;
            v.follow = null;
            v.hadFollow = false;
            v.id = 0;
        }

        // 거리 d 에서의 감쇠 배율 (SoundDef.volume 곱 포함, 최대 거리 밖 = 0 — DevTools 측정용)
        public static float DistanceGain(SoundDef def, float distance)
        {
            if (def == null || distance > def.maxDistance) return 0f;
            return def.volume * RolloffAt(def, distance);
        }

        // 총성: 가까운 층(fire) + 먼 층(fireFar — 음속만큼 늦게, 최대 2초). local = 내가 쏜 총 (먼 층 없음)
        public const float SpeedOfSound = 343f;

        public static void PlayGunshot(WeaponSounds s, Vector3 position, bool local = false)
        {
            if (s == null) return;
            Play(s.fire, position, 1f, 1f, local);
            if (local || s.fireFar == null || !s.fireFar.IsValid) return;
            Transform listener = Listener;
            if (listener == null) return;
            float dist = Vector3.Distance(listener.position, position);
            if (dist < s.fireFar.fadeInFrom || dist > s.fireFar.maxDistance) return;
            Play(s.fireFar, position, 1f, 1f, false, Mathf.Min(dist / SpeedOfSound, 2f));
        }

        // 거리 곡선 값 (0~1): 역거리 (minDistance 까지 1, 지수 falloff) × maxDistance 의 fadeOutFrom 부터 0 으로 페이드
        // × (있으면) fadeInFrom → fadeInTo 페이드 인
        public static float RolloffAt(SoundDef def, float d)
        {
            float max = Mathf.Max(0.01f, def.maxDistance);
            float inv = d <= def.minDistance ? 1f : Mathf.Pow(def.minDistance / d, def.falloff > 0f ? def.falloff : 0.85f);
            float fadeFrom = def.fadeOutFrom > 0f ? def.fadeOutFrom : 0.5f;
            float fade = 1f - Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(fadeFrom, 1f, d / max));
            float fadeIn = def.fadeInTo > def.fadeInFrom ? Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(def.fadeInFrom, def.fadeInTo, d)) : 1f;
            return Mathf.Clamp01(inv * fade * fadeIn);
        }

        // Custom 롤오프 곡선 (x = 거리 / maxDistance): RolloffAt 을 표본으로 — minDistance 부터 로그 간격 + 페이드 인 구간은 촘촘히
        static AnimationCurve BuildRolloff(SoundDef def)
        {
            float max = Mathf.Max(0.01f, def.maxDistance);
            float r = Mathf.Clamp(def.minDistance / Mathf.Max(def.minDistance + 0.01f, max), 0.002f, 0.9f);
            var xs = new List<float> { 0f, r, 1f };
            const int steps = 16;
            for (int i = 1; i < steps; i++) xs.Add(r * Mathf.Pow(1f / r, i / (float)steps)); // r → 1 로그 간격
            if (def.fadeInTo > def.fadeInFrom)
                for (int i = 0; i <= 8; i++) xs.Add(Mathf.Lerp(def.fadeInFrom, def.fadeInTo, i / 8f) / max);
            xs.Sort();
            var keys = new List<Keyframe>();
            foreach (float x in xs)
            {
                float cx = Mathf.Clamp01(x);
                if (keys.Count > 0 && cx - keys[keys.Count - 1].time < 1e-4f) continue;
                keys.Add(new Keyframe(cx, RolloffAt(def, cx * max)));
            }
            // 기울기 = 이웃 구간 기울기의 평균 (넘치지 않게)
            for (int i = 0; i < keys.Count; i++)
            {
                float sl = i > 0 ? (keys[i].value - keys[i - 1].value) / (keys[i].time - keys[i - 1].time) : 0f;
                float sr = i < keys.Count - 1 ? (keys[i + 1].value - keys[i].value) / (keys[i + 1].time - keys[i].time) : 0f;
                float t = i == 0 ? sr : i == keys.Count - 1 ? sl : (sl * sr <= 0f ? 0f : (sl + sr) * 0.5f);
                Keyframe k = keys[i];
                k.inTangent = t;
                k.outTangent = t;
                keys[i] = k;
            }
            return new AnimationCurve(keys.ToArray());
        }

        static readonly RaycastHit[] OcclusionHits = new RaycastHit[8];

        // ignore: 소리를 내는 오브젝트 자신 (차량/문/셔터처럼 소리 위치가 자기 콜라이더 안에 있는 경우)
        static bool Occluded(Vector3 listener, Vector3 source, Transform ignore)
        {
            Vector3 d = source - listener;
            float dist = d.magnitude;
            if (dist < 1f) return false;
            // 착탄처럼 벽 표면에 붙은 소리는 막힌 걸로 보지 않게 끝을 줄인다
            int n = Physics.RaycastNonAlloc(listener, d / dist, OcclusionHits, dist - 0.3f, Layers.EnvironmentMask, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < n; i++)
                if (ignore == null || !OcclusionHits[i].transform.IsChildOf(ignore)) return true;
            return false;
        }

        void LateUpdate()
        {
            float now = Time.unscaledTime;
            float dt = Time.unscaledDeltaTime;
            float stun = _stunUntil > now ? Mathf.Sqrt((_stunUntil - now) / _stunLength) : 0f;
            float target = Mathf.Max(_muffleTarget, stun);
            _muffle = Mathf.MoveTowards(_muffle, target, dt * (target > _muffle ? 10f : 1.5f));

            Transform listener = Listener;
            foreach (Voice v in _voices)
            {
                if (!v.Busy) continue;
                if (!v.loop && now >= v.endTime)
                {
                    Release(v);
                    continue;
                }
                if (v.follow != null) v.source.transform.position = v.follow.position + v.offset;
                else if (v.hadFollow && v.loop)
                {
                    Release(v);
                    continue;
                }
                if (v.fade > 0f)
                {
                    v.volume -= v.fade * dt;
                    if (v.volume <= 0f)
                    {
                        Release(v);
                        continue;
                    }
                }
                if (!v.ui && !v.local && listener != null && now >= v.nextOcclusion)
                {
                    v.nextOcclusion = now + OcclusionInterval;
                    v.occlusionTarget = Occluded(listener.position, v.source.transform.position, v.follow) ? 1f : 0f;
                }
                v.occlusion = Mathf.MoveTowards(v.occlusion, v.occlusionTarget, dt * 6f);
                Apply(v);
            }
        }

        void Apply(Voice v)
        {
            float muffle = v.ui ? 0f : _muffle;
            // 주파수는 지수적으로 들리므로 로그 스케일로 보간
            float cutoff = OpenCutoff * Mathf.Pow(OccludedCutoff / OpenCutoff, v.occlusion);
            cutoff = Mathf.Min(cutoff, OpenCutoff * Mathf.Pow(MuffledCutoff / OpenCutoff, muffle));
            bool filtered = cutoff < 20000f;
            if (v.filter.enabled != filtered) v.filter.enabled = filtered;
            if (filtered) v.filter.cutoffFrequency = cutoff;
            v.source.volume = v.volume * Mathf.Lerp(1f, OccludedVolume, v.occlusion) * Mathf.Lerp(1f, MuffledVolume, muffle) * GameSettings.BusVolume(v.bus);
        }
    }
}
