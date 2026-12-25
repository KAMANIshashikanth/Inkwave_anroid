// Web reference shots for a StageCapture run: replays the poses Unity wrote to <dir>/poses.json (three space) in the web
// game, one page load for all of them, so each Unity capture has a web twin with the same camera.
//
//   node Tools/bake/webshots.mjs --poses <dir>/poses.json --map <id> --time day|dusk --out <png prefix> [--quality medium]
//
// Writes <png prefix>_<pose>.png per pose (Tools/bake/browser.mjs shot mode). The game is started with ?autostart; once
// the match is 'playing', each pose parks the rig on a still cinematic path (so the follow camera lets go), waits for the
// frame to settle, then sets the camera exactly (position, look, vertical fov), renders once and reads the canvas in the
// same task (a plain CDP screenshot of the game is blank). If <dir>/splats.json exists (StageCapture writes it), the match
// is paused (bots stop painting), the paint is cleared and the same splats — position, radius, team, blob seed, kind —
// are painted and flushed as in the Unity capture, so the ink can be compared like for like. The team colours are set to
// StageCapture's orange / blue. The default tier is medium:
// bloom on and no GTAO, the closest web tier to the Unity capture (baked AO only).
import path from 'node:path';
import fs from 'node:fs';
import { spawnSync } from 'node:child_process';

const argv = process.argv.slice(2);
const opt = (k, d) => { const i = argv.indexOf(k); return i >= 0 ? argv[i + 1] : d; };
const posesPath = opt('--poses'), map = opt('--map'), time = opt('--time', 'day'), out = opt('--out'), quality = opt('--quality', 'medium');
if (!posesPath || !map || !out) { console.error('usage: node Tools/bake/webshots.mjs --poses <poses.json> --map <id> --time day|dusk --out <png prefix> [--quality q]'); process.exit(2); }
const poses = JSON.parse(fs.readFileSync(posesPath, 'utf8'));
const splatsPath = path.join(path.dirname(posesPath), 'splats.json');
const splats = fs.existsSync(splatsPath) ? JSON.parse(fs.readFileSync(splatsPath, 'utf8')) : null;

const evalJs = `(async () => {
  const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
  const t0 = performance.now();
  let g = window.__inkwave;
  while (!(g && g.match && g.match.state === 'playing')) {
    if (performance.now() - t0 > 240000) throw new Error('the match never reached playing');
    await sleep(500); g = window.__inkwave;
  }
  await sleep(3000);
  const cam = g.R.camera, V = cam.position.constructor, out = {};
  // StageCapture's team colours (orange / blue) instead of the match's random palette
  g._setPalette({ ...g.palette, a: '#ff8a14', b: '#2f5bff' });
  const splats = ${JSON.stringify(splats)};
  if (splats) {
    const { G } = await import('/reference/inkwave/src/core/ctx.js');   // (the module instance the game uses)
    g.match.paused = true;
    G.paint.clear();
    for (const s of splats) G.paint.splat(new V(s[0], s[1], s[2]), s[3], s[4], { seed: s[5], kind: s[6] || undefined });
    for (let f = 0; f < 120; f++) G.paint.flush(1 / 60);
    await sleep(500);
  }
  for (const p of ${JSON.stringify(poses)}) {
    const f = new V(...p.from), l = new V(...p.look);
    g.rig.cinematic(f, f, l, l, 1e6, () => {});
    await sleep(2500);
    cam.position.copy(f); cam.up.set(0, 1, 0); cam.lookAt(l);
    cam.fov = p.fov; cam.updateProjectionMatrix(); cam.updateMatrixWorld();
    g.R.render();
    out[p.name] = g.R.renderer.domElement.toDataURL('image/png');
  }
  return out;
})()`;

const url = `/reference/inkwave/index.html?map=${encodeURIComponent(map)}&time=${encodeURIComponent(time)}&autostart=600&quality=${encodeURIComponent(quality)}`;
const r = spawnSync(process.execPath, [path.join(import.meta.dirname, 'browser.mjs'), '--angle', 'd3d11', '--url', url, '--shot', path.resolve(out) + '.png',
  '--wait', '5', '--eval', evalJs], { stdio: 'inherit' });
process.exit(r.status ?? 1);
