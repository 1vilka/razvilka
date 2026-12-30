package main

import (
	"os"

	"golang.org/x/sys/windows"
)

// secureFolder создаёт папку, куда могут заглянуть только система и администраторы: в ней ключи подключений
// серверов. Обычная папка в ProgramData открыта на чтение всем, кто работает за компьютером.
func secureFolder(path string) error {
	if err := os.MkdirAll(path, 0o700); err != nil {
		return err
	}
	rights, err := windows.SecurityDescriptorFromString("O:BAG:BAD:P(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)")
	if err != nil {
		return err
	}
	owner, _, err := rights.Owner()
	if err != nil {
		return err
	}
	dacl, _, err := rights.DACL()
	if err != nil {
		return err
	}
	return windows.SetNamedSecurityInfo(path, windows.SE_FILE_OBJECT,
		windows.OWNER_SECURITY_INFORMATION|windows.DACL_SECURITY_INFORMATION|windows.PROTECTED_DACL_SECURITY_INFORMATION,
		owner, nil, dacl, nil)
}
