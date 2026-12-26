// Runtime side of src/game/character-geo.js: the rig tables (BONE_NAMES / BONE_PARENT / REST …) and the shared, cached
// kid meshes. The meshes themselves are not rebuilt here — Tools/bake/character.mjs runs INKWAVE's own generators
// under Node and writes them to Resources/Kid (kid.json + one IWK1 file per mesh, layout documented in the baker).
// Loading an IWK1 file is a straight copy into the vertex / index buffers.
//
// Vertex channels (shared by every kid shader): POSITION · NORMAL · TEXCOORD0 = uv · TEXCOORD1 = color (rgb) ·
// TEXCOORD2 = aEx | aTint | aMat · TEXCOORD3 = (aHead | aCloth | aHair | aEyeS | aSq | aSeg).xyz + aOcc · TEXCOORD4 = aFace ·
// TEXCOORD5 = rest position (skinned meshes; the vertex shader only sees the skinned one)
using System;
using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;

namespace Inkwave
{
    public static class CharacterGeo
    {
        public const int HAIR_MAX = 8, HAIR_SEGS = 3;
        public static readonly string[] TIERS = { "hero", "game", "far" };

        [Serializable] class BoneRec { public string name; public int parent; public float[] rest; }
        [Serializable] class TankRec { public float[] offset, center, offsetTank; public float tilt, fillBottom, fillHeight; }
        [Serializable] class StrandRec { public float[] dir; public float len, K, G; }
        [Serializable] class HairRec { public int hair, hat, dropped; public string name, hatName; public float[] rest; public StrandRec[] strands; }
        [Serializable] class Manifest { public int version; public string quality; public string[] tiers; public BoneRec[] bones; public TankRec tank; public HairRec[] hairs; public string[] hairBones; }

        public class Strand { public Vector3 dir; public float len, K, G; }
        public class HairStyle { public Mesh geo; public Dictionary<string, Vector3> rest; public Strand[] meta; public string name, hat; public int dropped; }
        public class Tank { public Vector3 offset, center, offsetTank; public float tilt, fillBottom, fillHeight; public Mesh glass, fill; }
        public class Squid { public Mesh body, dark, eyes; }
        public class KidShared { public Mesh skin, cloth, eyes; public Tank tank; public Squid squid; }

        public static string[] BONE_NAMES;
        public static Dictionary<string, int> BONE_INDEX;
        public static Dictionary<string, string> BONE_PARENT;
        public static Dictionary<string, Vector3> REST;
        static Manifest _man;
        static readonly Dictionary<string, KidShared> _shared = new Dictionary<string, KidShared>();
        static readonly Dictionary<string, HairStyle> _hair = new Dictionary<string, HairStyle>();
        static readonly Dictionary<string, Mesh> _brows = new Dictionary<string, Mesh>();

        static Vector3 v3(float[] a, int i = 0) => new Vector3(a[i], a[i + 1], a[i + 2]);

        // the rig tables are read by other classes' static initialisers (Character's ANKLE_H …): load on first touch
        static CharacterGeo() { load(); }

        static void load()
        {
            if (_man != null) return;
            var ta = Resources.Load<TextAsset>("Kid/kid");
            if (ta == null) throw new Exception("[character] Resources/Kid/kid.json missing — run Tools/bake/character.mjs");
            _man = JsonUtility.FromJson<Manifest>(ta.text);
            int n = _man.bones.Length;
            BONE_NAMES = new string[n]; BONE_INDEX = new Dictionary<string, int>(); BONE_PARENT = new Dictionary<string, string>(); REST = new Dictionary<string, Vector3>();
            for (int i = 0; i < n; i++) { BONE_NAMES[i] = _man.bones[i].name; BONE_INDEX[BONE_NAMES[i]] = i; }
            for (int i = 0; i < n; i++)
            {
                var b = _man.bones[i];
                BONE_PARENT[b.name] = b.parent >= 0 ? BONE_NAMES[b.parent] : null;
                REST[b.name] = v3(b.rest);
            }
        }

        public static void ensureLoaded() => load();

        // A tier that was not baked falls back to its neighbour (the phone set has game + far only)
        static string bakedTier(string tier)
        {
            load();
            if (Array.IndexOf(_man.tiers, tier) >= 0) return tier;
            return tier == "hero" ? "game" : _man.tiers[0];
        }

        /** Shared kid meshes for a LOD tier ('hero' · 'game' · 'far'). */
        public static KidShared getKidShared(string tier)
        {
            tier = bakedTier(tier);
            if (_shared.TryGetValue(tier, out var sh)) return sh;
            var T = _man.tank;
            sh = new KidShared
            {
                skin = loadMesh(tier + "/skin", REST, true),
                cloth = loadMesh(tier + "/cloth", REST),
                eyes = loadMesh(tier + "/eyes", REST),
                tank = new Tank
                {
                    offset = v3(T.offset), center = v3(T.center), offsetTank = v3(T.offsetTank), tilt = T.tilt, fillBottom = T.fillBottom, fillHeight = T.fillHeight,
                    glass = loadMesh(tier + "/tankGlass", null), fill = loadMesh(tier + "/tankFill", null),
                },
                squid = new Squid { body = loadMesh(tier + "/squidBody", null), dark = loadMesh(tier + "/squidDark", null), eyes = loadMesh(tier + "/squidEyes", null) },
            };
            _shared[tier] = sh;
            return sh;
        }

        static HairRec hairRec(int hair, int hat)
        {
            foreach (var h in _man.hairs) if (h.hair == hair && h.hat == hat) return h;
            return _man.hairs[0];
        }

        static int wrapN(int v, int n) => ((v % n) + n) % n;

        /** Hair mesh of a style at a LOD tier: tentacles, scalp cap, accessories, headgear and the brow strokes. */
        public static HairStyle getHairStyle(CharacterStyle.Style st, string tier)
        {
            load();
            tier = bakedTier(tier);
            int hair = wrapN(st.hair, CharacterStyle.HAIR_STYLES), hat = wrapN(st.hat, CharacterStyle.HATS.Length), brows = wrapN(st.brows, CharacterStyle.BROWS.Length);
            string key = $"{hair}.{hat}.{brows}.{tier}";
            if (_hair.TryGetValue(key, out var hs)) return hs;
            var rec = hairRec(hair, hat);
            var rest = getRestPositions(st);
            var main = readIWK(tier + "/hair_" + hair + "_" + hat);
            var bk = tier + "/brows_" + brows;
            var brw = readIWK(bk);
            hs = new HairStyle
            {
                geo = buildMesh("hair_" + key, join(main, brw), rest),
                rest = rest, name = rec.name, hat = rec.hatName, dropped = rec.dropped,
                meta = Array.ConvertAll(rec.strands, s => new Strand { dir = v3(s.dir), len = s.len, K = s.K, G = s.G }),
            };
            _hair[key] = hs;
            return hs;
        }

        /** Rest position of every bone for a style (the hair bones depend on hair + hat). */
        public static Dictionary<string, Vector3> getRestPositions(CharacterStyle.Style st)
        {
            load();
            var rec = hairRec(wrapN(st.hair, CharacterStyle.HAIR_STYLES), wrapN(st.hat, CharacterStyle.HATS.Length));
            var o = new Dictionary<string, Vector3>(REST);
            for (int i = 0; i < _man.hairBones.Length; i++) o[_man.hairBones[i]] = v3(rec.rest, i * 3);
            return o;
        }

        // ---- IWK1 -----------------------------------------------------------------------------------------------
        class Raw
        {
            public int vc, ic, stride; public bool skinned;
            public VertexAttributeDescriptor[] layout;
            public byte[] data; public int vOfs, sOfs, iOfs;
        }

        static Raw readIWK(string path, string folder = "Kid/")
        {
            var ta = Resources.Load<TextAsset>(folder + path);
            if (ta == null) throw new Exception("[character] missing baked mesh " + folder + path);
            var b = ta.bytes;
            if (b[0] != 'I' || b[1] != 'W' || b[2] != 'K' || b[3] != '1') throw new Exception("[character] bad IWK1 header " + path);
            var r = new Raw { data = b };
            r.vc = BitConverter.ToInt32(b, 4); r.ic = BitConverter.ToInt32(b, 8); r.skinned = (BitConverter.ToInt32(b, 12) & 1) != 0;
            r.stride = BitConverter.ToInt32(b, 16);
            int na = BitConverter.ToInt32(b, 20);
            r.layout = new VertexAttributeDescriptor[na];
            for (int k = 0; k < na; k++)
                r.layout[k] = new VertexAttributeDescriptor((VertexAttribute)b[24 + k * 4], (VertexAttributeFormat)b[25 + k * 4], b[26 + k * 4]);
            r.vOfs = 24 + na * 4;
            r.sOfs = r.vOfs + r.vc * r.stride;
            r.iOfs = r.sOfs + (r.skinned ? r.vc * 8 : 0);
            Resources.UnloadAsset(ta);
            return r;
        }

        // Concatenate two meshes of the same layout (hair + brows)
        static Raw join(Raw a, Raw b)
        {
            if (a.stride != b.stride || a.skinned != b.skinned) throw new Exception("[character] join: layouts differ");
            int vc = a.vc + b.vc, ic = a.ic + b.ic;
            var r = new Raw { vc = vc, ic = ic, stride = a.stride, skinned = a.skinned, layout = a.layout };
            r.vOfs = 0; r.sOfs = vc * a.stride; r.iOfs = r.sOfs + (a.skinned ? vc * 8 : 0);
            r.data = new byte[r.iOfs + ic * 2];
            Buffer.BlockCopy(a.data, a.vOfs, r.data, 0, a.vc * a.stride);
            Buffer.BlockCopy(b.data, b.vOfs, r.data, a.vc * a.stride, b.vc * b.stride);
            if (a.skinned)
            {
                Buffer.BlockCopy(a.data, a.sOfs, r.data, r.sOfs, a.vc * 4);                         // indices
                Buffer.BlockCopy(b.data, b.sOfs, r.data, r.sOfs + a.vc * 4, b.vc * 4);
                Buffer.BlockCopy(a.data, a.sOfs + a.vc * 4, r.data, r.sOfs + vc * 4, a.vc * 4);      // weights
                Buffer.BlockCopy(b.data, b.sOfs + b.vc * 4, r.data, r.sOfs + vc * 4 + a.vc * 4, b.vc * 4);
            }
            Buffer.BlockCopy(a.data, a.iOfs, r.data, r.iOfs, a.ic * 2);
            for (int i = 0; i < b.ic; i++)
            {
                int v = BitConverter.ToUInt16(b.data, b.iOfs + i * 2) + a.vc;
                r.data[r.iOfs + (a.ic + i) * 2] = (byte)(v & 0xff); r.data[r.iOfs + (a.ic + i) * 2 + 1] = (byte)(v >> 8);
            }
            return r;
        }

        static Mesh loadMesh(string path, Dictionary<string, Vector3> rest, bool face = false) => buildMesh(path, readIWK(path), rest, false, face);

        /** A rigid (unskinned) baked mesh from any Resources folder (weapons: "KidWeapons/"); null when not baked.
         *  readable: keep the CPU copy when a caller reads .vertices (the boomerang's spin-blur disc measures it). */
        public static Mesh loadRigid(string folder, string path, bool readable = false)
        {
            if (Resources.Load<TextAsset>(folder + path) == null) return null;
            return buildMesh(path, readIWK(path, folder), null, readable);
        }

        static Mesh buildMesh(string name, Raw r, Dictionary<string, Vector3> rest, bool readable = false, bool face = false)
        {
            var m = new Mesh { name = "kid:" + name };
            m.SetVertexBufferParams(r.vc, r.layout);
            m.SetVertexBufferData(r.data, r.vOfs, 0, r.vc * r.stride, 0, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
            var idx = new ushort[r.ic];
            Buffer.BlockCopy(r.data, r.iOfs, idx, 0, r.ic * 2);
            m.SetIndexBufferParams(r.ic, IndexFormat.UInt16);
            m.SetIndexBufferData(idx, 0, 0, r.ic, MeshUpdateFlags.DontValidateIndices | MeshUpdateFlags.DontRecalculateBounds);
            m.subMeshCount = 1;
            m.SetSubMesh(0, new SubMeshDescriptor(0, r.ic), MeshUpdateFlags.DontRecalculateBounds);
            if (r.skinned)
            {
                // bone weights (sorted descending in the file; zero weights dropped)
                var per = new NativeArray<byte>(r.vc, Allocator.Temp);
                var list = new List<BoneWeight1>(r.vc * 2);
                for (int i = 0; i < r.vc; i++)
                {
                    byte n = 0;
                    for (int k = 0; k < 4; k++)
                    {
                        byte w = r.data[r.sOfs + r.vc * 4 + i * 4 + k];
                        if (w == 0) continue;
                        list.Add(new BoneWeight1 { boneIndex = r.data[r.sOfs + i * 4 + k], weight = w / 255f });
                        n++;
                    }
                    if (n == 0) { list.Add(new BoneWeight1 { boneIndex = 0, weight = 1 }); n = 1; }
                    per[i] = n;
                }
                var ws = new NativeArray<BoneWeight1>(list.ToArray(), Allocator.Temp);
                m.SetBoneWeights(per, ws);
                per.Dispose(); ws.Dispose();
                // bind poses: every bone's rest orientation is identity, so the inverse bind is a pure translation
                var bp = new Matrix4x4[BONE_NAMES.Length];
                for (int i = 0; i < bp.Length; i++) bp[i] = Matrix4x4.Translate(-rest[BONE_NAMES[i]]);
                m.bindposes = bp;
                m.bounds = new Bounds(new Vector3(0, 0.75f, 0), Vector3.one * 2.6f);   // Builder's bounding sphere (0, 0.75, 0) r 1.3
            }
            else m.RecalculateBounds();
            if (face) addFaceShapes(m, r);
            m.UploadMeshData(!readable);
            return m;
        }

        // ---- face rig (character-mats.js skin vertex shader → blend shapes) ----------------------------------------
        // The web deforms the skin mesh before skinning: each lid vertex rotates about its eyeball's axis in eye space by
        // a = aFace.x · close(upper) − aFace.y · close(lower) (normals too), and the mouth vertices move with uMouth / uMouth2
        // weighted by |aFace.z|. Unity's vertex shader only sees skinned positions, so the same deformation is baked here as
        // blend shapes (applied before skinning, like the JS): the lid rotations as 6-frame shapes (the arc sampled, Unity
        // interpolates the frames), the mouth terms as one-frame shapes — each JS term is linear in its parameter.
        [Serializable] class FaceRig { public float[] eyeC, eyeM, eyeMi, mouthC, mouthU, mouthF, ap, lid; public float mouthHW, iris; }
        static FaceRig _face;
        public static readonly string[] FACE_SHAPES = { "lidUL", "lidUR", "lidLL", "lidLR", "mWidthP", "mWidthN", "mCurveP", "mCurveN", "mSmirkP", "mSmirkN", "mOpen", "mSneer", "mPucker" };
        const int LID_FRAMES = 6;

        static Vector3 m3(float[] e, int o, Vector3 v) => new Vector3(e[o] * v.x + e[o + 3] * v.y + e[o + 6] * v.z, e[o + 1] * v.x + e[o + 4] * v.y + e[o + 7] * v.z, e[o + 2] * v.x + e[o + 5] * v.y + e[o + 8] * v.z);
        static Vector3 m3t(float[] e, int o, Vector3 v) => new Vector3(e[o] * v.x + e[o + 1] * v.y + e[o + 2] * v.z, e[o + 3] * v.x + e[o + 4] * v.y + e[o + 5] * v.z, e[o + 6] * v.x + e[o + 7] * v.y + e[o + 8] * v.z);

        static void addFaceShapes(Mesh m, Raw r)
        {
            if (_face == null)
            {
                var ta = Resources.Load<TextAsset>("Kid/face");
                if (ta == null) { Debug.LogWarning("[character] Resources/Kid/face.json missing — run Tools/bake/face-rig.mjs (no lid / mouth rig)"); return; }
                _face = JsonUtility.FromJson<FaceRig>(ta.text);
                faceGlobals();
            }
            // channel offsets in the interleaved vertex
            int oP = -1, oN = -1, oF = -1, ofs = 0;
            foreach (var a in r.layout)
            {
                int sz = a.format == VertexAttributeFormat.Float32 ? 4 : a.format == VertexAttributeFormat.Float16 ? 2 : 1;
                if (a.attribute == VertexAttribute.Position) oP = ofs;
                else if (a.attribute == VertexAttribute.Normal) oN = ofs;
                else if (a.attribute == VertexAttribute.TexCoord4) oF = ofs;
                ofs += sz * a.dimension;
            }
            if (oP < 0 || oN < 0 || oF < 0) return;
            int n = r.vc; var d = r.data;
            float H(int o) => Mathf.HalfToFloat(BitConverter.ToUInt16(d, o));
            var P = new Vector3[n]; var N = new Vector3[n]; var Fw = new Vector4[n];
            for (int i = 0; i < n; i++)
            {
                int b = r.vOfs + i * r.stride;
                P[i] = new Vector3(BitConverter.ToSingle(d, b + oP), BitConverter.ToSingle(d, b + oP + 4), BitConverter.ToSingle(d, b + oP + 8));
                N[i] = new Vector3(H(b + oN), H(b + oN + 2), H(b + oN + 4));
                Fw[i] = new Vector4(H(b + oF), H(b + oF + 2), H(b + oF + 4), H(b + oF + 6));
            }
            var F = _face;
            var dv = new Vector3[n]; var dn = new Vector3[n];
            // lids: (side, upper) → rotation a = ±w · c over LID_FRAMES frames
            for (int k = 0; k < 4; k++)
            {
                int si = k & 1; bool upper = k < 2;
                Vector3 C = new Vector3(F.eyeC[si * 3], F.eyeC[si * 3 + 1], F.eyeC[si * 3 + 2]);
                bool any = false;
                for (int i = 0; i < n && !any; i++) any = (P[i].x >= 0 ? 0 : 1) == si && (upper ? Fw[i].x : Fw[i].y) > 1e-4f;
                if (!any) continue;
                for (int f = 1; f <= LID_FRAMES; f++)
                {
                    float c = f / (float)LID_FRAMES;
                    for (int i = 0; i < n; i++)
                    {
                        dv[i] = Vector3.zero; dn[i] = Vector3.zero;
                        if ((P[i].x >= 0 ? 0 : 1) != si) continue;
                        float w = upper ? Fw[i].x : Fw[i].y;
                        if (w <= 1e-4f) continue;
                        float a = upper ? w * c : -w * c, ca = Mathf.Cos(a), sa = Mathf.Sin(a);
                        var s = m3(F.eyeMi, si * 9, P[i] - C);
                        var p2 = C + m3(F.eyeM, si * 9, new Vector3(s.x, ca * s.y - sa * s.z, sa * s.y + ca * s.z));
                        dv[i] = p2 - P[i];
                        var nu = m3t(F.eyeM, si * 9, N[i]);
                        var n2 = m3t(F.eyeMi, si * 9, new Vector3(nu.x, ca * nu.y - sa * nu.z, sa * nu.y + ca * nu.z)).normalized;
                        dn[i] = n2 - N[i];
                    }
                    m.AddBlendShapeFrame(FACE_SHAPES[k], c * 100, dv, dn, null);
                }
            }
            // mouth: |aFace.z| weight (+ = upper lip), the frame of character-face.js MF
            Vector3 MC = new Vector3(F.mouthC[0], F.mouthC[1], F.mouthC[2]), MU = new Vector3(F.mouthU[0], F.mouthU[1], F.mouthU[2]), MFw = new Vector3(F.mouthF[0], F.mouthF[1], F.mouthF[2]);
            var shapes = new Vector3[9][];
            for (int s = 0; s < 9; s++) shapes[s] = new Vector3[n];
            bool mouth = false;
            for (int i = 0; i < n; i++)
            {
                float az = Fw[i].z;
                if (Mathf.Abs(az) <= 1e-4f) continue;
                mouth = true;
                float w = Mathf.Abs(az), up = az > 0 ? 1 : 0;
                var dd = P[i] - MC;
                float mx = dd.x, my = Vector3.Dot(dd, MU);
                float xn = Mathf.Clamp(mx / F.mouthHW, -1.35f, 1.35f), xw = Mathf.Min(xn * xn, 1.3f);
                float band = Mathf.Exp(-my * my / 1.6e-4f);
                float inner = Mathf.Max(0, 1 - xw);
                shapes[0][i] = new Vector3(mx * 0.75f, 0, 0) * w;                                                      // width > 1
                shapes[1][i] = -shapes[0][i];                                                                          // width < 1
                shapes[2][i] = (MU * (0.0062f * xw * Mathf.Lerp(0.4f, 1, band)) - MFw * (0.0017f * xw * band)) * w;   // smile (+ corners dig in)
                shapes[3][i] = -MU * (0.0062f * xw * Mathf.Lerp(0.4f, 1, band)) * w;                                   // frown
                shapes[4][i] = MU * (mx * 0.45f) * w;                                                                  // smirk +
                shapes[5][i] = -shapes[4][i];                                                                          // smirk −
                shapes[6][i] = (new Vector3(mx * 0.2f, 0, 0) + MU * (up * 0.0024f * inner * band)) * w;               // open: a wider D, upper lip lifts
                float ss = Mathf.Clamp01((xn - 0.1f) / 0.7f); ss = ss * ss * (3 - 2 * ss);
                shapes[7][i] = MU * (up * 0.003f * ss * band) * w;                                                    // sneer (left side)
                shapes[8][i] = (new Vector3(-0.3f * mx, 0, 0) + MFw * (0.005f * inner * band)) * w;                   // pucker
            }
            if (mouth) for (int s = 0; s < 9; s++) m.AddBlendShapeFrame(FACE_SHAPES[4 + s], 100, shapes[s], null, null);
        }

        // the eye / mouth constants the skin + eye shaders read (character-mats.js faceUniforms)
        static void faceGlobals()
        {
            var F = _face;
            Matrix4x4 m3x(float[] e, int o)
            {
                var M = Matrix4x4.identity;   // three Matrix3 elements are column-major
                M.SetRow(0, new Vector4(e[o], e[o + 3], e[o + 6], 0)); M.SetRow(1, new Vector4(e[o + 1], e[o + 4], e[o + 7], 0)); M.SetRow(2, new Vector4(e[o + 2], e[o + 5], e[o + 8], 0));
                return M;
            }
            if (F.ap != null && F.ap.Length >= 4) Shader.SetGlobalVector("_EyeAp", new Vector4(F.ap[0], F.ap[1], F.ap[2], F.ap[3]));
            if (F.lid != null && F.lid.Length >= 4) Shader.SetGlobalVector("_EyeLidK", new Vector4(F.lid[0], F.lid[1], F.lid[2], F.lid[3]));
            Shader.SetGlobalVector("_MouthC", new Vector4(F.mouthC[0], F.mouthC[1], F.mouthC[2], 0));
            Shader.SetGlobalVector("_MouthF", new Vector4(F.mouthF[0], F.mouthF[1], F.mouthF[2], 0));
            Shader.SetGlobalMatrix("_EyeMi0", m3x(F.eyeMi, 0)); Shader.SetGlobalMatrix("_EyeMi1", m3x(F.eyeMi, 9));
            Shader.SetGlobalFloat("_IrisR", F.iris > 0 ? F.iris : 0.37f);
        }

        /** Blend shape weights (0..100+) of the face rig for the skin renderer, from the face uniforms (character-mats.js):
         *  lid = closure (upper L, upper R, lower L, lower R), mouth = (curve, width, open, smirk), mouth2 = (smile, sneer, pucker, blush). */
        public static void setFaceWeights(SkinnedMeshRenderer r, int[] ids, Vector4 lid, Vector4 mouth, Vector4 mouth2)
        {
            if (r == null || ids == null) return;
            float curve = Mathf.Clamp(mouth.x, -1.3f, 1.3f), width = Mathf.Clamp(mouth.y, 0.2f, 1.5f), open = Mathf.Clamp01(mouth.z), smirk = mouth.w;
            float pucker = Mathf.Clamp01(mouth2.z) + (curve <= -0.6f ? Mathf.Clamp((0.8f - width) * 1.2f, 0, 0.6f) : 0);
            void W(int k, float v) { if (ids[k] >= 0) r.SetBlendShapeWeight(ids[k], v * 100); }
            W(0, Mathf.Clamp01(lid.x)); W(1, Mathf.Clamp01(lid.y)); W(2, Mathf.Clamp01(lid.z)); W(3, Mathf.Clamp01(lid.w));
            W(4, Mathf.Max(0, width - 1)); W(5, Mathf.Max(0, 1 - width));
            W(6, Mathf.Max(0, curve)); W(7, Mathf.Max(0, -curve));
            W(8, Mathf.Max(0, smirk)); W(9, Mathf.Max(0, -smirk));
            W(10, open); W(11, Mathf.Clamp01(mouth2.y)); W(12, pucker);
        }
        public static int[] faceShapeIds(Mesh m)
        {
            if (m == null || m.blendShapeCount == 0) return null;
            var ids = new int[FACE_SHAPES.Length];
            for (int k = 0; k < ids.Length; k++) ids[k] = m.GetBlendShapeIndex(FACE_SHAPES[k]);
            return ids;
        }
    }
}
