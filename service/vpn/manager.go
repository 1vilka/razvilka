package vpn

import (
	"context"
	"log"
	"net/http"
	"sync"
	"time"

	"github.com/1vilka/core/core"
	"github.com/1vilka/core/link"
)

type Kind string

const (
	Off        Kind = "off"
	Connecting Kind = "connecting"
	On         Kind = "on"
)

type State struct {
	Kind       Kind      `json:"kind"`
	Text       string    `json:"text,omitempty"` // что происходит или почему выключился
	ServerID   string    `json:"serverId,omitempty"`
	ServerName string    `json:"serverName,omitempty"`
	Since      time.Time `json:"since,omitzero"`
}

type Engine interface {
	Use(link.Link) error
	Route(id string, server link.Link) error // nil — пока через основной
	RouteReceived(id string) int64
	Rebind()
	SetRules(core.Options) error
	Measure(context.Context, link.Link, string) (time.Duration, error)
	Client(link.Link) (*http.Client, error)
	Received() int64
	Traffic() (servers map[string]int64, direct int64)
	Flow() (down, up int64)
	Blocked() int64
	Share(on bool) error
	Close() error
}

type Timings struct {
	Tick, CheckPause, CheckTimeout, Settle time.Duration
	RetryStep, RetryMax                    time.Duration
	Grace, LastPatience, PinnedPatience    time.Duration
	RestartWait, RouteCheck                time.Duration
}

var DefaultTimings = Timings{
	Tick: 3 * time.Second, CheckPause: 8 * time.Second, CheckTimeout: 7 * time.Second, Settle: time.Second,
	RetryStep: 3 * time.Second, RetryMax: 10 * time.Second,
	Grace: 500 * time.Millisecond, LastPatience: 1500 * time.Millisecond, PinnedPatience: 4 * time.Second,
	RestartWait: 25 * time.Second, RouteCheck: 20 * time.Second,
}

type Manager struct {
	Store     *Store
	Traffic   *Traffic
	Start     func(core.Options) (Engine, error)
	Online    func() bool
	OnChange  func() // состояние, список или замеры изменились; вызывается из разных горутин
	Timings   Timings
	CheckURLs []string
	Reach     func(ctx context.Context, url string) bool // nil — настоящий запрос мимо VPN

	mu       sync.Mutex
	state    State
	delays   map[string]int64 // мс; -1 — не ответил
	idle     Engine           // для замеров, пока VPN выключен
	tunnel   Engine
	counted  map[string]int64 // показания счётчиков серверов при прошлом замере
	noShare  string           // почему раздача не включилась
	replaced map[string]bool  // см. Replaced
	cancel   context.CancelFunc
	done     chan struct{}
	changed  chan struct{} // закрывается при смене настроек

	wake      chan struct{} // повод проверить связь сразу: сменилась сеть, компьютер проснулся
	routesMu  sync.Mutex
	controlMu sync.Mutex // включение и выключение идут по очереди
}

func (m *Manager) Init() {
	m.state = State{Kind: Off}
	m.delays = map[string]int64{}
	m.changed = make(chan struct{})
	m.wake = make(chan struct{}, 1)
	if m.Timings == (Timings{}) {
		m.Timings = DefaultTimings
	}
	if m.CheckURLs == nil {
		// Два независимых адреса: сбой одного сайта — не повод менять сервер
		m.CheckURLs = []string{"https://www.gstatic.com/generate_204", "https://cp.cloudflare.com/generate_204"}
	}
}

func (m *Manager) State() State {
	m.mu.Lock()
	defer m.mu.Unlock()
	return m.state
}

func (m *Manager) Delays() map[string]int64 {
	m.mu.Lock()
	defer m.mu.Unlock()
	delays := map[string]int64{}
	for id, delay := range m.delays {
		delays[id] = delay
	}
	return delays
}

func (m *Manager) Wake() {
	select {
	case m.wake <- struct{}{}:
	default:
	}
	time.AfterFunc(m.Timings.Settle, func() { // ядро узнаёт о новой сети одновременно с нами, ему нужно время
		m.mu.Lock()
		tunnel := m.tunnel
		m.mu.Unlock()
		if tunnel != nil {
			tunnel.Rebind()
		}
	})
}

// TurnOn включает VPN. byUser=false — возвращает его после перезагрузки: ждёт сеть и не сдаётся.
func (m *Manager) TurnOn(byUser bool) {
	m.controlMu.Lock()
	defer m.controlMu.Unlock()
	saved := m.Store.Get()
	if len(saved.Servers) == 0 || !byUser && !saved.Wanted {
		return
	}
	m.mu.Lock()
	running := m.cancel != nil
	m.mu.Unlock()
	if running {
		return
	}
	m.save(func(s *Saved) { s.Wanted = true })
	ctx, cancel := context.WithCancel(context.Background())
	done := make(chan struct{})
	m.mu.Lock()
	m.cancel, m.done = cancel, done
	m.mu.Unlock()
	m.setState(State{Kind: Connecting, Text: "Выбираем сервер"})
	go func() {
		routes := make(chan struct{})
		go func() {
			m.watchRoutes(ctx)
			close(routes)
		}()
		reason := m.run(ctx, byUser)
		m.closeTunnel()
		m.mu.Lock()
		m.cancel = nil
		m.mu.Unlock()
		cancel()
		<-routes
		m.setState(State{Kind: Off, Text: reason})
		close(done)
	}()
}

// TurnOff выключает VPN и ждёт, пока сеть вернётся в обычный вид. wanted=true оставляет его «включённым»:
// служба останавливается, но после запуска VPN должен вернуться.
func (m *Manager) TurnOff(wanted bool) {
	m.controlMu.Lock()
	defer m.controlMu.Unlock()
	if !wanted {
		m.save(func(s *Saved) { s.Wanted = false })
	}
	m.mu.Lock()
	cancel, done := m.cancel, m.done
	m.mu.Unlock()
	if cancel != nil {
		cancel()
		<-done
	} else {
		m.setState(State{Kind: Off})
	}
}

// Change меняет выбор пользователя; включённый VPN сразу под него подстраивается.
func (m *Manager) Change(change func(*Saved)) {
	m.save(change)
	m.mu.Lock()
	close(m.changed)
	m.changed = make(chan struct{})
	m.mu.Unlock()
	m.notify()
}

// MeasureAll замеряет серверы для списка на экране.
func (m *Manager) MeasureAll() {
	servers := m.candidates()
	answers := m.probe(context.Background(), servers)
	for range servers {
		<-answers
	}
}

// Engine — ядро, через которое сейчас можно делать запросы к серверам.
func (m *Manager) Engine() (Engine, error) {
	m.mu.Lock()
	defer m.mu.Unlock()
	if m.tunnel != nil {
		return m.tunnel, nil
	}
	if m.idle == nil {
		engine, err := m.Start(core.Options{})
		if err != nil {
			return nil, err
		}
		m.idle = engine
	}
	return m.idle, nil
}

func (m *Manager) save(change func(*Saved)) {
	if err := m.Store.Update(change); err != nil {
		log.Println("Не удалось сохранить настройки:", err)
	}
}

func (m *Manager) notify() {
	if m.OnChange != nil {
		m.OnChange()
	}
}

func (m *Manager) setState(state State) {
	m.mu.Lock()
	same := m.state == state
	m.state = state
	m.mu.Unlock()
	if !same {
		m.notify()
	}
}

func (m *Manager) candidates() []Server {
	var servers []Server
	for _, server := range m.Store.Get().Servers {
		if server.Link() != nil {
			servers = append(servers, server)
		}
	}
	return servers
}
