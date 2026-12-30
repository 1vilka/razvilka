package main

import (
	"os/exec"
	"runtime"
	"syscall"
)

const dataDir = "/Library/Application Support/Razvilka"

func installerName(version string) string {
	if runtime.GOARCH == "arm64" {
		return "razvilka-" + version + "-arm64.pkg"
	}
	return "razvilka-" + version + "-x64.pkg"
}

// runInstaller: установщик в своей группе процессов, иначе launchd завершит его вместе со службой.
func runInstaller(path string) error {
	command := exec.Command("/usr/sbin/installer", "-pkg", path, "-target", "/")
	command.SysProcAttr = &syscall.SysProcAttr{Setsid: true}
	if err := command.Start(); err != nil {
		return err
	}
	return command.Process.Release()
}
