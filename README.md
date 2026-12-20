<img src="web/img/logo.png" width="84" alt="">

# EXray

A proxy client for Windows and Android that takes any server link you have and gets out of the way.

**[فارسی](README.fa.md)** | [Download](https://github.com/eris4444/EXray/releases/latest) | [Changes](CHANGELOG.md)

![EXray connected: the tunnel is drawn as a beam through a see-through globe](docs/home.png)

## Install on Windows

1. Download `EXray-Setup-x.y.z.exe` from the [latest release](https://github.com/eris4444/EXray/releases/latest).
2. Run it and choose Install. It needs no administrator rights and no internet connection; both cores are inside.
3. Copy a server link or subscription address and press Ctrl+V in EXray.

Windows 10 (1809 or newer) or Windows 11, 64-bit. The file is not code-signed, so SmartScreen may ask you to confirm: choose *More info*, then *Run anyway*. The SHA-256 sum is next to the download.

To install without a window: `EXray-Setup-x.y.z.exe /S`, with an optional `"/D=D:\Apps\EXray"` and `/nodesktop`. EXray is removed from *Settings > Apps* like any other program.

## Install on Android

1. Download the package for your phone from the [latest release](https://github.com/eris4444/EXray/releases/latest): `arm64` for nearly every phone since 2017, `arm32` for older ones, `x64` for emulators and Chromebooks.
2. Open it. Android asks once whether your browser may install apps.
3. Copy a server link or subscription address and tap *Add*, or read a QR code with the camera. The first connection asks for permission to set up a VPN.

Android 7 or newer, with a System WebView from 2023 or later (it is updated in the app store). The app is not in a store, so it looks for new versions here and offers to install them.

<p><img src="docs/phone-home.png" width="250" alt="The phone, connected"> <img src="docs/phone-servers.png" width="250" alt="Choosing a server without leaving the home page"> <img src="docs/phone-fa.png" width="250" alt="The phone in Persian, light"></p>

The round button connects and disconnects. Tap the server below it, or pull it up, to choose another one. The marks around the planet are the traffic of the last two minutes.

## What it does

| | |
| --- | --- |
| Protocols | VLESS, VMess, Trojan, Shadowsocks (with 2022 ciphers, obfs and v2ray-plugin), Hysteria, Hysteria2, TUIC v5, AnyTLS, WireGuard, SOCKS, HTTP |
| Transports | TCP, WebSocket, gRPC, XHTTP, HTTPUpgrade, mKCP; TLS, REALITY, ECH, XTLS Vision |
| Import | Share links, subscriptions, Base64 lists, Clash and Clash Meta YAML, sing-box JSON, Xray JSON, SIP008, WireGuard files, QR codes on the screen, drag and drop, `exray://` links |
| Modes | Windows: system proxy, full tunnel (TUN) for every program, or only a local SOCKS5 and HTTP port. Android: VPN for all apps, only some, or all but some; or only the local port |
| Routing | Everything, home country direct, or your own rules by site, address, port and program; advertising blocking; QUIC is off by default, because many servers pass it only in part |
| Tests | Real delay through each server over a kept-alive connection, TCP ping, download speed, connect to the fastest, automatic change when a server stops answering |
| Without TLS | VLESS and Trojan without TLS, also inside JSON configurations: what current Xray versions refuse runs through sing-box or a local relay |
| Subscriptions | Servers grouped by subscription, data and time left, end date, automatic updates, User-Agent choice, downloads directly or through the tunnel |
| On the phone | Quick settings tile, always-on VPN, connecting when the phone starts, speed in the notification, QR codes from the camera or a picture |
| Also | TLS fragment, mux, sharing with phones on your network, live list of connections per program, backup and restore, tray menu, English and Persian, dark and light |

Two cores work together. Xray handles routing, statistics and most protocols. sing-box handles the virtual network card and the protocols Xray does not speak. EXray picks the right one for each server. On Android, hev-socks5-tunnel passes the packets of the VPN to Xray.

![The server list](docs/servers.png)

## Good to know

- **Full tunnel** asks for administrator permission once per start, because Windows requires it to add a network card. The rest of EXray always runs without extra rights.
- **Your Windows proxy is put back.** EXray saves the setting it found and restores it when you disconnect or quit, and at the next start if the computer lost power.
- **Nothing is collected.** EXray contacts your servers and subscriptions, the test addresses you can change in Settings, Cloudflare's trace page for the exit address, and GitHub for updates (which you can turn off).
- **The Android app asks for** the list of installed apps (to choose which ones use the tunnel), the camera (only when you scan), notifications, and to be left out of battery saving. Nothing of that leaves the phone.
- Servers and settings are in `%APPDATA%\EXray`. Passwords in there are not encrypted, so treat backups as private. To carry EXray on a USB stick, put an empty `portable.txt` beside `EXray.exe`.

## Build it yourself

You need Windows and Visual Studio Build Tools 2022 (for the C# compiler). No .NET SDK is required.

```powershell
.\tools\get-deps.ps1          # pinned cores, checked by SHA-256
.\build.ps1 all               # out\EXray-Setup-x.y.z.exe
.\out\EXray.Tests.exe all cores
```

The Android app needs the .NET 10 SDK with the `android` workload and Python; the 32-bit ARM package also needs Go and the Android NDK:

```sh
python3 android/get-deps.py arm64-v8a
dotnet publish android -c Release -r android-arm64
```

The tests start a real server for every protocol and transport, and send traffic through it. GitHub Actions also installs the finished setup, drives the real window, checks the Windows proxy and the TUN card, and uninstalls it again. For Android it installs the package on emulators, drives the app, and checks that other programs come out of the VPN.

The program is C# on .NET Framework 4.8, which is part of Windows, with a WebView2 interface in plain HTML, CSS and JavaScript (`web/`). The Android app (`android/`) shares its engine, protocols and interface.

## Licence

EXray is [MIT licensed](LICENSE). The bundled cores, fonts and data have their own licences, listed in [THIRD-PARTY.md](THIRD-PARTY.md).
