package main

import (
	"net"

	"github.com/1vilka/core/core"
)

type shareView struct {
	On      bool   `json:"on"`
	Address string `json:"address,omitempty"` // нет — компьютер не в домашней сети
	Port    int    `json:"port"`
	Trouble string `json:"trouble,omitempty"`
}

func (a *app) share() shareView {
	return shareView{On: a.manager.Store.Get().Share, Address: homeAddress(), Port: core.SharePort, Trouble: a.manager.ShareTrouble()}
}

// homeAddress — адрес этого компьютера в домашней сети; пусто — её нет, например интернет с модема.
func homeAddress() string {
	link, err := net.InterfaceByName(physical())
	if err != nil {
		return ""
	}
	addresses, _ := link.Addrs()
	for _, address := range addresses {
		if network, ok := address.(*net.IPNet); ok && network.IP.To4() != nil && network.IP.IsPrivate() {
			return network.IP.String()
		}
	}
	return ""
}
