// The rendered level: Level.buildGeometry() under the world root with the Level/ink material (the part of
// src/main.js + levelMaterial.js createLevelMaterial that wires the paint atlas into the surface shader).
using UnityEngine;
using UnityEngine.Rendering;

namespace Inkwave.World
{
    public class LevelView
    {
        public readonly GameObject go, grateGo;
        public readonly Material mat, grateMat;
        readonly Vector4[] ripU = new Vector4[PaintSystem.RIP_N];

        public readonly Texture2D lightmap;
        public readonly bool ripples;   // INK_RIPPLES (medium+): the ink ripples + swim wakes are drawn; off = their tables are never uploaded

        /** texlib: the texture library is bound (Texlib.bind) — surface patterns on, else the procedural fallback.
            lite: the low tier's cheaper surface (Level.shader LEVEL_LITE: one texlib tap, a 4-tap ink gradient) */
        public LevelView(Level level, PaintSystem paint, bool ripples = true, string layoutId = null, bool texlib = false, bool lite = false)
        {
            // baked AO first: it lays out the faces' light rects that buildGeometry writes into the mesh
            lightmap = layoutId != null ? Lightmaps.load(layoutId, level) : null;
            var mesh = level.buildGeometry(paint.size);
            mesh.RecalculateBounds();
            mat = new Material(Shader.Find("Inkwave/Level"));
            mat.SetTexture("_Paint", paint.texture);
            mat.SetFloat("_AtlasSize", paint.size);
            if (lightmap != null) { mat.SetTexture("_Light", lightmap); mat.SetFloat("_AO", 1); }
            this.ripples = ripples;
            if (ripples) mat.EnableKeyword("INK_RIPPLES");
            if (texlib) mat.EnableKeyword("USE_TEXLIB");
            if (lite) mat.EnableKeyword("LEVEL_LITE");
            go = ThreeSpace.create("level");
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mr = go.AddComponent<MeshRenderer>();
            mr.sharedMaterial = mat;
            mr.shadowCastingMode = ShadowCastingMode.On;
            mr.receiveShadows = true;
            // grates (main.js): the same surface shader with the holes cut out (GRATE), double-sided, no ink; they cast no
            // shadow (the mesh is too fine for the shadow map) and stay out of the depth prepass (a solid prepass would hide
            // what shows through the holes)
            int levelTris = level.renderTris;   // (buildGeometry records the tris it built: keep the level's)
            var gm = level.buildGeometry(paint.size, b => b.grate);
            level.renderTris = levelTris;
            if (gm.GetIndexCount(0) > 0)
            {
                gm.RecalculateBounds();
                grateMat = new Material(mat) { name = "inkwave-level-grate" };
                grateMat.EnableKeyword("GRATE");
                grateMat.SetFloat("_Cull", (float)CullMode.Off);
                grateMat.SetShaderPassEnabled("DepthOnly", false);
                grateMat.SetShaderPassEnabled("ShadowCaster", false);
                grateGo = ThreeSpace.create("level-grate");
                grateGo.AddComponent<MeshFilter>().sharedMesh = gm;
                var gr = grateGo.AddComponent<MeshRenderer>();
                gr.sharedMaterial = grateMat;
                gr.shadowCastingMode = ShadowCastingMode.Off;
                gr.receiveShadows = true;
            }
            else Ctx.destroy(gm);
        }

        // team ink colours for every ink-reading shader (sRGB in, linear out)
        public static void setTeamColors(Color a, Color b)
        {
            Shader.SetGlobalVector("_TeamA", a.linear);
            Shader.SetGlobalVector("_TeamB", b.linear);
        }

        // levelMaterial.js setLevelLamps: the bulb positions of the stage's street lamps (decor.js _buildLamps placement:
        // mirrored pairs, the arm reaching 0.92 m toward the arena centre, the bulb 4.9 m over the ground) and their warm
        // colour × LAMP_I × the environment's night factor k (0 = off). Only Halyard has decor lamps.
        public static void setLamps(Level level, float k)
        {
            const int MAX_LAMPS = 12; const float LAMP_I = 16;
            var pts = new System.Collections.Generic.List<Vector2>();
            var L = level?.layout?.lamps;   // (layout.decor.lamps)
            if (k > 0.01f && L != null) { foreach (var p in L) pts.Add(p); foreach (var p in L) pts.Add(-p); }
            int n = Mathf.Min(MAX_LAMPS, pts.Count);
            var a = new Vector4[MAX_LAMPS];
            for (int i = 0; i < n; i++)
            {
                float x = pts[i].x, z = pts[i].y;
                var three = new Vector3(x + 0.92f * (x > 0 ? -1 : 1), Mathf.Max(0, level.groundHeight(x, z)) + 4.9f, z);
                var u = ThreeSpace.toUnity(three);   // (the level shader lights in Unity's world)
                a[i] = new Vector4(u.x, u.y, u.z, 0);
            }
            Shader.SetGlobalVectorArray("_InkLamps", a);
            Shader.SetGlobalFloat("_InkLampN", n);
            Color c = Ctx.hex("#ffc48a").linear * (LAMP_I * k / Mathf.PI);
            Shader.SetGlobalVector("_InkLampCol", new Vector4(c.r, c.g, c.b, 0));
        }

        // the stage's mural / signage atlas + its placement table (murals.js, from the stage bake); null = no murals.
        // Missing rows take levelMaterial.js's defaults.
        public static void setMurals(Texture tex, StageLoader.MuralRow[] rows)
        {
            const int MUR = 12;
            var A = new Vector4[MUR]; var B = new Vector4[MUR]; var C = new Vector4[MUR];
            for (int i = 0; i < MUR; i++)
            {
                var r = rows != null && i < rows.Length ? rows[i] : null;
                A[i] = r?.rect != null && r.rect.Length >= 4 ? new Vector4(r.rect[0], r.rect[1], r.rect[2], r.rect[3]) : new Vector4(0, 1, 0, 0.25f);
                B[i] = r?.place != null && r.place.Length >= 4 ? new Vector4(r.place[0], r.place[1], r.place[2], r.place[3]) : new Vector4(0, -8, 0, 0);
                C[i] = r?.fx != null && r.fx.Length >= 2 ? new Vector4(r.fx[0], r.fx[1], 0, 0) : Vector4.zero;
            }
            Shader.SetGlobalVectorArray("_MurA", A);
            Shader.SetGlobalVectorArray("_MurB", B);
            Shader.SetGlobalVectorArray("_MurC", C);
            if (tex != null) Shader.SetGlobalTexture("_Mural", tex);
            Shader.SetGlobalFloat("_MurOn", tex != null ? 1 : 0);
        }

        // per frame: the paint clock + the ripple table (three space → Unity world: z mirrored)
        public void update(PaintSystem paint)
        {
            Shader.SetGlobalFloat("_InkClock", paint.clock);
            if (!ripples) return;   // (only the INK_RIPPLES variant reads the table)
            for (int i = 0; i < ripU.Length; i++) { var r = paint.rip[i]; ripU[i] = new Vector4(r.x, r.y, -r.z, r.w); }
            Shader.SetGlobalVectorArray("_Rip", ripU);
            Shader.SetGlobalVectorArray("_RipP", paint.ripP);
        }

        public void dispose()
        {
            // the meshes and the baked AO are this view's own (a Mesh / Texture outlives its GameObject otherwise)
            if (go != null && go.TryGetComponent<MeshFilter>(out var mf)) Ctx.destroy(mf.sharedMesh);
            if (grateGo != null && grateGo.TryGetComponent<MeshFilter>(out var gf)) Ctx.destroy(gf.sharedMesh);
            Ctx.destroy(go);
            Ctx.destroy(mat);
            if (grateGo != null) Ctx.destroy(grateGo);
            if (grateMat != null) Ctx.destroy(grateMat);
            if (lightmap != null) Ctx.destroy(lightmap);
        }
    }
}
