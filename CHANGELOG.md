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
