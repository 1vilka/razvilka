package main

import (
	"errors"
	"log"
	"os"
	"path/filepath"

	"golang.org/x/sys/windows/svc"

	"razvilka/service/ipc"
)

const serviceName = "Razvilka"

func runService() error {
	if inService, err := svc.IsWindowsService(); err != nil || !inService {
		return errors.New("Это служба Razvilka, её запускает Windows")
	}
	return svc.Run(serviceName, &handler{})
}

type handler struct{}

func (*handler) Execute(_ []string, requests <-chan svc.ChangeRequest, status chan<- svc.Status) (bool, uint32) {
	status <- svc.Status{State: svc.StartPending}
	dataDir := filepath.Join(os.Getenv("ProgramData"), "Razvilka")
	if err := secureFolder(dataDir); err != nil {
		return true, 2 // лучше не работать, чем оставить ключи открытыми
	}
	stop, err := start(dataDir, ipc.Address, true)
	if err != nil {
		log.Println("Служба не запустилась:", err)
		return true, 1
	}
	accepts := svc.AcceptStop | svc.AcceptShutdown | svc.AcceptPowerEvent
	status <- svc.Status{State: svc.Running, Accepts: accepts}
	for request := range requests {
		switch request.Cmd {
		case svc.Interrogate:
			status <- request.CurrentStatus
		case svc.PowerEvent:
			running.manager.Wake() // компьютер проснулся: связь почти наверняка надо восстановить
		case svc.Stop, svc.Shutdown:
			status <- svc.Status{State: svc.StopPending, WaitHint: uint32(stopTimeout.Milliseconds())}
			stop()
			return false, 0
		}
	}
	return false, 0
}
