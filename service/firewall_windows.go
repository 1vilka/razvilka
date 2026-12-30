package main

import (
	"log"
	"os"
	"os/exec"
	"path/filepath"
	"strconv"

	"golang.org/x/sys/windows"

	"github.com/1vilka/core/core"
)

const firewallRule = "Razvilka share" // это имя знает и установщик: при удалении программы убирает правило

// openFirewall пускает к раздаче соседей по домашней сети. Профиль любой: домашнюю сеть Windows часто считает общественной.
func openFirewall(open bool) {
	exe, err := os.Executable()
	if err != nil {
		return
	}
	netsh := func(args ...string) error {
		system, err := windows.GetSystemDirectory()
		if err != nil {
			return err
		}
		return exec.Command(filepath.Join(system, "netsh.exe"), append([]string{"advfirewall", "firewall"}, args...)...).Run()
	}
	netsh("delete", "rule", "name="+firewallRule)
	if !open {
		return
	}
	if err := netsh("add", "rule", "name="+firewallRule, "dir=in", "action=allow", "protocol=TCP", "localport="+strconv.Itoa(core.SharePort),
		"remoteip=localsubnet", "profile=any", "program="+exe); err != nil {
		log.Println("Брандмауэр не открылся для раздачи:", err)
	}
}
