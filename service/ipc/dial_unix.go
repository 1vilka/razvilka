//go:build !windows

package ipc

import (
	"context"
	"net"
)

func Dial(ctx context.Context, name string) (net.Conn, error) {
	return new(net.Dialer).DialContext(ctx, "unix", name)
}
