// The glass. Pictures behind it are kept in linear light, so that blurring does not turn them muddy; colours and highlights are mixed in
// screen values. Output is premultiplied. Passes, in this order: shadows, glass (one draw for each group of panels that touch), clock.
#define N 32
cbuffer Glass : register(b0) {
    float2 Res; float2 Origin;        // surface size, and its top-left inside the picture, device px
    float2 Wall; float2 Light;        // picture size in device px, light direction
    float4 ClockRect;                 // x, y, w, h
    float4 TintRgb;                   // rgb, dark flag
    float4 InkRgb;                    // rgb, clock-on-dark flag
    float Px, Refract, Full, LodBias;
    float Bevel, Depth, Vivid, Ground;// width of the rounded edge, how far it bends, colour, and how much of what text needs is laid everywhere
    float Mirror, Rim, Thick, Grain;  // reflection, bright line, inner shadow, roughness
    float2 SoftSize; float Cast, Calm;
    float Bright, Dim, Fade, Pad;     // how bright (light glass) or dark (dark glass) it has to be for the text on it
    float4 Rect[N];                   // centre.xy, half size.xy
    float4 Prop[N];                   // radius, tint, merge distance, opacity
};
cbuffer Copy : register(b1) { float4 Uv; float Lod; float Sigma; float2 Dir; };
cbuffer Part : register(b2) { int From; int To; float2 Pad2; };
cbuffer Marks : register(b3) { float4 Mark[512]; };   // where there is text: centre.xy, half size.xy
Texture2D Bg : register(t0); Texture2D Clock : register(t1); Texture2D Soft : register(t2); Texture2D Text : register(t3); SamplerState S : register(s0);

float3 lin(float3 c) { return pow(max(c, 0), 2.2); }
float3 scr(float3 c) { return pow(max(c, 0), 1 / 2.2); }
float luma(float3 c) { return dot(c, float3(.299, .587, .114)); }

float4 VS(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }

// ---- Preparing the picture ----
float4 PSTake(float4 p : SV_Position) : SV_Target {
    float3 c = Bg.SampleLevel(S, Uv.xy + p.xy * Uv.zw, Lod).rgb;
    if (Sigma > 0) { c = saturate(c / Sigma); c = c <= .0031308 ? c * 12.92 : 1.055 * pow(c, 1 / 2.4) - .055; }   // from a screen in HDR mode; Sigma is its ordinary white
    return float4(lin(c), 1);
}
float4 PSProbe(float4 p : SV_Position) : SV_Target { return float4(scr(Bg.SampleLevel(S, Uv.xy + p.xy * Uv.zw, Lod).rgb), 1); }
float4 PSBlur(float4 p : SV_Position) : SV_Target {
    float2 uv = Uv.xy + p.xy * Uv.zw; float3 s = Bg.SampleLevel(S, uv, Lod).rgb; float w = 1, q = -.5 / (Sigma * Sigma);
    [loop] for (int i = 1; i < Sigma * 3 && i < 24; i += 2) { float a = exp(i * i * q), b = exp((i + 1) * (i + 1) * q), g = a + b; float2 o = Dir * (i + b / g); s += (Bg.SampleLevel(S, uv + o, Lod).rgb + Bg.SampleLevel(S, uv - o, Lod).rgb) * g; w += g * 2; }
    return float4(s / w, 1);
}

// ---- Where text needs a calmer background ----
#define REACH (54 * Px)
struct MarkV { float4 pos : SV_Position; nointerpolation float4 r : R; };
MarkV VSMark(uint v : SV_VertexID, uint i : SV_InstanceID) {
    MarkV o; o.r = Mark[i]; float2 c = float2(v & 1, v >> 1) * 2 - 1, p = o.r.xy + c * (o.r.zw + REACH); o.pos = float4(p / Res * float2(2, -2) + float2(-1, 1), 0, 1); return o;
}
float4 PSMark(MarkV i) : SV_Target { float2 q = max(abs(i.pos.xy * 8 - i.r.xy) - i.r.zw, 0); return smoothstep(1, .4, length(q) / REACH); }

// ---- Shape ----
float box(float2 p, float2 b, float r) {
    r = min(r, min(b.x, b.y));
    float2 q = abs(p) - b + r, m = max(q, 0);
    float corner = pow(pow(m.x, 2.4) + pow(m.y, 2.4), 1 / 2.4);
    return min(max(q.x, q.y), 0) + corner - r;
}
float3 field(float2 p) {
    float d = 1e5, tint = 0, op = 0;
    [loop] for (int i = From; i < To; i++) {
        float e = box(p - Rect[i].xy, Rect[i].zw, Prop[i].x), k = max(Prop[i].z, .001);
        float h = saturate(.5 + .5 * (d - e) / k);
        d = lerp(d, e, h) - k * h * (1 - h); tint = lerp(tint, Prop[i].y, h); op = lerp(op, Prop[i].w, h);
    }
    return float3(d, tint, op);
}

// ---- What is seen through it ----
float3 bg(float2 p, float lod) { return Bg.SampleLevel(S, (p + Origin) / Wall, max(lod - LodBias, 0)).rgb; }
/// The blurred picture is small, so it is enlarged with a smooth curve instead of straight lines.
float3 soft(float2 p, float lod) {
    float2 sz = SoftSize / exp2(lod), x = (p + Origin) / Wall * sz - .5, f = frac(x), i = x - f, r = 1 - f;
    float2 w0 = r * r * r / 6, w1 = (4 - 6 * f * f + 3 * f * f * f) / 6, w3 = f * f * f / 6, g0 = w0 + w1, g1 = 1 - g0;
    float2 a = (i - .5 + w1 / g0) / sz, b = (i + 1.5 + w3 / g1) / sz;
    return (Soft.SampleLevel(S, a, lod).rgb * g0.x + Soft.SampleLevel(S, float2(b.x, a.y), lod).rgb * g1.x) * g0.y + (Soft.SampleLevel(S, float2(a.x, b.y), lod).rgb * g0.x + Soft.SampleLevel(S, b, lod).rgb * g1.x) * g1.y;
}
float3 look(float2 p, float t, float text) {
    float3 g = soft(p, 0);
    [branch] if (text * Calm > .01) g = lerp(g, soft(p, 2), text * Calm);
    [branch] if (t > .02 && Full > .5) g = lerp(g, bg(p, 1.5), t * t * .6);   // the rounded edge is clearer than the middle
    return g;
}
float noise(float2 p) { return frac(52.9829189 * frac(dot(p, float2(.06711056, .00583715)))) - .5; }

float4 PSShadow(float4 pos : SV_Position) : SV_Target {
    float2 p = pos.xy; float3 f = field(p); clip(f.x + 1.5); float sh = field(p - float2(0, 9 * Px)).x, dark = TintRgb.w;
    return float4(0, 0, 0, (Cast * lerp(.11, .30, dark) * exp(-max(sh, 0) / (15 * Px)) * smoothstep(60 * Px, 30 * Px, f.x) + .13 * exp(-max(f.x, 0) / (1.7 * Px)) * smoothstep(5 * Px, 2 * Px, f.x)) * f.z);
}

float4 PSGlass(float4 pos : SV_Position) : SV_Target {
    float2 p = pos.xy; float dark = TintRgb.w; float3 f = field(p); float d = f.x; clip(1 - d);
    float2 n = float2(field(p + float2(1, 0)).x - d, field(p + float2(0, 1)).x - d); n /= max(length(n), 1e-4);

    // A rounded edge like that of a lens: flat in the middle, steeper and steeper towards the rim.
    float t = saturate(1 + d / (Bevel * Px)), bend = (1 - sqrt(saturate(1 - t * t))) * Refract * Depth * Px, text = Text.SampleLevel(S, p / Res, 0).r * smoothstep(0, -16 * Px, d);
    float3 g;
    [branch] if (Full > .5 && bend > .6) g = float3(look(p - n * bend * .92, t, text).r, look(p - n * bend, t, text).g, look(p - n * bend * 1.09, t, text).b);
    else g = look(p - n * bend, t, text);
    float lit = dot(n, Light), t2 = t * t;
    [branch] if (Mirror * Full > 0 && t > .3) g = lerp(g, bg(p + n * (6 + 30 * t) * Px, 3.5), Mirror * t2 * t2 * t2);

    // Tint: a little everywhere, and as much as it takes where there is text on a background too close to its colour.
    // Mostly judged by the average around this point. Judging every pixel by itself would lift the dark ones more and wipe out the detail.
    g = scr(g); float L = lerp(luma(g), luma(scr(soft(p, 5))), .8), T = luma(TintRgb.rgb), need = saturate(dark > .5 ? (L - Dim) / max(L - T, .01) : (Bright - L) / max(T - L, .01));
    // On a background that is far from it, islands of tint would look like stains, so there it becomes even.
    float k = saturate(max(f.y, need * lerp(lerp(Ground, .92, smoothstep(.3, .62, need)), 1, text)) * lerp(1, .6, t2 * Full));
    g = max(lerp(luma(g).xxx, g, Vivid + k * .3), 0); g = lerp(g, TintRgb.rgb, k);

    // Light: shade on the far side of the edge, a soft sheen, and a thin bright line.
    float rim = smoothstep(1.5 * Px, 0, abs(d + .9 * Px)), face = pow(max(lit, 0), 2.5), back = pow(max(-lit, 0), 3);
    g *= 1 - Thick * t2 * (1 - rim) * saturate(.55 - lit * .6);
    g += t2 * t2 * (face * .20 + back * .12) * Full * Rim;
    g += rim * (face * .85 + back * .45 + .12) * lerp(.95, .62, dark) * Rim;
    g -= rim * (1 - face) * (1 - back) * .05 * (1 - dark);
    g += noise(p) * (1 + 7 * Grain) / 255;
    float a = smoothstep(.7, -.7, d) * f.z; return float4(saturate(g) * a, a);
}

float4 PSClock(float4 pos : SV_Position) : SV_Target {
    float2 p = pos.xy, c = (p - ClockRect.xy) / max(ClockRect.zw, 1); clip(min(min(c.x, c.y), min(1 - c.x, 1 - c.y)) - .002);
    float cd = InkRgb.w, m = Clock.SampleLevel(S, float2(c.x, c.y * .5), 0).r;
    float2 q = float2(c.x, .5 + c.y * .5), s = 2.2 * Px / ClockRect.zw * float2(1, .5);
    float h = Clock.SampleLevel(S, q, 0).r;
    float2 gr = float2(Clock.SampleLevel(S, q + float2(s.x, 0), 0).r - Clock.SampleLevel(S, q - float2(s.x, 0), 0).r,
                       Clock.SampleLevel(S, q + float2(0, s.y), 0).r - Clock.SampleLevel(S, q - float2(0, s.y), 0).r);
    float2 n = -gr / max(length(gr), 1e-4); float sa = lerp(.06, .30, cd) * h, edge = smoothstep(.98, .52, h);
    float3 g = scr(soft(p - n * edge * Refract * 30 * Px, 0)); g = max(lerp(luma(g).xxx, g, 1.5), 0);
    g = lerp(g, InkRgb.rgb, lerp(.86, .90, cd) - (c.y - .1) * .16 - .20 * edge * Full);
    float lit = dot(n, Light), rim = smoothstep(.76, .54, h);
    g += rim * (pow(max(lit, 0), 2) * .55 + pow(max(-lit, 0), 3) * .22 + .03) * lerp(.55, .45, cd);
    return float4(saturate(g) * m, m + sa * (1 - m)) * Fade;
}
