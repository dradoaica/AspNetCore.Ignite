---
id: ADR-0001
status: Proposed
date: 2026-11-30
decides: "process model of the Apache Ignite server node"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ]
supersedes: [ ]
superseded-by: ""
---

# Host each Apache Ignite 2 server node in a .NET process (Ignite.NET embedded mode)

## Context and Problem Statement

The repository ships an Apache Ignite 2 server for containers and Kubernetes. Something has to start the
node, read its settings, report health and metrics, rotate passwords and certificates, and stop it gracefully. The
code runs one node per process, started by a .NET generic host through Ignite.NET's `Ignition.Start`, which loads a
JVM into the process (`README.md:3-5`, `docs/architecture.md:5-8`, `src/AspNetCore.IgniteServer/INodeLauncher.cs:14-20`).

This record documents a decision the code already embodies (existing-system map, D1); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* Ignite.NET embedded mode: a .NET host starts one node in its own process
* The Apache Ignite binary distribution or its Java image, configured by Spring XML only (`apacheignite/ignite`, named in `docs/upgrading.md:129-130`)
* A Java host (e.g., Spring Boot) around the Ignite Java API (unverified – please confirm)

## Decision Outcome

Chosen option: "Ignite.NET embedded mode", because it lets the server own the node's lifecycle (start,
activation, restart, graceful stop, exit codes) and its operations (health, metrics, password and certificate
rotation) in the .NET stack that the client library and its users already use, with one process per container.

### Consequences

* Good, because the lifecycle, health, metrics and rotation logic is .NET code with unit tests that need no JVM (`INodeLauncher` and the fake launcher of the unit tests)
* Good, because one image and one process per node, as Kubernetes expects
* Bad, because two runtimes share one process and its memory budget (`docs/configuration.md:306-331`), and the image needs a runtime workaround (`COMPlus_EnableAlternateStackCheck`, `Dockerfile:35-37`)
* Bad, because Ignite.NET defects reach the server directly (e.g., the baseline workaround of `src/AspNetCore.IgniteServer/ClusterActivator.cs:182-205`)
* Bad, because every Ignite upgrade waits for the matching `Apache.Ignite` NuGet package

### Confirmation

`IgniteServerRunner` starts and stops nodes only through `INodeLauncher`; the integration tests run
the image built from the `Dockerfile` (`tests/AspNetCore.Ignite.IntegrationTests/IgniteServerFixture.cs:46-77`).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D1)
- `README.md` (introduction)
- `docs/architecture.md` (Server components)
- `src/AspNetCore.IgniteServer/INodeLauncher.cs`
- `Dockerfile` (runtime stage)
