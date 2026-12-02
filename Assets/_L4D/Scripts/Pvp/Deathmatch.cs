using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // PVP 데스매치 (2026-10-10): 팀전(알파 = 슬롯 0·2 / 브라보 = 1·3, 2:2) 또는 개인전, 죽으면 몇 초 뒤 부활.
    //   경기: 팀 스폰 → 카운트다운(startDelay, 휴전) → 목표 처치 수(팀전 = 팀 합계) 또는 제한 시간 → 승자 → GameFlow.End → 같은 씬 재시작
    //   부활: respawnDelay 뒤 자기 팀 진영(개인전 = 맵 곳곳) 중 적에게서 가장 먼·안 보이는 지점, 체력·아이템·장비 초기화, 권총 + 무작위 주무기, 잠깐 보호
    //   방식(팀/개인)은 호스트가 고른 게임 번호(GameScenes.Chosen 8/9)로 — 씬을 바로 실행하면 인스펙터 기본값(teams)
    // 팀 라운드전 (2026-10-13, 게임 번호 12 = rounds): 같은 맵·진영. 라운드 안에선 부활 없음 — 준비(roundPrep, 휴전) → 라운드(roundTime) →
    //   한 팀이 전멸하면 다른 팀 승리 (시간이 끝나면 생존 인원 → 남은 체력 합 → 무승부) → 결과(roundResultTime, 휴전) → 모두 진영에서 새 장비로 다음 라운드
    //   (줍기도 처음 상태로 — Interactable.RestockAll). 먼저 roundsToWin 승 또는 maxRounds 를 다 하면 승리가 많은 팀. 도중에 들어온 사람은 그 라운드를 관전
    //   다운 (2026-10-13, roundDowns): 체력 0 이면 바로 죽지 않고 다운 — 팀원이 소생(E 홀드), 적이 마무리, downHealth 를 downBleed 로 출혈.
    //   라운드 승패는 서 있는 생존자 수로 (한 팀이 모두 다운·사망이면 패배), 출혈사는 다운시킨 적에게 처치
    // 네트워크: 씬에 하나 (in-scene NetworkObject). 진행은 서버, 상태(DmNet: 방식·처치/사망·시각·부활 시각·승자)는 NV, 처치 피드는 KillRpc.
    //   표현(점수판·미니맵·팀원 표시·결과)은 DeathmatchHUD
    public class Deathmatch : NetBehaviour
    {
        public static Deathmatch I { get; private set; }

        [Header("Mode")]
        [Tooltip("씬을 바로 실행했을 때 방식 (메뉴에서 고르면 그 번호대로)")]
        public bool teams = true;
        [Tooltip("씬을 바로 실행했을 때 팀 라운드전으로 (메뉴에서 고르면 그 번호대로)")]
        public bool rounds;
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
        [Tooltip("시작·부활·새 라운드마다 투척물 하나 (수류탄·연막탄·화염병 중 무작위)")]
        public bool giveThrowable = true;

        [Header("Rounds (팀 라운드전)")]
        [Tooltip("이만큼 라운드를 먼저 이긴 팀이 승리")]
        public int roundsToWin = 5;
        [Tooltip("최대 라운드 (다 하면 승리가 많은 팀, 같으면 무승부)")]
        public int maxRounds = 9;
        [Tooltip("라운드 제한 시간 (초)")]
        public float roundTime = 100f;
        [Tooltip("라운드 전 준비 (휴전, 초) — 첫 라운드는 startDelay")]
        public float roundPrep = 5f;
        [Tooltip("라운드 결과를 보여 주는 시간 (휴전, 초)")]
        public float roundResultTime = 4f;
        [Tooltip("라운드전에서 체력 0 이면 다운 (팀원이 소생, 적이 마무리) — 끄면 바로 사망")]
        public bool roundDowns = true;
        [Tooltip("다운 체력 (적이 마무리하는 데 드는 피해)")]
        public float downHealth = 100f;
        [Tooltip("다운 중 초당 출혈 (downHealth / downBleed 초 뒤 출혈사)")]
        public float downBleed = 4f;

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
        public bool Rounds => _state.Value.rounds != 0;
        public int ScoreLimit => Rounds ? roundsToWin : Teams ? teamScoreLimit : ffaScoreLimit;
        public bool Started => _state.Value.startAt > 0f;
        public bool InCountdown => !Started || Net.Now < _state.Value.startAt;
        public float CountdownLeft => Started ? Mathf.Max(0f, _state.Value.startAt - Net.Now) : startDelay;
        public float TimeLeft => Started ? Mathf.Clamp(_state.Value.endAt - Net.Now, 0f, timeLimit) : timeLimit;
        public int Winner => _state.Value.winner;
        public bool Over => _state.Value.winner != -1;
        public string ModeName => Rounds ? "팀 라운드전" : Teams ? "팀 데스매치" : "개인 데스매치";

        // ---- 팀 라운드전 ----
        public int Round => _state.Value.round;
        public int RoundWins(int team) => team == 0 ? _state.Value.winsA : _state.Value.winsB;
        // 라운드 승자 (-1 진행 중 · 0/1 팀 · -2 무승부) / 이유 (0 섬멸 · 1 생존 인원 · 2 남은 체력 · 3 시간 종료 무승부)
        public int RoundWinner => _state.Value.roundWinner;
        public int RoundCause => _state.Value.roundCause;
        // 준비 중 (첫 라운드는 시작 카운트다운) / 라운드 진행 중 / 결정됨 (결과 보여 주는 중)
        public bool InPrep => Rounds && Started && Net.Now < _state.Value.roundStart;
        public bool RoundLive => Rounds && Started && Net.Now >= _state.Value.roundStart && _state.Value.roundWinner == -1;
        public bool RoundDecided => Rounds && _state.Value.roundWinner != -1;
        public float PrepLeft => Mathf.Max(0f, _state.Value.roundStart - Net.Now);
        // 남은 라운드 시간 (결정된 라운드는 그 순간에 멈춤)
        public float RoundTimeLeft => Rounds && Started
            ? Mathf.Clamp(_state.Value.roundEnd - (RoundDecided ? _state.Value.roundOverAt : Net.Now), 0f, roundTime) : roundTime;
        public float NextRoundIn => RoundDecided ? Mathf.Max(0f, _state.Value.roundOverAt + roundResultTime - Net.Now) : 0f;

        // 서 있는 생존자 (살아 있고 다운 아님) — 라운드 승패·남은 인원의 기준
        public static bool Standing(Survivor s) => s != null && s.IsAlive && !s.IsIncapacitated;

        // 팀의 서 있는 생존자 수 / 다운된 수 / 전체 수 / 서 있는 생존자의 체력 합
        public int AliveIn(int team)
        {
            int n = 0;
            foreach (Survivor s in Survivor.All)
                if (Standing(s) && GameRules.TeamOf(s.Slot) == team) n++;
            return n;
        }

        public int DownedIn(int team)
        {
            int n = 0;
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && s.IsIncapacitated && GameRules.TeamOf(s.Slot) == team) n++;
            return n;
        }

        public int MembersIn(int team)
        {
            int n = 0;
            foreach (Survivor s in Survivor.All)
                if (GameRules.TeamOf(s.Slot) == team) n++;
            return n;
        }

        float HealthIn(int team)
        {
            float hp = 0f;
            foreach (Survivor s in Survivor.All)
                if (Standing(s) && GameRules.TeamOf(s.Slot) == team && s.SurvivorHealth != null) hp += s.SurvivorHealth.Total;
            return hp;
        }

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
                if (GameScenes.IsRounds(GameScenes.Chosen)) rounds = true;
                else if (GameScenes.IsTeamDeathmatch(GameScenes.Chosen)) { teams = true; rounds = false; }
                else if (GameScenes.Chosen == GameScenes.FreeForAllIndex) { teams = false; rounds = false; }
                if (rounds) teams = true; // 라운드전은 팀전만
                GameRules.PvpDowns = rounds && roundDowns;
                Campaign.Reset(); // 캠페인과 별개 (생존자 스폰 전, 서버)
                // 로비에서 정한 팀 배정 (아니면 기본: 슬롯 1·3 = 브라보)
                byte bravo = PvpMatch.FromLobby ? PvpMatch.BravoMask : GameRules.DefaultBravoMask;
                GameRules.BravoMask = bravo;
                // 빈자리 봇 (로비에서 끌 수 있다 — 끄면 GameFlow 가 사람 슬롯만 스폰)
                bool bots = !PvpMatch.FromLobby || PvpMatch.Bots;
                _state.Value = new DmNet { teams = teams, winner = -1, bravo = bravo, lobby = (byte)(PvpMatch.FromLobby ? 1 : 0), bots = (byte)(bots ? 1 : 0), rounds = (byte)(rounds ? 1 : 0), roundWinner = -1 };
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
            if (Auth)
            {
                SurvivorHealth.ServerKilled += OnServerKilled;
                SurvivorHealth.ServerDowned += OnServerDowned;
            }
        }

        public override void OnDestroy()
        {
            SurvivorHealth.ServerKilled -= OnServerKilled;
            SurvivorHealth.ServerDowned -= OnServerDowned;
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
            // 라운드전: 준비·결과 동안도 휴전, 다운 켜기 (복제된 방식 + 씬 값이라 모든 피어가 같다)
            GameRules.Truce = InCountdown || Rounds && !RoundLive;
            GameRules.PvpDowns = Rounds && roundDowns;
            GameRules.PvpDownHealth = downHealth;
            GameRules.PvpDownBleed = downBleed;
            if (!Auth) return;
            if (!_started)
            {
                if (GameFlow.I != null && GameFlow.I.TeamSpawned) StartMatch();
                return;
            }
            if (_ended) return;
            if (Rounds) ServerRounds();
            else
            {
                ServerRespawns();
                ServerCheckEnd();
            }
        }

        // ---------------- Server: match ----------------

        // GameFlow.SpawnTeam 이 슬롯마다 부른다 (서버, 스폰 전): 팀전 = 자기 진영, 개인전 = 서로 먼 지점
        public void SpawnPose(int slot, ref Vector3 position, ref Quaternion rotation)
        {
            Transform t;
            if (teams)
            {
                t = TeamBasePoint(slot);
                if (t == null) return;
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

        // 팀 진영의 그 슬롯 자리 (같은 팀 안에서 몇 번째 슬롯인가 — 로비에서 팀을 바꾸면 슬롯 번호와 상관없다)
        Transform TeamBasePoint(int slot)
        {
            int team = GameRules.TeamOf(slot);
            Transform[] pts = team == 0 ? teamSpawnsA : teamSpawnsB;
            if (pts.Length == 0) return null;
            int rank = 0;
            for (int s = 0; s < slot; s++)
                if (GameRules.TeamOf(s) == team) rank++;
            return pts[rank % pts.Length];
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
            BeginTimers(ref s);
            _state.Value = s;
            NetFx.Toast(Rounds
                ? $"팀 라운드전 · 알파({TeamMembers(0)}) vs 브라보({TeamMembers(1)}) · 먼저 {roundsToWin}승 (최대 {maxRounds}라운드)"
                : Teams
                ? $"팀 데스매치 · 알파({TeamMembers(0)}) vs 브라보({TeamMembers(1)}) · 먼저 {teamScoreLimit}킬"
                : $"개인 데스매치 · 먼저 {ffaScoreLimit}킬", 5f);
            Debug.Log($"[L4D] {ModeName} 시작 ({GameFlow.Describe()})");
        }

        // 경기 시작 시각 (카운트다운 뒤) · 데스매치 제한 시간 / 라운드전 = 1라운드 (준비 = 시작 카운트다운)
        void BeginTimers(ref DmNet s)
        {
            s.startAt = Net.Now + startDelay;
            s.endAt = s.startAt + timeLimit;
            if (s.rounds == 0) return; // 새로 만드는 상태 기준 (DevSetMode 는 아직 _state 에 쓰기 전)
            s.round = 1;
            s.winsA = s.winsB = 0;
            s.roundWinner = -1;
            s.roundCause = 0;
            s.roundStart = s.startAt;
            s.roundEnd = s.roundStart + roundTime;
            s.endAt = s.roundEnd;
        }

        // 경기 중에 들어와 새로 스폰될 생존자 (서버, 스폰 전): 라운드전에서 라운드가 이미 시작됐으면 그 라운드는 쉬고 관전 (다음 라운드에 살아남)
        public void BeforeLateSpawn(Survivor s)
        {
            if (Rounds && Started && !InPrep && s != null && s.SurvivorHealth != null) s.SurvivorHealth.ServerSitOut();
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
            // 다운된 채 죽음 (출혈사 등, 적이 마무리하지 않음): 다운시킨 적에게 처치
            if ((killer == null || !GameRules.Enemies(killer, victim)) && health.DownedBy != null)
            {
                Survivor downer = health.DownedBy.GetComponent<Survivor>();
                if (downer != null && GameRules.Enemies(downer, victim)) killer = downer;
            }
            bool scored = killer != null && GameRules.Enemies(killer, victim);
            DmNet s = _state.Value;
            Add(ref s, victim.Slot, 0, 1);
            if (scored) Add(ref s, killer.Slot, 1, 0);
            if (!Rounds) SetRespawn(ref s, victim.Slot, Net.Now + respawnDelay);
            _state.Value = s;
            int weapon = scored ? PvpFeed.WeaponCode(killer, info) : -1;
            int killerSlot = scored ? killer.Slot : -1;
            int cause = scored ? 0 : info.attackerTeam == Team.Infected ? 2 : 3;
            PvpFeed.Raise(killerSlot, victim.Slot, weapon, info.headshot, cause, PvpFeed.AliveCount);
            if (IsSpawned && Net.IsOnline) KillRpc((sbyte)killerSlot, (sbyte)victim.Slot, (sbyte)weapon, info.headshot, (byte)cause);
        }

        // 다운 (팀 라운드전): 처치 피드에 "다운" 줄 (cause 4 — 점수·사망 기록은 없음)
        void OnServerDowned(SurvivorHealth health, DamageInfo info)
        {
            var victim = health.GetComponent<Survivor>();
            if (victim == null || _ended) return;
            Survivor by = info.attacker != null ? info.attacker.GetComponent<Survivor>() : null;
            bool enemy = by != null && GameRules.Enemies(by, victim);
            int weapon = enemy ? PvpFeed.WeaponCode(by, info) : -1;
            int bySlot = enemy ? by.Slot : -1;
            PvpFeed.Raise(bySlot, victim.Slot, weapon, info.headshot, 4, 0);
            if (IsSpawned && Net.IsOnline) KillRpc((sbyte)bySlot, (sbyte)victim.Slot, (sbyte)weapon, info.headshot, 4);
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
        void Respawn(Survivor sv) => Revive(sv, PickRespawn(sv), spawnProtection);

        void Revive(Survivor sv, Transform t, float protection)
        {
            if (t != null) sv.Motor.Teleport(t.position + Vector3.up * 0.05f, t.eulerAngles.y);
            SurvivorHealth h = sv.SurvivorHealth;
            h.ResetHealth();
            h.ProtectedUntil = Net.Now + protection;
            if (sv.Items != null)
            {
                sv.Items.ServerClear();
                if (giveThrowable) sv.Items.Give(Throwables.RollPvp());
            }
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
            FinishMatch(winner);
        }

        // ---------------- Server: rounds (팀 라운드전) ----------------

        void ServerRounds()
        {
            if (GameFlow.I == null || GameFlow.I.IsGameOver || !Started) return;
            DmNet s = _state.Value;
            if (s.roundWinner != -1)
            {
                // 결과를 보여 준 뒤 다음 라운드
                if (Net.Now >= s.roundOverAt + roundResultTime) NextRound();
                return;
            }
            if (Net.Now < s.roundStart) return; // 준비 중
            int a = AliveIn(0), b = AliveIn(1);
            int winner = -1, cause = 0;
            if (a == 0 || b == 0) winner = a == 0 && b == 0 ? -2 : a > 0 ? 0 : 1;
            else if (Net.Now >= s.roundEnd)
            {
                // 시간 종료: 생존 인원 → 남은 체력 합 → 무승부
                float ha = HealthIn(0), hb = HealthIn(1);
                if (a != b) { winner = a > b ? 0 : 1; cause = 1; }
                else if (Mathf.Abs(ha - hb) >= 1f) { winner = ha > hb ? 0 : 1; cause = 2; }
                else { winner = -2; cause = 3; }
            }
            if (winner != -1) EndRound(winner, cause);
        }

        void EndRound(int winner, int cause)
        {
            DmNet s = _state.Value;
            s.roundWinner = (sbyte)winner;
            s.roundCause = (byte)cause;
            s.roundOverAt = Net.Now;
            if (winner == 0) s.winsA++;
            else if (winner == 1) s.winsB++;
            _state.Value = s;
            string msg = $"라운드 {s.round}: {(winner >= 0 ? $"{GameRules.TeamNames[winner]} 팀 승리" : "무승부")} ({CauseText(cause)})";
            NetFx.Toast($"{msg} · 알파 {s.winsA} : {s.winsB} 브라보", 4f);
            Debug.Log($"[L4D] {msg} — 알파 {s.winsA} : {s.winsB} 브라보");
            // 경기 끝: 한 팀이 먼저 roundsToWin 승, 또는 maxRounds 를 다 하면 승리가 많은 팀
            if (s.winsA >= roundsToWin || s.winsB >= roundsToWin || s.round >= maxRounds)
                FinishMatch(s.winsA > s.winsB ? 0 : s.winsB > s.winsA ? 1 : -2);
        }

        public static string CauseText(int cause) => cause switch
        {
            0 => "섬멸",
            1 => "시간 종료 · 생존 인원",
            2 => "시간 종료 · 남은 체력",
            _ => "시간 종료",
        };

        // 다음 라운드: 줍기를 처음 상태로, 모두 진영에서 체력·장비 초기화 (권총 + 무작위 주무기), 준비 시간 뒤 시작
        void NextRound()
        {
            DmNet s = _state.Value;
            s.round++;
            s.roundWinner = -1;
            s.roundCause = 0;
            s.roundStart = Net.Now + roundPrep;
            s.roundEnd = s.roundStart + roundTime;
            s.endAt = s.roundEnd;
            _state.Value = s;
            Interactable.RestockAll();
            foreach (Survivor sv in new List<Survivor>(Survivor.All)) Revive(sv, TeamBasePoint(sv.Slot), 0f);
            Debug.Log($"[L4D] 라운드 {s.round} 준비 (알파 {s.winsA} : {s.winsB} 브라보)");
        }

        void FinishMatch(int winner)
        {
            _ended = true;
            DmNet s = _state.Value;
            s.winner = (sbyte)winner;
            _state.Value = s;
            string msg = winner == -2 ? "무승부!"
                : Rounds ? $"{GameRules.TeamNames[winner]} 팀 승리! (라운드 {s.winsA} : {s.winsB})"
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

        // 방식 바꾸기 (team | ffa | rounds) + 점수·시간 초기화 (모두 부활 지점 / 라운드전은 진영으로)
        public string DevSetMode(string mode)
        {
            if (!Auth) return "server only";
            rounds = mode == "rounds" || mode == "round";
            teams = rounds || mode != "ffa";
            var s = new DmNet { teams = teams, winner = -1, bravo = _state.Value.bravo, lobby = _state.Value.lobby, bots = _state.Value.bots, rounds = (byte)(rounds ? 1 : 0), roundWinner = -1 };
            BeginTimers(ref s);
            _state.Value = s;
            _ended = false;
            GameRules.Teams = teams;
            foreach (Survivor sv in Survivor.All)
                if (rounds) Revive(sv, TeamBasePoint(sv.Slot), 0f);
                else Respawn(sv);
            return Describe();
        }

        // 남은 시간을 초로 (끝 판정 시험 — 라운드전은 지금 라운드의 남은 시간)
        public string DevTimeLeft(float seconds)
        {
            if (!Auth) return "server only";
            DmNet s = _state.Value;
            s.endAt = Net.Now + seconds;
            if (Rounds) s.roundEnd = s.endAt;
            _state.Value = s;
            return Describe();
        }

        // 라운드 앞당기기: 준비 중 = 바로 시작 / 진행 중 = 지금 시간 종료 / 결과 중 = 바로 다음 라운드
        public string DevRoundSkip()
        {
            if (!Auth || !Rounds) return "not rounds";
            DmNet s = _state.Value;
            if (s.roundWinner != -1) s.roundOverAt = Net.Now - roundResultTime;
            else if (Net.Now < s.roundStart) s.roundStart = Net.Now;
            else s.roundEnd = Net.Now;
            _state.Value = s;
            return Describe();
        }

        // 경기 바로 끝내기 (데스매치 = 시간 0, 라운드전 = 지금 라운드 승리 수로)
        public string DevEndMatch()
        {
            if (!Auth) return "server only";
            if (!Rounds) return DevTimeLeft(0f);
            if (!_ended) FinishMatch(RoundWins(0) > RoundWins(1) ? 0 : RoundWins(1) > RoundWins(0) ? 1 : -2);
            return Describe();
        }

        public string Describe()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append($"{ModeName} countdown={InCountdown}({CountdownLeft:F0}s) timeLeft={TimeLeft:F0}s limit={ScoreLimit} winner={Winner}");
            if (Rounds)
                sb.Append($" round={Round}/{maxRounds} wins={RoundWins(0)}:{RoundWins(1)} {(InPrep ? $"prep({PrepLeft:F1}s)" : RoundLive ? $"live({RoundTimeLeft:F0}s)" : RoundDecided ? $"decided(w={RoundWinner} {CauseText(RoundCause)} next {NextRoundIn:F1}s)" : "-")} standing={AliveIn(0)}:{AliveIn(1)} down={DownedIn(0)}:{DownedIn(1)} downs={GameRules.PvpDowns} truce={GameRules.Truce}");
            else if (Teams) sb.Append($" 알파={TeamScore(0)} 브라보={TeamScore(1)}");
            foreach (Survivor s in Survivor.All)
                sb.Append($" | {s.displayName}{(s.IsBot ? "(봇)" : "")} t={GameRules.TeamOf(s.Slot)} {(s.IsAlive ? (s.IsIncapacitated ? $"down({(s.SurvivorHealth != null ? s.SurvivorHealth.IncapHealth : 0f):F0})" : "alive") : Rounds ? "dead" : $"dead({RespawnIn(s.Slot):F1}s)")} k={Kills(s.Slot)} d={Deaths(s.Slot)} hp={(s.SurvivorHealth != null ? s.SurvivorHealth.Total : 0f):F0}");
            return sb.ToString();
        }
    }
}
