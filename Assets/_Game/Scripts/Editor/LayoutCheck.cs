using System.IO;
using System.Linq;
using Inkwave.World;
using UnityEngine;

namespace Inkwave.EditorTools
{
    /// <summary>
    /// The lightmap layout checksum of a stage, as main.js _loadLightmap computes it (must equal assets/lightmaps/&lt;id&gt;.json
    /// "hash"), plus the faces it hashes in Builds/layout-<id>.txt for diffing against the web (Tools/bake/layout-faces.mjs).
    /// Unity -batchmode -quit -projectPath . -executeMethod Inkwave.EditorTools.LayoutCheck.Stage -stage &lt;id&gt;
    /// </summary>
    public static class LayoutCheck
    {
        /** bare (no prop colliders) turf layout of a baked stage through the JSON path: -stage &lt;id&gt; (diff with layout-faces.mjs) */
        public static void Stage()
        {
            var args = System.Environment.GetCommandLineArgs();
            int i = System.Array.IndexOf(args, "-stage");
            string id = i >= 0 && i + 1 < args.Length ? args[i + 1] : "tidewater";
            check(id, LayoutData.load(id), 8, 2048);
        }

        /// <summary>
        /// Layout parity of every baked stage through the JSON path (World/LayoutData.cs ← Tools/bake/layouts.mjs): per stage
        /// and mode (turf + zones where the web ships a zones lightmap) the level built with the mode's pieces and the mode's
        /// prop colliders (Resources/Stages/&lt;id&gt;/colliders.&lt;mode&gt;.json) must hash to the web lightmap's hash. Tidewater's JSON path
        /// was proven equal to the hand port it replaced (bbbd2a65 bare / 8b3b5d82 dressed, 2026-11-15). Table → Builds/layout-hashes.txt.
        /// Unity -batchmode -quit -projectPath . -executeMethod Inkwave.EditorTools.LayoutCheck.All
        /// </summary>
        public static void All()
        {
            var rows = new System.Collections.Generic.List<string> { "stage mode colliders ours web result" };
            int ok = 0, n = 0;
            foreach (var id in new[] { "tidewater", "kelpline", "halyard", "saltpan", "crossmarket", "lockgate", "terraces" })
            {
                var all = LayoutData.loadAll(id, out var h);
                if (all == null) { rows.Add($"{id} - - - - NOT-BAKED"); n++; continue; }
                foreach (var mode in new[] { "turf", "zones" })
                {
                    string web = mode == "turf" ? h.turf : h.zones;
                    if (string.IsNullOrEmpty(web)) continue;
                    float ppm = mode == "turf" ? h.turfPpm : h.zonesPpm;
                    int size = mode == "turf" ? h.turfSize : h.zonesSize;
                    var cols = StageColliders.load(id, mode);
                    var level = new Level(MapKit.layoutFor(all, mode), cols);
                    level.layoutLightmap(ppm, size);
                    bool match = level.layoutHash == web;
                    n++; if (match) ok++;
                    rows.Add($"{id} {mode} {cols.Count} {level.layoutHash} {web} {(match ? "MATCH" : "MISMATCH")}");
                }
            }
            Directory.CreateDirectory("Builds");
            File.WriteAllLines("Builds/layout-hashes.txt", rows);
            foreach (var r in rows) Debug.Log("[Inkwave] layout-hash " + r);
            Debug.Log($"[Inkwave] layout-hash summary: {ok}/{n} stage modes match the web lightmaps");
        }

        static void check(string id, LayoutDef layout, float ppm, int size)
        {
            var level = new Level(layout);
            level.layoutLightmap(ppm, size);
            Debug.Log($"[Inkwave] layout {id}: hash {level.layoutHash}, {level.faces.Count} faces");
            File.WriteAllLines($"Builds/blocks-{id}.txt", level.blocks.Select(b => string.Join(" ", new[] { b.center.x, b.center.y, b.center.z, b.half.x, b.half.y, b.half.z }.Select(v => System.Math.Floor((double)v * 100.0 + 0.5).ToString())) + (b.solid ? " S" : " -") + (b.hidden ? "H" : "")));
            foreach (int i in new[] { 40, 49, 58, 67 }.Where(k => k < level.blocks.Count))
            {
                var b = level.blocks[i];
                Debug.Log($"[Inkwave] block {i}: center {b.center.x:0.###},{b.center.y:0.###},{b.center.z:0.###} half {b.half.x:0.###},{b.half.y:0.###},{b.half.z:0.###} aligned {b.aligned} axes {string.Join(" | ", b.axes.Select(a => $"{a.x:0.###},{a.y:0.###},{a.z:0.###}"))}");
            }
            Directory.CreateDirectory("Builds");
            File.WriteAllLines($"Builds/layout-{id}.txt", level.faces.Select(f =>
                string.Join(" ", new[] { f.origin.x, f.origin.y, f.origin.z, f.su, f.sv }.Select(v => System.Math.Floor((double)v * 100.0 + 0.5).ToString())) + " b" + f.block));
        }
    }
}
