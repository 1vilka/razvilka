// Package vpn решает, через какой сервер идёт связь, и держит её.
package vpn

import (
	"encoding/json"
	"os"
	"sync"

	"github.com/1vilka/core/core"
)

// Saved — подключения и выбор пользователя. Хранится одним файлом, доступным только системе.
type Saved struct {
	Servers    []Server    `json:"servers"`
	PinnedID   string      `json:"pinnedId,omitempty"`   // пусто — «Авто»
	Wanted     bool        `json:"wanted,omitempty"`     // включил пользователь: после перезагрузки включаем сами
	ForeignAll bool        `json:"foreignAll,omitempty"` // российские сайты тоже через VPN
	DirectApps []string    `json:"directApps,omitempty"`
	Sites      []core.Site `json:"sites,omitempty"`
	Apps       []core.App  `json:"apps,omitempty"` // программы со своим подключением
	TCP        string      `json:"tcp,omitempty"`  // id сервера для остального; пусто — основной
	UDP        string      `json:"udp,omitempty"`
	BlockAds   bool        `json:"blockAds,omitempty"`
	Share      bool        `json:"share,omitempty"` // прокси для приставки и телевизора в домашней сети
}

type Store struct {
	path  string
	mu    sync.Mutex
	saved Saved
}

func OpenStore(path string) *Store {
	s := &Store{path: path}
	if data, err := os.ReadFile(path); err == nil {
		if json.Unmarshal(data, &s.saved) != nil {
			s.saved = Saved{}
		}
	}
	return s
}

func (s *Store) Get() Saved {
	s.mu.Lock()
	defer s.mu.Unlock()
	return s.saved
}

// Update меняет сохранённое. Срезы внутри Saved нельзя править на месте: их уже могли прочитать.
func (s *Store) Update(change func(*Saved)) error {
	s.mu.Lock()
	defer s.mu.Unlock()
	change(&s.saved)
	data, err := json.Marshal(s.saved)
	if err != nil {
		return err
	}
	// Сначала рядом, потом замена: отключение света не оставит половину файла
	if err := os.WriteFile(s.path+".new", data, 0o600); err != nil {
		return err
	}
	return os.Rename(s.path+".new", s.path)
}
