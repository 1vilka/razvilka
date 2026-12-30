package vpn

import (
	"context"
	"time"

	"github.com/1vilka/core/vless"
)

const dead = -1

// wsBonus — фора WebSocket: он лучше переживает блокировки.
const wsBonus = 80

type answer struct {
	server Server
	delay  int64
}

func (m *Manager) probe(ctx context.Context, servers []Server) <-chan answer {
	answers := make(chan answer, len(servers))
	engine, err := m.Engine()
	for _, server := range servers {
		go func() {
			delay := int64(dead)
			if err == nil {
				ctx, cancel := context.WithTimeout(ctx, m.Timings.CheckTimeout)
				defer cancel()
				if took, err := engine.Measure(ctx, server.Link(), m.CheckURLs[0]); err == nil {
					delay = max(took.Milliseconds(), 1)
				}
			}
			if ctx.Err() == nil {
				m.mu.Lock()
				m.delays[server.ID] = delay
				m.mu.Unlock()
				m.notify()
			}
			answers <- answer{server, delay}
		}()
	}
	return answers
}

// best — лучший из ответивших или nil. Мёртвых не ждёт: после первого ответа остальным даётся ещё немного
// времени. Сервер preferred побеждает, если отвечает; его ждём дольше.
func (m *Manager) best(ctx context.Context, servers []Server, preferred string, patience time.Duration) *Server {
	answers := m.probe(ctx, servers)
	waitPreferred := false
	for _, server := range servers {
		waitPreferred = waitPreferred || server.ID == preferred
	}
	var alive []answer
	var first time.Time
	for range servers {
		var timeout <-chan time.Time
		if len(alive) > 0 {
			wait := m.Timings.Grace
			if waitPreferred {
				wait = patience
			}
			timeout = time.After(time.Until(first.Add(wait)))
		}
		select {
		case a := <-answers:
			if a.server.ID == preferred {
				if a.delay != dead {
					return &a.server
				}
				waitPreferred = false
			}
			if a.delay != dead {
				if len(alive) == 0 {
					first = time.Now()
				}
				alive = append(alive, a)
			}
		case <-timeout:
			return pickBest(alive)
		case <-ctx.Done():
			return nil
		}
	}
	return pickBest(alive)
}

func pickBest(alive []answer) *Server {
	var best *answer
	for i := range alive {
		if best == nil || score(alive[i]) < score(*best) {
			best = &alive[i]
		}
	}
	if best == nil {
		return nil
	}
	return &best.server
}

func score(a answer) int64 {
	if server, ok := a.server.Link().(*vless.Link); ok && server.Network() == "ws" {
		return a.delay - wsBonus
	}
	return a.delay
}
