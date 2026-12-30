// Package agent — MCP-сервер: через него ИИ-агенты настраивают Razvilka. Это отдельный процесс с правами пользователя,
// он передаёт службе те же команды, что и окно.
package agent

import (
	"context"
	"errors"
	"fmt"
	"net"
	"os"
	"path/filepath"
	"runtime"
	"slices"
	"strings"
	"sync"
	"time"

	"github.com/modelcontextprotocol/go-sdk/mcp"

	"github.com/1vilka/core/core"
	"razvilka/service/ipc"
	"razvilka/service/netcheck"
	"razvilka/service/vpn"
)

const instructions = `Управление VPN-клиентом Razvilka на этом компьютере. Начинай со status.
Связь самого агента тоже может идти через этот VPN: если выключить его или пустить нужный сайт напрямую, агент может остаться без сети и не сможет вернуть всё обратно. Предупреди об этом человека заранее.`

type State struct {
	Kind       string `json:"kind" jsonschema:"off — выключен, connecting — подключается, on — работает"`
	Text       string `json:"text,omitempty" jsonschema:"что происходит или почему выключился"`
	ServerID   string `json:"serverId,omitempty"`
	ServerName string `json:"serverName,omitempty"`
	Since      string `json:"since,omitempty"`
}

type Server struct {
	ID      string `json:"id"`
	Name    string `json:"name"`
	Details string `json:"details"`
	Delay   int64  `json:"delay,omitempty" jsonschema:"ответ в мс; -1 — не ответил, нет — ещё не замеряли"`
	Instead bool   `json:"replaced,omitempty" jsonschema:"не отвечает, поэтому правила, которые на него ссылаются, пока работают через основной сервер"`
}

type Share struct {
	On      bool   `json:"on" jsonschema:"прокси HTTP и SOCKS для приставки и телевизора в домашней сети; работает, пока включён VPN"`
	Address string `json:"address,omitempty"`
	Port    int    `json:"port"`
	Trouble string `json:"trouble,omitempty"`
}

type Status struct {
	Version       string      `json:"version"`
	State         State       `json:"state"`
	PinnedID      string      `json:"pinnedId" jsonschema:"предпочитаемый сервер; пусто — выбирается сам"`
	Servers       []Server    `json:"servers"`
	RussianDirect bool        `json:"russianDirect" jsonschema:"российские сайты идут мимо VPN"`
	BlockAds      bool        `json:"blockAds" jsonschema:"реклама и слежка заблокированы"`
	Share         Share       `json:"share"`
	DirectApps    []string    `json:"directApps" jsonschema:"программы, которые работают мимо VPN"`
	Sites         []core.Site `json:"sites" jsonschema:"правила для сайтов: direct — мимо VPN, proxy — через VPN, block — заблокирован, иначе — id сервера, через который открывается сайт"`
	Apps          []core.App  `json:"apps" jsonschema:"программы, которые работают через свой сервер: route — его id"`
	TCP           string      `json:"tcp,omitempty" jsonschema:"id сервера для остального TCP; нет — через основной"`
	UDP           string      `json:"udp,omitempty" jsonschema:"id сервера для остального UDP: звонки, игры, часть видео; нет — через основной"`
}

type agent struct {
	dial func(context.Context) (net.Conn, error)
	apps sync.Mutex // список программ меняется целиком: два вызова сразу потеряли бы одно из изменений
}

// Run работает, пока агент не закроет ввод.
func Run(ctx context.Context, version, pipe string) error {
	dial := func(ctx context.Context) (net.Conn, error) { return ipc.Dial(ctx, pipe) }
	return newServer(version, dial).Run(ctx, &mcp.StdioTransport{})
}

type none struct{}

func newServer(version string, dial func(context.Context) (net.Conn, error)) *mcp.Server {
	a := &agent{dial: dial}
	s := mcp.NewServer(&mcp.Implementation{Name: "razvilka", Title: "Razvilka", Version: version}, &mcp.ServerOptions{Instructions: instructions})

	add(s, "status", reads, "Состояние VPN, серверы, правила для сайтов и программ",
		func(ctx context.Context, _ none) (Status, error) { return a.status(ctx) })
	add(s, "turn_on", changes, "Включить VPN и дождаться подключения", a.turnOn)
	add(s, "turn_off", breaks, "Выключить VPN. Агент может остаться без сети, если выходит в неё через VPN: сначала спроси человека",
		func(ctx context.Context, _ none) (Status, error) { return a.change(ctx, "off", nil) })
	add(s, "choose_server", changes, "Выбрать предпочитаемый сервер. Если он не отвечает, Razvilka временно возьмёт другой", a.chooseServer)
	add(s, "refresh_servers", changes, "Заново измерить ответ серверов. Свежие замеры появятся в status через несколько секунд",
		func(ctx context.Context, _ none) (Status, error) { return a.change(ctx, "refresh", nil) })
	add(s, "set_site_rule", breaks, "Добавить, изменить или убрать правило для сайтов. Оно важнее списка российских сайтов и программ, точное правило важнее общего", a.setSiteRule)
	add(s, "set_russian_direct", changes, "Пускать ли российские сайты мимо VPN",
		func(ctx context.Context, in struct {
			Enabled bool `json:"enabled" jsonschema:"true — напрямую, false — через VPN"`
		}) (Status, error) {
			return a.change(ctx, "russianDirect", in)
		})
	add(s, "set_block_ads", changes, "Блокировать ли рекламу и слежку по готовому списку. Если из-за этого сломался сайт, можно вернуть один адрес: set_site_rule с proxy",
		func(ctx context.Context, in struct {
			Enabled bool `json:"enabled"`
		}) (Status, error) {
			return a.change(ctx, "blockAds", in)
		})
	add(s, "set_share", changes, "Раздавать ли VPN приставке, телевизору и телефонам в домашней сети через прокси. Пароля нет, поэтому в чужой сети включать нельзя. Адрес и порт для настройки — в status, share",
		func(ctx context.Context, in struct {
			Enabled bool `json:"enabled"`
		}) (Status, error) {
			return a.change(ctx, "share", in)
		})
	add(s, "set_direct_app", changes, "Пустить программу мимо VPN или вернуть её в VPN. Обычно правило действует на всю папку программы", a.setDirectApp)
	add(s, "set_app_route", changes, "Через какой сервер работает программа. Можно одну программу пустить через один сервер, другую — через другой. Правила для сайтов важнее. Если сервер не отвечает, программа временно работает через основной", a.setAppRoute)
	add(s, "set_rest_route", changes, "Через какой сервер идёт остальной трафик TCP или UDP, для которого нет своих правил", a.setRestRoute)
	add(s, "add_links", changes, "Добавить серверы: ссылки VLESS, VMess, Trojan, Shadowsocks, Hysteria2, TUIC и AnyTLS, ключи vpn:// или файлы .conf из Amnezia (AmneziaWG, WireGuard). В ссылке есть ключ доступа: бери только те, что дал человек, и не повторяй их в ответе",
		func(ctx context.Context, in struct {
			Links []string `json:"links" jsonschema:"ссылка, ключ или содержимое файла .conf целиком"`
		}) (Status, error) {
			return a.change(ctx, "addLinks", address(in.Links))
		})
	add(s, "remove_link", breaks, "Удалить сервер. Вернуть его можно только по исходной ссылке, агенту Razvilka её не показывает", a.removeLink)
	add(s, "diagnose", breaks, "«Не работает?»: проверить интернет и серверы. Включённый VPN при этом переподключается, соединения рвутся. Занимает до минуты",
		func(ctx context.Context, _ none) (d vpn.Diagnosis, err error) {
			return d, a.ask(ctx, "diagnose", nil, &d)
		})
	add(s, "traffic", reads, "Расход трафика через VPN и напрямую за сегодня и за 30 дней, в байтах, сколько раз заблокирована реклама (ads), расход по дням и по серверам",
		func(ctx context.Context, _ none) (r vpn.Report, err error) { return r, a.ask(ctx, "traffic", nil, &r) })
	add(s, "check_address", reads, "Каким сайты видят компьютер: IP, место и провайдер, напрямую и через VPN",
		func(ctx context.Context, _ none) (l look, err error) { return l, a.ask(ctx, "look", nil, &l) })
	add(s, "speed_test", changes, "Измерить скорость, Мбит/с. Занимает около 15 секунд и тратит десятки мегабайт трафика",
		func(ctx context.Context, _ none) (v speed, err error) { return v, a.ask(ctx, "speed", nil, &v) })
	add(s, "check_update", changes, "Проверить, есть ли новая версия Razvilka. Найденная скачается сама, но установить её может только человек: в окне Razvilka, раздел «Обновления»",
		func(ctx context.Context, _ none) (v versions, err error) {
			return v, a.ask(ctx, "checkUpdate", nil, &v)
		})
	return s
}

type versions struct {
	Current string `json:"current"`
	Found   string `json:"found" jsonschema:"новая версия; пусто — стоит последняя"`
}

type look struct {
	Direct *netcheck.SeenAs `json:"direct,omitempty"`
	VPN    *netcheck.SeenAs `json:"vpn,omitempty" jsonschema:"нет, если VPN не включён"`
}

type speed struct {
	Down float64 `json:"down"`
	Up   float64 `json:"up"`
}

// Подсказки агенту, о чём спрашивать человека.
type effect int

const (
	reads   effect = iota // ничего не меняет
	changes               // меняет, но легко вернуть
	breaks                // может оборвать связь или стереть нужное
)

func add[In, Out any](s *mcp.Server, name string, does effect, description string, do func(context.Context, In) (Out, error)) {
	destructive := does == breaks
	mcp.AddTool(s, &mcp.Tool{Name: name, Description: description,
		Annotations: &mcp.ToolAnnotations{ReadOnlyHint: does == reads, DestructiveHint: &destructive}},
		func(ctx context.Context, _ *mcp.CallToolRequest, in In) (*mcp.CallToolResult, Out, error) {
			out, err := do(ctx, in)
			return nil, out, err
		})
}

func (a *agent) ask(ctx context.Context, do string, args, result any) error {
	conn, err := a.dial(ctx)
	if errors.Is(err, os.ErrPermission) {
		return errors.New("Служба Razvilka не принимает команды от этого пользователя")
	}
	if err != nil {
		return errors.New("Служба Razvilka не запущена. Перезагрузите компьютер")
	}
	return ipc.Ask(ctx, conn, do, args, result)
}

func (a *agent) status(ctx context.Context) (Status, error) {
	var got Status
	err := a.ask(ctx, "", nil, &got)
	return got, err
}

const (
	settleStart = 300 * time.Millisecond
	settleStep  = 500 * time.Millisecond
	settleLimit = 25 * time.Second
)

// change выполняет команду и ждёт, пока включённый VPN под неё подстроится.
func (a *agent) change(ctx context.Context, do string, args any) (Status, error) {
	if err := a.ask(ctx, do, args, nil); err != nil {
		return Status{}, err
	}
	deadline := time.Now().Add(settleLimit)
	for pause := settleStart; ; pause = settleStep {
		select {
		case <-time.After(pause):
		case <-ctx.Done():
			return Status{}, ctx.Err()
		}
		status, err := a.status(ctx)
		if err != nil || status.State.Kind != string(vpn.Connecting) || time.Now().After(deadline) {
			return status, err
		}
	}
}

func (a *agent) turnOn(ctx context.Context, _ none) (Status, error) {
	status, err := a.status(ctx)
	if err != nil {
		return status, err
	}
	// Служба в этом случае молча ничего не делает
	if len(status.Servers) == 0 {
		return status, errors.New("Подключаться не к чему: добавьте ссылку, ключ или файл .conf")
	}
	return a.change(ctx, "on", nil)
}

type serverID struct {
	ID string `json:"id" jsonschema:"id сервера из status"`
}

func (a *agent) chooseServer(ctx context.Context, in struct {
	ID string `json:"id" jsonschema:"id сервера из status; пустая строка — выбирать автоматически"`
}) (Status, error) {
	if in.ID != "" {
		if err := a.known(ctx, in.ID); err != nil {
			return Status{}, err
		}
	}
	return a.change(ctx, "pin", in)
}

func (a *agent) removeLink(ctx context.Context, in serverID) (Status, error) {
	if err := a.known(ctx, in.ID); err != nil {
		return Status{}, err
	}
	return a.change(ctx, "removeLink", in)
}

// known: сама служба id не проверяет, окно ошибиться не может, а агент может.
func (a *agent) known(ctx context.Context, id string) error {
	status, err := a.status(ctx)
	if err != nil {
		return err
	}
	for _, server := range status.Servers {
		if server.ID == id {
			return nil
		}
	}
	return fmt.Errorf("Нет сервера с id %q, список есть в status", id)
}

// address — несколько значений одной командой: служба ждёт их по одному в строке.
func address(lines []string) map[string]string {
	return map[string]string{"address": strings.Join(lines, "\n")}
}

func (a *agent) setSiteRule(ctx context.Context, in struct {
	Addresses []string `json:"addresses" jsonschema:"site.ru — вместе с поддоменами, IP, сеть 10.0.0.0/8, full:site.ru — только он сам, keyword:слово, regexp:выражение"`
	Route     string   `json:"route" jsonschema:"direct — мимо VPN, proxy — через VPN, block — заблокировать, remove — убрать правило, иначе — id сервера из status, через который открывать"`
}) (Status, error) {
	args := address(in.Addresses)
	switch {
	case core.ValidRoute(in.Route):
		args["route"] = in.Route
	case in.Route != "remove": // пустой route служба понимает как удаление, опечатка стереть правило не должна
		if in.Route == "" || a.known(ctx, in.Route) != nil {
			return Status{}, errors.New("route: direct, proxy, block, remove или id сервера из status")
		}
		args["route"] = in.Route
	}
	return a.change(ctx, "site", args)
}

func (a *agent) setDirectApp(ctx context.Context, in struct {
	Path   string `json:"path" jsonschema:"полный путь к исполняемому файлу"`
	Direct bool   `json:"direct" jsonschema:"true — мимо VPN, false — через VPN"`
}) (Status, error) {
	path := filepath.Clean(in.Path)
	if !filepath.IsAbs(path) {
		return Status{}, errors.New("Нужен полный путь к программе")
	}
	if in.Direct {
		if info, err := os.Stat(path); err != nil || !info.Mode().IsRegular() {
			return Status{}, errors.New("Нет такой программы: " + path)
		}
	}
	real := path
	if runtime.GOOS != "windows" { // мимо VPN программу узнают по настоящему файлу, а не по ссылке из /usr/bin
		if target, err := filepath.EvalSymlinks(path); err == nil {
			real = target
		}
	}
	a.apps.Lock()
	defer a.apps.Unlock()
	status, err := a.status(ctx)
	if err != nil {
		return status, err
	}
	apps := slices.DeleteFunc(append([]string{}, status.DirectApps...), func(x string) bool { return samePath(x, path) || samePath(x, real) })
	if in.Direct {
		apps = append(apps, real)
	}
	return a.change(ctx, "directApps", map[string]any{"apps": apps})
}

func (a *agent) setAppRoute(ctx context.Context, in struct {
	Path  string `json:"path" jsonschema:"полный путь к исполняемому файлу"`
	Route string `json:"route" jsonschema:"id сервера из status, direct — мимо VPN, main — как все, через основной сервер"`
}) (Status, error) {
	path := filepath.Clean(in.Path)
	if !filepath.IsAbs(path) {
		return Status{}, errors.New("Нужен полный путь к программе")
	}
	switch in.Route {
	case "main":
		return a.change(ctx, "app", map[string]string{"address": path, "route": ""})
	case "direct":
	default:
		if err := a.known(ctx, in.Route); err != nil {
			return Status{}, err
		}
	}
	if info, err := os.Stat(path); err != nil || !info.Mode().IsRegular() {
		return Status{}, errors.New("Нет такой программы: " + path)
	}
	if runtime.GOOS != "windows" {
		if target, err := filepath.EvalSymlinks(path); err == nil {
			path = target
		}
	}
	return a.change(ctx, "app", map[string]string{"address": path, "route": in.Route})
}

func (a *agent) setRestRoute(ctx context.Context, in struct {
	Network string `json:"network" jsonschema:"tcp — сайты и большинство программ, udp — звонки, игры, часть видео"`
	Route   string `json:"route" jsonschema:"id сервера из status, main — через основной сервер"`
}) (Status, error) {
	if in.Network != "tcp" && in.Network != "udp" {
		return Status{}, errors.New("network: tcp или udp")
	}
	if in.Route == "main" {
		in.Route = ""
	} else if err := a.known(ctx, in.Route); err != nil {
		return Status{}, err
	}
	return a.change(ctx, "rest", map[string]string{"method": in.Network, "route": in.Route})
}

func samePath(a, b string) bool {
	return a == b || runtime.GOOS == "windows" && strings.EqualFold(a, b)
}
