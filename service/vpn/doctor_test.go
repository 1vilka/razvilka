package vpn

import (
	"context"
	"testing"
)

func reach(foreign, russian bool) func(context.Context, string) bool {
	return func(_ context.Context, url string) bool {
		if url == russianURL {
			return russian
		}
		return foreign
	}
}

func TestDiagnoseFindsTheReason(t *testing.T) {
	m, n, _ := setup(t, "a", "bb")
	diagnose := func(title string) Diagnosis {
		t.Helper()
		d := m.Diagnose(context.Background())
		if d.Title != title {
			t.Fatalf("нужно %q, получено %+v", title, d)
		}
		return d
	}
	m.Reach = reach(false, false)
	if d := diagnose("Нет интернета"); d.Good {
		t.Fatalf("%+v", d)
	}
	m.Reach = reach(false, true)
	if d := diagnose("VPN выключен"); !d.TurnOn || d.Steps[0].OK || m.State().Kind != Off {
		t.Fatalf("%+v", d)
	}
	m.Reach = reach(true, true)
	n.set("a", true)
	n.set("bb", true)
	diagnose("Серверы не отвечают")
	m.Store.Update(func(s *Saved) {
		s.Servers = nil
	})
	diagnose("Подключаться не к чему")
}

func TestDiagnoseReconnects(t *testing.T) {
	m, n, _ := setup(t, "a", "bb")
	m.Reach = reach(true, true)
	m.TurnOn(true)
	wait(t, m, "a", on("a"))
	d := m.Diagnose(context.Background())
	if !d.Good || m.State().Kind != On || !m.Store.Get().Wanted {
		t.Fatalf("%+v %+v", d, m.State())
	}
	n.mu.Lock()
	defer n.mu.Unlock()
	if n.starts != 2 || n.open != 1 {
		t.Fatal("туннель не переподключён:", n.starts, n.open)
	}
}
