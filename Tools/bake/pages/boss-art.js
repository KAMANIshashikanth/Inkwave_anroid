// Boss art bake: boss-art.js's HULLBREAKER stickers and move glyphs, plus the splats the boss HUD hangs behind its
// badge / title card / banners / endings, rasterised in Chrome for uGUI.
//
//   node Tools/bake/browser.mjs boss-art
//
// Output (Assets/_Game/Resources/UI/Icons/, loaded by UI/UiIcons.cs / UI/Hud.Boss.cs / the menus):
//   boss_emblem.png, boss_emblem_cracked.png, boss_silhouette.png    the art with its inks (--boss, --weak) black
//   <id>_a.png / <id>_b.png                white masks: where the boss ink (a: team 1) / the weak glow (b: the squad's
//                                          ink, team 0) shows — uGUI tints them over the base (UiIcons.art)
//   move_<id>.png                          MOVE_ICONS (currentColor white, the dark outline kept): slam … open
//   glyph_boss.png                         BOSS_GLYPH, white
//   bsplat_<seed>.png                      ui-util.js splatSVG({ seed, r, arms, drops }) for the boss HUD, white
import { savePng, done, fail } from './save.js';

const OUT = 'Assets/_Game/Resources/UI/Icons';
const u8 = (d) => new Uint8Array(d.buffer, d.byteOffset, d.byteLength);
function loadImg(src) {
  return new Promise((res, rej) => { const im = new Image(); im.onload = () => res(im); im.onerror = () => rej(new Error('image load failed: ' + src.slice(0, 120))); im.src = src; });
}
// an art string → a standalone SVG w × h px with the boss inks given as the CSS variables the art reads
function standalone(svg, w, h, boss, weak, color = '#ffffff') {
  const el = new DOMParser().parseFromString(svg, 'text/html').body.querySelector('svg');
  el.removeAttribute('class');
  el.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
  el.setAttribute('width', w); el.setAttribute('height', h);
  el.setAttribute('style', `color:${color};overflow:visible;--boss:${boss};--weak:${weak};--self:${weak};--enemy:${boss}`);
  return new XMLSerializer().serializeToString(el);
}
async function raster(svg, w, h, boss, weak, color) {
  const im = await loadImg('data:image/svg+xml;charset=utf-8,' + encodeURIComponent(standalone(svg, w, h, boss, weak, color)));
  const c = new OffscreenCanvas(w, h), g = c.getContext('2d');
  g.drawImage(im, 0, 0, w, h);
  return g.getImageData(0, 0, w, h).data;
}
const lum = (d, i) => (d[i] * 0.299 + d[i + 1] * 0.587 + d[i + 2] * 0.114) * d[i + 3] / 255;
function mask(on, off) {
  const m = new Uint8ClampedArray(on.length);
  let any = 0;
  for (let i = 0; i < on.length; i += 4) {
    const k = Math.max(0, Math.min(255, Math.round(lum(on, i) - lum(off, i))));
    m[i] = m[i + 1] = m[i + 2] = 255; m[i + 3] = k;
    if (k > 8) any++;
  }
  return any ? m : null;
}
async function threeLayer(id, svg, w, h) {
  const base = await raster(svg, w, h, '#000000', '#000000');
  const a = mask(await raster(svg, w, h, '#ffffff', '#000000'), base);
  const b = mask(await raster(svg, w, h, '#000000', '#ffffff'), base);
  await savePng(`${OUT}/${id}.png`, w, h, u8(base));
  if (a) await savePng(`${OUT}/${id}_a.png`, w, h, u8(a));
  if (b) await savePng(`${OUT}/${id}_b.png`, w, h, u8(b));
  return [!!a, !!b];
}
async function white(id, svg, w, h) {
  await savePng(`${OUT}/${id}.png`, w, h, u8(await raster(svg, w, h, '#ffffff', '#ffffff', '#ffffff')));
}

try {
  const B = await import('/reference/inkwave/src/ui/boss-art.js');
  const U = await import('/reference/inkwave/src/ui/ui-util.js');
  const out = [];
  out.push('emblem ' + await threeLayer('boss_emblem', B.bossEmblem(), 256, 256));
  out.push('cracked ' + await threeLayer('boss_emblem_cracked', B.bossEmblem({ cracked: true }), 256, 256));
  out.push('silhouette ' + await threeLayer('boss_silhouette', B.bossSilhouette(), 720, 480));
  for (const [id, svg] of Object.entries(B.MOVE_ICONS)) await white(`move_${id}`, svg, 128, 128);
  await white('glyph_boss', B.BOSS_GLYPH, 128, 128);
  // hud-boss.js splats: badge (44 · 60 · 9 · 3), title card (71 · 58 · 10 · 6 / 23 · 56 · 9 · 5), phase banners
  // (30 + phase × 7 · 58 · 10 · 6), endings (12 / 8 · 60 · 10 · 6 behind, 5 / 19 · 60 · 11 · 8 in front)
  const SPL = [[44, 60, 9, 3], [71, 58, 10, 6], [23, 56, 9, 5], [44, 58, 10, 6], [51, 58, 10, 6], [12, 60, 10, 6], [8, 60, 10, 6], [5, 60, 11, 8], [19, 60, 11, 8]];
  const seen = new Set();
  for (const [seed, r, arms, drops] of SPL) {
    const id = `bsplat_${seed}_${r}_${arms}_${drops}`;
    if (seen.has(id)) continue; seen.add(id);
    await white(id, U.splatSVG({ seed, fill: '#ffffff', r, arms, drops }), 256, 256);
  }
  console.log('boss art: ' + out.join(', ') + ', splats ' + seen.size);
  done();
} catch (e) { fail(e); }
