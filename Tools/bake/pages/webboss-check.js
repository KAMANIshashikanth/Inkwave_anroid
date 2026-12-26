// Diagnostic (not a bake): the web game's Boss Battle stepped headless for N sim seconds — HULLBREAKER's plans / moves /
// walked metres, to compare with the port's smoke summary ("boss brain" lines).
//   node Tools/bake/browser.mjs webboss-check [map=tidewater&secs=90]
import { done, fail } from './save.js';
const q = new URLSearchParams(location.search), map = q.get('map') || 'tidewater', secs = +(q.get('secs') || 90);
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
try {
  const f = document.getElementById('g');
  f.src = `/reference/inkwave/index.html?autostart=${secs + 30}&mode=boss&map=${map}&skipTitle&quality=low`;
  let W = null;
  for (let i = 0; i < 600; i++) { await sleep(250); W = f.contentWindow; if (W && W.__G && W.__G.match && W.__G.match.boss && W.__inkwave?.debug) break; }
  const G = W.__G, app = W.__inkwave, boss = G.match.boss;
  if (!boss) throw new Error('no boss');
  for (let i = 0; i < 480 && G.match.state === 'init'; i++) await sleep(250);   // loading (shader warm-up) runs on real time
  console.log('state ' + G.match.state);
  app.debug.freeze();
  const C = {}; const inc = (k) => (C[k] = (C[k] || 0) + 1);
  const B = boss.brain;
  const ch = B._choose.bind(B), st = B._start.bind(B), tu = B._turn.bind(B);
  B._choose = (t) => { const p = ch(t); if (p) inc('plan ' + p.id); return p; };
  B._start = (P, t) => { inc('start ' + P.id); return st(P, t); };
  let lastPlan = null;
  B._turn = (w, dt) => { const r = tu(w, dt); if (!r && B.plan) inc('turnfail ' + B.plan.id); return r; };
  let walked = 0, px = boss.pos.x, pz = boss.pos.z, t = 0;
  while (G.match.state !== 'playing' && t < 30) { app.debug.step(500); t += 0.5; }
  for (let s = 0; s < secs * 2; s++) {
    app.debug.step(500);
    walked += Math.hypot(boss.pos.x - px, boss.pos.z - pz); px = boss.pos.x; pz = boss.pos.z;
    if (s % 20 === 0) console.log(`t ${(s / 2).toFixed(0)} pos ${boss.pos.x.toFixed(1)},${boss.pos.z.toFixed(1)} yaw ${boss.yaw.toFixed(2)} hp ${Math.round(boss.hp)} phase ${boss.phase} move ${boss.move ? boss.move.id : '-'}`);
  }
  const moves = {}; for (const m of boss.log.moves) moves[m[1]] = (moves[m[1]] || 0) + 1;
  console.log('web boss ' + map + ': ' + JSON.stringify(C) + ' moves ' + JSON.stringify(moves) + ` walked ${walked.toFixed(1)} m hp ${Math.round(boss.hp)}/${boss.maxHp} phase ${boss.phase} home ${boss.home.x.toFixed(1)},${boss.home.z.toFixed(1)}`);
  done();
} catch (e) { fail(e); }
