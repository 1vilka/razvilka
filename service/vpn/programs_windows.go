package vpn

import (
	"os"
	"path/filepath"
	"strings"
)

const caseless = true // C:\X и c:\x — один файл

func sharedFolder(folder string) bool {
	lower := strings.ToLower(folder)
	if len(lower) <= 3 || strings.HasPrefix(lower+`\`, strings.ToLower(os.Getenv("SystemRoot"))+`\`) {
		return true
	}
	switch filepath.Base(lower) {
	case "program files", "program files (x86)", "programs", "desktop", "downloads", "documents", "bin":
		return true
	}
	return false
}
