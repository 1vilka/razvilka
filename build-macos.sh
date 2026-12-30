#!/bin/bash
# Собирает установщики для macOS без Mac: ./build-macos.sh 1.4.0. Нужны Go и Docker; сначала build.ps1, он готовит списки сайтов.
set -euo pipefail
cd "$(dirname "$0")"
version=${1:?Укажите версию}
export PATH="$HOME/AppData/Local/Programs/go-tools/go/bin:$PATH" GOTOOLCHAIN=local MSYS_NO_PATHCONV=1
root=$(pwd -W 2>/dev/null || pwd)
build=$root/dist/macos
# Go сам обещает только macOS 13, но всё, что ядро берёт у системы, есть и в 12. При смене Go проверить заново
flags="-s -w -macos=12.0 -X main.version=$version"

rm -rf dist/macos && mkdir -p dist/macos
docker build -q -t razvilka-mac-tools packaging/macos >/dev/null
docker run --rm -v "$root/desktop:/src:ro" -v razvilka-nuget:/root/.nuget -v "$build:/out" mcr.microsoft.com/dotnet/sdk:10.0 bash -c "
  set -e; cp -r /src /b; cd /b; rm -rf bin obj
  for a in arm64 x64; do dotnet publish -r osx-\$a -p:Version=$version -o /out/window-\$a --nologo -v q; done" &
window=$!
(cd service
 CGO_ENABLED=0 GOOS=darwin GOARCH=arm64 go build -trimpath -ldflags "$flags" -o "$build/razvilka-service-arm64" .
 CGO_ENABLED=0 GOOS=darwin GOARCH=amd64 go build -trimpath -ldflags "$flags" -o "$build/razvilka-service-x64" .)
wait $window

pack() { # как называет архитектуру .NET и как её называет Apple
  docker run --rm -v "$root:/src:ro" -v "$build:/out" razvilka-mac-tools bash -c "
    set -e
    app=/r/Applications/Razvilka.app/Contents; tools=/r/Library/PrivilegedHelperTools/Razvilka; mac=/src/packaging/macos
    mkdir -p \$app/MacOS \$app/Resources \$tools /r/Library/LaunchDaemons /r/Library/LaunchAgents /s
    cp -r /out/window-$1/. \$app/MacOS/
    sed 's/VERSION/$version/' \$mac/Info.plist > \$app/Info.plist
    python3 -c \"from PIL import Image; Image.open('/src/desktop/razvilka.png').save('\$app/Resources/razvilka.icns')\"
    cp /out/razvilka-service-$1 \$tools/razvilka-service; cp /src/dist/files/ru-*.dat \$mac/uninstall.sh \$tools/
    cp \$mac/app.razvilka.vpn.plist /r/Library/LaunchDaemons/; cp \$mac/app.razvilka.window.plist /r/Library/LaunchAgents/; cp \$mac/preinstall \$mac/postinstall /s/
    chown -R 0:0 /r /s; find /r -type d -exec chmod 755 {} +; find /r -type f -exec chmod 644 {} +
    # Как в самой macOS: установщик переносит права и на общие папки
    chown 0:80 /r/Applications; chmod 775 /r/Applications; chmod 1755 /r/Library/PrivilegedHelperTools
    chmod 755 \$app/MacOS/Razvilka \$tools/razvilka-service /s/*
    rcodesign sign --code-signature-flags linker-signed \$tools/razvilka-service >/dev/null 2>&1 || rcodesign sign \$tools/razvilka-service >/dev/null
    rcodesign sign /r/Applications/Razvilka.app > /out/sign-$1.log 2>&1 || { cat /out/sign-$1.log; exit 1; }
    python3 \$mac/pack.py /r /s $version $2 /out/$1.pkg"
  mv "dist/macos/$1.pkg" "dist/razvilka-$version-$1.pkg"
  (cd service && go run ./tools/sign ../keys/update.key "$version" "../dist/razvilka-$version-$1.pkg")
}
pack arm64 arm64 & pack x64 x86_64 &
for job in $(jobs -p); do wait "$job"; done
rm -rf dist/macos
ls -l dist/razvilka-"$version"-*.pkg
