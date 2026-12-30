---
id: ADR-0019
status: Proposed
date: 2026-11-30
decides: "defaults of TLS, REST, peer code loading and the SQL query history in the server"
owner: "dradoaica"
approved-by: [ ]            # set by a human only
decision-makers: [ "dradoaica" ]
consulted: [ ]
informed: [ ]
depends-on: [ ADR-0006, ADR-0010 ]
supersedes: [ ]
superseded-by: ""
---

# Keep TLS, REST, peer code loading and the SQL query history off by default

## Context and Problem Statement

Since 2.19.0, node-to-node TLS (`USE_SSL`) and thin-client TLS (`USE_CLIENT_SSL`) are off by default and the image has
no sample keystores; REST and the TCP binary protocol (`REST_ENABLED`) and peer assembly and class loading are off
(Security and defaults in `docs/upgrading.md`, `IgniteServerSettings.PeerClassLoadingEnabled`,
`IgniteServerSettings.PeerAssemblyLoading`, `IgniteServerSettings.ToSpringConfigXmlPlaceholders`). The server logs a
warning when nodes connect without SSL, when thin clients send passwords without it, or when REST, peer assembly or
class loading is on (`IgniteServerHostedService.LogSecurityWarnings`). This part records an existing decision
(existing-system map, D19).

The SQL query history's default is new in 2.19.0. The node that applies a new `IGNITE_USER_PASSWORD` runs
`ALTER USER … WITH PASSWORD '…'` (ADR-0010), and Ignite keeps each node's recent SQL statements in
`SYS.SQL_QUERIES_HISTORY`, readable by every authenticated user until the node restarts. The server kept Ignite's
default of 1000 queries; only the Helm chart set 0 (existing-system map, Risk 12).

## Considered Options

* TLS, REST, peer loading and the SQL history off, with warnings
* TLS on with bundled sample certificates (as before 2.19.0): shipped sample keys are public keys in production
* TLS required, the server refusing to start without stores: breaks the quick start
* Ignite's default SQL history (until 2.19.0): the password stays readable until the next restart, outside the chart
* The SQL history kept, and the node restarted after each password change: relies on an operator step, and the password
  is readable until then

## Decision Outcome

Chosen option: "TLS, REST, peer loading and the SQL history off, with warnings", because REST (plain HTTP; Jetty 11 up
to Ignite 2.18) and peer loading (remote code execution between nodes) are attack surface most deployments do not need,
and no history (`SQL_QUERY_HISTORY_SIZE` defaults to 0, new in 2.19.0) closes the password leak for every deployment
with one default, as the chart already did, leaving the history one setting away.

### Consequences

* Good, because no publicly known keys in the image, and less exposed surface by default
* Good, because no new password stays readable in `SYS.SQL_QUERIES_HISTORY`, and the image and the chart behave the same
* Bad, because by default nodes join and clients connect unencrypted, and any host reaching 47500/47100 can join
  (Network security in `docs/configuration.md`): the Helm chart restricts those ports with a NetworkPolicy by default;
  other deployments must enable TLS or restrict them
* Bad, because with `USE_SSL` and `USE_CLIENT_SSL` both on, a thin client's certificate also admits a node, which needs
  no password: both kinds of connection trust the one trust store (`SSL_TRUST_STORE_FILE_PATH`), which has to trust the
  clients' certificates (More Information)
* Bad, because the default configuration logs warnings at every start (no TLS for nodes, nor for the passwords of thin
  clients), which operators may learn to ignore
* Bad, because the client certificate that `scripts/ssl/ssl.sh` generates is readable by its owner only (`openssl`
  writes it with mode `600`), so that on Linux the container's user, 1001, cannot read it from a mounted directory
  until its owner is changed (Examples in `docs/configuration.md`). `keytool` leaves `server.jks`, which holds a
  private key, readable by every user of the machine
* Bad, because `scripts/ssl/ssl.sh` leaves the key of its CA on the disk, where whoever reads it can issue certificates
  that nodes and clients trust: a renewal needs it (More Information)
* Bad, because outside the chart, secure deployment depends on operators heeding warnings
* Bad, because deployments that read `SYS.SQL_QUERIES_HISTORY` must now set `SQL_QUERY_HISTORY_SIZE`: a changed default
  of the configuration contract (ADR-0006), listed in `docs/upgrading.md` and the release's change record
* Bad, because with TLS on, every user who can log in reads the passwords of the key and trust stores in Ignite's system
  view `SYS.CONFIGURATION`, up to Ignite 2.18
* Neutral, because Ignite's update check stays on: each node asks `https://ignite.apache.org/latest` for the newest
  version at its start (sending only its own) and every hour
* Neutral, because the chart always passes the setting, an empty `sqlQueryHistorySize` as `SQL_QUERY_HISTORY_SIZE=""`,
  which the server reads as unset: the chart's empty value keeps meaning Ignite's default (1000), as it documents

### Confirmation

`IgniteServerSettingsTests` (among them `Defaults_SecureAndObservable` and
`SqlQueryHistorySize_IsZeroByDefault_EmptyForIgnitesDefault_AndNotNegative`); the warnings in
`IgniteServerHostedServiceTests` (among them `PeerAssemblyLoading_IsWarnedAbout`, `Rest_IsWarnedAbout_WhenEnabled` and
`ThinClientPasswordsInPlaintext_AreWarnedAbout`); the integration tests
`Rest_IsOffByDefault_AndServesRequestsWhenEnabled`, `PeerClassLoading_IsOffByDefault` and
`SqlQueryHistorySize_Zero_KeepsNoHistory`; `scripts/ci/test-scripts.sh`, which generates certificates with
`scripts/ssl/ssl.sh` twice and checks them and the stores.

## More Information

Implemented in 2.19.0, authorized by the maintainer before acceptance: the SQL history default on 2026-11-30, and these
fixes (Tier 3):

* The server also warns about Java peer class loading and plaintext passwords of thin clients, and follows the
  `sslContextFactory` of a `-ConfigFile` (2026-12-23). It warns about `REST_ENABLED=true` too, as REST (8080) and the
  TCP binary protocol (11211) are unencrypted (2026-12-30).
* `scripts/ssl/ssl.sh` makes certificates that validating clients accept: the CA is marked as one, the server
  certificate has its host names, and a second run works (2026-12-24).

Turning TLS on from the documentation alone failed on 2026-12-30, because the server could not read the generated client
certificate. Since then (Tier 4, authorized by the maintainer before acceptance), `docs/configuration.md` has an example
that starts the image with generated certificates and says, as the header of `scripts/ssl/ssl.sh` does, that user 1001
must be able to read them. The example was run on Ignite 2.18.0, with a client that validates the server's certificate.
Git ignores its `scripts/ssl/certs`, which holds private keys.

Found by renewing the certificates of a running cluster with `scripts/ssl/ssl.sh`, and fixed on 2026-12-30 (Tier 3,
authorized by the maintainer before acceptance):

* A second run keeps the CA; deleting `ca.key` makes a new one. Every run used to make one, so the nodes of a cluster
  refused each other during the renewal, which took a three-node cluster about 12 minutes to get over; with the CA
  kept, it restarted with the renewed certificates within a minute. Every client had to trust the new `ca.crt`, too.
* `index.txt` and `serial`, which every run changes, are created by the script, and Git ignores them.

The store passwords in `SYS.CONFIGURATION`: on Ignite 2.18.0 (2026-12-24), an ordinary user read them with a `SELECT`
(`KeyStorePassword`, `TrustStorePassword`). No setting turns the view off, and the stores need their passwords, so there
is nothing to change in the server: a password alone opens no connection without its store file. Ignite's 2.19 branch
leaves such properties out of the view; the release checks it on the published image.

**A client certificate opens the cluster ports** (found on 2026-12-29 with Ignite 2.18.0). With certificates made as
`scripts/ssl/ssl.sh` makes them, a server node and a client node each joined a cluster with both kinds of TLS, using
the thin client's certificate as their own. Limiting that certificate to `extendedKeyUsage = clientAuth` kept the server
node out, but not the client node, which only opens connections, so it is no fix. The options:

* Document it: restrict 47500 and 47100 as well as enabling `USE_SSL`, or set `SSL_CLIENT_AUTH=false` and issue no
  client certificates, so that clients log in with their password over TLS (chosen by the maintainer on 2026-12-29;
  Tier 4; Network security in `docs/configuration.md`)
* A trust store of its own for thin clients, so that two CAs can be used: a new setting, which changes the
  configuration contract (Tier 1). Open, for a deployment whose clients share the network of the cluster ports

## Sources

- `docs/initial-product-specs/existing-system-map.md` (D19; Risks, 12)
- `docs/initial-product-specs/product-intent.md` (section 8)
- `docs/upgrading.md` (Security and defaults)
- `docs/configuration.md` (Settings; Authentication; Network security)
- Apache Ignite, branch `ignite-2.19`: `RELEASE_NOTES.txt` (System views) and `IgniteConfigurationIterable.java`
- `src/AspNetCore.IgniteServer/IgniteServerSettings.cs`
- `src/AspNetCore.IgniteServer/IgniteServerHostedService.cs`
- `src/AspNetCore.IgniteServer/IgniteConfigurationFactory.cs`
- `scripts/ssl/ssl.sh`
- `scripts/ci/test-scripts.sh`
- `SECURITY.md` (Securing Your Deployment)
- ADR-0006
- ADR-0010
