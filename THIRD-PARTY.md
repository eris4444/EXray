# Third-party software and data

EXray itself is MIT licensed. The installer and the Android packages also contain the following separate works. The two
cores are unmodified upstream builds that EXray starts as separate programs (`libxray.so` and `libsingbox.so` on Android).
Xray has no 32-bit ARM build for Android, and the package of
hev-socks5-tunnel needs Android 10, so these are compiled from the unmodified source of their version tags.

| Component | Licence | Source |
| --- | --- | --- |
| Xray-core (`core\xray.exe`) | MPL-2.0 | https://github.com/XTLS/Xray-core |
| sing-box (`core\sing-box.exe`) | GPL-3.0-or-later | https://github.com/SagerNet/sing-box |
| hev-socks5-tunnel (Android, `libhev-socks5-tunnel.so`) | MIT | https://github.com/heiher/hev-socks5-tunnel |
| jsQR (Android, `web/lib/jsqr.js`) | Apache-2.0 | https://github.com/cozmo/jsQR |
| Barlow font (Android, `web/fonts/barlow-*.woff`, reduced to Latin letters) | SIL OFL 1.1, see `OFL-Barlow.txt` beside it | https://github.com/jpt/barlow |
| .NET runtime (Android) | MIT | https://github.com/dotnet/runtime |
| Wintun (inside `sing-box.exe`) | Wintun prebuilt binaries licence | https://www.wintun.net |
| geoip (`core\geoip.dat`, from the Xray package) | CC BY-SA 4.0 | https://github.com/v2fly/geoip |
| domain-list-community (`core\geosite.dat`, from the Xray package) | MIT | https://github.com/v2fly/domain-list-community |
| Microsoft Edge WebView2 SDK (`Microsoft.Web.WebView2.Core.dll`, `WebView2Loader.dll`) | BSD-3-Clause style | https://www.nuget.org/packages/Microsoft.Web.WebView2 |
| Vazirmatn font (`web\fonts\vazirmatn.woff`, reduced to the Persian letters) | SIL OFL 1.1, see `web\fonts\OFL-Vazirmatn.txt` | https://github.com/rastikerdar/vazirmatn |
| Twemoji flags (`web\fonts\flags.woff`, converted to a font) | CC BY 4.0 | https://github.com/jdecked/twemoji |
| Natural Earth country outlines (`web\js\world.js`, simplified) | Public domain | https://www.naturalearthdata.com |

The "Update lists" button downloads newer lists from https://github.com/Loyalsoldier/v2ray-rules-dat (GPL-3.0).

The exact versions of the cores in a release are pinned, with their SHA-256 sums, in `tools\get-deps.ps1` and
`android/get-deps.py`. The
complete corresponding source code of the GPL components is available at the addresses above under the same version tag.

EXray is an independent project. It is not affiliated with or endorsed by Project X, SagerNet, WireGuard LLC or Microsoft.
