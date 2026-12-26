// Self-playing match for automated checks (the Unity side of INKWAVE's `?autostart=…&autopilot` + tools/smoke.sh).
// Only active when the player is launched with -smoketest (development builds / editor). The local player is handed
// to a bot brain so the whole loop runs unattended; screenshots and a summary land in -smoketest-out.
//   -smoketest-seconds N   match length (default 60)     -smoketest-timescale X   sim speed (default 1)
//   -smoketest-weapon ID   the local player's main weapon (default shooter)
//   -smoketest-sub ID      the local player's sub (default: the weapon's own)
//   -smoketest-map ID      the stage (default tidewater; any baked layout: Resources/Stages/<id>/layout.json)
//   -smoketest-bloom off   skip the bloom pass on a tier that has it (A/B frame-rate runs)
//   -smoketest-fx off      the stub Fx: no particles / FX hooks (A/B frame-rate runs)
//   -smoketest-kiddetail off  the squidkids' first-pass materials (no KID_* detail variants: A/B frame-rate runs)
//   -smoketest-touch on    the touch controls + the touch HUD layout on a desktop (Task 13: nothing overlaps the buttons)
//   -smoketest-lefthanded  with touch: the mirrored cluster (the minimap moves right)
//   -smoketest-maphold     hold the map open twice (alive ~20 s in, then while splatted): map_hold / map_splatted shots
//   -smoketest-ready-hold  the autopilot waits 1.5 s on a full special gauge (ready_* shots of the special-ready FX)
//   -smoketest-rotate N    N stage switches (teardown + rebuild, Config.MAPS order, day / dusk flipping) before the match
//   -smoketest-keep-settings  use the device's saved settings (default: the game's defaults, so runs compare)
//   -smoketest-fps X       auto | 30 | 60: the frame-rate cap (default 60; auto = Core/FramePacer)
//   -smoketest-trace       record every graphics pipeline the run creates (no warm-up from Resources/Pso) and save it
//                          as pso_<map>_<time>.graphicsstate in the output folder (Core/PsoWarmup.cs ships them)
//   -smoketest-bench       (with -smoketest-perf) 15 s into play, pause the match and time the GPU with each shader group /
//                          render feature switched off in turn (bench.txt)
//   -smoketest-perf        frame-time report: no screenshots during play; per-system markers (Core/Perf.cs), CPU / GPU
//                          frame timing, render counters, GC allocations and memory → the summary + perf.txt
#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System.Collections;
using System.IO;
using System.Text;
using UnityEngine;

namespace Inkwave.Dev
{
    public class SmokeTest : MonoBehaviour
    {
        string outDir;
        int errors;
        readonly StringBuilder log = new StringBuilder();
        float fpsSum; int fpsN; float fpsMin = 999;
        bool perf;
        static UnityEngine.Rendering.GraphicsStateCollection trace;
        PerfReport perfRec;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Arm()
        {
            if (!HasArg("-smoketest")) return;
            // keep running when the window loses focus (the player settings pause it — fine for play, but an unattended run
            // must not freeze because someone clicked another window)
            Application.runInBackground = true;
            GameMain.autopilot = true;
            GameMain.defaultSettings = !HasArg("-smoketest-keep-settings");   // the saved settings only on request
            GameMain.forceTouch = Arg("-smoketest-touch") == "on";   // the touch layer + touch HUD layout on a desktop (overlap checks)
            GameMain.forceLeftHanded = HasArg("-smoketest-lefthanded");
            GameMain.matchSeconds = float.TryParse(Arg("-smoketest-seconds"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) ? s : 60;
            GameMain.startWeapon = Arg("-smoketest-weapon");
            GameMain.startSub = Arg("-smoketest-sub");
            GameMain.startSpecial = Arg("-smoketest-special");
            if (Arg("-smoketest-time") == "dusk") GameMain.stageTime = "dusk";
            if (Arg("-smoketest-mode") == "zones") GameMain.stageMode = "zones";   // Zone Control (the stage's zones variant)
            if (Arg("-smoketest-mode") == "boss") GameMain.autopilotMode = "boss"; // Boss Battle (on the turf variant)
            if (Arg("-smoketest-map") is string map) GameMain.startMap = map;
            if (Arg("-smoketest-bloom") == "off") GameMain.noBloom = true;
            if (Arg("-smoketest-fx") == "off") GameMain.noFx = true;
            if (Arg("-smoketest-screenfx") == "off") GameMain.noScreenFx = true;
            if (Arg("-smoketest-wake") == "off") GameMain.noWake = true;
            if (float.TryParse(Arg("-smoketest-scale"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var sc)) GameMain.scaleOverride = sc;
            if (int.TryParse(Arg("-smoketest-msaa"), out var ms)) GameMain.msaaOverride = ms;
            if (Arg("-smoketest-kiddetail") == "off") CharacterMats.detail = false;
            if (Arg("-smoketest-fps") is string fa) GameMain.forceFps = fa == "auto" ? -1 : int.TryParse(fa, out var fv) ? fv : 0;
            if (Arg("-smoketest-roster") == "random")
            {
                GameMain.randomRoster = true;
                var seedArg = Arg("-smoketest-seed");
                GameMain.rosterSeed = seedArg != null && int.TryParse(seedArg, out var sd) ? sd
                    : unchecked((int)(System.DateTime.UtcNow.Ticks & 0x7fffffff)) | 1;
            }
            if (HasArg("-smoketest-trace"))
            {
                PsoWarmup.skip = true;
                trace = new UnityEngine.Rendering.GraphicsStateCollection();
                trace.BeginTrace();
            }
            var go = new GameObject("SmokeTest");
            DontDestroyOnLoad(go);
            go.AddComponent<SmokeTest>();
        }

        void Awake()
        {
            Application.logMessageReceived += (msg, stack, type) =>
            {
                if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) { errors++; Log($"ERROR {type}: {msg}\n{stack}"); }
            };
        }

        IEnumerator Start()
        {
            outDir = Arg("-smoketest-out") ?? Application.persistentDataPath;
            Directory.CreateDirectory(outDir);
            float ts = float.TryParse(Arg("-smoketest-timescale"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : 1;
            perf = HasArg("-smoketest-perf");
            Log($"start: screen {Screen.width}x{Screen.height}, timescale {ts}, match {GameMain.matchSeconds}s{(perf ? ", perf" : "")}");
            if (GameMain.randomRoster) Log($"roster: random seed {GameMain.rosterSeed}");
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline is UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset urp)
                Log($"render: quality {G.quality?.id} scale {urp.renderScale:0.000} ({Screen.width * urp.renderScale:0}x{Screen.height * urp.renderScale:0}) msaa {urp.msaaSampleCount} dpi {Screen.dpi:0} api {SystemInfo.graphicsDeviceType} gpu {SystemInfo.graphicsDeviceName}");
            yield return new WaitForSecondsRealtime(1.0f);
            Time.timeScale = ts;
            yield return Shot("01_intro");
            // -smoketest-rotate N: N stage switches first (the temporary rotation: teardown + rebuild of the next stage /
            // time), a moment of play and a frame of each; the measured match then runs on the last one
            int rot = int.TryParse(Arg("-smoketest-rotate"), out var rn) ? rn : 0;
            if (rot > 0) GameMain.rotateInAutopilot = true;
            for (int r = 1; r <= rot; r++)
            {
                GameMain.instance.startMatch();
                while (G.match == null || G.match.state != "playing") yield return null;
                yield return new WaitForSecondsRealtime(1.5f / ts);
                long mem = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong() >> 20, gfx = UnityEngine.Profiling.Profiler.GetAllocatedMemoryForGraphicsDriver() >> 20;
                Log($"rotate {r}: {GameMain.startMap}/{GameMain.stageTime}, memory {mem} MB, graphics {gfx} MB");
                yield return Shot($"rot_{r:00}_{GameMain.startMap}_{GameMain.stageTime}");
            }
            var m = G.match;
            if (m == null) { Log("FAIL: no match"); Finish(2); yield break; }
            Inkwave.Ctx.on("splatted", e => Log($"splat: {(e.attacker as Actor)?.name ?? "-"} -> {(e.victim as Actor)?.name} ({e.cause}) t={m.duration - m.time:0.0}"));
            Inkwave.Ctx.on("match:state", e => Log($"state -> {e.state} t={m.duration - m.time:0.0}"));
            // sub weapons: every use / landing / cloud / destroyed device, by kind (local player's own counted apart)
            var subN = new System.Collections.Generic.SortedDictionary<string, int>();
            void count(string k) { subN.TryGetValue(k, out int n); subN[k] = n + 1; }
            foreach (var ev in new[] { "sub:use", "sub:land", "sub:cloud", "sub:arm", "sub:destroyed", "actor:tracked", "actor:poisoned", "sub:cantuse", "zones:control", "zones:zone", "zones:active", "zones:penalty", "zones:overtime" })
                Inkwave.Ctx.on(ev, e => { count(ev + " " + (e.kind ?? "-")); if (e.actor == (object)G.local && ev == "sub:use") count("local " + e.kind); });
            // Boss Battle: every move started, by id; hits on it (local / weak), crablets, phases
            Inkwave.Ctx.on("boss:move", e => { if (e.phase == "tele") count("boss move " + e.id); });
            Inkwave.Ctx.on("boss:hit", e => { count(e.crab ? "boss hit crablet" : e.weak ? "boss hit weak" : "boss hit body"); });
            Inkwave.Ctx.on("boss:crablet", e => count("boss crablet " + e.phase + (e.killed ? " killed" : "")));
            Inkwave.Ctx.on("boss:phase", e => Log($"boss: phase {e.n} t={m.duration - m.time:0.0}"));
            Inkwave.Ctx.on("boss:defeat", e => Log($"boss: DEFEATED by {(e.actor as Actor)?.name ?? "-"} t={m.duration - m.time:0.0}"));
            // a few frames of the local player's own shots in flight (projectile / beam visuals)
            float lastFireShot = -99, firedAt = -1;
            Inkwave.Ctx.on("weapon:fire", e => { if (e.actor == (object)G.local && firedAt < 0 && Time.unscaledTime - lastFireShot > 6) firedAt = Time.unscaledTime; });
            // …and of your own subs at work (0.5 s and 1.4 s after each use, the first four uses)
            var subShots = new System.Collections.Generic.List<(float at, string name)>(); int su = 0;
            Inkwave.Ctx.on("sub:use", e => { if (e.actor == (object)G.local && su < 4) { su++; subShots.Add((Time.unscaledTime + 0.5f / Time.timeScale, $"sub_{su}a_{e.kind}")); subShots.Add((Time.unscaledTime + 1.4f / Time.timeScale, $"sub_{su}b_{e.kind}")); } });
            bool bossShots = m.boss != null; float bossShotAt = -99; int bsn = 0;
            Inkwave.Ctx.on("boss:move", e => { if (bossShots && e.phase == "act" && bsn < 8 && Time.unscaledTime - bossShotAt > 4) { bossShotAt = Time.unscaledTime; bsn++; subShots.Add((Time.unscaledTime + 0.3f / Time.timeScale, $"boss_{bsn}_{e.id}")); } });
            // specials: every start / end by id (the local player's own counted apart), and your own at work (0.3 s and
            // 1.5 s after each start, the first two)
            foreach (var ev in new[] { "special:start", "special:end", "special:shield", "special:sonar", "special:launch", "special:strike", "special:wail" })
                Inkwave.Ctx.on(ev, e => { count(ev + " " + (e.id ?? "-") + (e.reason != null ? " (" + e.reason + ")" : "")); if (e.actor == (object)G.local && ev == "special:start") count("local special " + e.id); });
            int sp = 0;
            void addShot(float at, string name) { int i = subShots.FindIndex(x => x.at > at); if (i < 0) subShots.Add((at, name)); else subShots.Insert(i, (at, name)); }
            int tn = 0;   // your Vortex Strike's vortex, 1 s after it lands
            Inkwave.Ctx.on("special:strike", e => { if (e.actor == (object)G.local && tn < 2) { tn++; addShot(Time.unscaledTime + 1.0f / Time.timeScale, $"special_{tn}c_strike_vortex"); } });
            Inkwave.Ctx.on("special:use", e => { if (e.actor == (object)G.local && sp < 2) { sp++; addShot(Time.unscaledTime + 0.3f / Time.timeScale, $"special_{sp}a_{e.id}"); addShot(Time.unscaledTime + 1.5f / Time.timeScale, $"special_{sp}b_{e.id}"); } });
            // your special gauge filling: the FX burst (sparkles + the thin ring at your feet), 0.12 s and 0.3 s after, the first two
            int rd = 0;
            bool holdReady = HasArg("-smoketest-ready-hold");
            // screen FX moments (Fx/ScreenFx.cs): your splat (ink flood), your respawn (iris reveal), the first two of each
            int spl = 0, rsp = 0, chg = 0, swn = 0; bool chgSeen = false; float swimT = 0, swimShotAt = -99;
            Inkwave.Ctx.on("splatted", e => { if (e.victim == (object)G.local && spl < 2) { spl++; addShot(Time.unscaledTime + 0.35f / Time.timeScale, $"screen_splat_{spl}"); addShot(Time.unscaledTime + 1.6f / Time.timeScale, $"screen_splat_{spl}b"); } });
            Inkwave.Ctx.on("respawn", e => { if (e.actor == (object)G.local && rsp < 2) { rsp++; addShot(Time.unscaledTime + 0.3f / Time.timeScale, $"screen_reveal_{rsp}"); } });
            Inkwave.Ctx.on("special:ready", e => { if (e.actor == (object)G.local && holdReady) BotBrain.holdLocalSpecialUntil = G.time + 1.5f; if (e.actor == (object)G.local && rd < 2) { rd++; addShot(Time.unscaledTime + 0.12f / Time.timeScale, $"ready_{rd}a"); addShot(Time.unscaledTime + 0.3f / Time.timeScale, $"ready_{rd}b"); } });
            int f = 1;
            while (m.state != "playing") yield return null;
            yield return new WaitForSecondsRealtime(2.5f / ts);
            yield return Shot("02_play_start");
            if (perf) { perfRec = new PerfReport(); Log(PerfReport.Context()); }
            float shotEvery = Mathf.Max(8, GameMain.matchSeconds / 4);
            float next = shotEvery; int k = 3;
            bool bench = perf && HasArg("-smoketest-bench"); float playT0 = Time.unscaledTime;
            bool census = HasArg("-smoketest-census");
            string hide = Arg("-smoketest-hide"); float hideT = 0;   // A/B: which part of the frame costs the GPU
            bool mapHold = HasArg("-smoketest-maphold"); int mh = 0;
            while (m.state == "playing")
            {
                float fps = 1 / Mathf.Max(1e-4f, Time.unscaledDeltaTime);
                fpsSum += fps; fpsN++; fpsMin = Mathf.Min(fpsMin, fps);
                if (bench && Time.unscaledTime - playT0 > 15) { bench = false; yield return Bench(); }
                if (census && Time.unscaledTime - playT0 > 12) { census = false; TriCensus(); }
                if (hide != null && Time.unscaledTime >= hideT) { hideT = Time.unscaledTime + 1; Hide(hide); }
                if (perf) { perfRec.Sample(); yield return null; continue; }
                if (m.duration - m.time >= next) { next += shotEvery; yield return Shot($"{k++:00}_play"); }
                if (mapHold && G.local != null && ((mh == 0 && m.duration - m.time > 20 && G.local.alive) || (mh == 1 && !G.local.alive && G.local.respawnTimer > 1.5f)))
                {
                    GameMain.smokeMapHold = true; mh++;
                    yield return new WaitForSecondsRealtime(1.0f / ts);
                    yield return Shot(mh == 1 ? "map_hold" : "map_splatted");
                    GameMain.smokeMapHold = false;
                }
                { var lc = G.local; bool sw = lc != null && lc.alive && lc.anim.form == "swim" && new Vector2(lc.vel.x, lc.vel.z).magnitude > 2.5f; swimT = sw ? swimT + Time.deltaTime : 0; if (swimT > 0.3f && swn < 2 && Time.unscaledTime - swimShotAt > 6) { swn++; swimShotAt = Time.unscaledTime; addShot(Time.unscaledTime, $"swim_{swn}"); } }
                { var wr0 = G.local?.weaponRunner; bool full = wr0 != null && wr0.charging && wr0.charge >= 0.999f; if (full && !chgSeen && chg < 2) { chg++; addShot(Time.unscaledTime + 0.12f / Time.timeScale, $"screen_charge_{chg}"); } chgSeen = full; }
                if (subShots.Count > 0 && Time.unscaledTime >= subShots[0].at) { var ss = subShots[0]; subShots.RemoveAt(0); yield return Shot(ss.name); }
                if (firedAt >= 0 && Time.unscaledTime - firedAt > 0.06f && f <= 4) { firedAt = -1; lastFireShot = Time.unscaledTime; yield return Shot($"fire_{f++}"); }
                yield return null;
            }
            while (m.result == null) yield return null;
            yield return new WaitForSecondsRealtime(1.0f);
            yield return Shot($"{k:00}_results");
            var cov = m.result.coverage;
            Log($"result: alpha {cov.x * 100:0.0}% bravo {cov.y * 100:0.0}% winner {(m.result.winner == 0 ? "alpha" : "bravo")}");
            if (m.zones != null) { var Z = m.zones; Log($"zones: counts {Mathf.CeilToInt(Z.count[0])} / {Mathf.CeilToInt(Z.count[1])} penalty {Z.penalty[0]:0} / {Z.penalty[1]:0} winner {Z.winner} reason {Z.reason} overtime {Z.overtime} penalties {Z.log.Count} zones {Z.zones.Count} cells {string.Join(",", Z.zones.ConvertAll(z => z.cells.Length))}{(Z.placeholder ? " PLACEHOLDER" : "")}"); }
            if (m.boss != null) { foreach (var kv in Inkwave.Boss.BossBrain.STATS) Log($"boss brain: {kv.Key} x{kv.Value}"); Log($"boss brain: walked {Inkwave.Boss.BossBrain.walked:0.0} m, mean target dist {Inkwave.Boss.BossBrain.tdSum / Mathf.Max(1, Inkwave.Boss.BossBrain.tdN):0.0} m"); }
            if (m.boss != null)
            {
                // the boss nav as a picture (kind: floor grey · wall dark · drop blue · pad green; plan cells tinted; home red)
                var nv = m.boss.nav; var tex = new Texture2D(nv.nx, nv.nz, TextureFormat.RGBA32, false);
                for (int i = 0; i < nv.nx * nv.nz; i++)
                {
                    int kd = nv.kind[i]; Color c = kd == 0 ? new Color(0.6f, 0.6f, 0.6f) : kd == 1 ? new Color(0.15f, 0.12f, 0.2f) : kd == 2 ? new Color(0.2f, 0.4f, 0.8f) : new Color(0.3f, 0.8f, 0.3f);
                    if (nv.plan[i] != 0) c = Color.Lerp(c, new Color(1, 0.8f, 0.2f), 0.5f);
                    tex.SetPixel(i % nv.nx, i / nv.nx, c);
                }
                int hc = nv.cell(m.boss.home.x, m.boss.home.z); if (hc >= 0) for (int dy = -2; dy <= 2; dy++) for (int dx = -2; dx <= 2; dx++) tex.SetPixel(hc % nv.nx + dx, hc / nv.nx + dy, Color.red);
                File.WriteAllBytes(Path.Combine(outDir, "boss_nav.png"), tex.EncodeToPNG());
                int okN = 0; for (int k2 = 0; k2 < 36; k2++) if (nv.turnOk(m.boss.home.x, m.boss.home.z, k2 * Mathf.PI / 18)) okN++;
                float hy = m.boss.yaw; var hb = m.boss.pos;
                Log($"boss nav: floorY {nv.floorY:0.00} home Dw {nv.wallClear(m.boss.home.x, m.boss.home.z):0.0} Dv {nv.floorClear(m.boss.home.x, m.boss.home.z):0.0} turnOk {okN}/36 at home; now pos {hb.x:0.0},{hb.z:0.0} yaw {hy:0.00} claw Dw {nv.wallClear(hb.x + Mathf.Sin(hy) * 2.3f, hb.z + Mathf.Cos(hy) * 2.3f):0.0} rear Dw {nv.wallClear(hb.x - Mathf.Sin(hy) * 1.8f, hb.z - Mathf.Cos(hy) * 1.8f):0.0} Dv {nv.floorClear(hb.x, hb.z):0.0}");
            }
            if (m.boss != null) { var b = m.boss; Log($"boss: {(b.dead ? "defeated" : "survived")} hp {b.hp:0}/{b.maxHp:0} phase {b.phase} time {m.result.boss?.time:0.0} nav {b.nav.nx}x{b.nav.nz} plan {b.nav.planIds.Count} home {b.home.x:0.0},{b.home.z:0.0}"); }
            foreach (var a in m.actors) Log($"  {a.name,-10} team {a.team} {a.weaponId,-8} {a.subId,-9} {a.specialId,-12} turf {a.stats.turf,6:0} splats {a.stats.splats} deaths {a.stats.deaths} specials {a.stats.specials}{(m.boss != null ? $" bossDmg {a.stats.bossDmg:0} weak {a.stats.weakHits}" : "")}");
            { var B = Brolly.STATS; if (B.blasts > 0) Log($"brolly: blasts {B.blasts} opens {B.opens} blocked {B.blocked} ({B.blockedDmg:0} dmg) launches {B.launches} breaks {B.breaks} guarded {B.guarded}"); }
            foreach (var kv in subN) Log($"{(kv.Key.StartsWith("special") || kv.Key.StartsWith("local special") ? "specials" : "subs")}: {kv.Key} x{kv.Value}");
            { if (BotBrain.THREAT_STATS.noticed > 0) Log($"threats: noticed {BotBrain.THREAT_STATS.noticed} shoot {BotBrain.THREAT_STATS.shoot} evade {BotBrain.THREAT_STATS.evade} swim {BotBrain.THREAT_STATS.swim} sidestep {BotBrain.THREAT_STATS.sidestep} gone {BotBrain.THREAT_STATS.gone}"); }
            if (SubSystem.beaconLandings > 0) Log($"subs: beacon landings x{SubSystem.beaconLandings}");
            if (G.fx is FxSystem fxs) Log("fx: " + fxs.stats());
            if (FxHooks.instance != null) Log("fx hooks: " + FxHooks.instance.stats());
            if (ScreenFx.instance != null) Log("screenfx: " + ScreenFx.instance.stats());
            Log($"fps: avg {fpsSum / Mathf.Max(1, fpsN):0.0} min {fpsMin:0.0}  errors {errors}");
            if (perfRec != null) { var rep = perfRec.Report(); Log(rep); File.WriteAllText(Path.Combine(outDir, "perf.txt"), rep); perfRec.Dispose(); }
            bool ok = errors == 0 && cov.x > 0 && cov.y > 0;
            Log(ok ? "PASS" : "FAIL");
            Finish(ok ? 0 : 1);
        }

        // -smoketest-census: the triangles of every renderer drawn this frame (any camera), by object group — where the
        // vertex work goes (the phone is vertex-bound at its render scale)
        // -smoketest-hide props,env,kids,level,boss,ui,fx: switch those renderers off (re-applied every second)
        void Hide(string what)
        {
            var set = new System.Collections.Generic.HashSet<string>(what.Split(','));
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                var sh = r.sharedMaterial != null ? r.sharedMaterial.shader.name : "";
                bool off = (set.Contains("props") && sh == "Inkwave/Prop") || (set.Contains("env") && sh.StartsWith("Inkwave/Env")) || (set.Contains("kids") && sh.StartsWith("Inkwave/Kid"))
                    || (set.Contains("level") && sh == "Inkwave/Level") || (set.Contains("boss") && sh.StartsWith("Inkwave/Boss")) || (set.Contains("fx") && sh.StartsWith("Inkwave/Fx"));
                if (off && r.enabled) r.enabled = false;
            }
            if (set.Contains("ui") && G.hud != null) foreach (var c in G.hud.GetComponentsInChildren<Canvas>(true)) c.enabled = false;
        }

        void TriCensus()
        {
            var by = new System.Collections.Generic.Dictionary<string, (long tris, int n)>();
            long total = 0;
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsSortMode.None))
            {
                if (!r.enabled || !r.gameObject.activeInHierarchy || !r.isVisible) continue;
                Mesh m = r is SkinnedMeshRenderer s ? s.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (m == null) continue;
                long t = 0; for (int i = 0; i < m.subMeshCount; i++) t += m.GetIndexCount(i) / 3;
                var tr = r.transform; string key = tr.name;
                while (tr.parent != null && tr.parent.parent != null) { tr = tr.parent; key = tr.name + "/" + key.Split('/')[0]; }
                key = key.Split('/')[0] + (r is SkinnedMeshRenderer ? " (skinned)" : "");
                if (key.StartsWith("stage:")) key = "stage " + System.Text.RegularExpressions.Regex.Replace(r.name, @"_\d+$", "") + " [" + (r.sharedMaterial != null ? r.sharedMaterial.shader.name : "-") + "]";
                by.TryGetValue(key, out var v); by[key] = (v.tris + t, v.n + 1); total += t;
            }
            var list = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, (long tris, int n)>>(by);
            list.Sort((a, b) => b.Value.tris.CompareTo(a.Value.tris));
            Log($"census: {total:#,0} triangles in visible renderers (shadow casters included)");
            for (int i = 0; i < Mathf.Min(18, list.Count); i++) Log($"census:   {list[i].Value.tris,10:#,0}  x{list[i].Value.n,-4} {list[i].Key}");
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            var path = Path.Combine(outDir, name + ".png");
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Log("shot " + path);
        }

        void Log(string s)
        {
            log.AppendLine(s);
            Debug.Log("[Smoke] " + s);
        }

        void Finish(int code)
        {
            if (trace != null)
            {
                trace.EndTrace();
                var p = Path.Combine(outDir, $"pso_{GameMain.startMap}_{GameMain.stageTime}.graphicsstate");
                bool ok = trace.SaveToFile(p);
                Log($"trace: {trace.totalGraphicsStateCount} graphics states, {trace.variantCount} variants → {p} ({(ok ? "saved" : "SAVE FAILED")})");
                trace = null;
            }
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), log.ToString());
            Application.Quit(code);
        }

        // -smoketest-bench: the match paused (a still frame, real stage + kids + ink), the GPU frame time with each part off in
        // turn, a baseline between every two so drift (heat) cancels: delta = mean(base before, base after) - off
        IEnumerator Bench()
        {
            var m = G.match; bool wasPaused = m.paused; m.paused = true;
            var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
            var sb = new StringBuilder();
            sb.AppendLine(PerfReport.Context());
            // renderers by shader (enabled, in the scene), with their triangle counts
            var groups = new System.Collections.Generic.Dictionary<string, System.Collections.Generic.List<Renderer>>();
            var tris = new System.Collections.Generic.Dictionary<string, long>();
            foreach (var r in FindObjectsByType<Renderer>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (!r.enabled || r.sharedMaterial == null) continue;
                string key = r.sharedMaterial.shader != null ? r.sharedMaterial.shader.name : "?";
                if (!groups.TryGetValue(key, out var l)) { groups[key] = l = new System.Collections.Generic.List<Renderer>(); tris[key] = 0; }
                l.Add(r);
                Mesh mesh = r is SkinnedMeshRenderer sk ? sk.sharedMesh : r.GetComponent<MeshFilter>()?.sharedMesh;
                if (mesh != null) for (int s = 0; s < mesh.subMeshCount; s++) tris[key] += (long)mesh.GetIndexCount(s) / 3;
            }
            foreach (var kv in groups) sb.AppendLine($"bench group {kv.Key,-36} renderers {kv.Value.Count,5}  tris {tris[kv.Key],9}");
            var tests = new System.Collections.Generic.List<(string name, System.Action off, System.Action on)>();
            foreach (var kv in groups)
            {
                var l = kv.Value;
                tests.Add(("shader " + kv.Key, () => { foreach (var r in l) if (r) r.enabled = false; }, () => { foreach (var r in l) if (r) r.enabled = true; }));
            }
            {
                var all = new System.Collections.Generic.List<Renderer>(); var dress = new System.Collections.Generic.List<Renderer>();
                foreach (var kv in groups) { all.AddRange(kv.Value); if (kv.Key == "Inkwave/Prop" || kv.Key == "Inkwave/Env/Scenery" || kv.Key == "Inkwave/Env/Sea") dress.AddRange(kv.Value); }
                tests.Add(("ALL stage dressing (prop+scenery+sea)", () => { foreach (var r in dress) if (r) r.enabled = false; }, () => { foreach (var r in dress) if (r) r.enabled = true; }));
                tests.Add(("ALL renderers", () => { foreach (var r in all) if (r) r.enabled = false; }, () => { foreach (var r in all) if (r) r.enabled = true; }));
                int tfr = Application.targetFrameRate;
                tests.Add(("target 30 fps", () => Application.targetFrameRate = 30, () => Application.targetFrameRate = tfr));
            }
            var lv = GameMain.instance.levelView;
            if (lv != null && lv.mat.IsKeywordEnabled("USE_TEXLIB")) tests.Add(("texlib keyword", () => lv.mat.DisableKeyword("USE_TEXLIB"), () => lv.mat.EnableKeyword("USE_TEXLIB")));
            tests.Add(("grade pass", () => Inkwave.World.StageGrade.skip = true, () => Inkwave.World.StageGrade.skip = false));
            {
                var canvases = FindObjectsByType<Canvas>(FindObjectsInactive.Exclude, FindObjectsSortMode.None);
                tests.Add(($"ui canvases ({canvases.Length})", () => { foreach (var c in canvases) if (c) c.enabled = false; }, () => { foreach (var c in canvases) if (c) c.enabled = true; }));
                var cam = GameMain.instance.cam; var sky = RenderSettings.skybox; var clear = cam.clearFlags;
                if (sky != null) tests.Add(("sky (skybox → solid clear)", () => { RenderSettings.skybox = null; cam.clearFlags = CameraClearFlags.SolidColor; }, () => { RenderSettings.skybox = sky; cam.clearFlags = clear; }));
            }
            if (Inkwave.World.StageDecor.instance != null) tests.Add(("stage decor (cloth)", () => Inkwave.World.StageDecor.instance.enabled = false, () => Inkwave.World.StageDecor.instance.enabled = true));
            if (urp != null)
            {
                int msaa = urp.msaaSampleCount; float rs = urp.renderScale; bool hdr = urp.supportsHDR;
                if (msaa > 1) tests.Add(("msaa off", () => urp.msaaSampleCount = 1, () => urp.msaaSampleCount = msaa));
                tests.Add(("render scale x0.7", () => urp.renderScale = rs * 0.7f, () => urp.renderScale = rs));
                tests.Add(("render scale x1.3", () => urp.renderScale = Mathf.Min(1, rs * 1.3f), () => urp.renderScale = rs));
                if (hdr) tests.Add(("hdr off", () => urp.supportsHDR = false, () => urp.supportsHDR = hdr));
            }
            var ft = new FrameTiming[1];
            System.Collections.Generic.List<float> acc = new System.Collections.Generic.List<float>(), accC = new System.Collections.Generic.List<float>(), accF = new System.Collections.Generic.List<float>();
            IEnumerator measure(float settle, float secs)
            {
                float t0 = Time.unscaledTime;
                while (Time.unscaledTime - t0 < settle) { FrameTimingManager.CaptureFrameTimings(); yield return null; }
                acc.Clear(); accC.Clear(); accF.Clear(); t0 = Time.unscaledTime;
                while (Time.unscaledTime - t0 < secs)
                {
                    FrameTimingManager.CaptureFrameTimings();
                    if (FrameTimingManager.GetLatestTimings(1, ft) > 0 && ft[0].gpuFrameTime > 0) { acc.Add((float)ft[0].gpuFrameTime); accC.Add((float)ft[0].cpuMainThreadFrameTime); }
                    accF.Add(Time.unscaledDeltaTime * 1000f);
                    yield return null;
                }
            }
            float median(System.Collections.Generic.List<float> l) { if (l.Count == 0) return 0; var c = new System.Collections.Generic.List<float>(l); c.Sort(); return c[c.Count / 2]; }
            yield return measure(1.0f, 2.0f);
            float baseG = median(acc), baseC = median(accC), base0 = baseG;
            sb.AppendLine($"bench base gpu {baseG:0.00} ms  cpu {baseC:0.00} ms");
            foreach (var (name, off, on) in tests)
            {
                off();
                yield return measure(0.6f, 1.6f);
                float g = median(acc), c = median(accC), fr = 0; foreach (var x in accF) fr += x; fr /= Mathf.Max(1, accF.Count);
                on();
                yield return measure(0.6f, 1.6f);
                float b2 = median(acc);
                float b = (baseG + b2) * 0.5f;
                sb.AppendLine($"bench {name,-44} gpu {g,6:0.00} ms  (base {b,6:0.00}, saves {b - g,6:0.00} ms = {(b - g) / Mathf.Max(0.01f, b) * 100,5:0.0}%)  cpu {c:0.00}  frame {fr:0.0} ms");
                baseG = b2;
            }
            sb.AppendLine($"bench base drift {base0:0.00} -> {baseG:0.00} ms");
            var txt = sb.ToString().TrimEnd();
            Log(txt);
            File.WriteAllText(Path.Combine(outDir, "bench.txt"), txt);
            m.paused = wasPaused;
        }

        // -smoketest-perf: per-frame samples of the game's markers, the engine's main phases, render counters and memory
        sealed class PerfReport : System.IDisposable
        {
            static readonly string[] Engine =
            {
                "PlayerLoop", "Update.ScriptRunBehaviourUpdate", "PreLateUpdate.ScriptRunBehaviourLateUpdate", "PostLateUpdate.FinishFrameRendering",
                "MeshSkinning.Update", "PostLateUpdate.UpdateAllSkinnedMeshes", "Gfx.WaitForPresentOnGfxThread", "Gfx.WaitForRenderThread", "Gfx.PresentFrame",
                "RenderPipelineManager.DoRenderLoop_Internal()", "Inl_UniversalRenderPipeline.RenderSingleCameraInternal", "CullScriptable", "MainLightShadow",
                "DrawOpaqueObjects", "DrawTransparentObjects", "UpdateRendererBoundingVolumes", "GC.Collect", "BehaviourUpdate",
                "UGUI.Rendering.UpdateBatches", "Canvas.SendWillRenderCanvases", "Canvas.BuildBatch", "Physics.Simulate", "Audio.Update",
                "RenderLoop.ScheduleDraw", "Shadows.RenderShadowmap", "RenderGraph.Execute", "RecordAndExecuteRenderGraph", "SRPBatcher.Flush",
                "Shader.CreateGPUProgram", "CreateGPUProgram", "Shader.Parse", "Loading.ReadObject", "Resources.Load", "Loading.AwakeFromLoad",
                "Mesh.UploadMeshData", "Texture.AwakeFromLoad", "GC.Alloc", "Instantiate", "Shader.WarmUp", "Gfx.CreatePipeline",
            };
            readonly System.Collections.Generic.HashSet<string> loopNames = new System.Collections.Generic.HashSet<string>();
            static readonly string[] Counters =
            {
                "SetPass Calls Count", "Draw Calls Count", "Batches Count", "Triangles Count", "Vertices Count", "Shadow Casters Count",
                "GC Allocated In Frame", "GC Allocation In Frame Count", "GC Used Memory", "Gfx Used Memory", "Texture Memory", "Mesh Memory",
                "Total Used Memory", "System Used Memory",
            };
            readonly System.Collections.Generic.List<(string name, Unity.Profiling.ProfilerRecorder rec, Unity.Profiling.ProfilerMarkerDataUnit unit)> recs =
                new System.Collections.Generic.List<(string, Unity.Profiling.ProfilerRecorder, Unity.Profiling.ProfilerMarkerDataUnit)>();
            double[] sum; long[] max;
            readonly System.Collections.Generic.List<float> frameMs = new System.Collections.Generic.List<float>(8192);
            readonly FrameTiming[] ft = new FrameTiming[1];
            double ftMain, ftRender, ftGpu, ftWait; int ftN, n, at30;
            readonly System.Collections.Generic.List<string> missing = new System.Collections.Generic.List<string>();
            readonly System.Collections.Generic.List<string> hitches = new System.Collections.Generic.List<string>();

            public PerfReport()
            {
                var all = new System.Collections.Generic.List<Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>();
                Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetAvailable(all);
                var byName = new System.Collections.Generic.Dictionary<string, Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle>();
                foreach (var h in all) { var d = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(h); if (!byName.ContainsKey(d.Name)) byName[d.Name] = h; }
                void add(string name)
                {
                    if (!byName.TryGetValue(name, out var h)) { missing.Add(name); return; }
                    var d = Unity.Profiling.LowLevel.Unsafe.ProfilerRecorderHandle.GetDescription(h);
                    recs.Add((name, new Unity.Profiling.ProfilerRecorder(h, 1, Unity.Profiling.ProfilerRecorderOptions.Default | Unity.Profiling.ProfilerRecorderOptions.StartImmediately), d.UnitType));
                }
                foreach (var m in Perf.Names) add(m);
                foreach (var m in Engine) add(m);
                // every engine player-loop phase ("PostLateUpdate.UpdateAudio" …): the report lists the costliest
                var loop = UnityEngine.LowLevel.PlayerLoop.GetCurrentPlayerLoop();
                if (loop.subSystemList != null)
                    foreach (var top in loop.subSystemList)
                        if (top.subSystemList != null)
                            foreach (var sub in top.subSystemList)
                            {
                                if (sub.type == null || top.type == null) continue;
                                string nm = top.type.Name + "." + sub.type.Name;
                                if (System.Array.IndexOf(Engine, nm) >= 0 || !loopNames.Add(nm)) continue;
                                if (byName.ContainsKey(nm)) add(nm);
                            }
                foreach (var c in Counters) add(c);
                sum = new double[recs.Count]; max = new long[recs.Count];
            }

            public static string Context()
            {
                var urp = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
                float rs = urp != null ? urp.renderScale : 1;
                return $"perf context: {SystemInfo.deviceModel} | {SystemInfo.graphicsDeviceName} {SystemInfo.graphicsDeviceType} | cpu {SystemInfo.processorType} x{SystemInfo.processorCount} | " +
                       $"screen {Screen.width}x{Screen.height} renderScale {rs:0.###} → {Mathf.RoundToInt(Screen.width * rs)}x{Mathf.RoundToInt(Screen.height * rs)} msaa {(urp != null ? urp.msaaSampleCount : 0)} | " +
                       $"quality {G.quality?.id} shadows {G.settings?.shadows} | target {Application.targetFrameRate} fps, display {Screen.currentResolution.refreshRateRatio.value:0} Hz | " +
                       $"map {GameMain.startMap}/{GameMain.stageTime}";
            }

            public void Sample()
            {
                n++;
                frameMs.Add(Time.unscaledDeltaTime * 1000f);
                if (Application.targetFrameRate <= 30) at30++;
                for (int i = 0; i < recs.Count; i++) { long v = recs[i].rec.LastValue; sum[i] += v; if (v > max[i]) max[i] = v; }
                // a hitch (> 50 ms): what took the time in that frame (the costliest timed markers, outside the whole-loop ones)
                float ms = Time.unscaledDeltaTime * 1000f;
                if (ms > 50 && hitches.Count < 60)
                {
                    var top = new System.Collections.Generic.List<(long v, string n)>();
                    for (int i = 0; i < recs.Count; i++)
                    {
                        var (nm, r, unit) = recs[i];
                        if (unit != Unity.Profiling.ProfilerMarkerDataUnit.TimeNanoseconds || nm == "PlayerLoop" || nm == "BehaviourUpdate" || nm == "Update.ScriptRunBehaviourUpdate") continue;
                        if (r.LastValue > 3_000_000) top.Add((r.LastValue, nm));
                    }
                    top.Sort((a, b) => b.v.CompareTo(a.v));
                    var line = new StringBuilder($"hitch frame {n} t={Time.unscaledTime:0.0}s {ms:0} ms:");
                    for (int j = 0; j < top.Count && j < 6; j++) line.Append($" {top[j].n} {top[j].v / 1e6:0.0}");
                    hitches.Add(line.ToString());
                }
                FrameTimingManager.CaptureFrameTimings();
                if (FrameTimingManager.GetLatestTimings(1, ft) > 0 && ft[0].cpuFrameTime > 0)
                {
                    ftN++; ftMain += ft[0].cpuMainThreadFrameTime; ftRender += ft[0].cpuRenderThreadFrameTime; ftGpu += ft[0].gpuFrameTime; ftWait += ft[0].cpuMainThreadPresentWaitTime;
                }
            }

            public string Report()
            {
                var sb = new StringBuilder();
                var sorted = new System.Collections.Generic.List<float>(frameMs); sorted.Sort();
                float pct(float p) => sorted.Count == 0 ? 0 : sorted[Mathf.Clamp(Mathf.RoundToInt(p * (sorted.Count - 1)), 0, sorted.Count - 1)];
                double avg = 0; foreach (var f in frameMs) avg += f; avg /= Mathf.Max(1, frameMs.Count);
                int h33 = 0, h50 = 0, h100 = 0; foreach (var f in frameMs) { if (f > 33.4f) h33++; if (f > 50) h50++; if (f > 100) h100++; }
                sb.AppendLine($"perf frames {n}: frame ms avg {avg:0.00} ({1000 / Mathf.Max(0.01f, (float)avg):0.0} fps)  p50 {pct(0.5f):0.00}  p95 {pct(0.95f):0.00}  p99 {pct(0.99f):0.00}  max {pct(1):0.0}  hitches >33ms {h33} >50ms {h50} >100ms {h100}");
                sb.AppendLine($"perf pacing: {100f * at30 / Mathf.Max(1, n):0}% of frames with a 30 fps cap; thermal status {Thermal.status()}, headroom {Thermal.headroom(10):0.00} at the end; low-end profile {DeviceClass.lowEnd}");
                if (ftN > 0) sb.AppendLine($"perf timing ({ftN} frames): cpu main {ftMain / ftN:0.00} ms  render thread {ftRender / ftN:0.00} ms  gpu {ftGpu / ftN:0.00} ms  present wait {ftWait / ftN:0.00} ms");
                else sb.AppendLine("perf timing: FrameTimingManager has no data (Frame Timing Stats off or unsupported)");
                var loopTop = new System.Collections.Generic.List<(double avg, int i)>();
                for (int i = 0; i < recs.Count; i++) if (loopNames.Contains(recs[i].name)) loopTop.Add((sum[i] / Mathf.Max(1, n), i));
                loopTop.Sort((a, b) => b.avg.CompareTo(a.avg));
                for (int j = 0; j < loopTop.Count && j < 24; j++) { int i = loopTop[j].i; sb.AppendLine($"perf  loop {recs[i].name,-47} avg {loopTop[j].avg / 1e6:0.000} ms  max {max[i] / 1e6:0.00} ms"); }
                for (int i = 0; i < recs.Count; i++)
                {
                    var (name, _, unit) = recs[i];
                    if (loopNames.Contains(name)) continue;
                    double a = sum[i] / Mathf.Max(1, n);
                    if (unit == Unity.Profiling.ProfilerMarkerDataUnit.TimeNanoseconds) sb.AppendLine($"perf  {name,-52} avg {a / 1e6:0.000} ms  max {max[i] / 1e6:0.00} ms");
                    else if (unit == Unity.Profiling.ProfilerMarkerDataUnit.Bytes) sb.AppendLine($"perf  {name,-52} avg {a / 1024:0.0} KB  max {max[i] / 1048576.0:0.0} MB");
                    else sb.AppendLine($"perf  {name,-52} avg {a:0.0}  max {max[i]}");
                }
                if (missing.Count > 0) sb.AppendLine("perf  (not available: " + string.Join(", ", missing) + ")");
                foreach (var h in hitches) sb.AppendLine("perf  " + h);
                return sb.ToString().TrimEnd();
            }

            public void Dispose() { foreach (var r in recs) r.rec.Dispose(); recs.Clear(); }
        }

        static bool HasArg(string n) { foreach (var a in System.Environment.GetCommandLineArgs()) if (a == n) return true; return false; }
        static string Arg(string n)
        {
            var args = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++) if (args[i] == n) return args[i + 1];
            return null;
        }
    }
}
#endif
