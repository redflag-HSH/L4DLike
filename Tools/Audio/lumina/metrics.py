# WAV 비교 측정: 길이·active RMS·피크·스펙트럼 중심·대역 비율·감쇠 시간.
#   python Tools/Audio/lumina/metrics.py <폴더 또는 파일>... [--old]   (--old = 같은 이름의 옛 합성 WAV 도 같이)
# 귀로 들을 수 없으므로 교체 전후를 숫자로 비교한다. 대역: sub <100 · low 100–500 · mid 500–2k · high 2k–8k · air 8k+
import sys, os, wave, glob
import numpy as np

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), '../../..'))
OLD = os.path.join(ROOT, 'Assets/_L4D/Generated/Audio')
NEW = os.path.join(ROOT, 'Assets/_L4D/Audio/Lumina')


def load(path):
    w = wave.open(path)
    n, ch, rate = w.getnframes(), w.getnchannels(), w.getframerate()
    x = np.frombuffer(w.readframes(n), dtype=np.int16).astype(np.float64) / 32768
    if ch > 1:
        x = x.reshape(-1, ch).mean(axis=1)
    return x, rate


def active_rms(x, rate):
    b = int(rate * 0.02)
    blocks = [x[i:i + b] for i in range(0, len(x), b)]
    means = np.array([np.mean(k * k) for k in blocks if len(k)])
    gate = max(1e-18, means.max() * 10 ** (-16 / 10))
    lens = np.array([len(k) for k in blocks if len(k)])
    keep = means >= gate
    return np.sqrt(np.sum(means[keep] * lens[keep]) / np.sum(lens[keep]))


def measure(path):
    x, rate = load(path)
    dur = len(x) / rate
    rms = active_rms(x, rate)
    peak = np.max(np.abs(x)) + 1e-12
    spec = np.abs(np.fft.rfft(x * np.hanning(len(x)))) ** 2
    f = np.fft.rfftfreq(len(x), 1 / rate)
    tot = spec.sum() + 1e-18
    cen = float((spec * f).sum() / tot)
    bands = [(0, 100), (100, 500), (500, 2000), (2000, 8000), (8000, 30000)]
    share = [spec[(f >= a) & (f < b)].sum() / tot for a, b in bands]
    env = np.convolve(np.abs(x), np.ones(int(rate * 0.005)) / int(rate * 0.005), mode='same')
    ip = int(np.argmax(env))
    below = np.where(env[ip:] < env[ip] * 0.1)[0]
    decay = (below[0] / rate) if len(below) else dur - ip / rate
    return dict(dur=dur, rms=20 * np.log10(rms + 1e-12), peak=20 * np.log10(peak), cen=cen, share=share, attack=ip / rate, decay=decay)


def fmt(name, m):
    s = ' '.join(f'{v * 100:3.0f}' for v in m['share'])
    return f"{name[:46]:46} {m['dur']:5.2f}s rms{m['rms']:6.1f} pk{m['peak']:5.1f} cen{m['cen']:6.0f} [{s}] atk{m['attack']*1000:4.0f}ms dec{m['decay']:5.2f}s"


def main():
    args = [a for a in sys.argv[1:] if not a.startswith('--')]
    old = '--old' in sys.argv
    files = []
    for a in args:
        files += sorted(glob.glob(os.path.join(a, '**/*.wav'), recursive=True)) if os.path.isdir(a) else [a]
    print(f"{'file':46} {'dur':>6} {'rms':>8} {'pk':>7} {'cen':>9}  sub low mid hi air")
    for p in files:
        rel = os.path.relpath(p, NEW).replace('\\', '/') if p.startswith(NEW) else os.path.basename(p)
        print(fmt(rel, measure(p)))
        if old:
            o = os.path.join(OLD, rel)
            if os.path.exists(o):
                print(fmt('   (old)', measure(o)))


if __name__ == '__main__':
    main()
