//go:build !windows

package main

import (
	"context"
	"errors"
	"net"
	"net/netip"
	"os"
	"strings"
	"sync"
	"time"
)

// systemDNS — серверы, которые система получила от роутера или настроил пользователь.
func systemDNS() []string {
	var found []string
	for _, path := range []string{"/run/systemd/resolve/resolv.conf", "/etc/resolv.conf"} {
		data, _ := os.ReadFile(path)
		for line := range strings.Lines(string(data)) {
			fields := strings.Fields(line)
			if len(fields) < 2 || fields[0] != "nameserver" {
				continue
			}
			// IPv6 закрыт, а 127.0.0.53 и подобные ведут обратно в туннель
			if ip, err := netip.ParseAddr(fields[1]); err == nil && ip.Is4() && !ip.IsLoopback() {
				found = append(found, fields[1])
			}
		}
		if len(found) > 0 {
			break
		}
	}
	return found
}

// answers — соединение, которое отправляет вопрос сразу всем серверам и отдаёт первый ответ: какой-то из них провайдер
// может блокировать, и ждать его незачем.
type answers struct {
	net.PacketConn // только чтобы Go понял, что это UDP
	conns          []net.Conn
	got            chan []byte
	once           sync.Once
	closed         chan struct{}
	deadline       time.Time
	refusal        []byte
}

const secondOpinion = 700 * time.Millisecond

func askAll(ctx context.Context, dialer *net.Dialer, network string, servers []string) (net.Conn, error) {
	if !strings.HasPrefix(network, "udp") {
		var last error
		for _, server := range servers {
			conn, err := dialer.DialContext(ctx, "tcp4", net.JoinHostPort(server, "53"))
			if err == nil {
				return conn, nil
			}
			last = err
		}
		return nil, last
	}
	a := &answers{got: make(chan []byte, len(servers)), closed: make(chan struct{})}
	var last error
	for _, server := range servers {
		conn, err := dialer.DialContext(ctx, "udp4", net.JoinHostPort(server, "53"))
		if err != nil {
			last = err
			continue
		}
		a.conns = append(a.conns, conn)
		go func() {
			buffer := make([]byte, 4096)
			for {
				n, err := conn.Read(buffer)
				if err != nil {
					return
				}
				select {
				case a.got <- append([]byte{}, buffer[:n]...):
				case <-a.closed:
					return
				}
			}
		}()
	}
	if len(a.conns) == 0 {
		return nil, last
	}
	return a, nil
}

func (a *answers) Write(question []byte) (int, error) {
	err := errors.New("нет серверов")
	for _, conn := range a.conns {
		if _, e := conn.Write(question); e == nil {
			err = nil
		}
	}
	return len(question), err
}

func (a *answers) Read(to []byte) (int, error) {
	timer := time.NewTimer(time.Until(a.deadline))
	defer timer.Stop()
	for refused := 0; ; {
		select {
		case answer := <-a.got:
			// Отказ одного ещё не значит, что адреса нет: домашний роутер может знать больше других, а провайдер — врать
			if len(answer) > 3 && answer[3]&15 != 0 {
				if refused++; refused < len(a.conns) {
					a.refusal = answer
					timer.Reset(min(secondOpinion, time.Until(a.deadline)))
					continue
				}
			}
			return copy(to, answer), nil
		case <-timer.C:
			if a.refusal != nil {
				return copy(to, a.refusal), nil
			}
			return 0, os.ErrDeadlineExceeded
		case <-a.closed:
			return 0, net.ErrClosed
		}
	}
}

func (a *answers) Close() error {
	a.once.Do(func() {
		close(a.closed)
		for _, conn := range a.conns {
			conn.Close()
		}
	})
	return nil
}

func (a *answers) SetDeadline(t time.Time) error      { a.deadline = t; return nil }
func (a *answers) SetReadDeadline(t time.Time) error  { a.deadline = t; return nil }
func (a *answers) SetWriteDeadline(t time.Time) error { return nil }
func (a *answers) LocalAddr() net.Addr                { return a.conns[0].LocalAddr() }
func (a *answers) RemoteAddr() net.Addr               { return a.conns[0].RemoteAddr() }

func online() bool { return physical() != "" }
