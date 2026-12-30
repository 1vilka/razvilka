package main

import (
	"context"
	"encoding/json"
	"errors"
	"path/filepath"
	"slices"
	"time"

	"github.com/1vilka/core/core"
	"razvilka/service/ipc"
	"razvilka/service/netcheck"
	"razvilka/service/update"
	"razvilka/service/vpn"
)

type app struct {
	manager *vpn.Manager
	updater *update.Updater
	server  *ipc.Server
	tun     bool
}

func newApp(dataDir string, tun bool) *app {
	a := &app{server: &ipc.Server{}, tun: tun}
	a.manager = &vpn.Manager{
		Store:   vpn.OpenStore(filepath.Join(dataDir, "razvilka.json")),
		Traffic: vpn.OpenTraffic(filepath.Join(dataDir, "traffic.json")),
		Online:  online,
		Start: func(o core.Options) (vpn.Engine, error) {
			o.Tun = o.Tun && tun
			if o.Tun {
				return startTunnel(o)
			}
			return core.Start(o)
		},
		OnChange: a.server.Changed,
	}
	a.manager.Init()
	a.updater = &update.Updater{
		Dir: filepath.Join(dataDir, "update"), Version: version, FileName: installerName, Run: runInstaller, OnChange: a.server.Changed,
	}
	a.server.Handle = a.handle
	a.server.Status = a.status
	return a
}

type serverView struct {
	ID      string `json:"id"`
	Name    string `json:"name"`
	Details string `json:"details"`
	Delay   int64  `json:"delay,omitempty"`    // мс; -1 — не ответил, 0 — ещё не замеряли
	Code    bool   `json:"code,omitempty"`     // можно показать QR-код
	Instead bool   `json:"replaced,omitempty"` // не отвечает: правила, которые на него ссылаются, пока работают через основной
}

// status уходит в окно, поэтому ссылок в нём нет.
func (a *app) status() any {
	saved, delays, replaced := a.manager.Store.Get(), a.manager.Delays(), a.manager.Replaced()
	servers := []serverView{}
	for _, s := range saved.Servers {
		servers = append(servers, serverView{s.ID, s.Name, s.Details, delays[s.ID], vpn.HasCode(s), replaced[s.ID]})
	}
	status := map[string]any{
		"version": version, "state": a.manager.State(), "servers": servers, "pinnedId": saved.PinnedID,
		"russianDirect": !saved.ForeignAll, "blockAds": saved.BlockAds, "share": a.share(), "directApps": append([]string{}, saved.DirectApps...),
		"sites": append([]core.Site{}, saved.Sites...), "apps": append([]core.App{}, saved.Apps...), "tcp": saved.TCP, "udp": saved.UDP,
	}
	if state := a.updater.State(); state != nil {
		status["update"] = state
	}
	return status
}

func (a *app) handle(client *ipc.Client, request ipc.Request) (any, error) {
	var args struct {
		ID             string
		Enabled        bool
		Apps           []string
		Address, Route string
		Method         string
	}
	if len(request.Args) > 0 {
		if err := json.Unmarshal(request.Args, &args); err != nil {
			return nil, errors.New("Непонятный запрос")
		}
	}
	ctx, cancel := context.WithCancel(context.Background())
	defer cancel()
	go func() {
		select {
		case <-client.Done:
			cancel()
		case <-ctx.Done():
		}
	}()

	switch request.Do {
	case "on":
		a.manager.TurnOn(true)
	case "off":
		a.manager.TurnOff(false)
	case "refresh": // замеры: при открытии окна и по просьбе пользователя
		go a.manager.MeasureAll()
		go a.updater.Check(context.Background())
	case "pin":
		a.manager.Change(func(s *vpn.Saved) { s.PinnedID = args.ID })
	case "russianDirect":
		a.manager.Change(func(s *vpn.Saved) { s.ForeignAll = !args.Enabled })
	case "blockAds":
		a.manager.Change(func(s *vpn.Saved) { s.BlockAds = args.Enabled })
	case "share":
		if a.tun { // без установки сеть компьютера не меняем
			openFirewall(args.Enabled)
		}
		a.manager.Change(func(s *vpn.Saved) { s.Share = args.Enabled })
	case "directApps":
		for _, path := range args.Apps {
			if !filepath.IsAbs(path) {
				return nil, errors.New("Непонятный путь к программе")
			}
		}
		a.manager.SetDirectApps(args.Apps)
	case "app": // как работает программа: без route — как все, direct или id сервера
		if !filepath.IsAbs(args.Address) || args.Route != "direct" && !a.validServer(args.Route) {
			return nil, errors.New("Непонятный запрос")
		}
		a.manager.SetApp(args.Address, args.Route)
	case "rest": // через какой сервер идёт остальное; без route — через основной
		if args.Method != "tcp" && args.Method != "udp" || !a.validServer(args.Route) {
			return nil, errors.New("Непонятный запрос")
		}
		a.manager.Change(func(s *vpn.Saved) {
			if args.Method == "tcp" {
				s.TCP = args.Route
			} else {
				s.UDP = args.Route
			}
		})
	case "addLinks":
		return nil, a.manager.AddLinks(args.Address)
	case "linkCode": // единственный ответ, где окно видит ссылку
		return a.manager.LinkCode(args.ID)
	case "removeLink":
		a.manager.RemoveLink(args.ID)
	case "site": // добавить или изменить; без route — удалить
		return nil, a.setSite(args.Address, args.Route)
	case "update":
		return nil, a.updater.Install(context.Background()) // окно может закрыться, а загрузка нет
	case "checkUpdate":
		found, err := a.updater.CheckNow(ctx)
		if err != nil {
			return nil, err
		}
		return map[string]string{"current": version, "found": found}, nil
	case "diagnose":
		return a.manager.Diagnose(ctx), nil
	case "traffic":
		return a.manager.TrafficReport(), nil
	case "look":
		return a.look(ctx)
	case "speed":
		return a.speed(ctx, func(kind string, value float64) {
			client.Send(map[string]any{"id": request.ID, "progress": map[string]any{"kind": kind, "speed": value}})
		})
	default:
		return nil, errors.New("Непонятный запрос")
	}
	return nil, nil
}

// validServer — есть ли такой сервер; пусто — «не выбран», это тоже можно.
func (a *app) validServer(id string) bool {
	return id == "" || slices.ContainsFunc(a.manager.Store.Get().Servers, func(s vpn.Server) bool { return s.ID == id })
}

func (a *app) setSite(text, route string) error {
	if !core.ValidRoute(route) && !a.validServer(route) {
		return errors.New("Непонятный запрос")
	}
	addresses, err := core.ParseSites(text)
	if err != nil {
		return err
	}
	a.manager.Change(func(s *vpn.Saved) {
		sites := slices.Clone(s.Sites)
		for _, address := range addresses {
			site := core.Site{Address: address, Route: route}
			i := slices.IndexFunc(sites, func(x core.Site) bool { return x.Address == address })
			switch {
			case i >= 0 && route == "":
				sites = slices.Delete(sites, i, i+1)
			case i >= 0:
				sites[i] = site
			case route != "":
				sites = append(sites, site)
			}
		}
		s.Sites = sites
	})
	return nil
}

// look показывает оба адреса: обычный и через VPN, если он включён.
func (a *app) look(ctx context.Context) (any, error) {
	engine, err := a.manager.Engine()
	if err != nil {
		return nil, err
	}
	ask := func(server *vpn.Server) chan *netcheck.SeenAs {
		answer := make(chan *netcheck.SeenAs, 1)
		go func() {
			defer close(answer)
			client, err := engine.Client(nil)
			if server != nil {
				client, err = engine.Client(server.Link())
			}
			if err == nil {
				answer <- netcheck.Look(ctx, client)
				client.CloseIdleConnections()
			}
		}()
		return answer
	}
	result := map[string]*netcheck.SeenAs{}
	direct := ask(nil)
	if server := a.active(); server != nil {
		result["vpn"] = <-ask(server)
	}
	result["direct"] = <-direct
	return result, nil
}

func (a *app) speed(ctx context.Context, progress func(string, float64)) (any, error) {
	engine, err := a.manager.Engine()
	if err != nil {
		return nil, err
	}
	client, err := engine.Client(nil)
	if server := a.active(); server != nil {
		client, err = engine.Client(server.Link())
	}
	if err != nil {
		return nil, err
	}
	defer client.CloseIdleConnections()
	down := netcheck.Download(ctx, client, func(v float64) { progress("down", v) })
	up := netcheck.Upload(ctx, client, func(v float64) { progress("up", v) })
	if down == 0 && up == 0 {
		return nil, errors.New("Не удалось измерить скорость. Попробуйте ещё раз")
	}
	return map[string]float64{"down": down, "up": up}, nil
}

func (a *app) active() *vpn.Server {
	state := a.manager.State()
	if state.Kind != vpn.On {
		return nil
	}
	for _, server := range a.manager.Store.Get().Servers {
		if server.ID == state.ServerID {
			return &server
		}
	}
	return nil
}

const stopTimeout = 10 * time.Second
