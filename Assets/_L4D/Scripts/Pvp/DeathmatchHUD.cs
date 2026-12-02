using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // PVP 데스매치 HUD (각 피어 로컬, HUD 캔버스 아래):
    //   위 가운데 점수 막대(팀전 = 알파 : 브라보 / 개인전 = 1위·나) + 남은 시간 · 오른쪽 위 점수판(이름·처치/사망) → 미니맵(나 + 우리 팀) → 처치 피드
    //   팀전이면 우리 팀원 머리 위에 팀 색 ▼ + 이름 (벽 너머로도). 가운데 큰 글씨(시작 카운트다운·처치당함/부활·결과)는 SurvivorHUD 가 Overlay() 로 묻는다
    //   팀 라운드전: 점수 막대 = 라운드 승리 수 + 라운드 남은 시간, 그 아래 팀별 생존 표시(● 살아 있음 / ○ 사망)·라운드 번호,
    //   가운데 큰 글씨 = 준비 카운트다운 / 라운드 결과 / 사망하면 관전 안내
    [DefaultExecutionOrder(206)]
    public class DeathmatchHUD : MonoBehaviour
    {
        const float MapPx = 200f;
        const int Rows = Net.MaxSlots;   // 점수판 줄 수 (최대 8명) — 실제 인원만큼 보이고 판 높이·미니맵 자리가 따라간다
        const float RowH = 22f;

        Text _score, _scoreSub;
        Text _boardHeader;
        RectTransform _boardRect;
        Image _boardBg;
        float _boardH = -1f;
        readonly Text[] _board = new Text[Rows];
        RectTransform _map, _me;
        readonly RectTransform[] _mates = new RectTransform[Rows];
        readonly Text[] _markers = new Text[Rows];
        KillFeedView _feed;
        bool _built;

        // 나를 마지막으로 처치한 정보 (처치 피드에서 — 처치당함 화면)
        static PvpFeed.Kill _lastDeath;
        static bool _hasLastDeath;
        static int _lastDeathRound; // 라운드전: 처치당한 라운드 (이번 라운드에 기록이 없는데 죽어 있으면 = 도중에 들어와 쉬는 중)

        void OnEnable() => PvpFeed.Killed += OnKilled;

        void OnDisable() => PvpFeed.Killed -= OnKilled;

        void OnDestroy() => _feed?.Dispose();

        static void OnKilled(PvpFeed.Kill k)
        {
            Survivor me = Survivor.Local;
            if (me == null || k.victim != me.Slot || k.cause == 4) return; // 다운은 죽음이 아님
            _lastDeath = k;
            _hasLastDeath = true;
            _lastDeathRound = Deathmatch.I != null ? Deathmatch.I.Round : 0;
        }

        void LateUpdate()
        {
            Deathmatch dm = Deathmatch.I;
            HUD hud = HUD.I;
            if (dm == null || hud == null || hud.Root == null) return;
            if (!_built) Build(hud, dm);
            bool over = GameFlow.I != null && GameFlow.I.IsGameOver;
            UpdateScore(dm);
            UpdateBoard(dm);
            UpdateMap(dm);
            UpdateMarkers(hud, over);
            _feed.Update();
        }

        void Build(HUD hud, Deathmatch dm)
        {
            _built = true;
            RectTransform root = hud.Root;
            _score = hud.Txt("DMScore", root, new Vector2(0.5f, 1f), new Vector2(0f, -24f), new Vector2(900f, 40f), 32, TextAnchor.UpperCenter, Color.white, HUD.Weight.Bold);
            _score.rectTransform.pivot = new Vector2(0.5f, 1f);
            _score.supportRichText = true;
            _score.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            _scoreSub = hud.Txt("DMScoreSub", root, new Vector2(0.5f, 1f), new Vector2(0f, -66f), new Vector2(900f, 26f), 19, TextAnchor.UpperCenter, new Color(1f, 1f, 1f, 0.78f), HUD.Weight.Title);
            _scoreSub.rectTransform.pivot = new Vector2(0.5f, 1f);

            // 점수판 (오른쪽 위, 접속 상태 줄 아래)
            RectTransform board = hud.Rect("DMBoard", root, new Vector2(1f, 1f), new Vector2(-24f, -50f), new Vector2(MapPx + 60f, 26f + Rows * RowH));
            board.pivot = new Vector2(1f, 1f);
            _boardRect = board;
            _boardBg = hud.Img("Bg", board, new Vector2(0.5f, 0.5f), Vector2.zero, board.sizeDelta, new Color(0f, 0f, 0f, 0.45f));
            _boardHeader = hud.Txt("Header", board, new Vector2(0f, 1f), new Vector2(10f, -3f), new Vector2(MapPx + 40f, 22f), 16, TextAnchor.UpperLeft, new Color(1f, 1f, 1f, 0.6f), HUD.Weight.Title);
            _boardHeader.rectTransform.pivot = new Vector2(0f, 1f);
            for (int i = 0; i < Rows; i++)
            {
                Text t = hud.Txt("Row", board, new Vector2(0f, 1f), new Vector2(10f, -24f - i * RowH), new Vector2(MapPx + 40f, RowH), 18, TextAnchor.UpperLeft, Color.white, HUD.Weight.Title);
                t.rectTransform.pivot = new Vector2(0f, 1f);
                t.supportRichText = true;
                _board[i] = t;
            }

            // 미니맵 (점수판 아래)
            float mapTop = -50f - board.sizeDelta.y - 8f;
            _map = hud.Rect("DMMap", root, new Vector2(1f, 1f), new Vector2(-24f, mapTop), new Vector2(MapPx, MapPx));
            _map.pivot = new Vector2(1f, 1f);
            _map.gameObject.AddComponent<RectMask2D>();
            hud.Img("Frame", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(MapPx, MapPx), new Color(0f, 0f, 0f, 0.6f));
            var imgGo = new GameObject("Map", typeof(RectTransform), typeof(RawImage));
            imgGo.transform.SetParent(_map, false);
            var img = imgGo.GetComponent<RawImage>();
            img.rectTransform.sizeDelta = new Vector2(MapPx - 4f, MapPx - 4f);
            img.texture = dm.minimap;
            img.color = dm.minimap != null ? new Color(1f, 1f, 1f, 0.92f) : new Color(0.15f, 0.16f, 0.17f, 0.9f);
            img.raycastTarget = false;
            for (int i = 0; i < Rows; i++)
            {
                _mates[i] = hud.Img("Mate", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(8f, 8f), GameRules.TeamColors[0], HUD.WhiteSprite).rectTransform;
                _mates[i].gameObject.SetActive(false);
            }
            _me = hud.Img("Me", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(14f, 16f), new Color(1f, 0.85f, 0.3f), ArrowSprite()).rectTransform;

            _feed = new KillFeedView(hud, new Vector2(-24f, mapTop - MapPx - 10f), 5, false);

            for (int i = 0; i < Rows; i++)
            {
                Text t = hud.Txt("MateMarker", root, new Vector2(0f, 0f), Vector2.zero, new Vector2(200f, 44f), 18, TextAnchor.LowerCenter, Color.white, HUD.Weight.Bold);
                t.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.85f);
                t.enabled = false;
                _markers[i] = t;
            }
        }

        // ---------------- Score ----------------

        void UpdateScore(Deathmatch dm)
        {
            Survivor me = Survivor.Local;
            string clock = Clock(dm.TimeLeft);
            if (dm.Rounds)
            {
                string a = ColorUtility.ToHtmlStringRGB(GameRules.TeamColors[0]), b = ColorUtility.ToHtmlStringRGB(GameRules.TeamColors[1]);
                _score.text = $"<color=#{a}>알파 {dm.RoundWins(0)}</color>   {Clock(dm.RoundTimeLeft)}   <color=#{b}>{dm.RoundWins(1)} 브라보</color>";
                string mine = me != null ? $"우리 팀 = {GameRules.TeamNames[GameRules.TeamOf(me.Slot)]} · " : "";
                _scoreSub.text = $"<color=#{a}>{Pips(0)}</color>   {mine}라운드 {Mathf.Max(1, dm.Round)} · 먼저 {dm.roundsToWin}승   <color=#{b}>{Pips(1)}</color>";
                return;
            }
            if (dm.Teams)
            {
                string a = ColorUtility.ToHtmlStringRGB(GameRules.TeamColors[0]), b = ColorUtility.ToHtmlStringRGB(GameRules.TeamColors[1]);
                _score.text = $"<color=#{a}>알파 {dm.TeamScore(0)}</color>   {clock}   <color=#{b}>{dm.TeamScore(1)} 브라보</color>";
                string mine = me != null ? $"우리 팀 = {GameRules.TeamNames[GameRules.TeamOf(me.Slot)]} · " : "";
                _scoreSub.text = $"{mine}먼저 {dm.ScoreLimit}킬";
            }
            else
            {
                List<Survivor> rank = dm.Ranking();
                Survivor top = rank.Count > 0 ? rank[0] : null;
                int myPlace = me != null ? rank.IndexOf(me) + 1 : 0;
                _score.text = top != null ? $"1위 {PvpFeed.Colored(top)} {dm.Kills(top.Slot)}   {clock}   나 {(me != null ? dm.Kills(me.Slot) : 0)}킬 ({myPlace}위)" : clock;
                _scoreSub.text = $"개인전 · 먼저 {dm.ScoreLimit}킬";
            }
        }

        // 팀원 생존 표시 (슬롯 순서): ● 서 있음 / ◐ 다운 / ○ 사망
        static string Pips(int team)
        {
            var list = new List<Survivor>();
            foreach (Survivor s in Survivor.All)
                if (GameRules.TeamOf(s.Slot) == team) list.Add(s);
            list.Sort((x, y) => x.Slot.CompareTo(y.Slot));
            var sb = new System.Text.StringBuilder();
            foreach (Survivor s in list) sb.Append(!s.IsAlive ? "○" : s.IsIncapacitated ? "◐" : "●");
            return sb.ToString();
        }

        void UpdateBoard(Deathmatch dm)
        {
            _boardHeader.text = $"{dm.ModeName} · {dm.mapName}        처치 / 사망";
            List<Survivor> list = dm.Ranking();
            if (dm.Teams) list.Sort((x, y) => GameRules.TeamOf(x.Slot) != GameRules.TeamOf(y.Slot) ? GameRules.TeamOf(x.Slot).CompareTo(GameRules.TeamOf(y.Slot)) : dm.Kills(y.Slot).CompareTo(dm.Kills(x.Slot)));
            for (int i = 0; i < Rows; i++)
            {
                bool on = i < list.Count;
                _board[i].enabled = on;
                if (!on) continue;
                Survivor s = list[i];
                string dead = s.IsAlive ? (s.IsIncapacitated ? " <color=#ffb36b>(다운)</color>" : "") : dm.Rounds ? " <color=#ff6659>(사망)</color>" : $" <color=#ff6659>({dm.RespawnIn(s.Slot):0})</color>";
                _board[i].text = $"{PvpFeed.Colored(s)}{dead}";
                // 처치/사망은 같은 줄 오른쪽 끝에 따로 (KdText)
                Text kd = KdText(i);
                kd.text = $"{dm.Kills(s.Slot)} / {dm.Deaths(s.Slot)}";
                kd.color = s == Survivor.Local ? new Color(1f, 0.82f, 0.3f) : Color.white;
            }
            for (int i = list.Count; i < Rows; i++) KdText(i).text = "";
            LayoutBoard(Mathf.Clamp(list.Count, 1, Rows));
        }

        // 점수판 높이 = 인원 수, 미니맵·처치 피드는 그 아래로
        void LayoutBoard(int rows)
        {
            float h = 26f + rows * RowH;
            if (Mathf.Approximately(h, _boardH)) return;
            _boardH = h;
            _boardRect.sizeDelta = new Vector2(_boardRect.sizeDelta.x, h);
            _boardBg.rectTransform.sizeDelta = _boardRect.sizeDelta;
            float mapTop = -50f - h - 8f;
            _map.anchoredPosition = new Vector2(-24f, mapTop);
            _feed.SetTop(new Vector2(-24f, mapTop - MapPx - 10f));
        }

        readonly Text[] _kd = new Text[Rows];

        Text KdText(int i)
        {
            if (_kd[i] != null) return _kd[i];
            Text t = HUD.I.Txt("KD", _board[i].rectTransform.parent, new Vector2(1f, 1f), new Vector2(-10f, -24f - i * RowH), new Vector2(90f, RowH), 18, TextAnchor.UpperRight, Color.white, HUD.Weight.Bold);
            t.rectTransform.pivot = new Vector2(1f, 1f);
            _kd[i] = t;
            return t;
        }

        // ---------------- Minimap ----------------

        Vector2 MapPoint(Deathmatch dm, Vector3 world)
        {
            float s = (MapPx - 4f) / dm.mapSize;
            return new Vector2((world.x - dm.mapMin.x - dm.mapSize * 0.5f) * s, (world.z - dm.mapMin.y - dm.mapSize * 0.5f) * s);
        }

        void UpdateMap(Deathmatch dm)
        {
            Survivor me = Survivor.Local;
            Survivor view = me;
            if (me != null && !me.IsAlive)
            {
                var pc = me.GetComponent<PlayerController>();
                if (pc != null && pc.Spectating != null) view = pc.Spectating;
            }
            _me.gameObject.SetActive(view != null);
            if (view != null)
            {
                _me.anchoredPosition = MapPoint(dm, view.Position);
                ThirdPersonCamera cam = HUD.I.cam;
                _me.localRotation = Quaternion.Euler(0f, 0f, -(cam != null ? cam.Yaw : view.transform.eulerAngles.y));
            }
            int n = 0;
            if (dm.Teams && me != null)
                foreach (Survivor s in Survivor.All)
                {
                    if (s == me || !s.IsAlive || GameRules.Enemies(me, s) || n >= Rows) continue;
                    RectTransform dot = _mates[n++];
                    dot.gameObject.SetActive(true);
                    dot.anchoredPosition = MapPoint(dm, s.Position);
                    dot.GetComponent<Image>().color = GameRules.TeamColors[GameRules.TeamOf(s.Slot)];
                }
            for (int i = n; i < Rows; i++) _mates[i].gameObject.SetActive(false);
        }

        // 팀원 머리 위 ▼ + 이름 (벽 너머로도 — 같은 편을 쏘지 않게)
        void UpdateMarkers(HUD hud, bool hidden)
        {
            Survivor me = Survivor.Local;
            ThirdPersonCamera cam = hud.cam;
            int n = 0;
            if (!hidden && GameRules.Teams && me != null && cam != null && cam.Cam != null)
            {
                Camera c = cam.Cam;
                RectTransform root = hud.Root;
                foreach (Survivor s in Survivor.All)
                {
                    if (s == me || !s.IsAlive || GameRules.Enemies(me, s) || n >= Rows) continue;
                    Vector3 sp = c.WorldToScreenPoint(s.HeadPosition + Vector3.up * 0.55f);
                    if (sp.z <= 0.1f) continue;
                    Text t = _markers[n++];
                    t.enabled = true;
                    Vector2 local;
                    RectTransformUtility.ScreenPointToLocalPointInRectangle(root, sp, null, out local);
                    t.rectTransform.anchorMin = t.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
                    t.rectTransform.anchoredPosition = local;
                    float dist = Vector3.Distance(c.transform.position, s.Position);
                    t.text = $"{PvpFeed.NameOf(s)}\n▼";
                    Color col = GameRules.TeamColors[GameRules.TeamOf(s.Slot)];
                    col.a = Mathf.Lerp(1f, 0.55f, Mathf.InverseLerp(10f, 50f, dist));
                    t.color = col;
                }
            }
            for (int i = n; i < Rows; i++) _markers[i].enabled = false;
        }

        static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            return $"{s / 60}:{s % 60:00}";
        }

        // ---------------- SurvivorHUD 의 가운데 큰 글씨 ----------------

        public static bool Overlay(Survivor me, out string big, out string sub)
        {
            big = sub = null;
            Deathmatch dm = Deathmatch.I;
            if (dm == null) return false;
            GameFlow flow = GameFlow.I;
            int kills = me != null ? dm.Kills(me.Slot) : 0, deaths = me != null ? dm.Deaths(me.Slot) : 0;
            if (flow != null && flow.IsGameOver)
            {
                int sec = Mathf.CeilToInt(flow.RestartIn);
                int w = dm.Winner;
                if (dm.Teams)
                {
                    bool mine = me != null && w == GameRules.TeamOf(me.Slot);
                    big = w == -2 ? "무승부" : mine ? $"승리! {GameRules.TeamNames[w]} 팀" : w >= 0 ? $"패배 — {GameRules.TeamNames[w]} 팀 승리" : "경기 종료";
                    string score = dm.Rounds ? $"라운드 알파 {dm.RoundWins(0)} : {dm.RoundWins(1)} 브라보" : $"알파 {dm.TeamScore(0)} : {dm.TeamScore(1)} 브라보";
                    sub = $"{score} · 내 처치 {kills} / 사망 {deaths} · {sec}초 후 {(dm.FromLobby ? "로비로" : "다음 경기")}";
                }
                else
                {
                    Survivor ws = w >= 0 ? Survivor.BySlot(w) : null;
                    big = w == -2 ? "무승부" : ws == me && me != null ? "우승!" : ws != null ? $"{PvpFeed.NameOf(ws)} 우승" : "경기 종료";
                    int place = me != null ? dm.Ranking().IndexOf(me) + 1 : 0;
                    sub = $"{(place > 0 ? $"내 순위 {place}위 · " : "")}처치 {kills} / 사망 {deaths} · {sec}초 후 {(dm.FromLobby ? "로비로" : "다음 경기")}";
                }
                return true;
            }
            if (dm.Rounds) return RoundOverlay(dm, me, out big, out sub);
            if (dm.InCountdown)
            {
                big = dm.ModeName;
                sub = dm.Started ? $"{Mathf.CeilToInt(dm.CountdownLeft)}초 후 시작 · 먼저 {dm.ScoreLimit}킬 · {dm.mapName}" : dm.mapName;
                return true;
            }
            if (me != null && !me.IsAlive)
            {
                Survivor killer = _hasLastDeath && _lastDeath.killer >= 0 ? Survivor.BySlot(_lastDeath.killer) : null;
                WeaponData weapon = killer != null && GameDatabase.I != null ? GameDatabase.I.WeaponAt(_lastDeath.weapon) : null;
                big = killer != null ? "처치당함" : "사망";
                string by = killer != null ? $"{PvpFeed.NameOf(killer)}{(weapon != null ? $" [{weapon.displayName}{(_lastDeath.headshot ? " · 헤드샷" : "")}]" : "")} · " : "";
                sub = $"{by}{Mathf.CeilToInt(dm.RespawnIn(me.Slot))}초 후 부활";
                return true;
            }
            return false;
        }

        // 팀 라운드전: 준비(라운드 번호·카운트다운) / 라운드 결과 / 사망 → 관전 안내 (살아서 싸우는 중이면 없음)
        static bool RoundOverlay(Deathmatch dm, Survivor me, out string big, out string sub)
        {
            big = sub = null;
            string score = $"알파 {dm.RoundWins(0)} : {dm.RoundWins(1)} 브라보";
            if (!dm.Started)
            {
                big = dm.ModeName;
                sub = dm.mapName;
                return true;
            }
            if (dm.InPrep)
            {
                big = $"라운드 {dm.Round}";
                sub = $"{Mathf.CeilToInt(dm.PrepLeft)}초 후 시작 · {score} · 먼저 {dm.roundsToWin}승{(dm.Round == 1 ? $" · {dm.mapName}" : "")}";
                return true;
            }
            if (dm.RoundDecided)
            {
                int w = dm.RoundWinner;
                bool mine = me != null && w == GameRules.TeamOf(me.Slot);
                big = w < 0 ? "라운드 무승부" : mine ? "라운드 승리!" : me != null ? "라운드 패배" : $"{GameRules.TeamNames[w]} 팀 라운드 승리";
                string who = w >= 0 ? $"{GameRules.TeamNames[w]} 팀 · " : "";
                sub = $"{who}{Deathmatch.CauseText(dm.RoundCause)} · {score} · {Mathf.CeilToInt(dm.NextRoundIn)}초 후 라운드 {dm.Round + 1}";
                return true;
            }
            if (me != null && !me.IsAlive)
            {
                bool satOut = !_hasLastDeath || _lastDeathRound != dm.Round;
                Survivor killer = !satOut && _lastDeath.killer >= 0 ? Survivor.BySlot(_lastDeath.killer) : null;
                WeaponData weapon = killer != null && GameDatabase.I != null ? GameDatabase.I.WeaponAt(_lastDeath.weapon) : null;
                big = satOut ? "다음 라운드부터 참가" : killer != null ? "처치당함" : "사망";
                string by = killer != null ? $"{PvpFeed.NameOf(killer)}{(weapon != null ? $" [{weapon.displayName}{(_lastDeath.headshot ? " · 헤드샷" : "")}]" : "")} · " : "";
                var pc = me.GetComponent<PlayerController>();
                string watch = pc != null && pc.Spectating != null ? $" · 관전 중: {PvpFeed.NameOf(pc.Spectating)} ([{GameInput.KeyName(GameInput.I.Fire)}] 다음)" : "";
                int team = GameRules.TeamOf(me.Slot);
                sub = $"{by}남은 아군 {dm.AliveIn(team)} : 적 {dm.AliveIn(1 - team)}{watch}";
                return true;
            }
            return false;
        }

        // ---------------- Sprites ----------------

        static Sprite _arrow;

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
