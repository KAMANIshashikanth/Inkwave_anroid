// Graphics pipeline warm-up (the optimisation pass: "the game gets stuck sometimes"). On Vulkan the driver builds a
// pipeline (shader variant × render state × vertex layout × render pass) the first time a draw needs it, which stalls
// that frame for tens to hundreds of milliseconds — the first ink blob, the first special, the first kid LOD fade
// in a match. Dev/SmokeTest -smoketest-trace records every pipeline the game creates during phone runs into a
// .graphicsstate file; the files ship in Resources/Pso and are built here, on job threads, while the title screen is
// up — so a match finds them ready.
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;

namespace Inkwave
{
    public static class PsoWarmup
    {
        public static bool skip;   // the trace runs record what the game itself creates
        static GraphicsStateCollection[] cols;
        static int total;
        static float t0;
        static bool reported;

        public static void begin()
        {
            if (skip || cols != null) return;
            // a trace holds one graphics API's pipelines
            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Vulkan) { cols = new GraphicsStateCollection[0]; return; }
            cols = Resources.LoadAll<GraphicsStateCollection>("Pso");
            t0 = Time.realtimeSinceStartup;
            foreach (var c in cols)
            {
                total += c.totalGraphicsStateCount;
                c.WarmUp();   // asynchronous: the pipelines compile on job threads, nothing waits on the handle
            }
            if (cols.Length > 0) Debug.Log($"[Inkwave] pipeline warm-up: {total} states from {cols.Length} trace(s)");
        }

        /** once a second or so from the menus: log when everything is built (development builds) */
        public static void poll()
        {
            if (reported || cols == null || cols.Length == 0) return;
            int doneN = 0;
            foreach (var c in cols) doneN += c.completedWarmupCount;
            if (doneN < total) return;
            reported = true;
            if (Debug.isDebugBuild) Debug.Log($"[Inkwave] pipeline warm-up done: {doneN} states in {Time.realtimeSinceStartup - t0:0.0} s");
        }
    }
}
