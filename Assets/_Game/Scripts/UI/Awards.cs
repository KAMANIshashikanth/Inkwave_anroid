// Port of menu-art.js computeAwards / AWARDS / MATCH_TAGS: the results screen's awards, derived honestly from the final
// stats only (turf, splats, deaths — no timeline, so no "comeback" awards). Each player can hold several; the local
// player's show as big stamped medals, everyone's as small badges in the squad rows. Match tags from the final margin.
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Inkwave
{
    public static class Awards
    {
        public class Def { public string id, label, metal, icon, desc; }
        public class Award { public Def def; public string value; }
        public static readonly Dictionary<string, Def> AWARDS = new Dictionary<string, Def>
        {
            ["mvp"] = new Def { id = "mvp", label = "MVP", metal = "gold", icon = "star", desc = "Best all-round score on the winning team" },
            ["turf"] = new Def { id = "turf", label = "TURF KING", metal = "gold", icon = "crown", desc = "Most turf inked in the match" },
            ["splats"] = new Def { id = "splats", label = "TOP SPLATTER", metal = "silver", icon = "splat", desc = "Most splats in the match" },
            ["inker"] = new Def { id = "inker", label = "TOP INKER", metal = "silver", icon = "roller", desc = "Most turf inked on their team" },
            ["untouchable"] = new Def { id = "untouchable", label = "UNTOUCHABLE", metal = "bronze", icon = "shield", desc = "Never got splatted" },
            ["survivor"] = new Def { id = "survivor", label = "SURVIVOR", metal = "bronze", icon = "buoy", desc = "Splatted the fewest times" },
            ["pure"] = new Def { id = "pure", label = "PURE PAINTER", metal = "bronze", icon = "brush", desc = "Top-3 turf without splatting anyone" },
        };
        static readonly string[] ORDER = { "mvp", "turf", "splats", "inker", "untouchable", "survivor", "pure" };
        public class Tag { public string id, label, icon, value; }

        // ui.css .iw-medal metals: light / mid / dark
        public static Color metal(string m, int k) => m == "silver" ? Ctx.hex(k == 0 ? "#ffffff" : k == 1 ? "#b9c3d8" : "#5d6780")
                                                    : m == "bronze" ? Ctx.hex(k == 0 ? "#ffd3b0" : k == 1 ? "#d9824a" : "#7a3e18")
                                                    : Ctx.hex(k == 0 ? "#fff2a8" : k == 1 ? "#f2b22e" : "#9a5c08");

        static string fmtInt(float v) => ((long)v).ToString("#,0");

        // boss mode (co-op: one squad, no team split — the MVP is given win or lose)
        public static readonly Dictionary<string, Def> BOSS_AWARDS = new Dictionary<string, Def>
        {
            ["mvp"] = new Def { id = "mvp", label = "MVP", metal = "gold", icon = "star", desc = "Best all-round score against HULLBREAKER" },
            ["heavy"] = new Def { id = "heavy", label = "HEAVY HITTER", metal = "gold", icon = "pow", desc = "Dealt the most damage to the boss" },
            ["crit"] = new Def { id = "crit", label = "SHELL CRACKER", metal = "silver", icon = "crit", desc = "Most weak-point hits" },
            ["brood"] = new Def { id = "brood", label = "BROOD BUSTER", metal = "silver", icon = "splat", desc = "Popped the most crablets" },
            ["unsinkable"] = new Def { id = "unsinkable", label = "UNSINKABLE", metal = "bronze", icon = "anchor", desc = "Never got splatted" },
            ["survivor"] = new Def { id = "survivor", label = "SURVIVOR", metal = "bronze", icon = "buoy", desc = "Splatted the fewest times" },
            ["cleaner"] = new Def { id = "cleaner", label = "CLEANUP CREW", metal = "bronze", icon = "roller", desc = "Painted over the most boss ink" },
        };
        static readonly string[] BOSS_ORDER = { "mvp", "heavy", "crit", "brood", "unsinkable", "survivor", "cleaner" };
        /** menu-art.js computeBossAwards: Boss Battle awards from the final stats (damage, weak hits, crablets, survival) */
        public static List<Award>[] computeBoss(IList<MatchSummary.PlayerLine> players)
        {
            int n = players.Count;
            var by = new List<Award>[n];
            for (int i = 0; i < n; i++) by[i] = new List<Award>();
            void give(int i, string id, string value) { if (!by[i].Any(a => a.def.id == id)) by[i].Add(new Award { def = BOSS_AWARDS[id], value = value }); }
            float dmg(int i) => Mathf.Max(0, players[i].damage); int weak(int i) => Mathf.Max(0, players[i].weakHits);
            int splats(int i) => Mathf.Max(0, players[i].splats); int deaths(int i) => Mathf.Max(0, players[i].deaths); float turf(int i) => Mathf.Max(0, players[i].turf);
            var P = Enumerable.Range(0, n).ToList();
            if (n == 0) return by;
            float md = P.Max(dmg), mt = P.Max(turf); int mw = P.Max(weak), ms = P.Max(splats), mD = Mathf.Max(1, P.Max(deaths));
            if (md > 0) foreach (var i in P.Where(i => dmg(i) == md)) give(i, "heavy", $"{fmtInt(dmg(i))} damage");
            if (mw >= 3) foreach (var i in P.Where(i => weak(i) == mw)) give(i, "crit", $"{mw} weak-point hits");
            if (ms >= 2) foreach (var i in P.Where(i => splats(i) == ms)) give(i, "brood", $"{ms} crablets");
            if (mt > 0) foreach (var i in P.Where(i => turf(i) == mt)) give(i, "cleaner", $"{fmtInt(turf(i))}p inked");
            var active = P.Where(i => dmg(i) > 0 || turf(i) >= 30).ToList();
            var zero = active.Where(i => deaths(i) == 0).ToList();
            if (zero.Count > 0 && zero.Count <= 3) foreach (var i in zero) give(i, "unsinkable", "Never splatted");
            else if (zero.Count == 0 && active.Count > 0)
            {
                int m = active.Min(deaths); var s = active.Where(i => deaths(i) == m).ToList();
                if (s.Count == 1) give(s[0], "survivor", $"Splatted {m}×");
            }
            float score(int i) => dmg(i) / Mathf.Max(1, md) + 0.35f * (weak(i) / (float)Mathf.Max(1, mw)) + 0.2f * (splats(i) / (float)Mathf.Max(1, ms)) + 0.15f * (turf(i) / Mathf.Max(1, mt)) - 0.25f * (deaths(i) / (float)mD);
            var cand = P.Where(i => dmg(i) > 0 || turf(i) > 0).ToList();
            if (cand.Count > 0) { int b = cand[0]; foreach (var i in cand) if (score(i) > score(b) + 1e-9f) b = i; give(b, "mvp", "Top all-round score"); }
            foreach (var list in by) list.Sort((x, y) => System.Array.IndexOf(BOSS_ORDER, x.def.id).CompareTo(System.Array.IndexOf(BOSS_ORDER, y.def.id)));
            return by;
        }

        /** players: the results lines; win: did the local team win; percents: final coverage (0..1 or 0..100) */
        public static (List<Award>[] byPlayer, List<Tag> match) compute(IList<MatchSummary.PlayerLine> players, bool win, Vector2 percents)
        {
            int n = players.Count;
            var by = new List<Award>[n];
            for (int i = 0; i < n; i++) by[i] = new List<Award>();
            void give(int i, string id, string value) { if (!by[i].Any(a => a.def.id == id)) by[i].Add(new Award { def = AWARDS[id], value = value }); }
            float turf(int i) => Mathf.Max(0, players[i].turf);
            int splats(int i) => Mathf.Max(0, players[i].splats);
            int deaths(int i) => Mathf.Max(0, players[i].deaths);
            var all = Enumerable.Range(0, n).ToList();
            if (n > 0)
            {
                // Turf King — most turf in the lobby (ties share the crown)
                float mt = all.Max(turf);
                var kings = mt > 0 ? all.Where(i => turf(i) == mt).ToList() : new List<int>();
                foreach (var i in kings) give(i, "turf", $"{fmtInt(turf(i))}p inked");
                // Top Inker — best painter on each team that doesn't already hold the crown
                for (int t = 0; t < 2; t++)
                {
                    var team = all.Where(i => players[i].team == t).ToList();
                    if (team.Count == 0 || team.Any(kings.Contains)) continue;
                    float m = team.Max(turf);
                    if (m > 0) foreach (var i in team.Where(i => turf(i) == m)) give(i, "inker", $"{fmtInt(turf(i))}p inked");
                }
                // Top Splatter
                int ms = all.Max(splats);
                if (ms > 0) foreach (var i in all.Where(i => splats(i) == ms)) give(i, "splats", $"{ms} splat{(ms == 1 ? "" : "s")}");
                // Untouchable (never splatted — only special when few managed it) / Survivor (unique fewest)
                var active = all.Where(i => turf(i) >= 30 || splats(i) > 0).ToList();
                var zero = active.Where(i => deaths(i) == 0).ToList();
                if (zero.Count > 0 && zero.Count <= 3) foreach (var i in zero) give(i, "untouchable", "Never splatted");
                else if (zero.Count == 0 && active.Count > 0)
                {
                    int md = active.Min(deaths);
                    var s = active.Where(i => deaths(i) == md).ToList();
                    if (s.Count == 1) give(s[0], "survivor", $"Splatted {md}×");
                }
                // Pure Painter — top-3 turf with zero splats
                foreach (var i in all.OrderByDescending(turf).Take(3).Where(i => splats(i) == 0 && turf(i) > 0)) give(i, "pure", $"{fmtInt(turf(i))}p · 0 splats");
                // MVP — best normalised all-round score on the winning team
                int self = all.FirstOrDefault(i => players[i].local);
                int selfTeam = n > 0 && players[self].local ? players[self].team : 0;
                int wt = win ? selfTeam : 1 - selfTeam;
                float mT = Mathf.Max(1, mt), mS = Mathf.Max(1, ms), mD = Mathf.Max(1, all.Max(deaths));
                float score(int i) => turf(i) / mT + 0.55f * (splats(i) / mS) - 0.3f * (deaths(i) / mD);
                var winners = all.Where(i => players[i].team == wt && (turf(i) > 0 || splats(i) > 0)).ToList();
                if (winners.Count > 0)
                {
                    int best = winners[0];
                    foreach (var i in winners) if (score(i) > score(best) + 1e-9f || (Mathf.Abs(score(i) - score(best)) < 1e-9f && turf(i) > turf(best))) best = i;
                    give(best, "mvp", "Top all-round score");
                }
                foreach (var list in by) list.Sort((x, y) => System.Array.IndexOf(ORDER, x.def.id) - System.Array.IndexOf(ORDER, y.def.id));
            }
            // match tags from the final coverage margin (percentage points)
            float pa = percents.x, pb = percents.y;
            if (pa <= 1.0001f && pb <= 1.0001f) { pa *= 100; pb *= 100; }
            float margin = Mathf.Abs(pa - pb);
            var match = new List<Tag>();
            if (margin < 3) match.Add(new Tag { id = "close", label = "PHOTO FINISH", icon = "stopwatch", value = $"{margin:0.0}% margin" });
            else if (margin >= 20) match.Add(new Tag { id = "landslide", label = "LANDSLIDE", icon = "wave", value = $"+{margin:0.0}%" });
            return (by, match);
        }
    }
}
