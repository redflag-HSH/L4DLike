using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // PVP 배틀로얄 HUD (각 피어 로컬, HUD 캔버스 아래 — ESC 메뉴와 함께 숨는다):
    //   오른쪽 위 미니맵(위에서 본 지형 + 지금 원(흰 점선) + 다음 원(하늘색) + 내 위치·방향) · 그 아래 생존/처치 · 처치 피드
    //   위 가운데 자기장 타이머(휴전/축소까지/축소 중/마지막 원) · 원 밖이면 파란 화면 + 안전 구역 방향·거리
    //   결과·탈락 문구는 SurvivorHUD 가 Overlay() 로 묻는다. 복제된 BattleRoyale 상태만 읽어 모든 피어에서 같다
    [DefaultExecutionOrder(206)]
    public class BattleRoyaleHUD : MonoBehaviour
    {
        const float MapPx = 240f;
        const int RingDots = 72;
        static readonly Color ZoneBlue = new Color(0.35f, 0.65f, 1f);

        RectTransform _root, _map;
        RawImage _mapImage;
        readonly Image[] _ring = new Image[RingDots], _next = new Image[RingDots];
        RectTransform _me;
        Text _alive, _timer, _timerSub, _warning;
        KillFeedView _feed;
        Image _outside;
        float _outsideAlpha;
        bool _built;

        void OnDestroy() => _feed?.Dispose();

        void LateUpdate()
        {
            BattleRoyale br = BattleRoyale.I;
            HUD hud = HUD.I;
            if (br == null || hud == null || hud.Root == null) return;
            if (!_built) Build(hud, br);

            Survivor me = Viewed(out bool dead);
            bool over = GameFlow.I != null && GameFlow.I.IsGameOver;
            UpdateMap(br, me);
            UpdateTimer(br, over);
            UpdateAlive(br);
            UpdateOutside(br, me, dead || over);
            _feed.Update();
        }

        // 미니맵·경고 기준: 내 생존자, 죽었으면 관전 중인 생존자
        static Survivor Viewed(out bool dead)
        {
            Survivor me = Survivor.Local;
            dead = me != null && !me.IsAlive;
            if (dead)
            {
                var pc = me.GetComponent<PlayerController>();
                if (pc != null && pc.Spectating != null) return pc.Spectating;
            }
            return me;
        }

        // ---------------- Build ----------------

        void Build(HUD hud, BattleRoyale br)
        {
            _built = true;
            _root = hud.Root;

            _outside = hud.Img("ZoneTint", _root, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(ZoneBlue.r, ZoneBlue.g, ZoneBlue.b, 0f));
            _outside.rectTransform.anchorMin = Vector2.zero;
            _outside.rectTransform.anchorMax = Vector2.one;
            _outside.rectTransform.SetAsFirstSibling();
            _outside.raycastTarget = false;

            // 미니맵 (오른쪽 위, 접속 상태 줄 아래)
            _map = hud.Rect("Minimap", _root, new Vector2(1f, 1f), new Vector2(-24f, -50f), new Vector2(MapPx, MapPx));
            _map.pivot = new Vector2(1f, 1f);
            _map.gameObject.AddComponent<RectMask2D>();
            hud.Img("Frame", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(MapPx, MapPx), new Color(0f, 0f, 0f, 0.6f));
            var imgGo = new GameObject("Map", typeof(RectTransform), typeof(RawImage));
            imgGo.transform.SetParent(_map, false);
            _mapImage = imgGo.GetComponent<RawImage>();
            _mapImage.rectTransform.sizeDelta = new Vector2(MapPx - 4f, MapPx - 4f);
            _mapImage.texture = br.minimap;
            _mapImage.color = br.minimap != null ? new Color(1f, 1f, 1f, 0.92f) : new Color(0.15f, 0.18f, 0.14f, 0.9f);
            _mapImage.raycastTarget = false;
            for (int i = 0; i < RingDots; i++)
            {
                _next[i] = hud.Img("NextDot", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(3f, 3f), new Color(ZoneBlue.r, ZoneBlue.g, ZoneBlue.b, 0.95f), HUD.WhiteSprite);
                _ring[i] = hud.Img("ZoneDot", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(3f, 3f), new Color(1f, 1f, 1f, 0.95f), HUD.WhiteSprite);
            }
            Image arrow = hud.Img("Me", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(16f, 18f), new Color(1f, 0.85f, 0.3f), ArrowSprite());
            _me = arrow.rectTransform;

            _alive = hud.Txt("Alive", _root, new Vector2(1f, 1f), new Vector2(-24f, -50f - MapPx - 6f), new Vector2(MapPx, 30f), 22, TextAnchor.UpperRight, Color.white, HUD.Weight.Bold);
            _alive.rectTransform.pivot = new Vector2(1f, 1f);
            _feed = new KillFeedView(hud, new Vector2(-24f, -50f - MapPx - 40f), 5, true);

            // 자기장 타이머 (위 가운데)
            _timer = hud.Txt("ZoneTimer", _root, new Vector2(0.5f, 1f), new Vector2(0f, -28f), new Vector2(900f, 36f), 28, TextAnchor.UpperCenter, Color.white, HUD.Weight.Bold);
            _timer.rectTransform.pivot = new Vector2(0.5f, 1f);
            _timer.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.75f);
            _timerSub = hud.Txt("ZoneTimerSub", _root, new Vector2(0.5f, 1f), new Vector2(0f, -64f), new Vector2(900f, 26f), 19, TextAnchor.UpperCenter, new Color(1f, 1f, 1f, 0.75f), HUD.Weight.Title);
            _timerSub.rectTransform.pivot = new Vector2(0.5f, 1f);
            _warning = hud.Txt("ZoneWarning", _root, new Vector2(0.5f, 0.5f), new Vector2(0f, 300f), new Vector2(1000f, 40f), 30, TextAnchor.MiddleCenter, new Color(0.6f, 0.82f, 1f), HUD.Weight.Bold);
            _warning.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
        }

        // ---------------- Update ----------------

        Vector2 MapPoint(BattleRoyale br, Vector2 xz)
        {
            float s = (MapPx - 4f) / br.mapSize;
            return new Vector2((xz.x - br.mapMin.x - br.mapSize * 0.5f) * s, (xz.y - br.mapMin.y - br.mapSize * 0.5f) * s);
        }

        void UpdateMap(BattleRoyale br, Survivor me)
        {
            br.CurrentCircle(out Vector2 c, out float r);
            br.NextCircle(out Vector2 nc, out float nr);
            bool showNext = br.Started && !br.InTruce && nr < r - 0.5f;
            float s = (MapPx - 4f) / br.mapSize;
            Vector2 cp = MapPoint(br, c), np = MapPoint(br, nc);
            for (int i = 0; i < RingDots; i++)
            {
                float a = i / (float)RingDots * Mathf.PI * 2f;
                var dir = new Vector2(Mathf.Cos(a), Mathf.Sin(a));
                _ring[i].rectTransform.anchoredPosition = cp + dir * r * s;
                // 다음 원은 점선 (하나 건너)
                bool on = showNext && i % 2 == 0;
                if (_next[i].enabled != on) _next[i].enabled = on;
                if (on) _next[i].rectTransform.anchoredPosition = np + dir * nr * s;
            }
            bool hasMe = me != null;
            if (_me.gameObject.activeSelf != hasMe) _me.gameObject.SetActive(hasMe);
            if (!hasMe) return;
            _me.anchoredPosition = MapPoint(br, new Vector2(me.Position.x, me.Position.z));
            ThirdPersonCamera cam = HUD.I.cam;
            float yaw = cam != null ? cam.Yaw : me.transform.eulerAngles.y;
            _me.localRotation = Quaternion.Euler(0f, 0f, -yaw);
        }

        void UpdateTimer(BattleRoyale br, bool over)
        {
            string main, sub;
            if (over || !br.Started)
            {
                main = sub = "";
            }
            else if (br.InTruce)
            {
                main = $"휴전 {Clock(br.TruceLeft)}";
                sub = "무기와 장비를 챙겨라 · 휴전이 끝나면 서로 공격할 수 있다";
            }
            else if (br.FinalCircle)
            {
                main = "마지막 원";
                sub = $"원 밖 피해 {br.Zone.dps:0}/초";
            }
            else if (br.Shrinking)
            {
                main = $"자기장 축소 중 {Clock(br.ShrinkEndsIn)}";
                sub = $"{br.PhaseIndex}/{br.PhaseCount}단계 · 원 밖 피해 {br.Zone.dps:0}/초 (방탄복 무시)";
            }
            else
            {
                main = $"자기장 축소까지 {Clock(br.ShrinkStartsIn)}";
                sub = $"{br.PhaseIndex}/{br.PhaseCount}단계 · 다음 안전 구역 = 지도의 하늘색 원";
            }
            _timer.text = main;
            _timerSub.text = sub;
            _timer.color = br.Shrinking ? new Color(0.65f, 0.85f, 1f) : Color.white;
        }

        void UpdateAlive(BattleRoyale br)
        {
            Survivor me = Survivor.Local;
            int kills = me != null ? br.Kills(me.Slot) : 0;
            _alive.text = $"생존 {BattleRoyale.AliveCount}명 · 처치 {kills}";
        }

        void UpdateOutside(BattleRoyale br, Survivor me, bool hidden)
        {
            bool outside = !hidden && me != null && me.IsAlive && br.Started && !br.Inside(me.Position);
            float target = outside ? 0.16f + Mathf.Sin(Time.time * 4f) * 0.04f : 0f;
            _outsideAlpha = Mathf.MoveTowards(_outsideAlpha, target, Time.deltaTime * 0.8f);
            _outside.color = new Color(ZoneBlue.r, ZoneBlue.g, ZoneBlue.b, _outsideAlpha);

            // 원 안이어도 다음 원 밖이면 미리 알려 준다 (대기·축소 중)
            bool outsideNext = !hidden && !outside && me != null && me.IsAlive && br.Started && !br.InTruce && !br.FinalCircle && !br.InsideNext(me.Position);
            _warning.enabled = outside || outsideNext;
            if (!_warning.enabled) return;
            Vector2 c;
            float r;
            if (outside) br.CurrentCircle(out c, out r);
            else br.NextCircle(out c, out r);
            var p = new Vector2(me.Position.x, me.Position.z);
            Vector2 to = c - p;
            float dist = Mathf.Max(0f, to.magnitude - r);
            ThirdPersonCamera cam = HUD.I.cam;
            float bearing = Mathf.Atan2(to.x, to.y) * Mathf.Rad2Deg - (cam != null ? cam.Yaw : 0f);
            string arrow = Arrow(bearing);
            _warning.text = outside
                ? $"자기장 밖!  안전 구역 {arrow} {dist:0}m  (−{br.Zone.dps:0}/초)"
                : $"다음 안전 구역 밖 · {arrow} {dist:0}m";
            _warning.color = outside ? new Color(0.6f, 0.82f, 1f) : new Color(1f, 1f, 1f, 0.75f);
            _warning.fontSize = outside ? 30 : 22;
        }

        static string Arrow(float bearing)
        {
            string[] a = { "↑", "↗", "→", "↘", "↓", "↙", "←", "↖" };
            int i = Mathf.RoundToInt(Mathf.Repeat(bearing, 360f) / 45f) % 8;
            return a[i];
        }

        static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            return $"{s / 60}:{s % 60:00}";
        }

        // ---------------- SurvivorHUD 의 가운데 큰 글씨 ----------------

        // 결과·제목·탈락 문구. 처리했으면 true (아니면 SurvivorHUD 의 기본 문구)
        public static bool Overlay(Survivor me, out string big, out string sub)
        {
            big = sub = null;
            BattleRoyale br = BattleRoyale.I;
            if (br == null) return false;
            GameFlow flow = GameFlow.I;
            int kills = me != null ? br.Kills(me.Slot) : 0;
            if (flow != null && flow.IsGameOver)
            {
                int sec = Mathf.CeilToInt(flow.RestartIn);
                int winner = br.Winner;
                if (me != null && winner == me.Slot)
                {
                    big = "우승! 최후의 생존자";
                    sub = $"처치 {kills} · {sec}초 후 {(br.FromLobby ? "로비로" : "새 라운드")}";
                }
                else
                {
                    Survivor w = winner >= 0 ? Survivor.BySlot(winner) : null;
                    big = w != null ? $"{BattleRoyale.NameOf(w)} 우승" : "무승부";
                    int place = me != null ? br.Place(me.Slot) : 0;
                    sub = $"{(place > 0 ? $"내 순위 {place}위 · " : "")}처치 {kills} · {sec}초 후 {(br.FromLobby ? "로비로" : "새 라운드")}";
                }
                return true;
            }
            if (Time.timeSinceLevelLoad < 4.5f)
            {
                big = "배틀로얄";
                sub = "최후의 1인이 되어라 · 자기장 안에 머물러라";
                return true;
            }
            if (me != null && !me.IsAlive)
            {
                int place = br.Place(me.Slot);
                big = place > 0 ? $"탈락 · {place}위" : "탈락";
                var pc = me.GetComponent<PlayerController>();
                string watch = pc != null && pc.Spectating != null ? $" · 관전 중: {BattleRoyale.NameOf(pc.Spectating)}" : "";
                sub = $"처치 {kills}{watch}";
                return true;
            }
            return false;
        }

        // ---------------- Sprites ----------------

        static Sprite _arrow;

        // 위를 향한 삼각형 (내 위치·시선)
        static Sprite ArrowSprite()
        {
            if (_arrow != null) return _arrow;
            const int n = 32;
            var tex = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[n * n];
            for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n - 0.5f, v = (y + 0.5f) / n;
                // 아래가 넓고 위가 뾰족한 삼각형, 아래 가운데는 살짝 파임
                float half = (1f - v) * 0.45f;
                bool inside = v > 0.05f && v < 0.98f && Mathf.Abs(u) < half && !(v < 0.3f && Mathf.Abs(u) < (0.3f - v) * 0.8f);
                px[y * n + x] = inside ? Color.white : new Color(1f, 1f, 1f, 0f);
            }
            tex.SetPixels(px);
            tex.Apply();
            _arrow = Sprite.Create(tex, new Rect(0, 0, n, n), new Vector2(0.5f, 0.5f));
            return _arrow;
        }
    }
}
