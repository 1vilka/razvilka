package ipc

import (
	"context"
	"encoding/json"
	"errors"
	"net"
)

type incoming struct {
	ID       int             `json:"id"`
	Error    string          `json:"error"`
	Result   json.RawMessage `json:"result"`
	Progress json.RawMessage `json:"progress"`
	Status   json.RawMessage `json:"status"`
}

// Ask выполняет одну команду и закрывает соединение. Ответ разбирается в result, если он не nil.
// Пустая команда — только снимок состояния: служба присылает его сразу после подключения.
func Ask(ctx context.Context, conn net.Conn, do string, args, result any) error {
	defer conn.Close()
	defer context.AfterFunc(ctx, func() { conn.Close() })()
	err := ask(conn, do, args, result)
	if ctx.Err() != nil {
		return ctx.Err()
	}
	return err
}

func ask(conn net.Conn, do string, args, result any) error {
	const id = 1
	if do != "" {
		data, err := json.Marshal(map[string]any{"id": id, "do": do, "args": args})
		if err != nil {
			return err
		}
		if _, err := conn.Write(append(data, '\n')); err != nil {
			return errLost
		}
	}
	for messages := json.NewDecoder(conn); ; {
		var message incoming
		if messages.Decode(&message) != nil {
			return errLost
		}
		answer := message.Result
		switch {
		case do == "" && message.Status != nil:
			answer = message.Status
		case do == "" || message.ID != id || message.Progress != nil:
			continue
		case message.Error != "":
			return errors.New(message.Error)
		}
		if result == nil || answer == nil {
			return nil
		}
		return json.Unmarshal(answer, result)
	}
}

var errLost = errors.New("Служба Razvilka прервала связь. Попробуйте ещё раз")
