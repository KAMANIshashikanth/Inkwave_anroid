// Diagnostic (not a bake): the web's BossNav on a stage built like stage.js (props' colliders + layout), for comparing
// with the port's (Builds/Smoke/*/boss_nav.png + the summary's "boss nav" line).   node Tools/bake/browser.mjs bossnav-check [map=tidewater]
import * as THREE from 'three';
import { PropKit } from '/reference/inkwave/src/world/props.js';
import { dressingFor } from '/reference/inkwave/src/world/dressing.js';
import { inMode, layoutFor } from '/reference/inkwave/src/world/variants.js';
import { MAP_LAYOUTS } from '/reference/inkwave/src/world/maps.js';
import { Level } from '/reference/inkwave/src/world/level.js';
import { G } from '/reference/inkwave/src/core/ctx.js';
import { BossNav } from '/reference/inkwave/src/boss/bossNav.js';
import { savePng, done, fail } from './save.js';
const id = new URLSearchParams(location.search).get('map') || 'tidewater';
try {
  const scene = new THREE.Scene(); G.scene = scene; G.settings = { quality: 'high' };
  const kit = new PropKit(scene, { castShadow: false, quality: 'high' });
  const colliders = [];
  for (const it of dressingFor(id)) { if (!inMode(it, 'turf')) continue; const r = kit.add(it.type, it); if (r && r.colliders) colliders.push(...r.colliders); }
  const level = (G.level = new Level(layoutFor(MAP_LAYOUTS[id], 'turf'), colliders));
  const nav = new BossNav(level);
  // Boss._spawnPoint
  let sx = 0, sz = 0; for (const i of nav.planIds) { const [x, z] = nav.xz(i); sx += x; sz += z; }
  const n = Math.max(1, nav.planIds.length), cx = sx / n, cz = sz / n;
  let best = -1, bs = -Infinity;
  for (const i of nav.planIds) { const [x, z] = nav.xz(i); const s = Math.min(nav.Dw[i], 6) * 1.5 + Math.min(nav.Dv[i], 5) - Math.hypot(x - cx, z - cz) * 0.25; if (s > bs) { bs = s; best = i; } }
  const [hx, hz] = best >= 0 ? nav.xz(best) : [0, 0];
  const kinds = [0, 0, 0, 0]; for (const k of nav.kind) kinds[k]++;
  let ok = 0; for (let k = 0; k < 36; k++) if (nav.turnOk(hx, hz, (k * Math.PI) / 18)) ok++;
  console.log(`bossnav ${id}: grid ${nav.nx}x${nav.nz} floorY ${nav.floorY} kinds ${kinds} plan ${nav.planIds.length} home ${hx.toFixed(1)},${hz.toFixed(1)} Dw ${nav.Dw[best].toFixed(1)} Dv ${nav.Dv[best].toFixed(1)} turnOk ${ok}/36 blocks ${level.blocks.length} colliders ${colliders.length}`);
  const px = new Uint8Array(nav.nx * nav.nz * 4);
  for (let i = 0; i < nav.nx * nav.nz; i++) {
    const k = nav.kind[i]; let c = k === 0 ? [153, 153, 153] : k === 1 ? [38, 31, 51] : k === 2 ? [51, 102, 204] : [77, 204, 77];
    if (nav.plan[i]) c = c.map((v, j) => Math.round(v * 0.5 + [255, 204, 51][j] * 0.5));
    // flip rows (PNG top = high z, as the port's Texture2D bottom-up)
    const row = nav.nz - 1 - Math.floor(i / nav.nx), o = (row * nav.nx + (i % nav.nx)) * 4;
    px[o] = c[0]; px[o + 1] = c[1]; px[o + 2] = c[2]; px[o + 3] = 255;
  }
  await savePng(`Assets/_Game/Resources/UI/zz-bossnav-${id}-web.png`, nav.nx, nav.nz, px);
  done();
} catch (e) { fail(e); }
