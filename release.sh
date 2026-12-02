#!/usr/bin/env bash
set -euo pipefail

repo_dir=$(cd "$(dirname "$0")" && pwd)
flutter_dir="$repo_dir/ratisparapp"
api_dir="$repo_dir/ratisparapi"
api_base_url="${API_BASE_URL:-${1:-}}"
publish_dir="${PUBLISH_DIR:-$repo_dir/release/ratisparapi}"
staging_dir="${TMPDIR:-/tmp}/ratispar-release.$$"

if [[ -z "$api_base_url" ]]; then
  echo "Usage: API_BASE_URL=https://api.example.com/api/v1 ./release.sh"
  exit 2
fi

if [[ "$api_base_url" != https://* || "$api_base_url" != */api/v1 ]]; then
  echo "API_BASE_URL must be an HTTPS URL ending in /api/v1."
  exit 2
fi

cleanup() {
  if [[ -d "$staging_dir" ]]; then
    find "$staging_dir" -depth -type f -delete
    find "$staging_dir" -depth -type d -empty -delete
  fi
}
trap cleanup EXIT

mkdir -p "$staging_dir/web" "$api_dir/wwwroot" "$publish_dir"

echo "Building Flutter Web..."
pushd "$flutter_dir" >/dev/null
flutter build web --release \
  --dart-define="API_BASE_URL=$api_base_url" \
  --output="$staging_dir/web"
popd >/dev/null

echo "Copying Flutter Web into API wwwroot..."
rsync -a --delete "$staging_dir/web/" "$api_dir/wwwroot/"

echo "Publishing ASP.NET API..."
dotnet publish "$api_dir/ratisparapi.csproj" \
  --configuration Release \
  --output "$staging_dir/publish" \
  --no-restore \
  --nologo

echo "Creating clean upload directory..."
rsync -a --delete \
  --exclude 'appsettings.Development.json' \
  --exclude 'appsettings.Production.json' \
  --exclude 'Storage/' \
  --exclude 'Logs/' \
  "$staging_dir/publish/" "$publish_dir/"

echo "Release ready at $publish_dir"
echo "Upload that directory to the API server, then apply database migrations separately."
