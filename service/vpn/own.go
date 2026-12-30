package vpn

import (
	"errors"
	"log"
	"slices"

	"rsc.io/qr"

	"github.com/1vilka/core/amnezia"
	"github.com/1vilka/core/link"
)

// AddLinks добавляет свои серверы: ссылки vless:// по одной в строке, ключи vpn:// и файлы .conf из Amnezia целиком.
func (m *Manager) AddLinks(text string) error {
	found, err := link.ParseOwn(text)
	if err != nil {
		return err
	}
	engine, err := m.Engine()
	if err != nil {
		return err
	}
	var added []Server
	for _, own := range found {
		// Ядро проверяет ключи и остальные настройки
		if _, err := engine.Client(own.Link); err != nil {
			log.Println("Своя ссылка не подошла:", err)
			return errors.New("Ссылка повреждена или скопирована не целиком")
		}
		added = append(added, Server{ID: own.ID, Name: own.Name, Details: own.Details, URI: own.URI})
	}
	m.Change(func(s *Saved) {
		servers := slices.Clone(s.Servers)
		for _, server := range added {
			servers = slices.DeleteFunc(servers, func(x Server) bool { return x.ID == server.ID })
			servers = append(servers, server)
		}
		s.Servers = servers
	})
	go m.MeasureAll()
	return nil
}

// HasCode — можно ли показать QR-код. Ключ Amnezia работает только на одном устройстве, поэтому им не делимся.
func HasCode(server Server) bool { return !amnezia.Looks(server.URI) }

// LinkCode — QR-код ссылки, PNG.
func (m *Manager) LinkCode(id string) ([]byte, error) {
	for _, server := range m.Store.Get().Servers {
		if server.ID != id {
			continue
		}
		if !HasCode(server) {
			return nil, errors.New("Подключение Amnezia работает только на одном устройстве. Для телефона создайте в Amnezia отдельное")
		}
		code, err := qr.Encode(server.URI, qr.L)
		if err != nil {
			return nil, errors.New("Ссылка слишком длинная, в QR-код она не помещается")
		}
		return code.PNG(), nil
	}
	return nil, errors.New("Такой ссылки уже нет")
}

func (m *Manager) RemoveLink(id string) {
	m.Change(func(s *Saved) {
		s.Servers = slices.DeleteFunc(slices.Clone(s.Servers), func(x Server) bool { return x.ID == id })
		if s.PinnedID == id {
			s.PinnedID = ""
		}
		s.forget(id)
	})
	if len(m.Store.Get().Servers) == 0 {
		m.TurnOff(false)
	}
}
