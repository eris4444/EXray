// Frame of the window: title bar, navigation, events from the host and the global shortcuts.
import { S, T, h, $, $$, icon, call, on, run, toast, ask, menu, dialog, tr } from './core.js';
import { home } from './home.js';
import { servers } from './servers.js';
import { subs, routing, activity } from './pages.js';
import { settings } from './settings.js';
import { addDialog, importText, updateDialog } from './forms.js';

const PAGES = { home, servers, subs, routing, activity, settings };
let name = 'home', page = null, from = 'home';
const INNER = ['routing', 'activity']; // on the phone these open from another page and have a way back

const pageTitles = () => [['home', T('Home', 'خانه')], ['servers', T('Servers', 'سرورها')], ['subs', T('Subscriptions', 'اشتراک‌ها')], ['routing', T('Routing', 'مسیریابی')], ['activity', T('Activity', 'گزارش')], ['settings', T('Settings', 'تنظیمات')]];

export function go(to, arg) {
  $('.veil')?.click(); document.body.dataset.page = to; if (!INNER.includes(to)) from = to;
  if (page?.leave) page.leave();
  name = to; page = PAGES[to](arg); const m = $('main'); m.replaceChildren(page.el); if (S.phone) crumb(INNER.includes(to) ? pageTitles().find(p => p[0] === to)[1] : ''); if (page.enter) page.enter();
  const lit = S.phone && INNER.includes(to) ? 'settings' : to; for (const b of document.querySelectorAll('nav button')) b.dataset.p === lit ? b.setAttribute('aria-current', 'page') : b.removeAttribute('aria-current');
}

/** Phone: the title of an inner page with the way back, in place of the top bar. Empty text removes it. */
export function crumb(title) { $('#crumb').replaceChildren(...(title ? [h('button', { class: 'ico', 'aria-label': T('Back', 'بازگشت'), onclick: () => exrayBack() }, icon('back')), h('h1', {}, title)] : [])); }

function look() {
  const r = document.documentElement, s = S.settings; r.lang = S.fa ? 'fa' : 'en'; r.dir = S.fa ? 'rtl' : 'ltr';
  r.dataset.theme = s.theme === 'lightbox' ? 'lightbox' : 'film'; r.dataset.accent = s.accent || 'safelight';
}

function frame() {
  const w = (op, label, ic, cls = '') => h('button', { class: 'w ' + cls, tabindex: -1, 'aria-label': label, 'data-op': op, onclick: () => call('win', { op }) }, icon(ic));
  const bar = h('div', { id: 'bar' },
    h('div', { class: 'brand' }, h('img', { src: 'img/logo.png', alt: '' }), 'EXray'), h('div', { class: 'grow' }), h('span', { id: 'new' }),
    h('button', { class: 'lang', lang: S.fa ? 'en' : 'fa', title: S.fa ? 'Switch to English' : 'تغییر زبان به فارسی', onclick: () => run(call('settings', { lang: S.fa ? 'en' : 'fa' })) }, S.fa ? 'English' : 'فارسی'),
    S.phone ? h('button', { class: 'ico', 'aria-label': T('Add servers', 'افزودن سرور'), onclick: () => addDialog() }, icon('plus')) : [w('min', T('Minimise', 'کوچک کردن'), 'min'), w('max', T('Maximise', 'بزرگ کردن'), S.win.max ? 'unmax' : 'max'), w('close', T('Close', 'بستن'), 'close', 'x')]);
  if (!S.phone) bar.addEventListener('mousedown', e => { if (e.button || e.target.closest('button')) return; e.preventDefault(); call('win', { op: e.detail === 2 ? 'max' : 'drag' }); });
  if (!S.phone) bar.addEventListener('contextmenu', e => { if (!e.target.closest('button')) call('win', { op: 'menu' }); });
  const ic = { home: 'home', servers: 'servers', subs: 'subs', routing: 'routing', activity: 'activity', settings: 'settings' };
  const nav = h('nav', { 'aria-label': T('Pages', 'صفحه‌ها') }, pageTitles().map(([id, t]) => h('button', { 'data-p': id, class: id === 'settings' ? 'end' : '', onclick: () => go(id) }, icon(ic[id]), t)));
  $('#app').replaceChildren(bar, nav, h('main')); if (S.phone) bar.after(h('div', { id: 'crumb' })); newBadge();
}
function newBadge() { document.body.classList.toggle('fresh', !!S.update); const b = $('#new'); if (b) b.replaceChildren(...(S.update ? [h('button', { class: 'new', dir: 'auto', onclick: updateDialog }, T('Update to ', 'به‌روزرسانی به ') + S.update.version)] : [])); }

/** The phone has its own stylesheet and a few dialogs of its own (android/web). */
async function dress() {
  const r = document.documentElement; r.dataset.os = 'android'; for (const s of document.styleSheets) for (const x of s.cssRules) if (x.selectorText?.includes(':hover')) x.selectorText = x.selectorText.replaceAll(':hover', ':active'); // a finger does not hover
  const l = h('link', { rel: 'stylesheet', href: 'css/phone.css' }), ready = new Promise(ok => l.onload = l.onerror = ok); document.head.append(l); [S.ext] = await Promise.all([import('./phone.js'), ready]); PAGES.home = S.ext.home;
}
/** Linux has neither Bahnschrift nor Segoe UI: the same letters as the phone (linux/web). */
function desk() {
  document.documentElement.dataset.os = 'linux'; const l = h('link', { rel: 'stylesheet', href: 'css/linux.css' }); document.head.append(l); return new Promise(ok => l.onload = l.onerror = ok);
}
/** The back button of the phone. Returns false when there is nothing left to close. */
window.exrayBack = () => {
  const v = $('.veil'), d = $$('dialog[open]').pop(); if (v) v.click(); else if (d) d.close(); else if (page?.back?.()) return true; else if (INNER.includes(name)) go(from); else if (name !== 'home') go('home'); else return false; return true;
};

async function load(first) {
  if (first && S.phone) await dress(); if (first && S.linux) await desk(); const d = await call('init');
  Object.assign(S, { version: d.version, fa: d.persian, settings: d.settings, servers: d.servers, subs: d.subs, state: d.state, traffic: d.traffic, log: d.log, win: d.window, dataDir: d.dataDir, lanIp: d.lanIp, update: d.update, selected: d.settings.selected });
  document.body.classList.toggle('maxed', S.win.max); look(); frame(); go(name);
  if (first && d.recovered) toast(T('The data file was damaged, so the last good copy was restored', 'فایل داده خراب بود؛ آخرین نسخه‌ی سالم برگردانده شد'), 'error');
}
const tell = (k, d) => page?.on?.[k]?.(d);

on('state', d => {
  const fresh = d.state === 'on' && S.state.state !== 'on'; if (fresh) { S.hist = []; S.traffic = null; } S.state = d; if (d.server) S.selected = d.server;
  if (d.cc && d.state === 'on') { const s = S.servers.find(x => x.id === d.server); if (s && d.cc.length === 2) s.cc = d.cc; } tell('state', d);
});
on('traffic', d => { S.traffic = d; (S.hist ||= []).push([d.down, d.up]); if (S.hist.length > 120) S.hist.shift(); tell('traffic', d); });
on('lists', d => { S.servers = d.servers; S.subs = d.subs; S.selected = d.selected; tell('lists', d); });
on('settings', d => {
  const o = S.settings; S.settings = d; S.selected = d.selected || S.selected; if (o.lang !== d.lang) { load(); return; }
  if (o.theme !== d.theme || o.accent !== d.accent) { look(); tell('theme'); } tell('settings', d);
});
on('log', d => { S.log.push(...d); if (S.log.length > 1500) S.log.splice(0, S.log.length - 1500); tell('log', d); });
on('activity', d => { S.activity.push(...d); if (S.activity.length > 600) S.activity.splice(0, S.activity.length - 600); tell('activity', d); });
on('tests', d => {
  const m = new Map(S.servers.map(s => [s.id, s])); for (const t of d) { const s = m.get(t.id); if (!s) continue; s.ping = t.ping; s.speed = t.speed; if (S.testing && S.testing.kind !== 'speed') S.testing.left.delete(t.id); } tell('tests', d);
});
on('testing', d => { S.testing = d.on ? { kind: d.kind, left: new Set(d.ids), total: d.ids.length } : null; tell('testing', d); });
on('updating', d => { S.updating = new Set(d); tell('updating', d); });
on('subsDone', d => { for (const e of d.errors.slice(0, 2)) toast(e.replace(/^(.*?: )(.*)$/s, (_, a, b) => a + tr(b)), 'error'); if (d.ok) toast(S.fa ? `${d.servers} سرور به‌روز شد` : `Updated ${d.servers} server${d.servers === 1 ? '' : 's'}`); });
on('toast', d => toast(d.text, d.kind)); on('progress', d => tell('progress', d) ?? document.dispatchEvent(new CustomEvent('progress', { detail: d })));
on('window', d => { S.win = d; document.body.classList.toggle('maxed', d.max); $('#bar [data-op=max]')?.replaceChildren(icon(d.max ? 'unmax' : 'max')); });
on('update', d => { S.update = d; newBadge(); tell('update', d); });
on('link', async l => { if (await ask(T('Add this to EXray?', 'به EXray اضافه شود؟'), T('A web page or another program sent: ', 'یک صفحه‌ی وب یا برنامه‌ی دیگر این را فرستاده: ') + (l.length > 300 ? l.slice(0, 300) + '…' : l), T('Add', 'اضافه کن'))) importText(l); });

// ---------- keyboard, clipboard, drop ----------
const typing = e => e.target.closest?.('input,textarea,select,.sel');
addEventListener('keydown', e => {
  const open = $('dialog[open]'); if (e.ctrlKey && !e.altKey && !open) {
    const n = '123456'.indexOf(e.key); if (n >= 0) { e.preventDefault(); go(Object.keys(PAGES)[n]); return; }
    if (e.code === 'KeyV' && !typing(e)) { e.preventDefault(); importText(); return; }
    if (e.code === 'KeyF') { e.preventDefault(); if (!$('.search input')) go('servers'); $('.search input')?.focus(); return; }
  }
  if (e.key === 'F5' || (e.ctrlKey && e.code === 'KeyR')) { e.preventDefault(); if (!open && S.subs.length) run(call('updateSubs', { ids: [] })); return; }
  if (!open && !typing(e)) page?.key?.(e);
});
addEventListener('contextmenu', e => {
  const t = e.target.closest?.('input:not([type=checkbox]),textarea'); e.preventDefault(); if (!t) return; const some = t.selectionStart !== t.selectionEnd, put = x => { t.focus(); document.execCommand('insertText', false, x); };
  menu({ clientX: e.clientX, clientY: e.clientY, target: t }, [some && ['copy', T('Copy', 'کپی'), () => call('copy', { text: t.value.slice(t.selectionStart, t.selectionEnd) })], !t.readOnly && ['file', T('Paste', 'چسباندن'), async () => put(await call('clip'))], [null, T('Select all', 'انتخاب همه'), () => { t.focus(); t.select(); }]]);
});
addEventListener('dragover', e => { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; });
addEventListener('drop', async e => { e.preventDefault(); const f = [...e.dataTransfer.files].filter(x => x.size < 2e7), t = f.length ? (await Promise.all(f.map(x => x.text()))).join('\n') : e.dataTransfer.getData('text'); if (t) importText(t); });
$('#grip').addEventListener('mousedown', e => { if (!e.button) { e.preventDefault(); call('win', { op: 'top' }); } });

load(true).catch(e => dialog('EXray', () => h('p', { class: 'ask' }, e.message), 'small'));
