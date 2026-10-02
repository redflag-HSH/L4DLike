using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 판정: 모든 생존자가 다운/사망하면 전멸 → 잠시 후 같은 챕터 재시작. 탈출(세이프룸/구조) 시 승리 → 다음 챕터.
    // 네트워크 (씬마다 하나, in-scene NetworkObject):
    //   서버가 생존자 4명을 스폰한다 (접속한 플레이어 슬롯 = 플레이어 조종, 나머지 = 봇). 새 씬이면 모든 클라이언트가 로드를 마친 뒤.
    //   중간 참가자는 씬 동기화가 끝나면 자기 슬롯의 봇을 넘겨받고, 나가면 봇으로 돌아간다.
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

        public bool IsGameOver => _over.Value;
        public bool Victory => _victory.Value;
        // 피날레 구조 성공 (결과 화면에 캠페인 누적 통계 표시)
        public bool CampaignComplete => _campaignComplete.Value;
        public float RestartIn => Mathf.Max(0f, _restartAt.Value - Net.Now);
        public string CampaignTotals => _totals.Value.ToString();
        public bool TeamSpawned => _teamSpawned;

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
            // 오프라인(NetworkManager 없음): 바로 스폰
            if (!Net.IsOnline) SpawnTeam();
        }

        public override void OnNetworkSpawn()
        {
            if (!IsServer) return;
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
            for (int slot = 0; slot < Net.MaxPlayers; slot++)
            {
                Transform p = spawn != null ? spawn.Point(slot) : transform;
                GameObject go = Instantiate(db.survivor, p.position, p.rotation);
                var s = go.GetComponent<Survivor>();
                ulong controller = ControllerFor(slot);
                s.ServerInit(slot, controller, NameOf(controller));

                // 기본 장비 + 이전 챕터 상태. 스폰 전에 설정해 스폰 메시지의 초기값으로 보낸다
                s.Weapons.Give(db.pistol);
                WeaponData primary = spawn != null ? spawn.PrimaryFor(slot) : null;
                if (primary != null) s.Weapons.Give(primary);
                Campaign.ApplyTo(s);
                s.Weapons.PublishNow();

                if (!Net.IsOnline) continue;
                var no = go.GetComponent<NetworkObject>();
                if (controller == Net.NoClient || controller == NetworkManager.ServerClientId) no.Spawn(true);
                else no.SpawnWithOwnership(controller, true);
            }
            Debug.Log($"[L4D] team spawned ({Describe()})");
        }

        static ulong ControllerFor(int slot)
        {
            if (!Net.IsOnline || NetSession.I == null) return slot == 0 ? NetworkManager.ServerClientId : Net.NoClient;
            return NetSession.I.ClientOfSlot(slot);
        }

        static string NameOf(ulong clientId) =>
            clientId == Net.NoClient ? "" : NetSession.I != null ? NetSession.I.NameOf(clientId) : NetSession.LocalName;

        void OnClientReady(ulong clientId)
        {
            if (!_teamSpawned || NetSession.I == null) return;
            Survivor s = Survivor.BySlot(NetSession.I.SlotOf(clientId));
            if (s == null || s.ControllerId == clientId) return;
            s.ServerSetController(clientId, NetSession.I.NameOf(clientId));
            NetFx.Toast($"{NetSession.I.NameOf(clientId)} 님이 {s.displayName}(으)로 참가했습니다", 3f);
        }

        void OnClientLeft(ulong clientId)
        {
            foreach (Survivor s in Survivor.All)
                if (s.ControllerId == clientId) s.ServerSetController(Net.NoClient, "");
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
        }
    }
}
