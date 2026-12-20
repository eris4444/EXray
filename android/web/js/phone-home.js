// Home on the phone: the planet inside its dial, one round button, and a drawer with the server.
import { S, T, h, icon, call, run, size, bytes, span, ccOf, nameOf, kindOf, country, menu, dialog, tr, $ } from './core.js';
import { Globe } from './globe.js';
import { flag, pingEl, appsText } from './home.js';
import { addDialog, importText } from './forms.js';
import { groupsOf, groupHead, isOpen } from './groups.js';
import { go } from './app.js';
import { apps, scanAdd } from './phone.js';

const routes = () => ({ global: T('Everything through the server', 'همه‌چیز از سرور'), country: T('Direct inside ', 'مستقیم برای ') + country(S.settings.country.toUpperCase()), custom: T('My rules', 'قانون‌های من') });
const routeShort = () => ({ global: T('All traffic', 'همه از سرور'), country: T(`${S.settings.country.toUpperCase()} direct`, country(S.settings.country.toUpperCase()) + ' مستقیم'), custom: T('My rules', 'قانون‌های من') })[S.settings.routing];
const cur = () => S.servers.find(s => s.id === (S.state.state !== 'off' ? S.state.server : S.selected)) || S.servers[0];
const buzz = ms => navigator.userActivation?.hasBeenActive && navigator.vibrate?.(ms);
const wide = () => matchMedia('(min-width: 700px), (min-width: 520px) and (max-height: 500px)').matches;

/** The servers to choose from, the fastest first. `done` runs after a choice. */
function chooser(done) {
  let q = ''; const list = h('div', { class: 'list' }), MAX = 60, by = (a, b) => (b.fav - a.fav) || ((a.ping > 0 ? a.ping : a.ping < 0 ? 1e7 : 1e6) - (b.ping > 0 ? b.ping : b.ping < 0 ? 1e7 : 1e6));
  const find = h('input', { class: 'in', type: 'search', placeholder: T('Search', 'جست‌وجو'), 'aria-label': T('Search', 'جست‌وجو'), oninput: () => { q = find.value.trim().toLowerCase(); draw(); list.scrollTop = 0; } });
  const row = s => h('button', { class: 'mini' + (cur() === s ? ' cur' : '') + (s.fav ? ' fav' : ''), type: 'button', 'data-id': s.id, 'aria-current': cur() === s ? 'true' : null, onclick: () => { buzz(8); run(call('connect', { id: s.id })); done?.(); } }, flag(s), h('span', {}, h('b', { dir: 'auto' }, nameOf(s)), h('small', { dir: 'ltr' }, kindOf(s))), pingEl(s));
  function draw() {
    const at = list.scrollTop, m = S.servers.filter(s => !q || (s.name + ' ' + s.addr + ' ' + kindOf(s)).toLowerCase().includes(q)).sort(by), g = groupsOf(m).filter(x => x[1].length), best = S.testing?.kind === 'best';
    const fast = !q && h('button', { class: 'mini fast' + (best ? ' spin' : ''), type: 'button', onclick: () => best ? call('stopTest') : fastest(done) }, h('span', { class: 'flag' }, icon(best ? 'subs' : 'bolt')), h('span', {}, h('b', {}, T('Fastest server', 'سریع‌ترین سرور')), h('small', {}, T('Tests them all and connects to the best one', 'همه را تست می‌کند و به بهترین وصل می‌شود'))));
    list.replaceChildren(...[fast, ...(!m.length ? [h('p', { class: 'none dim' }, T('No server matches', 'سروری پیدا نشد'))] : q || !S.subs.length ? m.slice(0, 200).map(row) : g.map(([x, l]) => h('section', {}, groupHead(x, l.length, l, draw), isOpen(x ? x.id : '') && l.slice(0, MAX).map(row), isOpen(x ? x.id : '') && l.length > MAX && h('button', { class: 'mini all', type: 'button', onclick: () => { done?.(); go('servers', x ? x.id : 'mine'); } }, T(`Show all ${l.length}`, `نمایش هر ${l.length} سرور`)))))].filter(Boolean)); list.scrollTop = at;
  }
  draw(); return { list, find, draw };
}
function fastest(done) { buzz(8); run(call('best', { all: true })); done?.(); }

export function home() {
  let sheet = null, info = null; const dark = matchMedia('(prefers-reduced-motion: reduce)');
  const st = h('h1', { 'aria-live': 'polite' }), sub = h('p'), time = h('b', { class: 'num' }), ip = h('span', { class: 'num ltr' }), pill = h('button', { class: 'pill', 'aria-label': T('About this connection', 'درباره‌ی این اتصال'), onclick: details }, time, ip, icon('chev'));
  const from = h('div', { class: 'where' }, T('You', 'شما')), to = h('div', { class: 'where to' }), glyph = h('i', { class: 'lens' }), word = h('span'), fire = h('button', { class: 'fire', onclick: press }, glyph, word);
  const flow = ic => { const n = h('b'), u = h('small'); return { el: h('div', { class: 'rate ' + ic, dir: 'ltr' }, h('span', {}, icon(ic), n), u), set(v) { const [a, b] = size(v); n.textContent = a; u.textContent = b + '/s'; } }; }, dn = flow('down'), up = flow('up');
  const stage = h('div', { class: 'stage' }, h('i', { class: 'glow' }), from, to, h('div', { class: 'status' }, st, sub, pill), h('div', { class: 'dock' }, dn.el, fire, up.el));
  const pick = h('button', { class: 'pick', onclick: choose }), quick = h('div', { class: 'quick' }), first = h('div', { class: 'first' }), side = h('div', { class: 'beside' }), tray = h('section', { class: 'tray', 'aria-label': T('Server', 'سرور') }, pick, quick, first), el = h('div', { class: 'home' }, stage, tray, side);
  let W = 0, beside = null;
  const globe = new Globe(stage, (a, b) => {
    const put = (e, p, left) => { const w = e.offsetWidth, x = left ? p[0] - w - 13 : p[0] + 13; e.style.transform = `translate(${Math.round(Math.max(8, Math.min(W - w - 8, x)))}px,${Math.round(p[1] - 13)}px)`; };
    W = stage.clientWidth; to.hidden = !b; put(from, a, b ? a[0] < b[0] : false); if (b) put(to, b, b[0] < a[0]);
  }); $('.glow', stage).after(globe.base, globe.top);
  // The button sits on the dial, where the marks leave a gap. Small phones give the words the place of the name on top. Held sideways, words and button stand beside the planet.
  globe.place = (w, H) => {
    const bar = $('#bar')?.offsetHeight || 0, flat = H < 380 && w > H * 1.2, small = !flat && H < 530; let x = w / 2, y, r, by = 0; el.classList.toggle('flat', flat); el.classList.toggle('small', small);
    if (flat) { r = (H - bar - 58) / 2; x = S.fa ? w - r - 42 : r + 42; y = bar + (H - bar) / 2; globe.dial.gap = 0; }
    else {
      const top = small ? 92 : bar + 104, low = small ? 76 : 88, half = small ? 42 : 50; r = Math.min(w / 2 - 34, (H - top - low - 36) / 2, 250); by = H - low; y = by - r - 12;
      const slack = y - r - 30 - top; if (slack > 0) { y -= slack * .45; by -= slack * .45; } globe.dial.gap = Math.ceil(Math.asin(Math.min(.95, (half + 12) / (r + 14))) * 57.3);
    }
    for (const [k, v] of Object.entries({ '--gx': x, '--gy': y, '--gr': r, '--by': by })) stage.style.setProperty(k, Math.round(v) + 'px'); return [x, y, r];
  }; globe.dial = { list: S.hist, gap: 20, rtl: S.fa };

  function press() { buzz(12); if (S.state.state !== 'off') run(call('disconnect')); else if (!S.servers.length) addDialog(); else run(call('connect', { id: cur().id })); }
  function choose() {
    if (!S.servers.length) return addDialog(); if (sheet) return;
    dialog(T('Choose a server', 'انتخاب سرور'), close => { sheet = chooser(() => close()); return h('div', { class: 'body' }, S.servers.length > 7 && h('div', { class: 'search' }, icon('search'), sheet.find), sheet.list); }, 'choose').then(() => sheet = null); $('dialog.choose .cur')?.scrollIntoView({ block: 'center' });
  }
  /** Everything about the connection that home leaves out. */
  function details() {
    if (S.state.state !== 'on' || info) return; const body = h('dl', { class: 'info' }); info = () => {
      const s = S.state, t = S.traffic, copy = (k, v) => [k, v, () => run(call('copy', { text: v }), T('Copied', 'کپی شد'))];
      const rows = [[T('Server', 'سرور'), nameOf(cur())], s.ip && copy(T('Exit address', 'آی‌پی خروجی'), s.ip), (s.cc || ccOf(cur())) && [T('Country', 'کشور'), country(s.cc || ccOf(cur()))], s.ping > 0 && [T('Delay', 'تأخیر'), s.ping + ' ms'], [T('Connected for', 'مدت اتصال'), span(Math.max(0, Date.now() / 1000 - s.since))], [T('Downloaded', 'دانلود'), bytes(t ? t.sdown : 0)], [T('Uploaded', 'آپلود'), bytes(t ? t.sup : 0)], copy(T('Local port', 'پورت محلی'), '127.0.0.1:' + s.port), s.lanPort > 0 && copy(T('For other devices', 'برای دستگاه‌های دیگر'), (S.lanIp || '0.0.0.0') + ':' + s.lanPort), s.core && [T('Core', 'هسته'), s.core]].filter(Boolean);
      if (body.children.length !== rows.length) body.replaceChildren(...rows.map(([k, , f]) => h('div', {}, h('dt', {}, k), h('dd', {}, h('bdi')), f && h('button', { class: 'ico', type: 'button', 'aria-label': T('Copy', 'کپی') + ' ' + k, onclick: f }, icon('copy'))))); rows.forEach((r, i) => { const d = $('bdi', body.children[i]); if (d.textContent !== r[1]) d.textContent = r[1]; });
    }; info(); dialog(T('This connection', 'این اتصال'), () => h('div', { class: 'body' }, body), 'small').then(() => info = null);
  }

  function state() {
    const s = S.state, on = s.state === 'on', busy = s.state === 'connecting' || s.state === 'reconnecting', c = cur(), dead = on && !s.checking && s.ping < 0, bad = !on && !busy && s.error; for (const [k, v] of Object.entries({ on, busy, off: !on && !busy, new: !c })) el.classList.toggle(k, v);
    st.textContent = dead ? T('No answer', 'بی‌پاسخ') : on ? T('Connected', 'متصل') : s.state === 'connecting' ? T('Connecting', 'در حال اتصال') : busy ? T('Reconnecting', 'اتصال دوباره') : bad ? T('Could not connect', 'وصل نشد') : c ? T('Not connected', 'وصل نیست') : T('Welcome to EXray', 'به EXray خوش آمدید');
    sub.className = bad || dead ? 'err sel' : ''; sub.textContent = bad ? tr(s.error) : on ? (s.checking ? T('Checking the connection', 'در حال بررسی اتصال') : dead ? T('Try another server.', 'سرور دیگری را امتحان کنید.') : s.plain ? T('This server does not encrypt your traffic.', 'این سرور ترافیک شما را رمز نمی‌کند.') : '') : busy ? nameOf(c) : c ? T('Tap the button to connect', 'برای اتصال دکمه را بزنید') : T('Add a server or a subscription to begin.', 'برای شروع، یک سرور یا اشتراک اضافه کنید.');
    pill.hidden = !on; ip.textContent = on && s.ip || ''; word.textContent = on ? T('Disconnect', 'قطع اتصال') : busy ? T('Cancel', 'انصراف') : c ? T('Connect', 'اتصال') : T('Add server', 'افزودن سرور'); const g = busy ? 'close' : c ? 'power' : 'plus'; if (glyph.dataset.g !== g) { glyph.dataset.g = g; glyph.replaceChildren(icon(g)); }
    pick.hidden = quick.hidden = !c; first.hidden = !!c; if (c) pick.replaceChildren(flag(c), h('div', {}, h('b', { dir: 'auto' }, nameOf(c)), h('small', { dir: 'ltr' }, kindOf(c))), pingEl(on && s.ping ? { ...c, ping: s.ping } : c), icon('chev'));
    const cc = on ? s.cc || ccOf(c) : ccOf(c); to.textContent = cc ? country(cc) : ''; globe.set({ state: s.state, cc }); clock(); data(); tiles();
  }
  function clock() { if (S.state.state === 'on') time.textContent = span(Math.max(0, Date.now() / 1000 - S.state.since)); info?.(); }
  function data() {
    const t = S.state.state === 'on' && S.traffic || { down: 0, up: 0 }, x = t.down + t.up; dn.set(t.down); up.set(t.up); globe.rate = x < 2000 ? 0 : Math.min(1, Math.log10(x / 2000) / 3.7); globe.dial.list = S.hist; if (dark.matches) globe.wake();
  }
  function tiles() {
    const best = S.testing?.kind === 'best', tile = (ic, label, text, f, cls = '') => h('button', { class: cls, 'aria-label': label + ': ' + text, onclick: f }, icon(ic), h('span', {}, text));
    quick.replaceChildren(tile(best ? 'subs' : 'bolt', T('Connect to', 'اتصال به'), best ? T('Testing', 'در حال تست') : T('Fastest', 'سریع‌ترین'), () => best ? call('stopTest') : fastest(), best ? 'spin' : ''),
      tile('routing', T('Routing', 'مسیریابی'), routeShort(), () => menu(quick, [...Object.entries(routes()).map(([v, t]) => [v === S.settings.routing ? 'check' : null, t, () => run(call('settings', { routing: v }))]), null, ['settings', T('Rules, blocking and DNS', 'قانون‌ها، مسدودسازی و DNS'), () => go('routing')]], T('What goes through the server', 'چه چیزی از سرور رد شود'))),
      S.settings.mode === 'tun' ? tile('apps', T('Apps', 'برنامه‌ها'), appsText(), () => apps()) : tile('plug', T('Local port', 'پورت محلی'), ':' + (S.state.port || S.settings.port), () => run(call('copy', { text: '127.0.0.1:' + (S.state.port || S.settings.port) }), T('Copied', 'کپی شد'))));
    const way = (ic, t, f, cls) => h('button', { class: 'btn ' + (cls || ''), onclick: f }, icon(ic), t); if (!S.servers.length) first.replaceChildren(way('copy', T('Paste from clipboard', 'چسباندن از کلیپ‌بورد'), () => importText(), 'main'), way('qr', T('Scan QR code', 'خواندن کد QR'), scanAdd), way('more', T('Other ways', 'راه‌های دیگر'), () => addDialog()));
  }
  // tablets and phones held sideways have room for the list next to the planet
  function list() { if (wide() && S.servers.length) { beside ||= chooser(); if (!side.firstChild) side.append(beside.list); beside.draw(); } else if (beside) { beside = null; side.replaceChildren(); } sheet?.draw(); }

  // pulling the drawer up opens the list
  let y0 = null; tray.addEventListener('pointerdown', e => y0 = e.clientY); tray.addEventListener('pointermove', e => { if (y0 !== null && y0 - e.clientY > 34) { y0 = null; tray.setPointerCapture(e.pointerId); if (S.servers.length) choose(); } }); for (const n of ['pointerup', 'pointercancel']) tray.addEventListener(n, () => y0 = null);

  const t = setInterval(clock, 1000), all = () => { state(); list(); }, turn = () => all(); let soon = 0; const later = () => { soon ||= setTimeout(() => { soon = 0; all(); }, 250); }; addEventListener('resize', turn); let was = S.state.state;
  return {
    el, enter() { all(); globe.resize(); }, leave() { clearInterval(t); clearTimeout(soon); removeEventListener('resize', turn); globe.stop(); },
    on: { state: () => { if (S.state.state === 'on' && was !== 'on') buzz([10, 60, 18]); was = S.state.state; all(); }, traffic: data, lists: all, settings: state, tests: later, testing: later, updating: list, theme: () => globe.theme() },
    key(e) { if (e.key === 'Enter' && e.target === document.body) press(); }
  };
}
