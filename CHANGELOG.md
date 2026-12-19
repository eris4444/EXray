## EXray 1.1.1

- Fixed: sites did not open in the browser with servers without TLS. Browsers try QUIC first, and many servers pass it only in part, so pages waited or failed. Configurations with TLS refuse QUIC themselves, and that setting was lost when EXray handed a server without TLS to sing-box. It is kept now
- QUIC is blocked by default, for every kind of server, and the full tunnel answers at once so browsers go on with TCP without waiting. Turn it off under Routing if your server handles QUIC well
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
