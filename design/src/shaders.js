// All GLSL lives here. The glass pass is written so it can be ported to HLSL.
const VERT = `#version 300 es
in vec2 a; void main(){ gl_Position = vec4(a, 0., 1.); }`;

// Draws an image so it covers the screen.
const FRAG_IMAGE = `#version 300 es
precision highp float; out vec4 o;
uniform vec2 uRes, uImg; uniform sampler2D uTex;
void main(){
  vec2 uv = gl_FragCoord.xy / uRes;
  float s = max(uRes.x / uImg.x, uRes.y / uImg.y);
  uv = (uv - .5) * uRes / (uImg * s) + .5;
  o = vec4(texture(uTex, uv).rgb, 1.);
}`;

// Lake and mountains. uDay 0 = dusk, 1 = misty morning.
const FRAG_SCENE = `#version 300 es
precision highp float; out vec4 o;
uniform vec2 uRes; uniform float uTime, uDay;
float hash(vec2 p){ p = fract(p * vec2(123.34, 456.21)); p += dot(p, p + 45.32); return fract(p.x * p.y); }
float noise(vec2 p){
  vec2 i = floor(p), f = fract(p); f = f * f * (3. - 2. * f);
  return mix(mix(hash(i), hash(i + vec2(1,0)), f.x), mix(hash(i + vec2(0,1)), hash(i + vec2(1,1)), f.x), f.y);
}
float fbm(vec2 p){ float v = 0., a = .5; for (int i = 0; i < 5; i++){ v += a * noise(p); p = p * 2.03 + 17.1; a *= .5; } return v; }
float ridge(float x, float seed){
  float v = 0., a = .5; vec2 p = vec2(x, seed);
  for (int i = 0; i < 6; i++){ v += a * (1. - abs(noise(p) * 2. - 1.)); p = p * 2.07 + 9.7; a *= .46; }
  return v;
}
const float SHORE = .235;
vec3 land(vec2 uv, float asp){
  float x = uv.x * asp, y = uv.y;
  vec3 top = mix(vec3(.035,.055,.150), vec3(.47,.66,.80), uDay);
  vec3 mid = mix(vec3(.220,.170,.370), vec3(.76,.87,.92), uDay);
  vec3 low = mix(vec3(.930,.520,.400), vec3(.99,.94,.88), uDay);
  float h = clamp((y - SHORE) / (1. - SHORE), 0., 1.);
  vec3 c = mix(low, mid, smoothstep(0., .38, h));
  c = mix(c, top, smoothstep(.28, 1., h));
  vec2 sun = vec2(.60 * asp, .43);
  float ds = length(vec2(x, y) - sun);
  vec3 glow = mix(vec3(1., .66, .46), vec3(1., .97, .90), uDay);
  c += glow * (.50 * exp(-ds * 4.2) + .10 * exp(-ds * 1.4)) * mix(.9, .45, uDay);
  c = mix(c, mix(vec3(1., .86, .72), vec3(1.), uDay), smoothstep(.0335, .0315, ds));
  float cl = fbm(vec2(x * 1.5 + uTime * .010, y * 6.5 - x * .35));
  cl = smoothstep(.50, .86, cl) * smoothstep(.12, .45, h) * smoothstep(1.15, .55, h);
  c = mix(c, mix(vec3(.96, .55, .52), vec3(1.), uDay), cl * mix(.42, .72, uDay));
  vec2 g = vec2(x, y) * 210.; vec3 q3 = fract(vec3(floor(g).xyx) * vec3(.1031, .1030, .0973)); q3 += dot(q3, q3.yzx + 33.33); float st = fract((q3.x + q3.y) * q3.z);
  float tw = .65 + .35 * sin(uTime * 1.3 + st * 90.);
  c += (1. - uDay) * step(.9972, st) * smoothstep(.42, .05, length(fract(g) - .5)) * smoothstep(.45, .9, h) * tw * (1. - cl);
  vec3 haze = mix(vec3(.70, .400, .420), vec3(.93, .94, .93), uDay);
  vec3 dark = mix(vec3(.035, .040, .095), vec3(.21, .37, .42), uDay);
  for (int i = 0; i < 5; i++){
    float k = float(i) / 4.;
    float base = SHORE + mix(.165, .000, k);
    float amp = mix(.205, .085, k);
    float r = base + amp * (ridge(x * mix(1.25, 2.6, k) + float(i) * 5.3, float(i) * 3.7) - .38);
    float m = smoothstep(.0011, -.0011, y - r);
    vec3 lc = mix(haze, dark, pow(k, .8) * .92 + .10);
    float fog = smoothstep(.12, -.02, y - base + .035) * (1. - k * .55);
    lc = mix(lc, haze, fog * .75);
    c = mix(c, lc, m);
  }
  return c;
}
void main(){
  vec2 uv = gl_FragCoord.xy / uRes; float asp = uRes.x / uRes.y; vec3 c;
  if (uv.y > SHORE) c = land(uv, asp);
  else {
    float d = (SHORE - uv.y) / SHORE;
    float w = noise(vec2(uv.x * asp * 9., d * 62. / (.35 + d) - uTime * .55)) - .5;
    float w2 = noise(vec2(uv.x * asp * 34., d * 150. / (.35 + d) + uTime * .8)) - .5;
    vec2 m = vec2(uv.x + (w * .012 + w2 * .004) * (.3 + d), SHORE + (SHORE - uv.y) * 1.25 + (w * .030 + w2 * .010) * d);
    c = land(m, asp) * mix(.80, .95, uDay);
    c = mix(c, mix(vec3(.050, .055, .130), vec3(.44, .61, .67), uDay), .22 + .45 * d);
    c += .025 * smoothstep(.006, .0, SHORE - uv.y);
  }
  c += (hash(gl_FragCoord.xy + fract(uTime)) - .5) / 200.;
  o = vec4(c, 1.);
}`;

// Shrinks the wallpaper so JS can read brightness and colour cheaply.
const FRAG_PROBE = `#version 300 es
precision highp float; out vec4 o; uniform sampler2D uBg; uniform vec2 uRes; uniform float uLod;
void main(){ o = vec4(textureLod(uBg, gl_FragCoord.xy / uRes, uLod).rgb, 1.); }`;

const MAX_PANELS = 16;
const FRAG_GLASS = `#version 300 es
precision highp float; out vec4 o;
#define N ${MAX_PANELS}
uniform sampler2D uBg, uClock;
uniform vec2 uRes, uLight;
uniform float uPx;                 // device pixels per design pixel
uniform vec4 uRect[N];             // centre.xy, half size.xy, device px, y down
uniform vec4 uProp[N];             // radius, tint amount, merge distance, unused
uniform int uCount;
uniform vec3 uTint, uClockInk;
uniform vec4 uClockRect;           // x, y, w, h, device px
uniform float uBlur, uRefract, uDark, uFull;

float box(vec2 p, vec2 b, float r){
  r = min(r, min(b.x, b.y));
  vec2 q = abs(p) - b + r, m = max(q, 0.);
  float corner = pow(pow(m.x, 2.4) + pow(m.y, 2.4), 1. / 2.4);   // softer than a circular corner
  return min(max(q.x, q.y), 0.) + corner - r;
}
// Smooth union: panels with a merge distance flow into each other like water.
vec2 field(vec2 p){
  float d = 1e5, tint = 0.;
  for (int i = 0; i < N; i++){
    if (i >= uCount) break;
    float e = box(p - uRect[i].xy, uRect[i].zw, uProp[i].x);
    float k = max(uProp[i].z, .001);
    float h = clamp(.5 + .5 * (d - e) / k, 0., 1.);
    d = mix(d, e, h) - k * h * (1. - h);
    tint = mix(tint, uProp[i].y, h);
  }
  return vec2(d, tint);
}
vec3 bg(vec2 p, float lod){ return textureLod(uBg, vec2(p.x, uRes.y - p.y) / uRes, lod).rgb; }
vec3 blur(vec2 p, float r){
  if (r < 1.) return bg(p, 0.);
  vec3 s = vec3(0.); float lod = max(log2(r * .42), 0.), w = 0.;
  for (int i = 0; i < 16; i++){
    float f = (float(i) + .5) / 16., a = float(i) * 2.39996;
    float g = exp(-f * 1.6);
    s += bg(p + vec2(cos(a), sin(a)) * sqrt(f) * r, lod) * g; w += g;
  }
  return s / w;
}
vec3 vivid(vec3 c, float k){ return max(mix(vec3(dot(c, vec3(.299, .587, .114))), c, k), 0.); }

void main(){
  vec2 p = vec2(gl_FragCoord.x, uRes.y - gl_FragCoord.y);
  vec3 col = bg(p, 0.);
  vec2 f = field(p); float d = f.x;

  if (d < 60. * uPx && d > -1.5){
    float sh = field(p - vec2(0., 9. * uPx)).x;
    col *= 1. - mix(.10, .30, uDark) * exp(-max(sh, 0.) / (15. * uPx)) * smoothstep(-1., 1., d);
  }
  if (d < 1.){
    vec2 n = vec2(field(p + vec2(1., 0.)).x - d, field(p + vec2(0., 1.)).x - d);
    n /= max(length(n), 1e-4);
    float bevel = 21. * uPx, e = 1. - clamp(-d / bevel, 0., 1.);
    float bend = e * e * e * uRefract * 46. * uPx;
    float r = uBlur * uPx * mix(1., .35, e * uFull);
    vec3 g;
    if (uFull > .5 && bend > .6){
      g.r = blur(p - n * bend * .90, r).r;
      g.g = blur(p - n * bend, r).g;
      g.b = blur(p - n * bend * 1.12, r).b;
    } else g = blur(p - n * bend, r);
    g = vivid(g, 1.35);
    g = mix(g, uTint, f.y * mix(1., .62, e * e * uFull));
    // Light catches the rim facing it, and leaves a fainter return on the far side.
    float lit = dot(n, uLight);
    float line = smoothstep(1.7 * uPx, 0., abs(d + 1.0 * uPx));
    float face = pow(max(lit, 0.), 2.5), back = pow(max(-lit, 0.), 3.);
    g += line * (face * .85 + back * .42 + .10) * mix(.95, .62, uDark);
    g += e * e * e * e * (face * .20 + back * .10) * uFull;
    g -= line * (1. - face) * (1. - back) * .05 * (1. - uDark);
    col = mix(col, g, smoothstep(.7, -.7, d));
  }

  vec2 c = (p - uClockRect.xy) / uClockRect.zw;
  if (all(greaterThan(c, vec2(.002))) && all(lessThan(c, vec2(.998)))){
    float m = texture(uClock, vec2(c.x, c.y * .5)).r;
    vec2 q = vec2(c.x, .5 + c.y * .5); vec2 s = vec2(2.2 * uPx) / uClockRect.zw * vec2(1., .5);
    float h = texture(uClock, q).r;
    vec2 gr = vec2(texture(uClock, q + vec2(s.x, 0.)).r - texture(uClock, q - vec2(s.x, 0.)).r,
                   texture(uClock, q + vec2(0., s.y)).r - texture(uClock, q - vec2(0., s.y)).r);
    float gl = length(gr); vec2 n = -gr / max(gl, 1e-4); float slope = clamp(gl * 3.2, 0., 1.);
    col *= 1. - mix(.05, .22, uDark) * h * (1. - m);
    if (m > .003){
      // Clear body, bright bevel: the digits read as cut glass, not as embossed paint.
      float edge = smoothstep(.98, .52, h);
      vec3 g = vivid(blur(p - n * edge * uRefract * 30. * uPx, 4. * uPx), 1.6);
      float shade = (c.y - .1) * .16;
      g = mix(g, uClockInk, mix(.86, .90, uDark) - shade - .16 * edge * uFull);
      float lit = dot(n, uLight), rim = smoothstep(.76, .54, h);
      g += rim * (pow(max(lit, 0.), 2.) * .50 + pow(max(-lit, 0.), 3.) * .20 + .03) * mix(.55, .45, uDark);
      col = mix(col, g, m);
    }
  }
  o = vec4(col, 1.);
}`;
