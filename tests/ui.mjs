// Installs EXray, drives its real window over the DevTools protocol, checks the Windows proxy and TUN, then removes it.
// It changes this computer (installs, switches the proxy, adds a network card): meant for CI.
//   node tests/ui.mjs out/EXray-Setup-x.y.z.exe <screenshot folder>
import { execFileSync, spawn, spawnSync } from 'child_process'; import http from 'http'; import net from 'net'; import fs from 'fs'; import path from 'path';
if (!process.env.CI) { console.error('This test installs EXray and changes the Windows proxy. Set CI=1 to run it anyway.'); process.exit(2); }
const setup = path.resolve(process.argv[2]), shots = path.resolve(process.argv[3] || 'out/shots'); fs.mkdirSync(shots, { recursive: true });
const PORT = 9333, dir = path.join(process.env.LOCALAPPDATA, 'Programs', 'EXray'), exe = path.join(dir, 'EXray.exe'), data = path.join(process.env.APPDATA, 'EXray'), core = path.join(dir, 'core', 'xray.exe'), tmp = fs.mkdtempSync(path.join(process.env.TEMP, 'exray-test-'));
const sleep = ms => new Promise(r => setTimeout(r, ms)); let good = 0, bad = 0; const ok = (n, v, x) => { v ? good++ : bad++; console.log((v ? 'ok    ' : 'FAIL  ') + n + (v ? '' : ' -> ' + JSON.stringify(x))); };
const ps = c => execFileSync('powershell', ['-NoProfile', '-Command', c], { encoding: 'utf8' }).trim(); const reg = (k, v) => ps(`(Get-ItemProperty '${k}' -ErrorAction SilentlyContinue).'${v}'`);
const INET = 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Internet Settings', UN = 'HKCU:\\Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\EXray'; const running = n => ps(`@(Get-CimInstance Win32_Process | ? { $_.ExecutablePath -like '${dir}\\*${n}' }).Count`);
const curl = (...a) => spawnSync('curl.exe', ['-s', '-o', 'NUL', '-w', '%{http_code}', '-m', '25', ...a], { encoding: 'utf8' }).stdout;

// a real browser with a profile of its own; h3 counts the answers that came over QUIC
async function browser() {
  const exe = ['C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', 'C:/Program Files/Google/Chrome/Application/chrome.exe'].find(f => fs.existsSync(f)), dbg = 9555, c = spawn(exe, ['--headless=new', '--no-first-run', '--no-default-browser-check', '--user-data-dir=' + path.join(tmp, 'browser'), '--remote-debugging-port=' + dbg, 'about:blank'], { stdio: 'ignore' }); let t;
  for (let i = 0; i < 100 && !t; i++) { try { t = (await (await fetch(`http://127.0.0.1:${dbg}/json`)).json()).find(x => x.type === 'page'); } catch { } if (!t) await sleep(200); } if (!t) throw new Error('The browser did not start');
  const ws = new WebSocket(t.webSocketDebuggerUrl), w = new Map(), b = { h3: 0, from: {}, last: null }; let n = 0, shown; await new Promise(r => ws.onopen = r); const send = (method, params = {}) => new Promise(r => { const id = ++n; w.set(id, r); ws.send(JSON.stringify({ id, method, params })); });
  ws.onmessage = e => { const d = JSON.parse(e.data); if (d.id) { w.get(d.id)?.(d.result); w.delete(d.id); } else if (d.method === 'Network.responseReceived') { const r = d.params.response; if (r.protocol === 'h3' && !r.fromDiskCache && !r.fromPrefetchCache) { b.h3++; b.from[new URL(r.url).host + ' ' + r.remoteIPAddress + ':' + r.remotePort] = 1; } } else if (d.method === 'Page.domContentEventFired') shown?.(true); }; await send('Network.enable'); await send('Network.setCacheDisabled', { cacheDisabled: true }); await send('Page.enable');
  b.open = async url => { const t0 = Date.now(), l = new Promise(r => shown = r), r = await send('Page.navigate', { url }), done = r?.errorText || await Promise.race([l, sleep(30000)]); return b.last = { url, ms: Date.now() - t0, error: r?.errorText || (done ? '' : 'timeout') }; }; b.close = async () => { const gone = new Promise(r => c.on('exit', r)); send('Browser.close'); await Promise.race([gone, sleep(5000)]); c.kill(); await sleep(500); }; return b;
}

// Firefox that asks a DNS server of its own over HTTPS, so it also learns IPv6 addresses; returns [address, error, ms]
async function firefox(urls) {
  const exe = 'C:/Program Files/Mozilla Firefox/firefox.exe', port = 29017, dir = path.join(tmp, 'firefox'); if (!fs.existsSync(exe)) return null; fs.mkdirSync(dir, { recursive: true });
  fs.writeFileSync(path.join(dir, 'user.js'), Object.entries({ 'marionette.port': port, 'network.trr.mode': 2, 'network.trr.uri': 'https://1.1.1.1/dns-query', 'network.proxy.type': 0, 'browser.shell.checkDefaultBrowser': false, 'datareporting.policy.dataSubmissionEnabled': false, 'app.update.enabled': false }).map(([k, v]) => `user_pref(${JSON.stringify(k)}, ${JSON.stringify(v)});`).join('\n'));
  const f = spawn(exe, ['--headless', '--no-remote', '--marionette', '--profile', dir], { stdio: 'ignore' }); let c, buf = Buffer.alloc(0), n = 0; const w = new Map();
  for (let i = 0; i < 100 && !c; i++) { await sleep(300); c = await new Promise(r => { const s = net.connect(port, '127.0.0.1', () => r(s)); s.on('error', () => r(null)); }); } if (!c) throw new Error('Firefox did not start');
  c.on('data', d => { buf = Buffer.concat([buf, d]); for (; ;) { const i = buf.indexOf(58), l = +buf.subarray(0, Math.max(i, 0)); if (i < 0 || buf.length < i + 1 + l) return; const m = JSON.parse(buf.subarray(i + 1, i + 1 + l)); buf = buf.subarray(i + 1 + l); if (Array.isArray(m)) w.get(m[1])?.(m); } });
  const send = (m, a = {}) => new Promise(r => { const id = ++n, s = JSON.stringify([0, id, m, a]); w.set(id, r); c.write(Buffer.byteLength(s) + ':' + s); }), out = []; await sleep(300); await send('WebDriver:NewSession', { capabilities: { alwaysMatch: { timeouts: { pageLoad: 25000 } } } });
  for (const u of urls) { const t = Date.now(), r = await send('WebDriver:Navigate', { url: u }); out.push([u, r[2] ? r[2].message.slice(0, 90) : '', Date.now() - t]); } await Promise.race([send('Marionette:Quit', { flags: ['eForceQuit'] }), sleep(3000)]); f.kill(); return out;
}
/** What a program is told that connects to an address: accepted, or the error. */
const knock = (host, port = 443) => new Promise(r => { const s = net.connect(port, host, () => { r('accepted'); s.destroy(); }); s.on('error', e => r(e.code)); setTimeout(() => { r('silence'); s.destroy(); }, 8000); });

// ---------- servers to connect to ----------
const U = 'b831381d-6324-4d53-ad4f-8cda48b30811', local = (port, protocol, settings, streamSettings) => ({ listen: '127.0.0.1', port, protocol, settings, streamSettings });
fs.writeFileSync(path.join(tmp, 'server.json'), JSON.stringify({
  log: { loglevel: 'warning' }, outbounds: [{ protocol: 'freedom' }],
  inbounds: [local(31001, 'vless', { clients: [{ id: U }], decryption: 'none' }, { network: 'ws', wsSettings: { path: '/ws' } }), local(31002, 'shadowsocks', { method: 'aes-256-gcm', password: 'pw', network: 'tcp,udp' }), local(31003, 'vmess', { clients: [{ id: U }] }, { network: 'grpc', grpcSettings: { serviceName: 'g' } })]
}));
let srv; const serve = () => { srv = spawn(core, ['run', '-c', path.join(tmp, 'server.json')], { stdio: 'ignore' }); }; // the installed core, because TUN lets exactly that file through
const F = c => encodeURIComponent(String.fromCodePoint(...[...c].map(x => 0x1F1A5 + x.charCodeAt(0)))) + '%20', b64 = s => Buffer.from(s).toString('base64');
const L = [
  `vless://${U}@127.0.0.1:31001?type=ws&path=%2Fws&security=none#${F('DE')}Frankfurt`, `ss://${b64('aes-256-gcm:pw')}@127.0.0.1:31002#${F('NL')}Amsterdam`,
  'vmess://' + b64(JSON.stringify({ v: '2', ps: decodeURIComponent(F('FI')) + 'هلسینکی', add: '127.0.0.1', port: '31003', id: U, aid: '0', net: 'grpc', path: 'g', type: 'gun', tls: '' })),
  `vless://${U}@uk.example.com:443?type=raw&security=reality&pbk=SbVKOEMjK0sIlbwg4akyBg5mL5KZwwB-ed4eEE7YnRc&sid=6ba85179e30d4fc2&sni=www.microsoft.com&fp=chrome&flow=xtls-rprx-vision#${F('GB')}London`,
  `trojan://secret@us.example.com:443?sni=us.example.com#${F('US')}New%20York`, `hysteria2://secret@tr.example.com:8443?sni=tr.example.com#${F('TR')}${encodeURIComponent('استانبول')}`, `tuic://${U}:pw@sg.example.com:443?sni=sg.example.com#${F('SG')}Singapore`, `anytls://secret@jp.example.com:443?sni=jp.example.com#${F('JP')}Tokyo`
];
// what Marzban and others send to clients they know: complete configurations, here without TLS at an address Xray takes for a public one
const JSONS = ['Bare ws', 'Bare grpc'].map((remarks, i) => ({ remarks, inbounds: [{ tag: 'socks', port: 10808, protocol: 'socks' }], outbounds: [{ tag: 'proxy', protocol: i ? 'vmess' : 'vless', settings: { vnext: [{ address: '::ffff:127.0.0.1', port: i ? 31003 : 31001, users: [{ id: U, encryption: 'none' }] }] }, streamSettings: i ? { network: 'grpc', grpcSettings: { serviceName: 'g' } } : { network: 'ws', wsSettings: { path: '/ws' } } }], routing: { rules: [] } }));
const many = Array.from({ length: 3000 }, (_, i) => `trojan://p${i}@host${i}.example.com:443#Node ${i}`);
http.createServer((q, r) => {
  if (q.url.startsWith('/bad')) { r.writeHead(403); return r.end(); }
  if (q.url.startsWith('/json')) { r.writeHead(200, { 'subscription-userinfo': 'upload=0; download=1000; total=0; expire=0' }); return r.end(JSON.stringify(JSONS)); }
  r.writeHead(200, { 'subscription-userinfo': `upload=3000000000; download=41000000000; total=100000000000; expire=${Math.floor(Date.now() / 1000) + 86400 * 17}`, 'profile-title': 'base64:' + b64('ERIS') }); r.end(b64((q.url.startsWith('/many') ? many : L).join('\n')));
}).listen(31010, '127.0.0.1'); const alien = http.createServer((q, r) => r.end('function FindProxyForURL(){return "DIRECT"}')).listen(4444, '127.0.0.1'); // stands for the proxy of another program

// ---------- the window ----------
let p; const errors = [];
async function attach() {
  let t; for (let i = 0; i < 160 && !t; i++) { try { t = (await (await fetch(`http://127.0.0.1:${PORT}/json`)).json()).find(x => x.url.includes('app.exray')); } catch { } if (!t) await sleep(250); } if (!t) throw new Error('The window did not open');
  const ws = new WebSocket(t.webSocketDebuggerUrl), w = new Map(); let n = 0; await new Promise((r, j) => { ws.onopen = r; ws.onerror = j; });
  ws.onmessage = e => { const d = JSON.parse(e.data); if (d.id) { w.get(d.id)(d); w.delete(d.id); } else if (d.method === 'Runtime.exceptionThrown') errors.push(d.params.exceptionDetails.exception?.description || d.params.exceptionDetails.text); else if (d.method === 'Log.entryAdded' && d.params.entry.level === 'error') errors.push(d.params.entry.text); };
  const send = (method, params = {}) => new Promise((r, j) => { const id = ++n; w.set(id, d => d.error ? j(new Error(method + ': ' + d.error.message)) : r(d.result)); ws.send(JSON.stringify({ id, method, params })); }); for (const d of ['Runtime', 'Log', 'Page']) await send(d + '.enable');
  p = {
    async ev(x) { const r = await send('Runtime.evaluate', { expression: `(async()=>{const C=await import('/js/core.js');const {S,call,$,$$}=C;return (${x})})()`, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(x + '\n' + (r.exceptionDetails.exception?.description || r.exceptionDetails.text)); return r.result.value; },
    async until(x, ms = 20000) { const t0 = Date.now(); let v; while (Date.now() - t0 < ms) { v = await p.ev(x); if (v) return v; await sleep(80); } return v; },
    async shot(f) { const r = await send('Page.captureScreenshot', { format: 'png' }); fs.writeFileSync(path.join(shots, f + '.png'), Buffer.from(r.data, 'base64')); }, size: (width, height) => send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false }),
    async click(sel, mod = 0) { const b = await p.ev(`(()=>{const e=$(${JSON.stringify(sel)});if(!e)return null;e.scrollIntoView({block:'nearest'});const r=e.getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2]})()`); if (!b) throw new Error('no element ' + sel); for (const type of ['mouseMoved', 'mousePressed', 'mouseReleased']) await send('Input.dispatchMouseEvent', { type, x: b[0], y: b[1], button: type === 'mouseMoved' ? 'none' : 'left', clickCount: 1, modifiers: mod }); await sleep(60); },
    async drag(sel, dx) { const b = await p.ev(`(()=>{const r=$(${JSON.stringify(sel)}).getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/3]})()`), go = (type, x) => send('Input.dispatchMouseEvent', { type, x, y: b[1], button: 'left', buttons: type === 'mouseReleased' ? 0 : 1, clickCount: 1 }); await go('mousePressed', b[0]); for (let i = 1; i <= 8; i++) await go('mouseMoved', b[0] + dx * i / 8); await go('mouseReleased', b[0] + dx); await sleep(150); },
    async key(code, vk, mod = 0) { for (const type of ['rawKeyDown', 'keyUp']) await send('Input.dispatchKeyEvent', { type, key: code.startsWith('Key') ? code.slice(3).toLowerCase() : code, code, windowsVirtualKeyCode: vk, modifiers: mod }); await sleep(50); },
    type: t => send('Input.insertText', { text: t }), page: t => p.click(`nav button[data-p=${t}]`), bg: x => { p.ev(x).catch(() => { }); }, close: () => ws.close()
  };
}
const toast = () => p.until(`$$('.toast').map(t=>t.innerText).join(' | ')`, 4000), clear = () => p.ev(`$$('.toast').forEach(t=>t.remove())`), noDialog = () => p.until(`!$('dialog')`, 3000), escape = async () => { await p.key('Escape', 27); return noDialog(); };
const connect = async i => { await p.ev(`call('connect',{id:S.servers[${i}].id})`); await p.until(`S.state.state==='on'&&S.state.ping>0&&S.state.ip||S.state.error`, 30000); };
const start = (...a) => spawn(exe, a, { env: { ...process.env, EXRAY_DEBUG_PORT: String(PORT) }, stdio: 'ignore', detached: true }).unref();
const test204 = ['https://www.gstatic.com/generate_204'];

async function main() {
  // ---------- install ----------
  let r = spawnSync(setup, ['/S']); ok('silent install', r.status === 0, r.status); ok('program files', fs.existsSync(exe) && fs.existsSync(core) && fs.existsSync(path.join(dir, 'Uninstall.exe'))); ok('no temporary folders left', !fs.readdirSync(dir).some(x => x.startsWith('.')), fs.readdirSync(dir));
  ok('listed in Windows', reg(UN, 'DisplayName') === 'EXray'); const lnk = path.join(process.env.APPDATA, 'Microsoft\\Windows\\Start Menu\\Programs\\EXray.lnk'); ok('start menu shortcut', fs.existsSync(lnk) && ps(`(New-Object -ComObject WScript.Shell).CreateShortcut('${lnk}').TargetPath`).toLowerCase() === exe.toLowerCase()); ok('exray:// links', ps(`(Get-Item 'HKCU:\\Software\\Classes\\exray\\shell\\open\\command').GetValue('')`).includes(exe));
  serve(); start(); await attach(); await p.size(1200, 780); ok('the first start shows the interface', !!(await p.until(`!!$('.home')`))); await p.shot('01-empty');
  await p.ev(`call('settings',{mode:'manual',lang:'en',checkUpdates:false})`); await p.until(`document.documentElement.lang==='en'&&!!$('nav button')`);

  // ---------- subscriptions and the add dialog ----------
  const sub = (url, name = '') => p.ev(`call('saveSub',{id:'',name:'${name}',url:'http://127.0.0.1:31010/${url}',ua:'',enabled:true})`);
  r = await sub('sub'); ok('subscription', r && r.ok === 1 && r.servers === L.length, r); ok('name and quota from the provider', await p.until(`S.subs[0].name==='ERIS'&&S.subs[0].total===1e11`, 3000));
  r = await sub('bad'); ok('a refused subscription explains itself', r.errors.length === 1 && /403/.test(r.errors[0]), r); await p.page('subs'); await p.ev(`call('deleteSub',{id:S.subs[1].id})`);
  await sub('many', 'Big'); await p.page('servers'); ok('3000 servers draw a few rows', await p.until(`S.servers.length===${L.length + 3000}&&$$('.row').length>5&&$$('.row').length<40`, 5000)); await p.ev(`call('deleteSub',{id:S.subs[1].id})`); ok('deleting a subscription removes its servers', await p.until(`S.servers.length===${L.length}`, 3000));
  const add = async t => { await clear(); await p.click('.head .btn.main'); await p.until(`document.activeElement.tagName==='TEXTAREA'`); await p.type(t); await p.click('dialog footer .main'); };
  await add(`socks://${b64('u:p')}@127.0.0.1:1#Sock`); await noDialog(); ok('link typed into the add dialog', await p.until(`S.servers.some(s=>s.name==='Sock')`, 3000)); ok('toast says so', /Added 1 server/.test(await toast()), await toast());
  await add('hello'); ok('nonsense is explained', (await toast()).length > 5); ok('escape closes the dialog', await escape());

  // ---------- groups, quota, language ----------
  await sub('json', 'Panel'); await p.until(`S.servers.some(s=>s.name==='Bare ws')`, 3000); const heads = `$$('.grp').map(g=>g.innerText.replace(/\\s+/g,' ').trim())`; const g = await p.until(`${heads}.length===3&&${heads}`, 3000); ok('servers are grouped by subscription', g && /^ERIS 8 52\.2 GB left 1[67] days left$/.test(g[0]) && /^Panel 2 Unlimited data No expiry$/.test(g[1]) && /^Added by hand 1$/.test(g[2]), await p.ev(heads)); await clear(); await p.shot('03-groups');
  const below = `(()=>{const t=e=>parseInt(e.style.top),g=$$('.grp').find(e=>/Panel/.test(e.innerText));return $$('.row').filter(r=>/Bare/.test(r.innerText)).every(r=>t(r)>t(g)&&t(r)<t(g)+74+58*2)})()`; ok('each server is under its own subscription', await p.ev(below)); await p.click('.grp .gn'); ok('a group closes', await p.until(`$$('.row').length===3`, 2000), await p.ev(`$$('.row').length`)); await p.page('home'); ok('also on the home page', await p.until(`$$('.side .grp').length===3&&$$('.side .mini').length===3`, 2000)); await p.click('.side .gn'); ok('and opens again', await p.until(`$$('.side .mini').length===11`, 2000));
  await p.page('subs'); const t = await p.ev(`$('.sub').innerText.replace(/\\s+/g,' ')`); ok('subscription shows data and time', /Data left 52\.2 GB Time left 1[67] days.* left Used 41 GB \(44%\) Total 93\.1 GB Ends on/.test(t), t); await p.shot('02-subscriptions');
  await p.click('#bar .lang'); ok('language button: Persian', await p.until(`document.documentElement.dir==='rtl'&&$('#bar .lang').innerText==='English'&&$('h1').innerText==='اشتراک‌ها'`, 3000)); await p.click('#bar .lang'); ok('language button: English', await p.until(`document.documentElement.dir==='ltr'&&$('h1').innerText==='Subscriptions'`, 3000)); await p.page('servers');

  // ---------- one server of every kind through the form ----------
  const edit = async id => { p.bg(`(await import('/js/forms.js')).serverDialog(${id || ''})`); await p.until(`!!$('dialog #f-proto')`); };
  for (const proto of await p.ev(`Object.keys(C.PROTO)`)) {
    await edit(); await p.ev(`(()=>{const e=$('#f-proto');e.value='${proto}';e.dispatchEvent(new Event('change'));const set=(k,v)=>{const i=$('#f-'+k);if(i){i.value=v;i.dispatchEvent(new Event('input'))}};set('name','Hand ${proto}');set('addr','m.example.com');set('uuid','${U}');set('pass','pw');set('wgKey','6GYdCUFKMWZ4Cmoea1kyUn1rvDcgb0Jl0eTnLYmWp3w=');set('wgPub','6GYdCUFKMWZ4Cmoea1kyUn1rvDcgb0Jl0eTnLYmWp3w=');set('wgLocal','10.0.0.2/32');set('raw','{"outbounds":[{"protocol":"socks","settings":{"servers":[{"address":"a.com","port":1}]}}]}');return 1})()`);
    await clear(); await p.click('dialog footer .main'); const saved = await noDialog(), c = saved ? await p.ev(`call('config',{id:S.servers.find(s=>s.name==='Hand ${proto}').id}).then(x=>x.length,e=>e.message)`) : await toast(); ok('form: ' + proto, saved && typeof c === 'number', c); if (!saved) await escape();
  }
  await edit(`S.servers.find(s=>s.name==='Hand vless').id`); await p.ev(`(()=>{const c=(k,v)=>{const e=$('#f-'+k);e.value=v;e.dispatchEvent(new Event('change'))};c('net','xhttp');c('tls','reality');const e=$('#f-extra');e.value='{bad';e.dispatchEvent(new Event('input'));return 1})()`); ok('the form follows the choices', await p.ev(`!!$('#f-pbk')&&!$('#f-ech')`)); await clear(); await p.shot('03-edit'); await p.click('dialog footer .main'); ok('invalid JSON is refused', /JSON/.test(await toast())); await escape();

  // ---------- the table ----------
  await p.click('.row'); await p.key('ArrowDown', 40); await p.key('ArrowDown', 40, 8); ok('keyboard selection', await p.ev(`$$('.row.pickd').length`) === 2); await p.shot('04-servers'); await p.key('Escape', 27); await p.key('KeyF', 70, 2); await p.type('Hand '); ok('search', await p.until(`$$('.row').length===12`, 3000), await p.ev(`$$('.row').length`));
  await p.ev(`(()=>{const c=()=>[...$$('.cols button')].find(b=>b.innerText==='Server').click();c();c();return 1})()`); const first = await p.ev(`$$('.row').sort((a,b)=>parseInt(a.style.top)-parseInt(b.style.top))[0].innerText`); ok('sorting', first.includes('Hand wireguard'), first);
  await p.click('.row'); await p.key('KeyA', 65, 2); await p.key('Delete', 46); await p.until(`!!$('dialog')`); await p.click('dialog footer .danger'); ok('delete the selection', await p.until(`!S.servers.some(s=>s.name.startsWith('Hand'))`, 3000));
  p.bg(`(await import('/js/forms.js')).qrDialog({id:S.servers[0].id},'QR')`); ok('QR code', !!(await p.until(`!!$('.qr canvas')`))); await escape(); ok('a port that is not allowed is refused', /1024/.test(await p.ev(`call('settings',{port:80}).then(()=>'',e=>e.message)`)));
  await p.ev(`call('test',{ids:S.servers.slice(0,3).map(s=>s.id),kind:'real'})`); ok('delay test', await p.until(`S.servers.slice(0,3).every(s=>s.ping>0)`, 3000), await p.ev(`S.servers.slice(0,3).map(s=>s.ping)`));

  // ---------- complete configurations without TLS ----------
  await p.ev(`call('test',{ids:S.servers.filter(s=>s.name.startsWith('Bare')).map(s=>s.id),kind:'real'})`); ok('JSON without TLS answers', await p.until(`S.servers.filter(s=>s.name.startsWith('Bare')&&s.ping>0).length===2`, 9000), await p.ev(`S.servers.map(s=>[s.name,s.ping])`));
  await connect(`S.servers.findIndex(s=>s.name==='Bare ws')`); ok('JSON without TLS connects through sing-box', await p.ev(`S.state.state==='on'&&S.state.ping>0&&S.state.core==='sing-box'`), await p.ev('S.state')); ok('and carries traffic', curl('-x', 'socks5h://127.0.0.1:20808', ...test204) === '204'); await p.ev(`call('disconnect')`); await p.ev(`call('deleteSub',{id:S.subs.find(x=>x.name==='Panel').id})`); await p.until(`!S.servers.some(s=>s.name.startsWith('Bare'))`, 3000);

  // ---------- connecting ----------
  await connect(0); ok('connects', await p.ev(`S.state.state==='on'&&S.state.ping>0`), await p.ev('S.state')); ok('traffic passes the local port', curl('-x', 'socks5h://127.0.0.1:20808', ...test204) === '204'); await connect(1); ok('switches on the same port', await p.ev(`S.state.port===20808&&S.state.server===S.servers[1].id`));
  process.kill(+ps(`(Get-CimInstance Win32_Process | ? { $_.ExecutablePath -eq '${core}' -and $_.CommandLine -like '*xray.json*' }).ProcessId`)); ok('recovers when the core is killed', !!(await p.until(`S.log.some(l=>/reconnecting/.test(l))&&S.state.state==='on'`)));
  for (let i = 0; i < 6; i++) p.bg(`call('connect',{id:S.servers[${i % 3}].id})`); ok('rapid switching settles on the last choice', await p.until(`S.state.server===S.servers[2].id&&S.state.state==='on'&&!!S.state.ip`), await p.ev('S.state'));

  // ---------- Windows proxy ----------
  const other = `[void][Reflection.Assembly]::LoadFrom('${exe}'); $s = New-Object EXray.Sys.SystemProxy '${tmp}'; `; await p.ev(`call('disconnect')`); ps(other + '$s.Set(4444)'); ok('(another program has set a proxy)', /4444/.test(reg(INET, 'ProxyServer')), reg(INET, 'ProxyServer'));
  await p.ev(`call('settings',{mode:'system'})`); await connect(0); ok('Windows proxy on', reg(INET, 'ProxyEnable') === '1' && /20808/.test(reg(INET, 'ProxyServer')), reg(INET, 'ProxyServer')); await p.ev('S.activity.length=0'); ok('programs use it', ps(`(Invoke-WebRequest -UseBasicParsing ${test204}).StatusCode`) === '204'); ok('and show up in the activity list', await p.until(`S.activity.some(a=>/powershell/i.test(a.app))`, 4000), await p.ev(`S.activity`));
  await p.ev(`call('disconnect')`); ok('the earlier proxy is back', /4444/.test(reg(INET, 'ProxyServer')), reg(INET, 'ProxyServer')); 
  // full tunnel beside the PAC file of another program: off while the tunnel is up, back afterwards, and not put back once that program is gone
  const pac = () => reg(INET, 'AutoConfigURL') || ''; ps(other + `$s.Restore(); $n = New-Object EXray.Sys.SystemProxy+State; $n.flags = 5; $n.pac = 'http://127.0.0.1:4444/pac'; [EXray.Sys.SystemProxy]::Write($n)`); ok('(another program has set a PAC file)', /4444/.test(pac()), pac());
  await p.ev(`call('settings',{mode:'tun'})`); await connect(0); ok('the tunnel turns the PAC file off', !/4444/.test(pac()), pac()); await connect(1); ok('and keeps it off', !/4444/.test(pac()), pac()); await p.ev(`call('disconnect')`); ok('it is back afterwards', /4444/.test(pac()), pac());
  await connect(0); alien.close(); alien.closeAllConnections(); await sleep(300); await p.ev(`call('disconnect')`); ok('a dead proxy is not put back', !/4444/.test(pac()) && reg(INET, 'ProxyEnable') !== '1', pac());

  // ---------- TUN ----------
  const bare = () => curl('--noproxy', '*', ...test204), cards = () => ps(`@(Get-NetAdapter -Name EXray -ErrorAction SilentlyContinue).Count`);
  await p.ev(`call('settings',{mode:'tun'})`); await connect(0); const st = await p.ev('S.state'); ok('TUN connects', st.state === 'on' && st.ping > 0, st); ok('network card exists', cards() === '1'); await p.ev('S.activity.length=0'); const code = bare(); ok('a program without proxy settings works', code === '204', code); ok('through the tunnel', await p.until(`S.activity.some(a=>a.net==='tcp'&&a.out==='proxy')`, 4000), await p.ev(`S.activity`));
  ok('names resolve inside', ps(`@(Resolve-DnsName www.cloudflare.com -Type A -ErrorAction SilentlyContinue).Count -gt 0`) === 'True'); // no TLS in a complete configuration, the kind that runs through sing-box
  // IPv6 is off: it has to be refused, not accepted and then cut, or browsers that find IPv6 addresses themselves show "The connection was reset"
  const six = [await knock('2606:4700::6810:7c60'), await knock('2a00:1450:4001:82f::2004')]; ok('IPv6 is refused at once', six.every(x => x !== 'accepted' && x !== 'silence'), six); ok('while IPv4 passes', await knock('1.1.1.1') === 'accepted');
  const ff = await firefox(['https://www.google.com/', 'https://www.wikipedia.org/', 'https://www.cloudflare.com/', 'https://blog.cloudflare.com/']); ok('(Firefox is there)', !!ff); for (const [u, e, ms] of ff || []) { console.log('      ' + u + ' ' + ms + ' ms'); ok('Firefox with its own DNS opens ' + u, !e && ms < 15000, [e, ms]); }
  // Windows itself reports a refused UDP packet; Node hides that. Any QUIC server answers this packet of an unknown version.
  const udp = port => { const [r, ms] = ps(`$u = New-Object Net.Sockets.UdpClient; $u.Connect('1.1.1.1', ${port}); $u.Client.ReceiveTimeout = 5000; $q = New-Object byte[] 1200; $q[0] = 0xc0; $q[1] = 0x1a; $q[2] = 0x2a; $q[3] = 0x3a; $q[4] = 0x4a; $q[5] = 8; $q[14] = 8; $w = [Diagnostics.Stopwatch]::StartNew(); [void]$u.Send($q, 1200); $e = $null; try { [void]$u.Receive([ref]$e); 'answer' } catch { $_.Exception.InnerException.SocketErrorCode }; $w.ElapsedMilliseconds`).split(/\s+/); return [r, +ms]; };
  await p.ev(`call('import',{text:${JSON.stringify(JSON.stringify(JSONS[0]))}})`); const plain = await p.until(`S.servers.findIndex(s=>s.name==='Bare ws')+1`, 4000) - 1; ok('(a no-TLS JSON server is there)', plain >= 0); await connect(plain); const bs = await p.ev('S.state'); ok('TUN with a server without TLS', bs.state === 'on' && bs.core === 'sing-box' && bs.ping > 0 && bare() === '204', bs);
  const quic = async on => { const t = await p.ev('S.state.since'); await p.ev(`call('settings',{blockQuic:${!on}})`); await p.until(`S.state.state==='on'&&S.state.since!==${t}&&S.state.ping>0`); };
  // the Windows firewall keeps the refusal from programs, so they see silence: what counts is that a browser that knows a site speaks QUIC still opens it quickly
  const q1 = udp(443); ok('QUIC does not pass', q1[0] !== 'answer', q1); await quic(true); const q2 = udp(443); ok('and passes when allowed', q2[0] === 'answer', q2);
  let b = await browser(); for (let i = 0; i < 4 && !b.h3; i++) await b.open('https://www.google.com/?q=' + i); ok('(the browser uses QUIC when allowed)', b.h3 > 0, b.last);
  // a QUIC connection that was open when the tunnel came up has to die first; that happens once
  await quic(false); b.h3 = 0; b.from = {}; const was = await b.open('https://www.google.com/?q=x'); console.log('      over a dead QUIC connection ' + was.ms + ' ms'); ok('an open page recovers', !was.error && was.ms < 20000, was); ok('over TCP', b.h3 === 0, b.from); await b.close();
  // the everyday case: a browser that knows from earlier visits that these sites speak QUIC
  b = await browser(); for (const u of ['https://www.google.com/?q=a', 'https://www.google.com/?q=b', 'https://www.youtube.com/', 'https://www.cloudflare.com/']) { const r = await b.open(u); console.log('      ' + u + ' ' + r.ms + ' ms'); ok('a browser opens ' + u + ' without QUIC', !r.error && r.ms < 6000, r); } ok('all over TCP', b.h3 === 0, b.from); await b.close();
  await connect(1); ok('switching servers keeps the card', (await p.ev('S.state.state')) === 'on' && bare() === '204'); await p.ev(`call('disconnect')`); for (let i = 0; i < 20 && cards() !== '0'; i++) await sleep(250); ok('network card gone', cards() === '0'); ok('direct internet works again', bare() === '204');

  // ---------- the server list of the home page gets wider ----------
  await p.page('home'); await p.until(`!!$('.mini')`); const wide = () => p.ev(`$('.side').offsetWidth`), seen = s => p.ev(`[...$$('.mini:not(.all) ${s}')].some(e=>e.offsetWidth>0&&e.textContent)`), w0 = await wide(); ok('only names in a narrow list', !await seen('small'), w0);
  await p.drag('.sizer', -110); ok('the edge follows the mouse', await wide() === w0 + 110, [w0, await wide()]); ok('type of every server', await seen('small:not(.ad)') && !await seen('.ad')); ok('no name is cut', await p.ev(`[...$$('.mini:not(.all) b')].every(b=>b.scrollWidth<=b.offsetWidth+1)`));
  await p.drag('.sizer', -120); ok('and their addresses', await seen('.ad')); ok('the width is kept', await p.until(`S.settings.sideW===${w0 + 230}`, 4000), await p.ev('S.settings.sideW')); await p.shot('04-wide-list');
  await p.page('servers'); await p.page('home'); ok('also after another page', await wide() === w0 + 230, await wide()); await p.size(900, 620); await sleep(300); ok('a small window keeps room for the globe', await p.ev(`$('.stage').offsetWidth>=440&&document.documentElement.scrollWidth<=innerWidth`), await wide()); await p.size(1200, 780);
  await p.drag('.sizer', 2000); ok('it has a smallest width', await wide() === 250, await wide()); await p.ev(`$('.sizer').focus()`); await p.key('ArrowLeft', 37); ok('arrow keys', await wide() === 274, await wide());
  await p.ev(`call('settings',{lang:'fa'})`); await p.until(`document.documentElement.dir==='rtl'&&!!$('.sizer')`); const f0 = await wide(); await p.drag('.sizer', 150); ok('mirrored in Persian', await wide() === f0 + 150, [f0, await wide()]); await p.ev(`call('settings',{lang:'en'})`); await p.until(`document.documentElement.dir==='ltr'&&!!$('.sizer')`);
  await p.ev(`$('.sizer').dispatchEvent(new MouseEvent('dblclick',{bubbles:true}))`); ok('double-click resets', await wide() === w0 && !!await p.until(`S.settings.sideW===0`, 4000), await wide()); await p.drag('.sizer', -230);

  // ---------- pictures, languages, themes ----------
  await p.ev(`call('settings',{mode:'system'})`); await connect(1); await p.page('home'); const load = spawn('curl.exe', ['-s', '-o', 'NUL', '-x', 'http://127.0.0.1:20808', '--limit-rate', '9M', '-m', '60', 'https://speed.cloudflare.com/__down?bytes=90000000'], { stdio: 'ignore' }); await sleep(9000); await p.shot('05-home'); for (const x of ['routing', 'activity', 'settings']) { await p.page(x); await sleep(200); await p.shot('06-' + x); }
  await p.ev(`call('settings',{lang:'fa',theme:'lightbox'})`); await p.until(`document.documentElement.dir==='rtl'&&!!$('nav button')`); await p.page('home'); await sleep(2000); await p.shot('07-home-fa'); load.kill(); ok('no errors in the page', errors.length === 0, errors);

  // ---------- update over a running copy, quit, uninstall ----------
  r = spawnSync(setup, ['/S']); ok('update while it runs', r.status === 0, r.status); ok('the old copy has closed and put the proxy back', reg(INET, 'ProxyEnable') !== '1' && running('EXray.exe') === '0', [reg(INET, 'ProxyServer'), running('EXray.exe')]); p.close();
  serve(); start('--hidden'); await attach(); ok('servers survive the update', !!(await p.until(`S.servers.length>3`)), await p.ev('S.servers.length')); ok('settings survive too', await p.ev(`S.settings.lang==='fa'&&S.settings.theme==='lightbox'&&S.settings.sideW>500`)); start('exray://' + L[4].replace('us.example.com:443', 'us2.example.com:443')); ok('a link from a web page asks first', !!(await p.until(`!!$('dialog')`, 8000))); await connect(0);
  spawnSync(exe, ['--quit']); ok('quit stops everything', running('EXray.exe') === '0' && reg(INET, 'ProxyEnable') !== '1'); srv.kill(); await sleep(300); ok('no core left running', running('') === '0', running('')); const log = path.join(data, 'errors.log'); ok('no error report', !fs.existsSync(log), fs.existsSync(log) && fs.readFileSync(log, 'utf8').slice(0, 3000));
  r = spawnSync(path.join(dir, 'Uninstall.exe'), ['/S']); ok('silent uninstall', r.status === 0, r.status); for (let i = 0; i < 40 && fs.existsSync(dir); i++) await sleep(250); ok('folder removed', !fs.existsSync(dir), fs.existsSync(dir) && fs.readdirSync(dir)); ok('shortcut and registry entries removed', !fs.existsSync(lnk) && reg(UN, 'DisplayName') === '' && ps(`Test-Path HKCU:\\Software\\Classes\\exray`) === 'False'); ok('servers are kept', fs.existsSync(path.join(data, 'servers.json')));
}
try { await main(); } catch (e) { ok('run', false, e.stack); try { await p.shot('99-failure'); } catch { } const f = path.join(data, 'errors.log'); if (fs.existsSync(f)) console.log(fs.readFileSync(f, 'utf8').slice(0, 4000)); }
console.log(`${good} passed, ${bad} failed`); process.exit(bad ? 1 : 0);
