// WOFF2 → TrueType decoder (Task 12 fonts): Unity cannot import the repo's .woff2 web fonts, and no converter can be
// downloaded here, so this decodes them with Node's built-in Brotli. Implements the W3C WOFF2 spec for TrueType flavoured
// fonts: the table directory, the Brotli stream, the glyf / loca transform (version 0) and the hmtx transform
// (version 1), then rebuilds an sfnt with fresh table checksums and head.checkSumAdjustment.
//
//   node Tools/bake/woff2.mjs <in.woff2> <out.ttf>
//   node Tools/bake/woff2.mjs fonts        both INKWAVE fonts → Assets/_Game/Resources/UI/Fonts/*.ttf
import fs from 'node:fs';
import path from 'node:path';
import zlib from 'node:zlib';

const KNOWN = ['cmap', 'head', 'hhea', 'hmtx', 'maxp', 'name', 'OS/2', 'post', 'cvt ', 'fpgm', 'glyf', 'loca', 'prep', 'CFF ', 'VORG', 'EBDT',
  'EBLC', 'gasp', 'hdmx', 'kern', 'LTSH', 'PCLT', 'VDMX', 'vhea', 'vmtx', 'BASE', 'GDEF', 'GPOS', 'GSUB', 'EBSC', 'JSTF', 'MATH', 'CBDT',
  'CBLC', 'COLR', 'CPAL', 'SVG ', 'sbix', 'acnt', 'avar', 'bdat', 'bloc', 'bsln', 'cvar', 'fdsc', 'feat', 'fmtx', 'fvar', 'gvar', 'hsty',
  'just', 'lcar', 'mort', 'morx', 'opbd', 'prop', 'trak', 'Zapf', 'Silf', 'Glat', 'Gloc', 'Feat', 'Sill'];

class Reader {
  constructor(buf, pos = 0) { this.b = buf; this.p = pos; }
  u8() { return this.b[this.p++]; }
  u16() { const v = this.b.readUInt16BE(this.p); this.p += 2; return v; }
  i16() { const v = this.b.readInt16BE(this.p); this.p += 2; return v; }
  u32() { const v = this.b.readUInt32BE(this.p); this.p += 4; return v; }
  base128() {
    let v = 0;
    for (let i = 0; i < 5; i++) {
      const c = this.u8();
      if (i === 0 && c === 0x80) throw new Error('UIntBase128 leading zero');
      if (v & 0xfe000000) throw new Error('UIntBase128 overflow');
      v = (v * 128) + (c & 0x7f);
      if (!(c & 0x80)) return v;
    }
    throw new Error('UIntBase128 too long');
  }
  u255() {
    const c = this.u8();
    if (c === 253) return this.u16();
    if (c === 255) return this.u8() + 253;
    if (c === 254) return this.u8() + 506;
    return c;
  }
  bytes(n) { const s = this.b.subarray(this.p, this.p + n); this.p += n; return s; }
}

const withSign = (flag, base) => ((flag & 1) ? base : -base);
function triplet(flag, r) {
  let dx, dy;
  if (flag < 10) { dx = 0; dy = withSign(flag, ((flag & 14) << 7) + r.u8()); }
  else if (flag < 20) { dx = withSign(flag, (((flag - 10) & 14) << 7) + r.u8()); dy = 0; }
  else if (flag < 84) { const b0 = flag - 20, b1 = r.u8(); dx = withSign(flag, 1 + (b0 & 0x30) + (b1 >> 4)); dy = withSign(flag >> 1, 1 + ((b0 & 0x0c) << 2) + (b1 & 0x0f)); }
  else if (flag < 120) { const b0 = flag - 84; dx = withSign(flag, 1 + (Math.floor(b0 / 12) << 8) + r.u8()); dy = withSign(flag >> 1, 1 + (((b0 % 12) >> 2) << 8) + r.u8()); }
  else if (flag < 124) { const b1 = r.u8(), b2 = r.u8(), b3 = r.u8(); dx = withSign(flag, (b1 << 4) + (b2 >> 4)); dy = withSign(flag >> 1, ((b2 & 0x0f) << 8) + b3); }
  else { const b1 = r.u8(), b2 = r.u8(), b3 = r.u8(), b4 = r.u8(); dx = withSign(flag, (b1 << 8) + b2); dy = withSign(flag >> 1, (b3 << 8) + b4); }
  return [dx, dy];
}

// glyf/loca transform version 0 → { glyf, loca, xMins }
function untransformGlyf(data) {
  const r = new Reader(data);
  r.u16();   // reserved
  const optionFlags = r.u16(), numGlyphs = r.u16(), indexFormat = r.u16();
  const sizes = []; for (let i = 0; i < 7; i++) sizes.push(r.u32());
  let off = r.p;
  const streams = sizes.map((s) => { const st = new Reader(data, off); off += s; return st; });
  const [nContourS, nPointsS, flagS, glyphS, compositeS, bboxS, instrS] = streams;
  const overlap = (optionFlags & 1) ? data.subarray(off, off + ((numGlyphs + 7) >> 3)) : null;
  const bboxBitmapLen = 4 * ((numGlyphs + 31) >> 5);
  const bboxBitmap = bboxS.bytes(bboxBitmapLen);
  const hasBbox = (i) => (bboxBitmap[i >> 3] & (0x80 >> (i & 7))) !== 0;
  const out = []; const loca = [0]; const xMins = new Int16Array(numGlyphs);
  let total = 0;
  for (let g = 0; g < numGlyphs; g++) {
    const nc = nContourS.i16();
    let glyph = null;
    if (nc === 0) {
      if (hasBbox(g)) throw new Error(`glyph ${g}: empty glyph with bbox`);
    } else if (nc > 0) {
      const ends = []; let n = 0;
      for (let c = 0; c < nc; c++) { n += nPointsS.u255(); ends.push(n - 1); }
      const xs = new Int32Array(n), ys = new Int32Array(n), on = new Uint8Array(n);
      let x = 0, y = 0;
      for (let i = 0; i < n; i++) {
        const f = flagS.u8();
        on[i] = (f & 0x80) ? 0 : 1;
        const [dx, dy] = triplet(f & 0x7f, glyphS);
        x += dx; y += dy; xs[i] = x; ys[i] = y;
      }
      const iLen = glyphS.u255();
      const instr = instrS.bytes(iLen);
      let xMin, yMin, xMax, yMax;
      if (hasBbox(g)) { xMin = bboxS.i16(); yMin = bboxS.i16(); xMax = bboxS.i16(); yMax = bboxS.i16(); }
      else {
        xMin = yMin = 32767; xMax = yMax = -32768;
        for (let i = 0; i < n; i++) { xMin = Math.min(xMin, xs[i]); xMax = Math.max(xMax, xs[i]); yMin = Math.min(yMin, ys[i]); yMax = Math.max(yMax, ys[i]); }
      }
      xMins[g] = xMin;
      // encode a simple glyph (no flag repeats)
      const flags = [], xb = [], yb = [];
      let px = 0, py = 0;
      for (let i = 0; i < n; i++) {
        let f = on[i] ? 1 : 0;
        if (i === 0 && overlap && (overlap[g >> 3] & (0x80 >> (g & 7)))) f |= 0x40;
        const dx = xs[i] - px, dy = ys[i] - py; px = xs[i]; py = ys[i];
        if (dx === 0) f |= 0x10;
        else if (Math.abs(dx) < 256) { f |= 0x02; if (dx > 0) f |= 0x10; xb.push(Math.abs(dx)); }
        else xb.push((dx >> 8) & 0xff, dx & 0xff);
        if (dy === 0) f |= 0x20;
        else if (Math.abs(dy) < 256) { f |= 0x04; if (dy > 0) f |= 0x20; yb.push(Math.abs(dy)); }
        else yb.push((dy >> 8) & 0xff, dy & 0xff);
        flags.push(f);
      }
      const head = Buffer.alloc(10 + 2 * nc + 2);
      head.writeInt16BE(nc, 0); head.writeInt16BE(xMin, 2); head.writeInt16BE(yMin, 4); head.writeInt16BE(xMax, 6); head.writeInt16BE(yMax, 8);
      ends.forEach((e, k) => head.writeUInt16BE(e, 10 + 2 * k));
      head.writeUInt16BE(iLen, 10 + 2 * nc);
      glyph = Buffer.concat([head, Buffer.from(instr), Buffer.from(flags), Buffer.from(xb), Buffer.from(yb)]);
    } else if (nc === -1) {
      if (!hasBbox(g)) throw new Error(`glyph ${g}: composite without bbox`);
      const xMin = bboxS.i16(), yMin = bboxS.i16(), xMax = bboxS.i16(), yMax = bboxS.i16();
      xMins[g] = xMin;
      const start = compositeS.p;
      let more = true, haveInstr = false;
      while (more) {
        const f = compositeS.u16(); compositeS.u16();
        compositeS.p += (f & 0x0001) ? 4 : 2;
        if (f & 0x0008) compositeS.p += 2; else if (f & 0x0040) compositeS.p += 4; else if (f & 0x0080) compositeS.p += 8;
        if (f & 0x0100) haveInstr = true;
        more = (f & 0x0020) !== 0;
      }
      const comp = data.subarray(start, compositeS.p);
      const head = Buffer.alloc(10);
      head.writeInt16BE(-1, 0); head.writeInt16BE(xMin, 2); head.writeInt16BE(yMin, 4); head.writeInt16BE(xMax, 6); head.writeInt16BE(yMax, 8);
      const parts = [head, Buffer.from(comp)];
      if (haveInstr) {
        const iLen = glyphS.u255();
        const lb = Buffer.alloc(2); lb.writeUInt16BE(iLen, 0);
        parts.push(lb, Buffer.from(instrS.bytes(iLen)));
      }
      glyph = Buffer.concat(parts);
    } else throw new Error(`glyph ${g}: bad contour count ${nc}`);
    if (glyph) {
      const pad = (4 - (glyph.length & 3)) & 3;
      if (pad) glyph = Buffer.concat([glyph, Buffer.alloc(pad)]);
      out.push(glyph); total += glyph.length;
    }
    loca.push(total);
  }
  const glyf = Buffer.concat(out);
  const locaBuf = Buffer.alloc((numGlyphs + 1) * (indexFormat ? 4 : 2));
  loca.forEach((o, i) => { if (indexFormat) locaBuf.writeUInt32BE(o, i * 4); else locaBuf.writeUInt16BE(o >> 1, i * 2); });
  return { glyf, loca: locaBuf, xMins, numGlyphs, indexFormat };
}

function untransformHmtx(data, numGlyphs, numHMetrics, xMins) {
  const r = new Reader(data);
  const flags = r.u8();
  const adv = []; for (let i = 0; i < numHMetrics; i++) adv.push(r.u16());
  const lsb = [];
  for (let i = 0; i < numHMetrics; i++) lsb.push((flags & 1) ? xMins[i] : r.i16());
  for (let i = numHMetrics; i < numGlyphs; i++) lsb.push((flags & 2) ? xMins[i] : r.i16());
  const out = Buffer.alloc(numHMetrics * 4 + (numGlyphs - numHMetrics) * 2);
  let o = 0;
  for (let i = 0; i < numHMetrics; i++) { out.writeUInt16BE(adv[i], o); out.writeInt16BE(lsb[i], o + 2); o += 4; }
  for (let i = numHMetrics; i < numGlyphs; i++) { out.writeInt16BE(lsb[i], o); o += 2; }
  return out;
}

function checksum(buf) {
  let s = 0;
  const n = buf.length + ((4 - (buf.length & 3)) & 3);
  for (let i = 0; i < n; i += 4) {
    const v = ((buf[i] || 0) << 24 | (buf[i + 1] || 0) << 16 | (buf[i + 2] || 0) << 8 | (buf[i + 3] || 0)) >>> 0;
    s = (s + v) >>> 0;
  }
  return s;
}

export function decodeWoff2(buf) {
  const r = new Reader(buf);
  if (r.u32() !== 0x774f4632) throw new Error('not a WOFF2 file');
  const flavor = r.u32(); r.u32();
  const numTables = r.u16(); r.u16(); r.u32();
  const compSize = r.u32();
  r.p += 2 + 2 + 4 + 4 + 4 + 4 + 4;
  if (flavor === 0x74746366) throw new Error('font collections are not supported');
  const tables = [];
  for (let i = 0; i < numTables; i++) {
    const f = r.u8();
    const tag = (f & 0x3f) === 63 ? String.fromCharCode(...r.bytes(4)) : KNOWN[f & 0x3f];
    const ver = f >> 6;
    const origLength = r.base128();
    const transformed = (tag === 'glyf' || tag === 'loca') ? ver !== 3 : ver !== 0;
    const length = transformed ? r.base128() : origLength;
    tables.push({ tag, ver, origLength, transformed, length });
  }
  const data = zlib.brotliDecompressSync(buf.subarray(r.p, r.p + compSize));
  let off = 0;
  for (const t of tables) { t.data = data.subarray(off, off + t.length); off += t.length; }
  const byTag = Object.fromEntries(tables.map((t) => [t.tag, t]));
  const out = {};
  for (const t of tables) if (!t.transformed) out[t.tag] = Buffer.from(t.data);
  let xMins = null, numGlyphs = byTag.maxp ? Buffer.from(byTag.maxp.data).readUInt16BE(4) : 0;
  if (byTag.glyf && byTag.glyf.transformed) {
    const g = untransformGlyf(Buffer.from(byTag.glyf.data));
    out.glyf = g.glyf; out.loca = g.loca; xMins = g.xMins; numGlyphs = g.numGlyphs;
    if (out.head) out.head.writeInt16BE(g.indexFormat, 50);   // head.indexToLocFormat must match the rebuilt loca
  }
  if (byTag.hmtx && byTag.hmtx.transformed) {
    if (byTag.hmtx.ver !== 1) throw new Error(`hmtx transform ${byTag.hmtx.ver}`);
    if (!xMins) throw new Error('hmtx transform needs the glyf transform');
    const numHMetrics = out.hhea.readUInt16BE(34);
    out.hmtx = untransformHmtx(Buffer.from(byTag.hmtx.data), numGlyphs, numHMetrics, xMins);
  }
  for (const t of tables) if (t.transformed && !out[t.tag]) throw new Error(`unsupported transform on ${t.tag}`);
  // rebuild the sfnt: tables sorted by tag, 4-byte aligned, fresh checksums
  if (out.head) out.head.writeUInt32BE(0, 8);
  const tags = Object.keys(out).sort();
  const n = tags.length;
  let es = 0; while ((1 << (es + 1)) <= n) es++;
  const sr = (1 << es) * 16;
  const hdr = Buffer.alloc(12 + 16 * n);
  hdr.writeUInt32BE(flavor, 0); hdr.writeUInt16BE(n, 4); hdr.writeUInt16BE(sr, 6); hdr.writeUInt16BE(es, 8); hdr.writeUInt16BE(n * 16 - sr, 10);
  const body = []; let pos = hdr.length;
  tags.forEach((tag, i) => {
    const d = out[tag];
    const rec = 12 + 16 * i;
    hdr.write(tag.padEnd(4, ' '), rec, 'latin1');
    hdr.writeUInt32BE(checksum(d), rec + 4); hdr.writeUInt32BE(pos, rec + 8); hdr.writeUInt32BE(d.length, rec + 12);
    const pad = (4 - (d.length & 3)) & 3;
    body.push(d); if (pad) body.push(Buffer.alloc(pad));
    pos += d.length + pad;
  });
  const font = Buffer.concat([hdr, ...body]);
  if (out.head) {
    const headOff = hdr.readUInt32BE(12 + 16 * tags.indexOf('head') + 8);
    font.writeUInt32BE((0xb1b0afba - checksum(font)) >>> 0, headOff + 8);
  }
  return { font, numGlyphs, tags };
}

const ROOT = path.resolve(import.meta.dirname, '..', '..');
if (process.argv[1] && path.resolve(process.argv[1]) === path.resolve(import.meta.filename)) {
  const a = process.argv.slice(2);
  const jobs = a[0] === 'fonts'
    ? [['reference/inkwave/assets/fonts/TitanOne-latin.woff2', 'Assets/_Game/Resources/UI/Fonts/TitanOne-latin.ttf'],
      ['reference/inkwave/assets/fonts/Rubik-latin.woff2', 'Assets/_Game/Resources/UI/Fonts/Rubik-latin.ttf']]
    : [[a[0], a[1]]];
  for (const [src, dst] of jobs) {
    const inP = path.resolve(ROOT, src), outP = path.resolve(ROOT, dst);
    const { font, numGlyphs, tags } = decodeWoff2(fs.readFileSync(inP));
    fs.mkdirSync(path.dirname(outP), { recursive: true });
    fs.writeFileSync(outP, font);
    console.log(`${path.basename(src)} → ${path.relative(ROOT, outP)}: ${numGlyphs} glyphs, ${font.length} bytes, tables ${tags.join(' ')}`);
  }
}
