#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
VERSION="${1:-$(dotnet msbuild src/Amba.SecretManager/Amba.SecretManager.csproj -getProperty:Version | tr -d '\r')}"
CONFIGURATION="${2:-Release}"
PROJECT="src/Amba.SecretManager/Amba.SecretManager.csproj"
OUTPUT_DIR="artifacts"

bash scripts/build-sqlcipher.sh

echo "==> Packing NuGet tool package v${VERSION} ($CONFIGURATION)..."
dotnet pack "$PROJECT" -c "$CONFIGURATION" -o "$OUTPUT_DIR" -p:Version="$VERSION"

echo "==> Package created in $OUTPUT_DIR/"
ls -la "$OUTPUT_DIR"/Amba.SecretManager."${VERSION}".nupkg
