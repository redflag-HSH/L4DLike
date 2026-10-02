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
    }
}
