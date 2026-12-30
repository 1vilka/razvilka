// Package update обновляет программу с GitHub. Служба работает с правами системы, поэтому запускает только файл,
// подписанный нашим ключом: взломанный аккаунт или подменённый файл ничего поставить не сможет.
package update

import (
	"crypto/ed25519"
	"crypto/sha256"
	"encoding/base64"
	"fmt"
	"io"
	"os"
	"regexp"
	"strconv"
	"strings"
)

// PublicKey — пара к keys/update.key. Менять нельзя: уже установленные программы перестанут обновляться.
const PublicKey = "M1zLzIbRo4Z/ZU9RXW9rsK1pemEC4O+VHri+RqTTeVY="

func publicKey() ed25519.PublicKey {
	key, err := base64.StdEncoding.DecodeString(PublicKey)
	if err != nil || len(key) != ed25519.PublicKeySize {
		return nil
	}
	return key
}

// Подпись лежит рядом с установщиком в файле .ed25519: сами пакеты лишних байтов не терпят.
// Имя файла и версия входят в подпись, поэтому старый файл не выдать за новый.

func message(version, name string, hash []byte) []byte {
	return fmt.Appendf(nil, "Razvilka %s %s %x", version, name, hash)
}

// Sign возвращает содержимое файла .ed25519.
func Sign(key ed25519.PrivateKey, version, name string, file []byte) []byte {
	hash := sha256.Sum256(file)
	return []byte(base64.StdEncoding.EncodeToString(ed25519.Sign(key, message(version, name, hash[:]))) + "\n")
}

// verify проверяет, что файл подписан нашим ключом, под этим именем и именно для этой версии.
func verify(key ed25519.PublicKey, version, name, path string) error {
	text, err := os.ReadFile(path + signatureExtension)
	if err != nil {
		return err
	}
	signature, err := base64.StdEncoding.DecodeString(strings.TrimSpace(string(text)))
	if err != nil || len(key) != ed25519.PublicKeySize {
		return fmt.Errorf("подписи нет")
	}
	file, err := os.Open(path)
	if err != nil {
		return err
	}
	defer file.Close()
	hash := sha256.New()
	if _, err := io.Copy(hash, file); err != nil {
		return err
	}
	if !ed25519.Verify(key, message(version, name, hash.Sum(nil)), signature) {
		return fmt.Errorf("подпись не наша")
	}
	return nil
}

// Не .sig: pacman принимает его за подпись PGP и отказывается ставить пакет.
const signatureExtension = ".ed25519"

var versionFormat = regexp.MustCompile(`^(\d{1,3})\.(\d{1,2})\.(\d{1,2})$`)

// Code — номер версии для сравнения: 1.3.0 → 10300. 0 — это не версия.
func Code(version string) int {
	m := versionFormat.FindStringSubmatch(version)
	if m == nil {
		return 0
	}
	code := 0
	for _, part := range m[1:] {
		n, _ := strconv.Atoi(part)
		code = code*100 + n
	}
	return code
}
