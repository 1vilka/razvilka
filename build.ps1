# Собирает установщик: dist\razvilka-setup-<версия>.exe
param([string]$Version = '1.0.0')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Из этого же выпуска Xray берутся wintun.dll и списки сайтов; само ядро собирается из исходников (service/go.mod)
$xray = 'v26.12.22'
$xrayHash = '911102b2e68f91e38c44a54081657c25c586a1f4119a809b68e24c2e382a369d'
$tools = "$env:LOCALAPPDATA\Programs"
$go = "$tools\go-tools\go\bin\go.exe"
$iscc = "$tools\Inno Setup 6\ISCC.exe"
$env:GOTOOLCHAIN = 'local'

function Invoke-Checked([scriptblock]$command) { & $command; if ($LASTEXITCODE) { throw "Ошибка $LASTEXITCODE : $command" } }

New-Item -ItemType Directory -Force core, dist | Out-Null
if (-not (Test-Path "core\$xray.zip")) {
    Invoke-WebRequest "https://github.com/XTLS/Xray-core/releases/download/$xray/Xray-windows-64.zip" -OutFile "core\$xray.zip" -UseBasicParsing
}
if ((Get-FileHash "core\$xray.zip").Hash -ne $xrayHash) { throw 'Хэш архива Xray не совпал' }
Expand-Archive "core\$xray.zip" "core\$xray" -Force

if (Test-Path dist\files) { Remove-Item dist\files -Recurse }
New-Item -ItemType Directory dist\files | Out-Null
$flags = "-s -w -X main.version=$Version"
Push-Location service
Invoke-Checked { & $go run github.com/1vilka/core/tools/geo "..\core\$xray" ..\dist\files }
Invoke-Checked { & $go build -trimpath -ldflags $flags -o ..\dist\files\razvilka-service.exe . }
Pop-Location
Copy-Item "core\$xray\wintun.dll", "core\$xray\LICENSE-Wintun" dist\files
Invoke-Checked { dotnet build app -c Release "-p:Version=$Version" -o dist\files --nologo -v q }
Invoke-Checked { & $iscc /Q "/DVersion=$Version" installer\razvilka.iss }
# Подпись кладём рядом, в .ed25519: без неё программа такое обновление не поставит. Ключ хранится только здесь, в репозиторий он не попадает
if (-not (Test-Path keys\update.key)) { throw 'Нет keys\update.key: восстановите его из копии' }
Push-Location service
Invoke-Checked { & $go run ./tools/sign ..\keys\update.key $Version "..\dist\razvilka-setup-$Version.exe" }
Pop-Location
Get-Item "dist\razvilka-setup-$Version.exe" | Select-Object Name, Length
