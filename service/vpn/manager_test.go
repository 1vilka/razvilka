package vpn

import (
	"context"
	"encoding/json"
	"errors"
	"net/http"
	"path/filepath"
	"strings"
	"sync"
	"sync/atomic"
	"testing"
	"time"

	"github.com/1vilka/core/core"
	"github.com/1vilka/core/link"
)

// network изображает серверы: down — имена неработающих.
type network struct {
	mu               sync.Mutex
	down             map[string]bool
	used             []string
	starts           int
	rules            int
	shared, portBusy bool
	open             int
	routes           map[string]string // id из правил → сервер, через который они работают
}

func (n *network) route(id string) string {
	n.mu.Lock()
	defer n.mu.Unlock()
	return n.routes[id]
}

func (n *network) set(host string, down bool) {
	n.mu.Lock()
	defer n.mu.Unlock()
	n.down[host] = down
}

func (n *network) last() string {
	n.mu.Lock()
	defer n.mu.Unlock()
	if len(n.used) == 0 {
		return ""
	}
	return n.used[len(n.used)-1]
}

type engine struct {
	*network
	tun            bool
	viaVPN, direct int64
}

func (e *engine) Use(l link.Link) error {
	e.mu.Lock()
	defer e.mu.Unlock()
	e.used = append(e.used, l.Address())
	return nil
}

func (e *engine) Measure(_ context.Context, l link.Link, _ string) (time.Duration, error) {
	e.mu.Lock()
	defer e.mu.Unlock()
	if e.down[l.Address()] {
		return 0, errors.New("не отвечает")
	}
	return time.Duration(len(l.Address())) * time.Millisecond, nil
}
func (e *engine) SetRules(core.Options) error {
	e.mu.Lock()
	defer e.mu.Unlock()
	e.rules++
	return nil
}
func (e *engine) Client(link.Link) (*http.Client, error) { return nil, nil }
func (e *engine) Route(id string, l link.Link) error {
	e.mu.Lock()
	defer e.mu.Unlock()
	if l == nil {
		e.routes[id] = "основной"
	} else {
		e.routes[id] = l.Address()
	}
	return nil
}
func (e *engine) RouteReceived(string) int64 { return 0 }
func (e *engine) Rebind()                    {}
func (e *engine) Traffic() (map[string]int64, int64) {
	e.mu.Lock()
	defer e.mu.Unlock()
	return map[string]int64{"сервер": e.viaVPN}, e.direct
}
func (e *engine) Flow() (int64, int64) { return 0, 0 }
func (e *engine) Received() int64      { return 0 }
func (e *engine) Blocked() int64       { return 0 }
func (e *engine) Share(on bool) error {
	e.mu.Lock()
	defer e.mu.Unlock()
	e.shared = on
	if on && e.portBusy {
		return errors.New("занято")
	}
	return nil
}
func (e *engine) Close() error {
	e.mu.Lock()
	defer e.mu.Unlock()
	if e.tun {
		e.open--
	}
	return nil
}

func setup(t *testing.T, hosts ...string) (*Manager, *network, *atomic.Bool) {
	n := &network{down: map[string]bool{}, routes: map[string]string{}}
	online := &atomic.Bool{}
	online.Store(true)
	ms := time.Millisecond
	m := &Manager{
		Store:   OpenStore(filepath.Join(t.TempDir(), "razvilka.json")),
		Traffic: OpenTraffic(filepath.Join(t.TempDir(), "traffic.json")),
		Online:  online.Load,
		Start: func(o core.Options) (Engine, error) {
			n.mu.Lock()
			defer n.mu.Unlock()
			if o.Tun {
				n.starts++
				n.open++
			}
			return &engine{network: n, tun: o.Tun}, nil
		},
		Timings: Timings{Tick: 3 * ms, CheckPause: 8 * ms, CheckTimeout: 50 * ms, Settle: ms, RetryStep: 3 * ms,
			RetryMax: 10 * ms, Grace: 5 * ms, LastPatience: 15 * ms, PinnedPatience: 40 * ms,
			RestartWait: 200 * ms, RouteCheck: 5 * ms},
	}
	m.Init()
	m.Store.Update(func(s *Saved) {
		for _, host := range hosts {
			s.Servers = append(s.Servers, Server{ID: host, Name: host, URI: "vless://id@" + host + ":1?type=tcp"})
		}
	})
	t.Cleanup(func() { m.TurnOff(true) })
	return m, n, online
}

func wait(t *testing.T, m *Manager, what string, ok func(State) bool) {
	t.Helper()
	for end := time.Now().Add(3 * time.Second); time.Now().Before(end); time.Sleep(time.Millisecond) {
		if ok(m.State()) {
			return
		}
	}
	t.Fatalf("не дождались: %s; сейчас %+v", what, m.State())
}

func on(host string) func(State) bool {
	return func(s State) bool { return s.Kind == On && s.ServerID == host }
}

func TestDeadServerIsReplacedWithoutClosingTheTunnel(t *testing.T) {
	m, n, _ := setup(t, "a", "bbbb")
	m.TurnOn(true)
	wait(t, m, "быстрый сервер", on("a"))
	since := m.State().Since

	n.set("a", true)
	wait(t, m, "замена", on("bbbb"))
	n.set("a", false)
	time.Sleep(50 * time.Millisecond)
	if !on("bbbb")(m.State()) {
		t.Error("рабочий сервер сменили без причины")
	}

	n.set("bbbb", true)
	n.set("a", true)
	wait(t, m, "поиск связи", func(s State) bool { return s.Kind == Connecting && strings.HasPrefix(s.Text, "Нет связи") })
	n.set("bbbb", false)
	wait(t, m, "возвращение", on("bbbb"))
	if n.starts != 1 || n.open != 1 {
		t.Errorf("туннель поднимался %d раз, открыто %d", n.starts, n.open)
	}
	if m.State().Since != since {
		t.Error("время подключения сбросилось")
	}
	m.TurnOff(false)
	if n.open != 0 || m.State().Kind != Off || m.Store.Get().Wanted {
		t.Error("не выключился", n.open, m.State())
	}
}

func TestPinnedServerIsPreferredButNotRequired(t *testing.T) {
	m, n, _ := setup(t, "a", "bbbb")
	m.TurnOn(true)
	wait(t, m, "быстрый сервер", on("a"))
	m.Change(func(s *Saved) { s.PinnedID = "bbbb" })
	wait(t, m, "выбранный сервер", on("bbbb"))
	n.set("bbbb", true)
	wait(t, m, "временная замена", on("a"))
	if m.Store.Get().PinnedID != "bbbb" {
		t.Error("выбор пользователя потерян")
	}
}

func TestOfflineAndRestore(t *testing.T) {
	m, n, online := setup(t, "a")
	m.TurnOn(false)
	if m.State().Kind != Off {
		t.Fatal("включился, хотя пользователь не просил")
	}
	online.Store(false)
	m.save(func(s *Saved) { s.Wanted = true })
	m.TurnOn(false)
	wait(t, m, "ожидание сети", func(s State) bool { return s.Text == "Нет интернета, ждём" })
	online.Store(true)
	m.Wake()
	wait(t, m, "связь", on("a"))
	m.TurnOff(true)
	if again := OpenStore(m.Store.path).Get(); !again.Wanted || len(again.Servers) != 1 {
		t.Errorf("после остановки службы забыто: %+v", again)
	}
	if n.open != 0 {
		t.Error("туннель остался")
	}
}

func TestReasonsNotToConnect(t *testing.T) {
	m, _, _ := setup(t, "a")
	m.Store.Update(func(s *Saved) { s.Servers = []Server{{ID: "a", URI: "vless://"}} })
	m.TurnOn(true)
	wait(t, m, "объяснение", func(s State) bool {
		return s.Kind == Off && strings.Contains(s.Text, "повреждены")
	})
	if data, _ := json.Marshal(m.State()); strings.Contains(string(data), "since") {
		t.Error(string(data))
	}
}

func TestSettingsChangeWithoutClosingTheTunnel(t *testing.T) {
	m, n, _ := setup(t, "a")
	m.TurnOn(true)
	wait(t, m, "связь", on("a"))
	m.Change(func(s *Saved) { s.DirectApps = []string{`C:\x.exe`} })
	m.Change(func(s *Saved) { s.Sites = []core.Site{{Address: "a.ru", Route: "block"}} })
	time.Sleep(50 * time.Millisecond)
	wait(t, m, "связь с новыми настройками", on("a"))
	n.mu.Lock()
	defer n.mu.Unlock()
	if n.starts != 1 || n.open != 1 || n.rules == 0 {
		t.Error(n.starts, n.open, n.rules)
	}
}

func TestShare(t *testing.T) {
	m, n, _ := setup(t, "a")
	n.portBusy = true
	m.TurnOn(true)
	wait(t, m, "связь", on("a"))
	shared := func(want bool) {
		t.Helper()
		for range 100 {
			n.mu.Lock()
			got := n.shared
			n.mu.Unlock()
			if got == want && (m.ShareTrouble() != "") == want {
				return
			}
			time.Sleep(10 * time.Millisecond)
		}
		t.Error("раздача не переключилась", want, m.ShareTrouble())
	}
	m.Change(func(s *Saved) { s.Share = true })
	shared(true) // порт занят: говорим об этом, но VPN работает
	wait(t, m, "связь с раздачей", on("a"))
	m.Change(func(s *Saved) { s.Share = false })
	shared(false)
	if n.starts != 1 {
		t.Error("туннель перезапустился")
	}
}

func TestLinks(t *testing.T) {
	m, n, _ := setup(t)
	m.Store.Update(func(s *Saved) { *s = Saved{} })
	m.TurnOn(true)
	if m.State().Kind != Off {
		t.Fatal("включился без серверов")
	}
	for _, bad := range []string{"", "vmess://abc", "https://site.ru/sub", "vless://id@host"} {
		if m.AddLinks(bad) == nil {
			t.Errorf("%q принято", bad)
		}
	}
	const long = "vless://id@bbbb:1?type=tcp#Дом"
	if err := m.AddLinks("vless://id@a:1?type=tcp\r\n" + long + "\r\n"); err != nil {
		t.Fatal(err)
	}
	m.AddLinks(long) // повтор не создаёт вторую строку
	own := m.Store.Get().Servers
	if len(own) != 2 || own[0].Name != "a" || own[1].Name != "Дом" {
		t.Fatalf("%+v", own)
	}
	m.TurnOn(true)
	wait(t, m, "своя ссылка", on(own[0].ID))
	n.set("a", true)
	wait(t, m, "вторая своя ссылка", on(own[1].ID))
	m.Change(func(s *Saved) { s.PinnedID = own[1].ID })
	m.RemoveLink(own[0].ID)
	m.RemoveLink(own[1].ID)
	if m.State().Kind != Off || n.open != 0 {
		t.Error("последняя ссылка удалена, а VPN включён")
	}
}

// Выключение посреди проверки связи: запоздавший запрос не должен уронить службу.
func TestTurningOffDuringChecks(t *testing.T) {
	m, n, _ := setup(t, "a")
	m.Timings.Tick, m.Timings.CheckPause = time.Microsecond, 0
	for range 300 {
		m.TurnOn(true)
		wait(t, m, "связь", on("a"))
		m.TurnOff(false)
	}
	if n.open != 0 {
		t.Error("туннель остался")
	}
}

// После перезапуска службы Windows может не сразу запустить драйвер адаптера: ждём, а списки российских сайтов не трогаем.
func TestAdapterTrouble(t *testing.T) {
	m, _, _ := setup(t, "a")
	start := m.Start
	var failures atomic.Int32
	var withoutLists atomic.Bool
	failures.Store(4)
	m.Start = func(o core.Options) (Engine, error) {
		if o.Tun && !o.RussianDirect {
			withoutLists.Store(true)
		}
		if o.Tun && failures.Add(-1) >= 0 {
			return nil, errors.New("адаптер не создан")
		}
		return start(o)
	}
	m.TurnOn(true)
	wait(t, m, "объяснение", func(s State) bool {
		return strings.Contains(s.Text, "адаптер не создался, пробуем")
	})
	wait(t, m, "связь", on("a"))
	if withoutLists.Load() {
		t.Error("из-за адаптера отключились списки сайтов")
	}

	// А если дело в самих списках, работаем без них
	m.TurnOff(false)
	m.Start = func(o core.Options) (Engine, error) {
		if o.RussianDirect || o.BlockAds {
			return nil, errors.New("списки повреждены")
		}
		return start(o)
	}
	m.TurnOn(true)
	wait(t, m, "связь без списков", on("a"))
}
