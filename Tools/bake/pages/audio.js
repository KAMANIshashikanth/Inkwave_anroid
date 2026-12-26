// Audio bake (Task 11): renders every SFX of src/audio/audio.js and every song of src/audio/music.js through
// OfflineAudioContext — the same engine code the web game plays live — and saves 16-bit PCM WAVs plus a manifest.
//
//   node Tools/bake/browser.mjs audio [only=name,name] [sfx=0] [music=0] [skip=1]   (partial runs merge into audio.json)
//
// Output (Assets/_Game/Resources/Audio/, loaded at runtime by Audio/AudioSystem.cs + Audio/MusicPlayer.cs):
//   Sfx/<name>_v<k>.wav   one-shot variants (k = 0..2: each a different seed, so repeats don't sound identical; the
//                         engine's pitch jitter is zeroed for the bake — the runtime applies it)
//   Sfx/<name>_loop.wav   loops: steady state, 6 s, the seam crossfaded (equal power) so it repeats without a click
//   Music/<id>_intro.wav  the bars before the song's loop point (a song that loops from bar 0: its first pass)
//   Music/<id>_loop.wav   the loop section's SECOND pass, so its head carries the reverb / delay tails of its own end
//   audio.json            name → clips, loop clip, def fields (gain, max, jitter, minGap, ref, oneShot), level
// SFX are mono at the voice level 1 (the def's gain is applied at runtime as in audio.js), with the plaza reverb send
// baked in; music is stereo through the music bus chain (compressor, delay, reverb) and the master dynamics.
import { save, done, fail } from './save.js';

const SR = 44100;
const OUT = 'Assets/_Game/Resources/Audio';
const q = new URLSearchParams(location.search);
const ONLY = q.get('only') ? new Set(q.get('only').split(',')) : null;
const DO_SFX = q.get('sfx') !== '0', DO_MUSIC = q.get('music') !== '0';
const SEEDS = [1234, 5678, 9012];
const LOOP_LEN = 6, LOOP_LEAD = 1.0, LOOP_XF = 0.3;
const SHOT_SECS = 8;
const SILENT = Math.pow(10, -66 / 20);

function wav(chans, start, len) {
  const ch = chans.length, dv = new DataView(new ArrayBuffer(44 + len * ch * 2));
  const w = (o, s) => { for (let i = 0; i < s.length; i++) dv.setUint8(o + i, s.charCodeAt(i)); };
  w(0, 'RIFF'); dv.setUint32(4, 36 + len * ch * 2, true); w(8, 'WAVE'); w(12, 'fmt '); dv.setUint32(16, 16, true);
  dv.setUint16(20, 1, true); dv.setUint16(22, ch, true); dv.setUint32(24, SR, true); dv.setUint32(28, SR * ch * 2, true);
  dv.setUint16(32, ch * 2, true); dv.setUint16(34, 16, true); w(36, 'data'); dv.setUint32(40, len * ch * 2, true);
  let o = 44;
  for (let i = 0; i < len; i++) for (let c = 0; c < ch; c++) {
    const x = chans[c][start + i] || 0;
    dv.setInt16(o, Math.round(Math.max(-1, Math.min(1, x)) * 32767), true); o += 2;
  }
  return new Uint8Array(dv.buffer);
}
const peakOf = (d, a = 0, b = d.length) => { let p = 0; for (let i = a; i < b; i++) { const v = Math.abs(d[i]); if (v > p) p = v; } return p; };
const bad = (d) => { for (let i = 0; i < d.length; i++) if (!Number.isFinite(d[i])) return true; return false; };

function engine(ctx, A, seed, raw) {
  const eng = new A.AudioEngine({ context: ctx, seed, music: false, raw });
  eng.init();
  eng.setVolumes({ master: 1, music: 1, sfx: 1 });
  eng.master.gain.value = 1; eng.sfxBus.gain.value = 1; eng.musicBus.gain.value = 1;
  return eng;
}

async function renderShot(A, name, seed) {
  const d = A.SFX[name];
  const ctx = new OfflineAudioContext(1, SR * SHOT_SECS, SR);
  const eng = engine(ctx, A, seed, true);
  const jit = d.jitter;
  d.jitter = 0;
  try { eng.play(name, { volume: 1 / (d.gain ?? 0.5), at: 0 }); } finally { d.jitter = jit; }
  const buf = await ctx.startRendering();
  const x = buf.getChannelData(0);
  if (bad(x)) throw new Error(`${name}: NaN samples`);
  let last = -1;
  for (let i = x.length - 1; i >= 0; i--) if (Math.abs(x[i]) > SILENT) { last = i; break; }
  const len = Math.min(x.length, Math.max(64, last + Math.floor(0.05 * SR)));
  const fl = Math.floor(0.01 * SR);
  for (let i = 0; i < fl && len - 1 - i >= 0; i++) x[len - 1 - i] *= i / fl;   // 10 ms fade at the trimmed end
  return { x, len };
}

async function renderLoop(A, name, params = null) {
  const d = A.SFX[name];
  const total = LOOP_LEAD + LOOP_LEN + LOOP_XF;
  const ctx = new OfflineAudioContext(1, Math.ceil(SR * total), SR);
  const eng = engine(ctx, A, 4321, true);
  const h = eng.loop(name, { volume: 1 / (d.gain ?? 0.5), pitch: 1 });
  // a loop with extra controls (zone_hum { mode, tension }): set at the start, settled (time constant 0.22 s) by LOOP_LEAD
  if (params) h.set({ params });
  const buf = await ctx.startRendering();
  const x = buf.getChannelData(0);
  if (bad(x)) throw new Error(`${name}: NaN samples in loop`);
  const a = Math.floor(LOOP_LEAD * SR), n = Math.floor(LOOP_LEN * SR), f = Math.floor(LOOP_XF * SR);
  const out = new Float32Array(n);
  for (let i = 0; i < n; i++) out[i] = x[a + i];
  // the seam: the head fades in over the samples that follow the loop's end, so out[n-1] → out[0] is continuous
  for (let i = 0; i < f; i++) {
    const k = i / f, wIn = Math.sin(k * Math.PI / 2), wOut = Math.cos(k * Math.PI / 2);
    out[i] = x[a + i] * wIn + x[a + n + i] * wOut;
  }
  return { x: out, len: n };
}

// kit weapons / subs register their own sounds into audio.js's SFX table when their module loads
const KIT_SFX_MODULES = ['blade-fx', 'boomerang', 'bow-sfx', 'brolly', 'mitts-assets', 'shaker', 'torpedo', 'tracer', 'waddle'];

async function bakeSfx(A, manifest) {
  for (const m of KIT_SFX_MODULES) {
    // (some register lazily: blade-fx.js exports installBladeSounds(), called by the kit on first use)
    try { const mod = await import(`/reference/inkwave/src/game/kits/${m}.js`); for (const [k, fn] of Object.entries(mod)) if (/^install\w*Sounds$/.test(k) && typeof fn === 'function') fn(); } catch (e) { console.error(`kit module ${m}: ${e && e.message || e}`); throw e; }
  }
  // hud.js registers its "Can't use" bonk when it loads (it imports the boss modules, so its definition is copied here)
  if (!A.SFX.sub_cantuse) A.SFX.sub_cantuse = {
    gain: 0.24, max: 1, jitter: 0, reverb: 0.03, minGap: 0.18,
    build(v, p) {
      const lp = v.filter('lowpass', 1600, 0.8, v.out);
      v.tone({ t: 0, f: 622 * p, f1: 587 * p, sw: 0.05, a: 0.003, d: 0.07, peak: 0.45, to: lp });
      v.tone({ t: 0.08, f: 466 * p, f1: 415 * p, sw: 0.09, a: 0.003, d: 0.13, peak: 0.55, to: lp });
      v.tone({ t: 0.08, type: 'triangle', f: 233 * p, a: 0.002, d: 0.09, peak: 0.16, to: lp });
    },
  };
  const all = [...new Set([...A.SFX_NAMES, ...Object.keys(A.SFX)])];
  const names = all.filter((n) => A.SFX[n] && (!ONLY || ONLY.has(n)));
  console.log(`sfx names: ${A.SFX_NAMES.length} listed + ${all.length - A.SFX_NAMES.length} from kits (baking ${names.length})`);
  let clips = 0, fails = 0;
  for (const name of names) {
    const d = A.SFX[name];
    try {
      const rec = {
        name, clips: [], loopClip: '', gain: d.gain ?? 0.5, max: d.max ?? 6, jitter: d.jitter ?? 0.06, minGap: d.minGap ?? 0.018,
        ref: d.ref || 3, reverb: d.reverb ?? 0.08, oneShot: d.oneShot ?? 1.2, level: 1, dur: 0, hasBuild: !!d.build, hasLoop: !!d.loop,
      };
      const takes = [];
      if (d.build) {
        const first = await renderShot(A, name, SEEDS[0]);
        takes.push(first);
        // short sounds get two more seeds (random detune / noise / bloops differ per play in the web build)
        if (first.len / SR <= 2) for (const s of SEEDS.slice(1)) takes.push(await renderShot(A, name, s));
      }
      let loopTake = null;
      if (d.loop) loopTake = await renderLoop(A, name);
      let peak = 0;
      for (const t of takes) peak = Math.max(peak, peakOf(t.x, 0, t.len));
      if (loopTake) peak = Math.max(peak, peakOf(loopTake.x));
      if (peak < 1e-4) throw new Error(`${name}: silent render`);
      const k = peak > 0.97 ? 0.97 / peak : 1;   // keep 16-bit headroom; the runtime multiplies level back in
      rec.level = 1 / k;
      for (let i = 0; i < takes.length; i++) {
        const t = takes[i];
        if (k !== 1) for (let j = 0; j < t.len; j++) t.x[j] *= k;
        const clip = `${name}_v${i}`;
        await save(`${OUT}/Sfx/${clip}.wav`, wav([t.x], 0, t.len));
        rec.clips.push(clip); clips++;
        rec.dur = Math.max(rec.dur, +(t.len / SR).toFixed(3));
      }
      if (loopTake) {
        if (k !== 1) for (let j = 0; j < loopTake.len; j++) loopTake.x[j] *= k;
        rec.loopClip = `${name}_loop`;
        await save(`${OUT}/Sfx/${rec.loopClip}.wav`, wav([loopTake.x], 0, loopTake.len));
        clips++;
      }
      manifest.sfx.push(rec);
      // zone_hum's live controls (mode: neutral / ours / theirs, tension 0..1) as baked loops the runtime crossfades
      // (Fx/ZoneMarks.cs ZoneSounds): zone_hum_<mode>_<0|1>, levelled with the base loop
      if (name === 'zone_hum') for (const mode of ['neutral', 'ours', 'theirs']) for (const ten of [0, 1]) {
        const vt = await renderLoop(A, name, { mode, tension: ten });
        if (k !== 1) for (let j = 0; j < vt.len; j++) vt.x[j] *= k;
        const pk = peakOf(vt.x), k2 = pk > 0.97 ? 0.97 / pk : 1;
        if (k2 !== 1) for (let j = 0; j < vt.len; j++) vt.x[j] *= k2;
        const vn = `zone_hum_${mode}_${ten}`;
        await save(`${OUT}/Sfx/${vn}_loop.wav`, wav([vt.x], 0, vt.len));
        manifest.sfx.push({ ...rec, name: vn, clips: [], loopClip: `${vn}_loop`, level: rec.level / k2, hasBuild: false });
        clips++;
      }
    } catch (e) {
      fails++;
      console.error(`FAIL ${name}: ${e && e.message || e}`);
    }
  }
  console.log(`sfx: ${manifest.sfx.length}/${names.length} names baked, ${clips} clips, ${fails} failures`);
  return fails;
}

async function bakeMusic(A, M, manifest) {
  const ids = Object.keys(M.SONGS).filter((id) => !/^boss/.test(id) && (!ONLY || ONLY.has(id)));
  console.log(`songs: ${Object.keys(M.SONGS).join(', ')} → baking ${ids.join(', ')}`);
  let fails = 0;
  // songs render in parallel (each OfflineAudioContext renders on its own thread; one song alone runs ~4x slower than
  // real time here). skip=1 keeps songs whose WAVs are already on disk and only rebuilds their manifest entries.
  const SKIP = q.get('skip') === '1';
  await Promise.all(ids.map(async (id) => {
    try {
      const s = M.getSong(id);
      const bd = (60 / s.bpm) * 4, N = s.bars.length, LF = s.loopFrom;
      const rec = { id, name: s.name || id, bpm: s.bpm, bars: N, loopFrom: LF, barDur: bd, intro: `${id}_intro`, loop: `${id}_loop` };
      if (SKIP) {
        const have = await Promise.all([rec.intro, rec.loop].map((c) => fetch(`/${OUT}/Music/${c}.wav`, { method: 'HEAD', cache: 'no-store' }).then((r) => r.ok, () => false)));
        if (have[0] && have[1]) { console.log(`song ${id}: on disk, kept`); manifest.music.push(rec); return; }
      }
      const t0 = 0.06;   // MusicEngine.play: the first bar lands 60 ms after "now"
      const secs = t0 + (2 * N - LF) * bd + 1.0;
      const ctx = new OfflineAudioContext(2, Math.ceil(SR * secs), SR);
      const eng = engine(ctx, A, 99, false);
      const m = new M.MusicEngine();
      m._init(ctx, eng.musicBus, { offline: true });
      for (let i = 0, t = 0; t <= secs; i++, t = i * 0.05) { if (i === 0) m.play(id, { fade: 0, seed: 7 }); m.advance(t); }
      const buf = await ctx.startRendering();
      const L = buf.getChannelData(0), R = buf.getChannelData(1);
      if (bad(L) || bad(R)) throw new Error(`${id}: NaN samples`);
      const at = (bars) => Math.round((t0 + bars * bd) * SR);
      const introEnd = LF > 0 ? LF : N;   // a song that loops from bar 0 opens with its first (tail-free) pass
      const iA = Math.round(t0 * SR), iB = at(introEnd);
      await save(`${OUT}/Music/${rec.intro}.wav`, wav([L, R], iA, iB - iA));
      const lA = at(N), lB = at(2 * N - LF);
      await save(`${OUT}/Music/${rec.loop}.wav`, wav([L, R], lA, lB - lA));
      const pk = Math.max(peakOf(L, iA, lB), peakOf(R, iA, lB));
      console.log(`song ${id}: ${s.bpm} bpm, ${N} bars (loop from ${LF}), intro ${((iB - iA) / SR).toFixed(1)} s, loop ${((lB - lA) / SR).toFixed(1)} s, peak ${(20 * Math.log10(pk || 1e-9)).toFixed(1)} dBFS`);
      if (pk < 1e-3) throw new Error(`${id}: silent`);
      manifest.music.push(rec);
    } catch (e) {
      fails++;
      console.error(`FAIL song ${id}: ${e && e.message || e}`);
    }
  }));
  manifest.music.sort((x, y) => ids.indexOf(x.id) - ids.indexOf(y.id));
  return fails;
}

try {
  const A = await import('/reference/inkwave/src/audio/audio.js');
  const M = await import('/reference/inkwave/src/audio/music.js');
  const manifest = { sampleRate: SR, sfx: [], music: [] };
  let fails = 0;
  if (DO_SFX) fails += await bakeSfx(A, manifest);
  if (DO_MUSIC) fails += await bakeMusic(A, M, manifest);
  if (!ONLY && DO_SFX && DO_MUSIC) await save(`${OUT}/audio.json`, JSON.stringify(manifest, null, 1));
  else {
    // a partial bake updates its own entries in the existing manifest and keeps the rest
    let old = { sampleRate: SR, sfx: [], music: [] };
    try { const r = await fetch(`/${OUT}/audio.json`, { cache: 'no-store' }); if (r.ok) old = await r.json(); } catch { /* none yet */ }
    const merge = (a, b, key) => { const m = new Map(a.map((x) => [x[key], x])); for (const x of b) m.set(x[key], x); return [...m.values()]; };
    old.sfx = merge(old.sfx || [], manifest.sfx, 'name');
    old.music = merge(old.music || [], manifest.music, 'id');
    await save(`${OUT}/audio.json`, JSON.stringify(old, null, 1));
    console.log(`partial bake merged into audio.json: ${old.sfx.length} sfx, ${old.music.length} songs`);
  }
  console.log(`audio bake: ${manifest.sfx.length} sfx, ${manifest.music.length} songs, ${fails} failures`);
  if (fails) fail(new Error(`${fails} failures`)); else done();
} catch (e) { fail(e); }
