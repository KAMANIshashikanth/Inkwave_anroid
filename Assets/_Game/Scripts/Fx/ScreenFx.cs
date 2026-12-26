// Port of src/fx/screenfx.js — screen FX: one full-screen composite pass after the grade (linear HDR, before tone
// mapping; Shaders/Post/ScreenFx.shader pass 0, inserted by World/StageGrade.cs) plus a GPU "lens ink" field: glossy
// metaball ink blobs on the camera lens that splat, drip and slide (pass 1, drawn into a half-float texture here).
//
// Effects (all event / state driven; idle cost = zero because the pass turns itself off):
//   lens ink splats (enemy hits, stepping in enemy ink, storm rain, sea water) · enemy-ink edge goo · low-HP heartbeat
//   vignette · hit chromatic kick + zoom punch · explosion / slam radial blur + shock ring + chroma pulse · swim speed
//   streaks + lens stretch + submerged ripple · super-jump charge glow, launch whiteout, flight streaks, landing punch ·
//   special aura · kill-confirm edge flash · spawn shimmer · charger focus tunnel + full-charge ring · splatted ink flood +
//   respawn iris reveal · GO pop · final-10 s urgency pulse · time's-up freeze.
// Respects settings.cameraShake for the intense ones (blur, chroma, punch, streaks, flash). Colours: G.teamColors are
// sRGB, the shader works in linear (three's THREE.Color values) — converted on the way in.
using System.Collections.Generic;
using Inkwave.World;
using UnityEngine;
using UnityEngine.Rendering;
using static Inkwave.Ctx;

namespace Inkwave
{
    public class ScreenFx
    {
        const float TAU = Mathf.PI * 2;
        static readonly Color SEA = new Color(0.06f, 0.34f, 0.62f), HOT = new Color(1.0f, 0.16f, 0.05f), WHITE = Color.white;
        static float easeOut(float t) => 1 - Mathf.Pow(1 - clamp(t, 0, 1), 3);
        static float easeInOut(float t) { t = clamp(t, 0, 1); return t < 0.5f ? 4 * t * t * t : 1 - Mathf.Pow(-2 * t + 2, 3) / 2; }
        uint _rs = 0x6C8E9CF5u;
        float rnd01() { _rs ^= _rs << 13; _rs ^= _rs >> 17; _rs ^= _rs << 5; return (_rs >> 8) * (1f / 16777216f); }
        float rnd(float a, float b) => a + rnd01() * (b - a);

        public static ScreenFx instance;
        public readonly Material mat;
        readonly LensInk lens;
        public Camera cam;
        float time;
        int taps;

        // effect state (all decays / springs run on the sim clock)
        class S
        {
            public float speed, stretch, punch, punchV, blast, blastT = 9, chroma, edgeInk, aura, auraPulse, heart, heartPh, hurt, urg, urgBase, swim, focus, chargePulse,
                shimmer, kill, flash, desat, sat = 1, satPop, flood, floodDrip, hole, floodT, jumpCharge, stepT, rainT, emergeT, dmgAcc, dmgT;
            public string floodMode, jumpPhase, lastForm = "kid";
            public bool wasJump, fullCharge;
            public Actor dmgAtk;
            public float lbT = -9; public Vector3 lbPos;
        }
        readonly S s = new S();
        float aspect = 16f / 9, landT = -9;
        bool inMatch;
        Actor local;
        // uniforms that events set directly (the rest are derived from the state each frame)
        Vector2 punchPos = new Vector2(0.5f, 0.5f), blastPos = new Vector2(0.5f, 0.5f);
        Color blastColor = new Color(1, 0.9f, 0.8f), floodCol, holeRim = WHITE;
        float floodClear;
        public bool enabled { get; private set; }
        public int lensParts => lens.parts.Count;

        public ScreenFx()
        {
            instance = this;
            var sh = Shader.Find("Hidden/Inkwave/ScreenFx");
            if (sh == null) Debug.LogWarning("[screenfx] shader missing");
            mat = new Material(sh != null ? sh : Shader.Find("Hidden/Inkwave/Grade")) { name = "inkwave-screenfx" };
            lens = new LensInk(mat);
            bind();
        }

        // ------------------------------------------------------------------ events
        static bool live()
        {
            var m = G.match;
            return m != null && !m.attract && G.mode == "match" && (m.state == "playing" || m.state == "intro" || m.state == "finish");
        }
        static bool isLocal(object o) => o is Actor a && a.isLocal && live();
        static Color lin(Color c) => c.linear;
        static Color teamColor(int team) => team >= 0 && team < 2 ? G.teamColors[team].linear : WHITE;

        void bind()
        {
            on("damage", e =>
            {
                if (!isLocal(e.victim) || e.amount <= 0) return;
                s.dmgAcc += e.amount; s.dmgAtk = (e.attacker as Actor) ?? s.dmgAtk;
                if (s.dmgT <= 0) s.dmgT = 0.06f;   // gather a burst (multi-pellet / DOT ticks) into one splat
                float k = clamp(e.amount / 60, 0.1f, 1);
                s.chroma = Mathf.Min(0.9f, s.chroma + 0.12f + k * 0.4f);
                if (e.amount >= 40) kickPunch(-0.005f - 0.008f * k);   // chip damage doesn't pump the whole frame
            });
            on("hit", e =>
            {
                if (!isLocal(e.attacker)) return;
                if (e.killed) { s.kill = 1; s.chroma = Mathf.Min(1, s.chroma + 0.3f); kickPunch(0.012f); }
            });
            on("splatted", e => { if (!live()) return; if (e.victim is Actor v && v.isLocal) startFlood(e.attacker as Actor, e.cause); });
            on("respawn", e => { if (isLocal(e.actor)) startReveal((Actor)e.actor); });
            on("superjump", e =>
            {
                if (!isLocal(e.actor)) return;
                if (e.phase == "charge") s.jumpPhase = "charge";
                else if (e.phase == "flight") { s.jumpPhase = "flight"; s.flash = 0.5f; s.chroma = Mathf.Min(1.2f, s.chroma + 0.6f); kickPunch(-0.04f); }   // capped: the launch geyser must stay visible
            });
            on("superjump:land", e => { if (isLocal(e.actor)) land((Actor)e.actor); });
            on("special:use", e =>
            {
                if (!isLocal(e.actor)) return;
                s.auraPulse = 1;
                s.chroma = Mathf.Min(1, s.chroma + 0.25f);
                if (e.id == "storm") s.aura = Mathf.Max(s.aura, 0.9f);
            });
            // explosions: typed events, otherwise the positional 'shake' requests (bombs, slams). (Ev.pos is a struct: a
            // shake without a position arrives as the origin.)
            on("shake", e => { if (e.pos != Vector3.zero) blast(e.pos, e.amount, null); });
            on("bomb:explode", e => blast(e.pos, 0.6f, e.team >= 0 && e.team < 2 ? teamColor(e.team) : (Color?)null));
            on("special:slam", e =>
            {
                var a = e.actor as Actor;
                blast(e.pos, 1.0f, a != null ? teamColor(a.team) : (Color?)null);
                // your own slam: you expect it — keep the punch, soften the blur / glow so the payoff stays readable
                if (a != null && a.isLocal) { s.blast *= 0.55f; s.chroma *= 0.7f; }
            });
            on("match:state", e =>
            {
                var m = e.match as Match;
                if (m == null || m.attract) return;
                if (e.state == "intro") reset();
                if (e.state == "playing") { s.satPop = 1; s.chroma = Mathf.Min(1, s.chroma + 0.35f); kickPunch(0.015f); }
                if (e.state == "judge" || e.state == "results") { s.floodMode = s.flood > 0 ? "fadeout" : null; s.floodT = 0; lens.clear(); }
            });
            // enemy ink landing right next to the lens (shots splashing a wall beside you) flicks a few droplets onto it
            on("weapon:impact", e =>
            {
                if (!live() || e.kind == "roll") return;
                var me = G.match?.local; var c = camera;
                if (me == null || !me.alive || e.team == me.team || c == null) return;
                float d2 = (G.camPos - e.pos).sqrMagnitude;
                if (d2 > 2.4f * 2.4f) return;
                var vp = c.WorldToViewportPoint(ThreeSpace.toUnity(e.pos));
                if (vp.z <= 0) return;
                float u = Mathf.Min(0.97f, Mathf.Max(0.03f, vp.x)), v = Mathf.Min(0.97f, Mathf.Max(0.05f, vp.y));
                int n = d2 < 1.2f ? 3 : 1 + (rnd01() < 0.5f ? 1 : 0);
                for (int i = 0; i < n; i++) lens.droplet(LensInk.CH_ENEMY, clamp(u + rnd(-0.06f, 0.06f), 0.02f, 0.98f), clamp(v + rnd(-0.06f, 0.06f), 0.04f, 0.97f), rnd(0.008f, 0.02f), rnd(0.1f, 0.35f), rnd(0.5f, 1.0f));
            });
            on("match:count", e =>
            {
                if (!live()) return;
                s.urg = 1;
                s.urgBase = clamp((11 - e.n) / 10f, 0, 1) * 0.35f;
            });
        }

        Camera camera => cam != null ? cam : Camera.main;
        void kickPunch(float v) { s.punchV += v * 22; }

        void blast(Vector3 pos, float amount, Color? color)
        {
            if (!live()) return;
            bool same = time - s.lbT < 0.05f && Mathf.Abs(s.lbPos.x - pos.x) + Mathf.Abs(s.lbPos.y - pos.y) + Mathf.Abs(s.lbPos.z - pos.z) < 0.8f;
            if (same) { if (color.HasValue) blastColor = Color.Lerp(color.Value, WHITE, 0.35f); return; }
            s.lbT = time; s.lbPos = pos;
            var c = camera;
            if (c == null) return;
            float d = Vector3.Distance(G.camPos, pos);
            float k = amount * clamp(1 - (d - 3) / 24, 0, 1);
            if (k < 0.04f) return;
            var vp = c.WorldToViewportPoint(ThreeSpace.toUnity(pos));
            float nx = vp.x * 2 - 1, ny = vp.y * 2 - 1;
            bool onScreen = vp.z > 0 && Mathf.Abs(nx) < 1.25f && Mathf.Abs(ny) < 1.25f;
            if (onScreen)
            {
                blastPos = new Vector2(vp.x, vp.y);
                s.blast = Mathf.Min(1.2f, Mathf.Max(s.blast, k * 1.1f));
                s.blastT = 0;
                blastColor = Color.Lerp(color ?? WHITE, WHITE, 0.35f);
                punchPos = blastPos;
            }
            s.chroma = Mathf.Min(1.3f, s.chroma + k * 0.9f);
            kickPunch(0.02f * k);
        }

        void startFlood(Actor attacker, string cause)
        {
            var col = cause == "water" ? SEA : attacker != null ? teamColor(attacker.team) : teamColor(local != null ? local.enemyTeam : 1);
            floodCol = col;
            floodClear = cause == "water" ? 1 : 0;
            s.floodMode = "in"; s.floodT = 0; s.hole = 0;
            s.jumpPhase = null;
            s.chroma = Mathf.Min(1.4f, s.chroma + 0.9f);
            kickPunch(-0.03f);
            if (cause == "water")
                for (int i = 0; i < 34; i++) lens.droplet(LensInk.CH_WATER, rnd01(), rnd(0.05f, 1.0f), rnd(0.01f, 0.034f), rnd(0.3f, 1.2f), rnd(1.8f, 3.6f));
        }

        void startReveal(Actor actor)
        {
            var col = teamColor(actor.team);
            floodCol = col; floodClear = 0;
            holeRim = Color.Lerp(col, WHITE, 0.55f) * 1.6f;
            s.flood = 1; s.floodMode = "reveal"; s.floodT = 0; s.hole = 0.0001f;
            s.floodDrip = 0.05f;
            lens.clear();
            s.desat = Mathf.Min(s.desat, 0.3f);
            s.shimmer = 1;
        }

        void land(Actor actor)
        {
            if (time - landT < 0.3f) return;   // typed event + state-transition fallback can both fire
            landT = time;
            s.jumpPhase = null;
            punchPos = new Vector2(0.5f, 0.3f);
            blastPos = new Vector2(0.5f, 0.18f);
            blastColor = Color.Lerp(teamColor(actor.team), WHITE, 0.3f);
            s.blast = Mathf.Max(s.blast, 0.75f); s.blastT = 0;
            s.chroma = Mathf.Min(1.3f, s.chroma + 0.7f);
            kickPunch(0.045f);
            s.flash = Mathf.Max(s.flash, 0.35f);
        }

        // lens splat for a damage burst, placed on the screen edge toward the attacker (never over the player character)
        void damageSplat(float amount, Actor attacker)
        {
            var c = camera; float a = aspect;
            float k = clamp(amount / 70, 0.18f, 1.2f);
            float? ang = null;
            if (attacker != null && c != null)
            {
                var vp = c.WorldToViewportPoint(ThreeSpace.toUnity(attacker.pos + Vector3.up));
                float dx = vp.x * 2 - 1, dy = vp.y * 2 - 1;
                bool behind = vp.z <= 0;
                if (behind) { dx = -dx; dy = -dy; }
                if (!behind && Mathf.Abs(dx) < 1 && Mathf.Abs(dy) < 1) ang = (dx >= 0 ? 0 : Mathf.PI) + rnd(-0.35f, 0.35f);
                else ang = Mathf.Atan2(dy, dx * a);
            }
            float A = ang ?? rnd01() * TAU;
            int n = k > 0.7f ? 2 : 1;
            for (int i = 0; i < n; i++)
            {
                float aa = A + (i > 0 ? rnd(-0.7f, 0.7f) : rnd(-0.18f, 0.18f));
                float size = (0.045f + 0.05f * k) * (i > 0 ? 0.6f : 1) * rnd(0.85f, 1.15f);
                var p = edgePoint(aa, size * rnd(0.2f, 0.9f));
                lens.splat(LensInk.CH_ENEMY, p.x, p.y, size, a, 6 + (int)(rnd01() * 4), 5 + (int)(rnd01() * 5), 1.5f + k * 0.9f);
            }
        }

        // point on the screen border along a direction from the centre (uv, y up), pulled `inset` (height units) inward,
        // kept off the player character (bottom centre) and away from the crosshair
        Vector2 edgePoint(float ang, float inset)
        {
            float a = aspect;
            float cx = Mathf.Cos(ang), cy = Mathf.Sin(ang);
            float t = Mathf.Min((a / 2) / Mathf.Max(1e-3f, Mathf.Abs(cx)), 0.5f / Mathf.Max(1e-3f, Mathf.Abs(cy)));
            float x = a / 2 + cx * t, y = 0.5f + cy * t;
            x -= Mathf.Sign(cx) * inset * (Mathf.Abs(cx) > 0.25f ? 1 : 0.3f);
            y -= Mathf.Sign(cy) * inset * (Mathf.Abs(cy) > 0.25f ? 1 : 0.3f);
            float u = x / a, v = y;
            if (v < 0.5f && Mathf.Abs(u - 0.5f) < 0.2f) { float sg = u - 0.5f != 0 ? Mathf.Sign(u - 0.5f) : (rnd01() < 0.5f ? -1 : 1); u = 0.5f + sg * rnd(0.22f, 0.3f); }
            return new Vector2(clamp(u, 0.02f, 0.98f), clamp(v, 0.03f, 0.97f));
        }

        public void reset()
        {
            lens.clear();
            s.speed = s.stretch = s.punch = s.punchV = s.blast = s.chroma = s.edgeInk = s.aura = s.auraPulse = s.heart = s.hurt = s.urg = s.urgBase = s.swim = s.focus = 0;
            s.shimmer = s.kill = s.flash = s.desat = s.satPop = s.flood = s.floodDrip = s.hole = s.dmgAcc = s.dmgT = 0;
            s.sat = 1; s.floodMode = null; s.jumpPhase = null;
        }

        // ------------------------------------------------------------------ per frame (every frame, paused or not)
        public void update(float dt)
        {
            var m = G.match;
            bool nowIn = m != null && !m.attract && G.mode == "match";
            bool paused = m != null && m.paused;
            if (!nowIn && inMatch) reset();
            inMatch = nowIn;
            local = nowIn ? m.local : null;
            float sdt = paused ? 0 : dt;
            time += sdt;

            var c = camera;
            int W = c != null ? c.pixelWidth : Screen.width, H = c != null ? c.pixelHeight : Screen.height;
            aspect = W / (float)Mathf.Max(1, H);
            float qp = G.quality != null ? G.quality.particles : 1;
            taps = qp >= 1 ? 8 : qp >= 0.7f ? 6 : 5;
            lens.resize(W, H, qp >= 1 ? 1 / 3f : 1 / 4f);

            float I = clamp(G.settings?.cameraShake ?? 1, 0, 1);

            if (nowIn && !paused) sim(sdt, m, local);
            else if (!nowIn) decayAll(dt);

            // ---- uniforms
            mat.SetVector("uRes", new Vector4(W, H, 0, 0));
            mat.SetFloat("uAspect", aspect);
            mat.SetFloat("uTime", time);
            mat.SetFloat("uTaps", taps);
            mat.SetFloat("uSpeed", s.speed * I);
            mat.SetFloat("uStretch", s.stretch * I);
            mat.SetFloat("uPunch", clamp(s.punch, -0.08f, 0.08f) * I);
            mat.SetVector("uPunchPos", punchPos);
            mat.SetFloat("uBlast", s.blast * I);
            mat.SetVector("uBlastPos", blastPos);
            mat.SetFloat("uBlastRing", easeOut(s.blastT / 0.55f) * 0.9f);
            mat.SetVector("uBlastColor", rgb(blastColor));
            mat.SetFloat("uChroma", Mathf.Min(1.5f, s.chroma) * I);
            mat.SetFloat("uHurt", s.hurt);
            mat.SetFloat("uFocus", s.focus);
            mat.SetFloat("uDesat", s.desat);
            mat.SetFloat("uSat", s.sat + s.satPop * 0.28f);
            mat.SetVector("uFlood", new Vector4(floodCol.r, floodCol.g, floodCol.b, s.flood));
            mat.SetFloat("uFloodDrip", s.floodDrip);
            mat.SetFloat("uFloodClear", floodClear);
            mat.SetFloat("uHole", s.hole);
            mat.SetVector("uHoleRim", rgb(holeRim));
            mat.SetVector("uFlash", new Vector4(1, 1, 1, s.flash * (0.3f + 0.7f * I)));
            mat.SetVector("uUrgency", new Vector4(HOT.r, HOT.g, HOT.b, s.urg));
            Color own = local != null ? teamColor(local.team) : WHITE, enemy = local != null ? teamColor(local.enemyTeam) : WHITE;
            var heartC = Color.Lerp(enemy, new Color(0.55f, 0.0f, 0.04f), 0.55f);
            mat.SetVector("uLensColA", rgb(enemy)); mat.SetVector("uLensColB", rgb(own));
            mat.SetVector("uEdgeInk", new Vector4(enemy.r, enemy.g, enemy.b, s.edgeInk));
            mat.SetVector("uHeart", new Vector4(heartC.r, heartC.g, heartC.b, s.heart));
            mat.SetVector("uAura", new Vector4(own.r * 1.6f, own.g * 1.6f, own.b * 1.6f, s.aura * (0.55f + 0.45f * I)));
            mat.SetVector("uSwim", new Vector4(own.r, own.g, own.b, s.swim));
            var st = Color.Lerp(own, WHITE, 0.6f);
            mat.SetVector("uSpeedTint", rgb(st));
            mat.SetVector("uKill", new Vector4(own.r * 1.3f, own.g * 1.3f, own.b * 1.3f, s.kill * (0.5f + 0.5f * I)));
            mat.SetVector("uShimmer", new Vector4(own.r + 0.3f, own.g + 0.3f, own.b + 0.3f, s.shimmer));
            mat.SetVector("uCharge", new Vector4(own.r + 0.5f, own.g + 0.5f, own.b + 0.5f, s.chargePulse * I));

            // ---- lens field
            bool lensOn = lens.parts.Count > 0;
            mat.SetFloat("uLensOn", lensOn ? 1 : 0);
            if (lensOn) lens.render(aspect);

            // ---- enable the pass only when something is visible (idle = zero cost)
            enabled = lensOn || s.speed > 0.002f || s.stretch > 0.0005f || Mathf.Abs(s.punch) > 0.0004f || s.blast > 0.002f || s.chroma > 0.004f ||
                s.edgeInk > 0.002f || s.aura > 0.002f || s.heart > 0.002f || s.hurt > 0.002f || s.urg > 0.002f || s.swim > 0.002f || s.focus > 0.002f ||
                s.chargePulse > 0.002f || s.shimmer > 0.002f || s.kill > 0.002f || s.flash > 0.002f || s.desat > 0.002f || Mathf.Abs(s.sat - 1) > 0.002f ||
                s.satPop > 0.002f || s.flood > 0.001f;
            StageGrade.screenFx = enabled ? mat : null;
        }
        static Vector4 rgb(Color c) => new Vector4(c.r, c.g, c.b, 1);

        void decayAll(float dt)
        {
            float k = Mathf.Exp(-dt * 6);
            s.speed = z(s.speed * k); s.stretch = z(s.stretch * k); s.blast = z(s.blast * k); s.chroma = z(s.chroma * k); s.edgeInk = z(s.edgeInk * k);
            s.aura = z(s.aura * k); s.auraPulse = z(s.auraPulse * k); s.heart = z(s.heart * k); s.hurt = z(s.hurt * k); s.urg = z(s.urg * k); s.swim = z(s.swim * k);
            s.focus = z(s.focus * k); s.chargePulse = z(s.chargePulse * k); s.shimmer = z(s.shimmer * k); s.kill = z(s.kill * k); s.flash = z(s.flash * k);
            s.desat = z(s.desat * k); s.satPop = z(s.satPop * k); s.flood = z(s.flood * k);
            s.punch *= k; s.punchV = 0; s.sat = damp(s.sat, 1, 6, dt); s.hole = 0; s.floodMode = null;
            lens.update(dt, aspect, this);
        }
        static float z(float v) => v < 0.001f ? 0 : v;

        void sim(float dt, Match m, Actor a)
        {
            bool alive = a != null && a.alive;
            string state = m != null ? m.state : "playing";

            // --- damage bursts → lens splats
            if (s.dmgT > 0) { s.dmgT -= dt; if (s.dmgT <= 0) { if (s.dmgAcc > 0 && alive) damageSplat(s.dmgAcc, s.dmgAtk); s.dmgAcc = 0; s.dmgAtk = null; } }

            // --- speed (swimming fast) + super jump flight
            float hs = alive ? Mathf.Sqrt(a.vel.x * a.vel.x + a.vel.z * a.vel.z) : 0;
            string form = alive ? a.anim.form ?? "kid" : "kid";
            bool swimming = form == "swim" || form == "climb";
            float speedT = swimming ? clamp((hs - 6.5f) / 5.3f, 0, 1) * 0.55f : 0;
            float stretchT = swimming ? clamp((hs - 7) / 4.8f, 0, 1) * 0.045f : 0;
            var sj = alive ? a.superJumpState : null;
            if (sj != null && sj.phase == "flight")
            {
                float kk = clamp(sj.t / (sj.dur > 0 ? sj.dur : 1.2f), 0, 1);
                speedT = 0.55f + 0.45f * Mathf.Abs(Mathf.Cos(kk * Mathf.PI));   // fast launch, float at the apex, dive
                stretchT = 0.06f * (0.4f + 0.6f * Mathf.Abs(Mathf.Cos(kk * Mathf.PI)));
            }
            s.speed = damp(s.speed, speedT, speedT > s.speed ? 5 : 3, dt);
            s.stretch = damp(s.stretch, stretchT, 4, dt);
            // detect the super-jump landing if the typed event isn't emitted
            bool wasFlight = s.wasJump;
            s.wasJump = sj != null && sj.phase == "flight";
            if (wasFlight && !s.wasJump && alive) land(a);
            // charge glow
            if (sj != null && sj.phase == "charge") s.jumpCharge = Mathf.Min(1, s.jumpCharge + dt / 0.75f); else s.jumpCharge = Mathf.Max(0, s.jumpCharge - dt * 3);

            // --- swim tint
            s.swim = damp(s.swim, alive && form == "swim" ? 1 : 0, 7, dt);
            // emerging from ink with speed → a few own-ink droplets on the lower lens
            if (alive && s.lastForm == "swim" && form != "swim" && form != "climb" && (hs > 7 || a.vel.y > 4) && s.emergeT <= 0)
            {
                s.emergeT = 0.6f;
                int n = 2 + (int)(rnd01() * 3);
                for (int i = 0; i < n; i++) { float side = rnd01() < 0.5f ? rnd(0.04f, 0.3f) : rnd(0.7f, 0.96f); lens.droplet(LensInk.CH_OWN, side, rnd(0.03f, 0.22f), rnd(0.008f, 0.016f), rnd(0.05f, 0.2f), rnd(0.45f, 0.8f)); }
            }
            s.emergeT -= dt;
            s.lastForm = form;

            // --- enemy ink underfoot: edge goo + splashes on the lower lens when walking through it
            bool inEnemy = alive && a.onEnemy;
            s.edgeInk = damp(s.edgeInk, inEnemy ? 1 : 0, inEnemy ? 9 : 3, dt);
            if (inEnemy && hs > 0.8f)
            {
                s.stepT -= dt * (0.6f + hs / 3);
                if (s.stepT <= 0)
                {
                    s.stepT = rnd(0.22f, 0.4f);
                    float side = rnd01() < 0.5f ? rnd(0.03f, 0.34f) : rnd(0.66f, 0.97f);
                    lens.droplet(LensInk.CH_ENEMY, side, rnd(0.02f, 0.14f), rnd(0.012f, 0.024f), rnd(0.1f, 0.4f), rnd(0.6f, 1.1f));
                }
            }

            // --- storm rain on the lens
            var clouds = G.projectiles?.cloudList;
            if (alive && clouds != null && clouds.Count > 0)
            {
                foreach (var cl in clouds)
                {
                    if (cl.group == null) continue;
                    var p = cl.group.localPosition;
                    float dx = p.x - a.pos.x, dz = p.z - a.pos.z;
                    if (dx * dx + dz * dz < 3.6f * 3.6f && cl.t < cl.dur)
                    {
                        s.rainT -= dt;
                        if (s.rainT <= 0)
                        {
                            s.rainT = rnd(0.05f, 0.12f);
                            int ch = cl.team == a.team ? LensInk.CH_OWN : LensInk.CH_ENEMY;
                            float u = rnd01(), v = rnd(0.15f, 1.0f);
                            if (Mathf.Abs(u - 0.5f) < 0.16f && Mathf.Abs(v - 0.5f) < 0.2f) u += 0.3f * (u - 0.5f != 0 ? Mathf.Sign(u - 0.5f) : 1);
                            lens.droplet(ch, clamp(u, 0.02f, 0.98f), v, rnd(0.008f, 0.02f), rnd(0.02f, 0.2f), rnd(0.5f, 1.1f));
                        }
                        break;
                    }
                }
            }

            // --- low HP heartbeat (lub-dub, faster when lower)
            float hp = alive ? clamp(a.hp / 100, 0, 1) : 1;
            float lowK = alive ? clamp((0.5f - hp) / 0.38f, 0, 1) : 0;
            s.hurt = damp(s.hurt, lowK, 4, dt);
            if (lowK > 0)
            {
                float bpm = 80 + 70 * lowK;
                s.heartPh = (s.heartPh + dt * bpm / 60) % 1;
                float p = s.heartPh;
                float beat = Mathf.Exp(-Mathf.Pow((p - 0.04f) / 0.05f, 2)) + 0.7f * Mathf.Exp(-Mathf.Pow((p - 0.24f) / 0.055f, 2));
                s.heart = lowK * beat;
            }
            else s.heart = damp(s.heart, 0, 6, dt);

            // --- special aura (active special) + super-jump charge build-up
            bool special = alive && a.specialActive != null;
            s.auraPulse = Mathf.Max(0, s.auraPulse - dt * 1.4f);
            float auraT = Mathf.Max(special ? 0.75f : 0, Mathf.Max(s.jumpCharge * 0.9f, s.auraPulse * 0.9f));
            s.aura = damp(s.aura, auraT, auraT > s.aura ? 10 : 2.5f, dt);

            // --- charger focus tunnel: the edges dim while charging; at full charge a bright ring closes in from the edges
            var wr = alive ? a.weaponRunner : null;
            float charge = wr != null && wr.charging ? wr.charge : 0;
            s.focus = damp(s.focus, charge > 0 ? 0.25f + 0.75f * charge : 0, 8, dt);
            if (charge >= 0.999f && !s.fullCharge) { s.fullCharge = true; s.chargePulse = 1; }
            if (charge < 0.999f) s.fullCharge = false;
            s.chargePulse = Mathf.Max(0, s.chargePulse - dt * 2.4f);

            // --- spawn shimmer (invulnerability window after a respawn)
            s.shimmer = damp(s.shimmer, alive && a.invuln > 0 && state == "playing" ? 0.7f : 0, 5, dt);

            // --- final 10 s urgency: pulses decay toward a baseline that rises with the count
            s.urg = Mathf.Max(state == "playing" && m != null && m.time <= 10.2f ? s.urgBase : 0, s.urg - dt * 1.6f);
            if (state != "playing") s.urgBase = 0;

            // --- time's up freeze / judge
            float desatT = state == "finish" ? 0.45f : s.floodMode != null && s.floodMode != "reveal" && s.floodMode != "fadeout" ? 0.62f : 0;
            s.desat = damp(s.desat, desatT, 5, dt);
            s.sat = damp(s.sat, state == "finish" ? 0.92f : 1, 4, dt);
            s.satPop = Mathf.Max(0, s.satPop - dt * 2.2f);

            // --- one-shots decay
            s.kill = Mathf.Max(0, s.kill - dt * 2.4f);
            s.flash = Mathf.Max(0, s.flash - dt * (s.flash > 0.6f ? 4.5f : 2.6f));
            s.chroma = Mathf.Max(0, s.chroma - dt * 3.2f);
            s.blast = Mathf.Max(0, s.blast - dt * 2.4f);
            s.blastT += dt;
            // punch spring: critically damped (no overshoot wobble), sub-stepped so it's stable at any frame rate
            float wP = 16; int nP = Mathf.Max(1, Mathf.CeilToInt(wP * dt / 0.12f)); float hP = dt / nP;
            for (int i = 0; i < nP; i++) { s.punchV += (-wP * wP * s.punch - 2 * wP * s.punchV) * hP; s.punch += s.punchV * hP; }
            if (s.jumpCharge > 0) s.punch = lerp(s.punch, -0.012f * s.jumpCharge, 0.2f);

            // --- splatted flood / respawn reveal sequencer
            simFlood(dt);

            // --- lens drops
            lens.update(dt, aspect, this);
        }

        void simFlood(float dt)
        {
            if (s.floodMode == null) { s.flood = Mathf.Max(0, s.flood - dt * 2); s.hole = 0; return; }
            s.floodT += dt;
            float t = s.floodT;
            if (s.floodMode == "in")
            {
                // surge to full cover, hold, recede to a heavy dripping frame while spectating
                if (t < 0.24f) s.flood = easeInOut(t / 0.24f);
                else if (t < 0.5f) s.flood = 1;
                else s.flood = lerp(1, 0.17f, easeOut((t - 0.5f) / 0.8f));
                s.floodDrip = Mathf.Min(0.4f, t < 0.5f ? 0.05f : 0.05f + (t - 0.5f) * 0.08f);
            }
            else if (s.floodMode == "reveal")
            {
                // own-colour ink covers everything, then an iris opens from the centre with a bright rim
                s.flood = 1;
                s.floodDrip = 0.05f;
                float k = clamp((t - 0.1f) / 0.72f, 0, 1);
                s.hole = t < 0.1f ? 0.0001f : (Mathf.Pow(k, 1.7f) * 0.75f + easeOut(k) * 0.25f) * 1.32f;
                if (t > 0.86f) { s.floodMode = null; s.flood = 0; s.hole = 0; }
            }
            else if (s.floodMode == "fadeout")
            {
                s.flood = Mathf.Max(0, s.flood - dt * 2.5f);
                if (s.flood <= 0) s.floodMode = null;
            }
        }

        public string stats() => $"enabled {enabled} lens {lens.parts.Count}";

        // ------------------------------------------------------------------ lens ink field (screenfx.js LensInk)
        class LensInk
        {
            public const int CH_ENEMY = 0, CH_OWN = 1, CH_WATER = 2;
            const int MAXS = 220;   // sprite capacity (drops + trails)
            public class Part { public string kind; public int ch; public float x, y, r, rx, ry, rot, I0, I, life, stick, pop, grow, age, vx, vy, trailT, hold, mass = 1, seed; public bool slide; }
            public readonly List<Part> parts = new List<Part>();
            readonly Stack<Part> pool = new Stack<Part>();
            readonly Material mat;
            RenderTexture rt;
            readonly Mesh mesh;
            readonly float[] v;
            const int FPV = 3 + 8;
            readonly CommandBuffer cmd = new CommandBuffer { name = "Inkwave Lens Ink" };
            uint _rs = 0x1B873593u;
            float rnd01() { _rs ^= _rs << 13; _rs ^= _rs >> 17; _rs ^= _rs << 5; return (_rs >> 8) * (1f / 16777216f); }
            float rnd(float a, float b) => a + rnd01() * (b - a);

            public LensInk(Material mat)
            {
                this.mat = mat;
                mesh = new Mesh { name = "LensInk" };
                mesh.MarkDynamic();
                mesh.SetVertexBufferParams(MAXS * 4,
                    new VertexAttributeDescriptor(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 4),
                    new VertexAttributeDescriptor(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4));
                var idx = new ushort[MAXS * 6];
                for (int i = 0; i < MAXS; i++) { int b = i * 4, o = i * 6; idx[o] = (ushort)b; idx[o + 1] = (ushort)(b + 1); idx[o + 2] = (ushort)(b + 2); idx[o + 3] = (ushort)b; idx[o + 4] = (ushort)(b + 2); idx[o + 5] = (ushort)(b + 3); }
                mesh.SetIndexBufferParams(MAXS * 6, IndexFormat.UInt16);
                mesh.SetIndexBufferData(idx, 0, 0, idx.Length);
                mesh.subMeshCount = 1;
                mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 100);
                v = new float[MAXS * 4 * FPV];
                for (int i = 0; i < MAXS; i++)
                    for (int c = 0; c < 4; c++) { int o = (i * 4 + c) * FPV; v[o] = (c == 0 || c == 3) ? -1 : 1; v[o + 1] = c < 2 ? -1 : 1; }
                resize(256, 144, 1);
            }

            public void resize(int w, int h, float scale)
            {
                int W = Mathf.Max(64, Mathf.RoundToInt(w * scale)), H = Mathf.Max(36, Mathf.RoundToInt(h * scale));
                if (rt != null && rt.width == W && rt.height == H) return;
                if (rt != null) { rt.Release(); Object.Destroy(rt); }
                rt = new RenderTexture(W, H, 0, RenderTextureFormat.ARGBHalf) { name = "LensInk", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
                rt.Create();
                mat.SetTexture("_LensTex", rt);
                mat.SetVector("uLensTexel", new Vector4(1f / W, 1f / H, 0, 0));
            }

            Part make()
            {
                if (parts.Count >= MAXS)
                {
                    // recycle the weakest / oldest trail first
                    int k = -1; float best = float.MaxValue;
                    for (int i = 0; i < parts.Count; i++) { var q = parts[i]; float sc = q.kind == "trail" ? q.I : q.I + 10; if (sc < best) { best = sc; k = i; } }
                    var old = parts[k]; parts.RemoveAt(k); pool.Push(old);
                }
                var p = pool.Count > 0 ? pool.Pop() : new Part();
                p.vx = 0; p.vy = 0; p.rot = 0; p.age = 0; p.slide = false; p.trailT = 0; p.hold = 0; p.pop = 1; p.grow = 0; p.mass = 1; p.seed = rnd01() * 100;
                parts.Add(p);
                return p;
            }

            Part add(string kind, int ch, float x, float y, float r, float? rx = null, float? ry = null, float rot = 0, float I = 1, float life = 1.5f, float stick = 99, float pop = 0.09f)
            {
                var p = make();
                p.kind = kind; p.ch = ch; p.x = x; p.y = y; p.r = r; p.rx = rx ?? r; p.ry = ry ?? r; p.rot = rot; p.I0 = p.I = I;
                p.life = life; p.stick = stick; p.pop = pop; p.grow = pop > 0 ? 0 : 1;
                return p;
            }

            // One ink splat: a lumpy core, a few fat bulb-tipped arms of uneven length, flung satellite droplets. The heavy
            // parts slide down after a moment and leave a thin film trail; everything soaks away.
            public void splat(int ch, float cx, float cy, float size, float aspect, int arms = 6, int sats = 6, float life = 2.1f)
            {
                float rot0 = rnd01() * TAU;
                Vector2 P(float x, float y, float a, float d) => new Vector2(x + Mathf.Cos(a) * d / aspect, y + Mathf.Sin(a) * d);
                var core = add("drop", ch, cx, cy, size * 0.92f, I: 1.4f, life: life * rnd(0.95f, 1.15f), stick: rnd(0.25f, 0.55f));
                core.mass = 1;
                // lumps make the core silhouette irregular
                int nl = 3 + (rnd01() < 0.5f ? 1 : 0);
                for (int i = 0; i < nl; i++)
                {
                    float a = rot0 + ((float)i / nl) * TAU + rnd(-0.5f, 0.5f);
                    var q = P(cx, cy, a, size * rnd(0.3f, 0.55f));
                    var l = add("drop", ch, q.x, q.y, size * rnd(0.5f, 0.72f), I: 1.25f, life: life * rnd(0.75f, 1.0f), stick: rnd(0.5f, 1.2f));
                    l.mass = 0.6f;
                }
                // arms: fat necks (elongated metaballs) ending in bulbs; some stubby, one or two long
                for (int i = 0; i < arms; i++)
                {
                    float a = rot0 + ((i + rnd(-0.3f, 0.3f)) / arms) * TAU;
                    bool longArm = rnd01() < 0.3f;
                    float L = size * (longArm ? rnd(1.35f, 1.8f) : rnd(0.85f, 1.2f));
                    var nq = P(cx, cy, a, L * 0.5f);
                    add("arm", ch, nq.x, nq.y, size * 0.3f, rx: size * rnd(0.2f, 0.3f) * (longArm ? 0.8f : 1), ry: L * 0.5f, rot: a - Mathf.PI / 2, I: 1.3f, life: life * rnd(0.6f, 0.85f));
                    var bq = P(cx, cy, a, L);
                    var b = add("drop", ch, bq.x, bq.y, size * (longArm ? rnd(0.26f, 0.34f) : rnd(0.3f, 0.42f)), I: 1.35f, life: life * rnd(0.7f, 1.0f), stick: rnd(0.4f, 1.1f));
                    b.mass = 0.4f;
                }
                // satellites flung outward (a few stretched along their flight direction)
                for (int i = 0; i < sats; i++)
                {
                    float a = rnd01() * TAU, d = size * rnd(1.45f, 2.5f);
                    float sr = size * rnd(0.07f, 0.16f);
                    var q = P(cx, cy, a, d);
                    bool stretched = rnd01() < 0.4f;
                    add("sat", ch, q.x, q.y, sr, rx: sr * (stretched ? 0.7f : 1), ry: sr * (stretched ? 1.9f : 1), rot: a - Mathf.PI / 2, I: 1.3f, life: rnd(0.5f, 1.3f), pop: 0.05f);
                }
            }

            // small single droplet (rain, stepping splashes, emerging from ink)
            public Part droplet(int ch, float x, float y, float r, float slide = 0.25f, float life = 1.1f)
            {
                var d = add("drop", ch, x, y, r, I: 1.3f, life: life, stick: slide, pop: 0.05f);
                d.mass = 0.3f;
                return d;
            }

            public void clear() { while (parts.Count > 0) { pool.Push(parts[parts.Count - 1]); parts.RemoveAt(parts.Count - 1); } }

            public void update(float dt, float aspect, ScreenFx owner)
            {
                for (int i = parts.Count - 1; i >= 0; i--)
                {
                    var p = parts[i];
                    p.age += dt;
                    if (p.grow < 1) p.grow = Mathf.Min(1, p.grow + dt / Mathf.Max(0.01f, p.pop));
                    // fade out after life (the metaball shrinks through the threshold → reads as ink evaporating / soaking away)
                    float fade = p.age > p.life ? 1 - (p.age - p.life) / (p.kind == "trail" ? 0.9f : 0.55f) : 1;
                    if (p.kind == "trail") p.I = p.I0 * clamp(1 - p.age / p.life, 0, 1);
                    else p.I = p.I0 * clamp(fade, 0, 1);
                    if (p.I <= 0.01f) { parts.RemoveAt(i); pool.Push(p); continue; }
                    if (p.kind == "drop")
                    {
                        if (!p.slide && p.age > p.stick && p.r > 0.012f) p.slide = true;
                        if (p.slide)
                        {
                            // stick-slip: heavy drops run, pause, run; light ones creep
                            p.hold -= dt;
                            if (p.hold <= 0 && rnd01() < dt * 0.45f) p.hold = rnd(0.06f, 0.22f);
                            float g = p.hold > 0 ? 0 : 1.05f * (p.r / 0.05f) * (0.55f + 0.45f * p.mass);
                            p.vy -= g * dt;
                            p.vy *= Mathf.Exp(-dt * (p.hold > 0 ? 12 : 2.1f));
                            p.vx = Mathf.Sin(p.age * 2.3f + p.seed) * 0.006f + Mathf.Sin(p.age * 6.1f + p.seed * 2) * 0.003f;
                            float dx = p.vx * dt, dy = p.vy * dt;
                            p.x += dx; p.y += dy;
                            float sp = -p.vy;
                            // leave a thin film trail (one sprite per ~0.6 radius travelled) and lose mass
                            p.trailT += Mathf.Sqrt(dx * aspect * dx * aspect + dy * dy);
                            if (p.trailT > p.r * 0.55f)
                            {
                                p.trailT = 0;
                                add("trail", p.ch, p.x, p.y + p.r * 0.45f, p.r * 0.55f, rx: p.r * 0.42f, ry: p.r * 0.72f, I: 0.5f, life: 1.2f, pop: 0);
                                p.r *= 0.965f;
                                // (the add may have recycled a part: find p again by reference on the next pass)
                                i = Mathf.Min(i, parts.Count - 1);
                            }
                            p.ry = p.r * (1 + Mathf.Min(0.9f, sp * 9)); p.rx = p.r * (1 - Mathf.Min(0.25f, sp * 2.5f));
                            if (p.r < 0.01f) { p.slide = false; p.life = Mathf.Min(p.life, p.age + 0.2f); }
                        }
                        else { p.rx = p.ry = p.r; }
                        if (p.y < -0.1f) { int k = parts.IndexOf(p); if (k >= 0) { parts.RemoveAt(k); pool.Push(p); } i = Mathf.Min(i, parts.Count); continue; }
                    }
                }
            }

            public void render(float aspect)
            {
                int n = Mathf.Min(parts.Count, MAXS);
                for (int i = 0; i < n; i++)
                {
                    var p = parts[i];
                    float g = p.grow < 1 ? 0.35f + 0.65f * easeOut(p.grow) * (1 + 0.12f * Mathf.Sin(p.grow * Mathf.PI)) : 1;
                    int o = i * 4 * FPV;
                    for (int c = 0; c < 4; c++, o += FPV)
                    {
                        v[o + 3] = p.x; v[o + 4] = p.y; v[o + 5] = p.rx * g; v[o + 6] = p.ry * g;
                        v[o + 7] = p.rot; v[o + 8] = p.I; v[o + 9] = p.ch; v[o + 10] = 0;
                    }
                }
                const MeshUpdateFlags F = MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontNotifyMeshUsers;
                if (n > 0)
                {
                    mesh.SetVertexBufferData(v, 0, 0, n * 4 * FPV, 0, F);
                    mesh.SetSubMesh(0, new SubMeshDescriptor(0, n * 6) { vertexCount = n * 4, bounds = new Bounds(Vector3.zero, Vector3.one * 100) }, F);
                }
                mat.SetFloat("uAspect", aspect);
                cmd.Clear();
                cmd.SetRenderTarget(rt);
                cmd.ClearRenderTarget(false, true, Color.clear);
                if (n > 0) cmd.DrawMesh(mesh, Matrix4x4.identity, mat, 0, 1);
                Graphics.ExecuteCommandBuffer(cmd);
            }
        }
    }
}
