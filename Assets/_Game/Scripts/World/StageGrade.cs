// renderer.js's post stack: UnrealBloom (medium / high / ultra tiers, Shaders/Post/Bloom.shader), then the theme's
// colour grade (GradeShader) and three's OutputPass tone mapping (Khronos PBR Neutral × toneMappingExposure), as
// full-screen render-graph passes enqueued on every game camera from RenderPipelineManager.beginCameraRendering — no
// renderer asset changes. URP's own post is off (StageEnvironment.post): its uber pass would sRGB-encode before these
// passes when it thinks it is the last one.
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.RenderGraphModule.Util;
using UnityEngine.Rendering.Universal;

namespace Inkwave.World
{
    public static class StageGrade
    {
        class Pass : ScriptableRenderPass
        {
            public Material mat, sfx;
            public Pass() { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing; requiresIntermediateTexture = true; }

            public override void RecordRenderGraph(RenderGraph rg, ContextContainer frame)
            {
                var res = frame.Get<UniversalResourceData>();
                if (res.isActiveTargetBackBuffer || mat == null) return;
                var src = res.activeColorTexture;
                var desc = rg.GetTextureDesc(src);
                desc.name = "_InkwaveGrade"; desc.clearBuffer = false;
                // a plain target: the camera colour may be multisampled, but the grade's output needs no MSAA storage
                desc.msaaSamples = MSAASamples.None; desc.bindTextureMS = false;
                var dst = rg.CreateTexture(desc);
                // screen FX (Fx/ScreenFx.cs): one pass grades every scene tap, applies the screen FX and tone maps at its
                // end (the grade is folded into Shaders/Post/ScreenFx.shader: no graded half-float intermediate)
                if (sfx != null) rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(src, dst, sfx, 0), "Inkwave Grade + ScreenFx");
                else rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(src, dst, mat, 0), "Inkwave Grade");
                res.cameraColor = dst;
            }
        }

        // UnrealBloomPass.render(): bright at half res → 5 blurred mip pairs → composite (src + weighted mips).
        class BloomPass : ScriptableRenderPass
        {
            class CompositeData
            {
                public TextureHandle dst;
                public TextureHandle[] bloom;
                public Material mat;
            }

            // UnrealBloomPass kernelSizeArray
            static readonly int[] Kernels = { 6, 10, 14, 18, 22 };
            public Material highPass, composite;
            public readonly Material[] blur = new Material[5];

            public static int Kernel(int i) => Kernels[i];

            public BloomPass() { renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing; requiresIntermediateTexture = true; }

            public override void RecordRenderGraph(RenderGraph rg, ContextContainer frame)
            {
                var res = frame.Get<UniversalResourceData>();
                if (res.isActiveTargetBackBuffer || highPass == null || composite == null) return;
                var src = res.activeColorTexture;
                var sd = rg.GetTextureDesc(src);
                int w = Mathf.Max(1, Mathf.RoundToInt(sd.width / 2f));
                int h = Mathf.Max(1, Mathf.RoundToInt(sd.height / 2f));

                var bright = Make(rg, sd, "_InkwaveBloomBright", w, h);
                rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(src, bright, highPass, 0), "Inkwave Bloom HighPass");

                var v = new TextureHandle[5];
                var prev = bright;
                for (int i = 0; i < 5; i++)
                {
                    var ht = Make(rg, sd, $"_InkwaveBloomH{i}", w, h);
                    var vt = Make(rg, sd, $"_InkwaveBloomV{i}", w, h);
                    blur[i].SetVector("_InvSize", new Vector4(1f / w, 1f / h, 0, 0));
                    rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(prev, ht, blur[i], 1), $"Inkwave Bloom BlurH {i}");
                    rg.AddBlitPass(new RenderGraphUtils.BlitMaterialParameters(ht, vt, blur[i], 2), $"Inkwave Bloom BlurV {i}");
                    v[i] = vt;
                    prev = vt;
                    w = Mathf.Max(1, Mathf.RoundToInt(w / 2f));
                    h = Mathf.Max(1, Mathf.RoundToInt(h / 2f));
                }

                var ids = new[] { Shader.PropertyToID("_Bloom0"), Shader.PropertyToID("_Bloom1"), Shader.PropertyToID("_Bloom2"),
                                  Shader.PropertyToID("_Bloom3"), Shader.PropertyToID("_Bloom4") };

                using (var builder = rg.AddUnsafePass<CompositeData>("Inkwave Bloom Composite", out var d))
                {
                    d.dst = src; d.mat = composite; d.bloom = v;
                    builder.UseTexture(src, AccessFlags.ReadWrite);
                    for (int i = 0; i < 5; i++) builder.UseTexture(v[i], AccessFlags.Read);
                    builder.SetRenderFunc((CompositeData data, UnsafeGraphContext ctx) =>
                    {
                        // handle → texture casts only resolve inside a pass's execution; globals bind before the draw
                        for (int i = 0; i < 5; i++) ctx.cmd.SetGlobalTexture(ids[i], data.bloom[i]);
                        ctx.cmd.SetRenderTarget(data.dst);
                        ctx.cmd.DrawProcedural(Matrix4x4.identity, data.mat, 3, MeshTopology.Triangles, 3, 1);
                    });
                }
            }

            static TextureHandle Make(RenderGraph rg, in TextureDesc src, string name, int w, int h)
            {
                var d = src;
                d.name = name;
                d.width = w; d.height = h;
                d.clearBuffer = false;
                d.useMipMap = false; d.autoGenerateMips = false;
                d.msaaSamples = MSAASamples.None; d.bindTextureMS = false;
                d.filterMode = FilterMode.Bilinear; d.wrapMode = TextureWrapMode.Clamp;
                return rg.CreateTexture(d);
            }
        }

        static Pass pass;
        static Material mat;
        static BloomPass bloomPass;
        static bool bloomOn;
        public static bool active => pass != null;
        public static Material screenFx;   // Fx/ScreenFx.cs sets it while any screen effect shows (null = idle, no pass)
        static float toneExposure = 1;
        // the grade values, kept to copy onto the screen FX material (it grades in its own pass while active)
        static readonly int[] GradeF = { Shader.PropertyToID("_Sat"), Shader.PropertyToID("_Vib"), Shader.PropertyToID("_Contrast"),
                                         Shader.PropertyToID("_Lift"), Shader.PropertyToID("_Exposure"), Shader.PropertyToID("_Vignette") };
        static readonly int ID_ShadowTint = Shader.PropertyToID("_ShadowTint"), ID_HighTint = Shader.PropertyToID("_HighTint"),
            ID_Aspect = Shader.PropertyToID("_Aspect"), ID_ToneExposure = Shader.PropertyToID("uToneExposure");
        static readonly float[] gradeF = { 1, 0, 1, 0, 1, 0 };
        static Vector4 shadowTint, highTint;
        public static bool skip;   // the perf bench (Dev/SmokeTest -smoketest-bench): leave the grade + bloom passes out

        static readonly float[] DefaultBloom = { 0.28f, 0.45f, 2.4f };   // renderer.js BLOOM

        /** grade + tone mapping for the theme (stage bake: grade, exposure) and the tier's bloom; call again on a theme change */
        public static void apply(StageLoader.StageJ s, bool bloom)
        {
            if (mat == null)
            {
                var sh = Shader.Find("Hidden/Inkwave/Grade");
                if (sh == null) { Debug.LogWarning("[inkwave] grade shader missing"); return; }
                mat = new Material(sh) { name = "inkwave-grade" };
            }
            var g = s.grade ?? new StageLoader.GradeJ();
            gradeF[0] = g.uSat; gradeF[1] = g.uVib; gradeF[2] = g.uContrast; gradeF[3] = g.uLift; gradeF[4] = g.uExposure; gradeF[5] = g.uVignette;
            for (int i = 0; i < GradeF.Length; i++) mat.SetFloat(GradeF[i], gradeF[i]);
            shadowTint = v(g.uShadowTint, new Vector4(0.975f, 0.99f, 1.035f, 0));
            highTint = v(g.uHighTint, new Vector4(1.025f, 1.0f, 0.972f, 0));
            mat.SetVector(ID_ShadowTint, shadowTint);
            mat.SetVector(ID_HighTint, highTint);
            mat.SetFloat("_ToneExposure", s.exposure);
            toneExposure = s.exposure;
            mat.SetFloat("_Hurt", 0); mat.SetFloat("_Flash", 0);
            if (pass == null)
            {
                pass = new Pass();
                RenderPipelineManager.beginCameraRendering += enqueue;
            }
            pass.mat = mat;
            ensureBloom();
            var bl = g.bloom != null && g.bloom.Length >= 3 ? g.bloom : DefaultBloom;
            bloomOn = bloom && bloomPass != null;
            if (bloomPass != null)
            {
                bloomPass.highPass.SetFloat("_Threshold", bl[2]);
                bloomPass.highPass.SetFloat("_SmoothWidth", 0.01f);
                float strength = bl[0], radius = bl[1];
                var factors = new[] { 1.0f, 0.8f, 0.6f, 0.4f, 0.2f };
                for (int i = 0; i < 5; i++)
                {
                    // compositeMaterial: 3.0 * bloomStrength * lerpBloomFactor(factor) * tint (white)
                    float f = Mathf.Lerp(factors[i], 1.2f - factors[i], radius);
                    bloomPass.composite.SetFloat($"_W{i}", 3.0f * strength * f);
                }
            }
        }

        static void ensureBloom()
        {
            if (bloomPass != null) return;
            var sh = Shader.Find("Hidden/Inkwave/Bloom");
            if (sh == null) { Debug.LogWarning("[inkwave] bloom shader missing"); return; }
            var bp = new BloomPass();
            bp.highPass = new Material(sh) { name = "inkwave-bloom-highpass" };
            bp.composite = new Material(sh) { name = "inkwave-bloom-composite" };
            for (int i = 0; i < 5; i++)
            {
                int kernel = BloomPass.Kernel(i);
                var m = new Material(sh) { name = $"inkwave-bloom-blur{kernel}" };
                float sigma = kernel / 3f;
                var coef = new float[kernel];
                for (int k = 0; k < kernel; k++) coef[k] = 0.39894f * Mathf.Exp(-0.5f * k * k / (sigma * sigma)) / sigma;
                // i = 1, 3, 5 … (< kernel), each merged with the next tap → KERNEL_PAIRS = offsets.length
                var offsets = new float[11];
                var weights = new float[11];
                int pairs = 0;
                for (int k = 1; k < kernel; k += 2, pairs++)
                {
                    float wa = coef[k];
                    float wb = k + 1 < kernel ? coef[k + 1] : 0f;
                    float wsum = wa + wb;
                    offsets[pairs] = (k * wa + (k + 1) * wb) / wsum;
                    weights[pairs] = wsum;
                }
                m.SetFloat("_Center", coef[0]);
                m.SetFloat("_Pairs", pairs);
                m.SetFloatArray("_Offsets", offsets);
                m.SetFloatArray("_Weights", weights);
                bp.blur[i] = m;
            }
            bloomPass = bp;
        }

        static Vector4 v(float[] a, Vector4 d) => a != null && a.Length >= 3 ? new Vector4(a[0], a[1], a[2], 0) : d;

        public static Camera skipCamera;   // (Game/Showcase.cs)
        static void enqueue(ScriptableRenderContext ctx, Camera cam)
        {
            if (pass == null || (cam.cameraType != CameraType.Game && cam.cameraType != CameraType.SceneView)) return;
            if (MarinaReflection.isReflection(cam)) return;   // the mirror stays linear HDR: the sea composites it before the grade
            if (cam == skipCamera) return;                    // the showcase studio renders a transparent overlay
            if (skip) return;
            var cd = cam.GetUniversalAdditionalCameraData();
            if (cd == null || cd.scriptableRenderer == null) return;
            mat.SetFloat(ID_Aspect, cam.aspect);
            var sfx = screenFx;
            if (sfx != null)
            {
                // the screen FX pass replaces the grade pass this frame: it grades with the same values
                for (int i = 0; i < GradeF.Length; i++) sfx.SetFloat(GradeF[i], gradeF[i]);
                sfx.SetVector(ID_ShadowTint, shadowTint);
                sfx.SetVector(ID_HighTint, highTint);
                sfx.SetFloat(ID_ToneExposure, toneExposure);
            }
            pass.sfx = sfx;
            if (bloomOn) cd.scriptableRenderer.EnqueuePass(bloomPass);
            cd.scriptableRenderer.EnqueuePass(pass);
        }

        public static void dispose()
        {
            if (pass != null) RenderPipelineManager.beginCameraRendering -= enqueue;
            pass = null;
            if (mat != null) Object.Destroy(mat);
            mat = null;
            if (bloomPass != null)
            {
                Object.Destroy(bloomPass.highPass);
                Object.Destroy(bloomPass.composite);
                foreach (var m in bloomPass.blur) if (m != null) Object.Destroy(m);
            }
            bloomPass = null;
            bloomOn = false;
        }
    }
}
