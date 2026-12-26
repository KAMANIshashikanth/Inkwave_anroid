using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

namespace Inkwave.EditorTools
{
    /// <summary>
    /// One-shot project configuration (player settings for the Android build). Idempotent; run from the menu or
    /// Unity -batchmode -projectPath . -executeMethod Inkwave.EditorTools.ProjectSetup.Apply -quit
    /// </summary>
    public static class ProjectSetup
    {
        public const string CompanyName = "Zoiko";
        public const string ProductName = "Color Splash";
        public const string PackageId = "com.zoiko.colorsplash";

        [MenuItem("Inkwave/Apply Project Settings")]
        public static void Apply()
        {
            PlayerSettings.companyName = CompanyName;
            PlayerSettings.productName = ProductName;
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, PackageId);
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Standalone, PackageId);
            PlayerSettings.colorSpace = ColorSpace.Linear;

            // landscape only, either way up (INKWAVE's portrait gate becomes a hard orientation lock on a phone)
            PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
            PlayerSettings.allowedAutorotateToPortrait = false;
            PlayerSettings.allowedAutorotateToPortraitUpsideDown = false;
            PlayerSettings.allowedAutorotateToLandscapeLeft = true;
            PlayerSettings.allowedAutorotateToLandscapeRight = true;

            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            PlayerSettings.Android.minSdkVersion = (AndroidSdkVersions)26;
            PlayerSettings.Android.forceInternetPermission = false;   // offline build: never asks for the network
            // Vulkan: render in the panel's own orientation (a phone panel is portrait, the game landscape), so the compositor
            // does not rotate every frame in an extra full-screen pass
            PlayerSettings.vulkanEnablePreTransform = true;
            // graphics jobs (split): the render loop's draw scheduling runs on worker threads, not the main thread (on the phone
            // that was ~3.5 ms of every frame)
            androidGraphicsJobs();
            PlayerSettings.enableFrameTimingStats = true;              // FrameTimingManager: CPU / GPU frame times (-smoketest-perf)

            // Input System only (touch, keyboard/mouse and gamepad all come through it)
            var player = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/ProjectSettings.asset")[0]);
            SerializedProperty handler = player.FindProperty("activeInputHandler");
            if (handler != null) handler.intValue = 1;
            player.ApplyModifiedPropertiesWithoutUndo();

            AssetDatabase.SaveAssets();
            Debug.Log("[Inkwave] Project settings applied");
        }

        // PlayerSettings.SetGraphicsJobsForPlatform / SetGraphicsJobModeForPlatform are not public in this editor: reach them
        // by reflection (the result shows in ProjectSettings.asset m_BuildTargetGraphicsJobs / m_BuildTargetGraphicsJobMode)
        static void androidGraphicsJobs()
        {
            const System.Reflection.BindingFlags F = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
            var t = typeof(PlayerSettings);
            var on = t.GetMethod("SetGraphicsJobsForPlatform", F, null, new[] { typeof(BuildTarget), typeof(bool) }, null);
            if (on != null) on.Invoke(null, new object[] { BuildTarget.Android, true });
            else Debug.LogWarning("[Inkwave] SetGraphicsJobsForPlatform not found");
            System.Reflection.MethodInfo mode = null;
            foreach (var m in t.GetMethods(F)) if (m.Name == "SetGraphicsJobModeForPlatform" && m.GetParameters().Length == 2) mode = m;
            if (mode != null)
            {
                var enumType = mode.GetParameters()[1].ParameterType;
                mode.Invoke(null, new object[] { BuildTarget.Android, System.Enum.Parse(enumType, "Split") });
            }
            else Debug.LogWarning("[Inkwave] SetGraphicsJobModeForPlatform not found");
        }
    }
}
