package vpn

import (
	"encoding/json"
	"log"
	"os"
	"sync"
	"time"
)

const (
	trafficDays = 30
	trafficSave = time.Minute
	dayFormat   = "2006-01-02"
)

// Usage — байты в обе стороны и сколько раз оборвана реклама.
type Usage struct {
	VPN    int64 `json:"vpn"`
	Direct int64 `json:"direct"`
	Ads    int64 `json:"ads"`
}

// Traffic копит расход по дням. Пока VPN выключен, данные идут мимо программы и сюда не попадают.
type Traffic struct {
	path string
	now  func() time.Time

	mu    sync.Mutex
	days  map[string]Usage
	last  Usage // показания счётчиков текущего ядра при прошлом замере
	saved time.Time
}

func OpenTraffic(path string) *Traffic {
	t := &Traffic{path: path, now: time.Now, days: map[string]Usage{}}
	if data, err := os.ReadFile(path); err == nil {
		if json.Unmarshal(data, &t.days) != nil || t.days == nil {
			t.days = map[string]Usage{}
		}
	}
	return t
}

// count принимает показания счётчиков. У нового ядра они начинаются с нуля: перед ним нужен closed=true.
func (t *Traffic) count(total Usage, closed bool) {
	t.mu.Lock()
	defer t.mu.Unlock()
	now := t.now()
	day := now.Format(dayFormat)
	added := Usage{total.VPN - t.last.VPN, total.Direct - t.last.Direct, total.Ads - t.last.Ads}
	usage := t.days[day]
	usage.VPN += added.VPN
	usage.Direct += added.Direct
	usage.Ads += added.Ads
	t.days[day] = usage
	t.last = total
	if closed {
		t.last = Usage{}
	}
	if closed || now.Sub(t.saved) >= trafficSave {
		t.save(now)
	}
}

func (t *Traffic) save(now time.Time) {
	t.saved = now
	oldest := now.AddDate(0, 0, 1-trafficDays).Format(dayFormat)
	for day := range t.days {
		if day < oldest {
			delete(t.days, day)
		}
	}
	data, err := json.Marshal(t.days)
	if err == nil {
		err = os.WriteFile(t.path+".new", data, 0o600)
	}
	if err == nil {
		err = os.Rename(t.path+".new", t.path)
	}
	if err != nil {
		log.Println("Не удалось сохранить расход трафика:", err)
	}
}

// Report — расход за сегодня и за последние 30 дней вместе с сегодняшним.
type Report struct {
	Today Usage `json:"today"`
	Month Usage `json:"month"`
}

func (t *Traffic) report() Report {
	t.mu.Lock()
	defer t.mu.Unlock()
	now := t.now()
	oldest := now.AddDate(0, 0, 1-trafficDays).Format(dayFormat)
	report := Report{Today: t.days[now.Format(dayFormat)]}
	for day, usage := range t.days {
		if day >= oldest {
			report.Month.VPN += usage.VPN
			report.Month.Direct += usage.Direct
			report.Month.Ads += usage.Ads
		}
	}
	return report
}

// TrafficReport сначала снимает свежие показания.
func (m *Manager) TrafficReport() Report {
	m.countTraffic()
	return m.Traffic.report()
}

func (m *Manager) countTraffic() {
	m.mu.Lock() // под замком: closeTunnel не должен закрыть ядро и обнулить показания посередине
	defer m.mu.Unlock()
	if m.tunnel != nil {
		m.count(m.tunnel, false)
	}
}

// count вызывается под m.mu.
func (m *Manager) count(tunnel Engine, closed bool) {
	servers, direct := tunnel.Traffic()
	total := Usage{Direct: direct, Ads: tunnel.Blocked()}
	for _, bytes := range servers {
		total.VPN += bytes
	}
	m.Traffic.count(total, closed)
}
