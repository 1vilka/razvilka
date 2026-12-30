package main

import (
	"encoding/json"
	"fmt"
	"log"
	"net"
	"os"
	"os/exec"
	"path/filepath"
	"strings"

	"golang.org/x/net/route"
	"golang.org/x/sys/unix"

	"github.com/1vilka/core/core"
)

// physical — через что компьютер выходит в интернет помимо нашего туннеля; пусто — сети нет.
func physical() string {
	data, err := route.FetchRIB(unix.AF_INET, route.RIBTypeRoute, 0)
	if err != nil {
		return ""
	}
	messages, err := route.ParseRIB(route.RIBTypeRoute, data)
	if err != nil {
		return ""
	}
	for _, message := range messages {
		m, ok := message.(*route.RouteMessage)
		if !ok || m.Flags&unix.RTF_UP == 0 || m.Flags&unix.RTF_GATEWAY == 0 || m.Flags&unix.RTF_IFSCOPE != 0 || len(m.Addrs) <= unix.RTAX_NETMASK {
			continue
		}
		to, ok := m.Addrs[unix.RTAX_DST].(*route.Inet4Addr)
		if !ok || to.IP != [4]byte{} {
			continue
		}
		if mask, ok := m.Addrs[unix.RTAX_NETMASK].(*route.Inet4Addr); ok && mask.IP != [4]byte{} {
			continue
		}
		if link, err := net.InterfaceByIndex(m.Index); err == nil && link.Name != core.TunName && link.Flags&net.FlagUp != 0 {
			return link.Name
		}
	}
	return ""
}

func bindTo(fd int, name string) error {
	link, err := net.InterfaceByName(name)
	if err != nil {
		return err
	}
	return unix.SetsockoptInt(fd, unix.IPPROTO_IP, unix.IP_BOUND_IF, link.Index)
}

const dnsBackup = "/Library/Application Support/Razvilka/dns.json"

// protect: в macOS DNS задаётся у каждого подключения отдельно, прежние настройки сохраняются в файл, чтобы вернуть их
// даже после обрыва. IPv6 закрывается маршрутами в никуда.
func protect() error {
	names, err := services()
	if err != nil {
		return err
	}
	before := map[string][]string{}
	for _, name := range names {
		output, err := run("networksetup", "-getdnsservers", name)
		if err != nil {
			continue
		}
		before[name] = []string{"Empty"}
		var addresses []string
		for _, field := range strings.Fields(output) {
			if net.ParseIP(field) != nil {
				addresses = append(addresses, field)
			}
		}
		if len(addresses) > 0 {
			before[name] = addresses
		}
	}
	data, err := json.Marshal(before)
	if err == nil {
		err = os.MkdirAll(filepath.Dir(dnsBackup), 0o700)
	}
	if err == nil {
		err = os.WriteFile(dnsBackup, data, 0o600)
	}
	if err != nil {
		return err
	}
	for name := range before {
		if _, err := run("networksetup", "-setdnsservers", name, "1.1.1.1", "8.8.8.8"); err != nil {
			return err
		}
	}
	for _, half := range ipv6Halves {
		if _, err := run("route", "-n", "add", "-inet6", half, "::1", "-blackhole"); err != nil {
			return err
		}
	}
	flushDNS()
	return nil
}

var ipv6Halves = []string{"::/1", "8000::/1"}

func cleanNetwork() {
	for _, half := range ipv6Halves {
		run("route", "-n", "delete", "-inet6", half, "::1")
	}
	data, err := os.ReadFile(dnsBackup)
	if err != nil {
		return
	}
	var before map[string][]string
	json.Unmarshal(data, &before)
	failed := false
	for name, servers := range before {
		if _, err := run("networksetup", append([]string{"-setdnsservers", name}, servers...)...); err != nil {
			log.Println("DNS не вернулся:", err)
			failed = true
		}
	}
	if !failed {
		os.Remove(dnsBackup)
	}
	flushDNS()
}

func services() ([]string, error) {
	output, err := run("networksetup", "-listallnetworkservices")
	if err != nil {
		return nil, err
	}
	var names []string
	for i, line := range strings.Split(strings.TrimSpace(output), "\n") {
		if i > 0 { // первая строка — пояснение; звёздочкой отмечены выключенные
			names = append(names, strings.TrimPrefix(line, "*"))
		}
	}
	return names, nil
}

func flushDNS() {
	run("dscacheutil", "-flushcache")
	run("killall", "-HUP", "mDNSResponder")
}

func run(name string, args ...string) (string, error) {
	output, err := exec.Command(name, args...).CombinedOutput()
	if err != nil {
		return "", fmt.Errorf("%s %s: %w %s", name, strings.Join(args, " "), err, output)
	}
	return string(output), nil
}

// watchNetwork зовёт changed при смене сети: подключили Wi-Fi, выдернули кабель.
func watchNetwork(changed func()) (stop func(), err error) {
	fd, err := unix.Socket(unix.AF_ROUTE, unix.SOCK_RAW, unix.AF_UNSPEC)
	if err != nil {
		return nil, err
	}
	unix.SetNonblock(fd, true)
	events := os.NewFile(uintptr(fd), "route")
	go func() {
		buffer, last := make([]byte, 64<<10), physical()
		for {
			if _, err := events.Read(buffer); err != nil {
				return
			}
			if now := physical(); now != last {
				last = now
				changed()
			}
		}
	}()
	return func() { events.Close() }, nil
}
