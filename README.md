# Razvilka

**Русский** | [English](README.en.md)

VPN-клиент для Windows, Linux и macOS: одна кнопка, а внутри — развилка. Discord через Amnezia, звонки через один сервер, остальное через Reality.
Версия для телефона и телевизора: [Razvilka для Android](https://github.com/1vilka/android).

![Главный экран](docs/home.png)

- **Подключения:** VLESS (raw, ws, xhttp, grpc, httpupgrade; Reality, TLS), AmneziaWG до версии 2.0 и WireGuard. Ссылкой `vless://`, ключом `vpn://` или файлом `.conf`.
- **Разный трафик через разные серверы:** сайт, программа, остальной TCP и остальной UDP — каждый через свой. Сервер из правила не отвечает — трафик временно идёт через основной, но не мимо VPN.
- **Сам выбирает сервер** настоящим запросом, а не пингом, и меняет его при сбое, не разрывая туннель.
- **Российские сайты напрямую**, блокировка рекламы и слежки со счётчиком, свои правила для сайтов и программ.
- **Раздача VPN** приставке и телефонам дома, проверка адреса и скорости, расход трафика по дням, «Не работает?» с самопроверкой.
- **ИИ-агенты** управляют VPN по MCP: `razvilka-service mcp`. Ссылок и ключей они не видят.
- Никаких аккаунтов и статистики: программа ходит только на ваши серверы, на GitHub за обновлениями и на сайты для проверки связи.

## Установка

Установщики — в [выпусках](https://github.com/1vilka/razvilka/releases/latest). Нужны Windows 10 или 11, Ubuntu, Debian, Fedora, Arch либо macOS 12 и новее.
На Windows и macOS система предупредит о неизвестном издателе: платного сертификата у проекта нет. На Mac после отказа откройте «Системные настройки» →
«Конфиденциальность и безопасность» и разрешите установку. На Mac с процессором Apple программу ещё не проверяли.

## Сборка

Ядро лежит в отдельном репозитории, рядом с этим и именно под таким именем папки:

```bash
git clone https://github.com/1vilka/core razvilka-core
git clone https://github.com/1vilka/razvilka
cd razvilka/service && go test ./...
```

Установщик для Windows: `powershell -File build.ps1 -Version 1.0.0` (Go, .NET SDK, Inno Setup). Для Linux и macOS после него — `./build-unix.sh 1.0.0`
и `./build-macos.sh 1.0.0`, нужен Docker. Установщики подписываются ключом из `keys/`, для своей сборки создайте свой:
`go run ./tools/sign -new ../keys/update.key` в `service/`, а напечатанный публичный ключ впишите в `update/signature.go`.

## Лицензия

[GPL-3.0](LICENSE). Шрифты [Inter](licenses/inter.txt) и [Unbounded](licenses/unbounded.txt) — SIL OFL 1.1.
