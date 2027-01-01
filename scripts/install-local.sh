#!/usr/bin/env bash
set -euo pipefail

# Build, pack, and install the tool globally from local source.
# Usage: ./scripts/install-local.sh <VERSION>
# After running this, "amba-sm" will be available on your PATH.

if [ $# -lt 1 ]; then
    echo "Usage: $0 <VERSION>"
    exit 1
fi

VERSION="$1"
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
ROOT_DIR="$(dirname "$SCRIPT_DIR")"

cd "$ROOT_DIR"

bash scripts/verify.sh "$VERSION"

echo "==> Installing from local package..."
CACHE="$(mktemp -d)"
trap 'rm -r -- "$CACHE"' EXIT
export NUGET_PACKAGES="$CACHE"
if command -v cygpath >/dev/null; then
    NUGET_PACKAGES="$(cygpath -w "$CACHE")"
fi
dotnet tool update -g Amba.SecretManager --version "$VERSION" --source artifacts --no-http-cache

echo "==> Installed. Verify with:"
echo "    amba-sm --help"
