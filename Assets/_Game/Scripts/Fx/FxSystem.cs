// Port of src/fx/fx.js — ink particle FX. Pooled, allocation-free per frame.
//
// Pools (as the JS): glossy droplets (sphere impostors stretched along velocity, 2 tris; matte mode for dust grains),
// soft puffs (billboards, alpha: mist / storm cloud / feather / squid ghost / dust), glows (billboards, additive HDR so
// the bright ones bloom: soft glow / star glint / bubble / halo ring), rings (normal-aligned decal quads: ink shockwave,
// ripple, splash disc, bomb danger ring, super-jump target, dust ring, splat blot, thin shockwave), shells (displaced ink
// spheres), beams (geysers + immediate light pillars), motes (GPU dust around the camera).
//
// Drawing: the quad pools (droplets, puffs, glows, rings) each fill ONE dynamic mesh with 4 vertices per particle that
// carry the instance attributes, drawn with Graphics.RenderMesh — one draw call per pool, no structured buffers (many
// Mali GLES drivers have no vertex-stage SSBOs). Shells and beams are real meshes drawn with RenderMeshInstanced
// (per-instance property-block arrays). Every position is THREE SPACE; the shaders (Shaders/Fx/Fx*.shader) convert.
// Colours: callers pass sRGB Colors (G.teamColors, hex()); they are converted to linear on the way in, as three.js does.
//
// Contract API (FxStubs.cs): burst · drop · ring · explosion · splatted · wake · muzzle · spawnFlash · rain · beepPulse ·
// dangerRing · waterPlop · mark · chargeGlow · chargeFull · glint · bombTrail · bounceSplash · mist · superJumpLand ·
// superJumpTrail · climbDrip. The VFX-stream recipes fxHooks.js calls (footstep, land, hitSplash, shotTrail, …) are
// public methods here; FxHooks.cs drives them from the event bus and per-frame polling.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class FxSystem : Fx
    {
        const float TAU = Mathf.PI * 2;
        static readonly Vector3 UP = new Vector3(0, 1, 0);
        // droplet flags
        const int F_PAINT = 1, F_RING = 2, F_NOCOL = 4, F_QUIET = 8, F_MATTE = 16;
        // glow kinds (encoded as kind * 10 + core in the shader)
        const float G_SOFT = 0, G_STAR = 10, G_BUBBLE = 20, G_HALO = 30;
        // puff kinds
        const int P_MIST = 0, P_CLOUD = 1, P_FEATHER = 2, P_GHOST = 3, P_DUST = 4;
        // ring styles
        public const int R_WAVE = 0, R_RIPPLE = 1, R_DISC = 2, R_DANGER = 3, R_TARGET = 4, R_DUST = 5, R_BLOT = 6, R_THIN = 7;
        // scheduler ops (delayed parts of multi-stage effects)
        const int OP_RING = 1, OP_CROWN = 2, OP_DUSTRING = 3;
        static float easeOut(float t) => 1 - (1 - t) * (1 - t) * (1 - t);

        static readonly Color WHITE = new Color(1, 1, 1, 1);
        static readonly Color DUST = hex("#b8a98f").linear, GRAIN = hex("#b9ae9c").linear, FOAM = hex("#eef9ff").linear,
            WATER = hex("#bfe9ff").linear, FEATHER = hex("#f3f0e8").linear;

        public readonly float q;            // QUALITY.particles (≥ 0.25)
        public float waterY = PLAYER.waterY, gravity = 17;
        public bool paintEffects = true;    // explosion / splatted / flick droplets may leave paint via onDropletLand
        public bool motesVisible = true;
        public Camera cam;                  // the game camera (the planar reflection camera never draws the FX)
        // droplet landings: point / normal / LINEAR colour / size
        public System.Action<Vector3, Vector3, Color, float> onDropletLand, onSpeck;
        // ripple in the ink surface (paint.ripple): pos, amp, wavelength, speed, life
        public System.Action<Vector3, float, float, float, float> onRipple;

        readonly int maxChecks;
        int _checks;
        float _dt = 1 / 60f, _time;
        int _recycle;
        Vector3 _camPos => G.camPos;
        // lighting used by the droplet impostors + shells (defaults ≈ 'day'; setLighting on a stage / time change)
        Vector3 sunDir = new Vector3(-0.41f, 0.83f, -0.38f).normalized;
        Color sunCol = new Color(1.0f, 0.93f, 0.84f), skyCol = new Color(0.42f, 0.62f, 0.95f), groundCol = new Color(0.5f, 0.46f, 0.42f);
        Color moteCol = new Color(1.0f, 0.94f, 0.8f) * 0.9f;
        readonly Hit _hit = new Hit();

        // own random stream (gameplay random() is left untouched)
        uint _rs = 0x9E3779B9u;
        float rand() { _rs ^= _rs << 13; _rs ^= _rs >> 17; _rs ^= _rs << 5; return (_rs >> 8) * (1f / 16777216f); }
        static Color lin(Color c) => c.linear;

        public FxSystem(QualityDef quality)
        {
            q = Mathf.Max(0.25f, quality != null ? quality.particles : 1);
            maxChecks = Mathf.RoundToInt(1100 * q);
            initDrops(Mathf.RoundToInt(2600 * q));
            initSprites(Mathf.RoundToInt(520 * q), Mathf.RoundToInt(300 * q));
            initRings(Mathf.RoundToInt(300 * q));
            initShells(32);
            initBeams(10);
            initMotes(Mathf.RoundToInt(300 * q));
            pushLighting();
        }

        bool _near(Vector3 pos, float d) => (_camPos - pos).sqrMagnitude < d * d;

        // ------------------------------------------------------------------ geometry helpers
        // Random unit vector in a cone of half-angle maxAngle around axis n (n must be normalised).
        Vector3 coneDir(Vector3 n, float maxAngle)
        {
            float cosMax = Mathf.Cos(maxAngle);
            float z = 1 - rand() * (1 - cosMax);
            float r = Mathf.Sqrt(Mathf.Max(0, 1 - z * z));
            float phi = rand() * TAU;
            var tA = Mathf.Abs(n.y) < 0.95f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
            tA = Vector3.Cross(tA, n).normalized;
            var tB = Vector3.Cross(n, tA);
            return n * z + tA * (r * Mathf.Cos(phi)) + tB * (r * Mathf.Sin(phi));
        }
        Vector3 randSphere()
        {
            float z = rand() * 2 - 1, r = Mathf.Sqrt(1 - z * z), p = rand() * TAU;
            return new Vector3(r * Mathf.Cos(p), z, r * Mathf.Sin(p));
        }
        // two unit vectors perpendicular to n
        static void basis(Vector3 n, out Vector3 t, out Vector3 b)
        {
            t = Mathf.Abs(n.y) < 0.95f ? new Vector3(0, 1, 0) : new Vector3(1, 0, 0);
            t = Vector3.Cross(t, n).normalized;
            b = Vector3.Cross(n, t);
        }
        Vector3 toCam(Vector3 pos) => (_camPos - pos).normalized;

        bool collide(Vector3 from, Vector3 to, out Vector3 point, out Vector3 normal)
        {
            point = normal = default;
            var P = G.physics;
            if (P == null) return false;
            var h = P.segment(from, to, _hit, true);
            if (h == null || !h.hit) return false;
            point = h.point; normal = h.normal;
            return true;
        }

        // ------------------------------------------------------------------ the GPU side of a quad pool
        sealed class QuadPool
        {
            const MeshUpdateFlags F = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontResetBoneBounds | MeshUpdateFlags.DontNotifyMeshUsers | MeshUpdateFlags.DontRecalculateBounds;
            static readonly Bounds BIG = new Bounds(Vector3.zero, Vector3.one * 20000);
            public readonly Mesh mesh; public readonly float[] v; public readonly int fpv, cap; public readonly Material mat;
            public int n; bool dirty;
            public QuadPool(string name, int cap, int nAttr, float corner, Material mat)
            {
                this.cap = cap; this.mat = mat;
                fpv = 3 + nAttr * 4;
                mesh = new Mesh { name = name };
                mesh.MarkDynamic();
                var layout = new VertexAttributeDescriptor[1 + nAttr];
                layout[0] = new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3);
                for (int k = 0; k < nAttr; k++) layout[1 + k] = new VertexAttributeDescriptor(VertexAttribute.TexCoord0 + k, VertexAttributeFormat.Float32, 4);
                mesh.SetVertexBufferParams(cap * 4, layout);
                bool small = cap * 4 <= 65535;
                mesh.SetIndexBufferParams(cap * 6, small ? IndexFormat.UInt16 : IndexFormat.UInt32);
                if (small)
                {
                    var idx = new ushort[cap * 6];
                    for (int i = 0; i < cap; i++) { int b = i * 4, o = i * 6; idx[o] = (ushort)b; idx[o + 1] = (ushort)(b + 1); idx[o + 2] = (ushort)(b + 2); idx[o + 3] = (ushort)b; idx[o + 4] = (ushort)(b + 2); idx[o + 5] = (ushort)(b + 3); }
                    mesh.SetIndexBufferData(idx, 0, 0, idx.Length, F);
                }
                else
                {
                    var idx = new int[cap * 6];
                    for (int i = 0; i < cap; i++) { int b = i * 4, o = i * 6; idx[o] = b; idx[o + 1] = b + 1; idx[o + 2] = b + 2; idx[o + 3] = b; idx[o + 4] = b + 2; idx[o + 5] = b + 3; }
                    mesh.SetIndexBufferData(idx, 0, 0, idx.Length, F);
                }
                mesh.subMeshCount = 1;
                mesh.SetSubMesh(0, new SubMeshDescriptor(0, 6) { bounds = BIG, vertexCount = 4 }, F);
                mesh.bounds = BIG;
                v = new float[cap * 4 * fpv];
                // corners never change: −c..c (the JS quad −0.5..0.5, ×2 for droplets and rings)
                for (int i = 0; i < cap; i++)
                    for (int c = 0; c < 4; c++)
                    {
                        int o = (i * 4 + c) * fpv;
                        v[o] = (c == 0 || c == 3) ? -corner : corner;
                        v[o + 1] = (c < 2) ? -corner : corner;
                    }
                mesh.SetVertexBufferData(v, 0, 0, v.Length, 0, F);
            }
            // attribute k (TEXCOORDk) of instance i, written into its 4 vertices
            public void set(int i, int k, float x, float y, float z, float w)
            {
                int o = i * 4 * fpv + 3 + k * 4;
                for (int c = 0; c < 4; c++, o += fpv) { v[o] = x; v[o + 1] = y; v[o + 2] = z; v[o + 3] = w; }
            }
            public void commit(int count) { n = count; dirty = true; }
            public void draw(Camera cam)
            {
                if (n <= 0) return;
                if (dirty)
                {
                    dirty = false;
                    mesh.SetVertexBufferData(v, 0, 0, n * 4 * fpv, 0, F);
                    mesh.SetSubMesh(0, new SubMeshDescriptor(0, n * 6) { bounds = BIG, vertexCount = n * 4 }, F);
                }
                var rp = new RenderParams(mat) { worldBounds = BIG, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, camera = cam };
                Graphics.RenderMesh(rp, mesh, 0, Matrix4x4.identity);
            }
            public void dispose() { Object.Destroy(mesh); Object.Destroy(mat); }
        }

        static Material mat(string shader)
        {
            var s = Shader.Find(shader);
            if (s == null) { Debug.LogWarning("[fx] missing shader " + shader); s = Shader.Find("Universal Render Pipeline/Unlit"); }
            return new Material(s) { name = shader, enableInstancing = true };
        }

        // ------------------------------------------------------------------ droplets (velocity-stretched glossy sphere impostors)
        int dCap, dN;
        float[] dP, dV, dC, dK, dA;   // position, velocity, colour, last collision-checked point; size, age, life, grav, stretch, seed, -, flags
        QuadPool dPool;

        void initDrops(int cap)
        {
            dCap = cap; dN = 0;
            dP = new float[cap * 3]; dV = new float[cap * 3]; dC = new float[cap * 3]; dK = new float[cap * 3]; dA = new float[cap * 8];
            dPool = new QuadPool("FX_Droplets", cap, 3, 1, mat("Inkwave/Fx/Droplet"));
        }

        // flags: 1 paint, 2 ripple ring on land, 4 no-collide, 8 quiet landing (no blot / beads), 16 matte (dust grain)
        int spawnDrop(float px, float py, float pz, float vx, float vy, float vz, Color col, float size, float life, float grav, float stretch, int flags)
        {
            int i;
            if (dN < dCap) i = dN++;
            else { i = _recycle % dCap; _recycle += 7; }
            int i3 = i * 3, i8 = i * 8;
            dP[i3] = px; dP[i3 + 1] = py; dP[i3 + 2] = pz;
            dK[i3] = px; dK[i3 + 1] = py; dK[i3 + 2] = pz;
            dV[i3] = vx; dV[i3 + 1] = vy; dV[i3 + 2] = vz;
            dC[i3] = col.r; dC[i3 + 1] = col.g; dC[i3 + 2] = col.b;
            var A = dA;
            A[i8] = size; A[i8 + 1] = 0; A[i8 + 2] = life; A[i8 + 3] = grav; A[i8 + 4] = stretch; A[i8 + 5] = rand(); A[i8 + 6] = 0; A[i8 + 7] = flags;
            return i;
        }
        void killDrop(int i)
        {
            int last = --dN;
            if (i != last)
            {
                System.Array.Copy(dP, last * 3, dP, i * 3, 3);
                System.Array.Copy(dV, last * 3, dV, i * 3, 3);
                System.Array.Copy(dC, last * 3, dC, i * 3, 3);
                System.Array.Copy(dK, last * 3, dK, i * 3, 3);
                System.Array.Copy(dA, last * 8, dA, i * 8, 8);
            }
        }
        // Ripple through the ink surface (the level shader draws it — FxHooks wires onRipple to paint.ripple); without a
        // paint system a soft ring decal stands in.
        void ripple(Vector3 pos, float amp, float wavelength, float speed, float life, Vector3 normal, Color col, bool hasCol)
        {
            if (onRipple != null) { onRipple(pos, amp, wavelength, speed, life); return; }
            if (hasCol) ringRaw(pos, normal, col, speed * life * 0.8f + 0.1f, life * 0.7f, R_RIPPLE, 0.45f, 1);
        }
        // Droplet hit something. Ink stays where it lands: paint droplets become real splats (onDropletLand), the rest
        // leave a speck of ink (onSpeck, GPU-only micro splat) and a ripple; heavy drops kick up a couple of beads.
        void landDrop(int i, float px, float py, float pz, float nx, float ny, float nz, bool water)
        {
            int i3 = i * 3, i8 = i * 8;
            float size = dA[i8]; int flags = (int)dA[i8 + 7];
            var c = new Color(dC[i3], dC[i3 + 1], dC[i3 + 2], 1);
            if (water)
            {
                if ((flags & (F_MATTE | F_QUIET)) != 0) return;
                ringRaw(new Vector3(px, waterY + 0.01f, pz), UP, Color.Lerp(c, WHITE, 0.55f), 0.18f + size * 2.5f, 0.45f, R_RIPPLE, 0.7f, 1);
                return;
            }
            var p = new Vector3(px, py, pz); var n = new Vector3(nx, ny, nz);
            if ((flags & F_PAINT) != 0 && onDropletLand != null) onDropletLand(p, n, c, size);
            else if (onSpeck != null && (flags & F_MATTE) == 0 && size > 0.012f && _near(p, 26)) onSpeck(p, n, c, size);
            if ((flags & F_MATTE) != 0) return;
            if ((flags & F_PAINT) == 0 && ((flags & F_RING) != 0 || size > 0.03f)) ripple(p, 0.0016f + size * 0.05f, 0.07f + size * 0.5f, 0.75f, 0.42f, n, c, (flags & F_RING) != 0);
            if ((flags & F_QUIET) != 0) return;
            if (onSpeck == null && (flags & F_PAINT) == 0) ringRaw(p, n, c, size * 2.3f + 0.03f, 0.2f + size * 0.6f, R_DISC, 0.95f, 1);
            if (size > 0.075f && dN < dCap - 8 && rand() < 0.6f)
            {
                int k = 1 + (rand() < 0.5f ? 1 : 0);
                while (k-- > 0)
                {
                    var d = coneDir(n, 1.15f);
                    float sp = 1.3f + rand() * 1.9f;
                    spawnDrop(px + nx * 0.03f, py + ny * 0.03f, pz + nz * 0.03f, d.x * sp, d.y * sp, d.z * sp, c, size * 0.3f, 0.45f, 1, 1, F_NOCOL);
                }
            }
        }

        void updateDrops(float dt)
        {
            var P = dP; var Vv = dV; var A = dA; var K = dK;
            float g = gravity, wy = waterY;
            for (int i = 0; i < dN; i++)
            {
                int i3 = i * 3, i8 = i * 8;
                A[i8 + 1] += dt;
                if (A[i8 + 1] >= A[i8 + 2]) { killDrop(i); i--; continue; }
                float drag = 1 - 0.35f * dt;
                Vv[i3] *= drag; Vv[i3 + 2] *= drag;
                Vv[i3 + 1] = Vv[i3 + 1] * drag - g * A[i8 + 3] * dt;
                float ox = P[i3], oy = P[i3 + 1], oz = P[i3 + 2];
                float nx = ox + Vv[i3] * dt, ny = oy + Vv[i3 + 1] * dt, nz = oz + Vv[i3 + 2] * dt;
                P[i3] = nx; P[i3 + 1] = ny; P[i3 + 2] = nz;
                int flags = (int)A[i8 + 7];
                if ((flags & F_NOCOL) == 0 && _checks < maxChecks)
                {
                    _checks++;
                    var from = new Vector3(K[i3], K[i3 + 1], K[i3 + 2]);
                    K[i3] = nx; K[i3 + 1] = ny; K[i3 + 2] = nz;
                    if (collide(from, new Vector3(nx, ny, nz), out var hp, out var hn))
                    {
                        landDrop(i, hp.x, hp.y, hp.z, hn.x, hn.y, hn.z, false);
                        killDrop(i); i--; continue;
                    }
                }
                else if ((flags & F_NOCOL) != 0) { K[i3] = nx; K[i3 + 1] = ny; K[i3 + 2] = nz; }
                if (oy >= wy && ny < wy)
                {
                    float t = (oy - wy) / Mathf.Max(1e-5f, oy - ny);
                    landDrop(i, ox + (nx - ox) * t, wy, oz + (nz - oz) * t, 0, 1, 0, true);
                    killDrop(i); i--; continue;
                }
            }
            // --- instance attributes ---
            var Q = dPool;
            for (int i = 0; i < dN; i++)
            {
                int i3 = i * 3, i8 = i * 8;
                float size = A[i8], age = A[i8 + 1], life = A[i8 + 2];
                float vx = Vv[i3], vy = Vv[i3 + 1], vz = Vv[i3 + 2];
                float sp = Mathf.Sqrt(vx * vx + vy * vy + vz * vz);
                float st = A[i8 + 4];
                float stretch = 1 + Mathf.Min(sp * 0.062f * st, 2.3f * st);
                stretch *= 1 + 0.14f * Mathf.Sin(age * 38 + A[i8 + 5] * 20) * Mathf.Min(1, age * 6);
                float grow = Mathf.Min(1, age * 22 + 0.35f);
                float fade = Mathf.Min(1, (life - age) / 0.12f);
                Q.set(i, 0, P[i3], P[i3 + 1], P[i3 + 2], size * grow * fade);
                Q.set(i, 1, vx, vy, vz, Mathf.Max(1, stretch));
                Q.set(i, 2, dC[i3], dC[i3 + 1], dC[i3 + 2], (((int)A[i8 + 7]) & F_MATTE) != 0 ? 0 : 1);
            }
            Q.commit(dN);
        }

        // ------------------------------------------------------------------ sprites (puffs = alpha, glows = additive)
        sealed class SpritePool
        {
            public int cap, n; public QuadPool gpu;
            public float[] P, V, C, X;   // X: size0, size1, age, life, alpha, rot, rotVel, drag, buoy, kind, fadeIn, seed, wobble, fadeOut
        }
        SpritePool puffs, glows;

        void initSprites(int capPuff, int capGlow)
        {
            SpritePool mk(int cap, string shader, string name) => new SpritePool
            {
                cap = cap, gpu = new QuadPool(name, cap, 3, 0.5f, mat(shader)),
                P = new float[cap * 3], V = new float[cap * 3], C = new float[cap * 3], X = new float[cap * 14],
            };
            puffs = mk(capPuff, "Inkwave/Fx/Puff", "FX_Puffs");
            glows = mk(capGlow, "Inkwave/Fx/Glow", "FX_Glows");
        }
        void sprite(SpritePool pool, float px, float py, float pz, float vx, float vy, float vz, Color col, float size0, float size1, float life, float alpha,
            float drag = 2.2f, float buoy = 0, float kind = 0, float fadeIn = 0.08f, float spin = 1.2f, float wobble = 0, float fadeOut = 0)
        {
            int i;
            if (pool.n < pool.cap) i = pool.n++; else i = Mathf.Min(pool.cap - 1, (int)(rand() * pool.cap));
            int i3 = i * 3, x = i * 14;
            pool.P[i3] = px; pool.P[i3 + 1] = py; pool.P[i3 + 2] = pz;
            pool.V[i3] = vx; pool.V[i3 + 1] = vy; pool.V[i3 + 2] = vz;
            pool.C[i3] = col.r; pool.C[i3 + 1] = col.g; pool.C[i3 + 2] = col.b;
            var X = pool.X;
            X[x] = size0; X[x + 1] = size1; X[x + 2] = 0; X[x + 3] = life; X[x + 4] = alpha;
            X[x + 5] = pool == puffs && kind == P_GHOST ? 0 : rand() * TAU; X[x + 6] = (rand() - 0.5f) * spin; X[x + 7] = drag; X[x + 8] = buoy;
            X[x + 9] = kind; X[x + 10] = fadeIn; X[x + 11] = rand(); X[x + 12] = wobble; X[x + 13] = fadeOut;
        }
        void updateSprites(SpritePool pool, float dt, bool additive)
        {
            var P = pool.P; var Vv = pool.V; var C = pool.C; var X = pool.X;
            for (int i = 0; i < pool.n; i++)
            {
                int x = i * 14;
                X[x + 2] += dt;
                if (X[x + 2] >= X[x + 3])
                {
                    int last = --pool.n;
                    if (i != last) { System.Array.Copy(P, last * 3, P, i * 3, 3); System.Array.Copy(Vv, last * 3, Vv, i * 3, 3); System.Array.Copy(C, last * 3, C, i * 3, 3); System.Array.Copy(X, last * 14, X, x, 14); }
                    i--; continue;
                }
                int i3 = i * 3;
                float drag = Mathf.Max(0, 1 - X[x + 7] * dt);
                Vv[i3] *= drag; Vv[i3 + 1] = Vv[i3 + 1] * drag + X[x + 8] * dt; Vv[i3 + 2] *= drag;
                float w = X[x + 12];
                if (w > 0)
                {
                    // sway (feathers / ghosts / drifting mist): a slow lissajous push
                    float ph = X[x + 2] * 2.1f + X[x + 11] * 40;
                    Vv[i3] += Mathf.Cos(ph) * w * dt * 2.4f; Vv[i3 + 2] += Mathf.Sin(ph * 0.83f) * w * dt * 2.4f;
                }
                P[i3] += Vv[i3] * dt; P[i3 + 1] += Vv[i3 + 1] * dt; P[i3 + 2] += Vv[i3 + 2] * dt;
                X[x + 5] += X[x + 6] * dt;
            }
            var Q = pool.gpu;
            for (int i = 0; i < pool.n; i++)
            {
                int x = i * 14, i3 = i * 3;
                float age = X[x + 2], life = X[x + 3];
                float t = age / life;
                float size = X[x] + (X[x + 1] - X[x]) * easeOut(t);
                float fi = X[x + 10] > 0 ? Mathf.Min(1, age / X[x + 10]) : 1;
                float fo = X[x + 13] > 0 ? Mathf.Min(1, (life - age) / X[x + 13]) : (additive ? (1 - t) : (1 - t * t));
                float a = X[x + 4] * fi * fo;
                Q.set(i, 0, P[i3], P[i3 + 1], P[i3 + 2], size);
                Q.set(i, 1, C[i3], C[i3 + 1], C[i3 + 2], a);
                Q.set(i, 2, X[x + 5], X[x + 11], t, X[x + 9]);
            }
            Q.commit(pool.n);
        }

        // ------------------------------------------------------------------ rings (+ immediate-mode marks appended each frame)
        int rCap, rN; float[] rP, rV, rN3, rC, rX;   // X: radius, age, life, alpha, style, thick, seed, grow0
        const int M_CAP = 48;
        int mN; readonly float[] mP = new float[M_CAP * 3], mNr = new float[M_CAP * 3], mC = new float[M_CAP * 3], mX = new float[M_CAP * 6];   // radius, t, alpha, style, thick, seed
        QuadPool rPool;

        void initRings(int cap)
        {
            rCap = cap;
            rP = new float[cap * 3]; rV = new float[cap * 3]; rN3 = new float[cap * 3]; rC = new float[cap * 3]; rX = new float[cap * 8];
            rPool = new QuadPool("FX_Rings", cap + M_CAP, 4, 1, mat("Inkwave/Fx/Ring"));
        }
        void ringRaw(Vector3 pos, Vector3 normal, Color col, float radius, float life, int style, float alpha, float thick, float vx = 0, float vy = 0, float vz = 0)
        {
            int i;
            if (rN < rCap) i = rN++; else i = Mathf.Min(rCap - 1, (int)(rand() * rCap));
            int i3 = i * 3, x = i * 8;
            rP[i3] = pos.x; rP[i3 + 1] = pos.y; rP[i3 + 2] = pos.z;
            rV[i3] = vx; rV[i3 + 1] = vy; rV[i3 + 2] = vz;
            float nl = normal.magnitude; if (nl == 0) nl = 1;
            rN3[i3] = normal.x / nl; rN3[i3 + 1] = normal.y / nl; rN3[i3 + 2] = normal.z / nl;
            rC[i3] = col.r; rC[i3 + 1] = col.g; rC[i3 + 2] = col.b;
            rX[x] = radius; rX[x + 1] = 0; rX[x + 2] = life; rX[x + 3] = alpha; rX[x + 4] = style; rX[x + 5] = thick; rX[x + 6] = rand();
            rX[x + 7] = style == R_DISC || style == R_BLOT ? 0.55f : style == R_DUST ? 0.35f : 0.22f;
        }
        // Immediate-mode decal for this frame only (drawn next frame, then discarded). (JS mark(pos, normal, color, radius,
        // style, alpha, t, thick, seed); the C# contract names them dashes / opacity / phase / width / fill.)
        public override void mark(Vector3 pos, Vector3 normal, Color color, float radius, int dashes, float opacity, float phase, float width, float fill)
            => markLin(pos, normal, lin(color), radius, dashes, opacity, phase, width, fill);
        void markLin(Vector3 pos, Vector3 normal, Color col, float radius, int style, float alpha, float t, float thick, float seed)
        {
            if (mN >= M_CAP) return;
            int i = mN++, i3 = i * 3, x = i * 6;
            mP[i3] = pos.x; mP[i3 + 1] = pos.y; mP[i3 + 2] = pos.z;
            var n = normal.sqrMagnitude > 0 ? normal : UP; float nl = n.magnitude;
            mNr[i3] = n.x / nl; mNr[i3 + 1] = n.y / nl; mNr[i3 + 2] = n.z / nl;
            mC[i3] = col.r; mC[i3 + 1] = col.g; mC[i3 + 2] = col.b;
            mX[x] = radius; mX[x + 1] = t; mX[x + 2] = alpha; mX[x + 3] = style; mX[x + 4] = thick; mX[x + 5] = seed;
        }
        void updateRings(float dt)
        {
            var X = rX;
            for (int i = 0; i < rN; i++)
            {
                int x = i * 8, i3 = i * 3;
                X[x + 1] += dt;
                if (X[x + 1] >= X[x + 2])
                {
                    int last = --rN;
                    if (i != last) { System.Array.Copy(rP, last * 3, rP, i3, 3); System.Array.Copy(rV, last * 3, rV, i3, 3); System.Array.Copy(rN3, last * 3, rN3, i3, 3); System.Array.Copy(rC, last * 3, rC, i3, 3); System.Array.Copy(X, last * 8, X, x, 8); }
                    i--; continue;
                }
                float vx = rV[i3], vy = rV[i3 + 1], vz = rV[i3 + 2];
                if (vx != 0 || vy != 0 || vz != 0)
                {
                    float k = Mathf.Max(0, 1 - 1.6f * dt);
                    rP[i3] += vx * dt; rP[i3 + 1] += vy * dt; rP[i3 + 2] += vz * dt;
                    rV[i3] = vx * k; rV[i3 + 1] = vy * k; rV[i3 + 2] = vz * k;
                }
            }
            var Q = rPool;
            for (int i = 0; i < rN; i++)
            {
                int x = i * 8, i3 = i * 3;
                float t = X[x + 1] / X[x + 2];
                float r = X[x] * (X[x + 7] + (1 - X[x + 7]) * easeOut(t));
                Q.set(i, 0, rP[i3], rP[i3 + 1], rP[i3 + 2], r);
                Q.set(i, 1, rN3[i3], rN3[i3 + 1], rN3[i3 + 2], t);
                Q.set(i, 2, rC[i3], rC[i3 + 1], rC[i3 + 2], X[x + 3]);
                Q.set(i, 3, X[x + 6], X[x + 4], X[x + 5], 0);
            }
            // immediate marks appended after the live rings
            int n = rN;
            for (int j = 0; j < mN; j++, n++)
            {
                int x = j * 6, j3 = j * 3;
                Q.set(n, 0, mP[j3], mP[j3 + 1], mP[j3 + 2], mX[x]);
                Q.set(n, 1, mNr[j3], mNr[j3 + 1], mNr[j3 + 2], mX[x + 1]);
                Q.set(n, 2, mC[j3], mC[j3 + 1], mC[j3 + 2], mX[x + 2]);
                Q.set(n, 3, mX[x + 5], mX[x + 3], mX[x + 4], 0);
            }
            mN = 0;
            Q.commit(n);
        }

        // ------------------------------------------------------------------ shells (instanced displaced ink spheres)
        const int S_CAP = 32;
        int sN; readonly float[] sP = new float[S_CAP * 3], sV = new float[S_CAP * 3], sC = new float[S_CAP * 3], sX = new float[S_CAP * 9], sA = new float[S_CAP * 4];
        // X: r0, r1, age, life, expand, alpha, kind, seed, wobble
        Mesh shellMesh; Material shellMat; readonly MaterialPropertyBlock shellMpb = new MaterialPropertyBlock();
        readonly Vector4[] shPosR = new Vector4[S_CAP], shColA = new Vector4[S_CAP], shMisc = new Vector4[S_CAP], shAxis = new Vector4[S_CAP];
        readonly Matrix4x4[] shM = new Matrix4x4[S_CAP];
        static readonly int ID_aPosR = Shader.PropertyToID("aPosR"), ID_aColA = Shader.PropertyToID("aColA"), ID_aMisc = Shader.PropertyToID("aMisc"), ID_aAxis = Shader.PropertyToID("aAxis");

        void initShells(int cap)
        {
            shellMesh = icosphere(3);
            shellMat = mat("Inkwave/Fx/Shell");
            for (int i = 0; i < S_CAP; i++) shM[i] = Matrix4x4.identity;
        }
        // axis/crown: a crown splash opening along the surface normal (crown 1) instead of a free burst (0)
        void shell(Vector3 pos, Color col, float r0, float r1, float expand, float life, float alpha, float kind, float vy = 0, float wobble = 0.08f, Vector3? axis = null, float crown = 0)
        {
            int i;
            if (sN < S_CAP) i = sN++; else i = Mathf.Min(S_CAP - 1, (int)(rand() * S_CAP));
            int i3 = i * 3, x = i * 9;
            sP[i3] = pos.x; sP[i3 + 1] = pos.y; sP[i3 + 2] = pos.z;
            sV[i3] = 0; sV[i3 + 1] = vy; sV[i3 + 2] = 0;
            sC[i3] = col.r; sC[i3 + 1] = col.g; sC[i3 + 2] = col.b;
            sX[x] = r0; sX[x + 1] = r1; sX[x + 2] = 0; sX[x + 3] = life; sX[x + 4] = expand; sX[x + 5] = alpha; sX[x + 6] = kind; sX[x + 7] = rand(); sX[x + 8] = wobble;
            int i4 = i * 4;
            if (axis.HasValue) { var a = axis.Value; sA[i4] = a.x; sA[i4 + 1] = a.y; sA[i4 + 2] = a.z; sA[i4 + 3] = crown; }
            else { sA[i4] = 0; sA[i4 + 1] = 1; sA[i4 + 2] = 0; sA[i4 + 3] = 0; }
        }
        void updateShells(float dt)
        {
            var X = sX;
            for (int i = 0; i < sN; i++)
            {
                int x = i * 9, i3 = i * 3;
                X[x + 2] += dt;
                if (X[x + 2] >= X[x + 3])
                {
                    int last = --sN;
                    if (i != last) { System.Array.Copy(sP, last * 3, sP, i3, 3); System.Array.Copy(sV, last * 3, sV, i3, 3); System.Array.Copy(sC, last * 3, sC, i3, 3); System.Array.Copy(X, last * 9, X, x, 9); System.Array.Copy(sA, last * 4, sA, i * 4, 4); }
                    i--; continue;
                }
                sP[i3 + 1] += sV[i3 + 1] * dt;
            }
            for (int i = 0; i < sN; i++)
            {
                int x = i * 9, i3 = i * 3, i4 = i * 4;
                float age = X[x + 2], life = X[x + 3];
                float te = Mathf.Min(1, age / X[x + 4]);
                float r = X[x] + (X[x + 1] - X[x]) * easeOut(te);
                float t = age / life;
                // the sheet does not fade: it tears apart (t drives the holes in the shader); alpha = how intact it starts
                shPosR[i] = new Vector4(sP[i3], sP[i3 + 1], sP[i3 + 2], r);
                shColA[i] = new Vector4(sC[i3], sC[i3 + 1], sC[i3 + 2], X[x + 5]);
                shMisc[i] = new Vector4(t, X[x + 7], X[x + 6], X[x + 8] * (1 - te * 0.6f));
                shAxis[i] = new Vector4(sA[i4], sA[i4 + 1], sA[i4 + 2], sA[i4 + 3]);
            }
        }

        // ------------------------------------------------------------------ beams (+ immediate pillars), instanced cylinders
        const int B_CAP = 10, PL_CAP = 8;
        int bN; readonly float[] bP = new float[B_CAP * 3], bC = new float[B_CAP * 3], bX = new float[B_CAP * 5];   // radius, height, age, life, seed
        int plN; readonly float[] plP = new float[PL_CAP * 3], plC = new float[PL_CAP * 4], plX = new float[PL_CAP * 3];   // radius, height, seed
        Mesh beamMesh; Material beamMat; readonly MaterialPropertyBlock beamMpb = new MaterialPropertyBlock();
        readonly Vector4[] bmPosR = new Vector4[B_CAP + PL_CAP], bmColA = new Vector4[B_CAP + PL_CAP], bmMisc = new Vector4[B_CAP + PL_CAP];
        readonly Matrix4x4[] bmM = new Matrix4x4[B_CAP + PL_CAP];
        int bmN;

        void initBeams(int cap)
        {
            beamMesh = cylinder(24, 7);
            beamMat = mat("Inkwave/Fx/FxBeam");
            for (int i = 0; i < bmM.Length; i++) bmM[i] = Matrix4x4.identity;
        }
        void beam(Vector3 pos, Color col, float radius, float height, float life)
        {
            int i;
            if (bN < B_CAP) i = bN++; else i = 0;
            bP[i * 3] = pos.x; bP[i * 3 + 1] = pos.y; bP[i * 3 + 2] = pos.z;
            bC[i * 3] = col.r; bC[i * 3 + 1] = col.g; bC[i * 3 + 2] = col.b;
            bX[i * 5] = radius; bX[i * 5 + 1] = height; bX[i * 5 + 2] = 0; bX[i * 5 + 3] = life; bX[i * 5 + 4] = rand();
        }
        // Immediate-mode light pillar (this frame only). col: linear
        public void pillar(Vector3 pos, Color col, float radius = 0.5f, float height = 8, float alpha = 0.6f, float seed = 0.3f)
        {
            if (plN >= PL_CAP) return;
            int i = plN++;
            plP[i * 3] = pos.x; plP[i * 3 + 1] = pos.y; plP[i * 3 + 2] = pos.z;
            plC[i * 4] = col.r; plC[i * 4 + 1] = col.g; plC[i * 4 + 2] = col.b; plC[i * 4 + 3] = alpha;
            plX[i * 3] = radius; plX[i * 3 + 1] = height; plX[i * 3 + 2] = seed;
        }
        void updateBeams(float dt)
        {
            var X = bX;
            for (int i = 0; i < bN; i++)
            {
                int x = i * 5;
                X[x + 2] += dt;
                if (X[x + 2] >= X[x + 3])
                {
                    int last = --bN;
                    if (i != last) { System.Array.Copy(bP, last * 3, bP, i * 3, 3); System.Array.Copy(bC, last * 3, bC, i * 3, 3); System.Array.Copy(X, last * 5, X, x, 5); }
                    i--; continue;
                }
            }
            for (int i = 0; i < bN; i++)
            {
                int x = i * 5, i3 = i * 3;
                float t = X[x + 2] / X[x + 3];
                float h = X[x + 1] * easeOut(Mathf.Min(1, t * 3.2f));
                float r = X[x] * (0.55f + 0.6f * easeOut(Mathf.Min(1, t * 4))) * (1 - 0.5f * t);
                bmPosR[i] = new Vector4(bP[i3], bP[i3 + 1], bP[i3 + 2], r);
                bmColA[i] = new Vector4(bC[i3], bC[i3 + 1], bC[i3 + 2], Mathf.Pow(1 - t, 1.6f) * Mathf.Min(1, t * 25));
                bmMisc[i] = new Vector4(t, h, X[x + 4], 0);
            }
            int n = bN;
            for (int j = 0; j < plN; j++, n++)
            {
                bmPosR[n] = new Vector4(plP[j * 3], plP[j * 3 + 1], plP[j * 3 + 2], plX[j * 3]);
                bmColA[n] = new Vector4(plC[j * 4], plC[j * 4 + 1], plC[j * 4 + 2], plC[j * 4 + 3]);
                bmMisc[n] = new Vector4(0.35f, plX[j * 3 + 1], plX[j * 3 + 2], 1);
            }
            plN = 0;
            bmN = n;
        }

        // ------------------------------------------------------------------ motes (GPU)
        Mesh moteMesh; Material moteMat;
        void initMotes(int count)
        {
            moteMat = mat("Inkwave/Fx/Mote");
            moteMat.SetFloat("uBox", 16);
            moteMat.SetVector("uWind", new Vector4(0.28f, 0.05f, 0.12f, 0));
            var pos = new Vector3[count * 4]; var seed = new Vector4[count * 4]; var idx = new int[count * 6];
            for (int i = 0; i < count; i++)
            {
                var s = new Vector4(rand(), rand(), rand(), rand());
                for (int c = 0; c < 4; c++)
                {
                    pos[i * 4 + c] = new Vector3((c == 0 || c == 3) ? -0.5f : 0.5f, c < 2 ? -0.5f : 0.5f, 0);
                    seed[i * 4 + c] = s;
                }
                int b = i * 4, o = i * 6;
                idx[o] = b; idx[o + 1] = b + 1; idx[o + 2] = b + 2; idx[o + 3] = b; idx[o + 4] = b + 2; idx[o + 5] = b + 3;
            }
            moteMesh = new Mesh { name = "FX_Motes", indexFormat = count * 4 > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            moteMesh.vertices = pos;
            moteMesh.SetUVs(0, seed);
            moteMesh.SetTriangles(idx, 0, false);
            moteMesh.bounds = new Bounds(Vector3.zero, Vector3.one * 20000);
            moteMesh.UploadMeshData(true);
        }

        // ------------------------------------------------------------------ scheduler (delayed stages; allocation-free)
        readonly float[] _sq = new float[96 * 14]; int _sqN;   // [t, op, px, py, pz, nx, ny, nz, r, g, b, a0, a1, a2]
        void after(float delay, int op, Vector3 pos, Vector3 normal, Color col, float a0 = 0, float a1 = 0, float a2 = 0)
        {
            if (_sqN >= 96) return;
            int o = _sqN++ * 14; var S = _sq;
            S[o] = delay; S[o + 1] = op;
            S[o + 2] = pos.x; S[o + 3] = pos.y; S[o + 4] = pos.z;
            S[o + 5] = normal.x; S[o + 6] = normal.y; S[o + 7] = normal.z;
            S[o + 8] = col.r; S[o + 9] = col.g; S[o + 10] = col.b;
            S[o + 11] = a0; S[o + 12] = a1; S[o + 13] = a2;
        }
        void runSchedule(float dt)
        {
            var S = _sq;
            for (int i = 0; i < _sqN; i++)
            {
                int o = i * 14;
                S[o] -= dt;
                if (S[o] > 0) continue;
                var p = new Vector3(S[o + 2], S[o + 3], S[o + 4]); var n = new Vector3(S[o + 5], S[o + 6], S[o + 7]); var c = new Color(S[o + 8], S[o + 9], S[o + 10], 1);
                int op = (int)S[o + 1]; float a0 = S[o + 11], a1 = S[o + 12], a2 = S[o + 13];
                // remove first (ops may schedule more)
                int last = --_sqN;
                if (i != last) System.Array.Copy(S, last * 14, S, o, 14);
                i--;
                if (op == OP_RING) ringRaw(p, n, c, a0, a1, (int)a2, 0.9f, 1);
                else if (op == OP_CROWN) crown(p, n, c, a0, a1, a2);
                else if (op == OP_DUSTRING) dustRing(p, c, a0, a1);
            }
        }

        // ------------------------------------------------------------------ ground probe (for rings under explosions)
        bool probeDown(Vector3 pos, float depth, out Vector3 outP, out Vector3 outN)
        {
            if (collide(pos, new Vector3(pos.x, pos.y - depth, pos.z), out outP, out outN)) return true;
            if (pos.y - depth <= waterY && pos.y >= waterY) { outP = new Vector3(pos.x, waterY + 0.01f, pos.z); outN = UP; return true; }
            return false;
        }

        // ------------------------------------------------------------------ internal building blocks
        // radial splash crown on a surface: droplets thrown outward + upward along the normal
        void crown(Vector3 pos, Vector3 normal, Color col, float n, float speed, float size, int flags = 0)
        {
            basis(normal, out var tA, out var tB);
            int count = Mathf.Max(1, Mathf.RoundToInt(n * q));
            float a0 = rand() * TAU;
            for (int i = 0; i < count; i++)
            {
                float a = a0 + ((float)i / count) * TAU + (rand() - 0.5f) * 0.5f;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                float up = 0.7f + rand() * 0.9f, outK = 0.6f + rand() * 0.6f;
                float sp = speed * (0.6f + rand() * 0.6f);
                var d = (tA * c + tB * s) * outK + normal * up;
                float sz = size * (0.55f + rand() * 0.8f);
                spawnDrop(pos.x + normal.x * 0.04f, pos.y + normal.y * 0.04f, pos.z + normal.z * 0.04f, d.x * sp, d.y * sp, d.z * sp, col, sz, 1.2f, 1, 1, flags);
            }
        }
        // puffs of dust thrown radially along the ground
        void dustRing(Vector3 pos, Color col, float n, float speed)
        {
            int count = Mathf.Max(2, Mathf.RoundToInt(n * q));
            float a0 = rand() * TAU;
            for (int i = 0; i < count; i++)
            {
                float a = a0 + ((float)i / count) * TAU + (rand() - 0.5f) * 0.4f, sp = speed * (0.6f + rand() * 0.6f);
                sprite(puffs, pos.x + Mathf.Cos(a) * 0.25f, pos.y + 0.12f + rand() * 0.12f, pos.z + Mathf.Sin(a) * 0.25f, Mathf.Cos(a) * sp, 0.3f + rand() * 0.5f, Mathf.Sin(a) * sp,
                    col, 0.16f + rand() * 0.1f, 0.5f + rand() * 0.35f, 0.55f + rand() * 0.35f, 0.3f, 3.2f, 0.25f, P_DUST, 0.05f, 1.2f);
            }
        }
        void grains(Vector3 pos, Vector3 dir, float n, float speed)
        {
            int count = Mathf.Max(1, Mathf.RoundToInt(n * q));
            for (int i = 0; i < count; i++)
            {
                var d = coneDir(dir, 0.9f);
                float sp = speed * (0.6f + rand() * 0.7f);
                spawnDrop(pos.x, pos.y + 0.03f, pos.z, d.x * sp, d.y * sp, d.z * sp, GRAIN, 0.01f + rand() * 0.012f, 0.3f + rand() * 0.2f, 1.1f, 1, F_NOCOL | F_MATTE);
            }
        }

        // =================================================================== contract API
        // Impact splash: a small sheet of ink pops off the surface and tears (count ≥ 4 near the camera), droplets fly out
        // in a crown — most low along the surface, a few higher — and a ripple runs through the wet ink. Ring decal / mist
        // are opt-in (opts.ring / opts.mist).
        public override void burst(Vector3 pos, Vector3 normal, Color color, FxOpts opts = null)
        {
            var col = lin(color);
            int count = Mathf.Max(1, Mathf.RoundToInt((opts?.count ?? 12) * q));
            float speed = opts?.speed ?? 4, size = opts?.size ?? 0.1f, spread = opts?.spread ?? 0.9f, grav = opts?.gravity ?? 1;
            int paint = (opts?.paint ?? false) ? F_PAINT : 0;
            var n3 = normal.sqrMagnitude < 1e-6f ? UP : normal.normalized;
            float px = pos.x + n3.x * 0.04f, py = pos.y + n3.y * 0.04f, pz = pos.z + n3.z * 0.04f;
            for (int i = 0; i < count; i++)
            {
                var d = coneDir(n3, Mathf.Max(0.05f, spread) * Mathf.PI * 0.5f);
                float sp = speed * (0.5f + rand() * 0.8f);
                float sz = size * (0.35f + rand() * 0.6f);
                spawnDrop(px, py, pz, d.x * sp, d.y * sp, d.z * sp, col, sz, 1.6f + rand() * 0.6f, grav, 1.3f, paint);
                if (rand() < 0.45f)
                {   // satellite
                    float s2 = sp * (0.7f + rand() * 0.5f);
                    spawnDrop(px, py, pz, d.x * s2 + (rand() - 0.5f) * 0.8f, d.y * s2 + (rand() - 0.5f) * 0.8f, d.z * s2 + (rand() - 0.5f) * 0.8f, col, sz * 0.4f, 1.2f, grav, 1.3f, 0);
                }
            }
            float splash = size * (1.6f + 0.5f * Mathf.Sqrt(count));
            if (count >= 4 && (opts?.sheet ?? true) && _near(pos, 24))
                shell(pos + n3 * (splash * 0.12f), col, splash * 0.35f, splash * 1.1f, 0.07f, 0.17f + splash * 0.12f, 0.95f, 0, 0, 0.2f, n3, 1);
            ripple(pos, 0.0035f + size * 0.03f, 0.1f, 1.0f, 0.5f, n3, col, false);
            if (opts != null && opts.ring) ringRaw(pos, n3, col, 0.22f + size * 3.2f, 0.26f, R_WAVE, 0.9f, 1.1f);
            if (opts != null && opts.mist && count >= 6)
                sprite(puffs, px, py, pz, n3.x * 1.2f, n3.y * 1.2f, n3.z * 1.2f, Color.Lerp(col, WHITE, 0.3f), size * 2, size * 5, 0.35f, 0.3f, 5);
        }

        public override void drop(Vector3 pos, Vector3 vel, Color color, FxOpts opts = null)
        {
            var col = lin(color);
            int flags = ((opts?.paint ?? false) ? F_PAINT : 0) | ((opts?.ring ?? false) ? F_RING : 0) | ((opts?.quiet ?? false) ? F_QUIET : 0) | ((opts?.noCollide ?? false) ? F_NOCOL : 0);
            spawnDrop(pos.x, pos.y, pos.z, vel.x, vel.y, vel.z, col, opts?.size ?? 0.1f, opts?.life ?? 1.2f, opts?.gravity ?? 1, opts?.stretch ?? 1, flags);
        }

        // A ring decal on a surface. Snapped onto the surface behind `pos` along the normal; skipped when there is none (a
        // splash ring handed a point in mid-air — e.g. a body hit — would float).
        public override void ring(Vector3 pos, Vector3 normal, Color color, FxOpts opts = null)
        {
            var col = lin(color);
            var n = normal.sqrMagnitude > 0 ? normal : UP;
            var p = pos;
            if (G.physics != null && (opts?.snap ?? true))
            {
                if (!collide(pos + n * 0.25f, pos - n * 1.4f, out var hp, out _)) return;
                p = hp + n * 0.02f;
            }
            ringRaw(p, n, col, opts?.radius ?? 1.5f, opts?.life ?? 0.35f, opts?.style ?? R_WAVE, opts?.alpha ?? 0.95f, opts?.thickness ?? 1);
        }

        // A bomb / blast / slam: a brief hot flash, then the ink itself — a glossy sheet that balloons out and tears into
        // ribbons, ligaments flung off it, heavy gloops that paint satellite splats, fine spray, a fast ink wave over the
        // ground and a ripple through the wet ink. Volumetric parts are capped so a big blast never swallows the camera.
        public override void explosion(Vector3 pos, Color color, float radius = 3)
        {
            var col = lin(color);
            float R = radius, Rv = Mathf.Min(R, 2.4f);
            int paint = paintEffects ? F_PAINT : 0;
            float spd = Mathf.Sqrt(R / 3);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, col * 4.5f, Rv * 0.4f, Rv * 0.85f, 0.12f, 1, 2.2f, 0, G_SOFT + 6.0f, 0);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, col * 1.15f, Rv * 0.9f, Rv * 1.6f, 0.17f, 0.5f, 2.2f, 0, G_SOFT, 0);
            shell(pos, col, Rv * 0.2f, Rv * 0.78f, 0.09f, 0.34f, 1, 0, 0, 0.2f);
            burstDrops(pos, col, Rv, spd, paint, 26, 6, 18);
            if (probeDown(pos, R + 1.5f, out var gp, out var gn)) ripple(gp, 0.011f + 0.0028f * R, 0.24f + 0.03f * R, 2.1f + 0.4f * R, 1.05f, gn, col, true);
            var cB = Color.Lerp(col, WHITE, 0.42f);
            int m = Mathf.RoundToInt(4 * q);
            for (int i = 0; i < m; i++)
            {
                var d1 = randSphere(); d1.y = Mathf.Abs(d1.y) * 0.5f;
                float d = R * (0.2f + rand() * 0.4f);
                sprite(puffs, pos.x + d1.x * d, pos.y + d1.y * d * 0.6f, pos.z + d1.z * d, d1.x * 1.8f, 0.5f + rand() * 0.6f, d1.z * 1.8f, cB, Rv * (0.25f + rand() * 0.15f), Rv * (0.55f + rand() * 0.25f), 0.55f + rand() * 0.3f, 0.12f, 2.8f, 0.2f);
            }
        }
        // droplets of a burst: nl ligaments (fast, streaked, some paint), ng heavy gloops (slow arcs, all paint), nf fine spray
        void burstDrops(Vector3 pos, Color col, float Rv, float spd, int paint, float nl, float ng, float nf)
        {
            int n = Mathf.RoundToInt(nl * q);
            for (int i = 0; i < n; i++)
            {
                var d = randSphere(); d.y = Mathf.Abs(d.y) * 0.85f + 0.12f; d.Normalize();
                float sp = (6 + rand() * 7) * spd, o = Rv * 0.3f;
                spawnDrop(pos.x + d.x * o, pos.y + d.y * o, pos.z + d.z * o, d.x * sp, d.y * sp, d.z * sp, col, 0.03f + rand() * 0.03f, 1.6f, 1, 1.5f, rand() < 0.3f ? paint : 0);
            }
            n = Mathf.RoundToInt(ng * q);
            for (int i = 0; i < n; i++)
            {
                float a = rand() * TAU, sp = (2.2f + rand() * 2.6f) * spd;
                spawnDrop(pos.x, pos.y + 0.2f, pos.z, Mathf.Cos(a) * sp, 3.2f + rand() * 3, Mathf.Sin(a) * sp, col, 0.07f + rand() * 0.035f, 2.2f, 1, 1, paint);
            }
            n = Mathf.RoundToInt(nf * q);
            for (int i = 0; i < n; i++)
            {
                var d = randSphere(); d.y = Mathf.Abs(d.y) * 0.7f + 0.2f; d.Normalize();
                float sp = (4 + rand() * 6) * spd;
                spawnDrop(pos.x, pos.y, pos.z, d.x * sp, d.y * sp, d.z * sp, col, 0.011f + rand() * 0.016f, 1.0f, 1, 1.3f, 0);
            }
        }

        // A character bursting into ink: flash, a sheet of ink tearing open around the body, droplets, ground wave.
        public override void splatted(Vector3 pos, Color color)
        {
            var col = lin(color);
            int paint = paintEffects ? F_PAINT : 0;
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, col * 3.6f, 0.8f, 1.6f, 0.14f, 1, 2.2f, 0, G_SOFT + 5.0f, 0);
            shell(pos, col, 0.28f, 0.9f, 0.09f, 0.34f, 1, 0, 0, 0.2f);
            burstDrops(pos, col, 1.2f, 1, paint, 30, 7, 22);
            var cB = Color.Lerp(col, WHITE, 0.45f);
            for (int i = 0; i < Mathf.RoundToInt(3 * q); i++)
            {
                var d = randSphere();
                sprite(puffs, pos.x + d.x * 0.35f, pos.y + d.y * 0.3f, pos.z + d.z * 0.35f, d.x * 1.4f, 0.8f + rand() * 0.5f, d.z * 1.4f, cB, 0.4f, 1.0f + rand() * 0.3f, 0.6f + rand() * 0.3f, 0.14f, 2, 0.5f);
            }
            if (probeDown(pos, 3, out var gp, out var gn)) ripple(gp, 0.014f, 0.26f, 2.4f, 1.1f, gn, col, true);
        }

        // Swimming wake: called ~every 0.05 s by the actor while submerged (dir = unit horizontal heading). The ripples and
        // the mound live in the ink surface itself; this adds what leaves the surface — a thin rooster tail of glossy drops
        // kicked up off the tail (heavier the faster you swim) and bubbles popping in the trail.
        public override void wake(Vector3 pos, Vector3 dir, Color color, float speed) => wake(pos, dir, color, speed, UP);
        public void wake(Vector3 pos, Vector3 dir, Color color, float speed, Vector3 normal)
        {
            if (!_near(pos, 45)) return;
            var col = lin(color);
            float k = Mathf.Min(1, speed / 11.8f);
            float rx = dir.z, rz = -dir.x;   // right vector (dir × up)
            int n = Mathf.FloorToInt((0.5f + 3.0f * k * k) * q + rand());
            while (n-- > 0)
            {
                float back = speed * (0.06f + rand() * 0.1f);
                float up = 1.5f + rand() * 1.3f + 1.5f * k;
                float side = (rand() - 0.5f) * (0.7f + 0.9f * k);
                var v = new Vector3(-dir.x * back + normal.x * up + rx * side, -dir.y * back + normal.y * up, -dir.z * back + normal.z * up + rz * side);
                spawnDrop(pos.x - dir.x * 0.34f, pos.y + 0.05f, pos.z - dir.z * 0.34f, v.x, v.y, v.z, col, 0.016f + rand() * 0.018f + 0.012f * k, 0.6f, 1, 1.7f, 0);
            }
            if (rand() < 0.28f * q + 0.08f)
            {
                var cB = Color.Lerp(col, WHITE, 0.5f) * 1.1f;
                sprite(glows, pos.x - dir.x * (0.35f + rand() * 0.6f) + (rand() - 0.5f) * 0.3f, pos.y + 0.05f, pos.z - dir.z * (0.35f + rand() * 0.6f) + (rand() - 0.5f) * 0.3f, 0, 0.22f, 0, cB, 0.045f + rand() * 0.04f, 0.09f, 0.3f + rand() * 0.15f, 0.7f, 1, 0, G_BUBBLE + 1, 0.03f, 0);
            }
        }

        // Carving a hard turn while submerged: a fan of ink thrown off the outside of the turn. outV = unit outward vector.
        public void swimCarve(Vector3 pos, Vector3 dir, Vector3 outV, Color color, float k = 1)
        {
            if (!_near(pos, 32)) return;
            var col = lin(color);
            int n = Mathf.Max(1, Mathf.RoundToInt((1 + 2.5f * k) * q));
            while (n-- > 0)
            {
                float o = 1.6f + rand() * 1.8f * k, up = 1.8f + rand() * 1.6f * k, f = (rand() - 0.3f) * 1.2f;
                spawnDrop(pos.x + outV.x * 0.18f, pos.y + 0.05f, pos.z + outV.z * 0.18f, outV.x * o + dir.x * f, up, outV.z * o + dir.z * f, col, 0.018f + rand() * 0.022f, 0.65f, 1, 1.6f, 0);
            }
        }

        public override void muzzle(Vector3 pos, Vector3 dir, Color color, string kind)
        {
            var col = lin(color);
            var d3 = dir.sqrMagnitude > 0 ? dir.normalized : new Vector3(0, 0, 1);
            if (kind == "blaster")
            {
                sprite(glows, pos.x + d3.x * 0.1f, pos.y + d3.y * 0.1f, pos.z + d3.z * 0.1f, d3.x * 2, d3.y * 2, d3.z * 2, col * 4.5f, 0.35f, 0.7f, 0.09f, 1, 2.2f, 0, G_SOFT + 4.0f, 0);
                ringRaw(pos + d3 * 0.25f, d3, Color.Lerp(col, WHITE, 0.3f), 0.55f, 0.16f, R_THIN, 0.9f, 1.2f, d3.x * 3, d3.y * 3, d3.z * 3);
                int n = Mathf.Max(3, Mathf.RoundToInt(9 * q));
                for (int i = 0; i < n; i++)
                {
                    var d = coneDir(d3, 0.4f);
                    float sp = 6 + rand() * 6;
                    spawnDrop(pos.x, pos.y, pos.z, d.x * sp, d.y * sp, d.z * sp, col, 0.03f + rand() * 0.035f, 0.4f + rand() * 0.2f, 0.8f, 1.3f, 0);
                }
                var cB = Color.Lerp(col, WHITE, 0.45f);
                for (int i = 0; i < 2; i++) sprite(puffs, pos.x + d3.x * 0.3f, pos.y + d3.y * 0.3f, pos.z + d3.z * 0.3f, d3.x * (2 + i * 1.5f), d3.y * 2 + 0.4f, d3.z * (2 + i * 1.5f), cB, 0.2f, 0.7f, 0.4f, 0.32f, 5);
                return;
            }
            if (kind == "charger")
            {
                sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.4f) * 3.5f, 0.7f, 0.4f, 0.14f, 1, 0, 0, G_STAR + 3, 0, 0);
                ringRaw(pos + d3 * 0.15f, d3, Color.Lerp(col, WHITE, 0.3f), 0.38f, 0.14f, R_THIN, 0.9f, 1, d3.x * 2, d3.y * 2, d3.z * 2);
                int n = Mathf.Max(2, Mathf.RoundToInt(5 * q));
                for (int i = 0; i < n; i++)
                {
                    var d = coneDir(d3, 0.14f);
                    float sp = 10 + rand() * 8;
                    spawnDrop(pos.x, pos.y, pos.z, d.x * sp, d.y * sp, d.z * sp, col, 0.018f + rand() * 0.02f, 0.25f, 0.4f, 1.8f, F_QUIET);
                }
                return;
            }
            // shooter (default)
            sprite(glows, pos.x + d3.x * 0.05f, pos.y + d3.y * 0.05f, pos.z + d3.z * 0.05f, d3.x * 2, d3.y * 2, d3.z * 2, col * 4, 0.2f, 0.38f, 0.07f, 1, 2.2f, 0, G_SOFT + 4.0f, 0);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, col * 1.2f, 0.4f, 0.6f, 0.1f, 0.8f, 2.2f, 0, G_SOFT, 0);
            int m = Mathf.Max(2, Mathf.RoundToInt(5 * q));
            for (int i = 0; i < m; i++)
            {
                var d = coneDir(d3, 0.28f);
                float sp = 6 + rand() * 7;
                spawnDrop(pos.x, pos.y, pos.z, d.x * sp, d.y * sp, d.z * sp, col, 0.022f + rand() * 0.028f, 0.28f + rand() * 0.12f, 0.6f, 1.4f, 0);
            }
            sprite(puffs, pos.x + d3.x * 0.15f, pos.y + d3.y * 0.15f, pos.z + d3.z * 0.15f, d3.x * 2.5f, d3.y * 2.5f + 0.3f, d3.z * 2.5f, Color.Lerp(col, WHITE, 0.4f), 0.12f, 0.38f, 0.28f, 0.3f, 6);
        }

        public override void spawnFlash(Vector3 pos, Color color)
        {
            var col = lin(color);
            beam(pos, col * 1.25f, 1.15f, 10, 1.0f);
            sprite(glows, pos.x, pos.y + 0.8f, pos.z, 0, 0, 0, col * 4, 2.2f, 3.8f, 0.3f, 1, 2.2f, 0, G_SOFT + 5, 0);
            ringRaw(pos, UP, col, 2.8f, 0.6f, R_WAVE, 0.95f, 1.3f);
            after(0.12f, OP_RING, pos, UP, col, 3.6f, 0.6f, R_THIN);
            ripple(pos, 0.012f, 0.24f, 2.6f, 1.1f, UP, col, true);
            int n = Mathf.RoundToInt(40 * q);
            for (int k = 0; k < n; k++)
            {
                float a = rand() * TAU, r = rand() * 0.7f;
                float sp = 7 + rand() * 9;
                float hx = Mathf.Cos(a) * (0.6f + rand() * 1.8f), hz = Mathf.Sin(a) * (0.6f + rand() * 1.8f);
                spawnDrop(pos.x + Mathf.Cos(a) * r, pos.y + 0.1f, pos.z + Mathf.Sin(a) * r, hx, sp, hz, col, 0.05f + rand() * 0.07f, 1.6f, 1, 1.2f, 0);
            }
            var cB = Color.Lerp(col, WHITE, 0.3f);
            for (int k = 0; k < Mathf.RoundToInt(8 * q); k++)
            {
                float a = rand() * TAU;
                sprite(puffs, pos.x + Mathf.Cos(a) * 0.8f, pos.y + 0.3f, pos.z + Mathf.Sin(a) * 0.8f, Mathf.Cos(a) * 2.5f, 0.8f, Mathf.Sin(a) * 2.5f, cB, 0.5f, 1.3f, 0.7f + rand() * 0.4f, 0.45f, 3, 0.4f);
            }
            cB = Color.Lerp(col, WHITE, 0.55f) * 2.4f;
            for (int k = 0; k < 6; k++)
            {
                float a = (k / 6f) * TAU + rand() * 0.5f, r = 0.9f + rand() * 0.8f;
                sprite(glows, pos.x + Mathf.Cos(a) * r, pos.y + 0.5f + rand() * 2.5f, pos.z + Mathf.Sin(a) * r, 0, 1.2f + rand(), 0, cB, 0.35f, 0.18f, 0.5f + rand() * 0.3f, 1, 1, 0, G_STAR + 2, 0.05f, 1.5f);
            }
        }

        public override void rain(Vector3 pos, float radius, Color color, float dt, bool cloud = true) => rain(pos, radius, color, dt, cloud, false);
        public void rain(Vector3 pos, float radius, Color color, float dt, bool cloud, bool paint)
        {
            var col = lin(color);
            float area = radius * radius;
            int n = Mathf.FloorToInt(area * 8.5f * q * dt + rand());
            while (n-- > 0)
            {
                float a = rand() * TAU, r = Mathf.Sqrt(rand()) * radius * 0.92f;
                float sp = 15 + rand() * 5;
                spawnDrop(pos.x + Mathf.Cos(a) * r, pos.y - 0.25f - rand() * 0.4f, pos.z + Mathf.Sin(a) * r, 0.4f, -sp, 0.15f, col, 0.03f + rand() * 0.018f, 1.4f, 1, 3.2f, (paint ? F_PAINT : 0) | F_RING);
            }
            if (cloud)
            {
                int c = Mathf.FloorToInt(dt * (14 + radius * 3.5f) + rand());
                var cB = Color.Lerp(col, WHITE, 0.1f);
                while (c-- > 0)
                {
                    float a = rand() * TAU, r = Mathf.Sqrt(rand()) * radius * 0.9f;
                    float up = (1 - r / radius) * 0.6f;
                    sprite(puffs, pos.x + Mathf.Cos(a) * r, pos.y + up + (rand() - 0.4f) * 0.5f, pos.z + Mathf.Sin(a) * r, (rand() - 0.5f) * 0.3f, 0.04f, (rand() - 0.5f) * 0.3f, cB, radius * 0.3f, radius * (0.4f + rand() * 0.14f), 1.6f + rand() * 0.6f, 1.0f, 1, 0, P_CLOUD, 0.3f, 0.25f);
                }
            }
        }

        // =================================================================== VFX-stream recipes (fxHooks.js callers)
        // Foot plant. surface: 0 dry, 1 own ink, 2 enemy ink (color = the ink under the foot). dir: unit horizontal heading.
        public void footstep(Vector3 pos, Color color, int surface, Vector3? dir, float speed = 5)
        {
            var col = lin(color);
            footstepLin(pos, col, surface, dir, speed);
        }
        void footstepLin(Vector3 pos, Color col, int surface, Vector3? dir, float speed)
        {
            float dx = dir?.x ?? 0, dz = dir?.z ?? 0;
            if (surface == 0)
            {
                if (speed < 3.2f) return;
                sprite(puffs, pos.x - dx * 0.1f, pos.y + 0.08f, pos.z - dz * 0.1f, -dx * 0.6f + (rand() - 0.5f) * 0.3f, 0.3f + rand() * 0.2f, -dz * 0.6f + (rand() - 0.5f) * 0.3f,
                    DUST, 0.1f + rand() * 0.05f, 0.34f + rand() * 0.14f, 0.5f + rand() * 0.2f, 0.42f, 3.2f, 0.15f, P_DUST, 0.04f, 1.2f);
                grains(pos, new Vector3(-dx * 0.7f, 0.75f, -dz * 0.7f).normalized, 2, 1.5f);
                return;
            }
            float k = clamp(speed / 7, 0.3f, 1.2f);
            var v3 = new Vector3(-dx * 0.55f, 1, -dz * 0.55f).normalized;
            var p2 = new Vector3(pos.x, pos.y + 0.01f, pos.z);
            if (surface == 1)
            {
                int n = Mathf.Max(1, Mathf.RoundToInt((2 + 2.5f * k) * q));
                for (int i = 0; i < n; i++)
                {
                    var d = coneDir(v3, 0.75f);
                    float sp = 1.4f + rand() * 1.5f * k;
                    spawnDrop(pos.x, pos.y + 0.03f, pos.z, d.x * sp, d.y * sp, d.z * sp, col, 0.018f + rand() * 0.022f, 0.6f, 1, 1.2f, 0);
                }
                ripple(p2, 0.0035f + 0.002f * k, 0.1f, 0.9f, 0.55f, UP, Color.Lerp(col, WHITE, 0.2f), true);
            }
            else
            {
                // enemy ink: gloopy, sticky, sizzling — slow heavy strands and a sluggish ripple
                int n = Mathf.Max(1, Mathf.RoundToInt(3 * q));
                for (int i = 0; i < n; i++)
                {
                    var d = coneDir(v3, 0.6f);
                    float sp = 0.9f + rand() * 0.9f;
                    spawnDrop(pos.x, pos.y + 0.03f, pos.z, d.x * sp, d.y * sp, d.z * sp, col, 0.026f + rand() * 0.022f, 0.6f, 1.3f, 0.8f, 0);
                }
                ripple(p2, 0.003f, 0.08f, 0.55f, 0.5f, UP, col, true);
                enemyInkSizzleLin(pos, col);
            }
        }

        public void land(Vector3 pos, Color color, int surface, float speed = 8)
        {
            var col = lin(color);
            float k = clamp((speed - 3) / 12, 0, 1);
            var p2 = new Vector3(pos.x, pos.y + 0.01f, pos.z);
            if (surface == 0)
            {
                ringRaw(p2, UP, DUST, 0.8f + 1.1f * k, 0.5f, R_DUST, 0.62f, 1);
                dustRing(pos, DUST, 4 + 6 * k, 1.4f + 1.6f * k);
                grains(pos, UP, 4 + 6 * k, 1.6f + k * 1.5f);
                if (k > 0.5f) ringRaw(p2, UP, DUST, 1.3f + k, 0.3f, R_THIN, 0.55f, 1);
                return;
            }
            // landing in ink: a crown of droplets, a sheet of ink slapped up around the feet, a strong ripple
            crown(pos, UP, col, 8 + 16 * k, 2.4f + 2.2f * k, 0.04f + 0.018f * k);
            if (k > 0.25f) shell(new Vector3(pos.x, pos.y + 0.05f, pos.z), col, 0.15f, 0.4f + 0.35f * k, 0.07f, 0.22f, 0.95f, 0, 0, 0.2f, UP, 1);
            ripple(p2, 0.007f + 0.006f * k, 0.16f, 1.6f + k, 0.8f, UP, Color.Lerp(col, WHITE, 0.2f), true);
        }

        public void jumpOff(Vector3 pos, Color color, int surface, bool swim = false)
        {
            var col = lin(color);
            var p2 = new Vector3(pos.x, pos.y + 0.01f, pos.z);
            if (swim || surface == 1)
            {
                int n = Mathf.Max(2, Mathf.RoundToInt(8 * q));
                for (int i = 0; i < n; i++)
                {
                    var d = coneDir(UP, 0.5f);
                    float sp = 3 + rand() * 2.5f;
                    spawnDrop(pos.x + (rand() - 0.5f) * 0.3f, pos.y + 0.05f, pos.z + (rand() - 0.5f) * 0.3f, d.x * sp, d.y * sp, d.z * sp, col, 0.02f + rand() * 0.025f, 0.9f, 1, 1.3f, 0);
                }
                ripple(p2, 0.006f, 0.13f, 1.3f, 0.7f, UP, Color.Lerp(col, WHITE, 0.2f), true);
            }
            else if (surface == 2) footstepLin(pos, col, 2, null, 5);
            else
            {
                sprite(puffs, pos.x, pos.y + 0.08f, pos.z, 0.3f, 0.2f, 0, DUST, 0.1f, 0.36f, 0.45f, 0.24f, 3.5f, 0.2f, P_DUST, 0.03f, 1);
                sprite(puffs, pos.x, pos.y + 0.08f, pos.z, -0.3f, 0.2f, 0, DUST, 0.1f, 0.34f, 0.45f, 0.22f, 3.5f, 0.2f, P_DUST, 0.03f, 1);
                grains(pos, UP, 3, 1.4f);
                ringRaw(p2, UP, DUST, 0.45f, 0.35f, R_DUST, 0.35f, 1);
            }
        }

        // kid ⇄ squid transform pop
        public void formPop(Vector3 pos, Color color, bool toSquid = true, bool inInk = false)
        {
            var col = lin(color);
            float y = pos.y + (toSquid ? 0.35f : 0.55f);
            sprite(puffs, pos.x, y, pos.z, 0, toSquid ? -0.2f : 0.6f, 0, Color.Lerp(col, WHITE, 0.35f), 0.22f, 0.62f, 0.26f, inInk ? 0.25f : 0.38f, 5);
            var p2 = new Vector3(pos.x, y, pos.z);
            ringRaw(p2, toCam(p2), Color.Lerp(col, WHITE, 0.4f), 0.5f, 0.16f, R_THIN, 0.7f, 1);
            int n = Mathf.Max(2, Mathf.RoundToInt(5 * q));
            for (int i = 0; i < n; i++)
            {
                float a = ((float)i / n) * TAU + rand() * 0.6f, sp = 1.4f + rand() * 1.2f;
                spawnDrop(pos.x, y, pos.z, Mathf.Cos(a) * sp, 1.2f + rand() * 1.6f, Mathf.Sin(a) * sp, col, 0.022f + rand() * 0.02f, 0.6f, 1, 1, 0);
            }
        }

        // squid slips into its own ink (from the air or from kid form): a crown, a slapped-up sheet, two ripples
        public void dive(Vector3 pos, Color color, float speed = 4)
        {
            var col = lin(color);
            var p2 = new Vector3(pos.x, pos.y + 0.01f, pos.z);
            crown(p2, UP, col, 10 + speed * 0.6f, 2.2f + Mathf.Min(2.5f, speed * 0.18f), 0.036f);
            if (speed > 3) shell(new Vector3(pos.x, pos.y + 0.04f, pos.z), col, 0.12f, 0.34f + Mathf.Min(0.25f, speed * 0.02f), 0.06f, 0.2f, 0.95f, 0, 0, 0.2f, UP, 1);
            ripple(p2, 0.008f + Mathf.Min(0.006f, speed * 0.0006f), 0.15f, 1.5f, 0.85f, UP, Color.Lerp(col, WHITE, 0.2f), true);
            bubblesLin(pos, col, 3);
        }
        public void emerge(Vector3 pos, Color color, float speed = 4)
        {
            var col = lin(color);
            var p2 = new Vector3(pos.x, pos.y + 0.01f, pos.z);
            int n = Mathf.Max(2, Mathf.RoundToInt(8 * q));
            for (int i = 0; i < n; i++)
            {
                var d = coneDir(UP, 0.55f);
                float sp = 2.5f + rand() * 2;
                spawnDrop(pos.x + (rand() - 0.5f) * 0.25f, pos.y + 0.08f, pos.z + (rand() - 0.5f) * 0.25f, d.x * sp, d.y * sp, d.z * sp, col, 0.022f + rand() * 0.026f, 0.9f, 1, 1.3f, 0);
            }
            ripple(p2, 0.007f, 0.14f, 1.3f, 0.75f, UP, Color.Lerp(col, WHITE, 0.2f), true);
        }
        public void bubbles(Vector3 pos, Color color, float n = 3) => bubblesLin(pos, lin(color), n);
        void bubblesLin(Vector3 pos, Color col, float n)
        {
            var cB = Color.Lerp(col, WHITE, 0.55f) * 1.1f;
            int c = Mathf.Max(1, Mathf.RoundToInt(n * q));
            for (int i = 0; i < c; i++)
                sprite(glows, pos.x + (rand() - 0.5f) * 0.5f, pos.y + 0.05f + rand() * 0.05f, pos.z + (rand() - 0.5f) * 0.5f, 0, 0.3f + rand() * 0.3f, 0, cB,
                    0.04f + rand() * 0.04f, 0.08f + rand() * 0.04f, 0.3f + rand() * 0.25f, 0.8f, 1, 0, G_BUBBLE + 1, 0.04f + rand() * 0.1f, 0);
        }

        // squid wall-climb: a drip sliding down the wall + a ripple through the ink on the wall
        public override void climbDrip(Vector3 pos, Vector3 normal, Color color)
        {
            var col = lin(color);
            spawnDrop(pos.x + normal.x * 0.06f + (rand() - 0.5f) * 0.2f, pos.y + (rand() - 0.5f) * 0.2f, pos.z + normal.z * 0.06f + (rand() - 0.5f) * 0.2f,
                normal.x * 0.25f + (rand() - 0.5f) * 0.2f, -0.4f - rand() * 0.6f, normal.z * 0.25f + (rand() - 0.5f) * 0.2f, col, 0.024f + rand() * 0.022f, 1.4f, 0.5f, 1.3f, 0);
            if (rand() < 0.5f) ripple(pos + normal * 0.03f, 0.004f, 0.12f, 0.9f, 0.55f, normal, Color.Lerp(col, WHITE, 0.2f), true);
        }
        // squid pops over the top of a wall: spray flung up and forward
        public void climbPop(Vector3 pos, Vector3 dir, Color color)
        {
            var col = lin(color);
            var v3 = new Vector3(dir.x * 0.5f, 1, dir.z * 0.5f).normalized;
            int n = Mathf.Max(3, Mathf.RoundToInt(10 * q));
            for (int i = 0; i < n; i++)
            {
                var d = coneDir(v3, 0.55f);
                float sp = 2.5f + rand() * 2.5f;
                spawnDrop(pos.x, pos.y + 0.1f, pos.z, d.x * sp, d.y * sp, d.z * sp, col, 0.03f + rand() * 0.03f, 1.0f, 1, 1, 0);
            }
            sprite(puffs, pos.x, pos.y + 0.3f, pos.z, dir.x, 1.2f, dir.z, Color.Lerp(col, WHITE, 0.35f), 0.15f, 0.5f, 0.35f, 0.3f, 4);
        }
        // enemy-ink drip falling off a damaged character
        public void hurtDrip(Vector3 pos, Color color, float size = 0.035f)
        {
            spawnDrop(pos.x, pos.y, pos.z, (rand() - 0.5f) * 0.5f, -0.2f - rand() * 0.4f, (rand() - 0.5f) * 0.5f, lin(color), size * (0.7f + rand() * 0.6f), 1.6f, 1, 1.3f, 0);
        }
        // ink hitting a body: a small sheet of ink bursts off the body and tears, most of the spray carries on through with
        // the shot's momentum and some splashes back toward the shooter; a quick flash so the hit registers at range.
        public void hitSplash(Vector3 pos, Vector3 dir, Color color, float amount = 30, bool killed = false)
        {
            var col = lin(color);
            float k = clamp(amount / 60, 0.3f, 1.5f);
            var v3 = dir; v3.y *= 0.5f; if (v3.sqrMagnitude < 1e-6f) v3 = new Vector3(0, 0, 1); v3.Normalize();
            var v4 = -v3;
            var p2 = pos + v4 * 0.28f;
            shell(p2, col, 0.08f, 0.26f + 0.12f * k, 0.06f, 0.2f, 0.95f, 0, 0, 0.18f);
            int n = Mathf.Max(3, Mathf.RoundToInt((6 + 8 * k) * q));
            for (int i = 0; i < n; i++)
            {
                bool back = i % 3 == 0;
                var d = coneDir(back ? v4 : v3, back ? 1.0f : 0.65f);
                d.y += 0.3f;
                float sp = back ? 1.8f + rand() * 1.8f : 3 + rand() * 3.2f;
                spawnDrop(p2.x, p2.y, p2.z, d.x * sp, d.y * sp, d.z * sp, col, 0.02f + rand() * 0.03f * k, 1.1f, 1, 1.4f, 0);
            }
            sprite(glows, p2.x, p2.y, p2.z, 0, 0, 0, col * 2.6f, 0.25f, 0.45f + 0.15f * k, 0.07f, 1, 0, 0, G_SOFT + 2, 0);
            if (!killed) sprite(puffs, p2.x, p2.y, p2.z, v3.x * 1.5f, 0.3f, v3.z * 1.5f, Color.Lerp(col, WHITE, 0.35f), 0.18f, 0.45f + 0.15f * k, 0.28f, 0.22f, 4);
        }
        // one mist puff (shot trails, spray). (The C# contract names the 5th argument life; it is the JS alpha.)
        public override void mist(Vector3 pos, Vector3 vel, Color color, float size, float life)
        {
            float alpha = life;
            sprite(puffs, pos.x, pos.y, pos.z, vel.x, vel.y, vel.z, Color.Lerp(lin(color), WHITE, 0.4f), size * 0.45f, size * 1.4f, 0.3f + rand() * 0.12f, alpha, 4.5f, 0.2f);
        }
        // shot in flight: faint mist + an occasional shed micro-droplet
        public void shotTrail(Vector3 pos, Vector3 vel, Color color, bool big = false)
        {
            var col = lin(color);
            float s = big ? 0.3f : 0.14f;
            sprite(puffs, pos.x, pos.y, pos.z, vel.x * 0.06f, vel.y * 0.06f + 0.1f, vel.z * 0.06f, Color.Lerp(col, WHITE, 0.42f), s * 0.5f, s * 1.5f, big ? 0.4f : 0.26f, big ? 0.3f : 0.2f, 5, 0.1f);
            if (rand() < (big ? 0.8f : 0.35f)) spawnDrop(pos.x, pos.y, pos.z, vel.x * 0.25f + (rand() - 0.5f), vel.y * 0.25f, vel.z * 0.25f + (rand() - 0.5f), col, big ? 0.03f + rand() * 0.02f : 0.016f + rand() * 0.012f, 0.8f, 1, 1.4f, F_QUIET);
        }
        // empty tank: a dry wisp from the muzzle
        public void dryFire(Vector3 pos, Vector3 dir)
        {
            sprite(puffs, pos.x, pos.y, pos.z, dir.x * 0.8f, dir.y * 0.8f + 0.3f, dir.z * 0.8f, DUST, 0.05f, 0.22f, 0.35f, 0.35f, 5, 0.3f, P_DUST, 0.02f, 1);
        }

        // ---- charger
        public override void chargeGlow(Vector3 pos, Color color, float k)
        {
            var col = lin(color);
            float flick = 0.85f + 0.15f * Mathf.Sin(_time * 40);
            var cB = Color.Lerp(col, WHITE, 0.2f + 0.4f * k) * (1.5f + 2.5f * k);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, cB, (0.07f + 0.2f * k) * flick, (0.07f + 0.2f * k) * flick, Mathf.Max(0.03f, _dt * 1.6f), 1, 0, 0, G_SOFT + 1 + 3 * k, 0, 0);
            // energy gathering: sparks converge on the muzzle
            int n = Mathf.FloorToInt((10 + 36 * k) * _dt * Mathf.Max(0.5f, q) + rand());
            cB = Color.Lerp(col, WHITE, 0.5f) * 2.2f;
            while (n-- > 0)
            {
                var d = randSphere();
                float r = 0.3f + rand() * 0.25f;
                sprite(glows, pos.x + d.x * r, pos.y + d.y * r, pos.z + d.z * r, -d.x * r / 0.17f, -d.y * r / 0.17f, -d.z * r / 0.17f, cB, 0.05f, 0.02f, 0.17f, 1, 0, 0, G_SOFT + 1, 0.03f, 0);
            }
        }
        public override void chargeFull(Vector3 pos, Color color)
        {
            var col = lin(color);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.5f) * 3.2f, 1.0f, 0.5f, 0.32f, 1, 0, 0, G_STAR + 3, 0, 0.6f);
            ringRaw(pos, toCam(pos), Color.Lerp(col, WHITE, 0.35f), 0.6f, 0.2f, R_THIN, 0.9f, 1);
            var cB = Color.Lerp(col, WHITE, 0.5f) * 2;
            for (int i = 0; i < 8; i++)
            {
                var d = randSphere();
                sprite(glows, pos.x, pos.y, pos.z, d.x * 2.2f, d.y * 2.2f, d.z * 2.2f, cB, 0.12f, 0.05f, 0.3f, 1, 3, 0, G_STAR + 1, 0, 2);
            }
        }
        // charger laser sight hitting a surface (immediate)
        public void laserDot(Vector3 pos, Vector3 normal, Color color, float k = 0.5f)
        {
            var col = lin(color);
            float pulse = 0.8f + 0.2f * Mathf.Sin(_time * 22);
            var p2 = pos + normal * 0.03f;
            sprite(glows, p2.x, p2.y, p2.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.35f) * (2 + 2 * k), (0.08f + 0.1f * k) * pulse, (0.08f + 0.1f * k) * pulse, Mathf.Max(0.03f, _dt * 1.6f), 1, 0, 0, G_STAR + 1 + 2 * k, 0, 0);
            markLin(p2, normal, col, 0.12f + 0.12f * k, R_BLOT, 0.5f, 0, 1, 0.3f);
        }
        public void beamImpact(Vector3 pos, Vector3 normal, Color color, float charge = 1)
        {
            var col = lin(color);
            float c = clamp(charge, 0, 1);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, col * 4, 0.4f + 0.5f * c, 0.9f + 0.6f * c, 0.12f, 1, 0, 0, G_SOFT + 4, 0);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.5f) * 2.6f, 0.9f, 0.4f, 0.22f, 1, 0, 0, G_STAR + 3, 0, 1);
            var p2 = pos + normal * 0.02f;
            ringRaw(p2, normal, col, 0.55f + 0.6f * c, 0.3f, R_WAVE, 0.95f, 1);
            ringRaw(p2, normal, col, 0.9f + c, 0.2f, R_THIN, 0.8f, 1);
            int n = Mathf.Max(3, Mathf.RoundToInt((8 + 10 * c) * q));
            for (int i = 0; i < n; i++)
            {
                var d = coneDir(normal, 0.95f);
                float sp = 3 + rand() * 3.5f;
                spawnDrop(p2.x, p2.y, p2.z, d.x * sp, d.y * sp, d.z * sp, col, 0.03f + rand() * 0.04f, 1.1f, 1, 1, 0);
            }
        }
        // mist + drizzle along a fired charger beam
        public void beamTrail(Vector3 from, Vector3 to, Color color, float charge = 1)
        {
            var col = lin(color);
            var v3 = to - from;
            float len = v3.magnitude;
            if (len < 0.5f) return;
            v3 /= len;
            float step = 0.75f; int n = Mathf.Min(40, Mathf.FloorToInt(len / step));
            var cB = Color.Lerp(col, WHITE, 0.45f);
            for (int i = 1; i <= n; i++)
            {
                float d = i * step - rand() * 0.3f;
                float px = from.x + v3.x * d, py = from.y + v3.y * d, pz = from.z + v3.z * d;
                if (i % 2 == 0 || q >= 1) sprite(puffs, px, py, pz, (rand() - 0.5f) * 0.3f, 0.15f, (rand() - 0.5f) * 0.3f, cB, 0.06f, 0.2f + 0.1f * charge, 0.3f + rand() * 0.2f, 0.28f, 4, 0.1f);
                if (rand() < 0.45f * q) spawnDrop(px, py, pz, (rand() - 0.5f) * 0.6f, -0.5f - rand(), (rand() - 0.5f) * 0.6f, col, 0.016f + rand() * 0.018f, 0.9f, 1, 1.4f, F_QUIET);
            }
        }

        // ---- roller: wet spray flung off the drum front while rolling (call per frame; k = speed / roll speed)
        public void rollerSpray(Vector3 pos, Vector3 fwd, float width, Color color, float k = 1)
        {
            var col = lin(color);
            float rx = fwd.z, rz = -fwd.x;
            int n = Mathf.FloorToInt((30 * k) * q * _dt + rand());
            while (n-- > 0)
            {
                float o = (rand() - 0.5f) * width;
                float sp = 1.6f + rand() * 2.2f;
                float sg = Mathf.Sign(o);
                spawnDrop(pos.x + rx * o + fwd.x * 0.05f, pos.y + 0.1f, pos.z + rz * o + fwd.z * 0.05f,
                    fwd.x * sp * k + rx * sg * 0.7f, 1.4f + rand() * 1.8f, fwd.z * sp * k + rz * sg * 0.7f, col, 0.025f + rand() * 0.03f, 1.0f, 1, 1, rand() < 0.3f ? F_PAINT : 0);
            }
            if (rand() < 8 * _dt * k)
            {
                float s = rand() < 0.5f ? -1 : 1;
                sprite(puffs, pos.x + rx * s * width * 0.5f, pos.y + 0.15f, pos.z + rz * s * width * 0.5f, rx * s * 0.8f + fwd.x, 0.5f, rz * s * 0.8f + fwd.z, Color.Lerp(col, WHITE, 0.4f), 0.1f, 0.35f, 0.3f, 0.28f, 4);
            }
        }
        // roller flick: a wide curtain of spray (droplets that paint where they land)
        public void flickCurtain(Vector3 pos, Vector3 dir, Color color, float spreadDeg = 50)
        {
            var col = lin(color);
            int paint = paintEffects ? F_PAINT : 0;
            float yaw = Mathf.Atan2(dir.x, dir.z), spread = spreadDeg * Mathf.PI / 180;
            int n = Mathf.Max(6, Mathf.RoundToInt(30 * q));
            for (int i = 0; i < n; i++)
            {
                float t = ((float)i / (n - 1)) * 2 - 1;
                float a = yaw + t * spread * 0.55f + (rand() - 0.5f) * 0.08f;
                float up = 0.35f + rand() * 0.35f, sp = 6 + rand() * 5 * (1 - 0.4f * Mathf.Abs(t));
                float cu = Mathf.Cos(up);
                float sz = 0.03f + rand() * 0.04f;
                spawnDrop(pos.x + Mathf.Sin(a) * 0.4f, pos.y + (rand() - 0.3f) * 0.4f, pos.z + Mathf.Cos(a) * 0.4f, Mathf.Sin(a) * cu * sp, Mathf.Sin(up) * sp, Mathf.Cos(a) * cu * sp, col, sz, 1.4f, 1, 1.2f, sz > 0.055f ? paint : 0);
            }
            var cB = Color.Lerp(col, WHITE, 0.4f);
            for (int i = 0; i < 3; i++)
            {
                float a = yaw + (i - 1) * spread * 0.35f;
                sprite(puffs, pos.x + Mathf.Sin(a) * 0.8f, pos.y + 0.2f, pos.z + Mathf.Cos(a) * 0.8f, Mathf.Sin(a) * 3, 1.0f, Mathf.Cos(a) * 3, cB, 0.2f, 0.7f, 0.4f, 0.3f, 4);
            }
        }

        // ---- bombs
        public override void dangerRing(Vector3 pos, Vector3 normal, Color color, float radius, float k) => markLin(pos, normal, lin(color), radius, R_DANGER, 0.95f, k, 1, 0.37f);
        public override void beepPulse(Vector3 pos, Color color, float radius, float k) => beepPulse(pos, null, UP, color, radius, k);
        public void beepPulse(Vector3 bombPos, Vector3? groundPos, Vector3 normal, Color color, float radius = 3.1f, float k = 0)
        {
            var col = lin(color);
            sprite(glows, bombPos.x, bombPos.y, bombPos.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.3f) * (3 + 3 * k), 0.35f, 0.8f + 0.4f * k, 0.14f, 1, 0, 0, G_SOFT + 2 + 3 * k, 0);
            if (groundPos.HasValue) ringRaw(groundPos.Value, normal.sqrMagnitude > 0 ? normal : UP, col, radius, 0.32f, R_THIN, 0.55f + 0.35f * k, 1.2f);
        }
        public override void bombTrail(Vector3 pos, Vector3 vel, Color color)
        {
            var col = lin(color);
            if (rand() < 0.5f * q + 0.2f) spawnDrop(pos.x, pos.y, pos.z, vel.x * 0.1f + (rand() - 0.5f) * 0.6f, vel.y * 0.1f, vel.z * 0.1f + (rand() - 0.5f) * 0.6f, col, 0.02f + rand() * 0.02f, 0.8f, 1, 1.2f, 0);
            if (rand() < 0.35f) sprite(puffs, pos.x, pos.y, pos.z, 0, 0.2f, 0, Color.Lerp(col, WHITE, 0.45f), 0.06f, 0.2f, 0.25f, 0.22f, 4);
        }
        public override void bounceSplash(Vector3 pos, Vector3 normal, Color color)
        {
            var col = lin(color);
            crown(pos, normal, col, 6, 2, 0.03f);
            ripple(pos + normal * 0.01f, 0.006f, 0.12f, 1.2f, 0.6f, normal, col, true);
        }

        // ---- bucket / slosher: a wave glob in flight sheds glossy drops (no mist: it is a heavy pour, not a spray)
        public void sloshTrail(Vector3 pos, Vector3 vel, Color color, bool head = false)
        {
            var col = lin(color);
            int n = head ? 2 : (rand() < 0.6f ? 1 : 0);
            while (n-- > 0)
                spawnDrop(pos.x + (rand() - 0.5f) * 0.08f, pos.y - 0.04f, pos.z + (rand() - 0.5f) * 0.08f,
                    vel.x * 0.25f + (rand() - 0.5f) * 0.8f, vel.y * 0.2f - 0.5f, vel.z * 0.25f + (rand() - 0.5f) * 0.8f, col, (head ? 0.026f : 0.018f) + rand() * 0.016f, 1.1f, 1, 1.5f, 0);
        }

        // ---- dodge roll push-off (the twins' roll emits weapon:dodge): ink slapped back against the roll and out to the
        // sides, a low crown sheet at the feet, a ripple through the ink
        public void dodgeSplash(Vector3 pos, Vector3 dir, Color color)
        {
            var col = lin(color);
            var p2 = new Vector3(pos.x, pos.y + 0.03f, pos.z);
            var v3 = new Vector3(-dir.x * 0.8f, 0.9f, -dir.z * 0.8f).normalized;
            int n = Mathf.Max(4, Mathf.RoundToInt(14 * q));
            for (int i = 0; i < n; i++)
            {
                var d = coneDir(v3, 1.05f);
                float sp = 2.4f + rand() * 2.8f;
                spawnDrop(p2.x, p2.y + 0.05f, p2.z, d.x * sp, d.y * sp, d.z * sp, col, 0.02f + rand() * 0.026f, 1.0f, 1, 1.4f, rand() < 0.25f ? F_PAINT : 0);
            }
            shell(p2, col, 0.12f, 0.5f, 0.06f, 0.2f, 0.95f, 0, 0, 0.2f, UP, 1);
            ripple(p2, 0.008f, 0.15f, 1.6f, 0.8f, UP, col, true);
        }

        // ---- Tidal Slam
        public void slamLaunch(Vector3 pos, Color color)
        {
            var col = lin(color);
            var p2 = new Vector3(pos.x, pos.y + 0.02f, pos.z);
            ringRaw(p2, UP, col, 1.5f, 0.4f, R_WAVE, 0.9f, 1.1f);
            ripple(p2, 0.01f, 0.2f, 1.8f, 0.9f, UP, Color.Lerp(col, WHITE, 0.2f), true);
            int n = Mathf.Max(6, Mathf.RoundToInt(18 * q));
            for (int i = 0; i < n; i++)
            {
                var d = coneDir(UP, 0.45f);
                float sp = 5 + rand() * 5;
                spawnDrop(pos.x + (rand() - 0.5f) * 0.4f, pos.y + 0.1f, pos.z + (rand() - 0.5f) * 0.4f, d.x * sp, d.y * sp, d.z * sp, col, 0.035f + rand() * 0.045f, 1.4f, 1, 1.3f, 0);
            }
            var cB = Color.Lerp(col, WHITE, 0.35f);
            for (int i = 0; i < 3; i++) sprite(puffs, pos.x, pos.y + 0.3f, pos.z, (rand() - 0.5f) * 2, 1.5f + rand(), (rand() - 0.5f) * 2, cB, 0.3f, 0.9f, 0.5f, 0.32f, 3);
        }
        // hovering at the apex: energy gathering around the body (per frame, k 0..1)
        public void slamCharge(Vector3 pos, Color color, float k = 0.5f)
        {
            var col = lin(color);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.25f) * (1.6f + 2 * k), 0.9f + 0.6f * k, 0.9f + 0.6f * k, Mathf.Max(0.03f, _dt * 1.6f), 0.8f, 0, 0, G_SOFT + 1 + 2 * k, 0, 0);
            int n = Mathf.FloorToInt(40 * _dt * Mathf.Max(0.5f, q) + rand());
            var cB = Color.Lerp(col, WHITE, 0.5f) * 2.4f;
            while (n-- > 0)
            {
                var d = randSphere();
                float r = 1.2f + rand() * 0.6f;
                sprite(glows, pos.x + d.x * r, pos.y + d.y * r * 0.7f, pos.z + d.z * r, -d.x * r / 0.22f, -d.y * r * 0.7f / 0.22f, -d.z * r / 0.22f, cB, 0.14f, 0.05f, 0.22f, 1, 0, 0, G_STAR + 1, 0.03f, 2);
            }
        }
        // plummeting: speed streaks trailing above the body (per frame)
        public void slamFall(Vector3 pos, Color color)
        {
            var cB = Color.Lerp(lin(color), WHITE, 0.45f);
            int n = Mathf.Max(1, Mathf.RoundToInt(3 * q));
            while (n-- > 0)
            {
                float a = rand() * TAU, r = 0.25f + rand() * 0.4f;
                spawnDrop(pos.x + Mathf.Cos(a) * r, pos.y + 0.6f + rand() * 1.2f, pos.z + Mathf.Sin(a) * r, 0, -14 - rand() * 4, 0, cB, 0.018f + rand() * 0.015f, 0.14f, 0, 3.4f, F_NOCOL | F_QUIET);
            }
        }
        // extra impact layers on top of explosion(): staggered ground waves, a dust ring, heavy painting gloops, a short geyser
        public void slamWave(Vector3 pos, Color color, float radius = 5.2f)
        {
            var col = lin(color);
            float R = radius;
            if (!probeDown(new Vector3(pos.x, pos.y + 0.5f, pos.z), 2.5f, out var p5, out var n6)) { p5 = pos; n6 = UP; }
            ringRaw(p5, n6, col, R * 1.45f, 0.6f, R_WAVE, 0.95f, 1.4f);
            after(0.1f, OP_RING, p5, n6, col, R * 1.85f, 0.5f, R_THIN);
            ripple(p5, 0.016f, 0.32f, 3.2f, 1.3f, n6, col, true);
            var sc = Color.Lerp(DUST, col, 0.25f);
            ringRaw(p5, n6, sc, R * 1.1f, 0.7f, R_DUST, 0.55f, 1);
            dustRing(p5, sc, 14, 6);
            int paint = paintEffects ? F_PAINT : 0;
            int n = Mathf.Max(6, Mathf.RoundToInt(20 * q));
            for (int i = 0; i < n; i++)
            {
                float a = ((float)i / n) * TAU + rand() * 0.3f, sp = 5 + rand() * 4;
                spawnDrop(p5.x + Mathf.Cos(a) * 0.6f, p5.y + 0.3f, p5.z + Mathf.Sin(a) * 0.6f, Mathf.Cos(a) * sp, 4 + rand() * 3, Mathf.Sin(a) * sp, col, 0.1f + rand() * 0.06f, 2.2f, 1, 1.1f, paint);
            }
            beam(p5, col * 1.2f, 1.3f, 5.5f, 0.6f);
        }

        // ---- Ink Tempest
        public void stormStart(Vector3 pos, Color color, float radius = 3.4f)
        {
            var col = lin(color);
            var cB = Color.Lerp(col, WHITE, 0.2f);
            for (int i = 0; i < Mathf.RoundToInt(10 * q) + 2; i++)
            {
                float a = rand() * TAU, r = rand() * radius * 0.6f;
                sprite(puffs, pos.x + Mathf.Cos(a) * r, pos.y + (rand() - 0.5f) * 0.6f, pos.z + Mathf.Sin(a) * r, Mathf.Cos(a) * 3.4f, (rand() - 0.3f) * 1.5f, Mathf.Sin(a) * 3.4f, cB, radius * 0.25f, radius * 0.6f, 0.7f + rand() * 0.4f, 0.4f, 2.5f, 0, P_MIST, 0.05f, 0.4f);
            }
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, col * 3, radius * 0.5f, radius * 1.3f, 0.25f, 1, 0, 0, G_SOFT + 3, 0);
            ringRaw(pos, toCam(pos), col, radius * 1.4f, 0.3f, R_THIN, 0.8f, 1.3f);
        }
        // extra long, bright rain streaks under a storm cloud so the downpour reads from across the map (call per frame)
        public void rainSheet(Vector3 pos, float radius, Color color, float dt)
        {
            var cB = Color.Lerp(lin(color), WHITE, 0.35f);
            int n = Mathf.FloorToInt(radius * radius * 3.2f * q * dt + rand());
            while (n-- > 0)
            {
                float a = rand() * TAU, r = Mathf.Sqrt(rand()) * radius * 0.95f;
                spawnDrop(pos.x + Mathf.Cos(a) * r, pos.y - 0.4f - rand() * 0.5f, pos.z + Mathf.Sin(a) * r, 0.35f, -19 - rand() * 4, 0.12f, cB, 0.022f + rand() * 0.012f, 1.0f, 1, 5.5f, F_QUIET);
            }
        }
        public void stormPuddle(Vector3 pos, Vector3 normal, Color color)
        {
            var col = lin(color);
            var n0 = normal.sqrMagnitude > 0 ? normal : UP;
            var p2 = pos + n0 * 0.01f;
            ripple(p2, 0.004f + rand() * 0.003f, 0.09f, 0.8f, 0.5f, n0, Color.Lerp(col, WHITE, 0.15f), true);
            if (rand() < 0.35f) crown(p2, n0, col, 2, 1.4f, 0.02f, F_QUIET);
        }
        // a flicker inside the cloud
        public void stormFlash(Vector3 pos, Color color, float radius = 3.4f)
        {
            var cB = Color.Lerp(lin(color), WHITE, 0.5f) * 2.5f;
            sprite(glows, pos.x + (rand() - 0.5f) * radius, pos.y + (rand() - 0.3f) * 0.8f, pos.z + (rand() - 0.5f) * radius, 0, 0, 0, cB, radius * 0.4f, radius * 0.7f, 0.12f, 1, 0, 0, G_SOFT + 1, 0);
        }

        // ---- super jump
        public void superJumpCharge(Vector3 pos, Color color, float k = 0.5f)
        {
            var col = lin(color);
            float qq = Mathf.Max(0.5f, q);
            // rising spiral of sparkles + droplets
            int n = Mathf.FloorToInt((24 + 30 * k) * _dt * qq + rand());
            var cB = Color.Lerp(col, WHITE, 0.5f) * 2.2f;
            while (n-- > 0)
            {
                float a = _time * 9 + rand() * TAU, r = 0.75f - 0.35f * k + rand() * 0.15f;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                sprite(glows, pos.x + c * r, pos.y + 0.1f + rand() * 0.4f, pos.z + s * r, -s * 2.4f, 2.5f + 2 * k, c * 2.4f, cB, 0.12f, 0.05f, 0.4f, 1, 1.5f, 0, G_STAR + 1, 0.03f, 1.5f);
            }
            n = Mathf.FloorToInt((14 + 24 * k) * _dt * qq + rand());
            while (n-- > 0)
            {
                float a = rand() * TAU, r = 0.5f + rand() * 0.3f;
                spawnDrop(pos.x + Mathf.Cos(a) * r, pos.y + 0.05f, pos.z + Mathf.Sin(a) * r, -Mathf.Sin(a) * 1.8f, 2.5f + rand() * 3 * (0.5f + k), Mathf.Cos(a) * 1.8f, col, 0.025f + rand() * 0.025f, 0.7f, 0.8f, 1.3f, F_QUIET);
            }
            sprite(glows, pos.x, pos.y + 0.45f, pos.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.2f) * (1.4f + 2 * k), 0.7f + 0.5f * k, 0.7f + 0.5f * k, Mathf.Max(0.03f, _dt * 1.6f), 0.7f, 0, 0, G_SOFT + 2 * k, 0, 0);
            if (rand() < 5 * _dt) ringRaw(new Vector3(pos.x, pos.y + 0.02f, pos.z), UP, col, 1.1f + 0.4f * k, 0.35f, R_THIN, 0.7f, 1);
        }
        public void superJumpLaunch(Vector3 pos, Color color)
        {
            var col = lin(color);
            beam(pos, col * 1.3f, 0.9f, 12, 0.8f);
            var p2 = new Vector3(pos.x, pos.y + 0.02f, pos.z);
            ringRaw(p2, UP, col, 2.2f, 0.45f, R_WAVE, 0.95f, 1.2f);
            ringRaw(p2, UP, col, 2.9f, 0.3f, R_THIN, 0.8f, 1);
            int n = Mathf.Max(8, Mathf.RoundToInt(30 * q));
            for (int i = 0; i < n; i++)
            {
                var d = coneDir(UP, 0.35f);
                float sp = 9 + rand() * 7;
                spawnDrop(pos.x + (rand() - 0.5f) * 0.5f, pos.y + 0.1f, pos.z + (rand() - 0.5f) * 0.5f, d.x * sp, d.y * sp, d.z * sp, col, 0.035f + rand() * 0.05f, 1.6f, 1, 1.5f, 0);
            }
            var cB = Color.Lerp(col, WHITE, 0.3f);
            for (int i = 0; i < Mathf.RoundToInt(6 * q) + 1; i++)
            {
                float a = rand() * TAU;
                sprite(puffs, pos.x + Mathf.Cos(a) * 0.5f, pos.y + 0.2f, pos.z + Mathf.Sin(a) * 0.5f, Mathf.Cos(a) * 3, 0.8f, Mathf.Sin(a) * 3, cB, 0.3f, 0.9f, 0.6f, 0.4f, 3);
            }
            sprite(glows, pos.x, pos.y + 0.6f, pos.z, 0, 0, 0, col * 4, 1.2f, 2.4f, 0.22f, 1, 0, 0, G_SOFT + 4, 0);
        }
        public override void superJumpTrail(Vector3 pos, Vector3 vel, Color color)
        {
            var col = lin(color);
            int n = Mathf.Max(1, Mathf.RoundToInt(2 * q));
            while (n-- > 0) spawnDrop(pos.x + (rand() - 0.5f) * 0.3f, pos.y + (rand() - 0.5f) * 0.3f, pos.z + (rand() - 0.5f) * 0.3f, vel.x * 0.15f + (rand() - 0.5f), vel.y * 0.15f, vel.z * 0.15f + (rand() - 0.5f), col, 0.03f + rand() * 0.035f, 1.1f, 1, 1.4f, 0);
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, Color.Lerp(col, WHITE, 0.2f) * 2.2f, 0.55f, 0.3f, 0.16f, 0.9f, 0, 0, G_SOFT + 1.5f, 0);
            if (rand() < 0.5f) sprite(puffs, pos.x, pos.y, pos.z, 0, 0.2f, 0, Color.Lerp(col, WHITE, 0.35f), 0.2f, 0.55f, 0.45f, 0.3f, 3);
        }
        // landing target seen by everyone (immediate): ground reticle + light pillar
        public void jumpMarker(Vector3 pos, Color color, float t = 0)
        {
            var col = lin(color);
            var p2 = new Vector3(pos.x, pos.y + 0.03f, pos.z);
            markLin(p2, UP, col, 1.5f, R_TARGET, 1, t, 1, 0.5f);
            pillar(p2, col * 1.5f, 0.5f, 9, 0.55f + 0.15f * Mathf.Sin(_time * 6), 0.4f);
        }
        public override void superJumpLand(Vector3 pos, Color color)
        {
            var col = lin(color);
            var p2 = new Vector3(pos.x, pos.y + 0.02f, pos.z);
            ringRaw(p2, UP, col, 2.4f, 0.45f, R_WAVE, 0.95f, 1.2f);
            ringRaw(p2, UP, col, 3.0f, 0.3f, R_THIN, 0.8f, 1);
            crown(p2, UP, col, 26, 4.2f, 0.045f);
            shell(new Vector3(pos.x, pos.y + 0.1f, pos.z), col, 0.2f, 0.9f, 0.08f, 0.3f, 0.95f, 0, 0, 0.18f, UP, 1);
            ripple(p2, 0.013f, 0.24f, 2.4f, 1.1f, UP, col, true);
            sprite(glows, pos.x, pos.y + 0.5f, pos.z, 0, 0, 0, col * 3, 0.8f, 1.8f, 0.18f, 1, 0, 0, G_SOFT + 3, 0);
            dustRing(p2, Color.Lerp(DUST, col, 0.2f), 8, 3);
        }

        // the victim's squid ghost floating up out of the splat
        public void ghost(Vector3 pos, Color color)
        {
            sprite(puffs, pos.x, pos.y + 0.35f, pos.z, 0, 0.5f, 0, Color.Lerp(lin(color), WHITE, 0.3f), 0.55f, 0.85f, 1.5f, 0.8f, 1.2f, 0.9f, P_GHOST, 0.18f, 0, 0.35f, 0.6f);
        }
        // falling into the sea
        public void waterSplash(Vector3 pos, float size = 1)
        {
            var p2 = new Vector3(pos.x, waterY + 0.02f, pos.z);
            crown(p2, UP, WATER, 22 * size, 4 + 2 * size, 0.06f);
            ringRaw(p2, UP, FOAM, 1.2f * size, 0.6f, R_RIPPLE, 0.8f, 1);
            after(0.12f, OP_RING, p2, UP, FOAM, 2.2f * size, 0.9f, R_RIPPLE);
            ringRaw(p2, UP, FOAM, 0.6f * size, 0.4f, R_DISC, 0.7f, 1);
            for (int i = 0; i < Mathf.RoundToInt(5 * q) + 1; i++) sprite(puffs, pos.x + (rand() - 0.5f), waterY + 0.4f, pos.z + (rand() - 0.5f), (rand() - 0.5f) * 1.5f, 1.5f + rand(), (rand() - 0.5f) * 1.5f, FOAM, 0.3f, 1.0f, 0.9f + rand() * 0.4f, 0.4f, 2, 0.1f);
            int n = Mathf.Max(3, Mathf.RoundToInt(8 * q));
            for (int i = 0; i < n; i++)
            {
                var d = coneDir(UP, 0.25f);
                float sp = 6 + rand() * 4 * size;
                spawnDrop(pos.x + (rand() - 0.5f) * 0.4f, waterY + 0.1f, pos.z + (rand() - 0.5f) * 0.4f, d.x * sp, d.y * sp, d.z * sp, FOAM, 0.05f + rand() * 0.05f, 1.6f, 1, 1.4f, F_NOCOL);
            }
        }
        // something small hitting the sea (shots, bombs)
        public override void waterPlop(Vector3 pos, float size)
        {
            var p2 = new Vector3(pos.x, waterY + 0.02f, pos.z);
            ringRaw(p2, UP, FOAM, 0.35f + size, 0.5f, R_RIPPLE, 0.7f, 1);
            crown(p2, UP, WATER, 4 + size * 8, 1.8f + size * 2, 0.03f, F_NOCOL);
        }

        // special gauge full: glints swirling around the character (call at ~10–14 Hz per character)
        public void specialSparkle(Vector3 pos, Color color, float height = 1.5f)
        {
            var col = lin(color);
            float a = rand() * TAU, r = 0.38f + rand() * 0.18f, y = 0.2f + rand() * height;
            sprite(glows, pos.x + Mathf.Cos(a) * r, pos.y + y, pos.z + Mathf.Sin(a) * r, -Mathf.Sin(a) * 0.6f, 0.45f + rand() * 0.3f, Mathf.Cos(a) * 0.6f, Color.Lerp(col, WHITE, 0.35f) * 2.4f, 0.26f + rand() * 0.12f, 0.07f, 0.5f + rand() * 0.2f, 1, 0.5f, 0, G_STAR + 1.5f, 0.08f, 3);
            if (rand() < 0.35f)
                sprite(glows, pos.x + Mathf.Cos(a + 2) * r * 0.8f, pos.y + y * 0.6f, pos.z + Mathf.Sin(a + 2) * r * 0.8f, 0, 0.8f, 0, col * 2, 0.07f, 0.03f, 0.6f, 1, 0.5f, 0, G_SOFT + 1, 0.05f, 0);
        }
        // standing in enemy ink: sticky bubbles popping at the feet
        public void enemyInkSizzle(Vector3 pos, Color color) => enemyInkSizzleLin(pos, lin(color));
        void enemyInkSizzleLin(Vector3 pos, Color col)
        {
            var cB = Color.Lerp(col, WHITE, 0.35f) * 1.3f;
            int n = 1 + (rand() < 0.5f ? 1 : 0);
            for (int i = 0; i < n; i++)
            {
                float a = rand() * TAU, r = 0.12f + rand() * 0.25f;
                sprite(glows, pos.x + Mathf.Cos(a) * r, pos.y + 0.04f, pos.z + Mathf.Sin(a) * r, 0, 0.22f + rand() * 0.2f, 0, cB, 0.035f + rand() * 0.03f, 0.07f + rand() * 0.03f, 0.28f + rand() * 0.18f, 0.85f, 1, 0, G_BUBBLE + 1, 0.05f, 0);
            }
            if (rand() < 0.3f) spawnDrop(pos.x + (rand() - 0.5f) * 0.3f, pos.y + 0.04f, pos.z + (rand() - 0.5f) * 0.3f, (rand() - 0.5f) * 0.4f, 0.8f + rand() * 0.6f, (rand() - 0.5f) * 0.4f, col, 0.018f + rand() * 0.012f, 0.4f, 1, 1, F_QUIET);
        }

        // ---- ambient
        // a wave slapping the deck edge. pos: on the wall at the waterline; outward: unit horizontal normal pointing out to sea.
        public void seaSpray(Vector3 pos, Vector3 outward, float strength = 1)
        {
            float s = clamp(strength, 0.3f, 1.6f);
            float ax = -outward.z, az = outward.x;   // along the edge
            int n = Mathf.Max(6, Mathf.RoundToInt((16 + 20 * s) * q));
            float along0 = (rand() - 0.5f) * 0.6f;
            for (int i = 0; i < n; i++)
            {
                float along = along0 + (rand() - 0.5f) * 2.6f * s, up = (7.5f + rand() * 4.5f) * (0.75f + 0.3f * s), outK = 0.3f + rand() * 1.6f;
                spawnDrop(pos.x + ax * along + outward.x * 0.12f, pos.y + rand() * 0.25f, pos.z + az * along + outward.z * 0.12f,
                    outward.x * outK + ax * (rand() - 0.5f) * 1.4f, up, outward.z * outK + az * (rand() - 0.5f) * 1.4f, FOAM, 0.03f + rand() * 0.06f, 2.2f, 1, 1.25f, F_NOCOL | (rand() < 0.3f ? 0 : F_QUIET));
            }
            // foam curtain: soft white plumes that climb past the edge, hang, and drift off with the breeze
            int m = Mathf.Max(3, Mathf.RoundToInt((5 + 4 * s) * q));
            for (int i = 0; i < m; i++)
            {
                float along = along0 + (rand() - 0.5f) * 2.8f * s, h = rand();
                sprite(puffs, pos.x + ax * along + outward.x * (0.25f + h * 0.4f), pos.y + 0.8f + h * 1.6f * s, pos.z + az * along + outward.z * (0.25f + h * 0.4f),
                    outward.x * 0.7f + 0.25f, (2.6f + rand() * 2.2f) * s, outward.z * 0.7f + 0.1f, FOAM, 0.4f * s, (1.1f + rand() * 0.7f) * s, 1.0f + rand() * 0.6f, 0.42f, 2.2f, -1.2f, P_MIST, 0.06f, 0.4f, 0.3f);
            }
            var p2 = new Vector3(pos.x + outward.x * 0.8f, waterY + 0.03f, pos.z + outward.z * 0.8f);
            ringRaw(p2, UP, FOAM, 1.5f * s + 0.5f, 0.9f, R_RIPPLE, 0.8f, 1);
            ringRaw(p2, UP, FOAM, 0.9f * s, 0.55f, R_DISC, 0.5f, 1);
            after(0.18f, OP_RING, p2, UP, FOAM, 2.4f * s + 0.6f, 0.9f, R_RIPPLE);
        }
        public void feather(Vector3 pos)
        {
            sprite(puffs, pos.x, pos.y, pos.z, (rand() - 0.5f) * 0.4f, -0.25f, (rand() - 0.5f) * 0.4f, FEATHER, 0.24f, 0.24f, 11 + rand() * 4, 0.97f, 1.6f, -0.7f, P_FEATHER, 0.5f, 1.8f, 0.9f, 1.5f);
        }
        // sun glint on wet ink (or any glossy surface)
        public override void glint(Vector3 pos, Color color, float size)
        {
            sprite(glows, pos.x, pos.y, pos.z, 0, 0, 0, Color.Lerp(lin(color), WHITE, 0.6f) * 2.6f, size * 0.4f, size, 0.35f + rand() * 0.2f, 1, 0, 0, G_STAR + 2, 0.12f, 0.8f);
        }

        // =================================================================== frame
        // Pipeline warm-up (port only): the first frame draws one invisible member of every pool far under the world, so
        // their GPU pipelines (Vulkan PSOs: the shipped traces in Resources/Pso predate the FX) are built behind the title /
        // match intro instead of on the first shot of a match (measured: a 1 s stall on the phone).
        bool _warmed;
        void prewarm()
        {
            _warmed = true;
            var deep = new Vector3(0, -500, 0); var c = new Color(0, 0, 0, 1);
            spawnDrop(0, -500, 0, 0, 0, 0, c, 0.01f, 0.1f, 0, 1, F_NOCOL | F_QUIET);
            sprite(puffs, 0, -500, 0, 0, 0, 0, c, 0.01f, 0.01f, 0.1f, 0);
            sprite(glows, 0, -500, 0, 0, 0, 0, c, 0.01f, 0.01f, 0.1f, 0);
            ringRaw(deep, UP, c, 0.01f, 0.1f, R_THIN, 0, 1);
            shell(deep, c, 0.01f, 0.01f, 0.05f, 0.1f, 1, 0);
            beam(deep, c, 0.01f, 0.01f, 0.1f);
        }

        public override void update(float dt)
        {
            if (!_warmed) prewarm();
            bool paused = G.match != null && G.match.paused;
            if (!paused && dt > 0)
            {
                dt = Mathf.Min(dt, 0.05f);
                _dt = dt;
                _time += dt;
                _checks = 0;
                runSchedule(dt);
                updateDrops(dt);
                updateSprites(puffs, dt, false);
                updateSprites(glows, dt, true);
                updateRings(dt);
                updateShells(dt);
                updateBeams(dt);
                pkD = Mathf.Max(pkD, dN); pkP = Mathf.Max(pkP, puffs.n); pkG = Mathf.Max(pkG, glows.n); pkR = Mathf.Max(pkR, rN); pkS = Mathf.Max(pkS, sN);
            }
            draw();
        }

        // Everything is resubmitted every frame (Graphics.RenderMesh lasts one frame), paused or not.
        void draw()
        {
            var c = cam != null ? cam : Camera.main;
            Shader.SetGlobalFloat("_FxTime", _time);
            var urp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            Shader.SetGlobalFloat("_FxA2C", c != null && c.allowMSAA && urp != null && urp.msaaSampleCount > 1 ? 1 : 0);
            dPool.draw(c);
            rPool.draw(c);
            puffs.gpu.draw(c);
            glows.gpu.draw(c);
            var big = new Bounds(Vector3.zero, Vector3.one * 20000);
            if (sN > 0)
            {
                shellMpb.SetVectorArray(ID_aPosR, shPosR); shellMpb.SetVectorArray(ID_aColA, shColA); shellMpb.SetVectorArray(ID_aMisc, shMisc); shellMpb.SetVectorArray(ID_aAxis, shAxis);
                var rp = new RenderParams(shellMat) { worldBounds = big, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, camera = c, matProps = shellMpb };
                Graphics.RenderMeshInstanced(rp, shellMesh, 0, shM, sN);
            }
            if (bmN > 0)
            {
                beamMpb.SetVectorArray(ID_aPosR, bmPosR); beamMpb.SetVectorArray(ID_aColA, bmColA); beamMpb.SetVectorArray(ID_aMisc, bmMisc);
                var rp = new RenderParams(beamMat) { worldBounds = big, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, camera = c, matProps = beamMpb };
                Graphics.RenderMeshInstanced(rp, beamMesh, 0, bmM, bmN);
            }
            if (motesVisible && G.mode != "boot")
            {
                var rp = new RenderParams(moteMat) { worldBounds = big, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, camera = c };
                Graphics.RenderMesh(rp, moteMesh, 0, Matrix4x4.identity);
            }
        }

        public override void clear()
        {
            dN = 0; dPool.commit(0);
            puffs.n = 0; puffs.gpu.commit(0); glows.n = 0; glows.gpu.commit(0);
            rN = 0; mN = 0; rPool.commit(0);
            sN = 0; bN = 0; plN = 0; bmN = 0; _sqN = 0;
        }

        // Sync the droplet / shell / mote lighting with the stage (main.js: fx.setLighting(env.getSkyColors())).
        // sunDir three space; colours linear; sky = mix(sky, horizon, 0.45) as the JS does when a horizon is given.
        public void setLighting(Vector3 dir, Color sun, float sunIntensity, Color sky, Color horizon, Color ground)
        {
            if (dir.sqrMagnitude > 0) sunDir = dir.normalized;
            sunCol = sun * Mathf.Min(1.25f, sunIntensity / 3);
            skyCol = Color.Lerp(sky, horizon, 0.45f);
            groundCol = ground;
            moteCol = Color.Lerp(sun, WHITE, 0.35f) * 0.9f;
            pushLighting();
        }
        void pushLighting()
        {
            Shader.SetGlobalVector("_FxSunDir", new Vector4(sunDir.x, sunDir.y, sunDir.z, 0));
            Shader.SetGlobalVector("_FxSunCol", new Vector4(sunCol.r, sunCol.g, sunCol.b, 1));
            Shader.SetGlobalVector("_FxSky", new Vector4(skyCol.r, skyCol.g, skyCol.b, 1));
            Shader.SetGlobalVector("_FxGround", new Vector4(groundCol.r, groundCol.g, groundCol.b, 1));
            if (moteMat != null) moteMat.SetVector("uMoteCol", new Vector4(moteCol.r, moteCol.g, moteCol.b, 1));
        }

        int pkD, pkP, pkG, pkR, pkS;
        public string stats() => $"peak drops {pkD}/{dCap} puffs {pkP}/{puffs.cap} glows {pkG}/{glows.cap} rings {pkR}/{rCap} shells {pkS}/{S_CAP}; now drops {dN} puffs {puffs.n} glows {glows.n} rings {rN}";

        // ------------------------------------------------------------------ meshes
        // three's IcosahedronGeometry(1, detail): each face split into (detail + 1)² triangles, vertices pushed onto the sphere
        static Mesh icosphere(int detail)
        {
            float t = (1 + Mathf.Sqrt(5)) / 2;
            var V = new[] { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t),
                new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
            int[] F = { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            int cols = detail + 1;
            var verts = new System.Collections.Generic.List<Vector3>();
            var map = new System.Collections.Generic.Dictionary<Vector3Int, int>();
            var tris = new System.Collections.Generic.List<int>();
            int vid(Vector3 p)
            {
                p = p.normalized;
                var key = new Vector3Int(Mathf.RoundToInt(p.x * 10000), Mathf.RoundToInt(p.y * 10000), Mathf.RoundToInt(p.z * 10000));
                if (!map.TryGetValue(key, out int id)) { id = verts.Count; verts.Add(p); map[key] = id; }
                return id;
            }
            for (int f = 0; f < F.Length; f += 3)
            {
                Vector3 a = V[F[f]], b = V[F[f + 1]], c = V[F[f + 2]];
                var grid = new int[cols + 1][];
                for (int i = 0; i <= cols; i++)
                {
                    grid[i] = new int[cols - i + 1];
                    var aj = Vector3.Lerp(a, c, (float)i / cols); var bj = Vector3.Lerp(b, c, (float)i / cols);
                    int rows = cols - i;
                    for (int j = 0; j <= rows; j++) grid[i][j] = j == 0 && i == cols ? vid(aj) : vid(Vector3.Lerp(aj, bj, rows == 0 ? 0 : (float)j / rows));
                }
                for (int i = 0; i < cols; i++)
                    for (int j = 0; j < 2 * (cols - i) - 1; j++)
                    {
                        int k = j / 2;
                        if (j % 2 == 0) { tris.Add(grid[i][k + 1]); tris.Add(grid[i + 1][k]); tris.Add(grid[i][k]); }
                        else { tris.Add(grid[i][k + 1]); tris.Add(grid[i + 1][k + 1]); tris.Add(grid[i + 1][k]); }
                    }
            }
            var m = new Mesh { name = "FX_Shell" };
            m.SetVertices(verts);
            m.SetTriangles(tris, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 20000);
            m.UploadMeshData(true);
            return m;
        }
        // three's CylinderGeometry(1, 1, 1, radial, heightSegs, openEnded) translated to y 0..1
        static Mesh cylinder(int radial, int hs)
        {
            var pos = new Vector3[(radial + 1) * (hs + 1)];
            for (int y = 0; y <= hs; y++)
                for (int x = 0; x <= radial; x++)
                {
                    float th = (float)x / radial * Mathf.PI * 2;
                    pos[y * (radial + 1) + x] = new Vector3(Mathf.Sin(th), 1 - (float)y / hs, Mathf.Cos(th));
                }
            var idx = new int[radial * hs * 6];
            int o = 0;
            for (int x = 0; x < radial; x++)
                for (int y = 0; y < hs; y++)
                {
                    int a = y * (radial + 1) + x, b = (y + 1) * (radial + 1) + x, c = (y + 1) * (radial + 1) + x + 1, d = y * (radial + 1) + x + 1;
                    idx[o++] = a; idx[o++] = b; idx[o++] = d; idx[o++] = b; idx[o++] = c; idx[o++] = d;
                }
            var m = new Mesh { name = "FX_Beam" };
            m.vertices = pos;
            m.SetTriangles(idx, 0, false);
            m.bounds = new Bounds(Vector3.zero, Vector3.one * 20000);
            m.UploadMeshData(true);
            return m;
        }
    }
}
