import { spawn, execFileSync } from 'child_process'; import net from 'net'; import dgram from 'dgram'; import fs from 'fs'; import path from 'path';
const box = path.resolve(process.argv[2]), win = process.platform === 'win32', sleep = ms => new Promise(r => setTimeout(r, ms));
const v6 = { type: 'logical', mode: 'and', rules: [{ ip_version: 6 }, { port: 53, invert: true }, { ip_is_private: true, invert: true }], action: 'reject', no_drop: true };
const base = [{ action: 'sniff' }, { port: 53, action: 'hijack-dns' }, { ip_is_private: true, outbound: 'direct' }], old = { ip_version: 6, action: 'reject' };
const V = { 'as released': [...base, old], 'before sniff': [v6, ...base], 'before sniff, gvisor': [v6, ...base], 'before sniff, system': [v6, ...base], 'no v6 address': base };
const tcp = (h, port = 443) => new Promise(r => { const t = Date.now(); let c = ''; const s = net.connect(port, h, () => { c = 'ACCEPTED '; s.write(Buffer.from('1603010005010000010303', 'hex')); }); s.on('data', () => { r(c + 'answer'); s.destroy(); }); s.on('error', e => r(`${c}${e.code} ${Date.now() - t}ms`)); setTimeout(() => { r(c + 'nothing'); s.destroy(); }, 5000); });
for (const [k, rules] of Object.entries(V)) {
  const cfg = { log: { level: 'error' }, dns: { servers: [{ type: 'udp', tag: 'd', server: '8.8.8.8' }], strategy: 'ipv4_only' }, inbounds: [{ type: 'tun', interface_name: 'EXprobe', address: k === 'no v6 address' ? ['172.19.0.1/30'] : ['172.19.0.1/30', 'fdfe:dcba:9876::1/126'], mtu: 1500, auto_route: true, strict_route: true, stack: k.split(', ')[1] || 'mixed' }], outbounds: [{ type: 'direct', tag: 'direct' }], route: { rules, final: 'direct', auto_detect_interface: true, default_domain_resolver: 'd' } };
  fs.writeFileSync('p.json', JSON.stringify(cfg)); const p = spawn(box, ['run', '-c', 'p.json'], { stdio: 'inherit' }); await sleep(6000);
  const out = []; for (const h of ['2606:4700::6810:7c60', '2a00:1450:4001:82f::2004']) out.push('v6 ' + await tcp(h)); out.push('v4 ' + await tcp('104.16.124.96')); const many = await Promise.all(Array.from({ length: 80 }, () => tcp('2606:4700::6810:7c60'))); out.push('80x v6: ' + JSON.stringify(many.reduce((a, x) => { const n = x.replace(/ \d+ms/, m => parseInt(m) > 2500 ? ' slow' : ''); a[n] = (a[n] || 0) + 1; return a; }, {})));
  let dns; try { dns = execFileSync(win ? 'nslookup' : 'getent', win ? ['www.cloudflare.com', 'fdfe:dcba:9876::2'] : ['hosts', 'www.cloudflare.com'], { encoding: 'utf8', timeout: 12000, stdio: ['ignore', 'pipe', 'ignore'] }); dns = /104\.16/.test(dns) ? 'ok' : 'odd'; } catch { dns = 'failed'; }
  let c; try { c = execFileSync('curl', ['-s', '-o', win ? 'NUL' : '/dev/null', '-m', '15', '-w', '%{http_code} %{time_total}', 'https://www.cloudflare.com/'], { encoding: 'utf8' }); } catch { c = 'failed'; }
  console.log(`## ${k}: ${out.join(' | ')} | dns ${dns} | curl ${c}`); p.kill(); await sleep(3000);
}
process.exit(0);
