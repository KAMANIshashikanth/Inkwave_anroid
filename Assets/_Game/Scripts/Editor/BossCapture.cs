using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Inkwave.Boss;

namespace Inkwave.EditorTools
{
    /// <summary>
    /// HULLBREAKER check (Task 17): the baked model, its materials and the animator — idle, a slam telegraph, the stun, the
    /// phase-3 roar and the death — rendered to PNGs.
    /// Unity -batchmode -projectPath . -executeMethod Inkwave.EditorTools.BossCapture.Poses -captureOut DIR -quit
    /// </summary>
    public static class BossCapture
    {
        [MenuItem("Inkwave/Captures/Boss poses")]
        public static void Poses()
        {
            string dir = ArgValue("-captureOut") ?? "Builds/Captures/boss";
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Main Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            cam.fieldOfView = 45; cam.nearClipPlane = 0.1f; cam.farClipPlane = 300;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.62f, 0.8f, 0.95f);
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional; sun.shadows = LightShadows.Soft; sun.intensity = 1.3f;
            sun.transform.rotation = Quaternion.LookRotation(ThreeSpace.toUnity(-new Vector3(-0.41f, 0.83f, 0.58f).normalized));
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.72f, 0.85f); RenderSettings.ambientEquatorColor = new Color(0.6f, 0.6f, 0.6f); RenderSettings.ambientGroundColor = new Color(0.4f, 0.38f, 0.35f);
            var floor = GameObject.CreatePrimitive(PrimitiveType.Plane); floor.transform.localScale = new Vector3(6, 1, 6);
            var fm = new Material(Shader.Find("Inkwave/Debug/VertexColorLit")); fm.SetColor("_BaseColor", new Color(0.55f, 0.53f, 0.5f));
            floor.GetComponent<Renderer>().sharedMaterial = fm;
            Kits.init();
            var model = new BossModel(Ctx.hex("#2f5bff"), Ctx.hex("#ff8a14"), "high");
            Debug.Log($"[boss] {model.tris} tris, {model.renderers.Length} meshes");
            const float dt = 1 / 60f;
            void run(BossState st, float secs, System.Action<float> each = null) { for (float t = 0; t < secs; t += dt) { each?.Invoke(t); st.moveT += dt; model.update(dt, st); } }
            void shot(string name, Vector3 eye, Vector3 at)
            {
                ThreeSpace.cameraLookAt(cam, eye, at, Vector3.up);
                GreyBoxTools.Capture(cam, System.IO.Path.Combine(dir, name + ".png"));
            }
            // warm-up render (the first batch render can miss skinned meshes)
            var st = new BossState { phase = 1 };
            run(st, 0.5f);
            shot("warmup", new Vector3(9, 5, 12), new Vector3(0, 2.4f, 0));
            run(st, 2.5f);
            shot("idle_front", new Vector3(5, 4.5f, 13), new Vector3(0, 2.4f, 0.5f));
            shot("idle_side", new Vector3(14, 5, 1), new Vector3(0, 2.4f, 0));
            shot("idle_back", new Vector3(-6, 6, -13), new Vector3(0, 2.6f, -1));
            st = new BossState { phase = 1, move = "slam", movePhase = "tele", phaseDur = 1.15f, prm = new BossMoveParams { rings = new[] { 0f } } };
            run(st, 0.9f);
            shot("slam_tele", new Vector3(8, 4.5f, 12), new Vector3(0, 3, 1));
            st = new BossState { phase = 2, move = "sweep", movePhase = "act", phaseDur = 2.1f, aim = new Vector3(4, 0, 10) };
            run(st, 0.8f);
            shot("sweep_act", new Vector3(-6, 4, 13), new Vector3(0, 2.4f, 1));
            st = new BossState { phase = 2, stunned = true, phaseDur = 3 };
            run(st, 2.0f);
            shot("stun", new Vector3(6, 3.5f, 11), new Vector3(0, 1.6f, 1));
            st = new BossState { phase = 3 };
            run(st, 2.5f);
            shot("phase3", new Vector3(10, 5, 9), new Vector3(0, 2.4f, 0));
            st = new BossState { phase = 3, dead = true };
            run(st, 3.0f);
            shot("dead", new Vector3(9, 5, 11), new Vector3(0, 1.4f, 0));
            var cr = BossModel.makeCrablet(Ctx.hex("#2f5bff"), Ctx.hex("#ff8a14"), "high");
            cr.root.localPosition = new Vector3(2.5f, 0, 6);
            for (float t = 0; t < 1.2f; t += dt) cr.update(dt, 2, false);
            shot("crablet", new Vector3(3.6f, 1.0f, 7.6f), new Vector3(2.5f, 0.3f, 6));
            Debug.Log("[boss] captures → " + dir);
        }

        static string ArgValue(string name)
        {
            var a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }
    }
}
