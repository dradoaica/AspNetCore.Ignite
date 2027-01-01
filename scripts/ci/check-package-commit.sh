#!/usr/bin/env bash
# Fails when GitHub Packages already has this version of the package, built from another commit: a package cannot be
# replaced (the push skips it), so the release would move the image to the new commit and keep the old package beside it.
# A release that is run again, from the same commit, passes.
#   GITHUB_PACKAGES_TOKEN=<token> scripts/ci/check-package-commit.sh <owner> <version> <commit>
set -euo pipefail

owner="$1" version="$2" commit="$3"
# the names are lowercase there, whatever the package's are
package=aspnetcore.ignite
nupkg="$(mktemp)"
trap 'rm -f "$nupkg"' EXIT

status="$(curl -sS --location --retry 3 --user "x:${GITHUB_PACKAGES_TOKEN}" --output "$nupkg" --write-out '%{http_code}' \
  "https://nuget.pkg.github.com/${owner,,}/download/${package}/${version,,}/${package}.${version,,}.nupkg")"
case "$status" in
  404) echo "${version} is not published yet."; exit 0 ;;
  200) ;;
  *) echo "::error::GitHub Packages answered ${status} for version ${version} of the package." >&2; exit 1 ;;
esac

published="$(unzip -p "$nupkg" '*.nuspec' | sed -n -E 's/.*<repository [^>]*commit="([0-9a-f]+)".*/\1/p')"
if [[ "$published" != "$commit" ]]; then
  echo "::error::Version ${version} is already published from commit ${published:-unknown}, not ${commit}: release a new version instead." >&2
  exit 1
fi

echo "${version} is published already, from the same commit."
