using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Inkwave.EditorTools
{
    /// <summary>
    /// The game scene + player builds, from the menu or batch mode, e.g.
    /// Unity -batchmode -quit -projectPath . -executeMethod Inkwave.EditorTools.GameBuilds.BuildWindowsDevelopment
    /// </summary>
    public static class GameBuilds
    {
        public const string ScenePath = "Assets/_Game/Scenes/Main.unity";
        const string ResDir = "Assets/_Game/Resources/ShaderRefs";

        // Shaders the game only reaches through Shader.Find must ride along in the build: one material per shader in a
        // Resources folder does that (instancing on, so the instanced variants are kept too).
        static readonly string[] Shaders = { "Inkwave/Level", "Hidden/Inkwave/PaintSplat", "Inkwave/Debug/VertexColorLit", "Universal Render Pipeline/Unlit", "Inkwave/Kid/Body", "Inkwave/Kid/Glass", "Inkwave/Fx/InkBlob", "Inkwave/Fx/Droplet", "Inkwave/Fx/Puff", "Inkwave/Fx/Glow", "Inkwave/Fx/Ring", "Inkwave/Fx/Shell", "Inkwave/Fx/FxBeam", "Inkwave/Fx/Mote", "Hidden/Inkwave/ScreenFx", "Inkwave/Fx/Ribbon", "Inkwave/Fx/Additive", "Inkwave/Fx/BladeFx", "Inkwave/Fx/BladeAura", "Inkwave/Fx/Tint", "Inkwave/Fx/Curtain", "Inkwave/Fx/Trail", "Inkwave/Fx/SpinBlur", "Inkwave/Fx/SenseRing", "Inkwave/Fx/LockRing", "Inkwave/Fx/Bubble", "Inkwave/Fx/Swirl", "Inkwave/Fx/Beam", "Inkwave/Fx/Aura", "Inkwave/Prop", "Inkwave/Env/Sky", "Hidden/Inkwave/Grade", "Hidden/Inkwave/Bloom", "Inkwave/Env/Sea", "Inkwave/Env/Waterline", "Inkwave/Env/Scenery", "Inkwave/Env/LighthouseBeam", "Inkwave/Env/Cloth", "Inkwave/Env/SpawnPad", "Inkwave/Env/SpawnBarrier", "Inkwave/UI/HudLiquid", "Inkwave/UI/MinimapInk", "Universal Render Pipeline/Lit", "Hidden/Inkwave/PaintFlood", "Inkwave/Fx/ZoneMarks", "Inkwave/Boss/Body", "Inkwave/Boss/Hazard" };

        [MenuItem("Inkwave/Build Main Scene")]
        public static void BuildScene()
        {
            ProjectSetup.Apply();
            Directory.CreateDirectory(ResDir);
            foreach (var s in Shaders)
            {
                var path = $"{ResDir}/{s.Replace('/', '_').Replace(' ', '_')}.mat";
                if (AssetDatabase.LoadAssetAtPath<Material>(path) == null) AssetDatabase.CreateAsset(new Material(Shader.Find(s)) { enableInstancing = true }, path);
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cam = new GameObject("Main Camera") { tag = "MainCamera" }.AddComponent<Camera>();
            cam.gameObject.AddComponent<UnityEngine.Rendering.Universal.UniversalAdditionalCameraData>();
            cam.gameObject.AddComponent<AudioListener>();
            var sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            var gm = new GameObject("Game").AddComponent<GameMain>();
            gm.cam = cam; gm.sun = sun;
            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) };
            AssetDatabase.SaveAssets();
            Debug.Log("[Inkwave] Main scene built at " + ScenePath);
        }

        [MenuItem("Inkwave/Build Windows (development)")]
        public static void BuildWindowsDevelopment()
        {
            BuildScene();
            Build(BuildTarget.StandaloneWindows64, "Builds/Windows/ColorSplash.exe", BuildOptions.Development);
        }

        [MenuItem("Inkwave/Build Android APK (development)")]
        public static void BuildAndroidDevelopment()
        {
            BuildScene();
            androidTextures();
            // the phone runs the touch tier: what only the desktop reads leaves Resources for the build (Task 9 size budget)
            parkDesktopOnly(true);
            // Gradle packages incrementally into the previous APK and leaves the space of replaced files as holes (20 MB once):
            // start from a fresh one so the APK size is the content's
            const string gradleApk = "Library/Bee/Android/Prj/IL2CPP/Gradle/launcher/build/outputs/apk";
            if (Directory.Exists(gradleApk)) Directory.Delete(gradleApk, true);
            if (File.Exists("Builds/Android/ColorSplash.apk")) File.Delete("Builds/Android/ColorSplash.apk");
            try { Build(BuildTarget.Android, "Builds/Android/ColorSplash.apk", BuildOptions.Development); }   // (no Unity LZ4 / LZ4HC: the APK's own deflate packs the stage bytes far tighter — 180 vs 309 MB)
            finally { parkDesktopOnly(false); }
        }

        // The APK to play: no development player (no profiler hooks, no Dev/SmokeTest), IL2CPP Master with code generated
        // for speed. Slower to build than the development APK; the debug keystore signs both, so either installs over the
        // other. Builds/Android/ColorSplash-release.apk
        [MenuItem("Inkwave/Build Android APK (release)")]
        public static void BuildAndroidRelease()
        {
            BuildScene();
            androidTextures();
            parkDesktopOnly(true);
            var nt = NamedBuildTarget.Android;
            var cfg = PlayerSettings.GetIl2CppCompilerConfiguration(nt);
            var gen = PlayerSettings.GetIl2CppCodeGeneration(nt);
            const string gradleApk = "Library/Bee/Android/Prj/IL2CPP/Gradle/launcher/build/outputs/apk";
            if (Directory.Exists(gradleApk)) Directory.Delete(gradleApk, true);
            const string apk = "Builds/Android/ColorSplash-release.apk";
            if (File.Exists(apk)) File.Delete(apk);
            try
            {
                PlayerSettings.SetIl2CppCompilerConfiguration(nt, Il2CppCompilerConfiguration.Master);
                PlayerSettings.SetIl2CppCodeGeneration(nt, Il2CppCodeGeneration.OptimizeSpeed);
                Build(BuildTarget.Android, apk, BuildOptions.None);
            }
            finally
            {
                PlayerSettings.SetIl2CppCompilerConfiguration(nt, cfg);
                PlayerSettings.SetIl2CppCodeGeneration(nt, gen);
                parkDesktopOnly(false);
            }
        }

        // Resources only the desktop reads: the 512 texture library (Texlib.bind picks 256 on touch and falls back to it)
        static readonly string[] DesktopOnly = { "Texlib/texlib_albedo_512.png", "Texlib/texlib_normal_512.png", "Texlib/texlib_orm_512.png" };
        const string Res = "Assets/_Game/Resources/", Parked = "Assets/_Game/DesktopOnly/";

        static void parkDesktopOnly(bool park)
        {
            foreach (var f in DesktopOnly)
            {
                string from = (park ? Res : Parked) + f, to = (park ? Parked : Res) + f;
                if (AssetDatabase.LoadMainAssetAtPath(from) == null) continue;
                string dir = Path.GetDirectoryName(to).Replace('\\', '/');
                if (!AssetDatabase.IsValidFolder(dir))
                {
                    string parent = Path.GetDirectoryName(dir).Replace('\\', '/');
                    if (!AssetDatabase.IsValidFolder(parent)) AssetDatabase.CreateFolder(Path.GetDirectoryName(parent).Replace('\\', '/'), Path.GetFileName(parent));
                    AssetDatabase.CreateFolder(parent, Path.GetFileName(dir));
                }
                string err = AssetDatabase.MoveAsset(from, to);
                if (!string.IsNullOrEmpty(err)) Debug.LogError($"[Inkwave] could not move {from} → {to}: {err}");
            }
            // back home: drop the parking folder once only empty folders are left in it
            string parked = Parked.TrimEnd('/');
            if (!park && AssetDatabase.IsValidFolder(parked) &&
                Array.TrueForAll(AssetDatabase.FindAssets("", new[] { parked }), g => AssetDatabase.IsValidFolder(AssetDatabase.GUIDToAssetPath(g))))
                AssetDatabase.DeleteAsset(parked);
            AssetDatabase.SaveAssets();
        }

        // Android texture formats: the baked AO lightmaps as EAC R11 (half of the automatic R8, ample for occlusion)
        static void androidTextures()
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Res + "Lightmaps" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!(AssetImporter.GetAtPath(path) is TextureImporter ti)) continue;
                var a = ti.GetPlatformTextureSettings("Android");
                if (a.overridden && a.format == TextureImporterFormat.EAC_R) continue;
                a.overridden = true; a.format = TextureImporterFormat.EAC_R; a.maxTextureSize = Mathf.Max(a.maxTextureSize, 2048);
                ti.SetPlatformTextureSettings(a);
                ti.SaveAndReimport();
            }
        }

        static void Build(BuildTarget target, string location, BuildOptions options)
        {
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = location,
                target = target,
                options = options,
            });
            var s = report.summary;
            Debug.Log($"[Inkwave] {target} build {s.result}: {s.outputPath} ({s.totalSize / (1024f * 1024f):0.0} MB, {s.totalErrors} errors, {s.totalTime})");
            if (s.result != BuildResult.Succeeded && Application.isBatchMode) throw new Exception($"{target} build failed: {s.result}");
        }
    }
}
