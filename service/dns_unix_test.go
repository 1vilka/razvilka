//go:build !windows

package main

import (
	"net"
	"testing"
	"time"
)

func TestFirstGoodAnswerWins(t *testing.T) {
	reply := func(code byte) []byte { return []byte{0, 1, 0x81, 0x80 | code} }
	ask := func(codes ...byte) (byte, time.Duration) {
		a := &answers{got: make(chan []byte, 4), closed: make(chan struct{}), deadline: time.Now().Add(3 * time.Second), conns: make([]net.Conn, 3)}
		for _, code := range codes {
			a.got <- reply(code)
		}
		start, buffer := time.Now(), make([]byte, 16)
		if _, err := a.Read(buffer); err != nil {
			t.Fatal(err)
		}
		return buffer[3] & 15, time.Since(start)
	}
	if code, _ := ask(3, 2, 0); code != 0 {
		t.Error("отказ перебил правильный ответ")
	}
	if code, took := ask(3, 3, 3); code != 3 || took > 100*time.Millisecond {
		t.Error("все ответили, а мы ждём", code, took)
	}
	if code, took := ask(3); code != 3 || took > time.Second {
		t.Error("молчащие серверы не должны задерживать надолго", code, took)
	}
}
