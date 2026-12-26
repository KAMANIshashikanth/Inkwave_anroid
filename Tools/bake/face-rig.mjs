// Bakes the squidkid face rig constants (src/game/character-face.js FACE_SHADER) to Resources/Kid/face.json: the two eye
// frames (centre C, rotation M and its inverse Mi, three Matrix3 elements column-major), the lid constants, the mouth frame
// (centre, up, forward, half width) and the face bones. Game/CharacterGeo.cs turns the skin mesh's per-vertex aFace weights
// into blend shapes with them (the web deforms the lids / mouth in the skin vertex shader before skinning; Unity's vertex
// shader only sees skinned positions, so the same deformation is baked as blend shapes — plan Task 18).
//
// usage: node --import ./Tools/bake/register.mjs Tools/bake/face-rig.mjs
import fs from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';

const ROOT = path.resolve(import.meta.dirname, '..', '..');
const REF = path.resolve(process.env.INKWAVE_REF || path.join(ROOT, 'reference', 'inkwave'));
const imp = (p) => import(pathToFileURL(path.join(REF, 'src', p)).href);
const { G } = await imp('core/ctx.js');
G.settings = { quality: 'low' };
const { FACE_SHADER: S, EYEB } = await imp('game/character-face.js');
const r6 = (x) => +(+x).toFixed(7);
const v = (p) => [r6(p.x), r6(p.y), r6(p.z)];
const out = {
  eyeC: S.eyeC.map(v).flat(), eyeM: S.eyeM.map((m) => m.elements.map(r6)).flat(), eyeMi: S.eyeMi.map((m) => m.elements.map(r6)).flat(),
  ap: [S.ap.x, S.ap.y, S.ap.z, S.ap.w].map(r6), lid: [S.lid.x, S.lid.y, S.lid.z, S.lid.w].map(r6), eyeR: v(S.eyeR), iris: r6(S.iris), rest: r6(S.rest ?? 0),
  mouthC: v(S.mouthC), mouthU: v(S.mouthU), mouthF: v(S.mouthF), mouthHW: r6(S.mouthHW), mouthEl: r6(S.mouthEl), mouthAz: r6(S.mouthAz),
  boneHead: S.bones.head, boneEyeL: S.bones.eyeL, boneEyeR: S.bones.eyeR, eyeb: Object.fromEntries(Object.entries(EYEB).filter(([, x]) => typeof x === 'number').map(([k, x]) => [k, r6(x)])),
};
const file = path.join(ROOT, 'Assets', '_Game', 'Resources', 'Kid', 'face.json');
fs.writeFileSync(file, JSON.stringify(out));
console.log('face rig →', path.relative(ROOT, file), JSON.stringify(out).length, 'bytes; eyeC', out.eyeC, 'mouthC', out.mouthC, 'hw', out.mouthHW, 'lid', out.lid);
