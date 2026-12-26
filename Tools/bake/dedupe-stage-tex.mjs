// Stage texture dedupe (Task 9 size lever, re-run after any stage export): the stage exporter writes each stage's
// textures to Resources/Stages/<id>/tex/, and several are byte-identical across stages (the 2048² prop atlas t0 is the
// same in six). Every texture found in two or more stages moves ONCE to Resources/Stages/_shared/tex/s_<hash>[.lin].png
// (its .meta copied with a fresh GUID, so the import settings — sRGB, compression — stay), the per-stage copies are
// deleted, and Resources/Stages/_shared/tex.json maps "<stage>/<file>" → the shared name. StageMaterials.texture()
// falls back to that map when a stage's own file is missing. Idempotent: an existing map is merged.
//
//   node Tools/bake/dedupe-stage-tex.mjs [--dry]
import fs from 'node:fs';
import path from 'node:path';
import crypto from 'node:crypto';

const ROOT = path.resolve(import.meta.dirname, '..', '..');
const STAGES = path.join(ROOT, 'Assets/_Game/Resources/Stages');
const SHARED = path.join(STAGES, '_shared');
const DRY = process.argv.includes('--dry');
const mapFile = path.join(SHARED, 'tex.json');
const map = new Map();
if (fs.existsSync(mapFile)) for (const e of JSON.parse(fs.readFileSync(mapFile, 'utf8')).entries || []) map.set(e.key, e.name);

const groups = new Map();
// textures already in _shared (an earlier run): a re-exported stage's identical copy maps to them even when no other
// stage has one left (s_<md5 prefix>, the same name a fresh run would give)
const sharedDir = path.join(SHARED, 'tex');
if (fs.existsSync(sharedDir)) for (const f of fs.readdirSync(sharedDir)) {
  if (!f.endsWith('.png')) continue;
  const p = path.join(sharedDir, f), lin = f.endsWith('.lin.png');
  const key = crypto.createHash('md5').update(fs.readFileSync(p)).digest('hex') + (lin ? ':lin' : '');
  groups.set(key, [{ stage: '_shared', file: f, p, lin, shared: true }]);
}
for (const stage of fs.readdirSync(STAGES)) {
  const dir = path.join(STAGES, stage, 'tex');
  if (stage.startsWith('_') || !fs.existsSync(dir)) continue;
  for (const f of fs.readdirSync(dir)) {
    if (!f.endsWith('.png')) continue;
    const p = path.join(dir, f);
    const lin = f.endsWith('.lin.png');
    const key = crypto.createHash('md5').update(fs.readFileSync(p)).digest('hex') + (lin ? ':lin' : '');
    if (!groups.has(key)) groups.set(key, []);
    groups.get(key).push({ stage, file: f, p, lin });
  }
}
let moved = 0, freed = 0;
for (const [key, items] of groups) {
  const own = items.filter((i) => !i.shared);
  if (items.length < 2 || !own.length) continue;
  const hash = key.slice(0, 10), lin = items[0].lin;
  const name = `s_${hash}${lin ? '.lin' : ''}`;
  const dst = path.join(SHARED, 'tex', name + '.png');
  const size = fs.statSync(items[0].p).size;
  console.log(`${name}: ${own.map((i) => `${i.stage}/${i.file}`).join(', ')} (${(size / 1024).toFixed(0)} KB each)`);
  if (DRY) continue;
  fs.mkdirSync(path.dirname(dst), { recursive: true });
  if (!fs.existsSync(dst)) {
    fs.copyFileSync(items[0].p, dst);
    const meta = fs.readFileSync(items[0].p + '.meta', 'utf8').replace(/^guid: [0-9a-f]{32}$/m, `guid: ${crypto.randomBytes(16).toString('hex')}`);
    fs.writeFileSync(dst + '.meta', meta);
  }
  for (const i of own) {
    map.set(`${i.stage}/${i.file.replace(/\.png$/, '')}`, name);
    fs.rmSync(i.p); fs.rmSync(i.p + '.meta', { force: true });
    freed += size;
  }
  if (own.length === items.length) freed -= size;   // (one copy now lives in _shared)
  moved++;
}
if (!DRY) {
  fs.mkdirSync(SHARED, { recursive: true });
  const entries = [...map].sort().map(([k, name]) => ({ key: k, name }));
  fs.writeFileSync(mapFile, JSON.stringify({ entries }, null, 1));
}
console.log(`${DRY ? '(dry) ' : ''}${moved} shared textures, ${(freed / 1048576).toFixed(1)} MB of duplicate PNGs removed, ${map.size} map entries`);
