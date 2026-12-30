# Собирает .pkg без Mac: ad-hoc подпись (rcodesign), список файлов (mkbom) и сам архив (xar.py)
FROM debian:13-slim AS build
RUN apt-get update -qq && apt-get install -y -qq --no-install-recommends g++ make git ca-certificates curl >/dev/null
RUN git clone -q --depth 1 https://github.com/hogliux/bomutils /bom && make -C /bom >/dev/null
RUN curl -fsSL https://github.com/indygreg/apple-platform-rs/releases/download/apple-codesign%2F0.29.0/apple-codesign-0.29.0-x86_64-unknown-linux-musl.tar.gz | tar xz -C /usr/local/bin --strip-components=1
FROM debian:13-slim
RUN apt-get update -qq && apt-get install -y -qq --no-install-recommends python3 python3-pil cpio >/dev/null
COPY --from=build /bom/build/bin/mkbom /usr/local/bin/rcodesign /usr/local/bin/
