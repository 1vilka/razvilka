//go:build !windows

package vpn

import (
	"slices"
	"testing"
)

func TestProgramFolders(t *testing.T) {
	got := programFolders([]string{"/Applications/Google Chrome.app/Contents/MacOS/Google Chrome", "/usr/bin/curl", "/opt/firefox/firefox"})
	if !slices.Equal(got, []string{"/Applications/Google Chrome.app/", "/usr/bin/curl", "/opt/firefox/"}) {
		t.Error(got)
	}
}
