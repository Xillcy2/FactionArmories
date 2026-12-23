#!/bin/bash
# Offline check (no game started): ./run-check.sh [plan|rolls|all] [rolls]
# DOTNET = a .NET 11 SDK (default: dotnet on PATH). MEITOU_LOCK_SH = optional shell file with meitou_lock/meitou_unlock, so the check
# never runs while a test game is being staged.
cd "$(dirname "$0")"
if [ -n "${MEITOU_LOCK_SH:-}" ]; then
  source "$MEITOU_LOCK_SH"
  meitou_lock "FactionArmories offline check" || exit 1
  trap meitou_unlock EXIT
fi
cd FactionArmoriesCheck
"${DOTNET:-dotnet}" run -c Release -- "$@"
