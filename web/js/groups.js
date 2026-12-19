// Servers grouped by the subscription they came from, and what is left of each subscription.
import { S, T, h, icon, call, run, quota } from './core.js';

const closed = new Set((() => { try { return JSON.parse(localStorage.getItem('closedGroups')) || []; } catch { return []; } })());
export const isOpen = id => !closed.has(id);
export function flip(id) { closed.has(id) ? closed.delete(id) : closed.add(id); localStorage.setItem('closedGroups', JSON.stringify([...closed])); }

export const subName = x => { if (x.name) return x.name; try { return new URL(x.url).host; } catch { return x.url; } };
/** [subscription or null for servers added by hand, its servers], in the order of the subscriptions. */
export function groupsOf(list) {
  const m = new Map(S.subs.map(x => [x.id, [x, []]])), hand = [null, []];
  for (const s of list) (m.get(s.sub) || hand)[1].push(s); return hand[1].length ? [...m.values(), hand] : [...m.values()];
}

const n = (v, one, many, fa) => T(`${v} ${v === 1 ? one : many}`, `${v} ${fa}`);
/** Time until a subscription ends, exact to the hour when `full`. */
export function timeLeft(t, full) {
  const s = t - Date.now() / 1000, d = Math.floor(s / 86400), hh = Math.floor(s / 3600) % 24; if (s <= 0) return T('Expired', 'تمام شده');
  if (s < 3600) return n(Math.max(1, Math.floor(s / 60)), 'minute', 'minutes', 'دقیقه') + T(' left', ' مانده');
  return (d < 2 ? n(Math.floor(s / 3600), 'hour', 'hours', 'ساعت') : n(d, 'day', 'days', 'روز') + (full && hh ? T(' ', ' و ') + n(hh, 'hour', 'hours', 'ساعت') : '')) + T(' left', ' مانده');
}
export const dataLeft = x => x.total ? (x.used >= x.total ? T('Data used up', 'حجم تمام شده') : T(`${quota(x.total - x.used)} left`, `${quota(x.total - x.used)} مانده`)) : T('Unlimited data', 'حجم نامحدود');
export const knows = x => x.info || x.total > 0 || x.expire > 0 || x.used > 0;
export const part = x => x.total ? Math.min(100, x.used / x.total * 100) : 0;
export const low = x => part(x) > 90 || (x.expire > 0 && x.expire - Date.now() / 1000 < 3 * 86400);

/** Header above the servers of one subscription. `toggle` is left out where the group cannot be closed. */
export function groupHead(x, count, list, toggle) {
  const id = x ? x.id : '', name = x ? subName(x) : T('Added by hand', 'دستی'), busy = x && S.updating.has(x.id), testing = !!S.testing && list.some(s => S.testing.left.has(s.id)), open = !toggle || isOpen(id);
  const test = h('button', { class: 'ico' + (testing ? ' spin' : ''), tabindex: -1, disabled: !list.length, title: testing ? T('Stop', 'توقف') : T('Test these servers', 'تست این سرورها'), 'aria-label': T('Test these servers', 'تست این سرورها'), onclick: () => S.testing ? call('stopTest') : run(call('test', { ids: list.map(s => s.id), kind: 'real' })) }, icon(testing ? 'subs' : 'timer'));
  const up = x && h('button', { class: 'ico' + (busy ? ' spin' : ''), tabindex: -1, disabled: busy, title: T('Update', 'به‌روزرسانی'), 'aria-label': T('Update', 'به‌روزرسانی') + ' ' + name, onclick: () => run(call('updateSubs', { ids: [x.id] })) }, icon('subs'));
  const label = [toggle && icon('chev'), h('b', {}, h('bdi', {}, name)), h('small', { class: 'num' }, count)];
  return h('div', { class: 'grp' + (open ? ' open' : ''), 'data-sub': id || 'mine' },
    h('div', { class: 'gt' }, toggle ? h('button', { class: 'gn', 'aria-expanded': String(open), title: name, onclick: () => { flip(id); toggle(); } }, label) : h('div', { class: 'gn' }, label), test, up),
    x && knows(x) ? h('div', { class: 'gq' + (low(x) ? ' hot' : '') }, h('span', {}, dataLeft(x)), x.total ? h('i', { style: `--v:${100 - part(x)}%` }) : h('i', { class: 'free' }), h('span', {}, x.expire ? timeLeft(x.expire) : T('No expiry', 'بدون انقضا'))) : null);
}
