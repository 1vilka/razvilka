//go:build !windows

package ipc

import (
	"net"
	"os"
	"path/filepath"
)

const Address = "/var/run/razvilka/razvilka.sock"

// Listen: команды принимаются от людей и от root, но не от служебных учётных записей.
func Listen(name string) (net.Listener, error) {
	if err := os.MkdirAll(filepath.Dir(name), 0o755); err != nil {
		return nil, err
	}
	os.Remove(name) // остаётся, если служба оборвалась
	listener, err := net.Listen("unix", name)
	if err != nil {
		return nil, err
	}
	if err := os.Chmod(name, 0o666); err != nil {
		listener.Close()
		return nil, err
	}
	return people{listener}, nil
}

type people struct{ net.Listener }

func (l people) Accept() (net.Conn, error) {
	for {
		conn, err := l.Listener.Accept()
		if err != nil {
			return nil, err
		}
		if uid, err := peer(conn.(*net.UnixConn)); err == nil && (uid == 0 || uid == uint32(os.Getuid()) || uid >= firstPerson && uid < 65534) {
			return conn, nil
		}
		conn.Close()
	}
}
