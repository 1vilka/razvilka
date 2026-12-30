#!/bin/bash
# Собирает пакеты для Linux: ./build-unix.sh 1.4.0. Нужны Go и Docker; сначала build.ps1, он готовит списки сайтов.
set -euo pipefail
cd "$(dirname "$0")"
version=${1:?Укажите версию}
export PATH="$HOME/AppData/Local/Programs/go-tools/go/bin:$PATH" GOTOOLCHAIN=local MSYS_NO_PATHCONV=1
root=$(pwd -W 2>/dev/null || pwd)
sdk=mcr.microsoft.com/dotnet/sdk:10.0
nfpm=goreleaser/nfpm:v2.44.0
build=$root/dist/unix
flags="-s -w -X main.version=$version"

rm -rf dist/unix && mkdir -p dist/unix
docker run --rm -v "$root/desktop:/src:ro" -v razvilka-nuget:/root/.nuget -v "$build:/out" $sdk bash -c "
  set -e; cp -r /src /b; cd /b; rm -rf bin obj
  dotnet publish -r linux-x64 -p:Version=$version -o /out/window --nologo -v q" &
window=$!
for kind in deb rpm arch; do
  (cd service && CGO_ENABLED=0 GOOS=linux GOARCH=amd64 go build -trimpath -ldflags "$flags -X main.packaging=$kind" -o "$build/razvilka-service-$kind" .)
done
wait $window

pack() { # вид пакета, имя у nfpm, имя файла
  docker run --rm --entrypoint sh -e VERSION="$version" -v "$root:/src:ro" -v "$build:/out" $nfpm -c "
    set -e; mkdir -p /build/linux; cp -r /out/window/. /src/dist/files/ru-*.dat /build/linux/; cp /out/razvilka-service-$1 /build/linux/razvilka-service
    chmod -R u=rwX,go=rX /build/linux; chmod 755 /build/linux/Razvilka /build/linux/razvilka-service
    nfpm package -f /src/packaging/linux/nfpm.yaml -p $2 -t /out/$3"
  mv "dist/unix/$3" "dist/$3"
  (cd service && go run ./tools/sign ../keys/update.key "$version" "../dist/$3")
}
pack deb deb "razvilka-$version.deb" & pack rpm rpm "razvilka-$version.rpm" & pack arch archlinux "razvilka-$version.pkg.tar.zst" & 
for job in $(jobs -p); do wait "$job"; done
rm -rf dist/unix
ls -l dist/razvilka-"$version".*
