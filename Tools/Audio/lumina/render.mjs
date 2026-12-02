// Lumina SFX 레시피를 게임용 WAV 로 굽는다 (에디터 밖 도구, Node 22.12+).
//   node Tools/Audio/lumina/render.mjs [--only 접두어,접두어] [--dry]
// map.json: 게임 소리 이름(예: "Weapons/Pistol_Fire") → 레이어·변형·자르기·음량.
// 출력: Assets/_L4D/Audio/Lumina/<이름>[_n].wav (모노 44.1kHz 16비트, 루프·stereo 지정만 원래 채널) + manifest.json
// AudioFactory 는 이 폴더에 파일이 있으면 합성 대신 쓴다. 음량 기본 = 같은 이름의 옛 합성 WAV 와 같은 active RMS
// (믹스 균형을 유지 — SoundDef.volume 은 그대로 의미가 있다). 스킬 경로는 LUMINA_SFX 환경 변수(기본 ~/.claude/skills/lumina-sfx).
import { existsSync, mkdirSync, readFileSync, writeFileSync, readdirSync, unlinkSync } from 'node:fs';
import { homedir } from 'node:os';
import { dirname, join, resolve } from 'node:path';
import { fileURLToPath, pathToFileURL } from 'node:url';

const HERE = dirname(fileURLToPath(import.meta.url));
const PROJECT = resolve(HERE, '../../..');
const SKILL = process.env.LUMINA_SFX || join(homedir(), '.claude/skills/lumina-sfx');
const RATE = 44100;
const args = process.argv.slice(2);
const opt = (k, d) => args.includes(k) ? args[args.indexOf(k) + 1] : d;
const OUT = resolve(opt('--out', join(PROJECT, 'Assets/_L4D/Audio/Lumina')));
const OLD = join(PROJECT, 'Assets/_L4D/Generated/Audio');
const MAP = resolve(opt('--map', join(HERE, 'map.json')));
const only = opt('--only', '').split(',').filter(Boolean);
const dry = args.includes('--dry');

const { renderChannels, activeRms } = await import(pathToFileURL(join(SKILL, 'engine/render.ts')).href);
const catalog = JSON.parse(readFileSync(join(SKILL, 'catalog.json'), 'utf8'));
const byId = new Map(catalog.sounds.map(s => [s.id, s]));
const map = JSON.parse(readFileSync(MAP, 'utf8'));
const recipes = new Map();

async function recipe(id) {
  if (!recipes.has(id)) {
    if (!byId.has(id)) throw new Error('카탈로그에 없는 레시피: ' + id);
    const { default: r } = await import(pathToFileURL(join(SKILL, 'recipes', id + '.ts')).href);
    recipes.set(id, r);
  }
  return recipes.get(id);
}

// FNV-1a: 이름 + 변형 → 시드 (매번 같은 결과)
function seedOf(text) {
  let h = 2166136261;
  for (let i = 0; i < text.length; i++) { h ^= text.charCodeAt(i); h = Math.imul(h, 16777619); }
  return h >>> 0;
}

const db = x => Math.pow(10, x / 20);
const peakOf = x => x.reduce((m, v) => Math.max(m, Math.abs(v)), 0);

function readWav(path) {
  const b = readFileSync(path);
  let p = 12, fmt = null, data = null;
  while (p + 8 <= b.length) {
    const id = b.toString('ascii', p, p + 4), size = b.readUInt32LE(p + 4);
    if (id === 'fmt ') fmt = { ch: b.readUInt16LE(p + 10), rate: b.readUInt32LE(p + 12), bits: b.readUInt16LE(p + 22) };
    if (id === 'data') data = b.subarray(p + 8, p + 8 + size);
    p += 8 + size + (size & 1);
  }
  if (!fmt || !data || fmt.bits !== 16) throw new Error('16비트 PCM WAV 가 아님: ' + path);
  const frames = data.length / (2 * fmt.ch), out = new Float32Array(frames);
  for (let i = 0; i < frames; i++) {
    let s = 0;
    for (let c = 0; c < fmt.ch; c++) s += data.readInt16LE((i * fmt.ch + c) * 2) / 32768;
    out[i] = s / fmt.ch;
  }
  return out;
}

function writeWav(path, channels) {
  const frames = channels[0].length, n = channels.length, buf = Buffer.alloc(44 + frames * n * 2);
  buf.write('RIFF', 0); buf.writeUInt32LE(buf.length - 8, 4); buf.write('WAVE', 8); buf.write('fmt ', 12);
  buf.writeUInt32LE(16, 16); buf.writeUInt16LE(1, 20); buf.writeUInt16LE(n, 22); buf.writeUInt32LE(RATE, 24);
  buf.writeUInt32LE(RATE * n * 2, 28); buf.writeUInt16LE(n * 2, 32); buf.writeUInt16LE(16, 34);
  buf.write('data', 36); buf.writeUInt32LE(frames * n * 2, 40);
  for (let i = 0; i < frames; i++) for (let c = 0; c < n; c++) {
    const s = Math.max(-1, Math.min(1, channels[c][i]));
    buf.writeInt16LE(Math.round(s * (s < 0 ? 32768 : 32767)), 44 + (i * n + c) * 2);
  }
  mkdirSync(dirname(path), { recursive: true });
  if (existsSync(path) && readFileSync(path).equals(buf)) return false;
  writeFileSync(path, buf);
  return true;
}

// 2차 필터 (RBJ). kind = hp | lp | peak(dB) | lowshelf(dB) | highshelf(dB)
function biquad(x, kind, f, q = 0.707, gainDb = 0) {
  const w = 2 * Math.PI * f / RATE, cw = Math.cos(w), sw = Math.sin(w), a = sw / (2 * q), A = Math.pow(10, gainDb / 40);
  let b0, b1, b2, a0, a1, a2;
  if (kind === 'lp') { b0 = (1 - cw) / 2; b1 = 1 - cw; b2 = b0; a0 = 1 + a; a1 = -2 * cw; a2 = 1 - a; }
  else if (kind === 'hp') { b0 = (1 + cw) / 2; b1 = -(1 + cw); b2 = b0; a0 = 1 + a; a1 = -2 * cw; a2 = 1 - a; }
  else if (kind === 'peak') { b0 = 1 + a * A; b1 = -2 * cw; b2 = 1 - a * A; a0 = 1 + a / A; a1 = -2 * cw; a2 = 1 - a / A; }
  else {
    const s = 2 * Math.sqrt(A) * a, low = kind === 'lowshelf';
    b0 = A * ((A + 1) + (low ? -1 : 1) * (A - 1) * cw + s);
    b1 = (low ? 2 : -2) * A * ((A - 1) + (low ? -1 : 1) * (A + 1) * cw);
    b2 = A * ((A + 1) + (low ? -1 : 1) * (A - 1) * cw - s);
    a0 = (A + 1) + (low ? 1 : -1) * (A - 1) * cw + s;
    a1 = (low ? -2 : 2) * ((A - 1) + (low ? 1 : -1) * (A + 1) * cw);
    a2 = (A + 1) + (low ? 1 : -1) * (A - 1) * cw - s;
  }
  const y = new Float32Array(x.length);
  let x1 = 0, x2 = 0, y1 = 0, y2 = 0;
  for (let i = 0; i < x.length; i++) {
    const v = (b0 * x[i] + b1 * x1 + b2 * x2 - a1 * y1 - a2 * y2) / a0;
    x2 = x1; x1 = x[i]; y2 = y1; y1 = v; y[i] = v;
  }
  return y;
}

// 짧은 방 반사 (Schroeder: 빗살 4 + 올패스 2, 고역 감쇠) — 손에 든 총 조작음에 가까운 반사·꼬리를 준다.
// room = { rt: 잔향 시간(초, -60dB), wet: dB, hp: 젖은 소리 고역통과 Hz(웅웅 방지) }. 길이를 rt 만큼 늘린다
function applyRoom(ch, room) {
  if (!room) return ch;
  const rt = room.rt ?? 0.25, wet = db(room.wet ?? -14), extra = Math.round(rt * RATE);
  const combs = [0.0297, 0.0371, 0.0411, 0.0437].map(t => Math.round(t * RATE));
  const aps = [[0.005, 0.7], [0.0017, 0.7]].map(([t, g]) => [Math.round(t * RATE), g]);
  return ch.map(c => {
    const n = c.length + extra, x = new Float32Array(n); x.set(c);
    const sum = new Float32Array(n);
    for (const d of combs) {
      const g = Math.pow(10, -3 * d / RATE / rt), buf = new Float32Array(d); let k = 0, lp = 0;
      for (let i = 0; i < n; i++) {
        const y = buf[k]; lp = y * 0.6 + lp * 0.4;        // 반사마다 고역이 빠진다
        buf[k] = x[i] + lp * g; k = (k + 1) % d; sum[i] += y * 0.25;
      }
    }
    let w = sum;
    for (const [d, g] of aps) {
      const buf = new Float32Array(d), out = new Float32Array(n); let k = 0;
      for (let i = 0; i < n; i++) { const b = buf[k], v = w[i] + b * g; out[i] = b - v * g; buf[k] = v; k = (k + 1) % d; }
      w = out;
    }
    if (room.hp) w = biquad(w, 'hp', room.hp);
    const y = new Float32Array(n);
    for (let i = 0; i < n; i++) y[i] = x[i] + w[i] * wet;
    // 늘린 끝을 잘라 낼 수 있게 끝 무음은 shape 처럼 정리하지 않는다 — 끝 20ms 페이드
    const f = Math.round(0.02 * RATE);
    for (let i = 0; i < f; i++) y[n - 1 - i] *= i / f;
    return y;
  });
}

function applyEq(x, eq) {
  for (const e of eq || []) x = biquad(x, e.type, e.f, e.q ?? 0.707, e.db ?? 0);
  return x;
}

// 렌더 → (모노로) 레이어 합. 레이어 = { id, params, macros, gainDb, offset, start, end, eq, seed }
async function renderLayers(layers, seed, keepStereo) {
  const parts = [];
  for (const [i, L] of layers.entries()) {
    const r = await recipe(L.id);
    let ch = renderChannels(r, { seed: L.seed ?? (seed + i * 1009) >>> 0, params: L.params || {}, macros: L.macros || {} }, RATE);
    if (!keepStereo) ch = [ch.length === 1 ? ch[0] : ch[0].map((v, k) => (v + ch[1][k]) * 0.5)];
    const s0 = Math.round((L.start || 0) * RATE), s1 = L.end ? Math.round(L.end * RATE) : ch[0].length;
    // 레이어 끝 페이드(fade 초, 자른 레이어가 툭 끊기지 않게) — 필터 뒤에 걸어 잘린 끝도 부드럽게
    const fade = Math.round((L.fade ?? (L.end ? 0.015 : 0)) * RATE);
    ch = ch.map(c => {
      const y = applyEq(c.slice(s0, s1), L.eq);
      for (let k = 0; k < fade && k < y.length; k++) y[y.length - 1 - k] *= Math.pow(k / fade, 2);
      // 음량 곡선 env = [[초, dB], …] (dB 로 직선 보간, 마지막 점 뒤는 그 값) — 현장 녹음 몸통을 시간에 따라 줄여 앞 타격 밑에 깔 때
      if (L.env) for (let k = 0; k < y.length; k++) {
        const t = k / RATE, pts = L.env;
        let g = pts[pts.length - 1][1];
        for (let j = 0; j < pts.length - 1; j++) if (t < pts[j + 1][0]) {
          g = t <= pts[j][0] ? pts[j][1] : pts[j][1] + (pts[j + 1][1] - pts[j][1]) * (t - pts[j][0]) / (pts[j + 1][0] - pts[j][0]);
          break;
        }
        y[k] *= db(g);
      }
      return y;
    });
    parts.push({ ch, gain: db(L.gainDb || 0), at: Math.round((L.offset || 0) * RATE) });
  }
  const nch = keepStereo ? Math.max(...parts.map(p => p.ch.length)) : 1;
  const len = Math.max(...parts.map(p => p.at + p.ch[0].length));
  const out = Array.from({ length: nch }, () => new Float32Array(len));
  for (const p of parts) for (let c = 0; c < nch; c++) {
    const src = p.ch[Math.min(c, p.ch.length - 1)];
    for (let i = 0; i < src.length; i++) out[c][p.at + i] += src[i] * p.gain;
  }
  return out;
}

// 앞 무음 자르기 → 길이 제한 → 끝 페이드. 루프는 건드리지 않는다
function shape(ch, e) {
  if (e.loop) return ch;
  let start = 0;
  if (e.trimStart !== false) {
    const pk = Math.max(...ch.map(peakOf)), thr = pk * 0.03;
    while (start < ch[0].length - 1 && ch.every(c => Math.abs(c[start]) < thr)) start++;
    start = Math.max(0, start - Math.round(0.002 * RATE));
  }
  let end = ch[0].length;
  if (e.trim) end = Math.min(end, start + Math.round(e.trim * RATE));
  // 꼬리의 무음(-60dB 아래)은 잘라낸다
  const pk = Math.max(...ch.map(peakOf)), floor = pk * 0.001;
  while (end > start + RATE * 0.05 && ch.every(c => Math.abs(c[end - 1]) < floor)) end--;
  const fade = Math.round((e.fadeOut ?? 0.03) * RATE), fin = Math.round((e.fadeIn ?? 0.001) * RATE);
  return ch.map(c => {
    const y = c.slice(start, end);
    for (let i = 0; i < fin && i < y.length; i++) y[i] *= i / fin;
    for (let i = 0; i < fade && i < y.length; i++) y[y.length - 1 - i] *= Math.pow(i / fade, 1.5);
    return y;
  });
}

// 목표 active RMS 로 + 소프트 리미터 (피크 −1 dBFS)
// 리미터가 깎는 양은 maxLimitDb 까지만 — 그 이상 키워야 하면 목표보다 작게 두고 shortDb 로 알린다
// (녹음 기반 소리는 옛 합성보다 피크/RMS 비가 커서, 같은 RMS 로 억지로 올리면 어택이 뭉개진다)
function level(ch, targetRms, maxLimitDb = 4) {
  const mono = ch.length === 1 ? ch[0] : ch[0].map((v, i) => (v + ch[1][i]) * 0.5);
  const rms = activeRms(mono, RATE);
  if (!rms) return { ch, gainDb: 0, shortDb: 0 };
  const ceil = db(-1), knee = db(-4);
  const peak = Math.max(...ch.map(peakOf));
  const gain = Math.min(targetRms / rms, ceil * db(maxLimitDb) / peak);
  const out = ch.map(c => c.map(v => {
    const s = v * gain, m = Math.abs(s);
    return m <= knee ? s : Math.sign(s) * (knee + (ceil - knee) * Math.tanh((m - knee) / (ceil - knee)));
  }));
  return { ch: out, gainDb: 20 * Math.log10(gain), shortDb: 20 * Math.log10(targetRms / rms / gain) };
}

function variantPath(name, v, n) {
  return join(OUT, n === 1 ? `${name}.wav` : `${name}_${v + 1}.wav`);
}

function oldRms(name, v) {
  const files = [join(OLD, `${name}.wav`), join(OLD, `${name}_${v + 1}.wav`), join(OLD, `${name}_1.wav`)];
  const f = files.find(existsSync);
  if (!f) return null;
  return activeRms(readWav(f), RATE);
}

const manifest = existsSync(join(OUT, 'manifest.json')) ? JSON.parse(readFileSync(join(OUT, 'manifest.json'), 'utf8')) : { sounds: {} };
let written = 0, count = 0;
for (const [name, e] of Object.entries(map.sounds)) {
  if (only.length && !only.some(p => name.startsWith(p))) continue;
  if (e.disabled) continue;
  const n = e.variants || 1, files = [];
  const rendered = [];
  for (let v = 0; v < n; v++) {
    const layers = e.pool ? e.pool[v % e.pool.length] : e.layers;
    const seed = seedOf(name + '#' + v);
    const varied = (Array.isArray(layers) ? layers : [layers]).map(L => {
      const m = { ...(L.macros || {}) };
      if (e.pitchSpread) m.pitchShift = (m.pitchShift || 0) + ((seedOf(name + v + 'p') % 1000) / 999 - 0.5) * e.pitchSpread;
      return { ...L, macros: m };
    });
    let ch = shape(await renderLayers(varied, seed, !!e.stereo), e);
    ch = applyRoom(ch, e.room);
    ch = ch.map(c => applyEq(c, e.eq));
    // 음량: rmsDb 지정 → 그 값, 아니면 옛 합성과 같게 (+ matchDb 만큼 더), 옛 파일이 없으면 −18 dBFS
    const ref = (e.rmsDb !== undefined ? db(e.rmsDb) : (oldRms(name, v) ?? db(-18))) * db(e.matchDb || 0);
    const mono = ch.length === 1 ? ch[0] : ch[0].map((x, i) => (x + ch[1][i]) * 0.5);
    const gainMax = db(-1) * db(e.maxLimitDb ?? 4) / Math.max(...ch.map(peakOf));
    const short = Math.max(0, 20 * Math.log10(ref / activeRms(mono, RATE) / gainMax));
    rendered.push({ v, ch, ref, varied, seed, short });
  }
  // 한 소리의 변형끼리 음량을 고르게: 가장 크게 모자란 변형만큼 모두 낮춘다 (uniform: false 면 변형마다)
  const worst = e.uniform === false ? 0 : Math.max(...rendered.map(r => r.short));
  for (const r of rendered) {
    const lv = level(r.ch, r.ref * db(-worst), (e.maxLimitDb ?? 4) + 0.01);
    const ch = lv.ch;
    const path = variantPath(name, r.v, n);
    const mono = ch.length === 1 ? ch[0] : ch[0];
    const info = {
      file: path.slice(OUT.length + 1).replace(/\\/g, '/'), seed: r.seed, durationSec: +(ch[0].length / RATE).toFixed(3),
      activeRmsDb: +(20 * Math.log10(activeRms(mono, RATE) || 1e-9)).toFixed(2), peakDb: +(20 * Math.log10(peakOf(mono) || 1e-9)).toFixed(2),
      gainDb: +lv.gainDb.toFixed(2), shortDb: +(lv.shortDb + worst).toFixed(2), layers: r.varied.map(L => L.id),
    };
    if (!dry && writeWav(path, ch)) written++;
    files.push(info);
    count++;
  }
  // 변형 수가 줄었으면 남은 옛 파일 지우기
  if (!dry) {
    const dir = dirname(variantPath(name, 0, n)), base = name.split('/').pop();
    const keep = new Set(files.map(f => f.file.split('/').pop()));
    const re = new RegExp('^' + base + String.raw`(_\d+)?\.wav$`);
    for (const f of readdirSync(dir)) if (re.test(f) && !keep.has(f)) unlinkSync(join(dir, f));
  }
  const credits = [];
  for (const id of new Set(files.flatMap(f => f.layers))) {
    const s = byId.get(id);
    for (const c of [s.recording, ...(s.additionalRecordings || [])].filter(Boolean)) credits.push({ recipe: id, title: c.title, author: c.author, url: c.url, license: c.license });
  }
  manifest.sounds[name] = { note: e.note || '', files, credits };
  console.log(`${name.padEnd(30)} ${files.map(f => `${f.durationSec}s ${f.activeRmsDb}dB${f.shortDb > 0.3 ? ` (-${f.shortDb})` : ''}`).join(' | ')}`);
}
for (const k of Object.keys(manifest.sounds)) if (!map.sounds[k] || map.sounds[k].disabled) delete manifest.sounds[k];
manifest.generator = 'Tools/Audio/lumina/render.mjs';
manifest.source = 'Lumina SFX (LuminaBench/lumina-sfx) — Lumina Open Game Audio License 1.0, 게임 안에서만 사용(사운드 팩으로 재배포 금지)';
if (!dry) writeFileSync(join(OUT, 'manifest.json'), JSON.stringify(manifest, null, 1) + '\n');
// AudioFactory 가 읽는 음량 보정표: 이름 TAB shortDb (변형 중 가장 큰 값)
if (!dry) writeFileSync(join(OUT, 'levels.tsv'), Object.entries(manifest.sounds)
  .map(([k, v]) => k + '\t' + Math.max(0, ...v.files.map(f => f.shortDb || 0)).toFixed(2)).join('\n') + '\n');
console.log(`\n${count} files, ${written} rewritten → ${OUT}`);
