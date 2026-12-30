package vpn

import (
	"os"
	"path/filepath"
	"slices"
	"testing"
	"time"
)

func TestTrafficDays(t *testing.T) {
	path := filepath.Join(t.TempDir(), "traffic.json")
	now := time.Date(2026, 1, 1, 23, 59, 0, 0, time.Local)
	open := func() *Traffic {
		traffic := OpenTraffic(path)
		traffic.now = func() time.Time { return now }
		return traffic
	}
	check := func(traffic *Traffic, want Report) {
		t.Helper()
		if got := traffic.report(nil); got.Today != want.Today || got.Month != want.Month || len(got.Days) != 30 {
			t.Errorf("%+v, а не %+v", got, want)
		}
	}
	traffic := open()
	traffic.count(Usage{100, 10, 1, 0, 0}, nil, false)
	traffic.count(Usage{150, 10, 3, 0, 0}, nil, false)
	check(traffic, Report{Today: Usage{150, 10, 3, 0, 0}, Month: Usage{150, 10, 3, 0, 0}})
	now = now.Add(2 * time.Minute) // полночь
	traffic.count(Usage{170, 15, 4, 0, 0}, nil, true)
	check(traffic, Report{Today: Usage{20, 5, 1, 0, 0}, Month: Usage{170, 15, 4, 0, 0}})
	traffic.count(Usage{7, 0, 2, 0, 0}, nil, true) // новое ядро считает с нуля
	check(traffic, Report{Today: Usage{27, 5, 3, 0, 0}, Month: Usage{177, 15, 6, 0, 0}})
	check(open(), Report{Today: Usage{27, 5, 3, 0, 0}, Month: Usage{177, 15, 6, 0, 0}})
	now = now.AddDate(0, 0, 29) // первый день уже не входит в 30 последних
	check(open(), Report{Today: Usage{}, Month: Usage{27, 5, 3, 0, 0}})
	now = now.AddDate(0, 0, 1)
	check(open(), Report{})
}

func TestTrafficSurvivesTurningOff(t *testing.T) {
	m, _, _ := setup(t, "a")
	m.TurnOn(true)
	wait(t, m, "связь", on("a"))
	m.mu.Lock()
	tunnel := m.tunnel.(*engine)
	m.mu.Unlock()
	add := func(vpn, direct int64) {
		tunnel.mu.Lock()
		defer tunnel.mu.Unlock()
		tunnel.viaVPN += vpn
		tunnel.direct += direct
	}
	add(100, 20)
	if got := m.TrafficReport().Today; got != (Usage{100, 20, 0, 0, 0}) {
		t.Error(got)
	}
	add(5, 1)
	m.TurnOff(false)
	if got := m.TrafficReport().Today; got != (Usage{105, 21, 0, 0, 0}) {
		t.Error(got)
	}
}

// Записи прошлых версий без серверов остаются в итогах, а удалённый сервер — без имени.
func TestTrafficByServer(t *testing.T) {
	path := filepath.Join(t.TempDir(), "traffic.json")
	os.WriteFile(path, []byte(`{"2026-03-01":{"vpn":1000,"direct":50,"ads":2}}`), 0o600)
	traffic := OpenTraffic(path)
	traffic.now = func() time.Time { return time.Date(2026, 3, 2, 12, 0, 0, 0, time.Local) }
	traffic.count(Usage{VPN: 60, Direct: 5, Down: 50, Up: 15}, map[string]int64{"a": 10, "b": 40, "gone": 10}, false)
	traffic.count(Usage{VPN: 100, Direct: 5, Down: 80, Up: 25}, map[string]int64{"a": 40}, true)
	got := traffic.report(map[string]string{"a": "Дом", "b": "Дача", "c": "Не было"})
	if want := []ServerUsage{{"Дом", 50}, {"Дача", 40}, {"", 1010}}; !slices.Equal(got.Servers, want) {
		t.Error(got.Servers)
	}
	if want := []DayUsage{{"2026-03-01", 1000, 50}, {"2026-03-02", 100, 5}}; !slices.Equal(got.Days[28:], want) || got.Days[0].Date != "2026-02-01" {
		t.Error(got.Days)
	}
	if got.Today.Down != 80 || got.Today.Up != 25 {
		t.Error(got.Today)
	}
}
