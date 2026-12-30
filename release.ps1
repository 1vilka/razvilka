# Собирает версию для всех компьютеров: release.ps1 1.9.0. С -Publish ещё и публикует выпуск на GitHub: люди сразу начнут получать обновление.
# Нужен запущенный Docker, а для публикации — gh и notes\1.9.0.md с «Что нового». Android выпускается отдельно, в своём репозитории.
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version, [switch]$Publish)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$env:GOTOOLCHAIN = 'local'
$go = "$env:LOCALAPPDATA\Programs\go-tools\go\bin\go.exe"
$bash = "$env:ProgramFiles\Git\bin\bash.exe"

function Invoke-Checked([scriptblock]$command) { & $command; if ($LASTEXITCODE) { throw "Ошибка $LASTEXITCODE : $command" } }

if ($Publish -and -not (Test-Path "notes\$Version.md")) { throw "Нет notes\$Version.md" }
if ($Publish -and ((git status --porcelain) -or (git -C ..\razvilka-core status --porcelain))) { throw 'Есть незакоммиченные изменения: опубликованную версию потом не воспроизвести' }
Invoke-Checked { docker version --format 'Docker {{.Server.Version}}' }
Push-Location ..\razvilka-core
Invoke-Checked { & $go vet ./... }
Invoke-Checked { & $go test ./... }
Pop-Location
Push-Location service
Invoke-Checked { & $go vet ./... }
Invoke-Checked { & $go test ./... }
Pop-Location

& "$PSScriptRoot\build.ps1" -Version $Version
$jobs = foreach ($script in 'build-unix.sh', 'build-macos.sh') {
    $job = Start-Process $bash "./$script $Version" -NoNewWindow -PassThru
    $null = $job.Handle # без этого PowerShell 5.1 не узнает код выхода
    $job
}
$jobs | Wait-Process
if ($jobs | Where-Object ExitCode) { throw 'Сборка для Linux или macOS не удалась' }

$files = @("razvilka-setup-$Version.exe") + ('.deb', '.rpm', '.pkg.tar.zst', '-arm64.pkg', '-x64.pkg' | ForEach-Object { "razvilka-$Version$_" })
$files = foreach ($file in $files) { "dist\$file", "dist\$file.ed25519" }
$missing = $files | Where-Object { -not (Test-Path $_) }
if ($missing) { throw "Нет файлов: $missing" }
$release = @('release', 'create', "v$Version", '--title', "Razvilka $Version", '--notes-file', "notes\$Version.md") + $files
if ($Publish) { Invoke-Checked { gh $release } } else { "Готово. Опубликовать: release.ps1 $Version -Publish" }
