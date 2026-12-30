package vpn

import (
	"path/filepath"
	"strings"
)

// programFolders: многие программы работают несколькими процессами из своей папки, поэтому мимо VPN идёт вся папка.
// Общие папки, где лежат чужие программы, целиком не пускаем.
func programFolders(programs []string) []string {
	var rules []string
	for _, path := range programs {
		folder := filepath.Dir(path)
		if i := strings.Index(path, ".app/"); i >= 0 {
			folder = path[:i+len(".app")] // macOS: помощники браузера лежат в соседних папках внутри .app
		}
		if sharedFolder(folder) {
			rules = append(rules, path)
		} else {
			rules = append(rules, folder+string(filepath.Separator))
		}
	}
	return rules
}
