using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace L4D
{
    // PVP 처치 피드 (데스매치·라운드전): 모드 컨트롤러(서버)가 사망마다 Raise → 각 피어의 HUD 가 KillFeedView 로 그린다.
    //   cause: 0 = 생존자 처치, 1 = 환경(추위 등), 2 = 감염자, 3 = 기타(자살·낙사 등), 4 = 다운 (팀 라운드전 — 죽은 게 아님)
    public static class PvpFeed
    {
        public struct Kill
        {
            public int killer, victim, weapon, cause, alive;
            public bool headshot;
        }

        public static event Action<Kill> Killed;

        // 처치 무기 번호: 투척물(폭발·불) 피해면 투척물, 아니면 처치자가 그때 든 무기 (-1 = 없음)
        public static int WeaponCode(Survivor killer, in DamageInfo info)
        {
            int t = Throwables.FeedCode(info);
            if (t >= 0) return t;
            return killer != null && killer.Weapons != null && killer.Weapons.Current != null && GameDatabase.I != null
                ? GameDatabase.I.IndexOf(killer.Weapons.Current.data) : -1;
        }

        // 피드에 쓸 무기 이름
        public static string WeaponName(int code)
        {
            if (code >= Throwables.FeedBase) return Throwables.Name((ThrowableType)(code - Throwables.FeedBase));
            WeaponData w = GameDatabase.I != null ? GameDatabase.I.WeaponAt(code) : null;
            return w != null ? w.displayName : null;
        }

        public static void Raise(int killer, int victim, int weapon, bool headshot, int cause, int alive) =>
            Killed?.Invoke(new Kill { killer = killer, victim = victim, weapon = weapon, headshot = headshot, cause = cause, alive = alive });

        // 화면에 보일 이름: 플레이어면 닉네임, 봇이면 캐릭터 이름 (봇)
        // 살아 있는 생존자 수
        public static int AliveCount
        {
            get
            {
                int n = 0;
                foreach (Survivor s in Survivor.All)
                    if (s.IsAlive) n++;
                return n;
            }
        }

        public static string NameOf(Survivor s) =>
            s == null ? "?" : s.IsBot ? $"{s.displayName}(봇)" : string.IsNullOrEmpty(s.PlayerName) ? s.displayName : s.PlayerName;

        // 이름 색: 나 = 금색, 팀전 = 팀 색, 아니면 슬롯 색
        public static Color ColorOf(Survivor s)
        {
            if (s == null) return Color.white;
            if (s == Survivor.Local) return new Color(1f, 0.82f, 0.3f);
            Color c = GameRules.Teams ? GameRules.TeamColors[GameRules.TeamOf(s.Slot)] : s.color;
            return Color.Lerp(c, Color.white, 0.3f);
        }

        public static string Colored(Survivor s) => $"<color=#{ColorUtility.ToHtmlStringRGB(ColorOf(s))}>{NameOf(s)}</color>";
    }

    // 처치 피드 화면 (오른쪽 정렬 줄 몇 개, 8초 뒤 흐려짐). HUD 컴포넌트가 만들고 매 프레임 Update, 사라질 때 Dispose
    public class KillFeedView
    {
        const float Seconds = 8f;

        struct Line
        {
            public string text;
            public float time;
        }

        readonly Text[] _texts;
        readonly List<Line> _lines = new List<Line>();
        readonly bool _aliveInToast;

        // topRight = HUD 루트 오른쪽 위 기준 첫 줄 자리 / aliveInToast = 내 처치 알림에 "남은 생존자"
        public KillFeedView(HUD hud, Vector2 topRight, int lines, bool aliveInToast)
        {
            _aliveInToast = aliveInToast;
            _texts = new Text[lines];
            for (int i = 0; i < lines; i++)
            {
                Text t = hud.Txt("KillFeed", hud.Root, new Vector2(1f, 1f), topRight + new Vector2(0f, -i * 26f), new Vector2(560f, 26f), 19, TextAnchor.UpperRight, Color.white, HUD.Weight.Title);
                t.rectTransform.pivot = new Vector2(1f, 1f);
                t.supportRichText = true;
                t.gameObject.AddComponent<Shadow>().effectColor = new Color(0f, 0f, 0f, 0.75f);
                _texts[i] = t;
            }
            PvpFeed.Killed += OnKilled;
        }

        public void Dispose() => PvpFeed.Killed -= OnKilled;

        // 첫 줄 자리 옮기기 (위 패널 높이가 바뀔 때)
        public void SetTop(Vector2 topRight)
        {
            for (int i = 0; i < _texts.Length; i++) _texts[i].rectTransform.anchoredPosition = topRight + new Vector2(0f, -i * 26f);
        }

        void OnKilled(PvpFeed.Kill k)
        {
            Survivor killer = k.killer >= 0 ? Survivor.BySlot(k.killer) : null;
            Survivor victim = Survivor.BySlot(k.victim);
            string v = PvpFeed.Colored(victim);
            string line;
            bool down = k.cause == 4;
            string downTag = down ? "  <color=#ffb36b>다운</color>" : "";
            if (killer != null)
            {
                string w = PvpFeed.WeaponName(k.weapon);
                line = $"{PvpFeed.Colored(killer)}  {(down ? "▹" : "▸")}  {v}{(w != null ? $"  <color=#bbbbbb>[{w}{(k.headshot ? " · 헤드샷" : "")}]</color>" : "")}{downTag}";
            }
            else line = down ? $"{v}{downTag}" : $"{v}  <color=#9fc8ff>— {(k.cause == 1 ? "추위" : k.cause == 2 ? "감염자" : "사망")}</color>";
            _lines.Insert(0, new Line { text = line, time = Time.time });
            if (_lines.Count > _texts.Length) _lines.RemoveAt(_lines.Count - 1);

            Survivor me = Survivor.Local;
            if (me != null && killer == me && HUD.I != null && down)
                HUD.I.Toast($"다운! {PvpFeed.NameOf(victim)} · 마무리하거나 소생을 막으세요", 2f);
            else if (me != null && killer == me && HUD.I != null)
                HUD.I.Toast(_aliveInToast ? $"처치! {PvpFeed.NameOf(victim)} · 남은 생존자 {k.alive}명" : $"처치! {PvpFeed.NameOf(victim)}{(k.headshot ? " (헤드샷)" : "")}", 2.5f);
        }

        public void Update()
        {
            for (int i = 0; i < _texts.Length; i++)
            {
                bool on = i < _lines.Count && Time.time - _lines[i].time < Seconds;
                _texts[i].enabled = on;
                if (!on) continue;
                _texts[i].text = _lines[i].text;
                float age = Time.time - _lines[i].time;
                _texts[i].color = new Color(1f, 1f, 1f, Mathf.Clamp01((Seconds - age) / 1.5f));
            }
        }
    }
}
