package update

import (
	"context"
	"encoding/json"
	"errors"
	"fmt"
	"io"
	"net/http"
	"os"
	"strings"
	"time"
)

// Repository — где лежат выпуски.
const Repository = "1vilka/razvilka"

const (
	latestURL    = "https://api.github.com/repos/" + Repository + "/releases/latest"
	stallTimeout = 30 * time.Second
	signatureMax = 1 << 10
)

// Release — выпуск на GitHub и файл в нём для этого компьютера.
type Release struct {
	Version string
	Notes   string
	Name    string // имя файла
	Size    int64
	URL     string
	SigURL  string
}

// latest возвращает nil, если выпусков ещё нет или в последнем нет файла для этого компьютера.
func (u *Updater) latest(ctx context.Context) (*Release, error) {
	ctx, cancel := context.WithTimeout(ctx, 20*time.Second)
	defer cancel()
	response, err := u.get(ctx, u.url(), 0)
	if err != nil {
		return nil, err
	}
	defer response.Body.Close()
	if response.StatusCode == http.StatusNotFound {
		return nil, nil
	}
	var answer struct {
		Tag    string `json:"tag_name"`
		Body   string
		Assets []struct {
			Name string
			Size int64
			URL  string `json:"browser_download_url"`
		}
	}
	if response.StatusCode != http.StatusOK {
		return nil, fmt.Errorf("GitHub ответил %d", response.StatusCode)
	}
	if err := json.NewDecoder(io.LimitReader(response.Body, 4<<20)).Decode(&answer); err != nil {
		return nil, err
	}
	release := &Release{Version: strings.TrimPrefix(answer.Tag, "v"), Notes: strings.TrimSpace(strings.ReplaceAll(answer.Body, "\r\n", "\n"))}
	if Code(release.Version) == 0 {
		return nil, nil
	}
	release.Name = u.FileName(release.Version)
	for _, asset := range answer.Assets {
		switch asset.Name {
		case release.Name:
			release.Size, release.URL = asset.Size, asset.URL
		case release.Name + signatureExtension:
			release.SigURL = asset.URL
		}
	}
	if release.URL == "" || release.SigURL == "" {
		return nil, nil
	}
	return release, nil
}

func (u *Updater) url() string {
	if u.latestURL != "" {
		return u.latestURL
	}
	return latestURL
}

func (u *Updater) get(ctx context.Context, url string, from int64) (*http.Response, error) {
	request, err := http.NewRequestWithContext(ctx, http.MethodGet, url, nil)
	if err != nil {
		return nil, err
	}
	request.Header.Set("User-Agent", "Razvilka")
	if from > 0 {
		request.Header.Set("Range", fmt.Sprintf("bytes=%d-", from))
	}
	return http.DefaultClient.Do(request)
}

func (u *Updater) downloadSignature(ctx context.Context, release *Release, path string) error {
	ctx, cancel := context.WithTimeout(ctx, stallTimeout)
	defer cancel()
	response, err := u.get(ctx, release.SigURL, 0)
	if err != nil {
		return err
	}
	defer response.Body.Close()
	if response.StatusCode != http.StatusOK {
		return fmt.Errorf("GitHub ответил %d", response.StatusCode)
	}
	data, err := io.ReadAll(io.LimitReader(response.Body, signatureMax))
	if err != nil {
		return err
	}
	return os.WriteFile(path, data, 0o600)
}

// download дописывает файл с того места, где прошлая загрузка оборвалась.
func (u *Updater) download(ctx context.Context, release *Release, path string, progress func(int64)) error {
	file, err := os.OpenFile(path, os.O_CREATE|os.O_WRONLY, 0o600)
	if err != nil {
		return err
	}
	defer file.Close()
	info, err := file.Stat()
	if err != nil {
		return err
	}
	done := info.Size()
	if done == release.Size {
		return nil
	}
	if done > release.Size {
		if err := file.Truncate(0); err != nil {
			return err
		}
		done = 0
	}
	// Общего срока нет: на медленной сети файл качается долго. Обрываем, только если данные перестали идти
	ctx, cancel := context.WithCancel(ctx)
	defer cancel()
	stalled := time.AfterFunc(stallTimeout, cancel)
	defer stalled.Stop()
	response, err := u.get(ctx, release.URL, done)
	if err != nil {
		return err
	}
	defer response.Body.Close()
	switch {
	case response.StatusCode == http.StatusPartialContent && done > 0:
	case response.StatusCode == http.StatusOK:
		if err := file.Truncate(0); err != nil {
			return err
		}
		done = 0
	default:
		return fmt.Errorf("GitHub ответил %d", response.StatusCode)
	}
	if _, err := file.Seek(done, io.SeekStart); err != nil {
		return err
	}
	buffer := make([]byte, 64<<10)
	for {
		n, err := response.Body.Read(buffer)
		if n > 0 {
			stalled.Reset(stallTimeout)
			if done += int64(n); done > release.Size {
				return errors.New("файл больше обещанного")
			}
			if _, err := file.Write(buffer[:n]); err != nil {
				return err
			}
			progress(done)
		}
		if err == io.EOF {
			if done < release.Size {
				return io.ErrUnexpectedEOF
			}
			return nil
		}
		if err != nil {
			return err
		}
	}
}
