# Development

## Maintaining

New here? Read the [README](../README.md), [Architecture](architecture.md) and this page. The rest is for looking up:
the [decision records](adrs/) say why something is as it is, and the [specs](initial-product-specs/) list what exists.

| When | What to do |
|---|---|
| A Dependabot pull request opens (weekly) | Merge it once the Tests workflow passes; one for `Apache.Ignite` needs [more](#java-modules) |
| Trivy or the NuGet audit fails a build | Update the package or image it names; an exception in `.trivyignore` needs a reason and an expiry date, after which the build fails again |
| Apache Ignite publishes a version | Upgrade it ([Contributing](../CONTRIBUTING.md#contribution-guidelines)), then [release](#release) |
| You change a setting, a decision or the node lifecycle | Update what [Contributing](../CONTRIBUTING.md#contribution-guidelines) lists; CI fails on most of what is forgotten |

## Java modules

The Ignite core jars come with the `Apache.Ignite` package. The optional modules the server uses (Kubernetes discovery,
REST API, JSON and the control utility, with their runtime dependencies) are listed in
`src/AspNetCore.IgniteServer/JavaLibs.props`: the build downloads them from Maven Central, verifies their SHA-256 and
copies them to `libs/`.

When upgrading Ignite (`IgniteVersion` in `Directory.Packages.props`):

* Run `scripts/update-java-libs.py`: it derives the dependencies from the modules' POMs again (without the jars the
  package ships, with those its own modules need and it lacks) and updates the hashes. An `Override` entry keeps its
  version (e.g., Jackson 2.21.7, fixing CVEs of Ignite's 2.19.0).
* Set the same version in the `ignite.apache.org/version` annotation of the `Chart.yaml` on the chart's release branch:
  the chart refuses rolling upgrades across Ignite minor versions by it. The Release workflow sets it in the pull
  requests it opens, and fails when the chart of the released version records another one.

Dependabot bumps `Apache.Ignite`; the Ignite Upgrade workflow then runs the script on its branch and pushes the updated
modules. Dependabot stops rebasing a pull request once someone else pushed to it (merge or close it, and let it open a
new one), and a push with `GITHUB_TOKEN` starts no workflows: re-run the Tests workflow of the pull request, or set a
`DEPENDABOT_PUSH_TOKEN` Dependabot secret (a token with `contents: write`).

## Tests

[Contributing](../CONTRIBUTING.md#building-and-testing) has the commands. Test with `-c Release`, as CI does: a Release
build has no sample keystores.

* **Unit tests** need neither Docker nor a JVM. The node lifecycle runs on the fake nodes of `FakeNodeLauncher`, whose
  stops a test can hold back to reproduce orderings that the integration tests cannot time; `Fake` answers the calls of
  any other Ignite interface by member name.
* **Integration tests** build the image from the `Dockerfile` (or take the one that `IGNITE_SERVER_IMAGE` names) and run
  it with Docker (Testcontainers), as one shared node and as clusters of their own, in parallel. Without Docker, they
  are skipped locally, but fail in CI (`CI=true`) or with `IGNITE_SERVER_IMAGE`.
* **Tests that tie texts together:** `ServerLogTests` fails when a log text that the integration tests wait for
  (`ServerLog.cs`) is no longer in the server's code, and `DocumentationTests` when a setting is not in
  [Configuration](configuration.md).

CI also tests the image with its
[Helm chart](https://github.com/dradoaica/helm-charts/tree/main/charts/aspnetcore-ignite-server) (a two-node persistent
cluster in kind, `helm test`): the chart of the branch of the same name in the chart repository (for a release,
`release/<version>`) if it exists, otherwise `main`, unless the `helm-charts-ref` input selects another revision. The
build fails below 78% unit test coverage of the lines of `src/`, and on a critical vulnerability of the image with a fix
(Trivy).

The logic of the workflows lives in scripts that also run locally:

| Script                                                       | What it does                                                                             |
|--------------------------------------------------------------|------------------------------------------------------------------------------------------|
| `scripts/test-chart.sh`                                      | The chart test, its NetworkPolicy and a rolling restart with data included, against any cluster that has the image (its header shows how to load it) |
| `scripts/ci/check-docs.sh`                                   | Checks the "Where to change what" table of [Architecture](architecture.md), that [Client library](client.md) (the readme of the NuGet package) has no relative links and, with `--diagrams`, the Mermaid diagrams |
| `scripts/ci/check-citations.py`                              | Part of `check-docs.sh`: what the guides and specs cite (symbols, tests, links, headings) exists |
| `scripts/ci/check-tla.sh`                                    | Model-checks the [TLA+ spec](tlaplus/README.md) of the node lifecycle                    |
| `scripts/ci/check-coverage.sh`                               | The coverage gate                                                                        |
| `scripts/ci/{resolve-chart-ref,check-paired-versions,bump-chart,release-tags,release-version,check-package-commit}.sh` | Which chart revision is tested, whether the versions match, the chart update of a release, the floating tags it moves, whether its tag is the built version, and whether that version was published from another commit |
| `scripts/ci/test-release-tags.sh`, `scripts/ci/test-scripts.sh` | Tests of these scripts, and of the certificates that `scripts/ssl/ssl.sh` generates  |
| `scripts/govern_check.py`                                    | The governance checker: e.g., approved records change only their status                  |

Run by hand (Run workflow), the Release workflow is a dry run: it builds the package and the image for every platform,
and publishes nothing.

## Release

The image comes first: the chart repository publishes a chart on every push to its `main`, and its pull requests
install the chart with its image.

1. Merge the release branch of this repository into `main`.
2. Publish a GitHub release whose tag is the version (e.g., `2.19.0`, or `2.19.0-rc.1`). The Release workflow tests once
   more, publishes the image, then the package (to GitHub Packages, and to nuget.org with a `NUGET_API_KEY` secret;
   without it, the workflow only warns).
    * The image is also tagged `2.19`, `2` and `latest`, each only when the release is the highest of its line: `2.18.3`
      after `2.19.0` moves only the tags of its own line, and a prerelease none.
    * For a patch release (not a prerelease), it also opens a pull request that moves the chart to the image (with a
      `HELM_CHARTS_TOKEN` secret), on the chart's branch of the same version if there is one, otherwise `main`. A new
      minor version of the image needs the chart released with it.
3. Merge the chart's release branch (e.g., `release/2.19.0`) into the `main` of the chart repository, which publishes
   the chart.

## Building the image

```
docker build -t aspnetcore.ignite-server:dev .
```

The image is the ASP.NET Core runtime image with a Java 17 runtime reduced to the modules Ignite needs (`jlink`).
Releases publish it for `linux/amd64` and `linux/arm64` (each built natively), with SBOM and provenance attestations.
`--build-arg VERSION=...` sets the assembly version. The [README](../README.md) shows how to run it.
