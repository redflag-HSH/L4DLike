using System;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 달리는 열차의 배경: 열차(레벨·NavMesh)는 제자리에 있고 지면·침목·전신주·나무·터널이 뒤로 흘러간다 (각 피어 로컬 연출).
    // 위치는 서버 시각 × 속도로 정하므로 모든 피어가 같은 풍경·같은 터널을 본다. 게임 규칙(추락·터널 호드)은 TrainHazard(서버)
    public class TrainWorld : MonoBehaviour
    {
        public static TrainWorld I { get; private set; }

        [Tooltip("열차 속도 (m/s)")]
        public float speed = 22f;
        [Tooltip("배경이 한 바퀴 도는 길이 (m) — 지면 무늬 주기의 배수")]
        public float period = 540f;
        [Tooltip("이 z 뒤로 넘어간 배경은 한 바퀴 앞으로 되돌린다 (안개에 가려진 거리)")]
        public float minZ = -170f;
        [Tooltip("자식마다 그대로 되감는다 (지면·침목·전신주·울타리)")]
        public Transform ground;
        [Tooltip("자식마다 되감을 때 선로에서의 거리·크기를 바꾼다 (나무·바위·덤불)")]
        public Transform scenery;

        [Header("Tunnel")]
        [Tooltip("터널 한 벌 (원점 = 입구, +z 로 tunnelLength). 선로를 따라 일정 간격으로 나타난다")]
        public Transform tunnel;
        public float tunnelLength = 420f;
        public float tunnelEvery = 2400f;
        public float firstTunnel = 1000f;
        [Tooltip("열차 길이 (z 0 = 맨 뒤) — 맨 앞이 터널에 들어가는 순간을 잰다")]
        public float trainLength = 200f;
        [Tooltip("터널 안에서 해·주변광·안개 색에 곱하는 값")]
        [Range(0f, 1f)] public float tunnelSun = 0.04f;
        [Range(0f, 1f)] public float tunnelAmbient = 0.4f;
        [Range(0f, 1f)] public float tunnelFog = 0.22f;

        struct Item
        {
            public Transform t;
            public Vector3 pos, scale;
            public bool vary;
            public long wrap;
        }

        Item[] _items;
        double _clock;
        bool _clockSet;
        float _dark;
        Light _sun;
        float _sunIntensity;
        Color _ambSky, _ambEquator, _ambGround, _fog;
        int _loop;

        // 시험용: 선로 위 위치를 이만큼(초) 앞당긴다 — 이 피어에만 (DevTools.Train). 호스트에서 쓰면 터널 호드도 같이 앞당겨진다
        public static double DevSkip;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => DevSkip = 0;

        // 선로를 따라 달린 거리 (m)
        public double Distance => (_clock + DevSkip) * speed;
        public float Darkness => _dark;

        void Awake()
        {
            I = this;
            int n = (ground != null ? ground.childCount : 0) + (scenery != null ? scenery.childCount : 0);
            _items = new Item[n];
            int k = 0;
            if (ground != null)
                foreach (Transform c in ground) _items[k++] = new Item { t = c, pos = c.localPosition, scale = c.localScale, wrap = long.MinValue };
            if (scenery != null)
                foreach (Transform c in scenery) _items[k++] = new Item { t = c, pos = c.localPosition, scale = c.localScale, vary = true, wrap = long.MinValue };
            _sun = RenderSettings.sun;
            if (_sun != null) _sunIntensity = _sun.intensity;
            _ambSky = RenderSettings.ambientSkyColor;
            _ambEquator = RenderSettings.ambientEquatorColor;
            _ambGround = RenderSettings.ambientGroundColor;
            _fog = RenderSettings.fogColor;
        }

        void OnDestroy()
        {
            if (I == this) I = null;
            Sfx.Stop(_loop, 0.3f);
        }

        static double ServerNow()
        {
            NetworkManager m = NetworkManager.Singleton;
            return m != null && m.IsListening ? m.ServerTime.Time : Time.unscaledTimeAsDouble;
        }

        // 서버 시각을 그대로 쓰면 클라이언트의 시각 보정 때마다 배경이 튄다 → 내 시계로 흐르되 서버 시각 쪽으로 천천히 끌어당긴다
        void Tick()
        {
            double now = ServerNow();
            if (!_clockSet || Math.Abs(now - _clock) > 0.5)
            {
                _clock = now;
                _clockSet = true;
                return;
            }
            _clock += Time.unscaledDeltaTime;
            _clock += (now - _clock) * Mathf.Min(1f, Time.unscaledDeltaTime * 0.5f);
        }

        static float Hash(int a, long b)
        {
            unchecked
            {
                uint h = (uint)a * 0x8da6b343u + (uint)b * 0xd8163841u + 0x9e3779b9u;
                h ^= h >> 13; h *= 0x5bd1e995u; h ^= h >> 15; h *= 0x27d4eb2du; h ^= h >> 13;
                return (h & 0xffffff) / 16777216f;
            }
        }

        void Update()
        {
            Tick();
            double d = Distance;
            for (int i = 0; i < _items.Length; i++)
            {
                ref Item it = ref _items[i];
                if (it.t == null) continue;
                double rel = it.pos.z - minZ - d;
                double turns = Math.Floor(rel / period);
                float z = minZ + (float)(rel - turns * period);
                Vector3 p = it.pos;
                if (it.vary)
                {
                    long wrap = (long)turns;
                    if (wrap != it.wrap)
                    {
                        // 한 바퀴 돌 때마다 선로에서의 거리·크기를 바꿔 같은 풍경이 되풀이되지 않게 (피어마다 같은 값)
                        it.wrap = wrap;
                        float s = 0.75f + Hash(i, wrap) * 0.6f;
                        it.t.localScale = it.scale * s;
                        it.t.localRotation = Quaternion.Euler(0f, Hash(i + 977, wrap) * 360f, 0f);
                    }
                    p.x = it.pos.x * (0.8f + Hash(i + 131, it.wrap) * 0.9f);
                }
                p.z = z;
                it.t.localPosition = p;
            }

            if (tunnel != null)
            {
                // 창(minZ ~ minZ + period) 안에 걸친 터널을 찾는다: 터널 k 는 선로 거리 [first + k·every, +length]
                double k = Math.Ceiling((d + minZ - tunnelLength - firstTunnel) / tunnelEvery);
                if (k < 0) k = 0;
                double start = firstTunnel + k * tunnelEvery - d;
                bool show = start < minZ + period;
                if (tunnel.gameObject.activeSelf != show) tunnel.gameObject.SetActive(show);
                if (show) tunnel.localPosition = new Vector3(0f, 0f, (float)start);
            }

            Camera cam = Camera.main;
            if (cam != null)
            {
                float target = InTunnel(cam.transform.position.z) ? 1f : 0f;
                _dark = Mathf.MoveTowards(_dark, target, Time.unscaledDeltaTime / 0.7f);
                float a = Mathf.Lerp(1f, tunnelAmbient, _dark), f = Mathf.Lerp(1f, tunnelFog, _dark);
                if (_sun != null) _sun.intensity = _sunIntensity * Mathf.Lerp(1f, tunnelSun, _dark);
                RenderSettings.ambientSkyColor = _ambSky * a;
                RenderSettings.ambientEquatorColor = _ambEquator * a;
                RenderSettings.ambientGroundColor = _ambGround * a;
                RenderSettings.fogColor = _fog * f;

                // 주행음 (2D 에 가깝게 — 카메라를 따라간다)
                if (_loop == 0 && Sfx.Bank != null && Sfx.Bank.trainLoop != null && Sfx.Bank.trainLoop.IsValid)
                    _loop = Sfx.Loop(Sfx.Bank.trainLoop, cam.transform, 0.9f, true, true, GameSettings.Bus.Ambience);
            }
        }

        // 열차 기준 z 가 지금 터널 안인가
        public bool InTunnel(float z) => TunnelIndexAt(z) >= 0;

        // 열차 기준 z 가 들어 있는 터널 번호 (-1 = 밖)
        public long TunnelIndexAt(float z)
        {
            double s = z + Distance - firstTunnel;
            if (s < 0) return -1;
            double k = Math.Floor(s / tunnelEvery);
            return s - k * tunnelEvery < tunnelLength ? (long)k : -1;
        }

        // 다음 터널 입구까지 남은 거리 (열차 맨 앞 기준, 터널 안이면 0)
        public float DistanceToTunnel()
        {
            double s = trainLength + Distance - firstTunnel;
            if (s < 0) return (float)-s;
            double r = s - Math.Floor(s / tunnelEvery) * tunnelEvery;
            return r < tunnelLength ? 0f : (float)(tunnelEvery - r);
        }
    }
}
