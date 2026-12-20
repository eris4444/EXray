// What only the phone has: reading QR codes, choosing apps for the tunnel, the battery setting, and its own shape of the settings and subscriptions.
import { S, T, h, icon, call, run, toast, dialog, quota, ago, country, tr, $, $$ } from './core.js';
import { seg, appsText } from './home.js';
import { line } from './pages.js';
import { importText } from './forms.js';
import { knows, low, part, dataLeft, timeLeft, subName } from './groups.js';
import { go, crumb } from './app.js';
export { home } from './phone-home.js';

let lib; const reader = () => lib ||= new Promise((ok, no) => { const s = h('script', { src: 'lib/jsqr.js' }); s.onload = () => ok(window.jsQR); s.onerror = () => { lib = null; no(new Error(T('The QR reader could not be loaded', 'کدخوان QR بارگذاری نشد'))); }; document.head.append(s); });
const canvas = document.createElement('canvas'), pen = canvas.getContext('2d', { willReadFrequently: true });
/** Text of the QR code in a picture or video frame, or null. `cut` takes the middle square only. */
function look(read, src, w, h2, size, cut) {
  const side = Math.min(w, h2), sw = cut ? side : w, sh = cut ? side : h2, k = Math.min(1, size / Math.max(sw, sh)); canvas.width = Math.max(1, Math.round(sw * k)); canvas.height = Math.max(1, Math.round(sh * k));
  pen.fillStyle = '#fff'; pen.fillRect(0, 0, canvas.width, canvas.height); pen.drawImage(src, (w - sw) / 2, (h2 - sh) / 2, sw, sh, 0, 0, canvas.width, canvas.height);
  const d = pen.getImageData(0, 0, canvas.width, canvas.height); return read(d.data, d.width, d.height, { inversionAttempts: 'attemptBoth' })?.data || null;
}

/** Reads a QR code with the camera. */
export async function scan() {
  const read = await run(reader()); if (!read) return null;
  if (!await run(call('camera'))) { toast(T('EXray may not use the camera. Allow it in the app settings of Android.', 'EXray اجازه‌ی دوربین ندارد. در تنظیمات برنامه در اندروید اجازه بدهید.'), 'error'); return null; }
  let stream; try { stream = await navigator.mediaDevices.getUserMedia({ video: { facingMode: 'environment', width: { ideal: 1280 }, height: { ideal: 720 } } }); } catch { toast(T('The camera could not be opened', 'دوربین باز نشد'), 'error'); return null; }
  const stop = () => stream.getTracks().forEach(t => t.stop());
  const found = await dialog(T('Scan a QR code', 'خواندن کد QR'), close => {
    const v = h('video', { playsinline: true, muted: true, autoplay: true }); v.muted = true; v.srcObject = stream; v.play().catch(() => { }); let last = 0;
    const turn = t => { if (!v.isConnected && last) return; if (v.isConnected && v.videoWidth && t - last > 140) { last = t; const x = look(read, v, v.videoWidth, v.videoHeight, 640, true); if (x) { navigator.vibrate?.(30); return close(x); } } requestAnimationFrame(turn); }; requestAnimationFrame(turn);
    return h('div', { class: 'cam' }, v, h('i'), h('p', {}, T('Hold the code inside the frame.', 'کد را داخل کادر بگیرید.')));
  }, 'scan'); stop(); return found || null;
}

/** Reads a QR code and adds what is in it. */
export async function scanAdd() { const x = await scan(); if (x) importText(x); }

/** Reads a QR code from a picture on the phone. */
export async function picture() {
  const read = await run(reader()); if (!read) return null; const f = await new Promise(ok => { const i = h('input', { type: 'file', accept: 'image/*' }); i.onchange = () => ok(i.files[0]); i.oncancel = () => ok(null); i.click(); }); if (!f) return null;
  try {
    const b = await createImageBitmap(f); for (const size of [1000, 2000, 500]) { const x = look(read, b, b.width, b.height, size) || look(read, b, b.width, b.height, size, true); if (x) return x; }
    toast(T('There is no QR code in this picture', 'در این عکس کد QR نیست'), 'error');
  } catch { toast(T('This picture could not be opened', 'این عکس باز نشد'), 'error'); } return null;
}

/** Which apps use the tunnel. */
export async function apps() {
  const list = await run(call('apps')); if (!list) return; let mode = S.settings.appMode || '', q = '', system = false; const sel = new Set(S.settings.apps), names = new Intl.Collator(S.fa ? 'fa' : 'en'); list.sort((a, b) => sel.has(b.id) - sel.has(a.id) || names.compare(a.name, b.name));
  return dialog(T('Apps in the tunnel', 'برنامه‌های داخل تونل'), close => {
    const box = h('div', { class: 'list' }), note = h('p', { class: 'dim' }), find = h('input', { class: 'in', type: 'search', placeholder: T('Search', 'جست‌وجو'), 'aria-label': T('Search', 'جست‌وجو'), oninput: () => { q = find.value.trim().toLowerCase(); draw(); } });
    const sys = h('button', { class: 'sw', type: 'button', role: 'switch', 'aria-checked': 'false', 'aria-label': T('Show system apps', 'نمایش برنامه‌های سیستم'), onclick: () => { system = !system; sys.setAttribute('aria-checked', String(system)); draw(); } }), tools = h('div', { class: 'tools' }, h('div', { class: 'search' }, icon('search'), find), h('label', {}, sys, T('System', 'سیستم')));
    function draw() {
      note.textContent = { '': T('Every app uses the tunnel.', 'همه‌ی برنامه‌ها از تونل رد می‌شوند.'), only: T('Only the apps you tick use the tunnel.', 'فقط برنامه‌هایی که تیک بزنید از تونل رد می‌شوند.'), except: T('The apps you tick stay outside, for example banking apps.', 'برنامه‌هایی که تیک بزنید بیرون می‌مانند؛ مثلاً برنامه‌های بانکی.') }[mode]; tools.hidden = box.hidden = !mode; if (!mode) return;
      const l = list.filter(a => (system || !a.system || sel.has(a.id)) && (!q || (a.name + ' ' + a.id).toLowerCase().includes(q)));
      box.replaceChildren(...(l.length ? l.map(a => { const b = h('button', { class: 'mini', type: 'button', role: 'checkbox', 'aria-checked': String(sel.has(a.id)), 'data-id': a.id, onclick: () => { sel.has(a.id) ? sel.delete(a.id) : sel.add(a.id); b.setAttribute('aria-checked', String(sel.has(a.id))); } }, h('img', { src: 'icon/' + a.id, alt: '', loading: 'lazy', width: 36, height: 36 }), h('b', { dir: 'auto' }, a.name), h('i', { class: 'box' }, icon('check'))); return b; }) : [h('p', { class: 'dim none' }, T('No app matches', 'برنامه‌ای پیدا نشد'))]));
    }
    draw(); const pick = seg(T('Apps in the tunnel', 'برنامه‌های داخل تونل'), [['', T('All', 'همه')], ['only', T('Only these', 'فقط این‌ها')], ['except', T('All but these', 'همه جز این‌ها')]], mode, v => { mode = v; draw(); });
    const done = async () => { if (mode && !sel.size) return toast(T('Tick at least one app', 'دست‌کم یک برنامه را تیک بزنید'), 'error'); const known = new Set(list.map(a => a.id)); if (await run(call('settings', { appMode: mode, apps: [...sel].filter(x => known.has(x)) }))) close(true); };
    return [h('div', { class: 'body' }, pick, note, tools, box), h('footer', {}, h('button', { class: 'btn', onclick: () => close() }, T('Cancel', 'انصراف')), h('button', { class: 'btn main', onclick: done }, T('Save', 'ذخیره')))];
  }, 'apps');
}

/** The line in the settings that keeps Android from stopping EXray. */
export function battery(btn) {
  const b = btn(T('Allow', 'اجازه بده'), async () => { const ok = await run(call('battery')); if (ok !== undefined) show(ok); }), show = on => { b.disabled = on; b.textContent = on ? T('Allowed', 'مجاز است') : T('Allow', 'اجازه بده'); }; call('phone').then(p => show(p.battery)).catch(() => { });
  return line(T('Keep running in the background', 'ادامه در پس‌زمینه'), T('Some phones stop apps to save battery, which cuts the connection.', 'بعضی گوشی‌ها برای صرفه‌جویی باتری برنامه‌ها را می‌بندند و اتصال قطع می‌شود.'), b);
}

// ---------- subscriptions ----------
/** What is left of a subscription, as marks on a small dial like the one around the planet. */
function dial(v, text, unit) {
  const N = 40, NS = 'http://www.w3.org/2000/svg', g = document.createElementNS(NS, 'svg'); g.setAttribute('viewBox', '0 0 100 100'); g.setAttribute('aria-hidden', 'true');
  for (let i = 0; i < N; i++) { const a = (i / N * 360 - 90) * Math.PI / 180, l = document.createElementNS(NS, 'line'), on = i < Math.ceil(v * N - .001); for (const [k, r] of [['1', 38], ['2', on ? 48 : 45]]) { l.setAttribute('x' + k, (50 + Math.cos(a) * r).toFixed(2)); l.setAttribute('y' + k, (50 + Math.sin(a) * r).toFixed(2)); } if (on) l.setAttribute('class', 'l'); g.append(l); }
  return h('div', { class: 'dial' }, g, h('b', { dir: 'ltr' }, text, unit && h('small', {}, unit)));
}
export function subCard(s, n, update, more, date) {
  const busy = S.updating.has(s.id), left = 100 - part(s), known = knows(s); update.className = 'btn' + (busy ? ' busy' : ''); update.append(T('Update', 'به‌روزرسانی'));
  return h('article', { class: 'card' + (low(s) ? ' hot' : '') }, h('header', {}, known && (s.total ? dial(left / 100, String(Math.round(left)), '%') : dial(1, '∞')), h('div', {}, h('h3', {}, h('bdi', {}, subName(s))), known ? [h('p', { class: 'left' }, dataLeft(s)), h('p', { class: 'left' }, s.expire ? timeLeft(s.expire, true) : T('No expiry', 'بدون انقضا'))] : s.updated > 0 && h('p', { class: 'dim' }, T('This provider does not report data or time.', 'این سرویس‌دهنده حجم و زمان را اعلام نمی‌کند.'))), more),
    s.error && h('p', { class: 'err sel' }, tr(s.error)), known && (s.total > 0 || s.expire > 0) && h('p', { class: 'fine' }, s.total > 0 && h('span', {}, T(`${quota(s.used)} of ${quota(s.total)} used`, `${quota(s.used)} از ${quota(s.total)} مصرف شده`)), s.expire > 0 && h('span', {}, T('Ends ', 'پایان: ') + date(s.expire))),
    h('footer', {}, h('button', { class: 'btn', onclick: () => go('servers', s.id) }, icon('servers'), T(`${n} server${n === 1 ? '' : 's'}`, `${n} سرور`)), update), h('p', { class: 'fine' }, T('Updated ', 'به‌روزرسانی: ') + ago(s.updated), !s.enabled && T(' (automatic update is off)', ' (خودکار خاموش است)')));
}

// ---------- settings ----------
/** The sections of the settings as a short list; `open` is the one on screen, 0 the list itself. */
export function panels(parts, open, show) {
  const title = i => $('h2', parts[i]).textContent, s = S.settings; crumb(open ? title(open) : ''); if (open) { $('h2', parts[open]).hidden = true; return [parts[open]]; }
  const row = (ic, t, d, f) => h('button', { class: 'way', onclick: f }, icon(ic), h('span', {}, h('b', {}, t), d && h('small', {}, d)), icon('chev')), part = (i, ic, d) => row(ic, title(i), d, () => show(i));
  return [parts[0],
    h('div', { class: 'group' }, part(1, 'plug', s.mode === 'tun' ? 'VPN' + T(', ', '، ') + appsText() : T('Port only', 'فقط پورت')), row('routing', T('Routing', 'مسیریابی'), { global: T('Everything goes through the server', 'همه‌چیز از سرور رد می‌شود'), country: T('Direct inside ', 'مستقیم برای ') + country(s.country.toUpperCase()), custom: T('My rules', 'قانون‌های من') }[s.routing], () => go('routing')), part(2, 'shield', [s.fragment && T('Split packets', 'بسته‌های تکه‌تکه'), s.mux && 'mux'].filter(Boolean).join(T(', ', '، ')) || T('Off', 'خاموش'))),
    h('div', { class: 'group' }, part(3, 'moon', T('Automatic start, battery, notifications', 'شروع خودکار، باتری، اعلان‌ها')), part(4, 'subs', s.subHours ? T(`Updated every ${s.subHours} hours`, `به‌روزرسانی هر ${s.subHours} ساعت`) : T('Updated by hand', 'به‌روزرسانی دستی')), part(5, 'box', T('Backup, lists, total traffic', 'پشتیبان، فهرست‌ها، کل مصرف')), row('activity', T('Activity', 'گزارش'), T('Opened addresses and messages of the cores', 'آدرس‌های بازشده و پیام‌های هسته‌ها'), () => go('activity'))),
    h('div', { class: 'group' }, part(6, 'info', S.update ? T(`Version ${S.update.version} is ready`, `نسخه‌ی ${S.update.version} آماده است`) : T('Updates and licences', 'به‌روزرسانی و مجوزها')))];
}

// ---------- fingers ----------
// The whole line flips its switch.
document.addEventListener('click', e => { const l = e.target.closest('.set'); if (!l || e.target.closest('button, input, select, a')) return; const c = $$('button, input, select', l); if (c.length === 1 && c[0].matches('.sw')) c[0].click(); });
// Sheets close when their top is pulled down.
document.addEventListener('pointerdown', e => {
  const d = e.target.closest('dialog > header')?.parentNode; if (!d || e.target.closest('button')) return; let y = 0; const t0 = e.timeStamp; d.setPointerCapture(e.pointerId); d.style.transition = 'none';
  const move = m => { y = Math.max(0, m.clientY - e.clientY); d.style.transform = `translateY(${y}px)`; };
  const end = m => { for (const [n, f] of [['pointermove', move], ['pointerup', end], ['pointercancel', end]]) d.removeEventListener(n, f); d.style.transition = 'transform .18s ease-out'; const away = m.type === 'pointerup' && (y > 110 || (y > 30 && y / (m.timeStamp - t0) > .6)); d.style.transform = away ? 'translateY(100%)' : ''; if (away) setTimeout(() => d.close(), 170); };
  d.addEventListener('pointermove', move); d.addEventListener('pointerup', end); d.addEventListener('pointercancel', end);
});
