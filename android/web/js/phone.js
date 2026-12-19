// What only the phone has: reading QR codes, choosing apps for the tunnel, and the battery setting.
import { S, T, h, icon, call, run, toast, dialog } from './core.js';
import { seg } from './home.js';
import { line } from './pages.js';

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
