#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="$ROOT_DIR/src/KaroRail.Web/KaroRail.Web.csproj"

dotnet run --project "$PROJECT" -c Release -- --open "$@"
