package agent

import (
	"context"
	"errors"
	"net"
	"os"
	"slices"
	"strings"
	"sync"
	"testing"

	"github.com/modelcontextprotocol/go-sdk/mcp"

	"razvilka/service/ipc"
)

// fake — служба, которая запоминает команды.
type fake struct {
	mu     sync.Mutex
	asked  []string
	status map[string]any
}

func (f *fake) commands() []string {
	f.mu.Lock()
	defer f.mu.Unlock()
	return slices.Clone(f.asked)
}

func connect(t *testing.T, f *fake) *mcp.ClientSession {
	listener, err := net.Listen("tcp", "127.0.0.1:0")
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { listener.Close() })
	service := &ipc.Server{
		Status: func() any { return f.status },
		Handle: func(client *ipc.Client, r ipc.Request) (any, error) {
			f.mu.Lock()
			f.asked = append(f.asked, r.Do+" "+string(r.Args))
			f.mu.Unlock()
			switch r.Do {
			case "speed":
				client.Send(map[string]any{"id": r.ID, "progress": map[string]any{"kind": "down", "speed": 1}})
				return map[string]float64{"down": 50, "up": 20}, nil
			case "site":
				return nil, errors.New("Не похоже на адрес сайта")
			}
			return nil, nil
		},
	}
	go service.Serve(listener)

	ctx := context.Background()
	ours, theirs := mcp.NewInMemoryTransports()
	server := newServer("1.0.0", func(ctx context.Context) (net.Conn, error) {
		return new(net.Dialer).DialContext(ctx, "tcp", listener.Addr().String())
	})
	if _, err := server.Connect(ctx, ours, nil); err != nil {
		t.Fatal(err)
	}
	session, err := mcp.NewClient(&mcp.Implementation{Name: "test"}, nil).Connect(ctx, theirs, nil)
	if err != nil {
		t.Fatal(err)
	}
	t.Cleanup(func() { session.Close() })
	return session
}

func call(t *testing.T, s *mcp.ClientSession, name string, args any) (text string, failed bool) {
	t.Helper()
	if args == nil {
		args = map[string]any{}
	}
	result, err := s.CallTool(context.Background(), &mcp.CallToolParams{Name: name, Arguments: args})
	if err != nil {
		t.Fatal(name, err)
	}
	return result.Content[0].(*mcp.TextContent).Text, result.IsError
}

func ready() *fake {
	return &fake{status: map[string]any{
		"version": "1.0.0", "state": map[string]any{"kind": "on", "serverId": "1"},
		"servers":    []any{map[string]any{"id": "1", "name": "Первый"}, map[string]any{"id": "own/2", "name": "Своя"}},
		"directApps": []string{"/old"}, "sites": []any{},
	}}
}

func TestMistakesDoNotReachService(t *testing.T) {
	f := ready()
	s := connect(t, f)
	for _, c := range []struct {
		tool string
		args map[string]any
	}{
		{"choose_server", map[string]any{"id": "нет такого"}},
		{"remove_link", map[string]any{"id": "нет такого"}},
		{"set_site_rule", map[string]any{"addresses": []string{"site.ru"}, "route": ""}},
		{"set_site_rule", map[string]any{"addresses": []string{"site.ru"}, "route": "нет такого"}},
		{"set_app_route", map[string]any{"path": "chrome.exe", "route": "1"}},
		{"set_app_route", map[string]any{"path": t.TempDir(), "route": "1"}},
		{"set_app_route", map[string]any{"path": t.TempDir(), "route": ""}},
		{"set_rest_route", map[string]any{"network": "udp", "route": ""}},
		{"set_rest_route", map[string]any{"network": "icmp", "route": "1"}},
		{"set_direct_app", map[string]any{"path": "chrome.exe", "direct": true}},
		{"set_direct_app", map[string]any{"path": t.TempDir(), "direct": true}},
	} {
		if text, failed := call(t, s, c.tool, c.args); !failed {
			t.Error(c.tool, c.args, text)
		}
	}
	if asked := f.commands(); len(asked) > 0 {
		t.Error(asked)
	}
}

func TestCommands(t *testing.T) {
	f := ready()
	s := connect(t, f)
	exe, _ := os.Executable()
	call(t, s, "choose_server", map[string]any{"id": "own/2"})
	call(t, s, "choose_server", map[string]any{"id": ""})
	call(t, s, "set_russian_direct", map[string]any{"enabled": false})
	call(t, s, "set_direct_app", map[string]any{"path": exe, "direct": true})
	asked := f.commands()
	if len(asked) != 4 || asked[0] != `pin {"id":"own/2"}` || asked[1] != `pin {"id":""}` || asked[2] != `russianDirect {"enabled":false}` {
		t.Fatal(asked)
	}
	if !strings.Contains(asked[3], `"/old",`) { // прежние программы остаются
		t.Error(asked[3])
	}
	if text, failed := call(t, s, "set_site_rule", map[string]any{"addresses": []string{"a", "b"}, "route": "block"}); !failed || !strings.Contains(text, "Не похоже") {
		t.Error("ошибка службы потерялась:", text)
	}
	call(t, s, "set_block_ads", map[string]any{"enabled": true})
	if asked := f.commands(); asked[5] != `blockAds {"enabled":true}` {
		t.Error(asked[5])
	}
	if asked := f.commands(); asked[4] != `site {"address":"a\nb","route":"block"}` {
		t.Error(asked[4])
	}
	call(t, s, "set_app_route", map[string]any{"path": exe, "route": "own/2"})
	call(t, s, "set_rest_route", map[string]any{"network": "udp", "route": "own/2"})
	call(t, s, "set_rest_route", map[string]any{"network": "udp", "route": "main"})
	if asked := f.commands(); !strings.Contains(asked[6], `"route":"own/2"`) || asked[7] != `rest {"method":"udp","route":"own/2"}` || asked[8] != `rest {"method":"udp","route":""}` {
		t.Error(asked[6:])
	}
	if text, failed := call(t, s, "speed_test", nil); failed || !strings.Contains(text, "50") {
		t.Error(text)
	}
}

func TestTurnOnWithNothingToUse(t *testing.T) {
	f := &fake{status: map[string]any{"state": map[string]any{"kind": "off"}, "servers": []any{}}}
	if text, failed := call(t, connect(t, f), "turn_on", nil); !failed || len(f.commands()) > 0 {
		t.Error(text, f.commands())
	}
}
