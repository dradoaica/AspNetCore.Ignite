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

Fixed within this decision (Tier 3): the image set no locale. The Temurin image, on which the 2.18.0 image is based,
sets `LANG` and `LC_ALL` to `en_US.UTF-8`; the ASP.NET Core image sets neither, so Java named files in ASCII only, and
Ignite names the files of a persistent cache after the cache and its group. Shown on nodes of both images (Ignite
2.18.0, 2026-12-24), with caches named `bücher` and `bächer`:

* In a cache group, as this library creates caches by default, they worked, but Ignite could not write their
  configuration: they were gone after the next restart, without a word in the log. Once the application created them
  again, their entries were back.
* Without a group, creating one halted the node with exit code `130` ("Malformed input or input contains unmappable
  characters").
* A node upgraded from the 2.18.0 image became ready without such caches, again without a word in the log, and halted
  when an application asked for one that has no group.

With `LANG=C.UTF-8` in the final stage of the `Dockerfile`, all of them were back with their entries: those of the
2.18.0 volume, and those of a node that had halted.

Also simplified within this decision (Tier 3): the module `jdk.internal.jvmstat` is no longer in the runtime, nor in the
`--add-opens` list. Ignite's own list has it, but no class in the image's jars uses it, and the JVM does not resolve it:
every `control.sh` call began with the warning "Unknown module: jdk.internal.jvmstat specified to --add-opens". A node's
start still logs that warning, and the one for `--add-exports`, as Ignite.NET adds both options itself.

Both were implemented in 2.19.0, authorized by the maintainer on 2026-12-24 before acceptance, which remains the
maintainer's (the decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D4)
- `Dockerfile` (jre stage)
- `src/AspNetCore.IgniteServer/config/jvm-add-opens.args`
- `.github/dependabot.yml` (docker ignore)
- ADR-0001
