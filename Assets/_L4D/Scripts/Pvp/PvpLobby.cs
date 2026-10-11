using System.Text;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // PVP 로비 (L4D_Lobby 씬의 in-scene NetworkObject, 서버 권한).
    //   서버: 0.25초마다 NetSession 의 접속자 → 슬롯(정원 = NetSession.Capacity, 최대 8: 사람/봇·닉네임·클라이언트) + 준비·팀·방식·봇·지난 결과를
    //   LobbyNet 하나로 복제.
    //   참가자: 준비 / 팀 변경 요청(RPC) · 호스트: 방식 선택·봇 참가(데스매치)·팀 정리·경기 시작(카운트다운 → PvpMatch 에 넘기고 모두 함께 경기 씬 로드).
    //   팀전은 정원의 절반씩 (8명 = 4 : 4) — 팀을 바꾸면 상대 팀의 봇(빈자리)과 자리를 맞바꾼다 (상대 팀이 모두 사람이면 호스트만 바꿀 수 있다).
    //   경기가 끝나면 GameFlow 가 이 씬으로 돌려보낸다 (PvpMatch.FromLobby). 방식·팀·봇은 PvpMatch 에 남아 다음 판에도 그대로.
    public class PvpLobby : NetBehaviour
    {
        public static PvpLobby I { get; private set; }

        [Tooltip("시작 버튼 → 경기 씬 로드까지 (초)")]
        public float countdown = 3f;

        readonly NetworkVariable<LobbyNet> _state = new NetworkVariable<LobbyNet>(default, Everyone, ServerWrite);

        byte _ready;        // 서버: 준비한 슬롯
        float _nextRefresh;
        bool _launched;

        public LobbyNet State => _state.Value;
        public int Mode => Mathf.Clamp(_state.Value.mode, 0, PvpMatch.ModeGames.Length - 1);
        public bool TeamMode => Mode == 1;
        public bool Counting => _state.Value.startAt > 0f;
        public float CountdownLeft => Counting ? Mathf.Max(0f, _state.Value.startAt - Net.Now) : 0f;
        // 정원 (로비 = 8, 복제 전엔 4)
        public int Capacity => _state.Value.capacity > 0 ? Mathf.Min(_state.Value.capacity, Net.MaxSlots) : Net.MaxPlayers;
        // 봇 참가 설정 (데스매치만 — 배틀로얄은 늘 빈자리를 봇으로)
        public bool BotOption => _state.Value.bots != 0;
        public bool HasBotOption => PvpMatch.ModeHasBotOption(Mode);
        public bool BotsFill => !HasBotOption || BotOption;
        // 데스매치 맵 (MapChoice = 고른 것, MapCount = 랜덤 / ResolvedMap = 카운트다운 중 실제로 할 맵, 없으면 -1)
        public bool HasMapChoice => PvpMatch.ModeHasMapChoice(Mode);
        public int MapChoice => Mathf.Clamp(_state.Value.map, 0, PvpMatch.MapCount);
        public int ResolvedMap => _state.Value.mapResolved < PvpMatch.MapCount ? _state.Value.mapResolved : -1;

        // 이 피어가 조종하는 슬롯 (클라이언트는 복제된 클라이언트 id 로 찾는다)
        public int LocalSlot
        {
            get
            {
                ulong me = Net.LocalClientId;
                for (int slot = 0; slot < Capacity; slot++)
                    if (Human(slot) && ClientOf(slot) == me) return slot;
                return Net.IsAuthority ? 0 : -1;
            }
        }

        public bool IsHost => Net.IsAuthority;

        // ---------------- Lifecycle ----------------

        void Awake()
        {
            I = this;
            GameRules.Reset(); // 경기에서 돌아왔을 때 PVP 규칙이 남지 않게
            if (Net.IsAuthority)
                _state.Value = new LobbyNet
                {
                    mode = (byte)Mathf.Clamp(PvpMatch.Mode, 0, PvpMatch.ModeGames.Length - 1),
                    bravo = PvpMatch.BravoMask,
                    bots = (byte)(PvpMatch.Bots ? 1 : 0),
                    map = (byte)Mathf.Clamp(PvpMatch.MapChoice, 0, PvpMatch.MapCount),
                    mapResolved = 255,
                };
        }

        public override void OnDestroy()
        {
            if (I == this) I = null;
            base.OnDestroy();
        }

        void Update()
        {
            if (!Auth) return;
            if (Time.unscaledTime >= _nextRefresh)
            {
                _nextRefresh = Time.unscaledTime + 0.25f;
                ServerRefresh();
            }
            LobbyNet s = _state.Value;
            if (s.startAt <= 0f || _launched) return;
            if (!CanStart)
            {
                // 카운트다운 중에 누가 준비를 풀거나 나감 → 취소
                s.startAt = 0f;
                s.mapResolved = 255;
                _state.Value = s;
                return;
            }
            if (Net.Now >= s.startAt) Launch();
        }

        // ---------------- Queries ----------------

        public bool Human(int slot) => (_state.Value.humans >> slot & 1) != 0;
        public bool Ready(int slot) => slot == _state.Value.hostSlot || (_state.Value.ready >> slot & 1) != 0;
        public int TeamOf(int slot) => (_state.Value.bravo >> slot & 1) != 0 ? 1 : 0;
        // 경기에 나가는 슬롯 (사람, 또는 봇이 채우는 빈자리)
        public bool Plays(int slot) => slot < Capacity && (Human(slot) || BotsFill);

        public ulong ClientOf(int slot)
        {
            LobbyNet s = _state.Value;
            return slot switch
            {
                0 => s.c0, 1 => s.c1, 2 => s.c2, 3 => s.c3, 4 => s.c4, 5 => s.c5, 6 => s.c6, 7 => s.c7, _ => Net.NoClient,
            };
        }

        public string NickOf(int slot)
        {
            LobbyNet s = _state.Value;
            FixedString64Bytes n = slot switch
            {
                0 => s.n0, 1 => s.n1, 2 => s.n2, 3 => s.n3, 4 => s.n4, 5 => s.n5, 6 => s.n6, 7 => s.n7, _ => default,
            };
            return n.ToString();
        }

        // 표시 이름: "하진 · 닉네임" / "도윤 (봇)" / 봇을 끈 빈자리 = "빈 자리"
        public string DisplayName(int slot)
        {
            string character = SurvivorRoster.Get(slot).name;
            if (Human(slot)) return $"{character} · {NickOf(slot)}";
            return BotsFill ? $"{character} (봇)" : "빈 자리";
        }

        public int HumanCount
        {
            get
            {
                int n = 0;
                for (int slot = 0; slot < Capacity; slot++)
                    if (Human(slot)) n++;
                return n;
            }
        }

        public int ReadyCount
        {
            get
            {
                int n = 0;
                for (int slot = 0; slot < Capacity; slot++)
                    if (Human(slot) && Ready(slot)) n++;
                return n;
            }
        }

        public int HumansInTeam(int team)
        {
            int n = 0;
            for (int slot = 0; slot < Capacity; slot++)
                if (Human(slot) && TeamOf(slot) == team) n++;
            return n;
        }

        // 준비와 별개로 시작할 수 없는 이유 (봇 없이 할 때 인원), 없으면 null
        public string StartBlock
        {
            get
            {
                if (BotsFill) return null;
                if (HumanCount < 2) return "봇 없이 하려면 2명 이상 필요합니다";
                if (TeamMode && (HumansInTeam(0) == 0 || HumansInTeam(1) == 0)) return "봇 없이 팀전을 하려면 양 팀에 1명 이상 필요합니다";
                return null;
            }
        }

        // 호스트를 뺀 사람이 모두 준비 + 인원 조건
        public bool CanStart => ReadyCount >= HumanCount && StartBlock == null;

        public string Result => _state.Value.result.ToString();

        // ---------------- Requests (any peer) ----------------

        public void SetReady(bool ready)
        {
            if (Auth) ServerReady(LocalSlot, ready);
            else ReadyRpc(ready);
        }

        public void ToggleReady() => SetReady(!Ready(LocalSlot));

        // 팀 바꾸기 (자기 슬롯, 호스트는 아무 슬롯)
        public void ChangeTeam(int slot)
        {
            if (Auth) ServerTeam(slot, true);
            else TeamRpc(slot);
        }

        // 호스트 전용
        public void SetMode(int mode)
        {
            if (!Auth || Counting) return;
            LobbyNet s = _state.Value;
            int m = (int)Mathf.Repeat(mode, PvpMatch.ModeGames.Length);
            if (m == s.mode) return;
            s.mode = (byte)m;
            _ready = 0; // 방식이 바뀌면 다시 준비
            s.ready = 0;
            _state.Value = s;
            PvpMatch.Mode = m;
        }

        // 데스매치 맵 (호스트 전용, 0 ~ MapCount-1 = 맵, MapCount = 랜덤 — 바꾸면 다시 준비)
        public void SetMap(int choice)
        {
            if (!Auth || Counting) return;
            LobbyNet s = _state.Value;
            int c = (int)Mathf.Repeat(choice, PvpMatch.MapCount + 1);
            if (c == s.map) return;
            s.map = (byte)c;
            _ready = 0;
            s.ready = 0;
            _state.Value = s;
            PvpMatch.MapChoice = c;
        }

        // 데스매치 빈자리를 봇으로 채울지 (호스트 전용, 바꾸면 다시 준비)
        public void SetBots(bool on)
        {
            if (!Auth || Counting) return;
            LobbyNet s = _state.Value;
            if ((s.bots != 0) == on) return;
            s.bots = (byte)(on ? 1 : 0);
            _ready = 0;
            s.ready = 0;
            _state.Value = s;
            PvpMatch.Bots = on;
        }

        public void StartMatch()
        {
            if (!Auth || Counting || _launched || !CanStart) return;
            ServerRefresh();
            LobbyNet s = _state.Value;
            s.startAt = Net.Now + Mathf.Max(0.1f, countdown);
            // 랜덤 맵은 카운트다운을 시작할 때 정해 모두에게 보여 준다
            s.mapResolved = HasMapChoice ? (byte)PvpMatch.ResolveMap(MapChoice) : (byte)255;
            _state.Value = s;
        }

        public void CancelStart()
        {
            if (!Auth || !Counting || _launched) return;
            LobbyNet s = _state.Value;
            s.startAt = 0f;
            s.mapResolved = 255;
            _state.Value = s;
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void ReadyRpc(bool ready, RpcParams p = default) => ServerReady(SenderSlot(p), ready);

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void TeamRpc(int slot, RpcParams p = default)
        {
            // 클라이언트는 자기 슬롯만
            if (slot == SenderSlot(p)) ServerTeam(slot, false);
        }

        static int SenderSlot(RpcParams p) => NetSession.I != null ? NetSession.I.SlotOf(p.Receive.SenderClientId) : -1;

        // ---------------- Server ----------------

        void ServerReady(int slot, bool ready)
        {
            if (slot < 0 || slot >= Capacity) return;
            byte bit = (byte)(1 << slot);
            _ready = ready ? (byte)(_ready | bit) : (byte)(_ready & ~bit);
            ServerRefresh();
        }

        bool ServerTeam(int slot, bool byHost)
        {
            if (slot < 0 || slot >= Capacity || Counting) return false;
            LobbyNet s = _state.Value;
            int to = 1 - TeamOf(slot);
            // 상대 팀의 봇(빈자리)과 맞바꾼다 (팀 크기 유지). 상대 팀이 모두 사람이면 호스트만 (그 사람과 맞바꿈)
            int partner = -1;
            for (int i = 0; i < Capacity && partner < 0; i++)
                if (i != slot && TeamOf(i) == to && !Human(i)) partner = i;
            if (partner < 0 && byHost)
                for (int i = Capacity - 1; i >= 0 && partner < 0; i--)
                    if (i != slot && TeamOf(i) == to) partner = i;
            if (partner < 0) return false;
            s.bravo ^= (byte)((1 << slot) | (1 << partner));
            _state.Value = s;
            PvpMatch.BravoMask = s.bravo;
            return true;
        }

        void ServerRefresh()
        {
            NetSession ns = NetSession.I;
            bool online = ns != null && ns.Manager.IsListening;
            LobbyNet s = _state.Value;
            s.capacity = (byte)(online ? ns.Capacity : Net.MaxSlots);
            byte humans = 0;
            for (int slot = 0; slot < Net.MaxSlots; slot++)
            {
                ulong c = Net.NoClient;
                if (slot < s.capacity) c = online ? ns.ClientOfSlot(slot) : slot == 0 ? NetworkManager.ServerClientId : Net.NoClient;
                string nick = "";
                if (c != Net.NoClient)
                {
                    humans |= (byte)(1 << slot);
                    nick = online ? ns.NameOf(c) : NetSession.LocalName;
                }
                var fs = new FixedString64Bytes(Fit(nick, 60));
                switch (slot)
                {
                    case 0: s.c0 = c; s.n0 = fs; break;
                    case 1: s.c1 = c; s.n1 = fs; break;
                    case 2: s.c2 = c; s.n2 = fs; break;
                    case 3: s.c3 = c; s.n3 = fs; break;
                    case 4: s.c4 = c; s.n4 = fs; break;
                    case 5: s.c5 = c; s.n5 = fs; break;
                    case 6: s.c6 = c; s.n6 = fs; break;
                    case 7: s.c7 = c; s.n7 = fs; break;
                }
            }
            _ready &= humans; // 나간 사람은 준비 해제
            s.humans = humans;
            s.ready = _ready;
            s.hostSlot = (sbyte)(online ? ns.SlotOf(NetworkManager.ServerClientId) : 0);
            s.result = new FixedString512Bytes(Fit(PvpMatch.LastResult, 500));
            _state.Value = s; // 값이 같으면 NGO 가 보내지 않는다
        }

        void Launch()
        {
            _launched = true;
            LobbyNet s = _state.Value;
            PvpMatch.FromLobby = true;
            PvpMatch.Mode = Mode;
            PvpMatch.BravoMask = s.bravo;
            PvpMatch.Bots = s.bots != 0;
            PvpMatch.LastResult = "";
            // 방식 번호를 고른 뒤(데스매치가 팀/개인을 정함) 데스매치는 고른 맵 씬으로
            string scene = GameScenes.Choose(PvpMatch.ModeGames[Mode]);
            int map = ResolvedMap >= 0 ? ResolvedMap : PvpMatch.ResolveMap(MapChoice);
            if (HasMapChoice)
            {
                scene = PvpMatch.MapScenes[map];
                PvpMatch.LastMap = map;
            }
            Debug.Log($"[L4D] PVP 로비 → {PvpMatch.ModeNames[Mode]}{(HasMapChoice ? $" · {PvpMatch.MapNames[map]}{(MapChoice >= PvpMatch.MapCount ? " (랜덤)" : "")}" : "")} ({scene}), 사람 {HumanCount}/{Capacity}명, 봇 {(BotsFill ? "채움" : "없음")}, 브라보 {System.Convert.ToString(s.bravo, 2).PadLeft(8, '0')}");
            NetSession.LoadScene(scene);
        }

        // UTF-8 바이트 수로 자르기 (FixedString 용량을 넘으면 예외)
        static string Fit(string text, int maxBytes)
        {
            if (string.IsNullOrEmpty(text)) return "";
            while (text.Length > 0 && Encoding.UTF8.GetByteCount(text) > maxBytes) text = text.Substring(0, text.Length - 1);
            return text;
        }

        // DevTools
        public string Describe()
        {
            var sb = new StringBuilder();
            LobbyNet s = _state.Value;
            sb.Append($"mode={Mode}({PvpMatch.ModeNames[Mode]}) map={(HasMapChoice ? $"{MapChoice}({PvpMatch.MapLabel(MapChoice)})" : "-")}{(ResolvedMap >= 0 ? $"→{PvpMatch.MapNames[ResolvedMap]}" : "")} host={IsHost} localSlot={LocalSlot} capacity={Capacity} humans={HumanCount} ready={ReadyCount} bots={(HasBotOption ? BotOption.ToString() : "always")} canStart={CanStart}");
            if (StartBlock != null) sb.Append($" block=\"{StartBlock}\"");
            if (Counting) sb.Append($" countdown={CountdownLeft:0.0}");
            sb.Append($" bravo={System.Convert.ToString(s.bravo, 2).PadLeft(8, '0')}\n");
            for (int slot = 0; slot < Capacity; slot++)
                sb.Append($"  [{slot}] {DisplayName(slot)} team={GameRules.TeamNames[TeamOf(slot)]} ready={Ready(slot)} plays={Plays(slot)} client={(Human(slot) ? ClientOf(slot).ToString() : "-")}\n");
            if (!string.IsNullOrEmpty(Result)) sb.Append("  result: ").Append(Result.Replace("\n", " / "));
            return sb.ToString();
        }
    }
}
