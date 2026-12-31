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

This records an existing decision (existing-system map, D5); accepting it makes it binding.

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

* Bad, because the `jvmOptions` of a `-ConfigFile` replace the server's list, and only the options that it cannot do
  without come back (`IgniteConfigurationFactory.ApplyJvmOptions`): the garbage collector's, the heap dump, IPv4 only
  and the write-ahead log without memory mapping are lost. `EXTRA_JVM_OPTS` adds to the list instead
* Bad, because the same holds for a `TcpDiscoverySpi`: with static discovery (the default), Ignite uses that SPI's own
  timeouts of 5 seconds, and `FAILURE_DETECTION_TIMEOUT_MS` and `NETWORK_TIMEOUT_MS` reach the discovery only when it
  comes from the Spring template (Kubernetes). Passing them on would change how soon every static cluster notices a lost
  node, so the guide says it instead

### Confirmation

Unit tests render the template, with and without `USE_CLIENT_SSL`, and check that every placeholder is filled
(`tests/AspNetCore.Ignite.UnitTests/IgniteServerSettingsTests.cs`), and that a template without the place of a fragment
is refused (`SpringConfigRendererTests.Render_RefusesATemplateWithoutAPlaceForAFragment`); an integration test
configures a node through the Spring sections
(`ManagementAndLifecycleTests.SpringConfigurationSections_ConfigureTheNode`, the query engines of a `sqlConfiguration`
included); `IgniteConfigurationFactoryTests.ConfigurationFile_SpringConfigUrl_IsReplacedWithAWarning` and
`ConfigurationFile_WithAClientConnector_IsRefusedWithClientSsl`,
`ConfigurationFile_KeepsTheJvmOptionsAndEventTypesTheServerNeeds`;
`SpringConfigRendererTests.Render_KeepsLineBreaksAndTabs`;
`IgniteConfigurationFactoryTests.DefaultConfiguration_GivesUpSoonOnANodeThatVanished` and the integration test
`ClusterActivationTests.ANodeThatVanishesAfterAWrite_DoesNotStallTheOthers`.

## More Information

Changed within this decision, in 2.19.0, authorized by the maintainer before acceptance:

* The server warns when it replaces a `springConfigUrl` of a `-ConfigFile` (Tier 3, 2026-12-05).
* It refuses `USE_CLIENT_SSL=true` with a `clientConnectorConfiguration` in the `-ConfigFile`, which made the thin
  client port serve plaintext: a warning alone would leave the port open (Settings that are now refused in
  `docs/upgrading.md`; Tier 1, 2026-12-21).
* The connector of `USE_CLIENT_SSL` is inserted into the one template instead of a copy of its own, and a template
  without a place for it is refused, as it would serve plaintext (Tier 3, 2026-12-24).
* The Helm chart has a `sqlConfiguration` value, empty by default, with which H2 can stay the default engine on Ignite
  2.19 (Tier 1, 2026-12-25). The strongest argument for a server setting, or for H2 as the default, is that Calcite
  rounds fractions in `DECIMAL` columns silently; but it would move every new cluster off Ignite's default engine, so
  `docs/upgrading.md` (Moving to Apache Ignite 2.19.0) warns and shows the bean instead.
* **The cluster no longer stalls after a node vanished** (Tier 3, 2026-12-29, Ignite 2.18.0). When a node's address
  disappeared just after writes, one of the others kept trying to connect to it, with 10 attempts of growing length, and
  its operations waited: 40 to 71 s in 7 of 11 runs on three in-memory nodes. With `ConnectTimeout` and
  `MaxConnectTimeout` of 5 s and a `ReconnectCount` of 2, the longest took 6.8 s in 6 runs; shorter limits gained
  nothing. The strongest argument against is that a slow node could be taken for a lost one: a node paused for up to 22
  s under load stayed in the cluster. A slow network was not tried; a `communicationSpi` of a `-ConfigFile` sets other
  limits.
* Line breaks and tabs in an inserted value are kept (`SpringConfigRenderer.Render`): an XML parser reads them as spaces
  in an attribute, so a store password that ends with a line break, as in a Secret made from a file, failed with
  `USE_CLIENT_SSL` only (Tier 3, 2026-12-31).
* A `-ConfigFile` with `jvmOptions` keeps `-XX:+ExitOnOutOfMemoryError`, unless the file or `EXTRA_JVM_OPTS` mentions it
  (Tier 1, 2026-12-31): without it, a node whose heap is full stays in the cluster half-dead, and no container restart
  helps. The strongest argument against is that a file is then not taken literally; but that already holds for the
  `--add-opens`, and `-XX:-ExitOnOutOfMemoryError` still turns it off.
* The guide says which timeouts static discovery ignores; Ignite's log confirms it for `TcpDiscoverySpi`, with 61 s set
  and 5 s in effect (Tier 4, 2026-12-31, Ignite 2.18.0).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D5)
- `docs/architecture.md` (Configuration)
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/Utils/SpringConfigRenderer.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- ADR-0001
