# Security Policy

## Supported Versions

AspNetCore.Ignite versions track the Apache Ignite version they target (e.g., `2.19.0` targets Apache Ignite `2.19.0`).
Only the latest release receives security fixes.
This applies to all artifacts produced by this repository:

| Artifact                                                       | Supported     |
|----------------------------------------------------------------|---------------|
| `AspNetCore.Ignite` NuGet package (nuget.org, GitHub Packages) | 2.19.x        |
| `aspnetcore.ignite-server` Docker image (GHCR)                 | 2.19.x        |
| Older versions                                                 | Not supported |

If you find a security issue in an older version, please first check whether it still reproduces on the latest
version. If you can't upgrade, let us know why so we can better understand your situation.

## Reporting a Vulnerability

**Please do not report security vulnerabilities through public GitHub issues, discussions or pull requests.**

Report them privately through
[GitHub Security Advisories](https://github.com/dradoaica/AspNetCore.Ignite/security/advisories/new)
("Report a vulnerability" under the repository's **Security** tab).

Please include as much of the following as you can:

- Affected artifact (NuGet package, server, Docker image) and version
- Configuration involved (e.g., `appsettings.json` values, Spring XML config, persistence/SSL/authentication settings,
  Kubernetes discovery)
- Step-by-step instructions to reproduce the issue
- Proof-of-concept or exploit code, if available
- Impact of the issue and how an attacker might exploit it

You should receive an acknowledgement within a few days. We will keep you informed of the progress toward a fix and
may ask for additional information. Please give us a reasonable amount of time to release a fix before any public
disclosure.

## Scope

In scope:

- Code in this repository: the `AspNetCore.Ignite` library, the `AspNetCore.IgniteServer` host, the `Dockerfile`, the
  bundled Spring XML configuration files and the GitHub Actions workflows.

Out of scope — please report these upstream instead:

- Vulnerabilities in Apache Ignite itself (Java core, .NET bindings, thin client) → the
  [Apache Software Foundation security team](https://www.apache.org/security/).
- Vulnerabilities in third-party dependencies (Serilog, Jetty, Jackson, etc.) → the respective project. We do
  want to hear about vulnerable dependency versions shipped by this project, so we can upgrade them.
- The Helm chart → [dradoaica/helm-charts](https://github.com/dradoaica/helm-charts).

## Securing Your Deployment

The defaults keep the quick start simple; on their own they do not make a deployment secure. Before running
AspNetCore.IgniteServer in any shared or production environment
([Configuration](docs/configuration.md#network-security) has the details):

- **Set the password** (`IGNITE_USER_PASSWORD`): without one, the `ignite` user keeps its well-known password `ignite`.
  For the first start of a cluster, keep port 10800 closed to everything but the cluster's pods until the server has
  changed it ([Authentication](docs/configuration.md#authentication)). Keep authentication on (`ENABLE_AUTHENTICATION`).
- **Secure the cluster ports.** Ignite 2 does not authenticate nodes: anyone reaching the discovery (47500) and
  communication (47100) ports can join the cluster. Enable `USE_SSL` and/or restrict these ports, e.g., with a
  Kubernetes NetworkPolicy, which the Helm chart creates by default ([Kubernetes](docs/kubernetes.md)). Keep
  `PEER_ASSEMBLY_LOADING` and `PEER_CLASS_LOADING_ENABLED` off unless every node is trusted: they let nodes run code on
  each other.
- **Encrypt client traffic** (`USE_CLIENT_SSL`): thin clients send their passwords in plaintext otherwise.
- **Use certificates of your own.** Those in `src/AspNetCore.IgniteServer/config` (password `123456`) are public
  samples, never part of Release builds or the Docker image. `scripts/ssl/ssl.ps1` generates a set; never commit private
  keys.
- **Restrict the other ports.** Publish only what your clients need: the thin client port (10800) and the management
  port (9464), which needs no credentials and whose `/metrics` shows the topology and cache names. Keep REST off
  (`REST_ENABLED=false`, the default) unless needed: it is served over plain HTTP (8080, 11211).
- **Keep the SQL query history off** (`SQL_QUERY_HISTORY_SIZE=0`, the default): it would show a new password to every
  SQL user.
- **Mind heap dumps.** A JVM that runs out of memory writes a heap dump, possibly holding passwords, to
  `/tmp/heapdump.hprof` (in the Helm chart, an `emptyDir` of the pod). Point it elsewhere with
  `EXTRA_JVM_OPTS=-XX:HeapDumpPath=<path>`, or turn it off with `EXTRA_JVM_OPTS=-XX:-HeapDumpOnOutOfMemoryError`.
- **Keep up to date.** Up to 2.18.x, a JDBC client of a protocol version before 2.5.0 reaches the thin client port
  without credentials, even with authentication enabled, and every user who can log in reads the passwords of the key
  and trust stores with SQL (`SYS.CONFIGURATION`); 2.19.0 (Apache Ignite 2.19.0) closes both.
