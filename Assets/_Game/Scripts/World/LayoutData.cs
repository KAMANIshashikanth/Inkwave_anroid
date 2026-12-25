// A stage layout baked from the JS (Tools/bake/layouts.mjs: src/world/maps.js MAP_LAYOUTS → Resources/Stages/<id>/
// layout.json), turned back into the LayoutDef that MapKit's helpers produce — the same structure the hand-ported
// Stages/Tidewater/TidewaterLayout.cs builds. Mode variants (variants.js onlyIn / notIn) stay on the pieces;
// load(id, mode) applies MapKit.layoutFor(layout, mode) as main.js does with layoutFor(MAP_LAYOUTS[id], mode).
// The JSON also carries the web lightmap hashes (assets/lightmaps/<id>[.zones].json), the layout parity oracle.
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Inkwave.World
{
    public static class LayoutData
    {
        [Serializable] class PieceJ
        {
            public string kind, color, tag, onlyIn, notIn;
            public double[] min, max, center, size, low, high;   // exact JS doubles (Level builds in double)
            public float[] mural, noPaint, oct;
            public double rotY;
            public double width, thickness = 0.6;
            public float bevel;
            public bool thin, hasBevel;
            public int pattern = -1, paint = -1, solid = -1, grate = -1, roof = -1, perch = -1, noNav = -1, rail = -1, hidden = -1, render = -1;
        }
        [Serializable] class BoundsJ { public float minX, maxX, minZ, maxZ; }   // (StageBounds is not [Serializable])
        [Serializable] class IntroJ { public float[] from, lookFrom; public float toBack; }
        [Serializable] class ArtJ { public float[] from, look; public float fov; }
        /** the web lightmap's parity oracle per mode: hash + the ppm / size it was laid out with (empty hash = no bake) */
        [Serializable] public class HashJ { public string turf, zones; public float turfPpm, zonesPpm; public int turfSize, zonesSize; }
        [Serializable] class LayoutJ
        {
            public string id, water;
            public int envBoats = -1;
            public BoundsJ bounds;
            public float[] spawnPads, lamps, palms, flags;
            public float spawnBarrier;
            public IntroJ intro;
            public bool hasArt;
            public ArtJ art;
            public HashJ hash;
            public PieceJ[] single, half;
        }

        static Vector3 v3(float[] a) => a != null && a.Length >= 3 ? new Vector3(a[0], a[1], a[2]) : Vector3.zero;
        static Vector3 v3(double[] a) => a != null && a.Length >= 3 ? new Vector3((float)a[0], (float)a[1], (float)a[2]) : Vector3.zero;
        static bool? tri(int b) => b < 0 ? (bool?)null : b > 0;
        static string str(string s) => string.IsNullOrEmpty(s) ? null : s;

        static BlockDef piece(PieceJ p)
        {
            var d = new BlockDef
            {
                kind = p.kind,
                rotY = p.rotY, width = (float)p.width, thickness = (float)p.thickness, thin = p.thin,
                dWidth = p.width, dThickness = p.thickness,
                color = str(p.color), tag = str(p.tag), onlyIn = str(p.onlyIn), notIn = str(p.notIn),
                pattern = p.pattern < 0 ? (int?)null : p.pattern,
                paint = tri(p.paint), solid = tri(p.solid), grate = tri(p.grate), roof = tri(p.roof), perch = tri(p.perch),
                noNav = tri(p.noNav), rail = tri(p.rail), hidden = tri(p.hidden), render = tri(p.render),
                bevel = p.hasBevel ? p.bevel : (float?)null,
            };
            switch (p.kind)
            {
                case "box": d.min = v3(p.min); d.max = v3(p.max); d.dMin = p.min; d.dMax = p.max; break;
                case "obox": d.center = v3(p.center); d.size = v3(p.size); d.dCenter = p.center; d.dSize = p.size; break;
                case "ramp": d.low = v3(p.low); d.high = v3(p.high); d.dLow = p.low; d.dHigh = p.high; break;
                default: throw new Exception($"[inkwave] layout piece kind '{p.kind}' unknown");
            }
            if (p.mural != null && p.mural.Length > 0)
            {
                d.mural = new List<MuralRef>();
                for (int k = 0; k + 3 < p.mural.Length; k += 4) d.mural.Add(new MuralRef(p.mural[k], p.mural[k + 1], p.mural[k + 2], (int)p.mural[k + 3]));
            }
            if (p.noPaint != null && p.noPaint.Length > 0)
            {
                d.noPaint = new List<Vector3>();
                for (int k = 0; k + 2 < p.noPaint.Length; k += 3) d.noPaint.Add(new Vector3(p.noPaint[k], p.noPaint[k + 1], p.noPaint[k + 2]));
            }
            if (p.oct != null && p.oct.Length >= 3) d.oct = v3(p.oct);
            return d;
        }

        /** the full layout (every mode's pieces); null when the stage is not baked */
        public static LayoutDef loadAll(string id) => loadAll(id, out _);

        public static LayoutDef loadAll(string id, out HashJ hash)
        {
            hash = null;
            var ta = Resources.Load<TextAsset>($"Stages/{id}/layout");
            if (ta == null) { Debug.LogWarning($"[inkwave] no baked layout for {id} — run Tools/bake/layouts.mjs"); return null; }
            var j = JsonUtility.FromJson<LayoutJ>(ta.text);
            hash = j.hash;
            var L = new LayoutDef
            {
                id = j.id,
                water = str(j.water),
                envBoats = tri(j.envBoats),
                bounds = new StageBounds { minX = j.bounds.minX, maxX = j.bounds.maxX, minZ = j.bounds.minZ, maxZ = j.bounds.maxZ },
                spawnPads = new[] { v3(j.spawnPads), j.spawnPads.Length >= 6 ? new Vector3(j.spawnPads[3], j.spawnPads[4], j.spawnPads[5]) : Vector3.zero },
                spawnBarrier = j.spawnBarrier,
                intro = new IntroDef { from = v3(j.intro.from), lookFrom = v3(j.intro.lookFrom), toBack = j.intro.toBack },
            };
            if (j.hasArt) { L.artFrom = v3(j.art.from); L.artLook = v3(j.art.look); L.artFov = j.art.fov; }
            foreach (var p in j.single) L.single.Add(piece(p));
            foreach (var p in j.half) L.half.Add(piece(p));
            for (int k = 0; k + 1 < j.lamps.Length; k += 2) L.lamps.Add(new Vector2(j.lamps[k], j.lamps[k + 1]));
            for (int k = 0; k + 1 < j.palms.Length; k += 2) L.palms.Add(new Vector2(j.palms[k], j.palms[k + 1]));
            for (int k = 0; k + 2 < j.flags.Length; k += 3) L.flags.Add(new Vector3(j.flags[k], j.flags[k + 1], j.flags[k + 2]));
            return L;
        }

        /** the layout as built in `mode` ("turf" | "zones"); null when the stage is not baked */
        public static LayoutDef load(string id, string mode = "turf")
        {
            var L = loadAll(id);
            return L == null ? null : MapKit.layoutFor(L, mode);
        }
    }
}
