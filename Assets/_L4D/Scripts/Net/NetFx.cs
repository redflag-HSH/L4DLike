using Unity.Netcode;
using UnityEngine;

namespace L4D
{
    // 서버 코드에서 쓰는 "모두에게 보여주기/들려주기" API.
    // 서버(또는 오프라인)에서 호출하면 자기 화면에 재생 + NetEvents 로 클라이언트에 전달. 클라이언트에서 호출하면 자기 화면에만.
    public static class NetFx
    {
        public enum FxKind : byte { Blood, Bile, BileBurst, Smoke, ImpactEnv, ImpactFlesh }

        static NetEvents Channel
        {
            get
            {
                NetEvents e = NetEvents.I;
                return e != null && e.Ready && Net.IsOnline && Net.IsAuthority ? e : null;
            }
        }

        // 이 Transform 이 이 클라이언트가 조종하는 생존자인가 (가까운 소리 처리)
        public static bool IsLocal(Transform t)
        {
            Survivor s = Survivor.Local;
            return s != null && t != null && t.IsChildOf(s.transform);
        }

        // ---------------- HUD ----------------

        public static void Toast(string message, float seconds = 3f)
        {
            if (string.IsNullOrEmpty(message)) return;
            if (HUD.I != null) HUD.I.Toast(message, seconds);
            Channel?.ToastRpc(message, seconds);
        }

        // 한 생존자를 조종하는 플레이어에게만 (봇이면 무시)
        public static void ToastTo(Survivor who, string message, float seconds = 3f)
        {
            if (who == null || string.IsNullOrEmpty(message) || who.IsBot) return;
            if (who.IsMine)
            {
                if (HUD.I != null) HUD.I.Toast(message, seconds);
                return;
            }
            NetEvents e = Channel;
            if (e != null) e.ToastToRpc(message, seconds, e.RpcTarget.Single(who.ControllerId, RpcTargetUse.Temp));
        }

        // ---------------- Sound ----------------

        public static void Sound(SoundDef def, Vector3 position, float volume = 1f, float pitch = 1f, float delay = 0f)
        {
            if (def == null || !def.IsValid) return;
            Sfx.Play(def, position, volume, pitch, false, delay);
            NetEvents e = Channel;
            if (e != null) e.SoundRpc(SoundIds.Of(def), position, volume, pitch, delay);
        }

        // 스폰된 네트워크 오브젝트를 따라가는 소리 (offset 은 월드 기준)
        public static void SoundAttached(SoundDef def, Component follow, Vector3 offset = default, float volume = 1f, float pitch = 1f, float delay = 0f)
        {
            if (def == null || !def.IsValid || follow == null) return;
            Transform t = follow.transform;
            Sfx.PlayAttached(def, t, offset, volume, pitch, delay, IsLocal(t));
            NetEvents e = Channel;
            if (e == null) return;
            ulong id = Net.IdOf(follow);
            if (id == Net.NoClient) e.SoundRpc(SoundIds.Of(def), t.position + offset, volume, pitch, delay);
            else e.SoundAttachedRpc(SoundIds.Of(def), id, offset, volume, pitch, delay);
        }

        public static void Stinger(AudioClip clip, float volume = 1f, bool force = false)
        {
            if (clip == null) return;
            MusicDirector.Stinger(clip, volume, force);
            Channel?.StingerRpc(SoundIds.StingerOf(clip), volume, force);
        }

        // ---------------- Particles ----------------

        public static void BloodBurst(Vector3 point, Vector3 direction, int count) => Fx(FxKind.Blood, point, direction, count);
        public static void Bile(Vector3 origin, Vector3 forward) => Fx(FxKind.Bile, origin, forward, 0);
        public static void BileBurst(Vector3 center) => Fx(FxKind.BileBurst, center, Vector3.up, 0);
        public static void SmokeBurst(Vector3 center) => Fx(FxKind.Smoke, center, Vector3.up, 0);
        public static void Impact(Vector3 point, Vector3 normal, Surface surface) =>
            Fx(surface == Surface.Flesh ? FxKind.ImpactFlesh : FxKind.ImpactEnv, point, normal, 0);

        static void Fx(FxKind kind, Vector3 position, Vector3 direction, int count)
        {
            PlayLocal(kind, position, direction, count);
            Channel?.FxRpc(kind, position, direction, count);
        }

        public static void PlayLocal(FxKind kind, Vector3 position, Vector3 direction, int count)
        {
            switch (kind)
            {
                case FxKind.Blood: FX.BloodBurst(position, direction, count); break;
                case FxKind.Bile: FX.Bile(position, direction); break;
                case FxKind.BileBurst: FX.BileBurst(position); break;
                case FxKind.Smoke: FX.SmokeBurst(position); break;
                case FxKind.ImpactEnv: FX.Impact(position, direction, Surface.Environment); break;
                case FxKind.ImpactFlesh: FX.Impact(position, direction, Surface.Flesh); break;
            }
        }
    }
}
