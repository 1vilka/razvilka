package vpn

import "github.com/1vilka/core/link"

// Server — одно подключение: строка в списке. URI — ссылка vless:// или файл .conf целиком.
type Server struct {
	ID      string `json:"id"`
	Name    string `json:"name"`
	Details string `json:"details"`
	URI     string `json:"uri"`
}

func (s Server) Link() link.Link { return link.Parse(s.URI) }

// SameAs — тот же сервер с теми же настройками, даже если ссылка записана иначе.
func (s Server) SameAs(other Server) bool {
	if s.URI == other.URI {
		return true
	}
	a, b := s.Link(), other.Link()
	return a != nil && b != nil && a.Identity() == b.Identity()
}
