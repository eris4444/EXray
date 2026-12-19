"""Downloads the pinned cores for Android into android/deps. Every file is checked against the checksum written here.
usage: python3 android/get-deps.py [arm64-v8a x86_64 armeabi-v7a]     (default: the first two)

Two things are compiled from the tagged source, which needs git and the Android NDK (ANDROID_NDK_HOME or ANDROID_NDK_LATEST_HOME) on Linux:
hev-socks5-tunnel, because its own package only loads on Android 10 and newer, and Xray for 32-bit ARM, which has no build (needs Go too)."""
import hashlib, io, os, shutil, subprocess, sys, tarfile, time, urllib.request, zipfile

HERE = os.path.dirname(os.path.abspath(__file__)); OUT = os.path.join(HERE, 'deps'); KEEP = os.path.join(OUT, 'download')
XRAY, SING, HEV = 'v26.11.9', '1.14.10', '2.21.0'
X = 'https://github.com/XTLS/Xray-core/releases/download/%s/Xray-android-' % XRAY
S = 'https://github.com/SagerNet/sing-box/releases/download/v%s/sing-box-%s-android-' % (SING, SING)
FILES = {
    'xray-arm64.zip': (X + 'arm64-v8a.zip', 'edcefc25b9b3195b11e18624c8269a969d6aabc39c6298a9a5ab29de15d46f3b'),
    'xray-amd64.zip': (X + 'amd64.zip', '48c266cdb9660dade968814e2f91d84e6aff534b7c3762ca3e385fb8aa475bd8'),
    'sing-arm64.tar.gz': (S + 'arm64.tar.gz', 'f0ba978bec169b8b1672c5c184915cf56de5f74507198c539866fe85048f0386'),
    'sing-amd64.tar.gz': (S + 'amd64.tar.gz', 'c5fad0696b9312513ecb9c1b123a361af08ad1412f2a5f222ce5d0052dec4b66'),
    'sing-arm.tar.gz': (S + 'arm.tar.gz', '8803edac1d35141cc84b8c0b138195f03f0c38cb82215dd37d9554ee6507405d'),
}
HEV_COMMIT = '74a76b9eca60f34b72f333f8664d353a0c9adf20'
NAMES = {'arm64-v8a': 'arm64', 'x86_64': 'amd64', 'armeabi-v7a': 'arm'}


def get(name):
    url, want = FILES[name]; f = os.path.join(KEEP, name)
    if os.path.exists(f) and hashlib.sha256(open(f, 'rb').read()).hexdigest() == want: return f
    for i in range(5):
        try:
            print('Downloading', url, flush=True)
            with urllib.request.urlopen(url, timeout=120) as r: data = r.read()
            break
        except OSError as e:
            if i == 4: raise
            print('  ', e); time.sleep(5)
    have = hashlib.sha256(data).hexdigest()
    if have != want: sys.exit('%s has the wrong checksum: %s' % (name, have))
    os.makedirs(KEEP, exist_ok=True); open(f, 'wb').write(data); return f


def put(data, *to):
    f = os.path.join(OUT, *to); os.makedirs(os.path.dirname(f), exist_ok=True); open(f, 'wb').write(data)


def ndk(*p): return os.path.join(os.environ.get('ANDROID_NDK_LATEST_HOME') or os.environ['ANDROID_NDK_HOME'], *p)


def compile_hev(abi, to):
    """The packet tunnel for Android 7. Its sources keep the Java class name hev.htproxy.TProxyService (android/src/TProxyService.java)."""
    if os.path.exists(to): return
    src = os.path.join(KEEP, 'hev-src-' + HEV)
    if not os.path.exists(src): subprocess.run(['git', 'clone', '-q', '--depth', '1', '--branch', HEV, '--recurse-submodules', '--shallow-submodules', 'https://github.com/heiher/hev-socks5-tunnel', src], check=True)
    have = subprocess.run(['git', '-C', src, 'rev-parse', 'HEAD'], check=True, capture_output=True, text=True).stdout.strip()
    if have != HEV_COMMIT: sys.exit('hev-socks5-tunnel %s is another commit: %s' % (HEV, have))
    subprocess.run([ndk('ndk-build'), '-C', src, 'NDK_PROJECT_PATH=.', 'APP_BUILD_SCRIPT=Android.mk', 'NDK_APPLICATION_MK=Application.mk', 'APP_PLATFORM=android-24', 'APP_ABI=' + abi, 'hev-socks5-tunnel', '-j%d' % (os.cpu_count() or 2)], check=True, stdout=subprocess.DEVNULL)
    os.makedirs(os.path.dirname(to), exist_ok=True); shutil.copy(os.path.join(src, 'libs', abi, 'libhev-socks5-tunnel.so'), to)


def compile_xray(to):
    """Xray for 32-bit ARM, built the way its own release workflow builds the other Android versions."""
    if os.path.exists(to): return
    src = os.path.join(KEEP, 'xray-src-' + XRAY)
    if not os.path.exists(src): subprocess.run(['git', 'clone', '-q', '--depth', '1', '--branch', XRAY, 'https://github.com/XTLS/Xray-core', src], check=True)
    cc = ndk('toolchains/llvm/prebuilt/linux-x86_64/bin/armv7a-linux-androideabi24-clang')
    commit = subprocess.run(['git', '-C', src, 'rev-parse', '--short', 'HEAD'], check=True, capture_output=True, text=True).stdout.strip(); os.makedirs(os.path.dirname(to), exist_ok=True)
    subprocess.run(['go', 'build', '-o', to, '-trimpath', '-buildvcs=false', '-ldflags=-X github.com/xtls/xray-core/core.build=%s -s -w -buildid= -checklinkname=0' % commit, './main'], cwd=src, check=True, env=dict(os.environ, CGO_ENABLED='1', GOOS='android', GOARCH='arm', GOARM='7', CC=cc))


for abi in sys.argv[1:] or ['arm64-v8a', 'x86_64']:
    n = NAMES[abi]
    if n == 'arm': compile_xray(os.path.join(OUT, abi, 'libxray.so'))
    else: put(zipfile.ZipFile(get('xray-%s.zip' % n)).read('xray'), abi, 'libxray.so')
    with tarfile.open(get('sing-%s.tar.gz' % n)) as t: put(t.extractfile(next(m for m in t if m.name.endswith('/sing-box'))).read(), abi, 'libsingbox.so')
    compile_hev(abi, os.path.join(OUT, abi, 'libhev-socks5-tunnel.so'))
    print(abi, {f: os.path.getsize(os.path.join(OUT, abi, f)) for f in os.listdir(os.path.join(OUT, abi))})
with zipfile.ZipFile(get('xray-arm64.zip')) as z:
    for f in ('geoip.dat', 'geosite.dat'): put(z.read(f), 'lists', f)
