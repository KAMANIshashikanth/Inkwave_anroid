// Bakes every offline stage's layout — src/world/maps.js MAP_LAYOUTS (Halyard's data in maps.js, the other stages'
// stages/<id>/layout.js LAYOUT, Zone Control zones merged from zones-data.js) — into JSON that World/LayoutData.cs turns
// back into the same LayoutDef the hand-ported Stages/Tidewater/TidewaterLayout.cs builds. Layouts and mapkit.js are
// pure data, so they run as-is under Node; nothing is re-typed. Mode variants (variants.js onlyIn / notIn) stay on the
// pieces: MapKit.layoutFor(layout, mode) filters them at load, exactly as main.js does with layoutFor().
//
// JsonUtility shape (no nested arrays, no nullables):
//   vectors → [x, y, z]; lists of points → flat number arrays; mural → [nx, ny, nz, id, …]; noPaint → [x, y, z, …]
//   option booleans → int (-1 = unset, 0 = false, 1 = true); pattern → int (-1 = unset); bevel → hasBevel + bevel
//   rotY stays a JSON double (BlockDef.rotY is double: Level picks a turned face's u axis on it, as the JS does)
// The lightmap hashes of assets/lightmaps/<id>[.zones].json ride along as the parity oracle (LayoutCheck compares).
//
// Output: Assets/_Game/Resources/Stages/<id>/layout.json for the 7 offline stages (Cargo is online-only upstream).
// usage: node --import ./Tools/bake/register.mjs Tools/bake/layouts.mjs
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const ROOT = path.resolve(import.meta.dirname, '..', '..');
const REF = path.resolve(process.env.INKWAVE_REF || path.join(ROOT, 'reference', 'inkwave'));
const OUT = path.join(ROOT, 'Assets', '_Game', 'Resources', 'Stages');
const IDS = ['tidewater', 'kelpline', 'halyard', 'saltpan', 'crossmarket', 'lockgate', 'terraces'];   // Config.MAPS

const { MAP_LAYOUTS } = await import(pathToFileURL(path.join(REF, 'src', 'world', 'maps.js')).href);
const { hasVariant } = await import(pathToFileURL(path.join(REF, 'src', 'world', 'variants.js')).href);

const BOOLS = ['paint', 'solid', 'grate', 'roof', 'perch', 'noNav', 'rail', 'hidden', 'render'];
const KNOWN = new Set(['kind', 'min', 'max', 'center', 'size', 'low', 'high', 'rotY', 'width', 'thickness', 'thin', 'color', 'tag',
  'onlyIn', 'notIn', 'pattern', 'bevel', 'mural', 'noPaint', 'oct', ...BOOLS]);
const TOP = new Set(['id', 'water', 'envBoats', 'bounds', 'spawnPads', 'spawnBarrier', 'intro', 'art', 'decor', 'zones', 'single', 'half']);

const v3 = (a, what) => {
  if (a === undefined) return [];
  if (!Array.isArray(a) || a.length !== 3 || a.some((x) => typeof x !== 'number')) throw new Error(`${what}: not a vec3: ${JSON.stringify(a)}`);
  return a;
};
const tri = (b) => (b === undefined ? -1 : b ? 1 : 0);

function piece(d, where) {
  for (const k of Object.keys(d)) if (!KNOWN.has(k)) throw new Error(`${where}: unknown piece key '${k}' (extend layouts.mjs + LayoutData.cs)`);
  if (!['box', 'obox', 'ramp'].includes(d.kind)) throw new Error(`${where}: unknown kind ${d.kind}`);
  const p = {
    kind: d.kind,
    min: v3(d.min, where), max: v3(d.max, where), center: v3(d.center, where), size: v3(d.size, where),
    low: v3(d.low, where), high: v3(d.high, where),
    rotY: d.rotY ?? 0, width: d.width ?? 0, thickness: d.thickness ?? 0.6, thin: !!d.thin,
    color: d.color ?? '', tag: d.tag ?? '', onlyIn: d.onlyIn ?? '', notIn: d.notIn ?? '',
    pattern: d.pattern ?? -1, hasBevel: d.bevel !== undefined, bevel: d.bevel ?? 0,
    mural: (d.mural || []).flatMap((m) => [...v3(m.n, where + ' mural'), m.id]),
    noPaint: (d.noPaint || []).flatMap((n) => v3(n, where + ' noPaint')),
    oct: d.oct ? v3(d.oct, where + ' oct') : [],
  };
  for (const b of BOOLS) p[b] = tri(d[b]);
  return p;
}

function oracle(id) {
  // main.js _loadLightmap: level.layoutLightmap(meta.ppm, meta.size), then layoutHash must equal meta.hash
  const read = (f) => { const p = path.join(REF, 'assets', 'lightmaps', f); return fs.existsSync(p) ? JSON.parse(fs.readFileSync(p, 'utf8')) : {}; };
  const t = read(`${id}.json`), z = read(`${id}.zones.json`);
  return { turf: t.hash ?? '', turfPpm: t.ppm ?? 0, turfSize: t.size ?? 0, zones: z.hash ?? '', zonesPpm: z.ppm ?? 0, zonesSize: z.size ?? 0 };
}

let total = 0;
for (const id of IDS) {
  const L = MAP_LAYOUTS[id];
  if (!L) throw new Error(`no layout '${id}' in MAP_LAYOUTS`);
  for (const k of Object.keys(L)) if (!TOP.has(k)) throw new Error(`${id}: unknown layout key '${k}' (extend layouts.mjs + LayoutData.cs)`);
  const decor = L.decor || {};
  const j = {
    id,
    water: L.water ?? '',
    envBoats: tri(L.envBoats),
    bounds: L.bounds,
    spawnPads: L.spawnPads.flatMap((p) => v3(p, id + ' spawnPads')),
    spawnBarrier: L.spawnBarrier ?? 0,
    intro: { from: v3(L.intro.from, id + ' intro'), lookFrom: v3(L.intro.lookFrom, id + ' intro'), toBack: L.intro.toBack ?? 0 },
    hasArt: !!L.art,
    art: L.art ? { from: v3(L.art.from, id + ' art'), look: v3(L.art.look, id + ' art'), fov: L.art.fov } : { from: [], look: [], fov: 0 },
    lamps: (decor.lamps || []).flat(),
    palms: (decor.palms || []).flat(),
    flags: (decor.flags || []).flatMap((f) => v3(f, id + ' flags')),
    zonesPieces: hasVariant(L, null, 'zones'),   // layout pieces differ in zones (the dressing can differ too: see the zones hash)
    hash: oracle(id),
    single: L.single.map((d, i) => piece(d, `${id} single[${i}]`)),
    half: L.half.map((d, i) => piece(d, `${id} half[${i}]`)),
  };
  const dir = path.join(OUT, id);
  fs.mkdirSync(dir, { recursive: true });
  fs.writeFileSync(path.join(dir, 'layout.json'), JSON.stringify(j));
  total++;
  console.log(`${id}: ${j.single.length} single + ${j.half.length} half, zones pieces ${j.zonesPieces}, oracle turf ${j.hash.turf || '-'} zones ${j.hash.zones || '-'}`);
}
console.log(`layout.json: ${total} stages`);
