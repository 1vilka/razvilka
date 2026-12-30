// Package ipc — канал между окном и службой: по одному JSON в строке.
package ipc

import (
	"bufio"
	"encoding/json"
	"net"
	"sync"
)

type Request struct {
	ID   int             `json:"id"`
	Do   string          `json:"do"`
	Args json.RawMessage `json:"args"`
}

type Response struct {
	ID     int    `json:"id"`
	Error  string `json:"error,omitempty"`
	Result any    `json:"result,omitempty"`
}

type Server struct {
	Handle func(client *Client, request Request) (any, error)
	Status func() any // снимок состояния: отправляется сразу после подключения и при каждом изменении

	mu      sync.Mutex
	clients map[*Client]struct{}
}

type Client struct {
	conn net.Conn
	mu   sync.Mutex // целиком пишет только один
	poke chan struct{}
	Done chan struct{} // закрывается, когда окно отключилось
}

func (s *Server) Serve(listener net.Listener) error {
	s.mu.Lock()
	s.clients = map[*Client]struct{}{}
	s.mu.Unlock()
	for {
		conn, err := listener.Accept()
		if err != nil {
			return err
		}
		client := &Client{conn: conn, poke: make(chan struct{}, 1), Done: make(chan struct{})}
		client.poke <- struct{}{}
		s.mu.Lock()
		s.clients[client] = struct{}{}
		s.mu.Unlock()
		go s.push(client)
		go s.read(client)
	}
}

// Changed просит разослать новое состояние. Частые изменения склеиваются.
func (s *Server) Changed() {
	s.mu.Lock()
	defer s.mu.Unlock()
	for client := range s.clients {
		select {
		case client.poke <- struct{}{}:
		default:
		}
	}
}

func (s *Server) push(client *Client) {
	for {
		select {
		case <-client.poke:
			client.Send(map[string]any{"status": s.Status()})
		case <-client.Done:
			return
		}
	}
}

func (s *Server) read(client *Client) {
	defer func() {
		s.mu.Lock()
		delete(s.clients, client)
		s.mu.Unlock()
		close(client.Done)
		client.conn.Close()
	}()
	lines := bufio.NewScanner(client.conn)
	lines.Buffer(nil, 256<<10)
	for lines.Scan() {
		var request Request
		if json.Unmarshal(lines.Bytes(), &request) != nil {
			return
		}
		go func() {
			response := Response{ID: request.ID}
			result, err := s.Handle(client, request)
			if err != nil {
				response.Error = err.Error()
			}
			response.Result = result
			client.Send(response)
		}()
	}
}

func (c *Client) Send(message any) {
	data, err := json.Marshal(message)
	if err != nil {
		return
	}
	c.mu.Lock()
	defer c.mu.Unlock()
	if _, err := c.conn.Write(append(data, '\n')); err != nil {
		c.conn.Close()
	}
}
