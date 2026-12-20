// The radiograph: a see-through Earth. Coastlines on the far side stay visible, and the tunnel is a straight
// beam through the planet instead of an arc over it.
import { LAND, PLACE } from './world.js';

const RAD = Math.PI / 180;
const ZONES = { 'Asia/Tehran': 'IR', 'Europe/Istanbul': 'TR', 'Asia/Istanbul': 'TR', 'Asia/Dubai': 'AE', 'Asia/Baghdad': 'IQ', 'Asia/Kabul': 'AF', 'Asia/Shanghai': 'CN', 'Asia/Urumqi': 'CN', 'Europe/Moscow': 'RU', 'Asia/Yekaterinburg': 'RU', 'Asia/Karachi': 'PK', 'Asia/Kolkata': 'IN', 'Asia/Calcutta': 'IN', 'Europe/Berlin': 'DE', 'Europe/Paris': 'FR', 'Europe/London': 'GB', 'Europe/Amsterdam': 'NL', 'America/New_York': 'US', 'America/Chicago': 'US', 'America/Los_Angeles': 'US', 'Asia/Tokyo': 'JP', 'Asia/Singapore': 'SG', 'Asia/Riyadh': 'SA', 'Asia/Baku': 'AZ', 'Asia/Yerevan': 'AM', 'Asia/Ashgabat': 'TM', 'Asia/Damascus': 'SY', 'Africa/Cairo': 'EG', 'Europe/Kiev': 'UA', 'Europe/Kyiv': 'UA', 'Europe/Minsk': 'BY', 'Asia/Jakarta': 'ID', 'Asia/Ho_Chi_Minh': 'VN', 'Asia/Saigon': 'VN', 'Asia/Yangon': 'MM', 'America/Sao_Paulo': 'BR', 'America/Toronto': 'CA', 'Australia/Sydney': 'AU' };
export const homeCountry = () => ZONES[Intl.DateTimeFormat().resolvedOptions().timeZone] || null;

const vec = (lon, lat) => { const c = Math.cos(lat * RAD); return [c * Math.sin(lon * RAD), Math.sin(lat * RAD), c * Math.cos(lon * RAD)]; };
// every ring as unit vectors, once
const RINGS = [];
for (const cc in LAND) for (const f of LAND[cc]) {
  const n = f.length / 2, v = new Float32Array(n * 3); let x = 0, y = 0;
  for (let i = 0; i < n; i++) { x += f[i * 2]; y += f[i * 2 + 1]; v.set(vec(x / 10, y / 10), i * 3); }
  RINGS.push({ cc, v, n });
}

export class Globe {
  constructor(stage, label) {
    this.stage = stage; this.label = label;
    this.base = stage.appendChild(document.createElement('canvas')); this.top = stage.appendChild(document.createElement('canvas'));
    this.lon = 40; this.lat = 24; this.to = null; this.from = null; this.state = 'off'; this.rate = 0; this.cc = ''; this.t = 0; this.flash = 0; this.reach = 0; this.offset = 0; this.still = matchMedia('(prefers-reduced-motion: reduce)');
    const hc = homeCountry(); this.homeCc = hc; const tz = -new Date().getTimezoneOffset() / 60; this.home = hc ? PLACE[hc] : [Math.max(-170, Math.min(170, tz * 15)), 38]; this.lon = this.home[0] + 18;
    this.box = new ResizeObserver(() => this.resize()); this.box.observe(stage); this.life = new AbortController();
    let drag = null;
    stage.addEventListener('pointerdown', e => { if (e.button || e.target.closest('button,input,select,a,.solid')) return; drag = [e.clientX, e.clientY]; stage.setPointerCapture(e.pointerId); stage.classList.add('drag'); this.anim = null; });
    stage.addEventListener('pointermove', e => { if (!drag) return; this.lon -= (e.clientX - drag[0]) * 57.3 / this.R; this.lat = Math.max(-80, Math.min(80, this.lat + (e.clientY - drag[1]) * 57.3 / this.R)); drag = [e.clientX, e.clientY]; this.dirty = true; this.wake(); });
    const end = () => { drag = null; stage.classList.remove('drag'); }; stage.addEventListener('pointerup', end); stage.addEventListener('pointercancel', end);
    document.addEventListener('visibilitychange', () => { if (!document.hidden) { this.dirty = true; this.wake(); } }, { signal: this.life.signal });
    this.theme();
  }
  stop() { this.dead = true; this.life.abort(); this.box.disconnect(); }
  theme() {
    const g = getComputedStyle(document.documentElement), c = n => g.getPropertyValue(n).trim(); this.c = { line: c('--globe-line'), back: c('--globe-back'), land: c('--globe-land'), rim: c('--globe-rim'), core: c('--globe-core'), edge: c('--globe-edge'), beam: c('--accent'), text: c('--text'), dim: c('--dim'), light: document.documentElement.dataset.theme === 'lightbox' }; this.dirty = true; this.wake();
  }
  resize() {
    const r = this.stage.getBoundingClientRect(); if (!r.width) return; const d = Math.min(2, devicePixelRatio || 1); this.W = r.width; this.H = r.height; this.d = d;
    for (const c of [this.base, this.top]) { c.width = Math.round(r.width * d); c.height = Math.round(r.height * d); }
    this.R = Math.min(r.width * .45, r.height * .415); this.cx = r.width / 2; this.cy = r.height * .475;
    const at = this.place?.(r.width, r.height); if (at) { [this.cx, this.cy, this.R] = at; this.R = Math.max(30, this.R); }
    this.dirty = true; this.wake();
  }
  /** s: {state, cc} */
  set(s) {
    const was = this.state; this.state = s.state; const cc = PLACE[s.cc] ? s.cc : ''; const p = cc ? PLACE[cc] : null;
    if (cc !== this.cc) { this.cc = cc; this.dirty = true; }
    this.to = p; const active = s.state !== 'off';
    if (active && (was === 'off' || (p && this.aimed !== cc))) { this.aim(p); this.aimed = cc; if (was === 'off') this.reach = 0; }
    if (s.state === 'on' && was !== 'on') this.flash = 1;
    if (!active) { this.reach = 0; this.aimed = null; }
    this.wake();
  }
  aim(p) {
    const a = vec(...this.home), b = p ? vec(...p) : a, m = a.map((v, i) => v + b[i]), l = Math.hypot(...m); if (l < .05) { m[0] = 1; m[1] = .4; }
    let lon = Math.atan2(m[0], m[2]) / RAD + 9, lat = Math.asin(Math.max(-1, Math.min(1, m[1] / (Math.hypot(...m) || 1)))) / RAD; lat = Math.max(-35, Math.min(42, lat - 7)); let d = ((lon - this.lon) % 360 + 540) % 360 - 180;
    if (this.still.matches) { this.lon += d; this.lat = lat; this.dirty = true; return; }
    this.anim = { lon: this.lon, lat: this.lat, dlon: d, dlat: lat - this.lat, t: 0 };
  }
  wake() { if (!this.raf && !this.dead && !document.hidden && this.W && this.stage.isConnected) { this.last = performance.now(); this.raf = requestAnimationFrame(t => this.frame(t)); } }
  frame(now) {
    this.raf = 0; if (this.dead || !this.stage.isConnected || document.hidden) return; const dt = Math.min(.1, (now - this.last) / 1000); this.t += dt;
    if (this.anim) { const a = this.anim; a.t = Math.min(1, a.t + dt / 1.5); const e = 1 - Math.pow(1 - a.t, 3); this.lon = a.lon + a.dlon * e; this.lat = a.lat + a.dlat * e; if (a.t === 1) this.anim = null; this.dirty = true; }
    const on = this.state === 'on', busy = this.state === 'connecting' || this.state === 'reconnecting';
    if (busy) this.reach = this.reach >= 1 ? 0 : this.reach + dt / 1.1; else if (on) this.reach = Math.min(1, this.reach + dt / .45); if (this.still.matches && this.state !== 'off') this.reach = 1;
    if (this.flash > 0) { this.flash = Math.max(0, this.flash - dt / .9); this.dirty = true; }
    this.offset = (this.offset + dt * (14 + this.rate * 90)) % 1000;
    if (this.dirty) { this.dirty = false; this.drawBase(); } this.drawTop(on, busy);
    const moving = this.anim || busy || this.flash > 0 || (on && !this.still.matches); if (!moving) return; this.last = now;
    // the resting beam needs far fewer frames than a turning globe
    if (on && !this.anim && !this.flash && this.reach === 1) this.raf = setTimeout(() => { this.raf = requestAnimationFrame(t => this.frame(t)); }, this.rate > .02 ? 24 : 60); else this.raf = requestAnimationFrame(t => this.frame(t));
  }
  matrix() { const a = this.lon * RAD, b = this.lat * RAD; return [Math.cos(a), Math.sin(a), Math.cos(b), Math.sin(b)]; }
  project(v, m = this.matrix()) { const x = v[0] * m[0] - v[2] * m[1], z = v[0] * m[1] + v[2] * m[0]; return [this.cx + x * this.R, this.cy - (v[1] * m[2] - z * m[3]) * this.R, v[1] * m[3] + z * m[2]]; }

  drawBase() {
    const g = this.base.getContext('2d'), { cx, cy, R, c } = this, [ca, sa, cb, sb] = this.matrix(); g.setTransform(this.d, 0, 0, this.d, 0, 0); g.clearRect(0, 0, this.W, this.H);
    // the body of the planet: thin at the centre, dense at the rim, as on film
    const body = g.createRadialGradient(cx, cy, 0, cx, cy, R); body.addColorStop(0, c.core); body.addColorStop(.72, c.core); body.addColorStop(.97, c.rim); body.addColorStop(1, c.edge); g.fillStyle = body; g.beginPath(); g.arc(cx, cy, R, 0, 7); g.fill();
    const front = new Path2D(), back = new Path2D(), lineF = new Path2D(), lineB = new Path2D(), hot = new Path2D();
    for (const r of RINGS) {
      const v = r.v; let pf = false, pb = false, px = 0, py = 0, pz = 0, anyF = false, anyB = false; const fx = [], bx = [];
      for (let i = 0; i < r.n; i++) {
        const a = v[i * 3], b = v[i * 3 + 1], k = v[i * 3 + 2], x = a * ca - k * sa, z0 = a * sa + k * ca, y = b * cb - z0 * sb, z = b * sb + z0 * cb; const q = 1 / (Math.hypot(x, y) || 1), sx = cx + x * R, sy = cy - y * R, ex = cx + x * q * R, ey = cy - y * q * R;
        if (z >= 0) { anyF = true; fx.push(sx, sy); bx.push(ex, ey); } else { anyB = true; fx.push(ex, ey); bx.push(sx, sy); }
        if (i) { if (z >= 0 && pz >= 0) { if (!pf) lineF.moveTo(px, py); lineF.lineTo(sx, sy); pf = true; pb = false; } else if (z < 0 && pz < 0) { if (!pb) lineB.moveTo(px, py); lineB.lineTo(sx, sy); pb = true; pf = false; } else pf = pb = false; }
        px = sx; py = sy; pz = z;
      }
      const add = (p, l) => { p.moveTo(l[0], l[1]); for (let i = 2; i < l.length; i += 2) p.lineTo(l[i], l[i + 1]); p.closePath(); };
      if (anyF) { add(front, fx); if (r.cc === this.cc) add(hot, fx); } if (anyB) { add(back, bx); if (r.cc === this.cc) add(hot, bx); }
    }
    g.save(); g.beginPath(); g.arc(cx, cy, R, 0, 7); g.clip();
    g.globalAlpha = .34; g.fillStyle = c.land; g.fill(back); g.globalAlpha = .5; g.strokeStyle = c.back; g.lineWidth = .6; g.stroke(lineB);
    g.globalAlpha = .8 + this.flash * .2; g.fillStyle = c.land; g.fill(front); g.globalAlpha = 1; g.strokeStyle = c.line; g.lineWidth = .8; g.stroke(lineF);
    if (this.cc && this.state !== 'off') { g.globalAlpha = .34; g.fillStyle = c.beam; g.fill(hot); }
    if (this.flash > 0) { g.globalAlpha = this.flash * this.flash * (c.light ? .5 : .28); g.fillStyle = c.light ? '#fff' : c.line; g.fillRect(cx - R, cy - R, R * 2, R * 2); }
    g.restore(); g.globalAlpha = 1; g.strokeStyle = c.edge; g.lineWidth = 1; g.beginPath(); g.arc(cx, cy, R, 0, 7); g.stroke();
  }

  drawTop(on, busy) {
    const g = this.top.getContext('2d'), c = this.c, m = this.matrix(); g.setTransform(this.d, 0, 0, this.d, 0, 0); g.clearRect(0, 0, this.W, this.H); const a = this.project(vec(...this.home), m); let b = null;
    if (this.to && (on || busy)) {
      b = this.project(vec(...this.to), m); let dx = b[0] - a[0], dy = b[1] - a[1], len = Math.hypot(dx, dy); if (len < 8) b = null; else {
        const e = 1 - Math.pow(1 - Math.min(1, this.reach), 2), ux = dx / len, uy = dy / len, x1 = a[0] + dx * e, y1 = a[1] + dy * e; g.lineCap = 'round';
        const seg = (w, al, dash) => { g.globalAlpha = al; g.lineWidth = w; g.strokeStyle = c.beam; g.setLineDash(dash || []); g.beginPath(); g.moveTo(a[0], a[1]); g.lineTo(x1, y1); g.stroke(); g.setLineDash([]); };
        if (on) { seg(18, .07); seg(9, .13); seg(2.2, .95); if (!this.still.matches) { g.lineDashOffset = -this.offset; g.globalAlpha = .9; g.lineWidth = 3.4; g.strokeStyle = c.light ? '#fff' : '#fff4df'; g.setLineDash([3 + this.rate * 12, 26 - this.rate * 8]); g.beginPath(); g.moveTo(a[0], a[1]); g.lineTo(x1, y1); g.stroke(); g.setLineDash([]); g.lineDashOffset = 0; } }
        else { seg(7, .12); seg(1.6, .8, [4, 6]); }
        if (on && e === 1) { g.globalAlpha = .5; g.lineWidth = 1.2; g.strokeStyle = c.beam; g.beginPath(); g.moveTo(b[0], b[1]); g.lineTo(b[0] + ux * 26, b[1] + uy * 26); g.stroke(); }
      }
    }
    g.globalAlpha = 1; const dot = (p, col, r) => { g.fillStyle = col; g.globalAlpha = p[2] < 0 ? .55 : 1; g.beginPath(); g.arc(p[0], p[1], r, 0, 7); g.fill(); g.globalAlpha = 1; };
    dot(a, c.text, 3.4); g.strokeStyle = c.text; g.lineWidth = 1; g.globalAlpha = .6; g.beginPath(); g.arc(a[0], a[1], 7.5, 0, 7); g.stroke(); g.globalAlpha = 1; if (b && (on || this.reach > .95)) { dot(b, c.beam, 5); dot(b, c.light ? '#fff' : '#fff4df', 2.2); }
    if (this.dial) this.drawDial(g, on, busy);
    this.label(a, b && on ? b : null);
  }
  /** Marks around the planet. Connected, each one is a second of the last two minutes and grows with its traffic; while connecting, a light runs around them. `dial`: {list: [[down, up], …], gap: degrees kept free at the bottom, rtl}. */
  drawDial(g, on, busy) {
    const { cx, cy, R, c, dial } = this, step = 3, n = Math.floor((360 - 2 * dial.gap) / step), list = dial.list || [], still = this.still.matches, size = this.marks?.length === n ? this.marks : this.marks = new Float32Array(n), head = still ? n : (this.t * 70) % (n + 34); g.lineCap = 'round'; g.lineWidth = 2;
    for (let i = 0; i < n; i++) {
      const v = on && list[list.length - 1 - i], x = v ? v[0] + v[1] : 0, want = x < 2000 ? 0 : Math.min(1, Math.log10(x / 2000) / 3.7); size[i] += (want - size[i]) * (still || !on ? 1 : .3);
      const a = (90 + (dial.rtl ? -1 : 1) * (dial.gap + i * step)) * RAD, cos = Math.cos(a), sin = Math.sin(a), r0 = R + 10, r1 = r0 + 4 + size[i] * 15; let lit = on ? Math.max(.34, 1 - i / n * .75) : 0; if (busy) lit = still ? .7 : Math.max(0, 1 - Math.abs(head - i - 12) / 14);
      if (this.flash > 0) lit = Math.max(lit, this.flash);
      g.strokeStyle = c.line; g.globalAlpha = .26 * (1 - lit); g.beginPath(); g.moveTo(cx + cos * r0, cy + sin * r0); g.lineTo(cx + cos * r1, cy + sin * r1); if (lit < 1) g.stroke(); if (lit) { g.strokeStyle = c.beam; g.globalAlpha = lit; g.stroke(); }
    }
    g.globalAlpha = 1;
  }
}
