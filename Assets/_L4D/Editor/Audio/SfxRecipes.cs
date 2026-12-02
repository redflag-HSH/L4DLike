using UnityEngine;
using static L4D.EditorTools.Synth;

namespace L4D.EditorTools
{
    // 효과음 레시피: (난수, 변형 번호) → 샘플 버퍼. AudioFactory 가 WAV 로 저장한다.
    // 소리는 층(트랜지언트/몸통/꼬리)을 겹쳐 만들고, 최종 레벨은 정규화 후 SoundDef.volume 으로 맞춘다.
    public static class SfxRecipes
    {
        static float[] Finish(float[] y, float peak = 0.89f) => TrimTail(Normalize(DcBlock(y), peak));

        // 옷/천 마찰: 대역 잡음을 불규칙한 진폭으로
        static void Cloth(float[] y, Rng rng, float at, float dur, float gain, float fc = 2200f)
        {
            var s = new Svf(fc, 0.8f);
            int start = Samples(at), n = Samples(dur);
            float env = 0f, target = 0f;
            for (int i = 0; i < n; i++)
            {
                int j = start + i;
                if (j >= y.Length) break;
                if (i % 400 == 0) target = rng.Value;
                env += (target - env) * 0.004f;
                s.Process(rng.Bi);
                if (j >= 0) y[j] += s.BandNorm * env * Hann(i / (float)n) * gain;
            }
        }

        // ================= Weapons =================

        public class Gun
        {
            public float crackHp = 1800f, crackTau = 0.008f, crackGain = 1f;
            public float bodyFrom = 5500f, bodyTo = 400f, bodyTau = 0.05f, bodyGain = 1f;
            public float thump = 110f, thumpTau = 0.05f, thumpGain = 0.8f;
            public float mechFreq = 3500f, mechGain = 0.12f, mechAt = 0.03f;
            public float drive = 2.5f;
            public float tail = 1f, reverb = 0.22f, room = 0.8f;
            public float[] echoTimes = { 0.11f, 0.23f, 0.41f };
            public float[] echoGains = { 0.22f, 0.14f, 0.08f };
            public float rumbleTau = 0.3f, rumbleGain = 0.12f;
        }

        public static readonly Gun Pistol = new Gun
        {
            crackHp = 1600f, crackTau = 0.008f, bodyFrom = 5500f, bodyTo = 500f, bodyTau = 0.045f,
            thump = 130f, thumpTau = 0.045f, thumpGain = 0.7f, mechFreq = 3800f, mechAt = 0.035f, drive = 2.2f,
            tail = 0.9f, reverb = 0.2f, echoTimes = new[] { 0.1f, 0.21f, 0.37f }, echoGains = new[] { 0.2f, 0.12f, 0.07f },
            rumbleTau = 0.25f, rumbleGain = 0.1f,
        };

        public static readonly Gun Smg = new Gun
        {
            crackHp = 2200f, crackTau = 0.006f, crackGain = 0.9f, bodyFrom = 6500f, bodyTo = 700f, bodyTau = 0.03f, bodyGain = 0.9f,
            thump = 150f, thumpTau = 0.03f, thumpGain = 0.55f, mechFreq = 4200f, mechGain = 0.1f, mechAt = 0.025f, drive = 2.8f,
            tail = 0.55f, reverb = 0.14f, echoTimes = new[] { 0.09f, 0.19f }, echoGains = new[] { 0.16f, 0.08f },
            rumbleTau = 0.18f, rumbleGain = 0.07f,
        };

        public static readonly Gun Rifle = new Gun
        {
            crackHp = 1800f, crackTau = 0.008f, crackGain = 1.1f, bodyFrom = 6000f, bodyTo = 320f, bodyTau = 0.065f, bodyGain = 1.1f,
            thump = 90f, thumpTau = 0.065f, thumpGain = 0.9f, mechFreq = 3000f, mechAt = 0.03f, drive = 3f,
            tail = 1.2f, reverb = 0.24f, echoTimes = new[] { 0.12f, 0.25f, 0.44f }, echoGains = new[] { 0.24f, 0.15f, 0.09f },
            rumbleTau = 0.4f, rumbleGain = 0.14f,
        };

        public static readonly Gun Shotgun = new Gun
        {
            crackHp = 1200f, crackTau = 0.01f, crackGain = 0.9f, bodyFrom = 4000f, bodyTo = 160f, bodyTau = 0.11f, bodyGain = 1.3f,
            thump = 62f, thumpTau = 0.11f, thumpGain = 1.2f, mechFreq = 2500f, mechGain = 0.1f, mechAt = 0.04f, drive = 3.4f,
            tail = 1.5f, reverb = 0.28f, echoTimes = new[] { 0.13f, 0.27f, 0.48f }, echoGains = new[] { 0.26f, 0.17f, 0.1f },
            rumbleTau = 0.5f, rumbleGain = 0.18f,
        };

        public static readonly Gun Hunting = new Gun
        {
            crackHp = 2600f, crackTau = 0.005f, crackGain = 1.3f, bodyFrom = 7000f, bodyTo = 220f, bodyTau = 0.085f, bodyGain = 1.1f,
            thump = 75f, thumpTau = 0.09f, thumpGain = 1f, mechFreq = 2800f, mechAt = 0.05f, drive = 3.2f,
            tail = 1.8f, reverb = 0.28f, echoTimes = new[] { 0.15f, 0.31f, 0.55f, 0.8f }, echoGains = new[] { 0.28f, 0.18f, 0.11f, 0.06f },
            rumbleTau = 0.6f, rumbleGain = 0.18f,
        };

        // 총성: 크랙(고역 잡음) + 몸통(닫히는 로우패스 잡음) + 저역 쿵 + 기계음 → 포화 → 건물 에코 + 저역 롤링 + 리버브
        public static float[] Gunshot(Gun g, Rng rng)
        {
            float j = rng.Range(0.93f, 1.07f);
            var y = Buffer(0.5f);
            AddNoise(y, rng, 0f, 0.0003f, g.crackTau * j, F.High, g.crackHp, 0.7f, g.crackGain);
            AddNoise(y, rng, 0f, 0.0008f, g.bodyTau * j, F.Low, g.bodyFrom, 0.9f, g.bodyGain, g.bodyTo);
            AddMode(y, 0f, g.thump * j, g.thumpTau, g.thumpGain, 0.55f, 0.001f);
            AddClick(y, rng, g.mechAt, g.mechFreq, g.mechGain, 0.002f, 0.01f);
            Drive(y, g.drive);

            float[] e = Echoes(y, g.echoTimes, g.echoGains, 1600f, g.tail);
            var rumble = Buffer(g.tail);
            AddNoise(rumble, rng, 0.005f, 0.02f, g.rumbleTau, F.Low, 700f, 0.7f, g.rumbleGain, 180f);
            Mix(e, rumble);
            float[] r = Reverb(e, g.room, 0.55f, g.reverb, 1f, 0.3f, 0.015f, 4500f);
            return Finish(FadeOut(r, 0.05f));
        }

        // 먼 총성 (멀리서 들리는 층 — Sfx.PlayGunshot 이 거리·음속 지연으로 섞는다): 크랙 없이 공기에 고역이 깎인 둔탁한 "퍽" + 낮은 쿵
        //   + 먼 건물·지형에 부딪혀 돌아오는 메아리 여러 번 + 길게 굴러가는 저역 울림. 전체를 2.2kHz 아래로
        public class FarGun
        {
            public float popFc = 1200f, popTau = 0.045f, popGain = 1f, popAttack = 0.003f;
            public float thump = 85f, thumpTau = 0.12f, thumpGain = 0.85f;
            public float[] echoTimes = { 0.32f, 0.68f, 1.1f, 1.62f };
            public float[] echoGains = { 0.5f, 0.34f, 0.22f, 0.12f };
            public float echoLp = 750f;
            public float rumbleAt = 0.05f, rumbleTau = 0.9f, rumbleGain = 0.32f, rumbleFc = 520f;
            public float tail = 2.2f, reverb = 0.42f, room = 0.9f, hiCut = 2200f;
        }

        public static readonly FarGun PistolFar = new FarGun
        {
            popFc = 1350f, popTau = 0.032f, thump = 115f, thumpTau = 0.08f, thumpGain = 0.65f,
            echoTimes = new[] { 0.28f, 0.6f, 1.0f }, echoGains = new[] { 0.42f, 0.26f, 0.14f },
            rumbleTau = 0.55f, rumbleGain = 0.22f, tail = 1.6f, reverb = 0.36f,
        };

        public static readonly FarGun SmgFar = new FarGun
        {
            popFc = 1450f, popTau = 0.028f, thump = 125f, thumpTau = 0.07f, thumpGain = 0.55f,
            echoTimes = new[] { 0.26f, 0.55f, 0.92f }, echoGains = new[] { 0.36f, 0.22f, 0.12f },
            rumbleTau = 0.45f, rumbleGain = 0.18f, tail = 1.3f, reverb = 0.3f,
        };

        public static readonly FarGun RifleFar = new FarGun
        {
            popFc = 1300f, popTau = 0.042f, thump = 85f, thumpTau = 0.11f, thumpGain = 0.85f,
            rumbleTau = 0.95f, rumbleGain = 0.32f, tail = 2.3f, reverb = 0.42f,
        };

        public static readonly FarGun ShotgunFar = new FarGun
        {
            popFc = 900f, popTau = 0.07f, popAttack = 0.005f, thump = 60f, thumpTau = 0.16f, thumpGain = 1f,
            echoTimes = new[] { 0.36f, 0.75f, 1.2f, 1.75f }, echoGains = new[] { 0.4f, 0.28f, 0.18f, 0.1f },
            rumbleTau = 1.15f, rumbleGain = 0.4f, rumbleFc = 420f, tail = 2.5f, reverb = 0.46f,
        };

        public static readonly FarGun HuntingFar = new FarGun
        {
            popFc = 1600f, popTau = 0.038f, popAttack = 0.002f, thump = 70f, thumpTau = 0.14f, thumpGain = 1f,
            echoTimes = new[] { 0.4f, 0.85f, 1.35f, 1.95f, 2.5f }, echoGains = new[] { 0.45f, 0.32f, 0.22f, 0.13f, 0.07f },
            rumbleTau = 1.35f, rumbleGain = 0.42f, rumbleFc = 460f, tail = 3f, reverb = 0.48f, hiCut = 2600f,
        };

        // 소음기 (벡터): 먼 곳에선 작은 "톡" + 짧은 울림뿐
        public static readonly FarGun VectorFar = new FarGun
        {
            popFc = 700f, popTau = 0.025f, thump = 150f, thumpTau = 0.05f, thumpGain = 0.55f,
            echoTimes = new[] { 0.22f, 0.48f }, echoGains = new[] { 0.25f, 0.12f },
            rumbleTau = 0.25f, rumbleGain = 0.08f, tail = 0.8f, reverb = 0.22f, room = 0.7f, hiCut = 1500f,
        };

        public static float[] DistantShot(FarGun g, Rng rng)
        {
            float j = rng.Range(0.92f, 1.08f);
            var y = Buffer(0.45f);
            AddNoise(y, rng, 0f, g.popAttack, g.popTau * j, F.Low, g.popFc * j, 0.8f, g.popGain, g.popFc * 0.35f);
            AddMode(y, 0f, g.thump * j, g.thumpTau, g.thumpGain, 0.7f, 0.004f);
            Drive(y, 1.4f);
            // 메아리 시간은 변형마다 조금씩 (같은 지형이라도 매번 똑같지 않게)
            var times = new float[g.echoTimes.Length];
            for (int i = 0; i < times.Length; i++) times[i] = g.echoTimes[i] * rng.Range(0.85f, 1.15f);
            float[] e = Echoes(y, times, g.echoGains, g.echoLp, g.tail);
            var rumble = Buffer(g.tail);
            AddNoise(rumble, rng, g.rumbleAt, 0.12f, g.rumbleTau, F.Low, g.rumbleFc, 0.7f, g.rumbleGain, 110f);
            Mix(e, rumble);
            float[] r = Reverb(e, g.room, 0.7f, g.reverb, 1f, 1.2f, 0.03f, 1800f);
            r = Filter(r, F.Low, g.hiCut, 0.7f);
            return Finish(FadeOut(r, 0.3f));
        }

        // 소음기 총성 (벡터): 크랙·폭음 대신 둔탁한 "퍽" (닫힌 로우패스 잡음 + 낮은 쿵) + 크게 들리는 노리쇠 철컥, 짧은 잔향
        public static float[] SuppressedShot(Rng rng)
        {
            float j = rng.Range(0.93f, 1.07f);
            var y = Buffer(0.35f);
            AddNoise(y, rng, 0f, 0.0006f, 0.018f * j, F.Low, 2600f, 0.8f, 0.9f, 500f);   // 퍽
            AddNoise(y, rng, 0f, 0.0003f, 0.004f, F.High, 3000f, 0.7f, 0.18f);         // 가스 새는 쉭
            AddMode(y, 0f, 170f * j, 0.025f, 0.55f, 0.55f, 0.001f);                    // 낮은 쿵
            AddClick(y, rng, 0.012f, 3600f, 0.45f, 0.002f, 0.012f);                    // 노리쇠 후퇴
            AddClick(y, rng, 0.034f, 3000f, 0.35f, 0.002f, 0.015f);                    // 노리쇠 전진
            Drive(y, 1.6f);
            float[] r = Reverb(y, 0.5f, 0.5f, 0.08f, 1f, 0.3f, 0.01f, 3500f);
            return Finish(FadeOut(r, 0.04f));
        }

        // ---------------- 거치 무기 ----------------

        // 중기관총 (.50 구경): 소총보다 낮고 두꺼운 폭음 + 긴 쿵 + 무거운 노리쇠
        public static readonly Gun HeavyMg = new Gun
        {
            crackHp = 1500f, crackTau = 0.01f, crackGain = 1.2f, bodyFrom = 5200f, bodyTo = 180f, bodyTau = 0.095f, bodyGain = 1.35f,
            thump = 52f, thumpTau = 0.11f, thumpGain = 1.35f, mechFreq = 2100f, mechGain = 0.22f, mechAt = 0.045f, drive = 3.5f,
            tail = 1.9f, reverb = 0.3f, echoTimes = new[] { 0.14f, 0.29f, 0.5f, 0.76f }, echoGains = new[] { 0.3f, 0.2f, 0.12f, 0.07f },
            rumbleTau = 0.75f, rumbleGain = 0.24f,
        };

        public static readonly FarGun HeavyMgFar = new FarGun
        {
            popFc = 1100f, popTau = 0.06f, popAttack = 0.004f, thump = 62f, thumpTau = 0.15f, thumpGain = 1f,
            echoTimes = new[] { 0.38f, 0.8f, 1.28f, 1.85f }, echoGains = new[] { 0.46f, 0.32f, 0.2f, 0.11f },
            rumbleTau = 1.2f, rumbleGain = 0.4f, rumbleFc = 440f, tail = 2.6f, reverb = 0.45f,
        };

        // 미니건 연사 (루프 1초): 30발/초 짧은 총성 + 모터 윙 + 도는 총열 바람. 1초에 정확히 30발이라 이음새가 맞는다
        public static float[] MinigunLoop(Rng rng)
        {
            const float loop = 1f, fade = 0.3f;
            var y = Buffer(loop + fade + 0.05f);
            for (int k = 0; k * (1f / 30f) < loop + fade; k++)
            {
                float at = k / 30f;
                float j = rng.Range(0.94f, 1.06f);
                AddNoise(y, rng, at, 0.0003f, 0.005f * j, F.High, 2100f, 0.7f, 0.55f);
                AddNoise(y, rng, at, 0.0006f, 0.018f * j, F.Low, 4800f, 0.9f, 0.75f, 450f);
                AddMode(y, at, 105f * j, 0.022f, 0.5f, 0.6f, 0.001f);
            }
            var motor = new Osc();
            var whine = new Svf(1400f, 3f);
            var wind = new Svf(700f, 0.6f);
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                whine.Process(motor.Next(Wave.Saw, 240f * (1f + 0.004f * Mathf.Sin(TwoPiF * 5f * t))));
                wind.Process(rng.Bi);
                y[i] += whine.Band * 0.07f + wind.Band * 0.18f;
            }
            Drive(y, 2.2f);
            float[] l = LoopCrossfade(Normalize(y), loop, fade);
            return Normalize(LoopReverb(l, 0.7f, 0.5f, 0.2f), 0.85f);
        }

        // 미니건 총열이 돌기 시작 (0.55초) / 멈춤 (1.4초): 모터 윙의 높이·세기가 오르내린다
        public static float[] MinigunSpin(Rng rng, bool up)
        {
            float dur = up ? 0.55f : 1.4f;
            var y = Buffer(dur + 0.2f);
            var motor = new Osc();
            var whine = new Svf(1400f, 3f);
            var wind = new Svf(700f, 0.6f);
            int n = Samples(dur);
            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float k = up ? u * u * (3f - 2f * u) : 1f - u;
                whine.Process(motor.Next(Wave.Saw, Mathf.Lerp(50f, 240f, k)));
                wind.Process(rng.Bi);
                float amp = up ? Mathf.Lerp(0.3f, 1f, k) : k * k;
                y[i] = (whine.Band * 0.35f + wind.Band * 0.6f * k) * amp;
            }
            AddClick(y, rng, up ? 0f : 0.02f, 1800f, 0.4f, 0.003f, 0.02f); // 클러치
            return Finish(Reverb(y, 0.6f, 0.5f, 0.15f, 1f, 0.4f));
        }

        // 자동 유탄발사기: 낮은 "퐁" + 가스 + 무거운 노리쇠 철컥 두 번
        public static float[] LauncherFire(Rng rng)
        {
            float j = rng.Range(0.94f, 1.06f);
            var y = Buffer(0.6f);
            AddMode(y, 0f, 68f * j, 0.09f, 1.1f, 0.65f, 0.002f);
            AddNoise(y, rng, 0f, 0.001f, 0.045f * j, F.Low, 1100f, 0.8f, 0.9f, 250f);
            AddNoise(y, rng, 0f, 0.0004f, 0.006f, F.High, 2600f, 0.7f, 0.25f);
            AddClick(y, rng, 0.05f, 2400f, 0.55f, 0.003f, 0.02f);
            AddClick(y, rng, 0.13f, 2000f, 0.5f, 0.003f, 0.025f);
            AddMode(y, 0.13f, 210f, 0.03f, 0.35f);
            Drive(y, 1.8f);
            float[] r = Reverb(y, 0.75f, 0.55f, 0.22f, 1f, 0.9f, 0.015f, 4000f);
            return Finish(FadeOut(r, 0.08f));
        }

        // 과열: 달아오른 총열의 증기 쉭 + 식으며 나는 금속 틱
        public static float[] SteamHiss(Rng rng)
        {
            var y = Buffer(1.8f);
            AddNoise(y, rng, 0f, 0.03f, 0.55f, F.High, 3800f, 0.6f, 0.8f, 2600f);
            AddNoise(y, rng, 0f, 0.01f, 0.12f, F.Band, 1800f, 1.2f, 0.4f);
            for (int k = 0; k < 6; k++) AddClick(y, rng, 0.25f + k * rng.Range(0.12f, 0.22f), rng.Range(3500f, 5200f), 0.18f, 0.002f, 0.01f);
            return Finish(y);
        }

        // weight: 0 = 권총(가볍고 높음) ~ 1 = 소총(무겁고 낮음)
        public static float[] MagOut(Rng rng, float weight)
        {
            var y = Buffer(0.4f);
            float f = Mathf.Lerp(3800f, 2600f, weight);
            AddClick(y, rng, 0.01f, f, 0.8f, 0.002f, 0.012f);
            AddSlide(y, rng, 0.03f, Mathf.Lerp(0.08f, 0.13f, weight), f * 0.8f, f * 0.45f, 0.5f);
            Cloth(y, rng, 0.03f, 0.12f, 0.15f, 1500f);
            return Finish(y);
        }

        public static float[] MagIn(Rng rng, float weight)
        {
            var y = Buffer(0.4f);
            float f = Mathf.Lerp(3400f, 2300f, weight);
            float slide = Mathf.Lerp(0.06f, 0.1f, weight);
            AddSlide(y, rng, 0f, slide, f * 0.4f, f * 0.8f, 0.45f);
            AddClick(y, rng, slide, f, 1f, 0.003f, 0.02f);                  // 딸깍
            AddMode(y, slide, Mathf.Lerp(260f, 180f, weight), 0.03f, 0.5f); // 손바닥으로 탁
            AddNoise(y, rng, slide, 0.001f, 0.02f, F.Low, 900f, 0.7f, 0.4f);
            return Finish(y);
        }

        // 슬라이드/장전 손잡이: 당김(클릭+마찰) → 놓음(철컥)
        public static float[] Rack(Rng rng, float weight)
        {
            var y = Buffer(0.5f);
            float f = Mathf.Lerp(3200f, 2200f, weight);
            AddClick(y, rng, 0f, f * 1.1f, 0.5f, 0.002f, 0.01f);
            AddSlide(y, rng, 0.005f, 0.07f, f * 0.6f, f * 0.9f, 0.4f);
            float release = Mathf.Lerp(0.11f, 0.15f, weight);
            AddSlide(y, rng, release - 0.03f, 0.04f, f, f * 0.6f, 0.35f);
            AddClick(y, rng, release, f * 0.85f, 1f, 0.003f, 0.03f);
            AddMode(y, release, Mathf.Lerp(420f, 300f, weight), 0.04f, 0.4f);
            return Finish(y);
        }

        public static float[] ShellInsert(Rng rng)
        {
            var y = Buffer(0.3f);
            AddSlide(y, rng, 0f, 0.05f, 1800f, 3200f, 0.4f);
            AddClick(y, rng, 0.05f, 2400f, 0.8f, 0.002f, 0.015f);
            AddMode(y, 0.05f, 220f, 0.025f, 0.35f); // 탄피 바닥 뭉툭한 소리
            return Finish(y);
        }

        // 펌프 액션: 뒤로 철컥 → 앞으로 철컥
        public static float[] Pump(Rng rng)
        {
            var y = Buffer(0.5f);
            AddSlide(y, rng, 0f, 0.09f, 1400f, 900f, 0.5f);
            AddClick(y, rng, 0.09f, 1900f, 1f, 0.003f, 0.03f);
            AddMode(y, 0.09f, 180f, 0.04f, 0.6f);
            AddSlide(y, rng, 0.14f, 0.08f, 900f, 1500f, 0.5f);
            AddClick(y, rng, 0.22f, 2200f, 1.1f, 0.003f, 0.035f);
            AddMode(y, 0.22f, 210f, 0.04f, 0.7f);
            return Finish(y);
        }

        public static float[] DryFire(Rng rng)
        {
            var y = Buffer(0.15f);
            AddClick(y, rng, 0.005f, 4200f, 1f, 0.0015f, 0.008f);
            AddClick(y, rng, 0.012f, 1800f, 0.4f, 0.002f, 0.006f);
            return Finish(y);
        }

        public static float[] Draw(Rng rng, float weight)
        {
            var y = Buffer(0.45f);
            Cloth(y, rng, 0f, 0.25f, 0.5f);
            AddClick(y, rng, 0.2f, Mathf.Lerp(3000f, 2000f, weight), 0.6f, 0.002f, 0.015f);
            AddRattle(y, rng, 0.2f, 0.08f, 3, 2500f, 5000f, 0.15f);
            return Finish(y);
        }

        public static float[] ShoveSwing(Rng rng)
        {
            var y = Buffer(0.35f);
            AddWhoosh(y, rng, 0f, 0.24f, 350f, 1500f, 1f);
            Cloth(y, rng, 0f, 0.2f, 0.3f);
            return Finish(y);
        }

        public static float[] ShoveHit(Rng rng)
        {
            var y = Buffer(0.3f);
            AddMode(y, 0f, rng.Range(95f, 120f), 0.05f, 1f, 0.6f, 0.001f); // 몸통 쿵
            AddNoise(y, rng, 0f, 0.001f, 0.025f, F.Low, 1200f, 0.8f, 0.8f);
            AddNoise(y, rng, 0.002f, 0.0005f, 0.012f, F.BandNorm, 2000f, 1f, 0.5f); // 옷 퍽
            Drive(y, 1.8f);
            return Finish(y);
        }

        // 근접무기 휘두르기: weight 0 = 마체테(짧고 높은 휙) ~ 1 = 도끼(길고 낮은 휘잉)
        public static float[] MeleeSwing(Rng rng, float weight)
        {
            float dur = Mathf.Lerp(0.22f, 0.42f, weight);
            var y = Buffer(dur + 0.15f);
            AddWhoosh(y, rng, 0f, dur, Mathf.Lerp(700f, 260f, weight), Mathf.Lerp(3200f, 1300f, weight), 1f);
            Cloth(y, rng, 0f, dur * 0.8f, 0.25f);
            return Finish(y);
        }

        // 근접 타격 (살): 둔탁한 쿵 + 젖은 퍽 + 뼈 딱
        public static float[] MeleeFlesh(Rng rng)
        {
            var y = Buffer(0.45f);
            AddMode(y, 0f, rng.Range(80f, 105f), 0.07f, 1f, 0.55f, 0.001f);
            AddNoise(y, rng, 0f, 0.001f, 0.05f, F.Low, 900f, 0.8f, 0.9f);
            AddNoise(y, rng, 0.003f, 0.0005f, 0.03f, F.BandNorm, 1600f, 1.2f, 0.6f);
            AddClick(y, rng, 0.004f, rng.Range(2200f, 3000f), 0.35f, 0.002f, 0.01f);
            Drive(y, 2f);
            return Finish(y);
        }

        // 근접 타격 (벽/바닥): 딱딱한 충격 + 짧은 울림
        public static float[] MeleeWall(Rng rng)
        {
            var y = Buffer(0.4f);
            AddClick(y, rng, 0f, rng.Range(1800f, 2400f), 0.8f, 0.003f, 0.03f);
            AddMode(y, 0f, rng.Range(300f, 420f), 0.05f, 0.5f, 0.9f, 0.0005f);
            AddNoise(y, rng, 0f, 0.0005f, 0.04f, F.Band, 2500f, 1f, 0.6f);
            Drive(y, 1.5f);
            return Finish(y);
        }

        // ================= Impacts =================

        public static float[] BulletFlesh(Rng rng)
        {
            var y = Buffer(0.3f);
            AddNoise(y, rng, 0f, 0.0005f, 0.02f, F.BandNorm, rng.Range(550f, 850f), 0.9f, 1f);
            AddMode(y, 0f, rng.Range(140f, 190f), 0.03f, 0.7f, 0.6f);
            AddNoise(y, rng, 0.004f, 0.002f, 0.05f, F.Low, 1500f, 0.7f, 0.35f);
            AddBubbles(y, rng, 0.01f, 0.08f, 4, 500f, 1200f, 0.15f);
            Drive(y, 1.6f);
            return Finish(y);
        }

        public static float[] BulletHeadshot(Rng rng)
        {
            var y = Buffer(0.35f);
            AddNoise(y, rng, 0f, 0.0002f, 0.004f, F.High, 2500f, 0.7f, 1f);
            AddRattle(y, rng, 0.002f, 0.035f, 8, 1200f, 3500f, 0.5f); // 뼈 부서짐
            AddNoise(y, rng, 0.003f, 0.001f, 0.03f, F.BandNorm, 700f, 0.8f, 0.8f);
            AddMode(y, 0f, 170f, 0.035f, 0.6f, 0.6f);
            AddBubbles(y, rng, 0.02f, 0.12f, 6, 400f, 1100f, 0.2f);
            Drive(y, 2f);
            return Finish(y);
        }

        public static float[] BulletConcrete(Rng rng, bool ricochet)
        {
            var y = Buffer(ricochet ? 0.7f : 0.35f);
            AddNoise(y, rng, 0f, 0.0002f, 0.005f, F.High, 1800f, 0.7f, 1f);
            AddNoise(y, rng, 0f, 0.0005f, 0.015f, F.BandNorm, rng.Range(700f, 1100f), 1.2f, 0.6f);
            AddRattle(y, rng, 0.01f, 0.15f, 7, 2000f, 6000f, 0.25f);                  // 파편
            AddNoise(y, rng, 0.005f, 0.01f, 0.08f, F.BandNorm, 3000f, 0.6f, 0.08f);  // 먼지
            if (ricochet)
            {
                float f0 = rng.Range(2800f, 4200f), f1 = f0 * rng.Range(0.45f, 0.6f), dur = rng.Range(0.3f, 0.5f);
                AddTone(y, 0.01f, dur, Wave.Sine, u => Mathf.Lerp(f0, f1, u) * (1f + 0.02f * Mathf.Sin(u * 60f)),
                    u => Mathf.Pow(1f - u, 1.5f) * Mathf.Min(1f, u * 30f), 0.35f);
            }
            return Finish(Reverb(y, 0.5f, 0.6f, 0.12f, 1f, 0.2f));
        }

        public static float[] BulletMetal(Rng rng)
        {
            var y = Buffer(0.9f);
            AddNoise(y, rng, 0f, 0.0002f, 0.004f, F.High, 2500f, 0.7f, 0.9f);
            float b = rng.Range(0.9f, 1.1f);
            AddMode(y, 0f, 523f * b, 0.35f, 0.4f);
            AddMode(y, 0f, 1312f * b, 0.22f, 0.3f);
            AddMode(y, 0f, 2271f * b, 0.15f, 0.25f);
            AddMode(y, 0f, 3452f * b, 0.08f, 0.2f);
            AddMode(y, 0f, 180f, 0.04f, 0.4f); // 판금 쿵
            return Finish(y);
        }

        // 황동 탄피가 바닥에 한 번 튕김: 작은 관의 비조화 고음 모드 + 짧은 클릭 (튕길 때마다 따로 재생)
        public static float[] CasingBrass(Rng rng)
        {
            var y = Buffer(0.3f);
            float b = rng.Range(0.85f, 1.15f);
            AddClick(y, rng, 0f, 5200f * b, 0.6f, 0.0008f, 0.006f);
            AddMode(y, 0.0005f, 3150f * b, 0.07f, 0.55f);
            AddMode(y, 0.0005f, 5480f * b, 0.05f, 0.4f);
            AddMode(y, 0.0005f, 7930f * b, 0.035f, 0.28f);
            AddMode(y, 0.0005f, 10200f * b, 0.02f, 0.15f);
            AddNoise(y, rng, 0f, 0.0003f, 0.004f, F.High, 4000f, 0.7f, 0.25f);
            return Finish(y, 0.8f);
        }

        // 산탄 탄피(플라스틱 몸통 + 황동 바닥)가 튕김: 둔한 톡 + 약한 금속기
        public static float[] CasingShell(Rng rng)
        {
            var y = Buffer(0.2f);
            float b = rng.Range(0.88f, 1.12f);
            AddClick(y, rng, 0f, 2100f * b, 0.8f, 0.001f, 0.01f);
            AddMode(y, 0.0005f, 640f * b, 0.022f, 0.6f);
            AddMode(y, 0.0005f, 1480f * b, 0.016f, 0.35f);
            AddMode(y, 0.0005f, 3900f * b, 0.03f, 0.12f);
            AddNoise(y, rng, 0f, 0.0005f, 0.008f, F.BandNorm, 1800f, 1f, 0.3f);
            return Finish(y, 0.8f);
        }

        public static float[] UiHeadshot(Rng rng)
        {
            var y = Buffer(0.15f);
            AddClick(y, rng, 0f, 3600f, 0.8f, 0.0015f, 0.02f);
            AddMode(y, 0.002f, 1800f, 0.03f, 0.25f);
            AddNoise(y, rng, 0.003f, 0.001f, 0.02f, F.BandNorm, 900f, 1f, 0.3f);
            return Finish(y);
        }

        // ================= Survivor =================

        public static float[] Footstep(Rng rng)
        {
            var y = Buffer(0.3f);
            AddMode(y, 0f, rng.Range(70f, 95f), 0.025f, 0.6f, 0.7f, 0.002f); // 뒤꿈치
            AddNoise(y, rng, 0f, 0.002f, 0.02f, F.Low, 1200f, 0.7f, 0.5f);
            float scuff = rng.Range(0.012f, 0.025f);
            AddNoise(y, rng, scuff, 0.004f, rng.Range(0.03f, 0.05f), F.BandNorm, rng.Range(2200f, 3500f), 0.9f, 0.35f); // 모래 긁힘
            AddRattle(y, rng, scuff, 0.04f, 3, 3000f, 7000f, 0.06f);
            return Finish(y);
        }

        public static float[] Land(Rng rng)
        {
            var y = Buffer(0.5f);
            AddMode(y, 0f, 65f, 0.07f, 1f, 0.6f, 0.002f);
            AddNoise(y, rng, 0f, 0.002f, 0.05f, F.Low, 900f, 0.7f, 0.7f);
            AddNoise(y, rng, 0.01f, 0.005f, 0.06f, F.BandNorm, 2800f, 0.8f, 0.3f);
            AddRattle(y, rng, 0.02f, 0.12f, 6, 2000f, 5000f, 0.15f); // 장비 덜그럭
            Cloth(y, rng, 0f, 0.2f, 0.25f);
            return Finish(y);
        }

        // 뛰어넘기/올라서기: 손바닥으로 짚는 퍽 + 몸이 넘어가는 휙 + 옷/장비
        public static float[] Vault(Rng rng)
        {
            var y = Buffer(0.6f);
            AddNoise(y, rng, 0f, 0.0008f, 0.016f, F.BandNorm, rng.Range(1300f, 1800f), 0.9f, 0.8f); // 손바닥
            AddMode(y, 0f, rng.Range(120f, 150f), 0.035f, 0.55f, 0.8f, 0.001f);                      // 짚은 면 쿵
            AddWhoosh(y, rng, 0.05f, 0.32f, 280f, 1100f, 0.55f);
            Cloth(y, rng, 0.03f, 0.32f, 0.45f);
            AddRattle(y, rng, 0.1f, 0.22f, 5, 2000f, 5200f, 0.12f); // 장비 덜그럭
            return Finish(y);
        }

        // 슬라이딩: 바닥을 긁는 마찰 (밝은 잡음이 어두워지며 잦아듦) + 자갈 튐 + 옷 쓸림
        public static float[] Slide(Rng rng)
        {
            var y = Buffer(1.0f);
            AddNoise(y, rng, 0f, 0.003f, 0.03f, F.Low, 700f, 0.7f, 0.6f);           // 주저앉는 쿵
            AddSlide(y, rng, 0.01f, 0.85f, 3200f, 900f, 0.75f, 1.1f);
            AddSlide(y, rng, 0.02f, 0.8f, 1400f, 400f, 0.45f, 0.8f);
            AddRattle(y, rng, 0.05f, 0.6f, 12, 2500f, 6500f, 0.1f, 0.9f);       // 자갈
            Cloth(y, rng, 0f, 0.7f, 0.35f, 1600f);
            return Finish(FadeOut(y, 0.2f));
        }

        public static float[] EarRing()
        {
            var y = Buffer(2.6f);
            AddTone(y, 0f, 2.6f, Wave.Sine, u => 3150f, u => Mathf.Min(1f, u * 40f) * Mathf.Exp(-u * 2.2f), 0.5f);
            AddTone(y, 0f, 2.6f, Wave.Sine, u => 3290f, u => Mathf.Min(1f, u * 40f) * Mathf.Exp(-u * 2.6f), 0.35f);
            return Normalize(FadeOut(y, 0.3f), 0.6f);
        }

        // 목소리 음색: 기본 음높이 + 성도 크기
        public struct Timbre
        {
            public float f0, formant, breath;
        }

        public static readonly Timbre LowVoice = new Timbre { f0 = 125f, formant = 1f, breath = 0.18f };
        public static readonly Timbre HighVoice = new Timbre { f0 = 225f, formant = 1.17f, breath = 0.22f };

        public static float[] Hurt(Timbre t, Rng rng, int v)
        {
            float dur = rng.Range(0.2f, 0.34f);
            float p0 = t.f0 * rng.Range(1.25f, 1.5f), p1 = t.f0 * rng.Range(0.85f, 1f);
            return Finish(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => Mathf.Lerp(p0, p1, Smooth(u)), amp = u => AD(u * dur, 0.015f, dur * 0.35f),
                from = v % 2 == 0 ? Vowel.UH : Vowel.A, to = Vowel.UH, formantShift = t.formant,
                breath = t.breath + 0.1f, jitter = 0.03f, shimmer = 0.12f, rough = 0.15f, drive = 1.8f,
            }, rng));
        }

        public static float[] HurtBig(Timbre t, Rng rng)
        {
            float dur = rng.Range(0.45f, 0.6f);
            float p0 = t.f0 * rng.Range(1.6f, 1.8f), p1 = t.f0 * 1.15f;
            return Finish(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => u < 0.1f ? Mathf.Lerp(p0 * 0.85f, p0, u / 0.1f) : Mathf.Lerp(p0, p1, (u - 0.1f) / 0.9f),
                amp = u => AD(u * dur, 0.02f, dur * 0.45f), from = Vowel.A, to = Vowel.O, formantShift = t.formant,
                breath = t.breath + 0.08f, jitter = 0.04f, shimmer = 0.15f, rough = 0.35f, drive = 2.8f,
            }, rng));
        }

        public static float[] Incap(Timbre t, Rng rng)
        {
            const float dur = 1.2f;
            var y = Buffer(1.9f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = dur, pitch = u => t.f0 * (1.4f + 0.45f * Mathf.Sin(u * Mathf.PI) - 0.5f * u),
                amp = u => AHR(u * dur, 0.04f, dur * 0.5f, dur * 0.45f), from = Vowel.A, to = Vowel.O, formantShift = t.formant,
                breath = t.breath + 0.12f, jitter = 0.04f, shimmer = 0.15f, rough = 0.4f, drive = 2.6f, vibratoRate = 6f, vibratoDepth = 0.03f,
            }, rng));
            Mix(y, Voice(new VoiceSpec // 헐떡임
            {
                duration = 0.45f, pitch = u => t.f0 * 1.2f, amp = u => Hann(u), from = Vowel.A, to = Vowel.UH,
                formantShift = t.formant, breath = 0.85f,
            }, rng), 0.35f, 1.3f);
            return Finish(y);
        }

        public static float[] Death(Timbre t, Rng rng)
        {
            const float dur = 1f;
            return Finish(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => t.f0 * Mathf.Lerp(1.3f, 0.6f, u), amp = u => AD(u * dur, 0.03f, 0.35f),
                from = Vowel.A, to = Vowel.U, formantShift = t.formant, breath = 0.45f, jitter = 0.05f, shimmer = 0.2f,
                rough = 0.45f, fry = 0.3f, drive = 2f,
            }, rng));
        }

        // 도움 요청: 두 음절 외침 / 긴 비명
        public static float[] Help(Timbre t, Rng rng, int v)
        {
            var y = Buffer(1f);
            if (v == 2)
            {
                const float d = 0.6f;
                Mix(y, Voice(new VoiceSpec
                {
                    duration = d, pitch = u => t.f0 * (1.8f + 0.2f * Mathf.Sin(u * Mathf.PI) - 0.3f * u), amp = u => AHR(u * d, 0.03f, 0.3f, 0.27f),
                    from = Vowel.AE, to = Vowel.A, formantShift = t.formant, breath = 0.22f, jitter = 0.03f, rough = 0.2f, drive = 2.4f,
                }, rng));
                return Finish(y);
            }
            float d1 = rng.Range(0.18f, 0.25f), d2 = rng.Range(0.3f, 0.4f);
            float a = t.f0 * rng.Range(1.6f, 1.8f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = d1, pitch = u => a * (1f + 0.12f * u), amp = u => AD(u * d1, 0.02f, d1 * 0.5f),
                from = Vowel.E, to = Vowel.E, formantShift = t.formant, breath = 0.2f, jitter = 0.03f, drive = 2.2f,
            }, rng));
            Mix(y, Voice(new VoiceSpec
            {
                duration = d2, pitch = u => a * Mathf.Lerp(1.12f, 0.85f, u), amp = u => AD(u * d2, 0.02f, d2 * 0.4f),
                from = v == 0 ? Vowel.A : Vowel.O, to = Vowel.UH, formantShift = t.formant, breath = 0.22f, jitter = 0.03f, rough = 0.15f, drive = 2.2f,
            }, rng), 1f, d1 + 0.05f);
            return Finish(y);
        }

        // 소생: 헉 (들숨) + 하아 (날숨)
        public static float[] Revive(Timbre t, Rng rng)
        {
            var y = Buffer(1f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = 0.3f, pitch = u => t.f0 * 1.6f, amp = u => AD(u * 0.3f, 0.05f, 0.1f), from = Vowel.I, to = Vowel.A,
                formantShift = t.formant, breath = 0.85f,
            }, rng));
            Mix(y, Voice(new VoiceSpec
            {
                duration = 0.5f, pitch = u => t.f0 * Mathf.Lerp(1.1f, 0.9f, u), amp = u => Hann(u), from = Vowel.A, to = Vowel.UH,
                formantShift = t.formant, breath = 0.75f,
            }, rng), 0.7f, 0.4f);
            return Finish(y);
        }

        // 담즙: 구역질 (욱-욱-우웩)
        public static float[] Gag(Timbre t, Rng rng)
        {
            const float dur = 0.75f;
            var y = Buffer(1f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = dur, pitch = u => t.f0 * (0.9f + 0.25f * Mathf.Sin(u * 11f)),
                amp = u => Mathf.Pow(Mathf.Abs(Mathf.Sin(u * 3f * Mathf.PI)), 0.6f) * (0.6f + 0.4f * u),
                from = Vowel.U, to = Vowel.A, formantShift = t.formant, breath = 0.45f, jitter = 0.06f, shimmer = 0.3f, rough = 0.7f, drive = 3.5f,
            }, rng));
            AddBubbles(y, rng, 0.4f, 0.4f, 8, 250f, 700f, 0.2f);
            return Finish(y);
        }

        // ================= Items =================

        // 지퍼: 빠른 클릭 열
        public static float[] MedkitOpen(Rng rng)
        {
            var y = Buffer(0.55f);
            float t = 0.02f, period = 0.006f;
            while (t < 0.42f)
            {
                float u = t / 0.42f;
                AddClick(y, rng, t, 2500f + u * 2500f, rng.Range(0.3f, 0.6f), 0.0008f, 0f);
                t += period * rng.Range(0.8f, 1.2f);
                period = Mathf.Lerp(0.006f, 0.0045f, u);
            }
            Cloth(y, rng, 0f, 0.5f, 0.3f);
            return Finish(y);
        }

        // 붕대/거즈 부스럭 (루프 2초)
        public static float[] BandageLoop(Rng rng)
        {
            var y = Buffer(2.5f);
            for (int k = 0; k < 14; k++) Cloth(y, rng, rng.Range(0f, 2.2f), rng.Range(0.15f, 0.4f), rng.Range(0.3f, 0.8f), rng.Range(1600f, 3200f));
            AddRattle(y, rng, 0f, 2.5f, 25, 2500f, 6000f, 0.12f, 0f);
            return Normalize(LoopCrossfade(Normalize(y), 2f, 0.5f), 0.8f);
        }

        // 테이프 찢기 + 똑딱
        public static float[] MedkitDone(Rng rng)
        {
            var y = Buffer(0.5f);
            AddRattle(y, rng, 0f, 0.25f, 40, 2000f, 6000f, 0.5f, 0f);
            AddSlide(y, rng, 0f, 0.25f, 2500f, 4500f, 0.4f, 0.7f);
            AddClick(y, rng, 0.33f, 2200f, 0.8f);
            return Finish(y);
        }

        public static float[] PillsRattle(Rng rng)
        {
            var y = Buffer(0.55f);
            for (int s = 0; s < 3; s++)
            {
                float at = 0.02f + s * 0.14f;
                AddRattle(y, rng, at, 0.06f, 10, 3000f, 6500f, 0.5f, 0.3f);
                AddNoise(y, rng, at, 0.002f, 0.02f, F.BandNorm, 1200f, 2f, 0.15f); // 병 울림
            }
            return Finish(y);
        }

        // 뚜껑 딸깍 + 알약 쏟기 + 꿀꺽
        public static float[] PillsUse(Rng rng)
        {
            var y = Buffer(0.9f);
            AddClick(y, rng, 0f, 2800f, 0.7f);
            AddRattle(y, rng, 0.05f, 0.18f, 14, 3000f, 6500f, 0.45f);
            AddTone(y, 0.5f, 0.12f, Wave.Sine, u => Mathf.Lerp(260f, 130f, u), u => Mathf.Sin(u * Mathf.PI), 0.7f);
            AddNoise(y, rng, 0.5f, 0.01f, 0.04f, F.BandNorm, 600f, 1.5f, 0.3f);
            return Finish(y);
        }

        public static float[] PickupWeapon(Rng rng)
        {
            var y = Buffer(0.5f);
            Cloth(y, rng, 0f, 0.25f, 0.4f);
            AddClick(y, rng, 0.12f, 2300f, 1f, 0.003f, 0.03f);
            AddMode(y, 0.12f, 300f, 0.04f, 0.4f);
            AddRattle(y, rng, 0.14f, 0.12f, 5, 2500f, 5500f, 0.25f);
            AddClick(y, rng, 0.28f, 3100f, 0.5f);
            return Finish(y);
        }

        public static float[] PickupAmmo(Rng rng)
        {
            var y = Buffer(0.6f);
            AddRattle(y, rng, 0.02f, 0.3f, 22, 1500f, 4500f, 0.7f, 0.5f);
            AddMode(y, 0.02f, 160f, 0.05f, 0.5f);
            AddNoise(y, rng, 0.02f, 0.002f, 0.04f, F.Low, 900f, 0.7f, 0.4f);
            Cloth(y, rng, 0.1f, 0.3f, 0.3f);
            return Finish(y);
        }

        // 손전등 스위치: 고무 버튼을 누르는 딸깍 + 놓는 딸깍 (짧고 건조하게)
        public static float[] FlashlightClick(Rng rng)
        {
            var y = Buffer(0.18f);
            AddClick(y, rng, 0f, 3400f, 0.9f, 0.0015f, 0.01f);
            AddClick(y, rng, 0.004f, 1500f, 0.35f, 0.002f, 0.006f);
            AddClick(y, rng, 0.07f, 2600f, 0.5f, 0.0015f, 0.008f);
            Filter(y, F.High, 600f);
            return Finish(y);
        }

        // 가방 지퍼 (인벤토리 열기·닫기 — InventoryView, 2026-12-01): 이빨이 하나씩 물리는 아주 짧은 딸깍(초당 110~380개, 당기는 속도 곡선)
        //   + 이빨 사이를 긁는 대역 잡음 + 끝의 손잡이 딸깍 + 천 부스럭. 열기 = 느리게 시작해 빨라지다 끝에서 늦춤(긁힘이 올라감),
        //   닫기 = 빠르게 시작해 끝에 느려지며 맞물림(조금 낮고 끝에 툭). 변형 1 은 중간에 한 번 멈칫
        public static float[] Zipper(Rng rng, int v, bool open)
        {
            float dur = rng.Range(0.34f, 0.42f) * (open ? 1f : 0.9f);
            var y = Buffer(dur + 0.25f);
            const float t0 = 0.03f;
            float pitch = open ? 1f : 0.86f;
            float t = 0f;
            while (t < dur)
            {
                float u = t / dur;
                float rate = open
                    ? Mathf.Lerp(110f, 380f, Mathf.SmoothStep(0f, 1f, Mathf.Min(1f, u * 1.3f))) * (u > 0.85f ? Mathf.Lerp(1f, 0.55f, (u - 0.85f) / 0.15f) : 1f)
                    : Mathf.Lerp(360f, 115f, u * u);
                if (v % 3 == 1 && u > 0.42f && u < 0.52f) rate *= 0.3f; // 멈칫
                float g = rng.Range(0.45f, 1f) * Mathf.Lerp(0.55f, 1f, Mathf.Sin(u * Mathf.PI));
                AddClick(y, rng, t0 + t, rng.Range(3200f, 5600f) * pitch, g * 0.62f, 0.0005f, 0.0025f);
                t += 1f / (rate * rng.Range(0.85f, 1.15f));
            }
            AddSlide(y, rng, t0, dur, open ? 2600f * pitch : 4200f * pitch, open ? 4800f * pitch : 2300f * pitch, 0.35f, 1.6f);
            // 끝: 손잡이 딸깍 (닫기는 맞물리는 툭을 더)
            AddClick(y, rng, t0 + dur + 0.01f, 2600f * pitch, 0.3f, 0.002f, 0.02f);
            if (!open) AddMode(y, t0 + dur + 0.012f, 190f, 0.03f, 0.25f);
            Cloth(y, rng, 0f, dur + 0.15f, 0.35f, 1800f);
            Filter(y, F.High, 600f);
            return Finish(y, 0.8f);
        }

        public static float[] PickupItem(Rng rng)
        {
            var y = Buffer(0.4f);
            Cloth(y, rng, 0f, 0.3f, 0.6f);
            AddClick(y, rng, 0.15f, 1800f, 0.4f, 0.002f, 0.008f);
            return Finish(y);
        }

        // ================= Common Infected =================
        // 좀비 성도: 크고 탁함 (formant 0.88, 넓은 대역폭), 기식/으르렁 많이

        public static float[] Groan(Rng rng, int v)
        {
            float dur = rng.Range(1.1f, 2.1f), f0 = rng.Range(75f, 105f);
            bool two = v % 2 == 1;
            return Finish(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => f0 * (1f + 0.25f * Mathf.Sin(u * Mathf.PI) - 0.15f * u),
                amp = two ? u => Hann(Mathf.Clamp01(u / 0.45f)) + 0.8f * Hann(Mathf.Clamp01((u - 0.5f) / 0.5f)) : u => Mathf.Pow(Hann(u), 0.7f),
                from = Vowel.UH, to = v % 3 == 0 ? Vowel.U : Vowel.O, formantShift = 0.88f, bandwidth = 1.6f,
                breath = 0.4f, jitter = 0.05f, shimmer = 0.25f, rough = 0.55f, growlRate = rng.Range(25f, 40f), fry = 0.5f, drive = 1.8f,
            }, rng));
        }

        // 추적: 거친 숨 + 으르렁을 2~3 번 끊어서
        public static float[] Snarl(Rng rng, int v)
        {
            float dur = rng.Range(0.6f, 1f), f0 = rng.Range(130f, 190f);
            int bursts = 2 + v % 2;
            return Finish(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => f0 * (1f + 0.2f * Mathf.Sin(u * bursts * Mathf.PI * 2f)),
                amp = u => Mathf.Pow(Mathf.Abs(Mathf.Sin(u * bursts * Mathf.PI)), 0.8f) * (1f - 0.3f * u),
                from = Vowel.A, to = Vowel.AE, vowelBlend = u => 0.5f + 0.5f * Mathf.Sin(u * bursts * Mathf.PI * 2f),
                formantShift = 0.9f, bandwidth = 1.5f, breath = 0.55f, jitter = 0.06f, shimmer = 0.3f, rough = 0.7f, growlRate = 45f, drive = 3.2f,
            }, rng));
        }

        // 발견 비명: 치솟았다 떨어지는 날카로운 외침
        public static float[] Alert(Rng rng, int v)
        {
            float dur = rng.Range(0.8f, 1.3f), f0 = rng.Range(360f, 560f);
            float[] y = Voice(new VoiceSpec
            {
                duration = dur,
                pitch = u => f0 * (0.75f + 0.45f * Smooth(Mathf.Clamp01(u * 4f)) - 0.35f * Mathf.Clamp01((u - 0.5f) * 2f)),
                amp = u => AHR(u * dur, 0.05f, dur * 0.4f, dur * 0.55f), from = Vowel.AE, to = Vowel.A, formantShift = 1.05f, bandwidth = 1.3f,
                breath = 0.35f, jitter = 0.04f, shimmer = 0.2f, rough = 0.35f, drive = 5f, vibratoRate = 7f, vibratoDepth = 0.02f, brightness = 1.4f,
            }, rng);
            return Finish(Reverb(y, 0.6f, 0.5f, 0.12f, 1f, 0.4f));
        }

        // 포효 (2026-12-01 좀비 개편): 발견한 좀비가 서서 1.8초 동안 지르면 호드가 온다 — 숨을 들이켜는 쉬익 → 낮은 으르렁 + 높은 울부짖음이 점점 커진다.
        // 끝까지 들려야 호드 (중간에 죽이거나 밀치면 끊김). 발견 비명(Alert)보다 길고 낮고 크다
        public static float[] ZombieRoar(Rng rng, int v)
        {
            const float dur = 1.8f;
            var y = Buffer(dur + 1.2f);
            AddNoise(y, rng, 0f, 0.25f, 0.12f, F.Band, 1600f, 1.1f, 0.22f, 2600f); // 들숨
            float lo = rng.Range(115f, 150f), hi = rng.Range(360f, 460f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = dur - 0.25f,
                pitch = u => lo * (1f + 0.55f * Smooth(u)),
                amp = u => Mathf.Pow(Mathf.Clamp01(u * 1.3f), 1.4f) * Mathf.Clamp01((1f - u) * 7f),
                from = Vowel.UH, to = Vowel.A, formantShift = 0.85f, bandwidth = 1.6f, breath = 0.4f, jitter = 0.05f, shimmer = 0.25f, rough = 0.8f, drive = 6f,
            }, rng), 0.85f, 0.25f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = dur - 0.45f,
                pitch = u => hi * (0.78f + 0.5f * Smooth(u)),
                amp = u => Mathf.Pow(Mathf.Clamp01(u * 1.15f), 2f) * Mathf.Clamp01((1f - u) * 6f),
                from = Vowel.AE, to = Vowel.A, formantShift = 1.05f, bandwidth = 1.3f, breath = 0.3f, jitter = 0.04f, rough = 0.4f, drive = 5f,
                vibratoRate = 6f, vibratoDepth = 0.03f, brightness = 1.3f,
            }, rng), 0.6f, 0.45f);
            return Finish(Reverb(y, 0.75f, 0.5f, 0.22f, 1f, 1f));
        }

        // 잠든 좀비의 경고 인식 (0.9초): 확 들이켜는 콧김 + 짧게 치솟았다 가라앉는 그르렁 ("흐읍 — 그르릉?")
        public static float[] ZombieSleepWarn(Rng rng, int v)
        {
            var y = Buffer(1.3f);
            AddNoise(y, rng, 0f, 0.04f, 0.12f, F.Band, 1300f, 1.6f, 0.22f, 2200f); // 콧김
            float f0 = rng.Range(85f, 110f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = 0.75f,
                pitch = u => f0 * (1f + 0.45f * Mathf.Sin(Mathf.Clamp01(u * 1.6f) * Mathf.PI * 0.5f) - 0.3f * Mathf.Clamp01(u - 0.5f)),
                amp = u => Mathf.Clamp01(u * 8f) * Mathf.Clamp01((1f - u) * 3f) * (0.8f + 0.2f * Mathf.Sin(u * 44f)),
                from = Vowel.UH, to = Vowel.O, formantShift = 0.8f, bandwidth = 1.7f, breath = 0.5f, jitter = 0.07f, shimmer = 0.3f, rough = 0.9f, drive = 4.5f,
            }, rng), 0.75f, 0.1f);
            return Finish(Reverb(y, 0.4f, 0.5f, 0.12f, 1f, 1f));
        }

        public static float[] ZombieAttack(Rng rng)
        {
            var y = Buffer(0.5f);
            float f0 = rng.Range(150f, 190f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = 0.28f, pitch = u => f0 * Mathf.Lerp(1f, 0.75f, u), amp = u => AD(u * 0.28f, 0.02f, 0.1f),
                from = Vowel.A, to = Vowel.UH, formantShift = 0.9f, bandwidth = 1.5f, breath = 0.45f, rough = 0.6f, drive = 3.5f,
            }, rng), 0.8f);
            AddWhoosh(y, rng, 0.08f, 0.2f, 500f, 1800f, 0.6f);
            return Finish(y);
        }

        // 좀비 공격이 생존자에게 맞음: 찰싹 + 할퀴기
        public static float[] ZombieHit(Rng rng)
        {
            var y = Buffer(0.3f);
            AddNoise(y, rng, 0f, 0.0005f, 0.012f, F.BandNorm, rng.Range(1100f, 1500f), 0.8f, 1f);
            AddMode(y, 0f, 130f, 0.03f, 0.6f, 0.7f);
            AddSlide(y, rng, 0.01f, 0.07f, 4500f, 2500f, 0.5f, 1f);
            AddSlide(y, rng, 0.04f, 0.06f, 3800f, 2200f, 0.35f, 1f);
            Drive(y, 1.5f);
            return Finish(y);
        }

        public static float[] Stagger(Rng rng)
        {
            const float dur = 0.28f;
            float f0 = rng.Range(105f, 135f);
            return Finish(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => f0 * Mathf.Lerp(1f, 0.7f, u), amp = u => AD(u * dur, 0.01f, 0.1f),
                from = Vowel.UH, to = Vowel.U, formantShift = 0.9f, bandwidth = 1.5f, breath = 0.5f, rough = 0.4f, drive = 2.2f,
            }, rng));
        }

        // 사망: 떨어지는 꾸르륵 신음 + 액체 거품 + 마지막 숨
        public static float[] ZombieDeath(Rng rng, int v)
        {
            float dur = rng.Range(0.6f, 1.1f), f0 = rng.Range(150f, 210f);
            float[] y = Resize(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => f0 * Mathf.Lerp(1.1f, 0.35f, Mathf.Pow(u, 0.7f)), amp = u => AD(u * dur, 0.02f, dur * 0.4f),
                from = Vowel.A, to = Vowel.U, formantShift = 0.9f, bandwidth = 1.7f, breath = 0.5f, jitter = 0.07f,
                rough = 0.65f, fry = 0.6f, drive = 2.5f,
            }, rng), dur + 0.4f);
            AddBubbles(y, rng, dur * 0.3f, dur * 0.8f, rng.Int(8, 15), 250f, 800f, 0.25f);
            AddNoise(y, rng, dur * 0.7f, 0.1f, 0.2f, F.BandNorm, 1200f, 0.7f, 0.15f);
            return Finish(y);
        }

        public static float[] BodyFall(Rng rng)
        {
            var y = Buffer(0.6f);
            AddMode(y, 0f, rng.Range(55f, 70f), 0.09f, 1f, 0.7f, 0.003f);
            AddNoise(y, rng, 0f, 0.003f, 0.06f, F.Low, 700f, 0.7f, 0.7f);
            Cloth(y, rng, 0f, 0.15f, 0.3f);
            float t2 = rng.Range(0.1f, 0.16f);
            AddMode(y, t2, 75f, 0.05f, 0.45f, 0.7f, 0.002f); // 팔다리가 한 번 더 탁
            AddNoise(y, rng, t2, 0.002f, 0.03f, F.Low, 1000f, 0.7f, 0.3f);
            return Finish(y);
        }

        public static float[] Gib(Rng rng)
        {
            var y = Buffer(0.6f);
            AddNoise(y, rng, 0f, 0.0003f, 0.005f, F.High, 2000f, 0.7f, 0.9f);
            AddNoise(y, rng, 0f, 0.002f, 0.06f, F.Low, 1500f, 0.8f, 1f, 400f);
            AddBubbles(y, rng, 0.01f, 0.25f, 16, 300f, 1300f, 0.3f);
            AddRattle(y, rng, 0f, 0.05f, 6, 1200f, 3000f, 0.4f);
            Drive(y, 2f);
            return Finish(y);
        }

        // 호드 함성: 비명 여러 개를 겹치고 멀리서 들리게 (로우패스 + 큰 잔향) + 발 구르는 우르르
        public static float[] HordeRoar(Rng rng)
        {
            var y = Buffer(3.2f);
            for (int k = 0; k < 14; k++)
                Mix(y, Alert(new Rng(rng.Int(0, int.MaxValue)), k), rng.Range(0.25f, 0.6f), rng.Range(0f, 1.6f));
            AddNoise(y, rng, 0.2f, 0.8f, 0.9f, F.Low, 250f, 0.7f, 0.5f);
            Filter(y, F.Low, 2600f, 0.6f);
            return Finish(FadeOut(Reverb(y, 0.9f, 0.5f, 0.5f, 0.8f, 1.5f, 0.03f, 3000f), 0.8f));
        }

        // ================= Special Infected =================

        public static float[] HunterIdle(Rng rng, int v)
        {
            float dur = rng.Range(0.8f, 1.2f), f0 = rng.Range(170f, 230f);
            float[] y = Voice(new VoiceSpec
            {
                duration = dur, pitch = u => f0 * Mathf.Lerp(1.1f, 0.9f, u), amp = u => Mathf.Pow(Hann(u), 0.6f),
                from = Vowel.A, to = Vowel.E, formantShift = 0.95f, bandwidth = 1.4f, breath = 0.6f, rough = 0.5f, drive = 2.5f,
            }, rng);
            AddNoise(y, rng, dur * 0.15f, dur * 0.2f, dur * 0.25f, F.High, 3500f, 0.7f, 0.25f); // 쉬익
            return Finish(y);
        }

        // 도약 직전 비명: 음높이가 치솟는다 (플레이어가 피하거나 밀칠 신호)
        public static float[] HunterWarn(Rng rng)
        {
            const float dur = 0.75f;
            float[] y = Voice(new VoiceSpec
            {
                duration = dur, pitch = u => Mathf.Lerp(380f, 950f, Smooth(u)), amp = u => AHR(u * dur, 0.04f, 0.4f, 0.3f),
                from = Vowel.AE, to = Vowel.I, formantShift = 1.1f, breath = 0.3f, rough = 0.25f, drive = 5.5f, brightness = 1.6f,
                vibratoRate = 9f, vibratoDepth = 0.03f,
            }, rng);
            return Finish(Reverb(y, 0.6f, 0.5f, 0.12f, 1f, 0.4f));
        }

        public static float[] HunterPounce(Rng rng)
        {
            var y = Buffer(0.9f);
            AddMode(y, 0f, 70f, 0.09f, 1f, 0.6f, 0.002f);
            AddNoise(y, rng, 0f, 0.002f, 0.05f, F.Low, 1200f, 0.7f, 0.8f);
            Cloth(y, rng, 0f, 0.2f, 0.4f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = 0.6f, pitch = u => Mathf.Lerp(520f, 380f, u), amp = u => AD(u * 0.6f, 0.02f, 0.25f),
                from = Vowel.A, to = Vowel.AE, formantShift = 1.05f, breath = 0.35f, rough = 0.5f, drive = 5f,
            }, rng), 0.7f, 0.02f);
            return Finish(y);
        }

        public static float[] HunterShred(Rng rng)
        {
            var y = Buffer(0.35f);
            AddSlide(y, rng, 0f, 0.06f, 5000f, 2500f, 0.8f, 1f);
            AddSlide(y, rng, 0.07f, 0.06f, 4500f, 2200f, 0.7f, 1f);
            AddNoise(y, rng, 0.01f, 0.001f, 0.03f, F.BandNorm, 700f, 0.8f, 0.7f);
            AddBubbles(y, rng, 0.02f, 0.15f, 5, 400f, 1000f, 0.2f);
            Drive(y, 1.6f);
            return Finish(y);
        }

        public static float[] HunterDeath(Rng rng)
        {
            const float dur = 0.9f;
            return Finish(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => Mathf.Lerp(480f, 140f, u), amp = u => AD(u * dur, 0.02f, 0.35f),
                from = Vowel.AE, to = Vowel.U, formantShift = 1.05f, breath = 0.4f, rough = 0.5f, drive = 4f,
            }, rng));
        }

        // 부머: 아주 낮은 꾸르륵 트림 + 뱃속 거품
        public static float[] BoomerIdle(Rng rng, int v)
        {
            float dur = rng.Range(0.8f, 1.5f), f0 = rng.Range(55f, 80f), wob = rng.Range(2f, 4f);
            float[] y = Resize(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => f0 * (1f + 0.3f * Mathf.Sin(u * Mathf.PI * wob)), amp = u => Mathf.Pow(Hann(u), 0.5f),
                from = Vowel.O, to = Vowel.U, formantShift = 0.78f, bandwidth = 1.8f, breath = 0.35f, jitter = 0.08f, shimmer = 0.35f,
                rough = 0.75f, growlRate = 22f, fry = 0.8f, drive = 2.2f,
            }, rng), dur + 0.2f);
            AddBubbles(y, rng, 0f, dur, rng.Int(10, 20), 120f, 420f, 0.35f);
            return Finish(y);
        }

        // 구토: 욱 (역류) + 쏟아지는 액체 + 튀는 소리
        public static float[] BoomerVomit(Rng rng)
        {
            var y = Buffer(1.9f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = 0.4f, pitch = u => Mathf.Lerp(110f, 150f, u), amp = u => AD(u * 0.4f, 0.03f, 0.15f),
                from = Vowel.U, to = Vowel.A, formantShift = 0.8f, breath = 0.5f, rough = 0.85f, fry = 0.5f, drive = 4.5f,
            }, rng), 0.9f);

            var gush = Buffer(1.3f);
            var bp = new Svf(900f, 1.2f);
            var lp = new Svf(500f, 0.7f);
            float walk = 0f;
            for (int i = 0; i < gush.Length; i++)
            {
                float t = i / (float)Rate;
                walk += (rng.Bi - walk) * 0.001f;
                if ((i & 15) == 0) bp.Set(700f + 400f * Mathf.Sin(TwoPiF * 7f * t) + walk * 4000f, 1.2f);
                float w = rng.Bi;
                bp.Process(w);
                lp.Process(w);
                gush[i] = (bp.Band * 0.6f + lp.Low * 1.2f) * AHR(t, 0.05f, 0.8f, 0.45f);
            }
            Mix(y, Normalize(gush), 0.9f, 0.35f);
            AddBubbles(y, rng, 0.35f, 1.2f, 40, 200f, 900f, 0.25f);
            AddRattle(y, rng, 0.5f, 1f, 25, 800f, 2500f, 0.2f);
            return Finish(y);
        }

        const float TwoPiF = Mathf.PI * 2f;

        public static float[] BoomerExplode(Rng rng)
        {
            var y = Buffer(1.2f);
            AddMode(y, 0f, 48f, 0.28f, 1.2f, 0.6f, 0.002f);                    // 큰 저역 붐
            AddNoise(y, rng, 0f, 0.001f, 0.12f, F.Low, 3500f, 0.8f, 1.2f, 180f); // 폭발
            AddNoise(y, rng, 0f, 0.0003f, 0.008f, F.High, 1500f, 0.7f, 0.8f);   // 파열
            AddBubbles(y, rng, 0.02f, 0.5f, 40, 200f, 1200f, 0.35f);           // 담즙
            AddRattle(y, rng, 0.1f, 0.7f, 30, 600f, 2200f, 0.3f);              // 떨어지는 파편
            Drive(y, 2.5f);
            return Finish(Reverb(y, 0.85f, 0.5f, 0.3f, 1f, 1.2f, 0.02f, 3000f));
        }

        // 스모커: 쿨럭 2~3 번 + 쌕 들숨
        public static float[] SmokerIdle(Rng rng, int v)
        {
            int coughs = 2 + v % 2;
            var y = Buffer(1.4f);
            float t = 0.02f;
            for (int k = 0; k < coughs; k++)
            {
                float dur = rng.Range(0.12f, 0.2f), f0 = rng.Range(140f, 180f);
                Mix(y, Voice(new VoiceSpec
                {
                    duration = dur, pitch = u => f0 * (1f - 0.3f * u), amp = u => AD(u * dur, 0.005f, dur * 0.3f),
                    from = Vowel.A, to = Vowel.UH, formantShift = 0.95f, breath = 0.8f, rough = 0.6f, drive = 3f,
                }, rng), rng.Range(0.7f, 1f), t);
                t += dur + rng.Range(0.06f, 0.12f);
            }
            AddSlide(y, rng, t, 0.3f, 1800f, 3200f, 0.25f, 3f);
            return Finish(y);
        }

        // 혀 발사: 휙 (대역 상승) + 탄성 + 척 달라붙음
        public static float[] SmokerTongue(Rng rng)
        {
            var y = Buffer(0.6f);
            AddNoise(y, rng, 0f, 0.002f, 0.04f, F.BandNorm, 800f, 1.5f, 0.8f, 4000f);
            AddTone(y, 0f, 0.15f, Wave.Sine, u => Mathf.Lerp(250f, 900f, Smooth(u)), u => Mathf.Sin(u * Mathf.PI), 0.5f);
            AddNoise(y, rng, 0.2f, 0.001f, 0.03f, F.BandNorm, 900f, 0.8f, 0.9f);
            AddBubbles(y, rng, 0.2f, 0.1f, 6, 400f, 1200f, 0.3f);
            AddMode(y, 0.2f, 140f, 0.04f, 0.5f, 0.7f);
            return Finish(y);
        }

        // 끌어당기는 혀 (루프 1.6초): 불규칙 마찰 펄스 → 공명 + 젖은 소리
        public static float[] SmokerPull(Rng rng)
        {
            var y = Buffer(2.1f);
            var r1 = new Svf(520f, 4f);
            var r2 = new Svf(1300f, 5f);
            double ph = 0;
            float walk = 0f;
            for (int i = 0; i < y.Length; i++)
            {
                walk += (rng.Bi - walk) * 0.0008f;
                float rate = 34f * (1f + walk * 12f);
                ph += rate / Rate;
                float imp = 0f;
                if (ph >= 1.0)
                {
                    ph -= 1.0;
                    imp = rng.Range(0.5f, 1f);
                }
                float x = imp + rng.Bi * 0.04f;
                r1.Process(x);
                r2.Process(x);
                y[i] = r1.BandNorm * 0.6f + r2.BandNorm * 0.35f;
            }
            AddBubbles(y, rng, 0f, 2.1f, 20, 200f, 700f, 0.15f);
            return Normalize(LoopCrossfade(Normalize(y), 1.6f, 0.5f), 0.8f);
        }

        public static float[] SmokerDeath(Rng rng)
        {
            var y = Buffer(1.4f);
            Mix(y, SmokerIdle(rng, 0), 0.6f);
            AddNoise(y, rng, 0.05f, 0.02f, 0.25f, F.Low, 900f, 0.7f, 0.9f, 300f);     // 퍽 (연기 터짐)
            AddNoise(y, rng, 0.05f, 0.01f, 0.3f, F.BandNorm, 2500f, 0.6f, 0.2f);     // 쉬익
            return Finish(Reverb(y, 0.6f, 0.5f, 0.15f, 1f, 0.5f));
        }

        // 탱크: 깊은 으르렁 날숨 + 들숨
        public static float[] TankIdle(Rng rng, int v)
        {
            float dur = rng.Range(1f, 1.6f), f0 = rng.Range(48f, 62f);
            float ex = dur * 0.65f;
            var y = Buffer(dur + 0.3f);
            Mix(y, Voice(new VoiceSpec
            {
                duration = ex, pitch = u => f0 * (1f + 0.2f * Mathf.Sin(u * Mathf.PI)), amp = u => Mathf.Pow(Hann(u), 0.7f),
                from = Vowel.A, to = Vowel.O, formantShift = 0.72f, bandwidth = 1.6f, breath = 0.45f, rough = 0.8f, growlRate = 28f,
                fry = 0.3f, drive = 3.5f,
            }, rng));
            Mix(y, Voice(new VoiceSpec
            {
                duration = dur * 0.35f, pitch = u => 70f, amp = u => Hann(u), from = Vowel.U, to = Vowel.A,
                formantShift = 0.72f, breath = 0.9f,
            }, rng), 0.4f, dur * 0.7f);
            AddTone(y, 0f, ex, Wave.Sine, u => f0 * 0.5f, u => Hann(u), 0.3f);
            return Finish(y);
        }

        public static float[] TankRoar(Rng rng, int v)
        {
            const float dur = 2.2f;
            float f0 = rng.Range(64f, 76f);
            float[] y = Resize(Voice(new VoiceSpec
            {
                duration = dur, pitch = u => f0 * (1f + 0.55f * Mathf.Sin(Mathf.Clamp01(u * 1.3f) * Mathf.PI) - 0.2f * u),
                amp = u => AHR(u * dur, 0.12f, 1f, 1f), from = Vowel.A, to = Vowel.O, formantShift = 0.7f, bandwidth = 1.5f,
                breath = 0.35f, jitter = 0.05f, rough = 0.85f, growlRate = 30f, drive = 6f, vibratoRate = 4.5f, vibratoDepth = 0.03f, brightness = 1.2f,
            }, rng), dur + 1f);
            AddTone(y, 0f, dur, Wave.Sine, u => 42f, u => AHR(u * dur, 0.2f, 1f, 1f), 0.5f); // 서브
            return Finish(Reverb(y, 0.85f, 0.5f, 0.3f, 1f, 1f, 0.03f, 3500f));
        }

        public static float[] TankStep(Rng rng)
        {
            var y = Buffer(0.7f);
            AddMode(y, 0f, rng.Range(36f, 44f), 0.14f, 1f, 0.7f, 0.004f);
            AddNoise(y, rng, 0f, 0.003f, 0.07f, F.Low, 450f, 0.7f, 0.8f);
            AddRattle(y, rng, 0.03f, 0.3f, 8, 1500f, 4000f, 0.08f);
            Drive(y, 1.8f);
            return Finish(Reverb(y, 0.7f, 0.6f, 0.15f, 1f, 0.4f));
        }

        static float[] TankGrunt(Rng rng, float dur, float f0) => Voice(new VoiceSpec
        {
            duration = dur, pitch = u => f0 * Mathf.Lerp(1f, 0.72f, u), amp = u => AD(u * dur, 0.03f, dur * 0.35f),
            from = Vowel.A, to = Vowel.UH, formantShift = 0.72f, breath = 0.4f, rough = 0.8f, drive = 5f,
        }, rng);

        public static float[] TankPunchSwing(Rng rng)
        {
            var y = Buffer(0.8f);
            AddWhoosh(y, rng, 0.05f, 0.4f, 180f, 900f, 1f);
            Mix(y, TankGrunt(rng, 0.45f, 90f), 0.9f);
            return Finish(y);
        }

        public static float[] TankPunchHit(Rng rng)
        {
            var y = Buffer(0.7f);
            AddMode(y, 0f, 58f, 0.12f, 1.2f, 0.6f, 0.001f);
            AddNoise(y, rng, 0f, 0.0005f, 0.04f, F.Low, 2500f, 0.8f, 1.1f, 300f);
            AddNoise(y, rng, 0f, 0.0002f, 0.004f, F.High, 2000f, 0.7f, 0.8f);
            Cloth(y, rng, 0f, 0.15f, 0.4f);
            AddRattle(y, rng, 0.01f, 0.08f, 6, 1000f, 3000f, 0.3f);
            Drive(y, 2.5f);
            return Finish(y);
        }

        // 바위 뜯기: 갈리는 콘크리트 + 부스러기 + 포효
        public static float[] TankRockLift(Rng rng)
        {
            var y = Buffer(1.6f);
            var bp = new Svf(400f, 1f);
            float am = 0f;
            int n = Samples(1.2f);
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)Rate;
                if (i % 300 == 0) am = rng.Range(0.3f, 1f);
                bp.Process(rng.Bi);
                y[i] += bp.BandNorm * am * AHR(t, 0.1f, 0.6f, 0.5f) * 0.8f;
            }
            AddRattle(y, rng, 0.1f, 1f, 50, 800f, 3500f, 0.35f, 0.5f);
            AddMode(y, 0.9f, 50f, 0.12f, 0.8f, 0.7f);
            Mix(y, TankGrunt(rng, 1.1f, 85f), 0.7f, 0.2f);
            return Finish(y);
        }

        public static float[] TankRockThrow(Rng rng)
        {
            var y = Buffer(0.9f);
            AddWhoosh(y, rng, 0f, 0.6f, 150f, 700f, 1f);
            Mix(y, TankGrunt(rng, 0.35f, 95f), 0.8f);
            return Finish(y);
        }

        // ================= 투척물 =================

        // 핀 뽑기: 고리가 빠지는 금속 딸깍 + 스프링 울림
        public static float[] GrenadePin(Rng rng)
        {
            var y = Buffer(0.35f);
            AddClick(y, rng, 0f, 4300f, 0.8f, 0.0012f, 0.01f);
            AddMode(y, 0.002f, 2650f, 0.045f, 0.3f);
            AddMode(y, 0.002f, 5900f, 0.03f, 0.15f);
            AddNoise(y, rng, 0.01f, 0.002f, 0.03f, F.BandNorm, 5200f, 1f, 0.2f);
            AddClick(y, rng, 0.11f, 3100f, 0.45f, 0.001f, 0.008f);
            Filter(y, F.High, 500f);
            return Finish(y);
        }

        // 라이터: 부싯돌 긁힘 + 딸깍 + 심지에 불 붙는 작은 화르륵
        public static float[] LighterFlick(Rng rng)
        {
            var y = Buffer(0.7f);
            AddNoise(y, rng, 0f, 0.002f, 0.025f, F.High, 3500f, 0.8f, 0.6f);
            AddClick(y, rng, 0.03f, 2400f, 0.5f, 0.001f, 0.006f);
            AddNoise(y, rng, 0.06f, 0.06f, 0.12f, F.BandNorm, 700f, 0.7f, 0.55f, 1400f);
            for (int k = 0; k < 6; k++) AddClick(y, rng, rng.Range(0.1f, 0.5f), rng.Range(1500f, 4000f), rng.Range(0.05f, 0.18f), 0.001f, 0.004f);
            return Finish(y, 0.8f);
        }

        // 금속 통이 바닥에 튕김: 둔한 쿵 + 비조화 금속 울림
        public static float[] GrenadeBounce(Rng rng)
        {
            var y = Buffer(0.45f);
            float b = rng.Range(0.88f, 1.12f);
            AddClick(y, rng, 0f, 1700f * b, 0.8f, 0.0015f, 0.012f);
            AddMode(y, 0.0005f, 410f * b, 0.03f, 0.6f);
            AddMode(y, 0.0005f, 1230f * b, 0.05f, 0.35f);
            AddMode(y, 0.0005f, 2870f * b, 0.04f, 0.22f);
            AddMode(y, 0.0005f, 4650f * b, 0.025f, 0.12f);
            AddNoise(y, rng, 0f, 0.0008f, 0.015f, F.Low, 900f, 0.7f, 0.5f);
            return Finish(y, 0.85f);
        }

        // 폭발: 큰 저역 붐 + 닫히는 폭음 + 파열 크랙 + 떨어지는 파편 + 건물 메아리
        public static float[] Explosion(Rng rng)
        {
            var y = Buffer(2.4f);
            AddMode(y, 0f, rng.Range(36f, 44f), 0.42f, 1.4f, 0.55f, 0.002f);
            AddMode(y, 0f, 72f, 0.2f, 0.8f, 0.6f, 0.002f);
            AddNoise(y, rng, 0f, 0.0008f, 0.16f, F.Low, 5000f, 0.8f, 1.5f, 160f);
            AddNoise(y, rng, 0f, 0.0002f, 0.012f, F.High, 1600f, 0.7f, 1f);
            AddNoise(y, rng, 0.05f, 0.05f, 0.5f, F.Low, 300f, 0.7f, 0.6f, 90f); // 굴러가는 저역
            AddRattle(y, rng, 0.08f, 1.4f, 90, 600f, 5000f, 0.35f, 0.7f);
            Drive(y, 3f);
            return Finish(Reverb(y, 0.9f, 0.45f, 0.35f, 1f, 2.2f, 0.03f, 2800f));
        }

        // 파이프 폭탄 삐삐: 짧은 사각파 (밝고 찌르는 소리)
        public static float[] PipeBeep()
        {
            var y = Buffer(0.12f);
            AddTone(y, 0.002f, 0.07f, Wave.Square, u => 2350f, u => Mathf.Clamp01(Mathf.Min(u, 1f - u) * 14f), 0.35f);
            AddTone(y, 0.002f, 0.07f, Wave.Sine, u => 4700f, u => Mathf.Clamp01(Mathf.Min(u, 1f - u) * 14f), 0.15f);
            Filter(y, F.Low, 7000f);
            return Finish(y, 0.8f);
        }

        // 연막탄: 퐁 터짐 + 길게 쉬익 (가스가 뿜어져 나옴)
        public static float[] SmokePop(Rng rng)
        {
            var y = Buffer(4.6f);
            AddMode(y, 0f, 130f, 0.05f, 0.8f, 0.6f, 0.001f);
            AddNoise(y, rng, 0f, 0.001f, 0.03f, F.Low, 2000f, 0.8f, 0.8f);
            AddNoise(y, rng, 0.04f, 0.15f, 1.1f, F.BandNorm, 3600f, 0.5f, 0.55f, 2200f);
            AddNoise(y, rng, 0.04f, 0.2f, 1.3f, F.High, 6000f, 0.7f, 0.25f);
            return Finish(Reverb(y, 0.6f, 0.5f, 0.15f, 1f, 0.6f), 0.8f);
        }

        // 병 깨짐: 퍽 + 유리 파편이 짤랑짤랑
        public static float[] GlassBreak(Rng rng)
        {
            var y = Buffer(1.1f);
            AddMode(y, 0f, 210f, 0.03f, 0.6f, 0.7f, 0.001f);
            AddNoise(y, rng, 0f, 0.0003f, 0.03f, F.High, 2400f, 0.7f, 1.1f);
            for (int k = 0; k < 40; k++)
            {
                float t = rng.Range(0f, 0.55f) * rng.Range(0.2f, 1f);
                AddClick(y, rng, t, rng.Range(3000f, 9500f), rng.Range(0.1f, 0.5f) * (1f - t), 0.001f, rng.Range(0.01f, 0.04f));
            }
            return Finish(Reverb(y, 0.55f, 0.5f, 0.15f, 1f, 0.5f), 0.85f);
        }

        // 화염병 불이 확 붙음: 저역 화르륵 + 타닥
        public static float[] FireIgnite(Rng rng)
        {
            var y = Buffer(1.6f);
            AddNoise(y, rng, 0f, 0.06f, 0.35f, F.Low, 250f, 0.6f, 1.2f, 1300f);
            AddNoise(y, rng, 0.02f, 0.08f, 0.3f, F.BandNorm, 1200f, 0.6f, 0.45f, 2600f);
            AddWhoosh(y, rng, 0f, 0.6f, 200f, 900f, 0.6f);
            for (int k = 0; k < 18; k++) AddClick(y, rng, rng.Range(0.1f, 1.4f), rng.Range(1200f, 5000f), rng.Range(0.05f, 0.35f), 0.001f, 0.004f);
            Drive(y, 1.6f);
            return Finish(y, 0.85f);
        }

        public static float[] TankRockBreak(Rng rng)
        {
            var y = Buffer(1.5f);
            AddMode(y, 0f, 50f, 0.16f, 1.2f, 0.6f, 0.002f);
            AddNoise(y, rng, 0f, 0.001f, 0.08f, F.Low, 3000f, 0.8f, 1.2f, 250f);
            AddNoise(y, rng, 0f, 0.0003f, 0.006f, F.High, 1800f, 0.7f, 0.8f);
            AddRattle(y, rng, 0.02f, 1f, 70, 700f, 4000f, 0.45f, 0.8f);
            Drive(y, 2.2f);
            return Finish(Reverb(y, 0.8f, 0.5f, 0.25f, 1f, 0.9f, 0.02f, 3500f));
        }

        // ================= World =================

        // 차량 경보 (루프 4초): 위우위우 스윕 4번 → 빵빵 두 음 4번
        public static float[] CarAlarm()
        {
            const float len = 4f;
            var y = Buffer(len);
            var a = new Osc();
            var b = new Osc();
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                float f1, f2, g;
                if (t < 2f)
                {
                    float u = t % 0.5f / 0.5f;
                    f1 = 650f + 850f * u;
                    f2 = f1 * 1.5f;
                    g = Mathf.Clamp01(Mathf.Min(u, 1f - u) * 60f + 0.6f);
                }
                else
                {
                    float k = (t - 2f) / 0.25f;
                    float frac = k - Mathf.Floor(k);
                    bool on = (int)k % 2 == 0;
                    f1 = 420f;
                    f2 = 525f;
                    g = on ? Mathf.Clamp01(Mathf.Min(frac, 1f - frac) * 60f) : 0f;
                }
                // 루프 경계/구간 전환에서 튀지 않게
                g *= Mathf.Clamp01(t * 200f) * Mathf.Clamp01((len - t) * 200f) * Mathf.Clamp01(Mathf.Abs(t - 2f) * 200f);
                y[i] = (a.Next(Wave.Square, f1) * 0.6f + b.Next(Wave.Square, f2) * 0.4f) * g;
            }
            Filter(y, F.Low, 4500f);
            Filter(y, F.High, 250f);
            Drive(y, 1.5f);
            return Normalize(y, 0.8f);
        }

        // 경첩 삐걱: 불규칙한 마찰 펄스열 → 나무/금속 공명
        static void Creak(float[] y, Rng rng, float at, float dur, float gain)
        {
            var r1 = new Svf(380f, 5f);
            var r2 = new Svf(950f, 6f);
            var r3 = new Svf(2100f, 7f);
            int start = Samples(at), n = Samples(dur);
            double ph = 0;
            float walk = 0f;
            for (int i = 0; i < n; i++)
            {
                int j = start + i;
                if (j >= y.Length) break;
                float u = i / (float)n;
                walk += (rng.Bi - walk) * 0.0005f;
                float rate = Mathf.Lerp(70f, 260f, Mathf.Sin(u * Mathf.PI) * 0.8f + 0.1f) * (1f + walk * 20f);
                ph += rate / Rate;
                float imp = 0f;
                if (ph >= 1.0)
                {
                    ph -= 1.0;
                    imp = rng.Range(0.6f, 1f);
                }
                float x = imp + rng.Bi * 0.02f;
                r1.Process(x);
                r2.Process(x);
                r3.Process(x);
                y[j] += (r1.BandNorm + r2.BandNorm * 0.8f + r3.BandNorm * 0.5f) * Mathf.Sqrt(Hann(u)) * gain;
            }
        }

        public static float[] DoorOpen(Rng rng)
        {
            var y = Buffer(1.1f);
            AddClick(y, rng, 0f, 2100f, 0.5f, 0.003f, 0.02f); // 손잡이
            AddMode(y, 0f, 240f, 0.03f, 0.2f);
            Creak(y, rng, 0.08f, 0.8f, 3f);
            Drive(y, 1.6f);
            return Finish(y);
        }

        public static float[] DoorClose(Rng rng)
        {
            var y = Buffer(0.8f);
            AddWhoosh(y, rng, 0f, 0.12f, 200f, 600f, 0.3f);
            AddMode(y, 0.1f, 85f, 0.08f, 1f, 0.7f, 0.002f);   // 쾅
            AddNoise(y, rng, 0.1f, 0.001f, 0.05f, F.Low, 1500f, 0.7f, 0.8f);
            AddMode(y, 0.1f, 190f, 0.12f, 0.35f);             // 철문 울림
            AddMode(y, 0.1f, 470f, 0.09f, 0.2f);
            AddClick(y, rng, 0.14f, 2400f, 0.7f, 0.002f, 0.03f); // 걸쇠
            AddRattle(y, rng, 0.12f, 0.15f, 5, 2000f, 4500f, 0.15f);
            return Finish(Reverb(y, 0.5f, 0.6f, 0.15f, 1f, 0.3f));
        }

        // 셔터 모터 (루프 2초): 모터 험 + 기어 윙 + 체인 덜그럭
        public static float[] ShutterMotor(Rng rng)
        {
            var y = Buffer(2.6f);
            var hum = new Osc();
            var gear = new Osc();
            var lp = new Svf(700f, 0.8f);
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                lp.Process(hum.Next(Wave.Saw, 60f));
                y[i] = lp.Low * 0.5f + gear.Next(Wave.Sine, 880f * (1f + 0.01f * Mathf.Sin(TwoPiF * 3f * t))) * 0.08f;
            }
            AddRattle(y, rng, 0f, 2.6f, 120, 1500f, 4500f, 0.25f, 0f);
            return Normalize(LoopCrossfade(Normalize(y), 2f, 0.6f), 0.8f);
        }

        // 헬기 로터 (루프 2초): 블레이드가 공기를 때리는 저역 퍽퍽(11Hz, 2초에 22번이라 이음새가 맞음) + 바람 + 터빈 윙
        public static float[] HeliRotor(Rng rng)
        {
            var y = Buffer(2.6f);
            var thump = new Svf(220f, 0.9f);
            var wash = new Svf(900f, 0.6f);
            var whine = new Svf(2400f, 4f);
            var turbine = new Osc();
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                float n = rng.Bi;
                float blade = Mathf.Pow(0.5f + 0.5f * Mathf.Cos(TwoPiF * 11f * t), 8f);
                thump.Process(n);
                wash.Process(n);
                whine.Process(turbine.Next(Wave.Saw, 620f));
                y[i] = thump.Low * (0.25f + 2.2f * blade) + wash.Band * 0.18f * (0.6f + 0.4f * blade) + whine.Band * 0.05f;
            }
            return Normalize(LoopCrossfade(Normalize(y), 2f, 0.6f), 0.85f);
        }

        // 달리는 열차 (루프 3초): 낮은 주행 진동 + 바람 + 레일 이음매의 덜컹-덜컹 (0.75초마다 두 번 — 3초에 네 쌍이라 이음새가 맞음)
        public static float[] TrainLoop(Rng rng)
        {
            var y = Buffer(3.6f);
            var rumble = new Svf(90f, 0.9f);
            var body = new Svf(260f, 0.7f);
            var wind = new Svf(1400f, 0.5f);
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                float n = rng.Bi;
                rumble.Process(n);
                body.Process(n);
                wind.Process(n);
                float sway = 0.75f + 0.25f * Mathf.Sin(TwoPiF * t / 1.5f);
                y[i] = rumble.Low * 2.2f * sway + body.Band * 0.35f + wind.Band * 0.1f;
            }
            for (int k = 0; k < 5; k++)
            {
                float at = 0.1f + k * 0.75f;
                for (int j = 0; j < 2; j++)
                {
                    float c = at + j * 0.13f;
                    AddMode(y, c, 62f, 0.09f, 0.9f, 0.7f);
                    AddNoise(y, rng, c, 0.001f, 0.03f, F.Low, 1800f, 0.7f, 0.5f);
                    AddMode(y, c, 410f * rng.Range(0.97f, 1.03f), 0.06f, 0.18f);
                }
            }
            return Normalize(LoopCrossfade(Normalize(y), 3f, 0.5f), 0.8f);
        }

        public static float[] ShutterStop(Rng rng)
        {
            var y = Buffer(1.6f);
            AddMode(y, 0f, 70f, 0.1f, 1f, 0.7f);
            AddNoise(y, rng, 0f, 0.001f, 0.04f, F.Low, 2000f, 0.7f, 0.8f);
            float[] modes = { 196f, 523f, 947f, 1611f, 2380f };
            for (int k = 0; k < modes.Length; k++)
                AddMode(y, 0f, modes[k] * rng.Range(0.98f, 1.02f), 0.5f / (1f + k * 0.5f), 0.4f / (1f + k * 0.3f));
            AddRattle(y, rng, 0.02f, 0.4f, 12, 1500f, 4000f, 0.25f);
            return Finish(Reverb(y, 0.75f, 0.5f, 0.25f, 1f, 1f));
        }

        public static float[] PanicButton(Rng rng)
        {
            var y = Buffer(1f);
            AddClick(y, rng, 0f, 1800f, 0.8f, 0.003f, 0.015f);
            for (int k = 0; k < 3; k++)
                AddTone(y, 0.1f + k * 0.22f, 0.14f, Wave.Square, u => 880f, u => Mathf.Clamp01(Mathf.Min(u, 1f - u) * 30f), 0.3f);
            Filter(y, F.Low, 5000f);
            return Finish(y);
        }

        // 드럼통 불 (루프 3초): 웅웅 (갈색 잡음 저역) + 타닥 팝
        public static float[] FireLoop(Rng rng)
        {
            var y = Buffer(3.8f);
            var lp = new Svf(420f, 0.7f);
            var hiss = new Svf(4500f, 0.7f);
            float brown = 0f, flick = 0f;
            for (int i = 0; i < y.Length; i++)
            {
                float w = rng.Bi;
                brown = (brown + 0.02f * w) / 1.02f;
                flick += (rng.Bi - flick) * 0.0004f;
                lp.Process(brown * 3.5f);
                hiss.Process(w);
                y[i] = lp.Low * (0.7f + 6f * flick) + hiss.High * 0.015f;
            }
            int pops = Mathf.RoundToInt(3.8f * 18f);
            for (int k = 0; k < pops; k++)
                AddClick(y, rng, rng.Range(0f, 3.8f), rng.Range(1200f, 5000f), rng.Range(0.05f, 0.45f) * (rng.Chance(0.1f) ? 2f : 1f), 0.001f, 0.004f);
            return Normalize(LoopCrossfade(Normalize(y), 3f, 0.8f), 0.8f);
        }

        // 비상벨 (루프 2초): 전기 해머가 초당 18번 종을 때린다. 타격을 루프에 감아 넣어 이음새가 없다
        public static float[] AlarmBell(Rng rng)
        {
            const float len = 2f, rate = 18f;
            var y = Buffer(len);
            var strike = Buffer(0.5f);
            float[] modes = { 950f, 2210f, 3890f, 6020f };
            float[] gains = { 1f, 0.55f, 0.3f, 0.15f };
            for (int k = 0; k < modes.Length; k++) AddMode(strike, 0f, modes[k], 0.22f / (1f + k * 0.7f), gains[k], 1f, 0.0005f);
            AddNoise(strike, rng, 0f, 0.0002f, 0.002f, F.High, 3000f, 0.7f, 0.4f);
            int n = Mathf.RoundToInt(len * rate);
            for (int k = 0; k < n; k++)
                MixWrapped(y, strike, rng.Range(0.8f, 1f), Samples(k / rate + rng.Range(-0.002f, 0.002f)));
            return Normalize(DcBlock(y), 0.8f);
        }

        // 뱃고동: 낮은 두 음 (5도) 톱니 + 넓은 수면 반향
        public static float[] BoatHorn(Rng rng)
        {
            const float dur = 2.4f;
            var y = Buffer(dur + 0.6f);
            var a = new Osc();
            var b = new Osc();
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                float vib = 1f + 0.003f * Mathf.Sin(TwoPiF * 4f * t);
                y[i] = (a.Next(Wave.Saw, 98f * vib) + b.Next(Wave.Saw, 146.8f * vib) * 0.7f) * AHR(t, 0.15f, dur - 0.15f, 0.6f);
            }
            Filter(y, F.Low, 1100f, 1.2f);
            Drive(y, 1.5f);
            return Finish(Reverb(y, 0.92f, 0.5f, 0.35f, 1f, 2.5f, 0.08f, 2500f));
        }

        // 고장난 형광등 (루프 1.5초): 120Hz 윙 + 불규칙하게 끊김
        public static float[] LampBuzz(Rng rng)
        {
            var y = Buffer(2f);
            var osc = new Osc();
            var bp1 = new Svf(240f, 3f);
            var bp2 = new Svf(1200f, 2f);
            float gain = 1f, target = 1f, dropUntil = -1f;
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                if (t > dropUntil && rng.Chance(0.0003f)) dropUntil = t + rng.Range(0.02f, 0.12f);
                target = t < dropUntil ? 0.1f : 1f;
                gain += (target - gain) * 0.004f;
                float s = osc.Next(Wave.Saw, 120f);
                bp1.Process(s);
                bp2.Process(s);
                y[i] = (bp1.BandNorm * 0.6f + bp2.BandNorm * 0.3f) * gain;
            }
            return Normalize(LoopCrossfade(Normalize(y), 1.5f, 0.4f), 0.7f);
        }
    }
}
