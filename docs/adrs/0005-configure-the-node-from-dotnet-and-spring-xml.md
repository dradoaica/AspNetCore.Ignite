---
id: ADR-0005
status: Proposed
date: 2026-11-30
decides: "how the Ignite configuration of the node is assembled"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0001 ]
supersedes: [ ]
superseded-by: ""
---

# Configure the node from .NET and from rendered Spring XML templates

## Context and Problem Statement

Ignite.NET's `IgniteConfiguration` cannot set everything the server needs: the GRACEFUL shutdown policy,
empty `includeProperties`, the Kubernetes IP finder, thin-client SSL and user-supplied Spring beans. The server builds
the .NET configuration (`IgniteConfigurationFactory`) and renders a Spring XML template into a private file that
Ignite merges with it (`docs/architecture.md:106-114`, `src/AspNetCore.IgniteServer/IgniteServerHostedService.cs:53-61`).

This record documents a decision the code already embodies (existing-system map, D5); it changes nothing. Accepting it makes the decision binding, so that a later change to it needs a superseding record.

## Considered Options

* A .NET configuration plus rendered Spring XML templates
* A .NET configuration only
* Spring XML only

## Decision Outcome

Chosen option: "A .NET configuration plus rendered Spring XML templates", because it is the only option
that reaches both what only .NET exposes conveniently (typed settings, validation, defaults) and what only Spring can
set, while keeping the settings an environment-variable contract.

### Consequences

* Good, because every setting is validated in .NET before the JVM starts
* Good, because Spring-only features (shutdown policy, Kubernetes IP finder, client SSL, extra beans) stay reachable
* Bad, because two configuration sources with a precedence to understand: .NET wins for what it sets (`docs/configuration.md:96-104`)
* Bad, because values inserted into XML need guards: XML escaping and refusing `#{` (SpEL) (`src/AspNetCore.IgniteServer/Utils/SpringConfigRenderer.cs:32`, `src/AspNetCore.IgniteServer/IgniteServerSettings.cs:228-243`)
* Bad, because the rendered file can hold keystore passwords, so it is private and deleted after the run (`src/AspNetCore.IgniteServer/Utils/SpringConfigRenderer.cs:50-97`)

### Confirmation

Unit tests render both templates and check that every placeholder is filled
(`tests/AspNetCore.Ignite.UnitTests/IgniteServerSettingsTests.cs`); an integration test configures a node through the
Spring sections (`ManagementAndLifecycleTests.SpringConfigurationSections_ConfigureTheNode`).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D5)
- `docs/architecture.md` (Configuration)
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/Utils/SpringConfigRenderer.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- ADR-0001
