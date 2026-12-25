// Port of src/audio/music.js's MusicEngine surface (Task 11) over the baked songs (Tools/bake/pages/audio.js →
// Resources/Audio/Music: <id>_intro + <id>_loop per song). play(id) starts the intro and schedules the loop sample-exact
// right after it (PlayScheduled on the DSP clock), then the loop repeats forever, as the JS Player wraps to loopFrom.
//   * a change of song fades the old one out and the new one in (music.js: fade × 0.5 in); between two songs at the
//     same tempo the new one lands on the old one's next bar line (beat-matched escalation, battle → battle_final);
//   * duck(amount, seconds): audio.js's music-bus duck (80 ms down, hold, 0.6 s back up; overlapping ducks keep the
//     deeper target and the later end);
//   * the bus volume (tapered settings.music) is set by AudioSystem.setVolumes.
// Music ignores AudioListener.pause, so it keeps playing under the pause menu (ducked there, as main.js does).
using System.Collections.Generic;
using UnityEngine;

namespace Inkwave
{
    public static partial class G
    {
        public static MusicPlayer music => AudioSystem.instance?.music;
    }

    public class MusicPlayer
    {
        class Track
        {
            public SongDef song;
            public AudioSource intro, loop;
            public double t0;          // dspTime of bar 0
            public float env, fadeTo = 1, fadeRate, delay;
            public bool dead;
        }

        readonly Dictionary<string, SongDef> songs = new Dictionary<string, SongDef>();
        readonly List<Track> tracks = new List<Track>();
        readonly Transform root;
        Track current;
        float bus = 1;
        // duck envelope (linear points in unscaled time)
        float duckFrom = 1, duckTarget = 1, duckT0, duckDown, duckUntil, duckEnd;
        bool ducking;
        readonly HashSet<string> warned = new HashSet<string>();

        public string track => current?.song.id;

        public MusicPlayer(Transform root, SongDef[] defs)
        {
            this.root = root;
            foreach (var s in defs) if (!string.IsNullOrEmpty(s.id)) songs[s.id] = s;
        }

        public void setBus(float v) => bus = v;

        AudioSource source(string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.spatialBlend = 0;
            s.ignoreListenerPause = true;
            s.volume = 0;
            return s;
        }

        static AudioClip load(string id) => string.IsNullOrEmpty(id) ? null : Resources.Load<AudioClip>("Audio/Music/" + id);

        public void play(string id, float fade = 1f)
        {
            fade = Mathf.Max(0, fade);
            if (id == null) { stop(fade); return; }
            if (!songs.TryGetValue(id, out var song))
            {
                if (warned.Add(id)) Debug.LogWarning($"[music] unknown track {id}");
                return;
            }
            if (current != null && current.song.id == id && !current.dead) return;
            var loopClip = load(song.loop);
            if (loopClip == null) { if (warned.Add(id + ":clip")) Debug.LogWarning($"[audio] missing clip music {id}"); return; }
            var introClip = load(song.intro);
            double now = AudioSettings.dspTime, t0 = now + 0.06;
            bool sync = false;
            var cur = current;
            if (cur != null && !cur.dead && fade > 0 && Mathf.Abs(cur.song.bpm - song.bpm) < 0.01f && cur.song.barDur > 0)
            {
                // beat-matched: the old track plays to its next bar line, the new one lands on the downbeat
                double since = now + 0.12 - cur.t0;
                double bars = System.Math.Ceiling(since / cur.song.barDur);
                t0 = cur.t0 + bars * cur.song.barDur;
                sync = true;
            }
            var t = new Track { song = song, t0 = t0 };
            t.intro = source("music:" + id + ":intro");
            t.loop = source("music:" + id + ":loop");
            t.loop.clip = loopClip; t.loop.loop = true;
            if (introClip != null)
            {
                t.intro.clip = introClip;
                t.intro.PlayScheduled(t0);
                t.loop.PlayScheduled(t0 + (double)introClip.samples / introClip.frequency);
            }
            else t.loop.PlayScheduled(t0);
            if (cur != null && !cur.dead)
            {
                if (sync) { fadeOut(cur, Mathf.Min(0.25f, fade), (float)(t0 - now)); t.env = 0; t.fadeTo = 1; t.fadeRate = 1 / 0.008f; t.delay = (float)(t0 - now); }
                else { fadeOut(cur, Mathf.Max(0.03f, fade), 0); t.env = 0; t.fadeTo = 1; t.fadeRate = fade > 0 ? 1 / (fade * 0.5f) : 1000; }
            }
            else { t.env = 0; t.fadeTo = 1; t.fadeRate = 1 / 0.01f; }
            tracks.Add(t);
            current = t;
        }

        void fadeOut(Track t, float secs, float delay)
        {
            t.fadeTo = 0; t.fadeRate = 1 / Mathf.Max(0.01f, secs); t.delay = delay; t.dead = true;
        }

        public void stop(float fade = 1f)
        {
            if (current != null) fadeOut(current, Mathf.Max(0.03f, fade), 0);
            current = null;
        }

        public void preload(string id) { if (songs.TryGetValue(id, out var s)) { load(s.intro); load(s.loop); } }

        public void duck(float amount = 0.5f, float seconds = 1.2f)
        {
            float now = Time.unscaledTime;
            float target = 1 - Mathf.Clamp01(amount);
            float until = now + 0.08f + Mathf.Max(0, seconds);
            if (ducking && now < duckUntil) { target = Mathf.Min(target, duckTarget); until = Mathf.Max(until, duckUntil); }
            duckFrom = duckLevel(now);
            duckTarget = target; duckT0 = now; duckDown = now + 0.08f; duckUntil = until; duckEnd = until + 0.6f;
            ducking = true;
        }

        // lift any duck now (resume from the pause menu, a new match): back to full over 0.3 s
        public void unduck()
        {
            if (!ducking) return;
            float now = Time.unscaledTime;
            duckFrom = duckLevel(now); duckTarget = duckFrom; duckT0 = now; duckDown = now; duckUntil = now; duckEnd = now + 0.3f;
        }

        float duckLevel(float t)
        {
            if (!ducking) return 1;
            if (t < duckDown) return Mathf.Lerp(duckFrom, duckTarget, (t - duckT0) / Mathf.Max(1e-4f, duckDown - duckT0));
            if (t < duckUntil) return duckTarget;
            if (t < duckEnd) return Mathf.Lerp(duckTarget, 1, (t - duckUntil) / (duckEnd - duckUntil));
            return 1;
        }

        public void update(float dt)
        {
            float d = duckLevel(Time.unscaledTime);
            if (ducking && Time.unscaledTime >= duckEnd) ducking = false;
            for (int i = tracks.Count - 1; i >= 0; i--)
            {
                var t = tracks[i];
                if (t.delay > 0) t.delay -= dt;
                else t.env = Mathf.MoveTowards(t.env, t.fadeTo, t.fadeRate * dt);
                float v = bus * d * t.env;
                t.intro.volume = v; t.loop.volume = v;
                if (t.dead && t.env <= 0 && t.delay <= 0)
                {
                    Object.Destroy(t.intro.gameObject); Object.Destroy(t.loop.gameObject);
                    tracks.RemoveAt(i);
                }
            }
        }
    }
}
