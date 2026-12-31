#!/usr/bin/env bash
# Prints the version that a release publishes: its tag, without a leading v. It must be a version, as a tag name may
# contain e.g. $(...) and reaches the commands of jobs that hold the publishing tokens; and it must be the <Version> of
# src/Directory.Build.props (a prerelease adds a suffix), as a mistyped tag (e.g., 2.91.0) would publish a package that
# cannot be deleted. With DRY_RUN=true, which publishes nothing, any version will do.
#   DRY_RUN=false scripts/ci/release-version.sh v2.19.0
set -euo pipefail

version="${1#v}"
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "::error::The release tag is not a version (e.g., 2.19.0 or 2.19.0-rc.1)." >&2
  exit 1
fi

props="$(dirname "${BASH_SOURCE[0]}")/../../src/Directory.Build.props"
expected="$(sed -n -E 's/.*<Version>(.*)<\/Version>.*/\1/p' "$props")"
if [[ "${DRY_RUN:-false}" != true && "${version%%-*}" != "$expected" ]]; then
  echo "::error::The release tag is ${version}, but this commit builds ${expected} (src/Directory.Build.props)." >&2
  exit 1
fi

echo "$version"
