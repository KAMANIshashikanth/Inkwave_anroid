// Bakes HULLBREAKER (src/boss/bossModelGeo.js) by running its own generators under Node: the rig (bone names, parents,
// rest positions; identity rest rotations like the kid), the verlet chains, the sockets + steam vents, and the five
// skinned material buckets (steel · cara · flesh · eye · junk) per quality, plus the crablet minion.
// Output: Assets/_Game/Resources/Boss/ — boss.json, <quality>/<bucket>.bytes, <quality>/crablet.bytes (IWK1, skinned;
// aM = (class, param, ao, extra) rides TexCoord3). The stencil atlas (canvas) is baked by Tools/bake/pages/boss-stencil.js.
//
// usage: node --import ./Tools/bake/register.mjs Tools/bake/boss.mjs [--qualities low,high]
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import { writeMesh } from './iwk.mjs';

const ROOT = path.resolve(import.meta.dirname, '..', '..');
const REF = path.resolve(process.env.INKWAVE_REF || path.join(ROOT, 'reference', 'inkwave'));
const OUT = path.join(ROOT, 'Assets', '_Game', 'Resources', 'Boss');
const arg = (name, def) => { const i = process.argv.indexOf('--' + name); return i > 0 ? process.argv[i + 1] : def; };
const QUALS = arg('qualities', 'low,high').split(',');
const imp = (p) => import(pathToFileURL(path.join(REF, 'src', p)).href);
const { G } = await imp('core/ctx.js');
G.settings = { quality: 'low' };
const GEO = await imp('boss/bossModelGeo.js');
const v3a = (v) => [+v.x.toFixed(6), +v.y.toFixed(6), +v.z.toFixed(6)];

// aM → the 'aMat'-free IWK channel set: alias it as aFace (TexCoord4 holds 4 halves); the boss shader reads TEXCOORD4
function asIwk(g) { g.attributes.aFace = g.attributes.aM; delete g.attributes.aM; return g; }

fs.rmSync(OUT, { recursive: true, force: true });
const man = { version: 1, qualities: QUALS, bones: [], chains: [], sockets: [], vents: [], parts: {}, crablet: null };
let rig0 = null;
for (const q of QUALS) {
  const rig = GEO.buildRig();
  if (!rig0) {
    rig0 = rig;
    rig.bones.forEach((b) => man.bones.push({ name: b.name, parent: b.parent && b.parent.isBone ? b.parent.userData.i : -1, rest: v3a(rig.rest[b.name]) }));
    for (const c of rig.chains) man.chains.push({ name: c.name, parent: c.parent, pts: c.pts.flatMap(v3a), bones: c.bones.map((n) => (typeof n === 'number' ? 'ant' + c.name.slice(3) + n : n)), mass: c.mass ?? 0, stiff: c.stiff ?? 0, damp: c.damp ?? 0.97, grav: c.grav ?? 1, plane: c.plane ?? [], kelp: !!c.kelp, flag: !!c.flag, ant: !!c.ant, len: c.len ?? 0 });
  }
  const parts = GEO.buildParts(rig, q);
  if (!man.sockets.length) {
    for (const [name, [bone, p]] of Object.entries(parts.sockets)) man.sockets.push({ name, bone, pos: v3a(p) });
    for (const [bone, p] of parts.vents) man.vents.push({ bone, pos: v3a(p) });
  }
  man.parts[q] = { tris: parts.tris, buckets: [] };
  for (const k of ['steel', 'cara', 'flesh', 'eye', 'junk']) {
    const b = parts.buckets[k]; if (!b.nv) continue;
    const r = writeMesh(path.join(OUT, q, k + '.bytes'), asIwk(b.geometry()), true);
    man.parts[q].buckets.push({ name: k, ...r });
  }
  const cr = GEO.buildCrablet(q);
  const r = writeMesh(path.join(OUT, q, 'crablet.bytes'), asIwk(cr.geo), true);
  man.parts[q].crablet = r;
  if (!man.crablet) man.crablet = { bones: cr.bones.map((b) => ({ name: b.name, parent: b.parent && b.parent.isBone ? b.parent.userData.i : -1, rest: v3a(cr.rest[b.name]) })), legs: cr.legs.map((L) => ({ name: L.name, side: L.side })) };
  console.log(`${q}: ${parts.tris} tris, buckets ${man.parts[q].buckets.map((b) => `${b.name} v${b.verts}`).join(' ')}, crablet ${r.tris} tris`);
}
fs.writeFileSync(path.join(OUT, 'boss.json'), JSON.stringify(man));
console.log(`boss: ${man.bones.length} bones, ${man.chains.length} chains, ${man.sockets.length} sockets → ${path.relative(ROOT, OUT)}`);
