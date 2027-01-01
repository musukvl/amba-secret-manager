#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
VERSION="${1:-$(dotnet msbuild src/Amba.SecretManager/Amba.SecretManager.csproj -getProperty:Version | tr -d '\r')}"

WORK="$(mktemp -d)"
trap 'rm -r -- "$WORK"' EXIT
mkdir "$WORK/feed" "$WORK/home" "$WORK/app"
cp "artifacts/Amba.SecretManager.$VERSION.nupkg" "$WORK/feed/"

export NUGET_PACKAGES="$WORK/packages"
export AMBA_SM_HOME="$WORK/home"
if command -v cygpath >/dev/null; then
    NUGET_PACKAGES="$(cygpath -w "$NUGET_PACKAGES")"
    AMBA_SM_HOME="$(cygpath -w "$AMBA_SM_HOME")"
fi

dotnet tool install Amba.SecretManager --version "$VERSION" --tool-path "$WORK/tools" \
    --source "$WORK/feed" --no-http-cache

cd "$WORK/app"
CLI="$WORK/tools/amba-sm"
unset SM_PASSWORD SM_PROVIDER
"$CLI" --help | grep 'amba-sm'
mkdir -p api/.secrets/keys
printf '\000\377\001' > "$WORK/key"
export SM_PASSWORD="test-only 'pass;word"
for provider in directory sqlcipher; do
    export SM_PROVIDER="$provider"
    printf 'DEMO=original' > .env
    cp "$WORK/key" 'api/.secrets/keys/[test].bin'
    touch api/.secrets/empty
    "$CLI" save
    "$CLI" list | grep 'app'
    printf 'DEMO=changed' > .env
    rm 'api/.secrets/keys/[test].bin'
    "$CLI" show > "$WORK/$provider.txt"
    grep -F '[test].bin' "$WORK/$provider.txt"
    grep -F '16 bytes' "$WORK/$provider.txt"
    if grep -Fq 'DEMO=' "$WORK/$provider.txt"; then exit 1; fi
    test "$(cat .env)" = 'DEMO=changed'
    test ! -f 'api/.secrets/keys/[test].bin'
    "$CLI" load
    test "$(cat .env)" = 'DEMO=original'
    cmp "$WORK/key" 'api/.secrets/keys/[test].bin'
done
cmp "$WORK/directory.txt" "$WORK/sqlcipher.txt"

DB="$WORK/home/.secret-profiles.db"
test -s "$DB"
if grep -aEq 'SQLite format 3|DEMO=original' "$DB"; then exit 1; fi
if SM_PASSWORD=wrong "$CLI" save > "$WORK/error" 2>&1; then exit 1; fi
grep -q SM_PASSWORD "$WORK/error"
"$CLI" show app > "$WORK/after.txt"
cmp "$WORK/directory.txt" "$WORK/after.txt"
rm .env
"$CLI" save
"$CLI" show | grep '2 files'
SM_PROVIDER=directory "$CLI" show | grep '3 files'
echo "==> Package verified."
