// Installs EXray with install.sh, drives its real window through the test port, checks the desktop proxy and TUN, updates over a running copy, then removes it.
// It changes this computer (installs to /opt/exray, switches the proxy, adds a network card): meant for CI, inside xvfb-run and dbus-run-session.
//   node tests/linux.mjs out/EXray-Linux-x.y.z-x64.tar.gz <screenshot folder>
// The servers it connects to are local; their "internet" is a local web server, so it also runs without a network. INTERNET=1 adds checks against real sites.
import { execFileSync, spawn, spawnSync } from 'child_process'; import http from 'http'; import net from 'net'; import fs from 'fs'; import os from 'os'; import path from 'path';
if (!process.env.CI) { console.error('This test installs EXray and changes the proxy setting. Set CI=1 to run it anyway.'); process.exit(2); }
const tar = path.resolve(process.argv[2]), shots = path.resolve(process.argv[3] || 'out/linux-shots'); fs.mkdirSync(shots, { recursive: true });
const root = path.dirname(path.dirname(new URL(import.meta.url).pathname)), PORT = 9333, dir = '/opt/exray', exe = dir + '/exray', core = dir + '/core/xray', tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'exray-test-'));
const data = path.join(process.env.XDG_DATA_HOME || path.join(os.homedir(), '.local', 'share'), 'EXray'), internet = process.env.INTERNET === '1';
const sleep = ms => new Promise(r => setTimeout(r, ms)); let good = 0, bad = 0; const ok = (n, v, x) => { v ? good++ : bad++; console.log((v ? 'ok    ' : 'FAIL  ') + n + (v ? '' : ' -> ' + JSON.stringify(x))); };
const sh = (c, ...a) => { const r = spawnSync(c, a, { encoding: 'utf8' }); return ((r.stdout || '') + (r.stderr || '')).trim(); };
const gs = (k, s = 'org.gnome.system.proxy') => sh('gsettings', 'get', s, k), gset = (k, v, s = 'org.gnome.system.proxy') => sh('gsettings', 'set', s, k, v);
const running = what => sh('pgrep', '-f', what).split('\n').filter(x => x).length, card = () => sh('ip', 'link', 'show', 'EXray').includes('EXray:'), rules = () => sh('ip', 'rule', 'list').split('\n').length;
const TARGET = 'http://1.2.3.4/generate_204', curl = (...a) => new Promise(r => { const c = spawn('curl', ['-s', '-o', '/dev/null', '-w', '%{http_code}', '-m', '25', ...a]); let o = ''; c.stdout.on('data', d => o += d); c.on('close', () => r(o.trim())); }); // not spawnSync: the fake internet lives in this process
const shot = f => sh('import', '-window', 'root', path.join(shots, f + '.png'));

// ---------- servers to connect to: they take 1.2.3.4 to the local web server ----------
const U = 'b831381d-6324-4d53-ad4f-8cda48b30811', local = (port, protocol, settings, streamSettings) => ({ listen: '127.0.0.1', port, protocol, settings, streamSettings });
fs.writeFileSync(path.join(tmp, 'server.json'), JSON.stringify({
  log: { loglevel: 'warning' }, outbounds: [{ protocol: 'freedom' }, { tag: 'web', protocol: 'http', settings: { servers: [{ address: '127.0.0.1', port: 31020 }] } }], routing: { rules: [{ type: 'field', ip: ['1.2.3.4'], outboundTag: 'web' }] },
  inbounds: [local(31001, 'vless', { clients: [{ id: U }], decryption: 'none' }, { network: 'ws', wsSettings: { path: '/ws' } }), local(31002, 'shadowsocks', { method: 'aes-256-gcm', password: 'pw', network: 'tcp,udp' }), local(31003, 'vmess', { clients: [{ id: U }] }, { network: 'grpc', grpcSettings: { serviceName: 'g' } })]
}));
let srv; const serve = () => { srv = spawn(core, ['run', '-c', path.join(tmp, 'server.json')], { stdio: 'ignore' }); }; // the installed core, because the tunnel lets exactly that file through
const F = c => encodeURIComponent(String.fromCodePoint(...[...c].map(x => 0x1F1A5 + x.charCodeAt(0)))) + '%20', b64 = s => Buffer.from(s).toString('base64');
const L = [
  `vless://${U}@127.0.0.1:31001?type=ws&path=%2Fws&security=none#${F('DE')}Frankfurt`, `ss://${b64('aes-256-gcm:pw')}@127.0.0.1:31002#${F('NL')}Amsterdam`,
  'vmess://' + b64(JSON.stringify({ v: '2', ps: decodeURIComponent(F('FI')) + 'هلسینکی', add: '127.0.0.1', port: '31003', id: U, aid: '0', net: 'grpc', path: 'g', type: 'gun', tls: '' })),
  `trojan://secret@us.example.com:443?sni=us.example.com#${F('US')}New%20York`, `hysteria2://secret@tr.example.com:8443?sni=tr.example.com#${F('TR')}${encodeURIComponent('استانبول')}`
];
http.createServer((q, r) => {
  if (q.url.startsWith('/bad')) { r.writeHead(403); return r.end(); }
  r.writeHead(200, { 'subscription-userinfo': `upload=3000000000; download=41000000000; total=100000000000; expire=${Math.floor(Date.now() / 1000) + 86400 * 17}`, 'profile-title': 'base64:' + b64('ERIS') }); r.end(b64(L.join('\n')));
}).listen(31010, '127.0.0.1');
// "the internet": a proxy that answers every request with 204 (Xray no longer redirects to local addresses)
let hits = 0; const web = http.createServer((q, r) => { hits++; r.writeHead(204); r.end(); }); web.listen(31020, '127.0.0.1');
web.on('connect', (q, sock) => { sock.write('HTTP/1.1 200 Connection established\r\n\r\n'); let b = ''; sock.on('data', d => { b += d; while (b.includes('\r\n\r\n')) { const slow = /^GET \/slow/.test(b); b = b.slice(b.indexOf('\r\n\r\n') + 4); hits++; setTimeout(() => sock.write('HTTP/1.1 204 No Content\r\nContent-Length: 0\r\n\r\n'), slow ? 1500 : 0); } }); sock.on('error', () => { }); });

// ---------- the window, through EXRAY_DEBUG_PORT ----------
let p;
async function attach() {
  let s; for (let i = 0; i < 160 && !s; i++) { s = await new Promise(r => { const c = net.connect(PORT, '127.0.0.1', () => r(c)); c.on('error', () => r(null)); }); if (!s) await sleep(250); } if (!s) throw new Error('The window did not open');
  let buf = ''; const queue = []; s.setEncoding('utf8'); s.on('data', d => { buf += d; let i; while ((i = buf.indexOf('\n')) >= 0) { const l = buf.slice(0, i); buf = buf.slice(i + 1); queue.shift()?.(JSON.parse(l)); } });
  const raw = js => new Promise(r => { queue.push(r); s.write(JSON.stringify(js) + '\n'); });
  p = {
    async ev(x) { const a = await raw(`(async()=>{const C=await import('/js/core.js');const {S,call,$,$$}=C;return (${x})})()`); if (a.e) throw new Error(x + '\n' + a.e); return a.r; },
    async until(x, ms = 20000) { const t0 = Date.now(); let v; while (Date.now() - t0 < ms) { try { v = await p.ev(x); } catch (e) { v = null; } if (v) return v; await sleep(100); } return v; },
    page: t => p.ev(`$('nav button[data-p=${t}]').click()`), bg: x => { p.ev(x).catch(() => { }); }, close: () => s.destroy()
  };
  for (let i = 0; i < 100 && !(await p.ev(`!!document.querySelector('nav button')`).catch(() => false)); i++) await sleep(200);
  await p.ev(`(window.__e||(window.__e=[],addEventListener('error',e=>__e.push(String(e.message))),addEventListener('unhandledrejection',e=>__e.push(String(e.reason&&e.reason.stack||e.reason)))),1)`);
}
const connect = async i => { await p.ev(`call('connect',{id:S.servers[${i}].id})`); return p.until(`S.state.state==='on'&&S.state.ping>0||S.state.error`, 30000); };
const start = (...a) => spawn(exe, a, { env: { ...process.env, EXRAY_DEBUG_PORT: String(PORT), XDG_CURRENT_DESKTOP: 'GNOME' }, stdio: ['ignore', fs.openSync(path.join(shots, 'app.log'), 'a'), fs.openSync(path.join(shots, 'app.log'), 'a')], detached: true }).unref();
const install = () => spawnSync('bash', [path.join(root, 'install.sh'), '--file', tar, '--no-launch', ...(process.env.INSTALL_ARGS || '').split(' ').filter(x => x)], { encoding: 'utf8', stdio: ['ignore', 'pipe', 'pipe'] });

async function main() {
  // ---------- install ----------
  fs.rmSync(data, { recursive: true, force: true }); // a fresh start
  let r = install(); ok('install.sh', r.status === 0, r.stdout + r.stderr); console.log(r.stdout.trim().split('\n').map(l => '      ' + l).join('\n'));
  ok('program files', ['exray', 'core/xray', 'core/sing-box', 'core/geoip.dat', 'web/index.html', 'web/css/linux.css', 'web/fonts/barlow-400.woff', 'img/tray-on.png', 'install.sh'].every(f => fs.existsSync(path.join(dir, f))));
  ok('version', sh(exe, '--version').startsWith('EXray ' + fs.readFileSync(path.join(root, 'VERSION'), 'utf8').trim()), sh(exe, '--version'));
  ok('command in the path', fs.realpathSync('/usr/local/bin/exray') === exe); ok('app menu entry with exray:// links', /MimeType=x-scheme-handler\/exray;/.test(fs.readFileSync('/usr/share/applications/exray.desktop', 'utf8'))); ok('icons', fs.existsSync('/usr/share/icons/hicolor/256x256/apps/exray.png'));
  const caps = sh('getcap', dir + '/core/sing-box'); ok('sing-box may create a network card', /cap_net_admin/.test(caps), caps); ok('nothing else has extra rights', !/cap_/.test(sh('getcap', exe, core)));
  ok('owned by root, not writable by others', fs.statSync(dir).uid === 0 && !(fs.statSync(exe).mode & 0o022));
  ok('(the desktop proxy setting is there)', /'none'|'manual'|'auto'/.test(gs('mode')), gs('mode')); gset('mode', 'none');

  serve(); const rules0 = rules(); start(); await attach(); ok('the first start shows the interface', !!(await p.until(`!!$('.home')`)));
  const wk = sh('sh', '-c', `grep -ho 'libwebkit2gtk-4\\.[01]' /proc/$(pgrep -o -f '^${exe}')/maps | head -1`); console.log('      ' + wk); if (process.env.WEBKIT) ok('WebKitGTK ' + process.env.WEBKIT, wk === 'libwebkit2gtk-' + process.env.WEBKIT, wk); await sleep(1500); shot('01-empty');
  await p.ev(`call('settings',{mode:'manual',lang:'en',checkUpdates:false,testUrl:'http://1.2.3.4/ok'})`); await p.until(`document.documentElement.lang==='en'&&!!$('nav button')`);
  ok('Linux texts', await p.ev(`S.linux&&document.documentElement.dataset.os==='linux'`)); await p.page('settings'); await sleep(300); const st = await p.ev(`$('main').innerText`); ok('settings do not talk about Windows', !/Windows|PowerShell/.test(st) && /Start with the desktop/.test(st), st.match(/.*(Windows|PowerShell).*/)?.[0]);
  ok('the Linux font is used', await p.ev(`getComputedStyle(document.body).fontFamily.includes('Barlow')&&document.fonts.check('14px Barlow')`));

  // ---------- subscriptions, tests ----------
  const sub = (url, name = '') => p.ev(`call('saveSub',{id:'',name:'${name}',url:'http://127.0.0.1:31010/${url}',ua:'',enabled:true})`);
  r = await sub('sub'); ok('subscription', r && r.ok === 1 && r.servers === L.length, r); ok('name and quota from the provider', await p.until(`S.subs[0].name==='ERIS'&&S.subs[0].total===1e11`, 3000));
  r = await sub('bad'); ok('a refused subscription explains itself', r.errors.length === 1 && /403/.test(r.errors[0]), r); await p.ev(`call('deleteSub',{id:S.subs[1].id})`);
  await p.ev(`call('test',{ids:S.servers.slice(0,3).map(s=>s.id),kind:'real'})`); ok('delay test', await p.until(`S.servers.slice(0,3).every(s=>s.ping>0)`, 9000), await p.ev(`S.servers.slice(0,3).map(s=>s.ping)`));
  await p.ev(`call('test',{ids:[S.servers[3].id],kind:'real'})`); ok('a server that is not there fails the test', await p.until(`S.servers[3].ping<0`, 15000), await p.ev(`S.servers[3].ping`));
  await p.ev(`call('copy',{text:'exray clipboard ✓'})`); ok('clipboard', await p.ev(`call('clip')`) === 'exray clipboard ✓');
  r = await p.ev(`call('qr',{id:S.servers[0].id})`); ok('QR code', r && r.rows.length > 20);

  // ---------- connecting ----------
  let s = await connect(0); ok('connects', s === true, await p.ev('S.state')); ok('traffic passes the local port', await curl('-x', 'socks5h://127.0.0.1:20808', TARGET) === '204'); ok('http too', await curl('-x', 'http://127.0.0.1:20808', TARGET) === '204');
  await p.ev('S.activity.length=0'); await curl('-x', 'http://127.0.0.1:20808', 'http://1.2.3.4/slow'); /* lives long enough to be looked up */ ok('the activity list names the program', await p.until(`S.activity.some(a=>a.app==='curl'&&/1\\.2\\.3\\.4/.test(a.to))`, 5000), await p.ev('S.activity.slice(-3)'));
  await connect(1); ok('switches on the same port', await p.ev(`S.state.port===20808&&S.state.server===S.servers[1].id`));
  sh('pkill', '-f', `${core} run -c ${data}/run/xray.json`); ok('recovers when the core is killed', !!(await p.until(`S.log.some(l=>/reconnecting/.test(l))&&S.state.state==='on'`)));
  for (let i = 0; i < 6; i++) p.bg(`call('connect',{id:S.servers[${i % 3}].id})`); ok('rapid switching settles on the last choice', await p.until(`S.state.server===S.servers[2].id&&S.state.state==='on'&&S.state.ping>0`), await p.ev('S.state'));
  ok('one Xray at a time', running(`${data}/run/xray.json`) === 1, running(`${data}/run/xray.json`));

  // ---------- desktop proxy ----------
  await p.ev(`call('disconnect')`); gset('mode', 'manual'); gset('host', 'other.proxy', 'org.gnome.system.proxy.http'); gset('port', '4444', 'org.gnome.system.proxy.http'); // another program's proxy
  await p.ev(`call('settings',{mode:'system'})`); s = await connect(0); ok('system proxy connects', s === true, await p.ev('S.state'));
  ok('the desktop proxy points at EXray', gs('mode') === "'manual'" && gs('host', 'org.gnome.system.proxy.http') === "'127.0.0.1'" && gs('port', 'org.gnome.system.proxy.http') === '20808' && gs('port', 'org.gnome.system.proxy.socks') === '20808', [gs('mode'), gs('host', 'org.gnome.system.proxy.http'), gs('port', 'org.gnome.system.proxy.socks')]);
  ok('local addresses skip it', /127\.0\.0\.0\/8/.test(gs('ignore-hosts')), gs('ignore-hosts'));
  await p.ev(`call('disconnect')`); ok('the earlier proxy is back', gs('host', 'org.gnome.system.proxy.http') === "'other.proxy'" && gs('port', 'org.gnome.system.proxy.http') === '4444' && gs('mode') === "'manual'", [gs('host', 'org.gnome.system.proxy.http'), gs('port', 'org.gnome.system.proxy.http')]);
  gset('mode', 'none'); gset('host', '', 'org.gnome.system.proxy.http'); gset('port', '0', 'org.gnome.system.proxy.http');

  // ---------- TUN ----------
  const bare = () => curl('--noproxy', '*', TARGET);
  await p.ev(`call('settings',{mode:'tun'})`); s = await connect(0); ok('TUN connects', s === true, await p.ev('S.state')); ok('network card exists', card()); ok('the proxy setting stays off', gs('mode') === "'none'", gs('mode'));
  await p.ev('S.activity.length=0'); hits = 0; const code = await bare(); ok('a program without proxy settings works', code === '204' && hits > 0, code); ok('through the tunnel', await p.until(`S.activity.some(a=>a.net==='tcp'&&/1\\.2\\.3\\.4/.test(a.to))`, 5000), await p.ev('S.activity.slice(-3)'));
  // IPv6 is off: refused, not accepted and then cut, or browsers that find IPv6 addresses themselves show "The connection was reset"
  const six = await new Promise(r => { const c = net.connect(443, '2606:4700::6810:7c60', () => { r('accepted'); c.destroy(); }); c.on('error', e => r(e.code)); setTimeout(() => { r('silence'); c.destroy(); }, 8000); }); ok('IPv6 is refused at once', six !== 'accepted' && six !== 'silence', six);
  if (internet) { ok('real sites through the tunnel', await curl('--noproxy', '*', 'https://www.gstatic.com/generate_204') === '204'); ok('names resolve inside', sh('getent', 'hosts', 'www.cloudflare.com').length > 0); }
  await connect(1); ok('switching servers keeps the card', card() && await bare() === '204'); await p.ev(`call('disconnect')`); for (let i = 0; i < 20 && card(); i++) await sleep(250); ok('network card gone', !card()); ok('its routing rules are gone too', rules() === rules0, sh('ip', 'rule', 'list')); ok('no sing-box left', running(`${dir}/core/sing-box`) === 0);
  if (internet) ok('direct internet works again', await curl('https://www.gstatic.com/generate_204') === '204');

  // ---------- pictures, languages, themes ----------
  await p.ev(`call('settings',{mode:'manual'})`); await connect(1); for (const x of ['home', 'servers', 'subs', 'routing', 'activity', 'settings']) { await p.page(x); await sleep(x === 'home' ? 1500 : 500); shot('02-' + x); }
  await p.ev(`call('settings',{lang:'fa',theme:'lightbox'})`); await p.until(`document.documentElement.dir==='rtl'&&!!$('nav button')`); await p.page('home'); await sleep(1500); shot('03-home-fa'); await p.page('settings'); await sleep(500); shot('03-settings-fa');
  ok('Persian settings do not talk about Windows', !/ویندوز/.test(await p.ev(`$('main').innerText`)));
  const link = 'exray://import/' + encodeURIComponent(L[3].replace('us.example.com:443', 'us2.example.com:443')); spawn(exe, [link], { stdio: 'ignore' }); ok('a link from a web page asks first', !!(await p.until(`!!$('dialog[open]')&&/us2\\.example\\.com/.test($('dialog[open]').innerText)`, 8000)));
  await p.ev(`$('dialog[open] footer .main').click()`); ok('and is added', await p.until(`S.servers.some(s=>s.addr==='us2.example.com')`, 4000));
  ok('no errors in the page', (await p.ev('window.__e')).length === 0, await p.ev('window.__e'));

  // ---------- update over a running copy, quit, uninstall ----------
  await p.ev(`call('settings',{mode:'system'})`); await connect(0); ok('(proxy on before the update)', gs('mode') === "'manual'");
  r = install(); ok('update while it runs', r.status === 0, r.stdout + r.stderr); ok('the old copy has closed and put the proxy back', running(exe) === 0 && gs('mode') === "'none'", [running(exe), gs('mode')]); p.close();
  start('--hidden'); await attach(); ok('servers survive the update', !!(await p.until(`S.servers.length>=${L.length + 1}`)), await p.ev('S.servers.length')); ok('settings survive too', await p.ev(`S.settings.lang==='fa'&&S.settings.theme==='lightbox'`));
  await p.ev(`call('settings',{autostart:true})`); const auto = path.join(os.homedir(), '.config/autostart/exray.desktop'); ok('start with the desktop', fs.existsSync(auto) && /Exec=\/opt\/exray\/exray --hidden/.test(fs.readFileSync(auto, 'utf8')));
  await p.ev(`call('settings',{autostart:false})`); ok('and not', !fs.existsSync(auto)); await p.ev(`call('settings',{mode:'tun'})`); await connect(0); ok('(tunnel on before quitting)', card());
  r = spawnSync(exe, ['--quit'], { encoding: 'utf8' }); ok('quit', r.status === 0, r.stdout + r.stderr); ok('quit stops everything', running(exe) === 0 && running(`${dir}/core/.* run -c ${data}`) === 0 && !card() && rules() === rules0, [running(exe), sh('pgrep', '-af', dir + '/core/'), card()]); p.close();
  srv.kill(); const log = path.join(data, 'errors.log'); ok('no error report', !fs.existsSync(log), fs.existsSync(log) && fs.readFileSync(log, 'utf8').slice(0, 3000));
  r = spawnSync('bash', [path.join(root, 'install.sh'), '--uninstall'], { encoding: 'utf8' }); ok('uninstall', r.status === 0, r.stdout + r.stderr);
  ok('everything removed', !fs.existsSync(dir) && !fs.existsSync('/usr/local/bin/exray') && !fs.existsSync('/usr/share/applications/exray.desktop'), [fs.existsSync(dir), fs.existsSync('/usr/local/bin/exray')]); ok('your data stays', fs.existsSync(path.join(data, 'servers.json')));
}
try { await main(); } catch (e) { ok('run', false, e.stack); shot('99-failure'); const f = path.join(data, 'errors.log'); if (fs.existsSync(f)) console.log(fs.readFileSync(f, 'utf8').slice(0, 4000)); }
try { srv?.kill(); spawnSync(exe, ['--quit']); } catch { }
console.log(`${good} passed, ${bad} failed`); process.exit(bad ? 1 : 0);
