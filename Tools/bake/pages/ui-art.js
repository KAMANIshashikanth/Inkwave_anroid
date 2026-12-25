// UI art bake (Task 12): the web build's inline SVG icons (src/ui/ui-icons.js) and stage art (assets/stages/*.webp)
// rasterised in Chrome to PNG for uGUI sprites.
//
//   node Tools/bake/browser.mjs ui-art
//
// Output (Assets/_Game/Resources/UI/, loaded by UI/UiIcons.cs):
//   Icons/<set>_<name>.png        the icon with its ink parts (currentColor) rendered black — the base layer
//   Icons/<set>_<name>_ink.png    two-tone sets only: white with alpha = how much ink shows at each pixel; uGUI draws
//                                 it over the base tinted with the team / accent colour (ink = C(white) − C(black))
//   Icons/glyph_<name>.png        one-colour glyphs (GLYPHS, squid, splat, death): white, tinted by Image.color
//   Stages/<id>-<day|dusk>.png    the stage-select art (the 640×360 "-sm" renders)
//   ui.json                       the lists above
import { save, savePng, done, fail } from './save.js';

const OUT = 'Assets/_Game/Resources/UI';
const SIZE = 128;
const MAPS = ['tidewater', 'kelpline', 'saltpan', 'terraces', 'crossmarket', 'lockgate', 'halyard'];

function loadImg(src) {
  return new Promise((res, rej) => { const im = new Image(); im.onload = () => res(im); im.onerror = () => rej(new Error('image load failed: ' + src.slice(0, 80))); im.src = src; });
}
// an icon string (<svg class="iw-ico …" viewBox=…>) → a standalone SVG of SIZE px with `color` = the ink colour
// (parsed as HTML first: some icons repeat an attribute, which innerHTML tolerates but an SVG image does not)
function standalone(svg, color) {
  const el = new DOMParser().parseFromString(svg, 'text/html').body.querySelector('svg');
  el.removeAttribute('class');
  el.setAttribute('width', SIZE); el.setAttribute('height', SIZE);
  el.setAttribute('style', `color:${color}`);
  return new XMLSerializer().serializeToString(el);
}
async function raster(svg, color) {
  const src = 'data:image/svg+xml;charset=utf-8,' + encodeURIComponent(standalone(svg, color));
  const im = await loadImg(src);
  const c = new OffscreenCanvas(SIZE, SIZE), g = c.getContext('2d');
  g.drawImage(im, 0, 0, SIZE, SIZE);
  return g.getImageData(0, 0, SIZE, SIZE).data;
}
const u8 = (d) => new Uint8Array(d.buffer, d.byteOffset, d.byteLength);

try {
  const I = await import('/reference/inkwave/src/ui/ui-icons.js');
  const manifest = { size: SIZE, twoTone: [], glyphs: [], stages: [] };
  let n = 0;
  const twoTone = { weapon: I.WEAPON_ICONS, sub: I.SUB_ICONS, special: I.SPECIAL_ICONS };
  for (const [set, table] of Object.entries(twoTone)) {
    for (const [name, svg] of Object.entries(table)) {
      if (typeof svg !== 'string') continue;
      const blk = await raster(svg, '#000000'), wht = await raster(svg, '#ffffff');
      const ink = new Uint8ClampedArray(blk.length);
      let any = 0;
      for (let i = 0; i < blk.length; i += 4) {
        // premultiplied luminance difference: how much of the white ink reaches this pixel
        const lw = (wht[i] * 0.299 + wht[i + 1] * 0.587 + wht[i + 2] * 0.114) * wht[i + 3] / 255;
        const lb = (blk[i] * 0.299 + blk[i + 1] * 0.587 + blk[i + 2] * 0.114) * blk[i + 3] / 255;
        const k = Math.max(0, Math.min(255, Math.round(lw - lb)));
        ink[i] = ink[i + 1] = ink[i + 2] = 255; ink[i + 3] = k;
        if (k > 8) any++;
      }
      const id = `${set}_${name}`;
      await savePng(`${OUT}/Icons/${id}.png`, SIZE, SIZE, u8(blk));
      if (any) await savePng(`${OUT}/Icons/${id}_ink.png`, SIZE, SIZE, u8(ink));
      manifest.twoTone.push({ id, set, name, ink: !!any });
      n++;
    }
  }
  const glyphs = { ...I.GLYPHS, squid: I.SQUID, splat: I.SPLAT_ICON, death: I.DEATH_ICON };
  for (const [name, svg] of Object.entries(glyphs)) {
    if (typeof svg !== 'string' || !svg.startsWith('<svg')) continue;
    const px = await raster(svg, '#ffffff');
    await savePng(`${OUT}/Icons/glyph_${name}.png`, SIZE, SIZE, u8(px));
    manifest.glyphs.push(name);
    n++;
  }
  // the title logo's ink (ui-icons.js logoMarkup): splat B behind, splat A + its drops and drips in front, as two white
  // layers of the 600 × 240 logo box (tinted with the accent pair at runtime)
  {
    const U = await import('/reference/inkwave/src/ui/ui-util.js');
    const s = U.splatShape(300, 110, 88, { seed: 23, arms: 11, drops: 9, armLen: 0.55 });
    const drips = [[190, 150, 1.0], [262, 162, 1.35], [335, 158, 0.8], [402, 150, 1.15]].map(([x, y, k]) =>
      `<path d="M${x - 7} ${y} L${x + 7} ${y} L${x + 5} ${y + 28 * k} Q${x} ${y + 38 * k} ${x - 5} ${y + 28 * k} Z"/><circle cx="${x}" cy="${y + 36 * k}" r="5.5"/>`).join('');
    const box = (body) => `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 600 240" width="1020" height="408"><g fill="#fff">${body}</g></svg>`;
    const g = (inner) => `<g transform="translate(300 110) scale(1.7 1.02) translate(-300 -110)">${inner}</g>`;
    const layers = {
      logo_splatB: box(g(`<path transform="translate(-30 12) rotate(-10 300 110)" d="${s.core}"/>`)),
      logo_splatA: box(g(`<path d="${s.core}"/>`) + s.drops.map((d) => `<circle cx="${(300 + (d.x - 300) * 1.7).toFixed(1)}" cy="${d.y}" r="${d.r}"/>`).join('') + drips),
    };
    for (const [name, svg] of Object.entries(layers)) {
      const im = await loadImg('data:image/svg+xml;charset=utf-8,' + encodeURIComponent(svg));
      const c = new OffscreenCanvas(1020, 408), cg = c.getContext('2d');
      cg.drawImage(im, 0, 0, 1020, 408);   // (multiples of 4: block-compressed on Android)
      await savePng(`${OUT}/Icons/${name}.png`, 1020, 408, u8(cg.getImageData(0, 0, 1020, 408).data));
      n++;
    }
  }
  for (const id of MAPS) {
    for (const time of ['day', 'dusk']) {
      const im = await loadImg(`/reference/inkwave/assets/stages/${id}-${time}-sm.webp`);
      const c = new OffscreenCanvas(im.width, im.height), g = c.getContext('2d');
      g.drawImage(im, 0, 0);
      await savePng(`${OUT}/Stages/${id}-${time}.png`, im.width, im.height, u8(g.getImageData(0, 0, im.width, im.height).data));
      manifest.stages.push(`${id}-${time}`);
      n++;
    }
  }
  await save(`${OUT}/ui.json`, JSON.stringify(manifest, null, 1));
  console.log(`ui art: ${manifest.twoTone.length} two-tone icons, ${manifest.glyphs.length} glyphs, ${manifest.stages.length} stage images (${n} sources)`);
  done();
} catch (e) { fail(e); }
