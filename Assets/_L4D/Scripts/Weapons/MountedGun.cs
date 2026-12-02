using System.Collections.Generic;
using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 거치 무기 종류 (번호 = GameDatabase.mounted · 네트워크 무기 번호 20 + 종류 — 바꾸지 말 것)
    public enum MountedType : byte { HeavyMG, Minigun, Launcher }

    public static class MountedGuns
    {
        public const int Count = 3;

        public static string Name(MountedType t) => t switch
        {
            MountedType.HeavyMG => "중기관총",
            MountedType.Minigun => "미니건",
            MountedType.Launcher => "자동 유탄발사기",
            _ => "거치 무기",
        };
    }

    // 조작자의 거치 무기 상태 (WeaponHandler 소유자 쓰기): 총 방향 · 과열 · 쏘는 중/총열 회전/과열
    public struct MountNet : INetworkSerializeByMemcpy
    {
        public float yaw, pitch;
        public byte heat;   // 0~255 = 과열 0~1
        public byte flags;
        public const byte Firing = 1, Spinning = 2, Overheated = 4;
    }

    // 거치 무기 (레벨에 놓인 in-scene NetworkObject — 빌더 MountedGunFactory.Place). 웨이브 지점(크레센도·피날레·방어 목표)에 놓는다.
    //   E = 붙잡기 → 그 생존자가 조작자 (서버 쓰기 NV = 생존자 NetworkObjectId). 붙잡는 동안 그 사람의 총은 집어넣고, 몸은 총 뒤에 서서 총과 함께 돈다.
    //   조준·사격·과열은 조작자의 WeaponHandler(소유자, WeaponHandler.Mounted)가 계산해 MountNet 으로 퍼뜨리고 사격은 기존 ShotRpc 길(서버 피해 · 다른 피어 연출),
    //   이 컴포넌트는 각 피어에서 받은 각도로 총을 돌리고 총열 회전 · 과열 빛 · 루프 소리를 낸다.
    //   서버: 조작자가 쓰러지거나 붙잡히거나 자리에서 밀려나면(탱크 펀치) 내려놓는다. 놓을 때 과열·총 방향을 저장 → 다음 사람이 이어받는다
    [DefaultExecutionOrder(105)] // WeaponHandler(100, 조작자 조준) 뒤 · SurvivorModel(120, 손 IK) 앞
    public class MountedGun : Interactable
    {
        public MountedType type;
        [Tooltip("수평으로 도는 부분 (밑동 위)")]
        public Transform yawPivot;
        [Tooltip("위아래로 꺾이는 총 몸통 (로컬 +Z = 총구 방향)")]
        public Transform pitchPivot;
        [Tooltip("총구·손잡이·섬광·탄피 (pitchPivot 에 붙은 WeaponModel)")]
        public WeaponModel model;
        [Tooltip("미니건 총열 묶음 (로컬 z 축으로 돈다)")]
        public Transform spinner;
        [Tooltip("과열되면 빛나는 총열 덮개 (가산 머티리얼, MaterialPropertyBlock _BaseColor)")]
        public Renderer heatGlow;
        [Tooltip("조작자가 설 자리: 회전축에서 뒤로 (m)")]
        public float operatorBack = 1.0f;
        [Tooltip("놓인 방향에서 좌우로 돌 수 있는 각 (도, 180 이상 = 한 바퀴)")]
        public float yawLimit = 75f;
        [Tooltip("위로 / 아래로 꺾이는 최대 각 (도)")]
        public float pitchUp = 30f, pitchDown = 22f;

        // 놓인 총의 상태 (서버 쓰기): 놓을 때의 과열과 그 서버 시각 · 방향 — 각 피어가 지금 과열을 같은 식으로 계산
        public struct StateNet : INetworkSerializeByMemcpy
        {
            public float heat, at, yaw, pitch;
            public bool overheated;
        }

        readonly NetworkVariable<ulong> _operator = new NetworkVariable<ulong>(Net.NoClient, Everyone, ServerWrite);
        readonly NetworkVariable<StateNet> _state = new NetworkVariable<StateNet>(default, Everyone, ServerWrite);

        public static readonly List<MountedGun> All = new List<MountedGun>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => All.Clear();

        public WeaponData Data => GameDatabase.I != null ? GameDatabase.I.MountedData(type) : null;
        public float BaseYaw => transform.eulerAngles.y;
        // 지금 총 방향 (월드 각, pitch 양수 = 아래)
        public float Yaw { get; private set; }
        public float Pitch { get; private set; }
        public Transform Muzzle => model != null && model.muzzle != null ? model.muzzle : pitchPivot;
        public Vector3 GripCenter => model != null && model.gripRight != null && model.gripLeft != null
            ? (model.gripRight.position + model.gripLeft.position) * 0.5f
            : transform.position + Vector3.up;
        public float Heat01 { get; private set; }
        public bool Overheated { get; private set; }

        Survivor _offlineOp, _opCache, _lastOp;
        // 다른 피어: 조작자가 바뀐 직후 복제된 MountNet 은 지난번 값 — 새 값이 올 때까지 (최대 1.5초) 그 값을 쓰지 않는다
        MountNet _staleNet;
        bool _waitNet;
        float _opChangedAt;
        ulong _opId = Net.NoClient;
        float _opSince = -10f;
        float _spinSpeed;
        byte _lastFlags;
        int _loop;
        MaterialPropertyBlock _mpb;
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        void Awake()
        {
            Yaw = BaseYaw;
            Pitch = 0f;
        }

        void OnEnable() => All.Add(this);

        void OnDisable()
        {
            All.Remove(this);
            if (_loop != 0) Sfx.Stop(_loop, 0f);
            _loop = 0;
        }

        public override void OnNetworkSpawn()
        {
            StateNet st = _state.Value;
            if (st.at > 0f)
            {
                Yaw = st.yaw;
                Pitch = st.pitch;
            }
        }

        // ---------------- 조작자 ----------------

        public Survivor Operator
        {
            get
            {
                if (!IsSpawned) return _offlineOp;
                ulong id = _operator.Value;
                if (id == Net.NoClient) return null;
                if (_opId != id || _opCache == null)
                {
                    _opId = id;
                    NetworkObject no = Net.Find(id);
                    _opCache = no != null ? no.GetComponent<Survivor>() : null;
                }
                return _opCache;
            }
        }

        public bool Occupied => Operator != null;
        // 개발: 놓인 상태 값 (DevTools.Mount)
        public string DescribeState()
        {
            StateNet st = _state.Value;
            return $"state(heat={st.heat:F2} at={st.at:F1} now={Net.Now:F1} over={st.overheated})";
        }

        // 이 생존자가 붙잡은 거치 무기 (없으면 null)
        public static MountedGun Of(Survivor s)
        {
            if (s == null) return null;
            for (int i = 0; i < All.Count; i++)
                if (All[i].Operator == s) return All[i];
            return null;
        }

        // 조작자가 설 자리 (총이 돌면 축을 중심으로 함께 돈다)
        public Vector3 OperatorSpot(float yaw) => transform.position + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, 0f, -operatorBack);

        // 놓인 방향 기준 좌우 제한
        public float ClampYaw(float yaw)
        {
            if (yawLimit >= 180f) return yaw;
            return BaseYaw + Mathf.Clamp(Mathf.DeltaAngle(BaseYaw, yaw), -yawLimit, yawLimit);
        }

        public float ClampPitch(float pitch) => Mathf.Clamp(pitch, -pitchUp, pitchDown);

        // 놓인 뒤 지금의 과열 (각 피어 같은 식)
        public float RestHeat(out bool overheated)
        {
            StateNet st = _state.Value;
            WeaponData d = Data;
            float heat = st.heat;
            if (d != null && st.at > 0f) heat = Mathf.Max(0f, heat - d.coolRate * Mathf.Max(0f, Net.Now - st.at - d.coolDelay));
            overheated = st.overheated && d != null && heat > d.overheatResume;
            return heat;
        }

        // ---------------- 상호작용 (서버) ----------------

        public override bool CanInteract(Interactor who) => base.CanInteract(who) && !Occupied && Data != null;
        public override string GetPrompt(Interactor who)
        {
            WeaponData d = Data;
            return $"{(d != null ? d.displayName : MountedGuns.Name(type))} 사용";
        }
        public override Vector3 FocusPoint => GripCenter;
        public override InteractMotion Motion => InteractMotion.Grab;

        public override void Interact(Interactor who)
        {
            if (!Auth || Occupied || who == null) return;
            var s = who.GetComponent<Survivor>();
            if (s == null || s.IsBot || Of(s) != null || !s.IsAlive || s.IsIncapacitated || s.IsPinned) return;
            if (s.Items != null) s.Items.Holster();
            SetOperator(s);
            WeaponData d = Data;
            if (d != null && d.sounds != null) NetFx.Sound(d.sounds.mount, GripCenter);
        }

        void SetOperator(Survivor s)
        {
            _offlineOp = s;
            _opSince = Time.time;
            if (IsSpawned) _operator.Value = s != null ? s.NetworkObjectId : Net.NoClient;
        }

        // 서버: 내려놓는다 (조작자 요청 · 조건이 깨짐). 과열·방향을 저장해 다음 조작자가 이어받는다
        public void ServerRelease(float heat, bool overheated, float yaw, float pitch)
        {
            if (!Auth || !Occupied) return;
            _state.Value = new StateNet { heat = Mathf.Clamp01(heat), overheated = overheated, at = Net.Now, yaw = yaw, pitch = pitch };
            SetOperator(null);
            WeaponData d = Data;
            if (d != null && d.sounds != null) NetFx.Sound(d.sounds.mount, GripCenter, 0.7f, 0.85f);
        }

        // 서버: 유탄 발사 (자동 유탄발사기 — 투사체는 투척물과 같은 네트워크 프리팹)
        public void ServerLaunch(Vector3 origin, Vector3 velocity, Survivor shooter)
        {
            ThrowableProjectile p = ThrowableProjectile.Launch(ThrowableType.Grenade40, origin, velocity, shooter);
            if (p != null) p.IgnoreColliders(transform);
        }

        void Update()
        {
            if (!Auth) return;
            if (IsSpawned && _operator.Value != Net.NoClient && Operator == null)
            {
                _operator.Value = Net.NoClient; // 조작자가 사라짐 (디스폰)
                return;
            }
            Survivor s = Operator;
            if (s == null) return;
            bool ok = s.IsAlive && !s.IsIncapacitated && !s.IsPinned && !s.IsBot && (s.SurvivorHealth == null || s.SurvivorHealth.DraggedBy == null);
            if (ok && Time.time - _opSince > 1f)
            {
                // 자리에서 밀려났다 (탱크 펀치·폭발 넉백·순간이동). 걸어 들어오는 첫 1초는 기다린다
                Vector3 d = s.transform.position - OperatorSpot(Yaw);
                d.y *= 0.5f;
                ok = d.sqrMagnitude < 1.7f * 1.7f;
            }
            if (ok) return;
            float heat = 0f, yaw = Yaw, pitch = Pitch;
            bool over = false;
            if (s.Weapons != null) s.Weapons.MountReport(out heat, out over);
            ServerRelease(heat, over, yaw, pitch);
        }

        // ---------------- 각 피어: 자세 · 연출 ----------------

        // 총 방향을 바로 적용 (조작자 소유자가 사격 전에, 다른 피어는 LateUpdate 에서)
        public void ApplyPose(float yaw, float pitch)
        {
            Yaw = yaw;
            Pitch = pitch;
            if (yawPivot != null) yawPivot.rotation = Quaternion.Euler(0f, yaw, 0f);
            if (pitchPivot != null) pitchPivot.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }

        // 한 발 연출 (섬광 · 탄피). 소리는 WeaponHandler 가 (총성 / 루프는 여기서)
        public void PlayShot()
        {
            if (model == null) return;
            model.PlayFlash();
            model.Eject(Data, true);
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            Survivor s = Operator;
            WeaponHandler w = s != null ? s.Weapons : null;
            WeaponData d = Data;
            byte flags = 0;
            MountNet m = default;
            bool owner = false;
            bool has = w != null && w.ReadMount(out m, out owner);
            if (s != _lastOp)
            {
                _lastOp = s;
                _opChangedAt = Time.time;
                _waitNet = has && !owner;
                _staleNet = m;
            }
            if (_waitNet && (Time.time - _opChangedAt > 1.5f || m.yaw != _staleNet.yaw || m.pitch != _staleNet.pitch || m.heat != _staleNet.heat)) _waitNet = false;
            if (has && _waitNet) has = false; // 아직 지난번 값 — 놓인 자세 그대로
            if (has)
            {
                if (owner) ApplyPose(m.yaw, m.pitch);
                else
                {
                    float k = 1f - Mathf.Exp(-16f * dt);
                    ApplyPose(Mathf.LerpAngle(Yaw, m.yaw, k), Mathf.Lerp(Pitch, m.pitch, k));
                }
                flags = m.flags;
                Heat01 = m.heat / 255f;
                Overheated = (flags & MountNet.Overheated) != 0;
            }
            else
            {
                // 아무도 안 잡음: 총구가 조금 처진 채 그 방향에 그대로, 과열은 식는다
                ApplyPose(Yaw, Mathf.MoveTowards(Pitch, 4f, 12f * dt));
                Heat01 = RestHeat(out bool over);
                Overheated = over;
                if (over) flags |= MountNet.Overheated;
            }
            UpdateEffects(d, flags, s != null && s.IsMine, dt);
        }

        void UpdateEffects(WeaponData d, byte flags, bool local, float dt)
        {
            bool firing = (flags & MountNet.Firing) != 0, spinning = (flags & MountNet.Spinning) != 0, over = (flags & MountNet.Overheated) != 0;
            bool wasSpin = (_lastFlags & MountNet.Spinning) != 0, wasOver = (_lastFlags & MountNet.Overheated) != 0;
            _lastFlags = flags;
            Transform at = pitchPivot != null ? pitchPivot : transform;
            WeaponSounds snd = d != null ? d.sounds : null;

            // 미니건 총열 회전 + 돌기 시작/멈춤 소리
            if (spinner != null)
            {
                float up = d != null && d.spinUpTime > 0f ? 2400f / d.spinUpTime : 4000f;
                _spinSpeed = Mathf.MoveTowards(_spinSpeed, spinning ? 2400f : 0f, (spinning ? up : 1300f) * dt);
                if (_spinSpeed > 0.5f) spinner.localRotation *= Quaternion.Euler(0f, 0f, _spinSpeed * dt);
            }
            if (snd != null && d.spinUpTime > 0f)
            {
                if (spinning && !wasSpin) Sfx.PlayAttached(snd.spinUp, at, Vector3.zero, 1f, 1f, 0f, local);
                else if (!spinning && wasSpin) Sfx.PlayAttached(snd.spinDown, at, Vector3.zero, 1f, 1f, 0f, local);
            }
            // 연사 루프 (미니건)
            bool loop = firing && d != null && d.loopFireSound && snd != null && snd.fireLoop != null;
            if (loop && !Sfx.IsPlaying(_loop)) _loop = Sfx.Loop(snd.fireLoop, Muzzle, 1f, local, false);
            else if (!loop && _loop != 0)
            {
                Sfx.Stop(_loop, 0.06f);
                _loop = 0;
            }
            // 과열: 증기 쉭
            if (over && !wasOver && snd != null) Sfx.PlayAttached(snd.overheat, at, Vector3.zero, 1f, 1f, 0f, local);

            // 달아오른 총열 (과열이면 깜빡임)
            if (heatGlow != null)
            {
                float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.35f, 1f, Heat01)) * 0.85f;
                if (over) a = Mathf.Max(a, 0.55f + 0.3f * Mathf.Sin(Time.time * 14f));
                bool on = a > 0.01f;
                if (heatGlow.enabled != on) heatGlow.enabled = on;
                if (on)
                {
                    if (_mpb == null) _mpb = new MaterialPropertyBlock();
                    _mpb.SetColor(BaseColorId, new Color(1f, 0.32f, 0.08f, a));
                    heatGlow.SetPropertyBlock(_mpb);
                }
            }
        }
    }
}
