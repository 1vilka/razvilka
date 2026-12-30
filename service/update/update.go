package update

import (
	"context"
	"crypto/ed25519"
	"errors"
	"log"
	"os"
	"path/filepath"
	"strings"
	"sync"
	"time"
)

const (
	checkEvery = 6 * time.Hour
	maxSize    = 200 << 20
	markerName = "installing" // какую версию ставим: после перезапуска служба по нему откроет окно
)

type Updater struct {
	Dir     string // внутри закрытой папки: иначе проверенный файл можно подменить перед запуском
	Version string
	// FileName — как в выпуске называется установщик для этого компьютера
	FileName func(version string) string
	Run      func(installer string) error
	OnChange func()

	key       ed25519.PublicKey // пусто — PublicKey
	latestURL string            // для тестов
	busy      sync.Mutex
	mu        sync.Mutex
	release   *Release
	state     State
	checkedAt time.Time
}

// State уходит в окно. nil вместо него — обновлений нет.
type State struct {
	Version    string  `json:"version"`
	Notes      string  `json:"notes,omitempty"`
	Ready      bool    `json:"ready"`
	Progress   float64 `json:"progress,omitempty"` // 0…1, пока скачивается
	Installing bool    `json:"installing,omitempty"`
	Error      string  `json:"error,omitempty"`
}

func (u *Updater) State() *State {
	u.mu.Lock()
	defer u.mu.Unlock()
	if u.release == nil {
		return nil
	}
	state := u.state
	return &state
}

func (u *Updater) set(release *Release, change func(*State)) {
	u.mu.Lock()
	before, had := u.state, u.release != nil
	if u.release = release; release == nil {
		u.state = State{}
	} else {
		u.state.Version, u.state.Notes = release.Version, release.Notes
		change(&u.state)
	}
	changed := u.state != before || had != (release != nil)
	u.mu.Unlock()
	if changed && u.OnChange != nil {
		u.OnChange()
	}
}

// Started вызывается при запуске службы. true — нас только что перезапустил установщик, и окно надо открыть снова.
func (u *Updater) Started() bool {
	marker := filepath.Join(u.Dir, markerName)
	version, err := os.ReadFile(marker)
	if err != nil {
		return false
	}
	os.Remove(marker)
	if string(version) != u.Version {
		log.Printf("Обновление до %s не поставилось", version)
	}
	return true
}

// Loop ищет новую версию и скачивает её заранее, чтобы установка заняла секунды.
func (u *Updater) Loop(ctx context.Context) {
	timer := time.NewTimer(time.Minute) // сразу после запуска сеть занята подключением
	defer timer.Stop()
	for {
		select {
		case <-ctx.Done():
			return
		case <-timer.C:
			u.Check(ctx)
			timer.Reset(30 * time.Minute)
		}
	}
}

// Check можно вызывать часто: в сеть ходит раз в несколько часов, а при неудаче — в следующий раз.
func (u *Updater) Check(ctx context.Context) { u.check(ctx, false) }

// CheckNow — проверка по просьбе человека, без оглядки на расписание. Возвращает новую версию, пусто — стоит последняя.
// Скачивание идёт само, его ход виден в State.
func (u *Updater) CheckNow(ctx context.Context) (string, error) {
	if Code(u.Version) == 0 {
		return "", errors.New("Эта сборка не обновляется")
	}
	// Замок не нужен: он бывает занят, пока идёт скачивание, а ответить надо сразу
	release, err := u.latest(ctx)
	if err != nil {
		return "", errors.New("GitHub не отвечает. Проверьте интернет и попробуйте ещё раз")
	}
	go u.check(context.Background(), true)
	if !u.newer(release) {
		return "", nil
	}
	return release.Version, nil
}

func (u *Updater) newer(release *Release) bool {
	return release != nil && Code(release.Version) > Code(u.Version) && release.Size > 0 && release.Size <= maxSize
}

func (u *Updater) check(ctx context.Context, now bool) {
	if !u.busy.TryLock() {
		return
	}
	defer u.busy.Unlock()
	if Code(u.Version) == 0 || !now && time.Since(u.checkedAt) < checkEvery {
		return
	}
	release, err := u.latest(ctx)
	if err != nil {
		return
	}
	if !u.newer(release) {
		u.checkedAt = time.Now()
		os.RemoveAll(u.Dir)
		u.set(nil, nil)
		return
	}
	if u.fetch(ctx, release) == nil {
		u.checkedAt = time.Now()
	}
}

// Install ставит новую версию. Установщик остановит службу и запустит её уже обновлённой.
func (u *Updater) Install(ctx context.Context) error {
	u.busy.Lock()
	defer u.busy.Unlock()
	u.mu.Lock()
	release := u.release
	u.mu.Unlock()
	if release == nil {
		return errors.New("Обновлений нет")
	}
	// Скачанный файл проверяется ещё раз прямо перед запуском
	err := verify(u.publicKey(), release.Version, release.Name, u.installer(release))
	if err != nil {
		if err = u.fetch(ctx, release); err != nil {
			return errors.New("Не удалось скачать. Проверьте интернет и попробуйте ещё раз")
		}
	}
	u.set(release, func(s *State) { s.Installing, s.Error = true, "" })
	err = os.WriteFile(filepath.Join(u.Dir, markerName), []byte(release.Version), 0o600)
	if err == nil {
		err = u.Run(u.installer(release))
	}
	if err != nil {
		log.Println("Установщик не запустился:", err)
		u.set(release, func(s *State) { s.Installing = false })
		return errors.New("Не удалось запустить установку. Попробуйте ещё раз")
	}
	// Удачная установка завершит эту службу раньше
	time.AfterFunc(installTimeout, func() {
		u.set(release, func(s *State) {
			s.Installing, s.Error = false, "Обновление не поставилось. Попробуйте ещё раз"
		})
	})
	return nil
}

var installTimeout = 2 * time.Minute

func (u *Updater) publicKey() ed25519.PublicKey {
	if u.key != nil {
		return u.key
	}
	return publicKey()
}

func (u *Updater) installer(release *Release) string {
	return filepath.Join(u.Dir, release.Name)
}

func (u *Updater) fetch(ctx context.Context, release *Release) error {
	path := u.installer(release)
	if verify(u.publicKey(), release.Version, release.Name, path) == nil {
		u.set(release, func(s *State) { s.Ready = true })
		return nil
	}
	if err := os.MkdirAll(u.Dir, 0o700); err != nil {
		return err
	}
	part := path + ".part"
	files, _ := os.ReadDir(u.Dir)
	for _, file := range files { // остатки прошлых версий
		if name := filepath.Join(u.Dir, file.Name()); !strings.EqualFold(name, part) {
			os.Remove(name)
		}
	}
	u.set(release, func(s *State) { s.Ready, s.Error = false, "" })
	shown := 0.0
	err := u.download(ctx, release, part, func(done int64) {
		if progress := float64(done) / float64(release.Size); progress-shown >= 0.02 || progress == 1 {
			shown = progress
			u.set(release, func(s *State) { s.Progress = progress })
		}
	})
	if err == nil {
		err = u.downloadSignature(ctx, release, part+signatureExtension)
	}
	if err == nil {
		if err = verify(u.publicKey(), release.Version, release.Name, part); err != nil {
			os.Remove(part) // скачан целиком, но не то: докачивать нечего
		} else {
			if err = os.Rename(part+signatureExtension, path+signatureExtension); err == nil {
				err = os.Rename(part, path)
			}
		}
	}
	if err != nil {
		log.Println("Обновление не скачалось:", err)
	}
	u.set(release, func(s *State) { s.Ready, s.Progress = err == nil, 0 })
	return err
}
