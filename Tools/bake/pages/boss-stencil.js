// Boss stencil atlas bake (src/boss/bossMats.js makeStencilTexture): the 1024² alpha atlas — side-wall logo, container
// code, LIVE CARGO placard (r = pictogram), sprayed warning — drawn by the web's own canvas code once its fonts load,
// saved as Resources/Boss/stencil.png (linear data; row 0 = the canvas top, i.e. three's flipY = true → v up).
//   node Tools/bake/browser.mjs boss-stencil
import { savePng, done, fail } from './save.js';
try {
  const { makeStencilTexture } = await import('/reference/inkwave/src/boss/bossMats.js');
  const st = makeStencilTexture();
  await st.ready; await document.fonts.ready;
  const cv = st.tex.image, g = cv.getContext('2d');
  const px = g.getImageData(0, 0, cv.width, cv.height).data;
  await savePng('Assets/_Game/Resources/Boss/stencil.png', cv.width, cv.height, new Uint8Array(px.buffer, px.byteOffset, px.byteLength), false);
  console.log(`stencil ${cv.width}×${cv.height}`);
  done();
} catch (e) { fail(e); }
