// Port of src/boss/bossModel.js (+ bossModelFx.js): HULLBREAKER, a giant armoured hermit crab living in a rusted 20 ft
// shipping container. One skeleton (100 bones, identity rest rotations), five skinned meshes (steel / chitin / flesh /
// eyes / junk) baked from the web's generators (Tools/bake/boss.mjs → Resources/Boss), the procedural animator
// (BossAnimator), the material uniform block (Shaders/Boss/Boss.shader through one property block), sockets + hit
// spheres, and the model-owned set-piece FX (ink blobs, steam). The root is a child of ThreeSpace.root: everything here
// is three space. Hooks: onFoot(leg, pos, strength), onImpact(socket, pos, strength), onEvent(name, socket, pos, data).
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using static Inkwave.Boss.BossGeo;

namespace Inkwave.Boss
{
    public class BossModel
    {
        [Serializable] internal class BoneJ { public string name; public int parent; public float[] rest; }
        [Serializable] public class ChainJ { public string name, parent; public float[] pts; public string[] bones; public float mass, stiff, damp, grav, len; public float[] plane; public bool kelp, flag, ant; }
        [Serializable] class SockJ { public string name, bone; public float[] pos; }
        [Serializable] class VentJ { public string bone; public float[] pos; }
        [Serializable] class CrabJ { public BoneJ[] bones; }
        [Serializable] class Manifest { public string[] qualities; public BoneJ[] bones; public ChainJ[] chains; public SockJ[] sockets; public VentJ[] vents; public CrabJ crablet; }
        public class ChainDef { public string name, parent; public Vector3[] points; public string[] bones; public float stiff, damp, grav; public float[] plane; public bool flag; }
        public class HitShape { public string socket; public float r; public bool weak, active; public Vector3 pos; }

        static Manifest _man;
        static Manifest man
        {
            get
            {
                if (_man != null) return _man;
                var ta = Resources.Load<TextAsset>("Boss/boss");
                if (ta == null) throw new Exception("[boss] Resources/Boss/boss.json missing — run Tools/bake/boss.mjs");
                return _man = JsonUtility.FromJson<Manifest>(ta.text);
            }
        }
        static Vector3 v3(float[] a, int i = 0) => new Vector3(a[i], a[i + 1], a[i + 2]);

        public readonly Transform root;
        public readonly Dictionary<string, Transform> bone = new Dictionary<string, Transform>();
        public readonly Dictionary<string, Vector3> rest = new Dictionary<string, Vector3>();
        public readonly List<ChainDef> chains = new List<ChainDef>();
        public readonly BossAnimator anim;
        public readonly List<HitShape> hitShapes = new List<HitShape>();
        public readonly SkinnedMeshRenderer[] renderers;
        readonly Material[] mats;
        readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
        readonly Dictionary<string, (Transform bone, Vector3 off)> sock = new Dictionary<string, (Transform, Vector3)>();
        readonly List<(Transform bone, Vector3 off)> vents = new List<(Transform, Vector3)>();
        public readonly BossFx fx;
        public Action<int, Vector3, float> onFoot;
        public Action<string, Vector3, float> onImpact;
        public Action<string, string, Vector3, int> onEvent;
        public int phase = 1; public int tris;
        Color ink, weak;
        float _flash, _weakFlash, _lastFlashT = -9, _t, _crack, _enrage, _ventAcc, _eyeSpin;
        static readonly (string socket, float r, bool weak)[] HIT =
        {
            ("shellF", 1.8f, false), ("shellR", 1.8f, false), ("body", 1.05f, false), ("clawL", 0.85f, false), ("clawR", 0.55f, false),
            ("eyeL", 0.4f, true), ("eyeR", 0.4f, true), ("belly", 0.8f, true), ("crackL", 0.7f, true), ("crackR", 0.7f, true),
        };
        static readonly string[] BUCKETS = { "steel", "cara", "flesh", "eye", "junk" };

        public BossModel(Color inkC, Color weakC, string quality)
        {
            var M = man;
            string q = Array.IndexOf(M.qualities, quality) >= 0 ? quality : quality == "low" ? M.qualities[0] : M.qualities[M.qualities.Length - 1];
            root = ThreeSpace.create("HULLBREAKER").transform;
            // ---- rig (identity rest rotations: a bone's local position = its rest − its parent's rest)
            var bones = new Transform[M.bones.Length];
            for (int i = 0; i < M.bones.Length; i++)
            {
                var b = M.bones[i]; var r = v3(b.rest);
                var t = new GameObject(b.name).transform;
                var parent = b.parent >= 0 ? bones[b.parent] : root;
                t.SetParent(parent, false);
                t.localPosition = r - (b.parent >= 0 ? rest[M.bones[b.parent].name] : Vector3.zero);
                bones[i] = t; bone[b.name] = t; rest[b.name] = r;
            }
            foreach (var c in M.chains)
            {
                var pts = new Vector3[c.pts.Length / 3]; for (int i = 0; i < pts.Length; i++) pts[i] = v3(c.pts, i * 3);
                chains.Add(new ChainDef { name = c.name, parent = c.parent, points = pts, bones = c.bones, stiff = c.stiff, damp = c.damp > 0 ? c.damp : 0.98f, grav = c.grav, plane = c.plane != null && c.plane.Length >= 4 ? c.plane : null, flag = c.flag });
            }
            // ---- meshes + materials
            var sh = Shader.Find("Inkwave/Boss/Body");
            var stencil = Resources.Load<Texture2D>("Boss/stencil");
            var bindposes = new Matrix4x4[bones.Length];
            for (int i = 0; i < bones.Length; i++) bindposes[i] = Matrix4x4.Translate(-rest[M.bones[i].name]);
            var rl = new List<SkinnedMeshRenderer>(); var ml = new List<Material>();
            bool shadowOK = quality != "low";
            foreach (var k in BUCKETS)
            {
                var mesh = BossMesh.load($"Boss/{q}/{k}", bindposes, new Bounds(new Vector3(0, 2.6f, 0), Vector3.one * 17.2f));
                if (mesh == null) continue;
                tris += (int)(mesh.GetIndexCount(0) / 3);
                var mat = new Material(sh) { name = "hullbreaker:" + k };
                mat.EnableKeyword("BOSS_" + k.ToUpperInvariant());
                if (k == "steel" || k == "junk") mat.SetFloat("_Cull", (float)CullMode.Off);
                if (stencil != null) mat.SetTexture("_BStencil", stencil);
                var g = new GameObject("hullbreaker:" + k);
                g.transform.SetParent(root, false);
                var smr = g.AddComponent<SkinnedMeshRenderer>();
                smr.sharedMesh = mesh; smr.bones = bones; smr.rootBone = bones[0];
                smr.localBounds = new Bounds(new Vector3(0, 2.6f, 0), Vector3.one * 17.2f);
                smr.sharedMaterial = mat;
                smr.shadowCastingMode = shadowOK && k != "eye" ? ShadowCastingMode.On : ShadowCastingMode.Off;
                smr.updateWhenOffscreen = false; smr.skinnedMotionVectors = false;
                rl.Add(smr); ml.Add(mat);
            }
            renderers = rl.ToArray(); mats = ml.ToArray();
            // ---- sockets (bone + bone-local offset)
            foreach (var s in M.sockets) sock[s.name] = (bone[s.bone], v3(s.pos) - rest[s.bone]);
            var mcRot = Matrix4x4.Rotate(euler(CONT_PITCH, 0, 0));
            sock["shellF"] = (bone["shell"], mcRot.MultiplyPoint3x4(new Vector3(0, 0.05f, 1.5f)) + CONT_POS - rest["shell"]);
            sock["shellR"] = (bone["shell"], mcRot.MultiplyPoint3x4(new Vector3(0, 0.1f, -1.55f)) + CONT_POS - rest["shell"]);
            sock["body"] = (bone["head"], new Vector3(0, 2.2f, 2.3f) - rest["head"]);
            foreach (var v in M.vents) vents.Add((bone[v.bone], v3(v.pos) - rest[v.bone]));
            foreach (var (socket, r, w) in HIT) hitShapes.Add(new HitShape { socket = socket, r = r, weak = w, active = !w || socket.StartsWith("eye") });
            // ---- animation + fx
            anim = new BossAnimator(this);
            fx = new BossFx(quality);
            setInk(inkC); setWeak(weakC);
            update(0, new BossState());
            anim.prevPhase = 0; phase = 0;   // the first real update adopts st.phase without a roar
        }

        /** three-world matrix of a transform under the three-space root */
        public Matrix4x4 W(Transform t) => ThreeSpace.root.worldToLocalMatrix * t.localToWorldMatrix;

        // ---------------------------------------------------------------- per frame
        public void update(float dt, BossState st)
        {
            _t += dt;
            if (st.phase > 0 && st.phase != phase) phase = st.phase;
            // suppress the st.hurt flinch right after a flash() (flash already flinched)
            if (st.hurt > 0 && _t - _lastFlashT < 0.12f) anim.prevHurt = st.hurt;
            anim.update(dt, st);
            var P = anim.P;
            _flash = Mathf.Max(0, _flash - dt * 7); _weakFlash = Mathf.Max(0, _weakFlash - dt * 4);
            _crack += ((phase >= 2 ? 1 : 0) - _crack) * Mathf.Min(1, dt * 1.2f);
            _enrage += ((phase >= 3 && !st.dead ? 1 : 0) - _enrage) * Mathf.Min(1, dt * 1.5f);
            bool dead = st.dead;
            int eyeMode = dead && anim.deadT > 1.6f ? 2 : (anim.key == "stun" && anim.clipT > 0.3f) ? 1 : 0;
            _eyeSpin += dt * (eyeMode == 1 ? 1 : 0);
            mpb.Clear();
            mpb.SetFloat("_BTime", _t);
            mpb.SetFloat("_BFlash", _flash); mpb.SetFloat("_BWeakFlash", _weakFlash);
            mpb.SetFloat("_BCrack", _crack * (dead ? Mathf.Max(0, 1 - anim.deadT * 0.3f) : 1));
            mpb.SetFloat("_BOpen", Mathf.Clamp(anim.tear.x, 0, 1.2f) * (dead ? Mathf.Max(0, 1 - anim.deadT * 0.25f) : 1));
            mpb.SetFloat("_BEnrage", _enrage);
            mpb.SetFloat("_BGlowL", Mathf.Max(0, P[BossAnimator.glowL]));
            mpb.SetFloat("_BCannon", Mathf.Clamp(P[BossAnimator.cannon], 0, 1.2f));
            mpb.SetFloat("_BBelly", Mathf.Clamp01(P[BossAnimator.belly]));
            mpb.SetFloat("_BHeat", _enrage);
            mpb.SetFloat("_BEyeMode", eyeMode); mpb.SetFloat("_BEyeSpin", _eyeSpin);
            mpb.SetFloat("_BEyeGlow", dead ? Mathf.Max(0.35f, 1 - anim.deadT * 0.3f) : 1 + 0.35f * _enrage);
            mpb.SetFloat("_BLamp", dead ? 0 : 1);
            mpb.SetFloat("_BDrip", 0.6f); mpb.SetFloat("_BAO", 1);
            mpb.SetMatrix("_BContInv", MC.inverse);
            var il = ink.linear; var wl = weak.linear;
            mpb.SetVector("_BInk", new Vector4(il.r, il.g, il.b, 1)); mpb.SetVector("_BWeak", new Vector4(wl.r, wl.g, wl.b, 1));
            foreach (var r in renderers) r.SetPropertyBlock(mpb);
            // ---- hit shapes
            bool below = P[BossAnimator.by_] < -2.2f;
            foreach (var h in hitShapes)
            {
                h.pos = getSocket(h.socket);
                if (h.socket == "belly") h.active = !dead && !below && (st.stunned || phase >= 3 || P[BossAnimator.belly] > 0.5f);
                else if (h.socket == "crackL" || h.socket == "crackR") h.active = !dead && !below && anim.tear.x > 0.5f;
                else h.active = !dead && !below;
            }
            // ---- fx: steam vents (phase 3 + channel), nozzle steam
            float steam = Mathf.Max(P[BossAnimator.steam], 0);
            if (steam > 0.01f && !below && vents.Count > 0)
            {
                _ventAcc += dt * 9 * steam;
                while (_ventAcc >= 1)
                {
                    _ventAcc -= 1;
                    var v = vents[UnityEngine.Random.Range(0, vents.Count)];
                    fx.steamPuff(W(v.bone).MultiplyPoint3x4(v.off), 1, Vector3.up, 1.2f, 1.0f, 1.5f);
                }
            }
            if (anim.key == "sweep:rec" && anim.cross(0.02f)) fx.steamPuff(getSocket("cannon"), 8, W(root).MultiplyVector(new Vector3(0, 0.3f, 1)).normalized, 2.5f, 0.8f, 1.2f);
            fx.update(dt);
        }

        // hooks (called by the animator on exact frames)
        public void emitFoot(int i, Vector3 pos, float s) { onFoot?.Invoke(i, pos, s); onEvent?.Invoke("step", null, pos, i); }
        public void emitImpact(string socket, float s)
        {
            var p = getSocket(socket);
            float gy = W(root).m13;
            if (socket == "clawL") { p.y = gy + 0.05f; fx.ink(p, 26, Vector3.up, 7, 0.9f, 0.2f, gy); }
            if (socket == "mouth") fx.ink(p, 14, W(root).MultiplyVector(new Vector3(0, 0.6f, 1)).normalized, 5, 0.9f, 0.16f, gy);
            if (socket == "body") { p.y = gy + 0.2f; fx.ink(p, 30, Vector3.up, 6, 1.0f, 0.2f, gy); }
            onImpact?.Invoke(socket, p, s);
        }
        public void emitEvent(string name, string socket, int data)
        {
            var p = getSocket(socket);
            float gy = W(root).m13;
            if (name == "burst") { var rp = (Vector3)W(root).GetColumn(3) + new Vector3(0, 0.3f, 0); fx.ink(rp, 90, Vector3.up, 13, 0.75f, 0.3f, gy, 2.6f); fx.steamPuff(rp, 14, Vector3.up, 4, 2.5f, 2.0f); }
            if (name == "geyser") fx.geyser(p, 3.6f);
            if (name == "hatch") { fx.ink(p, 5, Vector3.up, 5, 0.5f, 0.14f, gy); fx.steamPuff(p, 2, Vector3.up, 2, 0.9f, 0.9f); }
            if (name == "roar" && phase >= 3) fx.steamPuff(p, 10, W(root).MultiplyVector(new Vector3(0, 0.5f, 1)).normalized, 3, 1.2f, 1.3f);
            onEvent?.Invoke(name, socket, p, data);
        }

        // ---------------------------------------------------------------- API
        public void flash(float k = 1, bool weakPt = false)
        {
            if (weakPt) _weakFlash = Mathf.Max(_weakFlash, k); else _flash = Mathf.Max(_flash, k * 0.6f);
            if (_t - _lastFlashT > 0.09f) anim.flinch(Mathf.Min(1, 0.3f + k * 0.7f) * (weakPt ? 1.2f : 1));
            _lastFlashT = _t;
        }
        public Vector3 getSocket(string name)
        {
            if (!sock.TryGetValue(name, out var s)) return W(root).GetColumn(3);
            return W(s.bone).MultiplyPoint3x4(s.off);
        }
        public void setInk(Color c) { ink = c; fx.inkColor = c; }
        public void setWeak(Color c) { weak = c; }
        public void trigger(string name) => anim.trigger(name);
        public IEnumerable<string> sockets => sock.Keys;
        public void dispose()
        {
            foreach (var r in renderers) if (r != null && r.sharedMesh != null) UnityEngine.Object.Destroy(r.sharedMesh);
            foreach (var m in mats) if (m != null) UnityEngine.Object.Destroy(m);
            fx.dispose();
            if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        }

        public static Crablet makeCrablet(Color inkC, Color weakC, string quality) => new Crablet(inkC, weakC, quality, man.crablet.bones);

        // ------------------------------------------------------------------------------------------------ crablet
        /** the minion: small container-lid crab. update(dt, speed, dead), pop(), hit(), setInk, dispose */
        public class Crablet
        {
            public readonly Transform root; readonly Dictionary<string, Transform> by = new Dictionary<string, Transform>();
            readonly SkinnedMeshRenderer smr; readonly Material mat; readonly MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            float t, phi = UnityEngine.Random.value, popT = -1, seed = UnityEngine.Random.value * 10, flashV; public bool popped; Color ink, weak;
            readonly BossFx fx;
            static readonly string[] LEGS6 = { "legL0", "legL1", "legL2", "legR0", "legR1", "legR2" };
            internal Crablet(Color inkC, Color weakC, string quality, BoneJ[] bones)
            {
                ink = inkC; weak = weakC;
                root = ThreeSpace.create("crablet").transform;
                var rests = new Dictionary<string, Vector3>(); var arr = new Transform[bones.Length];
                for (int i = 0; i < bones.Length; i++)
                {
                    var b = bones[i]; var r = v3(b.rest); var tr = new GameObject(b.name).transform;
                    tr.SetParent(b.parent >= 0 ? arr[b.parent] : root, false);
                    tr.localPosition = r - (b.parent >= 0 ? rests[bones[b.parent].name] : Vector3.zero);
                    arr[i] = tr; by[b.name] = tr; rests[b.name] = r;
                }
                var bp = new Matrix4x4[bones.Length]; for (int i = 0; i < bones.Length; i++) bp[i] = Matrix4x4.Translate(-rests[bones[i].name]);
                var q = quality == "low" ? "low" : "high";
                var mesh = BossMesh.load($"Boss/{q}/crablet", bp, new Bounds(new Vector3(0, 0.3f, 0), Vector3.one * 1.8f));
                mat = new Material(Shader.Find("Inkwave/Boss/Body")) { name = "crablet" }; mat.EnableKeyword("BOSS_CRAB");
                var g = new GameObject("crablet:mesh"); g.transform.SetParent(root, false);
                smr = g.AddComponent<SkinnedMeshRenderer>(); smr.sharedMesh = mesh; smr.bones = arr; smr.rootBone = arr[0];
                smr.localBounds = new Bounds(new Vector3(0, 0.3f, 0), Vector3.one * 1.8f); smr.sharedMaterial = mat; smr.shadowCastingMode = ShadowCastingMode.On;
                fx = new BossFx("low");
                update(0, 0, false);
            }
            public void update(float dt, float speed, bool dead)
            {
                t += dt;
                if (dead && !popped) pop();
                float spd = Mathf.Min(1, speed / 3);
                phi += dt * (1.2f + speed * 2.4f);
                float ph = phi * Mathf.PI * 2;
                // tumble in (first 0.55 s): a roll and a squash on landing
                float tum = Mathf.Max(0, 1 - t / 0.55f);
                float land = t > 0.5f && t < 0.8f ? Mathf.Sin((t - 0.5f) / 0.3f * Mathf.PI) : 0;
                by["body"].localRotation = euler(tum * tum * 6.0f, 0, tum * 2.5f + Mathf.Sin(ph * 2) * 0.06f * spd);
                by["body"].localPosition = new Vector3(0, 0.26f + Mathf.Abs(Mathf.Sin(ph)) * 0.035f * spd + Mathf.Sin(t * 3 + seed) * 0.008f - land * 0.05f + tum * 0.2f, 0);
                by["body"].localScale = new Vector3(1 + land * 0.12f, 1 - land * 0.15f, 1 + land * 0.12f);
                by["lid"].localRotation = axis(Vector3.right, -0.05f * Mathf.Abs(Mathf.Sin(ph * 2)) * spd - land * 0.1f);
                // legs: alternating tripods
                for (int i = 0; i < 6; i++)
                {
                    float side = i < 3 ? 1 : -1; int grp = (i % 2) ^ (i >= 3 ? 1 : 0); float a = ph + grp * Mathf.PI;
                    if (by.TryGetValue(LEGS6[i], out var lb)) lb.localRotation = euler(0, Mathf.Sin(a) * 0.45f * spd, side * (Mathf.Max(0, Mathf.Cos(a)) * 0.5f * spd + tum * 0.9f));
                }
                // claws snap, eyes wobble
                float snap = Mathf.Pow(Mathf.Max(0, Mathf.Sin(t * 5 + seed)), 6);
                by["clawL"].localRotation = axis(Vector3.right, -0.3f * snap - 0.15f * Mathf.Sin(ph) * spd);
                by["clawR"].localRotation = axis(Vector3.right, -0.3f * Mathf.Pow(Mathf.Max(0, Mathf.Sin(t * 5 + seed + 1.7f)), 6) + 0.15f * Mathf.Sin(ph) * spd);
                by["eyeL"].localRotation = axis(Vector3.forward, Mathf.Sin(t * 7 + seed) * 0.15f);
                by["eyeR"].localRotation = axis(Vector3.forward, Mathf.Sin(t * 7.3f + seed + 1) * 0.15f);
                // pop: swell + flash, then burst into ink
                if (popT >= 0)
                {
                    popT += dt;
                    float u = Mathf.Min(1, popT / 0.14f);
                    smr.transform.localScale = Vector3.one * (1 + 0.45f * u * u);
                    flashV = u;
                    if (popT >= 0.14f && smr.enabled)
                    {
                        smr.enabled = false;
                        var p = (ThreeSpace.root.worldToLocalMatrix * root.localToWorldMatrix).MultiplyPoint3x4(new Vector3(0, 0.3f, 0));
                        fx.ink(p, 26, Vector3.up, 4.2f, 1.0f, 0.09f, root.localPosition.y, 1.2f);
                    }
                }
                else flashV = Mathf.Max(0, flashV - dt * 6);
                fx.inkColor = ink; fx.update(dt);
                var il = ink.linear; var wl = weak.linear;
                mpb.SetFloat("_BTime", t); mpb.SetFloat("_BFlash", flashV);
                mpb.SetVector("_BInk", new Vector4(il.r, il.g, il.b, 1)); mpb.SetVector("_BWeak", new Vector4(wl.r, wl.g, wl.b, 1)); mpb.SetFloat("_BAO", 1);
                mpb.SetMatrix("_BContInv", MC.inverse);
                smr.SetPropertyBlock(mpb);
            }
            public void hit() { flashV = 1; }
            public void pop() { if (popped) return; popped = true; popT = 0; }
            public void setInk(Color c) => ink = c;
            public void dispose() { if (smr != null && smr.sharedMesh != null) UnityEngine.Object.Destroy(smr.sharedMesh); UnityEngine.Object.Destroy(mat); fx.dispose(); if (root != null) UnityEngine.Object.Destroy(root.gameObject); }
        }
    }

    // ---------------------------------------------------------------------------------------------- baked meshes
    /** IWK1 skinned meshes (Tools/bake/iwk.mjs layout; aM rides TexCoord4, the rest position TexCoord5) */
    static class BossMesh
    {
        public static Mesh load(string path, Matrix4x4[] bindposes, Bounds bounds)
        {
            var ta = Resources.Load<TextAsset>(path);
            if (ta == null) { Debug.LogWarning("[boss] missing mesh " + path); return null; }
            var b = ta.bytes;
            int vc = BitConverter.ToInt32(b, 4), ic = BitConverter.ToInt32(b, 8); bool skinned = (BitConverter.ToInt32(b, 12) & 1) != 0;
            int stride = BitConverter.ToInt32(b, 16), na = BitConverter.ToInt32(b, 20);
            var layout = new VertexAttributeDescriptor[na];
            for (int k = 0; k < na; k++) layout[k] = new VertexAttributeDescriptor((VertexAttribute)b[24 + k * 4], (VertexAttributeFormat)b[25 + k * 4], b[26 + k * 4]);
            int vOfs = 24 + na * 4, sOfs = vOfs + vc * stride, iOfs = sOfs + (skinned ? vc * 8 : 0);
            var m = new Mesh { name = "boss:" + path };
            m.SetVertexBufferParams(vc, layout);
            m.SetVertexBufferData(b, vOfs, 0, vc * stride, 0, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
            var idx = new ushort[ic]; Buffer.BlockCopy(b, iOfs, idx, 0, ic * 2);
            m.SetIndexBufferParams(ic, IndexFormat.UInt16);
            m.SetIndexBufferData(idx, 0, 0, ic, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
            m.subMeshCount = 1; m.SetSubMesh(0, new SubMeshDescriptor(0, ic), MeshUpdateFlags.DontRecalculateBounds);
            if (skinned)
            {
                var per = new NativeArray<byte>(vc, Allocator.Temp); var list = new List<BoneWeight1>(vc * 2);
                for (int i = 0; i < vc; i++)
                {
                    byte n = 0;
                    for (int k = 0; k < 4; k++) { byte w = b[sOfs + vc * 4 + i * 4 + k]; if (w == 0) continue; list.Add(new BoneWeight1 { boneIndex = b[sOfs + i * 4 + k], weight = w / 255f }); n++; }
                    if (n == 0) { list.Add(new BoneWeight1 { boneIndex = 0, weight = 1 }); n = 1; }
                    per[i] = n;
                }
                var ws = new NativeArray<BoneWeight1>(list.ToArray(), Allocator.Temp);
                m.SetBoneWeights(per, ws); per.Dispose(); ws.Dispose();
                m.bindposes = bindposes;
            }
            m.bounds = bounds;
            m.UploadMeshData(true);
            Resources.UnloadAsset(ta);
            return m;
        }
    }

    // ---------------------------------------------------------------------------------------------- set-piece fx
    /** Port of bossModelFx.js: glossy ink blobs (velocity-stretched, splatting flat on the ground) drawn as one dynamic mesh
     *  with the team-ink gloss, and steam puffs (handed to the game's puff pool); the death geyser. Three space. */
    public class BossFx
    {
        readonly float k; readonly int NI;
        readonly Vector3[] p, v; readonly float[] life, max, size, gy; readonly bool[] splat; int ni;
        float geyserT = -1, geyserDur, accG, accS; Vector3 geyserPos;
        public Color inkColor = Color.blue;
        readonly Mesh mesh; readonly Vector3[] icoV; readonly Vector3[] icoN; readonly int[] icoT;
        Vector3[] mv; Vector3[] mn; int[] mt;
        uint rs = 9001;
        float rnd() { rs = rs * 1664525u + 1013904223u; return (rs >> 8) / 16777216f; }

        public BossFx(string quality)
        {
            k = quality == "low" ? 0.4f : quality == "medium" ? 0.7f : quality == "ultra" ? 1.2f : 1;
            NI = Mathf.RoundToInt(320 * k);
            p = new Vector3[NI]; v = new Vector3[NI]; life = new float[NI]; max = new float[NI]; size = new float[NI]; gy = new float[NI]; splat = new bool[NI];
            // icosahedron (detail 0): 12 verts, 20 tris
            float t = (1 + Mathf.Sqrt(5)) / 2;
            icoV = new[] { new Vector3(-1, t, 0), new Vector3(1, t, 0), new Vector3(-1, -t, 0), new Vector3(1, -t, 0), new Vector3(0, -1, t), new Vector3(0, 1, t), new Vector3(0, -1, -t), new Vector3(0, 1, -t), new Vector3(t, 0, -1), new Vector3(t, 0, 1), new Vector3(-t, 0, -1), new Vector3(-t, 0, 1) };
            for (int i = 0; i < icoV.Length; i++) icoV[i] = icoV[i].normalized;
            icoN = icoV;
            icoT = new[] { 0, 11, 5, 0, 5, 1, 0, 1, 7, 0, 7, 10, 0, 10, 11, 1, 5, 9, 5, 11, 4, 11, 10, 2, 10, 7, 6, 7, 1, 8, 3, 9, 4, 3, 4, 2, 3, 2, 6, 3, 6, 8, 3, 8, 9, 4, 9, 5, 2, 4, 11, 6, 2, 10, 8, 6, 7, 9, 8, 1 };
            mesh = new Mesh { name = "boss-ink" }; mesh.MarkDynamic();
            mv = new Vector3[NI * 12]; mn = new Vector3[NI * 12]; mt = new int[NI * 60];
        }

        /** n glossy ink blobs from pos: dir (unit) × speed ± spread, sizes in metres */
        public void ink(Vector3 pos, int n, Vector3 dir, float speed, float spread = 0.6f, float sz = 0.18f, float groundY = 0, float lf = 2.2f)
        {
            n = Mathf.Max(1, Mathf.RoundToInt(n * k));
            for (int c = 0; c < n; c++)
            {
                int i = -1;
                if (ni < NI) i = ni++;
                else { float best = 1e9f; for (int j = 0; j < NI; j++) { float rem = max[j] - life[j]; if (rem < best) { best = rem; i = j; } } }
                p[i] = pos + new Vector3(rnd() - 0.5f, rnd() - 0.5f, rnd() - 0.5f) * 0.2f;
                var d = new Vector3(dir.x + (rnd() - 0.5f) * 2 * spread, dir.y + (rnd() - 0.5f) * 2 * spread, dir.z + (rnd() - 0.5f) * 2 * spread).normalized;
                v[i] = d * (speed * (0.55f + rnd() * 0.6f));
                life[i] = 0; max[i] = lf * (0.7f + rnd() * 0.5f); float r = rnd(); size[i] = sz * (0.3f + r * r * 1.3f); gy[i] = groundY; splat[i] = false;
            }
        }
        public void steamPuff(Vector3 pos, int n, Vector3 dir, float speed, float sz = 1.2f, float lf = 1.6f)
        {
            n = Mathf.Max(1, Mathf.RoundToInt(n * k));
            for (int c = 0; c < n; c++)
            {
                var pp = pos + new Vector3(rnd() - 0.5f, rnd() - 0.5f, rnd() - 0.5f) * 0.3f;
                float sp = speed * (0.6f + rnd() * 0.6f);
                var vel = new Vector3((dir.x + (rnd() - 0.5f) * 0.5f) * sp, (dir.y + (rnd() - 0.5f) * 0.3f) * sp + 0.6f, (dir.z + (rnd() - 0.5f) * 0.5f) * sp);
                G.fx?.mist(pp, vel, new Color(0.96f, 0.97f, 0.98f), sz * (0.6f + rnd() * 0.8f) * 1.3f, lf * (0.7f + rnd() * 0.6f));
            }
        }
        public void geyser(Vector3 pos, float dur = 3.6f) { geyserT = dur; geyserDur = dur; geyserPos = pos; }

        public void update(float dt)
        {
            // continuous geyser (death)
            if (geyserT > 0)
            {
                geyserT -= dt;
                float kk = Mathf.Min(1, geyserT / 0.8f) * Mathf.Min(1, (geyserDur - geyserT) / 0.2f);
                accG += dt * 130 * kk;
                while (accG >= 1) { accG -= 1; ink(geyserPos, 1, Vector3.up, 16 * (0.6f + 0.4f * kk), 0.2f, 0.15f, geyserPos.y - 4.2f, 3.0f); }
                accS += dt * 10 * kk; while (accS >= 1) { accS -= 1; steamPuff(geyserPos, 1, Vector3.up, 3, 2.4f, 2.0f); }
            }
            int live = 0, vi = 0, ti = 0;
            for (int i = 0; i < ni; i++)
            {
                life[i] += dt;
                if (life[i] >= max[i]) continue;
                if (!splat[i])
                {
                    v[i].y -= 16 * dt; float dr = 1 - 0.4f * dt; v[i].x *= dr; v[i].z *= dr;
                    p[i] += v[i] * dt;
                    if (p[i].y < gy[i] + 0.02f && v[i].y < 0) { splat[i] = true; p[i].y = gy[i] + 0.02f; max[i] = Mathf.Min(max[i], life[i] + 0.7f); }
                }
                float age = life[i] / max[i];
                float sz = size[i] * (age > 0.8f ? 1 - (age - 0.8f) / 0.2f : 1);
                Quaternion q; Vector3 s;
                if (splat[i]) { q = Quaternion.identity; s = new Vector3(sz * 1.9f, sz * 0.18f, sz * 1.9f); }
                else
                {
                    float vl = v[i].magnitude;
                    q = Quaternion.FromToRotation(Vector3.forward, vl > 0 ? v[i] / vl : Vector3.forward);
                    float st = 1 + Mathf.Min(2.6f, vl * 0.16f); s = new Vector3(sz / Mathf.Sqrt(st), sz / Mathf.Sqrt(st), sz * st);
                }
                var M = Matrix4x4.TRS(p[i], q, s);
                for (int j = 0; j < 12; j++) { mv[vi + j] = M.MultiplyPoint3x4(icoV[j]); mn[vi + j] = (q * Vector3.Scale(icoN[j], new Vector3(1 / Mathf.Max(s.x, 1e-4f), 1 / Mathf.Max(s.y, 1e-4f), 1 / Mathf.Max(s.z, 1e-4f)))).normalized; }
                for (int j = 0; j < 60; j++) mt[ti + j] = vi + icoT[j];
                vi += 12; ti += 60; live++;
            }
            if (live == 0) { ni = 0; return; }
            mesh.Clear();
            mesh.SetVertices(mv, 0, vi); mesh.SetNormals(mn, 0, vi); mesh.SetTriangles(mt, 0, ti, 0, false);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 2000);
            var mat = CharacterMats.ink(inkColor);
            Graphics.RenderMesh(new RenderParams(mat) { shadowCastingMode = ShadowCastingMode.Off, receiveShadows = true }, mesh, 0, ThreeSpace.root.localToWorldMatrix);
        }
        public void dispose() { if (mesh != null) UnityEngine.Object.Destroy(mesh); }
    }
}
