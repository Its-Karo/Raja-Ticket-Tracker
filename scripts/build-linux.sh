#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
RID="${1:-linux-x64}"
OUT_DIR="$ROOT_DIR/publish/$RID"

dotnet publish "$ROOT_DIR/src/KaroRail.Web/KaroRail.Web.csproj" \
  -c Release \
  -r "$RID" \
  --self-contained true \
  -p:PublishSingleFile=true \
  -o "$OUT_DIR"

echo "Published Linux binary to: $OUT_DIR/KaroRail.Web"
