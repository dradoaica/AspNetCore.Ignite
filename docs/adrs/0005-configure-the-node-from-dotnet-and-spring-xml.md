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
* Bad, because two configuration sources with a precedence to understand: .NET wins for what it sets (`SPRING_EXTRA_PROPERTIES_FILE` in `docs/configuration.md`);
  in the `sqlConfiguration`, that is only the schemas and the history size, so its query engines come from Spring
* Bad, because values inserted into XML need guards: XML escaping and refusing `#{` (SpEL) (`SpringConfigRenderer.Render`, `IgniteServerSettings.ValidateSpringConfig`)
* Bad, because the rendered file can hold keystore passwords, so it is private and deleted after the run (`SpringConfigRenderer.RenderToFile`)
* Bad, because the rendered template always replaces a `springConfigUrl` that a `-ConfigFile` sets
  (`IgniteConfigurationFactory.ApplyConfigurationFile` skips it with a warning that names `SPRING_EXTRA_BEANS_FILE` and
  `SPRING_EXTRA_PROPERTIES_FILE`)
* Bad, because what the server inserts needs its place in the template: a replaced one without it (e.g., a mounted copy
  of an older version's) is refused (`SpringConfigRenderer.Render`)
* Bad, because a `-ConfigFile` cannot set a `clientConnectorConfiguration` together with `USE_CLIENT_SSL`: it replaces
  the template's connector, and Ignite.NET's `ClientConnectorConfiguration` has no TLS property to put back, so
  `IgniteConfigurationFactory.Create` refuses the combination

### Confirmation

Unit tests render the template, with and without `USE_CLIENT_SSL`, and check that every placeholder is filled
(`tests/AspNetCore.Ignite.UnitTests/IgniteServerSettingsTests.cs`), and that a template without the place of a fragment
is refused (`SpringConfigRendererTests.Render_RefusesATemplateWithoutAPlaceForAFragment`); an integration test
configures a node through the Spring sections
(`ManagementAndLifecycleTests.SpringConfigurationSections_ConfigureTheNode`, the query engines of a
`sqlConfiguration` included);
`IgniteConfigurationFactoryTests.ConfigurationFile_SpringConfigUrl_IsReplacedWithAWarning` and
`ConfigurationFile_WithAClientConnector_IsRefusedWithClientSsl`.

## More Information

Fixed within this decision:

* A `springConfigUrl` of a `-ConfigFile` was replaced without a word, so that file's Spring beans were silently not
  loaded; the server now warns (Tier 3).
* `USE_CLIENT_SSL=true` with a `-ConfigFile` that sets a `clientConnectorConfiguration` (e.g., only a port) served
  plaintext on the thin client port, and the node became ready without a warning (reproduced on Ignite 2.18.0). The
  server now refuses it with exit code `1` and names both settings; a warning alone would leave the port open. It
  refuses a configuration that started before, so it is Tier 1, and `docs/upgrading.md` (Settings and behavior) lists
  it.
* `USE_CLIENT_SSL` had a template of its own, a copy of the other one but for its `clientConnectorConfiguration`, so
  every change had to be made twice. That block is now inserted into the one template, as the extra beans and properties
  are (`IgniteServerSettings.ToSpringConfigXmlPlaceholders`). The rendered XML is the same as before (compared with and
  without `USE_CLIENT_SSL`, REST and the extra files). In a mounted copy from before that, the block has no place, and
  the thin client port served plaintext without a word (Ignite 2.18.0, 2026-12-24), so the server now refuses a template
  without a place for what it inserts, with exit code `1`. That refuses nothing that a released version started: a copy
  of the 2.18.0 template did not start on 2.19.0 before either (Tier 3).
* The documentation said that .NET overrides the whole `sqlConfiguration` of `SPRING_EXTRA_PROPERTIES_FILE`, so nobody
  could keep H2 as the default engine on Ignite 2.19, whose Calcite default rounds fractions written to `DECIMAL`
  columns without a scale (2.19.0-rc1, 2026-12-25). Ignite sets only the schemas and the history size on the Spring
  bean, and keeps its query engines. The documentation now says so, and the Helm chart has a `sqlConfiguration` value,
  empty by default, like the other sections. A server setting of its own was not needed. The strongest argument for one,
  or for H2 as the default, is that this rounding is silent; but it would move every new cluster off Ignite's default
  engine, so `docs/upgrading.md` (Moving to Apache Ignite 2.19.0) warns and shows the bean instead. A new chart value
  extends the configuration schema, so it is Tier 1.

They were implemented in 2.19.0, authorized by the maintainer on 2026-12-05 (the warning), 2026-12-21 (the refusal),
2026-12-24 (the template) and 2026-12-25 (the SQL configuration) before acceptance, which remains the maintainer's (the decision-record gate binds from `main`
onward).

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D5)
- `docs/architecture.md` (Configuration)
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `src/AspNetCore.IgniteServer/Utils/SpringConfigRenderer.cs`
- `src/AspNetCore.IgniteServer/config/spring-config.xml`
- ADR-0001
