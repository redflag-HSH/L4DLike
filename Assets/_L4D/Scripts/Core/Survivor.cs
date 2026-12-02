using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 생존자 레지스트리 + 네트워크 신원. 좀비/디렉터/봇이 타깃과 팀원을 찾을 때 쓴다.
    // 프리팹 하나를 슬롯(0~3 = 하진/도윤/미아/카터)으로 구분하고, 조종자는 플레이어(클라이언트 id) 또는 봇이다.
    //   플레이어 조종: 그 클라이언트가 NetworkObject 소유자 → 이동/조준/사격을 직접 시뮬레이션 (PlayerController)
    //   봇: 서버가 소유 → SurvivorBot 이 같은 모터/무기를 코드로 조종
    public class Survivor : NetBehaviour, IShoveable
    {
        public static readonly List<Survivor> All = new List<Survivor>();
        // 이 클라이언트가 조종하는 생존자 (카메라/HUD/음악 기준). 없으면 null (관전 전용 등)
        public static Survivor Local { get; private set; }
        // 디버그: 서버의 봇을 멈춘다 (DevTools.BotsActive)
        public static bool BotsPaused;

        [Tooltip("슬롯 색을 입힐 셔츠 렌더러 (빌더가 채움)")]
        public Renderer[] shirtRenderers;

        readonly NetworkVariable<byte> _slot = new NetworkVariable<byte>(0, Everyone, ServerWrite);
        readonly NetworkVariable<ulong> _controller = new NetworkVariable<ulong>(Net.NoClient, Everyone, ServerWrite);
        readonly NetworkVariable<FixedString64Bytes> _playerName = new NetworkVariable<FixedString64Bytes>(default, Everyone, ServerWrite);
        // 조종하는 플레이어가 고른 외형 (SurvivorLook.Pack — 0 = 슬롯 기본, 봇은 늘 0). 서버가 그 플레이어의 값(NetSession)을 넣는다
        readonly NetworkVariable<ulong> _look = new NetworkVariable<ulong>(0, Everyone, ServerWrite);
        // AI 디렉터 긴장도 (서버 계산 → 그 플레이어의 음악 강도)
        readonly NetworkVariable<float> _intensity = new NetworkVariable<float>(0f, Everyone, ServerWrite);

        public int Slot => _slot.Value;
        public string displayName => SurvivorRoster.Get(_slot.Value).name;
        // 표시 색 (팀 패널·손전등·처치 피드) — 고른 색이 있으면 그 색
        public Color color
        {
            get
            {
                SurvivorLook look = Look;
                return look.color >= 0 && look.color < SurvivorLook.Colors.Length ? SurvivorLook.Colors[look.color] : SurvivorRoster.Get(_slot.Value).color;
            }
        }
        public SurvivorLook Look => SurvivorLook.Unpack(_look.Value);
        public ulong LookValue => _look.Value;
        // 조종하는 플레이어 닉네임 (봇이면 빈 문자열)
        public string PlayerName => IsBot ? "" : _playerName.Value.ToString();
        public ulong ControllerId => _controller.Value;
        public bool IsBot => _controller.Value == Net.NoClient;
        // 이 클라이언트가 조종 중 (조종자 표시 + 실제 소유권 둘 다 넘어온 뒤)
        public bool IsMine => !IsBot && _controller.Value == Net.LocalClientId && Owner;
        public float Intensity
        {
            get => _intensity.Value;
            set
            {
                if (Auth && Mathf.Abs(_intensity.Value - value) > 0.005f) _intensity.Value = value;
            }
        }

        // 외형(모델·색·목소리)이 바뀔 때마다 늘어남 (손전등 색·팀 패널이 따라감)
        public int LookVersion { get; private set; }

        public SurvivorMotor Motor { get; private set; }
        public WeaponHandler Weapons { get; private set; }
        public IDamageable Health { get; private set; }
        public SurvivorHealth SurvivorHealth { get; private set; }
        public SurvivorItems Items { get; private set; }
        public SurvivorInventory Inventory { get; private set; }
        public Interactor Interactor { get; private set; }

        public bool IsAlive => Health == null || Health.IsAlive;
        public bool IsIncapacitated => SurvivorHealth != null && SurvivorHealth.IsIncapacitated;
        public bool IsPinned => SurvivorHealth != null && SurvivorHealth.IsPinned;

        public Vector3 Position => transform.position;
        public Vector3 ChestPosition => transform.position + Vector3.up * 1.2f;
        public Vector3 HeadPosition => transform.position + Vector3.up * 1.65f;

        PlayerController _player;
        SurvivorBot _bot;
        MaterialPropertyBlock _mpb;
        int _appliedSlot = -1;
        ulong _appliedLook;

        void Awake()
        {
            Motor = GetComponent<SurvivorMotor>();
            Weapons = GetComponent<WeaponHandler>();
            Health = GetComponent<IDamageable>();
            SurvivorHealth = GetComponent<SurvivorHealth>();
            Items = GetComponent<SurvivorItems>();
            Inventory = GetComponent<SurvivorInventory>();
            Interactor = GetComponent<Interactor>();
            _player = GetComponent<PlayerController>();
            _bot = GetComponent<SurvivorBot>();
            // 조종 주체가 정해질 때까지 둘 다 꺼 둔다
            if (_player != null) _player.enabled = false;
            if (_bot != null) _bot.enabled = false;
        }

        void OnEnable() => All.Add(this);

        void OnDisable()
        {
            All.Remove(this);
            if (Local == this) Local = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            All.Clear();
            Local = null;
            BotsPaused = false;
        }

        // ---------------- Server ----------------

        // 스폰 전에 서버가 설정 (스폰 메시지에 초기값으로 실려 간다)
        public void ServerInit(int slot, ulong controller, string playerName, ulong look = 0)
        {
            _slot.Value = (byte)slot;
            _controller.Value = controller;
            _playerName.Value = new FixedString64Bytes(Trim(playerName));
            _look.Value = controller == Net.NoClient ? 0 : look;
            ApplySlot();
            RefreshControl();
        }

        // 스폰 후 조종자 교체: 플레이어 접속(봇 인계) / 퇴장(봇 복귀)
        public void ServerSetController(ulong clientId, string playerName, ulong look = 0)
        {
            if (!Auth) return;
            // 진행 중인 홀드/치료는 끊는다 (조종 주체가 바뀌면 입력이 이어지지 않는다)
            if (Interactor != null) Interactor.CancelHold();
            if (Items != null) Items.CancelUse();
            _controller.Value = clientId;
            _playerName.Value = new FixedString64Bytes(Trim(playerName));
            ServerSetLook(clientId == Net.NoClient ? 0 : look); // 봇으로 돌아가면 슬롯 기본 외형
            if (IsSpawned)
            {
                if (clientId == Net.NoClient) NetworkObject.RemoveOwnership();
                else NetworkObject.ChangeOwnership(clientId);
            }
            RefreshControl();
        }

        // 닉네임만 바꾸기 (전진 기지 통신 장비 — 조종자·소유권은 그대로)
        public void ServerSetName(string playerName)
        {
            if (Auth) _playerName.Value = new FixedString64Bytes(Trim(playerName));
        }

        // 외형만 바꾸기 (메인 화면의 캐릭터 꾸미기 — 서버가 받은 값)
        public void ServerSetLook(ulong look)
        {
            if (!Auth || _look.Value == look) return;
            _look.Value = look;
            ApplySlot(); // 서버는 바로 (클라이언트는 NV 변화로)
        }

        static string Trim(string s) => string.IsNullOrEmpty(s) ? "" : s.Length > 16 ? s.Substring(0, 16) : s;

        // ---------------- Network lifecycle ----------------

        public override void OnNetworkSpawn()
        {
            _slot.OnValueChanged += OnSlotChanged;
            _controller.OnValueChanged += OnControllerChanged;
            _look.OnValueChanged += OnLookChanged;
            ApplySlot();
            RefreshControl();
        }

        public override void OnNetworkDespawn()
        {
            _slot.OnValueChanged -= OnSlotChanged;
            _controller.OnValueChanged -= OnControllerChanged;
            _look.OnValueChanged -= OnLookChanged;
            if (Local == this) Local = null;
        }

        void OnSlotChanged(byte previous, byte current) => ApplySlot();
        void OnLookChanged(ulong previous, ulong current) => ApplySlot();
        void OnControllerChanged(ulong previous, ulong current) => RefreshControl();
        public override void OnGainedOwnership() => RefreshControl();
        public override void OnLostOwnership() => RefreshControl();

        // 이름/셔츠 색/모델·부품/목소리/봇 대형 (슬롯 기본 + 플레이어가 고른 외형)
        void ApplySlot()
        {
            int slot = _slot.Value;
            ulong lookValue = _look.Value;
            if (slot == _appliedSlot && lookValue == _appliedLook) return;
            _appliedSlot = slot;
            _appliedLook = lookValue;
            SurvivorRoster.Entry e = SurvivorRoster.Get(slot);
            SurvivorLook look = SurvivorLook.Unpack(lookValue);
            Color shirt = color;
            gameObject.name = $"Survivor_{e.name}";
            if (shirtRenderers != null)
            {
                _mpb ??= new MaterialPropertyBlock();
                foreach (Renderer r in shirtRenderers)
                {
                    if (r == null) continue;
                    r.GetPropertyBlock(_mpb);
                    _mpb.SetColor("_BaseColor", shirt);
                    r.SetPropertyBlock(_mpb);
                }
            }
            // 캐릭터 모델: 고른 모델, 없으면 슬롯별 모델 (모든 피어가 같은 값 → 같은 모델). 같은 모델이면 다시 만들지 않고 부품만
            var model = GetComponent<SurvivorModel>();
            GameDatabase db = GameDatabase.I;
            if (model != null && db != null && db.survivorModels != null && db.survivorModels.Length > 0)
            {
                GameObject prefab = SurvivorLook.ModelPrefab(look.model);
                if (prefab == null) prefab = db.survivorModels[slot % db.survivorModels.Length];
                if (model.Prefab != prefab || !model.HasModel) model.Apply(prefab);
                model.SetParts(look.parts);
            }
            var audio = GetComponent<SurvivorAudio>();
            if (audio != null)
            {
                audio.voiceType = look.voice == 0 || look.voice == 1 ? (SurvivorAudio.VoiceType)look.voice : e.voice;
                audio.voicePitch = look.pitch > 0 ? look.pitch / 100f : e.voicePitch;
            }
            LookVersion++;
            if (_bot != null) _bot.formationOffset = e.formation;
        }

        // 조종 주체에 맞게 컨트롤러를 켠다: 내 플레이어 = PlayerController, 서버의 봇 = SurvivorBot
        void RefreshControl()
        {
            bool mine = IsMine;
            if (_player != null && _player.enabled != mine) _player.enabled = mine;
            bool bot = IsBot && Auth && !BotsPaused;
            if (_bot != null && _bot.enabled != bot) _bot.enabled = bot;
            if (Interactor != null) Interactor.readInput = mine;
            if (mine) Local = this;
            else if (Local == this) Local = null;
        }

        void Update()
        {
            // 소유권/조종자 메시지 순서가 엇갈려도 결국 맞춰지도록
            if ((_player != null && _player.enabled != IsMine) || (_bot != null && _bot.enabled != (IsBot && Auth && !BotsPaused))) RefreshControl();
        }

        // ---------------- Queries ----------------

        // 스모커 혀에 끌려가는 팀원은 밀쳐서 풀어줄 수 있다 (헌터는 헌터를 밀쳐야 함). 서버에서 호출
        public void Shove(Vector3 direction, GameObject by)
        {
            if (SurvivorHealth != null && SurvivorHealth.PinnedBy is Smoker smoker) smoker.ReleasePin();
        }

        // 봇이 따라갈 리더 (서버): 살아있는 플레이어 중 가장 앞선 사람, 없으면 null
        public static Survivor Leader
        {
            get
            {
                Survivor best = null;
                float bestProgress = float.MinValue;
                FlowPath flow = FlowPath.I;
                foreach (Survivor s in All)
                {
                    if (s.IsBot || !s.IsAlive) continue;
                    float p = flow != null ? flow.Progress(s.Position) : 0f;
                    if (p > bestProgress)
                    {
                        bestProgress = p;
                        best = s;
                    }
                }
                return best;
            }
        }

        public static Survivor BySlot(int slot)
        {
            foreach (Survivor s in All)
                if (s.Slot == slot) return s;
            return null;
        }

        public static Survivor NearestBiled(Vector3 from, float maxDistance)
        {
            Survivor best = null;
            float bestSqr = maxDistance * maxDistance;
            foreach (Survivor s in All)
            {
                if (!s.IsAlive || s.SurvivorHealth == null || !s.SurvivorHealth.IsBiled) continue;
                float d = (s.Position - from).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = s;
                }
            }
            return best;
        }

        public static Survivor Nearest(Vector3 from, float maxDistance = float.MaxValue)
        {
            Survivor best = null;
            float bestSqr = maxDistance * maxDistance;
            foreach (Survivor s in All)
            {
                if (!s.IsAlive) continue;
                float d = (s.Position - from).sqrMagnitude;
                if (d < bestSqr)
                {
                    bestSqr = d;
                    best = s;
                }
            }
            return best;
        }
    }
}
