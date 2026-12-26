// Lighting, sky, fog and post for a baked stage — the values environment.js setTheme + main.js leave on the renderer
// (sun, hemisphere sky fill, image-based light at scene.environmentIntensity, fog, sky dome, exposure), read from the
// stage bake (World/StageLoader.cs, Tools/bake/pages/stage.js).
//
// three → URP units: three's Lambert divides by π, URP's does not, so the sun's intensity is /π. URP's ambient term is
// SampleSH(n) × albedo, so the ambient probe must evaluate to three's diffuse irradiance / π: the hemisphere light
// (mix(ground, sky, 0.5 n.y + 0.5) × intensity / π — exactly the probe's constant + y terms) plus the image-based light
// (the ENV_PASS sky cube × environmentIntensity, cosine-convolved in L2 and / π, as three's PMREM irradiance). The
// coefficients are written in the basis SphericalHarmonicsL2.Evaluate uses (1, y, z, x, xy, yz, 3z²−1, xz, x²−y²):
// AddDirectionalLight is NOT used — a light of intensity 1 there evaluates to 2 straight on (a uniform sky came out
// ×1.88), which had every shade ~1.9× too bright (measured at dusk against the web, 2026-11-15). The same cube is the
// default reflection at reflectionIntensity = environmentIntensity.
// Cubes are baked in three space; Unity's world is three mirrored on Z, so the faces are rearranged on load (+Z ↔ −Z,
// every face flipped on the axis the mirror reverses).
// Post as renderer.js: UnrealBloom on the medium / high / ultra tiers, then the theme's grade + Khronos neutral tone
// mapping (StageGrade).
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Inkwave.World
{
    public static class StageEnvironment
    {
        public static Cubemap sky, env;
        // for the FX (FxSystem.setLighting = fx.setLighting(env.getSkyColors())) and FxHooks (env.seaState): three-space sun
        // direction, linear colours; marina = a sheltered basin stage (lockgate, halyard)
        public static Vector3 fxSunDir = new Vector3(-0.41f, 0.83f, -0.38f);
        public static Color fxSunCol = new Color(1, 0.93f, 0.84f), fxSky = new Color(0.42f, 0.62f, 0.95f), fxHorizon = new Color(0.42f, 0.62f, 0.95f), fxGround = new Color(0.5f, 0.46f, 0.42f);
        public static float fxSunIntensity = 3;
        public static bool marina;
        static Material skyMat;
        static GameObject volumeGo;
        static VolumeProfile profile;

        public static void apply(StageLoader.StageJ s, Light sun, Camera cam, bool shadows, bool bloom)
        {
            dispose();
            sky = loadCube($"Stages/{s.id}/{s.time}.sky", s.sky.size);
            env = loadCube($"Stages/{s.id}/{s.time}.env", s.sky.size) ?? sky;
            StageLoader.LightJ dl = null, hl = null;
            foreach (var L in s.lights) { if (L.type == "DirectionalLight") dl = L; if (L.type == "HemisphereLight") hl = L; }
            if (dl != null)
            {
                sun.type = LightType.Directional;
                sun.color = lin(dl.color).gamma;
                sun.intensity = dl.intensity / Mathf.PI;
                var dir = ThreeSpace.toUnity(new Vector3(dl.target[0] - dl.position[0], dl.target[1] - dl.position[1], dl.target[2] - dl.position[2]));
                sun.transform.rotation = Quaternion.LookRotation(dir.normalized);
            }
            sun.shadows = shadows ? LightShadows.Soft : LightShadows.None;
            if (dl != null) { fxSunCol = lin(dl.color); fxSunIntensity = dl.intensity; }
            if (hl != null && hl.groundColor != null && hl.groundColor.Length >= 3) fxGround = lin(hl.groundColor);
            var eu = s.envUniforms;
            if (eu != null)
            {
                if (eu.uSunDir != null && eu.uSunDir.Length >= 3) fxSunDir = new Vector3(eu.uSunDir[0], eu.uSunDir[1], eu.uSunDir[2]);
                if (eu.uSkyMid != null && eu.uSkyMid.Length >= 3) fxSky = lin(eu.uSkyMid);
                if (eu.uHorizon != null && eu.uHorizon.Length >= 3) fxHorizon = lin(eu.uHorizon);
            }
            marina = s.clouds != null && s.clouds.w > 0;
            // ambient + reflections
            float envK = s.environmentIntensity;
            RenderSettings.ambientMode = AmbientMode.Custom;
            RenderSettings.ambientProbe = ambientSH(env, s.sky.size, envK, hl);
            if (env != null)
            {
                RenderSettings.defaultReflectionMode = DefaultReflectionMode.Custom;
                RenderSettings.customReflectionTexture = env;
                RenderSettings.reflectionIntensity = envK;
            }
            // fog (three Fog: linear)
            RenderSettings.fog = s.fog != null && s.fog.color != null && s.fog.color.Length >= 3;
            if (RenderSettings.fog)
            {
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = lin(s.fog.color).gamma;
                RenderSettings.fogStartDistance = s.fog.near;
                RenderSettings.fogEndDistance = s.fog.far;
            }
            // sky
            if (sky != null)
            {
                skyMat = new Material(Shader.Find("Inkwave/Env/Sky"));
                skyMat.SetTexture("_Sky", sky);
                RenderSettings.skybox = skyMat;
                cam.clearFlags = CameraClearFlags.Skybox;
            }
            post(cam, s, bloom);
        }

        /** environment.js's shared uniforms as shader globals (same names: uSunDir, uZenith, …, three-space values),
         *  plus the sea's wave / foam textures and the deck distance field */
        public static void envGlobals(StageLoader.StageJ s, StageMaterials mats)
        {
            var u = s.envUniforms;
            if (u == null) return;
            void V(string n, float[] a) { if (a != null && a.Length >= 3) Shader.SetGlobalVector(n, new Vector4(a[0], a[1], a[2], a.Length > 3 ? a[3] : 0)); }
            V("uSunDir", u.uSunDir); V("uZenith", u.uZenith); V("uSkyMid", u.uSkyMid); V("uHorizon", u.uHorizon); V("uGround", u.uGround);
            V("uHorizonGlow", u.uHorizonGlow); V("uGlowColor", u.uGlowColor); V("uGlowParams", u.uGlowParams); V("uHaze", u.uHaze);
            V("uSeaDeep", u.uSeaDeep); V("uSeaShallow", u.uSeaShallow); V("uSeaCrest", u.uSeaCrest); V("uFoamColor", u.uFoamColor);
            V("uSunLight", u.uSunLight); V("uSeaAmbient", u.uSeaAmbient); V("uFoamRect", u.uFoamRect); V("uDeckFieldRect", u.uDeckFieldRect);
            V("uDeckFieldK", u.uDeckFieldK); V("uDeckBox", u.uDeckBox);
            // marina water (Sea.shader MARINA, Waterline.shader)
            V("uWetBox", u.uWetBox); V("uArena", u.uArena); V("uChannelCol", u.uChannelCol); V("uShadeCol", u.uShadeCol);
            V("uMarinaK", u.uMarinaK); V("uStripK", u.uStripK); V("uCloudParams", u.uCloudParams);
            Shader.SetGlobalFloat("uNight", u.uNight); Shader.SetGlobalFloat("uSunSpec", u.uSunSpec); Shader.SetGlobalFloat("uWaveStrength", u.uWaveStrength);
            var wave = mats.texture(u.uWaveTex?.tex); if (wave != null) Shader.SetGlobalTexture("uWaveTex", wave);
            var foam = mats.texture(u.uFoamTex?.tex); if (foam != null) Shader.SetGlobalTexture("uFoamTex", foam);
            // the stage's own textures (kept while the same stage + time stays up; another stage or time reloads them)
            string key = s.id + "/" + s.time;
            if (envKey != key)
            {
                envKey = key;
                foreach (var t in new Texture[] { deck, clouds, farCube }) if (t != null) Object.Destroy(t);
                deck = null; clouds = null; farCube = null;
                if (s.deckField != null && s.deckField.w > 0)
                {
                    int ch = Mathf.Max(1, s.deckField.channels);
                    var ta = Resources.Load<TextAsset>($"Stages/{s.id}/{s.deckField.file}");
                    if (ta != null && ta.bytes.Length == s.deckField.w * s.deckField.h * 2 * ch)
                    {
                        deck = new Texture2D(s.deckField.w, s.deckField.h, ch == 2 ? TextureFormat.RGHalf : TextureFormat.RHalf, false, true) { name = "deck-field", wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                        deck.SetPixelData(ta.bytes, 0);
                        deck.Apply(false, true);
                    }
                    if (ta != null) Resources.UnloadAsset(ta);
                }
                // marina: the cloud panorama (u wraps round the horizon, v clamps) and the far-reflection cube
                if (s.clouds != null && s.clouds.w > 0)
                {
                    var ta = Resources.Load<TextAsset>($"Stages/{s.id}/{s.clouds.file}");
                    if (ta != null && ta.bytes.Length == s.clouds.w * s.clouds.h * 8)
                    {
                        clouds = new Texture2D(s.clouds.w, s.clouds.h, TextureFormat.RGBAHalf, false, true) { name = "clouds", wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear };
                        clouds.SetPixelData(ta.bytes, 0);
                        clouds.Apply(false, true);
                    }
                    if (ta != null) Resources.UnloadAsset(ta);
                }
                if (s.far != null && s.far.size > 0) farCube = loadCube($"Stages/{s.id}/{s.far.file}", s.far.size);
            }
            if (deck != null) Shader.SetGlobalTexture("uDeckField", deck);
            if (clouds != null) Shader.SetGlobalTexture("uCloudTex", clouds);
            if (farCube != null) Shader.SetGlobalTexture("uFarCube", farCube);
            Shader.SetGlobalFloat("uFarOn", farCube != null && u.uFarOn > 0.5f ? 1 : 0);
            Shader.SetGlobalFloat("uReflOn", 0);   // the planar reflection (medium and up) turns it on per frame when it runs
        }
        static Texture2D deck, clouds;
        static Cubemap farCube;
        static string envKey;

        static Color lin(float[] c) => new Color(c[0], c[1], c[2], 1);

        // ---- cubes (RGBA half, faces +X −X +Y −Y +Z −Z in three's cube-camera layout)
        static Cubemap loadCube(string path, int n)
        {
            var ta = Resources.Load<TextAsset>(path);
            if (ta == null || n <= 0) return null;
            var b = ta.bytes;
            Resources.UnloadAsset(ta);
            int face = n * n * 4;
            // sky / env cubes are stored RGBE (shared exponent, 4 bytes a texel: half the APK space of RGBA half); decode
            // them to RGBA half here (alpha 1). Far cubes keep RGBA half (their alpha is coverage).
            if (b.Length == face * 6) b = rgbeToHalf(b);
            if (b.Length != face * 2 * 6) { Debug.LogWarning($"[inkwave] bad sky cube {path}"); return null; }
            var src = new ushort[face * 6];
            System.Buffer.BlockCopy(b, 0, src, 0, b.Length);
            var cube = new Cubemap(n, TextureFormat.RGBAHalf, true) { name = path, wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
            // Unity face ← (three face, flip): mirror z ⇒ +X/−X flip s, +Y/−Y flip t, +Z ← −Z and −Z ← +Z flipping s
            var map = new (CubemapFace f, int src, bool fs, bool ft)[]
            {
                (CubemapFace.PositiveX, 0, true, false), (CubemapFace.NegativeX, 1, true, false),
                (CubemapFace.PositiveY, 2, false, true), (CubemapFace.NegativeY, 3, false, true),
                (CubemapFace.PositiveZ, 5, true, false), (CubemapFace.NegativeZ, 4, true, false),
            };
            var dst = new ushort[face];
            foreach (var m in map)
            {
                int so = m.src * face;
                for (int t = 0; t < n; t++)
                    for (int s = 0; s < n; s++)
                    {
                        int ss = m.fs ? n - 1 - s : s, tt = m.ft ? n - 1 - t : t;
                        int d = (t * n + s) * 4, q = so + (tt * n + ss) * 4;
                        dst[d] = src[q]; dst[d + 1] = src[q + 1]; dst[d + 2] = src[q + 2]; dst[d + 3] = src[q + 3];
                    }
                cube.SetPixelData(dst, 0, m.f);
            }
            cube.Apply(true, true);
            src = null;
            // keep the three-layout data for the ambient projection
            lastData = b; lastN = n;
            return cube;
        }
        static byte[] lastData; static int lastN;

        // Radiance RGBE → RGBA half (Tools/bake/pages/stage.js toRGBE): value = (mantissa + 0.5) × 2^(E − 136), E = 0 → black
        static byte[] rgbeToHalf(byte[] b)
        {
            int n = b.Length / 4;
            var o = new byte[n * 8];
            ushort one = Mathf.FloatToHalf(1f);
            for (int i = 0; i < n; i++)
            {
                int e = b[i * 4 + 3];
                float f = e == 0 ? 0f : Mathf.Pow(2f, e - 136);
                for (int c = 0; c < 3; c++)
                {
                    ushort h = e == 0 ? (ushort)0 : Mathf.FloatToHalf((b[i * 4 + c] + 0.5f) * f);
                    o[i * 8 + c * 2] = (byte)h; o[i * 8 + c * 2 + 1] = (byte)(h >> 8);
                }
                o[i * 8 + 6] = (byte)one; o[i * 8 + 7] = (byte)(one >> 8);
            }
            return o;
        }

        // ---- ambient probe = three's diffuse irradiance / π: hemisphere light + the env cube × envK (see the header)
        static SphericalHarmonicsL2 ambientSH(Cubemap envCube, int n, float envK, StageLoader.LightJ hemi)
        {
            var sh = new SphericalHarmonicsL2();
            Color hs = hemi != null ? lin(hemi.color) * (hemi.intensity / Mathf.PI) : Color.black;
            Color hg = hemi != null && hemi.groundColor != null ? lin(hemi.groundColor) * (hemi.intensity / Mathf.PI) : Color.black;
            // three HemisphereLight: mix(ground, sky, 0.5 n.y + 0.5) — n.y is the same in Unity's mirrored world
            for (int c = 0; c < 3; c++) { sh[c, 0] += (hs[c] + hg[c]) * 0.5f; sh[c, 1] += (hs[c] - hg[c]) * 0.5f; }
            // env cube: L_k = Σ L(ω) Y_k(ω) dω in the real SH basis, then the clamped-cosine convolution / π folded into
            // Evaluate's unnormalised basis (A_l / π = 1, 2/3, 1/4; Y_k's constant once more)
            byte[] b = envCube != null ? lastData : null;
            if (b == null) return sh;
            var Lk = new double[3, 9];
            int N = lastN, step = Mathf.Max(1, N / 32), face = N * N * 4;
            for (int f = 0; f < 6; f++)
                for (int t = step / 2; t < N; t += step)
                    for (int s = step / 2; s < N; s += step)
                    {
                        float sc = 2f * (s + 0.5f) / N - 1f, tc = 2f * (t + 0.5f) / N - 1f;
                        Vector3 d3 = f switch
                        {
                            0 => new Vector3(1, -tc, -sc), 1 => new Vector3(-1, -tc, sc), 2 => new Vector3(sc, 1, tc),
                            3 => new Vector3(sc, -1, -tc), 4 => new Vector3(sc, -tc, 1), _ => new Vector3(-sc, -tc, -1),
                        };
                        float r2 = 1f + sc * sc + tc * tc;
                        float dw = 4f / (N * N) * step * step / (r2 * Mathf.Sqrt(r2));   // texel solid angle
                        Vector3 u = ThreeSpace.toUnity(d3.normalized);   // (the probe lives in Unity's world)
                        float x = u.x, y = u.y, z = u.z;
                        int q = (f * face + (t * N + s) * 4) * 2;
                        var L = new Color(Mathf.HalfToFloat(System.BitConverter.ToUInt16(b, q)), Mathf.HalfToFloat(System.BitConverter.ToUInt16(b, q + 2)),
                                          Mathf.HalfToFloat(System.BitConverter.ToUInt16(b, q + 4))) * envK;
                        // real SH basis (Evaluate's order: 1, y, z, x, xy, yz, 3z²−1, xz, x²−y²)
                        double[] Y = { SH_Y[0], SH_Y[1] * y, SH_Y[2] * z, SH_Y[3] * x, SH_Y[4] * x * y, SH_Y[5] * y * z, SH_Y[6] * (3 * z * z - 1), SH_Y[7] * x * z, SH_Y[8] * (x * x - y * y) };
                        for (int c = 0; c < 3; c++) for (int k = 0; k < 9; k++) Lk[c, k] += L[c] * Y[k] * dw;
                    }
            for (int c = 0; c < 3; c++) for (int k = 0; k < 9; k++) sh[c, k] += (float)(SH_A[k] * SH_Y[k] * Lk[c, k]);
            return sh;
        }
        // real SH normalisation constants per coefficient, and the clamped-cosine convolution / π per band (A_l / π)
        static readonly double[] SH_Y = { 0.282095, 0.488603, 0.488603, 0.488603, 1.092548, 1.092548, 0.315392, 1.092548, 0.546274 };
        static readonly double[] SH_A = { 1.0, 2.0 / 3, 2.0 / 3, 2.0 / 3, 0.25, 0.25, 0.25, 0.25, 0.25 };

        // ---- post
        // URP's own post stays OFF: its uber pass ends with the linear → sRGB conversion when it believes it is last, so
        // the grade pass after it would encode twice (crushed, over-saturated image). Bloom + grade are the whole stack.
        static void post(Camera cam, StageLoader.StageJ s, bool bloom)
        {
            var cd = cam.GetUniversalAdditionalCameraData();
            if (cd != null) cd.renderPostProcessing = false;
            StageGrade.apply(s, bloom);
        }

        public static void dispose()
        {
            StageGrade.dispose();
            MarinaReflection.dispose();
            if (volumeGo != null) Object.Destroy(volumeGo);
            if (profile != null) Object.Destroy(profile);
            if (skyMat != null) Object.Destroy(skyMat);
            if (sky != null && sky != env) Object.Destroy(sky);
            if (env != null) Object.Destroy(env);
            foreach (var t in new Texture[] { deck, clouds, farCube }) if (t != null) Object.Destroy(t);
            deck = null; clouds = null; farCube = null; envKey = null;
            sky = env = null; skyMat = null; volumeGo = null; profile = null; lastData = null;
        }
    }
}
