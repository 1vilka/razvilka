package ipc

import (
	"net"

	"github.com/Microsoft/go-winio"
)

const Address = `\\.\pipe\app.razvilka.vpn`

// Команды принимаются только от системы, администраторов и тех, кто сидит за компьютером; по сети — нет.
const access = "D:P(D;;GA;;;NU)(A;;GA;;;SY)(A;;GA;;;BA)(A;;GRGW;;;IU)"

func Listen(name string) (net.Listener, error) {
	return winio.ListenPipe(name, &winio.PipeConfig{SecurityDescriptor: access})
}
