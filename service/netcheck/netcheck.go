// Package netcheck — экран «Проверка»: каким сайты видят компьютер и какая скорость.
package netcheck

import (
	"context"
	"encoding/json"
	"io"
	"net/http"
	"strings"
	"sync"
	"sync/atomic"
	"time"
)

type SeenAs struct {
	IP       string `json:"ip"`
	Place    string `json:"place"`
	Provider string `json:"provider"`
}

const (
	streams  = 3
	warmUp   = time.Second
	duration = 5 * time.Second
	maxDown  = 40_000_000
	maxUp    = 20_000_000
	speedURL = "https://speed.cloudflare.com"
)

// Look возвращает nil, если ни один из сервисов не ответил.
func Look(ctx context.Context, client *http.Client) *SeenAs {
	ctx, cancel := context.WithTimeout(ctx, 14*time.Second)
	defer cancel()
	if seen := parseIPWho(get(ctx, client, "https://ipwho.is/?lang=ru")); seen != nil {
		return seen
	}
	return parseSypex(get(ctx, client, "https://api.sypexgeo.net/json/"))
}

func get(ctx context.Context, client *http.Client, url string) []byte {
	ctx, cancel := context.WithTimeout(ctx, 7*time.Second)
	defer cancel()
	request, _ := http.NewRequestWithContext(ctx, http.MethodGet, url, nil)
	response, err := client.Do(request)
	if err != nil {
		return nil
	}
	defer response.Body.Close()
	if response.StatusCode != http.StatusOK {
		return nil
	}
	body, _ := io.ReadAll(io.LimitReader(response.Body, 64<<10))
	return body
}

func parseIPWho(body []byte) *SeenAs {
	var data struct {
		Success       bool
		IP            string
		Country, City string
		Connection    struct{ ISP string }
	}
	if json.Unmarshal(body, &data) != nil || !data.Success || data.IP == "" {
		return nil
	}
	return &SeenAs{data.IP, join(data.Country, data.City), data.Connection.ISP}
}

func parseSypex(body []byte) *SeenAs {
	type name struct {
		Name string `json:"name_ru"`
	}
	var data struct {
		IP            string
		Country, City name
	}
	if json.Unmarshal(body, &data) != nil || data.IP == "" {
		return nil
	}
	return &SeenAs{IP: data.IP, Place: join(data.Country.Name, data.City.Name)}
}

func join(parts ...string) string {
	var filled []string
	for _, part := range parts {
		if part != "" {
			filled = append(filled, part)
		}
	}
	return strings.Join(filled, ", ")
}

// Download и Upload измеряют Мбит/с; progress получает текущее значение несколько раз в секунду. 0 — не удалось.
func Download(ctx context.Context, client *http.Client, progress func(float64)) float64 {
	return measure(ctx, maxDown, progress, func(ctx context.Context, count *atomic.Int64) {
		request, _ := http.NewRequestWithContext(ctx, http.MethodGet, speedURL+"/__down?bytes=40000000", nil)
		response, err := client.Do(request)
		if err != nil {
			return
		}
		defer response.Body.Close()
		if response.StatusCode == http.StatusOK {
			io.Copy(counter{count}, response.Body)
		}
	})
}

func Upload(ctx context.Context, client *http.Client, progress func(float64)) float64 {
	return measure(ctx, maxUp, progress, func(ctx context.Context, count *atomic.Int64) {
		body := io.TeeReader(io.LimitReader(zeros{}, maxUp), counter{count})
		request, _ := http.NewRequestWithContext(ctx, http.MethodPost, speedURL+"/__up", body)
		request.ContentLength = maxUp
		if response, err := client.Do(request); err == nil {
			response.Body.Close()
		}
	})
}

type counter struct{ total *atomic.Int64 }

func (c counter) Write(p []byte) (int, error) { c.total.Add(int64(len(p))); return len(p), nil }

type zeros struct{}

func (zeros) Read(p []byte) (int, error) { clear(p); return len(p), nil }

// Первая секунда не в счёт: соединение разгоняется. Останавливается по времени или по лимиту трафика.
func measure(ctx context.Context, limit int64, progress func(float64), stream func(context.Context, *atomic.Int64)) float64 {
	ctx, cancel := context.WithTimeout(ctx, warmUp+duration)
	defer cancel()
	var total atomic.Int64
	var streaming sync.WaitGroup
	for range streams {
		streaming.Go(func() { stream(ctx, &total) })
	}
	finished := make(chan struct{})
	go func() { streaming.Wait(); close(finished) }()
	defer func() { cancel(); <-finished }()

	start := time.Now()
	from, skipped, speed := start, int64(0), 0.0
	ticker := time.NewTicker(200 * time.Millisecond)
	defer ticker.Stop()
	for {
		done := false
		select {
		case <-ticker.C:
		case <-finished:
			done = true
		}
		now, received := time.Now(), total.Load()
		if from == start && now.Sub(start) >= warmUp {
			from, skipped = now, received
		} else if received > skipped {
			speed = float64(received-skipped) * 8 / 1e6 / now.Sub(from).Seconds()
			progress(speed)
		}
		if done || received >= limit {
			return speed
		}
	}
}
