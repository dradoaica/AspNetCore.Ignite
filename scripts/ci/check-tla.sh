#!/usr/bin/env bash
# Model-checks the TLA+ spec of the node lifecycle (docs/tlaplus/ServerLifecycle) with TLC: every config must hold.
# TLC is the tla2tools.jar of the v1.7.4 release (a release is never rebuilt, so its SHA-256 stays valid), downloaded
# into TLC_DIR (default: a temporary directory) unless it is already there. It needs Java 11 or later.
#   scripts/ci/check-tla.sh [config...]    (default: every MC*.cfg of the spec)
set -euo pipefail

root="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
spec_dir="$root/docs/tlaplus/ServerLifecycle"
tlc_version="1.7.4"
tlc_sha256="936a262061c914694dfd669a543be24573c45d5aa0ff20a8b96b23d01e050e88"
tlc_dir="${TLC_DIR:-$(mktemp -d)}"
jar="$tlc_dir/tla2tools-$tlc_version.jar"

mkdir -p "$tlc_dir"
if [[ ! -f "$jar" ]] || ! echo "$tlc_sha256  $jar" | sha256sum --check --status; then
  curl -sSfL --retry 3 -o "$jar" "https://github.com/tlaplus/tlaplus/releases/download/v$tlc_version/tla2tools.jar"
  echo "$tlc_sha256  $jar" | sha256sum --check --quiet
fi

cd "$spec_dir"
if [[ $# -eq 0 ]]; then
  set -- MC*.cfg
fi

failed=0
for config in "$@"; do
  config="${config%.cfg}"
  log="$tlc_dir/$config.log"
  echo "== $config"
  # the states directory goes next to the jar, not into the repository
  if java -XX:+UseParallelGC -cp "$jar" tlc2.TLC -workers auto -metadir "$tlc_dir/states-$config" \
      -config "$config.cfg" ServerLifecycle.tla > "$log" 2>&1 &&
     grep -q "No error has been found" "$log"; then
    grep -E "distinct states found|Finished in" "$log" | tail -2
  else
    # the error and its trace
    cat "$log"
    failed=1
  fi
done

exit "$failed"
