// Служба Razvilka: держит VPN независимо от окна, поэтому он работает и до входа в систему, и после закрытия программы.
package main

import (
	"context"
	"flag"
	"io"
	"log"
	"os"
	"os/signal"
	"path/filepath"

	"razvilka/service/agent"
	"razvilka/service/ipc"
)

var version = "dev"

func main() {
	dev := flag.Bool("dev", false, "запуск без установки: не меняет сеть компьютера, данные рядом с программой")
	pipe := flag.String("pipe", ipc.Address, "имя канала")
	args := os.Args[1:]
	mcp := len(args) > 0 && args[0] == "mcp" // «razvilka-service mcp» запускает ИИ-агент, это не служба
	if mcp {
		args = args[1:]
	}
	flag.CommandLine.Parse(args)
	if mcp {
		if err := agent.Run(context.Background(), version, *pipe); err != nil {
			log.Fatal(err)
		}
		return
	}

	exe, err := os.Executable()
	if err != nil {
		log.Fatal(err)
	}
	// Списки российских сайтов (а в Windows и wintun.dll) лежат рядом с программой
	os.Setenv("XRAY_LOCATION_ASSET", filepath.Dir(exe))

	if *dev {
		stop, err := start(filepath.Join(filepath.Dir(exe), "data"), *pipe, false)
		if err != nil {
			log.Fatal(err)
		}
		interrupted := make(chan os.Signal, 1)
		signal.Notify(interrupted, os.Interrupt)
		<-interrupted
		stop()
		return
	}
	if err := runService(); err != nil {
		log.Fatal(err)
	}
}

func start(dataDir, pipe string, tun bool) (stop func(), err error) {
	if err := os.MkdirAll(dataDir, 0o700); err != nil {
		return nil, err
	}
	logs, err := openLog(filepath.Join(dataDir, "razvilka.log"))
	if err != nil {
		return nil, err
	}
	log.SetOutput(io.MultiWriter(logs, os.Stderr))
	log.Println("Запуск", version)

	if tun {
		cleanNetwork() // прошлый запуск мог оборваться
	}
	a := newApp(dataDir, tun)
	listener, err := ipc.Listen(pipe)
	if err != nil {
		return nil, err
	}
	go a.server.Serve(listener)
	unwatch, err := watchNetwork(func() {
		a.manager.Wake()
		a.server.Changed() // адрес для раздачи мог смениться
	})
	if err != nil {
		return nil, err
	}
	running = a
	a.manager.TurnOn(false)
	if a.updater.Started() {
		if err := openWindow(); err != nil {
			log.Println("Окно после обновления не открылось:", err)
		}
	}
	ctx, cancel := context.WithCancel(context.Background())
	go a.updater.Loop(ctx)
	return func() {
		cancel()
		a.manager.TurnOff(true)
		unwatch()
		listener.Close()
	}, nil
}

var running *app

// Журнал не растёт бесконечно: больше мегабайта — прошлый уходит в .old.
func openLog(path string) (*os.File, error) {
	if info, err := os.Stat(path); err == nil && info.Size() > 1<<20 {
		os.Rename(path, path+".old")
	}
	return os.OpenFile(path, os.O_CREATE|os.O_APPEND|os.O_WRONLY, 0o600)
}
