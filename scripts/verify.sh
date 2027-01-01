#!/usr/bin/env bash
set -euo pipefail

cd "$(dirname "$0")/.."
VERSION="${1:-$(dotnet msbuild src/Amba.SecretManager/Amba.SecretManager.csproj -getProperty:Version | tr -d '\r')}"

bash scripts/build-sqlcipher.sh
bash scripts/build.sh Release
bash scripts/pack.sh "$VERSION" Release

bash scripts/test-package.sh "$VERSION"
