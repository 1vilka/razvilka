//go:build !windows

package main

import (
	"context"
	"net"
	"syscall"
	"time"

	"github.com/1vilka/core/core"
	"razvilka/service/vpn"
)

type tunnel struct{ *core.Engine }

// startTunnel поднимает туннель и закрывает обходные пути: DNS провайдера и IPv6. Без защиты туннель не нужен.
func startTunnel(o core.Options) (vpn.Engine, error) {
	servers := systemDNS() // пока их не заслонил туннель
	engine, err := core.Start(o)
	if err != nil {
		return nil, err
	}
	if err := protect(); err != nil {
		cleanNetwork()
		engine.Close()
		return nil, err
	}
	resolveOutside(servers)
	return tunnel{engine}, nil
}

func (t tunnel) Close() error {
	cleanNetwork()
	net.DefaultResolver = &net.Resolver{}
	return t.Engine.Close()
}

// resolveOutside: адрес самого сервера нельзя узнавать через туннель, который без этого адреса не работает. Поэтому
// служба спрашивает DNS мимо туннеля. Go перебирает серверы сам, но берёт их из настроек системы, где уже мы.
func resolveOutside(servers []string) {
	servers = append(servers, "1.1.1.1", "8.8.8.8", "77.88.8.8")
	dialer := &net.Dialer{Timeout: 3 * time.Second, Control: func(_, _ string, raw syscall.RawConn) error {
		name := physical()
		if name == "" {
			return syscall.ENETUNREACH
		}
		var err error
		if e := raw.Control(func(fd uintptr) { err = bindTo(int(fd), name) }); e != nil {
			return e
		}
		return err
	}}
	net.DefaultResolver = &net.Resolver{PreferGo: true, Dial: func(ctx context.Context, network, _ string) (net.Conn, error) {
		return askAll(ctx, dialer, network, servers)
	}}
}
