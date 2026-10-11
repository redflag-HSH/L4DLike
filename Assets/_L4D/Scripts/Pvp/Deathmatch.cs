using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // PVP 데스매치 (2026-10-10): 팀전(알파 = 슬롯 0·2 / 브라보 = 1·3, 2:2) 또는 개인전, 죽으면 몇 초 뒤 부활.
    //   경기: 팀 스폰 → 카운트다운(startDelay, 휴전) → 목표 처치 수(팀전 = 팀 합계) 또는 제한 시간 → 승자 → GameFlow.End → 같은 씬 재시작
    //   부활: respawnDelay 뒤 자기 팀 진영(개인전 = 맵 곳곳) 중 적에게서 가장 먼·안 보이는 지점, 체력·아이템·장비 초기화, 권총 + 무작위 주무기, 잠깐 보호
    //   방식(팀/개인)은 호스트가 고른 게임 번호(GameScenes.Chosen 8/9)로 — 씬을 바로 실행하면 인스펙터 기본값(teams)
    // 네트워크: 씬에 하나 (in-scene NetworkObject). 진행은 서버, 상태(DmNet: 방식·처치/사망·시각·부활 시각·승자)는 NV, 처치 피드는 KillRpc.
    //   표현(점수판·미니맵·팀원 표시·결과)은 DeathmatchHUD
    public class Deathmatch : NetBehaviour
    {
        public static Deathmatch I { get; private set; }

        [Header("Mode")]
        [Tooltip("씬을 바로 실행했을 때 방식 (메뉴에서 고르면 그 번호대로)")]
        public bool teams = true;
        public int teamScoreLimit = 25;
        public int ffaScoreLimit = 15;
        [Tooltip("제한 시간 (초)")]
        public float timeLimit = 480f;
        [Tooltip("시작 카운트다운 (휴전, 초)")]
        public float startDelay = 5f;
        public float respawnDelay = 4f;
        [Tooltip("부활 직후 다른 생존자의 공격을 받지 않는 시간 (초)")]
        public float spawnProtection = 2.5f;
        [Range(0f, 1f)] public float friendlyFire = 0f;
        public float pvpDamageScale = 1f;
        public float headshotScale = 2f;
        [Tooltip("부활 때 받는 주무기 (무작위) + 권총")]
        public WeaponData[] primaries = new WeaponData[0];

        [Header("Spawns")]
        public Transform[] teamSpawnsA = new Transform[0];
        public Transform[] teamSpawnsB = new Transform[0];
        public Transform[] ffaSpawns = new Transform[0];
        [Tooltip("봇이 돌아다닐 지점")]
        public Transform[] roamPoints = new Transform[0];

        [Header("Map")]
        public string mapName = "화물 야적장";
        public Texture2D minimap;
        public Vector2 mapMin = new Vector2(-44f, -44f);
        public float mapSize = 88f;

        readonly NetworkVariable<DmNet> _state = new NetworkVariable<DmNet>(DmNet.Empty, Everyone, ServerWrite);

        bool _started, _ended;
        int[] _initialOrder;

        // ---------------- Queries (모든 피어) ----------------

        public bool Teams => _state.Value.teams;
        public int ScoreLimit => Teams ? teamScoreLimit : ffaScoreLimit;
        public bool Started => _state.Value.startAt > 0f;
        public bool InCountdown => !Started || Net.Now < _state.Value.startAt;
        public float CountdownLeft => Started ? Mathf.Max(0f, _state.Value.startAt - Net.Now) : startDelay;
        public float TimeLeft => Started ? Mathf.Clamp(_state.Value.endAt - Net.Now, 0f, timeLimit) : timeLimit;
        public int Winner => _state.Value.winner;
        public bool Over => _state.Value.winner != -1;
        public string ModeName => Teams ? "팀 데스매치" : "개인 데스매치";

        // 로비에서 시작한 경기 (끝나면 로비로 — 클라이언트도 알 수 있게 복제)
        public bool FromLobby => _state.Value.lobby != 0;
        // 빈자리를 봇으로 채우는가 (false = 사람만 — GameFlow 가 빈 슬롯을 스폰하지 않고, 나간 사람의 생존자는 지운다)
        public bool Bots => _state.Value.bots != 0;

        public int Kills(int slot)
        {
            return SlotBytes.Get(_state.Value.kills, slot);
        }

        public int Deaths(int slot)
        {
            return SlotBytes.Get(_state.Value.deaths, slot);
        }

        // 부활까지 남은 초 (살아 있으면 0)
        public float RespawnIn(int slot)
        {
            float r = RespawnAt(_state.Value, slot);
            return r > 0f ? Mathf.Max(0f, r - Net.Now) : 0f;
        }

        public int TeamScore(int team)
        {
            int n = 0;
            for (int slot = 0; slot < Net.MaxSlots; slot++)
                if (GameRules.TeamOf(slot) == team) n += Kills(slot);
            return n;
        }

        // 개인전 순위 (처치 많은 순, 같으면 사망 적은 순)
        public List<Survivor> Ranking()
        {
            var list = new List<Survivor>(Survivor.All);
            list.Sort((a, b) =>
            {
                int k = Kills(b.Slot).CompareTo(Kills(a.Slot));
                return k != 0 ? k : Deaths(a.Slot).CompareTo(Deaths(b.Slot));
            });
            return list;
        }

        // ---------------- Lifecycle ----------------

        void Awake()
        {
            I = this;
            if (Net.IsAuthority)
            {
                if (GameScenes.IsTeamDeathmatch(GameScenes.Chosen)) teams = true;
                else if (GameScenes.Chosen == GameScenes.FreeForAllIndex) teams = false;
                Campaign.Reset(); // 캠페인과 별개 (생존자 스폰 전, 서버)
                // 로비에서 정한 팀 배정 (아니면 기본: 슬롯 1·3 = 브라보)
                byte bravo = PvpMatch.FromLobby ? PvpMatch.BravoMask : GameRules.DefaultBravoMask;
                GameRules.BravoMask = bravo;
                // 빈자리 봇 (로비에서 끌 수 있다 — 끄면 GameFlow 가 사람 슬롯만 스폰)
                bool bots = !PvpMatch.FromLobby || PvpMatch.Bots;
                _state.Value = new DmNet { teams = teams, winner = -1, bravo = bravo, lobby = (byte)(PvpMatch.FromLobby ? 1 : 0), bots = (byte)(bots ? 1 : 0) };
            }
            GameRules.Pvp = true;
            GameRules.Teams = teams;
            GameRules.Truce = true;
            GameRules.PvpFriendlyFire = friendlyFire;
            GameRules.PvpDamageScale = pvpDamageScale;
            GameRules.PvpHeadshotScale = headshotScale;
            GameRules.RoamPoints.Clear();
            foreach (Transform t in roamPoints)
                if (t != null) GameRules.RoamPoints.Add(t.position);
        }

        void Start()
        {
            if (Auth) SurvivorHealth.ServerKilled += OnServerKilled;
        }

        public override void OnDestroy()
        {
            SurvivorHealth.ServerKilled -= OnServerKilled;
            if (I == this)
            {
                I = null;
                GameRules.Reset();
            }
            base.OnDestroy();
        }

        void Update()
        {
            GameRules.Teams = Teams;
            GameRules.BravoMask = _state.Value.bravo;
            GameRules.Truce = InCountdown;
            if (!Auth) return;
            if (!_started)
            {
                if (GameFlow.I != null && GameFlow.I.TeamSpawned) StartMatch();
                return;
            }
            if (_ended) return;
            ServerRespawns();
            ServerCheckEnd();
        }

        // ---------------- Server: match ----------------

        // GameFlow.SpawnTeam 이 슬롯마다 부른다 (서버, 스폰 전): 팀전 = 자기 진영, 개인전 = 서로 먼 지점
        public void SpawnPose(int slot, ref Vector3 position, ref Quaternion rotation)
        {
            Transform t;
            if (teams)
            {
                int team = GameRules.TeamOf(slot);
                Transform[] pts = team == 0 ? teamSpawnsA : teamSpawnsB;
                if (pts.Length == 0) return;
                // 같은 팀 안에서 몇 번째 슬롯인가 (로비에서 팀을 바꾸면 슬롯 번호와 상관없다)
                int rank = 0;
                for (int s = 0; s < slot; s++)
                    if (GameRules.TeamOf(s) == team) rank++;
                t = pts[rank % pts.Length];
            }
            else
            {
                if (ffaSpawns.Length == 0) return;
                _initialOrder ??= SpreadOrder(Net.MaxSlots);
                t = ffaSpawns[_initialOrder[slot % _initialOrder.Length]];
            }
            if (t == null) return;
            position = t.position;
            rotation = t.rotation;
        }

        // 첫 배치: 무작위 시작 + 매번 가장 먼 3곳 중 무작위
        int[] SpreadOrder(int n)
        {
            var chosen = new List<int> { Random.Range(0, ffaSpawns.Length) };
            var scores = new List<(float d, int i)>();
            while (chosen.Count < n && chosen.Count < ffaSpawns.Length)
            {
                scores.Clear();
                for (int i = 0; i < ffaSpawns.Length; i++)
                {
                    if (chosen.Contains(i)) continue;
                    float best = float.MaxValue;
                    foreach (int c in chosen) best = Mathf.Min(best, Vector3.Distance(ffaSpawns[i].position, ffaSpawns[c].position));
                    scores.Add((best, i));
                }
                scores.Sort((a, b) => b.d.CompareTo(a.d));
                chosen.Add(scores[Random.Range(0, Mathf.Min(3, scores.Count))].i);
            }
            while (chosen.Count < n) chosen.Add(chosen[chosen.Count % chosen.Count]);
            return chosen.ToArray();
        }

        public WeaponData RollPrimary() => primaries.Length > 0 ? primaries[Random.Range(0, primaries.Length)] : null;

        void StartMatch()
        {
            _started = true;
            DmNet s = _state.Value;
            s.startAt = Net.Now + startDelay;
            s.endAt = s.startAt + timeLimit;
            _state.Value = s;
            NetFx.Toast(Teams
                ? $"팀 데스매치 · 알파({TeamMembers(0)}) vs 브라보({TeamMembers(1)}) · 먼저 {teamScoreLimit}킬"
                : $"개인 데스매치 · 먼저 {ffaScoreLimit}킬", 5f);
            Debug.Log($"[L4D] {ModeName} 시작 ({GameFlow.Describe()})");
        }

        // 경기 중에 들어와 새로 스폰된 생존자 (봇을 끈 빈자리, 서버): 부활 보호
        public void OnLateJoin(Survivor s)
        {
            if (s != null && s.SurvivorHealth != null) s.SurvivorHealth.ProtectedUntil = Net.Now + spawnProtection;
        }

        static string TeamMembers(int team)
        {
            var names = new List<string>();
            foreach (Survivor s in Survivor.All)
                if (GameRules.TeamOf(s.Slot) == team) names.Add(PvpFeed.NameOf(s));
            return string.Join("·", names);
        }

        void OnServerKilled(SurvivorHealth health, DamageInfo info)
        {
            var victim = health.GetComponent<Survivor>();
            if (victim == null || _ended) return;
            Survivor killer = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            bool scored = killer != null && GameRules.Enemies(killer, victim);
            DmNet s = _state.Value;
            Add(ref s, victim.Slot, 0, 1);
            if (scored) Add(ref s, killer.Slot, 1, 0);
            SetRespawn(ref s, victim.Slot, Net.Now + respawnDelay);
            _state.Value = s;
            int weapon = scored && killer.Weapons != null && killer.Weapons.Current != null && GameDatabase.I != null
                ? GameDatabase.I.IndexOf(killer.Weapons.Current.data) : -1;
            int killerSlot = scored ? killer.Slot : -1;
            int cause = scored ? 0 : info.attackerTeam == Team.Infected ? 2 : 3;
            PvpFeed.Raise(killerSlot, victim.Slot, weapon, info.headshot, cause, BattleRoyale.AliveCount);
            if (IsSpawned && Net.IsOnline) KillRpc((sbyte)killerSlot, (sbyte)victim.Slot, (sbyte)weapon, info.headshot, (byte)cause);
        }

        [Rpc(SendTo.NotServer)]
        void KillRpc(sbyte killer, sbyte victim, sbyte weapon, bool headshot, byte cause) => PvpFeed.Raise(killer, victim, weapon, headshot, cause, 0);

        void ServerRespawns()
        {
            DmNet s = _state.Value;
            bool dirty = false;
            foreach (Survivor sv in Survivor.All)
            {
                if (sv.IsAlive) continue;
                float at = RespawnAt(s, sv.Slot);
                if (at <= 0f)
                {
                    // 기록 없이 죽은 경우 (이벤트 전에 죽음 등) — 지금부터 센다
                    SetRespawn(ref s, sv.Slot, Net.Now + respawnDelay);
                    dirty = true;
                    continue;
                }
                if (Net.Now < at) continue;
                Respawn(sv);
                SetRespawn(ref s, sv.Slot, 0f);
                dirty = true;
            }
            if (dirty) _state.Value = s;
        }

        // 부활: 지점 → 순간이동(방향 포함) → 체력·아이템·장비 초기화 → 보호 → 권총 + 무작위 주무기
        void Respawn(Survivor sv)
        {
            Transform t = PickRespawn(sv);
            if (t != null) sv.Motor.Teleport(t.position + Vector3.up * 0.05f, t.eulerAngles.y);
            SurvivorHealth h = sv.SurvivorHealth;
            h.ResetHealth();
            h.ProtectedUntil = Net.Now + spawnProtection;
            if (sv.Items != null) sv.Items.ServerClear();
            if (sv.Inventory != null) sv.Inventory.Clear();
            sv.Weapons.ResetLoadout(RollPrimary());
        }

        // 적(살아 있는)에게서 가장 먼 지점, 적 눈에 보이면 크게 감점, 위 2곳 중 무작위.
        // 팀전은 자기 진영을 먼저(+15) 고르되 맵 곳곳의 지점도 후보 — 적이 진영에 들어와 있으면 다른 곳에서 부활한다 (진영 학살 방지)
        Transform PickRespawn(Survivor sv)
        {
            var pts = new List<(Transform t, float bonus)>();
            if (Teams)
                foreach (Transform t in GameRules.TeamOf(sv.Slot) == 0 ? teamSpawnsA : teamSpawnsB) pts.Add((t, 15f));
            foreach (Transform t in ffaSpawns) pts.Add((t, 0f));
            if (pts.Count == 0) return null;
            var scored = new List<(float s, Transform t)>();
            foreach ((Transform t, float bonus) in pts)
            {
                if (t == null) continue;
                float min = 999f;
                bool seen = false;
                foreach (Survivor e in Survivor.All)
                {
                    if (e == sv || !e.IsAlive || !GameRules.Enemies(sv, e)) continue;
                    min = Mathf.Min(min, Vector3.Distance(e.Position, t.position));
                    if (!seen && PhysicsUtil.HasLineOfSight(e.HeadPosition, t.position + Vector3.up * 1.4f)) seen = true;
                }
                scored.Add((min + bonus - (seen ? 40f : 0f) - (min < 12f ? 30f : 0f), t));
            }
            scored.Sort((a, b) => b.s.CompareTo(a.s));
            return scored[Random.Range(0, Mathf.Min(2, scored.Count))].t;
        }

        void ServerCheckEnd()
        {
            if (GameFlow.I == null || GameFlow.I.IsGameOver || !Started) return;
            int winner = -1;
            bool timeUp = Net.Now >= _state.Value.endAt;
            if (Teams)
            {
                int a = TeamScore(0), b = TeamScore(1);
                if (a >= teamScoreLimit || b >= teamScoreLimit || timeUp) winner = a > b ? 0 : b > a ? 1 : -2;
            }
            else
            {
                List<Survivor> rank = Ranking();
                int top = rank.Count > 0 ? Kills(rank[0].Slot) : 0;
                if (top >= ffaScoreLimit || timeUp)
                    winner = rank.Count > 1 && Kills(rank[1].Slot) == top ? -2 : rank.Count > 0 ? rank[0].Slot : -2;
            }
            if (winner == -1) return;
            _ended = true;
            DmNet s = _state.Value;
            s.winner = (sbyte)winner;
            _state.Value = s;
            string msg = winner == -2 ? "무승부!"
                : Teams ? $"{GameRules.TeamNames[winner]} 팀 승리! ({TeamScore(0)} : {TeamScore(1)})"
                : $"{PvpFeed.NameOf(Survivor.BySlot(winner))} 우승! ({Kills(winner)}킬)";
            NetFx.Toast(msg, 6f);
            NetFx.Stinger(Sfx.Bank != null ? Sfx.Bank.stingerVictory : null, 0.9f, true);
            Debug.Log($"[L4D] {ModeName} 종료: {msg}");
            PvpMatch.LastResult = $"{ModeName} · {mapName} · {msg}\n{Board()}";
            GameFlow.I.End(winner != -2);
        }

        // 로비에 보일 순위표 (처치 많은 순)
        string Board()
        {
            var sb = new System.Text.StringBuilder();
            int n = 1;
            foreach (Survivor s in Ranking())
            {
                string team = Teams ? $" [{GameRules.TeamNames[GameRules.TeamOf(s.Slot)]}]" : "";
                sb.Append($"{n++}. {PvpFeed.NameOf(s)}{team} — {Kills(s.Slot)}킬 {Deaths(s.Slot)}데스\n");
            }
            return sb.ToString().TrimEnd();
        }

        static float RespawnAt(in DmNet s, int slot) => slot switch
        {
            0 => s.r0, 1 => s.r1, 2 => s.r2, 3 => s.r3, 4 => s.r4, 5 => s.r5, 6 => s.r6, 7 => s.r7, _ => 0f,
        };

        static void SetRespawn(ref DmNet s, int slot, float at)
        {
            switch (slot)
            {
                case 0: s.r0 = at; break;
                case 1: s.r1 = at; break;
                case 2: s.r2 = at; break;
                case 3: s.r3 = at; break;
                case 4: s.r4 = at; break;
                case 5: s.r5 = at; break;
                case 6: s.r6 = at; break;
                case 7: s.r7 = at; break;
            }
        }

        static void Add(ref DmNet s, int slot, int kills, int deaths)
        {
            s.kills = SlotBytes.Add(s.kills, slot, kills);
            s.deaths = SlotBytes.Add(s.deaths, slot, deaths);
        }

        // ---------------- Dev (서버) ----------------

        // 방식 바꾸기 + 점수·시간 초기화 (모두 부활 지점으로)
        public string DevSetMode(bool teamMode)
        {
            if (!Auth) return "server only";
            teams = teamMode;
            var s = new DmNet { teams = teamMode, winner = -1, startAt = Net.Now + startDelay, endAt = Net.Now + startDelay + timeLimit, bravo = _state.Value.bravo, lobby = _state.Value.lobby, bots = _state.Value.bots };
            _state.Value = s;
            _ended = false;
            GameRules.Teams = teamMode;
            foreach (Survivor sv in Survivor.All) Respawn(sv);
            return Describe();
        }

        // 남은 시간을 초로 (끝 판정 시험)
        public string DevTimeLeft(float seconds)
        {
            if (!Auth) return "server only";
            DmNet s = _state.Value;
            s.endAt = Net.Now + seconds;
            _state.Value = s;
            return Describe();
        }

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"{ModeName} countdown={InCountdown}({CountdownLeft:F0}s) timeLeft={TimeLeft:F0}s limit={ScoreLimit} winner={Winner}");
            if (Teams) sb.Append($" 알파={TeamScore(0)} 브라보={TeamScore(1)}");
            foreach (Survivor s in Survivor.All)
                sb.Append($" | {s.displayName}{(s.IsBot ? "(봇)" : "")} t={GameRules.TeamOf(s.Slot)} {(s.IsAlive ? "alive" : $"dead({RespawnIn(s.Slot):F1}s)")} k={Kills(s.Slot)} d={Deaths(s.Slot)} hp={(s.SurvivorHealth != null ? s.SurvivorHealth.Total : 0f):F0}");
            return sb.ToString();
        }
    }
}
