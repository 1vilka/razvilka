package vpn

import (
	"context"
	"fmt"
	"net/http"
	"time"
)

// Diagnosis — ответ на «Не работает»: что проверено, в чём дело и что делать. Те же тексты в клиенте для Android, vpn/Doctor.kt.
type Diagnosis struct {
	Title  string `json:"title"`
	Text   string `json:"text"`
	Good   bool   `json:"good"`
	Steps  []Step `json:"steps"`
	TurnOn bool   `json:"turnOn"` // осталось включить VPN
}

type Step struct {
	Name   string `json:"name"`
	Result string `json:"result"`
	OK     bool   `json:"ok"`
}

const russianURL = "https://ya.ru/"

// Diagnose проверяет всё по порядку и, если VPN включён, переподключает его: это лечит большинство зависаний.
func (m *Manager) Diagnose(ctx context.Context) Diagnosis {
	d := Diagnosis{Steps: []Step{}}
	step := func(name, result string, ok bool) { d.Steps = append(d.Steps, Step{name, result, ok}) }
	verdict := func(title, text string) Diagnosis {
		d.Title, d.Text = title, text
		return d
	}

	foreign, russian := m.internet(ctx)
	if !foreign && !russian {
		step("Интернет", "не работает", false)
		return verdict("Нет интернета", "Дело не в VPN. Проверьте Wi-Fi или кабель, перезагрузите роутер")
	}
	if foreign {
		step("Интернет", "работает", true)
	} else {
		step("Интернет", "открываются только российские сайты", false)
	}

	if reason := m.hopeless(); reason != "" {
		step("Серверы", "нет доступных", false)
		return verdict("Подключаться не к чему", reason)
	}
	servers := m.candidates()
	alive, answers := 0, m.probe(ctx, servers)
	for range servers {
		a := <-answers
		if a.delay != dead {
			alive++
		}
	}
	step("Серверы", fmt.Sprintf("отвечают %d из %d", alive, len(servers)), alive > 0)
	if alive == 0 {
		return verdict("Серверы не отвечают", "Компьютер в порядке, дело в серверах или в вашей сети. VPN подключится сам, как только они ответят")
	}

	if m.State().Kind == Off {
		step("VPN", "выключен", false)
		d.TurnOn = true
		return verdict("VPN выключен", "Всё остальное в порядке, осталось его включить")
	}
	m.TurnOff(true)
	m.TurnOn(true)
	state := m.waitOn(ctx, m.Timings.RestartWait)
	if state.Kind != On {
		step("VPN", "не подключился", false)
		return verdict("VPN не подключился", "Серверы отвечают, но соединение не установилось. Перезагрузите компьютер, а если не поможет, попробуйте другой сервер")
	}
	step("VPN", "работает через «"+state.ServerName+"»", true)
	d.Good = true
	return verdict("VPN переподключён и работает", "Если что-то всё равно не открывается, попробуйте другой сервер или добавьте для этого сайта своё правило")
}

func (m *Manager) hopeless() string { return (&session{Manager: m}).hopeless() }

func (m *Manager) waitOn(ctx context.Context, limit time.Duration) State {
	deadline := time.Now().Add(limit)
	for {
		state := m.State()
		if state.Kind != Connecting || time.Now().After(deadline) || ctx.Err() != nil {
			return state
		}
		pause(ctx, 100*time.Millisecond)
	}
}

// internet — открываются ли напрямую зарубежные и российские сайты.
func (m *Manager) internet(ctx context.Context) (foreign, russian bool) {
	urls := append([]string{russianURL}, m.CheckURLs...)
	answers := make([]chan bool, len(urls))
	for i, url := range urls {
		answers[i] = make(chan bool, 1)
		go func() { answers[i] <- m.reach(ctx, url) }()
	}
	for i := range urls {
		ok := <-answers[i]
		if i == 0 {
			russian = ok
		} else {
			foreign = foreign || ok
		}
	}
	return
}

func (m *Manager) reach(ctx context.Context, url string) bool {
	if m.Reach != nil {
		return m.Reach(ctx, url)
	}
	engine, err := m.Engine()
	if err != nil {
		return false
	}
	client, err := engine.Client(nil)
	if err != nil {
		return false
	}
	defer client.CloseIdleConnections()
	ctx, cancel := context.WithTimeout(ctx, m.Timings.CheckTimeout)
	defer cancel()
	request, err := http.NewRequestWithContext(ctx, http.MethodHead, url, nil)
	if err != nil {
		return false
	}
	response, err := client.Do(request)
	if err != nil {
		return false
	}
	response.Body.Close()
	return true
}
