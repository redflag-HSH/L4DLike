using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // PVP 모닥불 HUD (2026-12-02, 각 피어 로컬, HUD 캔버스 아래 — ESC 메뉴와 함께 숨는다):
    //   위 가운데 = 날짜·낮밤·남은 시간 + 숨은 컬티스트 수·생존 수, 그 아래 모닥불 막대(단계·연료)
    //   왼쪽 위 = 내 역할(생존자 파랑 / 컬티스트 빨강 — 나만 보인다) · 체온 막대(단계) · 지닌 장작(젖은 장작은 나만) · 공용 고철
    //   오른쪽 위 = 미니맵 (모닥불·나·종·착륙장, 컬티스트에겐 제단) / 화면 마커 = 모닥불(멀면)·종(울린 뒤 12초)·착륙장(구조 중)·제단(컬티스트)
    //   시체 조사: 쓰러진 생존자를 보고 E (상호작용 대상이 없을 때) → 이름·사인·때 (Holdout.Deaths — 모두에게 같은 정보)
    //   가운데 큰 글씨(SurvivorHUD → Overlay): 시작 역할 카드 / 쓰러짐·관전 / 결과 + 역할 공개
    //   추위: 동상 오버랩(FrostOverlay — 체온이 50% 아래로 내려가면 화면 가장자리부터 서리가 자란다, SDS 식) + ScreenEffects 가 ColdAmount 로 채도·푸른 비네트
    [DefaultExecutionOrder(206)]
    public class HoldoutHUD : MonoBehaviour
    {
        const float MapPx = 220f;
        static readonly Color SurvivorBlue = new Color(0.45f, 0.75f, 1f);
        static readonly Color CultRed = new Color(1f, 0.32f, 0.28f);
        static readonly Color FireOrange = new Color(1f, 0.62f, 0.22f);
        static readonly Color IceBlue = new Color(0.6f, 0.85f, 1f);

        // ScreenEffects: 0 = 따뜻함 → 1 = 얼어붙음 (내 생존자)
        public static float ColdAmount { get; private set; }
        // 동상 오버랩 진행도 (DevTools.Frost 가 읽음)
        public static float FrostShown { get; private set; }
        public static float FrostTarget { get; private set; }

        RectTransform _root, _map, _me, _fireDot, _bellDot, _lzDot, _altarDot;
        RawImage _mapImage;
        Text _clock, _sub, _fireText, _role, _warmText, _carry, _inspect;
        Image _fireBar, _fireBack, _warmBar, _warmBack;
        float _inspectUntil;
        bool _built;
        FrostOverlay _frost;
        readonly List<Marker> _markers = new List<Marker>();
        readonly List<Vector2> _placed = new List<Vector2>();

        class Marker
        {
            public RectTransform rt;
            public Image icon;
            public Text label;
        }

        void OnDestroy()
        {
            ColdAmount = 0f;
            FrostShown = FrostTarget = 0f;
            _frost?.Destroy();
        }

        void LateUpdate()
        {
            Holdout h = Holdout.I;
            HUD hud = HUD.I;
            if (h == null || hud == null || hud.Root == null) return;
            if (!_built) Build(hud, h);
            Survivor me = Survivor.Local;
            bool over = h.Ended || (GameFlow.I != null && GameFlow.I.IsGameOver);
            UpdateTop(h, over);
            UpdateSelf(h, me);
            UpdateMap(h, me);
            UpdateMarkers(h, hud, me, !over);
            UpdateInspect(h, me);
            bool cold = me != null && me.IsAlive && h.Started && !over;
            int stage = cold ? h.ColdStage(me.Slot) : 0;
            float target = stage == 3 ? 1f : stage == 2 ? 0.65f : stage == 1 ? 0.3f : 0f;
            ColdAmount = Mathf.MoveTowards(ColdAmount, target, Time.deltaTime * 0.6f);
            if (_frost != null)
            {
                _frost.Update(cold ? h.Warmth(me.Slot) : -1f, stage == 3);
                FrostShown = _frost.Shown;
                FrostTarget = _frost.Target;
            }
        }

        // ---------------- Build ----------------

        void Build(HUD hud, Holdout h)
        {
            _built = true;
            _root = hud.Root;
            _frost = new FrostOverlay();

            // 위 가운데: 시계 + 보조 줄 + 모닥불 막대
            _clock = hud.Txt("HoldClock", _root, new Vector2(0.5f, 1f), new Vector2(0f, -14f), new Vector2(900f, 38f), 30, TextAnchor.UpperCenter, Color.white, HUD.Weight.Bold);
            _clock.rectTransform.pivot = new Vector2(0.5f, 1f);
            _clock.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            _sub = hud.Txt("HoldSub", _root, new Vector2(0.5f, 1f), new Vector2(0f, -50f), new Vector2(900f, 24f), 18, TextAnchor.UpperCenter, new Color(1f, 1f, 1f, 0.8f), HUD.Weight.Title);
            _sub.rectTransform.pivot = new Vector2(0.5f, 1f);
            _sub.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            // (HUD 알림 줄 = y -140 — 그 위에 끝나게)
            _fireBack = hud.Img("FireBack", _root, new Vector2(0.5f, 1f), new Vector2(0f, -80f), new Vector2(260f, 10f), new Color(0f, 0f, 0f, 0.55f), HUD.WhiteSprite);
            _fireBar = hud.Img("FireBar", _fireBack.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(260f, 10f), FireOrange, HUD.WhiteSprite);
            _fireBar.rectTransform.pivot = new Vector2(0f, 0.5f);
            _fireBar.rectTransform.anchoredPosition = Vector2.zero;
            _fireText = hud.Txt("FireText", _root, new Vector2(0.5f, 1f), new Vector2(0f, -88f), new Vector2(600f, 24f), 18, TextAnchor.UpperCenter, FireOrange, HUD.Weight.Bold);
            _fireText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _fireText.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            // 왼쪽 위: 역할 · 체온 · 장작
            _role = hud.Txt("HoldRole", _root, new Vector2(0f, 1f), new Vector2(24f, -24f), new Vector2(420f, 34f), 26, TextAnchor.UpperLeft, SurvivorBlue, HUD.Weight.Bold);
            _role.rectTransform.pivot = new Vector2(0f, 1f);
            _role.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            _warmBack = hud.Img("WarmBack", _root, new Vector2(0f, 1f), new Vector2(24f, -70f), new Vector2(220f, 10f), new Color(0f, 0f, 0f, 0.55f), HUD.WhiteSprite);
            _warmBack.rectTransform.pivot = new Vector2(0f, 0.5f);
            _warmBar = hud.Img("WarmBar", _warmBack.rectTransform, new Vector2(0f, 0.5f), Vector2.zero, new Vector2(220f, 10f), IceBlue, HUD.WhiteSprite);
            _warmBar.rectTransform.pivot = new Vector2(0f, 0.5f);
            _warmBar.rectTransform.anchoredPosition = Vector2.zero;
            _warmText = hud.Txt("WarmText", _root, new Vector2(0f, 1f), new Vector2(24f, -80f), new Vector2(420f, 24f), 18, TextAnchor.UpperLeft, IceBlue, HUD.Weight.Bold);
            _warmText.rectTransform.pivot = new Vector2(0f, 1f);
            _warmText.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
            _carry = hud.Txt("Carry", _root, new Vector2(0f, 1f), new Vector2(24f, -106f), new Vector2(460f, 52f), 18, TextAnchor.UpperLeft, Color.white, HUD.Weight.Title);
            _carry.rectTransform.pivot = new Vector2(0f, 1f);
            _carry.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);

            // 시체 조사 (가운데 아래)
            _inspect = hud.Txt("Inspect", _root, new Vector2(0.5f, 0.5f), new Vector2(0f, -250f), new Vector2(900f, 70f), 22, TextAnchor.MiddleCenter, Color.white, HUD.Weight.Bold);
            _inspect.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.85f);

            // 미니맵 (오른쪽 위, 접속 상태 줄 아래)
            _map = hud.Rect("HoldMap", _root, new Vector2(1f, 1f), new Vector2(-24f, -50f), new Vector2(MapPx, MapPx));
            _map.pivot = new Vector2(1f, 1f);
            _map.gameObject.AddComponent<RectMask2D>();
            hud.Img("Frame", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(MapPx, MapPx), new Color(0f, 0f, 0f, 0.6f));
            var imgGo = new GameObject("Map", typeof(RectTransform), typeof(RawImage));
            imgGo.transform.SetParent(_map, false);
            _mapImage = imgGo.GetComponent<RawImage>();
            _mapImage.rectTransform.sizeDelta = new Vector2(MapPx - 4f, MapPx - 4f);
            _mapImage.texture = h.minimap;
            _mapImage.color = h.minimap != null ? new Color(1f, 1f, 1f, 0.9f) : new Color(0.15f, 0.18f, 0.14f, 0.9f);
            _mapImage.raycastTarget = false;
            _fireDot = Dot(hud, "Fire", FireOrange, 10f);
            _bellDot = Dot(hud, "Bell", new Color(1f, 0.9f, 0.4f), 9f);
            _lzDot = Dot(hud, "LZ", new Color(0.4f, 1f, 0.5f), 10f);
            _altarDot = Dot(hud, "Altar", CultRed, 8f);
            Image arrow = hud.Img("Me", _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(14f, 16f), new Color(1f, 0.85f, 0.3f), ArrowSprite());
            _me = arrow.rectTransform;
        }

        RectTransform Dot(HUD hud, string name, Color c, float size)
        {
            Image i = hud.Img(name, _map, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(size, size), c, HUD.WhiteSprite);
            i.rectTransform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            return i.rectTransform;
        }

        // ---------------- Update ----------------

        static string Clock(float seconds)
        {
            int s = Mathf.CeilToInt(seconds);
            return $"{s / 60}:{s % 60:00}";
        }

        void UpdateTop(Holdout h, bool over)
        {
            int alive = 0, total = Survivor.All.Count;
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive) alive++;
            if (!h.Started) _clock.text = "모닥불 · 곧 시작";
            else if (over) _clock.text = h.Winner == 1 ? "생존자 승리" : h.Winner == 2 ? "컬티스트 승리" : "아무도 살아남지 못했다";
            else if (h.Rescue) _clock.text = h.HeliLanded ? $"구조 헬기 착륙! 탑승 {Clock(h.BoardLeft)}" : "구조 헬기 접근 중 — 착륙장으로!";
            else _clock.text = $"{h.Day}일차 · {(h.Night ? "밤" : "낮")} · {Clock(h.PhaseLeft)}";
            _clock.color = h.Night ? new Color(0.7f, 0.8f, 1f) : Color.white;
            string truce = h.Started && h.InTruce ? $" · 휴전 {Mathf.CeilToInt(h.TruceLeft)}초" : "";
            _sub.text = h.Started ? $"컬티스트 {h.CultistCount}명이 숨어 있다 · 생존 {alive}/{total} · {h.days}일 버티기{truce}" : "";

            Bonfire f = h.fire;
            bool show = f != null && h.Started && !over; // 끝나면 숨김 (결과 알림과 겹친다)
            _fireBack.gameObject.SetActive(show);
            _fireText.gameObject.SetActive(show);
            if (!show) return;
            float k = f.Fuel / f.maxFuel;
            _fireBar.rectTransform.sizeDelta = new Vector2(260f * k, 10f);
            _fireBar.color = f.Level >= 3 ? FireOrange : f.Level == 2 ? new Color(1f, 0.75f, 0.35f) : f.Level == 1 ? new Color(1f, 0.45f, 0.25f) : new Color(0.5f, 0.5f, 0.5f);
            int raiders = Mathf.Max(0, Mathf.RoundToInt((f.Rate - (h.Night ? f.burnNight : f.burnDay)) / Mathf.Max(0.01f, h.raiderDrain) - 0.3f));
            _fireText.text = $"모닥불 · {Bonfire.LevelNames[f.Level]} · 연료 {Mathf.RoundToInt(f.Fuel)}%{(f.Level == 0 ? " — 꺼졌다! 장작을 넣어라" : raiders > 0 && h.Night ? " · 불이 빨리 줄고 있다!" : "")}";
            _fireText.color = f.Level == 0 ? CultRed : FireOrange;
        }

        void UpdateSelf(Holdout h, Survivor me)
        {
            Holdout.Role role = Holdout.LocalRole;
            bool cult = role == Holdout.Role.Cultist;
            _role.text = role == Holdout.Role.Unknown ? "" : cult ? "당신은 컬티스트" : "당신은 생존자";
            _role.color = cult ? CultRed : SurvivorBlue;
            bool alive = me != null && me.IsAlive && h.Started;
            _warmBack.gameObject.SetActive(alive);
            _warmText.gameObject.SetActive(alive);
            _carry.gameObject.SetActive(me != null && h.Started);
            if (me == null) return;
            if (alive)
            {
                float w = h.Warmth(me.Slot);
                int stage = h.ColdStage(me.Slot);
                _warmBar.rectTransform.sizeDelta = new Vector2(220f * w / 100f, 10f);
                Color c = stage == 0 ? IceBlue : stage == 1 ? new Color(0.75f, 0.9f, 1f) : stage == 2 ? new Color(0.9f, 0.95f, 1f) : Color.white;
                _warmBar.color = stage == 3 ? Color.Lerp(Color.white, CultRed, Mathf.PingPong(Time.time * 2f, 1f)) : c;
                bool warming = h.fire != null && h.fire.Warms(me.Position);
                _warmText.text = $"체온 {Mathf.RoundToInt(w)}% · {Holdout.ColdNames[stage]}{(warming ? " · 불을 쬐는 중" : stage >= 2 ? " — 모닥불로!" : "")}";
                _warmText.color = stage >= 2 ? Color.white : IceBlue;
            }
            int wood = me.Inventory != null ? me.Inventory.Wood : 0;
            int wet = me.Inventory != null ? me.Inventory.WetWood : 0;
            string wetText = cult && wet > 0 ? $" <color=#FF6A5A>(젖은 장작 {wet})</color>" : "";
            _carry.supportRichText = true;
            _carry.text = $"장작 {wood}/{SurvivorInventory.MaxWood}{wetText} · 공용 고철 {h.Scrap}\n<size=15><color=#FFFFFFAA>나무는 근접무기로 베고, 모닥불에 E 홀드로 넣는다</color></size>";
        }

        Vector2 MapPoint(Holdout h, Vector3 world)
        {
            float s = (MapPx - 4f) / h.mapSize;
            return new Vector2((world.x - h.mapMin.x - h.mapSize * 0.5f) * s, (world.z - h.mapMin.y - h.mapSize * 0.5f) * s);
        }

        void UpdateMap(Holdout h, Survivor me)
        {
            _fireDot.anchoredPosition = MapPoint(h, h.FirePosition);
            bool bell = h.bell != null && h.BellAge < 12f;
            _bellDot.gameObject.SetActive(bell);
            if (bell) _bellDot.anchoredPosition = MapPoint(h, h.bell.transform.position);
            bool lz = h.Rescue;
            _lzDot.gameObject.SetActive(lz);
            if (lz) _lzDot.anchoredPosition = MapPoint(h, h.rescueCenter);
            bool altar = h.altar != null && Holdout.LocalRole == Holdout.Role.Cultist;
            _altarDot.gameObject.SetActive(altar);
            if (altar) _altarDot.anchoredPosition = MapPoint(h, h.altar.transform.position);
            Survivor viewed = me;
            if (me != null && !me.IsAlive)
            {
                var pc = me.GetComponent<PlayerController>();
                if (pc != null && pc.Spectating != null) viewed = pc.Spectating;
            }
            bool hasMe = viewed != null;
            if (_me.gameObject.activeSelf != hasMe) _me.gameObject.SetActive(hasMe);
            if (!hasMe) return;
            _me.anchoredPosition = MapPoint(h, viewed.Position);
            ThirdPersonCamera cam = HUD.I.cam;
            float yaw = cam != null ? cam.Yaw : viewed.transform.eulerAngles.y;
            _me.localRotation = Quaternion.Euler(0f, 0f, -yaw);
        }

        // ---------------- 화면 마커 ----------------

        Marker GetMarker(int i)
        {
            while (_markers.Count <= i)
            {
                var mk = new Marker();
                mk.rt = UIKit.Rect(_root, "HoldMarker", Vector2.zero, new Vector2(22f, 22f));
                mk.icon = mk.rt.gameObject.AddComponent<Image>();
                mk.icon.raycastTarget = false;
                mk.rt.localRotation = Quaternion.Euler(0f, 0f, 45f);
                mk.label = UIKit.Label(_root, "", Vector2.zero, new Vector2(240f, 50f), 18, UIKit.Bold, Color.white, TextAnchor.UpperCenter);
                mk.label.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.8f);
                _markers.Add(mk);
            }
            return _markers[i];
        }

        void UpdateMarkers(Holdout h, HUD hud, Survivor me, bool visible)
        {
            Camera cam = hud.cam != null ? hud.cam.GetComponent<Camera>() : Camera.main;
            int n = 0;
            _placed.Clear();
            if (visible && cam != null && h.Started && me != null)
            {
                Vector3 fire = h.FirePosition + Vector3.up * 1.5f;
                if (Vector3.Distance(me.Position, fire) > 25f) Place(GetMarker(n++), cam, me, fire, "모닥불", FireOrange);
                if (h.bell != null && h.BellAge < 12f) Place(GetMarker(n++), cam, me, h.bell.transform.position + Vector3.up * 2.5f, "종이 울렸다", new Color(1f, 0.9f, 0.4f));
                if (h.Rescue) Place(GetMarker(n++), cam, me, h.rescueCenter + Vector3.up * 3f, "구조 헬기", new Color(0.4f, 1f, 0.5f));
                if (h.altar != null && Holdout.LocalRole == Holdout.Role.Cultist && Vector3.Distance(me.Position, h.altar.transform.position) > 6f)
                    Place(GetMarker(n++), cam, me, h.altar.transform.position + Vector3.up * 1.5f, "제단", CultRed);
            }
            for (int i = n; i < _markers.Count; i++)
            {
                _markers[i].rt.gameObject.SetActive(false);
                _markers[i].label.gameObject.SetActive(false);
            }
        }

        // 월드 → 캔버스 좌표. 카메라 뒤거나 화면 밖이면 가장자리에 (MissionHUD 와 같은 규칙)
        void Place(Marker mk, Camera cam, Survivor me, Vector3 world, string name, Color color)
        {
            mk.rt.gameObject.SetActive(true);
            mk.label.gameObject.SetActive(true);
            Vector2 size = _root.rect.size;
            Vector3 sp = cam.WorldToScreenPoint(world);
            bool behind = sp.z < 0f;
            if (behind) sp = new Vector3(Screen.width - sp.x, Screen.height - sp.y, -sp.z);
            Vector2 local = new Vector2(sp.x / Screen.width * size.x - size.x * 0.5f, sp.y / Screen.height * size.y - size.y * 0.5f);
            float mx = size.x * 0.5f - 60f, my = size.y * 0.5f - 70f;
            bool off = behind || Mathf.Abs(local.x) > mx || Mathf.Abs(local.y) > my;
            if (off)
            {
                if (behind && local.y > -my) local.y = -my;
                float k = Mathf.Min(mx / Mathf.Max(0.001f, Mathf.Abs(local.x)), my / Mathf.Max(0.001f, Mathf.Abs(local.y)));
                local *= Mathf.Min(1f, k);
            }
            // 위쪽 시계·모닥불 글자(가운데 위 ~150px)와 겹치지 않게
            if (Mathf.Abs(local.x) < 320f) local.y = Mathf.Min(local.y, size.y * 0.5f - 175f);
            // 다른 마커와 겹치면(이름표 폭) 겹치지 않을 때까지 옆으로
            for (int pass = 0; pass < 6; pass++)
            {
                bool moved = false;
                foreach (Vector2 q in _placed)
                    if (Mathf.Abs(q.x - local.x) < 150f && Mathf.Abs(q.y - local.y) < 60f)
                    {
                        local.x = q.x + (local.x >= q.x ? 150f : -150f);
                        moved = true;
                    }
                if (!moved) break;
            }
            _placed.Add(local);
            float dist = Vector3.Distance(me.Position, world);
            float alpha = off ? 0.75f : 1f;
            mk.rt.anchoredPosition = local;
            mk.icon.color = new Color(color.r, color.g, color.b, alpha);
            mk.label.rectTransform.anchoredPosition = local + new Vector2(0f, -40f);
            mk.label.color = new Color(1f, 1f, 1f, alpha);
            mk.label.text = $"{name}\n{Mathf.RoundToInt(dist)}m";
        }

        // ---------------- 시체 조사 ----------------

        void UpdateInspect(Holdout h, Survivor me)
        {
            if (Time.time < _inspectUntil) return;
            _inspect.text = "";
            if (me == null || !me.IsAlive || !h.Started || PauseMenu.BlocksInput) return;
            Interactor it = me.Interactor;
            if (it != null && (it.Focus != null || it.IsHolding)) return;
            Survivor body = LookedAtBody(me);
            if (body == null) return;
            _inspect.text = $"[{GameInput.KeyName(GameInput.I.Interact)}] {Holdout.NameOf(body)}의 시체 조사";
            if (!GameInput.I.Pressed(GameInput.I.Interact)) return;
            string cause = h.Deaths.TryGetValue(body.Slot, out string c) ? c : "알 수 없음";
            _inspect.text = $"{Holdout.NameOf(body)}\n사인: {cause}";
            _inspectUntil = Time.time + 6f;
        }

        static Survivor LookedAtBody(Survivor me)
        {
            Transform cam = HUD.I != null && HUD.I.cam != null ? HUD.I.cam.transform : null;
            Vector3 fwd = cam != null ? cam.forward : me.transform.forward;
            fwd.y = 0f;
            fwd.Normalize();
            Survivor best = null;
            float bestD = 2.6f * 2.6f;
            foreach (Survivor s in Survivor.All)
            {
                if (s == me || s.IsAlive) continue;
                Vector3 d = s.Position - me.Position;
                if (Mathf.Abs(d.y) > 1.5f) continue;
                d.y = 0f;
                float dist = d.sqrMagnitude;
                if (dist > bestD || (dist > 0.25f && Vector3.Dot(d.normalized, fwd) < 0.5f)) continue;
                bestD = dist;
                best = s;
            }
            return best;
        }

        // ---------------- SurvivorHUD 의 가운데 큰 글씨 ----------------

        public static bool Overlay(Survivor me, out string big, out string sub)
        {
            big = sub = null;
            Holdout h = Holdout.I;
            if (h == null) return false;
            GameFlow flow = GameFlow.I;
            if (h.Ended || (flow != null && flow.IsGameOver))
            {
                big = h.Winner == 1 ? "생존자 승리!" : h.Winner == 2 ? "컬티스트 승리!" : "아무도 살아남지 못했다";
                var cults = new List<string>();
                foreach (Survivor s in Survivor.All)
                    if (h.RevealedCultist(s.Slot)) cults.Add(Holdout.NameOf(s));
                string mine = me != null ? (h.RevealedCultist(me.Slot) ? "당신은 컬티스트였다" : "당신은 생존자였다") + (h.Escaped(me.Slot) ? " · 탈출" : "") + " · " : "";
                int sec = flow != null ? Mathf.CeilToInt(flow.RestartIn) : 0;
                sub = $"{mine}컬티스트: {(cults.Count > 0 ? string.Join(", ", cults) : "없음")} · {sec}초 후 {(h.FromLobby ? "전진 기지로" : "새 경기")}";
                return true;
            }
            if (!h.Started && Time.timeSinceLevelLoad < 6f)
            {
                big = "모닥불";
                sub = $"{h.mapName} · 숨은 역할 생존";
                return true;
            }
            if (h.Started && h.Elapsed < 7f && Holdout.LocalRole != Holdout.Role.Unknown)
            {
                bool cult = Holdout.LocalRole == Holdout.Role.Cultist;
                big = cult ? "당신은 컬티스트" : "당신은 생존자";
                sub = cult
                    ? "들키지 말고 생존자를 모두 쓰러뜨려라 · 숲속 제단에서 젖은 장작(불을 몰래 죽인다)과 미끼를 얻는다 · 다른 컬티스트가 누군지는 모른다"
                    : $"모닥불을 지키며 {h.days}일을 버텨라 · 장작은 나무를 근접무기로 베어 얻는다 · 이 중 {h.CultistCount}명이 컬티스트다";
                return true;
            }
            if (me != null && !me.IsAlive && h.Started)
            {
                big = "쓰러졌다";
                var pc = me.GetComponent<PlayerController>();
                string watch = pc != null && pc.Spectating != null ? $"관전 중: {Holdout.NameOf(pc.Spectating)} · " : "";
                sub = $"{watch}역할은 경기가 끝나면 공개된다";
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
