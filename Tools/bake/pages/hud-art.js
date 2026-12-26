// HUD art bake (Task 13): the art hud.js / diorama.js draw as inline SVG, plus the kit weapons' and kit subs' icons
// (each kit registers WEAPON_ICONS[kind] / SUB_ICONS[kind] when its module loads, so the Task 12 ui-art bake, which only
// imported ui-icons.js, never saw them), rasterised in Chrome to PNG for uGUI sprites.
//
//   node Tools/bake/browser.mjs hud-art
//
// Output (Assets/_Game/Resources/UI/Icons/, loaded by UI/UiIcons.cs):
//   weapon_<kit>.png / _ink.png, sub_<kit>.png / _ink.png   two-tone, as ui-art.js (base with the ink black + ink mask)
//   hud_<name>.png / _ink.png                               two-tone HUD art (currentColor = the ink layer)
//   splat_<name>.png                                        white splat shapes (ui-util.js splatSVG), tinted at runtime
//   hud_blob.png                                            the special orb's blob, white (the liquid shader's mask)
// The HUD-only SVG strings are module-private in hud.js; they are copied here verbatim (hud.js imports the audio and
// the boss modules, which this page does not need).
import { savePng, save, done, fail } from './save.js';

const OUT = 'Assets/_Game/Resources/UI/Icons';
const K = '#15121c';

function loadImg(src) {
  return new Promise((res, rej) => { const im = new Image(); im.onload = () => res(im); im.onerror = () => rej(new Error('image load failed: ' + src.slice(0, 120))); im.src = src; });
}
function standalone(svg, color, size) {
  const el = new DOMParser().parseFromString(svg, 'text/html').body.querySelector('svg');
  el.removeAttribute('class');
  el.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
  el.setAttribute('width', size); el.setAttribute('height', size);
  el.setAttribute('style', `color:${color};overflow:visible`);
  return new XMLSerializer().serializeToString(el);
}
async function raster(svg, color, size) {
  const im = await loadImg('data:image/svg+xml;charset=utf-8,' + encodeURIComponent(standalone(svg, color, size)));
  const c = new OffscreenCanvas(size, size), g = c.getContext('2d');
  g.drawImage(im, 0, 0, size, size);
  return g.getImageData(0, 0, size, size).data;
}
const u8 = (d) => new Uint8Array(d.buffer, d.byteOffset, d.byteLength);

async function twoTone(id, svg, size = 128) {
  const blk = await raster(svg, '#000000', size), wht = await raster(svg, '#ffffff', size);
  const ink = new Uint8ClampedArray(blk.length);
  let any = 0;
  for (let i = 0; i < blk.length; i += 4) {
    const lw = (wht[i] * 0.299 + wht[i + 1] * 0.587 + wht[i + 2] * 0.114) * wht[i + 3] / 255;
    const lb = (blk[i] * 0.299 + blk[i + 1] * 0.587 + blk[i + 2] * 0.114) * blk[i + 3] / 255;
    const k = Math.max(0, Math.min(255, Math.round(lw - lb)));
    ink[i] = ink[i + 1] = ink[i + 2] = 255; ink[i + 3] = k;
    if (k > 8) any++;
  }
  await savePng(`${OUT}/${id}.png`, size, size, u8(blk));
  if (any) await savePng(`${OUT}/${id}_ink.png`, size, size, u8(ink));
  return !!any;
}
async function white(id, svg, size) {
  const px = await raster(svg, '#ffffff', size);
  await savePng(`${OUT}/${id}.png`, size, size, u8(px));
}

// ---- hud.js art (verbatim)
const SPAWN_ICON = `<svg viewBox="0 0 64 64" aria-hidden="true"><ellipse cx="32" cy="48" rx="24" ry="9" fill="none" stroke="${K}" stroke-width="8"/><ellipse cx="32" cy="48" rx="24" ry="9" fill="none" stroke="currentColor" stroke-width="4"/><path d="M32 6 L32 36 M20 25 L32 38 L44 25" fill="none" stroke="${K}" stroke-width="10" stroke-linecap="round" stroke-linejoin="round"/><path d="M32 6 L32 36 M20 25 L32 38 L44 25" fill="none" stroke="#fff" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
const DROP_ICON = `<svg viewBox="0 0 64 64" aria-hidden="true"><path d="M32 5 C32 5 51 28 51 41 C51 52 42.5 59 32 59 C21.5 59 13 52 13 41 C13 28 32 5 32 5 Z" fill="currentColor" stroke="${K}" stroke-width="4"/><path d="M24 37 Q24 30 29 26" stroke="#fff" stroke-opacity=".7" stroke-width="4" fill="none" stroke-linecap="round"/></svg>`;
const ZONE_ICON = `<svg viewBox="0 0 32 32" aria-hidden="true"><rect x="7" y="7" width="18" height="18" rx="3.5" fill="currentColor" stroke="${K}" stroke-width="3"/><path d="M3.5 11 V6 a2.5 2.5 0 0 1 2.5 -2.5 H11 M21 3.5 H26 a2.5 2.5 0 0 1 2.5 2.5 V11 M28.5 21 V26 a2.5 2.5 0 0 1 -2.5 2.5 H21 M11 28.5 H6 a2.5 2.5 0 0 1 -2.5 -2.5 V21" fill="none" stroke="${K}" stroke-width="5" stroke-linecap="round"/><path d="M3.5 11 V6 a2.5 2.5 0 0 1 2.5 -2.5 H11 M21 3.5 H26 a2.5 2.5 0 0 1 2.5 2.5 V11 M28.5 21 V26 a2.5 2.5 0 0 1 -2.5 2.5 H21 M11 28.5 H6 a2.5 2.5 0 0 1 -2.5 -2.5 V21" fill="none" stroke="#fff" stroke-width="2.4" stroke-linecap="round"/></svg>`;
const DM_HEAD = 'M32 7 C36.5 7 50 20 54.5 26.5 C56.5 29.5 54.5 32.5 50.5 31.7 L46 31 L46 41 C46 48 41.5 51 32 51 C22.5 51 18 48 18 41 L18 31 L13.5 31.7 C9.5 32.5 7.5 29.5 9.5 26.5 C14 20 27.5 7 32 7 Z';
const DEATH_MARK_SVG = `<svg viewBox="0 0 64 60" aria-hidden="true"><path d="${DM_HEAD}" fill="none" stroke="#fff" stroke-width="11" stroke-linejoin="round"/><path d="${DM_HEAD}" fill="currentColor" stroke="${K}" stroke-width="4.6" stroke-linejoin="round"/><path d="M21.5 20.5 Q26 14.5 31 13.2" fill="none" stroke="#fff" stroke-opacity=".6" stroke-width="3.4" stroke-linecap="round"/><path d="M21.8 32.3 L28.8 39.3 M28.8 32.3 L21.8 39.3 M35.2 32.3 L42.2 39.3 M42.2 32.3 L35.2 39.3" stroke="${K}" stroke-width="4.4" stroke-linecap="round"/></svg>`;
const SJ_ICON = `<svg viewBox="0 0 64 64" aria-hidden="true"><ellipse cx="42" cy="50" rx="15" ry="6" fill="none" stroke="${K}" stroke-width="7"/><ellipse cx="42" cy="50" rx="15" ry="6" fill="none" stroke="currentColor" stroke-width="3.6"/><path d="M8 52 C9 22 30 6 42 36" fill="none" stroke="${K}" stroke-width="10" stroke-linecap="round"/><path d="M8 52 C9 22 30 6 42 36" fill="none" stroke="#fff" stroke-width="5" stroke-linecap="round"/><path d="M33 31 L42.5 40 L47.5 27.5" fill="none" stroke="${K}" stroke-width="10" stroke-linecap="round" stroke-linejoin="round"/><path d="M33 31 L42.5 40 L47.5 27.5" fill="none" stroke="#fff" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
const SEA_ICON = `<svg viewBox="0 0 64 64" aria-hidden="true"><path d="M5 45 C12 45 13 32 22 24 C31 16 46 16 52 27 C45 23 37 26 36 33 C35 40 42 44 48 42 C53 40.5 56 43 59 45 L59 51 L5 51 Z" fill="currentColor" stroke="${K}" stroke-width="4.2" stroke-linejoin="round"/><path d="M24 30 Q28 24 35 22.5" fill="none" stroke="#fff" stroke-opacity=".7" stroke-width="3.4" stroke-linecap="round"/><path d="M6 58 Q12.5 53 19 58 T32 58 T45 58 T58 58" fill="none" stroke="${K}" stroke-width="8.5" stroke-linecap="round" stroke-linejoin="round"/><path d="M6 58 Q12.5 53 19 58 T32 58 T45 58 T58 58" fill="none" stroke="currentColor" stroke-width="4" stroke-linecap="round" stroke-linejoin="round"/><circle cx="54" cy="16" r="4.2" fill="currentColor" stroke="${K}" stroke-width="3"/><circle cx="45" cy="9" r="2.8" fill="currentColor" stroke="${K}" stroke-width="2.6"/></svg>`;
const BADGE_PATH = 'M32 2.5 C35.5 2.5 43 9 47.5 14.5 C50 14 55 15.5 57 18.5 C58.6 21 57.4 23.6 55.2 24.8 A24.5 24.5 0 1 1 8.8 24.8 C6.6 23.6 5.4 21 7 18.5 C9 15.5 14 14 16.5 14.5 C21 9 28.5 2.5 32 2.5 Z';
// (hud.css .iw-sq__shape: .o = 7 px ink outline, .f = the team fill with a 3 px white edge, .g = the white gloss stroke)
const BADGE = `<svg viewBox="0 0 64 64"><path d="${BADGE_PATH}" fill="none" stroke="${K}" stroke-width="7" stroke-linejoin="round"/><path d="${BADGE_PATH}" fill="currentColor" stroke="#fff" stroke-width="3" stroke-linejoin="round"/><path d="M17 30 Q20 22 28 19" fill="none" stroke="#fff" stroke-opacity=".55" stroke-width="3.5" stroke-linecap="round"/></svg>`;
function arcPath(r0, r1, halfDeg, tip) {
  const a = (halfDeg * Math.PI) / 180;
  const P = (r, t) => `${(Math.sin(t) * r).toFixed(2)} ${(-Math.cos(t) * r).toFixed(2)}`;
  return `M${P(r1, -a)} A${r1} ${r1} 0 0 1 ${P(r1, a)} L${P(r0, a * 0.78)} A${r0} ${r0} 0 0 0 ${P(r0, -a * 0.78)} Z M${P(r1 - 1, -0.16)} L${P(r1 + tip, 0)} L${P(r1 - 1, 0.16)} Z`;
}
const DD_PATH = arcPath(80, 89, 26, 12);
// (hud.css .iw-dd: .o = ink outline 4.5 at .75, .f = the attacker's light ink with a 1.2 white edge)
const DD = `<svg viewBox="-110 -110 220 220"><path d="${DD_PATH}" fill="none" stroke="${K}" stroke-width="4.5" stroke-linejoin="round" stroke-opacity=".75"/><path d="${DD_PATH}" fill="currentColor" stroke="#fff" stroke-width="1.2" stroke-linejoin="round"/></svg>`;
const BLOB = 'M50 6 C72 5 93 20 94 45 C95 70 80 94 52 95 C25 96 6 78 6 51 C6 25 26 7 50 6 Z';
// diorama.js HOME_ICON (the base pin) and the facing arrow of your own pin
const HOME_ICON = `<svg viewBox="0 0 64 64"><ellipse cx="32" cy="46" rx="22" ry="8.5" fill="none" stroke="${K}" stroke-width="8"/><ellipse cx="32" cy="46" rx="22" ry="8.5" fill="none" stroke="#fff" stroke-width="4"/><path d="M32 8 L32 34 M21 24 L32 36 L43 24" fill="none" stroke="${K}" stroke-width="10" stroke-linecap="round" stroke-linejoin="round"/><path d="M32 8 L32 34 M21 24 L32 36 L43 24" fill="none" stroke="#fff" stroke-width="5" stroke-linecap="round" stroke-linejoin="round"/></svg>`;
const ARROW = `<svg viewBox="-16 -16 32 32"><path d="M0 -12 L10 10 L0 5 L-10 10 Z" fill="${K}" stroke="${K}" stroke-width="5" stroke-linejoin="round"/><path d="M0 -12 L10 10 L0 5 L-10 10 Z" fill="currentColor"/></svg>`;

try {
  const I = await import('/reference/inkwave/src/ui/ui-icons.js');
  const U = await import('/reference/inkwave/src/ui/ui-util.js');
  const before = { w: new Set(Object.keys(I.WEAPON_ICONS)), s: new Set(Object.keys(I.SUB_ICONS)) };
  // every kit module registers its icon on load (the kit's logic may need things a bake page lacks: each is optional)
  for (const k of ['brolly', 'bow-model', 'bow', 'blade', 'mitts-assets', 'mitts', 'shaker', 'waddle', 'torpedo', 'tracer', 'boomerang']) {
    try { await import(`/reference/inkwave/src/game/kits/${k}.js`); } catch (e) { console.warn('[hud-art] kit', k, e && e.message); }
  }
  const out = { kitWeapons: [], kitSubs: [], hud: [], splats: [] };
  for (const [name, svg] of Object.entries(I.WEAPON_ICONS)) {
    if (before.w.has(name) || typeof svg !== 'string') continue;
    await twoTone(`weapon_${name}`, svg); out.kitWeapons.push(name);
  }
  for (const [name, svg] of Object.entries(I.SUB_ICONS)) {
    if (before.s.has(name) || typeof svg !== 'string') continue;
    await twoTone(`sub_${name}`, svg); out.kitSubs.push(name);
  }
  const hud = { deathmark: DEATH_MARK_SVG, spawn: SPAWN_ICON, drop: DROP_ICON, sj: SJ_ICON, sea: SEA_ICON, zone: ZONE_ICON, badge: BADGE, dd: DD, home: HOME_ICON, arrow: ARROW };
  for (const [name, svg] of Object.entries(hud)) { await twoTone(`hud_${name}`, svg, name === 'dd' ? 256 : 128); out.hud.push(name); }
  await white('hud_blob', `<svg viewBox="0 0 100 100"><path d="${BLOB}" fill="#fff"/></svg>`, 128);
  // splats: the seeds / shapes hud.js draws (banners, kill cards, the splat screen, the judge, the line-up)
  const SPL = {
    go: { seed: 21, r: 60, arms: 11, drops: 9 }, tu_b: { seed: 8, r: 60, arms: 9, drops: 6 }, tu_a: { seed: 13, r: 60, arms: 10, drops: 7 },
    splatted: { seed: 64, r: 62, arms: 11, drops: 5, viewBox: 240 }, clash: { seed: 99, r: 50, arms: 10, drops: 8 }, win: { seed: 5, r: 58, arms: 11, drops: 5 },
    vs: { seed: 77, r: 56, arms: 10, drops: 6 }, ko: { seed: 31, r: 60, arms: 12, drops: 8 },
    kc0: { seed: 30, r: 56, arms: 9, drops: 4 }, kc1: { seed: 41, r: 56, arms: 9, drops: 4 }, kc2: { seed: 52, r: 56, arms: 9, drops: 4 }, kc3: { seed: 63, r: 56, arms: 9, drops: 4 },
  };
  for (const [name, o] of Object.entries(SPL)) { await white(`splat_${name}`, U.splatSVG({ ...o, fill: '#fff' }), 256); out.splats.push(name); }
  // award icons (menu-art.js AWARD_ICONS: the results medals and the per-player award badges), currentColor = the metal
  const MA = await import('/reference/inkwave/src/ui/menu-art.js');
  out.awards = [];
  for (const [name, svg] of Object.entries(MA.AWARD_ICONS)) { if (typeof svg !== 'string') continue; await twoTone(`award_${name}`, svg); out.awards.push(name); }
  await save('Assets/_Game/Resources/UI/hud-art.json', JSON.stringify(out, null, 1));
  console.log(`hud art: kit weapons [${out.kitWeapons}] kit subs [${out.kitSubs}], ${out.hud.length} hud icons, ${out.splats.length} splats`);
  done();
} catch (e) { fail(e); }
