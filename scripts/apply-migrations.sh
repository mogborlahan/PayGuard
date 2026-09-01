#!/usr/bin/env bash
set -euo pipefail

: "${CONNECTIONSTRINGS__DEFAULT:?CONNECTIONSTRINGS__DEFAULT must be set}"
export Database__ApplyMigrationsOnStartup=true

dotnet src/PayGuard.AuditWorker/bin/Release/net10.0/PayGuard.AuditWorker.dll
