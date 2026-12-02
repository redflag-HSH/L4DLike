using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 서버 → 모든 클라이언트 1회성 이벤트 통로 (씬마다 하나, [Game] 오브젝트). 사용은 NetFx 정적 API 로.
    // 서버(호스트)는 자기 화면에 바로 재생하고, 나머지 클라이언트에게 RPC 로 보낸다.
    public class NetEvents : NetworkBehaviour
    {
        public static NetEvents I { get; private set; }

        void Awake() => I = this;

        public override void OnDestroy()
        {
            if (I == this) I = null;
            base.OnDestroy();
        }

        public bool Ready => IsSpawned;

        [Rpc(SendTo.NotServer)]
        public void ToastRpc(string message, float seconds)
        {
            if (HUD.I != null) HUD.I.Toast(message, seconds);
        }

        [Rpc(SendTo.SpecifiedInParams)]
        public void ToastToRpc(string message, float seconds, RpcParams rpcParams)
        {
            if (HUD.I != null) HUD.I.Toast(message, seconds);
        }

        [Rpc(SendTo.NotServer)]
        public void SoundRpc(ushort id, Vector3 position, float volume, float pitch, float delay)
        {
            Sfx.Play(SoundIds.Get(id), position, volume, pitch, false, delay);
        }

        // follow 오브젝트를 따라가는 소리. 받는 쪽의 로컬 플레이어 소리면 가깝게
        [Rpc(SendTo.NotServer)]
        public void SoundAttachedRpc(ushort id, ulong follow, Vector3 offset, float volume, float pitch, float delay)
        {
            NetworkObject no = Net.Find(follow);
            if (no == null) return;
            Sfx.PlayAttached(SoundIds.Get(id), no.transform, offset, volume, pitch, delay, NetFx.IsLocal(no.transform));
        }

        [Rpc(SendTo.NotServer)]
        public void StingerRpc(byte id, float volume, bool force)
        {
            MusicDirector.Stinger(SoundIds.Stinger(id), volume, force);
        }

        [Rpc(SendTo.NotServer)]
        public void FxRpc(NetFx.FxKind kind, Vector3 position, Vector3 direction, int count)
        {
            NetFx.PlayLocal(kind, position, direction, count);
        }

        // ---------------- 빠른 대화·핑 (QuickChat) ----------------

        // 말한 사람 (그 피어가 조종하는 생존자): 서버로 → 서버가 들을 사람을 골라 보낸다
        public void SendQuick(Survivor me, byte msg, Vector3 point)
        {
            if (me == null) return;
            if (Net.IsAuthority) ServerQuick(me, msg, point);
            else if (IsSpawned) QuickRpc((byte)me.Slot, msg, point);
        }

        [Rpc(SendTo.Server, InvokePermission = RpcInvokePermission.Everyone)]
        void QuickRpc(byte slot, byte msg, Vector3 point, RpcParams p = default)
        {
            Survivor s = Survivor.BySlot(slot);
            if (s == null || s.ControllerId != p.Receive.SenderClientId) return; // 남의 슬롯으로 말할 수 없다
            ServerQuick(s, msg, point);
        }

        // 서버: 모닥불(숨은 역할)이면 근처(QuickChat.NearRange)에 있는 사람만, 아니면 모두 (말한 사람은 늘 자기 말을 본다)
        void ServerQuick(Survivor speaker, byte msg, Vector3 point)
        {
            bool near = GameRules.HiddenRoles;
            float r2 = QuickChat.NearRange * QuickChat.NearRange;
            var targets = new System.Collections.Generic.List<ulong>();
            bool local = false;
            foreach (Survivor s in Survivor.All)
            {
                if (s.IsBot) continue;
                bool hears = s == speaker || !near || (s.IsAlive && (s.Position - speaker.Position).sqrMagnitude <= r2);
                if (!hears) continue;
                if (s.ControllerId == Net.LocalClientId) local = true;
                else targets.Add(s.ControllerId);
            }
            if (local || !Net.IsOnline) QuickChat.Receive(speaker.Slot, msg, point);
            if (IsSpawned && targets.Count > 0) QuickShowRpc((byte)speaker.Slot, msg, point, RpcTarget.Group(targets, RpcTargetUse.Temp));
        }

        [Rpc(SendTo.SpecifiedInParams)]
        void QuickShowRpc(byte slot, byte msg, Vector3 point, RpcParams p) => QuickChat.Receive(slot, msg, point);
    }
}
