//go:build !windows

package main

import (
	"context"
	"log"
	"os"
	"os/signal"
	"syscall"
	"time"

	"razvilka/service/ipc"
)

func runService() error {
	if err := secureFolder(dataDir); err != nil {
		return err // лучше не работать, чем оставить ключи открытыми
	}
	stop, err := start(dataDir, ipc.Address, true)
	if err != nil {
		return err
	}
	ctx, cancel := signal.NotifyContext(context.Background(), syscall.SIGTERM, os.Interrupt)
	defer cancel()
	go watchSleep(ctx)
	<-ctx.Done()
	stop()
	return nil
}

func secureFolder(path string) error {
	if err := os.MkdirAll(path, 0o700); err != nil {
		return err
	}
	return os.Chmod(path, 0o700)
}

// watchSleep: во сне обычные часы идут, а внутренние стоят. Разошлись — компьютер проснулся, и связь пора проверить.
func watchSleep(ctx context.Context) {
	const step = 5 * time.Second
	for last := time.Now(); ; {
		select {
		case <-ctx.Done():
			return
		case <-time.After(step):
		}
		now := time.Now()
		if now.Round(0).Sub(last.Round(0))-now.Sub(last) > step {
			log.Println("Компьютер проснулся")
			running.manager.Wake()
		}
		last = now
	}
}

// openWindow: окно само перезапускается, когда видит службу новее себя.
func openWindow() error { return nil }
