#!/usr/bin/env bash
# Adds a migration for both database providers after a change to the model.
# Usage: scripts/add-migration.sh AddSomething
set -euo pipefail
name="${1:?Give the migration a name, for example: scripts/add-migration.sh AddPartWeight}"
cd "$(dirname "$0")/.."
dotnet tool restore
for provider in SqlServer Sqlite; do
  dotnet ef migrations add "$name" --project src/MfgEstimator.Api \
    --context "${provider}DbContext" --output-dir "Data/Migrations/${provider}"
done
