// Port of src/audio/bossAudio.js — the boss-mode audio director (docs/BOSS.md). Listens to the boss:* events and plays
// the baked HULLBREAKER sounds (audio.js "Boss" group) positioned at the boss / its sockets, plus the phase-escalating
// boss music ('boss' → 'boss_2' → 'boss_3', one tempo so each change lands on a bar line with a riser).
//   BossAudio.install()   idempotent; the HUD installs it at boot. Nothing here runs outside boss matches.
// (The JS remaps main.js's 'battle' requests to the boss track; GameMain simply doesn't ask for them in boss mode.)
using System;
using System.Collections.Generic;
using Inkwave.Boss;
using UnityEngine;

namespace Inkwave
{
    public class BossAudio : MonoBehaviour
    {
        static BossAudio inst;
        static readonly string[] TRACK = { null, "boss", "boss_2", "boss_3" };
        bool active, dead; BossEntity boss; int phase = 1; string track;
        float hitT, critT, footT; bool sawImpact;
        class LoopRec { public AudioLoop h; public string sock; }
        readonly Dictionary<string, LoopRec> loops = new Dictionary<string, LoopRec>();
        readonly List<(float at, Action fn)> timers = new List<(float, Action)>();
        readonly List<(float, Action)> _due = new List<(float, Action)>();
        readonly List<string> _keys = new List<string>();

        public static void install()
        {
            if (inst != null) return;
            var go = new GameObject("BossAudio"); DontDestroyOnLoad(go);
            inst = go.AddComponent<BossAudio>();
            inst.bind();
        }

        BossEntity bossOf(Ev e) => (e?.boss as BossEntity) ?? boss ?? G.match?.boss;
        void later(float s, Action fn) => timers.Add((Time.time + s, fn));
        // world position of a socket, else the body (three space)
        Vector3? pos(string name, Ev e = null)
        {
            var b = bossOf(e);
            if (b == null) return null;
            if (name != null && b.model != null) { try { var v = b.model.getSocket(name); if (v != Vector3.zero) return v; } catch { } }
            return new Vector3(b.pos.x, b.pos.y + 3, b.pos.z);
        }
        void play(string n, Vector3? p = null, float volume = 1, float pitch = 1) { if (!active) return; G.audio?.play(n, new AudioOpts { pos = p, volume = volume, pitch = pitch }); }
        void stopLoop(string key, float fade = 0.25f) { if (loops.TryGetValue(key, out var r)) { loops.Remove(key); r.h?.stop(fade); } }
        void loop(string key, string n, Vector3? p, float maxDur = 4, string sock = null)
        {
            stopLoop(key, 0.08f);
            if (!active) return;
            var h = G.audio?.loop(n, new AudioOpts { pos = p });
            if (h == null) return;
            var rec = new LoopRec { h = h, sock = sock };
            loops[key] = rec;
            later(maxDur, () => { if (loops.TryGetValue(key, out var r) && r == rec) stopLoop(key, 0.4f); });
        }
        void stopAll(float fade = 0.3f) { _keys.Clear(); _keys.AddRange(loops.Keys); foreach (var k in _keys) stopLoop(k, fade); timers.Clear(); }
        void music(string t, float fade = 1.0f) { track = t; if (t == null) G.music?.stop(fade); else G.music?.play(t, fade); }
        string phaseTrack() => TRACK[Mathf.Clamp(phase, 1, 3)];
        void begin(BossEntity b)
        {
            if (!active) { active = true; phase = 1; dead = false; track = null; sawImpact = false; }
            if (b != null) boss = b;
        }
        void end() { stopAll(0.4f); active = false; boss = null; track = null; }

        void Update()
        {
            if (timers.Count > 0)
            {
                _due.Clear();
                float now = Time.time;
                for (int i = timers.Count - 1; i >= 0; i--) if (timers[i].at <= now) { _due.Add(timers[i]); timers.RemoveAt(i); }
                for (int i = _due.Count - 1; i >= 0; i--) if (active) { try { _due[i].Item2(); } catch (Exception ex) { Debug.LogException(ex); } }
            }
            // loops ride along with the boss (charge / frenzy / sweep move it)
            if (active && loops.Count > 0) foreach (var r in loops.Values) { var p = pos(r.sock); if (p.HasValue) r.h.set(pos: p); }
        }

        void bind()
        {
            Ctx.on("match:state", e =>
            {
                if (!(e.match is Match m) || m.attract) return;
                string state = e.state;
                if (state == "intro" || state == "init") { stopAll(0.2f); if (m.mode == "boss") begin(m.boss); else if (active) end(); }
                if (!active) return;
                if (state == "playing" && !dead) music(phaseTrack());
                if (state == "finish") { stopAll(0.3f); if (!dead) music(null, 0.6f); }
                if (state == "results" || state == "judge") stopAll(0.3f);
            });
            Ctx.on("boss:spawn", e => begin(e.boss as BossEntity));
            Ctx.on("boss:intro", e =>
            {
                begin(e.boss as BossEntity);
                play("boss_title");
                later(0.35f, () => play("boss_roar", pos("mouth", e), 1));
                later(0.1f, () => play("boss_slam", pos(null, e), 0.55f, 0.8f));   // it bursts up through the deck
            });
            Ctx.on("boss:move", e =>
            {
                if (!active || dead || e.id == null) return;
                float dur = e.len;
                switch (e.id + ":" + e.phase)
                {
                    case "slam:tele": play("boss_tele", pos("clawL", e)); break;
                    case "slam:act": if (!sawImpact) later(0.12f, () => play("boss_slam", pos("clawL", e))); break;
                    case "barrage:tele": play("boss_tele", pos("shellTop", e), 1, 1.12f); break;
                    case "barrage:act":
                        {
                            int n = 3 + (int)(Ctx.random() * 3);
                            for (int i = 0; i < n; i++)
                            {
                                int ii = i;
                                later(i * 0.2f, () => play("boss_whistle", pos("shellTop", e), 1, 0.9f + Ctx.random() * 0.25f));
                                later(0.95f + i * 0.2f, () =>
                                {
                                    var b = bossOf(e); var bl = b?.move?.p?.b;
                                    if (bl != null && ii < bl.Count) play("boss_barrel", new Vector3(bl[ii].x, bl[ii].y, bl[ii].z)); else play("boss_barrel", null, 0.55f);
                                });
                            }
                            break;
                        }
                    case "sweep:tele": play("boss_cannon_charge", pos("cannon", e)); break;
                    case "sweep:act": loop("sweep", "boss_cannon_sweep", pos("cannon", e), Mathf.Max(1, dur > 0 ? dur : 2.5f) + 0.2f, "cannon"); break;
                    case "sweep:rec": stopLoop("sweep", 0.35f); break;
                    case "charge:tele": play("boss_tele", pos("mouth", e), 1, 0.82f); later(0.2f, () => play("boss_roar", pos("mouth", e), 0.45f, 1.25f)); break;
                    case "charge:act": loop("gallop", "boss_gallop", pos(null, e), Mathf.Max(1, dur > 0 ? dur : 2) + 0.3f); break;
                    case "charge:rec": stopLoop("gallop", 0.2f); break;
                    case "crablets:tele": play("boss_tele", pos("hatch", e), 1, 1.25f); break;
                    case "crablets:act": play("crablet_chitter", pos("hatch", e), 1); later(0.3f, () => play("crablet_chitter", pos("hatch", e), 1, 1.15f)); break;
                    case "frenzy:tele": play("boss_roar", pos("mouth", e), 0.7f, 1.15f); break;
                    case "frenzy:act": loop("frenzy", "boss_frenzy", pos(null, e), Mathf.Max(1, dur > 0 ? dur : 3) + 0.3f); break;
                    case "frenzy:rec": stopLoop("frenzy", 0.4f); break;
                }
            });
            Ctx.on("boss:hit", e =>
            {
                if (!active || dead || e.crab || e.blocked) return;
                float t = Time.time;
                bool mine = e.attacker is Actor a && (a.isLocal || a == G.match?.local);
                if (mine)
                {
                    if (e.weak) { if (t - critT > 0.07f) { critT = t; play("boss_crit"); } }
                    else if (t - hitT > 0.06f) { hitT = t; play("boss_hit"); }
                }
                else if (e.weak && t - critT > 0.3f) { critT = t; play("boss_crit", e.pos != Vector3.zero ? e.pos : pos("eyeL", e), 0.5f); }
            });
            Ctx.on("boss:stun", e =>
            {
                if (!active || dead) return;
                stopLoop("gallop", 0.05f);
                play("boss_crash", pos("shellTop", e));
                float d = e.len > 0 ? e.len : 3;
                later(0.35f, () => loop("dizzy", "boss_dizzy", pos("eyeL", e), Mathf.Max(0.6f, d - 0.3f), "eyeL"));
            });
            Ctx.on("boss:phase", e =>
            {
                if (!active) return;
                int ph = Mathf.Clamp(e.n, 1, 3);
                if (ph <= phase) return;
                phase = ph;
                stopAll(0.2f);
                play("boss_phase");
                later(0.3f, () => play("boss_roar", pos("mouth", e), 1, ph >= 3 ? 0.88f : 0.95f));
                if (G.match != null && G.match.state == "playing") music(phaseTrack());
            });
            Ctx.on("boss:defeat", e =>
            {
                if (!active || dead) return;
                dead = true;
                stopAll(0.15f);
                music(null, 0.5f);
                G.music?.duck(0.7f, 3);
                play("boss_defeat", pos(null, e));
                later(1.35f, () => play("boss_sunk"));
            });
            Ctx.on("boss:foot", e =>
            {
                if (!active || dead || e.pos == Vector3.zero) return;
                float t = Time.time;
                if (t - footT < 0.06f) return;
                footT = t;
                float s = Mathf.Clamp01(e.amount);
                play("boss_step", e.pos, 0.35f + 0.65f * s, 0.9f + Ctx.random() * 0.2f);
            });
            Ctx.on("boss:impact", e =>
            {
                if (!active || e.pos == Vector3.zero) return;
                sawImpact = true;
                float s = Mathf.Clamp(e.amount, 0.2f, 1);
                if ((e.id ?? "").Contains("claw")) play("boss_slam", e.pos, s);
                else if (!dead) play("boss_step", e.pos, 1, 0.75f);
            });
            Ctx.on("boss:fx", e =>
            {
                if (!active) return;
                Vector3? p = e.pos != Vector3.zero ? e.pos : (Vector3?)null;
                if (e.id == "bonk" && !dead) play("boss_crash", p ?? pos("shellTop"), 0.7f);
                else if (e.id == "hatch") play("crablet_chitter", p ?? pos("hatch"));
            });
            Ctx.on("boss:crablet", e =>
            {
                if (!active || e.pos == Vector3.zero) return;
                if (e.phase == "spawn") play("crablet_chitter", e.pos);
                else play("crablet_pop", e.pos, 1, e.killed ? 1.1f : 0.85f);
            });
        }
    }
}
