#!/usr/bin/env bash
# The cases of scripts/ci/resolve-chart-ref.sh and bump-chart.sh, whose wrong answer would test or release the wrong
# chart, of release-version.sh and check-package-commit.sh, of check-paired-versions.sh, check-coverage.sh and
# check-docs.sh (with check-citations.py), and of scripts/ssl/ssl.sh (without keytool, the latter only in CI). It also
# checks that every workflow fails when a part of a pipe fails.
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
check "a release takes its version's branch"  release/2.19.0 0 "$resolve" "" v2.19.0 v2.19.0
check "main for a release without a branch"   main           0 "$resolve" "" v2.20.0 v2.20.0
check "a prerelease takes the final version's" release/2.19.0 0 "$resolve" "" 2.19.0-rc.1 2.19.0-rc.1
check "no release: an empty tag"              release/2.19.0 0 "$resolve" "" release/2.19.0 ""
check "a branch that only ends with the name" main           0 "$resolve" "" 2.19.0
export HELM_CHARTS_REPOSITORY="$work/missing"
check "an unreachable repository is an error" ""             128 "$resolve" "" release/2.19.0

chart="$work/chart/Chart.yaml"
mkdir "$work/chart"
# write_chart <appVersion> <Ignite version>
write_chart() {
  printf '%s\n' "appVersion: \"$1\"" 'version: 2.19.4' 'annotations:' "  ignite.apache.org/version: \"$2\"" > "$chart"
}

bump="$scripts/bump-chart.sh"
write_chart 2.19.0 2.19.0
check "a patch release moves the chart" $'result=bumped\nnotes=' 0 "$bump" "$chart" 2.19.1 2.19.1
check "with its version and the Ignite version" \
  $'appVersion: "2.19.1"\nversion: 2.19.5\nannotations:\n  ignite.apache.org/version: "2.19.1"' 0 cat "$chart"
check "a chart that has the release stays" "result=up-to-date" 0 "$bump" "$chart" 2.19.1 2.19.1
check "but not with another Ignite version" "" 1 "$bump" "$chart" 2.19.1 2.18.0
check "a prerelease does not move the chart" "result=prerelease" 0 "$bump" "$chart" 2.19.2-rc.1 2.19.1
check "another minor version stays" "result=other-minor" 0 "$bump" "$chart" 2.20.0 2.20.0
write_chart 2.19.0 2.18.0
check "a move to another Ignite minor version is noted" "result=bumped
notes= It moves from Ignite 2.18.0 to 2.19.0, whose nodes cannot form one cluster: upgrading a running release needs \
a full stop." 0 "$bump" "$chart" 2.19.1 2.19.0

server="$(sed -n -E 's/.*<Version>(.*)<\/Version>.*/\1/p' "$scripts/../../src/Directory.Build.props")"
release="$scripts/release-version.sh"
check "the tag of the built version" "$server" 0 "$release" "v$server"
check "a prerelease of it" "$server-rc.1" 0 "$release" "$server-rc.1"
check "a mistyped tag is an error" "" 1 "$release" 0.91.0
check "but not in a dry run" 0.0.0-dryrun 0 env DRY_RUN=true "$release" 0.0.0-dryrun
check "a tag that is no version is an error" "" 1 env DRY_RUN=true "$release" '1.0.0$(id)'

# check-package-commit.sh with a curl that answers from files: published <HTTP status> <commit of the package>
mkdir "$work/bin"
cat > "$work/bin/curl" << EOF
#!/usr/bin/env bash
while [[ \$# -gt 0 ]]; do [[ "\$1" != --output ]] || cp "$work/package.nupkg" "\$2"; shift; done
cat "$work/status"
EOF
chmod +x "$work/bin/curl"
published() {
  printf '%s' "$1" > "$work/status"
  python3 -I -c 'import sys, zipfile
with zipfile.ZipFile(sys.argv[1], "w") as package:
    package.writestr("AspNetCore.Ignite.nuspec", sys.argv[2])' "$work/package.nupkg" \
    "<metadata><repository type=\"git\" url=\"https://example.com\" commit=\"$2\" /></metadata>"
}
package_commit() {
  PATH="$work/bin:$PATH" GITHUB_PACKAGES_TOKEN=x "$scripts/check-package-commit.sh" Owner 2.19.0 "$1"
}
published 404 ""
check "a version that is not published yet" "2.19.0 is not published yet." 0 package_commit aaa1
published 200 aaa1
check "a release that is run again" "2.19.0 is published already, from the same commit." 0 package_commit aaa1
check "a published version from another commit is an error" "" 1 package_commit bbb2
published 200 ""
check "a published version without its commit is an error" "" 1 package_commit aaa1
published 500 ""
check "another answer of GitHub Packages is an error" "" 1 package_commit aaa1

paired="$scripts/check-paired-versions.sh"
write_chart "$server" 2.19.0
check "the chart of a release branch has the server's version" \
  "server $server, chart appVersion $server (helm-charts@release/$server)" 0 "$paired" "$work/chart" "release/$server"
write_chart 0.0.1 2.19.0
behind="server $server, chart appVersion 0.0.1"
check "another version is an error" "$behind (helm-charts@release/$server)
::error::helm-charts@release/$server has appVersion 0.0.1, but this branch builds $server." 1 \
  "$paired" "$work/chart" "release/$server"
check "but a notice on main" "$behind (helm-charts@main)
::notice::The chart on main has appVersion 0.0.1, this branch builds $server." 0 "$paired" "$work/chart" main

mkdir -p "$work/repo/docs" "$work/repo/scripts/ci"
git init --quiet "$work/repo"
cp "$scripts/check-docs.sh" "$scripts/check-citations.py" "$work/repo/scripts/ci"
# write_docs <heading> <name in the table> <link target in docs/client.md>
write_docs() {
  printf '%s\n' "## $1" '| To change | Look at |' '|---|---|' "| x | \`$2\` |" > "$work/repo/docs/architecture.md"
  printf '%s\n' '## Thick clients' "[anchor](#thick-clients) [absolute](https://example.com) [other]($3)" \
    > "$work/repo/docs/client.md"
  touch "$work/repo/docs/kubernetes.md"
  git -C "$work/repo" add .
}
docs="$work/repo/scripts/ci/check-docs.sh"
write_docs "Where to change what" check-docs.sh https://example.org
check "docs whose names exist pass" "" 0 "$docs"
write_docs "Where to change what" missing.cs https://example.org
check "a name that is no file is an error" \
  "::error file=docs/architecture.md::'missing.cs' (Where to change what) is not a file of the repository" 1 "$docs"
write_docs "Where to look" missing.cs https://example.org
check "a table that is not found is an error" \
  "::error file=docs/architecture.md::The table under 'Where to change what' was not found." 1 "$docs"
write_docs "Where to change what" check-docs.sh kubernetes.md
check "a relative link in the package's readme is an error" "](kubernetes.md
::error file=docs/client.md::A relative link (above): the file is also the readme of the NuGet package." 1 "$docs"

# write_citations <file>: cites a class, a member, a test, a file, and a heading in both forms
write_docs "Where to change what" check-docs.sh https://example.org
mkdir -p "$work/repo/tests" "$work/repo/docs/adrs"
write_citations() {
  echo '`NodeRunner`, `Node.Start`, `Host.Run`, `Start_Works`, `tests/Node.cs` (Where to change what in `docs/architecture.md`)' \
    '`docs/architecture.md` (Where to change what)' > "$work/repo/$1"
}
echo 'class Node { void Start() {} } class NodeRunner {}' > "$work/repo/tests/Node.cs"
echo 'class Host { void Run() {} }' > "$work/repo/tests/Host.cs"
echo 'class NodeTests { void Start_Works() {} }' > "$work/repo/tests/NodeTests.cs"
write_citations docs/page.md
echo '[why](page.md)' > "$work/repo/docs/other.md"
check "citations that exist pass" "" 0 "$docs"
echo 'class Node { void Run() {} } class NodeRun {}' > "$work/repo/tests/Node.cs"
rm "$work/repo/tests/Host.cs"
echo 'class NodeTests { void Run_Works() {} }' > "$work/repo/tests/NodeTests.cs"
echo '[why](page.md#why) [gone](gone.md)' > "$work/repo/docs/other.md"
sed -i 's/(Where to change what/(Where to look/g; s/Node\.cs/Gone.cs/' "$work/repo/docs/page.md"
write_citations docs/adrs/0001-record.md
check "citations of what was renamed are errors, except in records" "::error file=docs/other.md::page.md#why: no such heading
::error file=docs/other.md::gone.md: no such file
::error file=docs/page.md::\`NodeRunner\`: no code names NodeRunner
::error file=docs/page.md::\`Host.Run\`: no file has the class Host
::error file=docs/page.md::\`Node.Start\`: Node has no such member
::error file=docs/page.md::\`Start_Works\`: no test has that name
::error file=docs/page.md::\`tests/Gone.cs\`: no such file
::error file=docs/page.md::Where to look in \`docs/architecture.md\`: no such heading
::error file=docs/page.md::Where to look in \`docs/architecture.md\`: no such heading" 1 "$docs"

# GitHub's default shell ignores a failure on the left side of a pipe: with the list of releases missing, the Release
# workflow would move latest to a patch of an older line.
default_shell() { grep -L -E '^ {4}shell: bash$' "$@" || true; }
check "every workflow sets bash with pipefail" "" 0 default_shell "$scripts"/../../.github/workflows/*.yml

coverage="$scripts/check-coverage.sh"
echo '<coverage line-rate="0.8" version="1.9">' > "$work/report.xml"
echo '<coverage version="1.9">' > "$work/empty.xml"
check "coverage above the minimum" "Line coverage 80.0% (minimum 78%)" 0 "$coverage" "$work/report.xml" 78
check "coverage below the minimum" "::error::Line coverage 80.0% is below the minimum of 81%." 1 \
  "$coverage" "$work/report.xml" 81
check "a report without coverage says so" "::error::No line-rate in $work/empty.xml." 1 \
  "$coverage" "$work/empty.xml" 78

# Twice, as the files of the first run are still there for the second, which renews the certificates and keeps the CA.
if [[ -n "${CI:-}" ]] || command -v keytool > /dev/null; then
  cp -r "$scripts/../ssl" "$work" && cd "$work/ssl"
  # as in a new clone, also where the script was run before
  rm -f ca.key ca.crt index.txt serial
  generate() { ./ssl.sh < /dev/null &> "$work/ssl.log" || { cat "$work/ssl.log"; exit 1; }; }
  generate && cp ca.crt first-ca.crt && cp server.crt first-server.crt && generate
  extension() { openssl x509 -noout -in "$1" -ext "$2" | tail -n 1 | tr -d ' '; }
  fingerprint() { openssl x509 -noout -fingerprint; }
  differ() { cmp -s "$1" "$2" || { echo "$1 $2 differ"; return 1; }; }
  stored() { keytool -exportcert -rfc -keystore "$1" -storepass 123456 -alias "$2" | fingerprint; }
  check "the certificates are of the last CA" $'server.crt: OK\nclient.crt: OK' 0 \
    openssl verify -CAfile ca.crt server.crt client.crt
  check "a second run keeps the CA" "" 0 cmp ca.crt first-ca.crt
  check "and renews the certificates" "first-server.crt server.crt differ" 1 differ first-server.crt server.crt
  check "strict clients accept the CA" CA:TRUE 0 extension ca.crt basicConstraints
  check "the server certificate has its host names" DNS:server.dradoaica.com 0 extension server.crt subjectAltName
  check "the trust store has the last CA" "$(fingerprint < ca.crt)" 0 stored trust.jks certificateauthority
  check "the key store has the last certificate" "$(fingerprint < server.crt)" 0 stored server.jks server
else
  echo "skip scripts/ssl/ssl.sh (no keytool)"
fi

exit "$failed"
