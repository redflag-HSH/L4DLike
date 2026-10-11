using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // 생존자 상태 HUD: 좌하단 팀 체력 패널, 피격 플래시/방향, 행동 진행 바, 다운/전멸 오버레이, 접속 상태
    // 로컬 전용: 이 클라이언트가 조종하는 생존자(Survivor.Local)를 기준으로 그린다. 팀 패널에는 조종자(닉네임/봇)를 표시
    [DefaultExecutionOrder(210)]
    public class SurvivorHUD : MonoBehaviour
    {
        public Survivor player;
        public ThirdPersonCamera cam;

        class Row
        {
            public Survivor survivor;
            public RectTransform root;
            public Text name, hp, status, items;
            public Image perm, temp;
            public GameObject shieldBar;   // 방탄복 방어막 (체력 막대 위, 체력과 같은 눈금: 100 = 꽉 참)
            public Image shield;
        }

        HUD _hud;
        readonly List<Row> _rows = new List<Row>();
        int _rowCount = -1;
        RectTransform _panel;

        Image _flash;
        float _flashAlpha;

        const int DirCount = 4;
        readonly Image[] _dirs = new Image[DirCount];
        readonly float[] _dirAlpha = new float[DirCount];
        readonly Vector3[] _dirSource = new Vector3[DirCount];
        int _dirCursor;

        Text _actionLabel;
        GameObject _actionBar;
        Image _actionFill;

        Text _incapText;
        GameObject _incapBar;
        Image _incapFill;

        Text _bigText, _subText;

        Image _bileOverlay;
        Text _netText;
        Text _bossName;
        GameObject _bossBar;
        Image _bossFill;

        Survivor _boundPlayer;

        void Start()
        {
            _hud = HUD.I;
            Build();
        }

        // 조종하는 생존자가 바뀌면 (접속, 봇 인계) 피격 이벤트를 다시 연결하고 팀 패널을 다시 만든다
        void Bind()
        {
            Survivor me = Survivor.Local;
            if (me == _boundPlayer) return;
            if (_boundPlayer != null && _boundPlayer.SurvivorHealth != null) _boundPlayer.SurvivorHealth.Damaged -= OnPlayerDamaged;
            _boundPlayer = me;
            player = me;
            if (me != null && me.SurvivorHealth != null) me.SurvivorHealth.Damaged += OnPlayerDamaged;
            if (cam == null) cam = FindAnyObjectByType<ThirdPersonCamera>();
            _rowCount = -1;
        }

        void OnDestroy()
        {
            if (_boundPlayer != null && _boundPlayer.SurvivorHealth != null) _boundPlayer.SurvivorHealth.Damaged -= OnPlayerDamaged;
        }

        void Build()
        {
            RectTransform root = _hud.Root;

            _flash = _hud.Img("DamageFlash", root, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(0.6f, 0f, 0f, 0f));
            _flash.rectTransform.anchorMin = Vector2.zero;
            _flash.rectTransform.anchorMax = Vector2.one;
            _flash.rectTransform.SetAsFirstSibling();

            _bileOverlay = _hud.Img("BileOverlay", root, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero, new Color(0.35f, 0.5f, 0.05f, 0f));
            _bileOverlay.rectTransform.anchorMin = Vector2.zero;
            _bileOverlay.rectTransform.anchorMax = Vector2.one;
            _bileOverlay.rectTransform.SetAsFirstSibling();

            _netText = _hud.Txt("NetStatus", root, new Vector2(1f, 1f), new Vector2(-24f, -18f), new Vector2(520f, 26f), 18, TextAnchor.UpperRight, new Color(1f, 1f, 1f, 0.6f));
            _netText.rectTransform.pivot = new Vector2(1f, 1f);

            _bossName = _hud.Txt("BossName", root, new Vector2(0.5f, 1f), new Vector2(0f, -40f), new Vector2(600f, 34f), 26, TextAnchor.MiddleCenter, new Color(1f, 0.85f, 0.8f), HUD.Weight.Bold);
            _bossBar = _hud.Bar("BossBar", root, new Vector2(0.5f, 1f), new Vector2(0f, -70f), new Vector2(620f, 14f), out _bossFill, new Color(0.85f, 0.2f, 0.12f));

            for (int i = 0; i < DirCount; i++)
                _dirs[i] = _hud.Img("DamageDir", root, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(70f, 9f), new Color(0.9f, 0.1f, 0.05f, 0f), HUD.WhiteSprite);

            _panel = _hud.Rect("TeamPanel", root, Vector2.zero, new Vector2(40f, 40f), new Vector2(380f, 300f));
            _panel.pivot = Vector2.zero;

            _actionLabel = _hud.Txt("ActionLabel", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -215f), new Vector2(600f, 36f), 26, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Title);
            _actionBar = _hud.Bar("ActionBar", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -245f), new Vector2(320f, 10f), out _actionFill, new Color(0.45f, 0.85f, 0.45f));

            _incapText = _hud.Txt("IncapText", root, new Vector2(0.5f, 0.5f), new Vector2(0f, 230f), new Vector2(900f, 40f), 30, TextAnchor.MiddleCenter, new Color(1f, 0.4f, 0.35f), HUD.Weight.Title);
            _incapBar = _hud.Bar("IncapBar", root, new Vector2(0.5f, 0.5f), new Vector2(0f, 200f), new Vector2(360f, 10f), out _incapFill, new Color(0.85f, 0.15f, 0.1f));

            _bigText = _hud.Txt("BigText", root, new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1400f, 90f), 72, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Bold);
            _subText = _hud.Txt("SubText", root, new Vector2(0.5f, 0.5f), new Vector2(0f, -10f), new Vector2(1400f, 40f), 28, TextAnchor.MiddleCenter, new Color(1f, 1f, 1f, 0.8f), HUD.Weight.Title);
        }

        Row MakeRow(Survivor s, int index)
        {
            bool isPlayer = s.IsMine;
            float h = isPlayer ? 70f : 52f;
            var r = new Row { survivor = s };
            r.root = _hud.Rect($"Row_{s.displayName}", _panel, Vector2.zero, Vector2.zero, new Vector2(isPlayer ? 360f : 300f, h));
            r.root.pivot = Vector2.zero;

            _hud.Img("Bg", r.root, new Vector2(0.5f, 0.5f), Vector2.zero, r.root.sizeDelta, new Color(0f, 0f, 0f, 0.35f));
            _hud.Img("Swatch", r.root, new Vector2(0f, 0.5f), new Vector2(5f, 0f), new Vector2(6f, h - 10f), s.color, HUD.WhiteSprite);

            r.name = _hud.Txt("Name", r.root, new Vector2(0f, 1f), new Vector2(18f, -4f), new Vector2(200f, 30f), isPlayer ? 24 : 20, TextAnchor.UpperLeft, Color.white, HUD.Weight.Title);
            r.name.rectTransform.pivot = new Vector2(0f, 1f);
            r.hp = _hud.Txt("HP", r.root, new Vector2(1f, 1f), new Vector2(-10f, -2f), new Vector2(120f, 34f), isPlayer ? 30 : 22, TextAnchor.UpperRight, Color.white, HUD.Weight.Bold);
            r.hp.rectTransform.pivot = new Vector2(1f, 1f);
            r.status = _hud.Txt("Status", r.root, new Vector2(0f, 1f), new Vector2(isPlayer ? 130f : 100f, -6f), new Vector2(120f, 26f), 18, TextAnchor.UpperLeft, new Color(1f, 0.4f, 0.35f), HUD.Weight.Title);
            r.status.rectTransform.pivot = new Vector2(0f, 1f);
            r.items = _hud.Txt("Items", r.root, new Vector2(1f, 1f), new Vector2(isPlayer ? -80f : -60f, -8f), new Vector2(160f, 22f), 16, TextAnchor.UpperRight, new Color(1f, 1f, 1f, 0.75f));
            r.items.rectTransform.pivot = new Vector2(1f, 1f);

            float barW = r.root.sizeDelta.x - 36f;
            GameObject bar = _hud.Bar("HPBar", r.root, new Vector2(0f, 0f), new Vector2(18f, isPlayer ? 14f : 10f), new Vector2(barW, isPlayer ? 12f : 8f), out r.temp, new Color(1f, 1f, 1f, 0.45f));
            var barRt = (RectTransform)bar.transform;
            barRt.pivot = new Vector2(0f, 0.5f);
            r.perm = _hud.Img("Perm", bar.transform, new Vector2(0f, 0.5f), Vector2.zero, barRt.sizeDelta, Color.green, HUD.WhiteSprite);
            r.perm.rectTransform.pivot = new Vector2(0f, 0.5f);
            r.perm.type = Image.Type.Filled;
            r.perm.fillMethod = Image.FillMethod.Horizontal;

            r.shieldBar = _hud.Bar("ShieldBar", r.root, new Vector2(0f, 0f), new Vector2(18f, isPlayer ? 25f : 18f), new Vector2(barW, isPlayer ? 5f : 4f), out r.shield, new Color(0.4f, 0.75f, 1f, 0.95f));
            ((RectTransform)r.shieldBar.transform).pivot = new Vector2(0f, 0.5f);
            r.shieldBar.SetActive(false);
            return r;
        }

        void RebuildRows()
        {
            foreach (Row r in _rows) Destroy(r.root.gameObject);
            _rows.Clear();
            var list = new List<Survivor>(Survivor.All);
            // PVP: 다른 생존자는 적이라 내 줄만 (팀전은 우리 팀까지)
            Survivor local = Survivor.Local;
            if (GameRules.Pvp) list.RemoveAll(s => !s.IsMine && (local == null || GameRules.Enemies(local, s) || !GameRules.Teams));
            // 내 생존자 먼저, 나머지는 슬롯 순
            list.Sort((a, b) => a.IsMine != b.IsMine ? b.IsMine.CompareTo(a.IsMine) : a.Slot.CompareTo(b.Slot));
            float y = 0f;
            for (int i = 0; i < list.Count; i++)
            {
                Row r = MakeRow(list[i], i);
                r.root.anchoredPosition = new Vector2(0f, y);
                y += r.root.sizeDelta.y + 8f;
                _rows.Add(r);
            }
            _rowCount = Survivor.All.Count;
            _rowTeams = GameRules.Teams;
        }

        bool _rowTeams;

        void LateUpdate()
        {
            if (_hud == null) return;
            Bind();
            if (_rowCount != Survivor.All.Count || _rowTeams != GameRules.Teams) RebuildRows();
            UpdateNetStatus();
            foreach (Row r in _rows) UpdateRow(r);
            UpdateDamageFx();
            UpdateAction();
            UpdateOverlays();
        }

        static Color HealthColor(float total) =>
            total >= 40f ? new Color(0.35f, 0.85f, 0.35f) : total >= 25f ? new Color(0.95f, 0.8f, 0.2f) : new Color(0.95f, 0.25f, 0.2f);

        void UpdateRow(Row r)
        {
            if (r.survivor == null) return;
            SurvivorHealth h = r.survivor.SurvivorHealth;
            // 플레이어가 조종하면 닉네임, 아니면 (봇)
            r.name.text = r.survivor.IsBot ? $"{r.survivor.displayName} (봇)" :
                string.IsNullOrEmpty(r.survivor.PlayerName) ? r.survivor.displayName : $"{r.survivor.displayName} · {r.survivor.PlayerName}";
            if (h == null) return;

            if (h.IsIncapacitated)
            {
                r.perm.fillAmount = h.IncapHealth / h.maxIncapHealth;
                r.perm.color = new Color(0.85f, 0.15f, 0.1f);
                r.temp.fillAmount = 0f;
                r.hp.text = Mathf.CeilToInt(h.IncapHealth).ToString();
            }
            else
            {
                r.perm.fillAmount = h.Current / h.maxHealth;
                r.perm.color = HealthColor(h.Total);
                r.temp.fillAmount = h.Total / h.maxHealth;
                r.hp.text = Mathf.CeilToInt(h.Total).ToString();
            }
            r.hp.color = h.IsDead ? Color.gray : Color.white;

            // 상태는 이름 뒤에 색으로 (닉네임이 길어도 겹치지 않게)
            string status = h.IsDead ? "사망" : h.IsPinned ? "잡힘" : h.IsIncapacitated ? "다운" : h.IsBiled ? "담즙" : h.IsBlackAndWhite ? "흑백" : "";
            r.status.text = "";
            if (status.Length > 0)
            {
                string hex = h.IsBlackAndWhite && !h.IsIncapacitated && !h.IsDead ? "cccccc" : "ff6659";
                r.name.text += $"  <color=#{hex}>{status}</color>";
            }

            SurvivorItems items = r.survivor.Items;
            r.items.text = items == null ? "" : (items.HasMedkit ? "[구급] " : "") + (items.HasPills ? "[진통]" : "");

            SurvivorInventory inv = r.survivor.Inventory;
            bool shield = inv != null && inv.MaxShield > 0f && !h.IsDead && !h.IsIncapacitated;
            if (r.shieldBar.activeSelf != shield) r.shieldBar.SetActive(shield);
            if (shield) r.shield.fillAmount = Mathf.Clamp01(inv.Shield / h.maxHealth);
        }

        void OnPlayerDamaged(DamageInfo info)
        {
            _flashAlpha = Mathf.Min(0.45f, _flashAlpha + Mathf.Clamp(info.amount * 0.04f, 0.08f, 0.3f));
            if (cam != null) cam.AddShake(Mathf.Clamp(info.amount * 0.08f, 0.2f, 1.2f));
            if (info.attacker != null && info.attacker != player.gameObject)
            {
                _dirSource[_dirCursor] = info.attacker.transform.position;
                _dirAlpha[_dirCursor] = 1f;
                _dirCursor = (_dirCursor + 1) % DirCount;
            }
        }

        void UpdateDamageFx()
        {
            float dt = Time.deltaTime;
            _flashAlpha = Mathf.MoveTowards(_flashAlpha, 0f, dt * 0.9f);
            _flash.color = new Color(0.6f, 0f, 0f, _flashAlpha);

            for (int i = 0; i < DirCount; i++)
            {
                _dirAlpha[i] = Mathf.MoveTowards(_dirAlpha[i], 0f, dt * 0.8f);
                Image img = _dirs[i];
                img.color = new Color(0.9f, 0.1f, 0.05f, _dirAlpha[i] * 0.85f);
                if (_dirAlpha[i] <= 0f || player == null || cam == null) continue;
                Vector3 to = _dirSource[i] - player.Position;
                float bearing = Mathf.Atan2(to.x, to.z) * Mathf.Rad2Deg - cam.Yaw;
                float a = bearing * Mathf.Deg2Rad;
                img.rectTransform.anchoredPosition = new Vector2(Mathf.Sin(a), Mathf.Cos(a)) * 150f;
                img.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -bearing);
            }
        }

        void UpdateAction()
        {
            string label = null;
            float progress = 0f;
            if (player != null)
            {
                SurvivorItems items = player.Items;
                var interactor = player.GetComponent<Interactor>();
                SurvivorHealth h = player.SurvivorHealth;
                if (items != null && items.IsUsing)
                {
                    label = items.UsingOnOther
                        ? $"{items.UseTarget.GetComponent<Survivor>().displayName} 치료 중"
                        : items.Equipped == ItemType.Medkit ? "치료 중" : "진통제 복용 중";
                    progress = items.UseProgress;
                }
                else if (interactor != null && interactor.IsHolding)
                {
                    label = interactor.HoldTarget is ReviveTarget ? "소생시키는 중 · 끌고 이동 가능" : "사용 중";
                    progress = interactor.HoldProgress;
                }
                else if (h != null && h.IsIncapacitated && h.BeingRevivedProgress > 0f)
                {
                    label = "소생 받는 중";
                    progress = h.BeingRevivedProgress;
                }
            }
            bool show = label != null;
            _actionLabel.enabled = show;
            _actionBar.SetActive(show);
            if (!show) return;
            _actionLabel.text = label;
            _actionFill.fillAmount = progress;
        }

        // 우상단: 호스트/클라이언트, 접속 인원, 지연
        void UpdateNetStatus()
        {
            if (!Net.IsOnline)
            {
                _netText.text = "오프라인";
                return;
            }
            int humans = 0;
            foreach (Survivor s in Survivor.All)
                if (!s.IsBot) humans++;
            string role = Net.IsHost ? "호스트" : "클라이언트";
            string ping = Net.IsHost ? "" : $" · {Net.Rtt:F0}ms";
            int capacity = GameFlow.I != null ? GameFlow.I.Capacity : Net.MaxPlayers;
            _netText.text = $"{role} · 플레이어 {humans}/{capacity}{ping}  [Esc 메뉴 · {GameInput.KeyName(GameInput.I.Leave)} 나가기]";
        }

        void UpdateOverlays()
        {
            SurvivorHealth h = player != null ? player.SurvivorHealth : null;
            bool incap = h != null && h.IsIncapacitated;
            bool pinned = h != null && h.IsPinned;
            _incapText.enabled = incap || pinned;
            _incapBar.SetActive(incap);
            if (pinned) _incapText.text = "잡혔습니다! 팀원이 구해줘야 합니다";
            else if (incap) _incapText.text = h.IsBlackAndWhite ? "다운됨! 이번이 마지막입니다" : "다운됨! 팀원의 도움을 기다리세요";
            if (incap) _incapFill.fillAmount = h.IncapHealth / h.maxIncapHealth;

            // 담즙: 녹색으로 시야를 가린다
            float bile = h != null && h.IsBiled ? 0.32f + Mathf.Sin(Time.time * 3f) * 0.05f : 0f;
            Color bc = _bileOverlay.color;
            bc.a = Mathf.MoveTowards(bc.a, bile, Time.deltaTime * 0.6f);
            _bileOverlay.color = bc;

            // 탱크 보스 바
            Tank tank = null;
            foreach (SpecialInfected s in SpecialInfected.All)
                if (s is Tank t) tank = t;
            _bossName.enabled = tank != null;
            _bossBar.SetActive(tank != null);
            if (tank != null)
            {
                _bossName.text = "탱크";
                _bossFill.fillAmount = tank.Health.Normalized;
            }

            GameFlow flow = GameFlow.I;
            ChapterInfo chapter = ChapterInfo.I;
            OpenMission mission = OpenMission.I;
            string big = null, sub = null;
            // PVP 배틀로얄: 우승/탈락/제목 문구
            if (BattleRoyaleHUD.Overlay(player, out string brBig, out string brSub) || DeathmatchHUD.Overlay(player, out brBig, out brSub))
            {
                big = brBig;
                sub = brSub;
            }
            else if (flow != null && flow.IsGameOver)
            {
                string stats = GameStats.I != null ? GameStats.I.Summary() + "\n" : "";
                int sec = Mathf.CeilToInt(flow.RestartIn);
                if (!flow.Victory)
                {
                    big = "전멸했습니다";
                    sub = $"{stats}{sec}초 후 {(mission != null ? "미션" : "챕터")} 재시작";
                }
                else if (flow.CampaignComplete)
                {
                    big = "구조 성공! 캠페인 완료";
                    sub = $"{stats}{flow.CampaignTotals}\n{sec}초 후 처음부터";
                }
                else if (chapter != null)
                {
                    big = $"챕터 {chapter.chapter} 클리어";
                    sub = $"{stats}{sec}초 후 챕터 {chapter.chapter + 1}: {chapter.nextTitle}";
                }
                else if (mission != null)
                {
                    big = "미션 완료! 헬기로 탈출했다";
                    sub = $"{stats}{sec}초 후 미션 재시작";
                }
                else
                {
                    big = "탈출 성공";
                    sub = $"{stats}{sec}초 후 재시작";
                }
            }
            else if (chapter != null && Time.timeSinceLevelLoad < 4.5f)
            {
                // 챕터 제목 카드
                big = $"챕터 {chapter.chapter}";
                sub = chapter.title;
            }
            else if (mission != null && Time.timeSinceLevelLoad < 4.5f)
            {
                // 오픈 미션 제목 카드
                big = "오픈 미션";
                sub = mission.title;
            }
            else if (h != null && h.IsDead)
            {
                big = "사망했습니다";
                var pc = player.GetComponent<PlayerController>();
                sub = pc != null && pc.Spectating != null ? $"관전 중: {pc.Spectating.displayName}" : "팀원들이 계속 싸우고 있습니다";
            }
            _hud.CombatHidden = (h != null && h.IsDead) || (flow != null && flow.IsGameOver);
            _bigText.enabled = big != null;
            _subText.enabled = sub != null;
            if (big != null) _bigText.text = big;
            if (sub != null) _subText.text = sub;
        }
    }
}
