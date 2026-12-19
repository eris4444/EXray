// Home: the globe, the connect control and a short list of servers.
import { S, T, h, icon, call, run, size, bytes, span, flagOf, ccOf, nameOf, kindOf, country, menu, tr } from './core.js';
import { Globe } from './globe.js';
import { addDialog } from './forms.js';
import { go } from './app.js';
import { groupsOf, groupHead, isOpen } from './groups.js';

export const flag = s => { const c = ccOf(s); return c ? h('span', { class: 'flag' }, flagOf(c)) : h('span', { class: 'flag none' }, icon('home')); };
export function pingEl(s) {
  const wait = S.testing && S.testing.kind !== 'speed' && S.testing.left.has(s.id);
  return wait ? h('span', { class: 'ping wait' }, '•••') : s.ping > 0 ? h('span', { class: 'ping ' + (s.ping < 350 ? 'a' : s.ping < 900 ? 'b' : 'c') }, s.ping + ' ms') : s.ping < 0 ? h('span', { class: 'ping x', dir: 'auto' }, T('no reply', 'بی‌پاسخ')) : h('span', { class: 'ping' });
}
export const MODES = () => S.phone ? [['tun', 'VPN'], ['manual', T('Port only', 'فقط پورت')]] : [['system', T('System proxy', 'پراکسی سیستم')], ['tun', T('Full tunnel', 'تونل کامل')], ['manual', T('Port only', 'فقط پورت')]];
/** Which apps of the phone use the tunnel. */
export const appsText = (s = S.settings) => !s.appMode || !s.apps.length ? T('All apps', 'همه‌ی برنامه‌ها') : s.appMode === 'only' ? T(`Only ${s.apps.length} app${s.apps.length === 1 ? '' : 's'}`, `فقط ${s.apps.length} برنامه`) : T(`All except ${s.apps.length}`, `همه به‌جز ${s.apps.length} تا`);
export const seg = (label, items, cur, pick) => {
  const e = h('div', { class: 'seg', role: 'radiogroup', 'aria-label': label }, items.map(([v, t]) => h('button', { role: 'radio', 'data-v': v, 'aria-checked': String(v === cur), onclick: () => { if (e.value === v) return; e.set(v); pick(v); } }, t)));
  e.value = cur; e.set = v => { e.value = v; for (const b of e.children) b.setAttribute('aria-checked', String(b.dataset.v === String(v))); }; return e;
};
const routes = () => ({ global: S.phone ? T('Everything', 'همه‌چیز از سرور') : T('Everything through the server', 'همه‌چیز از سرور'), country: T('Direct inside ', 'مستقیم برای ') + country(S.settings.country.toUpperCase()), custom: T('My rules', 'قانون‌های من') });

/** The edge between the globe and the servers: drag it, use the arrow keys, double-click for the usual width. Wide enough, every server shows its type and address. */
function sizer(el, stage, moved) {
  const MIN = 250, KEEP = 450, most = () => Math.max(MIN, el.clientWidth - KEEP), now = () => el.querySelector('.side').offsetWidth;
  const bar = h('div', { class: 'sizer', role: 'separator', tabindex: 0, 'aria-orientation': 'vertical', 'aria-label': T('Width of the server list', 'پهنای فهرست سرورها'), title: T('Drag to resize, double-click to reset', 'برای تغییر اندازه بکشید، برای حالت اول دوبار کلیک کنید') });
  const show = w => { if (w) el.style.setProperty('--side', `min(${Math.round(w)}px, calc(100% - ${KEEP}px))`); else el.style.removeProperty('--side'); moved(); }, set = w => { w = w && Math.round(Math.max(MIN, Math.min(most(), w))); show(w); return w; };
  const keep = w => { S.settings.sideW = w; run(call('settings', { sideW: w })); };
  bar.onpointerdown = e => {
    if (e.button) return; e.preventDefault(); bar.focus(); bar.setPointerCapture(e.pointerId); const x0 = e.clientX, w0 = now(), dir = getComputedStyle(el).direction === 'rtl' ? 1 : -1; let w = 0; el.classList.add('sizing');
    bar.onpointermove = m => { w = set(w0 + dir * (m.clientX - x0)); }; bar.onpointerup = bar.onpointercancel = () => { bar.onpointermove = bar.onpointerup = bar.onpointercancel = null; el.classList.remove('sizing'); if (w) keep(w); };
  };
  bar.ondblclick = () => { show(0); keep(0); };
  bar.onkeydown = e => { const d = { ArrowLeft: 1, ArrowRight: -1 }[e.key]; if (!d) return; e.preventDefault(); keep(set(now() + d * (getComputedStyle(el).direction === 'rtl' ? -1 : 1) * 24)); };
  if (S.settings.sideW) el.style.setProperty('--side', `min(${S.settings.sideW}px, calc(100% - ${KEEP}px))`); return bar;
}

export function home() {
  const st = h('h1', { 'aria-live': 'polite' }), sub = h('p'), time = h('p', { class: 'num' }), dn = h('b'), du = h('span'), un = h('b'), uu = h('span');
  const from = h('div', { class: 'where' }, T('You', 'شما')), to = h('div', { class: 'where to' }), graph = h('canvas', { 'aria-hidden': 'true' }), pick = h('button', { class: 'pick', title: T('Choose another server', 'انتخاب سرور دیگر'), onclick: () => S.servers.length ? go('servers') : addDialog() }), fire = h('button', { class: 'fire', onclick: press });
  const stage = h('div', { class: 'stage' }, from, to, h('div', { class: 'status' }, st, sub, time), h('div', { class: 'flow' }, h('div', { class: 'd' }, icon('down'), dn, du), h('div', {}, icon('up'), un, uu)), h('div', { class: 'dock' }, graph, h('div', { class: 'deck' }, pick, fire)));
  const list = h('div', { class: 'list' }), facts = h('div', { class: 'facts' }), mode = seg(T('How programs reach the tunnel', 'روش عبور برنامه‌ها'), MODES(), S.settings.mode, v => run(call('settings', { mode: v })).then(r => { if (!r) mode.set(S.settings.mode); }));
  const best = h('button', { class: 'ico', title: T('Find the fastest server and connect', 'پیدا کردن سریع‌ترین سرور و اتصال'), 'aria-label': T('Find the fastest server and connect', 'پیدا کردن سریع‌ترین سرور و اتصال'), onclick: () => S.testing ? call('stopTest') : run(call('best', { all: true })) }, icon('bolt'));
  const plus = h('button', { class: 'ico', title: T('Add servers', 'افزودن سرور'), 'aria-label': T('Add servers', 'افزودن سرور'), onclick: () => addDialog() }, icon('plus'));
  const el = h('div', { class: 'home' }, stage, h('aside', { class: 'side' }, h('header', {}, h('h2', {}, T('Servers', 'سرورها')), best, plus), list, facts));
  if (S.phone) pick.after(best); else el.append(sizer(el, stage, () => globe.resize()));
  let W = 0;
  const globe = new Globe(stage, (a, b) => {
    const put = (e, p, left) => { const w = e.offsetWidth, x = left ? p[0] - w - 13 : p[0] + 13; e.style.transform = `translate(${Math.round(Math.max(6, Math.min(W - w - 6, x)))}px,${Math.round(p[1] - 13)}px)`; };
    W = stage.clientWidth; to.hidden = !b; put(from, a, b ? a[0] < b[0] : false); if (b) put(to, b, b[0] < a[0]);
  }); stage.prepend(globe.base, globe.top);
  if (S.phone) globe.room = () => innerWidth < 700 ? [74, stage.querySelector('.dock').offsetHeight + 14] : null;

  const cur = () => S.servers.find(s => s.id === (S.state.state !== 'off' ? S.state.server : S.selected)) || S.servers[0];
  function press() { if (S.state.state !== 'off') run(call('disconnect')); else if (!S.servers.length) addDialog(); else run(call('connect', { id: cur().id })); }

  function state() {
    const s = S.state, on = s.state === 'on', busy = s.state === 'connecting' || s.state === 'reconnecting', c = cur(); el.className = 'home ' + (on ? 'on' : busy ? 'busy' : 'off') + (S.phone ? ' touch' : '');
    st.textContent = on && !s.checking && s.ping < 0 ? T('No answer', 'بی‌پاسخ') : on ? T('Connected', 'متصل') : s.state === 'connecting' ? T('Connecting…', 'در حال اتصال…') : busy ? T('Reconnecting…', 'اتصال دوباره…') : T('Not connected', 'قطع');
    const bad = !on && !busy && s.error; sub.className = bad || (on && !s.checking && s.ping < 0) ? 'err sel' : '';
    sub.textContent = bad ? tr(s.error) : on ? (s.checking ? T('Checking the connection…', 'در حال بررسی اتصال…') : s.ping < 0 ? T('This server does not answer. Try another one.', 'این سرور جواب نمی‌دهد. سرور دیگری را امتحان کنید.') : s.plain ? T('This server does not encrypt your traffic.', 'این سرور ترافیک شما را رمز نمی‌کند.') : { system: T('Windows and your browsers use the tunnel.', 'ویندوز و مرورگرها از تونل رد می‌شوند.'), tun: !S.phone ? T('Every program uses the tunnel.', 'همه‌ی برنامه‌ها از تونل رد می‌شوند.') : !S.settings.appMode || !S.settings.apps.length ? T('Every app uses the tunnel.', 'همه‌ی برنامه‌ها از تونل رد می‌شوند.') : S.settings.appMode === 'only' ? T('Only the apps you chose use the tunnel.', 'فقط برنامه‌هایی که انتخاب کرده‌اید از تونل رد می‌شوند.') : T('The apps you excluded skip the tunnel.', 'برنامه‌هایی که کنار گذاشته‌اید از تونل رد نمی‌شوند.'), manual: T('Programs set to the local port use the tunnel.', 'برنامه‌های تنظیم‌شده روی پورت محلی از تونل رد می‌شوند.') }[s.mode]) : busy ? nameOf(c) : S.servers.length ? T('Your traffic leaves directly, without a tunnel.', 'ترافیک شما بدون تونل و مستقیم می‌رود.') : T('Add a server or subscription to begin.', 'برای شروع یک سرور یا اشتراک اضافه کنید.');
    fire.textContent = on ? T('Disconnect', 'قطع اتصال') : busy ? T('Cancel', 'انصراف') : S.servers.length ? T('Connect', 'اتصال') : T('Add server', 'افزودن سرور');
    pick.replaceChildren(...(c ? [flag(c), h('div', {}, h('b', { dir: 'auto' }, nameOf(c)), h('small', {}, kindOf(c))), pingEl(on && s.ping ? { ...c, ping: s.ping } : c)] : [h('div', {}, h('b', {}, T('No servers yet', 'هنوز سروری نیست')), h('small', {}, S.phone ? T('Tap to add one', 'برای افزودن بزنید') : T('Paste a link with Ctrl+V', 'لینک را با Ctrl+V بچسبانید')))]));
    const cc = on ? s.cc || ccOf(c) : ccOf(c); to.textContent = cc ? country(cc) : ''; globe.set({ state: s.state, cc }); clock(); data(); fact();
  }
  function clock() { time.textContent = S.state.state === 'on' ? span(Math.max(0, Date.now() / 1000 - S.state.since)) : ''; }
  function data() {
    const t = S.state.state === 'on' && S.traffic || { down: 0, up: 0 }, a = size(t.down), b = size(t.up); dn.textContent = a[0]; du.textContent = a[1] + '/s'; un.textContent = b[0]; uu.textContent = b[1] + '/s';
    const x = t.down + t.up; globe.rate = x < 2000 ? 0 : Math.min(1, Math.log10(x / 2000) / 3.7); draw(); if (used) used.textContent = session();
  }
  let used; const session = () => S.state.state === 'on' && S.traffic ? bytes(S.traffic.sdown + S.traffic.sup) : '–';
  function fact() {
    const s = S.state, on = s.state === 'on', row = (k, v, o = {}) => h('div', {}, h('span', {}, k), h('span', { class: 'v ' + (o.c || ''), dir: o.ltr ? 'ltr' : null, title: o.t || null }, v));
    const copy = (t, label) => h('button', { class: 'num', dir: 'ltr', title: label, onclick: () => run(call('copy', { text: t }), T('Copied', 'کپی شد')) }, t);
    const route = h('button', { onclick: () => menu(route, Object.entries(routes()).map(([v, t]) => [v === S.settings.routing ? 'check' : null, t, () => run(call('settings', { routing: v }))])) }, routes()[S.settings.routing]);
    if (S.phone) {
      const cell = (k, v, f) => h(f ? 'button' : 'div', { class: 'cell', onclick: f }, h('small', {}, k), h('b', {}, v)), r = h('b', {}, routes()[S.settings.routing]), at = cell(T('Routing', 'مسیریابی'), r, () => menu(at, Object.entries(routes()).map(([v, t]) => [v === S.settings.routing ? 'check' : null, t, () => run(call('settings', { routing: v }))])));
      facts.replaceChildren(at, S.settings.mode === 'tun' ? cell(T('Apps', 'برنامه‌ها'), appsText(), () => S.ext.apps()) : cell(T('Local port', 'پورت محلی'), '127.0.0.1:' + (on ? s.port : S.settings.port), () => run(call('copy', { text: '127.0.0.1:' + (on ? s.port : S.settings.port) }), T('Copied', 'کپی شد'))), cell(T('Exit address', 'آی‌پی خروجی'), h('span', { class: 'num ltr' }, on && s.ip ? s.ip : '–'), on && s.ip ? () => run(call('copy', { text: s.ip }), T('Copied', 'کپی شد')) : null), cell(T('Used this session', 'مصرف این اتصال'), used = h('span', { class: 'num', dir: 'ltr' }, session()))); return;
    }
    facts.replaceChildren(mode, row(T('Routing', 'مسیریابی'), route), row(T('Exit address', 'آی‌پی خروجی'), on && s.ip ? copy(s.ip, T('Copy', 'کپی')) : '–'), row(T('Local port', 'پورت محلی'), copy('127.0.0.1:' + (on ? s.port : S.settings.port), T('Copy', 'کپی'))), on && s.lanPort ? row(T('For other devices', 'برای دستگاه‌های دیگر'), copy((S.lanIp || '0.0.0.0') + ':' + s.lanPort, T('Copy', 'کپی'))) : '', row(T('Used this session', 'مصرف این اتصال'), used = h('span', { class: 'num', dir: 'ltr' }, session())));
    mode.set(S.settings.mode);
  }
  function quick() {
    const c = cur(), by = (a, b) => (b.fav - a.fav) || ((a.ping > 0 ? a.ping : a.ping < 0 ? 1e7 : 1e6) - (b.ping > 0 ? b.ping : b.ping < 0 ? 1e7 : 1e6)), at = list.scrollTop, g = groupsOf(S.servers), MAX = 60;
    const row = s => h('button', { class: 'mini' + (c === s ? ' cur' : ''), 'data-id': s.id, title: [s.name, kindOf(s), s.addr && s.addr + ':' + s.port].filter(Boolean).join('\n'), 'aria-current': c === s ? 'true' : null, onclick: () => run(call('connect', { id: s.id })) }, flag(s), h('b', { dir: 'auto' }, nameOf(s)), !S.phone && h('small', {}, kindOf(s)), !S.phone && h('small', { class: 'ad', dir: 'ltr' }, s.addr ? s.addr + ':' + s.port : ''), pingEl(s));
    best.classList.toggle('spin', S.testing?.kind === 'best'); best.disabled = !S.servers.length;
    if (S.subs.length) list.replaceChildren(...g.map(([x, l]) => { const id = x ? x.id : ''; return h('section', {}, groupHead(x, l.length, l, quick), isOpen(id) && [...l].sort(by).slice(0, MAX).map(row), isOpen(id) && l.length > MAX && h('button', { class: 'mini all', onclick: () => go('servers', x ? x.id : 'mine') }, T(`Show all ${l.length}`, `نمایش هر ${l.length} سرور`))); }));
    else list.replaceChildren(...(S.servers.length ? [...S.servers].sort(by).slice(0, 80).map(row) : [h('div', { class: 'empty' }, h('p', {}, T('Servers you add appear here. Share links, subscription addresses and configuration files all work.', 'سرورهایی که اضافه کنید اینجا می‌آیند. لینک سرور، آدرس اشتراک و فایل کانفیگ همه قبول می‌شود.')))]));
    list.scrollTop = at;
  }
  // the last two minutes of traffic
  function draw() {
    const w = graph.clientWidth, H = graph.clientHeight; if (!w || !H) return; const d = Math.min(2, devicePixelRatio || 1); if (graph.width !== Math.round(w * d)) { graph.width = Math.round(w * d); graph.height = Math.round(H * d); }
    const g = graph.getContext('2d'); g.setTransform(d, 0, 0, d, 0, 0); g.clearRect(0, 0, w, H); const a = S.state.state === 'on' && S.hist || []; if (a.length < 2) return; const top = Math.max(20000, ...a.map(x => Math.max(x[0], x[1]))) * 1.15, N = 120, css = getComputedStyle(document.documentElement), dir = S.fa ? -1 : 1;
    const path = k => { g.beginPath(); a.forEach((v, i) => { const q = (N - 1 - (a.length - 1 - i)) / (N - 1), x = dir > 0 ? q * w : (1 - q) * w, y = H - 2 - v[k] / top * (H - 4); if (!i) g.moveTo(x, y); else { const p = (N - 1 - (a.length - i)) / (N - 1), px = dir > 0 ? p * w : (1 - p) * w, py = H - 2 - a[i - 1][k] / top * (H - 4); g.bezierCurveTo((px + x) / 2, py, (px + x) / 2, y, x, y); } }); };
    const acc = css.getPropertyValue('--accent').trim(), cold = css.getPropertyValue('--cold').trim(); g.lineWidth = 1.4; g.strokeStyle = cold; g.globalAlpha = .8; path(1); g.stroke(); g.globalAlpha = 1; g.lineWidth = 1.8; g.strokeStyle = acc; path(0); g.stroke(); const x0 = (N - a.length) / (N - 1) * w; g.lineTo(dir > 0 ? w : 0, H); g.lineTo(dir > 0 ? x0 : w - x0, H); g.closePath(); g.globalAlpha = .14; g.fillStyle = acc; g.fill(); g.globalAlpha = 1;
  }
  const t = setInterval(clock, 1000), all = () => { state(); quick(); };
  let soon = 0; const later = () => { soon ||= setTimeout(() => { soon = 0; state(); quick(); }, 250); };
  return {
    el, enter() { globe.resize(); all(); }, leave() { clearInterval(t); clearTimeout(soon); globe.stop(); },
    on: { state: all, traffic: data, lists: all, settings: () => { fact(); state(); }, tests: later, testing: later, updating: quick, theme: () => { globe.theme(); draw(); } },
    key(e) { if (e.key === 'Enter' && e.target === document.body) press(); }
  };
}
