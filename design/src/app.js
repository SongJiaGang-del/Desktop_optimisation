const $ = (s, r = document) => r.querySelector(s), $$ = (s, r = document) => [...r.querySelectorAll(s)];
const clamp = (v, a = 0, b = 1) => Math.min(b, Math.max(a, v)), lerp = (a, b, t) => a + (b - a) * t;
const ic = (id, cls = '') => `<svg class="ic ${cls}"><use href="#i-${id}"/></svg>`;
const esc = s => s.replace(/[&<>"]/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));
const still = matchMedia('(prefers-reduced-motion:reduce)').matches;
const app = n => APPS.find(a => a.name === n);

/* ---------- State ---------- */
const KEY = 'glass-desktop-mockup-1';
const WIDGETS = {
  weather: { name: '天气', icon: 'cloudsun', from: 10 },
  agenda: { name: '日程和待办', icon: 'check', from: 5 },
  media: { name: '音乐', icon: 'media', from: 24 },
  system: { name: '系统状态', icon: 'system', from: 38 },
};
const MODES = { work: { name: '工作', icon: 'work' }, focus: { name: '专注', icon: 'focus' }, fun: { name: '娱乐', icon: 'fun' } };
const S = {
  mode: 'work',
  modes: {
    work: { d: 64, on: { weather: true, agenda: true, media: true, system: true } },
    focus: { d: 12, on: { weather: false, agenda: true, media: false, system: false } },
    fun: { d: 58, on: { weather: true, agenda: false, media: true, system: true } },
  },
  lock: {}, place: { weather: ['L', 0], agenda: ['L', 1], media: ['R', 0], system: ['R', 1] },
  sources: { Obsidian: true, 本地清单: true },
  clarity: 56, refract: 70, tone: 'auto', perf: 'auto', city: '北京',
  power: 'ac', screen: 'main', wall: USER_WALL ? 'mine' : 'dusk',
};
try { Object.assign(S, JSON.parse(localStorage.getItem(KEY) || '{}')); } catch { }
const save = () => { try { localStorage.setItem(KEY, JSON.stringify(S)); } catch { } };
const mode = () => S.modes[S.mode];
const full = () => S.perf === 'fx' || (S.perf === 'auto' && S.power === 'ac');
const level = w => S.lock[w] ?? mode().d;

/* ---------- WebGL ---------- */
const cv = $('#gl');
const gl = cv.getContext('webgl2', { antialias: false, alpha: false, powerPreference: 'high-performance', preserveDrawingBuffer: true });
if (!gl) document.body.classList.add('nogl');
const G = {};
function program(fs) {
  const p = gl.createProgram();
  for (const [t, src] of [[gl.VERTEX_SHADER, VERT], [gl.FRAGMENT_SHADER, fs]]) {
    const s = gl.createShader(t); gl.shaderSource(s, src); gl.compileShader(s);
    if (!gl.getShaderParameter(s, gl.COMPILE_STATUS)) console.error(gl.getShaderInfoLog(s));
    gl.attachShader(p, s);
  }
  gl.bindAttribLocation(p, 0, 'a'); gl.linkProgram(p);
  const u = {}, n = gl.getProgramParameter(p, gl.ACTIVE_UNIFORMS);
  for (let i = 0; i < n; i++) { const k = gl.getActiveUniform(p, i).name.replace('[0]', ''); u[k] = gl.getUniformLocation(p, k); }
  return { p, u };
}
function texture(min) {
  const t = gl.createTexture(); gl.bindTexture(gl.TEXTURE_2D, t);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, min); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
  gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.MIRRORED_REPEAT); gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.MIRRORED_REPEAT);
  return t;
}
const PROBE = [48, 30];
let W = 0, H = 0, K = 1, dpr = 1, scale = 1, dirty = true, bgDirty = true, probeDue = true, img = null, imgSize = [1, 1];
if (gl) {
  G.image = program(FRAG_IMAGE); G.scene = program(FRAG_SCENE); G.probe = program(FRAG_PROBE); G.glass = program(FRAG_GLASS);
  gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
  gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 3, -1, -1, 3]), gl.STATIC_DRAW);
  gl.enableVertexAttribArray(0); gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
  G.bg = texture(gl.LINEAR_MIPMAP_LINEAR); G.bgF = gl.createFramebuffer();
  G.small = texture(gl.LINEAR); G.smallF = gl.createFramebuffer();
  gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, ...PROBE, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
  gl.bindFramebuffer(gl.FRAMEBUFFER, G.smallF); gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, G.small, 0);
  G.clock = texture(gl.LINEAR); G.img = texture(gl.LINEAR);
}
const tri = () => gl.drawArrays(gl.TRIANGLES, 0, 3);

function resize() {
  dpr = Math.min(devicePixelRatio || 1, 2);
  scale = Math.min(innerHeight / 1067, innerWidth / 1500);
  W = innerWidth / scale; H = innerHeight / scale; K = scale * dpr;
  $('#stage').style.cssText = `width:${W}px;height:${H}px;transform:scale(${scale})`;
  cv.width = Math.round(innerWidth * dpr); cv.height = Math.round(innerHeight * dpr);
  if (gl) {
    gl.bindTexture(gl.TEXTURE_2D, G.bg);
    gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA8, cv.width, cv.height, 0, gl.RGBA, gl.UNSIGNED_BYTE, null);
    gl.bindFramebuffer(gl.FRAMEBUFFER, G.bgF);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, G.bg, 0);
  }
  bgDirty = probeDue = true; drawClock(); layout();
}
function drawBg(t) {
  const isImg = S.wall === 'mine' || S.wall === 'file';
  if (isImg && !img) return;
  gl.bindFramebuffer(gl.FRAMEBUFFER, G.bgF); gl.viewport(0, 0, cv.width, cv.height);
  const { p, u } = isImg ? G.image : G.scene; gl.useProgram(p);
  gl.uniform2f(u.uRes, cv.width, cv.height);
  if (isImg) { gl.uniform2f(u.uImg, ...imgSize); gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, G.img); gl.uniform1i(u.uTex, 0); }
  else { gl.uniform1f(u.uTime, full() && !still ? t : 40); gl.uniform1f(u.uDay, S.wall === 'mist' ? 1 : 0); }
  tri();
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, G.bg); gl.generateMipmap(gl.TEXTURE_2D);
  bgDirty = false; dirty = true;
  if (probeDue) { probeDue = false; probe(); }
}

/* ---------- Colour taken from the wallpaper ---------- */
let lum = new Float32Array(PROBE[0] * PROBE[1]).fill(.6), tone = 'light', hue = 150, chroma = .1, tint = [1, 1, 1], ink = [0, 0, 0];
const lin = c => c <= .04045 ? c / 12.92 : ((c + .055) / 1.055) ** 2.4;
function oklab(r, g, b) {
  r = lin(r); g = lin(g); b = lin(b);
  const l = Math.cbrt(.4122 * r + .5363 * g + .0515 * b), m = Math.cbrt(.2119 * r + .6807 * g + .1074 * b), s = Math.cbrt(.0883 * r + .2817 * g + .6300 * b);
  return [.2105 * l + .7936 * m - .0041 * s, 1.978 * l - 2.4286 * m + .4506 * s, .0259 * l + .7828 * m - .8087 * s];
}
function rgb(L, C, h) {
  const a = C * Math.cos(h * Math.PI / 180), b = C * Math.sin(h * Math.PI / 180);
  const l = (L + .3963 * a + .2158 * b) ** 3, m = (L - .1056 * a - .0639 * b) ** 3, s = (L - .0895 * a - 1.2915 * b) ** 3;
  return [4.0767 * l - 3.3077 * m + .2310 * s, -1.2684 * l + 2.6098 * m - .3413 * s, -.0042 * l - .7034 * m + 1.7076 * s]
    .map(c => clamp(c <= .0031 ? 12.92 * c : 1.055 * Math.max(c, 0) ** (1 / 2.4) - .055));
}
function probe() {
  const px = new Uint8Array(PROBE[0] * PROBE[1] * 4);
  gl.bindFramebuffer(gl.FRAMEBUFFER, G.smallF); gl.viewport(0, 0, ...PROBE); gl.useProgram(G.probe.p);
  gl.uniform2f(G.probe.u.uRes, ...PROBE); gl.uniform1f(G.probe.u.uLod, Math.log2(cv.width / PROBE[0])); gl.uniform1i(G.probe.u.uBg, 0); tri();
  gl.readPixels(0, 0, ...PROBE, gl.RGBA, gl.UNSIGNED_BYTE, px);
  const bins = Array.from({ length: 24 }, () => [0, 0, 0]); let sum = 0;
  for (let i = 0; i < lum.length; i++) {
    const [r, g, b] = [px[i * 4] / 255, px[i * 4 + 1] / 255, px[i * 4 + 2] / 255];
    lum[i] = .299 * r + .587 * g + .114 * b; sum += lum[i];
    const [, A, B] = oklab(r, g, b), C = Math.hypot(A, B), h = (Math.atan2(B, A) * 180 / Math.PI + 360) % 360, k = bins[Math.floor(h / 15) % 24], w = Math.max(C - .022, 0) ** 1.5;   // ignore near-grey areas, however large
    k[0] += w; k[1] += A * w; k[2] += B * w;
  }
  const best = bins.reduce((a, b) => b[0] > a[0] ? b : a);
  hue = (Math.atan2(best[2], best[1]) * 180 / Math.PI + 360) % 360;
  chroma = clamp(Math.hypot(best[1], best[2]) / (best[0] || 1) * 1.8, .10, .15);
  if (hue > 95 && hue < 150) hue = lerp(hue, 152, .75);   // yellow-greens turn muddy once darkened for text
  G.mean = sum / lum.length; applyTone();
}
function applyTone() {
  tone = S.tone === 'auto' ? (G.mean > .54 ? 'light' : 'dark') : S.tone;
  const root = document.documentElement; root.dataset.tone = tone;
  root.style.setProperty('--h', hue.toFixed(1)); root.style.setProperty('--c', chroma.toFixed(3));
  tint = tone === 'light' ? rgb(.985, .008, hue) : rgb(.19, .022, hue);
  ink = tone === 'light' ? rgb(.34, .075, hue) : rgb(.99, .012, hue);
  tintPanels(); dirty = true;
}
// Average wallpaper brightness under a rectangle given in design pixels.
function under(x, y, w, h) {
  const [pw, ph] = PROBE; let s = 0, n = 0;
  for (let j = Math.floor(clamp(y / H) * ph); j <= Math.min(ph - 1, Math.floor(clamp((y + h) / H) * ph)); j++)
    for (let i = Math.floor(clamp(x / W) * pw); i <= Math.min(pw - 1, Math.floor(clamp((x + w) / W) * pw)); i++) { s += lum[(ph - 1 - j) * pw + i]; n++; }
  return n ? s / n : .5;
}

/* ---------- Panels with springs ---------- */
const P = {};
function panel(id, el, r, extra = 0) { P[id] = { id, el, r, extra, x: 0, y: 0, w: 0, h: 0, vx: 0, vy: 0, vw: 0, vh: 0, tx: 0, ty: 0, tw: 0, th: 0, on: false, k: 0, a: .3 }; }
panel('left', $('#pLeft'), 18, .06); panel('mid', $('#pMid'), 18, .06); panel('right', $('#pRight'), 18, .06);
for (const w in WIDGETS) panel(w, $(`[data-w=${w}]`), 27);
panel('dock', null, 25); panel('bulge', null, 60);
panel('search', $('#pSearch'), 30, .30); panel('settings', $('#pSettings'), 30, .34);

function tintPanels() {
  const base = lerp(.66, .10, S.clarity / 100);
  for (const p of Object.values(P)) {
    const L = under(p.tx, p.ty, p.tw, p.th);
    const need = tone === 'light' ? (.76 - L) / (.98 - L) : (L - .25) / Math.max(L - .07, .01);
    p.ta = clamp(Math.max(base + p.extra, need), 0, .92);
  }
}
function target(p, x, y, w, h) {
  if (!p.on) { p.on = true; if (p.w < 2) { Object.assign(p, { x: x + w / 2 - 14, y, w: 28, h: 14, vx: 0, vy: 0, vw: 0, vh: 0 }); if (p.origin) { p.x = p.origin[0] - 14; p.y = p.origin[1]; } } }
  Object.assign(p, { tx: x, ty: y, tw: w, th: h });
}
// A leaving panel is pulled back into whatever it came from.
function leave(p, x, y) { if (p.on) { p.on = false; Object.assign(p, { tx: x - 8, ty: y, tw: 16, th: 8 }); } }
function step(p, dt) {
  const lite = !full(), st = lite ? 420 : 230, da = lite ? 41 : 23; let move = 0;
  for (const k of ['x', 'y', 'w', 'h']) {
    const t = p['t' + k], v = 'v' + k;
    if (still) { move += Math.abs(p[k] - t); p[k] = t; continue; }
    p[v] += ((t - p[k]) * st - p[v] * da) * dt; p[k] += p[v] * dt;
    if (Math.abs(p[v]) < .6 && Math.abs(t - p[k]) < .06) { p[k] = t; p[v] = 0; } else move += Math.abs(p[v]) * .016 + Math.abs(t - p[k]) * .1;
  }
  if (p.ta != null && Math.abs(p.ta - p.a) > .002) { p.a += (p.ta - p.a) * Math.min(1, dt * 10); move += .1; }
  const k = lerp(p.k, clamp(move * 5 - .4, 0, 46), .22); if (k < .3) p.k = 0; else { p.k = k; move += .01; }
  return move;
}

/* ---------- Layout ---------- */
let menuOpen = false, sheet = null, drag = null;
const GAP = 14, EDGE = 26, TOP = 10;
function reveal(root, lv) { for (const e of $$('[data-at]', root)) { const h = lv < +e.dataset.at; if (e.hidden !== h) e.hidden = h; } }
const natural = (p, w) => { const i = p.el.firstElementChild; if (w) i.style.width = w + 'px'; return [i.offsetWidth, i.offsetHeight]; };

function layout() {
  const d = mode().d, main = S.screen === 'main';
  document.body.classList.toggle('secondary', !main);
  reveal(P.right.el, d); reveal(P.left.el, d);
  let [w] = natural(P.left); target(P.left, EDGE - 8, TOP, w, 36);
  [w] = natural(P.right); target(P.right, W - w - EDGE + 8, TOP, w, 36);
  if (main) {
    const mw = menuOpen ? 430 : $('#midMini').offsetWidth, mh = menuOpen ? $('#midFull').offsetHeight : 36;
    P.mid.r = menuOpen ? 27 : 18; target(P.mid, (W - mw) / 2, TOP, mw, mh);
  } else leave(P.mid, W / 2, TOP);

  // Clock: the one thing that never leaves.
  const size = lerp(168, 104, d / 100), t = $('#clockText'); G.csize = size;
  const cw = clockRatio * size, cx = EDGE + 8, cy = 66;
  G.cr = [cx - size * .12, cy - size * .1, cw + size * .24, size * 1.2];
  $('#clock').style.transform = `translate(${cx}px,${cy}px)`; t.style.fontSize = size + 'px';
  $('#clockDate').style.transform = `translate(3px,${size * .98}px)`;
  drawDate(d);

  // Widget columns.
  const col = lerp(322, 356, d / 100), cols = { L: [EDGE, cy + size * .98 + 48], R: [W - EDGE - col, TOP + 36 + 22] };
  const list = Object.keys(WIDGETS).sort((a, b) => S.place[a][1] - S.place[b][1]);
  let prev = { L: null, R: null };
  for (const id of list) {
    const p = P[id], lv = level(id), c = cols[S.place[id][0]], side = S.place[id][0];
    const show = main && mode().on[id] && lv >= (S.lock[id] != null ? 0 : WIDGETS[id].from);
    if (id === 'agenda') drawTodo(lv);
    reveal(p.el, lv);
    if (!show) { leave(p, c[0] + col / 2, Math.max(c[1] - GAP - 14, 40)); continue; }
    p.origin = [c[0] + col / 2, Math.max(c[1] - GAP - 16, 40)];
    const [, h] = natural(p, col);
    if (drag?.id === id && drag.moved) Object.assign(p, { on: true, tx: drag.x, ty: drag.y, tw: col, th: h });
    else target(p, c[0], c[1], col, h);
    c[1] += h + GAP; prev[side] = p;
  }
  // Sheets.
  for (const id of ['search', 'settings']) {
    const p = P[id];
    if (sheet === id) { const [sw, sh] = natural(p); p.origin = [W / 2, 60]; target(p, (W - sw) / 2, id === 'search' ? H * .19 : Math.max(120, (H - sh) / 2 - 40), sw, sh); }
    else leave(p, W / 2, 60);
    p.el.classList.toggle('show', sheet === id);
  }
  tintPanels(); wake();
}

/* ---------- Clock ---------- */
let clockRatio = 2.2, clockStr = '';
const pad = n => String(n).padStart(2, '0');
const CLOCK_FONT = '600 {}px Bahnschrift, "DIN Alternate", "Segoe UI Variable Display", sans-serif';
function drawClock() {
  const n = new Date(); clockStr = `${pad(n.getHours())}:${pad(n.getMinutes())}`;
  $('#clockText').textContent = $('#barTime').textContent = clockStr; $('#clockText').dateTime = clockStr;
  const px = 256, c = document.createElement('canvas'), x = c.getContext('2d');
  x.font = CLOCK_FONT.replace('{}', px);
  const colon = px * .27, adv = g => g === ':' ? colon : x.measureText(g).width * (g === '1' ? .92 : .985);
  const wid = [...clockStr].reduce((a, g) => a + adv(g), 0); clockRatio = wid / px;
  const cw = Math.round(wid + px * .24), ch = Math.round(px * 1.2); c.width = cw; c.height = ch * 2;
  const put = y => {
    x.font = CLOCK_FONT.replace('{}', px); x.textAlign = 'center'; x.textBaseline = 'alphabetic'; x.fillStyle = '#fff';
    let at = px * .12;
    for (const g of clockStr) {
      const a = adv(g);
      if (g === ':') { for (const k of [.36, .66]) { x.beginPath(); x.arc(at + a / 2, y + px * (.1 + k), px * .058, 0, 7); x.fill(); } }
      else x.fillText(g, at + a / 2, y + px * .96);
      at += a;
    }
  };
  x.fillStyle = '#000'; x.fillRect(0, 0, cw, ch * 2); put(0);
  x.save(); x.beginPath(); x.rect(0, ch, cw, ch); x.clip(); x.filter = 'blur(7px)'; put(ch); x.restore();
  if (gl) { gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, G.clock); gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, false); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, c); }
  dirty = true;
}
function drawDate(d) {
  const n = new Date(); let s = new Intl.DateTimeFormat('zh-CN', { month: 'long', day: 'numeric', weekday: 'long' }).format(n);
  if (d >= 26) {
    const q = new Intl.DateTimeFormat('zh-u-ca-chinese', { month: 'long', day: 'numeric' }).formatToParts(n), day = +q.find(e => e.type === 'day').value;
    const u = '一二三四五六七八九十', nm = day <= 10 ? '初' + u[day - 1] : day < 20 ? '十' + u[day - 11] : day === 20 ? '二十' : day < 30 ? '廿' + u[day - 21] : '三十';
    s += `，农历${q.find(e => e.type === 'month').value}${nm}`;
  }
  $('#clockDate').textContent = s;
}

/* ---------- Weather (sample) ---------- */
{
  const T = [6, 8, 9, 8, 6, 4, 3, 2], h0 = new Date().getHours(), y = t => 50 - (t - 2) / 7 * 32, pts = T.map((t, i) => [9 + i * 40.3, y(t)]);
  const path = pts.reduce((s, [x, v], i) => i ? s + ` C${pts[i - 1][0] + 18} ${pts[i - 1][1]} ${x - 18} ${v} ${x} ${v}` : `M${x} ${v}`, '');
  $('#wxHours').innerHTML = `<svg viewBox="0 0 300 58"><path d="${path}" fill="none" stroke="var(--accent)" stroke-width="2.4" stroke-linecap="round"/>${pts.map(([x, v], i) => `<text x="${x}" y="${v - 9}" text-anchor="middle" font-size="12.5" font-family="Bahnschrift" fill="currentColor">${T[i]}°</text>`).join('')}</svg><div class="hr num">${T.map((_, i) => `<span>${i ? pad((h0 + i * 2) % 24) + '时' : '现在'}</span>`).join('')}</div>`;
  const D = [['cloudsun', 9, 1], ['sun', 10, 0], ['cloud', 7, -1], ['snow', 2, -4], ['sun', 5, -3]], now = new Date();
  $('#wxDays').innerHTML = D.map(([i, hi, lo], k) => `<div><small>${k ? '周' + '日一二三四五六'[(now.getDay() + k) % 7] : '今天'}</small>${ic(i)}<b class="num">${hi}°</b><small class="num">${lo}°</small></div>`).join('');
}

/* ---------- Agenda (sample) ---------- */
const at = m => { const t = new Date(Date.now() + m * 6e4); t.setMinutes(Math.round(t.getMinutes() / 10) * 10); return `${pad(t.getHours())}:${pad(t.getMinutes())}`; };
let todos = [
  { t: '确认桌面设计稿', src: 'Obsidian', when: at(40) }, { t: '导出视频初稿', src: '本地清单', when: at(110) },
  { t: '写年终总结', src: 'Obsidian', when: at(200) }, { t: '整理读书笔记', src: 'Obsidian' }, { t: '备份绘图模型', src: '本地清单' }, { t: '清理下载文件夹', src: '本地清单' },
];
let todoSig = '';
function drawTodo(lv) {
  const n = lv < 20 ? 1 : Math.min(6, 2 + Math.floor((lv - 20) / 15)), all = todos.filter(t => S.sources[t.src]), left = all.filter(t => !t.done);
  const list = n === 1 ? left.slice(0, 1) : all.slice(0, n), sig = JSON.stringify([list, n === 1, lv >= 70, lv >= 34]);
  $('#agendaLeft').textContent = `还有 ${left.length} 项`;
  if (sig === todoSig) return; todoSig = sig;
  $('#todo').innerHTML = list.map(t => `<li class="${t.done ? 'done' : ''} ${t === left[0] ? 'next' : ''}"><button class="box" data-todo="${todos.indexOf(t)}" role="checkbox" aria-checked="${!!t.done}" aria-label="${esc(t.t)}">${ic('check')}</button><span class="txt">${esc(t.t)}</span>${lv >= 70 ? `<small>${t.src}</small>` : ''}${t.when ? `<span class="num">${t.when}</span>` : ''}</li>`).join('')
    || `<li class="todo-none">${Object.values(S.sources).some(Boolean) ? '今天没有待办，可以在下面添加' : '还没有选择待办来源，请到设置里打开'}</li>`;
}
$('#todo').onclick = e => { const b = e.target.closest('[data-todo]'); if (b) { const t = todos[b.dataset.todo]; t.done = !t.done; layout(); } };
$('#todoForm').onsubmit = e => { e.preventDefault(); const v = $('#todoInput').value.trim(); if (!v) return; todos.unshift({ t: v, src: '本地清单' }); S.sources['本地清单'] = true; $('#todoInput').value = ''; layout(); };

/* ---------- Media (sample) ---------- */
const TR = [['示例曲目一', '本地音乐', 214, 'conic-gradient(from 210deg at 30% 70%,#f6b8a4,#7f8fd6,#a7d8c9,#f6b8a4)'], ['示例曲目二', '本地音乐', 187, 'radial-gradient(circle at 70% 25%,#ffe3a6,#ec8f7c 40%,#4d4a86)'], ['示例曲目三', '本地音乐', 241, 'linear-gradient(150deg,#bfe6dc,#5aa0b8 55%,#23456b)']];
let tr = 0, pos = 62, playing = true;
const mmss = s => `${Math.floor(s / 60)}:${pad(Math.floor(s % 60))}`;
function drawTrack() {
  const [t, a, l, c] = TR[tr]; $('#mdTitle').textContent = t; $('#mdArtist').textContent = a; $('#cover').style.background = c; $('#mdLen').textContent = mmss(l);
  $('#mdQueue').innerHTML = [1, 2].map(i => TR[(tr + i) % 3]).map(q => `<li><span>${q[0]}</span><small class="num">${mmss(q[2])}</small></li>`).join('');
  $('#playIcon').setAttribute('href', playing ? '#i-pause' : '#i-play'); drawPos();
}
function drawPos() { const l = TR[tr][2]; $('#mdNow').textContent = mmss(pos); const s = $('#mdSeek'); s.value = pos / l * 1000; s.style.setProperty('--p', pos / l * 100 + '%'); }
$('#wMedia').addEventListener('click', e => { const b = e.target.closest('[data-md]'); if (!b) return; if (b.dataset.md === 'play') playing = !playing; else { tr = (tr + (b.dataset.md === 'next' ? 1 : 2)) % 3; pos = 0; } drawTrack(); });
$('#mdSeek').oninput = e => { pos = e.target.value / 1000 * TR[tr][2]; drawPos(); };

/* ---------- System (simulated) ---------- */
const HIST = 40, M = {
  cpu: { n: 'CPU', v: 14, lo: 5, hi: 52, t: 58, sub: () => `${Math.round(M.cpu.t)}°C` },
  gpu: { n: '显卡', v: 22, lo: 6, hi: 70, t: 51, sub: () => `${Math.round(M.gpu.t)}°C` },
  mem: { n: '内存', v: 47, lo: 42, hi: 55, sub: () => `${(M.mem.v * .317).toFixed(1)} GB` },
};
for (const m of Object.values(M)) m.h = Array.from({ length: HIST }, (_, i) => clamp(m.v + Math.sin(i * .5 + m.lo) * (m.hi - m.lo) * .16, m.lo, m.hi));
const net = Array.from({ length: 50 }, (_, i) => 1.5 + Math.abs(Math.sin(i * .37) * 3 + Math.sin(i * .11) * 2)); let up = .6;
$('#cells').innerHTML = Object.entries(M).map(([k, m]) => `<div class="cell"><svg class="lv" viewBox="0 0 100 100" preserveAspectRatio="none" aria-hidden="true"><path/><path/></svg><small>${m.n}</small><span class="num val" data-m="${k}"></span><small class="num sub" data-at="58" data-s="${k}"></small></div>`).join('');
$('#procs').innerHTML = [['Google Chrome', '1.8 GB'], ['Visual Studio Code', '910 MB'], ['Obsidian', '640 MB']].filter(([n]) => app(n)).map(([n, m]) => `<li><img src="${app(n).src}" alt=""><span>${n}</span><small class="num">${m}</small></li>`).join('');
function curve(a, fx, fy) { let s = ''; a.forEach((v, i) => { const x = fx(i), y = fy(v); if (!i) s = `M${x} ${y}`; else { const px = fx(i - 1), py = fy(a[i - 1]), m = (x + px) / 2; s += ` C${m} ${py} ${m} ${y} ${x} ${y}`; } }); return s; }
function tick() {
  for (const [k, m] of Object.entries(M)) {
    const last = m.h.at(-1); m.v = clamp(last + (Math.random() - .5) * (m.hi - m.lo) * .24 + ((m.lo * .7 + m.hi * .3) - last) * .12, m.lo, m.hi); m.h.push(m.v); m.h.shift();
    if (m.t) m.t = lerp(m.t, 46 + m.v * .5, .1);
    const line = curve(m.h, i => i / (HIST - 1) * 100, v => 100 - v * .46), [a, b] = $(`[data-m=${k}]`).parentNode.querySelectorAll('path');
    a.setAttribute('d', line + ' L100 101 L0 101Z'); b.setAttribute('d', line);
    $(`[data-m=${k}]`).innerHTML = `${Math.round(m.v)}<i>%</i>`; $(`[data-s=${k}]`).textContent = m.sub();
  }
  net.push(clamp(net.at(-1) + (Math.random() - .5) * 2.4, .3, 8)); net.shift(); up = clamp(up + (Math.random() - .5) * .3, .1, 1.6);
  $('#netSvg path').setAttribute('d', curve(net, i => i / 49 * 200, v => 38 - v / 8.4 * 36));
  for (const e of $$('[data-v=down]')) e.textContent = net.at(-1).toFixed(1) + ' MB/s';
  for (const e of $$('[data-v=up]')) e.textContent = up.toFixed(1) + ' MB/s';
  $('[data-v=cpu]').textContent = Math.round(M.cpu.v) + '%';
  if (playing) { pos += 1; if (pos >= TR[tr][2]) { tr = (tr + 1) % 3; pos = 0; drawTrack(); } else drawPos(); }
  const n = new Date(); if (`${pad(n.getHours())}:${pad(n.getMinutes())}` !== clockStr) { drawClock(); layout(); }
}

/* ---------- Dock ---------- */
const DOCK = ['#search', '|', 'Google Chrome', 'Visual Studio Code', 'Obsidian', 'Codex', '微信', 'QQ', 'QQ音乐', '剪映专业版', '绘世启动器', 'Steam', '|', '#files', '#bin'].filter(n => n === '|' || n[0] === '#' || app(n));
const GLYPH = { '#search': ['search', '搜索'], '#files': ['files', '桌面文件'], '#bin': ['bin', '回收站'] };
const running = new Set(['Google Chrome', 'Obsidian', '微信', 'QQ音乐']); let front = 'Obsidian';
const tile = a => `<span class="tile ${a.full ? 'full' : ''}" ${a.full ? `style="background:${a.colour}"` : ''}><img src="${a.src}" alt="" draggable="false"></span>`;
const dock = $('#dock'), items = DOCK.map(n => {
  const el = document.createElement(n === '|' ? 'i' : 'button'); el.className = n === '|' ? 'sep' : '';
  const label = GLYPH[n]?.[1] ?? n;
  if (n !== '|') { el.innerHTML = (GLYPH[n] ? `<span class="tile glyph">${ic(GLYPH[n][0])}</span>` : tile(app(n))) + '<i class="dot"></i>'; el.setAttribute('aria-label', label); el.onclick = () => launch(n, el); }
  dock.append(el); return { n, el, label, s: 1, sep: n === '|' };
});
const BASE = 50, DG = 10; let px = -1e4, py = -1e4, hover = 0;
function stepDock() {
  const main = S.screen === 'main', bw = items.reduce((a, i) => a + (i.sep ? 9 : BASE) + DG, -DG), top = H - 14 - 70;
  const inside = main && py > top - (hover > .1 ? 34 : 0) && py < H && px > W / 2 - bw / 2 - 26 && px < W / 2 + bw / 2 + 26 && !drag;
  let move = 0; const h2 = still ? +inside : lerp(hover, +inside, .2); move += Math.abs(h2 - hover); hover = Math.abs(h2 - inside) < .003 ? +inside : h2;
  let c = W / 2 - bw / 2;
  for (const i of items) {
    const w = i.sep ? 9 : BASE, mid = c + w / 2; c += w + DG;
    const g = i.sep || !full() ? 0 : Math.exp(-(((px - mid) / 74) ** 2)), t = 1 + .42 * g * hover, s = still ? t : lerp(i.s, t, .34);
    move += Math.abs(s - i.s); i.s = s;
  }
  const tot = items.reduce((a, i) => a + (i.sep ? 9 : BASE * i.s) + DG, -DG); let x = W / 2 - tot / 2, near = null, best = 1e9;
  for (const i of items) {
    const w = i.sep ? 9 : BASE * i.s; i.cx = x + w / 2;
    i.el.style.transform = i.sep ? `translate(${i.cx}px,${H - 14 - 53}px)` : `translate(${i.cx - BASE / 2}px,${H - 14 - 60}px) scale(${i.s})`;
    if (!i.sep && Math.abs(px - i.cx) < best) { best = Math.abs(px - i.cx); near = i; } x += w + DG;
  }
  const p = P.dock; p.on = main; Object.assign(p, { x: W / 2 - tot / 2 - 13, y: main ? top : H + 60, w: tot + 26, h: 70, k: 0 }); p.tx = p.x; p.ty = p.y; p.tw = p.w; p.th = p.h;
  // The glass swells around the icon under the pointer.
  const b = P.bulge, k = hover * clamp((near.s - 1) / .42), r = 38; b.on = main && k > .02; b.k = 44 * k; b.a = p.a;
  const nx = near.cx; b.w = b.h = r * 2; b.x = (b.on && b.shown ? lerp(b.x + r, nx, .35) : nx) - r; b.y = top + 44 - 30 * k - r; b.shown = b.on; b.r = r; if (!b.on) b.w = b.h = 0;
  if (b.on) move += Math.abs(b.x + r - nx) * .01;
  const tip = $('#tip'), show = inside && best < 40; tip.style.opacity = show ? 1 : 0;
  if (show) { if (tip.textContent !== near.label) tip.textContent = near.label; tip.style.transform = `translate(${nx}px,${top - 44 - 14 * k}px) translateX(-50%)`; }
  return move;
}
function setFront(n) { front = n; $('#winTitle').textContent = n; $('#winIcon').src = app(n).src; for (const i of items) i.el.classList.toggle('run', running.has(i.n)); }
function launch(n, el) {
  if (n === '#search') return open('search');
  if (GLYPH[n]) return toast(`正式程序会在这里打开${GLYPH[n][1]}`);
  running.add(n); setFront(n); layout();
  if (el && !still) { el.classList.remove('bounce'); void el.offsetWidth; el.classList.add('bounce'); }
  toast(`${n}：设计稿里不会真正启动`);
}

/* ---------- Mode and detail ---------- */
const WORD = d => d < 5 ? '只看时间' : d < 30 ? '少量' : d < 56 ? '适中' : d < 84 ? '丰富' : '全部细节';
function seg(el, opts, cur, fn) {
  el.innerHTML = opts.map(([v, n, i]) => `<button data-v2="${v}" aria-pressed="${v === cur}">${i ? ic(i) : ''}${n}</button>`).join('');
  el.onclick = e => { const b = e.target.closest('[data-v2]'); if (b) fn(b.dataset.v2); };
}
function drawMid() {
  const m = MODES[S.mode], d = mode().d; $('#midName').textContent = m.name; $('#midIcon').setAttribute('href', '#i-' + m.icon);
  const dr = $('#midDrops'); if (!dr.children.length) dr.innerHTML = '<i></i>'.repeat(5);
  [...dr.children].forEach((e, i) => e.classList.toggle('on', d >= [0, 20, 40, 60, 84][i]));
  seg($('#modes'), Object.entries(MODES).map(([k, v]) => [k, v.name, v.icon]), S.mode, setMode);
  const r = $('#density'); r.value = d; r.style.setProperty('--p', `calc(17px + (100% - 34px) * ${d / 100})`); r.setAttribute('aria-valuetext', WORD(d)); $('#densityWord').textContent = WORD(d);
}
function setMode(m) { S.mode = m; drawMid(); layout(); if (sheet === 'settings') drawTab(); save(); }
function setDetail(d) { mode().d = clamp(Math.round(d), 0, 100); drawMid(); layout(); save(); }
$('#density').oninput = e => { const d = +e.target.value; mode().d = d; e.target.style.setProperty('--p', `calc(17px + (100% - 34px) * ${d / 100})`); $('#densityWord').textContent = WORD(d); $$('#midDrops i').forEach((q, i) => q.classList.toggle('on', d >= [0, 20, 40, 60, 84][i])); layout(); save(); };
let midT; const mid = P.mid.el;
function openMid(v) { if (menuOpen === v) return; menuOpen = v; mid.classList.toggle('open', v); $('#midMini').setAttribute('aria-expanded', v); layout(); }
mid.onpointerenter = () => { clearTimeout(midT); midT = setTimeout(() => openMid(true), 90); };
mid.onpointerleave = e => { if (e.buttons) return; clearTimeout(midT); midT = setTimeout(() => openMid(false), 420); };
$('#midMini').onclick = () => { openMid(true); setTimeout(() => $('#density').focus({ focusVisible: false }), 60); };
mid.addEventListener('focusout', e => { if (!mid.contains(e.relatedTarget) && !mid.matches(':hover')) openMid(false); });
mid.addEventListener('wheel', e => { e.preventDefault(); setDetail(mode().d - Math.sign(e.deltaY) * 4); }, { passive: false });

/* ---------- Search ---------- */
const ALIAS = { 微信: 'wx weixin wechat', QQ音乐: 'yy yinyue music', 剪映专业版: 'jy jianying', 百度网盘: 'bdwp baidu', 百度网盘同步空间: 'bdwp baidu', 绘世启动器: 'hs huishi comfyui', 机械革命电竞控制台: 'jxgm jixie', 夸克: 'kk kuake', 米哈游启动器: 'mhy mihoyo', 影刀: 'yd yingdao', vivo办公套件: 'bgtj bangong', UU远程: 'yc yuancheng', 'Visual Studio Code': 'vsc vscode' };
let hits = [], sel = 0;
function find(q) {
  const s = q.trim().toLowerCase(); if (!s) return null; const out = [];
  if (/^[\d\s+\-*/().%]+$/.test(s) && /\d\s*[-+*/]\s*[\d(]/.test(s)) { try { const v = Function(`"use strict";return(${s.replace(/%/g, '/100')})`)(); if (isFinite(v)) out.push({ g: 'calc', t: `${q.trim()} = ${+v.toFixed(8)}`, k: '计算', go: () => { navigator.clipboard?.writeText(String(+v.toFixed(8))).catch(() => { }); toast('结果已复制'); } }); } catch { } }
  const n = s.match(/^(?:信息度\s*)?(\d{1,3})\s*%?$/); if (n && +n[1] <= 100) out.push({ g: 'gear', t: `把信息度调到 ${+n[1]}`, k: '操作', go: () => setDetail(+n[1]) });
  for (const [k, m] of Object.entries(MODES)) if (m.name.includes(s) || '模式'.includes(s)) out.push({ g: m.icon, t: `切换到${m.name}模式`, k: '操作', go: () => setMode(k) });
  const score = a => { const x = a.name.toLowerCase(), al = ' ' + (ALIAS[a.name] || ''); return x.startsWith(s) ? 3 : al.includes(' ' + s) ? 2 : x.includes(s) ? 1 : 0; };
  out.push(...APPS.map(a => [score(a), a]).filter(e => e[0]).sort((a, b) => b[0] - a[0]).map(([, a]) => ({ a, t: a.name, k: '应用', go: () => launch(a.name) })));
  for (const f of ['需求.md', 'desktop-mockup.html']) if (f.toLowerCase().includes(s)) out.push({ g: 'doc', t: f, k: '文件', go: () => toast('正式程序会打开这个文件') });
  return out.slice(0, 7);
}
function drawResults() {
  const r = find($('#q').value), box = $('#results'); const old = box.dataset.q; box.dataset.q = $('#q').value; if (old !== box.dataset.q) sel = 0;
  if (!r) {
    const fav = DOCK.filter(app).concat(['Docker Desktop', '百度网盘', 'HBuilder X', '夸克', 'Epic Games Launcher', '影刀', 'DeepL', '米哈游启动器'].filter(app)).slice(0, 18);
    hits = fav.map(n => ({ go: () => launch(n) })); box.className = 'grid'; box.innerHTML = fav.map((n, i) => `<button data-i="${i}" class="${i === sel ? 'sel' : ''}">${tile(app(n))}<span>${esc(n)}</span></button>`).join('');
  } else {
    hits = r; box.className = 'rows'; box.innerHTML = r.map((h, i) => `<button data-i="${i}" class="${i === sel ? 'sel' : ''}">${h.a ? tile(h.a) : `<span class="tile glyph">${ic(h.g)}</span>`}<span>${esc(h.t)}</span><small>${h.k}</small></button>`).join('') || '<p class="empty">没有找到。可以换个关键词，或输入拼音首字母，例如 wx。</p>';
  }
  layout();
}
const run = i => { const h = hits[i]; if (h) { open(null); h.go(); } };
$('#q').oninput = drawResults;
$('#q').onkeydown = e => {
  const grid = $('#results').className === 'grid', mv = { ArrowDown: grid ? 6 : 1, ArrowUp: grid ? -6 : -1, ...(grid && { ArrowRight: 1, ArrowLeft: -1 }) }[e.key];
  if (mv) { e.preventDefault(); sel = clamp(sel + mv, 0, hits.length - 1); $$('#results button').forEach((b, i) => b.classList.toggle('sel', i === sel)); }
  if (e.key === 'Enter' && !e.isComposing) { e.preventDefault(); run(sel); }
};
$('#results').onclick = e => { const b = e.target.closest('[data-i]'); if (b) run(+b.dataset.i); };
function open(s) {
  sheet = s; hideMenu(); if (s) openMid(false);
  if (s === 'search') { $('#q').value = ''; sel = 0; drawResults(); setTimeout(() => $('#q').focus(), 30); }
  else if (s === 'settings') drawTab(); else document.activeElement?.blur();
  layout();
}

/* ---------- Settings ---------- */
let tab = 'widgets';
const sw = (k, v, l) => `<button class="sw" role="switch" aria-checked="${!!v}" data-sw="${k}" aria-label="${l}"></button>`;
const TABS = {
  widgets: () => `<p class="note">开关只影响当前的「${MODES[S.mode].name}」模式。锁定后，这个组件不再跟随信息度滑杆。</p>` + Object.entries(WIDGETS).map(([k, w]) => `<div class="set">${ic(w.icon)}<div class="nm"><b>${w.name}</b></div><button class="lockb" data-lock="${k}" aria-pressed="${S.lock[k] != null}">${ic(S.lock[k] != null ? 'lock' : 'unlock')}${S.lock[k] != null ? '已锁定' : '跟随滑杆'}</button><input class="thin" type="range" min="0" max="100" value="${level(k)}" style="--p:${level(k)}%" data-lv="${k}" ${S.lock[k] == null ? 'disabled' : ''} aria-label="${w.name}的详细程度">${sw('on.' + k, mode().on[k], w.name)}</div>`).join(''),
  sources: () => `<p class="note">程序会识别电脑上能提供待办的软件。只有你打开的来源才会被读取。</p><div class="set">${app('Obsidian') ? `<span style="width:32px;height:32px">${tile(app('Obsidian'))}</span>` : ''}<div class="nm"><b>Obsidian</b><small>已识别到 1 个仓库，读取笔记里的「- [ ]」任务</small></div>${sw('src.Obsidian', S.sources.Obsidian, 'Obsidian')}</div><div class="set"><span style="width:32px;height:32px" class="tile glyph">${ic('check')}</span><div class="nm"><b>本地清单</b><small>直接在桌面上添加，只保存在这台电脑</small></div>${sw('src.本地清单', S.sources.本地清单, '本地清单')}</div>`,
  look: () => `<div class="set"><div class="nm"><b>通透度</b><small>越高越能看清壁纸，文字不清楚时会自动加深</small></div><input class="wide" type="range" min="0" max="100" value="${S.clarity}" data-n="clarity" style="--p:${S.clarity}%" aria-label="通透度"></div><div class="set"><div class="nm"><b>边缘折射</b><small>玻璃边缘弯曲背景的强度</small></div><input class="wide" type="range" min="0" max="100" value="${S.refract}" data-n="refract" style="--p:${S.refract}%" aria-label="边缘折射"></div><div class="set"><div class="nm"><b>明暗</b></div><div class="ctl"><div class="seg" id="toneSeg"></div></div></div><div class="set"><div class="nm"><b>强调色</b><small>从当前壁纸里取色</small></div><span class="swatch"></span></div>`,
  perf: () => `<p class="note">当前${S.power === 'ac' ? '已接通电源' : '正在使用电池'}，${full() ? '使用完整效果' : '使用轻量效果'}。</p>` + [['auto', '自动平衡', '接通电源时用完整效果，使用电池时降为普通磨砂'], ['fx', '效果优先', '始终开启折射、色散和动态高光，更耗电'], ['lite', '轻量优先', '只保留磨砂和简短动画，占用最低']].map(([k, n, s]) => `<button class="set" role="radio" aria-checked="${S.perf === k}" data-perf="${k}"><span class="radio"></span><span class="nm"><b>${n}</b><small>${s}</small></span></button>`).join(''),
};
function drawTab() {
  seg($('#tabs'), [['widgets', '组件'], ['sources', '待办来源'], ['look', '外观'], ['perf', '性能']], tab, t => { tab = t; drawTab(); });
  $('#tabBody').innerHTML = TABS[tab]();
  if (tab === 'look') seg($('#toneSeg'), [['auto', '自动'], ['light', '浅色'], ['dark', '深色']], S.tone, v => { S.tone = v; applyTone(); drawTab(); save(); });
  layout();
}
$('#tabBody').addEventListener('click', e => {
  const s = e.target.closest('[data-sw]'), l = e.target.closest('[data-lock]'), p = e.target.closest('[data-perf]');
  if (s) { const [a, k] = s.dataset.sw.split('.'), o = a === 'on' ? mode().on : S.sources; o[k] = !o[k]; s.setAttribute('aria-checked', o[k]); layout(); }
  if (l) { const k = l.dataset.lock; if (S.lock[k] == null) S.lock[k] = mode().d; else delete S.lock[k]; drawTab(); }
  if (p) { S.perf = p.dataset.perf; bgDirty = true; drawTab(); }
  save();
});
$('#tabBody').addEventListener('input', e => {
  const t = e.target; t.style.setProperty('--p', t.value + '%');
  if (t.dataset.lv) { S.lock[t.dataset.lv] = +t.value; layout(); }
  if (t.dataset.n) { S[t.dataset.n] = +t.value; tintPanels(); dirty = true; }
  save();
});
$('#btnSettings').onclick = () => open(sheet === 'settings' ? null : 'settings');
$('#btnTray').onclick = () => toast('正式程序会在这里展开系统托盘');
$('#btnTitle').onclick = () => toast('正式程序会在这里列出打开的窗口');

/* ---------- Context menu, drag, keys ---------- */
const menu = $('#menu'); let acts = [];
function hideMenu() { menu.hidden = true; }
function showMenu(x, y, list) {
  acts = list; menu.innerHTML = list.map(([i, t], n) => `<button role="menuitem" data-a="${n}">${ic(i)}${t}</button>`).join(''); menu.hidden = false;
  menu.style.left = Math.min(x, W - menu.offsetWidth - 10) + 'px'; menu.style.top = Math.min(y, H - menu.offsetHeight - 10) + 'px';
}
menu.onclick = e => { const b = e.target.closest('[data-a]'); if (b) { hideMenu(); acts[b.dataset.a][2](); } };
addEventListener('contextmenu', e => {
  if (e.target.closest('input')) return; e.preventDefault(); const w = e.target.closest('.widget')?.dataset.w, x = e.clientX / scale, y = e.clientY / scale;
  if (w) showMenu(x, y, [[S.lock[w] == null ? 'lock' : 'unlock', S.lock[w] == null ? '锁定详细程度' : '跟随信息度滑杆', () => { if (S.lock[w] == null) S.lock[w] = mode().d; else delete S.lock[w]; layout(); save(); }], ['up', '在此模式中隐藏', () => { mode().on[w] = false; layout(); save(); toast(`已隐藏${WIDGETS[w].name}，可在设置里重新打开`); }], ['gear', '打开设置', () => open('settings')]]);
  else showMenu(x, y, [['search', '搜索', () => open('search')], ...Object.entries(MODES).filter(([k]) => k !== S.mode).map(([k, m]) => [m.icon, `切换到${m.name}模式`, () => setMode(k)]), ['gear', '打开设置', () => open('settings')]]);
});
addEventListener('pointerdown', e => {
  if (!e.target.closest('#menu')) hideMenu();
  if (!e.target.closest('#proto')) { $('#protoBody').hidden = true; $('#protoBtn').setAttribute('aria-expanded', false); }
  if (sheet && !e.target.closest('.sheet,#menu,#pMid,#proto,.widget,#btnSettings,#dock')) open(null);
  const w = e.target.closest('.widget'); if (!w || e.button || e.target.closest('button,input')) return;
  const p = P[w.dataset.w]; drag = { id: w.dataset.w, sx: e.clientX, sy: e.clientY, dx: e.clientX / scale - p.x, dy: e.clientY / scale - p.y, moved: false };
});
let lx = -.55, ly = -.83;
addEventListener('pointermove', e => {
  px = e.clientX / scale; py = e.clientY / scale;
  if (full()) { const a = Math.atan2(-.83, -.55) + (e.clientX / innerWidth - .5) * .9; lx = Math.cos(a); ly = Math.sin(a); dirty = true; }
  if (drag) {
    if (!drag.moved && Math.hypot(e.clientX - drag.sx, e.clientY - drag.sy) > 6) { drag.moved = true; P[drag.id].el.classList.add('drag'); }
    if (drag.moved) {
      const p = P[drag.id]; drag.x = px - drag.dx; drag.y = py - drag.dy;
      const side = drag.x + p.w / 2 < W / 2 ? 'L' : 'R', cy = drag.y + 30, others = Object.keys(WIDGETS).filter(k => k !== drag.id && S.place[k][0] === side).sort((a, b) => S.place[a][1] - S.place[b][1]);
      const i = others.filter(k => P[k].on && P[k].ty + P[k].th / 2 < cy).length; others.splice(i, 0, drag.id); others.forEach((k, n) => S.place[k] = [side, n]); layout();
    }
  }
  wake();
});
addEventListener('pointerup', () => { if (!drag) return; P[drag.id].el.classList.remove('drag'); const m = drag.moved; drag = null; if (m) { layout(); save(); } });
document.documentElement.onpointerleave = () => { px = py = -1e4; wake(); };
addEventListener('keydown', e => {
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 'k') { e.preventDefault(); open(sheet === 'search' ? null : 'search'); }
  else if (e.key === 'Escape') { hideMenu(); open(null); }
  else if (e.altKey && '123'.includes(e.key)) { e.preventDefault(); setMode(Object.keys(MODES)[e.key - 1]); }
});
let toastT; function toast(s) { const t = $('#toast'); t.textContent = s; t.classList.add('show'); clearTimeout(toastT); toastT = setTimeout(() => t.classList.remove('show'), 2200); }

/* ---------- Mockup-only controls ---------- */
function drawProto() {
  $('#protoBody').innerHTML = '<p>壁纸</p><div class="seg" id="pw"></div><p>屏幕</p><div class="seg" id="ps"></div><p>电源</p><div class="seg" id="pp"></div>';
  seg($('#pw'), [...(USER_WALL ? [['mine', '我的']] : []), ['dusk', '暮色'], ['mist', '晨雾'], ['file', '选图片']], S.wall, v => { if (v === 'file') $('#file').click(); else { S.wall = v; loadWall(); drawProto(); save(); } });
  seg($('#ps'), [['main', '主屏'], ['side', '副屏']], S.screen, v => { S.screen = v; open(null); drawProto(); });
  seg($('#pp'), [['ac', '接通电源'], ['dc', '使用电池']], S.power, v => { S.power = v; bgDirty = true; drawBattery(); drawProto(); if (sheet === 'settings') drawTab(); layout(); });
}
$('#protoBtn').onclick = () => { const b = $('#protoBody'); b.hidden = !b.hidden; $('#protoBtn').setAttribute('aria-expanded', !b.hidden); drawProto(); };
$('#file').onchange = e => { const f = e.target.files[0]; if (f) { S.wall = 'file'; loadWall(URL.createObjectURL(f)); drawProto(); } };
function drawBattery() { const v = S.power === 'ac' ? 100 : 68; $('#battFill').style.width = v + '%'; $('#battText').textContent = v + '%'; }
function loadWall(src = S.wall === 'mine' ? USER_WALL : null) {
  if (S.wall === 'file' && !src) S.wall = USER_WALL ? 'mine' : 'dusk', src = USER_WALL;
  if (!src) { bgDirty = probeDue = true; return wake(); }
  const i = new Image(); i.onload = () => {
    if (!gl) { document.body.style.background = `center/cover url(${src})`; return; }
    img = i; imgSize = [i.naturalWidth, i.naturalHeight]; gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, G.img); gl.pixelStorei(gl.UNPACK_FLIP_Y_WEBGL, true); gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, i); bgDirty = probeDue = true; wake();
  }; i.onerror = () => toast('这张图片打不开，请换一张 JPG 或 PNG'); i.src = src;
}

/* ---------- Frame loop: draws only when something changed ---------- */
let last = 0, awake = true, sceneAt = 0; const rects = new Float32Array(MAX_PANELS * 4), props = new Float32Array(MAX_PANELS * 4);
function wake() { awake = true; }
function frame(ms) {
  requestAnimationFrame(frame);
  const dt = Math.min((ms - last) / 1000, .034); last = ms;
  const live = full() && !still && (S.wall === 'dusk' || S.wall === 'mist') && ms - sceneAt > 40;
  if (!awake && !dirty && !bgDirty && !live) return;
  let move = 0;
  if (awake) {
    for (const p of Object.values(P)) {
      if (!p.el) continue; for (let i = 0; i < 3; i++) move += step(p, dt / 3);
      const vis = p.on || p.w > 18; p.el.classList.toggle('live', vis);
      if (vis) { p.el.style.transform = `translate(${p.x.toFixed(2)}px,${p.y.toFixed(2)}px)`; p.el.style.width = Math.max(p.w, 0).toFixed(2) + 'px'; p.el.style.height = Math.max(p.h, 0).toFixed(2) + 'px'; p.el.style.borderRadius = p.r + 'px'; }
      else if (!p.on) p.w = p.h = 0;
    }
    P.dock.a = P.dock.ta ?? P.dock.a; move += stepDock(); if (move < .002) awake = false; dirty = true;
  }
  if (!gl) return;
  if (bgDirty || live) { sceneAt = ms; drawBg(ms / 1000); }
  if (!dirty) return; dirty = false;
  let n = 0;
  for (const p of Object.values(P)) {
    if (n >= MAX_PANELS || p.w < 3 || p.h < 3 || (!p.on && p.w <= 18)) continue;
    rects.set([(p.x + p.w / 2) * K, (p.y + p.h / 2) * K, p.w / 2 * K, p.h / 2 * K], n * 4); props.set([p.r * K, p.a, p.k * K, 0], n * 4); n++;
  }
  const { p, u } = G.glass; gl.bindFramebuffer(gl.FRAMEBUFFER, null); gl.viewport(0, 0, cv.width, cv.height); gl.useProgram(p);
  gl.activeTexture(gl.TEXTURE1); gl.bindTexture(gl.TEXTURE_2D, G.clock); gl.uniform1i(u.uClock, 1);
  gl.activeTexture(gl.TEXTURE0); gl.bindTexture(gl.TEXTURE_2D, G.bg); gl.uniform1i(u.uBg, 0);
  gl.uniform2f(u.uRes, cv.width, cv.height); gl.uniform1f(u.uPx, K); gl.uniform4fv(u.uRect, rects); gl.uniform4fv(u.uProp, props); gl.uniform1i(u.uCount, n);
  gl.uniform3f(u.uTint, ...tint); gl.uniform3f(u.uClockInk, ...ink); const l = Math.hypot(lx, ly); gl.uniform2f(u.uLight, lx / l, ly / l);
  gl.uniform4f(u.uClockRect, ...(S.screen === 'main' ? G.cr.map(v => v * K) : [-9, -9, 1, 1]));
  gl.uniform1f(u.uBlur, lerp(34, 9, S.clarity / 100)); gl.uniform1f(u.uRefract, full() ? S.refract / 100 : 0); gl.uniform1f(u.uDark, tone === 'dark' ? 1 : 0); gl.uniform1f(u.uFull, full() ? 1 : 0);
  tri();
}

/* ---------- Start ---------- */
$('#cityName').textContent = S.city; setFront(front); drawTrack(); drawBattery(); drawMid(); tick(); drawProto();
addEventListener('resize', resize);
(document.fonts?.ready ?? Promise.resolve()).then(() => { resize(); loadWall(); requestAnimationFrame(frame); setInterval(tick, 1000); });
