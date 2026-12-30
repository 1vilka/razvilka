package vpn

import (
	"bytes"
	"image/png"
	"strings"
	"testing"
)

func TestLinkCode(t *testing.T) {
	m, _, _ := setup(t, "a")
	own := func(uri string) { m.save(func(s *Saved) { s.Servers = []Server{{ID: "own/1", URI: uri}} }) }
	own("vless://id@host:443#Дом")
	code, err := m.LinkCode("own/1")
	if err != nil {
		t.Fatal(err)
	}
	if _, err := png.Decode(bytes.NewReader(code)); err != nil {
		t.Error(err)
	}
	own("vless://" + strings.Repeat("я", 3000))
	if _, err := m.LinkCode("own/1"); err == nil {
		t.Error("слишком длинная ссылка")
	}
}
