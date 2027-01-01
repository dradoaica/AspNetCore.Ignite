---
# Required metadata (see docs/threat-models/README.md). Keep keys; fill values.
id: TM-0001
status: Draft              # Draft | Proposed | Accepted | Superseded
date: 2026-12-30
scope: "AspNetCore.IgniteServer: the server image, its Helm chart defaults, the client library's connection, and their build and release"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
depends-on: [ ADR-0004, ADR-0006, ADR-0007, ADR-0009, ADR-0010, ADR-0011, ADR-0016, ADR-0018, ADR-0019, ADR-0020, ADR-0023, ADR-0025, ADR-0026, ADR-0027, CR-0001 ]
supersedes: [ ]
superseded-by: ""
---

# Threat model: Ignite server, its chart and its release

## Summary

The server runs one Apache Ignite 2 node per process and holds the data of the applications that use it. Its security
rests on **who can reach its ports**: Ignite 2 authenticates clients but not nodes, and every logged-in client can use
every cache. In the chart, a NetworkPolicy keeps other pods off the cluster ports by default; elsewhere, the operator
must restrict them or enable TLS. The highest risks are a foreign node joining the cluster (T1), the well-known default
password (T2) and credentials sent unencrypted (T8). The analysis is of version 2.19.0 with its defaults, read from the
code, the chart and the records; only the login of T2 was tried.

## System context and boundaries

- **In scope:** the server image and its settings; the chart's defaults (`dradoaica/helm-charts`, release branch
  2.19.0); the connection that the `AspNetCore.Ignite` library makes; the build and release workflows.
- **Out of scope:** defects inside Apache Ignite, .NET and Java, beyond what this repository works around
  (`SECURITY.md`, Scope); the applications that use the cluster; the security of the Kubernetes cluster, its nodes and
  its storage; the chart repository's own release process.
- **Assumptions** (please confirm):
    - Operators are trusted. Whoever sets the environment, `-ConfigFile`, `SPRING_EXTRA_*`, `EXTRA_JVM_OPTS` or
      `EXTRA_CLASSPATH` can run code in the node, by design (ADR-0006).
    - All clients of one cluster trust each other: there is one tenant per cluster.
    - The cluster is not reachable from the internet.
    - Release 2.19.0 runs on Apache Ignite 2.19.0 (CR-0001). Until then the build uses 2.18.0, for which T3 and T9 are
      worse.
- **Trust boundaries:**
    - **B1:** clients → thin client port 10800 (and REST 8080 and 11211, when on)
    - **B2:** other hosts → discovery 47500 and communication 47100
    - **B3:** probes and monitoring → management port 9464
    - **B4:** operator, Secrets and mounted files → the server process
    - **B5:** the node → its volumes and `/tmp`
    - **B6:** the node → the Kubernetes API, the OTLP collector and `ignite.apache.org`
    - **B7:** public registries, pull requests and GitHub Actions → the published image and package

## Asset and data classification

The classes are proposed; the owner of each deployment knows what its caches hold.

| Asset / Data | Classification | Notes |
|---|---|---|
| Cache data in memory, on the data and WAL volumes, and in snapshots | Restricted (assume the worst) | Not encrypted by the server by default |
| Password of the `ignite` user | Restricted | Gives full access to the cluster |
| Private keys, key and trust stores, and their passwords | Restricted | Mounted by the operator; no keys in the image (ADR-0019) |
| Heap dump (`/tmp/heapdump.hprof`) | Restricted | Can hold passwords and data |
| Publishing secrets: `NUGET_API_KEY`, `HELM_CHARTS_TOKEN`, `DEPENDABOT_PUSH_TOKEN`, and the job's `GITHUB_TOKEN` | Restricted | GitHub Actions only |
| Published image and package | Public; integrity critical | Run in every deployment |
| Kubernetes service account token | Confidential | Reads `endpoints` of its namespace only |
| Logs, metrics, cache names and topology | Internal | `/metrics` needs no credentials (ADR-0016) |

## Data flows

```mermaid
flowchart LR
    app[Applications, JDBC] -->|"B1: 10800, password, data"| node
    foreign[Other hosts] -.->|"B2: 47500, 47100"| node
    peer[Other nodes] <-->|"B2: 47500, 47100, data"| node
    mon[Probes, Prometheus] -->|"B3: 9464, HTTP"| node
    op[Operator: settings, Secrets, files] -->|B4| node
    node[Server node: .NET and JVM] -->|"B5: data, WAL, /tmp"| disk[(Volumes)]
    node -->|"B6: endpoints, metrics, update check"| ext[Kubernetes API, OTLP, ignite.apache.org]
    src[Pull requests, NuGet, Maven, base images] -->|B7| ci[GitHub Actions]
    ci -->|"image, package"| node
```

1. Application → 10800 → node: password, reads, writes and SQL. Plaintext unless `USE_CLIENT_SSL`. By default, the
   library also connects to the other server nodes it is told about (cluster discovery).
2. Node ↔ node over 47500 and 47100: membership, replicated data, cluster metadata. Plaintext unless `USE_SSL`.
3. Node → its own 10800: the `ALTER USER` that applies `IGNITE_USER_PASSWORD` (ADR-0010).
4. Probes and Prometheus → 9464: health and metrics, read-only, plain HTTP.
5. Kubernetes Secrets and files → node: passwords as environment variables, stores as files. With `USE_CLIENT_SSL`, the
   store passwords are also in the rendered Spring file under `/tmp`.
6. Node → Kubernetes API (`endpoints`), an OTLP collector (when set), and `https://ignite.apache.org/latest` (version
   only).
7. Sources and dependencies → GitHub Actions → GHCR, GitHub Packages, nuget.org, and a pull request on the chart.

## Threat analysis (STRIDE)

The risk is what remains with the default settings and the listed mitigations. "Chart" and "elsewhere" (e.g., Docker)
are rated apart where they differ.

### Spoofing

**T1. A foreign node joins the cluster**

- Threat: a host that reaches 47500 and 47100 joins as a node. It then receives data and cluster metadata, and can
  change or destroy both.
- Affected flow/asset: flow 2, B2; all cache data.
- Mitigations: the chart's NetworkPolicy admits the release's own pods only (ADR-0027); `USE_SSL` requires a certificate
  that the trust store trusts; a warning at every start without it.
- Gaps:
    - The policy goes by labels: whoever can create pods in the namespace can use the release's, or those of its test
      pods (`networkPolicy.allowTests`), which reach every port. Some network plugins do not enforce policies.
    - `USE_SSL` and `USE_CLIENT_SSL` use the **same trust store**: with both on, a client's certificate also admits a
      node (tried on Ignite 2.18.0, 2026-12-29, also with one limited to client use; Network security in
      `docs/configuration.md`).
    - The key of the CA that `scripts/ssl/ssl.sh` makes stays on the disk, and issues certificates that nodes trust
      (ADR-0019).
- Risk: **High** elsewhere – one open port gives full access. **Medium** in the chart – needs rights in the namespace,
  or a plugin without policies.

**T2. Login with the well-known password**

- Threat: without `IGNITE_USER_PASSWORD`, `ignite`/`ignite` stays valid. On a new cluster it is also valid until the
  first node has changed it: about a second on a single node, but as long as the cluster waits for its nodes. In that
  window, an attacker can activate the cluster early and create a user that outlives the change.
- Affected flow/asset: flow 1, B1; all cache data.
- Mitigations: warnings in the log and the chart's notes; a password that cannot be applied stops the server; users
  created with the default password are named in an error, and a new cluster that waits for its nodes warns (ADR-0010).
- Gaps: starting with the default password is allowed; the chart opens 10800 to every pod; nothing enforces the advice
  to keep 10800 closed at the first start; the error reaches only those who alert on logs.
- Risk: **High** without a password – trivial to use. **Medium** with one – once per cluster, but the window has
  no limit while nodes are missing (e.g., a pod that cannot be scheduled).

**T3. Password guessing and JDBC without credentials**

- Threat: an attacker who reaches 10800 guesses the password. Up to Ignite 2.18, an old JDBC client needs none.
- Affected flow/asset: flow 1, B1.
- Mitigations: Ignite 2.19 closes the JDBC gap (CR-0001); `networkPolicy.ingress` can narrow the port;
  `USE_CLIENT_SSL` requires a client certificate by default (`SSL_CLIENT_AUTH`).
- Gaps: this repository adds no lockout, rate limit or minimum password strength. Whether Ignite slows down failed
  logins is unverified – please confirm.
- Risk: **Medium** on 2.19, **High** on 2.18 – there it takes only network access.

**T4. A false server collects client credentials**

- Threat: a machine in the network path, or a foreign node (T1) that the cluster reports to clients, receives the
  password when a client connects to it.
- Affected flow/asset: flow 1, B1; the `ignite` password.
- Mitigations: with SSL, the library validates the server certificate and its revocation by default (ADR-0020). The
  node's own password client, which does not validate, connects to its own machine only (ADR-0010).
- Gaps: SSL is off by default in the library too, and it logs no warning when it sends a password without it. That a
  foreign node is reported to clients is inferred from cluster discovery, not tried.
- Risk: **Medium** – needs a position in the network, or T1.

### Tampering

**T5. Data changed in transit or by a peer's code**

- Threat: traffic between nodes or from clients is changed on the way; or a node runs code sent by another one.
- Affected flow/asset: flows 1 and 2.
- Mitigations: `USE_SSL` and `USE_CLIENT_SSL`; peer assembly and class loading are off, with a warning when on
  (ADR-0019).
- Risk: **Medium** without TLS – needs a position in the network.

**T6. A malicious dependency or release**

- Threat: a compromised package, base image, action or token puts foreign code into the image or package.
- Affected flow/asset: flow 7, B7; every deployment.
- Mitigations: images pinned by digest, actions by commit and Java modules by SHA-256; Trivy and NuGet audit in CI; the
  release tag is validated; the NuGet API key reaches only the step that pushes; SBOM and provenance with the image
  (ADR-0007, ADR-0025).
- Gaps:
    - The SHA-256 of a **new** Java module is trusted on first download; no signature is checked (ADR-0007, open).
    - The image and the package are not signed by the release workflow, so users cannot check their origin beyond the
      registry. (nuget.org's own repository signature is unverified here – please confirm.)
    - Branch protection, required reviews and two-factor login are GitHub settings that the repository does not show:
      unverified – please confirm.
- Risk: **Medium** – unlikely, but it would reach every deployment.

**T7. Injection through settings**

- Threat: a setting's value adds Spring beans or expressions, or the password breaks out of the `ALTER USER` statement.
- Affected flow/asset: flows 3 and 5, B4.
- Mitigations: values are XML-escaped, `#{` is refused, and quotes in the password are doubled
  (`SpringConfigRenderer`, `IgniteServerSettings`, `IgniteUserPasswordManager.BuildAlterUserPasswordSql`). The
  `SPRING_EXTRA_*` files are inserted as they are, which is intended.
- Risk: **Low** – the input comes from the operator, who is trusted.

### Information Disclosure

**T8. Credentials and data read on the network**

- Threat: anyone who can listen to the traffic reads the `ignite` password and the data. TLS is off by default for
  clients and nodes, and REST has none.
- Affected flow/asset: flows 1 and 2; all cache data.
- Mitigations: `USE_CLIENT_SSL` and `USE_SSL`; warnings at every start without them; REST off by default (ADR-0019).
- Gaps: the NetworkPolicy does not encrypt. The warnings come with the default configuration, so operators may learn to
  ignore them (ADR-0019, Consequences).
- Risk: **High** on shared networks, **Medium** where the network is encrypted or not shared.

**T9. Secrets leak on the node**

- Threat: passwords are read from logs, node attributes, system views, temporary files, the process list or a heap dump.
- Affected flow/asset: flow 5, B4 and B5.
- Mitigations: no environment variables or system properties in node attributes; no SQL history; a password with an
  emoji, which Ignite would log, is refused; the rendered Spring file is private (0700/0600) and deleted; `control.sh`
  keeps the node's passwords off the command line. Ignite 2.19 leaves store passwords out of `SYS.CONFIGURATION`.
- Gaps: a heap dump is on by default and unencrypted; environment variables are readable by whoever can `exec` into the
  pod. On 2.18, every logged-in user reads the store passwords.
- Risk: **Low** on 2.19, **Medium** on 2.18.

**T10. Data read from volumes, snapshots or backups**

- Threat: someone with access to a volume, a snapshot copy or a disk that was thrown away reads the data.
- Affected flow/asset: B5.
- Mitigations: only the operator's: encrypted storage classes and protected backups. Ignite's own encryption can be set
  up with a `-ConfigFile` (`docs/configuration.md`), but no test here covers it.
- Gaps: `SECURITY.md` does not mention encryption at rest.
- Risk: **Medium** – depends on the storage platform.

**T11. Topology and cache names on the management port**

- Threat: any pod reads `/metrics` without credentials, and learns cache names and the cluster's size and state.
- Affected flow/asset: flow 4, B3.
- Mitigations: the endpoints are read-only and show no data; `networkPolicy.ingress` can narrow the port (ADR-0016).
- Risk: **Low** – useful only to prepare another attack.

### Repudiation

**T12. No record of who did what**

- Threat: data is read, changed or destroyed, and nobody can tell by whom.
- Affected flow/asset: all cache data.
- Mitigations: joins, departures and failures of nodes are logged with their addresses (`DiscoveryEventListener`,
  ADR-0018), also while a new cluster waits for its server nodes.
- Gaps: the server records no logins, SQL or administrative commands, and the applications normally share the `ignite`
  user. SQL history is off on purpose, as it would show passwords (ADR-0019).
- Risk: **Medium** – it does not enable an attack, but hides one.

### Denial of Service

**T13. A client or scraper exhausts the node**

- Threat: many connections, heavy SQL, or too much data uses up memory, disk or threads. The JVM exits without heap, and
  a node with a full disk halts at every start (ADR-0009).
- Affected flow/asset: B1, B3; availability.
- Mitigations: container limits in the chart, restart by Kubernetes, node metrics, metric snapshots at most once per
  second (ADR-0016).
- Gaps: no limit on connections or queries; 10800 and 9464 are open to every pod in the chart.
- Risk: **Medium** – any client can do it, by mistake too.

**T14. The cluster is stopped through its configuration**

- Threat: a wrong password in the Secret restarts every node that starts with it; a foreign node or a logged-in user
  deactivates the cluster.
- Affected flow/asset: B2, B4; availability.
- Mitigations: a rolling update stops at the first failing pod (ADR-0010); a store that does not open does not restart
  the node (ADR-0011).
- Risk: **Medium** – as T1 and T15 for an attacker, **Low** by mistake.

### Elevation of Privilege

**T15. Every client is an administrator of the data**

- Threat: Ignite 2 authenticates but does not authorize. One compromised application can read, change and destroy the
  caches of all others. Applications that log in as `ignite` can also manage users.
- Affected flow/asset: flow 1; all cache data.
- Mitigations: none in the server. One cluster per trust domain, and a narrow `networkPolicy.ingress`.
- Gaps: `SECURITY.md` does not say that there is no authorization.
- Risk: **High** when applications that do not trust each other share a cluster, **Low** for one application.

**T16. From the node to the host or the Kubernetes cluster**

- Threat: an attacker who runs code in the node (e.g., through T1 with peer loading on, or a flaw in a library) moves
  on.
- Affected flow/asset: B5, B6.
- Mitigations: non-root user, application files read-only (ADR-0026); in the chart also a read-only root file system, no
  capabilities, `RuntimeDefault` seccomp, and a Role that only reads `endpoints`; a reduced Java runtime (ADR-0004).
  H2's two known vulnerabilities need inputs that Ignite does not accept (`.trivyignore`, until 2027-05-01).
- Gaps: egress is open by default (`networkPolicy.restrictEgress` is off), so data can be sent anywhere. With it on,
  the default rules still admit the ports 53, 443, 6443 and 16443 of every address, as the addresses of the DNS and API
  servers differ per cluster: only `networkPolicy.egress` rules with their CIDRs close that way out.
- Risk: **Low** – needs code execution first.

## Controls mapping

| Threat / Risk | Control (design or runtime) | Evidence / Reference |
|---|---|---|
| T1, T8 | NetworkPolicy for the cluster ports in the chart; warning without `USE_SSL` | ADR-0027; job `chart` of `.github/workflows/tests.yml` (`scripts/test-chart.sh`: a pod outside the release cannot reach them); `IgniteServerHostedServiceTests` |
| T1, T3, T5, T8 | TLS between nodes and for clients, with client certificates; rotation | ADR-0011, ADR-0019; `SslScenarioTests` |
| T2 | The password is applied at every start, or the server stops; foreign users are reported | ADR-0010; `DefaultUserPassword_IsChangedOnStartup`, `PasswordThatCannotBeApplied_StopsTheServerWithExitCodeOne`, `UsersCreatedWithTheDefaultPassword_AreReported_WhenItIsChanged` |
| T3 | Authentication on by default | ADR-0009; `Defaults_SecureAndObservable` |
| T4 | The library validates certificates; the password client stays on its own machine | ADR-0010, ADR-0020; `PasswordClient_ConnectsToTheLocalNodeOnly` |
| T5, T8, T16 | REST and peer loading off by default | ADR-0019; `Rest_IsOffByDefault_AndServesRequestsWhenEnabled`, `PeerClassLoading_IsOffByDefault` |
| T6 | Pinned inputs, scans, SBOM and provenance | ADR-0007, ADR-0025; `.github/workflows/release.yml` |
| T7 | Escaping and refusal of `#{` | `Render_ReplacesAndEscapesPlaceholders`; `IgniteServerSettings.Validate` |
| T9 | No secrets in attributes, SQL history or logs | ADR-0010, ADR-0019; `NodeAttributes_ShowNoSecrets`, `SqlQueryHistorySize_Zero_KeepsNoHistory`, `PasswordWithAnEmoji_IsRefused_WithoutRepeatingIt` |
| T11 | Read-only management endpoints | ADR-0016; `ManagementEndpoints_ReportHealthAndMetrics` |
| T16 | Non-root image, hardened pod | ADR-0004, ADR-0026; `Dockerfile` |
| T10, T12, T13, T15 | No control in this repository beyond those named above | Operator's task; see follow-ups |

## Residual risk and acceptance

Proposed for the maintainer's decision; nothing here is accepted yet.

| Residual risk | Proposal |
|---|---|
| T1, T8: open and unencrypted outside the chart, with warnings only | Accept: requiring certificates would break the quick start (ADR-0019, ADR-0027). The strongest argument against is that a warning protects nobody who does not read it |
| T1: a client certificate also admits a node | Accept: documented (Network security in `docs/configuration.md`) |
| T2: starting with the default password | Decide (follow-up 2) |
| T15, T12: no authorization, no audit trail | Accept as limits of Ignite 2 (ADR-0009), and document them (follow-up 1) |
| T10: data at rest not encrypted | Accept as the operator's task, and document it (follow-up 1) |
| T13: no limits per client | Accept for one tenant per cluster |
| T6: first download of Java modules not verified | Reduce (follow-up 3) |

- Decision: pending – {Accepted by <role> on <date>}

## Dependencies and follow-ups

None of these is authorized by this draft; each needs its own approval.

1. **Document in `SECURITY.md` and `docs/configuration.md`** (Tier 4): every logged-in client has full access to all
   caches; data at rest is not encrypted by default. (That client certificates also admit nodes is documented.)
2. **Default password** (Tier 1, an ADR refining ADR-0009 or ADR-0010): should the server or the chart refuse to start
   without a password, with a setting to allow it? It would end T2's main case, but break the quick start.
3. **Signatures of Java modules** (ADR-0007, open item), and signing the image (Tier 1, ADR).
4. **Separate trust stores** for nodes and clients (Tier 1, a new setting, ADR-0006), only if a deployment needs clients
   on the cluster ports' network with both kinds of TLS. The gap is confirmed (T1).
5. **An alert** on the error that names foreign users (T2) and on foreign nodes: `ignite_cluster_server_nodes` above the
   replica count, in the Alerts section of `docs/kubernetes.md` (Tier 4).
6. **Review this model** when Ignite 2.19.0 is in (CR-0001), and whenever an ADR in `depends-on` changes.

- Required SDPs: none exist.
- Change records: CR-0001 brings Ignite 2.19.0, which reduces T3 and T9.

## Approvals

| Role                    | Name | Date |
|-------------------------|------|------|
| Service owner           |      |      |
| Security / architecture |      |      |

## Sources

- ADRs (all `Proposed`): ADR-0004, ADR-0006, ADR-0007, ADR-0009, ADR-0010, ADR-0011, ADR-0016, ADR-0018, ADR-0019,
  ADR-0020, ADR-0023, ADR-0025, ADR-0026, ADR-0027 (`docs/adrs/`)
- Change record: CR-0001 (`docs/change-records/CR-0001-release-2-19-0.md`, `Draft`)
- SDPs and user stories: none exist
- `docs/initial-product-specs/existing-system-map.md` (Security-relevant areas; Risks; Open questions, 8)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `SECURITY.md`, `docs/configuration.md` (Network security; Authentication), `docs/kubernetes.md`, `docs/client.md`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`, `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`,
  `src/AspNetCore.IgniteServer/IgniteUserPasswordManager.cs`, `src/AspNetCore.IgniteServer/Program.cs`,
  `src/AspNetCore.IgniteServer/control.sh`, `src/AspNetCore.Ignite/IgniteClientFactory.cs`
- `Dockerfile`, `.trivyignore`, `.github/workflows/release.yml`, `.github/workflows/tests.yml`
- The chart aspnetcore-ignite-server of the helm-charts repository (ADR-0023), local clone at commit 22cc3c4: its
  `values.yaml` and its templates `network-policy.yaml`, `role.yaml` and `NOTES.txt`
- External: STRIDE (Microsoft's threat categories)
