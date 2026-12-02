using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 판정: 모든 생존자가 다운/사망하면 전멸 → 잠시 후 같은 챕터 재시작. 탈출(세이프룸/구조) 시 승리 → 다음 챕터.
    // 네트워크 (씬마다 하나, in-scene NetworkObject):
    //   서버가 생존자 4명을 스폰한다 (접속한 플레이어 슬롯 = 플레이어 조종, 나머지 = 봇). 새 씬이면 모든 클라이언트가 로드를 마친 뒤.
    //   PVP 는 세션 정원만큼 (로비 = 최대 8명), 데스매치에서 봇을 끄면 사람 슬롯만.
    //   중간 참가자는 씬 동기화가 끝나면 자기 슬롯의 봇을 넘겨받고(봇이 없으면 새로 스폰), 나가면 봇으로 돌아간다(봇을 껐으면 지운다).
    //   결과(전멸/클리어/캠페인 완료)와 재시작 시각은 복제되고, 씬 전환은 NetworkSceneManager 로 모든 피어가 함께 한다.
    public class GameFlow : NetBehaviour
    {
        public static GameFlow I { get; private set; }

        public float restartDelay = 6f;
        [Tooltip("챕터 클리어 후 다음 챕터까지 / 캠페인 완료 후 처음으로 돌아갈 때까지")]
        public float nextChapterDelay = 7f;
        public float campaignEndDelay = 12f;
        [Tooltip("모두 다운되면 전멸 처리 (봇 없이 테스트할 땐 끈다)")]
        public bool failWhenAllDown = true;

        readonly NetworkVariable<bool> _over = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _victory = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _campaignComplete = new NetworkVariable<bool>(false, Everyone, ServerWrite);
        readonly NetworkVariable<float> _restartAt = new NetworkVariable<float>(0f, Everyone, ServerWrite);
        readonly NetworkVariable<FixedString128Bytes> _totals = new NetworkVariable<FixedString128Bytes>(default, Everyone, ServerWrite);
        readonly NetworkVariable<byte> _capacity = new NetworkVariable<byte>(Net.MaxPlayers, Everyone, ServerWrite);
        readonly NetworkVariable<bool> _toBase = new NetworkVariable<bool>(false, Everyone, ServerWrite);

        public bool IsGameOver => _over.Value;
        public bool Victory => _victory.Value;
        // 피날레 구조 성공 (결과 화면에 캠페인 누적 통계 표시)
        public bool CampaignComplete => _campaignComplete.Value;
        public float RestartIn => Mathf.Max(0f, _restartAt.Value - Net.Now);
        public string CampaignTotals => _totals.Value.ToString();
        public bool TeamSpawned => _teamSpawned;
        // 세션 정원 (협동 4, PVP 로비 8 — 접속 상태 표시용, 복제)
        public int Capacity => _capacity.Value;
        // 결과 화면 뒤 전진 기지로 돌아간다 (기지에서 시작한 경기 — PVP 끝 / 캠페인 완료 / 오픈 미션 완료)
        public bool ReturnsToBase => _toBase.Value;

        // 이 씬에서 스폰할 생존자 슬롯 수 (서버): 협동 = 4, PVP·전진 기지(로비) = 세션 정원 (로비 8)
        static int TeamSize => (Holdout.I != null || Deathmatch.I != null || PvpLobby.I != null) && Net.IsOnline && NetSession.I != null
            ? NetSession.I.Capacity : Net.MaxPlayers;

        // 빈 슬롯을 봇으로 채우는가 (데스매치는 로비에서 끌 수 있다, 전진 기지는 사람만 걸어 다닌다 — 봇은 PvpLobbyStage 의 대기 분대)
        static bool BotsFill => PvpLobby.I == null && (Deathmatch.I == null || Deathmatch.I.Bots) && (Holdout.I == null || Holdout.I.Bots);

        bool _teamSpawned, _sceneRequested;

        void Awake() => I = this;

        public override void OnDestroy()
        {
            Unsubscribe();
            if (I == this) I = null;
            base.OnDestroy();
        }

        void Start()
        {
            // 오프라인(NetworkManager 없음): 바로 스폰. 전진 기지는 세션(내 기지 호스트)이 열린 뒤 스폰한다 — 못 열면 NetSession 이 SpawnOfflineTeam
            if (!Net.IsOnline && !(PvpLobby.I != null && NetworkManager.Singleton != null)) SpawnTeam();
        }

        // 네트워크 없이 생존자 스폰 (내 기지를 열지 못했을 때)
        public void SpawnOfflineTeam()
        {
            if (!Net.IsOnline) SpawnTeam();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
            _capacity.Value = (byte)TeamSize;
            NetSession.ClientReady += OnClientReady;
            NetSession.ClientLeft += OnClientLeft;
            // 네트워크 씬 로드 중이면 모든 클라이언트가 로드를 마친 뒤 스폰 (늦게 받은 클라이언트도 생존자를 바로 본다)
            if (NetSession.PendingLoad) NetSession.SceneLoaded += OnSceneLoaded;
            else SpawnTeam();
        }

        public override void OnNetworkDespawn() => Unsubscribe();

        void Unsubscribe()
        {
            NetSession.ClientReady -= OnClientReady;
            NetSession.ClientLeft -= OnClientLeft;
            NetSession.SceneLoaded -= OnSceneLoaded;
        }

        void OnSceneLoaded()
        {
            NetSession.SceneLoaded -= OnSceneLoaded;
            SpawnTeam();
        }

        // ---------------- Team (server) ----------------

        void SpawnTeam()
        {
            if (_teamSpawned || !Auth) return;
            GameDatabase db = GameDatabase.I;
            if (db == null || db.survivor == null)
            {
                Debug.LogError("[L4D] GameDatabase.survivor 프리팹이 없습니다 (빌더를 다시 실행하세요)");
                return;
            }
            _teamSpawned = true;
            var spawn = FindAnyObjectByType<TeamSpawn>();
            int size = TeamSize;
            for (int slot = 0; slot < size; slot++)
            {
                ulong controller = ControllerFor(slot);
                // 사람만 (데스매치에서 봇을 끈 경우): 빈 슬롯은 스폰하지 않는다 — 나중에 들어오면 OnClientReady 가 스폰
                if (controller == Net.NoClient && !BotsFill) continue;
                SpawnSurvivor(slot, controller, spawn, db, false);
            }
            Debug.Log($"[L4D] team spawned ({Describe()})");
        }

        // 생존자 한 명 (서버): 시작 자리·슬롯·조종자·기본 장비를 스폰 전에 넣고 스폰한다. lateJoin = 경기 중에 들어온 사람 (라운드전이면 그 라운드는 관전)
        Survivor SpawnSurvivor(int slot, ulong controller, TeamSpawn spawn, GameDatabase db, bool lateJoin)
        {
            Transform p = spawn != null ? spawn.Point(slot) : transform;
            Vector3 pos = p.position;
            Quaternion rot = p.rotation;
            // PVP: 모닥불 = 기지 모닥불 둘레, 데스매치 = 팀 진영 / 서로 먼 지점
            if (Holdout.I != null) Holdout.I.SpawnPose(slot, ref pos, ref rot);
            else if (Deathmatch.I != null) Deathmatch.I.SpawnPose(slot, ref pos, ref rot);
            GameObject go = Instantiate(db.survivor, pos, rot);
            var s = go.GetComponent<Survivor>();
            s.ServerInit(slot, controller, NameOf(controller), LookOf(controller));

            // 기본 장비 + 이전 챕터 상태. 스폰 전에 설정해 스폰 메시지의 초기값으로 보낸다
            s.Weapons.Give(db.pistol);
            WeaponData primary = Deathmatch.I != null ? Deathmatch.I.RollPrimary() : spawn != null ? spawn.PrimaryFor(slot) : null;
            if (primary != null) s.Weapons.Give(primary);
            // PVP: 투척물 하나 (데스매치·라운드전은 부활·새 라운드마다 다시 — Deathmatch.Revive)
            bool pvpThrow = Deathmatch.I != null && Deathmatch.I.giveThrowable;
            if (pvpThrow && s.Items != null) s.Items.Give(Throwables.RollPvp());
            Campaign.ApplyTo(s);
            if (lateJoin && Deathmatch.I != null) Deathmatch.I.BeforeLateSpawn(s);
            s.Weapons.PublishNow();

            if (!Net.IsOnline) return s;
            var no = go.GetComponent<NetworkObject>();
            if (controller == Net.NoClient || controller == NetworkManager.ServerClientId) no.Spawn(true);
            else no.SpawnWithOwnership(controller, true);
            return s;
        }

        static ulong ControllerFor(int slot)
        {
            if (!Net.IsOnline || NetSession.I == null) return slot == 0 ? NetworkManager.ServerClientId : Net.NoClient;
            return NetSession.I.ClientOfSlot(slot);
        }

        static string NameOf(ulong clientId) =>
            clientId == Net.NoClient ? "" : NetSession.I != null ? NetSession.I.NameOf(clientId) : NetSession.LocalName;

        // 그 플레이어가 고른 외형 (오프라인 = 내 외형, 봇 = 슬롯 기본)
        static ulong LookOf(ulong clientId) =>
            clientId == Net.NoClient ? 0 : NetSession.I != null && Net.IsOnline ? NetSession.I.LookOf(clientId) : NetSession.LocalLook;

        void OnClientReady(ulong clientId)
        {
            if (!_teamSpawned || NetSession.I == null) return;
            int slot = NetSession.I.SlotOf(clientId);
            Survivor s = Survivor.BySlot(slot);
            if (s == null)
            {
                // 그 슬롯에 생존자가 없다 (PVP 에서 봇을 끈 빈자리, 또는 정원이 늘어난 자리) → 새로 스폰
                if (slot < 0 || slot >= TeamSize || GameDatabase.I == null || GameDatabase.I.survivor == null) return;
                s = SpawnSurvivor(slot, clientId, FindAnyObjectByType<TeamSpawn>(), GameDatabase.I, true);
                if (Deathmatch.I != null) Deathmatch.I.OnLateJoin(s);
                if (Holdout.I != null) Holdout.I.OnControllerChanged(s);
                NetFx.Toast($"{NetSession.I.NameOf(clientId)} 님이 {s.displayName}(으)로 참가했습니다", 3f);
                return;
            }
            if (s.ControllerId == clientId) return;
            s.ServerSetController(clientId, NetSession.I.NameOf(clientId), NetSession.I.LookOf(clientId));
            if (Holdout.I != null) Holdout.I.OnControllerChanged(s);
            NetFx.Toast($"{NetSession.I.NameOf(clientId)} 님이 {s.displayName}(으)로 참가했습니다", 3f);
        }

        void OnClientLeft(ulong clientId)
        {
            // 봇을 끈 데스매치면 그 생존자를 지운다 (빈자리 = 아무도 없음)
            foreach (Survivor s in new List<Survivor>(Survivor.All))
            {
                if (s.ControllerId != clientId) continue;
                if (!BotsFill && s.NetworkObject != null && s.NetworkObject.IsSpawned) s.NetworkObject.Despawn(true);
                else s.ServerSetController(Net.NoClient, "");
            }
        }

        public static string Describe()
        {
            var sb = new System.Text.StringBuilder();
            foreach (Survivor s in Survivor.All)
                sb.Append($"{s.displayName}={(s.IsBot ? "bot" : $"client{s.ControllerId}({s.PlayerName})")} ");
            return sb.ToString();
        }

        // ---------------- Flow (server) ----------------

        void Update()
        {
            if (!Auth) return;
            if (IsGameOver)
            {
                if (_sceneRequested || Net.Now < _restartAt.Value) return;
                _sceneRequested = true;
                ChapterInfo chapter = ChapterInfo.I;
                if (CampaignComplete) Campaign.Reset();
                string next = Victory && chapter != null && !string.IsNullOrEmpty(chapter.nextScene)
                    ? chapter.nextScene
                    : gameObject.scene.name;
                // 전진 기지에서 시작한 경기는 끝나면 기지로 (결과는 PvpMatch.LastResult): PVP = 경기 끝, 협동 = 캠페인 완료·오픈 미션 완료
                if (ReturnsToBase) next = PvpMatch.LobbyScene;
                NetSession.LoadScene(next);
                return;
            }
            if (_teamSpawned && failWhenAllDown && Survivor.All.Count > 0 && AllDown()) End(false);
        }

        static bool AllDown()
        {
            foreach (Survivor s in Survivor.All)
                if (s.IsAlive && !s.IsIncapacitated) return false;
            return true;
        }

        public void End(bool victory)
        {
            if (!Auth || IsGameOver) return;
            _over.Value = true;
            _victory.Value = victory;
            float delay = restartDelay;
            ChapterInfo chapter = ChapterInfo.I;
            if (victory && chapter != null)
            {
                // 팀 상태/통계를 다음 챕터로. 캠페인 마지막이면 결과 화면 뒤 처음부터 (상태 초기화는 로드 직전)
                Campaign.CompleteChapter();
                delay = chapter.IsLastChapter ? campaignEndDelay : nextChapterDelay;
                _campaignComplete.Value = chapter.IsLastChapter;
                _totals.Value = new FixedString128Bytes(Campaign.TotalsSummary());
            }
            _restartAt.Value = Net.Now + delay;
            bool pvp = Holdout.I != null || Deathmatch.I != null;
            bool coopDone = victory && (CampaignComplete || OpenMission.I != null);
            if (PvpMatch.FromLobby && (pvp || coopDone))
            {
                _toBase.Value = true;
                if (coopDone)
                    PvpMatch.LastResult = CampaignComplete
                        ? $"캠페인 · 도시 탈출 · 구조 성공! 캠페인 완료\n{Campaign.TotalsSummary()}"
                        : $"오픈 미션 · 외곽 농촌 지대 · 미션 완료! 헬기로 탈출\n{(GameStats.I != null ? GameStats.I.Summary() : "")}";
            }
        }
    }
}
