package main

import (
	"os"
	"os/exec"
	"path/filepath"
	"strings"
	"unsafe"

	"golang.org/x/sys/windows"
)

func installerName(version string) string { return "razvilka-setup-" + version + ".exe" }

// runInstaller ставит обновление. Установщик переживает остановку службы: Windows не завершает её дочерние процессы.
func runInstaller(path string) error {
	command := exec.Command(path, "/VERYSILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/LOG="+filepath.Join(filepath.Dir(path), "install.log"))
	if err := command.Start(); err != nil {
		return err
	}
	return command.Process.Release()
}

// openWindow показывает окно людям, которые сейчас за компьютером. Сама служба живёт отдельно от рабочих столов,
// поэтому окно запускается от имени вошедшего пользователя, с его обычными правами.
func openWindow() error {
	exe, err := os.Executable()
	if err != nil {
		return err
	}
	window := filepath.Join(filepath.Dir(exe), "Razvilka.exe")
	var list *windows.WTS_SESSION_INFO
	var count uint32
	if err := windows.WTSEnumerateSessions(0, 0, 1, &list, &count); err != nil {
		return err
	}
	defer windows.WTSFreeMemory(uintptr(unsafe.Pointer(list)))
	var last error
	for _, session := range unsafe.Slice(list, count) {
		if session.State == windows.WTSActive {
			if err := openWindowIn(session.SessionID, window); err != nil {
				last = err
			}
		}
	}
	return last
}

func openWindowIn(session uint32, window string) error {
	var token windows.Token
	if err := windows.WTSQueryUserToken(session, &token); err != nil {
		return err
	}
	defer token.Close()
	variables, err := token.Environ(false)
	if err != nil {
		return err
	}
	block, err := windows.UTF16FromString(strings.Join(variables, "\x01") + "\x01")
	if err != nil {
		return err
	}
	for i := range block { // внутри блока строки разделяет ноль, а UTF16FromString его не пропускает
		if block[i] == 1 {
			block[i] = 0
		}
	}
	command, err := windows.UTF16PtrFromString(`"` + window + `"`)
	if err != nil {
		return err
	}
	desktop, err := windows.UTF16PtrFromString(`winsta0\default`)
	if err != nil {
		return err
	}
	startup := windows.StartupInfo{Desktop: desktop}
	startup.Cb = uint32(unsafe.Sizeof(startup))
	var process windows.ProcessInformation
	if err := windows.CreateProcessAsUser(token, nil, command, nil, nil, false, windows.CREATE_UNICODE_ENVIRONMENT,
		&block[0], nil, &startup, &process); err != nil {
		return err
	}
	windows.CloseHandle(process.Thread)
	return windows.CloseHandle(process.Process)
}
