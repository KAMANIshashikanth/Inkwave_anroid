// Port of src/audio/audio.js's engine (Task 11) over clips baked from the same code (Tools/bake/pages/audio.js →
// Resources/Audio: one-shot variants, seamless loops, audio.json). The web engine synthesises every sound per play;
// here each play picks one of the baked takes and the runtime keeps the engine's behaviour around it:
//   * MAX_VOICES one-shots / MAX_LOOPS loops alive, the oldest stolen beyond that (25 ms fade);
//   * per-name voice limits (def.max, oldest dropped) and the merge window (def.minGap: the same sound within a few ms
//     plays once);
//   * pitch jitter per play (def.jitter), voice gain def.gain × the bake's headroom level;
//   * positional sounds: a 3D AudioSource with the engine's inverse-distance law (refDistance = def.ref, rolloff 1.2,
//     maxDistance max(60, 20·ref)), equal-power panning (no HRTF); 2D otherwise;
//   * volumes on a v^1.5 taper: master on the AudioListener, sfx per voice, music in MusicPlayer;
//   * a loop def fired as a one-shot plays a burst of def.oneShot seconds (fade in 50 ms, out over the last 150 ms).
// The JS's per-voice distance low-pass (distCut) is not applied: an AudioLowPassFilter per voice costs more on a phone
// than it adds; the baked plaza reverb stands in for the distance send.
// Every unknown name warns ONCE ("[audio] missing clip <name>") and stays silent (Review Focus 5).
using System;
using System.Collections.Generic;
using UnityEngine;

namespace Inkwave
{
    [Serializable]
    public class SfxDef
    {
        public string name, loopClip;
        public string[] clips;
        public float gain = 0.5f, max = 6, jitter = 0.06f, minGap = 0.018f, @ref = 3, reverb = 0.08f, oneShot = 1.2f, level = 1, dur;
        public bool hasBuild, hasLoop;
    }

    [Serializable]
    public class SongDef
    {
        public string id, name, intro, loop;
        public float bpm, barDur;
        public int bars, loopFrom;
    }

    [Serializable]
    public class AudioManifest
    {
        public int sampleRate;
        public SfxDef[] sfx;
        public SongDef[] music;
    }

    public class AudioSystem : AudioSys
    {
        public static AudioSystem instance;
        const int MAX_VOICES = 48, MAX_LOOPS = 24;
        public static float taper(float v) => Mathf.Pow(Mathf.Clamp01(v), 1.5f);

        class Voice
        {
            public AudioSource src;
            public string name;
            public float vol;              // def gain × level × the play's volume (before the sfx bus)
            public float env = 1;          // fade envelope 0..1
            public float fadeIn, fadeOut;  // seconds per full swing (0 = none)
            public bool stopping, loop, ui, busy;
            public float burstLen, age;    // a loop def fired as a one-shot
            public float targetVol;        // loops: set({ volume }) glides here (time constant 0.04 s, as setTargetAtTime)
            public LoopHandle handle;
            public double startAt;         // dspTime the voice starts (delayed plays)
        }

        class LoopHandle : AudioLoop
        {
            public Voice v; public AudioSystem sys; public bool stopped;
            public override void set(float? volume = null, float? pitch = null, Vector3? pos = null)
            {
                if (stopped || v == null || !v.busy || v.handle != this) return;
                if (volume.HasValue && !float.IsNaN(volume.Value)) v.targetVol = Mathf.Max(0, volume.Value) * sys.defGain(v.name);
                if (pitch.HasValue && !float.IsNaN(pitch.Value)) v.src.pitch = Mathf.Max(0.05f, pitch.Value);
                if (pos.HasValue) sys.place(v, pos.Value);
            }
            public override void stop(float fade = 0.1f)
            {
                if (stopped) return;
                stopped = true;
                if (v == null || !v.busy || v.handle != this) return;
                sys.release(v, Mathf.Max(0.01f, fade));
            }
        }

        readonly Dictionary<string, SfxDef> defs = new Dictionary<string, SfxDef>();
        readonly Dictionary<string, AudioClip> clipCache = new Dictionary<string, AudioClip>();
        readonly Dictionary<string, float> last = new Dictionary<string, float>();
        readonly HashSet<string> warned = new HashSet<string>();
        readonly List<Voice> pool = new List<Voice>();
        readonly List<Voice> oneShots = new List<Voice>();   // oldest first
        readonly List<Voice> loops = new List<Voice>();
        readonly Dictionary<float, AnimationCurve> rolloffs = new Dictionary<float, AnimationCurve>();
        public AudioManifest manifest;
        public MusicPlayer music;
        GameObject root;
        float vMaster, vMusic, vSfx;
        public int played, dropped, stolen;

        public AudioSystem()
        {
            instance = this;
            root = new GameObject("Audio");
            UnityEngine.Object.DontDestroyOnLoad(root);
            root.AddComponent<Driver>().sys = this;
            var json = Resources.Load<TextAsset>("Audio/audio");
            if (json != null)
            {
                try { manifest = JsonUtility.FromJson<AudioManifest>(json.text); }
                catch (Exception e) { Debug.LogWarning("[audio] audio.json unreadable: " + e.Message); }
            }
            if (manifest == null) { Debug.LogWarning("[audio] no baked audio (Resources/Audio/audio.json) — silent"); manifest = new AudioManifest { sfx = new SfxDef[0], music = new SongDef[0] }; }
            foreach (var d in manifest.sfx ?? new SfxDef[0]) if (!string.IsNullOrEmpty(d.name)) defs[d.name] = d;
            for (int i = 0; i < MAX_VOICES + MAX_LOOPS; i++) pool.Add(makeVoice(i));
            music = new MusicPlayer(root.transform, manifest.music ?? new SongDef[0]);
            setVolumes(G.settings?.master ?? 0.8f, G.settings?.music ?? 0.6f, G.settings?.sfx ?? 0.85f);
        }

        Voice makeVoice(int i)
        {
            var go = new GameObject("voice" + i);
            go.transform.SetParent(root.transform, false);
            var s = go.AddComponent<AudioSource>();
            s.playOnAwake = false;
            s.dopplerLevel = 0;
            s.spread = 0;
            s.rolloffMode = AudioRolloffMode.Custom;
            return new Voice { src = s };
        }

        // ------------------------------------------------------------------ volumes
        public void setVolumes(float master, float musicVol, float sfx)
        {
            vMaster = taper(master); vMusic = taper(musicVol); vSfx = taper(sfx);
            AudioListener.volume = vMaster;
            music?.setBus(vMusic);
        }
        public void applySettings(Settings s) { if (s != null) setVolumes(s.master, s.music, s.sfx); }
        public void duck(float amount = 0.5f, float seconds = 1.2f) => music?.duck(amount, seconds);

        // ------------------------------------------------------------------ clips
        float defGain(string name) => defs.TryGetValue(name, out var d) ? d.gain * d.level : 0.5f;

        AudioClip clip(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (clipCache.TryGetValue(id, out var c)) return c;
            c = Resources.Load<AudioClip>("Audio/Sfx/" + id);
            clipCache[id] = c;
            return c;
        }

        // load every clip a match is likely to need up front (the first play of a Decompress-On-Load clip otherwise
        // reads it from disk mid-frame); called from the loading screen
        public void preload(IEnumerable<string> names)
        {
            foreach (var n in names)
            {
                if (!defs.TryGetValue(n, out var d)) continue;
                foreach (var c in d.clips ?? new string[0]) clip(c);
                clip(d.loopClip);
            }
        }
        public IEnumerable<string> allNames => defs.Keys;

        SfxDef def(string name)
        {
            if (name != null && defs.TryGetValue(name, out var d)) return d;
            if (warned.Add(name ?? "(null)")) Debug.LogWarning($"[audio] missing clip {name}");
            return null;
        }

        AnimationCurve rolloff(float refD)
        {
            if (rolloffs.TryGetValue(refD, out var c)) return c;
            // audio.js _panner: distanceModel 'inverse', refDistance ref, rolloffFactor 1.2, maxDistance max(60, ref·20);
            // Unity's custom curve runs over distance / maxDistance
            float maxD = Mathf.Max(60, refD * 20);
            var keys = new List<Keyframe>();
            for (int i = 0; i <= 24; i++)
            {
                float x = i / 24f; x *= x;
                float d = Mathf.Max(refD, x * maxD);
                keys.Add(new Keyframe(x, refD / (refD + 1.2f * (d - refD))));
            }
            c = new AnimationCurve(keys.ToArray());
            for (int i = 0; i < c.length; i++) c.SmoothTangents(i, 0);
            rolloffs[refD] = c;
            return c;
        }

        void place(Voice v, Vector3 threePos)
        {
            if (float.IsNaN(threePos.x) || float.IsNaN(threePos.y) || float.IsNaN(threePos.z)) return;
            v.src.transform.position = ThreeSpace.toUnity(threePos);
        }

        Voice grab()
        {
            foreach (var v in pool) if (!v.busy) return v;
            return null;
        }

        void steal(Voice v)
        {
            if (v == null || !v.busy || v.stopping) return;
            stolen++;
            release(v, 0.025f);
        }

        void release(Voice v, float fade)
        {
            if (!v.busy) return;
            v.stopping = true;
            v.fadeOut = Mathf.Max(0.005f, fade);
        }

        void free(Voice v)
        {
            v.src.Stop();
            v.src.clip = null;
            v.busy = false; v.stopping = false; v.handle = null; v.loop = false;
            oneShots.Remove(v); loops.Remove(v);
        }

        Voice start(SfxDef d, AudioClip c, AudioOpts o, float vol, bool loop)
        {
            var v = grab();
            if (v == null) return null;
            var s = v.src;
            v.busy = true; v.stopping = false; v.name = d.name; v.vol = vol; v.targetVol = vol; v.env = 1; v.fadeIn = 0; v.fadeOut = 0;
            v.loop = loop; v.burstLen = 0; v.age = 0; v.handle = null;
            v.ui = d.name.StartsWith("ui_", StringComparison.Ordinal);
            s.clip = c;
            s.loop = loop;
            s.ignoreListenerPause = v.ui;
            bool positional = o != null && o.pos.HasValue && !float.IsNaN(o.pos.Value.x);
            s.spatialBlend = positional ? 1 : 0;
            if (positional)
            {
                s.maxDistance = Mathf.Max(60, d.@ref * 20);
                s.minDistance = d.@ref;
                s.SetCustomCurve(AudioSourceCurveType.CustomRolloff, rolloff(d.@ref));
                place(v, o.pos.Value);
            }
            else s.transform.localPosition = Vector3.zero;
            s.volume = vol * vSfx;
            float delay = o != null ? Mathf.Max(0, o.delay) : 0;
            v.startAt = AudioSettings.dspTime + delay;
            if (delay > 0) s.PlayDelayed(delay); else s.Play();
            return v;
        }

        // ------------------------------------------------------------------ the AudioSys surface
        public override void play(string name, AudioOpts o = null)
        {
            var d = def(name);
            if (d == null) return;
            float now = Time.unscaledTime + (o?.delay ?? 0);
            // same sound within a few ms (e.g. 8 droplets landing together) collapses into one
            if (last.TryGetValue(name, out var lt) && now >= lt && now - lt < d.minGap) { dropped++; return; }
            float vol = Mathf.Max(0, o?.volume ?? 1) * d.gain * d.level;
            if (vol < 1e-4f) return;
            last[name] = now;
            // per-name voice limit (drop oldest) + the global cap
            int same = 0;
            for (int i = oneShots.Count - 1; i >= 0; i--) if (oneShots[i].name == name && !oneShots[i].stopping) same++;
            for (int i = 0; i < oneShots.Count && same >= d.max; i++)
                if (oneShots[i].name == name && !oneShots[i].stopping) { steal(oneShots[i]); same--; }
            int live = 0;
            foreach (var v0 in oneShots) if (!v0.stopping) live++;
            for (int i = 0; i < oneShots.Count && live >= MAX_VOICES; i++) if (!oneShots[i].stopping) { steal(oneShots[i]); live--; }
            float pitch = Mathf.Max(0.05f, o?.pitch ?? 1) * (1 + (UnityEngine.Random.value * 2 - 1) * d.jitter);
            AudioClip c = null; bool burst = false;
            if (d.clips != null && d.clips.Length > 0) c = clip(d.clips[UnityEngine.Random.Range(0, d.clips.Length)]);
            else if (!string.IsNullOrEmpty(d.loopClip)) { c = clip(d.loopClip); burst = true; }
            if (c == null) { if (warned.Add("clip:" + name)) Debug.LogWarning($"[audio] missing clip {name}"); return; }
            var v = start(d, c, o, vol, burst);
            if (v == null) return;
            v.src.pitch = pitch;
            if (burst)
            {
                // loop sound fired as a one-shot: short burst with a fade out (audio.js play → d.loop branch)
                v.burstLen = d.oneShot;
                v.env = 0; v.fadeIn = 0.05f;
                v.src.time = UnityEngine.Random.value * c.length * 0.9f;
            }
            oneShots.Add(v);
            played++;
        }

        public override AudioLoop loop(string name, AudioOpts o = null)
        {
            var d = def(name);
            if (d == null) return null;
            var live = new List<Voice>();
            foreach (var l in loops) if (!l.stopping) live.Add(l);
            if (live.Count >= MAX_LOOPS) release(live[0], 0.05f);
            float vol = Mathf.Max(0, o?.volume ?? 1) * d.gain * d.level;
            bool isLoop = !string.IsNullOrEmpty(d.loopClip);
            // a build-only def asked to loop plays once (audio.js loop → d.build + v.finish())
            var c = isLoop ? clip(d.loopClip) : (d.clips != null && d.clips.Length > 0 ? clip(d.clips[0]) : null);
            if (c == null) { if (warned.Add("clip:" + name)) Debug.LogWarning($"[audio] missing clip {name}"); return null; }
            var v = start(d, c, o, vol, isLoop);
            if (v == null) return null;
            v.src.pitch = Mathf.Max(0.05f, o?.pitch ?? 1);
            if (isLoop) v.src.time = UnityEngine.Random.value * c.length * 0.95f;   // a random start point, as the JS grain buffers
            v.env = 0; v.fadeIn = 0.06f;
            var h = new LoopHandle { v = v, sys = this };
            v.handle = h;
            loops.Add(v);
            return h;
        }

        public void stopAll(float fade = 0.1f)
        {
            foreach (var v in pool) if (v.busy) release(v, fade);
        }

        public override void setListener(Vector3 pos, Vector3 forward, Vector3 up) { }   // the AudioListener rides the camera

        // ------------------------------------------------------------------ per frame
        void update(float dt)
        {
            foreach (var v in pool)
            {
                if (!v.busy) continue;
                var s = v.src;
                bool started = AudioSettings.dspTime >= v.startAt;
                if (started && !s.isPlaying && (!AudioListener.pause || s.ignoreListenerPause)) { free(v); continue; }
                if (!started) continue;
                v.age += dt;
                if (v.fadeIn > 0 && !v.stopping) v.env = Mathf.Min(1, v.env + dt / v.fadeIn);
                if (v.burstLen > 0 && !v.stopping && v.age >= v.burstLen - 0.15f) release(v, 0.15f);
                if (v.stopping)
                {
                    v.env -= dt / v.fadeOut;
                    if (v.env <= 0) { free(v); continue; }
                }
                if (v.loop) v.vol += (v.targetVol - v.vol) * (1 - Mathf.Exp(-dt / 0.04f));
                s.volume = v.vol * v.env * vSfx;
            }
            music?.update(dt);
        }

        class Driver : MonoBehaviour
        {
            public AudioSystem sys;
            void Update() => sys?.update(Time.unscaledDeltaTime);
        }
    }
}
