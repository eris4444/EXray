// Connection to the host program, shared state and small DOM helpers.
const host = window.chrome && window.chrome.webview, phone = window.exrayHost, gtk = !host && !phone && window.webkit?.messageHandlers?.exray; let seq = 0; const waiting = new Map(), handlers = {};

export const S = { phone: !!phone, linux: !!gtk, settings: {}, servers: [], subs: [], state: { state: 'off' }, traffic: null, log: [], activity: [], testing: null, updating: new Set(), version: '', fa: false, win: {}, update: null };

export function call(m, a = {}) { return new Promise((ok, no) => { const id = ++seq; waiting.set(id, [ok, no]); const t = JSON.stringify({ id, m, a }); phone ? phone.post(t) : gtk ? gtk.postMessage(t) : host.postMessage(t); }); }
export function on(ev, f) { (handlers[ev] ||= []).push(f); }
export function emit(ev, d) { for (const f of handlers[ev] || []) f(d); }
const take = d => { if (d.ev) return emit(d.ev, d.d); const w = waiting.get(d.id); if (!w) return; waiting.delete(d.id); d.e !== undefined ? w[1](new Error(d.e)) : w[0](d.r); };
if (phone || gtk) window.exrayIn = take; else host.addEventListener('message', e => take(e.data));

/** Both languages live side by side where the text is used. */
export const T = (en, fa) => S.fa ? fa : en;
/** The name of the computer's system, for texts the phone does not show. */
export const OS = () => S.linux ? T('Linux', 'لینوکس') : T('Windows', 'ویندوز');

export function h(tag, props, ...kids) {
  const e = document.createElement(tag);
  for (const k in props || {}) {
    const v = props[k]; if (v === undefined || v === null || v === false) continue;
    if (k === 'class') e.className = v; else if (k.startsWith('on')) e.addEventListener(k.slice(2), v); else if (k === 'value' || k === 'checked' || k === 'disabled' || k === 'selected') e[k] = v; else e.setAttribute(k, v === true ? '' : v);
  }
  add(e, kids); return e;
}
export function add(e, kids) { for (const k of [kids].flat(9)) if (k !== null && k !== undefined && k !== false) e.append(k.nodeType ? k : String(k)); return e; }
export const $ = (q, r = document) => r.querySelector(q), $$ = (q, r = document) => [...r.querySelectorAll(q)];

const ICONS = {
  home: 'M3.5 12a8.5 8.5 0 1 0 17 0 8.5 8.5 0 1 0-17 0M6 18 18.2 5.8M3.7 11c5 2.600 11.600 2.600 16.600 0', servers: 'M4 5h16v5H4zM4 14h16v5H4zM7.500 7.500h.01M7.500 16.500h.01M11 7.500h6M11 16.500h6', subs: 'M4 12a8 8 0 0 1 13.700-5.600L20 8.500M20 4v4.500h-4.500M20 12a8 8 0 0 1-13.700 5.600L4 15.500M4 20v-4.500h4.500',
  routing: 'M5 19V9a4 4 0 0 1 4-4h10M16 2l3 3-3 3M5 13h14M16 10l3 3-3 3', activity: 'M3 12h4l2.500-7 5 14 2.500-7h4', settings: 'M4 7h9M17 7h3M4 17h3M11 17h9M15 4.500v5M9 14.500v5', plus: 'M12 5v14M5 12h14', search: 'M10.500 4a6.500 6.500 0 1 0 0 13 6.500 6.500 0 1 0 0-13M20 20l-4.800-4.800', star: 'm12 4 2.500 5.100 5.600.8-4 4 .9 5.600-5-2.600-5 2.600.9-5.600-4-4 5.600-.8z',
  power: 'M12 3.500v8M7.200 6.200a7.800 7.800 0 1 0 9.600 0', back: 'M20 12H5M11 5.500 4.500 12l6.500 6.500', info: 'M12 3.500a8.500 8.500 0 1 0 0 17 8.500 8.500 0 1 0 0-17M12 11v5M12 8h.01', shield: 'M12 3.500 5 6v5.500c0 4.500 3 7.500 7 9 4-1.500 7-4.500 7-9V6z', moon: 'M19.500 14A8 8 0 1 1 10 4.500a6.500 6.500 0 0 0 9.500 9.500z', box: 'M4 8.500 12 4l8 4.500v7L12 20l-8-4.500zM4 8.500l8 4.500 8-4.500M12 13v7', plug: 'M9 3.500V8M15 3.500V8M6.500 8h11v3.500a5.500 5.500 0 0 1-11 0zM12 17v3.500',
  more: 'M5.5 12a.5.5 0 1 0 1 0 .5.5 0 1 0-1 0M11.5 12a.5.5 0 1 0 1 0 .5.5 0 1 0-1 0M17.5 12a.5.5 0 1 0 1 0 .5.5 0 1 0-1 0', min: 'M6 12h12', max: 'M6.500 6.500h11v11h-11z', unmax: 'M8.500 8.500v-3h10v10h-3M5.500 8.500h10v10h-10z', close: 'M6.500 6.500l11 11M17.500 6.500l-11 11', check: 'm5 12.500 4.500 4.500L19 7.500', down: 'M12 4v15M6 13.500l6 6 6-6', up: 'M12 20V5M6 10.500l6-6 6 6', chev: 'm9 6 6 6-6 6', trash: 'M5 7h14M10 7V4.500h4V7M7 7l.8 12.500h8.400L17 7', edit: 'M5 19h3.500L19 8.500 15.500 5 5 15.500z', copy: 'M9 9h10v11H9zM15 9V4H5v11h4', qr: 'M4 4h6v6H4zM14 4h6v6h-6zM4 14h6v6H4zM14 14h2.500v2.500M20 14v3M14 20h3M20 20h.01', bolt: 'M13 3 5 14h6l-1 7 8-11h-6z', timer: 'M12 6a7 7 0 1 0 0 14 7 7 0 1 0 0-14M12 9.500V13l2.500 1.500M9.500 3h5', link: 'M10 14a4 4 0 0 0 6 .4l3-3a4 4 0 0 0-5.700-5.700L12 7M14 10a4 4 0 0 0-6-.4l-3 3a4 4 0 0 0 5.700 5.700L12 17', file: 'M6 3h8l4 4v14H6zM14 3v4h4', warn: 'M12 4 2.500 20h19zM12 10v4.500M12 17.300h.01', apps: 'M4.500 4.500h6v6h-6zM13.500 4.500h6v6h-6zM4.500 13.500h6v6h-6zM16.500 13.500v6M13.500 16.500h6', image: 'M4 5h16v14H4zM4 16l5-5 4 4 2.500-2.500L20 17M15.500 9h.01', sort: 'M7 5v14M4 16l3 3 3-3M12 7h8M12 12h6M12 17h4', tick: 'M4.500 4.500h15v15h-15zM8 12.200l2.800 2.800L16.200 9.500'
};
export function icon(n, cls = '') { const s = document.createElementNS('http://www.w3.org/2000/svg', 'svg'); s.setAttribute('viewBox', '0 0 24 24'); s.setAttribute('class', 'i ' + cls); s.setAttribute('aria-hidden', 'true'); const p = document.createElementNS('http://www.w3.org/2000/svg', 'path'); p.setAttribute('d', ICONS[n]); s.append(p); return s; }

// ---------- text ----------
export function size(n, k = 1000) { if (n < 1000) return [String(Math.round(n)), 'B']; const u = ['KB', 'MB', 'GB', 'TB', 'PB']; let i = -1; do { n /= k; i++; } while (n >= 999.5 && i < 4); return [n >= 100 ? n.toFixed(0) : n >= 10 ? n.toFixed(1) : n.toFixed(2), u[i]]; }
export const bytes = (n, k) => S.fa ? '\u2066' + size(n, k).join(' ') + '\u2069' : size(n, k).join(' ');
/** Data of a subscription. Panels count 1024, so a plan of 10 GB has to read 10 GB. */
export const quota = n => bytes(n, 1024).replace(/(\.\d*?)0+(?= )/, '$1').replace('. ', ' ');
export function span(sec) { const p = n => String(n).padStart(2, '0'), d = Math.floor(sec / 86400), hh = Math.floor(sec / 3600) % 24, m = Math.floor(sec / 60) % 60, s = Math.floor(sec % 60); return (d ? d + T('d ', ' روز ') : '') + (d || hh ? p(hh) + ':' : '') + p(m) + ':' + p(s); }
export function ago(t) { if (!t) return T('never', 'هرگز'); const s = Date.now() / 1000 - t, f = new Intl.RelativeTimeFormat(S.fa ? 'fa-u-nu-latn' : 'en', { numeric: 'auto' }); return s < 60 ? T('just now', 'همین حالا') : s < 3600 ? f.format(-Math.floor(s / 60), 'minute') : s < 86400 ? f.format(-Math.floor(s / 3600), 'hour') : f.format(-Math.floor(s / 86400), 'day'); }
export function country(cc) { try { return new Intl.DisplayNames([S.fa ? 'fa' : 'en'], { type: 'region' }).of(cc); } catch { return cc; } }
const FLAG = /[\u{1F1E6}-\u{1F1FF}]{2}/u;
export const flagOf = cc => /^[A-Z]{2}$/.test(cc || '') ? String.fromCodePoint(...[...cc].map(c => 0x1F1A5 + c.charCodeAt(0))) : '';
/** Country of a server: measured on the last connection, else the flag in its name. */
export function ccOf(s) { if (!s) return ''; if (s.cc) return s.cc; const m = FLAG.exec(s.name); return m ? [...m[0]].map(c => String.fromCharCode(c.codePointAt(0) - 0x1F1A5)).join('') : ''; }
export const nameOf = s => s ? (s.name.replace(FLAG, '').trim() || s.name) : '';
const PROTO = { vless: 'VLESS', vmess: 'VMess', trojan: 'Trojan', ss: 'Shadowsocks', socks: 'SOCKS', http: 'HTTP', wireguard: 'WireGuard', hysteria2: 'Hysteria2', hysteria: 'Hysteria', tuic: 'TUIC', anytls: 'AnyTLS', custom: 'JSON' }; export { PROTO };
const NETS = { raw: 'TCP', ws: 'WebSocket', grpc: 'gRPC', xhttp: 'XHTTP', httpupgrade: 'HTTPUpgrade', kcp: 'mKCP' };
export function kindOf(s) { const p = [s.proto === 'custom' ? 'JSON ' + (PROTO[s.user] || s.user) : PROTO[s.proto] || s.proto]; if (['vless', 'vmess', 'trojan', 'custom'].includes(s.proto) && NETS[s.net] && s.net !== 'raw') p.push(NETS[s.net]); if (s.tls === 'reality') p.push('REALITY'); else if (s.tls === 'tls' && !['hysteria2', 'hysteria', 'tuic', 'anytls', 'trojan'].includes(s.proto)) p.push('TLS'); return p.join(' '); }

// ---------- messages of the host program ----------
const FA = [
  [/^Choose a server first/, 'اول یک سرور انتخاب کنید'], [/^The core stopped/, 'هسته از کار افتاد'], [/^The TUN adapter stopped/, 'کارت شبکه‌ی مجازی از کار افتاد'], [/^The core did not start in time/, 'هسته به‌موقع اجرا نشد'], [/^TUN mode needs your permission.*/, 'تونل کامل به اجازه‌ی شما نیاز دارد. در پنجره‌ی ویندوز Yes را بزنید یا از پراکسی سیستم استفاده کنید.'], [/^The TUN helper did not start/, 'بخش تونل کامل اجرا نشد'], [/^A program file is missing: (\S+)\. .*/, 'فایل $1 نیست. برای تعمیر، EXray را دوباره نصب کنید.'], [/^No free network ports are left/, 'پورت آزادی نمانده'], [/^The full tunnel needs your permission.*/, 'تونل کامل به اجازه‌ی شما نیاز دارد. رمز خود را در پنجره‌ی سیستم وارد کنید یا از پراکسی سیستم استفاده کنید.'], [/^The full tunnel (is not allowed to|needs permission to) create a network card.*/, 'تونل کامل اجازه‌ی ساخت کارت شبکه ندارد. EXray را با دستور نصب دوباره نصب کنید.'], [/^This desktop has no proxy setting.*/, 'این میزکار تنظیم پراکسی ندارد. از تونل کامل استفاده کنید یا پورت محلی را در برنامه‌ها بزنید.'], [/^The desktop proxy setting could not be changed/, 'تنظیم پراکسی میزکار عوض نشد'],
  [/^The server does not know this subscription.*/, 'سرور این اشتراک را نمی‌شناسد (404)'], [/^The subscription is empty/, 'اشتراک خالی است'], [/^Could not reach the subscription server.*/, 'اتصال به سرور اشتراک برقرار نشد'],
  [/^The server answered with error (\d+)/, 'سرور اشتراک خطای $1 داد'], [/^This file is not an EXray backup/, 'این فایل پشتیبان EXray نیست'], [/^The release has no checksum.*/, 'این نسخه چک‌سام ندارد و خودکار نصب نمی‌شود'], [/^The download stalled/, 'دانلود متوقف شد'], [/^The downloaded file is damaged.*/, 'فایل دانلودشده خراب است'],
  [/^(The JSON is damaged|The (Shadowsocks|VMess) link is damaged|Invalid Base64 text)/, 'این لینک یا کانفیگ خراب است'], [/^No servers were found in this text/, 'در این متن سروری پیدا نشد'], [/^The (list is empty|configuration has no proxy servers?|Clash profile has no servers)/, 'در این کانفیگ سروری نیست'], [/^This JSON is not a server configuration/, 'این JSON کانفیگ سرور نیست'], [/^Unsupported (link type|server type|transport|Shadowsocks plugin) "(.*)"/, '«$2» پشتیبانی نمی‌شود'], [/^This is not a share link/, 'این لینک سرور نیست'], [/^(The link has no|A server has no) .*address/, 'آدرس سرور در لینک نیست'], [/^The link has no UUID/, 'لینک UUID ندارد'], [/^The link has no password/, 'لینک رمز ندارد'], [/^(Invalid port|A server has an invalid port).*/, 'پورت سرور نادرست است'], [/^The QUIC transport was removed.*/, 'انتقال QUIC از Xray حذف شده و پشتیبانی نمی‌شود'], [/^The WireGuard (link|file) needs.*/, 'کلیدهای WireGuard کامل نیست'], [/^This text is too long for a QR code/, 'این متن برای کد QR طولانی است'],
  [/^(A task was canceled|The operation has timed out|The subscription server did not answer).*/, 'جوابی نیامد و زمان تمام شد'], 
  [/^EXray needs your permission to set up a VPN.*/, 'EXray برای ساختن VPN به اجازه‌ی شما نیاز دارد. دوباره وصل شوید و «تأیید» را بزنید.'], [/^Android did not allow the VPN.*/, 'اندروید اجازه‌ی VPN نداد. شاید برنامه‌ی VPN دیگری روی «همیشه روشن» باشد.'], [/^Android stopped the VPN service.*/, 'اندروید سرویس VPN را متوقف کرد. دوباره امتحان کنید.'], [/^The VPN interface could not be started/, 'رابط VPN اجرا نشد'], [/^Android does not let EXray start in the background.*/, 'اندروید نمی‌گذارد EXray در پس‌زمینه شروع شود. EXray را باز کنید و از آنجا وصل شوید.'], [/^Open EXray once and connect there.*/, 'یک بار EXray را باز کنید و از آنجا وصل شوید تا اندروید اجازه‌ی VPN را بپرسد.'],
  [/^(Unable to connect to the remote server|No such host is known|The remote name could not be resolved|Connection refused|Network is unreachable|No route to host|Connection timed out|hostname nor servname provided|Name or service not known|No address associated with hostname|Unable to resolve host).*/, 'اتصال به این آدرس ممکن نشد']
];
export function tr(m) { if (S.fa) for (const [r, t] of FA) if (r.test(m)) return m.replace(r, t); return m; }

// ---------- feedback ----------
export function toast(text, kind = '') {
  text = tr(text);
  const box = $('#toasts'); if (box.showPopover) { box.popover = 'manual'; if (box.matches(':popover-open')) box.hidePopover(); box.showPopover(); } // above an open dialog
  const t = h('div', { class: 'toast ' + kind, role: kind === 'error' ? 'alert' : 'status' }, icon(kind === 'error' ? 'warn' : 'check'), h('span', { dir: 'auto' }, text)); while (box.children.length > 2) box.firstChild.remove(); box.append(t); const bye = () => { t.classList.add('out'); setTimeout(() => t.remove(), 220); }; t.onclick = bye; setTimeout(bye, kind === 'error' ? 7000 : 3200);
}
export async function run(p, done) { try { const r = await p; if (done) toast(typeof done === 'function' ? done(r) : done); return r; } catch (e) { toast(e.message, 'error'); return undefined; } }

/** Opens a dialog. `build(close)` returns its content. Resolves with the value given to close. */
export function dialog(title, build, cls = '') {
  return new Promise(res => { let val; const d = h('dialog', { class: cls, 'aria-label': title }), close = v => { val = v; d.close(); }; add(d, [h('header', {}, h('h2', {}, title), h('button', { class: 'ico', type: 'button', 'aria-label': T('Close', 'بستن'), onclick: () => close() }, icon('close'))), build(close)]); d.addEventListener('close', () => { d.remove(); res(val); }); let down = false; d.addEventListener('pointerdown', e => down = e.target === d); d.addEventListener('click', e => { if (e.target === d && down) close(); }); document.body.append(d); d.showModal(); (S.phone ? d : $('.body input:not([readonly]), .body textarea', d) || $('footer .btn:last-child', d) || d).focus(); });
}
export const ask = (title, text, yes, danger) => dialog(title, close => [h('p', { class: 'ask', dir: 'auto' }, text), h('footer', {}, h('button', { class: 'btn', onclick: () => close(false) }, T('Cancel', 'انصراف')), h('button', { class: 'btn ' + (danger ? 'danger' : 'main'), onclick: () => close(true) }, yes))], 'small');

/** Context menu at a point or under an element. Items: [icon, text, action, options] or null for a gap. The title shows on the phone, where the menu is a sheet away from what was touched. */
export function menu(at, items, title) {
  $('.menu')?.remove(); $('.veil')?.remove(); const veil = S.phone && h('div', { class: 'veil', onclick: () => close() }), back = document.activeElement, m = h('div', { class: 'menu', role: 'menu' }, S.phone && title && h('h2', { dir: 'auto' }, title), items.filter(x => x || x === null).map(i => i ? h('button', { role: 'menuitem', class: i[3] || '', onclick: () => { close(); i[2](); } }, i[0] ? icon(i[0]) : h('i', { class: 'i' }), h('span', {}, i[1])) : h('hr'))); const host2 = at.target?.closest?.('dialog') || document.body; if (veil) host2.append(veil); host2.append(m);
  const r = m.getBoundingClientRect(); let x, y; if (at.getBoundingClientRect) { const b = at.getBoundingClientRect(); x = S.fa ? b.right - r.width : b.left; y = b.bottom + 6; if (y + r.height > innerHeight - 8) y = b.top - r.height - 6; } else { x = S.fa ? at.clientX - r.width : at.clientX; y = at.clientY; } m.style.left = Math.max(8, Math.min(innerWidth - r.width - 8, x)) + 'px'; m.style.top = Math.max(8, Math.min(innerHeight - r.height - 8, y)) + 'px';
  const close = () => { m.remove(); if (veil) veil.remove(); removeEventListener('pointerdown', out, true); removeEventListener('keydown', key, true); removeEventListener('blur', close); back?.focus?.({ preventScroll: true }); }, out = e => { if (!m.contains(e.target)) close(); }, key = e => { const b = $$('button', m), i = b.indexOf(document.activeElement); if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); close(); } else if (e.key === 'ArrowDown') { e.preventDefault(); b[(i + 1) % b.length].focus(); } else if (e.key === 'ArrowUp') { e.preventDefault(); b[(i - 1 + b.length) % b.length].focus(); } }; setTimeout(() => { if (veil) return; addEventListener('pointerdown', out, true); addEventListener('keydown', key, true); addEventListener('blur', close); }); if (!veil) $('button', m)?.focus({ preventScroll: true });
}
/** A short vibration. Browsers refuse it, with an error in the log, before the first tap. */
export const buzz = ms => { if (navigator.userActivation?.hasBeenActive) navigator.vibrate?.(ms); };
/** Touch: runs `f` when a finger rests on the element, and swallows the tap that would follow. */
export function hold(e, f) {
  let t = 0, x, y; const stop = () => { clearTimeout(t); t = 0; };
  // the menu opens under the finger, so the tap of lifting it has to be swallowed wherever it lands
  const swallow = () => { const no = ev => { ev.stopPropagation(); ev.preventDefault(); }, end = () => setTimeout(() => { removeEventListener('click', no, true); removeEventListener('pointerup', end, true); removeEventListener('pointercancel', end, true); }, 60); addEventListener('click', no, true); addEventListener('pointerup', end, true); addEventListener('pointercancel', end, true); };
  e.addEventListener('pointerdown', ev => { x = ev.clientX; y = ev.clientY; stop(); t = setTimeout(() => { t = 0; swallow(); buzz(12); f(); }, 430); });
  e.addEventListener('pointermove', ev => { if (t && Math.hypot(ev.clientX - x, ev.clientY - y) > 9) stop(); });
  for (const n of ['pointerup', 'pointercancel', 'pointerleave']) e.addEventListener(n, stop);
}
