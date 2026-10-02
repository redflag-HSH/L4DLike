using System;
using System.IO;
using UnityEngine;

namespace L4D.EditorTools
{
    // 절차적 사운드 합성 DSP (에디터 전용). 모노 float 버퍼(44.1kHz) 기반.
    // 필터(TPT SVF), 대역제한 오실레이터(polyBLEP), 포먼트 보컬, Freeverb 리버브, 루프 이음새, WAV 저장.
    public static class Synth
    {
        public const int Rate = 44100;
        const float TwoPi = Mathf.PI * 2f;

        public static float[] Buffer(float seconds) => new float[Mathf.Max(1, Mathf.CeilToInt(seconds * Rate))];
        public static int Samples(float seconds) => Mathf.RoundToInt(seconds * Rate);
        public static float Length(float[] x) => x.Length / (float)Rate;

        // 문자열 → 결정적 시드 (FNV-1a). string.GetHashCode 는 실행마다 달라질 수 있다
        public static int Seed(string name, int variant)
        {
            unchecked
            {
                uint h = 2166136261;
                foreach (char c in name) h = (h ^ c) * 16777619;
                h = (h ^ (uint)variant) * 16777619;
                return (int)(h & 0x7fffffff);
            }
        }

        public class Rng
        {
            readonly System.Random _r;
            public Rng(int seed) => _r = new System.Random(seed);
            public float Value => (float)_r.NextDouble();
            public float Bi => (float)_r.NextDouble() * 2f - 1f;
            public float Range(float a, float b) => a + (b - a) * (float)_r.NextDouble();
            public int Int(int minInclusive, int maxExclusive) => _r.Next(minInclusive, maxExclusive);
            public bool Chance(float p) => _r.NextDouble() < p;

            public float Gauss()
            {
                double u1 = 1.0 - _r.NextDouble(), u2 = _r.NextDouble();
                return (float)(Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2));
            }
        }

        // ---------------- envelopes ----------------

        public static float Exp(float t, float tau) => t < 0f ? 0f : Mathf.Exp(-t / tau);
        public static float AD(float t, float attack, float tau) =>
            t < 0f ? 0f : t < attack ? t / attack : Mathf.Exp(-(t - attack) / tau);
        // 선형 어택 → 유지 → 선형 릴리즈 (t, 끝 모두 초)
        public static float AHR(float t, float attack, float hold, float release)
        {
            if (t < 0f) return 0f;
            if (t < attack) return t / attack;
            if (t < attack + hold) return 1f;
            return Mathf.Max(0f, 1f - (t - attack - hold) / release);
        }
        public static float Hann(float u) => u <= 0f || u >= 1f ? 0f : 0.5f - 0.5f * Mathf.Cos(TwoPi * u);
        public static float Smooth(float u) => Mathf.SmoothStep(0f, 1f, u);

        // ---------------- filters ----------------

        // TPT 상태변수 필터 (Zavalishin). 컷오프를 매 샘플 바꿔도 안정적
        public class Svf
        {
            float _ic1, _ic2, _a1, _a2, _a3, _k;
            public float Low, Band, High;
            public float BandNorm => Band * _k; // 중심 이득 1 인 밴드패스

            public Svf() => Set(1000f, 0.707f);
            public Svf(float fc, float q) => Set(fc, q);

            public void Set(float fc, float q)
            {
                fc = Mathf.Clamp(fc, 10f, Rate * 0.45f);
                float g = Mathf.Tan(Mathf.PI * fc / Rate);
                _k = 1f / Mathf.Max(0.05f, q);
                _a1 = 1f / (1f + g * (g + _k));
                _a2 = g * _a1;
                _a3 = g * _a2;
            }

            public void Process(float x)
            {
                float v3 = x - _ic2;
                float v1 = _a1 * _ic1 + _a2 * v3;
                float v2 = _ic2 + _a2 * _ic1 + _a3 * v3;
                _ic1 = 2f * v1 - _ic1;
                _ic2 = 2f * v2 - _ic2;
                Low = v2;
                Band = v1;
                High = x - _k * v1 - v2;
            }
        }

        public enum F { Low, High, Band, BandNorm }

        static float Out(Svf s, F type) => type switch
        {
            F.Low => s.Low,
            F.High => s.High,
            F.Band => s.Band,
            _ => s.BandNorm,
        };

        public static float[] Filter(float[] x, F type, float fc, float q = 0.707f)
        {
            var s = new Svf(fc, q);
            for (int i = 0; i < x.Length; i++)
            {
                s.Process(x[i]);
                x[i] = Out(s, type);
            }
            return x;
        }

        // 시간(초)에 따라 컷오프가 변하는 필터
        public static float[] Filter(float[] x, F type, Func<float, float> fcAt, float q = 0.707f)
        {
            var s = new Svf(fcAt(0f), q);
            for (int i = 0; i < x.Length; i++)
            {
                if ((i & 15) == 0) s.Set(fcAt(i / (float)Rate), q);
                s.Process(x[i]);
                x[i] = Out(s, type);
            }
            return x;
        }

        // 4차 (24dB/oct) 로우/하이패스
        public static float[] Filter4(float[] x, F type, float fc) => Filter(Filter(x, type, fc, 0.54f), type, fc, 1.31f);

        public static float[] DcBlock(float[] x)
        {
            float px = 0f, py = 0f;
            for (int i = 0; i < x.Length; i++)
            {
                float y = x[i] - px + 0.9975f * py;
                px = x[i];
                py = y;
                x[i] = y;
            }
            return x;
        }

        // ---------------- oscillators ----------------

        static float PolyBlep(double t, double dt)
        {
            if (t < dt)
            {
                t /= dt;
                return (float)(t + t - t * t - 1.0);
            }
            if (t > 1.0 - dt)
            {
                t = (t - 1.0) / dt;
                return (float)(t * t + t + t + 1.0);
            }
            return 0f;
        }

        public enum Wave { Sine, Saw, Square, Triangle }

        public class Osc
        {
            double _phase;
            public bool Wrapped { get; private set; }
            public double Phase => _phase;

            public Osc(double phase = 0.0) => _phase = phase;

            void Advance(double dt)
            {
                _phase += dt;
                Wrapped = _phase >= 1.0;
                if (Wrapped) _phase -= Math.Floor(_phase);
            }

            public float Next(Wave wave, float freq, float pulseWidth = 0.5f)
            {
                double dt = Math.Min(0.49, Math.Abs(freq) / Rate);
                float y;
                switch (wave)
                {
                    case Wave.Saw:
                        y = (float)(2.0 * _phase - 1.0) - PolyBlep(_phase, dt);
                        break;
                    case Wave.Square:
                    {
                        double p2 = _phase + pulseWidth;
                        if (p2 >= 1.0) p2 -= 1.0;
                        float s1 = (float)(2.0 * _phase - 1.0) - PolyBlep(_phase, dt);
                        float s2 = (float)(2.0 * p2 - 1.0) - PolyBlep(p2, dt);
                        y = s1 - s2 + (2f * pulseWidth - 1f);
                        break;
                    }
                    case Wave.Triangle:
                        y = (float)(1.0 - 4.0 * Math.Abs(_phase - 0.5));
                        break;
                    default:
                        y = (float)Math.Sin(2.0 * Math.PI * _phase);
                        break;
                }
                Advance(dt);
                return y;
            }
        }

        // 주파수/진폭을 시간 함수로 주는 톤 (u = 0..1 정규화 시간)
        public static void AddTone(float[] y, float at, float dur, Wave wave, Func<float, float> freq, Func<float, float> amp, float gain = 1f, double phase = 0.0)
        {
            var osc = new Osc(phase);
            int start = Samples(at), n = Samples(dur);
            for (int i = 0; i < n; i++)
            {
                int j = start + i;
                if (j >= y.Length) break;
                float u = i / (float)n;
                float s = osc.Next(wave, freq(u));
                if (j >= 0) y[j] += s * amp(u) * gain;
            }
        }

        // 감쇠 사인 (타격음 저역, 금속 공명 모드). glide = 끝 주파수 비율 (tau*3 동안)
        public static void AddMode(float[] y, float at, float freq, float tau, float gain, float glide = 1f, float attack = 0.0005f)
        {
            int start = Samples(at), n = Samples(attack + tau * 7f);
            double phase = 0.0;
            for (int i = 0; i < n; i++)
            {
                int j = start + i;
                if (j >= y.Length) break;
                float t = i / (float)Rate;
                float f = freq * Mathf.Lerp(1f, glide, Mathf.Clamp01(t / (tau * 3f)));
                phase += f / Rate;
                if (j >= 0) y[j] += (float)Math.Sin(2.0 * Math.PI * phase) * AD(t, attack, tau) * gain;
            }
        }

        // 필터 잡음 버스트. fcEnd >= 0 이면 컷오프가 tau*3 동안 fc → fcEnd 로 이동
        public static void AddNoise(float[] y, Rng rng, float at, float attack, float tau, F type, float fc, float q, float gain, float fcEnd = -1f)
        {
            var s = new Svf(fc, q);
            int start = Samples(at), n = Samples(attack + tau * 7f);
            for (int i = 0; i < n; i++)
            {
                int j = start + i;
                if (j >= y.Length) break;
                float t = i / (float)Rate;
                if (fcEnd >= 0f && (i & 15) == 0)
                    s.Set(fc * Mathf.Pow(fcEnd / fc, Mathf.Clamp01(t / (tau * 3f))), q);
                s.Process(rng.Bi);
                if (j >= 0) y[j] += Out(s, type) * AD(t, attack, tau) * gain;
            }
        }

        // 금속성 클릭: 잡음 트랜지언트 + 비조화 공명 모드
        public static void AddClick(float[] y, Rng rng, float at, float freq, float gain, float tau = 0.003f, float ring = 0.012f)
        {
            AddNoise(y, rng, at, 0.0002f, tau, F.BandNorm, freq, 1.5f, gain);
            if (ring <= 0f) return;
            AddMode(y, at, freq * 0.93f, ring, gain * 0.35f);
            AddMode(y, at, freq * 1.47f, ring * 0.7f, gain * 0.22f);
            AddMode(y, at, freq * 2.09f, ring * 0.5f, gain * 0.15f);
        }

        // 마찰 슬라이드 (탄창/슬라이드/지퍼): 대역 잡음이 f0 → f1 로 이동
        public static void AddSlide(float[] y, Rng rng, float at, float dur, float f0, float f1, float gain, float q = 2f)
        {
            var s = new Svf(f0, q);
            int start = Samples(at), n = Samples(dur);
            float grain = 0f;
            for (int i = 0; i < n; i++)
            {
                int j = start + i;
                if (j >= y.Length) break;
                float u = i / (float)n;
                if ((i & 15) == 0) s.Set(f0 * Mathf.Pow(f1 / f0, u), q);
                // 거친 표면: 진폭을 불규칙하게
                grain += (rng.Value - grain) * 0.02f;
                s.Process(rng.Bi * (0.5f + grain));
                if (j >= 0) y[j] += s.BandNorm * Hann(u) * gain;
            }
        }

        // 덜그럭: 짧은 클릭 여러 개 (알약통, 탄약 상자, 파편)
        public static void AddRattle(float[] y, Rng rng, float at, float dur, int count, float fLow, float fHigh, float gain, float decay = 1f)
        {
            for (int k = 0; k < count; k++)
            {
                float u = rng.Value;
                float t = at + u * dur;
                float g = gain * rng.Range(0.3f, 1f) * Mathf.Lerp(1f, 1f - decay * 0.8f, u);
                AddClick(y, rng, t, rng.Range(fLow, fHigh), g, rng.Range(0.001f, 0.003f), rng.Range(0.003f, 0.01f));
            }
        }

        // 휙: 공기를 가르는 소리. 대역 중심이 fLow → fHigh → fLow
        public static void AddWhoosh(float[] y, Rng rng, float at, float dur, float fLow, float fHigh, float gain)
        {
            var s = new Svf(fLow, 1.2f);
            var lp = new Svf(300f, 0.7f);
            int start = Samples(at), n = Samples(dur);
            for (int i = 0; i < n; i++)
            {
                int j = start + i;
                if (j >= y.Length) break;
                float u = i / (float)n;
                float shape = Mathf.Sin(u * Mathf.PI);
                if ((i & 15) == 0) s.Set(fLow * Mathf.Pow(fHigh / fLow, shape), 1.2f);
                float w = rng.Bi;
                s.Process(w);
                lp.Process(w);
                if (j >= 0) y[j] += (s.BandNorm + lp.Low * 0.6f) * Mathf.Pow(shape, 1.5f) * gain;
            }
        }

        // 액체 거품: 짧게 음이 올라가는 사인 (피, 담즙, 꾸르륵)
        public static void AddBubbles(float[] y, Rng rng, float at, float dur, int count, float fLow, float fHigh, float gain)
        {
            for (int k = 0; k < count; k++)
            {
                float t = at + rng.Value * dur;
                float f = rng.Range(fLow, fHigh);
                float len = rng.Range(0.012f, 0.035f);
                float g = gain * rng.Range(0.3f, 1f);
                AddTone(y, t, len, Wave.Sine, u => f * (1f + u * 1.2f), u => Mathf.Sin(u * Mathf.PI) * (1f - u), g);
            }
        }

        // ---------------- vocal (formant) ----------------

        public struct Vowel
        {
            public float f1, f2, f3, f4;

            public Vowel(float f1, float f2, float f3, float f4)
            {
                this.f1 = f1;
                this.f2 = f2;
                this.f3 = f3;
                this.f4 = f4;
            }

            public static Vowel Lerp(Vowel a, Vowel b, float t) =>
                new Vowel(Mathf.Lerp(a.f1, b.f1, t), Mathf.Lerp(a.f2, b.f2, t), Mathf.Lerp(a.f3, b.f3, t), Mathf.Lerp(a.f4, b.f4, t));

            public static readonly Vowel A = new Vowel(730f, 1090f, 2440f, 3400f);
            public static readonly Vowel O = new Vowel(570f, 840f, 2410f, 3300f);
            public static readonly Vowel U = new Vowel(320f, 870f, 2240f, 3200f);
            public static readonly Vowel E = new Vowel(530f, 1840f, 2480f, 3500f);
            public static readonly Vowel I = new Vowel(290f, 2290f, 3010f, 3700f);
            public static readonly Vowel AE = new Vowel(660f, 1720f, 2410f, 3450f);
            public static readonly Vowel UH = new Vowel(520f, 1190f, 2390f, 3350f);
        }

        public class VoiceSpec
        {
            public float duration = 1f;
            public Func<float, float> pitch = u => 120f; // f0 (Hz), u = 0..1
            public Func<float, float> amp = u => Hann(u);
            public Vowel from = Vowel.A, to = Vowel.A;
            public Func<float, float> vowelBlend = u => u;
            public float formantShift = 1f;  // 성도 크기 (<1 = 크고 굵은 목)
            public float bandwidth = 1f;     // 포먼트 대역폭 배율 (클수록 탁함)
            public float breath = 0.15f;     // 기식 잡음 비율
            public float jitter = 0.015f;    // 음높이 흔들림 (비율)
            public float shimmer = 0.08f;    // 주기별 진폭 흔들림
            public float rough = 0f;         // 서브하모닉/으르렁 (0~1)
            public float growlRate = 38f;    // 으르렁 진폭 변조 (Hz)
            public float fry = 0f;           // 보컬 프라이: 불규칙 펄스 (0~1)
            public float drive = 1f;         // tanh 포화
            public float vibratoRate = 5.5f, vibratoDepth = 0f;
            public float brightness = 1f;    // F3/F4 이득
        }

        public static float[] Voice(VoiceSpec v, Rng rng)
        {
            int n = Samples(v.duration);
            var y = new float[n];
            var f1 = new Svf();
            var f2 = new Svf();
            var f3 = new Svf();
            var f4 = new Svf();
            var tilt = new Svf(900f, 0.6f);
            double phase = rng.Value;
            float wobble = 0f, cycleAmp = 1f, cycleJit = 0f;
            int cycle = 0;
            float growlPhase = rng.Value;
            float bw = v.bandwidth;

            for (int i = 0; i < n; i++)
            {
                float u = i / (float)n;
                float sec = i / (float)Rate;
                wobble += (rng.Bi - wobble) * 0.003f; // ~20Hz 이하 랜덤 워크 (표준편차 ≈ 0.022)
                float vib = 1f + v.vibratoDepth * Mathf.Sin(TwoPi * v.vibratoRate * sec);
                float f0 = Mathf.Max(25f, v.pitch(u) * (1f + wobble / 0.022f * v.jitter + cycleJit) * vib);
                double dt = f0 / Rate;
                phase += dt;
                if (phase >= 1.0)
                {
                    phase -= 1.0;
                    cycle++;
                    cycleAmp = Mathf.Max(0f, 1f + rng.Gauss() * v.shimmer);
                    cycleJit = rng.Gauss() * v.fry * 0.12f;
                    if (v.fry > 0f && rng.Chance(v.fry * 0.2f)) cycleAmp *= 0.15f; // 펄스 누락
                }

                // 성문 음원: 하강 톱니 (대역제한) + 스펙트럼 기울기
                float src = -((float)(2.0 * phase - 1.0) - PolyBlep(phase, dt));
                tilt.Process(src);
                src = Mathf.Lerp(src, tilt.Low * 2f, 0.55f) * cycleAmp;
                if (v.rough > 0f)
                {
                    if ((cycle & 1) == 1) src *= 1f - v.rough * 0.7f; // 주기 배가 → 서브하모닉
                    growlPhase += v.growlRate * (1f + wobble * 8f) / Rate;
                    src *= 1f + v.rough * 0.6f * Mathf.Sin(TwoPi * growlPhase);
                }
                float noise = rng.Bi * (0.55f + 0.45f * (float)phase);
                float exc = src * (1f - v.breath) + noise * v.breath * 1.6f;

                if ((i & 15) == 0)
                {
                    Vowel w = Vowel.Lerp(v.from, v.to, Mathf.Clamp01(v.vowelBlend(u)));
                    float s = v.formantShift;
                    f1.Set(w.f1 * s, w.f1 * s / (90f * bw));
                    f2.Set(w.f2 * s, w.f2 * s / (110f * bw));
                    f3.Set(w.f3 * s, w.f3 * s / (170f * bw));
                    f4.Set(w.f4 * s, w.f4 * s / (260f * bw));
                }
                f1.Process(exc);
                f2.Process(exc);
                f3.Process(exc);
                f4.Process(exc);
                float o = f1.BandNorm + f2.BandNorm * 0.7f + (f3.BandNorm * 0.4f + f4.BandNorm * 0.22f) * v.brightness + tilt.Low * 0.25f;
                y[i] = o * v.amp(u);
            }
            if (v.drive > 1f) Drive(y, v.drive);
            return Normalize(DcBlock(y));
        }

        // ---------------- mixing / dynamics ----------------

        public static void Mix(float[] dst, float[] src, float gain = 1f, float at = 0f)
        {
            int off = Samples(at);
            for (int i = 0; i < src.Length; i++)
            {
                int j = i + off;
                if (j < 0) continue;
                if (j >= dst.Length) break;
                dst[j] += src[i] * gain;
            }
        }

        // 루프 버퍼에 감아 넣기 (끝을 넘는 부분은 앞으로)
        public static void MixWrapped(float[] dst, float[] src, float gain, int offset)
        {
            int n = dst.Length;
            for (int i = 0; i < src.Length; i++)
            {
                int j = ((i + offset) % n + n) % n;
                dst[j] += src[i] * gain;
            }
        }

        public static float[] Scale(float[] x, float g)
        {
            for (int i = 0; i < x.Length; i++) x[i] *= g;
            return x;
        }

        public static float[] Drive(float[] x, float amount)
        {
            float norm = 1f / (float)Math.Tanh(amount);
            for (int i = 0; i < x.Length; i++) x[i] = (float)Math.Tanh(x[i] * amount) * norm;
            return x;
        }

        public static float Peak(float[] x)
        {
            float p = 0f;
            foreach (float s in x) p = Mathf.Max(p, Mathf.Abs(s));
            return p;
        }

        public static float Rms(float[] x)
        {
            double sum = 0;
            foreach (float s in x) sum += s * s;
            return (float)Math.Sqrt(sum / Math.Max(1, x.Length));
        }

        public static float[] Normalize(float[] x, float peak = 0.89f)
        {
            float p = Peak(x);
            return p > 1e-6f ? Scale(x, peak / p) : x;
        }

        public static float[] FadeIn(float[] x, float seconds)
        {
            int n = Mathf.Min(x.Length, Samples(seconds));
            for (int i = 0; i < n; i++) x[i] *= i / (float)n;
            return x;
        }

        public static float[] FadeOut(float[] x, float seconds)
        {
            int n = Mathf.Min(x.Length, Samples(seconds));
            for (int i = 0; i < n; i++) x[x.Length - 1 - i] *= i / (float)n;
            return x;
        }

        public static float[] Resize(float[] x, float seconds)
        {
            var y = new float[Mathf.Max(1, Samples(seconds))];
            Array.Copy(x, y, Mathf.Min(x.Length, y.Length));
            return y;
        }

        // 끝의 무음(-60dB 이하)을 잘라 파일 크기를 줄인다
        public static float[] TrimTail(float[] x, float threshold = 0.001f, float pad = 0.02f)
        {
            int last = x.Length - 1;
            while (last > 0 && Mathf.Abs(x[last]) < threshold) last--;
            int len = Mathf.Min(x.Length, last + 1 + Samples(pad));
            var y = Resize(x, len / (float)Rate);
            return FadeOut(y, Mathf.Min(pad, 0.01f));
        }

        public static float[] Reverse(float[] x)
        {
            Array.Reverse(x);
            return x;
        }

        public static float[] Copy(float[] x) => (float[])x.Clone();

        // ---------------- reverb / echo ----------------

        // Freeverb (모노). tail = 입력 뒤에 붙일 잔향 길이, hiCut = 잔향 고역 감쇠
        public static float[] Reverb(float[] x, float room, float damp, float wet, float dry = 1f, float tail = 1.5f,
                                     float predelay = 0.012f, float hiCut = 7000f)
        {
            var y = new float[x.Length + Samples(tail)];
            var wetBuf = ReverbCore(x, y.Length, room, damp, predelay, hiCut);
            for (int i = 0; i < y.Length; i++) y[i] = (i < x.Length ? x[i] * dry : 0f) + wetBuf[i] * wet;
            return y;
        }

        // 무결절 루프용: 버퍼를 3번 이어 붙여 잔향이 정상 상태가 된 마지막 구간을 쓴다
        public static float[] LoopReverb(float[] x, float room, float damp, float wet, float dry = 1f, float hiCut = 7000f)
        {
            int n = x.Length;
            var tiled = new float[n * 3];
            for (int k = 0; k < 3; k++) Array.Copy(x, 0, tiled, k * n, n);
            var wetBuf = ReverbCore(tiled, tiled.Length, room, damp, 0.012f, hiCut);
            var y = new float[n];
            for (int i = 0; i < n; i++) y[i] = x[i] * dry + wetBuf[2 * n + i] * wet;
            return y;
        }

        static readonly int[] CombTuning = { 1116, 1188, 1277, 1356, 1422, 1491, 1557, 1617 };
        static readonly int[] AllpassTuning = { 556, 441, 341, 225 };

        static float[] ReverbCore(float[] x, int length, float room, float damp, float predelay, float hiCut)
        {
            float feedback = Mathf.Clamp(room, 0f, 1f) * 0.28f + 0.7f;
            float d = Mathf.Clamp01(damp) * 0.4f;
            var combs = new float[CombTuning.Length][];
            var combIdx = new int[CombTuning.Length];
            var combStore = new float[CombTuning.Length];
            for (int c = 0; c < combs.Length; c++) combs[c] = new float[CombTuning[c]];
            var aps = new float[AllpassTuning.Length][];
            var apIdx = new int[AllpassTuning.Length];
            for (int a = 0; a < aps.Length; a++) aps[a] = new float[AllpassTuning[a]];

            int pre = Samples(predelay);
            var outBuf = new float[length];
            var lp = new Svf(hiCut, 0.707f);
            for (int i = 0; i < length; i++)
            {
                int src = i - pre;
                float input = (src >= 0 && src < x.Length ? x[src] : 0f) * 0.015f;
                float acc = 0f;
                for (int c = 0; c < combs.Length; c++)
                {
                    float[] buf = combs[c];
                    int k = combIdx[c];
                    float o = buf[k];
                    combStore[c] = o * (1f - d) + combStore[c] * d;
                    buf[k] = input + combStore[c] * feedback;
                    combIdx[c] = k + 1 == buf.Length ? 0 : k + 1;
                    acc += o;
                }
                for (int a = 0; a < aps.Length; a++)
                {
                    float[] buf = aps[a];
                    int k = apIdx[a];
                    float bo = buf[k];
                    float o = -acc + bo;
                    buf[k] = acc + bo * 0.5f;
                    apIdx[a] = k + 1 == buf.Length ? 0 : k + 1;
                    acc = o;
                }
                lp.Process(acc * 3f);
                outBuf[i] = lp.Low;
            }
            return outBuf;
        }

        // 건물 반사 에코: 지연된 사본을 로우패스로 어둡게 겹친다
        public static float[] Echoes(float[] x, float[] times, float[] gains, float lowpass, float tail)
        {
            var y = new float[x.Length + Samples(tail)];
            Array.Copy(x, y, x.Length);
            var dark = Filter(Copy(x), F.Low, lowpass, 0.6f);
            for (int e = 0; e < times.Length; e++) Mix(y, dark, gains[e], times[e]);
            return y;
        }

        // ---------------- loops ----------------

        // 상태가 있는 처리(필터, DC 차단)를 루프에 걸 때: 두 번 이어 붙여 처리하고 정상 상태인 뒤쪽을 쓴다.
        // 그냥 걸면 처음 몇 샘플이 빈 상태에서 시작해 루프 이음새가 튄다
        public static float[] LoopApply(float[] x, Func<float[], float[]> process)
        {
            int n = x.Length;
            var tiled = new float[n * 2];
            Array.Copy(x, 0, tiled, 0, n);
            Array.Copy(x, 0, tiled, n, n);
            float[] y = process(tiled);
            Array.Copy(y, n, x, 0, n);
            return x;
        }

        // len + fade 길이로 만든 소리의 꼬리를 앞부분에 등전력 크로스페이드 → len 길이 무결절 루프 (잡음 계열)
        public static float[] LoopCrossfade(float[] x, float loopSeconds, float fadeSeconds)
        {
            int len = Samples(loopSeconds), f = Samples(fadeSeconds);
            var y = new float[len];
            Array.Copy(x, y, Mathf.Min(len, x.Length));
            for (int i = 0; i < f && len + i < x.Length; i++)
            {
                float t = i / (float)f;
                y[i] = x[i] * Mathf.Sin(t * Mathf.PI * 0.5f) + x[len + i] * Mathf.Cos(t * Mathf.PI * 0.5f);
            }
            return y;
        }

        // ---------------- WAV ----------------

        public static byte[] EncodeWav(float[] x)
        {
            using var ms = new MemoryStream(44 + x.Length * 2);
            using var w = new BinaryWriter(ms);
            int dataLen = x.Length * 2;
            w.Write(new[] { 'R', 'I', 'F', 'F' });
            w.Write(36 + dataLen);
            w.Write(new[] { 'W', 'A', 'V', 'E', 'f', 'm', 't', ' ' });
            w.Write(16);
            w.Write((short)1);  // PCM
            w.Write((short)1);  // mono
            w.Write(Rate);
            w.Write(Rate * 2);
            w.Write((short)2);
            w.Write((short)16);
            w.Write(new[] { 'd', 'a', 't', 'a' });
            w.Write(dataLen);
            foreach (float s in x) w.Write((short)Mathf.RoundToInt(Mathf.Clamp(s, -1f, 1f) * 32767f));
            w.Flush();
            return ms.ToArray();
        }

        // 내용이 같으면 쓰지 않는다 (불필요한 재임포트 방지). 썼으면 true
        public static bool WriteWavIfChanged(string path, float[] x)
        {
            byte[] bytes = EncodeWav(x);
            if (File.Exists(path))
            {
                byte[] old = File.ReadAllBytes(path);
                if (old.Length == bytes.Length && old.AsSpan().SequenceEqual(bytes)) return false;
            }
            File.WriteAllBytes(path, bytes);
            return true;
        }
    }
}
