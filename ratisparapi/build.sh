#!/usr/bin/env bash
# Ratispar API build helper (macOS/Linux). Windows equivalents are in docs/DEPLOYMENT-IIS.md.
#
#   ./build.sh                 restore + build, compact error list in build-errors.txt
#   ./build.sh test            build + run tests (SQL Server integration tests need RATISPAR_TEST_SQL)
#   ./build.sh migration NAME  create an EF Core migration (e.g. ./build.sh migration InitialCreate)
#   ./build.sh sql             write an idempotent migration script to deploy/sql/migrations.sql
#   ./build.sh publish         framework-dependent Release build for IIS in ./publish
set -uo pipefail
cd "$(dirname "$0")"

if ! command -v dotnet >/dev/null; then
  echo "dotnet SDK not found. Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0"; exit 1
fi
echo "SDK: $(dotnet --version)"

build() {
  dotnet restore ratisparapi.sln > build-restore.log 2>&1 || { echo "Restore failed:"; grep -E "error" build-restore.log | sort -u | tee build-errors.txt; exit 1; }
  grep -E "warning NU1(9|6)" build-restore.log | sed -E 's# \[.*##' | sort -u > build-warnings.txt
  dotnet build ratisparapi.sln --no-restore -nologo -c "${1:-Debug}" -clp:"ErrorsOnly;NoSummary" > build-output.log 2>&1
  local status=$?
  grep -E "error [A-Z]+[0-9]+" build-output.log | sed -E "s#$(pwd)/##" | sort -u > build-errors.txt
  if [ $status -ne 0 ]; then
    echo "BUILD FAILED with $(wc -l < build-errors.txt | tr -d ' ') distinct error(s). See build-errors.txt"; head -40 build-errors.txt; exit 1
  fi
  echo "BUILD SUCCEEDED"
  [ -s build-warnings.txt ] && { echo "Package warnings:"; cat build-warnings.txt; }
  return 0
}

ef() {
  dotnet tool restore > /dev/null || { echo "Could not restore the dotnet-ef tool."; exit 1; }
  dotnet tool run dotnet-ef "$@" --project src/ratisparapi.Infrastructure --startup-project . --context AppDbContext
}

case "${1:-build}" in
  build) build ;;
  test)
    build
    [ -z "${RATISPAR_TEST_SQL:-}" ] && echo "Note: RATISPAR_TEST_SQL is not set, so SQL Server integration tests will be reported as skipped."
    dotnet test ratisparapi.sln --no-build -nologo --logger "console;verbosity=normal" > test-output.log 2>&1
    status=$?
    grep -E "^\s*(Passed|Failed|Skipped)!|Total tests|Passed:|Failed:|Skipped:|\[FAIL\]|Failed ratisparapi" test-output.log | head -60
    exit $status ;;
  migration)
    [ -z "${2:-}" ] && { echo "Usage: ./build.sh migration <Name>"; exit 1; }
    build
    ef migrations add "$2" --output-dir Persistence/Migrations ;;
  sql)
    build
    mkdir -p deploy/sql
    ef migrations script --idempotent --output deploy/sql/migrations.sql
    echo "Wrote deploy/sql/migrations.sql (run it, then Persistence/Sql/PostMigration.sql, or use: dotnet ratisparapi.dll --migrate)" ;;
  publish)
    build Release
    rm -rf publish
    dotnet publish ratisparapi.csproj -c Release -o publish --no-restore -nologo && echo "Published to ./publish (copy to the IIS site folder)" ;;
  *) echo "Unknown command: $1"; exit 1 ;;
esac
