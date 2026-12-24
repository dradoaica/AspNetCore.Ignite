#!/usr/bin/env bash
# Fails when any project of the solution uses a package, direct or transitive, with a known vulnerability of severity
# High or Critical. Lower severities are listed, not fatal. Needs network access to the package sources, and jq; the
# .NET SDK restores the solution first.
set -euo pipefail

solution="${1:-AspNetCore.Ignite.slnx}"
if ! report="$(dotnet list "$solution" package --vulnerable --include-transitive --format json)"; then
  # dotnet writes its errors where the report would be
  echo "$report" >&2
  exit 1
fi
findings="$(jq -r '
  .projects[] | .path as $project | .frameworks[]? | (.topLevelPackages[]?, .transitivePackages[]?)
  | .id as $package | .resolvedVersion as $version | .vulnerabilities[]?
  | "\(.severity)\t\($package) \($version)\t\(.advisoryurl)\t\($project)"' <<<"$report")"

if [[ -z "$findings" ]]; then
  echo "No vulnerable packages."
  exit 0
fi

echo "$findings"
if grep -qE '^(High|Critical)'$'\t' <<<"$findings"; then
  echo "Vulnerable packages of severity High or Critical found." >&2
  exit 1
fi
