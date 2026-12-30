// Подписывает установщик, подпись кладёт рядом в .ed25519: go run ./tools/sign <ключ> <версия> <файл>. Ключ создаётся один раз: go run ./tools/sign -new <ключ>.
package main

import (
	"crypto/ed25519"
	"encoding/base64"
	"fmt"
	"log"
	"os"
	"path/filepath"

	"razvilka/service/tools/key"
	"razvilka/service/update"
)

func main() {
	log.SetFlags(0)
	if len(os.Args) == 3 && os.Args[1] == "-new" {
		public, private, err := ed25519.GenerateKey(nil)
		check(err)
		// O_EXCL: существующий ключ затирать нельзя
		file, err := os.OpenFile(os.Args[2], os.O_CREATE|os.O_EXCL|os.O_WRONLY, 0o600)
		check(err)
		_, err = file.WriteString(base64.StdEncoding.EncodeToString(private.Seed()) + "\n")
		check(err)
		check(file.Close())
		fmt.Println(base64.StdEncoding.EncodeToString(public))
		return
	}
	if len(os.Args) != 4 {
		log.Fatal("sign <ключ> <версия> <файл>")
	}
	private, err := key.Read(os.Args[1])
	check(err)
	if update.Code(os.Args[2]) == 0 {
		log.Fatal("Версия должна быть вида 1.3.0")
	}
	file, err := os.ReadFile(os.Args[3])
	check(err)
	check(os.WriteFile(os.Args[3]+".ed25519", update.Sign(private, os.Args[2], filepath.Base(os.Args[3]), file), 0o644))
}

func check(err error) {
	if err != nil {
		log.Fatal(err)
	}
}
