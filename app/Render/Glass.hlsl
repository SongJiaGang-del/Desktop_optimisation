// Port of design/src/shaders.js. Output is premultiplied: shadow outside the glass, solid colour inside.
#define N 16
cbuffer Glass : register(b0) {
    float2 Res; float2 Origin;        // surface size, and its top-left inside the wallpaper, device px
    float2 Wall; float2 Light;        // wallpaper size in device px, light direction
    float4 ClockRect;                 // x, y, w, h
    float4 TintRgb;                   // rgb, dark flag
    float4 InkRgb;                    // rgb, clock-on-dark flag
    float Px, Blur, Refract, Full;
    int Count; float LodBias; float Shadow; float Pad;
    float4 Rect[N];                   // centre.xy, half size.xy
    float4 Prop[N];                   // radius, tint, merge distance, opacity
};
cbuffer Copy : register(b1) { float4 Uv; float Lod; float3 Pad1; };
Texture2D Bg : register(t0); Texture2D Clock : register(t1); SamplerState S : register(s0);

float4 VS(uint id : SV_VertexID) : SV_Position { return float4(id == 1 ? 3 : -1, id == 2 ? -3 : 1, 0, 1); }

float4 PSCopy(float4 p : SV_Position) : SV_Target { return float4(Bg.SampleLevel(S, Uv.xy + p.xy * Uv.zw, Lod).rgb, 1); }

float box(float2 p, float2 b, float r) {
    r = min(r, min(b.x, b.y));
    float2 q = abs(p) - b + r, m = max(q, 0);
    float corner = pow(pow(m.x, 2.4) + pow(m.y, 2.4), 1 / 2.4);
    return min(max(q.x, q.y), 0) + corner - r;
}
float3 field(float2 p) {
    float d = 1e5, tint = 0, op = 0;
    [loop] for (int i = 0; i < Count; i++) {
        float e = box(p - Rect[i].xy, Rect[i].zw, Prop[i].x), k = max(Prop[i].z, .001);
        float h = saturate(.5 + .5 * (d - e) / k);
        d = lerp(d, e, h) - k * h * (1 - h); tint = lerp(tint, Prop[i].y, h); op = lerp(op, Prop[i].w, h);
    }
    return float3(d, tint, op);
}
float3 bg(float2 p, float lod) { return Bg.SampleLevel(S, (p + Origin) / Wall, lod).rgb; }
float3 blur(float2 p, float r) {
    float lod = max(log2(max(r * .42, 1)) - LodBias, 0), w = 0; float3 s = 0;
    [loop] for (int i = 0; i < 16; i++) {
        float f = (i + .5) / 16, a = i * 2.39996, g = exp(-f * 1.6), sn, cs; sincos(a, sn, cs);
        s += bg(p + float2(cs, sn) * sqrt(f) * r, lod) * g; w += g;
    }
    return s / w;
}
float3 vivid(float3 c, float k) { return max(lerp(dot(c, float3(.299, .587, .114)).xxx, c, k), 0); }

float4 PSGlass(float4 pos : SV_Position) : SV_Target {
    float2 p = pos.xy; float dark = TintRgb.w; float4 o = 0;
    float3 f = field(p); float d = f.x;

    if (d < 60 * Px && d > -1.5) {
        float sh = field(p - float2(0, 9 * Px)).x;
        o.a = lerp(.10, .30, dark) * exp(-max(sh, 0) / (15 * Px)) * smoothstep(60 * Px, 30 * Px, d) * f.z * Shadow;
    }
    if (d < 1) {
        float2 n = float2(field(p + float2(1, 0)).x - d, field(p + float2(0, 1)).x - d);
        n /= max(length(n), 1e-4);
        float e = 1 - saturate(-d / (21 * Px)), bend = e * e * e * Refract * 46 * Px, r = Blur * Px * lerp(1, .35, e * Full);
        float3 g;
        [branch] if (Full > .5 && bend > .6) g = float3(blur(p - n * bend * .90, r).r, blur(p - n * bend, r).g, blur(p - n * bend * 1.12, r).b);
        else g = blur(p - n * bend, r);
        g = lerp(vivid(g, 1.35), TintRgb.rgb, f.y * lerp(1, .62, e * e * Full));
        float lit = dot(n, Light), rim = smoothstep(1.7 * Px, 0, abs(d + Px)), face = pow(max(lit, 0), 2.5), back = pow(max(-lit, 0), 3);
        g += rim * (face * .85 + back * .42 + .10) * lerp(.95, .62, dark);
        g += e * e * e * e * (face * .20 + back * .10) * Full;
        g -= rim * (1 - face) * (1 - back) * .05 * (1 - dark);
        float a = smoothstep(.7, -.7, d) * f.z;
        o = float4(saturate(g) * a, a + o.a * (1 - a));
    }

    float2 c = (p - ClockRect.xy) / max(ClockRect.zw, 1);
    [branch] if (all(c > .002) && all(c < .998) && ClockRect.z > 1) {
        float cd = InkRgb.w, m = Clock.SampleLevel(S, float2(c.x, c.y * .5), 0).r;
        float2 q = float2(c.x, .5 + c.y * .5), s = 2.2 * Px / ClockRect.zw * float2(1, .5);
        float h = Clock.SampleLevel(S, q, 0).r;
        float2 gr = float2(Clock.SampleLevel(S, q + float2(s.x, 0), 0).r - Clock.SampleLevel(S, q - float2(s.x, 0), 0).r,
                           Clock.SampleLevel(S, q + float2(0, s.y), 0).r - Clock.SampleLevel(S, q - float2(0, s.y), 0).r);
        float2 n = -gr / max(length(gr), 1e-4);
        float sa = lerp(.05, .30, cd) * h; o = float4(o.rgb * (1 - sa), o.a + sa * (1 - o.a));
        float edge = smoothstep(.98, .52, h);
        float3 g = vivid(blur(p - n * edge * Refract * 30 * Px, 4 * Px), 1.6);
        g = lerp(g, InkRgb.rgb, lerp(.86, .90, cd) - (c.y - .1) * .16 - .16 * edge * Full);
        float lit = dot(n, Light), rim = smoothstep(.76, .54, h);
        g += rim * (pow(max(lit, 0), 2) * .50 + pow(max(-lit, 0), 3) * .20 + .03) * lerp(.55, .45, cd);
        o = float4(o.rgb * (1 - m) + saturate(g) * m, o.a * (1 - m) + m);
    }
    return o;
}
