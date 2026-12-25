using Inkwave.World;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Inkwave.EditorTools
{
    /// <summary>
    /// Renders a stage with some test ink (both teams, floors + walls) to PNGs — the check that the level port, the
    /// paint atlas, the ink shader and the stage dressing agree with the web build:
    /// Unity -batchmode -projectPath . -executeMethod Inkwave.EditorTools.StageCapture.Stage -captureStage ID -captureOut DIR -quit
    /// (StageCapture.Tidewater = -captureStage tidewater.) Each pose is also written to DIR/poses.json (three space) so the
    /// web reference shots replay exactly the same cameras.
    /// </summary>
    public static class StageCapture
    {
        [MenuItem("Inkwave/Captures/Tidewater")]
        public static void Tidewater() => run("tidewater");
        public static void Stage() => run(ArgValue("-captureStage") ?? "tidewater");

        static void run(string id)
        {
            string dir = ArgValue("-captureOut") ?? "Builds/Captures";
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Main Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            cam.fieldOfView = 55; cam.nearClipPlane = 0.15f; cam.farClipPlane = 6500;   // the game camera's planes (CameraRig = cameraRig.js gameCam)
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.62f, 0.8f, 0.95f);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; sun.intensity = 1.3f;
            sun.transform.rotation = Quaternion.LookRotation(ThreeSpace.toUnity(-new Vector3(-0.41f, 0.83f, -0.38f).normalized));
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.85f);
            RenderSettings.ambientEquatorColor = new Color(0.6f, 0.6f, 0.6f);
            RenderSettings.ambientGroundColor = new Color(0.4f, 0.38f, 0.35f);

            var t0 = System.Diagnostics.Stopwatch.StartNew();
            var layout = LayoutData.load(id);   // (the baked JS layout)
            var level = new Level(layout, StageColliders.load(layout.id));
            long tLevel = t0.ElapsedMilliseconds;
            var paint = new PaintSystem(level, 2048);
            long tPaint = t0.ElapsedMilliseconds;
            // as the game on the desktop high tier: baked AO + the 512 texture library (-captureTexlib off = fallback)
            bool texlib = ArgValue("-captureTexlib") != "off" && Texlib.bind(Config.QUALITY["high"], false);
            var view = new LevelView(level, paint, true, layout.id, texlib);
            // the baked dressing + environment (-captureTime dusk; -captureDressing off = the bare level)
            var sj = ArgValue("-captureDressing") == "off" ? null : StageLoader.describe(layout.id, ArgValue("-captureTime") ?? "day");
            if (sj != null)
            {
                var dressing = StageLoader.load(sj);
                StageEnvironment.apply(sj, sun, cam, true, ArgValue("-captureBloom") != "off");
                StageEnvironment.envGlobals(sj, dressing.GetComponent<StageOwner>().materials);
                dressing.GetComponent<StageDecor>()?.setTeamColors(new[] { Ctx.hex("#ff8a14"), Ctx.hex("#2f5bff") });
                LevelView.setMurals(dressing.GetComponent<StageOwner>().materials.muralTexture(), sj.murals?.table);
                LevelView.setLamps(level, sj.night);
                // marina stages: the planar reflection at the web twins' tier (webshots.mjs: medium; -captureQuality low = none)
                if (MarinaReflection.isMarina(layout)) MarinaReflection.setup(cam, dressing, ArgValue("-captureQuality") ?? "medium");
            }
            Debug.Log($"[Inkwave] capture: layout {level.layoutHash}, AO {(view.lightmap != null ? "on" : "off")}, texlib {(texlib ? Texlib.size.ToString() : "off")}");
            LevelView.setTeamColors(Ctx.hex("#ff8a14"), Ctx.hex("#2f5bff"));
            Debug.Log($"[Inkwave] {id}: {level.blocks.Count} blocks, {level.faces.Count} faces, {paint.paintFaces.Count} paintable, " +
                      $"{level.renderTris} tris, ppm {paint.ppm:0.0}, turf cells {paint.turfTotal} ({paint.turfArea:0} m²); level {tLevel} ms, paint {tPaint - tLevel} ms");

            // test ink: Tidewater — alpha's loggia + square, bravo's mirror, a wall splat on the clock tower, a seam in the
            // middle; any other stage — the same scatter in front of each spawn pad, mirrored, plus a seam at the centre
            var rnd = new System.Random(7);
            // every splat (with its blob seed) also goes to DIR/splats.json, so the web reference shots
            // (Tools/bake/webshots.mjs) paint exactly the same ink before they shoot
            var srnd = new System.Random(11);
            var splats = new System.Collections.Generic.List<string>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            void sp(Vector3 c, float r, int team, string kind = null)
            {
                float seed = (float)srnd.NextDouble();
                paint.splat(c, r, team, new SplatOpts { seed = seed, kind = kind });
                splats.Add(string.Format(inv, "[{0},{1},{2},{3},{4},{5},\"{6}\"]", c.x, c.y, c.z, r, team, seed, kind ?? ""));
            }
            var pad = level.spawnPads[0];
            bool tide = id == "tidewater";
            for (int k = 0; k < 40; k++)
            {
                float x = (float)(rnd.NextDouble() * 24 - 12), z = tide ? (float)(rnd.NextDouble() * 22 - 34) : pad.z + 6 + (float)(rnd.NextDouble() * 22);
                sp(new Vector3(x, 0, z), 0.6f + (float)rnd.NextDouble() * 1.6f, 0);
                sp(new Vector3(-x, 0, -z), 0.6f + (float)rnd.NextDouble() * 1.6f, 1);
            }
            for (int k = 0; k < 10; k++) sp(new Vector3(-1 + k * 0.25f, 0, tide ? -6 : 0), 2.2f, k % 2);
            if (tide)
            {
                sp(new Vector3(0, 5, -1.9f), 1.4f, 0);
                sp(new Vector3(1.9f, 6.5f, 0), 1.4f, 1);
            }
            sp(pad, 2.5f, 0, "bomb");
            System.IO.Directory.CreateDirectory(dir);
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "splats.json"), "[" + string.Join(",", splats) + "]");
            for (int f = 0; f < 120; f++) paint.flush(1 / 60f);
            view.update(paint);
            var cov = paint.coverage();
            Debug.Log($"[Inkwave] coverage alpha {cov.x * 100:0.0}% bravo {cov.y * 100:0.0}%");

            // poses (three space): the stage-select hero shot, the match intro, a low view over the alpha spawn, then
            // Tidewater's surface close-ups or a mid-arena view. Every shot is listed in poses.json for the web replay.
            var L = level.layout;
            var poses = new System.Collections.Generic.List<string>();
            void shot(string name, Vector3 from, Vector3 look, float fov)
            {
                cam.fieldOfView = fov;
                ThreeSpace.cameraLookAt(cam, from, look, Vector3.up);
                MarinaReflection.renderNow();   // (marina stages: the mirror for this pose first)
                GreyBoxTools.Capture(cam, System.IO.Path.Combine(dir, $"{id}_{name}.png"));
                if (ArgValue("-captureReflDump") != null && MarinaReflection.texture != null)
                {
                    // the mirror itself (alpha = coverage), encoded to 8-bit sRGB for a look
                    var src = MarinaReflection.texture;
                    var tmp = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                    Graphics.Blit(src, tmp);
                    var prev = RenderTexture.active; RenderTexture.active = tmp;
                    var tex = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false);
                    tex.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0); tex.Apply();
                    RenderTexture.active = prev; RenderTexture.ReleaseTemporary(tmp);
                    System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, $"{id}_{name}_refl.png"), tex.EncodeToPNG());
                    Object.DestroyImmediate(tex);
                }
                string v(Vector3 p) => $"[{p.x.ToString(System.Globalization.CultureInfo.InvariantCulture)},{p.y.ToString(System.Globalization.CultureInfo.InvariantCulture)},{p.z.ToString(System.Globalization.CultureInfo.InvariantCulture)}]";
                poses.Add($"{{\"name\":\"{name}\",\"from\":{v(from)},\"look\":{v(look)},\"fov\":{fov.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}");
            }
            bool art = L.artFov > 0;
            Vector3 warmFrom = art ? L.artFrom : L.intro.from, warmLook = art ? L.artLook : L.intro.lookFrom;
            ThreeSpace.cameraLookAt(cam, warmFrom, warmLook, Vector3.up);
            GreyBoxTools.Capture(cam, System.IO.Path.Combine(dir, $"{id}_warmup.png"));   // (the first render of a batch session misses lighting)
            if (art) shot("art", L.artFrom, L.artLook, L.artFov * 0.8f);
            shot("intro", L.intro.from, L.intro.lookFrom, 60);
            if (tide)
            {
                shot("spawn", new Vector3(4, 5.2f, -47), new Vector3(0, 0, -22), 60);
                shot("ink_close", new Vector3(3, 1.6f, -9), new Vector3(0, 0.2f, -3), 60);
                // the alpha test ink in the square at a grazing gameplay angle (the wet coat's Fresnel, INK_LIGHTS)
                shot("ink_graze", new Vector3(-10, 1.1f, -13), new Vector3(-2, 0, -27), 60);
                // surface close-ups: the terrace steps (stair frame) and the square's paving
                shot("steps", new Vector3(-3, 2.0f, -16.5f), new Vector3(0, 0.6f, -10), 60);
                shot("paving", new Vector3(-12, 1.8f, -20), new Vector3(-6, 0, -15), 52.1f);   // the web game camera at this pose
                // the fountain square's floor mural
                shot("mural", new Vector3(6, 9, -46), new Vector3(0, -0.2f, -31), 60);
            }
            else
            {
                // the alpha spawn, framed as Tidewater's spawn shot (from behind and above the pad, toward mid)
                shot("spawn", pad + new Vector3(4, 2.8f, -5.2f), new Vector3(pad.x, 0, pad.z + 19.8f), 60);
                // mid: from the alpha side's left flank, high, over the centre
                shot("mid", new Vector3(L.bounds.minX * 0.6f, 11, pad.z * 0.45f), Vector3.zero, 60);
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "poses.json"), "[" + string.Join(",", poses) + "]");
            paint.dispose();
        }

        static string ArgValue(string name)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == name) return args[i + 1];
            return null;
        }
    }
}
