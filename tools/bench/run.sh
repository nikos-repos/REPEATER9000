#!/usr/bin/env bash
# Parity and speed harness for REPEATER9000.cs. See docs/performance.md.
#
# usage: [BASE=<src>] [CAND=<src>] [ALT1=<src> ...] tools/bench/run.sh <command> [args]
#   <src> is a file path or git:<rev> (REPEATER9000.cs at that revision).
#   defaults: BASE=git:4f80940 (before any optimization), CAND=the working-tree file.
#
# commands:
#   parity [apiUs]     12 scenarios, baseline vs candidate, .NET 8 (any OS)
#   winparity [apiUs]  the same on .NET Framework 4.8, NinjaTrader's runtime (WSL + Windows host)
#   warmup             construct the candidate on .NET 4.8; print any warm-up trace lines
#   build              build only (then: python3 tools/bench/compare.py ...)
#   wake               wake-primitive microbenchmark on .NET 4.8
# apiUs: simulated duration of every account call (0 = instant).
# runs in one checkout take turns: they share its build outputs.
set -euo pipefail
# The lock lives in a `flock -o` parent, never in this script's descriptors, so a
# process that outlives a run (a build server, say) cannot keep holding it.
if [ -z "${RUN_SH_LOCKED:-}" ]; then
  exec env RUN_SH_LOCKED=1 flock -o "$(dirname "$0")/.run.lock" "$0" "$@"
fi
cd "$(dirname "$0")"
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0
# Builds leave no compiler server running in the background.
BUILD_FLAGS="-c Release -v q -nologo -nodeReuse:false -p:UseSharedCompilation=false"

# Materialize a source spec (path or git:<rev>) as a file; print its path.
src() {
  case "$1" in
    git:*) mkdir -p .src; git show "${1#git:}:REPEATER9000.cs" > ".src/$2.cs"; echo ".src/$2.cs" ;;
    *) echo "$1" ;;
  esac
}

# Windows %TEMP% as a WSL path; stops the script outside WSL with Windows interop.
win_temp() {
  local temp
  temp=$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r') || temp=
  if [ -z "$temp" ]; then
    echo "run.sh: cannot read the Windows %TEMP%; win* commands need WSL with Windows interop" >&2
    exit 1
  fi
  wslpath "$temp"
}

# Run a net48 program from a private copy on the Windows host (WSL cannot run it
# in place). Each run gets its own folder, deleted when the script exits.
WIN_DIRS=()
trap 'rm -rf -- "${WIN_DIRS[@]}"' EXIT
win_run() { # <build dir> <program.exe> [args]
  local from=$1 exe=$2 root dir
  shift 2
  root=$(win_temp)
  dir=$(mktemp -d "$root/r9k-XXXXXX")
  WIN_DIRS+=("$dir")
  cp "$from"/* "$dir"/
  (cd "$dir" && "./$exe" "$@" | tr -d '\r')
}

build() {
  mkdir -p Engine/Gen
  rm -f Engine/Gen/*.cs
  python3 extract.py "$(src "${BASE:-git:4f80940}" base)" Baseline Engine/Gen/Baseline.cs
  python3 extract.py "$(src "${CAND:-../../REPEATER9000.cs}" cand)" Candidate Engine/Gen/Candidate.cs
  # optional extra variants: ALT1=<src> ALT2=<src> ... -> variants Alt1, Alt2, ...
  for i in 1 2 3 4 5 6; do
    v="ALT$i"
    if [ -n "${!v:-}" ]; then python3 extract.py "$(src "${!v}" "alt$i")" "Alt$i" "Engine/Gen/Alt$i.cs"; fi
  done
  if ! out=$(dotnet build Bench/Bench.csproj $BUILD_FLAGS -clp:NoSummary 2>&1); then
    echo "$out" | grep -E 'error' | sort -u; exit 1
  fi
  echo "$out" | grep -E 'warning CS' | sort -u || true
}

cmd=${1:-}; shift || true
case "$cmd" in
  build) build ;;
  parity) build; dotnet Bench/bin/Release/net8.0/Bench.dll parity Candidate "$@" ;;
  winparity) build; win_run Bench/bin/Release/net48 Bench.exe parity Candidate "$@" ;;
  warmup) build; win_run Bench/bin/Release/net48 Bench.exe warmup ;;
  wake)
    if ! out=$(dotnet build Wake/Wake.csproj $BUILD_FLAGS 2>&1); then
      echo "$out" | grep -E 'error' | sort -u; exit 1
    fi
    win_run Wake/bin/Release/net48 Wake.exe
    ;;
  *) sed -n '2,15p' "$0"; exit 2 ;;
esac
