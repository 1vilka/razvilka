# Razvilka

[Русский](README.md) | **English**

A VPN client for Windows, Linux and macOS: one button outside, a fork in the road inside ("razvilka" is Russian for exactly that).
Discord through Amnezia, calls through another server, everything else through Reality.
For phones and TVs, see [Razvilka for Android](https://github.com/1vilka/android). The interface is in Russian only for now.

![Main screen](docs/home.png)

- **Connections:** VLESS (raw, ws, xhttp, grpc, httpupgrade; Reality, TLS), VMess, Trojan, Shadowsocks (including 2022), Hysteria2, TUIC v5, AnyTLS, AmneziaWG up to 2.0, and WireGuard. Add them with a link, a `vpn://` key or a `.conf` file. The server certificate is always verified: a self-signed one needs its fingerprint in the link (`pinSHA256` or `pcs`).
- **Different traffic through different servers:** a site, an app, the remaining TCP and the remaining UDP can each use their own. If a server from a rule stops responding, its traffic temporarily goes through the main one, but never around the VPN.
- **Picks the server itself** using a real request rather than a ping, and switches on failure without dropping the tunnel.
- **Russian sites go directly**, ads and trackers are blocked and counted, and you can add your own rules for sites and apps.
- **VPN sharing** with a console and phones at home, an address and speed check, traffic usage by day and by server, and a self-check for when something does not work.
- **AI agents** can control the VPN over MCP: `razvilka-service mcp`. They never see your links or keys.
- No accounts and no analytics: the app only talks to your servers, to GitHub for updates, and to a few sites to check the connection.

## Installation

Installers are in the [releases](https://github.com/1vilka/razvilka/releases/latest). You need Windows 10 or 11, Ubuntu, Debian, Fedora, Arch, or macOS 12 or later.
Windows and macOS will warn about an unknown publisher: the project has no paid certificate. On a Mac, after the refusal open System Settings →
Privacy & Security and allow the installation. The app has not been tested on Apple silicon Macs yet.

## Building

The core lives in a separate repository, which must sit next to this one under exactly this folder name:

```bash
git clone https://github.com/1vilka/core razvilka-core
git clone https://github.com/1vilka/razvilka
cd razvilka/service && go test ./...
```

Windows installer: `powershell -File build.ps1 -Version 1.0.0` (Go, .NET SDK, Inno Setup). For Linux and macOS, run `./build-unix.sh 1.0.0`
and `./build-macos.sh 1.0.0` after it; Docker is required. Installers are signed with a key from `keys/`. For your own build, create your own key:
run `go run ./tools/sign -new ../keys/update.key` in `service/` and put the printed public key into `update/signature.go`.

## License

[GPL-3.0](LICENSE). The [Inter](licenses/inter.txt) and [Unbounded](licenses/unbounded.txt) fonts are under SIL OFL 1.1.
