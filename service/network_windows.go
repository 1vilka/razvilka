package main

import (
	"golang.org/x/sys/windows"
	"golang.zx2c4.com/wireguard/windows/tunnel/winipcfg"

	"github.com/1vilka/core/core"
)

// online — есть ли выход в интернет помимо нашего туннеля.
func online() bool {
	name, err := gateway()
	return err != nil || name != "" // не знаем — пробуем
}

// physical — через что компьютер выходит в интернет помимо нашего туннеля; пусто — сети нет.
func physical() string {
	name, _ := gateway()
	return name
}

func gateway() (name string, err error) {
	routes, err := winipcfg.GetIPForwardTable2(windows.AF_INET)
	if err != nil {
		return "", err
	}
	best := uint32(0)
	for i := range routes {
		if routes[i].DestinationPrefix.PrefixLength != 0 {
			continue
		}
		adapter, err := routes[i].InterfaceLUID.Interface()
		if err != nil || adapter.Alias() == core.TunName || adapter.OperStatus != winipcfg.IfOperStatusUp {
			continue
		}
		metric := routes[i].Metric
		if ip, err := routes[i].InterfaceLUID.IPInterface(windows.AF_INET); err == nil {
			metric += ip.Metric
		}
		if name == "" || metric < best {
			name, best = adapter.Alias(), metric
		}
	}
	return name, nil
}

// watchNetwork зовёт changed при смене сети: подключили Wi-Fi, выдернули кабель.
func watchNetwork(changed func()) (stop func(), err error) {
	callback, err := winipcfg.RegisterRouteChangeCallback(func(_ winipcfg.MibNotificationType, route *winipcfg.MibIPforwardRow2) {
		if route != nil && route.DestinationPrefix.PrefixLength == 0 {
			changed()
		}
	})
	if err != nil {
		return nil, err
	}
	return func() { callback.Unregister() }, nil
}
