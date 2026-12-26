// The squidkid's surface detail (port of src/game/character-mats.js, Task 18): the helpers (NOISE / BUMP), the squid
// badge (EMBLEM), the cloth graphics (CLOTH_GLSL: tee patterns, trims, splats, jersey digits, emblem placements), the
// headgear fabrics (HAT_GLSL), the face pigments (FACE_GLSL) and the gummy-ink saturation helper. GLSL ported line by
// line; included only by the per-kind detail variants of Kid.shader (KID_SKIN / KID_CLOTH / KID_HAIR / KID_EYE).
#ifndef INKWAVE_KID_DETAIL
#define INKWAVE_KID_DETAIL

// ---- NOISE (iwHash / iwNoise / iwFbm live in KidCommon.hlsl)
float iwBand(float x, float a, float b) { float w = max(fwidth(x) * 0.8, 1e-4); return smoothstep(a - w, a + w, x) - smoothstep(b - w, b + w, x); }
float iwHash2(float2 p) { return frac(sin(dot(p, float2(127.1, 311.7))) * 43758.5453123); }
float iwAAw(float d) { return max(fwidth(d), 1e-5); }
// filled SDF (d < 0 inside) and stroke of half-width hw, both antialiased
float iwFill(float d) { float w = iwAAw(d); return 1.0 - smoothstep(-w, w, d); }
float iwStroke(float d, float hw) { float w = iwAAw(d); return 1.0 - smoothstep(hw - w, hw + w, abs(d)); }
// 1 while a pattern of spatial period P is resolvable (>= ~3 px), fading to 0 when sub-pixel
float iwLod(float coord, float P) { float px = fwidth(coord) / P; return 1.0 - smoothstep(0.22, 0.55, px); }
// dashed stitch along s (period P, duty 0..1)
float iwDash(float s, float P, float duty) { float x = s / P; float f = frac(x); float w = min(max(fwidth(x), 1e-4) * 1.2, 0.3); return smoothstep(0.0, w, f) * (1.0 - smoothstep(duty - w, duty, f)); }
float iwSdBox(float2 p, float2 b, float r) { float2 q = abs(p) - b + r; return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - r; }
float iwSdSeg(float2 p, float2 a, float2 b) { float2 pa = p - a, ba = b - a; float h = saturate(dot(pa, ba) / dot(ba, ba)); return length(pa - ba * h); }
float iwSmin(float a, float b, float k) { float h = saturate(0.5 + 0.5 * (b - a) / k); return lerp(b, a, h) - k * h * (1.0 - h); }

// gummy ink: the jelly's own (saturated) tint
float3 iwSat(float3 c, float k) { float l = dot(c, float3(0.2126, 0.7152, 0.0722)); return max(lerp(l.xxx, c, k), 0.0); }

// ---- BUMP: perturb the shading normal by a scalar height field (metres); any consistent space (world here)
float3 iwBumpN(float3 n, float h, float3 pos)
{
    float3 dpx = ddx(pos), dpy = ddy(pos);
    float3 r1 = cross(dpy, n), r2 = cross(n, dpx);
    float det = dot(dpx, r1);
    float3 g = sign(det) * (ddx(h) * r1 + ddy(h) * r2);
    return abs(det) > 1e-14 ? normalize(abs(det) * n - g) : n;
}

// ---- EMBLEM: squid badge: ink splat with a white squid glyph; returns (splat coverage, glyph coverage)
float2 iwEmblem(float2 q, float R)
{
    float a = atan2(q.y, q.x); float r = length(q);
    float wob = 1.0 + 0.1 * sin(5.0 * a + 0.6) + 0.06 * sin(9.0 * a + 2.1) + 0.035 * sin(14.0 * a + 1.0);
    float splat = r - R * wob;
    splat = min(splat, length(q - float2(R * 1.18, R * 0.62)) - R * 0.13);
    splat = min(splat, length(q - float2(-R * 1.12, -R * 0.7)) - R * 0.1);
    splat = min(splat, length(q - float2(R * 0.5, -R * 1.22)) - R * 0.08);
    float2 g = q / R;
    float fins = max(abs(g.x) * 1.02 + (g.y - 0.7) * 0.95, -(g.y - 0.22));
    float body = iwSdBox(g - float2(0.0, 0.06), float2(0.17, 0.3), 0.15);
    float glyph = iwSmin(fins, body, 0.08);
    float tent = 1e3;
    [unroll] for (int i = 0; i < 4; i++)
    {
        float fi = (float)i - 1.5;
        float2 tq = g - float2(fi * 0.1, -0.2);
        tq.x -= fi * 0.1 * smoothstep(0.0, -0.3, tq.y) + 0.03 * sin(tq.y * 13.0 + fi) * smoothstep(-0.05, -0.3, tq.y);
        float w = lerp(0.052, 0.03, smoothstep(-0.02, -0.3, tq.y));
        tent = min(tent, iwSdBox(tq - float2(0.0, -0.15), float2(w, 0.15), 0.028));
    }
    glyph = iwSmin(glyph, tent, 0.05);
    float2 e1 = (g - float2(0.075, 0.0)) / float2(0.04, 0.062), e2 = (g - float2(-0.075, 0.0)) / float2(0.04, 0.062);
    float eyes = (min(length(e1), length(e2)) - 1.0) * 0.04;
    glyph = max(glyph, -eyes);
    return float2(iwFill(splat), iwFill(glyph * R));
}

#if defined(KID_CLOTH)
// ---- CLOTH_GLSL
float iwLum(float3 c) { return dot(c, float3(0.299, 0.587, 0.114)); }
float3 iwContrast(float3 c) { return iwLum(c) > 0.42 ? c * 0.74 : c * 1.55 + 0.05; }
// tee fine creases: complements the sculpted fold field of character-outfit.js
float iwTeeCrease(float3 p, float th)
{
    float ax = abs(p.x), h = 0.0;
    float side = pow(abs(sin(th * 6.2831)), 2.0);
    float wy = (p.y - 0.705) / 0.0105 + 0.6 * sin(th * 6.2831 * 9.0 + p.y * 40.0);
    h += 0.00032 * side * exp(-pow((p.y - 0.765) / 0.035, 2.0)) * (0.5 + 0.5 * sin(wy * 6.2831));
    float2 q = float2(ax - 0.114, p.y - 0.884);
    float r = length(q), ang = atan2(q.y, -q.x);
    h += 0.00011 * sin(ang * 17.0 + 1.3 + (p.z > 0.0 ? 0.0 : 2.1) + 2.5 * iwNoise(float3(ang * 3.0, r * 60.0, p.z * 20.0))) * exp(-pow(r / 0.045, 2.0)) * smoothstep(0.006, 0.02, r) * (0.4 + 0.6 * iwNoise(p * 90.0));
    h += 0.00028 * sin(th * 6.2831 * 23.0 + 2.0 * sin(th * 30.0)) * (1.0 - smoothstep(0.698, 0.726, p.y));
    return h;
}
float iwShirtPattern(float3 p)
{
    float ax = abs(p.x);
    float m = 0.0;
    if (_Pattern < 0.5) m = 0.0;                                   // ringer: no body pattern (trim + big emblem)
    else if (_Pattern < 1.5) m = iwBand(p.y, 0.842, 0.852) + iwBand(p.y, 0.866, 0.876);   // double pinstripe
    else if (_Pattern < 2.5)
    {                                                              // raglan sleeves + side panel
        float sleeve = smoothstep(0.108, 0.115, ax) * step(0.86, p.y);
        m = max(sleeve, iwBand(ax, 0.098, 0.2) * step(p.y, 0.86) * step(0.74, p.y) * step(abs(p.z + 0.012), 0.05));
    }
    else
    {                                                              // chevron + hem band
        float y0 = 0.925 - 0.55 * ax;
        m = iwBand(p.y - y0, -0.022, 0.0) * step(0.0, p.z);
        m = max(m, iwBand(p.y, 0.726, 0.738));
    }
    return saturate(m);
}
float3 iwTrimCol()
{
    float pat = floor(_Pattern + 0.5);
    if (pat < 0.5 || pat == 3.0) return _Team.rgb;
    if (pat < 2.5) return iwContrast(_Shirt.rgb);
    if (pat == 6.0) return _Shirt.rgb * 0.55;
    if (pat == 7.0) return _Shirt.rgb;
    return _Team.rgb;
}
float3 iwCuffCol()
{
    float pat = floor(_Pattern + 0.5);
    if (pat < 0.5 || pat == 3.0) return _Team.rgb;
    if (pat < 2.5) return iwContrast(_Shirt.rgb);
    if (pat == 4.0 || pat == 5.0) return _Shirt.rgb;
    if (pat == 6.0) return _Shirt.rgb * 0.55;
    if (pat == 7.0) return _Team.rgb * 0.9;
    return _Team.rgb;
}
// ink splat stamped on the (roughly cylindrical) torso / sleeve around surface point c
float iwSplat3(float3 p, float3 c, float R, float seed)
{
    float3 d = p - c;
    float3 n = normalize(float3(c.x, 0.0, c.z + 0.012));
    float3 u = normalize(cross(float3(0.0, 1.0, 0.0), n));
    float2 q = float2(dot(d, u), d.y);
    float a = atan2(q.y, q.x);
    float wob = 1.0 + 0.13 * sin(5.0 * a + seed) + 0.07 * sin(9.0 * a + seed * 2.3) + 0.04 * sin(15.0 * a + seed * 0.7);
    float sd = length(q) - R * wob;
    [unroll] for (int k = 0; k < 4; k++)
    {
        float fk = (float)k; float aa = seed * 1.7 + fk * 1.9;
        float2 o = float2(cos(aa), sin(aa)) * R * (1.28 + 0.4 * frac(fk * 0.37 + seed));
        sd = min(sd, length(q - o) - R * (0.08 + 0.07 * frac(fk * 0.71 + seed * 0.3)));
    }
    sd = max(sd, abs(dot(d, n)) - 0.045);
    return iwFill(sd);
}
// athletic block digit (seven segments, rounded); q in digit units (half-width 0.5, half-height 1)
float iwSegOn(float bits, float b) { return fmod(floor(bits / b), 2.0); }
float iwDigitSD(float2 q, float dgt)
{
    static const float SEG[10] = { 63, 6, 91, 79, 102, 109, 125, 7, 127, 111 };
    float bits = SEG[(int)clamp(dgt, 0, 9)];
    float d = 1e3;
    if (iwSegOn(bits, 1) > 0.5) d = min(d, iwSdBox(q - float2(0.0, 0.86), float2(0.4, 0.14), 0.07));
    if (iwSegOn(bits, 2) > 0.5) d = min(d, iwSdBox(q - float2(0.36, 0.44), float2(0.14, 0.42), 0.07));
    if (iwSegOn(bits, 4) > 0.5) d = min(d, iwSdBox(q - float2(0.36, -0.44), float2(0.14, 0.42), 0.07));
    if (iwSegOn(bits, 8) > 0.5) d = min(d, iwSdBox(q - float2(0.0, -0.86), float2(0.4, 0.14), 0.07));
    if (iwSegOn(bits, 16) > 0.5) d = min(d, iwSdBox(q - float2(-0.36, -0.44), float2(0.14, 0.42), 0.07));
    if (iwSegOn(bits, 32) > 0.5) d = min(d, iwSdBox(q - float2(-0.36, 0.44), float2(0.14, 0.42), 0.07));
    if (iwSegOn(bits, 64) > 0.5) d = min(d, iwSdBox(q, float2(0.36, 0.13), 0.07));
    return d;
}
/** Base colour of shirt-slot fragments (tee body = part 1, sleeves = part 2); L = vCloth.z */
float3 iwShirtCol(float3 p, float2 uv, float part, float L)
{
    float3 uShirt = _Shirt.rgb, uTeam = _Team.rgb;
    if (_Pattern < 3.5) return lerp(uShirt, uTeam, iwShirtPattern(p));
    float pat = floor(_Pattern + 0.5);
    float3 c = uShirt;
    float ax = abs(p.x), zc = p.z + 0.012;
    if (pat == 4.0)
    {                                        // BRETON: team stripes on the body and around the sleeves, plain yoke
        float sy, P, lo, hi;
        if (part < 1.5) { sy = p.y; P = 0.026; lo = 0.703; hi = 0.938; }
        else { sy = uv.y; P = 0.0235; lo = 0.036; hi = L - 0.024; }
        float f = abs(frac((sy - lo) / P) - 0.5);
        float band = iwFill((f - 0.21) * P) * step(lo, sy) * step(sy, hi);
        float m = lerp(0.42 * step(lo, sy) * step(sy, hi), band, iwLod(sy, P));
        c = lerp(uShirt, uTeam, m);
    }
    else if (pat == 5.0)
    {                                        // SPLATTER: team ink splats, drips and speckles on a dark tee
        float m = 0.0;
        m = max(m, iwSplat3(p, float3(0.062, 0.93, 0.072), 0.042, 1.3));
        m = max(m, iwSplat3(p, float3(-0.058, 0.768, 0.086), 0.025, 4.1));
        m = max(m, iwSplat3(p, float3(-0.096, 0.952, -0.052), 0.04, 2.2));
        m = max(m, iwSplat3(p, float3(0.03, 0.742, -0.088), 0.027, 5.7));
        m = max(m, iwSplat3(p, float3(0.2, 0.872, 0.004), 0.028, 3.3));
        if (part < 1.5 && p.z > 0.0)
        {
            [unroll] for (int k = 0; k < 3; k++)
            {
                float fk = (float)k;
                float x0 = 0.04 + 0.019 * fk; float y1 = 0.905 - 0.018 * fk; float y0 = y1 - (0.07 + 0.04 * frac(fk * 0.618 + 0.3));
                float w = 0.0056 - 0.0012 * fk;
                float dd = iwSdSeg(float2(p.x, p.y), float2(x0, y0), float2(x0, y1)) - w * lerp(1.0, 0.7, (y1 - p.y) / (y1 - y0));
                dd = min(dd, length(float2(p.x - x0, (p.y - y0) * 0.85)) - w * 1.5);
                m = max(m, iwFill(dd));
            }
        }
        float3 cp = p * 75.0; float3 cell = floor(cp); float3 fr = frac(cp) - 0.5;
        float rnd = iwHash(cell);
        m = max(m, iwFill((length(fr) - 0.24 * rnd) / 75.0) * step(0.87, rnd) * iwLod(p.y * 75.0, 1.0));
        c = lerp(uShirt, uTeam, m);
    }
    else if (pat == 6.0)
    {                                        // SPLAT CAMO: sand + shadow blobs over olive, with a few team-ink patches
        float3 q = p * float3(15.0, 11.0, 15.0);
        float n1 = iwFbm(q + 3.1), n2 = iwFbm(q * 1.15 + 11.7), n3 = iwFbm(q * 0.85 + 27.3);
        c = lerp(c, lerp(uShirt, float3(0.8, 0.76, 0.62), 0.5), iwFill(0.585 - n2));
        c = lerp(c, uShirt * 0.5, iwFill(0.575 - n1));
        c = lerp(c, uTeam, iwFill(0.655 - n3));
    }
    else if (pat == 7.0)
    {                                        // DIP-DYE: team dye soaked up from the hem with a bleeding waterline
        float wav = 0.011 * sin(uv.x * 6.2831 * 3.0 + 1.1) + 0.024 * (iwFbm(p * 26.0) - 0.5);
        float3 pale = lerp(uTeam, uShirt, 0.42);
        if (part < 1.5)
        {
            float line0 = 0.792 + wav;
            float k = 1.0 - smoothstep(line0 - 0.026, line0 + 0.004, p.y);
            c = lerp(uShirt, lerp(pale, uTeam * 0.92, 1.0 - smoothstep(0.7, line0, p.y)), k);
            float streak = smoothstep(0.62, 0.9, iwNoise(float3(p.x * 170.0, p.y * 7.0, p.z * 170.0))) * (1.0 - smoothstep(line0, line0 + 0.04, p.y)) * step(line0 - 0.004, p.y);
            c = lerp(c, lerp(uShirt, uTeam, 0.3), streak * 0.65);
        }
        else
        {
            float k = smoothstep(L - 0.075 + wav, L - 0.035 + wav, uv.y);
            c = lerp(uShirt, lerp(pale, uTeam * 0.92, smoothstep(L - 0.05, L, uv.y)), k);
        }
    }
    else if (pat == 8.0)
    {                                        // JERSEY: team side panels with white piping, V-neck insert, shoulder yoke
        if (part < 1.5)
        {
            float side = step(0.07, ax);
            float panel = iwFill(abs(zc) - 0.043) * side * step(p.y, 0.95);
            float pipe = iwStroke(abs(zc) - 0.043, 0.0017) * side * step(p.y, 0.95);
            float vneck = iwSdSeg(float2(ax, p.y), float2(0.056, 1.0), float2(0.0, 0.93));
            float v = iwFill(vneck - 0.0085) * step(0.0, p.z);
            float vpipe = iwStroke(vneck - 0.0085, 0.0015) * step(0.0, p.z);
            float yoke = smoothstep(0.962, 0.966, p.y) * (1.0 - v);
            c = lerp(c, uTeam, max(max(panel, v), yoke));
            c = lerp(c, 0.96, max(pipe, vpipe));
        }
        else
        {
            float pipe = iwStroke(uv.y - (L - 0.03), 0.0016);
            c = lerp(c, uTeam, smoothstep(0.02, 0.024, uv.y) * (1.0 - smoothstep(0.034, 0.038, uv.y)));
            c = lerp(c, 0.96, pipe);
        }
    }
    else
    {                                        // TRACK TOP: twin white stripes down the sides and sleeves, team yoke
        float3 sc = 0.95;
        if (part < 1.5)
        {
            float st = (iwStroke(zc - 0.0085, 0.0032) + iwStroke(zc + 0.0085, 0.0032)) * step(0.07, ax);
            float yoke = smoothstep(0.955, 0.959, p.y);
            c = lerp(c, uTeam, yoke);
            c = lerp(c, sc, saturate(st));
            c = lerp(c, sc, iwStroke(p.y - 0.957, 0.0014));
        }
        else
        {
            float dx = (frac(uv.x + 0.5) - 0.5) * 0.31;
            float st = iwStroke(dx - 0.0085, 0.0032) + iwStroke(dx + 0.0085, 0.0032);
            c = lerp(c, uTeam, 1.0 - smoothstep(0.03, 0.034, uv.y));
            c = lerp(c, sc, saturate(st) * smoothstep(0.03, 0.034, uv.y));
        }
    }
    return c;
}
#endif

#if defined(KID_HAIR)
// ---- HAT_GLSL: headgear fabrics (hair-mesh gear classes 4–6). uv.x = around the head (0.5 = front), uv.y = height above
// the rim in radians (crown rows continue as 0.32 + fraction to the top); uv.y ≥ 2 = cap bill / bucket brim
void iwHatShade(float cls, float2 uv, float3 bp, inout float3 col, inout float h, inout float ao)
{
    float3 hd = normalize(bp - float3(0.0, 1.214, 0.012));
    float ce = max(length(hd.xz), 0.05);
    float u = uv.x, v = uv.y;
    bool under = v > 3.1; float s = under ? v - 3.2 : v - 2.0;
    if (cls < 4.5)
    {                                        // SNAPBACK: twill, six panels, eyelets, logo, stitched bill
        float tw = sin((bp.y * 0.9 + (bp.x + bp.z) * 0.6) * 1500.0);
        h += 0.00007 * tw * iwLod(bp.y * 1500.0, 6.2831);
        if (v < 1.9)
        {
            float su = (u - 0.5) * 6.0;
            float md = abs(frac(su + 0.5) - 0.5) / 6.0 * 1.19 * ce;
            float seam = iwStroke(md, 0.0009);
            float st = iwStroke(md - 0.0042, 0.00045) * iwDash(v * 0.19, 0.0045, 0.62);
            col *= 1.0 - 0.18 * seam; col = lerp(col, col * 0.72 + 0.03, st * iwLod(v * 0.19, 0.0045));
            h += 0.0007 * exp(-pow(md / 0.003, 2.0)) - 0.0005 * seam + 0.0002 * st;
            float pu = (frac(su) - 0.5) / 6.0 * 1.19 * ce;
            float ey = length(float2(pu, (v - 0.86) * 0.1));
            float eyR = iwStroke(ey - 0.0034, 0.0011), eyH = iwFill(ey - 0.0024);
            col = lerp(col, col * 0.6, eyR); col = lerp(col, 0.02, eyH * 0.9); h += 0.0003 * eyR - 0.0004 * eyH;
            float2 lq = float2((u - 0.5) * 1.19 * ce, (v < 0.32 ? v * 0.19 : (0.32 + (v - 0.32) * 0.55) * 0.19) - 0.058);
            float2 e = iwEmblem(lq, 0.026);
            col = lerp(col, _Team.rgb, e.x); col = lerp(col, 0.97, e.x * e.y);
            h += 0.0004 * e.x;
            ao *= lerp(0.78, 1.0, smoothstep(0.0, 0.03, v));
        }
        else
        {
            float rows = 0.0;
            [unroll] for (int k = 0; k < 4; k++) rows += iwStroke(s - (0.52 + 0.12 * (float)k), 0.008);
            col = lerp(col, col * 0.7 + 0.03, saturate(rows) * 0.8);
            h += 0.0002 * rows;
            h -= 0.0012 * smoothstep(0.9, 1.02, s);
        }
    }
    else if (cls < 5.5)
    {                                        // BEANIE: rib knit, folded cuff with a team stripe
        float rib = sin(u * 6.2831 * 76.0);
        h += 0.00055 * rib * iwLod(u * 76.0 * ce, 1.0);
        col *= 1.0 - 0.07 * (rib * 0.5 + 0.5) * iwLod(u * 76.0 * ce, 1.0);
        h += 0.00022 * sin(v * 540.0) * iwLod(v * 540.0, 6.2831);
        if (v < 0.21)
        {
            float stripe = iwBand(v, 0.07, 0.112);
            col = lerp(col, _Team.rgb, stripe);
            col = lerp(col, 0.95, iwBand(v, 0.058, 0.066) + iwBand(v, 0.116, 0.124));
        }
        h -= 0.0011 * exp(-pow((v - 0.2) / 0.006, 2.0));
        ao *= 1.0 - 0.32 * exp(-pow((v - 0.206) / 0.012, 2.0));
    }
    else
    {                                        // BUCKET: canvas, team band, stitched brim
        float wv = sin(bp.x * 2600.0) * sin(bp.y * 2600.0 + bp.z * 1300.0);
        h += 0.00006 * wv * iwLod(bp.y * 2600.0, 6.2831);
        if (v < 1.9)
        {
            col = lerp(col, _Team.rgb, iwBand(v, 0.018, 0.08));
            float st = (iwStroke(v - 0.098, 0.0016) + iwStroke(v - 0.118, 0.0016)) * iwDash(u * 1.19 * ce, 0.004, 0.6);
            col = lerp(col, col * 0.7 + 0.03, st);
            float su = u * 4.0; float md = abs(frac(su + 0.5) - 0.5) / 4.0 * 1.19 * ce;
            col *= 1.0 - 0.14 * iwStroke(md, 0.001) * step(0.08, v);
            h -= 0.0004 * iwStroke(md, 0.001) * step(0.08, v);
            ao *= lerp(0.72, 1.0, smoothstep(0.0, 0.025, v));
        }
        else
        {
            float rows = 0.0;
            [unroll] for (int k = 0; k < 6; k++) rows += iwStroke(s - (0.16 + 0.135 * (float)k), 0.01);
            col = lerp(col, col * 0.68 + 0.03, saturate(rows) * iwDash(u * 3.4, 0.004, 0.62));
            h -= 0.00025 * rows;
            h -= 0.001 * smoothstep(0.92, 1.02, s);
        }
    }
}
#endif

#if defined(KID_SKIN)
// ---- FACE_GLSL
float iwHairline(float az) { float a = abs(az) / 3.14159265; float h = lerp(0.58, 0.3, smoothstep(0.1, 0.42, a)); return lerp(h, -0.8, smoothstep(0.5, 0.96, a)); }
#endif

#endif
