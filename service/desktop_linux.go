package main

import (
	"errors"
	"os/exec"
)

const dataDir = "/var/lib/razvilka"

// Вид пакета, задаётся при сборке: -ldflags "-X main.packaging=deb"
var packaging string

func installerName(version string) string {
	return "razvilka-" + version + map[string]string{"deb": ".deb", "rpm": ".rpm", "arch": ".pkg.tar.zst"}[packaging]
}

// runInstaller ставит пакет отдельной задачей systemd: вместе со службой завершается всё, что она запустила.
func runInstaller(path string) error {
	// Подпись мы проверили сами, а своей подписи rpm у пакета нет
	commands := map[string][]string{
		"deb": {"dpkg", "-i", path}, "rpm": {"rpm", "-U", "--replacepkgs", "--nosignature", path}, "arch": {"pacman", "-U", "--noconfirm", path},
	}
	command, ok := commands[packaging]
	if !ok {
		return errors.New("неизвестный вид пакета")
	}
	return exec.Command("systemd-run", append([]string{"--collect", "--unit=razvilka-update"}, command...)...).Run()
}
