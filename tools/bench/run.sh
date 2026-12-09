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
set -euo pipefail
cd "$(dirname "$0")"
export PATH="$HOME/.dotnet:$PATH" DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1 MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_USE_MSBUILD_SERVER=0

# Materialize a source spec (path or git:<rev>) as a file; print its path.
src() {
  case "$1" in
    git:*) mkdir -p .src; git show "${1#git:}:REPEATER9000.cs" > ".src/$2.cs"; echo ".src/$2.cs" ;;
    *) echo "$1" ;;
  esac
}

win_dir() {
  echo "$(wslpath "$(cmd.exe /c 'echo %TEMP%' 2>/dev/null | tr -d '\r')")/r9k-$1"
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
  if ! out=$(dotnet build Bench/Bench.csproj -c Release -v q -nologo -nodeReuse:false -clp:NoSummary 2>&1); then
    echo "$out" | grep -E 'error' | sort -u; exit 1
  fi
  echo "$out" | grep -E 'warning CS' | sort -u || true
}

# Run Bench.exe on the Windows host from a private copy (WSL cannot run net48 directly).
win() {
  local dir; dir=$(win_dir bench)
  rm -rf "$dir" && mkdir -p "$dir" && cp Bench/bin/Release/net48/* "$dir"/
  (cd "$dir" && ./Bench.exe "$@" | tr -d '\r')
}

cmd=${1:-}; shift || true
case "$cmd" in
  build) build ;;
  parity) build; dotnet Bench/bin/Release/net8.0/Bench.dll parity Candidate "$@" ;;
  winparity) build; win parity Candidate "$@" ;;
  warmup) build; win warmup ;;
  wake)
    if ! out=$(dotnet build Wake/Wake.csproj -c Release -v q -nologo -nodeReuse:false 2>&1); then
      echo "$out" | grep -E 'error' | sort -u; exit 1
    fi
    dir=$(win_dir wake)
    rm -rf "$dir" && mkdir -p "$dir" && cp Wake/bin/Release/net48/* "$dir"/
    (cd "$dir" && ./Wake.exe | tr -d '\r')
    ;;
  *) sed -n '2,16p' "$0"; exit 2 ;;
esac
