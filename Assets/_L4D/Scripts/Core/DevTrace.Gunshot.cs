#if UNITY_EDITOR || DEBUG
using System.Text;
using UnityEngine;

namespace L4D
{
    // 총성 거리 측정 (DevTools.GunshotTest): 리스너에서 거리 d 떨어진 곳에 총성을 하나씩 재생하고 0.7초 동안 리스너 출력의 최대 피크를 잰다.
    //   기본 = 위로 25° 비스듬한 방향 (땅·벽에 가리지 않게 — 거리 감쇠만), ground = 수평 (레벨 지형의 차폐 포함).
    //   음악·환경음은 측정하는 동안 0 (끝나면 원래 값으로), 쏘기 전 0.4초 동안의 바닥 소음도 같이 잰다
    public partial class DevTrace
    {
        public static string GunshotStatus = "idle";

        public static void BeginGunshotTest(WeaponSounds sounds, float[] distances, bool ground)
        {
            _ = I;
            _i.StartCoroutine(_i.GunshotLoop(sounds, distances, ground));
        }

        System.Collections.IEnumerator GunshotLoop(WeaponSounds sounds, float[] distances, bool ground)
        {
            SoundDef def = sounds.fire, far = sounds.fireFar;
            GunshotStatus = "running";
            float amb = GameSettings.Ambience, music = GameSettings.Music;
            GameSettings.Ambience = 0f;
            GameSettings.Music = 0f;
            var sb = new StringBuilder($"{def.id} max={def.maxDistance:0}m + {(far != null && far.IsValid ? $"{far.id} {far.fadeInFrom:0}~{far.fadeInTo:0}m→max {far.maxDistance:0}m" : "먼 층 없음")} {(ground ? "수평(차폐 포함)" : "위 25°(차폐 없음)")} |");
            var data = new float[1024];
            yield return new WaitForSecondsRealtime(1.5f); // 음악·환경음이 줄어들 때까지
            float refPeak = -1f;
            foreach (float d in distances)
            {
                Transform listener = Sfx.Listener;
                ThirdPersonCamera cam = HUD.I != null ? HUD.I.cam : null;
                if (listener == null) break;
                Vector3 fwd = cam != null ? cam.PlanarForward : Vector3.forward;
                Vector3 dir = ground ? fwd : Quaternion.AngleAxis(-25f, Vector3.Cross(Vector3.up, fwd)) * fwd;

                // 바닥 소음
                float floor = 0f;
                for (float t = 0f; t < 0.4f; t += Time.unscaledDeltaTime)
                {
                    floor = Mathf.Max(floor, Peak(data));
                    yield return null;
                }
                Sfx.PlayGunshot(sounds, listener.position + dir * d);
                float delay = d / Sfx.SpeedOfSound;
                float peak = 0f;
                for (float t = 0f; t < 0.7f + Mathf.Min(delay, 2f); t += Time.unscaledDeltaTime)
                {
                    peak = Mathf.Max(peak, Peak(data));
                    yield return null;
                }
                if (refPeak < 0f) refPeak = Mathf.Max(peak, 1e-5f);
                float gNear = Sfx.DistanceGain(def, d), gFar = far != null ? Sfx.DistanceGain(far, d) : 0f;
                sb.Append($" {d:0}m: ");
                if (gNear <= 0f && gFar <= 0f) sb.Append("들리지 않음 (두 층 모두 거리 밖)");
                else sb.Append($"가까운 {Db(gNear)} · 먼 {Db(gFar)}dB(지연 {Mathf.Min(delay, 2f):0.00}s) · 측정 피크 {Db(peak)}dB (첫 거리 대비 {Db(peak / refPeak)}dB, 소음 {Db(floor)}dB){(peak <= floor * 1.4f ? " ≈ 소음 수준" : "")}");
                sb.Append(" |");
                yield return new WaitForSecondsRealtime(far != null ? 2.2f : 0.8f); // 꼬리(에코) 끝나게
            }
            GameSettings.Ambience = amb;
            GameSettings.Music = music;
            GunshotStatus = sb.ToString();
        }

        static float Peak(float[] data)
        {
            AudioListener.GetOutputData(data, 0);
            float p = 0f;
            foreach (float s in data) p = Mathf.Max(p, Mathf.Abs(s));
            return p;
        }

        static string Db(float v) => (20f * Mathf.Log10(Mathf.Max(v, 1e-6f))).ToString("F1");
    }
}
#endif
