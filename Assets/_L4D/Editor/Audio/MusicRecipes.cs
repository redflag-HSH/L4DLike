using UnityEngine;
using static L4D.EditorTools.Synth;

namespace L4D.EditorTools
{
    // 음악 / 앰비언스 레시피 (D 단조). 합성 악기(현악·금관·패드·종·타악)로 음표를 렌더해 트랙에 배치한다.
    // 루프 트랙은 끝을 넘는 꼬리를 앞으로 감아 넣고(MixWrapped) 잔향도 루프 방식으로 걸어 이음새가 없다.
    public static class MusicRecipes
    {
        const float TwoPi = Mathf.PI * 2f;

        static float Hz(int midi) => 440f * Mathf.Pow(2f, (midi - 69) / 12f);

        class Track
        {
            public readonly float[] buf;
            readonly bool _loop;

            public Track(float seconds, bool loop)
            {
                buf = Buffer(seconds);
                _loop = loop;
            }

            public void Add(float[] note, float at, float gain = 1f)
            {
                if (_loop) MixWrapped(buf, note, gain, Samples(at));
                else Mix(buf, note, gain, at);
            }
        }

        // ---------------- instruments ----------------

        static float Env(float t, float dur, float attack, float release)
        {
            if (t < attack) return Smooth(t / attack);
            if (t < dur) return 1f;
            return Mathf.Exp(-(t - dur) / Mathf.Max(0.01f, release * 0.3f));
        }

        // 현악 앙상블: 디튠 톱니 5개 + 늦게 들어오는 비브라토 + 음높이에 따른 로우패스
        static float[] Strings(int midi, float dur, float attack, float release, Rng rng, float bright = 1f, float tremolo = 0f)
        {
            float f = Hz(midi);
            var y = Buffer(dur + release);
            float[] detune = { -0.011f, -0.005f, 0f, 0.006f, 0.012f };
            foreach (float d in detune)
            {
                var osc = new Osc(rng.Value);
                float vibPh = rng.Value;
                for (int i = 0; i < y.Length; i++)
                {
                    float t = i / (float)Rate;
                    float vib = 1f + 0.004f * Mathf.Sin(TwoPi * (5.2f * t + vibPh)) * Mathf.Clamp01(t / 0.4f);
                    y[i] += osc.Next(Wave.Saw, f * (1f + d) * vib);
                }
            }
            Filter(y, F.Low, Mathf.Min(9000f, f * 5f * bright + 500f), 0.6f);
            Filter(y, F.High, 55f);
            for (int i = 0; i < y.Length; i++)
            {
                float t = i / (float)Rate;
                float trem = tremolo > 0f ? 0.65f + 0.35f * Mathf.Sin(TwoPi * tremolo * t) : 1f;
                y[i] *= Env(t, dur, attack, release) * trem * 0.12f;
            }
            return y;
        }

        // 짧게 끊는 현 (스피카토/오스티나토)
        static float[] Spiccato(int midi, Rng rng, float bright = 1f)
        {
            float f = Hz(midi);
            var y = Buffer(0.35f);
            float[] detune = { -0.008f, 0f, 0.009f };
            foreach (float d in detune)
            {
                var osc = new Osc(rng.Value);
                for (int i = 0; i < y.Length; i++) y[i] += osc.Next(Wave.Saw, f * (1f + d));
            }
            Filter(y, F.Low, t => f * (2f + 7f * bright * Exp(t, 0.05f)) + 300f, 0.8f);
            for (int i = 0; i < y.Length; i++) y[i] *= AD(i / (float)Rate, 0.004f, 0.07f) * 0.25f;
            return y;
        }

        // 금관: 어택 때 필터가 열리는 톱니 + 약한 포화
        static float[] Brass(int midi, float dur, float attack, float release, float velocity, Rng rng)
        {
            float f = Hz(midi);
            var y = Buffer(dur + release);
            float[] detune = { -0.004f, 0f, 0.005f };
            foreach (float d in detune)
            {
                var osc = new Osc(rng.Value);
                for (int i = 0; i < y.Length; i++)
                {
                    float t = i / (float)Rate;
                    y[i] += osc.Next(Wave.Saw, f * (1f + d) * (1f + 0.003f * Mathf.Sin(TwoPi * 5f * t) * Mathf.Clamp01(t - 0.3f)));
                }
            }
            Filter(y, F.Low, t => f * (1.5f + velocity * (2f + 6f * AD(t, attack * 1.2f, 0.25f))) + 200f, 1f);
            for (int i = 0; i < y.Length; i++) y[i] *= Env(i / (float)Rate, dur, attack, release) * 0.3f;
            return Drive(y, 1.5f);
        }

        // 패드: 느린 어택, 어둡고 천천히 움직이는 필터
        static float[] Pad(int midi, float dur, float attack, float release, float cutoff, Rng rng)
        {
            float f = Hz(midi);
            var y = Buffer(dur + release);
            float[] detune = { -0.009f, -0.003f, 0.004f, 0.01f };
            foreach (float d in detune)
            {
                var osc = new Osc(rng.Value);
                for (int i = 0; i < y.Length; i++) y[i] += osc.Next(Wave.Saw, f * (1f + d));
            }
            var sub = new Osc();
            for (int i = 0; i < y.Length; i++) y[i] += sub.Next(Wave.Sine, f) * 1.5f;
            float lfo = rng.Value;
            Filter(y, F.Low, t => cutoff * (1f + 0.35f * Mathf.Sin(TwoPi * (0.13f * t + lfo))), 0.9f);
            for (int i = 0; i < y.Length; i++) y[i] *= Env(i / (float)Rate, dur, attack, release) * 0.12f;
            return y;
        }

        // 종/첼레스타: 비조화 배음
        static float[] Bell(int midi, float decay)
        {
            float f = Hz(midi);
            var y = Buffer(decay * 4f);
            float[] ratio = { 1f, 2f, 2.76f, 5.4f, 8.93f };
            float[] gain = { 1f, 0.45f, 0.4f, 0.22f, 0.1f };
            for (int k = 0; k < ratio.Length; k++) AddMode(y, 0f, f * ratio[k], decay / (1f + k * 0.8f), gain[k] * 0.3f, 1f, 0.002f);
            return y;
        }

        // 휘파람 같은 사인 (섬뜩한 고음)
        static float[] Whistle(int midi, float dur, float glide)
        {
            float f = Hz(midi);
            var y = Buffer(dur);
            AddTone(y, 0f, dur, Wave.Sine, u => f * (1f + glide * u) * (1f + 0.006f * Mathf.Sin(u * dur * TwoPi * 4.5f)), u => Mathf.Pow(Hann(u), 1.5f), 0.15f);
            return y;
        }

        static float[] Kick(Rng rng, float tune = 1f)
        {
            var y = Buffer(0.6f);
            AddTone(y, 0f, 0.6f, Wave.Sine, u => tune * (45f + 110f * Mathf.Exp(-u * 0.6f / 0.03f)), u => Mathf.Exp(-u * 0.6f / 0.12f), 1f);
            AddNoise(y, rng, 0f, 0.0005f, 0.004f, F.Low, 3000f, 0.7f, 0.3f);
            return y;
        }

        // 타이코: 크고 낮은 북 (전투 음악의 중심)
        static float[] Taiko(Rng rng, float tune = 1f)
        {
            var y = Buffer(1.2f);
            AddTone(y, 0f, 1.2f, Wave.Sine, u => tune * (52f + 60f * Mathf.Exp(-u * 1.2f / 0.04f)), u => Mathf.Exp(-u * 1.2f / 0.3f), 1f);
            AddMode(y, 0f, 110f * tune, 0.12f, 0.3f, 0.8f);
            AddNoise(y, rng, 0f, 0.001f, 0.05f, F.Low, 900f, 0.7f, 0.5f);
            AddNoise(y, rng, 0f, 0.0005f, 0.01f, F.BandNorm, 2500f, 1f, 0.2f);
            return y;
        }

        static float[] Tom(Rng rng, float freq)
        {
            var y = Buffer(0.6f);
            AddMode(y, 0f, freq, 0.15f, 0.8f, 0.75f, 0.001f);
            AddNoise(y, rng, 0f, 0.0005f, 0.03f, F.Low, 1500f, 0.7f, 0.3f);
            return y;
        }

        static float[] Snare(Rng rng)
        {
            var y = Buffer(0.5f);
            AddMode(y, 0f, 190f, 0.05f, 0.5f, 0.85f);
            AddNoise(y, rng, 0f, 0.0005f, 0.1f, F.BandNorm, 3200f, 0.6f, 0.7f);
            AddNoise(y, rng, 0f, 0.0005f, 0.05f, F.High, 5000f, 0.7f, 0.4f);
            return y;
        }

        static float[] Shaker(Rng rng)
        {
            var y = Buffer(0.12f);
            AddNoise(y, rng, 0f, 0.008f, 0.02f, F.High, 6500f, 0.7f, 0.25f);
            return y;
        }

        static float[] Crash(Rng rng)
        {
            var y = Buffer(3f);
            AddNoise(y, rng, 0f, 0.001f, 0.7f, F.High, 4500f, 0.6f, 0.5f);
            AddNoise(y, rng, 0f, 0.001f, 0.4f, F.BandNorm, 8000f, 0.8f, 0.3f);
            return y;
        }

        static float[] Timpani(Rng rng, int midi)
        {
            var y = Buffer(1.5f);
            float f = Hz(midi);
            AddMode(y, 0f, f, 0.45f, 0.8f, 0.98f, 0.003f);
            AddMode(y, 0f, f * 1.5f, 0.25f, 0.3f, 1f, 0.003f);
            AddNoise(y, rng, 0f, 0.001f, 0.04f, F.Low, 800f, 0.7f, 0.4f);
            return y;
        }

        // 역 심벌: 잡음 대역이 올라가며 커진다 (다가오는 긴장)
        static float[] Riser(Rng rng, float dur)
        {
            var y = Buffer(dur);
            var s = new Svf(300f, 1.2f);
            for (int i = 0; i < y.Length; i++)
            {
                float u = i / (float)y.Length;
                if ((i & 15) == 0) s.Set(300f * Mathf.Pow(20f, u), 1.2f);
                s.Process(rng.Bi);
                y[i] = s.BandNorm * u * u * 0.5f;
            }
            return y;
        }

        static float[] SubDrop(float from, float to, float dur)
        {
            var y = Buffer(dur);
            AddTone(y, 0f, dur, Wave.Sine, u => Mathf.Lerp(from, to, Mathf.Sqrt(u)), u => Mathf.Exp(-u * 3f) * Mathf.Min(1f, u * 50f), 0.8f);
            return y;
        }

        static void Chord(Track tr, int[] notes, float at, System.Func<int, float[]> voice, float gain)
        {
            foreach (int n in notes) tr.Add(voice(n), at, gain);
        }

        static float[] MasterLoop(Track tr, float room, float wet, float drive, float peak, float lowpass = 0f)
        {
            float[] y = LoopReverb(tr.buf, room, 0.5f, wet, 1f, 6000f);
            if (drive > 1f) Drive(Normalize(y, 0.9f), drive);
            LoopApply(y, b => lowpass > 0f ? DcBlock(Filter(b, F.Low, lowpass)) : DcBlock(b));
            return Normalize(y, peak);
        }

        static float[] MasterStinger(Track tr, float room, float wet, float tail, float peak)
        {
            float[] y = Reverb(tr.buf, room, 0.5f, wet, 1f, tail, 0.02f, 6000f);
            return TrimTail(Normalize(DcBlock(FadeOut(y, 0.4f)), peak));
        }

        // ---------------- loops ----------------

        // 잔잔한 패드 (20초): Dm - Bb - Gm - A, 낮은 드론, 섬뜩한 휘파람, 먼 종소리
        public static float[] Calm(Rng rng)
        {
            var tr = new Track(20f, true);
            int[][] chords = { new[] { 50, 53, 57 }, new[] { 46, 50, 53 }, new[] { 43, 46, 50 }, new[] { 45, 49, 52 } };
            for (int c = 0; c < 4; c++) Chord(tr, chords[c], c * 5f, n => Pad(n, 5.2f, 1.8f, 3f, 750f, rng), 0.5f);
            tr.Add(Pad(38, 11f, 3f, 4f, 300f, rng), 0f, 0.6f);
            tr.Add(Pad(38, 11f, 3f, 4f, 300f, rng), 10f, 0.6f);
            tr.Add(Whistle(81, 4.5f, -0.03f), 3f, 0.8f);
            tr.Add(Whistle(77, 4f, 0.02f), 13.5f, 0.7f);
            tr.Add(Bell(74, 2.5f), 0.5f, 0.35f);
            tr.Add(Bell(69, 2.5f), 10.5f, 0.3f);
            return MasterLoop(tr, 0.92f, 0.55f, 1f, 0.75f, 4500f);
        }

        // 전투 (100 BPM, 8마디): 저음 현 16분 오스티나토 + 타이코/스네어 + 금관 스탭 + 고음 현 지속음
        public static float[] Combat(Rng rng)
        {
            const float beat = 0.6f, bar = beat * 4f, sixteenth = beat / 4f;
            var tr = new Track(bar * 8f, true);
            int[] roots = { 38, 38, 34, 36, 38, 38, 34, 33 };
            int[] pattern = { 0, 0, 12, 0, 0, 0, 12, 0, 0, 12, 0, 0, 12, 0, 7, 0 };
            float[] accent = { 1f, 0.5f, 0.8f, 0.5f, 0.9f, 0.5f, 0.8f, 0.5f, 1f, 0.6f, 0.8f, 0.5f, 0.9f, 0.6f, 0.8f, 0.6f };
            int[][] stabs = { new[] { 50, 53, 57 }, null, new[] { 46, 50, 53 }, new[] { 48, 52, 55 }, new[] { 50, 53, 57 }, null, new[] { 46, 50, 53 }, new[] { 45, 49, 52 } };
            int[] high = { 69, 70, 69, 67 };

            for (int b = 0; b < 8; b++)
            {
                float t0 = b * bar;
                for (int s = 0; s < 16; s++)
                    tr.Add(Spiccato(roots[b] + 12 + pattern[s], rng, 0.8f + accent[s] * 0.4f), t0 + s * sixteenth, 0.5f * accent[s]);

                tr.Add(Taiko(rng), t0, 0.9f);
                tr.Add(Taiko(rng, 1.1f), t0 + beat * 1.5f, 0.55f);
                tr.Add(Taiko(rng), t0 + beat * 2f, 0.75f);
                tr.Add(Snare(rng), t0 + beat, 0.35f);
                tr.Add(Snare(rng), t0 + beat * 3f, 0.4f);
                for (int e = 0; e < 8; e++) tr.Add(Shaker(rng), t0 + e * beat * 0.5f, e % 2 == 0 ? 0.5f : 0.3f);
                if (b == 3 || b == 7)
                {
                    float[] toms = { 210f, 180f, 150f, 120f };
                    for (int k = 0; k < 4; k++) tr.Add(Tom(rng, toms[k]), t0 + beat * 3f + k * sixteenth, 0.6f);
                }
                if (stabs[b] != null) Chord(tr, stabs[b], t0, n => Brass(n, 0.3f, 0.02f, 0.3f, 0.9f, rng), 0.35f);
            }
            for (int k = 0; k < 4; k++) tr.Add(Strings(high[k], bar * 2f, 0.6f, 1.2f, rng, 0.7f), k * bar * 2f, 0.5f);
            tr.Add(Crash(rng), 0f, 0.25f);
            return MasterLoop(tr, 0.75f, 0.2f, 1.3f, 0.85f);
        }

        // 탱크 테마 (150 BPM, 8마디): 반음 오스티나토(D-Eb-D-C#) + 팀파니 + 감7 금관 스웰 + "탱크" 모티프
        public static float[] TankTheme(Rng rng)
        {
            const float beat = 0.4f, bar = beat * 4f, eighth = beat / 2f;
            var tr = new Track(bar * 8f, true);
            int[] ostA = { 0, 0, 1, 0, 0, 0, -1, 0 };
            int[] ostB = { 0, 0, 1, 0, 3, 1, 0, -1 };
            int[][] swells = { new[] { 50, 53, 56 }, new[] { 51, 54, 57 }, new[] { 50, 53, 56 }, new[] { 49, 52, 55 } };
            int[] motif = { 62, 61, 62, 57 };

            for (int b = 0; b < 8; b++)
            {
                float t0 = b * bar;
                int[] ost = b >= 4 && b < 6 ? ostB : ostA;
                for (int s = 0; s < 8; s++)
                {
                    float acc = s == 0 || s == 4 ? 1f : 0.65f;
                    tr.Add(Spiccato(38 + ost[s], rng, 1.2f), t0 + s * eighth, 0.55f * acc);
                    tr.Add(Spiccato(50 + ost[s], rng, 1f), t0 + s * eighth, 0.35f * acc);
                }
                tr.Add(Timpani(rng, 38), t0, 0.9f);
                tr.Add(Timpani(rng, 38), t0 + beat * 2f, 0.7f);
                tr.Add(Taiko(rng, 0.9f), t0, 0.8f);
                if (b >= 4)
                {
                    tr.Add(Snare(rng), t0 + beat, 0.4f);
                    tr.Add(Snare(rng), t0 + beat * 3f, 0.45f);
                }
                if (b == 3 || b == 7)
                    for (int k = 0; k < 8; k++) tr.Add(Tom(rng, 200f - k * 12f), t0 + beat * 2f + k * eighth * 0.5f, 0.55f + k * 0.04f);
                if (b % 2 == 0) Chord(tr, swells[b / 2], t0, n => Brass(n, bar * 1.7f, 0.35f, 0.5f, 0.85f, rng), 0.3f);
                if (b == 1 || b == 5)
                    for (int k = 0; k < 4; k++) tr.Add(Brass(motif[k], beat * 0.8f, 0.02f, 0.2f, 1f, rng), t0 + k * beat, 0.4f);
            }
            tr.Add(Crash(rng), 0f, 0.3f);
            return MasterLoop(tr, 0.7f, 0.18f, 1.4f, 0.85f);
        }

        // 다운 테마 (16초): 느린 패드 + 하강하는 애가 선율
        public static float[] Incap(Rng rng)
        {
            var tr = new Track(16f, true);
            Chord(tr, new[] { 50, 53, 57 }, 0f, n => Pad(n, 8.2f, 2f, 3f, 600f, rng), 0.5f);
            Chord(tr, new[] { 50, 55, 58 }, 8f, n => Pad(n, 8.2f, 2f, 3f, 600f, rng), 0.5f);
            int[] lament = { 74, 72, 70, 69 };
            for (int k = 0; k < 4; k++) tr.Add(Strings(lament[k], 4.2f, 0.8f, 1.5f, rng, 0.6f), k * 4f, 0.55f);
            tr.Add(Pad(38, 9f, 3f, 4f, 250f, rng), 0f, 0.6f);
            tr.Add(Pad(38, 9f, 3f, 4f, 250f, rng), 8f, 0.6f);
            return MasterLoop(tr, 0.93f, 0.6f, 1f, 0.7f, 3500f);
        }

        // 심장 박동 (75 BPM, 2박 루프)
        public static float[] Heartbeat()
        {
            var y = Buffer(1.6f);
            for (int b = 0; b < 2; b++)
            {
                float t = b * 0.8f;
                AddMode(y, t, 52f, 0.07f, 1f, 0.8f, 0.004f);
                AddMode(y, t + 0.26f, 62f, 0.06f, 0.65f, 0.8f, 0.004f);
            }
            LoopApply(y, b => Filter(b, F.Low, 180f));
            return Normalize(y, 0.9f);
        }

        // 도시 앰비언스 (24초): 바람 + 낮은 도시 웅웅 + 먼 비명/쇳소리
        public static float[] Ambience(Rng rng)
        {
            const float loop = 24f, fade = 2.5f;
            var y = Buffer(loop + fade);
            var bp = new Svf(400f, 0.8f);
            var rumble = new Svf(110f, 0.7f);
            float b0 = 0, b1 = 0, b2 = 0, b3 = 0, b4 = 0, b5 = 0, b6 = 0, brown = 0f;
            float centerWalk = 0f, gust = 0.5f, gustTarget = 0.5f;
            var drone1 = new Osc();
            var drone2 = new Osc();
            for (int i = 0; i < y.Length; i++)
            {
                float w = rng.Bi;
                // 핑크 잡음 (Paul Kellet)
                b0 = 0.99886f * b0 + w * 0.0555179f;
                b1 = 0.99332f * b1 + w * 0.0750759f;
                b2 = 0.969f * b2 + w * 0.153852f;
                b3 = 0.8665f * b3 + w * 0.3104856f;
                b4 = 0.55f * b4 + w * 0.5329522f;
                b5 = -0.7616f * b5 - w * 0.016898f;
                float pink = (b0 + b1 + b2 + b3 + b4 + b5 + b6 + w * 0.5362f) * 0.11f;
                b6 = w * 0.115926f;
                brown = (brown + 0.02f * rng.Bi) / 1.02f;

                if (i % 2205 == 0) gustTarget = rng.Range(0.25f, 1f);
                gust += (gustTarget - gust) * 0.00004f;
                centerWalk += (rng.Bi - centerWalk) * 0.00002f;
                if ((i & 31) == 0) bp.Set(Mathf.Clamp(420f + centerWalk * 20000f + gust * 250f, 180f, 1200f), 0.8f);
                bp.Process(pink);
                rumble.Process(brown * 3.5f);
                y[i] = bp.BandNorm * gust * 0.9f + rumble.Low * 0.5f
                       + drone1.Next(Wave.Sine, 48f) * 0.025f + drone2.Next(Wave.Sine, 72.5f) * 0.015f;
            }
            // 먼 곳의 비명 (멀리서 들리게 어둡고 잔향 많이)
            foreach (float at in new[] { 6f, 17.5f })
            {
                float[] wail = Filter(SfxRecipes.Alert(new Rng(rng.Int(0, 1 << 30)), 1), F.Low, 900f);
                Mix(y, Reverb(wail, 0.9f, 0.6f, 0.8f, 0.3f, 2f, 0.05f, 1500f), 0.1f, at);
            }
            var clank = Buffer(2.5f);
            AddMode(clank, 0f, 310f, 0.4f, 0.5f);
            AddMode(clank, 0f, 820f, 0.25f, 0.3f);
            AddMode(clank, 0f, 1470f, 0.15f, 0.2f);
            Mix(y, Reverb(Filter(clank, F.Low, 1200f), 0.9f, 0.6f, 0.8f, 0.3f, 2f), 0.12f, 11.5f);
            return Normalize(LoopCrossfade(Normalize(y), loop, fade), 0.7f);
        }

        // ---------------- stingers ----------------

        // 호드: 상승음 → 타이코 + 크래시 + 불협 금관 + 트레몰로 현 + 서브 드롭
        public static float[] Horde(Rng rng)
        {
            var tr = new Track(4.5f, false);
            tr.Add(Riser(rng, 0.55f), 0f, 0.8f);
            const float hit = 0.55f;
            tr.Add(Taiko(rng, 0.9f), hit, 1f);
            tr.Add(Crash(rng), hit, 0.4f);
            tr.Add(SubDrop(80f, 35f, 1.5f), hit, 0.8f);
            Chord(tr, new[] { 50, 57, 62, 63, 65 }, hit, n => Brass(n, 1.1f, 0.03f, 1.5f, 1f, rng), 0.3f);
            tr.Add(Strings(74, 2f, 0.05f, 1f, rng, 1f, 12f), hit, 0.6f);
            tr.Add(Strings(62, 2f, 0.05f, 1f, rng, 1f, 12f), hit, 0.6f);
            return MasterStinger(tr, 0.85f, 0.35f, 2f, 0.9f);
        }

        // 패닉: 사이렌 같은 금관 글리산도 2번 + 스네어 롤 크레셴도 → 폭발
        public static float[] Panic(Rng rng)
        {
            var tr = new Track(5f, false);
            for (int k = 0; k < 2; k++)
            {
                float f0 = Hz(57), f1 = Hz(62);
                var s = Buffer(0.9f);
                var osc = new Osc();
                for (int i = 0; i < s.Length; i++)
                {
                    float u = i / (float)s.Length;
                    s[i] = osc.Next(Wave.Saw, Mathf.Lerp(f0, f1, Smooth(u))) * Hann(u) * 0.25f;
                }
                tr.Add(Filter(s, F.Low, 2200f, 1.2f), k * 0.8f, 0.8f);
            }
            for (int k = 0; k < 20; k++)
            {
                float u = k / 20f;
                tr.Add(Snare(rng), u * u * 0.7f + u * 0.9f, 0.15f + u * 0.4f);
            }
            const float hit = 1.6f;
            tr.Add(Crash(rng), hit, 0.45f);
            tr.Add(Taiko(rng), hit, 1f);
            Chord(tr, new[] { 50, 53, 57, 62 }, hit, n => Brass(n, 1.2f, 0.03f, 1.5f, 1f, rng), 0.3f);
            return MasterStinger(tr, 0.85f, 0.3f, 2f, 0.9f);
        }

        // 헌터: 날카롭게 상승하는 고음 현 스탭 + 트레몰로
        public static float[] Hunter(Rng rng)
        {
            var tr = new Track(2.6f, false);
            int[] notes = { 74, 75, 77, 80 };
            for (int k = 0; k < 4; k++) tr.Add(Spiccato(notes[k], rng, 1.4f), k * 0.1f, 0.8f);
            tr.Add(Strings(80, 1f, 0.02f, 0.8f, rng, 1.3f, 14f), 0.4f, 0.6f);
            tr.Add(Strings(86, 1f, 0.02f, 0.8f, rng, 1.3f, 14f), 0.4f, 0.4f);
            return MasterStinger(tr, 0.8f, 0.3f, 1.2f, 0.85f);
        }

        // 부머: 낮고 흔들리는 금관 + 반음 클러스터
        public static float[] Boomer(Rng rng)
        {
            var tr = new Track(3f, false);
            float[] a = Brass(38, 1.6f, 0.4f, 0.8f, 0.6f, rng);
            float[] b = Brass(39, 1.6f, 0.5f, 0.8f, 0.5f, rng);
            for (int i = 0; i < a.Length; i++) a[i] *= 1f + 0.25f * Mathf.Sin(TwoPi * 4.5f * i / Rate);
            tr.Add(a, 0f, 0.8f);
            tr.Add(b, 0.1f, 0.6f);
            tr.Add(Pad(26, 1.8f, 0.5f, 1f, 200f, rng), 0f, 0.8f);
            return MasterStinger(tr, 0.8f, 0.3f, 1.2f, 0.85f);
        }

        // 스모커: 반음 현 클러스터가 천천히 부풀었다 끊김 + 쉬익
        public static float[] Smoker(Rng rng)
        {
            var tr = new Track(3f, false);
            foreach (int n in new[] { 62, 63, 64 }) tr.Add(Strings(n, 1.6f, 1.4f, 0.4f, rng, 0.9f), 0f, 0.5f);
            var hiss = Buffer(1.8f);
            AddNoise(hiss, rng, 0f, 1.4f, 0.2f, F.BandNorm, 3000f, 0.7f, 0.25f);
            tr.Add(hiss, 0f, 1f);
            return MasterStinger(tr, 0.85f, 0.35f, 1.2f, 0.85f);
        }

        // 탱크 등장: 거대한 타격 + 서브 드롭 + 최강 금관 + 저음 트레몰로
        public static float[] Tank(Rng rng)
        {
            var tr = new Track(3.5f, false);
            tr.Add(Taiko(rng, 0.8f), 0f, 1f);
            tr.Add(Timpani(rng, 38), 0f, 0.8f);
            tr.Add(SubDrop(60f, 28f, 2f), 0f, 1f);
            tr.Add(Crash(rng), 0f, 0.4f);
            Chord(tr, new[] { 38, 45, 50, 56 }, 0.02f, n => Brass(n, 1.5f, 0.04f, 1.2f, 1f, rng), 0.35f);
            tr.Add(Strings(38, 2f, 0.05f, 1f, rng, 1f, 10f), 0f, 0.7f);
            return MasterStinger(tr, 0.85f, 0.3f, 2f, 0.9f);
        }

        // 구조 차량 도착: 상승하는 D 장조 금관 팡파르 + 팀파니 롤 + 크래시
        public static float[] Rescue(Rng rng)
        {
            var tr = new Track(4.5f, false);
            int[] fanfare = { 62, 66, 69, 74 };
            for (int k = 0; k < 4; k++) tr.Add(Brass(fanfare[k], 0.22f, 0.02f, 0.25f, 0.9f, rng), k * 0.16f, 0.4f);
            const float hold = 0.7f;
            Chord(tr, new[] { 50, 57, 62, 66, 69 }, hold, n => Brass(n, 1.6f, 0.05f, 1.2f, 0.95f, rng), 0.28f);
            for (int k = 0; k < 10; k++) tr.Add(Timpani(rng, 38), k * 0.06f, 0.2f + k * 0.04f);
            tr.Add(Timpani(rng, 38), hold, 0.9f);
            tr.Add(Crash(rng), hold, 0.35f);
            tr.Add(Strings(74, 2f, 0.1f, 1.2f, rng, 1f, 10f), hold, 0.4f);
            return MasterStinger(tr, 0.85f, 0.3f, 2f, 0.9f);
        }

        // 탈출 성공: 따뜻한 D 장조 스웰 + 부드러운 금관 + 종
        public static float[] Victory(Rng rng)
        {
            var tr = new Track(6f, false);
            Chord(tr, new[] { 50, 54, 57, 62 }, 0f, n => Pad(n, 3.5f, 0.8f, 2.5f, 1400f, rng), 0.6f);
            Chord(tr, new[] { 62, 66, 69 }, 0.5f, n => Brass(n, 2.5f, 0.5f, 1.5f, 0.5f, rng), 0.25f);
            tr.Add(Bell(74, 2.5f), 0.5f, 0.5f);
            tr.Add(Bell(81, 2.5f), 1.2f, 0.4f);
            tr.Add(Strings(78, 3f, 0.6f, 2f, rng, 0.8f), 1f, 0.4f);
            return MasterStinger(tr, 0.9f, 0.45f, 3f, 0.85f);
        }

        // 전멸: 느리게 하강하는 저음 현 + 낮은 조종
        public static float[] Defeat(Rng rng)
        {
            var tr = new Track(7f, false);
            int[][] chords = { new[] { 38, 50, 53, 57 }, new[] { 34, 46, 50, 53 }, new[] { 33, 45, 49, 52 } };
            for (int c = 0; c < 3; c++) Chord(tr, chords[c], c * 1.8f, n => Strings(n, 2f, 0.4f, 2f, rng, 0.5f), 0.5f);
            for (int k = 0; k < 3; k++) tr.Add(Bell(50, 3f), k * 1.8f, 0.5f);
            return MasterStinger(tr, 0.92f, 0.5f, 3f, 0.85f);
        }
    }
}
