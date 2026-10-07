using UnityEngine;

namespace L4D
{
    // 적응형 음악 + 앰비언스 (2D). 레이어 루프를 동시에 돌리면서 볼륨만 크로스페이드한다.
    //   평소: 잔잔한 패드 ↔ 전투 레이어 (쫓아오는 좀비 수, 특수 감염자, 긴장도, 패닉 이벤트)
    //   탱크 생존 중: 탱크 테마 / 플레이어 다운: 다운 테마 + 월드 먹먹함 / 흑백: 심장박동
    // 스팅어(1회성 음악 신호)는 호드·패닉·특수 감염자 등장·승리/전멸 때 재생한다.
    public class MusicDirector : MonoBehaviour
    {
        public static MusicDirector I { get; private set; }

        [Range(0f, 1f)] public float musicVolume = 0.5f;
        [Range(0f, 1f)] public float ambienceVolume = 0.45f;
        [Range(0f, 1f)] public float stingerVolume = 0.7f;
        [Tooltip("전투 레이어가 올라가는 속도 / 내려가는 속도 (초당)")]
        public float combatAttack = 1.2f;
        public float combatRelease = 0.12f;
        [Tooltip("이 거리 안에서 쫓아오는 좀비를 센다")]
        public float threatRadius = 28f;
        [Tooltip("스팅어 최소 간격 (초)")]
        public float stingerGap = 2.5f;

        class Layer
        {
            public AudioSource source;
            public float target, current;
            public bool restartOnFadeIn;
        }

        SoundBank _bank;
        Layer _ambience, _calm, _combat, _tank, _incap, _heartbeat;
        AudioSource _stinger;
        float _combatLevel, _threat, _nextThreatScan, _nextStingerOk;
        bool _endPlayed, _wasTank;

        public float CombatLevel => _combatLevel;

        void Awake()
        {
            I = this;
            _bank = Sfx.Bank;
            _ambience = MakeLayer("Ambience", _bank.ambience, false);
            _calm = MakeLayer("Calm", _bank.musicCalm, false);
            _combat = MakeLayer("Combat", _bank.musicCombat, true);
            _tank = MakeLayer("Tank", _bank.musicTank, true);
            _incap = MakeLayer("Incap", _bank.musicIncap, true);
            _heartbeat = MakeLayer("Heartbeat", _bank.heartbeat, true);
            _stinger = MakeSource("Stinger");
        }

        void OnDestroy()
        {
            if (I == this) I = null;
        }

        AudioSource MakeSource(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            var src = go.AddComponent<AudioSource>();
            src.playOnAwake = false;
            src.spatialBlend = 0f;
            src.bypassReverbZones = true;
            src.reverbZoneMix = 0f;
            src.priority = 0;
            return src;
        }

        Layer MakeLayer(string name, AudioClip clip, bool restart)
        {
            var layer = new Layer { source = MakeSource(name), restartOnFadeIn = restart };
            layer.source.loop = true;
            layer.source.volume = 0f;
            layer.source.clip = clip;
            if (clip != null) layer.source.Play();
            return layer;
        }

        // ---------------- stingers ----------------

        public static void Stinger(AudioClip clip, float volume = 1f, bool force = false)
        {
            MusicDirector m = I;
            if (m == null || clip == null) return;
            float now = Time.unscaledTime;
            if (!force && now < m._nextStingerOk) return;
            m._nextStingerOk = now + m.stingerGap;
            m._stinger.PlayOneShot(clip, volume * m.stingerVolume * GameSettings.Music);
            m._lastStinger = clip.name;
            m._stingerEnd = now + clip.length;
        }

        // 특수 감염자 등장 신호 (SpecialInfected.Start)
        public static void SpecialSpawned(SpecialType type)
        {
            MusicDirector m = I;
            if (m == null) return;
            SoundBank b = m._bank;
            switch (type)
            {
                case SpecialType.Hunter: Stinger(b.stingerHunter); break;
                case SpecialType.Boomer: Stinger(b.stingerBoomer); break;
                case SpecialType.Smoker: Stinger(b.stingerSmoker); break;
                case SpecialType.Tank: Stinger(b.stingerTank, 1f, true); break;
            }
        }

        // ---------------- mix ----------------

        void Update()
        {
            float dt = Time.unscaledDeltaTime;
            Survivor player = Survivor.Local;
            SurvivorHealth h = player != null ? player.SurvivorHealth : null;
            AIDirector director = AIDirector.I;
            GameFlow flow = GameFlow.I;

            bool over = flow != null && flow.IsGameOver;
            bool dead = h != null && h.IsDead;
            bool incap = h != null && h.IsIncapacitated;
            bool tank = director != null && director.TankAlive;

            if (over && !_endPlayed)
            {
                _endPlayed = true;
                Stinger(flow.Victory ? _bank.stingerVictory : _bank.stingerDefeat, 1f, true);
            }

            UpdateThreat(player, director);
            float targetCombat = over ? 0f : _threat;
            _combatLevel = Mathf.MoveTowards(_combatLevel, targetCombat, dt * (targetCombat > _combatLevel ? combatAttack : combatRelease));

            float calm = 0f, combat = 0f, tankLayer = 0f, incapLayer = 0f, ambience = 1f;
            if (over) ambience = 0.4f;
            else if (incap || dead)
            {
                incapLayer = dead ? 0.5f : 1f;
                ambience = 0.35f;
            }
            else if (tank)
            {
                tankLayer = 1f;
                ambience = 0.5f;
            }
            else
            {
                combat = _combatLevel;
                bool idle = director == null || director.CurrentTempo == AIDirector.Tempo.Inactive;
                calm = (idle ? 0.55f : 0.8f) * (1f - _combatLevel);
                ambience = Mathf.Lerp(1f, 0.6f, _combatLevel);
            }
            // 탱크가 쓰러지면 전투 레이어로 바로 넘어가지 않도록 잠깐 긴장 유지
            if (_wasTank && !tank) _combatLevel = Mathf.Max(_combatLevel, 0.6f);
            _wasTank = tank;

            float heartbeat = 0f;
            if (h != null && !dead && !over)
                heartbeat = incap ? 0.7f : h.IsBlackAndWhite ? 1f : h.Total < 20f ? 0.45f : 0f;

            Sfx.SetMuffle(over ? 0f : incap ? 0.6f : dead ? 0.35f : 0f);

            // 설정 배율은 페이드와 별개로 출력에 바로 곱한다 (슬라이더가 즉시 반영되게): 앰비언스 = 환경음, 나머지(심장박동 포함) = 음악
            float amb = GameSettings.Ambience, music = GameSettings.Music;
            Blend(_ambience, ambience * ambienceVolume, dt, 0.4f, amb);
            Blend(_calm, calm * musicVolume * 0.8f, dt, 0.25f, music);
            Blend(_combat, combat * musicVolume, dt, 0.8f, music);
            Blend(_tank, tankLayer * musicVolume, dt, 0.6f, music);
            Blend(_incap, incapLayer * musicVolume, dt, 0.5f, music);
            Blend(_heartbeat, heartbeat * 0.8f, dt, 0.8f, music);
        }

        static void Blend(Layer layer, float target, float dt, float speed, float bus)
        {
            if (layer.source.clip == null) return;
            // 조용히 있다가 다시 켜지는 레이어는 첫 박부터
            if (layer.restartOnFadeIn && layer.current < 0.005f && target > 0.005f) layer.source.time = 0f;
            layer.target = target;
            layer.current = Mathf.MoveTowards(layer.current, target, dt * speed);
            layer.source.volume = layer.current * bus;
        }

        // 위협도: 플레이어 주변에서 쫓아오는 좀비 수 + 살아있는 특수 감염자 + 디렉터 긴장도/패닉
        void UpdateThreat(Survivor player, AIDirector director)
        {
            if (Time.unscaledTime < _nextThreatScan) return;
            _nextThreatScan = Time.unscaledTime + 0.25f;
            if (player == null)
            {
                _threat = 0f;
                return;
            }
            Vector3 p = player.Position;
            float r2 = threatRadius * threatRadius;
            int chasing = 0;
            foreach (CommonInfected z in CommonInfected.All)
                if (!z.IsCalm && !z.IsDead && (z.transform.position - p).sqrMagnitude < r2) chasing++;
            int specials = 0;
            foreach (SpecialInfected s in SpecialInfected.All)
                if (!s.IsDead && (s.transform.position - p).sqrMagnitude < r2 * 1.5f) specials++;

            float threat = chasing / 9f + specials * 0.4f;
            if (director != null)
            {
                threat = Mathf.Max(threat, director.IntensityOf(player) * 0.9f);
                if (director.PanicActive) threat = Mathf.Max(threat, 0.85f);
            }
            _threat = Mathf.Clamp01(threat);
        }

        public string Report() =>
            $"combat={_combatLevel:F2} threat={_threat:F2} amb={_ambience.current:F2} calm={_calm.current:F2} combatL={_combat.current:F2} " +
            $"tank={_tank.current:F2} incap={_incap.current:F2} heart={_heartbeat.current:F2} stinger={(Time.unscaledTime < _stingerEnd ? _lastStinger : "-")} " +
            $"out[amb={_ambience.source.volume:F2} calm={_calm.source.volume:F2}]";

        string _lastStinger = "-";
        float _stingerEnd;
    }
}
