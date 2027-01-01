#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
VERSION="${1:-$(dotnet msbuild src/Amba.SecretManager/Amba.SecretManager.csproj -getProperty:Version | tr -d '\r')}"

bash scripts/build.sh Release
bash scripts/pack.sh "$VERSION" Release

WORK="$(mktemp -d)"
trap 'rm -r -- "$WORK"' EXIT
mkdir "$WORK/feed" "$WORK/home" "$WORK/app"
cp "artifacts/Amba.SecretManager.$VERSION.nupkg" "$WORK/feed/"

export NUGET_PACKAGES="$WORK/packages"
export SM_HOME="$WORK/home"
if command -v cygpath >/dev/null; then
    NUGET_PACKAGES="$(cygpath -w "$NUGET_PACKAGES")"
    SM_HOME="$(cygpath -w "$SM_HOME")"
fi

dotnet tool install Amba.SecretManager --version "$VERSION" --tool-path "$WORK/tools" \
    --source "$WORK/feed" --no-http-cache

cd "$WORK/app"
CLI="$WORK/tools/amba-sm"
"$CLI" --help | grep 'amba-sm'
printf 'DEMO=original' > .env
"$CLI" save
"$CLI" list | grep 'app'
printf 'DEMO=changed' > .env
"$CLI" load
test "$(cat .env)" = 'DEMO=original'
echo "==> Package verified."
