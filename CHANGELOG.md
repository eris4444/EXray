## EXray 1.4.1

- Full tunnel on Windows and Linux: browsers with their own secure DNS (Firefox, and Chrome or Edge when it is turned on) could show "The connection was reset" (PR_CONNECT_RESET_ERROR) for Google, Wikipedia and others, while Telegram and the rest worked. With IPv6 off, EXray accepted IPv6 connections and then cut them; now it refuses them at once, and the browser takes IPv4

## EXray 1.4.0

**EXray for Linux.** The same engine, protocols, subscriptions and interface as on Windows, in a GTK window.

```sh
curl -fsSL https://raw.githubusercontent.com/eris4444/EXray/main/install.sh | bash
```

- One line installs or updates it: the newest release for x64 or ARM64, checked against its SHA-256, with the system libraries it needs (apt, dnf, pacman or zypper)
- System proxy for GNOME, KDE and their relatives, put back when you disconnect or quit, and after a crash
- Full tunnel (TUN) for every program, without running EXray as root: only sing-box gets the right to create a network card
- Local port, tray menu, notifications, start with the desktop, `exray://` links, QR codes from the screen (X11) or a picture (Wayland)
- Ubuntu 22.04 and newer and similar systems, WebKitGTK 4.1 or 4.0

Also: the activity list finds the program behind each connection on Linux, and IPv4 addresses written as IPv6 (`::ffff:1.2.3.4`) are treated the same on every system.

## EXray 1.3.0

**A new look for the Android app**, made to be used with one thumb.

- Home: one big round button under the planet. The marks around the planet show the traffic of the last two minutes, second by second
- Choose a server without leaving home: tap it, or pull the drawer up. The fastest server is one tap away, and so are routing and the apps in the tunnel
- Tap the time under "Connected" for everything about the connection: exit address, data, delay, ports
- The first start offers what is needed then: paste a link, scan a QR code
- Subscriptions are cards with a dial of the data that is left
- Settings are a short list with one page per subject. Tapping anywhere on a line flips its switch
- Sheets close when they are pulled down. Connecting answers with a short vibration
- Small phones, phones held sideways and tablets each get a layout that fits
- Fixed: lifting the finger after holding a server could press an entry of the menu that had just opened

Windows: dates and times in Persian use the same digits as the rest of the window.

## EXray 1.2.1

- Windows: the server list on the home page can be made wider or narrower. Drag its edge. From 400 pixels it shows full names and the type of every server, from 560 their addresses too. The width is remembered; double-click the edge for the usual one
- Pointing at a server in that list shows its full name, type and address

## EXray 1.2.0

**EXray for Android.** The same engine, protocols, subscriptions and interface as on Windows, with a layout of its own for the phone.

- VPN for all apps, only the ones you choose, or all but those; or just a local port
- Quick settings tile, always-on VPN, connecting when the phone starts, speed in the notification
- Servers without TLS work, also in complete JSON configurations
- QR codes from the camera or a picture, links opened from the browser, files and the clipboard
- Data and time left of every subscription, real delay and speed tests, automatic change of server
- English and Persian, dark and light, phones and tablets
- Updates itself from GitHub; Android checks the signature
- Packages for 64-bit ARM (nearly every phone), 32-bit ARM and x86-64. Android 7 or newer

Windows: no changes besides shared fixes.

## EXray 1.1.1

- Fixed: sites did not open in the browser with servers without TLS. Browsers try QUIC first, and many servers pass it only in part, so pages waited or failed. Configurations with TLS refuse QUIC themselves, and that setting was lost when EXray handed a server without TLS to sing-box. It is kept now
- QUIC is blocked by default, for every kind of server, so browsers go on with TCP. Turn it off under Routing if your server handles QUIC well
- The full tunnel switches off a proxy that another program left in Windows and puts it back when you disconnect. A proxy that points at a program which has closed in the meantime is not put back

## EXray 1.1.0

- Servers without TLS work in complete JSON configurations too, as Marzban and other panels send them. Current Xray versions refuse VLESS and Trojan without TLS, so EXray runs those through sing-box, and XHTTP and mKCP through a local relay. The same goes for "allow insecure" and Shadowsocks without encryption
- Servers are grouped by subscription on the home page and in the server list. Groups can be closed, tested and updated on their own
- Every subscription shows the data and time it has left, the end date, and says so when there is no limit
- The delay test keeps one connection open and measures the round trip itself, without handshakes
- A button in the title bar switches between English and Persian
- Complete configurations are tested six at a time instead of one by one
- Fixed: TCP ping and "allow insecure" with IPv6 addresses, and long names cut at the wrong end in Persian

## EXray 1.0.0

First release.

- Xray and sing-box in one program: VLESS, VMess, Trojan, Shadowsocks, REALITY, XHTTP, WebSocket, gRPC, HTTPUpgrade, mKCP, Hysteria, Hysteria2, TUIC, AnyTLS, WireGuard, SOCKS, HTTP and complete Xray configurations
- Subscriptions with quota, expiry and automatic updates
- System proxy, full tunnel (TUN) or a plain local port
- Real delay and speed tests, automatic server change, routing by country, site, address or program
- English and Persian, dark and light
