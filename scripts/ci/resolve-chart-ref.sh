#!/usr/bin/env bash
# Prints the revision of dradoaica/helm-charts whose aspnetcore-ignite-server chart is tested with this branch:
# the first argument if it is not empty, else the branch of the same name as the second argument (the chart branch
# released together with this branch) if it exists, else main. For a release, whose ref is its tag, the third argument is
# that tag: the branch is then the one of its version.
#   scripts/ci/resolve-chart-ref.sh "" release/2.19.0
#   scripts/ci/resolve-chart-ref.sh "" v2.19.0 v2.19.0
set -euo pipefail

requested="${1:-}"
branch="${2:?usage: resolve-chart-ref.sh <requested-ref-or-empty> <branch> [release-tag]}"
if [[ -n "${3:-}" ]]; then
  tag="${3#v}"
  # a prerelease (2.19.0-rc.1) is tested with the chart of its final version
  branch="release/${tag%%-*}"
fi
repository="${HELM_CHARTS_REPOSITORY:-https://github.com/dradoaica/helm-charts.git}"

if [[ -n "$requested" ]]; then
  echo "$requested"
  exit
fi

# 2 means that there is no such branch; a repository that cannot be read is an error, not a reason to take main
status=0
git ls-remote --exit-code "$repository" "refs/heads/${branch}" > /dev/null || status=$?
case "$status" in
  0) echo "$branch" ;;
  2) echo main ;;
  *) exit "$status" ;;
esac
