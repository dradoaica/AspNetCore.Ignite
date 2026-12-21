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
Ignite merges with it (Configuration in `docs/architecture.md`, the `IgniteServerHostedService` constructor).

This record documents a decision the code already embodies (existing-system map, D5); accepting it
makes it binding.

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
* Bad, because two configuration sources with a precedence to understand: .NET wins for what it sets (`SPRING_EXTRA_PROPERTIES_FILE` in `docs/configuration.md`)
* Bad, because values inserted into XML need guards: XML escaping and refusing `#{` (SpEL) (`SpringConfigRenderer.Render`, `IgniteServerSettings.ValidateSpringConfig`)
* Bad, because the rendered file can hold keystore passwords, so it is private and deleted after the run (`SpringConfigRenderer.RenderToFile`)
* Bad, because the rendered template always replaces a `springConfigUrl` that a `-ConfigFile` sets
  (`IgniteConfigurationFactory.ApplyConfigurationFile` skips it with a warning that names `SPRING_EXTRA_BEANS_FILE` and
  `SPRING_EXTRA_PROPERTIES_FILE`)
* Bad, because a `-ConfigFile` cannot set a `clientConnectorConfiguration` together with `USE_CLIENT_SSL`: it replaces
  the template's connector, and Ignite.NET's `ClientConnectorConfiguration` has no TLS property to put back, so
  `IgniteConfigurationFactory.Create` refuses the combination

### Confirmation

Unit tests render both templates and check that every placeholder is filled
(`tests/AspNetCore.Ignite.UnitTests/IgniteServerSettingsTests.cs`); an integration test configures a node through the
Spring sections (`ManagementAndLifecycleTests.SpringConfigurationSections_ConfigureTheNode`);
`IgniteConfigurationFactoryTests.ConfigurationFile_SpringConfigUrl_IsReplacedWithAWarning` and
`ConfigurationFile_WithAClientConnector_IsRefusedWithClientSsl`.

## More Information

Until the repository review of 2026-12-05, a `springConfigUrl` of a `-ConfigFile` was replaced without a word, so that
file's Spring beans were silently not loaded; the warning is a bug fix (Tier 3) within this decision. Implemented in
2.19.0, authorized by the maintainer on 2026-12-05 before acceptance, which remains the maintainer's (the
decision-record gate binds from `main` onward).

Until the repository review of 2026-12-21, `USE_CLIENT_SSL=true` with a `-ConfigFile` that sets a
`clientConnectorConfiguration` (e.g., only a port) served plaintext on the thin client port, and the node became ready
without a warning (reproduced on Ignite 2.18.0). The server now refuses it with exit code `1` and names both settings; a
warning alone would leave the port open. It refuses a configuration that started before, so it is Tier 1, and
`docs/upgrading.md` (Settings and behavior) lists it. Implemented in 2.19.0, authorized by the maintainer on 2026-12-21
before acceptance, which remains the maintainer's (the decision-record gate binds from `main` onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D5)
- `docs/architecture.md` (Configuration)
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/Utils/SpringConfigRenderer.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- ADR-0001
