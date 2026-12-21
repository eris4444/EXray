#!/usr/bin/env bash
# Downloads the pinned cores for Linux. Every file is checked against the checksum written here.
#   linux/get-deps.sh [x64|arm64 ...]      -> linux/deps/<arch>/{xray,sing-box,geoip.dat,geosite.dat}
set -euo pipefail
cd "$(dirname "$0")"
xray=v26.11.9; singbox=1.14.10
declare -A url sum
url[xray-x64]="https://github.com/XTLS/Xray-core/releases/download/$xray/Xray-linux-64.zip"
sum[xray-x64]=b651f7e1d9966ee2c1b1ee1bf8b52c72771824d3065dce96bbc8bcc19ed95f82
url[xray-arm64]="https://github.com/XTLS/Xray-core/releases/download/$xray/Xray-linux-arm64-v8a.zip"
sum[xray-arm64]=64ed6858982a7f5eb85d88b811089063bd4f17561f4c8f44e0f1dc8e6f6430be
url[sb-x64]="https://github.com/SagerNet/sing-box/releases/download/v$singbox/sing-box-$singbox-linux-amd64.tar.gz"
sum[sb-x64]=735c69efe07748af75f29ab5cb6c75b233980cc8591cb8439b037e2d1d1d00ef
url[sb-arm64]="https://github.com/SagerNet/sing-box/releases/download/v$singbox/sing-box-$singbox-linux-arm64.tar.gz"
sum[sb-arm64]=93eb704158172adbc85b44670a3dc547db43efd4613a99400e84fdc079de7578

get() { # key file
  local f="deps/download/$2"
  if [ -f "$f" ] && echo "${sum[$1]}  $f" | sha256sum -c --status; then return; fi
  echo "Downloading $2"; mkdir -p deps/download
  for i in 1 2 3 4; do curl -fsSL --retry 2 -o "$f.part" "${url[$1]}" && break; [ $i = 4 ] && exit 1; sleep 5; done
  echo "${sum[$1]}  $f.part" | sha256sum -c --status || { echo "$2 has the wrong checksum: $(sha256sum "$f.part")"; rm -f "$f.part"; exit 1; }
  mv "$f.part" "$f"
}
for a in "${@:-x64 arm64}"; do
  for arch in $a; do
    case $arch in x64|arm64) ;; *) echo "Unknown architecture $arch"; exit 2;; esac
    get "xray-$arch" "xray-$arch.zip"; get "sb-$arch" "sing-box-$arch.tar.gz"
    d="deps/$arch"; rm -rf "$d.tmp"; mkdir -p "$d.tmp"
    unzip -q -o "deps/download/xray-$arch.zip" xray geoip.dat geosite.dat LICENSE -d "$d.tmp/x"
    mv "$d.tmp/x/xray" "$d.tmp/x/geoip.dat" "$d.tmp/x/geosite.dat" "$d.tmp/"; mv "$d.tmp/x/LICENSE" "$d.tmp/LICENSE-xray.txt"
    tar -xzf "deps/download/sing-box-$arch.tar.gz" -C "$d.tmp/x" --strip-components=1
    mv "$d.tmp/x/sing-box" "$d.tmp/"; [ -f "$d.tmp/x/LICENSE" ] && mv "$d.tmp/x/LICENSE" "$d.tmp/LICENSE-sing-box.txt"
    rm -rf "$d.tmp/x"; chmod 755 "$d.tmp/xray" "$d.tmp/sing-box"; rm -rf "$d"; mv "$d.tmp" "$d"
    echo "$arch: $(ls "$d" | tr '\n' ' ')"
  done
done
