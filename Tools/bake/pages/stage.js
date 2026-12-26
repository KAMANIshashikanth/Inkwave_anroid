// Stage exporter (?stage=<id>&time=day|dusk&quality=low|medium|high): builds a stage's dressing exactly as main.js does
// (_buildWorldNow: prop kit → level with the props' colliders → murals → decor; then the Environment with the stage's
// theme for that time, and _applyNight) and exports what Unity draws around the level:
//   Resources/Stages/<id>/geo/<n>.bytes   one IWS1 mesh per scene mesh, in its object's local space (time-independent)
//   Resources/Stages/<id>/tex/<n>.png     textures + canvases (".lin" = linear data, else sRGB)
//   Resources/Stages/<id>/<time>.json     the scene: objects (name, path, TRS, mesh, material, instances, flags),
//                                         materials (three type + parameters, custom chunk tags, ShaderMaterial uniforms),
//                                         textures, lights, fog, exposure, the environment's theme + uniforms + animation
//                                         specs, the mural table
//   Resources/Stages/<id>/<time>.sky.bytes  the sky (dome + clouds) as a 6-face RGBE cubemap (+X −X +Y −Y +Z −Z,
//                                         three's cube camera conventions, faces as rendered); <time>.env.bytes the same for
//                                         the sky copy three's image-based light (PMREM) is made from (no sun disk)
//   Resources/Stages/<id>/deck.bytes      the sea's deck distance field (R16F; RG16F on marina stages: + the hull union)
//   Resources/Stages/<id>/<time>.clouds.bytes, <time>.far.bytes   marina only: the cloud panorama (RGBA16F) and the
//                                         far-reflection cube (RGBA16F, faces +x −x +y −y +z −z)
// IWS1 = IWK1's layout (Tools/bake/iwk.mjs) with 32-bit indices when flags & 2, colour in the Color channel (UNorm8×4)
// and any extra attribute in the next free TexCoord (named in the json).
import * as THREE from 'three';
import { PropKit } from '/reference/inkwave/src/world/props.js';
import { dressingFor } from '/reference/inkwave/src/world/dressing.js';
import { inMode, layoutFor } from '/reference/inkwave/src/world/variants.js';
import { MAP_LAYOUTS } from '/reference/inkwave/src/world/maps.js';
import { MAPS, mapTheme, PLAYER } from '/reference/inkwave/src/config.js';
import { Level } from '/reference/inkwave/src/world/level.js';
import { Decor } from '/reference/inkwave/src/world/decor.js';
import { Environment } from '/reference/inkwave/src/world/environment.js';
import { createMuralTexture } from '/reference/inkwave/src/world/murals.js';
import { G } from '/reference/inkwave/src/core/ctx.js';
import { save, savePng, done, fail } from './save.js';

const P = new URLSearchParams(location.search);
const id = P.get('stage') || 'tidewater', time = P.get('time') === 'dusk' ? 'dusk' : 'day', quality = P.get('quality') || 'low';
const skySize = +(P.get('sky') || 256);
const OUT = `Assets/_Game/Resources/Stages/${id}`;
const sleep = (ms) => new Promise((r) => setTimeout(r, ms));
// main.js _footprint
const footprint = (level) => level.blocks.filter((b) => (b.aligned || Math.abs(b.axes[1].y) > 0.9999) && b.aabbMax.y < 0.01 && b.aabbMax.y > -2.5 && b.aabbMin.y < -1)
  .map((b) => ({ minX: b.aabbMin.x, maxX: b.aabbMax.x, minZ: b.aabbMin.z, maxZ: b.aabbMax.z,
    ...(b.aligned ? {} : { cx: b.center.x, cz: b.center.z, hx: b.half.x, hz: b.half.z, ax: b.axes[0].x, az: b.axes[0].z }) }));

// ---- IWS1 writer
const VA = { Position: 0, Normal: 1, Color: 3, TexCoord0: 4 };
const F32 = 0, F16 = 1, UN8 = 2;
const _f = new Float32Array(1), _u = new Uint32Array(_f.buffer);
// RGBA half → Radiance RGBE (shared 8-bit exponent; alpha dropped — the sky / env cubes are opaque)
function toRGBE(src) {
  const n = src.length / 4, o = new Uint8Array(n * 4);
  for (let i = 0; i < n; i++) {
    const r = Math.max(0, fromHalf(src[i * 4])), g = Math.max(0, fromHalf(src[i * 4 + 1])), b = Math.max(0, fromHalf(src[i * 4 + 2]));
    const v = Math.max(r, g, b);
    if (!(v > 1e-32) || !Number.isFinite(v)) continue;   // black (E = 0)
    const e = Math.ceil(Math.log2(v) + 1e-12), k = 256 / 2 ** e;   // v / 2^e in (0.5, 1]
    o[i * 4] = Math.min(255, Math.floor(r * k)); o[i * 4 + 1] = Math.min(255, Math.floor(g * k)); o[i * 4 + 2] = Math.min(255, Math.floor(b * k)); o[i * 4 + 3] = e + 128;
  }
  return o;
}
function fromHalf(h) {
  const s = h & 0x8000 ? -1 : 1, e = (h >> 10) & 0x1f, m = h & 0x3ff;
  if (e === 0) return s * m * 2 ** -24;
  if (e === 31) return m ? NaN : s * Infinity;
  return s * (1 + m / 1024) * 2 ** (e - 15);
}
function toHalf(v) {
  _f[0] = v; const x = _u[0];
  const s = (x >>> 16) & 0x8000; let e = ((x >>> 23) & 0xff) - 127 + 15; let m = x & 0x7fffff;
  if (e >= 31) return s | 0x7c00;
  if (e <= 0) { if (e < -10) return s; m |= 0x800000; const sh = 14 - e; let h = m >> sh; if ((m >> (sh - 1)) & 1) h++; return s | h; }
  let h = s | (e << 10) | (m >> 13); if (m & 0x1000) h++; return h;
}
const comp = (a, i, d) => (d === 0 ? a.getX(i) : d === 1 ? a.getY(i) : d === 2 ? a.getZ(i) : a.getW(i));
function iws(g) {
  const A = g.attributes, n = A.position.count;
  const idx = g.index ? g.index.array : Uint32Array.from({ length: n }, (_, i) => i);
  const ch = [{ va: VA.Position, fmt: F32, dim: 3, a: A.position }];
  if (A.normal) ch.push({ va: VA.Normal, fmt: F16, dim: 4, a: A.normal });
  // colours: 8-bit unless a component goes past 1 — props.js 'glow' pieces multiply their vertex colour (up to ×6) so lamps
  // and lit signs pass the bloom threshold; those meshes keep half floats or the glow is clipped to white
  if (A.color) ch.push({ va: VA.Color, fmt: !A.color.normalized && Array.prototype.some.call(A.color.array, (v) => v > 1) ? F16 : UN8, dim: 4, a: A.color });
  if (A.uv) ch.push({ va: VA.TexCoord0, fmt: F32, dim: 2, a: A.uv });
  const extra = [];
  let tc = 5;
  for (const k of Object.keys(A).sort()) {
    if (['position', 'normal', 'color', 'uv'].includes(k)) continue;
    if (tc > 11) { console.warn('iws: too many attributes, dropped', k); continue; }
    const a = A[k];
    ch.push({ va: tc, fmt: F32, dim: a.itemSize, a });
    extra.push({ name: k, channel: tc - 4, dim: a.itemSize });   // TexCoord<channel>
    tc++;
  }
  const size = (c) => c.dim * (c.fmt === F32 ? 4 : c.fmt === F16 ? 2 : 1);
  const stride = ch.reduce((s, c) => s + size(c), 0);
  const wide = n > 65535, ni = idx.length;
  const idxBytes = ((ni * (wide ? 4 : 2)) + 3) & ~3, head = 24 + ch.length * 4;
  const buf = new ArrayBuffer(head + n * stride + idxBytes), dv = new DataView(buf);
  [73, 87, 83, 49].forEach((b, i) => dv.setUint8(i, b));   // 'IWS1'
  dv.setUint32(4, n, true); dv.setUint32(8, ni, true); dv.setUint32(12, wide ? 2 : 0, true); dv.setUint32(16, stride, true); dv.setUint32(20, ch.length, true);
  ch.forEach((c, k) => { dv.setUint8(24 + k * 4, c.va); dv.setUint8(25 + k * 4, c.fmt); dv.setUint8(26 + k * 4, c.dim); });
  let o = head;
  for (let i = 0; i < n; i++) for (const c of ch) {
    for (let d = 0; d < c.dim; d++) {
      const v = d < c.a.itemSize ? comp(c.a, i, d) : (c.va === VA.Color ? 1 : 0);
      if (c.fmt === F32) { dv.setFloat32(o, v, true); o += 4; }
      else if (c.fmt === F16) { dv.setUint16(o, toHalf(v), true); o += 2; }
      else { dv.setUint8(o, Math.max(0, Math.min(255, Math.round(v * 255)))); o += 1; }
    }
  }
  for (let i = 0; i < ni; i++) { if (wide) { dv.setUint32(o, idx[i], true); o += 4; } else { dv.setUint16(o, idx[i], true); o += 2; } }
  return { buf, verts: n, tris: ni / 3, extra };
}

// ---- textures
const texs = new Map();   // uuid → record
let texN = 0;
async function texRef(t) {
  if (!t) return null;
  if (texs.has(t.uuid)) return texs.get(t.uuid).file;
  const lin = t.colorSpace !== THREE.SRGBColorSpace;
  const rec = { file: `t${texN++}${lin ? '.lin' : ''}`, name: t.name || '', wrapS: t.wrapS, wrapT: t.wrapT, repeat: t.repeat.toArray(), offset: t.offset.toArray(), flipY: t.flipY, srgb: !lin };
  texs.set(t.uuid, rec);
  const img = t.image;
  let w, h, rgba, flip = false;
  if (t.isRenderTargetTexture || !img) { rec.file = null; rec.skipped = 'render target'; return null; }
  if (img.data) {
    if (!(img.data instanceof Uint8Array || img.data instanceof Uint8ClampedArray)) { rec.file = null; rec.skipped = 'data type ' + img.data.constructor.name; return null; }
    w = img.width; h = img.height; rgba = new Uint8Array(w * h * 4);
    const ch = img.data.length / (w * h);
    for (let i = 0; i < w * h; i++) for (let k = 0; k < 4; k++) rgba[i * 4 + k] = k < ch ? img.data[i * ch + k] : (k === 3 ? 255 : img.data[i * ch]);
    flip = !t.flipY;   // DataTexture row 0 = v 0 → bottom of the PNG
  } else {
    w = img.width; h = img.height;
    const cv = document.createElement('canvas'); cv.width = w; cv.height = h;
    const g = cv.getContext('2d'); g.drawImage(img, 0, 0);
    rgba = new Uint8Array(g.getImageData(0, 0, w, h).data.buffer);
    flip = !t.flipY;   // a canvas with flipY (three's default) already has v 1 at the top row
  }
  await savePng(`${OUT}/tex/${rec.file}.png`, w, h, rgba, flip);
  rec.size = [w, h];
  return rec.file;
}

// ---- values
const num = (v) => (typeof v === 'number' ? +v.toFixed(6) : v);
function val(v) {
  if (v == null) return v;
  if (typeof v === 'number' || typeof v === 'boolean' || typeof v === 'string') return num(v);
  if (v.isColor) return [num(v.r), num(v.g), num(v.b)];
  if (v.isVector2 || v.isVector3 || v.isVector4 || v.isQuaternion || v.isMatrix3 || v.isMatrix4) return v.toArray().map(num);
  if (Array.isArray(v)) return v.map(val);
  return undefined;
}
// team-coloured dressing (props.js _applyColors / decor.js setTeamColors): per cloth instance its team (-1 = own colour)
// and tint toward white
const clothRec = (r) => ({ team: r.team ?? -1, tint: num(r.tint || 0), color: val(r.color) });
async function uniformsOf(U) {
  const o = {};
  for (const k in U) {
    const v = U[k] && 'value' in U[k] ? U[k].value : U[k];
    if (v && v.isTexture) o[k] = { tex: await texRef(v) };
    else { const x = val(v); if (x !== undefined) o[k] = x; }
  }
  return o;
}

// ---- materials
const mats = new Map();
const defaultOBC = THREE.Material.prototype.onBeforeCompile;
async function matRef(m) {
  if (mats.has(m.uuid)) return mats.get(m.uuid).id;
  const d = { id: mats.size, type: m.type, name: m.name || '', side: m.side, transparent: m.transparent, opacity: num(m.opacity), alphaTest: num(m.alphaTest),
    depthWrite: m.depthWrite, depthTest: m.depthTest, vertexColors: m.vertexColors, toneMapped: m.toneMapped, fog: m.fog, blending: m.blending,
    alphaToCoverage: !!m.alphaToCoverage, polygonOffset: m.polygonOffset ? [m.polygonOffsetFactor, m.polygonOffsetUnits] : null, flatShading: !!m.flatShading };
  mats.set(m.uuid, d);
  for (const k of ['color', 'emissive', 'specularColor', 'sheenColor']) if (m[k]) d[k] = val(m[k]);
  for (const k of ['roughness', 'metalness', 'clearcoat', 'clearcoatRoughness', 'emissiveIntensity', 'envMapIntensity', 'transmission', 'ior', 'sheen', 'specularIntensity'])
    if (typeof m[k] === 'number') d[k] = num(m[k]);
  for (const k of ['map', 'emissiveMap', 'alphaMap', 'normalMap', 'roughnessMap', 'aoMap']) if (m[k]) d[k] = await texRef(m[k]);
  if (m.onBeforeCompile !== defaultOBC) d.custom = (m.customProgramCacheKey && m.customProgramCacheKey !== THREE.Material.prototype.customProgramCacheKey && m.customProgramCacheKey()) || 'custom';
  if (m.defines && Object.keys(m.defines).length) d.defineList = Object.keys(m.defines);
  if (m.isShaderMaterial) { d.uniforms = await uniformsOf(m.uniforms); d.lights = m.lights; }
  return d.id;
}

// ---- sky cubemaps into half-float cube targets, from the origin: the visible dome (+ its cloud layer) alone, and the
// environment's ENV_PASS copy that three's PMREM image-based light is made from (env._envScene)
function bakeSky(renderer, scene, env) {
  const hidden = [];
  scene.traverse((o) => { if ((o.isMesh || o.isPoints || o.isLine || o.isSprite) && o.visible && !isSky(o, env)) { o.visible = false; hidden.push(o); } });
  const fog = scene.fog; scene.fog = null;
  env.sky.position.set(0, 0, 0); env.sky.updateMatrixWorld(true);
  const out = bakeCube(renderer, scene);
  scene.fog = fog;
  for (const o of hidden) o.visible = true;
  return out;
}
function bakeCube(renderer, scene) {
  const rt = new THREE.WebGLCubeRenderTarget(skySize, { type: THREE.HalfFloatType, generateMipmaps: false });
  const cc = new THREE.CubeCamera(0.1, 4000, rt);
  const tm = renderer.toneMapping; renderer.toneMapping = THREE.NoToneMapping;
  cc.update(renderer, scene);
  renderer.toneMapping = tm;
  const N = skySize * skySize * 4, out = new Uint16Array(N * 6), tmp = new Uint16Array(N);
  for (let f = 0; f < 6; f++) { renderer.readRenderTargetPixels(rt, 0, 0, skySize, skySize, tmp, f); out.set(tmp, f * N); }
  rt.dispose();
  return toRGBE(out).buffer;   // (RGBE: half the APK space of RGBA half; StageEnvironment decodes it)
}
const isSky = (o, env) => { for (let p = o; p; p = p.parent) if (p === env.sky) return true; return false; };

try {
  for (const [fam, file, opt] of [['Titan One', 'TitanOne-latin.woff2', {}], ['Rubik', 'Rubik-latin.woff2', { weight: '400 900' }]]) {
    const ff = new FontFace(fam, `url(/reference/inkwave/assets/fonts/${file})`, opt); document.fonts.add(await ff.load());
  }
  const canvas = document.createElement('canvas'); canvas.width = 64; canvas.height = 64;
  const renderer = new THREE.WebGLRenderer({ canvas });
  renderer.toneMapping = THREE.NeutralToneMapping; renderer.toneMappingExposure = 0.94;
  G.renderer = renderer;
  G.settings = { quality };
  const scene = new THREE.Scene(); G.scene = scene;
  const murals = await createMuralTexture();
  // mode variants (variants.js): items in both Turf War and Zone Control go to the shared kit; `notIn: 'zones'` items to a
  // turf-only kit and `onlyIn: 'zones'` items to a zones-only kit, so their merged meshes come out as separate objects
  // (tagged notIn / onlyIn in the json; StageLoader skips the ones the built mode leaves out). The variant kits draw
  // with the shared kit's materials (one prop atlas).
  const kit = new PropKit(scene, { castShadow: true, quality });
  const kitT = new PropKit(scene, { castShadow: true, quality }), kitZ = new PropKit(scene, { castShadow: true, quality });
  kitT.group.name = 'props~turf'; kitZ.group.name = 'props~zones';
  for (const k of [kitT, kitZ]) { k.mat = kit.mat; k.atlas = kit.atlas; k.uTime = kit.uTime; }
  const colliders = [];
  for (const it of dressingFor(id)) {
    const t = inMode(it, 'turf'), z = inMode(it, 'zones');
    const k = t && z ? kit : t ? kitT : z ? kitZ : null;
    if (!k) continue;
    const r = k.add(it.type, it);
    if (t && r && r.colliders) colliders.push(...r.colliders);
  }
  kit.build(); kitT.build(); kitZ.build();
  const level = (G.level = new Level(layoutFor(MAP_LAYOUTS[id], 'turf'), colliders));
  murals.userData.setStage?.(id);
  const decor = new Decor(scene, level);
  const map = MAPS.find((m) => m.id === id);
  const theme = mapTheme(map, time);
  const env = (G.env = new Environment(renderer, scene, { bounds: level.bounds, theme, shadowSize: 1024, footprint: footprint(level), forceDeckField: quality === 'low' }));
  if (env.envMap) scene.environment = env.envMap;
  // main.js _applyNight
  const night = env.getSkyColors?.()?.night ?? 0;
  kit.setNight?.(night); decor.setNight?.(night);
  if (decor.bulbMat) decor.bulbMat.emissiveIntensity *= 1 + 3.2 * night;
  await document.fonts.ready; await sleep(300);   // the prop atlas redraws once its fonts load
  env.update(0, null);
  scene.updateMatrixWorld(true);
  console.log(`${id} ${time}: theme ${theme}, night ${night}`);

  // ---- objects
  const objects = [], geos = new Map(), geoAttrs = [];
  let tris = 0, bytes = 0;
  const path = (o) => { const a = []; for (let p = o; p && p !== scene; p = p.parent) a.unshift(p.name || p.type); return a.join('/'); };
  const visibleChain = (o) => { for (let p = o; p; p = p.parent) if (!p.visible) return false; return true; };
  const list = [];
  scene.traverse((o) => { if (o.isMesh || o.isPoints || o.isLine) list.push(o); });
  for (const o of list) {
    if (!o.isMesh) { console.warn('skipped', o.type, path(o)); continue; }
    if (isSky(o, env)) continue;   // baked into the sky cubemap
    if (!o.geometry.attributes.position || !o.geometry.attributes.position.count) { console.warn('skipped (empty geometry)', path(o)); continue; }
    if (o.isInstancedMesh && o.count === 0) { console.warn('skipped (no instances)', path(o)); continue; }   // draws nothing in three
    let gid = geos.get(o.geometry.uuid);
    if (gid == null) {
      const r = iws(o.geometry);
      gid = geoAttrs.length; geos.set(o.geometry.uuid, gid);
      await save(`${OUT}/geo/g${gid}.bytes`, r.buf);
      bytes += r.buf.byteLength;
      geoAttrs.push(r.extra);
    }
    const p = new THREE.Vector3(), q = new THREE.Quaternion(), s = new THREE.Vector3();
    o.matrixWorld.decompose(p, q, s);
    const ms = Array.isArray(o.material) ? o.material : [o.material];
    const rec = { name: o.name || '', path: path(o), geo: `g${gid}`, attrs: geoAttrs[gid], mat: [], pos: val(p), rot: val(q), scale: val(s),
      visible: visibleChain(o), castShadow: o.castShadow, receiveShadow: o.receiveShadow, renderOrder: o.renderOrder, frustumCulled: o.frustumCulled };
    for (const m of ms) rec.mat.push(await matRef(m));
    // mode variant objects (see the kits above) + their own cloth records (the shared kit's ride in `teams`)
    for (let p = o; p; p = p.parent) {
      if (p === kitT.group) { rec.notIn = 'zones'; if (o.userData?.cloth) rec.clothRecs = o.userData.recs.map(clothRec); break; }
      if (p === kitZ.group) { rec.onlyIn = 'zones'; if (o.userData?.cloth) rec.clothRecs = o.userData.recs.map(clothRec); break; }
    }
    if (o.geometry.groups && o.geometry.groups.length > 1) rec.groups = o.geometry.groups.flatMap((g) => [g.start, g.count, g.materialIndex]);
    const n = (o.geometry.index ? o.geometry.index.count : o.geometry.attributes.position.count) / 3;
    if (o.isInstancedMesh) {
      const M = new THREE.Matrix4(), W = new THREE.Matrix4();
      rec.instN = o.count; rec.inst = [];   // world matrices, 16 floats each (three column-major)
      // props.js spinners (update(): base × rotation about the local axis by time × speed + phase): the un-spun base
      // matrices, speed + phase per instance, and the axis — StageSpin turns them at runtime
      const spin = o.userData?.axis ? o.userData.recs : null;
      for (let i = 0; i < o.count; i++) {
        if (spin) M.copy(spin[i].base); else o.getMatrixAt(i, M);
        W.multiplyMatrices(o.matrixWorld, M); rec.inst.push(...W.toArray().map(num));
      }
      if (spin) { rec.spinAxis = o.userData.axis; rec.spin = spin.flatMap((r) => [r.speed, r.phase].map(num)); }
      if (o.instanceColor) rec.instanceColors = Array.from(o.instanceColor.array, num);
      // props.js blinking lamps (update(): colour × (lo + (hi − lo) × on) per instance): r, g, b (linear), rate, phase, lo, hi
      if (o.userData?.blink) rec.blink = o.userData.recs.flatMap((r) => [r.color.r, r.color.g, r.color.b, r.rate, r.phase, r.lo, r.hi].map(num));
      tris += n * o.count;
    } else tris += n;
    if (o.customDepthMaterial) rec.depthMat = await matRef(o.customDepthMaterial);
    objects.push(rec);
  }

  // ---- lights, fog, theme
  const lights = [];
  scene.traverse((o) => {
    if (!o.isLight) return;
    const L = { type: o.type, name: o.name, color: val(o.color), intensity: num(o.intensity), visible: o.visible };
    if (o.isDirectionalLight) { L.position = val(o.getWorldPosition(new THREE.Vector3())); L.target = val(o.target.getWorldPosition(new THREE.Vector3())); L.castShadow = o.castShadow; }
    if (o.isHemisphereLight) L.groundColor = val(o.groundColor);
    lights.push(L);
  });
  const T = Environment.THEMES[theme];
  const sky = bakeSky(renderer, scene, env);
  await save(`${OUT}/${time}.sky.bytes`, sky);
  if (env._envScene) await save(`${OUT}/${time}.env.bytes`, bakeCube(renderer, env._envScene));
  // the sea's deck distance field (environment.js _bakeDeckField, a render target): R = signed distance to the deck
  // union (m), G (marina stages only) = to the hull union, as half floats, row 0 = v 0
  let deckField = null;
  if (env._fieldRT) {
    const rt = env._fieldRT, w = rt.width, h = rt.height, px = new Uint16Array(w * h * 4), ch = env._marina ? 2 : 1;
    renderer.readRenderTargetPixels(rt, 0, 0, w, h, px);
    const r = new Uint16Array(w * h * ch);
    for (let i = 0; i < w * h; i++) for (let c = 0; c < ch; c++) r[i * ch + c] = px[i * 4 + c];
    await save(`${OUT}/deck.bytes`, r.buffer);
    deckField = { file: 'deck', w, h, channels: ch };
  }
  // marina stages: the cloud panorama the water reflects (environment.js _bakeClouds → _cloudRT, 2048 × 640, halved) and
  // the far-reflection cube (_bakeFarReflection → _farRT, 512², halved): GPU targets, so they are read back here
  let clouds = null, far = null;
  if (env._marina) {
    const half2 = (src, w, h) => {   // RGBA half, 2 × 2 box down
      const W = w >> 1, H = h >> 1, o = new Uint16Array(W * H * 4);
      for (let y = 0; y < H; y++) for (let x = 0; x < W; x++) for (let c = 0; c < 4; c++) {
        const a = (i, j) => fromHalf(src[((y * 2 + j) * w + x * 2 + i) * 4 + c]);
        o[(y * W + x) * 4 + c] = toHalf((a(0, 0) + a(1, 0) + a(0, 1) + a(1, 1)) / 4);
      }
      return o;
    };
    if (env._cloudRT) {
      const rt = env._cloudRT, w = rt.width, h = rt.height, px = new Uint16Array(w * h * 4);
      renderer.readRenderTargetPixels(rt, 0, 0, w, h, px);
      await save(`${OUT}/${time}.clouds.bytes`, half2(px, w, h).buffer);
      clouds = { file: `${time}.clouds`, w: w >> 1, h: h >> 1 };
    }
    if (env._farRT) {
      const n = env._farRT.width, N = n >> 1, face = new Uint16Array(n * n * 4), out = new Uint16Array(N * N * 4 * 6);
      for (let f = 0; f < 6; f++) { renderer.readRenderTargetPixels(env._farRT, 0, 0, n, n, face, f); out.set(half2(face, n, n), f * N * N * 4); }
      await save(`${OUT}/${time}.far.bytes`, out.buffer);
      far = { file: `${time}.far`, size: N };
    }
  }
  const pick = (a, keys) => (a ? a.map((x) => Object.fromEntries(keys.filter((k) => k in x).map((k) => [k, val(x[k])]))) : []);
  // environment.js waterHeightAt = WATER_Y + h(x, z, t) × amp(x, z): amp (the swell, calmer near the deck) read back per
  // fixed spot, so Unity only needs the three-sine h
  const swell = (x, z, t) => 0.45 * Math.sin(x * 0.11 + z * 0.047 + t * 0.95) + 0.35 * Math.sin(-x * 0.052 + z * 0.097 + t * 1.13 + 1.7) + 0.2 * Math.sin(x * 0.173 - z * 0.141 + t * 1.61 + 4.1);
  const ampAt = (x, z) => { let best = 0, amp = 0.16; for (let t = 0; t < 20; t += 0.37) { const h = swell(x, z, t); if (Math.abs(h) > best) { best = Math.abs(h); amp = (env.waterHeightAt(x, z, t) - PLAYER.waterY) / h; } } return num(amp); };
  const anim = {
    waterY: PLAYER.waterY,
    sailboats: pick(env.sailboats, ['a', 'w', 'd', 'phase', 's']).map((b) => ({ ...b, amp: ampAt(Math.cos(b.a) * b.d, Math.sin(b.a) * b.d) })),
    buoys: pick(env.buoys, ['x', 'z', 'phase', 's']).map((b) => ({ ...b, amp: ampAt(b.x, b.z) })),
    gulls: pick(env.gulls, ['a0', 'w', 'cx', 'cz', 'r', 'h', 's']),
    moored: (env.moored || []).map((m) => ({ name: m.mesh?.name, phase: num(m.phase), roll: num(m.roll), x: num(m.spec?.x), z: num(m.spec?.z), yaw: num(m.spec?.yaw ?? 0), amp: ampAt(m.spec?.x, m.spec?.z) })),
  };
  // team-coloured dressing (props.js _applyColors / decor.js setTeamColors): per cloth instance its team (-1 = own colour)
  // and tint toward white; the spawn pads in team order
  const teams = {
    bunting: (kit._flags || []).map(clothRec), banners: (kit._banners || []).map(clothRec),
    flags: (decor.flags || []).map((f) => f.team),
    pads: (decor.pads || []).map((p) => ({ team: p.team, pos: val(p.g.position) })), spawnBarrier: num(level.spawnBarrier ?? 0),
  };
  const out = {
    id, time, theme, quality, night: num(night), teams,
    exposure: renderer.toneMappingExposure, toneMapping: 'neutral', grade: val(env.grade) ?? env.grade ?? null,
    environmentIntensity: num(scene.environmentIntensity ?? 1),
    fog: scene.fog ? { color: val(scene.fog.color), near: num(scene.fog.near), far: num(scene.fog.far) } : null,
    background: scene.background && scene.background.isColor ? val(scene.background) : null,
    lights, themeDef: JSON.parse(JSON.stringify(T, (k, v) => (typeof v === 'number' ? num(v) : v))), envUniforms: await uniformsOf(env.U), anim,
    sky: { file: `${time}.sky`, size: skySize, format: 'rgba16f', faces: ['+x', '-x', '+y', '-y', '+z', '-z'] }, deckField, clouds, far,
    murals: { tex: await texRef(murals), table: murals.userData.murals ?? null },
    materials: [...mats.values()], textures: [...texs.values()], objects,
  };
  await save(`${OUT}/${time}.json`, JSON.stringify(out));
  console.log(`exported ${objects.length} objects, ${geoAttrs.length} meshes (${(bytes / 1048576).toFixed(1)} MB), ${mats.size} materials, ${texs.size} textures, ${tris | 0} tris, sky ${skySize}²`);
  done();
} catch (e) { fail(e); }
