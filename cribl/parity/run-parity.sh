#!/usr/bin/env bash
# Verifies cribl/dnscap-raw-to-ocsf.json produces the same OCSF as src/DnsCap/OcsfDnsActivity.cs.
# Requires the .NET 10 SDK (dotnet on PATH or DOTNET_ROOT set) and node.
set -euo pipefail
cd "$(dirname "$0")"
DOTNET="${DOTNET_ROOT:+$DOTNET_ROOT/}dotnet"
"$DOTNET" run parity.cs ../../tests/fixtures/tshark-4.6.9-live-ek.ndjson > cases.ndjson
trap 'rm -f cases.ndjson' EXIT
node parity.mjs ../dnscap-raw-to-ocsf.json cases.ndjson
