// Menu art bake: the How to Play rule illustrations (ui-icons.js RULE_ART, menus.js ZONE_RULE_ART), the Zone Control
// glyph and the mode cards' splats, rasterised in Chrome for uGUI.
//
//   node Tools/bake/browser.mjs menu-art
//
// Output (Assets/_Game/Resources/UI/Icons/, loaded by UI/UiIcons.cs):
//   rule_<name>.png / zrule_<name>.png     the art with its team-ink parts (.iw-fa / .iw-fb) black — the base layer
//   <id>_a.png, <id>_b.png                 white masks: how much team A / team B ink shows at each pixel (uGUI draws them
//                                          over the base tinted with the team colours, like the two-tone icons)
//   glyph_zone.png                         menus.js ZONE_GLYPH, white (tinted by Image.color)
//   modesplat_<i>.png                      ui-util.js splatSVG({ seed: 51 + i × 9, r: 58, arms: 9, drops: 5 }), white
// ZONE_RULE_ART and its helpers are module-private in menus.js: their source is read from the file and evaluated here
// with the same imports (blobPath, GLYPHS), so the art stays the web's verbatim.
import { savePng, done, fail } from './save.js';

const OUT = 'Assets/_Game/Resources/UI/Icons';
let FONT_CSS = '';   // the web fonts as data URIs: an SVG drawn as an image cannot see the page's fonts
const u8 = (d) => new Uint8Array(d.buffer, d.byteOffset, d.byteLength);
function loadImg(src) {
  return new Promise((res, rej) => { const im = new Image(); im.onload = () => res(im); im.onerror = () => rej(new Error('image load failed: ' + src.slice(0, 120))); im.src = src; });
}
// an art string → a standalone SVG w × h px; team inks set by an embedded style (ui.css: .iw-fa { fill: var(--a) } …)
function standalone(svg, w, h, fa, fb, color = '#ffffff') {
  const el = new DOMParser().parseFromString(svg, 'text/html').body.querySelector('svg');
  el.removeAttribute('class');
  el.setAttribute('xmlns', 'http://www.w3.org/2000/svg');
  el.setAttribute('width', w); el.setAttribute('height', h);
  el.setAttribute('style', `color:${color};overflow:visible`);
  const st = document.createElementNS('http://www.w3.org/2000/svg', 'style');
  st.textContent = `${FONT_CSS} .iw-fa{fill:${fa}} .iw-fb{fill:${fb}} .iw-fta{fill:#ffffff}`;
  el.insertBefore(st, el.firstChild);
  return new XMLSerializer().serializeToString(el);
}
async function raster(svg, w, h, fa, fb, color) {
  const im = await loadImg('data:image/svg+xml;charset=utf-8,' + encodeURIComponent(standalone(svg, w, h, fa, fb, color)));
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
  for (const [fam, file] of [['Titan One', 'TitanOne-latin.woff2'], ['Rubik', 'Rubik-latin.woff2']]) {
    const ff = new FontFace(fam, `url(/reference/inkwave/assets/fonts/${file})`); document.fonts.add(await ff.load());
    const buf = new Uint8Array(await (await fetch(`/reference/inkwave/assets/fonts/${file}`)).arrayBuffer());
    let bin = ''; for (let i = 0; i < buf.length; i += 0x8000) bin += String.fromCharCode(...buf.subarray(i, i + 0x8000));
    FONT_CSS += `@font-face{font-family:'${fam}';src:url(data:font/woff2;base64,${btoa(bin)}) format('woff2')}`;
  }
  const I = await import('/reference/inkwave/src/ui/ui-icons.js');
  const U = await import('/reference/inkwave/src/ui/ui-util.js');
  // menus.js: ZONE_GLYPH … ZONE_RULE_ART (module-private) evaluated from source
  const src = await (await fetch('/reference/inkwave/src/ui/menus.js', { cache: 'no-store' })).text();
  const g0 = src.indexOf('const ZONE_GLYPH ='), g1 = src.indexOf('\n', g0);
  const a0 = src.indexOf('const ZK = '), a1 = src.indexOf('\n};', src.indexOf('const ZONE_RULE_ART = {')) + 3;
  if (g0 < 0 || a0 < 0 || a1 < 3) throw new Error('menus.js anchors not found');
  const body = src.slice(g0, g1) + '\n' + src.slice(a0, a1) + '\nreturn { ZONE_GLYPH, ZONE_RULE_ART };';
  const M = new Function('blobPath', 'GLYPHS', body)(U.blobPath, I.GLYPHS);
  await document.fonts.ready;
  const out = [];
  for (const [name, svg] of Object.entries(I.RULE_ART)) { const r = await threeLayer(`rule_${name}`, svg, 360, 240); out.push(`rule_${name} ${r}`); }
  for (const [name, svg] of Object.entries(M.ZONE_RULE_ART)) { const r = await threeLayer(`zrule_${name}`, svg, 360, 240); out.push(`zrule_${name} ${r}`); }
  await white('glyph_zone', M.ZONE_GLYPH, 128, 128);
  for (let i = 0; i < 3; i++) await white(`modesplat_${i}`, U.splatSVG({ seed: 51 + i * 9, fill: '#ffffff', r: 58, arms: 9, drops: 5 }), 256, 256);
  console.log('menu art: ' + out.join(', '));
  done();
} catch (e) { fail(e); }
