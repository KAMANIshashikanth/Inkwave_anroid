using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Inkwave.EditorTools
{
    /// <summary>
    /// Opens the game scene in the editor and enters Play mode on a chosen stage / time — a way to watch the game where
    /// locally built players cannot run (Windows Smart App Control blocks unsigned executables; the signed editor is allowed).
    /// Menu: Inkwave ▸ Play ▸ &lt;stage&gt; (Day | Dusk). Command line (no -batchmode, the editor window opens):
    ///   Unity -projectPath . -executeMethod Inkwave.EditorTools.PlayLaunch.Play [-playMap kelpline] [-playTime dusk]
    /// The pick rides to GameMain through EditorPrefs (GameMain.applyEditorPlayPick, editor only).
    /// </summary>
    public static class PlayLaunch
    {
        public const string MapKey = "inkwave.play.map", TimeKey = "inkwave.play.time";

        public static void Play() => play(Arg("-playMap") ?? EditorPrefs.GetString(MapKey, "tidewater"), Arg("-playTime") ?? EditorPrefs.GetString(TimeKey, "day"));

        [MenuItem("Inkwave/Play/Tidewater (Day)")] static void TidewaterDay() => play("tidewater", "day");
        [MenuItem("Inkwave/Play/Tidewater (Dusk)")] static void TidewaterDusk() => play("tidewater", "dusk");
        [MenuItem("Inkwave/Play/Kelpline (Day)")] static void KelplineDay() => play("kelpline", "day");
        [MenuItem("Inkwave/Play/Kelpline (Dusk)")] static void KelplineDusk() => play("kelpline", "dusk");

        static void play(string map, string time)
        {
            if (EditorApplication.isPlaying) { EditorApplication.isPlaying = false; }
            EditorPrefs.SetString(MapKey, map);
            EditorPrefs.SetString(TimeKey, time);
            SessionState.SetBool("inkwave.play.direct", true);   // GameMain skips the menus for this Play session only
            EditorSceneManager.OpenScene(GameBuilds.ScenePath, OpenSceneMode.Single);
            // the Game view, maximised, so the match fills the editor window
            var gv = System.Type.GetType("UnityEditor.GameView,UnityEditor");
            if (gv != null) { var w = EditorWindow.GetWindow(gv); w.Focus(); w.maximized = true; }
            Debug.Log($"[Inkwave] PlayLaunch: entering Play mode on {map} ({time})");
            EditorApplication.delayCall += () => EditorApplication.isPlaying = true;
        }

        static string Arg(string name)
        {
            var a = System.Environment.GetCommandLineArgs();
            for (int i = 0; i < a.Length - 1; i++) if (a[i] == name) return a[i + 1];
            return null;
        }
    }
}
