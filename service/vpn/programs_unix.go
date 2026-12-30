//go:build !windows

package vpn

import (
	"path/filepath"
	"strings"
)

const caseless = false

// Своя папка есть у программ из /opt, /usr/lib/<имя>, /usr/share/<имя>, у приложений macOS и у установленных в домашнюю.
func sharedFolder(folder string) bool {
	switch name := filepath.Base(folder); {
	case strings.HasSuffix(folder, ".app"):
		return false
	case name == "bin" || name == "sbin" || name == "lib" || name == "lib64" || name == "libexec" || name == "opt" || name == "share":
		return true
	case name == "Desktop" || name == "Downloads" || name == "Documents" || name == "Applications" || strings.HasSuffix(name, "-linux-gnu"):
		return true
	}
	parent := filepath.Dir(folder)
	return parent == "/" || parent == "/home" || parent == "/Users"
}
