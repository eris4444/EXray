// Installs the Android app on the running emulator, drives its real page over the DevTools protocol and checks the VPN with programs outside the app.
//   node tests/phone.mjs <x64 apk> <linux xray> <screenshot folder>
import { execFileSync, spawn, spawnSync } from 'child_process'; import fs from 'fs'; import http from 'http'; import os from 'os'; import path from 'path';
const [apk, xray, shots] = process.argv.slice(2), APP = 'ir.eris.exray', PORT = 9444; fs.mkdirSync(shots, { recursive: true });
const sleep = ms => new Promise(r => setTimeout(r, ms)); let good = 0, bad = 0; const ok = (n, v, x) => { v ? good++ : bad++; console.log((v ? 'ok    ' : 'FAIL  ') + n + (v ? '' : ' -> ' + JSON.stringify(x))); };
const adb = (...a) => execFileSync('adb', a, { encoding: 'utf8', maxBuffer: 1 << 26, timeout: 120000 }).trim(), sh = c => { const r = spawnSync('adb', ['shell', c], { encoding: 'utf8', maxBuffer: 1 << 26, timeout: 60000 }); return (r.stdout + r.stderr).trim(); };
const until = async (f, ms = 20000, step = 250) => { const t0 = Date.now(); let v; while (Date.now() - t0 < ms) { try { v = await f(); if (v) return v; } catch (e) { v = String(e); } await sleep(step); } return false; };

// ---------- servers on the computer, which the emulator sees as 10.0.2.2 ----------
const U = 'b831381d-6324-4d53-ad4f-8cda48b30811', tmp = fs.mkdtempSync(path.join(os.tmpdir(), 'exray-')), b64 = s => Buffer.from(s).toString('base64'), F = c => String.fromCodePoint(...[...c].map(x => 0x1F1A5 + x.charCodeAt(0)));
const inb = (port, protocol, settings, streamSettings) => ({ listen: '0.0.0.0', port, protocol, settings, streamSettings });
fs.writeFileSync(path.join(tmp, 'server.json'), JSON.stringify({ log: { loglevel: 'warning' }, outbounds: [{ protocol: 'freedom', settings: { domainStrategy: 'UseIPv4' } }], inbounds: [
  inb(31001, 'vless', { clients: [{ id: U }], decryption: 'none' }, { network: 'ws', wsSettings: { path: '/ws' } }), inb(31002, 'shadowsocks', { method: 'aes-256-gcm', password: 'pw', network: 'tcp,udp' }), inb(31003, 'vmess', { clients: [{ id: U }] }, { network: 'grpc', grpcSettings: { serviceName: 'g' } })] }));
const srv = spawn(xray, ['run', '-c', path.join(tmp, 'server.json')], { stdio: 'inherit' });
const LINKS = [`vless://${U}@10.0.2.2:31001?type=ws&path=%2Fws&security=none#${encodeURIComponent(F('DE') + ' Frankfurt')}`, `ss://${b64('aes-256-gcm:pw')}@10.0.2.2:31002#${encodeURIComponent(F('NL') + ' Amsterdam')}`,
  'vmess://' + b64(JSON.stringify({ v: '2', ps: F('FI') + ' هلسینکی', add: '10.0.2.2', port: '31003', id: U, aid: '0', net: 'grpc', path: 'g', type: 'gun', tls: '' })), // by name, which each core looks up itself
  `vless://${U}@10-0-2-2.sslip.io:31001?type=ws&path=%2Fws&security=none#Named`, `trojan://secret@us.example.com:443?sni=us.example.com#${encodeURIComponent(F('US') + ' New York')}`, `hysteria2://secret@tr.example.com:8443?sni=tr.example.com#${encodeURIComponent(F('TR') + ' استانبول')}`];
// an address Xray takes for a public one, so this server has to go through sing-box
const bare = (remarks, address) => ({ remarks, inbounds: [{ tag: 'socks', port: 10808, protocol: 'socks' }], outbounds: [{ tag: 'proxy', protocol: 'vless', settings: { vnext: [{ address, port: 31001, users: [{ id: U, encryption: 'none' }] }] }, streamSettings: { network: 'ws', wsSettings: { path: '/ws' } }, mux: { enabled: true, concurrency: 8, xudpProxyUDP443: 'reject' } }] }), BARE = [bare('Bare ws', '::ffff:10.0.2.2'), bare('Bare named', '10-0-2-2.sslip.io')];
http.createServer((q, r) => { r.writeHead(200, { 'subscription-userinfo': `upload=3000000000; download=41000000000; total=100000000000; expire=${Math.floor(Date.now() / 1000) + 86400 * 17}`, 'profile-title': 'base64:' + b64('ERIS') }); r.end(b64(LINKS.join('\n'))); }).listen(31010, '0.0.0.0');

// ---------- the page ----------
let p; const errors = [];
async function attach(tries = 0) {
  const pid = await until(() => sh(`pidof ${APP}`).split(' ')[0], 20000); if (!pid) throw new Error('EXray is not running');
  const t = await until(async () => { try { adb('forward', '--remove', 'tcp:' + PORT); } catch { } adb('forward', 'tcp:' + PORT, 'localabstract:webview_devtools_remote_' + sh(`pidof ${APP}`).split(' ')[0]); return (await (await fetch(`http://127.0.0.1:${PORT}/json`)).json()).find(x => x.url.includes('app.exray')); }, 60000, 700); if (!t) throw new Error('The page did not open');
  const ws = new WebSocket(t.webSocketDebuggerUrl), w = new Map(); let n = 0; await new Promise((r, j) => { ws.onopen = r; ws.onerror = () => j(new Error('devtools')); });
  ws.onmessage = e => { const d = JSON.parse(e.data); if (d.id) { w.get(d.id)?.(d); w.delete(d.id); } else if (d.method === 'Runtime.exceptionThrown') errors.push(d.params.exceptionDetails.exception?.description || d.params.exceptionDetails.text); else if (d.method === 'Log.entryAdded' && d.params.entry.level === 'error') errors.push(d.params.entry.text); };
  const send = (method, params = {}, ms = 60000) => new Promise((r, j) => { const id = ++n, t = setTimeout(() => j(new Error(method + ' timed out')), ms); w.set(id, d => { clearTimeout(t); d.error ? j(new Error(method + ': ' + d.error.message)) : r(d.result); }); ws.send(JSON.stringify({ id, method, params })); }); try { for (const d of ['Runtime', 'Log', 'Page']) await send(d + '.enable', {}, 10000); } catch (e) { ws.close(); if (tries < 5) return attach(tries + 1); throw e; } // a page that is still loading sometimes does not answer
  p = {
    async ev(x) { const r = await send('Runtime.evaluate', { expression: `(async()=>{const C=await import('/js/core.js');const {S,call,$,$$}=C;return (${x})})()`, awaitPromise: true, returnByValue: true }); if (r.exceptionDetails) throw new Error(x + '\n' + (r.exceptionDetails.exception?.description || r.exceptionDetails.text)); return r.result.value; },
    until: (x, ms = 20000) => until(() => p.ev(x), ms, 120), page: async t => { await p.ev(`$('nav button[data-p=${t}]').click()`); await sleep(400); }, close: () => ws.close()
  };
  if (!await p.until(`!!$('nav button')`, 30000)) throw new Error('The page stayed empty: ' + errors.join(' | '));
}
const shot = f => fs.writeFileSync(path.join(shots, f + '.png'), execFileSync('adb', ['exec-out', 'screencap', '-p'], { maxBuffer: 1 << 26 }));
const screen = () => { sh('uiautomator dump /sdcard/ui.xml'); return sh('cat /sdcard/ui.xml'); };
const spot = (xml, re) => { for (const n of xml.match(/<node [^>]*>/g) || []) if (re.test(n)) return /bounds="\[(\d+),(\d+)\]\[(\d+),(\d+)\]"/.exec(n); }, press = m => sh(`input tap ${(+m[1] + +m[3]) >> 1} ${(+m[2] + +m[4]) >> 1}`);
/** Taps what `re` finds. When the launcher of a slow emulator "isn't responding", its message lies on top and is answered with Wait; one about EXray itself is left there, so the test fails. */
async function tap(re) { const m = await until(() => { const x = screen(), hung = !/EXray isn/.test(x) && spot(x, /aerr_wait/); if (hung) press(hung); return !hung && spot(x, re); }, 30000); if (!m) return false; press(m); return true; }
/** A real finger on an element of the page: moves by `dy` page pixels within `ms`, or rests there. */
async function finger(q, dy, ms) { const w = spot(screen(), /class="android\.webkit\.WebView"/), [x, y, k] = await p.ev(`(()=>{const r=$(${JSON.stringify(q)}).getBoundingClientRect();return [r.x+r.width/2,r.y+r.height/2,devicePixelRatio]})()`), a = Math.round(+w[1] + x * k), b = Math.round(+w[2] + y * k); sh(`input swipe ${a} ${b} ${a} ${Math.round(b + dy * k)} ${ms}`); await sleep(700); }
const open = () => sh(`am start -n ${APP}/${APP}.MainActivity`), id = n => p.ev(`S.servers.find(s=>s.name.includes('${n}'))?.id`);
const connect = async n => { await p.ev(`call('connect',{id:${JSON.stringify(await id(n))}}).catch(e=>e.message)`); await p.until(`S.state.state==='on'&&S.state.ping>0||S.state.error`, 45000); return p.ev('S.state'); };
// a program of its own, outside the app: whatever it opens has to come out of the tunnel
// (the images have no curl)
const web = proxy => /HTTP\/1\.\d (\d+)/.exec(sh(`printf 'GET ${proxy ? 'http://www.gstatic.com' : ''}/generate_204 HTTP/1.0\\r\\nHost: www.gstatic.com\\r\\n\\r\\n' | timeout 20 nc ${proxy ? '127.0.0.1 20808' : 'www.gstatic.com 80'}`))?.[1], tun = () => /\btun\d+: <[^>]*\bUP\b/.test(sh('ip link')), seen = re => p.until(`S.activity.some(a=>${re}.test(a.to))`, 6000);

async function main() {
  console.log('Android', sh('getprop ro.build.version.release'), 'WebView', /versionName=(\S+)/.exec(sh('dumpsys package com.google.android.webview') + sh('dumpsys package com.android.webview'))?.[1]);
  ok('internet before the test', await until(() => web() === '204', 60000, 2000), web()); adb('install', '-r', apk); ok('installed', sh(`pm list packages ${APP}`).includes(APP)); sh('settings put global exray_devtools 1'); sh('logcat -c');
  open(); await attach(); await sleep(1500); shot('01-first'); ok('starts as an Android page', await p.ev(`S.phone&&document.documentElement.dataset.os==='android'&&getComputedStyle($('nav')).flexDirection==='row'`)); ok('four pages in the bar', (await p.ev(`$$('nav button').filter(b=>b.offsetWidth).length`)) === 4);
  ok('fonts of the package', await p.ev(`(await document.fonts.ready,[...document.fonts].filter(f=>f.status==='loaded').map(f=>f.family).some(f=>/Barlow/.test(f)))`));

  // ---------- servers ----------
  await p.ev(`call('import',{text:'http://10.0.2.2:31010/sub'})`); ok('subscription', await p.until(`S.servers.length===${LINKS.length}&&S.subs.length===1`), await p.ev('[S.servers.length,S.subs]')); ok('quota is known', await p.ev(`S.subs[0].total===1e11&&S.subs[0].name==='ERIS'`), await p.ev('S.subs'));
  await p.ev(`call('import',{text:${JSON.stringify(JSON.stringify(BARE))}})`); ok('complete configuration', await p.until(`S.servers.length===${LINKS.length + 2}`)); await p.ev(`call('test',{ids:S.servers.map(s=>s.id),kind:'real'})`); ok('delay test', await p.until(`S.servers.filter(s=>s.ping>0).length===6&&!S.testing`, 40000), await p.ev('S.servers.map(s=>[s.name,s.ping])')); await p.page('servers'); await sleep(500); shot('02-servers'); await finger('.row', 0, 900); ok('holding a server opens its menu', await p.ev(`!!$('.menu h2')&&document.body.dataset.page==='servers'&&S.state.state==='off'`)); sh('input keyevent KEYCODE_BACK'); await p.until(`!$('.menu')`, 4000);

  // ---------- VPN ----------
  sh(`pm grant ${APP} android.permission.POST_NOTIFICATIONS`); await p.page('home'); await finger('.pick', -180, 200); ok('pulling the drawer up opens the list', await p.until(`$$('dialog.choose .mini').length>6`, 5000)); await sleep(600); shot('02-choose'); sh('input keyevent KEYCODE_BACK'); ok('back closes the list of servers', await p.until(`!$('dialog')`, 4000)); await p.ev(`$('.fire').click()`); const asked = await tap(/android:id\/button1/); ok('Android asks about the VPN', asked); ok('connects', await p.until(`S.state.state==='on'&&S.state.ping>0`, 45000), await p.ev('[S.state,S.log.slice(-8)]')); ok('VPN interface', tun(), sh('ip link'));
  await p.ev('S.activity.length=0'); const c = web(); ok('another program gets through', c === '204', c); ok('inside the tunnel', !!await seen('/gstatic|:80$/'), await p.ev('S.activity')); ok('names resolve', /bytes from|PING www.google.com \(/.test(sh('ping -c 1 -W 3 www.google.com'))); ok('exit address', await p.until(`/\\d+\\.\\d+/.test(S.state.ip)`, 15000), await p.ev('S.state'));
  ok('notification', sh('dumpsys notification --noredact').includes(`pkg=${APP}`)); await sleep(3000); shot('03-connected'); await p.ev(`$('.pill').click()`); ok('details of the connection', await p.until(`$('dialog .info')?.innerText.includes(S.state.ip)`, 4000)); await p.ev(`exrayBack()`); ok('the dial shows the traffic', await p.ev(`$('.stage canvas:last-of-type').width>0&&$('.lens').offsetWidth>60&&$('.fire').getBoundingClientRect().bottom<=$('.tray').getBoundingClientRect().top+2`));
  for (const n of ['Amsterdam', 'هلسینکی', 'Named', 'Bare named']) { const s = await connect(n); ok('switches to ' + n, s.state === 'on' && s.ping > 0 && web() === '204', s); }
  const b = await connect('Bare ws'); ok('server without TLS runs through sing-box', b.state === 'on' && b.core === 'sing-box' && b.ping > 0 && web() === '204', b); ok('QUIC is blocked there', await p.ev(`S.settings.blockQuic===true`));

  // ---------- in the background ----------
  sh('input keyevent KEYCODE_HOME'); await sleep(4000); ok('works in the background', web() === '204'); ok('the service stays', sh(`dumpsys activity services ${APP}`).includes('isForeground=true')); open(); await sleep(1500); ok('the window comes back with its state', await p.until(`S.state.state==='on'`, 5000));
  const root = spawnSync('adb', ['root'], { encoding: 'utf8' }).stdout; if (!/cannot/.test(root)) { adb('wait-for-device'); await sleep(1500); p.close(); await attach(); const since = await p.ev('S.state.since'); sh('pkill -f libxray.so'); ok('recovers when a core is killed', await p.until(`S.state.state==='on'&&S.state.since>${since}&&S.state.ping>0`, 30000) && web() === '204', await p.ev('[S.state,S.log.slice(-5)]')); }

  // ---------- which apps ----------
  ok('list of apps', (await p.ev(`call('apps').then(l=>l.filter(a=>!a.system).length)`)) > 0); await p.ev(`S.ext.apps()&&0`); await p.until(`$('dialog.apps .seg')`, 8000); await p.ev(`$$('dialog.apps .seg button')[2].click()`); await sleep(1200); shot('04-apps'); ok('their icons', await p.ev(`$('dialog.apps img').naturalWidth>0`)); sh('input keyevent KEYCODE_BACK'); ok('back closes the sheet', await p.until(`!$('dialog')`, 4000));
  await p.ev(`call('settings',{appMode:'only',apps:['com.android.settings']})`); await p.until(`S.state.state==='on'&&S.state.ping>0`, 30000); await sleep(1000); await p.ev('S.activity.length=0'); ok('a program left out goes around the tunnel', web() === '204' && !await p.until(`S.activity.some(a=>/gstatic|:80$/.test(a.to))`, 2500)); await p.ev(`call('settings',{appMode:'',apps:[]})`); ok('and back in', await p.until(`S.state.state==='on'&&S.state.ping>0`, 30000) && web() === '204');

  // ---------- links, tile, modes ----------
  sh(`am start -a android.intent.action.VIEW -d 'trojan://pw@link.example.com:443' ${APP}`); ok('a link asks first', await p.until(`$('dialog .ask')?.innerText.includes('link.example.com')`, 8000)); await p.ev(`$('dialog footer .btn:last-child').click()`); ok('and is added', await p.until(`S.servers.some(s=>s.addr==='link.example.com')`, 6000));
  await p.ev(`call('disconnect')`); ok('disconnects', await until(() => !tun(), 8000) && web() === '204', sh('ip link')); sh(`cmd statusbar add-tile ${APP}/${APP}.Tile`); await sleep(1500); sh(`cmd statusbar click-tile ${APP}/${APP}.Tile`); ok('the tile connects', await p.until(`S.state.state==='on'`, 25000)); await p.ev(`call('disconnect')`);
  await p.ev(`call('settings',{mode:'manual'})`); await connect('Frankfurt'); ok('port only', !tun() && web(true) === '204'); await p.ev(`call('disconnect')`); await p.ev(`call('settings',{mode:'tun'})`);

  // ---------- looks ----------
  await connect('Frankfurt'); await p.ev(`call('settings',{lang:'fa'})`); await p.until(`document.documentElement.dir==='rtl'`); await p.page('home'); sh(`printf 'GET /50MB.zip HTTP/1.0\\r\\nHost: speedtest.tele2.net\\r\\n\\r\\n' | timeout 8 nc speedtest.tele2.net 80 > /dev/null`); shot('05-home-fa'); for (const x of ['servers', 'subs', 'routing', 'activity', 'settings']) { await p.page(x); shot('06-fa-' + x); ok('nothing is cut on ' + x, await p.ev(`document.documentElement.scrollWidth<=innerWidth`)); }
  for (const n of [1, 2, 3, 4, 5, 7]) { await p.page('settings'); await p.ev(`$$('.way')[${n === 1 ? 0 : n}].click()`); ok('settings open section ' + n, await p.ev(`!!$('#crumb h1')&&$$('.sec .set').length>0&&document.documentElement.scrollWidth<=innerWidth`)); } sh('input keyevent KEYCODE_BACK'); ok('back returns to the settings', await p.until(`$$('.way').length>5&&!$('#crumb h1')`, 4000));
  await p.ev(`call('settings',{theme:'lightbox'})`); await p.page('home'); await sleep(1500); shot('07-light'); await p.ev(`call('settings',{theme:'film',lang:'en'})`); await p.until(`document.documentElement.dir==='ltr'`);
  sh('settings put system accelerometer_rotation 0; settings put system user_rotation 1'); await sleep(2500); shot('08-sideways'); ok('survives turning', await p.ev(`S.state.state==='on'&&innerWidth>innerHeight`)); sh('settings put system user_rotation 0'); await sleep(1500);

  // ---------- update over a running copy ----------
  p.close(); adb('install', '-r', apk); await sleep(3000); open(); await attach(); ok('servers survive an update', (await p.ev('S.servers.length')) === LINKS.length + 3); const again = await connect('Amsterdam'); ok('connects after the update', again.state === 'on' && web() === '204', again); await p.ev(`call('disconnect')`);
  ok('no errors in the page', errors.length === 0, errors); const crash = sh('logcat -d -b crash').split('\n').filter(l => l.includes(APP) || /FATAL|SIG/.test(l)); ok('no crash', !crash.some(l => l.includes(APP)), crash.slice(0, 12)); const rep = sh(`cat /data/data/${APP}/files/errors.log 2>/dev/null | head -30`); ok('no error report', !rep || /Permission denied|No such/.test(rep), rep);
}
/** Android 7 to 9 come with a WebView that is too old for the page. The service is what has to work there: it loads the tunnel library and starts the cores. */
async function old() {
  console.log('Android', sh('getprop ro.build.version.release')); ok('root on the emulator', await until(() => { adb('wait-for-device'); adb('root'); adb('wait-for-device'); return sh('id -u') === '0'; }, 60000, 1000), sh('id')); ok('internet before the test', await until(() => web() === '204', 60000, 2000), web()); adb('install', '-r', apk);
  open(); ok('says that the WebView is too old', await until(() => screen().includes('System WebView'), 30000, 1000), screen().slice(0, 1500)); shot('01-old-webview'); sh(`am force-stop ${APP}`);
  const f = `/data/data/${APP}/files`, one = (id, port) => ({ id, name: id, proto: 'vless', addr: '10.0.2.2', port, uuid: U, net: 'ws', path: '/ws' }); fs.writeFileSync(path.join(tmp, 'servers.json'), JSON.stringify({ version: 1, subs: [], servers: [one('old1', 31001)] }));
  adb('push', path.join(tmp, 'servers.json'), '/data/local/tmp/servers.json'); sh(`cat /data/local/tmp/servers.json > ${f}/servers.json; chown $(stat -c %u:%g ${f}) ${f}/servers.json; restorecon ${f}/servers.json; appops set ${APP} ACTIVATE_VPN allow`);
  sh(`am ${+sh('getprop ro.build.version.sdk') < 26 ? 'startservice' : 'start-foreground-service'} -a android.net.VpnService -n ${APP}/${APP}.Tunnel`); ok('VPN interface', await until(tun, 40000, 1000), sh('ip link')); ok('another program gets through', await until(() => web() === '204', 20000, 1000), web());
  const log = sh(`ls ${f}/run; ps | grep ${APP}; ps -A | grep libxray; cat ${f}/errors.log`); ok('the core runs', /libxray/.test(log), log); ok('names resolve inside', /PING www.google.com \(/.test(sh('ping -c 1 -W 3 www.google.com'))); shot('02-old-connected');
  sh(`am startservice -a ${APP}.STOP -n ${APP}/${APP}.Tunnel`); ok('disconnects', await until(() => !tun(), 10000)); ok('direct internet works again', await until(() => web() === '204', 15000, 1000)); const rep = sh(`cat ${f}/errors.log 2>/dev/null | head -30`); ok('no error report', !rep || /No such/.test(rep), rep);
  const crash = sh('logcat -d -b crash').split('\n').filter(l => l.includes(APP)); ok('no crash', !crash.length, crash.slice(0, 12));
}
sh('settings put global hide_error_dialogs 1'); // a slow emulator reports its own launcher, on top of what is tested
(+sh('getprop ro.build.version.sdk') < 29 ? old() : main()).catch(async e => { ok('the test finishes', false, e.message); try { shot('99-failed'); console.log(sh('logcat -d -t 400').split('\n').filter(l => /exray|mono|dotnet|AndroidRuntime|hev|chromium/i.test(l)).slice(-120).join('\n')); } catch { } }).finally(() => { srv.kill(); console.log(`${good} passed, ${bad} failed`); process.exit(bad ? 1 : 0); });
