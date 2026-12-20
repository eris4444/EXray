// The server table. Only the visible rows exist in the page, so lists with thousands of servers stay quick.
import { S, T, h, icon, call, run, ask, menu, hold, bytes, nameOf, kindOf, toast } from './core.js';
import { flag, pingEl } from './home.js';
import { groupsOf, groupHead, isOpen } from './groups.js';
import { addDialog, serverDialog, qrDialog, configDialog, importText } from './forms.js';
import { go } from './app.js';

const ROW = S.phone ? 70 : 58, HEAD = S.phone ? 98 : 74, keep = { tab: 'all', sort: '', dir: 1 };

export function servers(tabTo) {
  if (tabTo !== undefined) keep.tab = tabTo;
  let q = '', match = [], view = [], pos = [], heads = [], drawn = new Map(),  focus = -1, anchor = -1, sel = new Set(), rows = new Map();
  const find = h('input', { class: 'in', type: 'search', placeholder: T('Name, address or type', 'نام، آدرس یا نوع'), 'aria-label': T('Search', 'جست‌وجو'), oninput: () => { q = find.value.trim().toLowerCase(); box.scrollTop = 0; compute(); } });
  const test = h('button', { class: 'btn', onclick: () => S.testing ? call('stopTest') : testMenu(test, match) }), more = h('button', { class: 'ico', 'aria-label': T('More', 'بیشتر'), onclick: () => menu(more, [
    ['bolt', T('Connect to the fastest', 'اتصال به سریع‌ترین'), () => run(call('best', keep.tab === 'all' || keep.tab === 'fav' ? { all: true } : { sub: keep.tab === 'mine' ? '' : keep.tab }))],
    S.phone && ['sort', T('Sort', 'مرتب‌سازی'), () => menu(more, [['', T('As added', 'به ترتیب افزودن')], ['ping', T('Delay', 'تأخیر')], ['speed', T('Speed', 'سرعت')], ['name', T('Name', 'نام')]].map(([k, t]) => [keep.sort === k ? 'check' : null, t, () => { keep.sort = k; keep.dir = 1; compute(); }]))],
    ['copy', T('Copy all links', 'کپی همه‌ی لینک‌ها'), () => copy(match)], ['trash', T('Delete servers that gave no reply', 'حذف سرورهای بی‌پاسخ'), clean, 'danger']]) }, icon('more'));
  const tabs = h('div', { class: 'tabs', role: 'tablist' }), cols = h('div', { class: 'cols' }), inner = h('div', { class: 'in2' }), box = h('div', { class: 'scroll', id: 'list', tabindex: 0, role: 'listbox', 'aria-multiselectable': 'true', 'aria-label': T('Servers', 'سرورها'), onscroll: () => paint() }, inner), bar = h('div', { class: 'selbar' }), none = h('div', { class: 'empty' });
  const el = h('div', { class: 'page list' }, h('div', { class: 'head' }, h('h1', {}, T('Servers', 'سرورها')), h('div', { class: 'search' }, icon('search'), find), test, h('button', { class: 'btn main', onclick: () => addDialog() }, icon('plus'), T('Add', 'افزودن')), more), tabs, cols, none, box, bar);
  tabs.addEventListener('wheel', e => { tabs.scrollLeft += e.deltaY; }, { passive: true });

  const inTab = s => keep.tab === 'all' || (keep.tab === 'fav' ? s.fav : keep.tab === 'mine' ? !s.sub : s.sub === keep.tab);
  const current = () => S.state.state !== 'off' ? S.state.server : S.selected;
  const picked = () => S.servers.filter(s => sel.has(s.id));
  const VAL = { name: s => nameOf(s).toLowerCase(), addr: s => s.addr, ping: s => s.ping > 0 ? s.ping : s.ping < 0 ? 1e9 : 1e8, speed: s => -(s.speed || 0) };

  function compute() {
    const known = new Set(S.servers.map(s => s.id)); for (const id of sel) if (!known.has(id)) sel.delete(id); if (!['all', 'fav', 'mine'].includes(keep.tab) && !S.subs.some(x => x.id === keep.tab)) keep.tab = 'all';
    const at = view[focus]?.id; match = S.servers.filter(s => inTab(s) && (!q || (s.name + ' ' + s.addr + ' ' + kindOf(s)).toLowerCase().includes(q)));
    if (keep.sort) { const f = VAL[keep.sort], k = new Map(match.map(s => [s, f(s)])), c = new Intl.Collator(undefined, { numeric: true }); match.sort((a, b) => (typeof k.get(a) === 'number' ? k.get(a) - k.get(b) : c.compare(k.get(a), k.get(b))) * keep.dir); }
    // Under "all" every subscription gets its own header; the page of one subscription shows just that one.
    const all = keep.tab === 'all', one = S.subs.find(x => x.id === keep.tab), parts = all && S.subs.length ? groupsOf(match).filter(g => g[1].length || !q) : one && !q ? [[one, match]] : null; let y = 6; view = []; pos = []; heads = [];
    for (const [x, l] of parts || [[null, match]]) { if (parts) { heads.push({ y, x, l, close: all }); y += HEAD; } if (parts && all && !isOpen(x ? x.id : '')) continue; for (const s of l) { view.push(s); pos.push(y); y += ROW; } }
    focus = at ? view.findIndex(s => s.id === at) : -1; inner.style.height = y + (S.phone ? 84 : 10) + 'px'; for (const e of drawn.values()) e.remove(); drawn.clear(); head(); paint(true); picks();
  }
  function head() {
    const n = f => S.servers.reduce((a, s) => a + (f(s) ? 1 : 0), 0), list = [['all', T('All', 'همه'), S.servers.length], ['fav', T('Favourites', 'محبوب‌ها'), n(s => s.fav)], ['mine', T('Added by hand', 'دستی'), n(s => !s.sub)], ...S.subs.map(x => [x.id, x.name || new URL(x.url).host, n(s => s.sub === x.id)])];
    tabs.replaceChildren(...list.filter(t => t[0] === 'all' || t[2] || t[0] === keep.tab || S.subs.some(x => x.id === t[0])).map(([id, t, c]) => h('button', { role: 'tab', 'aria-selected': String(keep.tab === id), onclick: () => { keep.tab = id; sel.clear(); focus = -1; box.scrollTop = 0; compute(); } }, h('bdi', {}, t), h('small', { class: 'num' }, c))));
    const col = (k, t) => h('button', { 'aria-sort': keep.sort === k ? (keep.dir > 0 ? 'down' : 'up') : null, onclick: () => { if (keep.sort !== k) { keep.sort = k; keep.dir = 1; } else if (keep.dir > 0) keep.dir = -1; else keep.sort = ''; compute(); } }, t);
    cols.replaceChildren(h('span'), h('span'), col('name', T('Server', 'سرور')), col('addr', T('Address', 'آدرس')), col('ping', T('Delay', 'تأخیر')), col('speed', T('Speed', 'سرعت')), h('span'));
    el.classList.toggle('void', !S.servers.length); const empty = !match.length && !heads.length; none.hidden = !empty; none.style.display = empty ? '' : 'none'; box.style.display = cols.style.display = empty ? 'none' : '';
    if (empty) none.replaceChildren(...(S.servers.length ? [h('h2', {}, q ? T('Nothing matches “', 'چیزی برای «') + find.value + T('”', '» پیدا نشد') : T('This group is empty', 'این گروه خالی است')), h('p', {}, keep.tab === 'fav' ? S.phone ? T('Hold a server and choose “Add to favourites” to keep it here.', 'انگشت را روی یک سرور نگه دارید و «افزودن به محبوب‌ها» را بزنید تا اینجا بماند.') : T('Click the star beside a server to keep it here.', 'ستاره‌ی کنار هر سرور را بزنید تا اینجا بماند.') : T('Try another group or search.', 'گروه یا جست‌وجوی دیگری را امتحان کنید.'))] : [h('h2', {}, T('Add your first server', 'اولین سرور را اضافه کنید')), h('p', {}, S.phone ? T('Copy a share link or a subscription address and add it here, or read a QR code with the camera.', 'لینک سرور یا آدرس اشتراک را کپی کنید و اینجا اضافه کنید، یا کد QR را با دوربین بخوانید.') : T('Copy a share link or a subscription address and paste it here with Ctrl+V. You can also drop a file on this window or read a QR code from the screen.', 'لینک سرور یا آدرس اشتراک را کپی کنید و همین‌جا Ctrl+V بزنید. می‌توانید فایل را روی پنجره رها کنید یا کد QR را از صفحه بخوانید.')), h('div', { class: 'go' }, h('button', { class: 'btn main', onclick: () => importText() }, T('Paste from clipboard', 'چسباندن از کلیپ‌بورد')), h('button', { class: 'btn', onclick: () => addDialog() }, T('Other ways', 'راه‌های دیگر')))]));
    tester();
  }
  function tester() { const t = S.testing; test.className = 'btn' + (t ? ' busy' : ''); test.disabled = !match.length && !t; test.replaceChildren(icon(t ? 'subs' : 'timer'), t ? (t.kind === 'speed' ? T('Stop', 'توقف') : T('Stop', 'توقف') + ' ' + (t.total - t.left.size) + '/' + t.total) : T('Test', 'تست')); }

  function build(s) {
    const r = { star: h('button', { class: 'ico star', tabindex: -1 }), flag: h('div'), name: h('b', { dir: 'auto' }), kind: h('small'), addr: h('div', { class: 'ad' }), ping: h('div'), speed: h('div', { class: 'sp' }), id: s.id };
    const fire = h('button', { class: 'ico', tabindex: -1, title: T('Connect', 'اتصال'), 'aria-label': T('Connect', 'اتصال') }, icon('bolt')), dots = h('button', { class: 'ico', tabindex: -1, 'aria-label': T('More', 'بیشتر') }, icon('more')), me = () => S.servers.find(x => x.id === r.id);
    r.el = h('div', { class: 'row', role: 'option' }, r.star, r.flag, h('div', {}, r.name, r.kind), r.addr, r.ping, r.speed, h('div', { class: 'acts' }, fire, dots));
    r.star.onclick = () => star(me()); fire.onclick = () => connect(me()); dots.onclick = e => { e.stopPropagation(); if (!S.phone) pickOne(me()); context(dots, me()); };
    if (S.phone) { // a tap connects; holding opens the menu, where several can be chosen
      r.el.addEventListener('click', e => { if (e.target.closest('button')) return; if (!sel.size) return connect(me()); sel.has(r.id) ? sel.delete(r.id) : sel.add(r.id); paint(); picks(); }); hold(r.el, () => context(r.el, me())); return r;
    }
    r.el.addEventListener('click', e => { if (e.target.closest('button')) return; const i = view.findIndex(x => x.id === r.id); if (e.shiftKey && anchor >= 0) { sel = new Set(view.slice(Math.min(anchor, i), Math.max(anchor, i) + 1).map(x => x.id)); } else if (e.ctrlKey) { sel.has(r.id) ? sel.delete(r.id) : sel.add(r.id); anchor = i; } else { sel = new Set([r.id]); anchor = i; } focus = i; paint(true); picks(); });
    r.el.addEventListener('dblclick', e => { if (!e.target.closest('button')) connect(me()); });
    r.el.addEventListener('contextmenu', e => { if (!sel.has(r.id)) pickOne(me()); context({ clientX: e.clientX, clientY: e.clientY }, me()); }); return r;
  }
  function fill(r, s, i) {
    const cur = current() === s.id; r.el.style.top = pos[i] + 'px'; r.el.className = 'row' + (s.fav ? ' fav' : '') + (sel.has(s.id) ? ' pickd' : '') + (cur ? ' cur' : '') + (i === focus ? ' focus' : ''); r.el.setAttribute('aria-selected', String(sel.has(s.id)));
    const g = S.subs.find(x => x.id === s.sub); r.star.className = 'ico star' + (s.fav ? ' on' : ''); if (!r.star.firstChild) r.star.append(icon('star')); r.star.setAttribute('aria-label', s.fav ? T('Remove from favourites', 'حذف از محبوب‌ها') : T('Add to favourites', 'افزودن به محبوب‌ها')); r.star.setAttribute('aria-pressed', String(s.fav));
    r.flag.replaceChildren(flag(s)); r.name.textContent = nameOf(s); r.name.title = s.name; r.kind.textContent = kindOf(s); r.addr.textContent = s.addr + (s.port ? ':' + s.port : ''); r.addr.title = r.addr.textContent + (g ? '\n' + g.name : ''); r.ping.replaceChildren(pingEl(s)); r.speed.textContent = s.speed > 0 ? bytes(s.speed) + '/s' : s.speed < 0 ? T('failed', 'ناموفق') : '';
  }
  function paint() {
    const top = box.scrollTop - 4 * ROW, end = box.scrollTop + (box.clientHeight || 800) + 4 * ROW, want = new Set(); let a = 0, z = pos.length; while (a < z) { const m = (a + z) >> 1; pos[m] < top ? a = m + 1 : z = m; }
    heads.forEach((g, i) => { const on = g.y > top - HEAD && g.y < end; if (on && !drawn.has(i)) { const e = groupHead(g.x, g.l.length, g.l, g.close ? compute : null); e.style.top = g.y + 'px'; drawn.set(i, e); inner.append(e); } else if (!on && drawn.has(i)) { drawn.get(i).remove(); drawn.delete(i); } });
    for (let i = a; i < pos.length && pos[i] < end; i++) { const s = view[i]; want.add(s.id); let r = rows.get(s.id); if (!r) { r = build(s); rows.set(s.id, r); inner.append(r.el); } fill(r, s, i); }
    for (const [id, r] of rows) if (!want.has(id)) { r.el.remove(); rows.delete(id); }
  }
  function picks() {
    const l = picked(), few = S.phone ? 1 : 2; bar.style.display = l.length >= few ? '' : 'none'; if (l.length < few) return;
    const t = h('button', { class: 'btn', onclick: () => testMenu(t, picked()) }, icon('timer'), T('Test', 'تست')); bar.replaceChildren(h('span', {}, T(`${l.length} selected`, `${l.length} سرور انتخاب شده`)), t, h('button', { class: 'btn', onclick: () => copy(picked()) }, icon('copy'), T('Copy links', 'کپی لینک‌ها')), h('button', { class: 'btn danger', onclick: () => remove(picked()) }, icon('trash'), T('Delete', 'حذف')), h('button', { class: 'ico', 'aria-label': T('Clear selection', 'لغو انتخاب'), onclick: () => { sel.clear(); paint(); picks(); } }, icon('close')));
  }
  function pickOne(s) { sel = new Set([s.id]); focus = anchor = view.indexOf(s); paint(); picks(); }
  const connect = s => { if (!s) return; run(call('connect', { id: s.id })); if (S.phone) go('home'); };
  const star = x => { if (!x) return; x.fav = !x.fav; run(call('fav', { id: x.id, on: x.fav })); if (keep.tab === 'fav') compute(); else { paint(); head(); } };
  const start = (l, kind) => run(call('test', { ids: l.map(s => s.id), kind }));
  const testMenu = (at, l) => menu(at, [['timer', T('Real delay (through the server)', 'تأخیر واقعی (از داخل سرور)'), () => start(l, 'real')], ['link', T('TCP ping (address only)', 'پینگ TCP (فقط آدرس)'), () => start(l, 'tcp')], ['down', T('Download speed, one by one', 'سرعت دانلود، یکی‌یکی'), () => start(l, 'speed')]]);
  const copy = l => run(call('export', { ids: l.map(s => s.id) }), n => T(`Copied ${n} link${n === 1 ? '' : 's'}`, `${n} لینک کپی شد`));
  async function remove(l) { if (!l.length) return; if (await ask(T('Delete servers', 'حذف سرور'), l.length === 1 ? T('Delete “', 'سرور «') + nameOf(l[0]) + T('”?', '» حذف شود؟') : T(`Delete ${l.length} servers?`, `${l.length} سرور حذف شوند؟`), T('Delete', 'حذف'), true)) { sel.clear(); run(call('deleteServers', { ids: l.map(s => s.id) }), T('Deleted', 'حذف شد')); } }
  async function clean() { const l = match.filter(s => s.ping < 0 && s.id !== (S.state.state !== 'off' ? S.state.server : '')); if (!l.length) return toast(T('Every tested server in this list has replied', 'همه‌ی سرورهای تست‌شده‌ی این فهرست جواب داده‌اند')); remove(l); }
  function context(at, s) {
    const l = sel.size > 1 ? picked() : [s], one = l.length === 1, link = s.proto !== 'custom';
    menu(at, one ? [['bolt', T('Connect', 'اتصال'), () => connect(s)], S.phone && ['star', s.fav ? T('Remove from favourites', 'حذف از محبوب‌ها') : T('Add to favourites', 'افزودن به محبوب‌ها'), () => star(s)], S.phone && ['tick', T('Select', 'انتخاب'), () => { sel.add(s.id); paint(); picks(); }], null, ['timer', T('Real delay', 'تأخیر واقعی'), () => start(l, 'real')], ['down', T('Download speed', 'سرعت دانلود'), () => start(l, 'speed')], null, ['edit', T('Edit', 'ویرایش'), () => serverDialog(s.id)], ['copy', T('Duplicate', 'ساختن کپی'), () => run(call('duplicate', { id: s.id }), T('Duplicated', 'کپی ساخته شد'))], ['link', T('Copy link', 'کپی لینک'), () => copy(l)], link && ['qr', T('Show QR code', 'نمایش کد QR'), () => qrDialog({ id: s.id }, nameOf(s))], ['file', T('Show configuration', 'نمایش کانفیگ'), () => configDialog(s)], null, ['trash', T('Delete', 'حذف'), () => remove(l), 'danger']]
      : [['timer', T('Real delay', 'تأخیر واقعی'), () => start(l, 'real')], ['down', T('Download speed', 'سرعت دانلود'), () => start(l, 'speed')], ['copy', T('Copy links', 'کپی لینک‌ها'), () => copy(l)], null, ['trash', T('Delete', 'حذف'), () => remove(l), 'danger']], one ? nameOf(s) : T(`${l.length} selected`, `${l.length} سرور انتخاب شده`));
  }
  function move(i, e) { if (!view.length) return; i = Math.max(0, Math.min(view.length - 1, i)); if (e.shiftKey && anchor >= 0) sel = new Set(view.slice(Math.min(anchor, i), Math.max(anchor, i) + 1).map(s => s.id)); else { sel = new Set([view[i].id]); anchor = i; } focus = i; const y = pos[i] - 6; if (y < box.scrollTop) box.scrollTop = i ? y : 0; else if (y + ROW + 12 > box.scrollTop + box.clientHeight) box.scrollTop = y + ROW + 12 - box.clientHeight; paint(); picks(); }
  const size = new ResizeObserver(() => paint());
  return {
    el, back() { if (!sel.size) return false; sel.clear(); paint(); picks(); return true; }, enter() { compute(); size.observe(box); const i = view.findIndex(s => s.id === current()); if (i > 4) { box.scrollTop = pos[i] - 3 * ROW; paint(); } }, leave() { size.disconnect(); },
    on: { lists: compute, state: paint, tests: () => { paint(); tester(); }, testing: compute, updating: compute },
    key(e) {
      const b = e.target.closest?.('button'); if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); move(focus + (e.key === 'ArrowDown' ? 1 : -1), e); } else if (e.key === 'Home' || e.key === 'End') { e.preventDefault(); move(e.key === 'Home' ? 0 : view.length - 1, e); } else if (e.key === 'PageDown' || e.key === 'PageUp') { e.preventDefault(); move(focus + (e.key === 'PageDown' ? 1 : -1) * Math.floor(box.clientHeight / ROW), e); }
      else if (e.key === 'Enter' && !b && view[focus]) connect(view[focus]); else if (e.key === 'Delete') remove(picked()); else if (e.key === 'F2' && view[focus]) serverDialog(view[focus].id); else if (e.key === 'Escape' && sel.size) { sel.clear(); paint(); picks(); }
      else if (e.ctrlKey && e.code === 'KeyA') { e.preventDefault(); sel = new Set(view.map(s => s.id)); paint(); picks(); } else if (e.ctrlKey && e.code === 'KeyC' && sel.size) { e.preventDefault(); copy(picked()); }
    }
  };
}
