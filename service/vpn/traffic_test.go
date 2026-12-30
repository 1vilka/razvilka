package vpn

import (
	"path/filepath"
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
		if got := traffic.report(); got != want {
			t.Errorf("%+v, а не %+v", got, want)
		}
	}
	traffic := open()
	traffic.count(Usage{100, 10, 1}, false)
	traffic.count(Usage{150, 10, 3}, false)
	check(traffic, Report{Usage{150, 10, 3}, Usage{150, 10, 3}})
	now = now.Add(2 * time.Minute) // полночь
	traffic.count(Usage{170, 15, 4}, true)
	check(traffic, Report{Usage{20, 5, 1}, Usage{170, 15, 4}})
	traffic.count(Usage{7, 0, 2}, true) // новое ядро считает с нуля
	check(traffic, Report{Usage{27, 5, 3}, Usage{177, 15, 6}})
	check(open(), Report{Usage{27, 5, 3}, Usage{177, 15, 6}})
	now = now.AddDate(0, 0, 29) // первый день уже не входит в 30 последних
	check(open(), Report{Usage{}, Usage{27, 5, 3}})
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
	if got := m.TrafficReport().Today; got != (Usage{100, 20, 0}) {
		t.Error(got)
	}
	add(5, 1)
	m.TurnOff(false)
	if got := m.TrafficReport().Today; got != (Usage{105, 21, 0}) {
		t.Error(got)
	}
}
