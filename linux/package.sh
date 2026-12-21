#!/usr/bin/env bash
# Builds the Linux packages: out/EXray-Linux-<version>-<arch>.tar.gz, with everything the installer puts in /opt/exray.
#   linux/get-deps.sh x64 arm64 && linux/package.sh x64 arm64
set -euo pipefail
root="$(cd "$(dirname "$0")/.." && pwd)"; v="$(tr -d '[:space:]' < "$root/VERSION")"; out="$root/out"; mkdir -p "$out"
for arch in "${@:-x64}"; do
  case $arch in x64|arm64) ;; *) echo "Unknown architecture $arch"; exit 2;; esac
  deps="$root/linux/deps/$arch"; for f in xray sing-box geoip.dat geosite.dat; do [ -f "$deps/$f" ] || { echo "Missing $deps/$f. Run linux/get-deps.sh $arch first."; exit 1; }; done
  name="EXray-Linux-$v-$arch"; d="$out/linux/$name"; rm -rf "$d" "$out/linux/pub-$arch"; mkdir -p "$d/core" "$d/img"
  dotnet publish "$root/linux/EXray.Linux.csproj" -c Release -r "linux-$arch" -o "$out/linux/pub-$arch" --nologo -v minimal
  install -m 755 "$out/linux/pub-$arch/exray" "$d/exray"
  install -m 755 "$deps/xray" "$deps/sing-box" "$d/core/"; install -m 644 "$deps/geoip.dat" "$deps/geosite.dat" "$d/core/"
  cp -r "$root/web" "$d/web"; rm -f "$d/web/img/"*.ico; cp -r "$root/linux/web/." "$d/web/"; cp "$root/android/web/fonts/"barlow-*.woff "$root/android/web/fonts/OFL-Barlow.txt" "$d/web/fonts/"
  cp "$root/linux/img/"*.png "$d/img/"; install -m 755 "$root/install.sh" "$d/install.sh"
  cp "$root/LICENSE" "$d/LICENSE.txt"; cp "$root/THIRD-PARTY.md" "$d/"; for l in "$deps"/LICENSE-*.txt; do [ -f "$l" ] && cp "$l" "$d/core/"; done
  echo "$v" > "$d/VERSION"
  find "$d" -type d -exec chmod 755 {} +; find "$d" -type f ! -perm -u+x -exec chmod 644 {} +
  tar --owner=0 --group=0 --numeric-owner --sort=name -C "$out/linux" -czf "$out/$name.tar.gz" "$name"
  echo "Built $name.tar.gz ($(du -h "$out/$name.tar.gz" | cut -f1))"
done
