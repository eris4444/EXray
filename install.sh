#!/usr/bin/env bash
# EXray for Linux: installs, updates or removes EXray in /opt/exray.
#
#   curl -fsSL https://raw.githubusercontent.com/eris4444/EXray/main/install.sh | bash
#
# Options (after "bash -s --" when piped):
#   --version X.Y.Z   a given release instead of the newest
#   --file PATH       a downloaded EXray-Linux-*.tar.gz instead of downloading
#   --no-deps         do not install the system libraries
#   --no-launch       do not start EXray at the end
#   --uninstall       remove EXray (your servers and settings stay in ~/.local/share/EXray)
#
# Every download is checked against the SHA256SUMS.txt of its release.
set -euo pipefail

main() {
  local repo="eris4444/EXray" dest="/opt/exray" version="" file="" deps=1 launch=1 uninstall=0
  while [ $# -gt 0 ]; do
    case "$1" in
      --version) version="${2#v}"; shift 2;;
      --file) file="$2"; shift 2;;
      --no-deps) deps=0; shift;;
      --no-launch) launch=0; shift;;
      --uninstall) uninstall=1; shift;;
      -h|--help) sed -n '2,15p' "${BASH_SOURCE[0]:-/dev/null}" 2>/dev/null || true; return 0;;
      *) die "Unknown option: $1";;
    esac
  done

  [ "$(uname -s)" = Linux ] || die "This installer is for Linux."
  local sudo=""; if [ "$(id -u)" -ne 0 ]; then command -v sudo >/dev/null || die "Run this as root, or install sudo."; sudo="sudo"; fi
  # the person at the desktop, also when this runs through sudo or pkexec
  local user="${SUDO_USER:-}"; [ -z "$user" ] && [ -n "${PKEXEC_UID:-}" ] && user="$(id -nu "$PKEXEC_UID" 2>/dev/null || true)"; [ -z "$user" ] && user="$(id -nu)"

  if [ "$uninstall" = 1 ]; then remove "$sudo" "$user" "$dest"; return 0; fi

  local arch; case "$(uname -m)" in x86_64|amd64) arch=x64;; aarch64|arm64) arch=arm64;; *) die "EXray is built for x86_64 and arm64 computers; this one is $(uname -m).";; esac
  tmp="$(mktemp -d)"; trap 'rm -rf "$tmp"' EXIT

  if [ -z "$file" ]; then
    need curl
    if [ -z "$version" ]; then
      say "Looking for the newest version"
      version="$(curl -fsSL --retry 3 "https://api.github.com/repos/$repo/releases/latest" | grep -m1 '"tag_name"' | sed -E 's/.*"v?([^"]+)".*/\1/')" || true
      [ -n "$version" ] || die "Could not reach GitHub. Check the internet connection, or download the package by hand and use --file."
    fi
    local name="EXray-Linux-$version-$arch.tar.gz" base="https://github.com/$repo/releases/download/v$version"
    say "Downloading EXray $version ($arch)"
    curl -fL --retry 3 --progress-bar -o "$tmp/$name" "$base/$name" || die "The download failed: $base/$name"
    curl -fsSL --retry 3 -o "$tmp/SHA256SUMS.txt" "$base/SHA256SUMS.txt" || die "The checksums of the release could not be downloaded."
    verify "$tmp" "$name"
    file="$tmp/$name"
  else
    [ -f "$file" ] || die "No such file: $file"
    local sums; sums="$(dirname "$file")/SHA256SUMS.txt"
    if [ -f "$sums" ] && grep -q " $(basename "$file")\$" "$sums"; then cp "$sums" "$tmp/SHA256SUMS.txt"; cp "$file" "$tmp/"; verify "$tmp" "$(basename "$file")"; fi
  fi

  say "Unpacking"
  mkdir -p "$tmp/x"; tar -xzf "$file" -C "$tmp/x" --strip-components=1 || die "The package is damaged."
  [ -x "$tmp/x/exray" ] && [ -x "$tmp/x/core/sing-box" ] && [ -x "$tmp/x/core/xray" ] && [ -f "$tmp/x/web/index.html" ] || die "This is not an EXray package for Linux."
  version="$(tr -d '[:space:]' < "$tmp/x/VERSION" 2>/dev/null || echo "$version")"

  [ "$deps" = 1 ] && libraries "$sudo"

  # a running copy closes cleanly first: it puts the proxy setting back and stops its tunnel
  if [ -x "$dest/exray" ]; then as_user "$user" "$dest/exray" --quit >/dev/null 2>&1 || true; fi

  say "Installing to $dest"
  $sudo rm -rf "$dest.new" "$dest.old"; $sudo mkdir -p "$dest.new"; $sudo cp -a "$tmp/x/." "$dest.new/"
  $sudo chown -R root:root "$dest.new"; $sudo chmod -R u=rwX,go=rX "$dest.new"; $sudo chmod 755 "$dest.new/exray" "$dest.new/core/xray" "$dest.new/core/sing-box" "$dest.new/install.sh"
  if [ -e "$dest" ]; then $sudo mv "$dest" "$dest.old"; fi
  $sudo mv "$dest.new" "$dest"; $sudo rm -rf "$dest.old"

  # the full tunnel: sing-box may create a network card and routes, nothing else runs with extra rights
  local setcap; setcap="$(PATH="$PATH:/usr/sbin:/sbin" command -v setcap || true)"
  if [ -n "$setcap" ] && $sudo "$setcap" cap_net_admin,cap_net_raw,cap_net_bind_service+ep "$dest/core/sing-box"; then :; else warn "setcap is missing, so the full tunnel will ask for your password when it starts. (Install libcap2-bin or libcap.)"; fi

  $sudo mkdir -p /usr/local/bin; $sudo ln -sf "$dest/exray" /usr/local/bin/exray
  local size; for size in 16 24 32 48 64 128 256; do $sudo install -D -m 644 "$dest/img/exray-$size.png" "/usr/share/icons/hicolor/${size}x$size/apps/exray.png"; done
  $sudo tee /usr/share/applications/exray.desktop >/dev/null <<EOF
[Desktop Entry]
Type=Application
Name=EXray
GenericName=Proxy client
Comment=Xray and sing-box client: system proxy, full tunnel and subscriptions
Exec=$dest/exray %u
Icon=exray
Terminal=false
Categories=Network;
Keywords=vpn;proxy;xray;v2ray;vless;vmess;trojan;shadowsocks;hysteria;tunnel;
MimeType=x-scheme-handler/exray;
StartupWMClass=exray
StartupNotify=true
EOF
  command -v update-desktop-database >/dev/null && $sudo update-desktop-database -q /usr/share/applications 2>/dev/null || true
  command -v gtk-update-icon-cache >/dev/null && $sudo gtk-update-icon-cache -q -t /usr/share/icons/hicolor 2>/dev/null || true
  command -v xdg-mime >/dev/null && as_user "$user" xdg-mime default exray.desktop x-scheme-handler/exray 2>/dev/null || true

  say "EXray $version is installed. Open it from the app menu, or run: exray"
  if [ "$launch" = 1 ]; then start "$user" "$dest"; fi
}

libraries() {
  local sudo="$1" pm="" pkgs=() web=""
  if command -v apt-get >/dev/null; then pm=apt
    if apt-cache show libwebkit2gtk-4.1-0 >/dev/null 2>&1; then web=libwebkit2gtk-4.1-0; else web=libwebkit2gtk-4.0-37; fi
    pkgs=("$web" libgtk-3-0 libcap2-bin libnotify-bin ca-certificates)
    if apt-cache show libayatana-appindicator3-1 >/dev/null 2>&1; then pkgs+=(libayatana-appindicator3-1); fi
    # Ubuntu 24.04 and newer Debian renamed libgtk-3-0
    if ! apt-cache show libgtk-3-0 >/dev/null 2>&1 || apt-cache show libgtk-3-0t64 >/dev/null 2>&1; then pkgs=("${pkgs[@]/libgtk-3-0/libgtk-3-0t64}"); fi
  elif command -v dnf >/dev/null; then pm=dnf; pkgs=(webkit2gtk4.1 gtk3 libcap libnotify libayatana-appindicator-gtk3)
  elif command -v yum >/dev/null; then pm=yum; pkgs=(webkit2gtk4.1 gtk3 libcap libnotify)
  elif command -v pacman >/dev/null; then pm=pacman; pkgs=(webkit2gtk-4.1 gtk3 libcap libnotify libayatana-appindicator)
  elif command -v zypper >/dev/null; then pm=zypper; pkgs=(libwebkit2gtk-4_1-0 libgtk-3-0 libcap-progs libnotify-tools libayatana-appindicator3-1)
  else warn "Unknown package manager: make sure GTK 3, WebKitGTK 4.1 (or 4.0) and setcap are installed."; return 0; fi
  say "Installing the system libraries EXray uses ($pm)"
  case $pm in
    apt) $sudo apt-get update -qq || true; DEBIAN_FRONTEND=noninteractive $sudo apt-get install -y -qq --no-install-recommends "${pkgs[@]}" >/dev/null || warn "Some libraries could not be installed: ${pkgs[*]}";;
    dnf|yum) $sudo "$pm" install -y -q "${pkgs[@]}" >/dev/null 2>&1 || $sudo "$pm" install -y -q --skip-broken "${pkgs[@]}" >/dev/null 2>&1 || warn "Some libraries could not be installed: ${pkgs[*]}";;
    pacman) $sudo pacman -S --needed --noconfirm "${pkgs[@]}" >/dev/null || warn "Some libraries could not be installed: ${pkgs[*]}";;
    zypper) $sudo zypper -q -n install "${pkgs[@]}" >/dev/null || warn "Some libraries could not be installed: ${pkgs[*]}";;
  esac
}

verify() {
  local dir="$1" name="$2" want got
  want="$(grep " \*\?$name\$" "$dir/SHA256SUMS.txt" | head -1 | cut -d' ' -f1)"; [ -n "$want" ] || die "$name is not in the release checksums."
  got="$(sha256sum "$dir/$name" | cut -d' ' -f1)"; [ "$want" = "$got" ] || die "$name is damaged (checksum mismatch). Try again."
  say "Checksum verified"
}

remove() {
  local sudo="$1" user="$2" dest="$3" home
  if [ -x "$dest/exray" ]; then as_user "$user" "$dest/exray" --quit >/dev/null 2>&1 || true; as_user "$user" "$dest/exray" --cleanup >/dev/null 2>&1 || true; fi
  $sudo rm -rf "$dest" "$dest.new" "$dest.old" /usr/share/applications/exray.desktop
  [ "$(readlink /usr/local/bin/exray 2>/dev/null || true)" = "$dest/exray" ] && $sudo rm -f /usr/local/bin/exray
  local size; for size in 16 24 32 48 64 128 256; do $sudo rm -f "/usr/share/icons/hicolor/${size}x$size/apps/exray.png"; done
  command -v update-desktop-database >/dev/null && $sudo update-desktop-database -q /usr/share/applications 2>/dev/null || true
  home="$(getent passwd "$user" | cut -d: -f6)"; rm -f "$home/.config/autostart/exray.desktop" 2>/dev/null || $sudo rm -f "$home/.config/autostart/exray.desktop" || true
  say "EXray is removed. Your servers and settings are still in $home/.local/share/EXray (delete that folder to remove them too)."
}

# Runs a command as the person at the desktop, with their session, also when this script runs as root.
as_user() {
  local user="$1"; shift
  if [ "$(id -nu)" = "$user" ]; then "$@"; return; fi
  local uid; uid="$(id -u "$user")"
  sudo -u "$user" env XDG_RUNTIME_DIR="/run/user/$uid" DBUS_SESSION_BUS_ADDRESS="unix:path=/run/user/$uid/bus" "$@"
}
start() {
  local user="$1" dest="$2"
  if [ "$(id -nu)" != "$user" ] || { [ -z "${DISPLAY:-}" ] && [ -z "${WAYLAND_DISPLAY:-}" ]; }; then return 0; fi
  if command -v setsid >/dev/null; then setsid -f "$dest/exray" >/dev/null 2>&1 < /dev/null || true; else nohup "$dest/exray" >/dev/null 2>&1 < /dev/null & fi
}

need() { command -v "$1" >/dev/null || die "$1 is needed. Install it first (for example: sudo apt install $1)."; }
say() { printf '\033[1;36m==>\033[0m %s\n' "$*"; }
warn() { printf '\033[1;33m!!\033[0m %s\n' "$*" >&2; }
die() { printf '\033[1;31mError:\033[0m %s\n' "$*" >&2; exit 1; }

main "$@"
