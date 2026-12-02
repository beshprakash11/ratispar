#!/usr/bin/env bash
set -euo pipefail

repo_dir=$(cd "$(dirname "$0")" && pwd)
flutter_dir="$repo_dir/ratisparapp"
api_dir="$repo_dir/ratisparapi"
release_root="${RELEASE_DIR:-$repo_dir/release}"
publish_dir="$release_root/ratisparapi"
web_build_dir=$(mktemp -d "${TMPDIR:-/tmp}/ratispar-web.XXXXXX")

cleanup() {
  rm -rf "$web_build_dir"
}
trap cleanup EXIT

mkdir -p "$api_dir/wwwroot" "$publish_dir"

echo "Building Flutter Web..."
pushd "$flutter_dir" >/dev/null
flutter_args=(build web --release --output="$web_build_dir")
if [[ -n "${API_BASE_URL:-}" ]]; then
  flutter_args+=("--dart-define=API_BASE_URL=$API_BASE_URL")
fi
flutter "${flutter_args[@]}"
popd >/dev/null

echo "Copying Flutter Web into API wwwroot..."
rsync -a --delete "$web_build_dir/" "$api_dir/wwwroot/"

echo "Publishing ASP.NET API..."
dotnet publish "$api_dir/ratisparapi.csproj" \
  --configuration Release \
  --output "$publish_dir" \
  --no-restore \
  --nologo

echo "Release ready at $publish_dir"
echo "Apply database migrations separately."
