// One-off: converts the stage bakes' sky / env cubes from RGBA half (8 bytes a texel) to Radiance RGBE (4 bytes), the
// format Tools/bake/pages/stage.js now writes and World/StageEnvironment.cs decodes (half the APK space; alpha was 1).
// Files already in RGBE (half the size) are left alone. usage: node Tools/bake/cubes-rgbe.mjs
import fs from 'node:fs';
import path from 'node:path';

const ROOT = path.resolve(import.meta.dirname, '..', '..');
const STAGES = path.join(ROOT, 'Assets', '_Game', 'Resources', 'Stages');
const fromHalf = (h) => { const s = h & 0x8000 ? -1 : 1, e = (h >> 10) & 0x1f, m = h & 0x3ff; return e === 0 ? s * m * 2 ** -24 : e === 31 ? (m ? NaN : s * Infinity) : s * (1 + m / 1024) * 2 ** (e - 15); };
function toRGBE(src) {
  const n = src.length / 4, o = new Uint8Array(n * 4);
  for (let i = 0; i < n; i++) {
    const r = Math.max(0, fromHalf(src[i * 4])), g = Math.max(0, fromHalf(src[i * 4 + 1])), b = Math.max(0, fromHalf(src[i * 4 + 2]));
    const v = Math.max(r, g, b);
    if (!(v > 1e-32) || !Number.isFinite(v)) continue;
    const e = Math.ceil(Math.log2(v) + 1e-12), k = 256 / 2 ** e;
    o[i * 4] = Math.min(255, Math.floor(r * k)); o[i * 4 + 1] = Math.min(255, Math.floor(g * k)); o[i * 4 + 2] = Math.min(255, Math.floor(b * k)); o[i * 4 + 3] = e + 128;
  }
  return o;
}
let n = 0, saved = 0, maxErr = 0;
for (const id of fs.readdirSync(STAGES)) {
  const dir = path.join(STAGES, id);
  if (!fs.statSync(dir).isDirectory()) continue;
  for (const t of ['day', 'dusk']) {
    const j = path.join(dir, `${t}.json`);
    if (!fs.existsSync(j)) continue;
    const size = JSON.parse(fs.readFileSync(j, 'utf8')).sky.size;
    for (const kind of ['sky', 'env']) {
      const f = path.join(dir, `${t}.${kind}.bytes`);
      if (!fs.existsSync(f)) continue;
      const b = fs.readFileSync(f);
      if (b.length === size * size * 4 * 6) continue;   // already RGBE
      if (b.length !== size * size * 4 * 6 * 2) { console.warn('skip (size?)', f); continue; }
      const h = new Uint16Array(b.buffer, b.byteOffset, b.length / 2), o = toRGBE(h);
      // round-trip check (relative error of the brightest channel)
      for (let i = 0; i < h.length / 4; i += 97) {
        const e = o[i * 4 + 3]; if (!e) continue;
        const v = Math.max(fromHalf(h[i * 4]), fromHalf(h[i * 4 + 1]), fromHalf(h[i * 4 + 2]));
        const d = (Math.max(o[i * 4], o[i * 4 + 1], o[i * 4 + 2]) + 0.5) * 2 ** (e - 136);
        if (v > 1e-3) maxErr = Math.max(maxErr, Math.abs(d - v) / v);
      }
      fs.writeFileSync(f, o); n++; saved += b.length - o.length;
    }
  }
}
console.log(`${n} cubes → RGBE, ${(saved / 1048576).toFixed(1)} MB saved, max relative error ${(maxErr * 100).toFixed(2)} %`);
