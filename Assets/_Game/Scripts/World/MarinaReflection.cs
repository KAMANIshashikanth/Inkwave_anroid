// Port of environment.js Environment._renderReflection — the marina's planar reflection (Lockgate, Halyard): the scene
// mirrored in the water plane (oblique near plane = the water, so nothing below it reflects), rendered without sea, sky or
// far scenery into a mip-mapped HDR target whose alpha is coverage, so Sea.shader (MARINA) keeps its analytic sky + clouds
// + far cube wherever nothing stands above the water. Resolution follows the quality tier (medium 0.28, high 0.4, ultra
// 0.5 of the screen); the low tier (the phone) has none, as in the web game. Below ultra the squid kids, decor, glows,
// blinking lamps, flags, spinners, fences, blob shadows and foliage stay out, as in the JS (they are most of the pass's
// draw calls and all but vanish in a wave-broken mirror).
//
// A hidden camera renders before the game camera (lower depth, its own render target); in its beginCameraRendering it
// takes the game camera's final pose for the frame, mirrors it in y = WATER_Y, hides the skip list and inverts culling
// (the mirror flips the winding), then restores everything in endCameraRendering. uReflMat maps a three-space point to
// the reflection texture (World/StageEnvironment.cs globals; Sea.shader samples it).
// DEVIATION: the reflection camera renders without shadows (the web reuses the frame's shadow map at no cost; URP would
// draw a second shadow pass), and FX drawn through Graphics.DrawMesh* is not hidden.
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Inkwave.World
{
    public class MarinaReflection : MonoBehaviour
    {
        const float WATER_Y = -1.6f;
        public static MarinaReflection instance;
        public static bool isReflection(Camera c) => instance != null && c == instance.refl;
        public static bool reflectsDecor => instance != null && instance.ultra;   // (decor / flags only mirror on ultra)
        public static RenderTexture texture => instance != null ? instance.rt : null;   // (captures: -captureReflDump)
        /** environment.js _stageMarina: a layout says water: 'marina' (Halyard is one by id) */
        public static bool isMarina(LayoutDef l) => l != null && (l.water == "marina" || l.id == "halyard");

        Camera main, refl;
        RenderTexture rt;
        float scale;
        bool ultra, active;
        readonly List<Renderer> skip = new List<Renderer>();       // stage renderers that never reflect (or not below ultra)
        readonly List<Renderer> hidden = new List<Renderer>();
        static readonly Regex SKIP = new Regex("glow|blink|flags|spin:|fence|blob|foliage");
        static readonly HashSet<string> FAR = new HashSet<string> { "Sea", "LighthouseBeam", "CitySkyline", "Terrain", "FarScenery", "FerrisWheel", "Trees", "Sailboats", "Gulls" };
        static readonly string[] DECOR = { "spawnPad:", "flags:", "lamps:", "palms:" };

        /** marina stages on the medium / high / ultra tiers: build the reflection for the game camera */
        public static void setup(Camera cam, GameObject dressing, string quality)
        {
            dispose();
            float s = quality == "medium" ? 0.28f : quality == "ultra" ? 0.5f : quality == "high" ? 0.4f : 0f;
            if (s <= 0 || cam == null || dressing == null) { Shader.SetGlobalFloat("uReflOn", 0); return; }
            var go = new GameObject("marina-reflection") { hideFlags = HideFlags.DontSave };
            instance = go.AddComponent<MarinaReflection>();
            instance.init(cam, dressing, s, quality == "ultra");
        }

        public static void dispose()
        {
            if (instance == null) return;
            var go = instance.gameObject;
            instance = null;
            if (Application.isPlaying) Destroy(go); else DestroyImmediate(go);
            Shader.SetGlobalFloat("uReflOn", 0);
        }

        void init(Camera cam, GameObject dressing, float s, bool isUltra)
        {
            main = cam; scale = s; ultra = isUltra;
            refl = gameObject.AddComponent<Camera>();
            refl.enabled = Application.isPlaying;          // (captures render it by hand: renderNow)
            refl.depth = main.depth - 1;                    // before the game camera
            refl.clearFlags = CameraClearFlags.SolidColor;
            refl.backgroundColor = new Color(0, 0, 0, 0);   // alpha = coverage
            refl.allowHDR = true; refl.allowMSAA = false;
            refl.cullingMask = main.cullingMask;
            var cd = refl.GetUniversalAdditionalCameraData();
            cd.renderPostProcessing = false; cd.renderShadows = false; cd.antialiasing = AntialiasingMode.None;
            cd.requiresColorOption = CameraOverrideOption.Off; cd.requiresDepthOption = CameraOverrideOption.Off;
            foreach (var r in dressing.GetComponentsInChildren<Renderer>(true))
            {
                string n = r.gameObject.name;
                bool far = FAR.Contains(n) || FAR.Contains(r.transform.parent != null ? r.transform.parent.name : "");
                bool small = !ultra && (SKIP.IsMatch(n) || System.Array.Exists(DECOR, d => n.StartsWith(d)));
                if (far || small) skip.Add(r);
            }
            resize();
            RenderPipelineManager.beginCameraRendering += begin;
            RenderPipelineManager.endCameraRendering += end;
        }

        void OnDestroy()
        {
            RenderPipelineManager.beginCameraRendering -= begin;
            RenderPipelineManager.endCameraRendering -= end;
            if (refl != null) refl.targetTexture = null;
            if (rt != null) { rt.Release(); if (Application.isPlaying) Destroy(rt); else DestroyImmediate(rt); }
        }

        void resize()
        {
            int w = Mathf.Max(64, Mathf.RoundToInt(main.pixelWidth * scale)), h = Mathf.Max(64, Mathf.RoundToInt(main.pixelHeight * scale));
            if (rt != null && rt.width == w && rt.height == h) return;
            if (rt != null) { refl.targetTexture = null; rt.Release(); if (Application.isPlaying) Destroy(rt); else DestroyImmediate(rt); }
            rt = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf, RenderTextureReadWrite.Linear)
            { name = "SeaReflection", useMipMap = true, autoGenerateMips = true, filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            rt.Create();
            refl.targetTexture = rt;
            Shader.SetGlobalTexture("uReflTex", rt);
        }

        void LateUpdate() { if (main != null) resize(); }

        /** captures (edit mode): render the reflection for the game camera's current pose */
        public static void renderNow() { if (instance != null) { instance.resize(); instance.refl.Render(); } }

        void begin(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != refl || main == null) return;
            Vector3 cp = main.transform.position;
            active = cp.y >= WATER_Y + 0.05f;   // under the surface: no mirror
            if (!active) { Shader.SetGlobalFloat("uReflOn", 0); refl.cullingMask = 0; return; }
            refl.cullingMask = main.cullingMask;
            refl.fieldOfView = main.fieldOfView; refl.aspect = main.aspect;
            refl.nearClipPlane = main.nearClipPlane; refl.farClipPlane = main.farClipPlane;
            // mirror the camera in the plane y = WATER_Y (Unity's world: the plane is the same, y is not mirrored by the root)
            var R = Matrix4x4.identity;
            R.m11 = -1; R.m13 = 2 * WATER_Y;
            refl.transform.position = new Vector3(cp.x, 2 * WATER_Y - cp.y, cp.z);
            refl.worldToCameraMatrix = main.worldToCameraMatrix * R;
            // oblique near plane on the water (Lengyel): nothing under the surface ends up in the reflection
            Matrix4x4 v = refl.worldToCameraMatrix;
            Vector3 n = v.MultiplyVector(Vector3.up).normalized, p = v.MultiplyPoint(new Vector3(0, WATER_Y, 0));
            refl.projectionMatrix = main.CalculateObliqueMatrix(new Vector4(n.x, n.y, n.z, -Vector3.Dot(p, n)));
            // three-space point → reflection texture coordinates (bias × projection × view × the Z mirror)
            var bias = Matrix4x4.identity; bias.m00 = bias.m11 = bias.m22 = 0.5f; bias.m03 = bias.m13 = bias.m23 = 0.5f;
            var mir = Matrix4x4.Scale(new Vector3(1, 1, -1));
            Shader.SetGlobalMatrix("uReflMat", bias * refl.projectionMatrix * refl.worldToCameraMatrix * mir);
            // what the water does not mirror (environment.js: sea, sky, far scenery; below ultra the kids + the small batches)
            hidden.Clear();
            foreach (var r in skip) if (r != null && r.enabled) { r.enabled = false; hidden.Add(r); }
            if (!ultra && G.actors != null)
                foreach (var a in G.actors)
                    if (a?.character?.root != null)
                        foreach (var r in a.character.root.GetComponentsInChildren<Renderer>())
                            if (r.enabled) { r.enabled = false; hidden.Add(r); }
            GL.invertCulling = true;
            Shader.SetGlobalFloat("uReflOn", 0);   // (the sea is hidden here anyway)
        }

        void end(ScriptableRenderContext ctx, Camera cam)
        {
            if (cam != refl) return;
            GL.invertCulling = false;
            foreach (var r in hidden) if (r != null) r.enabled = true;
            hidden.Clear();
            Shader.SetGlobalFloat("uReflOn", active ? 1 : 0);
        }
    }
}
