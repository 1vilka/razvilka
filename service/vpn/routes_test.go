package vpn

import (
	"path/filepath"
	"strings"
	"testing"
	"time"

	"github.com/1vilka/core/core"
)

func until(t *testing.T, what string, ok func() bool) {
	t.Helper()
	for end := time.Now().Add(3 * time.Second); time.Now().Before(end); time.Sleep(time.Millisecond) {
		if ok() {
			return
		}
	}
	t.Error("не дождались:", what)
}

func TestRouteFallsBackAndReturns(t *testing.T) {
	m, n, _ := setup(t, "a", "bbbb")
	m.TurnOn(true)
	wait(t, m, "основной", on("a"))
	program, err := filepath.Abs("discord")
	if err != nil {
		t.Fatal(err)
	}
	m.SetApp(program, "bbbb")
	until(t, "свой сервер у программы", func() bool { return n.route("bbbb") == "bbbb" })
	wait(t, m, "основной прежний", on("a"))

	n.set("bbbb", true)
	until(t, "замена на основной", func() bool { return n.route("bbbb") == "основной" && m.Replaced()["bbbb"] })
	if m.Delays()["bbbb"] != dead || !on("a")(m.State()) {
		t.Error(m.Delays(), m.State())
	}
	n.set("bbbb", false)
	until(t, "возвращение", func() bool { return n.route("bbbb") == "bbbb" && !m.Replaced()["bbbb"] })
	if n.starts != 1 {
		t.Error("туннель перезапустился")
	}

	m.SetApp(program, "")
	if saved := m.Store.Get(); len(saved.Apps)+len(saved.DirectApps) != 0 {
		t.Error(saved.Apps, saved.DirectApps)
	}
	m.TurnOff(false)
	if len(m.Replaced()) != 0 {
		t.Error("после выключения осталась замена")
	}
}

// Программа не может быть и мимо VPN, и на своём сервере.
func TestAppHasOneRoute(t *testing.T) {
	m, _, _ := setup(t, "a")
	m.SetApp("/opt/x/x", "a")
	m.SetApp("/opt/x/x", "direct")
	if s := m.Store.Get(); len(s.Apps) != 0 || len(s.DirectApps) != 1 {
		t.Error(s.Apps, s.DirectApps)
	}
	m.SetApp("/opt/x/x", "a")
	if s := m.Store.Get(); len(s.Apps) != 1 || len(s.DirectApps) != 0 {
		t.Error(s.Apps, s.DirectApps)
	}
	m.SetDirectApps([]string{"/opt/x/x"})
	if s := m.Store.Get(); len(s.Apps) != 0 || len(s.DirectApps) != 1 {
		t.Error(s.Apps, s.DirectApps)
	}
}

func TestRemovedLinkLeavesRules(t *testing.T) {
	m, _, _ := setup(t, "a")
	m.Store.Update(func(s *Saved) {
		s.Servers = append(s.Servers, Server{ID: "own/1", URI: "vless://id@own:1"})
		s.Sites = []core.Site{{Address: "discord.com", Route: "own/1"}, {Address: "a.ru", Route: "direct"}}
		s.Apps = []core.App{{Path: "/opt/x/x", Route: "own/1"}}
		s.TCP, s.UDP = "a", "own/1"
	})
	m.RemoveLink("own/1")
	s := m.Store.Get()
	if s.Sites[0].Route != "proxy" || s.Sites[1].Route != "direct" || len(s.Apps) != 0 || s.TCP != "a" || s.UDP != "" {
		t.Errorf("%+v", s)
	}
}

const amneziaFile = `# Дача
[Interface]
PrivateKey = QMCfXpvqdS7Y1W6d9V1Zl1Vj0mGv0o7X1WmYwq3Kf0E=
Address = 10.8.1.2/32
Jc = 4
Jmin = 10
Jmax = 50

[Peer]
PublicKey = xTIBA5rboUvnH4htodjb6e697QjLERt1NAB4mZqp8Dg=
Endpoint = 192.0.2.1:39000
`

func TestAddAmnezia(t *testing.T) {
	m, _, _ := setup(t)
	plain := strings.NewReplacer("# Дача\n", "", "Jc = 4\n", "", "192.0.2.1", "192.0.2.2").Replace(amneziaFile)
	if err := m.AddLinks("vless://id@a:1?type=tcp#Дом\n" + amneziaFile + plain + "vless://id@bbbb:1"); err != nil {
		t.Fatal(err)
	}
	var names []string
	for _, server := range m.Store.Get().Servers {
		names = append(names, server.Name+" "+server.Details)
		if server.Link() == nil {
			t.Error("не читается", server.Name)
		}
		if HasCode(server) != strings.HasPrefix(server.URI, "vless://") {
			t.Error("QR-код", server.Name)
		}
	}
	if got := strings.Join(names, "; "); got != "Дом Своя ссылка; Дача AmneziaWG, свой сервер; 192.0.2.2 WireGuard, свой сервер; bbbb Своя ссылка" {
		t.Error(got)
	}
	m.AddLinks(amneziaFile)
	if len(m.Store.Get().Servers) != 4 {
		t.Error("повтор создал вторую строку")
	}
	if _, err := m.LinkCode(m.Store.Get().Servers[3].ID); err == nil {
		t.Error("ключ Amnezia показан QR-кодом")
	}
	for text, want := range map[string]string{
		"# просто слова":                   "Вставьте",
		"привет":                           "Подходят",
		"[Interface]\nAddress = 10.0.0.1":  "не целиком",
		amneziaFile + "Endpoint = 1.2.3.4": "Endpoint",
	} {
		if err := m.AddLinks(text); err == nil || !strings.Contains(err.Error(), want) {
			t.Error(want, err)
		}
	}
}
