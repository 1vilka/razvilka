package main

import (
	"errors"
	"log"
	"net"
	"os"
	"os/exec"

	"github.com/vishvananda/netlink"
	"golang.org/x/sys/unix"

	"github.com/1vilka/core/core"
)

const (
	dnsTable    = 5252
	dnsPriority = 5252
)

// physical — через что компьютер выходит в интернет помимо нашего туннеля; пусто — сети нет.
func physical() string {
	routes, err := netlink.RouteListFiltered(netlink.FAMILY_V4, &netlink.Route{Table: unix.RT_TABLE_MAIN}, netlink.RT_FILTER_TABLE)
	if err != nil {
		return ""
	}
	best, metric := "", 0
	for _, route := range routes {
		if route.Dst != nil {
			if ones, _ := route.Dst.Mask.Size(); ones != 0 {
				continue
			}
		}
		link, err := net.InterfaceByIndex(route.LinkIndex)
		if err != nil || link.Name == core.TunName || link.Flags&net.FlagRunning == 0 {
			continue
		}
		if best == "" || route.Priority < metric {
			best, metric = link.Name, route.Priority
		}
	}
	return best
}

func bindTo(fd int, name string) error { return unix.BindToDevice(fd, name) }

// protect заворачивает в туннель все запросы DNS, даже к роутеру, до которого есть прямой маршрут, и закрывает IPv6.
// Правила не зависят от того, кто в этом дистрибутиве отвечает за DNS. Соединения ядра привязаны к настоящей сети,
// поэтому их это не касается.
func protect() error {
	link, err := netlink.LinkByName(core.TunName)
	if err != nil {
		return err
	}
	// Ответ «от роутера» придёт из туннеля: строгая проверка обратного пути его бы отбросила
	os.WriteFile("/proc/sys/net/ipv4/conf/"+core.TunName+"/rp_filter", []byte("2"), 0)
	everything := &net.IPNet{IP: net.IPv4zero, Mask: net.CIDRMask(0, 32)}
	if err := netlink.RouteReplace(&netlink.Route{LinkIndex: link.Attrs().Index, Dst: everything, Table: dnsTable}); err != nil {
		return err
	}
	for _, rule := range rules() {
		if err := netlink.RuleAdd(rule); err != nil && !(rule.Family == netlink.FAMILY_V6 && noIPv6(err)) {
			return err
		}
	}
	if err := netlink.RouteReplace(closedIPv6()); err != nil && !noIPv6(err) {
		return err
	}
	pointResolved()
	return nil
}

func rules() []*netlink.Rule {
	var all []*netlink.Rule
	for _, family := range []int{netlink.FAMILY_V4, netlink.FAMILY_V6} {
		rule := netlink.NewRule()
		rule.Family, rule.Priority, rule.Dport = family, dnsPriority, netlink.NewRulePortRange(53, 53)
		if rule.Table = dnsTable; family == netlink.FAMILY_V6 {
			rule.Table, rule.Type = 0, unix.FR_ACT_UNREACHABLE
		}
		all = append(all, rule)
	}
	return all
}

// closedIPv6: программы сразу получают отказ и переходят на IPv4. Домашней сети это не касается.
func closedIPv6() *netlink.Route {
	return &netlink.Route{Dst: &net.IPNet{IP: net.IPv6zero, Mask: net.CIDRMask(0, 128)}, Type: unix.RTN_UNREACHABLE,
		Priority: 1, Family: netlink.FAMILY_V6, Table: unix.RT_TABLE_MAIN}
}

func noIPv6(err error) bool {
	return errors.Is(err, unix.EAFNOSUPPORT) || errors.Is(err, unix.EOPNOTSUPP) || errors.Is(err, unix.EACCES) || errors.Is(err, unix.ENODEV)
}

// pointResolved: systemd-resolved шлёт вопросы прямо в сетевую карту, мимо правил, поэтому его надо попросить отдельно.
func pointResolved() {
	if _, err := os.Stat("/run/systemd/resolve/stub-resolv.conf"); err != nil {
		return
	}
	for _, args := range [][]string{
		{"dns", core.TunName, "1.1.1.1", "8.8.8.8"}, {"domain", core.TunName, "~."}, {"default-route", core.TunName, "yes"}, {"flush-caches"},
	} {
		if output, err := exec.Command("resolvectl", args...).CombinedOutput(); err != nil {
			log.Printf("resolvectl %s: %v %s", args[0], err, output)
		}
	}
}

func cleanNetwork() {
	for _, rule := range rules() {
		for netlink.RuleDel(rule) == nil {
		}
	}
	netlink.RouteDel(closedIPv6())
}

// watchNetwork зовёт changed при смене сети: подключили Wi-Fi, выдернули кабель.
func watchNetwork(changed func()) (stop func(), err error) {
	done := make(chan struct{})
	updates := make(chan netlink.RouteUpdate, 16)
	if err := netlink.RouteSubscribe(updates, done); err != nil {
		return nil, err
	}
	go func() {
		for update := range updates {
			ones := 0
			if update.Dst != nil {
				ones, _ = update.Dst.Mask.Size()
			}
			if ones == 0 && update.Table == unix.RT_TABLE_MAIN && update.Type != unix.RTN_UNREACHABLE {
				changed()
			}
		}
	}()
	return func() { close(done) }, nil
}
