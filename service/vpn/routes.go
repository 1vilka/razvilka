package vpn

import (
	"context"
	"log"
	"maps"
	"slices"
	"strings"
	"sync"
	"time"

	"github.com/1vilka/core/core"
)

// options — всё, что пользователь выбрал про маршруты, в том виде, какой нужен ядру.
func (s Saved) options() core.Options {
	o := core.Options{Tun: true, RussianDirect: !s.ForeignAll, DirectApps: programFolders(s.DirectApps), Sites: s.Sites, BlockAds: s.BlockAds, TCP: s.TCP, UDP: s.UDP}
	for _, app := range s.Apps {
		o.Apps = append(o.Apps, core.App{Path: programFolders([]string{app.Path})[0], Route: app.Route})
	}
	return o
}

// Replaced — серверы из правил, которые не отвечают: их трафик временно идёт через основной.
func (m *Manager) Replaced() map[string]bool {
	m.mu.Lock()
	defer m.mu.Unlock()
	return maps.Clone(m.replaced)
}

// applyRoutes раздаёт ядру серверы, на которые ссылаются правила. Вызывать можно сколько угодно раз: пока ничего не
// изменилось, соединения не рвутся.
func (m *Manager) applyRoutes(tunnel Engine) {
	m.routesMu.Lock()
	defer m.routesMu.Unlock()
	replaced := m.Replaced()
	servers := m.candidates()
	for _, id := range m.Store.Get().options().Routes() {
		i := slices.IndexFunc(servers, func(x Server) bool { return x.ID == id })
		var err error
		if i < 0 || replaced[id] {
			err = tunnel.Route(id, nil)
		} else {
			err = tunnel.Route(id, servers[i].Link())
		}
		if err != nil {
			log.Println("Правило не применилось:", id, err)
		}
	}
}

// watchRoutes проверяет серверы из правил, пока VPN включён. Основной сервер проверяет session.watch.
func (m *Manager) watchRoutes(ctx context.Context) {
	type health struct {
		checked  time.Time
		received int64
		failures int
	}
	known := map[string]*health{}
	defer m.replace(func(replaced map[string]bool) { clear(replaced) })
	for ; ctx.Err() == nil; pause(ctx, m.Timings.Tick) {
		m.mu.Lock()
		tunnel := m.tunnel
		m.mu.Unlock()
		if tunnel == nil || !m.Online() {
			continue
		}
		routes := m.Store.Get().options().Routes()
		maps.DeleteFunc(known, func(id string, _ *health) bool { return !slices.Contains(routes, id) })
		m.replace(func(replaced map[string]bool) {
			maps.DeleteFunc(replaced, func(id string, _ bool) bool { return !slices.Contains(routes, id) })
		})
		replaced := m.Replaced()
		var checks sync.WaitGroup
		for _, server := range m.candidates() {
			if !slices.Contains(routes, server.ID) {
				continue
			}
			h := known[server.ID]
			if h == nil {
				h = &health{}
				known[server.ID] = h
			}
			// После первой неудачи не ждём: одна — ещё не поломка, а две подряд — уже да
			if h.failures != 1 && time.Since(h.checked) < m.Timings.RouteCheck {
				continue
			}
			received := tunnel.RouteReceived(server.ID)
			flowing := received != h.received && !replaced[server.ID]
			h.received, h.checked = received, time.Now()
			if flowing {
				h.failures = 0
				continue
			}
			checks.Go(func() {
				if m.answers(ctx, tunnel, server) {
					h.failures = 0
				} else {
					h.failures++
				}
			})
		}
		checks.Wait()
		if ctx.Err() != nil || !m.Online() {
			continue // сети нет: сервер ни при чём
		}
		changed := m.replace(func(replaced map[string]bool) {
			for id, h := range known {
				if h.failures == 0 {
					delete(replaced, id)
				} else if h.failures > 1 {
					replaced[id] = true
				}
			}
		})
		if changed {
			m.mu.Lock()
			current := m.tunnel
			m.mu.Unlock()
			if current == tunnel {
				m.applyRoutes(tunnel)
			}
		}
	}
}

// answers — открывается ли через сервер хоть один проверочный адрес.
func (m *Manager) answers(ctx context.Context, tunnel Engine, server Server) bool {
	ctx, cancel := context.WithTimeout(ctx, m.Timings.CheckTimeout)
	defer cancel()
	answers := make(chan int64, len(m.CheckURLs))
	for _, url := range m.CheckURLs {
		go func() {
			took, err := tunnel.Measure(ctx, server.Link(), url)
			if err != nil {
				answers <- dead
				return
			}
			answers <- max(took.Milliseconds(), 1)
		}()
	}
	delay := int64(dead)
	for range m.CheckURLs {
		if delay = <-answers; delay != dead {
			break
		}
	}
	if ctx.Err() == nil || delay != dead || m.Online() {
		m.mu.Lock()
		m.delays[server.ID] = delay
		m.mu.Unlock()
		m.notify()
	}
	return delay != dead
}

// replace меняет список замещённых серверов; true — он стал другим.
func (m *Manager) replace(change func(map[string]bool)) bool {
	m.mu.Lock()
	next := maps.Clone(m.replaced)
	if next == nil {
		next = map[string]bool{}
	}
	change(next)
	changed := !maps.Equal(m.replaced, next)
	m.replaced = next
	m.mu.Unlock()
	if changed {
		m.notify()
	}
	return changed
}

// SetApp выбирает, как работает программа: route пустой — как все, direct — мимо VPN, иначе — id сервера.
func (m *Manager) SetApp(path, route string) {
	other := func(x string) bool { return !samePath(x, path) }
	m.Change(func(s *Saved) {
		var direct []string
		for _, x := range s.DirectApps {
			if other(x) {
				direct = append(direct, x)
			}
		}
		var apps []core.App
		for _, x := range s.Apps {
			if other(x.Path) {
				apps = append(apps, x)
			}
		}
		if route == "direct" {
			direct = append(direct, path)
		} else if route != "" {
			apps = append(apps, core.App{Path: path, Route: route})
		}
		s.DirectApps, s.Apps = direct, apps
	})
}

// SetDirectApps меняет весь список программ мимо VPN; своё подключение у них пропадает.
func (m *Manager) SetDirectApps(paths []string) {
	m.Change(func(s *Saved) {
		s.DirectApps = paths
		s.Apps = slices.DeleteFunc(slices.Clone(s.Apps), func(x core.App) bool {
			return slices.ContainsFunc(paths, func(path string) bool { return samePath(path, x.Path) })
		})
	})
}

func samePath(a, b string) bool { return a == b || caseless && strings.EqualFold(a, b) }

// forget убирает сервер из правил: сайты остаются «через VPN», остальное — как у всех.
func (s *Saved) forget(id string) {
	s.Sites = slices.Clone(s.Sites)
	for i := range s.Sites {
		if s.Sites[i].Route == id {
			s.Sites[i].Route = "proxy"
		}
	}
	s.Apps = slices.DeleteFunc(slices.Clone(s.Apps), func(x core.App) bool { return x.Route == id })
	if s.TCP == id {
		s.TCP = ""
	}
	if s.UDP == id {
		s.UDP = ""
	}
}
