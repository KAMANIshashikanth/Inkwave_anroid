// "Auto" frame rate (settings.fpsCap = -1, the phone default): long sessions on a phone without the heat. A phone that
// cannot hold 60 fps flips between 60 and 30 every few frames (judder) while it runs flat out; one that is hot throttles
// and drops frames at random. So: aim for 60 while the phone is cool and keeping up; when it misses vsync too often,
// or Android reports it warming (thermal status MODERATE or worse, or the 10 s headroom forecast near the throttle
// point; the status only where the headroom is unavailable), settle on a steady 30 — half the work, much less heat and battery — and try 60 again later, waiting longer
// after each failed try. Thermal readings: Android PowerManager (status API 29+, headroom API 30+); elsewhere only the
// missed frames count.
using UnityEngine;

namespace Inkwave
{
    public static class Thermal
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        static AndroidJavaObject pm;
        static bool tried;
        static int sdk;
        static void init()
        {
            tried = true;
            try
            {
                using (var ver = new AndroidJavaClass("android.os.Build$VERSION")) sdk = ver.GetStatic<int>("SDK_INT");
                using var up = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                var act = up.GetStatic<AndroidJavaObject>("currentActivity");
                pm = act?.Call<AndroidJavaObject>("getSystemService", "power");
            }
            catch (System.Exception) { pm = null; }
        }
#endif
        /** PowerManager.getCurrentThermalStatus: 0 none · 1 light · 2 moderate · 3 severe · 4 critical …; -1 unknown */
        public static int status()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!tried) init();
            if (pm == null || sdk < 29) return -1;
            try { return pm.Call<int>("getCurrentThermalStatus"); } catch (System.Exception) { return -1; }
#else
            return -1;
#endif
        }

        /** PowerManager.getThermalHeadroom(seconds): 1.0 = the point where the phone throttles hard; NaN unknown (call at most
            about once a second) */
        public static float headroom(int forecastSeconds)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!tried) init();
            if (pm == null || sdk < 30) return float.NaN;
            try { return pm.Call<float>("getThermalHeadroom", forecastSeconds); } catch (System.Exception) { return float.NaN; }
#else
            return float.NaN;
#endif
        }
    }

    public class FramePacer
    {
        public int target = 60;
        public int lastStatus = -1;
        public float lastHeadroom = float.NaN;
        float checkT, holdT, retryWait = 45, goodT;
        int frames, slow;

        const float CHECK = 3f;          // seconds per decision window
        const float MISS = 0.30f;        // share of frames past a 60 Hz vsync that means "not keeping up"
        const float RETRY_MAX = 600f;

        public void reset() { target = 60; checkT = holdT = goodT = 0; retryWait = 45; frames = slow = 0; }

        /** raw: this frame's unscaled time; live: a match is being played (menus never count as falling behind) */
        public bool update(float raw, bool live)
        {
            if (target == 60 && live) { frames++; if (raw > 0.0205f) slow++; }
            checkT += raw; holdT += raw;
            if (checkT < CHECK) return false;
            checkT = 0;
            float miss = frames > 30 ? slow / (float)frames : 0;
            frames = slow = 0;
            int st = lastStatus = Thermal.status();
            float hr = lastHeadroom = Thermal.headroom(10);
            // the headroom forecast reads the live sensors; the status can be stale on some phones (an OPPO kept SEVERE long
            // after its skin had cooled to 45 °C), so it decides only where there is no headroom (Android 10)
            bool hasHr = !float.IsNaN(hr);
            bool hot = hasHr ? hr >= 0.85f : st >= 2;
            bool cool = hasHr ? hr < 0.7f : st <= 1;
            if (target == 60)
            {
                if (hot || miss > MISS)
                {
                    if (Debug.isDebugBuild) Debug.Log($"[Inkwave] frame pacer → 30 fps (thermal {st}, headroom {hr:0.00}, missed {miss * 100:0}%)");
                    target = 30; holdT = 0; goodT = 0;
                    return true;
                }
                // a try at 60 that holds for a minute: the next fall-back starts the waiting over
                goodT += CHECK;
                if (goodT > 60) retryWait = 45;
            }
            else if (cool && holdT >= retryWait)
            {
                if (Debug.isDebugBuild) Debug.Log($"[Inkwave] frame pacer → 60 fps (thermal {st}, headroom {hr:0.00}, after {holdT:0} s)");
                target = 60; holdT = 0; goodT = 0;
                retryWait = Mathf.Min(retryWait * 2, RETRY_MAX);
                return true;
            }
            return false;
        }
    }
}

namespace Inkwave
{
    // A weak phone (little memory, few cores, an entry-level GPU) gets the low tier pared down further while the player has
    // not picked a quality themselves: a lower render scale, no MSAA, a 1024 paint atlas, fewer particles
    // (Config.rendererQuality). Run once; the answer does not change while the game runs.
    public static class DeviceClass
    {
        static int _low = -1;
        public static bool lowEnd
        {
            get
            {
                if (_low < 0) _low = detect() ? 1 : 0;
                return _low == 1;
            }
        }

        static bool detect()
        {
            if (!UnityEngine.Application.isMobilePlatform) return false;
            if (System.Environment.GetCommandLineArgs() is string[] a && System.Array.IndexOf(a, "-lowend") >= 0) return true;   // (test runs)
            int mem = UnityEngine.SystemInfo.systemMemorySize;   // MB
            int cores = UnityEngine.SystemInfo.processorCount;
            string gpu = UnityEngine.SystemInfo.graphicsDeviceName ?? "";
            // entry-level GPUs: Mali T-series / G31-G52 / G57 MC1-2, Adreno 3xx-5xx and 600-612, PowerVR
            bool weakGpu = System.Text.RegularExpressions.Regex.IsMatch(gpu,
                @"Mali-T|Mali-G(31|51|52|57 MC[12](?!\d))|Adreno \(TM\) ([3-5]\d\d|60\d|61[0-2])|PowerVR", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return mem < 4500 || cores < 6 || weakGpu;
        }
    }
}
