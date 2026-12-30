package update

import (
	"bytes"
	"context"
	"crypto/ed25519"
	"crypto/rand"
	"errors"
	"fmt"
	"net/http"
	"net/http/httptest"
	"os"
	"path/filepath"
	"strings"
	"sync/atomic"
	"testing"
	"time"
)

const fileName = "razvilka.exe"

type fakeGitHub struct {
	version string
	file    []byte
	sig     []byte
	cut     atomic.Int64 // сколько байт отдать до обрыва; 0 — всё
	ranges  []string
	loads   int
}

func (p *fakeGitHub) ServeHTTP(w http.ResponseWriter, r *http.Request) {
	here := "http://" + r.Host
	switch r.URL.Path {
	case "/latest":
		if p.version == "" {
			http.NotFound(w, r)
			return
		}
		fmt.Fprintf(w, `{"tag_name":%q,"body":"Новое\r\n","assets":[{"name":"other.deb","size":1,"browser_download_url":"x"},{"name":%q,"size":%d,"browser_download_url":%q},{"name":%q,"size":89,"browser_download_url":%q}]}`,
			"v"+p.version, fileName, len(p.file), here+"/file", fileName+signatureExtension, here+"/sig")
		return
	case "/sig":
		w.Write(p.sig)
		return
	}
	p.loads++
	p.ranges = append(p.ranges, r.Header.Get("Range"))
	from := 0
	fmt.Sscanf(r.Header.Get("Range"), "bytes=%d-", &from)
	w.Header().Set("Content-Length", fmt.Sprint(len(p.file)-from))
	if from > 0 {
		w.WriteHeader(http.StatusPartialContent)
	}
	body := p.file[from:]
	if cut := p.cut.Swap(0); cut > 0 {
		w.Write(body[:cut])
		w.(http.Flusher).Flush()
		panic(http.ErrAbortHandler)
	}
	w.Write(body)
}

func setup(t *testing.T, version string, signedAs string) (*Updater, *fakeGitHub, *[]string, ed25519.PrivateKey) {
	public, private, _ := ed25519.GenerateKey(nil)
	program := make([]byte, 1<<20)
	rand.Read(program)
	p := &fakeGitHub{version: version, file: program, sig: Sign(private, signedAs, fileName, program)}
	server := httptest.NewServer(p)
	t.Cleanup(server.Close)
	ran := &[]string{}
	u := &Updater{
		Dir: filepath.Join(t.TempDir(), "update"), Version: "1.2.0", FileName: func(string) string { return fileName }, key: public, latestURL: server.URL + "/latest",
		Run: func(path string) error { *ran = append(*ran, path); return nil },
	}
	return u, p, ran, private
}

func TestUpdate(t *testing.T) {
	u, p, ran, _ := setup(t, "1.3.0", "1.3.0")
	ctx := context.Background()
	p.cut.Store(300_000)
	u.Check(ctx)
	if s := u.State(); s == nil || s.Ready || s.Version != "1.3.0" || s.Notes != "Новое" {
		t.Fatalf("после обрыва: %+v", s)
	}
	u.Check(ctx)
	if s := u.State(); s == nil || !s.Ready || s.Progress != 0 {
		t.Fatalf("не докачалось: %+v", s)
	}
	if len(p.ranges) != 2 || !strings.HasPrefix(p.ranges[1], "bytes=") {
		t.Error("скачивалось заново:", p.ranges)
	}
	u.Check(ctx) // только что проверяли
	if err := u.Install(ctx); err != nil || len(*ran) != 1 || p.loads != 2 {
		t.Fatal(err, *ran, p.loads)
	}
	if !u.State().Installing {
		t.Error("установка не видна")
	}
	got, _ := os.ReadFile((*ran)[0])
	if !bytes.Equal(got, p.file) {
		t.Error("запущен не тот файл")
	}
	// Служба запустилась уже новой
	next := &Updater{Dir: u.Dir, Version: "1.3.0", FileName: u.FileName, latestURL: u.latestURL, key: u.key}
	if !next.Started() || next.Started() {
		t.Error("окно должно открыться ровно один раз")
	}
	next.Check(ctx)
	if _, err := os.Stat(u.Dir); next.State() != nil || !os.IsNotExist(err) {
		t.Error("старый установщик не убран")
	}
}

func TestForeignFilesAreRejected(t *testing.T) {
	cases := map[string]func(*Updater, *fakeGitHub, ed25519.PrivateKey){
		"изменён байт":            func(_ *Updater, p *fakeGitHub, _ ed25519.PrivateKey) { p.file[1000] ^= 1 },
		"старая версия как новая": func(_ *Updater, p *fakeGitHub, k ed25519.PrivateKey) { p.sig = Sign(k, "1.1.0", fileName, p.file) },
		"чужой ключ": func(_ *Updater, p *fakeGitHub, _ ed25519.PrivateKey) {
			_, other, _ := ed25519.GenerateKey(nil)
			p.sig = Sign(other, "1.3.0", fileName, p.file)
		},
		"под чужим именем":              func(_ *Updater, p *fakeGitHub, k ed25519.PrivateKey) { p.sig = Sign(k, "1.3.0", "other.deb", p.file) },
		"без подписи":                   func(_ *Updater, p *fakeGitHub, _ ed25519.PrivateKey) { p.sig = nil },
		"наш настоящий ключ не подошёл": func(u *Updater, _ *fakeGitHub, _ ed25519.PrivateKey) { u.key = nil },
	}
	for name, spoil := range cases {
		t.Run(name, func(t *testing.T) {
			u, p, ran, key := setup(t, "1.3.0", "1.3.0")
			spoil(u, p, key)
			u.Check(context.Background())
			if s := u.State(); s != nil && s.Ready {
				t.Error("принято")
			}
			if u.Install(context.Background()) == nil || len(*ran) > 0 {
				t.Error("запущено")
			}
		})
	}
	// Подменили уже скачанный и проверенный файл
	u, _, ran, _ := setup(t, "1.3.0", "1.3.0")
	u.Check(context.Background())
	path := u.installer(u.release)
	os.WriteFile(path, []byte("MZ evil"), 0o600)
	if err := u.Install(context.Background()); err != nil || len(*ran) != 1 {
		t.Fatal(err)
	}
	if verify(u.key, "1.3.0", fileName, path) != nil {
		t.Error("запущен подменённый файл")
	}
}

func TestNothingToUpdate(t *testing.T) {
	for _, version := range []string{"", "1.2.0", "1.1.9", "чушь", "../../x"} {
		u, p, _, _ := setup(t, version, version)
		u.Check(context.Background())
		if u.State() != nil || p.loads != 0 || u.Install(context.Background()) == nil {
			t.Errorf("%q предложена", version)
		}
	}
	u, _, _, _ := setup(t, "1.3.0", "1.3.0")
	u.Run = func(string) error { return errors.New("нет") }
	u.Check(context.Background())
	if u.Install(context.Background()) == nil || u.State().Installing {
		t.Error("ошибка запуска не замечена")
	}
}

func TestCode(t *testing.T) {
	for version, want := range map[string]int{"1.3.0": 10300, "1.12.3": 11203, "2.0.0": 20000, "dev": 0, "1.3": 0, "1.100.0": 0} {
		if got := Code(version); got != want {
			t.Error(version, got)
		}
	}
	if publicKey() == nil {
		t.Error("ключ в программе повреждён")
	}
}

func TestCheckNow(t *testing.T) {
	u, p, _, private := setup(t, "", "1.3.0")
	ctx := context.Background()
	if found, err := u.CheckNow(ctx); found != "" || err != nil {
		t.Fatal(found, err)
	}
	u.busy.Lock() // ждём фоновую проверку: по расписанию следующая была бы через несколько часов
	u.checkedAt = time.Now()
	u.busy.Unlock()

	p.version, p.file = "1.3.0", []byte("новая")
	p.sig = Sign(private, "1.3.0", fileName, p.file)
	if found, err := u.CheckNow(ctx); found != "1.3.0" || err != nil {
		t.Fatal(found, err)
	}
	for range 100 {
		if state := u.State(); state != nil && state.Ready {
			break
		}
		time.Sleep(20 * time.Millisecond)
	}
	if state := u.State(); state == nil || !state.Ready {
		t.Error("не скачалась сама", state)
	}
}
