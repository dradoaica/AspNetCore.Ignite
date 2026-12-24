#!/usr/bin/env bash
# The cases of scripts/ci/resolve-chart-ref.sh, whose wrong answer would test or release the wrong chart, of
# scripts/ci/check-coverage.sh and of scripts/ssl/ssl.ps1 (without PowerShell, the latter only in CI).
#   scripts/ci/test-scripts.sh
set -euo pipefail

scripts="$(dirname "${BASH_SOURCE[0]}")"
work="$(mktemp -d)"
trap 'rm -rf "$work"' EXIT
failed=0

# check <description> <expected output> <expected exit code> <command...>
check() {
  local description="$1" expected="$2 (exit $3)" actual status=0
  shift 3
  actual="$("$@" 2> /dev/null)" || status=$?
  actual="$actual (exit $status)"
  if [[ "$actual" == "$expected" ]]; then
    echo "ok   $description"
  else
    echo "FAIL $description: expected '$expected', got '$actual'"
    failed=1
  fi
}

export HELM_CHARTS_REPOSITORY="$work/charts"
git init --quiet --initial-branch=main "$HELM_CHARTS_REPOSITORY"
git -C "$HELM_CHARTS_REPOSITORY" -c user.name=test -c user.email=test@example.com -c commit.gpgsign=false \
  commit --quiet --allow-empty --message=chart
git -C "$HELM_CHARTS_REPOSITORY" branch release/2.19.0

resolve="$scripts/resolve-chart-ref.sh"
check "a requested revision wins"             my-fix         0 "$resolve" my-fix release/2.19.0
check "the chart branch of the same name"     release/2.19.0 0 "$resolve" "" release/2.19.0
check "main without such a branch"            main           0 "$resolve" "" release/2.20.0
check "a branch that only ends with the name" main           0 "$resolve" "" 2.19.0
export HELM_CHARTS_REPOSITORY="$work/missing"
check "an unreachable repository is an error" ""             128 "$resolve" "" release/2.19.0

coverage="$scripts/check-coverage.sh"
echo '<coverage line-rate="0.8" version="1.9">' > "$work/report.xml"
echo '<coverage version="1.9">' > "$work/empty.xml"
check "coverage above the minimum" "Line coverage 80.0% (minimum 78%)" 0 "$coverage" "$work/report.xml" 78
check "coverage below the minimum" "::error::Line coverage 80.0% is below the minimum of 81%." 1 \
  "$coverage" "$work/report.xml" 81
check "a report without coverage says so" "::error::No line-rate in $work/empty.xml." 1 \
  "$coverage" "$work/empty.xml" 78

# Twice, as the files of the first run are still there for the second.
if [[ -n "${CI:-}" ]] || command -v pwsh > /dev/null; then
  cp -r "$scripts/../ssl" "$work" && cd "$work/ssl"
  for _ in 1 2; do pwsh -NoProfile ssl.ps1 < /dev/null &> "$work/ssl.log"; done
  extension() { openssl x509 -noout -in "$1" -ext "$2" | tail -n 1 | tr -d ' '; }
  fingerprint() { openssl x509 -noout -fingerprint; }
  stored() { keytool -exportcert -rfc -keystore "$1" -storepass 123456 -alias "$2" | fingerprint; }
  check "the certificates are of the last CA" $'server.crt: OK\nclient.crt: OK' 0 \
    openssl verify -CAfile ca.crt server.crt client.crt
  check "strict clients accept the CA" CA:TRUE 0 extension ca.crt basicConstraints
  check "the server certificate has its host names" DNS:server.dradoaica.com 0 extension server.crt subjectAltName
  check "the trust store has the last CA" "$(fingerprint < ca.crt)" 0 stored trust.jks certificateauthority
  check "the key store has the last certificate" "$(fingerprint < server.crt)" 0 stored server.jks server
else
  echo "skip scripts/ssl/ssl.ps1 (no pwsh)"
fi

exit "$failed"
