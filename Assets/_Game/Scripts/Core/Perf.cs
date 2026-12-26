// Profiler markers around the game's own per-frame systems (the optimisation pass). They show up in the Unity Profiler
// and Dev/SmokeTest's -smoketest-perf report reads them with ProfilerRecorder. A marker costs next to nothing in a
// release player (no profiler attached), so they stay in.
using Unity.Profiling;

namespace Inkwave
{
    public static class Perf
    {
        public static readonly ProfilerMarker Input = new ProfilerMarker("Ink.Input");
        public static readonly ProfilerMarker Controller = new ProfilerMarker("Ink.Controller");
        public static readonly ProfilerMarker Match = new ProfilerMarker("Ink.Match");
        public static readonly ProfilerMarker Bots = new ProfilerMarker("Ink.Bots");
        public static readonly ProfilerMarker Actors = new ProfilerMarker("Ink.Actors");
        public static readonly ProfilerMarker Character = new ProfilerMarker("Ink.Character");
        public static readonly ProfilerMarker Projectiles = new ProfilerMarker("Ink.Projectiles");
        public static readonly ProfilerMarker Subs = new ProfilerMarker("Ink.Subs");
        public static readonly ProfilerMarker Specials = new ProfilerMarker("Ink.Specials");
        public static readonly ProfilerMarker Fx = new ProfilerMarker("Ink.Fx");
        public static readonly ProfilerMarker Rig = new ProfilerMarker("Ink.Rig");
        public static readonly ProfilerMarker Arc = new ProfilerMarker("Ink.Arc");
        public static readonly ProfilerMarker Paint = new ProfilerMarker("Ink.Paint");
        public static readonly ProfilerMarker LevelView = new ProfilerMarker("Ink.LevelView");
        public static readonly ProfilerMarker Hud = new ProfilerMarker("Ink.Hud");
        public static readonly ProfilerMarker Ambience = new ProfilerMarker("Ink.Ambience");
        // Boss Battle (inside Ink.Match): the whole boss, its model / animator, its hazards (damage, paint, visuals)
        public static readonly ProfilerMarker Boss = new ProfilerMarker("Ink.Boss");
        public static readonly ProfilerMarker BossModel = new ProfilerMarker("Ink.Boss.Model");
        public static readonly ProfilerMarker BossHz = new ProfilerMarker("Ink.Boss.Hz");
        // inside Ink.Hud
        public static readonly ProfilerMarker HudFx = new ProfilerMarker("Ink.Hud.Fx");
        public static readonly ProfilerMarker HudTop = new ProfilerMarker("Ink.Hud.Top");
        public static readonly ProfilerMarker HudCross = new ProfilerMarker("Ink.Hud.Cross");
        public static readonly ProfilerMarker HudMap = new ProfilerMarker("Ink.Hud.Map");
        public static readonly ProfilerMarker HudWorld = new ProfilerMarker("Ink.Hud.World");

        // the order of the -smoketest-perf report
        public static readonly string[] Names =
        {
            "Ink.Input", "Ink.Controller", "Ink.Match", "Ink.Bots", "Ink.Actors", "Ink.Character", "Ink.Projectiles", "Ink.Subs",
            "Ink.Specials", "Ink.Fx", "Ink.Rig", "Ink.Arc", "Ink.Paint", "Ink.LevelView", "Ink.Hud", "Ink.Ambience",
            "Ink.Boss", "Ink.Boss.Model", "Ink.Boss.Hz",
            "Ink.Hud.Fx", "Ink.Hud.Top", "Ink.Hud.Cross", "Ink.Hud.Map", "Ink.Hud.World",
        };
    }
}
