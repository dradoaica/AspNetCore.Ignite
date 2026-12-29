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

# Configure the node from .NET and from a rendered Spring XML template

## Context and Problem Statement

Ignite.NET's `IgniteConfiguration` cannot set everything the server needs: the GRACEFUL shutdown policy,
empty `includeProperties`, the Kubernetes IP finder, thin-client SSL and user-supplied Spring beans. The server builds
the .NET configuration (`IgniteConfigurationFactory`) and renders a Spring XML template into a private file that
Ignite merges with it (Configuration in `docs/architecture.md`, the `IgniteServerHostedService` constructor).

This record documents a decision the code already embodies (existing-system map, D5); accepting it
makes it binding.

## Considered Options

* A .NET configuration plus a rendered Spring XML template
* A .NET configuration only
* Spring XML only

## Decision Outcome

Chosen option: "A .NET configuration plus a rendered Spring XML template", because it is the only option
that reaches both what only .NET exposes conveniently (typed settings, validation, defaults) and what only Spring can
set, while keeping the settings an environment-variable contract.

### Consequences

* Good, because the settings are validated in .NET before the JVM starts, as far as `IgniteServerSettings.Validate` and
  `IgniteConfigurationFactory.Create` cover them (Ignite itself still refuses, e.g., a key store it cannot read)
* Good, because Spring-only features (shutdown policy, Kubernetes IP finder, client SSL, extra beans) stay reachable
* Bad, because two configuration sources with a precedence to understand: .NET wins for what it sets
  (`SPRING_EXTRA_PROPERTIES_FILE` in `docs/configuration.md`); in the `sqlConfiguration`, that is only the schemas and
  the history size, so its query engines come from Spring
* Bad, because values inserted into XML need guards: XML escaping and refusing `#{` (SpEL)
  (`SpringConfigRenderer.Render`, `IgniteServerSettings.ValidateSpringConfig`)
* Bad, because the rendered file can hold keystore passwords, so it is private and deleted after the run
  (`SpringConfigRenderer.RenderToFile`)
* Bad, because the rendered template always replaces a `springConfigUrl` that a `-ConfigFile` sets
  (`IgniteConfigurationFactory.ApplyConfigurationFile` skips it with a warning that names `SPRING_EXTRA_BEANS_FILE` and
  `SPRING_EXTRA_PROPERTIES_FILE`)
* Bad, because what the server inserts needs its place in the template: a replaced one without it (e.g., a mounted copy
  of an older version's) is refused (`SpringConfigRenderer.Render`)
* Bad, because a `-ConfigFile` cannot set a `clientConnectorConfiguration` together with `USE_CLIENT_SSL`: it replaces
  the template's connector, and Ignite.NET's `ClientConnectorConfiguration` has no TLS property to put back, so
  `IgniteConfigurationFactory.Create` refuses the combination
* Bad, because Ignite.NET always sends every property of a `TcpCommunicationSpi`, so setting one also fixes the
  others at Ignite's defaults, which `IgniteConfigurationFactory.CreateDefault` must then set where they do not fit (the
  connection limits, More Information)

### Confirmation

Unit tests render the template, with and without `USE_CLIENT_SSL`, and check that every placeholder is filled
(`tests/AspNetCore.Ignite.UnitTests/IgniteServerSettingsTests.cs`), and that a template without the place of a fragment
is refused (`SpringConfigRendererTests.Render_RefusesATemplateWithoutAPlaceForAFragment`); an integration test
configures a node through the Spring sections
(`ManagementAndLifecycleTests.SpringConfigurationSections_ConfigureTheNode`, the query engines of a
`sqlConfiguration` included);
`IgniteConfigurationFactoryTests.ConfigurationFile_SpringConfigUrl_IsReplacedWithAWarning` and
`ConfigurationFile_WithAClientConnector_IsRefusedWithClientSsl`;
`IgniteConfigurationFactoryTests.DefaultConfiguration_GivesUpSoonOnANodeThatVanished` and the integration test
`ClusterActivationTests.ANodeThatVanishesAfterAWrite_DoesNotStallTheOthers`.

## More Information

Changed within this decision, in 2.19.0, authorized by the maintainer before acceptance, which remains the maintainer's
(the decision-record gate binds from `main` onward):

* A `springConfigUrl` of a `-ConfigFile` was replaced without a word; the server now warns (Tier 3, 2026-12-05).
* `USE_CLIENT_SSL=true` with a `-ConfigFile` that sets a `clientConnectorConfiguration` served plaintext on the thin
  client port. The server now refuses it, as a warning alone would leave the port open. It refuses a configuration that
  started before (Tier 1, 2026-12-21), so `docs/upgrading.md` (Settings that are now refused) lists it.
* `USE_CLIENT_SSL` had a copy of the template of its own; its connector is now inserted into the one template
  (`IgniteServerSettings.ToSpringConfigXmlPlaceholders`). A mounted copy without a place for it would serve plaintext,
  so the server refuses a template without a place for what it inserts (Tier 3, 2026-12-24).
* Ignite takes only the schemas and the history size of a `sqlConfiguration` from .NET, and keeps the query engines of
  the Spring bean, so H2 can stay the default engine on Ignite 2.19. The documentation now says so, and the Helm chart
  has a `sqlConfiguration` value, empty by default (a new chart value: Tier 1, 2026-12-25). The strongest argument for a
  server setting, or for H2 as the default, is that Calcite rounds fractions in `DECIMAL` columns silently; but it would
  move every new cluster off Ignite's default engine, so `docs/upgrading.md` (Moving to Apache Ignite 2.19.0) warns and
  shows the bean instead.
* **The cluster stalled after a node vanished** (Tier 3, 2026-12-29, found with Ignite 2.18.0). When a node's address
  disappeared just after writes (its pod deleted, or its machine lost), one of the remaining nodes kept trying to
  connect to it, also once it had left the topology, and its reads and writes waited meanwhile. On three in-memory nodes
  with one backup, whose third container was removed right after a write, an operation took 40 to 71 s in 7 of 11 runs
  (the thin client gives up after 30 s by default). `ConnectTimeout` was 10 s, with Ignite's defaults for the rest: 10
  attempts, each waiting longer, up to 10 minutes. It is now 5 s, with `MaxConnectTimeout` 5 s and `ReconnectCount` 2,
  and the longest operation took 6.8 s in 6 of 6 runs; with 2 s, 3 s and 2, it took 6.7 s, so shorter limits gain
  nothing. The strongest argument against is that a slow node could be taken for a lost one. A node paused for 8, 15 and
  22 s under load stayed in the cluster with both the old and the new limits. A slow network was not tried; a
  `communicationSpi` of a `-ConfigFile` sets other limits

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D5)
- `docs/architecture.md` (Configuration)
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/Utils/SpringConfigRenderer.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- ADR-0001
