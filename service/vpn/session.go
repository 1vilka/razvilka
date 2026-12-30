package vpn

import (
	"context"
	"fmt"
	"log"
	"reflect"
	"slices"
	"time"

	"github.com/1vilka/core/core"
)

// session — один период от включения до выключения.
type session struct {
	*Manager
	options core.Options // с чем поднят туннель
	active  *Server
	lastID  string
	sharing bool
	since   time.Time
	trouble string // почему не поднялся туннель; пусто — дело не в нём
}

// run держит связь, пока не отменят. Возвращает причину, если продолжать бесполезно.
func (m *Manager) run(ctx context.Context, byUser bool) string {
	s := &session{Manager: m}
	for ctx.Err() == nil {
		m.mu.Lock()
		changed := m.changed
		m.mu.Unlock()
		// Настройки сменились — текущий круг бросаем и начинаем с новыми
		round, cancel := context.WithCancel(ctx)
		go func() {
			select {
			case <-changed:
				cancel()
			case <-round.Done():
			}
		}()
		reason := s.hold(round, byUser)
		cancel()
		if reason != "" {
			return reason
		}
	}
	return ""
}

func (s *session) hold(ctx context.Context, byUser bool) string {
	saved := s.Store.Get()
	s.sharing = saved.Share
	options := saved.options()
	retry := 0
	suspect := false // туннель есть, но проверка не прошла
	for ctx.Err() == nil {
		if suspect && s.recovered(ctx) {
			suspect = false
		} else {
			s.trouble = ""
			server := s.choose(ctx, saved.PinnedID, suspect || retry > 0)
			if ctx.Err() != nil {
				return ""
			}
			if server == nil || !s.activate(*server, options) {
				// Туннель не опускаем: связь может вернуться сама, а трафик не должен утечь
				suspect = s.active != nil
				reason := s.hopeless()
				if reason != "" && s.tunnel == nil && byUser {
					return reason
				}
				if reason == "" {
					reason = "Нет связи, пробуем снова"
					if s.trouble != "" {
						reason = s.trouble
					}
				}
				s.setState(State{Kind: Connecting, Text: reason})
				retry++
				s.sleep(ctx, min(time.Duration(retry)*s.Timings.RetryStep, s.Timings.RetryMax))
				continue
			}
		}
		retry = 0
		s.show()
		suspect = !s.watch(ctx)
	}
	return ""
}

// hopeless — почему повторять бесполезно; пусто — серверы есть, надо пробовать.
func (s *session) hopeless() string {
	saved := s.Store.Get()
	if len(saved.Servers) == 0 {
		return "Добавьте подключение, чтобы включить VPN"
	}
	if len(s.candidates()) == 0 {
		return "Подключения повреждены. Удалите их и добавьте заново"
	}
	return ""
}

// recovered: одна неудачная проверка — ещё не поломка, связь иногда пропадает на секунды.
func (s *session) recovered(ctx context.Context) bool {
	if s.active == nil || !s.Online() || !s.offered(*s.active) {
		return false
	}
	pause(ctx, s.Timings.Settle)
	return s.healthy(ctx)
}

// choose — выбранный сервер, а если он не отвечает, лучший из остальных: связь важнее выбора.
func (s *session) choose(ctx context.Context, pinnedID string, reconnect bool) *Server {
	if !s.waitOnline(ctx) {
		return nil
	}
	text := "Выбираем сервер"
	if reconnect {
		text = "Восстанавливаем связь"
	}
	s.setState(State{Kind: Connecting, Text: text})
	// В «Авто» держимся прежнего сервера, пока он отвечает: лишняя смена рвёт соединения
	preferred, patience := s.lastID, s.Timings.LastPatience
	if pinnedID != "" {
		preferred, patience = pinnedID, s.Timings.PinnedPatience
	}
	return s.best(ctx, s.candidates(), preferred, patience)
}

func (s *session) activate(server Server, options core.Options) bool {
	if s.tunnel != nil && !reflect.DeepEqual(s.options, options) {
		if err := s.tunnel.SetRules(options); err != nil {
			log.Println("Правила не сменились на ходу, перезапускаем туннель:", err)
			s.closeTunnel()
			s.active = nil
		}
		s.options = options
	}
	if s.tunnel == nil {
		s.setState(State{Kind: Connecting, Text: "Готовим сетевой адаптер"})
		engine, err := s.Start(options)
		if err != nil && (options.RussianDirect || options.BlockAds) && !s.rulesWork(options) {
			// Если подвели списки сайтов, лучше VPN без них, чем никакого
			log.Println("Ядро не запустилось, пробуем без списков сайтов:", err)
			simple := options
			simple.RussianDirect, simple.BlockAds = false, false
			engine, err = s.Start(simple)
		}
		if err != nil {
			// После перезапуска службы Windows иногда до минуты не запускает драйвер адаптера, потом это проходит само
			log.Println("Туннель не поднялся:", err)
			s.trouble = "Сетевой адаптер не создался, пробуем снова"
			return false
		}
		s.mu.Lock()
		s.tunnel = engine
		s.mu.Unlock()
		s.options = options
	}
	s.applyRoutes(s.tunnel)
	s.share(s.sharing)
	if s.active == nil || !s.active.SameAs(server) {
		if err := s.tunnel.Use(server.Link()); err != nil {
			log.Println("Сервер не подключился:", err)
			return false
		}
		if s.active == nil {
			s.since = time.Now()
		}
	}
	s.active, s.lastID = &server, server.ID
	return true
}

// share: раздача — дополнение, из-за неё VPN не страдает.
func (s *session) share(on bool) {
	trouble := ""
	if err := s.tunnel.Share(on); err != nil {
		log.Println("Раздача не включилась:", err)
		trouble = fmt.Sprintf("Не получилось включить: порт %d занят другой программой", core.SharePort)
	}
	s.mu.Lock()
	s.noShare = trouble
	s.mu.Unlock()
}

// ShareTrouble — почему раздача не работает, хотя включена; пусто — всё хорошо.
func (m *Manager) ShareTrouble() string {
	m.mu.Lock()
	defer m.mu.Unlock()
	return m.noShare
}

// rulesWork — запускается ли ядро с этими правилами без туннеля. Да — значит, подвёл сам туннель.
func (s *session) rulesWork(options core.Options) bool {
	options.Tun = false
	engine, err := s.Start(options)
	if err != nil {
		return false
	}
	engine.Close()
	return true
}

// watch возвращает false, если проверка не прошла, и true, если сервер убрали.
func (s *session) watch(ctx context.Context) bool {
	lastCheck := time.Now()
	received := s.tunnel.Received()
	select {
	case <-s.wake: // старое событие: сервер только что проверен
	default:
	}
	for {
		woken := s.sleep(ctx, s.Timings.Tick)
		if ctx.Err() != nil {
			return true
		}
		s.countTraffic()
		if !s.offered(*s.active) {
			return true
		}
		if !s.Online() {
			if !s.waitOnline(ctx) {
				return true
			}
			woken = true
		}
		if woken {
			pause(ctx, s.Timings.Settle) // новая сеть ещё получает адрес
		} else {
			// Пока данные приходят, проверять нечего
			now := s.tunnel.Received()
			flowing := now != received
			received = now
			if flowing || time.Since(lastCheck) < s.Timings.CheckPause {
				continue
			}
		}
		healthy := s.healthy(ctx)
		lastCheck = time.Now()
		if !healthy && ctx.Err() == nil && s.Online() {
			log.Println("Сервер не прошёл проверку:", s.active.ID)
			return false
		}
		if healthy {
			s.show()
		}
	}
}

func (s *session) show() {
	s.setState(State{Kind: On, ServerID: s.active.ID, ServerName: s.active.Name, Since: s.since})
}

func (s *session) offered(server Server) bool {
	return slices.ContainsFunc(s.candidates(), server.SameAs)
}

func (s *session) healthy(ctx context.Context) bool {
	ctx, cancel := context.WithTimeout(ctx, s.Timings.CheckTimeout)
	defer cancel()
	// Ждём только первый удачный ответ, а второй запрос может пережить туннель: s.tunnel к тому времени уже nil
	tunnel, link := s.tunnel, s.active.Link()
	answers := make(chan bool, len(s.CheckURLs))
	for _, url := range s.CheckURLs {
		go func() {
			_, err := tunnel.Measure(ctx, link, url)
			answers <- err == nil
		}()
	}
	for range s.CheckURLs {
		if <-answers {
			return true
		}
	}
	return false
}

func (s *session) waitOnline(ctx context.Context) bool {
	for !s.Online() {
		s.setState(State{Kind: Connecting, Text: "Нет интернета, ждём"})
		s.sleep(ctx, s.Timings.Tick)
		if ctx.Err() != nil {
			return false
		}
	}
	return ctx.Err() == nil
}

// sleep возвращает true, если разбудили раньше.
func (s *session) sleep(ctx context.Context, d time.Duration) bool {
	timer := time.NewTimer(d)
	defer timer.Stop()
	select {
	case <-s.wake:
		return true
	case <-timer.C:
	case <-ctx.Done():
	}
	return false
}

func pause(ctx context.Context, d time.Duration) {
	select {
	case <-time.After(d):
	case <-ctx.Done():
	}
}

func (m *Manager) closeTunnel() {
	m.mu.Lock()
	tunnel := m.tunnel
	m.tunnel = nil
	if tunnel != nil {
		m.count(tunnel, true)
	}
	m.mu.Unlock()
	if tunnel != nil {
		tunnel.Close()
	}
}
