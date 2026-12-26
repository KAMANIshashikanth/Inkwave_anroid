// Menu walk (Task 14 step 4): boots into the menus as a player would, visits every screen (each settings tab too),
// screenshots each, then plays a short Turf War through the pause menu and the results back to the main menu. Exits 0
// with no errors logged. Also the settings persistence check (step 5): the walk saves a marker value; a second run
// with -menuwalk-expect-sens <v> fails unless the relaunched game loaded it.
//   ColorSplash.exe -menuwalk -menuwalk-out DIR [-menuwalk-match 12] [-menuwalk-expect-sens 1.35]
// Development builds / editor only.
#if DEVELOPMENT_BUILD || UNITY_EDITOR
using System.Collections;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Inkwave.Dev
{
    public class MenuWalk : MonoBehaviour
    {
        const float MARKER = 1.35f;
        string outDir;
        int errors, shots;
        readonly StringBuilder log = new StringBuilder();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Arm()
        {
            if (!HasArg("-menuwalk")) return;
            Application.runInBackground = true;
            GameMain.menuWalk = true;
            var go = new GameObject("MenuWalk");
            DontDestroyOnLoad(go);
            go.AddComponent<MenuWalk>();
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
            outDir = Arg("-menuwalk-out") ?? Path.Combine(Application.persistentDataPath, "menuwalk");
            Directory.CreateDirectory(outDir);
            Log($"menuwalk: screen {Screen.width}x{Screen.height}");
            // step 5: a relaunch must have loaded what the previous run saved
            if (Arg("-menuwalk-expect-sens") is string exp)
            {
                float want = float.Parse(exp, CultureInfo.InvariantCulture);
                bool ok = Mathf.Abs(G.settings.touchSensitivity - want) < 1e-3f;
                Log($"settings persist: touchSensitivity {G.settings.touchSensitivity:0.00} (expected {want:0.00}) {(ok ? "ok" : "MISMATCH")}");
                if (!ok) errors++;
            }
            float t0 = Time.realtimeSinceStartup;
            while (MenuSystem.instance == null || MenuSystem.instance.current != "title")
            {
                if (Time.realtimeSinceStartup - t0 > 120) { Log("FAIL: the title never showed"); Finish(2); yield break; }
                yield return null;
            }
            Log($"boot → title in {Time.realtimeSinceStartup - t0:0.0} s");
            var M = MenuSystem.instance;
            yield return new WaitForSecondsRealtime(1.0f);
            yield return Shot("title");
            foreach (var s in new[] { "main", "mode", "setup", "loadout", "locker" })
            {
                if (s == "setup") SetupScreen.mode = "turf";
                M.show(s);
                // (the showcase kid emerges from the pedestal: give it time to land)
                yield return new WaitForSecondsRealtime(s == "loadout" || s == "locker" ? 2.0f : 0.6f);
                yield return Shot(s);
            }
            SetupScreen.mode = "practice"; M.show("setup");
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Shot("setup_practice");
            SetupScreen.mode = "boss"; M.show("setup");
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Shot("setup_boss");
            M.show("settings");
            var st = M.screen("settings") as SettingsScreen;
            for (int i = 0; i < 4; i++)
            {
                st.selectTab(i);
                yield return new WaitForSecondsRealtime(0.5f);
                yield return Shot($"settings_{i}");
            }
            foreach (var s in new[] { "howto", "credits" })
            {
                M.show(s);
                yield return new WaitForSecondsRealtime(0.6f);
                yield return Shot(s);
            }
            // the persistence marker (checked by a relaunch with -menuwalk-expect-sens)
            G.settings.touchSensitivity = MARKER; G.settings.save();
            Log($"settings saved: touchSensitivity {MARKER:0.00}");
            M.show("main");
            yield return new WaitForSecondsRealtime(0.4f);

            // a short match: loading → intro → play → pause → resume → results → main
            float len = float.TryParse(Arg("-menuwalk-match"), NumberStyles.Float, CultureInfo.InvariantCulture, out var l) ? l : 12;
            // on ANOTHER stage and time than the backdrop: the stage select's teardown + rebuild path
            int mi = System.Array.FindIndex(Config.MAPS, x => x.id == G.profile.lastMap);
            string map = Config.MAPS[(mi + 1) % Config.MAPS.Length].id, time = G.profile.lastTime == "day" ? "dusk" : "day";
            Log($"match: {map} / {time} (backdrop {G.profile.lastMap} / {G.profile.lastTime})");
            GameMain.instance.startMatch(new MatchSetup { mode = "turf", map = map, time = time, difficulty = "normal", duration = len });
            yield return null; yield return null;
            yield return Shot("loading");
            t0 = Time.realtimeSinceStartup;
            while (G.match == null || G.match.attract || G.match.state != "playing")
            {
                if (Time.realtimeSinceStartup - t0 > 90) { Log("FAIL: the match never started"); Finish(3); yield break; }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(1.5f);
            yield return Shot("match");
            GameMain.instance.pauseMatch();
            yield return new WaitForSecondsRealtime(0.6f);
            yield return Shot("pause");
            if (!G.match.paused || M.current != "pause") { Log("FAIL: pause did not open"); errors++; }
            GameMain.instance.resumeMatch();
            t0 = Time.realtimeSinceStartup;
            while (M.current != "results")
            {
                if (Time.realtimeSinceStartup - t0 > len + 40) { Log("FAIL: no results screen"); Finish(4); yield break; }
                yield return null;
            }
            yield return new WaitForSecondsRealtime(3.4f);   // (the medals stamp in from 1.0 s, 0.5 s apart)
            yield return Shot("results");
            var r = ResultsScreen.data;
            if (r != null) Log($"result: {(r.won ? "win" : "loss")} {r.coverage.x * 100:0.0}% / {r.coverage.y * 100:0.0}%, xp +{r.xp?.gained ?? 0}, level {G.profile.level}");
            GameMain.instance.toMenu("main");
            yield return new WaitForSecondsRealtime(0.8f);
            yield return Shot("back_to_main");
            var am = (G.audio as AudioSystem);
            if (am != null) Log($"audio: {am.played} played, {am.dropped} merged, {am.stolen} stolen, music {G.music?.track ?? "-"}");
            Log($"screens: {shots} shots, errors {errors}");
            bool pass = errors == 0;
            Log(pass ? "PASS" : "FAIL");
            Finish(pass ? 0 : 1);
        }

        IEnumerator Shot(string name)
        {
            yield return new WaitForEndOfFrame();
            shots++;
            var path = Path.Combine(outDir, $"{shots:00}_{name}.png");
            var tex = ScreenCapture.CaptureScreenshotAsTexture();
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Destroy(tex);
            Log("shot " + path);
        }

        void Log(string s) { log.AppendLine(s); Debug.Log("[MenuWalk] " + s); }

        void Finish(int code)
        {
            File.WriteAllText(Path.Combine(outDir, "summary.txt"), log.ToString());
            Application.Quit(code);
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
