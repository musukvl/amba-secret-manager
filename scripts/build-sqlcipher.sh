#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
OUT="$PWD/artifacts/sqlcipher"
checksum=(sha256sum)
if ! command -v sha256sum >/dev/null; then
    checksum=(shasum -a 256)
fi
if [[ -f "$OUT/build.sha256" ]] && "${checksum[@]}" --check --quiet "$OUT/build.sha256"; then
    echo "==> Using verified SQLCipher libraries."
    exit 0
fi
if [[ "$(uname -sm)" != 'Linux x86_64' ]]; then
    echo 'Build SQLCipher on Linux x64 or extract the CI sqlcipher artifact into artifacts/sqlcipher/.' >&2
    exit 1
fi

SQLCIPHER=4.22.0
OPENSSL=3.5.10
ZIG=0.15.2
WORK="$(mktemp -d)"
trap 'rm -rf -- "$WORK"' EXIT
mkdir -p artifacts/downloads
fetch() {
    local file="artifacts/downloads/${1##*/}"
    if [[ ! -f "$file" ]] || ! echo "$2  $file" | sha256sum --check --status; then
        curl --fail --location --retry 3 --output "$file" "$1"
    fi
    echo "$2  $file" | sha256sum --check
    tar xf "$file" -C "$WORK"
}

fetch "https://codeload.github.com/sqlcipher/sqlcipher/tar.gz/refs/tags/v$SQLCIPHER" \
    da37fa00352b7f95fbea49edbe564bceb6279ba780fe011caf6c3bf4d9807089
fetch "https://github.com/openssl/openssl/releases/download/openssl-$OPENSSL/openssl-$OPENSSL.tar.gz" \
    809c73022dfbda5dc7c6c6908cb838d59cbbace61c02f4e6b5cbf0b3c456ca03
fetch "https://ziglang.org/download/$ZIG/zig-x86_64-linux-$ZIG.tar.xz" \
    02aa270f183da276e5b5920b1dac44a63f1a49e55050ebde3aecc9eb82f93239

export PATH="$WORK/zig-x86_64-linux-$ZIG:$PATH"
export ZIG_GLOBAL_CACHE_DIR="$WORK/zig-cache"
export ZIG_LOCAL_CACHE_DIR="$WORK/zig-local"
(
    cd "$WORK/sqlcipher-$SQLCIPHER"
    ./configure --quiet --disable-tcl
    make -s sqlite3.c
)
echo '{ global: sqlite3_*; local: *; };' > "$WORK/sqlite.map"

build() (
    local rid="$1" target="$2" platform="$3" library="$4"
    shift 4
    echo "==> Building SQLCipher $SQLCIPHER for $rid"
    mkdir -p "$WORK/$rid" "$WORK/out/runtimes/$rid/native"
    cd "$WORK/$rid"
    export CC="zig cc -target $target" AR="zig ar" RANLIB="zig ranlib"
    # Perl's regex color detection emits warnings on noninteractive terminals.
    unset TERM
    # Zig ships Darwin libc headers without CommonCrypto. Use OpenSSL's OS seed source.
    perl "../openssl-$OPENSSL/Configure" "$platform" no-shared no-tests no-module \
        no-engine no-autoload-config no-legacy no-apps no-docs no-stdio no-ui-console \
        -fPIC -O2 -DOPENSSL_NO_APPLE_CRYPTO_RANDOM
    # Only generate libcrypto inputs, skipping the CMake and pkg-config installers.
    make -s -j"$(nproc)" -f Makefile -f - headers <<'MAKE'
headers: $(filter include/% crypto/%,$(GENERATED_MANDATORY))
MAKE
    make -s -j"$(nproc)" libcrypto.a
    zig cc -target "$target" -shared -fPIC -O2 -s -Iinclude -I"../openssl-$OPENSSL/include" \
        -DSQLITE_HAS_CODEC -DSQLITE_TEMP_STORE=3 -DSQLITE_THREADSAFE=1 -DSQLITE_ENABLE_COLUMN_METADATA \
        -DSQLITE_EXTRA_INIT=sqlcipher_extra_init -DSQLITE_EXTRA_SHUTDOWN=sqlcipher_extra_shutdown \
        "../sqlcipher-$SQLCIPHER/sqlite3.c" libcrypto.a "$@" -o "$library"
    mv "$library" "../out/runtimes/$rid/native/"
)

build linux-x64 x86_64-linux-gnu.2.28 linux-x86_64 libsqlcipher.so -Wl,--version-script=../sqlite.map -Wl,-z,defs
build linux-arm64 aarch64-linux-gnu.2.28 linux-aarch64 libsqlcipher.so -Wl,--version-script=../sqlite.map -Wl,-z,defs
build osx-arm64 aarch64-macos.13.0 darwin64-arm64 libsqlcipher.dylib -DSQLCIPHER_OMIT_LOG_DEVICE -Wl,-install_name,@rpath/libsqlcipher.dylib
build osx-x64 x86_64-macos.13.0 darwin64-x86_64 libsqlcipher.dylib -DSQLCIPHER_OMIT_LOG_DEVICE -Wl,-install_name,@rpath/libsqlcipher.dylib
build win-x64 x86_64-windows-gnu mingw64 sqlcipher.dll '-DSQLITE_API=__declspec(dllexport)' -lws2_32 -lcrypt32 -ladvapi32 -luser32 -lbcrypt

mkdir -p "$OUT/licenses"
cp -R "$WORK/out/runtimes" "$OUT/"
cp "$WORK/sqlcipher-$SQLCIPHER/LICENSE.txt" "$OUT/licenses/SQLCipher.txt"
cp "$WORK/sqlcipher-$SQLCIPHER/SQLITE_LICENSE.md" "$OUT/licenses/SQLite.md"
cp "$WORK/openssl-$OPENSSL/LICENSE.txt" "$OUT/licenses/OpenSSL.txt"
cp "$WORK/zig-x86_64-linux-$ZIG/LICENSE" "$OUT/licenses/Zig.txt"
cp "$WORK/zig-x86_64-linux-$ZIG/lib/libc/mingw/COPYING" "$OUT/licenses/MinGW.txt"
sha256sum scripts/build-sqlcipher.sh artifacts/sqlcipher/{licenses/*,runtimes/*/native/*sqlcipher.*} > "$OUT/build.sha256"
