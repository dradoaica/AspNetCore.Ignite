---
id: ADR-0004
status: Proposed
date: 2026-11-30
decides: "Java runtime of the server image"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0001 ]
supersedes: [ ]
superseded-by: ""
---

# Run the node on a Java 17 runtime reduced with jlink, inside the ASP.NET Core image

## Context and Problem Statement

The embedded node needs a JVM in the .NET image. The `Dockerfile` builds a Java 17 runtime with `jlink` from the Eclipse
Temurin 17 JDK, with only the modules Ignite needs, and copies it into the ASP.NET Core runtime image (the `jre` stage
of `Dockerfile`). Ignite needs 24 `--add-opens` options on Java 17
(`src/AspNetCore.IgniteServer/config/jvm-add-opens.args`).

This record documents a decision the code already embodies (existing-system map, D4); accepting it
makes it binding.

## Considered Options

* Temurin 17, reduced with jlink, copied into the ASP.NET Core image
* A full JRE or JDK in the image (unverified – please confirm)
* A newer Java (e.g., 21) (unverified – please confirm; the `--add-opens` list would need revalidation)

## Decision Outcome

Chosen option: "Temurin 17, reduced with jlink", because Ignite 2 is built and tested on Java 17 here,
and a jlink runtime keeps only the modules the node uses (the `jre` stage of `Dockerfile`).

### Consequences

* Good, because a smaller image with fewer packages to patch
* Good, because one tested Java version
* Bad, because Java 17 is pinned (`.github/dependabot.yml`); a move needs the module list and `--add-opens` revalidated
* Bad, because a missing JDK module shows only at run time
* Bad, because only the runtime is copied, not what the Temurin image sets for it: the image has to set the UTF-8 locale
  itself (`LANG` in the `Dockerfile`), without which Java cannot name a file with a character outside ASCII
* Bad, because the JVM options write a heap dump as large as the heap to `/tmp/heapdump.hprof` on out-of-memory
  (`IgniteConfigurationFactory.CreateDefault`): it can hold passwords the JVM had in memory, and in the Helm chart it
  lands on an `emptyDir` without a size limit. `EXTRA_JVM_OPTS` changes the path or turns the dump off
  (Configuring Memory in `docs/configuration.md`); a size limit smaller than the heap would get the pod evicted;
  `SECURITY.md` (Mind heap dumps) warns about it

### Confirmation

The integration tests and the arm64 smoke test run the image (job `image-arm64` of `.github/workflows/tests.yml`);
among them, `NamesThatAreNoPlainFileNames_DoNotHaltTheNode` creates a cache whose name is not ASCII. The control utility
uses the same runtime (`src/AspNetCore.IgniteServer/control.sh`).

## More Information

Fixed within this decision (Tier 3):

* The image set no locale, so Java named files in ASCII only, and Ignite names the files of a persistent cache after the
  cache and its group. Caches with names such as `bücher` were gone after a restart, without a word in the log, or,
  without a group, halted the node with exit code `130`; a node upgraded from the 2.18.0 image, whose base sets
  `en_US.UTF-8`, lost sight of its caches too. With `LANG=C.UTF-8` in the final stage of the `Dockerfile`, all of them
  were back with their entries (Ignite 2.18.0, 2026-12-24).
* The module `jdk.internal.jvmstat` is no longer in the runtime, nor in the `--add-opens` list: no class in the image's
  jars uses it, and every `control.sh` call warned about it. A node's start still does, as Ignite.NET adds the option
  itself.

Implemented in 2.19.0 on 2026-12-24, authorized by the maintainer before acceptance, which remains the maintainer's (the
decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D4)
- `Dockerfile` (jre stage)
- `src/AspNetCore.IgniteServer/config/jvm-add-opens.args`
- `.github/dependabot.yml` (docker ignore)
- ADR-0001
