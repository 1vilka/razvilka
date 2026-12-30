package vpn

import (
	"cmp"
	"encoding/json"
	"log"
	"os"
	"slices"
	"strings"
	"sync"
	"time"
)

const (
	trafficDays = 30
	trafficSave = time.Minute
	dayFormat   = "2006-01-02"
)

// Usage — байты в обе стороны и сколько раз оборвана реклама. Down и Up — те же байты, но скачанные и отправленные.
type Usage struct {
	VPN    int64 `json:"vpn"`
	Direct int64 `json:"direct"`
	Ads    int64 `json:"ads"`
	Down   int64 `json:"down"`
	Up     int64 `json:"up"`
}

func (u Usage) plus(more Usage) Usage {
	return Usage{u.VPN + more.VPN, u.Direct + more.Direct, u.Ads + more.Ads, u.Down + more.Down, u.Up + more.Up}
}

func (u Usage) minus(less Usage) Usage {
	return Usage{u.VPN - less.VPN, u.Direct - less.Direct, u.Ads - less.Ads, u.Down - less.Down, u.Up - less.Up}
}

// spent — расход за день. Servers — сколько из VPN пришлось на каждый сервер, по id. В записях старых версий
// нет ни серверов, ни скачанного с отправленным.
type spent struct {
	Usage
	Servers map[string]int64 `json:"servers,omitempty"`
}

// Traffic копит расход по дням. Пока VPN выключен, данные идут мимо программы и сюда не попадают.
type Traffic struct {
	path string
	now  func() time.Time

	mu    sync.Mutex
	days  map[string]spent
	last  Usage // показания счётчиков текущего ядра при прошлом замере
	saved time.Time
}

func OpenTraffic(path string) *Traffic {
	t := &Traffic{path: path, now: time.Now, days: map[string]spent{}}
	if data, err := os.ReadFile(path); err == nil {
		if json.Unmarshal(data, &t.days) != nil || t.days == nil {
			t.days = map[string]spent{}
		}
	}
	return t
}

// count принимает показания счётчиков и прибавку по серверам. У нового ядра они начинаются с нуля: перед ним нужен closed=true.
func (t *Traffic) count(total Usage, servers map[string]int64, closed bool) {
	t.mu.Lock()
	defer t.mu.Unlock()
	now := t.now()
	day := now.Format(dayFormat)
	added := total.minus(t.last)
	usage := t.days[day]
	usage.Usage = usage.plus(added)
	for id, bytes := range servers {
		if usage.Servers == nil {
			usage.Servers = map[string]int64{}
		}
		usage.Servers[id] += bytes
	}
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
	Today   Usage         `json:"today"`
	Month   Usage         `json:"month"`
	Days    []DayUsage    `json:"days" jsonschema:"все 30 дней по порядку, последний — сегодня"`
	Servers []ServerUsage `json:"servers" jsonschema:"сколько прошло через каждый сервер за 30 дней; без имени — удалённые серверы и дни, когда разбивки ещё не было"`
}

type DayUsage struct {
	Date   string `json:"date"`
	VPN    int64  `json:"vpn"`
	Direct int64  `json:"direct"`
}

type ServerUsage struct {
	Name string `json:"name"`
	VPN  int64  `json:"vpn"`
}

// report собирает отчёт; names — имена серверов по id.
func (t *Traffic) report(names map[string]string) Report {
	t.mu.Lock()
	defer t.mu.Unlock()
	now := t.now()
	report := Report{Today: t.days[now.Format(dayFormat)].Usage, Servers: []ServerUsage{}}
	servers := map[string]int64{}
	for ago := trafficDays - 1; ago >= 0; ago-- {
		// Полдень: в ночь перевода часов сутки короче, и день не должен пропасть или повториться
		date := time.Date(now.Year(), now.Month(), now.Day()-ago, 12, 0, 0, 0, now.Location()).Format(dayFormat)
		day := t.days[date]
		report.Month = report.Month.plus(day.Usage)
		report.Days = append(report.Days, DayUsage{date, day.VPN, day.Direct})
		for id, bytes := range day.Servers {
			servers[id] += bytes
		}
	}
	rest := report.Month.VPN
	for id, bytes := range servers {
		if name := names[id]; name != "" && bytes > 0 {
			report.Servers = append(report.Servers, ServerUsage{name, bytes})
			rest -= bytes
		}
	}
	slices.SortFunc(report.Servers, func(a, b ServerUsage) int {
		return cmp.Or(cmp.Compare(b.VPN, a.VPN), strings.Compare(a.Name, b.Name))
	})
	if rest > 0 {
		report.Servers = append(report.Servers, ServerUsage{"", rest})
	}
	return report
}

// TrafficReport сначала снимает свежие показания.
func (m *Manager) TrafficReport() Report {
	m.countTraffic()
	names := map[string]string{}
	for _, server := range m.Store.Get().Servers {
		names[server.ID] = server.Name
	}
	return m.Traffic.report(names)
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
	down, up := tunnel.Flow()
	total := Usage{Direct: direct, Ads: tunnel.Blocked(), Down: down, Up: up}
	for _, bytes := range servers {
		total.VPN += bytes
	}
	seen := map[string]bool{}
	saved, byID := m.Store.Get(), map[string]int64{}
	before := m.counted
	for _, server := range saved.Servers {
		link := server.Link()
		if link == nil {
			continue
		}
		// Одно подключение под двумя именами считаем один раз
		id := link.Identity()
		if bytes := servers[id] - before[id]; bytes > 0 && !seen[id] {
			byID[server.ID] = bytes
		}
		seen[id] = true
	}
	if m.counted = servers; closed {
		m.counted = nil
	}
	m.Traffic.count(total, byID, closed)
}
