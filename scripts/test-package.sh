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
for provider in directory sqlcipher; do
    "$CLI" init --provider "$provider"
    "$CLI" config storage.provider | tr -d '\r' | grep -Fx "$provider"
    printf 'DEMO=original' > .env
    cp "$WORK/key" 'api/.secrets/keys/[test].bin'
    touch api/.secrets/empty
    "$CLI" create logbook-dev
    printf 'sample-value\n' | "$CLI" set logbook-dev/backend/.env:API_TOKEN --stdin
    "$CLI" ls logbook-dev/backend/.env | tr -d '\r' | grep -Fx API_TOKEN
    "$CLI" get logbook-dev/backend/.env:API_TOKEN | tr -d '\r' | grep -Fxq sample-value
    "$CLI" save app
    "$CLI" diff app | grep 'No changes'
    "$CLI" init --provider "$provider"
    "$CLI" ls | grep 'app'
    printf 'DEMO=changed' > .env
    rm 'api/.secrets/keys/[test].bin'
    "$CLI" diff app | grep -F "~ DEMO"
    "$CLI" tree app > "$WORK/$provider.txt"
    grep -F '[test].bin' "$WORK/$provider.txt"
    grep -F '16 bytes' "$WORK/$provider.txt"
    if grep -Fq 'DEMO=' "$WORK/$provider.txt"; then exit 1; fi
    test "$(cat .env)" = 'DEMO=changed'
    test ! -f 'api/.secrets/keys/[test].bin'
    "$CLI" load app
    test "$(cat .env)" = 'DEMO=original'
    cmp "$WORK/key" 'api/.secrets/keys/[test].bin'
done
cmp "$WORK/directory.txt" "$WORK/sqlcipher.txt"

DB="$WORK/home/.amba-secret-manager/profiles.db"
test ! -e "$WORK/home/.secret-profiles.db"
test ! -e "$WORK/home/.secret-profiles"
test -s "$DB"
if grep -aEq 'SQLite format 3|DEMO=original' "$DB"; then exit 1; fi
if SM_PASSWORD=wrong "$CLI" save app > "$WORK/error" 2>&1; then exit 1; fi
grep -q SM_PASSWORD "$WORK/error"
"$CLI" tree app > "$WORK/after.txt"
cmp "$WORK/directory.txt" "$WORK/after.txt"
rm .env
"$CLI" save app
"$CLI" tree | grep '2 files'
"$CLI" tree --provider directory | grep '3 files'
"$CLI" config --list | tr -d '\r' | grep -Fx 'storage.provider=sqlcipher'
"$CLI" backup --include-config
BACKUPS=("$WORK"/home/.amba-secret-manager/backups/sqlcipher-*)
test "${#BACKUPS[@]}" -eq 1
BACKUP="${BACKUPS[0]}"
if command -v cygpath >/dev/null; then BACKUP="$(cygpath -w "$BACKUP")"; fi
AMBA_SM_HOME="$BACKUP" "$CLI" tree | grep '2 files'
"$CLI" convert --from directory --to sqlcipher --force
"$CLI" tree | grep '3 files'
AMBA_SM_HOME="$BACKUP" "$CLI" tree | grep '2 files'
echo "==> Package verified."
