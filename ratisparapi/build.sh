#!/usr/bin/env bash
# Restores and builds the whole solution, writing a compact error list to build-errors.txt.
# Usage:  ./build.sh            (build)
#         ./build.sh test       (build + run tests)
set -uo pipefail
cd "$(dirname "$0")"

if ! command -v dotnet >/dev/null; then
  echo "dotnet SDK not found. Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0"; exit 1
fi
echo "SDK: $(dotnet --version)"

dotnet restore ratisparapi.sln > build-restore.log 2>&1 || { echo "Restore failed:"; grep -E "error" build-restore.log | sort -u | tee build-errors.txt; exit 1; }

dotnet build ratisparapi.sln --no-restore -nologo -clp:"ErrorsOnly;NoSummary" > build-output.log 2>&1
status=$?
grep -E "error [A-Z]+[0-9]+" build-output.log | sed -E "s#$(pwd)/##" | sort -u > build-errors.txt
if [ $status -ne 0 ]; then
  echo "BUILD FAILED with $(wc -l < build-errors.txt | tr -d ' ') distinct error(s). See build-errors.txt"; head -40 build-errors.txt; exit 1
fi
echo "BUILD SUCCEEDED"

if [ "${1:-}" = "test" ]; then
  dotnet test ratisparapi.sln --no-build -nologo 2>&1 | tee test-output.log | tail -30
fi
