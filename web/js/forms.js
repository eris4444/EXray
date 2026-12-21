// Dialogs: adding, editing, sharing and updating.
import { S, T, h, icon, call, run, toast, dialog, nameOf, bytes, PROTO } from './core.js';

/** Imports text, or the clipboard when nothing is given, and says what happened. */
export async function importText(text) { return said(await run(text === undefined ? call('paste') : call('import', { text }))); }
function said(r) {
  if (!r) return false; const p = []; if (r.added) p.push(T(`Added ${r.added} server${r.added === 1 ? '' : 's'}`, `${r.added} سرور اضافه شد`)); if (r.subs) p.push(T('Updating the subscription', 'اشتراک در حال به‌روزرسانی است')); if (r.dup && !r.subs) p.push(T(`${r.dup} already here`, `${r.dup} مورد از قبل بود`)); if (r.failed) p.push(T(`${r.failed} not recognised`, `${r.failed} مورد شناخته نشد`));
  toast(p.join(T(', ', '، ')), r.added || r.subs || !r.failed ? '' : 'error'); return true;
}

export function addDialog() {
  return dialog(T('Add servers', 'افزودن سرور'), close => {
    const t = h('textarea', { class: 'code', rows: 6, spellcheck: 'false', 'aria-label': T('Links, subscription address or configuration', 'لینک، آدرس اشتراک یا کانفیگ'), placeholder: 'vless://…\nhttps://example.com/sub/…' }), go = async p => { if (said(await run(p))) close(true); };
    const way = (ic, title, text, f) => h('button', { class: 'mini', onclick: f }, icon(ic), h('span', {}, h('span', { style: 'display:block;font-weight:600' }, title), h('span', { class: 'dim', style: 'font-size:13px' }, text)));
    return [h('div', { class: 'body' }, h('p', { class: 'dim', style: 'margin-bottom:10px' }, T('Share links, subscription addresses, Xray, sing-box, Clash or WireGuard configurations. Several at once are fine.', 'لینک سرور، آدرس اشتراک، و کانفیگ Xray، sing-box، Clash یا WireGuard. چند مورد با هم هم می‌شود.')), t, h('div', { class: 'ways' },
      way('copy', T('Clipboard', 'کلیپ‌بورد'), T('Add what you have copied', 'افزودن چیزی که کپی کرده‌اید'), () => go(call('paste'))), S.phone ? [way('qr', T('QR code', 'کد QR'), T('Read it with the camera', 'خواندن با دوربین'), async () => { const x = await S.ext.scan(); if (x) go(call('import', { text: x })); }), way('image', T('Picture', 'عکس'), T('A picture of a QR code', 'عکسی که کد QR دارد'), async () => { const x = await S.ext.picture(); if (x) go(call('import', { text: x })); })] : way('qr', T('QR code on the screen', 'کد QR روی صفحه'), S.linux ? T('From the screen, or a picture of it', 'از روی صفحه یا عکسی از آن') : T('EXray hides and reads it', 'EXray کنار می‌رود و آن را می‌خواند'), () => go(call('scan'))), way('file', T('File', 'فایل'), 'JSON, YAML, conf, txt', () => go(call('importFile'))), way('edit', T('Enter by hand', 'ورود دستی'), T('Fill in the details of one server', 'پر کردن مشخصات یک سرور'), () => { close(); serverDialog(); }))),
    h('footer', {}, h('button', { class: 'btn', onclick: () => close() }, T('Cancel', 'انصراف')), h('button', { class: 'btn main', onclick: () => t.value.trim() ? go(call('import', { text: t.value })) : t.focus() }, T('Add', 'افزودن')))];
  });
}

// ---------- form fields bound to an object ----------
export function binder(d, redraw) {
  const id = k => 'f-' + k;
  const text = (label, k, o = {}) => h('label', { class: o.w || '' }, h('span', {}, label), h(o.rows ? 'textarea' : 'input', { class: o.rows ? 'code' : 'in', id: id(k), rows: o.rows, type: o.rows ? null : o.num ? 'number' : 'text', min: o.num ? 0 : null, dir: o.free ? 'auto' : 'ltr', spellcheck: 'false', autocomplete: 'off', placeholder: o.ph || null, value: o.num && !d[k] ? '' : d[k], oninput: e => { d[k] = o.num ? Math.max(0, parseInt(e.target.value, 10) || 0) : e.target.value; } }));
  const pick = (label, k, opts, o = {}) => { if (!opts.some(x => x[0] === d[k])) opts = [...opts, [d[k], d[k]]]; return h('label', { class: o.w || '' }, h('span', {}, label), h('select', { id: id(k), onchange: e => { d[k] = e.target.value; if (o.re) redraw(k); } }, opts.map(([v, t]) => h('option', { value: v, selected: v === d[k] }, t)))); };
  const tick = (label, k, o = {}) => { const b = h('button', { class: 'sw', type: 'button', role: 'switch', id: id(k), 'aria-checked': String(!!d[k]), 'aria-label': label, onclick: () => { d[k] = !d[k]; b.setAttribute('aria-checked', String(d[k])); if (o.re) redraw(k); } }); return h('div', { class: 'tick ' + (o.w || 'w6') }, b, h('span', {}, label)); };
  return { text, pick, tick };
}

const DEFAULT = { id: '', sub: '', name: '', proto: 'vless', addr: '', port: 443, uuid: '', user: '', pass: '', enc: '', flow: '', aid: 0, net: 'raw', htype: '', host: '', path: '', mode: '', extra: '', authority: '', seed: '', fm: '', tls: 'tls', sni: '', alpn: '', fp: '', pcs: '', vcn: '', ech: '', pbk: '', sid: '', spx: '', pqv: '', insecure: false, obfs: '', obfsPass: '', ports: '', congestion: '', udpRelay: '', up: 0, down: 0, wgKey: '', wgPub: '', wgPsk: '', wgLocal: '', wgReserved: '', mtu: 0, plugin: '', core: '', raw: '', fav: false };
const QUIC = ['hysteria2', 'hysteria', 'tuic'], STREAM = ['vless', 'vmess', 'trojan'];

export async function serverDialog(id) {
  const d = id ? await run(call('server', { id })) : { ...DEFAULT }; if (!d) return;
  return dialog(id ? T('Edit server', 'ویرایش سرور') : T('New server', 'سرور جدید'), close => {
    const form = h('div', { class: 'form' }), draw = k => {
      if (k === 'proto') { d.tls = [...QUIC, 'anytls', 'trojan', 'vless'].includes(d.proto) ? d.tls || 'tls' : ''; if (QUIC.includes(d.proto) || d.proto === 'anytls') d.tls = 'tls'; if (!STREAM.includes(d.proto)) { d.net = 'raw'; d.htype = d.path = d.host = ''; } d.enc = { ss: 'aes-256-gcm', vmess: 'auto' }[d.proto] || ''; if (d.proto === 'wireguard' && d.port === 443) d.port = 51820; }
      if (k === 'net') { d.htype = d.mode = ''; }
      form.replaceChildren(...fields().flat().filter(Boolean)); if (k) form.querySelector('#f-' + k)?.focus();
    };
    const { text, pick, tick } = binder(d, draw), secret = T('Password', 'رمز');
    function fields() {
      const p = d.proto, f = [text(T('Name', 'نام'), 'name', { free: true, w: p === 'custom' ? 'w4' : '' }), pick(T('Protocol', 'پروتکل'), 'proto', Object.entries(PROTO).map(([v, t]) => [v, v === 'custom' ? T('Full Xray JSON', 'JSON کامل Xray') : t]), { re: true, w: p === 'custom' ? 'w2' : '' })];
      if (p === 'custom') return [...f, text(T('Configuration', 'کانفیگ'), 'raw', { rows: 16, w: 'w6' }), h('p', { class: 'note' }, T('EXray keeps your outbounds and routing, and replaces only the local ports.', 'خروجی‌ها و مسیریابی شما حفظ می‌شود و فقط پورت‌های محلی جایگزین می‌شوند.'))];
      f.push(text(T('Address', 'آدرس'), 'addr', { w: 'w4', ph: 'example.com' }), text(T('Port', 'پورت'), 'port', { num: true, w: 'w2' }));
      if (p === 'vless') f.push(text('UUID', 'uuid'), pick('Flow', 'flow', [['', T('None', 'هیچ')], ['xtls-rprx-vision', 'xtls-rprx-vision'], ['xtls-rprx-vision-udp443', 'xtls-rprx-vision-udp443']]), text(T('Encryption', 'رمزنگاری'), 'enc', { ph: 'none', w: 'w6' }));
      if (p === 'vmess') f.push(text('UUID', 'uuid'), pick(T('Cipher', 'رمزنگاری'), 'enc', ['auto', 'aes-128-gcm', 'chacha20-poly1305', 'none', 'zero'].map(x => [x, x])));
      if (p === 'trojan' || p === 'anytls') f.push(text(secret, 'pass', { w: 'w6' }));
      if (p === 'ss') f.push(pick(T('Cipher', 'رمزنگاری'), 'enc', ['aes-256-gcm', 'aes-128-gcm', 'chacha20-ietf-poly1305', 'xchacha20-ietf-poly1305', '2022-blake3-aes-128-gcm', '2022-blake3-aes-256-gcm', '2022-blake3-chacha20-poly1305', 'none'].map(x => [x, x])), text(secret, 'pass'), text(T('Plugin', 'افزونه'), 'plugin', { w: 'w6', ph: 'obfs-local;obfs=http;obfs-host=example.com' }));
      if (p === 'socks' || p === 'http') f.push(text(T('User name', 'نام کاربری'), 'user'), text(secret, 'pass'), p === 'http' && pick(T('Security', 'امنیت'), 'tls', [['', T('None', 'هیچ')], ['tls', 'TLS']], { re: true }));
      if (p === 'wireguard') f.push(text(T('Private key', 'کلید خصوصی'), 'wgKey', { w: 'w6' }), text(T('Public key of the server', 'کلید عمومی سرور'), 'wgPub', { w: 'w6' }), text(T('Pre-shared key', 'کلید مشترک'), 'wgPsk', { w: 'w6' }), text(T('Local addresses', 'آدرس‌های محلی'), 'wgLocal', { w: 'w6', ph: '10.0.0.2/32, fd00::2/128' }), text('Reserved', 'wgReserved', { ph: '0,0,0' }), text('MTU', 'mtu', { num: true, ph: '1420' }));
      if (p === 'hysteria2') f.push(text(secret, 'pass'), text(T('Extra ports', 'پورت‌های پرشی'), 'ports', { ph: '20000-30000' }), pick(T('Obfuscation', 'مبهم‌سازی'), 'obfs', [['', T('None', 'هیچ')], ['salamander', 'salamander']], { re: true }), d.obfs && text(T('Obfuscation password', 'رمز مبهم‌سازی'), 'obfsPass'));
      if (p === 'hysteria') f.push(text(secret, 'pass'), text(T('Obfuscation password', 'رمز مبهم‌سازی'), 'obfsPass'));
      if (p === 'hysteria' || p === 'hysteria2') f.push(text(T('Upload, Mbps', 'آپلود، مگابیت'), 'up', { num: true, ph: T('automatic', 'خودکار') }), text(T('Download, Mbps', 'دانلود، مگابیت'), 'down', { num: true, ph: T('automatic', 'خودکار') }));
      if (p === 'tuic') f.push(text('UUID', 'uuid'), text(secret, 'pass'), pick(T('Congestion control', 'کنترل ازدحام'), 'congestion', [['', 'bbr'], ['cubic', 'cubic'], ['new_reno', 'new_reno']]), pick(T('UDP relay', 'رله‌ی UDP'), 'udpRelay', [['', 'native'], ['quic', 'quic']]));
      if (STREAM.includes(p)) {
        f.push(h('h3', {}, T('Transport', 'انتقال')), pick(T('Network', 'شبکه'), 'net', [['raw', 'TCP'], ['ws', 'WebSocket'], ['grpc', 'gRPC'], ['xhttp', 'XHTTP'], ['httpupgrade', 'HTTPUpgrade'], ['kcp', 'mKCP']], { re: true }));
        if (d.net === 'raw') f.push(pick(T('Header', 'سرآیند'), 'htype', [['', T('None', 'هیچ')], ['http', 'HTTP']], { re: true }), d.htype === 'http' && [text(T('Host', 'هاست'), 'host'), text(T('Path', 'مسیر'), 'path', { ph: '/' })]);
        if (d.net === 'ws' || d.net === 'httpupgrade' || d.net === 'xhttp') f.push(d.net === 'xhttp' ? pick(T('Mode', 'حالت'), 'mode', [['', 'auto'], ['packet-up', 'packet-up'], ['stream-up', 'stream-up'], ['stream-one', 'stream-one']]) : h('span'), text(T('Host', 'هاست'), 'host'), text(T('Path', 'مسیر'), 'path', { ph: '/' }));
        if (d.net === 'xhttp') f.push(text('Extra (JSON)', 'extra', { w: 'w6', rows: 3 }));
        if (d.net === 'grpc') f.push(pick(T('Mode', 'حالت'), 'mode', [['', 'gun'], ['multi', 'multi']]), text('Service name', 'path'), text('Authority', 'authority'));
        if (d.net === 'kcp') f.push(pick(T('Header', 'سرآیند'), 'htype', [['', T('None', 'هیچ')], ...['srtp', 'utp', 'wechat-video', 'dtls', 'wireguard', 'dns'].map(x => [x, x])]), text('Seed', 'seed'));
        f.push(h('h3', {}, T('Security', 'امنیت')), pick(T('Layer', 'لایه'), 'tls', [['', T('None', 'هیچ')], ['tls', 'TLS'], ...(p === 'vmess' ? [] : [['reality', 'REALITY']])], { re: true }));
      } else if (d.tls === 'tls' && p !== 'http') f.push(h('h3', {}, 'TLS'));
      if (d.tls && p !== 'wireguard') {
        f.push(text('SNI', 'sni')); if (!QUIC.includes(p)) f.push(pick(T('Browser fingerprint', 'اثر انگشت مرورگر'), 'fp', [['', T('From settings', 'از تنظیمات')], ...['chrome', 'firefox', 'safari', 'ios', 'android', 'edge', '360', 'qq', 'random', 'randomized'].map(x => [x, x])]));
        if (d.tls === 'reality') f.push(text(T('Public key', 'کلید عمومی'), 'pbk', { w: 'w6' }), text('Short ID', 'sid'), text('SpiderX', 'spx'), text('ML-DSA-65', 'pqv', { w: 'w6' }));
        else f.push(text('ALPN', 'alpn', { ph: 'h2,http/1.1' }), text(T('Certificate SHA-256', 'SHA-256 گواهی'), 'pcs', { w: 'w6' }), STREAM.includes(p) && text('ECH', 'ech', { w: 'w6' }), tick(T('Accept a certificate that does not match (less safe)', 'پذیرش گواهی نامعتبر (امنیت کمتر)'), 'insecure'));
      }
      if (STREAM.includes(p) || p === 'ss') f.push(h('h3', {}, T('Advanced', 'پیشرفته')), pick(T('Core', 'هسته'), 'core', [['', T('Automatic', 'خودکار')], ['xray', 'Xray'], ['singbox', 'sing-box']]), STREAM.includes(p) && text('FinalMask (JSON)', 'fm', { w: 'w6', rows: 2 }));
      return f;
    }
    draw(); const save = async () => { const r = await run(call('saveServer', { server: d }), T('Saved', 'ذخیره شد')); if (r) close(r); };
    form.addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.matches('input')) save(); });
    return [h('div', { class: 'body' }, form), h('footer', {}, h('button', { class: 'btn', onclick: () => close() }, T('Cancel', 'انصراف')), h('button', { class: 'btn main', onclick: save }, T('Save', 'ذخیره')))];
  });
}

// ---------- sharing ----------
export async function qrDialog(q, title) {
  const r = await run(call('qr', q)); if (!r) return; const n = r.rows.length, k = Math.max(4, Math.floor(900 / (n + 8))), c = h('canvas', { role: 'img', 'aria-label': T('QR code', 'کد QR') }); c.width = c.height = (n + 8) * k; const g = c.getContext('2d'); g.fillStyle = '#fff'; g.fillRect(0, 0, c.width, c.height); g.fillStyle = '#000'; r.rows.forEach((row, y) => [...row].forEach((v, x) => { if (v === '1') g.fillRect((x + 4) * k, (y + 4) * k, k, k); }));
  return dialog(title || T('QR code', 'کد QR'), () => h('div', { class: 'qr' }, c, h('input', { class: 'in', readonly: true, value: r.text, 'aria-label': T('Link', 'لینک') }), h('button', { class: 'btn main', onclick: () => run(call('copy', { text: r.text }), T('Copied', 'کپی شد')) }, icon('copy'), T('Copy link', 'کپی لینک'))), 'small');
}
export async function configDialog(s) {
  const t = await run(call('config', { id: s.id })); if (t) dialog(T('Configuration: ', 'کانفیگ ') + nameOf(s), () => [h('div', { class: 'body' }, h('pre', { class: 'sel', tabindex: 0 }, t)), h('footer', {}, h('button', { class: 'btn main', onclick: () => run(call('copy', { text: t }), T('Copied', 'کپی شد')) }, icon('copy'), T('Copy', 'کپی')))]);
}

// ---------- subscriptions and rules ----------
export function subDialog(sub) {
  const d = sub ? { id: sub.id, name: sub.name, url: sub.url, ua: sub.ua, enabled: sub.enabled } : { id: '', name: '', url: '', ua: '', enabled: true };
  return dialog(sub ? T('Edit subscription', 'ویرایش اشتراک') : T('Add subscription', 'افزودن اشتراک'), close => {
    const { text, pick, tick } = binder(d, () => { }), b = h('button', { class: 'btn main', onclick: save }, sub ? T('Save', 'ذخیره') : T('Add', 'افزودن'));
    async function save() { b.disabled = true; const ok = await call('saveSub', d).then(() => true, e => { toast(e.message, 'error'); return false; }); b.disabled = false; if (ok) close(true); }
    const form = h('div', { class: 'form' }, text(T('Address', 'آدرس'), 'url', { w: 'w6', ph: 'https://example.com/sub/…' }), text(T('Name', 'نام'), 'name', { free: true, ph: T('From the provider', 'از طرف سرویس‌دهنده') }), pick('User-Agent', 'ua', [['', T('EXray (automatic)', 'EXray (خودکار)')], ['v2rayN/7.12.5', 'v2rayN'], ['clash.meta', 'Clash Meta'], ['sing-box 1.12.0', 'sing-box'], ['Happ/1.10.0', 'Happ']]), tick(T('Update automatically', 'به‌روزرسانی خودکار'), 'enabled'));
    form.addEventListener('keydown', e => { if (e.key === 'Enter' && e.target.matches('input')) save(); }); return [h('div', { class: 'body' }, form), h('footer', {}, h('button', { class: 'btn', onclick: () => close() }, T('Cancel', 'انصراف')), b)];
  });
}
export function ruleDialog(rule) {
  const d = rule ? { ...rule } : { id: '', name: '', outbound: 'direct', domains: '', ips: '', ports: '', process: '', network: '', enabled: true };
  return dialog(rule ? T('Edit rule', 'ویرایش قانون') : T('New rule', 'قانون جدید'), close => {
    const { text, pick } = binder(d, () => { }), form = h('div', { class: 'form' }, text(T('Name', 'نام'), 'name', { free: true }), pick(T('Send it', 'مسیر'), 'outbound', [['proxy', T('through the server', 'از داخل سرور')], ['direct', T('directly', 'مستقیم')], ['block', T('nowhere (block)', 'هیچ‌جا (مسدود)')]]),
      text(T('Sites, one per line', 'سایت‌ها، هر خط یکی'), 'domains', { rows: 4, w: 'w6', ph: 'example.com\ngeosite:category-ir' }), text(T('Addresses', 'آی‌پی‌ها'), 'ips', { rows: 3, w: 'w6', ph: '10.0.0.0/8\ngeoip:ir' }), S.phone ? '' : text(T('Programs', 'برنامه‌ها'), 'process', { ph: 'steam.exe, dota2.exe' }), text(T('Ports', 'پورت‌ها'), 'ports', { ph: '80, 443, 27000-27100', w: 'w2' }), pick(T('Network', 'شبکه'), 'network', [['', T('Both', 'هر دو')], ['tcp', 'TCP'], ['udp', 'UDP']], { w: 'w1' }), h('p', { class: 'note' }, S.phone ? T('Sites and addresses match separately. Ports and network narrow them down.', 'سایت‌ها و آی‌پی‌ها جدا بررسی می‌شوند؛ پورت و شبکه آن‌ها را محدودتر می‌کنند.') : T('Sites and addresses match separately. Programs, ports and network narrow them down.', 'سایت‌ها و آی‌پی‌ها جدا بررسی می‌شوند؛ برنامه، پورت و شبکه آن‌ها را محدودتر می‌کنند.')));
    const save = () => { if (!(d.domains + d.ips + d.process + d.ports + d.network).trim()) { toast(T('Enter at least one site, address, program or port', 'دست‌کم یک سایت، آی‌پی، برنامه یا پورت وارد کنید'), 'error'); return; } close(d); };
    return [h('div', { class: 'body' }, form), h('footer', {}, h('button', { class: 'btn', onclick: () => close() }, T('Cancel', 'انصراف')), h('button', { class: 'btn main', onclick: save }, T('Save', 'ذخیره')))];
  });
}

export function updateDialog() {
  const u = S.update; return dialog(T('EXray ', 'EXray ') + u.version, close => {
    const bar = h('div', { class: 'prog', hidden: true }), b = h('button', { class: 'btn main', onclick: async () => { b.disabled = true; bar.hidden = false; try { await call('installUpdate'); } catch (e) { toast(e.message, 'error'); b.disabled = false; bar.hidden = true; } } }, T('Download and install', 'دانلود و نصب')), f = e => { if (e.detail.what === 'app') bar.style.setProperty('--v', e.detail.p + '%'); }; document.addEventListener('progress', f); setTimeout(() => b.closest('dialog')?.addEventListener('close', () => document.removeEventListener('progress', f)));
    return [h('div', { class: 'body' }, h('pre', { class: 'sel', dir: 'auto', style: 'font-family:inherit;font-size:14px;direction:inherit;text-align:start' }, u.notes || '')), h('footer', { style: 'align-items:center' }, bar, h('span', { class: 'dim', style: 'margin-inline-end:auto' }, u.size ? bytes(u.size) : ''), b)];
  });
}
