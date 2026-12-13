#!/bin/bash
# Checks that the .NET runtime that will be baked into self-contained publish
# artifacts is the latest in its band. Microsoft ships runtime servicing in the
# 10.x band only as security releases (every Patch Tuesday release bumps the
# runtime patch and carries a cve-list), so "latest runtime in band" and
# "no known unpatched CVEs in the shipped runtime" are the same predicate.
#
# Fails with the list of CVEs fixed since the pinned runtime when behind.
#
# Usage: util/check-runtime-cve.sh <path-to-repo-root> [--warn-only]
#   --warn-only  Report and annotate, but exit 0. For pull_request builds so
#                that an unrelated feature PR is not blocked by Microsoft's
#                monthly servicing cadence; main and tag builds hard-fail.
# Env:   DOTNET (optional) path to the dotnet muxer used by CI.

set -euo pipefail

ROOT="${1:-.}"
WARN_ONLY="${2:-}"
METADATA_URL="https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json"
CHANNEL_MAJOR=10

# --- Resolve the runtime version the pinned SDK will bake in -----------------
# Self-contained publish embeds the runtime the *resolved SDK* bundles, declared
# in its KnownFrameworkReference as LatestRuntimeFrameworkVersion. Read it from
# the resolved SDK directory itself: `dotnet --list-runtimes` enumerates every
# runtime on the machine and would pick a newer 11.x one, silently defeating
# this check wherever a newer band is installed alongside.
DOTNET_BIN="${DOTNET:-dotnet}"
pushd "$ROOT/src" >/dev/null
SDK_VERSION="$("$DOTNET_BIN" --version)"
SDK_BASE="$("$DOTNET_BIN" --info | sed -nE 's/^[[:space:]]*Base Path:[[:space:]]*(.*)[[:space:]]*$/\1/p' | head -1)"
popd >/dev/null

PINNED_RUNTIME="$(awk -F'"' \
    '/<KnownFrameworkReference Include="Microsoft.NETCore.App"/ {inkfr=1}
     inkfr && /LatestRuntimeFrameworkVersion=/ {print $2; exit}' \
    "$SDK_BASE/Microsoft.NETCoreSdk.BundledVersions.props" 2>/dev/null)"

if [[ -z "$PINNED_RUNTIME" ]]; then
    echo "::error::Could not resolve bundled Microsoft.NETCore.App runtime for SDK $SDK_VERSION at $SDK_BASE"
    exit 1
fi

# --- Fetch band metadata -------------------------------------------------------
# Fail closed: every stage below must produce a validated value or the script
# exits non-zero. A security check that passes on garbage input is worse than
# none, so an unreachable or malformed feed is an error, never a pass.
METADATA="$(curl -fsSL --retry 3 --max-time 30 "$METADATA_URL")"

PARSED="$(printf '%s' "$METADATA" | python3 -c '
import json, sys
m = json.load(sys.stdin)
latest = m["latest-runtime"]
security = m.get("latest-release-security", False)

# Every release newer than the pinned runtime contributes its cve-list; this
# handles the case of more than one Patch Tuesday missed. Preview/RC versions
# carry a "-" and never compare as servicing releases.
pinned = sys.argv[1]
cves = []
for rel in m["releases"]:
    rt = rel.get("runtime", {}).get("version", "")
    if not rt or "-" in rt:
        continue
    parts = tuple(int(p) for p in rt.split("."))
    pparts = tuple(int(p) for p in pinned.split("."))
    if parts > pparts:
        cves.extend(c["cve-id"] for c in rel.get("cve-list", []) or [])
print(latest, security, ",".join(sorted(set(cves))))
' "$PINNED_RUNTIME")" || { echo "::error::Failed to parse runtime release metadata from $METADATA_URL"; exit 3; }

read -r LATEST_RUNTIME SECURITY_RELEASE CVE_IDS <<<"$PARSED"

# Validate the parsed latest version is a real servicing version before trusting it.
if ! [[ "$LATEST_RUNTIME" =~ ^${CHANNEL_MAJOR}\.[0-9]+\.[0-9]+$ ]]; then
    echo "::error::Release metadata did not yield a valid ${CHANNEL_MAJOR}.x runtime version (got: '$LATEST_RUNTIME'). Refusing to pass."
    exit 3
fi

echo "Pinned SDK:     $SDK_VERSION"
echo "Shipped runtime: Microsoft.NETCore.App $PINNED_RUNTIME"
echo "Latest in band:  Microsoft.NETCore.App $LATEST_RUNTIME"
echo "Latest is security release: $SECURITY_RELEASE"

# --- Compare -------------------------------------------------------------------
# compare prints -1/0/1. Any failure inside it is fatal (set -e on the
# assignment line), never a silent 0.
compare() {
    local out
    out="$(python3 -c 'import sys; a=tuple(map(int,sys.argv[1].split("."))); b=tuple(map(int,sys.argv[2].split("."))); print((a>b)-(a<b))' "$1" "$2")" || return $?
    [[ "$out" =~ ^-?[01]$ ]] || return 1
    printf '%s' "$out"
}

CMP="$(compare "$PINNED_RUNTIME" "$LATEST_RUNTIME")" || { echo "::error::Version comparison failed for '$PINNED_RUNTIME' vs '$LATEST_RUNTIME'"; exit 3; }

if [[ "$CMP" -lt 0 ]]; then
    COUNT=0
    [[ -n "$CVE_IDS" ]] && COUNT="$(tr ',' '\n' <<<"$CVE_IDS" | wc -l)"
    LEVEL="error"
    [[ "$WARN_ONLY" == "--warn-only" ]] && LEVEL="warning"
    {
        echo "::$LEVEL::Shipped runtime $PINNED_RUNTIME is behind latest $LATEST_RUNTIME in the 10.x band. Self-contained publish bakes the runtime in, so operators cannot patch it independently. $COUNT CVE(s) fixed since the pinned runtime:"
        [[ -n "$CVE_IDS" ]] && tr ',' '\n' <<<"$CVE_IDS" | sed 's/^/  - /'
        echo "Fix: bump dotnet-version in .github/workflows/dotnet.yml (and the global.json floor if needed) to an SDK carrying runtime $LATEST_RUNTIME, then cut a release."
    } >&2
    if [[ "$WARN_ONLY" == "--warn-only" ]]; then
        echo "Warning only (pull request build); main and tag builds will fail on this."
        exit 0
    fi
    exit 2
fi

if [[ "$SECURITY_RELEASE" == "True" ]]; then
    echo "Up to date with the latest security release in band ($LATEST_RUNTIME)."
else
    echo "Up to date with the latest runtime in band ($LATEST_RUNTIME)."
fi
