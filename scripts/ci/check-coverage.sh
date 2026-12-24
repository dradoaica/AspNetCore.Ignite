#!/usr/bin/env bash
# Fails when the line coverage of a Cobertura report is below a minimum (percent), so that coverage cannot drop
# unnoticed. The Tests workflow passes the minimum: a little below the coverage measured when the gate was added
# (79.6% of src/ by the unit tests, as ReportGenerator computes it in CI, 2026-11-30); raise it as coverage grows.
#   scripts/ci/check-coverage.sh coverage-report/Cobertura.xml 78
set -euo pipefail
report="${1:?usage: check-coverage.sh <cobertura.xml> <minimum-percent>}"
minimum="${2:?usage: check-coverage.sh <cobertura.xml> <minimum-percent>}"
# the line-rate of the root element: the report as a whole
rate="$(grep -oE '<coverage [^>]*line-rate="[0-9.]+"' "$report" | head -n 1 | grep -oE 'line-rate="[0-9.]+"' \
  | grep -oE '[0-9.]+' || true)"
if [[ -z "$rate" ]]; then
  echo "::error::No line-rate in ${report}."
  exit 1
fi
awk -v rate="$rate" -v minimum="$minimum" 'BEGIN {
  percent = rate * 100
  if (percent < minimum) {
    printf "::error::Line coverage %.1f%% is below the minimum of %s%%.\n", percent, minimum
    exit 1
  }
  printf "Line coverage %.1f%% (minimum %s%%)\n", percent, minimum
}'
