// Port of src/world/zones-data.js — the Zone Control zones per stage (Game/Zones.cs reads them). Drawn by hand on the
// stage top-downs, snapped to the nearest walls / drops. Coordinates are world (three space) metres (x, z); y0…y1 = the
// floor heights that count.
//   center: one zone or two (a two-zone centre: both must be held)
//   side:   the zone on Alpha's half (closer to Alpha's spawn); Bravo's is its 180° mirror
//   zone:   one outline or several parts (one shared coverage)
using System.Collections.Generic;
using UnityEngine;

namespace Inkwave.World
{
    public class ZoneDef { public List<Vector2[]> polys = new List<Vector2[]>(); public float y0 = -2, y1 = 6; }
    public class ZoneSet { public ZoneDef[] center; public ZoneDef side; public bool placeholder; }

    public static class ZonesData
    {
        static Vector2[] rect(float x0, float x1, float z0, float z1) => new[] { new Vector2(x0, z0), new Vector2(x1, z0), new Vector2(x1, z1), new Vector2(x0, z1) };
        // turned rectangle: centre, local x axis (unit), half extents along local x / local z (= (-az, ax))
        static Vector2[] orect(float cx, float cz, Vector2 ax, float hx, float hz)
        {
            var o = new Vector2[4]; int n = 0;
            foreach (var (i, k) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                o[n++] = new Vector2(R3(cx + ax.x * hx * i - ax.y * hz * k), R3(cz + ax.y * hx * i + ax.x * hz * k));
            return o;
        }
        static Vector2[] circle(float cx, float cz, float r, int n = 24)
        {
            var o = new Vector2[n];
            for (int i = 0; i < n; i++) { float a = i / (float)n * Mathf.PI * 2; o[i] = new Vector2(R3(cx + Mathf.Cos(a) * r), R3(cz + Mathf.Sin(a) * r)); }
            return o;
        }
        static float R3(float v) => Mathf.Round(v * 1000) / 1000;
        static ZoneDef Z(float y0, float y1, params Vector2[][] parts) { var z = new ZoneDef { y0 = y0, y1 = y1 }; z.polys.AddRange(parts); return z; }
        static readonly Vector2 K35 = new Vector2(0.819f, -0.574f);   // Kelpline berth: local x axis (the whole berth is turned 35°)
        static readonly Vector2 X31 = new Vector2(0.857f, 0.514f);    // Crossroads Market: the tram street / market hall axis
        static readonly Vector2 L45 = new Vector2(-0.707f, 0.707f);   // Lockgate: the humpback bridge's run

        public static ZoneSet get(string stage)
        {
            switch (stage)
            {
                // the ferry's sun deck either side of the wheelhouse (two-zone centre); the tug up on blocks
                case "halyard": return new ZoneSet { center = new[] { Z(3.5f, 4.1f, rect(1.5f, 6.5f, -2.9f, 2.9f)), Z(3.5f, 4.1f, rect(-6.5f, -1.5f, -2.9f, 2.9f)) }, side = Z(2.3f, 2.9f, rect(14.5f, 20.5f, -24, -13)) };
                // the round Jubilee terrace (dais + ring) round the clock tower; a patch of the square against the colonnade stair
                case "tidewater": return new ZoneSet { center = new[] { Z(0.8f, 1.3f, circle(0, 0, 8.55f)) }, side = Z(-0.5f, 0.3f, rect(10, 17.5f, -20, -10)) };
                // the mid landing across the berth's full width; the Block 4A container plateau
                case "kelpline": return new ZoneSet { center = new[] { Z(-0.3f, 2.6f, orect(0, 0, K35, 6.5f, 7)) }, side = Z(2.3f, 2.9f, orect(-2.1f, -22.2f, K35, 4, 6.5f)) };
                // the Great Pan's two quarters beside the wind pump (two-zone centre); the packing-shed roof
                case "saltpan": return new ZoneSet { center = new[] { Z(-1.4f, -0.9f, rect(3.6f, 13, -0.8f, 8)), Z(-1.4f, -0.9f, rect(-13, -3.6f, -8, 0.8f)) }, side = Z(3.0f, 4.4f, rect(-26, -15, -25, -18)) };
                // the market hall floor the length of the tram; the tram pier out to its end over the harbour
                case "crossmarket": return new ZoneSet { center = new[] { Z(-0.2f, 0.5f, orect(0, 0, X31, 5, 6)) }, side = Z(-0.2f, 0.5f, orect(-22.88f, -13.72f, X31, 6.2f, 3.95f)) };
                // the humpback bridge between its parapets; two yard pockets per side
                case "lockgate": return new ZoneSet { center = new[] { Z(0.3f, 3.5f, orect(0, 0, L45, 15.5f, 2.2f)) }, side = Z(-0.3f, 0.4f, rect(-1.5f, 5.5f, -28, -18), rect(-15.5f, -8, -25.5f, -18.7f)) };
                // San Vito's sagrato, the whole open platform round the tempietto; the promenade bulge on the sea wall
                case "terraces": return new ZoneSet { center = new[] { Z(1.0f, 1.4f, rect(-8, 8, -6, 6)) }, side = Z(-0.3f, 0.4f, new[] { new Vector2(14.4f, -27.1f), new Vector2(20, -22.5f), new Vector2(20, -15.2f), new Vector2(14.4f, -10.6f) }) };
            }
            return null;
        }
    }
}
