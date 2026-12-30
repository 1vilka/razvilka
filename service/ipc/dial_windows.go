package ipc

import (
	"context"
	"net"

	"github.com/Microsoft/go-winio"
)

func Dial(ctx context.Context, name string) (net.Conn, error) {
	return winio.DialPipeContext(ctx, name)
}
