---
# Required metadata (see docs/change-records/README.md). Keep keys; fill values.
id: CR-0001                # NNNN = the number in this file's name
status: Draft              # Draft | Submitted | Approved | Implemented | Rolled back | Closed
date: 2026-12-12           # date of the last status change
owner: "dradoaica"         # who executes the change
approved-by: [ ]            # set by a human only
risk: "High"               # Low | Medium | High
change-type: "Normal"      # Standard | Normal | Emergency (per org)
requested-by: "dradoaica"
planned-window: "Once Apache Ignite 2.19.0 is on Maven Central and NuGet; no fixed date"
depends-on: [ ADR-0002, ADR-0007, ADR-0009, ADR-0011, ADR-0022, ADR-0024 ]
---

# Change record: release 2.19.0

## Summary

Release 2.19.0 of the server image, the `AspNetCore.Ignite` package and the Helm chart on Apache Ignite 2.19.0
(ADR-0022), with the breaking changes of `docs/upgrading.md`. Clusters move with a full stop: Ignite 2.19 nodes cannot
join 2.18 ones, and the chart's StatefulSet is recreated. Risk is High because a migrated cluster goes back to 2.18
only by restoring a backup taken before the upgrade.

## Motivation / drivers

- Ignite 2.19 closes an authentication gap of every image up to 2.18.x: JDBC clients of protocol versions before 2.5.0
  reach port 10800 without credentials (ADR-0009, More Information). Every user who can log in to such an image also
  reads the passwords of its key and trust stores in `SYS.CONFIGURATION`, where Ignite 2.19 leaves them out.
- Ignite 2.19 moves REST to a supported Jetty (12.1) and makes Calcite the default SQL engine.
- The 2.19.0 changes are done and wait only for Ignite 2.19.0 (ADR-0002, Consequences; ADR-0022).

## Scope

**In scope:** the `IgniteVersion` bump and the Java modules derived from it (ADR-0007); building, testing and
publishing the three artifacts (`docs/development.md`, Release); a reference migration of one chart-deployed cluster.

**Out of scope:** certificate reload instead of restart (ADR-0011, open item); a JDBC switch (ADR-0009); signature
checks of the Java modules (ADR-0007, open item); the 2.18 line; operators' own migrations.

## Impact assessment

| Area                  | Impact                                                                                                     |
|-----------------------|------------------------------------------------------------------------------------------------------------|
| Users / customers     | Breaking for every artifact: the server's defaults and settings, the library's API and target, the chart's values (`docs/upgrading.md`). Thick clients and nodes need Java 17 and Calcite's jars. |
| Services / components | Jetty 11.0.24 → 12.1.15; Jackson 2.21.7 → 2.22.3 and slf4j 1.7.36 → 2.0.19; Spring 5.3 → 6.2; Calcite is the default SQL engine. Calcite's jars (Jackson and slf4j among them) come from the package, or from `JavaLibs.props` where it lacks them (2.19.0-rc0 lacked 15 of 21). |
| Data / schema         | 2.19 reads 2.18 data (tried with checkpointed data on 2.19.0-rc1; ADR-0009, More Information); 2.18 reading 2.19 data is unverified, so treated as impossible. The chart reuses the data volumes. |
| Security              | Closes the JDBC gap. With SSL, Ignite also reloads the stores 7 days before expiry (ADR-0011). New Java modules are pinned on first download (ADR-0007). |
| Operations            | Full cluster stop. The password applies cluster-wide from the first 2.19 node. `ALTER USER` runs on Calcite. In-memory eviction starts at 95%. |

## Preconditions

- [ ] Ignite 2.19.0 is on Maven Central and NuGet (on 2026-12-31, the vote on 2.19.0-rc2 had passed and it was on
      Maven Central, but not yet on NuGet. The release is the commit of rc2, `58d9a2e7`. On 2026-12-28, the image built
      on rc2 passed the integration tests. On 2026-12-31, one built on the final packages passed on MicroK8s: a fresh
      install of the chart, and the upgrade from chart 2.18.2 with its data).
- [ ] `apacheignite/ignite:2.19.0` is on Docker Hub, as the `ignite` chart runs it by default and is published from the
      same branch (not there yet on 2026-12-31).
- [ ] The maintainer has decided which records in `depends-on` (all `Proposed`) must be `Accepted` on `main` first.
- [ ] After the bump, `JavaLibs.props` lists the four Ignite modules (2.19.0), `jetty-http`, `-io`, `-server`, `-util`,
      `-xml`, `-session`, `-security` and `jetty-ee11-servlet` (12.1.15) and `jakarta.servlet-api` (6.1.0), as derived
      from 2.19.0-rc2 on 2026-12-28 (13 entries), plus any jar of `libs/ignite-calcite` that the package lacks (none in
      2.19.0-rc2, 15 in 2.19.0-rc0). A hash change without a version change is investigated.
- [ ] The published `libs/` holds every jar of `libs/ignite-calcite` in Ignite's binary release (from the package, or
      added by `scripts/update-java-libs.py`) and one version of each jar; the solution builds without new warnings.
      If the package lacks some of them, as 2.19.0-rc0 did (it shipped 6 of 21, and no node could start), the Java 17
      item of "Moving to Apache Ignite 2.19.0" in `docs/upgrading.md` names them for applications that start nodes.
- [ ] The chart's release branch records `ignite.apache.org/version: "2.19.0"` (the Release workflow fails otherwise)
      and is on dradoaica/helm-charts, so that the Tests and Release workflows test it rather than the chart of `main`
      (there since 2026-12-31).
- [ ] The Tests workflow passes on the 2.19.0 image, with `upgrade-test` (chart 2.18.2 migrated with its data), and
      `scripts/test-chart.sh` passes on MicroK8s.
- [ ] On the final Ignite 2.19.0, `INSERT` of `3.5` into a `DECIMAL` column without a scale and a `SELECT` over REST
      (`cmd=qryfldexe`) have been tried again, and so have a `SELECT COUNT(*)` of a table without backups while a node
      is down and the statements of "SQL that Calcite refuses" in `docs/upgrading.md`: where Calcite now answers
      correctly, the warnings there and in the `ignite` chart's README (all seen again on 2.19.0-rc2,
      2026-12-28) are removed.
- [ ] The rollback of part B has been rehearsed on a test cluster: migrated to 2.19, then restored to 2.18.

## Implementation plan

**A. Release (maintainer)**

1. Bump `IgniteVersion` to 2.19.0 by hand and run `scripts/update-java-libs.py`; review the `JavaLibs.props` diff. Not
   through Dependabot: its pull requests target `main`, which has this layout and script only after step 3.
2. Check the preconditions above, and update what waited for 2.19 (existing-system map Risk 1, the ADR-0007 note).
   Move the base image digests of the `Dockerfile` to the current ones, as Dependabot does not run before step 3.
3. Bring the changes to `main` as one squashed commit, once their head's CI is green.
4. Publish the GitHub release `2.19.0`: the Release workflow publishes the image (`2.19.0`, `2.19`, `2`, `latest`), then
   the package.
5. Merge the chart's 2.19.0 release branch into the `main` of dradoaica/helm-charts. Its root `README.md` stays as it
   is: 2.19.x remains the preview version of both Ignite 2 charts, and 2.18.x the stable one.

**B. One chart-deployed cluster (operator)**

1. Back up: `control.sh --snapshot create <name> --sync` (copied off the volumes), volume snapshots where available,
   the chart values and the current password.
2. Follow `docs/upgrading.md` (Helm chart, Steps): set the password, stop the cluster cleanly, delete the StatefulSet
   with `--cascade=orphan`, and `helm upgrade --reset-then-reuse-values` with the volume settings it lists.

## Validation plan

- The Release workflow succeeds; the image has both platforms and its attestations; the package is on both feeds.
- The published image's quick start (README): `/health/readiness` is `Healthy`, the node logs Ignite 2.19.0, and a
  thin client logs in with the set password and runs `SELECT 1`. With `USE_CLIENT_SSL`, `SYS.CONFIGURATION` has no
  store password (seen only in the source of Ignite's 2.19 branch so far).
- On MicroK8s, a fresh install and a part B migration end with every pod ready, `control.sh --state` `ACTIVE`, and the
  data written before the migration readable.

## Rollback plan

**A.** Before step 4, nothing is published: revert the bump. After it: unlist the package on nuget.org (it cannot be
deleted) and delete it from GitHub Packages; mark the GitHub release as a pre-release, so that later releases do not
count it; point `latest` and `2` back to the 2.18.0 image (`docker buildx imagetools create`), but not `2.19`, which
must never name an image that cannot read 2.19 data. Clusters that already run 2.19 on `latest` or `2` must be set to
`2.19.0` first, or follow part B; revert the chart on dradoaica/helm-charts (whether its version leaves the chart index
is unverified – please confirm); open a problem record, and fix forward in 2.19.1.

**B.** Stop the cluster and delete its StatefulSet, restore the volumes from step B1 (or the snapshot into an empty
2.18 cluster), `helm rollback` to the 2.18 revision, and give the clients the previous password. Writes since the
backup are lost.

## Communications

- The GitHub and chart release notes: the breaking changes, the full-stop migration, a link to `docs/upgrading.md`,
  and the JDBC gap of 2.18.x (`SECURITY.md`).
- On a rollback: a notice on both releases, with the problem record.

## Approvals

| Role                          | Name | Date |
|-------------------------------|------|------|
| Maintainer (release approval) |      |      |

## Post-implementation

- **Actual outcome:** {after change}
- **Follow-ups:** the open items of ADR-0011 (reload on 2.19) and ADR-0007 (signatures); {others}

## Sources

- User stories: none.
- ADRs (all `Proposed`): ADR-0002 (Consequences), ADR-0007 (More Information), ADR-0009 (More Information), ADR-0011
  (More Information), ADR-0022, ADR-0024.
- `docs/upgrading.md`, `docs/development.md` (Release), `.github/workflows/release.yml`, `.github/workflows/tests.yml`,
  `scripts/update-java-libs.py`.
- Apache Ignite's [2.19.0 release notes](https://github.com/apache/ignite/blob/ignite-2.19/RELEASE_NOTES.txt), its
  [2.19.0-rc2](https://github.com/apache/ignite/releases/tag/2.19.0-rc2), and the votes on rc1 and rc2 on
  [dev@ignite.apache.org](https://lists.apache.org/list.html?dev@ignite.apache.org) (since 2026-12-22).
